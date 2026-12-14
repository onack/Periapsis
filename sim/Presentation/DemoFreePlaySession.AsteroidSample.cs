// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Science;
using Periapsis.Sim.SpaceObjects;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>The rock a person outside can take a sample of (plan 790): its name, its size class and whether a craft holds it.</summary>
/// <param name="ExperimentId">Plan 799: <c>asteroidSample</c> for a rock, <c>cometSample_</c> and the comet's orbit type for a comet (docs/41 section 6.3).</param>
/// <param name="CometType">The comet's orbit type name, or null for an asteroid.</param>
public sealed record AsteroidSampleSource(string Name, int SizeClass, bool Held, string ExperimentId = DemoFreePlaySession.AsteroidSampleExperimentId, string? CometType = null);

/// <summary>
/// Plan 790 (docs/41 section 10): the install's <c>asteroidSample</c> experiment (60 base, 70 cap, any situation). No part carries it, so who takes it is our design [H]: the person outside, standing at
/// a rock they touch (a free asteroid, or one a craft holds), takes a sample into their own container. The result is a subject of the body and situation the rock is in, as any experiment's is, and joins the ledger
/// as a collected result like the surface sample's.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The experiment id of the sample of a rock (the install's <c>asteroidSample</c>).</summary>
    public const string AsteroidSampleExperimentId = "asteroidSample";

    /// <summary>The rock the controlled person stands within reach of ([H]: <see cref="SpaceObjectRules.SampleReachMetres"/> from its surface), or null when nobody is outside or no rock is that near.</summary>
    public AsteroidSampleSource? AsteroidSampleSourceNear()
    {
        if (PrimaryKind != VesselKind.Eva || !TryPrimaryPhys(out var phys, out var body))
            return null;
        AsteroidSampleSource? best = null;
        var bestGap = double.MaxValue;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (i == PrimaryVesselIndex)
                continue;
            var entry = World.Vessels[i];
            if (entry.Kind == VesselKind.SpaceObject && entry.SpaceObject is { } rock && entry.Vessel.DominantBodyId == body.Id)
            {
                var state = TwoBody.StateFromElements(body.Mu, entry.Vessel.Elements, phys.UniversalTime);
                var gap = (state.Position - phys.Position).Magnitude - rock.RadiusMetres - EvaMotion.RadiusMetres;
                if (gap <= SpaceObjectRules.SampleReachMetres && gap < bestGap)
                {
                    best = rock.Comet is { } comet
                        ? new AsteroidSampleSource(rock.Name, rock.SizeClass, false, CometRules.SampleExperimentId(comet.Type), comet.Type)
                        : new AsteroidSampleSource(rock.Name, rock.SizeClass, false);
                    bestGap = gap;
                }
            }
            else if (entry.Kind == VesselKind.Craft)
            {
                foreach (var (partId, held) in HeldAsteroidsOf(i))
                {
                    if (EvaGapToPart(i, partId) is { } gap && gap <= SpaceObjectRules.SampleReachMetres && gap < bestGap)
                    {
                        best = new AsteroidSampleSource(held.Name, held.SizeClass, true);
                        bestGap = gap;
                    }
                }
            }
        }
        return best;
    }

    /// <summary>The subject the sample would be filed under here, or null when no situation or experiment applies.</summary>
    private ScienceSubject? AsteroidSampleSubject(string experimentId, out Periapsis.Data.Science.ExperimentDefinition? def)
    {
        def = ScienceExperiments?.Find(experimentId);
        if (def is null || CurrentScienceSituation() is not { } situation || !TryGetPrimaryRelativeState(out _, out var body))
            return null;
        return ScienceSubjects.Build(def, body.Name ?? "", situation, ScienceBiome()?.Key);
    }

    /// <summary>Null when the person outside can take a sample of a rock now, else why not (the first thing missing).</summary>
    public string? AsteroidSampleRefusal()
    {
        if (PrimaryKind != VesselKind.Eva || OwnPersonPartId(out var selfVessel) is not { } selfPart)
            return Txt.Get("#PERI_as_not_outside");
        if (SurfaceSampleFacilityRefusal() is { } facility)
            return facility;
        if (AsteroidSampleSourceNear() is not { } source)
            return Txt.Get("#PERI_as_walk_up");
        if (AsteroidSampleSubject(source.ExperimentId, out var def) is not { } subject || def is null)
            return Txt.Get("#PERI_sc_unknown_exp");
        if (def.RequiredExperimentLevel is double need && need > ScienceExperimentLevel)
            return Periapsis.Data.Localization.OwnText.Get("#PERI_ref_needs_facility");
        TryGetPrimaryRelativeState(out _, out var body);
        if (CurrentScienceSituation() is { } situation && ScienceSubjects.Availability(def, situation, (body.AtmosphereTopAltitude ?? 0.0) > 0) != ExperimentAvailability.Available)
            return Periapsis.Data.Localization.OwnText.Get("#PERI_ref_not_in_situation");
        var data = SampleData(def, subject);
        return ContainerCannotTake(selfVessel, selfPart, data) is { } why ? why : null;
    }

    private ScienceData SampleData(Periapsis.Data.Science.ExperimentDefinition def, ScienceSubject subject, string? source = null)
    {
        // The sample is kept like the person's surface sample: the transmit share of that experiment's module on their part when it has one.
        var scalar = 1.0;
        foreach (var m in ExperimentModulesOf(EvaPartName))
            if (string.Equals(m.ExperimentId, SurfaceSampleExperimentId, StringComparison.Ordinal) && m.TransmitScalar is { } s)
                scalar = s;
        return new ScienceData(subject.Id, def.Id, def.Title, def.BaseValue * def.DataScale, 0.0, scalar, ScienceResultText.Pick(def, subject) ?? "", subject.BodyName, subject.Situation, source);
    }

    /// <summary>The science the sample would still bank here (the ledger's preview), or null when none applies (as <see cref="ExperimentScienceRemaining"/>).</summary>
    public double? AsteroidSampleScienceRemaining()
    {
        if (RealScienceLedger is not { Enabled: true } ledger || AsteroidSampleSourceNear() is not { } source
            || AsteroidSampleSubject(source.ExperimentId, out var def) is not { } subject || def is null || CurrentScienceSituation() is not { } situation)
            return null;
        if (HeldSubject(PrimaryVesselIndex, subject.Id) is not null)
            return 0.0;
        return ledger.Preview(ScienceEventKind.Transmitted, def.Id, subject.BodyName, situation, subject.Id, def.BaseValue * def.DataScale, 1.0);
    }

    /// <summary>Takes a sample of the rock the person outside touches into their own container (the Crew window's button). Returns null, or why not.</summary>
    public string? TakeAsteroidSample()
    {
        if (AsteroidSampleRefusal() is { } refusal)
            return refusal;
        var source = AsteroidSampleSourceNear()!;
        var subject = AsteroidSampleSubject(source.ExperimentId, out var def)!.Value;
        var data = SampleData(def!, subject, source.Name);
        var worth = AsteroidSampleScienceRemaining();
        var selfPart = OwnPersonPartId(out var selfVessel)!;
        AddToContainer(selfVessel, selfPart, data);
        RaiseScience(ScienceEventKind.Collected, VesselNameOf(selfVessel), selfPart, data, 0.0);
        var where = ShownBody(subject.BodyName) + " " + subject.Situation.Words();
        var note = source.CometType is null
            ? Txt.Get("#PERI_as_note", source.Name, SpaceObjectRules.Letter(source.SizeClass).ToString(), where)
            : Txt.Get("#PERI_as_note_comet", source.Name, SpaceObjectRules.Letter(source.SizeClass).ToString(), source.CometType, where);
        if (worth is { } w)
            note += ", " + Txt.Get("#PERI_as_science", System.Math.Round(System.Math.Max(0.0, w), 1).ToString("0.#", CultureInfo.InvariantCulture));
        PostMessage(MessageCategory.Science, MessageSeverity.Good, Txt.Get("#PERI_as_taken", def!.Title), Txt.Get("#PERI_as_taken_body", note), toast: true);
        return null;
    }
}
