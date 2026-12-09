# Plan 2207: the EVA figure's float clip when the pack is on

**Branch:** `2207-eva-figure-float`. No task doc (one harness expectation, one stage).

## Problem

`-harness eva -site orbit` (with `PERIAPSIS_EVA_CLOSE=1 PERIAPSIS_EVA_RADIUS=0.9 PERIAPSIS_EVA_BEARING=90`) exited 1 on `origin/main` every time. The step that failed was `figureFloat` (`godot/Scripts/Harness/Eva/EvaCheck.cs`, `case "jetSettle"`): at the jetSettle moment the figure plays `jp_suspended`, and the check expected `CrewClipTable.Float` (`suspended`).

## Which side was wrong

The game. The check was stale.

- Plan 358 (`docs/plans/358-eva-controls.md`, "Jetpack = the RCS switch"): out of a craft in the air or in space the pack starts on; out of a craft standing on the ground it starts off. The harness notes for `-site orbit` say the pack starts on and lit.
- Plan 348 (`docs/plans/348-crew-figures.md`, the clip table) picks the pack's clip while the pack is on: `CrewAnimationRules.cs`, the in-air branch `m.JetpackThrust || m.JetpackOn ? Pick(FloatJetpack, Float) : ...`. The unit test `CrewAnimationRules348Tests` asserts `jp_suspended` for `JetpackOn: true` in the air, with no key held.
- The `figureFloat` check was written by plan 348, before plan 358 gave the person a pack switch that starts on out of a craft. Its expectation of `suspended` was true only while the pack could not be on in the air. Plan 2206 recorded this as a separate expectation and left it for its own plan.

So the figure floats with the jetpack clip while the pack is on, which is the original's behaviour as the clip table describes it. The jetpack's idle float is `jp_suspended`; `suspended` is the float with the pack off.

## Change

`godot/Scripts/Harness/Eva/EvaCheck.cs`, `case "jetSettle"`: the step now expects the pack's clip with the pack on:

- pass condition: `_session.RcsEnabled && FigureClip() == CrewClipTable.FloatJetpack`
- details: `clip` and `rcsEnabled`
- comment citing plan 358

No game code changed.

## Checks

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (it must run after the solution build; on its own it fails with CS0006 on the referenced projects).
- `-harness eva -site orbit`, two runs against the stock install (fresh temp saves and settings, `PERIAPSIS_GAME_SETTINGS` set, `--max-fps 30`, `--audio-driver Dummy`): both exit 0, and both log `eva figureFloat: ok clip=jp_suspended, rcsEnabled=True`.
- Quick tier: see the Outcome.

## Outcome

Verified in the worktree. Two stale harness runs on `KSP-modtest` (the owner's read-only install, read from the saved settings) came before the fix and were not counted.
