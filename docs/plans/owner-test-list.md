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

## Craft on the ground

- `[Original, no mods]` **M2X ESTOC and M2X Zephyr on the runway (plans 2266, 2270, 2272).** Put each on the runway and wait 30 s
  without touching anything. Ours end at about 17° and 20°, nose wheel in the air, resting on the tail (by the craft file's own numbers
  the centre of mass is behind the main gear, so this may be right). Tell whether the original's rest level on all their wheels.

## Kerbal on EVA

- `[Original + mods: Kerbal Inventory System]` **The kerbal's portrait in the inventory window (plans 2236, 2239).** Go EVA from a pod
  and press Tab. Ours shows the helmet and visor from the front, centred, the head about 85 % of the picture's width. Tell how big the
  head is in the original, whether the face shows through the visor, and whether it is centred.

- `[Original + mods: Kerbal Inventory System]` **A container's inventory window with the kerbal outside (plans 2232, 2243, 2246).**
  Put a pod and a KIS container a few metres apart on the pad, go EVA, and open the container's inventory from its part window. Ours
  closes it once the kerbal is more than 3 m away. Tell whether the original does the same, and whether a kerbal 7 m away loses it.

- `[Original + mods: Kerbal Inventory System]` **Tab with the Vessel properties dialog open (plan 2235).** Open a pod's Vessel
  properties (the rename dialog), leave it open, go EVA and press Tab. Ours does nothing until the dialog closes. Tell whether the
  original opens the inventory with the dialog still up.

## Mods

- `[Periapsis + mods: FerramAerospaceResearch or Kerbal Alarm Clock]` **Mod settings kept after returning to the menu (plan 2279).**
  Change a FAR or Kerbal Alarm Clock setting, return to the main menu and load the game again: is the setting still there? Then close
  Periapsis, start it again and check once more. Mods now get their quit messages only when the program closes, as in the original.
