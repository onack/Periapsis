# Plan 2351: realism-set harness findings (home body name, launch sites, station markers, harness craft)

**Status:** diagnosis and plan only (not implemented).
**Source:** the harness check of plan 2332 slice O (`-harness mission-control`, `PERIAPSIS_MODHOST_NATIVE=1`, the realism mod set:
Kopernicus, the real solar system, Realism Overhaul and their dependencies), run folders `2332o2-out-1`, `2332o-out-2`, `-out-3`.

## Problem and diagnosis

### 1. "The home body is still Kerbin, with stock moons and planets" — the body system *is* applied; the internal name leaks into the UI (a real game bug)

Evidence from the run's `godot.log` (all three runs alike):

- `planet pack: 15 stock bodies the system leaves out are dropped (Moho, Eve, ..., Eeloo)` and `33 bodies from the system node, 31 new (Ceres, Moon, ...)`.
  The planet pack's body system goes through `BodySystemSources.Apply` (`sim/Presentation/BootstrapData.cs:265-266`) and replaces the stock system.
- The tracking station's body bar shows `Earth`, `Mars`, `Jupiter`, ... and no stock body (`tr-launch-sites-*.png`, `mc-station-targets-*.png`).
- The line `Stock body catalogue: 17 bodies loaded from install` (`BootstrapData.cs:249`) is logged *before* the pack is applied and is
  misleading but true. The earlier "stock moons/planets" reading came from that line, not from what the game drew.

So the harness passes mods correctly and Kopernicus gets all it needs from the `-mods` path. The owner's game goes through the same
bootstrap (`FlightSessionBootstrap` → `BootstrapData.ReadBodies`) and gets the same system.

What is wrong is the **name**. The realism set keeps the home body's internal name `Kerbin` (a data literal the stock data refers to) and gives
the player `Properties { displayName = #RSS_Earth_name//Earth }` (`RealSolarSystem/RSSKopernicus/Earth/Earth.cfg:6-7, 30-32`). Plan 1645
carries that into `BodyRecord.DisplayName` (`sim/Bodies/BodyRecord.cs:88`, `sim/Config/BodyCatalogueConfig.cs:273`), but only three places read
it (`MapView.cs:1115`, `MapView.Station.cs:122`, `TrackingStationController.cs:204`). Everywhere else the player reads `Name`:

| Where the player sees "Kerbin" | Cause |
|---|---|
| Tracking station body panel title (pink "Kerbin" in every station shot) | `godot/Scripts/Tracking/TrackingStationController.cs:336` → `DemoFreePlaySession.DebugBodyName` (`sim/Presentation/DemoFreePlaySession.Debug.cs:30`), which returns `Name` |
| Every contract title, parameter and synopsis ("Plant flag on Kerbin", "Science data from space around Kerbin") | the contract stores the internal name as its argument (correct: identity, saves) and `ContractTexts.Argument` (`sim/Contracts/ContractTexts.cs:337-353`) prints it as is |
| Target menu of a body | `godot/Scripts/Map/MapView.Target.cs:113`, `sim/Presentation/DemoFreePlaySession.Target.cs:119` (`DebugBodyName`) |
| Transfer planner body buttons and names | `godot/Scripts/Ui/TransferPanel.cs:185, 291`, `sim/Presentation/DemoFreePlaySession.TransferTarget.cs:85, 129` |
| Editor Δv body chooser | `godot/Scripts/Ui/EditorStagingColumn.cs:182` (`body.Name`) |
| Science situation line "(Kerbin)" | `sim/Presentation/DemoFreePlaySession.Science.cs:95` |
| Debug window / debug-site labels (debug only, but cheap to fix) | `godot/Scripts/Boot.Surface.cs:211`, `godot/Scripts/Ui/DebugWindow.cs:532`, `DemoFreePlaySession.Debug.cs:69, 129` |

In the original game with this mod set the player reads "Earth" in all of these. This is a real bug the owner sees when playing the realism
install, not a harness artefact.

### 2. Launch sites offered: pad, runway, second space centre pad

- The runway entry **is right**. The realism set moves the whole space centre to its `SpaceCenter` latitude/longitude (`Earth.cfg`, `SpaceCenter`
  node: 28.608389, -80.604333) and does not remove it; the runway is part of that object (plan 2332 slice H turns it with the pad).
- The realism set removes `PQSCity[IslandAirfield]` and every `PQSCity2` (the four mobile pads) (`Earth.cfg:14` `removePQSMods`), and slice O
  already drops those sites (`sim/Presentation/SurfaceSites.cs:48-53`). It does **not** remove or move `PQSCity[KSC2]`, so that object stays at
  its stock latitude/longitude (+20.58, -146.51, docs/17 table at line 265), which on the realism home body is open Pacific Ocean.
- The set's own site list (`RealSolarSystem/LaunchSites.cfg`, `@KSCSWITCHER:FOR[RealSolarSystem]`) is inert here: it patches a node of the
  KSC Switcher mod, which is not installed in this set. So the original game offers no extra realism sites either.
