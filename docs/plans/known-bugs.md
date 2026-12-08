# Known bugs and deferred issues

Collected during implementation. Each entry names the plan/feature, the symptom, and any
diagnosis so far. Fix or triage when the relevant area is next touched.

Only game problems belong here. Editor-only resource use is not one: the Editor's Mono heap growing to tens of
GB before it collects is expected on the 64 GB development machine. Do not log it.

Entries are marked with how much confidence to place in them:

- **[verified]** — read in the code, or observed in a log/profile during the session that recorded it.
- **[reported]** — carried from a plan doc or a sweep; plausible and cited, but not independently
  re-confirmed here. Verify before acting.
- **[blocked]** — diagnosed, but the fix needs information nobody has measured yet.

---

## Open

### A modded cold start is 31 to 35 s, a 4.3 s main-thread stall, mod-start frames of up to 1.8 s and one 6 s load-thread call (plans 1841, 2097, 2098, 2099) - [verified]

Owner's reading (2026-11-28, gaming PC, every test3 mod): a cold start to the space centre takes 39 s, and the loading screen stops at "Entering space centre" for a
while. Measured on the dev machine (plan 2097, `-harness loading -loading-menu-wait 15`, 59-folder set, native host, three runs, plan 2095's cuts merged in; the
laps are in `docs/plans/2095-load-bootstrap-cost.md`, "On the mod branch"): whole load 32.9 to 35.1 s, of it
- **`Loading the game's data` 11.8 to 12.6 s**: `NativeModuleProvider.InstallIfEnabled` on the main thread 4.3 s (log line `load step 'Loading the game's data'`), then the
  session task 7.1 to 8.1 s, of which 6.8 to 7.1 s is the first call of `WheelPartData.BuildByPartName` (lap `wheel data`): its first part reaches
  `ColliderWheelSource` (plan 1799) -> `NativeModuleProvider.ColliderWheelOf` -> `SuppliesModule` -> `LoadedLoader()`, the native layer's whole load of the mods' DLLs
  (5.9 s inside one call, later parts 26 ms at most; not a wait, the same with a 45 s menu wait). Everything else in the bootstrap is under 0.6 s after plan 2095.
