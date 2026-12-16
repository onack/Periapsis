# 2373-ro-upper-stage-ignition.md — why the realism-set sounding rocket's second stage never lights

**Status:** diagnosed; the harness part (feed log, spin log, burnt-out motors are not "refused") is implemented on this branch, not merged.
Slices B, C and D are done (see Outcome); the Turn's attitude authority is a follow-up (Outcome, slice C). Branch `2373-ro-upper-stage-ignition`, worktree `C:\tmp\w2373-diag`, from `origin/main` `b3a70778`.

## Problem

Plan 2371's Outcome (`C:\tmp\2371j-out-2`): the restaged `Diana-restaged.craft` under the realism set (`-mods` from `C:\tmp\2365-mods.txt`,
`PERIAPSIS_MODHOST_NATIVE=1`, `-harness ascent`) reaches a 149 km apoapsis; at circularisation stage 6 (three `ROSmallSpinMotor`) fires, stage 5
(`ROE-S2253`, `ullage = True`, `pressureFed = True`, `ignitions = 1`) activates but never burns, the stack row reads `fuel=0.000`, and the run fails
"engine refused ignition at stage 5". Questions: is the propellant there; if so why the fuel mod refuses; the spin motors' torque; the ascent profile.

## Diagnosis (2026-12-16, private copy `C:\tmp\2373d-rss`, runs `C:\tmp\2373d-out-1` to `-3`)

`AscentCheck` now logs, per engine of a stage, the engine module's own state as the native host reports it (`ExternalModules.EngineStateOf`:
ignited, flameout, ignitions left, status line, propellants) and every tank holding one of those propellants (owner, amount/max, stage, flow):
at each press, at a refusal and every 20 s (`ascent feed ...` lines).

### 1. The S2253 has its propellant, but not its pressurant, and its tank is not a pressure tank [C]

Run `2373d-out-1` (the craft as given), every line from t = 21 s to the refusal at t = 132.7 s:

```
s5 ROE-S2253 module 0: ignited=False flameOut=True ignitions=1 status='Lack of pressure' props=Kerosene:0.344,AK20:0.656,Nitrogen:3.750
   tanks: Kerosene@ROT-GenericTank-Separate_4287602436 1079.68/1079.68; AK20@...4287602436 1814.90/1814.90
```

- The feed is right: the one tank above the engine (`ROT-GenericTank-Separate_4287602436`, `istg = 3`) holds the craft's Kerosene and AK20, full,
  and nothing else drew from it during the climb (the core RD-100s burn Ethanol90/LqdOxygen/HTP from their own tanks).
- The installed engine config (`RealismOverhaul/Engine_Configs/S2_253_Config.cfg`, configuration `S2.253`) asks for a third propellant,
  `Nitrogen` (ratio 3.75, gas-generator pressurant), and `pressureFed = True`. The craft carries no Nitrogen anywhere, and its tank's saved type
  `Tank-III-HP` has no `TANK_DEFINITION` in this install (the set defines `Tank-Sep-*`, `Tank-Iso-*`, `Tank-Balloon-*` and their `-HP`
  variants; no `Tank-I`/`Tank-II`/`Tank-III`). The fuel mod logs `Tried to set tank type to Tank-III-HP but it has no definition. Reset to
  Tank-Sep-Steel` for every such tank (14 times in the load), and `Tank-Sep-Steel` is not a pressurised type. A pressure-fed engine on an
  unpressurised tank is flamed out by the fuel mod with "Lack of pressure", from its first check (t ≈ 2 s), long before it is staged.
- The two `ROE-Aerobee` upper engines are refused the same way (`status='Lack of pressure'`) and their config now burns `ANFA37` and `IRFNA-III`
  with `Helium` (33.45); the craft's tanks hold `Aniline`/`Furfuryl`/`IRFNA-III` and no Helium. The craft was built for an older version of
  the realism mods (its own header says `version = 1.6.1`).

