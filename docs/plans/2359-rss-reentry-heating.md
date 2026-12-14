# Plan 2359: re-entry heating with the realism set (the heating mod's numbers reach our thermal model)

**Status:** diagnosis and plan; not implemented. Branch `2359-rss-reentry-heating`.
**Follows:** plan 2332 slice E3 (RealHeat and ModularFlightIntegrator bind whole, load only), plan 578 (our convective law), plan 118 (ablation).
**Fixes:** nothing in `known-bugs.md` (no entry was open).

## Problem

With the realism set (`PERIAPSIS_MODHOST_NATIVE=1`, mod list of `C:\tmp\2332o-mods.txt`) the heating mod loads but does nothing: the
flight-integrator fields it reads and writes are never filled or read, so a re-entry under the realism set is heated by our stock law
with stock `Physics.cfg` constants at realism speeds.

## What in the realism set touches heating (`C:\tmp\ksp-rss-copy\GameData`)

| Mod | What it does to heating | How (from `modsigs`/`modil` on the DLL) |
|---|---|---|
| `ModularFlightIntegrator.dll` | Subclass of `FlightIntegrator` that routes every virtual step to hooks other mods register | `ModularFlightIntegrator::UpdateThermodynamics` = invoke `UpdateThermodynamicsPre` handlers, then the override or `base.UpdateThermodynamics()`, then `...Post` handlers. `FixedUpdate` = override or `base.FixedUpdate()`. Touches no `Part` field itself |
| `RealHeat.dll` | Replaces the shock temperature and scales the convective coefficient | Registers `RealHeat.UpdateThermodynamicsPre` via `RegisterUpdateThermodynamicsPre`. Reads `FlightIntegrator.staticPressurekPa, spd, atmosphericTemperature, density, mach, dynamicPressurekPa, convectiveCoefficient`, `CurrentMainBody`. Writes `FlightIntegrator.externalTemperature` (and `Vessel.externalTemperature`) from its own temperature-vs-speed curve (`AtmTempCurve.EvaluateTempDiffCurve`, gas data in `RealHeat/AtmData.cfg`), `convectiveCoefficient` = old value x `LerpUnclamped(minConvectiveCoefficientMultLowQ, 1, q x dynamicPressureMultiplier)`, `DensityThermalLerp` (shock density), `backgroundRadiationTemp(Exposed)`. Sets the `OcclusionCone` multipliers at start |
| `RealismOverhaul` configs | Physics constants and part thermal keys | `RO_Physics.cfg` and `RealSolarSystem/PhysicsModifier.cfg` patch `@PHYSICSGLOBALS` (`machConvectionFactor 7 -> 1.05`, `machTemperatureScalar 21 -> 7.5`, `newtonianConvectionFactorBase 8.14 -> 4.0`, `newtonianMachTempLerpEndMach 5 -> 4`, `turbulentConvectionMult 50 -> 25`, ... — the merged result is `GameData/ModuleManager.Physics`). `RO_Heatshields.cfg` turns `ModuleHeatShield` into stock `ModuleAblator` with RO values; 21 `maxTemp`, 12 `skinMaxTemp`, 1 `skinMassPerArea` patches |
| Not present | Deadly Reentry, Kerbalism, SystemHeat | — |

`RealismOverhaul.dll`, `RealFuels.dll` and `SolverEngines.dll` read part temperatures (`part.temperature`, `AddSkinThermalFlux`) but compute
no aerodynamic heating.

In the original, the stock integrator computes the flow constants (density, Mach, shock temperature, convective coefficient) in its
`FixedUpdate` before `UpdateThermodynamics`, and `UpdateThermodynamics` integrates the parts' heat from them [P: the published
flight-integrator mod mirrors this order; its `UpdateThermodynamicsPre` hook exists so a mod can edit the constants between the two].
So in the original the mod never integrates heat: it edits two numbers, and the stock integrator applies them to every part, ablators
included.

## Causes

1. **The thermal step is never called.** `modhost/Stubs/Assembly-CSharp/FlightIntegrator.cs:46-63` (`FixedUpdate`) runs only
   `UpdateAerodynamics`; `UpdateThermodynamics` (`:94`) is an empty virtual nobody calls. The flight-integrator mod's override, and with it
   the heating mod's pre-hook, never runs [C: no caller in `modhost/` — `grep UpdateThermodynamics` finds only the declaration].
