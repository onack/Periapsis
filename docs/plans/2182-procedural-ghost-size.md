# Plan 2182: a picked-up procedural part's ghost takes its own size

**Status:** done on branch `2182-procedural-ghost-size` (from `origin/main`), committed, not pushed or merged.

**Fixes:** known-bugs entry "Procedural Parts: a picked-up part's ghost is drawn at the default size (plan 2110)" (deleted; its slider note moved to its own entry, "the slider of an unlimited size stops 20 units past its minimum").

## Problem

Plan 2110 made a procedural part (Procedural Parts' tank, decoupler, SRB) draw in the editor from the meshes its DLL module builds, so the placed part shows its
resized shape. The ghost (the part in hand) was still drawn at the module's default size: `EditorScene.SetGhost` called
`ExternalModules.PartScale(handDefinition, null)`, with no kept module nodes. A procedural part that was resized and then picked up therefore showed its
default shape in the hand, and the placed copy took its own shape.

## Change

- `EditorScene.SetGhost` and `SetGhostRigid` take an optional `kept` list, one entry per ghost holder (the picked-up entry's `KeptModules`, or null for a part
  from the catalogue). The generated meshes are built with `PartScale(handDefinition, kept[i])`, the same call the placed part uses (`Rebuild`, plan 1868).
- A ghost is reused only while its part, size and kept nodes are the same. The kept nodes are compared by identity: `_ghostKept` is kept parallel to
  `_ghosts`. Without this, picking up a second procedural part of the same type and size would reuse the first one's meshes.
- `EditorPlacementController.ShowGhost` builds the list alongside the part and size lists: the part in hand (`HandKept`), each picked-up branch member
  (`AppendBranch`, from `subtree[i].KeptModules`), and each symmetry copy's hand part.
- The ghost's size (`sizeRatio`) already came from the entry's kept nodes (plan 1804); only the generated meshes were missing them.

## Tests

The choice is "which kept nodes does a ghost holder get", and that lives in the Godot head (ghost holders, identity reuse), so no unit test was added: a test
would need the head. The sim side (`ExternalModules.PartScale`) is unchanged.

## Verification

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: see the hand-back note.
- Quick tier: see the hand-back note.
- Harness: `editor-part-mods -mods-procparts` (`PERIAPSIS_PROCPARTS_PART`) needs an install with `GameData/ProceduralParts` and the native mod layer. The reference
  install available to this agent has no such folder, so the resize / pick-up / PNG check was not run. Not verified: the ghost in hand matches the placed part in a picture.

## Outcome

Not measured in a picture yet. Expected: a resized procedural part picked up in the editor is drawn in the hand at its resized shape, the same as the placed copy.
