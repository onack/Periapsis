# Plan 2196: the flame of a resized engine, in a picture at stock size and at 200 %

Status: done on branch `2196-resized-flame-picture`. Committed on the branch, not pushed, not merged.

## Problem

Plans 2184 and 2194 sized a TweakScale-resized engine's flame by its rescaled thrust, but neither run showed a flame in its picture: both photographed the tank up close, with the nozzle out of view (`known-bugs.md`, the entry this plan closes). The open question was whether the flame's picture is the rescaled size.

## Change

No code change. The flame is drawn with the part's model scale and the rescaled thrust (`PlumeNodes.Capture`, plan 2184); the pictures below show it at about twice the stock width, so `PlumeNodes` was left as it was.

Harness setting used (run by hand, not committed): `editor-part-mods -mods-tweakscale` on the modded copy with `PERIAPSIS_TWEAKSCALE_PART=solidBooster_sm_v2`, `PERIAPSIS_TWEAKSCALE_CAM_METRES=60`, `-sun-elevation 80`, `--max-fps 30`, `--audio-driver Dummy`, a fresh `-saves`, `-content-settings` and `-game-settings` per run.

`PERIAPSIS_TWEAKSCALE_VALUE` is the slider's value, not a percentage. The solid booster's slider stops at 1.25 (its stock size, the `defaultScale` of the part) and its maximum is 20.05. So 1.25 is stock (ratio 1) and 2.5 is 200 % (ratio 2). Plans 2184 and 2194 set `200`, which the slider clamped to 20.05 (a ratio of 16.04, the `flightPart0ModelScale` of that run's JSON); their "200 %" pictures were of a 16x booster. The doc comment of `EditorCheck.TweakScale.cs` still says the default is 200; the code default is 2.5 and the comment is to be corrected with the next change to that file.

## Outcome

Two pictures from the same camera settings (the flight camera 60 m from the craft, the sun at 80 degrees, the craft on the pad, the engine lit with throttle 1 and the stage pressed, 3 s after):

- Stock size (slider 1.25, ratio 1, `scaledEngineKn` 192, thrust 164,999 N): `C:/tmp/w2196-run/stock/out/editor-tweakscale-thrust.png`
- 200 % (slider 2.5, ratio 2, `scaledEngineKn` 1,536, thrust 1,321,873 N): `C:/tmp/w2196-run/x2/out/editor-tweakscale-thrust.png`

Both runs: `launchedLanded` true, the scenario passed.

Reading of the pictures (by eye, in the 1152 px screenshots; no pixel tool was used):

- The flame is drawn in both pictures (a white column under the tank, the first picture of a resized engine firing that shows one).
- The tank is about 12 px wide at stock and about 24 px at 200 %; the flame's width is about 8 px at stock and about 16 px at 200 %. The flame's width is twice the stock width, as the part is.
- The flame's length is longer at 200 %, about 2.5 times the stock length by eye (the two craft were at 442 m and 497 m, so the frames are not identical). The thrust is 8.0 times the stock thrust (the rescaled engine's thrust is the one the length follows, plan 2184), so the length grows more than the width.

Verdict: the flame's width is about twice the stock flame. The length grows with the rescaled thrust (about 2.5 times in the picture) as plan 2184's rule says. The owner decides whether the length is the intended size; no change was made.

## Not done

- No pixel measurement of the flame (the pictures were read by eye).
- The length against the thrust (8 times) was not measured as a plume length: the harness JSON has no plume numbers for a flight.
- A deliberately cropped picture of the nozzle at both sizes from the same distance (the craft's altitude differs by 55 m between the two shots).
- The `EditorCheck.TweakScale.cs` doc comment (default 200) is not yet corrected.

**Fixes:** the known-bugs entry "A resized part in flight: the flame's picture stays at stock size (plan 2168, narrowed by plans 2184 and 2194)" is deleted: the picture shows the flame about twice as wide at 200 %.
