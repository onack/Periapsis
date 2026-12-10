# Plan 2246 task: the KIS container in reach of the kerbal outside

Plan: `docs/plans/2246-kis-eva-reach.md`.

## Files

- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`:
  - the sweep's ring, under `-mods-kis-gui`: the ring's copy of the EVA pod (`KisEvaPod`) is not placed (its slot stays empty); the EVA pod goes 45 degrees round from the container and is turned 180 degrees about Y;
  - the GUI flow: `eva layout` (hatch to container, the pod's and container's assembly poses, the centre of mass, read before Go EVA), `eva distances at Go EVA` (the person to the hatch and to the container, at the same instant as the placement), and the screenshot `kis-container-window-eva.png`.
- `docs/plans/known-bugs.md`: the open KIS entry loses the solved harness mechanism and the 7.6 m figure; the owner's reach question and the bisect item stay.
- `docs/plans/owner-test-list.md`: the plan 2232/2243 item notes the harness now puts the kerbal 1.4 m from the container.
- `docs/plans/2246-kis-eva-reach.md` and this file.

## Check

- Harness, the reproduction and the fix: `-harness editor-part-mods -install C:/tmp/ksp-modtest-copy -mods KIS -mods-part-sweep 1 -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -mods-kis-gui -sun-elevation 70`, `PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_QUALITY=0`, `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, temporary `-saves`, `-content-settings`, `-game-settings`. Run r6 (`C:\tmp\w2246-run\r6\out\harness-editor-part-mods.json`): person to hatch 0.13 m, person to container centre 3.20 m, KIS squared distance 1.957 (limit 9), 41 container slot candidates, `"passed": true`. Screenshot `C:\tmp\w2246-run\r6\out\kis-container-window-eva.png`.
- Build: `dotnet build godot/Periapsis.Godot.csproj`, 0 warnings, 0 errors.
- Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` (recorded in the hand-back).
- Not a committed test: the layout is a harness flow, and the reach rule is KIS's own code.
