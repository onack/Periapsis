# Known bugs and deferred issues

Collected during implementation. Each entry names the plan/feature, the symptom, and any
diagnosis so far. Fix or triage when the relevant area is next touched.

Only game problems belong here. Editor-only resource use is not one: the Editor's Mono heap growing to tens of
GB before it collects is expected on the 64 GB development machine. Do not log it.

This list holds open defects only; missing features and design gaps are plan stubs in `docs/plans/backlog/`. A
plan that fixes an entry deletes it here and names it on the plan's `**Fixes:**` line; the plan's Problem and Outcome
are the record. Older entries are in git history (`git log -S "<title>" -- docs/plans/known-bugs.md`).

**Priority** (owner, 2026-12-10): **P1** breaks or blocks what a player does; **P2** a slow or wrong experience a
player meets often; **P3** cosmetic, rare, or waiting on an owner check. Work P1 first, then P2, then P3.

**Confidence**:

- **[verified]** — read in the code, or observed in a log/profile during the session that recorded it.
- **[reported]** — carried from a plan doc or a sweep; plausible and cited, but not independently
  re-confirmed here. Verify before acting.
- **[blocked]** — diagnosed, but the fix needs information nobody has measured yet.

---

## P1 — breaks play

## P2 — slow or wrong, met often

### The life-support mod's monitor covers the top-right readouts and the tool rail (plan 2360) - [verified]

