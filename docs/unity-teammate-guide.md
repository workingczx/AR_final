# Open and test the Unity demo

## Project and version

Open the repository's `unity/` folder in Unity Hub with **6000.6.10f1**. Its scene is **Assets/Endoscope.unity**. The scene GUID and Editor Build Settings already agree. There is no SampleScene dependency.

Keep [ProjectVersion.txt](../unity/ProjectSettings/ProjectVersion.txt), [manifest.json](../unity/Packages/manifest.json), [packages-lock.json](../unity/Packages/packages-lock.json), ProjectSettings and asset .meta files together. Do not copy Library, Temp, Logs or UserSettings between machines.

The canonical package set resolves Meta OpenXR 2.6.1, OpenXR 1.18.0, XR Management 4.7.0 and AR Foundation 6.6.2. Unity-builtin package versions can resolve differently from requested minimums; preserve the checked-in lockfile. PNG verification adds only Unity's image-conversion module.

Canonical import/Play/build acceptance is pending because the exact Editor download timed out. The required version remains pinned; do not substitute the compatibility setup silently.

The local 6000.3.28f1 / Meta 2.4 / AR Foundation 6.4 compatibility project uses local cache paths and different serialized XR state. It is not portable and is not included. Passing tests there does not certify the canonical version. The user confirmed the compatibility demo's manual controls on 2026-11-29. Current evidence and remaining startup warnings are in [integration-review.md](integration-review.md).

## First launch

1. Add `unity/` to Hub and open with the required version.
2. Wait for package resolution/compilation. Do not accept an automatic editor downgrade.
3. Choose **Endoscope > Open demo scene**. This opens Endoscope.unity directly and asks before discarding any modified scene.
4. Press Play and click the **Game** tab. **Endoscope > Start desktop demo** performs these steps too.
5. Enlarge the Game panel or use Maximize On Play. At 1152 x 720 or larger, both panels and the status/control rows should be readable.
6. The starting mode is SIMULATION. The external window starts on; internal see-through starts off. Missing physical calibration is an expected status for desktop simulation.

If a previous editor session complains about SampleScene, use the Open demo scene menu or double-click Endoscope.unity in the Project panel. Do not create an empty replacement scene and treat that as the demonstration.

## Walkthrough

| Action | Expected result |
| --- | --- |
| Observe initial view | External anatomy left; rendered internal camera right; clear simulation label |
| Hold W briefly, then S | Scope advances/withdraws; both views follow the same accepted pose |
| A/D and R/F | Aim changes when permitted; blocked motion preserves the previous pose |
| T | Only the external anatomy window changes |
| V | Only the internal see-through state changes |
| + / - | External window opacity changes; internal view setting stays independent |
| M | Baseline switches to a controlled geometric modification; red is a supplied example |
| Space | Scope resets while independent view choices remain |
| P without measured calibration | Physical mode refuses activation and reports the missing/synthetic calibration |

Do not present these controls as Quest-tested. Quest input and stereoscopic/passthrough rendering require hardware testing.

## Repeatable Play-mode checks

Choose **Endoscope > Run desktop Play-mode checks** while not already playing. It opens the actual scene, enters Play mode, sends Input System keyboard events through the running Update loop and checks movement, aiming, reset, model selection, opacity, independent view flags and camera/marker synchronization. It exits Play mode and writes `unity/Builds/Review/playmode-report.json`.

This is automated Play-mode behavior testing. Inspect the Game view separately for readability, clipping, display artifacts and comfortable layout. Record runtime/Editor errors separately even when the behavior assertions pass.

For a batch run, use the installed Editor executable with:
```text
-batchmode -projectPath <absolute-path-to-unity> -executeMethod EndoscopeDesktopReview.RunChecks -logFile <local-log-path>
```
Do not add `-quit`; the checker exits after Play mode completes. Do not use `-nographics` for visual inspection.

## Builds and hardware

Use the Endoscope build menus for a fresh build. The older root `builds/` artifacts are not this integration. Windows compatibility startup previously produced XR serialization/missing-script errors; a compiled build is not a verified runnable release. The compatibility Editor also logs missing-script warnings and a SearchDatabase startup exception. Automated behavior assertions passed, but these errors are unresolved and must not be ignored for final teammate acceptance.

Before Quest deployment, install the matching Editor's Android modules. Headset installation, passthrough, stereo, controller tracking/haptics, latency and real registration are pending. Physical tests also require a measured scope and matching printed model.
