# Plan 2239 task: KIS portrait framing

Companion to `2239-kis-portrait-framing.md`. Done on branch `2239-kis-portrait-framing`.

1. Find the octagon: the drawn list names each renderer's path (`CameraRaster`, `PathOf`); the octagon was `icon/model/probeCoreOcto_v2/...`, the part's editor icon prefab at the origin.
2. Make the icon prefab inactive (`NativeWorld.IconPrefabOf`), as the stock icon asset is.
3. Measure the figure in the part's frame (`FigureFrameDiagnostic`, `PERIAPSIS_CAMERA_DIAG=1`): the head pieces are at y 0.34 to 0.91, the picture spans 0 to 0.7.
4. Centre the figure's head on the camera's centre line (`CentreHeadOnPortrait`, `PortraitCentreHeight` 0.35).
5. Harness runs 1 to 7 (table in the plan). The final picture is `C:/tmp/w2239-run7/out/kis-wrench-in-backpack.png`, checked by eye: the helmet and visor from the front, centred. The editor's part-list icons still render (`partsweep-editor.png`).
6. `known-bugs.md`: the portrait entry rewritten to the open part only (head size); the solved sentences are removed.
7. `owner-test-list.md`: the portrait framing item.
8. Not done: head size (KIS's camera is fixed at 0.35); a SCANsat map check for plan 2237's scaled-space rule.
