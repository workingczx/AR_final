# Physical demonstration checklist

Use this with the current source branch `feature/consolidate-quest3-demo`. Older files in `builds/` do not contain the new workflow. Record measurements and results in an ignored local folder such as `calibration-local/` or `local-output/`.

## Software preparation

- [ ] Install the canonical Unity 6000.6.10f1 editor and Android build support; resolve the checked-in package versions.
- [x] Run motion, physical-workflow and P002 topology checks in the isolated Unity 6000.3.28f1 / Meta 2.4 / AR Foundation 6.4 compatibility project; checks passed.
- [ ] Repeat both Unity validation commands with the canonical 6000.6.10f1 toolchain.
- [x] Rerun the final consolidated offline suite: **66 tests passed (25 calibration + 11 print + 18 case-package + 12 voxel-motion)** in the isolated Python environment. For reproduction, use an isolated Python 3.10–3.12 environment with `tools/requirements.txt` and `python -B -m unittest discover -s tools/tests -v`.
- [x] Run the synthetic calibration example; software checks confirm synthetic data cannot activate physical mode.
- [x] Verify independent external/internal camera changes with rendered-image checks and retain simulation collision-rejection regression.
- [x] Compile a Windows build in the compatibility project; this does not establish runnable-app readiness.
- [ ] Resolve XR feature serialization/missing-script warnings and establish a clean Windows startup. Compatibility smoke checks remain blocked even after scratch-only settings regeneration; binaries are not a delivered runnable app.
- [x] Test interaction in the isolated Unity 6000.3.28f1 Editor: the user confirmed all controls worked on 2026-11-29; automated Play-mode checks also passed.
- [ ] Verify model switching and interaction in a clean standalone build and the canonical Editor; compatibility startup warnings remain unresolved.
- [ ] Build a fresh Quest APK from this source. Record the build date and source revision/local changes.

## Printing and rigid tool

- [ ] Complete LCSR printer training and arrange authorized printer access.
- [ ] Review the selected CT passage, engineered entry bore, crop, walls and assembly features. This is a regional insert, not a complete head.
- [x] Generate two closed, manifold STL halves and a preview/report; record realized digital landmarks P1–P3 for fit and P4 for independent checking.
- [ ] Review the geometry and resolve the failed conservative 0.8 mm radius check: failure starts at model Z = 16.4 mm; the minimum lower estimate is 0.507 mm over 16.8 mm. The 48 × 40 × 48 mm printer-frame candidate is not approved for printing or scope insertion.
- [ ] Choose printer/material/layer/nozzle/support settings; inspect thin regions, support removal, shrinkage and assembly tolerances in the slicer.
- [ ] Print a small clearance/assembly trial if needed, then inspect the actual surfaces, entry and mating halves.
- [ ] Choose the actual rigid scope and controller attachment; measure length, radius, camera reference offset and field of view.
- [ ] Verify attachment rigidity, shaft clearance, insertion range and surface finish with the real hardware. A mesh clearance report is not a physical fit test.

## Measurement and registration

- [ ] Keep one Unity world origin for the complete session. Identify the exact right-controller pose consumed by the app.
- [ ] Measure tip offset by a varied, multi-axis pivot or supply an independently measured tracker-relative tip pose.
- [ ] Calibrate shaft/camera direction and roll separately. Pivot fitting alone does not provide orientation.
- [ ] Acquire at least three non-collinear model/physical landmark pairs for fitting and different landmarks for independent checking.
- [ ] Use the supplied print/model transforms. Account for voxelized target geometry and the actual printed target surface.
- [ ] Enter all coordinates in metres, real scope dimensions and provenance; set `synthetic: false` only after replacing every demonstration value.
- [ ] Inspect registration fit and held-out errors and pivot residuals. Record the chosen acceptance criterion and actual results.
- [ ] Load the measured file, verify alignment on unused physical landmarks, then explicitly activate physical mode.
- [ ] Recheck after attachment movement, phantom movement, recenter/origin change or application resume. Reusing an old file does not establish a new world registration.

## Quest 3 verification

- [ ] Install the fresh APK and inspect head tracking, stereo depth and patient alignment in both eyes.
- [ ] Check passthrough and the external cutaway portal over the opaque printed object, including window edges and movement.
- [ ] Toggle external and internal see-through independently; inspect both rendered views and the camera field of view.
- [ ] Check all controller actions, mode changes, calibration reload and optional haptics.
- [ ] Move the physical tool through known poses. Verify direction, scale, tip/shaft position and camera offset without pose clamping outside the modeled corridor.
- [ ] Hide/disconnect the controller and verify tracking-loss feedback and hidden stale views; verify reacquisition.
- [ ] Recenter, change tracking origin, and suspend/resume. Confirm physical registration invalidates and requires explicit renewed registration.
- [ ] Record observed tracking latency, repeatability, drift and alignment during movement; repeat independent landmark checks.

## Camera and demonstration record

- [ ] Treat the current tip feed as a rendered model view. If live video is required, identify the actual camera, capture interface and synchronization/calibration requirements first.
- [ ] Save measurement inputs, error reports, software versions, photos/video and unresolved issues locally.
- [ ] Describe the demonstration as educational; neither software checks nor one successful print establish surgical or clinical validity.
