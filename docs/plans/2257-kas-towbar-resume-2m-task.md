# 2257 task: a KAS tow bar at a 2.0 m port restores on resume

Plan: `docs/plans/2257-kas-towbar-resume-2m.md`. Branch `2257-kas-towbar-resume-2m` (worktree `C:/tmp/w2257-kas`).

## Steps done

1. `KasCableCheck.KasRefusalReasons`: the KAS check block of the strut refusal moved into an instance method, shared with the save and resume logs.
2. `KasCableCheck.SaveResume.cs`: `LogLinkEnds("save")` before the quicksave, `LogLinkEnds("resume")` after the restore. Each logs both ends (module transform, part and vessel places, up, forward) and the KAS checks of the source against the port.
3. Runs: 2.0 m save and resume (restored ends equal the save's; the refusal is the 1.995 m distance against the 0.78 to 1.68 m range); 1.2 m save and resume.
4. `DemoFreePlaySession.VesselLinks.cs`: `Link` (part ids, rest zero or less, rigid) sets the rest to `AnchoredDistance` (the two part anchors now). Rope unchanged.
5. Runs after the fix: 2.0 m (restores, rest 1.671 m), 1.2 m (restores, rest 1.085 m), orbit winch (restores, rest 4.190 m).
6. known-bugs: the 2.0 m sentence deleted from the KAS entry.

## Checks

- Quick tier: three `Passed!` lines (Data 1064, Sim 5471, ModHost 690 with 8 skipped), 0 failed.
- `godot/Periapsis.Godot.csproj`: builds, 0 warnings, 0 errors (`dotnet build`, after the fix).
- Install-backed `KasFromDllTests` against `C:/tmp/ksp-modtest-copy`: see the report.

## Harness commands

```
PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_KAS_SAVE=1 PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60 PERIAPSIS_KAS_STRUT_PORT=2.0 godot --path godot --max-fps 30 --audio-driver Dummy --log-file <out>/godot.log -- -harness kas-cable -mods KAS -install <ksp-modtest-copy> -out <out> -saves <out>-saves ...
PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_KAS_RESUME=1 (same strut variables) ... -resume-game sandbox -saves <copy of the save's saves folder>
Orbit: PERIAPSIS_KAS_ORBIT=1 with -site orbit, no strut variables.
```
