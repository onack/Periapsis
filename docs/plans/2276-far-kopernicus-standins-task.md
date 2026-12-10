# Plan 2276 task: FerramAerospaceResearch and Kopernicus stand-ins

Companion to `2276-far-kopernicus-standins.md`. The measurements and the decisions are in the plan.

## Steps taken

1. Worktree `C:/tmp/w2276-far` (branch `2276-far-kopernicus-standins` from `origin/main` 8f7d5ba7), `godot/.nuget-local` copied in.
2. Read plan 2274 and its task doc, the `known-bugs.md` FAR (P2) and Kopernicus (P3) entries, and the IL of FAR's `MainThread`, `MonoSingleton`,
   `FARAddonLoader`, `ReflectionUtils`, and Kopernicus's `MainMenuFixer`, `Utility.FindBody`, using `docs/analysis-tools/modil` (built to the scratchpad;
   the tool was not changed).
3. Private mod copy `C:/tmp/2276-modcopy` (robocopy of the shared read-only copy `C:/tmp/ksp-modtest-copy`); mod list `C:/tmp/2274-mods59.txt`.
4. Baseline run `before-r2` on `origin/main` code: Kopernicus `No main menu object` 6, NRE warnings 5, harness report written.
5. Probe rounds r1 to r4 (temporary probes in the stubs and in the menu spawn, all removed before the final runs): wake and destroy logs of FAR
   components, `Destroy` and `AddComponent` of FAR types, sends of `OnDestroy` and `OnApplicationQuit` to FAR components, the menu spawn. Findings are
   in the plan (`MainThread` exists and woke; no `MainThread` teardown before the save in the probe logs).
6. Fix 1 (`NativeModuleProvider.MainMenu.cs`, two call sites in `NativeModuleProvider.cs`). The first version spawned the stand-in in `StartScene` as
   well as in `EnsureWorldSteps` (run `after-r1`); the guard `!_sceneAddons.Any(a => a is MainMenu)` was added (run `after-r2`).
7. Final runs: `after-r1` (unguarded, same counts as `after-r2`) and `after-r2` (guarded, the reported numbers). Both: fresh `-saves`, `-content-settings`,
   `-game-settings`, `--max-fps 30`, `--audio-driver Dummy`, `--log-file` in the run folder, background (no `-foreground`), one launch at a time.
   `after-r2` report `passed: true`.
8. Probe lines and the two stub reverts removed (`Objects.cs`, `EngineRuntime.cs`); `git diff` shows only the fix.

## Checks

- Godot head build after the last change (`dotnet build godot/Periapsis.Godot.csproj`): 0 errors, 0 warnings.
- Quick tier: see the result line in the hand-back.
- Targeted: `ModHostTests`, `ModRegistryTests`, `BugReportModsTests`.

## Log counts

Counts from each run's `godot.log` (the plan's table has the same numbers):

- baseline `before-r2`: `No main menu object` 6; NRE warnings 5; `MainMenuFixer.Start` 0; FAR save 1; FAR exposure 1 (stack shown).
- final `after-r2`: `No main menu object` 0; NRE warnings 8; `MainMenuFixer.Start` 1; FAR save 1; FAR exposure 1 (stack shown); `System.Exception` lines 43 to 40.

## Notes for the next agent

- The IL dumps of `MainThread.StartCoroutine` and `MonoSingleton.get_Instance` are the starting point for the FAR gap: test whether `shuttingDown` or
  `instance` is the null, with one probe in the run that reaches the save (not at teardown).
- Kopernicus's `MainMenuFixer.Start` NRE is the next dereference after the lookup. Add a probe on the stand-in's transforms (`areas[1]`, its children)
  before deciding whether the stand-in needs a body or a scaled-space object.
