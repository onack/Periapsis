# Owner test list

Only what the owner has to check by hand: their own machine's feel or frame rate, a comparison with the original game, a design call,
or something a harness run cannot set up. Anything an agent can check with the harness or a test is checked by the agent and is not
listed here. Delete an item once it is confirmed (or move a failure to `known-bugs.md` with what you saw). Items are grouped by area.

**Every item starts with a tag saying where to test** (agents: always add one):

| Tag | Where |
|---|---|
| `[Original, no mods]` | the original game, stock install |
| `[Original + mods: X]` | the original game with the named mods (the owner's modded install) |
| `[Periapsis, no mods]` | our game on the stock install, latest main |
| `[Periapsis + mods: X]` | our game on the modded install, latest main |

An item that needs both games has two tags. Our own reading is given in the item when an agent already measured it.

## Missing parts

- `[Original + mods: any]` **What the original does with a save or a craft that names a part not installed (plan 2293).** Use a pack
  whose parts a save's vessel holds, then remove the pack (or load the save with the pack off). Our reading: the save is refused before
  anything loads and the message names the missing parts (`Cannot load: parts not installed: <names>.`); a craft started directly is
  refused the same way. Please tell us the original's exact wording, whether it stays on the menu or opens the save, and whether a
  subassembly with a missing part is listed greyed or hidden in its parts list.
- `[Original + mods: any]` **Does the original refuse a revert to the launch when a part of the craft has since been removed (plan 2294)?**
  Launch a craft that holds a pack's part, quit the flight, remove the pack, then use Revert to launch (the flight report or the pause
  menu). Our reading: the revert is refused before anything changes (the flight stays, the clock stays where it is) and the message is
  `Cannot load: parts not installed: <names>.`. Please tell us whether the original refuses the revert, what it shows, and whether the
  flight stays as it was.

## Mods

- `[Periapsis + mods: FerramAerospaceResearch]` **FAR's settings after a reload (plans 2279, 2289).** Start a game, visit the Vehicle
  Assembly Building, return to the space centre: is FAR's entry in the right-hand rail? Change a FAR setting, go to the main menu,
  Continue, and check the space centre again. Expected: the entry is there both times and the setting is kept. (Kerbal Alarm Clock's
  settings are kept: owner, 2026-12-11.)

## Revert

- `[Original, no mods]` **What the original does to the revert options when the player docks or undocks (plan 2300).** Our reading: docking and undocking do not grey out Revert to launch or Revert to VAB / Hangar (only a switch to another vessel and going on EVA do, owner observation of 2026-12-11). Please fly a craft to a second craft in orbit, dock them, then open the pause menu and the flight report, and undock again. Tell us whether the revert options are still enabled after the docking and after the undocking.
