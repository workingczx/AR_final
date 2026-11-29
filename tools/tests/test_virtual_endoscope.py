import unittest

import numpy as np

import tools.case_support as package
from tools.case_support import (
    MotionResult,
    ScopeMotionCommand,
    VirtualCameraView,
    VirtualEndoscopeSimulator,
    VirtualScopeConfig,
)


def make_scene(
    *,
    start_z=5.0,
    max_insertion_depth_mm=20.0,
    shaft_radius_mm=0.25,
    sample_spacing_mm=0.5,
    forbidden_voxels=(),
    initial_rotation=None,
    occluder_plane_z=None,
    voxel_to_ct_mm=None,
    camera_offset_mm=0.25,
):
    """Build a small x,y,z CT grid with an axial free-space tunnel and tissue plane."""
    shape = (32, 32, 32)
    x, y, z = np.indices(shape)
    permitted = (
        ((x - 16) ** 2 + (y - 16) ** 2 <= 8**2)
        & (z <= 15)
    )
    for index in forbidden_voxels:
        permitted[index] = False

    tissue = np.zeros(shape, dtype=bool)
    tissue[:, :, 22] = True
    hu = np.full(shape, -1000.0, dtype=np.float32)
    pattern = ((x[:, :, 22] + 2 * y[:, :, 22]) % 4) * 450 - 700
    hu[:, :, 22] = pattern.astype(np.float32)
    if occluder_plane_z is not None:
        tissue[:, :, occluder_plane_z] = True
        hu[:, :, occluder_plane_z] = -100.0

    affine = np.eye(4, dtype=np.float64) if voxel_to_ct_mm is None else voxel_to_ct_mm
    pose = np.eye(4, dtype=np.float64)
    if initial_rotation is not None:
        pose[:3, :3] = initial_rotation
    pose[:3, 3] = (affine @ np.array((16.0, 16.0, start_z, 1.0)))[:3]
    config = VirtualScopeConfig(
        max_insertion_depth_mm=max_insertion_depth_mm,
        shaft_radius_mm=shaft_radius_mm,
        sample_spacing_mm=sample_spacing_mm,
        camera_width=24,
        camera_height=18,
        camera_fov_y_deg=70.0,
        camera_near_mm=0.5,
        camera_far_mm=23.0,
        camera_offset_mm=camera_offset_mm,
        display_hu_range=(-1000.0, 1100.0),
    )
    return VirtualEndoscopeSimulator(
        ct_hu=hu,
        permitted_space_mask=permitted,
        tissue_mask=tissue,
        voxel_to_ct_mm=affine,
        ct_frame_id="synthetic-ct-mm",
        units="mm",
        entry_pose_ct_from_scope=pose,
        config=config,
    )


