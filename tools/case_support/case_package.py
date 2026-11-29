"""Versioned synthetic/anatomy handoff packages for the Quest 3 prototype.

Schema v1 stores headerless little-endian volumes, closed Wavefront OBJ
surfaces, and a JSON manifest. Volume arrays use ZYX order and C-order bytes
(X changes fastest). The homogeneous voxel-to-model transform maps column
vectors ``[z, y, x, 1]`` to right-handed model coordinates in millimeters.

The generator creates only a synthetic case and marks it ``demo_only``. The
validator accepts other explicitly sourced packages, but it performs package,
grid, transform, entry-safety, and mesh-structure checks only. It never
assesses clinical validity; ``clinical_validation`` must remain
``not_assessed``. Generated packages belong outside Git, or under the
repository's ignored ``demo_output/`` directory for local Unity import.
"""

from __future__ import annotations

import hashlib
import json
import math
import os
import shutil
import tempfile
from pathlib import Path, PurePosixPath
from typing import Any

import numpy as np

from .virtual_endoscope import (
    ScopeMotionCommand,
    VirtualEndoscopeSimulator,
    VirtualScopeConfig,
    _rigid_pose,
)
from .volume_geometry import ct_affine_mm

CASE_PACKAGE_SCHEMA_ID = "org.ar-sinus-surgery.case-package"
CASE_PACKAGE_SCHEMA_VERSION = "1.0.0"
CASE_PACKAGE_FILENAME = "case_package.json"
_LINEARIZATION = "C-order; x is fastest-changing"
_MAX_MANIFEST_BYTES = 2 * 1024 * 1024
_MAX_ARTIFACT_BYTES = 256 * 1024 * 1024
_MAX_TOTAL_RAW_BYTES = 1024 * 1024 * 1024
_MAX_VOXELS = 64_000_000

_REQUIRED_VOLUMES = {
    "permitted_space": ("|u1", "binary mask"),
    "known_difference": ("|u1", "binary mask"),
}
_OPTIONAL_VOLUME_ROLES = {
    "baseline_hu": ("<i2", "HU"),
    "modified_hu": ("<i2", "HU"),
    "baseline_tissue": ("|u1", "binary mask"),
    "modified_tissue": ("|u1", "binary mask"),
}
_REQUIRED_MESHES = ("baseline_anatomy", "modified_anatomy")


def _sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _json_bytes(value: Any) -> bytes:
    return (json.dumps(value, indent=2, sort_keys=True, allow_nan=False) + "\n").encode("utf-8")


def _is_relative_to(path: Path, parent: Path) -> bool:
    try:
        path.relative_to(parent)
        return True
    except ValueError:
        return False


def _checkout_root() -> Path:
    return Path(__file__).resolve().parents[2]


def _check_output_location(output: Path) -> Path:
    resolved = output.expanduser().resolve()
    if resolved.exists():
        raise FileExistsError(f"output already exists; refusing to reuse it: {resolved}")

    checkout = _checkout_root()
    ignored_demo_root = (checkout / "demo_output").resolve()
    if _is_relative_to(resolved, checkout):
        if resolved == ignored_demo_root or not _is_relative_to(resolved, ignored_demo_root):
            raise ValueError(
                "generated assets must be outside the checkout or inside demo_output"
            )
        return resolved

    # Also avoid accidentally writing into another Git worktree/repository.
    for ancestor in (resolved, *resolved.parents):
        if (ancestor / ".git").exists():
            raise ValueError(
                "generated assets must be outside Git repositories or inside demo_output"
            )
    return resolved


def _artifact_path(package_root: Path, relative_name: Any) -> Path:
    if not isinstance(relative_name, str) or not relative_name:
        raise ValueError("artifact path must be a non-empty package-relative string")
    if "\\" in relative_name or ":" in relative_name:
        raise ValueError("artifact path must use safe POSIX-relative components")
    pure = PurePosixPath(relative_name)
    if pure.is_absolute() or any(part in ("", ".", "..") for part in pure.parts):
        raise ValueError("artifact path must stay inside the package directory")
    if pure.as_posix() != relative_name:
        raise ValueError("artifact path must be normalized and package-relative")

    candidate = package_root.joinpath(*pure.parts)
    cursor = package_root
    for part in pure.parts:
        cursor = cursor / part
        if cursor.is_symlink():
            raise ValueError("artifact paths cannot traverse symbolic links")
    resolved = candidate.resolve(strict=False)
    if not _is_relative_to(resolved, package_root):
        raise ValueError("artifact path resolves outside the package directory")
    return candidate


def _required_dict(value: Any, *, name: str) -> dict[str, Any]:
    if not isinstance(value, dict):
        raise ValueError(f"{name} must be a JSON object")
    return value


