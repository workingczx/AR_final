"""Synthetic calibration checks; fixtures are not physical measurements."""
import copy
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import numpy as np

TOOL = Path(__file__).resolve().parents[1] / 'calibrate.py'
spec = importlib.util.spec_from_file_location('calibration_tool', TOOL)
cal = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cal)


def fixture():
    # Hand-defined +90 degree Z rotation and [1,2,3] translation.
    source = [[0,0,0],[.1,0,0],[0,.1,0],[0,0,.1]]
    target = [[1,2,3],[1,2.1,3],[.9,2,3],[1,2,3.1]]
    return {'schemaVersion':1, 'units':'metres', 'synthetic':True,
            'provenance':'Synthetic test; not hardware measurements.',
            'landmarks':{'fit':[{'id':f'fit-{i}', 'model':p, 'world':q} for i,(p,q) in enumerate(zip(source,target))],
                         'check':[{'id':'check-1','model':[.03,.04,.05],'world':[.96,2.03,3.05]}]},
            'trackerToTip':{'position':[.01,-.02,.15],'rotationXyzw':[0,0,0,1]},
            'scope':{'shaftLengthM':.18,'radiusM':.002,'cameraOffsetM':.003,'horizontalFovDeg':70}}


def poses():
    # Tip [.01,-.02,.15] stays at world [1,2,3] for these four rotations.
    s = np.sqrt(.5)
    return [{'position':p,'rotationXyzw':q} for p,q in [
        ([.99,2.02,2.85],[0,0,0,1]), ([.99,2.15,3.02],[s,0,0,s]),
        ([.85,2.02,3.01],[0,s,0,s]), ([.98,1.99,2.85],[0,0,s,s])]]


class RegistrationTests(unittest.TestCase):
    def test_known_transform_and_held_out_point(self):
        result, report = cal.calibrate(fixture())
        np.testing.assert_allclose(result['patientToWorld']['position'], [1,2,3], atol=1e-12)
        np.testing.assert_allclose(result['patientToWorld']['rotationXyzw'], [0,0,np.sqrt(.5),np.sqrt(.5)], atol=1e-12)
        self.assertLess(report['registration']['fit']['rmsM'], 1e-12)
        self.assertLess(report['registration']['heldOut']['rmsM'], 1e-12)

    def test_held_out_errors_cannot_change_fit(self):
        data = fixture()
        before, _ = cal.calibrate(data)
        data['landmarks']['check'][0]['world'][0] += .003
        data['landmarks']['check'].append({'id':'check-2','model':[.06,.02,.07],'world':[.984,2.06,3.07]})
        after, report = cal.calibrate(data)
        self.assertEqual(before['patientToWorld'], after['patientToWorld'])
        error = report['registration']['heldOut']
        np.testing.assert_allclose(error['perPointM'], [.003,.004], atol=1e-12)
        self.assertAlmostEqual(error['rmsM'], np.sqrt((.003**2 + .004**2)/2))
        self.assertAlmostEqual(error['meanM'], .0035)
        self.assertAlmostEqual(error['maxM'], .004)

    def test_no_scale_or_reflection(self):
        source = np.array([[0,0,0],[.1,0,0],[0,.1,0],[0,0,.1]])
        for target in (source * 2, source * [-1,1,1]):
            rotation, translation = cal.rigid_registration(source,target)
            self.assertAlmostEqual(np.linalg.det(rotation), 1)
            np.testing.assert_allclose(rotation.T @ rotation, np.eye(3), atol=1e-12)
            self.assertGreater(np.linalg.norm(source @ rotation.T + translation - target), .01)

    def test_rotation_quaternions_remain_correct_at_half_turns(self):
        matrices = [
            (np.diag([1,-1,-1]), [1,0,0,0]),
            (np.diag([-1,1,-1]), [0,1,0,0]),
            (np.diag([-1,-1,1]), [0,0,1,0]),
        ]
        for rotation, expected in matrices:
            data = fixture()
            for group in ('fit','check'):
                for item in data['landmarks'][group]:
                    item['world'] = (rotation @ item['model'] + [1,2,3]).tolist()
            result, report = cal.calibrate(data)
            actual = np.asarray(result['patientToWorld']['rotationXyzw'])
            self.assertAlmostEqual(abs(float(actual @ expected)), 1)
            self.assertLess(report['registration']['heldOut']['rmsM'],1e-12)

    def test_three_noncollinear_planar_points(self):
        rotation, translation = cal.rigid_registration([[0,0,0],[.1,0,0],[0,.1,0]], [[1,2,3],[1,2.1,3],[.9,2,3]])
        np.testing.assert_allclose(rotation, [[0,-1,0],[1,0,0],[0,0,1]], atol=1e-12)
        np.testing.assert_allclose(translation, [1,2,3], atol=1e-12)

    def test_rejects_degenerate_landmarks(self):
        for points in ([], [[0,0,0],[1,0,0]], [[0,0,0],[1,0,0],[2,0,0]], [[0,0,0]]*4,
                       [[0,0,0],[1,0,0],[2,1e-10,0]]):
            with self.subTest(points=points), self.assertRaises(ValueError):
                cal.rigid_registration(points,points)

    def test_rejects_nonfinite_bad_shape_or_unpaired_landmarks(self):
        good = [[0,0,0],[1,0,0],[0,1,0]]
        for bad in ([[0,0],[1,0],[0,1]], [[0,0,0],[1,0,0]],
                    [[0,0,0],[np.nan,0,0],[0,1,0]], [[0,0,0],[np.inf,0,0],[0,1,0]]):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                cal.rigid_registration(good,bad)


