"""Generate local P002 regional phantom candidates; no physical print validation implied."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import re

import numpy as np
from scipy import ndimage
from skimage.measure import marching_cubes
import trimesh

ROOT = Path(__file__).resolve().parents[1]


def read_nrrd(path):
    raw = path.read_bytes()
    header, payload = re.split(b'\r?\n\r?\n', raw, maxsplit=1)
    fields = dict(line.split(':', 1) for line in header.decode().splitlines()
                  if ':' in line and not line.startswith('#'))
    fields = {key: value.strip() for key, value in fields.items()}
    if tuple(fields.get(key) for key in ('type', 'encoding', 'endian', 'space')) != (
            'int16', 'gzip', 'little', 'left-posterior-superior'):
        raise ValueError('Expected a little-endian int16 gzip LPS NRRD')
    shape = tuple(map(int, fields['sizes'].split()))
    volume = np.frombuffer(gzip.decompress(payload), dtype='<i2').reshape(shape, order='F')
    parse = lambda value: np.array(re.findall(r'[-+.0-9eE]+', value), dtype=float)
    directions = parse(fields['space directions']).reshape(3, 3)
    spacing = np.diag(directions)
    if not np.allclose(directions, np.diag(spacing)) or np.any(spacing <= 0):
        raise ValueError('Only the verified positive axis-aligned P002 grid is supported')
    return volume, spacing, parse(fields['space origin'])


def model_mm_to_print_mm(lower_mm):
    """Unity LH XYZ -> physical printer RH XZY, preserving physical anatomy parity."""
    transform = np.eye(4)
    transform[:3, :3] = np.eye(3)[[0, 2, 1]]
    transform[:3, 3] = -np.asarray(lower_mm)[[0, 2, 1]]
    return transform


def mesh_for_print(model_mesh, lower_mm):
    printed = model_mesh.copy()
    printed.apply_transform(model_mm_to_print_mm(lower_mm))
    # Reflection reverses orientation; explicitly restore outward triangle winding.
    printed.fix_normals()
    return printed


def coordinate_transforms(manifest, lower_mm):
    entry = manifest['entry_pose']
    basis = np.array(entry['camera_to_world_rotation']) @ np.diag([1., -1., 1.])
    source_to_model = np.eye(4)
    source_to_model[:3, :3] = basis.T * .001
    source_to_model[:3, 3] = -basis.T @ np.array(entry['tip_mm']) * .001
    model_to_print = model_mm_to_print_mm(lower_mm)
    model_to_print[:3, :3] *= 1000.
    return {'convention': 'column homogeneous vectors; source LPS RH, Unity model LH, printer RH XZY',
            'print_axes': 'print X=model X; print Y=model Z (insertion); print Z=model Y (up)',
            'source_lps_mm_to_print_mm': (model_to_print @ source_to_model).tolist(),
            'source_lps_mm_to_model_m': source_to_model.tolist(),
            'model_m_to_print_mm': model_to_print.tolist(),
            'print_mm_to_model_m': np.linalg.inv(model_to_print).tolist()}


def source_airway(ct, seg, spacing, origin, manifest):
    entry = manifest['entry_pose']
    inward = np.array(entry['camera_to_world_rotation'])[:, 2]
    reference = np.array(manifest['entry_reference_mm'])
    grid = np.moveaxis(np.indices(ct.shape), 0, -1) * spacing + origin - reference
    longitudinal = grid @ inward
    radial2 = np.sum(grid * grid, axis=-1) - longitudinal * longitudinal
    roi = manifest['entry_roi']
    limits = roi['range_from_reference_mm']
    permitted = (ct < manifest['air_threshold_hu']) & (
        (seg == manifest['segmentation_label']) |
        ((longitudinal >= limits[0]) & (longitudinal <= limits[1]) &
         (radial2 <= roi['radius_mm'] ** 2)))
    components, _ = ndimage.label(permitted)
    reference_index = tuple(np.rint((reference-origin)/spacing).astype(int))
    component = components[reference_index]
    if component == 0:
        raise ValueError('Manifest reference is not inside permitted CT air')
    return components == component


def resample_airway(airway, spacing, origin, manifest, lower, upper, pitch):
    count = np.rint((upper-lower)/pitch).astype(int)
    if not np.allclose(count*pitch, upper-lower):
        raise ValueError('Block dimensions must be exact multiples of voxel pitch')
    axes = [lower[i] + (np.arange(count[i])+.5)*pitch for i in range(3)]
    model_mm = np.stack(np.meshgrid(*axes, indexing='ij'), axis=-1)
    basis = np.array(manifest['entry_pose']['camera_to_world_rotation']) @ np.diag([1., -1., 1.])
    source_mm = model_mm @ basis.T + np.array(manifest['entry_pose']['tip_mm'])
    voxel = ((source_mm-origin)/spacing).reshape(-1, 3).T
    return ndimage.map_coordinates(airway.astype(np.uint8), voxel, order=0,
                                  mode='constant', cval=0, prefilter=False).reshape(tuple(count)).astype(bool)


def build_phantom(cavity, lower_mm, pitch_mm, entry_radius_mm=3., entry_end_mm=2.,
                  wall_mm=3., socket_diameter_mm=3.4, socket_depth_mm=5.,
                  landmark_radius_mm=1.5):
    """Subtract air and assembly features from a block; source coordinates stay fixed."""
    lower = np.asarray(lower_mm, dtype=float)
    upper = lower + np.array(cavity.shape)*pitch_mm
    if (cavity.ndim != 3 or pitch_mm <= 0 or wall_mm <= 0 or
            entry_radius_mm <= 0 or socket_diameter_mm <= 0 or
            landmark_radius_mm <= 0 or socket_depth_mm <= 0):
        raise ValueError('Positive physical dimensions and a 3-D cavity are required')
    if not (lower[0] < 0 < upper[0] and lower[1] < 0 < upper[1] and lower[2] < 0 < upper[2]):
        raise ValueError('Block must enclose the model entry and x=0 split plane')
    if not np.isclose(-lower[0]/pitch_mm, round(-lower[0]/pitch_mm)):
        raise ValueError('The x=0 split must fall on a voxel boundary')
    axes = [lower[i] + (np.arange(cavity.shape[i])+.5)*pitch_mm for i in range(3)]
    x, y, z = np.meshgrid(*axes, indexing='ij', sparse=True)
    # Preserve a solid perimeter at side/rear crop planes. The front is deliberately open.
    inner = ((x >= lower[0]+wall_mm) & (x <= upper[0]-wall_mm) &
             (y >= lower[1]+wall_mm) & (y <= upper[1]-wall_mm) & (z <= upper[2]-wall_mm))
    regional = cavity & inner
    bore = np.broadcast_to((x*x+y*y <= entry_radius_mm**2) & (z <= entry_end_mm), cavity.shape)
    overlap = int(np.count_nonzero(regional & bore))
    if not overlap:
        raise ValueError('The entry bore does not intersect the selected CT airway')
    labels, _ = ndimage.label(regional | bore)
    seed = (np.abs(axes[0]).argmin(), np.abs(axes[1]).argmin(), 0)
    opened = labels == labels[seed]
    if not labels[seed]:
        raise ValueError('The entry seed does not reach the exterior face')
    material = ~opened
    # Asymmetric dowel layout prevents an accidental 180-degree half alignment.
    offset = max(5., wall_mm+socket_diameter_mm/2+1.)
    socket_centers = [[0., lower[1]+offset, lower[2]+offset],
                      [0., upper[1]-offset, lower[2]+offset],
                      [0., lower[1]+offset, upper[2]-offset-2.]]
    socket_masks = np.zeros_like(material)
    for center in socket_centers:
        socket_masks |= ((np.abs(x) <= socket_depth_mm) &
                         ((y-center[1])**2+(z-center[2])**2 <= (socket_diameter_mm/2)**2))
    if np.any(socket_masks & opened):
        raise ValueError('Dowel sockets intersect the airway; enlarge the block or margin')
    material &= ~socket_masks
    # Three top-face and one right-face hemisphere bottoms are probe targets.
    margin = max(5., landmark_radius_mm+wall_mm)
    features = [([-1, 1, -1], 1), ([1, 1, -1], 1), ([-1, 1, 1], 1), ([1, -1, 1], 0)]
    landmarks = []
    for i, (sides, normal_axis) in enumerate(features):
        center = np.where(np.array(sides) < 0, lower+margin, upper-margin)
        center[normal_axis] = upper[normal_axis]
        cut = ((x-center[0])**2+(y-center[1])**2+(z-center[2])**2 <= landmark_radius_mm**2)
        if np.any(cut & (opened | socket_masks)):
            raise ValueError('Registration dimple intersects a cavity or socket')
        material &= ~cut
        point = center.copy()
        point[normal_axis] -= landmark_radius_mm
        landmarks.append({'id': f'P{i+1}', 'description': 'deepest point of hemispherical probe dimple',
                          'face': 'model +Y' if normal_axis == 1 else 'model +X',
                          'model_m': (point*.001).tolist(), 'print_mm': (point-lower)[[0, 2, 1]].tolist(),
                          'sphere_center_model_mm': center.tolist(), 'radius_mm': landmark_radius_mm})
    return {'material': material, 'opened_airway': opened, 'origin_mm': lower+pitch_mm/2,
            'lower_mm': lower, 'upper_mm': upper, 'pitch_mm': pitch_mm,
            'landmarks': landmarks,
            'report': {'airway_components_after_opening': int(ndimage.label(opened)[1]),
                       'entry_overlap_voxels': overlap,
                       'discarded_disconnected_air_voxels': int(np.count_nonzero(regional & ~opened)),
                       'side_rear_crop_margin_mm': wall_mm,
                       'side_rear_trimmed_air_voxels': int(np.count_nonzero(cavity & ~inner)),
                       'entry_access_bore_radius_mm': entry_radius_mm,
                       'entry_access_bore_end_model_z_mm': entry_end_mm,
                       'dowel_socket_diameter_mm': socket_diameter_mm,
                       'dowel_socket_depth_per_half_mm': socket_depth_mm,
                       'dowel_socket_centers_model_mm': socket_centers}}


def mesh_halves(result, max_floating_mm3=.25):
    masks = result['material']
    pitch = result['pitch_mm']
    x = result['origin_mm'][0] + np.arange(masks.shape[0])*pitch
    output = {}
    removed_volumes = {}
    for name, half in [('left', x < 0), ('right', x >= 0)]:
        solid = masks & half[:, None, None]
        components, _ = ndimage.label(solid)
        counts = np.bincount(components.ravel())
        counts[0] = 0
        largest = counts.argmax()
        removed = solid & (components != largest)
        volume = float(np.count_nonzero(removed)*pitch**3)
        if volume > max_floating_mm3+1e-9:
            raise ValueError(f'{name} half contains {volume:.3f} mm3 detached material; review anatomy before cleanup')
        solid &= ~removed
        result['material'][removed] = False
        result['opened_airway'][removed] = True
        removed_volumes[name] = volume
        vertices, faces, _, _ = marching_cubes(np.pad(solid, 1).astype(np.float32), .5,
                                              spacing=(pitch,)*3, allow_degenerate=False)
        vertices += result['origin_mm']-pitch
        mesh = trimesh.Trimesh(vertices=vertices, faces=faces, process=False)
        mesh.fix_normals()
        output[name] = mesh
    result['report']['floating_material_removed_mm3'] = removed_volumes
    result['report']['maximum_allowed_floating_mm3_per_half'] = max_floating_mm3
    return output


def vertex_manifold(mesh):
    """Every closed-surface vertex must have one circular triangle link."""
    links = [[] for _ in range(len(mesh.vertices))]
    for a, b, c in mesh.faces:
        links[a].append((int(b), int(c)))
        links[b].append((int(c), int(a)))
        links[c].append((int(a), int(b)))
    for edges in links:
        if not edges:
            return False
        adjacency = {}
        for a, b in edges:
            adjacency.setdefault(a, []).append(b)
            adjacency.setdefault(b, []).append(a)
        if any(len(neighbors) != 2 for neighbors in adjacency.values()):
            return False
        visited = set()
        pending = [next(iter(adjacency))]
        while pending:
            node = pending.pop()
            if node not in visited:
                visited.add(node)
                pending.extend(adjacency[node])
        if len(visited) != len(adjacency):
            return False
    return True


def validate_mesh(mesh):
    report = {'watertight': bool(mesh.is_watertight),
              'vertex_manifold': bool(vertex_manifold(mesh)),
              'consistent_winding': bool(mesh.is_winding_consistent),
              'volume_mm3': float(mesh.volume), 'vertices': len(mesh.vertices),
              'triangles': len(mesh.faces), 'bounds_mm': mesh.bounds.tolist()}
    if not all(report[key] for key in ('watertight', 'vertex_manifold', 'consistent_winding')) or mesh.volume <= 0:
        raise ValueError(f'Output is not a closed positive-volume manifold: {report}')
    return report


def realize_landmarks(meshes, result):
    """Intersect each probe axis with the exported design surface, not an ideal sphere."""
    triangles = np.concatenate([mesh.triangles for mesh in meshes.values()])
    output = []
    for index, nominal in enumerate(result['landmarks']):
        row = dict(nominal)
        axis = 1 if row['face'] == 'model +Y' else 0
        other = [i for i in range(3) if i != axis]
        center = np.array(row['sphere_center_model_mm'])
        a, b, c = triangles[:, 0], triangles[:, 1], triangles[:, 2]
        u, v = b[:, other]-a[:, other], c[:, other]-a[:, other]
        q = center[other]-a[:, other]
        determinant = u[:, 0]*v[:, 1]-u[:, 1]*v[:, 0]
        safe = np.abs(determinant) > 1e-10
        alpha = np.divide(q[:, 0]*v[:, 1]-q[:, 1]*v[:, 0], determinant,
                          out=np.full(len(a), np.nan), where=safe)
        beta = np.divide(u[:, 0]*q[:, 1]-u[:, 1]*q[:, 0], determinant,
                         out=np.full(len(a), np.nan), where=safe)
        hit = safe & (alpha >= -1e-6) & (beta >= -1e-6) & (alpha+beta <= 1+1e-6)
        if not hit.any():
            raise ValueError('Registration probe axis misses the generated surface')
        depth = (a[:, axis]+alpha*(b[:, axis]-a[:, axis])+beta*(c[:, axis]-a[:, axis]))[hit].max()
        point = center.copy()
        point[axis] = depth
        row['nominal_model_m'] = row['model_m']
        row['model_m'] = (point*.001).tolist()
        row['print_mm'] = (point-result['lower_mm'])[[0, 2, 1]].tolist()
        row['mesh_target_deviation_mm'] = float(np.linalg.norm(point-np.array(row['nominal_model_m'])*1000))
        row['target_definition'] = 'first mesh intersection along face-normal probe axis at designed dimple center'
        row['physical_surface_error_mm'] = None
        row['role'] = 'fit' if index < 3 else 'check'
        output.append(row)
    return output


def write_preview(result, meshes, path):
    import matplotlib
    matplotlib.use('Agg')
    import matplotlib.pyplot as plt
    from mpl_toolkits.mplot3d.art3d import Poly3DCollection
    from matplotlib.colors import to_rgb
    figure = plt.figure(figsize=(13, 6), facecolor='#f4f7fa')
    ax = figure.add_subplot(121, projection='3d', computed_zorder=False)
    colors = {'left': '#709cb9', 'right': '#c0d4df'}
    for name, mesh in meshes.items():
        # Move each half outward only in the illustration; STL frames are unchanged.
        shift = np.array([-12. if name == 'left' else 12., 0., 0.])
        triangles = mesh.triangles + shift
        light = np.array([.5, -.5, 1.]); light /= np.linalg.norm(light)
        shading = .5 + .5*np.maximum(0, mesh.face_normals @ light)
        face_colors = np.array(to_rgb(colors[name]))[None, :]*shading[:, None]
        ax.add_collection3d(Poly3DCollection(triangles, facecolor=face_colors, linewidth=0,
                                           edgecolor='none', alpha=1., zorder=1))
        for row in result['landmarks']:
            point = np.array(row['print_mm'])
            if (row['model_m'][0] < 0) == (name == 'left'):
                point += shift
                ax.scatter(*point, color='#d84f41', s=26, depthshade=False, zorder=10)
                ax.text(*point, row['id'], fontsize=9, color='#942a23', zorder=11)
    lo = np.zeros(3)
    hi = (result['upper_mm']-result['lower_mm'])[[0, 2, 1]]
    ax.set(xlim=(lo[0]-14, hi[0]+14), ylim=(lo[1]-3, hi[1]+3), zlim=(lo[2]-3, hi[2]+3),
           xlabel='Print X (mm)', ylabel='Print Y: insertion (mm)', zlabel='Print Z: up (mm)')
    ax.view_init(elev=25, azim=-55)
    ax.set_box_aspect((hi-lo)*[1.4, 1., 1.])
    ax.set_title('RH printer meshes; probe labels shown through material', fontsize=11)
    cut = figure.add_subplot(122)
    idx = int(np.abs(result['origin_mm'][0]+np.arange(result['material'].shape[0])*result['pitch_mm']).argmin())
    cut.imshow(result['material'][idx], origin='lower', extent=[lo[1], hi[1], lo[2], hi[2]],
               cmap='Blues', vmin=0, vmax=1, interpolation='nearest')
    cut.contour(result['opened_airway'][idx], levels=[.5], colors=['#da7044'], linewidths=.7,
                extent=[lo[1], hi[1], lo[2], hi[2]])
    cut.annotate('Engineered entry opening', xy=(1, -result['lower_mm'][1]), xytext=(7, 6),
                 arrowprops={'arrowstyle':'->','color':'#b54824'}, color='#b54824', fontsize=9)
    cut.set(xlabel='Print Y: insertion (mm)', ylabel='Print Z: up (mm)', title='Mating-plane cut: white cavity / blue material')
    figure.suptitle('P002 regional phantom candidate — physical print and scope fit pending', fontsize=14, weight='bold')
    dimensions = ' x '.join(f'{value:g}' for value in hi-lo)
    figure.text(.5, .015, dimensions+' mm assembly | engineered entry and sockets | P1-P3 fit; P4 held-out check',
                ha='center', fontsize=10)
    figure.tight_layout(rect=(0,.04,1,.94))
    figure.savefig(path, dpi=160)
    plt.close(figure)


def _positive_finite(value, name):
    value = float(value)
    if not np.isfinite(value) or value <= 0:
        raise ValueError(f'{name} must be finite and positive')
    return value


def clearance_report(result, scope_radius_mm, length_mm=16.8):
    scope_radius_mm = _positive_finite(scope_radius_mm, 'scope radius')
    length_mm = _positive_finite(length_mm, 'route length')
    pitch = _positive_finite(result['pitch_mm'], 'voxel pitch')
    air = result['opened_airway']
    distances = ndimage.distance_transform_edt(np.pad(air, 1), sampling=pitch)[1:-1, 1:-1, 1:-1]
    z = np.arange(0., length_mm + pitch/4, pitch/2)
    route = np.column_stack((np.zeros_like(z), np.zeros_like(z), z))
    idx = ((route-result['origin_mm'])/pitch).T
    clearance = ndimage.map_coordinates(distances, idx, order=0, mode='constant', cval=0)
    conservative = np.maximum(0, clearance-np.sqrt(3)*pitch)
    fails = np.where(conservative < scope_radius_mm)[0]
    return {'method': 'voxel EDT at straight model +Z samples; subtract one voxel diagonal',
            'scope_radius_requested_mm': scope_radius_mm,
            'route_length_mm': float(z[-1]), 'minimum_clearance_lower_estimate_mm': float(conservative.min()),
            'first_radius_failure_z_mm': float(z[fails[0]]) if len(fails) else None,
            'straight_route_radius_check_passes': not bool(len(fails)),
            'sample_z_mm': z.tolist(), 'clearance_lower_estimate_mm': conservative.tolist(),
            'limitations': 'Voxel estimate only; not a rigid swept-shaft, surface-distance, manufacturing, or physical fit validation.'}


def prepare(args):
    _positive_finite(args.scope_radius, 'scope radius')
    _positive_finite(args.pitch, 'voxel pitch')
    manifest = json.loads(args.manifest.read_text())
    ct_path, seg_path = args.dataset/'images/P002_img.nrrd', args.dataset/'labels/P002_seg.nrrd'
    ct, spacing, origin = read_nrrd(ct_path)
    seg, seg_spacing, seg_origin = read_nrrd(seg_path)
    if ct.shape != seg.shape or not np.allclose(spacing, seg_spacing) or not np.allclose(origin, seg_origin):
        raise ValueError('CT and segmentation physical grids disagree')
    if not np.allclose(spacing, manifest['ct_spacing_mm'], atol=1e-6):
        raise ValueError('CT spacing does not match the demo manifest')
    lower, upper = np.array(args.lower, dtype=float), np.array(args.upper, dtype=float)
    airway = source_airway(ct, seg, spacing, origin, manifest)
    sampled = resample_airway(airway, spacing, origin, manifest, lower, upper, args.pitch)
    result = build_phantom(sampled, lower, args.pitch, args.entry_radius, args.entry_end,
                           args.wall, args.socket_diameter, args.socket_depth, args.landmark_radius)
    meshes = mesh_halves(result, args.max_floating_mm3)
    args.output.mkdir(parents=True, exist_ok=True)
    result['landmarks'] = realize_landmarks(meshes, result)
    print_meshes = {name: mesh_for_print(mesh, lower) for name, mesh in meshes.items()}
    write_preview(result, print_meshes, args.output/'print-preview.png')
    mesh_reports = {}
    for name, mesh in meshes.items():
        mesh_reports[name] = validate_mesh(mesh)
        printed = print_meshes[name]
        mesh_reports[name]['print_frame'] = validate_mesh(printed)
        target = args.output/f'p002-regional-{name}.stl'
        printed.export(target)
        # Validate the actual exported file after welding STL's duplicated triangle vertices.
        loaded = trimesh.load_mesh(target, process=True)
        mesh_reports[name]['exported_stl'] = validate_mesh(loaded)
    transforms = coordinate_transforms(manifest, lower)
    landmarks = {'schema': 'ar-final-print-landmarks-v2', 'units': 'model_m=metres; print_mm=millimetres',
                 'physical_status': 'UNMEASURED physical seats; model_m targets are realized mesh intersections',
                 'registration': 'Use P1-P3 to fit; reserve P4 as an independent check. Do not fit P4.',
                 'voxel_pitch_mm': args.pitch,
                 'landmarks': result['landmarks'], 'transforms': transforms}
    (args.output/'landmarks.json').write_text(json.dumps(landmarks, indent=2)+'\n')
    report = {'status': 'GEOMETRY_CHECKED_CANDIDATE_PHYSICAL_VALIDATION_PENDING',
              'dataset': manifest['dataset'], 'source': manifest['source'],
              'source_sha256': {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in (ct_path, seg_path)},
              'manifest_sha256': hashlib.sha256(args.manifest.read_bytes()).hexdigest(),
              'source_spacing_mm': spacing.tolist(), 'resample_pitch_mm': args.pitch,
              'assembly_bounds_model_mm': [lower.tolist(), upper.tolist()],
              'printed_assembly_dimensions_mm': (upper-lower)[[0, 2, 1]].tolist(),
              'transforms': transforms, 'construction': result['report'], 'meshes': mesh_reports,
              'clearance': clearance_report(result, args.scope_radius),
              'pending': ['Printer, material, nozzle/layer settings, shrinkage and tolerances',
                          'Manual CT review of entry and regional trim; access bore is engineered',
                          'Real scope diameter, swept-shaft fit, surface finishing and insertion trial',
                          'Physical landmark probing, registration residual and headset alignment'],
              'limitations': ['Regional one-passage block; not a complete head or anatomically faithful exterior',
                             'Air threshold and label/ROI restriction inherit artificial crop boundaries',
                             '3 mm default wall is a side/rear crop margin, not a certified minimum anatomical wall',
                             'Internal thin septa and surface stair steps need slicer and physical inspection',
                             'No clinical, sterile, or surgical use validation']}
    (args.output/'print-report.json').write_text(json.dumps(report, indent=2)+'\n')
    print(json.dumps({'output': str(args.output), 'status': report['status'],
                      'dimensions_mm': report['printed_assembly_dimensions_mm'],
                      'mesh_triangles': {key: value['triangles'] for key, value in mesh_reports.items()},
                      'clearance_passes': report['clearance']['straight_route_radius_check_passes']}, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('dataset', type=Path, help='Extracted NasalSeg directory containing images/ and labels/')
    parser.add_argument('--manifest', type=Path, default=ROOT/'python-demo/assets-p002/manifest.json')
    parser.add_argument('--output', type=Path, default=ROOT/'generated/print-p002')
    parser.add_argument('--pitch', type=float, default=.4, help='Resampling voxel mm; does not add source resolution')
    parser.add_argument('--lower', nargs=3, type=float, default=[-24., -24., -4.])
    parser.add_argument('--upper', nargs=3, type=float, default=[24., 24., 36.])
    parser.add_argument('--wall', type=float, default=3., help='Preserved side/rear block margin in mm')
    parser.add_argument('--entry-radius', type=float, default=3.)
    parser.add_argument('--entry-end', type=float, default=2., help='Engineered bore end in model Z mm')
    parser.add_argument('--socket-diameter', type=float, default=3.4)
    parser.add_argument('--socket-depth', type=float, default=5.)
    parser.add_argument('--landmark-radius', type=float, default=1.5)
    parser.add_argument('--max-floating-mm3', type=float, default=.25, help='Maximum small detached material removal per half; reported explicitly')
    parser.add_argument('--scope-radius', type=float, default=.8, help='Voxel clearance probe, not real scope certification')
    prepare(parser.parse_args())
