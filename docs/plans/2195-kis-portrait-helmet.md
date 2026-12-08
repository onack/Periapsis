# Plan 2195: the KIS portrait's figure follows Remove Helmet

**Status:** implemented on branch `2195-kis-portrait-helmet` (from `origin/main`), committed, not pushed.

## Problem

Plan 2190 gave the stand-in kerbal part the person's figure (its meshes and skin texture), so KIS's portrait camera draws the kerbal. The figure's helmet and visor were drawn whatever the person's helmet state: KIS's "Remove Helmet" button (`KerbalEVA.ToggleHelmetAndNeckRing`) and the sim's helmet value hid only the stand-in's own helmet object (`helmetTransform`, `PeriapsisSetHelmet`). The portrait therefore showed a helmet on a kerbal with the helmet off.

## Change

- **One visibility rule for the helmet pieces.** `CrewFigureVisibility.IsHelmetPiece(path)` (`data/Scene/CrewFigureVisibility.cs`) is the `helmet01/helmet` and `helmet01/visor` test. The head's `CrewFigureActor` uses it in place of its own inline check (same rule, same behaviour); the mod host's figure uses it too.
- **The figure's helmet pieces are remembered.** `NativeModuleProvider.KerbalFigure.cs`: `BuildFigureNode` collects the drawn helmet and visor objects of a figure; `EnsureKerbalFigure` stores them per figure object in a `ConditionalWeakTable`, so a step reads them back without searching the tree.
- **The figure follows the stand-in's helmet.** `ApplyKerbalFigureHelmet(part, on)` sets those objects active or not. `ApplyEvaState` (`NativeModuleProvider.KisFlight.cs`) calls it every step with the state of the stand-in's `KerbalEVA` (`PeriapsisHelmetOn`, the value the helmet button reads), or the sim's `Helmet` when the part has no module. The stand-in's own helmet object and the figure thus switch with the same state, including a mod's toggle that is still pending the flight's answer.
- The step cost is two state reads for each helmet piece (no tree walk), and only a changed piece is written.

## Tests

- `modhost/Tests/KerbalFigureStandInTests.cs`, new `The_figures_helmet_and_visor_follow_the_persons_helmet` (`KisCorpusFact`, `PERIAPSIS_MOD_CORPUS=C:/Users/mariuse/Repos/KSP/KSP-modtest`): after the figure has been read, with the helmet off the helmet and visor mesh renderers are inactive in hierarchy; on, they are active; off again, inactive.
- Targeted with the corpus: `KerbalFigureStandInTests`, `KerbalHelmetStandInTests`, `KisInventoryFromDllTests`, `KerbalStandInTests`: 33 passed, 0 skipped.
- Quick tier (`dotnet test Periapsis.sln --no-build --filter "Tier!=Install&Tier!=Slow"`): three `Passed!` lines: `Periapsis.ModHost.Native.Tests` 679 passed (8 skipped, install-backed), `Periapsis.Data.Tests` 1399 passed, `Periapsis.Sim.Tests` 6383 passed (1 skipped).
- `--no-incremental` builds: `Periapsis.sln` and `godot/Periapsis.Godot.csproj`, 0 warnings, 0 errors.

## Outcome

- Done: the figure's helmet and visor follow the person's helmet, with the same rule the head uses.
- Not checked here: a picture of the figure with the helmet off through KIS's portrait camera (the same open check as plan 2190's window picture). The head's helmet behaviour is unchanged in code, but the Godot head was not run in a harness for this plan.

## Fixes

`known-bugs.md`: the entry "the person's portrait in the inventory window (plan 2128, narrowed by plan 2190)" loses its helmet item (the figure's helmet did not follow Remove Helmet); it is now narrowed by plans 2190 and 2195.
