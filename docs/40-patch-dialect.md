# 40. The patch dialect (third-party config patches)

**Provenance.** Written from (a) the patcher's public syntax page, https://github.com/sarbian/ModuleManager/wiki/Module-Manager-Syntax
(also the ordering page, https://github.com/sarbian/ModuleManager/wiki/Patch-Ordering, named by that page), read 2026-10-26, and (b) a census of every
patch line in the modded test copy (plan 659). The patcher's source and binary were not read. Labels: `[P]` taken from the public page, `[C]` observed in
the corpus with the census run (docs/04), `[H]` a hypothesis phase 5 must check. Corpus: five mod folders under `GameData` (B9PartSwitch,
CommunityResourcePack, FuelTanksPlus, Mk2Expansion, ModuleManager's DLL): 225 non-stock cfg files. Phase 4 of plan 623; the reader is
`data/Patch/Dialect` and applies nothing.

## 1. Container

A patch file is an ordinary config file (docs/01): top-level nodes whose names carry the dialect, bodies of pairs and nodes. The container parser needs
nothing special `[C]`: 225 of 225 non-stock files parse. A top-level node is a **statement** when its name starts with an operator or has a `:DIRECTIVE`
outside brackets (`PART:NEEDS[X]` is a gated plain node, none in the corpus); a plain `PART` is data. 386 plain top-level nodes in the corpus.

## 2. Statement header

`[op] TYPE[name]?(,index)?(:HAS[...])?  ( / next-step )*  (:NEEDS[...])? (:pass)?` , directives in any order, names case-insensitive `[C]` (`:Final`
occurs). Brackets nest; `:`, `/`, `,` inside brackets do not split. A `/` splits steps (a path across levels). A body node whose name starts with `#`
copies a node from another place `[P]`.

## 3. Operators on nodes and values `[P]`

| Op | Meaning | Corpus uses (node / value) |
|---|---|---|
| none | insert (append) | 679 / 2,362 |
| `@` | edit in place | 345 / 182 |
| `+` `$` | copy (appended) | 3 / 0 |
| `-` `!` | delete (an unindexed value delete removes all matches) | 99 (`!`) / 55 (`!`) |
| `%` | edit if present, else create | 82 / 293 |
| `&` | create only if absent | 0 / 0 |
| `|` | rename the containing node (`|_ = New`) | 0 |
| `#` | copy a node from another location | 31 |

## 4. Values

`@key = v` sets. `@key *= x`, `/=`, `+=`, `-=` do arithmetic on a number `[P]` (corpus: `*=` 35, `+=` 11). `^=` is a regex replace whose value is
`<sep>pattern<sep>replacement<sep>` `[P]` (0 in the corpus). `!=` is listed among the arithmetic operators and its meaning is unclear on the page.
*Corrected by plan 2332 slice I:* it was read and not applied (0 uses in this corpus); the realism set's cache pins it as a power `[C]`: the heat shield
patches write `mass = diameter`, `@mass != 2`, `@mass *= density`, and the cache holds 0.625² × 0.0125 = 0.0048828125 for the 0.625 m shield, where
skipping the power gave 0.0078125 (19 parts' `mass`, 23 parts' `Ablator`/`CharredAblator`). A `^=` edit reads a value that is a whole localisation key
as the key's text (active language, then `en-us`; an unknown key as written) `[C]`: the cache holds the resolved text with the appended words for
`%description = #key` then `^= :$: Plume configured by RealPlume.:` (149 parts), and the modtest copy's 66 `#LOC_..._tags` parts with a word appended
equal the cache without the oracle's tags rule. Indexes: `key,N` picks the Nth duplicate (zero based, `-1` last, out of range clamps) `[P]`; `key,*` all (nodes only
`[P]`; one node use `[C]`); `key[N]` or `key[N,sep]` picks an element of a delimited list `[H]` (0 in corpus). A directive may follow a key
(`name:NEEDS[X] = Y`, 37 uses `[C]`). A reference `#$path$` inside a value reads another value: steps `/`, `..`, `NODE[name]`, `@TOPNODE[name]`
`[P]`; 101 uses in 3 files `[C]`, applied since plan 660 (§10). A value of `#`, text, then bare `$path$` words (`#Lunar-rated Heat Shield
($heatShieldDiameter$m)`) is a template: each `$path$` is a reference and the `#` is not written (plan 2332 slice I; the realism cache holds
`Lunar-rated Heat Shield (0.625m)`, 20 parts) `[C]`.

## 5. Selectors

`NODE[name]` is shorthand for a name test `[P]`. The name takes `*` and `?` wildcards and `|` alternatives (`[a|b*]`) `[P]` (85 wildcard, 14
alternative `[C]`). `,N` and `,*` index among matches. `NODE[!x]` negation is not in the public page and not in the corpus: read, not applied.
`:HAS[...]` is a list of clauses joined by `,` or `&` (and) and `|` (or) `[H]` for precedence: `@NODE[name]` has a child node (25), `!NODE[name]` has
none (91), `#key[value]` has a value (5; `*` wildcards), `~key[value]` has not; a clause may carry its own `:HAS[...]` (2). `#key[>n]` and `#key[<n]` are
numeric compares (3, one file) and are deferred. A clause with no prefix is malformed (0 `[C]`). The page says `:HAS` cannot combine with an index.

## 6. `:NEEDS` and passes

`:NEEDS[A,B&!C|D]`: `&` and `,` and, `|` or, `!` not `[P]`; `|` binds tighter (the list splits at `,`/`&` first, each group holds when any
of its `|` terms does: `A|B&!C` is (A or B) and not C; plan 2164, from FuelTanksPlus's `FuelSwitch_FS.cfg` gate); matched against a loaded assembly name, a `GameData` folder name (spaces removed), or a
`:FOR` name `[P]` (plan 623: a DLL counts by file name only, never loaded). 288 uses, 35 with a negation, 7 with `|`, 37 on a value key. Pass
directives `:FIRST`, `:BEFORE[m]`, `:FOR[m]`, `:AFTER[m]`, `:LAST[m]`, `:FINAL`, and no directive for the default pass (order from the ordering page;
`:LAST` has no corpus use `[C]`). Corpus top-level statements by pass: default 145, `:FOR` 23, `:AFTER` 14, `:FINAL` 77.

## 7. Reader (what exists)

`DialectParser.ParseFile` turns a parsed file into `DialectNode`s (operator, selector steps, `:HAS` tree, `:NEEDS` alternatives, pass and mods,
children in order) and `DialectValue`s (operator, name, assignment, index, array index, regex parts, references). Every statement lists its constructs
and its issues (construct, text, line). It never throws; text it cannot read is `Malformed`.

## 8. Classification

Supported (phase 5 applies them): all operators `@ + $ - ! % &` and plain insert on nodes and values, exact, wildcard and alternative names, `,N` and
`,*`, `:HAS` clauses of the four kinds with equality or wildcard and nested `:HAS`, `:NEEDS`, all passes, `* / + - ^= !=`, `key,N`, `key[N]`, and (plan 660) `#$...$` references.
Unsupported (read, reported, patch skipped): negated names, unknown directives, malformed text (`!=` until plan 2332 slice I).

**Plan 1442 closed the earlier gaps** (public syntax page, read 2026-11-03 `[P]`): numeric `:HAS` compares `#key[>n]`/`[<n]` (and `~`; invariant doubles, a non-number never
matches), a path across levels (`@PART[a]/MODULE[b] { }` at top level or `@MODULE[M]/SUB[x]` in a body: each step takes the first match, `,*` all, `,N` the Nth; the operator acts on the last
step inside the node reached), `#` node copy (`#@TYPE[name]/A/B { }` from a top-level node, `#/A/B { }` relative to the node being edited; appended, body edits the copy; missing source is
`NotApplied:HashSourceMissing`), `|_ = New` rename (nested nodes only; top level is `NotApplied:RenameTopLevel`), value copy `+k` / `$k` (an edit whose result is appended as a new pair, the original
stays), and an indexed insert (`MODULE,0 { }`, `k,1 = v`: in front of the Nth of that type or key, past the end appends). `,` lists were closed in plan 1388. Pass and file ordering is unchanged
(the oracle of §11 still applies). Limit: `..` in a `#$..$` reference inside a path body counts from the last node reached, not the path's start. Modded Near Future copy: the pack uses none
of these constructs (653 of 653 statements supported before and after; 317 run, 336 gated off, 0 skipped, identical), so they are held by unit tests per operator.

## 9. Corpus census (plan 659)

Run: the test `Corpus_every_patch_file_parses` with `PERIAPSIS_MOD_CORPUS` (or the real install) pointing at the modded copy.

- 225 non-stock cfg files, 0 failed to parse as containers; **28 patch files, 28 parsed, 0 malformed text** (B9PartSwitch 1, FuelTanksPlus 44,
  Mk2Expansion 214 top-level statements).
- 259 top-level statements, 1,208 node statements and 2,892 value statements in all. **216 of 259 top-level statements use only supported constructs;
  43 use at least one unsupported one.**

| Construct | Class | Uses | Files (of 28) |
|---|---|---|---|
| NodeAdd / NodeEdit / NodeCopyPlus / NodeDeleteBang / NodeEditOrCreate | supported | 679 / 345 / 3 / 99 / 82 | 19 / 27 / 2 / 8 / 3 |
| ValueAdd / ValueEdit / ValueDeleteBang / ValueEditOrCreate | supported | 2,362 / 182 / 55 / 293 | 20 / 16 / 2 / 8 |
| NameExact / NameWildcard / NameAlternatives | supported | 423 / 85 / 14 | 22 / 16 / 8 |
| NodeIndex / NodeIndexAll | supported | 18 / 1 | 2 / 1 |
| HasNode / HasNoNode / HasValue / HasValueWildcard / HasNested | supported | 25 / 91 / 5 / 1 / 2 | 7 / 6 / 1 / 1 / 1 |
| Needs / NeedsNegated / NeedsOr / NeedsOnValue | supported | 288 / 35 / 7 / 37 | 25 / 7 / 2 / 2 |
| PassDefault / PassFor / PassAfter / PassFinal | supported | 145 / 23 / 14 / 77 | 22 / 3 / 5 / 3 |
| ArithMultiply / ArithAdd | supported | 35 / 11 | 4 / 3 |
| VariableReference | unsupported | 101 | 3 |
| NodePath, HashNode (the same 31 statements) | unsupported | 31 each | 1 |
| HasCompare | unsupported | 3 | 1 |

Not in the corpus (unit-tested only): `+`/`$` and `-` on values, `&`, `|`, `^=`, `/=`, `-=`, `!=`, `:FIRST`, `:BEFORE`, `:LAST`, `key,N`, `key[N]`, `HasNoValue`,
`HasOr`, negated names.

**After plan 660** variable references are supported, so the census (run on the files as written, `applyPatches: false`) reads 259 top-level statements,
**225 fully supported, 34 not** (the 31 `#@TWEAKSCALEBEHAVIOR` nodes, the 3 numeric `:HAS` compares). All 34 sit behind `:NEEDS` gates that are closed on
the corpus, so applying skipped none of them (§10).

Statements using unsupported constructs by cause (plan 659 numbers, before references were supported): the 31 `#@TWEAKSCALEBEHAVIOR[..]/MODULE[..] { }` nodes sit inside patches gated on a mod the
copy lacks (`:NEEDS[TweakScale]`); the references and compares are in the modular-fuel-tanks compatibility file and the fuel-switch patches.
Whether their gates are open on a given install decides if skipping them matters; phase 5 measures that (§10: all closed on the corpus).

## 10. Applying the statements (plan 660)

Written for the applier `data/Patch/Dialect/PatchApplier`, run by `ConfigDatabase.Build` on the parsed trees before any catalogue reads them. Labels as above;
`[H]` marks a rule taken from the public pages or from author habit that the corpus does not pin down. Written before any oracle existed; the original patcher's cache from a modded run
appeared the same day and §11 compares every patched `PART` (and every other node) with it: all equal once the format's own differences are read away, after one fix (§11.3).

- **Order** `[P]` (ordering page): `:FIRST`, then statements with no pass, then for each mod in name order (ordinal, lower case) `:BEFORE[mod]`, `:FOR[mod]`, `:AFTER[mod]`,
  then `:LAST[mod]` in mod order, then `:FINAL`. Inside one stage: file path order (the database's), then document order. Statements see what earlier ones did.
  Plain gated nodes (`PART:NEEDS[x] { }`) and `:NEEDS` on plain nodes and values (`name:NEEDS[x] = y`, `MODULE:NEEDS[x] { }`) are settled first, before `:FIRST`.
  `:BEFORE`, `:AFTER` and `:LAST` are also gated on their mod being present `[H]`; `:FOR` is not.
- **Present** `[P]`: a `GameData` top-level folder (spaces removed, case ignored), a `.dll` file name anywhere under a non-stock folder or at the root of
  `GameData` (the name, and the name with a trailing `.N` version suffixes cut: `ModuleManager.4.2.3.dll` is `ModuleManager`; never opened), or any `:FOR` name in the files.
  A term with a `/` is a folder under `GameData` or a cfg url (path without extension). Alternatives `|`, and `,` `&`, negation `!`.
- **Top-level statements** act on every top-level node of that type whose `name` value matches (and `:HAS`); `,N` picks the Nth match (negative from the end, out of range
  clamps), `,*` all. `@` edits in place, `!` `-` delete, `+` `$` append a copy after the original in its file (then the body edits the copy), `%` edits or, when nothing
  matches, creates the node (with `name` when the selector is one exact name) at the end of the statement's file, `&` creates only when nothing matches. The statements stay in their files.
- **Loops `MM_PATCH_LOOP`** (plan 2332 slice M) `[P]`, the patcher's own rule as its public syntax page states it (https://github.com/sarbian/ModuleManager/wiki/Module-Manager-Syntax,
  MIT, cited as plan 1388 cites it; the rule was not re-read in slice M). A top-level edit whose body holds a plain `MM_PATCH_LOOP {}` node (no operator, no `#`) is applied
  again to each target while the target still matches the statement's name and `:HAS`; then every `MM_PATCH_LOOP` child is removed from the target. The body's own
  node is an ordinary insert each round, so the node is there during the loop and gone after. Edit only: `+`, `$`, `%`, `&` and `!` ignore it. Our deviation: a loop with
  no `:HAS` (the name keeps matching) stops at 10,000 rounds, and such a loop is listed in `PatchReport.LoopCapped` (`[C]` by test, not a rule of the patcher). The
  reaction-wheel solver of the realism set (`@PART:HAS[@LOG_SOLVER:HAS[#currentPrecision[>-16]]]`) steps until its precision reaches -16 this way; before this rule it
  stopped after one step. Corpus count in §11.8.
- **Nodes inside a body**: no index acts on the first match `[H]` (`,*` all, `,N` the Nth) for edit, delete and copy; a plain node is appended; `%`/`&` as above.
  Names compare case-sensitively `[H]`. **Plan 2208** `[C]`: a body *delete* whose selector carries `:HAS` takes every match (`!UPGRADE:HAS[~name__[X]] {}` inside
  `@UPGRADES` leaves one UPGRADE of nine in the cache); a body delete without `:HAS` takes the first match (ReStock's `!MODEL {}` on `fairingSize1` removes the
  fairing's own MODEL and the cache keeps the stock `AutoTruss` MODEL). Edit and copy are unchanged, not re-tested.
- **Values inside a body**: plain `k = v` appends; `@k` edits the first match (`,N` the Nth, `,-1` last, `,*` all); `!k`/`-k` delete every match unless indexed `[P]`; `%k` edit or create;
  `&k` create when absent; `*= /= += -=` on numbers read and written as invariant doubles (the shortest text that round-trips: `100 * 1.5 + 10` is `160`) `[H]`; `^=` is
  `Regex.Replace` with `$1` groups; `k[N]` and `k[N,sep]` act on one element of a list and keep its surrounding white space. A value copy (`+k`, `$k`) is reported, not applied (0 corpus uses).
- **References** `#$path$` (anywhere in a value, several allowed) read the tree as it is at that moment, relative to the node the value statement edits (or creates):
  `..` the parent, `TYPE[name]` a child, `TYPE[name],N` the Nth, a last step is a key (`key,N`); a first step `@TYPE[name]` starts at the first matching top-level node.
  A new node's parent is the node it is being added to, so `__TMP { %v = #$../mass$ }` followed by `MODULE { x = #$../__TMP/v$ }` works `[C]` (the fuel-switch patches). A path that
  does not resolve skips that value (`NotApplied:ReferenceUnresolved`).
- **Skips** never stop boot and are listed with file and line (`PatchReport.Skips`, the boot log's first 20): `Unsupported:<construct>` for a construct of §8 (the statement when its
  header uses it, otherwise just the node or value that does), `NotApplied:<what>` for operands that cannot be used (`NonNumericArithmetic`, `ArithmeticResultNotFinite`,
  `ReferenceUnresolved`, `ArrayIndexOutOfRange`, `BadRegex`, `ValueCopy`), `Error:<type>` for an exception (a bug: the corpus test requires none). A statement whose gate is closed
  is not a skip.
- **Plan 2201 rules** `[C]` (each fixes cache lines; the numbers are in §11.6). A `%key = value` that sets a key the node already holds takes the old key out and writes the
  new pair at the end of the node (the cache's order: ReStockPlus `restock-engineplate-125-1`, `TechHidden` after `sound_vent_large`); an indexed or arithmetic `%` edits in place.
  A `k[N]` or `k[N,sep]` element is replaced whole, its white space with it (`@tags[1] = Q` on `x, y, z` gives `x,Q, z` in the cache: 73 parts of the
  copy differ without this rule; the same for ProceduralParts' `node_stack_top`). A computed number is written with 15 significant digits
  (`G15`: `122.448979591837`, `1.75`), as the game writes it.
- **Plan 2208 rules** `[C]` (numbers in §11.7). (a) A `-key = value` line of a node that a `#@…` copy takes is not in the copy; the source node keeps it
  (TweakScale's SRB preset in `030_ScaleBehaviors.cfg` keeps `-ignore`, the cache's T2 engines have none; a `-` line of a node that is not copied is kept,
  the cache holds the four TweakScale top-level nodes with theirs). (b) A `'__'` value a statement writes is a temporary of the patch run and is removed after
  the last statement (`%__kop_star_count = 0` and `*=`/`#$…$` on it: 45 parts, the cache holds no such key anywhere); a `'__'` value a file holds itself stays
  (nine `__OVERLOAD` keys in the stock `Prebuilt` parts). (c) The body delete rule of §5/§10 above.
- **Cost**: the stock install has no statement, so the step costs 1.7 ms of a 300 ms database build (the mod names are read only when a gate needs them; the stock folders are
  never walked for plugins). The modded copy: 87 ms for 259 statements.

### 10.1 Corpus result (plan 660, modded copy)

259 top-level statements: 32 run (3 matched nothing), 227 gated off by `:NEEDS`, 0 skipped, 0 inner items skipped, 176 nodes changed; passes run: Default 17, `:FOR` 3, `:AFTER` 6,
6 plain gated nodes. The 3 that matched nothing: two `@PHYSICSGLOBALS` (that node is in the install root's `Physics.cfg`, not in `GameData`) and one `@PART[TPtankR*MP]` whose selector
matches no part in the pack (it has `TPtankR01` to `03`). 706 parts after patching, 68 with a `ModuleB9PartSwitch` module (54 with a `baseVolume`, all numeric and positive), no
temporary `__TMP_*` node left. 0 statements and 0 changed nodes on the stock install, every stock file tree equal to the unpatched read.
(Plan 669 changed two of these numbers: the two `PluginData` files are no longer read (§11.3), so 151 nodes changed instead of 176.)

## 11. The oracle: the original patcher's cache (plan 669)

**Provenance.** `GameData/ModuleManager.ConfigCache` of the modded copy (4,485,989 bytes), written by the original patcher when the owner ran the original game on it (2026-10-26). Read as
text with our own config parser; no DLL, source or log was read. Labels: `[C]` asserted over the whole cache by `PatchOracle669Tests` (the corpus run with the cache present), `[P]` observed
but with an explanation not tested, `[H]` hypothesis. Numbers are from that run; the tests assert them.

### 11.1 The file format `[C]`

- The file is one config text: a first pair `patchedNodeCount = 153`, then 1,739 `UrlConfig` nodes (875 distinct `parentUrl` values; all 1,739 have exactly the form `parentUrl = <path>` followed by
  one node). Nothing else at top level. The patch statements themselves are not in it (0 nodes with a patch-operator or `:NEEDS` name in all 18,821 nodes below the entries): the cache is the
  **result** of patching, one entry per surviving top-level node, a node a patch copied (`+PART`) or created (`%PART`) is an entry of the file of the statement.
- `parentUrl` is the file path under `GameData` with `/` separators and the extension (`FuelTanksPlus/Parts/Probe/TPtankCube0050.cfg`, the same as `ConfigNode.SourceFile`), except the first
  entry, `/Physics.cfg`: the install root's `Physics.cfg` is in the patcher's pool (our database reads `GameData` only; nothing patches a value there: the two `@PHYSICSGLOBALS` statements of the
  pack edit `stack_PriUsesSurf`, which neither `Physics.cfg` nor the cache holds). Entries are in file path order (ordinal, ignoring case) with a few exceptions (5 of 874 adjacent runs out of that order, cause not
  examined); several nodes of one file are consecutive `UrlConfig`s.
- **Inside every node all values come before all sub-nodes** (0 values after a node in 18,821 nodes). Our trees keep a value and a node in source order, so a comparison must put values first
  (stable). Comments are gone (our parser drops them too).
- Values: a key a node repeats is repeated in order; numbers are written as the source wrote them (`1.0`, not `1`), compared here with a 1e-6 tolerance but not needed in practice.
- **Dictionary keys are resolved.** A part value that is a `#autoLOC_...` or mod key (`title = #FTP-TPtankCube050-titl`) is written as the dictionary's English text
  (`title = ProbeSat Cube-050 Tank`): 8,400 values of the 630 parts' trees. The dictionary entries stay in the cache as the `Localization` nodes of their files, **unresolved** (escapes
  ` ` kept) except that `\"` is written `"`; the substituted values were read with the escapes expanded (` ` is a space, which the reader then trims) and a line break or tab written back as
  `\n` / `\t` (a tab in a source value, 10 values such as the RTG's `PassiveEnergy` keys, is `\t` in the cache; a newline in a resolved value stays the two characters `\n`). `[P]`
  for the escape set (only `\"`, `\n`, `\t`, ` ` occur).
- **Not in the cache:** every file under a `zDeprecated` folder (§11.4) and every file under a `PluginData` folder (§11.3). The cache also holds the mods' own `PatchManager` nodes
  (`srcPath = .../PluginData/...` is a path they list, not a file the patcher read).

### 11.2 Comparing like with like

Our patched `PART` nodes are compared with the cache entry of the same `(parentUrl, name)` (unique: 630 entries, 0 duplicates). Normalisations applied to **our** tree, each needed (the count of the
630 parts that equal the cache after each step, cumulative): as written **1**; dictionary keys resolved **325**; values before sub-nodes **628**; escapes read and written back, values trimmed
(` `, tabs) **630**. Nothing is applied to the cache side. Tolerance is 1e-6 on numbers (no value needed it).

### 11.3 Result and the one patch-apply bug `[C]`

Database parts **706**: **630** are in the cache and **630 equal** it (stock Squad and SquadExpansion 489 of 489, mod parts 141 of 141), **76** are absent (all in `zDeprecated`), **0**
unexplained. Beyond parts, every file's other top-level nodes equal the cache's nodes of that file in order: 900 files, 1,738 nodes, 0 unequal, 76 files absent (all `zDeprecated`), the only cache
entry with no file here is `/Physics.cfg`.

**Bug found and fixed:** before the fix **25 of the 630 parts differed**, all by one extra value `node_stack_disabled = 0.0, -1000.0, 0.0, 0.0, 1.0, 0.0, 0`: `FuelTanksPlus/PatchManager/PluginData/RemoveShrouds.cfg` is a patch file the original patcher **does not read**. Its header says it only takes effect when renamed (the mod's `PatchManager`
copies chosen patches to `ActiveMMPatches/`), and the cache has the effect of none of the files under `PluginData` (also `B9PartSwitch/PluginData/whitelist.cfg`: its `B9_WHITELIST_MODS` node is
not in the cache). `ConfigDatabase.Build` now skips every `.cfg` file with a `PluginData` folder in its path (`InPluginDataFolder`, a folder name match ignoring case, not a prefix). `[C]`
for these two files; that the rule is "any `PluginData` folder" and not these two names is `[P]` (the game's own file loader ignoring plugin data folders). Effect on the numbers of §10.1: 151 nodes changed
(was 176; the cache's `patchedNodeCount` is 153 `[H]`: the same 151 plus the two `@PHYSICSGLOBALS` statements that act on `/Physics.cfg`).

### 11.4 Parts the cache lacks, and why 706 against 630 `[C]` for the fact, `[P]` for the cause

All 76 parts our database has and the cache lacks sit under a `zDeprecated` folder (`Squad/zDeprecated` 64 and `SquadExpansion/MakingHistory/zDeprecated` 12, 76 files of one part each). The cache holds
0 urls under any `zDeprecated` folder, and no non-deprecated part is missing. `706 - 76 = 630`. So the original does not offer a `zDeprecated` part to the game (the patcher, or the loader the
patcher feeds, skips those folders). Our database still reads them last (`ConfigDbFile.IsDeprecated`) and the part catalogue keeps them; whether to drop them from the catalogue is a separate
design decision (it would change which parts the editor lists and which a saved craft finds), not taken here.

### 11.5 Stock parts against mod parts

Stock (`Squad`, `SquadExpansion`): 489 parts in the cache, 489 equal. Mod (every other top-level folder: FuelTanksPlus, Mk2Expansion): 141 in the cache, 141 equal. The patch statements of the pack
reach parts of both groups (151 nodes changed, not split by group here), so the 489 also check that patching left the unpatched parts alone.

### 11.6 The residual, on the 2026-12 corpus (plan 2201) `[C]` for the counts, `[P]` for the causes

The corpus has grown since §11.1-§11.5 was measured: the cache holds **1,461** `PART` entries, our database **1,536** parts, of which **1,460** are in the cache and
**76** are in `zDeprecated` folders (none elsewhere missing). The constants of §11.3 (630 and 706) are the old corpus's and are replaced by these in the tests.

- **Cache entries we do not produce: 1.** `Firespitter/Parts/Command/FS_copterCockpit/part.cfg`, a file that ends inside its `PART` block. Plan 1779 drops such a block (an owner
  decision), so the part is absent here; the original game's cache holds it. Left as an explicit exclusion (`ExcludedFiles`), not changed.
- **Normalisations** (equal parts after each step, cumulative, of 1,460): as written 47; dictionary keys resolved 247 (a whole value, and a `#LOC_`/`#autoLOC_` word of a
  `PART`'s `tags` value: the tag list `#LOC_NFLaunchVehicles_nflv-drone-5-1_tags cck-nflv` becomes `cmg command ... cck-nflv`, `cck-containers #autoLOC_6012023` becomes
  `cck-containers contain storage cargo surface`); values before nodes 1,108; escapes read and written back, values trimmed 1,120. A key word inside a sub-node's value is not
  resolved by the cache (`DISPLAY_MODES`' `Mode=Terrain,#autoLOC_438839` stays as written, 23 parts). The rocket nose cone's `tags = tags = #autoLOC_500153` is resolved by
  us and kept as written by the cache (1 part, open below).
- **Unequal parts: 340 of 1,460**, by one cause each (the first that holds, `Breakdown` in the test): 267 intended (plan 1729: every difference is a child the guard keeps);
  73 open, each labelled in `Breakdown.OpenCauses` and counted by the test: 20 the T2 engine's `TWEAKSCALEEXPONENTS` keeps a `-ignore` line the cache does not hold;
  45 a `__kop_star_count = 0` key the cache does not hold; 5 the cache renames `ModuleParachute` to `RealChuteFAR` and the guard declines the rename (the same guard
  mechanism as the 267); 1 a `NODE` `NodesCtr` the cache renames to `Nodes_R2_12x_12`; 1 a ProceduralParts part with one `UPGRADE` in the cache and every one the
  patches add in ours; 1 the rocket nose cone's `tags` above. None of the 73 is traced to a statement; the labels say what differs, not why.
- **Other top-level nodes**: 3,389 files compared, 2,246 nodes equal, 4 nodes excluded by name (`ExcludedNodes`: Kopernicus' `Kopernicus_config` (a value) and
  `Kopernicus_config_backup` (empty in ours, one child in the cache), a stock `EXPERIMENT_DEFINITION`'s text for `SarnusFlyingLowTemperateBelts`, and TweakScale's
  `ScaleExponents_KAS` `TWEAKSCALEEXPONENTS`, 5 children against 7). None traced.
- **Tried and not kept** (plan 2201). A `-key = value` line in a plain node, removed together with the earlier same-named key: this fixed the 20 T2 parts and broke four
  TweakScale top-level nodes (3 of `020_ScaleExponents.cfg`, 1 of `030_ScaleBehaviors.cfg`) that the cache keeps whole, with their `-` lines and earlier keys. Limited to a
  `PART`'s own plain nodes it fixed nothing (the T2 lines came back). So the cache's rule is not a rule of position that we can see; the discriminator is not traced. Dropping
  every `__` key: the cache holds nine `__OVERLOAD` keys in nine parts, which ours also has, so the rule is not "drop `__`"; the 45 `__kop_star_count` keys are the only
  `__` difference, and their origin is not traced.

### 11.7 The residual after plan 2208 `[C]` for the counts and the causes, `[P]` where stated

Denominators as in §11.6: 1,460 parts in both, 1,461 cache entries, 1,536 database parts. Unequal parts at the strictest level: **340 to 275**.

- **Fixed: 65 parts, measured as the set difference of the unequal lists before and after** (340 HEAD, 275 now, none joined): 45 `__kop_star_count`
  (§10 rule b) and 20 T2 engines `TWEAKSCALEEXPONENTS` (§10 rule a). The body-delete rule (§5) is the cause of the ProceduralParts part `proceduralTankRCS`:
  its `UPGRADE` list now matches the cache (`!UPGRADE:HAS[~name__[X]] {}` inside `@UPGRADES`), and the part stays unequal only in its drag keys, which
  the guard keeps (intended, below). The first-match rule for a delete without `:HAS` is kept: applying all matches to every body delete took the unequal
  count from 275 to 277 (five cache children that ours lacks: `MODEL` on three fairings, `FXModuleAnimateThrottle` on two Poodle engines), so the cache keeps the stock nodes those deletes do not reach.
- **Intended now: 273** = 267 (plan 1729 guard) + 5 `ModuleParachute` vs `RealChuteFAR` (the cache's `RealChuteFAR` is the rename the guard declines; the classifier counts
  it as guarded when ours keeps `ModuleParachute`) + 1 `proceduralTankRCS` (above).
- **Open: 2.**
  - 1 NodesCtr: `NearFutureLaunchVehicles/Localization/ja.cfg` holds an `@PART[nflv-cluster-mount-lower-5-4]` block the file ends inside. Plan 1779 drops such a
    block; the cache applies it (its first NODE is `Nodes_R2_12x_12`). The same mechanism as `FS_copterCockpit` (§11.6), so the owner's plan 1779 decision decides it
    and this plan does not change it. `[C]` for the mechanism (the dropped-block list of the corpus names this file and four others: `FS_copterCockpit`,
    `XenonHallThrusters/NFPropulsionXenonHETsWaterfall.cfg` (a `@PART` block), `TweakScale/patches/020_ScaleExponents.cfg` (a `TWEAKSCALEEXPONENTS:NEEDS[TweakScaleExperimental]`
    block) and this file; the test's pinned counts hold with all four, so none of them adds a compared unequal part.
  - 1 rocketNoseCone_size4 `tags`: the source line is `tags = tags = #autoLOC_500153` (a doubled key). The cache keeps the value as written; our `tags` word rule
    (§10, plan 2201) resolves the `#autoLOC` word. Cause not traced (`[H]`: the cache may not resolve a word after a second `=`; the one part is no evidence for a rule).
- **The tags rule, counted both ways** (`tagsMadeEqual`, `tagsMadeUnequal` in the test): 66 parts are equal only with the rule, 1 only without it. Plan 2201 wrote
  81 and 16. The net (65, 405 to 340) is the same; the split is not reproduced on this tree, and the test pins 66 and 1.
- **Excluded nodes**: the four `ExcludedNodes` still differ (`excludedNowEqual` is asserted 0, so an excluded node that starts to equal the cache must come off the list).
- **Tried and not kept**: a body delete with all matches for every `!`/`-` (277 unequal instead of 275; `!MODEL {}` removes one MODEL and the cache keeps the stock one; see §10).
  Plan 2201's plain-node `-` rule stays out (§11.6): rule (a) above is limited to copies, and the four excluded TweakScale top-level nodes keep their `-` lines.
- **Checks**: `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors. `PatchOracle669Tests` 3 of 3,
  `PatchApply660Tests` and the other `Periapsis.Data.Tests` patch and dialect tests 121 of 121 (`PERIAPSIS_KSP_INSTALL`, `PERIAPSIS_MOD_CORPUS` set).

### 11.8 The `MM_PATCH_LOOP` rule on the realism copy (plan 2332 slice M) `[C]` for the counts

Measured on the realism copy (`PERIAPSIS_RSS_CORPUS`), before and after the loop rule of §10:

- Parts that still held the node: **83 of 734 before, 0 of 734 after**. The loop ran 159 rounds in all and stopped at the cap in none.
- `asasmodule1-2` `PitchTorque` (reaction wheel): **10.6147415375937** after, against the cache's 10.6147415375939 (before: the solver's first step only).
- Oracle equal count (`RssPatchOracleTests`, 640 parts in the cache): **448 of 640 before, 512 of 640 after** (stock 442 to 503 of 628, mod 6 to 9 of 12). The
  threshold in the test is now 512.
- The modtest copy (`PatchOracle669Tests`): 1185 of 1460 before and after.
