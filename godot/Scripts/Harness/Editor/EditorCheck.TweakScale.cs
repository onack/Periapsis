// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.ModHost.Native;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 1753 and plan 1757, <c>editor-part-mods -mods-tweakscale</c> (native mod layer on, <c>PERIAPSIS_MODHOST_NATIVE_MODS</c> naming TweakScale, an install
/// with <c>GameData/TweakScale</c>). A stock fuel tank is placed as the root of the draft and what the native layer made of it is written to the JSON
/// (<c>tweakScale</c>): whether the layer runs, the mods' addons it loaded, each editor-ship part's modules (plan 1753). Then (plan 1757) its scale field in
/// the part window is set to <c>PERIAPSIS_TWEAKSCALE_VALUE</c> (default 2.5; a slider value, not a percentage: stock 1.25, so 2.5 is 200 %) as a player does, and the window, the draft mass, the stand-in part's mass and
/// rescale factor, the module's own fields, the saved craft and the reload are read back, the reloaded craft is launched onto the pad. The field is the first
/// slider whose id holds <c>PERIAPSIS_TWEAKSCALE_FIELD</c> (default <c>scale</c>). Pictures: <c>editor-tweakscale-*.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    private static string TweakScaleField => System.Environment.GetEnvironmentVariable("PERIAPSIS_TWEAKSCALE_FIELD") is { Length: > 0 } f ? f : "scale";

    private static double TweakScaleValue => double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_TWEAKSCALE_VALUE"),
        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 2.5;

    // Plan 1816: the part the scale check places (the stock fuel tank by default; PERIAPSIS_TWEAKSCALE_PART names a companion-supported part).
    private static string TweakScalePart => System.Environment.GetEnvironmentVariable("PERIAPSIS_TWEAKSCALE_PART") is { Length: > 0 } p ? p : "fuelTank";

    /// <summary>Plan 1821: each MODULE child of a part's config, as its children's <c>key = value</c> and sub-node names.</summary>
    private static string[] DumpModuleNodes(Periapsis.Data.Config.ConfigNode? part) => part is null
        ? new[] { "no part" }
        : part.Nodes.Where(n => n.Name == "MODULE")
            .Select(n => string.Join("; ", n.Children.Select(c => c.ToString()))).ToArray();

    private void AddTweakScaleScript()
    {
        var report = new Dictionary<string, object?>();
        _report["tweakScale"] = report;
        var entry = "";
        var sliderId = "";
        // Plan 1839: PERIAPSIS_TWEAKSCALE_PART names the part placed as the root (default the stock fuel tank).
        var partName = System.Environment.GetEnvironmentVariable("PERIAPSIS_TWEAKSCALE_PART") is { Length: > 0 } p ? p : "fuelTank";
        report["part"] = partName;
        Do(() =>
        {
            // Plan 1821 (round 2): the part's MODULE nodes as the patched part database holds them (after the patches, before the part's own load).
            report["patchedModules"] = DumpModuleNodes(Editor.Models.Definition(TweakScalePart)?.SourceNode);
            Editor.Clear();
            PickFromCatalogue(partName);
            Check(Editor.Draft.Entries.Count == 1, "the part must go on as the root");
        });
        Wait(1.0);
        Do(() =>
        {
            var native = ExternalModules.Provider as NativeModuleProvider;
            report["layerOn"] = native is not null;
            report["addons"] = native?.Loader?.Addons.Select(t => t.FullName).ToArray() ?? Array.Empty<string>();
            report["shipModules"] = ModStateProbe.EditorShipModules().ToArray();
            report["assemblies"] = native?.Loader?.Assemblies.Select(a => a.GetName().Name ?? "").ToArray() ?? Array.Empty<string>();
            report["failures"] = native?.Loader?.Failures.Select(f => f.Assembly + " " + f.Type + ": " + f.Reason).ToArray() ?? Array.Empty<string>();
            entry = Editor.Draft.Entries.Select(e => e.EntryId).FirstOrDefault() ?? "";
            Check(entry.Length > 0 && Editor.PartWindows.Open(entry, new Vector2(40, 120)) == "opened", "the fuel tank's window opens");
        });
        Wait(0.4);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(entry);
            var ids = window?.SliderIds ?? Array.Empty<string>();
            report["windowSliders"] = ids.ToArray();
            sliderId = ids.FirstOrDefault(i => i.StartsWith(DemoFreePlaySession.ActionExternalFieldPrefix, StringComparison.Ordinal)
                && i.Contains(TweakScaleField, StringComparison.OrdinalIgnoreCase)) ?? "";
            Check(sliderId.Length > 0, "the window has a slider of the TweakScale module (native layer on): " + string.Join(",", ids));
            report["massBeforeTonnes"] = Editor.Draft.Entries.FirstOrDefault().MassTonnes;
            report["standInBefore"] = ModStateProbe.EditorShipPartValues("TweakScale", "currentScale", "defaultScale", "rescaleFactor").ToArray();
            // Plan 1821: the module's config-read fields, to compare a failing part (B9, DMagic, Firespitter) with a stock one.
            report["moduleFieldsBefore"] = ModStateProbe.EditorShipPartValues("TweakScale", "type", "ScaleType", "scaler", "defaultScale", "freeScale").ToArray();
            report["shipOwners"] = ModStateProbe.EditorShipOwners().ToArray(); // plan 1822: each module's part, and the parts' names
            report["tweakScaleStateBefore"] = ModStateProbe.EditorTweakScaleState().ToArray(); // plan 1826: the scaler and the flags a scale change reads
            report["sliderCallbacks"] = ModStateProbe.EditorTweakScaleSliderCallbacks().ToArray();
            report["assemblyCopies"] = ModStateProbe.EditorTweakScaleCopies(((ExternalModules.Provider as NativeModuleProvider)?.Loader?.Assemblies ?? Enumerable.Empty<System.Reflection.Assembly>())
                .Concat(System.Runtime.Loader.AssemblyLoadContext.Default.Assemblies)).ToArray();
            report["integratorTypes"] = ModStateProbe.IntegratorTweakScaleTypes(((ExternalModules.Provider as NativeModuleProvider)?.Loader?.HiddenAssemblies
                ?? new List<System.Reflection.Assembly>()).Concat((ExternalModules.Provider as NativeModuleProvider)?.Loader?.Assemblies ?? new List<System.Reflection.Assembly>())).ToArray();
            report["sliderBefore"] = window?.SliderText(sliderId);
            report["scaleIntervalsBefore"] = ModStateProbe.EditorTweakScaleIntervals("tweakScale").ToArray(); // plan 2055: the steps the mod offers (its scale field)            report["resourcesBefore"] = window?.ResourceLines.Select(l => l.Text).ToArray(); // plan 1789: the window's fill readout
            Shot("editor-tweakscale-before.png"); // plan 1789: the part at stock size, before the slider moves
            report["editorExtentStock"] = SortedExtent(BoundsOf(0)); // plan 2168: the drawn mesh box of the part at stock size (metres, sorted)
            var slider = window?.SliderFor(sliderId);
            report["sliderMin"] = slider?.MinValue;
            report["sliderMax"] = slider?.MaxValue;
            report["sliderValueBefore"] = slider?.Value;
            if (slider is not null)
                slider.Value = TweakScaleValue; // the slider's own value_changed handler runs, as a drag ends there
        });
        Wait(1.5); // plan 1789: the redraw follows the change in a later frame; a shorter wait read the picture before it
        Do(() =>
        {
            var window = Editor.PartWindows.Find(entry);
            report["sliderAfter"] = window?.SliderText(sliderId);
            report["sliderValueAfter"] = window?.SliderFor(sliderId)?.Value;
            report["resourcesAfter"] = window?.ResourceLines.Select(l => l.Text).ToArray();
            report["massAfterTonnes"] = Editor.Draft.Entries.FirstOrDefault().MassTonnes;
            report["standInAfter"] = ModStateProbe.EditorShipPartValues("TweakScale", "currentScale", "defaultScale", "rescaleFactor").ToArray();
            report["engineShipAfter"] = ModStateProbe.EditorShipPartValues("ModuleEngines", "maxThrust", "minFuelFlow", "maxFuelFlow").ToArray(); // plan 2055 diagnostic
            report["shipModulesAfter"] = ModStateProbe.EditorShipModules().ToArray();
            report["tweakScaleStateAfter"] = ModStateProbe.EditorTweakScaleState().ToArray(); // plan 1826
            report["keptAfter"] = (Editor.Draft.KeptModulesOf(entry) ?? Array.Empty<Periapsis.Data.Config.ConfigNode>())
                .Select(n => n.Name + ":" + string.Join(",", n.GetValues("name")) + " currentScale=" + string.Join(",", n.GetValues("currentScale")) + " mass=" + string.Join(",", n.GetValues("mass"))).ToArray();
            Shot("editor-tweakscale-set.png");
            report["editorExtentScaled"] = SortedExtent(BoundsOf(0)); // plan 2168: what the editor draws at the set scale
        });
        // Plan 1841: a craft with nobody aboard and no probe core is refused at Launch (plan 832; the status line says so, nothing else does), and the
        // run then waited ten minutes for a flight that never came. The root gets a probe core on its bottom node, as a player stacks one, before the save.
        Place("stack probe core", "probeCoreOcto_v2", () => NodeWorld(0, "node_stack_bottom") - NodeLocal(Editor.PartCatalogue, "probeCoreOcto_v2", "node_stack_top"), () => Front);
        Wait(0.6);
        Do(() => report["massWithProbeTonnes"] = Editor.Draft.Entries.Select(e => e.MassTonnes).ToArray());
        Wait(0.3);
        Do(() =>
        {
            var path = Editor.Save("TweakScale harness");
            var craft = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
            report["savedCraft"] = path;
            report["savedTweakScaleLines"] = craft.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("TweakScale", StringComparison.Ordinal)
                || l.Contains("currentScale", StringComparison.Ordinal) || l.Contains("defaultScale", StringComparison.Ordinal)).ToArray();
            Editor.PartWindows.CloseAll();
            Editor.Placement.Cancel();
            Editor.Draft.Clear();
            Editor.Scene.Rebuild(Editor.Draft);
            Check(path is not null && Editor.LoadFile(path), "the saved craft loads back");
        });
        Wait(0.8);
        Do(() =>
        {
            entry = Editor.Draft.Entries.Select(e => e.EntryId).FirstOrDefault() ?? "";
            Check(entry.Length > 0 && Editor.PartWindows.Open(entry, new Vector2(40, 120)) == "opened", "the loaded fuel tank's window opens");
        });
        Wait(0.4);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(entry);
            report["sliderReloaded"] = window?.SliderText(sliderId);
            report["massReloadedTonnes"] = Editor.Draft.Entries.FirstOrDefault().MassTonnes;
            report["standInReloaded"] = ModStateProbe.EditorShipPartValues("TweakScale", "currentScale", "defaultScale", "rescaleFactor").ToArray();
            // Plan 2055: the part's stock thrust (the config's, kN), read while the editor is still open (the launch closes it).
            report["stockMaxThrustKn"] = Editor.PartCatalogue.TryGet(TweakScalePart, out var stockDef) && DemoEngineModule.TryParseStockEngine(stockDef, out var stockSpec) && stockSpec is not null
                ? stockSpec.MaxThrustKiloNewtons : double.NaN;
            // Plan 2055 diagnostic: the engine thrust the mod's rescale left on the stand-in part, and what the craft build reads for this part.
            report["scaledEngineKn"] = Editor.PartCatalogue.TryGet(TweakScalePart, out var scaledDef) && Periapsis.Sim.World.ExternalModules.PartScale(scaledDef,
                Editor.Draft.KeptModulesOf(entry)) is { EngineMaxThrustKn: var kn } ? kn : null;
            report["craftFactor"] = Periapsis.Sim.World.ExternalModules.Provider is null ? "no provider" : "provider";
            Shot("editor-tweakscale-reloaded.png");
            report["editorExtentReloaded"] = SortedExtent(BoundsOf(0)); // plan 2168: the reloaded part, the box the flight is compared with
            report["editorPartGapM"] = Editor.Draft.Entries.Count > 1 ? (Centre(BoundsOf(0)) - Centre(BoundsOf(1))).Magnitude : double.NaN; // plan 2168: root centre to core centre
            // The launch below can stall the run (a flight that never starts), so the numbers so far are written first.
            File.WriteAllText(Path.Combine(_outDir, "harness-tweakscale-checkpoint.json"), HarnessJson.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Editor.PartWindows.CloseAll();
            Editor.Scene.Camera.ClearFreeView();
            // Plan 1841: a refused launch is named in the report and ends the run now, instead of waiting for a flight that is never started.
            var refusal = Editor.LaunchRefusal() ?? Editor.CrewLaunchRefusal();
            report["launchRefusal"] = refusal;
            if (refusal is not null)
            {
                Fail("the reloaded craft is refused at launch: " + refusal);
                return;
            }
            Editor.TopBar.LaunchButton!.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        });
        // Plan 1841: the launch step waits for the flight, and a launch that never starts (no launch file, so no flight) ends the run with the editor's
        // last note after LaunchStartSeconds instead of the scenario's ten-minute cap.
        Add(() =>
        {
            if (Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 6.0)
                return true;
            if (_stepSeconds > LaunchStartSeconds)
            {
                report["lastNote"] = Flight?.ActiveEditor?.LastNote;
                Fail("the launch did not start within " + LaunchStartSeconds + " s");
            }
            return false;
        });
        Do(() =>
        {
            var session = Flight!.Session!;
            report["launchedLanded"] = session.IsLanded;
            report["launchedMassKg"] = session.PrimaryPhysics?.Mass ?? double.NaN;
            Check(session.VesselCount == 1 && session.IsLanded, "the reloaded fuel tank must stand on the pad");
            Shot("editor-tweakscale-launched.png");
            ReportFlightPartSizes(report, session, "flight");
            // Plan 2168: the same flight resumed from a save (the vessel's saved text applied to the live session, as the start menu's Load does into a fresh one); its parts are drawn again from the loaded list.
            report["resumeText"] = session.World.ToFlightSaveText().Length;
            FlightResume.Apply(session, session.World.ToFlightSaveText(), Flight!.Vessel!.Catalogue);
        });
        Wait(1.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            ReportFlightPartSizes(report, session, "resumed");
            Shot("editor-tweakscale-resumed.png");
            // Plan 2194: PERIAPSIS_TWEAKSCALE_CAM_METRES puts the flight camera that far from the craft, so a flame is in the thrust shot.
            if (System.Environment.GetEnvironmentVariable("PERIAPSIS_TWEAKSCALE_CAM_METRES") is { Length: > 0 } camText
                && double.TryParse(camText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var camMetres))
                Flight!.FlightCamera!.Distance = camMetres;
            // Plan 2055: the flight's applied thrust at full throttle with the stage pressed (the engine lit).
            session.SetControls(session.CurrentControls with { Throttle = 1.0, StageRequested = true });
        });
        Wait(3.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            report["thrustNewtons"] = session.AppliedThrustNewtons;
            report["thrustAfterMassKg"] = session.PrimaryPhysics?.Mass ?? double.NaN;
            Shot("editor-tweakscale-thrust.png");
        });
    }

    private static double[] SortedExtent((Vec3 Min, Vec3 Max) b) => Extent(b).OrderBy(v => v).Select(v => Math.Round(v, 4)).ToArray();

    /// <summary>
    /// Plan 2168: the drawn size of the flight's first two parts (the scaled root and the part under it) and of the vessel's hull. Each part's visible meshes are boxed in the part holder's own frame (sorted
    /// side lengths, metres, to compare with the editor's), the gap is root centre to second part's centre (metres), and the hull is the box of the contact points (sorted sides).
    /// </summary>
    private void ReportFlightPartSizes(Dictionary<string, object?> report, DemoFreePlaySession session, string prefix)
    {
        var parts = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts;
        var vessel = Flight?.Vessel;
        if (parts is not { Count: > 0 } || vessel is null)
            return;
        var centres = new List<Vector3>();
        for (var i = 0; i < Math.Min(2, parts.Count); i++)
        {
            var holder = vessel.PartHolder(parts[i].PartInstanceId);
            if (holder is null)
                continue;
            var toHolder = holder.GlobalTransform.AffineInverse();
            Vector3? min = null, max = null;
            foreach (var mesh in holder.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().Where(m => m.IsVisibleInTree() && m.Mesh is not null))
            {
                var box = mesh.GetAabb();
                for (var c = 0; c < 8; c++)
                {
                    var corner = box.Position + new Vector3((c & 1) != 0 ? box.Size.X : 0, (c & 2) != 0 ? box.Size.Y : 0, (c & 4) != 0 ? box.Size.Z : 0);
                    var p = toHolder * (mesh.GlobalTransform * corner);
                    min = min is { } lo ? new Vector3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)) : p;
                    max = max is { } hi ? new Vector3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)) : p;
                }
            }
            if (min is { } a && max is { } b)
            {
                var size = b - a;
                report[$"{prefix}Part{i}Extent"] = new[] { size.X, size.Y, size.Z }.OrderBy(v => v).Select(v => Math.Round((double)v, 4)).ToArray();
                centres.Add(holder.GlobalTransform * ((a + b) * 0.5f));
            }
            report[$"{prefix}Part{i}ModelScale"] = Flight!.Vessel!.PartHolder(parts[i].PartInstanceId)?.GetChildOrNull<Node3D>(0)?.Scale.X;
        }
        if (centres.Count == 2)
            report[$"{prefix}PartGapM"] = Math.Round((double)(centres[0] - centres[1]).Length(), 4);
        var hull = session.HullPointsVesselFrame;
        if (hull.Count > 0)
        {
            var lo = new Vec3(hull.Min(h => h.X), hull.Min(h => h.Y), hull.Min(h => h.Z));
            var hi = new Vec3(hull.Max(h => h.X), hull.Max(h => h.Y), hull.Max(h => h.Z));
            report[$"{prefix}HullExtent"] = SortedExtent((lo, hi));
            report[$"{prefix}HullPoints"] = hull.Count;
        }
    }

    /// <summary>Plan 1841: how long the launch may take to start a flight after the press, seconds (the flight's load is 40 to 90 s on the full mod set).</summary>
    private const double LaunchStartSeconds = 300.0;

    /// <summary>
    /// Plan 1776, <c>editor-part-mods -mods-tweakscale-stack</c>: the stock fuel tank set to the scale (<c>PERIAPSIS_TWEAKSCALE_VALUE</c>, default 2.5) is the
    /// root, and a stock fuel tank is stacked under it on the root's new bottom node (the child's top on the root's bottom, as a player snaps it). Reported:
    /// the root's bottom and top node positions as the draft binds them, the gap between the root's bottom and the child's top, the masses and the root's
    /// capacities. Then the craft is saved, loaded back and launched; the reloaded positions, masses and the launch mass are read back. Pictures:
    /// <c>editor-tweakscale-stack-*.png</c>.
    /// </summary>
    private void AddTweakScaleStackScript()
    {
        var report = new Dictionary<string, object?>();
        _report["tweakScaleStack"] = report;
        var root = "";
        var sliderId = "";
        Do(() =>
        {
            Editor.Clear();
            PickFromCatalogue("fuelTank");
            Check(Editor.Draft.Entries.Count == 1, "the fuel tank must go on as the root");
        });
        Wait(1.0);
        Do(() =>
        {
            root = Editor.Draft.Entries.Select(e => e.EntryId).FirstOrDefault() ?? "";
            Check(root.Length > 0 && Editor.PartWindows.Open(root, new Vector2(40, 120)) == "opened", "the root's window opens");
        });
        Wait(0.4);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(root);
            sliderId = (window?.SliderIds ?? Array.Empty<string>()).FirstOrDefault(i => i.StartsWith(DemoFreePlaySession.ActionExternalFieldPrefix, StringComparison.Ordinal)
                && i.Contains(TweakScaleField, StringComparison.OrdinalIgnoreCase)) ?? "";
            Check(sliderId.Length > 0, "the root's window has the TweakScale slider");
            if (window?.SliderFor(sliderId) is { } slider)
                slider.Value = TweakScaleValue;
        });
        Wait(0.6);
        Do(() =>
        {
            report["rootSliderAfter"] = Editor.PartWindows.Find(root)?.SliderText(sliderId);
            Editor.PartWindows.CloseAll();
            Editor.Placement.Cancel();
            report["rootMassTonnes"] = Editor.Draft.Entries.FirstOrDefault().MassTonnes;
            report["rootKept"] = (Editor.Draft.KeptModulesOf(root) ?? Array.Empty<Periapsis.Data.Config.ConfigNode>())
                .Select(n => n.Name + ":" + string.Join(",", n.GetValues("name")) + " currentScale=" + string.Join(",", n.GetValues("currentScale"))).ToArray();
        });
        Wait(0.3);
        Do(() =>
        {
            // The child goes under the root, at the root's new bottom node (its top on the root's bottom: the rule the snap uses).
            Place("stack fuelTank", "fuelTank", () => NodeWorld(0, "node_stack_bottom") - NodeLocal(Editor.PartCatalogue, "fuelTank", "node_stack_top"), () => Front);
        });
        Wait(0.6);
        Do(() =>
        {
            Check(Editor.Draft.Entries.Count == 2, "the child must be placed under the root, entries=" + Editor.Draft.Entries.Count);
            report["stackGapM"] = (NodeWorld(0, "node_stack_bottom") - NodeWorld(1, "node_stack_top")).Magnitude;
            report["rootBottomWorld"] = NodeWorld(0, "node_stack_bottom").ToString();
            report["childTopWorld"] = NodeWorld(1, "node_stack_top").ToString();
            report["massTonnesByEntry"] = Editor.Draft.Entries.Select(e => e.MassTonnes).ToArray();
            Aim(Centre(BoundsOf(0)), Az(ShotAzimuths.A), Math.Max(1.0, (BoundsOf(0).Max - BoundsOf(0).Min).Magnitude * 2.5));
            FlowCheckInput.Motion(View, new Vector2(40, 600));
        });
        Wait(0.6);
        Do(() => Shot("editor-tweakscale-stack-a.png"));
        Wait(0.3);
        Do(() =>
        {
            var path = Editor.Save("TweakScale stack harness");
            var craft = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
            report["savedCraft"] = path;
            report["savedAttachNodeLines"] = craft.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("ATTACHNODE", StringComparison.Ordinal)).Take(10).ToArray();
            Editor.PartWindows.CloseAll();
            Editor.Placement.Cancel();
            Editor.Draft.Clear();
            Editor.Scene.Rebuild(Editor.Draft);
            Check(path is not null && Editor.LoadFile(path), "the saved stack loads back");
        });
        Wait(0.8);
        Do(() =>
        {
            report["entriesReloaded"] = Editor.Draft.Entries.Count;
            report["reloadedGapM"] = Editor.Draft.Entries.Count == 2 ? (NodeWorld(0, "node_stack_bottom") - NodeWorld(1, "node_stack_top")).Magnitude : double.NaN;
            report["reloadedRootBottomWorld"] = Editor.Draft.Entries.Count > 0 ? NodeWorld(0, "node_stack_bottom").ToString() : "";
            report["massReloadedTonnes"] = Editor.Draft.Entries.Select(e => e.MassTonnes).ToArray();
            Aim(Centre(BoundsOf(0)), Az(ShotAzimuths.A), Math.Max(1.0, (BoundsOf(0).Max - BoundsOf(0).Min).Magnitude * 2.5));
            FlowCheckInput.Motion(View, new Vector2(40, 600));
        });
        Wait(0.6);
        Do(() =>
        {
            Shot("editor-tweakscale-stack-reloaded.png");
            File.WriteAllText(Path.Combine(_outDir, "harness-tweakscale-stack-checkpoint.json"), HarnessJson.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount >= 1 && _stepSeconds > 6.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            report["launchedVessels"] = session.VesselCount;
            report["launchedMassKg"] = session.PrimaryPhysics?.Mass ?? double.NaN;
            Shot("editor-tweakscale-stack-launched.png");
        });
    }

    /// <summary>
    /// Plan 1804, <c>editor-part-mods -mods-tweakscale-attach</c>: a mk1 pod is the root, a fuel tank hangs under it and a second tank under that. The first
    /// tank's slider is set to <c>PERIAPSIS_TWEAKSCALE_VALUE</c> (default 2.5). Reported: the gaps pod to tank and tank to tank before and after (the
    /// rescaled part keeps its attach node, its children follow), the tank's scale ratio, then the tank with its branch is picked off the craft (a grab):
    /// the held model's drawn scale. Pictures: <c>editor-attach-*.png</c>.
    /// </summary>
    /// <summary>Plan 1804 (harness): the bound node of a placed entry, as its definition with its kept nodes gives it: position and whether it is in the world's text.</summary>
    private string BoundNodeText(int entryIndex, string key)
    {
        var entry = Editor.Draft.Entries[entryIndex];
        var definition = Editor.Models.Definition(entry.PartName);
        if (definition is null)
            return "no definition";
        var bound = Periapsis.Sim.Craft.EditorPlacement.BoundTo(definition, entry);
        foreach (var node in bound.GetAttachmentNodes())
        {
            if (node.Key == key)
                return $"({node.PosX:0.###}, {node.PosY:0.###}, {node.PosZ:0.###})";
        }
        return "no node";
    }

    private void AddTweakScaleAttachScript()
    {
        var report = new Dictionary<string, object?>();
        _report["tweakScaleAttach"] = report;
        var sliderId = "";
        Do(() =>
        {
            Editor.Clear();
            PickFromCatalogue("mk1pod_v2");
            Check(Editor.Draft.Entries.Count == 1, "the pod must go on as the root");
        });
        Wait(0.8);
        Do(() =>
        {
            var pod = Editor.Draft.Entries[0].EntryId;
            var podBottom = Editor.Models.Definition("mk1pod_v2")!.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom");
            var tankTop = Editor.Models.Definition("fuelTank")!.GetAttachmentNodes().First(n => n.Key == "node_stack_top");
            var tank1 = Editor.Draft.Attach(pod, podBottom, "fuelTank", tankTop);
            Editor.Scene.Rebuild(Editor.Draft);
            var tankBottom = Editor.Models.Definition("fuelTank")!.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom");
            Editor.Draft.Attach(tank1, tankBottom, "fuelTank", tankTop);
            Editor.Scene.Rebuild(Editor.Draft);
            Check(Editor.Draft.Entries.Count == 3, "the stack must hold pod, tank and tank, entries=" + Editor.Draft.Entries.Count);
            report["gapPodTankBefore"] = (NodeWorld(0, "node_stack_bottom") - NodeWorld(1, "node_stack_top")).Magnitude;
            report["gapTankTankBefore"] = (NodeWorld(1, "node_stack_bottom") - NodeWorld(2, "node_stack_top")).Magnitude;
            report["tankTopBefore"] = NodeWorld(1, "node_stack_top").ToString();
            report["tankPoseBefore"] = Editor.Draft.Entries[1].AssemblyPose.Position.ToString();
            report["tankBoundTopBefore"] = BoundNodeText(1, "node_stack_top");
            report["tankBoundBottomBefore"] = BoundNodeText(1, "node_stack_bottom");
            Aim(Centre(BoundsOf(1)), Az(ShotAzimuths.A), Math.Max(1.0, (BoundsOf(1).Max - BoundsOf(1).Min).Magnitude * 3.0));
        });
        Wait(0.6);
        Do(() => Shot("editor-attach-before.png"));
        Wait(0.3);
        Do(() =>
        {
            var tank = Editor.Draft.Entries[1].EntryId;
            Check(Editor.PartWindows.Open(tank, new Vector2(40, 120)) == "opened", "the tank's window opens");
        });
        Wait(0.4);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(Editor.Draft.Entries[1].EntryId);
            sliderId = (window?.SliderIds ?? Array.Empty<string>()).FirstOrDefault(i => i.StartsWith(DemoFreePlaySession.ActionExternalFieldPrefix, StringComparison.Ordinal)
                && i.Contains(TweakScaleField, StringComparison.OrdinalIgnoreCase)) ?? "";
            Check(sliderId.Length > 0, "the tank's window has the TweakScale slider");
            // Plan 1804 (item 3): Shift held, a value between the stops is set free (no snap); the next value without Shift snaps to the nearest stop.
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = true });
        });
        Wait(0.5); // the key state changes on the frame after the event is parsed
        Do(() =>
        {
            var window = Editor.PartWindows.Find(Editor.Draft.Entries[1].EntryId);
            report["shiftHeld"] = Godot.Input.IsKeyPressed(Key.Shift);
            if (window?.SliderFor(sliderId) is { } slider)
                slider.Value = 2.3;
        });
        Wait(1.0);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(Editor.Draft.Entries[1].EntryId);
            report["shiftFreeSliderValue"] = window?.SliderFor(sliderId)?.Value;
            report["shiftFreeText"] = window?.SliderText(sliderId);
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = false });
        });
        Wait(0.5);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(Editor.Draft.Entries[1].EntryId);
            report["shiftReleased"] = !Godot.Input.IsKeyPressed(Key.Shift);
            report["snapFromValue"] = 2.3;
            if (window?.SliderFor(sliderId) is { } slider)
                slider.Value = 2.3; // without Shift: the handler snaps it to the nearest stop
        });
        Wait(1.5);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(Editor.Draft.Entries[1].EntryId);
            report["snappedSliderValue"] = window?.SliderFor(sliderId)?.Value;
            report["snappedSliderText"] = window?.SliderText(sliderId);
            var tank = Editor.Draft.Entries[1].EntryId;
            report["sliderAfter"] = Editor.PartWindows.Find(tank)?.SliderText(sliderId);
            Editor.PartWindows.CloseAll();
            report["gapPodTankAfter"] = (NodeWorld(0, "node_stack_bottom") - NodeWorld(1, "node_stack_top")).Magnitude;
            report["gapTankTankAfter"] = (NodeWorld(1, "node_stack_bottom") - NodeWorld(2, "node_stack_top")).Magnitude;
            report["tankTopAfter"] = NodeWorld(1, "node_stack_top").ToString();
            report["tankBottomAfter"] = NodeWorld(1, "node_stack_bottom").ToString();
            report["lowerTankTopAfter"] = NodeWorld(2, "node_stack_top").ToString();
            report["tankMassTonnes"] = Editor.Draft.Entries[1].MassTonnes;
            report["tankPoseAfter"] = Editor.Draft.Entries[1].AssemblyPose.Position.ToString();
            report["tankChildNodeKey"] = Editor.Draft.Entries[1].ChildNodeKey;
            report["tankParentNodeKey"] = Editor.Draft.Entries[1].ParentNodeKey;
            report["tankBoundTopAfter"] = BoundNodeText(1, "node_stack_top");
            report["tankBoundBottomAfter"] = BoundNodeText(1, "node_stack_bottom");
            Aim(Centre(BoundsOf(1)), Az(ShotAzimuths.A), Math.Max(1.0, (BoundsOf(1).Max - BoundsOf(1).Min).Magnitude * 3.0));
        });
        Wait(0.6);
        Do(() => Shot("editor-attach-rescaled.png"));
        Wait(0.3);
        // A grab: the tank with its branch (the tank below it) is picked off the craft and held; the held model is drawn at the module's size.
        Do(() =>
        {
            Aim(Centre(BoundsOf(1)), Front);
            report["grabbed"] = Editor.Placement.PickOff(duplicate: false);
        });
        Wait(0.6);
        Do(() =>
        {
            var held = Editor.Scene.InHandHolder;
            report["heldScaleX"] = held is not null && held.GetChildCount() > 0 && held.GetChild(0) is Node3D clone ? clone.Scale.X : double.NaN;
            report["heldEntries"] = Editor.Draft.Entries.Count;
            Shot("editor-attach-held.png");
            Editor.Placement.Cancel();
        });
        Wait(0.6);
        Do(() =>
        {
            report["afterCancelScaleX"] = Editor.Scene.HolderAt(1) is { } h && h.GetChildCount() > 0 && h.GetChild(0) is Node3D c ? c.Scale.X : double.NaN;
            report["afterCancelKept"] = (Editor.Draft.KeptModulesOf(Editor.Draft.Entries[1].EntryId) ?? Array.Empty<Periapsis.Data.Config.ConfigNode>())
                .Select(n => n.Name + ":" + string.Join(",", n.GetValues("currentScale"))).ToArray();
            File.WriteAllText(Path.Combine(_outDir, "harness-tweakscale-attach-checkpoint.json"), HarnessJson.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            // Item 4 of plan 1804: the editor with a scaled part goes back to the space centre (Return); the run log is read for TweakScale's dialog.
            Editor.PartWindows.CloseAll();
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.ReturnButton!.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: true } && _stepSeconds > 6.0);
        Do(() =>
        {
            report["hubActive"] = Flight!.HubActive;
            report["hubEntriesAfterReturn"] = Flight.Session is { } s ? s.VesselCount : -1;
            Shot("editor-attach-hub.png");
            File.WriteAllText(Path.Combine(_outDir, "harness-tweakscale-attach-checkpoint.json"), HarnessJson.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        });
    }

    /// <summary>
    /// Plan 1806, <c>editor-part-mods -mods-tweakscale-hand</c>: a loose fuel tank (parked, not on the craft) is set to the scale (<c>PERIAPSIS_TWEAKSCALE_VALUE</c>,
    /// default 2.5) in its part window, picked up into the hand (the held model keeps the size), and clicked onto the mk1 pod's bottom node by its scaled node.
    /// Reported: the held and the attached tank's scale, mass and kept scale text, the gap between the pod's bottom node and the tank's top node, then the editor
    /// goes back to the space centre (the run log is read for TweakScale's dialog). Pictures: <c>editor-hand-*.png</c>.
    /// </summary>
    private void AddTweakScaleHandAttachScript()
    {
        var report = new Dictionary<string, object?>();
        _report["tweakScaleHand"] = report;
        var sliderId = "";
        var heldTop = Vec3.Zero; // the tank's top node as its kept nodes bind it, read while it is still loose
        Do(() =>
        {
            Editor.Clear();
            PickFromCatalogue("mk1pod_v2");
            Check(Editor.Draft.Entries.Count == 1, "the pod must go on as the root");
        });
        Wait(0.8);
        // The mod set's Click Through Blocker shows its focus dialog once per run and it takes the clicks; its Cancel button is clicked here (harness only).
        Do(() => FlowCheckInput.Click(View, new Vector2(779, 443)));
        Wait(0.6);
        Do(() =>
        {
            // A loose tank, parked beside the pod (not connected to the root).
            Editor.Draft.PlaceFree("fuelTank", new Pose(new Vec3(2.0, 0.6, 0.0), Quat.Identity));
            Editor.Scene.Rebuild(Editor.Draft);
            Check(Editor.Draft.Entries.Count == 2 && !Editor.Draft.IsConnectedToRoot(Editor.Draft.Entries[1].EntryId), "the tank must lie loose beside the pod");
            Aim(Centre(BoundsOf(1)), Az(ShotAzimuths.A), Math.Max(1.0, (BoundsOf(1).Max - BoundsOf(1).Min).Magnitude * 3.0));
        });
        Wait(0.6);
        Do(() =>
        {
            var tank = Editor.Draft.Entries[1].EntryId;
            // Diagnostics: the provider's own answer for the part (a first call for this part and no kept modules), before the window asks for it.
            report["fieldsDirectLoose"] = Periapsis.Sim.World.ExternalModules.EditorFields(Editor.Models.Definition("fuelTank")!, null).Select(f => f.Id).ToArray();
            report["fieldsDirectAttachedStyle"] = Periapsis.Sim.World.ExternalModules.EditorFields(Editor.Models.Definition("fuelTank")!, Editor.Draft.KeptModulesOf(tank)).Select(f => f.Id).ToArray();
            Check(Editor.PartWindows.Open(tank, new Vector2(40, 120)) == "opened", "the loose tank's window opens");
        });
        Wait(0.4);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(Editor.Draft.Entries[1].EntryId);
            // Diagnostics: what the loose tank's window lists (a parked part's window showed no TweakScale slider in the first run).
            report["windowFound"] = window is not null;
            report["windowIds"] = (window?.SliderIds ?? Array.Empty<string>()).ToArray();
            report["looseConnected"] = Editor.Draft.IsConnectedToRoot(Editor.Draft.Entries[1].EntryId);
            report["looseEntries"] = Editor.Draft.Entries.Select(e => e.PartName + "/" + (e.ParentEntryId ?? "-")).ToArray();
            sliderId = (window?.SliderIds ?? Array.Empty<string>()).FirstOrDefault(i => i.StartsWith(DemoFreePlaySession.ActionExternalFieldPrefix, StringComparison.Ordinal)
                && i.Contains(TweakScaleField, StringComparison.OrdinalIgnoreCase)) ?? "";
            Check(sliderId.Length > 0, "the loose tank's window has the TweakScale slider");
            report["massStockTonnes"] = Editor.Draft.Entries[1].MassTonnes;
            if (window?.SliderFor(sliderId) is { } slider)
                slider.Value = TweakScaleValue;
        });
        Wait(1.5);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(Editor.Draft.Entries[1].EntryId);
            report["sliderLoose"] = window?.SliderText(sliderId);
            report["massScaledLooseTonnes"] = Editor.Draft.Entries[1].MassTonnes;
            report["keptLoose"] = (Editor.Draft.KeptModulesOf(Editor.Draft.Entries[1].EntryId) ?? Array.Empty<Periapsis.Data.Config.ConfigNode>())
                .Select(n => n.Name + ":" + string.Join(",", n.GetValues("currentScale"))).ToArray();
            Editor.PartWindows.CloseAll();
            heldTop = EditorPlacement.Position(EditorPlacement.BoundTo(Editor.Models.Definition("fuelTank")!, Entry(1))
                .GetAttachmentNodes().First(n => n.Key == "node_stack_top"));
            Aim(Centre(BoundsOf(1)), Front);
            report["grabbed"] = Editor.Placement.PickOff(duplicate: false);
        });
        Wait(0.6);
        Do(() =>
        {
            var held = Editor.Scene.InHandHolder;
            report["heldScaleX"] = held is not null && held.GetChildCount() > 0 && held.GetChild(0) is Node3D clone ? (double?)clone.Scale.X : null;
            report["heldTopScaledLocal"] = heldTop.ToString();
            Shot("editor-hand-held.png");
            // Aimed so that the held tank's scaled top node sits on the pod's bottom node: the snap is by the node, not by the cursor.
            Aim(NodeWorld(0, "node_stack_bottom") - Editor.Placement.FreeRotation.Rotate(heldTop), Front);
        });
        Wait(0.6);
        Do(() =>
        {
            report["hoverText"] = Editor.Placement.HoverText;
            report["candidateChild"] = Editor.Placement.Candidate?.ChildNode.Key;
            report["placingBeforeClick"] = Editor.Placement.Placing;
            Shot("editor-hand-hover.png");
            ClickAim();
        });
        Wait(0.8);
        Do(() =>
        {
            EditorAssemblyDraftEntry? tank = Editor.Draft.Entries.Count > 1 ? Editor.Draft.Entries[1] : null;
            report["placingAfterClick"] = Editor.Placement.Placing;
            report["entriesAfterClick"] = Editor.Draft.Entries.Count;
            report["attached"] = tank is { } placed && Editor.Draft.IsConnectedToRoot(placed.EntryId);
            report["tankScaleAttached"] = Editor.Scene.HolderAt(1) is { } h && h.GetChildCount() > 0 && h.GetChild(0) is Node3D c ? (double?)c.Scale.X : null;
            report["massAttachedTonnes"] = tank?.MassTonnes;
            report["keptAttached"] = (Editor.Draft.KeptModulesOf(tank?.EntryId ?? "") ?? Array.Empty<Periapsis.Data.Config.ConfigNode>())
                .Select(n => n.Name + ":" + string.Join(",", n.GetValues("currentScale"))).ToArray();
            report["gapPodTankAfter"] = Editor.Draft.Entries.Count > 1 ? (NodeWorld(0, "node_stack_bottom") - NodeWorld(1, "node_stack_top")).Magnitude : null;
            Aim(Centre(BoundsOf(1)), Az(ShotAzimuths.A), Math.Max(1.0, (BoundsOf(1).Max - BoundsOf(1).Min).Magnitude * 3.0));
        });
        Wait(0.6);
        Do(() => Shot("editor-hand-attached.png"));
        Wait(0.3);
        Do(() =>
        {
            File.WriteAllText(Path.Combine(_outDir, "harness-tweakscale-hand-checkpoint.json"), HarnessJson.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Editor.PartWindows.CloseAll();
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.ReturnButton!.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: true } && _stepSeconds > 6.0);
        Do(() =>
        {
            report["hubActive"] = Flight!.HubActive;
            Shot("editor-hand-hub.png");
            File.WriteAllText(Path.Combine(_outDir, "harness-tweakscale-hand-checkpoint.json"), HarnessJson.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        });
    }
}
