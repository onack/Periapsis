// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Sim.Presentation;
using UnityEngine;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>A test that needs the modded copy (<c>PERIAPSIS_MOD_CORPUS</c>, an install root holding <c>GameData/DMagicOrbitalScience</c>); skipped without it.</summary>
public sealed class ModCorpusFactAttribute : FactAttribute
{
    public ModCorpusFactAttribute()
    {
        if (DMagicFromDllTests.ModRoot() is null)
            Skip = "no mod corpus; set PERIAPSIS_MOD_CORPUS to an install root with GameData/DMagicOrbitalScience";
    }
}

/// <summary>
/// Plan 1610 acceptance: the magnetometer boom's experiment (<c>dmmagBoom</c>, <c>DMModuleScienceAnimate</c>) run from DMagic's own DLL
/// through the stand-ins, against the native port (<c>mods/DMagic</c>) in a flight session on the pad.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public class DMagicFromDllTests
{
    private readonly ITestOutputHelper _out;

    public DMagicFromDllTests(ITestOutputHelper output) => _out = output;

    internal static string? ModRoot()
    {
        var root = Environment.GetEnvironmentVariable("PERIAPSIS_MOD_CORPUS");
        // Plan 1759: a corpus of Kerbal Planetary Base Systems alone (a copy of the install with that mod) is a corpus too.
        return root is not null && (Directory.Exists(Path.Combine(root, "GameData", "DMagicOrbitalScience", "Plugins"))
            || Directory.Exists(Path.Combine(root, "GameData", "PlanetaryBaseInc", "BaseSystem", "Plugins"))
            // Plan 1769: a corpus of Procedural Parts alone (a copy of the install with that mod and its dependencies) is a corpus too.
            || Directory.Exists(Path.Combine(root, "GameData", "ProceduralParts", "Plugins"))) ? root : null;
    }

    private const string Part = "dmmagBoom";
    private const string Module = "DMModuleScienceAnimate";

    private static string CraftText() =>
        "ship = DM Test\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Part + "_200\n\tattN = top," + Part + "_200_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = " + Part + "_200\n\tpos = 0,0.84,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n";

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    [ModCorpusFact]
    public void Dmagic_magnetometer_from_its_own_dll_matches_its_config()
    {
        // Plan 1976: the native port no longer carries the magnetometer (plan 1728 dropped the DMagic port), so the reference is the mod's own
        // MODULE config (MagBoom.cfg) and the session's science subject, not a port result.
        var root = ModRoot()!;
        var gameData = Path.Combine(root, "GameData");

        // ---- the session's science subject, in a flight session on the pad ----
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1610-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "dm.craft");
        File.WriteAllText(craft, CraftText());
        var data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Run(s, 2);
        var subject = s.CurrentScienceSubject("magScan")!.Value;
        var biome = s.CurrentBiome;
        var body = s.DebugBodies().First(b => b.Name == subject.BodyName);

        // ---- the DLL ----
        var loader = NativeModLoader.Load(gameData, "DMagicOrbitalScience");
        _out.WriteLine($"DLL: {loader.Assemblies.Count} assemblies, {loader.Modules.Count} part module classes, {loader.Addons.Count} addons, {loader.Failures.Count} types failed to load");
        foreach (var f in loader.Failures)
            _out.WriteLine("  type failed: " + f.Type + ": " + f.Reason);
        Assert.True(loader.Modules.ContainsKey(Module));

        var database = ConfigDatabase.ForInstall(root);
        var world = new NativeWorld(s.ScienceExperiments, s.ScienceBodies, database);
        world.Runtime.LogSink = (k, t) => _out.WriteLine($"  [{k}] {t.Split('\n')[0]}");
        var view = new VesselView(subject.BodyName, body.AtmosphereTopAltitude is > 0, body.AtmosphereTopAltitude ?? 0, Vessel.Situations.PRELAUNCH, 70, 0, 0,
            biome is { IsFacility: true } b ? b.Key : "", biome is { IsFacility: false } b2 ? b2.Name : "");
        world.Mirror(view);
        loader.StartAddons(KSPAddon.Startup.MainMenu, new HashSet<Type>());
        world.Tick(0.02); // the addons' Start (DMagic's config loader makes its own events here)

        var definition = data.Parts.Value!.ByName[Part];
        var host = NativePartHost.Create(world, definition, n => n == Module ? loader.Resolve(n, force: true) : null, 200, Clips(gameData, definition), PartModule.StartState.PreLaunch);
        var (m, configIndex) = Assert.Single(host.Modules);
        // Fields: the DLL's values from the config (MagBoom.cfg's MODULE DMModuleScienceAnimate block).
        string F(string n) => ConfigNode.Format(m.Fields[n]?.GetValue(m) ?? m.GetType().GetField(n)!.GetValue(m));
        Assert.Equal("magScan", F("experimentID"));
        Assert.Equal(1.0, double.Parse(F("xmitDataScalar"), System.Globalization.CultureInfo.InvariantCulture), 6);
        Assert.True(F("rerunnable") == "True");
        Assert.True(F("dataIsCollectable") == "True");
        Assert.Equal("8", F("usageReqMaskExternal"));
        Assert.Equal(1.2, double.Parse(F("interactionRange"), System.Globalization.CultureInfo.InvariantCulture), 6);
        Assert.Equal("Log Magnetometer Data", F("experimentActionName"));
        Assert.Equal("The magnetometer is not suitable for use during atmospheric flight, try again on the ground or in space.", F("customFailMessage"));

        // Events after the DLL's OnStart and first Update.
        world.Tick(0.02);
        var shown = m.Events.Where(e => e.active && (e.guiActive || e.guiActiveUnfocused)).Select(e => e.name + "=" + e.guiName + (e.guiActive ? "" : " (outside)")).ToList();
        _out.WriteLine("DLL events shown: " + string.Join(" | ", shown));
        Assert.Equal("Log Magnetometer Data", m.Events["DeployExperiment"].guiName);
        Assert.True(m.Events["DeployExperiment"].active);
        Assert.Equal("Toggle Magnetometer", m.Events["toggleEvent"].guiName);
        Assert.True(m.Events["toggleEvent"].guiActive);
        Assert.False(m.Events["deployEvent"].guiActive); // showStartEvent = false

        // Run: the DLL deploys the boom, waits for the clip (experimentWaitForAnimation), then files the result.
        m.Events["DeployExperiment"].Invoke();
        var wait = (float)m.GetType().GetField("waitForAnimationTime")!.GetValue(m)!;
        _out.WriteLine($"DLL wait for the clip: {wait} s; messages: {string.Join(" | ", Periapsis.ModHost.Native.Game.GameHooks.Messages.Select(x => x.message))}");
        Assert.True(wait > 0);
        var container = (IScienceDataContainer)m;
        Assert.Equal(0, container.GetScienceCount());
        for (var t = 0.0; t < wait + 0.1; t += 0.02)
            world.Tick(0.02);
        var got = Assert.Single(container.GetData());
        _out.WriteLine($"DLL: {got.subjectID} amount {got.dataAmount} xmit {got.baseTransmitValue}; result pages {Periapsis.ModHost.Native.Game.GameHooks.ResultPages.Count}");
        Assert.False(string.IsNullOrEmpty(got.subjectID));
        Assert.True(got.dataAmount > 0);
        Assert.Equal(1.0, got.baseTransmitValue, 6);
        Assert.True((bool)m.GetType().GetField("Deployed")!.GetValue(m)!);
        Assert.True(container.IsRerunnable());

        // Saved state: persistent fields and the result; a fresh DLL module loads it back with the same data.
        var saved = host.Save()[0];
        _out.WriteLine("saved:\n" + saved);
        Assert.Equal(Module, saved.GetValue("name"));
        Assert.Equal("True", saved.GetValue("Deployed"));
        Assert.Equal("True", saved.GetValue("IsDeployed"));
        Assert.Equal(got.subjectID, saved.GetNode("ScienceData")!.GetValue("subjectID"));
        var again = (IScienceDataContainer)host.Part.AddModule(loader.Modules[Module], Module);
        world.Runtime.Guard(() => ((PartModule)again).Load(saved));
        var back = Assert.Single(again.GetData());
        Assert.Equal(got.subjectID, back.subjectID);
        Assert.Equal(got.dataAmount, back.dataAmount, 6);

        var exceptions = world.Runtime.Log.Where(l => l.Kind == Periapsis.ModHost.Native.Engine.LogKind.Exception).ToList();
        _out.WriteLine($"exceptions logged: {exceptions.Count}");
        foreach (var e in exceptions)
            _out.WriteLine("  " + e.Text.Split('\n')[0]);
    }

    /// <summary>The model's clips (name, seconds), read from the part's .mu files by our model reader.</summary>
    private static List<(string, double)> Clips(string gameData, PartDefinition definition)
    {
        var list = new List<(string, double)>();
        foreach (var model in definition.SourceNode.Nodes.Where(n => n.Name == "MODEL"))
            foreach (var url in model.GetValues("model"))
            {
                var path = Path.Combine(gameData, url.Replace('/', Path.DirectorySeparatorChar) + ".mu");
                if (!File.Exists(path))
                    continue;
                foreach (var a in ModelExtractCache.ExtractFile(path).Animations)
                    foreach (var c in a.Clips)
                        list.Add((c.Name, c.Duration));
            }
        return list;
    }
}
