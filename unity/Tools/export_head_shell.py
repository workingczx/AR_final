"""Place the CC0 full-head display shell in P002 metres without modifying P002."""
import argparse
import json
from pathlib import Path

import numpy as np


def export(head, manifest, output, report):
    with head.open('rb') as stream:
        count, index_count = np.fromfile(stream,dtype='<i4',count=2)
        vertices = np.fromfile(stream,dtype='<f4',count=count*3).reshape(-1,3)
        faces = np.fromfile(stream,dtype='<i4',count=index_count).reshape(-1,3)
    # LPS landmark chosen on the anterior midline of the published cropped volume.
    # The anterior boundary truncates the nose, so this is a display estimate.
    estimated_nose = np.array([-105.17578125,-329.70703125,-526.5])
    midline = vertices[np.abs(vertices[:,0]) < .012]
    nose = midline[midline[:,2].argmax()]
    relative = (vertices-nose)*.88
    lps = np.column_stack((relative[:,0],-relative[:,2],relative[:,1]))*1000+estimated_nose
    entry = json.loads(manifest.read_text())['entry_pose']
    basis = np.array(entry['camera_to_world_rotation']) @ np.diag([1,-1,1])
    patient = (lps-np.array(entry['tip_mm'])) @ basis * .001
    with output.open('wb') as stream:
        np.asarray([len(patient),faces.size],dtype='<i4').tofile(stream)
        patient.astype('<f4').tofile(stream)
        faces[:,[0,2,1]].astype('<i4').tofile(stream)
    report.write_text(json.dumps({
        'asset':'MakeHuman CC0 base head/neck crop', 'alignment':'visual only, not patient registration',
        'generic_nose_anchor_in_head_metres':nose.tolist(), 'estimated_p002_nose_lps_mm':estimated_nose.tolist(),
        'generic_shell_uniform_scale':.88, 'triangles':len(faces), 'p002_geometry_scale':1,
        'collision_geometry':'Original P002 BVHs, independent of head shell'
    },indent=2)+'\n')


if __name__ == '__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for arg in ('head','manifest','output','report'): p.add_argument(arg,type=Path)
    a=p.parse_args()
    export(a.head,a.manifest,a.output,a.report)