**What the original with this mod set does [P: from the mod's own messages and config, not run in the original]:** the same. The tank-type reset is the
fuel mod's own code, and its pressure check is the mod's own; the player would see "Lack of pressure" on the S2253 in the editor and in
flight. This is a craft incompatible with the installed mod versions, not a Periapsis defect. Recorded for the owner on `owner-test-list.md`.

**Negative control, the same craft repaired [C]:** `C:\tmp\2373d-rss\Ships\VAB\Diana-ullage.craft` (a copy) with only the S2253 tank changed:
type `Tank-Sep-Steel-HP`, Kerosene 1059.2, AK20 1780.5, Nitrogen 10800 (54 L at utilisation 200, the room taken from the two propellants). Run
`2373d-out-2` (and `-3`, identical): `status='Nominal'` all the way up; at t = 126.4 the spin motors fire, at t = 129.5 the S2253 is pressed,
`ignition watch stage 5 cleared t=132.5: row eng=1/1/1`; by t = 146.4 `ignited=True ignitions=0`, Kerosene 885/1059, AK20 1449/1780, Nitrogen 8906/10800;
it burns about 90 s (AK20 runs out first at t ≈ 220 with 268 Kerosene left: the craft's old mix, 37/63 by volume against the engine's 34/66).

### 2. Ullage: the fuel mod's ullage step does get the settling acceleration [C for this case]

In the repaired run the engine lit 3 s after the spin motors, under their 0.041 g in vacuum at 148.8 km, on its single ignition. The fuel mod's
ullage step reads `Vessel.perturbation` (plan 2332 E3, `NativeModuleProvider.Perturbation`: the change of orbital velocity over the step less gravity),
which carries the motors' thrust. What was not tested: a press in free fall with no settling thrust (the original fails the ignition on unstable
propellant; a player fires the ullage motors first). Not needed for this plan; noted for a future test.

### 3. "fuel 0.000" with a full tank is a display artefact of the flameout [C for the cause, P for the exact line]

The stack's fuel bar (`StageStack.ComputeFuelFractions` → `FindFeed` → `ActiveEngines.BuildThrusterGroups`) builds the stage's feed from a
thruster group. A hosted engine's spec takes its thrust as `state.FlameOut ? 0 : MaxThrustKn` (`EngineModes.DllEngineSpec`), so the flamed-out
S2253 gets no group, no feed set, and `NextDropGroupFuelFraction` returns 0. Evidence: the row read 1.000 at t = 2.1 (before the mod's first
pressure check) and 0.000 from t = 60.9 on with the tank full (log above); in the repaired run, where the engine never flames out, it reads 1.000
until the burn. The same artefact shows on the Aerobee rows (`s2`, `s0`). A player sees an empty stage that is full. Slice B.

### 4. The spin motors give no torque in vacuum [C for "no change of rate", P for why]

`ascent spin` lines (run `2373d-out-3`, every 0.5 s of the stage-6 burn, t = 126.4 to 129.1):
`omega=(-0.00290,-0.08863,0.00088) dynamics=True live=True thrusting=True tw=0.041 rate=30`, identical to five digits for 3 s. So the step runs
attitude dynamics on a live state at 30 Hz with the motors' thrust counted, and the net torque is zero to within I·1e-5/3 s. The motors are surface-attached
to the S2253 tank at 0.73 m off the axis, rotated 180° about the craft's long axis (`rot = (0, 1, 0, ~0)`); the three should give a roll couple of order
0.4 kN·m [P]. Stability assist is on and does not change the rate either, so the probe cores have no usable reaction-wheel torque under the realism set
[P]. The unedited craft's 2371 window (0.026 → 0.88 rad/s, peak 3.1, at 13.5 to 15.1 km) was inside the atmosphere with fins, so it does not show
that the motors' thrust ever made torque. Hypotheses for slice C, in order: (a) the hosted engine's thrust is applied along the part's own axis, not the
model's canted `thrustTransform` (a 180°-about-Y part pushing along the long axis makes no torque); (b) the three copies' tangential components cancel
(a mirrored, not turned, copy, plan 638); (c) the hosted part-load torque (`PartLoadBodyAbout`, plan 1794) is not added in this regime.
The S2253 burn that follows tumbles the craft hard (pitch −66 → +87 → −64 within 40 s), so a thrust-offset torque does reach the integrator there.

### 5. The ascent profile on a full-size planet [P, noted, not fixed]

