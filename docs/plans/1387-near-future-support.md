# Plan 1387: what the Near Future packs need from a generic mod layer (investigation)

**Branch:** `1387-near-future-census`
**Kind:** investigation only. No sim or head code changed. One census instrument: `docs/analysis-tools/installprobes/ModCensus.cs`
(`dotnet run --project docs/analysis-tools/installprobes -- <install> mod-census`).
**Builds on:** `docs/12`, plans 623, 624, 625, 629, 659, 660, 663, 669, 673, 678, 679 (patcher, config database, B9 part switch, unknown modules inert).

## 0. Provenance and the owner's rules

- Corpus: a temp copy of the reference install with these installed through CKAN: Near Future Aeronautics, Construction, Electrical, Exploration,
  Launch Vehicles, Propulsion, Solar, Spacecraft, Props; dependencies B9PartSwitch, CommunityResourcePack, DeployableEngines, DynamicBatteryStorage,
  ModuleManager 4.2.3, SystemHeat, WildBlueIndustries (kerbal actuators). Read only. Numbers below are from this copy and this build (main at 6151add4).
- Owner decision 2026-11-02: public information may be used, including published MIT source on GitHub and wikis. **No DLL was decompiled or opened.**
  In this investigation no mod source file was read either: the fetches of the public repository pages (below) returned only feature lists, so every
  module description is `[C]` for the config keys it reads (shipped config text) and `[H]` for what it does. Where the published source would settle a `[H]`
  it is marked "SRC".
- Pages read (2026-11-02): https://github.com/post-kerbin-mining-corporation/SystemHeat/wiki (loops, nominal temperature, parts add or remove heat per loop);
  https://github.com/post-kerbin-mining-corporation/NearFutureElectrical , .../NearFuturePropulsion , .../DeployableEngines (all: code MIT, copyright Chris
  Adderley; art `.dds .png .mu` all rights reserved, so models and textures stay read-only corpus, never copied); https://github.com/blowfishpro/B9PartSwitch/wiki
  (switchable: resources, models, stack nodes, heat tolerance, surface attach, crash tolerance; mass and cost; modules `ModuleB9PartSwitch`,
  `ModuleB9DisableTransform`, `ModuleB9AssignUiGroups`); https://github.com/snjo/Firespitter (plane and helicopter part modules; docs at the links it names;
  licence: reuse with credit, no redistribution of the whole pack). Pages that 404 or had no content: ReStock and Kerbal Engineer repository guesses, CKAN-meta
  (no dependency counts): the ReStock, Firespitter, EVE and KER rows in section 7 are `[H]` from general knowledge and say so.
- Art is not ours: nothing from the packs enters this repo.

## 1. Parse census (denominators)

| Item | Result |
|---|---|
| `.cfg` in the mod folders (NF 827 + B9 11 + CRP 9 + DBS 7 + SystemHeat 14 + WBI 2) | **870**; parsed **868**, failed **2** |
| failure 1 | `NearFutureLaunchVehicles/Localization/ja.cfg`: unquoted/odd text at 746-756 inside a `@PART[...]` localisation patch ("Unclosed node") |
| failure 2 | `NearFutureSolar/Localization/it-it.cfg`: a bare `it-it` token and a brace with no node name at lines 4-5 |
| effect of the 2 | none for play (non-English language files; the English files parse); both are the original reader being more tolerant than ours (`[H]`, SRC: the config grammar of the original) |
| `.mu` models | **771**; byte-exact **657 (85.2 %)**; failed **114** |
| failed `.mu`, kind 1 | **111** `unrecognised file-level token after the objects` (143-183 bytes unconsumed): **all under `FX/`**, the particle meshes named by `MODEL_MULTI_PARTICLE` (plume core, glow, shock, RCS puffs). Tail is a material block with a particle shader (`KSP/Particles/Additive`-style, `_TintColor`, `_MainTex`, `_InvFade`) then a texture name: a material layout `docs/02` does not yet cover `[H]` |
| failed `.mu`, kind 2 | **3** `object nesting depth exceeded`: `nfex-antenna-reflector-{large,huge,giant}-1.mu`, the models of three **parts** (0.4 to 3.4 MB left unread): our depth limit, not a corrupt file `[H]` |
| parts naming a failed `.mu` | 3 as `MODEL` (above), **70** as an effect `modelName` (plumes) |
| textures | **865** (`.dds` 800+, `.png` 44, `.tga` 3): **865 of 865** have a valid file header (magic check only, not decoded). Resolved by plan 629's `PartAssetResolver` |
| explicit `MODEL` nodes of mod parts | 438; **0** missing files; 30 parts have several `MODEL` nodes |
| other file types | `.wav` 22, `.ogg` 3, `.dll` 11 (not read), `.xml`, `.dat`, `.txt`, `.version`, `.md` |

