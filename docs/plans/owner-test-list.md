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

- [ ] **Runway size at level 1 with Custom Barn Kit.** The mod gives the runway 15 x 20 x 15 m, read here as width x height x length.
  Try a plane about 18 m long on the level-1 runway: if the original allows it and Periapsis refuses it ("length 18 m: the Runway
  (level 1) takes 15 m"), the axis order is wrong. Plan 2160.

## Your design calls

- [ ] **Person's EVA menu** (plan 2167). Board and Grab ladder are now keys only (B and F, no on-screen ladder prompt yet), and Board is
  also gone from a pod's own menu: say if you want it back there. Open calls listed in `docs/plans/2167-eva-context-menu.md`: keys-only
  for Plant flag, Jetpack, Lamp and Open parachute; the greyed rows; the "board the craft to use this" rows on parts.
