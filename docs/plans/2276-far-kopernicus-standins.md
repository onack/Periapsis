# Plan 2276: FerramAerospaceResearch and Kopernicus stand-ins (the two gaps plan 2274 left open)

**Status:** branch `2276-far-kopernicus-standins` (from `origin/main` 8f7d5ba7). One gap fixed (Kopernicus's "No main menu object!" lookup, which now
finds its object). One gap not fixed (FAR's save NRE; the cause is narrowed but not confirmed). A new Kopernicus NRE is now visible, because the lookup
no longer stops `MainMenuFixer` early; it is recorded as open.

## Problem

Plan 2274 left two stand-in gaps open in the mod start's exception list:

1. FerramAerospaceResearch (FAR): `MainThread.StartCoroutine` throws `NullReferenceException` on every scenario save, from
   `FARDebugAndSettings.SaveConfigs` via `FARSettingsScenarioModule.OnSave`, so FAR's settings node is not written. Also an NRE in
   `Geometry.Exposure.Renderer.ReleaseUnmanagedResources` when a craft's `VehicleExposure` is destroyed.
2. Kopernicus logs `No main menu object!` (six lines in the baseline) because `MainMenuFixer` (Awake and Start) calls
   `Object.FindObjectOfType<MainMenu>()` and finds nothing, the menu not being the stock scene.

## What FAR does (from its IL, `FerramAerospaceResearch.Base.dll`)

- `MainThread` is a `[FARAddon]` `MonoSingleton<MainThread>`, not a `KSPAddon`. The FAR loader (`FARAddonLoader`, created by `FARKSPAdapter`) creates it
  through `ReflectionUtils.Create`: `GameObject.AddComponent` then `DontDestroyOnLoad`.
- `MonoSingleton.get_Instance` returns `instance` when `created` is set, otherwise makes a GameObject and `AddComponent`s one. `MonoSingleton.Awake`
  sets `instance` and calls `OnAwake`, which sets the static `MainThread.Thread` to the Unity main thread. `OnDestroy` and `OnApplicationQuit` set the
  static `shuttingDown`, after which `get_Instance` returns null.
- `MainThread.StartCoroutine(Func<IEnumerator>)`: if `IsMainThread` (the static `Thread` equals `Thread.CurrentThread`), it calls
  `get_Instance().ExecuteTask(...)`; otherwise it enqueues into the static `routines` queue. The NRE is raised in `StartCoroutine` itself (the top
  frame), so the dereference is the `get_Instance()` result in the main-thread branch (or the `routines` queue, which the static constructor creates).

## Measurements

Harness `-harness loading`, the 59-folder mod set (`C:/tmp/2274-mods59.txt`) from a private copy of the shared mod copy, `PERIAPSIS_MODHOST_NATIVE=1`,
fresh `-saves`, `-content-settings` and `-game-settings` per run, `--max-fps 30`, `--audio-driver Dummy`. Counts from `godot.log` of each run.

| Log line or stack | Baseline (`origin/main`) | After this plan (final run) |
|---|---|---|
| `No main menu object` | 6 | 0 |
| `System.NullReferenceException` warnings | 5 | 8 |
| of which `MainMenuFixer.Start` (new) | 0 | 1 |
| of which `MainThread.StartCoroutine` <- `SaveConfigs` (FAR save) | 1 | 1 |
| of which `Renderer.ReleaseUnmanagedResources` (FAR exposure) | 1 (stack shown) | 1 (stack shown) |
| warnings whose origin the log does not name (`Emit` shows its own frame only) | 3 | 5 |
| `System.Exception` lines | 43 | 40 |
| harness report `passed` | (report written) | `true` |

Runs: baseline `before-r2`; after-fix `after-r2` (after a guard added at the stand-in spawn; the first after-fix run `after-r1` gave the same counts).
The unnamed NRE warnings cannot be attributed from this log. The +3 NRE warnings are not explained by this plan; they may be the menu now reaching code
that aborted before, but that is not shown.

Probe runs (not committed; all probes removed): the FAR `MainThread` was created by `FARAddonLoader` through `AddComponent` and woke with `asleep=False`, so the
object exists and its `Awake` ran at start. `MainThread` received `OnDestroy` and `OnApplicationQuit` only at teardown in the probe logs, not before the save,
so the save NRE is not a destroyed `MainThread`. Which of the two null results `get_Instance` gives (`shuttingDown` or `instance`) is not confirmed.

## Fix 1: the stock main-menu object for Kopernicus

`modhost/Runtime/NativeModuleProvider.MainMenu.cs` (new): `SpawnMainMenuStandIn` makes a GameObject `MainMenu` with a `MainMenu` and a
`MainMenuEnvLogic` component, and sets `envLogic.areas` to two areas (`MunArea`, `KerbinArea`), each with children `Kerbin` and `MunPivot`. Kopernicus's
`MainMenuFixer.Start` reads `areas[1]` (Kerbin and MunPivot) and needs at least two areas, so the stand-in has those transforms and nothing else. Our menu
draws no scene.

`modhost/Runtime/NativeModuleProvider.cs`:
- `EnsureWorldSteps`: the menu's addon list starts with the stand-in, before `StartAddons(MainMenu)`, so an addon's `Awake` finds it.
- `StartScene`: spawns the stand-in when the menu scene starts and no `MainMenu` is already among the scene addons (`!_sceneAddons.Any(a => a is MainMenu)`),
  so a re-entry makes one, and a first load does not make two.

Result: the six `No main menu object!` lines are gone (6 to 0).

## Not fixed: `MainMenuFixer.Start` throws once

With the lookup satisfied, `MainMenuFixer.Start` throws `NullReferenceException` once per run (its stack is the top frame in the log). The code after the
`Kerbin`/`MunPivot` lookup reads `PSystemManager.Instance.systemPrefab.rootBody`, `Kopernicus.Utility.FindBody` and the body's `scaledVersion`, and
`CelestialBody.scaledBody`'s `ScaledSpaceOnDemand`. Which of these is null is not confirmed. It is recorded in `known-bugs.md` as open. Whether the
bodies Kopernicus moves in the menu are right is not checked (the menu draws no scene).

## Not fixed: FAR save NRE and exposure NRE

The save NRE is narrowed to `MainThread.StartCoroutine`'s main-thread branch (see above). The fix would be a stand-in that keeps the instance alive and
answers `get_Instance` (or a loader change that starts `MainThread` through `get_Instance` so `created` is set). That is not done: the mechanism
is not confirmed, and a wrong guess would hide a real `shuttingDown` teardown. The exposure NRE (`VehicleExposure.OnDestroy` ->
`Renderer.ReleaseUnmanagedResources`) is not root-caused.

## Checks

- Godot head build (`godot/Periapsis.Godot.csproj`): 0 warnings, 0 errors (incremental build after the last change). A `--no-incremental` build is in the
  task doc's checks.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): the three `Passed!` lines are in the task doc.
- Targeted: `ModHostTests`, `ModRegistryTests`, `BugReportModsTests` (the modhost surface these changes touch).

## Open

- FAR `MainThread.StartCoroutine` NRE on every save (FAR settings not saved): cause narrowed to a null `get_Instance` result, not confirmed.
- FAR `VehicleExposure.OnDestroy` NRE in `Renderer.ReleaseUnmanagedResources`: not root-caused.
- Kopernicus `MainMenuFixer.Start` NRE: new, once per run, the failing dereference not identified.
- Five NRE warnings with no attributed origin in the after-fix log (three before).
