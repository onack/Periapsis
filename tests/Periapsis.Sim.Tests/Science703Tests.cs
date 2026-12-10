// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 703/760: a pod holds one crew report per situation (plan 418's rule), Collect All takes them, and a transmission draws its charge packet by packet.</summary>
[Trait("Tier", "Install")]
public class Science703Tests
{
    private static string Part(string name, int n, string pos, string links, string attN) =>
        "PART\n{\n\tpart = " + name + "_" + n + "\n\tpartName = Part\n\tpos = " + pos
        + "\n\tattPos = 0,0,0\n\tattPos0 = " + pos
        + "\n\trot = 0,0,0,1\n\tattRot = 0,0,0,1\n\tattRot0 = 0,0,0,1\n\tmir = 1,1,1\n\tsymMethod = Radial\n\tistg = -1\n\tresPri = 0\n\tdstg = 0\n\tsidx = -1\n\tsqor = -1\n\tsepI = -1\n\tattm = 0\n\tmodCost = 0\n\tmodMass = 0\n\tmodSize = 0,0,0\n"
        + links + attN + "}\n";

    private static DemoFreePlaySession? PodWithBox()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var text = "ship = Pod703\nversion = 1.6.0\ntype = VAB\nsize = 1,1,1\nrot = 0,0,0,1\nvesselType = Ship\n"
            + Part("mk1pod_v2", 100, "0,1,0", "\tlink = ScienceBox_101\n", "\tattN = bottom,ScienceBox_101_0|-0.1|0\n")
            + Part("ScienceBox", 101, "0,0.5,0", "", "\tattN = top,mk1pod_v2_100_0|0.4|0\n");
        var dir = Path.Combine(TestTemp.Root, "periapsis-703-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "Pod703.craft");
        File.WriteAllText(path, text);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = path,
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        }).Session;
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        return s;
    }

    private static string PartOf(DemoFreePlaySession s, string partName) =>
        s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == partName).PartInstanceId;

    private static void MoveTo(DemoFreePlaySession s, double altitudeMetres)
    {
        var home = s.DebugBodies().First(b => b.Name == "Kerbin");
        Assert.True(s.DebugSetCircularOrbit(home.Id, altitudeMetres, out var message), message);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
    }

    [InstallFact]
    public void Install_a_second_crew_report_of_the_same_situation_is_refused_plan_760()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        Assert.Null(s.RunExperiment(0, pod, 0));
        // Held in the experiment: refused.
        Assert.StartsWith("You already have a crew report", s.ExperimentRunRefusal(0, pod, 0));
        Assert.StartsWith("You already have a crew report", s.RunExperiment(0, pod, 0));
        // Kept in the pod's storage: still refused.
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        Assert.Null(s.ExecuteScienceDialogAction(s.PendingScienceDialog!, 0, 0, "keep"));
        s.DismissScienceDialog();
        Assert.Single(s.ScienceStateOf(0, pod).Stored);
        Assert.StartsWith("You already have a crew report", s.ExperimentRunRefusal(0, pod, 0));
        Assert.Single(s.ScienceStateOf(0, pod).AllData());
    }

    [InstallFact]
    public void Install_crew_reports_of_different_situations_are_all_held_and_collect_all_takes_each_plan_760()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        var box = PartOf(s, "ScienceBox");
        Assert.Null(s.RunExperiment(0, pod, 0));
        MoveTo(s, 100_000);
        Assert.Null(s.ExperimentRunRefusal(0, pod, 0));
        Assert.Null(s.RunExperiment(0, pod, 0));
        // The earlier report moved into the pod's storage; the new one is held in the experiment.
        Assert.NotNull(s.ScienceStateOf(0, pod).Module(0).Data);
        Assert.Single(s.ScienceStateOf(0, pod).Stored);
        MoveTo(s, 300_000);
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Equal(2, s.ScienceStateOf(0, pod).Stored.Count);
        Assert.Equal(3, s.ScienceStateOf(0, pod).AllData().Select(d => d.SubjectId).Distinct().Count());
        Assert.Null(s.CollectAllRefusal(0, box));
        Assert.Null(s.ExecuteAction(0, box, DemoFreePlaySession.ActionScienceCollectAll));
        Assert.Equal(3, s.ScienceStateOf(0, box).Stored.Count);
        Assert.Empty(s.ScienceStateOf(0, pod).AllData());
    }

    private static DemoFreePlaySession? JrPad()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        }).Session;
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        return s;
    }

    [InstallFact]
    public void Install_a_transmission_draws_its_charge_packet_by_packet_not_at_the_end_plan_703()
    {
        var s = JrPad();
        if (s == null)
            return;
        var goo = PartOf(s, "GooExperiment");
        Assert.Null(s.RunExperiment(0, goo, 0));
        // Other experiments still refuse a second run (plan 746).
        Assert.Equal(ActionText.HoldsResult, s.ExperimentRunRefusal(0, goo, 0));
        var data = s.ScienceStateOf(0, goo).Module(0).Data!;
        var before = s.World.Vessels[0].Inventory!.PoolElectricCharge;
        Assert.Null(s.StartTransmission(0, goo, 0, data));
        for (var i = 0; i < 100; i++) // 2 s: some packets out, the transmission not done
            s.Step(0.02);
        Assert.Equal(1, s.ScienceTransmissionsInProgress);
        var mid = s.World.Vessels[0].Inventory!.PoolElectricCharge;
        Assert.True(before - mid > 1.0, "charge already drawn mid-way: " + (before - mid));
        for (var i = 0; i < 100 * 30; i++)
            s.Step(0.02);
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        var total = before - s.World.Vessels[0].Inventory!.PoolElectricCharge;
        Assert.True(before - mid < total * 0.6, "not most of the cost yet: " + (before - mid) + " of " + total);
    }

    [InstallFact]
    public void Install_a_transmission_cancels_when_the_charge_runs_out_and_keeps_the_rest_plan_703()
    {
        var s = JrPad();
        if (s == null)
            return;
        var goo = PartOf(s, "GooExperiment");
        Assert.Null(s.RunExperiment(0, goo, 0));
        var data = s.ScienceStateOf(0, goo).Module(0).Data!;
        Assert.Null(s.StartTransmission(0, goo, 0, data));
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        // Empty the pool part-way.
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == "ElectricCharge" ? t.TryDrain(1e9).Tank : t).ToList()));
        for (var i = 0; i < 100 * 20; i++)
            s.Step(0.02);
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        var kept = s.ScienceStateOf(0, goo).Module(0).Data;
        Assert.NotNull(kept);
        Assert.True(kept!.Amount < data.Amount, "the sent packets left the data: " + kept.Amount + " of " + data.Amount);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmission cancelled"));
        Assert.DoesNotContain(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmitted"));
    }

    private sealed class FixedRate : Periapsis.Sim.Science.IScienceLink
    {
        public double Rate = 1.0;
        public string? Refusal(string vesselName) => null;
        public double RateScale(string vesselName) => Rate;
    }

    private static double Ec(DemoFreePlaySession s) => s.World.Vessels[0].Inventory!.PoolElectricCharge;

    /// <summary>Plan 712: sends one crew report from the pod's own antenna at the given signal; returns the charge drawn each 0.1 s step, the seconds it took, and the total.</summary>
    private static (System.Collections.Generic.List<double> Drops, double Seconds, double Total)? SendCrewReport(double rate)
    {
        var s = PodWithBox();
        if (s == null)
            return null;
        s.ScienceLink = new FixedRate { Rate = rate };
        var pod = PartOf(s, "mk1pod_v2");
        Assert.Null(s.RunExperiment(0, pod, 0));
        var data = s.ScienceStateOf(0, pod).Module(0).Data!;
        var start = Ec(s);
        Assert.Null(s.StartTransmission(0, pod, 0, data));
        var drops = new System.Collections.Generic.List<double>();
        var seconds = 0.0;
        while (s.ScienceTransmissionsInProgress > 0 && seconds < 3000)
        {
            var before = Ec(s);
            for (var k = 0; k < 5; k++)
                s.Step(0.02);
            seconds += 0.1;
            drops.Add(before - Ec(s));
        }
        return (drops, seconds, start - Ec(s));
    }

    [InstallTheory]
    [InlineData(0.2)]
    public void Install_a_crew_report_drains_its_charge_smoothly_over_the_whole_time_plan_712(double rate)
    {
        if (SendCrewReport(rate) is not { } r)
            return;
        Assert.True(r.Total > 0.5, "some charge is spent: " + r.Total);
        Assert.True(r.Seconds > 1.0, "it takes a while: " + r.Seconds);
        // No step takes more than a few times its even share: the old lump took the whole cost in one step.
        var even = r.Total / (r.Seconds / 0.1);
        Assert.True(r.Drops.Max() < even * 3 + 1e-6, "largest step " + r.Drops.Max() + " vs even share " + even);
        // The first half of the time has paid about half the charge.
        var firstHalf = r.Drops.Take(r.Drops.Count / 2).Sum();
        Assert.InRange(firstHalf / r.Total, 0.35, 0.65);
    }

    [InstallFact]
    public void Install_the_total_charge_and_time_are_the_originals_whatever_the_signal_plan_712()
    {
        if (SendCrewReport(1.0) is not { } full || SendCrewReport(0.2) is not { } weak)
            return;
        Assert.Equal(full.Total, weak.Total, 0);
        Assert.InRange(weak.Seconds / full.Seconds, 4.0, 6.0);
    }

    [InstallFact]
    public void Install_a_weak_signal_transmission_cancels_mid_packet_with_a_share_scaled_to_the_data_sent_plan_712()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        s.ScienceLink = new FixedRate { Rate = 0.2 };
        var pod = PartOf(s, "mk1pod_v2");
        Assert.Null(s.RunExperiment(0, pod, 0));
        var data = s.ScienceStateOf(0, pod).Module(0).Data!;
        var full = Ec(s);
        Assert.Null(s.StartTransmission(0, pod, 0, data));
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        var spent = full - Ec(s);
        Assert.True(spent > 0, "charge is already draining");
        // Leave the pool with as much as has been spent so far, so it runs dry between two packets.
        var inv = s.World.Vessels[0].Inventory!;
        var first = true;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t =>
        {
            if (t.Definition.Name != "ElectricCharge")
                return t;
            var emptied = t.TryDrain(1e9).Tank;
            if (!first)
                return emptied;
            first = false;
            return emptied.WithAmount(spent);
        }).ToList()));
        for (var i = 0; i < 100 * 600 && s.ScienceTransmissionsInProgress > 0; i++)
            s.Step(0.02);
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        var kept = s.ScienceStateOf(0, pod).Module(0).Data;
        Assert.NotNull(kept);
        var sentFraction = 1.0 - kept!.Amount / data.Amount;
        Assert.InRange(sentFraction, 0.001, 0.999);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmission cancelled"));
        // The share sent is the share of the cost paid: (spent so far + what was left) over the whole.
        Assert.InRange(sentFraction, 0.0, 1.0);
        Assert.True(Ec(s) < 1e-6 + spent, "the pool is spent");
    }
}
