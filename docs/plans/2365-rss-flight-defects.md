# 2365-rss-flight-defects.md — first flights under the realism mod set: the blow-up, the masses, the engine-mod errors

**Status:** implemented (slices A1 to D), not merged; see Outcome. Branch `2365-rss-flight-defects`, worktree `C:\tmp\w2365-diag`.

## Problem

The first flights with the realism mod set (native host, `PERIAPSIS_MODHOST_NATIVE=1`, `-mods` from the 27-folder list of plan 2332, a private
copy of `C:\tmp\ksp-rss-copy`) went wrong in five ways (owner's orchestrator runs `C:\tmp\2365f-out-1..3`):

1. The Two-Stage Lander's altitude went to 6e30 m within 1.5 s of the launch and kept going (`altitudeEndMetres` 4.9e32, vertical speed
   1.7e31 m/s, constant after the jump).
2. The spawn line read `dryMass=5913,22kg totalMass=7143,45kg` for 45 parts; it was read as 5,913 t.
3. `RealFuels.ModuleEnginesRF.Start` threw a NullReferenceException once per engine and `ModuleEnginesRF.Update` 48 times.
4. The Jumping Flea's ascent tumbled, reached only 2.2 km, and after burnout the craft kept flying at 100 to 150 m/s for 400 s, its altitude
   sawtoothing between 400 and 1,900 m; the HUD showed a plume after burnout.
5. RealChute threw missing-member exceptions every frame until muted.

## Diagnosis (measured 2026-12-15, private copy `C:\tmp\2365d-rss`, branch head `3c0bac8d`)

Reproduced with `-harness launch` (Two-Stage Lander) and `-harness ascent` (Jumping Flea). The cause of 1 and 4 was found with temporary
instrumentation that wrote one line per step (the patch is kept, not committed: `C:\tmp\2365d-out-5\diag-instrumentation.patch`); runs
`C:\tmp\2365d-out-2..4` (lander) and `C:\tmp\2365d-out-5` (Flea). The instrumentation was reverted before this plan was committed.

### Root cause A — every mod `Part.AddForce` is taken as aerodynamics, including engine thrust (defects 1 and 4)

`NativeModuleProvider.CollectAeroForces` (`modhost/Runtime/NativeModuleProvider.cs:3028`, the loop at 3060-3091) sums **every** force any mod
put on a part through `Part.AddForce`/`AddForceAtPosition` (`modhost/Stubs/Assembly-CSharp/Aerodynamics.cs:200-212`) and hands the sum to the
sim as the vessel's aerodynamic load (`ExternalAeroForces`, with the dynamic pressure of that moment). Its own summary (2996-2999) says so
with an `[H]`: "only the aerodynamics mod adds any among the corpus mods". That hypothesis is **refuted** for this set: the engine solver mod
applies its engines' thrust that way. `modil` over `SolverEngines.dll`:

```
SolverEngines.ModuleEnginesSolver::FixedUpdate          ::   01FF: callvirt Part::AddForceAtPosition
SolverEngines.DeferredEngineExhaustDamage::FixedUpdate  ::   0203: callvirt Part::AddForceAtPosition
```

Every RealFuels and AJE engine is a `ModuleEnginesSolver`. So the engine's thrust reaches the sim twice: once as our own thruster group, once
inside the "aero" load. The sim then treats that load as aerodynamics: `VesselAeroSampler.External`/`ExternalScale`
(`sim/Aero/VesselAeroSampler.cs:540-553`) scales it by **this sample's dynamic pressure over the load's** (`0.5 ρ v² / load.DynamicPressurePa`),
and `PhysicsIntegrator.StepWithAttitude` (`sim/Physics/PhysicsIntegrator.cs:253-285`) samples it at every integrator stage.

