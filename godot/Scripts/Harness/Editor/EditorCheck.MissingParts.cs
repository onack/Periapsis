// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>editor-missing-parts</c> scenario (plan 663, refused by plan 2286, phase 6 of plan 623): a craft file that names a part the install does not hold (a pack that was
/// uninstalled) is opened in the editor, and the original game refuses it. The editor must refuse the load, the status line must name the missing part, and the file on disk must be
/// left as it was. The craft is also written into the game's own <c>Ships/VAB</c>, so the Load picker lists it and must mark it as missing parts (screenshot
/// <c>editor-missing-parts.png</c>). Arguments as for <c>editor</c>. Writes <c>harness-editor-missing-parts.json</c>.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>The missing-parts scenario (plan 663, <c>EditorCheck.MissingParts.cs</c>).</summary>
    public const string MissingPartsScenario = "editor-missing-parts";

    private bool _missingPartsMode;

    private const string MissingPartName = "zzPackFuelTank";

    private const string MissingPartsCraftName = "missing-part-demo";

    private static string MissingPartsCraftText() => string.Join("\n",
        "ship = Missing Part Demo",
        "version = 1.12.5",
        "type = VAB",
        "PART",
        "{",
        "\tpart = mk1pod.v2_100",
        "\tpos = 0,15,0",
        "\trot = 0,0,0,1",
        "\tlink = " + MissingPartName + "_101",
        "\tattN = bottom," + MissingPartName + "_101",
        "}",
        "PART",
        "{",
        "\tpart = " + MissingPartName + "_101",
        "\tpos = 0,13.4,0",
        "\trot = 0,0,0,1",
        "\tlink = liquidEngine_102",
        "\tattN = top,mk1pod.v2_100",
        "\tattN = bottom,liquidEngine_102",
        "\tMODULE",
        "\t{",
        "\t\tname = ModuleZzPackModule",
        "\t\tdepth = 3",
        "\t}",
        "}",
        "PART",
        "{",
        "\tpart = liquidEngine_102",
        "\tpos = 0,11.9,0",
        "\trot = 0,0,0,1",
        "\tattN = top," + MissingPartName + "_101",
        "}",
        "");

    private void AddMissingPartsScript()
    {
        OpenAndWait(CraftFacility.Vab);
        var path = Path.Combine(_outDir, MissingPartsCraftName + ".craft");
        var gamePath = Path.Combine(new GameFolder(_flow.SavesRoot).ShipsVabPath(Flight!.ActiveGameSlug!), MissingPartsCraftName + ".craft");
        Do(() =>
        {
            File.WriteAllText(path, MissingPartsCraftText());
            Directory.CreateDirectory(Path.GetDirectoryName(gamePath)!);
            File.WriteAllText(gamePath, MissingPartsCraftText());
            Check(!_catalogue.TryGet(MissingPartName, out _), "the part the craft names must not be in the catalogue");
            Check(!Editor.LoadFile(path), "a craft with a part that is not installed must be refused by the editor load");
        });
        Add(() => _stepSeconds > 0.8);
        Do(() =>
        {
            var note = Editor.LastNote;
            _report["statusNote"] = note;
            Check(note.Contains(MissingPartName) && note.Contains("not installed"), "the status line must name the missing part: " + note);
            Check(File.ReadAllText(path) == MissingPartsCraftText(), "the craft file on disk must be left as it was");
            Editor.OpenLoad();
            var picker = Editor.OpenPicker;
            picker?.SelectTab(CraftSource.Game);
            var button = picker?.ButtonFor(MissingPartsCraftName);
            var mark = button?.GetNodeOrNull<Button>("Row/MissingParts");
            _report["pickerMark"] = mark is null ? null : mark.TooltipText;
            Check(picker is not null && button is not null && button.Visible, "the Load picker must list the craft with the missing parts");
            Check(mark is not null && mark.TooltipText.Contains(MissingPartName), "the craft's row must carry the missing-parts mark, naming the part in its tooltip");
        });
        Add(() => _stepSeconds > 0.8);
        Do(() => Shot("editor-missing-parts.png"));
    }
}