def _required_text(value: Any, *, name: str) -> str:
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{name} must be a non-empty string")
    return value.strip()


def _positive_shape(value: Any, *, name: str) -> tuple[int, int, int]:
    if (
        not isinstance(value, list)
        or len(value) != 3
        or any(type(item) is not int or item <= 0 for item in value)
    ):
        raise ValueError(f"{name} must be three positive integer dimensions")
    shape = tuple(value)
    count = math.prod(shape)
    if count > _MAX_VOXELS:
        raise ValueError(f"{name} exceeds the {_MAX_VOXELS:,}-voxel package limit")
    return shape  # type: ignore[return-value]


def _read_json_manifest(package_root: Path) -> dict[str, Any]:
    manifest_path = package_root / CASE_PACKAGE_FILENAME
    if manifest_path.is_symlink() or not manifest_path.is_file():
        raise ValueError(f"missing package manifest: {CASE_PACKAGE_FILENAME}")
    if manifest_path.stat().st_size > _MAX_MANIFEST_BYTES:
        raise ValueError("package manifest exceeds the size limit")
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise ValueError("package manifest is not valid UTF-8 JSON") from exc
    return _required_dict(manifest, name="case_package manifest")


def _load_artifact(
    package_root: Path,
    spec: dict[str, Any],
    *,
    name: str,
    expected_bytes: int | None = None,
) -> bytes:
    path = _artifact_path(package_root, spec.get("path"))
    if not path.is_file():
        raise ValueError(f"missing artifact for {name}: {spec.get('path')}")
    size = path.stat().st_size
    if size > _MAX_ARTIFACT_BYTES:
        raise ValueError(f"artifact for {name} exceeds the size limit")
    if expected_bytes is not None and size != expected_bytes:
        raise ValueError(
            f"artifact byte length for {name} does not match its grid shape and dtype"
        )
    data = path.read_bytes()
    declared_hash = spec.get("sha256")
    if not isinstance(declared_hash, str) or declared_hash != _sha256(data):
        raise ValueError(f"SHA-256 mismatch for artifact {name}")
    return data


def _mask_from_raw(raw: bytes, shape: tuple[int, int, int], *, name: str) -> np.ndarray:
    values = np.frombuffer(raw, dtype=np.uint8).reshape(shape)
    if np.any((values != 0) & (values != 1)):
        raise ValueError(f"{name} must contain only 0/1 mask values")
    return values.astype(bool)


def _rigid_json_transform(value: Any, *, name: str) -> np.ndarray:
    try:
        return np.asarray(_rigid_pose(value, name=name), dtype=np.float64)
    except (TypeError, ValueError) as exc:
        raise ValueError(str(exc)) from exc


def _build_obj(mask: np.ndarray, affine: np.ndarray, *, object_name: str) -> tuple[bytes, int, int, list[list[float]]]:
    """Create a deterministic, closed exposed-voxel-face OBJ surface."""
    shape = mask.shape
    vertex_ids: dict[tuple[int, int, int], int] = {}
    vertices: list[tuple[float, float, float]] = []
    triangles: list[tuple[int, int, int]] = []
    linear = affine[:3, :3]

    # Only occupied voxels need inspection. Neighbors outside the grid count as
    # empty, so the exported boundary is closed at all six grid limits.
    for voxel_array in np.argwhere(mask):
        voxel = tuple(int(axis) for axis in voxel_array)
        for axis in range(3):
            other_axes = [index for index in range(3) if index != axis]
            for side in (-1, 1):
                neighbor = list(voxel)
                neighbor[axis] += side
                if all(0 <= neighbor[i] < shape[i] for i in range(3)) and mask[tuple(neighbor)]:
                    continue

                corners: list[tuple[int, int, int]] = []
                for first_sign, second_sign in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                    corner_twice = [2 * value for value in voxel]
                    corner_twice[axis] += side
                    corner_twice[other_axes[0]] += first_sign
                    corner_twice[other_axes[1]] += second_sign
                    corners.append(tuple(corner_twice))

                index_corners = np.asarray(corners, dtype=np.float64) / 2.0
                model_corners = index_corners @ linear.T + affine[:3, 3]
                outward = linear[:, axis] * side
                normal = np.cross(model_corners[1] - model_corners[0], model_corners[2] - model_corners[0])
                if float(np.dot(normal, outward)) < 0.0:
                    corners.reverse()

                face_vertex_ids: list[int] = []
                for key in corners:
                    if key not in vertex_ids:
                        index_position = np.asarray(key, dtype=np.float64) / 2.0
                        model_position = linear @ index_position + affine[:3, 3]
                        vertex_ids[key] = len(vertices) + 1
                        vertices.append(tuple(float(value) for value in model_position))
                    face_vertex_ids.append(vertex_ids[key])
                triangles.append((face_vertex_ids[0], face_vertex_ids[1], face_vertex_ids[2]))
                triangles.append((face_vertex_ids[0], face_vertex_ids[2], face_vertex_ids[3]))

    lines = ["# Synthetic anatomy surface; coordinates are model-frame mm.", f"o {object_name}"]
    lines.extend("v {:.9g} {:.9g} {:.9g}".format(*vertex) for vertex in vertices)
    lines.extend(f"f {a} {b} {c}" for a, b, c in triangles)
    bounds = np.asarray(vertices, dtype=np.float64)
    bounds_pair = [bounds.min(axis=0).tolist(), bounds.max(axis=0).tolist()]
    return ("\n".join(lines) + "\n").encode("ascii"), len(vertices), len(triangles), bounds_pair


