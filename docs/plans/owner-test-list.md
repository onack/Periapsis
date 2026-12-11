# Owner test list

Only what the owner has to check by hand: their own machine's feel or frame rate, a comparison with the original game, a design call,
or something a harness run cannot set up. Anything an agent can check with the harness or a test is checked by the agent and is not
listed here. Each item says what to do and what to expect. Delete an item once it is confirmed (or move a failure to `known-bugs.md`
with what you saw). Newest first.

## Design calls

(none open)

## Compared with the original

- **Stock craft that settle tilted (plans 2266, 2270, 2272).** Put M2X ESTOC and M2X Zephyr on the runway and wait 30 s without touching
  anything. Ours end at about 17° and 20° of tilt, with the nose wheel in the air, resting on the tail. The centre of mass is behind the
  main gear by the craft file's own numbers, so this may be right. Tell whether the original's rest on all their wheels, level. (AeroEquus on the pad, 8°, has no landing gear and
  rests on its hull as its shape dictates: plan 2270.)

- **Crew mass (plans 2236, 2267).** Your reference: an EVA kerbal weighs 45 kg bare, 94 kg with jetpack and parachute. Ours: 94 kg,
  plus the jetpack's propellant (25 kg full, so 119 kg). Tell whether:
  - the original's 94 kg includes the jetpack's fuel (go EVA, open the inventory with Tab, read Mass);
  - the original lets you take the jetpack or parachute off (ours cannot);
  - a crewed Hitchhiker cabin in the VAB weighs 45 kg per kerbal more than an empty one.

- **The kerbal's portrait in the inventory window (plans 2236, 2239).** Go EVA from a pod and open the inventory (Tab). Ours shows the
  helmet and visor from the front, centred, with the head filling about 85 % of the picture's width. Compare with the original: how big
  is the head, does the face show through the visor, and is it centred? A smaller head in the original points at the figure's scale.

- **A container's inventory window with the kerbal outside (plans 2232, 2243, 2246).** Put a pod and a KIS container a few metres apart
  on the pad, go EVA, and open the container's inventory from its part window. Ours opens it, and closes it once the kerbal is more than
  KIS's 3 m reach away. Tell whether the original does the same, and whether a kerbal 7 m away loses the window.

- **Tab with the Vessel properties dialog open (plan 2235).** Open a pod's Vessel properties (the rename dialog) and leave it open, go
  EVA and press Tab. Ours does nothing until the dialog closes, because a text field holds the keyboard. Tell whether the original opens
  the kerbal's inventory with the dialog still up.
- **Mod settings kept after returning to the menu (plan 2279).** In a modded game, change a FAR or Kerbal Alarm Clock setting, return
  to the main menu, load the game again. Mods now get their quit messages only when the program closes, not at every return to the
  menu (as the original). Tell whether the setting is still there, and again after closing and restarting.
