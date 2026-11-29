# Offline calibration

`tools/calibrate.py` computes a rigid patient registration and the pose of a rigid tool tip relative to its tracker. It needs Python 3 and NumPy only. It does not acquire headset/controller poses, calibrate a physical camera, or establish an accuracy acceptance threshold. Printing, device measurements, and on-headset validation remain separate work.

## Run the synthetic example

From the repository root:

```powershell
New-Item -ItemType Directory -Force local-output | Out-Null
python -B tools/calibrate.py examples/calibration-input.json --output local-output/calibration-demo.json --report local-output/calibration-report.json
python -B -m unittest discover -s tools/tests -p "test_calibrate.py" -v
```

The checked-in input and output are entirely synthetic. Their landmark locations, tracker poses, device dimensions, and camera parameters are demonstration values, not measurements of P002, a printed phantom, or a purchased scope. Both files explicitly say `synthetic: true`. The resulting transform is suitable for software exercises only; physical activation must reject synthetic calibration.

The command writes the shared Unity JSON and a separate error report. If `--report` is omitted, the report is saved beside the output as `<output-stem>.report.json`. Reports remain local. Invalid input exits with status 2 before calibration files are written. Output directories must already exist; input, output and report paths must differ.

## Frames, units, and composition

All numeric positions are **metres** and use Unity's left-handed XYZ coordinate representation. Quaternions are `[x,y,z,w]` in Unity order. Both input and output must state `units: "metres"`; there is no automatic unit guessing. Do not feed raw source LPS millimetres or a right-handed tracker pose directly to this tool.

The mathematical mappings below act on column vectors. The implementation stores arrays of points as rows, so it evaluates `points @ R.T + t`.

| Field or quantity | Exact meaning |
| --- | --- |
| `landmarks.fit[].model` | A point in the exported patient mesh's local frame, metres |
| `landmarks.fit[].world` | The corresponding measured point in the current Unity tracking world, metres |
| `patientToWorld` | `worldPoint = R_world_patient @ patientPoint + t_world_patient` |
| `pivotPoses[]` | The tracked object's local pose in Unity world: `worldPoint = R_world_tracker @ trackerPoint + t_world_tracker` |
| `trackerToTip.position` | The tip reference point expressed in tracker-local coordinates |
| `trackerToTip.rotationXyzw` | Tip-frame orientation expressed in tracker-local coordinates |
| Tool composition | `worldFromTip = worldFromTracker * trackerToTip` |
| Tip frame | `+Z` is shaft/nominal camera forward; `+Y` is camera up |

Despite its historical name, `trackerToTip` stores the **tip pose relative to the tracker**. As a matrix acting on a point it maps tip-local coordinates into tracker-local coordinates. It is not the inverse matrix. Position and rotation in `patientToWorld` likewise describe the patient pose in world coordinates. All transforms output by the fit have determinant +1 and unit scale. Changing coordinate handedness is an explicit preprocessing step, not something registration is allowed to fit.

Use a single unchanged Unity world for all landmarks and tracker poses. A tracking-origin reset, recenter, phantom movement, tracker attachment movement, or model rescale invalidates the relevant calibration. Use the actual tracked controller/object transform consumed by the Unity application, after its XR origin transform; mixing raw tracking-space positions and Unity-world positions introduces a registration error.

### Source LPS to exported patient coordinates

Match the exact conversion in `unity/Tools/export_patient.py`. That exporter reads the patient asset manifest's `entry_pose`. Given a source landmark in LPS millimetres:

```python
import numpy as np

entry = manifest["entry_pose"]
origin_lps_mm = np.asarray(entry["tip_mm"], dtype=float)
basis = np.asarray(entry["camera_to_world_rotation"], dtype=float) @ np.diag([1, -1, 1])
model_m = (landmark_lps_mm - origin_lps_mm) @ basis * 0.001  # row vector
# Equivalent column-vector expression:
model_m = 0.001 * basis.T @ (landmark_lps_mm - origin_lps_mm)
```

Use the manifest for the actual exported asset (`python-demo/assets-p002/manifest.json`; `unity/Tools/p002-source-manifest.json` is the copied P002 reference). The reflection in this conversion is intentional and is applied once. Do not apply a second reflection, a second metre conversion, or a Unity import scale. For landmarks specified in print coordinates, first undo any print placement/centering transform to recover exported patient coordinates. The print preparation's landmark and transform records are the source of those values; synthetic calibration example landmarks are unrelated placeholders.

## Acquire and fit registration

1. Select at least three well-separated, non-collinear physical landmarks that are identifiable in the exported model and on the phantom. More landmarks distributed in 3D around the target region are preferable to tightly grouped points. Use the same physical reference on each point, such as a fiducial centre.
2. Measure their Unity-world positions using a calibrated tracked pointer or another measured method. A controller origin is not the contact point; apply the pointer's measured offset first. Pair each model/world point using a unique `id` and put it in `landmarks.fit`.
3. Reserve different physical landmarks for evaluation **before** fitting. Acquire them separately and put them in `landmarks.check`. At least one check is required; several well-distributed checks provide more useful evidence. The tool rejects reused fit IDs and positions, but cannot prove that measurements were acquired independently.
4. Keep units in metres. The tool fits a least-squares proper rigid rotation and translation. It never estimates scale or reflection. Reversed point correspondences and wrong model scales can still produce a result with large residuals; inspect the report and the model overlay.
5. Inspect held-out errors separately from the fitted-point residuals. They measure errors only at those checked locations. They are not a complete estimate of error throughout the anatomy, tracking latency, camera accuracy, or future tracking drift.