- Whether the original game with this set offers the second space centre at all (and in the ocean) cannot be told from data: it goes on
  `docs/plans/owner-test-list.md`. No code change until the owner answers; the default is to keep what the original does.

### 3. Tracking station shows no launch-site markers (`launchSiteMarkers` empty) — harness bug

`godot/Scripts/Harness/Boot/MissionControlCheck.ContractNumbers.cs:175, 183` aims the station camera at
`DemoFreePlaySession.StockPadLatitudeDegrees/LongitudeDegrees` (-0.097, -74.56). With the realism set the pad is at 28.6, -80.6, which is off
screen at the 1.4-radius zoom, so no named marker is in view (`tr-launch-sites-*.png` shows the coast of South America). The far-out dots check
(line 180) passed, and `Session.StationLaunchSites` holds pad, runway and second pad: the markers exist, the camera looks elsewhere.
The game is fine (`Boot.Surface.cs:164-183` builds the markers at `PadBodyFixedPosition`).

### 4. Scenario craft that the mod set deletes — harness bug

`MissionControlCheck.cs:337` loads the stock `Ships/VAB/Science Jr.craft` (the brief said "Kerbal X"; the flight scenarios use
`HarnessDefaults.cs`, which is Kerbal X). Realism Overhaul deletes `liquidEngine2` (`RO_Squad_Engines.cfg`), so the editor refuses it
(`editor load failed ... parts not installed: liquidEngine2`) and the check fails late: "the editor's draft must hold a craft", "Nothing to
launch: the craft is empty", "timed out waiting for the launch". The scenario has no `-craft` option.

The owner has installed the Realism Overhaul craft files in the realism install (`Ships/VAB/RO FASA Redstone Mercury.craft`,
`RO FASA Atlas Agena.craft`, `RO FASA Juno Explorer.craft`). The simplest that can pass the launch checks is **`RO FASA Redstone Mercury`**:
one stage, one engine, a crewed capsule (the scenario's seats line needs crew), few parts.

### Not in scope (noted)

- "the desert's water must be a small share of its ground" (`MissionControlCheck.Area.cs:217`) is a stock-terrain assertion; on the realism
  body the chosen desert differs. Left for the mod-set harness work; it is not a game bug by itself.
- Contract orbit numbers ("orbit 120-140 km") are stock-sized on a 10x body; a contract-scaling question for another plan.

## Fix

1. **Body display name everywhere the player reads a body.** Add `BodyRecord.ShownName` (`DisplayName` when set, else `Name`) and route every
   row of the table above through it (keep `Name` for identity, logs, node names, saves). `DebugBodyName` returns `ShownName` (rename not
   needed; it is already the "label" helper). `ContractTexts` gets a body-name map (`Func<string, string?>? BodyShownName`), set in
   `FlightSessionBootstrap.cs:317` from `World.Bodies`; `Argument` replaces a plain argument that equals an internal body name with the shown
   name. Stored contracts keep the internal name.
2. **Launch sites:** no code change. Owner test item.
3. **Harness aim:** aim at the pad's own place: the `SpawnSite.Pad` entry of `Session.StationLaunchSites` (unit vector → latitude/longitude,
   the same formula as `Boot.Surface.cs:212`), falling back to the stock constants only when the list is empty.
4. **Harness craft:** `mission-control` honours `-craft <path>` (absolute or relative to the install root) and uses Science Jr only without it;
   when the editor refuses the craft, fail at once with the editor's message and "pass -craft" instead of timing out later. README row for the
   scenario names the realism run: `-craft "<install>/Ships/VAB/RO FASA Redstone Mercury.craft"`. Leave `HarnessDefaults` as is (stock runs);
   its `-craft` already wins.

## Slices (Haiku-sized; task doc has the steps)

- **A** `ShownName` + the godot/sim label call sites (table rows 1, 3-7). Tests.
- **B** Contract text body names (`ContractTexts`). Tests.
- **C** Harness: aim at the pad marker; `-craft` for `mission-control` with early failure; README row.
- **D** Owner test list item for the second space centre; known-bugs not touched.

## Tests

- `BodyRecord.ShownName`: display name wins, null falls back to `Name` (Sim, quick tier).
- `DemoFreePlaySession.DebugBodyName` on a body with `DisplayName = "Earth"` returns "Earth".
- `ContractTexts`: with a map `Kerbin → Earth`, rendering a key whose argument is `Kerbin` gives "Earth"; a non-body argument is unchanged;
  `ContractTexts.Plain` and a null map leave "Kerbin".
- Existing install-backed `modhost/Tests/RssBodySystemTests.cs` gains: the home body's `DisplayName` is "Earth" (if not already asserted).
- Harness acceptance (orchestrator, own install copy): `-harness mission-control -mods <realism list> -craft "<copy>/Ships/VAB/RO FASA Redstone
  Mercury.craft"` with `PERIAPSIS_MODHOST_NATIVE=1`: `launchSiteMarkers` holds the pad and runway names, the body panel title reads "Earth",
  no contract line contains "Kerbin", and the launch steps pass (the desert check may still fail; see Not in scope). The stock run of
  `mission-control` still passes.
