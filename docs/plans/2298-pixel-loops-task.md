# Plan 2298 task: the stub's texture pixel loops (record)

Companion to `2298-pixel-loops.md`. Branch `2298-pixel-loops` (worktree `C:/tmp/w2298-px`, from `origin/main` 77159695; the local `main` was
behind it). The baseline is a detached worktree of the same commit (`C:/tmp/w2298-base`, built, no change). Private mod copy
`C:/tmp/2298-modcopy` (robocopy from PowerShell of `C:/tmp/ksp-modtest-copy`), run folders `C:/tmp/2298-runs/` (B1 to B3, X1 to X3), build logs
`C:/tmp/2298-logs/`.

## Steps taken

1. Read `AGENTS.md`, plan 2297 and plan 2295 from `origin/main` (the two plan files are not in the local `main`'s checkout; `git show origin/main:...`).
2. Read the stub: `Texture2D.Materialise` (per-pixel `new Color32`), `Texture2D.GetPixels32` (`Clone()`, which calls `Materialise` through the
   `_pixels` getter on a texture's first read). `BundleTextures` format 3 (plan 2291) gave the block pattern and its thresholds.
3. `Rendering.cs`: `CopyRgbaToColours` (span copy, layout guard, blocks), `CopyColours` (`Array.Copy`, blocks), `GetPixels32` on `CopyColours`.
   Usings added: `System.Runtime.CompilerServices`, `System.Runtime.InteropServices`, `System.Threading.Tasks`.
4. `modhost/Tests/TexturePixelCopyTests.cs`: the per-pixel rule as the reference. First run: 27 passed.
5. Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines (Data 1,067; ModHost.Native 750 with 9 skipped; Sim 5,484).
6. `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the branch and the baseline: 0 warnings, 0 errors.
7. Known-bugs: the cold-start entry's open sentence on the two stub loops deleted (the rest of the entry kept; the plan's `**Fixes:**` line names it).
8. Harness: six `-harness loading -loading-menu-wait 10` runs, alternating B1, X1, B2, X2, B3, X3, one launch at a time, no frame cap. Each run
   a fresh `saves`, `content-settings.json` and `game-settings.json` in its own folder, `--log-file` in the run folder. Numbers in the plan.

## Command shape (one run)

`C:\Users\mariuse\Repos\godot-build\godot\bin\godot.windows.editor.double.x86_64.llvm.mono.console.exe --path <worktree>\godot --audio-driver Dummy
--log-file <run>\godot.log -- -harness loading -loading-menu-wait 10 -install C:/tmp/2298-modcopy -mods <59 folders from C:\tmp\2274-mods59.txt>
-saves <run>\saves -content-settings <run>\content-settings.json -game-settings <run>\game-settings.json -out <run>`, with
`PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MENU_SCENE=on`, `PERIAPSIS_QUALITY=0`, `PERIAPSIS_MOD_START_UNITS=1`. Launched from PowerShell in the
background, never `-foreground`. The worktree (`<worktree>`) is `C:\tmp\w2298-base` for the B runs and `C:\tmp\w2298-px` for the X runs.

## Not done

- A separate timing of the block copies against one `Array.Copy` for a large image (the harness number includes them with everything else).
- A load-time comparison beyond six runs: the `Starting Loading harness` step varies by 30 s between runs of one build here, so it does not show
  this change.
- The owner's own Godot editor was not attached to or touched; no process was stopped other than the harness launches this agent started.
