// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1634: SystemHeat from its own DLL in its natural scene (a flight on the pad): Near Future Electrical's small fission reactor carries SystemHeat's
/// heat module, reactor and fuel container (SystemHeat's patches). Their own loops, and SystemHeat's flight addons, run for 5 s with no exception out of the mod's code (plan 1635).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class SystemHeatFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "SystemHeat", "NearFutureElectrical" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public SystemHeatFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Engine = "nfe-reactor-0625-1";

    [ModFact("SystemHeat", "NearFutureElectrical")]
    public void Reactor_modules_run_from_the_dll()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "SystemHeat", "NearFutureElectrical" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = provider;
        var misses = new List<string>();
        PeriapsisMiss.Listener = m => misses.Add(m);
        var located = new List<string>();
        Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = e =>
        {
            var f = new System.Diagnostics.StackTrace(e).GetFrame(0);
            if (f?.GetMethod() is { } m)
                located.Add(m.Name + " @IL " + f.GetILOffset() + " native " + f.GetNativeOffset() + ": " + NativeLoadCensus.MemberBefore(m, f.GetILOffset()) + " | " + e.GetType().Name + " " + e.TargetSite);
        };
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-systemheat");
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "reactor.craft");
        File.WriteAllText(craft, "ship = Reactor Test\nversion = periapsis-test\ntype = SPH\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Engine + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Engine + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Engine + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        var world = provider.World!;
        var part = world.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Assembly.GetName().Name == "SystemHeat"));
        Assert.NotNull(part);
        var mods = part!.Modules.Cast<PartModule>().Where(m => m.GetType().Assembly.GetName().Name == "SystemHeat").Select(m => m.GetType().Name).ToList();
        _out.WriteLine("SystemHeat modules on the reactor: " + string.Join(", ", mods));
        _out.WriteLine("reactor resources: " + string.Join(", ", part.Resources.Cast<PartResource>().Select(r => $"{r.resourceName} {r.amount}/{r.maxAmount} def {(r.info != null)}")) + $"; library EnrichedUranium {PartResourceLibrary.Instance.GetDefinition("EnrichedUranium") != null}");

        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        double Loop()
        {
            var h = part.Modules.Cast<PartModule>().FirstOrDefault(m => m.GetType().Name == "ModuleSystemHeat");
            return h == null ? double.NaN : Convert.ToDouble(h.GetType().GetField("currentLoopTemperature")?.GetValue(h) ?? double.NaN);
        }
        // SystemHeat's reactor is switched on from its own window (Enable Reactor), not by the converter's start action.
        var reactorId = s.World.Vessels[0].AssemblyParts!.First(a => a.PartName == Engine).PartInstanceId;
        var window = s.GetAvailableActions(0, reactorId).ToList();
        foreach (var a in window)
            _out.WriteLine($"  reactor window {a.ActionId} '{a.Label}'");
        var enable = window.First(a => a.ActionId.EndsWith(":e:EnableReactor", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, reactorId, enable.ActionId));
        var loopBefore = Loop();
        for (var i = 0; i < 250; i++)
            s.Step(0.02);
        var loopAfter = Loop();
        _out.WriteLine($"radiator loop temperature {loopBefore:F2} -> {loopAfter:F2}");
        var heat = part.Modules.Cast<PartModule>().FirstOrDefault(m => m.GetType().Name == "ModuleSystemHeat");
        string F(string n) => heat?.GetType().GetField(n)?.GetValue(heat)?.ToString() ?? "?";
        _out.WriteLine($"ModuleSystemHeat after 5 s: currentLoopTemperature {F("currentLoopTemperature")}, totalSystemFlux {F("totalSystemFlux")}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        _out.WriteLine($"exceptions: {exceptions.Count}");
        PeriapsisMiss.Listener = null;
        Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = null;
        foreach (var l in located.Distinct())
            _out.WriteLine("failed at: " + l);
        foreach (var m in misses.Distinct())
            _out.WriteLine("lookup missed: " + m);
        Assert.Contains("ModuleSystemHeat", mods);
        // Absolute: the reactor's heat reaches the radiator loop (its temperature rises over the five seconds).
        Assert.True(loopAfter > loopBefore + 0.1, $"the reactor heats the radiator loop ({loopBefore} -> {loopAfter})");
        // Plan 1635: the fuel container's transfer-mode fault (plan 1634) was a reflection lookup of the definition's private `_resourceTransferMode`
        // field, which the stand-in lacked. With it, SystemHeat runs with none.
        Assert.Empty(exceptions);
        var def = PartResourceLibrary.Instance.GetDefinition("EnrichedUranium");
        _out.WriteLine("EnrichedUranium transfer mode: " + def?.resourceTransferMode);
    }
}
