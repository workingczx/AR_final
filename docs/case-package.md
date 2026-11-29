# Reused offline case-package tools

The original Quest prototype supplied a general case-package v1 generator, validator, and voxel-motion reference. They are consolidated under [tools/case_support](../tools/case_support/) with their regression tests. There is one current Unity application under `unity/`; the old URP project and its Android staging code are not duplicated here.

From the repository root:
```text
python -m tools.case_package_cli generate --output demo_output/synthetic-review
python -m tools.case_package_cli validate demo_output/synthetic-review
```

The generator creates a documented, artificial cavity and controlled change. No patient input is used. Outputs are generated locally into a new directory under ignored `demo_output/`, or outside a Git checkout.

## Contract

The manifest records schema `org.ar-sinus-surgery.case-package`, version `1.0.0`, explicit provenance and validation limits. Required artifacts are a permitted-space binary volume, a known-change binary volume, and baseline/modified OBJ surfaces. Optional HU and tissue volumes must be supplied in matching pairs.

Volumes use ZYX array order, C-order raw bytes with X fastest, and an explicit voxel-to-model affine. Model coordinates are right-handed millimeters. Artifact paths are relative, bounded to the case directory and hash-checked. The validator checks shape/dtype, binary values, transforms, entry geometry and mesh structure. It cannot establish anatomical or clinical validity.

## Boundary with the current Unity app

The current app loads `Resources/P002.bytes`, created by [export_patient.py](../unity/Tools/export_patient.py). That format contains meshes and collision trees in the exported patient-local, left-handed metre frame.

The case package is **not** a drop-in replacement. No case-package-to-current-runtime adapter is claimed in this integration. Keep the current geometry loader until the team chooses whether to:
1. Add a validated converter into the existing binary format; or
2. Replace the runtime importer with a general package loader, with explicit scope settings, transform and collision equivalence checks.

The reused Python motion implementation supports offline package checks and regression examples. It is not a second controller/runtime for the Unity scene. The old left-controller scheme and URP scenes were deliberately not copied.

Source: original AR-Sinus-Surgery feature/quest3-virtual-endoscope-demo, including preserved uncommitted case-package work. See [provenance](integration-provenance.json).

## Mesh validation boundary

Mesh checks reject nonfinite vertices, degenerate/duplicate triangles, unpaired edges and inconsistent edge orientation, and verify declared bounds and hashes. They do not certify vertex manifoldness, self-intersections, enclosed volume or equivalence between the mesh and voxel masks. Navigation acceptance here uses the permitted-space grid, not these OBJ surfaces. Validate a physical print separately with the print-preparation tools and inspection.
