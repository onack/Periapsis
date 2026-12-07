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

### `-harness loading` fails before the hub (found by plan 2174, same on origin/main 482f35d7)

On the stock install the scenario throws `ObjectDisposedException` in `Hud._Ready` at the hub load; on the standard modded list it stops at the "This game's mods are not the mods in use"
dialog when it presses Continue. Neither was diagnosed; the boot screen and menu part of the scenario (what plan 2174 changed) runs.

### The collector pauses 6 to 14 ms every 1 to 3 s in a flight, which is most of what a loaded frame at 5x physics warp has to spare (plan 2169) - [verified, not fixable from inside the process]

Under an open chute at 5x (`-harness physics-rate -rate-script chute-descent -site orbit`, stock and the standard modded list) the steady frame is under 20 ms, and what takes a frame
past the 20 ms the clock allows at 5x and 30 Hz (yellow marker) is a blocking collection: gen 0 6 to 10 ms for about 3 MiB promoted, gen 1 11 to 14 ms for 3 to 10 MiB, one every 2.7 to
3 s stock and every second with the mods (heap 1.4 GiB stock, 1.3 GiB of it large objects; 4.1 GiB modded). With `DOTNET_GCgen0MaxBudget=600000` set in the environment the pause was 6 ms
at five times the collections, but the runtime reads that knob only from the environment (`runtimeconfig` keys `System.GC.Gen0MaxBudget` and `System.GC.Gen0Size` changed nothing), so the
shipped game cannot set it before the runtime starts. What is left to do is allocate less: per frame, stock 120 KiB (terrain scheduler 24, the facility probe's hull rays 22 for a
two-part craft, `sim.stepcore` 21, the HUD readouts 13), modded 300 KiB (the mod step `ext.whole-step` 80 to 120, Kerbal Engineer's OnGUI 25, `ext.bodies` 15 a tick,
`ext.host.save-state` 10 with spikes of 1 MiB). Whether the owner's orange is these pauses was not confirmed (the harness frame never reaches 20 ms without a synthetic load); a bounded
carry in `PhysicsClock` past the 3-tick cap would absorb a single pause but changes the owner's stretch-then-drop design of 2026-11-04.

### `RoverSuspension341Tests.Report_rover_contacts` (moon -30,100) fails now and then in the full suite - [seen once, passes alone]

The full suite of 2026-12-03 (the batch of plans 2151 to 2161, which touch no rover, wheel or terrain code) failed it once: "all four wheels touch 85.0% of the time
at rest" (driving 100 %). The class alone passed 14 of 14 right after on the same build. Likely an order or timing dependence in the at-rest sampling; not traced.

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

### Stock alarm-clock disabler does not turn our clock off (plan 1807) - [verified in the skipped test]

