# 2185: a KIS item with no volume of its own reads its model's volume, not 0 L

**Status:** done on branch `2185-kis-item-volume` (from `origin/main`), uncommitted until the owner asks. Closes the known-bug "Kerbal Inventory System on a person outside: an item with no volume of its own counts 0 L" (plan 2119).

## Problem

KIS takes an item's volume from its `volumeOverride` or, without one, from the bounds of its part's renderers (`PartUtilsImpl.GetPartVolume(Part)`; measured below: the bounds' volume in litres). A stand-in prefab with no drawn geometry of its own gave KIS nothing to measure, so the item read 0 L and a person's 110 L backpack took it without limit. The stand-ins built from a part's model roots have their meshes; a part without them (the wrench, the screwdriver, the struts, a container whose model the native host builds no mesh from, and any part made with no model roots) did not.

## Change

- `modhost/Runtime/NativeWorld.cs`: `NativePartHost.PrefabOf` (the full prefab, once per part) calls a new `AddVolumeBounds` after the model is built. When the prefab has no mesh with vertices of its own, it adds a child `volumeBounds` under the model object: a `MeshFilter` whose mesh is the box `PartMeshBounds` (`data/Parts/PartMeshBounds.cs`, the install's model extents the drag cubes use) gives for the part, and a `MeshRenderer` on the same object (KIS reads the renderer's bounds). The prefab is set inactive, so nothing is drawn. A part with drawn meshes is left as it is. `NativeWorld.InstallRoot` (new, internal) gives the install folder the box is read from.
- `modhost/Stubs/Assembly-CSharp/World.cs`: `ProtoPartResourceSnapshot` gets the `(ConfigNode)` constructor KIS's `PartNodeUtils.GetResources` calls (it threw `MissingMethodException` for any part with a RESOURCE node). Before the volume fix that path was reached only by a 0 L item; with real volumes a small part with resources reaches it.
- `modhost/Tests/KisInventoryFromDllTests.cs`: new `Kis_backpack_gives_a_stock_part_with_no_drawn_mesh_its_model_volume_and_refuses_a_large_stock_tank` (the wrench is taken with its volume, a stock fuel tank is refused by the 110 L cap). The pylon test `Kis_backpack_takes_the_carriable_pylon_...` is rewritten as `Kis_backpack_refuses_the_carriable_pylon_by_its_volume_...` (see Outcome). The existing `Kis_backpack_takes_a_stock_item_into_the_first_free_slot_and_refuses_one_over_the_volume_cap_or_with_no_slot` is unchanged and passes.

Not changed: a part in flight (an instance) gets no box; KIS reads an item's volume from the prefab the item is made from.

## Outcome

Volumes by KIS's own `PartUtilsImpl.GetPartVolume(Part)` (litres), measured in the install test with `PERIAPSIS_MOD_CORPUS` (KSP-modtest) and `PERIAPSIS_KSP_INSTALL`:

| Part | Source of the geometry | KIS volume (L) |
|---|---|---|
| KIS_wrench | model box (no drawn meshes) | 0.22 |
| KIS_electricScrewdriver | model box | 3.60 |
| KIS_golfclub | model box | 7.85 |
| KIS_evapropellant | model box | 6.03 |
| KIS_beer / KIS_taco | model box | 0.49 / 0.35 |
| KIS_bomb1 | model box | 2.17 |
| KIS_Container1 | model box (0.825 m cube) | 561.5 |
| KAS_PortPylon | model box | 325.3 (1,332 with its drawn meshes) |
| strutCube | drawn meshes | 12.56 |
| fuelTankSmallFlat / fuelTankSmall / fuelTank | drawn meshes (model roots) | 1,074 / 1,816 / 3,051 |
| SEP_Box | drawn meshes; `volumeOverride` 3 L is the item's | 198.6 (item volume 3) |
| RadialDrill | `volumeOverride` | 2,637 (item volume) |

The box volume is the bounds' volume in litres (for the wrench, 0.230 x 0.023 x 0.043 m = 0.228 L against 0.225 read). Before the change the wrench, the screwdriver, the golf club, the container, the pylon (without its drawn meshes) and a stock fuel tank without model roots all read 0 L.

Consequences, measured in the test run:
- A stock fuel tank is refused by the 110 L cap (it was taken with 0 L). The wrench goes in with 0.22 L.
- **The KAS pylon is refused.** Plan 2131 recorded it as taken by the backpack; that held only because its prefab read 0 L. KIS's `VolumeAvailableFor` counts the item's own volume against the cap even for a `carriable` item (the flag is true; the rule still says no at 325 L, and at 1,332 L with its meshes). The pylon test is rewritten to say so; the wrench goes in and the radial drill is still refused. Whether a carriable part should be allowed into a backpack regardless of volume is the owner's call, not this plan's.

Tests:
- `dotnet build` of `Periapsis.sln` and `modhost/Tests/Periapsis.ModHost.Native.Tests.csproj`, `--no-incremental`: 0 errors, 0 warnings.
- Targeted with `PERIAPSIS_MOD_CORPUS` (KSP-modtest) and `PERIAPSIS_KSP_INSTALL`: `KisInventoryFromDllTests` 17 passed, 0 failed (including the backpack test and the new one). `KisGroundItem`, `KisCarryClick` and `KisInventoryGuiIl` with the corpus: 18 passed, 0 failed. Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): ModHost.Native 676 passed (8 skipped), Data 1399 passed, Sim 6375 passed (1 skipped), 0 failed.

## Fixes

- `docs/plans/known-bugs.md`: the entry "Kerbal Inventory System on a person outside: an item with no volume of its own counts 0 L (plan 2119)" is deleted (solved here).
