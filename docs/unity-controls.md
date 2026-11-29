# Unity controls and physical workflow

The app starts in **SIMULATION** every time. Simulated insertion uses the exported P002 permitted-space meshes and rejects a move when the rigid shaft sweep intersects a boundary. Physical mode shows the observed tracked pose even when it is outside the modeled region; its boundary indicator is advisory.

| Action | Desktop | Quest controller |
| --- | --- | --- |
| Insert / retract in simulation | W / S | Right thumbstick up / down |
| Aim in simulation | A / D / R / F | Hold right trigger and use right thumbstick |
| Baseline / synthetic modification | M | Right primary (A) |
| Reset simulation placement | Space | Right secondary (B) |
| External anatomy window on / off | T | Left grip |
| Internal tip-camera see-through on / off | V | Left primary (X) |
| Adjust external window opacity | + / - | Left thumbstick up / down |
| Enter / leave physical mode | P | Hold left secondary (Y), then press left grip |
| Reload calibration and re-register this session | C | Hold left secondary (Y), then press right secondary (B) |

The two view toggles are independent. The external window starts on; the internal tip view starts opaque. Internal see-through reduces the opacity of the tip-camera tissue layer and allows deeper surfaces to contribute. External opacity controls the simulated anatomy window only.

## Physical calibration

Load a measured calibration from `Application.persistentDataPath/physical-calibration.json`. A desktop launch may supply `--physical-calibration <absolute-path>`. Loading a file never activates physical mode. Press the physical-mode control explicitly after registering the patient and verifying the tracking origin for this session. The calibration must use the current Unity tracking world frame; replaying yesterday's transform does not perform registration today.

The schema is `schemaVersion: 1`, `units: "metres"`, an explicit `synthetic` boolean, `patientToWorld` and `trackerToTip` poses (`position` XYZ and `rotationXyzw` XYZW), `scope` (`shaftLengthM`, `radiusM`, `cameraOffsetM`, `horizontalFovDeg`), and a nonempty `provenance`. `patientToWorld` maps the exported P002 patient frame to Unity world coordinates. `trackerToTip` describes the tip relative to the right controller; world tip pose is world controller pose multiplied by tracker-to-tip. The tip's forward direction is local +Z, and the shaft extends along local -Z. Distances are metres. Rotations must be finite, nearly unit quaternions. Scope dimensions and camera field of view are validated before activation.

Calibration files marked `synthetic: true` are visibly labeled **SIMULATION ONLY** and cannot activate physical tracking. A missing or invalid file also prevents activation. Use measured calibration with the supplied provenance, then explicitly re-register in the current session. Changing the tracking origin or resuming the app invalidates physical registration and hides the physical overlay until re-registration. Losing the right controller's position or orientation hides the live scope and tip feed; reacquiring both restores the measured display while the current registration remains valid.

## Window over a physical manikin

In physical mode, the external window is an opaque virtual cutaway portal. A dark spherical backing first covers passthrough in the selected local region; the anatomy pass then renders the back portion of the actual registered patient mesh over it. The front portion is clipped away. Turning the window off removes the backing and modeled anatomy from the external view. This renders a modeled interior over the opaque physical surface; changing the opacity of a virtual outer shell alone cannot reveal that interior. The portal is a visualization of the CT mesh, not a view through the manikin or a measurement of its current interior.

The independent internal camera remains attached to the calibrated tip and uses its own layer and render texture. Its camera offset and horizontal field of view come from the calibration. The rendered shaft uses the measured length and radius. Simulation defaults remain 14 mm shaft length, 0.8 mm radius, 0.5 mm forward camera offset, and 78 degree horizontal field of view; they can be configured on the demo component.

Physical boundary feedback queries the exported permitted-space mesh topology and surface clearance along the measured shaft. It never clamps or freezes the pose. A shaft extending outside the exported region is labeled outside the modeled corridor; this includes a long physical shaft whose external portion is not represented by that region. This is not a collision or clinical safety guarantee. A shaft outside modeled coverage suppresses haptics because contact cannot be inferred there. Optional advisory haptics are only emitted when the complete shaft is inside the modeled region and is near its boundary. The exported surface includes crop boundaries; even this does not establish contact with physical tissue.

## Software checks and remaining validation

Run `Endoscope/Validate physical workflow` in the Unity Editor, or launch Unity with `-batchmode -quit -projectPath <unity-directory> -executeMethod EndoscopePhysicalValidation.RunAll -logFile <log-path>`. Run `Endoscope/Validate P002 motion` to retain the insertion/withdrawal/yaw regression. The combined preparation/build check invokes both.

Software checks cover transform composition, input validation, independent view toggles, measured-pose updates without motion rejection, tracking loss/reacquisition, registration invalidation, and point classification against mesh topology. They do not establish hardware alignment or physical safety. Landmark acquisition, real controller-to-tip calibration, printed-part fit, Quest passthrough compositing, stereo portal appearance, controller haptics, and observed tip alignment still require physical validation.


A graphics-enabled Unity batch run can execute `EndoscopePreview.Capture` to save actual camera PNGs under `unity/Builds/Preview`. It checks that each view toggle changes only its own rendered camera image and includes a synthetic portal render. These previews are software evidence, not headset or physical-alignment validation.
