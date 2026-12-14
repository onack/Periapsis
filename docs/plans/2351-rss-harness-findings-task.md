# Plan 2351 task doc: realism-set harness findings

Plan: `docs/plans/2351-rss-harness-findings.md`. Work in your own worktree under `C:\tmp`; quick tier plus the targeted tests below.

## Slice A — body shown name (sim + godot)

1. `sim/Bodies/BodyRecord.cs`: add `public string? ShownName => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;` beside `DisplayName` (line 88).
2. `sim/Presentation/DemoFreePlaySession.Debug.cs:30`: `DebugBodyName` uses `body.ShownName` (keep the "Body N" fallback).
3. `sim/Presentation/DemoFreePlaySession.TransferTarget.cs:85`: `BodyDisplayName` returns `body.ShownName` when not empty.
4. `sim/Presentation/DemoFreePlaySession.Science.cs:95`: `(body.ShownName ?? "?")`.
5. `godot/Scripts/Ui/EditorStagingColumn.cs:182` and `godot/Scripts/Ui/DebugWindow.cs:532`: `AddItem(body.ShownName ?? body.Name)`. Check the
   handlers of these pickers map back by index or id, not by the item text; if by text, map through the body list.
6. `MapView.cs:1115`, `MapView.Station.cs:122`, `TrackingStationController.cs:204`: replace `body.DisplayName ?? body.Name` with `body.ShownName`.
7. Tests (new class `BodyShownNameTests` in `tests/Periapsis.Sim.Tests`): ShownName with and without DisplayName; DebugBodyName returns "Earth".
8. Build `godot/Periapsis.Godot.csproj`; 0 new warnings.

## Slice B — contract texts

1. `sim/Contracts/ContractTexts.cs`: add `public Func<string, string?>? BodyShownName { get; set; }`. In `Argument` (line 337), before
   `return a;`: `if (BodyShownName?.Invoke(a) is { Length: > 0 } shown) return shown;`.
2. `sim/Presentation/FlightSessionBootstrap.cs:317`: after creating `ContractTexts`, set `BodyShownName` to a lookup over the session's
   `World.Bodies` (internal `Name` → `ShownName`, only where they differ; build the dictionary once, lazily, since bodies are fixed per session).
3. Tests (`ContractTextsBodyNameTests`): map `Kerbin → Earth`; `Render` of a key (with a test dictionary) with argument `Kerbin` contains
   "Earth"; other arguments unchanged; null map keeps "Kerbin".

## Slice C — harness

1. `godot/Scripts/Harness/Boot/MissionControlCheck.ContractNumbers.cs:175, 183`: compute `(lat, lon)` from
   `Session.StationLaunchSites.FirstOrDefault(s => s.Site == SpawnSite.Pad)?.BodyFixedUnit` (`lat = asin(z)`, `lon = atan2(y, x)` in degrees,
   as `Boot.Surface.cs:212`); fall back to `StockPadLatitudeDegrees/LongitudeDegrees` when absent.
2. `godot/Scripts/Harness/Boot/MissionControlCheck.cs:337`: the craft path is `-craft` when given (rooted, or joined to `_flow.InstallRoot`),
   else `InstallCraft("VAB", "Science Jr")`. Read the argument the way other checks do (`OS.GetCmdlineUserArgs()` / the flow's arg reader).
3. After the editor load: if the draft holds no parts, `Check(false, "the craft did not load (<editor message>): pass -craft with a craft this
   install can build")` and end the scenario instead of waiting for the launch.
4. `godot/README.md`, the `mission-control` row: add the realism-set example with
   `-craft "<install>/Ships/VAB/RO FASA Redstone Mercury.craft"`.
5. Run `-harness mission-control` on stock (must pass) with `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, temp saves and
   settings. A realism run needs a private copy of the shared realism copy (never the shared one); if you make one, delete it before reporting.

## Slice D — owner test list

Add to `docs/plans/owner-test-list.md`, under the launch-site / mods section:
`[Original + mods: Kopernicus, RealSolarSystem, RealismOverhaul (no KSC Switcher)]` Open the craft picker's launch-site list in the assembly
building: is the second space centre's pad offered, and where is it (the realism set leaves it at its stock place, in the Pacific)? Expect: pad
and runway at Cape Canaveral; report whether the second pad appears. Plan 2351.

## Done when

Quick tier green (three `Passed!` lines), the new tests pass, godot builds with 0 new warnings, stock `mission-control` passes, and the realism run
(orchestrator) shows the acceptance in the plan's Tests section.
