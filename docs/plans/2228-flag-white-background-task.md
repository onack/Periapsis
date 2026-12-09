# 2228 task: the agency flag's white background on a craft

- [x] Find the cause: `FlagLibrary.DecalTexture` flattens the picture over white (`OverWhite`, plan 388); the decal material is not cut out.
- [x] Measure the install's flags for see-through pixels (`C:/tmp/ksp-modtest-copy/GameData/Squad/Flags`).
- [x] `DecalTexture` keeps alpha; `WhiteDecalTexture` for the planted flag and the pole; decals cut out (`AlphaScissor`).
- [x] Callers: planted flag and pole `overWhite: true`; craft decals default.
- [x] Harness `EvaCheck` expects `WhiteDecalTexture` for the planted flag; `EditorCheck.Flags` checks the alpha numbers.
- [x] Delete the known-bugs entry.
- [x] `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- [x] Quick tier: Data 1399, Sim 6384 (1 skipped), ModHost.Native 679 (8 skipped), 0 failed.
- [x] `-harness flags`: the alpha checks pass; one unrelated count check fails (the shared copy has mod flags). Picture checked.
- [ ] Commit on `2228-flag-white-background` (not pushed, not merged).