The report contains `registration.fit` and `registration.heldOut`: `count`, `ids`, `perPointM`, `meanM`, `rmsM`, and `maxM`. Distances are Euclidean and remain in metres; multiply by 1000 for millimetres. Fit points cannot improve the held-out result through refitting because checks never enter the fit. No pass/fail threshold is invented. Select and evaluate a project-specific acceptance criterion before using measured registration in the demonstration.

Numerical rejection includes missing/non-finite coordinates, unpaired points, repeated landmarks, fewer than three fit points, collinear or nearly collinear geometry, and missing held-out points. Three non-collinear planar points are mathematically sufficient; this is not a guarantee of a good practical arrangement.

## Calibrate a rigid tracked tool

Choose exactly one input method:

- **Supplied pose:** provide `trackerToTip` with a measured position and unit XYZW rotation. This bypasses pivot fitting. There are no fabricated pivot residuals in the report.
- **Pivot position plus separate orientation:** provide `pivotPoses`, each with world `position` and `rotationXyzw`, and provide `tipRotationXyzw` measured/calibrated separately. Do not also provide `trackerToTip`.

For a pivot measurement, hold the physical tip reference point stationary in a suitable divot while rotating the rigid tracker/tool assembly through diverse orientations about multiple axes. Save at least three poses; a larger, well-distributed set is preferable. The tracker attachment must remain rigid. The fit solves

```text
R_world_tracker[i] * tip_in_tracker + t_world_tracker[i] = fixed_pivot_in_world
```

The six unknowns are the tracker-local tip offset and the world pivot location. The fit rejects a rank-deficient system or a condition number greater than 10,000; fixed orientations, rotation around a single axis, and tiny angular variation are insufficient. The report adds `pivot` with residual distances, `conditionNumber`, and `pivotWorldM`. Inspect residuals for tip movement, tracking errors, or a loose attachment. A low residual alone does not validate the physical setup.

**Pivot fitting does not determine camera orientation.** Supply `tipRotationXyzw` from a separate shaft/optical-axis and roll measurement; an identity rotation is valid only if actually established. The current contract assumes camera forward follows tip `+Z`. An angled optical system needs its optical relation handled explicitly before this simple model can represent it accurately. Lens intrinsics, distortion, and real camera video capture are outside this pivot fit.

## Required scope measurements

`scope` is required for both synthetic and measured inputs. The tool supplies no measured defaults:

| Field | Meaning and accepted range |
| --- | --- |
| `shaftLengthM` | Tip-reference-to-tail length, positive metres; shaft extends backward along tip `-Z` |
| `radiusM` | Rigid shaft radius, positive and smaller than shaft length |
| `cameraOffsetM` | Camera position offset **forward along tip `+Z`**; `cameraWorld = tipWorld + tipForwardWorld * cameraOffsetM`; between 0 and shaft length, inclusive |
| `horizontalFovDeg` | Horizontal field of view, strictly between 0 and 180 degrees |

The positive-forward camera-offset convention matches the existing rendered Unity tip camera. Zero places the virtual camera at the tip reference. If the actual optical centre cannot be represented by this axial nonnegative offset, choose and calibrate a compatible reference or extend the camera model explicitly. Do not enter an absolute value that reverses a measured offset.

Only set `synthetic: false` after replacing **all** synthetic coordinates, poses, dimensions, and camera parameters with actual values. `provenance` must be nonempty and should identify the device/attachment, phantom/model revision, session/date, measurement method, independent orientation calibration, and any measurement uncertainties. The flag records the operator's declaration; the program cannot determine whether data were really measured. Keep measurement inputs and reports outside version control.

## Output contract

The calibration file contains exactly these top-level fields:

```json
{
  "schemaVersion": 1,
  "units": "metres",
  "synthetic": true,
  "patientToWorld": {"position": [0, 0, 0], "rotationXyzw": [0, 0, 0, 1]},
  "trackerToTip": {"position": [0, 0, 0], "rotationXyzw": [0, 0, 0, 1]},
  "scope": {"shaftLengthM": 0.014, "radiusM": 0.0008, "cameraOffsetM": 0.0005, "horizontalFovDeg": 70},
  "provenance": "Schema illustration only; every value is synthetic."
}
```

Each pose contains only `position` and `rotationXyzw`. Diagnostics belong in the separate report, so Unity receives an unchanged schema. Quaternions must be finite and within 0.001 of unit length; minor serialization roundoff is normalized. An all-zero or substantially non-unit quaternion is rejected.

## What is verified and what remains pending

Synthetic tests check a known rigid transform, correct frame direction, proper rotation without scale/reflection, independent held-out errors, exact output fields, a known pivot offset, ill-conditioned pivot rejection, scope/metadata validation, and command success/failure. They do not establish physical registration accuracy or headset behaviour.

Still required with the actual hardware: acquire calibration measurements, verify held-out physical landmarks and tool orientation, evaluate repeatability after attachment/removal, check endoscope dimensions and camera field of view, and test the complete Quest world-frame and tracking lifecycle. A correct offline fit cannot compensate for a moved phantom, recenter, tracking loss, or an inaccurate printed shape.
