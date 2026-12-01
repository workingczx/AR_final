"""Extract an unregistered head/neck reference from the MakeHuman CC0 base OBJ."""
import argparse
from pathlib import Path

import numpy as np


def export(source, destination):
    vertices, faces = [], []
    group = ''
    for line in source.read_text().splitlines():
        parts = line.split()
        if not parts:
            continue
        if parts[0] == 'v':
            vertices.append(tuple(map(float,parts[1:4])))
        elif parts[0] == 'g':
            group = parts[1]
        elif parts[0] == 'f' and group == 'body':
            polygon = [int(i.split('/')[0])-1 for i in parts[1:]]
            if all(vertices[i][1] >= 5.84 for i in polygon):
                faces.extend((polygon[0],polygon[i],polygon[i+1]) for i in range(1,len(polygon)-1))
    used, indices = np.unique(np.asarray(faces),return_inverse=True)
    points = np.asarray(vertices)[used]
    points -= (points.min(0)+points.max(0))/2
    points *= .1
    with destination.open('wb') as stream:
        stream.write(np.asarray([len(points),len(indices)],dtype='<i4').tobytes())
        stream.write(points.astype('<f4').tobytes())
        stream.write(indices.astype('<i4').tobytes())


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source',type=Path)
    parser.add_argument('output',type=Path)
    args = parser.parse_args()
    export(args.source,args.output)