- **`Entering the space centre`** (plans 2098 and 2099 split it into about 170 announced frames: the mod host's set-up, each body, the part prefabs, each mod's start, wait and finish, the
  planetary system's pieces and the menu's mods, each body's terrain, the biome maps; every frame names what then runs, and the frames are not held to the display's rate or the
  engine's cap during the mod start; the whole mod start is 11.0 to 11.7 s of the 30.3 to 31.0 s load). Left in one frame, the longest first: Laythe's colour map 1.6 to 1.8 s
  (`ScaledSpaceTextures.For`, the decode of a 2048-wide texture on the main thread; the 17 stock bodies' maps are 4.8 s of the mod start, and none depends on a mod: a worker could
  decode them ahead of the mirror pass, a few at a time because each is 16 MB), then `EnterHub` (1.3 s, of it the provider's space-centre scene start about 1 s), ReStock's start
  0.44 s, the planetary-system addons' start 0.47 s (Kopernicus makes the planets), the menu's mods 0.3 s, Moho's map 0.4 s. A first scene that is not the hub (a flight or the
  editor started first) still starts the mods in one frame. 174 mod exceptions are logged during the start (`ReflectionTypeLoadException`, `Kopernicus.Templates` initialiser,
  `ICommAntenna`, `PQS.relativeTargetPosition`). Two of nine branch runs of plan 2099 had a 10 to 20 s stall inside one unit (a mod's start or the menu's mods; one run also doubled
  the bootstrap), none of four baseline runs did; unexplained, probably machine noise (steam, a browser), and not reproduced in the other runs.
- Read-ahead at the menu (free for a player who waits about 12 s there): config database 6.2 s, part catalogue 7.2 s, drag cubes 10.9 s, part models 11.2 s, body overlays 4.4 to 4.8 s.
The first bullet is the candidate: start `LoadedLoader()` on a pool thread while the menu is up (its 4.3 s `InstallIfEnabled` is the longest frame of the whole load now). (The laptop reading of plan 1841, 60 s with height maps 12 to 16 s, overlays 9 to 14 s, bodies 6 s, patches 3.7 s,
was not reproduced here: those are read-ahead or hub-frame costs on this machine.)

### Editor loose parts are lost on quit, reopen and save under a name (plan 1716 left this) - [verified]

A part left loose in the VAB or SPH (not connected to the craft) survives a launch and a revert to the building (plan 1716
keeps it in the launch record). The building's autosave (`autosave-VAB.craft`, written on Return, on quit and on Launch) and
the saved `.craft` file still drop it: `EditorAssemblyDraftCraftWriter.Write` writes only `CopyConnectedToRoot`. So quitting the
editor and reopening the building, or saving the craft under a name, loses the loose parts. The fix needs a sidecar file in the
editor folder or a format decision; the craft file itself must not gain parentless parts (the loader rejects them).

### Seas of the veiled world and the ocean moon drawn in the home sea's colours - [verified]

Plan 1623 draws water on bodies 3 and 12 (`TerrainDisplayRule.OceanBodyIds`) with the one `WaterShader`, whose shallow and deep colours are the home sea's. The original's seas there are not blue. No colour source has been read from the install yet.

### Sound that is still missing - [data or sim missing]

No data file names a clip for crew and EVA (jetpack, footsteps; observation Q-29-clips) or the 104 `EFFECTS` groups no module names (`docs/29` section 8 question 2; observation Q-29-unnamed-groups); `docs/observations/OBS-2026-11-03-embedded-audio-clip-bindings.md` found no jetpack or footstep clip anywhere in the data (`[P]`) and nothing that binds the 104 groups; those stay undone because the install holds no data to take them from. No occlusion. Plan 620 did the listener effects (a low-pass on the effects bus by air density, a further cut and -6 dB in the cockpit view; values `[H]`, the install holds none). Plans 504 and 617 did the ambience beds (hub day and night, editors, menu, four space tracks) and Doppler.

### An engine flame shows for about half a second after the map closes with only stock engines — [reported, unconfirmed]

Owner, 2026-11-07: stop a burn with the map open, close the map a good while later (native resolution, no FSR, in orbit), and a flame is drawn for about half a second. Measured, `-harness map-plume` (pad, and `-site orbit` with a rails warp behind the map): the stock plume tubes, the heat glow and the stock smoke are right on the first frame after the close, on rails or in physics. A mod engine's own particle emitters (`ModelEmitterNodes`) did show it; that is the one cause found. If the flame is still seen on a craft with only stock engines, the cause is not in the nodes the harness reads (a picture-level effect, or the upscaler change at `DisplayApplier.SetTemporalSuspended` with FSR 2.2 on); needs the owner's craft and settings.

`docs/observations/QUEUE.md` is entirely unrun — `docs/00-project-plan.md` §8 carries it as a live
risk row (*"Behavioural observations not yet **run** … blocks attachRules / flowMode / stock aero
claims"*) and §6 records *"procedures not yet run"*. Note the queue has since **grown** (four `.craft`
questions added: `Q-01-craft-root`, `Q-01-staging-cache`, `Q-01-stage-order`,
`Q-01-staging-enabled`), not shrunk. This single
gap is the upstream blocker for the atmosphere density profile, the terrain elevation scale, and the
`attachRules` gate — `docs/00-project-plan.md` §10 item 32 records `attachRules` as *"narrowed by
structural correlation, not closed"*, so the editor's attach gate is a guess and
`docs/plans/017-editor-catalogue-and-attach.md:344` concedes it *"lets you build a craft the real
game would reject (or vice versa)."*

### Modded part visuals - [reported]

What plan 1472 did not settle (checked on the owner's CKAN copy, `KSP-modtest`):

- 13 DMagic parts (`dmUSAsert`, `dmUSGoo`, `dmUSMat`, ... `USRPWS`) name a model in `UniversalStorage/Parts/US_1M110_Wedge_ScienceBay`, a folder the copy does not have (the mod is a dependency of that part group); they draw the placeholder cube. Nothing to change in the engine unless the dependency is meant to be optional.
- The ReStock chute canopies (5 parts) are posed from their deploy clips' bones, checked in the `chute` scenario with forced phases and airflow, not in a real descent: the canopy's trail turn uses the stock chutes' long axis (model +Z), which this skinned model may not share.
- The lit cockpit windows of the Near Future pods at rest in the editor are drawn from the file's own values and were not compared with the original game, so if they are wrong that is not one of plan 1472's causes either.

---

This list holds open defects only; missing features and design gaps are plan stubs in `docs/plans/backlog/`. A
plan that fixes an entry deletes it here and names it on the plan's `**Fixes:**` line; the plan's Problem and Outcome
are the record. Entries fixed before 2026-10-09 are in git history
(`git log -S "<title>" -- docs/plans/known-bugs.md`).

### A straight dark line on small bodies' ground at longitude 0 - [verified in pictures]

Plan 1664: `bodylook -look-heights 2,1000,40000 -look-lat 0 -look-lon 0 -look-sun 80` on the stock small moon (id 4) draws a thin black
vertical line down the ground at 2 m (`look-4-2m.png`); plan 1662 saw the same on the pack's 6 km moon. A stock body shows it too, so it is
a terrain chunk or map seam at the longitude wrap, not the pack's data [H]. Not looked into further: needs a crack probe at the seam
(the `terrain` scenario's magenta probe) on a small body.

### Parachute deploy puffs - [reported, not reproduced]

Owner report 2026-11-05 (night, ocean, low altitude, Mk16 chute opening on a two-pod stack): two hard-edged half-disc "smoke puffs" at a deploy, one among the shroud lines where they converge, one beside the pod. Plan 1491 found no source: no stock chute config has an `EFFECTS` node, no deploy effect exists in the head, and real descents (`chute` with `PERIAPSIS_CHUTE_LOOK=descent`, stock install and the modded copy's ReStock chute, semi and full stage, side and behind, 1 s and 5 s after each) show no emitting particle system and no puff. Needed: the craft file and mod list of that flight (or its save), or the part names of the two pods; then run the same harness on it (`PERIAPSIS_CHUTE_DESCENT=height:speed` for the speed and height, `-craft`). The census in `harness-chute.json` (`particleSystemsAtFullStage`, `chutePartMeshes`) names whatever draws.

### Kerbal Attachment System: links are point-mass; the tow bar's head harness case was refused by KAS (plans 1751, 2126) - [measured in the native test and the head harness]

The rigid strut (`KAS_TJ1`), the flexible telescopic joint (`KAS_TJ2`), the tow bar (`KAS_TB60`, inside its 0.78 to 1.68 m range and with its ends facing each other), the pipes and the cable braces hold and break at KAS's own break forces (plan 2126; the tow bar and the flexible joint are a connector body with a locked-linear joint to each end, read as one rigid link). Left: in the head harness (`kas-cable` with `PERIAPSIS_KAS_STRUT=1`) KAS refuses the tow bar at 1.0 m, 1.2 m and 1.3 m with the bar turned five ways. The harness logs the two parts' places at the refusal (`kas-strut: refused`): the port stands in a fixed direction from the pad craft while the bar's axis points elsewhere (about perpendicular or behind it, and the port 0.9 m lower), so the 60 degree angle check at each end fails; the native test turns the bar to face the port. This is the harness's placement, not the host (the strut and the flexible joint, whose angle KAS does not check, link and hold there), but the head shows no tow bar yet: the harness has to put the port on the bar's axis (needs the pad craft's heading in the sim frame). KAS reads a stock part joint the stand-in's `PartJoint` does not give it, which is also why the host reads `linkBreakForce` itself. Angular limits, springs and dampers of a joint are not simulated (the sim's links are point masses that change no spin). A joint between two parts of one craft is no link (the craft is one rigid body). Not looked into: the part's model prefabs from KAS's own `.mu` files, the EVA construction hooks, and a vessel going on and off rails (the host sends a part `OnPartUnpack` once at start and never `OnPartPack` or a second `OnPartUnpack`). The winch motor's drain of electric charge is the original's: a winch on a craft with no battery cannot run its motor. The telescopic pipe's null prefab still throws in the bare test host that has no model hook (`Kas_parts_tick_on_the_pad_without_logged_exceptions`), not in a flight. A resumed flight restores a KAS link between two loaded parts (a part keeps its saved flight id, `periapsisFlightId` in its saved state; a resumed part's last start waits for the whole batch and the first pose). Not restored: a link in a save written before the id was kept (the ids are new, the saved link names another part and KAS lets go of it), and a link to a part of a vessel that is not loaded at the resume (beyond the 2.5 km load range).

### Kerbal Inventory System on a person outside: an item with no volume of its own counts 0 L (plan 2119) - [verified in an install test]

KIS reads an item's volume from its `volumeOverride` or, when it has none, from the bounds of the part's meshes in its scene assembly model (`PartUtilsImpl.GetPartVolume`). The stand-in prefabs have no meshes, so every stock part and every KIS part without an override (the wrench, the screwdriver, the struts) reads 0 L, and a backpack's 110 L cap (and a container's) only ever refuses the few parts with an override (the radial and mini drills, 2637 and 454 L). A person can carry as many such items as they have slots (8). Needed: a volume for a stand-in prefab from the part's own packed volume or its drag cube. Found by `Kis_backpack_takes_a_stock_item_into_the_first_free_slot_and_refuses_one_over_the_volume_cap_or_with_no_slot`.

