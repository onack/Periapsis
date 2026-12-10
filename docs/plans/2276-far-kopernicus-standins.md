# Plan 2276: FerramAerospaceResearch and Kopernicus stand-ins (the two gaps plan 2274 left open)

**Status:** branch `2276-far-kopernicus-standins` (from `origin/main` 8f7d5ba7). Kopernicus's "No main menu object!" is fixed: the stand-in finds its
object, and its `MainMenuFixer.Start` no longer throws (plan 2276b, the Rotato). FAR's save NRE and exposure NRE are not fixed; the save cause is
narrowed but not confirmed. The NRE warnings are at the baseline count (5), with "No main menu object" at 0.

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

Final (plan 2276b, after the Rotato; the clean run without probes): `No main menu object` 0; NRE warnings 5 (FAR save 3, exposure 2, `MainMenuFixer` 0);
`System.Exception` lines 31; harness `passed: true`. The 5 match the baseline's origins one for one (see "The 3 extra warnings" below).

The table above is the first version's (before the Rotato) and stays as the record of that step.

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

## Fix 2 (plan 2276b): `MainMenuFixer.Start` no longer throws

The NRE was at IL offset 630 (0x276) of `MainMenuFixer.Start`, found by a probe that reads `StackTrace(e, true).GetILOffset()` of the message's
exception (no pdb needed). In the IL that is the statement after `Kerbin.GetComponent<Rotato>()`, which sets `rotato.speed` from the body's rotation
period: the stock menu's Kerbin transform carries a `Rotato` (a spinning helper), and the stand-in's Kerbin had none, so the result was null. Fix: the
stand-in's Kerbin gets a `Rotato` (`MainMenuArea` in `NativeModuleProvider.MainMenu.cs`). Start then runs to its end in the probe run and the clean run.
The later reads (`scaledBody`, `systemPrefab.rootBody`, `FindBody`, `scaledVersion`, `Instantiate`) run only past that point, and no later failure was logged.

## The 3 extra warnings (plan 2276b, line by line against the baseline)

Each `System.NullReferenceException` warning is one of three origins. `Emit` prints a stack only for the first warning of an exception, so a repeat has
no stack; its origin is the emitter path in the backtrace:

- `SaveLiveScenarios` (through `Guard`), the FAR save: `FARDebugAndSettings.SaveConfigs` -> `MainThread.StartCoroutine`. Three per run, in the baseline
  and in every fixed run.
- `NoteFailure` for `VehicleExposure.OnDestroy` -> `Renderer.ReleaseUnmanagedResources`: two per run, one with its stack.
- `NoteFailure` for `MainMenuFixer.Start`: appeared only with the stand-in (plan 2276's first version), two per run.

The 3 extra warnings of the first version were the `MainMenuFixer.Start` failures, not an unknown source, and they are gone with the Rotato stand-in.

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
- The stand-in's Rotato is one member found by IL offset; the menu's other stand-in members (the areas' transforms, the scaled-space and body reads
  after the Rotato) are not checked beyond "no later failure logged". The menu draws no scene, so the bodies' placement in the menu is not checked.
