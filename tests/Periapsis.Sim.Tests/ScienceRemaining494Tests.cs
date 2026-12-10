// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 494 (owner design choice): an experiment's button shows the science still to gain in the situation and biome of now.</summary>
public class ScienceRemaining494Tests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData(0.0, " · 0")]
    [InlineData(2.46, " · 2.5")]
    public void The_badge_is_a_middle_dot_and_a_plus_never_a_bracket(double? remaining, string badge)
    {
        Assert.Equal(badge, DemoFreePlaySession.ScienceRemainingBadge(remaining));
        Assert.DoesNotContain("(", DemoFreePlaySession.ScienceRemainingBadge(remaining));
    }

    private static DemoFreePlaySession? Pad(string mode)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        });
        result.Session.GameMode = mode;
        for (var i = 0; i < 50; i++)
            result.Session.Step(0.02);
        return result.Session;
    }

    private static string PartOf(DemoFreePlaySession s, string partName) =>
        s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == partName).PartInstanceId;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_crew_window_report_label_carries_the_science_value_plan_552()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        var name = s.World.Vessels[0].Crew?.SelectMany(kv => kv.Value).FirstOrDefault();
        if (name == null || !s.CrewReportAvailable(name))
            return;
        var remaining = s.CrewReportScienceRemaining(name);
        Assert.NotNull(remaining);
        Assert.Equal("Report" + DemoFreePlaySession.ScienceRemainingBadge(remaining), s.CrewReportButtonLabel(name));
        Assert.Contains(" · ", s.CrewReportButtonLabel(name));
        Assert.DoesNotContain("+", s.CrewReportButtonLabel(name));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_sandbox_shows_no_figure()
    {
        var s = Pad("Sandbox");
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        Assert.Null(s.ExperimentScienceRemaining(0, pod, 0));
        Assert.DoesNotContain(s.GetAvailableActions(0, pod), a => a.Label.Contains('·'));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_science_game_shows_the_full_value_then_nothing_once_the_result_is_held_and_less_after_the_archive_earned_some()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        var pod = PartOf(s, "mk1pod_v2");
        var def = s.ScienceExperiments!.Find("crewReport")!;
        var fresh = s.ExperimentScienceRemaining(0, pod, 0);
        Assert.NotNull(fresh);
        Assert.True(fresh > 0.0, "a subject never met has science to gain");
        // The figure is what the ledger would bank for a full result here: base value times the situation's multiplier, nothing earned yet.
        var subject = s.CurrentScienceSubject(def.Id)!.Value.Id;
        Assert.Equal(s.RealScienceLedger!.Preview(ScienceEventKind.Transmitted, def.Id, "Kerbin", ScienceSituation.Landed, subject, def.BaseValue * def.DataScale, 1.0), fresh!.Value, 9);
        // The button carries it after its label.
        var run = s.GetAvailableActions(0, pod).First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.EndsWith(DemoFreePlaySession.ScienceRemainingBadge(fresh), run.Label);

        // Some of the subject is earned in the archive: less is left, the cap counted.
        s.RealScienceLedger!.Record(new ScienceEvent(ScienceEventKind.Recovered, 0, "V", "p", subject, def.Id, "Kerbin", ScienceSituation.Landed, def.BaseValue * def.DataScale, 0.0));
        var after = s.ExperimentScienceRemaining(0, pod, 0)!.Value;
        Assert.True(after < fresh.Value - 1e-9, $"{after} should be under {fresh}");

        // Held aboard: the run is refused as a duplicate and there is nothing more to gain from it.
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Equal(0.0, s.ExperimentScienceRemaining(0, pod, 0)!.Value, 9);
        var held = s.GetAvailableActions(0, pod).First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.EndsWith(" · 0", held.Label);
    }
}
