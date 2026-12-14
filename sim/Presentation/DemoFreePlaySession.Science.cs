// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Science;
using Periapsis.Sim.Science;

namespace Periapsis.Sim.Presentation;

public sealed partial class DemoFreePlaySession
{
    private readonly ScienceSituationTracker _scienceTracker = new();
    private int _scienceTrackerVessel = -1;

    /// <summary>The experiment definitions (plan 404), read once at load. Null: no science readout.</summary>
    public ExperimentCatalogue? ScienceExperiments { get; set; }

    /// <summary>Per-body science multipliers and thresholds (plan 404), read once at load. Null: no science readout.</summary>
    public BodyScienceTable? ScienceBodies { get; set; }

    /// <summary>
    /// The science situation of the controlled vessel now (plan 404), or null with no vessel or no body table. Landed counts
    /// the ground, a building and a person standing on the ground; the sea gives splashed. Keeps the previous result so a
    /// vessel hovering at a threshold does not flip (<see cref="ScienceTuning.HysteresisFraction"/>); call it at a few hertz,
    /// not per physics step.
    /// </summary>
    public ScienceSituation? CurrentScienceSituation()
    {
        if (ScienceBodies is not { } table || World.Vessels.Count <= PrimaryVesselIndex)
            return null;
        if (!TryGetPrimaryAltitudes(out _, out var seaLevelMetres) || !TryGetPrimaryRelativeState(out _, out var body))
            return null;
        if (_scienceTrackerVessel != PrimaryVesselIndex)
        {
            _scienceTracker.Reset();
            _scienceTrackerVessel = PrimaryVesselIndex;
        }
        var input = table.InputFor(
            body.Name ?? "", seaLevelMetres, IsVesselLanded(PrimaryVesselIndex), IsSplashed, body.AtmosphereTopAltitude ?? 0.0);
        return _scienceTracker.Update(input);
    }

    /// <summary>
    /// The biome the subject uses: measured now, not the HUD's throttled value (<see cref="CurrentBiome"/>), because a subject filed
    /// under the biome of a moment ago would be wrong right after a switch or a placement.
    /// </summary>
    private Periapsis.Sim.Bodies.BiomeResult? ScienceBiome() => BiomeOfVessel(PrimaryVesselIndex);

    /// <summary>
    /// Plan 1476: where experiment module <paramref name="m"/> counts the controlled vessel as being: the situation and the biome key its subject is filed under. An ordinary module reads
    /// <see cref="CurrentScienceSituation"/> and the biome under the vessel; a plugin module with a rule (<see cref="ScienceModuleRules"/>) reads them its own way. Null when no situation applies.
    /// </summary>
    private (ScienceSituation Situation, string? BiomeKey)? ScienceViewFor(ScienceExperimentModule m)
    {
        var rule = m.Rule;
        // Plan 1596: the situation of a module that finds its own.
        if (ScienceModuleRules.TryNearAnomaly(rule, out _, out _) && CurrentScienceSituation() is not null)
            return (IsVesselLanded(PrimaryVesselIndex) || IsSplashed ? ScienceSituation.Landed : ScienceSituation.FlyingLow, NearestAnomalyFor(rule)?.Key);
        if (ScienceModuleRules.ChordWidths(rule) is not null && CurrentScienceSituation() is not null)
            return (ScienceSituation.InSpaceLow, null);
        if (rule is not null && ScienceBodies is { } table && TryGetPrimaryRelativeState(out _, out var body))
        {
            var scale = ScienceModuleRules.SpaceScale(rule);
            if (System.Math.Abs(scale - 1.0) > 1e-9 && TryGetPrimaryAltitudes(out _, out var seaLevelMetres))
            {
                var input = table.InputFor(body.Name ?? "", seaLevelMetres, IsVesselLanded(PrimaryVesselIndex), IsSplashed, body.AtmosphereTopAltitude ?? 0.0);
                input = input with { SpaceThresholdMetres = input.SpaceThresholdMetres * scale };
                return (ScienceSituations.Classify(input), ScienceBiome()?.Key);
            }
            if (ScienceModuleRules.IsBathymetry(rule))
            {
                var sea = IsSplashed;
                return (sea ? ScienceSituation.Splashed : ScienceSituation.InSpaceHigh, sea ? (ScienceBiome()?.Key ?? "") + ScienceModuleRules.ShallowSuffix : null);
            }
        }
        return CurrentScienceSituation() is { } situation ? (situation, ScienceBiome()?.Key) : null;
    }

    /// <summary>The subject of experiment <paramref name="experimentId"/> for the controlled vessel now (plan 404), or null.</summary>
    public ScienceSubject? CurrentScienceSubject(string experimentId)
    {
        if (ScienceExperiments?.Find(experimentId) is not { } experiment || CurrentScienceSituation() is not { } situation)
            return null;
        if (!TryGetPrimaryRelativeState(out _, out var body))
            return null;
        return ScienceSubjects.Build(experiment, body.Name ?? "", situation, ScienceBiome()?.Key);
    }

    /// <summary>
    /// The debug window's line on the science subject (plan 404): the situation, the biome and, for the chosen experiment, whether it
    /// can run here and the subject id. Empty experiment id: situation and biome only.
    /// </summary>
    public string CurrentScienceSubjectText(string? experimentId)
    {
        if (CurrentScienceSituation() is not { } situation || !TryGetPrimaryRelativeState(out _, out var body))
            return "no science subject";
        var text = situation.Words() + ", " + (ScienceBiome()?.DisplayName ?? "no biome") + " (" + (body.ShownName ?? "?") + ")";
        if (string.IsNullOrEmpty(experimentId) || ScienceExperiments?.Find(experimentId!) is not { } experiment)
            return text;
        var availability = ScienceSubjects.Availability(experiment, situation, (body.AtmosphereTopAltitude ?? 0.0) > 0);
        var subject = ScienceSubjects.Build(experiment, body.Name ?? "", situation, ScienceBiome()?.Key);
        return text + "\n" + experiment.Title + ": " + (availability == ExperimentAvailability.Available ? subject.Id : "cannot run here (" + availability + ")");
    }
}