2. **The flow constants are never written.** `modhost/Stubs/Assembly-CSharp/FlightIntegratorMembers.cs:58-68` declares
   `atmosphericTemperature, externalTemperature, convectiveCoefficient, density, dynamicPressurekPa, staticPressurekPa, spd` and nothing
   assigns them (the doc comment says "load only"). The heating mod, if called, would read 0 for every input [C: by code].
   `NativeModuleProvider.cs:2635-2642` fills only the *vessel's* `atmosphericTemperature`/`externalTemperature` (air temperature, "[H: no
   shock heating]").
3. **Nothing carries a mod's flow back to our thermal model.** `sim/Presentation/DemoFreePlaySession.Thermal.cs:449-466` builds the
   `ThermalFlow` (ambient, recovery temperature, coefficient) from our atmosphere and `ConvectionLaw` alone; the only mod input to the
   thermal step is per-part `AddThermalFlux` (`:573`, plan 1614). `IExternalModuleProvider` (`sim/World/ExternalModules.cs:499`) has no
   per-vessel flow member.
4. **The realism physics constants are not read.** `sim/Presentation/BootstrapData.cs:338-342` parses `<install>/Physics.cfg` only.
   `ConfigDatabase` (`data/Content/ConfigDatabase.cs`) applies the mods' patches to GameData configs, but no `PHYSICSGLOBALS` node is in
   that database, so `@PHYSICSGLOBALS` (RO, RSS) patches match nothing. The realism set runs with `machConvectionFactor = 7` and
   `machTemperatureScalar = 21` where it asks for 1.05 and 7.5 [C: install's `Physics.cfg` has 8.14/21; `ModuleManager.Physics` 4.0/7.5].
5. **(sim side, regime only the realism set reaches) the recovery temperature takes the perfect-gas stagnation temperature at
   hypersonic Mach.** `sim/Thermal/PartThermalModel.cs:201-206` returns `max(T(1 + 0.2 M^2), lerp(stagnation, shock))`. At stock speeds
   (Mach 7) the shock term wins; at realism orbital speed (Mach 25) the stagnation term (29,000 K) wins whatever the config's shock scalar
   is. [H] whether the original has the `max`; plan 578 fitted only stock speeds. A mod's `externalTemperature` (cause 1-3 fixed) replaces
   the whole value, so this matters only for the realism set without RealHeat. Recorded here, not fixed (slice F proposes a known-bugs entry).

## The gap, measured on our side

Our flow at a realism re-entry point (7,600 m/s, 70 km: density 8.3e-5 kg/m^3, air 220 K, sound 297 m/s, Mach 25.6), computed with
`ConvectionLaw.Coefficient` and `PartThermalModel.RecoveryTemperature` as the code stands [P: hand evaluation of the two formulas, not a
flight run]:

| Constants | Coefficient (W m^-2 K^-1) | Recovery temperature | Flux into a 1,500 K skin |
|---|---|---|---|
| Stock `Physics.cfg` (what runs today) | 3,020 | 29,040 K (stagnation; shock term 17,100 K) | 83 MW/m^2 |
| RO `PHYSICSGLOBALS` (cause 4 fixed) | 453 | 29,040 K (stagnation; shock term 6,105 K) | 12.5 MW/m^2 |

Published peak stagnation heating for a capsule returning from low orbit is of the order of 1 MW/m^2 (a lunar return a few MW/m^2), so
today's number is roughly 80x high: any realism heat shield burns through. The heating mod's own numbers (cause 1-3 fixed) are measured
by slice D's probe; this plan does not guess them. No harness flight was run for this diagnosis (the formulas and the call graph settle
the causes); slice E is the flight measurement.

## Design

**Our sim stays the integrator; mods edit the flow constants, as in the original.** The heating mod does not integrate heat in the
original either, so there is no "mod integrator" to defer to. Concretely:

- **Host, per active vessel step** (`FlightIntegrator.FixedUpdate`, the stand-in's base, which the flight-integrator mod's `FixedUpdate`
  calls when no override is registered):
  1. fill the constants from the sim's own flow, which `ExternalVesselState` now carries (`ThermalFlowIn`: ambient K, our recovery K,
     our coefficient, density, speed, Mach, static and dynamic pressure): `atmosphericTemperature`, `externalTemperature`,
     `convectiveCoefficient` (ours / 1000, kW m^-2 K^-1 [H: the stock unit; the multiplier below does not depend on it]),
     `density`, `spd`, `mach`, `staticPressurekPa`, `dynamicPressurekPa`, `currentMainBody`, `densityThermalLerp`;
  2. `UpdateAerodynamics` per part (unchanged);
  3. call the virtual `UpdateThermodynamics()`: on the mod subclass that runs the pre-hooks (RealHeat), then the base;
  4. the base `UpdateThermodynamics` records what the constants are now: `externalTemperature` and the coefficient ratio
     `after / before` (1 when before is 0), plus `backgroundRadiationTempExposed` (kept, not used yet). It integrates nothing.
