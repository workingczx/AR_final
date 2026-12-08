# Local P002 regional phantom preparation

This produces a **geometry-checked candidate for a regional training insert**, not a physically validated print or a full head/manikin. Printer selection, material, supports, scope fit, landmark measurement, and headset alignment remain pending. It uses the baseline P002 anatomy; the demo's synthetic modified wall is not incorporated.

## Quest 3 right-controller mount

For the 9 mm dummy endoscope, download the [mount print kit](../hardware/quest3-right-controller-mount/quest3-right-controller-mount.zip) or open the [STL and assembly guide](../hardware/quest3-right-controller-mount/README.md). The kit contains one bracket, two assembly diagrams and the controller reference notice. Physical fit and tracking require a bench test.

## What is being printed

Do not print `collision-baseline.ply` directly. It is a closed boundary around permitted **air**, including artificial label, region-of-interest and scan-crop caps. A solid print of that mesh would fill the passage with plastic.

`tools/prepare_print.py` instead reads the original CT and segmentation, reconstructs the same connected permitted-air region and subtracts it from a solid regional block. The default assembled dimensions are 48 × 40 × 48 mm in right-handed printer XYZ (48 × 48 × 40 mm in the Unity model frame). The block has a flat base and two halves split at model X = 0, so the cavity can be inspected and cleaned before assembly. The exterior is engineered and does not reproduce the facial surface.

A 6 mm diameter access bore runs from the front face (model Z = −4 mm) to Z = +2 mm and intersects the CT airway. This deliberately removes the closed entry cap and slightly enlarges the initial route. The resulting inlet can be wider or irregular where the CT-derived exterior air reaches the front face. It is an **engineered entry**, not a verified natural nostril opening. Side and rear trimming preserve a nominal 3 mm block margin. This is not a certified minimum wall thickness throughout the anatomy: internal septa and fine details can be much thinner and need slicer review.

Three asymmetric, 3.4 mm diameter sockets, each 5 mm deep per half, provide positions for separately supplied alignment dowels. Trial-fit 3 mm dowels shorter than the combined socket depth; actual fit depends on the printer. Use an external clamp or removable fixture to retain the halves. Socket placement is checked against the airway. Four hemispherical dimples provide probe targets; P1–P3 are fitting points and P4 is reserved for an independent check.

## Reproduce the local candidate

Use a fresh Python 3.10 or later environment. Do not modify an existing scientific Python environment just to run this tool.

```powershell
python -m venv .venv-print
.\.venv-print\Scripts\python.exe -m pip install -r tools/requirements.txt
.\.venv-print\Scripts\python.exe tools/prepare_print.py "../../datasets/NasalSeg/NasalSeg" --output generated/print-p002
.\.venv-print\Scripts\python.exe -m unittest discover -s tools/tests -p "test_*.py" -v
```

The dataset directory must contain `images/P002_img.nrrd` and `labels/P002_seg.nrrd`. Both NRRD headers, the physical grid and the demo manifest are checked. The public source and attribution are recorded in the repository README. A 0.4 mm output voxel pitch is a sampling choice; it does not improve the source CT's approximately 0.586 × 0.586 × 1.5 mm resolution.

| Local output | Purpose |
| --- | --- |
| `p002-regional-left.stl`, `p002-regional-right.stl` | Material shells in one shared right-handed printer frame, in millimetres |
| `print-preview.png` | Actual mesh overview and mating-plane cavity cut; displayed halves are separated only for illustration |
| `landmarks.json` | Probe target IDs, fit/check roles, realized mesh coordinates, nominal coordinates and transforms |
| `print-report.json` | Source hashes, construction settings, mesh checks, clearance samples and pending physical work |

The `generated/` directory is ignored. Keep source scans, derived meshes, previews, physical measurements and reports local; do not stage them in Git. STL has no embedded unit field: select **millimetres** and **100% scale** in the slicer. Reorient each half for printing as needed, then return it to its original assembly relation. Do not scale each half independently or derive calibration coordinates from a slicer's independently recentered files.

Options include `--pitch`, `--lower`, `--upper`, `--wall`, `--entry-radius`, `--entry-end`, `--socket-diameter`, `--socket-depth`, `--landmark-radius` and `--scope-radius`. Dimensions must match the voxel grid and the split must remain at X = 0. Any socket or dimple intersecting the airway is rejected. `--max-floating-mm3` bounds removal of detached material per half (default 0.25 mm³); removal counts/volumes are explicit in the report and larger detached anatomy is rejected. These small removals locally enlarge the printed air region.

## Alignment and landmark meaning

The model frame exactly follows `unity/Tools/export_patient.py`:

```text
basis = camera_to_world_rotation × diag(1, −1, 1)
model_metres = (source_LPS_mm − entry_tip_mm) × basis × 0.001
print_mm = (model_metres × 1000 − block_lower_model_mm)[X, Z, Y]
```

These formulas use row vectors; the JSON also contains equivalent 4 × 4 column-vector transforms, their inverse, and the composed source-LPS-to-print transform. Unity model coordinates are left-handed; physical printer coordinates are right-handed. Swapping model Y/Z supplies the required handedness conversion: print X is model X, print Y is the insertion direction (model Z), and print Z is model up (model Y). The resulting source-LPS-to-printer transformation has positive determinant and preserves physical anatomy orientation. Exported STL winding is repaired and checked after this conversion. Both halves use the same transform; no patient alignment is reset during export. Landmark schema v2 records this printer convention; regenerate any earlier v1 print assets before use.

`landmarks[].model_m` contains the actual generated mesh intersection along each dimple's designed probe axis, not the mathematical sphere's nominal bottom. `nominal_model_m` and `mesh_target_deviation_mm` expose the voxelization difference. These coordinates still describe the **digital design**. Manufacturing shrinkage, surface finish, stylus radius and the ability to locate the dimple centre cause additional physical errors that are not known until measured. Probe consistently and reserve P4 for a held-out registration check rather than fitting all four points. Copy P1–P3 `model_m` values into calibration input `landmarks.fit[].model` and P4 into `landmarks.check[].model`, preserving IDs; supply independently measured `world` coordinates in metres. Use the registration workflow described in `docs/calibration.md`.

## What the checks establish

Tests also map noncoplanar print targets through a physical right-handed printer placement into left-handed Unity world, fit P1–P3 with a proper rigid rotation, and verify held-out P4. This detects a mirrored print that three planar fitting points alone can conceal. The tool checks connected material in each half; closed edges; one circular triangle link at every vertex; consistent winding; positive volume; and a fresh reload of each exported STL. The engineered entry must overlap the selected CT air and reach the exterior. The retained airway is one connected void. Tiny disconnected air islands outside that entry component are filled and reported; tiny unprintable material fragments are removed only within the explicit volume bound.

The clearance report samples the straight model +Z entry route with a voxel distance transform and subtracts one output voxel diagonal as a conservative discretization allowance. The default 0.8 mm probe radius corresponds to the virtual demo, **not an assumed real endoscope diameter**. A failed result is recorded rather than hidden. This check does not certify a curved route, rigid swept shaft, actual surface distance, printer tolerance or physical insertion.

Before a physical demonstration, inspect the entry and trim against the CT; inspect the slicer's thin-wall/support result; print a tolerance coupon or test piece; clean and assemble the halves; measure the actual instrument and insertion clearance; probe the landmarks; and verify the held-out residual and headset overlay. The region is an educational demonstration concept, with no clinical or surgical-use validation.
