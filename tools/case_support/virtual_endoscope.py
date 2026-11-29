"""Headset-independent virtual endoscope for a synthetic or segmented CT grid.

All spatial geometry is expressed in millimeters. The scope entry pose is at
the nostril; positive insertion extends a rigid straight shaft from that fixed
entry point to the tip. The local scope +Z axis points forward. A command first
rotates about the nostril entry, then changes insertion depth along the new
axis.

Collision checks sample motion midpoints/endpoints and shaft centerlines, then
include projected affine-cell, shaft-radius, axial-gap, and bounded motion
clearances. Projection bounds can reject safe movement near corners. Work is
capped and over-budget commands are rejected. This remains a geometric
prototype, not a clinically validated navigation constraint. The returned
see-through mask and camera image are sampled voxel/ray products for
deterministic demonstration only.

Red differences are never inferred from imagery. ``render_view`` accepts an
optional caller-provided known-modification mask and marks only modified
tissue voxels that are the first tissue hit along a camera ray inside the local
frustum. Occluded or out-of-window voxels are not painted red.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any

import numpy as np
from numpy.typing import NDArray

from .volume_geometry import binary_mask, ct_affine_mm


_MAX_MOTION_SAMPLES = 100_000
_MAX_CLEARANCE_BOX_CELLS = 1_000_000
_MAX_CLEARANCE_OFFSETS = 50_000
_MAX_COLLISION_CHECKS = 2_000_000
_DISTANCE_EPS_MM = 1e-9


def _readonly(value: Any, *, dtype: Any) -> NDArray[Any]:
    array = np.array(value, dtype=dtype, copy=True)
    array.setflags(write=False)
    return array


def _finite_float(name: str, value: Any) -> float:
    try:
        result = float(value)
    except (TypeError, ValueError) as exc:
        raise ValueError(f"{name} must be a finite number.") from exc
    if not np.isfinite(result):
        raise ValueError(f"{name} must be a finite number.")
    return result


def _voxel_cell_geometry(
    voxel_to_model_linear: NDArray[np.float64],
) -> float:
    """Return the largest model-mm distance from a voxel center to a corner."""
    half_diagonal = max(
        float(np.linalg.norm(
            voxel_to_model_linear @ (0.5 * np.asarray(signs, dtype=np.float64))
        ))
        for signs in (
            (-1, -1, -1), (-1, -1, 1), (-1, 1, -1), (-1, 1, 1),
            (1, -1, -1), (1, -1, 1), (1, 1, -1), (1, 1, 1),
        )
    )
    return half_diagonal


def _build_clearance_offsets(
    voxel_to_model_linear: NDArray[np.float64],
    model_to_voxel_linear: NDArray[np.float64],
    *,
    shaft_radius_mm: float,
    sample_spacing_mm: float,
    voxel_half_diagonal_mm: float,
) -> NDArray[np.int64]:
    """Precompute bounded voxel offsets that could approach the clearance tube."""
    cell_clearance_max = shaft_radius_mm + sample_spacing_mm
    center_reach_mm = cell_clearance_max + voxel_half_diagonal_mm
    offset_reach_mm = cell_clearance_max + 2.0 * voxel_half_diagonal_mm
    row_norms = np.linalg.norm(model_to_voxel_linear, axis=1)
    maxima_float = row_norms * center_reach_mm + 0.5 + 1e-9
    if (
        not np.isfinite(maxima_float).all()
        or np.any(maxima_float > (_MAX_CLEARANCE_BOX_CELLS // 2))
    ):
        raise ValueError(
            "voxel affine and scope dimensions exceed the bounded clearance-neighborhood limit."
        )
    maxima = np.ceil(maxima_float).astype(np.int64)
    box_cells = 1
    for maximum in maxima:
        width = 2 * int(maximum) + 1
        if width > _MAX_CLEARANCE_BOX_CELLS or box_cells > _MAX_CLEARANCE_BOX_CELLS // width:
            raise ValueError(
                "voxel affine and scope dimensions exceed the bounded clearance-neighborhood limit."
            )
        box_cells *= width

    offsets: list[tuple[int, int, int]] = []
    max_squared = (offset_reach_mm + 1e-8) ** 2
    for first in range(-int(maxima[0]), int(maxima[0]) + 1):
        for second in range(-int(maxima[1]), int(maxima[1]) + 1):
            for third in range(-int(maxima[2]), int(maxima[2]) + 1):
                offset = np.asarray((first, second, third), dtype=np.float64)
                model_offset = voxel_to_model_linear @ offset
                if float(np.dot(model_offset, model_offset)) <= max_squared:
                    offsets.append((first, second, third))
                    if len(offsets) > _MAX_CLEARANCE_OFFSETS:
                        raise ValueError(
                            "voxel affine and scope dimensions exceed the bounded clearance-offset limit."
                        )
    return np.asarray(offsets, dtype=np.int64)


@dataclass(frozen=True, slots=True)
class VirtualScopeConfig:
    """Dimensions and sampling settings for the synthetic scope and view."""

    max_insertion_depth_mm: float = 30.0
    shaft_radius_mm: float = 1.5
    sample_spacing_mm: float = 0.75
    camera_width: int = 64
    camera_height: int = 48
    camera_fov_y_deg: float = 70.0
    camera_near_mm: float = 0.5
    camera_far_mm: float = 30.0
    camera_offset_mm: float = 0.0
    display_hu_range: tuple[float, float] = (-1000.0, 1000.0)

    def __post_init__(self) -> None:
        for name in (
            "max_insertion_depth_mm",
            "shaft_radius_mm",
            "sample_spacing_mm",
            "camera_near_mm",
            "camera_far_mm",
        ):
            value = _finite_float(name, getattr(self, name))
            object.__setattr__(self, name, value)
        offset = _finite_float("camera_offset_mm", self.camera_offset_mm)
        object.__setattr__(self, "camera_offset_mm", offset)
        fov = _finite_float("camera_fov_y_deg", self.camera_fov_y_deg)
        object.__setattr__(self, "camera_fov_y_deg", fov)

        if self.max_insertion_depth_mm <= 0:
            raise ValueError("max_insertion_depth_mm must be positive.")
        if self.shaft_radius_mm < 0:
            raise ValueError("shaft_radius_mm cannot be negative.")
        if self.sample_spacing_mm <= 0:
            raise ValueError("sample_spacing_mm must be positive.")
        if not isinstance(self.camera_width, int) or self.camera_width < 1:
            raise ValueError("camera_width must be a positive integer.")
        if not isinstance(self.camera_height, int) or self.camera_height < 1:
            raise ValueError("camera_height must be a positive integer.")
        if not 0.0 < self.camera_fov_y_deg < 179.0:
            raise ValueError("camera_fov_y_deg must be between 0 and 179 degrees.")
        if self.camera_near_mm < 0:
            raise ValueError("camera_near_mm cannot be negative.")
        if self.camera_far_mm <= self.camera_near_mm:
            raise ValueError("camera_far_mm must exceed camera_near_mm.")
        if self.camera_offset_mm < 0:
            raise ValueError("camera_offset_mm cannot be negative.")
        if self.camera_offset_mm / self.sample_spacing_mm > _MAX_COLLISION_CHECKS:
            raise ValueError("camera_offset_mm exceeds the bounded collision-work limit.")
        hu_range = tuple(_finite_float("display_hu_range value", v) for v in self.display_hu_range)
        if len(hu_range) != 2 or hu_range[1] <= hu_range[0]:
            raise ValueError("display_hu_range must be an increasing (low, high) pair.")
        object.__setattr__(self, "display_hu_range", hu_range)


@dataclass(frozen=True, slots=True)
class ScopeMotionCommand:
    """Incremental motion: +insertion advances, −insertion withdraws.

    Angles are degrees about the scope's local axes, applied in yaw-Y,
    pitch-X, roll-Z order while pivoting around the fixed nostril entry point.
    With scope +Z forward, positive yaw turns the tip toward local +X.
    """

    insertion_mm: float = 0.0
    yaw_deg: float = 0.0
    pitch_deg: float = 0.0
    roll_deg: float = 0.0

    def __post_init__(self) -> None:
        for name in ("insertion_mm", "yaw_deg", "pitch_deg", "roll_deg"):
            object.__setattr__(self, name, _finite_float(name, getattr(self, name)))


@dataclass(frozen=True, slots=True)
class MotionResult:
    """Outcome and resulting tip pose for one motion request."""

    accepted: bool
    reason: str
    pose_ct_from_scope: NDArray[np.float64]
    insertion_depth_mm: float
    sampled_pose_count: int
    checked_point_count: int

    def __post_init__(self) -> None:
        object.__setattr__(self, "pose_ct_from_scope", _readonly(self.pose_ct_from_scope, dtype=np.float64))


@dataclass(frozen=True, slots=True)
class VirtualCameraView:
    """Synthetic camera output synchronized with the accepted tip pose."""

    pose_ct_from_camera: NDArray[np.float64]
    image_rgb: NDArray[np.uint8]
    local_window_mask: NDArray[np.bool_]
    difference_mask_2d: NDArray[np.bool_]

    def __post_init__(self) -> None:
        object.__setattr__(self, "pose_ct_from_camera", _readonly(self.pose_ct_from_camera, dtype=np.float64))
        object.__setattr__(self, "image_rgb", _readonly(self.image_rgb, dtype=np.uint8))
        object.__setattr__(self, "local_window_mask", _readonly(self.local_window_mask, dtype=np.bool_))
        object.__setattr__(self, "difference_mask_2d", _readonly(self.difference_mask_2d, dtype=np.bool_))


class VirtualEndoscopeSimulator:
    """Move a rigid virtual scope through a permitted CT-grid space.

    The input affine maps array-order voxel indices to CT-frame millimeters.
    ``entry_pose_ct_from_scope`` places the scope tip at the fixed nostril
    entry at insertion depth zero. Insertion lengthens the in-space straight
    shaft from that point to the tip. An orientation command pivots around the
    entry. The entire shaft and its radius are sampled for every intermediate
    pose before state is updated.
    """

    def __init__(
        self,
        ct_hu: Any,
        permitted_space_mask: Any,
        tissue_mask: Any,
        voxel_to_ct_mm: Any,
        *,
        ct_frame_id: str,
        units: str,
        entry_pose_ct_from_scope: Any,
        config: VirtualScopeConfig | None = None,
    ) -> None:
        if units != "mm":
            raise ValueError("units must be explicitly declared as 'mm'.")
        if not isinstance(ct_frame_id, str) or not ct_frame_id.strip():
            raise ValueError("ct_frame_id must be a non-empty string.")

        ct = np.asarray(ct_hu, dtype=np.float32)
        if ct.ndim != 3:
            raise ValueError(f"ct_hu must be 3D; received shape {ct.shape}.")
        if not np.isfinite(ct).all():
            raise ValueError("ct_hu must contain only finite values.")
        permitted = binary_mask(
            permitted_space_mask, ndim=3, name="permitted_space_mask"
        )
        tissue = binary_mask(tissue_mask, ndim=3, name="tissue_mask")
        if ct.shape != permitted.shape or ct.shape != tissue.shape:
            raise ValueError("CT, permitted-space mask, and tissue mask must share one grid.")
        if not permitted.any():
            raise ValueError("permitted_space_mask must contain at least one voxel.")
        if not tissue.any():
            raise ValueError("tissue_mask must contain at least one voxel.")
        if np.any(permitted & tissue):
            raise ValueError("permitted_space_mask and tissue_mask must not overlap.")

        self._ct_hu = _readonly(ct, dtype=np.float32)
        self._permitted_space_mask = permitted
        self._tissue_mask = tissue
        self._voxel_to_ct_mm = ct_affine_mm(
            voxel_to_ct_mm, name="voxel_to_ct_mm"
        )
        self._ct_from_voxel_linear = self._voxel_to_ct_mm[:3, :3]
        self._voxel_from_ct_linear = np.linalg.inv(self._ct_from_voxel_linear)
        self._voxel_half_diagonal_mm = _voxel_cell_geometry(
            self._ct_from_voxel_linear
        )
        self._ct_origin_mm = self._voxel_to_ct_mm[:3, 3]
        self._ct_frame_id = ct_frame_id.strip()
        self._units = units
        self.config = config or VirtualScopeConfig()
        self._clearance_offsets = _build_clearance_offsets(
            self._ct_from_voxel_linear,
            self._voxel_from_ct_linear,
            shaft_radius_mm=self.config.shaft_radius_mm,
            sample_spacing_mm=self.config.sample_spacing_mm,
            voxel_half_diagonal_mm=self._voxel_half_diagonal_mm,
        )

        entry_pose = _rigid_pose(
            entry_pose_ct_from_scope,
            name="entry_pose_ct_from_scope",
        )
        self._entry_position_ct_mm = _readonly(entry_pose[:3, 3], dtype=np.float64)
        self._pose_ct_from_scope = entry_pose
        self._insertion_depth_mm = 0.0

        valid, reason, point_count = self._check_shaft_pose(
            self._pose_ct_from_scope, self._insertion_depth_mm,
            motion_translation_half_mm=0.0,
            motion_rotation_half_mm=0.0,
        )
        if not valid:
            raise ValueError(f"The nostril entry pose is unsafe: {reason}")

    @property
    def ct_hu(self) -> NDArray[np.float32]:
        return self._ct_hu

    @property
    def permitted_space_mask(self) -> NDArray[np.bool_]:
        return self._permitted_space_mask

    @property
    def tissue_mask(self) -> NDArray[np.bool_]:
        return self._tissue_mask

    @property
    def voxel_to_ct_mm(self) -> NDArray[np.float64]:
        return self._voxel_to_ct_mm

    @property
    def ct_frame_id(self) -> str:
        return self._ct_frame_id

    @property
    def units(self) -> str:
        return self._units

    @property
    def insertion_depth_mm(self) -> float:
        return self._insertion_depth_mm

    @property
    def pose_ct_from_scope(self) -> NDArray[np.float64]:
        """Current ``T_CT_from_scope``; scope origin is its distal tip."""
        return _readonly(self._pose_ct_from_scope, dtype=np.float64)

    @property
    def camera_pose_ct_from_camera(self) -> NDArray[np.float64]:
        """Current camera transform derived from the accepted scope tip pose."""
        camera_from_scope = np.eye(4, dtype=np.float64)
        camera_from_scope[2, 3] = self.config.camera_offset_mm
        return _readonly(self._pose_ct_from_scope @ camera_from_scope, dtype=np.float64)

    def command_motion(self, command: ScopeMotionCommand) -> MotionResult:
        """Request an insertion/withdrawal and/or orientation change.

        If any sampled point on the swept, full in-space shaft or its radius
        lies outside ``permitted_space_mask``, the request is rejected and all
        state remains unchanged.
        """
        if not isinstance(command, ScopeMotionCommand):
            raise TypeError("command must be a ScopeMotionCommand.")

        start_depth = self._insertion_depth_mm
        end_depth = start_depth + command.insertion_mm
        if end_depth < -1e-9:
            return self._rejected_motion(
                "withdrawal would move the tip behind the nostril entry point.",
                sampled_pose_count=0,
                checked_point_count=0,
            )
        if end_depth > self.config.max_insertion_depth_mm + 1e-9:
            return self._rejected_motion(
                "requested insertion exceeds max_insertion_depth_mm.",
                sampled_pose_count=0,
                checked_point_count=0,
            )
        end_depth = max(0.0, end_depth)

        yaw = np.deg2rad(command.yaw_deg)
        pitch = np.deg2rad(command.pitch_deg)
        roll = np.deg2rad(command.roll_deg)
        angular_bound = abs(yaw) + abs(pitch) + abs(roll)
        max_depth = max(start_depth, end_depth)
        rotating_radius_mm = (
            max_depth
            + self.config.shaft_radius_mm
            + self.config.camera_offset_mm
        )
        path_bound_mm = abs(command.insertion_mm) + rotating_radius_mm * angular_bound
        if (
            not np.isfinite(path_bound_mm)
            or path_bound_mm / self.config.sample_spacing_mm > _MAX_MOTION_SAMPLES
        ):
            return self._rejected_motion(
                "requested motion exceeds the bounded collision-work limit.",
                sampled_pose_count=0,
                checked_point_count=0,
            )
        step_count = max(1, int(np.ceil(path_bound_mm / self.config.sample_spacing_mm)))
        if step_count > _MAX_MOTION_SAMPLES:
            return self._rejected_motion(
                "requested motion exceeds the bounded collision-work limit.",
                sampled_pose_count=0,
                checked_point_count=0,
            )

        shaft_station_count = max(
            1, int(np.ceil(max(start_depth, end_depth) / self.config.sample_spacing_mm))
        ) + 1
        camera_station_count = (
            max(1, int(np.ceil(self.config.camera_offset_mm / self.config.sample_spacing_mm)))
            if self.config.camera_offset_mm > 0
            else 0
        )
        estimated_checks = (
            (2 * step_count + 1)
            * (shaft_station_count + camera_station_count)
            * len(self._clearance_offsets)
        )
        if estimated_checks > _MAX_COLLISION_CHECKS:
            return self._rejected_motion(
                "requested motion exceeds the bounded collision-work limit.",
                sampled_pose_count=0,
                checked_point_count=0,
            )
        translation_half_step_mm = abs(end_depth - start_depth) / (2.0 * step_count)
        rotation_half_step_mm = rotating_radius_mm * angular_bound / (2.0 * step_count)

        start_rotation = self._pose_ct_from_scope[:3, :3]
        entry = np.asarray(self._entry_position_ct_mm)
        checked_points = 0
        candidate_pose = self._pose_ct_from_scope

        def pose_at(fraction: float) -> tuple[NDArray[np.float64], float]:
            rotation = (
                start_rotation
                @ _rotation_y(yaw * fraction)
                @ _rotation_x(pitch * fraction)
                @ _rotation_z(roll * fraction)
            )
            depth = start_depth + (end_depth - start_depth) * fraction
            position = entry + depth * rotation[:, 2]
            candidate_pose_array = np.eye(4, dtype=np.float64)
            candidate_pose_array[:3, :3] = rotation
            candidate_pose_array[:3, 3] = position
            return candidate_pose_array, depth

        sampled_pose_count = 0
        candidate_pose, candidate_depth = pose_at(0.0)
        valid, reason, count = self._check_shaft_pose(
            candidate_pose,
            candidate_depth,
            motion_translation_half_mm=0.0,
            motion_rotation_half_mm=0.0,
        )
        sampled_pose_count += 1
        checked_points += count
        if not valid:
            return self._rejected_motion(
                f"clearance check rejected start pose: {reason}",
                sampled_pose_count=sampled_pose_count,
                checked_point_count=checked_points,
            )

        for step in range(step_count):
            midpoint_pose, midpoint_depth = pose_at((step + 0.5) / step_count)
            valid, reason, count = self._check_shaft_pose(
                midpoint_pose,
                midpoint_depth,
                motion_translation_half_mm=translation_half_step_mm,
                motion_rotation_half_mm=rotation_half_step_mm,
            )
            sampled_pose_count += 1
            checked_points += count
            if not valid:
                return self._rejected_motion(
                    f"clearance check rejected motion interval {step}/{step_count}: {reason}",
                    sampled_pose_count=sampled_pose_count,
                    checked_point_count=checked_points,
                )

            candidate_pose, candidate_depth = pose_at((step + 1) / step_count)
            valid, reason, count = self._check_shaft_pose(
                candidate_pose,
                candidate_depth,
                motion_translation_half_mm=0.0,
                motion_rotation_half_mm=0.0,
            )
            sampled_pose_count += 1
            checked_points += count
            if not valid:
                return self._rejected_motion(
                    f"clearance check rejected endpoint {step + 1}/{step_count}: {reason}",
                    sampled_pose_count=sampled_pose_count,
                    checked_point_count=checked_points,
                )

        self._pose_ct_from_scope = _rigid_pose(
            candidate_pose, name="accepted_pose_ct_from_scope"
        )
        self._insertion_depth_mm = end_depth
        return MotionResult(
            accepted=True,
            reason="accepted: sampled swept shaft fits within the bounded voxel-clearance checks.",
            pose_ct_from_scope=self._pose_ct_from_scope,
            insertion_depth_mm=self._insertion_depth_mm,
            sampled_pose_count=sampled_pose_count,
            checked_point_count=checked_points,
        )

    def render_view(
        self,
        *,
        known_modified_mask: Any | None = None,
    ) -> VirtualCameraView:
        """Render a deterministic synthetic camera view and local CT window.

        Red difference pixels are derived only from ``known_modified_mask``.
        A changed voxel is shown only if it is the first tissue hit on a ray;
        modified voxels hidden behind nearer tissue stay uncolored.
        """
        modified: NDArray[np.bool_] | None = None
        if known_modified_mask is not None:
            modified = binary_mask(
                known_modified_mask, ndim=3, name="known_modified_mask"
            )
            if modified.shape != self._ct_hu.shape:
                raise ValueError("known_modified_mask must match the CT grid shape.")

        camera_pose = self.camera_pose_ct_from_camera
        height = self.config.camera_height
        width = self.config.camera_width
        image = np.zeros((height, width, 3), dtype=np.uint8)
        local_window = np.zeros(self._ct_hu.shape, dtype=bool)
        difference = np.zeros((height, width), dtype=bool)

        focal = height / (2.0 * np.tan(np.deg2rad(self.config.camera_fov_y_deg) / 2.0))
        center_x = (width - 1.0) / 2.0
        center_y = (height - 1.0) / 2.0
        camera_rotation = camera_pose[:3, :3]
        camera_position = camera_pose[:3, 3]
        hu_low, hu_high = self.config.display_hu_range

        for row in range(height):
            y_norm = (row - center_y) / focal
            for col in range(width):
                x_norm = (col - center_x) / focal
                ray_scale = np.sqrt(1.0 + x_norm**2 + y_norm**2)
                depth_count = max(
                    1,
                    int(np.ceil(
                        (self.config.camera_far_mm - self.config.camera_near_mm)
                        * ray_scale
                        / self.config.sample_spacing_mm
                    )),
                )
                camera_depths = np.linspace(
                    self.config.camera_near_mm,
                    self.config.camera_far_mm,
                    depth_count + 1,
                    dtype=np.float64,
                )
                points_camera = np.column_stack(
                    (
                        np.full_like(camera_depths, x_norm) * camera_depths,
                        np.full_like(camera_depths, y_norm) * camera_depths,
                        camera_depths,
                    )
                )
                points_ct = points_camera @ camera_rotation.T + camera_position
                voxel_float = (
                    points_ct - self._ct_origin_mm
                ) @ self._voxel_from_ct_linear.T
                voxel_index = np.rint(voxel_float).astype(np.int64)
                in_bounds = np.all(
                    (voxel_index >= 0)
                    & (voxel_index < np.asarray(self._ct_hu.shape)),
                    axis=1,
                )
                if not np.any(in_bounds):
                    continue

                indices = voxel_index[in_bounds]
                x_idx, y_idx, z_idx = indices.T
                local_window[x_idx, y_idx, z_idx] = True
                tissue_hits = self._tissue_mask[x_idx, y_idx, z_idx]
                if not np.any(tissue_hits):
                    continue
                first_hit = int(np.flatnonzero(tissue_hits)[0])
                hit_index = indices[first_hit]
                hu = float(self._ct_hu[tuple(hit_index)])
                gray = int(np.clip(round((hu - hu_low) / (hu_high - hu_low) * 255.0), 0, 255))
                image[row, col] = (gray, gray, gray)

                if modified is not None and modified[tuple(hit_index)]:
                    difference[row, col] = True
                    image[row, col] = (255, 0, 0)

        return VirtualCameraView(
            pose_ct_from_camera=camera_pose,
            image_rgb=image,
            local_window_mask=local_window,
            difference_mask_2d=difference,
        )

    def _rejected_motion(
        self,
        reason: str,
        *,
        sampled_pose_count: int,
        checked_point_count: int,
    ) -> MotionResult:
        return MotionResult(
            accepted=False,
            reason=reason,
            pose_ct_from_scope=self._pose_ct_from_scope,
            insertion_depth_mm=self._insertion_depth_mm,
            sampled_pose_count=sampled_pose_count,
            checked_point_count=checked_point_count,
        )

    def _check_shaft_pose(
        self,
        pose_ct_from_scope: Any,
        insertion_depth_mm: float,
        *,
        motion_translation_half_mm: float,
        motion_rotation_half_mm: float,
    ) -> tuple[bool, str, int]:
        """Check centerline samples with clearance for the continuous tube and cells."""
        depth = max(0.0, float(insertion_depth_mm))
        spacing = self.config.sample_spacing_mm
        axial_count = max(1, int(np.ceil(depth / spacing)))
        pose = np.asarray(pose_ct_from_scope, dtype=np.float64)
        scope_axis = pose[:3, 2]
        axial_cell_support, radial_cell_support = self._voxel_projection_support(scope_axis)
        checked_points = 0

        for station in range(axial_count + 1):
            distance = depth * station / axial_count
            point_ct = pose[:3, 3] - scope_axis * distance
            if depth <= 0.0:
                axial_gap_positive = 0.0
                axial_gap_negative = 0.0
                entry_fraction = 0.0
            elif station == 0:
                axial_gap_positive = 0.0
                axial_gap_negative = depth / (2.0 * axial_count)
                entry_fraction = 1.0
            elif station == axial_count:
                axial_gap_positive = depth / (2.0 * axial_count)
                axial_gap_negative = 0.0
                entry_fraction = 0.0
            else:
                axial_gap_positive = depth / (2.0 * axial_count)
                axial_gap_negative = depth / (2.0 * axial_count)
                entry_fraction = 1.0 - station / axial_count
            translation_fraction = (
                min(1.0, entry_fraction + axial_gap_positive / depth)
                if depth > 0.0
                else 0.0
            )
            valid, checked = self._check_centerline_clearance(
                point_ct,
                scope_axis,
                shaft_radius_mm=self.config.shaft_radius_mm,
                axial_gap_positive_mm=axial_gap_positive,
                axial_gap_negative_mm=axial_gap_negative,
                motion_translation_mm=motion_translation_half_mm * translation_fraction,
                motion_rotation_mm=motion_rotation_half_mm,
                axial_cell_support_mm=axial_cell_support,
                radial_cell_support_mm=radial_cell_support,
            )
            checked_points += checked
            if not valid:
                return False, "shaft clearance intersects a forbidden voxel cell or grid boundary", checked_points

        camera_offset = self.config.camera_offset_mm
        if camera_offset > 0.0:
            camera_count = max(1, int(np.ceil(camera_offset / spacing)))
            camera_gap = camera_offset / (2.0 * camera_count)
            for station in range(1, camera_count + 1):
                distance = camera_offset * station / camera_count
                point_ct = pose[:3, 3] + scope_axis * distance
                valid, checked = self._check_centerline_clearance(
                    point_ct,
                    scope_axis,
                    shaft_radius_mm=self.config.shaft_radius_mm,
                    axial_gap_positive_mm=camera_gap,
                    axial_gap_negative_mm=camera_gap,
                    motion_translation_mm=motion_translation_half_mm,
                    motion_rotation_mm=motion_rotation_half_mm,
                    axial_cell_support_mm=axial_cell_support,
                    radial_cell_support_mm=radial_cell_support,
                )
                checked_points += checked
                if not valid:
                    return False, "camera clearance intersects a forbidden voxel cell or grid boundary", checked_points

        return True, "all bounded shaft clearance checks remain in permitted space", checked_points

    def _check_centerline_clearance(
        self,
        point_ct_mm: NDArray[np.float64],
        scope_axis: NDArray[np.float64],
        *,
        shaft_radius_mm: float,
        axial_gap_positive_mm: float,
        axial_gap_negative_mm: float,
        motion_translation_mm: float,
        motion_rotation_mm: float,
        axial_cell_support_mm: float,
        radial_cell_support_mm: float,
    ) -> tuple[bool, int]:
        """Check a sampled tube against nearby forbidden affine voxel cells."""
        voxel_float = (
            point_ct_mm - self._ct_origin_mm
        ) @ self._voxel_from_ct_linear.T
        if (
            not np.isfinite(voxel_float).all()
            or np.any(np.abs(voxel_float) > (np.iinfo(np.int32).max - 100_000))
        ):
            return False, 1

        base = np.rint(voxel_float).astype(np.int64)
        indices = base[None, :] + self._clearance_offsets
        shape = np.asarray(self._permitted_space_mask.shape, dtype=np.int64)
        in_bounds = np.all((indices >= 0) & (indices < shape), axis=1)
        forbidden = np.ones(len(indices), dtype=bool)
        if np.any(in_bounds):
            inside_indices = indices[in_bounds]
            forbidden[in_bounds] = ~self._permitted_space_mask[
                tuple(inside_indices.T)
            ]
        if not np.any(forbidden):
            return True, len(indices)

        invalid_indices = indices[forbidden]
        delta_voxel = voxel_float[None, :] - invalid_indices
        center_delta_mm = delta_voxel @ self._ct_from_voxel_linear.T
        center_distance = np.linalg.norm(center_delta_mm, axis=1)
        clearance_mm = (
            shaft_radius_mm + max(axial_gap_positive_mm, axial_gap_negative_mm)
            + motion_translation_mm + motion_rotation_mm
        )
        possible = center_distance <= clearance_mm + self._voxel_half_diagonal_mm + _DISTANCE_EPS_MM
        if not np.any(possible):
            return True, len(indices)

        center_delta_mm = center_delta_mm[possible]
        signed_axial = center_delta_mm @ scope_axis
        axial_separation = np.abs(signed_axial)
        directed_gap = np.where(
            signed_axial >= 0.0, axial_gap_negative_mm, axial_gap_positive_mm
        )
        axial_clearance = (
            axial_cell_support_mm + directed_gap + motion_translation_mm + motion_rotation_mm
        )
        axial_outside = np.maximum(0.0, axial_separation - axial_clearance)
        radial_delta_mm = center_delta_mm - np.outer(signed_axial, scope_axis)
        radial_separation = np.linalg.norm(radial_delta_mm, axis=1)
        radial_clearance = radial_cell_support_mm + shaft_radius_mm + motion_rotation_mm
        radial_outside = np.maximum(0.0, radial_separation - radial_clearance)
        if np.any((axial_outside <= _DISTANCE_EPS_MM) & (radial_outside <= _DISTANCE_EPS_MM)):
            return False, len(indices)
        return True, len(indices)

    def _voxel_projection_support(
        self,
        scope_axis: NDArray[np.float64],
    ) -> tuple[float, float]:
        """Bound each affine voxel cell's axial and radial projections."""
        columns = [self._ct_from_voxel_linear[:, index] for index in range(3)]
        axial_support = 0.5 * sum(abs(float(np.dot(scope_axis, column))) for column in columns)
        radial_support = 0.0
        for signs in (
            (-1, -1, -1), (-1, -1, 1), (-1, 1, -1), (-1, 1, 1),
            (1, -1, -1), (1, -1, 1), (1, 1, -1), (1, 1, 1),
        ):
            corner = self._ct_from_voxel_linear @ (0.5 * np.asarray(signs, dtype=np.float64))
            radial_corner = corner - float(np.dot(corner, scope_axis)) * scope_axis
            radial_support = max(radial_support, float(np.linalg.norm(radial_corner)))
        return axial_support, radial_support


