# Plan 2359 task doc: re-entry heating with the realism set (Haiku)

Plan: `docs/plans/2359-rss-reentry-heating.md` (read its Design first). Branch `2359-rss-reentry-heating`, worktree
`C:\tmp\w2359-rss-heating` (copy `godot/.nuget-local` in if you build `godot/`). Realism runs: copy `C:\tmp\ksp-rss-copy` to your own
`C:\tmp\2359-rss` (`robocopy C:\tmp\ksp-rss-copy C:\tmp\2359-rss /E`; never write the shared copy, never any `KSP-modtest*`), set
`PERIAPSIS_MODHOST_NATIVE=1` and `PERIAPSIS_RSS_CORPUS=C:\tmp\2359-rss`; delete your copy with its own command before reporting.
Licence header on every new `.cs`. No float `==`. Stop before commit.

## Slice A — host fills the flow and runs the thermal hook (modhost + contract)

1. `sim/World/ExternalModules.cs`: add `public sealed record ExternalThermalFlowIn(double AmbientKelvin, double RecoveryKelvin,
   double CoefficientWm2K, double Density, double Speed, double Mach, double StaticPressureKpa, double DynamicPressureKpa);` and
   `public sealed record ExternalThermalFlow(double ExternalKelvin, double CoefficientMultiplier);`. On `ExternalVesselState` add
   `public ExternalThermalFlowIn? ThermalFlowIn { get; init; }`. On `IExternalModuleProvider` add
   `ExternalThermalFlow? ThermalFlowOverride(string vesselKey) => null;` (doc comment: plan 2359).
2. `modhost/Stubs/Assembly-CSharp/FlightIntegratorMembers.cs`: replace the "Load only" doc comment. Add to `FlightIntegrator`:
   `public ExternalThermalFlowIn? PeriapsisFlowIn;` is not allowed in the stub (stubs reference no sim types) — instead add plain fields
   `internal double PeriapsisCoefficientBefore; internal double PeriapsisExternalAfter; internal double PeriapsisCoefficientAfter;
   internal bool PeriapsisThermoRan;` and implement the base `UpdateThermodynamics()` (move it out of `FlightIntegrator.cs:94`) to set
   them from the current fields (`externalTemperature`, `convectiveCoefficient`), `PeriapsisThermoRan = true`. Check how other stubs
   expose internals to `Runtime` (`InternalsVisibleTo` in the stub project); use `public` with a "host only" comment if there is none.
3. `FlightIntegrator.cs` `FixedUpdate` (`:46`): after the part loop, call `UpdateThermodynamics();` (virtual). Before the part loop the
   host has already set the constants (step 4); store `PeriapsisCoefficientBefore = convectiveCoefficient` and
   `PeriapsisThermoRan = false` at the start.
4. `modhost/Runtime/NativeModuleProvider.cs` near `:2635`: when `v.ThermalFlowIn is { } f`, for each `FlightIntegrator` component on the
   stand-in vessel (`vessel.gameObject.GetComponents<VesselModule>()`, `is FlightIntegrator`) set `atmosphericTemperature = f.AmbientKelvin`,
   `externalTemperature = f.RecoveryKelvin`, `convectiveCoefficient = f.CoefficientWm2K / 1000.0`, `density`, `spd = f.Speed`, `mach`,
   `staticPressurekPa`, `dynamicPressurekPa`, `currentMainBody = vessel.mainBody`. Also `vessel.externalTemperature = f.RecoveryKelvin`.
   Find where vessel modules' `FixedUpdate` is pumped and confirm it runs after this write in the same step.
5. Provider: `public ExternalThermalFlow? ThermalFlowOverride(string vesselKey)`: find the vessel's `FlightIntegrator` with
   `PeriapsisThermoRan`; ratio = before > 0 ? after / before : 1; return `null` when `Math.Abs(after - in.RecoveryKelvin) < 1e-9` and
   `Math.Abs(ratio - 1) < 1e-12`, else the record. Keep the last `ThermalFlowIn` per vessel key to compare.
