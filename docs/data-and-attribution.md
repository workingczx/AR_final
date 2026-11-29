# Data, model and license review

The original repository is private; AR_final is public. This integration proposes source, tests and documentation only. It adds no new patient-derived model, CT/segmentation volume, real video/depth data, local measurement or device credential.

## Existing destination assets

These assets already exist in AR_final/demo at 2b84bbe and are retained unchanged. This is an inventory, not a new asset upload. Sizes and object IDs are recorded in [asset-inventory.json](asset-inventory.json).

| Asset | Size | Provenance/status |
| --- | --- | --- |
| unity/Assets/Resources/P002.bytes | 5,479,784 bytes | Existing P002 anatomy and collision data used by Unity |
| python-demo/assets-p002/*.ply | 5,703,002 bytes total | Existing baseline, controlled modification and two collision meshes |
| python-demo/assets-p002/geometry.npz | 432 bytes | Existing boolean changed-face selection, not a CT intensity volume |
| builds/VirtualEndoscope-Quest.apk | 33,904,118 bytes | Older teammate build; does not include this integration |
| builds/VirtualEndoscope-macOS.zip | 29,249,288 bytes | Older teammate build; does not include this integration |

NasalSeg v2 by Yichi Zhang and colleagues is published in [Zenodo record 13893419](https://zenodo.org/records/13893419) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Preserve attribution and describe modifications: selected air/segmentation region, geometry reconstruction, coordinate conversion and a controlled example wall change. The official record and existing source manifests were checked; this is not a clinical suitability or independent anonymization assessment.

The local repository uses sparse checkout and omits some historical model/image/build files. Their remote tree metadata was inspected without treating absence on disk as deletion. No existing remote asset is removed by this proposal.

## Local-only resources

The generated two-half P002 print candidate, its landmark/report files and training-folder preview remain outside Git. Its engineered entry/crop/assembly features modify the anatomy. It is not a full-head manikin and its conservative route clearance currently fails. The lab printing guide and account details stay local.

New render/Play-mode reports, screenshots, calibration measurements and synthetic package outputs belong in ignored local-output, unity/Builds, calibration-local or demo_output directories. Do not add raw datasets or inferred clinical status labels.

## Source code and dependencies

Neither repository contains a top-level code license in the inspected branches. We preserve existing notices and source attribution and do not apply a new blanket license. The review must confirm publication of the selected private-origin project code; third-party code must retain its own terms. The current proposal does not vendor the private navigation implementation, Chisel, Unity packages, Open3D, NumPy or other dependencies.

Unity and its packages are installed through their normal distribution. Python dependencies are declared in requirements files. Their licenses are not replaced by the project's documentation.

## Publication review

- New imported code and its source hashes: [integration-provenance.json](integration-provenance.json).
- Existing anatomy/build asset inventory: [asset-inventory.json](asset-inventory.json).
- Decide separately whether older base APK/ZIP outputs should move to releases; no teammate artifact is deleted here.
- Review inherited public P002-derived assets under the project's no-patient-data policy. This integration adds no new such assets and makes no history rewrite.
