# 2255 task: the five full-suite failures

Brief for the plan `2255-full-suite-failures.md`. Worktree `C:/tmp/w2255-suite`, branch `2255-full-suite-failures`, from `origin/main` (11bf2274).

## Steps

1. Run each failing test alone, then its project in full, with `PERIAPSIS_MOD_CORPUS=C:/tmp/ksp-modtest-copy` (the shared read-only mod copy; nothing writes to it).
2. Find the cause, fix the cause (not the assertion). Record the evidence in the plan's Diagnosis.
3. Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` prints three `Passed!` lines (Data, Sim, ModHost).
4. No new build warnings (`dotnet build Periapsis.sln --no-incremental`, compare with main).
5. Commit on the branch only. No push. The worktree stays for the owner.

## Checks and results

| Check | Command | Result |
|-------|---------|--------|
| Kerbal 1 case: when it last could pass | `git log -S` on the test; the tilt trace (first 3 s after spawn, reference install set explicitly) at 7feecbdb, c33aa801 and main | Upright (0.00 deg) at 7feecbdb, c33aa801 and main with the install root set. Not a regression. The failure was the test not passing the install root to its session: the default run topples to 88 deg, with the root it stands. |
| Kerbal 1 case, alone | `dotnet test tests/Periapsis.Sim.Tests --filter "FullyQualifiedName~LandedHold096Tests"` | 11 of 11 passed (install root passed to the session; no settle wait; `Kerbal 1` kept) |
| LandedHold class | `dotnet test tests/Periapsis.Sim.Tests --filter "FullyQualifiedName~LandedHold096Tests\|FullyQualifiedName~LargeCraft391Tests"` | 21 of 21 passed (after the fixes) |
| LargeCraft391 in the full Sim project | `dotnet test tests/Periapsis.Sim.Tests` (full, no tier filter) | run 2 (before the thread fix): 1 failed (`Mark` on a pool worker, `Expected 0, Actual 363571025506`). Re-run: see below |
| Three ModHost failures alone | `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "FullyQualifiedName~StandInGetTypesTests.Every_loaded\|FullyQualifiedName~PlanetPackTests"` | 14 of 14 passed (after the fixes; 13 PlanetPack + 1 StandIn) |
| ModHost in the full project | `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj` | run before the fixes: 3 failed (the StandIn and both PlanetPack, as reported). Re-run on the shared mod copy: 999 total, 312 failed, every one "the mod corpus was changed during this run (plan 1659)": the mods wrote new logs into `C:\tmp\ksp-modtest-copy` during the run (not a product failure). Not re-run after this, per the owner's instruction; the 06:00 run and CI cover it. Quick-tier ModHost is green (698 of 698). |
| Full Sim project after the fixes | `dotnet test tests/Periapsis.Sim.Tests` | 6288 total: 6282 passed, 6 skipped, 0 failed (3 min 43 s) |
| Quick tier, three `Passed!` | `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` | three `Passed!` lines: Data 1064 of 1064, Sim 5471 of 5471, ModHost 698 of 698, 0 failed. (The first run printed two lines because the Data test project had never been restored in this worktree; `dotnet restore` fixed it.) |
| Build warnings | `dotnet build Periapsis.sln --no-incremental` | 0 warnings, 0 errors |

Earlier full runs, for the record: the Sim project run with `Tier!=Slow` and the Kerbal 1 case (before its removal) had 1 failure (`Kerbal 1`), and the full Sim run after the Kerbal 1 removal had 6204 passed, 6 skipped, 0 failed, with LargeCraft391 passing (its failure is intermittent, it depends on the thread pool).

## Open items

None expected. If a run shows a new failure, record it here and in the plan's Outcome before committing.
