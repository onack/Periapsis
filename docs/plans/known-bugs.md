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

### The pad sweep counts mod craft whose parts are missing (plans 2266, 2270, 2272) - [verified]

The reference install's `Ships/SPH` holds eight `M2X *.craft` files (dated 2025-08-23) from the Mk2 Expansion mod, whose parts
(`M2X.ESTOC`, `M2X.Precooler`, ...) are not in its `GameData` (only `Squad` and `SquadExpansion`). The original refuses to load them
("parts missing", owner, 2026-12-11). Our sweep (`PadSettleSweepTests`, "59 stock craft") loaded them anyway, so the M2X ESTOC and
Zephyr tail-down rests (16.5 and 20.1 degrees) were measured on craft with parts dropped: that is why their centre of mass read behind
every wheel. Open: the sweep (and the game's craft load) must treat a craft with unknown parts as the original does, refuse or skip
it and say so, and the sweep's denominator must count only craft whose parts all exist.

### Entering the space centre with mods: one frame of about 3 to 6 s (plans 2098, 2099, 2253, 2258, 2260, 2281) - [verified]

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
runs a blocking collection itself), and a row-parallel RGB24 decode (main-thread decode 0.4 s to under 0.01 s, frame unchanged within noise).
Plan 2283 named that allocation: it is `FARSettingsScenarioModule.Start`'s voxel chunk pool (FAR's own voxel budget, built before any part
exists; no stand-in feeds it; 173 MB in one run). Open: how to run the scene's Starts before the frame.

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
- Open: the hub's flight allocates about 11 GB on the main thread over one scenario (Godot node-tree enumeration: iterators over
  `GetChildren()` and their collections, about 5.3 GB); its caller is not yet identified.
Not measured on a player's path: how much of the menu's read-ahead (config database 6.2 s, part catalogue 7.2 s, drag cubes
10.9 s, part models 11.2 s) a player who does not wait at the menu pays.

## P3 — cosmetic, rare, or waiting on the owner

### Kerbal Inventory System: the portrait's visor hides the face (plans 2128, 2236, 2237, 2239) - [reported]

The person's inventory portrait shows the helmet and visor from the front, centred (plan 2239). Owner, 2026-12-11, against the
original: size and framing are fine, but ours shows no head, only the helmet. The visor should be partly transparent, with the face
seen through it. Likely the visor material is drawn opaque, or the head is not drawn in the portrait render.

### Kerbal Inventory System: does a container's window close beyond 3 m? (plans 2243, 2246) - [reported]

The native host runs KIS's own rule unchanged: the window closes unless a pick-up module of the active vessel is within the
container's `maxDistance` (3 m). Whether the original closes it the same way is an owner question (`owner-test-list.md`).

### SCANsat's scaled-space texture path may need the scaled-space layer (plans 2237, 2241, 2275) - [reported]

`CameraRaster` skips layer 10 (scaled space) for every world camera. Plan 2275 ran `scansat-flight` with the big map's Projection
checkbox ticked at 22 s and its body changed to Mun at 30 s (`SCANmap.setBody`): no render-texture camera drew (zero `[camera-diag]`
lines in four runs), no `Graphics.Blit` or `Texture2D.ReadPixels` call reached the stub (counted by `CameraRaster.NoteCopy`), and the
five stub cameras all had no target. So `CacheScaledSpaceTexture` is still not reached. Open: which SCANsat action runs it, and whether
its copy through `Blit` matters (the stub's `Blit` and `ReadPixels` are still no-ops).

### Kerbal Attachment System: what the links do not simulate (plans 1751, 2126) - [verified]

Links are point masses: a joint's angular limits, springs and dampers are not simulated, and a joint between two parts of one craft
is no link (the craft is one rigid body). KAS's own `.mu` model prefabs and the EVA construction hooks are not looked into. The
telescopic pipe's null prefab throws in the bare test host that has no model hook (`Kas_parts_tick_on_the_pad_without_logged_exceptions`),
not in a flight. Not measured on resume (plans 2254, 2257): a link in a save written before the flight id was kept or before plan
2257 (its rigid rest is the centre-to-centre distance), a rope between two parts with no rest given (it still measures between the
centres), and a link to a part of a vessel beyond the 2.5 km load range.

### Sound that is still missing - [data missing]

No data file names a clip for crew and EVA (jetpack, footsteps; Q-29-clips) or for the 104 `EFFECTS` groups no module names
(`docs/29` section 8 question 2; `docs/observations/OBS-2026-11-03-embedded-audio-clip-bindings.md`). No occlusion. These stay undone
while the install holds no data to take them from.

### The behavioural observation queue is unrun - [reported]

`docs/observations/QUEUE.md` is entirely unrun (`docs/00-project-plan.md` §6 and §8), and it has grown (`Q-01-craft-root`,
`Q-01-staging-cache`, `Q-01-stage-order`, `Q-01-staging-enabled`). It blocks the atmosphere density profile, the terrain elevation
scale and the `attachRules` gate: the editor's attach gate is a guess (`docs/00-project-plan.md` §10 item 32;
`docs/plans/017-editor-catalogue-and-attach.md:344`), so it may let a player build a craft the original would reject, or the reverse.
