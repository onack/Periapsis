# Plan 2265 task: install-free tests on GitHub Actions

Companion to `2265-github-actions-tests.md`. The brief for the work, and what is checked for each step.

## Steps

1. **Workflow.** `.github/workflows/tests.yml`: `build` job (ubuntu-latest, `dotnet build Periapsis.sln`), then one job per test project in a matrix (`Periapsis.Data.Tests`, `Periapsis.Sim.Tests`, `Periapsis.ModHost.Native.Tests`) on `windows-latest`, each `dotnet test --no-build --filter "Tier!=Install"` with a `.trx` artifact. `concurrency` cancels the older run of the same ref. Triggers: push to `main`, pull requests, `workflow_dispatch`, plus a branch push trigger for verification (removed in the final commit).
   Check: the YAML parses and the run starts; each job's `Passed!` line reads in the log (`gh run view <id> --log`).
2. **Runner.** Run on ubuntu-latest first. It fails five tests (see known-bugs P2 "Linux: five install-free tests fail"). Switch the test jobs to windows-latest, which passes. Record both run ids in the plan.
   Check: run 48628542016 (ubuntu, failures listed) and run 48629657247 (windows, green).
3. **Local quick tier.** `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` once in the worktree.
   Check: three `Passed!` lines, exit 0.
4. **Docs.** `AGENTS.md` "Build & test" and Workflow notes; `docs/plans/orchestrator-guide.md` full-suite bullet and night rule (the Install-tier check at 06:00 by a scheduled task, done by 07:00); `docs/plans/known-bugs.md` P2 entry for the Linux failures (open problems only, per that file's rules).
   Check: the Install-tier command reads `--filter "Tier=Install"` everywhere; no mention of the full suite on this machine remains where the guide says it runs.
5. **Plan doc** `docs/plans/2265-github-actions-tests.md` (this plan) and this task doc.
6. **Commit** on `2265-github-actions-tests` (not main; not pushed to main). Final commit removes the branch trigger.
7. **Clean up.** Delete the remote branch `2265-github-actions-tests` after the run is verified (it is ours). Remove the worktree `C:\tmp\w2265-ci` with `git worktree remove --force`, then delete the folder if it stays.

## Out of scope

- Fixing the five Linux failures (known-bugs P2; separate plans).
- Building or testing the Godot head in CI (needs `godot/.nuget-local`).
- The 06:00 scheduled task (owner or orchestrator).
- Install-backed tests in CI (no install on runners; never upload game content).
