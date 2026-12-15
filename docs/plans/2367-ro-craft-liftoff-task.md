# 2367-ro-craft-liftoff-task.md — implementer brief

Read `AGENTS.md` and `docs/plans/2367-ro-craft-liftoff.md` first. Work in the worktree `C:\tmp\w2367-diag`, branch `2367-ro-craft-liftoff`
(already exists; `godot/.nuget-local` already copied). Do not commit; the orchestrator reviews. Do the slices in order; after each, run its
acceptance measurement and write the numbers into the plan's Outcome.

## Setup for harness runs

- Private install copy: `robocopy C:\tmp\ksp-rss-copy C:\tmp\2367i-rss /E /MT:16 /R:1 /W:1` (PowerShell). Never write to `ksp-rss-copy`.
  Copy `C:\tmp\2365pd\Diana Mk_ 1.craft` into `C:\tmp\2367i-rss\Ships\VAB\`. Delete the copy at the end with
  `Remove-Item C:\tmp\2367i-rss -Recurse -Force` alone in its command.
- `GODOT_BIN=C:\Users\mariuse\Repos\godot-build\godot\bin\godot.windows.editor.double.x86_64.llvm.mono.exe`. Build `godot/Periapsis.Godot.csproj` first.
- Env: `PERIAPSIS_MODHOST_NATIVE=1` (mod runs only), `PERIAPSIS_QUALITY=0`, `PERIAPSIS_GAME_SETTINGS=<out>\gs\settings.cfg`.
- One launch at a time, fresh out folder `C:\tmp\2367i-out-N` with `saves`, `cs`, `gs` subfolders. Pass the arguments as **one string** so the
  craft path keeps its space (an argument array splits it and the run silently flies the probe fallback; check the log line
  `craft=...Diana Mk_ 1.craft`):

```
$a="--path C:\tmp\w2367-diag\godot --audio-driver Dummy --max-fps 30 --log-file $o\godot.log -- -harness launch -out $o -install C:\tmp\2367i-rss -craft `"C:\tmp\2367i-rss\Ships\VAB\Diana Mk_ 1.craft`" -mods $mods -saves $o\saves -content-settings $o\cs -game-settings $o\gs -harness-stall 600"
$p=Start-Process -PassThru -FilePath $env:GODOT_BIN -ArgumentList $a; $p.WaitForExit()
```

  `$mods` = contents of `C:\tmp\2365-mods-nodeferred.txt` (trimmed). Stock runs: no `-mods`, no `PERIAPSIS_MODHOST_NATIVE`.

## Slice A — `launch` presses until free, and records thrust

1. `godot/Scripts/Harness/Harness.cs:286-313`: after the first press, if `_session.IsClampHeld` is true at least 1.0 s after the last press and
   fewer than 3 extra presses were made, set `stage = true` again. Keep `PERIAPSIS_LAUNCH_STAGE_EVERY` working as before (it wins when set).
   Count all presses in a field and write it as `stagePresses` in the report (next to `stageStart`/`stage`).
2. In the half-second trace (`Harness.cs` ~555-580) add `thrustN` = `Round(_session.ThrustForceNewtons, 0)` and `clampHeld` = `_session.IsClampHeld`.
3. `sim/Presentation/SessionDiagnostics.cs:33`: rename the printed word `thrust=` to `spawnThrust=` (still before staging). Grep tests and harness
   code for a parser of that line and update it.
4. Acceptance: Diana with mods: `stagePresses` 2, `thrustN` > 0 from t = 1.5, `clampHeld` false from t = 2.5, altitude at 30 s > 1,000 m,
   `rejectedPhysicsSteps` 0. Kerbal X stock: `stagePresses` 1, altitude at 30 s within 10 % of 3,887 m. Two-Stage Lander stock: `stagePresses` 1,
   `thrustN` 53 to 65 kN after the press, altitude stays within 1 m.

## Slice B — `UnityEngine.HingeJoint`

1. `dotnet run --project docs/analysis-tools/modil -- --refs` over the realism set's DLLs (ROLib first) to list every `HingeJoint` member used
   (and `JointSpring`, `JointLimits`, `JointMotor` if referenced).
2. Add them to the PhysicsModule stub under `modhost/Stubs/` (find the folder that declares `UnityEngine.Joint`/`ConfigurableJoint`), inert,
   with the licence header if a new file. Add a ModHost.Native test that the type resolves from the stub assembly.
3. Acceptance: Diana run: no `HingeJoint` TypeLoad in `godot.log`, no `ModuleROTank.Update` in `modExceptions.top`; report the `Craft diag`
   dry mass (was 2,569 kg) and add an owner-test-list item `[Original + mods: realism set]` to read the Diana's dry mass in the VAB.
   If ROTank now stops at another missing member, add it (same method) and say so.

## Slice C — RealFuels `SetConfiguration` completes

1. `ModuleRCS.GetConsumedResources()` returning `List<PartResourceDefinition>` (from the module's propellants), `FloatCurve.delimiters` (type
   from `modil`), and find the null in `ModuleEngineConfigsBase.<SetupFX>b__66_0` with `modil` on that method.
2. Acceptance: no `ClearRCSPropellants`, `HermiteCurve.Load`, `SetupFX` in `modExceptions.top` of the Diana run.

## Slice D — Deferred

1. Stub `UnityEngine.ReflectionProbe` with the members `modil --refs` lists for `Deferred.dll` and RealHeat.
2. Make a TypeLoad thrown while starting a mod addon counted (as other addon exceptions are) instead of ending the run; find where the run dies
   in that run's `godot.log`.
3. Acceptance: `-mods` = the nodeferred list plus `Deferred`: exit 0, JSON written, Diana altitude at 30 s > 1,000 m;
   `RealHeatFromDllTests` with `PERIAPSIS_RSS_CORPUS` no longer fails on `ReflectionProbe`.

## Slice E — small members

1. `PhysicsGlobals.ThermalDataDisplay` (bool, false), `Component.GetComponents(Type)`, and the B9 colour names: read
   `B9PartSwitch.Utils.ColorParser.Parse` with `modil` to see how it looks a name up, then give `XKCDColors` every name it can ask for (the xkcd
   colour survey list; at least `Ocean`, `OliveDrab`, `MediumGrey`).
2. Acceptance: no `Could not value parse as color`, `ThermalDataDisplay` or `GetComponents` line in `godot.log` of the Diana run.

## Finish

- Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`; count three `Passed!` lines. ModHost.Native targeted tests.
- `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj`: report warnings (must be 0).
- Delete your install copy. Leave the worktree. Report per slice: numbers, run folders, files changed.
