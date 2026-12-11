# Plan 2287 task: KIS portrait visor

Companion to `2287-kis-portrait-visor.md`. Done on branch `2287-kis-portrait-visor`.

1. Read the install's visor material (a throwaway install-backed test, removed before commit): `visor` is the Standard shader in Transparent mode (`_Mode` 3, `_SrcBlend` 1, `_DstBlend` 10, `_ZWrite` 0), `_Color` (1, 1, 1, 1), so the see-through comes from the main texture's alpha.
2. The portrait is drawn by `CameraRaster`, a software rasteriser: it wrote every textured pixel with alpha 255 and wrote depth, so the visor hid the face. Its figure materials are all `KSP/Bumped`.
3. `CameraRaster`: a material in the transparent render queue (3000, `TransparentQueue`) is drawn after the opaque renderers (`OpaqueFirst`), against their depth, without writing depth, and blended over the picture by its alpha (`BlendOver`).
4. `NativeModuleProvider.KerbalFigure.cs`: a figure node whose install material is Standard with `_Mode` 2 or more gets render queue 3000 (`IsTransparentFigureNode`). Nothing else changes.
5. Flight EVA: the Godot head's `CrewFigureLibrary` already sets alpha transparency for the same material (`standardBlended`), so it is checked by picture, not changed unless the picture shows otherwise.
6. Harness runs: `editor-part-mods` with KIS (`kis-wrench-in-backpack.png`), before and after; and an EVA close-up in flight.
