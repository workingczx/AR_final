"""Small validators for the virtual endoscope's 3D CT-grid inputs."""

from __future__ import annotations

from typing import Any

import numpy as np
from numpy.typing import NDArray


def binary_mask(value: Any, *, ndim: int, name: str) -> NDArray[np.bool_]:
    """Copy and freeze a boolean or numeric 0/1 mask."""
    array = np.asarray(value)
    if array.ndim != ndim:
        raise ValueError(f"{name} must be {ndim}D; received shape {array.shape}.")
    if array.dtype.kind == "b":
        pass
    elif array.dtype.kind in "iuf":
        if not np.isfinite(array).all() or np.any((array != 0) & (array != 1)):
            raise ValueError(f"{name} must contain only boolean or 0/1 values.")
    else:
        raise ValueError(f"{name} must contain boolean or numeric 0/1 values.")
    frozen = np.array(array, dtype=np.bool_, copy=True)
    frozen.setflags(write=False)
    return frozen


def ct_affine_mm(value: Any, *, name: str = "voxel_to_ct_mm") -> NDArray[np.float64]:
    """Validate a voxel-index to CT-millimeter homogeneous affine.

    The 3x3 block may include anisotropic spacing, rotation, reflection, or
    shear; it only needs to be finite and invertible. Vectors are columns.
    """
    matrix = np.asarray(value, dtype=np.float64)
    if matrix.shape != (4, 4):
        raise ValueError(f"{name} must have shape (4, 4); received {matrix.shape}.")
    if not np.isfinite(matrix).all():
        raise ValueError(f"{name} must contain only finite values.")
    if not np.allclose(matrix[3], (0.0, 0.0, 0.0, 1.0), atol=1e-8):
        raise ValueError(f"{name} must have homogeneous last row [0, 0, 0, 1].")
    if abs(float(np.linalg.det(matrix[:3, :3]))) < 1e-12:
        raise ValueError(f"{name} must have an invertible 3x3 spatial block.")
    frozen = np.array(matrix, dtype=np.float64, copy=True)
    frozen.setflags(write=False)
    return frozen
