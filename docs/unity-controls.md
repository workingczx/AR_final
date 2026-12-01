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


## Navigation panel

The panel mirrors the same runtime state as both cameras. On Mac, click buttons and drag sliders with the mouse. On Quest, point the right-hand ray at a control and press the trigger to click or drag. The right thumbstick is inhibited during panel interaction. The panel can be recentered with Reposition. This moves only the panel, including in registered physical mode.

The frustum uses the actual tip camera offset, accepted orientation and calibrated field of view. It indicates direction and angle; its displayed length is illustrative. Insertion depth is projected on the initial P002 entry axis. Orientation is angular difference from that same reference. Blocked simulation moves are indicated in amber and send one short right-controller pulse when haptics are enabled and supported. The physical-mode boundary advisory keeps the existing logic.


### Monitor and session review

Use Enlarge or F11 to focus on the live virtual camera. Motion status stays visible. Use Back to navigation or Esc to return. Quest users can hold the trigger over Drag panel and move the controller to relocate the workbench. Reposition remains available for a quick recenter. The registered patient and its camera geometry keep the same transform.

The clearance display samples the complete rigid shaft, subtracts the scope radius and the maximum inter-sample offset, and rounds the resulting lower bound down. A reported bound applies to the exported P002 geometry. Tracking loss and out-of-coverage physical poses show Unavailable. A value without a positive displayed bound does not establish contact.

Review tools includes a three-plane viewer, session controls and a quick guide. The slice atlases contain a subset of original P002 CT slices. Each atlas retains physical aspect ratio and marks the selected nasal-passage segment. The viewer is for context and uses independently selected slices. Regenerate the atlases from the repository root with:

```bash
python unity/Tools/export_ct_review.py /path/to/NasalSeg.zip unity/Assets/Resources/CTReview
```

The tip trail uses accepted simulated positions or currently valid tracked samples in patient coordinates. Entry and scope labels describe this demo region. Registration or tracking changes clear the trail. Start recording explicitly, then use Export CSV to save time, mode, pose validity, motion, view settings, modeled clearance and patient-frame pose. Sampling is capped at 10 Hz. Save screenshot exports the navigation view; desktop F12 captures the currently displayed view. Outputs are stored in the app's `Application.persistentDataPath/NavigationReview` directory, and the save result reports the full path. PNG capture saves the Unity-rendered frame. Quest capture and the display of the spatial drag interaction require on-device checks.

### V2 spatial navigation

Use right mouse drag and scroll over the desktop anatomy viewport to orbit and zoom. **Reset view** resets that camera without changing the accepted tip. The viewport reports its orientation relative to the P002 LPS frame and draws a 10 mm scale. **Show window boundary** outlines the local spherical aperture.

The virtual camera shades tissue using a forward-directed lens light profile, distance falloff and subdued specular highlights. The monitor applies vignette and an optional round field of view to the live render texture. Synthetic differences share the modified anatomy depth pass. The **Known difference in view** indicator samples visible pixels when GPU readback is supported, and can miss small or faint patches.

**Jump to scope tip** maps the accepted or currently valid tracked tip from the exported patient frame into CT voxel coordinates. Each plane selects the nearest of its 20 preview slices and shows the absolute normal offset. A tip outside the captured volume is marked explicitly. Manually moving the slider leaves this snapped view.

Quest starts with the patient in its existing anchor and a compact spatial monitor. More opens the full controls. Controls hides or shows the quick action row; Compact view closes advanced controls. Drag panel and Reposition move the monitor and associated controls while retaining the existing patient anchor. Physical actions are grouped under Registration. The spatial layout, tracking, passthrough and frame timing require Quest hardware validation.

### V3 presentation and recording

**Demo Mode** opens a compact presentation layout. **Research** or **Settings** returns to the full workbench. The desktop Research view shows the direction of the current view. The collision and patient geometry are P002.

In **Review tools → Camera**, set the horizontal virtual FOV, lens light and center reticle. The FOV moves both the render projection and the external frustum. The camera reports proximity only when the lens is covered by both modeled corridors and is within 1.5 mm of a modeled boundary. The indication is an advisory about exported model geometry. Motion and the positive-clearance lower bound have separate indicators.

**Jump to scope tip** projects the tip onto the selected preview plane in addition to selecting the nearest sampled plane. The crosshair uses the displayed slice's orientation and margins. The reported offset is the perpendicular distance to the sampled plane.

The V3 CSV adds UTC and elapsed time, proposed and accepted or observed patient-frame tip poses, patient-frame camera pose and window center, model and visualization settings, latest motion result, cumulative blocked request count, depth, composite difference visibility and sampled frame time. Idle logging is sampled at about 10 Hz. Active motion records the latest candidate from each sampled frame containing requests. The blocked counter retains the total even if multiple inputs reach the same frame. Physical mode has observed poses and leaves proposed motion fields blank. Difference pixels are sampled asynchronously. Frame time is a Unity frame interval sample and requires headset tooling for a hardware performance claim.

Summarize a recording with:

