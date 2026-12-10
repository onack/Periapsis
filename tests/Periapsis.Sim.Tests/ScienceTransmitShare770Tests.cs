// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 770: a subject's transmissions together pay at most its value times the transmit scalar; transmitting again pays 0, recovering still earns the rest. The warning and the
/// efficiency line the dialog and the part window show, and a transmission that pays 0 still counts as data received.
/// </summary>
public class ScienceTransmitShare770Tests
{
    private const string Subject = "thermo@BodySrfLandedShores";

    // A thermometer-like experiment: the base value equals the cap (5), data scale 1, body multiplier 1, recovery slot 1.
    private static readonly ScienceSubjectValue Thermo = new("Thermo", 5, 5, 1, 1.0, 1.0);

    private static ScienceLedger Ledger() => new() { Enabled = true, Resolver = (_, _, _) => Thermo };

    private static ScienceEvent Event(ScienceEventKind kind, double factor) =>
        new(kind, 100.0, "Vessel", "part", Subject, "thermo", "Body", ScienceSituation.Landed, 5, 0.0, factor);

    [Fact]
    public void A_half_scalar_experiment_pays_its_half_once_and_nothing_the_second_time_and_a_full_scalar_pays_everything_once()
    {
        var full = Ledger();
        full.Record(Event(ScienceEventKind.Transmitted, 1.0));
        Assert.Equal(5.0, full.Balance, 9);
        full.Record(Event(ScienceEventKind.Transmitted, 1.0));
        Assert.Equal(5.0, full.Balance, 9);

        var ledger = Ledger();
        Assert.Equal(2.5, ledger.Preview(ScienceEventKind.Transmitted, "thermo", "Body", ScienceSituation.Landed, Subject, 5, 0.5), 9);
        ledger.Record(Event(ScienceEventKind.Transmitted, 0.5));
        Assert.Equal(2.5, ledger.Balance, 9);
        // The old rule paid 5 x 0.5 x (1 - 2.5 / 5) = 1.25 here, and kept creeping.
        Assert.Equal(0.0, ledger.Preview(ScienceEventKind.Transmitted, "thermo", "Body", ScienceSituation.Landed, Subject, 5, 0.5), 9);
        for (var i = 0; i < 5; i++)
            ledger.Record(Event(ScienceEventKind.Transmitted, 0.5));
        Assert.Equal(2.5, ledger.Balance, 9);
    }

    [Fact]
    public void Recovering_after_a_transmission_pays_the_rest_and_the_share_survives_a_save()
    {
        var ledger = Ledger();
        ledger.Record(Event(ScienceEventKind.Transmitted, 0.5));
        var text = ledger.ToFileText();
        var loaded = Ledger();
        loaded.LoadFromFileText(text);
        Assert.Equal(2.5, loaded.Find(Subject)!.Transmitted, 9);
        loaded.Record(Event(ScienceEventKind.Transmitted, 0.5));
        Assert.Equal(2.5, loaded.Balance, 9);
        // 5 x recovery 1 x (1 - 2.5 / 5) = 2.5: the rest.
        loaded.Record(Event(ScienceEventKind.Recovered, 1.0));
        Assert.Equal(5.0, loaded.Balance, 9);
    }

    [Fact]
    public void A_revert_puts_the_transmitted_share_back()
    {
        var ledger = Ledger();
        ledger.MarkLaunch();
        ledger.Record(Event(ScienceEventKind.Transmitted, 0.5));
        ledger.RestoreLaunch();
        ledger.Record(Event(ScienceEventKind.Transmitted, 0.5));
        Assert.Equal(2.5, ledger.Balance, 9);
    }

    [Fact]
    public void The_efficiency_line_reads_as_a_percentage()
    {
        Assert.Equal("Transmits: 50 %", DemoFreePlaySession.TransmitEfficiencyText(0.5));
        Assert.Equal("Transmits: 45 %", DemoFreePlaySession.TransmitEfficiencyText(0.45));
        Assert.Equal("Transmits: 100 %", DemoFreePlaySession.TransmitEfficiencyText(1.0));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_second_crew_report_is_warned_pays_nothing_and_still_counts_as_data_received()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        });
        var s = result.Session;
        s.GameMode = "Science";
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        var pod = s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == "mk1pod_v2").PartInstanceId;
        var name = s.World.Vessels[0].Vessel.Name ?? "Vessel";
        var received = 0;
        s.ScienceEventRaised += e => { if (e.Kind == ScienceEventKind.Transmitted) received++; };
        var request = new ScienceDialogRequest(0, name, pod, 0, ScienceDialogMode.Result);
        for (var round = 0; round < 2; round++)
        {
            Assert.Null(s.RunExperiment(0, pod, 0));
            var entry = s.BuildScienceDialog(request)!.Entries.Single();
            Assert.Equal("Transmits: 100 %", entry.TransmitEfficiency);
            if (round == 0)
                Assert.Equal("", entry.TransmitWarning);
            else
                Assert.Equal("Transmitting gives 0 science", entry.TransmitWarning);
            Assert.True(entry.Buttons.Single(b => b.Id == ScienceDialogButton.Transmit).Enabled);
            Assert.Null(s.StartTransmission(0, pod, 0, s.ScienceStateOf(0, pod).Module(0).Data!));
            for (var i = 0; i < 2000 && s.ScienceStateOf(0, pod).Module(0).Data is not null; i++)
                s.Step(0.02);
        }
        Assert.Equal(2, received);
        Assert.True(s.RealScienceLedger!.Balance > 0.0);
    }
}
