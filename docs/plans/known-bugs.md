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

None open.

## P2 — slow or wrong, met often

### Stage press with a 600-part craft: press frames of 38 to 69 ms (plans 2306, 2307) - [verified]

In `-harness launch` with `PERIAPSIS_LAUNCH_STAGE_EVERY=2` (601 parts, stock install), each stage press is followed by frames of 38 to 69 ms
wall, of which `session-step` is 12 to 31 ms. `pw.nearby` (`DemoFreePlaySession.MaintainNearbyPhysics`, the debris and neighbour vessels at
full precision) is now 6 to 17 ms in those frames (plan 2307's Outcome has the runs). Still open, in `pw.nearby`: each debris piece's aero
sampling every tick (`nb.step-debris`, `db.integrate`, about 2 ms a frame) and the box-pair search of each piece against the primary
(`VesselPartCollision.DeepestContact`, about 0.2 ms a pair). Keep the debris physics exact. The rest of the press frame is `pose-nodes`: the handover `Settle` (2 to 8 ms, the engine's subtree moves; a `Reparent` call is no cheaper), the visibility apply of a part whose shroud changes at a decoupler press (4 to 5 ms, `PartVisibility.ApplyObjects`' name walks of the model), the debris pieces' posing in `others-update` (5 to 17 ms a press), and the per-part posing of every frame. The debris pieces' nodes are not built in the press frame: they take their parts from the handover stash (plan 2309). Plans 2308 and 2309 have the numbers and the next steps.

### First explosion: one frame of 65 to 110 ms (plan 2306) - [verified]

The first `DestructionEffects.Spawn` in a session spends 60 to 75 ms in the first `new CpuParticles3D` (`Particles()`); later spawns cost about
1 ms. Not the picture (the smoke picture is now read at scene build), and a throw-away particle node at scene build did not move it. Open: the cause.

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

### Unloaded craft: its crew never dies when its supplies run out (plan 2318) - [verified]
- Measured: a crewed pod beyond the load range, TAC's processing on, 70,000 s at 1,000x in 10 s steps. Food fell to 5.7e-5 of 1.10, water to 8.0e-5 of 1.00,
  charge to 0.09 of 272. The crew member stayed aboard (one person), and the record in the proto part stayed `Assigned`, not `Dead` or `Missing`.
- The sim is not told of a loss for an unloaded craft: `ApplyExternalCrewLosses` now visits every craft with the key, but the host reports losses only
  from loaded stand-in parts (`CollectCrew`). Nothing in the host reads a death off a proto part.
- TAC's death path for an unloaded craft is not identified: its `ConsumeResources` runs for the unloaded record (gated by the processing setting), and
  the crew did not die in 70,000 s. Whether the original kills the crew of a craft out of range is unknown (owner list, plan 2318).

### Unloaded craft: no life-support processing in the space centre or the tracking station (plan 2318) - [reported]
- `ClockStepOutsideFlight` (plan 2080) skips the whole external step in those scenes, so TAC does not run for an unloaded craft while time passes there.
  Not investigated beyond that gate.

## P3 — cosmetic, rare, or waiting on the owner

### SCANsat's scaled-space texture path may need the scaled-space layer (plans 2237, 2241, 2275) - [reported]

`CameraRaster` skips layer 10 (scaled space) for every world camera. Plan 2275 ran `scansat-flight` with the big map's Projection
checkbox ticked at 22 s and its body changed to Mun at 30 s (`SCANmap.setBody`): no render-texture camera drew (zero `[camera-diag]`
lines in four runs), no `Graphics.Blit` or `Texture2D.ReadPixels` call reached the stub (counted by `CameraRaster.NoteCopy`), and the
five stub cameras all had no target. So `CacheScaledSpaceTexture` is still not reached. Open: which SCANsat action runs it, and whether
its copy through `Blit` matters (the stub's `Blit` and `ReadPixels` are still no-ops).

### TAC's Life Support Monitoring window: the footer label is drawn outside the window (plan 2316) - [verified]

The mod's "TAC Life Support v0.18.0" label is at y 347 in a 300 px window, so it is drawn over the navball below the window's frame
(`life-support-window.png` in plan 2316's run). Whether the head clips or sizes the window to the mod's content, or the mod's own layout
is larger than its window, is not checked.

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

### TAC Life Support: a kerbal's EVA suit does not hold the supplies (plan 2317) - [reported]

On going EVA the host makes the suit's life-support resources (the seven from the kerbal prefab, with their maxima) and TAC's `onCrewOnEva`
runs, but the suit's amounts stay at zero. In one probe the craft lost exactly the suit's maxima (Food 0.366, Water 0.242, Oxygen 37.0,
ElectricCharge 91.8), in another run it lost all its Food, so the transfer is not reliable in the host yet. The return on boarding is not
verified: the sim refuses the boarding at the ladder ("moving too fast relative to the vessel"), so `onCrewBoardVessel` was not reached. The
EVA death rule (what the suit does when its supplies run out) is not run. Not checked: whether a kerbal on EVA is a `knownCrew` record that the
mod consumes against.

### A flight from the main menu passes the space centre only when TAC is loaded (plan 2317) - [verified]

In the original a game always enters the space centre before a flight, so the space centre's addons have run. Plan 2317 makes the native
host tick the space centre first, but only when `TacLifeSupport` is loaded (`HasTacLifeSupport`): with the tick for every mod set, seven
other mod tests failed (SystemHeat reactor, SCANsat coverage round trip, Near Future curved panel, the sixteen-mod career round trip, the KAS
tow bar resume, the flight computers' pod modules, the DeployableEngines lift fan). So entering the space centre then the flight breaks
state those mods keep, which the original does not. Open: what the space-centre tick leaves behind for those mods; then drop the TAC gate.

### The behavioural observation queue is unrun - [reported]

`docs/observations/QUEUE.md` is entirely unrun (`docs/00-project-plan.md` §6 and §8), and it has grown (`Q-01-craft-root`,
`Q-01-staging-cache`, `Q-01-stage-order`, `Q-01-staging-enabled`). It blocks the atmosphere density profile, the terrain elevation
scale and the `attachRules` gate: the editor's attach gate is a guess (`docs/00-project-plan.md` §10 item 32;
`docs/plans/017-editor-catalogue-and-attach.md:344`), so it may let a player build a craft the original would reject, or the reverse.
