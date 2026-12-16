# 2371-ro-ascent-defects.md — the realism-set sounding rocket's ascent: the rails hand-off crash, the stager, the tumble, the fixed target

**Status:** slices A to D implemented on this branch, not merged. Branch `2371-ro-ascent-defects`,
worktree `C:\tmp\w2371-diag`, from `origin/main` `c336e1e3`.

## Problem

Owner's orchestrator run `C:\tmp\2371a-out-2` (`-harness ascent -site pad -craft "Diana Mk_ 1.craft"`, realism mod set of plan 2365,
`PERIAPSIS_MODHOST_NATIVE=1`): the climb was right to t = 55.7 s (10.1 km, 411 m/s, pitch 69, heading 91, T/W 2.73, stage 8). By t = 65.7 s four
stages had fired in 10 s (stage 4), pitch 82, heading 238, T/W 0.04 at full throttle; then the scenario threw
`ArgumentException: Angular momentum is zero (radial trajectory)` from `DemoFreePlaySession.MaintainNearbyPhysics` (the write-back loop over the
unpacked pieces, `DemoFreePlaySession.cs:6687`) → `PhysicsState.ToRails` → `TwoBody.ElementsFromState`.

## Diagnosis (2026-12-16, private copy `C:\tmp\2371d-rss`, run `C:\tmp\2371d-out-1`)

The rerun added one log line per stage press (the stage stack rows) and one per radial write-back (see slice A). It flew the same climb and
the same presses; it did **not** crash this time (the write-back loop met no radial piece before the craft fell back), so the crash depends on
the step a dropped piece is in, not on the craft alone.

### The craft's staging (read from the `.craft`, `istg`)

| stage | parts |
|---|---|
| 10 | two radial booster engines `ROE-RD100` (lit on the pad) |
| 9 | launch clamp `ROE-MediumLC` |
| 8 | the core `ROE-RD100` (air-lit after the boosters) |
| 7 | two radial decouplers (drop the boosters) |
| 6 | stack decoupler under the second stage + three `ROSmallSpinMotor` |
| 5 | `ROE-S2253` (second stage) |
| 4 | four RCS blocks, fairing sides |
| 3 | fairing base, three spin motors, decoupler |
| 2 / 1 / 0 | `ROE-Aerobee`, decoupler + three `sepMotor1`, `ROE-Aerobee` |

### 1. The crash: a radial state cannot be written as a conic [C for the mechanism, P for which piece]

`TwoBody.ElementsFromState` refuses two kinds of state: `h = r × v` exactly zero (the message seen) and a bound state with `e ≥ 1 − 1e-10`
(`TwoBody.cs:124`, "inconsistent"). A state that is radial or within a hair of it hits one of them. The hand-off sites in
`MaintainNearbyPhysics` (the touched-down write at 6644 and the per-step write-back at 6687) called `PhysicsState.ToRails` with no guard; the
primary's own path already had one (`RailsFromPhysics`, falling back to circular bookkeeping, which throws the velocity away: wrong for a piece
that is still falling).

How a piece gets an exactly radial state: `h` is exactly zero only when `v` is zero or a scalar multiple of `r` to the last bit. Two ways in this
code: a piece whose velocity was set from `BodyFixedFrame.SurfaceVelocity` on a body without a rotation period (`Vec3.Zero`, `BodyFixedFrame.cs:136`),
or one at a pole (`X = Y = 0`, zero surface velocity on any body); then gravity (along `−r`) and drag (along `−v`) keep it on the radial line.
The near-radial case (`h` tiny, `e` within 1e-10 of 1) needs only a piece that drops nearly straight down: 1 − e ≈ h²/(2 μ a), so on the
realism home body (μ = 3.986e14, a ≈ 3.2e6 m) any tangential speed under about 0.08 m/s throws "inconsistent" instead. A dropped core or booster
of a near-vertical sounding rocket (pitch 82, heading swinging, the run above) is close to that; which piece it was in `2371a-out-2` was not
caught (the rerun did not reproduce). **Stock play can reach it [P]:** the same throw follows from any piece in the bubble whose tangential
inertial speed falls under the bound above (stock home body: μ = 3.53e12, a ≈ 3e5 m: under about 0.0015 m/s), e.g. a piece dropped from a craft
hovering straight above the pole, or a piece put at rest on a body that does not turn and then pushed off the ground vertically. Rare but not
impossible, and the hand-off must not throw for any finite state.

