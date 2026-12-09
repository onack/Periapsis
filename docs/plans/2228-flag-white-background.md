# 2228 - The agency flag on a craft shows a white background where the picture is transparent

## Problem

The owner (2026-12-09): the agency flag drawn on a craft (flag decals and flag parts) shows a white background where the flag image is transparent. In the original those parts show the part beneath.

Cause, by reading the code: `FlagLibrary.DecalTexture` returned `OverWhite(...)`, the picture blended over opaque white. Plan 388 added that so the planted flag and the pole would read over a white cloth. It also applied to craft decals, which have no such cloth. The decal material is a copy of the quad's own material, which does not cut the transparent pixels out, so the flattened white was what showed.

The install's flags with see-through pixels (measured on the shared copy's `GameData/Squad/Flags`, sampled every fourth pixel): `default` (7621 of 8192 samples not opaque), `retro` (5332), `satellite` (5515), `Sentinel_Flag` (6235), `trees` (5409). The rest, including `rings` and `kerbal2`, are fully opaque, so the bug shows only on a flag such as `default`.

## Change

- `godot/Scripts/FlagLibrary.cs`:
  - `DecalTexture(url)` keeps the alpha (no `OverWhite`).
  - New `WhiteDecalTexture(url)`, cached and cleared by `Rescan`: the picture over opaque white, for the planted flag and the pole only.
  - `PaintDecals(..., overWhite)` and `PaintMeshWith(..., overWhite)`: a decal that is not over white gets `AlphaScissor` with threshold 0.5. A picture over white gets `Transparency.Disabled`, as the cloth was before.
  - `PaintMesh` (the pack's flag patch, plan 2181) takes the cut-out path too.
- `godot/Scripts/FlagFigures.cs` (planted flag) and `godot/Scripts/SpaceCentreNodes.cs` (pole): `overWhite: true`, so they keep the white cloth of plan 388.
- Craft decals (`VesselNodes`, `EditorPartModels`) keep the default, which is cut out.
- `godot/Scripts/Harness/Eva/EvaCheck.cs`: the planted flag's expected texture is `WhiteDecalTexture`.
- `godot/Scripts/Harness/Editor/EditorCheck.Flags.cs`: the craft's flag is `Squad/Flags/default` (the old `kerbal2` has no see-through pixels, so it could not test this). The step checks by numbers: the decal picture has see-through pixels, the white picture has none, and every painted decal mesh's material is `AlphaScissor`.
- `docs/plans/known-bugs.md`: the entry for this bug is deleted.

## Decision for the owner

The planted flag and the pole keep the white cloth, because plan 388 says the original draws them over white and the owner's report is about craft flags. If the owner sees the planted flag or pole differently from the original, the change is `overWhite: true` in those two callers.

The pack's flag patch (plan 2181) also changes: it now cuts out its see-through pixels instead of showing white. No picture of it has been checked.

## Outcome

- Build: `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`, full run in the worktree): Data 1399 passed; Sim 6384 passed, 1 skipped; ModHost.Native 679 passed, 8 skipped. 0 failed.
- `-harness flags` (double-precision editor, `C:/tmp/ksp-modtest-copy`, run folder `C:/tmp/w2228-run1`): all 67 steps ran. The new checks pass: the craft's flag `Squad/Flags/default` has 121690 see-through pixels, the white picture has 0, the decal material is `AlphaScissor` on every painted mesh, and the flight decal (40 parts) carries the flag.
- One check fails and is not caused by this change: the picker lists 37 flags, the check expects 28. The shared copy has mod flag folders (DMagicOrbitalScience, Firespitter, FuelTanksPlus, SCANsat, TriggerTech: 9 images) on top of the stock 27 plus the user flag. The check assumes a stock install.
- Picture: `C:/tmp/w2228-run1/flags-editor-chosen.png`. A 4x crop of the decal, `C:/tmp/w2228-run1/flag-zoom.png`, shows the Kerbal logo on the grey hull with no white box.
- Not verified: the planted flag and pole pictures (kept white on purpose); the pack's flag patch (plan 2181).
