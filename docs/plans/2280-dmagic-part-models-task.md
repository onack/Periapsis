# Task 2280: DMagic part models

Implement `2280-dmagic-part-models.md`: a part's model block is the first `MODEL` whose file exists when the first one's file is missing.

Changed:
- `data/Parts/PartModelPathResolver.cs`: `ModelBlocks`, `PrimaryModelIndex`, `PrimaryBlockReference`, `ModelFileExists`; `Resolve` uses the primary block.
- `data/Parts/PartModelBlocks.cs`: `Extras` skips the primary block (was: skips the first); `FirstPlacement` reads the primary block.
- `data/Parts/PartTextureMap.cs`: `Read` reads the primary block's texture lines.
- `tests/Periapsis.Data.Tests/PartModelPathResolverTests.cs`: three tests (missing first, none present, present first).
- `docs/plans/known-bugs.md`: the DMagic entry deleted (solved). `docs/00-project-plan.md`: one line.

Checks:
- Harness: `-harness editor-part-mods -mods DMagicOrbitalScience -mods-shots <the 13>` (the `-mods` argument is needed: without it the
  DMagic definitions are not in the catalogue). Before 0 of 13 drawn, after 13 of 13.
- Quick tier (`--filter "Tier!=Install&Tier!=Slow"`): Data 1067 passed, ModHost.Native 692 passed (9 skipped), Sim 5475 passed; 0 failed.
- Install-backed neighbours (`PERIAPSIS_KSP_INSTALL` = the reference install; filter on PartModel, PartTexture, MultiBlock, ModelBlock,
  ModPartModel, ModAssets, ModAlbedo, Shroud, Fairing, Ladder, PartColliderDraw, FlagDecal, InternalFrame, WheelDamage): 75 passed, 0 skipped.
- Godot build (`dotnet build godot/Periapsis.Godot.csproj --no-incremental`): 0 warnings, 0 errors.

Not done: the flight harness for these parts; the full Install tier (the orchestrator runs it per batch).
