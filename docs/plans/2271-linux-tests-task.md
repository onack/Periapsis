# 2271 task

1. `sim/Save/SavePointNames.cs`: the Windows invalid-name set written out (`"<>|:*?`), not `Path.GetInvalidFileNameChars()`.
2. `data/Texture/TextureResolver.cs`: match stem and extension ignoring case, exact name first, in `FallbackExtensions` order, ordinal listing; `ListCandidateExtensions` the same.
3. `modhost/Tests/ModLoadBarrierTests.cs`: the control forced (a `yield` inside the enumeration, the change between two steps); no thread, no timing.
4. `tests/Periapsis.Sim.Tests/PartGeometryCollision114Tests.cs`: assert the push, not the part named (the tie is platform rounding).
5. `modhost/Tests/GameSettingsValuesTests.cs`: `[InstallSettingsFact]` skips without an install or without `settings.cfg`.
6. `.github/workflows/tests.yml`: test jobs on `ubuntu-latest`. `AGENTS.md`: the line that named `windows-latest`. `known-bugs.md`: the Linux entry deleted.
Acceptance: quick tier three `Passed!` lines; godot build 0 warnings; `gh workflow run tests.yml --ref 2271-linux-tests` green on ubuntu-latest with the counts in the plan's Outcome.
