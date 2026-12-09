# 2219: the head harness's tow bar: KAS still refuses it (not fixed)

**Status:** not achieved. Branch `2219-kas-towbar-harness` (from `origin/main`, tip dd29c1f0). The harness now has a tow-bar mode and a probe that
asks KAS at twelve port bearings; KAS refuses every one, and the cause is not established. Known-bugs entry "Kerbal Attachment System: links are
point-mass; the tow bar's head harness case was refused by KAS" stays, narrowed to what is measured.
**Fixes:** nothing closed. The known-bugs sentence on the head's tow bar is rewritten with the new evidence.

## Problem

In the head harness (`-harness kas-cable` with `PERIAPSIS_KAS_STRUT=1`) KAS refuses the tow bar (`KAS_TB60`) at 1.0, 1.2 and 1.3 m, and the head shows
no tow bar link. The tow bar links only inside 0.78 to 1.68 m and with each end within 60 degrees of its axis. The native test
(`Kas_tow_bar_inside_its_range_holds_the_second_craft_at_its_length`) turns the bar to face the port and links.

## Diagnosis so far

1. The `-craft` the harness is given hangs the bar under the probe core, so its axis points away from the port. Confirmed in the first run: the bar's
   transform `up` axis is horizontal, about 94 degrees from the bearing to the port.
2. A generated pad craft with the bar turned to face east (the native test's geometry, `WriteTowBarPad`) does not help: KAS still refuses.
3. Moving the port about the pad's vertical is the fix the owner suggested ("needs the pad craft's heading"). Two harness attempts did not yield a
   usable reading:
   - A closed-loop aim (a 20 degree trial turn, read back, then corrected) did not converge: the stand-in response to a +20 degree trial was -2.5 degrees
     (run 5 of the branch's logs), so the sign and the correction were not reliable.
   - A sweep in 30 degree steps (12 bearings, 1 s settle each, KAS's own `LinkToTarget`) was refused at all twelve (runs 6, 8 and 9). The first try logs
     KAS's own refusal, which reads only `()` through the reflection call (`CheckCanLinkTo`), so the reason is not yet decoded.
4. Lowering the bar 0.9 m in the generated pad craft (to level it with the port's node) moved the bar's transform sideways, not down, so the craft-frame
   height is not the stand-in height. The per-try log (run 9) shows the port's transform position moving on a path that is not the pad's horizontal circle
   (its height changes by about 1.3 m as the bearing turns). The logs of the two parts' transforms therefore do not yet agree with the sim's geometry, and
   that is the open question. Not verified: whether the stand-in's `position` of a landed part is world or vessel-relative in this path.
5. The picture (`kas-cable.png`, run 9) shows the pad and the HUD but no craft or port in frame, so it cannot show the tow bar. A run with
   `PERIAPSIS_HUD=off` and the camera on the two craft is needed for that; not done.

## Change (on the branch, opt-in: `PERIAPSIS_KAS_STRUT_PART=KAS_TB60` with `PERIAPSIS_KAS_STRUT=1`)

- `KasCableCheck.StrutPart` and `TowBarMode`; `WriteTowBarPad` writes `kas-towbar-pad.craft` (a probe core and `KAS_TB60_101` at 0,-1,0, rot
  `0,0,-0.7071,0.7071`, the native test's craft); `Boot.cs` loads it in that mode.
- `KasCableCheck.AimTowBar`: a sweep of 12 port bearings (30 degrees from east, `PointEast` turns the port by `_portBearing`), each settled 1 s, KAS's
  `LinkToTarget` asked each time (`TryLinkStrut`, which `LinkStrut` now shares); the first accepted bearing is kept. Logs each try's places and the
  verdict. The link waits for the sweep; the strut's pull follows the link by two seconds (`_linkedAt`).
- The per-try log lines `kas-aim: try N places: ...` give the bar's and the port's `position` and the bar's `up` (stand-in numbers, not yet tied to the sim).

The change adds no effect in the default modes (`PERIAPSIS_KAS_STRUT=1` with `KAS_TJ1`, `kas-cable`, `kas-window`, `kas-hook`, `kas-eva`): the sweep and the
pad are gated by `TowBarMode`, the link step is unchanged for them (`_linkedAt` is 2.0 s there, so the pull is still at 4 s).

## Results

- Build: `Periapsis.sln` and `godot/Periapsis.Godot.csproj` with `--no-incremental`, 0 warnings, 0 errors.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Native 679 passed (8 skipped), Data 1399, Sim 6383 (1 skipped), 0 failed.
- Targeted KAS tests (`KasFromDllTests`, ModHost Native, against the copy `C:/tmp/ksp-modtest-copy`): 13 passed, 0 failed.
- Head runs (`kas-cable`, stock `Kerbal X` craft replaced by the generated pad, KAS only, modded install `KSP-modtest`, `--max-fps 30`, sun 70 degrees):
  - run 1 (`-craft` bar, port at 1.3 m east): KAS refused at 1.3 m, `LinkToTarget` False, strut FAILS (no link).
  - runs 5, 6, 8, 9 (the generated pad, sweep): KAS refused every bearing tried; no link; the strut check FAILS by design (`links 0`).
- Picture: `C:/tmp/w2219-shot-run9/kas-cable.png` (run 9, the only kept screenshot) shows the pad and HUD without the craft in frame; not usable for the tow bar.

## Next

- Decode KAS's `CheckCanLinkTo` result (the `()` in the refusal line), which says which check fails (angle at which end, or length).
- Establish the stand-in frame of a landed part: its `position` against the vessel root's world pose (the native layer's `TransformPoint` is the
  reference), and the port's world position against the sim's `PointEast`.
- Take the picture with `PERIAPSIS_HUD=off` and the camera on the two craft.
- Only then decide whether the sweep or a heading read (the pad craft's heading in the sim frame) is the right aim.
