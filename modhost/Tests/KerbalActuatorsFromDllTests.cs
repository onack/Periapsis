// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1631: an eighth mod from its own DLL in its natural scene (a flight): Kerbal Actuators' propeller spinner (<c>WBIPropSpinner</c>) on Near Future
/// Aeronautics' turboprop. The stand-in engine follows our ignition and throttle; the spinner turns the propeller transform with it; no exception.
/// Members are read by name from KerbalActuators.dll's metadata (modsigs).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KerbalActuatorsFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "WildBlueIndustries" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public KerbalActuatorsFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Prop = "nfa-turboprop-125-1";

    private static string Tree(UnityEngine.Transform t) =>
        t.name + (t.gameObject.activeSelf ? "" : "(off)") + (t.GetComponent<UnityEngine.Renderer>() is { } r ? (r.enabled ? "[r]" : "[r off]") : "")
        + (t.childCount > 0 ? "{" + string.Join(" ", Enumerable.Range(0, t.childCount).Select(i => Tree(t.GetChild(i)))) + "}" : "");

    /// <summary>Plan 1633: an object shows when it is active and its renderer (if any) is on.</summary>
    private static bool Shown(UnityEngine.Transform t) =>
        t.gameObject.activeInHierarchy && (t.GetComponent<UnityEngine.Renderer>() is not { } r || r.enabled);

    [ModFact("WildBlueIndustries")]
    public void Turboprop_propeller_spins_with_the_engine_from_the_dll()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "WildBlueIndustries" }, out var pluginRoot), pluginRoot)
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
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-actuators");
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "prop.craft");
        File.WriteAllText(craft, "ship = Prop Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Prop + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Prop + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Prop + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        s.Step(0.02);
        var world = provider.World!;
        var part = world.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "WBIPropSpinner"));
        Assert.NotNull(part);
        _out.WriteLine("modules on the turboprop: " + string.Join(", ", part!.Modules.Cast<PartModule>().Select(m => m.GetType().Name)));
        var rotor = part.FindModelTransforms("Propeller01").FirstOrDefault();
        Assert.NotNull(rotor);
        var engine = part.Modules.Cast<PartModule>().OfType<ModuleEngines>().First();
        var idle = rotor!.localRotation;
        _out.WriteLine("model at start: " + Tree(part.transform));

        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        // Plan 1633: the spinner switches to its blurred rotor (its fields isBlurred, blurredRotorName, standardBladesName: modsigs); from then the
        // blur object shows, the blades hide, and the rotor transform that carries both keeps turning.
        var spinner = part.Modules.Cast<PartModule>().First(m => m.GetType().Name == "WBIPropSpinner");
        string F(string n) => spinner.GetType().GetField(n)?.GetValue(spinner)?.ToString() ?? "";
        var blur = part.FindModelTransforms(F("blurredRotorName"));
        var blades = F("standardBladesName").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(part.FindModelTransforms).ToArray();
        var angles = new List<string>();
        var turned = 0f;
        var turnedBlurred = 0f;
        var blurredAt = -1;
        bool? blurShown = null, bladesShown = null;
        var last = idle;
        for (var i = 1; i <= 250 && rotor.gameObject != null; i++)
        {
            s.Step(0.02);
            if (rotor.gameObject == null)
            {
                angles.Add($"the part left the stand-in vessel at {i * 0.02:F2} s (sim vessel parts now {s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts?.Count})");
                break;
            }
            var step = UnityEngine.Quaternion.Angle(last, rotor.localRotation);
            turned += step;
            last = rotor.localRotation;
            if (blurredAt < 0 && F("isBlurred") == "True")
            {
                blurredAt = i;
                blurShown = blur.Length > 0 && blur.All(Shown);
                bladesShown = blades.Any(Shown);
            }
            else if (blurredAt > 0)
                turnedBlurred += step;
            if (i % 50 == 0)
                angles.Add($"{i * 0.02:F1} s: turned {turned:F0} deg in all (ignited {engine.EngineIgnited}, output {engine.normalizedOutput:F2})");
        }
        _out.WriteLine("propeller: " + string.Join("; ", angles));
        _out.WriteLine($"blurred at {blurredAt * 0.02:F2} s: blur '{F("blurredRotorName")}' x{blur.Length} shown {blurShown}, blades x{blades.Length} shown {bladesShown}; " +
                       $"the rotor turned {turnedBlurred:F0} deg after the switch");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.True(engine.EngineIgnited);
        Assert.True(turned > 90f, $"the propeller turns ({turned:F1} deg in 5 s)");
        Assert.True(blurredAt > 0, "the spinner switches to its blurred rotor");
        Assert.True(blurShown, "the blur object shows");
        Assert.False(bladesShown, "the blades hide");
        Assert.True(turnedBlurred > 90f, "the rotor keeps turning after the switch");
        Assert.Empty(exceptions);
    }
}
