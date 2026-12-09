# Plan 2198: KIS item icons show the parts

**Status:** implemented on branch `2198-kis-item-icons` (from `origin/main`), committed, not pushed or merged. Picture checked (see Outcome).

## Problem

KIS draws each inventory item's icon with `KIS_IconViewer`: a camera on its own layer looks at a copy of the part's icon model and writes a `RenderTexture` that the window draws (plan 1901). Our stand-in prefabs have few or no meshes, so the icons were a dot or empty (`known-bugs.md`, the KIS entry, plans 2128 and 2190). The editor's parts list already has a picture of every part (`PartPreviewRenderer`, plan 317): the part's own model, framed three-quarter under a key light.

## Change

The approach touches least: KIS keeps its own logic and its own camera. We only change which picture the head draws for a KIS icon.

- **Host: the icon's render names its part.** `NativeWorld.IconPrefabOf` takes the part name and registers each mesh of the part's icon model in `CameraRaster.MeshParts` (a `ConditionalWeakTable<Mesh, string>`). KIS's icon copies the renderers, and a copied `MeshFilter` keeps the same `Mesh` (`Instantiate` copies fields), so the drawn mesh still names the part. `CameraRaster.RenderCore` records on each render target the part of its first visible mesh that has one (`DrawnParts`; removed when none).
- **Host: the key carries the part.** `NativeModuleProvider.PublishedRenderTexture` calls `ExternalTextures.SetPart(key, part)` for a render texture that shows a part. `ExternalTextures` (sim, engine-neutral) gets `SetPart` and `PartOf`, cleared with the pictures.
- **Head: the editor's picture replaces it.** `ExternalGuiLayer.PartPictures` is the editor's `PartPreviewRenderer`, set in `VesselEditor._Ready` and cleared in `_ExitTree`. `DrawPicture` and `PictureLoaded` use `PartPictureOf(key)`: the part's picture when it is rendered, else the provider's own picture. The picture is the whole part (the mod's UV does not apply to it). A part not rendered yet is asked for with `PartPreviewRenderer.Ensure` (a new call that does not drop the catalogue's queue) and the window is drawn again when it arrives (`_waitingParts`, polled in `_Process`). A part with no model is not asked again (`_unmodelled`).
- Outside the editor (flight), `PartPictures` is null and the mod's own picture stays.

No hand-port of KIS (plan 1728): KIS's icon camera, its copies and its window are unchanged.

## Tests

- `modhost/Tests/KisEditorContainerTests.cs`, `The_containers_inventory_button_...` (`KisCorpusFact`, `PERIAPSIS_MOD_CORPUS=KSP-modtest`): after the item is put in the container and the window rebuilt, the window's picture elements name `kis_concreteBase1` through `ExternalTextures.PartOf`. Passes (4 of 4 in the class).
- Quick tier, whole solution (`--filter "Tier!=Install&Tier!=Slow"`): `Periapsis.ModHost.Native.Tests` 679 passed (8 skipped), `Periapsis.Data.Tests` 1399 passed, `Periapsis.Sim.Tests` 6383 passed (1 skipped). Three `Passed!` lines, 0 failed.
- `--no-incremental` builds of `godot/Periapsis.Godot.csproj` and `modhost/Tests/Periapsis.ModHost.Native.Tests.csproj`: 0 warnings.

## Picture check

`-harness editor-part-mods -mods-kis-editor-ui -mods KIS -install KSP-modtest` (plan 2132's scenario: the container's part window, its Inventory button, a pylon base dropped into the window's first slot, the window dragged and the craft rebuilt). Runs in background with `--max-fps 30 --audio-driver Dummy`, fresh temp `-saves`/`-content-settings`/`-game-settings`. Passed.

- Picture: `C:/tmp/w2198-run3/kisui-3-item-in-slot.png`. The KIS window (SEQ-9 Container Module, 338 by 240) shows the container's picture at the top left (the container's editor picture) and the pylon base in the first slot (a grey block, the editor's picture of `kis_concreteBase1`, small in a 40 px slot). Text: `Volume: 409 L / 650 L`, `Mass: 450 kg`.
- Check that the head drew the editor's pictures (a temporary log line, removed before the commit): `[TEMP-2198] part picture drawn for cargoContainer` (510 lines) and `... for kis_concreteBase1` (708 lines) in `C:/tmp/w2198-run3/godot.log`.
- Not photographed: the person's backpack window in flight (`-mods-kis-fps` path), and a before picture of this build (the KIS slot before the change was a dot for the wrench, per the known-bugs entry).

## Outcome

- Done: the item icons in a KIS container window draw the part's editor picture; the container's own picture uses its editor picture too.
- Limits:
  - A part whose icon model has no mesh (a stand-in with no meshes) names no part, so KIS's own picture stays for it.
  - In flight there are no editor pictures, so KIS's own pictures stay there (the person's window too).
  - A part's picture arrives a few frames after the window first shows: the slot shows KIS's own picture until then.
  - In the 40 px slot the editor's picture is small: the shape reads, the detail does not.
- Cost: one editor picture per part per session, shared with the catalogue (the editor renders a part's picture once and keeps it); a part with no model is marked and not asked again. The per-frame work is a dictionary lookup per icon. Not measured in ms.

## Follow-up: in flight

Flight is where KIS is mostly used (the person's backpack, containers on EVA), so the flight head gets part pictures too.

- `ExternalGuiLayer.PartPictureMaker` (an instance property, set by `Boot.cs` on the flight HUD's layer): the layer calls it once, on the first window that shows a part, and adds the renderer it returns as a child (`PartPictures`). A flight with no such window makes no renderer, so the per-frame cost is zero then. The renderer clears `PartPictures` when it leaves the tree.
- The flight renderer is a `PartPreviewRenderer` over `EditorPartModels` of the part catalogue and the install's `GameData`, the same as the editor's.
- Build: `--no-incremental` 0 warnings. Quick tier: 679 / 1399 / 6383 passed, 0 failed.
- Not verified in a picture: the person's backpack window. The `-mods-kis-gui` flow seats the person in the pod (`mk1pod_v2` must be in `-mods-part-list`; with it the launch carries 5 parts and the pod's Go EVA button exists), but no EVA or drop happened in the two flight runs (`C:/tmp/w2198-run4`, `C:/tmp/w2198-run5`: the report has no `kisFps` block and no picture). The flight path is therefore built but not seen working.

## Fixes

`known-bugs.md`: the KIS entry "the person's portrait in the inventory window" is narrowed by this plan. Its sentence on the item icons (small, a dot for the wrench) is deleted; the title names plan 2198 as a narrowing.