def _rotation_x(angle_rad: float) -> NDArray[np.float64]:
    c, s = np.cos(angle_rad), np.sin(angle_rad)
    return np.array(((1.0, 0.0, 0.0), (0.0, c, -s), (0.0, s, c)))


def _rotation_y(angle_rad: float) -> NDArray[np.float64]:
    c, s = np.cos(angle_rad), np.sin(angle_rad)
    return np.array(((c, 0.0, s), (0.0, 1.0, 0.0), (-s, 0.0, c)))


def _rotation_z(angle_rad: float) -> NDArray[np.float64]:
    c, s = np.cos(angle_rad), np.sin(angle_rad)
    return np.array(((c, -s, 0.0), (s, c, 0.0), (0.0, 0.0, 1.0)))


def _rigid_pose(value: Any, *, name: str) -> NDArray[np.float64]:
    """Validate a right-handed scope pose, separate from the voxel affine."""
    matrix = np.asarray(value, dtype=np.float64)
    if matrix.shape != (4, 4):
        raise ValueError(f"{name} must have shape (4, 4); received {matrix.shape}.")
    if not np.isfinite(matrix).all():
        raise ValueError(f"{name} must contain only finite values.")
    if not np.allclose(matrix[3], (0.0, 0.0, 0.0, 1.0), atol=1e-8):
        raise ValueError(f"{name} must have homogeneous last row [0, 0, 0, 1].")
    rotation = matrix[:3, :3]
    determinant = float(np.linalg.det(rotation))
    if (
        not np.allclose(rotation.T @ rotation, np.eye(3), atol=1e-3)
        or not np.isclose(determinant, 1.0, atol=1e-3)
    ):
        raise ValueError(f"{name} must contain a right-handed rigid transform.")
    return _readonly(matrix, dtype=np.float64)
