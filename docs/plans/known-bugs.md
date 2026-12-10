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

### Kerbal Attachment System: a tow bar at 2.0 m loses its link on resume (plans 2254, 2257) - [verified]

A tow bar (`KAS_TB60`) linked with its port 2.0 m away saves linked (`persistedLinkLength` 1.453 m, inside its 0.78 to 1.68 m
range) but on resume KAS logs `Cannot create joint:` (KAS passes no reason) at the first step and no link is made. The same pair
at 1.2 m restores, and so does the winch pair in orbit (plan 2254). Being worked on in plan 2257. Not measured: a link in a save
written before the flight id was kept, and a link to a part of a vessel beyond the 2.5 km load range at the resume.

## P2 — slow or wrong, met often

### Entering the space centre with mods: one frame of 2.3 to 4.8 s (plans 2098, 2099, 2253, 2258) - [verified]

After plan 2253 the hub frame of a modded resume is 2.9 to 5.1 s (was 6.2 to 10 s); what is left is the native host's space-centre
scene start (`NativeModuleProvider.EnterScene` -> `StartScene`: the addons' Awake, the first world tick, the level events) in that one
frame. Being worked on in plan 2258. A first scene that is not the hub (a flight or the editor started first) still starts the mods in one frame.

### A modded cold start is about 31 to 35 s, with frames that stall (plans 1841, 2097, 2099, 2230, 2238) - [verified]

Owner's reading (2026-11-28, gaming PC, every test3 mod): 39 s to the space centre, with the loading screen standing at
"Entering space centre". On the dev machine (59-folder set, native host): the load is 32.9 to 35.1 s. What is still slow:
- The mod host's install on the main thread, 4.3 s.
- The mods' start, about 11 s across about 170 announced loading frames; the longest single frames, besides the hub frame above:
  ReStock's start 0.44 s, the planetary-system addons' start 0.47 s, the menu's mods 0.3 s, a stock body's colour map
  decoded on the main thread when the worker has not reached it yet (Laythe's, 1.6 to 1.8 s on a busy machine; plan 2238
  made the decode row-parallel), Moho's map 0.4 s.
- The planet pack's elevation maps: about 10 s (bundle open 2.6 to 2.7 s, decode 1.3 to 1.8 s, 43 loads; plan 2238).
- 174 mod exceptions logged during the start (`ReflectionTypeLoadException`, `Kopernicus.Templates` initialiser,
  `ICommAntenna`, `PQS.relativeTargetPosition`).
- Two of nine runs of plan 2099 had a 10 to 20 s stall inside one unit; unexplained, probably machine noise, not reproduced.
Not measured on a player's path: how much of the menu's read-ahead (config database 6.2 s, part catalogue 7.2 s, drag cubes
10.9 s, part models 11.2 s) a player who does not wait at the menu pays.

## P3 — cosmetic, rare, or waiting on the owner

### Kerbal Inventory System: the portrait's head is too large (plans 2128, 2236, 2237, 2239) - [diagnosed]

The person's inventory portrait now shows the helmet and visor from the front, centred (plan 2239). The head fills the frame: its
helmet is about 0.6 m across in KIS's fixed 0.7 m orthographic picture. The original's head is small, so the figure's scale or the
camera differs; the install data does not say which. Owner check in `owner-test-list.md`.

### Kerbal Inventory System: does a container's window close beyond 3 m? (plans 2243, 2246) - [reported]

The native host runs KIS's own rule unchanged: the window closes unless a pick-up module of the active vessel is within the
container's `maxDistance` (3 m). Whether the original closes it the same way is an owner question (`owner-test-list.md`).

### A maximised window's picture is drawn below the window's pixels (plan 2229) - [reported]

The 3D view is drawn at the window's pixels times the render scale, which the quality preset sets (Medium 77 %, Low 59 %, Medium
by default on an integrated GPU; High 100 %). The original draws at the window's pixels. Whether the default should change is a
GPU-cost owner call (`owner-test-list.md`).

### SCANsat's scaled-space texture path may need the scaled-space layer (plans 2237, 2241) - [reported]

`CameraRaster` skips layer 10 (scaled space) for every world camera. No SCANsat picture measured so far is drawn by a camera, but
`SCANsat.dll` references `set_targetTexture`, `Blit` and `ReadPixels` next to `CacheScaledSpaceTexture`, and no harness scenario
reaches that path. The stub's `Graphics.Blit` is a no-op (`modhost/Stubs/UnityEngine.CoreModule/Camera.cs`). Check: a run that
opens the big map's projection or changes a body, with `PERIAPSIS_CAMERA_DIAG=1`.

### Kerbal Attachment System: what the links do not simulate (plans 1751, 2126) - [verified]

Links are point masses: a joint's angular limits, springs and dampers are not simulated, and a joint between two parts of one craft
is no link (the craft is one rigid body). KAS's own `.mu` model prefabs and the EVA construction hooks are not looked into. The
telescopic pipe's null prefab throws in the bare test host that has no model hook (`Kas_parts_tick_on_the_pad_without_logged_exceptions`),
not in a flight.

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
