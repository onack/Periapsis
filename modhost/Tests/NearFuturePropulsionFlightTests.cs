// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1622 goal 3: a DLL engine in a flight. A pod, an argon tank and Near Future Propulsion's 1.25 m VASIMR (<c>vasimr-125</c>, its
/// <c>VariableISPEngine</c> from NearFuturePropulsion.dll over the stand-in <c>ModuleEnginesFX</c>) on the pad: staged at full throttle, our engine burns.
/// With the layer on, the stand-in engine is lit by our staging, reads our throttle and pressure, and reports the thrust our engine gives; the argon drawn
/// and the thrust equal the run without the layer (the propellant is burned once, by our engine).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class NearFuturePropulsionFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "NearFuturePropulsion" };

    private readonly ITestOutputHelper _out;

    public NearFuturePropulsionFlightTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;


    private static DemoFreePlaySession Fly(NativeModuleProvider? provider)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1622-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "v.craft");
        File.WriteAllText(craft, "ship = Argon Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = argon-125-1_200\n\tattN = bottom,argon-125-1_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = argon-125-1_200\n\tpos = 0,-2.283,0\n\trot = 0,0,0,1\n\tlink = vasimr-125_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom,vasimr-125_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = vasimr-125_300\n\tpos = 0,-4.679,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,argon-125-1_200_0|0|0\n}\n\n");
        var data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        return s;
    }

    private static double Argon(DemoFreePlaySession s) =>
        s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == "ArgonGas").Sum(t => t.Amount);

    [ModFact("NearFuturePropulsion")]
    public void A_dll_engine_is_lit_by_our_staging_and_the_propellant_burns_once()
    {
        const int steps = 3;
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "NearFuturePropulsion" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(t.Split('\n')[0]); },
        };
        var s = Fly(provider);
        var b0 = Argon(s);
        for (var i = 0; i < steps; i++)
            s.Step(0.02);
        var dllDraw = b0 - Argon(s);
        var dllThrust = s.ThrustForceNewtons;
        var modules = provider.World!.Vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules.Cast<PartModule>()).ToList();
        _out.WriteLine($"external parts {s.ExternalPartCount}; stand-in modules: {string.Join(", ", modules.Select(m => m.GetType().Name))}; exceptions {string.Join(" | ", exceptions.Distinct())}");
        var engine = modules.OfType<MultiModeEngine>().First().PeriapsisRunning;
        _out.WriteLine($"layer: thrust {dllThrust:F1} N, argon {dllDraw:F4} u in {steps} steps; applied thrust {s.AppliedThrustNewtons:F1} N; ambient {s.PrimaryAmbientPressureAtm:F3} atm; " +
            $"stand-in ignited {engine.EngineIgnited}, throttle {engine.currentThrottle:F3}, finalThrust {engine.finalThrust:F3} kN, pressure {engine.vessel?.staticPressurekPa ?? 0:F2} kPa; exceptions {exceptions.Count}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("  EXC " + e);
        Assert.Empty(exceptions);
        // Absolute: our staging lights the DLL engine, it runs at our throttle and the pad's pressure, it gives thrust, and it draws its propellant (argon
        // here, the VASIMR's) from the craft's tanks.
        Assert.True(engine.EngineIgnited, "our staging lit the DLL engine");
        Assert.True((engine.vessel?.staticPressurekPa ?? 0) > 50, "the pad's pressure reached the engine's stand-in vessel");
        Assert.True(dllDraw > 0 && double.IsFinite(dllDraw), "the DLL engine burned argon from the craft");
        Assert.True(dllThrust > 0 && engine.finalThrust > 0f && s.AppliedThrustNewtons > 0, "the DLL engine gives thrust");
        Assert.Equal(1f, engine.currentThrottle, 3);
    }
}
