# Plan 2212: the part sweep fails on a stall, not a fixed total

**Status:** implemented on branch `2212-part-sweep-stall-timeout` (from `origin/main`), committed on the branch. Not pushed.

## Problem

`-harness editor-part-mods -mods-part-sweep` set a fixed total budget of 1500 s (`PartSweepTimeoutSeconds`, `godot/Scripts/Harness/Editor/EditorCheck.cs`). On a loaded machine a GUI-path sweep of about 1,950 steps was still moving and reached step 1945 of 1949 when the total ran out. Nothing was hung; the total was simply too small for the load.

## Change

- `EditorCheck.cs`: new `PartSweepStallSeconds = 300`. A scenario with `_stallSeconds > 0` fails when no step has advanced for that long (`_seconds - _stepStartedSeconds`), instead of when the total passes `_timeoutSeconds`. The first step's clock starts when the script is built (`Add`), and each advance resets it.
- `EditorCheck.ModParts.cs`: both sweep sites (`AddModPartSweepScript` and the GUI path) set `_stallSeconds` instead of `_timeoutSeconds`. The failure text names the stall limit, the step, its source line and how long that step has run.
- The report gets a `progress` object: `stepsDone`, `stepsTotal`, `longestStepSeconds` (the longest single step), `stallLimitSeconds`.
- The watchdog (plan 1821, no frame for 90 s) is unchanged, so a frame-level hang still ends the process at once.
- `AddModPartFlightScript` (`-mods-part-flight`) still uses the fixed total. It was not part of the request and has the same exposure; it is a candidate for the same change.

## Run

Setup: `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_QUALITY=0`, `--max-fps 30`, `--audio-driver Dummy`, `--log-file C:/tmp/w2212-run1/godot.log`, `-install C:/Users/mariuse/Repos/KSP/KSP-modtest` (read-only modded copy, passed explicitly), `-mods KIS -mods-part-sweep -mods-kis-gui -sun-elevation 70`, fresh `-saves`, `-content-settings`, `-game-settings` and `PERIAPSIS_GAME_SETTINGS` under `C:/tmp/w2212-run1`.

Result: `editor-part-mods scenario passed`, `"passed": true`, `failures: []`, `totalSeconds 248.6`, `progress`: `stepsDone 1023`, `stepsTotal 1023`, `longestStepSeconds 5`, `stallLimitSeconds 300`.

The 1023-step count is the GUI path with these arguments; the 1,949-step run in the brief used a different argument set, so its numbers are not directly comparable. The stall branch was not exercised by a hung run in this session. Its failure path is covered only by reading the code, not by a negative control.

## Tests and builds

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier (`--filter "Tier!=Install&Tier!=Slow"`, `PERIAPSIS_KSP_INSTALL` set to the stock install): Data 1399 passed, 0 failed; ModHost.Native 679 passed, 8 skipped, 0 failed; Sim 6383 passed, 1 skipped, 0 failed.

## Docs fix

`docs/plans/2202-kis-eva-icon-shot.md` quoted the person's mass as "117,000 kg" and "115,000 kg". Plan 2203 showed these are the culture comma for 117.000 and 115.000 kg. The quote is corrected in place with a note citing plan 2203.