Parts: **391** mod parts enter the catalogue (NF 386 + SystemHeat 3 + WBI 2; NFProps ships props, not parts).

## 2. ModuleManager

Census of the patch dialect (`DialectCensus`, 105 patch files, 604 top-level statements, 3,773 node statements, 10,491 value statements):
**604 of 604 top-level statements use only constructs the patcher supports; 0 malformed; 0 skipped; 0 items skipped.** Constructs seen:
node add 2,654, edit 771, delete `!` 257, edit-or-create `%` 79, copy `+` 8; value add 9,512, edit 630, `%` 348; name patterns (wildcard 62,
alternatives 28), `:HAS` (node 18, no-node 13, value 38, nested 4), `:NEEDS` 547 (negated 29, or 1, path 9), `:FOR` 503 / default 65 / `:AFTER` 36,
`*= /= -=` 83, regex `^=` 2, `#$...$` variable references 117, `,*` node index 7, `key[N]` 6.

Result of applying (604 statements, 279 ms): **87 applied** (42 of them matched nothing), **517 gated off** by `:NEEDS` (mods not installed:
CommunityTechTree 210, Waterfall 69, VABOrganizer 63, CryoTanks 29, ConnectedLivingSpace 26, RasterPropMonitor 23, ModularFuelTanks 14, FAR 9,
ReStock 6, other), 379 nodes changed.
The 42 zero-match statements all trace to a mod that is absent (USI reactors 18, ReStock radiators 17 patched by SystemHeat without a `:NEEDS`, xenon
tanks of another pack 2, ReStock antennas 2, a CCK filter 1) **except one `[H]`**: `NearFuturePropulsion/Patches/NFPropulsionTweakPatch.cfg:77`,
`@PART[ionEngine,ionArgon-*,...]:AFTER[...]`, a **comma separated name list** that matched nothing. If the original reads `,` as alternatives (SRC: ModuleManager
syntax page / source), our applier does not (the statement only multiplies thrust, power and Isp by user settings that default to 1, so nothing is lost today).
Constructs `docs/40` says we do not apply (`|` rename, `+k`/`$k` value copy, `#` node copy, node paths, numeric `:HAS`): **0 uses** in these packs.
**Patches affected by an unsupported construct: 0 of 604.**

One defect found in our own rule, not the patcher: `ModuleSupport` (plan 663) calls a module *known* if any stock-folder part declares it **after
patching**, so a plugin module that a pack patches onto a stock part becomes "known" and the pack's own parts using it stop being listed inert. In
this install: `ModuleSystemHeat` (6 stock parts), `ModuleSystemHeatColorAnimator` (6), `ModuleSystemHeatRadiator` (6), `ModuleAntennaFeed` (5),
`ModuleDataTransmitterFeedeable` (5). The plan 663 report therefore under-lists 5 modules, and 18 antenna parts and 12 SystemHeat parts look supported.
(Section 3 and 5 use the corrected sets.) Fix is one line: read the stock set from the unpatched trees (follow-up F1).

## 3. Modules

Known (stock or reimplemented, and also used by the packs, parts in brackets): `ModuleCargoPart` (196), `ModuleB9PartSwitch`/`ModuleB9PartInfo` (187),
`ModuleColorChanger` (63), `ModuleTestSubject` (54), `ModuleEnginesFX` (47), `ModuleGimbal` (35), `ModuleRCSFX` (33), `ModuleDeployableSolarPanel` (29), `ModuleJettison` (27),
`ModuleSurfaceFX` (22) and about 45 more stock modules (command, reaction wheel, SAS, docking node, wheels, alternator, converter, generator, cargo bay,
fairings, inventory...), `MultiModeEngine` (11), `FXModuleAnimateThrottle` (15), `ModuleAnimateHeat` (6), `ModuleCoreHeat` (2).

