# Periapsis — Project Plan

**Goal.** Periapsis is an open-source, independently-implemented game engine that loads the data files of a
legitimately-owned install of the original game, runs on Unity 6, keeps 64-bit-scale world coordinates, and is
moddable by design rather than by accident.

**Model.** OpenMW / OpenTTD: original code, player-supplied assets, no game data redistributed.

Every item below is a checkbox with a verifiable done-condition. `[x]` items are actually complete.

---

## 0. Velocity — what accelerates and what doesn't

Prior-art timelines (OpenTTD ~5 years to mature, OpenRCT2 ~8, OpenMW ~12) calibrate **scope**, not **rate**.
None of those projects had current tooling, and the rate difference is not marginal — the three format specs
in this repository, including a corpus-validated parser harness that overturned two of its own earlier
conclusions, were produced in a single working session. That would have been a multi-week effort by hand.

Being precise about where that leverage applies, because it changes the plan's shape:

**Collapses to hours or days:** binary format reverse-engineering, loaders and serialisers, shader
authoring, UI scaffolding, test harnesses, corpus-validation tooling, the orbital-mechanics maths (textbook
material with closed-form test cases).

**Does not collapse — these set the calendar:**

- **Behavioural observation.** Someone has to fly the original, set up the scenario, and read the numbers.
  Irreducibly serial on human time.
- **The multibody solver.** Numerical stability and performance are empirical. You profile, tune, and
  discover the failure modes at 300 parts. Iteration is bounded by run time, not authoring time.
- **Unity integration debugging.** This project is its own evidence: the terrain and VAB-interior shader
  work took many rounds, and the decisive step was a human clicking an object in the Inspector and reading
  its name. Visual verification cannot be delegated.
- **Taste.** UI layout, control feel, what "good" flight handling is.

So the realistic model is: the data layer and simulation maths go fast; **M3 (launch to orbit) is where the
serialised human work concentrates**, because that is where physics tuning, visual verification and feel all
land at once. Plan for breadth to be cheap and M3 to be the wall.

---

## 1. Phase 0 — Foundations

### 1.1 Naming policy — trademark avoidance

Follows the OpenMW convention: the project does not use the original's marks in its own naming, and refers to
the original obliquely. **Decided: no use of the original game's title, its abbreviation, the species name, or
any celestial body name anywhere in project-authored text, identifiers, or user-facing strings.**

The governing distinction, which matters because a blanket find-and-replace would break the format specs:

| | Rule |
|---|---|
| **Project-authored text** — prose, docs, type and member names, log messages, UI strings, file and directory names | **Marks must not appear.** Use "the original game", "the reference install", "the home body", "the outer gas giant". |
| **Data identifiers** — strings a loader must byte-match against the shipped files | **Preserved verbatim, no exceptions.** Shader names such as `KSP/Bumped Specular`, the `.mbm` magic bytes `KSP`, asset paths beginning `Squad/`, the `.ksp` archive extension, and body names appearing as config values. |

The second row is not a loophole; it is the same principle as the provenance boundary in §1.3. These are
data-contract identifiers, quoted as data. Renaming them would make the specification wrong and the loader
non-functional. Where such a string appears in a document it should read as a quoted literal, never as prose.

- [x] Existing specs `01`–`03` scrubbed under this rule; all remaining occurrences are quoted data literals.
- [x] **Public project name: Periapsis.** Cannot follow the OpenMW/OpenTTD initials pattern, since the
      abbreviation is itself a mark to avoid. An orbital term: unencumbered, and thematically exact.
- [x] Neutral role-based names for celestial bodies established in `06` §3, with the data-literal mapping and
      the three pseudo-value selectors verified against the corpus. Single source of truth;
      the remaining work is the CI check and the one-module implementation.
- [ ] CI check: project-authored files contain no marks outside an allowlist of quoted data literals.

### 1.2 Licence — Apache-2.0, deferred to implementation

Settled in principle: **Apache-2.0**. It matches the stated intent of unrestricted reuse, avoids two real
GPLv3 problems for this project, and adds an explicit patent grant that MIT lacks.

Recorded for the record, since the reasoning should not have to be rediscovered: plain GPLv3 would likely
force **every mod to be GPLv3**, because plugins linked against the engine API are generally derivative works
— fatal for a project whose central selling point is the mod ecosystem. GPLv3 also sits awkwardly with a
proprietary engine runtime and with some distribution platforms' terms. If copyleft is ever wanted, use
GPLv3 *with a linking exception*, never plain GPLv3.

This is an implementation-phase concern, not a documentation-phase one — it does not gate any spec work.

- [ ] Add `LICENSE` when the first code lands.
- [ ] Dependency licence audit at the same time. **Anything requiring a commercial licence is out** — this
      already excludes the Lingoona grammar engine (§4.4).

### 1.3 Provenance discipline

The single decision most likely to determine whether the project survives contact with a rightsholder. The
difference between OpenMW (never troubled) and re3/reVC (DMCA'd and litigated) is authorship provenance, not
intent and not licence.

- [x] `CONTRIBUTING.md` exists, stating all of the following, **before the first external contribution**.
- [ ] No decompiled source in the repository — not in code, comments, commit messages, or issues. Not as
      reference, not commented out, not temporarily.
- [ ] A contributor who has read the decompilation of a subsystem does not author that subsystem. The
      existing `unity-merged/` tree is a *testing* asset and an *authorship* liability.
- [ ] All behavioural knowledge enters through one of two documented channels: a format spec derived from
      data files (as `01`–`03` are), or a dated behavioural observation record (§6).
- [x] Every format/requirements spec states its derivation method (`01`–`03`, `08`–`10`). Standard in `04`.
- [ ] Continuous enforcement: no decompiled material lands in-repo; authorship rule applied per contributor
      (process, not a one-time checkbox — keep open until CI + culture exist).

### 1.4 Asset-ownership gate

- [ ] Game refuses to start without a user-supplied path to an original-game install. **Design evolved,
      not merely unimplemented**: the product repo deliberately offers a "demo only" bypass (synthetic
      content, no install needed) alongside the install path, per `docs/plans/old-SANDBOX.md`'s free-play-without-install
      goal — a discrete product decision, not an oversight.
- [x] First-run flow locates the install, validates it, reports what was found. **Confirmed in the product
      repo** — `PathPickerUI` (browse/validate/save/skip-to-demo-only), `ContentRootService`, and
      `InstallValidator` (checks for `GameData` presence) are implemented and wired into both `unity/` and
      `tools/Headless` (`--install`, `--print-content-roots`).
- [ ] No game data in the repository or in any release artifact, including icons. Ongoing invariant, not a
      one-time task — kept open by design, same as §1.3's continuous-enforcement item.

### 1.5 Engineering baseline

- [x] Repo layout started under clean-room product root **`Periapsis/`**: `data/` (loaders),
      `tools/Validate/`, `tests/`, `docs/` (spec copies). Future: `sim/`, `unity/` beside `data/`.
      (Monorepo `format-docs/` remains the RE/spec workshop; implementers use `Periapsis/` only.)
- [x] `sim/` in C#, with **zero references to UnityEngine types**. **Confirmed in the product repo** —
      `Periapsis/sim/` is now a ~14-subsystem, corpus of `.cs` files (Aero, Bodies, Config, Craft, Frames,
      Math, Orbit, Physics, Presentation, Resources, Save, Thermal, Time, Vessel, World) with zero
      `using UnityEngine` occurrences anywhere under `sim/`, 320 passing tests. Not CI-enforced yet, only
      grep-confirmed.
- [x] Unity **6** (latest), not the original's 2019.4 engine. **Confirmed** — `unity/ProjectSettings/
      ProjectVersion.txt` records `6000.3.21f1`.
- [ ] CI on commit one: build, unit tests, corpus-validation harness (§2.4).
- [ ] Fixed architectural decisions recorded in-repo:
      float64/int64 authoritative coordinates; engine as presentation only, fed camera-local float32;
      data-driven content; versioned plugin API.

---

## 2. Phase 1 — Data layer

### 2.1 Complete

- [x] **Config container spec** (`01`) — full lexical/structural spec; zero parse anomalies across 753 files.
      Draft 4: clean-room trial feedback (G1–G5) — `//` after `=` only, surplus-`}` empty-stack rule,
      `.loadmeta`, stock quirk tolerances §10.3, write empty `key = `.
- [x] **Texture pipeline spec** (`03`) — `.mbm` fully specified; DDS/PNG subset characterised; stem-search
      reference resolution rule established (100% resolution, versus 1.4% for naive filename matching).
      Draft 2: subpath resolve rules + empty-table note (clean-room Round 2 G6–G7); counts re-verified
      independently (1341/1341).
- [x] **Model container, nearly complete** (`02` draft 9) — every chunk type decoded; **701/702** byte-exact
      under corrected mesh rules (multi-submesh `[19]` repeat, mesh sub-tag 20 = bone weights, `vc=0` empty
      tag 20 — G10–G12). Residual: **1** file (`decouplerRadialHDM.mu`). Materials both schemes; 27 shaders;
      animation (tag 2) and skinned mesh (tag 9) fully laid out. Open: 13 old shader indices. **Product
      loader has landed** — `Periapsis/data/Model/MuReader.cs` + `MuMeshExtractor` are merged and in active
      use by `PartLoader`/`MeshConverter`, rendering real stock parts with real geometry, textures, and
      materials in the `PartsViewer`/`FreePlay` Unity scenes (confirmed in the product repo).

### 2.2 Model container — close the gaps

- [x] **Mesh payload fully decoded** — tagged sub-array stream, all arrays optional except positions;
      **2121 of 2131 mesh chunks parse exactly (99.5%)**. See `02` §8.2.
- [x] **Normals vs tangents settled.** Sub-array 17 = normals (mean \|dot(face normal)\| = 0.9884),
      sub-array 18 = tangents (0.0414, \|w\| = 1 in 87,886 of 87,886). Both are stored; neither needs
      synthesising. `02` §8.3.
- [x] **Tag 25 characterised** — was the largest unknown. A wrapper: two flag bytes then an embedded mesh in
      the tag-7 layout. **1005 of 1006 parse (99.9%)**, header constants matched 1006 of 1006. `02` §8.7.
- [x] **Tags 22 and 32 discovered** — neither appeared in the earlier vocabulary scan, which only sampled the
      position after a tag-24 chunk. Tag 22 is the renderer, following the mesh in 2097 of 2121 objects.
      The `02` §6 vocabulary is a lower bound, not an enumeration.
- [x] **Child-object framing settled** — a tag-0 chunk immediately precedes every child object, 1851 of 1851
      occurrences. `02` §8.9. **Overturned in draft 7, then reinstated in draft 10 and now `[C]` on the whole
      corpus:** the "naked" un-prefixed headers that overturned it were two chunk-sizing errors swallowing the
      tag-0 word (`02` §8.8.1, §8.10). All **6,296** objects in all 702 files are tag-0-introduced. The
      original claim was right; its evidence (a scan, not a walk) was too weak to defend it, which is why it
      lost a round it should not have.
- [x] **Object chunk lists have a terminator, and it is tag 1** — `02` §8.9.1, draft 10. This closes the
      hierarchy's *shape*, which byte-exactness had left undetermined. See §10 item 31 for the oracle scores.
- [x] **Tag 22 extent and shape decoded** — size is exactly `18 + 4k`; constant prefix, six invariant flag
      bytes, then a run of `1` values whose semantics are unexplained. `02` §8.8.
- [x] **Termination dependency corrected.** It cannot be validated before every chunk extent is known, because
      the only sound test is a parser consuming an object tree exactly. Earlier drafts had this backwards.
      Trailing child counts refuted. `02` §8.9.
- [x] **Chunk size table established** — exact sizes for tags 0, 1, 2, 8, 22, 23, 24, 26–31, plus computed
      extents for 7 and 25. **A walker consumes 5397 of 5613 object spans exactly (96.2%), zero overshoots.**
      `02` §8.8.
- [x] **Key insight: runs of `01 00 00 00` are sequences of tag-1 chunks, not payload.** This corrected tag 22
      from 18 bytes to 4 and revealed tag 8 as the real renderer. `02` §8.8.
- [x] **Tag 2 identified as the animation carrier** — clip count then named clips (`IntakeCircularHeat`,
      `InflatableHS`). Reassigns an earlier guess that put animation on tag 9. `02` §8.10.
- [x] **Tag 9 identified as skinned mesh** — payload carries a bone-name run (`Joint01`…`Joint06`,
      `Joint_Center`, `FlagFin`). 27 occurrences, on exactly the articulated parts one would expect. This is
      what blocks crew models. `02` §8.11.
- [x] **Tag 32 signature found** — first six `uint32` are `0xFFFFFFFF` in all 29 occurrences (`distinct == 1`
      per position). Meaning unknown, but recognisable unambiguously. `02` §8.12.
- [x] **Proved these chunks are not length-prefixed** — tested the first six payload fields of tags 2, 9 and 32
      against size, size−4 and size−8: zero matches anywhere. A loader cannot skip them, it must decode them.
      `02` §8.13.
- [x] **Tag 2 (animation) fully decoded** — clips, curves, five-field keyframes, and the trailer.
      **140 of 144 parse exactly.** Empty strings are legitimate for both target path and default clip name.
      `02` §8.10.
- [x] **Tag 32 fully decoded** — a per-vertex `int32` array. Size ÷ mesh vertex count = 4.00 across all 29;
      the smallest is `-1` × 136 where the mesh has 136 vertices. `02` §8.11.
- [x] **Tag 9 (skinned mesh) fully decoded — 27 of 27 parse exactly.** Bone names, then a mesh, then sub-tag 20
      bone weights at 32 bytes/vertex (Unity `BoneWeight`), then a constant `21` plus a repeat of `boneCount`
      (previously "8 unidentified bytes", the values are now known even though `21`'s purpose isn't), and
      bind-pose 4×4 matrices at 64 bytes/bone. Solved by fitting the distance to the index marker, not by
      guessing composition. `02` §8.12.
- [x] **Every chunk type in the corpus is now decoded** — 18 tags. **The walker consumes 5593 of 5613 object
      spans exactly (99.6%), zero overshoots at every stage.** `02` §8.8.
- [x] **Termination hypothesis space narrowed by recursive testing** — chunk-count-after-transform refuted
      (702/702 fail), trailing child count refuted, tag 1/22 terminators no better than stopping at an unknown
      tag. Best rule reaches 467/702 files but finds only 3,644 objects against 5,613, so it is structurally
      wrong where it is arithmetically right. `02` §8.9.
- [x] **Object chunk-list termination — solved.** Root cause of the earlier 235-file gap: an object can
      begin with no preceding tag-0 marker at all (a "naked" header), which the previous "stop on unknown
      tag" rule couldn't recognise; a second, independent gap was one extra trailing float some object
      records carry before their tag-24 chunk; a third was that tag 24 can be entirely absent (format
      version 0); a fourth, found last, was that tag 8 (renderer) is variable-length, not the fixed 14
      bytes previously assumed (see `02` §8.8.1 — a genuine spec correction, not just a termination fix).
      Fixing all four took byte-exact whole-file parsing from 467/702 to **690/702 (98.3%)**. See `02` §8.9.
      Residual 12 files: 11 trace to the pre-existing chunk-payload edge cases below, and exactly one
      (`decouplerRadialHDM.mu`) has a still-open 28-byte gap documented with exact byte offsets in `02` §8.9.
      Open follow-up: true parent/child depth for naked continuations isn't independently verified (byte
      consumption is).
- [x] **Mesh edge cases that blocked whole-file parse — closed** (G10–G12 / `02` draft 9). Older “20 span
      edge cases” list was largely multi-submesh + sub-tag 20 misreads, not unknown tags.
- [x] **Unidentified fields inside sized chunks — mostly closed out.** Texture-table trailing `uint32`:
      narrowed to "not referenced by any material property in this file's own list" with a real
      cross-reference (904 property-bound texture refs across 396 files, 100% trailer-0; not full corpus
      coverage — older-scheme materials aren't cross-referenced). Material property type 2: measured
      4-byte payload, occurs only on int/enum-flavoured properties; type 1 confirmed absent from the whole
      corpus. Tag 9's 8 mystery bytes: a constant `21` then a repeat of `boneCount`. Still genuinely
      unknown: tag 8's two flag bytes, its zero-material 6-byte constant suffix, and the mesh header's
      constant `13`. `02` §10.
- [x] **Cross-checked naked-continuation depth attribution against animation target-path strings (§8.10).**
      99.6% (10,485/10,531) of hierarchy-relative paths are consistent with the parser's tree depths, zero
      outright contradictions. Not fully conclusive — see `02` §8.9 for the 46 unmatched paths and an
      unresolved discrepancy (exact immediate-child depth only matches 14.8% of paths; "any descendant"
      matches 99.6%, and the two readings haven't been reconciled).
- [x] **Animation data (tag 2) fully decoded** — clips, curves, keyframes; **140/144** parse exactly.
      Runtime wiring still needed for gear/panels/ports/robotics. `02` §8.10.
      *(Plan previously mislabeled this as tag 9.)*
- [x] **Skinned meshes (tag 9) fully decoded — 27/27.** Runtime skinning still needed for crew models.
      `02` §8.12.
- [x] **Mesh sub-tag 20** — bone-weight block (not vertex colour); empty when `vertexCount = 0` (`02` §8.2.2).
- [x] **Shader index → property layout for all 14 old-format indices** (plan 055). All 370 payloads
      decode exact; 481/481 texture slots valid; 65/65 distinct `_BumpMap` textures pass a per-pixel
      unit-normal test (alpha/green-packed) vs 4/249 `_MainTex` controls. Property-name assignments are [P] from signature matching;
      `docs/02` §7.2 updated.
- [x] **Thermal PART keys specified** (2026-10-03, Periapsis plan 070) — `09` §2.7.1: PART-anchored census over
      **565** PART nodes: `maxTemp` 556/565 (421 with `// = N`, effective value = text before `//` per `01`
      §2.2), `skinMaxTemp` 32/565 and never below `maxTemp` (0/32), `emissiveConstant` 218, `thermalMassModifier`
      133, `heatConductivity` 78, `heatProduction` 0 as a PART pair but 58 inside engine `MODULE`s; 9 parts lack
      `maxTemp`. Tool: `analysis-tools/thermalkeycensus.py`. Meaning of `maxTemp` queued as observation Q-09-maxTemp.
- [x] **Crew in saves specified** (2026-10-04, Periapsis plan 071a) — `01` §12.4.1: `ROSTER` under `GAME` in
      75/75 saves, 2,069 `KERBAL`s with key presence and enum values; `crew =` occupancy resolves to a roster
      name 87/87; state vs occupancy (`type = Crew`): aboard ⇒ `Assigned` 85/85, `Assigned` ⇒ aboard 85/87; EVA
      vessels single-PART `kerbalEVA`/`kerbalEVAfemale` (n = 2), flags single-PART `flag` 98/98. Tool:
      `analysis-tools/savecrewcensus.py`.
- [x] **`.mu` loader in product `Periapsis/data/`** (from clean-room Round 3). **702/702** whole files parse with **0** naked-header
      recoveries (2026-10-10, plan 103): the last residual, `decouplerRadialHDM.mu`'s 28-byte gap, is tag 6, a
      box collider (size then centre, `02` §8.9 "Closed", [P], 1 chunk in 1 of 702 files). Earlier bar was 701/702.
      **Object tree matches rule P in 702/702** (2026-10-08, plan 079). `MuMeshExtractor` carried the retracted
      tag-8 `N == 0` (16 → 12 bytes, `02` §8.8.1) and tag-2 trailer (5 → 1 byte, §8.10) sizes. Each swallowed
      a tag-1 close marker in 11 files, nesting later siblings under the wrong parent; 9 of them visibly
      (launch clamp, telescopic and radial ladders, Terrier, Poodle, Spider, Puff, large SAS, radial HDM
      decoupler). Naked-header fallback recoveries **157 in 146 files → 0 in 702**, now exposed as
      `ModelExtract.RecoveredObjectHeaders` and pinned by `MuObjectTreeTests`. The "`N == 0`" renderer is the
      **version-0 layout** (`uint32 count` + indices, `02` §8.8.1 `[P]`). With it read, 34 of 35 v0 renderers
      bind their own material (the HDM's table is empty), and the clamp truss draws cut out.

### 2.3 Remaining formats

- [x] **`.craft` and `.sfs` are the same format as `.cfg`** — the check paid off. The document-01 parser reads
      both unchanged: **220 `.craft` files, 0 anomalies**; **75 `.sfs` files, 1 anomaly** which is a genuinely
      malformed shipped file. Two planned specs collapse into one already-complete spec. `01` §10.
- [x] **Extended-corpus stress properties documented** — empty values go from 8 in `.cfg` to **48,735** in
      `.sfs`; depth from 4 to 9; `.craft` puts 2,619 pairs at file scope. A parser validated only against
      `GameData` looks correct and then corrupts saves. `01` §10.1.
- [x] **A stock save file is malformed** (`saves/training/J_Asteroid2.sfs`, surplus `}` at EOF), so the
      original parser tolerates an unmatched closing brace and an independent one must too. `01` §10.2.
- [x] **`.sfs` / `.craft` writing specified** — container emission rules, `GAME`/`ORBIT`/`VESSEL` shape,
      craft file-scope headers, round-trip tests W1–W7: `01` §12. Implementation still open; byte-identical
      stock files are a non-goal.
- [x] **`.ksp` archives identified as Unity AssetBundles** (`UnityFS` signature). **Five different producing
      Unity versions ship together** (5.4.0p4 through 2019.4.18f1), so loading them via a modern engine API is
      not viable across the range — an independent reader or skipping them are the two options. `08` §1.
- [x] **Audio is standard** — 85 `.wav` (24-bit stereo PCM, 48 kHz) and 1 `.ogg`. No proprietary wrapper. `08` §2.
- [x] **`.loadmeta` is the same text container** — file-scope pairs only, exercises empty values and repeated
      keys. `08` §3.
- [x] **Bundle directory reader written** — header, LZ4HC blocks-info decompression, node table. **219 of 228
      bundles read.** All use LZ4HC, no LZMA; headers are big-endian unlike every other format here. `08` §1.3.
- [x] **Non-encyclopaedia bundle sizes measured** — the core bundle holds ~21 MB uncompressed (2.3 MB
      serialised + 18.5 MB resource stream), so it is not incidental content. `08` §1.4.
- [x] **Crew figure located and its clips inventoried** (`30`). Not a `.mu` (0 of 702 contain the rig): 28 figure
      prefabs in `sharedassets0.assets`. `Animation` (406 of 406) and `AnimationClip` (474 of 474) consumed exactly,
      corpus-wide; 831 of 831 figure `SkinnedMeshRenderer`s with bones = bindposes, skin-weight oracle 0 failures over
      242,982 vertex visits, 0 blend shapes. Walking figure: **86 clip slots**, 174 distinct legacy clips reachable, every
      non-resolving curve path classified (157 = 116 rig controls + 35 sibling-only + 6 orphan). Non-legacy binding path
      = CRC-32 of node path, 127 of 132 clips fully bound; facial expression is bone animation on the in-cockpit figure.
      Open: decoding non-legacy clip values, bind-pose matrix order, state-to-clip mapping (observation). `30` §9.
      *Later (2026-10-18): non-legacy values decoded (`30` §5.5); bind-pose order closed (row-major, plan 348); the state-to-clip mapping is a documented `[H]` table in the product.*
- [x] **Crew figure drawn and animated in the Godot head** (plan 348, `30` §11): `data/Scene/CrewFigureReader` + `FigureAnimator`, 831 of 831 renderers and 28 of 28 roots read, bind poses row-major,
      the male or female walking figure skinned and playing 28 of its 86 clips by state on EVA.
- [x] **Live crew portraits in the flight Crew window** (plan 352, `30` §11): `data/Scene/MecanimClip` reads the non-legacy clips (167 of 167 clips, 87,636 curves with first and last value equal to the clip's own delta,
      127 of 132 clips of the player file bound by CRC-32 to an Animator's hierarchy); the in-cockpit figures play three layers by `[H]` table (`sim/Presentation/CrewPortraitRules`).
- [x] **Crew interiors and the first-person view** (plan 403, `32`): `data/Interior` reads every crewed part's internal space and its props (23 of 23 rooms built, 62 of 62 seats, 824 of 824 props placed, 23 of 23 eyes inside their room, harness `iva-spaces`), the room sits in its part by a measured turn `[P]` (best on 22 of 23 parts, mean share inside the hull 0.979 against 0.958 for the next turn), the C key steps the external view and each occupied seat with mouse look and the real world through the windows (`sim/Presentation/IvaRules`, `godot/Scripts/Iva`), the people sit in their seats with their plan 352 clips; built only on entering and freed on leaving (node counts equal before and after), 0.3 ms a frame for one person and about 1 ms for three. **Found on the way: the `.mu` camera chunk (tag 30) is 45 bytes, not 49; the 4 bytes after it are the object's own close marker, so every camera object had swallowed its siblings (`02` section 8.9.1, 58 of 58 seat transforms inside their rooms after the fix, 49 of 58 before).**
- [x] **Science definitions, situations and subjects** (career step 04, plan 404, `33`): `ScienceDefs.cfg` read in full (18 of 18 definitions, zero unread keys; 15 of 18 biome-bound somewhere, the bit tested is the situation's own), the per-body multipliers and the flying and space thresholds **found in the body objects of `sharedassets9.assets`** (17 of 17 by one locator rule; thresholds fall below and above the atmosphere depth in 5 of 5 atmosphere-bearing bodies; slot labels `[P]`, slots 6 and 7 equal on 15 of 17), `ModuleScienceExperiment` (36 modules, 28 of 358 parts, 36 of 36 ids resolve), a situation classifier with hysteresis `[H]` (`sim/Science`), the subject id `experiment@BodyNameSituationBiome`, and a "Science subject" section in the debug window. Nothing is collected or scored yet (step 05).
- [x] **EVA controls of the original** (plan 358): Space jump (`maxJumpForce` of the person part, strength `[H]`), R switches the jetpack (the RCS switch; `linPower`, `PropellantConsumption` from the install's person part), W/S/A/D/Q/E/Shift/Ctrl by `Qwerty.cfg` `EVA_*`, the person's right-click menu (Plant flag, Board, jetpack, ladder, parachute), jump and `jp_` clips. Jump 1.19 m against 1.23 m expected, pack burn 10.4 m/s against 10.4 expected, harness `eva -eva-script controls` all steps ok.
- [x] **The Crew window and the EVA press without a hitch; hatch exit; A/D turn, Q/E strafe** (plan 362): the engine-side crew work is stepped ahead of the press (`CrewWarmup`), a left craft's nodes are handed over instead of rebuilt (`VesselNodes`), a person steps out of the part's `Airlock`-tagged hatch (`data/Parts/AirlockData`, `docs/02` §5.1). Crew window press 47 to 51 ms with a 295 ms stall before, 0.5 to 0.7 ms with an 8 to 20 ms stall after; EVA press stall 577 to 660 ms before, 23 to 25 ms after (the sim's own switch of control, 16 to 26 ms, is what is left). `docs/plans/362-crew-window-hitch.md`.
- [x] **No freeze on the Crew window or EVA in normal play** (plan 367): the owner's path (hub, runway, Aeris 4A) never started the crew prefetch or warm-up, and `Ready` said "build and wait", so Crew froze 7.5 s and EVA 14.4 s (Debug decoded each BC7 suit texture in 3 to 7 s, 10 x slower than Release). Prefetch from the menu for both sexes, `Ready` starts it and never waits, warm-up from the hub, EVA shows a stand-in until the figure is built, the data layer is compiled optimised. `-perf-log <file>` writes the stalls with their phases; `PERIAPSIS_CREWFLOW` scripts the flow. After: Crew no stall, EVA 70 ms (ordinary 21), prefetch 24 s to 2.6 s. `docs/plans/367-crew-freeze-real.md`.
- [ ] Parse Unity *SerializedFile* node payloads to answer whether any bundle content is load-bearing for
      gameplay. One clearly-scoped parser, no longer unbounded. `08` §1.4.
- [ ] Fix the 9-bundle edge case in the directory reader.
- [x] **Editor-interior ambient crew and vehicles (2026-10-23)**,
      `observations/OBS-2026-10-23-editor-ambient-crew-and-vehicles.md`, for a Periapsis research request.
      - The interiors are `level12`–`14` (hangar) and `level15`–`17` (assembly building).
      - The figures are inline scene objects: 41 per hangar scene, 40 per assembly-building scene. There are 9
        kinds, each with its own clip set (stored names listed).
      - They use the full-size figure rig at net scale 1.000 in all 6 scenes.
      - Each actor's behaviour component is exactly `float, n, n × PPtr<waypoint>, int32 0`: **243 of 243** actors
        consumed exactly.
      - There are 35 waypoint nodes per scene. Walk clips are in place; the movement law is runtime (negative
        result).
      - Vehicles exist only in the tier-3 scenes: baked looping 30 s / 62 s clips on the prop groups (keys
        dumped). `level17`'s clip carries a curve for a truck that isn't in the scene.
      - There are 0 `AudioSource`s in all 6 scenes.

      New modes: `assetprobe ambientcrew`, `clipkeys`. Not yet promoted into `17`.

### 2.4 Validation harness

- [x] **Contract written** — CLI, exit codes, format modules, profiles (`ci-minimal` / `m1-gate` /
      `nightly-full`), JSON report, allowlists: `13-validation-harness.md`.
- [ ] One command walks a stock install and reports files parsed, files failed, unknown constructs, bytes
      unconsumed — *implementation* (`13`). **"Zero anomalies across the corpus"** remains the bar for
      completed formats.
- [ ] Wired into CI (skip gracefully when no `--root`).

---

## 3. Phase 2 — Simulation core

Headless, unit-testable, built from published physics. No behavioural extraction needed — this is textbook
material, which is why it should come from textbooks.

**Requirements surface:** `09-simulation-core.md` (rev.2). Pure contracts and equations; no `sim/` code yet.
Body \(\mu/R/R_{\mathrm{SOI}}\) tables are **not** in GameData text nor as plaintext field/value pairs in
scanned Unity assets (`09` §1.2.1). Residual extraction path: Unity `PSystemBody` serialisation or
behavioural dump. The `SerializedFile` container that would hold `PSystemBody`'s serialised fields is now
specified (`14-planetary-scene-data.md`) — object table validated at zero anomalies across 39 files — but
locating the specific `MonoBehaviour` objects and decoding their field layout (blocked on `enableTypeTree =
false`, `14` §3 and §8 item 2) has not been done.

### 3.1 Coordinates and frames

- [x] **Contract written** — frame set, projection purity, precision regimes: `09` §1.1, §2.1.
- [x] float64/int64 world state; frame hierarchy (inertial, body-fixed, vessel-local) — *implemented*.
      **Confirmed in the product repo**: `sim/Math` (`Vec3`/`Pose`/`Quat`, float64), `sim/Frames`
      (`FrameId`, `BodyFixedFrame`), `sim/World` (multi-vessel container, shared UT).
- [x] Camera-local float32 projection for presentation — *implemented*. **Confirmed**: `sim/Frames/
      CameraProjection.cs` (float64→float32), `sim/Presentation/` (`RenderFrameSnapshot`,
      `SimPresentationAdapter`), `unity/…/DisplayScale.cs`.
- [ ] Precision test suite asserting positional error bounds at home-body surface, low home orbit, and
      outer-gas-giant distance. Done when the sim/render seam has its own regression tests. **Not
      distinguished from the general test suite** (515 tests total) in the product repo — a dedicated
      precision-regression suite specifically for the render seam was not confirmed as its own thing.

### 3.2 Orbital mechanics

- [x] **Contract written** — `ORBIT` eight-field save schema (SMA/ECC/INC/LPE/LAN/MNA/EPH/REF), situation
      tokens, SOI state machine, rails/physics modes: `09` §1.3, §2.2–§2.4.
- [x] **`ORBIT` angle units closed** — `INC`/`LPE`/`LAN` = degrees, `MNA` = radians, falsified on **138 / 138**
      stock scenario orbits (`09` Q2, §1.3).
- [x] **Partial `REF` map** — indices 0,1,2,3,6,8,13,16 locked to roles via scenario+SMA evidence (`09` §1.2).
- [x] Keplerian elements; state-vector ↔ elements conversion — *implemented*. **Confirmed in the product
      repo**: `sim/Orbit/StateVector.cs`, `OrbitalElements.cs`, `TwoBody.cs` (ellipse + hyperbola),
      `OrbitalMath.cs`/`OrbitalBasis.cs`.
- [ ] Universal-variable propagation, validated against closed-form cases. `TwoBody.cs` covers the
      ellipse/hyperbola closed-form cases directly rather than via a universal-variable formulation
      specifically — leaving this unchecked rather than claiming a technique not confirmed.
- [x] **Patched conics with SOI transitions.** The transition logic is where subtle bugs live. **Confirmed
      in the product repo**: `sim/Bodies/SphereOfInfluence.cs`, `sim/Vessel/RailsPropagator.cs`; exercised
      end-to-end by `tools/Headless`'s `--near-body` (multi-body SOI placement, e.g. moon low orbit) and
      SOI-change reporting.
- [x] Manoeuvre nodes, Δv budgeting, transfer solving. **Confirmed**: `sim/Vessel/ManoeuvreNode.cs`,
      `HohmannPlanner.cs`, `sim/Orbit/HohmannTransfer.cs`/`HohmannPhase.cs`/`TrueAnomalyTiming.cs`/
      `RelativePhase.cs`; Headless `--dv-prograde/normal/radial`, `--dv-at`, `--hohmann-to-alt`.
- [x] Time warp: on-rails propagation, physics integration, and the handoff between them. **Confirmed**:
      `sim/Time/TimeWarp.cs`, `sim/Physics/HandoffPolicy.cs`/`FlightMode.cs`/`PhysicsIntegrator.cs` (RK4),
      `PoweredPhysics.cs`; Headless `--physics`/`--no-handoff`/`--warp`.

### 3.3 Atmosphere and aerodynamics

- [x] **Data contracts inventoried** — `Physics.cfg` drag/lift multipliers, seven `DRAG_*` curves,
      four `LIFTING_SURFACE` sets, thermal/mach blend scalars; `PartDatabase` drag-cube **787 / 787** lines
      with exactly 24 floats; engine `atmosphereCurve`: `09` §1.4–§1.5, §2.5–§2.7.
- [ ] Atmospheric model driven by per-body curve data from the config layer — *needs body catalogue (Q1)*.
      **Partial**: `sim/Aero/ExponentialAtmosphere.cs`/`AtmosphereSample.cs` implement a synthetic
      exponential-density model (Headless `--atmosphere`), but it is not yet driven by the real per-body
      curves `16-atmosphere-data.md` now specifies — that wiring is still open.
- [ ] Per-part drag and lift; body-oriented aero, parameterised from part data. **Partial**: `sim/Aero/
      DragForce.cs` implements a simple whole-vessel Cd·A drag term, not a per-part model.
- [ ] Reentry heating — feeds `_TemperatureColor` / `_BurnColor` (§4.2). **Sim-side partial**: `sim/Thermal/`
      (`ThermalModel`, `ThermalProfile`, `ThermalState`) implements a synthetic conv+rad heating model with
      sticky overheat failure (Headless `--thermal`), but wiring it to the `_TemperatureColor`/`_BurnColor`
      shader properties in `unity/` is not confirmed — those shaders themselves aren't implemented yet
      either (§4.2).

### 3.4 Structural dynamics — **top risk, also the biggest prize**

- [x] **Principles recorded** — graph cut/merge invariants, joint break global factors from `Physics.cfg`,
      ADR-008 prototype gate restated: `09` §2.8.
- [ ] **Prototype first, commit second.** Set a performance target in part count before writing the real
      implementation.
- [ ] Reduced-coordinate multibody formulation, joint flex as a modelled property rather than solver noise.
      This is the one place to be decisively better than the original, whose wobble is an artefact of
      per-part rigidbodies in a general-purpose solver.
- [ ] Fallback if too slow at high part counts: constrained rigidbodies with stiff joints, i.e. the
      original's approach done carefully.
- [ ] Profile at 50 / 150 / 300 / 600 parts. Done when the target holds at the chosen ceiling.

### 3.5 Vessel systems

- [x] **Resource definition table complete** — all 10 stock `RESOURCE_DEFINITION` rows with density,
      `flowMode`, `transfer`; five `flowMode` tokens counted on parts; transfer radius 250 m in saves:
      `09` §1.6. Reachability algorithms still **[H]** (`09` Q4).
- [x] Resource flow honouring the `flowMode` semantics enumerated in the config data — *implemented*.
      **Confirmed in the product repo**: `sim/Resources/` (`ResourceDefinition`, `ResourceFlowMode`,
      `ResourceTank`, `ResourceInventory`, `SimpleThruster` — rocket-equation thrust); Headless
      `--flow-mode` (AllVessel/StagePriority/NoFlow).
- [x] Staging, decoupling, docking. **Confirmed**: `sim/Resources/Staging.cs`, `sim/Vessel/
      DockingProximity.cs`; Headless `--activate-stage-at`, `--stage-dry-drop`, `--decouple-at/fraction/sep`
      (free-standing debris split, no prior dock needed), `--try-dock`/`--try-undock`.
      **Flight staging (plans 045, 046):**
      - Staging splits on decouplers, stack and radial. Surface-attached parts take their parent
        from `srfN`.
      - The split gives an `ejectionForce` push, in kgf·s.
      - Only engines of fired stages burn, with thrust summed over them.
      - Each engine drains only its own decoupler-bounded section. A dry section drops out while
        the others keep burning.
      - Plumes, gimbal animation and engine shrouds follow the part tree.
      - The HUD shows per-stage burn and fuel rows.
      - Sim suite 1165/1165.
      - Open: per-resource flow modes (monopropellant engines should feed vessel-wide), and
        activated-engine save round-trip.
- [x] Rocket performance parity (plan 047): propellant mix + pressure-dependent Isp + editor readout fix.
      **Implemented**: `SimpleThruster` carries a propellant mix (mass fractions from volume ratios ×
      resource densities) and vacuum/sea-level Isp endpoints. `PoweredPhysics` drains all propellants
      in the mix and evaluates thrust at ambient pressure. `ThrustHUD` fixed unit error (e.Mass was
      tonnes, now converted to kg), shows SL TWR as headline, and both SL/vacuum Δv. Sim suite
      1172/1172 green. Headless: `launch.craft` burns 58–60 s with both propellants depleted
      (reference ~58 s). Open: real-atmosphere/drag parity not yet measured.
- [x] Ascent drag (plan 048): drag occlusion from the attachment graph + cube label fallback.
      **Implemented; accepted as playable (altitude −10.2 % residual open).** `sim/Aero/DragOcclusion.cs` (stack contacts
      reduce both facing faces by min area; surface contacts only the child's face),
      `sim/Aero/DragCubeLabelChoice.cs` (`Default` → `Fairing`/`Clean` by fairing-node occupancy →
      retracted/packed → first label; 89 of 491 part entries fall back to first label). Headless
      `--drag-breakdown`: `launch.craft` CdA at Mach 1.05 goes from 3.26 m² (047 flight) to 0.30 m².
      The first Editor flight exposed a frame error in `VesselAeroSampler` (cubes sampled side-on);
      fixed. Editor F6 flight: burn 58.4 s, drag 12.2 kN at 344 m/s (047: 117 kN), flameout
      1863 m/s / 40.4 km (reference ~1950 / ~45: speed −4.4 %, altitude −10.2 %). Sim suite
      1194/1194. Open: altitude residual; deployment-state labels. Lifting surfaces (plan 049): frame fixed
      (normal from the module's axis, default part +Z, through the body basis; sin α = v̂ · n̂);
      area = 3.51 × deflectionLiftCoeff [P]; no liftMultiplier on lift [H]; module curve set,
      axis and required-free node honoured. Finned launch.craft in the Editor: 30° pitch
      disturbance back under 3° in 2.3 s; flameout 1831 m/s / 38.1 km. Open: lift-scale reference,
      body lift, stall angle, rotor blades.
      Lift-scale reference (2026-10-11, owner-run in the decompiled reconstruction, `[P]` ceiling):
      `OBS-2026-10-11-wing-lift-reconstruction.md` — `Aeris 4A` wing-surface lift 222 / 405 / 546 kN at
      100 / 160 / 256 m/s, AoA 7°, 500 m (12-case table, AoA 0–10°); lone `deltaWing` 87.5 kN at 160 m/s, 7°;
      lift-off 92.7 m/s at 9.5°. Periapsis (plan 168) is 9.6–10.1× lower over all three speeds; lift-off 367 m/s.
      Body lift vs AoA + home terrain grid (2026-10-14, same `[P]` ceiling):
      `OBS-2026-10-14-terrain-grid-and-body-lift-reconstruction.md` — 5 lone parts × AoA 0/3/7/10/15 at
      100 m/s, 500 m (matches §4.9 to ≤ 0.6 %); 2,121 exact-point terrain heights. The layers add back up
      to the altitude to 0.000 m at all 2,121; elevation-map layer max 2,953 m, procedural layers up to +1,925 m.
- [x] Parachutes (plan 050): `data/Parts/ParachuteData.cs` (`ModuleParachute` keys; 5 of 5 stock
      chutes parsed), `sim/Craft/ParachuteState.cs` (Stowed → Armed → semi → full → Cut, rates from the
      module), `sim/Aero/DragCubeBlend.cs` (state → cube, linear blend across transitions) via
      `VesselDragOcclusion.CubeOverrides`; staging now adds chutes to `ActivatedPartIds`. Mk16-XL
      `DEPLOYED` drag area 93.7 m² through `VesselAeroSampler` (= the probe; the plan's 234 m² was an
      arithmetic slip). Headless reproduction, pod + Mk16-XL + decoupler + FL-T200 + LV-T45, chute
      staged at 6 km: semi-deploys on staging (0.55 atm), full deploy starts at 997 m, 14.0 m/s at
      200 m, touchdown 13.96 m/s, not crashed, cut 0.02 s after landing; peak deceleration 2.9 g,
      largest one-step change 6.6 m/s². Sim suite 1216/1216; data suite 569/570 (the one failure, `FacilityTextureDecoderTests.MaterialTextureProperties_IndexIntoEntryTexturePptrs`, fails on a clean tree too). Open: landing-speed reference
      (`known-bugs.md`), Editor flight, canopy visuals, heating, saves.
- [x] Known-bugs sweep (plan 051): every fixable `known-bugs.md` entry fixed or found fixed, and moved to
      Resolved with evidence. Flight saves now keep lit engines, chute states and the manoeuvre plan
      (`PERIAPSIS_*` keys on `VESSEL`, all optional), and a resumed engine burns on the first step
      (`FlightPersistenceTests`: dark when the key is stripped). Chute state moved onto the world
      vessel record and split on staging. The HUD stage stack lists engine/decoupler/chute stages
      and marks the stage Space fires (`StageStackTests`). The editor writes stock `attN` on both
      parts and a real `size`; the loader reads both conventions. The manoeuvre ghost line stops at
      the surface. Hub camera ground clamp. Instrumentation removed (`sim/`+`data/` have no Console/Debug
      writes). The facility texture test now passes: 10 of 1859 slots are legitimately unbound.
      Suites: data 570/570, sim 1227/1227. Headless ascent (`launch.craft`) and 050 recovery flight
      identical to `main` (flameout 58.38 s / 1721.07 m/s; touchdown 14.264 m/s). Open: Editor checks
      (scenes rebuild for StartMenu `SettingsPaneUI`, HUD rows, save/load, hub clamp, jettison).
- [x] Stage icons and editor usability (plan 052): `StageIconKind` enum + classifier (explicit
      `stagingIcon` key first, module rules fallback; 66 stageable parts classified in corpus: 29
      liquid engines, 10 solid boosters, 13 stack decouplers, 5 radial decouplers, 5 parachutes, 4
      unknown). Flight HUD: icon tiles per stage (no text fallback — the install is always present,
      `AGENTS.md`), tint by engine/chute state, `×N` badge, cyan frame on the next stage; the
      current-stage fuel bar sits beside the active row with a percentage. Editor stage analysis
      (`EditorStageAnalysis.Analyse()`): per-stage Δv (vacuum) and TWR (sea level), decouplers
      separate before their stage burns, burned propellant carried to later stages; hand-computed
      regression tests (single stage ~1,724 m/s; three stages with the decoupler staged alongside
      the next engine). Editor staging panel: bottom-right quarter, scrolls, total Δv as footer
      (`ThrustHUD` removed). Empty-stage removal on detach, preserved on put-back. Part catalogue:
      icon bar with category glyphs, top bar for save/load, working scroll. Editor camera:
      Shift+scroll, middle-drag, Page Up/Down vertical pan. Fixes found in testing: draft entry mass
      is tonnes (was read as kg → 10,906 m/s); editor snapshot carries parent links (feed sections);
      sprite-less `Image`s drew solid boxes / never showed fill (frame, fuel bars); picked-up subtree
      keeps surface children in place; stack snapping no longer disabled while symmetry > 1x. User
      verified in the editor and in flight. Suites: data 570/570, sim 1236/1236.
- [x] Mass units: one property, one unit (plan 053): every mass-carrying property named with its
      unit. Config-facing: `PartDefinition.MassTonnes`, `EditorAssemblyDraftEntry.MassTonnes`,
      `CraftDryMassEstimate.TotalMassTonnes`. Sim-facing: `CraftAssemblyPart.MassKg`,
      `ResourceInventory.DryMassKg`/`TotalMassKg`, `ResourceDefinition.DensityKgPerUnit`,
      `ResourceTank.ContentsMassKg`. Boundary helper `sim/Units/MassUnits.TonnesToKg`; conversion
      at `CraftAssembly.Build` and `CraftResourceBuilder.BuildInventory` only. Deleted
      `ConvertStockPartMassesToSi` (3 call sites) and headless equivalent — no more catalogue
      rebuilding. `ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory` drops the
      `tonnesPerUnit` trap; config densities are converted t/unit → kg/unit once, in
      `ResourceDefinitionConfig.FromNode`. `CraftWetMassEstimate` no longer sums tonnes with kg.
      Raw-catalogue check: pod + decoupler + small tank + engine = 1,465 + 1,040 = 2,505 kg
      (`CraftResourceBuilderRawCatalogueTests`). Flight unchanged vs `main`: 59 of 59 stock craft
      have identical CoM and MoI, dry/wet within 9e-16 relative. Suites: data 570/570, sim 1244/1244.
- [ ] Chute canopy and descent rate (plan 054): **Part B landed, item still open** — `DRAG_CD`
      extrapolates past its last key (`HermiteCurve.Evaluate(time, extrapolate: true)`, high end
      only, only `DRAG_CD` uses it). Pod + Mk16 descent: ~20 → **6.52 m/s** vs the 5.2 m/s reference
      (+25.3 %, `DescentRateTests`, pinned 1 %). Residual ~1.57x drag; lead candidate is the face/axis
      mapping (sideways drag 1.35x axial on the deployed chute, `known-bugs.md`). Before/after table
      for all 26 of 787 cubes with a face Cd > 1 in `known-bugs.md`. 048 ascent tests unchanged.
      **Part A built, awaiting in-flight check** — tag-2 clips decoded into `ModelExtract.Animations`
      (`data/Model/ModelAnimation.cs`): **161 of 161 tag-2 chunks** in the 701 walker-byte-exact files
      (152 files; 192 clips, 13,098 curves, 99,100 keys), extractor and walker counts equal
      (`MuAnimationCorpusTests`). Loader already built the true transform tree (`BuildObjectHierarchy`).
      `ParachuteData.TryParseVisual`: 5 of 5 stock chutes resolve cap, canopy and both clips in their
      model. `ChuteCanopyPose` (sim, phase table + clip sampling, tested) drives the Unity
      `ChuteCanopyPresenter`; the render snapshot now carries per-part chute state and per-vessel
      surface airflow. Canopy trails along the airflow on its local +Z; `invertCanopy` unapplied [H].
      Suites: data 572/572, sim 1262/1262.
- [x]/[ ] Electrical, thermal, comms-range models. **Electrical partially implemented** (plan `040`): `sim/Resources/ElectricalSystem.cs` (pooled-buffer step, solar generator build, battery capacity sum), `sim/Resources/EcState.cs`, `EcGeneratorEntry`, `EcConsumerEntry`, `EcFlowMode` types integrated into `DemoFreePlaySession.StepPowered` via `StepElectrical()`. Thermal partial — see §3.3's `sim/Thermal/` note above. Comms-range has no evidence of implementation yet.
- [x] Quicksave / quickload (plan 056, `9d55821`): F5 saves to a fixed "Quicksave" slot, F9 resumes it
      through the normal resume path, on-screen confirmation; the debug bindings that sat on F5/F9 moved to
      an Esc-menu Debug section.
- [x] Chute deploy safety, drag per state, failure (`09` §1.4.4c, 2026-10-27, data only): 5 of 5 `ModuleParachute` and 8 of 8 `ModuleEvaChute` blocks censused. **No stored safe speed, and no failure key** `[C]`. The cube coefficient on the canopy face equals the `ModuleDragModifier` value times 0.89 to 0.98 on 9 of 10 states, so the modifier is already in `PartDatabase.cfg` `[P]`. Saved `persistentState` takes only `STOWED`/`ACTIVE`/`CUT`: 38 stock, 55 other and 153 craft blocks. The UI names Safe/Risky/Unsafe, three deploy modes and "destroyed by aero forces and heat". The safe-speed rule and the failure rule are not in the data, so they go to observation `Q-chute`.
- [x] Chute attach (plan 057, `6a9588d`): Mk2-R surface-attaches to a pod; radial chutes sit the right way
      round on round tanks. Data and sim suites green with new attach-rule tests.
- [x] Quadtree terrain LOD (plan 058, `2f9be77`): the 64-sub globe stage is gone — textured sphere far out,
      one quadtree terrain down to the pad. Open residuals (edge cracks, ±180° seam, disk-cache size on
      NTFS) are in `known-bugs.md`.
- [x] Playtest fixes (plan 059, `3a998a2`): prograde body spin and map geography agree (sea east of the
      space centre, heading 90° gains the rotation), plus space-centre, save, HUD and warp fixes. The
      space centre's sea-level placement is interim (`known-bugs.md`).
- [x] Per-game save folders (plan 060, `e044cd4`): each game owns its saves and craft; a failed resume
      or missing craft is a visible error, never a placeholder vessel.
- [x] Flight stage Δv and staged burn bar (plan 061, `1c9e04e`): per-stage Δv in the stage stack, craft
      total, node burn gauge split by stage. Sim suite 1295/1295.
- [x] Per-part crash tolerance (plan 062, `cd3bdaa`): impacts break only the parts over their own
      `crashTolerance`; dry mass split by catalogue on decoupling. Sim suite 1315/1315; acceptance rows run
      in the Editor 2026-10-02. Broken-off pieces are now kept (plan 064).
- [x] Known-bugs sweep 2 (plan 064): impact debris held on the surface (and saved), total wrecks hidden
      with a revert/space-centre prompt, terrain balance across cube edges, U seam at ±180°, `SpawnedOnPad`
      setter. Data 643/643, sim 1317/1317; debris and wreck verified in the Editor via `PeriapsisHarness`.
- [x] Real ground contact for wheels and legs (plan 068): per-element probe (terrain heightfield + pad deck
      plane), substepped spring/damper contact with load-limited friction, no stabilising torque; a legged
      lander is ground-contact but never drivable. Data 657/657, sim 1367/1367; all nine Editor acceptance
      rows measured and passing (plan 068 Outcome) — tip-over 32.7° vs 34.5° predicted, contact solver
      0.15–0.17 ms/step for four elements.

---

## 4. Phase 3 — Presentation

**Requirements surface:** `10-presentation-layer.md` (first revision). Contracts only; no `unity/` code yet.
Shader list and localization schema are grounded in `02` / `01` / corpus recounts.

### 4.1 Unity integration

- [x] **Contract written** — sim→render DTO seam, camera-origin policy, scene-graph from `.mu`, terrain
      placeholder rules, mode state machine: `10` §1.1–§1.3, §2.1–§2.3, §2.7.
- [x] Sim→render adapter: camera-local frame, interpolation, LOD — *implemented*. **Confirmed in the
      product repo**: `sim/Presentation/` (`RenderFrameSnapshot`, `SimPresentationAdapter`,
      `DemoFreePlaySession`), `unity/…/DisplayScale.cs` (1e-6 world-scale compression), `BodyRenderer.cs`
      (LOD-tiered textured/quadsphere body rendering).
- [x] **Loader: derived-data cache and part pre-warm** (plan `030`, blocks 1-9). All expensive
      conversion happens in the loading scene and is cached to disk under one product-named root
      (`%LOCALAPPDATA%/Periapsis/Cache`), in a form a worker thread can read back. Measured on the
      reference install: body-texture decode **72.0 s cold → 0.4-1.0 s warm** (30/30 blobs), part config
      index **753 parses cold → 0 warm** (163 ms, 516 parts), 516 part templates warmed before hand-off
      (`.mu` parse threaded, 344 ms; main-thread construction 9.2 s), catalogue previews pre-rendered.
      The install is fingerprinted so the player is told when a slow start is due to changed parts.
      Cache ~1.5 GB, accepted. **Open**: 24 of 516 parts fail model resolution (pre-existing, own plan);
      settings cache panel moved to `032`.
- [x] **Start menu, and saving/loading a game** (plan `031`). **Blocks 1-4 and 5-7 complete.** Entry flow is now `PathPicker` (first run only) →
      `LoadingScene` → `StartMenu` → `WorldScene`; the loader no longer chooses a world mode and the
      menu is the sole producer of a world-entry intent, so each scene has exactly one successor.
      The loader deliberately runs *before* the menu: `CollectTextureNames` already warms exactly the
      `BodyRenderer.BodyTextureNames` map the backdrop samples, making the globe's texture a
      static-cache hit by construction. Menu offers Resume / New Game / Load / Settings / Exit, with
      Resume and Load greyed (not hidden) when no readable save exists. **New Game verified working
      in the Editor.** Save slots live under `persistentDataPath/Saves/<slug>/` as `persistent.sfs`
      + `meta.json` — deliberately not the cache root, which advertises itself as deletable — and
      listing reads only `meta.json`; an unknown *newer* format version is refused with a message
      rather than guessed at.
      **Save fidelity now preserved (blocks 5-7)**: `FlightSave.ExtractInventory` (`sim/Save/FlightSave.cs`)
      extracts the vessel's inventory, stored in `FlightVesselSnapshot.Inventory` (`sim/Save/FlightVesselSnapshot.cs`). `World.AddVessel` (`sim/World/World.cs:66-75`) accepts both
      `assemblyParts` and `attitude` parameters, allowing resumed vessels to restore their assembly
      structure and orientation. `GameSave.CurrentFormatVersion == 2` (`sim/Save/GameSave.cs:15`) records
      the format bump. Round-trip test `tests/Periapsis.Sim.Tests/GameSaveRoundTripTests.cs` passes,
      confirming the save format round-trips without loss — within a sim suite green at **1006 of 1006**.
      **Correction:** the `Open` note this replaces said the format was lossy and that block 6's test was
      written to fail by design. That was accurate when written; blocks 5-7 then landed without this entry
      being refreshed — exactly the drift §8's risk register flags as recurring.
      **Backdrop findings worth not relearning**: Unity's primitive sphere is 768 triangles and
      visibly faceted at this framing (now a generated 36,864-tri UV sphere); `Standard` is PBR and
      samples the environment reflection cubemap for ambient specular, a broad directionless term
      that lifted the whole globe and read as a grey night side and a bland surface (now
      `Periapsis/MenuGlobe`, no specular term, grading applied to the *albedo* before lighting);
      and the shipped 8192×4096 albedo has `mipmapCount == 1`, so one screen pixel spanned ~13
      texels and shorelines crawled under rotation — MSAA was already on at 2× and cannot touch
      texture-interior aliasing, so the globe now samples a downsampled mipmapped copy.
      **Also found, tracked separately**: `BodyLOD`'s `ForwardAdd` pass returns untinted white on its
      textured branch, ignoring `_MainTex`, so any body lit by more than one light washes out.
- [x]/[ ] **Unified settings surface** (plan `032`, sub-plans a-d). **Code landed in commit `46ef964`;
      in-Editor visual verification still outstanding.** One scrollable code-built pane
      (`unity/…/SettingsPaneUI.cs`) with four sections — Install Path, Cache, Graphics, Controls —
      reached from the start menu's Settings button. `SettingsUI` stays the in-flight ESC pause menu and
      `PathPickerUI` stays the first-run flow; neither changed role.
      **New persistence layer** in `data/Settings/`: `GameSettingsStore` (`%AppData%/Periapsis/settings.json`,
      atomic temp+move, env-overridable path for tests, corrupt file → defaults rather than a failed
      launch), `GameSettingsFile`, `GraphicsSettings`, `ControlsSettings`, `InputActionCatalog`. Deliberately
      separate from `ContentRootSettingsStore`/`content-root.json`, which must stay readable before anything
      else can start. Because `data/` carries no UnityEngine reference, **the models are pure data and every
      Unity call lives in `unity/`** — `GraphicsSettingsApplier` (the only writer of display state) and
      `InputBindings` (the only string→`Key` parser). Plans 032c/032d as drafted put `Apply()` and `Key`
      returns in `data/`, which cannot compile there.
      **71 bindings migrated across 14 scripts.** Action IDs are namespaced per context
      (`flight.`/`camera.`/`freecam.`/`eva.`/`editor.`/`debug.`/`ui.`), which is what makes the four real
      cross-context key collisions safe: `G` is both `debug.toggle_shrouds` and `eva.toggle_surface_mode`,
      `N` both `flight.translate_forward_negative` (held) and `debug.load_random_part` (edge), `R` and `X`
      likewise flight-vs-editor. A flat table would have turned all four into live conflicts.
      **Findings worth not relearning:**
      - `GameSettingsStore.Save` writes the *whole* file, so the moment graphics and controls shared it,
        any caller wrapping its own category in a fresh `GameSettingsFile` silently erased the other — a
        player changing resolution would have lost every keybinding. `WithGraphics`/`WithControls` carry the
        other category across, pinned by `SavingGraphicsAfterControls_DoesNotEraseTheBindings`.
      - `CacheManager.GetStatistics()` **under-reported the cache by 97%**. It scanned `textures/`
        non-recursively, but the blobs live in `textures/bodies/` and `textures/parts/`. Measured on a real
        install: it returned `481 meshes, 0 textures, 31.2 MB` for a cache that is actually **1.08 GB**
        (1067.7 MB of body blobs alone). Now per-category, with `TotalSizeBytes` a recursive walk of the
        whole root so it cannot silently under-report again if `CacheLayout` grows a category. It had zero
        callers before 032b, which is why nobody had noticed.
      - **Never cast the settings integers onto Unity enums.** `UnityEngine.FullScreenMode` is
        `ExclusiveFullScreen=0, FullScreenWindow=1, MaximizedWindow=2, Windowed=3` (note the capital S — it
        is not `ExclusiveFullscreen`), while this format is `0=windowed, 1=fullscreen, 2=borderless`. The
        cast plan 032c asked for would have made *every* mode wrong and thrown nothing: choosing "Windowed"
        would have launched into exclusive fullscreen. The mapping is a named switch in both directions and
        its round trip was verified live in the Editor.
      - `Key.AltGr` and `Key.RightAlt` are **both value 54**, so `Key`→name is ambiguous (normalised to
        `RightAlt`) and listing both in one `switch` is a duplicate case label (CS0152). `Key.None` is 0 and
        must never reach a call site — an unparseable stored name falls back to the catalog default.
      - **Triggers stay at the call site, always.** `InputBindings` returns a bare `Key` and has no
        `WasPressed`/`IsHeld` helper on purpose: W/A/S/D/E/Q are `isPressed` (held) in flight, free-cam and
        EVA but `wasPressedThisFrame` (edge) in editor rotation, so any centralised trigger would convert
        held axes into one-shot taps. Final tally: 27 `isPressed`, 39 `wasPressedThisFrame`, and 6 modifier
        reads left hardcoded because "either shift"/"either alt" has no single `Key` value.
      - The Escape handshake now spans three classes. `SettingsPaneUI.EscapeConsumedFrame` mirrors
        `CraftPickerUI`'s exactly **including the `-1` initialiser** — the consumer test is
        `== Time.frameCount`, so a `0` default is spuriously true on frame 0. `SettingsUI` yields on both.
      - 032d's plan was **rewritten from a source audit** (`b90b424`) after the draft proved wrong in nine
        places: `F5` is `SpawnOrbitalDockingPair()`, a dev fixture, *not* "quickload" — there is no
        quicksave or quickload key anywhere in the codebase; the flight key list omitted F6/F7/F8/Y, the six
        translation keys and both numpad warp alternatives; three scripts were missing entirely
        (`CraftPickerUI`, `SurfaceModeController`, `InteractiveMarker`); `SurfaceCharacter.cs` is under
        `Surface/`. Most consequentially, the draft called the migration "mechanical" via
        `Key.X` → `InputBindings.Y`, but ~40 of ~45 sites use the property form `keyboard.wKey`, which
        contains no `Key.X` token to replace — it is a structural rewrite to indexer form.
      **Open / needs a human at the screen:** the StartMenu scene does not yet contain `SettingsPaneUI`
      (scenes are gitignored and generated; `StartMenuUI` lazy-creates one, so the button works, but
      `Periapsis/Build Scenes` should be rerun). The Graphics dropdowns are the first `TMP_Dropdown` in the
      repo and their popups are cloned inside the scroll viewport's `RectMask2D`, so **Quality/VSync may clip
      at some scroll positions** — `overrideSorting` fixes draw order, not geometric clipping. `SolarSystemCamera`
      class doc fixed: V cycles the view mode (Surface / Orbit / Docking), not camera-up.
      **Tooling correction to AGENTS.md:** Unity-side C# *can* be compile-checked without the Editor, and
      when the Editor is running the `unity-mcp` relay compiles it for real. A throwaway csproj referencing
      `<UnityInstall>/Managed/UnityEngine/*.dll`, `Managed/UnityEditor/*.dll` (not the aggregate
      `UnityEditor.dll` — CS0433 on every attribute), the project's own `Library/ScriptAssemblies`
      (TMP/UI/InputSystem) and `Plugins/Periapsis.{Data,Sim}.dll`, at `LangVersion 9` with `UNITY_EDITOR`
      defined, catches wrong API names, C# 10+ slips and — because it references the plugin DLLs — a stale
      `Plugins/`. `Unity_RunCommand` then executes against the live Editor, which is how the
      `FullScreenMode` values and all 71 catalog key names were verified; note it blocks
      `System.Reflection`, so use direct type references instead. Verified state: harness 0 errors (1
      pre-existing warning), Unity `scriptCompilationFailed=False`, 1496 sim tests green, 0 failures
      (`CoastingHoldTests` fixed).
- [x] Scene-graph construction from loaded `.mu` hierarchies, including multi-part assembly. `PartLoader`/
      `MeshConverter`/`PartInstance` build real mesh+material GameObjects; `PartVesselRenderer` renders
      vessels with `_vesselChildren`, `RebuildChildren`, `ReposeChildren`, and `CreatePartPlaceholder` (plan 015).
- [x]/[ ] Planetary terrain: quadsphere + heightmaps. **Globe and close-range LOD (plan 014) are implemented;** full-planet streaming remains 006 Milestone 3. The premise
      was overturned by `14` draft 11 (see the correction retained below) and the product repo has since
      shipped the feature end-to-end: `data/Geometry/Quadsphere.cs` (mesh generator), `data/Scene/`
      (real per-body `Texture2D`/elevation-map extraction, Mitchell-Netravali bicubic resampling — `docs/
      plans/006`, `008`), `unity/…/QuadsphereMeshBuilder.cs` (live regen on subdivision/exaggeration change,
      builds mesh collider), `BodyHeightMapLoader`/`BodyTextureLoader`, and an elevation-coloured ramp +
      procedural sea-level water shader for the home body (`docs/plans/009`). **⚠ This entry's premise was
      overturned by `14` draft 11 and must be re-read before acting on it.** It previously recorded that no
      stored heightmap exists anywhere in the corpus. **Stored per-body elevation maps do exist** — as
      game-authored `ScriptableObject` `MonoBehaviour`s holding raw length-prefixed byte arrays, *not* as
      `Texture2D`s, which is why an exhaustive `Texture2D`-shaped search found nothing and reported it as an
      exhaustive search of the corpus. Format specified and validated on four independent checks at zero
      anomalies across all 25 instances: `14` §7.13. The home body's is `kerbin_height_new`, 4096×2048×1
      byte; `14` §7.14.5 gives the full per-body map/scale table, and `14` §7.14.6 the eight other component
      types that consume maps (including higher-precision 16-bit elevation decals for launch sites). *(2026-10-02: "16-bit" refuted — two 8-bit channels; projection and height combine still open, blocked on a behavioural observation; `14` §7.14.6.1. 2026-10-03: island mesh fit gives rotation [P] and a 7–9 m/px scale band, combine not determined; `14` §7.14.6.2.)* *(2026-10-03: space-centre combine fitted `[P]` against OBS-2026-10-03, an owner-waived provenance exception: 330° mirrored, alpha = (255 - byte 0)/19, plateau 64.785 m, RMS 37.7 m over 29 points; island not determined; `14` §7.14.6.4.)* **The elevation map's texel→metres rule is now fitted `[P]`** (plan 238, 2026-10-14): `byte/255 × 5000 − 1500` 
      (fit A = 5,000.7, B = −1,499.4, R² 0.9986 over 2,121 grid points; `14` §8 item 12). The old "short by 2×" was 
      procedural detail the map does not hold (mean +278 m, up to 1.9 km; a height-only model explains 42 %, so none is applied). 
**ADR-013 has been
      re-decided accordingly** (`07` ADR-013, corrected in place) — it was originally decided on the
      now-withdrawn premise that nothing was extractable.

### 4.2 Shaders — bounded scope, 27 total

- [x] **Full 27-name vocabulary restated with tiers** — top six = **74.5%** of 608 material refs; gameplay
      properties `_Opacity` / `_TemperatureColor` / `_BurnColor` / `_UnderwaterFogFactor` called out: `10` §1.4.
- [x] Verify UV vertical orientation against mesh data **before** building on it (`03` §4, `10` P1). **De
      facto settled**: real stock parts render correctly-oriented (not mirrored/flipped) with real textures
      in `PartsViewer`/`FreePlay` (confirmed in the product repo; the contemporaneous report was in a
      `STATUS.md` since removed as stale — see the git log for it) — not a dedicated falsification test document, but the
      practical question P1 asked is answered by working output.
- [x] Top six first — `Bumped Specular`, `Specular`, `Diffuse`, `Emissive/Bumped Specular`, `Bumped`,
      `Emissive/Specular`. **Done by plan 216 with the install's own compiled shaders** (`docs/27`): the bundle is built
      per user from the install (`data/Shaders/`, cached under the Periapsis cache root), opened at load and realised by
      name. In-engine **243 loaded / 240 supported** (editor, D3D12); every new-format part material whose shader the
      install ships takes it, with every texture slot, colour and scalar of the record (126 of 207 part materials in a
      typical load; the other 81 are old-format records, backlog `old-format-original-shaders`). Cache cold 2.9–6.8 s on a
      background thread, warm 40–140 ms; bundle open 7–16 ms. Windows player: loads on D3D12 and D3D11 (`27` §8.2).
      Metal and Vulkan have no programs, so there every part material keeps `Standard` (ADR-015 counterpart). The `07`
      record of which claim the project makes (`27` §7) is still not written.
- [x] Alpha/translucent family — `KSP/Alpha/*` and the `(Transparent)` variants come from the install too (plan 216).
- [x] **Atmosphere visual inputs, per body and per shader (2026-10-13)** — `16` §9, `27` §1.3. Shaders: `AtmosphereFromSpace`
      (19 properties) and `AtmosphereFromGround` (27: the same 19 plus offset, exposure, underwater and light-dot inputs),
      all numeric, no textures, defaults 0; they are top-level names, not `Terrain/*` (`27` §1.1 corrected in place).
      Bodies: one atmosphere-shell component (scriptId `6BC69BCE…`, 260 bytes) on **5 of 5** atmosphere bodies and nowhere
      else; its per-body payload is a wavelength triple in µm `[P]` (smallest-λ channel matches the known tint **4 of 4**,
      direct reading 0 of 4; the home body's stored as **zero**), plus five constants identical on all 5 `[H]`. All 5 shells
      share **one** material (1 of 1,149 player-file materials binds any atmosphere shader), whose saved values are stale
      (1 of 3 square pairs consistent). No per-body Kr/Km/ESun/g/scale depth and no visual-height field exist; shell
      scale is 1.0 (one body 1.025), not the physics depth. A dark per-body colour on `CelestialBody` (7 of 17 bodies,
      2 airless) is recorded as not atmosphere-specific. Open, behavioural: home-body wavelength, visual outer radius,
      what binds `AtmosphereFromSpace`. Tools: `assetprobe atmovisual`/`matone`/`matsbyshader`, `shaderprobe props`.
- [x] **Atmosphere rendering (plan 240, branch `240-atmosphere-rendering`).** A project-authored single-scattering
      shell per atmosphere body (`AtmosphereShell`, `Atmosphere.shader`, `AtmosphereScatter.cginc`), haze on
      `BodyLOD.shader`, star dimming in `StarfieldSkybox`; wavelengths decoded from the install
      (`AtmosphereVisualReader`), every other constant a recorded project choice (`BodyAtmosphereVisual`). Checked in
      the Editor with `PeriapsisHarness.CaptureAtmosphereSet` (plan 240 §Verification results): blue noon sky, amber
      horizon at sunset, steady fade to black by 100 km, limb tint per body **5 of 5** (blue / violet / red / green /
      blue), shells on the 5 atmosphere bodies only, airless swatch black; no measurable frame-time cost (median
      23.45 ms on vs 23.23 ms off, 6x30 interleaved frames at 1920x1080 on the runway). Sim 2,389/2,389, Data 815/815.
- [x] **Engine plumes (plan 241).** Project-authored `Periapsis/EnginePlume` per engine, styled by propellant, sized by
      thrust, driven by throttle and ambient pressure; replaces the Block 8 quad. Verified with
      `PeriapsisHarness.CapturePlumes` at 1 atm and in vacuum.
- [x] **Smoke (plan 242).** Engine trails, launch cloud and crash smoke from a project-authored CPU puff pool
      (`SmokePool`, one draw) in a body-fixed metre space; trails verified live, cloud and crash not yet captured.
- [x] **Source-file headers (plan 243).** SPDX/copyright header on all 856 in-scope source files (808 added),
      `SourceHeaderTests` enforces it; `NOTICE` lists bundled third-party content.
- [x] **Facility tiers per game (plan 252).** `game.json` `facilityTier`, the site and the pad marker built at it; the last
      game's tier is prewarmed (5.9 s), other tiers build cold (5.2 s).
- [ ] Particle shaders.
- [ ] Long tail (four are ordinary Unity built-ins).
- [ ] Wire the four **gameplay-state** properties from sim/editor state. **Two of four (plan 216):** `_Opacity` from the
      editor's parked/highlight tint (transparent queue below 1, `27` §6.5) and `_TemperatureColor` from
      `ThermalReadouts` (`PartHeatTint`, project-chosen ramp [H]). `_BurnColor` (ablation char) and `_UnderwaterFogFactor`
      (no water rendering yet) keep the `.mu` record's values.

### 4.3 UI

- [x] **Functional surface specified** — flight HUD, map, editor catalogue (`category` literals inventoried),
      craft fixtures (26 VAB + 33 SPH), explicit non-reproduction: `10` §1.6, §2.5.
- [ ] Deliberately **not** a reproduction — function, not appearance — *implementation*.
- [x] Flight HUD: navball, altimeter, staging, resources, manoeuvre nodes, and intercept planning. **023a–023e implemented** (navball,
      hold modes, craft target, translation RCS, bookkeeping dock with port snap; manoeuvre nodes and Hohmann planning in `sim/Vessel/ManoeuvreNode.cs`, `ManoeuvrePlan.cs`, `HohmannPlanner.cs`; HUD panels in `unity/Assets/Periapsis/Scripts/FlightHud.cs`).
- [x] Map view and manoeuvre editing. **033, 034, 035 implemented.** 033: chained manoeuvre plans, fixed-orientation Δv controls, map-side node interaction. 034: `Step` skips `RebindAtInertial` when dominant body unchanged, eliminating per-tick ω drift on circular orbits. 035: `BurnEstimate` (rocket-equation duration, stage capacity, staging flag), `BurnExecution` (inertial burn direction for hold mode), scalar burn tracking with 1 m/s auto-removal, burn bar HUD, manoeuvre hold direction activated, warp stops 10s before burn start.
- [ ] Editor (VAB/SPH equivalent): catalogue, attachment, symmetry, staging.

### 4.4 Localization

- [x] **Contract written** — dictionary paths, `en-us` only in this install (12,034 + 724 Serenity keys),
      positional `<<n>>` vs Lingoona grammar exclusion, abstract API: `10` §1.7, §2.6.
- [x] Dictionary loading per `01` §4.4 / `10` §1.7 — *implemented*. **Confirmed in the product repo**:
      `data/Localization/` (`autoLOC` dictionary load, positional `<<n>>` formatting; no Lingoona grammar).
- [ ] **Original grammar-agreement implementation** replacing Lingoona markup (non-positional tags; English
      loses nothing with positional-only degrade).

---

## 5. Phase 4 — Moddability

Designed in, not retrofitted. Note §1.1 — the licence choice gates this.

- [~] **Alarm clock as a bundled mod (plan 1808)** — the core seams (session hooks, requests, per-save mod files, `Id`/`DisplayName`), the clock's
  session side and head window (`mods/AlarmClock/Sim` and `Head`, id `AlarmClock`), its strings (`mods/AlarmClock/Sim/Strings`, read by `OwnText` from every
  mod assembly), the Alarms rail button back before Messages, the freed-sound guard, the documented reference files and `ModBoundaryTests` are in
  (branch `1808-alarm-clock-as-mod`, pass B; `alarm-clock` harness unchanged, numbers in the plan Outcome). Open: the head's wiring in eight `godot/`
  files (hub warp, tracking switch, window handles, harness dispatch: the ratchet list in `ModBoundaryTests`), the enable gate (owner: none), and
  the `mods/AlarmClock/Head` build arrangement for the Godot head. Not pushed.
- [x] **Flight readouts as a bundled mod (plan 2029)** — the orbit and thrust box (apoapsis, periapsis, thrust-to-weight, total delta-v, position) is
  `mods/Readouts` (Sim and Head, id `Readouts`); on by default, switched off on the Mods page's bundled section (`DisabledBundledMods`, takes effect on the
  next start). The bundled switch (`IPeriapsisMod.Bundled`, `ModPlugins.Installed` as the enabled set, heads of a switched-off mod not listed) and the flight
  panel seam (`IModFlightPanel`, `ModFlightPanels`) are generic core seams. Harness `readouts` (mod scenario): 181 of 181 reads equal the HUD texts. Branch
  `2029-readouts-bundled-mod`, not pushed. Plan 1808's enable gate is now built (the clock is bundled too). Numbers and pictures in the plan Outcome.
- [x] **Altitude box as part of the bundled readouts mod (plan 2082)** — the altitude box (radar, sea level, situation line) moved from core into `mods/Readouts`
  (`AltitudeReadoutPanel`), on the same seams plus `IModFlightPanel.LeftOfCentre` and the status panel's rectangle passed to `Place`. Mod off: no altitude box, and the
  heat line, career bar and menu lay out as with no altitude box. `hud-layout` rectangles identical to `origin/main` at 1600x900 and 1280x720; harness `readouts`
  181 of 181 reads equal for both boxes. Branch `2082-altitude-box-to-readouts-mod`, not pushed.
- [x] **Scan map as a bundled mod; the scan instruments folded into it (plan 2030)** — `mods/ScanMap` (Sim and Head, id `ScanMap`): the big and the small scan
  map, the scanned ground on the bodies (a new generic map-layer seam, `IModMapLayer`/`IModMapHost`) and the instruments as a section of the big map. The
  "Scan data" rail button is gone. On by default, switched off on the Mods page. The scan coverage, parts and contracts stay in core. Branch
  `2030-scan-bundled-mod`, not pushed. Harness `map` scanmap on, off and baseline compared; numbers in the plan Outcome.

- [~] **Mod load order (plan 2008)** — stock, bundled, then external; the external order is the player's (mods page arrows, reset),
  with Ferram Aerospace Research last by default and dependencies moved after their libraries. Slices 1 to 5 are on
  `2008-mod-load-order` (uncommitted until the owner asks): resolver and defaults, settings, the mods page, the native host loads in
  order and one mod at a time (barrier, per-mod task scheduler). Harness `modlist -modorder` passes (screenshot checked). Slice 6: no
  delay yet forced the load race in the real launch (0 `Collection was modified` in 3 launches; the requested sweep was cut for time),
  so the FAR known-bugs entry stays. Load time with the barrier on (30.2 s mean of 2) and off (30.9 s mean of 2): no added cost; the ascent matches.

**Requirements surface:** `12-moddability.md` (first revision). Capabilities and acceptance for M6;
concrete patch syntax and ADR-011 still open.

- [x] **Requirements skeleton** — content-as-data domains, patch capabilities, plugin stability rules,
      example-mod acceptance, runtime options R1–R4: `12`.
- [ ] Content as data: parts, planets, resources, agencies definable without compilation — *implementation*
      (+ body schema, `12` M4).
- [x]/[ ] **Config patching mechanism** — capabilities specified (`12` §2). **Core engine implemented**:
      `data/Patch/` (Periapsis's own non-ModuleManager patch engine — `needsMod`/`forbidsMod` gating,
      set/insertPair/deletePair/deleteNode operations), confirmed in the product repo. Syntax RFC to freeze
      the final surface is still open (`12` M2).
- [ ] Versioned plugin API with an explicit written stability commitment — *implementation* (`12` §3).
- [ ] Embedded scripting for the long tail — deferred post-M6 (`12` §3.4).
- [ ] **Decide the C# runtime deliberately (ADR-011).** Options + provisional hybrid R4 in `12` §4;
      formal ADR acceptance still required before M6 DLL example.
- [ ] Publish an example mod that exercises the API end to end (`12` §7).
- [x] **No binary compatibility with the original game's *plugins*** — ADR-007. **Best-effort
      content/patch portability** is an explicit goal (`12` §0.1 ladder); full Workshop compatibility is not
      a release criterion.

---

## 6. Cross-cutting — behavioural observation

The legitimate channel for everything the data files don't state. Runs continuously alongside Phases 2–4.

- [x] **Standing method documented** — `11-behavioural-observation.md`: six-step procedure, overlay rules,
      promotion into specs, anti-patterns. Template + queue under `observations/`.
- [x] **First test plan queued** — `observations/QUEUE.md` expands `01` §9 (attachRules, size class,
      duplicate-key precedence, unknown-key, case sensitivity, …) plus save/sim/presentation follow-ups.
      *Runs themselves are still open* — no completed records yet (`observations/README.md` index empty).
- [ ] Numerical observation set: known-vessel Δv, terminal velocity, time-to-apoapsis, heating rates. These
      double as acceptance tests for §3. Skeleton ids `N-dv`…`N-heat` in the queue; procedures not yet run.
- [x] Observations kept separate from specs — `format-docs/observations/` only; specs cite by path.

---

## 7. Milestones

| | Milestone | Done when |
|---|---|---|
| [ ] **M0** | Foundations | Licence chosen, provenance policy published, CI green, asset gate working |
| [x] **M1** | Data layer proven | Full stock part catalogue parses; one part renders with its real textures and materials. **Confirmed in the product repo**: `.mu`/config/craft parsing is corpus-validated (this workshop); a real stock part renders with real geometry, texture, and material in `PartsViewer`/`FreePlay` (`PartLoader`→`MeshConverter`→`TextureLoader`/`MaterialBuilder`), 515 tests passing |
| [ ] **M2** | Editor | Assemble a multi-part craft, save and reload it, read/write `.craft` — **in progress**: `015-multipart-vessel.md` (draw every part), `016-engine-part-rendering.md`, the `017-editor-catalogue-and-attach.md` family (017/017b/017c/017d — pick/snap/symmetry/offset/enhanced catalogue), and `018-editor-staging.md` (staging UI — drag-and-drop stage assignment/reorder, primary/secondary part eligibility, auto-staging with decoupler+engine pairing and a dedicated parachute stage, hover highlighting; committed on branch `editor-staging`, not yet merged) are done. **All three of `018b-craft-writer.md`, `018c-editor-launch.md`, and `018d-craft-load.md` have landed** — `sim/Craft/EditorAssemblyDraftCraftWriter.cs` and `EditorAssemblyDraftCraftLoader.cs` implement the craft I/O round-trip, `unity/Assets/Periapsis/Scripts/VesselEditor/EditorLaunchUI.cs` wires the editor→FreePlay handoff, and `EditorSaveLoadUI.cs` handles save/load in the editor. **Correction:** this line previously listed all three as remaining. That was stale rather than wrong when written — they landed without the entry being refreshed. M2's code-side criteria are met; the box stays unticked pending in-Editor confirmation of the whole assemble→save→reload→launch round trip. |
| [ ] **M3** | **Flight** | Launch from the home body, reach stable orbit, time-warp, land. *The wall — see §0*. **Headless path already did this** (`tools/Headless`). **Interactive pad-to-orbit is now proven in FreePlay** (plan 011): parked on the real launch-site coordinate (or demo `+X` fallback), 6-hour home-body day, surface `ω × r` at liftoff, gravity turn with plan 010's controls, Ap/Pe overlay, time-warp. **Interactive landing is now proven in FreePlay** (plan 012): sim contact vs dry ground or sea level (no Unity collider), land vs crash from surface-relative speed, rails warp cannot tunnel, radar `alt` / sea-level `asl` overlay, landed craft co-rotate with the body. **Craft-focus camera uses radial-out up until periapsis is above that body's space line** (`atmTop` when present, otherwise 20 km when radius &lt; 400 km, 70 km for planet-scale bodies — not "has a parent", which would misfire on the home body), overridable with `V` through Auto / Surface / Orbit / Docking (navball can read the same frame later). **Close-up Factor is done (plan 013):** one camera, Factor log-lerps `1/6000`…`1` with zoom in metres, `M` express-lerps to orbit view; craft icons replace exaggeration; follow-ons (texture meridian, pad height vs mesh longitude) closed on the same branch. **Close-range terrain is done (plan 014):** local clipmap + space-centre 16-bit decal; 64-sub globe from ~100 km, rings below ~10 km. Full-planet LOD remains 006 Milestone 3. **Playable hub loop is done (plan 022):** cold boot to the space center in `WorldScene`, build, launch from the KSC pad, fly, return. **Real, data-driven site is done (plan 036d):** all eleven facility nodes plus the eight paved connectors, extracted and built from the corpus at a configurable tier (`facilityTier`, default 3), anchored by the data-derived `LaunchPad_spawn` marker rather than a placeholder, built progressively within a per-frame millisecond budget so a cold hub entry does not freeze. **Facility surfaces are done (plan 036e):** buildings bound via decoded `m_SavedProperties` onto Standard. **Ground surfaces are done (plan 036f):** the ground planes' splat terrain materials (blend mask + near/far grass + tarmac, no `_MainTex`) map onto the project's own `Periapsis/GroundSplat` shader — runway reads as tarmac, not a flat tint. No separate procedural ground — every facility carries its own ground mesh from the corpus. Ground-altitude clamp against real geometry still deferred (`ClampCameraDistance` is still a passthrough). **Surface driving is done (plan 039):** wheeled craft launch from the SPH onto the runway lying level, drive under throttle/steer with per-wheel suspension and slip-based tyre friction, brake, and hold position on a slope; the ground under the space centre is levelled by a `BodyElevationSampler` site-flatten pass, so the runway no longer sits in the terrain. Rover attitude uses a gravity-aware proportional controller rather than velocity damping — body-frame-fixed wheel contacts rotate *with* the craft, so gravity pumps energy into any tilt and pure damping only oscillated against it (`RoverInvertedPendulumProof` documents the amplifying torque). **Driving works end to end; tuning is deliberately deferred.** **Surface render jitter is now fixed (plan 041):** the body mesh centres are projected through a
body-fixed display frame in surface/rover mode, so they become constant in float32 instead of drifting
~2.9 m/frame — measured ground jitter drops below the sub-millimetre target. This stays inside the
existing architecture (still one float cast, camera-relative); it changes *which reference frame* the
final projection uses, not the discipline. Unity-side MCP was unresponsive for compile verification
during implementation. **Since 041:** facility collision (042), surface handling (044), flight staging and
stage-gated engines (045/046), ascent drag and lifting surfaces (048/049), parachutes (050/054/057),
quicksave (056), quadtree terrain to the pad (058), per-game saves (060), flight Δv (061) and per-part
crash tolerance (062) — see §3.5. Landing under a chute now survives at stock descent rates. |
| [ ] **M4** | Interplanetary | Patched-conic transfer, SOI change, landing on another body |
| [ ] **M5** | Systems breadth | Resources, thermal, comms, science, EVA |
| [ ] **M6** | Modding | Published API, working example mod, config patching |
| [ ] **M7** | Career | Progression, contracts, funds/science/reputation |

---

## 8. Risk register

| Risk | Severity | Mitigation |
|---|---|---|
| Multibody solver too slow at part count (§3.4) | **high** | Prototype before committing; stiff-joint fallback |
| GPLv3 encumbers mods (§1.1) | **high** | Apache-2.0 chosen; still must not regress to plain GPLv3 |
| Stock body catalogue not extractable from GameData text (`09` Q1) | **low for M3, down from high** | `SerializedFile` container specified; `Texture2D`/`GameObject`/`MonoBehaviour`/`Transform` fields decoded; `CelestialBody`/PQS located by scriptId recurrence; **radius, surface gravity, the body's own internal name, and all six classical orbital elements decoded and cross-checked against public references (`15`)**. μ and SOI are both derivable (not yet found as stored fields, but arithmetic away). **Atmosphere data now fully decoded and cross-checked (`16-atmosphere-data.md`): pressure exact against a published figure on 4 of 4 locatable bodies, temperature curve reproducing the real-world ISA constants exactly.** **All three previously-unidentified auxiliary scriptIds resolved (`15` §8 item 7).** Remaining: SOI only, and it is derivable |
| Terrain generation has no faithful-reproduction path (ADR-013) | **resolved — data question closed, implemented in product repo** | ~~Not a data gap — every place a heightmap could structurally live was checked and found empty~~. **That was wrong (`14` draft 11).** The earlier sweep searched exhaustively for a `Texture2D` and reported the result as if it covered every mechanism; stored per-body elevation maps exist as game-authored `ScriptableObject` byte arrays (`14` §7.13, 25 of 25 validated at zero anomalies), bound to bodies by `_Height` (`14` §7.14.5, 11 of 11). ADR-013 has been re-decided accordingly (`07`, corrected in place). **The product repo has since shipped quadsphere terrain with real per-body elevation, bicubic resampling, and elevation-coloured/water shading** (`docs/plans/006`, `008`, `009`). What remains genuinely absent from the data is the texel→metres scale rule (`14` §8 item 12) — a behavioural-observation task; the product repo's current scale/exaggeration constants are a placeholder pending that, not a final answer |
| `.mu` residual **1** file (`decouplerRadialHDM`) | low–medium | Documented in `02` §8.9; only blocker to 702/702 |
| Animation/skinning runtime (tags 2 & 9) harder than layout suggests | medium | Layout decoded; blocks gear/panels/crew until wired — schedule before M5 |
| Precision bugs at the sim/render seam | medium | Dedicated precision suite (§3.1) — **515 tests pass in the product repo (195 data + 320 sim) but a seam-specific precision-regression suite distinct from the general suite was not confirmed**. **Fixed (`034-rails-elements-precision.md`):** `RailsPropagator.Step` no longer re-derives orbital elements from a state-vector round trip on every coasting tick when the dominant body is unchanged. Shape elements (`a, e, i, Ω, ω`) are now preserved bit-identical between SOI transitions; only `UniversalTime` advances. Regression test confirms zero ω drift over 2000 ticks on a circular orbit (e≈0). SOI transition path unchanged. 1025 of 1027 sim tests pass (2 pre-existing `CoastingHoldTests` failures unrelated). |
| Unity licensing changes again | medium | Keep `sim/` free of engine types; CI-enforced — **confirmed zero `UnityEngine` references under `sim/` in the product repo, though not yet CI-enforced** |
| Provenance challenge | low-but-severe | §1.3 discipline; documented derivation in every spec |
| Behavioural observations not yet **run** (§6 method exists) | medium | Execute `observations/QUEUE.md` P0 items; blocks attachRules / flowMode / stock aero claims |
| **This plan drifts from the product repo's actual implementation state** if not refreshed alongside it | medium, recurring | As of 2026-08-16 (refreshed 2026-10-02 through plan 062 in §3.5 and M3): `sim/` (14 subsystems), `tools/Headless` (full rails+physics CLI — staging, docking, multi-body SOI, warp, save/load), and `unity/` (real part rendering, quadsphere terrain, walking character) are all substantially ahead of what this document tracked before this pass. Re-check against the product repo's own `README.md`, `docs/plans/`, and the git log before relying on a stale checkbox here for anything implementation-related |

---

## 9. Non-goals

- No features from the original's sequel — colonies, interstellar, multiplayer.
- No reproduction of the original UI.
- No binary mod compatibility.
- No redistribution of game assets, in any form.
- No attempt to recover unrecoverable assets — the Ultra-terrain texture array and VAB interior lightmaps
  are documented extraction gaps with nothing to restore from. Build originals or omit.
  *Corrected 2026-11-07 (plan 1561): this list also named the flag-plant animation clip. It is not a gap: the
  `flag` prefab in `sharedassets0.assets` carries a clip `flag_plant` (10.375 s, 102 curves) and the crew
  prefab one of the same name; neither had been looked for by object name (`31` section 6).*
- No pixel-exact fidelity target. Behavioural fidelity where it affects play; visual approximation elsewhere.

---

## 10. Next actions, in order

- [x] 1. Settle normals-vs-tangents in `.mu` sub-array 17 — resolved, both arrays identified.
- [x] 2. Characterise `.mu` tag 25 — resolved, wrapper carrying an embedded mesh.
- [x] 6. Licence chosen (Apache-2.0, §1.2).
- [x] 7. `CONTRIBUTING.md` written with the provenance policy, plus `04`–`07` and `README.md`.
- [x] 3. Determine object chunk-list termination — solved (naked headers, extra-float tolerance,
      tag-24-absence tolerance, and the tag-8 variable-length fix), 690/702 files byte-exact. See `02` §8.9.
- [x] 4. Decode tag 22 (renderer) and tag 32 field layouts — done; tag 22 is a payload-less marker, tag 8
      (not 22) is the renderer, and tag 8 itself is variable-length (§8.8.1). See `02` §8.8, §8.11.
- [x] 8. **Phase 2 requirements skeleton** — `09-simulation-core.md`: I/O contracts, orbital invariants,
      `Physics.cfg` / resource / `ORBIT` inventories, open questions Q1–Q10. No sim code.
- [x] 9. **Body catalogue location narrowed (`09` Q1 rev.2)** — refuted GameData text and plaintext asset
      embedding; residual = Unity `PSystemBody` serialisation path or behavioural dump. Numeric values still
      not extracted.
- [x] 10. **`ORBIT` angle units closed (`09` Q2)** — degrees/degrees/degrees/radians on 138 scenario orbits.
- [x] 5. Merge/ship `.mu` loader in product tree — **done**. `Periapsis/data/Model/MuReader.cs` +
      `MuMeshExtractor` are merged and in production use (`PartLoader`/`MeshConverter`), rendering real
      stock parts in `PartsViewer`/`FreePlay`. Byte-exactness remains **701/702** (`02` draft 9); the
      residual (`decouplerRadialHDM.mu`) is documented, not a merge blocker.
- [x] 6. Check whether `.craft` and `.sfs` use config-container syntax — yes; collapsed into `01` (§2.3).
- [x] 7. Animation (tag 2) and skinned mesh (tag 9) **layouts** decoded — runtime still open under loader / M5.
- [x]/[ ] 11. **Extract body numeric catalogue** — `SerializedFile` container format specified and
      corpus-validated (`14-planetary-scene-data.md`): header/type-table/object-table, zero anomalies across
      39 `KSP_x64_Data/*.assets`/`level*` files. Scaled-space and PQS surface **textures** located by name in
      `sharedassets0/2/9.assets`. **`Texture2D`'s own field layout, including the `StreamingInfo` trailer, and
      the `.resS`/`.resource` read it points at, are both decoded and corpus-validated at zero anomalies**
      (`14` §7.3–§7.4: 2216/2216 objects parse and tile exactly; 2045/2045 non-crunched streamed objects match
      computed pixel byte size exactly). Texture *location* is fully closed; block decode is unstarted
      implementation, not RE. **`GameObject`/`m_Component` also decoded and corpus-validated — 55,812/55,812
      exact, zero tolerance needed** (`14` §7.5). **`CelestialBody` and PQS themselves are now identified by
      corpus-wide `scriptId` recurrence — 17 `CelestialBody` instances (exact stock roster), 18 PQS instances
      (15 surface + 3 ocean)** (`14` §7.6). **PQS terrain colour/normal data confirmed to be a
      `Material`→`Texture2D` reference into the already-specified pipeline, not a separate blob — no new
      format there** (`14` §7.7); elevation/geometry generation remains `unity/`'s scope, not this item's.
      **`MonoBehaviour`'s own base fields decoded corpus-wide (12,631/12,631)** (`14` §7.8). **New:
      `15-celestial-body-data.md` — `CelestialBody`'s own `m_Radius` (17/17 distinct, `[C]`) and surface
      gravity (`[C]` for 11 bodies cross-checked against a public reference, matching to ≥3 significant
      figures) are decoded. μ is derivable from the two (`μ = g·g₀·R²`) though not yet found as its own
      stored field.** Still open: SOI, orbital elements, body name/description strings, and PQS's own numeric
      fields — plausibly separate components rather than gaps in this scan (`15` §6). \(R\) and surface
      gravity no longer block anything; \(\mu\) has a working formula pending confirmation it isn't also
      stored directly; \(R_{\mathrm{SOI}}\) and orbital elements remain the blockers for full stock-flight
      acceptance.
      **Update (`14` draft 11 / `15` draft 4 / new `16`).** Orbital elements and the body's internal name are
      closed (`15` §3, §7). **Atmosphere data is now closed too — `16-atmosphere-data.md`**: sea-level
      pressure, mean molar mass, adiabatic index, the full temperature-against-altitude `AnimationCurve` and
      the atmosphere depth, for all five atmosphere-bearing bodies; pressure matches a published figure to
      every stated digit for **4 of 4** bodies where one could be located, and the home body's temperature
      keyframes reproduce the real-world ISA constants (288.15 / 216.65 / 228.65 / 270.65 / 214.65 K) exactly.
      **All three remaining auxiliary `scriptId`s are resolved** (`15` §8 item 7): one has zero serialized
      fields, one holds two per-body RGBA display colours (validated by the appearance test on 5 of 5 bodies),
      one is a single root-system record. **PQS's own sub-component fields are no longer untouched** — `14`
      §7.13–§7.15 decode the shared 24-byte PQS sub-component header (279 components), the stored elevation /
      colour / surface-index map format (25 of 25, zero anomalies), `_TextureAtlas`, `_PQSROCControl`,
      `_CoastlineLOD`, `_Height`, and the land-class/scatter component including the home body's 11 biome
      names and per-biome scatter meshes. **Biome map found (2026-10-13, `14` §7.22):** `scriptId 73A9E60A…`, 15 bodies (all but the star and the gas giant), a §7.13-format RGB map plus a 145-entry attribute array (colour, name, `#autoLOC` key); 15/15 exact byte consumption, 66,060,288/66,060,288 texels match an attribute colour exactly, 15/15 bound from their own `CelestialBody`, and 9/9 testable bodies share their elevation map's pixel grid (no flip, shift 0 ±2 cols; `Duna` +11 cols residual). No per-biome science multiplier stored (145/145 zero). §7.15's "biome" wording corrected to terrain land class. Remaining for this item: SOI (still derivable rather than found), and
      the texel→metres elevation scale rule (`14` §8 item 12), which is a behavioural-observation task.
- [x]/[ ] 12. **Sim implementation order** per `09` §6: frames → Kepler fixtures → SOI machine → cfg loaders
      (synthetic bodies until item 11). **Substantially done and then some** — `sim/` now has 14
      subsystems (Frames, Orbit, Bodies, Physics, Resources, Vessel, World, etc.), 320 passing tests, and
      `tools/Headless` exercises frames→Kepler→SOI→cfg-loaders end to end via CLI (staging, docking,
      multi-body SOI, warp, save/load) — on synthetic/demo bodies, as item 11 anticipated. Structural
      dynamics (§3.4) and full stock-body-catalogue wiring remain open.
- [x] 13. **Phase 3 requirements skeleton** — `10-presentation-layer.md`: adapter, 27 shaders, UI functions,
      localization, open questions P1–P8. No presentation code.
- [x] 14. **UV orientation falsification ( `10` P1 )** — one-part textured render before top-six shader
      investment. **De facto settled**: real parts render correctly-oriented with real textures in
      `PartsViewer`/`FreePlay` (confirmed in the product repo). Top-six shader investment itself has not
      started — `MaterialBuilder` still uses a generic material, not the 27 named stock shaders (`10` §4.2).
- [x] 15. **`.sfs` / `.craft` write spec** — `01` §12 (emission style, schemas, W1–W7). Product writer code still open.
- [x] 16. **Behavioural observation method doc** (§6) — `11` + `observations/{_TEMPLATE,QUEUE,README}`.
- [ ] 16b. **Run P0 observation queue** — optional; needs interactive reference install (see `11`).
- [x] 17. **Phase 4 moddability requirements skeleton** — `12-moddability.md`.
- [x] 18. **Validation harness contract** — `13-validation-harness.md` (implementation still open).
- [ ] 19. **Patch language syntax RFC** — freeze `12` M2 with fixtures (no game required).
- [ ] 20. **Accept ADR-011** — pick R1–R4; provisional lean is R4 hybrid (`12` §4).
- [ ] 21. **Body catalogue extraction or schema** — SerializedFile / synthetic body cfg (`09` Q1, `12` M4);
      no game UI required for file parse attempts.
- [x] 22. **Implement harness v0** — `cfg`+`craft`+`mu` against `--root` (`13`). **Done and then some** —
      `tools/Validate` (confirmed in the product repo) covers `cfg`/`craft`/`sfs`/`loadmeta`/`tex-ref`/`mu`/
      `mu-mesh`/`mu-obj` against `--root`, with preset mode groups including an explicit `m1-gate`.
- [x] 23. **Ground facilities and the launch spawn transform** — **new `17-ksc-facility-data.md`**. The chain
      from a celestial body to a concrete launch-pad spawn transform is closed and every link evidenced.
      Two distinct placement mechanisms decoded: a `float32` **surface direction vector** at offset
      `customLen − 256` in the static-surface-object component (present on **44 of 45** instances corpus-wide;
      vector magnitude within ±1.2 % of the owning body's independently-derived radius (`15` §4) on **26 of 29**
      non-template instances and **exactly equal** on 4 — 600,000 / 500,000 / 210,000 / 138,000); and
      **(latitude, longitude, altitude) as three `float64`s** in the launch-site component (**22 of 24**
      instances, both exclusions individually explained, and cross-file duplicate records agreeing on lat/lon
      for **4 of 4** sites). The `float64` triple is confirmed by an oracle needing no external input: one site
      also carries a Unity `Transform` position, and the two mechanisms agree to **1.0 mm** in altitude and to
      **7 decimal places** in longitude (`17` §4.2) — which simultaneously fixes the body-fixed axis convention
      (`y` polar, longitude `atan2(z, x)`, altitude from the datum radius). Facility structure is exhaustively
      closed: **33 of 33** upgrade-tier building prefabs, reached two independent ways (name pattern, and the
      reference graph 9 facilities × 3 + `FlagPole` 3 + `Crawlerway` 3) with **zero** prefabs on either side the
      other misses; facility nodes at fixed metre positions with **10 of 11** on one `y = 24.8` plateau; spawn
      markers on **6 of 33** tier prefabs, being exactly the 3 pad tiers and the 3 runway tiers, corroborated
      independently by those being the only two facilities sharing a component type in the `level5` scene.
      **The headline consequence is a negative result and it changes work estimates: ground-facility geometry is
      scene-baked Unity `Mesh` data, not the `.mu` container of `02`.** `702 of 702` `.mu` files partitioned by
      directory, **0** facility models; **0 of 337** distinct facility `Mesh` names match any `.mu` basename;
      geometry is **578** in-file `Mesh` references (+37 external, +1 null = 616 `MeshFilter`s, fully accounted)
      totalling 22.3 MB. Per-building data is real, not decorative-only: **76** destructible-structure
      components paired **76 : 76** with wreck spawners, and 425 `MeshCollider` / 173 `BoxCollider` /
      73 `CapsuleCollider` across the 33 prefabs.
- [x] 24. **Unity `Mesh` (`classId 43`) on-disk layout — decoded and corpus-validated at zero anomalies.
      The ground facilities are no longer blocked** (**new `20-unity-mesh-format.md`**). Was the top data-layer
      blocker, promoted by item 23's negative result that the `.mu` reader does not reach the buildings.
      Layout: `m_Name` → 48-byte submesh records → blend-shape block → skinning arrays → flag bytes →
      `m_IndexFormat` + raw index bytes → `m_VertexData` (count, 4-byte channel descriptors, packed block) →
      `m_CompressedMesh` → `m_LocalAABB` → usage flags → two baked-collision arrays → two metrics floats →
      a `StreamingInfo` trailer identical to `Texture2D`'s (`14` §7.3/§7.4, reused not re-derived). **The
      non-obvious part: there is no stored stride and no stream table** — stream layout is *derived* from the
      channel array (stride = Σ `dimension × sizeof(format)` per stream; the next stream starts at the next
      16-byte boundary), and 617 meshes use 3 streams, so that rule is genuinely exercised rather than assumed.
      **Corpus: 2,156 `Mesh` objects, 96,763,236 bytes, across the 39-file corpus.** Parse ends *exactly* on
      the object's end on **2,156 of 2,156** with the slop histogram a single bucket at zero; `vertexCount ×
      stride == stored block` on **2,155 of 2,155**, difference histogram likewise a single zero bucket;
      submeshes tile the index buffer exactly and every index lands inside its own submesh's vertex window,
      **2,155 of 2,155**; streamed meshes resolve into `.resS` with exists/in-bounds/size-exact all **103 of
      103**. **The decisive evidence is the independent geometric oracle:** `m_LocalAABB` was computed by the
      authoring tool, not by this parse, and decoding the vertices reproduces it **bit-identically on 2,155 of
      2,156** (≤1e-5 on 2,156 of 2,156) — the same class of oracle item 35 used for drag cubes. Readability is
      **2,155 plain / 1 compressed** (`terrain_g`); both decode and both pass the bbox oracle. **A correction
      found and fixed mid-work (§8):** the obvious reading of `PackedFloatVector` is wrong here by 20 bytes per
      mesh, caught by two independent measurements — a structure-free forward scan locating `m_LocalAABB`
      (`+164` on **1,719 of 1,719**, 0 ambiguous) and the single compressed mesh showing a trailing `m_BitSize`
      on both vector kinds; the tool now cross-checks the two on every mesh, **2,155 of 2,155**.
      **Independent third-party cross-check** (UnityPy, MIT, driven strictly as a black box — its source was
      never read, per `CONTRIBUTING.md` §2's "comparing observable behaviour is legitimate, reading it to find
      out how to write something is not"): counts **2,156/2,156**, index hashes **2,156/2,156**, position
      hashes **2,155/2,156**, the lone miss being the compressed mesh's dequantisation *association order*
      with 0 of 7,311 values off by even one quantisation step — agreement on structure, not a discrepancy in
      it. The reader's larger raw enumeration (2,169) is fully accounted for: the extra 13 are the engine's own
      builtin meshes under `Resources/`, outside `14`'s 39-file corpus, and they pass every check **13 of 13**
      separately. **Worked demonstration that the buildings are actually reachable:** `VAB_lev1` 12,190
      vertices / 8,748 triangles / 27 submeshes, `VAB_lev3_wrecked` 20,025 / 12,981 / 14, `runway_lev1_
      polySurface4` 4,094 / 4,525 / 3, and others — bounding boxes reproduced at exactly zero relative error on
      all 10, at building scale in metres and consistent with `17` §5.3's frame. Still `[P]` and honestly
      labelled as position-confirmed-but-content-untested, because this corpus contains no instance to test
      against: blend shapes, 32-bit indices, `baseVertex != 0`, non-triangle topology, and baked collision
      blobs (0 occurrences each). New `assetprobe/Mesh.cs` (modes `mesh`/`meshone`/`meshgap`/`meshdigest`/
      `meshextern`) and `meshcrosscheck.py`; no geometry is written to disk or quoted in the document
      (`CLAUDE.md` rule 6). Every number above independently re-run and reproduced by the session lead.
- [ ] 25. **Two coordinate readings settle the space-centre frame's compass orientation** (`17` §7.3, §10
      item 2). The launch-pad geodetic position is `[P]` only because "local `+x` is east" is assumed; the
      composed value (−0.096910°, −74.557605°) agrees with the reference implementation's own readout to about a
      metre in longitude, but that is a community-aggregated figure, not a measurement this project has taken.
      Belongs in `observations/QUEUE.md` alongside `14` §8 item 12's texel-to-metres question — both are
      "fly there and read the instrument" tasks, not further scanning. **Now queued and takeable** (plan 036d
      built the real, data-driven site this observation needed instead of placeholder geometry) —
      `docs/observations/QUEUE.md`'s `Q-17-compass`. Until that reading is taken, 036d's `siteYawDegrees`
      carries a **90°** visual correction (not a resolved compass reading) found live in the Editor: the
      site initially rendered 90° off from the correct orientation.
- [x] 26. **Whether scaled-space world compression is linear** (`14` §7.16 / §8 item 18). **Closed:
      linear, divisor 6000.** `displayR = colliderR × localScale = m_Radius / 6000` on 13/17 bodies
      to 3 s.f. Positions in the scene file are a layout, not SMA/6000. They keep 1:1 and 1/6000
      at once with two cameras (`Camera LocalSpace` + `Camera ScaledSpace`). 013 floor is
      **`1/6000`**: sim is float64, Factor cancels out of metre-error, so their distant
      number is safe as a presentation size. Close-up still raises Factor toward 1.
- [x] 27. **Close-up Factor (plan 013)** — **done.** Dynamic Factor so a focused craft is a
      readable mesh; zoom stored in sim metres; floor `1/6000`, ceiling 1; `M` express-lerps to
      orbit view. Follow-ons on the same branch: craft icons (no craft exaggeration),
      screen-fraction taper out to system range, planet orbits only at System, home-body
      texture meridian + pad height sampled at mesh longitude. Tests: 195 data + 392 sim.
      **014 is done** — M2 sketches 015–017 are unblocked.
- [x] 28. **Close-range terrain (plan 014)** — **done.** Shared-vert rings below ~10 km,
      64-sub displaced globe from ~100 km, 16-bit launch-site decal in
      `BodyElevationSampler`. 32-sub globe retired for the flight camera. Full-planet
      LOD stays 006 Milestone 3. Tests: 207 data + 393 sim.
- [x] 29. **Engine part data: mounting topology, shroud/jettison, gimbal** — **new `18-engine-part-data.md`**.
      Corrects the scope of an implementer research note (`Periapsis/docs/plans/research-engine-shroud-
      gimbal.md`, produced from a message sent there by accident) that reached compatible conclusions on
      every specific claim it made but searched only `Squad/Parts/Engine/*/` (38 files) — the corpus-wide
      text search finds **58** engine parts (every deprecated Squad engine, every Making History expansion
      engine, and 2 engines outside any `Engine/` directory). Recomputed every count over the corrected
      corpus, and found a mechanism the narrower sample didn't surface: on the 6 engines whose shroud spans
      more than one mesh, `ModulePartVariants` selects which shroud is active **and can relocate the part's
      own attach node per size variant** — a materially different finding from "jettison hides a mesh," not
      just a bigger sample of the same one. Open: which side of a jettison's occupancy check shows the
      shroud (`[H]`, needs behavioural observation), and whether the named gimbal/shroud transforms exist in
      the corresponding `.mu` mesh — blocked on no tool in this project currently keeping `.mu` object-name
      strings (`18` §6), a small addition, not new reverse-engineering.
- [x] 30. **Engine orientation from data alone** — `18` **§10** (draft 2), and the tooling gap item 29 left
      open is closed. New `muprobe` mode `xforms` (`analysis-tools/muprobe/Xform.cs`) keeps per-object **names and
      transforms** while walking, plus `analysis-tools/enginethrustaxis.py` to join the `.cfg` and `.mu` sides.
      **Closed:** every `.cfg`-named thrust transform exists in the model (**56 of 56** resolvable engines;
      gimbal **34 of 34**) and is never the model root (**0 of 56** at depth 0) — `18` §6's `[H]` discharged;
      `.cfg`→`.mu` resolution **56 of 58**, the 2 failures being deprecated parts naming models that no longer
      ship, and the `mesh =` key sometimes omitting the `.mu` extension (2 of 2 engines using that form);
      **the part-local frame is invariant** — `node_stack_bottom` direction `(0,−1,0)` in **41 of 41**,
      `node_stack_top` `(0,+1,0)` in **47 of 47**, independently corroborated by legacy `fx_*` exhaust anchors
      dominant on −Y in **102 of 108** — so an orientation heuristic keyed to node fields is reading a
      constant; **model root position is authoring-scene junk** (non-zero in **57 of 70**, up to ~30 units) and
      must be discarded, while root rotation must be applied (identity in 67 of 70, the 3 exceptions yaw-only)
      and root scale is `(1,1,1)` in **70 of 70**. Also **corrects `18` §5.2**: thrust and gimbal name the same
      transform on only **7 of 35** engines, not "frequently" (exhaust FX, by contrast, **39 of 42**).
      **Negative result, and it is the headline:** there is **no** corpus-wide rule linking the thrust
      transform's authored rotation to the node direction — best single composed axis (+Z) agrees on **19 of
      40**, local-only on 17 of 40, and 13 of 56 composed axes are not axis-aligned at all. Cause identified
      and quantified rather than guessed: composed rotations are unreliable because `02` §8.9's greedy
      parenting over-nests, which §10.6 demonstrates from the bytes (`Reliant_v2.mu` parses as a 12-deep chain
      of seven mutually-nested colliders) and separates cleanly from position (composed *positions* implausible
      in **0 of 40** once the root offset is removed). That promotes `02` §10 item 2 from a caveat to the
      blocking item for any composed-rotation consumer, and gives it a second scoring oracle. En route, two
      constraints invented by muprobe's reader rather than read off the data were removed (tag-2
      `keyCount == 0` is legal; tag 32 with `vertexCount == 0` is the tag word alone), taking the walker to
      **701 of 702** byte-exact with the same single residual as the independent clean-room reader — recorded in
      place in `02` §8.10 / §8.11.
- [x] 31. **`.mu` parent/child attachment closed — tag 1 is the object close marker** (`02` **§8.9.1**, draft 10;
      `02` §10 item 2 was the largest open item in the format and is now shut). The mechanism `02` §8.9 was
      hunting for was already in its own chunk table, mis-labelled as a "payload-less marker of unknown
      purpose": **a tag-1 chunk ends the current object's chunk list and returns the reader to its caller.**
      Tag 0 keeps its meaning; a run of N tag-1 words pops N levels with no special case. **Byte consumption
      is provably invariant under the choice**, which is why the earlier draft's own test ("tag 1 or tag 22 as
      a general terminator — neither improves on stopping at an unknown tag") was a true measurement of a
      quantity that cannot answer the question — the single most useful lesson from this pass, recorded in
      place in `02` §8.9. Scored instead against four oracles outside byte consumption, all 702 files:
      animation target paths at **immediate-child** strictness go from **1,070/11,219 (9.5%)** to
      **11,063/11,219 (98.6%)** — 99.4% excluding 94 paths that name objects absent from their own file, and
      the published 14.8%/99.6% "ordering right, spacing too large" signature collapses onto itself, which is
      what "no inserted levels" looks like; numbered-name series (`Col1`, `Col2`, …) read as **siblings** in
      **962/1,623 (59.3%)** versus **0/1,623** under the greedy rule; collider-bearing objects wrongly given
      children fall from **1,378/1,704 (80.9%)** to **188/1,704 (11.0%)**; and `18` §10.6's independent
      engine oracle — composed thrust axis versus the invariant bottom-node direction — goes from **19 of 40**
      to **38 of 40**, with composed `+Z` exactly `(0,−1,0)` on **52 of 56** engines and only 3 of 56 not
      axis-aligned (all three small, plausibly authored cants). The rule also makes an arithmetic prediction
      the greedy rule cannot: `tag1Count == objects − 1 − endDepth`, which holds in **701 of 702 files**, the
      exception being the one file that does not parse at all. **Two byte-neutral chunk-sizing errors were
      found and corrected en route, and both had been hiding a marker**: the tag-2 animation trailer is
      `string; byte`, not `string; uint32; byte` (`02` §8.10 — the "uint32" was the next chunk tag; 161 of 161
      chunks now land on a valid tag versus 12 of 161), and a zero-material tag 8 is 12 bytes with a 2-byte
      tail, not 16 with a "constant 6-byte tail `00 00 01 00 00 00`" (`02` §8.8.1 — the tail is not constant;
      `ladderTelescopic/model.mu` has six zero bytes there, i.e. a tag-**0**). Consequence:
      **the "naked object header" construct earlier drafts documented does not exist** — all 157 instances
      were those two sizings swallowing a tag-0 word, and all 6,296 objects in the corpus are tag-0-introduced
      (`02` §8.9 point 2, retracted in place). Also corrected: the 11th transform float is **not** "always
      exactly 1.0" — 680 objects carry it, only 442 are `1.0`, and in **680 of 680** it equals the 8th
      transform float bit-exactly, which rules out any count reading but leaves a **scale-axis ambiguity on
      the 182 non-uniform-scale objects** now tracked as `02` §10 item 5 (the obvious control-group
      discriminator was tried and does not separate the readings — a well-evidenced negative). Negative result
      worth keeping: **Unity layer/tag agreement does not discriminate** (parent→child 95.8%, sibling pairs
      96.3%). Residual: 62 animation paths in 6 files, 5 of them skinned/armature models, still disagree at
      immediate-child strictness. Tooling: four new small `muprobe` modes, no existing mode altered —
      `parenting` (the scoring harness), `t2trail`, `chunkseq` (an object's own chunk-tag sequence, which is
      what made the close marker visible at all), `ptree`, and `xformsp` (the `xforms` schema under the
      corrected rule, so `enginethrustaxis.py` re-runs `18` §10.6 with zero change to its scoring code).
      **Practical effect, and it is the reason this mattered**: a `.mu` mesh importer can now compose
      per-object transforms up to the root and get the authored geometry, corpus-wide, instead of concatenating
      raw local-space vertices. `18` §10.9 item 7's "do not build anything on a composed rotation" is
      superseded; the trap it leaves behind is that **byte-exactness does not certify the tree**, so a reader
      that is 701/702 exact and still greedy will look right and be wrong.
- [x]/[ ] 32. **`attachRules` narrowed by structural correlation, not closed** (`01` §9 item 2, draft 5;
      relevant to `docs/plans/017-editor-catalogue-and-attach.md`'s own flagged blocker, `Q-01-02`). Across
      all 544 five-value parts (550 total; 6 more are an 8-value form on `Wheel/LandingGear` parts, not
      analysed), three of the five boolean positions correlate cleanly with attach-node presence already
      fully decoded elsewhere (`01` §7.1): position 0 with having any `node_stack_*` (541/544, 99.4%
      agreement), position 1 with having `node_attach` (526/544, 96.7%), position 2 also with `node_stack_*`
      but less cleanly (508/544, 93.4%, and diverges from position 0 on 35 of 544 parts — a real minority,
      not smoothed over). Positions 0 and 1 are independent of each other (co-occur on only 206 of 544),
      consistent with gating two different capabilities. Positions 3 and 4 have **no** clean single-fact
      correlation against anything checked, including `category`. **This is `[P]`, not `[C]`** — correlation
      with a structural fact a part happens to also have is not behavioural proof of what a position *gates*;
      settling that, and positions 3–4 in any form, still needs `Q-01-02`'s queued observation (`01` §9 item
      2, `11-behavioural-observation.md`). What this changes practically: a temporary explicit rule for 017
      can now cite three data-backed positions instead of guessing all five, per that plan's own "document a
      temporary explicit rule" fallback. New `analysis-tools/attachrulescorr.py`, reproducible, no install path
      hardcoded.
- [x] 33. **Symmetry has a real stored representation after all** (`01` **§12.6.1**, draft 5). Corrects an
      assumption already checked into a Periapsis plan sketch ("symmetry is an editor-authoring concept, not
      a stored data format") — checked directly against the 59 stock `Ships/**/*.craft` files (2,578 `PART`
      blocks) and it's only half right. Final part poses genuinely need no symmetry-aware decode (position/
      rotation are independent per-part values, §3.4), but **group membership is persisted, and the original
      game re-derives it from the file rather than re-detecting geometric symmetry**: `sym = <partName>_<id>`
      lines form a fully-connected reference set naming every *other* member of the group (1,834 of 2,578
      parts carry at least one; line counts are always `N−1` for a plausible symmetry count — 1478 pairs,
      280 groups of 4, 48 of 3, 16 of 8, 12 of 6). `symMethod` (`Mirror`/`Radial`) is on every part, grouped
      or not (744 ungrouped parts still carry one) — it's the last-used tool setting, not proof of an active
      group, a distinction worth stating because it's easy to read backwards. `mir` (7 of 2,578 non-default)
      is recorded but held at `[H]` — it doesn't track `symMethod == Mirror`, so it isn't simply "this is a
      mirror instance." Practical consequence for 017b: a symmetry feature that only writes final poses will
      render correctly once but silently lose group editability on any craft loaded from — or intended to
      remain compatible with — the stock format; §12.6.1 spells out what a writer needs to preserve. New
      `analysis-tools/craftsymmetrycensus.py`, reproducible, no install path hardcoded.
- [x] 34. **The six per-part `.craft` staging fields decoded** (`01` **§12.6.2**, draft 6; relevant to
      the `docs/plans/018-editor-staging.md` family, specifically `018b-craft-writer.md`). `istg`, `dstg`,
      `sidx`, `sqor`, `sepI`, `attm` are
      present on every `PART` block (9,474 of 9,474, corpus widened from the 59 stock files to all 220
      `.craft` files including saves/missions/contracts, because the wider set is where the interesting
      failures live) and were previously unexamined — **also corrects `01` §12.4's claim that save and
      craft `PART` schemas share no keys** (all six occur in `.sfs` `PART` nodes too, 16,885 occurrences).
      `attm` turns out not to be a staging field at all — it's the attach-mode tiebreaker for parts with
      both a stack and a surface attachment to their parent (§7.1), decisive on 3,042 of 3,044 decidable
      edges. Of the real five: **`istg`** is the only primary input (user-assigned stage, `-1` = unstaged);
      **`dstg`**, **`sepI`**, and **`sqor`**/**`sidx`** are all *derived caches* over the part tree plus
      module inventory, scored against an independent oracle tree built from `link`/`srfN`/`sym` reciprocity
      (exactly one root per file, 220 of 220) rather than trusted directly — `dstg`'s edge-differential rule
      holds on 9,193 of 9,254 edges, `sepI`'s structural walk on 8,475 of 8,574 (**2,578 of 2,578 exact** on
      the 59-file stock subset), `sqor`'s "does this stage do something" bit on 9,219 of 9,474. **The
      residual is explained, not just measured**: a controlled near-duplicate (a subassembly cut from a
      craft, same `persistentId`s) shows the same part's `sepI` at `+1` in one file and `−1` in the other —
      these are caches that go stale after a stage renumbering and are never recomputed on save. Writer
      guidance follows directly: store `istg`/`attm`, derive the other four from the tree on write, and on
      read prefer recomputing over trusting stored values (3–8% of parts have a stale one corpus-wide).
      Genuinely still open: which part is the `.craft` root (no explicit field, "first `PART`" is a proxy
      that holds on 209 of 220 files — `Q-01-craft-root`); whether the original reader honours these fields
      at all or recomputes them unconditionally on load (`Q-01-staging-cache`); what `stagingEnabled` gates,
      since it's `True` on several modules that demonstrably don't earn a stage entry. New
      `analysis-tools/craftstagingfields.py`, reproducible, no install path hardcoded.
- [x]/[ ] 35. **Drag-cube 24-field layout tested against real mesh geometry — mostly confirmed, one part of it
      refuted** (`09` **§1.5.1**, rev.3; closes `09` Q5, opens Q5a/Q5b/Q5c). The `[P]` layout published in
      rev.2 (six faces × `(area, Cd, depth)`, then centre, then size) had never been checked against anything
      outside the `cube =` line itself — it read one line, saw six plausible triples and two plausible
      vectors, and stopped, which is `05` §6's "sampling a handful invites confident error" exactly. The
      oracle was already in hand: item 31's corrected `.mu` parenting makes composed mesh vertices
      trustworthy, so the part's own bounding box can be derived from the bytes with no reference to the cube.
      **Confirmed [C]:** fields 18–20 are the bounds **centre** and 21–23 the bounds **extent**, on an
      unpermuted axis map — **145 of 155** clean single-variant parts agree within 1%, and the figure is flat
      from a 10% bar (147) down to a 0.1% bar (142), i.e. matches are structural rather than approximate. The
      falsification test is the permutation control: all six assignments of the three measured extents to the
      three size slots were scored, and on the **96** parts whose extents are pairwise distinct by >2% the
      identity fits **90 of 96** while **every other permutation fits 0 of 96**. Fields 0–17 are six triples
      with faces in **opposite pairs** (the shared-area prediction holds on **432 of 435** pairs in the
      verified cohort, **740 of 787** lines corpus-wide, and all 47 whole-line exceptions are flag/decal parts
      where one member is exactly `0` — a single-sided surface, which no non-paired reading explains), ordered
      **±X, ±Y, ±Z** on the same axis map (silhouette area within the other-two-extents bound on **830 of 870**
      face records, versus 566 and 584 under the two rotations), and within a triple the second slot is
      **dimensionless** and the third a **length** — the p90/p10 spread of the second worsens 1.75→25.24 when
      divided by the axis extent while the third's improves 15.95→8.82, and the second is bounded to `(0,1]`
      on **870 of 870** verified face records. **Refuted [C as a negative]:** the third slot is *not* a depth
      in any sense bounded by the axis it belongs to — that holds on only **710 of 870** (81.6%, p95 up to
      1.40 of the extent, max 2.27), which per `05` §4 is a refutation, not a rule with exceptions. The
      published `[P]` had attached a *name* to a correctly-located slot, which is the part of a layout claim
      least likely to get checked. **Still open:** which member of each face pair is the `+` face — the only
      handle the vertex data offers (centroid skew) reaches **63 of 98**, 64.3%, so the probe is recorded as
      inconclusive rather than rounded up (Q5a); and why **9 of 155** clean entries are off by a *single
      uniform factor on all six centre/size fields* (0.600 … 2.150), none derivable from any `.cfg` scale key
      — stale generated-cache hypothesis at `[H]` (Q5c). That uniform-factor signature is itself corroborating
      evidence for the centre/size reading, since a mis-parsed field trio would not produce one common factor
      across six fields. **A second corroboration worth recording because the two instruments share no
      mechanism:** the single genuine *shape* mismatch in the clean cohort is `decouplerRadialHDM/model.mu` —
      the same and only file that item 31's byte-level walk fails to consume exactly (`02` §8.9). Geometric
      residual is therefore **1 of 155**, not 10. Two secondary rules fell out and both are needed just to get
      from mesh to cube frame, both `[P]` on small but unanimous denominators: an **absent `rescaleFactor` key
      means `1.25`** (4 of 4 clean parts fit at 1.25, 0 of 4 at 1.0), and **the cube frame excludes the model
      root object's own rotation/scale** (2 of 2 parts with a non-identity root fit only when it is treated as
      identity; `strutCubicOcto/model.mu`'s −90° X root otherwise swaps the Y and Z extents). The latter does
      not contradict `18` §10.8 — that section is about *placing* a model for rendering — but it does mean a
      loader must not reuse one composed chain for both purposes. Also confirmed the variant-count trap: cubes
      per part run 1 (341), 2 (70), 3 (61), 4 (10), 5 (13), 9 (2) over **497** parts, with **36** distinct
      labels and one part listing `Default` twice, so assuming one cube per part silently drops 156 parts'
      worth of states. New `muprobe` mode `bbox` (`analysis-tools/muprobe/BBox.cs`, no existing mode altered;
      reproduces `xformsp`'s **701 of 702** byte-exact figure, which is what certifies the walk), plus
      `analysis-tools/dragcubecensus.py` (text-only stage) and `analysis-tools/dragcubegeom.py` (the
      cross-reference), both reproducible with no install path hardcoded.
- [x] 36. **Space-center hub and playable loop (plan 022)** — **done.** Cold boot → hub → assembly
      building → KSC pad launch → flight → return (`022a`–`022e`). Scene is `WorldScene`. Hub
      camera 100 m default / 30 m min; structure labels world-space TMP under SimHost. Placeholder
      site only — real terrain, hub-camera altitude clamp, and screen-size floor remain deferred
      (`022b`). `DemoFreePlayHost` type names kept.
- [x] 37. **Facility materials: how a building's appearance is stored** (`14` **§8 item 19**) — **ANSWERED.**
      **Closed in full by `14` §7.18 (parts a, c) and §7.19 (part b), draft 14.** Headline numbers, each
      independently re-run before this was marked: `Material` parses **1,149 of 1,149** at zero slop with
      **2,678 of 2,678** texture references resolving; `MeshRenderer` parses **3,806 of 3,806** at zero slop
      with **5,480 of 5,480** material references resolving to `classId 21`; the material→submesh rule is
      `m_StaticBatchInfo.firstSubMesh + i`; and `17` §8.3's 616/603 gap is accounted for item by item.
      **Three things the answer changes for 036e specifically.** (1) `m_TexEnvs` is `PPtr<Texture>`, **not**
      `PPtr<Texture2D>` — 10 of 2,678 references are `Texture2DArray`/`Cubemap`/`RenderTexture`, so block 3's
      reader must not hard-cast. (2) The 51 renderers with fewer materials than submeshes are **statically
      batched**, not anomalies; block 2's joint constraint needs the `m_StaticBatchInfo` window or it will
      report false failures. (3) Facility textures are **441.4 MiB resident** against 179.5 MiB stored — the
      2.5× gap is 28 crunched textures — so block 4 cannot budget from `StreamingInfo.size`, which
      under-counts by ~275 MB. That was the risk register's High item and it is now measured.
      Original request text follows, kept for provenance.

      **Question for the spec writer — this was the only thing standing between plan 036 and textured
      buildings.** Plan 036 (`docs/plans/036-facility-geometry.md`) can now read the ground facilities'
      geometry — `20` decodes Unity `Mesh` at zero anomalies on **2,156 of 2,156**, §7.17's externals
      table resolves the 37 cross-file facility references `17` §6 could not, `17` §5 places them,
      **036a** (container tail, externals, hierarchy) is implemented, **036b** (Unity Mesh reader)
      is implemented, and **036c** (facility catalogue) is implemented: roster with 9 upgrade + ≥10
      non-upgradable nodes, ≥11 facility nodes with tier arrays, ≥33 tier-prefab refs, ≥33 by name
      pattern, static placement direction vectors, named locations, divergence report, spawn markers
      (6 of 33 with markers, 30 of 33 with MarkerAnchor), model extractor (≥616 MeshFilter refs,
      ≥337 distinct mesh names), and 12 SkinnedMeshRenderer objects. 1,571 tests pass, 0 failures.
      Original request text follows, kept for provenance.

      **Correction, found during 036d's Stage-1 investigation.** `data/Scene/SceneStaticObjectPlacement.cs`'s
      direction-vector magnitude gate shipped as `mag > 0.1f && mag < 10000f` — the inverse of `17` §3.1's own
      oracle, `1e4 ≤ |v| ≤ 1e7` (a surface *position*, radius-scale, not a small unit vector). The bug silently
      discarded every real placement vector and kept only coincidental small-magnitude noise; the merged tests
      never caught it because both `FacilityDivergenceReport` tests passed placeholder `(0,0,0)` stock values,
      so a wrong report still returned a finite non-negative number. Measured effect: with the real
      `DemoFreePlaySession.StockPad*` constants, the buggy band picked an unrelated instance and reported a
      1,361,747 m separation (larger than the home body's own radius); the corrected band finds `KSC` itself
      (magnitude 591,227.5, matching `17` §3.2's table exactly) and reports **447 m** — small, and consistent
      with 036d anchoring by the pad marker rather than the site root. Fixed to `mag >= 1e4f && mag <= 1e7f`;
      `tests/Periapsis.Data.Tests/FacilityDivergenceTests.cs` now asserts against the real stock constants
      (a sane-separation ceiling, not the exact figure, per decision 10) and against `KSC`'s magnitude landing
      in `17` §3.1's band, so a regression back to the old band fails loudly instead of silently.
      What it cannot do is give them surfaces. `17` §8.3 counts **603** `MeshRenderer`s across the 33
      facility tier prefabs and not one of them is readable past its name, because the two structures that
      carry appearance are the two `14` explicitly leaves open:

      - **(a) `Material.m_SavedProperties`** — §7.11 decodes `Material` to `m_Name` + `PPtr<Shader>` and
        stops, noting the property maps follow undecoded. That region holds the texture references, colours
        and floats. An oracle is already in hand and is the one §7.17.2 used: every texture `PPtr` must
        resolve through the now-decoded externals table to a `classId 28` object, so a misaligned read fails
        loudly rather than plausibly. Plus exact byte consumption against `byteSize`, slop histogram not
        tolerance, as §7.3 did for `Texture2D`.
      - **(b) `Renderer`'s layout, hence `m_Materials` as an array** — §7.17.5's own scope caveat: the
        `PPtr` was found by §7.12's **blind offset scan** at offset 68 on two bodies and is *not* part of
        §7.17.2's validated 13,919 denominator. One scanned pointer is not a
        `vector<PPtr<Material>>`, and `20` §10 records facility meshes with **27 submeshes**, so the array
        and **the index→submesh mapping rule** are both needed. Validate jointly: length consistent with the
        sibling mesh's submesh count, every entry resolving to `classId 21`. §7.15.3's measured
        false-positive floor and `17` §9 item 6 are why a scan alone is not evidence.
      - **(c) Where those textures physically live** — inline, `.resS` or `.resource`, and in which
        containers. §7.3/§7.4 read all three already, so this is a census, not new format work. `17` §6's
        correction is the precedent for measuring rather than assuming: it turned 4 supposed engine-builtin
        primitives into 33 authored meshes in another file.

      **Narrowing worth having up front: `Shader`'s own layout (§8 item 7) is *not* a prerequisite.** The
      product maps every material onto Unity's Standard shader **by property name**
      (`unity/Assets/Periapsis/Scripts/MaterialBuilder.cs:39`), so shader *identity* can stay undecoded
      indefinitely — which makes §7.11's own hedge that *"`pathId`-level shader identity may be sufficient
      for most purposes"* correct for this consumer, and takes the one "genuinely hard" item off the
      critical path. Item 7 stays open on its own merits.

      Consumer is `docs/plans/036e-facility-materials.md`, whose blocks 1–2 are this research and whose
      blocks 3–5 cannot start until it lands. Acceptance bar is `04`'s as usual: confidence labels,
      denominators, whole-corpus zero anomalies.

- [x] 38. **`SkinnedMeshRenderer`'s own tail: `m_Mesh`, bones, blend shapes, bounds** (`14` **§7.19.9**) —
      **ANSWERED.** `docs/plans/036c-facility-catalogue.md` named this as a gap it "has to face rather than
      route around": the 12 facility `SkinnedMeshRenderer`s (`17` §8.3) are unreachable through the
      `578 + 37 + 1 = 616` `MeshFilter` accounting because a skinned mesh's geometry reference lives in
      `SkinnedMeshRenderer` itself, in the tail past `m_Materials` that `14` §7.19.6 explicitly left
      undecoded (a measured 80–524 byte residue across 15 slop buckets, description only).
      Now specified: `m_Quality`, `m_UpdateWhenOffscreen`, `m_SkinnedMotionVectors`, `m_Mesh` (`PPtr<Mesh>`),
      `m_Bones` (`vector<PPtr<Transform>>`), `m_BlendShapeWeights` (`vector<float>`), `m_RootBone`
      (`PPtr<Transform>`), `m_AABB`, `m_DirtyAABB`. Corpus-wide, all 39 files, **8,507 of 8,507**
      `SkinnedMeshRenderer` objects parse at zero slop; `m_Mesh` resolves to `classId 43` on **8,507 of
      8,507**; **28,861** `m_Bones` entries and **8,507** `m_RootBone` references all resolve to `classId 4`
      or `224` (`Transform`); `m_BlendShapeWeights` is empty on 8,507 of 8,507. The facility cohort
      reproduces `17` §8.3's own **12** exactly, with the same 100% resolution: 8 `Flag` nodes at 15 bones,
      4 `Rope` nodes at 2 bones. The hypothesis was not arbitrary: every one of §7.19.6's 15 slop values is
      congruent to 68 (mod 12), and 68 is exactly this layout's fixed size with zero bones and zero blend
      shapes — so "68 plus *n* bones" already predicted all 15 totals before a single byte was parsed under
      the new layout.

      Consumer is `docs/plans/036c-facility-catalogue.md`, whose extractor can now read
      `SkinnedMeshRenderer.m_Mesh` for these 12 nodes exactly as it reads `MeshFilter.m_Mesh` for the other
      603 `MeshRenderer` nodes, and build a bind-pose skeleton from `m_Bones`/`m_RootBone` — as far as
      umbrella decision 8 (`036-facility-geometry.md`) commits to for skinned content. Tooling: `assetprobe`
      modes `skinnedtail`, `skinnedtailksc`, `skinnedtailhex` (`analysis-tools/assetprobe/SkinnedMeshRenderer.cs`).

<!-- Items 39-44 were numbered 36-41 in the workshop copy before the two copies were merged (2026-10-04); the implementer copy had already used 36-38 for different items. Item 42 (facility appearance) and item 37 cover overlapping ground and are kept as written. -->
- [x] 39. **`.craft` symmetry geometry decoded — frame, mirror plane, and radial rotation, with `rot`'s
      residual fully characterised** (`01` **§12.6.3**, draft 7). Closes the gap §12.6.1 left open: it proved
      symmetry group membership is stored (`sym`) but said nothing about what a group's `pos`/`rot` values
      actually satisfy — the exact question 017b's symmetry tool needs answered before it can compute a new
      copy's pose instead of guessing one. Corpus: the same audited 59 stock `Ships/**/*.craft` files / 2,578
      `PART` blocks §12.6.1 used. Union-find over `sym` recovers **829 real groups** (576 `Mirror`, 253
      `Radial`), every one fully connected in the strict transitive sense (0 of 829 violations) with unanimous
      `symMethod` (0 of 829 mixed) — and **refutes** the assumption that a group shares one immediate parent:
      only 206 of 576 `Mirror` and 123 of 253 `Radial` groups do. Two more assumptions fell before the real
      answer emerged, each recorded as a refutation rather than patched over: `pos` reflecting through the
      shared coordinate origin fits only 148 of 576 (25.7%); composing `pos`/`rot` up the part tree as
      parent-relative offsets (the standard scene-graph convention, tested against the identical per-file-axis
      methodology as the winning hypothesis) fits only 95 of 576 (16.5%). **The real answer: `pos`/`rot` are
      literal values in one frame shared by the whole vessel**, and `Mirror` reflects `pos` through the plane
      at the *root part's own coordinate* on a per-craft axis (X for 33 of 39 stock files with any pairs,
      mostly `SPH`; Z for 6, all `VAB`) — 576 of 576 pairs fit exactly at a tolerance of one part in a
      thousand of a metre. `Radial` groups rotate `pos` by an exact `k·360/N` about a per-group axis chosen
      the same way (in-plane radius spread averaging 0.015% of the radius across 253 groups; median angular
      deviation from the exact value is 0.000000°, worst case 0.68° corpus-wide) — confirming the legal
      `Radial` size set `{2,3,4,6,8}` specifically, not just in aggregate with `Mirror`. `rot` under `Mirror`
      (and 2-way `Radial`, which is geometrically the same shape) resisted a single clean formula — every
      global sign/permutation search tops out under 60% — but the per-craft-axis-specific best formula (334 of
      576 exact) leaves a residual that is itself a clean finding: **all 242 non-exact pairs differ from the
      prediction by exactly 180°**, no other angle occurring, matched by 2-way `Radial`'s own N=2 shortfall
      (234 of 326, vs. N≥3's clean 356 of 356). Held at `[H]`, not asserted: the natural explanation is
      180°-rotationally-symmetric meshes (a cylindrical tank or gear bay looks identical after an extra
      half-turn) admitting two equally valid quaternions, but verifying that needs mesh geometry this document
      doesn't consult — a spot-check against `mir` (§12.6.1, still `[H]`) on the 3 of 7 `mir`-outlier parts
      that land in a tested `Mirror` pair was inconclusive (2 of 3 fit exactly despite `mir` *differing*
      between members; the 1 residual pair has *matching* `mir`) and is recorded rather than forced. Writer
      guidance follows directly in §12.6.3.5: never compose `pos`/`rot` through a parent transform; compute a
      `Mirror` copy by reflecting through the root's own coordinate on the craft's established axis; compute a
      `Radial` fan by rotating about the group centroid. New `analysis-tools/craftsymmetrygeometry.py`,
      reproducible, no install path hardcoded.
- [x]/[ ] 40. **`CelestialBody`'s second `AnimationCurve` fully dumped — one hypothesis refuted, one narrowed,
      and a size-based negative-control assumption corrected** (`16` draft 2, §5/§2.1/§6). Closes `16`'s own
      §5 gap (only `Kerbin`'s first two keyframes had ever been read) with a new `assetprobe` mode, `atmocurve`
      (`analysis-tools/assetprobe/AtmoCurve.cs`, builds clean, takes the corpus path as an argument, no scriptId
      or pathId hardcoded — it derives the offset group per instance from the internal-name string's own
      length, `15` §3). **Time-axis-fixed-range hypothesis confirmed:** all 5 atmosphere-bearing bodies' second
      curves start at `time=0` and end at exactly `time=90`, **5 of 5**, despite `atmosphereDepth` spanning a
      fourfold range (50,000–200,000 m) — a domain that cannot be altitude in metres and is most consistent
      with degrees (latitude or solar angle). **Sea-level-pressure-correlation hypothesis refuted:** `value[0]`
      vs. sea-level pressure has no common scale factor across the 5 bodies (ratio 0 to 2.96, `Eve` exactly
      zero) — a clean refutation, not a partial fit. The value axis is monotonically non-increasing on **5 of
      5** and has temperature-like magnitude (tens of Kelvin, identical `Keyframe` encoding, **25 of 25**
      keyframes matching curve 1's weight-field constants), so the best-supported reading is a temperature-bias
      curve over latitude or solar angle — narrowing `16` §6 Q1 to one family without fully closing it, and
      redirecting rather than answering §6 Q4 (this specific curve is probably not a stored pressure curve; one
      may still exist elsewhere, unexamined). **Unplanned but load-bearing correction found while building the
      tool:** the atmosphere block is structurally present in **17 of 17** `CelestialBody` instances, not 5 of
      17 as `16` draft 1's object-size heuristic implied — it is simply populated with Unity's own
      default/uninitialized values (empty curve, `float.MinValue` `atmosphereDepth`, a single zero keyframe on
      curve 2) on 11 of them. **`Sun` is a twelfth, previously-uncounted exception:** its own temperature curve
      is genuinely populated (6 keyframes, sea-level pressure 16 kPa, molar mass/adiabatic index identical to
      `Jool`'s hydrogen composition, surface value 5840 K within 1.1% of the real Sun's 5778 K photosphere
      temperature `[P]`) while its second curve is the same default single-zero-keyframe placeholder as the 11
      truly-inert bodies — recorded as `16` §6 Q6, not pursued further here since reclassifying "five
      atmosphere-bearing bodies" is a bigger change than this item's scope. Genuinely still open: which
      specific 0–90° variable curve 2 encodes (needs behavioural observation, §6 Q1); the fields preceding
      sea-level pressure (§6 Q3, unchanged); and `Sun`'s own anomaly (§6 Q6, a corpus-read task, not
      behavioural).
- [x] 41. **`SerializedFile` externals table decoded — cross-file references resolve, and a published `[P]`
      is overturned** (`14` **§7.17**, `17` §6 correction). Closes `14` §8 item 8, which had blocked two
      separate named things since it was written. Layout: the metadata region continues past the object table
      with a `scriptTypes` array, then the externals array (`cstring` empty, 16-byte GUID, `int32` type,
      `cstring pathName`), then a ref-type count and a user-information string — **NUL-terminated C strings,
      not `14` §2's length-prefixed aligned strings**, which corrects §2 in place. **Landing oracle: metadata
      ends at `20 + metadataSize` and the parse lands exactly there on 39 of 39 files** — and the base was
      derived rather than assumed, since reading it as 16 overshot by exactly 4 on all 39 (a constant, not a
      distribution), while `dataOffset` is *not* the metadata end (coincides on only 2 of 39). **Indexing is
      1-based (`externals[m_FileID − 1]`), proved by exhaustive fit over 13,919 external `PPtr`s** drawn only
      from already-validated layout positions (277,913 `PPtr`s examined; blind scanning deliberately
      excluded): 1-based resolves **13,919 of 13,919** on all three of index-in-range, target-file-present and
      target-`pathId`-present, where 0-based puts 13,829 *in range* but resolves only **874 of 13,919
      (6.3%)** — the kind of strong success condition `05` §4 asks for, since a naive range check alone would
      not have separated the two. Three independent confirmations: 4 files attain `max(m_FileID) ==
      externalsCount` exactly; target `classId` matches the declaring field on 13,919 of 13,919; and the
      `scriptTypes` array resolves **1,250 of 1,250** entries, every one onto a `MonoScript` (`classId 115`),
      which also identifies what `14` §4's `scriptTypeIndex` indexes and corrects §4's own earlier correction
      (`−1` **is** a sentinel; 2 of 1,252). Name plausibility: 231 entries, 20 distinct `pathName`s, **20 of
      20** naming a real file. **The overturned claim:** `17` §6 labelled all 37 external facility `m_Mesh`
      references `[P]` as probable engine-builtin primitives. Resolved, that is **confirmed for 4 and refuted
      for 33** — `m_FileID 3` is `Library/unity default resources` and does contribute genuine primitives
      (`Sphere` ×3, `Quad` ×1), but `m_FileID 5` is `sharedassets0.assets` contributing 33 references to six
      *authored* meshes, including `obj_tower` (165,380 B) and `obj_tank_002` (133,844 B), and the one reused
      15 times is `RnD_ap_cylinderRoom_01` — research-complex architecture, not a collision proxy. The failure
      mode is recorded in place: reference *concentration* was read as evidence of primitive-ness, but
      concentration is equally consistent with shared set-dressing pulled from a common scene file. **Practical
      consequence, and the reason this matters for the ground facilities:** their geometry is not confined to
      `sharedassets9.assets` — rendering the higher-tier prefabs completely requires resolving into
      `sharedassets0.assets` and into the engine's own `unity default resources` as well. Also confirms a
      prediction `14` §7.12 made before this decode existed: the scaled-space `Material` references resolve to
      `NewKerbinScaledSpace` and `MunScaledSpace` in `sharedassets2.assets`. New `assetprobe/Externals.cs`
      (modes `externals`/`extresolve`/`extlookup`/`extrefs`/`extmesh`); every number above independently
      re-run and reproduced by the session lead before this entry was written.
- [x] 42. **Facility appearance decoded — `Material.m_SavedProperties` and `Renderer.m_Materials` — closing
      `14` §8 item 19 in full and unblocking the product repo's plan 036e** (`14` **§7.18**, **§7.19**, draft
      14). The consumer registered this as the one thing standing between plan 036 and textured buildings:
      geometry was readable (item 24) and placeable (`17` §5), but every facility came out untextured because
      the two structures carrying appearance were the two `14` explicitly left open. Both are now specified
      and corpus-validated.
      **(a) `Material.m_SavedProperties` (§7.18).** The whole region after `m_Shader` is decoded —
      `m_ShaderKeywords` (a single space-separated string, **not** a vector), `m_LightmapFlags`,
      `m_EnableInstancingVariants`, `m_DoubleSidedGI`, `m_CustomRenderQueue`, `m_StringTagMap`,
      `m_DisabledShaderPasses`, then `m_TexEnvs` / `m_Floats` / `m_Colors`. No `m_Ints` exists in this
      version. Validated over all **1,149** `Material` objects on four independent oracles: exact byte
      consumption as a **single-bucket** slop histogram (**1,149 of 1,149** at `diff = 0`, no tolerance);
      **2,678 of 2,678** non-null `m_TexEnvs` references resolving with **0** dangling; property-name
      recurrence (`_MainTex` ×807 across 16 unrelated files, **0 of 26,648** names non-ASCII); and **900 of
      900** resolved textures re-parsing under §7.3 with no format outside Unity's enum.
      **The strongest single result is a correction to the request's own framing.** The field is
      `PPtr<Texture>`, the base class — not `PPtr<Texture2D>` as item 19 (and this project's brief) assumed.
      **10 of 2,678** references land on `Texture2DArray` (8), `Cubemap` (1) and `RenderTexture` (1), and each
      one pairs with a property name implying exactly that class: `_AtlasTex`/`_NormalTex` on the home body's
      four `Blend` materials (§7.13.3's index-and-blend maps), `_ReflectionTex` on `PoolWater`, `_MainTex` on
      `kerbalAvatars`. A semantic pairing of that kind cannot arise from a misaligned read, so the ten
      "exceptions" are the confirmation rather than the residue — and a loader that hard-casts to `Texture2D`
      breaks on the blend materials. `20` §8's hazard was checked deliberately: no sub-block is empty on every
      instance, but `m_DoubleSidedGI` is `false` on **1,149 of 1,149** and sits in a bool run absorbed by
      `align 4`, so its position is published `[P]`, not `[C]`, with the falsifier named.
      **(b) `Renderer` / `MeshRenderer` (§7.19).** Specified at `128 + 12n` bytes: **3,806 of 3,806** objects
      parse with the slop histogram a single bucket at zero, and **5,480 of 5,480** non-null `m_Materials`
      entries resolve to `classId 21` (963 cross-file, through §7.17). **The index→submesh rule is
      `m_StaticBatchInfo.firstSubMesh + i`**, identity when unbatched — and it emerged from what looked like
      an anomaly: the 51 renderers carrying *fewer* materials than their mesh has submeshes are statically
      batched into a shared per-scene mesh and window into it, **51 of 51** satisfying both halves of the
      rule. Six genuine residuals remain, all unbatched with *more* materials than submeshes, listed
      individually; **zero** "fewer" cases survive corpus-wide. §7.12's blind-scan offset 68 is **confirmed
      but was incomplete** — it read `m_Materials[0]` as a lone pointer, where **676 of 3,806** renderers
      carry more than one, up to **27** (`VAB_lev1`, matching `20` §10's row exactly at 27 materials / 27
      submeshes). §7.19.8 closes `17` §8.3's **616 / 603** discrepancy item by item: all 13 are
      `MeshFilter`-without-`MeshRenderer`, none the reverse, every one an active collision or FX node — so a
      loader iterates renderers, not filters. The 56 bytes after `m_StaticBatchInfo` are zero on **3,806 of
      3,806**, so the region's *width* is `[C]` but its internal field order is held at `[P]`, per `20` §8.
      **(c) Texture census (§7.18.5).** The facility cohort's **178** distinct textures are **178 of 178**
      `.resS`-streamed — 0 inline, 0 `.resource` — across two containers (`sharedassets9.assets` 171,
      `sharedassets0.assets` 7), and **178 of 178** re-parse under §7.3. **The number the consumer actually
      needed:** **179.5 MiB stored versus 441.4 MiB resident**, a 2.5× gap caused entirely by the 28
      crunched textures (9.1 MB → 283.8 MB). Budgeting from `StreamingInfo.size` under-counts by ~275 MB, and
      against ~22 MB of facility geometry the textures are the footprint. 036e's risk register flagged this
      as High and asked for it to be measured before committing to load them all; it now is.
      **Not needed, and deliberately not done:** `Shader`'s own layout (§8 item 7). The product maps materials
      onto Unity's Standard shader by property name, so shader identity can stay undecoded; item 7 remains
      open on its own merits but is off the critical path. New `assetprobe/Renderer.cs` and extended
      `Material.cs` (modes `matprops`/`mattex`/`renderer`/`rendererksc`/`rendererhex`). Every number above
      independently re-run and reproduced by the session lead before this entry was written.
- [x] 43. **Embedded audio located and its containers decoded — `AudioClip` and FMOD FSB5** (`14`
      **§7.20**, draft 15; `08` **§2.2**, draft 2). Motivated by a product question: can the original's music
      and effects be used without shipping any of it? The answer is architectural rather than legal — read
      from the user's own install at load time and cache locally, exactly as the texture pipeline already
      does — but it needed the formats, and only the *loose* audio was specified (`08` §2.1: 85 `.wav`, 1
      `.ogg`, which are almost entirely sound effects). **The music is not in `GameData` at all.**
      **`AudioClip` (`classId 83`, `14` §7.20).** Layout established after `m_Name`: `m_LoadType`,
      `m_Channels`, `m_Frequency`, `m_BitsPerSample`, `m_Length`, a 12-byte flag run, then a
      `StreamedResource` — an aligned string `m_Source` plus **`uint64` offset and `uint64` size, not the
      `uint32` pair `Texture2D`'s `StreamingInfo` uses** (`14` §7.3), a difference worth stating because the
      obvious move is to reuse that reader — and finally `int32 m_CompressionFormat`. **187 of 187** objects
      parse with the slop histogram a single bucket at zero.
      **FSB5 (`08` §2.2).** Bank header, then sample headers at `0x3C`, each a single **64-bit bitfield**
      (extra-chunk flag, frequency index, channels − 1, data offset × 32, sample count) followed by an
      optional chunk chain. Unity writes **one single-sample bank per clip**, concatenated into the blob:
      `numSamples == 1` on **187 of 187**, `version == 1` on 187 of 187, `nameTableSize == 0` on 187 of 187.
      **The decisive oracle is cross-description agreement**, and it is available because the same clip is
      described twice in two different files by two different producers: the `SerializedFile` stores
      channels, frequency and length; the FSB5 sample header stores frequency, channels and sample count
      independently. Frequency **187 of 187**, channels **187 of 187**, duration (`numSamples / frequency`
      against `m_Length`) **187 of 187** to a worst delta of 1.02 × 10⁻⁵ s, and codec against
      `m_CompressionFormat` **187 of 187**. Supporting: every resource pointer lands exactly on an `FSB5`
      magic and in bounds (**187 of 187**), and bank tiling holds at **187 of 187**.
      **Blob coverage is the cleanest result: every byte of all six blobs is claimed by exactly one clip —
      190,382,560 bytes, 0 unclaimed, 0 overlapping, 0 gap runs.** That total was independently reproduced by
      the session lead by summing the six file sizes from the directory listing, a different route entirely.
      **Real codec split: 114 PCM16 / 73 Vorbis**, by walking pointers rather than scanning. This **corrects
      a preliminary estimate of the session lead's** (≈61 Vorbis / 51 PCM16), recorded in place in `08`
      §2.2.4 with the failure mode named: that scan was pointed at two of the **six** `.resource` blobs,
      because a truncated directory listing hid the other four — which hold 75 clips including all 57 in
      `sharedassets9`. The scan *technique* was sound (§2.2.5 shows an ungated magic scan finds 187 of 187
      banks with zero false positives); the error was in what it was pointed at. PCM16 carries short effects
      and voice lines, Vorbis the music and long ambiences, consistent with the 0.031 s … 341 s length range.
      **Deliberately out of scope: decoding.** FMOD's FSB Vorbis omits the standard setup headers and
      references a stripped shared codebook, which is a separate and much larger task; this item parses
      containers and metadata only. The practical consequence is that the **114 PCM16 clips are reachable
      today** on top of these two sections, and only the 73 Vorbis ones need that work. `20` §8's hazard was
      checked: 10 of the 12 flag-run bytes are zero corpus-wide, so three field *names* stay `[P]` while
      their widths are `[C]`. Also open: extra-chunk types 4 (×7) and 5 (×2), and the PCM16 payload padding
      rule (a clean two-bucket histogram — 110 of 114 carry an extra 32-byte block, 4 do not — held `[P]`
      rather than asserted). **No audio was written to disk or quoted anywhere** (`CLAUDE.md` rule 6); the
      tooling prints statistics only. New `assetprobe/AudioClip.cs` (modes
      `audioclip`/`audiores`/`audioone`/`audioscan`); every number above independently re-run and reproduced
      by the session lead before this entry was written.
- [x] 44. **Primitive collider layouts — `BoxCollider`, `SphereCollider`, `CapsuleCollider`** (`14`
      **§7.21**). Motivated by rebuilding facility prefabs with their primitive collision volumes. Only
      `MeshCollider` had been used; the three primitives were not decoded. Fixed widths: **box 52 bytes
      (647/647), sphere 44 (60/60), capsule 52 (374/374)**, over every such object in every SerializedFile
      under `KSP_x64_Data`. A 28-byte common prefix (`m_GameObject`, `m_Material`, two flag bytes, two
      zero pad bytes), then the class's own tail. `m_GameObject` resolves to `classId 1` on **1,081/1,081**.
      `m_Material` is null or resolves to `134` on **1,081/1,081**. Trigger flag confirmed by all **11/11**
      `PadFXReceiver` trigger volumes. Capsule direction ∈ {0,1,2} on **374/374**. Box order (size, then
      center) is fixed by sign: size is non-negative on 646/647; the one exception is an authored negative
      extent in `level17`, recorded in the spec. The byte at `+25` is named `m_Enabled` only at **[P]**.
      Local-space semantics rest on §7.16's existing [C] law. New `assetprobe/Collider.cs`, mode `collider`.
- [x] 45. **Part effect declarations — flames, smoke and sounds** (**new `29-part-effects.md`**, draft 1). Every
      `EFFECTS` node parses with zero unknown constructs: **69 of 565** parts carry one (only ever directly under
      `PART`), **211** groups (40 names), **291** effect nodes of exactly six kinds (`AUDIO` 204, `PREFAB_PARTICLE` 38,
      `MODEL_MULTI_PARTICLE` 29, `AUDIO_LOOP` 14, `AUDIO_MULTI_POOL` 5, `MODEL_PARTICLE` 1), complete key table per kind.
      Control curves are repeated `x y` keys inside the effect node, not `key =` curve nodes: **246** curves, all
      2-field, x strictly increasing and inside [0, 1] in **246 of 246** — the driving input is not in the data (`[H]`,
      §8 Q1). Asset resolution: `modelName` → `.mu` **30 of 30**; `clip` → `GameData` `.wav` **126 of 126** (16 carry the
      `.wav` extension) or bare-name `AudioClip` in the player files **97 of 97**; `prefabName` and legacy `fx_*` keys →
      root `GameObject`s in `resources.assets`, **25 of 25** distinct names, each exactly once. Legacy declarations:
      **97** parts, **162** `fx_<prefab> = pos, dir, group[, true]` keys (7 fields in 158, 8 in 4) and **208**
      `sound_<clip> = group` keys (11 of 11 clips resolve); the style split is clean — 31 `ModuleEngines` parts are
      legacy-only, 0 `ModuleEnginesFX` parts are. Shaders: the 18 FX `.mu` all use `KSP/Particles/Additive` (8 named,
      10 by old index 15); prefab materials (27 resolved, 15 null slots, 0 unresolved) use
      `KSP/Particles/Additive (Soft)` in 6 and **four `unity_builtin_extra` shaders outside the 243 in 21** — a named gap.
      Two dangling group names on one part (`powersmoke`, `powerflame`). New `analysis-tools/effectscensus.py` and
      `assetprobe` mode `fxprefabs`; outputs committed alongside.
- [x] 46. **Non-legacy clip values decoded** (`30` §5.5, draft 2, closes `30` open question 1; 2026-10-18). Checked on
      all 167 non-legacy `AnimationClip`s against each clip's own first/last-value array (`m_ValueArrayDelta`):
      - curve count `S + D + K` = deltas = binding widths (position 3, rotation 4, scale 3, other 1), **167 of 167**;
      - streamed block = frames `{time, n, n × (curve, k0…k3)}` with −max/+∞ sentinel frames, exact on **167 of 167**;
      - `k3` = value at the key, **16,391 of 16,391** curves;
      - cubic `((k0·dt + k1)·dt + k2)·dt + k3` continuous on **247,692 of 247,720** segments (the 28 misses are in 6
        stepped user-interface clips);
      - dense **757 of 757**, constant **70,488 of 70,488**;
      - in-order binding → curve mapping gives a unit quaternion on **8,697 of 8,697** rotation bindings.

      New `assetprobe` mode `mecvalues` (`analysis-tools/assetprobe/MecValues.cs`; `AnimClip.cs` now keeps the
      value arrays). Same day: `analysis-tools/` back-ported from the workshop copy (`objat`, `biomemaps`,
      `biomealign`, `biomeorient.py`, `biomewaypoints.py`; `decalfit.csproj` resolves from either location).

*Items 47–50 were brought over from the workshop's research plan (`format-docs/00-project-plan.md`) on
2026-10-18 and renumbered: there they are 45, 46, 47 and an unnumbered entry, and 45/46 collide with items 45/46
above. Text unchanged apart from the number.*
- [x] 47. **Part animation semantics — `21-part-animation.md` draft 1.** Builds on `02` §8.10's container decode.
      Curve word 0 is the target kind (0 transform / 1 material / 2 component): **13,098/13,098** curves, no
      property string under two kinds. Words 1–2 are `8, 8` on all 13,098 (`[H]` meaning). Clip block = 6
      floats (`[P]` bounds) + a mode word, `2` only on the 3 loop-named clips (`[P]` wrap mode). Config→clip
      references resolve **159/191**, all 32 misses classified: 16 crew parts with no `.mu`, 5 deprecated
      dangling paths, **9 genuinely missing clips** and 2 name mismatches, so a loader must tolerate a missing
      clip. Transform-name keys resolve **172/172**. New model-resolution fallback: `mesh =` names a missing
      file on 14 parts, each with exactly one `.mu` in its directory (`[P]`). Solar panels: deployable ⇔
      `animationName` on **11/11**. The deploy clip animates `pivotName` on 9/9 antennas and radiators.
      `deployedPosition` matches clip direction on 8/8. Stored pose is the first key on 59 clips and the last
      on 11 (all three larger gears), so parts must be posed from clip + state, never from the stored pose.
      Open: the tracking pivot of the 9 deployable panels (no `pivotName`). New tools: `analysis-tools/animcensus`,
      `animcfgbind.py`, `animtrfcheck.py`, `animrestpose.py`.
- [x] 48. **Air intake data — `24-air-intake-data.md` draft 1.** Whole-install census (753 `.cfg`, 220 `.craft`,
      75 `.sfs`, 234 `.loadmeta`): **0 parse anomalies**, all 794 occurrences of `ntake` classified, 0 unexplained.
      **12 of 489 live parts** carry `ModuleResourceIntake` (0 of 76 deprecated), one module each, keys
      `name resourceName checkForOxygen area intakeSpeed intakeTransformName [occludeNode]` in two orders. `machCurve`
      on **11/12**: 50/50 keyframes four-field, `time` strictly ascending and `value(1) = 1` on **11/11**, three
      distinct shapes (5 / 5 / 1 parts), interior tangents authored (11 of 28 outside the two adjacent secants, so
      not re-inferable). A transform named exactly `Intake` is present in **12/12** referenced models (byte-pattern
      search, `[P]`; one via the `21` §2.3 fallback). One `IntakeAir` definition; every intake part stores it
      (12/12, full). 7 engine modules on 6 parts burn it (`ignoreForIsp = True` 7/7); 2 rotor servos draw it by
      `rate`. Saved state: 134 `.craft` + 4 `.sfs` modules with an identical key sequence (138/138), closure
      **82/82** intake-part instances carry the module and 0 stray ones on resolvable parts; flight saves hold the
      store empty (4/4). **Open (`24` §7):** the supply law and the units of `area`/`intakeSpeed` — the data cannot
      give one scale for both the rotors (`rate` 0.5, 0.6) and the jets; the Mach-curve axes and out-of-range value;
      oxygen gating (no oxygen field in `15`/`16`). Side finding for `01` §2.1: 14 of 220 `.craft` files are not valid
      UTF-8. New tool: `analysis-tools/intakedatacensus.py` (output committed beside it). Doc number 24 chosen
      after checking both trees and every branch of the product repo (22, 23 exist only there).
- [x] 49. **Stored pressure curve found — `16-atmosphere-data.md` draft 3 (§5.5).** Each `CelestialBody` block
      holds eight `AnimationCurve`s, not two. A structural oracle (`N`, `+4+28N` landing on `(2,2,4)`, every key
      weights `1/3`) run over each body's whole custom data finds **8 curves on 6 of 17 bodies** (the five of §2.1
      plus `Sun`; the other 11 show 6 empty ones) at identical relative offsets. The eighth is a pressure
      profile: strictly increasing time, non-increasing value, 0…`atmosphereDepth`, last value 0 on **6/6**;
      `value[0]` equals the scalar sea-level pressure on **5/6** (`Jool` is 10/3 ×, §6 Q7, unexplained).
      `Kerbin` 21 keys 101.325 → 0 kPa. **It is not derived from the body's own gravity:** against the stored
      keys the barometric integral of curve 1 is within 5 % on **1/5** bodies (`Laythe`, 3.3 %), an isothermal fit
      on 0/5; `Kerbin`'s keys imply g ≈ 12.2 m/s² (surface 9.81), matching an Earth reference atmosphere with
      altitudes × 0.808 to 3.3 % worst (`[P]`). **Corrections in place:** §3.2's "roughly a quarter of real
      heights" is 0.80–0.81; §6 Q4's "nothing past curve 2 examined / may not need storing" overturned and the
      reason recorded; §6 Q6 (`Sun` populates curves 1 and 8). Curves 3 and 6 (altitude-keyed 1→1.2 on `Kerbin`)
      and the 16-/64-byte gaps are undecoded. Q-16-pressure-model reframed to a three-reading confirmation.
      New: `assetprobe curvescan`, `analysis-tools/atmopressurefit.py` (outputs committed beside them).
      Follow-up (same day): `analysis-tools/pressureprobe/` — a flight-scene plugin for the reference install that
      logs the flight pressure readout every 250 m and, on Alt+F10, sweeps the body's pressure function, plus
      `pressureprobe-compare.py` to check either against the stored curve. Compiled against the install's public
      assemblies (0 errors); the comparison script was exercised on synthetic data (a recording drawn from the
      curve reads 0.001 % error, an isothermal imposter is flagged). **Not yet run in the game.**
      Run-time check (same day, owner-run in the decompiled reconstruction, reconstruction-sourced): `OBS-2026-10-10-pressure-curve-reconstruction.md` — the game's pressure function returns the stored curve on **5/5** bodies (worst 0.0013 / 0.0011 / 0.0324 / 0.46 / 0.62 %, the last two only in the final 1,000 m, ≤ 2.1e-8 kPa). `[P]` ceiling; shipped-game check outstanding.
- [x] 50. **Compiled shaders located, layout specified, runtime load route demonstrated** (`27`, new). **243** Shader
      objects in 7 player files cover all **27** model-vocabulary names. The Shader type tree is matched by layout hash
      `ED2A06CE…` from the one bundle built with the player's engine version, and it consumes **243/243** exactly; the
      wrong-version tree consumes **0/243** (falsification run). The type-tree reader/writer round-trips **59,325/59,325**
      bundle objects byte-identically. A synthetic bundle built at runtime from the user's install loads in the target
      engine with **243 loaded / 240 supported**, the 3 explained (`27` §6.1). Real stock parts render correctly
      (`27` §6.3). The core bundle's 19 shaders load as shipped but are an **older revision** without
      `_UnderwaterFogFactor` (`27` §2.2). Opaque-blob rule and provenance table: `27` §7. Using it is an owner
      decision, recorded there and not taken. Corrections made in place in `08` §1.1 (2019 bundles *do* load in a
      modern engine) and `08` §1.3 (data blocks are LZMA). Tool: `analysis-tools/shaderprobe`.
- [x] 51. **Placed surface objects: the island airfield, the anomalies and the other launch sites** (`17` §13, new; plan 346, 2026-10-18). **55** placed records on **15** bodies in `sharedassets9.assets` (45 + 10 of the two component families), **55 of 55** extract with the facility extractor; the static-object record's fields past the vector are located (a placed-by-vector flag that is 0 on exactly the **8** Mun objects with a body-sized `Transform`, which closes §3.1's three residuals; an initial up (0, 1, 0) on **45/45**; a heading angle). Heading rule: the space centre's stored -15 degrees comes out **0.4** degrees from north (the opposite sign 30.8), the island strip within **0.4** degrees of east-west by its marker and **4.3** by its deck mesh, **8/8** Transform-placed objects stand on the radial; ground height agrees with the sampler within 10 % on **8/8** Mun objects, and the island spawn marker computed through the rule lands **0.2 m** from the reference reading of the original's spawn point (not fitted to it). A runway marker's +x axis is the take-off heading (**2/2** space-centre markers); `ZZZZZZZship_spawn` is **0.1 m** from the second centre's pad (closes §7.4, §10 items 7 and 11). Not decoded: the decal height rules, the geodetic records' heading, the expansion's bundle sites (`17` §13.9). Tool: `analysis-tools/placedscan`.
- [x] 52. **Procedural terrain modifiers and the rotation period decoded** (`14` §7.23, `15` §11; plan 347). The five
      solid bodies with no height map (ids 4, 7, 9, 15, 16; 5 of 15) carry their relief as procedural modifiers under the
      terrain root: **27 of 27** noise components under the 18 roots read at exact byte consumption (19 rolling terms of 64
      bytes, 8 octave terms of 60), one 36-byte offset (-700 m on id 16), one 700-byte planet term on id 7 (seed, 5,000 m,
      four altitude bands). Parameters (seed, amplitude, octaves, persistence, frequency, lacunarity, order) are `[C]`;
      the **noise function is not in the data** (`[H]`: this project's value noise). One convention is checked: the home
      body's own rolling term (485 m) maps to mean 243.9 m / sd 53.8 m against the recorded 241.6 / 52.9 (`[P]`). The
      same pass found the **rotation period stored in all 17 `CelestialBody` objects** (plan 341 had found none): 13 plausible
      periods (home 21,600 s equals the project's value), 4 of 17 hold a 100 s placeholder. Tools: `assetprobe procmods`
      (`census`, `bodylist`, `table`, `cbdoubles`, `goscripts`).
      *Plan 666:* a bool at rotation+100 (`15` §11.2a) is set in **7 of 17** objects: the four `100` bodies plus ids
      12, 15, 16, which store real-looking periods. Position and values `[C]` (all 17 objects, every word compared); meaning
      "turns once per orbit, stored period ignored" `[P]`: the wiki's body pages agree for 17 of 17 (7 flagged turn once per orbit,
      10 unflagged turn at the stored value; `15` §11.2b); `[C]` awaits a shipped-game reading (Q-15-11). The home body stores
      its solar day (21,600 s → sidereal 21,549.425 s), marked by the bool at rotation+24 (`[H]`). Tool: `assetprobe procmods cbspin`.
      *Plan 667 (the fix):* `BodyRotationReader.ReadRotations` reads both flags; `StockBodyConfigGenerator.ResolveRotationPeriod` turns
      the 7 flagged bodies once per orbit (ids 12, 15, 16 were 2.5x, 42x, 61x too fast) and derives the home sidereal day
      (21,549.425 s, test within 1e-3; was 21,600 s). Tests over all 17 bodies on the install.
- [x] 53. **Level flats, grass at the space centre, quieter shader craters, aligned globe colour map** (plan 349). The small
      moon's stored lowest band (0.001 of the amplitude) is the clamp of a level floor: median deviation 0.0000 m over a 300 m disc
      on 12,460 of 61,560 grid points, flats level to 12 km, mesh and contact gap 0.0002 m. The biome map calls the space centre
      "Shores" (sand); a site override makes it grass within 4 km (pad texel grass 0.13 to 0.81). Shader craters: occupancy 0.03 to 0.18
      (was 0.55), cubed size weighting, 0.6 strength, faded by pixel footprint. The home globe's colour map agreed with the sampler
      0.3995 and now 0.985 (equal to the terrain chunks' own mapping) after `u' = 0.5 - u`, `v' = 1 - v`. Debug window from the pause menu closes the menu.
- [x] 54. **Flags: the agency flag, the craft flag, flag decals, the planted flag and the pole** (`31`, new; plan 350, 2026-10-18). A flag is a url relative to `GameData` without extension (`Squad/Flags/default`): the save's `GAME` header `flag` (**75 of 75** saves), the craft's `missionFlag` (**202 of 220** crafts carry the key, **198** non-empty, **183 of 198** resolve in this install; the other 15 name expansion folders that are not installed and one flag kept under `FlagsAgency`), a saved part's `flag`, a planted flag's `FlagSite` plaque (**98 of 98** empty). **27 of 27** images in `Squad/Flags` are 512 x 256. The `FlagDecal` module is in **36** config files (**31** parts in the catalogue, **26** with a model file); its `textureQuadName` is a mesh object of the model on **25 of 27** quads, and the two engines that name `FlagTransform` have no such object. `flagDisplayed` is in **132** crafts (**202** True, **12** False modules), `isMirrored` in **59**. Godot head: flag picker, new game and hub choice, editor flag button and part-window decal switches, decals in editor and flight, planted flag with plaque sign, the pole's cloth. Tests: `Flag*350Tests`.
- [x] 55. **Placed-scenery materials by shader, and the steep-terrain darkening** (`17` §13.11, new; plan 354, 2026-10-18). The island's red square on the tower is a `MaskedTexture` flare quad drawn as a solid (**9 flares** over the island and the four mobile pads); its structures' decal was drawn additively; **12 of 439** material entries disagreed with their shader's own blend state (read through the type tree: `placedscan shaderstates`), now **0**; **142 of 439** had texture tiling dropped, now applied; **0 of 752** texture slots fail to resolve. The island deck is one `Diffuse Multiply` submesh (a lit solid, not a product; a true multiply turned it black) and the placed object holds **no runway markings**. Shared rule `data/Scene/SceneryMaterialRules`, pinned by `SurfaceMaterials354Tests`. Terrain: family shares that did not sum to 1 on slopes of 38 degrees or more, the detail factor clamping to black, a 0.1 noise floor; pixels under luminance 30 on a steep hill at 40 m **2.25 % to 0.08 %**.
- [ ] 56. **Career mode roadmap** (`docs/plans/career/`, planning only): 13 ordered steps: modes and difficulty, funds, facility upgrades, science (definitions, collection, archive), tech tree, reputation, contracts (engine, Mission Control UI), crew, strategies, career UI. Data sources and observation needs listed per step.
- [x] 57. **Communication network roadmap** (`docs/plans/commnet/`): 8 steps: antenna data, ground stations, link graph, occlusion, control states, science transmission, map overlay, difficulty and career interplay. Formulas the install does not hold are marked [VERIFY]. All eight are built (plans 425, 428 and 429, items 85, 86 and 90); the DSN powers and the network defaults were filled from the wiki by plan 444 (item 92; it was off by default until then).
- [x] 58. **Editor fixes: attach on flat parts, ghost picking, mirror twins, outline, centre of lift, previews, texture replacements** (`03` section 3.1.1, plan 353, 2026-10-19). A `MODEL` block's `texture = name, path` lines replace the model's texture of that name: **12** blocks, **19** lines, **19 of 19** resolve, **9** lines on **5** parts replaced a 16 x 16 or 8 x 8 placeholder beside the model (HECS2 `hecsDiffuse` 496 bytes against 349,680). Surface attach: the meridian snap only on a round hull, edge normals turned into a plate's plane, plates rolled flush, the node-relative mesh centre (a fuselage on a fuselage 1.25 m off the axis for a 0.625 m hull, it was 0); the stack snap judged on screen over every part; parked parts pickable; mirror twins reflect the frame and keep forward (wheels, gear and legs never negate their vertical), a part on one of a mirror pair is reflected onto the other (heights 0.094 and 0.094, they were 0.094 and -0.094); selection outline; a CoL marker from the shared lift model; cockpit previews nose forward. Checks: `-harness editor-fixes` (reproduced before, passes after), tests `EditorFixes353Tests`, `PartTextureMap353Tests`.
- [x] 59. **Plane handling: trim, damping and weathervane** (`09` aero and stability-assist paragraphs, plan 355, 2026-10-19). Stock `Aeris 4A`, 300 m/s at 5.8 km: centre of mass 3.82 m behind the canards (picture 3.7 to 3.9), centre of lift 0.87 m behind the centre of mass at AoA 0 (picture 0.84), whole-craft lift within 1.085 to 0.984 of `OBS-2026-10-11` (4 of 4 points): geometry and lift were not the cause. Causes and fixes: assist's proportional hold left a steady error under the aerodynamic moment (stick centred: descent -39 to -54 m/s at 100 / 50 / 10 % fuel, now -0.3..0.0 / 0.7..0.9 / 2.8..3.7 m/s over 60 s) so a trim integrator on aerodynamic-surface axes; an inertial hold drifting with the horizon; the hold's capacity ignoring the surfaces; the actuator read as 25 to 40 degrees per second (`[H]`, now a 1/s lerp: nose past the release attitude after a full pull 12.6 to 2.5 degrees); yaw held against the flow (sideslip stuck at -1.7 degrees after 10 s, now 0 by 4.5 s) so a yaw damper where there is a rudder; parts met the vessel's velocity, not `v + omega x r` (damping ratio 0.21 to 0.26). Open: assist off the nose settles at AoA -1.2 degrees (level needs 4.1) and rings. Tests: `PlaneHandling355Tests` (12), `AssistTrim355Tests` (9), `LocalFlow355Tests` (7).
- [x] 60. **Continuous jet exhaust: heat shimmer and vapour trail** (plan 361, 2026-10-19). A jet (air-breathing engine, not the dual-mode engine's closed cycle) drew nothing continuous after plan 357; now every nozzle of a jet shows a faint shimmer cone and a camera-facing ribbon trail at any throttle above 0.5 %, whose opacity (0.08 to 0.24), width, lifetime (2.2 to 4.5 s) and the shimmer's length follow throttle and airspeed, with a contrail (whiter, wider, up to 9 s) from 8 km. Shared rule `sim/Presentation/JetTrailRules`, Godot `JetTrailNodes`. **12 of 12** harness scenes (Juno, Wheesley; 10, 40, 100 %; 1.5 km and 11 km) draw a trail of 28 to 180 points; cost 0.40 ms CPU for five nozzles, no measurable GPU change at 77 % render scale. Tests: `JetTrail361Tests` (9).
- [x] 61. **RCS gas jets and attitude resource use** (plan 370, 2026-10-19). RCS thrusters draw a soft whitish cone (bright at the nozzle, fading with length, long and strong by the nozzle's thrust fraction, sun-lit) instead of the cyan streak, the EVA pack through the same node. A craft turned by its reaction wheels on rails drew no charge (the draw read a flight session that is null on rails and the rails electrical step passed no wheel demand): 0 EC before, 0.825 EC in a second now; the physics path and the zero-charge no-torque case were already right (7 tests, `AttitudeEc370Tests`).
- [x] 62. **Part lights: lamps, gear lights, cabin glow and an active-light limit** (plan 373, 2026-10-19). The Lights button and U switched the state and nothing lit: the eight of fourteen lamp models whose stored light intensity is 0 (their lit value is the final key of the clip's `m_Intensity` curve) threw no light, a lamp's flare quad was drawn always and took the hover highlight, and the 30 cockpit, pod and docking-port light colour changers (`ModuleColorChanger`, `_EmissiveColor`, 0.8 a second, no EC) had no switch. Now every light part fades up and down at its config speed (`ModuleLightSpec`: 2.5 a second; `ColorChangerSpec`), throws the model's spot or point light at the lit energy, lights its lens (the clip's `_EmissiveColor`, or the light colour on the lens) and flare, and a cabin light drives its emissive surfaces along its curves; EC is the config rate (the two stock ground lights state none, so they cost nothing and could not be switched before), and an empty pool puts the lamps out and leaves the cabin lights. Flares are drawn only while lit; flare and diffuser are never highlighted or picked. New graphics setting **Maximum active lights** (4 to 64; Low 8, Medium 16, High 32): `ActiveLightSelector` keeps the best lit lamps by brightness over distance as real lights, with a keep factor of 1.3 so they do not flicker; the rest keep their glow. 48 lamps at night: GPU 9.2 ms with all real, 7.7 at 32, 6.6 at 16, 5.9 at 8 (4.8 with the lights off). Tests `Lights373Tests` (20), `MaxLights373Tests`. `docs/plans/373-lights.md`.
- [x] 63. **Action groups** (plan 375, 2026-10-19). A part action carries a set of the original's 17 groups (`actionGroup = Brakes, Abort, Custom06` in `MODULE`/`ACTIONS` nodes, a flag list in enum order): **1,407 of 24,855** action nodes of the install's 220 crafts are assigned (174 crafts), 21 distinct values all print back identically, `Stage`, `RCS` and `SAS` are never assigned, **7,116 of 7,116** symmetric pairs agree. Reading and writing a craft's assignments is exact on **220 of 220** crafts (0 unknown tokens), and **147 of 147** crafts the editor loads. New light, leg, wheel-brake and airbrake parts carry Light, Gear, Brakes, Brakes by default. The editor has an Action Groups mode (symmetry sets assigned together, Stage not listed), flight keys 1 to 0 and Backspace trigger Custom 01 to 10 and Abort, G, U, R, T, B and the HUD buttons press the same groups, the vessel record keeps the assignments and the original's `ACTIONGROUPS` node through save, split, dock and resume. No HUD chips or abort button (owner). Open: per-wheel braking. `data/Settings/InputActionCatalog`, `sim/Craft/Action*.cs`, `sim/Presentation/DemoFreePlaySession.ActionGroups.cs`, `godot/Scripts/Ui/EditorActionGroupsPanel.cs`.
- [x] 64. **Aerospike plume, booster flame and smoke, one plume per active bell** (plan 377, 2026-10-19). The toroidal engine's flame was 0.155 m wide (the spike read as a bell; its ring is 0.594 m) and drew the rocket look; it is now a ring plume at the ring width that necks in to a waist about one diameter behind the spike and runs on as a long column, waist and column wider in thin air (`sim/Presentation/AerospikeRules`). Boosters: flame intensity 0.5 to 1.8, near-white; smoke 40 to 80 puffs per second, 14 to 22 s, growth 4.5x. Plumes come only from the active variant's thrust transforms and one per bell: Poodle 3 to 2 (double) and 1 (single), Wheesley and Goliath 2 to 1 (coincident transforms); Terrier, Skipper, Mainsail, Swivel stay 1. Tests: `Aerospike377Tests`.
- [x] 65. **VAB and SPH key lights with shadows** (plan 383, 2026-10-19). The interiors were lit (plan 318) but flat: ambient 0.75 filled every shadow, the authored lamps hang straight above the craft, and no light cast. Two key spots with no distance falloff now cast: an oblique one (50 degrees up, on the bearing of the strongest ceiling lamp) and that lamp; Low one hard shadow, Medium and High two soft (Off is treated as Low), the shared table's map sizes capped at 2048, the viewport's positional atlas set on entering the editor and restored on leaving; ambient 0.32. The craft's lit-to-shaded contrast went 0.32 to 0.40 to 0.43 (VAB); the shadows cost 0.4 ms GPU (Medium) and 1.4 ms (High) in the VAB. `data/Scene/EditorLightRules`, `godot/Scripts/Editor/EditorInterior.cs`, harness `editor-light`.
- [x] 66. **Plume widths and gimbal, smooth node drag, per-stage burn bands, map End focus** (plan 385, 2026-10-19). The bell exit is the rim (the last tenth of the depth below the thrust transform), not the widest vertex, which was an engine mounting flange: Swivel 0.473 to 0.319 m, Reliant 0.473 to 0.415 (v2 0.496 to 0.389), Spark 0.160 to 0.117, Ion, OMS and the first radial engine slightly; every other engine unchanged (census of 76 engine rows and 64 variant rows). The exhaust leaves along the nozzle's own turn: 36 of 44 gimbal nozzles swing at a 0.1 rad command, before 0 of 36 plumes did, after all within 0.00 degrees (the second to fourth nozzles of the RAPIER, Twin-boar and Mammoth are not posed: known-bugs). A node drag rebuilds the planned orbit as often as the preset's per-frame budget allows (Low 2, Medium 3, High 5 ms; `OrbitLines.MinRebuildIntervalSeconds`), at 48 samples a segment, full quality on release, the node's handle on the path it starts from: 14 to 83 rebuilds in a 90-frame drag, 95th percentile 14.6 to 13.1 ms. `FlightStageAnalysis.BurnStageShares` splits a burn over the stages from each row's own mass, flow and exhaust velocity; the burn readout's strip and the navball's timer arc show each stage in its own colour and re-split on staging. End refocuses the active craft in the map and the tracking station. Tests: `Plan385Tests`.
- [x] 67. **Large craft: 600 parts at 8 fps made to scale** (plan 391, 2026-10-20). The owner's 600-part CPU benchmark craft ran 8 fps on the pad and 4 in flight (desktop). Profile (new `FrameProfiler`, `PERIAPSIS_FRAME_PROF`): the HUD stage stack and stage analysis 37 ms, eight launch clamps unfolded every frame 21, per-part aero 14.5, the space centre's collision bounds walked every frame 10, and the sim and head compiled unoptimised in Debug (24 to 6 ms on its own). Cached per part list: the feed graph, the descendants, the stage stack; the aero sample in fixed parallel chunks for 128+ parts (same bits every run, bit-identical below); the stage analysis refreshed on a worker thread in the player's game; writes only on change (clamps, part transforms, gimbals, HUD texts, button looks); part nodes handed over by id across a staging (9.4 s of rebuilds in a 30 s launch became 2.3 s, the first build). Laptop, Low, 1280x720: the craft's pad 122 to 24-31 ms wall (8 to 32-42 fps), its 15-stage launch 143 to 23-30 ms; per 100 parts 26 to 1.6 ms of script; Kerbal X launch (3896.5029 m) and ascent (84134.7908 m) identical to every digit. Not done: the 100-200 ms stage press, debris, 9,400 nodes. Tests: `LargeCraft391Tests`.
- [x] 71. **Large craft, part two: the stage press, JIT, debris, allocation** (plan 401, 2026-10-20). The 600-part benchmark craft's first stage press was 530 to 680 ms (400 to 500 of it a sound decode on the main thread) and the later ones 60 to 115; now 60 to 75 and under 50. Found with a hitch log (`PERIAPSIS_HITCH_MS`, `profileHitches`): the split's four partitions searched every piece's parts for every record, each engine and chute of a stage copied the activated set and rebuilt the thruster, a layout change moved 1,050 part nodes through a stash, a live-mass refresh (every few frames of a burn) made a new part list and so rebuilt the feed graph, the stage stack rebuilt every card, rarely-called heavy code ran as tier-0, the first JIT of everything. Fixed with per-list caches and `PartListLineage`, linear partitions, one activation, the stash in place, `AggressiveOptimization` on the heavy methods, a background JIT warm-up of the sim, data layer and head and the generics their bodies call (about 71,000 methods, 4.5 to 5.5 s), sound clips decoded on a worker, kept stage cards and tiles, staggered clamp redos, per-definition capture masks and collapsed static part templates (464 nodes), a root-write tolerance. Laptop, Low, 1280x720: pad 17.4 to 16.8 ms wall (60 fps), launch 22 to 27 to 19.5 to 21 ms (48 to 51 fps), allocation 1,970 to 668 KiB a frame idle and 3,686 to 1,714 in flight, `pw.nearby` 2.3 to 0.87 ms; Kerbal X launch (3896.5029 m), ascent (84134.7908 m) and the CPU Test 600 launch (2587.3252 m) identical to every digit. Not done: merging per-part meshes (about 60 % of the parts keep their trees), the first press's last 10 to 25 ms, the first build's 1.4 to 1.9 s, the desktop measurement. Tests: `LargeCraft401Tests`.
- [x] 67. **Electric charge, part two: constant draws in the part window, core heat, step allocation** (`25` section 10, plan 394, 2026-10-19). A probe core, SAS, active radiator, lit lamp, RTG and engine alternator list what they draw or make in EC/s (stock probe numbers from the configs; lines sum to the pool's measured net rate, +0.08 EC/s on the fixture). Drills and ore processors have a core: it warms toward `CoreTempGoal` (500 K drills, 1000 K processors) with a 20 s constant `[H]`, the install's `ThermalEfficiency` curve scales what they make and not what they take (a cold drill digs under a quarter of 0.024 ore/s in its first second, 0.024 after 100 s), and above `CoreShutdownTemp` they stop; **10 of 10** modules carry a curve (maximum 1), **4 of 4** parts a core. The electrical step allocates 2,304 bytes for 40 EC tanks (one list copy and the inventory), a second copy fewer than before. Left in the backlog: the lab (no science in the sim) and a seeded abundance field. Tests: `ElectricChargePartTwo394Tests` (12), `CoreHeat394DataTests`.
  - *2026-10-27:* core-heat census added as `25` §12: **5 of 358** parts carry `ModuleCoreHeat` (14 keys each, `PassiveEnergy` on `rtg` only), **6** radiator parts, **14 of 16** converter/harvester modules generate heat; display units K/kW from `en-us`; **39** saved core blocks in 295 files, all `rtg`, **0 of 75** saves hold a drill or processor core. Time constants and the core heat capacity are not in the data; reading queued as `observations/QUEUE.md` Q-25-coreheat.
- [x] 68. **Animated facilities: the flags wave, the island beacon blinks** (`17` section 8.5, plan 398, 2026-10-19). The buildings' only animation is eight flag poles (clip `animation_2` 18.79 s or `Take 001` 18.75 s or 0.96 s, looping, 20 bone paths each: **480 of 480** curve paths bind, **128 of 128** skin bones are in the owner's subtree, 12 of 12 flag and rope meshes under one) and the island's beacon (`KSC_Blink_Cycle`, the alpha of its colour, 7 s); **56 of 56** `Animator` components have no controller and drive nothing. The rest hierarchy is a posed snapshot, not the bind pose (worst element 62.7 over 128 bones), so the clip poses the cloth. `FacilityAnimator` plays the clips with the figure's player and re-skins with `SkinNodes`; harness `facility-animation` checks stored keys, the cloth's travel and edge ratios, the seam and the cost. Tests: `FacilityAnimation398Tests` (7).
- [x] 69. **Sound, part B: the Vorbis clips decode, other vessels, RCS, parachutes, music** (`08` section 2.2.9, plan 399, 2026-10-20). The 73 embedded Vorbis banks had no setup headers in them; the bank names its header by a CRC-32 and the install's player library holds a table of 191 setup records (31 whole, 160 rebuilt from a codebook part plus a k-byte patch), all 191 verified by CRC-32 and all 22 ids the banks name found. **71 of 71 embedded Vorbis clips decode** to their banks' lengths (NVorbis, MIT, behind an in-memory Ogg stream); the loose `.ogg` too; the plan 315 stand-ins are gone. Other vessels' engines and chutes are heard by distance (`DistanceGain`), RCS plays its `running` group, parachute openings and a crash play once, the hub and editor have music under a new Music volume. `sound` held remote loops to the rule within 1.5e-8 over 600 checks; Data 1279 and Sim 3518 tests pass. What is left: the backlog stub `sound-part-b` (other vessels' burn state, crew, docking, ambience, doppler).
- [x] 70. **Old-format part materials resolve to the install's shaders** (`02` §7.2.2, plan 400, 2026-10-20). Each of the 14 old shader indices now names its shader (`data/Model/OldFormatShaders`): **371 of 371** old-format materials (902 of 902 properties, 260 of 702 models, 202 of 528 part configs) name only properties the shader's own sheet declares, which refuted two first-draft names (index 15 `_InvFade`, 13 `_Color`); `navSphere2` (2), `Nacelles` (6), `CamSat` (7) and `ProgradeVector` (12) match their named twins to the third decimal. Index 11 was decoded one word off (specular colour grey 6 of 6, was 3 of 6). Family comes from the name for both forms (18 materials, index 12, Unlit to Transparent); the Godot head draws specular colour and shininess as roughness (164 of 371 old materials, and the same named shaders). Tests: `OldFormatShaders400Tests`.
- [x] 71. **Science experiments, data, transmit and recover** (`33` sections 9 to 13, plan 405, career step 05, 2026-10-20). Experiments run from a part window or an action group (the install's own `DeployAction` / `ResetAction` ids), each result is held in its module (`WorldVessel.ScienceStates`, saved as `PERIAPSIS_SCIENCE`) and shown in a dialog (title, the install's result text for the subject, `baseValue x dataScale` Mits, value estimate `[P]`, Keep / Transmit / Reset / Discard / Lab / Take data). Census over `Squad/Parts` (358): 25 containers (21 `evaOnlyStorage`), 36 antennas (25 internal, 6 relay, 5 direct), 1 lab, 36 experiment modules (0 use staging, 24 state usage masks `[H]`). Transmitting is packet by packet through the best antenna at its packet charge, scaled by `xmitDataScalar`; a vessel recovered hands every result to the ledger once; a person takes, stores and carries data and boarding puts it in the craft. A small `[P]` lab works data at `dataProcessingMultiplier x (1 + scientistBonus x scientists) / researchTime`. Events go to `IScienceLedger` (stub; step 06) and `IScienceLink` is the comm network's hook. Found on the way: the part catalogue sorted `Squad\` after `SquadExpansion` on Windows, so the person had the expansion fragment's single module (fixed by ordering with `/`). Tests: `Science405Tests` (Data 3, Sim 19), `Science405LabTests` (3); harness `science` (pad and eva scripts).
- [x] 72. **Science points, diminishing returns and the archive** (`33` section 14, plan 406, career step 06, 2026-10-20). The real ledger replaces the stub (the stub stays as its event log): a subject's cap is `scienceCap x multiplier`, a datum yields `multiplier x Mits / dataScale` times the way home (recovery slot, or `xmitDataScalar` plus lab boost) times `1 - earned / cap`, never past the cap; the combination is the step doc's wording `[P]`, every input is from the install. Data finding: six experiments (crew and EVA reports, thermometer, barometer, magnetometer, EVA science) have `baseValue == scienceCap`, so one full result fills the subject; the goo (10 of 13), surface sample (30 of 40) and seismic scan (20 of 22) diminish. Science and career games keep a balance, sandbox earns and shows nothing; the balance and each subject's progress save in `science.cfg` and as `PERIAPSIS_SCIENCE_LEDGER` in every save point, and a revert puts the launch values back `[H]`. The research building opens the archive (body, situation, biome, experiment; collected and remaining; four filters), the flight's status panel shows the balance, the science dialog values a result by what the ledger would bank now. Tests: `Science406Tests` (22); harness `science -science-script archive` and the hub step.
- [x] 73. **The tech tree and part research** (`34`, plan 407, career step 07, 2026-10-20). `TechTree.cfg` is read (63 nodes, 81 links, one root, 39 `anyToUnlock`, depth 8; every one of the 505 parts that name a node resolves, 2 are `Unresearcheable`, 9 name none; the two nodes that unlock no part are exactly the two marked `hideEmpty` and are not shown) and `PartDefinition` carries `TechRequired`, `Cost`, `EntryCost`. `TechState`, `TechRules` and the one `PartAvailability` predicate (sandbox all; science and career the researched nodes; the career entry-cost hook empty) live in `sim/Career`; research spends exactly the cost from the ledger and from its launch mark. The research building opens `TechTreeWindow` (the node graph at the file's positions with the install's icons, details, parts with pictures, Research); the editor grid lists the 22 parts of a new game, a toggle greys the rest with a lock, a craft with locked parts is flagged and refused at Launch and in the picker; `tech.cfg` and a save-point node keep the research. Harness `tech` at 1600x900 and 1280x720; `Tech407Tests` and `TechTree407Tests`.
- [x] 74. **Robotics roadmap** (`docs/plans/robotics/`, 2026-10-20). **Steps 1 to 4 done in plan 432 (the kinematic milestone, `docs/39`):** the reader reads 21 of 21 servo, rotor and rotor-engine parts and the controller with 0 unknown keys (it found `modelInitialAngle`, `servoCoMOffset`, `useMultipleDragCubes`, `slaveTransformNames` and that the rotor engines have no auto-shift rule), joint geometry from the 21 models, settings saved in the craft and the flight save with every unknown field kept, the part window's sliders and toggles, the draft posed at the target, a preview and sweep, and hinges, pistons and rotation servos that move in flight at their speed (13 posable parts, the carried parts' poses, mass, drag cube and the head's nodes follow, charge drawn, lock, motor and power cut hold); harness `editor-robotics`. **Steps 5 and 6 done in plans 449 and 458 (joint dynamics; rotors, rotor engines and blades). Step 7 done in plan 459 (2026-10-21, `docs/39` 5d):** the KAL controller reads the install's own saved form (5 of the 220 crafts hold a KAL: 8 modules, 24 axes, 76 tracks counting mirrors, all read with every part found and written back to the bit), the 12 action ids, Hermite key frames, once, repeat and ping-pong playback with pause, stop and seek, EC use, a track per field of servos, rotors and blades (a blade's deploy angle is the carrying rotor's pitch), the KAL window (timeline, key frame editor, playback bar) in the editor and in flight, harness `kal` at two resolutions; the 5 stock crafts played through (the last key values of all 76 tracks stand in the rotors and blades). **Step 8 done in plan 469 (2026-10-21):** the budgets measured on the install's 6 robotics crafts and on the 600-part benchmark craft with a chain of 20 hinges (20 servos at rest: the robotics code costs 0.037 to 0.07 ms a step against 0.05, and a step rewrites nothing; one hinge moving: 0.17 to 0.36 ms against 0.5; a KAL 0.01 to 0.02 ms; saving 20 servo records adds 3 KiB to a 319 KiB flight save); a joint that only creeps under its load no longer poses the whole craft again (189 of 1,200 steps re-posed with 20 hinges at rest, now 8, all in the first 8; the idle allocation 919 against 365 KiB a step, now 360); two runs of a moving hinge on 607 parts equal to the bit; the matrix of the step doc filled in with results; Kerbal X launch 3896.5029 m, CPU Test 600 launch 2587.3252 m and the ascent (84180.3885 m on `origin/main`, equal to its baseline) identical, harness `editor-robotics` and `kal` (38 of 38 steps at 1280x720 and 1920x1080) pass. **Open, in `known-bugs.md`:** a moving servo rebuilds every pose-reading cache (+4 to +5 ms a step on 600 parts after plan 468), and 192 rotor blades cost 13 to 24 ms a step against 1 ms. Original entry: planning only. Eight steps for the install's 21 servo, rotor and rotor-engine parts, the KAL controller and 9 blades: data reader, save format, editor, kinematic servos, reduced-coordinate dynamics, rotors and propellers, KAL timelines, performance. Recommendation: keep the vessel one rigid body, pose servos kinematically first, then add per-joint coordinates with internal torques; no maximal-coordinate multibody engine. Behaviours the files do not state are `[H]` with seven owner observations listed. No stock craft uses a robotic part (0 of 220). **Plan 476 (2026-10-21):** a moving hinge on the 600-part craft allocates 830 KiB a step instead of 987 (365 at rest): the re-posed list shares the blocks no servo touched (13 KiB against 180), the centre of mass and inertia are block sums held per list and derived for the moved blocks (`pw.com-inertia` 0.13 ms to 0.001 at rest), the ground clearance reads exact terms only for the parts that can still be lowest; Kerbal X launch 3896.5029 m and the CPU Test 600 launch 2587.3252 m identical, sim 4,606 and data 1,397 tests pass.
- [x] 75. **Crew experience, levels, hiring and what a level opens** (`35`, plan 408, career step 11, 2026-10-20). The install holds the four trait effect lists (`Traits.cfg`), the saves' flight and career log format (`extraXP`, `CAREER_LOG`, `FLIGHT_LOG`; 11 event names over 3 saves) and 16 of 516 parts with `ModuleSAS` (`SASServiceLevel` 0 on 5, 1 on 2, 2 on 3, 3 on 6), but **no experience table**; the rules (base points per achievement, the home body's fixed values, the body multiplier, once per body, thresholds 0, 2, 8, 16, 32, 64, credited on recovery) are an owner-approved wiki summary, `[P]`, cited per value. Plan 404's slot-6-or-7 question is closed: the wiki's multiplier is slot 7 (the sun reads 4 in both). Built: `TraitCatalogue`, `SasServiceData`, `CrewExperienceRules`, `CrewFlightLog` (the saves' own nodes in the roster entry), `CrewTraits` (parachute level, scientist return, the observed repack and repair gates), `CrewHiring`; difficulty options `enableKerbalExperience` and `kerbalsLevelUpImmediately` (career only; sandbox and science everyone top level); a once-a-second recorder, recovery crediting and a level message; stability assist needs a pilot of any level or a `ModuleSAS` part in every mode, greyed with the reason; the Astronaut Complex window (roster, stars, hire, dismiss, funds hook); stars on the crew panel, part window, editor seats and tracking station. Not built: advanced assist modes by level, g blackout, drill, converter and repair level effects (no data), breaking and repairing legs, wheels and panels (stub `part-breakage`). `Crew408Tests`, `CrewExperience408Tests`; harness `hub` extended.
- [x] 76. **Boosters, the splashed state and varied beaches** (plan 411, 2026-10-20). Auto-staging puts engines and boosters first, each decoupler after the engines it carries, outer before inner (a decoupler pairs only with the engine above it; radial, stacked and asparagus layouts tested). The engine flags `throttleLocked` (full thrust at any throttle, limiter fixed in flight) and `allowShutdown = False` (no Shutdown, no Toggle) are read from the cfg; the spawn fallback that lit every engine of an unstaged craft skips locked ones (measured: the install booster gives 198.3 kN at throttle 1 and 198.8 kN at 0, nothing unstaged). Booster smoke is thicker and longer (140 puffs/s, 20 to 30 s, `SmokeRules.Opacity`), inside a preset cap (2,500/4,000/6,000) with distance thinning and a budget that thins and enlarges puffs; the 600-part launch costs 20.2 ms at Low (plan 401: 48 to 51 fps) and +0.8 ms GPU at High. A splashed state (`VesselSituation.Splashed`, `IsSplashed`) serves the readout, science, Recover (2 m/s for a float), the crew log, landing aids and the canopy cut (pod: canopy cut 0.2 s after the splashdown); a person in the sea swims (0.2 m under the surface, 1 m/s, swim clips, boards again); floating things bob up to 5 cm and 0.95 degrees with the shader's swell (visual only, faded for large craft); the shore sand band's width varies along the coast (0.02 to 4 times, a quarter as much on a steep coast). Tests: `SrbStaging411Tests`, `SrbFlight411Tests`, `Splash411Tests`, `Smoke411Tests`, `WaveBob411Tests`, `ShoreSand411Tests`.
- [x] 77. **Plumes expand in thin air** (plan 414, 2026-10-20). Plume tail radius over bell radius grows as ambient pressure falls below the nozzle's exit pressure, from the engine's own atmosphereCurve (`ln(vacuum Isp / sea-level Isp) / ln 3.5`): sea-level nozzles (Mainsail, Reliant, Swivel) reach 6 x the bell in vacuum and start opening below 1 atm, vacuum nozzles (Terrier, Poodle) 1.8 x and open only above about 30 km; the fan fades toward its rim and tail. Pad plumes, length, the aerospike and effect-defined flames unchanged. Tests: `PlumeExpansion414Tests`.
- [x] 78. **Funds: part and craft costs, launch charge, recovery value and summary** (plan 415, career step 02, 2026-10-20). Costs are the install's: part `cost` (507 of the install's parts state one), `RESOURCE_DEFINITION.unitCost` (LiquidFuel 0.8, Oxidizer 0.18, SolidFuel 0.6, MonoPropellant 1.2, XenonGas 4, Ablator 0.5, Ore 0.02, ElectricCharge 0), variant `cost` as a delta. The cfg `cost` includes the full tank `[P]`: 0 of the 507 costs is below its full resource content (120 parts hold resources), so dry cost = cost minus the full content (a stock tank: 500 full, 316.4 dry); no module changes a cost in the install. Built: `PartCostRules`, `CraftCostRules` (draft, craft file, flying vessel), `FundsAccount` (every spend and payout with a reason, the session's `ICrewFunds`, launch mark for revert), `RecoveryRules` and the `RecoverySummary`, `FundsTuning` (one table with sources: recovery share from 0.98 at the space centre to 0.25 at half the home body's circumference, linear, `[H]`; clamps free, no impact damage, rewards multiplier on recovery, all `[H]`, owner observations named), entry purchase wired to plan 407's hook (Buy button in the tech tree window; off by default through the difficulty's bypass option), `career.json` gains `launchFundsAfter` and `launchCharge`. Editor: cost and funds on the status line, cost on a part's tile and window, Launch refuses short funds; the hub charges (a revert to launch pays nothing, to the building refunds); the recovery confirm names the expected payout and every recovery ends in `RecoverySummaryWindow` (funds, science per result, crew experience and levels; science mode has no funds lines). Not built: contract, strategy and facility funds (steps 09, 12, 03), part damage in the refund. `Funds415Tests` (33), harness `funds`.
- [x] 79. **One science result per subject aboard** (`33` section 15, plan 418, owner design choice, 2026-10-20). A vessel holds at most one result per experiment, body, situation and biome across all containers and modules; run, store, collect and boarding refuse a duplicate; Keep from inside a crewed part moves the result into the pod's container and frees the experiment. Tests: `Science418Tests` (2).
- [x] 80. **Facility levels, upgrades and limits** (plan 417, career step 03, 2026-10-20). Each of the nine buildings has its own level in career (`CareerState.FacilityLevels`, new games at 1; sandbox and science keep the stored tier and no limit); the hub draws each building at its level (`SpaceCentreNodes` built from a level per node, one building rebuilt in place on an upgrade, the site re-anchored when the pad's marker moved, the collision world rebuilt in the background), a right click opens the info and upgrade panel, the hover says the level. Prices and the stats each building lists are the install's (docs/17 section 5.4: 9 of 9 buildings, 3 levels each, price floats such as the tracking station 39,964 / 150,000 / 563,000, 25 stats = 75 figures); the figures behind the stats are not in the install and are an owner observation: `FacilityLimitsTable.Default` holds the 75 rows with no value (a stat with no value is not limited). Enforced from the table: part count (hard stop in the editor, craft over the limit never locked out), mass and size at the pad and runway (launch refused with every reason), action groups, tracking station nodes and patched conics (map caption, path menu, orbit lines), astronaut complex EVA, flags and crew capacity, research limit on a technology's cost, hooks for contracts, strategies, DSN. The tier 1 and 2 runway stand-off is fixed. Tests: `Facilities417Tests` (42), `FacilityLevels417Tests`; harness `facilities`.
- [x] 81. **Reputation and the contracts engine** (plan 421, career steps 08 basics and 09, 2026-10-20). `Contracts.cfg` is real data: 20 settings, 19 types, 37 request rows (13 part, 11 resource, 8 crew, 5 survey), `Agents.cfg` 27 agencies with 72 mentality lines, 17 construction parts, and 66 of 358 parts carry a `ModuleTestSubject` (1,206 constraints; the situation mask decoded as seven bits, `docs/36`). Built: `ContractsCatalogue`, `TestSubjectData`, `ReputationAccount` (range -1000 to 1000, log of 20, launch mark), `CareerRewards` (the one reward function), `ContractEngine` with a seeded generator (Flag, Test, Satellite, Science, rescue), milestones, parameters checked on one-second observations and events, deadlines, weights, save and revert; session wiring, a stranded person for a rescue, contract-provided parts, debug cheats. Every number the data lacks is a labelled tuning row. Tests: `Reputation421Tests`, `Contracts421Tests`, `ContractsSession421Tests`, `ContractsInstall421Tests`, `Contracts421Tests` (Data). Screens are plan 422.
- [x] 83. **Strategies in the Administration** (plan 424, career step 12, 2026-10-20). `Strategies.cfg` and `Departments.cfg` are real data: 4 departments, 11 strategies, 21 effects (8 converters, 2 exchangers, 9 operations, 2 value modifiers), 0 problems, every dictionary key resolves (`docs/37`). Built: `StrategyCatalogue`, `StrategyEngine` (activation with a commitment slider capped by the building level, group exclusion, reputation gate, cost, least and longest duration, one transaction function applied by the reward pipeline, the launch charge, entry cost, building price, field science and the recovery bounds), `AdministrationWindow` over `AdministrationModel`, save in `career.json`. Every reading the files leave open is a labelled row in `StrategyTuning`. Tests: `Strategies424Tests`, `StrategiesSession424Tests`; harness `strategies` at 1600x900 and 1280x720.
- [x] 82. **Facility limit figures** (plan 423, 2026-10-20). `FacilityLimitsTable.Default` filled from the wiki (`[P]`, each row citing its page; 27 stats x 3 levels; DSN power, unowned-object class and the tracking station's node stat unrecorded). Manoeuvre nodes gated by mission control (flight planning), patched conics by the tracking station, surface samples and resource transfer by research, action groups split into assigning (level 2) and custom groups (level 3), upgrade prices times the funds-penalties multiplier (the install floats equal the overview's Normal prices). Structure biomes by level need a per-level biome list (follow-up). Tests: `Facilities417Tests`.
- [x] 83. **Loading screen, ladder hold, EVA onto the ladder** (plan 420, 2026-10-20). Loads show a progress screen over the menu planet scene (staged `Boot.LoadSteps`, session data read on worker threads and preloaded at the menu, facility prefabs extracted ahead): new game to hub 10.2 to 12.0 s to 6.7 to 7.6 s, saved game 6.7 to 9.0 s to 4.5 to 6.3 s, longest frame 4.4 to 5.4 s to 1.9 to 2.4 s. The ladder boxes are placed right (38 boxes measured, rungs 0.06 to 0.23 m behind the collider axis); the hold was 0.65 m out of it and is 0.05 m. A part with a ladder next to its hatch (23 stock parts, 0 to 0.09 m apart) puts the person out on the ladder. `docs/plans/420-loading-ladder.md`.
- [x] 84. **Mission Control and the in-flight contract tracker** (plan 422, career step 10, 2026-10-20). `MissionControlModel` (sim/Presentation): Available, Active and Archive lists (offers by when they go away, active by deadline, archive newest first), a type filter, the detail of a contract (briefing, parameters with [x] [ ] [!] marks and the limits of a part test or the orbit values, deadlines, reward rows for advance, completion, failure, cancel or decline with the difficulty applied, refusals and penalty notes), the active-count line from plan 417's limit, and a blocked text for a level that runs none. Every word is the install's dictionary (tab names, headings, reward labels, acceptance and completion texts). The engine's notices become Contract messages (accepted, parameter done or failed, complete, failed, deadline, cancelled, withdrawn, milestone; new offers once per tick). Godot: the Mission Control building opens `MissionControlWindow`; the rail's Contracts tool (career only) opens `ContractsWindow` with live marks; the hub's pill already showed reputation. Not built: the reputation trend arrow, map and tracking-station markers for orbit targets, agency logos. Tests: `MissionControl422Tests` (14); harness `mission-control` at 1600x900 and 1280x720 (offers, detail, accept, cancel with its penalty, a flag contract completed by the engine event, the message, the archive, the tracker in flight).
- [x] 85. **Communication network steps 01 and 02: antennas and ground stations** (plan 425, 2026-10-20). The 42 `ModuleDataTransmitter` blocks (42 of 489 parts; 31 internal, 6 relay, 5 direct; combinable stated on 11, exponent on 1; zero unconsumed keys) are read with all their keys; 30 of 30 command parts have their own antenna. A vessel's antenna power is combined by one swappable `[H]` rule (`P x (S/P)^e`, non-combinable antennas stand alone, retracted deployables count for nothing) in internal, direct and relay groups. The install places six ground stations (the space centre and five remote dishes, names read at run time); the DSN power is the limits table's `dsnPower` per tracking station level and no figure exists in the install or the wiki pages, so it reads "not recorded". Debug window *Communication* section. No link graph yet. `docs/38-communication-network.md`, `docs/plans/425-commnet-01-02.md`. Tests: `CommNetData425Tests`, `CommNet425Tests`; harness `deploy-debug`.
- [x] 86. **Communication network steps 03 and 04: link graph and occlusion, four EVA test fixes** (plan 428, 2026-10-20). `CommNetwork.Solve` (pure; `[H]` rules in `LinkMath` and `CommNetTuning`): link range `sqrt(Pa Pb)`, linear signal, product over the path, the strongest path from each craft to any station through relay-capable nodes, local groups of unconnected relays, and a sphere line-of-sight test (margin 0, an end on its own body sees above its horizon, a two-solve hysteresis at the limb). `CommNetNow` solves at most once a game second, the step only when `CommNetEnabled` (off by default); the debug window shows `Link: a -> b -> station, 2 hops, signal 62%` or the blocking body. With no DSN power recorded no craft reaches a station (the readout says so). Closed forms tested: a circular orbit sees a station for `acos(R/r)/pi` of the orbit (0.1864, 0.3333, 0.4358 against 0.1864, 0.3333, 0.4359). Item 0: the four EVA tests plan 425 saw failing (`EvaChuteTests` x2, `EvaVesselCollision323Tests` x2 cases) measure the plain hatch exit and now switch the ladder start off. Owner observations: `docs/38` section 7. `docs/plans/428-commnet-03-04.md`. Tests: `CommNetwork428Tests`.
- [x] 87. **More contract types, contract markers, reputation trend and agency logos** (plan 426, career steps 09 and 10, 2026-10-20). Of the 13 contract types plan 421 read and did not offer, four are generated: **Survey** (5 `SURVEY_DEFINITION` rows with 8 experiments in the install; waypoints on dry land with a trigger range and an altitude band, completed by the experiment run inside both, on EVA or with crew where the experiment needs it), **Station** and **Base** (a new vessel of the type Station or Base, with seats and capabilities, plus one of the data's 3 part, 5 resource or 4 crew request rows, all met by one vessel) and **Tour** (tourists put in the roster while the tour is active, visits with the tourists aboard, all of them home alive). Not built, each with what it needs in `docs/36` section 9.1: ISRU, Grand, ARM, Sentinel, comet detection and sample, rover and orbital construction, vessel repair, part recovery. Texts are the install's keys (new: two-key titles, the plural tags `<<n:K[a/b/c]>>` and the article tag `<<a:K>>`; 0 of the new keys missing, every generated offer of the real data renders with no placeholder left). The map draws an orbit target as a ghost orbit (amber, green while met) with periapsis, apoapsis and inclination marked and each limit saying ok or how far off it is, survey waypoints as named dots on their globe, and the body of an accepted contract in the contract colour; the tracking station shows offered contracts' ones too (the data's `DisplayOfferedOrbits` and `DisplayOfferedWaypoints` are true); in flight a waypoint within 25 km is a marker over the ground. The hub's reputation cell has an arrow for the last change and a tooltip with the log; Mission Control shows each issuer's logo from the install (`Squad/Agencies/*.dds`, read at run time). Every number the data lacks is a labelled `[H]` row (`docs/36` section 9.6) and the owner items are in section 9.7. Tests: 40 new (`Contracts426Tests`, `ContractsSession426Tests`, `ContractTargets426Tests`, `ContractsInstall426Tests`, `ReputationTrend426Tests`); harness `mission-control` at 1600x900 and 1280x720 (logos, the arrow, the tracking station's offered targets, a waypoint in flight and in the map, a ghost orbit with its markers) and `-harness map` with `PERIAPSIS_MAP_PHASE=contracts` (the match indicator). The scenario now upgrades the buildings before it launches the stock craft, which the first assembly level's part limit refused.
- [x] 88. **The career UI as one whole** (plan 427, career step 13, 2026-10-20). One career bar (`CareerBar`, fed by the shared `CareerSummary`: sandbox nothing, science science only, career all three) at the top of the space centre, the assembly buildings and the flight: the values, the change beside each (held 4 s, faded 0.6 s, a second change adds), reputation's arrow and log, and a CONVERTING or STRATEGY marker with the strategies as its tooltip. One number format and one gain and loss colour pair (`CareerFormat`, `UiTheme.Gain`/`Loss`). Career toasts: the log's messages of plan 364 that are rewards or penalties (every contract message, good science news, funds recovered, the launch charge, a strategy's price, a building upgraded, the reputation lost with a person) also show on the screen in the hub, the station and the flight; flight toasts moved to the top centre, hub and station toasts grow upward. The editor's top bar fits 1280 (it was cut off), a summary strip holds the bar and the wrapped limits line, the cost readout and a part's tooltip carry a strategy's discount and its reputation price. Six building windows and the recovery summary share a title bar, a 95 % fill, a placement below the bar and Escape; R&D no longer lies over the bar. Not built: hub notification pips, the flight report's launch and net lines (one launch charge is kept, not one per vessel), the in-game difficulty page, debug cheats by mode. Tests: `CareerUi427Tests` (18). Harness `career-ui` at 1280x720, 1920x1080 and a 3440x1440 emulation.
- [x] 89. **Legs, wheels and solar panels break; engineers repair them** (plan 430, 2026-10-20). `ModuleWheelDamage` is on 13 parts (`stressTolerance` 560 to 55,000, 99,999,999 on 3 meaning none; `impactTolerance` 150 or 1000; `damagedTransformName` on 4); no key anywhere names an overheat or motor-burnout limit, so none is built. `[H]` the limits are kilonewtons of one wheel's load; a load over the stress limit for 0.5 s, or over the impact limit in the first second of contact, breaks the part. A broken leg or wheel is no contact element (no suspension, contact or drive), is hidden in the Godot head and is saved (`PERIAPSIS_BROKEN_PARTS`); a panel torn off by the air (plan 332) now stays, broken and retracted. A person outside gets a Repair action within reach: engineer level 2 for a leg, 3 for a wheel (owner observations), 4 for a panel (owner design choice); a repaired panel returns retracted. `PartBreakage430Tests`. The backlog stub `part-breakage` is removed.
- [x] 90. **Communication network steps 05 to 08: control, science over the network, overlay and signal UI, difficulty options** (plan 429, 2026-10-20). An uncrewed vessel without a connection has partial control (attitude, assist, planning; the throttle holds so a burn goes on) or none when the game requires a signal (the install's own sentence `[C]`); a crew aboard a command part with a `minimumCrew` above 0 always flies; the state follows the connection after a two-solve hold. Science is sent only over a connection, at the antenna's packet rate times the signal, and pauses and resumes with the link (no loss, banks once). The map draws the links by strength band (active vessel's, all, or none; the path thicker, a blocked pair dashed) with the stations on the near side; the HUD has the signal bars and the install's "No Signal" words. Eight rows in the difficulty page's "CommNet Options" group, `game.json` `difficulty.commNet`, defaults the modal values of the 16 shipped `CommNetParams` blocks `[P]` (require signal 16/16 false, DSN modifier 16/16 1, range 10/16 1, occlusion 12/16 0.9 and 0.75, extra stations 16/16 on) and **the network off in every mode**; `CommNetEnabled` follows the option. The DSN powers per level are still not recorded (the limits table's empty rows; a figure is used the moment it is filled). `docs/38` section 8, `docs/plans/429-commnet-05-08.md`. Tests: `CommNetRules429Tests`, `CommNetSession429Tests`; harness `map` with `PERIAPSIS_MAP_PHASE=network`.
- [x] 91. **Antennas and radiators break and are repaired; repair levels** (plan 433, 2026-10-20). Owner design choices, improving on the original (which tears them off whole): a deployable antenna or radiator (cooling panel) broken by the air (plan 332) or by `BreakPart` stays on the craft, retracted and broken, saved with the vessel (`PERIAPSIS_BROKEN_PARTS`), not drawn in the Godot head. A broken antenna adds no antenna power (commnet counts deploy state and the broken flag; science transmit refuses it) and cannot be deployed; a broken radiator draws no charge (the sim has no radiator cooling model, so the active-radiator draw is what stops) and cannot be deployed. Engineer repair levels: antennas 4, radiators 4, solar panels 5 (was 4); legs 2 and wheels 3 unchanged. `PartBreakage430Tests`, `ElectricalSystem076Tests`, `CrewExperience408Tests`.
- [x] 92. **Communication network: the DSN values and the wiki's rules** (plan 444, 2026-10-20; wiki source `[P]`, https://wiki.kerbalspaceprogram.com/wiki/CommNet, owner-approved). DSN power 2 Gm, 50 Gm and 250 Gm by tracking station level; vessel power `P x (S/P)^e` with the power-weighted exponent (default 0.75); signal `(3 - 2x) x^2` per hop, product over a path; a vessel's own link counts direct and relay together, what it relays only its relay antennas; presets: CommNet on for Normal, Moderate and Hard (range 1, 0.8, 0.65; occlusion 0.9/0.75, 1/0.85, 1/1), off for Easy; a stored game without the block and a session without a difficulty stay off; partial control is the assist's lock and a throttle of zero or full, no nodes; a crewed vessel without a connection or a pilot cannot create or delete nodes. Worked example in `CommNetDsn444Tests`: two 88-88 dishes 1.68e11, level 3 range 2.05e11 m, 71 % at 73.4 Gm (the antenna figures read from the install). `docs/38` section 9, `docs/plans/444-commnet-dsn.md`.
- [x] 93. **The first stage press of a large craft** (plan 456, 2026-10-21). The 600-part benchmark craft's first stage press was 153 and 203 ms on origin/main (laptop, Low, a shared machine) and compiled 100 methods (24 ms) on the main thread after the JIT warm-up; now 74 to 111 ms with 9 to 10 methods (about 3 ms), and every press repeated per-part work that is gone: an engine part's modules were parsed from config for every activated engine on every thruster-group build (`tg.group-engines` 907 and 1,284 ms of a 30 s run, now 134 to 189), the take of each kept part searched its shrouds and variants again and laid its link again (`rb.take` 10 to 12 ms, now 2 to 4), the stash walked 600 children to find none to move (`vessel-layout` 14 to 19 ms, now 5 to 8). `PERIAPSIS_JIT_LOG=1` lists what the main thread still compiled (`jitMethods`, `jit-types.txt`) and `godot/Data/jit-warm-types.txt` names the generic collections, LINQ iterators and engine bindings the warm-up prepares whole (scanning every closed generic type is a minute of compiling: not done). Physics identical to every digit. `docs/plans/456-stage-press-perf.md`.
- [x] 94. **The hub's working set: five whole reads of a 526 MB install file** (plan 461, 2026-10-21). A fresh hub held 1,277 MB of live managed heap (peak 2,416 MB during the load) and 4.4 GB of working set: the install's `sharedassets9.assets` was read into a new array five times within two seconds (body catalogue, elevation bindings, science values, atmospheres, stored rotations) and the texture catalogue read every `.assets` file whole and kept the array in every entry (727 MB for the life of the process). Now the catalogue opens the files and reads a texture's own object when asked, and the five readers share one read kept six seconds (`SharedAssetBytes`): live managed heap 470 MB (peak 618 MB), working set 3.3 to 3.6 GB (3.4 over the tour, was 4.6 to 4.9), the new game's hub loads in 17.0 s (was 18.8). The hub's CPU time: merging a building's static meshes per material was built, measured (301 surfaces become 283) and removed (each object has its own materials). `docs/plans/461-install-file-memory.md`.
- [x] 95. **Inventory step 10: budgets and the cross-step matrix** (plan 460, 2026-10-21). A physics step costs the same with and without stored items (600-part craft 6.06 vs 6.29 ms; 121 parts with 120 containers 1.17 vs 1.26 ms; `InventoryStates` is never rewritten by a step), one slots row is 15 to 20 us, and the person's item questions asked every frame fell from 45 to 0.4 us (cached on the module text). `docs/plans/460-inventory-performance.md`.
- [x] 96. **The stage press of a large craft costs what changes** (plan 468, 2026-10-21). The 600-part craft's press repeated work in proportion to the parts it has: the primary vessel's nodes were all stashed and taken back one by one, and the drag occlusion read every part's config again. Now a staging that only takes parts away leaves the primary's built parts in place (`VesselNodes.TryShrinkInPlace`: lists reordered, only the parts that left go to the hand-over store, a kept part's shroud or link called only when its snapshot changed), and what a definition says is read once per definition (`DragOcclusion` facts, attachment nodes, `ActionCatalogue.For`, the stage module flags, `StageIconClassifier.Classify`, a bay's spec, the tank-owner map per tank list). Medians of three runs against an `origin/main` worktree, presses 1 to 5: the primary's layout 7 to 10 ms to 1 to 2.6 (the pieces' own takes are what is left, one reparent per part leaving), the drag occlusion 4 to 16 ms to 1 to 3 (102 to 27.5 ms over the 30 s run), the brake wheels' rebuild 3.7 ms to 0.2 to 0.9, the HUD's stage stack over the run 1,563 to 895 ms; the first press 122 to 77 ms (a concurrent pair; the machine was shared). A new `profilePresses` table in the harness JSON compares a branch with a baseline press by press. Physics identical to every digit (CPU Test 600 2587.3252 m, Kerbal X 3896.5029 m). The drag occlusion, world split and mass refresh stay O(parts) (1 to 3, 0.4 to 1.4 and 0.1 ms): an incremental version needs the old order of parts and contacts kept and was not built. `docs/plans/468-stage-press-perf-2.md`.
- [x] 97. **The ambient crew and the vehicles of the two vessel-editor buildings** (plan 546, 2026-10-23, from `observations/OBS-2026-10-23-editor-ambient-crew-and-vehicles.md`). 41 figures in a hangar and 40 in an assembly building (nine kinds, 35 waypoints; 243 of 243 figures and 210 of 210 waypoints at the observed places, 0 malformed scripts, 0 prototype mismatches) stand, dress and play clips as the scene holds them, and walk a route over their listed waypoints at the script's 0.7 read as m/s, working or idling at each stop (`[H]`: `sim/Presentation/AmbientWalker`, the data has no behaviour); the level-3 scenes' truck loops (30 s, and the assembly building's 62 s with the elevator truck rising 57.6 m) now play. Frame cost 0.4 to 2.6 ms more than the same room without them (2.0 to 2.9 against 2.4 to 4.8 ms, vsync off, a view of the busiest cluster): only figures in view are posed, at a rate that falls with distance, within 2.5 ms a frame. A node that overrides `_Process` has it switched on when it becomes ready, so `SetProcess(false)` before `AddChild` is undone (40 ms a frame for 41 figures). The editor builds a career building's own level. One correction to the observation (the `level17` interior node's +90 degree turn). `-harness editor-ambient` (its pictures are not committed).
- [x] 98. **The stage press of a large craft: the hull's support points** (plan 618, 2026-10-24). Since plan 541's mesh points a stage press rebuilt the hull's `SupportPointCache` from scratch (36 to 82 ms of the press, 3 million dot products): a cache built from the one before it (`previous`) takes the per-part, per-direction best corners of every part that is still there with the same name, variant and pose, bit for bit, and the points equal a build from scratch to the bit. With the wake shadow's pair loop reading each part's numbers once, a nozzle that draws nothing leaving its exit to be worked out when read, and a packed chute writing only a change: the 600-part craft's first four presses 69 to 134 ms to 32 to 47 ms of wall time (two pairs against an `origin/main` worktree on a shared laptop), frames over 50 ms in the launch 5 to 8 to 1 to 2, the launch's script time 12.2 and 11.1 to 10.0 and 10.8 ms a frame; launch 2587.3261 m and 114.7266 m/s unchanged. `PERIAPSIS_PART_LAPS=1` now gates the per-part laps (they were 1 to 2 ms of the frame). `docs/plans/618-large-craft-perf-3.md`.
- [x] 99. **A plane whose crew steps out does not jump** (plan 632, 2026-10-24). the sim never jumped (peak vertical speed below 0.0005 m/s, all wheels loaded, Aeris 4A, 3A and the small plane); what jumped was the ground and the drawn wheels. A left craft kept bare terrain (and no paving) for 0.25 s while the controlled vessel's stale wheel report counted, then the levelled plane: harness runway EVA peak vertical speed 2.6019 -> 0.0000 m/s, height range 0.61 m -> 0 m, fewest wheels in contact 0 -> 3. The wheels of a non-controlled craft were drawn at the model's rest pose (compression 0: pop of 1.4 to 3.1 cm); they now keep the drawn compression and spin (drawn change 0.1125 -> 0.0001 m in the harness, 0.014 to 0.031 -> 0.0001 m in the tests). A person's push on a craft on wheels is taken along the ground. 41 of 41 in LeftPlane632, BoardingJump341, LeftCraftWheels607, RunwaySeating611, EvaRollingCraft586. `docs/plans/632-eva-plane-jump.md`.
- [x] 100. **A version on every screen, and Report bug** (plan 641, 2026-10-25). Calendar version `YYYY.MM.DD.N (hash[-dirty])` made from git at build time (`eng/BuildVersion.targets`, `dev` without git, also the assembly version), shown in one label over all 8 scenes visited by `-harness version` (0 elements covered), written in the log's first line and as `"version"` in every harness JSON (`HarnessJson`). The pause menu's Report bug saves the pre-menu screenshot and the last 200 log lines (paths and user name scrubbed) beside the saves root, opens the folder, and opens a prefilled GitHub new-issue page (5868 characters of 6000 allowed, the oldest log lines dropped first); no credentials in the game. 31 unit tests (`BuildVersionTests`). `docs/plans/641-version-bug-report.md`.
- [x] 101. **Part mods phase 4: the patch dialect, specified and parsed** (plan 659, 2026-10-26; umbrella plan 623). docs/40-patch-dialect.md (public syntax page [P] plus a census of every non-stock patch line) and data/Patch/Dialect (typed parser, no apply step). Corpus (modded copy: B9PartSwitch, FuelTanksPlus, Mk2Expansion, CommunityResourcePack, ModuleManager): 225 non-stock cfg files, 0 failed to parse; 28 of 28 patch files parse with 0 malformed text; 259 top-level statements, 1,208 node and 2,892 value statements; 216 of 259 top-level statements use only supported constructs, 43 use an unsupported one (variable references 101 uses, a node path across levels 31, a copy-node '#' 31, numeric :HAS compares 3).
- [x] 102. **Part mods phase 5: the patch dialect applied** (plan 660, 2026-10-26; umbrella plan 623). `PatchApplier` runs the supported constructs on the config database at load, in pass order (`:FIRST`, default, per mod `:BEFORE`/`:FOR`/`:AFTER`, `:LAST`, `:FINAL`), `:NEEDS` against mod folders, DLL file names and `:FOR` names; variable references `#$...$` became supported. Corpus (modded copy): 259 top-level statements, 32 run (3 matched nothing: two `@PHYSICSGLOBALS` outside `GameData`, one stale selector), 227 gated off by `:NEEDS`, 0 skipped, 0 unexplained, 176 nodes changed; 706 parts after patching, 68 with a B9 switch module (54 with a numeric positive `baseVolume`), no temp node left. 17 fixtures per operator, selector, `:HAS`, `:NEEDS`, pass and reference. Stock install: 0 statements, every file tree equal to the unpatched read, patch step 1.7 ms of a 300 ms database build; modded copy 87 ms. No oracle cache existed yet (the copy was never run in the original game); the comparison test runs when `ModuleManager.ConfigCache` appears. `docs/40` §10, `docs/plans/660-patch-apply.md`.
- [x] 103. **Part mods phase 6: unknown modules and missing parts** (plan 663, 2026-10-26; umbrella plan 623). A part module no stock part declares is unsupported and inert (`ModuleSupport`; modded copy: `ModuleB9PartSwitch` and `ModuleB9PartInfo`, 68 parts each), listed once in the boot log and as an "Unsupported" row in the part window. A craft or saved vessel naming a part the catalogue does not hold now loads without it (editor, every launch path, resume) and the player is told (editor status line 30 s, a `Vessel` message, `LastMissingParts`), instead of the editor refusing it or the part staying as a massless ghost; **[H]** the parts that hung on a missing one are joined to the nearest part above that is left, the largest piece left becomes the root when the root was missing. Unsupported `MODULE` nodes are kept verbatim through the editor draft, the launch assembly and the flight save. Corpus (the nine `preexisting-ships` crafts of the modded copy): 9 of 9 load whole with the pack, 6 carry unsupported module nodes (35 nodes, 35 written back with identical text), 9 of 9 load without the pack with the notice (0 refused). 15 fixtures; `-harness editor-missing-parts`. `docs/plans/663-unknown-modules-missing-parts.md`.
- [x] 104. **Crew and EVA part two: g blackout and the experience line** (plan 668, 2026-10-26; the stub `crew-and-eva-part-two` removed). The stub's "no data" was wrong for g: `Physics.cfg` holds all 12 `kerbalG*` constants (read into `PhysicsConfig.KerbalG`, 12 of 12 keys, install file equals the defaults), the saves the `gExperienced`/`outDueToG` fields (persisted in the roster entry, round trip tested) and the difficulty's `GKerbalLimits` (true in 5 of 8 saves with a block) and `KerbalGToleranceMult` (1 in 8 of 8); only the equation is ours **[H]** (`CrewGLoadRules`: change per second `min(g,20)^4 - 900` over endurance, squared drain, clamp at 60,000, base 3 s plus build-up; endurance = `GeeForceTolerance` modifier at the level x tolerance multiplier x courage and badass factors; 10 g passes a default person out in 7 s). Option off by default, on in Hard **[H]**. A person who is out cannot go outside; while all aboard are out only a powered probe core flies the craft (else "Crew unconscious - no control"); toasts, a HUD veil, and the crew window's "Experience: 20 points (next level at 32)", endurance and load lines. Experience levels themselves were plan 408's (unchanged; per-level ability tables still have no data). 18 + 2 new tests; `-harness eva -eva-script portraits` reads the details. `docs/35` section 6, `docs/plans/668-crew-and-eva-part-two.md`.
- [x] 105. **Part mods: the patch oracle** (plan 669, 2026-10-26; umbrella plan 623). The original patcher's cache from a modded run (`ModuleManager.ConfigCache`, read as text; format in `docs/40` §11) compared with our patched database: 630 of 630 cache `PART` entries equal our parts (stock 489 of 489, mod 141 of 141) after four format normalisations (dictionary keys resolved, values before sub-nodes, escapes read and written back, trim); every other node of 900 files equal too (1,738 nodes, 0 unequal); 76 of our 706 parts absent from the cache, all under `zDeprecated`; 0 unexplained. One patch-apply bug found and fixed: a `PluginData` folder's `.cfg` files are not read by the original (25 parts had an extra `node_stack_disabled`; modded nodes changed 176 to 151, cache `patchedNodeCount` 153). `PatchOracle669Tests` asserts it when the cache is present.
- [x] 106. **Part mods phase 7: the B9 part switch module** (plan 673, 2026-10-27; umbrella plan 623). Reimplemented from its configs and public docs only (`data/Parts/B9PartSwitch`): tank types, subtype mass/cost/resources (`percentFilled`, parent volume, own `RESOURCE`), default subtype by priority, shown/hidden transforms (all modules must agree). The catalogue binds each switched part to its default subtype (FuelTanksPlus tanks now have their fuel and mass), a craft's saved `currentSubtype` sets the launched mass (saved text is the displayed name or title: 19 of 19 corpus saves match), the module is known to `ModuleSupport` and its node is kept through the editor and saves, hidden objects reach the drawing, hull and drag cube. Corpus: 68 switched parts, 54 with a tank, 43 hold resources, 18 hide objects by default. 10 tests. **Not done:** the player's own subtype switch (editor/flight UI), texture/material/node modifiers, per-part drawing of a saved non-default subtype. `docs/plans/673-b9-part-switch.md`.
- [x] 107. **Part mods phase 7b: the player switches a B9 subtype** (plan 678, 2026-10-27; follow-up of plan 673). The editor part window shows one dropdown per switcher module with two or more subtypes (label: `switcherDescription`; options: the subtype titles; a dim line under the last: mass, cost, tank contents); choosing one runs `EditorB9Rules.Select` on the whole symmetry set (the draft's group path, mirroring code untouched): the choice is the entry's kept module node (`currentSubtype`, written as the subtype's displayed text, so a save carries it), the entry mass becomes the part's in that subtype, the old fills are dropped, the cost (`CraftCostRules`) and the fill sliders follow. The drawing uses the saved subtype: editor (`EditorScene` to `PartVisibility`) and flight (`RenderPartSnapshot.B9Choices`, `VesselNodes`, in-place update on a change; inactive model objects are built hidden for a switched part). Flight switching: none, the module's flight switch key is not in the docs we read (editor only). No mod corpus here: 9 new Sim tests with hand-written fixtures plus the `editor-variants` harness step (a fixture part on the stock twin-shroud model, two switchers, a symmetry pair through the dropdowns: objects, masses 0.04/0.5 t, 400 units of fuel, save as `currentSubtype`, load back, 0 failures); picture `editor-b9-switch.png`. **Not done:** hull, drag cube and bounds of a placed part still use the default subtype's objects; texture, material and node modifiers. `docs/plans/678-b9-subtype-switch.md`. *(Both done by plan 679, item 108.)*
- [x] 108. **Part mods phase 7c: a placed part's geometry follows its B9 subtype; texture, material and node modifiers** (plan 679, 2026-10-27; follow-up of plans 673 and 678). The hull (ground contact), the extent box (inertia, collision spheres) and the computed drag cube are built for every combination of a part's subtypes that hides other objects than the default's (at most 64 combinations), keyed by `PartDefinition.B9ExtentKey` (`b9=<hidden objects>`); a placed part carries it as `CraftAssemblyPart.B9Key` and every reader of the extent table (`MassBlocks`, `DemoFreePlaySession`, `SupportPointCache`, `VesselCollisionShape`, `VesselAeroSampler`) looks the most specific entry up. A subtype's `NODE` edits move/turn/resize the named attachment node (`GetAttachmentNodes` of the bound definition), `TEXTURE` swaps the picture (whole part: the dominant one; with `transform`: those objects) and `MATERIAL` sets the colour, in the editor and in flight (`PartVariantSkin.ApplyB9`). The modifier keys are **[H]** (no sample config; the mod's README read as best we could); normal map, shader, adding and disabling nodes are parsed or left. 7 new Sim tests, `editor-variants` extended with a texture subtype (0 failures), full Sim suite 5,233/5,233 and Data 1,513/1,513 with the install. `docs/plans/679-b9-subtype-geometry-textures.md`.
- [x] 109. **Resource abundance at a position: what the data settles** (`25` §11, Q-25-abundance, 2026-10-27; research only). Every save with resource state stores one integer `ResourceScenario/RESOURCE_SETTINGS/GameSeed` (58 of 75 saves, 15 distinct, one per save lineage) and nothing per body, biome or place; `Ore.cfg` holds the only distribution nodes (byte search of all of `GameData`); abundance is shown in percent while `HarvestThreshold = 0.025` is stored as a fraction (drill text says 2.5 %), so `MinAbundance 1`–`MaxAbundance 15` are most likely 1–15 % `[P]`; the overlay is a 256-wide raster made at run time `[P]`. `Variance`, `Dispersal`, the noise function and any biome or altitude term are not in the data `[H]`. `25` §8 item 1 corrected in place (it said the install has no seed). Readings to settle it: `observations/QUEUE.md` Q-25-abundance (seed, transects, ground truth, one session).
- [x] 110. **A seeded ore abundance field** (plan 684, 2026-10-27; owner design, `25` §11.8). The per-save `ResourceScenario/RESOURCE_SETTINGS/GameSeed` is read from a save and made at random for a new game (the node is kept whole, so `MaxDeltaTime` and other keys round-trip); the install's distribution gives the bounds (1-15 %, zero for `PresenceChance` 0 or `MaxAbundance` 0), and our own seamless 3D value noise gives the value at a position (`Variance` = share of the span, `Dispersal` = lattice frequency, `[H]`, to refit from Q-25-abundance, parameters in `ResourceAbundanceField.Design`). Drills read the value at the vessel (cached while still), refuse below `HarvestThreshold` with the install's text, the part window shows it in percent; the difficulty `ResourceAbundance` multiplies it `[H]`. Tests: `Abundance684Tests` (9) and 3 drill tests. A scanner is left.
- [x] 111. **Parachute deploy safety, Deploy Mode and failure** (plan 693, 2026-10-27; every rule `[H]`, `09` §1.4.4c, to be replaced by Q-chute). Each chute has Safe / Risky / Unsafe from the larger of its dynamic pressure over 34.5 Pa/K x `chuteMaxTemp` and the flow's recovery temperature over `chuteMaxTemp` (bands 0.75 and 1); Deploy Mode When Safe / When Risky / Immediate (saved as `automateSafeDeploy`, 0 = When Safe) decides when a staged chute opens; a canopy out while the air load is past its limit is destroyed (cut, part kept, "Chute destroyed by aero forces and heat"). Part window line and mode button, staging icon green / yellow / red, editor "Max Safe Deploy Speed at Home: Approx 166 m/s" (Mk16). CPU Test 600 reference unchanged at 2551.73 m (its 95 chutes open on dropped stages at under 0.3 of the limit). Tests: `ChuteSafety693Tests` (14 groups) and two `CanopyHeatTests` messages.
- [x] 115. **Taller load-craft rows, transparent craft pictures** (plan 731, 2026-10-29). Rows and pictures 2x (192 x 108 layout px), pictures rendered at 640 px wide with alpha; `-harness editor` passes at 1152x648, 1280x720, 1600x900.
- [x] 167. **Update channels** (plan 1602, 2026-11-10; ADR-018 addendum). Settings, Updates has a Channel row and a picker (Stable, Dev, the experimental channels whose `channel.json` says `listed: true`, a code box for hidden ones); switching replaces the install in place (a downgrade to Stable works, the previous build is kept, Restore follows the restored build's channel); `exp-<id>-<calendar>` pre-releases are never offered on Stable or Dev; an ended or deleted channel offers Stable once. Slices 0 to 6 done (CI inputs `channel`/`ref`/`listed` written but not yet run by the owner; the first real channel `upscalers` waits for plan 1601). Evidence: see the plan's Outcome.
- [x] 113. **A self-updater** (plan 718, 2026-10-28; ADR-018). At start the game checks GitHub Releases once (12-hour throttle, background, silent on failure), asks Yes/No for a newer build of the chosen channel (stable or dev; No is remembered per version; Settings has an Update button, a channel picker, Check now, an opt-out and Restore previous version). Download, SHA-256 and manifest check, then the game's own executable in `--apply-update` mode swaps the builds and watches the new one start (automatic rollback). Verified: 41 unit tests (`UpdaterTests`); the `update` harness scenario against a fake local server (offers per channel, bearer token on the API host only, decline and ask-again, throttle and opt-out, staging, swap, restore, refused checksum leaves the install byte-identical, offline); on Windows the real exported build swapped and relaunched itself in 9 s and rolled a failing build back; Linux and macOS not run on a machine yet. `.github/workflows/release-weekly.yml`, `docs/plans/718-self-updater.md`.
- [x] 113a. **The updater always starts the game again** (plan 2175, 2026-12-06). A backup that could not be filed under its label (antivirus holding `backup/_swap`) threw out of the apply helper after the swap had worked: no relaunch, no `last-update.json`. Now the swap counts as done, the old build stays findable in `_swap`, every non-fatal exception still ends in a launch; 3 new `UpdaterTests` (143 `Update` tests pass). The real held-folder case is not reproduced. `docs/plans/2175-updater-always-relaunch.md`.
- [x] 114. **The mod API targets net8.0** (plan 730, 2026-10-29). `api/Periapsis.Api.csproj` was the last netstandard2.1 project (kept for the removed Unity head); now net8.0, the target of the mod host that loads plugins. Test plugins were already net8.0; no polyfills existed. 0 netstandard2.1 left in any project file; solution and `godot/` build, mod tests pass. `docs/plans/730-mod-api-net8.md`.
- [x] 112. **Asteroids as vessels** (plan 688, 2026-10-27; `41` §8). 269 saved asteroid vessels in 37 of the 75 shipped saves load as `VesselKind.SpaceObject` and write back structurally identical (the player's own `default`, `test` and `test2` folders too: 118 more); the 10 with module state keep `seed`, `currentMass`, `massThreshold` and the abundances. A game spawns asteroids from its `GameSeed` inside `SPACEOBJECTS_LIMITS` (3 to 10 untracked), on the saved orbit ranges (0.997 to 1.25 of the home SMA, ecc at most 0.2, inc under 3 degrees), size by the saved class counts; an untracked rock runs out at `lastObservedTime + lifetime`, a tracked one does not. The class picks the drag cube `TypeA`..`TypeI` (closes `deployed-drag-cubes`); class radii and mass are `[H]`. The tracking station lists them as unknown objects with Track and Stop tracking; the flight view draws a seeded rock in the install's `proceduralAsteroidDiffuse`/`NRM` textures. `Asteroids688Tests` (21), harness `asteroids`. Comets, grab and drill are left.

- [x] SO. **Space objects — `41-space-objects.md` draft 1** (2026-10-27). Asteroid and comet parts (identical but
      for names; `ModuleAsteroid*`/`ModuleComet*`, both resource `Ore` 80–95 %), the `TypeA`..`TypeI` drag-cube table
      (F–I scaled ×5/3 per step, linear in area), `CometDefs.cfg` (`SPACEOBJECTS_LIMITS` 3/10/10, `COMET_MANAGER`,
      4 `COMET_ORBIT_TYPE`s with classes E–I). Saves: **269** `SpaceObject` vessels in **37 of 75** saves, **142**
      distinct, **0 comets**; `DISCOVERY` `refTime` 1,728,000 s on 231/231 finite, `lifetime ≤ refTime` 231/231,
      expiry in the future 231/231; module state only on loaded rocks (10 of 269); `massThreshold = mass ×
      (1 − displayAbundance)` 3/4; sphere × density for mass **refuted**; star-orbiting rocks at 0.997–1.250 of the
      home SMA, ecc ≤ 0.2, inc < 3° (257/257). `SentinelScenario.NextSpawnTime` 626–25,626 s ahead (45/45). Not in
      the data: spawn interval, orbit generator, size→mass, state bits, any saved comet — queued as **Q-ast-spawn**.
      Tools: `analysis-tools/spaceobjects/`.
- [x] 116. **FXModuleConstrainPosition read** (plan 732, 2026-10-29). The afterburning turbofan's `Nozzle` now follows its gimballed `NozzlePoint` (position match, every frame after the part's other poses); the gear's `SteeringActuator` follows `SteeringPivot` (rotation, aligned at rest to 2.4e-6 degrees). Measured with `gimbal-sense`: nozzle moved 0.0000 m before and 0.1027 m after, against its target's 0.1027 m, on 2 of 2 engines (one a flipped twin). `docs/plans/732-constrain-position.md`.
- [x] 117. **The transonic vapour effect is a cone** (plan 735, 2026-10-29). `MachFxNodes`' ellipsoid is replaced by a thin open bell (1.9 radii wide at the mouth, 3.4 long, narrow rim on the step, opening aft along the flow); position, band and level unchanged. Checked by harness pictures (Kerbal X, forced condensation, side view: a cone). `docs/plans/735-vapour-cone-shape.md`.
- [x] 118. **A revert keeps the tourists and starts the next flight with no burn** (plan 733, 2026-10-29). A launch roster read from a persistent save older than the tour's acceptance lacked the tourists, and the revert record kept that; the launch now adds the live roster's tourists. A new launch also clears the manoeuvre plan and the burn tracker (the old nodes and burn state survived the vessel swap and filled the navball burn arc). `Revert733Tests`: 4 of 4, the 2 behaviour tests fail without the change. `docs/plans/733-revert-tourists-burn-bar.md`.
- [x] 119. **A craft under the research building's walkway bridge is no longer lifted into it** (plan 734, 2026-10-29). The bridge's collider is where its mesh is (121 of 121 sampled triangles within 0.05 m, worst 0.000 m; 314 of 314 rays agree with an independent reference); the lift came from a hull point's surface ray (it starts 1 m above the point) taking the bridge's top chord, above a tall craft, for a roof the point stood in: the stock plane rested 0.85 m high under the bridge with 5 hull points on a "roof". `FacilityContactProbe.QueryHullSurfaces` now ignores a surface above the point that has an underside between the point and it (0.016 m high, 0 roof hits after). `docs/plans/734-overhead-walkway-lift.md`.
- [x] 120. **A ground crash breaks the craft apart: phase 1** (plan 729, 2026-10-29; every value not in the install `[H]`, owner-delegated). Every impact verdict now takes one path: the parts past their `crashTolerance` are removed (one explosion each, at most 8 a crash), a joint that carries more than its `breakingForce` (kN) times the physics factor times 0.02 s breaks (`ImpactJointLoad`, one O(parts) walk), and each survivor leaves as its own vessel with `v + omega x r` and the craft's turning rate, rebounding by 0.2 and losing sliding speed to friction 0.6 if it is on the ground, then comes down through the debris path; rubble nobody can fly is removed 20 s after rest (10 kg and under: at once) and 60 s after the crash at most; at most 24 pieces a crash, 32 awake, none under 5 kg. A total loss removes every part instead of leaving a whole wreck. A wheeled craft whose contact step takes more than 60 m/s^2 off its speed into the ground now runs the cascade (a 130 m/s dive onto the gear was absorbed whole). Measured: the Aeris 4A at 150 m/s, 8 degrees, gear down or up: 2 to 3 parts destroyed, 9 to 11 pieces, fastest piece 147 m/s a step after, all gone by 25 s, breakup 1.7 to 3.7 ms; 60 degrees: all 40 parts removed, crashed; a 601-part craft dropped at 100 to 120 m/s: all removed, breakup 2.6 ms warm (26 ms first call, JIT), whole step 17 to 48 ms; normal launch of the 601-part craft: session step 4.97 against 4.91 ms (+1.2 % on quiet runs). `docs/plans/729-ground-crash-breakup.md`.
- [x] 121. **Debug window: building levels and categories** (plan 736, 2026-10-29). A left-hand category list (Placement, Science, Communication, Career, Buildings) and a Buildings page with a level 1-3 picker per building, in any game mode: career writes `career.json` as an upgrade does, other modes keep a per-building override in `game.json`; the space centre and its colliders rebuild at once. Checked with `-harness facilities` (R&D at level 2 through the window, level-2 bridge collider loaded). `docs/plans/736-debug-facility-levels.md`.
- [x] 122. **Map markers with a target vessel** (plan 739, 2026-10-29). The target's Ap/Pe no longer take the controlled vessel's marker keys (own markers were never drawn); each Pe/Ap/AN/DN label has a ring in its orbit's colour; relative AN/DN with the relative inclination for a vessel or moon target (`RelativeNodes`); closest-approach markers stay for near-matched orbits (no strict distance minimum: the smallest sample is used). Tests 7 new; harness `markers739`. `docs/plans/739-map-markers-target.md`.
- [x] 123. **Launch window to a target in orbit, on the HUD** (plan 738, 2026-10-29; the ascent model is `[H]`). Landed with a vessel target about the same body, the target readout right of the navball gets a countdown to the best launch ("LAUNCH IN 3d 4h"), the plane offset with the next northbound and southbound windows, and the phase now and needed (`PadRendezvous`, pure, 7 tests: in-plane and inclined geometry, windows half a day apart and repeating daily, no window beyond the plane's reach, phase against propagated positions). Checked with `-harness padtarget` at 1152x648 and 1600x900 (lines equal the shared text, inside the screen, countdown falls with UT). `docs/plans/738-pad-target-window.md`.
- [x] 124. **The facility sweep tests a craft by its parts' own shape** (plan 737, 2026-10-29). The sweep's per-part bounding sphere (up to 0.7 m beyond the hull) is only the broad phase; a part in contact (or already overlapping) is swept again by samples on its real box surface, and only those count. The stock `Aeris 4A` (hull 3.13 m high, 0.66 m under the level-2 bridge's 3.76 m underside) taxis under the bridge: 0 sweep hits against 93 with spheres alone; a wall across its path still stops it (112 hits). Free flight costs nothing extra (`fp.sweep` 0.04 to 0.08 ms on a 600-part craft, both builds).
- [x] 125. **Target marker in the flight view** (plan 740, 2026-10-29; owner thresholds). A vessel target 100 m to 1 km away gets a small pink dot (`UiTheme.MapTarget`) on its position with the distance beside it ("412 m"), projected once a frame (`Ui/FlightTargetMarker`, constants `MinRangeMetres` 100 and `MaxRangeMetres` 1000). Hidden with no vessel target, closer than 100 m, farther than 1 km, behind the camera, off screen and in the map. `-harness targetmarker`: 0 px from the drawn target at 400 m (sim 399.8) and 900 m, hidden behind the camera, at 2 km, at 48.9 m (all 24 yaws) and with no target (6 of 6 steps).
- [x] 126. **Rescued people: outside, or in a crewed part with a hatch** (plan 742, 2026-10-29, owner design decision, an improvement on the original). A rescue puts the person outside or seated in a non-cockpit, non-pod crewed part that has an EVA hatch (5 of 516 install parts); old saves load as outside. `Contracts742Tests` (seeds 1..400: 186 outside, 214 in a cabin). `docs/plans/742-rescue-outside.md`.
- [x] 127. **A person switched to is turned to the camera** (plan 741, 2026-10-29; owner request). `SwitchControlTo` now applies the plan 575 rule to any person it hands control to (own crew, a rescue target, even a rails record): standing, heading = camera horizontal forward with feet down; in space head along camera up, back to camera; ladder or limp: unchanged. Harness `-harness eva` with `PERIAPSIS_EVA_SWITCH_YAW`: heading error 0.003 (pad) and 0.041 (orbit) degrees; 7 sim tests. The original leaving the facing alone is `[H]`.
- [x] 128. **A revert keeps the stranded person of an accepted rescue** (plan 743, 2026-10-29; owner bug). Reverting to the building (`DiscardFlightForEditor`) removed every vessel, the stranded person or one-part cabin of an accepted rescue included, while the contract still pointed at it. It now keeps them (`StrandedVesselsToKeep`), and `RecordLaunch` snapshots them so a revert to launch (and to the building) puts them back as the launch left them, even if the flight picked them up. The roster comes back from the revert record as before. `RevertRescue743Tests`: 5 tests (outside and cabin forms, both reverts, no-snapshot resume), 4 of 5 failed before the fix.
- [x] 129. **Tourism rewards checked against the install** (plan 744, 2026-10-29; owner report that a one-star flyby of the home body's moon pays 26,000 and is never worth flying). Result: no defect, no change to the generator. The install's Tour block gives `DefaultFare` 13,000 per destination before planet and difficulty modifiers, no advance, no failure fine, no science, reputation 20 (failure 10), and no per-destination-kind (flyby, orbit, landing) factor and no prestige table of its own. Our tour pays fare x tourists x destinations x prestige factor x the body's recovery slot (2 for the moon: 13,000 x 1 x 1 x 2 = 26,000), then the issuer's commercial bend. Sweep over all 17 bodies (3 offered kinds each, plus the home body's suborbital hop and orbit): 0 of every generated tour differ from that expectation (test `TourismRewards744Tests`, install-backed, prints the table). Fixed values the data does not give stay `[H]` (tourists 1/2/3, prestige factors 1/1/2 from the comet type's table, a flyby paying as much as a landing).
- [x] 130. **Tourists: own goals, own trip home, leave the roster** (plan 744, 2026-10-29; owner reports). A tour had one visit parameter naming all its tourists, so a craft with three tourists of three contracts ticked only the contract whose people were all aboard. Now each tourist has own visit and return parameters (`People` of one), complete whenever that tourist is aboard a vessel that meets them, on any flight; a tourist comes home once their own visits are done; the roster takes all of a tour's tourists on accepting. The removal of tourists after a tour was a memory-only pending set (lost by a save and load, leaving tourists in the roster): the sweep now removes every tourist role member no active tour holds, once back, and never touches other roles. Tests: `TourIndependence744Tests` (3 contracts on one craft; 2 tourists on 2 flights), `ContractsSession426Tests` sweep test.
- [x] 131. **Hovering a seat in the editor's crew window lights its part** (plan 745, 2026-10-29; owner request). `EditorCrewWindow.PartHovered` (seat buttons and group titles) drives the staging column's existing `EditorScene.SetHighlight`: only the part whose seat it is (a symmetry copy lights alone), cleared on leaving, rebuild, pick and close. `-harness editor-staging`: 4 hover rounds on 2 crewed parts (draft indices 0 and 12) each give exactly that part, each clear gives none.
- [x] 132. **Crew reports stack in the pod without the EVA shuffle** (plan 746, 2026-10-29; owner request). Running a crew report while the pod's module holds one moves the earlier result into the part's own container (all 15 install parts with the experiment have one) and runs the new one, so reports run back to back; only the crew report stacks (`CrewReportCanStack`), every other experiment still refuses. Collect All, transmit, review, recovery and EVA take read the module and the container, so all are handled. Tests `Science703Tests` (three in a row, others still refuse), `Ui412Tests`, `Science405Tests` updated; harness `science` checks the button stays enabled.
- [x] 133. **A decoupler cuts at its explosive node, root or not** (plan 747, 2026-10-29; owner bug). A decoupler that was the craft root did nothing when fired (the cut was at its parent edge, and the root has none). `DemoFreePlaySession.ExplosiveCuts` now reads `explosiveNodeID`/`isOmniDecoupler` from the decoupler module and, when a child hangs at that node, cuts that child edge (`World.DecouplerSplit` `cutByDecouplerId`): the child and everything beyond leave, the decoupler stays with the rest. An explosive node facing the parent keeps the old cut (the decoupler leaves with its subtree); omni cuts every edge; a symmetry group still fires in one split; the primary stays the root side. `RootDecoupler747Tests` (6).
- [x] 134. **Tracking station sidebar stays inside the window with many crew** (plan 749, 2026-10-29; owner bug). The `Crew` line was one unwrapped label that widened the info panel past the window; it now wraps at the panel width inside the existing scroll. `-harness tracking` step M2 (18 crew) asserts the panel is inside the window, above the version strip and overlaps nothing at 1152x648, 1280x720 and 1600x900.
- [x] 135. **Tourism fares by body, tourists and trip** (plan 748, 2026-10-29; owner design decision, our own design, an improvement on the original, `[H]` owner-chosen). Fare per destination = body factor x (10,000 + 6,000 x tourists) x trip factor (suborbital 0.6, flyby 0.7, orbit 1.0, landing 2.5), summed over destinations, x the prestige factor (3-star x2) and the issuer bend; reputation = install base 20 x prestige x sum of body x trip factors (a one-tourist home orbit stays 20). Install `DefaultFare` no longer used. `TourismRewards744Tests`: sweep over all 17 bodies and every offered kind, 0 differences in funds and in reputation scaling; the 18-row example table asserted exactly.
- [x] 136. **A fuel request asks for liquid fuel and oxidizer** (plan 752, 2026-10-29; owner design, an improvement on the original). A station contract's LiquidFuel request of A units is split in the measured stock tank ratio (0.9:1.1) into liquid fuel round(0.45 A) and oxidizer round(0.55 A), two parameters; saved LF-only contracts unchanged. `Contracts426Tests`.
- [x] 137. **A rescue's stranded vessel is a normal row of the tracking station and the flight list** (plan 750, 2026-10-29; owner request). Nothing filters it today: the person (`Eva`, class Crew) and a stranded crewed part (`Craft`) are in `VesselList()` like any vessel, survive a save and resume, and the station and map treat them as any other. Pinned by `RescueTracking750Tests` (4) and the `mission-control` accepted-rescue step (row under All and Crew, selected, focused, Fly offered, `rescue-tracking-station.png`). Observed, not changed: in an empty hub the person is entry 0 ("controlled"), and a hub save holding only it resumes into flight.
- [x] 138. **Engine plates draw and offer only the chosen mount layout** (plan 753, 2026-10-29; owner bug). The five `EnginePlate*` parts (and the 8 rotor parts) have a `ModuleDynamicNodes`: seven layouts (1, 2, 3, 4, 5, 7, 9 mounts), one `NODE` block per mount, the model holding every layout's mount mesh at once. The head drew all of them and offered no mount. Now the chosen layout's mesh only is drawn (editor and flight, `PartVisibility`), its mounts are attach nodes `node_stack_N<k>_<i>` at the model's positions (155 plate mounts, all down at y = 0; `EnginePlate3` values equal the Acapello craft's `attN` within 2 mm; the part's own nodes stay), the part window has a "Mount layout" switch (`EditorNodeSetRules`, whole symmetry set, refused with the mount's name while a part hangs on a mount the new layout lacks `[H]`), and `NodeSetIdx`/`setIndex` are saved, loaded (the stock Acapello's engine now hangs on `N1_1`, not as a surface mount) and flown (`docs/26` section 9). Not done: the plate's shroud models are not drawn, a layout's placement symmetry is not applied. Harness `editor-variants` 0 failures.
- [x] 139. **A symmetry group inside a re-attached branch survives; the tracking station opens on the home body** (plan 755, 2026-10-30; owner bugs). `EditorPlacement.CommitSubtreeOnto` gave every descendant a fresh id and never re-formed the branch's own groups, so after pick-up and put-down hovering or picking one small tank took only it; it now forms each inner group again among the new ids (method kept). The station opened on the first listed row, an asteroid once plan 688 listed them; it now opens on the session's last focus, else the home body. Evidence: `BranchSymmetryReattach755Tests` (fails before), `-harness editor-fixes -sym633 reattach` (3 of 3 taken before and after), `-harness tracking` (`openWithAsteroids`: 3 asteroids, home body focused, no row selected).
- [x] 140. **A station or outpost contract is a line for every requirement, ticked live** (plan 756, 2026-10-30; owner report). The build shows "Vessel type", "Crew capacity", each of antenna / docking port / power, and the place last, each with its own mark read against the vessel the player flies (the craft lines tick on the pad, only the orbit waits); a resource, part or crew-trait line ticks from what is aboard whatever the type; completion is still all at once at the target. A command part's window offers "Rename vessel" (name and type list, saved). `Contracts756Tests` (7), `-harness mission-control` `station-lines-*.png`, `rename-vessel-dialog.png`.
- [x] 141. **The vapour cone follows the craft at an angle of attack** (plan 757, 2026-10-30; owner bug). Each collar is centred on the craft's own cross-section at its step (`CraftFlowProfile.Step.Centre`, area-weighted centre lines of the part boxes) plus a downwind push of 0.25 of its radius `[H]` (`MachFxNodes.DownwindOffsetFraction`), still opening along the flow. Kerbal X at 10 degrees: collar centre 0.05 m from the stack axis (was 0.67 m). Harness `PERIAPSIS_AEROFX_SCENE` takes an angle-of-attack field.

- [x] 142. **Five editor placement bugs** (plan 754, 2026-10-30; owner reports of 2026-10-29). (1) A free node is marked and snapped to only when the view ray to it is not blocked by another placed part, and a surface hit nearer the camera than a node beats it: a tall side tank over the root's two nodes took 4 of 4 markers and the snap before, 2 of 4 and the surface after. (2) A held part moves on the plane that faces the camera through the root's centre: depth error from -9.0 to +5.04 m across six camera angles in both buildings before, 0.0000 after. (3) With the angle snap off a round hull's normal is squared to radial like the snap branch's (a facet 15 degrees off: 15 degrees before, 0). (4) A part with an `initRotation` (the LT-1 and LT-2 struts) uses its plate normal as its surface direction: plate 44.1 degrees off the tank before, 0.0 after, and the LT-1's default rotation equals the stock Munsplorer's to 0.0 degrees. (5) A tank's collider hit is what a part lies on wherever it stands along the ray, and ore tanks count as tanks: 50 of 66 tank end mounts on the collider before (0 of 17 on ore tanks), 82 of 83 after (17 of 17). Not done: tanks with only primitive colliders (the foil tanks), one cap-lip case. `FreeNormal754Tests`, `PartInitRotation754Tests`, `-harness editor-fixes -p754 nodes|plane|free|leg|ends|plates`.
- [x] 143. **Crew transfer and resource transfer** (plan 758, 2026-10-30; owner request, follows the original). A crewed part's window offers "Transfer crew: name": a window lists the other parts of the vessel with seats (a docked vessel is one vessel, `World.TryDock` merges part lists and seat maps), full parts and parts with a blocked hatch greyed out with the original's words ("This part is full.", "Hatch is obstructed."; hatch blocked = the point outside it, where `GoEva` puts a person, lies in another part's box `[H]`, boxes are drag-cube extents and over-report). A part holding movable resources offers "Transfer resources": pick the resource, then Out or In against any other holder at a rate slider (20 units a second at full `[H]`), units and mass conserved, ends when the source is empty or the destination full. Rules: same stage always allowed; across a decoupler refused when the game's "Resource Transfer Obeys Crossfeed Rules" is on and the decoupler does not cross-feed (the feed-section cut of `ActiveEngines`); across a decoupler or a docking joint needs the research building's `ResourceTransfer` level in a career game (off at level 1, on at 2 and 3 `[P]`); `NO_FLOW` resources (solid fuel, ablator, EVA propellant) and electric charge are not moved. The option is `GameDifficulty.ResourceTransferObeysCrossfeed` (new-game page, Systems group, label `#autoLOC_140960`): default off `[P]` (`ResourceTransferObeyCrossfeed` False in 15 of the 16 shipped mission and scenario blocks, True in 1). Evidence: `CrewTransfer758Tests` (9), `ResourceTransfer758Tests` (19, incl. the rules table over path x option x gate and a session run), `-harness transfer` on Kerbal X (21 partners, 20.2 units moved at half rate, mass unchanged, option-on refusal across a decoupler, level-1 gate refusal), Space Station Core (a person moved between two cabins) and Slim Shuttle (blocked hatches named). Not done: docking ports are always taken as cross-feeding (no crossfeed toggle on a port), no "select two tanks with alt + right-click" gesture (the part window is the entry), and a transfer runs only on the controlled craft.
- [x] 144. **A vessel holds one crew report per situation** (plan 760, 2026-10-30; owner report). Plan 703's exemption of the crew report from the one-result-per-subject rule is undone for the same subject (body + situation + biome): a second run is refused ("You already have a crew report from ... aboard"). Plan 746's move of the held report into the pod's container stays for a report of a different situation, and Collect All still takes every report. Evidence: `Science703Tests` (same situation refused in the experiment and in storage; three situations all held and collected), `Science418Tests`, `Science405Tests`, `Ui412Tests`.
- [x] 145. **A person jumping is not a launch** (plan 761, 2026-10-30; owner bug). A stepped-off person read as prelaunch on the pad and counted for the flying goal; it is now landed, and only a vessel reaches the flying goal (the first-launch milestone already excluded persons, plan 640). `docs/plans/761-eva-jump-not-launch.md`.
- [x] 146. **Typing in a text box no longer drives the craft or crew** (plan 762, 2026-10-30; owner bug). Polled flight/EVA/map keys now read as released while a LineEdit or TextEdit has focus (`KeyBindings.IsHeld`, one guard); the eva harness types W/A/S/D/space into the flag dialog and sees no held key.
- [x] 147. **The polar ice shelves are ground, not open sea** (plan 763, 2026-10-30; owner report). The home body's height map puts the Northern and Southern Ice Shelf biomes about 1,000 m under sea level (measured: 9,251 of 11,373 one-degree points at or under sea level, shelf means -974 m and -1,041 m), so the ocean drew over them and a craft floated. The install's PQS mod list for that body holds no modifier that raises them (only the map, two noise terms and three decals), so this is a project-authored stand-in: `BodyElevationSampler.SetSurfaceFloor` raises the ground in the shelf biomes (bilinear biome weight, smoothstep edge) to `BodyElevationCatalog.IceShelfLevelMetres` (3 m), keeping any higher map value. After: 79 of 11,373 at or under sea level (edge texels only), shelf means +4.2 m and +3.3 m (`IceShelf763Tests`). The ground colour at the shelf is unchanged (a harness picture shows ground, not water).
- [x] 148. **Symmetry copies survive moving a branch** (plan 764, 2026-10-30; owner bug). A part on a moved symmetric part whose group reached outside the branch was left ungrouped, so its own symmetry copies found no counterpart; `CommitSymmetryCopies` now groups it across the copies (Radial 2x, Mirror 2x/4x/8x tested; `-harness editor-fixes -p764 1` fails before, passes after). `docs/plans/764-symmetry-after-move.md`.
- [x] 149. **The level-1 assembly building has its asphalt** (plan 765, 2026-10-30; owner report). Its ground mesh has one texture set, so the splat's mask was read at (0, 0) and the hexagon was all grass; the first set (u 0.067..0.933, the range of every other ground's second set) is now the mask coordinate when there is no second set and it lies in 0..1 (the crater's ground had the same gap). Levels 2 and 3 and the other buildings were right (census of tiers 1 to 3). `docs/plans/765-vab1-pavement.md`.
- [x] 150. **The build contract's parent line has no empty argument** (plan 767, 2026-10-30). `#autoLOC_7001085` is "Build a new <<1>> <<2>> that <<3>>."; <<1>> was "" and now reads "orbital" (station) or "surface" (outpost) `[H]`; the screenshot fixture passes real arguments. `docs/plans/767-build-contract-title.md`.
- [x] 151. **No collect-science contract for the home body's surface** (plan 768, 2026-10-30; owner decision). A thermometer on the pad completed it; the surface option is now offered only for other bodies once landed on. Home space science and other surfaces stay; accepted contracts untouched. A 300-seed sweep finds no home-surface offer.
- [x] 152. **Parachute shroud lines respond to antialiasing** (plan 766, 2026-10-30; owner report). The 48 lines of a parachute canopy are quads 0.02 to 0.27 units wide inside the canopy mesh (96 of its 992 triangles), thinner than the sample grid at any distance, so no antialiasing setting could cover them and they drew as dashes. `ChuteCords` pairs the thin triangles into quads once per canopy mesh and draws each line as a camera-facing ribbon a vertex shader keeps at least 1 pixel wide with a soft alpha edge (48 of 48 lines rebuilt; continuous with antialiasing off and 4x in the `chute` harness pictures; no per-frame work beyond the shader). `PERIAPSIS_CHUTE_CORDS=off` and `PERIAPSIS_CHUTE_SHOT` are the before-picture switches. `docs/plans/766-chute-line-aa.md`.
- [x] 153. **A part turns about the node it is attached by** (plan 769, 2026-10-30; owner bug). The rotate gizmo looked for a model transform named like the attach node and, for nearly every part, found none, so the part swung about its centre and its joint left the node (the Mk1 crew cabin: node 1.2 m off its origin). The pivot is now the config node (`EditorGizmoRules.ChildNodeLocal`); the held part already kept its node on the parent's through every turn (ghost poses). Twins turn about their own nodes. `RotateAboutNodeTests` (3); `editor-gizmo` harness: node moved 0 m, centre 0.48 m. Fixes known-bugs "a part turns about its centre instead of its attachment node".
- [x] 154. **A subject's transmissions pay at most value x transmit scalar** (plan 770, 2026-10-30; owner). Repeated transmissions of one subject no longer creep toward the full value: together they pay at most `min(cap, baseValue x multiplier) x factor`, then 0 (recovery still earns the rest; our own improvement, `docs/33` 14.1). The science dialog and the part window show "Transmits: N %", the dialog an orange "Transmitting gives only X of Y science" / "gives 0 science" (still allowed, still counts as data received). `ScienceTransmitShare770Tests` (5 ledger tests + 1 install test). `docs/plans/770-transmit-share.md`.
- [x] 155. **Station contract lines tick for a craft that flew at the accept, and in the editor** (plan 771, 2026-10-30; owner report). The live reading skipped vessels remembered at the accept, so a craft already in orbit ticked nothing; it now ticks with a note that a new vessel completes the contract. The editor window reads the craft being built (seats, capabilities, resources; type and place wait). `Contracts756Tests`, `-harness mission-control` `accepted-station-flight-*.png`, `editor-station-lines-*.png`.
- [x] 156. **Unknown objects need the station level or a survey telescope** (plan 772, 2026-10-30; owner report). Asteroids nobody tracks were listed and marked at tracking station level 1. They are now detected only from level 3 (owner figure, [H]; the install names the stat `UnownedObjects` but no level) or while a vessel with the survey telescope part (`SentinelModule`) is in space; tracked ones stay. Station list, target list, station map and flight map. Test `UnknownObjectDetectionTests`.
- [x] 157. **Antenna "Transmit all"** (plan 773, 2026-10-30; owner wish, our own addition: the install's antenna has only "Toggle Transmit Incomplete" and its "Transmit All" text belongs to the inoperable-experiment warning). A part with an antenna module offers "Transmit all": every result aboard (experiment holders, then containers, in part order) is queued through that antenna, one result at a time with plan 703's per-packet charge and cancel and plan 770's share; a result with no transmit value (scalar 0, the samples) stays aboard and a message says so. A charge shortfall cancels the current result and drops the rest of the queue (data kept). `ScienceTransmitAllTests`, `-harness science -science-script transmitall` (`science-transmit-all-*.png`).
- [x] 158. **Control surfaces surface-attach to wings (checked, no fault found)** (plan 774, 2026-10-30; agent report). Elevons, canards and rudders hover and place on a wing's face with real input in both buildings, snap on and off, Radial 2x and Mirror 2x (96 of 96 cases, `editor-attach` harness); the rule accepts all 15 control surfaces on all wing parents (555 pairs, `ControlSurfaceSurfaceAttachTests`). The earlier failure was the test's hover. `docs/plans/774-control-surface-attach.md`.
- [x] 160. **The home body's coasts are no longer walls** (plan 776, 2026-10-30; owner report near -0.054, 176.588). The height map climbs from that shore at slope 0.33; this project's procedural relief (+240 m mean) faded in over only 150 m of map height, tripling it (drawn 1.26, 51 degrees; 132 of 604 sampled coast points over 1.7 x the map's slope + 0.1). `BodyElevationSampler.CoastReliefFadeMetres` is now 600: spot 0.61, 1 of 604 coasts over (`CoastalWall776Tests`, `docs/plans/coastal-wall.md`). Not the install's data and not plan 763's floor.
- [x] 159. **Vessels are told apart by their own id, and a launched vessel is named after its craft** (plan 777, 2026-10-30; owner report: a station contract never completed). Cause, seen in the owner's save: the contract's `excluded` list held the vessel NAME "Launch Vehicle" (the vessels flying at the accept), and every launch was called "Launch Vehicle" (the editor wrote the launch file with a fixed ship name), so the new vessel was barred too (the contract also asks 4 crew seats; the craft has a probe core, 0 seats, a second requirement). Now `WorldVessel.Pid` (the save's `pid`; made when a vessel comes to exist, kept by staging, docking and saves) is what contracts remember (`VesselObservation.Key`: `excluded`, test-part entries, the mission-control note), a stranded craft is found by its part's id (rescue/recovery, tracking-station focus, launch keep, revert put-back), and `WriteLaunch` carries the editor's typed ship name. A save with name-only `excluded` entries drops them at the first look (no vessel's id equals a name). Not switched, still by name: science events/transmit jobs (`ScienceEvent.VesselName`), the EVA ladder hold, a rescue's person (a person's name is their identity), `metBy` (display text). `Contracts777Tests`, `EditorCraftFilesTests`. `docs/plans/777-vessel-ids.md`.
- [x] 160. **Editor subassemblies** (plan 751, 2026-10-31; owner request, follows the original). A part and everything under it is saved as a named subassembly (name, description, a picture of those parts alone) into the game's own `Subassemblies` folder beside `Ships`, as an ordinary `.craft` (root first, `pos` and `istg` as in the source craft, `vesselType = Debris`); saving one side of a symmetry set saves only that side (owner). Listed in a **Subassemblies** category of the parts list in both buildings (one list; search by name and description; delete asks first; a part the catalogue lacks or a career has locked greys the tile with the reason), picked up like a part and attached by its root part's stack or surface nodes, in symmetry too; stages merge into the craft's same-numbered stages (owner), sets inside keep their method, one undo step. Entry points: the part window's "Save as subassembly" row and the tool strip's Subassembly button. The install's 4 subassembly files: 3 of 4 load and rewrite with the same parts, places and highest stage; the fourth names a mod part not in this install and is refused with the notice. `EditorSubassemblyTests` (13), `EditorSubassemblyInstallTests`, `-harness editor-subassembly`, `docs/01` W12, `docs/plans/751-subassemblies.md` (Outcome: where it differs from the plan).
- [x] 161. **Comets, first slice** (plan 799, 2026-10-31; `41` section 11). A game that spawns space objects makes a comet with the install's chance (`spawnChance` curve over the comets there are of the `maxCometsPerUntrackedObjects` allowance: 0.1 with none, 1 allowed at the install's ceiling of 10), of an orbit type by `chanceWeight` (short 50, intermediate 40, long 9, interstellar 1), periapsis and apoapsis (or eccentricity, hyperbolic) in multiples of the home SMA inside the type's ranges, a class inside its range (E to I), first seen at 1.5 to 2.5 home distances on the way in. Saved as the asteroid's `VESSEL` (part `PotatoComet`) plus a `COMET` child (type, class letter, seed, radius), ours `[H]`; tracked in the station as "comet" with its orbit type. The flight view draws the nucleus like a rock and a coma and two tails from the `COMET_MANAGER` ratios (coma 300,000 to 1,200,000 nucleus radii, tail 45 to 105 coma radii, effect from 1.9 to 2.25 home distances through the `vfxSizeFromDistance` curve), faded by the file's gravity and pressure formulas and as the camera enters the coma. The four `cometSample_*` experiments are taken like the asteroid sample (135 base for intermediate, read from the install). Not done: geysers, break-up and fragments, grabbing and drilling a comet, comet contracts. 4 orbit types and 14 manager numbers compared with `CometDefs.cfg` in `CometTests`; harness `comets`, `tracking` (comet row).
- [x] 162. **EVA construction mode** (plan 1460, 2026-11-04; inventory step 9; rules from the public wiki page "EVA Construction Mode", labelled `[P]`: the install has no keys for them). An engineer outside enters construction mode from the crew window and attaches a carried storable part to a free stack node of a craft within 10 m, takes a part off into the pack (the root and a part holding another are refused), and picks a part up and puts it down on another node, of the same craft or another. Mass limit 60 kg x 9.81 / local gravity, plus 60 kg for each other person outside within reach, none in space. The part list is replaced each time (`PartAttach`, `World.ReplaceParts`: dry mass, tanks, per-part records and the rails and ground point follow the centre of mass). 25 Sim tests (`EvaConstructionTests`); harness `-harness science -science-script construction` (placed, taken off, moved onto a lying strut, all through the real windows; exit 0). Not done: surface-mounted parts, the editor gizmo for offset and rotation, parts that cannot be handled in space, welding. `docs/plans/1460-eva-construction.md`.
- [x] 163. **Embedded audio clip bindings** (2026-11-03, Periapsis sound request). New `assetprobe` mode `audiorefs`:
      every PPtr to an `AudioClip` across the 39 player files — **1,228 hits, 187 of 187 clips referenced**; 85
      `AudioSource`s (68 with null clip, none on an EVA or docking-port object); `GameDatabase` (`level0`) indexes the 53
      `Resources/sounds/` clips. **170 of 170** config-unnamed names classified (63 destruction, 35 music, 30 instructor
      voice, 13 UI, 8 ambience, 8 docking `couple1..8` [P], …). **No jetpack or footstep clip exists** in data [P]; no
      serialized record binds the 104 unnamed `EFFECTS` groups (`29` §8 Q2, negative). Record:
      `observations/OBS-2026-11-03-embedded-audio-clip-bindings.md` + TSV; listening queued as Q-29-clips,
      Q-29-unnamed-groups.
- [x] 164. **Survey telescope switch and per-planet spawn groups** (plan 1465, 2026-11-04; `41` section 10.1). The telescope has its own "Start Object Tracking" / "Stop Object Tracking" (`#autoLOC_6002281`, `6002286`), off by default, saved by vessel id in the spawner's node. It maps a planet only with a generator and an antenna aboard (`6002293`, `6002294`), on an orbit about the star (`6002295`), whose size passes near a planet's band (`6002291` "Mapping <body>", `6002292` "Misaligned with <body>", `6002289` "Off", `6002290` "Error"; the part window shows the line). Only a mapping telescope counts for detection, the contracts and the untracked ceiling; one at a planet other than home gives that planet a spawn group of its own (ceiling 10 each, `perSentinelSpawnGroupMaxLimit` `[C]`, one object per pass when the spawn time has come `[H]`). The install carries no numbers for these: order of checks, the choice of planet and the group rule are `[H]`. Tests `SurveyTelescopeTests`; `-harness asteroids` step `telescope`.
- [x] 165. **EVA construction follow-ups** (plan 1463, 2026-11-04). Surface mounts: a carried or picked-up part that can mount on a surface is offered "on the surface" in the window of any part that accepts one (`construct.attach:<slot>:surface`, `construct.moveto:surface`), at the point where a line from the person to the part's centre meets its box (`[H]`, the original aims with a cursor), by the editor's own mount rules (`EditorSurfaceAttach.EvaluateMount`, `PlanSurface`); 3 new Sim tests (28 in `EvaConstructionTests`). The reported placeholder box was measured and **not reproduced**: harness `-harness science -science-script construction` reads what each attached part is drawn as (181 of 181 storable parts draw their own model, none the stand-in); the check stays. `docs/plans/1463-eva-construction-followups.md`.
- [x] **Language support, slice 5: flight readout, target, launch-window and facility text** (plan 1595, 2026-11-09; continues 1557). `data/Strings/<code>.cfg` grew from 1426 to **1498 keys** (+72, prefix `hudt_`) in all seven languages: the HUD speed tag and caption, situation line, apsis and TWR lines, suicide-burn and landing lines, target readout, launch-window lines, ON/OFF, flight messages (`HudText`), and the facility names (`HubFacilityRules`). Language selection (install dictionary block) and the mod per-key fallback were already built by plan 1461 (`LanguageFallbackTests`). Quick tier 1327 Data and 5953 Sim pass; `-harness pad-idle -language zh-cn|ru|de-de` shows no raw keys or missing glyphs. Machine-written translations. Left: `plans/backlog/language-support.md`.
- [x] **Language support, third pass: text from `sim/` and the remaining windows** (plan 1468, 2026-11-04; continues 1467). `data/Strings/<code>.cfg` grew from 563 to **836 keys** (+273) in all seven languages (`OwnTextTests` 9 of 9; quick tier 1,191 Data and 5,494 Sim tests pass, 554 targeted Sim tests pass). `sim/` now reads `OwnText` for its fixed player-facing phrases (revert labels and confirm texts, tracking-station filters, types, info captions, terminate and recover texts and the game date, vessel situation, kind and distance words, control-lost messages, quicksave messages, launch-site names); the `const string` texts among them became properties (same names, read per call). Also `BootFlow.Mods`/`ModChoiceDialog`, `QuickSave` refusals, the `Boot.Hub` and `Boot.Vessels` composites, the editor's limits line, warnings, drag description and subassembly dialogs, `ManoeuvrePanel`, `MessagesWindow`, `EditorStagingColumn`, `ResourceTransferWindow`, `RecoverySummaryWindow`, KAL, alarm-clock, scan-map, tech-tree and administration detail lines, the settings name lists and the Controls page's action names. Machine-written translations, not reviewed by native speakers. Checked with `-harness tracking -language de-de|zh-cn` and `-harness hub -language de-de`. Left: see the backlog stub `plans/backlog/language-support.md`.
- [x] **Language support, own text moved screen by screen, second pass** (plan 1467, 2026-11-04; continues 1466). `data/Strings/<code>.cfg` grew from 200 to **563 keys** (+363) in all seven languages (`OwnTextTests` 9 of 9 pass): `TrackingStationView`, `KalWindow`, `MissionControlWindow`, `AlarmClockWindow`, `CrewPanel`, `SettingsGraphicsPage`, `SettingsControlsPage`, the loading-screen step labels (`Boot`, `BootFlow`), `PathPicker`, the editor's notes and dialogs (`VesselEditor`), `KeyMap.Display` (key names), `CataloguePanel`, `TechTreeWindow`, `AdministrationWindow`, `ScanMapWindow`, `HubView` and `Boot.Hub`. Left out on purpose: names that double as harness identities, strings a loader matches, `DebugWindow`, and texts produced in `sim/` (filter and type labels, refusals, contract text). Machine-written translations, not reviewed by native speakers. Checked with `-harness tracking|settings|editor -language de-de|zh-cn`. Left: see the backlog stub `plans/backlog/language-support.md`.
- [x] **Language support, own text moved screen by screen** (plan 1466, 2026-11-04; continues 1461). `data/Strings/<code>.cfg` grew from 66 to **200 keys** in all seven languages (`OwnTextTests`: every language holds every key with the same `<<n>>` markers, 9 of 9 pass): the pause menu's prompts and tips, the editor top bar, the whole tool rail (`ToolRail` now holds keys, read when the rail is built), the part window's section titles and buttons, the settings General page (install, interface, updates), the start menu's mods, save-point and delete/overwrite texts, the flight HUD's vessel menu and messages, the resources scope button and the overlays panel. Checked with `-harness pad-idle -language de-de|zh-cn` (rail, panels and glyphs fit, no tofu). Machine-written translations, not reviewed by native speakers. Left: see the backlog stub `plans/backlog/language-support.md`.
- [x] 166. **Mod support queue: hover assist, rotor spinner, intake door, resource display** (plan 1464, 2026-11-04; owner: support popular mods generically,
      published mod source allowed, no DLL opened). `WBIHoverController` (5 parts: a vertical-speed hold, the part's engine at full thrust below the target climb rate
      and none at or above it, ignoring the main throttle; part window actions toggle, up, down, kill), `WBIPropSpinner` (5 parts: the rotor transforms turn while the
      engine runs, blades swap for the blurred disc at 30 % thrust, `PartSpinNodes` in the Godot head), `AnimatedIntake` (1 part: accepted, the intake has no off
      switch so the door stays open) and `SCANresourceDisplay` (5 parts: a part-window row, percent / five-point band / "No data" / "Too high"). Modded copy census:
      **20 of 928 parts** with an unsupported module (33 before), **11 module names** (15 before). Sources `[P]`: KerbalActuators, AnimatedIntakes, SCANsat on GitHub.
      Left: `ModuleMultiJettison` (8, cosmetic), the WBI sample arm and crane servos (2), the NF Electrical legacy reactors (10, hidden in the original).
      Tests: `AeronauticsModuleTests` (hover end to end in a session: mean climb rate 3.97 m/s for a 4 m/s target), harness `glow` on a lift-fan craft (2 rotors built, none
      moved before the stage, both turned and blurred). `docs/plans/1464-mod-support-queue.md`.
- [x] **`ModuleMultiJettison` and the generic debris spawn** (plan 1534, 2026-11-07). A module can name model objects that leave a part as a debris vessel (`ObjectJettisonSpec`, `ReleaseObjects`, `World.AddObjectDebris`; staging, "Jettison panels" part action, save keys `jettisonedObjects`/`jettisonOnly`, Godot hides/draws the objects). Near Future Electrical's 8 reactors now shed their aeroshell panels (20 kg, capped at half a light part; `[H]`: no published source, push speed a design value). Modded copy: `nfe-reactor-25-1` part 8071.6 to 8051.6 kg, one Debris vessel, save round trip kept (`MultiJettisonTests`, harness `staging`). Left in the queue: DMagic anomaly/asteroid/seismic modules; WBI arm and crane skipped by the owner. `docs/plans/1534-mod-support-queue.md`.
- [x] **Slim suit on the walking figure and the crew tiles** (plan 1469, 2026-11-04; continues 1454). The roster's `suit = Slim` now picks `kerbalEVA_SlimSuitMale/Female` for a person outside (247 nodes, 86 clips, built in 34 ms; no pool or warm-up) and the slim in-cockpit rig for the Crew panel and Astronaut Complex portraits (`CrewFigureLibrary.IsSlim`, suit-aware `Ready`/`Prefetch`/`Create`; `PERIAPSIS_CREW_SLIM=1` for pictures). Test: `CrewFigure348Tests` 11 of 11 (the two slim prefabs read, 86 clips, 0 unreadable slots); harness `eva` portraits and ground read by eye. Left: other rooms, switches and screens, the room-to-part turn, the unbound clips (stub `crew-iva-portraits`). `docs/plans/1469-crew-interior.md`.
- [x] **The room's navball: no white square, the flight ball's face and markers** (plan 1536, 2026-11-07). A room's navball prop stacked twelve marker quads at one rest spot and one had no texture (a white square; `plainFaces`: the only untextured drawn prop mesh, in the 18 of 23 rooms with a navball). They are hidden; the flight navball's nine symbols stand where the flight rule puts them (`IvaNavballRules`) and the ball wears the flight shader (plan 1527, `to_flight` axes matrix). Switches, guards and the monitor are `internalGeneric` with no animation and an own texture: nothing to add. Tests: `IvaNavballRulesTests` 8 of 8; harness `iva-gauges` (Mk1-3, climb): pose and marker error 0.00 degrees from global transforms, 0 prop quads drawn, 3 of 9 markers shown, 0 problems; `iva-spaces` 23 of 23 rooms with no textureless drawn prop mesh. Left: other rooms, the room-to-part turn, the unbound clips (stub `crew-iva-portraits`). `docs/plans/1536-crew-interior-props.md`.
- [x] **Mods window scales with the screen** (plan 1470, 2026-11-04). The start menu's mods page is half the viewport wide and its list grows to most of the height (254 px at 1280x720 as before, 654 px at 1924x1175, column 640 to 962), scrolling beyond; `UiKit.ViewportShare` is the helper. Harness `modlist -mod-filler 40` at both sizes, `version` passes. `docs/plans/1470-mod-window-size.md`.
- [x] **Install help on the mods page** (plan 1474, 2026-11-04). The start menu's mods page has a folded "How to install a mod" section: three steps, a note that Periapsis applies patches itself (no ModuleManager) and never runs plugins, how to turn a mod off, the live GameData path of the configured install in a read-only copyable field, and an Open mods folder button (`ExternalOpen`, stubbed in scripted runs). Nine keys in seven languages. Harness `modlist` (also `-mod-filler 40`, 1280x720 and 1924x1175) checks the lines, the field, the button and the page inside the window with the help open. `docs/plans/1474-mods-page-install-help.md`.
- [x] **DMagic Orbital Science's science modules** (plan 1476, 2026-11-04; owner: "we should support those science modules"; rules `[P]` from the mod's published source on GitHub, no DLL opened). 12 experiment modules registered as stock equivalents (a stock experiment with the shared keys plus a deploy clip) and 2 readout-only modules; the mod's situation rules ride on a `periapsisRule` key (recon scope 5 and SIGINT 10 times the space threshold, bathymetry splashed/in space high with a `Shallow` biome, bio drill body list, `customFailMessage` as the refusal). Modded copy: **31 of 36 loaded DMagic parts work, 0 before** (43 `PART`s in the folder; the 7 `dmUS2*` parts need Universal Storage 2 and never load); 33 experiment modules, each naming an experiment the mod defines. Left: `DMAnomalyScanner` (1 part), `DMAsteroidScanner` (3), `DMSeismicHammer` (1), `DMSeismicSensor` (1); DMagic's contract types out of scope. Tests `DMagicScienceTests` (4 quick, 3 install-tier: pad run, high-orbit refusal and run, recon scope), harness `science -science-script dmagic` (6 of 6). `docs/plans/1476-dmagic-science.md`.
- [x] **Parts that cannot be the first part** (plan 1475, 2026-11-04). The eighth, optional field of `attachRules` is allowRoot; `PartDefinition.AllowRoot` reads it (true when absent). 6 of 571 parts with the key in the reference install have it 0 (the six landing gears; the other 565 have five fields), and 6 of 1505 in the mod copy (the same six). A catalogue pick or subassembly of such a part on an empty craft, and the Re-root tool on one, are refused with the status line "Cannot be the first part on a vessel." (the original's wording, `#autoLOC_124050`; `#PERI_ed_cannot_be_the_first_part` in seven languages). allowDock and allowRotate are not read (nothing known to depend on them). Tests: `AttachRulesAllowRootTests` (9), `EditorAllowRootTests`, harness `editor-tools` step `AddToolsAllowRoot`. `docs/plans/1475-allow-root-attach-rule.md`.
- [x] **Editor part hover: raw names, mod line, card look, engines in tanks** (plan 1471, 2026-11-04). Any `#` word is a localization tag (a mod's `#FTP-...-titl` key was not): parts showing a raw name 48 of 591 before, 0 after (modded copy). A part's hover names its mod (`Stock`, the `.version` name, or the folder) and is a card (`PartInfoCardView`: title, dim mod line, label/value rows, notes), also beside a placed part; 31 keys in 7 languages. `category = Propulsion` with an engine module lists under Engine (38 of 75 in the owner's full mod set; stock 47 stay tanks); numeric `category = 2` reads as Structural (28 HX parts, were Other); raw names 399 of 1,239 before, 0 after. `docs/plans/1471-editor-part-hover.md`.
- [x] **RCS model emitters rebuilt every frame** (plan 1478, 2026-11-04). A one-part Near Future pod took 41 to 59 ms a frame (stock pod 5.7): the session hands a new RCS thruster list every physics step and `RcsPuffNodes` rebuilt 48 particle nodes from it each frame (14,400 builds in 600 frames). Nodes are kept while the layout is unchanged: `command-ppd-1` 49.1 and 41.2 to 7.2 ms, `command-25-1` 59.4 to 8.6, stock pod 5.7 and 6.9; 79 cfg files in the modded copy share the module. The `rcs` harness now reads the emitter nodes' own state. Open: net push of right and up not perpendicular on this pod (dot 0.71).
- [x] **Mods help click, icon controls, wing lift** (plan 1479, 2026-11-04). Real mouse clicks (hover, press, release through the viewport) now drive the mods page checks: the help header and Open mods folder worked at 1152x648 and 2560x1440, from both routes, so no overlay eats the click; the section now folds before the click sound and guards it (a throwing sound left it shut), checked with a throwing sound. `UiKit.GlyphButton`: catalogue sort direction is an arrow and Show hidden parts an eye in the sort row (list gets its height back). Part card lists Relative wing area (and control surface portion, deflection, actuator speed), 4 keys in 7 languages. AGENTS.md rule: compact controls are icons. Owner cause not reproduced, see plan.
- [x] **RCS nozzle directions lost the model mirror** (plan 1480, 2026-11-04). The net push of right and up was not perpendicular (dot 0.71) on Near Future pod `command-ppd-1`: its model repeats 3-nozzle clusters under parents with negative scale, and `RcsData` carried only rotations to each nozzle, so mirrored copies pushed the unmirrored way (no nozzle pushed -Y or +X). Directions now go through every link's scale and rotation (`RcsData.DirectionsFromModel`): 10 of 74 RCS parts in the modded copy change (pods and an NF block), 0 of 8 stock; `-harness rcs -site orbit` passes on `command-ppd-1` and `Kerbal 2`. Closes the open item of plan 1478.
- [x] **Map lock notices instead of a standing line; scan map from the station opens on the home body** (plan 1482, 2026-11-04). The map caption no longer carries the Tracking Station upgrade lines (they ran under and over the hold-button column); a click on the vessel's path with patched conics or nodes locked posts one toast ("Locked on the map - Manoeuvre nodes need Tracking Station and Mission Control at level 2 (now 1 and 1)", the level that opens patched conics in the message log), at most once per 6 s, and the disabled Add node button keeps its tooltip; keys in 7 languages. The caption pill now clears the hold-button column. The station's scan map starts on the home body. `-harness map` phase `locknotice` passes at 1280x720 and 1920x1080 (one notice for two clicks); quick tier green.
- [x] **Fixed physics tick** (plan 1485, 2026-11-05; owner: "Physics should never be tied to framerate. Physics should be on its own tick. Make it a global config, 50 Hz is a good start."). `PhysicsTick`/`PhysicsSettings` (20 to 200 Hz, default 50, settings drop-down 30/50/60/100/120 on the General page in 7 languages, `-physics-hz`, applies at the next flight start), `PhysicsClock` in the session (`StepFrame`; cap 0.1 s a frame; physics warp hybrid: N ticks, then stretched to 2x, then slowed; `PhysicsTicksStretched`/`PhysicsTimeSlowed`/`PhysicsActualRate` exposed for plan 1486), stage press latched across zero-tick frames, `PoseBlend` drawing between the last two ticks, harness on the 50 Hz tick. 30, 60, 144 and 300 fps end in the identical state (exact, 250 ticks); `-harness tick-smooth` p95 frame-to-frame speed change 0.0002 to 0.0004 at 30, 60 and uncapped fps (0.4 to 0.7 with `-no-blend`), ut/real 0.99 to 1.00. Per-tick `CaptureFrame` caching (slice 4) dropped: `capture-frame` is about 0.1 ms. Tests: 43 new (`PhysicsClockTests`, `FixedTickFlightTests`, `PoseBlendTests`, `PhysicsSettingsTests`).
- [x] **Tick health on the warp and date marker** (plan 1486, 2026-11-05; owner: yellow while ticks are stretched, red when time runs slow, tooltip actual against chosen rate). `TickHealthFilter` (pure, worse shows at once, better after 0.5 s), date and warp texts in `UiTheme.Warning`/`Danger`, status-panel tooltip in 7 languages, nodes written only on a change. `-harness warp -site orbit -tick-health`: normal at 1x, stretched at 5x with 30 ms frames (4.4x of 5x), slowed at 5x with 60 ms frames (3.4x of 5x), red held 0.3 s after return and normal by 0.9 s; 4 of 4 phases pass, 3 photos. Tests: 11 new (`TickHealthFilterTests`); quick tier Data 1250, Sim 5578 passed.
- [x] **Sharp navball** (plan 1490, 2026-11-06; owner: the navball is very blurry). Two causes: the install's colour map is 512 x 256 DXT (about 256 texels across the visible hemisphere), and the ball was rendered at the unscaled size and then enlarged by the control scale (plan 436) and the UI scale. Now the ball viewport is `design side x (control scale x window stretch)` pixels (218 px at UI 100 %, 327 px at 150 %, 0.998 of the ball's on-screen diameter), anisotropic 16x, shown 1:1; and the map is our own: `NavballTextureGenerator` (`sim/Presentation`, pure) draws 2048 x 1024 RGBA, mipmapped, on a worker thread in about 60 ms (sky and ground colours sampled from the install's map, nothing else of it used; own stroke font; pitch ladder every 10 degrees, heading ticks every 10 and 30, numbers, N/E/S/W, pole rings). UV rule measured from the mesh's vertices (u = atan2(x, -z) / 2 pi, v = 0.5 + asin(y) / pi). Settings > General "Navball picture" (sharp by default, or the original texture; 7 languages). Harness `-harness navball -site pad` with `PERIAPSIS_NAVBALL_LOOK=1`: six attitudes, the printed heading and pitch under the reticle within 0.6 degree of `NavReference.HeadingPitchRoll` in 6 of 6 for each of the four runs (original and sharp at UI 100 % and 150 %). Tests: `NavballTextureGeneratorTests` (11). The pad check's `rimFitOk` is false on `origin/main` too (not from this change).
- [x] **Dynamic physics rate** (plan 1494, 2026-11-05; owner: 50 Hz kills performance on this laptop). Two settings, high 30 Hz and low 10 Hz (5 to 120 Hz, low never above high, equal = fixed; `-physics-hz`, `-physics-hz-high`, `-physics-hz-low`; General page, 7 languages); the single 1485 rate is replaced. `PhysicsRateSelector`/`PhysicsRateGovernor`: high on surface contact, a near descent, another craft within 200 m, atmosphere, RCS, staging, input, engine spool, hover; up at once, down after 3 s. Measured (600-part craft, pad, per frame): simulation 1.7 ms at 30 Hz, 5.7 ms at 50 Hz, baseline before 1485 2.5 ms; 1485 added nothing beyond the ticks. Aeris 4A to Mach 1 at 30, 50 and dynamic: time to 100 m/s 12.45, 12.43, 12.51 s, no bounce; lift-off 153.5, 153.7, 153.5 m/s (5 Hz 155.5); SAS settles in 2.8 s at 50 Hz, 3.2 s at 5 Hz; a 25 s vacuum burn at 10 Hz is 0.012 % from fixed 50 Hz. New `-harness physics-rate`. Tests: `DynamicPhysicsRateTests`, `DynamicPhysicsRateFlightTests`.
- [x] **Burning large craft allocates 86 % less** (plan 1504, 2026-11-06; follows 1487). `-harness launch` with the 601-part craft: 4203 KiB a frame down to 584, GC collections in 900 frames 1202 down to 473 (gen0), pause 2.7 down to 0.7 ms, `session-step` 14.1 and 8.4 down to 6.6 ms, `hud-update` 3.1 and 2.3 down to 1.2, `hud.twr` and `hud.fuel-fraction` 0.84 and 0.75 down to 0.06 and 0.13, `capture-frame` 0.79 down to 0.24 (before and after run in turn). Causes: one tank-array copy per thruster group's drain (2.4 MB a frame; `ResourceInventory.DrainBatch`), `BuildThrusterGroups` called 3.7 times a frame with equal inputs (kept per thread, compared by value), the 601 render parts rebuilt every frame (kept while their inputs stand still), a config walk per engine per tick (`TryReadMultiMode`), the stage analysis's descendant sets. Tests `DrainBatchTests`, `ThrusterGroupMemoTests`, `RenderPartsMemoTests` (each kept path equals a fresh computation); quick tier and 765 install-backed tests green, 0 warnings.
- [x] **Tour scenario reads frame times with vsync off at every step** (plan 1497, 2026-11-06). The failing "hub after the tour is 333 %" was the measurement: the tracking station re-applied the player's vsync (flat 16.67 ms at 3 draw calls); the build before plan 1487 failed the same way (366 %). `TourCheck.Sample` now disables vsync at each sample; 1487 is not slower than its predecessor.
- [x] **Moving robotics raise the physics rate** (plan 1495, 2026-11-06; owner). New `PhysicsRateReason.Robotics`: high rate while a servo moved in the last step or a rotor spins, read from two flags the servo and rotor steps already compute (no scan); same governor (up at once, down 3 s after). Tests: selector case, hinge swing in vacuum (high while moving, low 3 s after).
- [x] **Per-frame CPU audit** (plan 1487, 2026-11-06; owner: "keeping cpu time low is a high priority, most players have modest computers"). Measured `pad-idle` (73 and 601 parts), `launch`, `map`, `editor-perf` and the hub by scope, before and after on a baseline worktree. Fixed: the editor camera's wall casts every frame (10 to 12 ms with a 601-part craft; editor idle wall frame 18 to 22 ms down to 7.3 to 7.7, pointer sweep 21 to 11), the craft posed every frame behind the open map (601 parts: map scenario `pose-nodes` 67.5 down to 6.8 ms, wall frame 79 to 22; now five times a second), the heat and ablator maps rebuilt every frame (`ThermalReadoutsVersion`), the navball's multisampled world redrawn when nothing in it changed, launch clamps' per-frame tests and failed ground probes, 601 `Visible` reads a frame. Pad flight with 601 parts moved inside the machine's noise; stock-craft flight is engine-bound (our scopes 3 to 5 ms). Left (numbers in the plan): sim-side allocation of a burning big craft (4.3 MB a frame), `pn.bodies`, the HUD snapshot over 600 parts, hover outline. `ThermalReadoutsVersionTests` (2); quick tier green.
- [x] **Mod compatibility page** (plan 1477, 2026-11-04; owner: "add to documentation which mods we have tested and what their status is"). `docs/43-mod-compatibility.md`: one row per mod folder of the test copy (30 folders: Works 10, Works with gaps 13, Broken 1, Not loaded 6; 912 parts, 160 with a module that has no behaviour) with version, status, parts, unsupported modules, open bugs and plans, plus the dependency rule (popular mods first, dependencies only as far as they use them). The counts come from `ModCompatibilityDoc.Census` and are rewritten or checked by `tools/modding-doc.ps1 -Mods <copy-root>`; `ModCompatibilityDocTests` (5 install-free, 1 with `PERIAPSIS_MOD_CORPUS`). Plan 1472 bugs listed as open.
- [x] **Landed hull casts reused** (plan 1481, 2026-11-04). The ground-contact solve cast one ray per hull point every step even for a craft standing still (1.25 to 1.77 ms of a 6.5 ms pad frame; the Mk3B pod has more hull points than a stock pod). `HullPlaneCache` reuses the planes while the craft is within 0.5 mm, slower than 0.02 m/s and under 10 steps old: `gc.solve` 1.3 to 1.8 ms to 0.15 to 0.18 ms, `command-25-1` 7.5 to 5.3 ms, `mk1pod_v2` 6.5 to 5.3 ms (3 runs each). AGENTS.md: per-frame CPU rule.
- [x] **Part limit built over like the mass; name field clears only the default** (plan 1483, 2026-11-04). The building's part limit no longer stops a placement (removed `GrowthGuard`, `RefusesGrowth`, `PartLimitNote`): the count shows in the danger colour while over and the launch is refused with the existing limit message, as for the mass. The craft name field clears on click only when it holds "Untitled Space Craft"; Escape or focus lost without typing restores the name, Enter or typing keeps it. Harness `facilities` (34/33 placed, launch refused) and `editor-tools` (real mouse and key events) pass; quick tier 1217 + 5519 passed.
- [x] **Assist hold through a landed warp; launch-window NOW; pad warp refusal** (plan 1489, 2026-11-05). The contact path's warp hold carried the attitude body-fixed but not the stability hold, so after 900 s at 10x the hold was 15.05 degrees behind and a stock rocket without clamps lifted off 15.2 degrees from vertical; `HoldOnSurface` now re-captures a hold-current target from the landed craft's attitude (Kerbal 1 and Kerbal X: 0.15 and 0.13 degrees). `PadRendezvous` no longer says "now" within 0.5 degrees (about 3 s early): only when the exact crossing is within 1 s, the window placed at the crossing; the phase shows one decimal within 5 degrees of the needed angle. The "inside the atmosphere" refusal on the pad was not reproduced (repeated warps, save and load, three craft); recorded in the plan. Harness `padtarget` phase `padWarpHold` passes.
- [x] **Modded part visuals** (plan 1472, 2026-11-04). Sixteen owner reports on the CKAN mod set came down to nine general causes, counted on the modded copy (parts of 1,428): a mesh on an object with no renderer was drawn (38 parts, 179 meshes; none in stock models), a collision mesh used up the material list (25), a per-vertex int array inside a mesh stopped the reader (1, the Cheetah: all 2,509 `.mu` parse), a variant naming the model's root hid the part (7, HECS2 among them), ReStock's depth-mask placeholder drew a blue disc (49), a part with no model key had none (1), the editor never put glow materials at rest (116), the ReStock chutes' bones were not posed (5), a colour changer's plural `includedRenderers` was not read so shrouds became additive black planes (27 use it, 19 lost surfaces: the Pug). Harness `editor-part-mods -mods-shots a,b+c` (new) and `chute` pictures before and after; 4 new tests, quick tier green. Open items in known-bugs. `docs/plans/1472-modded-part-visuals.md`.
- [x] **Small fixes batch** (plan 1488, 2026-11-05). Tourists get no experience (recovery line, log, contract award); window reset moved to Settings; trash icon deletes a saved craft (file and thumbnail, confirmed, stock not deletable); hub: messages and contracts draw above building windows and the right-hand row is above and clear of them; R&D labels wrap once at the reference zoom and lines have one snapped pixel width (zoom sweep: border ink 2.5 at every zoom); EVA report contracts show no redundant or raw experiment row; a blocked hatch keeps the person inside with a toast; station and base offers judged by unlocked parts only (a part lent for a test contract no longer counts) and need an unlocked seat; part counter counts attached parts only; flags, fixtures and landed craft follow the pad surface on an upgrade or load; pinned Apply, Reset and Clear rows in Settings; Settings on the main menu; default UI scale from the display (100 to 150 percent, never over a stored choice). Harness `settings-menu` (new) at 1152x648 and 1920x1080 and `tech` pass; quick tier green. `docs/plans/1488-small-fixes.md`.
- [x] **EVA crew stand and walk on craft** (plan 1492, 2026-11-05; owner: a person put out on a rover's roof slid and wedged between the tanks). The person's ground was only terrain and the site's paving; a craft's parts were walls. `PartSurfaceProbe` (`sim/Physics`) adds the part boxes of nearby craft held on the ground or rolling on it to the person's ground cast: a face no higher than 0.4 m over their feet is ground, a face over the 45 degree slope limit slides them, resting on an edge (a gap narrower than they are) stands them, and a craft that moves carries them (its body-fixed velocity). A person wedged with no ground can jump out. Falling craft are no floor (the chute tests caught that). Tests: `EvaPartGround1492Tests` 11 (stand, walk 7 m and off the end, boarding, carried by a craft rolling 3 m/s with 0.002 to 0.15 m drift, slope 0/30/44 hold and 60/80 slide, step-up limit, nearest of ground and part, wedge jump-out); `-harness eva -eva-script roof` (Crater Crawler, `PERIAPSIS_EVA_ROOF_ROLL=1` for the moving one): all steps ok, carried drift 0.002 m. Cost: `eva.ground-probe` 0.09 to 0.17 ms per frame (terrain cast included).
- [x] **Resolution through Apply, EVA out of a floating craft** (plan 1493, 2026-11-05; owner: "we do not need a tick and a keep for resolution, this is not an OS"). Settings, Graphics: a resolution pick is staged like the other display rows and the pinned Apply button resizes the window and stores it; the Keep/Revert countdown prompt, `RevertCountdown`, `ResolutionRules.RevertCountdownSeconds`/`CountdownLabelSeconds` and 5 strings x 7 languages are gone. Plan 1488's "hatch obstructed" check no longer counts the deep-water sea plane as ground (`EvaExitBlocked`, same test as the person's step): `EvaFloatingPlaneTests` and `EvaHatchDownWater494Tests` (3 tests) pass again, `Airlock362Tests` (hatch against ground refused) still passes. Harness `settings`: pick leaves window and file unchanged, Apply resizes to 1920x1200 and stores it; `settings-menu` passes.
- [x] **Parachute night lighting; deploy puffs not reproduced** (plan 1491, 2026-11-05). The canopy was lit, by an ambient that never went down at night (one constant colour at energy 1.0): a pale canopy kept 59 % of its daylight luminance at night (0.28 of 0.48, dome centre, harness picture), the dark pod 44 %. The flight ambient now follows the sun (`AtmosphereRules.AmbientEnergy`, night share 0.18 `[H]`; map view keeps full): canopy 0.11 at night against 0.42 by day, pod 0.016 against 0.18. The deploy puffs of the report have no source: the five stock chute configs have no `EFFECTS` and no emitter model, the head draws no chute effect, and a real descent on the stock install and on the modded copy (ReStock chute) shows no emitting particle system and no puff in 8 pictures per run; kept open in known-bugs with what is needed. Harness `chute` with `PERIAPSIS_CHUTE_LOOK=1|descent` (side and behind pictures 1 s and 5 s after each stage, canopy and pod luminance, scene census); `AmbientEnergyTests`; quick tier 1,240 Data and 5,536 Sim green. `docs/plans/1491-chute-visuals.md`.
- [x] **Firespitter modules; the wheel collider chunk** (plan 1484, 2026-11-05; owner: "Biplane Engine doesn't act like an engine, it is not stageable and not activateable", "the wheel is turned wrong relative to the hub", Firespitter is a top-ten mod). `FSengine`, `FSplanePropellerSpinner`, `FSalternator`, `FSwheel` map to stock engine, alternator and wheel nodes (`FirespitterModules`), plus 7 editor/window-only modules accepted: 11 of the pack's 38 module names, 59 of 83 parts had an unsupported module before, 57 after (the rest: texture and mesh switches 18+2+1, sounds 13, thrust-transform switch 8, atmospheric nerf 8, floats 6, hand crank 5, part turner 5, wings 8, propeller tweak 4 and 15 more names of 1 to 3 parts; the table is in the plan). The engine keeps its own rotor model (`StockEngineSpec.Rpm`, `FsRpm`, `_engineRpm`): 15 s to wind up by itself, thrust = throttle x throttle curve x rotor share. **The wheel bug was the model reader's:** the wheel collider chunk (tag 29) is 80 bytes, not 84, the 4 bytes after it are the object's own close marker, so the siblings of a collider were read as its children, in 24 of 24 collider chunks of the 2,509 modded-copy files and 6 mis-nested models (GearSmall, GearLarge, GearFree, a rover wheel, a landing leg, the biplane gear); the tyre then sat 90 degrees from the hub, and plan 236's collider-pose rule was a patch over it (now a no-op). A Firespitter wheel's radius (0.55 m), travel and suspension direction (the collider's own down: the part's -Z on the biplane gear) come from the collider chunk; `WheelSpec.SuspensionAxisLocal`, `SpinAboutZ`, `SpinScale`. Tests: 15 `FirespitterModuleTests` + 6 `FirespitterFlightTests` (the biplane in a session: rotor 0.4667 after 7 s, 6253 N at half throttle against 6000 N published, 0.1032 units of fuel in 10 s against 0.1044), `WheelColliderPoseTests` corrected, quick tier Data 1244 and Sim 5606 passed, 0 warnings. Harness `firespitter -site runway -craft tools/bench/firespitter-biplane.craft` (modded copy): engine staged at 1 s, rotor 0.468 at 8 s (published 0.467), full at 17 s, no thrust before the throttle, propeller turned 17,857 degrees with blur copies shown, the biplane rolled 64 m to 13.9 m/s, wheel mesh turned 2,893 degrees (2,216 from the roll), fuel burned; side pictures of the gear (`firespitter-gear-rest.png`) show tyre and hub coaxial. `docs/43` Firespitter row now Works with gaps, `docs/02` section 8.8 row 29 corrected, `known-bugs.md` gear item deleted.
- [x] **Modded fuel duct and strut place with one end** (plan 1496, 2026-11-05; owner: game-breaking). ReStock replaces the stock `CModuleLinkedMesh` of `fuelLine` and `strutConnector` with `ModuleRestockLinkedMesh` (same keys, new transform names); compound-part recognition matched only the stock name, so the patched part was a static part with no second end. `LinkedMeshData.IsLinkedMeshModule` accepts both, used by the transform-name read and `PartStagingEligibility`; plans 1472 and 1484 were not the cause. Part tile tooltip no longer lists the entry cost of an unlocked part. Tests: `ModdedCompoundPartTests` (stock and patched). Owner tests placement in the game (no harness photos, owner's call).
- [x] **DMagic Universal Storage parts draw their models** (plan 2280, 2026-12-11; owner: 13 parts drew the placeholder cube). Their first `MODEL` names a wedge model of a mod the install lacks; their own model is the next block and exists. The resolver, the extra blocks, the placement and the texture lines now take the first block whose file exists: 0 of 13 drawn before, 13 of 13 after (`-mods-shots`; the pictures are in temporary folders, named in the plan). `docs/plans/2280-dmagic-part-models.md`.
- [ ] **Modded fuel duct stretches again** (plan 2073, 2026-11-26; owner regression of plan 1496). Plan 1728 removed the ReStock alias, so the patched duct was a static part again. Recognition now also reads the transform keys (`LinkedMeshData.IsLinkedMeshNode`). Breaking commit `48752cdd` is on the experimental branch only. Open: the editor harness and before/after pictures (no Godot editor binary on the machine). Tests: `ModdedCompoundPartTests`.
- [x] **ReStock launch clamp, end caps, clamps outside the limits** (plan 1513, 2026-11-06). `ModuleRestockLaunchClamp` is recognised like `LaunchClamp` (cost, staging, craft writer, deploy data); linked-mesh caps turn with the line; clamps no longer count in the editor part count, mass or the launch limits (cost stays). Tests: `LaunchClampLimitsTests`. Replaced-module list in the plan. Owner checks in game.
- [x] **Mod support per mod under `mods/`, first slice** (plan 1522, 2026-11-07; ADR-019). Registry in the core (`IPeriapsisMod`, `ModPlugins`, `ModuleFamilies`), `mods/Mods.props` as the one project list, DMagic's modules moved to `mods/DMagic/Sim`, ReStock's clamp and linked-mesh modules as aliases in `mods/ReStock/Sim/Aliases.cs`. No behaviour change: quick tier Data 1300 and Sim 5766 passed; mod, DMagic, Firespitter, Aeronautics, clamp, fuel line, staging tests passed with the install and the mod copy (0 skipped); sim and godot 0 warnings. Left (Firespitter and the rest): `backlog/mods-folder-restructure.md`.
- [x] **Mod support per mod under `mods/`, second slice** (plan 1525, 2026-11-07; ADR-019). Plan 1464's `AeronauticsModules` split into `mods/WBI/Sim`, `mods/AnimatedIntakes/Sim` and `mods/SCANsat/Sim` (resource display); `DepthMaskData` moved to `mods/ReStock/Sim`; generic core hooks `ClimbHold`, `ReadsScanWhenLanded`, `IPeriapsisMod.HiddenObjects` and `ModuleNotes` (each mod's modding-surface rows); the five mod projects are in `Periapsis.sln`. No behaviour change: quick tier Data 1304 (2 `PatchOracle669Tests` fail on `origin/main` too) and Sim 5767 passed; 89 Sim and 12 Data mod tests passed with the install and mod copy; `editor-catalogue` harness gives the same result as `origin/main`; 0 warnings. Firespitter left (hooks not generic yet): `backlog/mods-folder-restructure.md`.
- [x] **Firespitter into `mods/Firespitter/Sim`** (plan 1531, 2026-11-07; ADR-019). Core hooks made generic (`EngineRotor`, `WheelModelKeys`/`WheelModelGeometry`, `PropSpinSpec.FollowsEngineRotor`, `IPeriapsisMod.ResolvePartModels`), then the modules, the wheel collider reader and the doc rows moved with a `FirespitterMod`. No behaviour change (numbers in the plan's Outcome). Left: the `firespitter` harness (needs the `Head/` mechanism): `backlog/mods-folder-restructure.md`.
- [x] **Mod `Head/` projects and the next families into `mods/`** (plan 1532, 2026-11-07; ADR-019). The head-side registry (`IPeriapsisModHead`, `ModHeads`, `mods/Heads.props`, Godot host `ModHarnessHost`): the `firespitter` scenario is in `mods/Firespitter/Head`, the `dmagic` science script in `mods/DMagic/Head`; SCANsat scanner and experiment (hooks `ReadsScanInFlight`, `StoppedFlag`, `ScanScienceModuleDefinition`), SystemHeat modules and the Near Future state drivers got their own projects; `IPeriapsisMod.CompatibilityNotes`; the DMagic science rules left `ScienceModuleRules`. No behaviour change (numbers in the plan's Outcome). Left: `backlog/mods-folder-restructure.md`.
- [x] **Mods folder restructure finished** (plan 1533, 2026-11-07; ADR-019). The rest of Near Future (curved solar panel with the generic `PanelTransformFan`, discharge capacitor, variable engines, advanced colour changer) and the antenna feed family (session hook `IFeedModel`/`FeedModels`) moved to `mods/NearFuture/Sim`; generic hooks `ReadsFeed`, `PanelTransformName`, `IsEngine`, `DeploysLike` replaced the last literal mod module names in the core; the heat loop namespace is `HeatLoops`; the `NearFuture*` compatibility rows moved to the mod. What stays in the core is listed in ADR-019; the backlog stub is deleted. No behaviour change (numbers in the plan's Outcome).
- [x] **Gimbal range in engine details, clamps out of the size readout, warp stop before a launch window** (plan 1514, 2026-11-06). The engine card and the flight part window show the gimbal range ("0°" when fixed, X / Y when they differ); a launch clamp part's mesh no longer counts in the craft size readout or limits; warp to a pad launch window drops to 1x with the manoeuvre-burn rule (`WarpStopDue`). Tests: `PartInfoLines554Tests`, `PadWarpAndLaunchWindow1489Tests`.
- [x] **Hub frame-time breakdown and a settings window that keeps its width** (plan 1498, 2026-11-06; owner). Hub at Medium, shadows 5000 m, 1920x1080 is GPU-bound: wall 9.3 to 9.5 ms, GPU 7.0 to 7.6, render CPU 2.4 to 2.9, our scopes 0.75; 883 draw calls, 964 k primitives. Terrain geometry and raster is about 80 % of the GPU (home body hidden: 0.20), the opaque pass is 60 %, shadows cost 0.2 ms (5000 vs 1000 m equal); suggestions in the plan. Settings > General notes now wrap (the window was about 1740 px wide, off screen at 1152x648; now 692 px); `SettingsMenuCheck` holds the width; `-tour-shadow-distance` on `tour`.
- [x] **Terrain ground shader cost** (plan 1502, 2026-11-06; owner). Badlands 300 m (Medium, 1080p): the cost is the procedural ground block's ALU plus the detail lookups together (each alone a few ms; both off = the plain material), not the detail textures alone; the ground bake rejects snowy chunks (131 of 160 eligible in that view). Detail lookups made cheaper (planes under 0.08 weight dropped, fine second lookup within 400 m, coarse one lookup): about 1.0 to 1.4 ms of 9 (A/B in one process, 20th percentile), same look. Harness: `PERIAPSIS_LOOK_VARIANTS`, `fine_on`/`coarse_on`/`ground_on`, bake wait and stats in bodylook. Vertex-evaluated octaves, snowy-chunk bake, airless-body bake left to a next plan; tonemap pass is Godot's resolve, nothing to switch off.
- [x] **The mouse wheel never changes a value** (plan 1500, 2026-11-06; owner). Scrolling Settings moved the sliders under the pointer. `WheelGuard` (installed once at boot) sets every `Slider` to `Scrollable = false` and sends a `SpinBox` or `OptionButton` wheel to the nearest `ScrollContainer`, game-wide. `SettingsMenuCheck`: three notches over a slider leave 0.24 at 0.24 and scroll the page 42 to 244; all 8 sliders ignore the wheel.
- [x] **Shadow distance moves in 500 m steps** (plan 1501, 2026-11-06; owner). `GraphicsSettings.ClampShadowDistance` snaps to 500 m and clamps to 500..50000 m, so the slider, a loaded file and the sun all hold multiples of 500; the slider handle rests on the step. `ShadowDistance_AlwaysSnapsToMultiplesOf500`.
- [x] **Terrain level of detail and culling** (plan 1499, 2026-11-06; owner: "improve everything we can without losing fidelity"). Horizon cull of drawn terrain and water chunks (a ball inside the ground as occluder, rigorously conservative; 23 to 46 chunks hidden per view), water on 16 x 16 and 8 x 8 grids where the sag is under 0.25 m, a screen-space split rule (Low 40 / Medium 32 / High 24 px, camera fov and viewport height, hysteresis, 1 km near guard) and index decimation of drawn chunks to the preset's spacing (the 2:1 balance fixed the chunk count, so triangles had to go per chunk). Medium 1920x1080 main-viewport primitives: badlands 300 m 628 -> 490 k, 10 km 501 -> 457 k, along the range 457 -> 389 k, airless 300 m 399 -> 256 k, pad 654 -> 479 k; flight and hysteresis: 4 chunk changes in 1 km (legacy 15), 0 per swing cycle (legacy 15). Several plan triangle targets not met (the no-terrain scene is 331 k); the ground shader stays the cost at 300 m. `-harness terrain-lod`, `PERIAPSIS_TERRAIN_LOD=legacy`, `PERIAPSIS_TERRAIN_CULL=off`, `PERIAPSIS_TERRAIN_DECIMATE=off`.
- [x] **Hub render cost** (plan 1503, 2026-11-06; owner). Water chunks wholly beyond 1.6 km of a camera above the sea draw with an opaque material (same fragment code with the far look, depth-texture read and alpha dropped; the transparent one fades to it between 0.8 and 1.6 km, so no pop): 85 of 86 hub water chunks, picture identical to the baseline (mean difference 0.004 / 255). A non-focus atmosphere shell under one pixel wide is not drawn (hub: 5 shells of 65 k triangles down to 1; primitives 826,529 to 694,433). Hub High preset 1080p, three pairs: GPU 26.6 to 25.5 ms (about 4 %), frame 30.6 to 28.3 ms (7 %) on a loaded laptop iGPU. Ground bake already covers 117 of 126 eligible hub chunks (9 snowy); buildings are about 180 k triangles (22 % of primitives), a screen-size LOD proposed, not built.
- [x] **Other objects' orbit lines are not clickable** (plan 1506, 2026-11-06; owner, as the original). A click on an overlapping orbit line (the moon's under the rescue craft's) no longer targets the moon: only the current target's line picks (its menu clears the target); the own line still adds a node; targeting goes through markers and menus. The pad launch countdown lines get the shared black world outline. Targeting harness 0 failures.
- [x] **Loading time** (plan 1505, 2026-11-06). Measured start to menu, menu to space centre, space centre to editor, editor to flight on the stock install and a modded copy (`-harness loading`). The install-data read the hub waits for was one core: `PartHullPoints` (8.2 of 9.1 s stock; now parallel over parts, vertices deduplicated, blocks of 32 skipped when their box cannot reach the best dot: identical points, `PartHullPointsTests`), the modded drag cubes (700 parts, parallel, flat triangle array, vertices carried once) and a wait for the drag-cube table before any model read (now only the mesh boxes wait). Part-model read from the menu: stock 9 to 17 -> 3 s, modded 57 to 67 -> 13.5 s; modded new-game hub 49 to 62 -> 14 to 15 s, stock 15 to 20 -> 11 to 16 s (rest is first-frame shader compile, space-centre build, terrain). Editor: part pictures 4 a frame behind the loading screen (30 ms budget), 5 to 8.6 -> 3 to 4.5 s. Start to menu (2.2 to 3.8 s) and launch unchanged. A larger terrain upload budget behind the screen measured no gain and was dropped. Working set sampled 8.6 GB both before and after on stock, 8.2 -> 8.8 GB modded (noisy, shared machine).
- [x] **Hub `hub.pose` cost, steady window** (plan 1508, 2026-11-06). The 3.8 to 9 ms the hub read after plans 1499 to 1505 was loading, not steady work: plan 1505 shortened the load, so the relief bake, terrain build and colliders now run in the hub's first frames and fell inside the profile window (terrain settled after about 300 hub frames before, about 700 now). The hub profile window now starts when the terrain has settled and its bake is idle (`FrameProfiler.RestartWindow`; `[hub-prof]` and `[hub-hitch]` log lines). Steady `hub.pose` is 0.8 to 1.1 ms on both `4f3379b6` and main (9 runs each, alternated), no regression above the 0.1 ms noise. Removed the repeat of the horizon cull, water switch and decimation walk on the scheduler's forced once-a-second refresh, and a per-shell viewport read. Found, not changed: the hub never feeds the terrain its field of view, so the pixel split rule and decimation act in flight only (213 chunks before and after).
- [x] **`-harness manoeuvre` drag expectation** (plan 1507, 2026-11-06). "dragged Δv 512 vs 256" was a stale harness expectation (a frame of 1/60 s hard-coded; a harness frame is 1/30 s since plan 1485), not a game bug: the drag integrates by frame time and gives the same Δv at 10, 30, 60 and 144 fps (new test). Harness manoeuvre 0 failures.
- [x] **A load enters the space centre; only a quicksave resumes the flight** (plan 1511, 2026-11-06). Loading the running game (persistent save, autosaves) goes to the hub, a quicksave or named save resumes its flight (`LoadDestination.Decide`); a rescue contract's stranded person or craft is never made the active vessel by a load (`IsContractStranded` in `FlightResume`), and a save left with no flyable vessel enters the hub. Harness `pause` follows the rule.
- [x] **Building level of detail by screen size** (plan 1509, 2026-11-06). Godot's automatic mesh LOD (`ImporterMesh.GenerateLods`, `MeshLodThreshold` 2 px) on the space centre's facility meshes: hub primitives 694,433 to 638,669 (-8 %), GPU and frame time unchanged (frame +0.2 to 0.3 ms), 1.3 s build cost for 53 meshes, so it ships **off** (`PERIAPSIS_BUILDING_LOD=1`). The hub is bound by ground and fill, not building triangles.
- [x] **Mirror 2x on a part of a mirror pair goes to the opposite side (VAB)** (plan 1510, 2026-11-06). A thermometer pair placed with Mirror 2x on a side tank of a mirror pair of tanks put both on the near side (the carry onto the other tank reflected across the plane between the tanks); `CarryToSibling` now turns the primary a half turn about the vertical through the pair's midpoint (position and rotation: the first version took `OppositeTwin`'s rotation and was 45 degrees off in yaw), so it is front on one tank and back on the other, at any depth. As in the original, a part placed on a Mirror pair is forced to Mirror (symmetry bar shows it; Radial on Radial or ungrouped parents unchanged). `NestedMirror1510Tests` (16 cases, 3 deep, repeatability after hover/undo/redo), `-reflection nested` (drawn vertices of the copy against the half-turned primary); all symmetry, mirror, radial, twin, reflection and flip tests and harness modes pass.
- [x] **Smooth navball, north line, calmer 60 ring** (plan 1512, 2026-11-06). The navball ball and markers are drawn between the last two physics ticks with the 3D view's blend alpha (`NavballSmoother`, pure; slerp of attitude and every marker direction), so 10 Hz no longer steps them. The generated map has a north line (horizon to pole at heading 000, north colour) and every other number on the 60 ring. Tests: `NavballSmootherTests`, `NavballNorthLineTests`.
- [x] **Procedural navball lines and numbers** (plan 1527, 2026-11-07). The sharp ball is drawn by its own shader (`NavballShader`): sky and ground, horizon, pitch ladder, heading ticks, north line, pole ring and caps are analytic lines anti-aliased from the screen derivatives of longitude and latitude, and the numbers and letters are cut from a stroke-font distance field (`NavballTextureGenerator.GenerateGlyphField`, 14 glyphs, 1008 x 112, 8 bits), so nothing of a fixed-size picture is sampled. Direction symbols are made at 192 px (were 96) with anisotropic filtering. Same layout and colours; heading and pitch under the reticle still equal `HeadingPitchRoll` (error 0, six attitudes). Tests: `NavballGlyphFieldTests`.
- [x] **Rescue needs EVA; navball mode chip clickable; automatic mode holds in a burn** (plan 1515, 2026-11-06). No person rescue offered while the astronaut complex bars EVA (`[H]`, install states none); a locked rescue cancels/declines free; the mode chip cycles like the mode key; Auto keeps its mode while throttle, engine or RCS is active. Tests in Contracts609Tests, Targeting414Tests.
- [x] **Snowy terrain chunks use the ground bake** (plan 1516, 2026-11-07; owner). The plan-501 bake rejected every chunk with snow (badlands 300 m: 138 of 166 eligible, hub 9 of 126); a snowy chunk now also gets a 128 x 128 snow texture (ground at snow cover 1 plus the cover's argument; the ground texture holds cover 0) and the baked shader makes the cover per pixel from its own fine noise and mixes the two. Bake memory 53.3 to 66.7 MiB (not the 106 MiB of doubling; layer capacity 160 unchanged, 6 of 166 badlands chunks still over it). GPU, Medium 1080p, alternating with the base: badlands 300 m 10.06/10.65 to 9.37/9.79 ms, 10 km 9.15/9.41 to 7.89/8.95, mountains 300 m 10.33/10.32 to 9.35/9.47, 10 km 9.60/9.49 to 9.07/9.24, hub 7.09 to 7.05. Against the full shader: mountains 10 km 1.0 / 255 mean difference, badlands 300 m 3.9 (a constant 3 % redder offset that is the existing bake's colour, same with snow off). Worker time per snowy bake rises (hub 31.2 to 45.1 s for 131 to 138 bakes). Tests: `TerrainGroundBake501Tests`.
- [x] **Map-based bodies' ground is baked too** (plan 1524, 2026-11-07; owner). The moon and every body but the home one drew `macro_noise` (21 value-noise lookups), the coarse octaves, `body_look` and four crater lattices per pixel; `TerrainGroundBake.BakeAirlessChunk` now bakes them per chunk into the plan-501 arrays (ground: colour without tone, tone without the fine noise; second array 128 x 128: craters as `fresh + wall . sun` with the wall direction's east and north parts, so the bake does not depend on the time of day; a new `BakedAirlessShader`; the colour-map base reads are also skipped inside 20 km). Moon, GPU: 300 m Low 7.29 to 3.89 ms, 3 km Low 5.05 to 2.25 (the ground block's whole cost: the same view with it off is 3.6 and 2.2), Medium 8.46 to 4.61 and 6.53 to 3.94. Picture difference against the base 0.4 to 0.7 / 255 mean (p99.9 channel 7); home body picture identical. Bake memory 66.7 MiB while a map-based body's terrain is up (none before). 17 of 177 chunks at 300 m exceed the 160 layers. The coarse octaves per vertex were not done (nothing left for them to speed up). `ModPlugins` now loads mods into its own load context (every harness run under the Godot editor died at the part catalogue since plan 1522). Tests: `TerrainAirlessBakeTests`.
- [x] **Terrain ground-bake pool 160 to 192 layers** (plan 1526, 2026-11-07; owner decision). `TerrainBakeSystem.LayerCapacity` 192: the arrays are 80.0 MiB (was 66.7, +13.3 MiB a body with terrain up). Chunks baked at 300 m (`-harness bodylook`, 1920 x 1080, Medium, `-look-find Badlands`): home body 160 to 166 of 166 (dropped for layers 6 to 0); moon (`-look-body 6`, 1152 x 648, Low) 160 to 177 of 177 (17 to 0). GPU ms unchanged within noise (badlands 12.32, 12.33 against 12.27, 12.33; moon 2.83, 2.74 against 2.77, 2.72). No new tests (a constant); plan 1516's and 1524's open item closed.

- [x] **SCANsat contracts offered** (plan 1572, 2026-11-08). SCAN_Trivial never passed `PartUnlocked`: the unquoted hyphenated part names (`scansat-radar-poseidon-3b-1`) were read as differences; a bare word may now carry hyphens. DATA_EXPAND lists are a product and an offer tries combinations until one passes (Exceptional made 6 of 40 starts, now 20 of 20 with a qualifying body; Trivial 0 of 40, now 40 of 40). SCAN_Significant needs another planet orbited, as the pack states. `ConfigContractScansatOfferTests`.
- [x] **A part model's own root rotation is not applied** (plan 1588, 2026-11-08; owner: the FL-C1000 tank looked like Soviet-style side boosters lying down, its nodes "whacky"). ReStock's replacement model for that expansion tank has its root turned 90 degrees about Z; the loader applied it, so the tank lay along X with the stock nodes (config, unchanged) 3.7 m from where the ends were drawn. `ModelExtract.WithoutRootRotation` (through `ModelExtractCache` and the head's own part extracts) takes the root turn out of every part model; the evidence is in `docs/plans/1588-part-root-rotation.md` (corpus: 16 of 16 discriminating parts fit without it, 9 of 16 with it; 85 of 1,405 part models of the modded copy, 8 of 516 stock). The part card now says "Stock, art by ReStock" for a stock-folder part a mod redrew (`PartDefinition.ModelOrigin`).
- [x] **DMagic anomaly scanner, asteroid scanner and seismic hammer and pod** (plan 1596, 2026-11-09; rules `[P]` from the mod's published source, no DLL opened). Three generic rules (`near-anomaly`, `chord-scan`, `seismic-*`, `ScienceModuleRules.World.cs`) written by the four DMagic definitions: the anomaly scan files under the named place within 250 m, the asteroid scan is the share of a rock's width between two scanners on a craft that holds it, the seismic result is scaled by the pod and hammer score (`SeismicScore`, the mod's published formula). Modded copy: **36 of 36 loaded DMagic parts work (31 before)**, 0 unsupported modules; quick tests and `ScienceWorldRulesTests` pass; install test: the hammer alone files 24 (20 x 3 x 0.4). Not verified in a flight: an anomaly run inside 250 m, pods around a hammer, a scan through a held rock. `docs/plans/1596-dmagic-world-modules.md`.
- [x] **Native mod DLL layer, slice 1** (plan 1610, 2026-11-11, experimental branch `experimental-native-modssupport` only; ADR-020 accepted there). `modhost/Stubs` (stand-in `Assembly-CSharp`, `UnityEngine.CoreModule`/`AnimationModule`/`PhysicsModule`, unsigned 0.0.0.0 as mods bind), `modhost/Runtime` (load context, loader, `PERIAPSIS_MODHOST_NATIVE` off by default, world mirror, part host), `docs/analysis-tools/modsigs`. DMagic.dll loads with **20 part module classes, 4 addons, 13 of its types not loadable** (contracts, waypoints); the magnetometer boom run from the DLL matches the native port on 8 of 8 fields compared, the run event label, subject `magScan@...SrfLandedLaunchPad`, 4 Mits, transmit 1, deployed, and its saved state loads back; 0 exceptions. Not wired into the flight session yet (slice 2). `docs/plans/1610-modhost-native-dll-slice1.md`.
- [x] **Native mod DLL layer, slice 2: the flight hook** (plan 1611, 2026-11-11, same experimental branch). One engine-neutral hook in `sim/` (`ExternalModules.Provider`, null by default; `NativeModuleProvider.InstallIfEnabled` sets it only with `PERIAPSIS_MODHOST_NATIVE=1`): run/reset routed to the DLL module, its result stored in the part's science state, its MODULE node in the save (`PERIAPSIS_EXTERNAL_MODULES`). Magnetometer in a flight session from DMagic.dll **equal to the native port** (subject, 4 Mits, transmit 1, situation, body), saved and reloaded, reset, recovered (ledger `Recovered`), 0 exceptions; recon scope: both refuse on the pad with the same text, both file `dmReconScan@...InSpaceLow` in a 100 km orbit, **DLL 60 vs native 120** (the port does not read `totalScienceLevel = 0.5`). DMagic.dll now **0 of its types fail to load** (contract/waypoint stand-ins, inert). Godot `-harness science -science-script dmagic` with the flag: every check passed. `docs/plans/1611-modhost-flight-hook.md`.
- [x] **Native mod DLL layer, slice 3: world mirror, addons, events, other vessels, a second mod** (plan 1612, 2026-11-11, same experimental branch). The stand-in world mirrors the sim's clock (UT equal), warp rate, latitude/longitude (pad -0.09691), part poses, the star and every body's orbit (the home body's `getPositionAtUT` lands 18 m from its mirrored place on a 13.6e9 m orbit); DMagic's Flight addon (`DMSeismicHandler`) runs, 0 exceptions; the DLL's own "Toggle Magnetometer" is in the part window and action groups (fired from Custom 1) and the port's duplicate deploy toggle is hidden; a non-controlled craft 100 m away runs its DLL module, saves and unloads beyond 2.5 km. **Second mod: Near Future Electrical `DischargeCapacitor` from its DLL equals the native port** (charge 2 s: 816.000 stored / 24.000 EC both; discharge 0.1 s: 800.000 / 40.000 both). 12 of 12 modhost tests; Godot dmagic science harness 8 of 8 with the flag. `docs/plans/1612-modhost-slice3.md`.
- [x] **Native mod DLL layer, slice 4: part-window fields, editor action groups, heat, vessel switch, unloaded vessels** (plan 1614, 2026-11-11, same experimental branch). A DLL module's `guiActive` readouts, `UI_FloatRange` sliders and `UI_Toggle` switches are in the part window and an edit sets the DLL field (`onFieldChanged` runs); DLL actions are offered in the editor's action groups (port duplicates hidden), kept in the `.craft` and fired in flight; `AddThermalFlux` heats the part in our thermal model and the part reads our temperature; a vessel switch keeps each stand-in vessel; crafts past the load range are unloaded stand-ins with their DLL modules' saved nodes in `protoVessel`. 16 of 16 modhost tests; Godot dmagic science harness 9 of 9 with the flag. Not done: Near Future Electrical converters/reactors, DMagic seismic pairing end to end, editor-side DLL fields. `docs/plans/1614-modhost-slice4.md`.
- [x] **Native mod DLL layer, slice 5: converters and reactors, seismic hammer and pod, editor DLL fields** (plan 1615, 2026-11-11, same experimental branch). Converter and core-heat stand-ins run Near Future Electrical's fission reactor from its DLL (uranium used 1.4345e-5 in 60 s = config rate x power x time; core 287.6 to 616.3 K; 0 exceptions) and the stand-in converter runs the stock fuel cell within 0.1 % of our port; DMagic's seismic hammer and pod load from the part's model objects and are scored by DMagic's own handler like our port (alone 0.400 vs 0.400, with an armed pod 100 m away 0.5775 vs 0.5776); mod code now runs under the invariant culture; the editor part window lists DLL `guiActiveEditor` fields. 21 of 21 modhost tests with the corpus. Not done: the hammer's thump ray reaching our ground, editor edits of DLL fields, the Godot harness run (no Godot binary found). `docs/plans/1615-modhost-slice5.md`.
- [x] **Native mod DLL layer, slice 6: harness run, seismic thump, editor DLL fields in the craft, reactor controls** (plan 1616, 2026-11-11, same experimental branch). Godot `-harness science -science-script dmagic` passes in 4 setups (both mods 9 of 9, 11 of 11 with the reactor; DMagic only 9 of 9; layer off 6 of 6; install without Near Future Electrical 9 of 9). The thump files its result equal to the port (24 alone, 34.653 with an armed pod at 100 m): the old fixture tipped over and the ground was the terrain under the pad deck; the ground is now the plane through the vessel's lowest point. The stand-in biome lookup is in degrees and gives the map biome on the pad. A DLL editor slider (the capacitor's discharge rate, 160 to 120) reaches the DLL, the `.craft` and the flight's module. The reactor's 6 readouts and 2 sliders are in the part window. 22 of 22 modhost tests with the corpus. `docs/plans/1616-modhost-slice6.md`.
- [x] **Native mod DLL layer, slice 7: mod IMGUI windows, part-window pictures in front, a third mod from its DLL** (plan 1617, 2026-11-11, same experimental branch). Stand-ins `UnityEngine.IMGUIModule`/`TextRenderingModule` record OnGUI into an engine-neutral window model (`sim/World/ExternalGui.cs`); the Godot HUD draws it and sends input back. Near Future Electrical's reactor control window is drawn from its DLL (26 elements, 34 with advanced controls) and its power slider, ON toggle, safety slider and window drag reach the reactor; in the harness a click on its slider sets 25 %. The stand-in world's axes are now the active vessel's assembly frame (a part-to-body direction was wrong before) and the home body is the session's. Near Future Solar's curved panel runs from NearFutureSolar.dll: 1 s of charge 9.9165 vs the port's 9.9179 (sun 60 degrees), 18.8963 vs 18.8969 (sun 20 degrees). Harness dmagic 14 of 14 (layer on), 6 of 6 (off); 24 of 24 modhost tests with the corpus. `docs/plans/1617-modhost-slice7.md`.
- [x] **Native mod DLL layer, slice 8: localised mod text, the stock toolbar in the rail, text cursor, clipped scroll views, editor DLL slider harness** (plan 1619, 2026-11-11, same experimental branch). Reactor window texts 10 of 10 words, 0 tags; the toolbar stand-in holds Near Future Electrical's 2 of 2 buttons, shown in the tool rail with the mod's pictures; the capacitor window (25 elements) opens only from its button and closes on the second press; typing with a cursor edits the reactor's rename field in the mod; scroll views are drawn clipped (2 clipped canvas items in the capacitor window); the editor DLL slider is dragged 160 to 120 in the Godot editor and the saved craft keeps `dischargeActual = 120`. Harness dmagic 24 of 24; `editor-part-mods -mods-dll-slider` 0 failures. Another mod's module from its DLL not done. `docs/plans/1619-modhost-slice8.md`.
- [x] **Native mod DLL layer, slice 9: load census, a fourth mod, scenes beyond the flight, scenario modules** (plan 1620, 2026-11-11, same experimental branch). Census of all 27 corpus DLLs (`NativeLoadCensus`): types 3,156 to **3,183 of 3,348**, methods compiled 14,556 of 18,475 to **15,331 of 18,885** (failures 3,919 to 3,554), stand-in references 5,545 to **6,031 of 9,906** after the stand-ins it ranked highest (plugin list, config lists by type, install root, `Vector3d` maths, `Color32`, `UniLinq`, 21 events, ...). Fourth mod: Near Future Spacecraft's cabin-light colour changer from NearFutureUtils.dll **equal to the port to 4 decimals** at 8 of 8 samples. Provider scenes (`EnterScene`, `SceneStep`): addons, toolbar and scenario modules per scene; composite start values -4/-5 from the corpus; DMagic's science scenario saved by its `OnSave` and read back by its `OnLoad` in a new provider (`modscenarios.cfg` in the game folder); Dynamic Battery Storage's toolbar button in the Godot editor (1 of 1), hover callbacks. Harness dmagic 24 of 24, `editor-part-mods -mods-scene-toolbar` 0 failures; modhost corpus tests 34 of 34. `docs/plans/1620-modhost-slice9.md`.
- [x] **Native mod DLL layer, slice 10: engine and RCS stand-ins, canvas UI, camera, text areas and clipboard** (plan 1621, 2026-11-11, same experimental branch). Census now counts every game-side assembly: game references 6,031 to **6,716 of 10,397**, types 3,183 to **3,212 of 3,348**, methods 15,331 of 18,885 to **16,634 of 19,819**; `UnityEngine.UI` 0 to **283 of 283**, `UIModule` 20 of 20, `AssetBundleModule` 15 of 15, `Camera` 31 of 31, engine/RCS stand-ins none missing. Near Future Propulsion's `VariableISPEngine` from its DLL on the stand-in engine against the port: Isp and power equal at 4 of 4 settings, thrust and argon flow equal at 3 of 4 (4.3 % apart between curve keys). Canvas UI drawn through the GUI model (`CanvasUiTests`); Dynamic Battery Storage's and SystemHeat's windows still do not open (asset-bundle prefabs, missing events). Text areas wrap; selection and clipboard. Modhost corpus tests 36 of 36, harness dmagic 24 of 24, `editor-part-mods -mods-scene-toolbar` 0 failures, 0 warnings. `docs/plans/1621-modhost-slice10.md`.
- [x] **Native mod DLL layer, slice 11: mods' asset bundles, game UI roots, popup dialogs, DLL engines in a flight, canvas layout** (plan 1622, 2026-11-12, same experimental branch). Bundle reader (UnityFS + type trees): 2 of 2 corpus bundles, every object (627 and 956) decoded to its exact size. Dynamic Battery Storage's and SystemHeat's windows open from their prefabs: **1 window each, 0 exceptions** (before 0 windows, 11 exceptions each), laid out by anchors and layout groups. Census: game references 6,716 to **7,192 of 10,397**, types 3,212 to **3,220 of 3,348**, methods 16,634 of 19,819 to **17,357 of 19,988**, distinct missing 2,720 to 2,444; `KeyBinding`, `PhysicsGlobals`, `UISkinDef`, popup dialogs (drawn as canvas UI), `InputLockManager`, `XKCDColors`, `VesselModule` none missing. Near Future Propulsion's VASIMR in flight with its DLL: our staging lights the stand-in engine, argon burned once (8.4024 units with and without the layer). See the plan's Runs. `docs/plans/1622-modhost-slice11.md`.
- [x] **Native mod DLL layer, slice 12: curve evidence, vessel modules, scene bodies and air, canvas images/fitters/scrolling, census items** (plan 1624, 2026-11-12, same experimental branch). The stand-in curve and our `HermiteCurve` agree on the same keys (1,206 samples, 6 key sets); the VASIMR gaps are the Near Future port's curve construction (zero tangents, atmosphere keys 0/1/4), a `main` fix in backlog `near-future-isp-curve-tangents`. Mods' vessel modules on stand-in vessels: Dynamic Battery Storage's `VesselDataManager` builds its data in flight (`Ready`, 0 exceptions). Bodies and air in the hub, editor and flight: home body 101.325 kPa / 288.15 K, 17 of 17 bodies in the editor scene. Canvas images, content size fitters, masks, scroll rects, destroy detaches. Census: game references 7,192 to **7,343 of 10,397**, methods 17,357 to **17,466 of 19,988**, distinct missing 2,444 to 2,383. `docs/plans/1624-modhost-slice12.md`.
- [x] **Native mod DLL layer, slice 13: bundle texture pixels, LZMA bundles, game state, whole vessels and vessel-module saves, census items** (plan 1625, 2026-11-12, same experimental branch). Mod bundles read 6 of 6 (was 2); textures with data decoded 49 of 49 (RGBA32, DXT1, DXT5), DBS's window draws 14 of 14 images; census game refs 7,343 to 7,847 of 10,397, types 3,275 of 3,348; DBS alone on a 3-part craft sees 3 of 3 parts and saves its VESSELMODULES node; quick tier Data 1,329, Sim 6,067 of 6,068, ModHost 23.
- [x] **Native mod DLL layer, slice 14: editor ship, tracking station and main menu scenes, part loader, facility levels, unloaded resources, census items** (plan 1626, 2026-11-12, same experimental branch). `EditorLogic.ship` holds the editor's craft (3 of 3 parts in the test); census game refs 7,851 to 8,211 of 10,397, types 3,282 of 3,348, missing 2,145 to 1,937; PartLoader 1,428 of 1,428 parts; DBS window 401 high holds its rows (lowest 396); modhost tests with the corpus 69 of 69.
- [x] **Native mod DLL layer, slice 15: SCANsat start-up and window, census items, editor tank fills** (plan 1627, 2026-11-13, same experimental branch). SCANsat exceptions 6 to 1 (binary formatter, owner decision); its window opens (41 elements); census game refs 8,211 to 8,533 of 10,397, types 3,287 of 3,348, missing 1,937 to 1,702; editor harness with the Kerbal X 73 of 73 parts; modhost tests with the corpus 70 of 70.
- [x] **Native mod DLL layer, slice 16: SCANsat big map painted and fitted, scene-owned windows close, census items** (plan 1628, 2026-11-13, same experimental branch). SCANsat's map published (720 x 360, 258 colours), window 842 wide holding an 838-wide row (was 320); Dynamic Battery Storage's window 1 to 0 after the editor scene ends; the test exception per mod 1 to 0 (fixture gave no bodies); SystemHeat window 200 x 395 holding its rows; census game refs 8,533 to 8,707 of 10,397, types 3,289 of 3,348, missing 1,702 to 1,562 (SCANsat.dll 1,036 of 1,036); modhost tests with the corpus 76 of 76.
- [x] **Native mod DLL layer, slice 17: SCANsat scans in a flight over our terrain, timing stages, ModuleManager started, census items, B9 Animation Modules** (plan 1629, 2026-11-13, same experimental branch). SCANsat coverage 0 to 0.56 % in 500 s of orbit, 7 of 7 windows, 0 exceptions; its elevation equals our terrain at 408 of 408 points (0.05 m), painted strip ranks with our heights at 0.951; ModuleManager's patching thread stops at its mod list (database root); census game refs 8,707 to 9,219 of 10,397, types 3,304 of 3,348, missing 1,562 to 1,175; modhost tests with the corpus 81 of 81.
- [x] 1630 modhost slice 18 (experimental branch): hub/editor terrain (SCANsat big map Spearman 0.973), window placement rule, particle stand-in, SmokeScreen binds 424/424, Deployable Engines from its DLL; game refs 9,341 of 10,397.
- [x] **Aerodynamic and structural stress breaks parts off** (plan 1618, 2026-11-12; owner request 2026-11-11, additions 2026-11-12). The rigid craft's joints carry the loads of aero, thrust and inertia, computed every physics tick (physics warp too) by one leaves-to-root sweep on a worker inside the tick (`JointStressSolver`, `TickWorker`, `DemoFreePlaySession.Stress.cs`); a joint over its limit for 3 ticks breaks and the parts beyond it become debris. Limits `[H]`: `breakingForce`/`breakingTorque` or a node-size default, floored by the mass the joint holds, x 24 x the game's new `structuralStrength` (on by default, 0 = off). Tuned generous: Kerbal X at max-Q full throttle 0 to 15 deg off prograde 12 %, a late turn at 45 kPa 18 %, Aeris 4A at 18 deg / 5.7 g 29 % of the limit; breaks only abusive cases (rocket 70 deg off at 75 kPa 146 %, plane 30 deg at 87 kPa 120 %). `-harness ascent` to 84 km: 0 breaks. Stress overlay in the rail's Overlays tool (with the q / g readout), a load pill from 80 %, a drawn bend from 65 % (up to 2.5 deg a joint, presentation only). Main-thread cost per pass at 601 parts 0.034 ms (1x) and 0.057 ms (4x physics warp), 0.023 ms on the Aeris 4A, wait 0.001 ms, 0 bytes per tick after a lineage's first pass. Details and the full table: the plan's Outcome.
- [x] **Shift and the wheel move the editor camera along the craft** (plan 1651, 2026-11-14; owner request). One notch moves the orbit target a tenth of the orbit distance (0.25 to 5 m) along the craft's long axis: up and down in the assembly building, fore and aft in the hangar, kept within the craft's extent; the plain wheel still zooms. `-harness editor-camera` (level 3, both buildings, 0 failures): axis (0, 1, 0) / (0, 0, 1), Shift + wheel +5.0 / -5.0 m with no zoom, plain wheel 301 -> 270.9 m and 200.5 -> 180.45 m.
- [x] **Shift and the wheel glide instead of jumping** (plan 1667, 2026-11-14; owner report). Each notch adds to a goal the target eases toward (1 - e^(-15 t), 95 % in 0.2 s); the assembly building's per-notch bob was the wall-held camera easing its position while the look-at jumped 5 m. `-harness editor-camera` (level 3, both buildings, 0 failures): 0 m on the notch frame, 1.967 m the first frame, three notches 15.000 m, monotonic with no overshoot.
- [x] **Transfer window: Stop has a width, the lit Out/In stops its transfer** (plan 1668, 2026-11-14; owner report). Stop was a few pixels wide (`ActionButton` clips and trims its text, so `ShrinkEnd` gave it a zero minimum; same cause as plan 1597); `UiKit.CompactActionButton` makes it 56 px (text 33 px). Out/In are lit for the running transfer and pressed again stop it, as in the original. `-harness transfer` 17 of 17 steps (Kerbal X, 1600x900).
- [x] **A contract pack's plain Duration number is days** (plan 1676, 2026-11-14; owner report: a SCANsat multispectral scan offered a 13 min 20 s deadline). `deadline`, a `Duration` parameter's and a `VesselParameterGroup`'s `duration`, `cooldownDuration` and every `Duration`-typed value now go through `ExprValues.ToDurationSeconds` (number = days of the contract tuning's day, text `1y 2d 3h` parsed); `minExpiry`/`maxExpiry` were already days. SCANsat values: deadline 450 to 750 days at a 1.5 multiplier, offer expiry 1 to 7 days; `ConfigContractRuntimeTests` 5 new, contract tests 148 of 148.
- [x] **SCANsat survey contracts for every qualifying body, not only the next milestone's** (plan 1670, 2026-11-14; owner report). A `DATA_EXPAND` type's combinations are tried in random order (counting on from a random start gave the body after a run of failing ones, the next unreached planet, 25 of 30 picks), and the configured pool has one candidate per group and prestige level. Mod-corpus probe over 100 days: Exceptional Moho/Eve/Gilly 103/8/6 before, 84/71/73 after, home-system Trivial 65 to 74 each; `ConfigContractBodyPickTests` 4 of 4.
- [x] **No terrain spike on a warped descent** (plan 1669, 2026-11-14; owner report, 10x toward the inner planet at about 40 km). The terrain prebuild now also starts by time to reach: 15 s of real time at the camera's closing speed, warp included (`TerrainDisplayRule.WantsPrebuild`). Ground-bake arrays are pooled, and a terrain left behind is freed when a new prebuild starts: one baseline frame of 349 ms (an 80 MiB allocation beside the held home-body set) is now 0 to 1 ms `(reused)` in 6 of 6 branch runs. Surface objects build with the prebuild, not from 40 km. Moho descents at 1x, 10x and 50x, baseline and branch run alternately, 2 each: no `terrain.*`/`site.*` scope over 50 ms in either; the remaining worst frames are the impact and `landing.predict` (both in the baseline too). `docs/plans/1669-descent-prebuild-by-time.md`.
- [x] **Hub camera stays put behind buildings; editor Ascent delta-v; station info width; no scanned-ore toggle in the station** (plan 1671, 2026-11-14; owner reports). Hub camera collides with its body only (`CameraClearance.ConstrainBody`): 360-frame sweep, 196 frames behind a building, 0 m over the arc. Ascent readout (vertical building default): Kerbal X 6,520 m/s vs 6,567 flown (`-harness ascent`, 0.7 %), launch TWR equal to sea level. Unknown object's info fills the panel; station overlays panel drops the `scan:` rows.
- [x] **A panel a part only grazes is no longer "Blocked"; partly covered panels make their share** (plan 1677, 2026-11-15; owner report). Part shade uses each part's mesh hull (13-axis slab hull, drag box only without one) and 9 rays over the panel face. Owner scene in game: before "Blocked by O-10", after 66 % sun (share 0.78). 601-part bench `ec.panel-shade`: mean 0.003-0.004 ms to 0.004-0.006 ms per frame, worst frame 0.29-0.35 to 0.56-0.58 ms; `SolarPanelShadeTests` 10, `SolarPanelShadeInstallTests` 1.
- [x] **One calendar for every countdown; part window module group; scan map hover readout and biome legend** (plan 1678, 2026-11-15; owner reports). Navball `T-` readout, burn bar, manoeuvre list, alarms, transfer/correction/encounter labels and badges all go through `GameCalendar.Span` (6 h days, 426-day years: the 24-hour days of the windows were a hard-coded 86400, not a setting); a 7,775 min node reads `21d 3h` everywhere. Module rows (inert modules, plugin module readouts) in a folded Modules group. Scan map: readout under the cursor (lat/lon, biome where scanned, altitude where scanned) and the body's biome legend on the biome layer; seven languages. `GameCalendarTests` 12, `ScanMapProbeTests` 2; harness `map`/scanmap, `partwindow`, `manoeuvre` 0 failures.
- [x] **Part window: module readouts back in the always-visible part; the Modules group holds the name list only** (plan 1697, 2026-11-15; owner report on plan 1678). Plugin module readouts (SCANsat, solar panel output) are ordinary rows again; the folded Modules group keeps the "Unsupported" name list. Module buttons and sliders were never in the group. `ScanCoverageTests` 1 new; harness `partwindow` modules steps check both placements.
- [x] **Debug cheats: unlimited electricity, unlimited propellant, no heating** (plan 1679, 2026-11-15; owner request). A Cheats page in the debug window with three checkboxes (`CheatOptions` on the session, kept for the running session, not saved); the step refills cheated tanks of every craft before and after a step only while a resource cheat is on (propellant = every resource but electric charge, `Ore`, `Ablator`, `IntakeAir`); no heating skips part, heat-loop and canopy destruction. Labels in seven languages (7 keys). `CheatOptionsTests` 7 of 7; `-harness cheats` (Kerbal X, 8 s burn at full throttle): flags set by the boxes, propellant share stayed 1.0, climbed 284.8 m.
- [x] **Alt-pick of any part moves the whole craft** (plan 1717, 2026-11-15; GitHub issue #11, owner request). In the VAB and SPH, Alt held on a click on a part connected to the root takes the whole craft into the hand, as a pick of the root does (same snapping, symmetry and placement, the grip on the point clicked). Owner design choice: Alt, not the original's Shift, because Shift is the copy here. Parked parts, the copy and the Move and Rotate tools are unchanged. `EditorPickRuleTests` (9 facts); harness `editor-tools` step `AddToolsAltPick` (every part moved by the same offset, ids, stages and places kept). `docs/plans/1717-editor-alt-drag-moves-craft.md`.
- [x] **Map focus on a manoeuvre node or a point of an orbit line** (plan 1698, 2026-11-15; owner request). "Focus here" in the node popup frames the selected node, which follows it through edits; in the path popup it frames the clicked point, held about its attractor. Other focus targets clear it. `MapFocusModelTests` 15 of 15; harness `focushere` 0 failures (node dot 0.1 px from centre, 0 px after a retime).

- [x] **KIS on a person outside: inventory, grab, carry, put down, attach, equip, and the stock backpack stepping aside** (plan 2119, 2026-11-30 to 2026-12-01; owner decision: KIS runs from its own DLL, no hand-written port). With KIS and the native host a person outside has KIS's backpack (Tab, slot keys, hand key), grabs and carries a free part or a single craft part (G), puts it down or attaches it to a craft (placement pointer drawn by the head), equips items on the figure's bones with KIS's skill check, takes items from the stock cargo containers its patch covers; the stock backpack panel, crane and pick-up of placed items are not offered to that person and loose stock items move into KIS's backpack at EVA start (slice 8). Quick tier at the close: Data 1393, Sim 6320, ModHost.Native 632 passed; one harness run covers attach, containers, equip and the stock interplay (`-harness editor-part-mods ... -mods-kis-stock-pack 1`). Open: attach with a tool, the pointer keys in a flight, equip as a part, a grab of several parts, pod inventories, a KAS connector grab (done by plan 2125, next entry), item volumes (`docs/plans/backlog/kis-eva-followups.md`, `known-bugs.md`).
- [x] **KAS links hold and break** (plan 2126, 2026-12-01). A link a mod's joint makes between two craft carries the joint's break force (strut and telescopic joint 600 kN, brace 100 kN, pipe 1 kN, winch cable 200 kN, from KAS's own `linkBreakForce`); the flight breaks it when the force it carries in a tick exceeds that, the joint is destroyed and KAS lets go. Rigid strut pulled from 1.3 m to 3 m: 1.287 m (without the link 3.000 m). Sim `VesselLinkBreakTests` 3, ModHost `KasFromDllTests.Joints` 10 passed. The tow bar (in its 0.78 to 1.68 m range) and the flexible telescopic joint are rigid links too (connector body with a locked joint to each end). Head harness `kas-cable` with `PERIAPSIS_KAS_STRUT=1`: strut HOLDS at 1.286 m (rest 1.300), the negative control FAILS at 3.000 m. Open: angular limits and springs are not simulated, KAS refused the tow bar in the head harness, `Kas_hook_hangs_on_the_cable...` fails on the branch without plan 2126 (`known-bugs.md`).
- [x] **A person on EVA takes a KAS winch's cable connector, carries it and plugs it into a socket** (plan 2125, 2026-12-01; KAS runs from its own DLL). The original offers it as the winch's "Grab connector" in its window (2 m), the pick-up key (Y, from KAS's settings file) with the hint "[Y]: Pickup connector" while a let-go connector is in reach, and "Attach connector" in a target's window while one is carried; the same key drops it, "Return connector" puts it back (evidence: KAS's language and settings files and its events run through the host). Carried, the cable is the winch's 50 m, pays out as the person walks (stopped by the rope at 51 m in the test) and is drawn to them; plugged into a JS-1 socket the two craft are joined by a rope as long as the gap (3.4 m). Host additions: trigger messages for the person, the key as the game's key event (`Event.Equals`), part-window create/dismiss events with `Part.Events` listed, mods' on-screen messages in the HUD (`Hud.ModHint`). Tests: 4 install-tier (`KasFromDllTests.ConnectorCarry.cs`) and 4 quick (`ModHintTriggerTests`); quick tier Data 1393, Sim 6322, ModHost.Native 636 passed. The Godot harness check (`PERIAPSIS_KAS_EVA=1 -harness kas-cable`) passed and its negative control fails; the pictures do not show the cable or the connector head. Open: grappling hook and harpoon as targets, the hose connector, a real keyboard (`docs/plans/2125-kas-eva-connector-carry.md`).
- [x] **A vessel on the pad or the runway is offered in the space centre: Recover or Fly** (plan 2127, 2026-12-01). The hub puts a marker over a site a vessel stands on; a press asks Recover (funds and science in a career game, crew back to available, summary window, save), Fly (that vessel's flight) or Leave it. The editor's Launch and the craft list now ask before anything loads when the site is occupied (Abort keeps the editor draft or the list; the plan 796 question stays as the net). Tests: 7 new (`LaunchSiteVesselsTests`); quick tier Data 1393, ModHost 630, Sim 6331 passed. `-harness hub -pad-vessel` passed (sun at 11:59 local), negative control `-no-site-markers` fails at the marker. Open: no marker over the surface-object pads (`docs/plans/2127-hub-vessel-on-pad.md`).
- [x] 2173. **Release builds no longer read `-dirty`** (plan 2173, 2026-12-05). The editor import wrote 393 `.cs.uid` and 3 `.import` files into the fresh CI checkout, so the export's compile saw a changed tree and every release was `-dirty`, which `UpdateVersion` never offers an update. The files are committed, `build-export.ps1`/`.sh` import first and fail on any `git status --porcelain --untracked-files=all` line, and `GodotScriptUidTests` checks every tracked script has its `.uid`. Verified: a second import on the branch leaves the tree clean; the real CI export is not yet run. `docs/plans/2173-clean-release-version.md`.
- [x] 2174. **The cold first start shows what it is doing** (plan 2174, 2026-12-05). The logo was the engine splash until the menu was built, and the menu waited 4.4 s warm (27 s cold on the owner's log) on a duplicate config database build and a serial cfg re-read. Now a boot screen with named steps and a bar is up from the first frame, `ConfigDatabase.ForInstall` is single flight, the menu is on screen at once with New Game and Mods enabled when a worker has the career words and mod scan, the mod DLL headers are read on all cores and cached, `ScanMods` is parallel, and the log carries `boot:` lines with the process age. Menu built (modded copy, warm, 3 runs): 6.25 to 6.33 s before, 1.79 to 1.85 s after. First reads of fresh files (Defender): 118 DLLs 5.6 s serial vs 0.8 s on 16 threads, 3,563 cfgs 12.8 s vs 1.1 s. Quick tier three `Passed!`, 0 warnings. A true cold start and the exported build are not verified; ReadyToRun and preload ordering were not done. `docs/plans/2174-cold-start-progress.md`.
- [x] 2333. **Procedural Fairings runs from its own DLL** (plan 2333, 2026-12-13). The DLL loads with its 5 part module classes and 0 of 297 methods blocked; in the editor the sides build their mesh around the payload and the head draws it (602 vertices, 3.49 m tall over a tank of 2.28 m; an unposed ship gives 2.09 m, the negative control); in flight the first stage press makes 3 vessels (2,386 to 2,350 kg) and the second, the base's decoupler, 4. Second round: the halves close into one nose in flight (tips 0.025 m off the axis against 0.500 m with the bare craft file), each side flies at the mod's 4.1 kg, and the decoupler pushes the sides off at 5 m/s in orbit (10.1 m in 2 s against 1.34 m with no push). Tests 6/6 install tier + 2/2 field format; `-harness editor-part-mods -mods-fairings` passes (screenshots).
- [x] 2340. **Hangar Extender widens our editor** (plan 2340, 2026-12-13; runs from its own DLL on the native host). The mod binds whole (75 of 75 methods, 0 stand-in members missing); its toolbar button multiplies the camera's farthest distance and top height and the build space by 5 (the VAB camera's limit 600 to 3,000 m, the hall the craft in hand is held in 187 x 96 x 198 m to 934 x 481 x 991 m) and hides the building, or with its hideHangars setting off draws our building five times larger (root object scaled, lights moved out and their ranges grown); a second press puts it back. Relay: `IExternalModuleProvider.EditorLimits` (factors on the host's seeded `EditorBounds`/`VABCamera`/`SPHCamera`), applied in `VesselEditor.Limits.cs`. Tests `HangarExtenderFromDllTests` 4/4; harness `editor-part-mods -mods-editor-limits` passed with and without the mod.
- [x] 2345. **Nuclear thermal engines and cryogenic tanks** (plan 2345, 2026-12-13; `KerbalAtomics` has no DLL, `CryoTanks`' boil-off DLL runs on the native host). All 8 engines and 15 tanks load (inert: only other DLLs' modules and `FXModuleThrottleEffects`); the tank's B9 fuel switch works in the editor and from a craft. The 1.25 m engine burns hydrogen at 7.179 kg/s (config 7.192) with Isp 198.4 s at 0.989 atm (config line 198.3); its augmented mode draws hydrogen and oxidiser 15.00:1 (config 15). Fix: a negative `ModuleAlternator` rate is a draw while the engine burns (burning charge +1.917/s before, -0.379/s after; idle +1.521/s). Tank cooling 0.300 charge/s (config 0.3), boil-off with cooling off 0.0500 u/min (config 0.05), none without the DLL. Tests `NuclearThermalEngineFromDllTests` 5/5, B9 hydrogen-tank case 1/1, `ElectricalSystem076Tests` new case; harness `launch` with the packs drew the craft and its exhaust.
- [ ] 2360. **The life-support and background-simulation mod runs from its own DLL** (plan 2360, 2026-12-13; slices 1 and 2 of 9 done). Slice 2: one person in orbit eats, drinks and breathes at the profile's rates over 21,660 s (Food 0.264573 of 0.262428, Water 0.133744 of 0.134375, Oxygen 37.637 of 37.3375, all within 1 %), uses no Oxygen on the pad (187 to 187) and is lost 183 s after the Oxygen runs out (profile 180 s); `KerbalismLifeSupportFlightTests` 4/4. In the head (`-harness life-support-flight -site pad`) the pod carries Food 1.35, Water 0.7, Oxygen 187 and uses Oxygen in orbit (187 to 186.977 in 16 s). The DLL binds whole (636 types, 4,612 of 4,612 methods, 2,235 stand-in references, 0 missing; before: 4 types, 176 methods and 268 members failed) and its scenario starts in the space centre, editor and flight with 0 exceptions; a crewed pod in orbit steps 600 s with 0 exceptions after the first second; without `KSPCommunityFixes` it is refused (negative control). Tests `KerbalismFromDllTests` 2/2, `KerbalismDependencyTests` 1/1. `docs/plans/2360-kerbalism.md`.
