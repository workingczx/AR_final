> Historical 2026-11-27 record. For the current integration use [integration-review.md](integration-review.md).

# Local review record

Prepared 2026-11-27 for local branch `feature/physical-demo-preparation`, based on `2b84bbe7306cf66277519ea45aba581bbd21d9eb`. All changes remain local for review, without a commit or push. Existing patient assets are retained; new builds, generated print files, raw datasets and measurements remain ignored local artifacts.

## Verified software and remaining checks

| Check | Evidence / status |
| --- | --- |
| Calibration | **25 NumPy tests passed**; synthetic command produced 1.274755 mm held-out RMS and retained `synthetic: true` |
| Combined offline suite | **34 tests passed: 25 calibration + 9 print tests**, independently rerun after the final handedness corrections |
| Unity runtime checks | Passed in the compatibility project: motion regression, physical calibration/tracking logic, P002 topology and rendered camera-toggle independence |
| Windows build | `EndoscopeBuild.BuildWindows` compiled successfully with exit 0 in the compatibility project; this is not a verified runnable app |
| Windows startup | **Blocked:** repeated smoke checks report XR feature serialization and missing-script warnings in the compatibility environment, including after scratch-only XR settings regeneration. No clean startup is established. |
| Canonical editor / Quest APK | Exact Unity 6000.6.10f1 is unavailable locally; canonical build/startup verification and a fresh Quest APK remain pending |
| Printed hardware / real calibration / Quest | Pending actual equipment and measurements |

The successful Unity checks are recorded in `unity-review-final.log`; build compilation is recorded in `unity-windows-build.log`. Verification and smoke logs are retained under the ignored local-output/verification/ (`../local-output/verification/`, generated locally in the original preparation checkout) folder. Motion regression retained 28 insertion steps over 16.8 mm, rejection of the next step, withdrawal and yaw rejection. Render checks confirmed each see-through toggle changes only its intended camera image. These checks establish software behaviour, not physical alignment or headset rendering.

The initial base-Anaconda all-tools run failed because old SciPy extensions were incompatible with NumPy 2.0.2 (`_ARRAY_API not found` / `numpy.core.multiarray failed to import`). Verification therefore used a compatible isolated dependency path without changing the base installation. For reproducible new setup, use Python 3.10–3.12 with `tools/requirements.txt`; run `python -B -m unittest discover -s tools/tests -v`.

## Actual print candidate and failed clearance check

The generated regional candidate is **48 × 40 × 48 mm in right-handed printer XYZ**. Both exported STL halves were reloaded and passed watertightness, vertex-manifold, consistent-winding and positive-volume checks. Each half has one connected material component. The report records removal of a 0.128 mm³ detached left fragment. Four realized digital dimple coordinates are supplied: P1–P3 for fitting and P4 for independent checking. Independent artifact review confirmed all four targets lie on the exported STL surfaces and a proper-rotation print-to-world reconstruction recovered held-out P4 within 5.55e-14 mm (digital arithmetic check only, not physical accuracy).

The model-to-print transform swaps Y/Z to convert Unity's left-handed frame to a right-handed printer frame; source-LPS-to-print orientation is preserved. Use the current landmark schema and regenerate older print files made before this correction.

**The conservative 0.8 mm radius route check fails.** The first failing sample is model Z = 16.4 mm and the minimum clearance lower estimate is 0.50718 mm over the 16.8 mm straight route. This is a sampling/discretization check, not a physical fit measurement. The candidate is not print-ready or approved for scope insertion; inspect the geometry, thin walls, entry and real instrument before printing or use.

Local-only artifacts: print preview (`../generated/print-p002/print-preview.png`, generated locally in the original preparation checkout), left STL (`../generated/print-p002/p002-regional-left.stl`, generated locally in the original preparation checkout), right STL (`../generated/print-p002/p002-regional-right.stl`, generated locally in the original preparation checkout), landmarks (`../generated/print-p002/landmarks.json`, generated locally in the original preparation checkout), and geometry report (`../generated/print-p002/print-report.json`, generated locally in the original preparation checkout). These files are ignored and are absent from a fresh checkout.

## Canonical source versus compatibility verification

The repository remains configured for **Unity 6000.6.10f1** and **Unity OpenXR Meta 2.6.1**. Its canonical XR serialized assets were not replaced with older compatibility versions. The source package manifest adds Unity's image-conversion module for PNG preview capture; it does not downgrade the canonical editor/XR packages.

The isolated verification project used **Unity 6000.3.28f1**, cached **Meta 2.4** and **AR Foundation 6.4**. Runtime source checksums matched the source branch; editor, package and settings state differed. Passing its software checks is not an exact canonical-toolchain test, a verified standalone startup or a Quest hardware result. The XR warnings remain unresolved; these observations do not establish a definitive root cause or guarantee that a different editor fixes startup. Repeat **Endoscope > Validate P002 motion** and **Endoscope > Validate physical workflow** with the canonical setup, then build a fresh Quest APK.

Windows binaries remain only in the scratch verification workspace and were not copied into this project as a deliverable. No app launch link is provided. Verified preview PNGs (`../unity/Builds/Preview/`, generated locally in the original preparation checkout) have been copied locally: external-window on/off, internal opaque/see-through and a synthetic portal view. They are actual software camera renders, not headset captures, and remain ignored. The older baseline archives/APK under `builds/` do not include the new source changes.

## Physical acceptance still pending

Follow the [physical checklist](physical-demo-checklist.md): printer training/access; material, slicing and surface inspection; real scope dimensions and insertion fit; rigid attachment and camera orientation; measured landmark registration and held-out errors; Quest stereo/passthrough/portal rendering; controller actions, tracking loss/recovery and haptics; recenter/origin changes and suspend/resume.

The tip feed currently renders the model. Live video requires the actual camera and capture interface. No new clinical or physical-performance claim is established by this branch.