class PivotTests(unittest.TestCase):
    def test_known_tip_offset_and_stationary_world_pivot(self):
        tip, pivot, report = cal.pivot_calibration(poses())
        np.testing.assert_allclose(tip, [.01,-.02,.15], atol=1e-12)
        np.testing.assert_allclose(pivot, [1,2,3], atol=1e-12)
        self.assertLess(report['rmsM'], 1e-12)
        self.assertEqual(report['count'], 4)

    def test_rejects_fixed_and_single_axis_orientations(self):
        s = np.sqrt(.5)
        for bad in ([poses()[0]]*4, [{'position':[0,0,0],'rotationXyzw':q} for q in [[0,0,0,1],[0,0,s,s],[0,0,1,0],[0,0,-s,s]]]):
            with self.subTest(poses=bad), self.assertRaisesRegex(ValueError, '[Ii]ll-conditioned|[Dd]egenerate'):
                cal.pivot_calibration(bad)

    def test_rejects_nearly_identical_orientations(self):
        a = 1e-7
        bad = [{'position':[0,0,0],'rotationXyzw':q} for q in [[0,0,0,1],[np.sin(a),0,0,np.cos(a)],[0,np.sin(a),0,np.cos(a)],[0,0,np.sin(a),np.cos(a)]]]
        with self.assertRaisesRegex(ValueError, '[Ii]ll-conditioned|[Dd]egenerate'):
            cal.pivot_calibration(bad)

    def test_pivot_requires_separate_orientation(self):
        data = fixture()
        del data['trackerToTip']
        data['pivotPoses'] = poses()
        with self.assertRaisesRegex(ValueError,'tipRotationXyzw'):
            cal.calibrate(data)
        data['tipRotationXyzw'] = [0,1,0,0]
        result, report = cal.calibrate(data)
        np.testing.assert_allclose(result['trackerToTip']['position'], [.01,-.02,.15], atol=1e-12)
        self.assertEqual(result['trackerToTip']['rotationXyzw'], [0,1,0,0])
        self.assertIn('pivot',report)

    def test_noisy_pivot_reports_nonzero_measured_residual(self):
        noisy = poses()
        noisy[0]['position'][0] += .002
        _, _, report = cal.pivot_calibration(noisy)
        self.assertGreater(report['rmsM'], 0)
        self.assertLess(report['rmsM'], .002)
        self.assertGreater(report['maxM'], report['meanM'])

    def test_rejects_invalid_tracker_quaternion(self):
        for q in ([0,0,0,0],[0,0,0,2],[0,0,np.nan,1],[0,0,1]):
            bad = poses()
            bad[0]['rotationXyzw'] = q
            with self.subTest(q=q), self.assertRaises(ValueError):
                cal.pivot_calibration(bad)