def _inspect_obj(raw: bytes, spec: dict[str, Any], *, name: str) -> None:
    try:
        lines = raw.decode("ascii").splitlines()
    except UnicodeDecodeError as exc:
        raise ValueError(f"mesh {name} is not ASCII Wavefront OBJ") from exc
    vertices: list[tuple[float, float, float]] = []
    faces: list[tuple[int, int, int]] = []
    for line in lines:
        if not line or line.startswith("#") or line.startswith("o "):
            continue
        parts = line.split()
        if parts[0] == "v" and len(parts) == 4:
            try:
                vertex = tuple(float(item) for item in parts[1:])
            except ValueError as exc:
                raise ValueError(f"mesh {name} contains an invalid vertex") from exc
            if not np.isfinite(vertex).all():
                raise ValueError(f"mesh {name} contains a non-finite vertex")
            vertices.append(vertex)
        elif parts[0] == "f" and len(parts) == 4:
            try:
                face = tuple(int(item) for item in parts[1:])
            except ValueError as exc:
                raise ValueError(f"mesh {name} contains an invalid triangle") from exc
            if any(index < 1 or index > len(vertices) for index in face):
                raise ValueError(f"mesh {name} contains an out-of-range vertex index")
            faces.append(face)
        else:
            raise ValueError(f"mesh {name} contains an unsupported OBJ record")

    if len(vertices) != spec.get("vertex_count") or len(faces) != spec.get("triangle_count"):
        raise ValueError(f"mesh {name} vertex/triangle counts do not match the manifest")
    if not vertices or not faces:
        raise ValueError(f"mesh {name} must contain vertices and triangles")
    actual_bounds = np.asarray(vertices, dtype=np.float64)
    triangles = actual_bounds[np.asarray(faces, dtype=np.int64) - 1]
    cross = np.cross(triangles[:, 1] - triangles[:, 0], triangles[:, 2] - triangles[:, 0])
    scale = max(float(np.ptp(actual_bounds, axis=0).max()), 1.0)
    if not np.isfinite(cross).all() or np.any(np.linalg.norm(cross, axis=1) <= 1e-12 * scale * scale):
        raise ValueError(f"mesh {name} contains a degenerate triangle")
    edge_use: dict[tuple[int, int], int] = {}
    edge_direction: dict[tuple[int, int], int] = {}
    unique_faces: set[tuple[int, int, int]] = set()
    for face in faces:
        identity = tuple(sorted(face))
        if identity in unique_faces:
            raise ValueError(f"mesh {name} contains a duplicate triangle")
        unique_faces.add(identity)
        for index in range(3):
            start, end = face[index], face[(index + 1) % 3]
            edge = tuple(sorted((start, end)))
            edge_use[edge] = edge_use.get(edge, 0) + 1
            edge_direction[edge] = edge_direction.get(edge, 0) + (1 if start < end else -1)
    if any(count != 2 for count in edge_use.values()):
        raise ValueError(f"mesh {name} must have exactly two triangles per edge")
    if any(direction != 0 for direction in edge_direction.values()):
        raise ValueError(f"mesh {name} has inconsistent edge orientation")
    # These are structural checks only, not a vertex-manifold, self-intersection,
    # enclosed-volume or mesh-to-voxel equivalence certificate.
    expected_bounds = np.asarray(spec.get("bounds_model_mm"), dtype=np.float64)
    if expected_bounds.shape != (2, 3) or not np.allclose(
        actual_bounds.min(axis=0), expected_bounds[0], atol=1e-6
    ) or not np.allclose(actual_bounds.max(axis=0), expected_bounds[1], atol=1e-6):
        raise ValueError(f"mesh {name} bounds do not match the manifest")