6. Test `modhost/Tests/FlightIntegratorThermalTests.cs` + a subclass in `modhost/Tests/TestMod` (see plan table, row A). Run
   `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "FullyQualifiedName~FlightIntegratorThermal"`.

## Slice B — the sim sends the flow and applies the override

1. `sim/Presentation/DemoFreePlaySession.Thermal.cs:449-466`: keep the flow built there in a field per step (`_lastThermalFlowIn`, ambient,
   recovery, coefficient, density, speed, Mach; static pressure and dynamic pressure from the same atmosphere sample).
2. Where `ExternalVesselState` is built for the primary vessel (`DemoFreePlaySession.ExternalModules.cs`, search `new ExternalVesselState`),
   set `ThermalFlowIn` from that field (null in vacuum).
3. In `BuildThermalSnapshot`, after `flow` is built: `if (ExternalModules.Provider?.ThermalFlowOverride(entry.Key) is { } o)` (use the same
   vessel key the state used) `flow = flow with { RecoveryKelvin = o.ExternalKelvin, ConvectiveCoefficient = flow.ConvectiveCoefficient *
   o.CoefficientMultiplier };`. Only when `flow.ConvectiveCoefficient > 0` (in air).
4. Test `tests/Periapsis.Sim.Tests/ExternalThermalFlowTests.cs` (row B). If it sets `ExternalModules.Provider`, mark
   `[Collection(SerialCollection.Name)]` and restore in `finally`/dispose.

## Slice C — realism physics constants

1. `data/Content/ConfigDatabase.cs`: find the patch pass. Add an option to seed a top-level `PHYSICSGLOBALS` node (the parsed body of
   `<install>/Physics.cfg`, whose keys are top level in the file) before patches run, and a getter for the patched node.
2. `data/Physics/PhysicsConfig`: a `FromNode` (or reuse the parser on the node's text) so the patched node gives a `PhysicsConfig`.
3. `sim/Presentation/BootstrapData.cs:338`: when a mod set is active, read physics from the patched node; log
   `[Periapsis] Physics.cfg patched by mods: <n> keys changed`. No mods: as today.
4. Test `tests/Periapsis.Data.Tests/PhysicsGlobalsPatchTests.cs` (row C; the realism case `[InstallFact]` in a class tagged `Install`,
   skipped without `PERIAPSIS_RSS_CORPUS`).

## Slice D — probe: RealHeat's hook runs (install tier)

Add `The_heating_hook_edits_the_flow` to `modhost/Tests/RealHeatFromDllTests.cs` (row D). Load the realism mod list through the native
provider as `FarReentryTests` loads its set; step one vessel with a `ThermalFlowIn` of the plan's re-entry point (7,600 m/s, density
8.3e-5, 220 K, Mach 25.6, coefficient 3,020, recovery 29,040). Print `ExternalKelvin` and `CoefficientMultiplier`; write them into the
plan's Outcome.

## Slice E — realism capsule re-entry (install tier)

1. `modhost/Tests/RealismReentryHeatingTests.cs` (row E). Pick the capsule and shield from the realism catalogue (a part with
   `heatShieldTag = Mercury` or `Gemini` after patching; list candidates in the test log). Spawn at 100 km, 7,600 m/s, -1.5 degrees,
   retrograde hold, `physicsConfig` passed, stability assist named in the test. Record per second: altitude, speed, shield skin K, pod
   internal K, ablator units, convective flux. Two runs: full list, and the list without `RealHeat` (negative control).