The pitch programme reaches the horizon at a fixed 45 km (`AscentCheck.HorizonAltitudeMetres`, stock-scale); the craft did not follow it anyway:
pitch 78° at 11 km where the programme asks 45°, 63° at 28.7 km where it asks 18° (its RD-100s have no gimbal under the realism set; the keys and
stability assist had no authority), so it went up steeply and reached 149 km with 566 m/s against about 7,820 m/s circular. The programme should scale
with the body (horizon at about 0.65 × the atmosphere top: 45 km of 70 km stock, about 90 km for this set's 140 km) as the target apoapsis already does,
and the report should name the pitch error. This craft cannot orbit anyway (2,696 m/s delivered in 2371j; its description says "*almost* capable of
orbit"), so a sounding-rocket profile, not an orbit, is the honest test for it. Slice D.

## Implemented on this branch

- `godot/Scripts/Harness/Flight/AscentCheck.cs`: `ascent feed` lines (above), `ascent spin` lines (rate, `AttitudeDynamicsActive`, live state,
  `IsThrusting`, T/W, physics rate every 0.5 s of a spin window), and a burnt-out motor is not a refusal: at the end of the 3 s window a stage whose
  hosted engines each carry their own tank and have emptied it is cleared (`OwnPropellantSpent`). Run `2373d-out-2` failed "engine refused ignition at
  stage 3" on the three 1-unit spin motors that lit and burnt out in about a second; run `2373d-out-3` clears it (`ignition watch stage 3 cleared
  t=224,6: row eng=3/3/0`). A liquid engine fed from other parts still fails as before (the RD-100 core of 2371).

## Slices

See `2373-ro-upper-stage-ignition-task.md`.

## Outcome

Harness slice A on this branch: runs `C:\tmp\2373d-out-1` (craft as given: fail at stage 5, "Lack of pressure"), `-2` and `-3` (repaired copy: S2253 lit and
burnt about 90 s; `-3` passes the stage-3 spin motors and ends "command lost" on the ground, the craft being suborbital). Checks: quick tier Data 1095, Sim 5612, ModHost.Native 795 (10 skipped) passed; `godot/` rebuilt
`--no-incremental`, 0 warnings (only harness code changed; no sim change, so no new unit test: the acceptance is the `-3` run).
Owner-test item added (`[Original + mods: realism set]`, the craft's tank types and "Lack of pressure" in the original).

### Slice B: the stage's fuel bar does not depend on the engine being flamed out

`ActiveEngines.FeedWithoutThrust` gives an engine that `BuildThrusterGroups` left out (its max thrust is 0 when a hosted engine is flamed out, and a
group needs a thrust) its feed tanks (the same section walk as a group's, now `CollectFeedTanks`) and its spec's propellant names; `StageStack.FindFeed`
adds that feed for every stage engine no group covers. An engine that burns is still covered by its group, so the live feed is unchanged. The stage
fraction of a flamed-out engine with a full tank is 1.0 and its icon is not dry (`Dry` still needs the whole feed set empty).

- Tests: `StageStackFuelFractionTests`, two new (`Flamed_out_engine_with_a_full_tank_reads_a_full_bar_and_is_not_dry`, `..._with_half_its_fuel_reads_half_the_bar`);
  both read 0 on the old code and pass on this branch (checked by stashing the two sim files). Targeted: `StageStack*`, `ActiveEngines*`, `StageFuelBarSnapshot*`
  and a `Stage|Feed|Thrust|Engine|Decoupl|Fuel` filter over the Sim tests: 608 passed, 3 skipped, 0 failed.
- Acceptance, `C:\tmp\2373i-out-1` (the unrepaired craft under the realism set, `-harness ascent`): the stage-5 row (`ROE-S2253`) reads `fuel=1,000` at all
  five of its press readings (it read 0,000 from t = 60.9 s). The run still ends "engine refused ignition at stage 5 ... (stage fuel 1,000)", exit 1, as before:
  the bar is fixed, the S2253's pressure is not (section 1). The Aerobee rows (`s0`, `s2`) read 1,000 too. The 0,000 rows left are spent spin motors
  (stages 3 and 6 after their burnout) and decoupler-only stages.

### Slice C: every engine's own thrust moment, and the model's cant

**Cause [C].** None of the three hypotheses as stated. The burn torque was `Vec3.Cross(centreOfThrust, directionBody * thrustN)`
(`sim/Physics/PoweredPhysics.cs`, the burn segment of the attitude path, then about line 747 on `cdf59673`): one thrust direction (the session's
`ThrustAxisBody`, the normalised thrust-weighted sum of the engines' part +Y) through one centre of thrust (`CentreOfThrustBody`, the thrust-weighted
mean of the engine positions). Three motors tilted round a ring have their tangential components cancel in that sum and their centre on the axis, so
their roll couple was exactly zero whatever the tilt: (a) and (b) are both versions of this lumping, and (c) does not apply (a hosted engine's thrust
flies in a thruster group, `EngineModes.DllEngineSpec`, not in `LastPartLoad`). Measured on the craft file:

- The **stage-6** motors that fire in the `2373d-out-3` window (`ROSmallSpinMotor_4287602088/2024/1960`, `istg = 6`) have pure yaw rotations
  (`rot = (0, 1, 0, ~0)`, `(0, ±0.5, 0, -0.866)`, `attRot = 0,0,0,1`) at 0.73 m round the stack axis (their centroid is the axis, x 0.219, z 0.324).
  They push along the axis: zero roll and zero pitch is the right answer, and the original gives the same (they are the S2253's ullage motors). So
  the unchanged rate in that window is **correct**, not the defect.
- The **stage-3** motors (`_4287603060/2996/2932`, `istg = 3`) carry `attRot = (0, 0, -0.0872, -0.996)`: each is tilted 10 degrees about its own axis
  across the ring. Those are the spin motors, and they made no torque: the lumped form above. Expected roll 3 × 0.73 m × F × sin 10°.
- The separation motor's model (`sepMotor1`, which the realism set copies as `ROSmallSpinMotor`) has its thrust transform along part +Y exactly
  (measured, `EngineThrustAxisInstallTests`), so hypothesis (a) does not apply to this part; the cant is the craft's tilt.

**Fix.** `PoweredPhysics.ThrustMomentBody` sums each engine's own `r × F`: its share of the thrust along its own axis (its part's body-frame pose, a
flipped part's axis reflected first per plan 638, and the model's cant where there is one), turned by the step's gimbal deflection (the turn from the
engines' mean axis onto the step's thrust direction, so plan 1896's gimbal moment is kept). It replaces the centre-of-thrust moment in the burn
segment. For an ordinary stack it equals the old moment (test `An_engine_stack_on_the_axis_gives_the_centre_of_thrust_moment`).
The model's cant (the stock-path check the brief asked for): nothing in `sim/` read an engine's thrust transform before, so a canted nozzle pushed along
part +Y. `EngineThrustAxisData` (data) reads the push axis (the thrust transforms' local -Z, carried up the model tree without the root's rotation,
docs/18 §10.8 as corrected by plan 1588) into `PartDefinition.EngineThrustAxis` at model load (`PartModelData.Build`); `ThrusterGroup.EnginePushAxes`
carries it, and `ActiveEngines.ThrustAxisBody` uses it. Only a cant of at most 30 degrees is believed (`MaxCantDegrees` [H]): the census over the
install's 57 engine parts finds 3 canted (smallRadialEngine 5.1°, omsEngine 10.0°, LaunchEscapeSystem 1.8°) and 6 that read 45 to 180 degrees off +Y
(nuclearEngine, liquidEngine2, liquidEngine1-2, engineLargeSkipper at 180°, engineLargeSkipper_v2 45°, Size1p5_Tank_05 55°), which docs/18 §10.6
already lists as authoring quirks; those keep +Y. Not done: the net force is still the full thrust along the summed axis (a canted engine's
cos-of-cant loss of axial thrust is not taken; 1.5 % for the OMS engine) and a multi-nozzle engine's per-nozzle couples are averaged out.

- Tests: `EngineThrustAxisTests` (install-free: three canted-model motors give the pure roll `3 r F sin 10°` = 380.29 N m with pitch and yaw under
  1e-9; three craft-tilted +Y motors give the same roll, the old form gave 0; a flipped motor's roll changes sign; untilted motors give none; one
  off-centre stack engine equals the centre-of-thrust form) and `EngineThrustAxisInstallTests` (the census above). Targeted: `AsymmetricCraft281`,
  `IgnitionKick*`, `OffsetThrustTorque`, `Gimbal*`, `EditorGaps309`, `Plane*`, `Ascent*`: 234 passed (two gimbal tests failed on a first version
  without the deflection turn and pass with it).
- Stock regression (`C:\tmp\2373c-out-1`, reference install, default craft): `pass` true, `Orbiting`, 113,692.5 m × 73,214.4 m (before 112,846.4 ×
  73,080.8: +0.75 % apoapsis; the default craft's radial boosters now get their own moments).
- Realism set (`C:\tmp\2373c-out-2`, a fresh repaired copy `Diana-ullage.craft` made from `Diana-restaged.craft` by changing only the S2253 tank's type
  to `Tank-Sep-Steel-HP` and its Kerosene 1059.2, AK20 1780.5, Nitrogen 10800): the stage-6 window (t = 123.3 to 128.1) reads
  `omega=(-0.00008,0.00258,0.00032)` unchanged at T/W 0.041, as it should for those axial motors (above). This copy did **not** reproduce
  section 1's repair: the S2253 was refused again ("Lack of pressure", t = 129.4), so the run ended before the stage-3 spin motors and the
  brief's realism acceptance (the rate changing in a spin-motor window) is **not shown in the harness**; the stage-3 torque is shown by the
  unit tests only. The earlier repaired copy (`C:\tmp\2373d-rss\...\Diana-ullage.craft`) no longer exists; what else it changed is not recorded.

**Follow-up, not fixed: the Turn's 92-degree roll and 36-degree pitch error.** Not the same cause. This slice gives tilted or canted engines the
roll couple they make; it adds no control authority. During the Turn the Diana flies on its first-stage booster in the air, with no gimbal and, under
the realism set, no usable reaction-wheel torque in the probe cores (section 4: stability assist does not change the rate), so attitude follows
the fins and the thrust line, not the programme. Open question for a later plan: which of the craft's parts is meant to steer it in the original
(fins only, i.e. an unguided sounding rocket that the ascent programme should not try to fly), and whether the hosted mods give any control torque
we drop.

### Slice D: the ascent profile follows the body (harness only)

`AscentCheck.HorizonAltitudeMetres` is now an instance value: 45 km times the pad body's atmosphere top over the stock 70 km, 45 km on a body with no
atmosphere; `-ascent-horizon <metres>` overrides it (`Boot.cs` passes it, as `-ascent-apoapsis`). The report has `horizonAltitudeMetres`,
`turnPitchErrorMaxDegrees` and `turnPitchErrorMaxAtMetres`: the largest |navball pitch minus the programme| over the Turn phase, which is the nose's
elevation the player reads. The old Steer error (the angle in the vessel's own pitch plane) was not used for it: with the craft rolled about 92 degrees
through the turn (`roll=` now in the ascent log line) that projection reads near 0 whatever the elevation; a first run that used it reported 0.59 degrees
against a craft 24 degrees above its programme. Steering itself is unchanged.

- Acceptance, stock (`C:\tmp\2373i-out-4`, reference install, default Kerbal X, no mods): `pass` true, `Orbiting`, `horizonAltitudeMetres` 45000,
  `targetApoapsisMetres` 80000, final 112,846.4 m x 73,080.8 m, the same as main's recorded run (`2371j-out-1`) to the decimetre, so the cut apoapsis
  is within 1 % (identical). Largest Turn pitch error 10.56 degrees at 620 m (the nose has not yet dropped to the programme at the kick).
- Realism set (`C:\tmp\2373i-out-3`, the unrepaired `Diana-restaged.craft`): `horizonAltitudeMetres` 90000 (atmosphere top 140 km), `turnPitchErrorMaxDegrees`
  36.15 at 30,473 m (nose above the programme: the programme asks 38 deg there, the nose is at about 74 deg). The craft rolled about 92 degrees from t = 21 s
  on and reached 150,001 m (apoapsis cut at the 150 km target). It still fails "engine refused ignition at stage 5 (stage fuel 1,000)", slice B's bar is
  right and the pressure is not (section 1). So the craft's profile now reads as an error, not a short apoapsis.
- Owner-test item: none added (a harness change; the roll is the craft's own, not a Periapsis behaviour the original is known to differ on).
