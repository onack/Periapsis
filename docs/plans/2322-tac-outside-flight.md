# Plan 2322: TAC and BackgroundResources outside the flight

Branch `2322-tac-outside-flight`, from `origin/main` (7145e6a9). Follows plan 2318 (unloaded craft in flight) and its known-bugs entry that
`ClockStepOutsideFlight` (plan 2080) skipped the whole external step in the space centre and the tracking station, so an unloaded craft used no
supplies while time passed there. Not pushed.

## Goal

A crewed craft in flight keeps using food, water, oxygen and charge at the mod's rates while the player sits in the space centre or the tracking
station and time passes (warp included), and going back to the craft shows the reduced amounts. The host steps the mods' scenarios and addons for
those scenes on the game clock, generically (no TAC-specific code), as it does for unloaded craft in flight.

## What was done

1. **The gate no longer returns.** `DemoFreePlaySession.TickExternalModules` (sim) still never runs the provider's flight step for a clock step
   outside the flight (plan 2080's rule holds: the flight's addons do not come back in the hub). It now calls
   `TickClockOutsideFlight`: the unloaded craft are mirrored (`MirrorUnloadedExternal`, the flight's own code), the provider's scene ticks for the
   step's seconds on the game clock (`IExternalModuleProvider.StepClock`), and a forced mirror after the tick reads the changes the mods made to the
   craft's tanks at once, so the sim holds them when the player goes back to a craft (no waiting for the next 1 s mirror period).
2. **`IExternalModuleProvider.StepClock(seconds, universalTime, warpRate)`** (sim, default ignored). The native host implements it
   (`NativeModuleProvider.StepClock`): it sets the game's universal time, warp rate and `Planetarium.fetch.time`, then ticks the world once. Only the
   scene's modules run; no loaded vessel is stepped.
3. `MirrorUnloadedExternal` takes `force` to bypass its one-second period (the after-tick mirror).

Not changed: the Godot head. The hub and the station already call `session.Step` with `ClockStepOutsideFlight` set (plan 2080), so the new path
is reached from there with no head change.

## Tests

- `TacUnloadedCraftFlightTests.Crew_supplies_drop_at_the_mods_rates_while_the_player_is_in_the_tracking_station_and_the_sim_gets_the_reduced_amounts_back`
  (modhost, Install tier): the same two craft as plan 2318, B flown, A unloaded; the provider enters the tracking station; 600 s at 1,000x in
  1 s steps with the clock step outside the flight; back to the flight (one 1 s flight step); A's tanks read at the switch. Food 0.0101816
  (expected 0.0101562), water 0.00672963 (0.00671285), oxygen 1.03069 (1.02812): all within 0.3 % of the mod's rate times 600 s (the test allows 10 %).
  Its exception check is strict: no exception may be logged in the station step or the return.
- `ClockStepOutsideFlightTests.A_clock_step_outside_the_flight_ticks_the_providers_scene_on_the_game_clock` (sim, quick tier): one step gives the
  provider one `StepClock` with the step's seconds, the universal time and the warp rate, and no flight step.
- Targeted modhost run: `TacUnloadedCraftFlightTests`, `TacLifeSupportFlightTests`, `CrewMirrorTests`, `ModScenarioTests`, `NativeFlightWorldTests`,
  `TacEvaSuitFlightTests`: 26 of 26 passed.

## Save exception: fixed (second pass)

The mod's save threw `NullReferenceException` in `BackgroundResources` `InterestedVessel.Save` (inside `SaveLiveScenarios`) after a station step.
Read in-process (IL of the mod's methods via reflection, and the live entries): `Save` reads `InterestedVessel.vessel.id`. The mod's
`UpdateInterestedVessels` adds an entry for each vessel in `FlightGlobals.Vessels` keyed by its `ProtoVessel`, and `AddInterestedVessel` takes
the vessel from `ProtoVessel.vesselRef`. Our stand-in vessels never set `vesselRef`, so every entry had a null `vessel`. The original sets it
when a vessel gets its proto. Fix (`modhost/Runtime/NativeWorld.cs`): `protoVessel.vesselRef = vessel` at the three places a stand-in vessel is
made (the main vessel, a loaded stand-in, an unloaded stand-in). After the fix the station test passes with no exception logged.

## Found, not fixed

- **Which path drops the supplies.** Measured with the station step switched off entirely: no drop on the return to the flight, so the mod does
  not catch up by elapsed time when the craft is seen again. With the tick left out (mirror each step) and with the mirror left out (tick each
  step), each still drops the same to 0.2 %. So the drop follows the host's steps; which of the mod's own calls takes it is not identified. Open
  in known-bugs. The test passes either way and does not separate the two.
- **Loaded craft in the station are not stepped.** Only unloaded craft get the station's supplies. A craft the player last flew, still in range,
  uses nothing while the station passes time. Not measured.
- **Not run:** a crew-death check for an unloaded craft (plan 2318's gap, still open); a harness run of the station (no Godot path changed, so none
  was required); the full solution's Sim tier beyond the quick tier.
