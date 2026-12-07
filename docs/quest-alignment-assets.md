# Printed assembly resources for Quest alignment

The standard Unity simulator and the standard Quest build use the bundled demo case. The separate **Build Quest tool-alignment APK** menu expects the exact virtual geometry of the printed assembly. The matching nasal-insert meshes and their Unity metadata are supplied locally.

## Install the matching insert locally

1. Apply the reviewed public alignment source changes and open the repository root.
2. Obtain `02-printed-nasal-insert-local-only.patch` from the team's matching local print handoff. Apply it to the working tree without staging it.

   ```text
   git apply --check <path-to-local-only-patch>
   git apply <path-to-local-only-patch>
   ```

3. Confirm these four files exist under `unity/Assets/Resources/`.

   | Local file | Purpose |
   | --- | --- |
   | `PrintedInsertLeftP002.bytes` and `PrintedInsertLeftP002.bytes.meta` | Left half of the nasal insert and Unity import identity |
   | `PrintedInsertRightP002.bytes` and `PrintedInsertRightP002.bytes.meta` | Right half of the nasal insert and Unity import identity |

   These resources are ignored in Git. The headset app build validates the known geometry and uses all five print meshes together. The Android package can then be built using the [alignment guide](tool-alignment.md).

### Regenerate if you have the reviewed print package

The [print exporter](../unity/Tools/export_printed_assembly.py) reads the project's December 1 head and base print package. Use its `Print-Package` folder with its unchanged `combined-handoff.json` and the five expected binary STL paths. The [export record](../unity/Tools/printed-assembly-export.json) lists those paths and their expected source and Unity resource checksums. From the repository root, run:

```text
python unity/Tools/export_printed_assembly.py <print-package-folder> <path-to-combined-handoff.json>
```

The exporter verifies the matching source hashes, converts assembly millimetres to model-local Unity metres, and corrects triangle winding for the coordinate conversion. The local patch supplies the original Unity metadata if exact asset identity is needed. A CT volume or segmentation file is unnecessary for this export.

## Asset provenance

The team designed the base, mount and printed dummy geometry. The generic printable shell adapts the MakeHuman CC0 base mesh. The two inserts derive from P002 of NasalSeg v2 by Yichi Zhang and colleagues. The selected segmentation geometry was reconstructed, cropped and split into printable halves. [NasalSeg v2](https://zenodo.org/records/13893419) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

The mount and 9 mm dummy handle meshes share the dummy tip as their origin. The controller body is an external mechanical reference and is absent from the generated tool mesh. [Mount design and reference notice](https://github.com/workingczx/AR_final/tree/hardware/quest3-right-controller-mount/hardware/quest3-right-controller-mount) · [Tool CAD exporter](../unity/Tools/export_alignment_tool.py)
