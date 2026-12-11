# CLAUDE.md — Periapsis (engine implementation)

This is the **product repo**: a clean-room, independently-implemented KSP-like engine, in its own git
repository. Everything you need is inside it; do not look outside it (see Docs below). Read `README.md`
first for layout, build, and test commands; this file is rules and workflow, not setup.

> **The Unity head was removed from `main` by plan 723 (ADR-017, owner decision 2026-10-28).** Godot is the only head. The last Unity state is on branch `unity` and tag `unity-final`; supporting it again is for whoever wants it. `sim/` and `data/` build for `net8.0` only (no netstandard2.1 plugin target, no `unity/sync-plugins`). Older plan docs under `docs/plans/` still mention Unity as history.

## Hard rules

- **Always work on a feature branch, never on `main`.** Create the branch before any edit — plan
  docs, code, config, anything. No exceptions. `main` is always clean and merge-ready.
  **Before any `git commit`, run `git branch --show-current` and report the result.** If it prints
  `main`, stop and create the branch first — do not commit and fix it up afterwards. This is a
  procedure, not a preference: the rule above was already violated once by an agent committing fixes
  straight to `main`, which cost a second 039 branch to untangle. Prose did not prevent it, so
  `.githooks/pre-commit` now blocks it mechanically (enable with `git config core.hooksPath
  .githooks`; see `README.md` → "Git hooks").
- **Never use `--no-verify`, and never delete or edit a hook to get a commit through.** The hooks
  encode rules that were learned the hard way. If a hook is blocking something legitimate, fix the
  hook (or use its documented `PERIAPSIS_ALLOW_*` override) in a visible commit — do not route
  around it. `.githooks/pre-push` likewise blocks force-pushing or deleting `main`.
- Never modify anything under `Kerbal Space Program/` (the reference install). Read-only corpus.
- Never redistribute game content — no texture, icon, or asset in any commit or release artifact.
- `sim/` and `data/` have **zero references to any engine** (ADR-002). Presentation lives in `godot/`; modern C# is fine everywhere.
- No decompiled or reverse-engineered source anywhere in this repo, in any form.
- No trademarks (game title, abbreviation, crew species, celestial body names) in project-authored
  text — prose, identifiers, UI strings, file names. Substitutes: `docs/06-terminology.md`. Exception:
  strings a loader must byte-match (shader names, `.mbm` magic bytes, asset paths) are quoted data
  literals, not prose.
- **Every new project-authored source file starts with the licence header**, matching `NOTICE` exactly:
  `SPDX-License-Identifier: Apache-2.0` then `Copyright 2026 Onack and the Periapsis contributors`, one comment
  line each (`//` in `.cs`/`.shader`/`.cginc`/`.hlsl`, `#` in `.py`/`.ps1`/`.sh`). It goes on line 1, after any BOM
  and below a `#!` shebang, and above any existing top comment or `#pragma`. Never put it on third-party content
  (third-party content), and never remove or change another project's notices. Not needed in
  `docs/analysis-tools/` (temporary instruments) or in files without comment syntax (`.meta`, `.asset`, `.json`,
  `.csproj`, `.md`, …). Existing files get it in one pass: `docs/plans/backlog/source-file-headers.md`.
- **Windows, macOS and Linux are all supported (ADR-015).** Platform-specific code (P/Invoke, `.ps1`) needs a working
  counterpart for each platform, never a silent gap. Paths go through `Path.Combine`; scripts come in `.ps1` + `.sh` pairs.
  `AlwaysIncludedShadersTests` enforces it; add new shaders to the list in the same change.
- No hardcoded install path in tooling — always a runtime argument/setting.
- **The install is always present at runtime. Do not write no-install fallbacks.** Periapsis ships
  no game content, so it cannot run without the player's install; a configured install path is a
  hard requirement, not an optional enhancement. Do not add "if the install/atlas/texture catalogue
  is missing, show text instead" branches to UI or presentation code. Plan 052 added one (text
  stage rows beside the icon tiles) and it was removed as clutter. A missing *individual* asset
  (one texture name not found) is still logged; a missing install is not a mode to support. Tests
  keep their `KspCorpus.InstallRoot == null` early return, which is about CI machines, not the game.
- **Never compare floats/doubles with `==`.** Always use epsilon comparison: `Math.Abs(a - b) < epsilon`
  or a helper like `Numeric.EpsilonEquals`. Floating-point arithmetic accumulates rounding errors,
  so exact equality checks fail unpredictably. Choose epsilon based on context (e.g., 1e-9 for angles,
  1e-6 for orbital elements).
  (the Godot harness), point it at a temp folder: `-saves <temp> -content-settings <temp>` (or `PERIAPSIS_SAVES_ROOT`).
  On 2026-10-15 a plan-270 parity run launched into the owner's game `sandbox-63` and an autosave overwrote its
  `persistent.sfs`; there was no backup. Never call `UseGame` on an existing game name.

## Docs

- `docs/` — implementer-facing specs (numbered `01`–`20`), observations and `docs/analysis-tools/`
  (the census and probe instruments the specs cite, referred to as `analysis-tools/<name>`). Read before
  touching a format this repo already parses; cite rather than duplicate. Spec work a plan asks for is done
  here, in `docs/`, and nowhere else.
- **Never read, list, search or write anything outside this repository** — not the parent folder, not any
  sibling of this repo, no `../` paths at all. If a plan, task doc or older note points outside the repo,
  do the work in `docs/` and say in the report that the plan pointed elsewhere; keeping any other copy in
  step is not this repo's job. The only exceptions are the game's own save folder that the running game
  writes to (`Saves/<game>/` under the per-OS saves root in `README.md`, `%LOCALAPPDATA%\Periapsis` on Windows) and the reference install path the game is
  configured with, used through the game and the harness: name which game's saves a harness run
  overwrote.
- `docs/00-project-plan.md` — the standing plan. **Update it when you finish something** — check the
  box, record the number and denominator, not just a checkmark.
- `docs/plans/` — one plan (`NNN-<slug>.md`) + task doc (`NNN-<slug>-task.md`) per non-trivial
  feature.
