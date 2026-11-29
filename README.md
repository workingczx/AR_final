# Quest 3 sinus anatomy demonstration

A course AR prototype combining CT/segmentation-derived sinus anatomy, a matching 3D-printed insert, endoscope interaction, and synchronized external anatomy and scope-camera views.

The desktop simulation uses NasalSeg P002 geometry and a virtual rigid endoscope. The physical mode is designed for a registered printed model and a controller attached to a rigid tool. The internal view currently renders the 3D anatomy; live endoscope video is not connected. Red geometry is a deliberately introduced example change, not a detected surgical result. Earlier surgical-completeness work is [background research](docs/background-work.md).

This integration is on **feature/consolidate-quest3-demo**, based on **AR_final/demo**. Publication as a PR targeting **demo** was approved on 2026-11-29; merging requires separate approval. See the [integration review](docs/integration-review.md).

## Open the Unity demo

Use **Unity 6000.6.10f1**, as recorded in [ProjectVersion.txt](unity/ProjectSettings/ProjectVersion.txt). The separate 6000.3.28f1 project is a compatibility check, not a replacement for this configuration. Exact-version import/Play/build acceptance is **pending** after an interrupted Editor download; see the [verification limits](docs/integration-review.md).

1. Install that Editor in Unity Hub. Android Build Support, SDK/NDK and OpenJDK are needed for a Quest build; desktop Editor testing does not need a headset.
2. In Hub, add the repository's **unity** folder, not the repository root or the old Quest3Demo project.
3. Let packages import. Open [Assets/Endoscope.unity](unity/Assets/Endoscope.unity), or choose **Endoscope > Open demo scene**.
4. Press Play, then click the Game view. Alternatively, use **Endoscope > Start desktop demo**.
5. Start with a Game view of at least 1152 x 720. Expect an external anatomy view on the left, a virtual tip-camera view on the right, and controls/status below.
6. Follow the [teammate walkthrough](docs/unity-teammate-guide.md). SampleScene is not used or required.

| Action | Desktop | Quest mapping in source; hardware test pending |
| --- | --- | --- |
| Insert / withdraw | W / S | Right stick up / down |
| Aim | A / D / R / F | Hold right trigger and move right stick |
| Baseline / controlled change | M | Right A |
| Reset simulated scope | Space | Right B |
| External anatomy window | T | Left grip |
| Internal see-through | V | Left X |
| External window opacity | + / - | Left stick up / down |
| Physical mode | P | Hold left Y, press left grip |
| Reload calibration | C | Hold left Y, press right B |

Physical mode requires measured, current-session calibration. Synthetic calibration cannot activate it. See [controls](docs/unity-controls.md) and [calibration](docs/calibration.md).

## Implemented behavior and limits

| Component | Implemented | Still needs validation or implementation |
| --- | --- | --- |
| Anatomy and simulation | P002 geometry, controlled modification, insertion/withdrawal/aiming with rejected-move preservation | Anatomy/route review for the chosen real instrument |
| Two views | Tip-following external window and internal camera; separate see-through switches | Headset stereo, passthrough compositing, readability and performance |
| Physical workflow | Registration loading, measured tracker-to-tip composition, tracking-loss/recenter handling, advisory boundary feedback | Landmark acquisition, actual measurements, attachment rigidity and Quest testing |
| Offline tools | Rigid registration, pivot-position fit, print preparation, case-package checks | Real camera orientation and instrument dimensions; physical fit/error measurements |
| Printing | Two regional STL halves can be generated with registration landmarks | Candidate fails the conservative route-clearance check; not print-ready |
| Software verification | Python tests, Unity logic checks, repeatable actual Play-mode input checks | See the dated [verification results](docs/integration-review.md); do not infer hardware success |

The supplied anatomy is a cropped regional model, not a complete head. Its local print candidate is 48 x 40 x 48 mm. A conservative 0.8 mm-radius probe check fails near the route end. Review geometry, wall thickness and the real scope before printing.

In physical mode, the display follows the measured tool even outside the modeled region. It cannot physically prevent insertion. Haptics are advisory and are suppressed outside modeled coverage. The external cutaway displays the registered model over the opaque manikin; it does not reveal the object's actual interior.

## Software checks

From the repository root, use Python 3.10-3.12 in an isolated environment. Check your selected Python version first. Keep environments and Unity caches on local storage when the checkout is Drive-backed.

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r tools/requirements.txt
.\.venv\Scripts\python.exe -B -m unittest discover -s tools/tests -v
.\.venv\Scripts\python.exe -B -m tools.case_package_cli generate --output demo_output/synthetic-review
.\.venv\Scripts\python.exe -B -m tools.case_package_cli validate demo_output/synthetic-review
```

On macOS/Linux, use `.venv/bin/python`. Generate into a new directory; the case tool refuses to overwrite an existing package. The case-package utility is an offline validator/reference implementation imported from the original project. It is **not wired into the current Unity binary-geometry loader**; see [the format boundary](docs/case-package.md).

Unity menus:

- **Endoscope > Validate P002 motion**
- **Endoscope > Validate physical workflow**
- **Endoscope > Run desktop Play-mode checks** (enters the actual scene and injects keyboard events)
- **Endoscope > Build Windows app / Build Mac app / Build Quest 3 APK**

New reports/builds go under ignored `unity/Builds/`. A successful compile or automated input check does not certify a clean standalone startup or Quest behavior. Existing archives/APK under `builds/` belong to the older base and do not contain this integration.

## Folder structure

| Folder | Purpose |
| --- | --- |
| [unity](unity/) | The single current Unity application, scene, shaders, metadata and project settings |
| [tools](tools/) | Offline calibration and print-preparation tools |
| [tools/case_support](tools/case_support/) | Reused synthetic package validation and voxel-motion reference |
| [tools/tests](tools/tests/) | Calibration, print geometry, case integrity and motion regressions |
| [examples](examples/) | Explicitly synthetic calibration input/output |
| [docs](docs/) | Setup, interaction, physical tests, provenance and integration decisions |
| [python-demo](python-demo/) | Retained earlier P002 desktop prototype and source preparation |

## Data, attribution and publication

No new patient scans, segmentation volumes, derived patient models, third-party navigation code, calibration measurements or credentials are added by this integration. Existing public P002-derived assets are inherited unchanged from the destination base and listed in the [asset/provenance review](docs/data-and-attribution.md). Generated print files and new screenshots/builds remain local.

NasalSeg v2 is by Yichi Zhang and colleagues, [Zenodo DOI 10.5281/zenodo.13893419](https://doi.org/10.5281/zenodo.13893419), under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The P002 transformations and controlled modifications are documented in the source manifests. Attribution does not establish clinical suitability.

Project code was consolidated from this repository, the original AR-Sinus-Surgery repository, and preserved local work. No top-level code license was found in either repository; this integration does not invent or change a license. Review the [source inventory](docs/integration-provenance.json) before publication.

Quest 3, the physical endoscope, printing and real registration remain separate acceptance tasks in the [physical checklist](docs/physical-demo-checklist.md).
