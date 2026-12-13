// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1635: Contract Configurator from its own DLL, with the contract packs of the corpus (SCANsat's CONTRACT_TYPE configs). The planetary system
/// spawns (its loader addon reads the contract types), the space centre starts, the contract system asks every contract class to generate, and mission
/// control lists what was offered. Plan 1636: the loader finishes (it waits for the main menu), the types expand over the bodies with ground, and its
/// pre-loader generates contracts once the home body's orbit is reached; those are what it offers (its mission control lists them).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ContractConfiguratorTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "ContractConfigurator", "SCANsat" };

    private readonly ITestOutputHelper _out;

    public ContractConfiguratorTests(ITestOutputHelper o) => _out = o;

    /// <summary>Contract Configurator keeps its loader objects across scenes; they go with this test, so later tests of other mods do not hear it.</summary>
    public void Dispose()
    {
        ExternalModules.Provider = null;
        UnityEngine.Time.PeriapsisRealtime = null;
        ForgetContracts();
        Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = null;
        var rt = Periapsis.ModHost.Native.Engine.EngineRuntime.Current;
        foreach (var g in rt.Objects.ToList())
            if ((bool)g && g.GetComponents<UnityEngine.Component>().Any(c => c.GetType().Assembly.GetName().Name is "ContractConfigurator" or "SCANsat"))
                rt.DestroyNow(g);
    }

    /// <summary>The Contract Configurator assembly this test's world runs (an earlier test in the process may have loaded another copy).</summary>
    private static System.Reflection.Assembly Cc() =>
        Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects.Where(g => (bool)g)
            .SelectMany(g => g.GetComponents<UnityEngine.Component>())
            .First(c => c.GetType().FullName == "ContractConfigurator.ContractPreLoader").GetType().Assembly;

    /// <summary>Plan 1644: the process-wide contract lists start empty (another test's offered or accepted contracts are not this test's).</summary>
    internal static void ForgetContracts()
    {
        Contracts.ContractSystem.Instance.Contracts.Clear();
        lock (Contracts.Contract.PeriapsisMade)
            Contracts.Contract.PeriapsisMade.Clear();
    }

    [ModFact("000_Harmony", "ContractConfigurator", "SCANsat")]
    public void Contract_types_load_and_contracts_are_offered_in_the_space_centre()
    {
        ForgetContracts();
        var exceptions = new List<string>();
        var located = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "000_Harmony", "ContractConfigurator", "SCANsat" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is "Exception")
                {
                    var lines = t.Split('\n');
                    exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
                }
                else if (t.Contains("ContractConfigurator", StringComparison.Ordinal))
                    _out.WriteLine("log " + k + ": " + string.Join(" | ", t.Split('\n').Take(2)));
            },
        };
        Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = e =>
        {
            var f = new System.Diagnostics.StackTrace(e).GetFrame(0);
            if (f?.GetMethod() is { } m)
                located.Add(m.DeclaringType?.Name + "." + m.Name + " @IL " + f.GetILOffset() + ": " + NativeLoadCensus.MemberBefore(m, f.GetILOffset()));
        };
        ExternalModules.Provider = p;
        // Its pre-loader waits 30 real seconds after start before it generates (the original reaches the space centre later than that); the test's
        // clock starts past it and runs with the frames.
        UnityEngine.Time.PeriapsisRealtime = () => 100f + Periapsis.ModHost.Native.Engine.EngineRuntime.Current.FrameCount * 0.02f;
        ModBundleTests.SupplyBodies(p);
        // Plan 1639: the head's path. A career game with no world firsts yet: the scanning pack's first tier needs an orbit of the home body (its Orbit
        // requirement), so nothing is offered; the head then supplies the orbit (a changed career) and the tier unlocks.
        IExternalModuleProvider ip = p;
        var noOrbit = new ExternalCareer(true, 25000, 0, 0, Array.Empty<(string, string, bool)>());
        ip.SupplyCareer(noOrbit);
        p.EnterScene(ExternalScene.SpaceCentre);
        ip.SupplyCareer(noOrbit);
        for (var i = 0; i < 150; i++)
            p.SceneStep(0.02);
        var before = ip.OfferedContracts();
        _out.WriteLine($"offered before the orbit: {before.Count}");
        Assert.Empty(before);
        ip.SupplyCareer(noOrbit with { Reached = ExternalCareer.FromMilestones(new[] { "Launch", "Orbit:Homeworld" }) });
        for (var i = 0; i < 300; i++)
            p.SceneStep(0.02);
        Assert.Equal(25000, Funding.Instance.Funds, 3);
        Assert.Equal(global::Game.Modes.CAREER, HighLogic.CurrentGame.Mode);

        var ctt = Cc().GetType("ContractConfigurator.ContractType")!;
        var types = ((System.Collections.IEnumerable)ctt.GetProperty("AllValidContractTypes")!.GetValue(null)!).Cast<object>().Count();
        _out.WriteLine($"valid contract types {types}");
        var plt = Cc().GetType("ContractConfigurator.ContractPreLoader")!;
        var pre = plt.GetProperty("Instance")!.GetValue(null)!;
        // The pre-loader's contracts are the offered ones (its mission control lists them; the contract system receives one when accepted).
        var pending = ((System.Collections.IEnumerable)plt.GetField("contracts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(pre)!)
            .Cast<Contracts.Contract>().ToList();
        foreach (var c in pending)
            _out.WriteLine($"offered {c.GetType().Name} [{c.Prestige}] {c.Title}");

        var stock = p.OfferContracts();
        var mc = p.OpenMissionControl();
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        _out.WriteLine($"stock offers {stock.Count}; mission control lists {mc.PeriapsisListed.Count}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        foreach (var l in located.Distinct())
            _out.WriteLine("located: " + l);
        _out.WriteLine($"exceptions: {exceptions.Count}");
        Assert.Contains(Contracts.ContractSystem.ContractTypes, t => t.Name == "ConfiguredContract");
        Assert.Equal(6, types); // the trivial tier: 1 body with ground x 6 scan types (the others need bodies the test world does not have)
        Assert.NotEmpty(pending);
        // Plan 1639: what the head lists is the pre-loader's offers, no more (one per type; 301 in some runs before the contract system was an engine object).
        var offered = ip.OfferedContracts();
        _out.WriteLine($"provider offers {offered.Count}");
        Assert.Equal(pending.Count, offered.Count);
        Assert.InRange(offered.Count, 1, types);
        Assert.All(offered, o => Assert.NotEqual("ConfiguredContract", o.Type)); // plan 2077: a readable category, not the class name
        Assert.All(offered, o => Assert.False(string.IsNullOrEmpty(o.Type)));
        Assert.All(pending, c => Assert.Contains("Homeworld", c.Title)); // the placeholder <<C:1>> filled
        Assert.All(pending, c => Assert.DoesNotContain("<<", c.Title));
        Assert.Empty(exceptions);

        // Plan 1644: the player accepts one from our mission control: it is active, its parameters are tracked, and it survives a save and a resume.
        var pick = offered[0];
        Assert.False(string.IsNullOrEmpty(pick.Id));
        Assert.True(ip.AcceptContract(pick.Id), "accepted");
        Assert.False(ip.AcceptContract(pick.Id), "an active contract is not offered any more");
        for (var i = 0; i < 20; i++)
            p.SceneStep(0.02);
        var active = ip.ActiveContracts();
        foreach (var a in active)
            _out.WriteLine($"active {a.Type} {a.Title}: " + string.Join("; ", a.Parameters.Select(x => new string('-', x.Depth) + x.Title + "=" + x.State)));
        var mine = Assert.Single(active, a => a.Id == pick.Id);
        Assert.NotEmpty(mine.Parameters);
        Assert.DoesNotContain(ip.OfferedContracts(), o => o.Id == pick.Id);
        var saved = ip.SaveScenarios();
        Assert.Contains(NativeModuleProvider.ContractsScenarioName, saved);
        // A resume: the contract system forgets it, the game's text is read back, the next scene restores it.
        Contracts.ContractSystem.Instance.Contracts.RemoveAll(c => c.ContractGuid.ToString() == pick.Id);
        Assert.Empty(ip.ActiveContracts());
        ip.LoadScenarios(saved);
        p.EnterScene(ExternalScene.Editor);
        for (var i = 0; i < 20; i++)
            p.SceneStep(0.02);
        var back = Assert.Single(ip.ActiveContracts(), a => a.Id == pick.Id);
        _out.WriteLine($"resumed {back.Title}: {back.Parameters.Count} parameters (saved {mine.Parameters.Count}); exceptions {exceptions.Count}");
        Assert.Equal(mine.Title, back.Title);
        Assert.Equal(mine.Parameters.Select(x => x.Title + x.State), back.Parameters.Select(x => x.Title + x.State));
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
    }
}
