# 2303 - crew get-up animation after a limp fall

**Status:** DONE (2026-12-11). Branch `2303-crew-get-up`. Owner report 2026-12-11.

## Request

A crew member outside who fell over (plan 442 ragdoll) gets up with no get-up animation; the original plays one. Play the install's get-up clip once when the ragdoll recovers, blocking other clips until it ends, then the normal ground animation. If the install has no such clip, stop and report the clip list instead.

## Install data

The crew figure's 86 clips (docs/30 section 6.2) include two stand-up clips, both in the male and female sets:

| Clip | Male length s | Female length s | Notes |
|---|---|---|---|
| `stUp_back` | 2.4583 | 2.125 | stand up from the back, 43 keys |
| `stUp_front` | 2.4583 | 2.4583 | stand up from the front, 48 keys |

Also `jp_stUp_back` and `jp_stUp_front` (the jetpack variants, 2.4583 s) and `swim_stUp_back` / `swim_stUp_front` (swimming, 1.9583 s). A search of the clip names in the install's `sharedassets0.assets` finds `stUp_back` and `stUp_front` (22 matches each). No other stand-up or get-up name exists in the table.

## Behaviour

- `sim/Presentation/CrewAnimationRules.cs`: `CrewClipTable.GetUpBack` (`stUp_back`) and `GetUpFront` (`stUp_front`). `CrewAnimationController` keeps `_wasLimp`: the frame the limp state ends (`CrewMotion.Limp` goes from true to false), `stUp_back` starts as a one-shot at the ground fade, and while it plays it returns before any other rule, so walking or turning input does not cut it short. Once its length has run, the normal ground rules apply. A figure whose lengths lack the clip (`lengthOf` is 0) skips it.
- `CrewClipTable.GetUpBack` is the clip played. The ragdoll's lie (face up or face down) is not in `CrewMotion`, so the choice of `stUp_front` for a face-down fall is not made. This is `[H]`: the back clip is used for every recovery.

## Tests

`tests/Periapsis.Sim.Tests/CrewAnimationRules348Tests.cs`, two new facts:
- `Recovering_from_a_limp_fall_plays_the_stand_up_once_and_blocks_other_clips_until_it_ends`: limp gives `suspended`, the recovery gives `stUp_back` (not looping, speed 1), walking input does not replace it while it runs, and after its length the run clip plays.
- `A_standing_figure_still_gets_the_stand_up_once_and_a_figure_without_the_clip_skips_it`: the clip plays once when the figure stands still, then idle; with no `stUp_back` in the figure, the idle plays at once.

## Outcome

- Clip used: `stUp_back` (2.4583 s, male length; the figure's own length is used at run time).
- Targeted: `CrewAnimationRules348Tests` and `CrewMotion348Tests` (filter run): 21 of 21 passed, the two new facts among them.
- Quick tier (`Tier!=Install&Tier!=Slow`): Data 1067 passed, ModHost.Native 750 passed (9 skipped), Sim 5497 passed; three `Passed!` lines, 0 failed.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Harness: not run. The existing harness scenarios (`eva` roof, hatch, ladder) do not drop a person far enough to go limp; a limp landing needs a closing speed above the stumble speed times 2 (7 m/s) and below the crash speed, and no scenario reaches that. A new scenario is needed to show the clip on screen. Not done here.
- Open: choose `stUp_front` for a face-down fall once the ragdoll's lie is passed into `CrewMotion` (sim side, `DemoFreePlaySession.Eva.cs` line 1074 and `CrewMotionOf`); the recovered attitude is in the limp state's attitude, not the state record.
