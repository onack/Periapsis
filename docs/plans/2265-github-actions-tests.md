# Plan 2265: the install-free tests on GitHub Actions

**Status:** branch `2265-github-actions-tests` (from `origin/main` 4a7f610a). Workflow and docs are done and the run on the branch is green. The remote branch is deleted after verification; the commit stays on the local branch, ready for review. Open: the five Linux-only failures (known-bugs P2).

## Problem

The full suite (about 20 minutes with the install set) ran only on the owner's machine, and most of it needs no install. Install-free tests were only checked by hand and by the orchestrator, so a push could land without a test run. The owner asked (2026-12-10) to move the install-free tests to GitHub Actions, which are free on standard runners for this public repository.

## What was built

`.github/workflows/tests.yml`:

- Triggers: push to `main`, every pull request, and `workflow_dispatch`. A newer run of the same ref cancels the older one (`concurrency`).
- Job `build`: `dotnet build Periapsis.sln` on `ubuntu-latest` (the solution, Headless, Validate and the modhost stubs). It is also the cross-platform compile check.
- Jobs `Test <project>`, in parallel after `build`, one per test project: `Periapsis.Data.Tests`, `Periapsis.Sim.Tests`, `Periapsis.ModHost.Native.Tests`. Each runs `dotnet test <project> --no-build --filter "Tier!=Install"` (Slow included) and uploads its `.trx` as `test-results-<project>`.
- SDK from `global.json` (`10.0.204`, `latestFeature`) through `setup-dotnet`'s `global-json-file`. Action pins are the ones `distributable-build.yml` already uses.
- No game content is uploaded or downloaded. Install-backed tests report Skipped (no install on the runner).
- Godot is not built: it is not in `Periapsis.sln`, and its double-precision packages live in `godot/.nuget-local`, so it stays a local build.

## Runner choice: windows-latest, not ubuntu-latest

The owner's rule was ubuntu-latest if the tests pass there, otherwise windows-latest. They do not pass on Linux:

| Run | Build | Data | ModHost.Native | Sim |
|---|---|---|---|---|
| [48628542016](https://github.com/onack/Periapsis/actions/runs/48628542016), `ubuntu-latest` | success | 1 failed, 1134 passed, 3 skipped (1138) | 1 failed, 692 passed, 8 skipped (701) | 2 failed, 5519 passed, 20 skipped (5541) |
| [48629657247](https://github.com/onack/Periapsis/actions/runs/48629657247), `windows-latest` | success | 0 failed, 1135 passed, 3 skipped (1138) | 0 failed, 693 passed, 8 skipped (701) | 0 failed, 5521 passed, 20 skipped (5541) |

So the jobs run on `windows-latest`. The solution still builds on Linux (the build job). ADR-015 says Linux is supported, so the five Linux failures are real defects, recorded as a P2 entry in `known-bugs.md` (the cause of each is written there; two are confirmed by code reading only). Switch the test jobs back to `ubuntu-latest` when they pass there.

## Timings (windows-latest run, wall clock)

- Build solution (ubuntu-latest): 1 min 31 s.
- Test Data: 1 min 36 s. Test ModHost.Native: 1 min 30 s. Test Sim: 3 min 08 s. The three run in parallel.
- Whole run: about 4 min 45 s from push to the last job.

## Local check

`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` on the worktree before the first push: three `Passed!` lines (Data 1064, ModHost.Native 690 with 8 skipped, Sim 5471), exit 0.

## Docs

- `AGENTS.md` "Build & test": the install-free suite runs on GitHub per push; locally the quick tier plus `--filter "Tier=Install"` is the full check. Workflow notes: the orchestrator runs the Install tier on the merged result.
- `docs/plans/orchestrator-guide.md`: the full-suite bullet and the night rule. The install-backed check runs at 06:00 by a scheduled task, so it is done by 07:00 (owner's change, 2026-12-10, after the first draft).

## Open

- The five Linux-only failures (known-bugs P2): save-name sanitising by OS, unordered texture resolver, the ModLoadBarrier timing control, PartGeometryCollision114.
- The 06:00 scheduled task for the Install tier is set up by the owner or the orchestrator; this plan does not create it.
- The workflow runs on pushes to `main` once merged; the branch trigger used for verification is removed in the final commit.
