// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1763: the model objects a native module turns on or off are reported by part and drawn by the head. Kerbal Planetary Base Systems' corridor
/// (<c>KKAOSS_corridor_6</c>, a <c>ModuleKPBSCorridorNodes</c>) turns its model's <c>Front</c> object off while nothing is attached to its front node and
/// on again with a tank there: the model file has the open end's <c>Front</c> on, so the report names it hidden with nothing on the front and leaves it out
/// with a tank. The tank is a stock part (no DLL module), so the link reaches the corridor only through the vessel's stack links (the attach feed). Skipped
/// without a corpus that holds KPBS (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModelObjectVisibilityTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "PlanetaryBaseInc" };

    private readonly ITestOutputHelper _out;

    public ModelObjectVisibilityTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static NativeModuleProvider Provider() => CorpusCopy.Provider(new[] { "PlanetaryBaseInc" });

    /// <summary>A pod, a corridor on its bottom, and (when asked) a stock tank on the corridor's front node.</summary>
    private static string CraftText(bool tankOnFront)
    {
        var text = "ship = Corridor Test\nversion = periapsis-test\ntype = VAB\n\n";
        text += "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = KKAOSS_corridor_6_200\n}\n\n";
        text += "PART\n{\n\tpart = KKAOSS_corridor_6_200\n\tpos = 0,-0.8,0\n\trot = 0,0,0,1\n"
            + (tankOnFront ? "\tattN = front,fuelTank_300_0|0|0\n" : "")
            + "\tattN = top,mk1pod.v2_100_0|0|0\n}\n\n";
        if (tankOnFront)
            text += "PART\n{\n\tpart = fuelTank_300\n\tpos = 0,-0.8,-1.5\n\trot = 0,0,0,1\n\tattN = top,KKAOSS_corridor_6_200_0|0|0\n}\n\n";
        return text;
    }

    /// <summary>Flies the craft on the pad for a moment; returns the session and the corridor's part instance id.</summary>
    internal static (DemoFreePlaySession Session, string CorridorId) Fly(NativeModuleProvider provider, bool tankOnFront)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "corridor.craft");
        File.WriteAllText(craft, CraftText(tankOnFront));
        var data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        var corridor = s.World.Vessels[0].AssemblyParts!.First(a => a.PartName == "KKAOSS_corridor_6").PartInstanceId;
        return (s, corridor);
    }

    private string ChangesOf(DemoFreePlaySession s, string partId)
    {
        var changes = s.HiddenModelObjects.TryGetValue(partId, out var names) ? names : "";
        _out.WriteLine($"  reported: '{changes}'");
        return changes;
    }

    [ModFact("PlanetaryBaseInc")]
    public void Corridor_with_nothing_on_its_front_hides_its_front_object()
    {
        var (s, corridor) = Fly(Provider(), tankOnFront: false);
        var changes = ChangesOf(s, corridor).Split(',');
        Assert.Contains("Front", changes);
    }

    /// <summary>Plan 1766: the corridor with nothing attached at all (no pod, no tank): the module's rule with no attachment, as the editor's alone state.</summary>
    [ModFact("PlanetaryBaseInc")]
    public void Corridor_alone_with_no_attachment_reports_what_the_module_decides()
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = Provider();
        var dir = Path.Combine(CorpusCopy.RunRoot, Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "corridor-alone.craft");
        File.WriteAllText(craft, "ship = Corridor Alone\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = KKAOSS_corridor_6_200\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n\n");
        var data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        var corridor = s.World.Vessels[0].AssemblyParts!.First(a => a.PartName == "KKAOSS_corridor_6").PartInstanceId;
        // The corridor's showAllWithNoAttachment (default on) keeps every object on while nothing is attached at all: the editor's alone state agrees.
        Assert.Equal("", ChangesOf(s, corridor));
    }

    [ModFact("PlanetaryBaseInc")]
    public void Corridor_with_a_tank_on_its_front_keeps_its_front_object_as_the_model_has_it()
    {
        var (s, corridor) = Fly(Provider(), tankOnFront: true);
        var changes = ChangesOf(s, corridor).Split(',');
        Assert.DoesNotContain("Front", changes);
        Assert.DoesNotContain("+Front", changes);
    }
}
