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

- **Maximised window: 3D render scale default (plan 2229).** Maximise the window on Medium (the default on an integrated GPU): the
  picture is drawn at 77 % of the window's pixels (Low 59 %), and the original draws at 100 %. Check the picture looks right at 100 %
  (Settings, Graphics, Render scale 100 %) and tell whether Medium should keep 77 %; a change is a GPU cost (`known-bugs.md`, "A
  maximised window's picture is drawn below the window's pixels"). Also check: maximise, press M and close the map; the window stays maximised.

