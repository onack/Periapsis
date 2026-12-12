# Plan 2314: TAC Life Support uses supplies in flight

Branch `2314-tac-in-flight`, from `2312-tac-integration` (eceea6e3). Not pushed. Follows plan 2311 (TAC integration) and plan 2312 (the mod's
pad test and the rails blocker).

## Problem

Plan 2312 left the three in-flight TAC tests skipped on a blocker: "TAC deletes the craft's record at the move to rails". The plan's reading was
that the host's stand-in went `loaded = false` with no parts when the session moved the craft to rails.

## What this plan found

### 1. The branch of TAC that deletes the record (decompiled IL, confirmed)

`TacLifeSupport.dll` (the mod's own DLL, read with `ildasm` from the Windows SDK, the copy kept in the run's scratchpad) has one deletion
routine, `LifeSupportController.checkDictionaries`, which walks `gameSettings.knownVessels` and queues a vessel for removal when:

- `FlightGlobals.FindVessel(id) == null` (the vessel is gone), or
- the vessel is found, its `Vessel.crewedParts == 0`, and `VesselInfo.numFrozenCrew == 0`.

Every queued vessel goes through `RemoveVesselTracking`, which logs "Deleting vessel ... - vessel does not exist anymore" for any reason, and
removes the crew with the record. So the log line in the blocker is not specific to a missing vessel: it is the removal of either kind.

### 2. What actually emptied the craft (not the rails move)

With the test's pad lift-off, the sim's own `ApplySurfaceHold` -> `ApplyImpactResult` -> `BreakUpOnImpact` -> `World.RemoveParts` removed all
three parts (the pod, the tank and the engine) about 7 to 20 s after the lift-off, while the craft was still in physics and FLYING. The test cut
the throttle at the first FLYING frame, the pod fell back and broke up on the pad. With no crewed part left, `crewedParts` was 0 and TAC deleted
the record. A stand-in with no parts is the same state the blocker described.

The rails move itself did not cause it. Evidence (`Diag` runs, since removed):

- No mod: the same craft and lift-off keep 3 assembly parts (60 steps).
- Mods on, pad lift-off: parts 3 -> 0 at the first breakup, `RemoveParts` with all three part ids, stack from `BreakUpOnImpact`.

### 3. A fixture that does not crash

The craft in a circular 100 km orbit (`DemoFreePlaySession.TrySpawnSingleCraftOrbital`, then `CrewPrimaryFromRoster` for the crew; the orbit spawn
carries no crew) stays `ORBITING` with 3 parts, 1 crew and `loaded = true`. At 1x it is in physics; at 1,000x (`Step(2.0, 1000.0)`) the session
is on rails (`PrimaryPhysics` null) and the stand-in is still `loaded`, with its 3 parts, its crew and its charge falling at the mod's rate. So the
host keeps an on-rails craft loaded and steps the mod for it, which is the behaviour the owner asked for. No host change was needed for this.

## Changes

- `modhost/Tests/TacLifeSupportFlightTests.cs`: the flights are in orbit (`FlyInOrbit`); the pad test is unchanged. Three tests:
  - `One_crew_member_uses_food_water_and_oxygen_at_the_mods_rates_over_600_seconds`: active, passes.
  - `A_lone_pod_runs_out_of_charge_...`: skipped with `PowerBlocker` (see below). The expected death is corrected from 15,670.6 s to 44,470.6 s
    (see 5).
  - `A_save_and_resume_...`: skipped with `ResumeBlocker` (see below).
- `docs/plans/known-bugs.md`: the rails entry (plan 2312) is deleted (its cause is in 2; the stand-in keeps its parts on rails in orbit). Two open
  entries replace it: the power floor and the resumed craft.
- No change to `sim/`, `godot/` or the host.

## 5. The electricity death time (read from the mod's IL, not yet observed)

