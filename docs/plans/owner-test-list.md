# Owner test list

Only what the owner has to check by hand: their own machine's feel or frame rate, a comparison with the original game, a design call,
or something a harness run cannot set up. Anything an agent can check with the harness or a test is checked by the agent and is not
listed here. Each item says what to do and what to expect. Delete an item once it is confirmed (or move a failure to `known-bugs.md`
with what you saw). Newest first.

Agent-checked on 2026-12-04 (build 71f06d12, full mod set where it matters), so not listed: the start-up log, FuelTanksPlus fuel
switches, the Community Category Kit icons and part lists, the backpack flag, the person's EVA menu, the TweakScale size in flight and
after a resume, FAR's CountPixels line, the Aeris 4A on the runway (stock), and Custom Barn Kit prices and part limits. What it found
is in `known-bugs.md` and `backlog/modded-startup-log-clean.md`.

## Design calls

(none open)

## Compared with the original

- **Stock craft that settle tilted (plan 2266).** In the original, put each of these on its site and wait 30 s without touching
  anything: AeroEquus (launch pad), M2X ESTOC, M2X Zephyr and Satellite Launcher (runway). Ours end at about 8°, 17°, 20° and 6° of
  tilt. Tell whether the original's rest at a similar angle (a plane resting on its gear may sit nose up) or stand level.
- **Person's mass and portrait (plan 2236).** Go EVA from a pod on the pad, open the kerbal's inventory window (Tab) with nothing
  in the backpack, and read Mass. Expect 94.0 kg (the sim's dry mass is now 94 kg, from the install's `perCommandSeatReduction`).
  Tell whether the original reads 94.0 kg too for a kerbal outside, and whether a full jetpack's 25 kg of propellant should count in
  the person's mass (the sim now gives 119 kg with a full jetpack). The portrait is still the grey helmet octagon: in the original,
  tell how big the head is in the portrait and from which side it is seen (`known-bugs.md`, "the person's portrait").

- **A container's inventory window with the kerbal outside (plan 2232).** Build a craft with a KIS container on the pad (a stock
  pod with a kerbal, and a KIS container a few metres from it), get out with Go EVA, then open the container's inventory (its part
  window's inventory button). Expected from the head: the window opens, the kerbal's window opens too. Tell whether the original
  opens the container's window with the kerbal outside, at about the same distance, and whether it stops at some distance
  (`known-bugs.md`, "Open, found by plan 2232"). Plan 2243: KIS closes the window when no pick-up of the kerbal's is within
  its 3 m reach of the container; check whether the original closes it at about 3 m (and whether a kerbal 7 m out loses it).
  Plan 2246: the harness's kerbal now stands 1.4 m from the container (the old ring layout put it 7.5 m out); the 7 m case is for a
  real craft to test by hand.


- **Tow bar on the pad (plan 2233).** In the original, put a Kerbal Attachment System tow bar (KAS_TB60) below a probe core on the
  launch pad and wait about 5 seconds without touching the controls. Expect the craft to stay upright on its pad; tell whether it
  tips over and about when. The head's craft tips over with the bar below the core after about 2.5 seconds (`known-bugs.md`,
  "Kerbal Attachment System"); if the original stays upright, the head's pad physics is the defect.


- **The backpack key with the Vessel properties dialog open (plan 2235).** Build a stock pod with a kerbal, open its Vessel properties (the
  rename dialog, its name field has the keyboard) and leave it open. Then get out with Go EVA and press Tab: tell whether the original opens
  the kerbal's inventory window with the dialog still up, or only after you close it. The head holds every key while a text field has the
  keyboard, so Tab does nothing until the dialog closes (`docs/plans/2235-kis-tab-key.md`; the harness closes the dialog after the press).

- **The person's portrait framing against the original (plan 2239).** Build a stock pod with a kerbal, get out with Go EVA, open the
  kerbal's inventory (Tab, or the backpack key). The portrait in the window should now show the kerbal's helmet and visor from the front,
  centred. Compare with the original's window at the same zoom: tell how big the head is in the portrait (the head here fills about
  85 % of the picture's width), whether the face shows through the visor from the front, and whether the original's head sits at the
  picture's centre. A smaller head in the original points at the figure's scale, not the camera (`known-bugs.md`, "the person's portrait").

- **Crew mass against the original's wiki (plan 2267).** Your reference: an EVA kerbal with no jetpack and no parachute weighs 45 kg; with
  both, 94 kg. Ours: 94 kg dry, and the jetpack's propellant on top (25 kg full, so 119 kg with a full tank). Tell us whether the original's
  94 kg includes the jetpack's fuel, and whether the original lets you take the jetpack or parachute off the kerbal (ours cannot). A seated
  kerbal adds 45 kg to a pod, a crew cabin or the lab; check the original's VAB mass of a crewed Hitchhiker cabin against an empty one
  (expected 45 kg per kerbal). `docs/plans/2267-crew-mass.md`.
