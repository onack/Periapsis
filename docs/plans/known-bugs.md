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
- **`Loading the game's data` 11.8 to 12.6 s**: `NativeModuleProvider.InstallIfEnabled` on the main thread 4.3 s (log line `load step 'Loading the game's data'`; plan 2230 measured 19.5 to 35 s in harness runs on a busy machine: the copy of the mod folders into the run's protected overlay, `ModWriteOverlay.Seed`, which a player's start does not make unless `PERIAPSIS_MOD_CORPUS` is set [code reading, not measured on a player start]), then the
  session task 7.1 to 8.1 s, of which 6.8 to 7.1 s is the first call of `WheelPartData.BuildByPartName` (lap `wheel data`): its first part reaches
  `ColliderWheelSource` (plan 1799) -> `NativeModuleProvider.ColliderWheelOf` -> `SuppliesModule` -> `LoadedLoader()`, the native layer's whole load of the mods' DLLs
  (5.9 s inside one call, later parts 26 ms at most; not a wait, the same with a 45 s menu wait). Everything else in the bootstrap is under 0.6 s after plan 2095.
- **`Entering the space centre`** (plans 2098 and 2099 split it into about 170 announced frames: the mod host's set-up, each body, the part prefabs, each mod's start, wait and finish, the
  planetary system's pieces and the menu's mods, each body's terrain, the biome maps; every frame names what then runs, and the frames are not held to the display's rate or the
  engine's cap during the mod start; the whole mod start is 11.0 to 11.7 s of the 30.3 to 31.0 s load). The stock bodies' colour maps (`ScaledSpaceTextures.For`, a BC7 decode of 2048 wide) are
  decoded on a worker from the install call on, but a body the worker has not reached is still decoded on the main thread: Laythe's map (1.6 to 1.8 s) is the frame that stays, on a busy machine
  (plan 2230). Left in one frame, the longest first: then `EnterHub` (1.3 s, of it the provider's space-centre scene start about 1 s), ReStock's start
  0.44 s, the planetary-system addons' start 0.47 s (Kopernicus makes the planets), the menu's mods 0.3 s, Moho's map 0.4 s. A first scene that is not the hub (a flight or the
  editor started first) still starts the mods in one frame. 174 mod exceptions are logged during the start (`ReflectionTypeLoadException`, `Kopernicus.Templates` initialiser,
  `ICommAntenna`, `PQS.relativeTargetPosition`). Two of nine branch runs of plan 2099 had a 10 to 20 s stall inside one unit (a mod's start or the menu's mods; one run also doubled
  the bootstrap), none of four baseline runs did; unexplained, probably machine noise (steam, a browser), and not reproduced in the other runs.
- Read-ahead at the menu (free for a player who waits about 12 s there): config database 6.2 s, part catalogue 7.2 s, drag cubes 10.9 s, part models 11.2 s, body overlays 4.4 to 4.8 s.
Plan 2193 tried starting `LoadedLoader()` on a pool thread at the provider's install: no gain (seeded overlay, 6 runs alternating: branch mean 66.3 s against baseline 56.9 s on a loaded machine; `docs/plans/2193-modded-start-preload.md`). Most of the install call in the harness is the provider's constructor copying about 659 MB of mod folders into a fresh run overlay (a protected install has no overlay for a player). The loader starts only at the constructor's end, so there is nothing to overlap. A real gain needs the load started at menu time, which first needs the constructor's statics made safe off the main thread. Plan 2238 starts the load on a worker right after the install call (`StartLoaderWarmUp`), so it overlaps the elevation wait. (The laptop reading of plan 1841, 60 s with height maps 12 to 16 s, overlays 9 to 14 s, bodies 6 s, patches 3.7 s,
was not reproduced here: those are read-ahead or hub-frame costs on this machine.)

### SCANsat's scaled-space texture path: a render-texture camera may need the scaled-space layer (plan 2241) - [reported]

Plan 2237's `CameraRaster` rule skips layer 10 (scaled space) for every world camera. Plan 2241 measured that no picture of SCANsat's (its small map, big map, zoom map, engineer readouts) is drawn by a camera: no render-texture camera rendered in `scansat-flight`. But `SCANsat.dll` references `set_targetTexture`, `Blit` and `ReadPixels` next to `CacheScaledSpaceTexture` and the on-demand scaled-space textures, and no harness scenario reaches that path. If it renders a body's scaled-space object through a render-texture camera, the picture loses the body. The stub's `Graphics.Blit` is also a no-op (`modhost/Stubs/UnityEngine.CoreModule/Camera.cs`), so a copy done through Blit is empty in the harness. Check: a run that opens the big map's projection or changes a body, with `PERIAPSIS_CAMERA_DIAG=1` (the `[camera-diag]` lines name each render-texture camera).

### Sound that is still missing - [data or sim missing]

No data file names a clip for crew and EVA (jetpack, footsteps; observation Q-29-clips) or the 104 `EFFECTS` groups no module names (`docs/29` section 8 question 2; observation Q-29-unnamed-groups); `docs/observations/OBS-2026-11-03-embedded-audio-clip-bindings.md` found no jetpack or footstep clip anywhere in the data (`[P]`) and nothing that binds the 104 groups; those stay undone because the install holds no data to take them from. No occlusion. Plan 620 did the listener effects (a low-pass on the effects bus by air density, a further cut and -6 dB in the cockpit view; values `[H]`, the install holds none). Plans 504 and 617 did the ambience beds (hub day and night, editors, menu, four space tracks) and Doppler.

### A maximised window's picture is drawn below the window's pixels - [reported]

Owner, 2026-12-09: maximise the game window; the picture is drawn at a lower resolution than the maximised window. Cause found in plan 2229: the
window is not sized wrong; the 3D view is drawn at the window's pixels times the render scale, and the quality preset sets that scale (Medium 77 %,
Low 59 %, Medium on an integrated GPU by default; High 100 %). The original game draws at the window's pixels. Open: whether the default should change
(a GPU cost, so an owner call; `docs/plans/owner-test-list.md`).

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
---

