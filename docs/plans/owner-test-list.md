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

## Mods

- `[Periapsis + mods: TAC Life Support]` Plan 2311/2312: put a pod with food, water and oxygen on the pad, lift off, then cut the power (or
  let it run out) and time the death of the crew from the moment the charge reaches zero. Expect the mod's own limit of 7200 s without power
  (`MaxTimeWithoutElectricity`), counted from the power-out; the agent's derivation says the charge lasts about 8470 s for a lone pod. Then
  open the Life Support Monitoring window from the toolbar and compare it with `[Original + mods: TAC Life Support]` on the same craft. Note
  that in our build the in-flight crew record is currently deleted at the move to rails (known-bugs, plan 2312), so the crew may be missing
  in our window while the original keeps them.
- `[Original + mods: TAC Life Support]` Plan 2316: a lone pod with one crew member in a 100 km orbit, the Life Support Monitoring window open
  from the toolbar at once. Read the window's food, water and oxygen "remaining" times. Ours show 2d 05h 59m to 3d 00h 00m, while the tank
  amounts (food 1.1, oxygen 111) over the mod's rates give about 18 h. Say which figures the original shows, and whether the footer label
  "TAC Life Support v0.18.0" sits inside the window there (ours is drawn below its frame, over the navball).
- `[Original + mods: TAC Life Support]` Plan 2314: a lone pod in a stable orbit (100 km) with one crew member and the power cut, from full
  charge. Does a loaded crew ever die from no power in the original, and if so how long after the charge runs out? Expected from the mod's code
  (TAC's no-power branch clamps `lastElectricity` to the current time on each call, so the death gap is one physics tick and the crew should not
  die while the craft stays loaded): no death. Please report the crew status at 1 h, 4 h and 12 h of game time at 1,000x, and say whether the
  craft was loaded (in physics) or on rails during that time.

