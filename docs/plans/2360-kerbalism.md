# 2360-kerbalism.md — the all-in-one life-support and background-simulation mod through the native mod host

**Fixes:** known-bugs "The life-support mod's crew get no supplies: its run-time patch names are not seen" (removed whole, slice 2, including its
first-tick `Lib.CrewCapacity` sentence for the tests' orbital placement).

## Goal

The mod (folder `GameData/Kerbalism`, plugin `Kerbalism.dll` 3.44; configs in `GameData/KerbalismConfig`; needs `000_Harmony` and
`KSPCommunityFixes`) runs from its own DLL in Periapsis as in the original game. No hand-written port (plan 1728): every gap is a native-host or core
gap. The mod replaces most of the resource simulation, so it is done in slices ordered by what a player notices first.

## Problem (survey, 2026-12-13)

Measured on the modded install (read only; the tests work on `CorpusCopy` copies), mod set `000_Harmony, KSPCommunityFixes, ModuleManager.4.2.3.dll,
CommunityResourcePack, Kerbalism, KerbalismConfig`. The mod's architecture (from its published source): a scenario module `KERBALISM.Kerbalism` whose
`OnLoad` runs a one-time core start-up (sim, radiation, science database, science dialog hook, renderers, UI, part prefab tweaks, game-event hooks) and
whose `FixedUpdate` steps every vessel in `FlightGlobals.Vessels` (its own environment evaluation, resource broker, profile rules and processes per
crew member, background simulation of unloaded vessels); an `Instantly` addon `Loader` that parses its settings and profile and injects
`Profile*`/`Feature*` names for ModuleManager (`MM40Injector.ModuleManagerAddToModList`); 40 part modules; Harmony patches on game code.

- **Binding.** `Kerbalism.dll` 636 types (4 failed), 4,589 methods (176 failed), 268 stand-in members missing: Harmony's `AccessTools`,
  `HarmonyMethod` and `Harmony.Patch`; the CommNet node/link/path generics; deployed-science and sentinel types; dialog and canvas UI members;
  crew, proto-part and orbit members; `GameEvents` fields; engine members of its sun-exposure renderer.
- **Without its dependency** the loader refuses the plugin ("needs KSPCommunityFixes").
- **Start-up**, in the order each blocked the next: `Localizer.ReplaceTags` (bound by reflection into a delegate in a static constructor; without it
  every resource broker, rule and process failed to parse: "failed to load rule" x7, "failed to load process" x27), `AssetBase.GetPrefab(string)` null
  (science dialog hook), the planner's body sort (no bodies in a test hub: the head supplies them; the test now does too),
  `AvailablePart.iconPrefab` null on light prefabs (icon scaling of its parts), `ResearchAndDevelopment.GetExperimentIDs` empty and no experiment
  catalogue outside a flight (science archive window indexes the first experiment), `GameEvents.onNewVesselCreated` null (its event hooks), and the
  placeholder vessel of the stand-in world, taken for a craft at the body's centre ("Shit hit the fan for vessel").
- **Harmony patches** are recorded, not applied (the stand-in's rule). None is needed for slices 1 and 2.
- **Life support.** The profile's part patches (`@PART[*]:HAS[#CrewCapacity[>0]...]:NEEDS[ProfileDefault]:FOR[KerbalismDefault]`, and the
  `NEEDS[Feature*]` ones) are gated on names the mod's `Loader` adds at run time, after parsing the unpatched game database. The host's database is
  built before any mod code runs, and `NativeModListNames` calls the hook in an isolated load where `Loader.Start` has not run, so the list is empty:
  the `mk1pod.v2` carries ElectricCharge 50 and MonoPropellant 10 and no Food, Water or Oxygen. The rules then consume nothing.

## Slices (by player value), each with its measure

1. **Loads cleanly** (done here). 0 failed types, 0 failed methods, 0 missing stand-in members (`NativeLoadCensus`); the scenario starts in the space
   centre, editor and flight with no exception; a crewed pod in orbit steps 600 s with no exception after the first second; negative control: without
   `KSPCommunityFixes` the plugin is refused.
2. **Crew life support on a loaded vessel.** First the run-time mod-list names: run the `Instantly` addons of the assemblies that declare
   `ModuleManagerAddToModList` against the unpatched database before calling the hook (as the original's load order has them), or rebuild the
   database once the provider has loaded them. Measure: a crewed pod carries the profile's Food/Water/Oxygen; over one home-world day in orbit one
   person uses Food `floor(t/10800) x 0.1312141885`, Water `floor(t/5400) x 0.03359375`, Oxygen `t x 0.00172379825` within 10 % (read from
   `Profiles/Default.cfg`; the skipped test `One_crew_member_eats_drinks_and_breathes_at_the_profiles_rates_in_orbit` is written); on the pad no Oxygen
   (rule modifier `non_breathable`, negative control); with Oxygen emptied the person dies after about 180 s (degeneration 0.0055555/s to 1.0) through
   `Misc.Kill` (`Part.RemoveCrewmember`, `Vessel.RemoveCrew`, `ProtoCrewMember.Die`; the session's crew-loss path from plan 2311).
3. **The planner in the editor.** Its window opens from its toolbar button and lists the craft's supplies and days; measured against the same rules.
4. **Background simulation of unloaded vessels.** A crewed vessel left in orbit drains at the same rates while unloaded and under warp; values survive
   save and load (`modscenarios.cfg`).
5. **Its UI panels** (vessel monitor, telemetry, notifications) in the head, screenshots per panel.
6. **Radiation** (belts, storms, shielding; needs the body magnetosphere data the profile gives).
7. **Comms** (its own signal model over our bodies; its CommNet handler stays off).
8. **Science** (its data, drives and transmission; the stock dialog hook).
9. **Reliability** (failures and repair).

## Outcome (slice 1)

- Census: 636 types (0 failed), 4,612 methods (0 failed), 2,235 stand-in references (0 missing).
- Scenario start-up completes; space centre, editor and flight: 0 exceptions (`KerbalismFromDllTests` 2/2, `KerbalismDependencyTests` 1/1).
- Crewed pod in orbit, 600 s at 1x: 0 exceptions after the first second (`KerbalismLifeSupportFlightTests.A_crewed_pod...` 1/1); the first tick
  after the orbital placement throws once in `Lib.CrewCapacity` (known-bugs).
- Host fixes beside the stand-ins: body density, 1/spin and solar day are set when bodies are mirrored; a light prefab has its config's seat count
  and a placeholder icon a spawn replaces; proto parts of loaded and unloaded vessels carry their loader entry; the experiment catalogue is read from
  the patched database when no flight supplied one; the stand-in world's placeholder vessel is of unknown type until a craft claims it.
- Slice 2 not done: blocked on the run-time mod-list names (above).
- No harness check yet: the mod draws nothing of its own in slice 1, and its windows are slice 5.

## Outcome (slice 2: crew life support on a loaded craft)

Mod set `000_Harmony, KSPCommunityFixes, ModuleManager.4.2.3.dll, CommunityResourcePack, Kerbalism, KerbalismConfig`; `mk1pod.v2` on a small
tank and an engine, one person, crewed on the pad and then put in a 100 km orbit.

- Run-time mod-list names: the hook-declaring assemblies' "instantly" addons run against the unpatched database first (`NativeModListNames`).
  The mod's loader adds `ProfileDefault` and 13 `Feature*` names; the profile's part patches apply (the pod gains its processes, habitat, sensors,
  reliability and the `_Scrubber`/`_WaterRecycler`/`_WasteProcessor`/`_MonopropFuelCell` tanks).
- The pod carries Food 1.35, Water 0.7, Oxygen 187 (the profile's `on_pod` x 1 seat; the mod puts them on the prefab when its scenario starts).
- Over 21,660 s in orbit (a home-world day and a minute, 2 s steps at 100x): Food 0.264573 (expected 0.262428, +0.8 %), Water 0.133744
  (0.134375, -0.5 %), Oxygen 37.637 (37.3375, +0.8 %); the person stays aboard.
- Pad, 600 s: Oxygen 187 to 187 (the home world's air is breathable; orbit would use 1.034). Negative control passes.
- Oxygen emptied in orbit: the person is lost after 183 s (profile: 1 / 0.0055555 = 180 s at variance 0); the session records the crew loss.
- The first-tick throw in `Lib.CrewCapacity` after an orbital placement is gone. What remains: each process controller throws once in its `Start`
  in the flight's first tick (4 exceptions; known-bugs). After the first second: 0 exceptions in 600 s (orbit) and in 21,660 s.
- Host changes (generic): the instantly addons before the list hook; `ConfigDatabase.ForInstall` keyed on the list source; light prefabs carry
  `ModuleCommand`/`KerbalEVA` from their config; instances take a prefab's added resources; a craft part without `RESOURCE` nodes holds the
  editor's resources (`EditorPartResources.Of`); a part module added as a plain component knows its part; direct writes to a loaded part's tanks
  are taken as own changes; `Part.started` after a part's start; `atmosphereContainsOxygen` for the home world's air only [H].
- Found on the way: the mod takes a person first met away from the pad for a rescue (no supplies used, vessel not simulated), so the tests and the
  harness start on the pad; and its resource cache puts back, once, an amount changed outside it (the death test empties the tank twice).
- Harness: `-harness life-support-flight -site pad` logs the supplies every 2 s and puts the crewed pod in orbit at 3 s. First run (`C:\tmp\w2360-hr2`): Food,
  Water and Oxygen 0, because a boot straight into the flight builds the pod before the mod gives pods their supplies, and the full prefab (which
  replaces the light one in the loader's list) had no command module, so the mod gave it none. Fixed generically: full prefabs carry
  `ModuleCommand`/`KerbalEVA` from their config as light ones do; at the flight's scene start each loaded part takes the tanks its prefab (or its
  list entry's prefab) gained since it was made (`NativePart.AdoptPrefabResources`), reported once through the new
  `IExternalPart.TakeAddedResources` and added to the part's own tanks by the session (`AddExternalTanks`); a scene start gives every
  list entry without a prefab its light one and every proto part's entry a prefab (the mod's `Lib.CrewCapacity` read a null one and threw).
  Final run `C:\tmp\w2360-hr16` (exit 0): pad 1 person, Food 1.35, Water 0.7, Oxygen 187.000000; in orbit Oxygen 186.998378 (4.0 s) to 186.977233
  (16.2 s), 0.00174 a second (profile 37.3375 / 21,600 s = 0.00173); ElectricCharge 139.996 to 139.547. Food and Water are taken per meal (6 h
  interval), so they stay 1.35 and 0.7 in 16 s. The screenshot shows the craft in a 100 km orbit and no mod window (the mod draws none yet).
  First-tick exceptions in the head: 5 (4 `ProcessController.Start`, 1 `VesselHabitatInfo.HabitatsUpdate`; known-bugs); `Lib.CrewCapacity` gone.
- `CraftResourceBuilder.ResourcesForInstance` with a provider adds the resources a mod added to the part that the craft's nodes and the config do
  not name (asked with the part's saved modules); the provider's part answers are asked again after a scene start.
- Install tests `Tac|Kerbalism|NativeModListNames|PatchOracle|B9|KasFromDll`: 60 passed, 24 failed, 31 skipped; the
  24 (4 `B9PartSwitchFromDllTests`, 20 `KasFromDllTests`) fail on the slice-1 commit too (checked in a worktree of 640ab718), so they are not this slice's.
- Tests: `KerbalismLifeSupportFlightTests` 4/4 (rates, pad, death, 600 s run), `KerbalismFromDllTests` 2/2, `KerbalismDependencyTests` 1/1.

## Outcome (slice 0: first-tick throws)

- The four `ProcessController.Start` throws are gone (tests and head). Cause: the mod builds its record of each vessel from the saved flight state's
  vessel list when its scenario loads, and the host's list was empty (and a proto vessel had no id). Fix (generic): at the flight scene's start, before
  the scenarios load, `HighLogic.CurrentGame.flightState.protoVessels` lists every flight vessel's proto vessel with `vesselID` set (`SyncFlightStateVessels`).
  The announcement of new vessels stays two ticks late for TAC's first pass (TAC tests unchanged).
- A part instance now carries the `ModuleCommand`/`KerbalEVA` its prefab got from the config: the head's 5 "prefab has 1 ModuleCommand, the instance 0"
  errors per run are gone.
- `KerbalismLifeSupportFlightTests.FirstSecondExceptions` is now 0. Tests `Kerbalism|Tac|MechJeb|ModuleCommand`: 40 passed, 31 skipped (mods not in the
  corpus), 0 failed. Quick tier: Data 1087, Sim 5543, ModHost 766 (9 skipped), 0 failed; sln and godot 0 warnings.
- Harness `C:\tmp\2360-hr-s0b` (`life-support-flight -site pad`, exit 0): mod exceptions 1 (was 5): `VesselHabitatInfo.HabitatsUpdate` once in the first
  tick, head only (known-bugs, cause not found).

## Outcome (slice 4: background simulation, loaded part)

- A crewed pod left in a 100 km orbit while the player flies a second craft 90 degrees round it (unloaded) uses its supplies under 1,000x warp:
  over 21,660 s Food 0.264573 (expected 0.262428), Water 0.133744 (0.134375), Oxygen 37.6092 (37.3375), all within 1 %; the sim holds the reduced
  amounts at the switch back; 0 exceptions (`KerbalismLifeSupportFlightTests.An_unloaded_crewed_pod_uses_its_supplies_under_warp`). No host change
  was needed. Not measured yet: the values across a save and load (`modscenarios.cfg`).

## Status of slices 3 and 5 to 9 (this branch)

- Slice 3 (planner) was a gap at that commit (lifetimes 0, the editor step threw); fixed in the next round (below).
- Slice 5: the mod's toolbar button shows in the head's rail as an empty tile (no icon, no title; screenshot `C:\tmp\2360-hr-s0b\life-support-window.png`);
  its windows are not drawn. Not started.
- Slices 6 to 9 (radiation, comms, science, reliability): not started.

## Outcome (slice 3: the planner; slice 4: save and load; slice 5: first look)

- Planner (slice 3, works): with a `mk1pod.v2` craft in the editor and the mod's button pressed, the planner's lifetimes are Food 111,115 s (pod's
  1.35 over the profile's 0.1312 per 10,800 s: 111,117), Water 112,520 s, Oxygen 108,480 s (187 / 0.00172380 = 108,481); 0 exceptions in the editor
  (`KerbalismFromDllTests.The_planner_works_out_the_editor_crafts_supplies`, un-skipped). Host fixes, all generic:
  - the editor ship's stand-in vessel is no longer in `FlightGlobals.Vessels` (only the throwaway editor part's vessel was kept out; the mod stepped the
    editor craft as a flight vessel);
  - `ShipConstruction.ShipManifest` is the editor craft's crew manifest (`EditorManifest`: a part entry per part with its seats, command parts' seats
    filled from the roster's available crew); `PartCrewManifest.GetPartCrew` and `GetCrewableParts` return what it holds;
  - a toolbar button's `toggleButton.Value` follows its on state; a button added with no callbacks (`AddApplication`) is named by the assembly that
    added it (owner and title "Kerbalism") and is kept across scenes (the mod adds it once from a static launcher);
  - light prefabs are inactive, as full prefabs are: the mod adds its habitat module to the person prefabs, which then ran `FixedUpdate` every tick.
  - Found on the way: the test read a census copy of the mod's assembly (a census loads its own copy); tests take `NativeModLoadContext.LiveAssembly`.
- Save and load (slice 4): a crewed pod in orbit, 300 s, saved (`SaveScenarios`, flight save text), resumed in a new provider: Food 1.35, Water 0.7,
  Oxygen 186.482092 before and after; 600 s later Oxygen used 1.04277 (profile 1.03428, +0.8 %); crew aboard (`A_save_and_resume_...`). The resumed
  flight's first tick throws once in `HabitatsUpdate` (known-bugs).
- Slice 5 (first look, gap): the monitor opens in the head from the mod's rail button and is drawn as loose text without a frame; the tiles have no
  picture (known-bugs; `C:\tmp\2360-hr-s5\life-support-window.png`). The harness check takes `PERIAPSIS_LS_BUTTON`/`PERIAPSIS_LS_WINDOW`.
- Slices 6 to 9 not started.
- `TweakScaleFromDllTests.Every_loaded_part_has_a_prefab...` now allows a light prefab's command/person module (slice 2 gave light prefabs those; the test
  failed on the branch since then).
- Install tests `Kerbalism|Tac|TweakScale prefab|EditorShip|Toolbar`: 55 passed, 31 skipped, 0 failed. Failing on the branch before this round too
  (checked in a worktree of 3d89f1ef): `NuclearThermalEngineFromDllTests` (5), `ModSetRoundTripTests` (1), `ModSetEditorTests` (1),
  `KisInventoryFromDllTests.Kis_kerbal_stand_in...` (1); not this round's.

## Outcome (the eight failing install tests; slice 5: tile pictures)

- On a worktree of `origin/main` (00978464) the NuclearThermalEngine (5), ModSetRoundTrip (1) and ModSetEditor (1) tests fail too; they are not this
  plan's. `KisInventoryFromDllTests.Kis_kerbal_stand_in...` passes on main and failed on the branch: slice 2 gave part instances the person module
  `KerbalEVA` beside the command module, and KIS's person inventory read a crew list it did not have yet in `OnStart`. Instances now get only the
  command module (light prefabs keep both); 3/3 passes.
- Tile pictures (works): the mod scales its icons by drawing them into a render texture (`Graphics.SetRenderTarget`, `GL.LoadPixelMatrix`,
  `Graphics.DrawTexture`) and reading them back (`Texture2D.Resize`, `ReadPixels`). The stand-in's `SetRenderTarget` did nothing and `ReadPixels`
  cleared the block, so every icon came out transparent. `SetRenderTarget` now sets `RenderTexture.active`, and `ReadPixels` copies the active render
  texture's software pixels (none active: as before). The planner test now asserts the tile's picture: 38x38, 489 visible pixels; the head's rail
  shows both icons (`C:\tmp\2360-hr-s5b\life-support-window.png`).
- Still open: the monitor's frame and background (known-bugs). Slices 6 to 9 not started.
- Checks: quick tier Data 1087, Sim 5543, ModHost 774 (1 skipped), 0 failed; `Kerbalism|Tac|KisInventory|TweakScale|Texture|Raster|SCANsat` 156
  passed, 31 skipped, 0 failed; sln and godot 0 warnings.

## Outcome (slice 5: the monitor's panel; slices 6 to 9; the nuclear engine tests)

- Monitor panel (works, placement open): the mod draws its monitor as `GUILayout.BeginArea(rect, style)`, with the style a copy of the skin's window
  style; it does not use `GUILayout.Window`. The stand-in's `GUI.BeginGroup` painted its style only when it had text. A group or area now paints a style that has a background
  with no text too, as the original does. The head treated a textless box with no drawable picture as a spacer, and now frames one in the skin's
  "window" style (`ExternalGuiPaint.DrawsNoFrame`; the skin's window picture has no pixels here, so the head's own fill is drawn). The planner test
  asserts the 280x454 panel box and that the head frames it. The head shows a panel behind the monitor's rows
  (`C:\tmp\2360-hr-s5c\life-support-window.png`). Still open: the panel is see-through and sits over the readouts and the tool rail (known-bugs).
- Slice 6 radiation (works): after a minute in a 100 km orbit, the mod's record says 1.11e-6 rad/s (pad 8.3e-8, the air shields it), inside the
  magnetic field and below the inner belt. The crew member's radiation rule holds 7.11e-5 rad, which is that rate over the about 64 s since the
  launch (`Radiation_in_low_orbit_is_above_the_pads_and_the_crew_accumulates_it`). No host change.
- Slice 7 comms (gap): the connection record is worked out each step (charge present), but it says `no_link` with no active antenna. The mod reads
  the stock network, which the host does not simulate (known-bugs). `Comms_the_pod_has_a_connection_record`.
- Slice 8 science (partly checked): the pod carries the mod's `Experiment` and `HardDrive` modules, the drive has room, and nothing in them throws
  in a minute of orbit (`Science_the_pod_carries_the_mods_experiment_and_drive`). Running an experiment and storing its data is not checked yet.
- Slice 9 reliability (works for a minute): the pod's components carry the mod's `Reliability` modules, and nothing malfunctions or throws
  (`Reliability_the_pods_components_are_tracked_and_none_fails_in_a_minute`). Failures over a long flight are not checked.
- `NuclearThermalEngineFromDllTests` (5, failing on main too): a test expectation issue, not a host gap. The catalogue was read with every corpus
  mod, and the corpus now holds the life-support mod. Its patches add its planner module and change the hydrogen tank's switch subtypes, while
  the host ran only the pack's DLLs (B9's `CurrentSubtype` indexed an empty list). The class now reads the catalogue with its own mods and the
  resource pack (`ModSelectionScope`, restored on dispose): 4 of 5 pass. The augmented-mode test still fails at spawn: a tank's config amount is above its
  maximum (known-bugs).

## Outcome (comms link, an experiment to the drive, the panel's fill, the tank amount)

- Comms (works, one label wrong): the sim has its own network (`sim/CommNet`). Each loaded vessel's link now goes to external modules as
  `ExternalVesselState.CommLink` (`DemoFreePlaySession.ExternalCommLinkOf`). With the network off, every craft is connected straight home at full
  signal, the original's rule. With it on, the last solve gives connected, signal and the first hop. The provider makes it the stand-in vessel's
  `vessel.connection`, which was never assigned before (null): connected, signal, and a control path with one hop. The stand-in's
  `CommNetNetwork.Initialized` is now true, and `Instance.CommNet` is an empty graph; the mod's network handler waits for both. The mod's record
  of the pod now reads linked. It reads `indirect_link` for a hop home, because the stand-in's `HopType` value differs from the one the mod was
  built with and the original's could not be found (known-bugs). Rate 0: the pod has only its internal antenna, which the mod does not count.
  The network-on path has no test of its own here.
- Science (works): the pod's crew report, started with the mod's own `Toggle`, runs in orbit and records one file on the pod's drive in two minutes
  (`Science_an_experiment_records_its_data_on_the_drive`).
- Panel (look works, placement open): a textless box in the skin's window style is drawn with the head's opaque window fill and outline, as a mod
  window's frame (it was the see-through control fill) (`C:\tmp\2360-hr-s5d\life-support-window.png`). The panel still covers the top-right
  readouts and the rail. The mod anchors a screen-layer area at `Screen.width`, and the head keeps only windows left of the rail. Both generic fixes
  reach further, so this is recorded in known-bugs.
- Tank amount (works): an amount above the tank's maximum spawns full, with a warning, as the original clamps. The fuel switch's default subtype
  gave the hydrogen tank less room than the config's amount. `NuclearThermalEngineFromDllTests`: 5 of 5. Unit test
  `ExternalTankSpawnTests.An_amount_above_the_tanks_maximum_spawns_full_with_a_warning`.