### Kerbal Inventory System: the person's portrait in the inventory window is not the kerbal (plan 2128) - [diagnosed]

KIS takes the portrait (and a container's picture) from a camera that renders the part's model into a texture. The stand-in kerbal part has bones and an empty helmet object but no mesh and no texture (`EnsureKerbalRig`; the figure itself is drawn by the head from `CrewFigureReader`'s prefab), so the portrait is empty or shows whatever else the camera sees (a flat grey shape on the full mod set). Needed: build the person's meshes and skin texture from the figure prefab into the stand-in part, as other parts get theirs from `ModelRoots`. The item icons in the slots are as small as the stand-in prefabs' meshes are (a dot for the wrench).


### Procedural Parts: a bolted ring still drawn on the tank's top end (plan 1782) - [source not identified]

From above, the tank's top end shows a flat white ring with sixteen bolt dots around a grey disc (plan 1782's `resized-tank-top-fixed.png`). The stock `ends` and `sides` objects are hidden now, so the ring is not the stock object's geometry as far as the head's node tree shows; whether it is the mod's ends texture or another mesh is not measured. Next: hide the `ModRender` records one at a time in a pad run and see which one draws the ring.

### Procedural Parts: a picked-up part's ghost is drawn at the default size (plan 2110) - [source identified]

`EditorScene.SetGhost` draws the generated meshes of a part at its default size (`ExternalModules.PartScale(definition, null)`); it is given no kept modules, so a procedural part that was resized and then picked up shows its default shape in the hand, and the placed copy takes its own. Needed: the ghost's meshes from the picked-up entry's kept nodes. Also: the slider of an unlimited size stops 20 units past its minimum (`NativeModuleProvider.FiniteSliderMax`); the original types the number.

### The flag patch on a person's backpack shows the prefab's own texture, not the agency flag (plan 2166) - [diagnosed]

Plan 2166 made the patch (`model01/jetpack01/kbEVA_flagDecals`) follow the pack's bone; nothing paints it with the game's flag, so it keeps the prefab's own texture.

### A resized part in flight: plume, drag and a resumed engine's thrust stay at stock size (plan 2168) - [diagnosed]

- The plume and lights hang under the part holder, not the scaled model, so a resized engine's flame keeps its stock size.
- Drag cubes and `AftExtentBelowOrigin` are the stock part's; only the extent box and hull points follow the size.
- A resumed flight builds `EngineThrustFactor` as 1 (the save is read without a catalogue), so a resized engine may lose its scaled thrust after a load; not measured.

### `-harness eva -eva-script controls`: `jetpackStartsOff` and `jump` fail on main (found by plan 2167) - [not diagnosed]

Both steps fail the same way on `origin/main` at 76995357 and with plan 2167; not looked into.

### `-harness eva` ground and ladder scripts: `walk`, `flagDialog` and `board` fail on main (found 2026-12-04) - [not diagnosed]

On 71f06d12, stock install: `-eva-script ground -site pad` fails `walk` (the person's drawn facing is 64.2 degrees off the walk direction, limit 10) and
`flagDialog` (the flag dialog does not open); `-eva-script ladder -craft "Kerbal 1.craft"` fails `board`. The pack-flag step passes in the same runs. Whether
the game or the harness steps are wrong is not known.
