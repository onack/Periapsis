// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1631: part effect events from our sim reach SmokeScreen's effect behaviours. The small B9 jet pod's EFFECTS node has SmokeScreen's
/// <c>MODEL_MULTI_SHURIKEN_PERSIST</c> in its running group; the stand-in engine (which follows our ignition and throttle) raises engage, running and
/// power; SmokeScreen's own class gets the events, builds its emitter from the effect's model and sets its emission from the power. Members are read
/// by name from SmokeScreen.dll's metadata (modsigs).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class SmokeScreenEffectsTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "B9AnimationModules", "SmokeScreen", "B9_Aerospace", "Firespitter" };

    private readonly ITestOutputHelper _out;
    private readonly List<string> _folders = new();
    private static BootstrapData? _data;

    public SmokeScreenEffectsTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        ExternalModules.Provider = null;
        foreach (var folder in _folders)
            CorpusCopy.TryDelete(folder);
    }

    private const string Pod = "B9_Engine_Jet_Pod_Small";

    private static object? Field(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o);

    [ModFact("B9AnimationModules", "SmokeScreen", "B9_Aerospace", "Firespitter")]
    public void Engine_effect_events_reach_smokescreen_and_set_its_emission()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "B9AnimationModules", "SmokeScreen" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not ("Exception" or "Error"))
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = provider;
        // Plan 1976: the run's own temp root (AGENTS.md: a test never calls Path.GetTempPath).
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1631-fx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "fx.craft");
        File.WriteAllText(craft, "ship = FX Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Pod + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Pod + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Pod + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        var world = provider.World!;
        var part = world.Vessel.parts.First(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleB9AnimateThrottle"));
        foreach (var (group, list) in part.PeriapsisEffects)
            _out.WriteLine($"effect group {group}: {string.Join(", ", list.Select(e => e.GetType().Name + " '" + e.instanceName + "'"))}");
        var running = Assert.Single(part.PeriapsisEffects["running"]);
        Assert.Equal("SmokeScreen", running.GetType().Assembly.GetName().Name);
        var emitters = Assert.IsAssignableFrom<System.Collections.IList>(Field(running, "persistentEmitters"));
        var emitter = Assert.Single(emitters.Cast<object>());
        int MinEmission() => Convert.ToInt32(Field(emitter, "minEmission"));
        var idleEmission = MinEmission();
        var before = part.PeriapsisEffectEvents;
        _out.WriteLine($"part rigidbody before the burn: {(part.Rigidbody == null ? "none" : "yes")}");

        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        for (var i = 0; i < 150; i++)
            s.Step(0.02);
        var engine = part.Modules.Cast<PartModule>().OfType<ModuleEngines>().First();
        var systems = part.GetComponentsInChildren<UnityEngine.ParticleSystem>();
        var manager = provider.FlightAddons.First(a => a?.GetType().Name == "PersistentEmitterManager")!;
        var registered = manager.GetType().GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(f => f.GetValue(f.IsStatic ? null : manager)).OfType<System.Collections.IList>().Sum(l => l.Count);
        _out.WriteLine($"effect events {before} -> {part.PeriapsisEffectEvents}; engine ignited {engine.EngineIgnited}, output {engine.normalizedOutput:F3}; " +
                       $"emitter min emission {idleEmission} idle -> {MinEmission()} at full power, emitting {Field(emitter, "emitting")}; emitters registered with " +
                       $"the manager {registered}; particle systems under the part {systems.Length}, particles {systems.Sum(p => p.particleCount)}; air density " +
                       $"{part.atmDensity:F3} kg/m3");
        // Plan 1633: the effect steps its emitters itself once its part has a rigid body (measured: no particle call at all without one); the particles
        // are recorded by the mod's own loop, and the provider reads them out for the head.
        var recorded = systems.Sum(p => p.particleCount);
        var fullEmission = MinEmission();
        _out.WriteLine($"particle calls: Emit {UnityEngine.ParticleSystem.PeriapsisCalls[0]}, GetParticles {UnityEngine.ParticleSystem.PeriapsisCalls[1]}, " +
                       $"SetParticles {UnityEngine.ParticleSystem.PeriapsisCalls[2]}");
        var go = (UnityEngine.GameObject)Field(emitter, "go")!;
        var system = systems[0];
        var mean = system.PeriapsisParticles.Aggregate(UnityEngine.Vector3.zero, (a, q) => a + q.position) / Math.Max(1, system.particleCount);
        for (var t = go.transform; t != null; t = t.parent)
            _out.WriteLine($"  chain: '{t.name}' local {t.localPosition} rot {t.localRotation} scale {t.localScale} world {t.position}");
        _out.WriteLine($"emitter object at {go.transform.position}, part at {part.transform.position}, system space {system.main.simulationSpace}, mean particle {mean}");
        Assert.True(recorded > 0, "the effect's own loop records particles");
        var clouds = provider.Particles();
        var cloud = Assert.Single(clouds);
        Assert.True(cloud.Active);
        Assert.Equal(Math.Min(recorded, NativeModuleProvider.MaxParticlesPerCloud), cloud.Count);
        var points = Enumerable.Range(0, cloud.Count).Select(i => new UnityEngine.Vector3(cloud.Data[i * 8], cloud.Data[i * 8 + 1], cloud.Data[i * 8 + 2])).ToList();
        var sizes = Enumerable.Range(0, cloud.Count).Select(i => cloud.Data[i * 8 + 3]).ToList();
        var alphas = Enumerable.Range(0, cloud.Count).Select(i => cloud.Data[i * 8 + 7]).ToList();
        _out.WriteLine($"cloud for the head: {cloud.Count} particles, {points.Min(p => p.magnitude):F2} to {points.Max(p => p.magnitude):F2} m from the part's origin " +
                       $"(mean {points.Aggregate(UnityEngine.Vector3.zero, (a, p) => a + p) / points.Count}), size {sizes.Min():F2} to {sizes.Max():F2} m, alpha {alphas.Min():F2} to {alphas.Max():F2}");
        Assert.Same(clouds, provider.Particles()); // no step since: the same list
        s.SetControls(s.CurrentControls with { Throttle = 0.0 });
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        _out.WriteLine($"particles after 3 s at full power {recorded}, after 2 s more at zero throttle {systems.Sum(p => p.particleCount)}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.True(engine.EngineIgnited);
        Assert.True(part.PeriapsisEffectEvents > before + 100, "running and power reach the part every tick");
        Assert.True(fullEmission > idleEmission, "the emission follows the power");
        Assert.Single(systems);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1690: the VS1 engine (a VTOL jet with SmokeScreen's flame and smoke in its running group) stacked under a stock fuel tank, as a player
    /// builds it, burns on the tank's propellant, and its plume reaches the head as particles. The plan-1687 sweep surface-mounted it on a probe core, and a
    /// surface mount takes no fuel from another part, so it never lit.
    /// </summary>
    [ModFact("B9AnimationModules", "SmokeScreen", "B9_Aerospace", "Firespitter")]
    public void Stack_fed_vs1_engine_burns_and_its_plume_reaches_the_head()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        // The VS1 is a mod part through Firespitter's VTOL rotator (FSVTOLrotator): a part with no DLL module is not a stand-in vessel, so its
        // SmokeScreen effects never start. The sweep's craft carries the same folders.
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "B9AnimationModules", "SmokeScreen", "B9_Aerospace", "Firespitter" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not ("Exception" or "Error"))
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = provider;
        // Plan 1690 task: the craft folder sits under the test run's folder (C:\tmp\periapsis-tests, CorpusCopy.RunRoot), deleted after the test.
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1690-vs1-" + Guid.NewGuid().ToString("N"));
        _folders.Add(dir);
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "vs1.craft");
        File.WriteAllText(craft, "ship = VS1 Stack\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.9,0\n\trot = 0,0,0,1\n\tlink = B9_Engine_VS1_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom,B9_Engine_VS1_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = B9_Engine_VS1_300\n\tpos = 0,-4.2,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        var world = provider.World!;
        var part = world.Vessel.parts.First(p => p.Modules.Cast<PartModule>().OfType<ModuleEngines>().Any());
        var engine = part.Modules.Cast<PartModule>().OfType<ModuleEngines>().First();
        var before = part.PeriapsisEffectEvents;
        Assert.False(engine.EngineIgnited);

        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        for (var i = 0; i < 150; i++)
            s.Step(0.02);
        var clouds = provider.Particles();
        _out.WriteLine($"engine ignited {engine.EngineIgnited}, output {engine.normalizedOutput:F3}, thrusting {s.IsThrusting}; effect events {before} -> " +
                       $"{part.PeriapsisEffectEvents}; particle clouds {clouds.Count}, particles {clouds.Sum(c => c.Count)}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.True(engine.EngineIgnited, "the stack-fed engine lights on the stage press");
        Assert.True(s.IsThrusting, "the tank's propellant reaches the engine: it thrusts");
        Assert.True(engine.normalizedOutput > 0.5, "the engine is at power");
        Assert.True(clouds.Sum(c => c.Count) > 0, "the plume reaches the head as particles");
        Assert.Empty(exceptions);
    }
}
