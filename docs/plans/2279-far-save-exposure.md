# Plan 2279: FAR's save and exposure NREs (the quit messages sent at every session end)

**Status:** branch `2279-far-save-exposure` (from `origin/main` 54aeaa07). Both causes found and fixed. The task doc has the checks.

## Problem

FAR's `MainThread.StartCoroutine` threw `NullReferenceException` at each scenario save (`FARDebugAndSettings.SaveConfigs` via
`FARSettingsScenarioModule.OnSave`), and `VehicleExposure.OnDestroy` -> `Renderer<T>.Dispose` threw at each craft removal and at quit. Plan 2276 narrowed
the save NRE to the `get_Instance` result in the main-thread branch and left both open (known-bugs P2).

## Causes (found with an IL probe, `StackTrace(e, true).GetILOffset()`, and a scratch IL reader)

1. **The quit messages were sent at every session end, not only at quit.** `Boot._ExitTree` called `NativeModuleProvider.QuitMods`, which runs
   `EngineRuntime.DisableAll` (`OnApplicationQuit`, `OnDisable`, `OnDestroy` to every live object). A `Boot` is one session's head: a new game, a load,
   and the return to the start menu each replace it, and the process goes on. The probe showed `DisableAll` running again at each replacement, while the
   same objects were still alive.
2. **FAR's `MainThread` read `OnApplicationQuit` as its shutdown.** `MonoSingleton.OnApplicationQuit` and `OnDestroy` set the static `shuttingDown`,
   which is never reset. `get_Instance` returns null when it is set, so `StartCoroutine` threw at `callvirt ExecuteTask` (IL 0x1F) on the first save after
   the first session end. The probe at the NRE: `shuttingDown=True created=True instance=null`.
3. **The exposure renderer was disposed twice.** `DisableAll` sent `OnDestroy` to the same `VehicleExposure` at each session end; `DisableAll` and
   `DestroyNow` did not record that a behaviour had received it. The second `Dispose` nulled-out state was read again in `ReleaseUnmanagedResources`
   (`batchPool` is nulled by `Dispose(true)`).

The FAR save also dropped the whole scenario node: the NRE aborted `OnSave`, and `SaveLiveScenarios` keeps a node only when `Save` returns.

## Fixes

- `godot/Scripts/Boot/BootFlow.cs`: `_ExitTree` calls `NativeModuleProvider.QuitMods` (the process's quit: this root node is the process), then
  `ShutdownRelease.Run` as before.
- `godot/Scripts/Hub/Boot.Hub.cs`: `Boot._ExitTree` no longer calls `QuitMods` (a session's end is not a quit). `_modsQuit` removed.
- `modhost/Runtime/NativeModuleProvider.cs`: `QuitMods` runs once per provider.
- `modhost/Stubs/UnityEngine.CoreModule/EngineRuntime.cs` and `Objects.cs`: `DisableAll` and `DestroyNow` send the quit messages to a behaviour once
  (`MonoBehaviour.PeriapsisQuitNotified`, set after its `OnDestroy`).
- Test: `modhost/Tests/QuitMessagesOnceTests.cs` (two tests: `DisableAll` twice sends each message once; a destroy after a quit sends no second `OnDestroy`).

## Measurements

Harness `-harness loading -loading-menu-wait 15 -quality 0`, the 59-folder mod set, `PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_MENU_SCENE=on`, fresh
`-saves`, `-content-settings` and `-game-settings` per run, `--max-fps 30 --audio-driver Dummy --log-file`. Private mod copy `C:/tmp/2279-modcopy`.

| Count (godot.log) | Before (origin/main) | After |
|---|---|---|
| `System.NullReferenceException` warnings | 5 (FAR save 3, exposure 2) | 0 |
| `[modhost-native]` warnings | 20 | 15 |
| `System.Exception` lines | 31 | 16 |
| `ERROR` lines | 1 (the scenario's own `no-such-save-point`) | 1 (the same) |
| harness report `passed` | true | true |

## Open

- **The save file.** This engine writes mod scenario nodes to the game folder's `modscenarios.cfg` (plan 1647), not into the `.sfs`: the `.sfs`
  holds no `SCENARIO` blocks in the baseline either. The FAR node is in `modscenarios.cfg` before and after. Its content is the same in both runs
  (the settings did not change between saves), so this run does not show a fresh write from the save; the NRE count shows the save now returns.
- A session switch that is not a quit now sends no quit messages, so a mod's `OnDisable` (its settings writes) no longer runs at a session's end.
  It runs at the process's quit, as in the original game. Whether a mod saved something only at a session end needs a check in the owner's game.
