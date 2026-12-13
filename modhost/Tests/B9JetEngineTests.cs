// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2112: B9's F119 (a part that names its model with the legacy <c>mesh = model.mu</c> key, with SmokeScreen effects and B9 Animation Modules'
/// <c>ModuleB9AnimateEngineMultiMode</c> and <c>ModuleB9AnimateThrottle</c>) from the DLLs: the clips the modules name are found on the part (they were not, the
/// host read clips only from <c>MODEL</c> nodes), the Wet mode's heat clip follows the throttle (the Dry mode's does not), and the Wet flame effect makes particles.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class B9JetEngineTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "B9AnimationModules", "SmokeScreen" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public B9JetEngineTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Engine = "B9_Engine_Jet_Turbofan_F119";

    private sealed record Run(float Heat, float Throttle, int Clouds, int Particles, IReadOnlyList<string> Exceptions, IReadOnlyList<string> Groups, bool FoundClips);

    private Run Fly(bool wet)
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
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2112-f119-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "f119.craft");
        // A shock cone intake on top (the engine burns the air), then the pod, a tank and the engine.
        File.WriteAllText(craft, "ship = F119 Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = shockConeIntake_50\n\tpos = 0,0.9,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = top,shockConeIntake_50_0|0|0\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Engine + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Engine + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Engine + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n"
            + "\tMODULE\n\t{\n\t\tname = MultiModeEngine\n\t\trunningPrimary = " + (wet ? "False" : "True") + "\n\t}\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        var world = provider.World!;
        var part = world.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleB9AnimateThrottle"));
        Assert.NotNull(part);
        UnityEngine.AnimationState? State(string clip) => part!.GetComponentsInChildren<UnityEngine.Animation>().Select(a => a[clip]).FirstOrDefault(x => x != null);
        var found = State("jet_engine_f119_heat") != null && State("jet_engine_f119_throttle") != null;
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        for (var i = 0; i < 400; i++)
            s.Step(0.02);
        var engine = part!.Modules.Cast<PartModule>().OfType<ModuleEngines>().ToList();
        _out.WriteLine($"{(wet ? "wet" : "dry")}: engines {string.Join(", ", engine.Select(e => e.engineID + (e.EngineIgnited ? " ignited" : " off") + " out " + e.normalizedOutput.ToString("F2")))}; " +
                       $"heat clip {State("jet_engine_f119_heat")?.normalizedTime:F3}; throttle clip {State("jet_engine_f119_throttle")?.normalizedTime:F3}");
        foreach (var (group, list) in part.PeriapsisEffects)
            _out.WriteLine($"  effect group {group}: {string.Join(", ", list.Select(e => e.GetType().Name + " '" + e.instanceName + "'"))}");
        var clouds = provider.Particles();
        var run = new Run(State("jet_engine_f119_heat")?.normalizedTime ?? -1f, State("jet_engine_f119_throttle")?.normalizedTime ?? -1f, clouds.Count(c => c.Active), clouds.Sum(c => c.Active ? c.Count : 0),
            exceptions.Distinct().ToList(), part.PeriapsisEffects.Keys.ToList(), found);
        foreach (var e in run.Exceptions)
            _out.WriteLine("exception: " + e);
        return run;
    }

    [ModFact("B9AnimationModules", "SmokeScreen")]
    public void F119_clips_are_found_and_the_wet_mode_plays_its_heat_clip_and_its_flame()
    {
        var dry = Fly(wet: false);
        var wet = Fly(wet: true);
        Assert.True(dry.FoundClips && wet.FoundClips, "the part's clips (jet_engine_f119_heat, jet_engine_f119_throttle) are on its model");
        Assert.Empty(dry.Exceptions);
        Assert.Empty(wet.Exceptions);
        Assert.True(wet.Heat > dry.Heat + 0.01f, $"the heat clip (engineID Wet) plays in Wet ({wet.Heat:F3}) and not in Dry ({dry.Heat:F3})");
        Assert.True(wet.Particles > dry.Particles, $"the Wet mode's flame (power_wet) adds particles ({wet.Particles} against {dry.Particles})");
    }
}
