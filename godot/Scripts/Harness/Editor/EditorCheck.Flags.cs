// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>flags</c> scenario (plan 350): the agency flag, the craft flag and the flag decals, through the input a player gives. A user flag image is written into the
/// (temp) user flags folder; the start menu's New Game page opens the flag picker (the install's 27 flags and the user's), a flag is marked and chosen, and the game is created with it
/// (<c>game.json</c> holds it, the session carries it, the space centre pole flies it). The hub's flag button changes it to the user flag (<c>game.json</c>, the session, the save text
/// <c>flag</c> pair and the pole follow). The stock <c>Aeris 4A</c> is loaded in the spaceplane hangar: its flag decal parts draw the craft's flag; the top bar's flag button picks another,
/// every decal changes, Save and Launch write it as <c>missionFlag</c>, and the launched craft draws it on every flag decal in flight. Arguments as for <c>editor</c> (no
/// <c>-compare</c>). Writes <c>harness-flags.json</c> and <c>flags-*.png</c>. Exit 1 on a failed check.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>The flags scenario (plan 350, <c>EditorCheck.Flags.cs</c>).</summary>
    public const string FlagsScenario = "flags";

    private bool _flagsMode;
    private int _flagsStage;
    private int _flagsFrames;
    private string _flagsUserFolder = "";
    private const string UserFlagName = "Harness Flag";
    private const string AgencyChoice = "Squad/Flags/rings";
    // Plan 2228: the craft's flag is one with see-through pixels (the default flag), so the decal's cut-out is measured.
    private const string CraftChoice = "Squad/Flags/default";

    /// <summary>The menu half of the scenario; true while it is still running (the game is created when it returns false).</summary>
    private bool FlagsMenuStep()
    {
        if (_menu is null || _frames < 6)
            return true;
        _flagsFrames++;
        switch (_flagsStage)
        {
            case 0:
            {
                _flagsUserFolder = SavesLocation.UserFlagsFolder(_flow.SavesRoot);
                Directory.CreateDirectory(_flagsUserFolder);
                WriteUserFlag(Path.Combine(_flagsUserFolder, UserFlagName + ".png"));
                FlagLibrary.Rescan();
                _report["userFlagsFolder"] = _flagsUserFolder;
                _menu.OpenNewGame();
                _menu.OpenFlagPicker();
                _flagsStage = 1;
                _flagsFrames = 0;
                return true;
            }
            case 1 when _flagsFrames >= 8:
            {
                var picker = _menu.FlagPickerOpen;
                Check(picker is not null, "the New Game page's flag button must open the picker");
                if (picker is null)
                    return false;
                var urls = picker.ListedUrls;
                _report["pickerFlagCount"] = urls.Count;
                _report["pickerFirst"] = urls.Count > 0 ? urls[0] : null;
                _report["pickerUserFlags"] = urls.Where(u => u.StartsWith("User/", StringComparison.Ordinal)).ToArray();
                Check(urls.Count == 28, $"the picker must list the 27 install flags and the user's one, it lists {urls.Count}");
                Check(urls.Count > 0 && urls[0] == "Squad/Flags/default", "the default flag is first in the picker");
                Check(urls.Contains("User/" + UserFlagName), "the user's own image is in the picker");
                Check(picker.Marked == "Squad/Flags/default", "the picker starts with the game's flag marked");
                picker.Mark(AgencyChoice);
                _flagsStage = 2;
                _flagsFrames = 0;
                return true;
            }
            case 2 when _flagsFrames >= 4:
                Shot("flags-picker.png");
                _menu.FlagPickerOpen?.Confirm();
                _flagsStage = 3;
                _flagsFrames = 0;
                return true;
            case 3 when _flagsFrames >= 4:
                Check(_menu.FlagPickerOpen is null, "choosing a flag closes the picker");
                Check(_menu.NewGameFlag == AgencyChoice, $"the New Game page must hold the chosen flag, it holds {_menu.NewGameFlag}");
                _report["newGameFlag"] = _menu.NewGameFlag;
                Shot("flags-newgame.png");
                _flagsStage = 4;
                return false;
            default:
                return _flagsStage < 4;
        }
    }

    /// <summary>A project-authored 512 x 256 test flag: blue and white bands with a yellow disc and a red bar.</summary>
    private static void WriteUserFlag(string path)
    {
        var image = Image.CreateEmpty(512, 256, false, Image.Format.Rgba8);
        for (var y = 0; y < 256; y++)
        {
            for (var x = 0; x < 512; x++)
            {
                var colour = (y / 32) % 2 == 0 ? new Color(0.1f, 0.3f, 0.75f) : new Color(0.95f, 0.95f, 0.95f);
                var dx = x - 256;
                var dy = y - 128;
                if (dx * dx + dy * dy < 70 * 70)
                    colour = new Color(0.98f, 0.85f, 0.1f);
                if (x < 40)
                    colour = new Color(0.85f, 0.1f, 0.1f);
                image.SetPixel(x, y, colour);
            }
        }
        image.SavePng(path);
    }

    private static int PaintedMeshes(Node root, string url)
    {
        var texture = FlagLibrary.DecalTexture(url);
        if (texture is null)
            return 0;
        return root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
            .Count(m => m.MaterialOverride is StandardMaterial3D material && material.AlbedoTexture == texture);
    }

    /// <summary>Plan 2228: how many pixels of a picture are not fully opaque (-1 when it has no picture).</summary>
    private static int CountTransparent(ImageTexture? texture)
    {
        var image = texture?.GetImage();
        if (image is null)
            return -1;
        image.Convert(Image.Format.Rgba8);
        var data = image.GetData();
        var count = 0;
        for (var i = 3; i < data.Length; i += 4)
            if (data[i] < 255)
                count++;
        return count;
    }

    /// <summary>Plan 2228: the transparency mode of the material that paints <paramref name="texture"/> on the meshes under <paramref name="root"/>, one entry per mesh.</summary>
    private static List<string> PaintedModes(Node root, ImageTexture? texture)
    {
        var modes = new List<string>();
        foreach (var mesh in root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (mesh.MaterialOverride is StandardMaterial3D material && material.AlbedoTexture == texture)
                modes.Add(material.Transparency.ToString());
        }
        return modes;
    }

    private int EditorPaintedMeshes(string url)
    {
        var total = 0;
        for (var i = 0; i < Editor.Draft.Entries.Count; i++)
        {
            if (Editor.Scene.HolderAt(i) is { } holder)
                total += PaintedMeshes(holder, url);
        }
        return total;
    }

    private List<string> EditorPaintedModes(string url)
    {
        var texture = FlagLibrary.DecalTexture(url);
        var modes = new List<string>();
        for (var i = 0; i < Editor.Draft.Entries.Count; i++)
        {
            if (Editor.Scene.HolderAt(i) is { } holder)
                modes.AddRange(PaintedModes(holder, texture));
        }
        return modes;
    }

    private void AddFlagsScript()
    {
        // 1. The new game: its flag is in game.json and the session, and the pole flies it.
        Do(() =>
        {
            var slug = Flight!.ActiveGameSlug!;
            var folder = new GameFolder(_flow.SavesRoot);
            _report["gameJsonFlag"] = folder.ReadFlag(slug);
            Check(folder.ReadFlag(slug) == AgencyChoice, $"game.json must hold the flag chosen at new game, it holds {folder.ReadFlag(slug)}");
            Check(Flight.Session!.AgencyFlag == AgencyChoice, $"the session must carry the chosen agency flag, it carries {Flight.Session.AgencyFlag}");
            Check(Flight.Hub!.View.FlagButton.GetMeta("flagName", "").AsString().Contains("rings"), "the hub's flag button must show the chosen flag");
        });
        Add(() =>
        {
            var site = Flight!.Site;
            if (site is { PoleFlagShown: not null, PoleClothPainted: > 0 })
                return true;
            if (_stepSeconds > 90)
            {
                Fail($"the pole's flag was not painted (shown {site?.PoleFlagShown ?? "none"}, meshes {site?.PoleClothPainted})");
                return true;
            }
            return false;
        });
        Do(() =>
        {
            var site = Flight!.Site!;
            _report["poleFlagShown"] = site.PoleFlagShown;
            _report["poleClothMeshes"] = site.PoleClothPainted;
            Check(site.PoleFlagShown == AgencyChoice, $"the pole must show the agency flag, it shows {site.PoleFlagShown}");
            _report["poleClothCentre"] = site.PoleClothCentre is { } c ? new[] { c.X, c.Y, c.Z } : null;
            AimAtPole(0);
        });
        Add(() => _stepSeconds > 0.6);
        Do(() => Shot("flags-pole-0.png"));
        Do(() => AimAtPole(1));
        Add(() => _stepSeconds > 0.6);
        Do(() => Shot("flags-pole-1.png"));
        Do(() => AimAtPole(2));
        Add(() => _stepSeconds > 0.6);
        Do(() => Shot("flags-pole-2.png"));
        Do(() => AimAtPole(3));
        Add(() => _stepSeconds > 0.6);
        Do(() => Shot("flags-pole-3.png"));

        // 2. The hub changes the flag: the button, the picker, the user's own image.
        Do(() => Flight!.Hub!.View.FlagButton.EmitSignal(BaseButton.SignalName.Pressed));
        Add(() => Flight!.OpenFlagPickerWindow is not null && _stepSeconds > 0.4);
        Do(() =>
        {
            var picker = Flight!.OpenFlagPickerWindow!;
            Check(picker.Marked == AgencyChoice, "the hub's picker opens with the agency flag marked");
            picker.Mark("User/" + UserFlagName);
            Shot("flags-hub-picker.png");
            picker.Confirm();
        });
        Add(() => Flight!.OpenFlagPickerWindow is null && _stepSeconds > 0.8);
        Add(() => Flight!.Site is { } site && site.PoleFlagShown == "User/" + UserFlagName || _stepSeconds > 20);
        Do(() =>
        {
            var slug = Flight!.ActiveGameSlug!;
            var folder = new GameFolder(_flow.SavesRoot);
            var persistent = folder.ReadSavePointSfs(slug, GameFolder.PersistentName) ?? "";
            _report["hubChangedGameJson"] = folder.ReadFlag(slug);
            _report["hubChangedSession"] = Flight.Session!.AgencyFlag;
            _report["hubChangedPole"] = Flight.Site!.PoleFlagShown;
            _report["hubChangedSaveHasFlagPair"] = persistent.Contains("flag = User/" + UserFlagName);
            Check(folder.ReadFlag(slug) == "User/" + UserFlagName, "the hub's change must be written to game.json");
            Check(Flight.Session.AgencyFlag == "User/" + UserFlagName, "the hub's change must reach the session");
            Check(Flight.Site.PoleFlagShown == "User/" + UserFlagName, "the hub's change must reach the pole");
            Check(persistent.Contains("flag = User/" + UserFlagName), "the hub's change must be in the saved game (the flag key)");
            Check(Flight.Hub!.View.FlagButton.GetMeta("flagName", "").AsString().Contains(UserFlagName), "the hub's button shows the new flag");
        });
        Do(() => AimAtPole(1));
        Add(() => _stepSeconds > 0.6);
        Do(() => Shot("flags-pole-user.png"));
        Do(() => Flight!.FlightCamera!.ClearFreeView());

        // 3. The craft: the Aeris 4A in the hangar draws the craft's flag on its decal parts.
        OpenAndWait(CraftFacility.Sph);
        Do(() =>
        {
            var path = Path.Combine(_installPath, "Ships", "SPH", "Aeris 4A.craft");
            Check(Editor.LoadFile(path), "the Aeris 4A must load into the hangar");
        });
        Add(() => _stepSeconds > 0.5);
        Do(() =>
        {
            var craftFlag = Editor.CraftFlag;
            _report["loadedCraftFlag"] = craftFlag;
            var painted = EditorPaintedMeshes(craftFlag);
            _report["editorDecalMeshesLoaded"] = painted;
            Check(painted > 0, $"the loaded craft must draw its flag ({craftFlag}) on a decal mesh, painted {painted}");
            AimEditorAtCockpit(3.4, "a");
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("flags-editor-loaded.png"));
        Do(() => AimEditorAtCockpit(-3.4, "b"));
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("flags-editor-loaded-left.png"));

        // 4. The top bar's flag button picks another flag: every decal follows.
        Do(() => Editor.TopBar.FlagButton!.EmitSignal(BaseButton.SignalName.Pressed));
        Add(() => Editor.FlagPickerWindow is not null && _stepSeconds > 0.4);
        Do(() =>
        {
            var picker = Editor.FlagPickerWindow!;
            picker.Mark(CraftChoice);
            Shot("flags-editor-picker.png");
            picker.Confirm();
        });
        Add(() => Editor.FlagPickerWindow is null && _stepSeconds > 0.5);
        Do(() =>
        {
            _report["editorCraftFlag"] = Editor.CraftFlag;
            var painted = EditorPaintedMeshes(CraftChoice);
            _report["editorDecalMeshesChosen"] = painted;
            Check(Editor.CraftFlag == CraftChoice, "the chosen flag is the craft's flag");
            Check(Editor.Draft.MissionFlag == CraftChoice, "the draft holds the chosen flag");
            Check(painted > 0, $"every decal in the editor must show the chosen flag, painted {painted}");
            // Plan 2228: the decal keeps the picture's see-through pixels and its material cuts them out; the white cloth stays opaque.
            var decalTransparent = CountTransparent(FlagLibrary.DecalTexture(CraftChoice));
            var whiteTransparent = CountTransparent(FlagLibrary.WhiteDecalTexture(CraftChoice));
            var modes = EditorPaintedModes(CraftChoice);
            _report["decalTransparentPixels"] = decalTransparent;
            _report["whiteClothTransparentPixels"] = whiteTransparent;
            _report["editorDecalModes"] = modes.GroupBy(m => m).ToDictionary(g => g.Key, g => g.Count());
            Check(decalTransparent > 0, $"the chosen flag must have see-through pixels for this check, it has {decalTransparent}");
            Check(whiteTransparent == 0, $"the picture over white cloth must be opaque, {whiteTransparent} pixels are not");
            Check(modes.Count == painted && modes.All(m => m == "AlphaScissor"), $"every decal must be cut out (AlphaScissor), modes {string.Join(",", modes.Distinct())} over {modes.Count} meshes");
            AimEditorAtCockpit(3.4, "a");
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("flags-editor-chosen.png"));
        Do(() => AimEditorAtCockpit(-3.4, "b"));
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("flags-editor-chosen-left.png"));

        // 4b. The part window's decal switches: mirror the cockpit's decal, then hide it; Save keeps both in the craft's FlagDecal module.
        Do(() =>
        {
            var index = Editor.Draft.Entries.ToList().FindIndex(e => e.PartName == "Mark1Cockpit");
            _cockpitEntry = Editor.Draft.Entries[index].EntryId;
            Check(Editor.PartWindows.Open(_cockpitEntry, new Vector2(100, 380)) == "opened", "the cockpit's part window opens");
            Editor.PartWindows.Find(_cockpitEntry)!.Execute?.Invoke(Periapsis.Sim.Presentation.PartWindowModel.EditorActionFlagMirrored, 0);
        });
        Add(() => _stepSeconds > 0.4);
        Do(() =>
        {
            var mirrored = MirroredDecals();
            _report["editorMirroredDecalMeshes"] = mirrored;
            Check(mirrored > 0, $"the mirror switch must flip the decal, flipped {mirrored}");
            Check(Editor.Draft.Entries.First(e => e.EntryId == _cockpitEntry).LaunchSettings?.FlagMirrored == true, "the draft keeps the mirror switch");
            AimEditorAtCockpit(3.4, "a");
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("flags-editor-mirrored.png"));
        Do(() => Editor.PartWindows.Find(_cockpitEntry)!.Execute?.Invoke(Periapsis.Sim.Presentation.PartWindowModel.EditorActionFlagShown, 0));
        Add(() => _stepSeconds > 0.4);
        Do(() =>
        {
            var hidden = HiddenDecals();
            _report["editorHiddenDecalMeshes"] = hidden;
            Check(hidden > 0, $"the show switch must hide the decal, hidden {hidden}");
            Editor.PartWindows.CloseAll();
        });
        Add(() => _stepSeconds > 0.2);
        Do(() => Shot("flags-editor-hidden.png"));
        Do(() =>
        {
            var path = Editor.Save("Flags decal switches");
            var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
            Check(text.Contains("flagDisplayed = False") && text.Contains("isMirrored = True"), "the saved craft must carry the decal switches");
            // Back to shown and not mirrored for the launch below.
            Editor.PartWindows.Open(_cockpitEntry, new Vector2(100, 380));
            Editor.PartWindows.Find(_cockpitEntry)!.Execute?.Invoke(Periapsis.Sim.Presentation.PartWindowModel.EditorActionFlagShown, 0);
            Editor.PartWindows.Find(_cockpitEntry)!.Execute?.Invoke(Periapsis.Sim.Presentation.PartWindowModel.EditorActionFlagMirrored, 0);
            Editor.PartWindows.CloseAll();
        });
        Add(() => _stepSeconds > 0.3);

        // 5. Save writes missionFlag; launching draws the flag in flight.
        Do(() =>
        {
            var path = Editor.Save("Flags harness");
            _report["savedCraft"] = path;
            var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
            Check(text.Contains("missionFlag = " + CraftChoice), "the saved craft must carry the flag as missionFlag");
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 4.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            var launchText = Flight.LastLaunchedCraft is { } launched && File.Exists(launched) ? File.ReadAllText(launched) : "";
            Check(launchText.Contains("missionFlag = " + CraftChoice), "the launch file must carry the flag as missionFlag");
            var parts = session.World.Vessels[0].AssemblyParts!;
            _report["flightParts"] = parts.Count;
            _report["flightPartsWithFlag"] = parts.Count(p => p.Flag == CraftChoice);
            Check(parts.Count > 0 && parts.All(p => p.Flag == CraftChoice), "every part of the launched craft carries the craft's flag");
            var painted = PaintedMeshes(Flight.Vessel!.Root, CraftChoice);
            _report["flightDecalMeshes"] = painted;
            Check(painted > 0, $"the flag decals of the craft in flight must show its flag, painted {painted}");
            AimFlightAtCockpit(3.2);
        });
        Add(() => _stepSeconds > 0.5);
        Do(() => Shot("flags-flight.png"));
        Do(() => AimFlightAtCockpit(-3.2));
        Add(() => _stepSeconds > 0.5);
        Do(() =>
        {
            Shot("flags-flight-left.png");
            Flight!.FlightCamera!.ClearFreeView();
        });
    }

    private string _cockpitEntry = "";

    private int MirroredDecals()
    {
        var count = 0;
        for (var i = 0; i < Editor.Draft.Entries.Count; i++)
        {
            if (Editor.Scene.HolderAt(i) is not { } holder)
                continue;
            count += holder.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                .Count(m => m.MaterialOverride is StandardMaterial3D material && material.AlbedoTexture is not null && material.Uv1Scale.X < 0);
        }
        return count;
    }

    private int HiddenDecals()
    {
        var count = 0;
        for (var i = 0; i < Editor.Draft.Entries.Count; i++)
        {
            if (Editor.Scene.HolderAt(i) is not { } holder)
                continue;
            count += holder.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                .Count(m => m.MaterialOverride is StandardMaterial3D material && material.AlbedoTexture is not null && !m.Visible);
        }
        return count;
    }

    private int _poleSide;

    /// <summary>The camera 12 m from the pole's cloth on one of four sides round the up axis (0 to 3), looking at it.</summary>
    private void AimAtPole(int side)
    {
        _poleSide = side;
        var cloth = Flight!.Site!.PoleClothCentre;
        if (cloth is null)
        {
            Check(false, "the pole's cloth has a centre");
            return;
        }
        var up = Flight.FlightCamera!.Up.Normalized();
        var reference = Math.Abs(up.Dot(Vector3.Right)) < 0.9f ? Vector3.Right : Vector3.Forward;
        var horizontal = (reference - up * reference.Dot(up)).Normalized();
        var around = horizontal.Rotated(up, side * Mathf.Pi * 0.5f);
        Flight.FlightHud!.Visible = false;
        Flight.FlightCamera.SetFreeView(cloth.Value + around * 12f + up * 1.5f, cloth.Value, up);
    }

    private void AimEditorAtCockpit(double side, string tag)
    {
        var found = Editor.Draft.Entries.Where(e => e.PartName == "Mark1Cockpit").Take(1).ToList();
        if (found.Count == 0)
        {
            Check(false, "the Aeris 4A has a Mark1Cockpit");
            return;
        }
        var entry = found[0];
        var frames = Editor.Scene.Frames;
        var target = entry.AssemblyPose.Position;
        var position = target + new Periapsis.Sim.Math.Vec3(side, 0.5, 0.4);
        Editor.Scene.Camera.SetFreeView(frames.ToGodot(position), frames.ToGodot(target));
        Editor.Scene.Camera.Pose();
        _report["editorAim_" + tag] = new[] { position.X, position.Y, position.Z };
    }

    private void AimFlightAtCockpit(double side)
    {
        var vessel = Flight!.Vessel!;
        for (var i = 0; i < vessel.PartNodes.Count; i++)
        {
            if (vessel.PartDefinitionAt(i)?.Name != "Mark1Cockpit")
                continue;
            var cockpit = vessel.PartNodes[i].GlobalPosition;
            var basis = vessel.Root.GlobalBasis;
            var right = basis * new Vector3(1, 0, 0);
            var nose = basis * new Vector3(0, 1, 0);
            var up = Flight.FlightCamera!.Up.Normalized();
            Flight.FlightHud!.Visible = false;
            Flight.FlightCamera.SetFreeView(cockpit + right * (float)side + up * 0.5f + nose * 0.3f, cockpit, up);
            return;
        }
        Check(false, "the flight shows a Mark1Cockpit part");
    }
}
