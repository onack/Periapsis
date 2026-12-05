# Plan 2174 task: cold first start shows its steps and stops waiting on itself

Branch `2174-cold-start-progress`, worktree `C:\tmp\w2174-cold-start`. Read `2174-cold-start-progress.md` first. Do not start before the owner says go.
Harness runs: AGENTS.md rules (background, `--audio-driver Dummy`, `--max-fps 30`, `--log-file <out>/godot.log`, temporary `-saves`/`-content-settings`/`-game-settings`, the modded install read-only, `MSBUILDDISABLENODEREUSE=1`, `-m:2`). Timing work runs with no other agent beside it; repeat every measurement.

## Slices (each its own commit-sized step; 1 first, because it shows the owner's cold numbers)

1. **Boot timeline in the log.** One helper (`BootTimeline`, head) that prints `[Periapsis.Godot] boot: <step> at <engine ms> ms (process age <ms>)`; the process age is `DateTime.Now - Process.GetCurrentProcess().StartTime`, so the time before the engine's tick counter starts is in it. Lines: `ReadyCore` start, mods and settings read (with the `ModDependencies.Read` ms and DLL count), install route, first frame drawn, menu built, preload workers done. Cheap, permanent. Licence header on new files.
2. **`ConfigDatabase.ForInstall` single-flight** (`data/Content/ConfigDatabase.cs`): a `Lazy<ConfigDatabase>` per (gameData, signature) under `Gate`, so a second caller waits for the first build; a failed build is not kept. Remove the duplicate `Signature` walk where the key is already known. Tests in the existing `ConfigDatabase` test class: two threads, one instance, one build (count through a test hook).
3. **Lazy menu inputs.** `StartMenu` takes `Func<CareerTexts>` and `Func<ModMenuInfo>` (keep the `CareerTexts? texts` overload for the tests that pass one), resolves them on first use (New Game / difficulty pages, mods page, `GuardGameMods`); `BootFlow.ShowMenu` passes `CareerTextsForInstall`/`ModInfo` unevaluated. A page that opens before the data is ready shows the boot screen's wait text, not an empty page. Test: the main page builds without resolving either; the New Game page resolves once.
4. **Parallel, cached `ModDependencies.Read`** (`modhost/Runtime/ModDependencies.cs`): headers read with `Parallel.ForEach` (DOP = cores), results gathered per DLL and resolved in the existing sequential order (the same dictionaries); a cache file keyed by path, size and write time in the cache folder (`GodotCachePath`), so an unchanged install reads no header. Tests: equal to the serial result on a fixture folder; a changed DLL (size or time) is re-read; a deleted cache file is rebuilt.
5. **`ModFolderReport.ScanMods`** reads cfgs in parallel, or (preferred) the part and patch counts come from the preloaded `ConfigDatabase` (`SourceFile` on every node) so no cfg is read twice; keep `Scan` (the report) unchanged for its other callers. Test: counts equal the old serial counts on the existing fixture mods and on the modded copy (install-backed, `[InstallFact]`).
6. **Boot progress screen.** `ReadyCore` ends after settings, display and fonts; the rest runs as `BootSteps` through `LoadingScreen.Drive` (title "Periapsis", plain-words steps `#PERI_boot_*` in `OwnText`, bar from real counters where the read has them: DLLs and cfg files done; elapsed seconds beside a step with no count). Steps: settings, mod libraries, game configuration, menu. The menu is built when its inputs are not needed any more (slice 3 makes that at once); `Finish` after the first menu frame. A scripted run keeps its behaviour (no screen, same order; `LoadingScreen.EnabledFor`). `UiTheme`/`UiKit` only; a missing install still routes to the picker as before, no fallback branch. Harness: `-harness loading` additionally checks the boot screen was up, named its steps, reached 1.0 and was gone when the menu showed; screenshot of the boot screen at a mid step (a still image).
7. **Experiments (go/no-go on numbers, each reported even when dropped):** (a) `PublishReadyToRun` for the export: check `godot/nuget.config` allows the crossgen pack, export once, compare menu time and `jit` counts warm and the first-read cost of the larger files with `tools/cold-read-cost` (below); (b) start the preloads after the menu's first frame.
8. **`tools/cold-read-cost.ps1` + `.sh`** (committed, header, a pair per ADR-015): takes `-GameData <folder>` (a runtime argument, no default path), copies its `*.dll` and `*.cfg` to a fresh `C:\tmp\<unique>` (or `<tmp>/<unique>`) folder, prints the first-read time serial and on N threads for each kind and the same on the originals, then removes its copy. Run before and after slices 4 and 5 and put the numbers in the plan's Outcome.

## Checks

- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`) plus the targeted classes above (install-backed ones included); Data, Sim and ModHost result lines all `Passed!` (count them).
- `-harness loading -loading-menu-wait 5` (modded copy read-only, `-mods` the 59 non-stock folders, `PERIAPSIS_MENU_SCENE=on`) three runs baseline vs branch alternating: menu built (new boot line) from about 6.5 s to under 2.5 s; `failures: []`. Flow scenarios that open the menu: `modlist`, `funds`, `mods` check.
- `dotnet build Periapsis.sln` and `godot/Periapsis.Godot.csproj` `--no-incremental`: 0 warnings. Godot build for any `sim/Presentation` change.
- Negative control for slice 2: with the single-flight removed the two-thread test must fail (two builds).
- Owner check on a fresh download as in the plan (the only real cold test); ask for the log's `boot:` lines.

## Docs when done

Plan Outcome with the before/after table and the owner's cold log numbers if sent; `docs/00-project-plan.md` item; `godot/README.md` (boot lines, the cold-read tool); `known-bugs.md` untouched unless a remaining cold stretch is found (then an entry, with its `boot:` numbers).

## Out of scope

Engine splash and pre-engine time; Defender exclusions or security settings; post-menu loading screens; warm cost of the data reads themselves.
