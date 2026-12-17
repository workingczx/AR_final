"""Offline checks of raw depth axes, gravity-constrained registration and preview gates."""
from pathlib import Path
import struct
import numpy as np
import open3d as o3d
from auto_head_registration import PRINT_PARTS, load_print_mesh
from monitor_auto_head import decode_depth, qualifies, agrees
from tabletop_head import fit, prepare, table_segment, yaw


def verify():
    header = (
        b"\x20"
        + b"a" * 32
        + struct.pack(
            "<6i13f",
            7,
            11,
            11,
            1,
            11,
            11,
            0.1,
            float("inf"),
            -0.8,
            0.8,
            -0.8,
            0.8,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
        )
    )
    depth = np.full((11, 11), 0.8, dtype="<f4")
    depth[0, :2] = [0, 1]
    _, number, world, center, _ = decode_depth(header + depth.tobytes())
    assert number == 7 and len(world) == 119 and world[0, 1] < 0 < world[-1, 1]
    assert np.allclose(world[:, 2], 0.5)
    try:
        table_segment(np.zeros((600, 3)), np.zeros(3))
    except ValueError:
        pass
    else:
        raise AssertionError("Flat table passed head segmentation")
    root = Path(__file__).resolve().parents[1] / "unity/Assets/Resources"
    mesh = load_print_mesh(
        root, PRINT_PARTS + ("PrintedInsertLeftP002", "PrintedInsertRightP002")
    )
    p = prepare(mesh)
    rng = np.random.default_rng(8)
    t = np.array([0, 0.88, 0.46])
    R = yaw(2.45)
    m = np.eye(4)
    m[:3, :3] = R @ p[2]
    m[:3, 3] = t - R @ p[3]
    q = np.asarray(mesh.sample_points_uniformly(85000).points) @ m[:3, :3].T + m[:3, 3]
    q = q[q[:, 1] > 0.905]
    cl = o3d.geometry.PointCloud(o3d.utility.Vector3dVector(q))
    views = []
    for e in [-0.14, 0.12]:
        eye = np.array([e, 1.2, 0])
        _, ids = cl.hidden_point_removal(eye, 20)
        sub = q[ids] + rng.normal(0, 0.001, (len(ids), 3))
        table = rng.uniform([-0.24, 0.879, 0.22], [0.24, 0.881, 0.70], (9000, 3))
        segment, level = table_segment(np.vstack([sub, table]), t + [0, 0.11, 0])
        result = fit(p, segment, level, eye)
        pose = np.array(result["patient_to_world_matrix"])
        assert qualifies(result) and agrees(pose, m), result
        assert not qualifies(dict(result, ambiguous_candidate=True))
        assert not qualifies(
            dict(result, observed_surface_inlier_fraction_within_5mm=0.58)
        )
        views.append(pose)
    assert agrees(*views)
    wrong = m.copy()
    wrong[0, 3] += 0.012
    assert not agrees(m, wrong)
    wrong[:3, :3] = yaw(0.2) @ m[:3, :3]
    wrong[:3, 3] = m[:3, 3]
    assert not agrees(m, wrong)
    print(
        "PASS: depth axes, missing data, table rejection, two noisy synthetic views and pose gates"
    )


if __name__ == "__main__":
    verify()
