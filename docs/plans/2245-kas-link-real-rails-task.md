# 2245 task: a linked KAS pair in orbit through a rails trip

Companion to `2245-kas-link-real-rails.md` (read it for the measurements and the cause).

## Steps (done)

1. Worktree `C:/tmp/w2245-kas` on branch `2245-kas-link-real-rails` from `origin/main`; `godot/.nuget-local` copied in.
2. Harness: `-harness kas-cable` with `PERIAPSIS_KAS_ORBIT=1` (and `PERIAPSIS_KAS_ROUNDTRIP=1`), `-site orbit`, `-mods KAS`, the mod copy
   `C:/tmp/ksp-modtest-copy`. The controlled craft is written by `KasCableCheck.WriteOrbitWinchCraft`; the port is added by `AddOrbitPort`.
3. Link at 6 s; round trip to rails and back; drift to 12 m; log every 0.5 s (`kas-drift`).
4. Provider: pack-change counters and `PackChangeLog`; `ReportAgain` for a change with no parts; unit test added.
5. `docs/plans/known-bugs.md`: the KAS entry's solved sentence deleted; the three open findings written.

## Checks

- `PackStateTests`: 6 pass.
- `godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.
- Quick tier on the solution: the caller's report.

## Not in this task

- Sim neighbour physics (why the orbit pair does not pull). Open in known-bugs.
- The save-and-resume case (not cheap).
- A strut in orbit (needs a non-along-track port placement).
