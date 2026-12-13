# Plan 2324: TAC on an unloaded crewed craft: the crew dies when a supply runs out

Branch `2324-tac-unloaded-crew-death`, from `origin/main` (4ea04092). Follows plan 2318 (an unloaded craft's supplies at the mod's rates) and plan 2321
(a kerbal's death outside reaches the sim). Not pushed.

## Goal

As in the original with TAC Life Support and BackgroundResources: a crewed craft beyond the 2.5 km load range whose supply runs out past the mod's limit
loses its crew when TAC's setting for running out is "Die" (the setting's other choice, "Hibernate", hibernates them instead; the mod's default is
"Hibernate", so the death is the setting's choice, not a default). The death reaches the sim World: the person is taken off that craft, and the craft stays.

## What was found

A probe (temporary, deleted before the commit) on an unloaded crewed craft with its oxygen emptied in the sim, the setting set to "Die", the other craft
flown at 1,000x in 30 s steps:

1. **TAC does kill.** `Tac.LifeSupportController.ConsumeOxygen` takes the death branch once the time without oxygen passes the limit
   (`MaxTimeWithoutOxygen` times `Max(1, TimeWarp.CurrentRateIndex)`, from TAC's `LifeSupport.cfg`: 7200 s at rate index 0). It calls `KillCrewMember`
   on a person from `vessel.GetVesselCrew()`, and the mod logs "died of oxygen deprivation!" each time (the kill repeats after each TAC reset of
   `lastOxygen`). Food and water take the same branch (`ConsumeFood`, `ConsumeWater` also call `KillCrewMember`).
2. **The kill is undone every mirror.** For an unloaded craft `KillCrewMember` takes the person off the proto part snapshot that holds them
   (`ProtoPartSnapshot.RemoveCrew`) and calls `ProtoCrewMember.Die()`. The host's `MirrorUnloadedCrew` then rewrote each snapshot from the sim's crew,
   and `WriteSnapshotCrew` set the record's roster status back to `Assigned`: the person was back in the snapshot and alive one mirror later.
3. **The sim is never told.** `CollectCrew` reports losses only from loaded stand-in parts. Nothing read a death off an unloaded craft's proto part
   (the gap in plan 2318's notes). So the sim kept the person aboard the craft, with the craft's `GetVesselCrew` count at 1 throughout.

The measured state at the moment of TAC's kill (probe): TAC's `knownVessels` record `numCrew=1`, `lastOxygen` moved forward on each kill, the stand-in
crew and snapshot `[Kaiia Northford]` with status `Assigned`, the sim's crew `1`. The first run of the probe, at 2,000 steps of 10 s, showed no death
because the mod's limit is scaled by the warp rate index (at 1,000x the threshold is past the 20,000 s the probe ran): a test has to run long enough.

Plan 2318's "70,000 s, the crew did not die" was run with the setting at its default, "Hibernate": no kill, so there was nothing to lose.

## Fix

- `modhost/Runtime/NativeModuleProvider.Crew.cs`
  - `_unloadedCrewWritten`: the names the mirror last wrote into each unloaded craft's snapshots.
  - `CollectUnloadedCrewLosses` (new): before the snapshots are written, a person the mirror wrote last time who is still listed by the sim and is now
    in no snapshot of the craft (TAC removed them), or whose record is Dead or Missing, is a loss, reported as a loaded craft's is (`ReportCrewLoss`).
    A loss is forgotten once the sim no longer lists the person aboard the craft.
  - `MirrorUnloadedCrew` takes the craft's key; a reported person is not written back into a snapshot while the sim still lists them; what it writes is
    recorded.
  - `ForgetCrewOfCraftsNotIn` keeps a loss of a craft that is still unloaded (it was dropped with the loaded set, before); `ForgetUnloadedBaselinesNotIn`
    drops the written names of a craft that is gone.
- `modhost/Runtime/NativeModuleProvider.cs` (`MirrorUnloaded`): `CollectUnloadedCrewLosses` runs beside `CollectUnloadedChanges`, before either
  write path; both `MirrorUnloadedCrew` calls pass the key.
- The session is unchanged. In a flight step the unloaded mirror runs before the provider step, and `ApplyExternalCrewLosses` after it takes the loss
  off the craft in that same step (`World.LoseCrewAboard`). The space-centre and station clock path (`TickClockOutsideFlight`) has no hand-off after its
  mirror, so there the sim takes the person off at the next flight step. That file is agent 2323's area; left as it is.

## Tests

`modhost/Tests/TacUnloadedCraftFlightTests.cs`, Install tier (corpus):

- `A_crewed_craft_beyond_the_load_range_that_runs_out_of_oxygen_loses_its_crew_when_the_mod_says_die`: craft A's oxygen is emptied in the sim before it
  goes beyond the load range; the setting `hibernate` on TAC's `settings_sec1` is set to "Die" and put back in `finally`; the other craft is flown at
  1,000x in 30 s steps until A has no crew (cap 6,000 steps). Asserts: A's sim crew is 0, craft A stays in the sim, no exception logged.
- Negative control: with the call to `CollectUnloadedCrewLosses` removed, the test fails (the person is still aboard after 6,000 steps of 30 s).

The other three tests of the class (the supplies at the mod's rates, the processing setting off, the tracking-station step) are unchanged and pass.

## Outcome

- The new test passes with the fix and fails without it (see Tests).
- `dotnet test modhost/Tests --filter "FullyQualifiedName~TacUnloadedCraftFlightTests"`: 4 of 4 passed (one run, with the fix).
- Known-bugs entry "Unloaded craft: its crew never dies when its supplies run out (plan 2318)" deleted (solved). Its open question, whether the original
  kills the crew of a craft out of range, is now an owner item (`owner-test-list.md`, Mods, plan 2324); the plan 2318 owner item covers the supplies only
  and is unchanged.

## Not done / not verified

- The "Hibernate" choice on an unloaded craft is not tested (the hibernate path is `HibernateCrewMembers`, untouched).
- Food and water deaths of an unloaded craft take the same path (`ConsumeFood`, `ConsumeWater` call `KillCrewMember`) but no test runs them.
- A loss found in the space centre or the station reaches the sim at the next flight step, not at once (see Fix).
- The original's behaviour is not observed: the owner item asks for it.
- TAC's `knownCrew` records and `knownVessels` after the death were read in the probe, not asserted in the test.