- **Provider -> sim:** `IExternalModuleProvider.ThermalFlowOverride(string vesselKey)` (default `null`), returning
  `ExternalThermalFlow(double ExternalKelvin, double CoefficientMultiplier)` only when a mod changed either (bit-equal values = no
  override, so the no-mods and non-heating-mod paths stay bit for bit as today).
- **Sim:** `BuildThermalSnapshot` applies an override for the primary vessel: `RecoveryKelvin = ExternalKelvin`,
  `ConvectiveCoefficient *= CoefficientMultiplier`. One physics tick of lag (the host steps after the sim) — accepted, the flow changes
  slowly against a 30 Hz tick. Ablation, skin/internal split, wake and occlusion stay ours and follow automatically.
- **Physics constants:** the config database gets a `PHYSICSGLOBALS` node seeded from `<install>/Physics.cfg` before the patch pass,
  and the session's `PhysicsConfig` is read from the patched node when mods are active (the original's module manager writes the merged
  node to `ModuleManager.Physics` and the game loads that [P: the published module manager's behaviour]). We patch ourselves rather than
  read `ModuleManager.Physics`, which another program wrote and may be stale for the selected mod set.
- **Part temperatures to the mods:** unchanged one-node mirror (`NativeModuleProvider.cs:2776-2779`) except `skinTemperature` takes our
  skin node where the part has two nodes (the ablator and RO modules read skin) — slice E2, small.

Rejected: letting the host run a stock-like integrator over the stand-in parts and copying temperatures back (two thermal models, the
sim's ablation/wake/occlusion lost); porting RealHeat's curve into the sim (a hand-written port, forbidden by plan 1728).

## Slices (Haiku-sized; task doc has the steps)

- **A (modhost):** host fills the constants and calls `UpdateThermodynamics`; base records the post-hook values; provider exposes
  `ThermalFlowOverride`. `ExternalVesselState.ThermalFlowIn` + `ExternalThermalFlow` record in `sim/World/ExternalModules.cs`.
- **B (sim):** session sends `ThermalFlowIn` and applies the override in `BuildThermalSnapshot`.
- **C (data/sim):** `PHYSICSGLOBALS` patched from the mod set; bootstrap reads it.
- **D (probe, install tier):** RealHeat's hook really runs under the realism set and its numbers are recorded.
- **E (flight, install tier):** realism capsule re-entry; skin temperature and ablator use. E2: skin node mirror.
- **F (docs):** `ModCompatibilityNotes` rows for RealHeat/MFI; owner-test-list item; known-bugs entry for cause 5.

## Tests and acceptance

| Slice | Test | Acceptance |
|---|---|---|
| A | `FlightIntegratorThermalTests` (modhost, install-free, `Tests/TestMod` gets a `FlightIntegrator` subclass whose `UpdateThermodynamics` sets `externalTemperature = 5000` and halves `convectiveCoefficient` before `base`) | override = (5000, 0.5 within 1e-12); a subclass that changes nothing gives `null`; the constants the subclass saw equal the `ThermalFlowIn` sent (density, Mach, spd within 1e-12) |
| B | `ExternalThermalFlowTests` (Sim, install-free, fake provider) | with override (5000 K, 0.5) the snapshot's flow has `RecoveryKelvin` 5000 and half the coefficient; with `null` every part temperature after 100 steps equals the no-provider run to the bit |
| C | `PhysicsGlobalsPatchTests`: install-free fixture (`Physics.cfg` + one `@PHYSICSGLOBALS` patch) and install-tier realism (`PERIAPSIS_RSS_CORPUS`) | fixture: patched key read, unpatched keys unchanged; realism: `MachConvectionFactor` 1.05, `MachTemperatureScalar` 7.5, `NewtonianConvectionFactorBase` 4.0 (1e-9); no mods: 7, 21, 8.14 |
| D | `RealHeatFromDllTests.The_heating_hook_edits_the_flow` (install tier, rss set) | one step at 7,600 m/s, 70 km: hook invoked (override non-null), `ExternalKelvin` finite, above ambient and below 29,040 K; `CoefficientMultiplier` in (0, 1]; values printed to the test log and copied into this plan's Outcome |
| E | `RealismReentryHeatingTests` (install tier, rss set; RO capsule with a `heatShieldTag[Mercury]` or `[Gemini]` shield, 7,600 m/s at 100 km, -1.5 deg flight path, retrograde hold) | the shield's skin peak below its `skinMaxTemp`; ablator used > 0 % and < 100 %; the pod's internal temperature below its `maxTemp`; no part destroyed. Peak flux printed (expected order 1 MW/m^2, not 80). Same run with RealHeat removed from the list prints its numbers too (negative control: must differ) |

Plus the quick tier (three `Passed!` lines) and 0 new warnings.

## Open questions (defaults taken)

- Unit of `FlightIntegrator.convectiveCoefficient` in the original: [H] kW m^-2 K^-1. Only the ratio crosses back, so the default is safe.
- `backgroundRadiationTempExposed` (RealHeat's radiative sink) is recorded but not applied; our radiation sinks to the ambient. Follow-up
  if slice E's cooling after the peak differs from the original's on the owner's machine.

## Outcome

Status: slices A, B, D, E2, E and F are committed; slice C was not done (per the brief). Nothing is pushed. Not yet proven: that RealHeat's
heating changes the craft's temperatures in the flight. The measurement below says the opposite at the one point measured.

**Committed (on `2359-rss-reentry-heating`, one commit per slice):**
- A (`ae98b492`): the host fills the flow constants and runs the thermal hook in the mirror's flight integrator. `modhost/Tests/FlightIntegratorThermalTests.cs`, 4 passed.
  Deviation: the test uses its own subclass, not `Tests/TestMod`.
- B (`7cbb4cfe`): the session sends the flow and applies the hook's override only when the convective coefficient is above zero.
  `ExternalThermalFlowTests.cs`, 3 passed; the thermal/ablat/reentry filter gave 73 passed.
- D (`49a90c19`): the probe of the hook at 60 km, 7,600 m/s (realism set, Kerbin). Measured 2026-12-14 on the first six steps: the hook's
  external temperature 208.40 to 208.44 K against an ambient of 208.40 K, coefficient multiplier 1.0000. The plan expected it above the ambient.
  The probe asserts the invariants and records the value. The first runs stalled past about seven steps (working set above 5 GB, no step
  returning) with `multithreadedTempCurve = True`; a run with it False never reported step 0. The local copy's setting is back to True.
- E2 (`1b275360`): `ExternalVesselState.PartSkinTemperatures` carries the sim's per-part skin and interior temperatures to the host. Not
  measured on its own.
- E (`46ca638f`): the realism re-entry entry (Gemini-rated LEO shield on a Mk1 pod, 100 km, 7,600 m/s, -1.5 degrees, retrograde hold), with and
  without RealHeat. **Both facts are Skipped.** The run sits in its first craft steps with low CPU and no step completing (one run: memory flat
  near 140 MB for minutes; another: climbing to 2.2 GB). Same family of stall as D. No re-entry numbers exist.
- F: this record, the `ModularFlightIntegrator` and `RealHeat` rows of `sim/Docs/ModCompatibilityNotes.cs`, and the owner test list item below.

**Gates run (commit `46ca638f`'s tree, before F's doc edits):** `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
`dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors. Quick tier
(`Tier!=Install&Tier!=Slow`): Data 1090 passed, ModHost.Native 775 passed and 10 skipped, Sim 5587 passed; 0 failed. The install-backed D probe
ran (`PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_RSS_CORPUS=<copy>`) and its invariant assertion passed; the two E facts are skipped.

**Open (for the next plan):**
- Diagnose the stall before any RealHeat flight number exists. The stall is in the first steps of the craft under the realism set, not in
  the hook alone: the probe stalls at about step 7 and the flight at its first steps. A stack dump of the test host would say which thread
  waits. Until then the realism entry stays skipped.
- Once it runs: the plan's point that the shock temperature is above the ambient at 60 km (the thin top of the atmosphere, where the
  density is about 4e-5 kg/m3) is not confirmed by the one measurement. Check the hook's value at 70 km and at lower altitudes too.
- Not applied: RealHeat's background radiation temperature (our radiation sinks to the ambient).

**Slice G (2026-12-14, the curve stand-ins; the Amendment above):** `AnimationCurve.AddKey` appends a key later than every key already
there; `FloatCurve.Insert` appends a key at or after the last one (extending `fCurve` by `AddKey` while it is in step with the keys, else
rebuilding it as before); `FloatCurve.Evaluate` finds the key by binary search. `modhost/Tests/CurveStandInTests.cs`: 24,000 keys in time
order equal the reverse-order build to the bit (keys, `fCurve`, 10 evaluation points, both ends); 200 keys in random order with duplicate
times equal a copy of the pre-change algorithm to the bit (keys, `fCurve`, `Curve`, 235 evaluation points plus the ends and NaN). The
24,000-key test is tagged `Slow` (AGENTS.md: over about 0.5 s): its reference is 24,000 middle inserts, each rebuilding the curve, about 38 s
in a Debug build of the stubs. The time is not asserted. The earlier stall's cost was the quadratic `Add` (the amendment's diagnosis).
- D (`The_heating_hook_edits_the_flow`, private copy, `PERIAPSIS_MODHOST_NATIVE=1`): passed in one minute. At 60 km, 7,600 m/s, the hook's
  external temperature stays at the ambient for steps 0 to 64 (208.40 K rising to 208.80 K, ambient 208.40 K), then steps to **5,744 K** at
  step 65; coefficient multiplier 1.0000. The six-step cap and its comment are gone; the probe asserts above ambient + 1 K and below 29,040 K.
- E (both facts un-skipped, one process each, private copy, 600 s): **no stall** (1 min 49 s and 1 min 59 s). Both fail the last assertion,
  "the shield's ablator was not used", because **the craft does not re-enter**: altitude rises from 100 km to 3,826 km by t = 600 s and speed
  falls from 7,600 to 7,134 m/s. Shield flux is -0.0 kW/m2 throughout, ablator 100 % left, so the thermal model sees no heating in this craft
  setup. Not investigated here: the sign of the entry path or the retrograde hold in the test's setup (`Entry`) is the first suspect.
  Tables (shield skin K (limit 2350) / pod interior K (limit 448); ambient 280 K throughout):

  | t (s) | alt (km) | speed (m/s) | with RealHeat: shield / pod | without RealHeat: shield / pod |
  |---|---|---|---|---|
  | 0 | 100.0 | 7600 | 288 / 288 | 288 / 288 |
  | 60 | 220.9 | 7503 | 287 / 288 | 287 / 288 |
  | 120 | 520.0 | 7351 | 287 / 288 | 287 / 288 |
  | 300 | 1703.9 | 7152 | 287 / 288 | 287 / 288 |
  | 600 | 3826.4 | 7134 | 286 / 287 | 286 / 287 |

  Ablator units 39.1 (100 %) in every row of both tables. Peaks: shield 288 K, pod 288 K. With and without RealHeat agree to the kelvin
  in every row shown, so at this point nothing in the flow separates them.
- Gates (2026-12-14, `--no-incremental`): `dotnet build Periapsis.sln`: 0 warnings, 0 errors. `godot/Periapsis.Godot.csproj`: 0 warnings,
  0 errors. Quick tier: Data 1093 passed, ModHost.Native 776 passed and 10 skipped, Sim 5587 passed, 0 failed (three `Passed!` lines).
  Sweep (`CurveStandInTests`, `FloatCurve`, `Curve`, `RealFuels`, `FlightIntegratorThermalTests`, `ExternalThermalFlowTests`): 13 passed,
  3 skipped, 0 failed.
- Slice H (2026-12-14, Amendment 2): `RealismReentryHeatingTests` installs the native body sources, asserts the session's body radius is
  above 6,000 km, and enters from 120 km at 7,800 m/s inertial on -2 degrees. Private copy (`C:\tmp\2359h-rss`), `PERIAPSIS_MODHOST_NATIVE=1`,
  `PERIAPSIS_RSS_CORPUS` set, one process per fact: full set passed; without RealHeat passed (destroyed at t 192 s). `RealHeatFromDllTests`: 4 passed.
  Build `Periapsis.sln --no-incremental`: 0 warnings, 0 errors. Quick tier: three `Passed!` lines (Data 1093, ModHost.Native 776 passed 10 skipped,
  Sim 5587; 0 failed).

  Full set (per second in the table; the run ended at t 377 s, not destroyed; first and last rows shown):

  | t (s) | alt (km) | speed (m/s) | shield skin K (limit 2350) | pod interior K (limit 448) | flux (kW/m2) | ablator (fraction) | recovery K |
  |---|---|---|---|---|---|---|---|
  | 0 | 120.0 | 7385 | 282 | 282 | 0.1 | 39.1 (100 %) | 375 |
  | 6 | 118.4 | 7387 | 296 | 282 | 4.8 | 39.1 (100 %) | 5772 |
  | 60 | 103.5 | 7401 | 420 | 282 | 24.7 | 39.1 (100 %) | 5641 |
  | 120 | 86.7 | 7370 | 1118 | 284 | 503.8 | 38.9 (99 %) | 5599 |
  | 186 | 67.7 | 6770 | 1454 | 293 | 1473.8 | 36.8 (94 %) | 5318 |
  | 201 | 63.1 | 6306 | 1467 | 295 | 1518.5 | 36.1 (92 %) | 5105 |
  | 246 | 48.4 | 3645 | 1118 | 304 | 450.3 | 34.5 (88 %) | 3383 |
  | 306 | 28.7 | 658 | 482 | 313 | -3.0 | 34.3 (88 %) | 438 |
  | 377 | 11.8 | 211 | 277 | 318 | -7.2 | 34.3 (88 %) | 243 |

  Peaks: shield skin 1,469 K, pod interior 318 K, shield flux 1,527.6 kW/m2, peak recovery 5,787 K, ablator 87.8 % left at the end.

  Without RealHeat (same start; rows line up by time; first, peak and last rows shown; destroyed at t 192 s, altitude 66 km):

  | t (s) | alt (km) | speed (m/s) | shield skin K (limit 2350) | pod interior K (limit 448) | flux (kW/m2) | ablator (fraction) | recovery K |
  |---|---|---|---|---|---|---|---|
  | 0 | 120.0 | 7385 | 284 | 282 | 201.4 | 39.1 (100 %) | 27514 |
  | 6 | 118.4 | 7387 | 782 | 282 | 218.4 | 39.1 (100 %) | 27510 |
  | 81 | 97.7 | 7402 | 1360 | 288 | 1140.5 | 37.9 (97 %) | 27466 |
  | 141 | 80.8 | 7308 | 1963 | 299 | 4453.6 | 33.1 (85 %) | 26781 |
  | 188 | 67.1 | 6714 | 2332 | 313 | 7877.8 | 23.9 (61 %) | 22659 |
  | 192 | 65.9 | 6602 | 2329 | 314 | 7834.6 | 22.9 (59 %) | 21922 (destroyed) |

  Peaks: shield skin 2,332 K (limit 2,350), pod interior 314 K, shield flux 7,877.8 kW/m2, peak recovery 27,514 K.

  Reading: the full set's peak recovery (5,787 K) is a fifth of the control's (27,514 K), and the peak flux is about five times higher without
  RealHeat (7,878 against 1,528 kW/m2). The full set's flux is above the 0.5 to 1 MW/m2 order of a Gemini return, within the 10 MW/m2 bound (recorded,
  not tuned). The 1,528 kW/m2 peak is a result of the realism set's flow; it is recorded here, not tuned.

