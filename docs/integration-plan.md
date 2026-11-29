# Repository consolidation plan

Goal: prepare a local, reviewable consolidation in AR_final for the CT-derived Quest 3 physical-model demonstration. The user's 2026-11-29 request is the authority for this work.

## Initial review boundaries
- Local branch: feature/consolidate-quest3-demo, from AR_final/demo at 2b84bbe7306cf66277519ea45aba581bbd21d9eb.
- No commit, push, merge, branch deletion, or edits to the existing source checkouts.
- Keep the destination Unity 6000.6.10f1 / Meta OpenXR 2.6.1 configuration and asset GUIDs. Compatibility testing on 6000.3.28f1 does not validate that canonical configuration.
- Carry over source/tests/documentation only; no new patient-derived assets, credentials, generated caches, APKs or archives.
- Preserve inherited demo assets and teammate implementation. Inventory them separately for review.
- Earlier CT/video/TSDF work is historical background.

## Implementation
1. Inventory both remotes and all relevant local sources; back up pending files with checksums. Preserve main, Demo, module3 and original Quest branches.
2. Bring the local physical-demo source and 34 offline tests into the destination worktree, retaining independent views, calibration, printing and hardware caveats.
3. Reuse the original Python case generator, structural validator and voxel reference tests under tools/case_support. Keep one Unity application; do not import the old URP project, scene, XR settings, controller mapping or its older APKs.
4. Adapt the original controller input-validation principle to ScopeMotion with regression tests. Preserve AR_final's right-controller controls and motion parameters.
5. Rewrite README and focused integration/provenance documents. Record retained/deferred work, model sizes and licensing questions. Validate relative links, metadata, no unwanted files, and preserved source hashes.
6. Run the Python suite in an isolated environment, Unity regression/render checks where available, and a fresh independent review. Report exact limits and proposed commits/PR target.

## Review focus
- Non-finite controller input must never corrupt the accepted pose or synchronized views.
- Case-package v1 uses right-handed millimeters; current Unity asset uses left-handed metres. No automatic interoperability is claimed.
- Private-origin code and public destination: record provenance; do not invent an open-source license.
- The printed candidate failed the conservative route clearance check; do not label it print-ready.
- Simulated camera renders, old binaries, synthetic calibration and untested Quest behavior must remain distinguishable.

## Decisions needing review
Keep the existing binary geometry loader for this integration. A future adapter for the general case-package format is an explicit follow-up, rather than replacing the working runtime with the older project.
Keep the canonical Unity/package setup. Standardizing the entire project on a different editor/render pipeline needs a separate decision after exact-version build validation.


## Added teammate verification requirement
Enter actual Unity Play mode, check real controls and both views, inspect UI readability, document the correct scene and distinguish compatibility/canonical/editor/standalone/headset results. Add a PR only after explicit approval; never merge without approval.

## Publication approval — 2026-11-29

The user confirmed that all desktop controls worked in the isolated Unity 6000.3.28f1 compatibility demo and approved the four proposed commits, a push of feature/consolidate-quest3-demo to AR_final, and a PR against demo. Do not merge the PR. Canonical Unity and hardware limitations remain as recorded in the integration review.