def _validate_provenance(manifest: dict[str, Any]) -> dict[str, Any]:
    provenance = _required_dict(manifest.get("provenance"), name="provenance")
    source_type = _required_text(provenance.get("source_type"), name="provenance.source_type")
    _required_text(provenance.get("source_description"), name="provenance.source_description")
    if type(provenance.get("demo_only")) is not bool:
        raise ValueError("provenance.demo_only must be explicitly true or false")
    if type(provenance.get("real_patient_data")) is not bool:
        raise ValueError("provenance.real_patient_data must be explicitly true or false")
    if "source_reference" not in provenance:
        raise ValueError("provenance.source_reference must be explicitly present")
    source_reference = provenance["source_reference"]
    if source_reference is not None and not isinstance(source_reference, str):
        raise ValueError("provenance.source_reference must be a string or null")
    if source_type == "synthetic" and not provenance["demo_only"]:
        raise ValueError("synthetic provenance must be explicitly marked demo_only")
    if source_type != "synthetic" and not (source_reference or "").strip():
        raise ValueError("non-synthetic provenance requires a source_reference")
    return provenance


def validate_case_package(package_dir: str | Path) -> dict[str, Any]:
    """Validate a v1 case package without loading code or external formats.

    The report confirms file hashes and sizes, grid/mask consistency, affine
    and rigid-transform structure, sampled nostril entry safety using the
    existing virtual-endoscope fixture, and nondegenerate, nonduplicate OBJ triangles with paired, consistently
    oriented edges. Vertex manifoldness, self-intersection, enclosed volume
    and mesh-to-voxel equivalence are not certified.
    Sampling is not a continuous collision guarantee. Clinical validity is
    always reported as ``not_assessed``.
    """
    root = Path(package_dir).expanduser().resolve(strict=True)
    if not root.is_dir():
        raise ValueError("case package path must be a directory")
    manifest = _read_json_manifest(root)

    if manifest.get("schema_id") != CASE_PACKAGE_SCHEMA_ID:
        raise ValueError("unsupported case package schema_id")
    if manifest.get("schema_version") != CASE_PACKAGE_SCHEMA_VERSION:
        raise ValueError(f"unsupported case package schema_version: {manifest.get('schema_version')}")
    _required_text(manifest.get("case_id"), name="case_id")
    provenance = _validate_provenance(manifest)

    validation = _required_dict(manifest.get("validation"), name="validation")
    _required_text(validation.get("status"), name="validation.status")
    if validation.get("clinical_validation") != "not_assessed":
        raise ValueError("validation.clinical_validation must remain 'not_assessed'")

    grid = _required_dict(manifest.get("grid"), name="grid")
    shape = _positive_shape(grid.get("shape_zyx"), name="grid.shape_zyx")
    if grid.get("voxel_axis_order") != ["z", "y", "x"]:
        raise ValueError("grid.voxel_axis_order must be ['z', 'y', 'x']")
    if grid.get("linearization") != _LINEARIZATION:
        raise ValueError("grid.linearization must state the raw C-order layout")

    coordinate = _required_dict(manifest.get("coordinate_system"), name="coordinate_system")
    frame_id = _required_text(coordinate.get("model_frame_id"), name="coordinate_system.model_frame_id")
    if coordinate.get("units") != "mm":
        raise ValueError("coordinate_system.units must be explicitly 'mm'")
    if coordinate.get("voxel_axis_order") != ["z", "y", "x"]:
        raise ValueError("coordinate_system.voxel_axis_order must be ['z', 'y', 'x']")
    try:
        affine = ct_affine_mm(
            coordinate.get("voxel_to_model_mm"), name="voxel_to_model_mm"
        )
    except (TypeError, ValueError) as exc:
        raise ValueError(str(exc)) from exc

    volumes = _required_dict(manifest.get("volumes"), name="volumes")
    for required in _REQUIRED_VOLUMES:
        if required not in volumes:
            raise ValueError(f"missing required volume spec: {required}")
    optional_pair_groups = (
        ("baseline_hu", "modified_hu"),
        ("baseline_tissue", "modified_tissue"),
    )
    for pair in optional_pair_groups:
        if (pair[0] in volumes) != (pair[1] in volumes):
            raise ValueError(f"optional volumes must be supplied as a pair: {pair[0]} and {pair[1]}")

    total_expected_bytes = 0
    for name, spec_value in volumes.items():
        spec = _required_dict(spec_value, name=f"volumes.{name}")
        volume_shape = _positive_shape(spec.get("shape_zyx"), name=f"volumes.{name}.shape_zyx")
        if volume_shape != shape:
            raise ValueError(f"volume {name} grid shape does not match grid.shape_zyx")
        dtype_name = spec.get("dtype")
        if dtype_name not in ("<i2", "|u1"):
            raise ValueError(f"volume {name} has an unsupported raw dtype")
        dtype = np.dtype(dtype_name)
        expected_size = math.prod(shape) * dtype.itemsize
        if expected_size > _MAX_ARTIFACT_BYTES:
            raise ValueError(f"volume {name} exceeds the raw artifact size limit")
        total_expected_bytes += expected_size
    if total_expected_bytes > _MAX_TOTAL_RAW_BYTES:
        raise ValueError("total raw volume payload exceeds the package size limit")

    volume_arrays: dict[str, np.ndarray] = {}
    seen_artifacts: set[str] = set()
    for name, spec_value in volumes.items():
        spec = _required_dict(spec_value, name=f"volumes.{name}")
        volume_shape = _positive_shape(spec.get("shape_zyx"), name=f"volumes.{name}.shape_zyx")
        if volume_shape != shape:
            raise ValueError(f"volume {name} grid shape does not match grid.shape_zyx")
        if spec.get("linearization") != _LINEARIZATION:
            raise ValueError(f"volume {name} has an unsupported raw linearization")
        dtype_name = spec.get("dtype")
        if dtype_name not in ("<i2", "|u1"):
            raise ValueError(f"volume {name} has an unsupported raw dtype")
        volume_roles = {**_REQUIRED_VOLUMES, **_OPTIONAL_VOLUME_ROLES}
        if name in volume_roles and dtype_name != volume_roles[name][0]:
            raise ValueError(f"volume {name} has the wrong dtype for its v1 role")
        if name in volume_roles and spec.get("units") != volume_roles[name][1]:
            raise ValueError(f"volume {name} has the wrong declared units")
        if spec.get("format") != "headerless raw binary":
            raise ValueError(f"volume {name} format must be headerless raw binary")
        artifact = spec.get("path")
        _artifact_path(root, artifact)
        if artifact in seen_artifacts:
            raise ValueError("each package artifact must have a unique relative path")
        seen_artifacts.add(artifact)
        dtype = np.dtype(dtype_name)
        expected_size = math.prod(shape) * dtype.itemsize
        raw = _load_artifact(root, spec, name=f"volume {name}", expected_bytes=expected_size)
        if dtype_name == "|u1":
            volume_arrays[name] = _mask_from_raw(raw, shape, name=name)
        else:
            volume_arrays[name] = np.frombuffer(raw, dtype=dtype).reshape(shape)

    permitted = volume_arrays["permitted_space"]
    known_difference = volume_arrays["known_difference"]
    if not permitted.any():
        raise ValueError("permitted_space must contain at least one voxel")
    if not known_difference.any():
        raise ValueError("known_difference must contain a non-empty controlled change")

    has_tissue_masks = "baseline_tissue" in volume_arrays
    if has_tissue_masks:
        baseline_tissue = volume_arrays["baseline_tissue"]
        modified_tissue = volume_arrays["modified_tissue"]
        if not baseline_tissue.any():
            raise ValueError("baseline_tissue must contain at least one voxel")
        if np.any(permitted & baseline_tissue):
            raise ValueError("permitted_space and baseline_tissue must not overlap")
        if np.any(known_difference & ~baseline_tissue):
            raise ValueError("known_difference must be contained in baseline_tissue")
        if not np.array_equal(modified_tissue, baseline_tissue & ~known_difference):
            raise ValueError("modified_tissue must equal baseline_tissue minus known_difference")

    has_hu = "baseline_hu" in volume_arrays
    if has_hu:
        baseline_hu = volume_arrays["baseline_hu"]
        modified_hu = volume_arrays["modified_hu"]
        if np.array_equal(baseline_hu, modified_hu):
            raise ValueError("baseline_hu and modified_hu must differ in the known-change package")
        if not np.array_equal(baseline_hu[~known_difference], modified_hu[~known_difference]):
            raise ValueError("baseline_hu and modified_hu may differ only in known_difference")

    meshes = _required_dict(manifest.get("meshes"), name="meshes")
    for required in _REQUIRED_MESHES:
        if required not in meshes:
            raise ValueError(f"missing required mesh spec: {required}")
    mesh_summary: dict[str, bool] = {}
    for name, spec_value in meshes.items():
        spec = _required_dict(spec_value, name=f"meshes.{name}")
        if spec.get("format") != "Wavefront OBJ":
            raise ValueError(f"mesh {name} must declare Wavefront OBJ format")
        if spec.get("coordinate_frame") != frame_id or spec.get("units") != "mm":
            raise ValueError(f"mesh {name} coordinate frame and units must match the model frame")
        source_mask = spec.get("source_mask_volume")
        if source_mask is not None:
            if not isinstance(source_mask, str) or source_mask not in volumes:
                raise ValueError(f"mesh {name} declares an unavailable source volume")
            if spec.get("source_mask_sha256") != volumes[source_mask].get("sha256"):
                raise ValueError(f"mesh {name} source volume hash does not match the manifest")
        artifact = spec.get("path")
        _artifact_path(root, artifact)
        if artifact in seen_artifacts:
            raise ValueError("each package artifact must have a unique relative path")
        seen_artifacts.add(artifact)
        raw = _load_artifact(root, spec, name=f"mesh {name}")
        _inspect_obj(raw, spec, name=name)
        mesh_summary[name] = True

    scope = _required_dict(manifest.get("scope"), name="scope")
    entry_voxel = scope.get("entry_voxel_zyx")
    if (
        not isinstance(entry_voxel, list)
        or len(entry_voxel) != 3
        or any(type(item) is not int for item in entry_voxel)
        or any(item < 0 or item >= shape[index] for index, item in enumerate(entry_voxel))
    ):
        raise ValueError("scope.entry_voxel_zyx must be an in-grid integer ZYX index")
    entry_pose = _rigid_json_transform(
        scope.get("T_model_from_scope_at_entry"), name="T_model_from_scope_at_entry"
    )
    config_value = _required_dict(scope.get("simulator_config"), name="scope.simulator_config")
    try:
        config = VirtualScopeConfig(**config_value)
    except (TypeError, ValueError) as exc:
        raise ValueError(f"invalid scope.simulator_config: {exc}") from exc
    diameter_value = scope.get("scope_diameter_mm")
    if isinstance(diameter_value, bool) or not isinstance(diameter_value, (int, float)):
        raise ValueError("scope.scope_diameter_mm must be a finite number")
    if not np.isfinite(diameter_value) or not np.isclose(
        diameter_value, 2.0 * config.shaft_radius_mm, atol=1e-8
    ):
        raise ValueError("scope.scope_diameter_mm must equal twice the configured shaft radius")

    tip_camera = _required_dict(scope.get("tip_camera"), name="scope.tip_camera")
    if tip_camera.get("forward_axis_in_scope") != "+Z":
        raise ValueError("scope tip-camera forward axis must be explicitly +Z")
    camera_transform = _rigid_json_transform(
        tip_camera.get("T_scope_from_camera"), name="T_scope_from_camera"
    )
    expected_camera = np.eye(4, dtype=np.float64)
    if not np.allclose(camera_transform, expected_camera, atol=1e-8) or config.camera_offset_mm != 0.0:
        raise ValueError("v1 simulator requires an identity-oriented camera located at the scope tip")

    # The collision check is intentionally based on the permitted-space grid.
    # If segmented tissue/HU volumes are absent, lightweight placeholder arrays
    # keep this shared simulator check from implying mesh or HU validation.
    simulator_tissue = (
        volume_arrays["baseline_tissue"]
        if has_tissue_masks
        else ~permitted
    )
    if not simulator_tissue.any():
        raise ValueError("permitted_space must leave at least one outside voxel for collision validation")
    simulator = VirtualEndoscopeSimulator(
        ct_hu=(volume_arrays["baseline_hu"] if has_hu else np.zeros(shape, dtype=np.int16)),
        permitted_space_mask=permitted,
        tissue_mask=simulator_tissue,
        voxel_to_ct_mm=affine,
        ct_frame_id=frame_id,
        units="mm",
        entry_pose_ct_from_scope=entry_pose,
        config=config,
    )
    validation_insertion = scope.get("validation_insertion_mm")
    if isinstance(validation_insertion, bool) or not isinstance(validation_insertion, (int, float)):
        raise ValueError("scope.validation_insertion_mm must be a finite number")
    validation_insertion = float(validation_insertion)
    if not np.isfinite(validation_insertion) or not 0.0 <= validation_insertion <= config.max_insertion_depth_mm:
        raise ValueError("scope.validation_insertion_mm must be within configured insertion limits")
    motion = simulator.command_motion(ScopeMotionCommand(insertion_mm=validation_insertion))
    if not motion.accepted:
        raise ValueError(f"scope validation insertion was unsafe: {motion.reason}")

    expected_entry_model = affine @ np.asarray((*entry_voxel, 1.0), dtype=np.float64)
    if not np.allclose(entry_pose[:3, 3], expected_entry_model[:3], atol=1e-6):
        raise ValueError("scope entry pose translation does not match entry_voxel_zyx")

    if meshes["baseline_anatomy"].get("sha256") == meshes["modified_anatomy"].get("sha256"):
        raise ValueError("baseline and modified anatomy meshes must encode different geometry")

    return {
        "status": "valid",
        "schema_version": CASE_PACKAGE_SCHEMA_VERSION,
        "case_id": manifest["case_id"],
        "grid_shape_zyx": list(shape),
        "known_difference_voxel_count": int(known_difference.sum()),
        "entry_safe": True,
        "validation_insertion_mm": validation_insertion,
        "validation_motion_accepted": True,
        "collision_check": "bounded sampled centerline/interval clearance; not formal continuous collision detection",
        "entry_safety_basis": "permitted_space_grid; affine-cell bounds, not mesh collision",
        "mesh_topology_checks": mesh_summary,
        "hu_available": has_hu,
        "tissue_masks_available": has_tissue_masks,
        "demo_only": provenance["demo_only"],
        "clinical_validation": "not_assessed",
        "validation_scope": "structural_and_geometry_checks_only",
    }


