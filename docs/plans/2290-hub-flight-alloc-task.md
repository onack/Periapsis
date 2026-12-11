# Task: the hub's flight window, pad-click check and allocation by caller (plan 2290)

Context: `docs/plans/2284-boot-allocation-attribution.md` (the 11.1 GB hub window) and `docs/plans/2285-node-walk-alloc.md` (the mesh-list cache, and the failing hub scenario).

Steps done:

1. Pad-click check: reproduced the failure on `origin/main` (6 runs with the harness as it is, 1 pass). A probe at the click showed `AskAboutSiteVessel` (the site-vessel marker of plan 2127) taking the press, not the picker. Fix in the harness only (`UnderSiteMarker` in `HubCheck.cs`); 8 of 8 passes after it.
2. Attribution: window probe (main-thread allocation per frame, the frame's scopes when a frame allocated over 4 MB, the picker's and the mesh walk's allocation by caller). Temporary, kept as `C:\tmp\2290-probe.patch`, removed from the branch. Findings in the plan doc, section 2.
3. A/B: a no-cache build (the mesh-list cache disabled, temporary) was started twice and killed (no end in several minutes: each pick walked the site). Alternating window runs B1/H1/B2/H2/B3/H3 with the same probe on both builds (section 3 of the plan).

Not done: a product change. The walk path is already cached on `origin/main` (plan 2285); the window's remaining allocation is build and load work (plan doc, section 2 and open items).

Runs were launched one at a time, always with `--max-fps 30 --audio-driver Dummy --log-file <run>/godot.log`, fresh temp `-saves`, `-content-settings` and `-game-settings`, install `C:\tmp\ksp-modtest-copy`, never `-foreground`. Worktree `C:\tmp\w2290-hub` (branch `2290-hub-flight-alloc`); the baseline worktree `C:\tmp\w2290-base` (detached `origin/main`) was used for the baseline runs and is removed.

Checks: `godot/Periapsis.Godot.csproj` built with `--no-incremental`, 0 warnings, 0 errors. Quick tier (`Tier!=Install&Tier!=Slow`): ModHost.Native 706 passed (9 skipped), Data 1067 passed, Sim 5477 passed, 0 failed. Harness `-harness hub` with the fix: 8 of 8 passed (f1 to f7, ab-hub-1), plus ab-hub-2 and ab-hub-3 passed on the branch; baseline (no fix) failed in ab-base-1 to ab-base-3.

Cleanup: the temporary probe was removed from the branch (saved as `C:\tmp\2290-probe.patch`, the same diff as the baseline's `C:\tmp\2290-probe-base.patch`). The baseline worktree is removed. `C:\tmp\2285-runs` and `C:\tmp\2289-runs` are deleted. The branch's changes are uncommitted in `C:\tmp\w2290-hub` (branch `2290-hub-flight-alloc`); not committed or pushed.
