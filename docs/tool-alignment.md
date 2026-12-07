# Fit the dummy endoscope in passthrough

Use the tool-alignment build to match the virtual bracket and dummy endoscope to the printed assembly on the right controller. They move together as one rigid assembly. Both meshes use the dummy tip as their origin, with local +Z pointing forward. During fitting, turns pivot around the center of the bracket. This lets you match the bracket first and then swing the shaft into alignment. If the dummy slips in its clamp, reseat and secure it before fitting again.

## Build and install

First restore the [matching local print resources](quest-alignment-assets.md). The standard simulator can run with the bundled case. For the separate alignment build, open the `unity` folder with the repository editor version (6000.6.10f1) and Android Build Support. In Unity choose **Endoscope → Build Quest tool-alignment APK**. The output is `unity/Builds/VirtualEndoscope-Quest-Alignment.apk`. On a development-enabled headset connected over USB, install it with `adb install -r <path-to-apk>`. In the Quest library under **Unknown Sources**, choose **Virtual Endoscope Alignment**. This package has its own app storage and can be installed alongside V6.

## On the headset

Wear the headset with both controllers tracked. On the main panel, choose **Fit tool / move bracket** or click the **left thumbstick**. Keep the right hand steady, hold the **left trigger**, and move or turn the left hand to align the virtual bracket and dummy together on the right controller. Release the trigger to keep the offset. You can do this in passthrough before registering a manikin.

| Action | Control |
| --- | --- |
| Match the virtual bracket to the print | Hold the **left trigger**. Move or rotate your left hand until the two brackets line up. Release the trigger to hold the adjustment. |
| Fine-adjust the bracket position | Release the trigger. In **MOVE**, push the **left stick** sideways or up/down to shift the assembly across the shaft. |
| Fine-adjust the shaft direction | Click the **left stick** to switch between **MOVE** and **TURN**. In **TURN**, push the left stick sideways for yaw or up/down for pitch. Watch the shaft swing around the center of the mount. |
| Adjust depth or roll in either fine mode | Push the **right stick** up/down to slide along the shaft. Push it sideways to roll the assembly. |
| Show or hide the tip and shaft guide | Press **left grip** during fitting. |
| Confirm the current fit | Press **left X**, then release it. The fitted assembly follows the right controller while you relax your grip and inspect it. |
| Choose what appears after confirmation | While **Check the fit** is open, press **left X** again to cycle **Both → Bracket → Dummy → Hidden**. The panel shows the current choice. |
| Recheck the offset after slipping or reseating | Click the **left thumbstick** again. |
| Cancel the adjustment or leave the locked preview | Press **left Y**. |

After **Y**, use **Bracket ON/OFF** and **Dummy ON/OFF** on the main panel to switch each part independently. The same switches appear under **Fitted tool overlays** on the **Registration** page. Switching a part off hides its mesh and retains the confirmed fit. The displayed parts follow the right controller while tracking is available. To move them again, select **Fit tool / move bracket** and repeat the left-trigger adjustment.

## Bench procedure

1. Seat the dummy's 9 mm handle fully against the bracket stop, fasten the two scope ties and the two controller ties, and check a normal relaxed grip. Witness marks across each joint help identify which part moved. If you are still pinching the bracket in place, treat the fit as provisional for that grip.
2. Hold the mounted controller where you can see the print in passthrough. Match the bracket center and its asymmetric edges first. Then use **TURN** to match the shaft direction and the right stick to fine-adjust depth and roll. Compare both the physical tip and the shaft with their overlays while the bracket stays aligned. The starting placement comes from the digital model.
3. Move your head sideways for a second view, keeping the real tool steady. Then rotate the assembly slowly. Look for parallax at the tip and angular separation along the shaft. Confirm the visual fit only when both agree.
4. Relax and regrip. Recheck after the bracket slips or the tool is reseated. Independently test a known physical point and shaft direction. If camera roll matters, test the roll reference too. For an independent tip measurement, pivot the rigid assembly with the tip seated in a divot. Multiple orientations around different axes are required.
5. After confirming, retrieve `tool-alignment.json` from the alignment app's files if you need the candidate transform for bench measurements. The pose is the tip relative to the right controller, with distances in metres and quaternion rotation in `[x, y, z, w]` order. Verify the fit against a physical point and a known shaft direction. The on-headset landmark workflow checks a visually fitted tip before using it as a probe. The file-based workflow uses `physical-calibration.json` with an accepted tool calibration, scope parameters and measured phantom registration.

To retrieve the candidate over USB, run `adb pull /sdcard/Android/data/org.coursedemo.virtualendoscope.alignment/files/tool-alignment.json .` after a successful save. Recalibrate after a slip even if the digital overlay keeps following the controller. A controller alone cannot detect the bracket sliding within your grip.

## Register the printed assembly in the headset

Before registering the print, seat the nasal insert on its dowels, secure the head-shell covers and stabilize the base. Confirm that the digital model matches the print revision. The app aligns the base, insert and head as one assembly, so inspect how the parts sit together before starting.

Open **Register manikin** on the headset's main panel. The Registration page shows the active alignment method and the next action. Choose one of the following methods.

### Align by eye

1. Choose **Align by eye**. Hold the **right grip** and move or turn the right controller to place the virtual assembly over the print. Release the grip to hold its position.
2. Look from the front and then from the side. Compare the base corners, head profile and nasal opening. Re-grip to adjust as needed.
3. Select **Confirm** or press **left X** to accept the visual placement. **Cancel** or **left Y** discards the adjustment. The base is labeled as aligned by eye. With no calibrated probe, the internal scope view uses the simulator. Use the probe workflow to measure landmark agreement.

### Probe the base landmarks

1. Choose **Probe landmarks**. A measured controller-to-tip calibration from the file can supply the probe offset. If the page requests a tip fit, open **Fit tool**, align the printed mount and dummy, press **X** to lock the fit, then **Y** to return to Registration.
2. For a visually fitted probe, seat the tip in a fixed recess. Keeping the tip seated, tilt the handle about two axes and squeeze the **right trigger** at four different orientations. Reseat the tip for a fifth angle and record it separately. Read the independent tip-check error in millimetres, then select **Confirm** to use that tip for this session.
3. Seat the physical tip on **B1**, then squeeze and release the **right trigger** while the controller ray points away from panel buttons. Repeat at **B2** and **B3** in the order shown. Use **Undo** or the **left grip** to retake the last capture. These three points align the model to the print.
4. Touch **B4** and record it the same way. B4 is held out of the fit. Its displayed error in millimetres is the distance between the predicted and touched positions. Inspect this number alongside the physical overlay. Use **Confirm** or **left X** to accept, **Undo** to retake, or **Cancel** / **left Y** to abandon the attempt.

With the cover removed, **P4** on the insert can provide a further independent bench check. A recognizable head landmark can help check the shell seating. Repeat registration after the base moves, the app relaunches or the Quest tracking origin changes. If the shell or insert shifts, reseat it before checking again.

The earlier V6 build uses the file-based workflow. Record the matched physical points in the current Quest frame, generate `physical-calibration.json` with the offline tool, then load the file through Registration. The alignment build also offers the file controls. [Offline calibration instructions](calibration.md)

## Final headset run

Verify that the real scene is visible in passthrough, the external overlay aligns from multiple viewpoints in both eyes, the tip camera follows the same pose, and the two see-through controls operate independently. Check controller inputs, behavior during tracking loss and recovery, and boundary feedback where the model has coverage. Rehearse a complete demonstration with the assembled print. Physical-mode boundary feedback is advisory.