**Fix (slice A, done):** `PhysicsState.ToRailsAllowingRadial` (`sim/Physics/PhysicsState.cs`): the plain conversion when it works; otherwise
the same position with the smallest eastward tangential velocity (1 mm/s doubling) that forms a valid conic. The piece's own physics state in
`_unpacked` keeps its exact velocity (only the rails copy, read when the piece is packed or when a later step falls back to the world, carries the
nudge). Both write sites in `MaintainNearbyPhysics` go through it (`PieceRails`). Measured by `RadialRailsHandoffTests`: at rest, falling at
120 m/s and rising at 300 m/s straight up at 14 km on the realism home body, and at rest over the pole, the rails record reproduces the position
to under 1 mm and the velocity to under 1 m/s, where `ToRails` throws; an ordinary orbit gives identical elements.

### 2. Why the stager fired 8 → 4 in 7 s [C]

The press log of `2371d-out-1` (stage stack rows: engines total/activated/burning, decouplers, drop-set fuel fraction):

- t = 60.9, press 8: the boosters' fuel bar was 0.003 (burnout rule `FuelFraction ≤ 0.003`; T/W 2.93 that frame, the last 0.3 %). Correct.
- t = 62.4, press 7: the core RD-100 row reads `eng=1/0/0`: the stage-8 press did **not** light it, T/W 0.00. The install's
  `RealismOverhaul/Engine_Configs/RD100_Config.cfg` gives every RD-100 configuration `ignitions = 0` with `literalZeroIgnitions = True`:
  a ground-start-only engine. The engine mod refused the air start, which is what the original with this mod set does (the engine cannot be lit
  in flight; the craft as staged cannot work). Not our defect; the craft needs its core on stage 10.
- t = 64.0, press 6 and t = 65.5, press 5: the stager's "nothing burns, throttle up, T/W < 0.05" rule (`AscentCheck.StageDue`) pressed every
  `StageCooldownSeconds` (1.5 s): boosters dropped, core dropped with the spin motors (T/W 0.04 is the three spin motors), the S2253 activated.
