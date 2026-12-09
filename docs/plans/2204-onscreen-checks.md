# Plan 2204: on-screen checks of three recent fixes

**Status:** harness work done on branch `2204-onscreen-checks` (from `origin/main` f8b8a02d), uncommitted until the builds and tests below finish.

## Purpose

Three fixes landed without a picture being looked at. For each: find the commit, reach it in a harness run, take a screenshot, look at it.

## Per-item outcome

### 1. `10ddaa95` (plan 2182): a picked-up procedural part's ghost uses its own size

**Verdict: verified on screen.** The ghost in hand is drawn from the procedural tank's generated mesh at its picked size, not as the 1 m default box.

- Run: `editor-part-mods -mods-procparts` against `KSP-modtest`, mods `KSPCommunityFixes,ROUtils,ProceduralParts` (native layer on), `C:\tmp\w2204-pp3`.
- Harness: after the window's changes, `PickOff` takes the tank into the hand; `heldMeshesWorldSize` is read from the drawn holder; `editor-procparts-ghost.png`.
- Measured: placed bounds before the pick `1.25 x 0.5 x 1.25 m`; held generated ends `1.25 x 1.25 x 0.5 m`, generated sides the same. The axis labels differ because the held pose is turned; the extents agree.
- Picture: `C:\tmp\w2204-pp3\editor-procparts-ghost.png` shows "In hand: proceduralTankLiquid" as a wide, short generated tank.
- Not shown: a before picture from `origin/main`. The before-fix behaviour (1 m box) was not photographed in this plan.

### 2. `87896504` (plan 2188): typed size field for unlimited sliders

**Verdict: verified on screen.** The unlimited Diameter and Length sliders show a typed number entry beside them, and a typed value is applied.

- Run: as above, `C:\tmp\w2204-pp3`. Typed `12` into length and `4` into diameter.
- Measured: `lengthTypedEntry: true`, `diameterTypedEntry: true`; after the set, `Length: 12.0`, `Diameter: 4.0`; placed bounds `4 x 12 x 4 m`.
- Picture: `C:\tmp\w2204-pp3\editor-procparts-set.png` shows the window with the number entries "4" and "12" beside the sliders.
- Observation, not a 2204 bug: the Shape chooser (Cylinder) step after the set reset the tank to `1.25 x 0.5 x 1.25 m` (the reloaded craft also measures that). Whether a shape change should keep typed sizes is a design question, not checked here.
- Earlier run `C:\tmp\w2204-pp` (mods without KSPCommunityFixes) failed: ROUtils would not load, so the tank had no typed entries (`lengthTypedEntry: false`) and was a 1 m box. That failure was the mod set, not the code.

### 3. `92838a27` (plan 2181): the flag patch on a person's pack shows the agency flag

**Verdict: not verified.** The close-up pictures exist, but none shows the agency flag clearly on the pack.

- Run: `-harness eva -site orbit` on the stock install with `PERIAPSIS_EVA_CLOSE=1 PERIAPSIS_EVA_RADIUS=0.9`.
  - Bearing 180 (`C:\tmp\w2204-eva2\eva-fig-jetpack.png`): the figure shot is occluded by the craft hull; the picture shows the craft, not the pack.
  - Bearing 90 (`C:\tmp\w2204-eva3\eva-fig-jetpack.png`): the pack is visible from the side. A patch with "KERBAL SPACE PROGRAM" lettering sits on the pack. Whether that is the agency flag texture or the prefab's placeholder cannot be settled from this picture; there is no before picture and the planted flag does not show in the same frame.
- Harness report: `packFlagFollows: ok` (worst offset spread 0 mm, limit 2 mm) in the EVA JSON, so the patch follows the pack. That is the placement check, not the texture check.
- Next step, not done here: a before/after pair (the agency flag swapped on the pack, or the placeholder texture rendered beside it) and a crop of the patch. A bearing where the hull does not occlude the pack (roughly 90 or 270 with the radius at 0.9) gives the view.

## Harness changes in this plan

- `godot/Scripts/Ui/PartWindow.cs`: `UnboundedEntryFor(actionId)`, a public accessor for the typed entry of an unlimited slider (plan 2188). Read-only.
- `godot/Scripts/Harness/Editor/EditorCheck.ProceduralParts.cs`: types into the unlimited entry when present (defaults 12 and 4, env `PERIAPSIS_PROCPARTS_LENGTH` / `_DIAMETER`); after the choosers, picks the tank into the hand and records `boundsBeforePick`, `heldMeshesWorldSize`, `entriesAfterPickCancel`, and shoots `editor-procparts-ghost.png`.

## Run notes

- Use `--path <worktree>/godot`. A run launched with a `cd` inside a backgrounded command used the main checkout's `godot/` project and ran old code; its JSON lacked the new keys. Nothing was written under the main checkout by the harness itself, though the editor may have written import caches there.
- The modded set needs `KSPCommunityFixes` as well as `ROUtils` and `ProceduralParts`.
- `PERIAPSIS_EVA_CLOSE=1` is needed for the close-up figure pictures (`eva-fig-jetpack.png`).