**Unsupported, inert today.** DLL names are by the plugin folder the module's parts ship beside; "which DLL defines it" is `[H]` where two plugins are
possible (SRC would settle it). Parts are counted once per module; sets overlap.

| Module | Parts | Folder / DLL (`[H]`) | What it does (`[C]` keys, `[H]` meaning) | Loses without it |
|---|---|---|---|---|
| `FXModuleThrottleEffects` | 29 | NF Propulsion/Aeronautics (own plugin) | `fxModuleNames`, `responseSpeed`, `dependOnThrottle`: drives named `ModuleColorChanger`/animations from engine throttle | heat-glow of nozzles only (cosmetic) |
| `ModuleSystemHeat` | 12 | `SystemHeat.dll` | one per heat loop: `moduleID`, temperature of a part's loop | needed by reactors, radiators, converters (below) |
| `ModuleSystemHeatFissionReactor` | 8 | `SystemHeat.dll` or `NearFutureElectrical.dll` | reactor: `HeatGeneration` curve (kW over throttle), `NominalTemperature`, `CriticalTemperature`, `CoreDamageRate`, `CurrentPowerPercent`, `MinimumThrottle`, power out | **no power, no heat**: the part is a dead block |
| `ModuleSystemHeatFissionFuelContainer` | 12 | same | fuel (EnrichedUranium) and depleted fuel storage tied to the reactor | reactor refuel/reprocess |
| `ModuleMultiJettison` | 8 | NF Electrical | jettison several transforms (reactor shielding) | cosmetic |
| `ModuleAdvancedLookAtConstraint` | 11 | NF Launch Vehicles | look-at constraint with offsets (engine nozzle/actuator linkage) | animation (parts sit unlinked) |
| `RadioactiveStorageContainer` | 10 | NF Electrical | stores `DepletedFuel`/waste, radiation hazard | storage rules, hazard |
| `FissionReactor` / `FissionGenerator` / `ModuleCoreHeatNoCatchup` / `ModuleUpdateOverride` | 6 (same 6 parts) | NF Electrical (legacy, pre-SystemHeat) | older reactor stack: reactor, generator, core heat without catch-up, update ordering override | the 6 legacy reactor parts have no power |
| `ModuleRCSEmissive` | 7 | NF Propulsion | RCS block glow | cosmetic |
| `ModuleAntennaFeed`, `ModuleDataTransmitterFeedeable` | 18 (+5 stock parts patched) | NF Exploration | antenna reflector feeds: a feed on a dish raises the dish's range/strength (`[H]`) | antenna combining; the feed is a plain antenna |
| `ModuleDeployableReflector` | 6 | NF Exploration | deploy animation of reflector dishes | animation; models of 3 also fail to read (section 1) |
| `ModuleCurvedSolarPanel` | 4 | `NearFutureSolar.dll` | `PanelTransformName`, `TotalEnergyRate`, `ResourceName`, `Deployable`, `DeployAnimation`: a curved panel whose output depends on the transform's sun angle | **no electricity** (stock `ModuleDeployableSolarPanel` is not on the part) |
| `DischargeCapacitor` | 5 | NF Electrical | `ChargeRate`, `DischargeRate`, `MaximumCharge`, resource `StoredCharge`: stores EC then dumps it | no burst power; part is a 1600-unit resource tank |
| `VariableISPEngine` | 3 | NF Propulsion | `VARIABLEISPMODE` Isp-vs-thrust curves, `EnergyUsage`, `CurThrustSetting` (VASIMR) | engine runs at its config thrust/Isp, no variable setting |
| `VariablePowerEngine` | 3 | NF Propulsion | power-proportional thrust (PIT) | same |
| `ModuleDeployableEngine`, `ModuleMultiStateEngine` | 2 + 2 | `DeployableEngines.dll` | `EngineAnimationName`, `WaitForAnimation`: engine locked until its shroud animation plays; multi-state animation per engine mode | cosmetic (engine works, no animation) |
| `ModuleB9DisableTransform` | 5 | `B9PartSwitch.dll` | hides model objects at load (`transform =`) | the hidden objects are drawn (cosmetic) |
| `ModuleSystemHeatResourceAnimator`, `ModuleSystemHeatColorAnimator` | 3, 3 | `SystemHeat.dll` | animations driven by a resource level or loop temperature | cosmetic |
| `ModuleSystemHeatConverter`, `Exchanger`, `Sink`, `Radiator` | 1, 1, 1, 6 (stock radiators patched) | `SystemHeat.dll` | converter whose heat goes into a loop; heat exchangers, sink, radiators move heat between loops and space | the SystemHeat parts do nothing; patched stock radiators keep their stock behaviour |
| `WBIHoverController`, `WBIPropSpinner` | 5, 5 | `KerbalActuators.dll`-family (WildBlue) | lift-fan hover assist, prop spinning | lift fans lose hover assist and spin; the engine itself works |
| `WBIServoManager`, `WBIRotationController`, `WBITranslationController`, `WBIMagnetController`, `WBILightController` | 2 | `KerbalActuators.dll` | servo arm control | the 2 sample arms are static |
| `ModuleAdvancedColorChanger`, `AnimatedIntake` | 1, 1 | NF Spacecraft / Aeronautics | colour change, intake door animation | cosmetic |

