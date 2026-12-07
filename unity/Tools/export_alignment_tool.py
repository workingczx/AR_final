"""Export the two printed tool-alignment shapes from their common mount CAD frame.

Usage: python export_alignment_tool.py PATH_TO_CONTROLLER_MOUNT_CAD
Requires mount-manifest.json and its mount and tool-reference binary STL exports.
All CAD coordinates are millimetres. The tip-local Unity frame uses metres and
+Z points distally. +X remains outboard of the controller and +Y stays Mount +Y.
"""
import argparse
import hashlib
import json
from pathlib import Path
import struct

RESOURCES = Path(__file__).resolve().parents[1] / "Assets" / "Resources"
STL_FACE = struct.Struct("<12fH")


def encode_display_mesh(stl, tip):
    if len(stl) < 84:
        raise ValueError("Incomplete binary STL header")
    faces = struct.unpack_from("<I", stl, 80)[0]
    if not faces or len(stl) != 84 + faces * STL_FACE.size:
        raise ValueError("Binary STL triangle count does not match its length")
    # Keep independent triangle vertices so Unity reproduces the CAD facets.
    count = 3 * faces
    data = bytearray(struct.pack("<ii", count, count))
    for values in STL_FACE.iter_unpack(memoryview(stl)[84:]):
        # Mirroring Mount Z changes handedness. Reverse winding to keep normals outward.
        for offset in (3, 9, 6):
            x, y, z = values[offset:offset + 3]
            data.extend(struct.pack("<3f", (x - tip[0]) / 1000, (y - tip[1]) / 1000,
                                    (tip[2] - z) / 1000))
    data.extend(struct.pack(f"<{count}i", *range(count)))
    return data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cad_folder", type=Path)
    parser.add_argument("--output", type=Path, default=RESOURCES)
    args = parser.parse_args()
    manifest = json.loads((args.cad_folder / "mount-manifest.json").read_text(encoding="utf-8-sig"))
    if manifest["coordinate_frame"] != "TouchPlus_Right_Mount_mm":
        raise ValueError("Expected the shared right-controller mount CAD frame")
    tip = manifest["tool_pose"]["tip_center_mm"]
    exports = {}
    for key, name in (("mount", "AlignmentMount"), ("tool", "AlignmentDummy")):
        record = manifest["generated_files"][key]
        stl = (args.cad_folder / record["path"]).read_bytes()
        if hashlib.sha256(stl).hexdigest() != record["sha256"]:
            raise ValueError(f"CAD output changed after its manifest was created: {record['path']}")
        exports[name] = encode_display_mesh(stl, tip)
    args.output.mkdir(parents=True, exist_ok=True)
    for name, mesh in exports.items():
        (args.output / f"{name}.bytes").write_bytes(mesh)


if __name__ == "__main__":
    main()
