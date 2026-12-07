"""Convert the reviewed print STL parts from Assembly_LPS_RH_mm to P002 Unity metres.

Usage: python export_printed_assembly.py PRINT_ROOT COMBINED_HANDOFF_JSON
"""
import hashlib
import json
from pathlib import Path
import struct
import sys

PARTS = {
    "base-tool/base.stl": "PrintedBaseP002",
    "candidate/head-shell-left.stl": "PrintedHeadLeftP002",
    "candidate/head-shell-right.stl": "PrintedHeadRightP002",
    "candidate/insert-left.stl": "PrintedInsertLeftP002",
    "candidate/insert-right.stl": "PrintedInsertRightP002",
}
TRIANGLE = struct.Struct("<12fH")
OUTPUT = Path(__file__).resolve().parents[1] / "Assets" / "Resources"


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def determinant(m):
    a, b, c = m[0][:3]
    d, e, f = m[1][:3]
    g, h, i = m[2][:3]
    return a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g)


def export_mesh(stl, matrix):
    if len(stl) < 84:
        raise ValueError("Truncated binary STL")
    faces = struct.unpack_from("<I", stl, 80)[0]
    if faces == 0 or len(stl) != 84 + faces * TRIANGLE.size:
        raise ValueError("Binary STL face count mismatch")
    flip = determinant(matrix) < 0
    unique, vertices, indices = {}, [], []
    bounds_min, bounds_max = [float("inf")] * 3, [float("-inf")] * 3
    for triangle in TRIANGLE.iter_unpack(memoryview(stl)[84:]):
        corners = (triangle[3:6], triangle[6:9], triangle[9:12])
        for corner in ((0, 2, 1) if flip else (0, 1, 2)):
            xyz = corners[corner]
            index = unique.get(xyz)
            if index is None:
                point = tuple(sum(matrix[r][c] * xyz[c] for c in range(3)) + matrix[r][3] for r in range(3))
                packed = struct.pack("<3f", *point)
                rounded = struct.unpack("<3f", packed)
                index = len(vertices)
                unique[xyz] = index
                vertices.append(packed)
                for axis in range(3):
                    bounds_min[axis] = min(bounds_min[axis], rounded[axis])
                    bounds_max[axis] = max(bounds_max[axis], rounded[axis])
            indices.append(index)
    payload = struct.pack("<ii", len(vertices), len(indices)) + b"".join(vertices)
    payload += struct.pack(f"<{len(indices)}i", *indices)
    return payload, {"vertices": len(vertices), "triangles": faces, "bounds_model_m": [bounds_min, bounds_max]}


def main():
    if len(sys.argv) != 3:
        raise SystemExit("Usage: python export_printed_assembly.py PRINT_ROOT COMBINED_HANDOFF_JSON")
    print_root = Path(sys.argv[1])
    handoff_data = Path(sys.argv[2]).read_bytes()
    handoff = json.loads(handoff_data.decode("utf-8-sig"))
    if handoff["assembly_frame"]["name"] != "Assembly_LPS_RH_mm":
        raise ValueError("Wrong print coordinate frame")
    matrix = handoff["transforms_column_vectors"]["assembly_mm_to_p002_model_m"]
    if abs(abs(determinant(matrix)) - 1e-9) > 1e-12:
        raise ValueError("Assembly-to-model transform must retain metric scale")
    listed = {part["path"]: part for part in handoff["parts"]}
    OUTPUT.mkdir(parents=True, exist_ok=True)
    report = {
        "source_handoff_sha256": sha256(handoff_data),
        "source_frame": "Assembly_LPS_RH_mm",
        "output_frame": "P002 model-local Unity metres",
        "assembly_mm_to_p002_model_m": matrix,
        "parts": {},
    }
    for source, resource in PARTS.items():
        stl = (print_root / source).read_bytes()
        expected = listed[source]["sha256"]
        if sha256(stl) != expected:
            raise ValueError(f"Print differs from reviewed handoff: {source}")
        payload, facts = export_mesh(stl, matrix)
        (OUTPUT / f"{resource}.bytes").write_bytes(payload)
        report["parts"][source] = {
            "resource": resource, "source_sha256": expected,
            "resource_sha256": sha256(payload), **facts,
        }
    (Path(__file__).parent / "printed-assembly-export.json").write_text(
        json.dumps(report, indent=2) + "\n", encoding="utf-8"
    )
    print(json.dumps({name: part["triangles"] for name, part in report["parts"].items()}, indent=2))


if __name__ == "__main__":
    main()
