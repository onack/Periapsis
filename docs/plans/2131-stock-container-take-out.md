# Plan 2131: dragging an item out of a stock inventory window onto the ground

**Status:** implemented on branch `stock-container-kis` (from `experimental-native-modssupport`), committed, not pushed. Owner pre-approved the fix.

## Problem (owner playtest, full mod set, EVA)

A GP-20 Pylon (`KAS.PortPylon`, stock `ModuleCargoPart` 325 L) sits in a stock SEQ-9 container (stock `ModuleInventoryPart`, 650 L) on a craft. Outside, the owner could not
get it out: dragging it to a KIS slot showed the "denied" cursor, dragging it to the floor did nothing, G did nothing.

## What the original does (read from the install's data and from KIS as it runs in our host)

- KIS 1.x is a second, separate inventory system. It does **not** replace the stock one: the install's `KIS/Patches/MM-StockParts.cfg` adds a `ModuleKISInventory` (650 L, 3 x 4)
  to `cargoContainer` (the SEQ-9) *beside* its stock `ModuleInventoryPart`, and the kerbal keeps the stock backpack (2 slots, 40 L, 65 kg) beside KIS's (2 x 4 slots, 110 L).
  The stock window and KIS's window do not exchange items: nothing in KIS reads a stock inventory, so the "denied" cursor over a KIS slot is right.
- The pylon is not refused by KIS for its volume: the install's `KAS/Patches/MM-KIS.cfg` makes it `carriable`, and a carried part's volume is not counted in the cap. Run through KIS in
  the host it goes into the 110 L backpack; the radial drill (2,637 L override) is refused by the same call (`Kis_backpack_takes_the_carriable_pylon_...`).
  **Correction (plan 2185):** that held only because the pylon's stand-in read 0 L. With its model's volume (325 L by its box, 1,332 L with its drawn meshes) KIS's volume rule refuses it even though it is `carriable`; the test is now `Kis_backpack_refuses_the_carriable_pylon_by_its_volume_...`.
- In the original, a stack dragged out of a stock inventory window (a container's or the person's own) and released over the world, outside every window, is put on the ground in front
  of the kerbal. The world is the drop target. (Owner/coordinator statement of the original's behaviour; the install's data says nothing about the controls.)

## Cause in the sim

Plan 2119 slice 8 hid the person's stock slots and the stock crane for a person with KIS's backpack. The only way an item left a stock container was a transfer to those hidden slots,
which also refuses anything over 40 L. Placing on the ground (`PlaceItem`) worked only from the person's own slots by a click, and nothing took a drop over the world.

A second fault, found by running KIS on the dropped item: a stored item carries the config's dotted name (`KAS.PortPylon`), a craft's parts and the mods' stand-ins made for them are
keyed by the underscored one (`KAS_PortPylon`), so a lying item with the dotted name had **no stand-in part** and KIS's grab could not see it.

## Fix

- `DemoFreePlaySession.PlaceContainerItem(vessel, part, slot)` (action `inv.place:<vessel>:<part>:<slot>`, now accepting a container as well as the person's own slots): one item of a
  container within reach goes onto the ground in front of the person as a free item (`PlaceItem`'s code, shared in `PutItemOnGround`). Gates: outside, off the ladder, on the ground, in
  reach, something in the slot, not heavier than the construction lift limit (`ConstructionMassRefusal`). `PutItemOnGround` names the part by its catalogue key (dots as underscores).
- `godot/Scripts/Ui/InventoryWorldDrop.cs`: a full-screen control, the first child of `PartWindows` (behind every window), ignoring the mouse (world clicks pass) except while an inventory
  drag that can be put on the ground is under way, when it takes the drop no window took. `PartWindow` gives every filled flight cell (container or the person's own) a
  `RemoveFromSource` that runs `inv.place:`; the drop on the overlay runs it. The end of any drag clears the drag state.
- No new UI (no strip, no click bridge to KIS's backpack, no new strings).

## Not done / not verified

- The real mouse drag (press, move, release over the world) was not driven; the harness calls the cell's `_GetDragData` and the overlay's `_CanDropData`/`_DropData` directly.
  The overlay's mouse filter switching and `NotificationDragEnd` are engine behaviour I did not observe.
- Attaching straight out of a stock container to the craft (stock: engineer in construction mode; with KIS that is KIS's pointer and tools).

## Tests

- `tests/Periapsis.Sim.Tests/ContainerTakeOutTests.cs`: a 325 L item is refused by `TransferItem` (40 L person) and goes to the ground by the action, named by its catalogue key; a 400 kg
  item is refused with the reason (negative control: a light one goes); out of reach, empty slot and the person's own row refused; a KIS person's item leaves the container without
  touching the mod's backpack; the person's own stock cell drops too.
- `modhost/Tests/KisInventoryFromDllTests.cs`: the backpack takes the carriable pylon and still refuses a part over the cap.
- `modhost/Tests/KisGroundItemTests.cs` (`PERIAPSIS_MOD_CORPUS`, KIS and KAS loaded): the pylon is put in a stock SEQ-9 in the craft file, dropped by `inv.place:`; it is a flight part with
  KAS's link target and KIS's item module, and KIS's own release path (what a grab ends in over the backpack) takes it into the person's backpack (negative control: a part id that is not in
  the flight is refused). Before the name fix the item had no flight part.
- Harness: `-harness science -science-script kits` drags a kit from a cockpit's window onto the world overlay and reads one more item on the ground (`science-container-ground-*.png`);
  the scenario's check of the repair button's tooltip had a stale wording (a one-line fix, failing before this plan too).
