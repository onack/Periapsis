# 2367-ro-craft-liftoff.md — a real RO craft lifts off under the realism set

**Status:** slices A to E implemented (one commit each), not merged. Branch `2367-ro-craft-liftoff`, worktree `C:\tmp\w2367-diag`, base `8df9e493` (plan 2365 merged). The Diana lifts off in plain `-harness launch` since slice A (see Outcome).

## Problem

Plan 2365's Outcome: the forum craft `Diana Mk_ 1` (51 parts, realism set without Deferred, `PERIAPSIS_MODHOST_NATIVE=1`) "does not lift off"
under `-harness launch` (15.8 -> 16.9 m after the press, stage 10 -> 9), with 435 mod exceptions; and the stock Two-Stage Lander does not lift
off even without mods ("spawn thrust 0"). The question was why the Diana makes no thrust and what blocks lift-off first.

## Diagnosis (measured 2026-12-15, private copy `C:\tmp\2367d-rss` of `C:\tmp\ksp-rss-copy`, `-mods` = `C:\tmp\2365-mods-nodeferred.txt`)

Runs: `C:\tmp\2367d-out-2` (single press, the 2365 reproduction), `C:\tmp\2367d-out-3` (`PERIAPSIS_LAUNCH_STAGE_EVERY=2`, `PERIAPSIS_LAUNCH_SECONDS=12`).
(`2367d-out-1` is void: `Start-Process -ArgumentList` with an array split the craft path at its space and the run flew the probe fallback;
quote the craft path inside one argument string.)

### Root cause 1 — the harness presses once; an RO craft lights its engines and releases its clamps in two stages (blocks lift-off)

**The Diana's engines do fire, and it flies.** Its staging (craft file, `istg` per part): `ROE-RD100` x2 at 10, `ROE-MediumLC` (LaunchClamp) at 9,
`ROE-RD100` at 8, radial decouplers at 7, ... The original's RO convention is press 1 = ignite, press 2 = release. The `launch` scenario presses
exactly once (`godot/Scripts/Harness/Harness.cs:286-313`, one `StageRequested` at `LaunchStageAtSeconds` = 1.0 s, line 130), and the session fires
only the parts whose stage equals `CurrentStage` (`sim/Presentation/DemoFreePlaySession.cs:3964-3986`: `firedStage = CurrentStage` = 10). So the
RD-100s light and the clamp at 9 holds the craft on the pad: `stageStart 10`, `stage 9`, altitude 16.87 m constant from t = 0.5 to 30 s (`2367d-out-2`).

With a second press (`2367d-out-3`, presses every 2 s from t = 1): altitude 16.87 m until t = 3.0 (the clamp press), then 17.56 m at 3.5 s, 27.43 at
5.0, 60.57 at 7.0 (vertical speed 22.25 m/s), i.e. about 5.6 m/s^2 up, TWR about 1.57 [P] (from the trace, not a thrust readout). The later
presses (stage 8 at 5 s, decouplers at 7 s, ...) drop the boosters, and it falls back from 135 m at t = 11 s: that is the every-2-s press train, not
a defect. `partCount` 51 -> 31, `rejectedPhysicsSteps` 0.

So "no thrust" was wrong: `Craft diag ... thrust=0,0N` is printed at spawn, before any press (`sim/Presentation/SessionDiagnostics.cs:27-34`,
`session.ThrustForceNewtons` = the thruster of activated engines, `DemoFreePlaySession.cs:1417`), and reads 0 for every craft, stock Kerbal X
included. It is not evidence of a dead engine.

### Root cause 2 — the Two-Stage Lander cannot lift off at sea level (not a defect)

Its first stage (`istg` 2) is four `liquidEngine3.v2` (the LV-909 class): `maxThrust = 60`, `atmosphereCurve key = 0 345`, `key = 1 85`
(`GameData/Squad/Parts/Engine/liquidEngineLV-909_v2/liquidEngineLV-909_v2.cfg:50,68-69`). At sea level each gives 60 x 85 / 345 = 14.8 kN; four
give 59.1 kN against 7,143 kg x 9.81 = 70.1 kN: TWR 0.84 [P] (arithmetic from the install's numbers; a lander for low gravity). Plan 2365's stock
run (8.28 -> 8.22 m) is what a TWR below 1 does. It is not the same reason as the Diana's. Kerbal X puts its clamps in its engine stage (`istg` 7:
seven engines and three `LaunchClamp`s) and lifts off with one press (2365j-out-5: 13.7 -> 3,887 m).

