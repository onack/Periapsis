// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Inventory;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>kits</c> script of the <c>science</c> scenario (plan 452, for plan 451): an engineer goes outside carrying an EVA science kit and a stack of two repair kits, and the pick-up, place, EVA
/// Science and repair paths are driven through the handlers a click runs: the crew window's buttons, the person's own window (a click on a filled cell puts one on the ground), the lying item's
/// window (Take) and the broken part's window (Repair). The Aeris 4A is the craft; two of its gear parts are broken once the person stands on the ground.
/// </summary>
public sealed partial class ScienceCheck
{
    private Func<int>? _soundShots;
    private readonly List<string> _broken = new();
    private int _shotsAtStart;

    /// <summary>Gives the harness the count of repair sounds (the kit's clips) the head has started: a repair must start one.</summary>
    public void UseSoundShots(Func<int> shots) => _soundShots = shots;

    private VesselNodes? _vesselNodes;
    private readonly Dictionary<int, List<(Transform3D Transform, bool Visible)>> _lookBefore = new();
    private readonly List<int> _brokenIndices = new();

    /// <summary>Plan 1424: the drawn craft, so the check can free its nodes (what a load does) and compare the broken look drawn afterwards.</summary>
    public void UseVesselNodes(VesselNodes nodes) => _vesselNodes = nodes;

    /// <summary>The transform and visibility of every node under a part's holder: the look the part is drawn with.</summary>
    private List<(Transform3D Transform, bool Visible)> LookOf(int index)
    {
        var look = new List<(Transform3D, bool)>();
        void Walk(Node n)
        {
            if (n is Node3D n3)
                look.Add((n3.Transform, n3.Visible));
            foreach (var c in n.GetChildren())
                Walk(c);
        }
        if (_vesselNodes is not null && index < _vesselNodes.PartNodes.Count)
            Walk(_vesselNodes.PartNodes[index]);
        return look;
    }

    private bool LooksAlike(List<(Transform3D Transform, bool Visible)> a, List<(Transform3D Transform, bool Visible)> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Visible == p.Second.Visible && p.First.Transform.IsEqualApprox(p.Second.Transform));

    /// <summary>Plan 1424: steps that run first, while the craft is the drawn vessel: break two gear parts, record how they look, free the drawn nodes (what a load does), compare, and repair them again for the kit script.</summary>
    private void AddBrokenLookSteps()
    {
        _script.Insert(0, ("1424: break and record", () =>
        {
            var craft = CraftIndex();
            var parts = _session.World.Vessels[craft].AssemblyParts!;
            for (var i = 0; i < parts.Count && _brokenIndices.Count < 2; i++)
                if (_session.BreakableKindOf(parts[i].PartName) is BreakableKind.Leg or BreakableKind.Wheel && _session.BreakPart(craft, parts[i].PartInstanceId, "harness") is null)
                    _brokenIndices.Add(i);
            Check("plan 1424: two gear parts are broken for the look check", _brokenIndices.Count == 2, string.Join(",", _brokenIndices));
            return 10;
        }));
        _script.Insert(1, ("1424: freed", () =>
        {
            foreach (var i in _brokenIndices)
                _lookBefore[i] = LookOf(i);
            var rest = _brokenIndices.Count > 0 && _vesselNodes is not null;
            Check("plan 1424: the broken parts are drawn", rest && _lookBefore.Values.All(l => l.Count > 0), string.Join(",", _lookBefore.Select(kv => kv.Key + ":" + kv.Value.Count + ":" + _session.World.Vessels[CraftIndex()].AssemblyParts![kv.Key].PartName
                + ":held=" + _vesselNodes?.PartPoses[kv.Key]?.BrokenPoseHeld + ":strut=" + (_vesselNodes?.PartPoses[kv.Key]?.Suspension is not null) + ":partVisible=" + _vesselNodes?.PartNodes[kv.Key].Visible)));
            _vesselNodes?.Clear();
            return 10;
        }));
        _script.Insert(2, ("1424: compare, repair", () =>
        {
            var same = _brokenIndices.All(i => LooksAlike(_lookBefore[i], LookOf(i)));
            Check("plan 1424: after the nodes are rebuilt (a load) each broken part is drawn exactly as before", same, string.Join(",", _brokenIndices.Select(i => i + ":" + _lookBefore[i].Count + "/" + LookOf(i).Count)));
            var craft = CraftIndex();
            _session.World.SetBrokenParts(craft, null);
            return 10;
        }));
    }

