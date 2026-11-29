# Physical demo preparation

This work implements the remaining software for a CT-derived printed sinus manikin, a tracked rigid endoscope, and the Quest 3 two-view display. The user requested local review before any Git commit or push. Hardware-dependent acceptance remains pending.

The base is workingczx/AR_final demo at 2b84bbe7306cf66277519ea45aba581bbd21d9eb. The local review branch is feature/physical-demo-preparation.

## Implementation

- [x] Add independent controls for the external anatomy window and tip-camera see-through view, preserving the existing simulated route.
- [x] Prepare a physical overlay mode that draws the modeled interior over the registered manikin region.
- [x] Add explicit calibration loading, measured tracker-to-tip pose, tracking-loss feedback, and wall proximity feedback. In physical mode the display follows measured motion.
- [x] Implement offline rigid landmark and pivot calibration with residuals, held-out errors, coordinate validation, and synthetic regression tests.
- [x] Generate a hollow regional P002 print candidate with identifiable registration landmarks and a documented coordinate transform. Validate its mesh topology and entry opening computationally.
- [x] Update run instructions and record repeatable checks and pending physical acceptance.

## Verification and acceptance

The implementation items above are complete in source. Unity motion, physical-workflow/topology and rendered camera-toggle independence checks passed in the isolated Unity 6000.3.28f1 / Meta 2.4 / AR Foundation 6.4 compatibility project. A Windows compatibility build compiles, but startup verification is blocked by XR feature serialization/missing-script warnings; no runnable app is delivered. See [local-review.md](local-review.md). The exact canonical 6000.6.10f1 editor is unavailable locally, so canonical build/startup verification and a fresh Quest APK remain pending.

The generated print candidate has two validated STL halves and four landmarks (three fit, one held out), in a 48 × 40 × 48 mm right-handed printer frame. Its conservative 0.8 mm radius clearance check **fails from model Z = 16.4 mm**, with a minimum lower estimate of 0.507 mm over the 16.8 mm route. This is not a print-ready or scope-fit approval. Physical acceptance below remains open.

## Shared calibration format

JSON has schemaVersion 1, units "metres", a synthetic flag, patientToWorld, trackerToTip, scope, and provenance.

Each pose contains position [x,y,z] and rotationXyzw [x,y,z,w]. patientToWorld maps Unity patient-local coordinates into the current Unity tracking world. trackerToTip stores the tip pose relative to the tracker. Compose worldFromTip = worldFromTracker * trackerToTip. Source CT coordinates pass through the existing exporter conversion before use as patient-local landmarks.

scope contains shaftLengthM, radiusM, cameraOffsetM, and horizontalFovDeg. Measured output requires supplied device dimensions. A pivot fit determines tip position relative to the tracker. Camera viewing orientation requires a separate measurement.

## Files and ownership

Unity changes live in unity/Assets/Scripts, Resources/EndoscopeSurface.shader and Editor/EndoscopeBuild.cs, with tests exposed through the Editor validation commands. Offline tools and targeted numerical tests live in tools. The root README and focused guides in docs describe the user workflow.

Generated patient-derived print candidates, calibration measurements, new builds, and temporary test caches remain local. Existing tracked dataset files belong to the supplied base branch.

## Pending physical checks

- Finish the LCSR printer training and obtain printer access.
- Choose and measure the real endoscope and tracking attachment.
- Review the selected CT route and test print clearance, wall thickness, support removal, and material.
- Acquire manikin registration landmarks and tool calibration poses.
- Verify registration on held-out physical landmarks.
- Install and test on Quest 3, including stereo, passthrough, tracked motion, controls, lost tracking, latency and session reset.

Synthetic calibration examples are for testing. Camera video integration depends on the available physical camera and capture interface. We keep the rendered tip camera as the current runnable view until that device is specified.
