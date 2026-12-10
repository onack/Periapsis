// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plans 568 and 569: "Collect All" on an experiment storage unit moves every result the craft's experiments give into it; duplicates are discarded.
/// Only the storage unit offers it (not a pod), and it needs no crew.
/// </summary>
[Trait("Tier", "Install")]
public class Science568Tests
{
    private static string Part(string name, int n, string pos, string links, string attN) =>
        "PART\n{\n\tpart = " + name + "_" + n + "\n\tpartName = Part\n\tpos = " + pos + "\n\tattPos = 0,0,0\n\tattPos0 = " + pos
        + "\n\trot = 0,0,0,1\n\tattRot = 0,0,0,1\n\tattRot0 = 0,0,0,1\n\tmir = 1,1,1\n\tsymMethod = Radial\n\tistg = -1\n\tresPri = 0\n\tdstg = 0\n\tsidx = -1\n\tsqor = -1\n\tsepI = -1\n\tattm = 0\n\tmodCost = 0\n\tmodMass = 0\n\tmodSize = 0,0,0\n"
        + links + attN + "}\n";

    /// <summary>An uncrewed craft: a probe core, an experiment storage unit under it and two instruments on it.</summary>
    private static string WriteProbeCraft(string root)
    {
        var text = "ship = Probe569\nversion = 1.6.0\ntype = VAB\nsize = 1,1,1\nrot = 0,0,0,1\nvesselType = Probe\n"
            + Part("probeStackSmall", 100, "0,1,0", "\tlink = ScienceBox_101\n\tlink = sensorThermometer_102\n\tlink = sensorBarometer_103\n", "\tattN = bottom,ScienceBox_101_0|-0.1|0\n")
            + Part("ScienceBox", 101, "0,0.5,0", "", "\tattN = top,probeStackSmall_100_0|0.4|0\n")
            + Part("sensorThermometer", 102, "0.3,1,0", "", "\tattN = srfAttach,probeStackSmall_100_0|0|0\n")
            + Part("sensorBarometer", 103, "-0.3,1,0", "", "\tattN = srfAttach,probeStackSmall_100_0|0|0\n");
        var dir = Path.Combine(TestTemp.Root, "periapsis-569-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "Probe569.craft");
        File.WriteAllText(path, text);
        return path;
    }

    private static DemoFreePlaySession? Pad(string? craftPath = null)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = craftPath ?? Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        }).Session;
    }

    private static string PartOf(DemoFreePlaySession s, string partName) =>
        s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == partName).PartInstanceId;

    [InstallFact]
    public void Install_uncrewed_probe_storage_unit_collects_unique_results_and_discards_a_duplicate()
    {
        var s = Pad(WriteProbeCraft(""));
        if (s == null)
            return;
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        var box = PartOf(s, "ScienceBox");
        var thermo = PartOf(s, "sensorThermometer");
        var baro = PartOf(s, "sensorBarometer");

        // Nothing to collect yet: the action is listed, disabled with a reason.
        Assert.NotNull(s.CollectAllRefusal(0, box));
        var before = s.GetAvailableActions(0, box).First(a => a.ActionId == DemoFreePlaySession.ActionScienceCollectAll);
        Assert.False(before.Enabled);

        Assert.Null(s.RunExperiment(0, thermo, 0));
        Assert.Null(s.RunExperiment(0, baro, 0));
        var thermoData = s.ScienceStateOf(0, thermo).Module(0).Data!;
        // The unit already holds the thermometer's subject (a copy kept earlier): that result is a duplicate.
        var boxState = s.ScienceStateOf(0, box);
        var map = new Dictionary<string, string>(s.World.Vessels[0].ScienceStates!) { [box] = ScienceStateCodec.Format(boxState.WithStored(new List<ScienceData> { thermoData })) };
        s.World.SetScienceStates(0, map);

        Assert.Null(s.CollectAllRefusal(0, box));
        Assert.True(s.GetAvailableActions(0, box).First(a => a.ActionId == DemoFreePlaySession.ActionScienceCollectAll).Enabled);
        Assert.Null(s.ExecuteAction(0, box, DemoFreePlaySession.ActionScienceCollectAll));

        Assert.Null(s.ScienceStateOf(0, thermo).Module(0).Data);
        Assert.Null(s.ScienceStateOf(0, baro).Module(0).Data);
        var held = s.ScienceStateOf(0, box).Stored.Select(d => d.SubjectId).ToList();
        Assert.Equal(2, held.Count);
        Assert.Equal(2, held.Distinct().Count());
        // Nothing left: the button is disabled again.
        Assert.NotNull(s.CollectAllRefusal(0, box));
    }

    /// <summary>Plan 598: a crewed craft; the pod (no transfer keys) holds a stored result, and the thermometer carries one.</summary>
    [InstallFact]
    public void Install_collect_all_takes_a_result_stored_in_a_pod_without_transfer_keys()
    {
        var text = "ship = Pod598\nversion = 1.6.0\ntype = VAB\nsize = 1,1,1\nrot = 0,0,0,1\nvesselType = Ship\n"
            + Part("mk1pod_v2", 100, "0,1,0", "\tlink = ScienceBox_101\n\tlink = sensorThermometer_102\n\tlink = sensorBarometer_103\n", "\tattN = bottom,ScienceBox_101_0|-0.1|0\n")
            + Part("ScienceBox", 101, "0,0.5,0", "", "\tattN = top,mk1pod_v2_100_0|0.4|0\n")
            + Part("sensorThermometer", 102, "0.3,1,0", "", "\tattN = srfAttach,mk1pod_v2_100_0|0|0\n")
            + Part("sensorBarometer", 103, "-0.3,1,0", "", "\tattN = srfAttach,mk1pod_v2_100_0|0|0\n");
        var dir = Path.Combine(TestTemp.Root, "periapsis-598-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "Pod598.craft");
        File.WriteAllText(path, text);
        var s = Pad(path);
        if (s == null)
            return;
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        var box = PartOf(s, "ScienceBox");
        var pod = PartOf(s, "mk1pod_v2");
        var thermo = PartOf(s, "sensorThermometer");
        var baro = PartOf(s, "sensorBarometer");
        Assert.Null(s.RunExperiment(0, thermo, 0));
        Assert.Null(s.RunExperiment(0, baro, 0));
        // The barometer result stands for an EVA report stored in the pod.
        var stored = s.ScienceStateOf(0, baro).Module(0).Data!;
        var map = new Dictionary<string, string>(s.World.Vessels[0].ScienceStates ?? new Dictionary<string, string>())
        {
            [pod] = ScienceStateCodec.Format(s.ScienceStateOf(0, pod).WithStored(new List<ScienceData> { stored })),
        };
        s.World.SetScienceStates(0, map);
        var thermoSubject = s.ScienceStateOf(0, thermo).Module(0).Data!.SubjectId;
        Assert.Null(s.CollectAllRefusal(0, box));
        Assert.Null(s.ExecuteAction(0, box, DemoFreePlaySession.ActionScienceCollectAll));
        Assert.Empty(s.ScienceStateOf(0, pod).Stored);
        var held = s.ScienceStateOf(0, box).Stored.Select(d => d.SubjectId).ToList();
        Assert.Contains(stored.SubjectId, held);
        Assert.Contains(thermoSubject, held);

        // A pod does not offer collect all (it has no transfer keys).
        Assert.DoesNotContain(s.GetAvailableActions(0, pod), a => a.ActionId == DemoFreePlaySession.ActionScienceCollectAll);
        Assert.NotNull(s.CollectAllRefusal(0, pod));
    }
}
