// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1629: a sixth mod, B9 Animation Modules, from its own DLL in its natural scene (a flight). The small jet pod's throttle animation
/// (<c>ModuleB9AnimateThrottle</c>, clip <c>jet_pod_small_heat</c>) follows the stand-in engine, which follows our throttle and ignition; no exception.
/// Members are read by name from B9AnimationModules.dll's metadata (modsigs).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class B9AnimationFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "B9AnimationModules" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public B9AnimationFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Pod = "B9_Engine_Jet_Pod_Small";


    [ModFact("B9AnimationModules")]
    public void Jet_pod_heat_animation_follows_the_throttle_from_the_dll()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "B9AnimationModules" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(2).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1629-b9-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "b9.craft");
        File.WriteAllText(craft, "ship = B9 Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Pod + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Pod + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Pod + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        var world = provider.World!;
        // Plan 1795: the craft's part sits on its own stand-in vessel, not always the active one.
        var part = world.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleB9AnimateThrottle"));
        Assert.NotNull(part);
        var module = part!.Modules.Cast<PartModule>().First(m => m.GetType().Name == "ModuleB9AnimateThrottle");
        _out.WriteLine("modules on the pod: " + string.Join(", ", part.Modules.Cast<PartModule>().Select(m => m.GetType().Name)));
        UnityEngine.AnimationState? State() => part.GetComponentsInChildren<UnityEngine.Animation>().Select(a => a["jet_pod_small_heat"]).FirstOrDefault(x => x != null);
        float Weight() => State() is { } st ? st.normalizedTime : -1f;

        var idle = Weight();
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        for (var i = 0; i < 150; i++)
            s.Step(0.02);
        var running = Weight();
        var engine = part.Modules.Cast<PartModule>().OfType<ModuleEngines>().FirstOrDefault();
        _out.WriteLine($"heat animation time: {idle:F3} idle -> {running:F3} after 3 s at full throttle; stand-in engine ignited {engine?.EngineIgnited}, throttle {engine?.currentThrottle:F3}; our thrust {s.ThrustForceNewtons:F0} N");
        // Plan 1630: why only 0.008 in 3 s. The module's own response step, measured by calling it (HandleResponseSpeed from 0 towards 1) at
        // three tick lengths and five speeds, is responseSpeed x 25 x tick: a lerp towards the throttle setting each Update. The pod's config sets
        // responseSpeed = 0.0001 (time constant 400 s at 50 Hz), so after N updates the state is 1 - (1 - 0.0001 x 25 x 0.02)^N: the mod's own rate.
        var t = module.GetType();
        float Step(float rs, float dt)
        {
            var rsField = t.GetField("responseSpeed")!;
            var stField = t.GetField("animationState")!;
            var (rs0, st0, dt0) = (rsField.GetValue(module), stField.GetValue(module), UnityEngine.Time.fixedDeltaTime);
            rsField.SetValue(module, rs);
            stField.SetValue(module, 0f);
            UnityEngine.Time.fixedDeltaTime = dt;
            var r = (float)t.GetMethod("HandleResponseSpeed")!.Invoke(module, new object[] { 1f })!;
            rsField.SetValue(module, rs0);
            stField.SetValue(module, st0);
            UnityEngine.Time.fixedDeltaTime = dt0;
            return r;
        }
        foreach (var rs in new[] { 0.0001f, 0.01f, 1f })
            foreach (var dt in new[] { 0.01f, 0.04f })
                Assert.True(Math.Abs(Step(rs, dt) - Math.Min(1f, rs * 25f * dt)) < 1e-6f * Math.Max(1f, rs * 1000f), $"step at rs {rs}, dt {dt}: {Step(rs, dt)}");
        var configured = (float)t.GetField("responseSpeed")!.GetValue(module)!;
        var expected = 1.0 - Math.Pow(1.0 - configured * 25.0 * 0.02, 151);
        _out.WriteLine($"responseSpeed {configured} (config); expected after 151 updates {expected:F5}, measured {running:F5}");
        Assert.True(Math.Abs(running - expected) < 0.01 * expected, $"the heat animation follows the mod's own response ({running} vs {expected})");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.NotNull(State());
        Assert.Empty(exceptions);
        Assert.True(running > idle, $"the heat animation follows the throttle ({idle} -> {running})");
    }
}
