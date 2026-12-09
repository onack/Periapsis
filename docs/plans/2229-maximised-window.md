# Plan 2229: a maximised window (map key, picture size)

**Status:** the map-key fix is done; the picture-size part is diagnosed and handed to the owner as a design call.
**Branch:** `2229-maximised-window` (worktree `C:\tmp\w2229`, from `origin/main` dfebfc72).
**Source:** `docs/plans/known-bugs.md`, "A maximised window renders below its size, and M un-maximises it" (owner, 2026-12-09).

## Problem

Two symptoms from one entry:

1. Pressing M (the map key) takes a maximised window out of maximised.
2. A maximised window's picture is drawn at fewer pixels than the window.

## Diagnosis

**1. M un-maximises (fixed).** `MapView.SetActive` calls `DisplayApplier.SetTemporalSuspended`, which raises `SuspendedChanged`, which runs `BootFlow.ApplyDisplay` and so `DisplayApplier.Apply`. `Apply` calls `ApplyWindowMode(graphics.WindowMode)`. The settings' windowed mode maps to `DisplayServer.WindowMode.Windowed`, and `ApplyWindowMode` compared that with the current mode: a window the OS had maximised reads as `Maximized`, which is not `Windowed`, so it called `WindowSetMode(Windowed)` and restored the window. (The size step `ApplyWindowSize` was already skipped for a maximised window.)

**2. Picture below the window (diagnosed, not changed).** The root viewport follows the window (`project.godot` sets no stretch mode), so the 3D picture is the window's pixels times `Scaling3DScale`. That scale is `GodotGraphicsSettings.RenderScale`, which a quality preset writes (`GraphicsQualityRules.Profile`): High 1.00, Medium 0.77, Low 0.59. `DefaultQualityForThisMachine` picks Medium on an integrated GPU. A maximised window has more pixels, so the scale shows more. Nothing in the head sizes the picture from a stored resolution: `Boot`, `BootFlow` and `DisplayApplier` read `ResolutionWidth/Height` only in `ApplyWindowSize`, which a maximised window never reaches. The original game draws at the window's pixels; the lower scale is a performance choice of plan 345, and changing the default costs GPU time. That is an owner call, so it is on `owner-test-list.md`, and the known-bugs entry keeps only that open part.

## What was done

- `data/Settings/WindowModeRules.cs` (new): `KeepsMaximised(isMaximised, wantedWindowMode)`, true only for a maximised window and the windowed mode.
- `godot/Scripts/Settings/DisplayApplier.cs`: `ApplyWindowMode` returns before setting the mode when `KeepsMaximised` holds. Fullscreen and borderless still apply; a window that is not maximised is set as before.
- `tests/Periapsis.Data.Tests/WindowModeRulesTests.cs` (new): the six cases of the table.
- `docs/plans/known-bugs.md`: the entry is narrowed to the picture-size part.
- `docs/plans/owner-test-list.md`: the render-scale default and the M check.

## Not verified

- A harness run. Harness windows are minimised and moved off-screen (plan 311), and a minimised window cannot be maximised for a check; the fix is covered by the rule's unit test and by reading the head code path. The owner check on the list covers the real window.
- The picture at 100 % versus 77 % on a maximised window: no picture was compared (the owner decides the default).
