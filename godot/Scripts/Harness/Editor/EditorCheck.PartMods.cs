// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>editor-part-mods</c> scenario (plan 629, phase 3 of plan 623): every part of a third-party folder of the install's <c>GameData</c> (any folder but <c>Squad</c> and <c>SquadExpansion</c>), one after
/// another, through the real editor. Each is picked in the catalogue (it must be listed under its category and a pick must place it as the root of an empty draft), its model is built the way the editor
/// builds one (not the placeholder box, at least one mesh) and the texture references it could not resolve are counted. The JSON carries the counts per folder: parts, listed, placed, models built, placeholders,
/// unresolved textures. Then a stack of the pack's own tanks (<c>FuelTanksPlus</c>) is built, launched onto the pad and photographed, and its nodes are checked for placeholders. Run it with
/// <c>-install</c> pointing at the modded copy; with no mod folder it checks nothing and passes. Arguments as for <c>editor</c>. Writes <c>harness-editor-part-mods.json</c>, <c>editor-part-mods-*.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>Plan 1638: the first top-level <c>GameData</c> folder a MODEL url of the part names that the install lacks, or null.</summary>
    private string? ModelNeedsAbsentFolder(PartDefinition part)
    {
        foreach (var n in part.SourceNode.Nodes.Where(n => n.Name == "MODEL"))
            if (n.GetValues("model") is { Count: > 0 } v && v[0].Trim().Split('/')[0] is { Length: > 0 } folder
                && !System.IO.Directory.Exists(System.IO.Path.Combine(_installPath, "GameData", folder)))
                return folder;
        return null;
    }

    /// <summary>The third-party part pack scenario (plan 629, <c>EditorCheck.PartMods.cs</c>).</summary>
    public const string PartModsScenario = "editor-part-mods";

    private bool _partModsMode;

    /// <summary><c>-mods-parts &lt;n&gt;</c>: cycle through the first n third-party parts only (0: none, for a picture at full graphics quality; the cycle itself is checked at low quality).</summary>
    private int _partModsLimit = int.MaxValue;

    /// <summary><c>-mods-stack a,b,c</c> (plan 637): the parts of the launched stack, root first, each snapped below the one before (default: five FuelTanksPlus parts and a stock stack probe core, which the launch needs: a craft with nobody aboard and no probe core is refused, plan 832).</summary>
    private string? _partModsStack;

    private sealed class FolderCount
    {
        public int Parts { get; set; }
        public int Listed { get; set; }
        public int Hidden { get; set; }
        public int Placed { get; set; }
        /// <summary>Plan 1638: compound parts (struts, fuel lines) a pick held instead of placing: they never start a craft.</summary>
        public int CompoundNotRoot { get; set; }
        /// <summary>Plan 1638: parts drawn as the placeholder because a MODEL url points into a mod folder the install does not have.</summary>
        public int MissingDependency { get; set; }
        public int ModelsBuilt { get; set; }
        public int Placeholders { get; set; }
        public int UnresolvedTextures { get; set; }
        /// <summary>Parts that carry a B9 part-switch module: the module stays inert (phase 7), the part's model and textures load all the same.</summary>
        public int PartsWithB9SwitchModule { get; set; }
        public List<string> Problems { get; } = new();
    }

    /// <summary>
    /// <c>-mods-shots a,b,c</c> (plan 1472): the named parts, one after another, each placed as the root of an empty draft in the real editor (<c>a+b</c>: a stack, b snapped under a), the camera
    /// framed on the last part from two sides and a picture taken of each (<c>editor-part-&lt;name&gt;-a.png</c>, <c>-b.png</c>); the JSON lists each part's visible meshes with their material and
    /// texture. Failing only when a part is not placed.
    /// </summary>
    /// <summary>The two camera azimuths of <c>-mods-shots</c> (degrees; default 40 and 220), <c>-mods-az a,b</c> (plan 1484: a side view needs 90 and 270).</summary>
    private static (double A, double B) ShotAzimuths
    {
        get
        {
            var text = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-az")?.Split(',');
            return text is { Length: 2 } && double.TryParse(text[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a)
                && double.TryParse(text[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var b) ? (a, b) : (40.0, 220.0);
        }
    }

    private void AddPartShotsScript(string names)
    {
        var report = new List<object>();
        _report["partShots"] = report;
        OpenAndWait(CraftFacility.Vab);
        foreach (var name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // "a+b+c": a stack, each part snapped under the one before (the picture is of the last one and its neighbour above).
            var stack = name.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var part = stack[^1];
            var file = string.Join("+", stack);
            Do(() =>
            {
                Editor.Clear();
                PickFromCatalogue(stack[0]);
            });
            Wait(0.3);
            for (var i = 1; i < stack.Length; i++)
            {
                var index = i;
                Place("shot " + stack[i], stack[i],
                    () => NodeWorld(index - 1, "node_stack_bottom") - NodeLocal(Editor.PartCatalogue, stack[index], "node_stack_top"), () => Front);
            }
            Wait(0.3);
            Do(() =>
            {
                Check(Editor.Draft.Entries.Count == stack.Length, file + ": the stack must be placed, entries=" + Editor.Draft.Entries.Count);
                var bounds = BoundsOf(stack.Length > 2 ? stack.Length - 2 : stack.Length - 1); // a part with one below it is the one in the picture
                var size = (bounds.Max - bounds.Min).Magnitude;
                Aim(Centre(bounds), Az(ShotAzimuths.A), Math.Max(1.0, size * 1.5));
                FlowCheckInput.Motion(View, new Vector2(40, 600)); // off the part: no hover highlight in the picture
            });
            Wait(0.5);
            Do(() =>
            {
                Shot("editor-part-" + file + "-a.png");
                var bounds = BoundsOf(stack.Length > 2 ? stack.Length - 2 : stack.Length - 1);
                var size = (bounds.Max - bounds.Min).Magnitude;
                Aim(Centre(bounds), Az(ShotAzimuths.B), Math.Max(1.0, size * 1.5));
                FlowCheckInput.Motion(View, new Vector2(40, 600));
            });
            Wait(0.5);
            Do(() =>
            {
                var holder = Editor.Models.Instance(part, stack.Length > 1);
                var meshes = EditorPartModels.Meshes(holder).Select(m => m.Name + "/" + (m.Mesh?.SurfaceGetMaterial(0)?.ResourceName ?? "") + (m.Mesh?.SurfaceGetMaterial(0) is StandardMaterial3D { AlbedoTexture: { } t } ? "/tex" + t.GetWidth() + "x" + t.GetHeight() : "/notex")).ToArray();
                report.Add(new { part, placeholder = holder.FindChild("placeholder", true, false) is not null, meshes });
                holder.QueueFree();
                // The visible meshes of the placed parts that draw through an additive surface override (a colour changer's glow plane): a shroud or hull in this list is drawn as nothing.
                var additive = Editor.Scene.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                    .Where(m => m.IsVisibleInTree() && m.GetSurfaceOverrideMaterial(0) is BaseMaterial3D { BlendMode: BaseMaterial3D.BlendModeEnum.Add })
                    .Select(m => m.Name.ToString()).ToArray();
                report.Add(new { part = file, placedAdditiveMeshes = additive });
                Shot("editor-part-" + file + "-b.png");
            });
        }
    }

    private void AddPartModsScript()
    {
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-shots") is { } shotNames)
        {
            AddPartShotsScript(shotNames);
            return;
        }
        if (RoundTripPhase == "resume")
        {
            AddRoundTripResumeScript(); // plan 1644 (EditorCheck.ModCareer.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-career") is not null)
        {
            AddModCareerScript(); // plan 1639 (EditorCheck.ModCareer.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-menu-tab") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddMechJebMenuTabScript(); // plan 2028 (EditorCheck.MechJebTab.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-flight-computers") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddFlightComputersScript(); // plan 1642 (EditorCheck.FlightComputers.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-scansat-windows") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddScansatWindowsScript(); // plan 1684 (EditorCheck.ModWindows.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-eve-config") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddEveConfigScript(); // plan 2020 (EditorCheck.ModWindows.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kis-editor-ui") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddKisEditorUiScript(); // plan 2132 (EditorCheck.ModParts.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-part-sweep") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddModPartSweepScript(); // plan 1687 (EditorCheck.ModParts.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-part-flight") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddModPartFlightScript(); // plan 1863 (EditorCheck.ModPartFlight.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-tweakscale") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddTweakScaleScript(); // plan 1753 (EditorCheck.TweakScale.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-tweakscale-stack") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddTweakScaleStackScript(); // plan 1776 (EditorCheck.TweakScale.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-tweakscale-attach") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddTweakScaleAttachScript(); // plan 1804 (EditorCheck.TweakScale.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-tweakscale-hand") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddTweakScaleHandAttachScript(); // plan 1806 (EditorCheck.TweakScale.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-procparts") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddProcPartsScript(); // plan 1865 (EditorCheck.ProceduralParts.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-fairings") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddProcFairingsScript(); // EditorCheck.ProceduralFairings.cs
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-window-sweep") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddModWindowSweepScript(); // plan 1684 (EditorCheck.ModWindows.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-ugui-panels") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddUguiPanelsScript(); // docs/plans/2026-ugui-panel-size.md (EditorCheck.ModWindows.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-aero-fly") is not null)
        {
            OpenAndWait(CraftFacility.Sph);
            AddAeroFlyScript(); // plan 1673 (EditorCheck.AeroWindows.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-aero-windows") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddAeroWindowsScript(); // plan 1652 (EditorCheck.AeroWindows.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-launcher-toggle") is not null)
        {
            AddLauncherToggleScript(); // plan 2053 (EditorCheck.ModScenes.cs): a clean hub start, real clicks only
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-button-lifecycle") is not null)
        {
            AddModButtonLifecycleScript(); // plan 2024 (EditorCheck.ModScenes.cs): starts in the hub; the editor and the flight are its own steps
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-tac") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddLifeSupportScript(); // plan 2313 (EditorCheck.LifeSupport.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-category-filters") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddCategoryFiltersScript(); // plan 2158 (EditorCheck.ModScenes.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-editor-limits") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddEditorLimitsScript(); // plan 2340 (EditorCheck.ModScenes.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-scene-toolbar") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddModSceneToolbarScript(); // plan 1620 (EditorCheck.ModScenes.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-ker-windows") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddKerWindowsScript(); // plan 2069 (EditorCheck.KerWindows.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-kpbs-mesh") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddKpbsMeshScript(); // plan 1763 (EditorCheck.ModMesh.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-depthmask") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddDepthMaskScript(); // plan 1788 (EditorCheck.DepthMask.cs)
            return;
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-dll-slider") is not null)
        {
            OpenAndWait(CraftFacility.Vab);
            AddDllSliderScript(); // plan 1619 (EditorCheck.DllFields.cs)
            return;
        }
        var parts = PartCatalogue.FromDatabase(ConfigDatabase.ForInstall(_installPath)).Catalogue.Parts
            .Where(p => p.SourceNode.SourceFile is { } s && s.IndexOf('/') > 0
                        && !s.StartsWith("Squad/", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("SquadExpansion/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        _report["modParts"] = parts.Count;
        if (parts.Count == 0)
            return;
        var counts = parts.Select(p => p.SourceNode.SourceFile!.Split('/')[0]).Distinct().ToDictionary(f => f, _ => new FolderCount(), StringComparer.Ordinal);
        _report["partsCycled"] = Math.Min(parts.Count, _partModsLimit);
        parts = parts.Take(_partModsLimit).ToList();
        _report["perFolder"] = counts;
        OpenAndWait(CraftFacility.Vab);
        foreach (var part in parts)
        {
            var folder = part.SourceNode.SourceFile!.Split('/')[0];
            var count = counts[folder];
            var name = part.Name;
            var before = 0;
            Do(() =>
            {
                count.Parts++;
                if (part.SourceNode.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } v && v[0].Trim().StartsWith("ModuleB9", StringComparison.Ordinal)))
                    count.PartsWithB9SwitchModule++;
                Editor.Clear();
                before = Editor.Models.Textures.UnresolvedCount;
                if (part.HiddenFromCatalogue)
                    count.Hidden++; // category none: the catalogue does not list it (as for the stock parts of that kind)
                else if (ListedUnderItsCategory(part))
                    count.Listed++;
                else
                    count.Problems.Add(name + ": not listed in the catalogue");
                Editor.Placement.Pick(part);
            });
            Do(() =>
            {
                var placed = Editor.Draft.Entries.Count == 1 && Editor.Draft.Entries[0].PartName == name && !Editor.Placement.Placing;
                if (placed)
                    count.Placed++;
                else if (Periapsis.Sim.Craft.EditorCompoundLink.IsCompound(part))
                    count.CompoundNotRoot++; // plan 1638: a strut or fuel line needs a part to start on (plan 336), so a pick on an empty draft holds it
                else
                    count.Problems.Add(name + ": a pick did not place it as the root");
                var holder = Editor.Models.Instance(name, false);
                var placeholder = holder.FindChild("placeholder", true, false) is not null;
                var meshes = EditorPartModels.Meshes(holder).Count();
                if ((placeholder || meshes == 0) && ModelNeedsAbsentFolder(part) is { } absent)
                {
                    count.MissingDependency++; // plan 1638: its model lives in a mod this install lacks (DMagic's storage-system parts)
                    count.Problems.Add(name + ": its model is in the absent folder " + absent);
                }
                else if (placeholder || meshes == 0)
                {
                    count.Placeholders++;
                    count.Problems.Add(name + ": " + (placeholder ? "the model is the placeholder box" : "the model has no mesh"));
                }
                else
                {
                    count.ModelsBuilt++;
                }
                holder.QueueFree();
                var unresolved = Editor.Models.Textures.UnresolvedCount - before;
                count.UnresolvedTextures += unresolved;
                if (unresolved > 0)
                    count.Problems.Add(name + ": " + unresolved + " texture reference(s) not resolved");
            });
        }
        Do(() =>
        {
            foreach (var (folder, count) in counts)
            {
                Check(count.Placed + count.CompoundNotRoot == count.Parts, $"{folder}: {count.Placed} of {count.Parts} parts placed ({count.CompoundNotRoot} compound parts held, never a root)");
                Check(count.Placeholders == 0, $"{folder}: {count.Placeholders} parts drew the placeholder");
                Check(count.UnresolvedTextures == 0, $"{folder}: {count.UnresolvedTextures} texture references unresolved");
                Check(count.Listed + count.Hidden == count.Parts, $"{folder}: {count.Listed} listed and {count.Hidden} unlisted (category none) of {count.Parts} parts");
            }
            _report["missingAssets"] = counts.Values.Sum(c => c.Placeholders + c.UnresolvedTextures);
            // Plan 1638: the mod exceptions of the run, grouped by type and site (the whole trace of each group's first is in the log).
            if (Periapsis.Sim.World.ExternalModules.Provider is Periapsis.ModHost.Native.NativeModuleProvider native)
            {
                _report["modLogLines"] = native.Digest.Total;
                _report["modErrorLines"] = native.ErrorLines;
                _report["modLogGroups"] = native.Digest.Groups.Select(g => new { g.Count, g.Type, g.Site, g.ModFrame }).ToList();
            }
            Editor.Clear();
        });

        if (_partModsB9)
        {
            AddB9ModsScript();
            return;
        }
        if (!counts.ContainsKey("FuelTanksPlus"))
            return;
        // A stack of the pack's own parts, built through the same catalogue picks and snaps as a player's, then launched.
        var stack = _partModsStack?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? new[] { "TPcone1m1", "TPtank1mL05625", "TPdecoupler1m", "TPtank1mL03750-Nuke", "TPtank1m0mA", "probeStackSmall" };
        Do(() =>
        {
            Editor.Clear();
            PickFromCatalogue(stack[0]);
            Check(Editor.Draft.Entries.Count == 1, "the cone must go on as the root");
        });
        for (var i = 1; i < stack.Length; i++)
        {
            var index = i;
            Place("stack " + stack[i], stack[i],
                () => NodeWorld(index - 1, "node_stack_bottom") - NodeLocal(Editor.PartCatalogue, stack[index], "node_stack_top"), () => Front,
                text => Check(text.StartsWith($"candidate={Editor.Draft.Entries[index - 1].EntryId}/node_stack_bottom<-node_stack_top"), "the part must snap to the bottom node above it: " + text));
        }
        Do(() =>
        {
            _report["stackParts"] = Editor.Draft.Entries.Count;
            Check(Editor.Draft.Entries.Count == stack.Length, $"the stack must hold {stack.Length} parts, holds {Editor.Draft.Entries.Count}");
            // A launch the editor refuses never leaves the building, and the wait below would then run to the wall-clock guard: name the refusal instead.
            Check(Editor.CrewLaunchRefusal() is null && Editor.LaunchRefusal() is null, "the stack must be launchable: " + (Editor.CrewLaunchRefusal() ?? Editor.LaunchRefusal()));
            Shot("editor-part-mods-stack.png");
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 6.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            IReadOnlyList<Node3D> nodes = Flight.Vessel?.PartNodes ?? new List<Node3D>();
            var placeholders = nodes.Count(n => n.FindChild("placeholder", true, false) is not null);
            _report["launchedParts"] = nodes.Count;
            _report["launchedPlaceholders"] = placeholders;
            // Plan 637: a part under the cursor is drawn with the hover highlight (a cyan overlay), which the first picture of plan 629 mistook for a texture fault.
            _report["launchedMeshesWithOverlay"] = nodes.Sum(n => n.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Count(m => m.MaterialOverlay is not null));
            _report["launchedVisibleMeshes"] = nodes.Select(n => n.Name + ": " + string.Join(",", n.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Where(m => m.IsVisibleInTree()).Select(m => m.Name + "/" + (m.GetSurfaceOverrideMaterial(0) ?? m.Mesh?.SurfaceGetMaterial(0))?.ResourceName))).ToArray();
            _report["launchedLanded"] = session.IsLanded;
            _report["launchedMassKg"] = session.PrimaryPhysics?.Mass ?? double.NaN;
            Check(session.VesselCount == 1 && session.IsLanded, "the stack must stand on the pad");
            Check(nodes.Count == stack.Length, $"the launch must stand {stack.Length} parts, got {nodes.Count}");
            Check(placeholders == 0, $"{placeholders} launched parts drew the placeholder");
        });
        // The cursor still sits where the stack is on screen after the editor's last click: move it off the vessel so no part is highlighted in the picture.
        Do(() => FlowCheckInput.Motion(View, new Vector2(40, 600)));
        Add(() => _stepSeconds > 1.0);
        Do(() =>
        {
            IReadOnlyList<Node3D> nodes = Flight!.Vessel?.PartNodes ?? new List<Node3D>();
            var over = nodes.Sum(n => n.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Count(m => m.MaterialOverlay is not null));
            _report["meshesWithOverlayAtPicture"] = over;
            Check(over == 0, $"{over} meshes still carry an overlay (hover highlight) at the picture");
            Shot("editor-part-mods-pad.png");
        });
    }

    private bool ListedUnderItsCategory(PartDefinition part)
    {
        Editor.Catalogue.SelectCategory(PartCatalogueQuery.CategoryOf(part));
        return Editor.Catalogue.ListedPartNames.Contains(part.Name);
    }
}
