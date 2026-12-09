# Owner test list

Only what the owner has to check by hand: their own machine's feel or frame rate, a comparison with the original game, a design call,
or something a harness run cannot set up. Anything an agent can check with the harness or a test is checked by the agent and is not
listed here. Each item says what to do and what to expect. Delete an item once it is confirmed (or move a failure to `known-bugs.md`
with what you saw). Newest first.

Agent-checked on 2026-12-04 (build 71f06d12, full mod set where it matters), so not listed: the start-up log, FuelTanksPlus fuel
switches, the Community Category Kit icons and part lists, the backpack flag, the person's EVA menu, the TweakScale size in flight and
after a resume, FAR's CountPixels line, the Aeris 4A on the runway (stock), and Custom Barn Kit prices and part limits. What it found
is in `known-bugs.md` and `backlog/modded-startup-log-clean.md`.

## Compared with the original

- **KIS: the person's portrait with the helmet on** (plan 2216, KIS, modded). Go on EVA, open the person's inventory. Ours shows
  the helmet shell as a grey octagon (no face). Expect: whatever the original shows in that window with the helmet on (face through
  the visor, or the helmet). If the original shows the face, the camera pose or the visor's transparency is wrong (known-bugs entry
  "Kerbal Inventory System: the person's portrait").
- **Engine flame after the map closes** (plan 2217, stock). Burn in orbit, cut the engines with the map open, close the map later.
  The harness saw no flame in any frame (FSR off, 1920x1080, with and without rails warp). If you still see it, note the craft,
  graphics settings, and how long after the cut you closed the map.
- **Near Future pods' lit cockpit windows in the editor** (modded). Compare with the original: on or off at rest, and how bright.
- **Procedural Parts: changing the shape resets a typed size** (plan 2204, design call). Type a size, pick another shape. Ours
  resets the size; expect what the original does.