The electricity handler (`LifeSupportController`, the method that calls `NeedElectricity`) kills a crew member when
`ut - lastElectricity > MaxTimeWithoutElectricity * max(ElectricityMaxDeltaTime, TimeWarp.CurrentRateIndex)`. `ElectricityMaxDeltaTime` is 1
(`LifeSupport.cfg`), and `TimeWarp.CurrentRateIndex` at 1,000x is 5 (KSP's table 1, 5, 10, 50, 100, 1000, ...). So the limit under 1,000x is
7,200 x 5 = 36,000 s after the last electricity, not 7,200 s. The expected death is therefore 8,470.6 + 36,000 = 44,470.6 s, not 15,670.6 s.
The test's expected value uses this rule. Not yet observed (see the open item).

## Outcome (numbers)

Run: `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter TacLifeSupportFlightTests` with the mod corpus copy.

- Rates over 600 s (one crew, orbit, 1x), expected from `LifeSupport.cfg`:
  - food 0.0101393 (expected 0.0101562, -0.17 %)
  - water 0.00670166 (expected 0.00671285, -0.17 %)
  - oxygen 1.02641 (expected 1.02812, -0.17 %)
  Passes (10 % tolerance).
- Pad, 600 s, prelaunch: food, water, oxygen unchanged. Passes.
- Power-out under 1,000x (orbit, `Step(20, 1000)`): charge 300 falls to 18.08 at 8,000 s, to 0.374994 at about 8,500 s (predicted empty
  at 8,470.6 s) and then does not fall further. The crew is alive at 66,000 s (1.5 times the predicted death). Skipped.
- Save and resume (orbit): before the save, food 1.0919388, water 0.721654764, oxygen 110.525652, charge 289.410416 at 300 s; after the resume
  the same values to 9 digits, one crew member, one mod state. Food used in the 300 s after the resume: 0 (predicted 0.0050781). Skipped.

## Open (in known-bugs)

- The power floor at 0.374994: the host's part and the sim's tank agree on the value, so the mod's draw at the last 0.375 is either not made
  or not counted. Not resolved.
- The resumed craft does not consume after `FlightResume.Apply`. Not resolved.
- Harness step 5 (Godot flight with TAC and the Life Support Monitoring window, screenshot): not run in this plan.

## Findings on the charge floor and the death rule (IL, second pass)

- Floor (open item resolved as not a host bug). `LifeSupportController.ConsumeElectricity` (TAC IL) computes the need as
  `estimatedRate x min(ut - lastElectricity, GlobalSettings.MaxDeltaTime)` and checks it whole against `VesselInfo.remainingElectricity`
  (`HaveEnoughResource`). TAC never draws a partial amount, so any residual below one call's need is kept. The host matches that flow.
  Measured: 20 s steps at 1,000x stop at 0.374994 (need about 0.68 per step); 1 s steps stop at 0.0208275 (need about 0.034). The residual
  is one call's need, so it depends on the step size the host gives the mod. The mod's own calls come from `FixedUpdate` (every physics tick).
- Death (the expected value is not confirmed). In the no-power branch the death test is `ut - lastElectricity > MaxTimeWithoutElectricity x
  max(ElectricityMaxDeltaTime, rateIndex)` (checked before the update). After that check, every no-power call sets
  `lastElectricity = min(lastElectricity + Random(500..2000), ut)`, so `lastElectricity` is clamped to `ut` on each call. The gap seen by the
  check is therefore the time since the previous call, not the time since depletion. With calls at the tick rate the crew cannot die by
  electricity in a loaded craft. Measured: after depletion, 20,000 s of 20 s steps and one 40,000 s step left the crew alive
  (ut 100,673). The 44,470.6 s expectation assumes the clock keeps running from depletion; the mod's code does not do that while the craft
  is in the FixedUpdate loop. Whether the original game differs depends on when `FixedUpdate` skips a loaded vessel; not checked.
- Decision: the power test stays skipped with the blocker "no crew death by electricity while loaded (TAC clamp), not a host draw
  floor". The expected value is not set from the IL because no death was observed and the rule gives none under the tick cadence.
- Resume test: not yet investigated in this pass (open).

## Outcome, second pass (all four TAC flight tests pass, none skipped)

- Power (`A_lone_pod_runs_out_of_charge_to_one_calls_residual_and_a_loaded_crew_does_not_die_under_steady_stepping`): steady 1 s steps at
  1,000x. Charge first below one call's need (0.0354167) at 8,472 s (expected 8,470.6 s to empty, within 10 %). Residual 0.0208275 at 12,000 s.
  After 3,000 more game seconds the crew is alive and `LastCrewLoss` is null. The test asserts the mod's behaviour, not a death time.
- Save and resume (`A_save_and_resume_...`): the cause of the skip was the test, not the host. The resumed session was created while
  `ExternalModules.Provider` was null, so no mod stepped there. Fixed by assigning the resume's provider before `FlightSessionBootstrap.Create`.
  Food used in 300 s after the resume: 0.0050612 (expected 0.00507812, -0.33 %). Before-save values restored to 9 digits.
- Rates and pad tests: unchanged, passing.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1067 passed; ModHost.Native 753 passed, 10 skipped,
  0 failed; Sim 5529 passed. Three `Passed!` lines, 0 failed.
- Godot build (`dotnet build godot/Periapsis.Godot.csproj --no-incremental`): 0 warnings, 0 errors.
- Harness step 5 (Life Support Monitoring screenshot): not run. The Godot head has no TAC toolbar wiring; a flight check modelled on
  `ScansatFlightCheck` would be needed. Not done in this plan.
- Owner check: whether a loaded crew dies from no power in the original is on `docs/plans/owner-test-list.md` (TAC Life Support).
