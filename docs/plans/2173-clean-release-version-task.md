# Plan 2173 task: a release build is not "-dirty"

Branch `2173-clean-release-version`, worktree `C:\tmp\w2173-clean-version`. Read `2173-clean-release-version.md` first.

## Steps

1. In a fresh worktree of `origin/main` with `godot/.nuget-local` copied in, run the double-precision editor `--headless --audio-driver Dummy --path godot --import`
   (the editor must be the 4.7.2 build that matches the csproj's SDK version, or it rewrites the csproj and leaves `Periapsis.Godot.csproj.old`; restore those
   two if it does). Copy the generated `*.cs.uid` (393 on 2026-12-05) and the three `.import` files (`godot/AppIcon/periapsis.png`, `periapsis.svg`,
   `godot/Data/Fonts/DroidSansFallback.woff2`) into the working branch and `git add` them. Do not add `.godot/`, `.old` files or anything else.
2. Run the import again on the branch: `git status --porcelain --untracked-files=all` must print nothing.
3. `godot/build-export.ps1` and `godot/build-export.sh`: before the `--export-release` call, run the editor with `--headless --path <project> --import`,
   then, if `git -C <repo> rev-parse --is-inside-work-tree` succeeds, fail with the `git status --porcelain --untracked-files=all` lines (and a one-line hint:
   commit the generated `.uid`/`.import` files) when it prints anything. Print "tree clean after import" otherwise. Keep the `.ps1` and `.sh` in step (ADR-015).
4. A test that every tracked `godot/**/*.cs` has a tracked `<file>.cs.uid`: in the existing test class of the nearest topic (no new plan-numbered file), install-free,
   under 200 ms, reading the file list from the repo folder found by walking up (skip when there is no `.git`, as a source archive). Licence header on any new `.cs`.
5. Add a line to `godot/README.md` (export section) and to the `AGENTS.md` Godot notes: a new script comes with its `.uid` (the editor writes it); the export refuses a
   tree the import changes.
6. `docs/00-project-plan.md`: record the item. Do not edit `known-bugs.md` (no entry).

## Checks

- The quick tier plus the new test; `dotnet build Periapsis.sln` and `godot/Periapsis.Godot.csproj` with `--no-incremental`, 0 warnings.
- Negative control: delete one `.cs.uid` on a scratch worktree, run the import, and see the test fail and the guard print that file.
- Run the changed script's guard on Windows through `build-export.ps1` if a double-precision export template is present; otherwise the CI run proves the export
  path. Say which was done. The `.sh` is not exercised on this machine (say so, as its header already does).
- After merge: a `workflow_dispatch` build of `distributable-build.yml` on a channel (not a stable release) and read its log for the guard line and the
  version without `-dirty` before the owner cuts a real release.

## Out of scope

The dirty rule in `eng/BuildVersion.targets`, `UpdateVersion` and the updater are not changed.
