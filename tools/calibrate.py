#!/usr/bin/env python3
"""Offline rigid landmark and tracked-tool pivot calibration, in metres.

Only NumPy is required. This tool computes geometry; residuals do not establish
clinical accuracy. See docs/calibration.md for frame directions and acquisition.
"""
import argparse
import json
from pathlib import Path
import sys

import numpy as np


MIN_SPREAD_M = 1e-9
MIN_NONCOLLINEAR_RATIO = 1e-6
MAX_PIVOT_CONDITION = 1e4


def _array(value, shape, name):
    try:
        result = np.asarray(value, dtype=float)
    except (TypeError, ValueError, OverflowError) as error:
        raise ValueError(f'{name} must contain numbers') from error
    if result.shape != shape or not np.all(np.isfinite(result)):
        raise ValueError(f'{name} must be finite with shape {shape}')
    return result


def _points(value, name, minimum=3):
    try:
        points = np.asarray(value, dtype=float)
    except (TypeError, ValueError, OverflowError) as error:
        raise ValueError(f'{name} must be an N-by-3 numeric array') from error
    if points.ndim != 2 or points.shape[1] != 3 or len(points) < minimum:
        raise ValueError(f'{name} needs at least {minimum} 3D points')
    if not np.all(np.isfinite(points)):
        raise ValueError(f'{name} must contain only finite values')
    return points


def _quaternion(value, name):
    q = _array(value, (4,), name)
    norm = float(np.linalg.norm(q))
    if not np.isfinite(norm) or abs(norm - 1.0) > 1e-3:
        raise ValueError(f'{name} must be a unit XYZW quaternion')
    q = q / norm  # Remove serialization roundoff, never repair a non-unit input.
    if q[3] < 0:
        q = -q
    return q


def _rotation(q):
    x, y, z, w = q
    return np.array([
        [1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)],
        [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)],
        [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)],
    ])


def _rotation_quaternion(rotation):
    # Choose the largest denominator to stay stable around 180-degree rotations.
    r = rotation
    trace = np.trace(r)
    if trace > 0:
        s = np.sqrt(trace + 1) * 2
        q = [(r[2,1]-r[1,2])/s, (r[0,2]-r[2,0])/s, (r[1,0]-r[0,1])/s, s/4]
    elif r[0,0] > r[1,1] and r[0,0] > r[2,2]:
        s = np.sqrt(1+r[0,0]-r[1,1]-r[2,2]) * 2
        q = [s/4, (r[0,1]+r[1,0])/s, (r[0,2]+r[2,0])/s, (r[2,1]-r[1,2])/s]
    elif r[1,1] > r[2,2]:
        s = np.sqrt(1+r[1,1]-r[0,0]-r[2,2]) * 2
        q = [(r[0,1]+r[1,0])/s, s/4, (r[1,2]+r[2,1])/s, (r[0,2]-r[2,0])/s]
    else:
        s = np.sqrt(1+r[2,2]-r[0,0]-r[1,1]) * 2
        q = [(r[0,2]+r[2,0])/s, (r[1,2]+r[2,1])/s, s/4, (r[1,0]-r[0,1])/s]
    return _quaternion(q, 'fitted rotation')


def _pose(value, name):
    if not isinstance(value, dict):
        raise ValueError(f'{name} must contain position and rotationXyzw')
    position = _array(value.get('position'), (3,), f'{name}.position')
    quaternion = _quaternion(value.get('rotationXyzw'), f'{name}.rotationXyzw')
    return position, quaternion


def rigid_registration(model_points, world_points):
    """Return R,t satisfying world = R @ model + t, with det(R)=+1; no scale."""
    model = _points(model_points, 'model_points')
    world = _points(world_points, 'world_points')
    if model.shape != world.shape:
        raise ValueError('Model and world landmarks must be paired one-to-one')
    model_center, world_center = model.mean(axis=0), world.mean(axis=0)
    a, b = model-model_center, world-world_center
    for points, label in ((a,'model'),(b,'world')):
        singular = np.linalg.svd(points, compute_uv=False)
        if singular[0] < MIN_SPREAD_M or singular[1] / singular[0] < MIN_NONCOLLINEAR_RATIO:
            raise ValueError(f'Degenerate {label} landmarks: need spatially separated, non-collinear points')
    u, singular, vt = np.linalg.svd(a.T @ b)
    if singular[0] <= 0 or singular[1] / singular[0] < MIN_NONCOLLINEAR_RATIO**2:
        raise ValueError('Degenerate landmark correspondence geometry')
    correction = np.eye(3)
    correction[2,2] = 1 if np.linalg.det(vt.T @ u.T) >= 0 else -1
    rotation = vt.T @ correction @ u.T
    translation = world_center - rotation @ model_center
    if not np.all(np.isfinite(rotation)) or not np.all(np.isfinite(translation)):
        raise ValueError('Non-finite registration result')
    return rotation, translation