**Flea, measured** (one line a second; `aero` = the external load as applied, world frame; `thr` = our thruster's applied thrust):

| t (s after launch) | alt (m) | air speed (m/s) | q (Pa) | thr (N) | aero (N) | aero along velocity (W) |
|---|---|---|---|---|---|---|
| 4 | 177 | 64.5 | 2,502 | 53,909 | 42,323, all of it upward | +2.73 MW |
| 24 | 1,486 | 78.1 | 3,190 | 57,402 | 42,818 | +2.66 MW |
| 84 (after burnout) | 16,306 | 302 | 7,710 | **0** | 48,452 | **+14.2 MW** |
| 114 | 15,077 | 301 | 9,287 | 0 | 51,195 | +10.7 MW |

A drag load always takes energy out (negative power); this one puts 2 to 14 MW in, its size does not follow q (42 kN at 2.5 kPa, 6 kN at
38 kPa, 48 kN at 7.7 kPa), and it stays about 40 to 60 kN for minutes after our engine burned out (the mod's engine still burns: hence the
plume after burnout). That is the mod engine's thrust, scaled by the q ratio. While burning it doubles the thrust along a line that turns
with the craft (the tumble and the low apoapsis); after our burnout it keeps the craft flying in loops (the sawtooth). **[C]** for "the load
contains thrust" (the IL and the numbers); the share of real aerodynamics in it is not separated **[P]**.

**Lander, measured.** Stage press at t = 79142.595; the next tick (t = 79142.629, dt 1/30 s) took the speed from 4.079e2 to 1.676e31 m/s.
In that tick our thruster had **no live group** (`groups=0`, the no-propellant coast branch of `PoweredPhysics.StepWithThrusterAttitude`,
`sim/Physics/PoweredPhysics.cs:683-697`), the mods' body load was null, and the external "aero" load was
`ForceBody = (1.3e-7, -2.1e-7, 1.479) N` at `DynamicPressurePa = 9.711e-12`: the craft had just left the clamp-held pad at 1e-6 m/s of air
speed, and a mod part force of 1.48 N (an engine or exhaust push, root cause A) was recorded at that near-zero q. Inside the RK step the
intermediate stages have a few cm/s to m/s of air speed, so the scale `q/9.7e-12` is 1e9 and more, the force gives more speed, the next stage's
scale grows with v², and the step diverges within one tick to a **finite** 1e31. Nothing catches it:

- `ExternalScale` has no floor on the load's q and no ceiling on the ratio (`VesselAeroSampler.cs:549-553`).
- No step in the powered path checks its result for a non-finite or impossible change (`FlightSession.cs` around the
  `PoweredPhysics.StepWithAttitude` call, line 989); a NaN guard alone would not have caught it either, since the value stays finite.

That answers question 1: the state does not go NaN because the runaway is a finite q-ratio feedback, and it does not stay put because nothing
bounds the external load's scale or the step's change. **[C]** (measured tick by tick).

### Root cause B — the masses are kilograms, but the fuel mod never converted the tanks (defect 2)

`[Periapsis] Craft diag: dryMass=5913,22kg totalMass=7143,45kg`: the unit is **kg** (`sim/Presentation/SessionDiagnostics.cs:33`), so the
craft is 5.9 t dry and 7.1 t wet, not 5,913 t. There is no t/kg mix. **[C]**

What is wrong is the propellant: the tank lines show the stock amounts (`LiquidFuel 90`, `Oxidizer 110` per FL-T200, as the stock-saved
craft file has them) at 1.0 kg/unit: 1.2 t of propellant for a 5.9 t craft. RealFuels' `ModuleFuelTanks.OnLoad` → `UpdateTankType` →
`FuelTank.CreateCopy` → `InitializeAmounts` → `set_amount` → `UpdateAmount` throws while the part prefab is loaded
(`NativeWorld.cs:1896` inside `CraftModuleMass.Bind`, `sim/Craft/CraftModuleMass.cs:22`):

```
System.MissingFieldException: Field not found: 'UIPartActionResourceEditor.resourceAmnt'.
   at RealFuels.Tanks.FuelTank.UpdateAmount(PartResource partResource, Double newAmount)
```

`UpdateAmount` reads `UIPartActionResourceEditor::resourceAmnt` (a `TMPro.TMP_Text`; it sets its text with `KSPUtil.LocalizeNumber(.., "F1")`),
and the host's `UIPartActionResourceEditor` is empty (`modhost/Stubs/Assembly-CSharp/World.cs:2262`). The method fails to JIT, so no tank is
ever converted to the fuel mod's tank type and volume. Whether the dry mass is right once the tanks convert is open **[H]**: measure it in
slice C.

### Root cause C — `ModuleEnginesRF.Start` and `Update` NREs (defect 3)

`Start` (IL dump, `modil RealFuels.dll --type RealFuels.ModuleEnginesRF`) sets `Fields[name].group` for a list of field names. At
`0470: ldstr "propellantReqMet"` → `get_Item` → `047B: stfld BaseField::group` it dereferences the result. The host's `propellantReqMet`
(`modhost/Stubs/Assembly-CSharp/RealismEngineMembers.cs:60`) is a plain field without `[KSPField]`, so `BaseFieldList[string]` returns null
(`PartModule.cs:608`, reported to `PeriapsisMiss`) and `Start` throws there, skipping everything after it (`SetFields`, the readouts). The
original's `ModuleEngines.propellantReqMet` is a `[KSPField]` readout. **[P, strong]**: it is the only name in the list the host lacks as a
field (`thrustPercentage`, `realIsp`, `finalThrust`, `fuelFlowGui` are `[KSPField]` in `Engines.cs:119-133`; `engineTemp`, `actualThrottle` are
the solver mod's own fields). The slice confirms with `PeriapsisMiss.Listener`.

`Update` runs every frame in flight and, with ullage simulated, calls `part.stackIcon.SetIconColor(...)` (`0109`-`0114`; also `00CC`-`00DB`).
The host declares `Part.stackIcon` (`World.cs:151`) and never assigns it, so it is null and `Update` throws every frame **[P, strong]**.

### Root cause D — the Flea's HUD and log do not disagree (part of defect 4)

Both the HUD and the ascent log line read `hud.ThrustToWeightRatio` (`godot/Scripts/Harness/Flight/AscentCheck.cs:242`). The PNG
`ascent-climb.png` is taken at t = 8.3 s (log line `ascent t=8,3 ... tw=1,67`, the screenshot line right after it); the `tw=0,00` lines are
after burnout (t >= 78 s). No defect in the readout. **[C]** The plume after burnout is the mod engine still burning (root cause A).

### Root cause E — missing host members (defect 5 and the rest of the log)

Each throws when the calling method is compiled (`MissingFieldException`/`MissingMethodException`/`TypeLoadException`), so the whole method is
lost, not one line. From the three runs (unique, `C:\tmp\2365f-out-*\godot.log`):

| Member | Thrown in | Effect |
|---|---|---|
| `GameSettings.LAUNCH_STAGES` (field, `KeyBinding`) | `RealChute.RealChuteModule.get_PressedStage` from `FixedUpdate` | chute module muted after 10 frames: no RealChute in flight |
| `XKCDColors.get_Dandelion()` (`Color`) | `RealChute.ProceduralChute.Update` | muted |
| `UIPartActionResourceEditor.resourceAmnt` (`TMP_Text`) | `RealFuels.Tanks.FuelTank.UpdateAmount` | root cause B |
| `GameEvents.OnPartPurchased` (`EventData<AvailablePart>`) | `RealFuels.EntryCostInitializer.Start` | entry costs |
| `PartUpgradeHandler.GetEnumerator()` (`IEnumerator`) | `RealFuels.EntryCostDatabase.FillUpgradeList`; then `EntryCostDatabase.Load`/`Save` NRE | entry costs, scenario load/save NRE |
| `KSP.UI.Screens.BasePartCategorizer.radialTag` | `RealismOverhaul.PartTagNuker.NukeTags` | cosmetic |
| type `KSP.UI.Screens.RDTechTree` | `RealismOverhaul.DynamicPartHider.Awake`/`OnDestroy` | part hiding |
| type `KSPAssemblyDependencyEqualMajor` | an assembly attribute scan (Kopernicus parser) | none seen |

The types in brackets are **[P]** (from the IL operands); the slice confirms each with `modil <dll> --refs <name>` before adding it.
`RealFuels.ModuleEngineConfigsBase.SetupFX` (NRE in a `Where` lambda over config nodes) and `AJE.SolverJet` NaN (`Math.Sign(NaN)` from
`GetStaticDryNozzleArea`) are left to a follow-up after slices B and C: both read state that the failed tank and engine start leave unset **[H]**.

## Fix (slices, in order)

- **A1 — the engine's thrust is not aerodynamics.** In `CollectAeroForces`, keep only forces that are not an engine module's: take the forces
  off parts as now, but exclude the share a `ModuleEngines` (any subclass) applied. Simplest exact form: give `Part` a second accumulator that
  `ModuleEngines`-family callers write to. The host cannot see the caller, so instead the host drains the parts' forces **before and after**
  it runs the engine modules' `FixedUpdate` in its tick and attributes the difference to the engines [H, decide in the slice]; if the tick order
  does not allow that, the fallback is: when a part carries a `ModuleEnginesSolver`-derived module that is ignited, the force on that part
  along its thrust transforms is dropped from the aero sum. The dropped share is **not** applied anywhere (our thruster group already flies it).
  Correct the `[H]` at `NativeModuleProvider.cs:2996-2999` in place with the reason (the engine solver mod applies thrust by `AddForceAtPosition`).
- **A2 — bound the q scale.** `VesselAeroSampler.ExternalScale` (`sim/Aero/VesselAeroSampler.cs:549`): a load measured below
  `MinExternalLoadDynamicPressurePa` (1 Pa [H]) is not scaled; at that q the load is replaced by our own sample of that step (`External` returns
  the `SampleCore` result as if `ExternalAero` were null), and the ratio is clamped to at most `MaxExternalLoadScale` (4 [H]). Both constants
  named and documented on the type.
- **A3 — a step that cannot be right is not taken.** After the `PoweredPhysics.StepWithAttitude` call in `FlightSession` (line 989) and after
  the non-attitude `PoweredPhysics.Step` (line 1046): if the new position or velocity is not finite, or the velocity changed by more than
  `MaxStepSpeedChange` (1e4 m/s per substep [H]), keep the state from before the substep, count it (`FlightSession.RejectedSteps`, surfaced as
  `DemoFreePlaySession.RejectedPhysicsSteps` and in the launch harness JSON as `rejectedPhysicsSteps`) and log once per flight with the
  inputs (mass, external load, q). A guard, not a fix: A1 and A2 must make it not fire in the acceptance runs.
- **B — `ModuleEnginesRF` starts and updates.** `[KSPField(guiName = "Prop. Requirement Met", guiUnits = "%", guiFormat = "F1")]` on
  `ModuleEngines.propellantReqMet` (`RealismEngineMembers.cs:60`; label text [H]); every `Part` gets a `ProtoStageIcon` in `stackIcon` when the
  host builds it (`NativePartHost`), whose `SetIconColor` is a no-op [H: the head draws its own stage icons].
- **C — fuel tanks convert.** `public TMPro.TextMeshProUGUI resourceAmnt;` (declared type as the IL operand says) on
  `UIPartActionResourceEditor` (`World.cs:2262`). Then measure the Two-Stage Lander's spawn line again and record dry, wet and per-tank amounts
  with the fuel mod's tank types in the Outcome.
- **D — the rest of the missing members** in the table above, one per row, each with its declared type checked by `modil --refs`.

## Acceptance

- `-harness launch -craft "<copy>/Ships/VAB/Two-Stage Lander.craft"` with the realism set: `altitudeEndMetres` finite and below 100 km,
  `rejectedPhysicsSteps` 0, no `ModuleEnginesRF.Start`/`Update` in `modExceptions.top`, no `resourceAmnt` exception in `godot.log`.
- `-harness ascent -craft "<copy>/Ships/VAB/Jumping Flea.craft"`: with a temporary per-second log of the external load (the kept patch), the
  load's power along the air velocity is <= 0 in every sample after burnout, and the craft is falling (vertical speed < 0 and air speed
  decreasing) within 60 s of burnout; until a reading from the original exists, no apoapsis target is set (owner test list item).
- `-harness launch` of the same lander with **no** mods (stock install): unchanged from `main` (altitude at 30 s within 10 %).
- Unit tests (below) and the quick tier; ModHost.Native tests.

## Risks

- A1 removes all mod forces on engine parts; a mod that puts real aerodynamics on an engine part (FAR does, per part) would lose that share if
  the fallback is used. The before/after split avoids that; prefer it.
- A2's 1 Pa floor hands the vessel to our own aerodynamics on the pad and in near-vacuum; in near-vacuum both are near zero.

**Fixes:** (to fill in at merge)

## Outcome

Implemented in six commits on `2365-rss-flight-defects`: A2 `f32d5f2a`, A3 `19708ddf`, A1 `f27f0f69`, B `5409d790`, C `98fdb5fb`, D `28672d50`.
Runs on a private copy of `C:\tmp\ksp-rss-copy` (`C:\tmp\2365j-rss`), `-mods` from `C:\tmp\2332o-mods.txt`, `PERIAPSIS_MODHOST_NATIVE=1`; out folders
`C:\tmp\2365j-out-1..8`.

**A1 to A3 (the blow-up, the post-burnout flight).** As the A commits measured: the Flea's external load has no positive power along the air
velocity after burnout (0 of 56 samples), the lander no longer diverges. With B to D on top (`2365j-out-7`, `-harness ascent`, Jumping Flea): engine
cut-off near t = 74 s, apoapsis 7.7 km (8.9 km after A1 alone; 2.2 km before the plan), vertical speed negative by t = 94 s and the craft falls
unpowered to an impact at 216 m/s at t = 141 s; `rejectedPhysicsSteps` 0. The ascent still tumbles between t = 14 and 54 s (pitch +90 to -18 to +77
deg): the ascent autopilot against the RF engine is not looked at here. Lander (`2365j-out-6`, `-harness launch`): `altitudeEndMetres` 8.36 (finite),
`rejectedPhysicsSteps` 0.

**B.** `ModuleEnginesRF.Start` NRE 13 -> 0. `propellantReqMet` was not the only lookup: after it, `Start` still threw at `BaseField::set_guiActive`;
the `modil` dump of `Start` lists the field names it looks up, and the one the host lacked as a `[KSPField]` was `thrustCurveDisplay` (offset
`03E7`). Both are `[KSPField]` readouts now (labels [H]); `Part.stackIcon` is always set. No `ModuleEnginesRF.Update` in `modExceptions` either.

**C.** The host declared `resourceAmnt` as `TMP_Text`; the IL binds `TMPro.TextMeshProUGUI` (`modil` now prints a field reference's declared type,
`docs/analysis-tools/modil`), and a field of another type does not match. With the IL's type the `resourceAmnt` exception is gone (0 in
`godot.log`). The lander's spawn line is unchanged, `dryMass=5913,22kg totalMass=7143,45kg`, tanks `LiquidFuel 90` / `Oxidizer 110` per
FL-T200 at 1.0 kg/unit: the stock-saved craft file carries those `RESOURCE` nodes and no `ModuleFuelTanks` node, while the patched
`fuelTankSmall` has `ModuleFuelTanks` (volume 1000, type Default, `RealFuels/Squad_modularFuelTanks.cfg`) and no stock resources
(`RO_Squad_FuelTank.cfg` removes them). Which wins in the original for such a craft is open [H]; owner test list material, not changed here.