## Amendment (2026-12-14, diagnosis of the D value and the E stall)

Slice C (`PHYSICSGLOBALS` patched from the mod set) is now on this branch (cherry-picked from `2359c-physics-globals`, `2a13bb2a`).

**One cause explains both problems: the stand-in `FloatCurve.Add` costs O(n²) per key, and RealHeat builds a 24,000-key curve.**

Evidence (2026-12-14, private copy of the realism install, `PERIAPSIS_MODHOST_NATIVE=1`):
- A stack dump (`dotnet-stack report`) of the stalled test host running `Full_realism_set_reentry_heating` shows the one busy thread in
  `FloatCurve.Add -> FloatCurve.Insert -> FloatCurve.get_Curve -> new AnimationCurve(Keyframe[]) -> AnimationCurve.AddKey`, called from
  `RealHeat.AtmTempCurve.EvaluateTempDiffCurve` inside `RealHeat.UpdateThermodynamicsPre` (MFI's `UpdateThermodynamics`, `NativeWorld.Tick`,
  `NativeModuleProvider.Step`). One core busy reads as "low CPU" on this machine.
- RealHeat's IL (`analysis-tools/modil RealHeat.dll --type AtmTempCurve|AtmDataOrganizer|AtmosphereComposition|RealHeat.RealHeat`, read as
  metadata only): `CalculateNewAtmTempCurve` computes a list of (speed, temperature rise, slope) points on a thread-pool thread when
  `multithreadedTempCurve` is True (inline when False), one point every 5 m/s up to the atmosphere's `maxSimVelocity` (120,000 m/s for the
  realism set's compositions in `RealHeat/AtmData.cfg`, 3,000 m/s default): about 24,000 points. The first `EvaluateTempDiffCurve` after the
  points exist adds every point to a new `FloatCurve` with `Add(x, y, dy_dx, dy_dx)`, then evaluates it.
