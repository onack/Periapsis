# 2256 task: loading spinner on the main menu

Plan: `2256-main-menu-loading-spinner.md` (what the menu waits for, the design, the acceptance).

## Steps taken

1. Found what the start menu waits for: `BootFlow.ShowMenu` starts `BootstrapData.Preload`, `ElevationPrefetch.Start`, `SharedBodyTextures.Preload`
   and `CrewFigureLibrary.PrefetchEarly`; the menu's `DataPending` (career words and mod scan) and the planet scene's `MenuScene._loading`
   read task are the other two. Each got a read-only state accessor: `BootstrapData.PreloadRunning`, `ElevationPrefetch.Running`,
   `SharedBodyTextures.Running`, `MenuScene.Reading`; `CrewFigureLibrary.PrefetchBusy` already existed.
2. `LoadingSpinner` (new): caption plus eight discs built once; a frame writes `Rotation` only, `_Process` runs only while shown,
   every part ignores the mouse. Bottom-right corner of `StartMenu`, shown while `DataPending || BackgroundLoading()`.
3. `#PERI_menu_loading` added to the seven `data/Strings` files (en "Loading", de "Lädt", es "Cargando", fr "Chargement",
   pt-br "Carregando", ru "Загрузка", zh-cn "加载中"). CRLF kept.
4. Harness scenario `menu-spinner` (`MenuSpinnerCheck`): records every change of the spinner from the menu's first frame, pictures
   while shown and after it is gone, checks mouse ignore, New Game and Mods on when gone, spinner hidden at the end. Registered in
   `BootFlow.IsFlowScenario` and `CreateCheckCore`.
5. Editor import (`--headless --import`) wrote `.uid` for `LoadingSpinner.cs` and `MenuSpinnerCheck.cs`.

## Build

- `dotnet build godot/Periapsis.Godot.csproj`: build succeeded, 0 warnings, 0 errors.

## Harness runs

Both launched with `PERIAPSIS_LOADING=on --max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, temporary
`-saves`, `-content-settings`, `-game-settings`, never `-foreground`, one at a time.

| Run | Install | Spinner shown | Spinner gone | New Game and Mods on at gone | Result |
|---|---|---|---|---|---|
| stock | Steam KSP folder (read only) | 0.67 s (menu frame 1) | 4.71 s | yes | passed |
| mods | `C:/tmp/ksp-modtest-copy`, `-mods MechJeb2,KIS,Kopernicus,SCANsat,FerramAerospaceResearch` (log: "Mods loaded: ... (from -mods)") | 1.27 s | 6.83 s | yes (Mods 5/58) | passed |

Pictures (each run's folder):

- stock: `C:/tmp/w2256-run/stock/menu-spinner-shown.png` (spinner bottom-right, "Reading the game's data (0 s)"), `C:/tmp/w2256-run/stock/menu-spinner-gone.png` (no spinner, New Game and Mods on)
- mods: `C:/tmp/w2256-run/mods/menu-spinner-shown.png`, `C:/tmp/w2256-run/mods/menu-spinner-gone.png` (Mods 5/58)

Reports: `harness-menu-spinner.json` in each folder, `passed: true`, `failures: []`.

## Notes

- A scripted run without `PERIAPSIS_LOADING=on` loads synchronously, so no read is in progress and the spinner does not show. That is
  the intended behaviour (nothing is loading), and the harness sets the variable to test the staged start.
- The mod libraries and the native host install happen on the boot screen before the menu appears, so they are not in the spinner's
  predicate (see the plan).
- The JIT warm-up is not in the predicate either: it runs for many seconds in the background and gates nothing the player does.
