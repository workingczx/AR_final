"""Track a confirmed print with USB depth. Unit: Unity world metres."""
import argparse
import json
import struct
import subprocess
import time
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation
from scipy.spatial import cKDTree
from monitor_auto_head import REMOTE, decode_depth
from auto_head_registration import PRINT_PARTS, load_print_mesh
from tabletop_head import prepare, yaw


def vector(x, keys="xyz"):
    v = np.array([x[k] for k in keys], dtype=float)
    if not np.isfinite(v).all():
        raise ValueError("Invalid vector")
    return v


def fields(v, keys="xyz"):
    return dict(zip(keys, v.tolist()))


class Follow:
    def __init__(self, model, seed):
        self.tree, self.normals, self.tilt, self.head, self.scene = model
        self.center = vector(seed["center"])
        self.R = Rotation.from_quat(vector(seed["rotation"], "xyzw")).as_matrix()
        position = vector(seed["position"])
        self.t = position + self.R @ self.center
        self.basis = self.R @ self.tilt.T
        self.angle = 0.0
        self.probe = seed["mode"] == "probe"
        if self.probe:
            # B4 stays independent. Never refit a bad holdout to reduce the error.
            src = np.array([vector(x) for x in seed["model"]])
            measured = np.array([vector(x) for x in seed["measured"]])
            if src.shape != (4, 3) or measured.shape != (4, 3):
                raise ValueError("Need all four datums")
            errors = np.linalg.norm(src @ self.R.T + position - measured, axis=1)
            if np.mean(errors[:3] ** 2) > 0.008**2 or errors[3] > 0.012:
                raise ValueError("Check B1-B4 again")
        if self.basis[1, 1] < 0.96:
            raise ValueError("Level the base with Face me")
        self.ref = self.t.copy()
        self.offset = self.tilt @ self.center - self.head
        self.pending = None
        self.reference = None
        self.moving_ticks = 0
        self.reference_eye = None
        self.eye = None
        self.motion_count = 0

    def refine(self, points, angle):
        # Fixed tabletop and calibration tilt. Solve translation and yaw around
        # the actual print base, not the patient frame origin inside the nose.
        t = self.t.copy()
        for _ in range(9):
            R = yaw(angle) @ self.basis
            local = (points - t) @ R
            q = local + self.offset
            d, i = self.tree.query(q)
            n = self.normals[i] @ R.T
            e = np.sum((q - self.tree.data[i]) * self.normals[i], axis=1)
            w = (d < 0.031) * np.minimum(1, 0.006 / (d + 1e-8))
            rel = points - t
            J = np.column_stack((-n, rel[:, 0] * n[:, 2] - rel[:, 2] * n[:, 0]))
            lhs = J.T * w
            delta = np.linalg.solve(lhs @ J + np.diag([1, 12, 1, 0.003]), -lhs @ e)
            t += np.clip(delta[:3], -0.006, 0.006)
            t[1] = np.clip(t[1], self.ref[1] - 0.005, self.ref[1] + 0.005)
            angle += np.clip(delta[3], -0.06, 0.06)
            angle = np.clip(angle, self.angle - 0.20, self.angle + 0.20)
        return t, angle

    def step(self, world, eye):
        rel = world - self.t
        near = (
            (rel[:, 1] > 0.030)
            & (rel[:, 1] < 0.263)
            & (rel[:, 0] ** 2 + rel[:, 2] ** 2 < 0.157**2)
        )
        points = world[near]
        count = len(points)
        if (
            count < 80
            or np.ptp(points[:, 1]) < 0.135
            or np.max(np.ptp(points[:, [0, 2]], axis=0)) < 0.095
        ):
            self.pending = None
            self.moving_ticks = 0
            self.motion_count = 0
            return dict(
                valid=False, points=count, reason="show the full print and base"
            )
        # Rank predictions by observed surface and first ray intersection.
        # The last accepted transform always competes against the new fits.
        trials = [(self.t, self.angle)] + [
            self.refine(points, self.angle + a) for a in (0.0, -0.13, 0.13)
        ]
        Rs = np.stack([yaw(a) @ self.R for _, a in trials])
        ts = np.stack([t for t, _ in trials])
        q = (points[None, :, :] - ts[:, None, :]) @ Rs + self.center
        origins = np.einsum("ki,kij->kj", eye - ts, Rs)[:, None, :] + self.center
        rays = np.concatenate([np.broadcast_to(origins, q.shape), q - origins], axis=2)
        hit = self.scene.cast_rays(rays.astype(np.float32))["t_hit"].numpy()
        visible = np.abs(hit - 1) * np.linalg.norm(q - origins, axis=2)
        d = self.scene.compute_distance(q.astype(np.float32)).numpy()
        cost = np.minimum(d, 0.025).mean(1) + 0.45 * np.minimum(visible, 0.04).mean(1)
        best = int(np.argmin(cost))
        # An asymmetric physical reference is more informative than the
        # nominal printed surface when the headset smooths away the nose.
        # An observer walking around a fixed print must not steer the print.
        view = (eye - self.t) / np.linalg.norm(eye - self.t)
        view_changed = self.eye is not None and np.linalg.norm(self.eye - eye) > 0.033
        self.eye = eye
        if (
            self.reference is None
            or np.dot(view, self.reference_eye) < 0.975
            or view_changed
        ):
            self.moving_ticks = 0
            self.reference = cKDTree((points - self.t) @ yaw(self.angle))
            self.reference_eye = view
            self.motion_count = 0
        relative = np.stack([(points - t) @ yaw(a) for t, a in trials])
        changes = np.minimum(self.reference.query(relative)[0], 0.022).mean(1)
        if self.probe and not self.moving_ticks:
            evidence = changes[0] - changes[best]
            if evidence > 0.00018 and cost[0] - cost[best] > 0.00025:
                self.motion_count += 1
            else:
                self.motion_count = 0
            if self.motion_count >= 2 or (
                evidence > 0.0014 and cost[0] - cost[best] > 0.0015
            ):
                self.moving_ticks = 8
            else:
                best = 0
        elif cost[0] - cost[best] < 0.00030:
            best = 0
        if self.moving_ticks:
            self.moving_ticks -= 1
            if best != 0 and cost[0] - cost[best] > 0.0007:
                self.moving_ticks = 8
            if self.moving_ticks == 0:
                self.reference = None
        t, a = trials[best]
        delta = t - self.t
        da = a - self.angle
        median = float(np.median(d[best]) * 1000)
        support = float((d[best] < 0.012).mean())
        fraction = float((visible[best] < 0.025).mean())
        info = dict(
            points=count,
            valid=False,
            support=round(support, 4),
            medianMm=round(median, 3),
            inliers5mm=round(float((d[best] <= 0.005).mean()), 4),
            visible=round(fraction, 4),
        )
        if (
            median > 10
            or support < 0.65
            or fraction < 0.60
            or np.linalg.norm(delta) > 0.031
        ):
            self.pending = None
            self.moving_ticks = 0
            self.motion_count = 0
            return dict(info, reason="weak depth or occlusion")
        # Require temporal agreement. Limit the initial depth correction to
        # preserve the measured frame until evidence of actual motion persists.
        last = self.pending
        self.pending = (t, a)
        if (
            last is None
            or np.linalg.norm(last[0] - t) > 0.020
            or abs(a - last[1]) > 0.14
        ):
            return dict(info, reason="checking next frame")
        # Score the transmitted (smoothed) pose, not an optimistic trial.
        prior_t, prior_angle = self.t, self.angle
        if np.linalg.norm(delta) > 0.0013:
            self.t = self.t + delta * 0.65
        if abs(da) > 0.012:
            self.angle += da * 0.65
        rotation = yaw(self.angle) @ self.R
        applied = (points - self.t) @ rotation + self.center
        residual = self.scene.compute_distance(applied.astype(np.float32)).numpy()
        info.update(
            medianMm=round(float(np.median(residual) * 1000), 3),
            support=round(float((residual < 0.012).mean()), 4),
            inliers5mm=round(float((residual < 0.005).mean()), 4),
        )
        if info["support"] < 0.65 or info["medianMm"] > 10:
            self.t, self.angle = prior_t, prior_angle
            self.pending = None
            return dict(info, reason="hold: insufficient support after smoothing")
        return dict(
            info,
            valid=True,
            position=fields(self.t - rotation @ self.center),
            rotation=fields(Rotation.from_matrix(rotation).as_quat(), "xyzw"),
            deltaYawDeg=round(float(np.degrees(self.angle)), 1),
        )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--adb", required=True)
    parser.add_argument("--resources", type=Path, required=True)
    parser.add_argument("--serial")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--seconds", type=int, default=900)
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    adb = [args.adb] + (["-s", args.serial] if args.serial else [])

    def read(name):
        return subprocess.check_output(
            [*adb, "exec-out", "cat", REMOTE + "/" + name], timeout=3
        )

    model = prepare(
        load_print_mesh(
            args.resources,
            PRINT_PARTS + ("PrintedInsertLeftP002", "PrintedInsertRightP002"),
        )
    )
    current = None
    last = -1
    tracker = None
    deadline = time.monotonic() + args.seconds
    last_message = 0
    last_frame_time = 0
    path = args.out / "hybrid-update.json"
    while time.monotonic() < deadline:
        time.sleep(0.07 if tracker else 0.65)
        try:
            seed = json.loads(read("hybrid-state.json"))
            if current != seed["id"]:
                tracker = None
                if seed["mode"] in ("probe", "manual"):
                    tracker = Follow(model, seed)
                current = seed["id"]
                last = seed["frame"]
                last_frame_time = 0
                print(
                    f"mode={seed['mode']} B4={seed['b4']:.1f} mm frame={last}",
                    flush=True,
                )
            if tracker is None:
                continue
            raw = read("auto-depth.bin")
            if (
                len(raw) < 109
                or raw[1:33].decode() != seed["session"]
                or struct.unpack_from("<i", raw, 33)[0] <= last
            ):
                continue
            session, frame, world, _, eye = decode_depth(raw, require_center=False)
            now = time.monotonic()
            if frame > last + 4 or now - last_frame_time > 1.2:
                tracker.pending = None
                tracker.reference = None
                tracker.moving_ticks = 0
                tracker.motion_count = 0
            last_frame_time = now
            last = frame
            info = tracker.step(world, eye)
            info.update(frame=frame, session=session, id=current)
            path.write_text(json.dumps(info, allow_nan=False))
            if info["valid"] and not args.dry_run:
                subprocess.run(
                    [*adb, "push", str(path), REMOTE + "/hybrid-update.tmp"],
                    check=True,
                    stdout=subprocess.DEVNULL,
                    timeout=3,
                )
                subprocess.run(
                    [
                        *adb,
                        "shell",
                        "mv",
                        REMOTE + "/hybrid-update.tmp",
                        REMOTE + "/hybrid-update.json",
                    ],
                    check=True,
                    timeout=3,
                )
            if time.monotonic() - last_message > 1:
                print(
                    {
                        k: v
                        for k, v in info.items()
                        if k not in ("session", "id", "position", "rotation")
                    },
                    flush=True,
                )
                last_message = time.monotonic()
        except (subprocess.SubprocessError, struct.error, ValueError, KeyError) as err:
            if time.monotonic() - last_message > 3:
                print("Waiting:", err, flush=True)
                last_message = time.monotonic()
            time.sleep(0.25)
    print("Monitor ended. Headset holds last accepted pose.", flush=True)


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        print("Monitor stopped.")
