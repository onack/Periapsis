// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>editor-variants</c> scenario (plan 380): part variants chosen through the right-click part window, as a player does. A stack with the twin-bell engine: the window lists its variants,
/// the single bell shows its objects and moves the tank under it, back again; a fuel tank through its colours (the base, white, black and white, grey and orange: the drawn texture is each
/// variant's file); the Terrier's shroud, truss and bare; a symmetry pair that switches together; structural parts (a coupler, an adapter, a large tank). The craft is saved
/// (<c>selectedVariant</c> in the file), loaded back, launched (the flight draws the same objects and texture), and the stock Ariane 5 (single-bell engines, ESA tanks) loaded with its
/// own variants. Arguments as for <c>editor</c> (no <c>-compare</c>). Writes <c>harness-editor-variants.json</c>, <c>editor-variants-*.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>The part variants scenario (plan 380, <c>EditorCheck.Variants.cs</c>).</summary>
    public const string VariantsScenario = "editor-variants";

    private bool _variantsMode;
    private Texture2D? _whiteTexture;
    private string _vTank = "", _vEngine = "", _vBelow = "";
    private readonly Dictionary<string, object?> _variantsReport = new();

    private const string Poodle = "liquidEngine2-2_v2";

    private PartDefinition Def(string name) => Editor.PartCatalogue.ByName[name];

    private AttachmentNode VNode(string part, string key, string? variant = null) => Def(part).WithVariant(variant).GetAttachmentNodes().First(n => n.Key == key);

    private int IndexOfEntry(string entryId) => Editor.Draft.Entries.ToList().FindIndex(e => e.EntryId == entryId);

    private string? SelectedOf(string entryId) => Editor.Draft.Entries.First(e => e.EntryId == entryId).LaunchSettings?.SelectedVariant;

    private void VAim(string entryId, double distance = 7.0)
    {
        var frames = Editor.Scene.Frames;
        var target = Editor.Draft.Entries.First(e => e.EntryId == entryId).AssemblyPose.Position;
        target += new Vec3(0, -distance * 0.15, 0);
        var position = target + new Vec3(distance * 0.55, distance * 0.12, distance * 0.8);
        Editor.Scene.Camera.SetFreeView(frames.ToGodot(position), frames.ToGodot(target));
        Editor.Scene.Camera.Pose();
    }

    private void PressVariant(string entryId, string variant)
    {
        var windows = Editor.PartWindows;
        if (windows.Find(entryId) is null)
            Check(windows.Open(entryId, new Vector2(40, 140)) == "opened", $"the window of {entryId} must open");
        var chosen = windows.Find(entryId)?.ChooseVariant(variant) ?? false;
        Check(chosen, $"the window of {entryId} must list the variant {variant}: it lists {string.Join(",", windows.Find(entryId)?.VariantNames ?? Array.Empty<string>())}");
    }

    private bool? ObjectShown(string entryId, string objectName)
    {
        var holder = Editor.Scene.HolderAt(IndexOfEntry(entryId));
        return holder is null ? null : GodotClipTree.Find(holder, objectName)?.Visible;
    }

    private static HashSet<Texture2D> AlbedoTextures(Node root)
    {
        var set = new HashSet<Texture2D>();
        foreach (var mesh in EditorPartModels.Meshes(root))
        {
            for (var i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
            {
                if (mesh.GetActiveMaterial(i) is StandardMaterial3D { AlbedoTexture: { } t })
                    set.Add(t);
            }
        }
        return set;
    }

    private Texture2D? FileTexture(string gameDataRelative)
    {
        var full = Path.Combine(_installPath, "GameData", gameDataRelative.Replace('/', Path.DirectorySeparatorChar));
        return Editor.Models.Textures.Get(Path.GetDirectoryName(full)!, Path.GetFileName(full));
    }

    private static bool SameImage(Texture2D a, Texture2D b)
    {
        var ia = a.GetImage();
        var ib = b.GetImage();
        return ia is not null && ib is not null && ia.GetWidth() == ib.GetWidth() && ia.GetHeight() == ib.GetHeight() && ia.GetData().SequenceEqual(ib.GetData());
    }

    private bool Draws(string entryId, string gameDataRelative)
    {
        var expected = FileTexture(gameDataRelative);
        var holder = Editor.Scene.HolderAt(IndexOfEntry(entryId));
        return expected is not null && holder is not null && AlbedoTextures(holder).Contains(expected);
    }

    private double GapBetween(string parent, string parentPart, string child, string childPart)
    {
        var p = Editor.Draft.Entries.First(e => e.EntryId == parent);
        var c = Editor.Draft.Entries.First(e => e.EntryId == child);
        var pw = p.AssemblyPose.TransformPoint(EditorPlacement.Position(VNode(parentPart, "node_stack_bottom", p.LaunchSettings?.SelectedVariant)));
        var cw = c.AssemblyPose.TransformPoint(EditorPlacement.Position(VNode(childPart, "node_stack_top", c.LaunchSettings?.SelectedVariant)));
        return (pw - cw).Magnitude;
    }

    private void Stack(string rootPart, string? secondPart, string? thirdPart)
    {
        Editor.Placement.Cancel();
        Editor.PartWindows.CloseAll();
        Editor.Draft.Clear();
        var draft = Editor.Draft;
        _vTank = draft.PlaceRoot(rootPart, Def(rootPart).MassTonnes);
        _vEngine = "";
        _vBelow = "";
        if (secondPart is not null)
            _vEngine = draft.Attach(_vTank, VNode(rootPart, "node_stack_bottom"), secondPart, VNode(secondPart, "node_stack_top"), Def(secondPart).MassTonnes);
        if (thirdPart is not null && _vEngine.Length > 0)
            _vBelow = draft.Attach(_vEngine, VNode(secondPart!, "node_stack_bottom"), thirdPart, VNode(thirdPart, "node_stack_top"), Def(thirdPart).MassTonnes);
        Editor.Scene.Rebuild(draft);
    }

    private void AddVariantsScript()
    {
        if (_shroud775 is not null)
        {
            AddShroud775();
            Do(Finish);
            return;
        }
        OpenAndWait(CraftFacility.Vab);
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-variants-part") is { Length: > 0 } sweepPart)
        {
            AddPartVariantSweepScript(sweepPart);
            return;
        }
        Do(() => _report["variants"] = _variantsReport);

        // 1. The twin-bell engine under a tank, a small tank under the engine.
        Do(() =>
        {
            Stack("fuelTank", Poodle, "fuelTankSmall");
            VAim(_vEngine, 13);
        });
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            Check(Editor.PartWindows.Open(_vEngine, new Vector2(40, 140)) == "opened", "the engine's window must open");
            var names = Editor.PartWindows.Find(_vEngine)!.VariantNames;
            _variantsReport["poodleOptions"] = names.ToArray();
            Check(names.SequenceEqual(new[] { "DoubleBell", "SingleBell" }), "the twin-bell engine window lists DoubleBell and SingleBell: " + string.Join(",", names));
            _variantsReport["poodleDoubleShroud1"] = ObjectShown(_vEngine, "Shroud1");
            Check(ObjectShown(_vEngine, "Shroud1") == true && ObjectShown(_vEngine, "Shroud2") == false, "the default twin bell shows Shroud1 and hides Shroud2");
            _variantsReport["gapDouble"] = GapBetween(_vEngine, Poodle, _vBelow, "fuelTankSmall");
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("editor-variants-poodle-double.png"));
        Do(() => PressVariant(_vEngine, "SingleBell"));
        Add(() => _stepSeconds > 0.8);
        Do(() =>
        {
            Check(SelectedOf(_vEngine) == "SingleBell", "the draft keeps SingleBell");
            Check(ObjectShown(_vEngine, "Shroud2") == true && ObjectShown(_vEngine, "Shroud1") == false && ObjectShown(_vEngine, "EngineFixed") == false, "the single bell shows Shroud2 and hides Shroud1 and EngineFixed");
            var gap = GapBetween(_vEngine, Poodle, _vBelow, "fuelTankSmall");
            _variantsReport["gapSingle"] = gap;
            Check(gap < 1e-6, $"the tank under the engine must still be on the engine's moved bottom node, gap {gap}");
            var below = Editor.Draft.Entries.First(e => e.EntryId == _vBelow).AssemblyPose.Position;
            var engine = Editor.Draft.Entries.First(e => e.EntryId == _vEngine).AssemblyPose.Position;
            _variantsReport["tankBelowEngineMetres"] = engine.Y - below.Y;
            VAim(_vEngine, 13);
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("editor-variants-poodle-single.png"));
        Do(() => PressVariant(_vEngine, "DoubleBell"));
        Add(() => _stepSeconds > 0.8);
        Do(() =>
        {
            Check(SelectedOf(_vEngine) is null, "the default is kept as no selection");
            Check(GapBetween(_vEngine, Poodle, _vBelow, "fuelTankSmall") < 1e-6, "back on the twin bell the tank is back on the node");
            Check(Math.Abs((double)_variantsReport["gapDouble"]!) < 1e-6, "the gap before was zero");
        });

        // 2. The fuel tank through its colours: the drawn texture is each variant's file.
        Do(() =>
        {
            Stack("fuelTank", null, null);
            VAim(_vTank, 6);
        });
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            Check(Editor.PartWindows.Open(_vTank, new Vector2(40, 140)) == "opened", "the tank's window must open");
            var names = Editor.PartWindows.Find(_vTank)!.VariantNames;
            _variantsReport["tankOptions"] = names.ToArray();
            Check(names.SequenceEqual(new[] { "Base", "BlackAndWhite", "White", "GrayAndOrange" }), "the tank window lists the base and three colours: " + string.Join(",", names));
            Check(Draws(_vTank, "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_D"), "the default tank (the base) draws its own texture");
        });
        Add(() => _stepSeconds > 0.3);
        Do(() => Shot("editor-variants-tank-base.png"));
        foreach (var (variant, file) in new[]
        {
            ("White", "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_W"),
            ("BlackAndWhite", "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_BW"),
            ("GrayAndOrange", "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_O"),
        })
        {
            Do(() => PressVariant(_vTank, variant));
            Add(() => _stepSeconds > 0.6);
            Do(() =>
            {
                Check(SelectedOf(_vTank) == variant, $"the draft keeps {variant}");
                var drawn = Draws(_vTank, file);
                _variantsReport["tank_" + variant + "_drawsFile"] = drawn;
                Check(drawn, $"the {variant} tank must draw {file}");
                Check(!Draws(_vTank, "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_D"), $"the {variant} tank no longer draws the base texture");
            });
            Add(() => _stepSeconds > 0.3);
            Do(() => Shot("editor-variants-tank-" + variant.ToLowerInvariant() + ".png"));
        }
        Do(() => PressVariant(_vTank, "Base"));
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            Check(SelectedOf(_vTank) is null, "the base is the default: no selection is kept");
            Check(Draws(_vTank, "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_D"), "back on the base the tank draws its own texture");
        });

        // 3. The Terrier: its shroud, truss and bare variants show different objects.
        Do(() =>
        {
            Stack("fuelTankSmall", "liquidEngine3_v2", "fuelTankSmall");
            VAim(_vEngine, 7);
        });
        Add(() => _stepSeconds > 0.6);
        foreach (var variant in new[] { "Shroud", "TrussMount", "Bare" })
        {
            Do(() => PressVariant(_vEngine, variant));
            Add(() => _stepSeconds > 0.8);
            Do(() =>
            {
                var holder = Editor.Scene.HolderAt(IndexOfEntry(_vEngine))!;
                var shown = Def("liquidEngine3_v2").Variants!.Active(variant).GameObjects.Where(g => GodotClipTree.Find(holder, g.Key) is not null)
                    .Select(g => g.Key + "=" + (GodotClipTree.Find(holder, g.Key)!.Visible ? "shown" : "hidden")).ToArray();
                _variantsReport["terrier_" + variant] = shown;
                foreach (var pair in Def("liquidEngine3_v2").Variants!.Active(variant).GameObjects)
                {
                    if (ObjectShown(_vEngine, pair.Key) is { } actual && !pair.Value)
                        Check(!actual, $"the Terrier {variant} hides {pair.Key}");
                }
            });
            Add(() => _stepSeconds > 0.3);
            Do(() => Shot("editor-variants-terrier-" + variant.ToLowerInvariant() + ".png"));
        }

        // 4. A symmetry pair switches together.
        Do(() =>
        {
            Editor.Placement.Cancel();
            Editor.PartWindows.CloseAll();
            Editor.Draft.Clear();
            var a = Editor.Draft.PlaceFree("fuelTankSmall", new Pose(new Vec3(-1.6, 0, 0), Quat.Identity), Def("fuelTankSmall").MassTonnes);
            var b = Editor.Draft.PlaceFree("fuelTankSmall", new Pose(new Vec3(1.6, 0, 0), Quat.Identity), Def("fuelTankSmall").MassTonnes);
            Editor.Draft.FormGroup(new[] { a, b });
            _vTank = a;
            _vBelow = b;
            Editor.Scene.Rebuild(Editor.Draft);
            VAim(a, 8);
        });
        Add(() => _stepSeconds > 0.5);
        Do(() =>
        {
            Check(Editor.PartWindows.Open(_vTank, new Vector2(40, 140)) == "opened", "the pair's window opens");
            Check(PartWindowModel.BuildEditor(Editor.Draft, _vTank, Def("fuelTankSmall"), "Tank").Note == "Applies to 1 symmetry part", "the pair's window says it applies to the other tank");
        });
        Do(() => PressVariant(_vTank, "GrayAndOrange"));
        Add(() => _stepSeconds > 0.7);
        Do(() =>
        {
            Check(SelectedOf(_vTank) == "GrayAndOrange" && SelectedOf(_vBelow) == "GrayAndOrange", "both tanks of the symmetry pair keep GrayAndOrange");
            Check(Draws(_vTank, "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_O") && Draws(_vBelow, "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_O"), "both tanks of the pair draw the grey and orange texture");
            _variantsReport["symmetryBothSwitched"] = true;
        });
        Add(() => _stepSeconds > 0.3);
        Do(() => Shot("editor-variants-symmetry.png"));

        // 5. Structural parts: a large tank by objects, a coupler and an adapter by texture.
        Do(() =>
        {
            Stack("Rockomax32_BW", "Decoupler_3", "adapterLargeSmallBi");
            VAim(_vEngine, 9);
        });
        Add(() => _stepSeconds > 0.6);
        Do(() => PressVariant(_vTank, "ESA"));
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            Check(SelectedOf(_vTank) == "ESA", "the large tank keeps ESA");
            var shown = Def("Rockomax32_BW").Variants!.Active("ESA").GameObjects.Where(g => g.Value).Select(g => g.Key).ToArray();
            _variantsReport["rockomaxEsaShows"] = shown;
            foreach (var pair in Def("Rockomax32_BW").Variants!.Active("ESA").GameObjects)
            {
                if (ObjectShown(_vTank, pair.Key) is { } actual)
                    Check(actual == pair.Value, $"the ESA tank: {pair.Key} must be {(pair.Value ? "shown" : "hidden")}");
            }
        });
        Do(() => PressVariant(_vEngine, "YellowAndWhite"));
        Do(() => PressVariant(_vBelow, "Orange"));
        Add(() => _stepSeconds > 0.7);
        Do(() =>
        {
            Check(SelectedOf(_vEngine) == "YellowAndWhite", "the coupler keeps YellowAndWhite (its own variant; the base is the default)");
            var yellow = Def("Decoupler_3").Variants!.Active("YellowAndWhite").TextureNodes.First().MainTextureUrl!;
            Check(Draws(_vEngine, yellow), "the yellow coupler draws " + yellow);
            Check(SelectedOf(_vBelow) == "Orange", "the adapter keeps Orange");
            var orange = Def("adapterLargeSmallBi").Variants!.Active("Orange").TextureNodes.First().MainTextureUrl!;
            Check(Draws(_vBelow, orange), "the orange adapter draws " + orange);
            _variantsReport["adapterOrangeFile"] = orange;
        });
        Add(() => _stepSeconds > 0.3);
        Do(() => Shot("editor-variants-structural.png"));

        AddB9SwitchScript();
        AddNodeSetScript(); // plan 753

        // 6. The stock Ariane 5 loads with the variants its file saves, and the engines hang where its file put them.
        Do(() =>
        {
            Editor.PartWindows.CloseAll();
            var path = Path.Combine(_installPath, "Ships", "VAB", "Ariane 5.craft");
            Check(Editor.LoadFile(path), "the Ariane 5 must load");
        });
        Add(() => _stepSeconds > 0.8);
        Do(() =>
        {
            var chosen = Editor.Draft.Entries.Where(e => e.LaunchSettings?.SelectedVariant is not null).Select(e => e.PartName + "=" + e.LaunchSettings!.Value.SelectedVariant).ToArray();
            _variantsReport["ariane5Selected"] = chosen;
            var single = Editor.Draft.Entries.FirstOrDefault(e => e.PartName == Poodle && e.LaunchSettings?.SelectedVariant == "SingleBell");
            Check(single.EntryId is not null, "the Ariane 5's single-bell engine loads as SingleBell");
            if (single.EntryId is not null)
            {
                Check(ObjectShown(single.EntryId, "Shroud2") == true && ObjectShown(single.EntryId, "Shroud1") == false, "the Ariane's single bell is drawn as one");
                var child = Editor.Draft.Entries.FirstOrDefault(e => e.ParentEntryId == single.EntryId && e.ParentNodeKey == "node_stack_bottom");
                if (child.EntryId is not null)
                {
                    var childDef = Def(child.PartName);
                    var parentNode = single.AssemblyPose.TransformPoint(EditorPlacement.Position(VNode(Poodle, "node_stack_bottom", "SingleBell")));
                    var childNode = child.AssemblyPose.TransformPoint(EditorPlacement.Position(childDef.WithVariant(child.LaunchSettings?.SelectedVariant).GetAttachmentNodes().First(n => n.Key == child.ChildNodeKey)));
                    _variantsReport["ariane5SingleBellGapMetres"] = (parentNode - childNode).Magnitude;
                    Check((parentNode - childNode).Magnitude < 0.01, $"the part under the Ariane's single bell sits on the moved node, gap {(parentNode - childNode).Magnitude:F4} m");
                }
                VAim(single.EntryId, 12);
            }
            var esa = Editor.Draft.Entries.Count(e => e.LaunchSettings?.SelectedVariant == "ESA");
            _variantsReport["ariane5EsaTanks"] = esa;
            Check(esa > 0, "the Ariane 5's ESA tanks load as ESA");
        });
        Add(() => _stepSeconds > 0.5);
        Do(() => Shot("editor-variants-ariane5.png"));
        Do(() => Editor.FrameDraft());
        Add(() => _stepSeconds > 0.3);
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Shot("editor-variants-ariane5-whole.png");
        });

        // 7. Save, load back, launch: a craft with the single bell and a white tank.
        Do(() =>
        {
            Editor.Placement.Cancel();
            Stack("fuelTank", Poodle, "fuelTankSmall");
            Editor.PartWindows.Open(_vEngine, new Vector2(40, 140));
            PressVariant(_vEngine, "SingleBell");
            Editor.PartWindows.Open(_vTank, new Vector2(300, 140));
            PressVariant(_vTank, "White");
            Editor.PartWindows.CloseAll();
        });
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            var path = Editor.Save("Variants harness");
            _variantsReport["savedCraft"] = path;
            var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
            Check(text.Contains("selectedVariant = SingleBell") && text.Contains("selectedVariant = White"), "the saved craft must carry both selectedVariant values");
            Editor.Placement.Cancel();
            Editor.Draft.Clear();
            Editor.Scene.Rebuild(Editor.Draft);
            Check(path is not null && Editor.LoadFile(path), "the saved craft must load back");
        });
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            var engine = Editor.Draft.Entries.First(e => e.PartName == Poodle);
            var tank = Editor.Draft.Entries.First(e => e.PartName == "fuelTank");
            Check(engine.LaunchSettings?.SelectedVariant == "SingleBell" && tank.LaunchSettings?.SelectedVariant == "White", "the loaded craft keeps both choices");
            Check(ObjectShown(engine.EntryId, "Shroud2") == true, "the loaded single bell is drawn as one");
            Check(Draws(tank.EntryId, "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_W"), "the loaded white tank draws the white texture");
            VAim(engine.EntryId, 8);
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("editor-variants-loaded.png"));
        Do(() =>
        {
            _whiteTexture = FileTexture("Squad/Parts/FuelTank/Size1_Tanks/125Tanks_W");
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 4.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            var chosen = session.World.Vessels[0].SelectedVariants;
            _variantsReport["flightSelected"] = chosen?.Select(p => p.Key + "=" + p.Value).ToArray();
            var vessel = Flight.Vessel!;
            var engineIndex = -1;
            var tankIndex = -1;
            for (var i = 0; i < vessel.PartNodes.Count; i++)
            {
                var name = vessel.PartDefinitionAt(i)?.Name;
                if (name == Poodle) engineIndex = i;
                if (name == "fuelTank") tankIndex = i;
            }
            Check(engineIndex >= 0 && tankIndex >= 0, "the launched craft has the engine and the tank");
            if (engineIndex < 0 || tankIndex < 0)
                return;
            var engineNode = vessel.PartNodes[engineIndex];
            _variantsReport["flightShroud2Shown"] = GodotClipTree.Find(engineNode, "Shroud2")?.Visible;
            _variantsReport["flightShroud1Shown"] = GodotClipTree.Find(engineNode, "Shroud1")?.Visible;
            Check(GodotClipTree.Find(engineNode, "Shroud2")?.Visible == true && GodotClipTree.Find(engineNode, "Shroud1")?.Visible == false, "in flight the engine is drawn as a single bell");
            var white = _whiteTexture;
            // (The flight head has its own texture cache, so the image is compared by its pixels.)
            Check(white is not null && AlbedoTextures(vessel.PartNodes[tankIndex]).Any(t => SameImage(t, white)), "in flight the tank draws the white texture");
        });
    }

    /// <summary>
    /// <c>editor-variants -variants-part &lt;part&gt; [-variants-below &lt;part&gt;] [-variants-above &lt;part&gt;]</c> with <c>-install</c> naming an install that holds the part (a mod's own part, config only):
    /// the part is placed as the root, its catalogue row recorded (title, mass, modules, attach nodes), a stock part is attached on its first and on its last attach node (the
    /// defaults <c>fuelTank</c> below and <c>mk1pod_v2</c> above are tried on both ends), then every variant is chosen through the part window: the draft keeps the choice, the
    /// drawn albedo set holds the variant's <c>mainTextureURL</c> picture (any extension the resolver finds) and none of the base's, and a picture is taken. A variant whose
    /// texture file cannot be loaded fails the check (the negative case: the picture would silently stay the base's). Report: <c>partVariantSweep</c>; pictures <c>editor-variants-part-*.png</c>.
    /// </summary>
    private void AddPartVariantSweepScript(string part)
    {
        var rows = new Dictionary<string, object?>();
        _report["partVariantSweep"] = rows;
        PartDefinition? def = null;
        Do(() =>
        {
            if (!Editor.PartCatalogue.ByName.TryGetValue(part, out def))
            {
                var db = Periapsis.Data.Content.ConfigDatabase.ForInstall(_installPath);
                var files = db.Files.Where(f => f.RelativePath.Contains(part, StringComparison.OrdinalIgnoreCase)).Select(f => f.RelativePath + " parsed=" + f.Parsed + " error=" + f.Error).ToArray();
                rows["diagFiles"] = files;
                rows["diagNear"] = Editor.PartCatalogue.ByName.Keys.Where(k => k.Contains("gus", StringComparison.OrdinalIgnoreCase)).ToArray();
                rows["diagCount"] = Editor.PartCatalogue.Parts.Count;
            }
            Check(def is not null, $"the part {part} must be in the catalogue");
            if (def is null)
                return;
            rows["title"] = def.Title;
            rows["massTonnes"] = def.MassTonnes;
            rows["category"] = def.Category;
            rows["modules"] = def.SourceNode.Nodes.Where(n => n.Name == "MODULE").Select(n => n.GetValues("name") is { Count: > 0 } v ? v[0] : "").ToArray();
            rows["unsupportedModules"] = def.UnsupportedModules.ToArray();
            rows["attachNodes"] = def.GetAttachmentNodes().Select(n => $"{n.Key} ({n.PosX:0.###},{n.PosY:0.###},{n.PosZ:0.###}) dir ({n.DirX:0.###},{n.DirY:0.###},{n.DirZ:0.###}) size {n.SizeClass}").ToArray();
            rows["variantNames"] = def.Variants?.Options.Select(o => o.Name).ToArray();
            rows["listedInCatalogue"] = !def.HiddenFromCatalogue && ListedUnderItsCategory(def);
            Check(def.Variants is not null, "the part carries variants");
            Stack(part, null, null);
            VAim(_vTank, 3);
        });
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            // Both ends: a stock tank under the part's last node, a stock pod over its first.
            var nodes = def!.GetAttachmentNodes();
            Check(nodes.Count >= 2, "the part has two attach nodes: " + nodes.Count);
            var below = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-variants-below") is { Length: > 0 } b ? b : "fuelTank";
            var above = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-variants-above") is { Length: > 0 } a ? a : "mk1pod_v2";
            foreach (var (label, node, stock, stockNode) in new[]
            {
                ("bottom", nodes.First(n => n.Key == "node_stack_bottom"), below, "node_stack_top"),
                ("top", nodes.First(n => n.Key == "node_stack_top"), above, "node_stack_bottom"),
            })
            {
                var stockDef = Def(stock);
                var stockAt = stockDef.GetAttachmentNodes().First(n => n.Key == stockNode);
                var before = Editor.Draft.Entries.Count;
                var id = Editor.Draft.Attach(_vTank, node, stock, stockAt, stockDef.MassTonnes);
                Check(Editor.Draft.Entries.Count == before + 1, $"{stock} attaches on the part's {label} node");
                var parentEntry = Editor.Draft.Entries.First(e => e.EntryId == _vTank);
                var childEntry = Editor.Draft.Entries.First(e => e.EntryId == id);
                var gap = (parentEntry.AssemblyPose.TransformPoint(EditorPlacement.Position(node)) - childEntry.AssemblyPose.TransformPoint(EditorPlacement.Position(stockAt))).Magnitude;
                rows["gap_" + label] = gap;
                rows["attached_" + label] = stock + " at " + string.Join(",", childEntry.AssemblyPose.Position.ToString());
                Check(gap < 1e-6, $"{stock} sits on the {label} node, gap {gap}");
            }
            Editor.Scene.Rebuild(Editor.Draft);
            VAim(_vTank, 6);
        });
        Add(() => _stepSeconds > 0.6);
        Do(() =>
        {
            Check(Editor.PartWindows.Open(_vTank, new Vector2(40, 140)) == "opened", "the part's window must open");
            rows["windowVariants"] = Editor.PartWindows.Find(_vTank)!.VariantNames.ToArray();
        });
        Add(() => _stepSeconds > 0.3);
        Do(() => Shot("editor-variants-part-attached.png"));
        var baseSet = new HashSet<Texture2D>();
        var seen = new List<(string Name, Texture2D Texture)>();
        foreach (var variant in new[] { "Base", "Black", "Blue", "Green", "Light Blue", "Pink", "White", "Yellow" })
        {
            Do(() => PressVariant(_vTank, variant));
            Add(() => _stepSeconds > 0.7);
            Do(() =>
            {
                var active = def!.Variants!.Active(variant == "Base" ? null : variant);
                var holder = Editor.Scene.HolderAt(IndexOfEntry(_vTank));
                var drawn = holder is null ? new HashSet<Texture2D>() : AlbedoTextures(holder);
                if (variant == "Base")
                {
                    foreach (var t in drawn)
                        baseSet.Add(t);
                    rows["baseDrawnTextures"] = drawn.Count;
                    Check(drawn.Count > 0, "the base draws a texture");
                    return;
                }
                Check(SelectedOf(_vTank) == variant, $"the draft keeps {variant}");
                foreach (var node in active.TextureNodes)
                {
                    var file = FileTexture(node.MainTextureUrl!);
                    rows["variant_" + variant + "_fileLoaded"] = file is not null;
                    Check(file is not null, $"{variant}: the texture file {node.MainTextureUrl} must load");
                    var has = file is not null && drawn.Contains(file);
                    rows["variant_" + variant + "_draws"] = has;
                    Check(has, $"{variant} must draw {node.MainTextureUrl}");
                    Check(!baseSet.Overlaps(drawn), $"{variant} no longer draws the base texture");
                    if (file is not null)
                    {
                        foreach (var (other, tex) in seen)
                            Check(!SameImage(tex, file), $"{variant} and {other} are different pictures");
                        seen.Add((variant, file));
                    }
                }
            });
            Add(() => _stepSeconds > 0.3);
            Do(() => Shot("editor-variants-part-" + variant.ToLowerInvariant().Replace(' ', '-') + ".png"));
        }
        if (FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-variants-flight") is null)
        {
            Do(Finish);
            return;
        }

        // The craft as built (part, tank below, pod above) is launched on the pad: the part must be the one command source (the stock pod above it is a pod, so the test
        // craft below drops it), hold its 100 EC, and its reaction wheel must act on a pitch command and draw charge.
        var flight = new Dictionary<string, object?>();
        rows["flight"] = flight;
        Do(() =>
        {
            Editor.PartWindows.CloseAll();
            Stack(part, "fuelTank", null);
            Editor.Scene.Camera.ClearFreeView();
        });
        Wait(1.0);
        Do(() =>
        {
            _partSweepWatch = true;
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount >= 1 && _stepSeconds > 4.0);
        double ecStart = 0, maxTorque = 0, maxRate = 0;
        Do(() =>
        {
            var session = Flight!.Session!;
            CloseFirstRunNotices();
            var inv = session.World.Vessels[Periapsis.Sim.Presentation.DemoFreePlaySession.PrimaryVesselIndex].Inventory;
            ecStart = inv?.PoolElectricCharge ?? -1;
            flight["parts"] = (session.CaptureFrame().Vessels[0].Parts ?? Array.Empty<RenderPartSnapshot>()).Select(p => p.PartName).ToArray();
            flight["hasControlAuthority"] = session.HasControlAuthority;
            flight["attitudeDynamicsActive"] = session.AttitudeDynamicsActive;
            flight["ecAtStart"] = ecStart;
            flight["ecCapacity"] = inv?.PoolElectricChargeCapacity;
            flight["clampHeld"] = session.IsClampHeld;
            Check(session.HasControlAuthority, "the craft with the part as its only command part is controllable");
            Check(Math.Abs(ecStart - 100) < 1.0, $"the part's 100 EC are in the craft's pool: {ecStart}");
            Flight.ScriptedControls = s => s.CurrentControls with { PitchRate = 0.5, Throttle = 0.0 };
        });
        for (var i = 0; i < 6; i++)
        {
            Wait(0.5);
            Do(() =>
            {
                var session = Flight!.Session!;
                maxTorque = Math.Max(maxTorque, session.LastWheelTorqueBody.Magnitude);
                maxRate = Math.Max(maxRate, session.AngularVelocity.Magnitude);
            });
        }
        Do(() =>
        {
            var session = Flight!.Session!;
            var inv = session.World.Vessels[Periapsis.Sim.Presentation.DemoFreePlaySession.PrimaryVesselIndex].Inventory;
            flight["maxWheelTorque"] = maxTorque;
            flight["maxAngularRate"] = maxRate;
            flight["ecAfter"] = inv?.PoolElectricCharge;
            Check(maxTorque > 1e-6, $"the reaction wheel produced torque on a pitch command: {maxTorque}");
            Shot("editor-variants-part-flight.png");
            Flight.ScriptedControls = null;
        });
        Do(Finish);
    }
}