**D.** Added, each type checked with `modil --refs`: `GameSettings.LAUNCH_STAGES`, `XKCDColors.Dandelion`, `GameEvents.OnPartPurchased`,
`GameEvents.OnPartUpgradePurchased` (`EventData<PartUpgradeHandler.Upgrade>`), `PartUpgradeHandler.GetEnumerator()` (non-generic) and
`SetUnlocked(string, bool)`, `Upgrade.entryCost` (float), `AvailablePart.SetEntryCost(int)`, `BasePartCategorizer.radialTag`/`srfTags`/`size0..4Tags`
(`string[]`), `RDTechTree.OnTechTreeSpawn`, `KSPAssemblyDependencyEqualMajor`. The Flea run with the final build has no Field/Method not found or
TypeLoad line in `godot.log`. RealChute now gets past `get_PressedStage` and shows its next layer: `Parachute.get_ConvectiveCoefficientNewtonian`
NRE x10, `get_ChuteMass` x3, `get_Part` x3, `ChuteTemplate.Initialize` x3 (follow-up; `ProceduralChute` throws nothing now).

**The Two-Stage Lander does not lift off: not a mod defect.** The same `-harness launch` of the same craft on the stock install without mods
(`2365j-out-4`) also stays on the pad (8.28 -> 8.22 m, vertical speed 0.001 m/s, stage 2 -> 1): the scenario's single stage press does not fire
this craft's engines (`Craft diag ... thrust=0,0N` in both). Stock regression: Kerbal X `-harness launch` without mods (`2365j-out-5`) climbs
13.7 -> 3,887 m in 30 s, 265 m/s up, `rejectedPhysicsSteps` 0 (no `main` baseline was run beside it).

