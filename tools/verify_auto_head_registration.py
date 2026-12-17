from pathlib import Path
import numpy as np
import open3d as o3d
from auto_head_registration import load_print_mesh, register_print

o3d.utility.random.seed(27)
rng = np.random.default_rng(27)
resources = Path(__file__).resolve().parents[1] / "unity" / "Assets" / "Resources"
mesh = load_print_mesh(resources)
cases = [
    ((.22,-.38,.7), (.6,1.3,.1)),
    ((-.3,.44,-.55), (.55,1.12,-.03)),
    ((.4,.1,.2), (-.1,1.25,-.06)),
]
for angles, view in cases:
    model = mesh.sample_points_uniformly(40000)
    known = np.eye(4)
    world_up = np.array([0.,1.,0.])
    local_up = np.array([0.,.8081220356417686,.5890150893739514])
    axis = np.cross(local_up,world_up)
    angle = np.arctan2(np.linalg.norm(axis),np.dot(local_up,world_up))
    tilt = mesh.get_rotation_matrix_from_axis_angle(axis/np.linalg.norm(axis)*angle)
    known[:3,:3] = mesh.get_rotation_matrix_from_axis_angle(world_up*angles[2]) @ tilt
    known[:3,3] = [.25,.91,-.42]
    model.transform(known)
    _, visible = model.hidden_point_removal(view, 20)
    observed = model.select_by_index(visible)
    points = np.asarray(observed.points)
    points[:] += rng.normal(0,.0008,points.shape)
    result = register_print(mesh, observed)
    estimated = np.array(result["patient_to_world_matrix"])
    error = np.linalg.inv(known) @ estimated
    rotation = np.degrees(np.arccos(np.clip((np.trace(error[:3,:3])-1)/2,-1,1)))
    translation = np.linalg.norm(error[:3,3])*1000
    print(f"points={len(points)} offset={translation:.3f} mm rotation={rotation:.3f} deg overlap={result['observed_surface_inlier_fraction_within_5mm']:.3f}")
    assert translation < 5 and rotation < 3