- Our stand-ins: `modhost/Stubs/Assembly-CSharp/Converters.cs:108-116` (`FloatCurve.Insert`) does a linear `FindIndex` and then
  `fCurve = Curve`, which (`:78-86`) copies all keys into a new `Keyframe[]` and builds a new `AnimationCurve` from them; that constructor
  (`modhost/Stubs/UnityEngine.CoreModule/Curves.cs:70-75`) calls `AddKey` per key, and `AddKey` (`:98-107`) scans from the start for every key.
  So one `Add` is O(n²) and building n keys is O(n³): about 10^12 steps for 24,000 keys, plus a new array of every key per `Add`. That is the stall.
- Why the D probe saw the ambient: until the thread-pool computation finishes, `protoTempCurve` is null, the curve has no keys, and the stand-in
  `FloatCurve.Evaluate` returns 0 for an empty curve (`Converters.cs:163-164`), so RealHeat writes `externalTemperature = atmosphericTemperature + 0`.
  The probe's six steps all ran before the points existed; the step after they exist is the one that never returns (the "about step 7").
  With `multithreadedTempCurve = False` the points are computed inline in the first step and the build follows at once: no step returns.
  The fact that the build runs at all also shows that RealHeat found the body in its own table (a missing body throws inside its
  try/catch and leaves the curve empty, which would not stall).
