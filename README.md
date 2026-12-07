# Virtual Endoscope with See-through AR Visualization

A Unity prototype for navigating a virtual rigid endoscope through a CT-derived nasal passage. The external navigation view shows the scope and surrounding anatomy. The tip camera renders a virtual endoscopic view from the same accepted pose. In simulation, the app checks the tip and shaft along the requested path before accepting movement.

The bundled NasalSeg P002 case uses an illustrative outer head shell. The modified case includes a controlled surface deformation for reviewing the difference overlay. The independently adjustable external see-through view shows how the scope relates to nearby anatomy.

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
- [tools/](tools/) contains offline tools. Install [requirements.txt](tools/requirements.txt) and run `python -B -m unittest discover -s tools/tests -v` for the offline checks.
- [python-demo/](python-demo/) contains the original desktop prototype. [docs/](docs/) contains setup and verification notes.

NasalSeg v2 is by Yichi Zhang and colleagues under CC BY 4.0. The illustrative head adapts the CC0 MakeHuman base mesh. The mount workflow uses project-designed geometry and a separately attributed controller reference. [Dataset](https://doi.org/10.5281/zenodo.13893419) · [Data and attribution](docs/data-and-attribution.md) · [Print asset provenance](docs/quest-alignment-assets.md)
