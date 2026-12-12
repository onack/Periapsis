# Plan 2316: TAC Life Support window in a Godot harness flight

Branch `2316-tac-window-harness`, from `origin/main` (4044a829). Follows plan 2314 (TAC in-flight consumption), whose Outcome left
"step 5" (the Godot flight with TAC, the toolbar button and the Life Support Monitoring window, a screenshot) not run.

## Problem

Plan 2314 measured the mod's consumption in the host's tests, not in the Godot head, and the head had no flight check that opens the
mod's toolbar button or its window. The question was whether the head already shows the mod's toolbar button and IMGUI window with no
TAC-specific code, and what the window says in a real flight.

## Finding: no head wiring was needed

The mod's button is the REPOSoftTech toolbar stand-in's (`RSTUtils.AppLauncherToolBar`, title "Thunder Aerospace"). It reaches the
tool rail through the generic path that SCANsat uses (`ExternalGuiLayer` -> `Rail.SetExternalButtons`), and its window
("Life Support Monitoring", owner `Tac.LifeSupportController`) reaches the screen through the generic IMGUI window path. The
TAC-specific part is only the scenario: a crewed craft, the button press and the picture.

## Changes

- `godot/Scripts/Harness/Flight/LifeSupportFlightCheck.cs` (new; `.cs.uid` committed): scenario `life-support-flight`.
  - A crewed pod on a small tank and a liquid engine (`WriteCraft`, the stock parts the TAC flight test uses), in a 100 km orbit
    (`-site orbit -orbit-alt 100000`).
  - 2 s: seats crew from the roster if the orbit spawn left none. 4 s: presses the mod's rail button (found by the owner
    `RSTUtils.AppLauncherToolBar`, the same click a player makes). 6 s: logs the window and its elements. 12 s: picture
    (`life-support-window.png`). 16 s: presses the button again to close the window, logs the result. 20 s: ends the run.
  - Logs the rail's external buttons (owner, and whether a button is built) at 4 s, so a missing button is visible in the log.
- `godot/Scripts/Boot.cs`: the scenario's craft (when no `-craft` is given), its construction next to SCANsat's, its frame drive, and
  its entry in the scenario list. `godot/Scripts/Harness/Harness.cs`: the scenario's length.

No change to `sim/`, `modhost/` or the host.

## Run

Mod set: `-mods ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech`, `PERIAPSIS_MODHOST_NATIVE=1`,
install and `PERIAPSIS_MOD_CORPUS` at a temporary copy of the mod corpus (not the owner's install).

```
godot --path godot --max-fps 30 --audio-driver Dummy --log-file <out>/godot.log -- -harness life-support-flight -out <out> \
  -install <copy> -site orbit -orbit-alt 100000 -mods "ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech" \
  -saves <out>/saves -content-settings <out>/content-settings.json -game-settings <out>/game-settings.json
```

Result (run 4, exit 0; the head's log lines are in `godot.log` of the run folder):

- Mods loaded from their DLLs; 1 toolbar button, owner `RSTUtils.AppLauncherToolBar`, title "Thunder Aerospace"; the rail holds it.
- The button press opens "Life Support Monitoring" (owner `Tac.LifeSupportController`, 300 x 300 at 426,57). Its elements: the title
  "TAC Life Support (1crew) [Ship]", "Last updated", and the four rows food, water, oxygen and electricity remaining, with the
  close and reset buttons.
- Values at 6 s and 12 s: food `3d 00h 00m` then `2d 05h 59m`; water `2d 05h 59m`; oxygen `2d 05h 59m`; electricity `2h 21m` then
  `2h 20m`. The electricity figure is the plan 2314 expectation (300 charge at 0.0354167 a second = 8470.6 s = 2h 21m) and it counts
  down. The food, water and oxygen figures do not match the tanks and rates (see Open).
- The second press closes the window ("life support window not up" at 17 s).
- Picture: `C:\tmp\2316-run4\life-support-window.png` (the window over the flight view, the navball and the readouts; the craft is in
  orbit at 100 km, so no ground is drawn and the sun could not be placed over a spot).

Other log lines: `ERROR: Expected Image data size of 64x64x4` from `DestructionEffects.AttachTo` (head, texture size mismatch), twice,
not TAC. Not investigated here.

Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1067 passed, ModHost.Native 753 passed and 10 skipped,
Sim 5529 passed; three `Passed!` lines, 0 failed. `godot/Periapsis.Godot.csproj --no-incremental`: 0 errors, 0 warnings.

## Open (in known-bugs.md, P3)

- The window's food, water and oxygen times are not the tank amounts over the mod's rates. Food is 1.1 (log: `tank: Food amount=1,1`)
  at about 1.69e-5 a second, about 18 h; oxygen 111 at about 1.71e-3 a second, about 18 h; the window shows 2d 05h 59m to 3d. The
  electricity time agrees. Cause not found; the mod's own time formula needs checking against the original game
  (`docs/plans/owner-test-list.md`, `[Original + mods: TAC Life Support]`).
- The mod's footer label "TAC Life Support v0.18.0" is drawn below the window's frame, over the navball (its label sits at y 347 in a
  300 px window).
