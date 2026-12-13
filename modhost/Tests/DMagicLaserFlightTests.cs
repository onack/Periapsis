// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;
using Periapsis.Testing;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1706 acceptance (corpus): DMagic's surface laser, run from the mod's own DLL in a flight session on the pad. Its one-way clip (<c>laserBlast</c>,
/// <c>oneWayAnimation</c>) is started by "Systems Check" and by "Collect Laser Data"; the clip plays in the stand-in and the part opens in the picture
/// (the DLL never sets <c>IsDeployed</c> for a one-way clip, so the part's open state comes from the clip), and the experiment files its result after the clip
/// (<c>experimentWaitForAnimation</c>, 4 s), as the original does.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class DMagicLaserFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private const string Part = "dmsurfacelaser";
    private readonly ITestOutputHelper _out;
    private BootstrapData? _data;

    public DMagicLaserFlightTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => ExternalModules.Provider = null;

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private (DemoFreePlaySession Session, string PartId) Fly(NativeModuleProvider provider)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1706-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "laser.craft");
        File.WriteAllText(craft, "ship = DM Laser Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Part + "_200\n\tattN = top," + Part + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Part + "_200\n\tpos = 0,0.84,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n");
        var data = InstallData.Read(root);
        _data = data;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Run(s, 0.2);
        return (s, s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == Part).PartInstanceId);
    }

    [ModFact("DMagicOrbitalScience")]
    public void Surface_laser_systems_check_opens_the_part_and_collect_files_the_result_after_the_clip()
    {
        var provider = CorpusCopy.Provider(new[] { "DMagicOrbitalScience" });
        var (s, id) = Fly(provider);

        var window = s.GetAvailableActions(0, id);
        _out.WriteLine("window: " + string.Join(" | ", window.Select(a => a.ActionId + "=" + a.Label)));
        var systems = window.First(a => a.Label == "Systems Check");
        Assert.False(s.DeployStateOf(s.World.Vessels[0], id).IsExtended);

        // Systems Check plays the clip: the part opens (its deploy state moves) and the stand-in clip is playing.
        Assert.Null(s.ExecuteAction(0, id, systems.ActionId));
        Run(s, 0.5);
        var early = s.DeployStateOf(s.World.Vessels[0], id);
        _out.WriteLine($"0.5 s after Systems Check: phase {early.Phase}, fraction {early.FractionTowardExtended:F2}");
        Assert.True(early.Phase is DeployPhase.Extending or DeployPhase.Extended, "the part opens while the laser clip plays");
        Run(s, 15);
        Assert.True(s.DeployStateOf(s.World.Vessels[0], id).IsExtended, "the open part stays open after the one-way clip ends");

        // Collect Laser Data: the clip plays again, the result is filed after the wait (experimentWaitForAnimation, 4 s), not at once.
        Assert.Null(s.RunExperiment(0, id, 0));
        Run(s, 1);
        Assert.Null(s.ScienceStateOf(0, id).Module(0).Data);
        Run(s, 6);
        var filed = s.ScienceStateOf(0, id).Module(0).Data;
        _out.WriteLine("filed: " + (filed is null ? "none" : filed.SubjectId + " amount " + filed.Amount.ToString("0.###")));
        Assert.NotNull(filed);
    }

    [ModFact("DMagicOrbitalScience")]
    public void Opened_laser_stays_open_after_save_and_load()
    {
        // Plan 1709: the one-way latch is saved with the part's state; a part recreated from that save is open without its clip playing again.
        var provider = CorpusCopy.Provider(new[] { "DMagicOrbitalScience" });
        var (s, id) = Fly(provider);
        var systems = s.GetAvailableActions(0, id).First(a => a.Label == "Systems Check");
        Assert.Null(s.ExecuteAction(0, id, systems.ActionId));
        Run(s, 15);
        Assert.True(s.DeployStateOf(s.World.Vessels[0], id).IsExtended, "the laser is open before the save");

        var def = _data!.Parts.Value!.ByName[Part];
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var back = loaded.Vessels[0].ExternalModuleStates![id];
        Assert.Contains("periapsisOneWayStarted", back);

        var reloaded = provider.CreatePart(new ExternalPartRequest(def, id + "x", 999, back, true, null,
            s.ScienceExperiments, s.ScienceBodies, Periapsis.Data.Science.ScienceExperimentModules.ReadPart(def)))!;
        Assert.True(reloaded.Deployed(0), "the reloaded laser counts itself open (the latch came back)");
        reloaded.Dispose();

        var fresh = provider.CreatePart(new ExternalPartRequest(def, id + "y", 1000, null, true, null,
            s.ScienceExperiments, s.ScienceBodies, Periapsis.Data.Science.ScienceExperimentModules.ReadPart(def)))!;
        Assert.False(fresh.Deployed(0), "a laser that never ran its clip is closed");
        fresh.Dispose();
    }
}
