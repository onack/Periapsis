# Plan 2192: the bolted ring on a Procedural Parts tank's top end is the mod's own end texture

**Status:** done, no code change. Closes the known-bugs entry "Procedural Parts: a bolted ring still drawn on the tank's top end (plan 1782)".

## Problem

From above, a resized procedural tank's top end shows a flat white ring with bolt dots around a grey disc (plan 1782's `resized-tank-top-fixed.png`, not on this machine any more). Plan 1782 hid the stock `ends` and `sides` objects and left the ring unidentified. The known-bugs entry proposed hiding the `ModRender` records one at a time to find the mesh that draws it.

## Finding

The ring is the Procedural Parts end-cap texture itself, mapped on the mod's own cap mesh. No other mesh draws it.

- The mod's end texture is `C:\Users\mariuse\Repos\KSP\KSP-modtest\GameData\ProceduralParts\Parts\ends.dds` (DXT1, 512 x 512). `ProceduralsUnlimited.cfg` (texture set `CustomEnds`, `mesh = ends`, `transformName = ends`) and the `ends` key of the texture sets in `STTextures.cfg` (Default, Tiles, German, Saturn, SegmentedSRB, and others) name this file for the top cap.
- Decoded to PNG for comparison: `C:\Users\mariuse\AppData\Local\Temp\claude\6b4743c8f8b9adeb\e6f9265c-4afd-4e84-89cd-3be212bfd05d\scratchpad\pp-ends.png`. It is a white annulus with bolt dots around a dark centre, and the outer area is concentric rings. That is the ring the picture shows from above.
- The earlier entry's "sixteen bolts" was an estimate. The decoded texture carries twelve bolt dots, and the orchestrator's verdict is that the count in the old entry was not measured. The match rests on the ring, the bolt pattern and the white annulus, not on the count.
- Stock `ends` is hidden by plan 1782, so the ring is not the stock object. The mod's cap uses the end texture as its main texture, which is how the mod draws its own ends.

## Change

None to code. The mod draws its cap as designed. The `known-bugs.md` entry is removed.

## Outcome

- The ring is the mod's end-cap texture, mapped on the cap as the mod intends. It is correct, not a bug.
- A modded editor-part-mods run (`-mods-procparts`, `C:\tmp\w2192-run`) was started and stopped by the coordinator's verdict. It did not produce a top-view picture, and none is needed for this verdict.
- Build: `dotnet build godot/Periapsis.Godot.csproj --no-incremental` in the worktree, 0 warnings, 0 errors.

## Fixes

**Fixes:** the known-bugs entry "Procedural Parts: a bolted ring still drawn on the tank's top end (plan 1782)" is deleted: the ring is the mod's own end texture, not an unidentified mesh.
