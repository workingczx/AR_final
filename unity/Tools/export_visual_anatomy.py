"""Build optional display-only P002 surfaces from the existing public NasalSeg data."""
import argparse
import json
import struct
import sys
from pathlib import Path
from zipfile import ZipFile

import numpy as np
import open3d as o3d
from scipy.ndimage import binary_closing, binary_fill_holes, gaussian_filter, label
from scipy.sparse import coo_matrix
from skimage.measure import marching_cubes

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'python-demo'))
from check_nasalseg import numbers, read_volume


def bounded_smooth(vertices, faces, bound=.0003):
    edges = np.concatenate((faces[:, [0, 1]], faces[:, [1, 2]], faces[:, [2, 0]]))
    edges = np.unique(np.sort(edges, axis=1), axis=0)
    a, b = edges.T
    adjacency = coo_matrix((np.ones(2*len(a)), (np.r_[a,b], np.r_[b,a])),
                           shape=(len(vertices),)*2).tocsr()
    degree = np.maximum(1, np.asarray(adjacency.sum(axis=1)))
    pos = vertices.copy()
    for gain in (.34, -.35)*6:
        pos += gain * (adjacency @ pos / degree - pos)
    delta = pos-vertices
    length = np.linalg.norm(delta,axis=1)
    return vertices + delta*np.minimum(1,bound/np.maximum(length,1e-9))[:,None]


def export(archive, source, output, report):
    manifest = json.loads((source/'manifest.json').read_text())
    entry = manifest['entry_pose']
    basis = np.array(entry['camera_to_world_rotation']) @ np.diag([1,-1,1])
    tip = np.array(entry['tip_mm'])
    with ZipFile(archive) as z:
        ct, header = read_volume(z,'images/P002_img.nrrd')
    axes = numbers(header['space directions']).reshape(3,3)
    origin = numbers(header['space origin'])
    spacing = np.linalg.norm(axes,axis=1)
    if not np.allclose(axes,np.diag(spacing)):
        raise ValueError('Unexpected P002 CT axes')

    def coordinates(points):
        return (points-tip) @ basis * .001

    def airway(name):
        mesh = o3d.io.read_triangle_mesh(str(source/f'{name}.ply'))
        vertices = coordinates(np.asarray(mesh.vertices))
        faces = np.asarray(mesh.triangles)[:,[0,2,1]]
        smooth = bounded_smooth(vertices,faces)
        return vertices,smooth,faces

    def surface(mask, sigma):
        field = gaussian_filter(mask.astype(np.float32),sigma/spacing)
        v,f,_,_ = marching_cubes(field,.5,allow_degenerate=False)
        vertices = coordinates(v@axes+origin)
        faces = f[:,[0,2,1]]
        mesh = o3d.geometry.TriangleMesh(o3d.utility.Vector3dVector(vertices),
                                        o3d.utility.Vector3iVector(faces))
        reduced = mesh.simplify_quadric_decimation(42000,boundary_weight=5)
        reduced.remove_degenerate_triangles()
        return np.asarray(reduced.vertices).copy(),np.asarray(reduced.triangles).copy()

    # No padding: the borders remain the actual crop, without fabricated caps.
    body_labels,_ = label(ct > -300)
    size = np.bincount(body_labels.ravel())
    size[0] = 0
    body = body_labels == size.argmax()
    closed = binary_closing(np.pad(body,2,mode='edge'),iterations=2)[2:-2,2:-2,2:-2]
    envelope = surface(binary_fill_holes(closed),1.05)
    bone_labels,_ = label((ct > 450) & body)
    components = np.bincount(bone_labels.ravel()) >= 90
    components[0] = False
    dense = surface(components[bone_labels],.60)
    before,baseline,faces = airway('baseline')
    modified_before,modified,changed_faces = airway('modified')
    assert np.array_equal(faces,changed_faces)
    displacement = [float(np.linalg.norm(a-b,axis=1).max()*1000)
                    for a,b in [(before,baseline),(modified_before,modified)]]
    assert max(displacement) <= .300001

    with output.open('wb') as stream:
        stream.write(b'V4P2')
        def write(values,dtype): stream.write(np.asarray(values,dtype=dtype).tobytes())
        for vertices in (baseline,modified):
            write([len(vertices)],'<i4')
            write(vertices,'<f4')
        for vertices,triangles in (envelope,dense):
            write([len(vertices),len(triangles)*3],'<i4')
            write(vertices,'<f4')
            write(triangles,'<i4')
    report.write_text(json.dumps({
        'sample': 'NasalSeg v2 / P002', 'ct_dimensions': list(ct.shape),
        'ct_voxel_support_mm': (np.array(ct.shape)*spacing).tolist(),
        'whole_head_coverage': False, 'airway_display_displacement_max_mm': displacement,
        'paired_unchanged_airway_topology': True, 'envelope_triangle_count': len(envelope[1]),
        'high_density_triangle_count': len(dense[1]), 'high_density_threshold_hu': 450,
        'collision_input': 'Original P002.bytes BVHs are read unchanged'
    },indent=2)+'\n')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    for name in ('archive','source','output','report'): p.add_argument(name,type=Path)
    args = p.parse_args()
    export(args.archive,args.source,args.output,args.report)
