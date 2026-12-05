# Plan 2173: every release is "-dirty", so the self-updater never offers an update

**Status:** implemented on branch `2173-clean-release-version` (not pushed).
**Fixes:** none in `known-bugs.md`; this is a new defect in plan 641 (version stamp) and plan 718 (updater, ADR-018).

## Problem (owner report, 2026-12-05)

1. Every published release shows its version as for example `2026.11.19.3 (2d25ef4-dirty)`, and the newest release (v2026.12.04.6) is dirty too.
2. `sim/Updates/UpdateVersion.cs` (line 68) refuses to offer an update to a `-dirty` build, so no released build is ever offered one: the updater is dead in
   practice.

Already ruled out by the owner: `.gitattributes` is `* text=auto eol=lf` with no CRLF or mixed files in the index; the main checkout shows nothing untracked
after the owner's own use.

## Cause (reproduced on a fresh copy, 2026-12-05)

`eng/BuildVersion.targets` runs `git status --porcelain` when the C# project compiles and sets `Dirty` when it prints anything (untracked files included).
The release export (`godot/build-export.ps1`/`.sh`: `godot --headless --path godot --export-release ...`) first lets the editor import the project into a fresh
`.godot/`, and only then builds the C# project. The import writes files into the source tree that the repository does not hold and does not ignore.

Reproduction: a fresh worktree of `origin/main`, `godot/.nuget-local` copied in, then the double-precision editor `--headless --import`:

| Step | `git status --porcelain --untracked-files=all` |
|---|---|
| fresh checkout + `.nuget-local` copy | empty |
| after `--import` | 397 entries (below) |
| after `dotnet build godot/Periapsis.Godot.csproj -c ExportRelease` | unchanged: the C# build adds nothing |

The 397 entries (the build's own csproj rewrite is a local artefact, see the next list):

- **393 untracked `godot/**/*.cs.uid`**: the editor writes a `.uid` beside every script it scans. The repository holds only 122 of the 511 scripts' `.uid` files
  (committed in plan 258 and a few since); every script without one gets it generated at import. This is the cause in CI.
- **3 untracked `.import` files**: `godot/AppIcon/periapsis.png.import`, `godot/AppIcon/periapsis.svg.import`, `godot/Data/Fonts/DroidSansFallback.woff2.import`.
  No `.import` file is tracked, and none is ignored (`godot/.gitignore` has only `.godot/`, `bin/`, `obj/`, `.nuget-packages/`, `.nuget-local/*.nupkg`).
- Local only, not the CI cause: my editor is `4.7.3-rc`, so it rewrote `godot/Periapsis.Godot.csproj` (SDK `4.7.2` to `4.7.3-rc`) and left
  `Periapsis.Godot.csproj.old`. CI builds the editor from tag `4.7.2-stable` (`GODOT_TAG` in `distributable-build.yml`), whose version equals the csproj's, so
  this does not happen there. A guard (below) would catch it if the two ever differ.

Why the owner's checkout shows nothing: the owner's runs go through the harness (no editor scan), and the main checkout holds none of these files. They appear
whenever the editor imports the project, which a fresh CI checkout always does.

The Linux and macOS script `godot/build-export.sh` runs the same `--export-release` of the same project, so it has the same cause; it has no status check either.
It writes nothing else into the repository (templates go to the editor's per-user folder, the output must be outside the repo).

**Not reproduced:** the real export. No double-precision Windows export template exists on this machine (`%APPDATA%\Godot\export_templates\4.7.2.stable.mono.double`
is absent), so the order import then build inside `--export-release` is taken from Godot's behaviour and from the 397-file result of the separate import,
not observed. The task doc's check (the guard step, run in CI) proves it on the real path.

## Fix

1. **Stop the import from changing the tree: commit what it generates.** Add the 393 missing `*.cs.uid` files and the 3 `.import` files (Godot's own guidance
   is to commit both; a `.uid` is what keeps a script's reference stable). After this an import on a clean checkout writes nothing new. Licence headers are not
   needed (no comment syntax, `AGENTS.md`).
2. **A guard so it cannot regress** (this is what keeps a future script without a `.uid` from silently bringing "-dirty" back): in `godot/build-export.ps1` and
   `.sh`, run `godot --headless --path godot --import` first, then fail the script with the `git status --porcelain --untracked-files=all` lines when anything is
   listed, then run the export. It checks after the import and before the compile, exactly where the version is taken. It is skipped when the folder is not a git
   work tree (a source archive builds as `dev` anyway). Outside CI, a developer who runs the script with an edited tree gets the same message, which is
   right: such a build is dirty.
3. **A cheap test that catches it before CI:** a Sim or Data test (or a `tools/` check run by the quick tier) that every `godot/**/*.cs` has a tracked
   `.cs.uid` beside it. A developer's editor writes the file; the test says "commit it".

Not proposed, and why:

- Forcing `Dirty=false` in CI hides the problem rather than fixing it (a build from a really modified tree would claim to be clean, which is what the rule
  exists to prevent), and would keep the 400 files out of the guard.
- Ignoring untracked files in the dirty rule (`--untracked-files=no`) would also work and is a fallback if the owner prefers not to commit generated files, but
  it makes a developer build with a new uncommitted source file read clean. Ignoring `*.uid`/`*.import` in `.gitignore` is wrong for `.uid` (Godot says to
  commit them) and would leave the rule untouched.
- The dirty rule for developer builds and `UpdateVersion` stay as they are.

## Verification (owner)

- After the fix is merged and a release is cut: the build's version (main menu corner, About, log first line) reads `2026.MM.DD.N (hash)` with no `-dirty`.
- An older release (any of the published `-dirty` ones cannot be offered anything, as they are dirty): install the new release first, then publish a later
  release; the new one is offered by the updater on start. Until a second clean release exists the offer cannot be seen on a real build; the `update`
  harness scenario (fake server, its own fake install) is the check before that, and `UpdateVersion` tests cover the rule.
- The CI log's new guard step prints "tree clean after import" before the export.

## Outcome (2026-12-05)

Implemented on branch `2173-clean-release-version` (not pushed). 393 `godot/**/*.cs.uid` and the 3 `.import` files committed (no personal paths in them: `res://`
paths and uids only); `build-export.ps1` and `.sh` import first and fail listing the `git status --porcelain --untracked-files=all` lines (PowerShell parse and
`bash -n` clean); `GodotScriptUidTests` (Data, quick tier) checks every tracked script has a tracked `.uid`. The csproj rewrite and `.old` file of a 4.7.3-rc editor
were reverted, not committed.

Checks: a second `--import` on the branch leaves only that local csproj rewrite (reverted), nothing else. Quick tier: Data 1398, Sim 6368, ModHost.Native 674 passed,
0 failed. `godot/Periapsis.Godot.csproj` `--no-incremental`: 0 warnings, 0 errors.

Not verified: the real export in CI (no export template here); the Linux and macOS script (not run on a machine). Check: run `distributable-build.yml` on a channel
and read the log for "tree clean after import" and a version without `-dirty`.
