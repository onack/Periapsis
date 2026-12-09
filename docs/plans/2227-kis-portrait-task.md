# Plan 2227 task: KIS person window mass and portrait

Plan: `docs/plans/2227-kis-portrait.md`.

## Files

- `modhost/Runtime/NativeModuleProvider.KisFlight.cs`: `KerbalEvaMassTonnes`, `PartMassTonnes`.
- `modhost/Runtime/NativeWorld.cs`: the two stand-in mass assignments use `PartMassTonnes`.
- `modhost/Tests/KerbalStandInTests.cs`: one new fact (no corpus).
- `docs/plans/known-bugs.md`: the KIS entry loses its mass sentence; an open harness item is added.
- `docs/plans/2227-kis-portrait.md`, this file.

## Checks

- Build `godot/Periapsis.Godot.csproj` and `Periapsis.sln`, 0 warnings.
- Quick tier, whole solution.
- Harness `-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -sun-elevation 70` against `C:/tmp/ksp-modtest-copy`: the window's picture (`kis-wrench-in-backpack.png`) shows `Mass: 94.0 kg`. The run's drop step fails (open, see the plan).

## Not in this task

- The portrait's camera pose (open, see the plan).
- The drop step's failure (open, see the plan).
