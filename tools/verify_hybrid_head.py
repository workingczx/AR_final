"""Replay simulated depth from the print mesh at known poses; no ADB required."""
from hybrid_head import *
import os

root = Path(os.environ.get("ROOT", Path(__file__).resolve().parents[1]))
model = prepare(
    load_print_mesh(
        root / "unity/Assets/Resources",
        PRINT_PARTS + ("PrintedInsertLeftP002", "PrintedInsertRightP002"),
    )
)
M = np.array(
    json.loads((root / "unity/Tools/printed-assembly-export.json").read_text())[
        "assembly_mm_to_p002_model_m"
    ]
)


def local(x):
    return (M @ np.r_[x, 1])[:3]


center = local([97.5, 117.5, 4])
datums = np.array(
    [
        local(x)
        for x in [[10, 10, 6.5], [190, 10, 6.5], [10, 210, 6.5], [190, 210, 35.5]]
    ]
)


def seed(angle, base):
    R = yaw(np.radians(angle)) @ model[2]
    t = base - R @ center
    return dict(
        model=[fields(x) for x in datums],
        measured=[fields(x) for x in datums @ R.T + t],
        mode="probe",
        center=fields(center),
        position=fields(t),
        rotation=fields(Rotation.from_matrix(R).as_quat(), "xyzw"),
    )


def render(angle, base, eye):
    R = yaw(np.radians(angle)) @ model[2]
    origin = (eye - base) @ R + center
    x, y = np.meshgrid(np.arange(-0.22, 0.22, 0.007), np.arange(0.01, 0.28, 0.007))
    directions = base + np.stack([x, y, x * 0], axis=2).reshape(-1, 3) - eye
    rays = np.column_stack((np.broadcast_to(origin, directions.shape), directions @ R))
    d = model[-1].cast_rays(rays.astype(np.float32))["t_hit"].numpy()
    use = np.isfinite(d)
    return eye + directions[use] * d[use, None] + rng.normal(0, 0.001, (use.sum(), 3))


rng = np.random.default_rng(42)
if __name__ == "__main__":
    base = np.array([0, 0.87, 0.47])
    eye = np.array([0.02, 1.13, 0])
    for a in [30.9637565, 120.9637565, 210.9637565]:
        track = Follow(model, seed(a, base))
        print("nose", np.round(track.R @ (-M[:3, 1] * 1000), 3))
        for i in range(21):
            move = max(0, i - 2) * 2.0
            moved = base + np.array([move * 0.0006, 0, 0])
            data = render(a + move, moved, eye)
            result = track.step(data, eye)
            if i % 5 == 0:
                print(
                    i,
                    result.get("reason"),
                    round(np.degrees(track.angle), 1),
                    round(np.linalg.norm(track.t - moved) * 1000, 2),
                    result.get("support"),
                )
        print("end", result["valid"])
        assert (
            result["valid"]
            and abs(move - np.degrees(track.angle)) < 6
            and np.linalg.norm(track.t - moved) < 0.008
        )
        assert not track.step(np.empty((0, 3)), eye)["valid"]
    bad = seed(30, base)
    bad["measured"][3]["x"] += 0.03
    try:
        Follow(model, bad)
    except ValueError:
        pass
    else:
        raise AssertionError("bad B4 passed")
    track = Follow(model, seed(30.9637565, base))
    assert np.allclose(track.R @ (-M[:3, 1] * 1000), [0, 0, -1], atol=0.0001)
    for x in np.linspace(-0.15, 0.15, 16):
        observer = eye + np.array([x, 0, 0])
        result = track.step(render(30.9637565, base, observer), observer)
    print("walking observer, stationary head", np.degrees(track.angle))
    assert abs(np.degrees(track.angle)) < 2 and np.linalg.norm(track.t - base) < 0.004
    for angle in np.arange(0, 91, 2):
        info = track.step(render(30.9637565 + angle, base, eye), eye)
    print("90 degree physical turn, result", np.degrees(track.angle))
    assert info["valid"] and abs(np.degrees(track.angle) - 90) < 6
