# 2268 task: main-menu loading spinner, three fixes

Plan: `2268-menu-spinner-fixes.md` (the owner's three points, the changes, the pictures).

## Steps taken

1. Worktree `C:/tmp/w2268-spin` on `2268-menu-spinner-fixes` from `origin/main`; `godot/.nuget-local` copied in.
2. Before run on the unchanged code: `C:/tmp/w2268-run/before/` (spinner about 20 px, the line reads "(0 s)", and the line is cleared
   when the career words are in, while the spinner stays on until the background reads end, 6.2 s).
3. Spinner size: `UiTheme.FontValue * 2.5` (65 px at scale 1), dots a fifth of it, caption `FontBody`.
4. One predicate for the line and the spinner in `StartMenu._Process`; `SetData` no longer clears the line; the line is cleared only
   while it still reads the loading line (an error shown meanwhile stays).
5. Counter removed: `#PERI_menu_reading_data_x` is now `#PERI_menu_reading_data` in all seven `data/Strings` files, counter taken out of
   each translation (CRLF not used by these files; LF kept).
6. Check `MenuSpinnerCheck`: records the line's changes, fails on the line going before the spinner (either way), on a digit in the
   line or the caption, on the line still there when gone, and on the line never shown.
7. No new script, so no `.cs.uid` to commit. `BootFlow.cs` and `MenuScene.cs` needed no change.

## Build

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: Build succeeded, 0 warnings, 0 errors.

## Harness runs

Stock install (`C:/Users/mariuse/Repos/KSP/Kerbal Space Program`), `PERIAPSIS_LOADING=on`, `--audio-driver Dummy --max-fps 30
--resolution 1920x1080 --log-file <out>/godot.log`, fresh temp `-saves`, `-content-settings`, `-game-settings`, never `-foreground`.

| Run | Spinner shown | Spinner gone | Line on / off | Counter | Result |
|---|---|---|---|---|---|
| before (`aa2fa1a5`) | 0.68 s | 6.18 s | not recorded by the old check; the code clears the line in `SetData`, before the spinner goes | "(0 s)" | passed (old check) |
| after | 0.67 s | 4.84 s | 0.67 s / 4.77 s, same frames as the spinner; `loadingLineOffWhileSpinning` 0, `spinnerOffWhileLine` 0 | none | passed |

The before run passed the old check, which did not look at the line. The line-goes-first behaviour is read from the code (`SetData` cleared the
line while `BackgroundLoading` kept the spinner on), not measured on the old build; the new check measures it on the new build.

Pictures: `C:/tmp/w2268-run/before/menu-spinner-shown.png`, `C:/tmp/w2268-run/before/menu-spinner-gone.png`,
`C:/tmp/w2268-run/after/menu-spinner-shown.png`, `C:/tmp/w2268-run/after/menu-spinner-gone.png`. I looked at all four:
the after-shown ring is about three times the before ring, the line reads "Reading the game's data. New Game and Mods are available when it
is done." with no number, and the after-gone frame has neither spinner nor line.

## Quick tier

`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` (with `PERIAPSIS_KSP_INSTALL` set):

- Periapsis.Data.Tests: Passed, 1064 of 1064.
- Periapsis.Sim.Tests: Passed, 5471 of 5471.
- Periapsis.ModHost.Native.Tests: **Failed, 1 of 698**, `GameSettingsValuesTests.Every_numeric_or_flag_field_that_the_install_names_holds_the_install_value`
  (`Assert.NotNull(file)` at line 114). The test reads the install root's `settings.cfg`, and the stock install has none
  (`ConfigNode.Load` returns null). It is pre-existing and unrelated: this change touches no ModHost or install-reading code. Not fixed here.

So the quick tier prints two `Passed!` lines and one `Failed!` line, not three `Passed!` lines.

## Still open

- The ModHost test above needs either a settings file in the install or a skip when there is none; left for the owner or the ModHost owner.
- The status line under the pages and the spinner are now one state; a player who presses a control that clears the line during loading
  gets the line back on the next frame, by design.