Plan 1807 keeps the disabler's addon from starting (owner decision: its first-run window is not shown). Its patches therefore never install and our
stock-style alarm clock stays on. `AlarmClockModTests.The_stock_alarm_clock_disabler_turns_ours_off` is skipped with that reason. Owner decides whether
the effect must come back without the addon (for example a host-side switch read from the mod's own API).

### KPBS drill, cross-section and corridor 4: hidden model objects not compared with the shipped game - [P]

`KKAOSS_drill`, `KKAOSS_CrossSection_g` and `KKAOSS_corridor_4` run the same `ModuleKPBSCorridorNodes` as `KKAOSS_corridor_6`, and the editor now reports their hidden objects (plan 1766, `-mods-kpbs-mesh`). Whether those sets match the original game is not checked: the drill's `Base_Front` and the cross-section's corner objects are hidden even with nothing attached, and the rule behind that (`replaceNodeNames`, `showAllWithNoAttachment`) is not verified.

### The Near Future 'Halo' blanket array topples off the pad; in the original it stands - [verified]

A probe core with `nfs-panel-deploying-blanket-arm-1` (OKEB-150R 'Halo', stowed mesh 12.9 x 14.4 x 13.7 m reaching 11.4 m under its origin, about 15 times the probe's mass) beside it, set on the pad: in Periapsis it tilts from the first seconds, is 62 degrees off the vertical after 7 s and lies on the apron 6 m lower (`DeployableArmPadFlightTests` prints the tilt). In the original the same craft stays standing (owner, 2026-12-07). With the array carrying almost all the mass, this is how the stowed array itself meets the deck: our hull is its drawn mesh points (`PartHullPoints`, clamped by `SupportPointCache`), and the original's colliders for the part evidently support it where ours do not (a mesh point under the deck edge, or the mount point's offset). Start by comparing the support points under the craft's centre of mass with the deck outline. Without the collision world (a session that never attached one) the same craft falls to the terrain and is destroyed ("Impact at 17 m/s"); a head always attaches it.

### Editor loose parts are lost on quit, reopen and save under a name (plan 1716 left this) - [verified]

A part left loose in the VAB or SPH (not connected to the craft) survives a launch and a revert to the building (plan 1716
keeps it in the launch record). The building's autosave (`autosave-VAB.craft`, written on Return, on quit and on Launch) and
the saved `.craft` file still drop it: `EditorAssemblyDraftCraftWriter.Write` writes only `CopyConnectedToRoot`. So quitting the
editor and reopening the building, or saving the craft under a name, loses the loose parts. The fix needs a sidecar file in the
editor folder or a format decision; the craft file itself must not gain parentless parts (the loader rejects them).

### `-harness deploy-debug` fails on main - [verified]

Plan 1623 ran it on `origin/main` b28f7a65 (low quality, 1280x720). It fails before its placement steps: "a press on empty space must close an unpinned window (open: 1)" and the two related window checks fail. Then "the craft must rest on the surface" fails after the home landing (the science line says flying low). The craft crashes, and every later placement is refused, so the moon, other-planet, sea-planet (plan 1623) and camera-up checks measure nothing.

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


### ReStock DepthMask: OnStart throws in the editor on every depth-mask part (plan 1844) - [mod-side, contained]

`ModuleRestockDepthMask.OnLoad` returns early in the editor, so `maskTransformObjects`, `bodyTransformObject` and `depthShader` stay null, and `OnStart`'s `UpdateAllMaterials` dereferences `bodyTransformObject` (32 throws on `sepMotor1` in one `editor-stack` run; plan 1840 counted 21). The stand-in reproduces the mod's own code path, and `Runtime.Guard` contains the throw; in flight `OnLoad` runs and the throw does not occur. Left as it is: the log noise is the mod's, and the mask objects are hidden by name anyway (plan 1788).

### Editor-stack fairing check on `KSP-modtest`: no drag cubes, so the check cannot see a deploy (plan 1844) - [verified]

`KSP-modtest` has no `PartDatabase.cfg` in its install root (the reference install has one), so `BootstrapData` loads no drag cubes (its warning: "most parts will have no drag data"). `FairingReadouts` is empty, and the check's "fairing did not deploy" failure follows, while the sim deploys the fairing: `ActivatedPartIds` holds it at the press that fires its stage 1 (the stage counter reaches 0 there). Needed: a `PartDatabase.cfg` in that install root (the reference install's file is the one the other runs read), then the check again on it. Not verified with the file present.

### Procedural Parts: a bolted ring still drawn on the tank's top end (plan 1782) - [source not identified]

From above, the tank's top end shows a flat white ring with sixteen bolt dots around a grey disc (plan 1782's `resized-tank-top-fixed.png`). The stock `ends` and `sides` objects are hidden now, so the ring is not the stock object's geometry as far as the head's node tree shows; whether it is the mod's ends texture or another mesh is not measured. Next: hide the `ModRender` records one at a time in a pad run and see which one draws the ring.

### Procedural Parts: ModuleManager's patch election logs "Sequence contains no elements" (plan 1772) - [not re-checked]

ModuleManager's `Awake` logs this on the pad (its patch election finds no patch files in the host). Not re-checked since plan 1772.


### FAR: LoadGlobals "Collection was modified" during an ascent load (plan 2006) - [open, intermittent]

FAR's `FARAeroData.LoadGlobals` throws `InvalidOperationException: Collection was modified` in about one launch of the standard list (not in four traced launches). Most likely the post-load settings reload (FAR's `ConfigAdapter` on a pool thread, started from `ModuleManagerPostLoad`) clears and refills `FARAeroData.AtmosphericData` while the main-thread coroutine enumerates it. Diagnosis and the three host fix options are in `docs/plans/2006-far-loadglobals-collection-modified.md`. Plan 2008's barrier holds a mod's coroutines while its own tracked tasks run, but only during the load; plan 2152 made the engine start a coroutine from another thread on the main thread (option 2's generic part), which does not reach this case (FAR's `MainThread` queue already starts `LoadGlobals` on the main thread). What is left: keep the per-mod task tracking and the hold for the whole session, which costs a task per mod message and coroutine step every frame; needs a measured design.

### Config patcher: two mod-data cases the corpus tests name and tolerate (plans 2091, 2106) - [verified in the corpus tests]

`FuelTanksPlus/PatchManager/ActiveMMPatches/FuelSwitch_FS.cfg:247` (`NEEDS[Firespitter|InterstellarFuelSwitch&!...&!FTP_B9PS]`) applies to `TPtankR01` to `R03`, which have no RESOURCE nodes left, so 36 reference items skip there; whether Module Manager reads that `|` and `&` mix the same way (the gate would then be off, FTP_B9PS being present) is not checked. `Kopernicus/Config/SolarPanels.cfg:162` uses `@MODULE:[SSTUModularPart]` (an unknown directive); whether that is the mod's own typo that Module Manager tolerates is not checked. `PatchApply660Tests` and `PatchDialect659Tests` list them by name.

### FAR: the finned-rocket SAS launch tilts 2.33 degrees against its 2.08 limit (plans 2104, 2105) - [verified in the test]

`FarChuteAndLaunchTests.Far_aero_sas_launch` (the Kerbal X with its six winglets, under FAR) leans up to 2.33 degrees on the way to 10 km; the test's limit is 2.08. It failed the same way (2.34 to 2.51) before plans 2104 and 2105, so they did not cause it; the cause is not diagnosed. It needs `PERIAPSIS_PART_DATABASE` to run, so the full suite skips it.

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
