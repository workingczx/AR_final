# Local integration review

Status: reviewed and approved on 2026-11-29 for the four commits below, a feature-branch push, and a PR targeting demo. Merge is not authorized. No shared branch or original checkout is to be overwritten.

## Base and branch inspection

Destination branch: **feature/consolidate-quest3-demo**. Approved PR target: **workingczx/AR_final:demo**.

At inspection, AR_final/main was 8a2beeb and demo was 2b84bbe. demo is one commit ahead and contains the Unity application; main has no later independent work. No open destination PRs were returned. The integration starts at 2b84bbe and preserves that base's scene, project settings, assets and metadata.

The original remote has main, Demo, feature/quest3-virtual-endoscope-demo and module3. main and Demo match at 509c860. The original Quest branch is 736c389; module3 is 70e7f2c. See [background-work.md](background-work.md).

Existing local checkouts remain on their previous branches. Pending work was copied and SHA-256 checked in a separate local backup: 30 AR_final files, 2 original-main files and 147 original-Quest files. The D: Unity prototype has matching runtime source; its differences are generated XR settings, a synthetic archive and editor state.

## What was integrated

| Source | Destination | Decision |
| --- | --- | --- |
| AR_final/demo | Existing unity and python-demo | Keep teammate's geometry, scene, right-controller mapping and current project setup |
| Local physical-demo work | unity/Assets/Scripts, Resources, Editor | Independent view controls, physical pose/calibration loading, tracking loss/recenter handling, topology checks and advisory haptics |
| Local offline tools | tools/calibrate.py, tools/prepare_print.py, examples, tools/tests | Registration/pivot fitting, print generation, synthetic examples and 34 carried-over tests plus two new print-clearance tests |
| Original Quest local work | tools/case_support, tools/case_package_cli.py, tools/tests | Case integrity checks, generated fixtures and 30 reference/package tests, including three new malformed-mesh regressions |
| Original input-validation approach | ScopeMotion and its Unity regression check | Reject invalid device/pose values while preserving current controls and accepted pose |
| New teammate workflow | EndoscopeDesktopReview.cs and unity-teammate-guide.md | Explicit correct-scene entry point and real Play-mode input checks |
| Documentation | README and focused docs | Current goal, provenance, status boundaries, setup and physical acceptance |

No second Unity project, old URP configuration, left-controller mapping, private navigation source or P04 dataset is copied. The case-package format is retained as offline support; it does not silently replace P002.bytes.

## Verification

- Python 3.12 isolated environment: **66 tests passed** (25 calibration, 11 print geometry, 18 case-package, 12 voxel-motion reference), 20.576 seconds.
- Invalid Unity controller input: reproduced a failing regression before adding validation; motion/physical-workflow checks then passed in 6000.3.28f1 compatibility testing.
- Compatibility Editor motion regression: 28 insertion steps/16.8 mm, next-step rejection, withdrawal and yaw rejection.
- Actual compatibility Play mode: **30 behavior assertions passed**, driving the running scene with Input System keyboard events. A Unity Editor SearchDatabase startup exception was also logged; this is not a clean canonical-editor acceptance result.
- The running compatibility Editor Game view was visually inspected: both views render and heading, status and control rows fit. OS-injected keyboard attempts did not establish a response, but the user subsequently tested the running compatibility demo and confirmed on 2026-11-29 that all controls worked, including movement and independent see-through toggles. This confirms the manual compatibility interaction check, not canonical-editor or hardware acceptance; startup warnings remain unresolved.
- Canonical **6000.6.10f1 remains the required configuration**, but its 3.8 GB official installer repeatedly timed out. The partial download was stopped; no downgrade was made. Exact-version import/Play/build acceptance is pending.
- The final scene-dialog cancellation fix compiled successfully against the compatibility Editor's existing references without restarting the user's open demo. The preceding 30 Play-mode assertions exercised the same runtime source; this compile is not a second Play-mode run.
- Compatibility Editor startup also logs missing-script warnings and a SearchDatabase exception. Do not promote this copy as a clean portable teammate project.
- Historical Windows compatibility build compiled, but standalone startup reported XR serialization/missing-script errors. Existing binaries are not promoted as a new runnable release.
- Quest, physical tracking/calibration, printing and real endoscope fit remain pending.

Additional checks:
- The documented synthetic case generation/validation commands completed, including the 20 mm test insertion; synthetic calibration generated successfully with held-out RMS 0.00127475 m. These are software fixtures, not measured registration.
- Original source preservation: 111 AR_final files, 69 original-main files, 151 original-Quest files and 157 local Unity prototype files match the initial hashes. Their original branches, heads and dirty status remain unchanged.
- New Unity asset metadata are present, with no duplicate GUIDs; Endoscope scene and build-settings GUIDs agree. The only package addition is Unity's image-conversion module for render verification.
- Shared remote tips were rechecked and still match demo 2b84bbe / main 8a2beeb.
- Independent source review identified unsafe fixed-path test cleanup, malformed mesh acceptance, invalid print-radius acceptance and scene-dialog cancellation. These are corrected with regressions where applicable; the final review found no remaining important issue in the targeted changes.

Review files are listed in [changed-files.txt](changed-files.txt). Logs, the automated Play-mode report and the initial actual Editor screenshot are saved locally under ignored local-output/integration-review/. No screenshot or generated model is proposed for publication.

## Design decisions for review

1. **Unity version:** retain 6000.6.10f1 and its locked packages. The 6.3 compatibility project is isolated. A project-wide downgrade is not proposed.
2. **Case format:** keep the current Unity binary loader. An adapter from case-package v1, or a replacement importer, requires explicit coordinate/scope/collision equivalence work.
3. **Input mapping:** retain the destination's right-controller mapping. Do not combine conflicting left-controller UI from the older prototype.
4. **Physical scope coverage:** current feedback requires modeled coverage of the shaft; the external length of a real scope needs review with measured dimensions.
5. **Public publication:** selected original source is private-origin with no explicit code license. Confirm it in this review; no new patient assets are proposed.
6. **Old builds:** inherited APK/ZIP files remain unchanged. Moving them to releases can be a separate approved cleanup.

## Hardware and next work

- Complete printer access/training; review and resolve passage clearance and wall/support/assembly issues.
- Choose and measure the real endoscope and rigid controller attachment.
- Collect pivot/orientation and model/physical landmark measurements, including independent check points.
- Build a fresh Quest APK; test stereo, passthrough, controls, tracking loss, recenter/resume, haptics and performance.
- If live video is required, specify the physical camera/capture path first. The present scope feed is a rendered view.

## Approved commit structure

1. `feat: integrate physical scope tracking and independent anatomy views`
2. `feat: consolidate calibration, printing and case validation tools`
3. `test: add desktop Play-mode and input validation checks`
4. `docs: consolidate setup, provenance and hardware validation status`

Open the approved PR from feature/consolidate-quest3-demo to demo. Do not directly push to a shared branch or merge without approval. Recheck remote branch tips before publishing.
