"""Regression tests for printable cavities, assembly coordinates, and geometry checks."""
import importlib.util
from pathlib import Path
import tempfile
import unittest

import numpy as np

TOOL = Path(__file__).resolve().parents[1] / 'prepare_print.py'


class PrintPreparationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if TOOL.exists():
            spec = importlib.util.spec_from_file_location('prepare_print', TOOL)
            cls.tool = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(cls.tool)
        else:
            cls.tool = None

    def require_tool(self):
        self.assertIsNotNone(self.tool, 'Printable cavity generator has not been implemented')
        return self.tool

    def fixture(self):
        tool = self.require_tool()
        pitch = 0.5
        lower = np.array([-12., -12., -4.])
        upper = np.array([12., 12., 20.])
        axes = [np.arange(a + pitch / 2, b, pitch) for a, b in zip(lower, upper)]
        x, y, z = np.meshgrid(*axes, indexing='ij', sparse=True)
        cavity = ((x*x + y*y + (z-8)**2) <= 5**2) | ((x*x+y*y <= 2**2) & (z >= 0) & (z <= 8))
        return tool, tool.build_phantom(cavity, lower, pitch, entry_radius_mm=3., entry_end_mm=2.)

    def test_air_is_a_connected_void_and_entry_reaches_outside(self):
        # Filling an air cast or forgetting the entry cut breaks these assertions.
        tool, result = self.fixture()
        origin = result['origin_mm']
        def index(point):
            return tuple(np.rint((np.array(point)-origin)/result['pitch_mm']).astype(int))
        self.assertFalse(result['material'][index([0, 0, 8])])
        self.assertTrue(result['material'][index([8, 0, 8])])
        self.assertFalse(result['material'][index([0, 0, -3.5])])
        self.assertEqual(result['report']['airway_components_after_opening'], 1)
        self.assertGreater(result['report']['entry_overlap_voxels'], 0)

    def test_halves_are_manifold_and_assemble_without_added_material(self):
        # A split offset or meshing an unpadded mask opens a seam/boundary.
        tool, result = self.fixture()
        meshes = tool.mesh_halves(result)
        self.assertEqual(set(meshes), {'left', 'right'})
        for mesh in meshes.values():
            report = tool.validate_mesh(mesh)
            self.assertTrue(report['watertight'])
            self.assertTrue(report['vertex_manifold'])
            self.assertTrue(report['consistent_winding'])
            self.assertGreater(report['volume_mm3'], 0)
        self.assertAlmostEqual(meshes['left'].bounds[1, 0], 0., places=6)
        self.assertAlmostEqual(meshes['right'].bounds[0, 0], 0., places=6)

    def test_transform_matches_exporter_and_roundtrips_print_landmarks(self):
        # Losing the reflected camera axis or 1000 scale breaks model registration.
        tool = self.require_tool()
        manifest = {'entry_pose': {'tip_mm': [10, 20, 30], 'camera_to_world_rotation': np.eye(3).tolist()}}
        transform = tool.coordinate_transforms(manifest, [-12, -12, -4])
        source_point = np.array([11, 22, 33, 1.])
        model = np.array(transform['source_lps_mm_to_model_m']) @ source_point
        np.testing.assert_allclose(model, [0.001, -0.002, 0.003, 1.], atol=1e-12)
        printed = np.array(transform['model_m_to_print_mm']) @ model
        np.testing.assert_allclose(printed, [13, 7, 10, 1.], atol=1e-12)
        np.testing.assert_allclose(np.array(transform['print_mm_to_model_m']) @ printed, model, atol=1e-12)

    def test_printed_noncoplanar_targets_register_by_proper_rigid_transform(self):
        # A mirrored physical print can fit three planar points yet fail held-out P4.
        tool, result = self.fixture()
        targets = tool.realize_landmarks(tool.mesh_halves(result), result)
        model = np.array([row['model_m'] for row in targets])
        printed_m = np.array([row['print_mm'] for row in targets])*.001
        # One valid placement of a physical RH printer frame in LH Unity coordinates.
        unity_world = printed_m @ np.diag([1., 1., -1.]) + [.2, .3, .4]
        spec = importlib.util.spec_from_file_location('calibrate_print_test', TOOL.with_name('calibrate.py'))
        calibration = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(calibration)
        rotation, translation = calibration.rigid_registration(model[:3], unity_world[:3])
        self.assertAlmostEqual(np.linalg.det(rotation), 1., places=10)
        np.testing.assert_allclose(model @ rotation.T + translation, unity_world, atol=1e-10)
        self.assertGreater(abs(np.linalg.det(model[1:]-model[0])), 1e-8)
        self.assertEqual(np.sign(np.linalg.det(model[1:]-model[0])),
                         np.sign(np.linalg.det(unity_world[1:]-unity_world[0])))
        manifest = {'entry_pose': {'tip_mm': [10, 20, 30], 'camera_to_world_rotation': np.eye(3).tolist()}}
        transforms = tool.coordinate_transforms(manifest, result['lower_mm'])
        composed = np.array(transforms['model_m_to_print_mm']) @ np.array(transforms['source_lps_mm_to_model_m'])
        self.assertAlmostEqual(np.linalg.det(composed[:3, :3]), 1., places=10)
        for row in targets:
            actual = np.array(transforms['model_m_to_print_mm']) @ [*row['model_m'], 1.]
            np.testing.assert_allclose(actual[:3], row['print_mm'], atol=1e-8)

    def test_stl_export_swaps_handedness_and_keeps_positive_watertight_material(self):
        tool, result = self.fixture()
        self.assertTrue(hasattr(tool, 'mesh_for_print'), 'Print-handedness conversion is missing')
        model_mesh = tool.mesh_halves(result)['left']
        printed = tool.mesh_for_print(model_mesh, result['lower_mm'])
        np.testing.assert_allclose(printed.bounds, [[0, 0, 0], [12, 24, 24]], atol=1e-5)
        # A known asymmetric vertex must travel to printer [X,Z,Y] coordinates.
        vertex = model_mesh.vertices[np.argmax(model_mesh.vertices[:, 2])]
        expected = np.array([vertex[0]+12., vertex[2]+4., vertex[1]+12.])
        self.assertLess(np.linalg.norm(printed.vertices-expected, axis=1).min(), 1e-7)
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory)/'half.stl'
            printed.export(target)
            import trimesh
            loaded = trimesh.load_mesh(target, process=True)
            report = tool.validate_mesh(loaded)
            self.assertTrue(report['consistent_winding'])
            self.assertGreater(report['volume_mm3'], 0)

    def test_landmarks_use_realized_mesh_bottoms_and_reserve_a_check(self):
        # Analytic sphere depth differs from a voxelized probe seat.
        tool, result = self.fixture()
        self.assertTrue(hasattr(tool, 'realize_landmarks'), 'Realized mesh landmarks are missing')
        # The regular fixture has an exact 1.5 mm voxel seat, but nominal metadata is perturbed.
        result['landmarks'][0]['model_m'][1] += .0001
        landmarks = tool.realize_landmarks(tool.mesh_halves(result), result)
        self.assertAlmostEqual(landmarks[0]['model_m'][1], .0105, places=6)
        self.assertAlmostEqual(landmarks[0]['nominal_model_m'][1], .0106, places=6)
        self.assertAlmostEqual(landmarks[0]['mesh_target_deviation_mm'], .1, places=5)
        self.assertEqual([row['role'] for row in landmarks], ['fit', 'fit', 'fit', 'check'])
    def test_small_floating_material_is_reported_and_large_fragments_rejected(self):
        # Print cleanup must not silently remove a detached anatomical structure.
        tool, result = self.fixture()
        result['material'][28, 24, 24] = True
        tool.mesh_halves(result)
        self.assertIn('floating_material_removed_mm3', result['report'])
        self.assertAlmostEqual(result['report']['floating_material_removed_mm3']['right'], .125)
        self.assertFalse(result['material'][28, 24, 24])
        _, second = self.fixture()
        second['material'][27:29, 23:25, 23:25] = True
        with self.assertRaisesRegex(ValueError, 'detached material'):
            tool.mesh_halves(second)
    def test_invalid_or_disconnected_entry_is_rejected(self):
        # An arbitrary tube that never intersects the CT must not be called an entry.
        tool = self.require_tool()
        cavity = np.zeros((48, 48, 48), dtype=bool)
        cavity[36:40, 36:40, 30:34] = True
        with self.assertRaisesRegex(ValueError, 'entry.*intersect'):
            tool.build_phantom(cavity, [-12, -12, -4], .5, entry_radius_mm=3., entry_end_mm=2.)

    def test_geometry_validation_rejects_open_or_pinched_mesh(self):
        tool = self.require_tool()
        import trimesh
        box = trimesh.creation.box()
        opened = trimesh.Trimesh(vertices=box.vertices, faces=box.faces[:-1], process=False)
        with self.assertRaises(ValueError):
            tool.validate_mesh(opened)
        a = trimesh.creation.icosphere(subdivisions=0)
        b = a.copy()
        b.apply_translation(a.vertices[0] - b.vertices[1])
        joined = trimesh.util.concatenate([a, b])
        joined.merge_vertices()
        with self.assertRaisesRegex(ValueError, 'manifold'):
            tool.validate_mesh(joined)


    def test_clearance_rejects_invalid_dimensions(self):
        tool = self.require_tool()
        for parameter in ("scope_radius_mm", "length_mm", "pitch_mm"):
            for invalid in (-0.8, 0.0, float("nan"), float("inf"), -float("inf")):
                with self.subTest(parameter=parameter, value=invalid):
                    result = {"pitch_mm": 1.0, "opened_airway": np.zeros((3,3,3),dtype=bool),
                              "origin_mm": np.zeros(3)}
                    radius, length = 0.8, 1.0
                    if parameter == "scope_radius_mm": radius = invalid
                    elif parameter == "length_mm": length = invalid
                    else: result["pitch_mm"] = invalid
                    with self.assertRaisesRegex(ValueError, "finite and positive"):
                        tool.clearance_report(result, radius, length)

    def test_clearance_solid_fixture_fails_a_valid_scope(self):
        tool = self.require_tool()
        result = {"pitch_mm": 1.0, "opened_airway": np.zeros((3,3,3),dtype=bool),
                  "origin_mm": np.zeros(3)}
        report = tool.clearance_report(result, 0.8, 1.0)
        self.assertFalse(report["straight_route_radius_check_passes"])
        self.assertEqual(report["first_radius_failure_z_mm"],0.0)


if __name__ == '__main__':
    unittest.main()
