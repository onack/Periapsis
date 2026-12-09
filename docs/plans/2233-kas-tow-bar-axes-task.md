# 2233 task: the tow bar link in the head harness

Plan: `docs/plans/2233-kas-tow-bar-axes.md`. Branch `2233-kas-tow-bar-axes`, worktree `C:\tmp\w2233`.

## Steps (done)

1. Compared the native test's sim-side geometry with the head's stand-in (the bar's and port's transforms, the pad radial, the sim's
   attitude) with temporary DIAG lines. Removed again.
2. Found the sim's pad craft tipping under attitude dynamics before the head's sweep began (dot 0.222 at about 2.5 s; dot 0.998 at 0.8 s).
3. Moved the port's addition to `TowBarPortAddSeconds = 0.2` in `godot/Scripts/Harness/Flight/KasCableCheck.cs`. The sweep's gate follows it.
4. Ran `-harness kas-cable` with the strut: bearing 0 accepted, strut HOLDS (apart 0.944 m, rest 1.266 m).
5. Updated `docs/plans/known-bugs.md` (the KAS entry's tow bar sentence) and `docs/plans/owner-test-list.md` (the tow bar question).

## Checks (to run before commit)

- `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: two `Passed!` lines (Data and Sim).
- `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj` with 0 warnings.
- Harness run `kas-cable` (above) as the acceptance check.

## Not in scope

- KIS (plan 2232, another agent). Product code outside the harness.
- The sim's pad-craft tipping itself (a physics question for the owner, `owner-test-list.md`).
