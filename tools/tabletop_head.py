"""Partial-view alignment for the stationary P002 assembly on a level table."""
import numpy as np
import open3d as o3d
from scipy.spatial import cKDTree
from scipy.spatial.transform import Rotation


def table_segment(pts, center, radius=0.37):
    nearby = pts[np.linalg.norm(pts - center, axis=1) < radius]
    heights = nearby[:, 1]
    if len(heights) < 400 or np.ptp(heights) < 0.17:
        raise ValueError("No table and head in view")
    bins = np.arange(heights.min(), heights.max() + 0.01, 0.01)
    counts, _ = np.histogram(heights, bins)
    level = bins[counts.argmax()] + 0.005
    above = nearby[(heights > level + 0.025) & (heights < level + 0.26)]
    if len(above) < 350:
        raise ValueError("Insufficient points above the table")
    pt = o3d.geometry.PointCloud(o3d.utility.Vector3dVector(above)).voxel_down_sample(
        0.005
    )
    labels = np.array(pt.cluster_dbscan(eps=0.019, min_points=6))
    arr = np.asarray(pt.points)
    choices = []
    for k in np.unique(labels):
        a = arr[labels == k]
        if k < 0 or len(a) < 350 or np.ptp(a[:, 1]) < 0.14:
            continue
        if abs(a[:, 1].max() - level - 0.241) > 0.035:
            continue
        if np.ptp(a[:, [0, 2]], axis=0).max() > 0.31:
            continue
        choices.append(a)
    if len(choices) > 1:
        raise ValueError("Multiple possible heads")
    if choices:
        return choices[0], level
    raise ValueError("no print found")


def prepare(mesh):
    """Build a template centered at table height below the upper shell."""
    o3d.utility.random.seed(7)
    sampled = mesh.sample_points_uniformly(130000, use_triangle_normal=True)
    up = np.array([0.0, 0.8081220356417686, 0.5890150893739514])
    tilt = Rotation.from_rotvec([-np.arctan2(up[2], up[1]), 0, 0]).as_matrix()
    low = np.min(np.asarray(mesh.vertices) @ up)
    xyz = np.asarray(sampled.points) @ tilt.T
    head = xyz[xyz[:, 1] > low + 0.11].mean(0)
    head[1] = low
    model = xyz - head
    normal = np.asarray(sampled.normals) @ tilt.T
    scene = o3d.t.geometry.RaycastingScene()
    scene.add_triangles(o3d.t.geometry.TriangleMesh.from_legacy(mesh))
    return cKDTree(model), normal, tilt, head, scene


def yaw(a):
    c, s = np.cos(a), np.sin(a)
    return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])


def fit(prepared, sub, level, eye):
    tree, normal, tilt, head, scene = prepared
    look = (sub.mean(0) - eye) * [1, 0, 1]
    if np.linalg.norm(look) < 0.04:
        raise ValueError("Look at the print from the side or front")
    look /= np.linalg.norm(look)
    obs = sub[sub[:, 1] > level + 0.11].mean(0) + look * 0.05
    candidates = []
    thin = sub[:: max(1, len(sub) // 400)]
    for a in np.linspace(0, 2 * np.pi, 24, endpoint=False):
        t = obs.copy()
        t[1] = level - 0.007
        for it in range(28):
            q = ((thin if it < 22 else sub) - t) @ yaw(a)
            d, i = tree.query(q)
            n = normal[i]
            err = np.sum(n * (q - tree.data[i]), axis=1)
            w = np.minimum(1, 0.006 / (d + 1e-7)) * (d < 0.04)
            jac = np.column_stack(
                (-n @ yaw(a).T, q[:, 0] * n[:, 2] - q[:, 2] * n[:, 0])
            )
            lhs = jac.T * w
            dx = np.linalg.solve(lhs @ jac + np.diag([1, 5, 1, 0.008]), -lhs @ err)
            t += np.clip(dx[:3], -0.012, 0.012)
            t[1] = np.clip(t[1], level - 0.018, level + 0.007)
            a += np.clip(dx[3], -0.18, 0.18)
            if it > 22 and np.linalg.norm(dx) < 1e-4:
                break
        w = np.eye(4)
        w[:3, :3] = yaw(a) @ tilt
        w[:3, 3] = t - yaw(a) @ head
        candidates.append(w)
    # Evaluate against triangles rather than nearest randomly sampled vertices.
    poses = np.asarray(candidates)
    q = (sub[None, :, :] - poses[:, None, :3, 3]) @ poses[:, :3, :3]
    distances = scene.compute_distance(o3d.core.Tensor(q.astype("float32"))).numpy()
    # Reject impossible orientations for which a different part of the print
    # would have blocked the observed surface from the depth camera.
    origins = np.einsum("ki,kij->kj", eye - poses[:, :3, 3], poses[:, :3, :3])[
        :, None, :
    ]
    rays = np.concatenate([np.broadcast_to(origins, q.shape), q - origins], axis=-1)
    hit = scene.cast_rays(o3d.core.Tensor(rays.astype("float32")))["t_hit"].numpy()
    visibility = np.abs(hit - 1) * np.linalg.norm(q - origins, axis=2)
    costs = np.minimum(0.025, distances).mean(1) + 0.5 * np.minimum(
        0.04, visibility
    ).mean(1)
    order = np.argsort(costs)
    i = order[0]
    best = poses[i]
    ambiguous = False
    for j in order[1:]:
        if costs[j] - costs[i] > 0.001:
            break
        angle = Rotation.from_matrix(best[:3, :3].T @ poses[j, :3, :3]).magnitude()
        if (
            angle > np.deg2rad(10)
            or np.linalg.norm(best[:3, 3] - poses[j, :3, 3]) > 0.015
        ):
            ambiguous = True
            break
    d = distances[i]
    inliers = d <= 0.005
    return {
        "patient_to_world_matrix": best.tolist(),
        "observed_surface_inlier_fraction_within_5mm": float(inliers.mean()),
        "observed_surface_inlier_rmse_mm": float(
            np.sqrt(np.mean(d[inliers] ** 2)) * 1000
        )
        if inliers.any()
        else 999.0,
        "median_distance_mm": float(np.median(d) * 1000),
        "visible_fraction_within_20mm": float((visibility[i] < 0.020).mean()),
        "ambiguous_candidate": ambiguous,
        "table_height_m": float(level),
        "points": len(sub),
        "candidate_only": True,
        "requires_independent_target_check": True,
    }
