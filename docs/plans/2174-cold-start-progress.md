# Plan 2174: the cold first start shows what it is doing, and does less of it on one thread

**Branch:** `2174-cold-start-progress` (from `origin/main` 482f35d7). Task doc: `2174-cold-start-progress-task.md`. Stages 1 to 3 done (investigation, plan); not implemented, not pushed.

## Problem

Owner, 2026-12-05: the downloaded release build (full mod set, 61 mods enabled) sits full-screen on the logo "for what feels like minutes" on its first start; the second start takes about 6 s.
"If we are doing something, we need to show it."

The game's own logs (same machine, RX 9070 XT, Windows):

| | start menu line | config database | part catalogue | drag cubes | body catalogue | part models | menu scene height maps |
|---|---|---|---|---|---|---|---|
| cold, 2026.12.03.3 | 38,765 ms | 27,177 | 27,706 | 30,085 | 36,418 | 38,416 | 39,595 |
| cold, 2026.11.19.3 | 32,458 ms | 3,344 | 52,068 | 55,092 | | 55,174 | |
| warm, 2026.12.03.3 | 1,021 ms | 4,007 | 4,658 | | | | |

(The data columns are the workers' own elapsed time from their start, which is the menu line.) So before the menu line about 32 to 39 s pass with only the logo, and the data loads take another 30 to 50 s cold against about 5 s warm.

## Findings

### What the logo is

The logo is the engine's boot splash (`godot/project.godot`: `boot_splash/image`), which stays up until the first frame is drawn. `BootFlow._Ready` runs the whole boot (`ReadyCore`, `Route`, `ShowMenu`) synchronously, so **no frame of ours is drawn until `ShowMenu` has built the start menu**. The line "start menu shown N ms after the engine started" is printed at the *top* of `ShowMenu`, before the menu is built, so it understates the time on the logo. There is no boot progress screen: `LoadingScreen` (bar, step, percent, `Drive(steps)`) exists but is only begun after the player picks a game (`StartFlight`, `BeginTransition`).

### What the main thread does between the engine start and the first frame (measured warm, modded copy, 61 mods, editor build, temporary stopwatch lines, since removed)

| from | to | ms | what |
|---|---|---|---|
| 0 | `ReadyCore` start | 1,240 to 1,590 | engine, .NET runtime, assembly load (not ours to cut except JIT) |
| `ReadyCore` | after `ApplyModsArgument` + settings | 210 to 550 | of it `ModDependencies.Read` 58 to 62 ms: **opens every DLL of every installed mod folder** (118 files, `GetFiles` over all of each mod's tree) to order the mod set; serial; runs before the line |
| | start menu line | 1,560 to 2,250 | |
| `ShowMenu` | `CareerTextsForInstall()` returns | **4,400 ms** | `CareerTexts.Load` -> `ConfigDatabase.ForInstall(...)` on the main thread. The preload thread (`BootstrapData`, "config database") is building the same database at that moment; `ForInstall` builds **outside its lock** (build, then check the cache), so the main thread parses and patches all 3,563 `.cfg` files a second time instead of waiting for the first. It ends within 0.2 s of the preload's own read. |
| | `ModInfo()` | 390 to 435 | `ModFolderReport.ScanMods`: **`ReadAllLines` of every `.cfg` in every mod folder, serially**, to count parts for the mods page; the same files the config database just read |
| | menu built | 6,480 (warm) | the menu appears; this is the owner's "second start takes about 6 s" |

So even warm, the menu is up at 6.5 s while the line says 1.6 to 2.2 s, and the whole gap is the main thread waiting for a data read the menu does not need to draw itself (`StartMenu` uses the career texts only on the New Game and difficulty pages, and `ModInfo` only on the mods page and the per-game mod guard).

### Why cold is 10 to 20 times warm: the first read of a file is slow, and it is Defender

I could not drop the OS file cache, but I could reproduce the cost of a never-scanned file. Windows 11, Defender real-time protection on, signatures current. Files copied just now to a fresh folder, then read; the same files in the install (already scanned and cached) for comparison:

| read | warm (scanned before) | first read of a fresh copy |
|---|---|---|
| open + 4 KB of each of the 118 mod DLLs (what `ModDependencies.Read` does) | 7 to 14 ms | **5,815 ms** (about 50 ms a DLL) |
| read all 3,563 `.cfg` files (17 MB), one thread | 231 to 243 ms | **14,066 ms** (about 4 ms a file) |
| the same 3,563 files, 4 / 16 / 48 threads, fresh | | 2,908 / 1,158 / 1,200 ms |

So the on-access scan is a per-file latency of 4 ms (a small file) to 50 ms (a DLL), paid once per file, and **it overlaps almost perfectly across threads** (14 s serial, 1.2 s on 16 threads). What is slow cold is what reads files one at a time, and what reads the same file twice at once. A release build's own files are fresh after an unzip (every `System.*.dll` of the self-contained runtime, our assemblies, the engine exe and the `.pck`); the mods' files become "fresh" again after a Defender signature update or a reboot clears its scan cache (this is a likely reading of why the owner's first start of a day is slow; not verified). Whatever the trigger, it is not ours to turn off (we never ask for an exclusion), but we can stop paying it serially and twice.

What is serial and ours on the cold path, with the cold cost the table implies:

1. Before the menu line: `ModDependencies.Read` over all 118 DLLs of the *installed* mods (not only the loaded ones): about 6 s cold. Plus the engine's and runtime's own first touches of the build's files, which this machine could not separate (see "Not measured").
2. After the line, on the main thread: `CareerTexts` waits for a duplicate config database (27 s cold on the owner's log, double the disk and CPU of the real one), then `ScanMods` re-reads every mod cfg serially (up to 14 s cold).
3. The workers' reads behind the menu are parallel already, but the config database build is doubled (above), and the first loading step ("Loading the game's data") waits for them.

What I could **not** attribute: the owner's 32 to 39 s before the menu line is about 6 s of `ModDependencies.Read` by this arithmetic plus the exe, the `.pck` and the self-contained runtime's first start. The rest is unmeasured here (the build is not exported on this machine, and a cold machine cannot be made). The plan therefore starts with a boot timeline in the log (slice 1), so the owner's next cold log splits it exactly.

### The exported build is not ReadyToRun

There is no `PublishReadyToRun` anywhere (`*.csproj`, `Directory.Build.*`, `export_presets.cfg`): the exported build JITs `Sim`, `Data`, `ModHost` and the head on every start (the framework itself is precompiled). The warm export reaches the menu line in 1.0 s, so JIT is not the 35 s, but it is a share of the warm 6 s (`JitWarmup` hides part of it) and ReadyToRun images are 2 to 3 times larger, which is more bytes for Defender on a cold first read. Worth measuring, not worth assuming (slice 5).

### Prior work this builds on

Plans 420 (staged load, `LoadingScreen`, `BootstrapData.Preload` at the menu), 1505 (data read ahead, parallel hull points and drag cubes), 2095 (bootstrap cost on the load's critical path), 1841/2097 (modded cold start to the space centre, known-bugs entry "A modded cold start is 31 to 35 s"). None of them covers the time before the first frame or the menu's own main-thread waits. Nothing for this is in `known-bugs.md` or the backlog.

## Proposed fix

### (i) A boot progress screen from the first frame

- `ReadyCore` keeps only what the first frame needs (arguments, settings, display, fonts, `LoadingScreen`) and returns. The rest of the boot becomes `BootSteps`, an iterator driven by `LoadingScreen.Drive` (one advance a frame, the pattern of `Boot.LoadSteps`), with the existing title "Periapsis" and a step line in plain words: *Reading settings*, *Checking the mod libraries (n of 118)*, *Reading the game's configuration (n of 3,563 files)*, *Reading part models*, *Preparing the menu*. The bar is real progress where the work counts (files done, from an `IProgress`-style counter the reads already have), and a step the work cannot count keeps the bar where it is and shows elapsed seconds beside the text (a stalled step must look alive, not stuck).
- The screen is the one the loading uses (`UiTheme`, `UiKit`, text through `Txt`/`OwnText` keys `#PERI_boot_*`), so it needs no new look; it is the same screen the player then sees for a game load, which avoids a second style.
- The menu is built when its own inputs are ready (see ii), the screen goes (`Finish`), no fallback branch for a missing install (a missing install still goes to the picker as now).
- Before the first frame the engine's splash is all there is; that stretch (engine, runtime, assembly load) is not ours to draw. Slice 1's log line says how long it is on the owner's machine.

### (ii) Cuts that are ours

| # | Cut | Expected gain (warm / cold) |
|---|---|---|
| 1 | `ConfigDatabase.ForInstall` single-flight: one build per signature, a second caller waits for the first (a `Lazy<ConfigDatabase>` per key under the lock). Tests: two threads asking at once get the same instance and one build. | warm: nothing on the wall (the waits move); cold: halves the disk and CPU of the biggest read, removes the doubled scan queue |
| 2 | The start menu does not wait for the config database. `CareerTexts` and `ModInfo` become lazy for `StartMenu` (`Func`/`Lazy`, resolved on the New Game / mods page, with the boot-screen wait text if still reading), so the menu is built right after the first frame. Continue/Load go through the loading screen, which already waits for the same data. | warm: menu at about 2 s instead of 6.5 s; cold: menu at the time of the pre-frame work instead of 27 s later |
| 3 | `ModDependencies.Read` reads the DLL headers on all cores (`Parallel.ForEach` over the DLL list, then the same sequential dependency resolution; result identical, test against the serial result on the fixture folders) and runs as a counted step of the boot screen; only for the mods the order is needed for (it is needed for the loaded set and for the mods page's order plan, so the installed ones: keep them, but cache the result by the DLLs' size and write time in the cache folder, so the second start reads no DLL header at all). | cold: 5.8 s -> about 0.5 s (16 threads); second start: 0 |
| 4 | `ModFolderReport.ScanMods` reads cfgs in parallel and is lazy (only the mods page needs it); better, take the part counts from the config database the preload already parsed (`SourceFile` is tagged on every node) so no cfg is read twice. | cold: up to 14 s of serial reads gone; warm 0.4 s |
| 5 | **Measure ReadyToRun** on the export: `PublishReadyToRun` for `Periapsis.Sim`, `Data`, `ModHost`, `Periapsis.Godot` (needs the crossgen pack from nuget.org: check `godot/nuget.config` before; the rule is only that Godot packages never come from there). Adopt only if the warm menu time or `jit` counts improve and the cold first read is not worse (bigger files). | warm: unknown until measured; do not promise |
| 6 | Order the first reads by what the menu needs: start `BootstrapData.Preload` and the crew/elevation/texture prefetch after the menu is shown rather than beside the pre-frame work, so the scan queue serves the menu's files first (they all start at the menu line today). | cold: small, measure first; drop if the timeline shows nothing |

Cuts 1 to 4 are what the evidence supports; 5 and 6 are optional experiments, each with a go/no-go on a measured number.

### (iii) How to verify

- **Harness timing** (`-harness loading -loading-menu-wait 5`, modded copy read-only, `PERIAPSIS_MENU_SCENE=on`, `--max-fps 30`, quality 0, baseline worktree of `origin/main` alternated, three runs each): the new `boot` timeline lines (process age at `ReadyCore`, each boot step, first frame, menu built) and `menu built` before/after. Expect the menu from 6.5 s to under 2.5 s warm (modded copy).
- **A cold-cost check that does not need a cold machine**: the fresh-copy experiment of this plan, made repeatable as a committed script `tools/cold-read-cost.ps1` + `.sh` (copies the install's mod DLLs and cfgs to a fresh folder under `C:\tmp\<name>`, times a serial and a 16-thread first read, deletes the copy), run before and after cuts 3 and 4 against the same tree: cold-path serial reads should read as the parallel number.
- **Tests:** single-flight `ForInstall` (instance and build count), parallel `ModDependencies.Read` equals serial, the dependency cache is invalidated by a changed DLL, `StartMenu` built with lazy texts/info draws the main page without resolving them and resolves on the New Game page, the boot screen's steps reach 1.0 and `Finish`. Quick tier plus the targeted ones; `-harness loading` and the flow scenarios that open the menu (`modlist`, `funds`) `failures: []`; build 0 warnings.
- **Owner check on a fresh download** (the only way to see the real cold path): install the build from the next release, start it with the full mod set, and (a) the screen after the engine splash names its steps with a moving bar, (b) send the log: the `boot` lines give process age at `ReadyCore`, each step's wall time and the menu time; compare with the numbers above (38.8 s line, 27.2 s config database). If a stretch before the first frame is still long, its name is in the log.

## Out of scope

The engine's own splash and its time to the first frame; a Defender exclusion or any change to the user's security settings; the loading screens after the menu (plans 420, 1505, 2095, 2097 to 2099); the data reads' own cost warm (part models 3.7 s decode, drag cubes), already measured by those plans.

## Not measured

- A true cold start: the OS cache and Defender's scan cache cannot be cleared here. The Defender figures come from first reads of fresh copies of the modded install's DLLs and cfgs (118 and 3,563 files); they show the per-file latency and its parallelism, not the owner's exact seconds.
- The time before `ReadyCore` and the release export's own file touches (not exported on this machine; the editor build reads 1.2 to 1.6 s there).
- Whether the doubled config database costs more than twice cold, and whether the owner's 27 s config read is mostly that.
- ReadyToRun's effect (no export made).

## Outcome (implemented 2026-12-05; branch `2174-cold-start-progress`, not merged)

### What was built

- `BootTimeline` (head): `[Periapsis.Godot] boot: <step> at N ms (process age M ms)` lines: start of the head's boot, settings read, display applied, first frame, mod libraries read, menu built, boot screen done, and the menu's data (career texts, mod scan, menu data in the menu). The process age is from the operating system's start of the process.
- **Boot progress screen.** A player's start (and `-harness loading`) ends `ReadyCore` after settings and display and runs the rest as `BootSteps` behind the loading screen (`LoadingScreen.Drive`, title "Periapsis", `UiTheme`/`UiKit`): Reading the settings, Checking the mod libraries (n of N, from `ModDependencies.Progress`), Opening the start menu; words `#PERI_boot_*` in the seven string files. A failed step falls back to the plain route (picker or menu). The screen writes its own `load 'Periapsis': ready in ...; steps: ...` timeline line. Scripted runs keep the one-go boot.
- **`ConfigDatabase.ForInstall` single flight** (`Lazy` per install and signature; `BuildsMadeFor` counts builds; a failed build is not kept).
- **The start menu is built without waiting.** `StartMenu(..., deferData: true)` is on screen at once; New Game and Mods stay off, with the line "Reading the game's data (n s). New Game and Mods are available when it is done.", until a worker has read the career words and the mod scan and `SetData` builds the New Game, difficulty and mods pages. Continue, Load, Settings and Exit work at once. Scripted runs (and `PERIAPSIS_LOADING=off`) build the menu with both, as before.
- **`ModDependencies`:** headers read on all cores (`Parallel.ForEach`), memoised by path, size and write time for the whole process (the loader's later `ItemOf` calls hit it), kept between starts in `<cache>/mod-dll-headers.txt` (a player's start, or a run that names `-cache`; a harness run writes nothing outside its folders). The order resolution is still sequential and identical.
- **`ModFolderReport.ScanMods`:** folders in parallel and the cfgs of a folder in parallel (counts identical; it runs on the menu's worker now).
- `tools/cold-read-cost.ps1` + `.sh`: the fresh-copy first-read timing used for this plan, a runtime `-GameData` argument, copies removed at the end.

### Numbers (modded copy, 59 mod folders, read-only; `-harness loading -loading-menu-wait 5`, `PERIAPSIS_MENU_SCENE=on`, editor build, `--max-fps 30`; baseline = a worktree of `origin/main` with one marker line, alternated with the branch, 16-core machine, warm file cache)

| | baseline | branch |
|---|---|---|
| menu built, ms after the engine start (3 runs each) | 6,252 / 6,323 / 6,331 | **1,828 / 1,788 / 1,853** |
| first frame drawn (boot screen on it) | none (no frame before the menu) | 1,216 to 1,499 |
| mod libraries step (118 DLLs, harness: no cache file) | inside the pre-menu time, serial | 0.37 to 0.38 s, with a count on screen |
| career texts + mod scan in the menu (New Game / Mods usable) | before the menu appeared | 4.6 to 5.1 s after the engine start, while the menu is already usable |

The menu now appears at the engine's pre-frame cost plus about 0.6 s of steps instead of 6.3 s warm. The data read itself (config database 2.8 to 3.9 s here) is unchanged, but it is behind a menu the player can already use for Continue, Load and Settings.

First-read cost, `tools/cold-read-cost.ps1` on the modded copy (fresh copies, Defender on), one thread against 16:

| | 1 thread | 16 threads |
|---|---|---|
| 118 mod DLLs (19 MB) | 5,551 ms | 826 ms |
| 3,563 cfgs (17.3 MB) | 12,796 ms | 1,091 ms |

These are the two serial reads this plan made parallel (the pre-menu DLL header read, the menu's cfg scan). The cached header file takes the DLL read to zero on the second start. They are proxies: a true cold start was not reproduced.

### Tests

Quick tier: Data 1,399 (new `ConfigDatabaseSharingTests`), Sim 6,368 (1 skipped), ModHost 676 (8 skipped, new `ModDependenciesCacheTests`): three `Passed!` lines, 0 failed. Install-backed on the stock install: the Data classes touched (`ModFolderReport`, `OwnText`, `ConfigDatabase`, `ModBoundary`, `Localization`, `ModSelection`, `ModLoadOrder`) 80 passed, ModHost (`ModDependenc*`, `NativeModLoader*`, `NativeModuleProvider*`) 13 passed, Sim (`Bootstrap`, `CareerTexts`, `Preload`) 17 passed; `GodotScriptUidTests` passed with `BootTimeline.cs.uid` committed. `dotnet build Periapsis.sln` and `godot/Periapsis.Godot.csproj`, `--no-incremental`: 0 warnings, 0 errors.

### Not done, dropped or not verified

- **ReadyToRun: not measured, dropped** (no export made on this machine). Left as an open idea, with the caution that bigger files cost more on a cold first read.
- **Preload ordering (cut 6): not done**; without a cold machine there was no number to justify it. The `boot:` lines will show whether the preloads compete with the menu.
- **`ScanMods` from the preloaded config database: not done**; it reads in parallel instead, on a worker behind the menu.
- **No "n of 3,563 files" bar for the config database read**: it runs behind the usable menu and shows elapsed seconds (the read has no counter; adding one is a separate change).
- **Negative control of the single flight** (the old code failing the two-thread test) was not run; the test counts builds per install, which the old code made twice.
- **A true cold start and the exported release build are unverified.** The pre-frame stretch (engine, runtime, the build's own first file reads) is not shortened and cannot be drawn; the `boot:` lines (process age) will give it on the owner's next cold log. The cold-path claims rest on the fresh-copy measurements above.
- `-harness loading` fails at its first load on `origin/main` itself, identically with this branch: on the stock install an `ObjectDisposedException` in `Hud._Ready` (AddChild on a disposed panel) at the hub load; on the modded copy with the 59-folder `-mods` list, the "This game's mods are not the mods in use" dialog at Continue. Neither comes from this plan; both left as found (no known-bugs entry written). The `modlist` scenario does not run here (its fixture install lacks `sharedassets9.assets`), also identical on `origin/main`.
- The `.sh` of `cold-read-cost` was not run (Windows machine).
- Screenshot of the boot screen mid-load: `C:\tmp\w2174-shots\boot-screen.png`, taken with `PERIAPSIS_BOOT_SHOT=<file.png>`, a diagnostic that saves the picture while the step "Opening the start menu" is on screen.
