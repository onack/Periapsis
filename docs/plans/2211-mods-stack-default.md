# Plan 2211: `-mods-stack` with its default part failed on `origin/main`

**Status:** fixed on branch `2211-mods-stack-default` (from `origin/main`), committed on that branch only. Not pushed.

## Problem

`-harness editor-part-mods -mods FuelTanksPlus -mods-stack` with no value (the default five-part FuelTanksPlus stack) failed on `origin/main`. `-mods-stack TPcone1m1` was reported to work. The reported symptom was an index out of range at `stack[1]` (plan 2203's notes name step 1949).

## Cause

A harness fixture bug, not an attach bug. The stack placed correctly (six parts snapped, each under the one above), but the launch was refused:

    Cannot launch: nobody is aboard and the craft has no probe core, so nothing could control it.

That is the editor's crew rule (plan 832, `EditorCrewAssignment.LaunchRefusal`). The default stack holds no seat and no probe core, so `VesselEditor.Launch()` returns before it writes the launch file. The harness then waits for `Flight` to appear, and nothing ever satisfies that wait. The run sits until the 900 s wall-clock guard (`-harness-wallclock`) and writes no result JSON.

Evidence (run folder `C:\tmp\w2211-diag`, origin/main code plus one `GD.Print` line after the Launch press):

    DIAG2211 launch status: 5 parts, 1.513 t dry | Cannot launch: nobody is aboard ... | entries 5 | refusal none | crew Cannot launch: nobody is aboard ...

The same refusal appears for `-mods-stack TPcone1m1` alone (`C:\tmp\w2211-cone`, "1 part, 0.160 t dry"). So in this environment that single-part variant is refused too, which does not match the report that it works. `TPcone1m1` has no `ModuleCommand`, and the other FuelTanksPlus parts of the default stack carry no crew seats either.

The `stack[1]` exception quoted in the report did not show up in this environment. The failure I reproduced is the silent hang. I did not find where the index error comes from.

## Fix

Harness only (`godot/Scripts/Harness/Editor/EditorCheck.PartMods.cs`):

1. The default stack ends with `probeStackSmall`, the stock stack probe core (size-1 nodes, `ModuleCommand` `minimumCrew = 0`, so the crew rule accepts it). A size-0 probe would not attach to the size-1 tank node. Its nodes are the same `node_stack_top` and `node_stack_bottom` the other stack parts use.
2. Before the Launch press, the scenario checks that the stack is launchable (`CrewLaunchRefusal` and `LaunchRefusal` are null). A refused launch now fails with the refusal text instead of hanging.

No change to `sim/`, `data/` or the editor. A test is not added: the fixed behaviour is the harness scenario itself, and the crew rule already has its unit tests in `sim/Crew`.

## Results

Before (origin/main, `-harness editor-part-mods -mods-parts 0 -mods FuelTanksPlus`): the stack placed, the Launch press was refused by the crew rule, and the run hung (run `C:\tmp\w2211-before2`, stopped by hand after about 8 minutes at the launch with no further log line; no JSON). Run `C:\tmp\w2211-before` without `-mods FuelTanksPlus` passed trivially: no mod parts were loaded, so the stack check returned early (`modParts 0`).

After (branch, same flags, fresh run folder `C:\tmp\w2211-after2`): `passed: true`, `failures: []`, `stackParts 6`, `launchedParts 6`, `launchedPlaceholders 0`, `launchedLanded true`, `meshesWithOverlayAtPicture 0`, 18.6 s. Screenshot `C:\tmp\w2211-after2\out\editor-part-mods-pad.png` shows the six-part stack standing on the launch pad (landed, Launch Pad, radar altitude 12 m). The stack picture `editor-part-mods-stack.png` shows the five-part stack in the building before the fix's probe was added, with 5 parts and 1.513 t dry.

Build: `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental` (see the hand-back for the counts).

## Notes

- Run with a fresh `-saves`, `-content-settings` and `-game-settings`, in `C:\tmp\w2211-*` folders. The stock install was passed as `PERIAPSIS_KSP_INSTALL`; the modded install `C:\Users\mariuse\Repos\KSP\KSP-modtest` was passed explicitly as `-install`.
- Harness flags that matter: `-mods FuelTanksPlus` is needed. Without it FuelTanksPlus is not loaded, the scenario returns early, and it passes without checking the stack.
