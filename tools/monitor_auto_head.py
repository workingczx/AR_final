"""Check two independent tabletop fits before sending one Quest pose preview."""
import argparse
import json
from pathlib import Path
import struct
import subprocess
import time
import numpy as np
from tabletop_head import prepare, table_segment, fit
from scipy.spatial.transform import Rotation
from auto_head_registration import load_print_mesh

PACKAGE = "org.coursedemo.virtualendoscope.autoreg"
REMOTE = f"/sdcard/Android/data/{PACKAGE}/files"


def capture(adb):
    raw = subprocess.check_output(
        [*adb, "exec-out", "cat", f"{REMOTE}/auto-depth.bin"], timeout=5
    )
    return decode_depth(raw)


def decode_depth(raw, require_center=True):
    # BinaryWriter writes a seven-bit length prefix. Session IDs are 32 ASCII bytes.
    if len(raw) < 109:
        raise ValueError("Incomplete depth file")
    length = raw[0]
    if length != 32:
        raise ValueError("Unexpected depth frame session header")
    session = raw[1 : 1 + length].decode()
    offset = 1 + length
    number, width, height, step, columns, rows = struct.unpack_from("<6i", raw, offset)
    offset += 24
    near, far, left, right, down, up, *pose = struct.unpack_from("<13f", raw, offset)
    offset += 52
    raw_depth = np.frombuffer(raw, dtype="<f4", offset=offset).reshape(rows, columns)
    if near <= 0:
        raise ValueError("Invalid depth near plane")
    # ARFoundation Meta environment depth is non-linear [0,1].
    # Depth 1 represents a missing sample or the far plane.
    ndc = 2 * np.where((raw_depth > 0) & (raw_depth < 1), raw_depth, np.nan) - 1
    if not np.isfinite(far) or far < near:
        z = (-2 * near) / (ndc - 1)
    else:
        z = (-2 * far * near / (far - near)) / (ndc - (far + near) / (far - near))
    xpix = np.minimum(np.arange(columns) * step + step // 2, width - 1)
    ypix = np.minimum(np.arange(rows) * step + step // 2, height - 1)
    x = -np.tan(abs(left)) + (xpix + 0.5) / width * (
        np.tan(abs(right)) + np.tan(abs(left))
    )
    # The compute shader reads texture rows from bottom to top.
    y = -np.tan(abs(down)) + (ypix + 0.5) / height * (
        np.tan(abs(up)) + np.tan(abs(down))
    )
    xx, yy = np.meshgrid(x, y)
    local = np.stack([xx * z, yy * z, z], axis=-1)
    valid = np.isfinite(local).all(axis=-1) & (z > 0.18) & (z < 1.6)
    rr, cc = rows // 2, columns // 2
    center = local[max(0, rr - 5) : rr + 6, max(0, cc - 5) : cc + 6]
    center = center[
        np.isfinite(center).all(axis=-1)
        & (center[..., 2] > 0.18)
        & (center[..., 2] < 1.6)
    ]
    if require_center and len(center) < 10:
        raise ValueError("Aim the headset at the center of the print")
    center = np.median(center, axis=0) if len(center) else np.zeros(3)
    camera_points = local[valid]
    world_points = Rotation.from_quat(pose[3:]).apply(camera_points) + pose[:3]
    world_center = Rotation.from_quat(pose[3:]).apply(center) + pose[:3]
    return session, number, world_points, world_center, np.array(pose[:3])


def qualifies(result):
    return (
        not result["ambiguous_candidate"]
        and result["observed_surface_inlier_fraction_within_5mm"] >= 0.65
        and result["observed_surface_inlier_rmse_mm"] <= 5
        and result["visible_fraction_within_20mm"] >= 0.65
    )


def agrees(first, second):
    delta = np.linalg.inv(first) @ second
    return np.linalg.norm(delta[:3, 3]) < 0.010 and Rotation.from_matrix(
        delta[:3, :3]
    ).magnitude() < np.deg2rad(5)


def publish(adb, out, session, number, result):
    transform = np.array(result["patient_to_world_matrix"])
    rotation = Rotation.from_matrix(transform[:3, :3]).as_quat()
    candidate = {
        "session": session,
        "frame": number,
        "position": dict(zip("xyz", transform[:3, 3].tolist())),
        "rotation": dict(zip("xyzw", rotation.tolist())),
        "overlap": result["observed_surface_inlier_fraction_within_5mm"],
        "rmseMm": result["observed_surface_inlier_rmse_mm"],
        "ambiguous": result["ambiguous_candidate"],
    }
    path = out / "auto-candidate.json"
    path.write_text(json.dumps(candidate))
    subprocess.run(
        [*adb, "push", str(path), f"{REMOTE}/auto-candidate.tmp"], check=True, timeout=5
    )
    subprocess.run(
        [
            *adb,
            "shell",
            "mv",
            f"{REMOTE}/auto-candidate.tmp",
            f"{REMOTE}/auto-candidate.json",
        ],
        check=True,
        timeout=5,
    )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--adb", required=True)
    parser.add_argument("--serial")
    parser.add_argument("--resources", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--frames", type=int, default=5)
    parser.add_argument("--radius", type=float, default=0.37)
    parser.add_argument("--seconds", type=int, default=120)
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()
    if args.frames < 3:
        parser.error("Use at least 3 distinct frames per view")
    args.out.mkdir(parents=True, exist_ok=True)
    adb = [args.adb] + (["-s", args.serial] if args.serial else [])
    parts = (
        "PrintedBaseP002",
        "PrintedHeadLeftP002",
        "PrintedHeadRightP002",
        "PrintedInsertLeftP002",
        "PrintedInsertRightP002",
    )
    prepared = prepare(load_print_mesh(args.resources, parts))
    session = None
    seen = -1
    previous = None
    batch = []
    deadline = time.monotonic() + args.seconds
    while time.monotonic() < deadline:
        time.sleep(0.6)
        try:
            current, number, points, center, eye = capture(adb)
            if current != session or number < seen or number > seen + 4:
                session = current
                previous = None
                batch.clear()
            if number == seen:
                continue
            seen = number
            batch.append((points, center, eye))
            if len(batch) < args.frames:
                continue
            clouds, centers, eyes = zip(*batch)
            batch.clear()
            eye = np.mean(eyes, axis=0)
            if np.max(np.linalg.norm(eyes - eye, axis=1)) > 0.085:
                raise ValueError("Hold still for one view")
            segment, level = table_segment(
                np.concatenate(clouds), np.median(centers, axis=0), args.radius
            )
            result = fit(prepared, segment, level, eye)
            transform = np.array(result["patient_to_world_matrix"])
            result.update(session=session, frame=number)
            status = "Rejected: poor fit or ambiguous orientation"
            ready = False
            if qualifies(result):
                if previous is None or number - previous[0] > 35:
                    previous = (number, eye, transform)
                    status = "First view OK. Move sideways and hold still."
                elif np.linalg.norm((eye - previous[1])[[0, 2]]) < 0.06:
                    status = "Move sideways at least 6 cm for the second view"
                elif not agrees(previous[2], transform):
                    status = "Rejected: views disagree"
                    previous = (number, eye, transform)
                else:
                    # Never send an old fit after a reset, pause or disconnect.
                    latest, frame, _, _, _ = capture(adb)
                    ready = latest == session and 0 <= frame - number <= 5
                    status = "Two views agree" if ready else "Stale fit"
            result["status"] = status
            (args.out / "result.json").write_text(json.dumps(result, indent=2))
            print(
                f"frame {number}, points {len(segment)}, 5mm {result['observed_surface_inlier_fraction_within_5mm']:.1%}, ambiguous {result['ambiguous_candidate']}: {status}",
                flush=True,
            )
            if ready:
                if not args.dry_run:
                    publish(adb, args.out, session, number, result)
                    print(
                        "Preview sent. Verify the alignment before Confirm.", flush=True
                    )
                return
        except (ValueError, subprocess.SubprocessError, struct.error) as err:
            print(f"Waiting for valid depth: {err}", flush=True)
    print("Timed out without a verified pair of views. No preview sent.", flush=True)


if __name__ == "__main__":
    main()
