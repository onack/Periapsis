// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1644: a game with all sixteen mods, saved and resumed at the layer. A career space centre (Contract Configurator's offers unlocked by the home
/// orbit, one accepted), then a flight in orbit with SCANsat's radar altimeter (scanning), a B9 part (a subtype switched), a SystemHeat heat sink (its
/// loop stepping) and Dynamic Battery Storage's vessel data. What the head writes into a save is kept: each part's and the vessel's module text (the
/// world's external module states) and the scenario text. A second provider (a new game process as far as the layer goes) reads them back into a
/// new flight of the same craft; each mod's state is compared, with 0 exceptions. [P: one process, so a mod's static fields survive between the two
/// providers; the Godot two-launch run of plan 1644 covers the contract half across real processes.]
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModSetRoundTripTests : IDisposable
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public ModSetRoundTripTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        ExternalModules.Provider = null;
        UnityEngine.Time.PeriapsisRealtime = null;
        ContractConfiguratorTests.ForgetContracts();
        var rt = Periapsis.ModHost.Native.Engine.EngineRuntime.Current;
        foreach (var g in rt.Objects.ToList())
            if ((bool)g && g.GetComponents<UnityEngine.Component>().Any(c => c.GetType().Assembly.GetName().Name is "ContractConfigurator" or "SCANsat"))
                rt.DestroyNow(g);
    }

    private const string Scanner = ScansatFlightTests.Scanner;
    private const string B9Part = "B9_Aero_HL_Extension_A";
    private const string Sink = "systemheat-sink-1";

    private static string Craft()
    {
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1644-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "roundtrip.craft");
        File.WriteAllText(craft, "ship = Round Trip\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Scanner + "_200\n\tlink = " + B9Part + "_300\n"
            + "\tattN = top," + Scanner + "_200_0|0|0\n\tattN = bottom," + B9Part + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Scanner + "_200\n\tpos = 0,0.84,0\n\trot = 0,0,0,1\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + B9Part + "_300\n\tpos = 0,-1.5,0\n\trot = 0,0,0,1\n\tlink = " + Sink + "_400\n\tattN = top,mk1pod.v2_100_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Sink + "_400\n\tpos = 0.65,-1.5,0\n\trot = 0,0,0,1\n\tsrfN = srfAttach," + B9Part + "_300\n}\n");
        return craft;
    }

    private (NativeModuleProvider P, List<string> Exceptions) Provider()
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(ModSetEditorTests.Folders), CorpusCopy.Folders(ModSetEditorTests.Folders, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = p;
        return (p, exceptions);
    }

    /// <summary>What is compared after the resume, read from the mods' own objects (plan 1647: through <see cref="ModStateProbe"/>, the heat loops too).</summary>
    private sealed record State(double Coverage, bool Scanning, string Subtype, string SinkSaved, string Loops, bool DbsReady, string? ContractId, string ContractParams);

    private State Read(NativeModuleProvider p, IExternalModuleProvider ip)
    {
        var s = ModStateProbe.Read(p, Scanner, B9Part, Sink);
        var contract = ip.ActiveContracts().FirstOrDefault();
        // Plan 1795: the craft's parts sit on their own stand-in vessel (the one in orbit), not always the active one.
        var craftVessel = ModStateProbe.VesselWith(p, Scanner) ?? p.World!.Vessel;
        _out.WriteLine($"craft vessel: loaded {craftVessel.loaded}, active {craftVessel == p.World!.Vessel}, parts {craftVessel.parts.Count}");
        _out.WriteLine("heat module: " + ModStateProbe.HeatModuleMembers(craftVessel));
        if (Environment.GetEnvironmentVariable("PERIAPSIS_SH_TOKENS") == "1" && NativeWorld.VesselModuleOf(craftVessel, "SystemHeatVessel") is { } shv)
            foreach (var mi in shv.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                _out.WriteLine($"tokens SystemHeatVessel.{mi.Name}: " + string.Join(" ", NativeLoadCensus.MembersUsed(mi)));
        return new State(s.Coverage, s.Scanning, s.Subtype, s.SinkSaved, string.Join(" ", s.Loops.Select(l => $"loop {l.Id}: nominal {l.Nominal} K, {l.Members} members, {l.Temperature:F2} K")),
            s.DbsReady, contract?.Id, contract is null ? "" : string.Join(",", contract.Parameters.Select(x => x.Title + "=" + x.State)));
    }

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void A_career_with_all_sixteen_mods_survives_save_and_resume()
    {
        var root = ModTier.RootRequiredIn("modtest", Needs);
        UnityEngine.Time.PeriapsisRealtime = () => 100f + Periapsis.ModHost.Native.Engine.EngineRuntime.Current.FrameCount * 0.02f;
        var craft = Craft();
        _data = InstallDataCache.For(root);

        // Play: the career's space centre, the pack's offers once the home orbit is reached, one accepted.
        var (p, exceptions) = Provider();
        IExternalModuleProvider ip = p;
        ModBundleTests.SupplyBodies(p);
        var career = new ExternalCareer(true, 25000, 0, 0, ExternalCareer.FromMilestones(new[] { "Orbit:Homeworld" }));
        ip.SupplyCareer(career);
        p.EnterScene(ExternalScene.SpaceCentre);
        ip.SupplyCareer(career);
        for (var i = 0; i < 300 && ip.OfferedContracts().Count == 0; i++)
            p.SceneStep(0.02);
        var offer = ip.OfferedContracts().FirstOrDefault();
        Assert.NotNull(offer);
        Assert.True(ip.AcceptContract(offer!.Id), "the offered contract is accepted");

        // The flight: in orbit, scanning, a subtype switched, the heat loop stepping.
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, AltitudeMetres = 100_000 }).Session!;
        for (var i = 0; i < 10; i++)
            s.Step(0.02, 1.0);
        Assert.True(ModStateProbe.StartScan(p, Scanner), "the scanner started");
        Assert.True(ModStateProbe.SwitchSubtype(p, B9Part, "MonoPropellant"), "the subtype switched");
        for (var i = 0; i < 300; i++)
            s.Step(0.02, 1.0);
        for (var i = 0; i < 100; i++)
            s.Step(1.0, 50.0);
        var before = Read(p, ip);
        _out.WriteLine("before: " + before);

        // Save: what the head writes (the world's module states after a step, the scenario text).
        s.Step(0.02, 1.0);
        var states = s.World.Vessels.Select(x => x.ExternalModuleStates).ToList();
        var scenarios = ip.SaveScenarios();
        Assert.NotNull(scenarios);
        foreach (var kv in states[0] ?? new Dictionary<string, string>())
            _out.WriteLine($"saved {kv.Key}: {kv.Value.Length} chars");
        var firstExceptions = exceptions.ToList();

        // Resume: a new provider reads the scenarios, a new flight of the same craft gets the saved module states before its first step.
        ExternalModules.Provider = null;
        Contracts.ContractSystem.Instance.Contracts.Clear();
        var (q, again) = Provider();
        IExternalModuleProvider iq = q;
        ModBundleTests.SupplyBodies(q);
        iq.LoadScenarios(scenarios);
        iq.SupplyCareer(career);
        var t = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, AltitudeMetres = 100_000 }).Session!;
        for (var k = 0; k < t.World.Vessels.Count && k < states.Count; k++)
            t.World.SetExternalModuleStates(k, states[k]);
        for (var i = 0; i < 10; i++)
            t.Step(0.02, 1.0);
        var after = Read(q, iq);
        _out.WriteLine("after:  " + after);
        foreach (var e in firstExceptions.Concat(again).Distinct())
            _out.WriteLine("exception: " + e);

        Assert.True(before.Coverage > 0, "SCANsat scanned: " + before.Coverage);
        Assert.True(after.Coverage >= before.Coverage - 1e-9, $"SCANsat coverage kept: {before.Coverage} -> {after.Coverage}");
        Assert.True(before.Scanning && after.Scanning, "the scanner is still scanning");
        Assert.Equal("MonoPropellant", before.Subtype);
        Assert.Equal(before.Subtype, after.Subtype);
        Assert.Equal(before.SinkSaved.Split(';').Where(x => x.StartsWith("loopID", StringComparison.Ordinal)), after.SinkSaved.Split(';').Where(x => x.StartsWith("loopID", StringComparison.Ordinal)));
        Assert.True(before.DbsReady && after.DbsReady, "Dynamic Battery Storage's vessel data is built");
        // Plan 1647: the heat loop itself (id, nominal temperature, members) is the same after the resume.
        Assert.NotEqual("", before.Loops);
        string LoopKey(string loops) => string.Join(" ", loops.Split(" loop ").Select(l => l.Split(", ").Take(2).Aggregate((a, b) => a + ", " + b)));
        Assert.Equal(LoopKey(before.Loops), LoopKey(after.Loops));
        Assert.Equal(offer.Id, before.ContractId);
        Assert.Equal(before.ContractId, after.ContractId);
        Assert.Equal(before.ContractParams, after.ContractParams);
        Assert.Empty(firstExceptions);
        Assert.Empty(again);
        GC.KeepAlive(s);
        GC.KeepAlive(t);
    }
}