With `Kerbalism` on the native host, its vessel monitor (pressed from its rail button) is a layout area (`GUILayout.BeginArea`) that the mod
anchors at `Screen.width`. It is drawn on the screen layer, which the head places as given; the head keeps only mod windows left of the rail
(`ExternalGuiLayer.KeptOnScreen`). So the panel covers the top-right readouts and the rail. Two fixes would each change more than this mod.
Reporting `Screen.width` without the rail would move camera and pointer maths that read it. Treating a styled area as a window would change
clicks too. The vessel rows have no icons, and the second row reaches just past the panel's bottom. Harness: `PERIAPSIS_LS_BUTTON=Kerbalism
PERIAPSIS_LS_WINDOW=Kerbalism -harness life-support-flight -site pad` (`C:\tmp\2360-hr-s5d\life-support-window.png`).

### The life-support mod calls a first hop home "indirect" (plan 2360) - [verified]

With `Kerbalism` on the native host, a pod linked straight home reads `indirect_link`, not `direct_link`. The mod compares the first hop's
`CommNet.HopType` with the stock enum's value for home. The stand-in's `HopType.Home` is 0, and that is not the value the mod was built
against. The original's value could not be found from public material: the published API pages are gone, and reading the game's assembly is not
allowed. The link itself works (`KerbalismLifeSupportFlightTests.Comms_the_pod_is_linked_home`). With this one wrong, a relay's hop is
read the other way round as well. The data rate is 0 for a pod with only its internal antenna; that is the mod's rule.

### The life-support mod's habitat step throws once at a flight's first tick when the flight is resumed or booted straight in (plan 2360) - [verified]

With `Kerbalism` on the native host, `KERBALISM.VesselHabitatInfo.HabitatsUpdate` throws a `NullReferenceException` once in the flight's first tick
(from `Kerbalism.FixedUpdate`); later ticks are clean. Seen in the head (`-harness life-support-flight -site pad`) and in a test's resumed flight
(`KerbalismLifeSupportFlightTests.A_save_and_resume_keeps_the_supplies_and_the_crew_goes_on_breathing` allows this one); a flight entered from the
space centre does not throw. Ruled out: the loaded proto snapshot's missing tanks (filling them from the part did not change it). Left: the mod may
meet the vessel as unloaded in that tick (its unloaded habitat record does not check for the atmosphere tank), the shielding entry of its resource cache,
or the comfort settings instance. Also in the head only: `Experiment.OnStart` finds no `crewReport` experiment (a warning line per pod).

### Stage press with a 600-part craft: press frames of 20 to 130 ms (plans 2306, 2307, 2326) - [verified]

In `-harness launch` with `PERIAPSIS_LAUNCH_STAGE_EVERY=2` (601 parts, stock install), each stage press is followed by frames of 20 to 130 ms
wall (plan 2326, 12 runs; the spread between identical builds is as large as the values), of which `session-step` is 12 to 50 ms and `pose-nodes`
2 to 48 ms. `pw.nearby` (`DemoFreePlaySession.MaintainNearbyPhysics`, the debris and neighbour vessels at
full precision) is now 6 to 17 ms in those frames (plan 2307's Outcome has the runs). Still open, in `pw.nearby`: each debris piece's aero
sampling every tick (`nb.step-debris`, `db.integrate`, about 2 ms a frame) and the box-pair search of each piece against the primary
(`VesselPartCollision.DeepestContact`, about 0.2 ms a pair). Keep the debris physics exact. The rest of the press frame is `pose-nodes`: the debris pieces' posing in `others-update` (5 to 17 ms a press), and the per-part posing of every frame. The debris pieces' nodes are not built in the press frame: they take their parts from the handover stash (plan 2309). Plans 2308, 2309 and 2329 have the numbers and the next steps.

### Entering the space centre with mods: one frame of about 3 to 6 s (plans 2098, 2099, 2253, 2258, 2260, 2281, 2283, 2291) - [verified]

After plan 2253 the hub frame of a modded resume is 2.9 to 5.1 s (was 6.2 to 10 s); what is left is the native host's space-centre
scene start (`NativeModuleProvider.EnterScene` -> `StartScene`: the addons' Awake, the first world tick, the level events) in that one
frame. Inside its tick: a gen2 GC pause of 0.5 to 0.8 s (plan 2260: a budget-triggered gen2 on the main thread, after the tick's own
270 MB of allocation against a live heap of about 2.5 GB; a collection before the hub and a sustained-latency mode did not remove it), the mods' own
Start (FerramAerospaceResearch 0.8 to 1.0 s, KerbalEngineer 0.6 to 0.8 s; plan 2260 found no slow stand-in in our component lookups, the cost is
the mods' own allocation and work), and about 700 main-thread JIT compiles. The load before the hub allocates about 7.7 GB on the main thread
and spends 7 to 9 s in GC pauses (plan 2260, the same boot): the source of most of it is not yet identified. A first scene that is not the hub
(a flight or the editor started first) still starts the mods in one frame.

Plan 2281 split that frame (measured on origin/main fa482e41, `-harness boot`, the 58-mod set, `PERIAPSIS_MODHOST_NATIVE=1`; the
docs have the runs): 1.4 to 2.3 s on this machine (one run at 3.4 s under other agents' load, so the owner's 3 to 6 s is not
reproduced here). Of it, about 0.9 s is the mods' Start in the tick (FerramAerospaceResearch 0.45 s, KerbalEngineer 0.36 s, Kopernicus
0.06 s), about 0.35 to 0.5 s is SCANsat's `SCAN_UI_Loader` coroutine (about 0.25 s of it the main-thread decode of 4096 x 2048 RGB24 bundle
textures), and about 0.4 s is one budget gen2 pause whose trigger is FAR's `Start` (169 MB of the frame's 294 MB main-thread allocation).
Not kept (plan 2281): `LowLatency` around the frame (no gen2, but 1,709 gen0 collections and a 2.8 s frame), `TryStartNoGCRegion` (it
runs a blocking collection itself).
Plan 2283 named that allocation: it is `FARSettingsScenarioModule.Start`'s voxel chunk pool (FAR's own voxel budget, built before any part
exists; no stand-in feeds it; 173 MB in one run). Open: how to run the scene's Starts before the frame.

Plan 2291 (under the loading screen; `-harness loading`, the 58-mod set, three alternating pairs; the plan doc has the table): the screen is up
through this frame (its Start pass runs inside the load the screen drives, and the screen ends only after the hub is ready), so nothing hides
the freeze: the window keeps the screen's last picture. The hub frame is 1.9 to 2.1 s, and the frozen gap under the screen after the last
mod slice is 6.3 to 8.4 s. That gap is the hub frame plus about 5 s of the first load frame after it (the bodies' and the space centre's
set-up, the autosave; not attributed). Also under the screen, one mod unit, the planetary system's start, is one frame of 23 to 30 s in every
run: the longest frame of the load. Open: a yield and an attribution of that 5 s after the hub; the scene's Start pass (above).

Plan 2292 (the planetary system's start, `-harness loading`, 58 mods; the plan doc has the runs): the frame is one mod call, the Awake of
`Kopernicus.Injector` (`StartAddons` for the planetary-system startup), 26 to 33 s over seven runs. It allocates about 3.4 GB on the main
thread, and GC pauses are 43 ms of it, so it is not the collector. Inside it: fifteen `Texture2D.GetPixels32` copies (2.5 to 3.0 s, 1.8 GB),
the 3,651 components it adds (0.3 s apart from the Injector itself), no pixel reads, no object searches, no `Instantiate` time worth naming.
Plan 2295 (a CPU trace of the same step, 59 mods) placed the 29 s in the Injector's biome-map set-up
(`KopernicusCBAttributeMapSO.CreateMap`). Plan 2297 runs an `IJobParallelFor`'s indices on worker threads, which took that step from 13.7 to
14.4 s to 6.3 to 7.1 s over three alternating runs each.

### A modded cold start is about 31 to 35 s, with frames that stall (plans 1841, 2097, 2099, 2230, 2238, 2261) - [verified]

Owner's reading (2026-11-28, gaming PC, every test3 mod): 39 s to the space centre, with the loading screen standing at
"Entering space centre". On the dev machine (59-folder set, native host): the load is 32.9 to 35.1 s. What is still slow:
- The mod host's install call on the main thread is not the player's cost: in harness runs it is 25.2 and 25.4 s, of which 25.15 s is the
  copy of the mod folders into the run's protected overlay (`ModWriteOverlay.Seed`, called from the provider's constructor); on a player's
  path (no harness, no protected install) the same call is 83 ms (plan 2261, one run each). Only harness timings are slowed by it.
- The mods' start, about 11 s across about 170 announced loading frames; the longest single frames, besides the hub frame above:
  ReStock's start 0.44 s, the planetary-system addons' start 0.47 s, the menu's mods 0.3 s, a stock body's colour map
  decoded on the main thread when the worker has not reached it yet (Laythe's, 1.6 to 1.8 s on a busy machine; plan 2238
  made the decode row-parallel), Moho's map 0.4 s.
- The planet pack's elevation maps: about 10 s (bundle open 2.6 to 2.7 s, decode 1.3 to 1.8 s, 43 loads; plan 2238).
- 174 mod exceptions logged during the start (`ReflectionTypeLoadException`, `Kopernicus.Templates` initialiser,
  `ICommAntenna`, `PQS.relativeTargetPosition`). Plan 2261 could not reproduce the count (the harness report does not carry it); the logged
  groups are listed in plan 2274's doc.
- Two of nine runs of plan 2099 had a 10 to 20 s stall inside one unit; unexplained, probably machine noise, not reproduced.
- A modded boot allocates about 5.4 GB on the main thread before the hub (plan 2284: four runs, spread 13 MB; the 11.3 GB of plan
  2282 was a no-mod run's second hub entry after a flight, not the boot). Of it, about 2.5 GB is probed: `UnityFsContainer.Nodes`
  1.09 GB, `BundleTextures.Decode` 0.84 GB, the body readers on the main thread 0.40 GB. Not yet attributed to a site: about 3.0 GB, mostly
  byte and Color32 arrays (Color32 arrays are 1.26 GB; Kopernicus's pixel clones, about 416 MB by plan 2269, are one likely source).
- Open: a stack-level attribution of the main thread's remaining ~3.0 GB (plan 2284 names the probe's gap).
- Open: the modded boot's main-thread GC pause (4.5 to 6.3 s over four runs of one build) comes mostly from worker allocation during
  the session task's wait (about 560 gen0 collections with no main-thread allocation).
- Open: the hub window of `-harness hub` (no mods, the first entry to the second after a flight) allocates about 1.15 GB on the main
  thread: the space centre's tree build (`hub.pose.site`, 2 to 35 MB a frame for about 100 frames of the first entry) and the launch's
  craft build (99 MB in one frame). Plan 2290: no per-frame node walk is left in the flight (the walks are cached, plan 2285).
Not measured on a player's path: how much of the menu's read-ahead (config database 6.2 s, part catalogue 7.2 s, drag cubes
10.9 s, part models 11.2 s) a player who does not wait at the menu pays.

### Unloaded craft: which station-step path the mod's drop comes from (plan 2322) - [verified]
- Measured: a crewed craft beyond the load range, the station entered from flight, 600 s at 1,000x in 1 s steps (plan 2322's test): food
  0.0101816 of 0.0101562 expected, water 0.00672963 of 0.00671285. With the station step switched off entirely, the amounts do not drop on the return
  to the flight (food 1.7e-5, one flight second), so the mod does not catch up by elapsed time when the craft is next seen.
- With the scene tick left out (the unloaded mirror each step only), and separately with the mirror left out (the tick each step only), each still
  drops the same amount to 0.2 %. So the mod's drop follows the steps the host gives it; which of the mod's own calls takes it is not identified.

### TAC: a hibernated person does not return to Crew while their unloaded craft is refilled (plan 2331, narrowed by 2334)
- Measured (plan 2334): the unloaded mirror does write the sim's refilled tank into the craft's proto snapshot on each step (the snapshot reads the refill
  the next step, as the test `A_refilled_unloaded_craft_has_the_refill_in_its_proto_snapshot_after_one_step` checks). The mod still holds the person as a
  Tourist for 4,000 steps of 30 s while the craft stays unloaded, and returns them to Crew only once the craft is loaded (one switch, one step). So the
  return is not done by the mod while the craft is unloaded. Which of the mod's calls does the return is not identified.

### Hangar Extender: the hotkey is untested; the building's figures scale with it (plan 2340)
- The mod's hotkey (numpad `*`) reads `Event.current` in `Update`; whether the host's event reaches it there is not tested. The toolbar button works.
- With the building shown, the extend press scales the room's ambient figures with the building (they hang from the room's root object); the original keeps its crew figures at normal size.

### An EVA vessel stays listed after its kerbal dies in a ground crash until the player leaves it (plan 2331, narrowed by 2334)
- Measured: a kerbal on EVA who falls onto the ground (crash, `IsCrashed`) loses their crew (`LoseAllCrew`) and the EVA vessel stays listed with `Crew`
  null. Plan 2334: control moving on from it (`SwitchControlTo`) removes it, with the crash cleared. Still open: it stays listed while crashed. Removing it
  in the crash step clears `IsCrashed` through `ResetPrimaryCaches`, and EvaRagdoll442 and EvaVesselHit454 read that flag after the step; so the removal
  waits for the player. With no other vessel to switch to, it stays listed.

### TAC: food and water deaths on an unloaded craft are not tested (plan 2328)
- The craft dies of air toxicity first (CO2 at 80,000 s), so food and water cannot be reached without a CO2 control in the fixture.

### Realism set: a craft flight under RealHeat stalls in its first steps in the test host (plan 2359) - [reported]
- Measured in the test host, not in the game: with the realism set loaded, a Mk1 pod with a heat shield at 100 km (plan 2359's realism entry)
  sits in its first craft steps with low CPU and no step completing; the probe that steps a capsule at 60 km (`The_heating_hook_edits_the_flow`)
  stalls after about seven steps with the working set above 5 GB. With RealHeat's `multithreadedTempCurve = False` the probe never reports step 0.
  Whether the game does the same is not known. Diagnosis needed: a stack dump of the stalled test host.

## P3 — cosmetic, rare, or waiting on the owner

### Nuclear thermal engines: heat glow not driven, plume and deploy bits unchecked (plan 2345) - [verified]

- `FXModuleThrottleEffects` is inert (no stock part uses it), so the engines' two `ModuleColorChanger`s (`heatColor`, `throttleColor`) are not driven by
  the throttle; 8 engines of `KerbalAtomics`, 11 of Near Future Launch Vehicles and 3 of Near Future Propulsion carry it.
- A red-orange exhaust is drawn below the burning 1.25 m engine; whether it is the pack's own `MODEL_MULTI_PARTICLE` plume is not checked.
- The `ModuleDeployableEngine` shrouds and `ModuleJettison` fairings of these engines, the core `ModuleActiveRadiator`, and the cryogenic module's
  catch-up after a reload and sun-flux scaling are not measured.

### `B9PartSwitchFromDllTests.Fuel_switch_starts_and_switches_from_the_dll` fails in its class run (plan 2345) - [verified]

Run with the other tests of its class (`--filter FullyQualifiedName~B9PartSwitchFromDll`, without plan 2345's new case too) it fails: B9's
`B9TankSettings` logs "The tank type LiquidFuel already exists" (and LFO, OX, LF, LFOX, Xenon) as exceptions, so tank definitions loaded by an
earlier test of the process are loaded again. Not diagnosed whether the test or the host leaves the tank settings behind.

### Procedural Fairings: drag, shielding and the drag-time shape not measured (plan 2333)

The sides' shape in the editor is applied to the drawn part when the provider's mesh changes (after a load or an edit the provider is told of);
it is not checked while a part is being dragged. The sides' drag in flight, the base's shielding of the payload (`KzFairingBaseShielding`, which FAR's
patch removes anyway) and the drag cube the mod renders (`DragCubeSystem.RenderProceduralDragCube` returns an empty cube in the stand-in) are not
measured. A base started by the raw loader with nothing attached throws IndexOutOfRange in the mod's `CreateAutoStruts`.
A side the mod pushes off while it rests on the ground (staged on the pad) takes no push: the sim does not slide a resting piece, and a piece on rails
under 50 m is not re-elementised. In the editor the craft as drawn keeps the poses it was loaded with until it is saved or launched (the mod moves a
side to the base's connect node in the editor's ship; the draft takes that pose only then). The mod's ejection torque (`ejectionTorque`) is not checked.

### SCANsat's scaled-space texture path may need the scaled-space layer (plans 2237, 2241, 2275) - [reported]

`CameraRaster` skips layer 10 (scaled space) for every world camera. Plan 2275 ran `scansat-flight` with the big map's Projection
checkbox ticked at 22 s and its body changed to Mun at 30 s (`SCANmap.setBody`): no render-texture camera drew (zero `[camera-diag]`
lines in four runs), no `Graphics.Blit` or `Texture2D.ReadPixels` call reached the stub (counted by `CameraRaster.NoteCopy`), and the
five stub cameras all had no target. So `CacheScaledSpaceTexture` is still not reached. Open: which SCANsat action runs it, and whether
its copy through `Blit` matters (the stub's `Blit` and `ReadPixels` are still no-ops).

### Kerbal Attachment System: what the links do not simulate (plans 1751, 2126, 2302, 2305, 2310) - [verified]

Links are point masses. Each craft's spin is one scalar inertia (not a tensor), and a joint between two parts of one craft
is no link (the craft is one rigid body, so a strut inside it is rigid already; a flexible joint inside one craft does not spring, plan 2302's
decision, not measured in a flight). A linear limit's spring and damper act between two craft for braces and pipes (plan 2302); a winch
cable stays hard on purpose (its length is the winch's, and a soft held hook does not reel in), so a winch's own spring is not read. A joint
drive's position spring (`xDrive` and the others) is not read yet (every KAS joint probed had zero). A twist limit's spring (the angular X spring, plan 2310) is read in torque per radian, a unit assumed and not probed (no KAS joint sets one). KAS's own `.mu` model prefabs and the EVA construction hooks are not looked into. The
telescopic pipe's null prefab throws in the bare test host that has no model hook (`Kas_parts_tick_on_the_pad_without_logged_exceptions`),
not in a flight. Not measured on resume (plans 2254, 2257): a link in a save written before the flight id was kept or before plan
2257 (its rigid rest is the centre-to-centre distance), a rope between two parts with no rest given (it still measures between the
centres), and a link to a part of a vessel beyond the 2.5 km load range.

### The behavioural observation queue is unrun - [reported]

`docs/observations/QUEUE.md` is entirely unrun (`docs/00-project-plan.md` §6 and §8), and it has grown (`Q-01-craft-root`,
`Q-01-staging-cache`, `Q-01-stage-order`, `Q-01-staging-enabled`). It blocks the atmosphere density profile, the terrain elevation
scale and the `attachRules` gate: the editor's attach gate is a guess (`docs/00-project-plan.md` §10 item 32;
`docs/plans/017-editor-catalogue-and-attach.md:344`), so it may let a player build a craft the original would reject, or the reverse.