This list holds open defects only; missing features and design gaps are plan stubs in `docs/plans/backlog/`. A
plan that fixes an entry deletes it here and names it on the plan's `**Fixes:**` line; the plan's Problem and Outcome
are the record. Entries fixed before 2026-10-09 are in git history
(`git log -S "<title>" -- docs/plans/known-bugs.md`).

### Kerbal Attachment System: links are point-mass (plans 1751, 2126, 2233) - [measured in the head harness]

The rigid strut (`KAS_TJ1`), the flexible telescopic joint (`KAS_TJ2`), the tow bar (`KAS_TB60`, inside its 0.78 to 1.68 m range and with its ends facing each other), the pipes and the cable braces hold and break at KAS's own break forces (plan 2126; the tow bar and the flexible joint are a connector body with a locked-linear joint to each end, read as one rigid link). The strut and the flexible joint, whose angle KAS does not check, link and hold in the head. KAS reads a stock part joint the stand-in's `PartJoint` does not give it, which is also why the host reads `linkBreakForce` itself. Angular limits, springs and dampers of a joint are not simulated (the sim's links are point masses that change no spin). A joint between two parts of one craft is no link (the craft is one rigid body). Not looked into: the part's model prefabs from KAS's own `.mu` files and the EVA construction hooks. Open after plan 2245 (`-harness kas-cable` with `PERIAPSIS_KAS_ORBIT=1`, a winch and a port 4 m apart in one orbit, 60 s of 50x rails warp, then a drift to 12 m): (a) a linked neighbour in orbit does not pull: the tether acts only between two ends in physics or held on the ground, and a neighbour is on rails whenever it is not in `_unpacked`, so the rope (rest 4.19 m) stays slack-or-stretched without force while the pair sits at 12 m; the original's pair is unpacked and pulled together (the cause is the sim's neighbour model, not the link). (b) The controlled craft's `OnPartPack`/`OnPartUnpack` are not sent in that run: only the port's winch part got one message in the whole run, and the controlled craft's state change never reached the provider (the provider's views of the controlled vessel on rails are not checked in a rails frame). (c) A strut (`KAS_TJ1`) is refused in orbit ("CheckCanLinkTo" false with no reason: KAS's angle check against an along-track port). The winch motor's drain of electric charge is the original's: a winch on a craft with no battery cannot run its motor. The telescopic pipe's null prefab still throws in the bare test host that has no model hook (`Kas_parts_tick_on_the_pad_without_logged_exceptions`), not in a flight. A resumed flight restores a KAS link between two loaded parts (a part keeps its saved flight id, `periapsisFlightId` in its saved state; a resumed part's last start waits for the whole batch and the first pose). Not restored: a link in a save written before the id was kept (the ids are new, the saved link names another part and KAS lets go of it), and a link to a part of a vessel that is not loaded at the resume (beyond the 2.5 km load range).

### Kerbal Inventory System: the person's portrait in the inventory window (plan 2128, narrowed by plans 2190, 2195, 2198, 2227, 2236, 2237 and 2239) - [diagnosed]

KIS takes the portrait (and a container's picture) from a camera that renders the part's model into a texture. Plan 2190 gave the stand-in kerbal part the person's figure (meshes and skin texture from the figure prefab), and a camera render of it shows the kerbal. Left: in the person's inventory window itself (photographed on EVA by plan 2202, `-mods-kis-gui`, `kis-wrench-in-backpack.png`) the portrait shows the helmet shell side-on and close up as a grey octagon (plan 2216: the helmet is drawn with its real texture; the camera is orthographic, size 0.35, near 0.3, far 1). The original (owner's screenshot, 2026-12-09) shows the head small and centred, seen from the front, the round dark helmet with the face visible through the visor. So the portrait camera's pose (or the visor's transparency) is wrong. The portrait camera's pose is KIS's own (plan 2236 read it from the IL: part-local (0, 0.35, 0.7), turned 180 degrees about Y, orthographic half height 0.35), and moving the stand-in's head does not change the picture. The camera is `KASCamItem6` (the stand-in's `kerbalEVA`, part-local (0, 0.35, 0.7), 180 degrees about Y, orthographic 0.35, near 0.3, far 1, every layer in its mask). Plan 2239 found the octagon: the part's editor icon prefab (`icon/model/probeCoreOcto_v2`, the pod's shell) sat at the world origin on layer 0, so the portrait camera drew it 1 m in front. It is inactive now (the original's icon is an asset). The figure's head is centred on the camera's line (height 0.35, plan 2239's `CentreHeadOnPortrait`), so the picture shows the helmet and visor from the front. Still open: the head fills the frame (its helmet is about 0.6 m across in a 0.7 m picture, from KIS's fixed orthographic 0.35); the original's head is small, so the size or the figure's scale differs. Owner check in `owner-test-list.md`.

Open, found by plan 2227: the `-mods-kis-gui` harness flow (`-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench`) fails at the drop: the container's inventory window is not drawn (`container window: 0 slot candidates`) once the person is outside: `showGui` reads True and the mod's window list has no container window. Plan 2232 found it: the part sweep's Go EVA ran before the GUI flow opened the container, so the harness now leaves that press to the flow, which opens the window first. Plan 2243 found the mechanism, and it is KIS's own reach rule, not a fault of the native host: `ModuleKISInventory`'s visibility coroutine (`CheckInventoryGUIVisibilityCoroutine`, every 0.5 s while the container's vessel is not the active one) closes the window unless a pick-up module of the active vessel is within its `maxDistance` (3 m) of the container. In the sweep the person stands 7.6 m from the container (57.17 m² against 9 m²), so the window closes. Open: whether the original stops a container's window at that distance (owner question in `owner-test-list.md`), and why plan 2202's run passed with the person in reach (not bisected).