def _write_artifact(root: Path, relative_path: str, data: bytes) -> dict[str, str]:
    destination = root.joinpath(*PurePosixPath(relative_path).parts)
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_bytes(data)
    return {"path": relative_path, "sha256": _sha256(data)}


def _volume_spec(
    root: Path,
    name: str,
    array: np.ndarray,
    *,
    dtype_name: str,
    units: str,
) -> dict[str, Any]:
    cast = np.asarray(array, dtype=np.dtype(dtype_name), order="C")
    raw = cast.tobytes(order="C")
    relative = f"volumes/{name}.{ 'i16le' if dtype_name == '<i2' else 'u8' }"
    artifact = _write_artifact(root, relative, raw)
    return {
        **artifact,
        "format": "headerless raw binary",
        "dtype": dtype_name,
        "units": units,
        "shape_zyx": list(cast.shape),
        "linearization": _LINEARIZATION,
    }


def _mesh_spec(
    root: Path,
    name: str,
    mask: np.ndarray,
    *,
    source_mask_volume: str,
    source_mask_sha256: str,
    affine: np.ndarray,
    frame_id: str,
) -> dict[str, Any]:
    raw, vertex_count, triangle_count, bounds = _build_obj(mask, affine, object_name=name)
    relative = f"models/{name}.obj"
    artifact = _write_artifact(root, relative, raw)
    return {
        **artifact,
        "format": "Wavefront OBJ",
        "coordinate_frame": frame_id,
        "units": "mm",
        "source_mask_volume": source_mask_volume,
        "source_mask_sha256": source_mask_sha256,
        "surface_method": "exposed_voxel_faces_v1",
        "vertex_count": vertex_count,
        "triangle_count": triangle_count,
        "bounds_model_mm": bounds,
    }