class VirtualEndoscopeTests(unittest.TestCase):
    def test_package_exports_only_virtual_endoscope_api(self):
        self.assertEqual(
            set(package.__all__),
            {
                "MotionResult",
                "ScopeMotionCommand",
                "VirtualCameraView",
                "VirtualEndoscopeSimulator",
                "VirtualScopeConfig",
            },
        )
        self.assertIs(package.VirtualEndoscopeSimulator, VirtualEndoscopeSimulator)
        self.assertIs(package.ScopeMotionCommand, ScopeMotionCommand)
        self.assertIs(package.VirtualScopeConfig, VirtualScopeConfig)
        self.assertIs(package.MotionResult, MotionResult)
        self.assertIs(package.VirtualCameraView, VirtualCameraView)

    def test_accepted_insertion_and_orientation_update_camera_and_view(self):
        scope = make_scene()
        before = scope.render_view()

        result = scope.command_motion(
            ScopeMotionCommand(insertion_mm=2.0, yaw_deg=12.0)
        )
        after = scope.render_view()

        self.assertTrue(result.accepted, result.reason)
        self.assertGreater(result.pose_ct_from_scope[0, 3], 16.0)
        self.assertGreater(result.pose_ct_from_scope[2, 3], before.pose_ct_from_camera[2, 3])
        np.testing.assert_allclose(
            after.pose_ct_from_camera, scope.camera_pose_ct_from_camera, atol=1e-12
        )
        self.assertFalse(np.array_equal(before.local_window_mask, after.local_window_mask))
        self.assertFalse(np.array_equal(before.image_rgb, after.image_rgb))

    def test_affine_maps_voxel_sampling_to_millimeter_motion(self):
        affine = np.diag((2.0, 1.0, 1.5, 1.0))
        affine[:3, 3] = (100.0, -20.0, 5.0)
        scope = make_scene(voxel_to_ct_mm=affine)
        before_z_mm = scope.pose_ct_from_scope[2, 3]

        result = scope.command_motion(ScopeMotionCommand(insertion_mm=3.0))

        self.assertTrue(result.accepted, result.reason)
        self.assertAlmostEqual(result.pose_ct_from_scope[2, 3] - before_z_mm, 3.0)

    def test_withdrawal_reduces_inserted_length_and_overwithdrawal_is_rejected(self):
        scope = make_scene()
        inserted = scope.command_motion(ScopeMotionCommand(insertion_mm=4.0))
        self.assertTrue(inserted.accepted, inserted.reason)
        withdrawn = scope.command_motion(ScopeMotionCommand(insertion_mm=-2.0))
        self.assertTrue(withdrawn.accepted, withdrawn.reason)
        self.assertAlmostEqual(withdrawn.insertion_depth_mm, 2.0)

        prior_pose = scope.pose_ct_from_scope
        too_far = scope.command_motion(ScopeMotionCommand(insertion_mm=-3.0))
        self.assertFalse(too_far.accepted)
        self.assertIn("nostril entry", too_far.reason)
        np.testing.assert_array_equal(scope.pose_ct_from_scope, prior_pose)

    def test_swept_shaft_rotation_rejects_when_both_endpoint_shafts_are_clear(self):
        # The obstacle is off both endpoint shafts but intersects their swept arc.
        obstacle = [(19, 16, 8)]
        scope = make_scene(
            shaft_radius_mm=0.1,
            sample_spacing_mm=0.49,
            forbidden_voxels=obstacle,
        )
        inserted = scope.command_motion(ScopeMotionCommand(insertion_mm=6.0))
        self.assertTrue(inserted.accepted, inserted.reason)
        before_rotation = scope.pose_ct_from_scope

        final_rotation = np.array(
            ((0.0, 0.0, 1.0), (0.0, 1.0, 0.0), (-1.0, 0.0, 0.0)),
            dtype=np.float64,
        )
        safe_endpoint = make_scene(
            initial_rotation=final_rotation,
            shaft_radius_mm=0.1,
            sample_spacing_mm=0.49,
            forbidden_voxels=obstacle,
        )
        endpoint_insert = safe_endpoint.command_motion(ScopeMotionCommand(insertion_mm=6.0))
        self.assertTrue(endpoint_insert.accepted, endpoint_insert.reason)

        result = scope.command_motion(ScopeMotionCommand(yaw_deg=90.0))

        self.assertFalse(result.accepted)
        self.assertIn("clearance", result.reason.lower())
        np.testing.assert_array_equal(result.pose_ct_from_scope, before_rotation)
        np.testing.assert_array_equal(scope.pose_ct_from_scope, before_rotation)

    def test_shaft_radius_collision_rejects_centerline_clear_motion(self):
        # Only an off-axis voxel is blocked. A zero-radius centerline can pass;
        # the configured shaft radius reaches the blocked voxel.
        blocked = [(17, 16, 8)]
        centerline = make_scene(
            shaft_radius_mm=0.1,
            sample_spacing_mm=0.1,
            forbidden_voxels=blocked,
        )
        shaft = make_scene(
            shaft_radius_mm=1.0,
            sample_spacing_mm=0.1,
            forbidden_voxels=blocked,
        )

        centerline_result = centerline.command_motion(
            ScopeMotionCommand(insertion_mm=4.0)
        )
        shaft_result = shaft.command_motion(ScopeMotionCommand(insertion_mm=4.0))

        self.assertTrue(centerline_result.accepted, centerline_result.reason)
        self.assertFalse(shaft_result.accepted)
        self.assertIn("clearance", shaft_result.reason.lower())

    def test_thin_forbidden_voxel_between_old_samples_rejects_motion(self):
        affine = np.diag((0.1, 0.1, 0.1, 1.0))
        scope = make_scene(
            start_z=2.0,
            max_insertion_depth_mm=2.0,
            shaft_radius_mm=0.0,
            sample_spacing_mm=0.5,
            forbidden_voxels=[(16, 16, 6)],
            voxel_to_ct_mm=affine,
            camera_offset_mm=0.0,
        )
        before = scope.pose_ct_from_scope

        result = scope.command_motion(ScopeMotionCommand(insertion_mm=1.0))

        self.assertFalse(result.accepted)
        self.assertIn("clearance", result.reason.lower())
        np.testing.assert_array_equal(scope.pose_ct_from_scope, before)

    def test_rotated_anisotropic_affine_checks_cells_between_samples(self):
        angle = np.deg2rad(30.0)
        rotation = np.array(
            (
                (np.cos(angle), -np.sin(angle), 0.0),
                (np.sin(angle), np.cos(angle), 0.0),
                (0.0, 0.0, 1.0),
            )
        )
        affine = np.eye(4)
        affine[:3, :3] = rotation @ np.diag((0.8, 0.4, 0.2))
        scope = make_scene(
            start_z=5.0,
            shaft_radius_mm=0.0,
            sample_spacing_mm=1.0,
            forbidden_voxels=[(16, 16, 12)],
            voxel_to_ct_mm=affine,
            camera_offset_mm=0.0,
        )

        result = scope.command_motion(ScopeMotionCommand(insertion_mm=2.0))

        self.assertFalse(result.accepted)
        self.assertIn("clearance", result.reason.lower())

    def test_rotated_scope_cannot_clip_out_of_grid_cell_between_radial_samples(self):
        shape = (32, 32, 32)
        hu = np.zeros(shape, dtype=np.float32)
        permitted = np.zeros(shape, dtype=bool)
        permitted[:, :, :22] = True
        tissue = np.zeros(shape, dtype=bool)
        tissue[:, :, 22] = True
        hu[:, :, 22] = 100.0
        angle = np.deg2rad(22.5)
        entry = np.eye(4)
        entry[:3, :3] = np.array(
            (
                (np.cos(angle), -np.sin(angle), 0.0),
                (np.sin(angle), np.cos(angle), 0.0),
                (0.0, 0.0, 1.0),
            )
        )
        entry[:3, 3] = (16.0, -0.31, 10.0)

        with self.assertRaisesRegex(ValueError, "unsafe"):
            VirtualEndoscopeSimulator(
                ct_hu=hu,
                permitted_space_mask=permitted,
                tissue_mask=tissue,
                voxel_to_ct_mm=np.eye(4),
                ct_frame_id="synthetic-boundary-mm",
                units="mm",
                entry_pose_ct_from_scope=entry,
                config=VirtualScopeConfig(
                    max_insertion_depth_mm=4.0,
                    shaft_radius_mm=0.2,
                    sample_spacing_mm=0.5,
                    camera_width=8,
                    camera_height=8,
                    camera_far_mm=4.0,
                ),
            )

    def test_rejected_motion_preserves_scope_camera_and_window(self):
        scope = make_scene(
            shaft_radius_mm=1.0,
            forbidden_voxels=[(17, 16, 8)],
        )
        before_pose = scope.pose_ct_from_scope
        before_view = scope.render_view()

        result = scope.command_motion(
            ScopeMotionCommand(insertion_mm=4.0, yaw_deg=5.0)
        )
        after_view = scope.render_view()

        self.assertFalse(result.accepted)
        self.assertTrue(result.reason)
        np.testing.assert_array_equal(scope.pose_ct_from_scope, before_pose)
        np.testing.assert_array_equal(result.pose_ct_from_scope, before_pose)
        np.testing.assert_array_equal(
            after_view.pose_ct_from_camera, before_view.pose_ct_from_camera
        )
        np.testing.assert_array_equal(
            after_view.local_window_mask, before_view.local_window_mask
        )
        np.testing.assert_array_equal(after_view.image_rgb, before_view.image_rgb)

    def test_red_difference_requires_known_mask_and_local_window(self):
        scope = make_scene()
        base = scope.render_view()
        self.assertFalse(base.difference_mask_2d.any())
        self.assertFalse(np.any(np.all(base.image_rgb == (255, 0, 0), axis=-1)))

        visible_voxel = tuple(np.argwhere(base.local_window_mask & scope.tissue_mask)[0])
        known_change = np.zeros(scope.ct_hu.shape, dtype=bool)
        known_change[visible_voxel] = True
        changed = scope.render_view(known_modified_mask=known_change)
        self.assertTrue(changed.difference_mask_2d.any())
        self.assertTrue(
            np.all(changed.image_rgb[changed.difference_mask_2d] == (255, 0, 0))
        )

        outside_window = np.zeros(scope.ct_hu.shape, dtype=bool)
        outside_window[0, 0, 0] = True
        hidden = scope.render_view(known_modified_mask=outside_window)
        self.assertFalse(hidden.difference_mask_2d.any())
        self.assertFalse(np.any(np.all(hidden.image_rgb == (255, 0, 0), axis=-1)))

        occluded_scope = make_scene(occluder_plane_z=18)
        occluded_window = occluded_scope.render_view()
        behind_tissue = np.zeros(occluded_scope.ct_hu.shape, dtype=bool)
        behind_tissue[:, :, 22] = True
        self.assertTrue(np.any(occluded_window.local_window_mask & behind_tissue))
        occluded_change = occluded_scope.render_view(known_modified_mask=behind_tissue)
        self.assertFalse(occluded_change.difference_mask_2d.any())

    def test_requires_explicit_millimeter_geometry_and_valid_mask(self):
        scene = make_scene()
        with self.assertRaisesRegex(ValueError, "units.*mm"):
            VirtualEndoscopeSimulator(
                ct_hu=scene.ct_hu,
                permitted_space_mask=scene.permitted_space_mask,
                tissue_mask=scene.tissue_mask,
                voxel_to_ct_mm=np.eye(4),
                ct_frame_id="synthetic-ct-mm",
                units="voxel",
                entry_pose_ct_from_scope=scene.pose_ct_from_scope,
                config=VirtualScopeConfig(max_insertion_depth_mm=20.0),
            )


if __name__ == "__main__":
    unittest.main()