- The coefficient multiplier 1.0 is RealHeat's design, not a gap: `UpdateThermodynamicsPre` scales `convectiveCoefficient` only when
  `dynamicPressurekPa * dynamicPressureMultiplier (10) < 1`, i.e. below 0.1 kPa, by `LerpUnclamped(minConvectiveCoefficientMultLowQ (0.1), 1, q*10)`.
  At 60 km and 7,600 m/s q is about 1 kPa, so 1.0 is the expected value. The row D acceptance "in (0, 1]" stands; "below 1" is expected only
  above about 80 km.
- The working set of about 5 GB is mostly the realism set's load (Kopernicus rebuilding scaled-space meshes: the first dump, about 3 minutes in,
  already at 4.9 GB, in `Kopernicus.Utility.DeserializeMesh`), not the stall. The stall adds the per-`Add` arrays on top.

**Fixes (slice G, Haiku; task doc has the steps):**
1. `Curves.cs` `AnimationCurve.AddKey`: append without scanning when the list is empty or the last key's time is below the new key's time
   (exactly what the loop yields then: `i == Count`, and no duplicate check applies). Same results, O(1) for keys added in time order.
2. `Converters.cs` `FloatCurve.Insert`: when the new key goes at the end (`Count == 0` or `key.Time >= last.Time`, matching `FindIndex(k.Time > key.Time) < 0`),
   `_keys.Add(key)` and, if `fCurve.length == _keys.Count - 1` (still in step with the keys), `fCurve.AddKey(new Keyframe(t, v, in, out))`
   instead of `fCurve = Curve`; otherwise (a key in the middle, or a curve a mod replaced) keep today's `FindIndex` + `fCurve = Curve`.
   Note the existing stored tangents: `Curve` writes `_keys[i].In/Out` (0 for an implicit key); the incremental key must write the same values.