- `docs/plans/known-bugs.md` — running list of deferred bugs and performance issues collected
  during implementation. Check before investigating a symptom that may already be diagnosed;
  add to it when deferring a known issue rather than fixing it in the current branch.
  **It holds open problems only. Delete what is solved; never mark it solved.** This applies at every
  level: a whole entry, one bullet, one sentence or one table row inside an entry that is otherwise
  still open. Do not write "fixed by plan NNN", "closed", "resolved" or "~~struck~~" into the list.
  Delete the text and name what you removed on the fixing plan's `**Fixes:**` line. The evidence (numbers, before/after)
  goes in that plan's Outcome, not here. When you edit the file for any reason, also delete any solved
  leftovers you notice. (2026-10-12: plan 177 rewrote a fixed bullet as "fixed by plan 176" instead of
  deleting it, because the rule was read as applying only to whole entries.)
  When a symptom looks familiar, search `docs/plans/` — the fixing plan's Problem/Outcome has it.
  **Within 10 % of a reference reading is a match** (owner, 2026-10-13). Do not open or keep an entry for a smaller
  gap, and accept a fix that lands inside it. For a part that carries a small share of the whole (an RCS block on a
  plane), judge the whole-craft number, not the part's own.
- `docs/plans/backlog/` — features and design gaps as plan stubs (goal + diagnosis so far), indexed in its
  `README.md`. A stub picked up gets the next plan number and a full plan. A known-bugs entry that turns out
  to be a missing feature moves here.
- `docs/plans/how-to-implement-a-plan.md` — **follow this for any non-trivial change** (>1 file, or
  any new file): branch → investigate → write plan+task doc, stop for approval → delegate
  implementation, stop before commit → review diff → commit only on explicit instruction. Check its
  "When to Skip Stages" table for trivial fixes. Standing override baked into that doc already: Stage
  5c is squash-merge into `main`, not `--no-ff`.
  **Approval means an explicit go-ahead to implement** ("go", "implement it", "approved"). The owner
  answering the plan's open questions or decisions is *not* approval: fold the answers into the plan,
  report what changed, and stop again. When a reply could mean "don't implement yet", read it that way
  and ask; do not pick the reading that lets work continue. (2026-10-08: "5: correct, dont implement"
  was read as being about one decision, and plan 078 was delegated without approval.)

## Build & test

