# Plan 2325: a mod window's footer is drawn inside its frame

Branch `2325-mod-window-footer`, from `origin/main` (4ea04092). Follows plan 2316 (TAC Life Support window in a Godot flight), whose Open
list had the footer "TAC Life Support v0.18.0" drawn below the window's frame, over the navball.

## Problem

TAC's Life Support Monitoring window is a `GUILayout.Window` with a passed rect of 300 x 300. The mod draws its footer with `GUI.Label` at
its own rectangle (raw y 287, x 4, w 280, h 12), and a corner grip at y 284: the bottom of a 300 px window. The window's layout has a
scroll view that is opened with a 200 px placeholder and stretched to fill the window (272 px).

## Cause (measured)

`GuiRecorder.FitStretch` moves every element drawn after the stretched scroll view by the stretch delta (here 60 px), so the footer went
from y 287 to 347, below the 300 px frame. It moved the mod's own explicit `GUI.*` rectangles as well as the items the layout placed. Only
the layout items need that shift: the layout places them after the view; a `GUI.Label(Rect)` is at the rectangle the mod gave it.

How it was measured: the harness run logged the raw `GUI.Label` rectangles (before the window's offset and before FitStretch) and the
`GUILayout.Window` options (ExpandWidth, ExpandHeight, MinWidth 64, MinHeight 64; none carries a height). The raw footer y 287 with the
window's bottom at 300 settled it. The mod's DLL was not read.

## Change

- `modhost/Stubs/UnityEngine.IMGUIModule/GuiRecorder.cs`: `GuiElement.FromLayout` (reset in `Reset()`); `Context.TakenRect` and
  `TakenPending`; `GuiRecorder.SameRect` is now `internal`; `FitStretch` shifts only the `FromLayout` items after the view.
- `modhost/Stubs/UnityEngine.IMGUIModule/Gui.cs`: `TakeSized` records the rectangle it took (`TakenRect`, `TakenPending`); `GUI.Draw` sets
  `FromLayout` when it draws the rectangle the layout just took (the same rectangle, `SameRect`) and clears the pending take.
- `modhost/Tests/GuiLayoutSizingTests.cs`: `A_GUI_label_the_mod_drew_at_the_window_bottom_after_a_stretched_scroll_view_stays_where_it_was_drawn`
  (a `GUI.Label` at y 287 after a layout scroll view stays at y 287 and inside the 300 px window; the view stretches to over 200 px).

The existing `A_stretched_scroll_view_fills_the_window_and_the_item_after_it_stays_inside` still passes: a layout item after the view moves.

## Results

- Footer, `-harness life-support-flight` (`-mods ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech`, orbit 100 km,
  `C:\tmp\2325-run4`): the footer is at y 287 and inside the 300 px frame. Picture `C:\tmp\2325-run4\life-support-window.png` (looked at
  it: the footer is drawn inside the window's bottom edge, above the navball). Before the fix it was at y 347 (`C:\tmp\2316-run4`).
- Other mods' windows: `-harness editor-part-mods -mods-window-sweep` with `MechJeb2,KerbalEngineer,KerbalChangelog,SCANsat,KAS,KIS,
  DMagicOrbitalScience`, the origin/main build (`C:\tmp\2325-sweep-base`) and the branch (`C:\tmp\2325-sweep-branch`). The harness JSON
  matches except for paths and timings, and `sweep-windows.png` matches except for the in-game clock's seconds. Both runs exit 0. The sweep
  clicks every button and toggle of those mods' windows; it does not record every element's position, so "no other window moved" rests on
  the picture and the sweep's per-click results.
- modhost Install tier, `dotnet test modhost/Tests --filter "Tier=Install"` on the branch: 321 passed, 0 failed, 8 skipped, 329 total.
- Targeted modhost GUI tests (`GuiLayoutSizingTests`, `GuiWindow*`, `GuiPictureControl`, `GuiEventPass`): 44 passed, 0 failed.
- Quick tier (`Periapsis.sln`, `Tier!=Install&Tier!=Slow`): Data 1067 passed and Sim 5530 passed, 0 failed. The ModHost.Native line was not
  produced in the branch's own run: its build was blocked by a test host holding a file. The coordinator runs the quick tier on the merge.
- `godot/Periapsis.Godot.csproj` build: 0 warnings, 0 errors.

## Not verified

- The original game's footer position. The owner item for plan 2316 asked for it; the footer question is now resolved by the fix (the mod's
  own coordinates put it at the window's bottom), so the owner item keeps only the food/water/oxygen question.
- Other mods' windows element by element: the sweep compares the results of the clicks, not each element's rectangle.
- The ModHost.Native quick-tier line (see Results).

## Open

- The plan 2316 food, water and oxygen times (`2d 05h 59m`): still open for the owner (`docs/plans/owner-test-list.md`).