def _synthetic_arrays() -> tuple[dict[str, np.ndarray], np.ndarray, list[int]]:
    shape = (64, 48, 48)
    z, y, x = np.indices(shape)
    outer = (
        ((x - 24.0) / 18.0) ** 2
        + ((y - 24.0) / 18.0) ** 2
        + ((z - 32.0) / 31.0) ** 2
    ) <= 1.0
    permitted = (
        ((x - 24) ** 2 + (y - 24) ** 2 <= 6**2)
        & (z <= 58)
    )
    baseline_tissue = outer & ~permitted
    known_difference = (
        baseline_tissue
        & (30 <= z) & (z <= 38)
        & (21 <= y) & (y <= 27)
        & (31 <= x) & (x <= 35)
    )
    modified_tissue = baseline_tissue & ~known_difference

    baseline_hu = np.full(shape, -1000, dtype=np.int16)
    baseline_hu[baseline_tissue] = 250
    baseline_hu[baseline_tissue] += ((z[baseline_tissue] - 32) * 2).astype(np.int16)
    modified_hu = baseline_hu.copy()
    modified_hu[known_difference] = -1000

    affine = np.asarray(
        (
            (0.0, 0.0, 0.5, -12.0),
            (0.0, 0.5, 0.0, -12.0),
            (0.5, 0.0, 0.0, -16.0),
            (0.0, 0.0, 0.0, 1.0),
        ),
        dtype=np.float64,
    )
    arrays = {
        "baseline_hu": baseline_hu,
        "modified_hu": modified_hu,
        "permitted_space": permitted.astype(np.uint8),
        "baseline_tissue": baseline_tissue.astype(np.uint8),
        "modified_tissue": modified_tissue.astype(np.uint8),
        "known_difference": known_difference.astype(np.uint8),
    }
    return arrays, affine, [0, 24, 24]


