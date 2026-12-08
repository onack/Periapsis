# 2181 - The flag patch on a person's backpack shows the agency flag

## Problem

Plan 2166 made the patch on a person's pack (`model01/jetpack01/kbEVA_flagDecals`) follow the pack's bone. Nothing painted it: it kept the prefab's own placeholder texture, not the game's agency flag. The planted flag and the craft's flag decals already show the agency flag.

## Change

- `godot/Scripts/FlagLibrary.cs`: the material part of `PaintDecals` moved into `PaintMeshWith`. New `FlagLibrary.PaintMesh(mesh, url, mirrored)` paints one mesh that no quad name selects, with the same material rules (a copy of the mesh's own material, albedo replaced), and leaves its visibility alone.
- `godot/Scripts/CrewFigureActor.cs`: `PaintPackFlag()` paints the pack's flag patch (`PackFlagDecal`) with `FlagLibrary.Agency`, the flag the planted flag uses. It runs when the pack's patch is hung (`HangPackFollowers`) and at the start of each `Tick`. A repaint happens only when the agency flag's url changes (`_packFlagShown`), so a frame costs one string comparison.
- `docs/plans/known-bugs.md`: the entry for this bug is deleted.

## Outcome

Verification in this run:

- `-harness eva -site orbit` (worktree `C:\tmp\w2181-flag`, Godot double-precision editor from the coordinator's path): `packFlagFollows: ok`. Worst offset spread 0.00 mm (limit 2 mm); the pack moved 21.1 mm in `jp_suspended` and 7.2 mm in `suspended`. The patch placement from plan 2166 is unchanged.
- Picture of the backpack with the flag: **not verified.** The run wrote `eva-orbit.png`, `eva-pack-flight.png` and `eva-end.png`. The pack-flight picture shows the helmet from the front, so the pack and its patch are out of frame. The jetpack close-up (`eva-fig-jetpack.png`, the `PERIAPSIS_EVA_RADIUS=0.9` close shot from behind, bearing 180) was not written in this run: the orbit script did not reach that stage. So whether the flag shows on the pack has not been seen.
- Builds with `--no-incremental`: `Periapsis.sln` 0 errors, 0 warnings. `godot/Periapsis.Godot.csproj` 0 errors, 0 warnings.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1399 passed; Sim 6372 passed, 1 skipped; ModHost.Native 675 passed, 8 skipped, 1 failed: `CameraRasterTests.A_world_snapshot_shared_by_several_pictures_draws_what_a_fresh_scan_draws` ("picture 7 differs from a fresh scan"). That test is in the ModHost camera stubs, which this change does not touch. Run alone, `CameraRasterTests` passes 13 of 13, matching the order dependence plan 1934 records.

**Open:** the close picture of the pack with the flag. It needs a run that reaches the jetpack shot in the orbit script (or a `-site orbit` run with the pack close-up key sequence); the flag's look on the pack (mirroring, UV fit on the patch) is still to check on that picture.

**Fixes:** the known-bugs entry "The flag patch on a person's backpack shows the prefab's own texture, not the agency flag (plan 2166)" is removed.
