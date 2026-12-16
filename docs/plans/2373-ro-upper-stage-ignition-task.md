# Plan 2373 task: the realism-set upper stage

Read `2373-ro-upper-stage-ignition.md` first. Slice A is done on this branch; B, C and D are each one Haiku delegation.
Harness runs under the realism set: a private copy of `C:\tmp\ksp-rss-copy` (never the shared one, deleted afterwards), the craft in its
`Ships\VAB`, `PERIAPSIS_MODHOST_NATIVE=1`, `-mods` from `C:\tmp\2365-mods.txt`, launch flags per AGENTS.md, `-harness-wallclock 2400`.
The repaired test craft is made from `C:\tmp\2371i\Diana-restaged.craft` as the plan's section 1 says (S2253 tank `ROT-GenericTank-Separate_4287602436`:
`type = Tank-Sep-Steel-HP`, Kerosene 1059.2, AK20 1780.5, Nitrogen TANK and RESOURCE 10800).

## Slice A — the harness says why (done)

- `godot/Scripts/Harness/Flight/AscentCheck.cs`: `LogStageFeed` (`ascent feed` lines at each press, at a refusal, every 20 s), `ascent spin` lines in a
  spin window, `OwnPropellantSpent` (a hosted motor that emptied its own tank in the window burnt out; not a refusal).
- Measured: `C:\tmp\2373d-out-1` fails at stage 5 with the S2253 `status='Lack of pressure'` and its tank full; `-3` (repaired craft) lights the S2253
  and clears the stage-3 spin motors (`row eng=3/3/0`), ends "command lost".

## Slice B — the stage's fuel bar does not depend on the engine being flamed out

Files: `sim/Craft/StageStack.cs` (`ComputeFuelFractions`/`FindFeed`), and only if needed `sim/Craft/ActiveEngines.cs`.

- Today a hosted engine that is flamed out has thrust 0 (`EngineModes.DllEngineSpec`), gets no thruster group, and the row's `FuelFraction` and
  `FeedFuelFraction` are 0 with its tank full. The feed set (which tanks the engine reaches, which propellants) must not depend on thrust: build it for
  the stage's engines whatever their thrust, or fall back to the engine's propellant names (`StockEngineSpec.Propellants`) over the tanks its feed graph
  reaches when the group is missing.
- Do not change what burns or what the dry-engine icon means beyond the bar: a flamed-out engine with a full tank shows full, not dry.
- Test (new, in the stage-stack test class): a two-part craft (tank + engine) whose engine spec has thrust 0 reads `FuelFraction` 1.0 and
  `FeedFuelFraction` 1.0 with the tank full, and 0.5 at half; the existing stage-stack tests unchanged.
- Acceptance: the test; quick tier; under the realism set with the unrepaired craft the stage-5 row reads `fuel=1,000` at every press (it read 0,000).

## Slice C — measure, then fix, the spin motors' torque in vacuum

Files: a test beside the hosted-engine thrust tests (`tests/Periapsis.Sim.Tests` or `modhost/Tests`, by topic), then whatever the measurement names.

1. Measure first, at the stage-6 press of the repaired craft (or a test craft: a tank with three `ROSmallSpinMotor` under `-mods`, `-site orbit`): log each
   motor's thrust force direction in the vessel frame and its application point, and the part-load torque (`LastPartLoad`) the step adds. Report the roll
   torque the three give against r × F from the part positions.
2. Then the fix the numbers point to: (a) thrust along the part axis instead of the model's `thrustTransform` → use the transform; (b) mirrored copies
   cancelling → plan 638's flip rule; (c) torque not added → add it in that path.
- Acceptance: in vacuum the three motors spin the stage up about its long axis at the rate r × F / I gives (within 10 %, the owner's tolerance), with pitch and yaw
  rates under 10 % of roll at burnout; `ascent spin` lines show the rate changing during the window.
- If stability assist then fights the deliberate roll, record what the original does on `docs/plans/owner-test-list.md` (`[Original + mods: realism set]`).

## Slice D — the ascent profile follows the body (harness only)

File: `godot/Scripts/Harness/Flight/AscentCheck.cs`.

- `HorizonAltitudeMetres` becomes an instance value: 45 km × (pad body atmosphere top / 70 km), 45 km on a body with no atmosphere; `-ascent-horizon
  <metres>` overrides it. Stock unchanged (atmosphere top 70 km).
- Report `horizonAltitudeMetres` and the largest pitch error of the Turn phase (`turnPitchErrorMaxDegrees`) in the JSON, so a craft that cannot follow the
  programme reads as that, not as a short apoapsis.
- Acceptance: stock `-harness ascent` (default craft) passes with the same cut apoapsis as `main` within 1 % and `horizonAltitudeMetres` 45000; under the realism
  set the JSON shows 90000 (atmosphere top 140 km) and the pitch error.
