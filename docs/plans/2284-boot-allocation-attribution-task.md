# Plan 2284 task: boot allocation attribution (delegation record)

**Branch:** `2284-boot-alloc-attribution` (from `origin/main` e3ee628d), worktree `C:\tmp\w2284-attr`. Not pushed.
**Plan:** `docs/plans/2284-boot-allocation-attribution.md` (the attribution table, the scenario comparison, the open items).

## Done

- Scenario comparison: `-harness boot` with 58 mods (plan 2269's set) and `-harness hub` with no mods (plan 2282's set). The
  disagreement is explained in the plan doc: plan 2282 read the second hub entry (after a flight) as the boot, and its runs had no
  mods enabled.
- Temporary probe (removed): `GC.GetAllocatedBytesForCurrentThread` laps at the boot's own steps and at the load-step points,
  inclusive site counters on the main and worker threads, and an `EventListener` on the runtime's allocation ticks for main-thread
  types. Kept as a patch record at `C:\tmp\2284-probe.patch`, outside the repository.
- Runs (in `C:\tmp\2284-runs`): boot-3 to boot-6 (boot, 58 mods), hub-1 (hub, no mods). boot-1 and boot-2 failed at launch and are
  not used. Private install copy `C:\tmp\2284-modcopy` (robocopy of the shared read-only copy), deleted at the end.
- No product change. No cut, so no A/B runs were needed.

## Overlaps

The install-tier test run (`C:\tmp\wfull-20261211-0745`, from 07:45) was active during the runs: dozens of dotnet test hosts.
Allocation counts are not affected by machine load; GC pauses and times are. Plan 2283's runs were not checked.

## Checks

- Quick tier and godot build: see the report below (run on the clean tree after the probe was removed).
