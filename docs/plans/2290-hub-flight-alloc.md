# Plan 2290: the hub's flight window (pad-click check, allocation by caller)

**Status:** measured; branch `2290-hub-flight-alloc` (not pushed). One change: the harness's pad click avoids the site-vessel marker. No product change.
**Fixes:** the pad-click check of `-harness hub` (the failure of plans 2284 and 2285). Known-bugs entry on the hub's flight allocation rewritten to what is still open.
**Task record:** `docs/plans/2290-hub-flight-alloc-task.md`.

## Problem

Plan 2284 measured 11.1 GB of main-thread allocation between the first and second hub entries of `-harness hub` (no mods), mostly
Godot node-tree enumeration. Plan 2285 could not reproduce the window, because `-harness hub` failed its own pad-click check
("a pad click with a vessel in the world must open the craft list") before the flight. This plan makes the scenario reach its flight
again, then attributes the window's allocation by caller.

## 1. Why the pad-click check fails

The check clicks the pad's projected origin after the scenario returns to the hub with Kerbal X standing on the pad. That point is
under a **site-vessel marker**: `HubSiteMarkers` (plan 2127) draws a glyph button 14 m above the pad's centre, placed on screen by
`Tick` and shown only once `VesselsOn` has been asked (every 0.25 s, `RefreshSeconds`). A press on the marker raises `Pressed`, and the
hub asks about the vessel (`AskAboutSiteVessel`, a confirm dialog that clears the picker's input) instead of opening the craft list.

So the outcome was a race between the click and the marker's refresh:

| Run | Build | Result | Probe at the click |
|---|---|---|---|
| r0 | origin/main | pass | picker opened |
| r1 | origin/main | FAIL | picker not opened |
| p1, p2 | origin/main + probes | FAIL | not recorded (the probe was extended after them) |
| p3 | origin/main + probes | FAIL | `SetInputEnabled(false)` from `AskAboutSiteVessel` at the click (the marker took the press) |
| ab-base-1 | origin/main | FAIL | (as r1) |
| ab-base-2 | origin/main | FAIL | (as r1) |

The product is right: the marker is a button over the vessel, and a press on it asks about the vessel. The harness picked a point the
marker can cover. **Fix (harness, `godot/Scripts/Harness/Hub/HubCheck.cs`):** `FindFacilityPoint` skips points under a visible site-vessel
marker (`UnderSiteMarker`: the pad's and the runway's `ButtonFor` rectangles at the moment of the choice). The click is the same call as
before and nothing else changes.

Result: with the fix, 8 of 8 runs passed (f1 to f7 and ab-hub-1); without it, 1 of 7 passed (r0 only; r1, p1, p2, p3, ab-base-1, ab-base-2 failed).

## 2. Allocation of the flight window, by caller

The window is the main thread between the first hub entry (scenario start) and the second (after the flight and the return).
Measured with a temporary probe (removed; kept as `C:\tmp\2290-probe.patch`, outside the repository):

- **Node walks** (`SpaceCentreNodes.Meshes`, which every ray cast reads, and `Collect`, the iterator it walks with): 61,462 calls in the
  window, all answered by the mesh-list cache of plan 2285 (`_meshCache`) except one miss per key (2 KiB). The walks while a building
  is still being built (`_tree` non-null, uncached by design) allocated 0 bytes in the window. So the enumerations of plan 2284 are not
  present on this build.
- **The caller that did walk** was the picker's ray cast: `FacilityPicker.PickAt` → `SpaceCentreNodes.TryRayCast` → `Meshes`, from the
  harness's grid scans (`FindFacilityPoint`, 56,840 picks in the window, 14 MB of allocation, 4 ms a pick) and from the hub's hover
  (`FacilityPicker.HoverAt`). Without the cache each pick walks the whole site, which is what made the 11 GB of plan 2284 possible
  (`HubCheck.HazeA` is the largest caller in the uncached run). The launch clamps' ground probe (plan 2285) is the other caller of
  `Meshes`; it is cached too.
- **Frame-level attribution** (`FrameProfiler` in alloc mode, a frame's scopes printed when it allocated over 4 MB): the window's
  allocation is build and load work, in a few spikes and a steady tail:

| Scope (frame) | Where | Size |
|---|---|---|
| `hub.pose.site` (`SpaceCentreNodes.Step`, the site's tree build, in frames 7 to 100 of the hub) | `Boot.UpdateSite` | 2 to 35 MB a frame |
| `texture-decode-wait` (the site's textures) | hub frames | 2 to 17 MB a frame |
| `pose-nodes`, `vessel-layout`, `rb.instance-part`, `tpl.models-build` (the launch's craft build) | one frame of the launch | 99 MB (vessel-layout 75 MB) |
| `site.surface-attach-collision` | hub | 15 MB, once |
| `portrait-build` (crew figure) | hub | 1.5 MB, once |
| flight frames after the launch (steady) | flight | 5 to 11 KiB a frame |

So after the launch the flight's per-frame allocation is small; nothing per frame walks the tree.

## 3. Numbers (MB and ms per frame, window probe, alternating runs)

The probe is temporary and was the same on both builds (`Boot._Process` and the hub-entry line in `Boot.Hub.cs`; removed from the branch, kept as `C:\tmp\2290-probe.patch`): main-thread allocation
between hub entries, frames in the window and the mean wall time of a frame. Runs are one launch at a time, `--max-fps 30`,
`--audio-driver Dummy`, a fresh `-saves`, `-content-settings` and `-game-settings` each time, `C:\tmp\ksp-modtest-copy`, no mods.
The two builds differ only in the harness: the baseline is `origin/main` (15d20968), the branch is the same plus the pad-click fix, so
the product code is identical and any difference is harness or machine noise.

| Run | Build | Result | Window MB | Frames | KiB/frame | Mean frame ms |
|---|---|---|---|---|---|---|
| B1 | baseline | FAIL (pad click) | 1,159.8 | 616 | 1,928 | 128.0 |
| H1 | branch | pass | 1,154.3 | 584 | 2,024 | 128.5 |
| B2 | baseline | FAIL (pad click) | 1,164.7 | 614 | 1,942 | 118.7 |
| H2 | branch | pass | 1,156.1 | 577 | 2,052 | 116.8 |
| B3 | baseline | FAIL (pad click) | 1,156.5 | 583 | 2,031 | 101.7 |
| H3 | branch | pass | 1,155.6 | 563 | 2,102 | 100.7 |

Averages over the three alternating pairs: baseline 1,160.3 MB and 116.1 ms a frame; branch 1,155.4 MB and 115.3 ms a frame. The
window's allocation differs by 0.4 % between the builds (less than the 0.7 % spread between the baseline's own runs). The mean frame time
ranged from 100 to 128 ms across runs of both builds, so it is noise here. The frame time is dominated by the harness's own grid
scans, not by the product. Nothing measured here is a product change, so any difference between the builds is noise.

**Not measured:** a like-for-like run of the pre-cache build (`359fa596^`). Its window was measured in plan 2284 (11.1 GB) with a
different harness state (the pad click failed there too), and a no-cache run of this build did not finish its first grid scan in
several minutes (two attempts, killed). The 11 GB to 1.15 GB drop is therefore attributed to the cache of plan 2285 by the walk counters
above, not by a before-and-after measurement.

## 4. Changes

- `godot/Scripts/Harness/Hub/HubCheck.cs`: `UnderSiteMarker` and its use in `FindFacilityPoint` (the pad click avoids the marker).
- `docs/plans/2290-hub-flight-alloc.md` and `-task.md`; `docs/plans/known-bugs.md` (the hub flight entry rewritten to the open items).

No product code changed. Build: `godot/Periapsis.Godot.csproj` 0 warnings.

## Open

- The site's build (`hub.pose.site`, 2 to 35 MB a frame for about 100 frames of the first hub entry) and the launch's craft build (99 MB in one
  frame) make up most of the window's 1.15 GB. They are one-time costs; not a per-frame cost. A plan of their own if the hub's first
  entry matters.
- The busy path of `SpaceCentreNodes.Meshes` (uncached while a building's tree is built) is not cached. It allocated nothing in this
  scenario, so it is not changed here.
- The like-for-like no-cache measurement (see section 3).
