"""Register a segmented printed-head depth cloud to the matching P002 print mesh.

Both the input cloud and the exported model must use metres. The input cloud
must already be expressed in the Unity world frame, with nearby furniture and
hands removed. The output is a candidate transform for independent validation.
"""
import argparse
import json
from pathlib import Path

import numpy as np
import open3d as o3d

REG = o3d.pipelines.registration
PRINT_PARTS = ("PrintedBaseP002", "PrintedHeadLeftP002", "PrintedHeadRightP002")


def load_print_mesh(resources, parts=PRINT_PARTS):
    mesh = o3d.geometry.TriangleMesh()
    for name in parts:
        data = (resources / (name + ".bytes")).read_bytes()
        vertex_count, index_count = np.frombuffer(data, dtype="<i4", count=2)
        vertices = np.frombuffer(data, dtype="<f4", count=3 * vertex_count, offset=8)
        indices = np.frombuffer(data, dtype="<i4", count=index_count,
                                offset=8 + 12 * vertex_count)
        part = o3d.geometry.TriangleMesh(
            o3d.utility.Vector3dVector(vertices.reshape(-1, 3)),
            o3d.utility.Vector3iVector(indices.reshape(-1, 3).copy()))
        mesh += part
    mesh.compute_vertex_normals()
    return mesh


def register_print(mesh, measured, voxel=.008):
    if not np.isfinite(np.asarray(measured.points)).all():
        raise ValueError("Point cloud contains non-finite coordinates")
    model = mesh.sample_points_uniformly(number_of_points=45000)
    # Fit measured→model because only a partial view of the print is expected.
    target = model.voxel_down_sample(voxel)
    source = measured.voxel_down_sample(voxel)
    if min(len(target.points), len(source.points)) < 100:
        raise ValueError("Insufficient points in the segmented print cloud")
    # The printed base rests on a horizontal table. Its assembly +Z direction
    # in the exported P002 frame supplies a gravity prior. Heading is unknown.
    # Column 3 of assembly_mm_to_p002_model_m in printed-assembly-export.json.
    local_up = np.array([0., .8081220356417686, .5890150893739514])
    local_up /= np.linalg.norm(local_up)
    world_up = np.array([0., 1., 0.])
    fine_source = measured.voxel_down_sample(.0025)
    fine_target = model.voxel_down_sample(.0025)
    fine_target.estimate_normals(o3d.geometry.KDTreeSearchParamHybrid(radius=.008, max_nn=40))

    def refine(initial):
        broad = REG.registration_icp(
            source, target, .055, initial, REG.TransformationEstimationPointToPoint(False),
            REG.ICPConvergenceCriteria(max_iteration=60))
        fine = REG.registration_icp(
            fine_source, fine_target, .012, broad.transformation,
            REG.TransformationEstimationPointToPlane(REG.HuberLoss(.003)),
            REG.ICPConvergenceCriteria(max_iteration=80))
        checked = REG.evaluate_registration(fine_source, fine_target, .005, fine.transformation)
        return checked

    # World-to-model initial rotations sweep heading while mapping measured
    # gravity onto the physical base normal. This avoids a mirrored/upside-down
    # solution from the largely symmetric head shell.
    axis = np.cross(world_up, local_up)
    angle = np.arctan2(np.linalg.norm(axis), np.dot(world_up, local_up))
    tilt = o3d.geometry.get_rotation_matrix_from_axis_angle(axis / np.linalg.norm(axis) * angle)
    candidates = []
    for heading in np.linspace(0, 2*np.pi, 24, endpoint=False):
        yaw = o3d.geometry.get_rotation_matrix_from_axis_angle(world_up * heading)
        initial = np.eye(4)
        initial[:3, :3] = tilt @ yaw
        initial[:3, 3] = target.get_center() - initial[:3, :3] @ source.get_center()
        fit = refine(initial)
        if np.dot(fit.transformation[:3,:3] @ world_up, local_up) >= np.cos(np.deg2rad(10)):
            candidates.append(fit)

    if not candidates:
        raise ValueError("No candidate fits the horizontal-base gravity prior")
    candidates.sort(key=lambda fit: (-fit.fitness, fit.inlier_rmse))
    best = candidates[0]
    # Ambiguous headings must be reported even when nearest-surface overlap
    # looks good. This is still a candidate for independent target checking.
    inverse = np.linalg.inv(best.transformation)
    ambiguous = False
    for alternative in candidates[1:]:
        if best.fitness - alternative.fitness > .03:
            break
        alternative_pose = np.linalg.inv(alternative.transformation)
        relative_rotation = inverse[:3,:3].T @ alternative_pose[:3,:3]
        rotation = np.degrees(np.arccos(np.clip((np.trace(relative_rotation)-1)/2,-1,1)))
        if rotation > 10 or np.linalg.norm(inverse[:3,3]-alternative_pose[:3,3]) > .015:
            ambiguous = True
            break
    return {
        "patient_to_world_matrix": inverse.tolist(),
        "observed_surface_inlier_fraction_within_5mm": best.fitness,
        "observed_surface_inlier_rmse_mm": best.inlier_rmse * 1000,
        "ambiguous_candidate": ambiguous,
        "assumes_horizontal_print_base": True,
        "candidate_only": True,
        "requires_independent_target_check": True,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("measured_cloud", type=Path)
    parser.add_argument("--resources", type=Path, default=Path(__file__).resolve().parents[1] / "unity" / "Assets" / "Resources")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    measured = o3d.io.read_point_cloud(str(args.measured_cloud))
    result = register_print(load_print_mesh(args.resources), measured)
    args.output.write_text(json.dumps(result, indent=2) + "\n")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