def generate_synthetic_case_package(output_dir: str | Path) -> Path:
    """Generate and validate a version-1 synthetic CasePackage.

    ``output_dir`` must not exist. It may be outside Git repositories, or a
    child of this checkout's ignored ``demo_output/`` folder for local Unity
    import. The completed package is atomically renamed into place.
    """
    output = _check_output_location(Path(output_dir))
    output.parent.mkdir(parents=True, exist_ok=True)
    stage = Path(tempfile.mkdtemp(prefix=f".{output.name}.tmp-", dir=output.parent))
    try:
        arrays, affine, entry_voxel = _synthetic_arrays()
        volumes: dict[str, dict[str, Any]] = {}
        volume_units = {
            "baseline_hu": "HU",
            "modified_hu": "HU",
            "permitted_space": "binary mask",
            "baseline_tissue": "binary mask",
            "modified_tissue": "binary mask",
            "known_difference": "binary mask",
        }
        for name, array in arrays.items():
            dtype_name = "<i2" if name.endswith("_hu") else "|u1"
            volumes[name] = _volume_spec(
                stage,
                name,
                array,
                dtype_name=dtype_name,
                units=volume_units[name],
            )

        frame_id = "synthetic-model-mm"
        meshes = {
            "baseline_anatomy": _mesh_spec(
                stage,
                "baseline_anatomy",
                arrays["baseline_tissue"].astype(bool),
                source_mask_volume="baseline_tissue",
                source_mask_sha256=volumes["baseline_tissue"]["sha256"],
                affine=affine,
                frame_id=frame_id,
            ),
            "modified_anatomy": _mesh_spec(
                stage,
                "modified_anatomy",
                arrays["modified_tissue"].astype(bool),
                source_mask_volume="modified_tissue",
                source_mask_sha256=volumes["modified_tissue"]["sha256"],
                affine=affine,
                frame_id=frame_id,
            ),
        }
        entry_model = affine @ np.asarray((*entry_voxel, 1.0), dtype=np.float64)
        entry_pose = np.eye(4, dtype=np.float64)
        entry_pose[:3, 3] = entry_model[:3]
        config = VirtualScopeConfig(
            max_insertion_depth_mm=24.0,
            shaft_radius_mm=0.75,
            sample_spacing_mm=0.5,
            camera_width=64,
            camera_height=48,
            camera_fov_y_deg=65.0,
            camera_near_mm=0.5,
            camera_far_mm=24.0,
            camera_offset_mm=0.0,
            display_hu_range=(-1000.0, 400.0),
        )
        manifest = {
            "schema_id": CASE_PACKAGE_SCHEMA_ID,
            "schema_version": CASE_PACKAGE_SCHEMA_VERSION,
            "case_id": "synthetic-nasal-corridor-v1",
            "provenance": {
                "source_type": "synthetic",
                "source_description": "Procedurally generated ellipsoid anatomy, nasal corridor, and voxel removal patch.",
                "source_reference": None,
                "demo_only": True,
                "real_patient_data": False,
            },
            "validation": {
                "status": "package_geometry_checks_only",
                "clinical_validation": "not_assessed",
                "scope": "file integrity, grid/mask consistency, coordinate transforms, sampled entry safety, and closed OBJ topology",
            },
            "grid": {
                "shape_zyx": list(arrays["baseline_hu"].shape),
                "voxel_axis_order": ["z", "y", "x"],
                "linearization": _LINEARIZATION,
            },
            "coordinate_system": {
                "model_frame_id": frame_id,
                "model_frame_description": "Synthetic right-handed model frame; +X/+Y follow array X/Y and +Z follows array Z.",
                "units": "mm",
                "voxel_axis_order": ["z", "y", "x"],
                "transform_convention": "Column vectors; maps voxel [z,y,x,1] to model [x,y,z,1].",
                "voxel_to_model_mm": affine.tolist(),
            },
            "volumes": volumes,
            "meshes": meshes,
            "scope": {
                "entry_voxel_zyx": entry_voxel,
                "T_model_from_scope_at_entry": entry_pose.tolist(),
                "scope_diameter_mm": 2.0 * config.shaft_radius_mm,
                "tip_camera": {
                    "T_scope_from_camera": np.eye(4, dtype=np.float64).tolist(),
                    "forward_axis_in_scope": "+Z",
                    "orientation_description": "Camera +Z is aligned with scope +Z; camera origin is at the scope tip.",
                },
                "simulator_config": {
                    "max_insertion_depth_mm": config.max_insertion_depth_mm,
                    "shaft_radius_mm": config.shaft_radius_mm,
                    "sample_spacing_mm": config.sample_spacing_mm,
                    "camera_width": config.camera_width,
                    "camera_height": config.camera_height,
                    "camera_fov_y_deg": config.camera_fov_y_deg,
                    "camera_near_mm": config.camera_near_mm,
                    "camera_far_mm": config.camera_far_mm,
                    "camera_offset_mm": config.camera_offset_mm,
                    "display_hu_range": list(config.display_hu_range),
                },
                "validation_insertion_mm": 20.0,
            },
        }
        (stage / CASE_PACKAGE_FILENAME).write_bytes(_json_bytes(manifest))
        validate_case_package(stage)
        os.rename(stage, output)
        return output
    except Exception:
        if stage.exists():
            shutil.rmtree(stage)
        raise
