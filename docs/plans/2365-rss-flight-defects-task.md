# 2365-rss-flight-defects-task.md — implementer's task list

Read `2365-rss-flight-defects.md` first (the causes, with file:line and the measurements). Work in `C:\tmp\w2365-diag` on branch
`2365-rss-flight-defects`. Copy `godot/.nuget-local` from the main checkout if it is missing. Do not commit; the orchestrator reviews.

Install copy for runs: make your own with `robocopy C:\tmp\ksp-rss-copy C:\tmp\2365i-rss /E /R:1 /W:1 /MT:16` (7.7 GB; robocopy exit 1
means "copied"), delete it before you report. Runs: `PERIAPSIS_MODHOST_NATIVE=1`, `-mods` = the contents of `C:\tmp\2332o-mods.txt`, a fresh
`-out`, `-saves`, `-content-settings`, `-game-settings` folder per run, `--audio-driver Dummy --max-fps 30 --log-file <out>/godot.log` before
`--`, `-harness-stall 600`. Launch Godot with `Start-Process -PassThru ... ; $p.WaitForExit()` (a plain `&` returns at once).
`GODOT_BIN=C:\Users\mariuse\Repos\godot-build\godot\bin\godot.windows.editor.double.x86_64.llvm.mono.exe`.

## Slice A2 — bound the external load's q scale (sim, do first: smallest, makes the lander testable)

1. `sim/Aero/VesselAeroSampler.cs`: add `public const double MinExternalLoadDynamicPressurePa = 1.0;` and
   `public const double MaxExternalLoadScale = 4.0;` with a summary each (`[H]`, plan 2365).
2. `ExternalScale` (line ~549): return 0 when `load.DynamicPressurePa < MinExternalLoadDynamicPressurePa`; otherwise
   `Math.Min(MaxExternalLoadScale, 0.5 * density * speedSq / load.DynamicPressurePa)`.
3. `ReplacedWithOwnedParts` (line ~498): when `external.DynamicPressurePa < MinExternalLoadDynamicPressurePa`, return the result of our own
   sample of all parts: `SampleCore(..., comRelativeParts, ..., dragOcclusion with { ExternalAero = null }, ...)` (same arguments as the
   existing `ours` call but with every part).
4. Tests (`tests/Periapsis.Sim.Tests`, the existing test class for external aero loads; find it with `grep -rl ExternalAeroLoad tests`):
   - a load `ForceBody (0,0,1.479)`, `DynamicPressurePa 9.711e-12`, sampled at 0.16 m/s and sea-level density: the net force is our own
     sample's (no external share), not 1e9 N.
   - a load at 1,000 Pa sampled at 10x its speed: the force is 4x the load (clamped), not 100x.
   - `PhysicsIntegrator.StepWithAttitude` from a state at rest relative to the air at sea level, dt 1/30, mass 7,141 kg, with that tiny-q load
     in `dragOcclusion.ExternalAero`: `|Δv| < 1 m/s`.
   **Acceptance:** the three tests pass; quick tier green.

## Slice A3 — reject an impossible step (sim)

