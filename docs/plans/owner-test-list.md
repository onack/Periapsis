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

## Contracts

- `[Original, no mods]` Plan 2355 (slice A): at the space centre, note the periapsis and apoapsis of about ten satellite offers of each
  star's orbit on the home body (Trivial, Significant and Exceptional, all three if the board offers them). Our build now draws the
  periapsis up to about 16,800 km for a trivial offer, where it used to stop near 715 km; the stock `Contracts.cfg` reads the difficulty as a
  share of the body's sphere of influence (our reading, [P]). Say whether the original's offers reach that far or stay low.

## Career

- `[Original, no mods]` Plan 2363 (slice D): in career, launch the stock `Dynawing` (or `Slim Shuttle`) from the hangar and note the funds
  charged. Its craft file stores more monopropellant in some RCS tanks than the part holds (e.g. a long radial tank saved at 150 against a
  capacity of 50). We now cap each tank at the part's capacity, so the launch charge equals the editor's price (Dynawing 36,397 instead of
  36,797; Slim Shuttle 8,693.5 instead of 9,023.5). Say whether the original charges the capped or the saved amount.

## Mods

- `[Original + mods: realism set]` Plan 2367 (slice B): load the forum craft `Diana Mk_ 1.craft` in the VAB with the realism set and read its
  dry and wet mass in the part list or the craft's stats. Ours reads 2,569 kg dry and 48,446 kg wet at spawn. Write down the original's two
  numbers; plan 2367's Outcome has ours.
- `[Original + mods: RSS/RO set]` Plan 2332: in the original with the realism set (`ksp-rss-copy`'s folders), open the assembly building and
  write down (a) whether the stock Kerbal X is refused as missing parts (we refuse it: the overhaul deletes `liquidEngine2`), (b) the space
  centre's latitude shown on the pad (we expect about 28.6 N), (c) the title and description of the Tiny Tim booster as the part list shows
  them (our patch output keeps a localisation tag with "Plume configured by RealPlume." appended). Our numbers are in plan 2332's Findings.
- `[Original + mods: RSS/RO set]` Plan 2332 (slice O): in the original with the realism set, is `KSC2` standing on Earth and offered as a launch
  site (we keep it: the set's Earth template does not remove it), and are the island airfield and the mobile pads (Cove, Glacier Lake,
  Mahi Mahi, Crater) gone from the map and from the launch list (we remove them: the template's `removePQSMods` lists `PQSCity[IslandAirfield]`
  and `PQSCity2`, which takes every geodetic object)? Our build's launch list on the home body should show the pad and KSC2 only.
- `[Original + mods: Kopernicus, RealSolarSystem, RealismOverhaul (no KSC Switcher)]` Plan 2351: in the assembly building, open the craft
  picker's launch-site list. Is the second space centre's pad (KSC2) offered, and where is it on the map? The realism set leaves it at its
  stock place, in the Pacific, so it may be offered in open ocean. Expect the pad and the runway at Cape Canaveral; report whether the second
  pad appears and where. No change until you answer: the default is to keep what the original does.

- `[Periapsis + mods: TAC Life Support]` Plan 2311/2312: put a pod with food, water and oxygen on the pad, lift off, then cut the power (or
  let it run out) and time the death of the crew from the moment the charge reaches zero. Expect the mod's own limit of 7200 s without power
  (`MaxTimeWithoutElectricity`), counted from the power-out; the agent's derivation says the charge lasts about 8470 s for a lone pod. Then
  open the Life Support Monitoring window from the toolbar and compare it with `[Original + mods: TAC Life Support]` on the same craft. Note
  that in our build the in-flight crew record is currently deleted at the move to rails (known-bugs, plan 2312), so the crew may be missing
  in our window while the original keeps them.
- `[Original + mods: TAC Life Support]` Plan 2316: a lone pod with one crew member in a 100 km orbit, the Life Support Monitoring window open
  from the toolbar. Our food, water and oxygen read 2d 05h 59m: that is in 6-hour days, about 18 h, which matches the tanks and the rates.
- `[Original + mods: TAC Life Support]` Plan 2317: a pod with food, water, oxygen and power in a stable orbit with one crew member. Send the
  kerbal on EVA and note the suit's Food, Water, Oxygen and ElectricCharge at once, then after 10 min and after the return. Does the craft give
  up the same amounts the suit takes, and does the suit's use go down over time, and what happens to the kerbal when the suit runs out? Expected
  from the mod's code: the suit holds the EVA default amounts taken from the craft, and the kerbal dies when a supply runs out past the mod's
  time limit. Report the numbers and the time of death if any; the host's EVA supply is open in known-bugs (plan 2317).
- `[Original + mods: TAC Life Support]` Plan 2314: a lone pod in a stable orbit (100 km) with one crew member and the power cut, from full
  charge. Does a loaded crew ever die from no power in the original, and if so how long after the charge runs out? Expected from the mod's code
  (TAC's no-power branch clamps `lastElectricity` to the current time on each call, so the death gap is one physics tick and the crew should not
  die while the craft stays loaded): no death. Please report the crew status at 1 h, 4 h and 12 h of game time at 1,000x, and say whether the
  craft was loaded (in physics) or on rails during that time.


- `[Original + mods: TAC Life Support]` Plan 2318: a crewed pod in a 100 km orbit, and a second craft that the player flies (the first goes beyond the load range). After 10 min at 1,000x, read food, water, oxygen and charge of the first craft, with TAC's setting "Unloaded Vessel Processing" on and then off. Expected from the mod's rates: the first run drops by the rate times the time (food about 0.0102, water 0.0067, oxygen 1.03 per 600 s at the default settings), and the second run drops by nothing. Say whether the amounts match the original.
- `[Original + mods: TAC Life Support]` Plan 2322: the same two craft as plan 2318 (the first crewed, the second flown). Go to the tracking station, pass 10 min at 1,000x, come back to the flight, and read the first craft's food, water, oxygen and charge. Expected: the same drops as plan 2318's run. Also say whether the original's log shows any exception from BackgroundResources in the station.
- `[Periapsis + mods: TAC Life Support]` Plan 2322: the same test as the item above. Compare the amounts and say whether the save when leaving the station loses any of the craft's supplies after a reload.
- `[Original + mods: TAC Life Support]` Plan 2324: the same two craft as plan 2318, with the first (crewed) craft's oxygen emptied before the switch and TAC's setting for running out of life support set to "Die" (its default is "Hibernate"). Fly the second craft at 1,000x and read the first craft's crew every 10 min of game time. Expected from the mod's code: the person dies once the time without oxygen passes 7200 s times the warp rate index (so about 7200 s at 1x and more at 1,000x), and the craft stays with no crew. Say whether the original kills the person, at what game time, and whether the original's log shows "died of oxygen deprivation".
- `[Periapsis + mods: TAC Life Support]` Plan 2324: the same test as the item above. Say whether the person dies at about the same game time, and whether the craft keeps its food, water and charge.
- `[Original + mods: TAC Life Support]` Plan 2328: the same two craft as plan 2318, with TAC's setting for running out of life support set to "Hibernate" (its default) and the first craft's oxygen emptied. Read the first craft's crew after 10 min of game time at 1,000x steps. Expected: the person's type becomes Tourist (hibernating) once the time without oxygen passes the limit; fill the oxygen again and switch back, and the person returns to Crew. Say whether the original makes the switch, at what game time, and whether the crew comes back in the original's roster.
- `[Original + mods: TAC Life Support]` Plan 2328: a crewed pod with its food emptied (and CO2 kept under control: a second scrubber or a full oxygen tank) in a 100 km orbit, the second craft flown at 1,000x for 10 game hours. Say whether the person dies of hunger, at what game time, and whether it matches the mod's MaxTimeWithoutFood limit (1,296,000 s at 1x, scaled by the warp rate index).
- `[Original, no mods]` Plan 2331: a kerbal on EVA in a 100 km orbit, pushed with the jetpack until 2.5 km from the craft, then rails warp at 1,000x.
  Our build: the push drops the kerbal's perigee onto the ground, and it hits the ground about 480 s later from about 28 km altitude, with no
  parachute. The sim then kills the person on impact and removes the EVA vessel. Does the original kill a kerbal who lands that hard on EVA, and
  does it survive a fall with no chute from that height? Report the altitude and speed at the landing if the original shows them.
- `[Original + mods: realism set]` Plan 2332 slice N: (a) a liquid upper stage with 1 ignition, throttle to 0 in flight and back up: the
  original refuses the relight (ours: the stage keeps its one ignition spent, and a relight from the part window is a new ignition attempt the
  mod counts; say what the original does). (b) An ullage engine lit in free fall without settling: how often it fails to ignite or flames out
  over ten tries. (c) An `ignitions = 0` first-stage engine on the pad with and without launch clamps: does it light, and what does the status
  line say.
- `[Original + mods: realism set]` Plan 2332 slice N2: does a burning solid motor's part window show a flameout while it burns (ours: no, the booster
  keeps its thrust), and does MechJeb's autostage drop a solid stage that is still burning? Report what the original shows at the first step of the burn
  and at the end of the burn.
