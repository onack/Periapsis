# Plan 2353: a body's shown name everywhere a player reads it

**Status:** diagnosis and plan only (not implemented).
**Source:** the realism-set run of plan 2351 (`C:\tmp\2351-out-3`, `harness-mission-control.json`, `godot.log`), after plan 2351 (`8789496e`)
added `BodyRecord.ShownName` and `ContractTexts.BodyShownName`.

## Problem

With a planet pack that renames the home body (internal `Kerbin`, shown `Earth`), three lines in that run still read "Kerbin":

| Text in the run | Where it is built | Why plan 2351 missed it |
|---|---|---|
| `Position satellite in a specific orbit of Earth.: Kerbin orbit 160-280 km, 120 deg` (and `... 120-140 km, 0 deg`) | `godot/Scripts/Tracking/TrackingStationController.cs:500` joins `orbit.Body` | `ContractOrbitTarget.Body` is `body.Name` (`sim/Presentation/DemoFreePlaySession.ContractTargets.cs:105`), not a contract argument, so it never passes `ContractTexts` |
| `[ ]   At Kerbin` (a mod contract's parameter, Mission Control detail) | the mod's own parameter title, through the native host's `CelestialBody.displayName` (`modhost/Stubs/Assembly-CSharp/World.cs:1605`) | `NativeWorld.Body` sets `bodyDisplayName = name` (`modhost/Runtime/NativeWorld.cs:299`, plan 2054), so every mod reads the internal name |

The title half ("of Earth") is right: it is a contract argument and `ContractTexts.Argument` maps it (plan 2351).

## Audit: every remaining player-visible use of a body's internal name

Grep of `sim/Presentation`, `sim/Contracts`, `sim/Science`, `godot/Scripts` and `modhost/` for body `.Name`/`.Body`/`.BodyName` reaching text.
Excluded on purpose (identity, keep `Name`): saves, subject ids (`@Kerbin...`), `ScienceRules`/`ScienceBodies` lookups, milestones (`Orbit:Kerbin`),
`BodyNamed`/`Find` lookups, node names, log lines (`BootstrapData.cs:256`, `BodyNodes.cs` logs), the harness, Contract Configurator values
(`ConfigValueCodec.cs:33`, `ExprLibrary.Globals.cs:90`: an expression compares them), `ExternalVesselState` (`DemoFreePlaySession.ExternalModules.cs:700`:
a mod looks bodies up by it), rescue spawns (`ContractEngine.cs:186-208`). Contract *arguments* holding `body.Name`
(`ContractGenerator*.cs`) are already right: `ContractTexts.Argument` maps them at render time.

| # | Site | Text it makes | Fix |
|---|---|---|---|
| 1 | `godot/Scripts/Tracking/TrackingStationController.cs:500` | tracking station mission list, orbit row | add `string ShownBody` to `ContractOrbitTarget` (`sim/Presentation/ContractTargets.cs:14`), filled with `body.ShownName ?? ""` at `DemoFreePlaySession.ContractTargets.cs:105`; the row uses it. `Body` stays (identity) |
| 2 | `sim/Presentation/DemoFreePlaySession.ContractTargets.cs:166` | the waypoint target record's `Body`; check every text use of it in `godot/` (marker tooltips, `waypoint.Label`) | same pattern: a `ShownBody` beside `Body`, used only where text is built |
| 3 | `modhost/Runtime/NativeWorld.cs:299` | every mod text that reads `CelestialBody.displayName` / `GetDisplayName()` ("At Kerbin", mod windows, drop-downs) | `bodyDisplayName` from the session's shown name: a `Func<string,string?> BodyShownName` on `NativeWorld`, supplied beside `SupplyScience` (`modhost/Runtime/NativeModuleProvider.cs:6152, 6214`) through a new optional field on the part request / `ExternalModules` start (whatever carries `BodyScienceTable` today, `sim/World/ExternalModules.cs:1446`); `Body()` uses it, and supplying it late re-sets the bodies already made. `bodyName` stays internal |
| 4 | `sim/Presentation/DemoFreePlaySession.VesselList.cs:142` | `VesselListEntry.BodyName`: vessels tool rows (`FlightToolRules.cs:81`), tracking station rows (`TrackingStationModel.cs:202`) | fill with `body.ShownName`; first check no caller compares `BodyName` with a body's `Name` (grep `VesselListEntry` users; `FlightToolRules.cs:100` only builds a change key, fine) |
| 5 | `sim/Presentation/DemoFreePlaySession.cs:2854` | snapshot `BodyName` → `HudText.cs:116` "in space near X" | `hudBody.ShownName` (only reader is `HudText`) |
| 6 | `sim/Presentation/DemoFreePlaySession.CommNetwork.cs:139` | `CommOccluder` name (the comm overlay's "blocked by X") | `body.ShownName`; check it is not used as a key |
| 7 | `sim/Presentation/DemoFreePlaySession.Survey.cs:193` | survey scanner part window lines | `body.ShownName ?? ...` |
| 8 | `sim/Presentation/DemoFreePlaySession.ScienceRun.cs:1140` | science result dialog subject line "Kerbin, flying low" | `ShownBody(d.BodyName)` (see helper below); line 1201's `marker` is identity, keep |
| 9 | `sim/Presentation/DemoFreePlaySession.AsteroidSample.cs:133` | asteroid sample "where" text | `ShownBody(subject.BodyName)` |
| 10 | `sim/Presentation/DemoFreePlaySession.ScienceTransmit.cs:530` | "transmitted N science from X" message (`#PERI_sc_tx_done_body` argument) | `ShownBody(data.BodyName)`; also `:596` recovered line if it carries the body |
| 11 | `sim/Presentation/DemoFreePlaySession.ExternalModules.cs:1130` | a mod experiment's recorded note (`#PERI_sci_note`) | `ShownBody(data.BodyName)` |
| 12 | `sim/Presentation/DemoFreePlaySession.SurveyTelescope.cs:144` | survey telescope status line | `ShownBody(info.BodyName)` |
| 13 | `sim/Presentation/ScienceArchiveModel.cs:98` (`GroupTitle`) and `:76` (`Bodies`, the filter drop-down, `godot/Scripts/Ui/ScienceArchiveWindow.cs:170`) | science archive group headers and body filter | `GroupTitle` takes a name map; the drop-down shows shown names but keeps the internal name as the item's value (filter compares `r.Body == filter.Body`) |

**Helper.** One session method, `public string ShownBody(string internalName)` in `DemoFreePlaySession` (beside `DebugBodyName`), backed by the
same lazy dictionary as `FlightSessionBootstrap.ContractBodyShownNames` (move that builder into a small static `BodyShownNames.Build(bodies)` in
`sim/Bodies/` and use it in both places). Unknown or unmapped names come back unchanged.

**Guard against new leaks.** A test that builds a session with a pack whose home body has `DisplayName = "Earth"` and asserts "Kerbin" appears in
none of: the vessel list rows, the HUD situation line, the contract orbit/waypoint targets' shown body, the science archive group titles. A text-only
probe (no Godot) keeps it in the quick tier.

## Harness item (a): the realism run's mod list and craft

The `-mods` list in `C:\tmp\2332o-mods.txt` already names every GameData folder of the realism copy (`C:\tmp\ksp-rss-copy\GameData`: the 25 mod
folders plus `Squad`, `SquadExpansion`); the `godot.log` lines 1616-1644 list them all loaded. **FASA is not installed in that copy at all**, so no
mod list can make the `RO FASA ...` craft load: Realism Overhaul ships craft files for parts packs the install does not have (FASA, and the
`RO RN ...` ones for packs that are equally absent). Plan 2351's README example (`-craft ".../RO FASA Redstone Mercury.craft"`) therefore cannot work.

Rule for a realism run: `-mods` = every folder in the install's `GameData` except the stock ones (`Squad*`; README "Mod set of a run (plan 1941)"
loads stock regardless), which `2332o-mods.txt` already is; and `-craft` = a craft whose parts are all installed: a stock craft under the RO patches
(`Ships/VAB/Science Jr.craft` or `Kerbal X.craft`). Slice D makes the check pick that itself: without `-craft`, try the install's `Science Jr`, and if
it does not load, the first craft in `Ships/VAB` whose parts are all in the catalogue (the editor's "parts not installed" check), and log which one;
and replace the FASA example in `godot/README.md`.

## Harness item (b): "mission-control scenario FAILED" with exit 0

`MissionControlCheck.Finish` (`godot/Scripts/Harness/Boot/MissionControlCheck.cs:417-427`) calls `Quit(1)` on a failure, and `_done` stops a second
call. `C:\tmp\2351-out-1\godot.log` ends on the FAILED line with no later "run ended" or "quit" line, so no other in-process `Quit(0)` (`Boot.cs:1853`,
`Boot.Hub.cs:1275`) ran after it. No code path that overrides the code was found. The likely cause is the launcher: the Godot editor binary is a
GUI-subsystem exe, so a PowerShell `& godot.exe ...` returns before it exits and `$LASTEXITCODE` is not its code; the `_console.exe` wrapper or
`Start-Process -Wait -PassThru` (then `.ExitCode`) gives the real code. Not proven: slice E writes `"exitCode"` into `harness-mission-control.json` at
`Finish` (as plan 2079's guard does for its own failures), so the report alone says what the process meant to return, and the README's exit-code
paragraph names the console wrapper as the way to read it.

## Slices

See `2353-body-shown-names-everywhere-task.md`: A helper + sim text sites, B contract targets + tracking station, C native host `displayName`,
D harness craft choice, E harness exit code in the report. A, C, D, E are independent; B after A.

## Acceptance

- Quick tier green; the new name-leak test passes and fails on `main` (it is the negative control).
- Realism `-harness mission-control` run (private copy of `C:\tmp\ksp-rss-copy`, `-mods` from the install's folders, no `-craft`): the JSON holds no
  "Kerbin" in contract, tracker or parameter lines (`At Earth`, `Earth orbit 160-280 km`), and the craft loads.
- Stock `-harness mission-control` still passes (stock: shown name = internal name, no text changes).
