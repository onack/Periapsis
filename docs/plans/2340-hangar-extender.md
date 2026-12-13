# Plan 2340: Hangar Extender widens our editor

**Status:** implemented on branch `hangar-extender`, not merged or pushed.

## Problem

The Hangar Extender mod (`GameData/FShangarExtender`, `HangerExtenderExtended.dll` 3.6.1) lets a player build crafts larger than the buildings. In
the original it widens the editor's limits; in our editor nothing happened, because the native host had none of the editor objects the mod writes,
and our editor did not read any limits from a mod.

## What the mod touches

From the DLL's metadata (`docs/analysis-tools/modsigs`) and its published source (read, not copied; owner permission 2026-12-13):

- At start it waits for `EditorBounds.Instance`, the editor scene and a building root (roots named like `VABlvl3`, scenery like `VABscenery`), then
  divides `EditorBounds.cameraMinDistance` by its factor (setting `scalingFactor`, default 5).
- Its toolbar button (through ToolbarControl) toggles. Extend multiplies by the factor: the sizes of `constructionBounds` and `cameraOffsetBounds`,
  `cameraMaxDistance`, `VABCamera.maxDistance`/`maxHeight`, `SPHCamera.maxDistance`/`maxHeight`/`maxDisplaceX`/`maxDisplaceZ`, the fog distances and
  the spot lights' range; the editor camera's far plane and layer cull distances by twice the factor; the building root's scale by the factor; with
  `hideHangars` (default on) it disables the building's mesh renderers. Shrink is the exact inverse.
- Its hotkey reads `Event.current` in `Update`.

## Changes

- Stand-ins (`modhost/Stubs/Assembly-CSharp/EditorExtents.cs`): `EditorBounds`, `EditorCamera`, `VABCamera`, `SPHCamera`, `EditorLogic.switchEditorBtn`.
  Engine members (`modhost/Stubs/UnityEngine.CoreModule/EditorExtentMembers.cs`, `Rendering.cs`, `Objects.cs`): `Camera.layerCullDistances`,
  `GameObject.isStatic`, `Mesh.MarkDynamic`, `RenderSettings.fogStartDistance`/`fogEndDistance`, `Component.GetComponentsInChildren<T>(List<T>)`.
- Host (`modhost/Runtime/NativeModuleProvider.EditorExtents.cs`): the editor scene start makes the limit objects with fixed seeds, a building root
  with one mesh renderer and a scenery root, before the scene's addons; the scene end destroys them. `EditorLimits` reports the mod's changes as
  factors on the seeds (only the ratios leave the layer, so the seeds are arbitrary).
- Sim: `ExternalEditorLimits` (`sim/World/ExternalEditorLimits.cs`) and `IExternalModuleProvider.EditorLimits` (default: unchanged).
- Godot: `VesselEditor.Limits.cs` reads the factors every frame (a property read) and, when they change, applies them over the room's own frame:
  `EditorCamera.ScaleLimits` (nearest and farthest distance, top of the target's height range), `EditorScene.HallScale` (the hall the camera and the
  craft in hand are held in, scaled about its floor's centre), the camera no longer held to the shell's walls while the build space is widened, and
  `EditorInterior.HallVisible` (the room's model hidden, its lights kept). Factors of one give the room's own limits.
- Harness: `editor-part-mods -mods-editor-limits` (`EditorCheck.ModScenes.cs`).
- Docs: `ModCompatibilityNotes` row for `FShangarExtender`, docs/43 regenerated.

## Outcome

- `HangarExtenderFromDllTests` (install tier, `PERIAPSIS_MOD_CORPUS`): 3/3. The DLL binds whole: 12 types, 75 of 75 methods, 232 stand-in
  references, 0 missing, no blocked method. After start the limits read min distance 0.2, everything else 1; after the button all factors 5 and the
  building hidden; after a second press back to 1. The negative control (mod not selected) gives `Identity`.
- Harness with the mod (`-mods 000_Harmony,000_ClickThroughBlocker,001_ToolbarControl,FShangarExtender`): passed. VAB camera's farthest distance
  600 to 3,000 m, hall 187 x 96 x 198 m to 934 x 481 x 991 m, the camera's real distance at its farthest 30.5 m (held by the walls) to 601.7 m
  half a second after the zoom. Without the mod: passed, limits unchanged (600 m, 30.5 m).

### Second round: the building drawn scaled (owner, 2026-12-13)

With the mod's `hideHangars` setting off (set through the provider's settings pages, the game's difficulty settings, never the install), the press
scales the stand-in building root (`VABlvl3`) by the factor; the host already relayed it as `ExternalEditorLimits.BuildingScale`. Now
`EditorInterior.BuildingScale` puts it on the room's root object's own scale, as the original scales that object, so our building grows about the
root's pivot; the room's lights move out from that pivot and their ranges grow by the factor. The second press draws it at its own size again.

- Test `With_the_building_shown_its_scale_follows_the_button`: relayed building scale 1, then 5 with the building still drawn, then 1. Class 4/4.
- Harness `editor-part-mods -mods-editor-limits -show-building` (the Kerbal X loaded for scale): passed. Drawn scale 5 after the press, 1 after the
  second; camera farthest 600 to 3,000 m and back. Pictures: `editor-limits-shown-start.png`, `editor-limits-shown-extended.png` (at 600 m, the
  scaled building from outside its old walls), `editor-limits-shown-extended-near.png` (140 m: the craft beside props five times their size),
  `editor-limits-shown-shrunk.png`.

## Not done

- The ambient figures hang from the room's root object and scale with it; the mod keeps its crew objects at their own size.
- The hotkey is not tested (it reads `Event.current` outside a GUI pass).
- Far plane, fog and light ranges are not relayed: our editor's camera and lights do not use them for these distances.
