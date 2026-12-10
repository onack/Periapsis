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

### M2X ESTOC and M2X Zephyr rest tail-down on the runway (plans 2266, 2270, 2272) - [reported]

Game path, stock install: M2X ESTOC (16.5 degrees) and M2X Zephyr (20.1) settle with the nose gear clear of the runway, on the tail hull.
Their centre of mass lies 1.6 m behind the main gear, from the craft file's own positions and masses (`2272-runway-craft-settle.md`), so
this may be the right physics for these craft. Open: whether the original keeps them level on all their wheels (owner check).

### Entering the space centre with mods: one frame of about 3 to 6 s (plans 2098, 2099, 2253, 2258) - [verified]

After plan 2253 the hub frame of a modded resume is 2.9 to 5.1 s (was 6.2 to 10 s); what is left is the native host's space-centre
scene start (`NativeModuleProvider.EnterScene` -> `StartScene`: the addons' Awake, the first world tick, the level events) in that one
frame. Inside its tick: a gen2 GC pause of 0.5 to 0.8 s (plan 2260: a budget-triggered gen2 on the main thread, after the tick's own
270 MB of allocation against a live heap of about 2.5 GB; a collection before the hub and a sustained-latency mode did not remove it), the mods' own
Start (FerramAerospaceResearch 0.8 to 1.0 s, KerbalEngineer 0.6 to 0.8 s; plan 2260 found no slow stand-in in our component lookups, the cost is
the mods' own allocation and work), and about 700 main-thread JIT compiles. The load before the hub allocates about 7.7 GB on the main thread
and spends 7 to 9 s in GC pauses (plan 2260, the same boot): the source of most of it is not yet identified. A first scene that is not the hub
(a flight or the editor started first) still starts the mods in one frame.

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
- The boot allocates about 7.8 GB on the main thread before the hub, with a 6 to 7 s cumulative GC pause (plan 2269). The
  shared asset file's 527 MB whole-file read, the TypeTree parse copies (about 600 MB) and Kopernicus's pixel clones (about
  416 MB) are the largest open sites; branch 2269-boot-allocations (not merged) lowers the allocation by about 2.1 GB and does not lower the pause.
Not measured on a player's path: how much of the menu's read-ahead (config database 6.2 s, part catalogue 7.2 s, drag cubes
10.9 s, part models 11.2 s) a player who does not wait at the menu pays.

### FerramAerospaceResearch: its settings do not save, and its exposure renderer throws when a craft is removed (plan 2274) - [verified]

Every scenario save of a modded game logs `NullReferenceException` at `FerramAerospaceResearch.Threading.MainThread.StartCoroutine` (from
`FARDebugAndSettings.SaveConfigs` via `FARSettingsScenarioModule.OnSave`), so FAR's settings node is not written into the save. The mod's
`MainThread` instance is null at that point: the object is made with `AddComponent` and `DontDestroyOnLoad` (both stood in), and the addon that
makes it has not been identified. Also logged at each craft's `OnDestroy` and at quit: `FARAeroComponents.VehicleExposure.OnDestroy` ->
`Geometry.Exposure.Renderer.ReleaseUnmanagedResources` NRE. Not a stand-in gap that was confirmed; plan 2274's loading run shows both.

### Firespitter biplane gear wheel: the wheel spec test fails (plan 2273) - [reported]
`FirespitterWheelFromDllTests.Biplane_gear_wheel_collider_gives_its_wheel_spec` is the one failure of the install-backed ModHost run
on the private corpus copy (292 passed, 8 skipped, 1 failed of 301, plan 2273 run). Not diagnosed; it is not a corpus write.

## P3 — cosmetic, rare, or waiting on the owner

### Kopernicus logs "No main menu object!" at each start (4 to 6 lines; plan 2274) - [reported]

Kopernicus's `MainMenuFixer` (Awake and Start) finds no stock main-menu object, because the menu is not the stock scene. A stand-in gap (the menu object the
stand-in does not provide). Its effect on the bodies is not checked.

### Kerbal Inventory System: the portrait's head is too large (plans 2128, 2236, 2237, 2239) - [diagnosed]

The person's inventory portrait now shows the helmet and visor from the front, centred (plan 2239). The head fills the frame: its
helmet is about 0.6 m across in KIS's fixed 0.7 m orthographic picture. The original's head is small, so the figure's scale or the
camera differs; the install data does not say which. Owner check in `owner-test-list.md`.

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

### Modded part visuals: 13 DMagic parts draw the placeholder cube (plan 1472) - [reported]

They name a model in `UniversalStorage/Parts/US_1M110_Wedge_ScienceBay`, a folder the modded copy does not have (a dependency of that
part group). Nothing to change unless the dependency is meant to be optional.

### Sound that is still missing - [data missing]

No data file names a clip for crew and EVA (jetpack, footsteps; Q-29-clips) or for the 104 `EFFECTS` groups no module names
(`docs/29` section 8 question 2; `docs/observations/OBS-2026-11-03-embedded-audio-clip-bindings.md`). No occlusion. These stay undone
while the install holds no data to take them from.

### The behavioural observation queue is unrun - [reported]

`docs/observations/QUEUE.md` is entirely unrun (`docs/00-project-plan.md` §6 and §8), and it has grown (`Q-01-craft-root`,
`Q-01-staging-cache`, `Q-01-stage-order`, `Q-01-staging-enabled`). It blocks the atmosphere density profile, the terrain elevation
scale and the `attachRules` gate: the editor's attach gate is a guess (`docs/00-project-plan.md` §10 item 32;
`docs/plans/017-editor-catalogue-and-attach.md:344`), so it may let a player build a craft the original would reject, or the reverse.
