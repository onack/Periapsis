# Plan 2280: DMagic part models

**Branch:** `2280-dmagic-part-models`. **Task doc:** `2280-dmagic-part-models-task.md`.
**Provenance:** [P]. Config text and file listings of the owner's modded copy (CKAN set; DMagic Orbital Science, `GameData/DMagicOrbitalScience/UniversalStorage`). The causes come from the files; the before and after counts from the editor harness (`-mods-shots`), not from reading the pictures. No decompiled code.

Owner report (known-bugs, plan 1472): 13 DMagic parts draw the placeholder cube.

## Causes: all 13 are the same path fault

Each part's config has two `MODEL` blocks. The first names `UniversalStorage/Parts/US_1M110_Wedge_ScienceBay/model`, a model of the
Universal Storage mod, which the modded copy does not have (no `UniversalStorage` folder). The second names the part's own model under
`DMagicOrbitalScience/UniversalStorage/...` (`parent` = the absent wedge), and that file exists; its textures exist too. The resolver took the
first block, found no file, and drew the placeholder. The second block was never read.

| Part | Own model (exists) | Textures |
|---|---|---|
| dmUSAsert | `USASERT/modelASERT.mu` | ASERT_DIFF, NRM, EMIT, Stock_US (5, present) |
| dmUSGoo | `USGooMat/US_Goo.mu` | none named |
| dmUSMat | `USGooMat/US_Mat.mu` | none named |
| dmUSGoreSat | `USGoreSat/modelGoreSat.mu` | GoreSat, Scope (present) |
| dmUSImagingPlatform | `USImagingPlatform/modelImagingPlatform.mu` | Imager, Scope (present) |
| dmUSMagBoom | `USProbeSci/modelMAG.mu` | none named |
| USRPWS | `USProbeSci/modelRPWS.mu` | none named |
| dmUSScope | `USScope/modelScope.mu` | Scope (present) |
| dmUSSoilMoisture | `USSoilMoisture/modelSoilMoisture.mu` | SoilMoisture, Scope (present) |
| dmUSSolarParticles | `USSolarParticles/modelSolar.mu` | SPC (4, present) |
| dmUSAccGrav | `USStock/ACCGRAV.mu` | none named |
| dmUSAtmosSense | `USStock/ATMOSSENSE.mu` | none named |
| dmUSPresTemp | `USStock/PRESTEMP.mu` | none named |

Not a format, texture or mesh-rule fault: the own models parse (the editor builds them) and the textures resolve. The dmUS2 parts
(`UniversalStorageScience`) name their own in-folder models directly and are not in this set.

## Fix (data layer, one rule for every head)

`PartModelPathResolver.PrimaryModelIndex`: the first `MODEL` block, unless its file is missing and a later block's file exists; then that
block. `PartModelPathResolver.ModelBlocks` lists the blocks that name a model. The resolver, `PartModelBlocks.Extras` (every block but the
primary), `PartModelBlocks.FirstPlacement` (its own position, rotation and scale) and `PartTextureMap.Read` (its texture lines) all take the
same block. A part whose first block exists is unchanged. A part with no present block keeps the old named path (still the placeholder).

Assumption [H]: the block's `parent` is the absent wedge, so the block is drawn at the part root with its own placement. With the wedge
installed the original would attach it to the wedge's transform; the wedge is not in the install, so there is nothing else to draw.

## Verification

- Before (origin/main, same harness and copy): **0 of 13 drawn**, 13 placeholders, log "no model file resolved" for each
  (`/c/tmp/2280-b2/` run; pictures `editor-part-<name>-a.png`).
- After: **13 of 13 drawn**, no placeholder, no "no model file" line, no `notex` mesh (`/c/tmp/2280-a1/`). Pictures looked at: dmUSAsert
  (the dish with its blue emissive band), dmUSGoo (canister), dmUSMagBoom (tank and boom), dmUSPresTemp (gauge block, back view). Sun at
  elevation 70 (`-sun-elevation 70`).
- Unit tests: `PartModelPathResolverTests` (3 new: a missing first block draws the first present later one; none present keeps the named
  path; a present first block is kept).
- Quick tier and `dotnet build` of `godot/`: see the task doc.

## Left open

- The harness run covered the 13 parts in the editor only. Flight (the same resolver, `VesselNodes`) was not run.
- The other parts with a missing first `MODEL` were not surveyed beyond the 13. A stock part with a present first block is unchanged; the
  75 install-backed tests of multi-block, shroud, fairing, texture and ladder parts pass against the reference install (see the task doc).
- Pictures are in temporary folders, not the repo.
