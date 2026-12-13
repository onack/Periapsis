# Plan 2333: Procedural Fairings through the native host

**Status:** implemented on branch `pf-fairings` (2026-12-13).
**Fixes:** none (no known-bugs entry existed).

## Problem

Procedural Fairings (fairing bases, and sides the mod shapes around the payload) had no row and did not run: its DLL needed ROUtils and the
community fixes, 22 of its methods referenced 30 stand-in members that did not exist, and its part windows threw on the `S4` number format.

## Goals

1. The DLL loads and its parts are in the catalogue with no module blocking them.
2. In the editor a base under a payload with sides attached: the mod builds the sides' mesh around the payload, and the head draws it.
3. In flight the fairing has mass; staging sends the sides off as debris and exposes the payload.
4. The base's decoupler separates.

## What was done

- Stand-in members the DLL binds to (`FairingMembers.cs`, `FairingMathMembers.cs`, `FairingPhysicsMembers.cs` and additions in the existing files): 0 of 297 methods blocked, and ROUtils' drag cube tool binds whole.
- `FieldFormat.Text`: the `S`/`S<n>` (SI prefix) number format the mod's fields use; an unknown format shows the plain value instead of throwing.
- `ModuleDecouplerBase.Decouple`/`DecoupleAction`/`ToggleStaging` and `ModuleAnimateGeneric.Toggle` are events and actions as the mod expects; `ModuleAnimateGeneric` is a stock companion module.
- `Part.FindModelTransform` prefers a match below the model root (the mod's mesh object is named like the root).
- The fallback box collider sits on its own child object: the mod's collider pool destroyed the collider's object, which was the whole model.
- The editor ship's stand-in parts are posed (`ExternalEditorCraftPart.AssemblyPose`); before, every part stood at the origin and the sides shaped themselves around nothing.
- `IExternalModuleProvider.EditorGeneratedMeshes(partId)`: the meshes a mod replaced on an editor ship part; `EditorScene.RefreshHiddenObjects` draws them (`EditorPartModels.ReplaceWithGeneratedMeshes`).
- Harness: `-harness editor-part-mods -mods-fairings` (`EditorCheck.ProceduralFairings.cs`).

## Outcome

- `ProceduralFairingsFromDllTests` (install tier, needs `PERIAPSIS_MOD_CORPUS`): 6/6. Editor side mesh 602 vertices, top 3.494 m above its node
  over a tank top of 2.275 m; negative control (ship unposed) 2.094 m. Pad: vessels 1, 3, 4 over the two presses.
- `FieldFormatTests` 2/2 (negative control: `ToString("S4")` throws).
- Not done: drag and shielding not measured, the drag-time editor shape not checked (known-bugs).

### Second round (coordinator review of the screenshots)

Two faults in the first round's pictures:

1. **A gap down the front of the fairing.** Neither the mesh nor the twin's reflection was at fault: in the editor's ship the two halves cover
   -90 to 90 and 90 to 270 degrees around the base's axis. In flight each side's mesh stood around its own origin, so each half's tip sat
   over its own part, 0.5 m off the axis. The mod works out the mesh offset (`meshPos`) and moves the side to the base's connect node in the
   editor only. In flight it reads them from the craft file, and our craft file held neither. Fix: before a save or a launch,
   `ExternalModules.KeepReshapedModuleStates` copies two things into the draft for every part whose mesh a mod rebuilt in the editor's ship:
   the MODULE nodes its modules save there (`EditorShipSavedNodes`) and its pose (`EditorShipPartPose`). The original's craft file holds the
   same. Test `Fairing_sides_close_into_one_nose_in_flight`: craft from the editor, each tip 0.025 m off the axis, widest gap around it
   14.1 degrees (the mod's segment step is 15). Negative control (the bare craft file): 0.500 m and 35.8 degrees.
2. **The sides did not move away.** Three things were wrong:
   - the mod's impulse (`Part.AddImpulse`) went to the part's aerodynamic force, which only the controlled vessel reads;
   - a hosted mod's load on any vessel but the controlled one was dropped;
   - the side flew at its config mass, 0.1 kg. The mod's shell mass (about 4 kg) comes from a module that needs the base around it, and the
     sim reads a part's module mass from a throwaway editor part.

   Fixes:
   - `AddImpulse` goes to the part's body as an impulse.
   - `DemoFreePlaySession.ApplyExternalLoadToPiece` changes a free piece's speed by force x step / mass. This covers a piece in the bubble or
     on rails, not one on the ground: under 50 m a piece on rails is not re-elementised.
   - `NativeModuleProvider.RefreshModuleMass` reports a module mass that differs from the throwaway editor part's, every tenth step. It uses
     the KIS mass-change path.
   - A piece flying in the bubble keeps its live state when its mass changes. Dropping it for the world's stale record put a side on the pad
     back on a radial path, and the rails step threw.

   Test `Fairing_sides_are_pushed_away_from_the_payload` (in a 100 km orbit): both sides 10.10 m from the payload 2 s after the press, that
   is 5 m/s, against 1.34 m with the decoupler's push set to zero (the negative control). The pad test asserts a side flies at 4.1 kg (it was
   0.1 kg).
- Harness `-mods-fairings` (now: pad, then a debug circular orbit, then the presses) passed with 2 pushes; screenshots in the hand-back.
  The sun is behind the planet in the orbit shots (night side), so the sides read dark.