3. `Converters.cs` `FloatCurve.Evaluate` (`:172`): binary search for `hi` (first key with `Time > time`) instead of `FindIndex`: RealHeat evaluates
   the 24,000-key curve twice per vessel per tick. Same index, so bit-equal results.
4. Tests (`modhost/Tests`, install-free, a test class for the curve stand-ins, no time assertion): (a) 24,000 keys added in time order with
   explicit tangents: `KeyCount` and `fCurve.length` 24,000, `Evaluate` at 10 points equals a curve of the same keys built through the slow
   path (keys added in reverse order) to the bit, and `fCurve.Evaluate` equals the slow path's `fCurve.Evaluate`; (b) 200 keys in random order
   with some duplicate times: keys, `fCurve.keys` and `Evaluate` equal to the pre-change behaviour (a copy of the old algorithm in the test).
5. D probe (`RealHeatFromDllTests.cs`): remove the six-step cap and its comment; step up to 120 steps until the override's `ExternalKelvin` is above
   the ambient by more than 1 K, assert that it is (and below 29,040 K), print the step it took and the value; record in the Outcome.
6. E (`RealismReentryHeatingTests.cs:41-46`): remove both `Skip`s and the comment above them; run both facts with the private copy and
   record the tables in the Outcome. If either still stalls, take a `dotnet-stack report -p <testhost pid>` before anything else.

## Amendment 2 (2026-12-14, why the slice E capsule never re-enters)

