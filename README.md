# Virtual Endoscope with See-through AR Visualization

This course prototype pairs an external AR navigation view with a live render from a virtual rigid endoscope. The external view shows the scope and nearby CT-derived nasal anatomy. The tip camera renders the same accepted scope pose in a separate monitor. In simulation, requested motion is accepted only after swept tip and shaft checks. The app runs as a Mac desktop demo and builds for Meta Quest 3.

The bundled case uses NasalSeg P002. The head shell is an illustrative, unregistered model around the cropped CT. The red annotation marks a known synthetic surface deformation. Physical mode supports a registered phantom workflow with a tracked rigid tool. The prototype currently uses a virtual video feed. Quest runtime, physical registration accuracy, and clinical use remain outside the verified scope.

## Run the demo

- **macOS:** Download and unzip the [V6 Mac build](https://github.com/workingczx/AR_final/raw/main/builds/VirtualEndoscope-macOS.zip), then open **Virtual Endoscope.app**.
- **Quest 3:** Download the [V6 Quest APK](https://github.com/workingczx/AR_final/raw/main/builds/VirtualEndoscope-Quest.apk) and install it on a developer-enabled headset. This APK was built and its signature verified. On-device behavior remains to be checked.
- **Unity Editor:** Use **Unity 6000.6.10f1**. Add the repository's [unity](unity/) folder in Unity Hub, import packages, and choose **Endoscope → Start desktop demo**. The scene is [Assets/Endoscope.unity](unity/Assets/Endoscope.unity). Use a Game view of at least 1152 × 720. To rebuild for Quest, install Android Build Support, Android SDK & NDK Tools, and OpenJDK in Unity Hub, then choose **Endoscope → Build Quest 3 APK**.

| Action | Desktop | Quest mapping in source |
| --- | --- | --- |
| Insert / withdraw | W / S | Right stick up / down |
| Aim | A / D / R / F | Right trigger + right stick |
| Toggle original / modified case | M | Right A |
| Reset simulated scope | Space | Right B |
| Toggle external window | T | Left grip |
| Toggle internal see-through | V | Left X |
| Adjust window opacity | + / − | Left stick up / down |

On desktop, use the mouse for controls, right-drag to orbit the model, and scroll to zoom. **F11** enlarges the tip monitor, **Esc** returns, **Tab** opens Review tools, and **F12** saves a frame. On Quest, the source maps panel input to the right controller ray and trigger. See [full controls](docs/unity-controls.md), [team setup](docs/unity-teammate-guide.md), and [physical calibration](docs/calibration.md).

## What changed on November 30, 2026

The comparison point is the checkout used to start the work, [`feature/consolidate-quest3-demo` at `5620a09`](https://github.com/workingczx/AR_final/tree/5620a09470543945e80f94a073b3c565194f486a). It already provided swept collision checks, the synchronized virtual tip feed, separate anatomy and internal views, physical tracking and registration scaffolding, and offline calibration and printing tools.

| Area | New since that checkout |
| --- | --- |
| Navigation UI | Side-by-side external and tip views with **Demo** and **Research** layouts, an enlarged monitor, current mode and model labels, separate motion and clearance feedback, and a draggable and repositionable Quest panel with controller-ray interaction. |
| CT and session review | Sagittal, coronal, and axial P002 previews with segmentation highlighting, jump-to-tip and slice-offset readouts, tip trail and anatomy labels, CSV session recording, and PNG capture. |
| Camera evaluation | Rectangular and circular monitor formats, adjustable virtual field of view and illumination, a center reticle, and distinct labels for virtual, manual, or measured FOV sources. |
| Layered anatomy | Display-only smoothing, a CT-derived high-density layer, and an illustrative MakeHuman head shell in the same view as the P002 airway. Skin, bone, airway, and procedural virtual mucosa use separate visual treatments. |
| V6 local and global X-Ray | A true tip-centered spherical ROI plus an optional view-direction cutaway that clears foreground shell and bone locally. Global X-Ray uses a pale shell rim, ivory density layer, and muted cyan airway. The desktop Research layout now uses the main scene for head context. |
| V6 difference overlay | The endoscopic image shows the known synthetic surface deformation as a 19% translucent fill and outline with depth occlusion. The external ROI radius no longer clips the internal overlay. Original and modified anatomy can be compared at the same accepted pose with the overlay off or on. |

## V6 screenshots and demo video

[![Play the V6 demo video](docs/media/v6/v6-local.png)](docs/media/v6/demo.mp4)

[Open or download `demo.mp4`](docs/media/v6/demo.mp4). The video compares the three exterior modes and the difference overlay at the same pose, then shows 16.8 mm of collision-checked insertion with a fixed lens orientation.

| Opaque | Local X-Ray with spherical ROI | Local X-Ray with view cutaway | Global X-Ray |
| --- | --- | --- | --- |
| ![Opaque](docs/media/v6/v6-opaque.png) | ![Local spherical ROI only](docs/media/v6/v6-local-roi-only.png) | ![Local view cutaway](docs/media/v6/v6-local.png) | ![Global X-Ray](docs/media/v6/v6-global.png) |

| Original CT | Modified CT with overlay off | Research view | Local cutaway at 20 mm |
| --- | --- | --- | --- |
| ![Original CT](docs/media/v6/v6-original.png) | ![Modified CT, overlay off](docs/media/v6/v6-modified-overlay-off.png) | ![Research view](docs/media/v6/v6-research.png) | ![Local cutaway, 20 mm](docs/media/v6/v6-local-20mm.png) |

## Verification and limits

- **Desktop:** [77 Play Mode assertions passed](docs/verification/v6/playmode-report.json) in Unity 6000.6.10f1. At 8.4 mm of accepted insertion, exterior mode, cutaway, and ROI radius changed the external image while the internal image remained pixel-identical. See the [fixed-pose comparison](docs/verification/v6/v6-fixed-pose.txt).
- **Overlay:** The red annotation was visible on the modified case and absent behind a simulated opaque occluder, with the overlay off, on Original CT, and out of view. See the [occlusion check](docs/verification/v6/v6-depth-occlusion.txt).
- **Builds and hardware:** Mac and Quest packages were built and signature-checked. Quest stereo, passthrough, controller behavior, and frame timing require headset validation. Physical use also requires independent registration and tool measurements. See the [physical checklist](docs/physical-demo-checklist.md).

The repo contains the Unity project in [unity/](unity/), the earlier desktop prototype in [python-demo/](python-demo/), offline tools in [tools/](tools/), and setup and data documentation in [docs/](docs/). To run the offline Python checks with Python 3.10–3.12, install [tools/requirements.txt](tools/requirements.txt) in a virtual environment and run `python -B -m unittest discover -s tools/tests -v` from the repository root. For Unity checks, use the **Endoscope** menu.

## Data and attribution

NasalSeg v2 is by Yichi Zhang and colleagues under **CC BY 4.0**. The original P002 collision geometry and patient coordinate frame are retained. V4–V6 add display assets derived from the existing data and an illustrative shell derived from the CC0 MakeHuman base mesh. For sources and transforms, see the [dataset](https://doi.org/10.5281/zenodo.13893419), [data attribution](docs/data-and-attribution.md), [display geometry measurements](docs/p002-visual-report.json), and [shell placement report](docs/p002-head-shell-report.json).
