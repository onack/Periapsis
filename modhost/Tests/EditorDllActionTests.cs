// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1614 item 2 (corpus): the editor offers a DLL module's own actions for action groups (the port's duplicates hidden), the assignment is written into
/// the craft file as the original keys it (module, ordinal, action) and a flight of that craft fires the DLL action from the group.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class EditorDllActionTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience", "NearFutureElectrical" };

    private const string Part = "dmmagBoom";
    private readonly ITestOutputHelper _out;
    private int _exceptions;

    public EditorDllActionTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("DMagicOrbitalScience", "NearFutureElectrical")]
    public void A_dll_action_assigned_in_the_editor_is_saved_in_the_craft_and_fires_in_flight()
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var def = data.Parts.Value!.ByName[Part];
        var port = ActionCatalogue.For(def);
        foreach (var a in port)
            _out.WriteLine($"  port action {a.Kind} {a.Key.Module}/{a.Key.Ordinal}/{a.Key.Action} '{a.Label}'");

        var provider = CorpusCopy.Provider(new[] { "DMagicOrbitalScience" });
        provider.Log = (k, t) =>
        {
            if (k != "Exception")
                return;
            _exceptions++;
            _out.WriteLine("  [exception] " + t.Split('\n')[0]);
        };
        ExternalModules.Provider = provider;
        var editor = ExternalModules.EditorActions(def);
        foreach (var a in editor)
            _out.WriteLine($"  editor action {a.Kind} {a.Key.Module}/{a.Key.Ordinal}/{a.Key.Action} '{a.Label}' default {a.Default}");
        var dll = editor.Where(a => a.Kind == PartActionKind.External).ToList();
        Assert.NotEmpty(dll);
        Assert.DoesNotContain(editor, a => a.Kind == PartActionKind.AnimationToggle);
        Assert.DoesNotContain(dll, a => a.Key.Action is "DeployAction" or "ResetAction");
        var toggle = dll.First(a => a.Key.Action.Contains("toggle", StringComparison.OrdinalIgnoreCase));

        // What the editor's craft writer puts into the part for that assignment.
        var nodes = new List<Periapsis.Data.Config.ConfigNode>();
        var elements = new List<Periapsis.Data.Config.ConfigElement>();
        CraftActionGroups.Append(def, ActionCatalogue.Set(null, toggle, ActionGroupFlags.Custom01), nodes, elements);
        var partBody = ConfigWriter.WriteToString(new Periapsis.Data.Config.ConfigFile(elements));
        _out.WriteLine("written:\n" + partBody);
        Assert.Contains(toggle.Key.Action, partBody, StringComparison.Ordinal);

        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1614ed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "dm.craft");
        File.WriteAllText(craft, "ship = DM Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Part + "_200\n\tattN = top," + Part + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Part + "_200\n\tpos = 0,0.84,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|0|0\n" + partBody + "\n}\n");
        try
        {
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
            for (var i = 0; i < 10; i++)
                s.Step(0.02);
            var entries = s.ActionGroupEntries(0, ActionGroupFlags.Custom01);
            foreach (var e in entries)
                _out.WriteLine($"  Custom01: {e.Action.Kind} {e.Action.Key.Module}/{e.Action.Key.Action}");
            Assert.Contains(entries, e => e.Action.Kind == PartActionKind.External && e.Action.Key == toggle.Key);
            var result = s.TriggerActionGroup(ActionGroupFlags.Custom01);
            _out.WriteLine($"group ran {result.Ran}, message '{result.Message}'; exceptions {_exceptions}");
            Assert.True(result.Ran >= 1);
            Assert.Equal(0, _exceptions);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>Plan 1615 item 3: a DLL module's editor fields (<c>guiActiveEditor</c>) reach the editor's part window, read from the module after its editor start.</summary>
    [ModFact("DMagicOrbitalScience", "NearFutureElectrical")]
    public void Dll_editor_fields_are_the_editor_part_windows_lines()
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var provider = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
            {
                _exceptions++;
                _out.WriteLine("  [exception] " + t.Split('\n')[0]);
            }
        };
        Assert.Empty(ExternalModules.EditorReadouts(data.Parts.Value!.ByName["capacitor-0625"])); // no provider: nothing
        ExternalModules.Provider = provider;
        var total = 0;
        foreach (var name in new[] { "capacitor-0625", "reactor-0625" })
        {
            var lines = ExternalModules.EditorReadouts(data.Parts.Value!.ByName[name]);
            foreach (var (label, value) in lines)
                _out.WriteLine($"  {name} editor: {label}: {value}");
            total += lines.Count;
        }
        Assert.True(total > 0, "the DLL modules show editor fields");
        Assert.Equal(0, _exceptions);
    }

    /// <summary>
    /// Plan 1616 item 3: a DLL module's editor control edited in the editor's part window reaches the DLL module (its own clamp), is kept in the draft, written
    /// into the craft file's MODULE node, read back by the editor, and the flight of that craft starts the DLL module with it.
    /// </summary>
    [ModFact("DMagicOrbitalScience", "NearFutureElectrical")]
    public void A_dll_field_edited_in_the_editor_is_saved_in_the_craft_and_restored_in_flight()
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var catalogue = data.Parts.Value!;
        var provider = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
            {
                _exceptions++;
                _out.WriteLine("  [exception] " + t.Split('\n')[0]);
            }
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1616ed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var craft = Path.Combine(dir, "cap.craft");
            File.WriteAllText(craft, "ship = Cap Test\nversion = periapsis-test\ntype = VAB\n\n"
                + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = capacitor-0625_200\n\tattN = bottom,capacitor-0625_200_0|-0.4|0\n}\n\n"
                + "PART\n{\n\tpart = capacitor-0625_200\n\tpos = 0,-0.5,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n}\n");
            var load = EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(File.ReadAllText(craft)), catalogue);
            var draft = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(load).Draft;
            var entry = draft.Entries.First(e => e.PartName == "capacitor-0625").EntryId;
            var def = catalogue.ByName["capacitor-0625"];

            var window = PartWindowModel.BuildEditor(draft, entry, def, "capacitor");
            foreach (var s in window.Sliders)
                _out.WriteLine($"  editor slider {s.Id} '{s.Label}' {s.Value} [{s.Min}, {s.Max}]");
            foreach (var a in window.Actions)
                _out.WriteLine($"  editor action {a.Id} '{a.Label}'");
            var slider = window.Sliders.First(s => s.Id.StartsWith(DemoFreePlaySession.ActionExternalFieldPrefix, StringComparison.Ordinal));
            var wanted = slider.Min + (slider.Max - slider.Min) * 0.5;
            Assert.Null(PartWindowModel.ApplyEditor(draft, entry, def, slider.Id, wanted));
            var after = PartWindowModel.BuildEditor(draft, entry, def, "capacitor").Sliders.First(s => s.Id == slider.Id);
            _out.WriteLine($"  set {slider.Label} to {wanted}: the DLL holds {after.Value}");
            Assert.Equal(wanted, after.Value, System.Math.Max(1e-6, (slider.Max - slider.Min) * 0.01));
            var fieldName = slider.Id.Split(':')[^1];

            var path = EditorCraftFiles.SaveTo(draft, catalogue, "Cap Test", Path.Combine(dir, "saved.craft"));
            var text = File.ReadAllText(path);
            _out.WriteLine(text);
            var reloaded = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(
                EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(text), catalogue)).Draft;
            var reloadedEntry = reloaded.Entries.First(e => e.PartName == "capacitor-0625").EntryId;
            Assert.Equal(after.Value, PartWindowModel.BuildEditor(reloaded, reloadedEntry, def, "capacitor").Sliders.First(s => s.Id == slider.Id).Value, 1e-6);
            // A second save writes the node once (the writer no longer adds into the draft's own node).
            var again = File.ReadAllText(EditorCraftFiles.SaveTo(draft, catalogue, "Cap Test", Path.Combine(dir, "again.craft")));
            Assert.Equal(text.Split(fieldName).Length, again.Split(fieldName).Length);

            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = path, Data = data, SpawnOnPad = true }).Session!;
            for (var i = 0; i < 10; i++)
                session.Step(0.02);
            var module = FlightGlobals.Vessels.SelectMany(v => v.parts).Where(p => p.partName == "capacitor-0625").SelectMany(p => p.Modules.Cast<PartModule>())
                .First(m => m.Fields[fieldName] is not null);
            var inFlight = System.Convert.ToDouble(module.Fields[fieldName]!.GetValue(module), System.Globalization.CultureInfo.InvariantCulture);
            _out.WriteLine($"  in flight {fieldName} = {inFlight}");
            Assert.Equal(after.Value, inFlight, 1e-4);
            Assert.Equal(0, _exceptions);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
