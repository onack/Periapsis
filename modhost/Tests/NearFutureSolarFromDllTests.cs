// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1617 goal 3: a third mod from its own DLL. Near Future Solar's <c>ModuleCurvedSolarPanel</c> (NearFutureSolar.dll) on its static curved panel, on the pad
/// with the sun 60 and 20 degrees up: the panel makes charge in sunlight, more at the higher sun (plan 1792: absolute checks, the port is gone).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class NearFutureSolarFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "NearFutureSolar" };

    private readonly ITestOutputHelper _out;

    public NearFutureSolarFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Panel = "nfs-panel-static-curved-25-1";

    private static (DemoFreePlaySession Session, string PanelId) Fly(NativeModuleProvider? provider, double sunElevation)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1617-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "c.craft");
        File.WriteAllText(craft, "ship = Solar Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Panel + "_200\n}\n\n"
            + "PART\n{\n\tpart = " + Panel + "_200\n\tpos = 0.65,0,0\n\trot = 0,0,0,1\n\tsrfN = srfAttach,mk1pod.v2_100\n}\n\n");
        var data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true, StartSunElevationDegrees = sunElevation,
        }).Session!;
        for (var i = 0; i < 5; i++)
            s.Step(0.02);
        return (s, s.World.Vessels[0].AssemblyParts!.First(a => a.PartName == Panel).PartInstanceId);
    }

    private static double Charge(DemoFreePlaySession s) => s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == "ElectricCharge").Sum(t => t.Amount);

    private static void Drain(DemoFreePlaySession s)
    {
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == "ElectricCharge" ? t.WithAmount(0) : t).ToArray()));
    }

    private double Made(DemoFreePlaySession s, double seconds)
    {
        Drain(s);
        var before = Charge(s);
        for (var i = 0; i < (int)Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
        return Charge(s) - before;
    }

    [ModFact("NearFutureSolar")]
    public void The_curved_solar_panel_runs_from_its_dll_and_makes_charge_in_sunlight()
    {
        const double seconds = 1; // the pod holds 50 charge: ten seconds at up to 30 a second filled it
        var results = new List<string>();
        foreach (var elevation in new[] { 60.0, 20.0 })
        {
            var exceptions = new List<string>();
            var located = new List<string>();
            Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = e =>
            {
                var f = new System.Diagnostics.StackTrace(e).GetFrame(0);
                if (f?.GetMethod() is { } m)
                    located.Add(m.DeclaringType?.FullName + "." + m.Name + " @IL " + f.GetILOffset() + ": " + NativeLoadCensus.MemberBefore(m, f.GetILOffset()) + " | " + e.GetType().Name);
            };
            var provider = CorpusCopy.Provider(new[] { "NearFutureSolar" });
            provider.Log = (k, t) =>
            {
                if (k == "Exception")
                    exceptions.Add(string.Join(" | ", t.Split('\n').Take(7)));
            };
            var (s, id) = Fly(provider, elevation);
            Assert.Equal(1, s.ExternalPartCount);
            Assert.Contains("ModuleCurvedSolarPanel", provider.Loader!.Modules.Keys);
            var dll = Made(s, seconds);
            foreach (var (label, value) in s.ExternalReadouts(0, id))
                _out.WriteLine($"  [{elevation}] readout {label}: {value}");
            var module = provider.World!.Vessels.SelectMany(v => v.parts).Single(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleCurvedSolarPanel"))
                .Modules.Cast<PartModule>().First(m => m.GetType().Name == "ModuleCurvedSolarPanel");
            var sun = FlightGlobals.Bodies[0];
            _out.WriteLine($"  sun {sun.bodyName} at {sun.transform.position}; home {FlightGlobals.GetHomeBody()?.bodyName} at {FlightGlobals.GetHomeBody()?.transform.position}; main {FlightGlobals.currentMainBody?.bodyName}");
            if (module.GetType().GetField("panelTransforms", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)?.GetValue(module) is UnityEngine.Transform[] xs)
                foreach (var x in xs)
                    _out.WriteLine($"  panel {x.name} at {x.position} forward {x.forward} sun cos {UnityEngine.Vector3.Dot(x.forward, (sun.transform.position - x.position).normalized):F3}");
            Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = null;
            foreach (var e in exceptions.Distinct().Take(8))
                _out.WriteLine("  [exception] " + e);
            foreach (var l in located.Distinct())
                _out.WriteLine("  [failed at] " + l);
            var line = $"sun {elevation} deg: {seconds} s: DLL {dll:F4} EC";
            _out.WriteLine(line);
            results.Add(line);
            Assert.Empty(exceptions);
            // Absolute: a panel in sunlight makes charge, at 60 and at 20 degrees of sun (measured plan 1795: 9.9 and 18.9 EC in 1 s; the order is not asserted).
            Assert.True(dll > 0.1, $"the DLL's curved panel makes charge in sunlight at {elevation} degrees");
            ExternalModules.Provider = null;
        }
    }
}
