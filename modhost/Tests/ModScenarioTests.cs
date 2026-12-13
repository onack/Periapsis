// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1620: real mods across scenes. DMagic's scenario module (<c>DMScienceScenario</c>, its recovered-science ledger) lives in the space centre, editor,
/// flight and tracking station; a record it takes in flight is written by its own <c>OnSave</c>, carried in the save text, and read back by its own
/// <c>OnLoad</c> in a new provider's space centre. The record is put in through the scenario's own (internal) <c>RecordNewScience</c>, which DMagic's
/// transmission and recovery watchers call [P: the method name and parameters are DMagic.dll's metadata, modsigs]. Also: which corpus mods put a toolbar
/// button up in the space centre and the editor.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModScenarioTests : IDisposable
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;

    public ModScenarioTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private (NativeModuleProvider, List<string>) Provider(params string[] folders)
    {
        var exceptions = new List<string>();
        // Plan 1628: the line and the first two frames, so an exception names where it came from.
        var p = new NativeModuleProvider(CorpusCopy.Content(folders), CorpusCopy.Folders(folders, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(2).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        return (p, exceptions);
    }

    private static object? Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(target, args);

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void DMagic_science_scenario_saves_and_loads_through_its_own_code()
    {
        var (p, exceptions) = Provider("DMagicOrbitalScience");
        p.EnterScene(ExternalScene.Flight);
        var scenario = Assert.Single(p.Scenarios, s => s.GetType().Name == "DMScienceScenario");
        Assert.Equal(0, (int)scenario.GetType().GetProperty("RecoveredDMScienceCount")!.GetValue(scenario)!);
        // title, base value, subject value, science, cap
        Call(scenario, "RecordNewScience", "Magnetometer Report from orbit", 5f, 1f, 4f, 10f);
        Assert.Equal(1, (int)scenario.GetType().GetProperty("RecoveredDMScienceCount")!.GetValue(scenario)!);

        p.EnterScene(ExternalScene.SpaceCentre); // the flight's scenario saves on the way out
        var text = p.SaveScenarios();
        _out.WriteLine(text);
        Assert.NotNull(text);
        Assert.Contains("DMScienceScenario", text);
        Assert.Contains("Magnetometer Report from orbit", text);

        var (q, exceptions2) = Provider("DMagicOrbitalScience");
        q.LoadScenarios(text);
        q.EnterScene(ExternalScene.SpaceCentre);
        var loaded = Assert.Single(q.Scenarios, s => s.GetType().Name == "DMScienceScenario");
        Assert.Equal(1, (int)loaded.GetType().GetProperty("RecoveredDMScienceCount")!.GetValue(loaded)!);
        var data = Call(loaded, "getDMScience", "Magnetometer Report from orbit", false);
        Assert.NotNull(data);
        float Get(string name) => (float)data!.GetType().GetProperty(name)!.GetValue(data)!;
        _out.WriteLine($"loaded: base {Get("BaseValue")} scival {Get("SciVal")} science {Get("Science")} cap {Get("Cap")}");
        Assert.Equal(5f, Get("BaseValue"), 3);
        Assert.Equal(10f, Get("Cap"), 3);
        Assert.Equal(4f, Get("Science"), 3);
        foreach (var e in exceptions.Concat(exceptions2))
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
        Assert.Empty(exceptions2);
    }

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void From_the_space_centre_the_first_flight_step_enters_the_flight_scene()
    {
        var (p, exceptions) = Provider("NearFutureElectrical");
        p.EnterScene(ExternalScene.SpaceCentre);
        Assert.Empty(p.ToolbarButtons()); // Near Future Electrical's two windows are flight addons
        var (s, _) = NearFutureReactorTests.Fly(p, "capacitor-0625", "reactor-0625"); // each window's button needs its part on the craft
        Assert.Equal(ExternalScene.Flight, p.Scene);
        Assert.Equal(2, p.ToolbarButtons().Count);
        Assert.Equal(2, p.FlightAddons.Count);
        Assert.Empty(exceptions);
        GC.KeepAlive(s);
    }

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Toolbar_buttons_of_the_space_centre_and_editor_scenes_are_counted()
    {
        foreach (var (folder, scene) in new[]
                 {
                     ("SCANsat", ExternalScene.SpaceCentre), ("SystemHeat", ExternalScene.Editor), ("DynamicBatteryStorage", ExternalScene.Editor),
                     ("NearFutureElectrical", ExternalScene.Editor), ("WildBlueIndustries", ExternalScene.Editor),
                 })
        {
            var (p, exceptions) = Provider(folder);
            // Plan 1628: the scene's bodies first, as the head gives them; the null home body was the one exception each of SCANsat, SystemHeat and
            // Dynamic Battery Storage printed here.
            ModBundleTests.SupplyBodies(p);
            p.EnterScene(scene);
            for (var i = 0; i < 5; i++)
                p.SceneStep(0.02);
            var buttons = p.ToolbarButtons();
            _out.WriteLine($"{folder} in {scene}: addons {p.SceneAddons.Count}, buttons {buttons.Count} [{string.Join(", ", buttons.Select(b => b.Owner + ":" + b.TextureName))}], " +
                $"exceptions {exceptions.Count} {string.Join(" | ", exceptions.Distinct().Take(3))}");
            foreach (var b in buttons)
            {
                p.ToolbarPress(b.Key);
                p.SceneStep(0.02);
                _out.WriteLine($"  pressed {b.Owner}: windows {p.GuiWindows().Count(w => !w.Screen)}, exceptions {exceptions.Count}");
            }
            ExternalModules.Provider = null;
            Assert.Empty(exceptions);
        }
    }
}