2. E2: `NativeModuleProvider.cs:2776-2779`: if `ExternalVesselState` carries skin temperatures (add `PartSkinTemperatures` beside
   `PartTemperatures`, filled from the thermal snapshot's skin node), set `skinTemperature` from it; else as today.

## Slice F — docs

- `sim/Docs/ModCompatibilityNotes.cs`: RealHeat and ModularFlightIntegrator rows (heating via the pre-hook; what is not applied:
  background radiation temperature).
- `docs/plans/owner-test-list.md`, section of re-entry/heating: `[Original + mods: realism set]` fly the same capsule from the same
  state, note peak shield temperature and ablator left; compare with slice E's numbers (plan 2359).
- `docs/plans/known-bugs.md`: cause 5 (stagnation term above Mach ~10, realism set without RealHeat), with the numbers from the plan.

## Run before reporting

Targeted tests above (install-tier ones with your copy), then `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` (three
`Passed!` lines), `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj` (0 new warnings). Update the plan's
Outcome and `docs/00-project-plan.md`. Stop before commit.

## Slice G — the curve stand-ins (amendment of 2026-12-14; read the plan's Amendment first)

1. `modhost/Stubs/UnityEngine.CoreModule/Curves.cs` `AnimationCurve.AddKey` (line ~98): before the scan,
   `if (_keys.Count == 0 || _keys[_keys.Count - 1].time < key.time) { _keys.Add(key); return _keys.Count - 1; }`.
2. `modhost/Stubs/Assembly-CSharp/Converters.cs` `FloatCurve.Insert` (line ~108): if `_keys.Count == 0 || key.Time >= _keys[^1].Time`:
   `_keys.Add(key)`; then if `fCurve != null && fCurve.length == _keys.Count - 1` call `fCurve.AddKey(new Keyframe(key.Time, key.Value, key.In, key.Out))`,
   else `fCurve = Curve`; return. Otherwise the existing `FindIndex`/`Insert`/`fCurve = Curve`.
3. Same file, `Evaluate` (line ~172): replace `_keys.FindIndex(k => k.Time > time)` with a binary search giving the same index (the bounds checks
   above it guarantee `0 < hi < n`).
4. New test class `modhost/Tests/CurveStandInTests.cs` (licence header; no `Tier` trait; no elapsed-time assertion): the two tests of the plan's
   Amendment item 4. The old algorithm for comparison is a small private helper in the test.
5. `modhost/Tests/RealHeatFromDllTests.cs` `The_heating_hook_edits_the_flow`: plan Amendment item 5.
6. `modhost/Tests/RealismReentryHeatingTests.cs`: remove the two `Skip =` arguments and the comment at lines 38-40.
7. Run: `CurveStandInTests`, `FlightIntegratorThermalTests`, `ExternalThermalFlowTests`, then with `PERIAPSIS_MODHOST_NATIVE=1
   PERIAPSIS_RSS_CORPUS=<your private copy>`: `RealHeatFromDllTests` and `RealismReentryHeatingTests` (both facts; one test at a time); a
   FloatCurve-using sweep `--filter "FullyQualifiedName~RealFuels|FullyQualifiedName~FloatCurve|FullyQualifiedName~Curve"`; quick tier (three
   `Passed!` lines); `dotnet build Periapsis.sln --no-incremental` 0 warnings. Write the D value, the E tables and the negative control into the
   plan's Outcome. Stop before commit.

## Slice H — the slice E entry flies on the set's Earth (Amendment 2 of the plan; read it first)

1. `modhost/Tests/RealismReentryHeatingTests.cs`: add `using Periapsis.ModHost.Native.Bodies;` and call `NativeBodySources.Install();` before
   `new NativeModuleProvider(...)` (so before `InstallDataCache.For(root)`). After the 30 settle steps,
   `Assert.True(body.EquatorialRadius > 6_000_000, ...)` with the body name and radius in the message.
2. Replace the entry state: `gamma = -2.0` degrees, position `radius + 120_000`, `velocity = BodyFixedFrame.ToInertial(vdir * 7800.0, theta)`
   (drop the `+ SurfaceVelocity`).
3. Assertions: keep today's list for `withRealHeat: true`. For `withRealHeat: false`, drop the survival/limit/ablator assertions and assert
   peak `Recovery` > 3x the RealHeat run's expected order (assert > 15,000 K) and peak flux > 2,000 kW/m2; print whether and when it was destroyed.
4. Update the class summary. Run both facts, one process each (`PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_RSS_CORPUS=<private copy>`); expected
   roughly: with RealHeat passes, peak flux about 1.5 MW/m2, ablator about 88 % left; without, destroyed near t 190 s. Quick tier (three
   `Passed!` lines), 0 build warnings. Record tables in the Outcome. Stop before commit.
