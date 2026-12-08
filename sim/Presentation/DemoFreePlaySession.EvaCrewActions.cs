// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

public sealed partial class DemoFreePlaySession
{
    /// <summary>Plan 438: the experiment id of the person's report taken outside (the install's <c>evaReport</c>).</summary>
    public const string EvaReportExperimentId = "evaReport";

    /// <summary>Plan 438: the experiment id of the person's surface sample (the install's <c>surfaceSample</c>).</summary>
    public const string SurfaceSampleExperimentId = "surfaceSample";

    /// <summary>
    /// Plan 438: where the controlled person runs experiment <paramref name="experimentId"/>: the vessel index, their own part and the index of that part's module for it. Null when nobody
    /// is outside or their part carries no such experiment (the Crew window then shows no button).
    /// </summary>
    public (int Vessel, string PartId, int Module)? EvaExperimentTarget(string experimentId)
    {
        if (PrimaryKind != VesselKind.Eva || PrimaryVesselIndex < 0 || PrimaryVesselIndex >= World.Vessels.Count)
            return null;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { } parts)
            return null;
        foreach (var part in parts)
        {
            if (!string.Equals(part.PartName, EvaPartName, StringComparison.Ordinal))
                continue;
            var modules = ExperimentModulesOf(part.PartName);
            for (var k = 0; k < modules.Count; k++)
                if (string.Equals(modules[k].ExperimentId, experimentId, StringComparison.Ordinal))
                    return (PrimaryVesselIndex, part.PartInstanceId, k);
        }
        return null;
    }

    /// <summary>Plan 438: null when the person outside can plant a flag now (standing, not on a ladder, the astronaut complex allows it), else why not.</summary>
    public string? PlantFlagRefusal() =>
        PrimaryKind != VesselKind.Eva ? "not outside"
        : EvaHeld ? "let go of the ladder first"
        : !_evaOnGround ? "only while standing on the ground"
        : FlagFacilityRefusal();

    /// <summary>
    /// Plan 438: true when the Crew window should offer experiment <paramref name="experimentId"/> to the person outside. Plan 2177: the EVA science row is not listed at all
    /// while the person carries no kit (the original hides it; <see cref="EvaExperimentRefusal"/> still says why to any caller that asks).
    /// </summary>
    public bool EvaExperimentAvailable(string experimentId) =>
        EvaExperimentTarget(experimentId) is not null
        && !(string.Equals(experimentId, EvaScienceExperimentId, StringComparison.Ordinal) && EvaScienceKitRefusal() is not null);

    /// <summary>
    /// Plan 438: null when the person outside can run <paramref name="experimentId"/> now, else why not: the facility level first (surface samples need the research building's
    /// level), then the experiment's own rules ("holds a result", "not in this situation", ...).
    /// </summary>
    public string? EvaExperimentRefusal(string experimentId)
    {
        if (EvaExperimentTarget(experimentId) is not { } t)
            return "not available here";
        if (string.Equals(experimentId, SurfaceSampleExperimentId, StringComparison.Ordinal) && SurfaceSampleFacilityRefusal() is { } facility)
            return facility;
        return ExperimentRunRefusal(t.Vessel, t.PartId, t.Module);
    }

    /// <summary>Plan 438: runs <paramref name="experimentId"/> for the person outside (a held result opens the science dialog on it). Returns null, or why not.</summary>
    public string? RunEvaExperiment(string experimentId)
    {
        if (EvaExperimentTarget(experimentId) is not { } t)
            return "not available here";
        if (string.Equals(experimentId, SurfaceSampleExperimentId, StringComparison.Ordinal) && SurfaceSampleFacilityRefusal() is { } facility)
            return facility;
        if (ScienceStateOf(t.Vessel, t.PartId).Module(t.Module).Data is not null)
        {
            RequestScienceDialog(new ScienceDialogRequest(t.Vessel, VesselNameOf(t.Vessel), t.PartId, t.Module, ScienceDialogMode.Review));
            return null;
        }
        var ran = RunExperiment(t.Vessel, t.PartId, t.Module);
        if (ran is null && string.Equals(experimentId, EvaScienceExperimentId, StringComparison.Ordinal) && EvaScienceKitsUsedPerRun > 0)
            RemoveCarried(EvaScienceKitItem, EvaScienceKitsUsedPerRun);
        return ran;
    }

    /// <summary>Inventory step 7: the experiment id of the EVA science run with a kit (the install's <c>evaScience</c>).</summary>
    public const string EvaScienceExperimentId = "evaScience";

    /// <summary>The cargo item a person carries to run <see cref="EvaScienceExperimentId"/> (the install's only part that names it).</summary>
    public const string EvaScienceKitItem = "evaScienceKit";

    /// <summary>
    /// How many kits one EVA science run uses up. Zero: the kit is not consumed. <c>[H]</c> (owner observation 5: the install's files do not say whether or how many a run uses); this one number is where
    /// the rule lives, so a measured rule changes one line.
    /// </summary>
    public int EvaScienceKitsUsedPerRun { get; set; }

    /// <summary>
    /// Inventory step 7: null when the person outside carries an EVA science kit, else "needs an EVA science kit". A session with no inventory data for the person (no part catalogue) does not ask for one,
    /// as for the chute and the jetpack.
    /// </summary>
    public string? EvaScienceKitRefusal() => CarriedCount(EvaScienceKitItem) is { } held && held < 1 ? "needs an EVA science kit" : null;
}