def _errors(residuals):
    distances = np.linalg.norm(residuals, axis=1)
    if not np.all(np.isfinite(distances)):
        raise ValueError('Non-finite residuals; check coordinate magnitudes')
    return {'count':len(distances), 'rmsM':float(np.sqrt(np.mean(distances**2))),
            'meanM':float(np.mean(distances)), 'maxM':float(np.max(distances)),
            'perPointM':distances.tolist()}


def pivot_calibration(tracker_poses):
    """Solve R_i @ tip_in_tracker + t_i = stationary_pivot_in_world.

    A pivot determines tip position only. It cannot determine camera orientation.
    """
    if not isinstance(tracker_poses, list) or len(tracker_poses) < 3:
        raise ValueError('Pivot calibration needs at least three varied tracker poses')
    positions, rotations = [], []
    for index, pose in enumerate(tracker_poses):
        p, q = _pose(pose, f'pivotPoses[{index}]')
        positions.append(p)
        rotations.append(_rotation(q))
    a = np.vstack([np.hstack((r, -np.eye(3))) for r in rotations])
    b = -np.concatenate(positions)
    singular = np.linalg.svd(a, compute_uv=False)
    condition = float(singular[0] / singular[-1]) if singular[-1] > 0 else float('inf')
    if not np.isfinite(condition) or condition > MAX_PIVOT_CONDITION:
        raise ValueError('Ill-conditioned pivot poses: rotate about multiple axes over a wider range')
    answer, _, rank, _ = np.linalg.lstsq(a, b, rcond=None)
    if rank != 6 or not np.all(np.isfinite(answer)):
        raise ValueError('Degenerate pivot calibration')
    tip, pivot = answer[:3], answer[3:]
    residuals = np.array([r @ tip + p - pivot for r,p in zip(rotations,positions)])
    metrics = _errors(residuals)
    metrics.update({'conditionNumber':condition, 'pivotWorldM':pivot.tolist()})
    return tip, pivot, metrics


def _landmarks(value, name, minimum):
    if not isinstance(value, list) or len(value) < minimum:
        raise ValueError(f'landmarks.{name} requires at least {minimum} correspondences')
    ids, model, world = [], [], []
    for i, item in enumerate(value):
        if not isinstance(item, dict) or not isinstance(item.get('id'), str) or not item['id'].strip():
            raise ValueError(f'landmarks.{name}[{i}] requires a nonempty id')
        ids.append(item['id'].strip())
        model.append(_array(item.get('model'), (3,), f'{name}[{i}].model'))
        world.append(_array(item.get('world'), (3,), f'{name}[{i}].world'))
    if len(set(ids)) != len(ids):
        raise ValueError(f'landmarks.{name} ids must be unique')
    for points in (model,world):
        if len(np.unique(points,axis=0)) != len(points):
            raise ValueError(f'landmarks.{name} contains repeated positions')
    return ids, np.array(model), np.array(world)


def _scope(value):
    keys = ('shaftLengthM','radiusM','cameraOffsetM','horizontalFovDeg')
    if not isinstance(value, dict) or any(k not in value for k in keys):
        raise ValueError('scope requires shaftLengthM, radiusM, cameraOffsetM, horizontalFovDeg; no dimensions are inferred')
    result = {}
    for key in keys:
        raw = value[key]
        if isinstance(raw, bool) or not isinstance(raw, (int,float)):
            raise ValueError(f'scope.{key} must be a finite number')
        try:
            number = float(raw)
        except OverflowError as error:
            raise ValueError(f'scope.{key} is too large') from error
        if not np.isfinite(number):
            raise ValueError(f'scope.{key} must be a finite number')
        result[key] = number
    length, radius, offset, fov = (result[k] for k in keys)
    if length <= 0 or radius <= 0 or radius >= length:
        raise ValueError('Scope shaft length and radius must be positive, with radius smaller than length')
    if not 0 <= offset <= length:
        raise ValueError('cameraOffsetM must lie between zero and shaftLengthM')
    if not 0 < fov < 180:
        raise ValueError('horizontalFovDeg must lie strictly between 0 and 180')
    return result