class ContractTests(unittest.TestCase):
    def test_exact_output_contract(self):
        result, _ = cal.calibrate(fixture())
        self.assertEqual(set(result), {'schemaVersion','units','synthetic','patientToWorld','trackerToTip','scope','provenance'})
        self.assertEqual(result['schemaVersion'],1)
        self.assertEqual(result['units'],'metres')
        self.assertIs(result['synthetic'],True)
        for name in ('patientToWorld','trackerToTip'):
            self.assertEqual(set(result[name]), {'position','rotationXyzw'})
        json.dumps(result,allow_nan=False)

    def test_measured_data_requires_all_dimensions_and_provenance(self):
        data = fixture()
        data['synthetic'] = False
        self.assertIs(cal.calibrate(data)[0]['synthetic'],False)
        for key in data['scope']:
            bad = copy.deepcopy(data)
            del bad['scope'][key]
            with self.subTest(key=key), self.assertRaises(ValueError):
                cal.calibrate(bad)
        data['provenance'] = ' '
        with self.assertRaises(ValueError):
            cal.calibrate(data)

    def test_rejects_invalid_dimensions(self):
        for key,value in [('shaftLengthM',0),('radiusM',-1),('radiusM',.2),('cameraOffsetM',-.001),('cameraOffsetM',.2),('horizontalFovDeg',0),('horizontalFovDeg',180),('radiusM',np.inf)]:
            data = fixture()
            data['scope'][key] = value
            with self.subTest(key=key,value=value), self.assertRaises(ValueError):
                cal.calibrate(data)

    def test_rejects_invalid_or_missing_metadata(self):
        for key,value in [('units','mm'),('synthetic','false'),('schemaVersion',2),('schemaVersion',True)]:
            data = fixture()
            data[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                cal.calibrate(data)
        for key in ('units','synthetic','schemaVersion'):
            data = fixture()
            del data[key]
            with self.subTest(missing=key), self.assertRaises(ValueError):
                cal.calibrate(data)

    def test_validation_cannot_reuse_fit_landmarks(self):
        for replacement in ({'id':'fit-0','model':[.03,.04,.05],'world':[.96,2.03,3.05]},
                            {'id':'new-id','model':[0,0,0],'world':[1,2,3]}):
            data = fixture()
            data['landmarks']['check'] = [replacement]
            with self.subTest(replacement=replacement), self.assertRaises(ValueError):
                cal.calibrate(data)

    def test_requires_checks_and_unique_ids(self):
        data = fixture()
        data['landmarks']['check'] = []
        with self.assertRaises(ValueError):
            cal.calibrate(data)
        data = fixture()
        data['landmarks']['fit'][1]['id'] = 'fit-0'
        with self.assertRaises(ValueError):
            cal.calibrate(data)

    def test_rejects_ambiguous_tool_calibration(self):
        data = fixture()
        data['pivotPoses'] = poses()
        data['tipRotationXyzw'] = [0,0,0,1]
        with self.assertRaises(ValueError):
            cal.calibrate(data)

    def test_cli_writes_output_and_separate_error_report(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source, output, report = root/'input.json', root/'out.json', root/'report.json'
            source.write_text(json.dumps(fixture()),encoding='utf-8')
            process = subprocess.run([sys.executable,'-B',str(TOOL),str(source),'--output',str(output),'--report',str(report)],capture_output=True,text=True)
            self.assertEqual(process.returncode,0,process.stderr)
            self.assertIs(json.loads(output.read_text())['synthetic'],True)
            self.assertLess(json.loads(report.read_text())['registration']['heldOut']['rmsM'],1e-12)

    def test_cli_rejects_nonfinite_json_without_touching_existing_output(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source, output = root/'input.json', root/'out.json'
            data = fixture()
            data['landmarks']['fit'][0]['model'][0] = float('nan')
            source.write_text(json.dumps(data),encoding='utf-8')
            output.write_text('preserve existing calibration',encoding='utf-8')
            process = subprocess.run([sys.executable,'-B',str(TOOL),str(source),'--output',str(output)],capture_output=True,text=True)
            self.assertEqual(process.returncode,2)
            self.assertEqual(output.read_text(),'preserve existing calibration')
            self.assertNotIn('Traceback',process.stderr)

    def test_cli_rejects_overwriting_its_input(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory)/'input.json'
            original = json.dumps(fixture())
            source.write_text(original,encoding='utf-8')
            process = subprocess.run([sys.executable,'-B',str(TOOL),str(source),'--output',str(source)],capture_output=True,text=True)
            self.assertEqual(process.returncode,2)
            self.assertEqual(source.read_text(),original)

    def test_unrepresentably_large_input_is_a_clean_validation_error(self):
        for field in ('coordinate','dimension'):
            data = fixture()
            if field == 'coordinate':
                data['landmarks']['fit'][0]['model'][0] = 10**400
            else:
                data['scope']['shaftLengthM'] = 10**400
            with self.subTest(field=field), self.assertRaises(ValueError):
                cal.calibrate(data)

    def test_cli_invalid_input_leaves_no_output(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source, output = root/'input.json',root/'out.json'
            source.write_text('{"units":"mm"}',encoding='utf-8')
            process = subprocess.run([sys.executable,'-B',str(TOOL),str(source),'--output',str(output)],capture_output=True,text=True)
            self.assertEqual(process.returncode,2)
            self.assertFalse(output.exists())
            self.assertNotIn('Traceback',process.stderr)


if __name__ == '__main__':
    unittest.main()
