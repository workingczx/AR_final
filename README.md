# Virtual Endoscope with See-through AR Visualization

A Unity prototype for navigating a virtual rigid endoscope through a CT-derived nasal passage. The external navigation view shows the scope and surrounding anatomy. The tip camera renders a virtual endoscopic view from the same accepted pose. In simulation, the app checks the tip and shaft along the requested path before accepting movement.

The bundled NasalSeg P002 case uses an illustrative outer head shell. The modified case includes a controlled surface deformation for reviewing the difference overlay. The independently adjustable external see-through view shows how the scope relates to nearby anatomy.

[Run the simulator](#run-the-simulator) · [Set up Quest hybrid registration](#run-hybrid-registration-on-quest) · [Test without a headset](#offline-verification)

## Download the Quest test APK

**[Download Virtual Endoscope Auto Registration for Quest (60.3 MiB)](https://github.com/workingczx/AR_final/raw/refs/heads/headnew/builds/VirtualEndoscope-Quest-AutoRegistration.apk)** · [Controller test guide](docs/controller-tracking.md)

This signed ARM64 development build includes the right-controller filters and hybrid head registration from [`a56139b`](https://github.com/workingczx/AR_final/commit/a56139b801b98ecd9d4cc4641ad9cbb98e1c5e77). You can test the fitted tool overlay without Unity, Python, a separate mesh download or the Mac depth monitor.

1. Download the APK to a computer with Android platform-tools. Enable developer mode on the headset, connect it by USB and accept the USB debugging prompt.
2. Open a terminal in the download folder. Check that the headset appears as `device` and install or update the app.

   ```bash
   adb devices
   adb install -r VirtualEndoscope-Quest-AutoRegistration.apk
   ```

3. Open **Unknown Sources → Virtual Endoscope Auto Registration**. Allow **Spatial Data** for depth capture. Choose **Fit tool / move bracket**, adjust the overlay, press **X** to confirm and **Y** to close the fitting screen.
4. Open **Register manikin → Filter**. Compare **One Euro**, **Kalman** and **Raw** with **Lead** off first. Use the [hybrid setup](#run-hybrid-registration-on-quest) for live head tracking with a USB-connected Mac.

If Android reports a signature conflict, keep the existing app and its data until you have backed up any calibration files. The [APK checksum](builds/VirtualEndoscope-Quest-AutoRegistration.apk.sha256) is for verifying the downloaded file.

## Test right-controller stabilization

The latest `headnew` update adds **One Euro**, **Kalman** and **Raw** display modes for the right-controller tool. Both filters smooth position and rotation at the endoscope tip. Optional **Lead** compensates for some filter lag. If tracking drops out, the live tool hides until measurements return.

1. **Without a headset**, open `unity/` and run **Endoscope → Validate controller filters** in Unity. The checks use simulated input at 72, 90 and 120 Hz.
2. **With a headset**, use the [prebuilt APK](#download-the-quest-test-apk) or build the current branch using **Endoscope → Build Quest 3 APK** for an overlay-only test. Confirm **Fit tool / move bracket** with **X**, close it with **Y**, then open **Register manikin → Filter**. Start with One Euro and Lead off. Compare with Raw and Kalman using the same mount.
3. **With a calibrated probe**, use the hybrid workflow below to test the tracked camera and see-through window. Calibration, landmark capture and boundary feedback retain the raw measurements.

[Controller test guide, log capture and synthetic results](docs/controller-tracking.md) · [Paired jitter report](tools/controller_report.py) · [Filter implementation](unity/Assets/Scripts/ScopePoseFilter.cs)

The controller-only overlay test works with the bundled mount and dummy. It does not require the local nasal insert or a depth monitor. Physical tracking accuracy and latency still need headset measurements.

## What's new in `headnew` — December 17, 2026

This branch adds **live depth tracking for a printed P002 head** to the existing controller and base registration workflow. The goal is to keep the virtual nose, CT anatomy and base aligned with the print as the observer changes viewpoint or slowly turns the entire assembly on a level table.

| Feature | How it works |
| --- | --- |
| Hybrid registration | The existing probe workflow fits B1–B3 and checks B4 independently. The new build validates that fit and sends the confirmed pose to the Mac as the starting point for depth tracking. |
| Orientation controls | The head initially faces the viewer. **Face me** turns the nose toward you once about the base center during manual placement. After confirmation, the model stays in world coordinates as you look around. |
| Continuous depth updates | The headset samples environment depth at a requested interval of 200 ms during follow. The Mac estimates translation and yaw, checks visibility and agreement across frames, and sends accepted updates over USB. Unity updates both the patient model and the tracked scope's calibration. |
| Tracking diagnostics | The app logs controller tracking, probe captures, depth frames and accepted updates. **Depth hold** freezes the last accepted pose when updates stop. |
| Optional automatic preview | A separate Mac tool compares two views of a stationary print and proposes a draft only when the fits agree. Ambiguous views can produce no preview. |

**Test status.** An earlier build of the registration app was installed and launched on a Quest 3S. The downloadable controller update passed Unity validation and APK signature checks. Its headset evaluation is pending. The Mac received real depth frames. In a synthetic test, moving the observer around a stationary print produced 0° of estimated rotation, and a simulated 90° turn produced 89.3°. **Physical B4 error, alignment at the nose and tracking accuracy during motion still need a complete headset test.** These are course demo tools. Surface residuals do not establish accuracy at the scope tip.

## Run hybrid registration on Quest

### 1. Prepare the project and hardware

- Use a Quest with environment depth, two tracked controllers, an authorized USB debugging connection and the matching P002 head, nasal insert and base. For the probe workflow, rigidly mount the probe to the right controller and calibrate its tip. For a first visual test, use manual placement.
- For source builds, install **Unity 6000.6.10f1** with Android Build Support, Android SDK & NDK Tools and OpenJDK. With the prebuilt app, point `ADB` at your installed platform-tools executable. The Mac runs the registration algorithm and must remain connected during live tracking.
- From a fresh clone, **restore the two local nasal-insert meshes and their Unity metadata** using the [print asset instructions](docs/quest-alignment-assets.md). The repository tracks the base and both head halves. Building the dedicated APK from source, running the depth monitors and running full mesh tests require `PrintedInsertLeftP002.bytes` and `PrintedInsertRightP002.bytes` under `unity/Assets/Resources/`. The standard desktop simulator runs without those local files.

```bash
git clone --branch headnew https://github.com/workingczx/AR_final.git
cd AR_final
python3.10 -m venv .venv
source .venv/bin/activate
python -m pip install -r tools/requirements-head.txt
export QUEST_PYTHON="$PWD/.venv/bin/python"
export ADB="/Applications/Unity/Hub/Editor/6000.6.10f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb"
"$ADB" devices -l
```

Use the SDK path on your machine. Connect one headset and check that it appears as `device`. Accept the USB debugging prompt in the headset if it says `unauthorized`. Keep this terminal open so both launchers inherit the environment variables.

### 2. Install the dedicated app

If you cloned this branch, install the bundled APK with `"$ADB" install -r builds/VirtualEndoscope-Quest-AutoRegistration.apk`. Skip the build step if you already installed the download above.

To rebuild from source, open [unity/](unity/) in Unity, switch the build target to Android and choose **Endoscope → Build Quest automatic head registration APK**. From the repository root, run

```bash
"$ADB" install -r unity/Builds/VirtualEndoscope-Quest-AutoRegistration.apk
```

Open **Virtual Endoscope Auto Registration** (`org.coursedemo.virtualendoscope.autoreg`) and allow **Spatial Data**. This build is separate from the original simulator and tool-alignment APKs.

### 3. Choose one starting pose

Start [Monitor-Hybrid.command](Monitor-Hybrid.command) from the same terminal with `./Monitor-Hybrid.command`. In the headset, open **Register manikin** and leave **Depth follow** on. The Mac waits in `mode=off` until you confirm an alignment.

| Starting method | Steps |
| --- | --- |
| **Probe landmarks** | Follow **Fit tool** and the pivot check if prompted. Hold the base still. Seat the tip in B1, B2, B3 and finally the raised B4. Press and release the right trigger away from the panel at each point. The left grip undoes the last sample. Press **X** to confirm or **Y** to cancel. |
| **Align by eye** | Hold the right grip to translate and rotate the assembly. Choose **Face me** if the physical nose points toward you. Check the base and nose from two angles, then press **X**. Manual placement provides no independent B4 measurement. |

The probe workflow requires a fit RMS of at most 8 mm, an independent B4 error of at most 12 mm and a nearly level base. If confirmation is unavailable, check the probe, point order and base orientation, then undo and recapture. B4 describes the initial alignment only.

### 4. Check the overlay and troubleshoot

1. Keep the entire print in view for several seconds. Look for **Depth live**. Walk around the stationary head and check the nose and base from both sides.
2. Stand still and turn the entire base slowly by 15–20°. Watch whether the virtual head turns with it. The tracker assumes a tabletop and preserves the initial tilt. Lifting the assembly or turning the head separately can invalidate the fit.
3. If **Depth hold** appears, stop moving, clear obstructions and check USB. Repeat registration after a large jump or a tracking-origin reset. Use **Depth follow** to pause updates. The launcher runs for 30 minutes or until **Ctrl+C**.
4. For a read-only test, run `./Monitor-Hybrid.command --dry-run`. The latest evaluated pose and quality metrics are written to `~/Library/Logs/AR-Sinus-Surgery/<timestamp>/hybrid-update.json`. For headset events, run `"$ADB" logcat -s Unity | grep -E 'AR_HYBRID|AR_AUTO|AR_CAPTURE|AR_TRACK'`.

See the [hybrid registration guide](docs/Hybrid-registration.md) for thresholds and troubleshooting. To try an automatic initial preview instead, stop the hybrid monitor and run [Monitor-Quest.command](Monitor-Quest.command) with `./Monitor-Quest.command` before confirming a pose. Follow the [two-view capture guide](docs/Quest-depth-monitor.md). Run only one monitor at a time.

### Offline verification

With the matching print resources restored and the Python environment active, run the following checks without a headset.

```bash
python -B tools/verify_auto_head_registration.py
python -B tools/verify_tabletop_head.py
python -B tools/verify_hybrid_head.py
```

These checks cover rigid alignment, depth decoding, table rejection, agreement across views, motion, missing observations and rejection of a bad B4 sample. The tested Mac environment used Python 3.10.12, NumPy 1.26.4, SciPy 1.11.2 and Open3D 0.20.0.

## Run the simulator

1. Open [unity](unity/) in **Unity 6000.6.10f1**. The desktop instructions also cover installation and controls.
2. Choose **Endoscope → Start desktop demo**. The scene is [Endoscope.unity](unity/Assets/Endoscope.unity).
3. Move with **W / S**, aim with **A / D / R / F**, and toggle the external window with **T**. The Quest equivalent uses the right stick to advance and the right trigger plus stick to aim. [Full controls](docs/unity-controls.md) · [Unity setup](docs/unity-teammate-guide.md)

For the standard Quest build, install **Android Build Support**, **Android SDK & NDK Tools**, and **OpenJDK** through Unity Hub. Choose **Endoscope → Build Quest 3 APK**. The original simulator packages remain available. [macOS build](https://github.com/workingczx/AR_final/raw/main/builds/VirtualEndoscope-macOS.zip) · [Quest APK](https://github.com/workingczx/AR_final/raw/main/builds/VirtualEndoscope-Quest.apk)

## Fit the tracked tool and printed assembly

| Task | How it works |
| --- | --- |
| Fit the tool | In Quest passthrough, align virtual bracket and shaft models to the mounted dummy. Confirm the right-controller-to-tip pose and check the tip from a second viewpoint and after changing grip. The virtual bracket and dummy can be shown separately. |
| Align the printed assembly | Move and rotate the model to match the physical base by eye or capture three known points with the fitted probe. The landmark workflow reserves B4 as an independent registration check. |
| Build the matching headset app | Restore the local printed-insert resources, then select **Endoscope → Build Quest tool-alignment APK**. The alignment app is separate from the standard simulator. |

[Alignment instructions](docs/tool-alignment.md) · [Required print resources and setup](docs/quest-alignment-assets.md) · [Calibration](docs/calibration.md)

## Verification and remaining checks

- The standard simulator passed 77 Unity Play Mode checks. At a fixed 8.4 mm insertion, the internal image stayed pixel-identical as the external see-through view changed. [Simulator report](docs/verification/v6/playmode-report.json) · [Fixed-pose comparison](docs/verification/v6/v6-fixed-pose.txt)
- The alignment update passed 100 desktop Play Mode checks in Unity 6000.3.28f1 and was built as an Android arm64 APK in that compatibility environment with the matching local print resources. Run the Unity checks from the **Endoscope** menu. The repository remains set to Unity 6000.6.10f1.
- Headset observations confirmed passthrough and manual base placement. Independent B4 error, agreement at the physical tip, fit after regripping, and synchronization during motion still need measurement. Physical boundary feedback is advisory. [Physical verification checklist](docs/physical-demo-checklist.md)

## Repository layout and data

- [unity/](unity/) contains the app and Unity verification tools.
- [tools/](tools/) contains live depth monitors and offline preparation tools. For the preparation tools, install [requirements.txt](tools/requirements.txt) and run `python -B -m unittest discover -s tools/tests -v` for the offline checks.
- [python-demo/](python-demo/) contains the original desktop prototype. [docs/](docs/) contains setup and verification notes.

NasalSeg v2 is by Yichi Zhang and colleagues under CC BY 4.0. The illustrative head adapts the CC0 MakeHuman base mesh. The mount workflow uses project-designed geometry and a separately attributed controller reference. [Dataset](https://doi.org/10.5281/zenodo.13893419) · [Data and attribution](docs/data-and-attribution.md) · [Print asset provenance](docs/quest-alignment-assets.md)
