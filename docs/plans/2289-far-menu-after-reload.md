# Plan 2289: FAR's tool-rail entry is missing after a reload

**Status:** branch `2289-far-menu-after-reload` (from `origin/main` cfcfefc4). Cause found and fixed; checks in the task doc.

## Problem

Owner report, 2026-12-11, on main: in the space centre, FerramAerospaceResearch's settings entry was missing from the right-hand tool rail after the
second load of a game (main menu, then Continue). Kerbal Alarm Clock's entry was kept.

The owner's hypothesis was plan 2279 (quit messages at process quit only). The harness says otherwise (see Measurements).

## Cause

FAR's entry is the button of `FerramAerospaceResearch.FARDebugAndSettings`, a once addon (`KSPAddon(MainMenu, once: true)`). Its object is kept
across scenes (`DontDestroyOnLoad`). The addon adds its button in a one-time ready handler (`OnAppLauncherReadySetup`) and removes that handler
after the first add, so the button is the only thing that brings it back.

When the toolbar leaves a scene, `ApplicationLauncher.EndScene` keeps a button only when `OutlivesScene(b.OnTrue)` holds and the next scene's
flags show it (`ShownIn`). `OutlivesScene` checked the callback's behaviour for `PeriapsisKeptAcrossScenes`, but `DontDestroyOnLoad` on the
addon's object marks the object, not its behaviour. So FAR's button was destroyed at the first scene change (hub to editor). The ready handler was
already gone, so nothing added it again, and every later entry had no entry.

## Fix

- `modhost/Stubs/Assembly-CSharp/Toolbar.cs`: `OutlivesScene` also counts a callback whose behaviour sits on a kept game object. `EndScene` keeps a
  button whose callbacks outlive the scene in every scene (not only the ones its flags show it in), as the stock toolbar does; a button hidden in the
  next scene loses its press state (`SetFalse(false)`, no callback). `ShownInScene` is public.
- `modhost/Runtime/NativeModuleProvider.cs` (`ToolbarButtons`): the list the rail reads holds the buttons of the current scene only (their flags).
  The keys keep each button's index in the whole toolbar list, which `ToolbarPress` looks up.
- Scene-bound objects are unchanged: `EndScene` (also at the return to the menu, `EndScene(MAINMENU)`) still sends each one `OnDisable` and
  `OnDestroy` through `DestroyNow`. Plan 2279's quit path is unchanged.
- Test: `modhost/Tests/ApplicationLauncherSceneTests.cs` (the kept-once-addon rule, the scene-bound rule, the press state, the flags table).
- Harness: `-harness loading` reports `railFirstEntry` and `railSecondEntry` (the rail's mod entries at each hub entry: owner, key, on).

## Measurements

`-harness loading -loading-menu-wait 10`, `PERIAPSIS_MODHOST_NATIVE=1`, the 59-folder mod set (`C:/tmp/2274-mods59.txt`), a private copy of the
shared mod install (`C:/tmp/2289-modcopy`), `PERIAPSIS_MENU_SCENE=on PERIAPSIS_QUALITY=0`, `--max-fps 30 --audio-driver Dummy --log-file`, fresh
`-saves`, `-content-settings` and `-game-settings`.

| Run | FAR entry, first hub entry | FAR entry, second entry (Continue) | FAR NullReferenceException lines (godot.log) |
|---|---|---|---|
| `54aeaa07` (before plan 2279) | present (`toolbar/1`, off) | **absent** | 5 |
| `origin/main` cfcfefc4 (this plan's base) | present (`toolbar/1`, off) | **absent** | 0 |
| this branch | present (`toolbar/1`, off) | present (`toolbar/0`, off) | 0 |

The `harness-loading` report `passed` is true in all three runs. The `[modhost-native]` line count is 15 and the `System.Exception` line count is 16
in both origin/main and this branch (the same as the 2279 record after its fix).

The `54aeaa07` row shows the entry was already lost before plan 2279. Plan 2279 removed the NullReferenceExceptions (5 to 0); it did not cause this.

## Open

- The owner's pre-2279 game may have a different sequence (no editor visit before the reload); the harness sequence drops the entry at the first
  scene change, which every build does. The owner can confirm in the game: a load after a visit to the editor should show the entry.
