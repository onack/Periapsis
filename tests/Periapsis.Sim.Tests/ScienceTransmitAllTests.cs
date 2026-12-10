// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 773: an antenna's "Transmit all" queues every transmittable result aboard, one after the other, with the usual per-packet charge and cancel; samples stay aboard.</summary>
[Trait("Tier", "Install")]
public class ScienceTransmitAllTests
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
        var text = "ship = Pod773\nversion = 1.6.0\ntype = VAB\nsize = 1,1,1\nrot = 0,0,0,1\nvesselType = Ship\n"
            + Part("mk1pod_v2", 100, "0,1,0", "\tlink = ScienceBox_101\n", "\tattN = bottom,ScienceBox_101_0|-0.1|0\n")
            + Part("ScienceBox", 101, "0,0.5,0", "", "\tattN = top,mk1pod_v2_100_0|0.4|0\n");
        var dir = Path.Combine(TestTemp.Root, "periapsis-773-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "Pod773.craft");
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

    private static ScienceData Datum(string id, double mits, double scalar) =>
        new("probe" + id + "@KerbinLanded", "probe" + id, "Probe " + id, mits, 0.0, scalar, "", "Kerbin", ScienceSituation.Landed);

    private static void Put(DemoFreePlaySession s, string part, params ScienceData[] data) =>
        s.World.SetScienceStates(0, new Dictionary<string, string>(s.World.Vessels[0].ScienceStates ?? new Dictionary<string, string>())
        { [part] = ScienceStateCodec.Format(s.ScienceStateOf(0, part).WithStored(data)) });

    private static double Charge(DemoFreePlaySession s) => s.World.Vessels[0].Inventory!.PoolElectricCharge;

    [InstallFact]
    public void Install_transmit_all_sends_every_result_in_order_one_after_the_other_and_charges_per_packet()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        var box = PartOf(s, "ScienceBox");
        Put(s, pod, Datum("A", 1, 1.0));
        Put(s, box, Datum("B", 1, 1.0), Datum("C", 1, 0.5));
        var action = s.GetAvailableActions(0, pod).Single(a => a.ActionId == DemoFreePlaySession.ActionScienceTransmitAll);
        Assert.True(action.Enabled);
        Assert.Equal("Transmit all", action.Label);

        var order = new List<string>();
        s.ScienceEventRaised += e => { if (e.Kind == ScienceEventKind.Transmitted) order.Add(e.SubjectId); };
        var before = Charge(s);
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceTransmitAll));
        Assert.True(s.ScienceTransmissionsInProgress == 3, string.Join(" | ", s.Messages.NewestFirst().Select(m => m.Title + ": " + m.Body)));
        // The first result is being sent, the others wait their turn.
        s.Step(0.02);
        Assert.Equal(3, s.ScienceTransmissionsInProgress);
        Assert.Equal(2, s.ScienceStateOf(0, box).Stored.Count);
        var inProgressCharge = new List<double>();
        for (var i = 0; i < 20000 && s.ScienceTransmissionsInProgress > 0; i++)
        {
            s.Step(0.02);
            if (i % 50 == 0)
                inProgressCharge.Add(Charge(s));
        }
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        // Queue order: the pod's storage, then the box.
        Assert.True(order.Count == 3, string.Join(" | ", s.Messages.NewestFirst().Select(m => m.Title + ": " + m.Body)));
        Assert.Equal(new[] { "probeA@KerbinLanded", "probeB@KerbinLanded", "probeC@KerbinLanded" }, order.ToArray());
        // One packet of 12 EC each (1 Mit, the antenna's packet is larger).
        Assert.Equal(3 * 12.0, before - Charge(s), 1);
        Assert.Empty(s.ScienceStateOf(0, pod).AllData());
        Assert.Empty(s.ScienceStateOf(0, box).AllData());
        Assert.True(Charge(s) < before - 1e-6);
        Assert.True(inProgressCharge.Count > 1 && inProgressCharge[0] > inProgressCharge[^1]);
    }

    [InstallFact]
    public void Install_transmit_all_leaves_samples_aboard_with_a_note_and_refuses_when_only_samples_remain()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        var box = PartOf(s, "ScienceBox");
        Put(s, box, Datum("S", 4, 0.0));
        var only = s.GetAvailableActions(0, pod).Single(a => a.ActionId == DemoFreePlaySession.ActionScienceTransmitAll);
        Assert.False(only.Enabled);
        Assert.Equal("only samples aboard", only.DisabledReason);
        Assert.Equal("only samples aboard", s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceTransmitAll));

        Assert.Null(s.RunExperiment(0, pod, 0)); // a crew report held by the pod's own experiment
        Put(s, box, Datum("S", 4, 0.0));
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceTransmitAll));
        Assert.Equal(1, s.ScienceTransmissionsInProgress);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title == "Transmit all" && m.Body.Contains("1 skipped"));
        for (var i = 0; i < 20000 && s.ScienceTransmissionsInProgress > 0; i++)
            s.Step(0.02);
        var left = s.ScienceStateOf(0, box).Stored;
        Assert.Single(left);
        Assert.Equal("probeS@KerbinLanded", left[0].SubjectId);
    }

    private static ScienceData Real(string experiment, double mits, double scalar) =>
        new(experiment + "@KerbinLanded", experiment, experiment, mits, 0.0, scalar, "", "Kerbin", ScienceSituation.Landed);

    [InstallFact]
    public void Install_transmit_all_warns_when_a_result_is_worth_less_sent_than_recovered_and_when_the_charge_will_not_last()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        var box = PartOf(s, "ScienceBox");
        Put(s, box, Real("temperatureScan", 1, 1.0));
        var full = s.AssessTransmitAll(0, pod)!;
        Assert.False(full.ValueWarning);
        Assert.Null(full.Message);

        Put(s, box, Real("temperatureScan", 1, 1.0), Real("mysteryGoo", 1, 0.3));
        var mixed = s.AssessTransmitAll(0, pod)!;
        Assert.Equal(2, mixed.SendableResults);
        Assert.Equal(1, mixed.WorthLessSent);
        Assert.True(mixed.ScienceIfSent < mixed.ScienceIfRecovered - 1e-6);
        Assert.False(mixed.ChargeWarning);
        Assert.Contains("1 result is worth less transmitted than recovered", mixed.Message);

        // The charge will not last: a small result is fine, a huge one warns.
        Put(s, box, Datum("A", 4, 1.0));
        Assert.False(s.AssessTransmitAll(0, pod)!.ChargeWarning);
        Put(s, box, Datum("Huge", 20000, 1.0));
        var big = s.AssessTransmitAll(0, pod)!;
        Assert.True(big.ChargeWarning);
        Assert.True(big.ChargeNeeded > big.ChargeAvailable);
        Assert.Equal(Charge(s), big.ChargeAvailable, 6);
        Assert.Contains("charge will not last", big.Message);
    }

    [InstallFact]
    public void Install_cancel_stops_the_queue_keeps_what_was_sent_and_the_button_comes_back()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        var box = PartOf(s, "ScienceBox");
        Put(s, box, Datum("Big", 200, 1.0), Datum("B", 4, 1.0), Datum("C", 4, 1.0));
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceTransmitAll));
        Assert.True(s.IsTransmittingThrough(0, pod));
        for (var i = 0; i < 150; i++)
            s.Step(0.02);
        Assert.Equal(3, s.ScienceTransmissionsInProgress);
        var actions = s.GetAvailableActions(0, pod);
        Assert.DoesNotContain(actions, a => a.ActionId == DemoFreePlaySession.ActionScienceTransmitAll);
        var cancel = actions.Single(a => a.ActionId == DemoFreePlaySession.ActionScienceTransmitAllCancel);
        Assert.Equal("Cancel", cancel.Label);

        var sent = new List<string>();
        s.ScienceEventRaised += e => { if (e.Kind == ScienceEventKind.Transmitted) sent.Add(e.SubjectId); };
        var chargeBefore = Charge(s);
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceTransmitAllCancel));
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        Assert.False(s.IsTransmittingThrough(0, pod));
        // The first result banked its sent share and keeps the rest; the two waiting results are untouched.
        Assert.Single(sent);
        var left = s.ScienceStateOf(0, box).Stored;
        Assert.Equal(3, left.Count);
        Assert.True(left[0].Amount < 200 && left[0].Amount > 0);
        Assert.Equal(4, left[1].Amount, 9);
        Assert.Equal(4, left[2].Amount, 9);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmission cancelled"));
        // Nothing more is drawn once cancelled, and the Transmit all button is back.
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        Assert.True(chargeBefore - Charge(s) < 0.05, "only the craft's own idle draw, no packets: " + (chargeBefore - Charge(s)));
        Assert.Contains(s.GetAvailableActions(0, pod), a => a.ActionId == DemoFreePlaySession.ActionScienceTransmitAll && a.Enabled);
        Assert.Equal("not transmitting", s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceTransmitAllCancel));
    }

    [InstallFact]
    public void Install_running_out_of_charge_cancels_the_current_result_and_keeps_the_rest()
    {
        var s = PodWithBox();
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        var box = PartOf(s, "ScienceBox");
        // A huge first result the pool cannot pay for, then two more behind it.
        Put(s, box, Datum("Huge", 20000, 1.0), Datum("B", 4, 1.0), Datum("C", 4, 1.0));
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceTransmitAll));
        Assert.Equal(3, s.ScienceTransmissionsInProgress);
        for (var i = 0; i < 100000 && s.ScienceTransmissionsInProgress > 0; i++)
            s.Step(0.02);
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        var left = s.ScienceStateOf(0, box).Stored;
        Assert.Equal(3, left.Count);
        Assert.True(left[0].Amount < 20000 && left[0].Amount > 0);
        Assert.Equal(4, left[1].Amount, 9);
        Assert.Equal(4, left[2].Amount, 9);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmission cancelled"));
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title == "Transmit all stopped" && m.Body.StartsWith("2 results"));
    }
}