```bash
python unity/Tools/summarize_navigation_session.py /path/to/scope-session.csv
```

The summary groups pose events and measured frame intervals by display mode and exports JSON to standard output. Participant timing, localization error, and workload require the comparison protocol.

### Release candidate

Demo Mode aligns the two desktop viewports and places the motion state and positive-clearance bound beside the tip image. Its quick controls name the active X-Ray and CT model. Research Mode keeps the full control deck. A clearance bound that cannot be established at the 0.1 mm evaluation resolution remains separate from the collision request result.

Camera settings display the shared live render texture and current values. **Reset to virtual default** explicitly applies the virtual scope's default FOV. **Use calibrated FOV** is available for a loaded measured calibration. A manual slider change is labeled as an override. The reticle marks the optical center.

The CT atlas exporter derives displayed edge labels from the source NRRD LPS grid and the same axis flips used to export each plane. Selecting a preview slice manually updates the distance from the displayed plane and preserves the projected marker when the tip remains in the volume. An unavailable pose or an out-of-volume tip hides the crosshair.

Switching CT models checks current pose coverage before changing the displayed model. The simulation collision corridor uses both exported boundaries throughout. In physical mode a valid pose and confirmed modeled coverage are required to switch. A refused switch retains the current display and pose. Restore coverage, or use Reset scope in simulation, then retry. CSV adds model-switch events and a swept-boundary reason for rejected proposals.

### V4 CT visual layers

**CT layers** toggles the optional P002 exterior envelope and high-density bone/teeth proxy. Opaque shows the outer layer, Local X-Ray opens the tip-centered aperture, and Global X-Ray exposes the layers together. The exterior is cropped to the acquired CT. The desktop orientation inset uses a separate generic head. The scan itself does not cover a complete patient head.

The selected airway mesh comes from the connected CT air corridor, limited by the nasal segmentation and the validated entry region. The pink virtual mucosa is a simulated material on this airway surface. Its low-cost object-space color variation and wet specular response do not encode measured optical properties or segmented mucosa. The original BVHs, motion, camera pose and registration are retained. The smoothed airway shares the original triangle indices and moves each corresponding visual vertex by at most 0.30 mm. The red patch uses the identical modified display positions.

Rebuild the display asset and report with:
```bash
python unity/Tools/export_visual_anatomy.py /path/to/NasalSeg.zip python-demo/assets-p002 unity/Assets/Resources/P002-Visual.bytes docs/p002-visual-report.json
```

The generic head asset was derived from the [MakeHuman base mesh](https://github.com/makehumancommunity/makehuman/blob/master/makehuman/data/3dobjs/base.obj), supplied under [CC0](https://www.makehumancommunity.org/about/license.html). The crop has no P002 registration, collision geometry, or tracked-patient role. Source SHA-256: `8e761e6624b8f54536409135d1636da63b32486a90d4897f84e121d144f6fb4c`.

The paid [LlllLine nasal structure model](https://llllline.com/es/nasal-human-anatomy-structure) supplied a comparison for layer separation and material appearance. The demo uses original derived P002 geometry and the separate CC0 reference.

### V5 unified head and airway visualization

With **CT layers** enabled in simulation, the main view replaces the cropped exterior with the illustrative MakeHuman shell while keeping the patient-derived airway and high-density layer in P002 coordinates. The shell uses a visually selected nose anchor and a uniform scale applied to the generic mesh. The P002 mesh, motion constraints, and registration retain their original transforms. V6 uses the main scene for head context in both layouts.

**Opaque** displays the outer shell. **Local X-Ray** opens a feathered aperture projected from the accepted tip, with the radius set by the existing window control. **Global X-Ray** shows the shell as a transparent context layer. The internal view shows the known synthetic deformation as a 35% red fill with a boundary outline, depth tested against the visible airway. The model and difference controls still determine when this overlay appears.

Rebuild the shell and placement report with:
```bash
python unity/Tools/export_head_shell.py unity/Assets/Resources/GenericHead.bytes python-demo/assets-p002/manifest.json unity/Assets/Resources/GenericHeadShell.bytes docs/p002-head-shell-report.json
```


### V6 visual refinement

In Research settings, **ROI boundary** draws the accepted tip-centered sphere. **View cutaway** separately clears a feathered viewing channel through the generic shell and foreground density layer in simulation Local X-Ray. The channel has a projected radius of 1.65 times the ROI radius and stops at the tip plane. Turn it off to see the spherical effect alone. The physical tracking view retains its original portal.

Global X-Ray uses a pale rim-weighted shell, an ivory high-density layer, and a muted cyan airway. Opaque uses procedural face-region shading on the existing CC0 shell. Research retains the CT slice views for inspection of the acquired scan and its boundaries. No additional patient anatomy is inferred beyond the scan.

The 19% red fill and outline mark the full known synthetic surface deformation. Use **Highlight differences** to view the modified tissue render by itself and **Original CT** to compare the baseline at the same accepted pose. The lens clipping distance, camera transform, and collision geometry stay the same.