### What the 435 exceptions do and do not block

None of them stops the Diana leaving the pad (`2367d-out-3`). Ordered by what they cost the flight after lift-off:

| # | Gap (count, `2367d-out-2`) | Effect | Evidence |
|---|---|---|---|
| G1 | type `UnityEngine.HingeJoint` (PhysicsModule) missing, 64 TypeLoads; it is the TypeLoad behind ROLib `ModuleROTank.Update` (x84 top line, muted per instance after 10 frames) [P] | ROTank never sizes its tank: dry mass reads **2,569 kg for 48,446 kg wet** (the procedural tanks' own mass missing) [P], so the thrust-to-weight is too high | `godot.log` line 5782 (`at ROLib.ModuleROTank.Update` under the HingeJoint TypeLoad), `Craft diag` line 15672 |
| G2 | `ModuleRCS.GetConsumedResources()` missing (RealFuels `EngineConfigPropellants.ClearRCSPropellants` from `ModuleEngineConfigsBase.SetConfiguration`); `ModuleEngineConfigsBase.SetupFX` lambda NRE x9; `FloatCurve.delimiters` missing (ROUtils `HermiteCurve.Load` x8) | `SetConfiguration` aborts part way: the engine's chosen configuration (thrust, Isp, propellants) may not be applied to the module; our thruster reads the part definition, so it still thrusts [H] | `godot.log` 10691-10693, 10868, 10970 |
| G3 | `PhysicsGlobals.get_ThermalDataDisplay()` missing (RO `AdjustableCoMShifter.Update` x39, muted) | the CoM shifter (capsule ballast) does nothing; attitude on re-entry only | `godot.log` 5459 |
| G4 | `Component.GetComponents(Type)` missing (ROLib `getSolverEngineModule` x4, `ROLAnimateEngineHeat`) | engine heat glow; cosmetic | `godot.log` 11038 |
| G5 | `GameEvents.onMissionFlagSelect` (x40, `ROLFlagDecal`), `UIPartActionResourceEditor.resourceMax` (x21, `ROLModInterop.UpdatePartResourceDisplay`), `GameEvents.onEditorDefaultVariantChanged` (x19), `DatabaseLoader`1` (x8), `GameDatabase.databaseShaders` (x1), TU `getTextureSetNames` NRE x44 | decals, part window, texture sets; cosmetic or editor | digest in `harness-launch.json` |
| G6 | B9PartSwitch: `Could not value parse as color: Ocean` (also `OliveDrab`, `MediumGrey`) — B9's `ColorParser` looks names up in `XKCDColors`, and the stub declares only a few (`modhost/Stubs/Assembly-CSharp/Aerodynamics.cs:697`, `FlightComputers.cs:1520`) | a fatal-error dialog and the `ModuleB9PartSwitch` subtypes of that part not loaded (tank switching) | `godot.log` 11317-11321 |
| G7 | AJE `SolverJet.CalculatePerformance` `Math.Sign(NaN)` x18 | none for the Diana (no jets) | plan 2365 remaining |

### Deferred (left out of `-mods`)

Plan 2365 recorded that Deferred throws a TypeLoad on `UnityEngine.ReflectionProbe` and kills the run; `RealHeatFromDllTests` fails on the same
type (2365 Outcome). Decision: the host should both (a) declare a `ReflectionProbe` stub (a component with the members the mods reference, inert), and
(b) contain a TypeLoad thrown from a mod's addon start so it is counted in `modExceptions` and does not end the run. Not measured here (one launch at a
time, the run is long); slice D measures it.

## Fix (slices, in order)

- **A. Harness `launch` presses until the craft is free.** After the first press, while `session.IsClampHeld` (`DemoFreePlaySession.Clamp.cs:61`)
  is true and fewer than 3 extra presses were made, press stage again 1.0 s after the last press. A craft whose clamps share the engine stage (Kerbal X)
  is free after the first press and is unchanged. Write `stagePresses` (count) and per trace line `thrustN` (`session.ThrustForceNewtons`) and
  `clampHeld` into the JSON, so "no thrust" can be read from a measurement and not from the spawn line. Also: the spawn `Craft diag` line says
  `thrust(at spawn, before staging)=` so it is not misread again.
- **B. `HingeJoint` stub (G1).** Add `UnityEngine.HingeJoint` (and `JointSpring`/`JointLimits`/`JointMotor` structs if the IL references them) to the
  PhysicsModule stub, inert, members as `modil --refs` lists for ROLib and every other mod in the set. Re-measure the Diana's dry mass.
- **C. RealFuels engine configuration (G2).** `ModuleRCS.GetConsumedResources()` (returns the propellants' definitions), `FloatCurve.delimiters`
  (the type and value `modil` shows), and the `SetupFX` NRE (find the null with `modil` on the lambda). Then `SetConfiguration` completes.
- **D. Deferred.** `ReflectionProbe` stub; the addon-start TypeLoad is caught and counted. Run with Deferred in `-mods`.
- **E. Smaller members (G3, G4, G6).** `PhysicsGlobals.ThermalDataDisplay`, `Component.GetComponents(Type)`, the full `XKCDColors` name list as
  static `Color` properties (the public xkcd colour survey names; check B9's lookup with `modil` first: field, property, or a dictionary).
- G5 and G7 are left for a later plan (cosmetic or not on this craft).

## Acceptance

- Diana `-harness launch` (default single-press settings plus slice A, no `PERIAPSIS_LAUNCH_STAGE_EVERY`): `stagePresses` 2, `clampHeld` false after
  the second press, altitude at t = 30 s above 1,000 m, `thrustN` > 0 from the first press on, `rejectedPhysicsSteps` 0.
- After B: `Craft diag` dry mass of the Diana above 2,569 kg (report the number; the original's VAB reading goes on the owner test list), no
  `HingeJoint` TypeLoad and no `ModuleROTank.Update` in `modExceptions.top`.
- After C: no `ClearRCSPropellants`, `HermiteCurve.Load` or `SetupFX` entry in `modExceptions.top`.
- After D: a run with Deferred in `-mods` finishes with exit 0 and the harness JSON written.
- After E: no `Could not value parse as color` in `godot.log`; no `ThermalDataDisplay` or `GetComponents` entry.
- Stock: Kerbal X `-harness launch` without mods: `stagePresses` 1, altitude at 30 s within 10 % of `main` (3,887 m in 2365j-out-5).
- Two-Stage Lander without mods: `stagePresses` 1 (it has no clamps), stays on the pad, `thrustN` about 59 kN (+-10 %) after the press, which
  confirms root cause 2.
- Quick tier, ModHost.Native tests, 0 new warnings.

## Risks

- Slice A changes the `launch` scenario for every clamped craft whose clamps sit in a later stage than the engines; earlier measurements of such
  craft were of a craft held on the pad, so they were wrong anyway. Name any baseline that moves.
- An inert `HingeJoint` lets ROTank run further and reach the next missing member; expect a new top line and follow it inside slice B if it is a
  member, not a new subsystem.

**Fixes:** (to fill in at merge)

## Outcome

### Slice A (`launch` presses until free, records thrust): done

Changes: `godot/Scripts/Harness/Harness.cs` (press logic after the first press; `stagePresses`, and `thrustN`/`clampHeld` in the half-second
trace), `sim/Presentation/SessionDiagnostics.cs` (`spawnThrust=... (before staging)`; no parser of the old word existed in the repo).

- Diana (`Diana Mk_ 1.craft`, `-mods` = nodeferred list, `PERIAPSIS_MODHOST_NATIVE=1`), plain `-harness launch`, run `C:\tmp\2367i-out-1`:
  `stagePresses` 2 (t = 1.0 and 3.0 s), `thrustN` 0 at t = 0.5, 980,660 N from t = 1.5, `clampHeld` true at t = 2.0 and false from t = 2.5,
  altitude 16.87 m (t = 2.0) -> 17.56 (2.5) -> 27.43 (4.0) -> 60.07 (6.0) -> 195.35 (10) -> 982.44 (20) -> 2,500.27 m (30 s), `rejectedPhysicsSteps` 0.
  Acceptance met. The `Craft diag` line reads `spawnThrust=0,0N (before staging)` and `dryMass=2569,05kg totalMass=48446,42kg` (the dry mass is
  slice B's).
- Kerbal X stock (no mods, `C:\Users\mariuse\Repos\KSP\Kerbal Space Program`), `-harness launch`, run `C:\tmp\2367i-out-2`: `stagePresses` 1,
  altitude at 30 s 3,887.03 m (2365j-out-5: 3,887 m), `rejectedPhysicsSteps` 0. Acceptance met (0 % difference).
- Two-Stage Lander stock, run `C:\tmp\2367i-out-3`: `stagePresses` 1, altitude 8.28 -> 8.22 m, `rejectedPhysicsSteps` 0.
  **The acceptance's thrust figure is not met, and root cause 2 is not confirmed.** `thrustN` is 240,000 N after the press (four engines at
  60 kN each, the full `maxThrust`; the plan assumed 14.8 kN each from the atmosphere curve at sea level, 59 kN in total). The `Craft diag`
  masses are dry 6,010 kg, total 11,410 kg (the plan's 7,143 kg was a different craft state). At 240 kN against 11,410 kg x 9.81 = 112 kN the
  craft's thrust-to-weight is about 2.1 by the numbers, yet it stays on the pad (vertical speed 0.00 to 0.01 m/s from t = 1.5 to 30). So the
  Lander's hold is not explained by the thrust arithmetic: the cause is open (the thrust the session reports may not reach the body, or the
  legs hold it; not measured here). Recorded in `docs/plans/known-bugs.md`; not chased in this plan.

Targeted tests: `SessionDiagnostics260Tests` 4 passed, 0 failed. Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors (incremental).

### Slice B (`UnityEngine.HingeJoint`): done for the TypeLoad; the mass claim is not borne out

Changes: `modhost/Stubs/UnityEngine.PhysicsModule/Joints.cs` (`public partial class HingeJoint : Joint {}`, inert; the base `Joint` members it
needs already exist), new test `modhost/Tests/HingeJointStandInTests.cs` (1 test, passed).

`modil --refs HingeJoint` over every non-Squad DLL of the realism set (`C:\tmp\2367i-rss\GameData`): one method, `ROLib.ModuleROTank::CreateJoint`
(`AddComponent<HingeJoint>`), then `UnityEngine.Joint::set_connectedBody/anchor/axis/breakForce/breakTorque` on the base type. No other DLL names the
type; `modil --refs Joint` gives only the base-type members already in the stub. The hinge is not one of the joint kinds that make a vessel
link (`NativeModuleProvider.VesselLinks`), so it joins nothing.

- Diana, plain `-harness launch`, run `C:\tmp\2367i-out-4`: `HingeJoint` lines in `godot.log` 0 (was 64 TypeLoads). `modExceptions.top` has no
  `ModuleROTank.Update` (it was x84 at the top). Total `modExceptions.total` 299 (slice A's run `2367i-out-1`: 435).
  `stagePresses` 2, `rejectedPhysicsSteps` 0, altitude at 30 s 2,500.27 m (unchanged from slice A).
- **The mass claim does not hold.** The plan said ROTank never sizes its tank, so the Diana's dry mass (2,569 kg) misses the procedural tanks'
  mass and the thrust-to-weight is too high. After the fix the `Craft diag` line still reads `dryMass=2569,05kg totalMass=48446,42kg` (the spawn
  line is read from the craft's catalogue before any module runs), and the end-of-run `inventoryMassEndKg` is 46,132.44 kg in both runs,
  bit-identical. So the exception is gone and nothing in the sim's mass changed. Whether the tanks' mass reaches the craft at all is not
  measured here; the owner's VAB reading of the original's dry mass is on `docs/plans/owner-test-list.md` (`[Original + mods: realism set]`).
  The thrust-to-weight argument for the lift-off block is therefore not supported; the Diana lifts off with slice A alone.

Acceptance check: no `HingeJoint` TypeLoad and no `ModuleROTank.Update` in `modExceptions.top`, met. Dry mass above 2,569 kg, not met (2,569.05
kg). ROTank did not reach a further missing member (no new top line).

Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors. ModHost.Native test project: targeted 1 passed.

### Slice C (RealFuels `SetConfiguration`): two of three members added; the `SetupFX` null is not found

Changes: `modhost/Stubs/Assembly-CSharp/Engines.cs` (`ModuleRCS.GetConsumedResources()`: the definitions of its propellants; the existing
`GetConsumedResources` was on `ModuleDataTransmitter` in `FlightComputers.cs`, so the RCS call was still missing), and
`modhost/Stubs/Assembly-CSharp/Converters.cs` (`public static char[] delimiters = { ' ', ',' }` on `FloatCurve`, the field ROUtils reads with
`ldsfld`). Test: `modhost/Tests/RealFuelsConfigStandInTests.cs` (2 tests, passed; `modhost` 3 of 3 with slice B's).

- Diana, plain `-harness launch` with the slice B stubs, run `C:\tmp\2367i-out-5`: `modExceptions.total` 284 (was 299 in slice B's run
  `2367i-out-4`, 435 before the plan). `top` no longer has `ClearRCSPropellants` (x3), `HermiteCurve.Load` (x8), or `FloatCurve.delimiters`.
  `godot.log`: `Method not found ... ModuleRCS.GetConsumedResources()` 0, `Field not found ... FloatCurve.delimiters` 0 (were 3 and 8).
- Still there: `RealFuels.ModuleEngineConfigsBase.<SetupFX>b__66_0` NullReferenceException x9. The lambda is `configs.Where(x => x.GetValue("name") != configuration)`
  (modil), so a CONFIG node in `configs` has no `name`. `OnLoad` builds those nodes with `new ConfigNode("CONFIG")` and `CopyTo` (the stub copies
  every value), so the nameless node is in the source. The one nameless CONFIG block in the install's cfg text (scan of all 577 cfg files with
  CONFIG blocks) is `RealismOverhaul/RO_SuggestedMods/Knes/KNES_Ariane.cfg:51`, under patches for `Knes_*` parts not installed; so the source
  is elsewhere, not found (recorded in `docs/plans/known-bugs.md`). The fix was not a tolerance in the stub: a `name` default would hide it.
- Effect on the flight, measured: none. Altitude at 30 s 2,500.27 m in slice B's and slice C's runs; `rejectedPhysicsSteps` 0. The engines still
  thrust (the session reads the part definition; `SetConfiguration` aborts part way).
- Acceptance: `ClearRCSPropellants`, `HermiteCurve.Load` out of `top`, met. `SetupFX` out of `top`, not met (9 remain).

Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors.

### Slice D (Deferred): the ReflectionProbe type is in; Deferred's scene load still stops at the next missing member

Changes: `modhost/Stubs/UnityEngine.CoreModule/ReflectionProbeMembers.cs` (`ReflectionProbe : Behaviour` with the 14 members the mods reference,
`RenderProbe()` returns `int` (Deferred pops its result), and the four enums in `UnityEngine.Rendering`), `modhost/Stubs/Assembly-CSharp/FlightReflectionProbeMembers.cs`
(`FlightReflectionProbe` with `probeComponent` and `OnSettingsUpdate`; `FlightCamera.reflectionProbe`), `modhost/Stubs/Assembly-CSharp/GameSettingsValues.cs`
(`LIGHT_QUALITY`, `REFLECTION_PROBE_REFRESH_MODE`, `REFLECTION_PROBE_TEXTURE_RESOLUTION`, the install's values), `modhost/Stubs/UnityEngine.CoreModule/Drawing.cs`
(`QualitySettings.pixelLightCount`), `docs/analysis-tools/modil` (new mode `--sigs <Owner::Member>`: full signatures of the member references, since
`--refs` prints names only), tests `modhost/Tests/ReflectionProbeStandInTests.cs` (1 passed).

- Diana with `-mods` = `C:\tmp\2365-mods.txt` (Deferred included), plain `-harness launch`: the run exits 0 and writes `harness-launch.json` in all
  three runs (`2367i-out-6`, `-7`, `-8`). `stagePresses` 2, `rejectedPhysicsSteps` 0, altitude at 30 s 2,500.27 m (the same as without Deferred).
  `modExceptions.total` 286, 285, 285. The Deferred entry in `top` is the scene-load method (`Deferred.Deferred.OnSceneLoaded`), one per run, and
  its first missing member moved each run: `ReflectionProbe` TypeLoad (out-6), `GameSettings.REFLECTION_PROBE_TEXTURE_RESOLUTION` (out-7),
  `QualitySettings.set_pixelLightCount` (out-8), then `Shader.SetGlobalTexture(string, Texture)` (next). So Deferred's start no longer fails on the
  type; its lighting does not run until the 28 Unity members it names are stubbed (`docs/plans/known-bugs.md`; not done here).
- The "addon start TypeLoad counted, not ending the run" part already holds: `DatabaseLoader`1` (a generic KSP type missing from the stand-in,
  BlendshapeModelLoader, TexturesUnlimited, Shabby) is logged per use and the run ends normally (exit 0 in every run here). Not changed.
- `RealHeatFromDllTests` with `PERIAPSIS_RSS_CORPUS` = `C:\tmp\2367i-rss`: 4 passed, 0 failed (plan 2365 recorded the ReflectionProbe failure).

Acceptance: exit 0 and JSON written with Deferred, met; altitude above 1,000 m, met; `RealHeatFromDllTests` passes, met. Deferred's lighting itself
runs: not met (a follow-up on the known-bugs list).

Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors (the Godot build of slice D).

### Slice E (small members): done

Changes: `modhost/Stubs/UnityEngine.CoreModule/Objects.cs` (`Component.GetComponents(Type)`, the object's components of that type; the
`GameObject` one existed), `modhost/Stubs/Assembly-CSharp/RealismWorldMembers.cs` (`PhysicsGlobals.ThermalDataDisplay` static, false),
`modhost/Stubs/Assembly-CSharp/XKCDColorsB9Names.cs` (`XKCDColors.Ocean`, `OliveDrab`, `MediumGrey`: the three names the realism set asks for
[H: survey hex codes]). B9's `ColorParser` (modil: `B9PartSwitch.Utils.ColorParser..cctor`) reads every static `Color` property of
`XKCDColors` into a dictionary, so a name is a property. The Diana log named only `Ocean` (one fatal dialog per name); the other two come from
plan 2367's list. Tests: `modhost/Tests/ComponentAndColourStandInTests.cs` (5 passed).

- Diana with the full set (`-mods` = `C:\tmp\2365-mods.txt`, Deferred included), plain `-harness launch`: run `C:\tmp\2367i-out-11`
  (and `-9`, `-10`, `-12`, the same launch; the three that finished gave identical numbers, which is the determinism check). `stagePresses` 2,
  `rejectedPhysicsSteps` 0, altitude at 30 s 2,500.27 m, max vertical speed 192.34 m/s, speed at the end 192.44 m/s.
  `modExceptions.total` 229 (out-11; the same in -9 and -10). Acceptance: `Could not value parse as color` 0, `ThermalDataDisplay` 0,
  `GetComponents(System.Type)` 0 lines in `godot.log`. Met.
- `Method/Field not found` lines in `godot.log` after all slices: 89 (the G5 members: `GameEvents.onMissionFlagSelect`, `UIPartActionResourceEditor.resourceMax`,
  `GameEvents.onEditorDefaultVariantChanged`, `Animation.GetClip(string)` (x4, not in the plan), and Deferred's next member). Not fixed here (G5 is left by the plan).

Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors (incremental).

### Final checks (after slice E)

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors. `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: `Passed!` Data 1,095 (0 failed), Sim 5,607 (0 failed), ModHost.Native 795
  (0 failed, 10 skipped): three lines.
- Stock regression, `-harness launch` with no mods, `Kerbal X.craft` from the reference install (`C:\tmp\2367i-out-13`): 1 stage press, altitude at
  30 s 3,887.03 m (2365j-out-5: 3,887 m), `rejectedPhysicsSteps` 0. It still climbs. Two-Stage Lander stock: 1 press, stays at 8.2 m, thrust 240 kN
  (slice A; the open item is in known-bugs).
- The Diana, plain `-harness launch`, the key measurement: `stagePresses` 2, `thrustN` 980,660 N from t = 1.5 s, `clampHeld` false from 2.5 s,
  altitude 2,500.27 m at 30 s and still climbing (vertical speed 192.34 m/s at 30 s, speed 192.44 m/s), `rejectedPhysicsSteps` 0,
  `modExceptions.total` 229 with the full set (`-mods` = `C:\tmp\2365-mods.txt`, Deferred included). Before the plan: 435 exceptions and no lift-off
  (2365, nodeferred set). Without Deferred after slice C: 284. The same numbers in `2367i-out-9`, `-10`, `-11`, `-12` (repeat runs: deterministic).
  `Craft diag` still reads dry mass 2,569.05 kg (the owner test item).
- Not done (open, on the known-bugs list or the plan's own "later plan"): the Two-Stage Lander's stay on the pad (root cause 2 refuted: 240 kN,
  not 59 kN), the `ModuleEngineConfigsBase.SetupFX` null (9, source CONFIG not found), Deferred's 28 missing Unity members, G5 and G7.

Causes against the plan, by slice: A confirmed on the Diana; B the TypeLoad confirmed and fixed, the dry-mass explanation of the thrust-to-weight
not supported; C two of three members added, the `SetupFX` null not found; D the ReflectionProbe type confirmed, RealHeat's tests pass, Deferred's
scene load still short by its next members; E confirmed, the three colour names added.
