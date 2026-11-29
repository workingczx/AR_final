# Earlier research and implementations

The current deliverable is the Quest AR/printed-model interaction demonstration. The earlier CT/video surgical-completeness workflow remains background work; it is not presented as a working part of the physical demo.

| Original branch | Inspected revision | Relevant history | Integration decision |
| --- | --- | --- | --- |
| main and Demo | 509c860 | CT reference, video/depth/pose handoffs, P04 tracking experiments | Keep in original history; no P04 video/depth/dataset copy |
| feature/quest3-virtual-endoscope-demo | 736c389 plus preserved local work | Synthetic voxel-motion prototype, case packages, Unity/URP and Android experiments | Reuse offline validator/reference/tests; keep current Unity runtime and controls |
| module3 | 70e7f2c | Baseline TSDF, rendered depth, gated change detection and synthetic phantom tests | Preserve teammate's branch; do not modify or import into the primary AR app |

[Original repository](https://github.com/Lonwfch/AR-Sinus-Surgery) is private. Its module3 branch has two commits after an earlier common ancestor and does not include the later main-branch Module 2 commit. A blind merge would mix scopes and conflicting implementations.

The retained [python-demo](../python-demo/) in AR_final is the teammate's earlier P002 prototype/preparation workflow. Its optional P04 path references [An Endoscopic Chisel](https://github.com/janemilym/ct-update). Those experimental resources are distinct from the current Quest runtime.

The original local main checkout has small pending edits in quick_demo.py and the P04 handoff manifest. They were backed up and left untouched; they are unrelated to the current demonstration and were not imported.

No private navigation_system implementation, email export, server credentials, real endoscopic frames, or raw clinical data are included.