- `[Original + mods: realism set]` Plan 2359: in the original with the realism set (`ksp-rss-copy`'s folders), fly a Mk1 pod with the Gemini-rated
  heat shield (`RO_LEOHeatShield125m`) from 100 km at about 7,600 m/s, on a shallow -1.5 degree path, nose held against the airflow. Write down the
  shield's peak skin temperature and when it peaks, the pod's peak interior temperature, and whether the shield's ablator is used up. Our entry
  (plan 2359's realism test) is skipped on this machine, so we have no numbers yet.
- `[Original + mods: RSS/RO set]` Plan 2365: launch the stock Jumping Flea and the stock Two-Stage Lander from the pad in the original with the
  realism set, full throttle, no steering. Write down for the Flea its burn time, apoapsis and how long it takes to come down; for the lander its
  dry and wet mass in the assembly building (the fuel mod converts its tanks) and whether its engine lights or reports unstable propellant (ullage).
  Our numbers will be in plan 2365's Outcome after its slices.
- `[Original + mods: realism set]` Plan 2373: load `Diana Mk. 1` (the restaged copy, `C:\tmp\2371i\Diana-restaged.craft`) in the assembly building.
  Expected: the fuel mod warns that the tank types `Tank-I-HP`/`Tank-III-HP`/`Tank-III` have no definition and resets them to `Tank-Sep-Steel`;
  the `S2253` and both `Aerobee` engines show "Lack of pressure" (and need Nitrogen / Helium the craft does not carry), so the second stage never
  lights in flight. Ours does exactly that; confirm the original agrees before anyone "fixes" it in Periapsis.