def calibrate(data):
    """Return the Unity calibration contract and a separate diagnostic report."""
    if not isinstance(data, dict):
        raise ValueError('Input must be a JSON object')
    if type(data.get('schemaVersion')) is not int or data['schemaVersion'] != 1:
        raise ValueError('schemaVersion must be 1')
    if data.get('units') != 'metres':
        raise ValueError("units must be 'metres'; convert all coordinates before fitting")
    if type(data.get('synthetic')) is not bool:
        raise ValueError('synthetic must be an explicit boolean')
    provenance = data.get('provenance')
    if not isinstance(provenance,str) or not provenance.strip():
        raise ValueError('provenance must describe the source of the measurements or synthetic fixture')
    scope = _scope(data.get('scope'))
    landmarks = data.get('landmarks')
    if not isinstance(landmarks,dict):
        raise ValueError('landmarks requires fit and check arrays')
    fit_ids, fit_model, fit_world = _landmarks(landmarks.get('fit'), 'fit', 3)
    check_ids, check_model, check_world = _landmarks(landmarks.get('check'), 'check', 1)
    if set(fit_ids) & set(check_ids):
        raise ValueError('Held-out check ids must be separate from fit ids')
    for fitted, checked in ((fit_model,check_model),(fit_world,check_world)):
        if np.any(np.linalg.norm(fitted[:,None,:]-checked[None,:,:],axis=2) <= MIN_SPREAD_M):
            raise ValueError('Held-out checks must not reuse fitted landmark positions')
    rotation, position = rigid_registration(fit_model,fit_world)
    report = {'units':'metres', 'synthetic':data['synthetic'], 'registration':{
        'fit':_errors(fit_model @ rotation.T + position - fit_world),
        'heldOut':_errors(check_model @ rotation.T + position - check_world)}}
    report['registration']['fit']['ids'] = fit_ids
    report['registration']['heldOut']['ids'] = check_ids
    if 'trackerToTip' in data:
        if 'pivotPoses' in data or 'tipRotationXyzw' in data:
            raise ValueError('Supply trackerToTip OR pivotPoses plus tipRotationXyzw, not both')
        tip, tip_q = _pose(data['trackerToTip'], 'trackerToTip')
        report['toolMethod'] = 'supplied tracker-relative tip pose; no pivot fit performed'
    else:
        if 'tipRotationXyzw' not in data:
            raise ValueError('tipRotationXyzw is required: pivot calibration cannot determine orientation')
        tip_q = _quaternion(data['tipRotationXyzw'], 'tipRotationXyzw')
        tip, _, report['pivot'] = pivot_calibration(data.get('pivotPoses'))
        report['toolMethod'] = 'pivot position with separately supplied orientation'
    result = {'schemaVersion':1, 'units':'metres', 'synthetic':data['synthetic'],
              'patientToWorld':{'position':position.tolist(), 'rotationXyzw':_rotation_quaternion(rotation).tolist()},
              'trackerToTip':{'position':tip.tolist(), 'rotationXyzw':tip_q.tolist()},
              'scope':scope, 'provenance':provenance.strip()}
    return result, report


def _reject_constant(value):
    raise ValueError(f'Non-finite JSON number: {value}')


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=Path, help='Landmark and tool measurements as JSON')
    parser.add_argument('--output', type=Path, required=True, help='Unity calibration JSON')
    parser.add_argument('--report', type=Path, help='Error report (default: OUTPUT.report.json)')
    args = parser.parse_args(argv)
    report_path = args.report or args.output.with_name(args.output.stem + '.report.json')
    try:
        paths = [path.resolve() for path in (args.input,args.output,report_path)]
        if len(set(paths)) != 3:
            raise ValueError('Input, calibration output, and report must be distinct paths')
        data = json.loads(args.input.read_text(encoding='utf-8-sig'), parse_constant=_reject_constant)
        result, report = calibrate(data)
        # Serialize before touching any output, so invalid numbers cannot leave partial JSON.
        encoded = json.dumps(result, indent=2, allow_nan=False) + '\n'
        encoded_report = json.dumps(report, indent=2, allow_nan=False) + '\n'
        for path in (args.output,report_path):
            if not path.parent.is_dir():
                raise ValueError(f'Output directory does not exist: {path.parent}')
        args.output.write_text(encoded, encoding='utf-8')
        report_path.write_text(encoded_report, encoding='utf-8')
    except (OSError,ValueError,np.linalg.LinAlgError) as error:
        print(f'Calibration error: {error}', file=sys.stderr)
        return 2
    print(f'Wrote {args.output} and {report_path}')
    print(f"Held-out RMS: {report['registration']['heldOut']['rmsM']:.6g} m; "
          f"synthetic={str(result['synthetic']).lower()}")
    return 0


if __name__ == '__main__':
    sys.exit(main())
