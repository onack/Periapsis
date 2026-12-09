// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.ModHost.Native;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 1865, <c>editor-part-mods -mods-procparts</c> (native mod layer on, <c>PERIAPSIS_MODHOST_NATIVE_MODS</c> naming ProceduralParts, an install with
/// <c>GameData/ProceduralParts</c>). A procedural liquid tank (<c>proceduralTankLiquid</c>) is the root of the draft. Its length and diameter fields in the
/// part window are set as a player does (the first slider whose id holds <c>PERIAPSIS_PROCPARTS_LENGTH_FIELD</c> / <c>..._DIAMETER_FIELD</c>, default
/// <c>length</c> and <c>diameter</c>), to <c>PERIAPSIS_PROCPARTS_LENGTH</c> and <c>PERIAPSIS_PROCPARTS_DIAMETER</c> when given (default: three quarters and
/// one half of each slider's range). Read back: the sliders' text, the draft mass, the resource lines (fuel), the drawn mesh bounds before and after. The
/// craft is saved, reloaded and launched; the launched physics mass is written. Pictures: <c>editor-procparts-*.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    private static string ProcPartsFieldName(string envName, string fallback) =>
        System.Environment.GetEnvironmentVariable(envName) is { Length: > 0 } f ? f : fallback;

    private static double? ProcPartsValue(string envName) => double.TryParse(System.Environment.GetEnvironmentVariable(envName),
        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    private void AddProcPartsScript()
    {
        var report = new Dictionary<string, object?>();
        _report["procParts"] = report;
        var entry = "";
        var lengthId = "";
        var diameterId = "";
        var lengthField = ProcPartsFieldName("PERIAPSIS_PROCPARTS_LENGTH_FIELD", "length");
        var diameterField = ProcPartsFieldName("PERIAPSIS_PROCPARTS_DIAMETER_FIELD", "diameter");
        Do(() =>
        {
            Editor.Clear();
            PickFromCatalogue(System.Environment.GetEnvironmentVariable("PERIAPSIS_PROCPARTS_PART") is { Length: > 0 } part ? part : "proceduralTankLiquid"); // plan 2110: the SRB, the decoupler
            Check(Editor.Draft.Entries.Count == 1, "the procedural tank must go on as the root");
            var native = ExternalModules.Provider as NativeModuleProvider;
            report["layerOn"] = native is not null;
            report["addons"] = native?.Loader?.Addons.Select(t => t.FullName).ToArray() ?? Array.Empty<string>();
            report["failures"] = native?.Loader?.Failures.Select(f => f.Assembly + " " + f.Type + ": " + f.Reason).ToArray() ?? Array.Empty<string>();
        });
        Wait(1.0);
        Do(() =>
        {
            entry = Editor.Draft.Entries.Select(e => e.EntryId).FirstOrDefault() ?? "";
            Check(entry.Length > 0 && Editor.PartWindows.Open(entry, new Vector2(40, 120)) == "opened", "the procedural tank's window opens");
            report["massBeforeTonnes"] = Editor.Draft.Entries.FirstOrDefault().MassTonnes;
            report["boundsBefore"] = BoundsText(0);
        });
        Wait(0.4);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(entry);
            var ids = window?.SliderIds ?? Array.Empty<string>();
            report["windowSliders"] = ids.ToArray();
            lengthId = FindSlider(ids, lengthField);
            diameterId = FindSlider(ids, diameterField);
            Check(lengthId.Length > 0 && diameterId.Length > 0, $"the window has the {lengthField} and {diameterField} sliders: " + string.Join(",", ids));
            report["resourcesBefore"] = window?.ResourceLines.Select(l => l.Text).ToArray();
            report["lengthBefore"] = window?.SliderText(lengthId);
            report["diameterBefore"] = window?.SliderText(diameterId);
            Shot("editor-procparts-before.png");
        });
        Wait(0.4);
        Do(() =>
        {
            var window = Editor.PartWindows.Find(entry);
            var lengthSlider = window?.SliderFor(lengthId);
            var diameterSlider = window?.SliderFor(diameterId);
            report["lengthRange"] = lengthSlider is null ? null : new[] { lengthSlider.MinValue, lengthSlider.MaxValue, lengthSlider.Value };
            report["diameterRange"] = diameterSlider is null ? null : new[] { diameterSlider.MinValue, diameterSlider.MaxValue, diameterSlider.Value };
            // Plan 2188: over an unlimited range the window has a typed number beside the slider; the player types there (the typed value is sent as the slider's change).
            var lengthEntry = window?.UnboundedEntryFor(lengthId);
            var diameterEntry = window?.UnboundedEntryFor(diameterId);
            report["lengthTypedEntry"] = lengthEntry is not null;
            report["diameterTypedEntry"] = diameterEntry is not null;
            if (lengthEntry is not null)
                TypeInto(lengthEntry, ProcPartsValue("PERIAPSIS_PROCPARTS_LENGTH") ?? 12.0);
            else if (lengthSlider is not null)
                lengthSlider.Value = ProcPartsValue("PERIAPSIS_PROCPARTS_LENGTH") ?? (lengthSlider.MinValue + 0.75 * (lengthSlider.MaxValue - lengthSlider.MinValue));
            // PERIAPSIS_PROCPARTS_DIAMETER=skip leaves the diameter alone (isolates the length change from the volume limit's second change).
            if (System.Environment.GetEnvironmentVariable("PERIAPSIS_PROCPARTS_DIAMETER") != "skip")
            {
                if (diameterEntry is not null)
                    TypeInto(diameterEntry, ProcPartsValue("PERIAPSIS_PROCPARTS_DIAMETER") ?? 4.0);
                else if (diameterSlider is not null)
                    diameterSlider.Value = ProcPartsValue("PERIAPSIS_PROCPARTS_DIAMETER") ?? (diameterSlider.MinValue + 0.5 * (diameterSlider.MaxValue - diameterSlider.MinValue));
            }
        });
        Wait(1.5); // the redraw follows the change in a later frame (plan 1789)
        Do(() =>
        {
            var window = Editor.PartWindows.Find(entry);
            report["lengthAfter"] = window?.SliderText(lengthId);
            report["diameterAfter"] = window?.SliderText(diameterId);
            report["resourcesAfter"] = window?.ResourceLines.Select(l => l.Text).ToArray();
            report["massAfterTonnes"] = Editor.Draft.Entries.FirstOrDefault().MassTonnes;
            report["boundsAfter"] = BoundsText(0);
            report["generatedAfter"] = GeneratedText();
            Shot("editor-procparts-set.png");
        });
        // Plan 2111: the texture and shape are option choosers: the next arrow steps each to its second option (the chooser reads it back, the shape changes the sliders).
        string? ChoiceIdOf(string field) => Editor.PartWindows.Find(entry)?.ChoiceIds.FirstOrDefault(i => i.EndsWith(":" + field, StringComparison.Ordinal));
        void PressNext(string field)
        {
            var window = Editor.PartWindows.Find(entry);
            var id = ChoiceIdOf(field);
            var button = id is null ? null : window?.ChoiceArrow(id, true);
            Check(button is not null, $"the window has a next arrow for {field}");
            button?.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        }
        string? ChoiceText(string field) => ChoiceIdOf(field) is { } id ? Editor.PartWindows.Find(entry)?.ChoiceFor(id) is { } o ? o.GetItemText(o.Selected) : null : null;
        Do(() =>
        {
            report["choiceIds"] = Editor.PartWindows.Find(entry)?.ChoiceIds.ToArray();
            report["textureBefore"] = ChoiceText("textureSet");
            report["shapeBefore"] = ChoiceText("shapeName");
            PressNext("textureSet");
        });
        Wait(1.0);
        Do(() =>
        {
            report["textureAfter"] = ChoiceText("textureSet");
            Check(report["textureAfter"] as string != report["textureBefore"] as string, "the next arrow changes the texture option");
            PressNext("shapeName");
        });
        Wait(1.5);
        Do(() =>
        {
            report["shapeAfter"] = ChoiceText("shapeName");
            Check(report["shapeAfter"] as string != report["shapeBefore"] as string, "the next arrow changes the shape option");
            report["windowSlidersAfterShape"] = Editor.PartWindows.Find(entry)?.SliderIds.ToArray();
            Shot("editor-procparts-choosers.png");
            Editor.PartWindows.CloseAll();
            Editor.Placement.Cancel();
        });
        // Plan 2182: a resized procedural part picked up is drawn in the hand at its resized shape (the ghost takes the kept module nodes). The placed
        // bounds are read before the pick; the held meshes' world size after it; both must agree.
        Wait(0.5);
        Do(() =>
        {
            report["boundsBeforePick"] = BoundsText(0);
            Aim(Centre(BoundsOf(0)), Front);
            report["grabbed"] = Editor.Placement.PickOff(duplicate: false);
        });
        Wait(0.8);
        Do(() =>
        {
            report["heldMeshesWorldSize"] = HeldSizeText();
            report["heldEntriesWhileHeld"] = Editor.Draft.Entries.Count;
            Shot("editor-procparts-ghost.png");
            Editor.Placement.Cancel();
        });
        Wait(0.8);
        Do(() => report["entriesAfterPickCancel"] = Editor.Draft.Entries.Count);
        // A probe core on the bottom node, as a player stacks one: a craft with nobody aboard is refused at Launch (plan 832).
        Place("stack probe core", "probeCoreOcto_v2", () => NodeWorld(0, "node_stack_bottom") - NodeLocal(Editor.PartCatalogue, "probeCoreOcto_v2", "node_stack_top"), () => Front);
        Wait(0.6);
        Do(() => report["massWithProbeTonnes"] = Editor.Draft.Entries.Select(e => e.MassTonnes).ToArray());
        Wait(0.3);
        Do(() =>
        {
            var path = Editor.Save("ProceduralParts harness");
            var craft = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
            report["savedCraft"] = path;
            report["savedProcPartsLines"] = craft.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("length", StringComparison.OrdinalIgnoreCase)
                || l.Contains("diameter", StringComparison.OrdinalIgnoreCase)).Take(12).ToArray();
            Editor.PartWindows.CloseAll();
            Editor.Placement.Cancel();
            Editor.Draft.Clear();
            Editor.Scene.Rebuild(Editor.Draft);
            Check(path is not null && Editor.LoadFile(path), "the saved craft loads back");
        });
        Wait(0.8);
        Do(() =>
        {
            report["entriesReloaded"] = Editor.Draft.Entries.Count;
            report["massReloadedTonnes"] = Editor.Draft.Entries.Select(e => e.MassTonnes).ToArray();
            report["boundsReloaded"] = BoundsText(0);
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount >= 1 && _stepSeconds > 6.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            report["launchedVessels"] = session.VesselCount;
            report["launchedMassKg"] = session.PrimaryPhysics?.Mass ?? double.NaN;
            Shot("editor-procparts-launched.png");
        });
    }

    /// <summary>Plan 2188: types a value into an unlimited slider's number entry and submits it, as the player's Enter does.</summary>
    private static void TypeInto(Godot.LineEdit entry, double value)
    {
        entry.Text = value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        entry.EmitSignal(Godot.LineEdit.SignalName.TextSubmitted, entry.Text);
    }

    /// <summary>Plan 2182: the world-space size (x, y, z in metres) of the meshes drawn in the hand, as text; "none" when nothing is held.</summary>
    private string HeldSizeText()
    {
        var held = Editor.Scene.InHandHolder;
        if (held is null)
            return "none";
        var sizes = new List<string>();
        void Walk(Godot.Node node)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is Godot.MeshInstance3D mi && mi.Mesh is not null)
                {
                    var local = mi.GetAabb().Size;
                    var b = mi.GlobalTransform.Basis;
                    var world = new Godot.Vector3(local.X * b.X.Length(), local.Y * b.Y.Length(), local.Z * b.Z.Length());
                    sizes.Add($"{mi.Name} {world.X:0.000} x {world.Y:0.000} x {world.Z:0.000}");
                }
                Walk(child);
            }
        }
        Walk(held);
        return sizes.Count == 0 ? "no meshes" : string.Join("; ", sizes.Take(6));
    }

    /// <summary>The first slider of the window whose id is a field of the module and holds the field's name.</summary>
    private static string FindSlider(IEnumerable<string> ids, string field) =>
        ids.FirstOrDefault(i => i.StartsWith(DemoFreePlaySession.ActionExternalFieldPrefix, StringComparison.Ordinal)
            && i.Contains(field, StringComparison.OrdinalIgnoreCase)) ?? "";

    /// <summary>The drawn mesh bounds of a placed entry as text (size and centre, assembly frame), for before and after.</summary>
    private string BoundsText(int index)
    {
        var (min, max) = BoundsOf(index);
        var size = max - min;
        return $"size {size.X:0.000} x {size.Y:0.000} x {size.Z:0.000} m, centre {(min.X + max.X) / 2:0.000} {(min.Y + max.Y) / 2:0.000} {(min.Z + max.Z) / 2:0.000}";
    }

    /// <summary>
    /// Plan 1868: the module-generated meshes the provider reports for the placed tank (name, vertices, triangles) and the drawn mesh nodes the head holds
    /// for it (name, vertices), so a run shows whether the generated sides and ends reached the drawing.
    /// </summary>
    private string[] GeneratedText()
    {
        var entries = Editor.Draft.Entries;
        var scale = entries.Count == 0 || !Editor.PartCatalogue.TryGet(entries[0].PartName, out var def) || def is null
            ? null : Periapsis.Sim.World.ExternalModules.PartScale(def, entries[0].KeptModules);
        // Plan 1910: each mesh's texture file and coordinates as the provider gives them, and the drawn material's albedo texture size (white when none).
        var generated = scale?.GeneratedMeshes?.Select(g => $"provider {g.Name}: {g.Positions.Length / 3} vertices, {g.Triangles.Length / 3} triangles, texture {g.TexturePath ?? "none"}, uvs {(g.Uvs?.Length ?? 0) / 2}").ToList() ?? new List<string>();
        foreach (var mesh in Editor.Scene.MeshesOf(0))
            generated.Add($"drawn {mesh.Name}: {(mesh.Mesh?.GetSurfaceCount() ?? 0)} surfaces, {mesh.Mesh?.GetFaces().Length ?? 0} face points");
        // Every mesh node under the holder, hidden or not (the visibility a drawn one needs is the next question).
        void Walk(Godot.Node node)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is Godot.MeshInstance3D mi)
                {
                    var albedo = mi.Mesh?.SurfaceGetMaterial(0) is Godot.StandardMaterial3D m && m.AlbedoTexture is { } t ? $"{t.GetWidth()}x{t.GetHeight()}, mean {MeanColour(t)}" : "none";
                    generated.Add($"node {mi.Name}: visible {mi.Visible}, inTree {mi.IsVisibleInTree()}, mesh {(mi.Mesh is null ? "none" : mi.Mesh.GetSurfaceCount() + " surfaces")}, albedo {albedo}, parent {mi.GetParent()?.Name}");
                }
                Walk(child);
            }
        }
        if (Editor.Scene.HolderAt(0) is { } holder)
            Walk(holder);
        return generated.ToArray();
    }

    /// <summary>Plan 1910: the mean colour of a texture's pixels (every eighth pixel), as r,g,b in 0 to 1; "unreadable" when the image has no pixels to read.</summary>
    private static string MeanColour(Godot.Texture2D texture)
    {
        try
        {
            var image = texture.GetImage();
            if (image is null)
                return "unreadable";
            if (image.IsCompressed() && image.Decompress() != Godot.Error.Ok)
                return "unreadable";
            double r = 0, g = 0, b = 0;
            var n = 0;
            for (var y = 0; y < image.GetHeight(); y += 8)
                for (var x = 0; x < image.GetWidth(); x += 8)
                {
                    var c = image.GetPixel(x, y);
                    r += c.R;
                    g += c.G;
                    b += c.B;
                    n++;
                }
            return n == 0 ? "unreadable" : $"{r / n:F2},{g / n:F2},{b / n:F2}";
        }
        catch (Exception)
        {
            return "unreadable";
        }
    }
}
