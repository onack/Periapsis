// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Units;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 1687, <c>editor-part-mods -mods-part-sweep</c> (native layer on with the part mods named in <c>PERIAPSIS_MODHOST_NATIVE_MODS</c>): one test craft carrying a
/// part of each part mod (a stock probe core as the root, every test part surface-attached to it on a ring, <c>-mods-part-list a,b,c</c> to choose them).
/// In the editor the part-switch part's first two subtypes are chosen in its part window (mass, resources and drawn meshes recorded). Then it is launched,
/// every part's window is opened, and every button of every window is pressed once and every slider set to its middle, each in its own frame; each press is
/// recorded as what it did: the window or the part's readouts changed, nothing visible, refused (the session's reason) or threw (the mod exception count rose).
/// <c>partSweep</c> in the report, <c>partsweep-*.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>
    /// The default test parts: the mod each stands for, then the part. Plan 2153: the Near Future blanket arm is back (plan 1727 had taken it out; it no longer destroys the craft
    /// at launch, measured with the pad's collision world, and a sweep that does lose its craft still fails at once, plan 1727).
    /// </summary>
    private static readonly (string Mod, string Part)[] PartSweepDefaults =
    {
        ("DMagic", "dmmagBoom"),
        ("DMagic", "dmscope"),
        ("DMagic", "dmsurfacelaser"),
        ("NearFutureElectrical", "nfe-reactor-0625-1"),
        ("NearFutureElectrical", "nfe-rtg-mmrtg-1"),
        ("NearFutureSolar", "nfs-panel-deploying-blanket-arm-1"),
        ("SystemHeat", "systemheat-sink-1"),
        ("SystemHeat", "systemheat-exchanger-1"),
        ("Firespitter", "FSnoseEngine"),
        ("Firespitter", "FSapacheLandingGear"),
        ("B9PartSwitch", "B9_Body_Mk1_Fuselage_100m"),
        ("KAL", "wbiSampleArm"),
        ("SmokeScreen", "B9_Engine_VS1"),
    };

    private const string PartSweepRoot = "probeCoreOcto_v2";

    /// <summary>Plan 1931: the craft the sweep saves with its KIS items (in the game's Ships/VAB folder of the run's saves).</summary>
    private const string KisShipName = "P1931 KIS";

    /// <summary>Plan 1958 (<c>-mods-kis-gui</c>): the one-seat command pod on the sweep's ring, so the launch seats a person who can go outside.</summary>
    private const string KisEvaPod = "mk1pod_v2";

    /// <summary>
    /// Report-only since plan 2218 (a reading over the target is listed in the report's <c>kisFpsOverTarget</c>; no time figure fails a run).
    /// Plan 2210: the backpack window's frame cost is held to a ratio of the closed baseline measured in the same run, not to an absolute number of milliseconds. The
    /// state frames (median of 90 frames, each state) must not be more than this times the baseline (the mean of the frames before the first open and after the last
    /// close). Load slows both sides alike, so the ratio holds on a busy machine where the absolute "+8 ms" did not (plan 2202: 47 against 34 ms, 79 against 55 ms).
    /// The median of the three states decides, so one state that a load spike hit does not fail the run. 1.5 is the old bound's sensitivity: +8 ms on the 16.7 ms
    /// frame (one frame at 60 Hz) the old comment named is 1.48 times that frame.
    /// </summary>
    private const double KisFpsRatio = 1.5;

    /// <summary>Plan 2210: the ratio fails only when the median state also costs this many milliseconds more than the baseline (a noise floor for a fast frame).</summary>
    private const double KisFpsMinDeltaMs = 2.0;

    /// <summary>The wall time per frame the camera rasteriser may spend on the backpack's icons in any state (before the fix: 15 ms a frame in the cut mod set, 450 ms in the full one).</summary>
    private const double KisRasterMsPerFrame = 8.0;

    /// <summary>
    /// Plan 2132 (<c>-mods-kis-editor-ui</c>): the original's editor flow for a KIS inventory on a stock container. The SEQ-9 (<c>cargoContainer</c>, whose KIS inventory is added by
    /// KIS's patch) goes on a probe core; its part window must list the module's own "Inventory" button; the button opens KIS's window; a part carried from the parts list (KIS's pylon
    /// base, a part with no cargo module the stock grid would refuse) is released on that window and goes into a slot; the craft is saved, read back, launched, and the flight's
    /// container holds the item. Pictures: <c>kisui-*.png</c>; the rows are in <c>kisEditorUi</c>.
    /// </summary>
    private void AddKisEditorUiScript()
    {
        const string ContainerPart = "cargoContainer";
        const string ItemPart = "kis_concreteBase1";
        var rows = new List<string>();
        _report["kisEditorUi"] = rows;
        var containerId = "";
        string? buttonId = null;
        ExternalGuiWindow? window = null;
        (double X, double Y, double Width, double Height)? movedRect = null;
        IReadOnlyList<Periapsis.Data.Config.ConfigNode>? savedKept = null;
        Do(() =>
        {
            Editor.Clear();
            PickFromCatalogue(PartSweepRoot);
        });
        Do(() =>
        {
            Check(Editor.Draft.Entries.Count == 1, "the probe core must go on as the root");
            var root = Editor.Draft.Entries[0];
            var def = Editor.Models.Definition(ContainerPart) ?? throw new InvalidOperationException("no " + ContainerPart);
            var rootNode = new AttachmentNode("node_attach", 0, 0, 0, 0, 0, 1, null);
            var childNode = def.GetAttachmentNodes().FirstOrDefault(n => n.Key == "node_attach") is { Key: not null } s ? s
                : def.GetAttachmentNodes().FirstOrDefault() is { Key: not null } f ? f : new AttachmentNode("node_attach", 0, 0, 0, 0, 0, -1, null);
            containerId = Editor.Draft.AttachAt(root.EntryId, rootNode, ContainerPart, childNode, new Pose(root.AssemblyPose.Position + new Vec3(3, 0, 0), Quat.Identity), def.MassTonnes);
            Editor.Scene.Rebuild(Editor.Draft);
        });
        Wait(1.5); // the craft reaches the provider at most every half second
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            var events = ExternalModules.EditorEvents(containerId);
            rows.Add("provider's editor buttons: " + string.Join(", ", events.Select(e => e.Id + "=" + e.Label)));
            var inventory = events.FirstOrDefault(e => e.Name == "ToggleInventoryEvent");
            Check(inventory is not null, "the part's editor buttons must include the KIS inventory event");
            buttonId = inventory is null ? null : PartWindowModel.EditorActionExternalEventPrefix + inventory.Id;
            Check(Editor.PartWindows.Open(containerId, new Vector2(40, 140)) == "opened", "the container's part window opens");
        });
        Wait(0.5);
        Do(() =>
        {
            var partWindow = Editor.PartWindows.Find(containerId);
            var button = buttonId is null ? null : partWindow?.ButtonFor(buttonId);
            rows.Add($"part window button '{button?.Text}', visible {button?.IsVisibleInTree()}");
            Check(button is not null && button.Text == "Inventory", "the part window has the module's Inventory button");
            Shot("kisui-1-part-window.png");
            Check(!(Flight!.ModSceneEditor?.Gui.Windows.Any(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal)) ?? false), "no KIS window before the press");
            button?.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Wait(1.0);
        Do(() =>
        {
            window = Flight!.ModSceneEditor?.Gui.Windows.FirstOrDefault(w => !w.Screen && w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
            Check(window is not null, "the Inventory button opens KIS's inventory window");
            rows.Add(window is null ? "no KIS window" : $"KIS window '{window.Title}' at ({window.X:0},{window.Y:0}) {window.Width:0}x{window.Height:0}, {window.Elements.Count} elements");
            Check(window is not null && ExternalModules.EditorInventoryPartOfWindow(window.Owner, window.Id) == containerId, "the window belongs to the container's part");
            Shot("kisui-2-inventory-open.png");
            PickFromCatalogue(ItemPart);
            Check(Editor.Placement.Placing, "the pylon base is in hand");
        });
        // The player drags the window; the drop and the rebuild after it must leave it exactly there.
        Do(() =>
        {
            if (window is not null)
                NativeProvider!.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Move, "", 140, 90, WindowId: window.Id, Owner: window.Owner));
        });
        Wait(0.5);
        Do(() =>
        {
            var w = Flight!.ModSceneEditor?.Gui.Windows.FirstOrDefault(x => !x.Screen && x.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
            Check(w is not null && window is not null && (Math.Abs(w.X - window.X) > 40 || Math.Abs(w.Y - window.Y) > 40), "the drag moved the KIS window");
            window = w;
            movedRect = w is null ? null : (w.X, w.Y, w.Width, w.Height);
            rows.Add($"KIS window dragged to {movedRect}");
        });
        Do(() =>
        {
            if (window is null)
                return;
            var layer = Flight!.ModSceneEditor!.Gui;
            // A release on the window's middle: the hook takes it as KIS's drop, so the hand is emptied.
            var taken = layer.Press(new Vector2((float)(window.X + window.Width / 2), (float)(window.Y + window.Height / 2)));
            rows.Add($"release on the window taken {taken}, hand still full {Editor.Placement.Placing}");
            Check(taken && !Editor.Placement.Placing, "the part released on the KIS window goes into the inventory and leaves the hand");
            savedKept = Editor.Draft.KeptModulesOf(containerId);
            var def = Editor.Models.Definition(ContainerPart)!;
            var items = ExternalModules.EditorItems(def, savedKept);
            rows.Add("items in the container now: [" + string.Join(", ", items) + "]");
            Check(items.Count == 1 && items[0].EndsWith("=" + ItemPart, StringComparison.Ordinal), "the container's KIS inventory holds the pylon base");
            Check(Editor.Draft.Entries.All(e => e.PartName != ItemPart), "the pylon base is not a part of the craft");
        });
        Wait(1.5);
        Do(() =>
        {
            var still = Flight!.ModSceneEditor?.Gui.Windows.FirstOrDefault(w => !w.Screen && w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
            rows.Add("window still open after the craft was rebuilt: " + (still is not null));
            Check(still is not null, "the inventory window stays open while the craft changes");
            var rectNow = still is null ? null : ((double X, double Y, double Width, double Height)?)(still.X, still.Y, still.Width, still.Height);
            rows.Add($"KIS window rect before the drop {movedRect}, after the rebuild {rectNow}");
            Check(movedRect is { } was && rectNow is { } now && Math.Abs(was.X - now.X) < 0.5 && Math.Abs(was.Y - now.Y) < 0.5 && Math.Abs(was.Width - now.Width) < 0.5 && Math.Abs(was.Height - now.Height) < 0.5,
                "the reopened KIS window keeps the rect the player left it at");
            var texts = string.Join(" | ", still?.Elements.Select(e => e.Text ?? "") ?? Array.Empty<string>());
            rows.Add("KIS window text after the drop: " + texts.Replace("\n", " "));
            Check(System.Text.RegularExpressions.Regex.IsMatch(texts, @"Volume: [1-9]\d* L"), "the window shows the item's volume (not 0 L)");
            Shot("kisui-3-item-in-slot.png");
            Editor.PartWindows.CloseAll();
            Editor.TopBar.SetShipName(KisShipName);
            Editor.TopBar.SaveButton!.EmitSignal(BaseButton.SignalName.Pressed);
            var path = Path.Combine(new GameFolder(_flow.SavesRoot).ShipsVabPath(Flight!.ActiveGameSlug!), KisShipName + ".craft");
            var written = File.Exists(path) ? File.ReadAllText(path) : "";
            rows.Add($"saved craft: ModuleKISInventory {written.Contains("ModuleKISInventory", StringComparison.Ordinal)}, ITEM nodes {CountOccurrences(written, "ITEM")}, names {written.Contains(ItemPart, StringComparison.OrdinalIgnoreCase)}");
            Check(CountOccurrences(written, "ITEM") >= 1, "the saved craft carries KIS's item node");
        });
        Do(() => Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed));
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount >= 1 && _stepSeconds > 4.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            CloseFirstRunNotices();
            var flightId = (session.CaptureFrame().Vessels[0].Parts ?? Array.Empty<RenderPartSnapshot>()).Where(p => p.PartName == ContainerPart).Select(p => p.PartInstanceId).FirstOrDefault();
            var items = flightId is null ? Array.Empty<string>() : NativeProvider?.KisFlightItems(flightId)?.ToArray() ?? Array.Empty<string>();
            rows.Add("flight container " + flightId + " holds [" + string.Join(", ", items) + "]");
            Check(items.Any(i => i.EndsWith("=" + ItemPart, StringComparison.Ordinal)), "the flight's KIS inventory of the container holds the pylon base");
        });
    }

    /// <summary>Plan 2119 (slice 6): a part with a container's inventory: KIS's own containers and the two stock cargo parts its patch gives one (<c>MM-StockParts.cfg</c>).</summary>
    private static bool IsKisContainerPart(string partName) =>
        partName.StartsWith("KIS_Container", StringComparison.Ordinal) || partName is "cargoContainer" or "CargoStorageUnit";

    /// <summary>
    /// Plan 2119 (slice 8): the key-bindings page built as the settings window builds it lists every key the provider says a mod reads, each with its key's name on a read-only
    /// button. Null when so, else why not. The line of the rows goes to <paramref name="info"/>.
    /// </summary>
    private string? KeyBindingRowsRefusal(List<string> info)
    {
        var keys = ExternalModules.Provider?.InputKeys() ?? Array.Empty<ExternalKeyUse>();
        var page = new Periapsis.GodotHead.Ui.SettingsControlsPage(_flow.Settings);
        Flight!.AddChild(page);
        try
        {
            var texts = keys.Select(k => k.Action + " " + page.ModKeyTextFor(k.KeyName)).ToList();
            var conflicts = keys.Where(k => page.ModKeyConflictFor(k.KeyName).Length > 0).Select(k => k.KeyName + ": " + page.ModKeyConflictFor(k.KeyName)).ToList();
            info.Add($"key-bindings page: {page.ModKeyRowCount} mod key rows of {keys.Count} keys [{string.Join("; ", texts)}]; rows with one of our actions on the same key [{string.Join("; ", conflicts)}]");
            if (keys.Count < 10)
                return $"the provider lists {keys.Count} KIS keys (expected the 13 of KIS's settings)";
            if (page.ModKeyRowCount != keys.Count)
                return $"the key-bindings page has {page.ModKeyRowCount} mod key rows for {keys.Count} keys";
            if (keys.Any(k => page.ModKeyTextFor(k.KeyName).Length == 0))
                return "a mod key row has no key name on its button";
            return null;
        }
        finally
        {
            page.QueueFree();
        }
    }

    /// <summary>Plan 2119 (slice 5): the mesh instances under a node (the placement preview must draw something).</summary>
    private static int CountMeshes(Node node)
    {
        var count = node is MeshInstance3D ? 1 : 0;
        foreach (var child in node.GetChildren())
            count += CountMeshes(child);
        return count;
    }

    /// <summary>Plan 1931: the occurrences of a text in a text (the ITEM nodes a saved craft holds).</summary>
    private static int CountOccurrences(string text, string word)
    {
        var count = 0;
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + word.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>
    /// Plan 1690: the parts that need propellant through a stack link. Resources flow along stack and fuel-line links only (a surface mount takes no fuel from a
    /// tank that is not its own fuel crossfeed partner), so these are stacked: the stock tank under the core, the engine under the tank.
    /// </summary>
    private static readonly string[] PartSweepStackFed = { "B9_Engine_VS1", "KKAOSS_Fuelcell_Tank" };

    /// <summary>The stock tank that feeds a stack-fed part (liquid fuel and oxidiser).</summary>
    private const string PartSweepFeedTank = "fuelTank";

    /// <summary>The window and the part's mod readouts and fields as comparable text (values included).</summary>
    private static string PartSweepState(DemoFreePlaySession session, string partId, string transfer = "")
    {
        var vessel = PartSweepVessel(session, partId);
        if (session.GetPartInfo(vessel, partId) is not { } info)
            return "gone";
        var m = PartWindowModel.Build(session, info);
        return m.StructureKey() + "#" + string.Join(";", m.Info.Select(i => i.Text)) + "#" + string.Join(";", m.Resources.Select(r => r.Name + "=" + r.Amount.ToString("0.###")))
            + "#" + string.Join(";", m.Sliders.Select(s => s.Id + "=" + s.Value.ToString("0.###")))
            + "#" + string.Join(";", session.ExternalReadouts(vessel, partId).Select(r => r.Label + "=" + r.Value))
            + "#" + string.Join(";", session.ExternalFields(vessel, partId).Select(f => f.Id + "=" + f.Value.ToString("0.###")))
            // Plan 1706: the part's open or closed state is what an animation changes (a clip plays, the part opens); it is a change of the part, not a readout.
            + "#" + DeployOf(session, partId)
            // Plan 1709: the head's transfer panels (see TransferText).
            + "#" + transfer;
    }

    /// <summary>
    /// Plan 1709: the head's transfer panels open now (the resource and crew transfer windows a part's button opens; the session only checks the press and
    /// the head draws the panel), as text for the state. A press that opens one changed something the player sees.
    /// </summary>
    private string TransferText()
    {
        var windows = Flight?.FlightHud?.Windows;
        if (windows is null)
            return "";
        return (windows.ResourceTransfer is null ? "" : "resource transfer") + (windows.CrewTransfer is null ? "" : "crew transfer");
    }

    /// <summary>
    /// Plan 1709: the value a slider is set to in the sweep: its middle, or three quarters of its range when the middle is where it already is (a press there
    /// changes nothing and reads as a dead slider).
    /// </summary>
    private static double PartSweepSliderTarget(double min, double max, double current)
    {
        var middle = (min + max) / 2;
        return Math.Abs(current - middle) <= 1e-6 * Math.Max(1.0, Math.Abs(max - min)) ? min + 0.75 * (max - min) : middle;
    }

    /// <summary>Plan 1706: true when the pressed part's state (window, readouts, deploy) differs from before the press, or there is nothing to read.</summary>
    private bool PartSweepPressChanged(string? partId, string before)
    {
        var session = Flight?.Session;
        return partId is null || session is null || PartSweepDiff(before, PartSweepState(session, partId, TransferText())).Length > 0;
    }

    /// <summary>
    /// The index of the vessel carrying the part now. Going outside makes the person the controlled vessel at index 0 and moves the craft to a later index,
    /// so the sweep reads every part through the index it is on at that moment (0 when it is on none, so the lookup reports it gone).
    /// </summary>
    private static int PartSweepVessel(DemoFreePlaySession session, string partId) => session.VesselIndexOfPart(partId) is var i and >= 0 ? i : 0;

    /// <summary>Plan 1706: the part's deploy phase and how far it is open, as text (an animation moves it).</summary>
    private static string DeployOf(DemoFreePlaySession session, string partId)
    {
        var vessel = PartSweepVessel(session, partId);
        if (session.World.Vessels.Count <= vessel)
            return "";
        var state = session.DeployStateOf(session.World.Vessels[vessel], partId);
        return state.Phase + " " + state.FractionTowardExtended.ToString("0.00");
    }

    /// <summary>The lines of a state that differ from another (info, readouts, fields), for the record.</summary>
    private static string PartSweepDiff(string before, string after)
    {
        if (before == after)
            return "";
        var b = before.Split('#');
        var a = after.Split('#');
        var names = new[] { "rows", "info", "resources", "sliders", "readouts", "fields", "deploy", "transfer panel" };
        var parts = new List<string>();
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i])
            {
                var was = b[i].Split(';').ToHashSet();
                var now = a[i].Split(';').Where(s => !was.Contains(s)).Take(3);
                parts.Add(names[Math.Min(i, names.Length - 1)] + ": " + string.Join(", ", now));
            }
        return string.Join("; ", parts);
    }

    /// <summary>Plan 1694: the stack-fed engines and their feed tanks as their windows read them (info, resources, readouts), for the record.</summary>
    private static string[] StackFedState(DemoFreePlaySession? session)
    {
        if (session is null)
            return Array.Empty<string>();
        var parts = session.CaptureFrame().Vessels is { Count: > 0 } vessels ? vessels[0].Parts : null;
        if (parts is null)
            return Array.Empty<string>();
        var flags = $"session: throttle {session.CurrentControls.Throttle:0.###}, stage requested {session.CurrentControls.StageRequested}, crashed {session.IsCrashed}, landed {session.IsLanded}, thrusting {session.IsThrusting}";
        return new[] { flags }.Concat(parts
            .Where(p => p.PartInstanceId is not null && (p.PartName == PartSweepFeedTank || PartSweepStackFed.Contains(p.PartName)))
            .Select(p => p.PartName + " " + PartSweepState(session, p.PartInstanceId!) + " engine: " + (session.GetPartInfo(PartSweepVessel(session, p.PartInstanceId!), p.PartInstanceId!)?.Engine is { } e
                ? $"active {e.IsActive}, flamed out {e.IsFlamedOut}, thrust {e.CurrentThrustNewtons:0} of {e.MaxThrustNewtons:0} N"
                : "none")))
            .ToArray();
    }

    /// <summary>Plan 1727: set once the sweep's craft is launched; from then on a flight end (craft destroyed, command part lost) is read every frame.</summary>
    private bool _partSweepWatch;

    /// <summary>
    /// Plan 1727: a flight that ends during the part sweep fails it at once, with the flight's own reason (the report's flight message), instead of waiting for
    /// the sweep's timeout (a lost command part used to wait 1500 s and pass with no parts launched). Returns true when it failed the scenario.
    /// </summary>
    private bool PartSweepLostCraft()
    {
        if (!_partSweepWatch || Flight is not { HubActive: false } || Flight.Session?.LastFlightEnd is not { } end)
            return false;
        var title = end.Cause == FlightEndCause.CommandLost ? "Command lost" : "Craft destroyed";
        _report["flightEnd"] = title + ": " + end.Message;
        Fail($"the part sweep's craft was lost at launch or during the sweep ({title}): {end.Message}");
        return true;
    }

    private void AddModPartSweepScript()
    {
        _stallSeconds = PartSweepStallSeconds; // Plan 1706: the presses wait for their effects; Plan 2212: fail on a stall, not a total
        var report = new Dictionary<string, object?>();
        _report["partSweep"] = report;
        var listed = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-part-list")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => ("?", p)).ToArray();
        var wanted = listed ?? PartSweepDefaults;
        var present = new List<(string Mod, string Part)>();
        var rows = new List<string>();
        var b9Rows = new List<string>();
        report["presses"] = rows;
        report["b9Editor"] = b9Rows;
        // Plan 1901 (<c>-mods-kis-items wrench,guide,...</c>): each KIS container of the sweep gets one of these items before its inventory is opened, and the
        // inventory window's item icons are counted per slot (<c>kisInventory</c>).
        var kisItems = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-items")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var kisRows = new List<string>();
        report["kisInventory"] = kisRows;
        // Plan 1901: the items' definitions, read from the catalogue while the editor is open (the host makes each item's prefab from it).
        var kisItemDefs = new Dictionary<string, PartDefinition?>(StringComparer.Ordinal);
        Do(() =>
        {
            Editor.Clear();
            PickFromCatalogue(PartSweepRoot);
        });
        Do(() =>
        {
            Check(Editor.Draft.Entries.Count == 1, "the probe core must go on as the root");
            var root = Editor.Draft.Entries[0];
            var rootNode = new AttachmentNode("node_attach", 0, 0, 0, 0, 0, 1, null);
            foreach (var item in kisItems ?? Array.Empty<string>())
                kisItemDefs[item] = Editor.Models.Definition(item);
            var missing = new List<string>();
            var i = 0;
            var stacked = new List<(string Mod, string Part)>();
            foreach (var (mod, part) in wanted)
            {
                if (Editor.Models.Definition(part) is not { } def)
                {
                    missing.Add(mod + "/" + part);
                    continue;
                }
                // Plan 2246: under -mods-kis-gui the crewed pod is the EVA pod placed below, 45 degrees round from the container. The ring's copy of the pod
                // (the first pod on the ring, 180 degrees from the container) would take the seat and put the person 10 m from the container. Its slot stays empty.
                if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-gui") is not null && part == KisEvaPod)
                {
                    i++;
                    continue;
                }
                if (PartSweepStackFed.Contains(part))
                {
                    stacked.Add((mod, part));
                    continue;
                }
                var childNode = def.GetAttachmentNodes().FirstOrDefault(n => n.Key == "node_attach") is { Key: not null } s ? s
                    : def.GetAttachmentNodes().FirstOrDefault() is { Key: not null } f ? f : new AttachmentNode("node_attach", 0, 0, 0, 0, 0, -1, null);
                // A ring of 5 m around the core, one part every 360/n degrees, at the core's height.
                var angle = 2 * Math.PI * i / wanted.Length;
                var pos = root.AssemblyPose.Position + new Vec3(5.0 * Math.Cos(angle), 0, 5.0 * Math.Sin(angle));
                Editor.Draft.AttachAt(root.EntryId, rootNode, part, childNode, new Pose(pos, Quat.Identity), def.MassTonnes);
                present.Add((mod, part));
                i++;
            }
            // Plan 1690: the stack-fed engines hang below the core, each under its own stock fuel tank (the core's bottom stack node, then the tank's).
            foreach (var (mod, part) in stacked)
            {
                var def = Editor.Models.Definition(part)!;
                var feed = Editor.Models.Definition(PartSweepFeedTank);
                if (feed is null)
                {
                    missing.Add(mod + "/" + PartSweepFeedTank);
                    continue;
                }
                var coreBottom = Editor.Models.Definition(PartSweepRoot)!.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom");
                var tankTop = feed.GetAttachmentNodes().First(n => n.Key == "node_stack_top");
                var tankBottom = feed.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom");
                var engineTop = def.GetAttachmentNodes().First(n => n.Key == "node_stack_top");
                var tankId = Editor.Draft.Attach(root.EntryId, coreBottom, PartSweepFeedTank, tankTop, feed.MassTonnes);
                Editor.Draft.Attach(tankId, tankBottom, part, engineTop, def.MassTonnes);
                present.Add((mod, part));
            }
            // Plan 1958 (<c>-mods-kis-gui</c>): a command pod with one seat on the ring. The launch seats a person in it, and the harness sends that person outside
            // with the core's EVA call (<c>GoEva</c>) before the item is dropped through the inventory window.
            if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-gui") is not null && Editor.Models.Definition(KisEvaPod) is { } evaPod)
            {
                var podChild = evaPod.GetAttachmentNodes().FirstOrDefault(n => n.Key == "node_attach") is { Key: not null } ps ? ps
                    : evaPod.GetAttachmentNodes().FirstOrDefault() is { Key: not null } pf ? pf : new AttachmentNode("node_attach", 0, 0, 0, 0, 0, -1, null);
                // Plan 2246: the pod goes 45 degrees round the ring from the KIS container, turned so its hatch faces the container. The old spot (240 degrees,
                // 5 m from the container's centre, the hatch facing away) put the person 10 m from the container's centre, 7.5 m from its surface: out of KIS's 3 m reach.
                var containerIndex = wanted.ToList().FindIndex(w => IsKisContainerPart(w.Item2));
                var podAngle = (containerIndex >= 0 ? 2 * Math.PI * containerIndex / wanted.Length : 2 * Math.PI * wanted.Length / (wanted.Length + 1.0)) + Math.PI / 4;
                var podPos = root.AssemblyPose.Position + new Vec3(5.0 * Math.Cos(podAngle), 0, 5.0 * Math.Sin(podAngle));
                var podTurn = Quat.FromAxisAngle(Vec3.UnitY, Math.PI);
                // Plan 2248: in <c>present</c>, so the sweep presses this pod's buttons as it did on the ring (Control from here, Transfer resources, Lights, Vessel
                // properties with its rename dialog, Crew report). Go EVA is not pressed (the sweep's GUI guard), so the person stays in the seat, 45 degrees from the container.
                Editor.Draft.AttachAt(root.EntryId, rootNode, KisEvaPod, podChild, new Pose(podPos, podTurn), evaPod.MassTonnes);
                present.Add(("stock", KisEvaPod));
            }
            Editor.Scene.Rebuild(Editor.Draft);
            report["missingParts"] = missing.ToArray();
            report["craftParts"] = Editor.Draft.Entries.Count;
        });
        Wait(1.0);
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Shot("partsweep-editor.png");
        });
        // The part switches in the editor (plan 1688: every part with one, the reactor's mesh switch and the fuselage's fuel switch alike): the first two
        // subtypes of each of its first two switch modules chosen in the part window; mass, resources and the drawn meshes recorded after each.
        int B9Index(int nth)
        {
            var seen = 0;
            for (var e = 0; e < Editor.Draft.Entries.Count; e++)
                if (Editor.Models.Definition(Editor.Draft.Entries[e].PartName) is { B9Modules.Count: > 0 } && seen++ == nth)
                    return e;
            return -1;
        }
        for (var j = 0; j < 3; j++)
        {
            var nth = j;
            Do(() =>
            {
                var index = B9Index(nth);
                if (index < 0)
                {
                    if (nth == 0)
                        b9Rows.Add("no part with a part switch on the craft");
                    return;
                }
                Editor.PartWindows.CloseAll();
                var entry = Editor.Draft.Entries[index];
                var def = Editor.Models.Definition(entry.PartName)!;
                b9Rows.Add($"{entry.PartName}: modules {string.Join(",", def.B9Modules.Select(m => m.ModuleId + "[" + string.Join("/", m.Subtypes.Select(s => s.Name)) + "]"))}; "
                    + $"DLL editor fields {string.Join(",", ExternalModules.EditorFields(def, entry.KeptModules).Select(f => f.Module + "." + f.Name + "=" + f.Text))}");
                Check(Editor.PartWindows.Open(entry.EntryId, new Vector2(40, 140)) == "opened", entry.PartName + ": the editor window opens");
            });
            for (var k = 0; k < 4; k++)
            {
                var pick = k;
                Do(() =>
                {
                    var index = B9Index(nth);
                    if (index < 0)
                        return;
                    var entry = Editor.Draft.Entries[index];
                    var def = Editor.Models.Definition(entry.PartName)!;
                    if (pick / 2 >= def.B9Modules.Count)
                        return;
                    // Two subtypes of each switch module in turn: k 0,1 the first module, 2,3 the second.
                    var module = def.B9Modules[pick / 2];
                    var st = module.Subtypes[Math.Min(1 - pick % 2, module.Subtypes.Count - 1)];
                    var chose = Editor.PartWindows.Find(entry.EntryId)?.ChooseB9(module.ModuleId, st.Name) ?? false;
                    b9Rows.Add($"  choose {module.ModuleId}/{st.Name}: {(chose ? "chosen" : "NOT chosen")}");
                });
                Wait(0.5);
                Do(() =>
                {
                    var index = B9Index(nth);
                    if (index < 0)
                        return;
                    var entry = Editor.Draft.Entries[index];
                    var def = Editor.Models.Definition(entry.PartName)!;
                    if (pick / 2 >= def.B9Modules.Count)
                        return;
                    var resources = PartWindowModel.BuildEditor(Editor.Draft, entry.EntryId, def, "x").Resources;
                    var meshes = Editor.Scene.HolderAt(index) is { } holder
                        ? holder.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Where(m => m.IsVisibleInTree()).Select(m => m.Name.ToString()).OrderBy(n => n).ToArray()
                        : Array.Empty<string>();
                    b9Rows.Add($"    mass {entry.MassTonnes:0.#####} t; resources {string.Join(",", resources.Select(r => r.Name + "=" + r.MaxAmount))}; meshes {meshes.Length}: {string.Join(",", meshes.Take(8))}");
                });
            }
        }
        // Plan 1688: a fuel switch left on its rocket-fuel subtype, so the effect mod's engine has propellant when it is throttled up.
        Do(() =>
        {
            for (var nth = 0; B9Index(nth) is var index and >= 0; nth++)
            {
                var entry = Editor.Draft.Entries[index];
                foreach (var module in Editor.Models.Definition(entry.PartName)!.B9Modules)
                    if (module.Subtypes.FirstOrDefault(s => s.Name == "LFO") is { } lfo)
                        b9Rows.Add($"  fuel for the engine: {entry.PartName} {module.ModuleId}/LFO {((Editor.PartWindows.Open(entry.EntryId, new Vector2(40, 140)) is var _ && (Editor.PartWindows.Find(entry.EntryId)?.ChooseB9(module.ModuleId, lfo.Name) ?? false)) ? "chosen" : "NOT chosen")}");
            }
        });
        // Plan 1931: the KIS items go into each container in the editor, slot by slot (slot 0 first), through KIS's own AddItem on a throwaway part
        // of the container; the kept nodes go on the craft's entry. The craft is saved, read back from its file, and the items it holds are read again.
        if (kisItems is { Length: > 0 })
        {
            Do(() =>
            {
                for (var e = 0; e < Editor.Draft.Entries.Count; e++)
                {
                    var entry = Editor.Draft.Entries[e];
                    if (!IsKisContainerPart(entry.PartName) || Editor.Models.Definition(entry.PartName) is not { } container)
                        continue;
                    for (var slot = 0; slot < kisItems.Length; slot++)
                    {
                        var item = kisItems[slot];
                        if (kisItemDefs.GetValueOrDefault(item) is not { } itemDef)
                        {
                            kisRows.Add($"{entry.PartName} slot {slot} {item}: no definition");
                            continue;
                        }
                        var kept = ExternalModules.AddEditorItem(container, Editor.Draft.KeptModulesOf(entry.EntryId), itemDef, slot, out var error);
                        if (kept is null)
                        {
                            kisRows.Add($"{entry.PartName} slot {slot} {item}: refused: {error}");
                            continue;
                        }
                        Editor.Draft.SetKeptModules(entry.EntryId, kept);
                        kisRows.Add($"{entry.PartName} slot {slot} {item}: added in the editor");
                    }
                }
            });
            Do(() =>
            {
                Editor.TopBar.SetShipName(KisShipName);
                Editor.TopBar.SaveButton!.EmitSignal(BaseButton.SignalName.Pressed);
                var path = Path.Combine(new GameFolder(_flow.SavesRoot).ShipsVabPath(Flight!.ActiveGameSlug!), KisShipName + ".craft");
                var written = File.Exists(path) ? File.ReadAllText(path) : "";
                kisRows.Add($"saved {KisShipName}.craft: {written.Length} characters, holds ModuleKISInventory: {written.Contains("ModuleKISInventory", StringComparison.Ordinal)}, ITEM nodes {CountOccurrences(written, "ITEM")}");
                if (EditorCraftFiles.Load(path, Editor.PartCatalogue, out _, out _) is not { } loaded)
                {
                    kisRows.Add("the saved craft does not load");
                    return;
                }
                for (var e = 0; e < loaded.Entries.Count; e++)
                {
                    var entry = loaded.Entries[e];
                    if (!IsKisContainerPart(entry.PartName) || Editor.Models.Definition(entry.PartName) is not { } container)
                        continue;
                    kisRows.Add($"loaded {entry.PartName}: items [{string.Join(", ", ExternalModules.EditorItems(container, loaded.KeptModulesOf(entry.EntryId)))}]");
                }
            });
        }
        Wait(0.5);
        Do(() =>
        {
            Shot("partsweep-b9.png");
            Editor.PartWindows.CloseAll();
            Editor.Scene.Camera.ClearFreeView();
            _partSweepWatch = true; // Plan 1727: a flight end from here on fails the sweep (PartSweepLostCraft)
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount >= 1 && _stepSeconds > 4.0);
        var parts = new List<(string Mod, string Part, string Id)>();
        Do(() =>
        {
            var session = Flight!.Session!;
            CloseFirstRunNotices();
            var frame = session.CaptureFrame();
            var flightParts = frame.Vessels.Count > 0 ? frame.Vessels[0].Parts : null;
            // Plan 1727: a sweep that launched no parts never passes, and a part that should be on the launched craft and is not is a failure.
            Check((flightParts?.Count ?? 0) > 0, "the part sweep launched no parts (launchedParts 0)");
            foreach (var (mod, part) in present)
                if (flightParts?.FirstOrDefault(p => p.PartName == part) is { PartInstanceId: { } id })
                    parts.Add((mod, part, id));
                else
                {
                    rows.Add($"{mod} | {part} | not on the launched vessel");
                    Check(false, $"{mod} | {part}: not on the launched vessel");
                }
            report["launchedParts"] = flightParts?.Count ?? 0;
            report["externalParts"] = session.ExternalPartCount;
            report["externalPerPart"] = parts.Select(p => $"{p.Part}: {(session.ExternalReadouts(0, p.Id).Count + session.ExternalFields(0, p.Id).Count > 0 || session.GetAvailableActions(0, p.Id).Any(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionExternalPrefix, StringComparison.Ordinal)) ? "DLL controls" : "no DLL controls")}").ToArray();
            report["exceptionsAtLaunch"] = NativeProvider?.Digest.Total ?? -1;
        });
        // Every part's window, every button and slider once. The presses are planned per part when its turn comes (a press can add or remove buttons).
        var queue = new Queue<(string Mod, string Part, string Id, string Action, bool Slider, double Value)>();
        var partIndex = 0;
        string? pendingId = null;
        var pendingBefore = "";
        string? pendingShot = null; // Plan 1871: an inventory press is pictured once it has taken effect (the KIS window is drawn by the mod's OnGUI)
        // Plan 1959 (<c>-mods-skip-presses</c>): no press is made, so a check that reads the launched craft (the EVA kerbal, plan 1959) skips the sweep's hours.
        var pressSteps = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-skip-presses") is null ? 260 : 0;
        for (var step = 0; step < pressSteps; step++)
        {
            Do(() =>
            {
                var session = Flight?.Session;
                if (session is null)
                    return;
                if (queue.Count == 0)
                {
                    if (partIndex >= parts.Count)
                        return;
                    var (mod, part, id) = parts[partIndex++];
                    // Plan 1931: the KIS items were put in the editor (before the launch), so the flight's containers hold what the craft carried.
                    var hud = Flight!.FlightHud;
                    hud?.Windows?.CloseAll();
                    var vessel = PartSweepVessel(session, id);
                    var opened = hud?.Windows?.Open(vessel, id, new Vector2(300, 120));
                    var info = session.GetPartInfo(vessel, id);
                    if (info is null)
                    {
                        rows.Add($"{mod} | {part} | no part info");
                        return;
                    }
                    var model = PartWindowModel.Build(session, info.Value);
                    // Plan 1756: the deploy row (a leg's, a panel's) is a button of its own, not one of the actions, so it is named and pressed too.
                    var deployText = model.Deploy is { } dr ? dr.Text + (dr.Enabled ? "" : " (off)") : "none";
                    rows.Add($"{mod} | {part} | window {opened}: {model.Actions.Count} buttons [{string.Join(", ", model.Actions.Select(a => a.Label + (a.Enabled ? "" : " (off)")))}], "
                        + $"{model.Sliders.Count} sliders, {model.Info.Count} info, deploy [{deployText}], readouts [{string.Join(", ", session.ExternalReadouts(vessel, id).Select(r => r.Label + "=" + r.Value))}]");
                    // Plan 2232: with -mods-kis-gui the sweep does not press the pod's Go EVA. The GUI flow makes it itself, after the container's window is
                    // open: with the person already outside, KIS drew no window for the container (0 slot candidates; plan 2202's run passed with the sweep's press).
                    var kisGuiFlow = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-gui") is not null;
                    foreach (var a in model.Actions.Where(a => a.Enabled && !(kisGuiFlow && a.Id.StartsWith("GoEva", StringComparison.Ordinal))))
                        queue.Enqueue((mod, part, id, a.Id, false, 0));
                    if (model.Deploy is { Enabled: true, ActionId: { } deployId })
                        queue.Enqueue((mod, part, id, deployId, false, 0));
                    foreach (var s in model.Sliders.Where(s => !s.ViewOnly))
                        queue.Enqueue((mod, part, id, s.Id, true, PartSweepSliderTarget(s.Min, s.Max, s.Value)));
                    return;
                }
                var q = queue.Dequeue();
                var before = PartSweepState(session, q.Id, TransferText());
                var thrown = NativeProvider?.Digest.Total ?? 0;
                string? result;
                try
                {
                    result = session.ExecuteAction(PartSweepVessel(session, q.Id), q.Id, q.Action, q.Value);
                }
                catch (Exception e)
                {
                    result = "SESSION THREW " + e.GetType().Name + ": " + e.Message;
                }
                // Plan 1709: a transfer button is the head's (PartWindows.Run): the session checked the press above, and the window's own button opens the
                // panel as the player's press does. The sweep read its state as "nothing visible" before, because it never pressed the button.
                if (result is null && !q.Slider && (q.Action == DemoFreePlaySession.ActionTransferResources
                    || q.Action.StartsWith(DemoFreePlaySession.ActionTransferCrewPrefix, StringComparison.Ordinal)))
                    Flight?.FlightHud?.Windows?.Find(PartSweepVessel(session, q.Id), q.Id)?.ButtonFor(q.Action)?.EmitSignal(BaseButton.SignalName.Pressed);
                var label = q.Slider ? q.Action + " to " + q.Value.ToString("0.###") : q.Action;
                GD.Print($"[Periapsis.Godot] part sweep press {q.Part} {label}: {(result is null ? "accepted" : "refused: " + result)}, threw {(NativeProvider?.Digest.Total ?? 0) - thrown}");
                rows.Add($"{q.Mod} | {q.Part} | {(q.Slider ? "slider" : "button")} {label} | {(result is null ? "" : "refused: " + result + " | ")}"
                    + ((NativeProvider?.Digest.Total ?? 0) > thrown ? "THREW " + ((NativeProvider?.Digest.Total ?? 0) - thrown) + " | " : "")
                    + "@");
                pendingId = q.Id;
                pendingBefore = before;
                pendingShot = !q.Slider && label.Contains("nventor", StringComparison.OrdinalIgnoreCase) ? "partsweep-" + q.Part + "-" + q.Action.Replace(':', '-') + ".png" : null;
            });
            // Plan 1706: read after 0.3 s, and while nothing has changed up to 6 s: DMagic's experiments wait for their clip (4 s on the surface laser) before
            // they file, and a clip plays for seconds. A press that changes its part reads at 0.3 s, as before.
            Add(() => _stepSeconds > 0.3 && (_stepSeconds > 6.0 || PartSweepPressChanged(pendingId, pendingBefore)));
            // Plan 2235: a press that opens a dialog with a text field (the pod's Vessel properties: the rename dialog) leaves it up with the keyboard. The head
            // holds every key while a text field has the keyboard (the forwarder's text-input guard), so KIS's backpack key stopped for the rest of the sweep.
            // The player closes such a dialog (Cancel changes nothing); the sweep does the same, once the press has taken effect.
            Do(() =>
            {
                var focus = (Engine.GetMainLoop() as SceneTree)?.Root.GuiGetFocusOwner();
                for (Node? node = focus; node is not null; node = node.GetParent())
                {
                    if (node is not Periapsis.GodotHead.Ui.RenameDialog dialog)
                        continue;
                    GD.Print("[Periapsis.Godot] part sweep closed the rename dialog the press opened (Cancel)");
                    rows.Add("rename dialog | closed by Cancel: its text field held the keyboard");
                    dialog.CancelButton.EmitSignal(BaseButton.SignalName.Pressed);
                    break;
                }
            });
            // A press's effect is read after the modules stepped: the row's state stamp is replaced by what changed.
            Do(() =>
            {
                if (pendingShot is { } picture)
                {
                    Shot(picture); // Plan 1871: the inventory window the press opened (or closed), as the player sees it
                    // The mod windows drawn now, with where they are and what kinds of element each holds (a window of the KIS inventory shows its slot boxes and textures).
                    var drawn = (NativeProvider?.GuiWindows() ?? Enumerable.Empty<ExternalGuiWindow>()).Where(w => !w.Screen)
                        .Select(w => $"{w.Owner} '{w.Title}' at ({w.X:0},{w.Y:0}) {w.Width:0}x{w.Height:0}: " + string.Join(",", w.Elements.GroupBy(e => e.Kind).Select(g => g.Key + " x" + g.Count())));
                    GD.Print($"[Periapsis.Godot] part sweep {picture}: mod windows {string.Join(" | ", drawn)}");
                    // Plan 1901: the item icons of each KIS inventory window: the texture elements (an icon is a texture with pixels), and how many of the slot
                    // boxes (the 40 to 60 pixel boxes of KIS's grid) hold one, from each element's centre.
                    foreach (var w in (NativeProvider?.GuiWindows() ?? Enumerable.Empty<ExternalGuiWindow>()).Where(w => !w.Screen && w.Owner.StartsWith("KIS.", StringComparison.Ordinal)))
                    {
                        var slots = w.Elements.Where(e => e.Kind == ExternalGuiKind.Box && e.Width is >= 40f and <= 60f && e.Height is >= 40f and <= 60f).ToList();
                        var icons = w.Elements.Where(e => e.Kind == ExternalGuiKind.Texture).ToList();
                        var withPixels = icons.Count(e => e.TextureName.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal));
                        var perSlot = slots.Select(b => icons.Count(e =>
                        {
                            var cx = e.X + e.Width / 2f;
                            var cy = e.Y + e.Height / 2f;
                            return cx >= b.X && cx <= b.X + b.Width && cy >= b.Y && cy <= b.Y + b.Height;
                        })).ToList();
                        kisRows.Add($"{w.Owner} '{w.Title}': {slots.Count} slot boxes, {icons.Count} textures, {withPixels} with pixels, "
                            + $"{perSlot.Count(n => n > 0)} slots with a texture, per slot [{string.Join(",", perSlot)}]");
                        // Plan 1914: per slot, the fraction of the slot's area the icon covers (the share of the icon's pixels that are opaque, over the part of
                        // the slot its rectangle fills) and the mean brightness (0 to 1, RGB average) of those opaque pixels.
                        var coverage = new List<string>();
                        var brightness = new List<string>();
                        foreach (var b in slots)
                        {
                            double slotArea = b.Width * b.Height, coveredArea = 0, lumSum = 0;
                            long opaqueTotal = 0;
                            foreach (var e in icons)
                            {
                                var cx = e.X + e.Width / 2f;
                                var cy = e.Y + e.Height / 2f;
                                if (!(cx >= b.X && cx <= b.X + b.Width && cy >= b.Y && cy <= b.Y + b.Height)
                                    || !e.TextureName.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal)
                                    || !ExternalTextures.TryGet(e.TextureName, out var tex) || tex.Width * tex.Height <= 0)
                                    continue;
                                var inside = Math.Max(0f, Math.Min(b.X + b.Width, e.X + e.Width) - Math.Max(b.X, e.X))
                                    * Math.Max(0f, Math.Min(b.Y + b.Height, e.Y + e.Height) - Math.Max(b.Y, e.Y));
                                long opaque = 0;
                                double lum = 0;
                                for (var i = 0; i + 3 < tex.Rgba.Length; i += 4)
                                {
                                    if (tex.Rgba[i + 3] < 128)
                                        continue;
                                    opaque++;
                                    lum += (tex.Rgba[i] + tex.Rgba[i + 1] + tex.Rgba[i + 2]) / (3.0 * 255.0);
                                }
                                coveredArea += inside / slotArea * (opaque / (double)(tex.Width * tex.Height));
                                lumSum += lum;
                                opaqueTotal += opaque;
                            }
                            coverage.Add((100.0 * coveredArea).ToString("0.0") + "%");
                            brightness.Add(opaqueTotal > 0 ? (lumSum / opaqueTotal).ToString("0.00") : "-");
                        }
                        kisRows.Add($"per slot coverage [{string.Join(", ", coverage)}], mean brightness [{string.Join(", ", brightness)}]");
                        kisRows.Add("last camera render: " + (NativeProvider?.CameraRenderNote ?? ""));                    }
                    pendingShot = null;
                }
                var session = Flight?.Session;
                if (session is null || pendingId is null || rows.Count == 0 || !rows[^1].EndsWith("@", StringComparison.Ordinal))
                    return;
                var diff = PartSweepDiff(pendingBefore, PartSweepState(session, pendingId, TransferText()));
                rows[^1] = rows[^1].Substring(0, rows[^1].Length - 1) + (diff.Length > 0 ? diff : "nothing visible");
                // Plan 1709: the transfer panel the press opened is read, then closed for the next press.
                Flight?.FlightHud?.Windows?.CloseResourceTransfer();
                Flight?.FlightHud?.Windows?.CloseCrewTransfer();
                pendingId = null;
            });
        }
        // Plan 1934 (<c>-mods-kis-drop</c>): one item taken out of the first KIS container of the flight with KIS's own Drop (the context menu's call), then
        // read back: the stand-in world's new parts, the sim's vessels, and the container's items. Nothing is picked up here (see the pick-back step).
        // Plan 2202: -mods-kis-gui (and the attach and stock-pack modes) run this block too. It was gated on -mods-kis-drop alone, so a run with
        // -mods-kis-gui -mods-kis-fps never reached the GUI flow, the backpack window, or the fps phases (the report had no kisDrop, no kisFps).
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-drop") is not null
            || FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-gui") is not null
            || FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-attach") is not null
            || FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-stock-pack") is not null)
        {
            var drop = new List<string>();
            report["kisDrop"] = drop;
            var dropSlot = int.TryParse(FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-drop"), out var sl) ? sl : 0;
            var container = "";
            // Plan 1937: the dropped item is bridged to a sim probe on the pad (a few metres east of the craft), drawn and simulated; the pick-back removes it.
            string? itemName = null;
            string? strandedId = null;
            // Plan 2119 (slice 5, <c>-mods-kis-attach</c>, with <c>-mods-kis-items KIS_bomb1,...</c>): the item of the GUI path is the surface-mounted bomb item instead of the wrench
            // (the wrench cannot be attached). After the pointer starts, the attach key is held and a click on the craft's container joins the item to it; the item is then grabbed
            // off the craft (detach) and put down on the ground, where the rest of the check (the pick-back) takes it.
            var attachCheck = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-attach") is not null;
            var kisItem = attachCheck ? "KIS_bomb1" : "KIS_wrench";
            string? attachedId = null;
            // Plan 1953/1967 (<c>-mods-kis-gui</c>): the drop is made through the GUI instead of the direct call below. The wrench is dragged from the container
            // into the kerbal's inventory, then a left press on the kerbal's slot and a release in the world make KIS's own drop (plan 1967; the menu does
            // not offer Drop for it, plan 1962). The rest of this block (the drop's read-back and the pad check) is shared.
            var viaGui = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-gui") is not null;
            var stockPackCheck = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-stock-pack") is not null; // plan 2119 slice 8
            const string stockItem = "strutCube";
            string? guiRefused = null;
            // Plans 2210, 2218: the fps targets are report-only (the readings over them are listed in the report) and do not stop the GUI flow. Kept apart from guiRefused.
            var kisFpsRefusals = new List<string>();
            string? guiItemName = null;
            var guiInfo = new List<string>();
            // Plan 2246: the EVA pod's hatch (the sim's own, HatchPoint) and the container's centre, inertial, read before Go EVA.
            (Vec3 Hatch, Vec3 Outward, Vec3 Container)? evaSpot = null;
            // Plan 1962: the kerbal that receives the wrench, found after it goes outside (the source of its drop).
            string? kerbal = null;
            var personMassBare = double.NaN;
            var personMassLoaded = double.NaN;
            if (viaGui)
            {
                // Plan 1970: the GUI path has about 1,970 steps with frames slowed by the mod load; the sweep's budget covers it.
                _stallSeconds = PartSweepStallSeconds; // Plan 2212: the GUI path's ~1,970 steps run slower under load; a stall fails it, not a total
                const string guiOwner = "KIS.ModuleKISInventory";
                // Plan 1962 (diagnostic): does the container's window draw before the person goes outside?
                Do(() =>
                {
                    var c0 = parts.FirstOrDefault(p => IsKisContainerPart(p.Part)).Id ?? "";
                    if (NativeProvider is null || string.IsNullOrEmpty(c0))
                        return;
                    NativeProvider.KisFlightOpenWindow(c0);
                    guiInfo.Add($"pre-EVA {c0}: {NativeProvider.KisFlightShowGui(c0)}");
                });
                Wait(0.5);
                Do(() =>
                {
                    if (NativeProvider is null)
                        return;
                    guiInfo.Add("pre-EVA KIS windows: " + string.Join(" | ", NativeProvider.GuiWindows().Where(w => w.Owner == guiOwner).Select(w => $"'{w.Title}' id {w.Id}")));
                });
                // Plan 1958: the person seated in the pod goes outside (the core's EVA call), then what the stand-in gives that kerbal is read: its KIS inventory
                // (a part with the name kerbalEVA and a ModuleKISInventory, with invType) or none.
                Do(() =>
                {
                    var session = Flight?.Session;
                    if (session is null || NativeProvider is null)
                        return;
                    var person = session.PrimaryCrew.Values.SelectMany(n => n).FirstOrDefault();
                    if (person is null)
                    {
                        guiInfo.Add("eva: no crew aboard the craft");
                        return;
                    }
                    // Plan 2119 (slice 8, <c>-mods-kis-stock-pack</c>): the person steps out carrying one stock item in the stock backpack beside the chute.
                    // KIS's backpack is live from the next step, so the item must have moved into it, and the stock backpack panel and the stock crane must be gone.
                    if (stockPackCheck)
                    {
                        var catalogue = session.ItemCatalogue;
                        var evaDef = session.PartDefinitionByName(DemoFreePlaySession.EvaPartName);
                        var holder = catalogue is null || evaDef is null ? null : Periapsis.Sim.Inventory.EditorInventory.OpenDefault(evaDef, catalogue);
                        // The stock backpack has two slots and the chute and the jetpack fill them: the jetpack is left behind to make room for the item.
                        for (var slot = 0; holder is not null && slot < holder.Items.SlotCount; slot++)
                            if (holder.Items[slot] is { } held && held.PartName == DemoFreePlaySession.EvaJetpackItem)
                                holder.Items.TryRemove(slot, held.Quantity, out _);
                        if (holder is null || catalogue!.Get(stockItem) is not { } spec || !holder.Items.TryAdd(spec).Ok)
                            guiRefused = "the stock backpack of the person could not be given " + stockItem;
                        else
                            session.World.Roster.Update(person, m => m.WithNode(Periapsis.Sim.Inventory.RosterInventory.ToRosterNode(holder)));
                    }
                    // Plan 2246: where the sim puts the hatch and the container, read from the craft as it stands before the person steps out.
                    if (session.TryPrimaryPhys(out var craftPhys, out _) && session.World.Vessels.Count > 0)
                    {
                        var craft = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
                        var att = session.EffectiveAttitude;
                        var craftParts = craft.AssemblyParts ?? new List<CraftAssemblyPart>();
                        var com = Periapsis.Sim.Physics.MassBlocks.CentreOfMassOf(craftParts);
                        var podPart = craftParts.Where(p => p.PartName is not null && p.PartName.Contains(KisEvaPod, StringComparison.Ordinal)).Select(p => (CraftAssemblyPart?)p).FirstOrDefault();
                        var contPart = craftParts.Where(p => p.PartName is not null && IsKisContainerPart(p.PartName)).Select(p => (CraftAssemblyPart?)p).FirstOrDefault();
                        var hatch = podPart is { } pod ? session.HatchPoint(craft, pod.PartInstanceId, att, craftPhys.Position) : null;
                        if (hatch is { } h && contPart is { } cont)
                        {
                            var containerCentre = craftPhys.Position + att.Rotate(CraftAssembly.AssemblyToBodyPosition(cont.LocalPose.Position - com));
                            evaSpot = (h.Position, h.Outward, containerCentre);
                            guiInfo.Add($"eva layout (m, before Go EVA): hatch to container {(h.Position - containerCentre).Magnitude:F2}; hatch outward {h.Outward.X:F2},{h.Outward.Y:F2},{h.Outward.Z:F2}; "
                                + $"pod assembly pose {podPart!.Value.LocalPose.Position.X:F2},{podPart.Value.LocalPose.Position.Y:F2},{podPart.Value.LocalPose.Position.Z:F2}; "
                                + $"container assembly pose {cont.LocalPose.Position.X:F2},{cont.LocalPose.Position.Y:F2},{cont.LocalPose.Position.Z:F2}; centre of mass {com.X:F2},{com.Y:F2},{com.Z:F2}");
                        }
                        else
                            guiInfo.Add($"eva layout: no hatch or no container (pod part {podPart is not null}, container part {contPart is not null}, hatch {hatch is not null})");
                    }
                    // Plan 2202: the part sweep above presses the pod's Go EVA button, so the person may be outside already: a KIS kerbal inventory is then
                    // there, and GoEva would be refused ("only from a crewed craft") and stop the drop. The step takes that state as done.
                    var alreadyOut = NativeProvider.KisFlightKerbalId() is not null;
                    var refusal = alreadyOut ? null : session.GoEva(person);
                    guiInfo.Add(alreadyOut ? $"eva: {person} is outside already (the part sweep's Go EVA; primary kind {session.PrimaryKind})"
                        : refusal is null ? $"eva: {person} went outside (primary kind {session.PrimaryKind})" : "eva: go outside refused: " + refusal);
                    // Plan 2246: the same instant as the placement (the pad turns with the body, so a read a second later is 100 m off).
                    if (evaSpot is { } at && session.TryPrimaryPhys(out var placed, out _))
                        guiInfo.Add($"eva distances at Go EVA (m): person to hatch {(placed.Position - at.Hatch).Magnitude:F2}; person to container {(placed.Position - at.Container).Magnitude:F2}");
                });
                Wait(1.0);
                if (stockPackCheck)
                {
                    Do(() =>
                    {
                        var session = Flight?.Session;
                        if (session is null || NativeProvider is null || guiRefused is not null)
                            return;
                        var id = NativeProvider.KisFlightKerbalId();
                        var inKis = id is null ? new List<string>() : NativeProvider.KisFlightItems(id).ToList();
                        var why = session.ConstructionRefusal();
                        guiInfo.Add($"stock pack: KIS person {session.PersonUsesExternalInventory}; crane refusal '{why}'; stock panel {(session.CarriedRow() is null ? "hidden" : "shown")}; "
                            + $"in KIS [{string.Join(", ", inKis)}]; stock {stockItem} {session.CarriedCount(stockItem)}, chute {session.CarriedCount(DemoFreePlaySession.EvaChuteItem)}, jetpack {session.CarriedCount(DemoFreePlaySession.EvaJetpackItem)}");
                        if (!session.PersonUsesExternalInventory)
                            guiRefused = "the person does not use KIS's backpack (the provider says the inventory is not live)";
                        else if (why is null || !why.Contains("mod", StringComparison.OrdinalIgnoreCase) || session.ConstructionMode)
                            guiRefused = "the stock crane is still offered to a person with KIS's backpack: " + (why ?? "no refusal");
                        else if (session.CarriedRow() is not null)
                            guiRefused = "the stock backpack panel is still shown to a person with KIS's backpack";
                        else if (!inKis.Any(l => l.EndsWith("=" + stockItem, StringComparison.Ordinal)))
                            guiRefused = "the stock item " + stockItem + " did not move into KIS's backpack";
                        else if (session.CarriedCount(stockItem) != 0)
                            guiRefused = "the stock item " + stockItem + " is in both backpacks";
                        else if ((session.CarriedCount(DemoFreePlaySession.EvaChuteItem) ?? 0) < 1)
                            guiRefused = "the parachute left the stock slots (the flight reads it there)";
                        // The rest of the flow expects the wrench in the first slot: the moved item goes back out of KIS's backpack.
                        else if (id is not null && !NativeProvider.KisFlightTakeOut(id, stockItem))
                            guiRefused = "could not take the stock item out of KIS's backpack again for the rest of the check";
                        // The key-bindings page lists the keys KIS reads, read only (plan 2119 slice 2 built the rows; slice 8 reads them from the real page).
                        else if (KeyBindingRowsRefusal(guiInfo) is { } rows)
                            guiRefused = rows;
                        // The crew window is drawn by the head: open it and read what it offers a person outside.
                        else if (Flight?.FlightHud is { Rail: { } rail })
                            rail.ButtonFor(Periapsis.GodotHead.Ui.ToolRail.CrewId).EmitSignal(BaseButton.SignalName.Pressed);
                        else
                            guiRefused = "the flight has no HUD to read the crew window from";
                    });
                    Wait(0.5);
                    Do(() =>
                    {
                        if (guiRefused is not null)
                            return;
                        var crew = Flight?.FlightHud?.Crew;
                        var names = crew is null ? new List<string>() : crew.EvaButtons.Select(b => b.Name.ToString()).ToList();
                        guiInfo.Add($"crew window: visible {crew?.Visible}; the person's buttons [{string.Join(", ", names)}]");
                        if (crew is not { Visible: true })
                            guiRefused = "the crew window did not open";
                        else if (names.Contains("Construction"))
                            guiRefused = "the crew window offers the stock Construction button to a person with KIS's backpack";
                        else if (!names.Contains("PlantFlag"))
                            guiRefused = "the crew window shows none of the person's buttons (the check cannot tell the crane is gone): [" + string.Join(", ", names) + "]";
                    });
                }
                Do(() =>
                {
                    if (NativeProvider is null)
                        return;
                    guiInfo.Add("eva kerbal KIS: " + string.Join("; ", NativeProvider.KisFlightKerbalInventories()));
                    kerbal = NativeProvider.KisFlightKerbalId();
                    if (kerbal is null)
                        guiRefused = "no kerbal with a KIS inventory (the window step)";
                    // Plan 2119 (slice 4): the person's mass of record before they carry anything (the backpack's contents are part of it from then on).
                    personMassBare = Flight?.Session?.PrimaryInventory?.TotalMassKg ?? double.NaN;
                });
                string ContainerIdNow() => parts.FirstOrDefault(p => IsKisContainerPart(p.Part)).Id ?? "";
                // Plan 1962: the textured slots of one KIS inventory's window (the window the module draws, by its instance id), in reading order.
                List<(int Window, float X, float Y)> SlotsOf(string partId)
                {
                    var found = new List<(int Window, float X, float Y)>();
                    var id = NativeProvider!.KisFlightInventoryWindowId(partId);
                    if (NativeProvider.GuiWindows().FirstOrDefault(w => w.Owner == guiOwner && w.Id == id) is not { } win)
                        return found;
                    // The slot's picture (a texture for an item's icon) or, for an empty slot, its 50 x 50 frame box (a kerbal's empty slots draw only the box).
                    foreach (var e in win.Elements.Where(e => (e.Kind == ExternalGuiKind.Texture && e.Width >= 12 && e.Width <= 96 && e.Height >= 12 && e.Height <= 96)
                        || (e.Kind == ExternalGuiKind.Box && e.Width == 50 && e.Height == 50))
                        .OrderBy(e => e.Y).ThenBy(e => e.X))
                        found.Add((win.Id, (float)(e.X + e.Width / 2), (float)(e.Y + e.Height / 2)));
                    return found;
                }
                string WindowsNow() => string.Join(" | ", NativeProvider!.GuiWindows().Where(w => w.Owner == guiOwner).Select(w => $"'{w.Title}' id {w.Id} at {w.X:0},{w.Y:0}"));
                var containerSlots = new List<(int Window, float X, float Y)>();
                var kerbalSlots = new List<(int Window, float X, float Y)>();
                // Plan 2119 (slice 2): the player's keys, through the head's forwarder as Boot sends them (a script stands in for the keyboard: no real key is pressed in a
                // background window). The backpack key opens KIS's window with no press on a button, holding the grab key starts KIS's grab mode.
                // The flight's own frame runs the forwarder each frame (a real keyboard with no key down would clear the keys), so the script is set on the flight's.
                ExternalInputForwarder keyForwarder = Flight!.ExternalInput;
                void SendKeys(params string[] keys)
                {
                    // The pointer sits where no window is: KIS's inventory window takes an input lock while the pointer is over it (its OnGUI), and a key is not read then.
                    var free = NativeProvider?.KisFlightFreePoint() ?? (960f, 540f);
                    keyForwarder.Script = () => new ExternalKeyState(keys, free.Item1, free.Item2, 0);
                }
                // Plan 2119 (slice 4): the pointer is put on a point of the world through the head's own camera, and the world clicks are the forwarder's left button.
                // The stand-in world is the scene's with its third axis negated (the hover check's map).
                Godot.Vector3 ToScene((float X, float Y, float Z) c) => new Godot.Vector3(c.X, c.Y, -c.Z) + GodotFrames.SceneOrigin;
                var aimTarget = Godot.Vector3.Zero;
                var aimOk = false;
                var aimPixel = Godot.Vector2.Zero;
                string[] heldKeys = Array.Empty<string>();
                // The camera looks at a point, then is turned so that the point falls on the pixel no KIS window covers (a pointer over a window hovers and places
                // nothing, as in the game); the point's pixel is the head's own projection. The steps are queued here, in order.
                void AimCameraAt(Func<Godot.Vector3?> where)
                {
                    Do(() =>
                    {
                        aimOk = false;
                        if (guiRefused is not null || NativeProvider is null || Flight?.FlightCamera is not { } cam)
                            return;
                        if (where() is not { } point)
                        {
                            guiRefused = "no point of the world to aim the camera at";
                            return;
                        }
                        aimTarget = point;
                        aimOk = true;
                        cam.SetFreeView(cam.Up.Normalized() * 2f + GodotFrames.SceneOrigin, point, cam.Up.Normalized());
                    });
                    Wait(0.4);
                    Do(() =>
                    {
                        if (!aimOk || NativeProvider is null || Flight?.FlightCamera is not { } cam)
                            return;
                        var free = NativeProvider.KisFlightFreePoint();
                        var depth = (float)(aimTarget - cam.GlobalPosition).Length();
                        var size = cam.GetViewport().GetVisibleRect().Size;
                        var offset = cam.ProjectPosition(new Godot.Vector2(free.X, free.Y), depth) - cam.ProjectPosition(size / 2, depth);
                        cam.SetFreeView(cam.Up.Normalized() * 2f + GodotFrames.SceneOrigin, aimTarget - offset, cam.Up.Normalized());
                    });
                    Wait(0.4);
                    Do(() =>
                    {
                        if (!aimOk || Flight?.FlightCamera is not { } cam)
                            return;
                        aimPixel = cam.UnprojectPosition(aimTarget);
                        // The pointer rests on the point (the keys held stay down) until the click: KIS's pointer follows it with its own ray every frame.
                        var p = aimPixel;
                        keyForwarder.Script = () => new ExternalKeyState(heldKeys, p.X, p.Y, 0);
                    });
                    Wait(0.4);
                }
                // A left press and release at the aimed pixel (the keys of heldKeys stay down), with a pause after each for the ticks that read them.
                void ClickAt(string what)
                {
                    Do(() =>
                    {
                        if (!aimOk || guiRefused is not null)
                            return;
                        var p = aimPixel;
                        guiInfo.Add($"{what}: left button down at {p.X:0.0},{p.Y:0.0}");
                        keyForwarder.Script = () => new ExternalKeyState(heldKeys, p.X, p.Y, 1);
                    });
                    Wait(0.4);
                    Do(() =>
                    {
                        if (!aimOk)
                            return;
                        var p = aimPixel;
                        keyForwarder.Script = () => new ExternalKeyState(heldKeys, p.X, p.Y, 0);
                    });
                    Wait(0.5);
                }
                // Owner report: the game runs at 1 fps with the backpack open, and stays there after it closes. Four states are measured (before the first open, open,
                // closed again, after several opens and closes), each with the frame time, the profiler's scopes and the counts of the stand-in's objects and the
                // head's nodes; the run fails when the open or the later states cost more than the baseline plus a bound.
                // Plan 2202: the plain -mods-kis-gui run takes the backpack picture too (the fps block below takes it in its own run). The key opens and closes the
                // window, so the flow goes on with the backpack shut, as the fps block expects.
                if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-fps") is null)
                {
                    Wait(1.0);
                    Do(() => SendKeys("Tab"));
                    Wait(0.3);
                    Do(() => SendKeys());
                    Wait(1.5);
                    Do(() =>
                    {
                        Shot("kis-backpack-open.png"); // the plain run's backpack picture (the sun high, -sun-elevation 70)
                        var open = NativeProvider?.GuiWindows().Where(w => !w.Screen && w.Owner.StartsWith("KIS.", StringComparison.Ordinal)).ToList() ?? new();
                        kisRows.Add($"backpack open (plain gui run): {open.Count} KIS window(s): " + string.Join(" | ", open.Select(w => $"'{w.Title}' {w.Elements.Count} elements")));
                    });
                    Do(() => SendKeys("Tab"));
                    Wait(0.3);
                    Do(() => SendKeys());
                    Wait(1.5);
                }
                if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-fps") is not null)
                {
                    Do(() =>
                    {
                        _report["kisFps"] = _perf;
                        _report["kisFpsOverTarget"] = kisFpsRefusals;
                        // Plan 2210: frames are timed with vsync off (cost, not the refresh interval), as the fps checks of the other scenarios are.
                        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
                    });
                    void TapTab()
                    {
                        Do(() => SendKeys("Tab"));
                        Wait(0.3);
                        Do(() => SendKeys());
                        Wait(1.5);
                    }
                    void Phase(string name)
                    {
                        var rasterMs0 = 0.0;
                        var renders0 = 0L;
                        Do(() =>
                        {
                            rasterMs0 = NativeProvider?.CameraRenderMilliseconds ?? 0;
                            renders0 = NativeProvider?.CameraRenderCount ?? 0;
                        });
                        PerfPhase(name, 90, _ => { });
                        Do(() =>
                        {
                            var rasterPerFrame = ((NativeProvider?.CameraRenderMilliseconds ?? 0) - rasterMs0) / 90.0;
                            if (rasterPerFrame > KisRasterMsPerFrame)
                                kisFpsRefusals.Add($"'{name}' spends {rasterPerFrame:0.00} ms a frame drawing camera pictures (bound {KisRasterMsPerFrame} ms)");
                            _perf[name + "Counts"] = new
                            {
                                rasterRendersPerFrame = Math.Round(((NativeProvider?.CameraRenderCount ?? 0) - renders0) / 90.0, 2),
                                rasterMsPerFrame = Math.Round(rasterPerFrame, 3),
                                rasterSkips = NativeProvider?.CameraRenderSkips,
                                cameraProbe = NativeProvider?.CameraProbe,
                                cameraNote = System.Environment.GetEnvironmentVariable("PERIAPSIS_CAMERA_DIAG") == "1" ? NativeProvider?.CameraRenderNote : null,
                                engineObjects = NativeProvider?.EngineObjectCount,
                                windows = NativeProvider?.GuiWindows().Count(w => w.Owner.StartsWith("KIS.", StringComparison.Ordinal)),
                                kisShown = kerbal is null ? "" : NativeProvider?.KisFlightShowGui(kerbal),
                                godotNodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount),
                                godotObjects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount),
                                rasterRenders = NativeProvider?.CameraRenderCount,
                                rasterMilliseconds = Math.Round(NativeProvider?.CameraRenderMilliseconds ?? 0, 1),
                            };
                        });
                    }
                    // Plan 2210: a 3 s settle before the first baseline (run 2 measured 23 ms here against 12 to 14 ms in every closed state after it: the frames
                    // straight after the sweep, not the window, carried the difference).
                    Wait(3.0);
                    Phase("1-beforeOpen");
                    TapTab();
                    Phase("2-open");
                    Do(() =>
                    {
                        Shot("kis-backpack-open.png"); // the open window with its icons, the sun high (-sun-elevation 70)
                        foreach (var w in (NativeProvider?.GuiWindows() ?? Enumerable.Empty<ExternalGuiWindow>()).Where(w => !w.Screen && w.Owner.StartsWith("KIS.", StringComparison.Ordinal)))
                        {
                            kisRows.Add($"layout {w.Owner} '{w.Title}' at ({w.X:0},{w.Y:0}) {w.Width:0}x{w.Height:0}, {w.Elements.Count} elements");
                            foreach (var e in w.Elements)
                                kisRows.Add($"  {e.Kind} ({e.X:0.#},{e.Y:0.#}) {e.Width:0.#}x{e.Height:0.#} '{(e.Text.Length > 40 ? e.Text[..40] : e.Text).Replace('\n', '|')}' {e.TextureName} style='{e.Style}' look={(e.Look is null ? "none" : string.Join("|", e.Look.Backgrounds))}");
                            // The window's slot grid is drawn (a slot is an empty 40 to 60 px box: the head draws its frame unless ExternalGuiPaint says the box is a spacer),
                            // everything in it lies inside the window (the info box's last line is not cut), and the title names the person before the bar.
                            var slotBoxes = w.Elements.Where(e => e.Kind == ExternalGuiKind.Box && e.Width is >= 40f and <= 60f && e.Height is >= 40f and <= 60f).ToList();
                            var unframed = slotBoxes.Count(e => ExternalGuiPaint.DrawsNoFrame(e.Kind, e.Look is not null, e.Text, e.TextureName, e.Style));
                            if (slotBoxes.Count == 0 || unframed > 0)
                                guiRefused ??= $"KIS window '{w.Title}': {slotBoxes.Count} slot boxes, {unframed} of them drawn without a frame (the grid is invisible)";
                            if (w.Elements.Any(e => e.X + e.Width > w.Width + 0.5 || e.Y + e.Height > w.Height + 0.5))
                                guiRefused ??= $"KIS window '{w.Title}' {w.Width:0}x{w.Height:0}: an element reaches past the window";
                            if (w.Title.TrimStart().StartsWith('|'))
                                guiRefused ??= $"KIS window title '{w.Title}' has no text before the bar";
                        }
                    });
                    // The person's "Remove Helmet" button: the click reaches KIS, the model's helmet goes, the button reads "Put On Helmet" and the sim's person has no helmet
                    // (the head draws the figure from that); a second click puts it back.
                    string? HelmetButtonText() => NativeProvider?.GuiWindows().Where(w => !w.Screen && w.Owner.StartsWith("KIS.", StringComparison.Ordinal))
                        .SelectMany(w => w.Elements).FirstOrDefault(e => e.Kind == ExternalGuiKind.Button && e.Text.Contains("Helmet", StringComparison.OrdinalIgnoreCase))?.Text;
                    void ClickHelmet()
                    {
                        Do(() =>
                        {
                            var button = NativeProvider?.GuiWindows().Where(w => !w.Screen && w.Owner.StartsWith("KIS.", StringComparison.Ordinal))
                                .SelectMany(w => w.Elements).FirstOrDefault(e => e.Kind == ExternalGuiKind.Button && e.Text.Contains("Helmet", StringComparison.OrdinalIgnoreCase));
                            if (button is null)
                                guiRefused ??= "KIS helmet: the person's window has no helmet button";
                            else
                                NativeProvider!.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, button.Key));
                        });
                        Wait(0.8);
                    }
                    Do(() => kisRows.Add("helmet before: button '" + HelmetButtonText() + "', sim helmet " + Flight?.Session?.EvaHelmetOn));
                    ClickHelmet();
                    Do(() =>
                    {
                        var text = HelmetButtonText();
                        var simOn = Flight?.Session?.EvaHelmetOn;
                        kisRows.Add("helmet after Remove: button '" + text + "', sim helmet " + simOn);
                        if (simOn != false || text is null || text.Contains("Remove", StringComparison.OrdinalIgnoreCase))
                            guiRefused ??= $"KIS helmet: after the Remove Helmet click the button reads '{text}' and the person's helmet is {simOn}";
                        if (Flight?.PrimaryCrewFigure?.HelmetShown != false)
                            guiRefused ??= "KIS helmet: after the Remove Helmet click the drawn figure still has its helmet";
                        Shot("kis-helmet-off.png");
                    });
                    ClickHelmet();
                    Do(() =>
                    {
                        var text = HelmetButtonText();
                        var simOn = Flight?.Session?.EvaHelmetOn;
                        kisRows.Add("helmet after Put On: button '" + text + "', sim helmet " + simOn);
                        if (simOn != true || text is null || !text.Contains("Remove", StringComparison.OrdinalIgnoreCase))
                            guiRefused ??= $"KIS helmet: after the second click the button reads '{text}' and the person's helmet is {simOn}";
                        if (Flight?.PrimaryCrewFigure?.HelmetShown != true)
                            guiRefused ??= "KIS helmet: after the second click the drawn figure has no helmet";
                    });
                    // The part window's own "Helmet off" action beside the button (the player's two ways, one after the other, in the same flight): every change must reach the
                    // roster, the model the button reads, and the drawn figure's helmet nodes, and stay (a mod answering the sync with a toggle of its own would undo it).
                    void PartMenuHelmet(string what, bool expectOn)
                    {
                        Do(() =>
                        {
                            var session = Flight!.Session!;
                            var partId = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;
                            var refusal = session.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, partId, DemoFreePlaySession.ActionEvaHelmet);
                            kisRows.Add($"helmet {what}: part action refusal '{refusal}'");
                            if (refusal is not null)
                                guiRefused ??= $"KIS helmet ({what}): the part window's action was refused: {refusal}";
                        });
                        Wait(1.2);
                        Do(() =>
                        {
                            var text = HelmetButtonText();
                            var simOn = Flight?.Session?.EvaHelmetOn;
                            var drawn = Flight?.PrimaryCrewFigure?.HelmetShown;
                            var pieces = Flight?.PrimaryCrewFigure?.HelmetPieceCount;
                            kisRows.Add($"helmet {what}: button '{text}', sim helmet {simOn}, drawn helmet {drawn} ({pieces} pieces)");
                            if (simOn != expectOn || drawn != expectOn || text is null || text.Contains("Remove", StringComparison.OrdinalIgnoreCase) == !expectOn)
                                guiRefused ??= $"KIS helmet ({what}): expected the helmet {(expectOn ? "on" : "off")}; the sim has {simOn}, the figure draws {drawn}, the button reads '{text}'";
                            if (!expectOn)
                                Shot("kis-helmet-off-part-menu.png");
                        });
                    }
                    PartMenuHelmet("part window off", false);
                    ClickHelmet(); // the button puts it on again after the part window took it off
                    Do(() =>
                    {
                        var simOn = Flight?.Session?.EvaHelmetOn;
                        var drawn = Flight?.PrimaryCrewFigure?.HelmetShown;
                        kisRows.Add($"helmet button on after the part window: sim helmet {simOn}, drawn helmet {drawn}");
                        if (simOn != true || drawn != true)
                            guiRefused ??= $"KIS helmet: the button after the part window's action left the sim at {simOn} and the figure at {drawn}";
                    });
                    PartMenuHelmet("part window off again", false);
                    PartMenuHelmet("part window on", true);
                    TapTab();
                    Phase("3-closedAfterFirst");
                    for (var i = 0; i < 4; i++)
                    {
                        TapTab();
                        TapTab();
                    }
                    Phase("4-closedAfterRepeats");
                    TapTab();
                    Phase("5-openAfterRepeats");
                    TapTab();
                    // Plan 2210: a closed baseline at the end of the run too, so the states are compared with the baseline of their own run before and after.
                    Phase("6-closedEnd");
                    Do(() =>
                    {
                        double Ms(string n) => _perf.TryGetValue(n, out var o) && o is not null ? (double)(o.GetType().GetProperty("wallMedianMs")!.GetValue(o)!) : double.NaN;
                        var states = new[] { "3-closedAfterFirst", "4-closedAfterRepeats", "5-openAfterRepeats" };
                        // The mean of the two closed medians: a drift of the machine during the run (run 3: 16.7 ms before the open, 25 ms at the end, no node or object
                        // count moved) is cancelled to first order, where the lower of the two would make every later state look slow.
                        var b = (Ms("1-beforeOpen") + Ms("6-closedEnd")) / 2.0;
                        // The first open is not held to the bound: it draws each picture for the first time (a full mod set's busy world takes tens of ms for one).
                        var ratios = states.Select(n => Ms(n) / b).OrderBy(x => x).ToArray();
                        var deltas = states.Select(n => Ms(n) - b).OrderBy(x => x).ToArray();
                        _perf["kisFpsDelta"] = new
                        {
                            measure = "wallMedianMs of 90 frames per state; baseline = mean of 1-beforeOpen and 6-closedEnd",
                            open = Ms("2-open") - b,
                            closed = Ms("3-closedAfterFirst") - b,
                            closedRepeats = Ms("4-closedAfterRepeats") - b,
                            openRepeats = Ms("5-openAfterRepeats") - b,
                            closedEnd = Ms("6-closedEnd") - b,
                            baseline = b,
                            ratios = states.Select(n => Math.Round(Ms(n) / b, 3)).ToArray(),
                            medianRatio = Math.Round(ratios[1], 3),
                            medianDeltaMs = Math.Round(deltas[1], 2),
                            bound = new { ratio = KisFpsRatio, minDeltaMs = KisFpsMinDeltaMs },
                        };
                        var notMeasured = double.IsNaN(b) || ratios.Any(double.IsNaN);
                        if (!notMeasured && ratios[1] > KisFpsRatio && deltas[1] > KisFpsMinDeltaMs)
                            kisFpsRefusals.Add($"the states' median frame is {ratios[1]:0.00} times the closed baseline ({deltas[1]:0.0} ms more; bound {KisFpsRatio} times and {KisFpsMinDeltaMs} ms); states {string.Join(", ", states.Select(n => $"{n} {Ms(n):0.0} ms"))} against {b:0.0} ms");
                        // Plan 2218: the time figures over their targets are written to the report ("kisFpsOverTarget") and fail nothing; a run fails only
                        // when the phases were not measured at all.
                        Check(!notMeasured, "KIS fps: the fps phases were not measured (a state has no median)");
                    });
                }
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    guiInfo.Add("keys before Tab: " + NativeProvider.KisFlightShowGui(kerbal) + "; " + NativeProvider.KisFlightModes());
                    SendKeys("Tab");
                });
                Wait(0.3);
                Do(() => SendKeys());
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    var shown = NativeProvider.KisFlightShowGui(kerbal);
                    guiInfo.Add($"after Tab down and up: {shown}; KIS windows now {WindowsNow()}");
                    if (!shown.EndsWith("True", StringComparison.Ordinal))
                        guiRefused = "the backpack key did not open the kerbal's window (" + shown + ")";
                    SendKeys("G");
                });
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    var held = NativeProvider.KisFlightModes();
                    guiInfo.Add("with G held: " + held);
                    if (!held.Contains("grab mode True", StringComparison.Ordinal))
                        guiRefused = "holding the grab key did not start KIS's grab mode (" + held + ")";
                    SendKeys();
                });
                Wait(0.3);
                Do(() =>
                {
                    if (NativeProvider is null)
                        return;
                    var released = NativeProvider.KisFlightModes();
                    guiInfo.Add("with G released: " + released);
                    keyForwarder.Script = null;
                    if (guiRefused is null && !released.Contains("grab mode False", StringComparison.Ordinal))
                        guiRefused = "letting go of the grab key did not end KIS's grab mode (" + released + ")";
                });
                // Plan 2119 (slice 3): what the pointer is over. The head's camera is aimed at a part of the pad craft, the pointer is put where the head's own projection
                // places the part's centre, and KIS's view of it (Mouse.HoveredPart through the stand-in camera the head set) must name that part. The camera is turned so
                // that the centre falls on a point no KIS window covers (a pointer over a window hovers nothing, as in the game). A part can hide another's centre, so
                // up to three parts of the flight's vessels are tried (the first, the middle and the last that has a collider).
                var hoverTried = 0;
                var hoverMatched = 0;
                for (var candidate = 0; candidate < 3; candidate++)
                {
                    var which = candidate;
                    string? hoverId = null;
                    Godot.Vector3 hoverTarget = default;
                    Do(() =>
                    {
                        hoverId = null;
                        if (guiRefused is not null || NativeProvider is null || Flight?.FlightCamera is not { } cam)
                            return;
                        var withColliders = Flight.Session!.World.Vessels.Where(v => v.AssemblyParts is not null).SelectMany(v => v.AssemblyParts!)
                            .Select(p => p.PartInstanceId).Where(id => id != kerbal && NativeProvider.KisFlightPartCentre(id) is not null).ToList();
                        if (withColliders.Count == 0)
                            return;
                        hoverId = withColliders[which == 0 ? 0 : which == 1 ? withColliders.Count / 2 : withColliders.Count - 1];
                        var c = NativeProvider.KisFlightPartCentre(hoverId)!.Value;
                        // The stand-in world is the sim's with its second and third axes swapped; the scene's is the sim's through (x, z, -y): so (x, y, -z) from one to the other.
                        hoverTarget = new Godot.Vector3(c.X, c.Y, -c.Z) + GodotFrames.SceneOrigin;
                        cam.SetFreeView(cam.Up.Normalized() * 2f + GodotFrames.SceneOrigin, hoverTarget, cam.Up.Normalized());
                    });
                    Wait(0.4);
                    Do(() =>
                    {
                        // The camera looks at the centre now; turn it so the centre falls on the free point: look at the centre less what the free point is off the screen's centre.
                        if (hoverId is null || NativeProvider is null || Flight?.FlightCamera is not { } cam)
                            return;
                        var free = NativeProvider.KisFlightFreePoint();
                        var depth = (float)(hoverTarget - cam.GlobalPosition).Length();
                        var size = cam.GetViewport().GetVisibleRect().Size;
                        var offset = cam.ProjectPosition(new Godot.Vector2(free.X, free.Y), depth) - cam.ProjectPosition(size / 2, depth);
                        cam.SetFreeView(cam.Up.Normalized() * 2f + GodotFrames.SceneOrigin, hoverTarget - offset, cam.Up.Normalized());
                    });
                    Wait(0.4);
                    Do(() =>
                    {
                        if (hoverId is null || Flight?.FlightCamera is not { } cam)
                            return;
                        var at = cam.UnprojectPosition(hoverTarget);
                        // G held with the pointer on the part: KIS's grab mode, whose cursor reads the hovered part.
                        keyForwarder.Script = () => new ExternalKeyState(new[] { "G" }, at.X, at.Y, 0);
                    });
                    Wait(0.4);
                    Do(() =>
                    {
                        if (hoverId is null || NativeProvider is null || Flight?.FlightCamera is not { } cam)
                            return;
                        var head = cam.UnprojectPosition(hoverTarget);
                        var standIn = NativeProvider.KisFlightScreenPointOf(hoverId);
                        var hover = NativeProvider.KisFlightHover();
                        var diff = standIn is { } s ? Math.Max(Math.Abs(s.X - head.X), Math.Abs(s.Y - head.Y)) : float.NaN;
                        hoverTried++;
                        var hit = hover.EndsWith("(" + hoverId + ")", StringComparison.Ordinal);
                        if (hit && diff < 3f)
                            hoverMatched++;
                        var tips = string.Join(" | ", NativeProvider.GuiWindows().SelectMany(w => w.Elements).Where(e => e.Text.Contains("rab", StringComparison.OrdinalIgnoreCase)).Select(e => e.Text.Trim()));
                        guiInfo.Add($"hover {which} with G held: {NativeProvider.KisFlightModes().Split(']').Last().Trim()}; texts naming grab: [{tips}]");
                        guiInfo.Add($"hover {which}: part {hoverId}, head sees its centre at {head.X:0.0},{head.Y:0.0}, the stand-in camera at {(standIn is { } p ? $"{p.X:0.0},{p.Y:0.0}" : "none")} (off by {diff:0.00} px); KIS's hovered part: {hover}");
                    });
                }
                Do(() =>
                {
                    keyForwarder.Script = null;
                    if (guiRefused is null && Flight?.ExternalInput.LastCamera is null)
                        guiRefused = "the head sent no camera to the mod";
                    else if (guiRefused is null && hoverMatched == 0)
                        guiRefused = $"KIS's hovered part never matched the part the camera was aimed at (tried {hoverTried})";
                    guiInfo.Add($"hover: {hoverMatched} of {hoverTried} matched; camera sent {Flight?.ExternalInput.LastCamera}");
                    Flight?.FlightCamera?.ClearFreeView();
                });
                // Plan 1962: the wrench is dragged from the container's slot 0 into the kerbal's inventory: a left press on the slot (KIS's pick-up), then a
                // left release over an empty slot of the kerbal's window (KIS's GuiHandleEmptySlot puts the item in hand into that inventory).
                Do(() =>
                {
                    var c = ContainerIdNow();
                    if (NativeProvider is null || string.IsNullOrEmpty(c) || kerbal is null)
                    {
                        guiRefused ??= "no flight KIS container or no kerbal in the sweep";
                        return;
                    }
                    NativeProvider.KisFlightOpenWindow(c);
                    guiInfo.Add($"container {c} after open: {NativeProvider.KisFlightShowGui(c)}; kerbal {kerbal}: {NativeProvider.KisFlightShowGui(kerbal)}; KIS windows now {WindowsNow()}");
                    guiInfo.AddRange(NativeProvider.KisFlightReachLines(c));
                });
                Wait(0.5);
                Do(() =>
                {
                    if (guiRefused is not null)
                        return;
                    containerSlots.AddRange(SlotsOf(ContainerIdNow()));
                    guiInfo.Add($"container window: {containerSlots.Count} slot candidates; windows {WindowsNow()}");
                    guiInfo.AddRange(NativeProvider!.KisFlightReachLines(ContainerIdNow()));
                    if (containerSlots.Count == 0)
                        guiRefused = "no slot of the container's inventory window drawn";
                });
                // Plan 2246: the container's window drawn with the person outside (the picture the plan asks for).
                Do(() =>
                {
                    if (guiRefused is null)
                        Shot("kis-container-window-eva.png");
                });
                // Owner playtest: a press and drag on a filled slot moved the whole window and a plain click did nothing, because the head started the window drag on
                // any press that hit no keyed control and never sent the mouse to the mod. Here the mouse is pushed into the viewport (the routing a player's mouse takes):
                // a press on slot 0, a move, the window must not have moved and KIS must have the item in hand; then the release over the same slot puts it back.
                (double X, double Y, double W, double H)? slotWindowBefore = null;
                Do(() =>
                {
                    if (guiRefused is not null || containerSlots.Count == 0 || NativeProvider is null)
                        return;
                    var s = containerSlots[0];
                    var layer = Flight?.FlightHud?.ExternalGui;
                    var win = NativeProvider.GuiWindows().FirstOrDefault(w => w.Owner == guiOwner && w.Id == s.Window);
                    if (layer is null || win is null)
                    {
                        guiRefused = "no head layer or no container window for the real-input slot press";
                        return;
                    }
                    slotWindowBefore = (win.X, win.Y, win.Width, win.Height);
                    var at = new Godot.Vector2((float)(win.X + s.X), (float)(win.Y + s.Y));
                    var viewport = layer.GetViewport();
                    viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
                    var to = at + new Godot.Vector2(40f, 30f);
                    viewport.PushInput(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = new Godot.Vector2(40f, 30f), ButtonMask = MouseButtonMask.Left });
                });
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || containerSlots.Count == 0 || NativeProvider is null || slotWindowBefore is not { } before)
                        return;
                    var s = containerSlots[0];
                    var win = NativeProvider.GuiWindows().FirstOrDefault(w => w.Owner == guiOwner && w.Id == s.Window);
                    var moved = win is null || Math.Abs(win.X - before.X) > 0.5 || Math.Abs(win.Y - before.Y) > 0.5;
                    var hand = NativeProvider.KisFlightInHand();
                    guiInfo.Add($"real-input press and drag on slot 0: window {(moved ? "MOVED" : "stayed")} ({before.X:0},{before.Y:0} to {win?.X:0},{win?.Y:0}); {hand}");
                    if (moved)
                        guiRefused = "a press and drag on a filled KIS slot moved the window (the press went to the window drag, not the slot)";
                    else if (!hand.Contains("item in hand " + kisItem, StringComparison.Ordinal))
                        guiRefused = "a press on a filled KIS slot through the head's input did not pick the item up (" + hand + ")";
                    // The release over the slot (a mouse up reaches KIS as the drop back into it); then the hand is cleared for the steps that follow.
                    var layer = Flight?.FlightHud?.ExternalGui;
                    if (layer is not null && win is not null)
                    {
                        var at = new Godot.Vector2((float)(win.X + s.X), (float)(win.Y + s.Y));
                        layer.GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
                    }
                });
                Wait(0.3);
                Do(() =>
                {
                    if (NativeProvider is null)
                        return;
                    guiInfo.Add("after the real release: " + NativeProvider.KisFlightInHand());
                    NativeProvider.KisFlightClearHand();
                });
                Do(() =>
                {
                    if (guiRefused is not null || containerSlots.Count == 0)
                        return;
                    var s = containerSlots[0];
                    // A left button down (Mouse 0), queued for the window's next pass; KIS's GuiHandleUsedSlot picks the item up.
                    NativeProvider!.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", s.X, s.Y, "", s.Window, guiOwner, 0));
                });
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    guiInfo.Add("after the press on container slot 0: " + NativeProvider.KisFlightInHand());
                    if (!NativeProvider.KisFlightInHand().Contains("item in hand " + kisItem, StringComparison.Ordinal))
                        guiRefused = "the press on container slot 0 did not pick up the " + kisItem + " (" + NativeProvider.KisFlightInHand() + ")";
                });
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    NativeProvider.KisFlightOpenWindow(kerbal);
                });
                Wait(0.5);
                Do(() =>
                {
                    if (guiRefused is not null)
                        return;
                    kerbalSlots.AddRange(SlotsOf(kerbal!));
                    guiInfo.Add($"kerbal window: {kerbalSlots.Count} slot candidates; module id {NativeProvider!.KisFlightInventoryWindowId(kerbal!)}; windows {WindowsNow()}");
                    guiInfo.Add("kerbal window elements: " + string.Join(" ; ", NativeProvider.GuiWindows().Where(w => w.Owner == guiOwner && w.Id == NativeProvider.KisFlightInventoryWindowId(kerbal!))
                        .SelectMany(w => w.Elements.Take(60).Select(e => $"{e.Kind}({e.Width:0}x{e.Height:0})@{e.X:0},{e.Y:0}{(e.Text == "" ? "" : " '" + e.Text + "'")}"))));
                    if (kerbalSlots.Count == 0)
                        guiRefused = "no KIS inventory window drawn for the kerbal (the window step); windows " + WindowsNow();
                });
                Do(() =>
                {
                    if (guiRefused is not null || kerbalSlots.Count == 0)
                        return;
                    var s = kerbalSlots[0];
                    // A left button up over the kerbal's first slot (the release of the drag).
                    NativeProvider!.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", s.X, s.Y, "up", s.Window, guiOwner, 0));
                });
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    var inKerbal = NativeProvider.KisFlightItems(kerbal);
                    guiInfo.Add("kerbal item flags: " + string.Join(" ; ", NativeProvider.KisFlightItemFlags(kerbal)));
                    // KIS's hand statics are cleared, as its own release path does (the stand-in sends no mouse-up to Update).
                    NativeProvider.KisFlightClearHand();
                    guiInfo.Add($"release over kerbal slot 0: kerbal items [{string.Join(", ", inKerbal)}], container items [{string.Join(", ", NativeProvider.KisFlightItems(ContainerIdNow()))}], {NativeProvider.KisFlightInHand()}");
                    if (!inKerbal.Any(l => l.EndsWith("=" + kisItem, StringComparison.Ordinal)))
                        guiRefused = "the release over the kerbal's slot did not put the wrench into the kerbal's inventory";
                    // The wrench in the backpack is part of the person's mass (read a step after: the flight takes it at the start of its next).
                    personMassLoaded = Flight?.Session?.PrimaryInventory?.TotalMassKg ?? double.NaN;
                    guiInfo.Add($"the person's mass with the wrench in the backpack {MassUnits.FormatKg(personMassLoaded)}, without {MassUnits.FormatKg(personMassBare)}");
                    if (guiRefused is null && !(personMassLoaded > personMassBare + 1e-6))
                        guiRefused = $"the wrench in the backpack did not add to the person's mass ({MassUnits.FormatKg(personMassBare)} before, {MassUnits.FormatKg(personMassLoaded)} after)";
                });
                // Plan 2202: the picture of the person's window with the wrench in its first slot (the window the release put it in, in front of the container's).
                // The container's window is closed first (its own Close button; its items stay in it): it lies over the person's window in the picture otherwise.
                Wait(0.5);
                Do(() =>
                {
                    var containerWindow = NativeProvider?.GuiWindows().FirstOrDefault(w => !w.Screen && w.Owner.StartsWith("KIS.", StringComparison.Ordinal) && w.Title.Contains("Container", StringComparison.Ordinal));
                    var close = containerWindow?.Elements.FirstOrDefault(e => e.Kind == ExternalGuiKind.Button && e.Text == "Close");
                    if (close is not null)
                        NativeProvider!.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, close.Key));
                });
                Wait(0.5);
                Do(() => Shot("kis-wrench-in-backpack.png"));
                // Plan 2119 (slice 6): the player's other keys of the backpack, through the head's forwarder like the Tab and G above. The right-hand key with nothing in the
                // hand: KIS says so on the screen. The key of slot 1, a tap, with the item in slot 0 of the backpack: KIS runs the item's shortcut action.
                var messagesBefore = 0;
                var slotTimesBefore = "";
                var slotTimesDown = "";
                // The drag's release reached KIS's pick-up as a release in the world as well as over the slot (the harness's mouse events are not the head's world buttons,
                // which a press over a window never is), and KIS's pointer is up for the item that went into the slot: Escape puts it away, as a player would, for the slot
                // keys are not read while the pointer is up (KIS's key handler skips them).
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    SendKeys("Escape");
                });
                Wait(0.3);
                Do(() => SendKeys());
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    var modes = NativeProvider.KisFlightModes();
                    guiInfo.Add("after Escape: " + modes.Split(']').First() + "]");
                    messagesBefore = NativeProvider.KisFlightScreenMessageCount();
                    SendKeys("X");
                });
                Wait(0.3);
                Do(() => SendKeys());
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    var said = NativeProvider.KisFlightScreenMessagesFrom(messagesBefore);
                    guiInfo.Add("the right-hand key with nothing in the hand: messages [" + string.Join(" | ", said) + "]");
                    if (!said.Any(m => m.Contains("equip", StringComparison.OrdinalIgnoreCase)))
                        guiRefused = "the right-hand key did not reach KIS's hand handler (no message about the equipped item)";
                    slotTimesBefore = NativeProvider.KisFlightSlotKeyTimes();
                    SendKeys("Digit1");
                });
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    // KIS's slot handler has taken the press (it notes the time of the press while the key is down), and the key goes up now: the tap's action runs.
                    slotTimesDown = NativeProvider.KisFlightSlotKeyTimes();
                    guiInfo.Add($"KIS's keys: {NativeProvider.KisFlightKeyNames(kerbal)}; the held keys sent: {string.Join("+", keyForwarder.Last?.KeysDown ?? Array.Empty<string>())}; {NativeProvider.KisFlightModes()}");
                    SendKeys();
                });
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    var after = NativeProvider.KisFlightSlotKeyTimes();
                    guiInfo.Add($"the slot-1 key tapped: KIS's slot handlers' times of the press were [{slotTimesBefore}], [{slotTimesDown}] with the key down, [{after}] after the release; messages since the hand key ["
                        + string.Join(" | ", NativeProvider.KisFlightScreenMessagesFrom(messagesBefore)) + "]; " + string.Join(" ; ", NativeProvider.KisFlightItemFlags(kerbal)));
                    // Down: a time moved from what it was.
                    if (slotTimesDown == slotTimesBefore)
                        guiRefused = $"the key of slot 1 did not reach KIS's slot handler (times of the press [{slotTimesBefore}], with the key down [{slotTimesDown}])";
                    keyForwarder.Script = null;
                    if (guiRefused is null && !NativeProvider.KisFlightItemFlags(kerbal).Any(l => l.StartsWith("slot 0 ", StringComparison.Ordinal) && l.Contains("equipped True", StringComparison.Ordinal)))
                        guiRefused = "the tap of the slot-1 key did not equip the item in slot 0 (" + string.Join(" ; ", NativeProvider.KisFlightItemFlags(kerbal)) + "; exceptions in the mod log)";
                });
                // Plan 2119 (slice 7): the equipped item is drawn on the person where the figure's hand is. The head reports the figure's bones every frame, the provider
                // writes them to its stand-in kerbal's bones, KIS keeps the item on the bone its alias names, and the head draws the item's model at that pose: the drawn
                // item must lie within 0.15 m of one of the figure's bones (the hand, the elbow or the pack, by the item).
                Wait(0.6);
                Do(() =>
                {
                    if (guiRefused is not null || Flight is null || NativeProvider is null)
                        return;
                    var figure = Flight.PrimaryCrewFigure;
                    var bones = Flight.ExternalInput.LastBones;
                    var drawn = Flight.ExternalObjects?.Nodes.Where(n => n.Id.StartsWith("kis-equip-", StringComparison.Ordinal)).ToList() ?? new();
                    var provided = NativeProvider.WorldObjects().Where(o => o.Id.StartsWith("kis-equip-", StringComparison.Ordinal)).ToList();
                    guiInfo.Add($"equipped: the provider lists {provided.Count} object(s) ({string.Join(", ", provided.Select(o => o.PartName + (o.Tinted ? " tinted" : " untinted")))}); the head reports {bones.Count} bone pose(s) of a "
                        + (figure is null ? "project stand-in figure (no bones)" : "figure of " + figure.NodeCount + " nodes") + $"; the head draws {drawn.Count} equipped object(s)");
                    if (provided.Count != 1 || provided[0].PartName != kisItem || provided[0].Tinted)
                        guiRefused = "the provider does not list the equipped " + kisItem + " as one untinted object";
                    else if (drawn.Count != 1 || CountMeshes(drawn[0].Node) == 0)
                        guiRefused = "the head does not draw the equipped " + kisItem + " (" + drawn.Count + " object(s))";
                    else if (figure is null || bones.Count == 0)
                        guiRefused = "the head has no figure with bones to report (the person is drawn by the project's stand-in figure)";
                    else
                    {
                        var at = drawn[0].Node.GlobalPosition;
                        var all = Flight.ExternalInput.LastBones.Select(b => (b.Name, D: figure.NodeNamed(b.Name) is { } node ? (node.GlobalPosition - at).Length() : float.MaxValue)).OrderBy(x => x.D).ToList();
                        if (NativeProvider.KisFlightBone("bn_r_mid_a01") is { } standIn && figure.NodeNamed("bn_r_mid_a01") is { } palm)
                        {
                            var sceneOfStandIn = ExternalWorldObjectNodes.SceneTransform(standIn.World, (0, 0, 0, 1)).Origin;
                            var reported = Flight.ExternalInput.LastBones.First(b => b.Name == "bn_r_mid_a01");
                            var holderNode = figure.GetParent() as Godot.Node3D;
                            var standInPart = ExternalWorldObjectNodes.SceneTransform(standIn.PartAt, (0, 0, 0, 1)).Origin;
                            guiInfo.Add($"person's part: stand-in at {standIn.PartAt.X:0.000},{standIn.PartAt.Y:0.000},{standIn.PartAt.Z:0.000} (sim axes, from the vessel), drawn at {standInPart.X:0.000},{standInPart.Y:0.000},{standInPart.Z:0.000}; the head's holder at {holderNode?.GlobalPosition.X:0.000},{holderNode?.GlobalPosition.Y:0.000},{holderNode?.GlobalPosition.Z:0.000}; scene origin {GodotFrames.SceneOrigin.X:0.000},{GodotFrames.SceneOrigin.Y:0.000},{GodotFrames.SceneOrigin.Z:0.000}");
                            if (holderNode is not null)
                            {
                                var sBasis = ExternalWorldObjectNodes.SceneTransform((0, 0, 0), standIn.PartTurn).Basis * GodotFrames.ModelBasis; // model axes to the scene, as the stand-in's turn gives
                                var hBasis = holderNode.GlobalTransform.Basis * GodotFrames.ModelBasis; // model axes to the scene, as the head's holder gives
                                string Axes(Godot.Basis b) => $"x {b.X.X:0.00},{b.X.Y:0.00},{b.X.Z:0.00} y {b.Y.X:0.00},{b.Y.Y:0.00},{b.Y.Z:0.00} z {b.Z.X:0.00},{b.Z.Y:0.00},{b.Z.Z:0.00}";
                                guiInfo.Add("model axes in the scene (columns): stand-in " + Axes(sBasis) + " | head " + Axes(hBasis));
                            }
                            guiInfo.Add($"right palm: figure {palm.GlobalPosition.X:0.000},{palm.GlobalPosition.Y:0.000},{palm.GlobalPosition.Z:0.000}; stand-in bone drawn at {sceneOfStandIn.X:0.000},{sceneOfStandIn.Y:0.000},{sceneOfStandIn.Z:0.000} ({(palm.GlobalPosition - sceneOfStandIn).Length():0.000} m apart); "
                                + $"reported local {reported.Position.X:0.000},{reported.Position.Y:0.000},{reported.Position.Z:0.000}, stand-in local {standIn.Local.X:0.000},{standIn.Local.Y:0.000},{standIn.Local.Z:0.000}; stand-in part turn {standIn.PartTurn.X:0.000},{standIn.PartTurn.Y:0.000},{standIn.PartTurn.Z:0.000},{standIn.PartTurn.W:0.000}");
                        }
                        // The wrench is held in the right palm (KIS's alias): that bone is the one it must be at.
                        var near = kisItem == "KIS_wrench" ? all.First(x => x.Name == "bn_r_mid_a01") : all[0];
                        guiInfo.Add($"the drawn {kisItem} is {near.D:0.000} m from the figure's {near.Name} (item at {at.X:0.00},{at.Y:0.00},{at.Z:0.00}); distances to the bones: {string.Join(", ", all.Select(x => x.Name + " " + x.D.ToString("0.000")))}; equipped drawn objects have {CountMeshes(drawn[0].Node)} meshes");
                        if (near.D > 0.15f)
                            guiRefused = $"the equipped {kisItem} is drawn {near.D:0.000} m from the nearest bone of the figure ({near.Name}), over 0.15 m";
                        Shot("equipped.png");
                    }
                });
                // A second tap of the slot key puts it away (KIS's own toggle): nothing is drawn for it any more, and the flow below picks it up from the slot as before.
                Do(() =>
                {
                    if (guiRefused is null)
                        SendKeys("Digit1");
                });
                Wait(0.3);
                Do(() => SendKeys());
                Wait(0.5);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    var drawnNow = Flight?.ExternalObjects?.Nodes.Count(n => n.Id.StartsWith("kis-equip-", StringComparison.Ordinal)) ?? 0;
                    guiInfo.Add("second tap: " + string.Join(" ; ", NativeProvider.KisFlightItemFlags(kerbal)) + $"; the head draws {drawnNow} equipped object(s)");
                    if (NativeProvider.KisFlightItemFlags(kerbal).Any(l => l.Contains("equipped True", StringComparison.Ordinal)) || drawnNow != 0)
                        guiRefused = "the second tap of the slot key did not put the item away";
                    keyForwarder.Script = null;
                });
                // Plan 1967: the wrench is picked up from the kerbal's slot 0 by a left press (KIS's pick-up), and released in the world, over a point no window
                // covers: KIS's pick-up takes that release (its Update reads the mouse button, which the Input reports) and starts its placement pointer. Plan 2119
                // (slice 4): the pointer is then aimed with the head's own camera and the item is put down by a left press; no KIS call is made from here, and
                // the sim's vessel for the item is made by the flight from what KIS did (the world-change channel).
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null || kerbal is null)
                        return;
                    kerbalSlots.Clear();
                    kerbalSlots.AddRange(SlotsOf(kerbal));
                    if (kerbalSlots.Count == 0)
                        guiRefused = "no slot of the kerbal's window drawn for the pick-up";
                });
                Do(() =>
                {
                    if (guiRefused is not null)
                        return;
                    var s = kerbalSlots[0];
                    NativeProvider!.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", s.X, s.Y, "", s.Window, guiOwner, 0));
                });
                Wait(0.3);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    guiInfo.Add("after the press on kerbal slot 0: " + NativeProvider.KisFlightInHand());
                    if (!NativeProvider.KisFlightInHand().Contains("item in hand " + kisItem, StringComparison.Ordinal))
                        guiRefused = "the press on kerbal slot 0 did not pick up the " + kisItem + " (" + NativeProvider.KisFlightInHand() + ")";
                });
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    var at = NativeProvider.KisFlightFreePoint();
                    // Plan 2119 (slice 5): the person comes out of the craft 8 m from the container (walking there is the player's path); the attach check lets them reach it from
                    // here: the pointer's reach is the pick-up's maxDistance, read when the pointer starts (at this release).
                    if (attachCheck && kerbal is not null)
                        guiInfo.Add($"the person's reach (KIS's maxDistance) was {NativeProvider.KisFlightSetPickupReach(kerbal, 15f)?.ToString("0.0") ?? "?"} m, set to 15 m: the person stands 8 m from the container");
                    guiInfo.Add($"world release at {at.X:0},{at.Y:0} (screen pixels, top left; no window covers it)");
                    NativeProvider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", at.X, at.Y, "up", -1, "", 0));
                });
                // The release reaches the Update of the next tick. KIS does not drop an item on that release: it starts the placement pointer (the person must be
                // in reach of themselves: the person's collider, plan 2119 slice 4), and the item is put down by a second click where the pointer's ray meets the
                // ground (plan 1970, KISAddonPickup.Drop starts KISAddonPointer).
                Wait(0.5);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    var modes = NativeProvider.KisFlightModes();
                    guiInfo.Add($"after the release: {NativeProvider.KisFlightInHand()}; {modes}");
                    if (!modes.Contains("KISAddonPointer.isRunning True", StringComparison.Ordinal))
                        guiRefused = "the release in the world did not start KIS's placement pointer (" + modes + ")";
                });
                // Plan 2119 (slice 5): with the attach check the attach key is held (KIS's attach mode for the item in hand) and the click is on the craft's container.
                if (attachCheck)
                {
                    // The person comes out of the craft 8 m from the container (walking there is the player's path); the check lets them reach it from here (the pointer's reach is the
                    // pick-up's maxDistance, set to 15 m right after the kerbal was found).
                    Do(() =>
                    {
                        heldKeys = new[] { "H" };
                        if (kerbal is not null)
                            NativeProvider?.KisFlightSetPickupReach(kerbal, 15f);
                    });
                }
                AimCameraAt(() => attachCheck
                    ? (NativeProvider?.KisFlightPartCentre(ContainerIdNow()) is { } cc ? ToScene(cc) : null)
                    : NativeProvider?.KisFlightGroundPointNear(kerbal ?? "", 1.2f) is { } g ? ToScene(g) : null);
                if (attachCheck)
                    Do(() =>
                    {
                        if (guiRefused is null && NativeProvider is not null)
                            guiInfo.Add("attach: pointer on the container, H held: " + NativeProvider.KisFlightPointer());
                        // Plan 2119 (slice 5): the head draws the part in hand where the pointer puts it, tinted by KIS's colour; it must be there (near the container it points at).
                        if (guiRefused is not null || Flight is null)
                            return;
                        var drawn = Flight.ExternalObjects?.Nodes.ToList() ?? new();
                        var centre = NativeProvider?.KisFlightPartCentre(ContainerIdNow());
                        guiInfo.Add("preview objects drawn: " + string.Join(" ; ", drawn.Select(n => $"{n.Part} at {n.Node.GlobalPosition.X:0.00},{n.Node.GlobalPosition.Y:0.00},{n.Node.GlobalPosition.Z:0.00} tint {n.Tint.R:0.00},{n.Tint.G:0.00},{n.Tint.B:0.00},{n.Tint.A:0.00} meshes {CountMeshes(n.Node)}"))
                            + "; container centre " + (centre is { } cc2 ? $"{ToScene(cc2).X:0.00},{ToScene(cc2).Y:0.00},{ToScene(cc2).Z:0.00}" : "?"));
                        if (drawn.Count != 1 || drawn[0].Part != kisItem)
                            guiRefused = "the head draws " + drawn.Count + " preview object(s) for the part in hand, expected one " + kisItem;
                        else if (centre is { } cc3 && (drawn[0].Node.GlobalPosition - ToScene(cc3)).Length() > 2.0)
                            guiRefused = "the preview is not near the container the pointer is on";
                        else if (CountMeshes(drawn[0].Node) == 0)
                            guiRefused = "the preview has no mesh";
                        if (Flight.FlightHud is { } hudPreview)
                            hudPreview.Visible = false;
                    });
                if (attachCheck)
                {
                    Wait(0.6);
                    Do(() =>
                    {
                        Shot("attach-preview.png");
                        if (Flight?.FlightHud is { } hudBack)
                            hudBack.Visible = true;
                    });
                }
                ClickAt(attachCheck ? "attach click" : "placing click");
                if (attachCheck)
                    Wait(1.5); // KIS couples the part it made a few physics frames after the click (it waits for the part to start)
                Do(() =>
                {
                    if (!attachCheck || guiRefused is not null || NativeProvider is null || kerbal is null || Flight?.Session is not { } s)
                        return;
                    var containerId = ContainerIdNow();
                    var craft = s.World.Vessels.Cast<Periapsis.Sim.World.WorldVessel?>().FirstOrDefault(v => v!.Value.AssemblyParts?.Any(p => p.PartInstanceId == containerId) == true);
                    CraftAssemblyPart? bomb = craft?.AssemblyParts?.Any(p => p.PartName == kisItem) == true ? craft.Value.AssemblyParts!.First(p => p.PartName == kisItem) : null;
                    guiInfo.Add($"after the attach click: kerbal items [{string.Join(", ", NativeProvider.KisFlightItems(kerbal))}], last attach {NativeProvider.KisFlightLastAttach()}; {NativeProvider.KisFlightPointer()}");
                    guiInfo.Add($"the craft's parts: [{string.Join(", ", craft?.AssemblyParts?.Select(p => p.PartName + "<" + p.ParentInstanceId + ">") ?? Array.Empty<string>())}]");
                    if (bomb is not { } added)
                    {
                        guiRefused = "the attach click did not join " + kisItem + " to the craft in the sim";
                        return;
                    }
                    attachedId = added.PartInstanceId;
                    strandedId = attachedId;
                    guiItemName = kisItem;
                    var standInParent = NativeProvider.KisFlightParentOf(attachedId);
                    var drift = NativeProvider.KisFlightAttachDrift(attachedId);
                    var surface = added.AttachLinks?.Any(l => l.IsSurface && l.OtherInstanceId == containerId) == true;
                    guiInfo.Add($"the item is part {attachedId} of the craft: sim parent {added.ParentInstanceId}, surface link {surface}; the stand-in's parent {standInParent ?? "none"}; "
                        + (drift is { } d ? $"the part is {d.Metres:0.0000} m and {d.Degrees:0.00} degrees from where KIS put it" : "no pose reading"));
                    var personMassAfter = s.PrimaryInventory?.TotalMassKg ?? double.NaN;
                    if (added.ParentInstanceId != containerId || !surface)
                        guiRefused = "the item joined the craft but not to the container's surface (" + added.ParentInstanceId + ")";
                    else if (standInParent != containerId)
                        guiRefused = "the stand-in's parent of the item is " + (standInParent ?? "none") + ", the sim's is " + containerId;
                    else if (drift is not { } dd || dd.Metres > 0.02 || dd.Degrees > 1.0)
                        guiRefused = "the sim's pose of the attached part is not where KIS put it";
                    else if (Math.Abs(personMassAfter - personMassBare) > 1e-6)
                        guiRefused = $"the person's mass did not return to {MassUnits.FormatKg(personMassBare)} after the item left the backpack ({MassUnits.FormatKg(personMassAfter)})";
                    else if (NativeProvider.KisFlightItems(kerbal).Any(l => l.EndsWith("=" + kisItem, StringComparison.Ordinal)))
                        guiRefused = "the item is in the kerbal's inventory and on the craft";
                });
                Do(() =>
                {
                    if (attachCheck || guiRefused is not null || NativeProvider is null || kerbal is null || Flight?.Session is not { } s)
                        return;
                    guiInfo.Add($"after the placing click: kerbal items [{string.Join(", ", NativeProvider.KisFlightItems(kerbal))}], {NativeProvider.KisFlightInHand()}; {NativeProvider.KisFlightModes()}");
                    strandedId = s.World.Vessels.SelectMany(v => v.AssemblyParts ?? Array.Empty<CraftAssemblyPart>())
                        .Select(p => p.PartInstanceId).FirstOrDefault(id => id.StartsWith("KIS_wrench_dropped_", StringComparison.Ordinal));
                    guiItemName = strandedId is null ? null : "KIS_wrench";
                    guiInfo.Add($"sim vessels now {s.World.Vessels.Count}; the item's vessel: {(strandedId is null ? "none" : strandedId)}");
                    // The wrench left the backpack: the person weighs what they did.
                    var personMassAfter = s.PrimaryInventory?.TotalMassKg ?? double.NaN;
                    guiInfo.Add($"the person's mass after the drop {MassUnits.FormatKg(personMassAfter)}");
                    if (guiRefused is null && Math.Abs(personMassAfter - personMassBare) > 1e-6)
                        guiRefused = $"the person's mass did not return to {MassUnits.FormatKg(personMassBare)} after the wrench left the backpack ({MassUnits.FormatKg(personMassAfter)})";
                    if (strandedId is null)
                        guiRefused = "the placing click made no vessel of the dropped wrench in the sim";
                    else if (NativeProvider.KisFlightItems(kerbal).Any(l => l.EndsWith("=KIS_wrench", StringComparison.Ordinal)))
                        guiRefused = "the wrench is in the kerbal's inventory and in the world";
                });
                // Plan 2119 (slice 4): grab, carry, put down. The wrench lies where it fell. With the grab key held and the pointer on it, a left press grabs it
                // (KIS's pick-up: the part is in hand), the release starts the placement pointer for it, and a left press on the ground at the other side of the person
                // puts it down there: KIS moves the item's vessel (PlaceVessel), the flight carries the move into the sim, and the item falls and rests there.
                (double Lat, double Lon, double Above, double Speed)? ReadItem()
                {
                    var s = Flight?.Session;
                    if (s is null || strandedId is null)
                        return null;
                    var i = s.VesselIndexOfPart(strandedId);
                    return i >= 0 && s.VesselAboveGround(i) is { } r ? (r.LatitudeDegrees, r.LongitudeDegrees, r.AboveGroundMetres, r.SpeedMetresPerSecond) : null;
                }
                (double Lat, double Lon, double Above, double Speed)? firstRest = null;
                Wait(5.0);
                Do(() =>
                {
                    if (guiRefused is not null)
                        return;
                    firstRest = ReadItem();
                    guiInfo.Add(firstRest is { } f ? $"item at rest after the first drop: lat {f.Lat:0.000000} lon {f.Lon:0.000000}, above ground {f.Above:0.000} m, speed {f.Speed:0.000} m/s" : "item not found after the first drop");
                    if (firstRest is null)
                        guiRefused = "the dropped wrench is not in the sim after 5 s";
                });
                AimCameraAt(() => strandedId is not null && NativeProvider?.KisFlightPartCentre(strandedId) is { } c ? ToScene(c) : null);
                Do(() =>
                {
                    if (!aimOk || guiRefused is not null || NativeProvider is null)
                        return;
                    heldKeys = new[] { "G" };
                    var p = aimPixel;
                    keyForwarder.Script = () => new ExternalKeyState(heldKeys, p.X, p.Y, 0);
                });
                Wait(0.5);
                Do(() =>
                {
                    if (!aimOk || guiRefused is not null || NativeProvider is null)
                        return;
                    var hover = NativeProvider.KisFlightHover();
                    var modes = NativeProvider.KisFlightModes();
                    guiInfo.Add($"grab: pointer on the wrench, G held: KIS's hovered part {hover}; {modes.Split(']').Last().Trim()}");
                    if (strandedId is null || !hover.EndsWith("(" + strandedId + ")", StringComparison.Ordinal))
                        guiRefused = "KIS's hovered part is not the dropped wrench (" + hover + ")";
                    else if (!modes.Contains("grab mode True", StringComparison.Ordinal))
                        guiRefused = "grab mode is not on with the grab key held (" + modes + ")";
                });
                Do(() =>
                {
                    if (!aimOk || guiRefused is not null)
                        return;
                    var p = aimPixel;
                    keyForwarder.Script = () => new ExternalKeyState(heldKeys, p.X, p.Y, 1);
                });
                Wait(0.4);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    var hand = NativeProvider.KisFlightInHand();
                    guiInfo.Add($"grab: left button down on the wrench: {hand}");
                    if (!hand.Contains("part in hand set", StringComparison.Ordinal))
                        guiRefused = "the press on the hovered wrench did not grab it (" + hand + "; " + NativeProvider.KisFlightModes() + ")";
                    var p = aimPixel;
                    keyForwarder.Script = () => new ExternalKeyState(heldKeys, p.X, p.Y, 0);
                });
                Wait(0.6);
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    var modes = NativeProvider.KisFlightModes();
                    guiInfo.Add($"carry: left button released, {NativeProvider.KisFlightInHand()}; {modes}");
                    if (!modes.Contains("KISAddonPointer.isRunning True", StringComparison.Ordinal))
                        guiRefused = "the release of the grabbed wrench did not start KIS's placement pointer (" + modes + ")";
                    heldKeys = Array.Empty<string>();
                });
                AimCameraAt(() => NativeProvider?.KisFlightGroundPointNear(kerbal ?? "", -1.2f) is { } g ? ToScene(g) : null);
                ClickAt("grab placing click");
                Do(() =>
                {
                    if (guiRefused is not null || NativeProvider is null)
                        return;
                    guiInfo.Add($"after the grab placing click: {NativeProvider.KisFlightInHand()}; {NativeProvider.KisFlightModes().Split(']').Last().Trim()}");
                    if (attachCheck)
                    {
                        // Plan 2119 (slice 5): the item was grabbed off the craft: it is a vessel of its own, the container's craft no longer holds it.
                        if (Flight?.Session is not { } session || strandedId is null)
                            return;
                        var vesselIndex = session.VesselIndexOfPart(strandedId);
                        Periapsis.Sim.World.WorldVessel? holder = vesselIndex < 0 ? null : session.World.Vessels[vesselIndex];
                        var containerId = ContainerIdNow();
                        var craft = session.World.Vessels.Cast<Periapsis.Sim.World.WorldVessel?>().FirstOrDefault(v => v!.Value.AssemblyParts?.Any(p => p.PartInstanceId == containerId) == true);
                        guiInfo.Add($"after the grab: the item's vessel has {holder?.AssemblyParts?.Count.ToString() ?? "no"} part(s); the craft has [{string.Join(", ", craft?.AssemblyParts?.Select(p => p.PartName) ?? Array.Empty<string>())}]; the stand-in's parent of the item {NativeProvider.KisFlightParentOf(strandedId) ?? "none"}");
                        if (holder?.AssemblyParts is not { Count: 1 })
                            guiRefused = "the grabbed item is not a vessel of one part";
                        else if (craft?.AssemblyParts?.Any(p => p.PartInstanceId == strandedId) == true)
                            guiRefused = "the grabbed item is still a part of the craft";
                        else if (NativeProvider.KisFlightParentOf(strandedId) is not null)
                            guiRefused = "the stand-in still has the grabbed item on a parent";
                        else
                        {
                            // Put down on the ground at the click: the item's vessel is away from the craft (the click aims 1.2 m beside the person, who stands 8.5 m from the container).
                            var craftIndex = session.VesselIndexOfPart(containerId);
                            var itemAt = ReadItem();
                            var craftAt = craftIndex < 0 ? null : session.VesselAboveGround(craftIndex);
                            if (itemAt is not { } ia || craftAt is not { } ca)
                            {
                                guiRefused = "the grabbed item or the craft has no position";
                                return;
                            }
                            var awayNorth = (ia.Lat - ca.LatitudeDegrees) * Math.PI / 180.0 * 600000.0;
                            var awayEast = (ia.Lon - ca.LongitudeDegrees) * Math.PI / 180.0 * 600000.0 * Math.Cos(ia.Lat * Math.PI / 180.0);
                            var away = Math.Sqrt(awayNorth * awayNorth + awayEast * awayEast);
                            guiInfo.Add($"the grabbed item was put down {away:0.0} m from the craft, {ia.Above:0.00} m above the ground, speed {ia.Speed:0.00} m/s");
                            if (away < 3.0)
                                guiRefused = $"the grabbed item did not move away from the craft ({away:0.0} m)";
                        }
                        return;
                    }
                    var moved = ReadItem();
                    if (moved is null || firstRest is not { } first)
                    {
                        guiRefused = "the wrench is not in the sim after it was put down";
                        return;
                    }
                    // The distance between the two places, metres: degrees of latitude and longitude on the home body (radius 600 km), the longitude shrunk by the latitude.
                    var m = moved.Value;
                    var north = (m.Lat - first.Lat) * Math.PI / 180.0 * 600000.0;
                    var east = (m.Lon - first.Lon) * Math.PI / 180.0 * 600000.0 * Math.Cos(m.Lat * Math.PI / 180.0);
                    var distance = Math.Sqrt(north * north + east * east);
                    guiInfo.Add($"the wrench was put down {distance:0.00} m from where it lay (north {north:0.00}, east {east:0.00}); now above ground {m.Above:0.000} m, speed {m.Speed:0.000} m/s");
                    // Both clicks aim 1.2 m to one side and the other of the person, so the two places are about 2.4 m apart.
                    if (distance < 1.5 || distance > 3.5)
                        guiRefused = $"the wrench did not move from one side of the person to the other ({distance:0.00} m, expected about 2.4)";
                });
            }
            Do(() =>
            {
                var session = Flight?.Session;
                container = parts.FirstOrDefault(p => IsKisContainerPart(p.Part)).Id ?? "";
                if (session is null || NativeProvider is null || string.IsNullOrEmpty(container))
                {
                    drop.Add("no flight KIS container in the sweep");
                    return;
                }
                drop.Add($"sim vessels before: {session.CaptureFrame().Vessels.Count}");
                drop.Add("items before: [" + string.Join(", ", NativeProvider.KisFlightItems(container)) + "]");
                Func<string, PartDefinition?> definitionOf = name => kisItemDefs.GetValueOrDefault(name);
                // Plan 1942 (<c>-mods-kis-refuse</c>): a forced refusal first. KIS has taken one out of the stack when its part load throws, so the rollback
                // must put it back: the item count (and the quantity) read as before, and no sim probe is made.
                if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-refuse") is not null)
                {
                    var refusedDrop = NativeProvider.KisFlightDrop(container, dropSlot, definitionOf, out var refusedInfo, out var refusedName, forceRefusal: true);
                    drop.Add($"forced refusal, slot {dropSlot} ({refusedName}): {(refusedDrop is null ? "NOT refused" : "refused: " + refusedDrop)}; {refusedInfo}");
                    drop.Add("items after the refusal: [" + string.Join(", ", NativeProvider.KisFlightItems(container)) + "]");
                }
                string? refused;
                string info;
                if (viaGui)
                {
                    refused = guiRefused;
                    itemName = guiItemName;
                    info = string.Join("; ", guiInfo);
                    drop.Add("drag from the container into the kerbal's inventory, then a press on the kerbal's slot and a release in the world (-mods-kis-gui, plan 1967)");
                }
                else
                {
                    refused = NativeProvider.KisFlightDrop(container, dropSlot, definitionOf, out info, out itemName);
                }
                // Plan 1962: KIS offers Drop in an inventory's menu only for a carriable item (GuiContextMenu), and the wrench is not one, so the menu is not
                // used here (plan 1967: the world release drops it).
                drop.Add($"drop slot {dropSlot} ({itemName}): {(refused is null ? "done" : "refused: " + refused)}; {info}");
                drop.Add($"digest total after the drop: {NativeProvider.Digest.Total}");
                // Plan 2119 (slice 4): a check that fails fails the run (the hover check of slice 3 left a refusal in the report only).
                if (viaGui)
                    Check(refused is null, "the KIS drop, grab and put down: " + refused);
                // Plan 1942: the item is made in the sim where KIS put it (the dropped part's offset from its container, in the stand-in world's axes, taken
                // as the sim's Godot axes: sim = (x, -z, y)), off rails beside the container's part, so it falls and rests on the ground. Plan 2119 (slice 4): with
                // -mods-kis-gui the flight made the item's vessel itself, from what KIS did (the world-change channel); this direct spawn is for the direct call only.
                if (!viaGui && refused is null && itemName is not null)
                {
                    // Plan 1962: the drop's source is the part whose menu made it (the kerbal's, for the drag-and-drop path), else the container.
                    var dropper = viaGui ? kerbal ?? container : container;
                    var offset = NativeProvider.KisFlightDroppedOffset(dropper);
                    var sourceVessel = PartSweepVessel(session, dropper);
                    drop.Add($"drop source {dropper} on sim vessel {sourceVessel} (VesselIndexOfPart {session.VesselIndexOfPart(dropper)})");
                    var at = offset is { } o ? new Vec3(o.X, -o.Z, o.Y) : Vec3.Zero;
                    // Plan 1943: the item's turn, KIS's stand-in rotation relative to its container (the sim composes it with the container's pose).
                    var turn = NativeProvider.KisFlightDroppedRotation(dropper);
                    var rel = turn is { } tq ? new Quat(tq.X, tq.Y, tq.Z, tq.W) : (Quat?)null;
                    strandedId = session.SpawnDroppedPart("KIS " + itemName, itemName, sourceVessel, dropper, at, rel);
                    drop.Add($"offset from the container (stand-in axes) {(offset is { } ofs ? $"{ofs.X:0.000} {ofs.Y:0.000} {ofs.Z:0.000}" : "none")}, sim {at.X:0.000} {at.Y:0.000} {at.Z:0.000} m");
                    drop.Add($"turn relative to the container {(turn is { } tr ? $"{tr.X:0.000} {tr.Y:0.000} {tr.Z:0.000} {tr.W:0.000} (x y z w)" : "none")}");
                    drop.Add($"sim item {itemName} from vessel {sourceVessel}: {(strandedId is null ? "not spawned" : "spawned " + strandedId)}");
                    drop.Add($"pad deck above the drawn ground: {(session.PadDeckAboveGroundMetres() is { } deck ? $"{deck:0.000} m" : "none")}");
                }
            });
            // Plan 1943: the item is read every 0.5 s for 10 s from its spawn (the first read at the spawn): its height above the drawn ground, its speed, its place
            // and whether the bubble holds it unpacked. The lines go into the report's kisDrop list.
            for (var sample = 0; sample <= 20; sample++)
            {
                if (sample > 0)
                    Wait(0.5);
                var atSeconds = sample * 0.5;
                Do(() =>
                {
                    var session = Flight?.Session;
                    if (session is null || strandedId is null)
                        return;
                    var index = -1;
                    for (var i = 0; i < session.World.Vessels.Count && index < 0; i++)
                        if (session.World.Vessels[i].AssemblyParts?.Any(p => p.PartInstanceId == strandedId) == true)
                            index = i;
                    var read = index < 0 ? null : session.VesselAboveGround(index);
                    drop.Add(read is { } r
                        ? $"fall t={atSeconds:0.0} s: above ground {r.AboveGroundMetres:0.000} m, speed {r.SpeedMetresPerSecond:0.000} m/s, lat {r.LatitudeDegrees:0.000000} lon {r.LongitudeDegrees:0.000000}, {(r.Unpacked ? "unpacked" : "rails or landed")}"
                        : $"fall t={atSeconds:0.0} s: item not found");
                    // Plan 2119 (slice 4): after 10 s the item put down by the pointer rests: not moving, and on the surface under it (the pad deck, the radar's
                    // reading) within the rest radius the debris rule gives a piece (plan 1943's rule; its numbers are the lines above).
                    if (viaGui && atSeconds >= 10.0 && index >= 0)
                    {
                        var surface = session.VesselAboveSurface(index);
                        var rests = read is { } rr && rr.SpeedMetresPerSecond < 0.05 && surface is { } sf && Math.Abs(sf.AboveSurfaceMetres) < 0.25;
                        drop.Add($"rest after 10 s: above the surface it rests on {(surface is { } s2 ? $"{s2.AboveSurfaceMetres:0.000} m" : "unknown")}, speed {(read is { } r2 ? $"{r2.SpeedMetresPerSecond:0.000}" : "?")} m/s: {(rests ? "at rest" : "NOT at rest")}");
                        Check(rests, "the wrench put down by KIS does not rest on the surface after 10 s");
                    }
                });
            }
            Wait(2.0);
            Do(() =>
            {
                var session = Flight?.Session;
                if (session is null || NativeProvider is null || string.IsNullOrEmpty(container))
                    return;
                var frame = session.CaptureFrame();
                drop.Add($"sim vessels after the fall: {frame.Vessels.Count}; parts per vessel [{string.Join(", ", frame.Vessels.Select(v => v.Parts?.Count ?? 0))}]");
                drop.Add("items after: [" + string.Join(", ", NativeProvider.KisFlightItems(container)) + "]");
                // The container's window and the flight HUD are hidden for the picture of the pad and the probe (the picture is taken a second later, the frame after).
                NativeProvider.KisFlightCloseWindow(container);
                if (Flight?.FlightHud is { } hud)
                    hud.Visible = false;
            });
            Wait(1.0);
            Do(() =>
            {
                if (NativeProvider is null || string.IsNullOrEmpty(container))
                    return;
                Shot("p1937-drop.png");
                if (Flight?.FlightHud is { } hud)
                    hud.Visible = true;
            });
            // Plan 1942: a close-up of the dropped item, taken after it has fallen and come to rest (the 10 s of reads above). Plan 1947: the vessel is chosen by
            // <c>-shot-vessel</c> (<c>last-dropped</c> by default, or a sim vessel's name) and framed from above and to the side at <c>-shot-distance</c> metres
            // (<see cref="ShotCloseUp"/>); the sun high (-sun-elevation 70), HUD hidden. The picture is <c>closeup-&lt;vessel&gt;.png</c>.
            var shotName = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-shot-vessel") ?? ShotCloseUp.LastDropped;
            var shotDistance = ShotCloseUp.Distance(FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-shot-distance"));
            var shotFile = "closeup-" + new string(shotName.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()) + ".png";
            Do(() =>
            {
                var session = Flight?.Session;
                if (session is null || Flight?.FlightCamera is not { } cam || Flight.FlightHud is not { } hudClose)
                {
                    drop.Add("close-up: no session or camera");
                    return;
                }
                var lastIndex = -1;
                for (var i = 0; i < session.World.Vessels.Count && lastIndex < 0 && strandedId is not null; i++)
                    if (session.World.Vessels[i].AssemblyParts?.Any(p => p.PartInstanceId == strandedId) == true)
                        lastIndex = i;
                var index = ShotCloseUp.FindVessel(shotName, session.World.Vessels, lastIndex);
                if (index < 0)
                {
                    drop.Add($"close-up: no sim vessel named {shotName}");
                    return;
                }
                var frame = session.CaptureFrame();
                // Plan 1949: the camera's up is the local vertical at the target (away from the dominant body's centre, both in Godot world metres), not Godot's up.
                var vesselAt = GodotFrames.Position(frame.Vessels[index]);
                var homeId = session.World.Vessels[index].Vessel.DominantBodyId;
                var bodyCentre = frame.Bodies.Any(b => b.Id == homeId) ? GodotFrames.Position(frame.Bodies.First(b => b.Id == homeId)) : (Vector3?)null;
                var vertical = ShotCloseUp.Vertical(vesselAt, bodyCentre);
                var target = vesselAt + vertical * 0.05f;
                // Plan 1949: the camera stands on the side away from the nearest other vessel, so that vessel does not hide the framed one.
                Vector3? nearest = null;
                var nearestDistance = double.MaxValue;
                for (var v = 0; v < frame.Vessels.Count; v++)
                {
                    if (v == index)
                        continue;
                    var other = GodotFrames.Position(frame.Vessels[v]);
                    var gap = (other - vesselAt).Length();
                    if (gap < nearestDistance)
                    {
                        nearestDistance = gap;
                        nearest = other;
                    }
                }
                var pose = ShotCloseUp.Pose(target, vertical, shotDistance, nearest);
                drop.Add("close-up vessels: " + string.Join(", ", session.World.Vessels.Select((wv, i) => $"{i}={wv.Vessel.Name}")) + $"; nearest other vessel {(nearest is null ? "none" : $"{nearestDistance:0.00} m")}");
                cam.SetFreeView(pose.Position, pose.Target, pose.Up);
                hudClose.Visible = false;
                var above = session.VesselAboveGround(index);
                drop.Add($"close-up: vessel {index} ({shotName}) framed at {target.X:0.00} {target.Y:0.00} {target.Z:0.00}, camera {shotDistance:0.00} m away, {ShotCloseUp.ElevationDegrees:0} degrees up; sim above the drawn ground {(above is { } a ? $"{a.AboveGroundMetres:0.000} m" : "unknown")}");
                // Plan 1951: the same vessel measured from the surface it rests on (the pad deck inside its footprint, as the radar reads it).
                var onSurface = session.VesselAboveSurface(index);
                drop.Add($"close-up: sim above the surface it rests on {(onSurface is { } s ? $"{s.AboveSurfaceMetres:0.000} m" : "unknown")}");
                // Plan 1953: the same reading for every vessel of the flight (the craft and the dropped item), in one run.
                for (var v = 0; v < session.World.Vessels.Count; v++)
                {
                    var surface = session.VesselAboveSurface(v);
                    drop.Add($"surface check, vessel {v} ({session.World.Vessels[v].Vessel.Name}): above the surface it rests on {(surface is { } sf ? $"{sf.AboveSurfaceMetres:0.000} m" : "unknown")}");
                }
                drop.Add($"close-up vertical {vertical.X:0.0000} {vertical.Y:0.0000} {vertical.Z:0.0000} (Godot), body centre {(bodyCentre is { } bc ? $"{bc.X:0.0} {bc.Y:0.0} {bc.Z:0.0}" : "unknown")}, distance from it {(bodyCentre is { } bc2 ? (vesselAt - bc2).Length().ToString("0.0") : "n/a")} m");
                // Plan 1947: every vessel's drawn root (Godot metres), to tell a draw offset from the rest height.
                for (var v = 0; v < frame.Vessels.Count; v++)
                {
                    var root = GodotFrames.Position(frame.Vessels[v]);
                    drop.Add($"drawn root of vessel {v}: {root.X:0.000} {root.Y:0.000} {root.Z:0.000} (Godot)");
                }
            });
            Wait(1.0);
            Do(() =>
            {
                if (Flight?.FlightCamera is not { } cam)
                    return;
                // Plan 1947: where the camera stands and where it looks when the picture is taken (Godot metres, the forward direction).
                drop.Add($"close-up camera at {cam.GlobalPosition.X:0.000} {cam.GlobalPosition.Y:0.000} {cam.GlobalPosition.Z:0.000}, forward {-cam.GlobalTransform.Basis.Z.X:0.000} {-cam.GlobalTransform.Basis.Z.Y:0.000} {-cam.GlobalTransform.Basis.Z.Z:0.000}");
                Shot(shotFile);
                cam.ClearFreeView();
                if (Flight.FlightHud is { } hudAfter)
                    hudAfter.Visible = true;
            });
            // The pick-back: the dropped part goes into the container through the pick-up's release path (KIS's own PutDraggedItemIntoEmptySlot); the sim probe
            // is removed once the container has it.
            Do(() =>
            {
                var session = Flight?.Session;
                if (NativeProvider is null || string.IsNullOrEmpty(container))
                    return;
                // Plan 1967: the dropped wrench goes back into the kerbal's inventory when the kerbal dropped it (the drop's source), else the container's.
                var backInto = viaGui && kerbal is not null ? kerbal : container;
                // Plan 2119 (slice 4): the item of the GUI path is a vessel of the sim; KIS takes it in by its part, and the flight removes the vessel itself
                // when KIS consumes the part (the world-change channel); the direct path removes its probe here.
                var refused = NativeProvider.KisFlightPickBack(backInto, out var info, viaGui ? strandedId : null);
                drop.Add($"pick back into {backInto}: {(refused is null ? "done" : "refused: " + refused)}; {info}");
                if (viaGui)
                    Check(refused is null, "the pick-back of the wrench into the kerbal's inventory: " + refused);
                if (!viaGui && refused is null && strandedId is not null && session is not null)
                {
                    var index = -1;
                    for (var i = 0; i < session.World.Vessels.Count && index < 0; i++)
                        if (session.World.Vessels[i].AssemblyParts?.Any(p => p.PartInstanceId == strandedId) == true)
                            index = i;
                    var removal = index < 0 ? "no sim vessel holds " + strandedId : session.RemoveVessel(index, VesselRemoval.Terminate) ?? "removed";
                    drop.Add($"sim probe {strandedId} (vessel {index}): {removal}");
                }
            });
            // KIS adds the item in the callback of its consume coroutine, a few seconds of the flight later; then the stand-in parts KIS did not consume are removed.
            Wait(5.0);
            Do(() =>
            {
                var session = Flight?.Session;
                if (session is null || NativeProvider is null || string.IsNullOrEmpty(container))
                    return;
                drop.Add("items after the pick back, 5 s: [" + string.Join(", ", NativeProvider.KisFlightItems(container)) + "]");
                drop.Add($"stand-in hosts removed by the settle step: {NativeProvider.KisFlightSettle()}");
                drop.Add("container vessel parts after the settle: [" + string.Join(", ", NativeProvider.KisFlightVesselParts(container)) + "]");
                drop.Add($"sim vessels after the pick back: {session.CaptureFrame().Vessels.Count}");
                drop.Add("items after the pick back: [" + string.Join(", ", NativeProvider.KisFlightItems(container)) + "]");
                if (viaGui && kerbal is not null)
                {
                    var kerbalItems = NativeProvider.KisFlightItems(kerbal);
                    drop.Add("kerbal items after the pick back: [" + string.Join(", ", kerbalItems) + "]");
                    // The wrench is in the person's inventory again, and its vessel is gone from the sim (the flight took it when KIS consumed the part).
                    Check(kerbalItems.Any(l => l.EndsWith("=" + kisItem, StringComparison.Ordinal)), "the " + kisItem + " is not in the kerbal's inventory after the pick-back");
                    Check(strandedId is not null && session.VesselIndexOfPart(strandedId) < 0, "the wrench taken into the inventory is still a vessel of the sim");
                }
                drop.Add($"exceptions in total: {NativeProvider.Digest.Total}");
            });
        }
        // Plan 1756 (<c>-mods-kpbs-power</c>): the craft's electric charge every 2 s after the sweep's presses (the fuel cell was started by one of them), and
        // the fuel cell's and the landing leg's windows as pictures. Nothing is pressed here.
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kpbs-power") is not null)
        {
            var charge = new List<string>();
            report["electricCharge"] = charge;
            // Plan 1759: the sweep's craft starts with every charge tank full (the pod's 50 and the fuel cell's 250), so the craft has no room and the fuel
            // cell reports "no room". The pod's charge is drained here, the fuel cell's own kept full: the charge the cell makes must go to the craft's
            // other tank (the fix of plan 1759), and the samples show it rising.
            Do(() =>
            {
                var s = Flight?.Session;
                var fuel = parts.FirstOrDefault(p => p.Part == "KKAOSS_Fuelcell_Tank");
                if (s is null || string.IsNullOrEmpty(fuel.Id))
                    return;
                var vi = PartSweepVessel(s, fuel.Id);
                var inv = s.World.Vessels[vi].Inventory!;
                s.World.ReplaceInventory(vi, inv.WithTanks(inv.Tanks
                    .Select(t => t.Definition.Name == "ElectricCharge" && t.OwnerPartInstanceId != fuel.Id ? t.WithAmount(0) : t).ToArray()));
                charge.Add("drained the pod's charge (the fuel cell keeps its own)");
            });
            for (var t = 0; t < 3; t++)
            {
                var sample = t * 2;
                Do(() =>
                {
                    var s = Flight?.Session;
                    var fuel = parts.FirstOrDefault(p => p.Part == "KKAOSS_Fuelcell_Tank");
                    if (s is null || string.IsNullOrEmpty(fuel.Id))
                    {
                        charge.Add($"t={sample}s: no session or no fuel cell on the craft");
                        return;
                    }
                    var vi = PartSweepVessel(s, fuel.Id);
                    var status = string.Join(", ", s.ExternalReadouts(vi, fuel.Id).Select(r => r.Label + "=" + r.Value));
                    var pool = s.World.Vessels[vi].Inventory is Periapsis.Sim.Resources.ResourceInventory inv
                        ? $"ElectricCharge {inv.PoolElectricCharge:0.00} of {inv.PoolElectricChargeCapacity:0.00}"
                        : "no inventory";
                    charge.Add($"t={sample}s: {pool}; fuel cell readouts: {status}; window: {PartSweepState(s, fuel.Id)}");
                });
                Wait(2.0);
            }
            foreach (var (shotPart, shotName) in new[] { ("KKAOSS_Fuelcell_Tank", "kpbs-fuelcell-window.png"), ("KKAOSS_Landing_Leg_g", "kpbs-leg-window.png") })
            {
                var target = shotPart;
                var name = shotName;
                Do(() =>
                {
                    var s = Flight?.Session;
                    var hud = Flight?.FlightHud;
                    var part = parts.FirstOrDefault(p => p.Part == target);
                    if (s is null || hud is null || string.IsNullOrEmpty(part.Id))
                        return;
                    hud.Windows?.CloseAll();
                    hud.Windows?.Open(PartSweepVessel(s, part.Id), part.Id, new Vector2(300, 120));
                });
                Wait(0.5);
                Do(() => Shot(name));
            }
        }

        // Plan 1688: the engines throttled up (a stage press lights any not lit yet), so an effect mod's engine plume has thrust to show.
        Do(() =>
        {
            var s = Flight?.Session;
            if (s is null)
                return;
            report["particlesBeforeThrottle"] = NativeProvider?.Particles().Sum(p => p.Count) ?? -1;
            report["stackFedBeforeThrottle"] = StackFedState(s);
            // Plan 1694: the head's own input rewrites the throttle every frame (FlightInput), so a SetControls here lasted one frame (the throttle read 0
            // three seconds later, and no engine burned). The scripted-controls hook holds the throttle for the wait; the stage press is the first frame's.
            var staged = false;
            Flight!.ScriptedControls = session =>
            {
                var stage = !staged;
                staged = true;
                return session.CurrentControls with { Throttle = 1.0, StageRequested = stage };
            };
        });
        Wait(3.0);
        Do(() =>
        {
            var s = Flight?.Session;
            var clouds = NativeProvider?.Particles() ?? Array.Empty<ExternalParticleCloud>();
            report["particlesThrottled"] = clouds.Sum(p => p.Count);
            report["particleSystemsThrottled"] = clouds.Count(p => p.Count > 0);
            report["thrustingThrottled"] = s?.IsThrusting;
            report["stackFedThrottled"] = StackFedState(s);
            Shot("partsweep-throttle.png");
            if (Flight is not null)
                Flight.ScriptedControls = null;
            if (s is not null)
                s.SetControls(s.CurrentControls with { Throttle = 0.0 });
        });
        Do(() =>
        {
            var provider = NativeProvider;
            Shot("partsweep-flight.png");
            report["leftInQueue"] = queue.Count;
            report["partsSwept"] = partIndex;
            report["particles"] = provider?.Particles().Select(p => p.ToString()).Take(10).ToArray();
            report["bodies"] = provider?.BodyStates().ToArray();
            report["modExceptions"] = provider?.Digest.Total ?? -1;
            report["exceptionGroups"] = provider?.Digest.Groups.Select(g => $"x{g.Count} {g.Type} at {g.Site} ({g.ModFrame})").ToArray();
            report["summary"] = rows.Where(r => r.Split(" | ").Length >= 4).GroupBy(r => r.Split(" | ")[0]).Select(g =>
                $"{g.Key}: {g.Count()} pressed, {g.Count(r => r.Contains("THREW", StringComparison.Ordinal))} threw, {g.Count(r => r.Contains("refused:", StringComparison.Ordinal))} refused, "
                + $"{g.Count(r => r.EndsWith("nothing visible", StringComparison.Ordinal))} nothing visible").ToArray();
        });
    }
}
