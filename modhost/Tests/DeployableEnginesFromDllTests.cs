// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1630: a seventh mod, Deployable Engines, from its own DLL in its natural scene (a flight). Near Future Aeronautics' small lift fan
/// (<c>nfa-vtol-0625-1</c>) carries its <c>ModuleDeployableEngine</c> (clip <c>ShroudOpen</c>): staging ignites the stand-in engine and the module opens
/// the shroud; no exception. Members are read by name from DeployableEngines.dll's metadata (modsigs).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class DeployableEnginesFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "DeployableEngines", "NearFutureAeronautics" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public DeployableEnginesFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Fan = "nfa-vtol-0625-1";

    [ModFact("DeployableEngines", "NearFutureAeronautics")]
    public void Lift_fan_shroud_opens_when_the_engine_ignites_from_the_dll()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "DeployableEngines", "NearFutureAeronautics" }, out var pluginRoot), pluginRoot)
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
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-deployable");
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "fan.craft");
        File.WriteAllText(craft, "ship = Fan Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Fan + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Fan + "_300\n\tpos = 0.65,-1.4,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattm = 1\n\tsrfN = srfAttach,fuelTank_200\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        var world = provider.World!;
        var part = world.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleDeployableEngine"));
        Assert.NotNull(part);
        _out.WriteLine("modules on the fan: " + string.Join(", ", part!.Modules.Cast<PartModule>().Select(m => m.GetType().Name)));
        UnityEngine.AnimationState? State() => part.GetComponentsInChildren<UnityEngine.Animation>().Select(a => a["ShroudOpen"]).FirstOrDefault(x => x != null);
        float Time() => State() is { } st ? st.normalizedTime : -1f;
        var engine = part.Modules.Cast<PartModule>().OfType<ModuleEngines>().First();

        var idle = Time();
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        var opened = new List<string>();
        // The module holds the engine off while the shroud opens and lights it once the clip passes WaitForAnimation (0.55 in the part's config).
        for (var i = 1; i <= 400; i++)
        {
            s.Step(0.02);
            if (i % 50 == 0)
                opened.Add($"{i * 0.02:F1} s: {Time():F3} (speed {State()?.speed:F2}, ignited {engine.EngineIgnited})");
        }
        var open = Time();
        _out.WriteLine($"shroud animation time: {idle:F3} before staging; " + string.Join("; ", opened));
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.NotNull(State());
        Assert.Empty(exceptions);
        Assert.True(open > 0.55f, $"the shroud opens ({idle} -> {open})");
        Assert.True(engine.EngineIgnited, "the module lights the engine once the shroud is past WaitForAnimation");
    }
}
