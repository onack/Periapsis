# Plan 2205: does the EVA backpack show the agency flag?

**Status:** harness check and one diagnostic on branch `2205-pack-agency-flag` (from `origin/main` dd8c84a5). Uncommitted until the builds and tests below finish.

## Question

Plan 2181 (`92838a27`) paints the flag patch on a person's pack (`model01/jetpack01/kbEVA_flagDecals`) with the agency flag. Plan 2204 saw a patch on a pack but could not tell which texture it carried. Is the patch showing the chosen agency flag, or the prefab's placeholder?

## Verdict

**Verified: the patch shows the agency flag.** The fix holds; no code change to the painting was needed.

Evidence, two runs with different agency flags, plus a before run with the painting switched off:

| Run | Agency flag (`PERIAPSIS_AGENCY_FLAG`) | Patch picture vs agency flag | Patch vs prefab placeholder | Picture |
|---|---|---|---|---|
| default | `Squad/Flags/default` (game default) | same object and same pixels (`BEB6237DCF70D8AD 512x256 Rgba8`) | differs | `C:\tmp\w2205-run-default\crop-pack.png` |
| bullseye | `Squad/Flags/bullseye` | same object and same pixels (`26F25EE10E2185A2 512x256 Rgba8`) | differs | `C:\tmp\w2205-run-bullseye\crop-pack.png` |
| before (`PERIAPSIS_PACK_FLAG_PAINT=off`) | default | no painted material; the prefab's own picture (`CA6B026C2582E543 256x160 Dxt1`) | (is the placeholder) | `C:\tmp\w2205-run-before\crop-pack.png` |

- In the default run the patch shows the game's KSP logo lettering (the default flag). In the bullseye run the same patch shows a bullseye emblem and no lettering. The two pictures differ, and each matches the flag that was chosen.
- Without the painting the patch is a plain dark panel: the prefab's placeholder picture, not a flag.
- The crops are 3x nearest-neighbour enlargements of the 240 x 160 px area at (560, 400) of the full `eva-fig-jetpack.png` (1152 x 648). Source pictures: `C:\tmp\w2205-run-default\eva-fig-jetpack.png`, `C:\tmp\w2205-run-bullseye\eva-fig-jetpack.png`, `C:\tmp\w2205-run-before\eva-fig-jetpack.png`.

### Run command (each)

`godot.windows.editor.double.x86_64.llvm.mono.console.exe --path C:/tmp/w2205-flag/godot --max-fps 30 --audio-driver Dummy --log-file <out>/godot.log -- -harness eva -site orbit -sun-elevation 70 -install "<stock install>" -saves <temp> -content-settings <temp> -game-settings <temp> -out <out>`, with `PERIAPSIS_EVA_CLOSE=1 PERIAPSIS_EVA_RADIUS=0.9 PERIAPSIS_EVA_BEARING=90`; the bullseye run adds `PERIAPSIS_AGENCY_FLAG=Squad/Flags/bullseye`; the before run adds `PERIAPSIS_PACK_FLAG_PAINT=off`.

The sun was set to 70 degrees for the pictures (house rule). The HUD is on in these shots and it covers part of the figure; the pack is at the right of the helmet.

## What changed

- `godot/Scripts/Harness/Eva/EvaCheck.PackFlagTexture.cs` (new): step `packFlagTexture`, run from `PackFlagReport`. It reports the pack patch's albedo against the agency flag's own cached texture (reference equality) and by a SHA-256 of the pixels, and against the prefab's placeholder (the mesh's own surface material). The step passes when the patch is a standard material, its pixels equal the agency flag's, and they differ from the placeholder. The JSON carries `agencyFlagUrl`, the three picture hashes, sizes and formats.
- `godot/Scripts/CrewFigureActor.cs`: `PaintPackFlag` returns early when `PERIAPSIS_PACK_FLAG_PAINT=off`. A diagnostic only, for the before picture; unset it paints as before.
- `godot/Scripts/Harness/Eva/EvaCheck.PackFlag.cs`: calls the new step first in `PackFlagReport`.

The painting code (`FlagLibrary.PaintMesh`, `PaintPackFlag`) is unchanged from plan 2181.

## Other results in these runs

- `packFlagFollows` (plan 2166) is at its travel threshold and fails by a hair: `mostPackTravelMm` 19.9, 20.5 and 19.8 in the three runs against a minimum of 20 mm. The offset spread is 0.00 mm in all three (limit 2 mm). That is the pack's travel in the orbit script, not the patch following the pack. Not changed here; the limit or the script's jetpack time needs a look in a plan of its own.
- The step `packFlagTexture` passes in all three runs (the before run correctly fails its own equality check, which it reports as `albedoIsAgencyFlagObject: false`; the step is written so that it fails in that case, so the before run's `pass` is false).

## Builds and tests

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (after the last edit).
- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1399 passed; ModHost.Native 679 passed, 8 skipped; Sim 6382 passed, 1 skipped, 1 failed: `SolarPanelShadeTests.One_measurement_on_a_600_part_craft_costs_well_under_a_millisecond_per_cast_set` (a timing assertion; the measured box pass was over 3 s). It failed again when run alone (`--filter SolarPanelShadeTests`, 21 of 22 passed). This branch changes no `sim/` or `data/` file, and the machine was loaded by other agents' builds (about 25 `dotnet` processes at the time). Not checked against `origin/main`; it is a timing test in code this branch does not touch.

## Open

- The orbit script's jetpack travel sits on its 20 mm threshold (above).
- The paint-off variable is a diagnostic. It may be removed once the before picture is no longer needed.
