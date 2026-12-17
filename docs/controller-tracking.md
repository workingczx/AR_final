# Right-controller tracking test

The filter runs on the headset. It needs no Mac depth process. Use the same right controller and rigid tool mount for every run. The joystick simulation keeps its original motion and collision checks.

## Quick test with the prebuilt APK

[Download the Quest 3 / 3S test APK](https://github.com/workingczx/AR_final/raw/refs/heads/headnew/builds/VirtualEndoscope-Quest-AutoRegistration.apk) and follow the [USB installation steps](../README.md#download-the-quest-test-apk). Open **Virtual Endoscope Auto Registration** and start at step 3 below. For this overlay test you can skip the Unity build and Mac depth setup.

## Quick test from a clean clone

1. Check out `headnew` and open `unity/` in Unity 6000.6.10f1 with Android Build Support, SDK, NDK and OpenJDK. Run **Endoscope → Validate controller filters** to test without a headset. Read the Unity Console for results.
2. For a controller-only test choose **Endoscope → Build Quest 3 APK**. Install your new build with `adb install -r unity/Builds/VirtualEndoscope-Quest.apk` from the repository root. Open **Virtual Endoscope**. The older download on the main branch predates the controls.
3. With both controllers tracked, choose **Fit tool / move bracket** on the main panel or click the left thumbstick. Hold the left trigger to adjust the virtual bracket against the real one. Release, press **X** to confirm, then **Y** to close the fitting screen. Keep **Dummy** visible. See [tool fitting](tool-alignment.md) for fine adjustments.
4. Open **Register manikin**. Leave the alignment draft closed. **Filter** cycles **One Euro → Kalman → Raw**. **Lead** toggles bounded motion prediction for either filter. The session starts with One Euro and Lead off. Change settings while stationary.
5. In this quick test the fitted tool overlay follows the grip. The simulated scope camera still follows the joystick. To test the physical scope camera, use the [hybrid build and calibrated probe procedure](Hybrid-registration.md), including the [local insert meshes](quest-alignment-assets.md). Confirm registration and check the tracked-tip label. Pause **Depth follow** for the controller comparison so movement of the patient frame cannot affect the comparison.

## Bench protocol

| Trial | Action | Check |
| --- | --- | --- |
| Stationary | Rest the mounted controller on a rigid support for 10 seconds per mode. | Compare the paired raw and display tip jitter. |
| Motion | Make slow sweeps, a deliberate reversal and a stop. Repeat with Lead off and on. | Look for lag at the turn, overshoot and settling at the end. |
| Pivot | Keep the tool tip seated in a recess and rotate the handle gently. | Watch for translation of the tip as the shaft turns. |
| Loss and return | Briefly move the controller outside tracking coverage, then return close to the last position. Repeat with a larger displacement. | The tracked display hides while unavailable. A small, brief loss may blend back. Large jumps start fresh. |

Keep the base, head and mount fixed between comparisons. Record the headset model, mode, lead setting and any visible drift. A visual mount fit is an estimate. A slipping bracket, a bad tip offset or a tracking bias still needs independent measurement.

## Collect paired measurements

With Python 3.10+ and ADB on the computer, start the capture **after** confirming and closing Fit tool. Keep the controller stationary for a single run, stop with Ctrl+C and generate a local CSV. Use a new file for each trial.

```bash
mkdir -p local-output
adb logcat -v raw -T 1 -s Unity | grep 'AR_FILTER,' > local-output/still.log
python3 tools/controller_report.py local-output/still.log > local-output/still.csv
```

If grep buffers output on your platform, capture Unity lines directly with `adb logcat -v raw -T 1 -s Unity > local-output/still.log`. The report reads only AR_FILTER lines. Diagnostics are sampled at up to 20 Hz. Each record contains time, filter, lead switch, mount source, validity, recovery, applied lead in mm and degrees, then the raw and displayed world-tip poses (XYZ in metres and quaternion XYZW). Invalid samples have no poses.

The CSV separates configurations, restarts and gaps over 0.5 s. It reports lost sample counts, position RMS about each stream's centroid and angular RMS about its mean orientation. At least ten valid samples are needed. Use stationary stretches only. These metrics quantify spread, not absolute alignment accuracy, hardware sampling rate or end-to-end latency.

## Implementation and limits

- [ScopePoseFilter](../unity/Assets/Scripts/ScopePoseFilter.cs) smooths the distal tip in world space. It reconstructs the grip with the inverse rigid offset, keeping the tool length fixed. One Euro adapts translation and quaternion smoothing to speed. Kalman uses constant-velocity states and a shortest-arc quaternion residual for orientation.
- Lead uses at most 8 ms of estimated motion and caps the added correction at 2 mm and 0.6°. It only advances toward the latest observed pose. These caps apply to the extra lead term. The headset's real latency has not been measured.
- Recovery blends over 80 ms only if the gap since the last valid sample is at most 180 ms and the returning tip is within 8 mm and 4°. Missing data never drives prediction. A mode switch, recalibration or tracking-origin change resets the filter.
- [Runtime integration](../unity/Assets/Scripts/EndoscopeDemo.ControllerDisplay.cs) shares the display pose across the fitted overlay, tracked shaft, tip camera and see-through window. Probe capture, pivot calibration, boundary checks, clearance and haptics use measured poses. The session view records the displayed pose. Use AR_FILTER for paired observations.

## Reproducible synthetic results

[Unity validation](../unity/Assets/Editor/ScopePoseFilterValidation.cs) injects a deterministic oscillation into a stationary grip with a long mount, then a constant-speed 120 mm/s trajectory. The table reports the ratio of filtered to raw tip RMS for the stationary interval and the mean position lag in the steady part of the ramp.

| Mode | 72 Hz RMS ratio | 90 Hz | 120 Hz | 90 Hz ramp lag, Lead off → on |
| --- | ---: | ---: | ---: | ---: |
| One Euro | 0.285 | 0.288 | 0.295 | 1.292 → 0.334 mm |
| Kalman | 0.359 | 0.361 | 0.369 | Below 0.001 mm for both |

The ideal ramp matches the Kalman motion model. The results do not predict real-world motion quality. The suite also checks raw bypass, quaternion sign changes, fixed-tip rotation with uneven sampling, repeated timestamps, dropouts, recovery, jumps and resets. Headset testing of this controller update remains outstanding.