    private int CraftIndex() => Enumerable.Range(0, _session.World.Vessels.Count).First(i => _session.World.Vessels[i].Kind == VesselKind.Craft);

    private Button? CrewButton(string name) => _hud.Crew?.EvaButtons.FirstOrDefault(b => b.Name == name);

    private Button? PersonCell(string item)
    {
        var window = OpenWindow(0, _person);
        var row = _session.CarriedRow();
        var cell = row?.Cells.FirstOrDefault(c => c.PartName == item);
        return cell is null || window is null || cell.Value.Index >= window.InventoryCells().Count ? null : window.InventoryCells()[cell.Value.Index];
    }

    private int ItemVessel() => Enumerable.Range(1, _session.World.Vessels.Count - 1).FirstOrDefault(i => _session.IsWorldItem(i), -1);

    private Button? RepairButton(string part) => OpenWindow(CraftIndex(), part)?.ButtonFor(DemoFreePlaySession.ActionRepairPart);

    private int Carried(string item) => _session.CarriedCount(item) ?? -1;

    private void BuildKitsScript()
    {
        BuildEvaScript();
        _script.RemoveRange(3, _script.Count - 3); // keep: go outside, outside, standing
        AddBrokenLookSteps();
        _script.Insert(0, ("kits: carry", () =>
        {
            var name = _session.PrimaryCrew.Values.SelectMany(n => n).First();
            var def = _session.PartDefinitionByName(DemoFreePlaySession.EvaPartName)!;
            var items = _session.ItemCatalogue!;
            var holder = EditorInventory.Open(def, null, items)!;
            // The person's two slots start with the chute and the jetpack: the kits take their places (a person carries two slots, so this is the whole load).
            for (var i = 0; i < holder.Items.SlotCount; i++)
            {
                if (holder.Items[i] is { } start)
                    holder.Items.TryRemove(i, start.Quantity, out _);
            }
            var science = holder.Items.TryAdd(items.Get(DemoFreePlaySession.EvaScienceKitItem)!.Value, 1);
            var repair = holder.Items.TryAdd(items.Get(DemoFreePlaySession.EvaRepairKitItem)!.Value, 2);
            var node = RosterInventory.ToRosterNode(holder);
            _session.World.Roster.Update(name, m => (m with { Role = CrewRole.Engineer }).WithNode(node));
            Check("the engineer carries a science kit and two repair kits when they step out", science.Ok && repair.Ok, $"{name}: science {science.Ok} {science.Refusal}, repair {repair.Ok} {repair.Refusal}, slots {holder.Items.SlotCount}");
            return 0;
        }));
        _script.Add(("kits: break", () =>
        {
            Check("the person starts with the kits (the roster's items were carried out)", Carried(DemoFreePlaySession.EvaScienceKitItem) == 1 && Carried(DemoFreePlaySession.EvaRepairKitItem) == 2,
                $"science {Carried(DemoFreePlaySession.EvaScienceKitItem)}, repair {Carried(DemoFreePlaySession.EvaRepairKitItem)}");
            var craft = CraftIndex();
            foreach (var part in _session.World.Vessels[craft].AssemblyParts!)
            {
                if (_broken.Count < 2 && _session.BreakableKindOf(part.PartName) is BreakableKind.Leg or BreakableKind.Wheel && _session.BreakPart(craft, part.PartInstanceId, "harness") is null)
                    _broken.Add(part.PartInstanceId);
            }
            Check("two gear parts of the craft are broken", _broken.Count == 2 && _broken.All(p => _session.IsPartBroken(craft, p)), string.Join(",", _broken));
            _person = _session.World.Vessels[0].AssemblyParts![0].PartInstanceId;
            _shotsAtStart = _soundShots?.Invoke() ?? 0;
            _hud.Rail!.ButtonFor(ToolRail.CrewId).EmitSignal(BaseButton.SignalName.Pressed);
            return 4;
        }));
        _script.Add(("crew window: EVA Science", () =>
        {
            var button = CrewButton("EvaScience");
            Check("the crew window is open with an EVA Science button, enabled with the kit carried", _hud.CrewOpen && button is { Disabled: false, Text: "EVA Science" }, $"open {_hud.CrewOpen}, buttons [{string.Join(",", _hud.Crew?.EvaButtons.Select(b => b.Name + (b.Disabled ? "(off)" : "")) ?? Array.Empty<string>())}]");
            Shot("kits-crew");
            return 0;
        }));
        _script.Add(("place the science kit", () =>
        {
            var cell = PersonCell(DemoFreePlaySession.EvaScienceKitItem);
            Check("the person's window shows the kit in a cell", cell is not null, string.Join(",", _session.CarriedRow()?.Cells.Select(c => c.PartName ?? "-") ?? Array.Empty<string>()));
            Press(cell);
            return 4;
        }));
        _script.Add(("science kit placed", () =>
        {
            Check("one item lies on the ground and the person carries none", _session.WorldItemCount == 1 && Carried(DemoFreePlaySession.EvaScienceKitItem) == 0, $"items {_session.WorldItemCount}, carried {Carried(DemoFreePlaySession.EvaScienceKitItem)}");
            var button = CrewButton("EvaScience");
            Check("EVA Science is not listed at once, with no kit (plan 2177)", button is null, $"button {(button is null ? "absent" : "present, disabled " + button.Disabled)}");
            Check("the person's window shows the slot empty", PersonSlotsEmptyOf(DemoFreePlaySession.EvaScienceKitItem), string.Join(",", _session.CarriedRow()?.Cells.Select(c => c.PartName ?? "-") ?? Array.Empty<string>()));
            Shot("kits-placed");
            return 1;
        }));
        _script.Add(("take the science kit", () =>
        {
            var item = ItemVessel();
            var window = item < 0 ? null : OpenWindow(item, _session.World.Vessels[item].AssemblyParts![0].PartInstanceId);
            var take = window?.ButtonFor(DemoFreePlaySession.ActionTakeItem);
            Check("the lying item's window offers Take, enabled", take is { Text: "Take" }, $"item vessel {item}, buttons [{string.Join(",", window?.ButtonIds ?? Array.Empty<string>())}]");
            Press(take);
            return 4;
        }));
        _script.Add(("science kit taken", () =>
        {
            Check("the item is gone from the world and back in the person's slots", _session.WorldItemCount == 0 && Carried(DemoFreePlaySession.EvaScienceKitItem) == 1, $"items {_session.WorldItemCount}, carried {Carried(DemoFreePlaySession.EvaScienceKitItem)}");
            Check("EVA Science is enabled again", CrewButton("EvaScience") is { Disabled: false }, $"tooltip '{CrewButton("EvaScience")?.TooltipText}'");
            return 0;
        }));
        _script.Add(("EVA Science: press", () =>
        {
            Press(CrewButton("EvaScience"));
            return 4;
        }));
        _script.Add(("EVA Science: result", () =>
        {
            var target = _session.EvaExperimentTarget(DemoFreePlaySession.EvaScienceExperimentId);
            var data = target is { } t ? _session.ScienceStateOf(t.Vessel, t.PartId).Module(t.Module).Data : null;
            Check("the run gave the EVA Science data (25 Mits) and kept the kit", data is { Amount: > 24.99 and < 25.01 } && data.SubjectId.StartsWith("evaScience@", StringComparison.Ordinal) && Carried(DemoFreePlaySession.EvaScienceKitItem) == 1,
                $"{data?.SubjectId} {data?.Amount}, kits {Carried(DemoFreePlaySession.EvaScienceKitItem)}, dialog open {Dialog.IsOpen}");
            Shot("kits-science");
            if (Dialog.IsOpen)
                Dialog.Dismiss();
            return 2;
        }));
        _script.Add(("repair: first part", () =>
        {
            // Walking up to the part is the player's path; the seam puts the person beside it (within the 1.5 m reach) on the ground.
            var near = _session.PlaceEvaNearPart(CraftIndex(), _broken[0]);
            if (near is not null)
                Check("the person stands beside the first broken part", false, near);
            return 3;
        }));
        _script.Add(("repair: first part press", () =>
        {
            var button = RepairButton(_broken[0]);
            Check("the broken part's window offers Repair, enabled", button is { Text: "Repair" }, $"text '{button?.Text}', gap {_session.EvaGapToPart(CraftIndex(), _broken[0]):0.00} m");
            Press(button);
            return 4;
        }));
        _script.Add(("repaired: first part", () =>
        {
            var craft = CraftIndex();
            Check("the part is repaired and one kit is used up", !_session.IsPartBroken(craft, _broken[0]) && Carried(DemoFreePlaySession.EvaRepairKitItem) == 1, $"broken {_session.IsPartBroken(craft, _broken[0])}, kits {Carried(DemoFreePlaySession.EvaRepairKitItem)}");
            Check("the first repair names repair1 and the head started a sound", _session.LastRepairEffect == "repair1" && (_soundShots is null || _soundShots() == _shotsAtStart + 1), $"effect '{_session.LastRepairEffect}', shots {(_soundShots?.Invoke() ?? 0) - _shotsAtStart}");
            return 0;
        }));
        _script.Add(("repair: walk to the second part", () =>
        {
            if (_session.PlaceEvaNearPart(CraftIndex(), _broken[1]) is { } far)
                Check("the person stands beside the second broken part", false, far);
            return 3;
        }));
        _script.Add(("repair: place the last kit", () =>
        {
            Press(PersonCell(DemoFreePlaySession.EvaRepairKitItem));
            return 4;
        }));
        _script.Add(("repair: refused without a kit", () =>
        {
            Check("the kit lies on the ground and none is carried", _session.WorldItemCount == 1 && Carried(DemoFreePlaySession.EvaRepairKitItem) == 0, $"items {_session.WorldItemCount}, carried {Carried(DemoFreePlaySession.EvaRepairKitItem)}");
            var button = RepairButton(_broken[1]);
            Check("the second part's Repair says why it cannot", button is { Text: "Repair", Disabled: true } && button.TooltipText == "repair kits needed: 1, carrying 0", $"text '{button?.Text}', disabled {button?.Disabled}, tooltip '{button?.TooltipText}'");
            Press(button);
            return 3;
        }));
        _script.Add(("repair: nothing changed", () =>
        {
            Check("pressing it changes nothing", _session.IsPartBroken(CraftIndex(), _broken[1]) && _session.LastRepairEffect == "repair1", $"broken {_session.IsPartBroken(CraftIndex(), _broken[1])}, effect '{_session.LastRepairEffect}'");
            var item = ItemVessel();
            var take = item < 0 ? null : OpenWindow(item, _session.World.Vessels[item].AssemblyParts![0].PartInstanceId)?.ButtonFor(DemoFreePlaySession.ActionTakeItem);
            Check("the kit on the ground can be taken", take is not null, $"item vessel {item}");
            Press(take);
            return 4;
        }));
        _script.Add(("repair: second part", () =>
        {
            Check("the kit is back in the slots", _session.WorldItemCount == 0 && Carried(DemoFreePlaySession.EvaRepairKitItem) == 1, $"items {_session.WorldItemCount}, carried {Carried(DemoFreePlaySession.EvaRepairKitItem)}");
            var button = RepairButton(_broken[1]);
            Check("Repair is offered again, enabled", button is { Text: "Repair" }, $"text '{button?.Text}'");
            Press(button);
            return 4;
        }));
        _script.Add(("repaired: second part", () =>
        {
            Check("the second part is repaired and the kits are all used up", !_session.IsPartBroken(CraftIndex(), _broken[1]) && Carried(DemoFreePlaySession.EvaRepairKitItem) == 0, $"broken {_session.IsPartBroken(CraftIndex(), _broken[1])}, kits {Carried(DemoFreePlaySession.EvaRepairKitItem)}");
            Check("the second repair names repair2 and the head started a second sound", _session.LastRepairEffect == "repair2" && (_soundShots is null || _soundShots() == _shotsAtStart + 2), $"effect '{_session.LastRepairEffect}', shots {(_soundShots?.Invoke() ?? 0) - _shotsAtStart}");
            Check("the emptied slot is free", _session.CarriedRow()!.Cells.Count(c => c.PartName is null) >= 1, string.Join(",", _session.CarriedRow()!.Cells.Select(c => c.PartName ?? "-")));
            Shot("kits-repaired");
            return 1;
        }));
        // Plan 581: every part window of the craft, opened beside the part by the person outside, offers the person's actions: no button says "not controlled", and the science buttons work.
        _script.Add(("windows: every part", () =>
        {
            var craft = CraftIndex();
            var parts = _session.World.Vessels[craft].AssemblyParts!;
            var buttons = 0;
            var disabled = 0;
            var notControlled = new List<string>();
            var reasons = new SortedSet<string>();
            foreach (var part in parts)
            {
                if (_session.PlaceEvaNearPart(craft, part.PartInstanceId) is not null)
                    continue;
                var window = OpenWindow(craft, part.PartInstanceId);
                foreach (var id in window?.ButtonIds ?? Array.Empty<string>())
                {
                    var button = window!.ButtonFor(id);
                    buttons++;
                    if (button is not { Disabled: true })
                        continue;
                    disabled++;
                    reasons.Add(button.TooltipText);
                    if (button.TooltipText.Contains("not controlled", StringComparison.Ordinal))
                        notControlled.Add(part.PartName + ":" + id);
                }
            }
            Check("no part window of the craft says \"not controlled\" to the person outside", notControlled.Count == 0 && buttons > 0,
                $"{parts.Count} parts, {buttons} buttons, {disabled} greyed; not controlled: [{string.Join(",", notControlled)}]; reasons [{string.Join(" | ", reasons)}]");
            return 1;
        }));
        _script.Add(("windows: experiment through the window", () =>
        {
            var craft = CraftIndex();
            var part = _session.World.Vessels[craft].AssemblyParts!.FirstOrDefault(p => _session.GetAvailableActions(craft, p.PartInstanceId).Any(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal)));
            if (part.PartInstanceId is null)
            {
                Check("the craft has an experiment part to open", false, "none");
                return 0;
            }
            _pod = part.PartInstanceId;
            _session.PlaceEvaNearPart(craft, _pod);
            var window = OpenWindow(craft, _pod);
            var run = window?.ButtonIds.FirstOrDefault(id => id.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
            var button = run is null ? null : window!.ButtonFor(run);
            Check("the window of " + part.PartName + " offers its experiment with a reason when greyed, never 'not controlled'", button is not null && !button.TooltipText.Contains("not controlled", StringComparison.Ordinal),
                $"'{button?.Text}' disabled {button?.Disabled} tooltip '{button?.TooltipText}'");
            Press(button is { Disabled: false } ? button : null);
            return 4;
        }));
        _script.Add(("windows: close the result dialog", () =>
        {
            if (Dialog.IsOpen)
                Dialog.Dismiss();
            return 3;
        }));
        _script.Add(("windows: take through the window", () =>
        {
            var craft = CraftIndex();
            var shown = string.Join(",", _session.GetAvailableActions(craft, _pod).Select(a => a.ActionId + (a.Enabled ? "" : "(off:" + a.DisabledReason + ")")));
            var data = _session.ScienceStateOf(craft, _pod).Experiments.Any(m => m.Data is not null);
            // The crew report is not collectable from outside (no Take data on the cockpit). Plan 2167: the window offers Review data and no Discard/Reset entry; Reset is the review dialog's button.
            var window = OpenWindow(craft, _pod);
            var review = window?.ButtonIds.FirstOrDefault(id => id.StartsWith(DemoFreePlaySession.ActionScienceReviewPrefix, StringComparison.Ordinal));
            var reset = window?.ButtonIds.FirstOrDefault(id => id.StartsWith(DemoFreePlaySession.ActionScienceResetPrefix, StringComparison.Ordinal));
            Check("a result is held and the window offers Review data (enabled) and no Reset entry of its own", data && review is not null && reset is null && window!.ButtonFor(review) is { Disabled: false },
                $"data {data}, review '{review}', reset '{reset}', actions [{shown}]");
            // The review dialog's Reset button is what discards (the evamenu script and the sim tests drive it); here the session call behind that button runs.
            var module = review is null ? -1 : int.Parse(review.Substring(DemoFreePlaySession.ActionScienceReviewPrefix.Length), System.Globalization.CultureInfo.InvariantCulture);
            if (module >= 0)
                _session.ResetExperiment(craft, _pod, module);
            return 3;
        }));
        _script.Add(("windows: reset", () =>
        {
            var craft = CraftIndex();
            var held = _session.ScienceStateOf(craft, _pod).Experiments.Count(m => m.Data is not null);
            Check("pressing Reset in the window threw the result away", held == 0, $"left in part {held}");
            return 0;
        }));
        // Plan 2131: a stack is dragged out of a container's window and released over the world (the overlay behind the windows), as the original does.
        string? container = null;
        var groundBefore = 0;
        _script.Add(("container: put a kit in", () =>
        {
            var craft = CraftIndex();
            var part = _session.World.Vessels[craft].AssemblyParts!.FirstOrDefault(p => _session.HasInventory(craft, p.PartInstanceId));
            if (part.PartInstanceId is null)
            {
                Check("the craft has a container to open", false, "none");
                return 0;
            }
            container = part.PartInstanceId;
            _session.PlaceEvaNearPart(craft, container);
            // The repairs above used the person's kits up: the kit is put in the container directly, as a launch with cargo would have.
            var holder = EditorInventory.Open(_session.PartDefinitionByName(part.PartName)!, _session.World.Vessels[craft].InventoryStates?.GetValueOrDefault(container), _session.ItemCatalogue!)!;
            var added = holder.Items.TryAdd(_session.ItemCatalogue!.Get(DemoFreePlaySession.EvaRepairKitItem)!.Value);
            var states = new Dictionary<string, string>(_session.World.Vessels[craft].InventoryStates ?? new Dictionary<string, string>(), StringComparer.Ordinal) { [container] = holder.ToText() };
            _session.World.SetInventoryStates(craft, states);
            // The kit went in behind the window's back (a launch with cargo would have had it from the start): a window opened before is shown again so it draws the new cell.
            if (_hud.Windows!.Find(craft, container) is { } shown)
                _hud.Windows.Close(shown);
            Check("a repair kit is in the container", added.Ok, added.Refusal.ToString());
            groundBefore = _session.WorldItemCount;
            return 2;
        }));
        _script.Add(("container: drag it to the ground", () =>
        {
            if (container is null)
                return 0;
            var craft = CraftIndex();
            var window = OpenWindow(craft, container);
            var cell = window?.InventoryCells().FirstOrDefault(c => c.Cell?.PartName == DemoFreePlaySession.EvaRepairKitItem);
            var world = _hud.Windows!.WorldDrop;
            Check("the container's window has the filled cell; the world takes no drop while nothing is dragged", cell is not null && !world.Active, $"cell {cell is not null}, active {world.Active}, part {container}, cells {window?.InventoryCells().Count}, filled [{string.Join(",", window?.InventoryCells().Select(c => c.Cell?.PartName ?? "-") ?? Array.Empty<string>())}], buttons [{string.Join(",", window?.ButtonIds ?? Array.Empty<string>())}]");
            if (cell is null)
                return 0;
            Shot("container-ground-before");
            var data = cell._GetDragData(Vector2.Zero);
            var can = data.VariantType == Variant.Type.String && world.Active && world._CanDropData(Vector2.Zero, data);
            Check("the world (outside every window) takes the dragged cell", can, "refused");
            if (can)
                world._DropData(Vector2.Zero, data);
            Check("the drag is over: the world takes no drop again", !world.Active && InventoryDrag.Current is null, $"active {world.Active}");
            InventoryDrag.Current = null;
            return 3;
        }));
        _script.Add(("container: on the ground", () =>
        {
            if (container is null)
                return 0;
            var craft = CraftIndex();
            Check("one more item lies on the ground and the container is empty of kits", _session.WorldItemCount == groundBefore + 1
                && (_session.InventoryRowOf(craft, container)?.Cells.All(c => c.PartName != DemoFreePlaySession.EvaRepairKitItem) ?? false), $"items {groundBefore} -> {_session.WorldItemCount}");
            Shot("container-ground-after");
            return 0;
        }));
    }

    private bool PersonSlotsEmptyOf(string item) => _session.CarriedRow() is { } row && row.Cells.All(c => c.PartName != item);
}
