# Plan 2323: TAC supplies for the loaded craft in the space centre and the station, and the EVA suit under warp

Branch `2323-tac-loaded-craft-and-warp`, from `origin/main` (4ea04092, plan 2322). Follows plan 2322 (unloaded craft in the space centre and the
station, its "Found, not fixed" list) and plan 2321 (the EVA suit's drain, boarding and death). Not pushed.

## Goal

With TAC Life Support and BackgroundResources in the native host (`PERIAPSIS_MODHOST_NATIVE=1`), as in the original:

1. The craft the player was flying, when the player goes to the space centre or the tracking station, keeps using food, water and oxygen at the
   mod's rates while time passes there (warp included), and the sim holds the reduced amounts when the player goes back to it.
2. A kerbal on EVA uses the suit's supplies at the mod's rates under time warp above 1x: physics warp (5x) and rails warp (1000x).

Both within 10 % of the mod's configured rates (`LifeSupport.cfg`). Generic host code only; no TAC-specific branch.

## Finding: both goals already hold at this base; no code change

Measured on the base (`origin/main`, with the new tests below; the mod corpus is a copy of the install with the mods, Install tier):

- **Loaded craft in the tracking station.** The craft the player flew (A, the primary, in a 100 km orbit, one crew member) is not mirrored as
  unloaded (`LoadedExternalVessels` includes the primary). Yet the scene's world tick drops its supplies at the mod's rate: 600 s at 1,000x in 1 s steps
  with `ClockStepOutsideFlight` set, then one 1 s flight step to return. Food 0.0101732 of 0.0101562 expected (the extra 1.7e-5 is that 1 s), water
  0.00672404 of 0.00671285, oxygen 1.02984 of 1.02812. The sim's tanks read the drop at the return. The mechanism (which of TAC's calls takes the
  amounts off the loaded stand-in, and how the sim receives them) is not identified; the rate is.
- **EVA suit under physics and rails warp.** Stepped with `DemoFreePlaySession.StepFrame` (the head's path: physics warp runs the ticks of each real
  frame, 1/30 s real at 5x; rails warp is one step of real x warp at 1000x), 600 game s each: food, water and oxygen used equal the config rates to
  the printed digit (0.0101562, 0.00671285, 1.02812), at 5x and at 1000x. ElectricCharge used 2.55, which is `EvaElectricityConsumptionRate` x 600
  with the EVA lamp off (`EvaLampElectricityConsumptionRate` adds 1.278 when it is on; not tested). `Step`-based stepping gives the same figures.
- **Long rails warp.** 21,000 game s at 1,000x (21 frames of 1,000 s, `StepFrame`), a kerbal on EVA in orbit: food, water and oxygen used equal the rate
  times 21,000 s to the printed digit. The kerbal stayed 2 m from the craft (in range; see not verified).

So the drain already follows the mod's rates on these paths. Problem 1 in the brief ("only unloaded craft" get the station's supplies) is out of date
for this fixture: the loaded craft is stepped by the scene's tick.

## Tests added (modhost/Tests, Install tier)

- `TacUnloadedCraftFlightTests.Crew_supplies_drop_at_the_mods_rates_while_the_loaded_craft_is_left_for_the_tracking_station` (plan 2323 test; the
  loaded primary in the station, 600 s at 1,000x, within 10 % of the rates).
- `TacEvaSuitFlightTests.Living_outside_under_time_warp_drains_the_suit_at_the_mods_rates` (StepFrame at 5x and 1000x, 600 s each, within 10 %; the
  craft's sums unchanged).
- `TacEvaSuitFlightTests.Living_outside_through_long_rails_warp_drains_the_suit_at_the_mods_rates` (21,000 s at 1,000x, within 10 %).

Results: the two new tests in the first pair: 2 of 2 passed (48 s); the EVA warp test run again with the StepFrame form: its figures above, passed.
The full Install-tier result is in the Outcome below.

## Known-bugs

- Deleted the bullet "The loaded craft in the station are not stepped (no flight step there)." from the entry "Unloaded craft: which station-step
  path the mod's drop comes from (plan 2322)". The entry stays open: the path that takes the drop is still not identified.

## Not verified

- A kerbal beyond the 2.5 km load range during rails warp (the test's kerbal stayed 2 m from the craft). `MirrorUnloadedExternal` mirrors craft
  only (`Kind == Craft`), so an EVA vessel out of range is not an unloaded vessel there; not measured.
- A kerbal on EVA while the player is in the space centre or the station (`ClockStepOutsideFlight`): the EVA vessel is not mirrored by the unloaded
  path (same `Kind == Craft` gate), so its suit may not drain there. Not measured, and not in the brief's flight-only scope.
- The EVA lamp on (`EvaLampElectricityConsumptionRate`); the hibernate and death choices of the running-out setting under warp.
- Physics warp above 5x and the stretched-tick case of `PhysicsClock`; the head's frame timing (only `StepFrame` with fixed real frames).
- No Godot head build change was needed (no sim or head file changed); the harness was not run.
- The station's unloaded and loaded paths: the mechanism for the loaded craft is open (see the finding).