Tests make temporary files only under `TestTemp.Root` (`tests/Periapsis.Data.Tests/TestTemp.cs`, plan 1632): a per-process `run-<pid>-<id>` folder under `C:\tmp\periapsis-tests` on Windows, `<system temp>/periapsis-tests` elsewhere, or `PERIAPSIS_TEST_TEMP`, deleted at process exit (a killed run's folder by the next run); never call `Path.GetTempPath()` in a test.

```
dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"   # quick tier, about 1 minute: what an agent runs
dotnet test Periapsis.sln --filter "Tier=Install"                 # the install-backed tests (needs the install): the local full check, with the quick tier
```

**The install-free suite runs on GitHub** (plan 2265, `.github/workflows/tests.yml`): on every push to `main` and on every
pull request it runs `dotnet test Periapsis.sln --filter "Tier!=Install"` (Slow included), one job per test project (Data, Sim,
ModHost.Native), with a `.trx` artifact per job. Locally, the quick tier plus the Install tier is the full check; the GitHub run
covers the rest. The jobs run on `ubuntu-latest` (plan 2271 fixed the five Linux-only failures that plan 2265 found; a Linux failure is a defect, not a runner quirk).

Full command list in `README.md`. After touching `sim/`/`data/` run the **quick tier plus your own targeted tests**
(`--filter` on the classes you changed, slow or install-backed ones included) before declaring anything done; the
install-backed check is the orchestrator's (see Workflow notes).

**Test tiers (plan 759).** `[Trait("Tier", "Install")]` marks a class that reads the reference install (`KspCorpus`,
the part catalogue, big `.assets`); its tests use `[InstallFact]`/`[InstallTheory]` (`tests/Periapsis.Data.Tests/InstallTier.cs`),
which report **Skipped** when no install is found. `[Trait("Tier", "Slow")]` marks an install-free class with a test over
about 0.5 s (long simulations). A new test of our own logic carries no trait and must stay fast (target under 200 ms); a test that
needs the install is `[InstallFact]` in a class tagged `Install`. Load the part catalogue and bodies through `InstallCache`
(`PartCatalogueFrom`, `BodiesFromInstall`, `StockBodiesText`), not by calling `PartCatalogue.FromDirectory` on the install again
per test: the shared result is read-only. `tools/test-timings.ps1` / `.sh` list the slowest tests and per-class totals.

**No wall-clock limits in committed tests** (owner, 2026-12-09). A time budget (ms, seconds, fps) is a target while a
performance feature is built; once it is met, measure it with the harness or `tools/test-timings`, and do not leave it as an
assertion: with 7,000 tests one of them always lands on a load spike and fails the whole run (plans 2206, 2209, 2210 chased
exactly that). Tests assert results and counts of work, never elapsed time or ratios of times.

**A test puts back every process-wide value it changes** (owner, 2026-11-23). Tests share one process, so a static a test sets
(a selection, a "current" object, a singleton, an environment variable, a cached root) is what every later test sees. Set it
through a scope that restores the old value on dispose (`ModSelectionScope` is the pattern), or restore it in `finally`; never
leave it for the next test. Running your class alone does not catch this. On 2026-11-23 the full modhost suite had 26 failures
that all passed alone: Firespitter tests left the mod selection set, a test left the mods root at its own copy, and a new test
left `FlightGlobals.currentMainBody` set (plans 1999 to 2004).

**The Sim test classes run in parallel (plan 2218).** Tests of one class still run one after another, but classes run side by side, so
restoring a static in `finally` is not enough there: another class reads it in between. A Sim test class that sets a process-wide value
(`ExternalModules.Provider`, `LocalizationDictionary.Ambient`, `FrameProfiler`, `ElectricalSystem.HomeBodyId`, an environment variable,
`Console.SetOut`, `ModelExtractCache`) carries `[Collection(SerialCollection.Name)]` with the reason in a comment; those classes run alone.
Product code a test reaches must not set a process-wide value for the length of a call either (`FlightSessionBootstrap.Create` set an
environment variable; it is an `AsyncLocal` now). A test that fails only in the full run and passes alone is this until shown otherwise.

**Install-backed tests (plan 292, 759).** About 330 test classes read the reference install (`KspCorpus`). They find it
through `PERIAPSIS_KSP_INSTALL` or by walking up from the test binary to an install folder sitting next to
this repository. A worktree outside the KSP workshop folder (a scratchpad or temp worktree) finds nothing and
those tests are **reported Skipped** (the old early-return sites in the test bodies are gone only after plan 759 slice 10; they pass). Before `dotnet test`
in such a worktree, set `PERIAPSIS_KSP_INSTALL` to the install root (the folder holding `KSP_x64_Data`,
`GameData` and `Physics.cfg`; e.g. `export PERIAPSIS_KSP_INSTALL="<workshop>/Kerbal Space Program"`). When no
install is found the run prints `[Periapsis] NOTE: no reference install found ...` at the start
(`tests/Directory.Build.targets`); treat that line as "install-backed tests did not run". Note too that with the
variable set `DemoFreePlaySession.Create` loads the install's `Physics.cfg` when none is passed; a fixture that
wants no physics config passes `allowInstallPhysicsFallback: false`.

### Second head: Godot (`godot/`, ADR-016)

- `godot/` is the presentation head (ADR-016; the Unity head was removed by plan 723, ADR-017). Setup,
  run arguments and the harness are in `godot/README.md`.
- It references `sim/` and `data/` as project references (`net8.0`), so there is **no sync step**, and
  modern C# is allowed there.
- **New map or flight toggles go into the right-hand menu (the tool rail), not as new standalone buttons** (owner, 2026-10-27, plan 689). A map overlay is one `OverlayRegistry.Register` call (`MapView.Overlays`, listed by the rail's Overlays tool).
- **Compact controls (toggles, sort direction, filters) use an icon with a tooltip, not a text word** (owner, 2026-11-04): less room, less to translate. `UiKit.GlyphButton` draws one (`DrawEye`, `DrawArrow`).
- It needs the **double-precision** Godot build from `godot/build-engine.ps1`/`.sh`, whose packages land in
  `godot/.nuget-local/`. Never let it restore Godot packages from nuget.org: those are single-precision
  builds under the same version number. `godot/nuget.config` enforces this; do not loosen it.
- Axes: sim → Godot is a rotation, not a mirror, and `.mu` meshes need one reflection on
  import. Read `docs/23` §1 before touching `godot/Scripts/GodotFrames.cs` or `VesselNodes.cs`.
- A change to the `sim/Presentation` contract (snapshots, `FlightSessionBootstrap`) now has two consumers:
  build `godot/` too (`dotnet build godot/Periapsis.Godot.csproj`).
- Session assembly lives in `sim/Presentation/FlightSessionBootstrap.cs`. Do not add new session-setup logic
  to `DemoFreePlayHost` or to the Godot `Boot.cs`; put it in the bootstrap so both heads get it.
- **A Radial twin is a flipped part (plan 638).** The Radial 2x copy is the true reflection of the primary, not a turned copy: its entry/part carries `MirrorAxis` (the part's own axis 0 to 2 its geometry is negated along, -1 = none; the craft file's `mir`, a flight save's `mirrorAxis`), the pose beside it is `S·R·D` (a rotation), and both heads draw the holder with a negative-determinant basis (`GodotFrames.FlippedPartTransform`: the model's X, Y, Z are the holder's X, Z, Y). Radial symmetry has only the 2x setting; Mirror goes from 2x up to 8x, and its copies are turned copies (owner, 2026-10-30: never write "radial 3x" or more). Code that carries a point of a part's own geometry to the assembly frame (a hull corner, a box centre, the mass offset) applies `CraftAssemblyPart.Flipped` first; code that reads a part's own vectors (wheel down, spin axle, thrust) keeps the rotation as the pose gives it. A world-referenced rotation of a node under a flipped holder (steer, spin, gimbal, control surface) goes through `PartPoseNodes.Rotated` (`GodotFrames.FlipConjugate`), or both wheels of a pair would steer opposite ways. `-harness editor-fixes -sym638 sph|vab|shot|wing` measures the drawn vertices of the twin against the reflected primary (strict, no tolerance); use it, not the axes, when you change anything here. **Plan 653:** what the player does to one member afterwards (gizmo move, ring turn) reaches the twin through `EditorAssemblyDraft.TwinLocalDelta` (the pose-frame delta conjugated by the flip: position along the flip axis negated, a turn keeps the part of its axis along it), so the twin stays the exact reflection (`-sym638 nudge`); the aero reads every part's own numbers (cube flow/force/torque, centres of pressure and lift, node directions) through `CraftAssemblyPart.Flipped`, never raw.
- **Career UI (plan 427).** A career screen takes its numbers from `CareerFormat` (funds and reputation whole, science one decimal, a change with its sign; `UiTheme.Gain` and `Loss` for the tone) and its top bar from `CareerBar` (one per scene, fed by `CareerSummary`, which decides by mode what shows: sandbox nothing). A new building window uses `UiKit.TitleBar`, `UiKit.WindowStyle`, `DraggablePanel.FitToScreen` (below the career bar, `UiTheme.WindowTopInset`) and `CloseOnEscape`; hand-built title bars and sizes are what plan 427 removed. A career reward or penalty the player should not miss is posted with `PostMessage(..., toast: true)` (the head shows it as a toast in every scene; `CareerToasts.Qualifies` lists what toasts without the flag). `-harness career-ui` photographs every career window at the sizes it is run at.
- **Performance work starts with the numbers (plan 391).** `PERIAPSIS_FRAME_PROF=1` (or `=alloc`) with `-harness pad-idle`/`launch` and `PERIAPSIS_QUALITY=0` writes per-scope ms per frame (mean and worst frame) into the harness JSON; add `FrameProfiler.Begin`/`Lap` scopes to find the cost, do not guess. `tools/gen-big-craft.py` makes a 600-part craft. `sim/`, `data/` and the Godot head are compiled optimised even in Debug (the editor binary runs Debug); a per-part cost measured on an unoptimised build is not the cost. Per-part work must not run every frame unless the part changed: cache what depends on the part list (`ReferenceEquals` on the list, which is replaced, never edited, when the craft changes) or write to a Godot node only when the value changed (a write notifies the node's whole subtree). Other agents' runs share the machine: repeat a measurement and compare ratios.
  **Plan 401 (hitches, JIT, allocation):** `PERIAPSIS_HITCH_MS=<ms>` (default 50) lists every frame after the warm-up that took that long with its 34 largest scopes in the harness JSON (`profileHitches`), `frameTimeMaxAfterWarmupMs`/`framesOver50msAfterWarmup` say how bad the worst frame of our own work was, `jit.*`, `gc.*` and `workingSetMiB` are in `profileTotalMs`/the report, and a baseline is a worktree of `origin/main` with only the profiler files copied in, run alternately with the branch. A cache keyed by a part list must use `PartListLineage.RootOf(list)` when it does not read masses (a live-mass refresh makes a new list every few frames of a burn); one that does read them is rebuilt then and must be cheap. A method a game calls a few times runs as unoptimised tier-0 code for its first 30 calls: `[MethodImpl((MethodImplOptions)512)]` (AggressiveOptimization, not named in netstandard2.1) on the heavy ones. A loop over every part that searches a list for every record is the stage press's cost: build a map once. Never do file or decode work on the main thread in a frame the player can see (the sound clips of a craft are decoded by a worker from the first frame; `JitWarmup` compiles the sim, the data layer and the head, and the generics their bodies call, in the background).
  **Plan 456:** `PERIAPSIS_JIT_LOG=1` lists what the main thread still compiled after the warm-up (`jitMethods`, `jit-types.txt`); the types go into `godot/Data/jit-warm-types.txt` (remake it when a hot path gets new collections of structs; do not scan for every closed generic type, it is a minute of compiling). A config parse that a part definition always answers the same way is read once per definition (`ConditionalWeakTable`), not per call: an engine's modules were parsed for every activated engine on every thruster-group build. Never ask the engine for what a node cache can say (a node's children, its parent) in a loop over the parts, and never re-apply a visibility or pose that was applied unchanged.
  **Plan 468 (the stage press costs what changes):** `PERIAPSIS_FRAME_PROF=1` also writes `profilePresses` into the harness JSON: one line for every frame that fired a stage (the wall time and the press scopes in a fixed order), the table to compare a branch with a baseline worktree press by press. A staging that only takes parts away leaves the primary vessel's built parts in place (`VesselNodes.TryShrinkInPlace`: the lists are reordered to the new part list, only the parts that left go to a handover stash, and a kept part gets its shroud or link call only when its snapshot changed); anything else (more parts, a new name or variant, a person or flag) takes the stash-everything path. What a part definition says is read once per definition (`DragOcclusion` facts, `PartDefinition.GetAttachmentNodes`, `ActionCatalogue.For`, `PartStagingEligibility`'s module flags, `StageIconClassifier.Classify`, a cargo bay's spec; the shared lists are never edited), and `ActiveEngines.TanksByOwner` is built once per tank list. A dictionary that a hot loop builds per call keyed by two ids joined into text is keyed by the two list indices; a new key or value type is a new generic instantiation for the JIT list (`godot/Data/jit-warm-types.txt`).
  **Plan 474 (a pose change is local):** a servo that moves a subtree replaces the part list (`CommitFreshPrimaryParts(..., posesChanged: true)`); a cache that reads poses must follow it by changing the entries of the parts that moved (`FollowPoseChange`: `DragOcclusion.Update`, `SupportPointCache.Update`, `EcPoolSnapshot.WithPartPoses`), never be keyed by the list and rebuilt whole. A cache that reads no pose or mass is keyed by `PartListLineage.RootOf`. What a follow path gives must equal a rebuild to the bit (a resumed flight builds from scratch): a sum or an argmax kept across updates uses an order that depends only on the poses (fixed blocks, first index on a tie), and `VerifyPoseCaches` is the check a new follow path joins (`RoboticsPerf469Tests`).
  **Plan 476 (the list itself, the sums, the clearance):** a part list a step makes from another is a `PartBlockList` (blocks of 32 parts, `PartBlockList.Builder`: the blocks no change touched are shared; one array of 600 parts is 170 KiB on the large object heap). The centre of mass and the inertia are defined as sums per block of 32 parts added in block order (`MassBlocks`; `CraftAssembly.ComputeCom` and `MomentOfInertia.Compute` are those sums from scratch), the session holds them per primary list (`MassOf`) and a servo's move derives them from the old ones; read them through `MassOf` for the primary list, never sum the list again in a per-step path. `BoxClearanceBelowCentre` takes the exact term only of the parts whose position bound can still reach the lowest (the maximum of the same doubles, so equal to the all-parts scan to the bit).
  **Plan 618 (what a press rebuilds, and the profile's own cost):** a part list of another lineage (a staging, a decoupling) must not scan every part again: `SupportPointCache` takes the per-part best corners of a part that is still there, bit for bit the same pose (`new SupportPointCache(..., previous)`; the mesh points of plan 541 are hundreds a part, and the scan was 36 to 82 ms of each press). A pair loop over the parts reads each part's numbers into arrays first (`WakeShadow`). A node an idle part owns is not read back every frame: a nozzle that draws nothing works out its exit when somebody reads it (`PlumeNodes.RefreshExit`), a packed chute and a hidden tube write only a change. A `FrameProfiler.Lap` by name is six dictionary updates and a clock read: in a loop of 600 parts use a `LapSet` (flushed once a frame) and keep the laps behind `PERIAPSIS_PART_LAPS=1`, or the profile measures itself (13 laps of 600 parts were 1 to 2 ms of a 12 ms frame). A press's frames are in `profileHitches`/`profilePresses`: read them before guessing, the entry that said "0.3 to 1.2 ms" for the contact classification was 36 to 82 ms after a plan that changed what the hull is made of.
- **Plan 1487 (CPU audit; the scene that costs most is not the flight).** `-harness editor-perf -perf-craft <601 parts>` showed 10 to 12 ms a frame in the editor camera's wall casts (a physics-space query per frame), more than the whole flight scene: measure every scene a player sits in (editor, map, hub), not only `pad-idle`. A per-frame query whose answer depends on a few inputs is keyed on them (`EditorCamera.PoseKey`); a scene that is not drawn (the craft behind the open map) is posed at a lower rate, not every frame. A frame is vsync-bound at 16.7 ms here, so compare scope means in a baseline worktree run beside the branch, and treat under 15 % between two runs of one build as noise (the Kerbal X's `pose-nodes` ranged 1.3 to 2.4 ms across identical builds). Part laps (`PERIAPSIS_PART_LAPS=1`) are wall clock: a GC pause lands in whichever lap it hits, so an allocation profile (`=alloc`) comes first when a lap looks dear. Allocation of a burning 601-part craft: 4.2 MB a frame before plan 1504, 0.58 MB after it (a clamp-held pad burn). Plan 1538 measured the launch as played (`PERIAPSIS_LAUNCH_STAGE_EVERY=2 PERIAPSIS_ASYNC_ANALYSIS=1`, debris included) and cut the stage stack and the collision boxes there (its Outcome has the numbers); what is left is the landing prediction's path sampling (two dictionaries per sample), debris stepping and `capture-frame`.
- **A physics step never comes from the frame time (plan 1485).** A flight is simulated in fixed ticks of `PhysicsTick`, at one of two rates (plan 1494): **high** (30 Hz default) where accuracy matters and **low** (10 Hz default) in empty space with nothing happening; steps offered 5, 10, 15, 20, 30, 50, 60, 100, 120 Hz, low never above high, equal values are a fixed rate; the settings file's `Physics.TickHighHz` and `Physics.TickLowHz`, or `-physics-hz-high`, `-physics-hz-low` and `-physics-hz` (both), read once when the flight starts. `PhysicsRateSelector` (pure) names the reasons for the high rate (`PhysicsRateReason`: surface contact or a descent that reaches the ground within 5 s, another craft within 200 m, atmosphere, RCS firing, a stage press or a new vessel, player input, a throttle or engine-spool change, a hover controller, a moving robotic part: a servo that moved in the last step or a spinning rotor, plan 1495, read from `_servoMovedInStep`/`_rotorSpinningInStep`, no scan; a deploy clip advancing, plan 1543, read from `_deployMovingInStep`) and `PhysicsRateGovernor` goes up at once and down only after 3 s of real time with none; the session reads the inputs at the head of `StepFrame` (`DemoFreePlaySession.PhysicsRate.cs`) and sets the clock's tick (`PhysicsClock.SetTickSeconds`, between frames, never inside one). `PhysicsRateHz`, `PhysicsRateReasons` and `PhysicsRateTransitions` expose it. A new feedback loop that is tuned to a step must either run inside `PhysicsMaxStep` (0.05 s) substeps as the attitude controller does (a tick longer than that is split) or add its own reason to the selector. A harness frame is 1/high-rate seconds (`-physics-hz 50` pins a scenario to a fixed rate). A head calls `DemoFreePlaySession.StepFrame(realDelta, warp)` once per rendered frame and never `Step(delta * warp, warp)` itself (rails warp above 5x is the one step per frame `StepFrame` itself keeps; the hub's frozen rails steps are not physics). `PhysicsClock` holds the accumulator (cap 0.1 s a frame, the excess dropped; physics warp = N times the ticks while they fit, then ticks stretched up to 2x, then the rate drops: `PhysicsTicksStretched`, `PhysicsTimeSlowed`, `PhysicsActualRate` for plan 1486's marker). A one-shot input (a stage press) is latched by `SetControls` until a tick consumes it. The picture is the blend of the last two ticks (`CaptureFrame(blendAlpha: session.RenderBlendAlpha)`, `PoseBlend`; the primary root, the bodies and every vessel's root, not the parts); a harness frame passes no alpha (`Harness.FixedStepSeconds` = 1/high rate). `-harness physics-rate` (plan 1494) runs the player's loop with a driver and writes cost and every rate change. `-harness tick-smooth` checks the drawn motion at 30, 60 and uncapped frame rates (`-no-blend` is its negative control). A hard-coded 0.02 or 1/60 for "the physics step" is a bug.
- **Self-updater (plan 718, ADR-018).** Logic lives in `sim/Updates` (pure: version, selection, checksums, client, stage, swap, apply) and is unit-tested; the head only wires it (`godot/Scripts/Updates`). The build's read-only repository token (`BuildInfo.UpdateToken`, from the CI secret `UPDATE_READ_TOKEN`, never committed) goes only to `UpdateClient` and only on the API host: never log it, store it in settings or print it; `BugReport.ScrubPaths` removes anything shaped like one. A scripted run never checks or installs unless it names a fake server (`-update-api`), and the `update` scenario swaps only a fake install under its own folders. Never `ExternalOpen` or start the apply process in a harness run (`UpdateEnvironment.Scripted`).
- **Mods run from their own DLLs, not from hand-written ports (owner, 2026-11-16, plan 1728).** The per-mod support projects under `mods/`
  (ADR-019) were removed: DMagic, ReStock, WBI, Animated Intakes, SCANsat, Firespitter, SystemHeat, Near Future, Kopernicus, Custom Barn Kit,
  FAR, EVE. Their behaviour now comes only from the native host (`modhost/`, `PERIAPSIS_MODHOST_NATIVE=1`), which runs the mods' own DLLs.
  Do not write a new hand-written per-mod port; a mod the native host does not cover is a native-host gap (modhost README). The core keeps
  its engine-neutral registry infrastructure (`IPeriapsisMod`, `ModPlugins`, `ModuleFamilies`, `ModHeads`, `ExternalModules`), which now finds
  no implementation in the default build. The mod compatibility rows live in `sim/Docs/ModCompatibilityNotes.cs`. Plan 1728 lists what is now
  lost (its Outcome and `docs/plans/1728-drop-handwritten-mod-support.md`).
- **Never read a big install file whole and keep it (plan 461).** `sharedassets9.assets` is 526 MB, `sharedassets0.assets` 201 MB: five readers each `File.ReadAllBytes`-ed the first within two seconds (managed heap peak 2.4 GB) and the texture catalogue kept two whole files for the life of the process (730 MB). Open the file (`SerializedFile.Open`, file-backed, reads an object when asked). A reader that needs whole-file offsets takes `SerializedFile.OpenClasses(path, classIds)` (plan 2282: the metadata plus only the objects of those classes, in one compact buffer); the body readers use `SerializedFile.BodyObjectClasses`. Do not add a whole-file read of a big install file. The `tour` harness rows report `managedLiveMB` (the heap after a full collection) beside the working set.
- Godot harness runs are always in background mode (plan 311): `-harness` implies `-background` (no focus; on Windows the window is moved far off-screen, bottom of the z-order, no taskbar button, still rendering exactly like a foreground window, plans 314 and 516; elsewhere minimised), so an agent's run never steals the owner's desktop focus. Never pass `-foreground` in an agent run.
- There is no MCP bridge for Godot. Verify with the harness: `-harness <scenario>` writes JSON and a PNG.
- **A release build must not be "-dirty" (plan 2173).** The editor's import writes `.cs.uid` and `.import` files into `godot/`; they are committed, so commit the `.cs.uid` of every new script (the editor writes it when you open the project; `GodotScriptUidTests` fails without it). `build-export.ps1`/`.sh` import first and refuse a tree that the import changes, because `UpdateVersion` never offers an update to a `-dirty` build.
- **Version and bug reports (plan 641).** The build's version (`2026.10.25.3 (a1b2c3d)`, `-dirty` for uncommitted changes, `dev` without git) is generated by `eng/BuildVersion.targets` and read as `Periapsis.Sim.Diagnostics.BuildInfo.Display`. A harness scenario writes its report with `HarnessJson.Serialize(report, options)`, never `JsonSerializer.Serialize`, so the JSON carries `"version"`. A scripted run never opens a browser or folder (`ExternalOpen.Stub`); the pause menu's Report bug (`BugReporter`) goes through it. Anything that leaves the machine in a report passes `BugReport.ScrubPaths` first. New screens need nothing for the version label (one layer over all), but keep the strip below the panels (20 px above the window's bottom edge) free: `-harness version` fails when a button or readout covers the label.
**`dotnet test Periapsis.sln` must print three `Passed!` lines (Data, Sim and ModHost.Native).** A test project that fails to compile
prints no result line at all, and the other lines then read as "all green". Plan 193 nearly merged a Data test file
that did not compile; the delegate reported "no failures" from the Sim line alone. Count the lines. For harness runs see `godot/README.md`.
### Writing a flight test

Three fixture facts, each of which has silently invalidated a test:

- **Pass a `physicsConfig`.** Without one, `DemoFreePlaySession` never engages attitude dynamics
  (`AttitudeDynamicsAvailable`) and falls back to the kinematic attitude integrator, which rotates
  the craft from the commanded rate **regardless of whether it has any torque authority at all**. A
  torque assertion on such a fixture passes while measuring nothing. Assert
  `session.AttitudeDynamicsActive` if the test is about torque.
- **Use `spawnOnPad: true` for anything powered.** An orbital fixture hands the vessel back to rails
  as soon as the session judges the step a coast, and the rails path runs no attitude dynamics.
- **Give tanks real fuel mass.** `TestCraftHelper.TestResourcesText` densities are 0.000005 t/unit
  (5 g/unit, what the toy craft were tuned against), so `amount = 800` is **4 kg**: the engine burns
  dry in a fraction of a second and the craft never leaves the pad. Stock densities (0.005 t/unit =
  5 kg/unit) are 1,000x heavier. This presents as a physics bug and is a fixture bug.

- **Landed attitude needs a spinning body.** `TestCraftHelper.TestBodiesText`'s body has no rotation period, so
  `CarryAttitude` (the landed co-rotation) never runs and a landed-attitude test passes on broken code (plan 096).
  Give such a test its own body with `rotPeriod` set.

- **A test that presses a button waits until the UI has settled first** (owner, 2026-11-23). Windows and menus
  animate open and shut, and a press during that animation is ignored (MechJeb's menu takes about 1 s and drops
  presses while OPENING/CLOSING; plan 1985's tests pressed again after a fixed 0.5 s and read as a stand-in bug).
  Step until the state is settled, with a generous bound, before every press; never press on a fixed short delay.

- **Stability assist is on by default, so a "stick centred" flight test with assist off measures the airframe, not what the player sees.**
  A plane hands off settles where its pitch moment is zero (the stock `Aeris 4A`: AoA -1.2 degrees, level at 300 m/s needs 4.1); with assist on the
  trim integrator holds it level (plan 355). Set `StabilityAssistEnabled` explicitly and say which in the test's name. `Plane355` (the `Aeris 4A` at
  altitude, gear up) and `PlaneHandling355Tests` are the fixture to copy.

`tests/Periapsis.Sim.Tests/GimbalEndToEndTests.cs` documents the first two at their point of use;
read it before writing a new flight fixture.

## Mass units: tonnes vs kg

Every mass-carrying property holds exactly one unit, and its name says which. A reader who sees
`entry.MassTonnes * densityKgPerUnit` can tell it is wrong without opening another file.

| Property / parameter | Unit | Notes |
|---|---|---|
| `PartDefinition.MassTonnes` | t | Always the config value. Never converted in place |
| `EditorAssemblyDraftEntry.MassTonnes` | t | Editor-side, mirrors the config and `.craft` |
| `CraftDryMassEstimate.TotalMassTonnes` | t | Data layer sums config values |
| `CraftWetMassEstimate.DryMassTonnes` / `ResourceMassKg` | t / kg | Split by name; no total (it summed t + kg before 053) |
| `CraftAssemblyPart.MassKg` | kg | Sim-side. `CraftAssembly.Build` converts |
| `ResourceInventory.DryMassKg` / `TotalMassKg` | kg | |
| `ResourceTank.ContentsMassKg` | kg | |
| `ResourceDefinition.DensityKgPerUnit` | kg/unit | `ResourceDefinitionConfig.FromNode` converts the config's t/unit |
| `ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(dir)` | kg/unit | No unit argument |
| `CraftInventoryBuild.DryMassKg` / `PropellantMassKg` / `WetMassKg` | kg | |
| `CraftSpawnResult.DryMassKg` / `WetMassKg` / `PropellantMassKg` | kg | |
| Physics state `Mass` (`PhysicsState`, `FlightSession`) | kg | Out of scope — already SI |

**Rule:** config-facing values stay in the config's unit (tonnes) and are named so. Sim-facing values
are kg and named so. Conversion happens once, at `sim/Units/MassUnits.TonnesToKg` (masses and densities alike), never by
rebuilding a catalogue in place. `grep` for `* 1000` on masses should find only `MassUnits.cs`.

Past incidents, for recognising the symptom:
- A flight test fixture tank with `amount = 800` held 4 kg, and the engine burned dry instantly
  (see "Give tanks real fuel mass" above).
- Plan 052 editor Δv read `EditorAssemblyDraftEntry.Mass` as kg. The pod weighed 0.8 kg instead of
  800 kg, so the craft looked almost entirely fuel, and a ~1,700 m/s stage showed 10,906 m/s.
- `CraftResourceBuilder` with the raw catalogue produced dry 1.465 + fuel 1,040 = 1,041.5 "kg" for a
  2,505 kg craft — tonnes + kg mixed. Fixed by converting at the boundary (plan 053).

## Presentation performance

The sim is cheap; **drawing predictions of the sim is what costs frames.** Nearly every FPS
regression in this repo has been orbit sampling, chain propagation, or basis evaluation running at
framerate when it did not need to.

- **Per-frame CPU cost is a high priority** (owner, 2026-11-04): most players of the original have modest computers. Judge a change in ms per frame against a stock-part baseline, never in fps; per-part work every frame is a bug unless it must run every frame.

- **Throttle to ~20 Hz, and prefer a background thread.** Previews, orbit sampling, chained-state
  evaluation and basis computation do not need framerate — the difference between 60 Hz and 20 Hz is
  imperceptible for an orbit line or a node marker. Only the final display projection
  (`SimToDisplay`, `LineRenderer` upload, transform assignment) must be per-frame. Cache the
  expensive result and reuse it across frames.
- **Fidelity tracks *stability*, not a single global constant.** Approximations and lower resolution
  are correct while state is changing; do the proper high-fidelity work once it settles. Expose both
  levels as fields rather than hardcoding one number.
  The measured case: a burning vessel's orbital elements change every tick, so its predicted path can
  never be served from cache — it re-ran a full 2048-sample `ForwardOrbitPath.Sample` ~20×/sec at
  **~22 ms each**, halving the frame rate (267→150 FPS). Sampling at 256 points while burning
  recovered 253 FPS with no visible difference, because the orbit is a moving target mid-burn anyway.
  Coasting still uses 2048 — the path is cached there, so full resolution is free. See
  `OrbitLineRenderer.samplesPerOrbitWhileBurning` and `DemoFreePlaySession.IsThrusting`.
- **When a cost appears in only one regime, fix the regime.** Burning vs coasting, map view vs
  flight view, landed vs orbital — a cache that is free in one regime is a per-frame rebuild in
  another. Do not lower the global quality knob to pay for the expensive regime.
- **Suspect per-frame recomputation inside loops first.** `GetNodeBasisAtEpoch` folded the entire
  chained trajectory once *per node per frame* — O(N²). A batch method that folds once and returns
  every basis made it O(N).

## Workflow notes

- **Delegated agents do not run the full test suite** (owner, 2026-10-30; replaces "once per task" of 2026-10-16). An agent runs
  the quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`, plan 759) plus the targeted tests for what it
  changed (`dotnet test --filter ...`, new tests included, slow or install-backed ones too) and the harness scenario that exercises
  the change, and reports which. The install-free suite runs on GitHub per push (plan 2265), so the orchestrator runs the Install tier
  (`--filter "Tier=Install"`) on the merged result before pushing,
  once for every batch of branches merged together. Several agents each running the whole suite on one shared machine made every
  run slow and cut some short (a "full" run with half the Sim tests).

- **Agent working rules** (owner, 2026-10-16 to 2026-10-20). Several agents work in parallel while the owner tests in the main checkout:
  - Work only in your own git worktree under one uniquely named folder in `C:\tmp` (`git -C <repo> worktree add -b <branch> C:\tmp\w<plan>-<what>`;
    owner, 2026-11-28), never under the session scratchpad: its path is about 100 characters before the repo's own, so a build or
    `git worktree remove` there fails with "Filename too long", and the shell guard allows a recursive delete only of a `C:\tmp\<name>`
    folder, so a scratchpad worktree can be left for the owner to clean up. Never edit, build or `cd` into the main checkout. Copy `godot/.nuget-local` into the worktree. The hook `.claude/hooks/guard-main-checkout.ps1`
    refuses Edit/Write/NotebookEdit on any path inside the main checkout (the owner can set `PERIAPSIS_ALLOW_MAIN_EDITS=1` to
    lift it for a session); `.claude/hooks/guard-shell.ps1` refuses in-place patch commands, recursive deletes and any perl (it fails closed on an unreadable payload; tests: `.claude/hooks/guard-shell.tests.ps1`, plan 778).
  - **Copies of an install are temporary and yours** (owner, 2026-11-14). A copy of the reference install or of a modded install made for a
    run goes under one uniquely named folder (`C:\tmp\<plan>-<what>`), never a junction or symlink, and is deleted by the agent that made
    it before it reports. Use only your own copy: never point a run at another agent's copy, and set `PERIAPSIS_KSP_INSTALL` (or the
    harness's install argument) to your copy explicitly rather than relying on the folder walk. A copy left in `C:\tmp` was found by another agent's install-backed tests as "the install" and broke them (plan
    1672, ChuteWobble329 0/6; the lookup now starts from the main checkout, but stray copies still waste disk and confuse harness runs).
  - **Never run against the owner's modded install itself** (owner, 2026-12-09). The owner plays from it: a test run that loaded mod DLLs
    from it locked `ModuleManager.4.2.3.dll`, and the owner's game started without Module Manager. Point `PERIAPSIS_MOD_CORPUS` and every
    harness `-install` at the shared read-only copy `C:\tmp\ksp-modtest-copy` (the orchestrator keeps it; never write to or delete it),
    or at a copy of your own. A copy you change (a patched file, a replaced database) is always your own, per the rule above.
  - **Plan worktree cleanup up front.** `git worktree remove` refuses a worktree holding untracked files (the copied `godot/.nuget-local`,
    `bin`/`obj`), and a `--force` may be refused by the permission check. Before reporting: `git worktree remove --force <your own worktree>`;
    if that is refused, say so in the report with the exact paths and branch names. Never work around a refused removal. When the
    removal unregisters the worktree but leaves its folder behind, delete the folder with the one command the shell guard allows
    (`Remove-Item C:\tmp\<name> -Recurse -Force`).
  - **At most 3 subagents run at once, 6 from 22:00 to 07:00** (owner, 2026-11-03; night limit 2026-12-10): `.claude/hooks/guard-agent-count.ps1` denies the next `Agent` launch until one stops (state in the temp folder, entries expire after 3 hours, `PERIAPSIS_ALLOW_AGENTS=<n>` raises the limit; tests: `.claude/hooks/guard-agent-count.tests.ps1`). Queue the work instead.
  - **Orchestrator reminder hooks (plan 1518):** `.claude/hooks/orchestrator-reminders.ps1`/`.sh` print advisory context only (never block, silent on unreadable input): a verdict after each `get_usage` (weekly against the day's cap in `cap.txt`, 5-hour at 80 %, context at 50 %), a "slot is free" line when an agent stops, and a 4-line reminder per owner message, the last two only in a session that has called `get_usage`. How to set the cap and mark a session: orchestrator guide section 2; tests: `.claude/hooks/orchestrator-reminders.tests.ps1`.
  - Merge by squash from a fresh worktree on `origin/main`. Before commit and push, `git diff --stat origin/main` must list only the
    files in the branch's own diff; anything else takes `origin/main`'s version. On a rejected push, rebuild the squash from scratch.
    Build `sim/` for every target (net8.0 only) and `godot/` before pushing.
  - **No new build warnings** (owner, 2026-10-29). `dotnet build Periapsis.sln` and `godot/Periapsis.Godot.csproj` were at
    0 warnings on 2026-10-29; a branch fixes every warning it adds (a rebuild with `--no-incremental` shows them all) and
    reports the count in its hand-back. Do not silence a warning with `!` or `#pragma` when a real null check or removing
    an unused member fixes it.
  - **Name files by what they hold, never by plan number** (owner, 2026-10-30). A new harness check, test or partial-class
    part goes into the existing file of its topic (`EditorCheck.Symmetry.cs`, `EditorCheck.Attach.cs`, a test class per
    feature), not a new `...NNN.cs` file; make a new file only for a new topic, named by the topic. The plan number belongs in
    the plan doc and the commit, not in a file name. Harness files live under `godot/Scripts/Harness/<area>/`; the old plan-numbered `EditorCheck` flags (`-sym633`, `-sym638`, `-elevon665`, `-shroud775`) still work as aliases of `-geartwin`, `-reflection`, `-elevon`, `-shroud` (plan 781).
  - Shell commands: short and single-purpose, with absolute paths. No `rm -rf` (use a fresh, uniquely named output folder per run),
    no helper run scripts or loops (launch Godot directly, one launch at a time, and make sure it exits), no Python except running a
    committed script under `docs/analysis-tools/` or `tools/` alone in the command (owner, 2026-10-29: no `-c`, heredoc, stdin,
    ad-hoc or chained Python; plan 735's blocked heredoc left a `python3.12` holding its folder; `guard-shell.ps1` enforces
    it; edit files with an editor tool), no long `cd … &&` chains. These trigger permission prompts that stop the work.
    **A step that destroys or discards work is always its own call** (owner, 2026-11-28): `git worktree remove`, `git branch -D`,
    `git reset --hard`, `git clean`, `git checkout --`/`git restore`, `git stash drop`, and any delete. Never join it to another step
    with `;`, `&&`, `||`, `|` or a new line; run the step before it, read its result, then run it. PowerShell's `;` runs the next step
    even when the last one failed: a commit that failed on its message was chained to `git worktree remove --force`, and the worktree's
    uncommitted edits were lost. `guard-shell.ps1` refuses such a chain (tests: `.claude/hooks/guard-shell.tests.ps1`).
  - Harness runs cap the frame rate: add `--max-fps 30` to every launch unless the check measures frame time (owner,
    2026-10-31: the laptop runs several agents). A harness window that shows on the desktop is a bug: stop it and report it.
  - Harness logs go to the run folder: launch with `--log-file <out>/godot.log` before `--` (plan 1793; a harness run without it is refused), and read the log there, not in the shared `app_userdata\Periapsis\logs`.
  - Harness runs are silent: launch Godot with `--audio-driver Dummy` (the owner may be in a meeting). The `sound` scenario reads
    player state, not the audio device, so it works the same.
  - Every Godot launch is in the background (`-harness`, or `-background` outside a harness run), including an exported build
    or an updater relaunch; plain launches put windows on the owner's desktop (plan 718's spike did, 2026-10-28). A short path
    for long-path problems may go under `C:\tmp\<unique name>` (owner, 2026-10-28) if the agent deletes it, and any drive
    mapping it made, before it reports. The shell guard allows exactly that delete: one command,
    `Remove-Item C:\tmp\<name> -Recurse -Force` (or `rm -rf /c/tmp/<name>`), nothing else in it, no wildcards.
  - Harness runs use temporary `-saves`, `-content-settings`, `-game-settings` and `PERIAPSIS_GAME_SETTINGS`, a fresh `-saves`
    folder each run, and low graphics quality unless the check is about visuals. Never touch the owner's real saves or settings.
  - **Screenshots meant to show colour or look are taken with the sun high over the spot** (owner, 2026-10-30): set the
    time of day or place so the sun is near overhead. A low sun tints the ground red or orange (plan 763's polar shot read
    as red ground) and long shadows hide the shape. Say in the report where the sun was if it could not be overhead.
  - No personal paths in committed files: write `<repo>`, `<scratchpad>` and the install as
    `C:/Program Files (x86)/Steam/steamapps/common/Kerbal Space Program` (or `<install>`), never a home folder or user name.
    The repo goes public.
  - Open design choices default to the original game's behaviour. Values come from install data or owner observations (labelled);
    owner design choices that improve on the original are recorded as such.
  - **What only the owner can settle goes on `docs/plans/owner-test-list.md`** (owner, 2026-12-09): a comparison with the original
    game, a bug the harness cannot reproduce, a design call, or a check on the owner's own machine. Add an item (what to do, what to
    expect, which plan) in the same branch and carry on; do not stop the work or wait for an answer. Each item starts with a tag saying
    where to test (`[Original, no mods]`, `[Original + mods: X]`, `[Periapsis, no mods]`, `[Periapsis + mods: X]`; owner, 2026-12-11)
    and goes under the section of its area.

- **Owner's words** (2026-10-31): "ghost parts" are editor parts that are not connected to the craft and float loose in
  the building (drawn partly transparent), not the placement preview.
- Never push without being asked, even after a commit/merge lands.
- After a squash merge, `git branch -d <feature-branch>` will always fail ("not fully merged") — that
  is expected, not an error. An orchestrator may `-D` a branch whose plan is merged without asking (owner, 2026-12-10),
  after checking it really is: the plan's commit is on `origin/main` after a fetch and no running agent uses the branch
  (orchestrator guide section 6). Anyone else confirms with the user before `-D`.
- If a "finish"/"ship it" signal arrives alongside a report that something in the plan's acceptance
  criteria doesn't work, ask which they mean rather than assuming.