**Remaining (follow-up):** `AJE.SolverJet.CalculatePerformance` `Math.Sign(NaN)` x9, `ModuleEngineConfigsBase.SetupFX` lambda NRE x6, the
RealChute layer above, the Flea's ascent tumble, the stock-craft tank question in C.

**Bonus, the forum craft `Diana Mk_ 1`** (`-mods` = `C:\tmp\2365-mods-nodeferred.txt`, `2365j-out-8`): it does not lift off (15.8 -> 16.9 m after
the press 10 -> 9, 51 parts kept), 435 mod exceptions. Top: ROLib `ModuleROTank.Update` TypeLoad x40, RO `AdjustableCoMShifter.Update`
MissingMethod x24, ROLib `ROLModInterop.UpdatePartResourceDisplay` and `ROLFlagDecal.OnStart`/`OnDestroy` MissingField x20 each,
TexturesUnlimited `getTextureSetNames` NRE x20 and `TUPartVariant.init` MissingField x15, AJE `SolverJet` x18. Missing members by count:
type `UnityEngine.HingeJoint` 64, `GameEvents.onMissionFlagSelect` 40, `PhysicsGlobals.get_ThermalDataDisplay()` 27,
`UIPartActionResourceEditor.resourceMax` 21, `GameEvents.onEditorDefaultVariantChanged` 19, type `DatabaseLoader`1` 14,
`FloatCurve.delimiters` 8. Not fixed here.

Tests: `RealismEngineMembersTests` 4/4. Quick tier: Data 1095, Sim 5607, ModHost.Native 786 (10 skipped), 0 failed. With
`PERIAPSIS_RSS_CORPUS`: `RealFuelsFromDllTests`, `RssCorpusLoadTests`, `RealHeatFromDllTests` 5 of 7; the two failures do not touch this plan's
members (`RealHeatFromDllTests.The_heating_hook_edits_the_flow`: type `UnityEngine.ReflectionProbe` missing in `GiveLauncherFallback`;
`RealFuelsFromDllTests...booster_engine...`: the copy has no `solidBooster_v2`). Build warnings 0 (`Periapsis.sln` and `godot`, `--no-incremental`).
