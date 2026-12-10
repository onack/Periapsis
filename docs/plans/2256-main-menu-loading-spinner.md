# 2256: loading spinner on the main menu

**Owner's request (2026-12-10):** on the main menu it should be easy to see that the game is still loading. The menu is on screen
while the data it needs is read in the background (New Game and Mods stay off until then), and nothing on screen said so except a
line of text under the pages.

## Problem

After plan 2174 the start menu is built at once and fills in as the background reads finish. What the menu waits for:

| Work | Started by | Read by the menu |
|---|---|---|
| Career words and the mod scan | `BootFlow.StartMenuData` (a worker) | `StartMenu.DataPending` (New Game and Mods off) |
| Install data (bodies, parts, physics, drag cubes, definitions, part models, surface objects) | `BootstrapData.Preload` in `ShowMenu` | `BootstrapData.PreloadRunning` |
| Height maps with their sampler | `ElevationPrefetch.Start` in `ShowMenu` | `ElevationPrefetch.Running` |
| Texture index of the install | `SharedBodyTextures.Preload` in `ShowMenu` | `SharedBodyTextures.Running` |
| Crew figure prefetch | `CrewFigureLibrary.PrefetchEarly` in `ShowMenu` | `CrewFigureLibrary.PrefetchBusy` (existed) |
| Planet scene behind the menu (body catalogue, height maps) | `MenuScene._Ready` | `MenuScene.Reading` |

Not listed on purpose: the mod libraries (`ResolveLoadOrder`) and the native host's install (`NativeBodySources.InstallIfEnabled`)
run before the menu is shown (on the boot screen, which already has its own bar), so the menu never waits for them. The JIT
warm-up (`JitWarmup`) runs behind everything and holds nothing the player waits for, so it does not keep the spinner on.

## Design

- `LoadingSpinner` (`godot/Scripts/Boot/LoadingSpinner.cs`): a caption ("Loading", translated through `#PERI_menu_loading` in the
  seven `data/Strings` files) and a ring of eight discs of falling brightness, in the kit's accent colour. The discs are built once.
  A frame writes the ring's `Rotation` only; its `_Process` is switched on only while the spinner is shown.
- Placed in the bottom-right corner of the start menu, above the menu, with every part on `MouseFilter.Ignore`: the menu under it
  takes the mouse as before.
- `StartMenu._Process` sets the spinner to `DataPending || BackgroundLoading()`. `BackgroundLoading` is `BootFlow.MenuStillLoading`,
  which ORs the five background checks above. The spinner writes its visibility only when the state changes.
- Pressing New Game, Mods or any other control early keeps today's behaviour: nothing about the gating changed.
- No per-frame allocation: the predicate reads static flags under the existing locks and task `IsCompleted` properties.

## Testability

A scripted run loads synchronously (no read-ahead, `DataPending` false), so the spinner is not shown there unless the staged start
is on: the harness runs with `PERIAPSIS_LOADING=on`, which `LoadingScreen.EnabledFor` honours. The scenario `menu-spinner`
(`godot/Scripts/Harness/Boot/MenuSpinnerCheck.cs`) starts the player's way and records every change of the spinner from the menu's
first frame.

## Acceptance

- Stock install and the modded test copy (`C:/tmp/ksp-modtest-copy`, mods `MechJeb2,KIS,Kopernicus,SCANsat,FerramAerospaceResearch`):
  the spinner is visible from the first menu frame (picture `menu-spinner-shown.png`) and gone when New Game and Mods are on
  (`menu-spinner-gone.png`), with `harness-menu-spinner.json` `passed: true`.
- The spinner ignores the mouse (checked recursively in the scenario).
- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.
- Quick tier of `Periapsis.sln` (see the task doc for the result).

## Outcome

See the task doc for the runs, timings and pictures.

## Open for the owner

- The spinner sits in the bottom-right corner at the menu's 1080p layout; a placement near the title is a design call if the
  owner prefers it.