**Cause: the session flies on the stock home body, not the realism set's Earth.** `modhost/Tests/RealismReentryHeatingTests.cs:53` builds the
provider with `new NativeModuleProvider(root, folders)`. Only the static `NativeModuleProvider.InstallIfEnabled` (`modhost/Runtime/NativeModuleProvider.cs:201`)
and the head's boot (`godot/Scripts/Boot/BootFlow.cs:864`) call `NativeBodySources.InstallIfEnabled`, which registers `KopernicusBodies`; the
constructor does not. With no body source installed, `BootstrapData` (`sim/Presentation/BootstrapData.cs:266`) never applies the planet pack, so
`InstallDataCache.For(root)` hands the bootstrap the stock catalogue. Measured (private copy, one diagnostic line per 10 s): body `Kerbin`, mu
3.5316e12, radius 600,000 m, rotation 21,549 s, atmosphere top 70 km. The test then puts the craft at radius + 100 km = 700 km at 7,600 m/s
surface-relative plus the rotation (7,804 m/s inertial), while escape speed there is about 3,180 m/s: a hyperbolic departure. Radial speed went
-199 m/s at t 0 to +597 m/s at t 10 s and +3,894 m/s at t 60 s; it never crossed 70 km. The "ambient 280 K" and "flux 0" columns are the
vacuum readings. The plan's "100 km on the 6,371 km Earth" was never what ran. No product defect: the game's boot path installs the sources; the
test bypassed it.

Second, smaller problem in the same setup: the entry state was given as 7,600 m/s **surface-relative** plus the surface velocity. On the real
Earth at the Cape that is about 8,000 m/s inertial at 100 km, above circular speed (7,844 m/s at 6,471 km), with a perigee near 100 km: a
skip, not an entry. Give the inertial speed instead.

The attitude hold is right as written: `ControlAttitude.Rotate(UnitZ)` is the pod's top (as in `AscentHeatBudget129Tests`), so pointing it at
`-vAtm` puts the shield (the craft's -Z end) into the flow.

**Verified (2026-12-14, the fix below applied as a trial on a private copy, then reverted; both facts, one process each):** entry from 120 km,
7,800 m/s inertial, flight-path angle -2 degrees (perigee about 166 km below the surface on a vacuum orbit, so a sure capture):

| t (s) | alt (km) | air speed (m/s) | with RealHeat: shield K / flux kW/m2 / ablator / recovery K | without RealHeat: shield K / flux / ablator / recovery K |
|---|---|---|---|---|
| 6 | 118.4 | 7387 | 296 / 4.8 / 100 % / 5772 | 782 / 218 / 100 % / 27510 |
| 81 | 97.7 | 7402 | 605 / 71 / 100 % / 5624 | 1360 / 1141 / 97 % / 27466 |
| 141 | 80.8 | 7309 | 1240 / 778 / 98 % / 5572 | 1963 / 4454 / 85 % / 26781 |
| 186 | 67.7 | 6770 | 1454 / 1474 / 94 % / 5318 | 2330 / 7862 / 62 % / 22996 (destroyed at t 192 s) |
| 201 | 63.1 | 6306 | 1467 / 1519 / 92 % / 5105 | |
| 246 | 48.4 | 3645 | 1118 / 450 / 88 % / 3383 | |
| 306 | 28.7 | 658 | 482 / -3 / 88 % / 438 | |

With RealHeat: **passes**; peaks shield skin 1,469 K (limit 2,350), pod interior 318 K (limit 448), shield flux 1,528 kW/m2, ablator 87.8 % left,
below 12 km at t 377 s. Without RealHeat: the stock recovery temperature at these speeds is about 27,500 K, flux reaches 7.9 MW/m2 and the
capsule is destroyed at t 192 s (67 km); the fact fails "destroyed in the entry". That is the expected physics of stock heating at real-scale
speeds, and it is the comparison the slice is for. Peak flux 1.5 MW/m2 with RealHeat is above the 0.5 to 1 MW/m2 order of a Gemini return but
within the factor two the test's own bound (10 MW/m2) allows; record it, do not tune it here.

## Slice H (Haiku; task doc has the steps)

1. `RealismReentryHeatingTests.Entry`: call `NativeBodySources.Install()` (`using Periapsis.ModHost.Native.Bodies;`) before
   `InstallDataCache.For(root)`, as `RssLaunchSiteTests.Sampler` does; assert the session's body is the set's Earth (radius above 6,000 km),
   so a stock fallback fails loudly instead of flying off.
2. Entry state: 120 km, 7,800 m/s **inertial** (no `SurfaceVelocity` added), flight-path angle -2 degrees. Stop below 12 km as now (600 s cap).
3. Split the assertions: the full set keeps today's (survives, ablator used and not used up, skin and interior under limits, flux below
   10 MW/m2). The set without RealHeat asserts what makes the comparison meaningful: its peak recovery temperature is above three times the
   full set's (about 27,500 K against 5,800 K) and its peak shield flux above the full set's; it may be destroyed (print the time). Both runs
   start from the same state, so rows line up by time; print the recovery K column (RealHeat's external temperature) in both.
4. Update the class summary (120 km, 7,800 m/s inertial, -2 degrees) and record both tables in the Outcome.
