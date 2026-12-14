# Plan 2353 task doc: a body's shown name everywhere

Plan: `docs/plans/2353-body-shown-names-everywhere.md` (the audit table numbers below refer to it). Work in your own worktree under `C:\tmp`;
quick tier plus the targeted tests named. Identity, saves, subject ids and lookups keep `BodyRecord.Name`; only text changes.

## Slice A — helper and the sim text sites (Haiku)

1. New `sim/Bodies/BodyShownNames.cs` (licence header): `public static Dictionary<string,string> Build(IEnumerable<BodyRecord> bodies)` = the body of
   `FlightSessionBootstrap.ContractBodyShownNames` (`sim/Presentation/FlightSessionBootstrap.cs:432`); make that method call it.
2. `DemoFreePlaySession` (in `DemoFreePlaySession.Debug.cs` beside `DebugBodyName`): a lazy `BodyShownNames.Build(World.Bodies)` and
   `public string ShownBody(string? internalName)` returning the mapped name, else the input (`""` for null).
3. Apply at audit rows 4-12: `VesselList.cs:142`, `DemoFreePlaySession.cs:2854`, `CommNetwork.cs:139`, `Survey.cs:193` (use `body.ShownName`
   where a `BodyRecord` is at hand), `ScienceRun.cs:1140`, `AsteroidSample.cs:133`, `ScienceTransmit.cs:530` (and `:596` if it shows a body),
   `ExternalModules.cs:1130`, `SurveyTelescope.cs:144` (use `ShownBody(...)` on the stored internal name). Before each, grep the field's readers:
   if any compares it with a body `Name` or uses it as a key, add a separate shown field instead and report it.
4. Row 13: `ScienceArchiveModel.GroupTitle` takes a `Func<string,string>` (or the model holds one, set by the session); `ScienceArchiveWindow.cs:170`
   shows shown names in the body drop-down but keeps the internal name as each item's value/metadata for the filter.
5. Tests, new class `BodyShownNameTextTests` (`tests/Periapsis.Sim.Tests`, no trait): a session/bodies fixture whose home body has
   `DisplayName = "Earth"`; assert `ShownBody("Kerbin") == "Earth"`, unknown names unchanged, the vessel list row's `BodyName` is "Earth", the HUD
   situation line for in-space-low with no biome contains "Earth", `GroupTitle` gives "Earth, ...". Run it on `main` first: it must fail there.

## Slice B — contract targets and the tracking station (Haiku, after A)

1. `sim/Presentation/ContractTargets.cs`: add `string ShownBody` to `ContractOrbitTarget` (after `Body`) and to the waypoint target record built at
   `DemoFreePlaySession.ContractTargets.cs:166`; fill with `body.ShownName ?? ""`. Fix every constructor call (grep, tests included).
2. `godot/Scripts/Tracking/TrackingStationController.cs:500`: `orbit.ShownBody`. Grep `godot/` for other text uses of a target's `.Body`
   (waypoint labels, map tooltips) and switch those too; lookups stay on `.Body`.
3. Test: in `BodyShownNameTextTests`, an accepted orbit contract about the renamed home body gives `ShownBody == "Earth"`, `Body == "Kerbin"`.
4. Build `godot/Periapsis.Godot.csproj`; 0 new warnings.

## Slice C — the native host's `CelestialBody.displayName` (Haiku)

1. `modhost/Runtime/NativeWorld.cs`: a `Func<string,string?>? BodyShownName` and `SupplyBodyNames(Func<string,string?>?)`; `Body(name)` sets
   `bodyDisplayName = BodyShownName?.Invoke(name) ?? name` (line 299); `SupplyBodyNames` also re-sets `bodyDisplayName` of bodies already in
   `FlightGlobals.fetch.bodies`.
2. Carry the map from the session to the provider the way `BodyScienceTable` travels (`sim/World/ExternalModules.cs:1446` request record and the
   start call that reaches `NativeModuleProvider.EnsureWorld`/`EnsureWorldSteps`, `modhost/Runtime/NativeModuleProvider.cs:6146-6222`): an optional
   `Func<string,string?>? BodyShownNames` set from `DemoFreePlaySession.ShownBody`-equivalent (slice A's dictionary; if A is not merged yet, build it
   with `BodyShownNames.Build` there). Call `SupplyBodyNames` next to each `SupplyScience`.
3. Test (`modhost/Tests`, a new `NativeBodyNameTests`): a `NativeWorld(null, null, null)` with a map `Kerbin → Earth`: `Body("Kerbin").displayName ==
   "Earth"`, `bodyName == "Kerbin"`; a body made before the map is supplied is renamed when it arrives. Restore any process-wide state (AGENTS.md).

## Slice D — harness craft choice for a realism run (Haiku)

1. `godot/Scripts/Harness/Boot/MissionControlCheck.cs` (~line 337-350): without `-craft`, try `InstallCraft("VAB", "Science Jr")`; if the editor
   reports parts not installed, try each `<install>/Ships/VAB/*.craft` in name order until one loads, log `mission-control: craft <name>` either way,
   and fail as now only when none loads.
2. `godot/README.md`, `mission-control` row: replace the `RO FASA Redstone Mercury` example with: realism run = `-mods` every non-`Squad*` folder of
   the install's `GameData`, no `-craft` (or a stock craft such as `Science Jr`); RO's FASA/RN craft need packs the realism copy does not have.

## Slice E — exit code in the report (Haiku)

1. `MissionControlCheck.Finish` (`:417`): `_report["exitCode"] = _failures.Count == 0 ? 0 : 1;` before the JSON is written.
2. `godot/README.md`, "Exit code (plan 700)": one sentence: read the code from the console wrapper (`*_console.exe`) or `Start-Process -Wait
   -PassThru`; a plain PowerShell `&` on the GUI exe does not wait and reports 0.
3. Check: one stock run that fails on purpose is not needed; read the code of the next real run both ways and report it.

## Runs (orchestrator / slice D or C delegate)

Realism `-harness mission-control` on a private copy of `C:\tmp\ksp-rss-copy` (delete it before reporting), `PERIAPSIS_MODHOST_NATIVE=1`,
`-mods` = its non-stock GameData folders, `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, temp saves/settings. Expect no "Kerbin"
in `harness-mission-control.json`. Stock run must still pass.
