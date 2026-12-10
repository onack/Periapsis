// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 418: a vessel holds one result per subject (owner design choice). A result kept from inside a crewed part goes to the part's own container and frees the
/// experiment; a same-subject run, store, collect or boarding is refused; a new situation or biome is allowed.
/// </summary>
[Trait("Tier", "Install")]
public class Science418Tests
{
    private readonly ITestOutputHelper _out;

    public Science418Tests(ITestOutputHelper output) => _out = output;

    private static DemoFreePlaySession? Pad(string craft, bool runway = false)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", runway ? "SPH" : "VAB", craft),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, RequestRunway = runway,
        }).Session;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static string PartOf(DemoFreePlaySession s, int vessel, string partName) =>
        s.World.Vessels[vessel].AssemblyParts!.First(p => p.PartName == partName).PartInstanceId;

    [InstallFact]
    public void Install_running_an_experiment_posts_a_toast_and_opens_no_dialog_plan_648_and_keep_in_the_pod_stores_the_report_and_a_same_subject_rerun_is_refused_but_a_new_situation_is_allowed()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 2);
        var pod = PartOf(s, 0, "mk1pod_v2");
        Assert.Null(s.RunCrewReport(s.PrimaryCrew.Values.SelectMany(n => n).First()));
        Assert.Null(s.PendingScienceDialog);
        var toasts = s.TakeCareerToasts();
        Assert.Contains(toasts, t => t.Text.Contains("recorded"));
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        var request = s.PendingScienceDialog!;
        // Keep moves the result into the pod's own container and frees the experiment.
        Assert.Null(s.ExecuteScienceDialogAction(request, 0, 0, "keep"));
        s.DismissScienceDialog();
        Assert.Null(s.ScienceStateOf(0, pod).Module(0).Data);
        Assert.Single(s.ScienceStateOf(0, pod).Stored);
        // Plan 760: the crew report follows the rule too, so the same subject again (same place) is refused.
        Assert.StartsWith("You already have", s.ExperimentRunRefusal(0, pod, 0));
        // A new situation is a new subject: it runs, and Keep stores a second result.
        var home = s.DebugBodies().First(b => b.Name == "Kerbin");
        Assert.True(s.DebugSetCircularOrbit(home.Id, 100_000, out var message), message);
        Run(s, 1);
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        Assert.Null(s.ExecuteScienceDialogAction(s.PendingScienceDialog!, 0, 0, "keep"));
        Assert.Equal(2, s.ScienceStateOf(0, pod).Stored.Count);
        Assert.NotEqual(s.ScienceStateOf(0, pod).Stored[0].SubjectId, s.ScienceStateOf(0, pod).Stored[1].SubjectId);
        Assert.StartsWith("You already have", s.ExperimentRunRefusal(0, pod, 0));
        // Moving a stored duplicate inside the vessel never creates a second copy, and a transmit-free vessel keeps both.
        Assert.Equal(2, s.ScienceDataOf(0).Count);
    }

    [InstallFact]
    public void Install_the_eva_store_and_rerun_collect_all_and_boarding_all_refuse_a_duplicate()
    {
        var s = Pad("Crater Crawler.craft", runway: true);
        if (s == null)
            return;
        var moon = s.DebugBodies().First(b => b.Name == "Mun");
        Assert.True(s.DebugLandOnSurface(moon.Id, 5, 5, out var landMessage), landMessage);
        Run(s, 3);
        var pod = s.World.Vessels[0].AssemblyParts!.First(p => p.PartName.StartsWith("landerCabinSmall")).PartInstanceId;
        var crew = s.PrimaryCrew.Values.SelectMany(n => n).First();
        Assert.Null(s.GoEva(crew));
        s.TryPrimaryPhys(out var standing, out var evaBody);
        var bodyFixed = Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(standing.Position, evaBody.RotationAngleAt(standing.UniversalTime));
        var up = bodyFixed.Normalized;
        s.SetEvaGroundProbeOverride(new Periapsis.Sim.Physics.PlaneGroundProbe(bodyFixed - up * Periapsis.Sim.Physics.EvaMotion.RadiusMetres, up));
        Run(s, 3);
        var personPart = s.World.Vessels[0].AssemblyParts![0].PartInstanceId;
        var run = s.GetAvailableActions(0, personPart).First(a => a.Label.Contains("EVA Report"));
        Assert.Null(s.ExecuteAction(0, personPart, run.ActionId));
        Assert.Null(s.TakeExperimentData(0, personPart, 1));
        var craftIndex = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);

        // Stored in the pod, the person's module is free again, but the subject is held aboard the craft only: the person's own re-run
        // is refused while they carry it and, once stored, allowed to run elsewhere only in a new situation.
        Assert.Contains("already have", s.ExperimentRunRefusal(0, personPart, 1));
        Assert.Null(s.StoreCarriedData(craftIndex, pod));
        var held = s.ScienceStateOf(craftIndex, pod).Stored.Single();
        // A person is a separate vessel, so the stored subject can be run again by them: that is the duplicate the other paths must refuse.
        Assert.Null(s.ExecuteAction(0, personPart, run.ActionId));
        Assert.Equal(held.SubjectId, s.ScienceStateOf(0, personPart).Module(1).Data!.SubjectId);
        Assert.Null(s.TakeExperimentData(0, personPart, 1));

        // Store (plan 511): the pod already holds this subject, so the carried copy is discarded and the store still succeeds.
        Assert.Null(s.ContainerStoreRefusal(craftIndex, pod));
        Assert.Null(s.StoreCarriedData(craftIndex, pod));
        Assert.Empty(s.ScienceStateOf(0, personPart).Stored);
        Assert.Single(s.ScienceStateOf(craftIndex, pod).Stored);
        // Carry it once more for the collect and boarding checks.
        Assert.Null(s.ExecuteAction(0, personPart, run.ActionId));
        Assert.Null(s.TakeExperimentData(0, personPart, 1));
        // Collect all: the person already carries it, so the pod's copy stays.
        s.CollectContainerData(craftIndex, pod);
        Assert.Single(s.ScienceStateOf(craftIndex, pod).Stored);
        Assert.Single(s.ScienceStateOf(0, personPart).Stored);
        // Boarding with a duplicate (plan 511) always succeeds: the carried copy is discarded, the pod keeps its one.
        Assert.Null(s.WhyCannotBoard());
        Assert.Null(s.Board());
        Assert.Equal(VesselKind.Craft, s.PrimaryKind);
        var after = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);
        Assert.Single(s.ScienceStateOf(after, pod).Stored);
        Assert.Single(s.ScienceDataOf(after));
    }
}