1. `sim/Physics/FlightSession.cs`: around the `PoweredPhysics.StepWithAttitude` call (~line 989) and `PoweredPhysics.Step` (~line 1046), keep
   the substep's input `phys`; after the call, if `!double.IsFinite(phys.Position.Magnitude) || !double.IsFinite(phys.Velocity.Magnitude) ||
   (phys.Velocity - before.Velocity).Magnitude > MaxStepSpeedChange` (const 1e4, `[H]`), put `before` back (keep the inventory from before the
   substep too) and increment a counter; expose `RejectedSteps` on the session object returned by `AdvancePowered`.
2. `DemoFreePlaySession`: `public int RejectedPhysicsSteps` (sum over the flight); log one line the first time per flight
   (`[Periapsis] physics step rejected: ...` with mass, q of the external load, the speed change).
3. Launch harness JSON: add `rejectedPhysicsSteps` next to `altitudeEndMetres` (find where `altitudeEndMetres` is written under
   `godot/Scripts/Harness/`).
4. Test: a fixture whose step is forced to diverge (an `ExternalAero` with q 1e-11 and the A2 floor temporarily bypassed is not possible, so use
   a `PartLoad` of 1e40 N): the state after `AdvancePowered` equals the state before and `RejectedSteps == 1`.
   **Acceptance:** test passes; quick tier green.

## Slice A1 — the engines' thrust is not part of the aero load (modhost)

1. Find where the native host runs the modules' `FixedUpdate` in its tick and where `CollectAeroForces` (`NativeModuleProvider.cs:3028`) is
   called after it.
2. Preferred: in `Part` (`modhost/Stubs/Assembly-CSharp/Aerodynamics.cs:195-215`), add a host-only flag `PeriapsisEngineForceScope` (static,
   thread-static not needed) that the host sets while it calls `FixedUpdate` on a module whose type derives from `ModuleEngines`; while it is
   set, `AddForce`/`AddForceAtPosition` add to a second accumulator `PeriapsisEngineForce` instead of `PeriapsisForce`. `CollectAeroForces`
   ignores (and clears) the engine accumulator. Also route `SolverEngines.DeferredEngineExhaustDamage.FixedUpdate` (not an engine module:
   detect by type name, it is the exhaust push) into the engine accumulator.
3. If the host cannot scope per module (all `FixedUpdate`s go through one generic dispatcher without the target in reach), say so in the report
   and stop: do not use the per-part fallback without the orchestrator's go.
4. Correct the summary at `NativeModuleProvider.cs:2996-2999` in place: the `[H]` "only the aerodynamics mod adds any" was wrong; the engine
   solver mod applies thrust by `Part.AddForceAtPosition` (`modil SolverEngines.dll --refs AddForce`), plan 2365.
5. Test (`tests/Periapsis.ModHost.Native.Tests`): a test module deriving from `ModuleEngines` whose `FixedUpdate` calls
   `part.AddForceAtPosition` with 50 kN, beside a plain `PartModule` that adds 1 kN: after a host tick the vessel's aero load is the 1 kN only.
   **Acceptance (harness):** Jumping Flea `-harness ascent` with the kept diagnostic patch applied temporarily
   (`git apply C:\tmp\2365d-out-5\diag-instrumentation.patch`, revert before reporting; it writes `C:\tmp\2365d-diag.txt`): after burnout every
   `[DIAG2365E]` line has `aeroPowW <= 0`, and the craft falls (vUp < 0, `srf` decreasing) within 60 s of `thrN=0`. Report the table.

## Slice B — ModuleEnginesRF Start and Update (modhost stubs)

1. `modhost/Stubs/Assembly-CSharp/RealismEngineMembers.cs:60`: put `[KSPField(guiName = "Prop. Requirement Met", guiUnits = "%", guiFormat = "F1")]`
   on `propellantReqMet` (keep the `[H]` in its summary, add "plan 2365: a [KSPField], `ModuleEnginesRF.Start` sets its group").
2. `Part.stackIcon` (`World.cs:151`): give every part a `ProtoStageIcon` when the host builds it (find where `NativePartHost` creates the
   `Part`); make sure `ProtoStageIcon.SetIconColor(Color)` exists and does nothing (`Aerodynamics.cs:740` / `KerbalismMembers.cs:904` hold the
   partial class).
3. Test: run `ModuleEnginesRF.Start` through the host on a realism engine part with `PeriapsisMiss.Listener` collecting misses (the RSS corpus
   tests' fixture, `[RssCorpusFact]`, plan 2332 slice 0): no `field` miss on `ModuleEnginesRF`, no exception from `Start`, and three `Update`
   calls throw nothing.
   **Acceptance (harness):** lander `-harness launch`: `modExceptions.top` has no `ModuleEnginesRF.Start` or `ModuleEnginesRF.Update` entry.

## Slice C — fuel tanks convert (modhost stub)

1. `UIPartActionResourceEditor` (`World.cs:2262`): add `public TMPro.TextMeshProUGUI resourceAmnt;` (confirm the operand's declared type with
   `dotnet run --project docs/analysis-tools/modil -- <copy>/GameData/RealFuels/Plugins/RealFuels.dll --refs resourceAmnt`; use exactly that type).
2. Lander `-harness launch`: no `resourceAmnt` exception in `godot.log`; copy the `Craft diag` line and its tank lines into the plan's Outcome
   (dry, total, each tank's resource names and amounts). The tanks must carry the fuel mod's resources (not `LiquidFuel 90`/`Oxidizer 110`).
   If the dry mass is then outside what the fuel mod's tank types give (owner item, below), add a known-bugs entry with the numbers; do not tune.

## Slice D — remaining missing members (modhost stubs)

One member per row of the plan's root-cause E table, each type checked with `modil --refs <name>` against the DLL that names it, each in the
stub file of its class (grep the class name under `modhost/Stubs`). Each new member gets a one-line summary naming plan 2365 and the mod.
**Acceptance (harness):** the lander and Flea runs' `godot.log` contain none of those eight `Missing*`/`TypeLoad` exceptions; RealChute's
`FixedUpdate`/`Update` are not muted.

## Final checks

- `dotnet build Periapsis.sln --no-incremental` and `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, report the count.
- `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines; plus `--filter` on the classes you touched.
- Stock regression: lander `-harness launch` with no `-mods` and no `PERIAPSIS_MODHOST_NATIVE`: altitude at 30 s within 10 % of `main`'s.
- Delete your install copy; report which runs you made and their out folders.
