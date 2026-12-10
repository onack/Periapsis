// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Data.Scene;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>editor-light</c> scenario (plan 318): the lighting of the assembly building's and the hangar's interiors. For each building a stock craft is loaded (the Kerbal X, the Aeris 4A), the panels are
/// hidden, and the camera is put on each of the craft's four sides in turn (looking at the middle of the craft's drawn bounds); every view is rendered twice, with the room and without it, so the craft's pixels are
/// the ones that differ from the empty background and the hall's are the rest. Checks, per building: the lights created are the shared rule's selection (<see cref="EditorLightRules.Select"/> plus the key rig),
/// the hall's mean luminance and the craft's lie inside stated bounds (not dark, not blown out), the craft is lit on all four sides (each side's mean above a threshold and the darkest side at least
/// <c>SideRatio</c> of the brightest), and the frame time with the lights on is recorded against the same scene with them off. Arguments as for <c>editor</c>. Writes
/// <c>harness-editor-light.json</c> and <c>editor-light-*.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>The interior lighting scenario (plan 318, <c>EditorCheck.Light.cs</c>).</summary>
    public const string LightScenario = "editor-light";

    // Stated bounds (mean relative luminance of the rendered sRGB picture, 0 to 1).
    private const double HallMin = 0.15, HallMax = 0.55;
    private const double CraftMin = 0.25, CraftMax = 0.70;
    // Plan 538: ShadowPixelsMin was 0.01 and the hall's floor-stripe artefact (a shadow-bias fault) counted toward it; without the stripes the assembly building's side view differs by 0.6 to 0.9 %.
    private const double ContrastMin = 0.38, ShadowPixelsMin = 0.005;
    private const double SideMin = 0.22;
    private const double SideRatio = 0.5;
    private const double BlownFraction = 0.08;

    private bool _lightMode;
    private readonly List<double> _lightFrames = new();
    private readonly List<double> _lightGpu = new();
    private readonly List<double> _lightCpu = new();
    private bool _lightCollecting;
    private Image? _lightWith;
    private Vector3 _lightCentre;
    private double _lightRadius;
    private double _hallSum, _hallCount, _blown, _craftPixels;
    private readonly List<double> _sideMeans = new();
    private readonly List<double> _sideContrast = new();

    private void LightFrame(double delta)
    {
        if (_lightCollecting)
        {
            _lightFrames.Add(delta * 1000.0);
            var rid = View.GetViewportRid();
            _lightGpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid));
            _lightCpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid));
        }
    }

    private static Image GrabRgba(Viewport view)
    {
        var image = view.GetTexture().GetImage();
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    private double _planAnchorY;

    private static double Luma(byte[] d, int i) => (0.2126 * d[i] + 0.7152 * d[i + 1] + 0.0722 * d[i + 2]) / 255.0;

    private void AddLightScript()
    {
        Do(() => RenderingServer.ViewportSetMeasureRenderTime(View.GetViewportRid(), true));
        AddLightBuilding(CraftFacility.Vab, "Kerbal X.craft", "VAB");
        Do(() => Flight!.CloseEditor());
        AddLightBuilding(CraftFacility.Sph, "Aeris 4A.craft", "SPH");
    }

    private void AddLightBuilding(CraftFacility facility, string craftFile, string tag)
    {
        var report = new Dictionary<string, object?>();
        _report[tag] = report;
        OpenAndWait(facility);
        Do(() =>
        {
            var path = Path.Combine(_installPath, "Ships", facility == CraftFacility.Vab ? "VAB" : "SPH", craftFile);
            Check(Editor.LoadFile(path), $"{tag}: {craftFile} must load");
            Editor.SetUiVisible(false);
            var plan = Editor.Interior.Plan!;
            var chosen = EditorLightRules.Select(plan.AllLights);
            report["lightsAuthored"] = plan.LightCount;
            report["lightsPositional"] = plan.AllLights.Count;
            report["lightsChosen"] = chosen.Count;
            report["rigLights"] = Editor.Interior.Rig.Count;
            report["lightsCreated"] = Editor.Interior.Lights.Count;
            report["ambientEnergy"] = EditorLightRules.AmbientEnergy;
            report["lightList"] = plan.AllLights.Select(l => $"{l.Node.Name} t{l.Node.Light!.Type} I{l.Node.Light.Intensity:F2} R{l.Node.Light.Range:F1} spot{l.Node.Light.SpotAngle:F0} col({l.Node.Light.ColorR:F2},{l.Node.Light.ColorG:F2},{l.Node.Light.ColorB:F2}) at({l.WorldX:F1},{l.WorldY:F1},{l.WorldZ:F1}) shadow{l.Node.Light.ShadowType}").ToArray();
            if (Editor.Interior.Extraction is { } extraction)
            {
                report["emissiveMaterials"] = extraction.MaterialsByGoName.Select(kv => (kv.Key, e: kv.Value)).SelectMany(t => t.e.Select(x => (t.Key, x.Material)))
                    .Where(t => t.Material.ShaderName?.Contains("Emissive") == true)
                    .Select(t => $"{t.Key}/{t.Material.Name} {t.Material.ShaderName} " + string.Join(" ", t.Material.Properties.Where(p => p.Name.Contains("Emiss") || p.Name is "_Illum" or "_Color" or "_Brightness").Select(p => p.Name + "=" + (p.Floats is null ? "tex" + p.TextureIndex : string.Join(",", p.Floats.Select(f => f.ToString("F2")))))))
                    .Distinct().ToArray();
                report["shaders"] = extraction.MaterialsByGoName.Values.SelectMany(e => e).Select(e => e.Material)
                    .GroupBy(m => $"{m.ShaderName} [{m.Family}]")
                    .OrderByDescending(g => g.Count())
                    .ToDictionary(g => g.Key, g => (object?)new { count = g.Count(), properties = g.SelectMany(m => m.Properties).Select(p => p.Name).Distinct().OrderBy(x => x).ToArray() });
            }
            Check(Editor.Interior.Chosen.Count == chosen.Count, $"{tag}: the lights chosen must be the rule's selection ({chosen.Count})");
            var oblique = Editor.Interior.KeyLights.Count(l => l.Name == "KeyOblique");
            report["obliqueKeyLights"] = oblique;
            Check(oblique == 1, $"{tag}: the oblique key light must be created");
            Check(Editor.Interior.Lights.Count == chosen.Count + Editor.Interior.Rig.Count + oblique, $"{tag}: every chosen light, the rig and the oblique key must be created, {Editor.Interior.Lights.Count} of {chosen.Count} + {Editor.Interior.Rig.Count} + {oblique}");
            Check(chosen.Count == Math.Min(plan.AllLights.Count(l => l.Node.Light!.Intensity > 0f), EditorLightRules.MaxLights), $"{tag}: all usable lights up to the cap must be chosen");
            if (facility == CraftFacility.Vab)
                Check(chosen.Count > EditorInteriorPlan.KeyLightCount, $"{tag}: the assembly building must use more than the earlier {EditorInteriorPlan.KeyLightCount} lights");
            var shadowProfile = EditorLightRules.ShadowProfile(_flow!.Settings.Graphics.ShadowQuality);
            report["shadowLevel"] = _flow!.Settings.Graphics.ShadowQuality;
            report["keyShadowBias"] = Editor.Interior.KeyLights.Select(l => Math.Round(l.ShadowBias, 3)).ToArray();
            Check(Editor.Interior.KeyLights.All(l => Math.Abs(l.ShadowBias - EditorInterior.KeyShadowBias) < 1e-4), $"{tag}: every key light must have the plan 538 shadow bias");
            report["keyLights"] =Editor.Interior.KeyLights.Select(l => $"{l.Name} energy {l.LightEnergy:F2} shadow {l.ShadowEnabled} at ({l.GlobalPosition.X:F1}, {l.GlobalPosition.Y:F1}, {l.GlobalPosition.Z:F1}) range {(l is SpotLight3D sp ? sp.SpotRange : 0):F0}").ToArray();
            report["anchorY"] = Math.Round(plan.AnchorY, 2);
            {
                var roomTop = double.MinValue;
                foreach (var m in Editor.Interior.Holder!.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                    roomTop = Math.Max(roomTop, (m.GlobalTransform * m.GetAabb()).End.Y);
                report["roomTopY"] = Math.Round(roomTop, 2);
                _planAnchorY = plan.AnchorY;
                // Plan 574: the translucent room meshes (the lamps' cones): name, parent, material kind, alpha, blend, box.
                var translucent = new List<string>();
                foreach (var m in Editor.Interior.Meshes())
                {
                    if (m.Mesh is null)
                        continue;
                    for (var s = 0; s < m.Mesh.GetSurfaceCount(); s++)
                    {
                        var mat = m.GetActiveMaterial(s);
                        var kind = mat switch
                        {
                            BaseMaterial3D bm when bm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled => $"std:{bm.Transparency}:{bm.BlendMode}:a{bm.AlbedoColor.A:F2}",
                            ShaderMaterial sm when sm.Shader.Code.Contains("blend_add") || sm.Shader.Code.Contains("blend_mix") => "shader:" + (sm.Shader.Code.Contains("blend_add") ? "add" : "mix"),
                            _ => null,
                        };
                        if (kind is null)
                            continue;
                        var gb = m.GlobalTransform * m.Mesh.GetAabb();
                        translucent.Add($"{m.GetParent()?.Name}/{m.Name} s{s} {kind} cast{m.CastShadow} box {gb.Size.X:F1}x{gb.Size.Y:F1}x{gb.Size.Z:F1} at ({gb.GetCenter().X:F0},{gb.GetCenter().Y:F0},{gb.GetCenter().Z:F0})");
                    }
                }
                report["translucentMeshes"] = translucent;
                report["translucentCount"] = translucent.Count;
            }
            Check(Editor.Interior.KeyLights.Count >= 1, $"{tag}: the interior must have a key light");
            Check(Editor.Interior.Lights.Count(l => l.ShadowEnabled) == Math.Min(shadowProfile.Casters, Editor.Interior.KeyLights.Count), $"{tag}: exactly the profile's key lights must cast shadows ({shadowProfile.Casters})");
            Check(Editor.Interior.Lights.Where(l => l.ShadowEnabled).All(l => Editor.Interior.KeyLights.Contains(l)), $"{tag}: only key lights may cast");
            _hallSum = _hallCount = _blown = _craftPixels = 0;
            _sideMeans.Clear();
            _sideContrast.Clear();
        });
        Add(() => _stepSeconds > 0.4);
        Do(() =>
        {
            var any = false;
            var box = new Aabb();
            foreach (var mesh in Editor.Scene.PlacedMeshes())
            {
                var b = mesh.GlobalTransform * mesh.GetAabb();
                box = any ? box.Merge(b) : b;
                any = true;
            }
            Check(any, $"{tag}: the loaded craft must draw meshes");
            _lightCentre = box.GetCenter();
            _lightRadius = Math.Max(box.Size.X, Math.Max(box.Size.Y, box.Size.Z)) * 0.5;
            report["craftCentre"] = new[] { Math.Round(_lightCentre.X, 2), Math.Round(_lightCentre.Y, 2), Math.Round(_lightCentre.Z, 2) };
            report["craftSize"] = new[] { Math.Round(box.Size.X, 2), Math.Round(box.Size.Y, 2), Math.Round(box.Size.Z, 2) };
        });
        for (var side = 0; side < 4; side++)
        {
            var s = side;
            Do(() => PointLightCamera(s));
            Add(() => _stepSeconds > 0.3);
            Do(() => _lightWith = GrabRgba(View));
            Do(() => Editor.Interior.Holder!.Visible = false);
            Add(() => _stepSeconds > 0.3);
            Do(() =>
            {
                var empty = GrabRgba(View);
                Editor.Interior.Holder!.Visible = true;
                MeasureLightView(tag, s, _lightWith!, empty);
            });
        }
        Do(() =>
        {
            var hall = _hallSum / Math.Max(1.0, _hallCount);
            var craft = _sideMeans.Average();
            report["hallMeanLuminance"] = Math.Round(hall, 4);
            report["craftMeanLuminance"] = Math.Round(craft, 4);
            report["craftSideMeans"] = _sideMeans.Select(v => Math.Round(v, 4)).ToArray();
            report["craftContrastP90MinusP10"] = _sideContrast.Select(v => Math.Round(v, 4)).ToArray();
            report["craftContrastMean"] = Math.Round(_sideContrast.Average(), 4);
            report["craftPixelsPerView"] = Math.Round(_craftPixels / 4.0);
            report["craftBlownFraction"] = Math.Round(_blown / Math.Max(1.0, _craftPixels), 4);
            Check(hall >= HallMin && hall <= HallMax, $"{tag}: the hall's mean luminance {hall:F3} must be within {HallMin} to {HallMax}");
            Check(craft >= CraftMin && craft <= CraftMax, $"{tag}: the craft's mean luminance {craft:F3} must be within {CraftMin} to {CraftMax}");
            Check(_sideMeans.All(v => v >= SideMin), $"{tag}: every side of the craft must be above {SideMin}: {string.Join(", ", _sideMeans.Select(v => v.ToString("F3")))}");
            Check(_sideMeans.Min() >= SideRatio * _sideMeans.Max(), $"{tag}: the darkest side must be at least {SideRatio} of the brightest: {string.Join(", ", _sideMeans.Select(v => v.ToString("F3")))}");
            Check(_sideContrast.Average() >= ContrastMin, $"{tag}: the craft's lit-to-shaded contrast (p90 minus p10 of its luminance) {_sideContrast.Average():F3} must be at least {ContrastMin}");
            Check(_blown / Math.Max(1.0, _craftPixels) <= BlownFraction, $"{tag}: at most {BlownFraction:P0} of the craft's pixels may be blown out");
        });
        // Plan 538: the floor around the build seen from above, the shadows on it (the lamps' own housings must not be in them).
        Do(() => Editor.Scene.Camera.SetFreeView(new Vector3(_lightCentre.X + 16f, 24f, _lightCentre.Z + 16f), new Vector3(_lightCentre.X, 0f, _lightCentre.Z)));
        Add(() => _stepSeconds > 0.4);
        Do(() =>
        {
            var floor = GrabRgba(View);
            floor.SavePng(Path.Combine(_outDir, $"editor-light-{tag.ToLowerInvariant()}-floor.png"));
            {
                // Plan 564: the mean luminance of the floor's middle third of the picture (below the towers), the build area's own floor.
                var data = floor.GetData();
                var w = floor.GetWidth();
                var h = floor.GetHeight();
                double sum = 0;
                var n = 0;
                for (var y = h * 55 / 100; y < h * 95 / 100; y++)
                    for (var x = w * 30 / 100; x < w * 70 / 100; x++)
                    {
                        sum += Luma(data, (y * w + x) * 4);
                        n++;
                    }
                report["floorCentreLuma"] = Math.Round(sum / Math.Max(1, n), 4);
            }
            foreach (var l in Editor.Interior.KeyLights)
                l.ShadowEnabled = false;
        });
        Add(() => _stepSeconds > 0.4);
        Do(() =>
        {
            GrabRgba(View).SavePng(Path.Combine(_outDir, $"editor-light-{tag.ToLowerInvariant()}-floor-noshadow.png"));
            Editor.Interior.ApplyShadows(_flow!.Settings.Graphics.ShadowQuality);
        });
        // Plan 538: the ground outside the door seen from inside; the key lights' shadows must not fall on it.
        Do(() =>
        {
            Check(facility != CraftFacility.Vab || Editor.Interior.Holder is { } room && EditorInteriorHasExterior(room), $"{tag}: the ground outside must not receive shadows (plan 538)");
            Editor.Scene.Camera.SetFreeView(new Vector3(14f, 9f, 18f), new Vector3(-25f, 0f, -38f));
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => GrabRgba(View).SavePng(Path.Combine(_outDir, $"editor-light-{tag.ToLowerInvariant()}-door.png")));
        // Plan 383: side 1 again with the key lights' shadows on and off: the shadows are what differs (self-shadowing, the floor and walls), nothing when the level is Off.
        Do(() => PointLightCamera(1));
        Add(() => _stepSeconds > 0.3);
        Do(() => _shadowOn = GrabRgba(View));
        Do(() =>
        {
            foreach (var l in Editor.Interior.KeyLights)
                l.ShadowEnabled = false;
        });
        Add(() => _stepSeconds > 0.3);
        Do(() =>
        {
            var noShadow = GrabRgba(View);
            var a = _shadowOn!.GetData();
            var b = noShadow.GetData();
            var count = noShadow.GetWidth() * noShadow.GetHeight();
            var changed = 0;
            for (var p = 0; p < count; p++)
                if (Math.Abs(Luma(a, p * 4) - Luma(b, p * 4)) > 0.05)
                    changed++;
            var fraction = changed / (double)count;
            report["shadowPixelFraction"] = Math.Round(fraction, 4);
            {
                // Plan 564: in the assembly building from level 2 the oblique key is under the roof over the build centre (it ran in the first frames of the room, the roof's shadow covered the whole interior).
                var roofHit = Editor.Interior.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(new Vector3(0f, (float)_planAnchorY, 0f), new Vector3(0f, (float)_planAnchorY + 600f, 0f), EditorInterior.WallLayer));
                var roofY = roofHit.Count == 0 ? double.PositiveInfinity : ((Vector3)roofHit["position"]).Y;
                report["roofAboveCentreY"] = roofHit.Count == 0 ? -1.0 : Math.Round(roofY, 2);
                report["obliqueY"] = Math.Round(Editor.Interior.KeyLights.Where(l => l.Name == "KeyOblique").Select(l => (double)l.GlobalPosition.Y).DefaultIfEmpty(0).First(), 2);
                Check(facility != CraftFacility.Vab || Editor.Interior.BuiltTier < 2 || Editor.Interior.KeyLights.Where(l => l.Name == "KeyOblique").All(l => l.GlobalPosition.Y < roofY), $"{tag}: the oblique key light must be under the roof over the build centre, or the roof shadows the interior (plan 564)");
            }
            noShadow.SavePng(Path.Combine(_outDir, $"editor-light-{tag.ToLowerInvariant()}-noshadow.png"));
            var casting = EditorLightRules.ShadowProfile(_flow!.Settings.Graphics.ShadowQuality).Casters;
            Check(casting >= 1 && fraction >= ShadowPixelsMin, $"{tag}: the shadows must change at least {ShadowPixelsMin:P0} of the pixels of the view, they change {fraction:P2}");
            Editor.Interior.ApplyShadows(_flow!.Settings.Graphics.ShadowQuality);
            PointLightCamera(3);
        });
        Add(() => _stepSeconds > 0.3);
        // The same last view with every light off: what the lights add (the ambient alone is what remains).
        Do(() =>
        {
            foreach (var l in Editor.Interior.Lights)
                l.Visible = false;
        });
        Add(() => _stepSeconds > 0.3);
        Do(() =>
        {
            var off = GrabRgba(View);
            foreach (var l in Editor.Interior.Lights)
                l.Visible = true;
            var (craftOff, hallOff) = MeanOverMask(off, _lightEmpty!);
            report["craftMeanLightsOff"] = Math.Round(craftOff, 4);
            report["hallMeanLightsOff"] = Math.Round(hallOff, 4);
            report["craftMeanLastSideLightsOn"] = Math.Round(_sideMeans[^1], 4);
            report["hallMeanLastSideLightsOn"] = Math.Round(MeanOverMask(_lightWith!, _lightEmpty!).Hall, 4);
            Check(_sideMeans[^1] > craftOff * 1.05, $"{tag}: the lights must add at least 5 % to the craft ({_sideMeans[^1]:F3} on, {craftOff:F3} off)");
        });
        // Plan 564: the player's orbit camera on the build spot (no free view, no panels), the craft in the middle of the hall at an ordinary distance, four yaws, so the build area's lighting is seen.
        for (var yawStep = 0; yawStep < 2; yawStep++)
        {
            var ys = yawStep;
            Do(() =>
            {
                Editor.Scene.Camera.ClearFreeView();
                Editor.FrameDraft();
                Editor.SetUiVisible(false);
                Editor.Scene.Camera.YawDegrees = 40.0 + ys * 180.0;
                Editor.Scene.Camera.PitchDegrees = 12.0;
                Editor.Scene.Camera.Distance = Math.Max(_lightRadius * 3.0, 14.0);
            });
            Add(() => _stepSeconds > 0.5);
            Do(() =>
            {
                _buildWith = GrabRgba(View);
                _buildWith.SavePng(Path.Combine(_outDir, $"editor-light-{tag.ToLowerInvariant()}-build{ys}.png"));
                // Plan 574: the lamps' cones are additive haze over the craft; the key-light comparisons below measure the craft's lighting, so they are left out of them.
                foreach (var cone in LampCones())
                    cone.Visible = false;
            });
            Add(() => _stepSeconds > 0.3);
            Do(() =>
            {
                _buildWith = GrabRgba(View);
                Editor.Interior.Holder!.Visible = false;
            });
            Add(() => _stepSeconds > 0.3);
            Do(() =>
            {
                var empty = GrabRgba(View);
                Editor.Interior.Holder!.Visible = true;
                _buildEmpty = empty;
                report[$"buildCraftLuma{ys}"] = Math.Round(MeanOverMask(_buildWith!, empty).Craft, 4);
                foreach (var l in Editor.Interior.KeyLights)
                    l.ShadowEnabled = false;
            });
            Add(() => _stepSeconds > 0.3);
            Do(() =>
            {
                // Plan 564: the craft with the key lights' shadows off: it must match the shadowed one, or the craft is inside a cast shadow.
                report[$"buildCraftLumaKeyNoShadow{ys}"] = Math.Round(MeanOverMask(GrabRgba(View), _buildEmpty!).Craft, 4);
                foreach (var l in Editor.Interior.KeyLights)
                    l.Visible = false;
            });
            Add(() => _stepSeconds > 0.3);
            Do(() =>
            {
                report[$"buildCraftLumaKeyOff{ys}"] = Math.Round(MeanOverMask(GrabRgba(View), _buildEmpty!).Craft, 4);
                foreach (var l in Editor.Interior.KeyLights)
                    l.Visible = true;
                Editor.Interior.ApplyShadows(_flow!.Settings.Graphics.ShadowQuality);
                foreach (var cone in LampCones())
                    cone.Visible = true;
                if (ys == 0)
                    report["keyBlockers"] = KeyBlockers();
                if (facility == CraftFacility.Vab && Editor.Interior.BuiltTier >= 2)
                {
                    var on = (double)report[$"buildCraftLuma{ys}"]!;
                    var noShadow = (double)report[$"buildCraftLumaKeyNoShadow{ys}"]!;
                    var off = (double)report[$"buildCraftLumaKeyOff{ys}"]!;
                    // The craft's own parts shade one another (8 to 10 % measured with the key's shadows on); a room structure's shadow over it is the rest.
                    // Plan 574: measured without the lamps' haze (which had added the same amount to both and hidden part of the gap): the view the key does not face (build1, its light grazing the far side) loses 28 %, the facing one 13 %.
                    Check(on >= (ys == 0 ? 0.85 : 0.65) * noShadow,$"{tag}: the craft must not be in a cast shadow of the room: build{ys} {on:F3} with the key's shadows, {noShadow:F3} without (plan 564)");
                    if (ys == 0)
                        Check(((string[])report["keyBlockers"]!).Length == 0, $"{tag}: no casting room mesh may stand between the key light and the craft (plan 564)");
                    // The key stands on one side, so the better lit of the two views is the one checked; the other shows the craft's far side.
                    if (ys == 1)
                    {
                        var best = Math.Max((double)report["buildCraftLuma0"]! / (double)report["buildCraftLumaKeyOff0"]!, on / off);
                        report["buildKeyLitRatio"] = Math.Round(best, 3);
                        Check(best >= 1.25, $"{tag}: the key light must visibly light the craft: the better build view is {best:F2} times the key-off one (plan 564)");
                    }
                }
            });
        }
        // The editor's own view, with the panels (what the player sees), and the frame time with the lights on and off.
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Editor.FrameDraft();
            Editor.SetUiVisible(true);
        });
        Add(() => _stepSeconds > 0.5);
        Do(() =>
        {
            Shot($"editor-light-{tag.ToLowerInvariant()}-view.png");
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); // frame times mean something only when the frame rate is not held at the display's
            _lightFrames.Clear();
            _lightGpu.Clear();
            _lightCpu.Clear();
            _lightCollecting = true;
        });
        Add(() => _stepSeconds > 3.0);
        Do(() =>
        {
            _lightCollecting = false;
            report["gpuMsLightsOnMean"] = Math.Round(_lightGpu.Skip(10).Average(), 2);
            report["cpuRenderMsLightsOnMean"] = Math.Round(_lightCpu.Skip(10).Average(), 2);
            var on = _lightFrames.Skip(10).OrderBy(x => x).ToArray();
            report["frameMsLightsOnMean"] = Math.Round(on.Average(), 2);
            report["frameMsLightsOnP95"] = Math.Round(on[(int)(on.Length * 0.95)], 2);
            report["frameSamplesOn"] = on.Length;
            // Plan 383: the key lights' shadows off, the cost of the shadows alone.
            foreach (var l in Editor.Interior.KeyLights)
                l.ShadowEnabled = false;
            _lightFrames.Clear();
            _lightGpu.Clear();
            _lightCpu.Clear();
            _lightCollecting = true;
        });
        Add(() => _stepSeconds > 2.0);
        Do(() =>
        {
            _lightCollecting = false;
            report["gpuMsNoShadowsMean"] = Math.Round(_lightGpu.Skip(10).Average(), 2);
            Editor.Interior.ApplyShadows(_flow!.Settings.Graphics.ShadowQuality);
            foreach (var l in Editor.Interior.Lights)
                l.Visible = false;
            _lightFrames.Clear();
            _lightGpu.Clear();
            _lightCpu.Clear();
            _lightCollecting = true;
        });
        Add(() => _stepSeconds > 3.0);
        Do(() =>
        {
            _lightCollecting = false;
            report["gpuMsLightsOffMean"] = Math.Round(_lightGpu.Skip(10).Average(), 2);
            var off = _lightFrames.Skip(10).OrderBy(x => x).ToArray();
            report["frameMsLightsOffMean"] = Math.Round(off.Average(), 2);
            report["frameMsLightsOffP95"] = Math.Round(off[(int)(off.Length * 0.95)], 2);
            foreach (var l in Editor.Interior.Lights)
                l.Visible = true;
            // Plan 2218: report-only. The target is under 25 ms of GPU time with the lights on; a time figure fails no run.
            report["gpuMsLightsOnOverTarget"] = (double)report["gpuMsLightsOnMean"]! >= 25.0;
        });
    }

    private static bool EditorInteriorHasExterior(Node room)
    {
        if (room is MeshInstance3D v && v.HasMeta("PeriapsisNoShadowReceive"))
            return true;
        return room.GetChildren().Any(EditorInteriorHasExterior);
    }

    private void PointLightCamera(int side)
    {
        var yaw = side * Math.PI * 0.5 + 0.35;
        var pitch = 10.0 * Math.PI / 180.0;
        var distance = Math.Max(_lightRadius * 3.0, 6.0);
        var direction = new Vector3((float)(Math.Sin(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch), (float)(Math.Cos(yaw) * Math.Cos(pitch)));
        Editor.Scene.Camera.SetFreeView(_lightCentre + direction * (float)distance, _lightCentre);
    }

    private Image? _lightEmpty;
    private Image? _shadowOn;
    private Image? _buildWith;
    private Image? _buildEmpty;

    /// <summary>
    /// Plan 564: what stands between the oblique key light and the craft: every room mesh whose triangles a segment from the key to a point on the craft (its centre and a ring of points) crosses,
    /// named with the node chain and the number of segments it blocks.
    /// </summary>
    private string[] KeyBlockers()
    {
        var key = Editor.Interior.KeyLights.FirstOrDefault(l => l.Name == "KeyOblique");
        if (key is null || Editor.Interior.Holder is not { } holder)
            return Array.Empty<string>();
        var from = key.GlobalPosition;
        var points = new List<Vector3>();
        for (var k = 0; k < 9; k++)
        {
            var ang = k * Math.PI / 4.0;
            var ring = k == 8 ? Vector3.Zero : new Vector3((float)Math.Cos(ang) * 1.5f, 0f, (float)Math.Sin(ang) * 1.5f);
            for (var dy = -1; dy <= 1; dy++)
                points.Add(_lightCentre + ring + new Vector3(0f, dy * (float)_lightRadius * 0.6f, 0f));
        }
        var hits = new Dictionary<string, int>();
        foreach (var node in holder.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D m || m.Mesh is null || m.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off)
                continue;
            var tri = m.Mesh.GenerateTriangleMesh();
            if (tri is null)
                continue;
            var inv = m.GlobalTransform.AffineInverse();
            foreach (var p in points)
                if (tri.IntersectSegment(inv * from, inv * p).Count > 0)
                {
                    var name = $"{m.GetParent()?.GetParent()?.Name}/{m.GetParent()?.Name}/{m.Name}";
                    hits[name] = hits.GetValueOrDefault(name) + 1;
                }
        }
        return hits.OrderByDescending(h => h.Value).Select(h => $"{h.Key}: {h.Value} of {points.Count}").ToArray();
    }

    private static (double Craft, double Hall) MeanOverMask(Image with, Image empty)
    {
        var a = with.GetData();
        var b = empty.GetData();
        var count = with.GetWidth() * with.GetHeight();
        double craft = 0, craftN = 0, hall = 0, hallN = 0;
        for (var p = 0; p < count; p++)
        {
            var i = p * 4;
            var isCraft = Math.Abs(b[i] - b[0]) + Math.Abs(b[i + 1] - b[1]) + Math.Abs(b[i + 2] - b[2]) > 12;
            if (isCraft) { craft += Luma(a, i); craftN++; }
            else { hall += Luma(a, i); hallN++; }
        }
        return (craft / Math.Max(1, craftN), hall / Math.Max(1, hallN));
    }

    private void MeasureLightView(string tag, int side, Image with, Image empty)
    {
        _lightEmpty = empty;
        var a = with.GetData();
        var b = empty.GetData();
        var w = with.GetWidth();
        var h = with.GetHeight();
        var bg = (b[0], b[1], b[2]);
        double craftSum = 0, craftCount = 0, hallSum = 0, hallCount = 0, blown = 0;
        var craftLumas = new List<double>();
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                var isCraft = Math.Abs(b[i] - bg.Item1) + Math.Abs(b[i + 1] - bg.Item2) + Math.Abs(b[i + 2] - bg.Item3) > 12;
                var l = Luma(a, i);
                if (isCraft)
                {
                    craftSum += l;
                    craftCount++;
                    craftLumas.Add(l);
                    if (l > 0.97)
                        blown++;
                }
                else
                {
                    hallSum += l;
                    hallCount++;
                }
            }
        }
        _hallSum += hallSum;
        _hallCount += hallCount;
        _blown += blown;
        _craftPixels += craftCount;
        craftLumas.Sort();
        _sideContrast.Add(craftLumas.Count > 50 ? craftLumas[(int)(craftLumas.Count * 0.9)] - craftLumas[(int)(craftLumas.Count * 0.1)] : 0.0);
        _sideMeans.Add(craftCount > 50 ? craftSum / craftCount : 0.0);
        Check(craftCount > 50, $"{tag}: side {side}: the craft must show (it covers {craftCount} pixels)");
        with.SavePng(Path.Combine(_outDir, $"editor-light-{tag.ToLowerInvariant()}-side{side}.png"));
    }
}
