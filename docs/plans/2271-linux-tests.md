# Plan 2271: the Linux test failures fixed, the test jobs on ubuntu-latest

**Status:** branch `2271-linux-tests` (from `origin/main` dd2e357b). Fixes done, quick tier green on Windows, Godot 0 warnings. The GitHub run on the branch is recorded below.

## Problem

Plan 2265 put the install-free tests on GitHub Actions and ran them on `windows-latest`, because four tests failed on `ubuntu-latest` (run 48628542016). ADR-015 says Linux is supported, so those are defects. The known-bugs entry said "five" tests; the table in plan 2265 shows four (Data 1, ModHost.Native 1, Sim 2). A fifth item, `GameSettingsValuesTests`, failed on a machine with an install that has no `settings.cfg`, and it asserted instead of reporting Skipped.

## Causes and fixes

1. **`NamedSave532Tests.Sanitize_gives_a_safe_file_name`.** `sim/Save/SavePointNames.cs` used `Path.GetInvalidFileNameChars()`, which is the set of the running OS, so "mun: orbit?" kept `:` and `?` on Linux. Fix: the Windows set written out (`"<>|:*?`, plus `/`, `\` and the control characters), so a save name means the same file on every platform.

2. **`ModAssets629Tests` texture resolver.** `data/Texture/TextureResolver.cs` probed `stem + ".dds"` exactly. On Linux `shared.DDS` is not `shared.dds`, so the probe fell through to `shared.png`. The Windows file system matches case-insensitively. Fix: after the exact name, the directory listing is matched by stem and extension ignoring case, in the extension order `.dds .png .tga .mbm`, with an ordinal sort so a pick never depends on the enumeration order. `ListCandidateExtensions` uses the same match.

3. **`ModLoadBarrierTests.Without_the_barrier...`.** The control relied on a real thread overlapping a writer for 5 runs (0 reproductions on the 2-core runner). It is now forced: the reader's enumeration stays open across a step (a `yield` inside the `foreach`), and the list is changed between two steps on the main thread. The race is then certain on every run and involves no timing. The barrier tests are unchanged; they assert that a held reader throws nothing, which the hold guarantees.

4. **`PartGeometryCollision114Tests.Session_non_port_part_of_the_other_vessel...`.** The test asserted that the reported contact is not a docking port. Every part of the test craft is 1.25 m wide, so several part pairs overlap by the same 0.25 m across the stack (pod with pod, tank with a docking port). A probe on Windows showed the reported pair is a pod pair at 0.2500000021 m; the pair that wins is decided by the last bits of the rounding, which differ between platforms. Every pair that ties has its normal across the stack, so the push is identical whichever pair is reported. The test now asserts the push (depth above 0.1 m, separation above 1.05 m) and says why it does not name the part. Not done: a tie-break inside `VesselPartCollision.DeepestContact` was tried and rejected; it picked the docking port, and it would change the physics response for no gain.

5. **`GameSettingsValuesTests.Every_numeric_or_flag_field...`.** It returned early without an install root and asserted `NotNull` when the file was missing. It is now `[InstallSettingsFact]` (in the same file): the skip is decided at discovery, as in `InstallTier` (xunit 2.9.3 has no `Assert.Skip`). Without `PERIAPSIS_KSP_INSTALL`, or with an install that has no `settings.cfg`, it reports Skipped.

## CI

`.github/workflows/tests.yml`: the three test jobs run on `ubuntu-latest` (the build job already did). `AGENTS.md` "Build & test" no longer says `windows-latest`.

## Checks

- Quick tier on Windows, `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1064 passed, ModHost.Native 690 passed and 9 skipped (the GameSettings skip), Sim 5471 passed. Three `Passed!` lines.
- `ModLoadBarrierTests` including the Slow tier: 11 passed in the ModHost.Native run with `GameSettingsValuesTests`.
- `GameSettingsValuesTests` with `PERIAPSIS_KSP_INSTALL` set to the local install: skipped, because that install has no `settings.cfg`.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (`godot/.nuget-local` copied from the main checkout).
- GitHub run on the branch: recorded in the Outcome below.

## Outcome

GitHub run [48648727879](https://github.com/onack/Periapsis/actions/runs/48648727879) on `ubuntu-latest` (image ubuntu-26.04), branch `2271-linux-tests`, started by `workflow_dispatch` (no temporary trigger was needed): every job green.

| Job | Passed | Failed | Skipped | Total |
|---|---|---|---|---|
| Build solution | build succeeded | 0 | | |
| Test Periapsis.Data.Tests | 1135 | 0 | 3 | 1138 |
| Test Periapsis.ModHost.Native.Tests | 692 | 0 | 9 | 701 |
| Test Periapsis.Sim.Tests | 5521 | 0 | 20 | 5541 |

The skips are the install-backed tests (no install on the runner) plus, in ModHost.Native, `GameSettingsValuesTests` (no `settings.cfg`). The branch's remote copy is deleted after the run; the commit stays local.

## Open

- The Install tier does not run on the runner (no install there); the orchestrator runs it locally, as before.
- The `GameSettings` value comparison (the branch where `settings.cfg` exists) was not run here: the reference install has no `settings.cfg`. It runs on a machine that has one.
- `docs/plans/2265-github-actions-tests.md` keeps its `windows-latest` history; that plan's text is not edited.
