# 2360-kerbalism-task.md

Plan: `docs/plans/2360-kerbalism.md`. Corpus: `PERIAPSIS_MOD_CORPUS` = an install root with `GameData/Kerbalism` and `GameData/KerbalismConfig`
(and `000_Harmony`, `KSPCommunityFixes`, `ModuleManager.4.2.3.dll`, `CommunityResourcePack`).

## Slice 1 (done)

- [x] Stand-in members (`modhost/Stubs/Assembly-CSharp/KerbalismMembers.cs`, `UnityEngine.CoreModule/BackgroundSimMembers.cs`,
  `UnityEngine.UI/ColorBlock.cs`, `Assembly-CSharp-firstpass/Grammar.cs`, Harmony `AccessTools`/`HarmonyMethod`/`Patch`, members added in place).
- [x] `Localizer.ReplaceTags`, `AssetBase.GetPrefab(string)`, `GetExperimentIDs`, `onNewVesselCreated`, `KerbalFSM.currentStateName` as a field.
- [x] Host: body derived fields, light-prefab seats and placeholder icon, proto-part `partInfo`, experiment catalogue from the database, placeholder
  vessel type.
- [x] Tests: `KerbalismFromDllTests`, `KerbalismDependencyTests`, `KerbalismLifeSupportFlightTests` (rates test skipped until slice 2).
- [x] KIS stand-in test regression (instances got the person module) fixed; the other 7 failing install tests fail on `origin/main` too.
- [x] Slice 5 tile pictures: render-texture draw and read-back in the stand-in; the planner test asserts the picture.
- [x] Slice 5 panel: a layout area paints its style's background; the head frames a box in the skin's window style.
- [x] Slice 5 opaque panel (the head's window fill for a box in the skin's window style).
- [ ] Slice 5 placement (over the readouts and rail) (known-bugs).
- [x] Comms: the sim's link relayed as `vessel.connection`; the mod reads linked ("indirect" label open, known-bugs).
- [x] Science: an experiment records its data on the drive.
- [x] Tank amount above its maximum spawns full (NuclearThermalEngine 5 of 5).
- [x] Slices 6 to 9 corpus tests: radiation (works, measured), comms (record only: no link, known-bugs), science (modules and drive present;
  running an experiment not checked), reliability (modules present, no failure in a minute).
- [x] NuclearThermalEngine tests: catalogue read with the pack's own mods (4 of 5 pass; 1 known-bugs).

## Slice 2 (done)

- [x] Run-time mod-list names (`NativeModListNames`): the hook-declaring assemblies' `Instantly` addons run against the unpatched database first.
- [x] Supplies on the pod: light prefabs carry `ModuleCommand`/`KerbalEVA`, instances take prefab-added resources, a craft part without
  `RESOURCE` nodes holds the editor's list; direct tank writes taken as own changes; `Part.started`; home-world air breathable.
- [x] Un-skip the rates test; add the pad (no Oxygen use) and the Oxygen-out death tests.
- [x] First-tick `Lib.CrewCapacity` exception after an orbital placement (gone; the process controllers' first-tick throw is in known-bugs).
- [x] Harness: `life-support-flight -site pad` logs the supplies.
- [x] The head's pod carries the supplies in a flight booted straight into (harness: Oxygen 187 to 186.977 in 16 s).
- [x] First-tick throws of the process controllers (4): the flight state lists the flight's vessels before the scenarios load (slice 0).
- [ ] The habitat update's first-tick throw (1, head only; known-bugs).

## Slice 3: the planner in the editor (done)

- [x] The editor craft's vessel out of `FlightGlobals.Vessels`; light prefabs inactive (`Habitat.EVAUpdate` on the person prefabs); the editor crew
  manifest; the toolbar toggle and the no-callback button kept and named. Test un-skipped.

## Slice 4: background simulation (done)

- [x] Unloaded crewed pod under 1,000x warp uses the profile's supplies (within 1 %).
- [x] Values across a save and load (one first-tick throw in the resumed flight, known-bugs).

## Slice 5: the mod's windows in the head (gap, known-bugs)

- [x] The rail buttons are named and open the monitor.
- [x] Button pictures; the monitor's frame. [ ] Its placement (known-bugs).

## Slices 6 to 9: corpus tests in `KerbalismLifeSupportFlightTests` (see the plan's last Outcome)
