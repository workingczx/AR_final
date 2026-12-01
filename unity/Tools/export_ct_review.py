"""Create compact original-CT slice atlases for the NasalSeg P002 review panel."""
import argparse
import json
import sys
from pathlib import Path
from zipfile import ZipFile

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'python-demo'))
from check_nasalseg import numbers, read_volume

COLUMNS, ROWS, TILE = 5, 4, 160


def export(archive_path, output):
    with ZipFile(archive_path) as archive:
        volume, header = read_volume(archive, 'images/P002_img.nrrd')
        labels, label_header = read_volume(archive, 'labels/P002_seg.nrrd')
    geometry = ('space directions', 'space origin')
    if volume.shape != labels.shape or any(
        not np.allclose(numbers(header[key]), numbers(label_header[key]), rtol=0, atol=1e-5)
        for key in geometry
    ):
        raise ValueError('P002 CT and labels must share a physical grid')
    steps = numbers(header['space directions']).reshape(3, 3).T
    spacing = np.linalg.norm(steps, axis=0)
    entry = json.loads((Path(__file__).with_name('p002-source-manifest.json')).read_text())['entry_pose']
    basis = np.array(entry['camera_to_world_rotation']) @ np.diag([1, -1, 1])
    inverse_grid = np.linalg.inv(steps)
    offset = inverse_grid @ (np.array(entry['tip_mm']) - numbers(header['space origin']))
    indexes = [np.rint(np.linspace(0, n-1, ROWS*COLUMNS)).astype(int).tolist() for n in volume.shape]
    output.mkdir(parents=True, exist_ok=True)
    def direction(vector):
        axis = int(np.argmax(np.abs(vector)))
        return ('LPS' if vector[axis] > 0 else 'RAI')[axis]

    plane_axes = ((0,1),(0,2),(1,2))
    edges = [direction(vector) for horizontal,vertical in plane_axes
             for vector in (-steps[:, horizontal], steps[:, horizontal],
                            steps[:, vertical] if vertical == 2 else -steps[:, vertical],
                            -steps[:, vertical] if vertical == 2 else steps[:, vertical])]
    metadata = dict(orientationEdges=edges, atlasX=indexes[0], atlasY=indexes[1], atlasZ=indexes[2],
                    dimensions=volume.shape, spacingMm=spacing.tolist(),
                    patientToVoxel=(inverse_grid @ basis * 1000).reshape(-1).tolist(),
                    voxelOffset=offset.tolist())
    (output / 'P002-grid.json').write_text(json.dumps(metadata, indent=2) + '\n')
    for name, axis, horizontal, vertical in (
        ('Axial', 2, 0, 1), ('Coronal', 1, 0, 2), ('Sagittal', 0, 1, 2)
    ):
        atlas = np.zeros((ROWS * TILE, COLUMNS * TILE, 3), dtype=np.uint8)
        for tile, index in enumerate(indexes[axis]):
            transpose = [a for a in range(3) if a != axis].index(horizontal) == 0
            image = np.take(volume, index, axis=axis)
            mask = np.take(labels, index, axis=axis)
            if transpose:
                image, mask = image.T, mask.T
            if vertical == 2:
                image, mask = image[::-1], mask[::-1]
            gray = (np.clip((image.astype(float) + 950) / 1600, 0, 1) * 255).astype(np.uint8)
            pixels = cv2.cvtColor(gray, cv2.COLOR_GRAY2BGR)
            selected = mask == 3
            pixels[selected] = pixels[selected] * .53 + np.array([220, 184, 62]) * .47
            extent = np.array([image.shape[1] * spacing[horizontal], image.shape[0] * spacing[vertical]])
            w, h = np.maximum(1, np.rint(extent * (TILE - 8) / extent.max()).astype(int))
            x, y = (tile % COLUMNS) * TILE, (tile // COLUMNS) * TILE
            left, top = x + (TILE-w)//2, y + (TILE-h)//2
            atlas[top:top+h, left:left+w] = cv2.resize(pixels, (w, h), interpolation=cv2.INTER_AREA)
        ok, data = cv2.imencode('.png', atlas)
        if not ok:
            raise OSError(f'Could not encode {name}')
        (output / f'P002-{name}.bytes').write_bytes(data.tobytes())


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    export(args.archive, args.output)