**B9PartSwitch (own category).** 187 of 391 parts (47.8 %) carry `ModuleB9PartSwitch` (NF: Solar 33 of 33, Construction 30 of 49, Exploration 43 of 69,
Launch Vehicles 49 of 78, Electrical 13, Aeronautics 6, Propulsion 6, Spacecraft 7). Plans 673/678/679 implement tank types, mass/cost, resources,
transforms, nodes, texture and material edits and the editor choice. (Plan 1390 closed most of what follows; this paragraph is the state when plan 1387 was written.) Not implemented: module-switching inside a subtype (`IDENTIFIER`: a count of parts was not taken
here; present in launch-vehicle tanks and fairings), `ModuleB9DisableTransform` (5 parts), switching in flight, `ModuleB9AssignUiGroups`, normal map/shader/emissive modifiers,
`upgradeRequired`. Whether the fuel-switch tanks are fully right needs a flight run (section 5).

Modules used by Waterfall patches (69 gated statements) are not in the install; Waterfall would replace the stock-style plumes whose `.mu` files fail in section 1.

## 4. Resources

180 resource definitions load (CommunityResourcePack plus the packs' own `RESOURCE_DEFINITION`s). Used in the mod parts' `RESOURCE` nodes: **14 names, 14 defined,
0 missing** (ElectricCharge, LiquidFuel, Oxidizer, DepletedFuel, EnrichedUranium, MonoPropellant, IntakeAir, IntakeAtm, ArgonGas, Lithium, XenonGas, StoredCharge, Ablator, SolidFuel).
Resource names inside module sub-nodes (`PROPELLANT`, `INPUT_RESOURCE`, ...): **0 missing**. Resources are not a gap. (Not yet checked: the converter recipes' correctness, see F8.)

## 5. Per-pack status (391 parts)

A = loads and works with stock modules only (no unsupported module, corrected for the patched-in plugin modules); B = loads, loses only cosmetic function; C = loses a real function.

| Pack | Parts | A works | B cosmetic loss | C functional loss | Main C causes |
|---|---|---|---|---|---|
| Aeronautics | 31 | 15 | 11 | 5 | WBI hover/prop (lift fans) |
| Construction | 49 | 49 | 0 | 0 | none (30 are B9 switched) |
| Electrical | 36 | 9 | 0 | 27 | fission reactors, capacitors, SystemHeat, recycler |
| Exploration | 69 | 45 | 6 | 18 | antenna feed modules (18 parts) |
| Launch Vehicles | 78 | 64 | 14 | 0 | none |
| Propulsion | 51 | 38 | 7 | 6 | variable Isp/power engines (VASIMR, PIT) |
| Solar | 33 | 29 | 0 | 4 | `ModuleCurvedSolarPanel` |
| Spacecraft | 39 | 32 | 7 | 0 | none |
| SystemHeat | 3 | 0 | 0 | 3 | all |
| WildBlue | 2 | 0 | 0 | 2 | all |
| **All** | **391** | **281 (71.9 %)** | **45 (11.5 %)** | **65 (16.6 %)** | |

Unusable: 3 reflector parts (model fails to read: placeholder box) are inside the C group. Cross-cutting: **70 parts' plumes** (engine and RCS effects)
name a particle `.mu` that fails to read (section 1), so even an A engine flies without its plume, the sound and thrust work; that is not in the table.
Props (240 `.mu`, all read) are for IVAs and need `RasterPropMonitor` plugins for function (gated off); out of scope.

**Harness spot check: not run.** No double-precision Godot binary is on this machine for an investigation worktree (`GODOT_BIN` unset). The existing harness
`-harness editor-part-mods` (plan 629) and `ModParts629Tests` (each tank alone on the pad) are the instruments, and both take the install as an argument; running them on this
copy is item F0 below and takes minutes, not a design decision. What is established without it: all 391 parts parse, build a definition, resolve every `MODEL`
file and every resource name.

## 6. Ranked follow-ups (each one plan; value = parts unlocked here / other mods; size S < 1 day, M 1 to 3, L > 3)

Design principle (owner, 2026-11-02): generic first. A named plugin module is implemented only as an instance of a general layer.

| # | Plan | Value here | Other mods it unlocks (`[H]` unless noted; CKAN dependents would settle) | Size |
|---|---|---|---|---|
| F0, F1 | **Done by plan 1388** (known-set from the unpatched stock trees, `it-it.cfg` no-break spaces, comma name lists; mod `.cfg` 869 of 870 parse, `ja.cfg` (a stray `]` typo) stays failed and reported by owner decision 2026-11-02, see plan 1388; F0 numbers in plan 1388). Original rows follow. | | | |
| F0 flight half, CTT | **Done by plan 1392.** NF-only crafts flown on the pad (pod + NFLV tank + NFLV engine; pod + NFEX tank + engine; ion probe): thrust, flow and mass equal the configs (within 0.2 to 1.5 %); the 52 vs 49 B9 counts are `ModuleB9*` against `ModuleB9PartSwitch` (3 RCS parts with `ModuleB9DisableTransform`). Community Tech Tree: 145 nodes / 177 links (stock 63 / 81), 0 reader problems, 0 of 907 parts with an unresolved `TechRequired`, R&D screen shows 144 technologies; no code change needed. | | | |
| F0 | Run `editor-part-mods` and `ModParts629Tests` on this copy; fix what breaks | confirms the 281 A parts | any pack | S |
| F1 | `ModuleSupport` known-set from the unpatched stock trees; list `ModuleSystemHeat*`, `ModuleAntennaFeed*`; config reader tolerance for the 2 localisation files; comma name lists in the applier (SRC check) | corrects 30 parts' status | every pack that patches plugin modules onto stock parts (ReStock+, Kerbal Atomics-style) | S |
| F2 | **Done in plan 1389**: not a material layout; the tag-31 emitter is 294 bytes (not 298), the tail is the ordinary material table (`docs/02` 8.8.4). 111 of 111 read; emitter decoded (`MuParticleEmitter`). **Drawing done in plan 1444**: 70 of 928 parts' engine and RCS effect models draw their emitters (77 of 77 models hold one), stock effects unchanged | 70 parts' plumes, RCS puffs | every pack with legacy `MODEL_MULTI_PARTICLE` effects (most classic engine packs) | drawing: M |
| F3 | **Done in plan 1389**: a reader error (tag 1 not ending the object), not a deep model; 3 of 3 reflector files read; modded copy 771 of 771 `.mu` byte-exact | 3 parts | deep skeleton rigs of any mod | done |
| F4 | **Done in plans 1395 and 1397** (registry of module name to stock-equivalent node and/or stepped behaviour, state in tanks and the vessel switch map; part-window fields and actions and action-group assignment in 1397). Original row: **Generic module-behaviour layer**: a registry where a module name maps to data-driven behaviour classes (`ModuleSupport`'s "known" becomes "has a behaviour"), configured from the module node's keys, no per-mod code in `sim/` | the framework for F5 to F9; also what lets a modder add a module by a content file (`docs/12` section 3) | all | M to L |
| F5 | **Partly done in plan 1403** (registry `GlowDrivers` hook, snapshot `ModuleState`, `FXModuleThrottleEffects`, `ModuleSystemHeatColorAnimator`, `ModuleDeployableEngine` with engine hold, `ModuleMultiStateEngine`; unsupported parts 129 to 112), **plan 1440** (colour animators follow loop temperature and tank fill) and **plan 1447** (`ModuleRCSEmissive`, `ModuleAdvancedLookAtConstraint`, the animator's `animRate`, clip-length deploy time; unsupported parts 82 to 64 of 928; open: `ModuleAdvancedColorChanger` (1 part), per-nozzle RCS emissive). Original row: Generic **state-driven animation and colour** (`FXModuleThrottleEffects`, `ModuleDeployableEngine`, `ModuleMultiStateEngine`, `ModuleRCSEmissive`, `ModuleAdvancedLookAtConstraint`, `ModuleB9DisableTransform`, heat/resource animators): "this transform/animation/shader property follows that engine/resource/heat value" | 45 B parts plus the cosmetic part of ~30 C parts | Waterfall-free engine glow in most NF-like packs, Firespitter animation modules, ReStock+ animated parts | M |
| F6 | **Done in plans 1395, 1397 and 1445**: `ModuleCurvedSolarPanel` (4 parts, [P]), `DischargeCapacitor` (5 parts; slider, load-time catch-up and heat in 1445), antenna feed (52 of 52 module instances, 23 feed parts; 1445). Original row: **Generic generators and storage**: solar panel by sun-angle on a named transform (`ModuleCurvedSolarPanel`), `DischargeCapacitor` (charge-then-burst storage), antenna feed (range bonus rule) | 4 + 5 + 23 parts | any solar/battery/antenna pack (Kerbalism-free ones, Restock+ antennas, Far Future parts) | M |
| F7 | **Done in plan 1398** (`VariableISPEngine` 3 parts and `VariablePowerEngine` 3 parts through the registry's setting-to-engine-tuning hook on the stock engine path; thrust, Isp and EC draw checked against the published formulas at 5 settings; unsupported parts 109 to 106; `ModuleDeployableEngine` is held-off-until-animation only, so not registered, left to F5). Original row: **Generic engine variants**: variable-Isp/power engines as data (`VARIABLEISPMODE` curves, power-proportional thrust, EC propellant) on top of the engine modes already present | 6 parts | ion/electric packs, any "mode switch" engine mod | M |
| F8 | **Done in plan 1431** (loop model with coolant volume, flux balance and overheat; `ModuleSystemHeat`, radiator, exchanger, sink and converter heat side through the registry, part-window rows; SystemHeat-family module instances with a behaviour 42 of 68, parts fully covered 9 of 21; open after plan 1440, which added the reactor, fuel container, resource animator, saved loop temperatures, overheat destruction and the loop-driven colour animator: converter recipes, atmosphere convection). Original row: **Generic heat loops (SystemHeat-style)**: heat sources, loops with temperature, radiators/exchangers/sinks as a rule set; our stock heat model stays the default | 3 SH parts + 12 module-users | SystemHeat is the shared dependency (NF Electrical, Propulsion with reactors; other nuclear packs that depend on it `[H]`) | L |
| F9 | **Done in plan 1440** (`ModuleSystemHeatFissionReactor`: heat and electricity from the throttle curves, automatic/manual throttle, fuel burn into depleted fuel, core temperature and damage, meltdown, safety shutdown, repair; fuel container and resource animator; plus plan 1431's gaps: heat state saved with the part, loop overheat handed to the stock destruction rule, colour animators driven by loop temperature and tank fill; SystemHeat-family module instances with a behaviour 68 of 68, parts fully covered 21 of 21; open: engineer-gated fuel transfer, repair kits and engineer level, the legacy NFE `FissionReactor`/`FissionGenerator` modules). Original row: **Reactors and radioactive fuel** on F8 (`FissionReactor` stack, fuel container, depleted-fuel storage, meltdown/repair) | 27 Electrical parts (incl. the 6 legacy ones) | nuclear packs using SystemHeat | M to L |
| F10 | **Done in plan 1390** (`1390-b9-part-switch.md`): **B9 part switch completion**: `IDENTIFIER`/module switching, `ModuleB9DisableTransform`, `ModuleB9AssignUiGroups`, in-flight switch, `upgradeRequired`, plus `node` lines, `attachNode` and the subtype part values; 187 of 188 switch parts now have every subtype key read (was 102); what remains is in the plan's section 5 (flight systems that cache by part name) | removes the remaining B9 gaps of 187 parts | B9PartSwitch is a top shared dependency (Bluedog, Tantares and others `[H]`): high | M |
| F11 | **Done in plan 1442** (`1442-module-manager-semantics.md`): rename, value copy, `#` node copy, paths, numeric `:HAS`, indexed insert applied; the pack itself uses none of them (counts unchanged). Original row: **Full ModuleManager semantics**: the `docs/40` gaps (rename, value copy, node copy, paths, numeric `:HAS`), `,` lists, cache-compatible ordering; all after the oracle (plan 669) | 0 patches here | ReStock, ReStock+ and nearly every mod; this is the most-depended-on layer (ModuleManager is on virtually every CKAN install) | M |
| F12 | **Kerbal-actuator/servo packs** (WildBlue) as generic servo control (maps to plan robotics) | 2 + 5 lift fans | KerbalActuators users, Breaking Ground-style packs | L, low priority |
| F13 | Waterfall-style plume (presentation head, own plan after owner decision) | 69 gated statements, plume quality for all engines | Waterfall is a widely depended-on dependency (many engine packs `[H]`) | L |

Recommended order: **F1, F2, F3 (all small, correctness), then F11 and F10 (most dependents), F4 with F5, F6, F7, then F8 then F9.**

## 7. Beyond Near Future (owner request 2026-11-02; none installed or downloaded)

- **ReStock / ReStock+** `[H]`: re-models stock parts. Mostly MM patches that swap or add `MODEL` nodes, change `node_stack` positions, hide stock meshes through
  its own transform lists, add textures/`MODULE ModulePartVariants` variants, and a small plugin for a few animation/emissive modules. Needs: F11 (patch semantics on
  the full stock tree, an exact oracle comparison), multi-`MODEL` and model-scale rules (exists), F5 (animation and emissive), texture resolution (plan 629), and the stock
  part's own drag cube kept (a stock part with a stored cube keeps it). The patches NF carries for ReStock (6 gated) show the interface.
- **Firespitter** `[H]`: `FSfuelSwitch` (fuel mixes by tank type: equal to F10's resource switch with a different config), `FSengine*`/`FSpropeller*` (propeller thrust and
  engine models: F7 plus an aero rule), `FSanimateGeneric`-family animation modules (F5). Licence permits reuse with credit; art not redistributable.
- **Kerbal Engineer Redux** `[H]`: a readout plugin. Our own editor/flight Δv, TWR, burn time and stage analysis (`EditorStageAnalysis`, `FlightStageAnalysis`) already cover its
  core readouts (stage Δv, TWR, thrust, burn time); not a mod layer, no plugin support needed. Anything it shows that we lack (surface/rendezvous panels) is a UI backlog item.
- **EVE, Scatterer, Parallax** (visual only, out of scope, presentation head, later decision): EVE needs cloud layers and city-lights as shader/texture layers on the body;
  Scatterer needs atmospheric-scattering shaders and ocean rendering on the body; Parallax needs tessellated terrain materials and scatter objects keyed to the body surface.

## 8. Where published source would help (not read)

`ModuleSystemHeatFissionReactor` and `FissionReactor` rules (heat curve use, damage, throttle), `ModuleCurvedSolarPanel` sun-angle formula, `ModuleAntennaFeed` rules,
`VariableISPEngine` curve semantics, which DLL defines each module, the `,` name-list question in ModuleManager, and B9's `IDENTIFIER` semantics. Each is a bounded read for the
plan that implements it (F6 to F10), under the owner's 2026-11-02 permission.
