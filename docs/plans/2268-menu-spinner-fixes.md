# 2268: main-menu loading spinner, three fixes

**Owner's feedback on plan 2256 (2026-12-10):**

1. The spinner is too small at 1920x1080.
2. The line under the pages (what is loading) goes before the spinner does. It must stay as long as the spinner shows, and the two go off together.
3. The spinner's line counts up seconds ("Reading the game's data (12 s)"). Remove the counter.

## Changes

- **Size** (`godot/Scripts/Boot/LoadingSpinner.cs`): the ring is `UiTheme.FontValue * 2.5` at UI scale (65 px at scale 1, from 20 px:
  3.25 times); the dots are a fifth of the ring. The caption goes from `FontCaption` to `FontBody`.
- **One state for the line and the spinner** (`godot/Scripts/Boot/StartMenu.cs`, `_Process`): one predicate
  `DataPending || BackgroundLoading()` sets the spinner and, in the same frame, the line. The line is set only when it is empty, so an
  error the menu shows meanwhile stays; it is cleared only while it still reads the loading line. Before, `SetData` cleared the line as
  soon as the career words and the mod scan were in, while the planet and the height maps were still being read, so the line went first
  (read from the code; the old check did not record the line).
- **No counter**: `_dataWaitSeconds` and the per-second message are gone. The key `#PERI_menu_reading_data_x` (with `<<1>>`) is replaced by
  `#PERI_menu_reading_data` in the seven `data/Strings/*.cfg` files, with the counter removed from each translation (en, de, es, fr,
  pt-br, ru, zh-cn). The old key is no longer used anywhere.
- `BootFlow.MenuStillLoading` and `MenuScene` are unchanged: the predicate was right; only the line disagreed with it.
- **Check** (`godot/Scripts/Harness/Boot/MenuSpinnerCheck.cs`, scenario `menu-spinner`): records the line's changes next to the
  spinner's, and fails if the line is off while the spinner is on (or the reverse), if the line or the spinner's caption shows a digit,
  if the line is still there when the spinner has gone, and if the line was never shown.

## Pictures (1920x1080, stock install, `PERIAPSIS_LOADING=on`, `--max-fps 30`)

| | While loading | After it has gone |
|---|---|---|
| Before (origin/main `aa2fa1a5`) | `C:/tmp/w2268-run/before/menu-spinner-shown.png` (ring about 20 px, "(0 s)") | `C:/tmp/w2268-run/before/menu-spinner-gone.png` |
| After (this branch) | `C:/tmp/w2268-run/after/menu-spinner-shown.png` (ring about 65 px, no counter) | `C:/tmp/w2268-run/after/menu-spinner-gone.png` (no spinner, no line) |

Reports: `harness-menu-spinner.json` in both folders. After: `passed: true`, `loadingLineOffWhileSpinning: 0`, `spinnerOffWhileLine: 0`,
line and spinner both on from 0.67 s and both off at 4.77 s / 4.84 s, `loadingLineShownWhenGone: false`.

## Acceptance

- The spinner is about three times the plan 2256 size (checked on the picture).
- The line and the spinner go on and off in the same frame, and the check fails if they do not.
- No counter in the line or the spinner, and the counter string is gone from all seven files.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier: see the task doc.