- t = 67.0 and 68.6: the S2253 row reads `eng=1/1/0`: activated, not burning. Its config (`S2_253_Config.cfg`) is `ullage = True`,
  `ignitions = 1`: lit in free fall right after the spin motors, with no settling thrust, the ignition fails on ullage (or used its one
  ignition) [P: the mod's own reason was not logged]. The stager then pressed into the fairing and the upper stages.

A player with this mod set waits after a press that lit nothing, reads the engine's status (no ignitions, ullage unstable) and does not press on;
with a ground-start core they revert. The harness stager presses blindly. **Defect for the harness only (slice B):** the T/W rule must not press
again after a press whose engines did not light, and the scenario should report "engine refused ignition" (with the mod's reason when the
native host offers one) as the failure instead of staging into the payload.

### 3. The pitch/heading loss [P]

Heading 191 to 194 at t = 10 to 15 s and 238 at t = 65.7 s are read at pitch 82 to 90, where heading is ill-conditioned (a few degrees of nose
error swing it by 100); pitch 69 → 82 between 55.7 and 65.7 s is real (the nose came up after the boosters stopped: no thrust, no gimbal, SAS
only). After t = 65.5 the spin motors burn (T/W 0.04) and the craft tumbles: pitch −27.8 (t = 75.8), 12.5, −5.2, 20.1, −40.7 (t = 115.9),
then falls nose down to the ground (−81 at t = 156). With no engine lit there is no control authority but the reaction wheels of three probe
cores; the spin motors are meant to spin the stage about its long axis. Whether their thrust gives roll only (correct) or also pitch/yaw
torque (wrongly oriented, e.g. the radial twins' flip, plan 638) is not measured: slice C measures it.

### 4. The fixed target apoapsis [C]

`AscentCheck.TargetApoapsisMetres` is 80 km and the Coast phase computes gravity as `3.5316e12 / (600000 + alt)^2` (`AscentCheck.cs:183`):
both the stock home body's numbers. `TargetPeriapsisMetres` already follows the body (`AtmosphereTopAltitude` + 3 km). On the realism home body
(atmosphere top about 140 km in that set [P], not read from the run) the throttle would be cut 60 km under the atmosphere top, and the time to apoapsis is wrong by the ratio of
the two g. Slice D: target = atmosphere top + 10 km (80 km on the stock body, unchanged), gravity from the pad body's μ and radius, and a
`-ascent-apoapsis <metres>` argument that overrides it.

## Slices

See `2371-ro-ascent-defects-task.md`. A is done on this branch; B, C, D are Haiku-sized.

## Outcome

Slice A: `RadialRailsHandoffTests` 5/5; quick tier Data 1095, Sim 5612, ModHost 795 passed; 0 warnings (`Periapsis.sln`, `godot/`).
Also found: after the craft hit the ground ("Command lost") the ascent scenario hung with UT frozen and kept pressing Space (slice B, item 2).

Slice B: the ascent scenario fails on `command lost`, on UT unchanged for 5 s of harness time, and on a refused ignition: after a press whose
stage carries engines the stager holds, and if none of them burns 3 s later the run fails "engine refused ignition at stage N" with the
stage's fuel fraction. First version cleared the watch on the first burning frame: the realism core RD-100 (ground start only) reads burning
for one frame after its press (row `1/0/1`, then `1/0/0` and T/W 0), so the watch let it through and the run failed two stages later; it is
now judged at the end of the 3 s. Note on the stage numbers: `CurrentStage` before a press is the stage the press fires.

Slice C: `spinWindows` (stretches of burning with T/W under 0.2: start/end time and altitude, body-frame rates at both ends, peak, dominant
axis). Unedited Diana (`C:\tmp\2371i-out-4`): the spin stage (3 motors, T/W 0.04) from 0.026 to 0.88 rad/s about body axis 1 over 4.5 s, peak
3.12 rad/s, at 13.5 to 15.1 km. Restaged Diana (`C:\tmp\2371j-out-2`, fired at apoapsis): body rate held at 0.084 rad/s about axis 1 for 5 s,
unchanged to 5 digits [P: whether the motors gave no torque or the rate is not refreshed in that regime was not settled]. A one-frame T/W dip
right after a press splits a window into a 0 s one and the real one.

Slice D: target apoapsis = pad body atmosphere top + 10 km (80 km without atmosphere, stock unchanged), `-ascent-apoapsis` override, Coast
gravity from the pad body's mu and radius, `targetApoapsisMetres` in the JSON (realism set: 150,000, atmosphere top 140,000).

Runs (this branch): stock reference install, default craft (`Kerbal X`), `C:\tmp\2371j-out-1`: pass, apoapsis 112,846 m, periapsis 73,081 m,
orbiting, 4 presses, rejectedPhysicsSteps 0, target 80,000 (unchanged behaviour). Realism set, `Diana-restaged.craft` (core RD-100 on the
liftoff stage), `C:\tmp\2371j-out-2`: liftoff t 0.6; stage 9 (clamp) t 2.1; boosters out and dropped t 60.9 / 62.4 at 28.5 / 30.4 km; throttle
cut at apoapsis 150,001 m at t 74.9; circularisation at t 126.6 (148.7 km): stage 6 (core off + spin motors), stage 5 (S2253) t 129.7 activated,
not burning, stage fuel 0.000 → fail "engine refused ignition at stage 5". Max altitude about 149.0 km, end apoapsis 148,995 m, periapsis
-6,319 km (suborbital), speed 566 m/s against about 7,820 m/s circular there, delta-v delivered 2,696 m/s, rejectedPhysicsSteps 0, mod
exceptions 277 (top: TexturesUnlimited `getTextureSetNames` NRE 68, ROLib `UpdatePartResourceDisplay` / `ROLFlagDecal` MissingField 36 / 36 / 29,
`Math.Sign` ArithmeticException 18). The S2253's "fuel 0.000" with its own tank full is a lead for the next plan (drop-set fuel bar or the
engine's propellant feed under RealFuels), beside ullage.

Native host `FileNotFoundException: System.Reflection.Metadata 8.0.0.0` (the previous implementer's run 1, `C:\tmp\2371i-out-1`): not reproduced.
With the manually copied framework DLL deleted from `godot/.godot/mono/temp/bin/Debug` and a `--no-incremental` rebuild, the realism run loaded
the mods. No project references the package (it is the framework's own assembly; the deps.json has no entry), and main's build output has no
copy. Most likely the run started against a build output being rewritten (the worktree's deps/runtimeconfig were rewritten at 8:15, after that
run) [P]. Main is not affected as far as measured.

Checks: quick tier Data 1095, Sim 5612, ModHost.Native 795 (10 skipped) passed; `Periapsis.sln` and `godot/` `--no-incremental` 0 warnings.
