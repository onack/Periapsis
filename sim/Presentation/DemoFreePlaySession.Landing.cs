// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Presentation;

/// <summary>What the landing aids of plan 386 know now: where the paths come down, and the suicide burn.</summary>
/// <param name="Current">Where the vessel's present path meets a surface (an airless body), or null.</param>
/// <param name="Nodes">Per manoeuvre node, where the path after its burn meets a surface (an airless body), or null; empty without a plan.</param>
/// <param name="Burn">When a full-thrust burn must start to stop over <paramref name="Current"/>, or null (no landing on this body, no thrust).</param>
/// <param name="UniversalTime">The time these were computed for.</param>
public sealed record LandingAidsState(LandingSpot? Current, IReadOnlyList<LandingSpot?> Nodes, SuicideBurnTiming? Burn, double UniversalTime)
{
    /// <summary>Nothing predicted.</summary>
    public static LandingAidsState None { get; } = new(null, Array.Empty<LandingSpot?>(), null, 0.0);
}

public sealed partial class DemoFreePlaySession
{
    /// <summary>Fewest real seconds between two recomputations of the landing aids (the work is a few thousand Kepler steps).</summary>
    public const double LandingAidsMinRealSeconds = 0.4;

    /// <summary>Plan 435: true while a manoeuvre handle is held (the panel sets it); the planned-orbit searches wait for the release.</summary>
    public bool ManoeuvreDragActive { get; set; }

    private double _landingStopMarginMetres = Periapsis.Data.Settings.LandingAidSettings.DefaultStopMarginMetres;
    private double _landingReactionSeconds = Periapsis.Data.Settings.LandingAidSettings.DefaultReactionSeconds;

    /// <summary>Plan 1551: the suicide-burn cue's margins (settings <c>Landing.StopMarginMetres</c>, <c>Landing.ReactionSeconds</c>); the engines' spool-up is read off the engines. Sanitised like the settings.</summary>
    public void SetLandingMargins(double stopMarginMetres, double reactionSeconds)
    {
        var margins = Periapsis.Data.Settings.LandingAidSettings.Of(stopMarginMetres, reactionSeconds);
        _landingStopMarginMetres = margins.StopMarginMetres;
        _landingReactionSeconds = margins.ReactionSeconds;
        _landingAidsStamp = 0; // recompute at once
    }

    /// <summary>
    /// Plan 1551: the rate (1/s) of the first-order lag with which the lit engines' output follows a throttle that goes up, as one engine with the same thrust-weighted spool time
    /// (an engine without the key is instant); null when none of them spools.
    /// </summary>
    private double? ActiveSpoolUpRate()
    {
        if (_partCatalogueByName is null || World.Vessels.Count <= PrimaryVesselIndex)
            return null;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { Count: > 0 } parts || entry.ActivatedPartIds is not { Count: > 0 } activated)
            return null;
        double weightSum = 0, timeSum = 0;
        foreach (var part in parts)
        {
            if (part.PartName is null || !activated.Contains(part.PartInstanceId)
                || !_partCatalogueByName.TryGetValue(part.PartName, out var def)
                || !DemoEngineModule.TryParseEngine(def, part.PartInstanceId, ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId), out var spec) || spec is null)
                continue;
            var limit = entry.ThrustLimits is { } limits && limits.TryGetValue(part.PartInstanceId, out var l) ? System.Math.Clamp(l, 0.0, 1.0) : 1.0;
            var weight = spec.Rescaled(part.EngineThrustFactor).MaxThrustNewtons * limit; // plan 2059: the rescaled thrust weighs the engines
            if (weight <= 0)
                continue;
            weightSum += weight;
            if (spec.AccelerationRate is { } rate && rate > 0 && double.IsFinite(rate))
                timeSum += weight / rate;
        }
        return weightSum > 0 && timeSum > 1e-9 ? weightSum / timeSum : null;
    }

    /// <summary>Plan 1551: the cue as it reads at <paramref name="nowUt"/>: the countdown computed at <paramref name="computedUt"/> runs down with the clock (the aids are recomputed only every few tenths of a second, and the path up to the burn is ballistic).</summary>
    public static SuicideBurnTiming? AgedBurn(SuicideBurnTiming? burn, double computedUt, double nowUt)
    {
        if (burn is not { } b || b.Late || b.Insufficient || nowUt <= computedUt)
            return burn;
        return b with { SecondsUntilStart = System.Math.Max(0.0, b.SecondsUntilStart - (nowUt - computedUt)) };
    }

    private LandingAidsState _landingAids = LandingAidsState.None;
    private long _landingAidsStamp;
    private int _landingAidsPlanHash;
    private double _landingAidsUt = double.NaN;
    private bool _landingAidsHavePlan;

    /// <summary>
    /// Plan 386: the predicted landings of the vessel's present path and of the path after each manoeuvre node, on bodies without an atmosphere only (a body with air hides them),
    /// and the suicide burn for the present path. Cached; recomputed at most every <see cref="LandingAidsMinRealSeconds"/> of real time and at once when the plan changes.
    /// Nothing for a vessel on the ground.
    /// </summary>
    public LandingAidsState LandingAids
    {
        get
        {
            // Plan 435: a handle held down changes the plan every frame; the prediction (a terrain walk of every path) waits for the release.
            if (ManoeuvreDragActive && _landingAidsStamp != 0)
                return _landingAids;
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var plan = ManoeuvrePlan;
            var planHash = plan is { Count: > 0 } ? OrbitLines.ComputePlanHash(plan) : 0;
            var elapsed = (now - _landingAidsStamp) / (double)System.Diagnostics.Stopwatch.Frequency;
            var planChanged = planHash != _landingAidsPlanHash || (plan is { Count: > 0 }) != _landingAidsHavePlan;
            if (_landingAidsStamp != 0 && !planChanged && (elapsed < LandingAidsMinRealSeconds || UniversalTime == _landingAidsUt))
                return _landingAids;
            // Plan 1574: the same orbit, plan and body as at the last look, with no landing on this path: nothing there to move (a coasting vessel on the star's orbit with a transfer node cost
            // 220 ms a look, twice a second). It is looked at again when the orbit changes or a hundredth of its period has passed.
            if (_landingAidsStamp != 0 && !planChanged && LandingAidsStillHold())
            {
                _landingAidsStamp = now;
                return _landingAids;
            }
            _landingAidsStamp = now;
            _landingAidsPlanHash = planHash;
            _landingAidsHavePlan = plan is { Count: > 0 };
            _landingAidsUt = UniversalTime;
            _landingAids = ComputeLandingAids();
            return _landingAids;
        }
    }

    /// <summary>Plan 436: Auto takes the surface frame when the path comes down on this body within this many seconds, whatever the altitude rule says.</summary>
    public const double LandingViewEnterSeconds = 240.0;

    /// <summary>Plan 436: and keeps it until the landing is further off than this (hysteresis, so the frame does not flicker).</summary>
    public const double LandingViewLeaveSeconds = 360.0;

    private bool _landingViewLatched;

    /// <summary>
    /// Plan 436 (owner rule): true while the vessel is on a landing trajectory (the plan 386 prediction of its present path meets this airless body)
    /// and low enough (reads the last <see cref="LandingAids"/> the HUD computed, never computing one itself, so it cannot freeze a stale prediction in the throttled cache): under the surface-frame ceiling or within <see cref="LandingViewEnterSeconds"/> of impact. Latched with <see cref="LandingViewLeaveSeconds"/>.
    /// </summary>
    private bool AutoLandingView()
    {
        if (IsLanded || IsCrashed || !TryGetPrimaryRelativeState(out var state, out var body)
            || _landingAids.Current is not { InPatch: false } spot || spot.BodyId != body.Id)
        {
            _landingViewLatched = false;
            return false;
        }
        var seconds = spot.UniversalTime - UniversalTime;
        var altitude = body.EquatorialRadius is double radius ? state.Position.Magnitude - radius : double.MaxValue;
        var ceiling = SpaceBoundary.SurfaceFrameCeilingMetres(body);
        _landingViewLatched = _landingViewLatched
            ? seconds <= LandingViewLeaveSeconds || altitude <= ceiling
            : seconds <= LandingViewEnterSeconds || altitude <= ceiling;
        return _landingViewLatched;
    }

    private bool _landingAidsOrbitKnown;
    private int _landingAidsBodyId;
    private OrbitalElements _landingAidsElements;

    /// <summary>Plan 1574: seconds of game time (a hundredth of the orbit's period, within these limits) a landing-aids result with no landing in it is kept for an unchanged orbit.</summary>
    private double LandingAidsHoldSeconds(BodyRecord body, OrbitalElements elements)
    {
        var period = elements.SemiMajorAxis > 0 && elements.Eccentricity < 1.0 ? TwoBody.Period(body.Mu, elements.SemiMajorAxis) : 1000.0;
        // Plan 1578: while a head plays rails warp the game runs 1000s of times faster, so the same hold came round every few real seconds, and each look on a star orbit costs
        // 150 to 500 ms (the patched path walk): a frame that long every 3.6 s at 10,000x. The path it looks along is a whole revolution ahead, so a look that found no landing
        // stays true while the vessel moves a twentieth of a revolution (a cap of 10^6 s).
        if (_railsFrameDriven)
            return double.IsFinite(period) ? System.Math.Clamp(RailsLandingAidsHoldFraction * period, 30.0, RailsLandingAidsHoldMaxSeconds) : 30.0;
        return double.IsFinite(period) ? System.Math.Clamp(0.01 * period, 30.0, 36000.0) : 30.0;
    }

    /// <summary>Plan 1578: on rails warp a no-landing look is kept for this fraction of the orbit's period (and at most <see cref="RailsLandingAidsHoldMaxSeconds"/>).</summary>
    public const double RailsLandingAidsHoldFraction = 0.05;

    /// <summary>Plan 1578: the longest game time a no-landing look is kept on rails warp.</summary>
    public const double RailsLandingAidsHoldMaxSeconds = 1.0e6;

    /// <summary>
    /// Plan 1574: true when the last landing aids are still what a new look would give: no landing on the present path (so no burn cue whose thrust and mass could change without the
    /// orbit changing), the vessel about the same body on the same conic, and less than <see cref="LandingAidsHoldSeconds"/> of game time since it was made.
    /// </summary>
    private bool LandingAidsStillHold()
    {
        if (!_landingAidsOrbitKnown || _landingAids.Current is { InPatch: false } || IsLanded || IsCrashed || IsSplashed || World.Vessels.Count <= PrimaryVesselIndex
            || !TryGetPrimaryRelativeState(out var state, out var body) || body.Id != _landingAidsBodyId || body.Mu <= 0
            || state.Velocity.SqrMagnitude <= 0 || state.Position.SqrMagnitude <= 0)
            return false;
        OrbitalElements elements;
        try
        {
            elements = TwoBody.ElementsFromState(body.Mu, state, UniversalTime, body.Id);
        }
        catch (ArgumentException)
        {
            return false;
        }
        var age = UniversalTime - _landingAidsUt;
        return age >= 0.0 && age < LandingAidsHoldSeconds(body, elements) && ChainedStateCache.SameOrbit(_landingAidsElements, elements);
    }

    /// <summary>Plan 1574: how many times the landing aids were worked out (not served from the kept result); the harness and the tests read it.</summary>
    public int LandingAidsComputes { get; private set; }

    private LandingAidsState ComputeLandingAids()
    {
        LandingAidsComputes++;
        _landingAidsOrbitKnown = false;
        if (IsLanded || IsCrashed || IsSplashed || World.Vessels.Count <= PrimaryVesselIndex || !TryGetPrimaryRelativeState(out var state, out var body))
            return LandingAidsState.None;
        if (state.Velocity.SqrMagnitude <= 0 || state.Position.SqrMagnitude <= 0 || body.Mu <= 0)
            return LandingAidsState.None;

        var ut = UniversalTime;
        OrbitalElements elements;
        try
        {
            elements = TwoBody.ElementsFromState(body.Mu, state, ut, body.Id);
        }
        catch (ArgumentException)
        {
            return LandingAidsState.None;
        }
        _landingAidsOrbitKnown = true;
        _landingAidsBodyId = body.Id;
        _landingAidsElements = elements;
        var live = new RailsVessel(body.Id, elements, ut);
        var bodies = World.Bodies;

        LandingSpot? current = null;
        var lapLanding = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        // Plan 2169: a craft falling through the air of a body with an atmosphere on a path that meets the ground comes down on that body, and a body with air shows no landing aids
        // (AirlessOnly below drops the spot): the 256-sample walk of the path (570 KiB and 2 to 17 ms a look, every third of a second under a chute) found a spot that was dropped.
        if (!FallingThroughAirOntoItsBody(body, state, elements))
        {
            try
            {
                current = LandingPrediction.Predict(live, bodies, World.BodyPositions, World.BodyVelocities, ElevationSampler, ut);
            }
            catch (ArgumentException)
            {
            }
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("landing.predict", ref lapLanding);
        current = AirlessOnly(current);

        var nodes = new List<LandingSpot?>();
        var plan = ManoeuvrePlan;
        if (plan is { Count: > 0 })
        {
            IReadOnlyList<RailsVessel>? chain = null;
            try
            {
                chain = _chainCache.States(plan, live, bodies, World.BodyPositions, World.BodyVelocities, PinnedBurnPlannedState); // plan 710: as planned while the first node is burned; plan 1574: kept
            }
            catch (ArgumentException)
            {
            }
            for (var i = 0; i < plan.Count; i++)
            {
                LandingSpot? spot = null;
                if (chain is not null && i + 1 < chain.Count)
                {
                    var after = chain[i + 1];
                    var end = i + 1 < plan.Count ? plan.Nodes[i + 1].UniversalTime : double.PositiveInfinity;
                    try
                    {
                        spot = AirlessOnly(LandingPrediction.Predict(after, bodies, World.BodyPositions, World.BodyVelocities, ElevationSampler, after.UniversalTime, end));
                    }
                    catch (ArgumentException)
                    {
                    }
                }
                nodes.Add(spot);
            }
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("landing.nodes", ref lapLanding);
        SuicideBurnTiming? burn = null;
        if (current is { InPatch: false } spotNow && spotNow.BodyId == body.Id && PrimaryInventory is { } inventory && inventory.TotalMassKg > 0 && !AreEnginesStarved)
        {
            var thrust = ThrustAtRadiusNewtons(body.Id, state.Position.Magnitude);
            if (thrust > 0)
            {
                // Plan 980: the burn runs through the stage sequence (the delta-v readout's rows: mass at ignition, flow and exhaust velocity of each stage, the separated mass already off the next one);
                // the first stage keeps the thrust here and now. Without rows it is the present stage at the present mass.
                var segments = BurnSegmentsFromAnalysis(_flightAnalysisCache, thrust, inventory.TotalMassKg);
                var margins = new LandingPrediction.LandingMargins(_landingStopMarginMetres, _landingReactionSeconds, ActiveSpoolUpRate()); // plan 1551
                burn = segments.Count > 0
                    ? LandingPrediction.SuicideBurn(body, elements, ut, spotNow, segments, margins)
                    : LandingPrediction.SuicideBurn(body, elements, ut, spotNow, thrust, inventory.TotalMassKg, margins);
            }
        }
        return new LandingAidsState(current, nodes, burn, ut);
    }

    /// <summary>
    /// Plan 980: the stages still to fly as burn segments, from the flight analysis rows in firing order (a row with delta-v, flow and exhaust velocity): its mass at ignition, its thrust (flow times exhaust
    /// velocity) and how long it burns. The first segment uses <paramref name="thrustNow"/> and <paramref name="massNow"/> (what is true at this radius and this instant). Empty without usable rows.
    /// </summary>
    public static List<LandingPrediction.BurnSegment> BurnSegmentsFromAnalysis(Periapsis.Sim.Craft.FlightStageAnalysis.FlightAnalysisResult analysis, double thrustNow, double massNow)
    {
        var segments = new List<LandingPrediction.BurnSegment>();
        if (analysis.Rows is null)
            return segments;
        foreach (var row in analysis.Rows)
        {
            if (row.DeltaVMetresPerSecond <= 0 || row.MassFlowKgPerSec <= 0 || row.ExhaustVelocityMetresPerSecond <= 0 || row.MassAtIgnitionKg <= 0 || row.BurnTimeSeconds <= 0)
                continue;
            var thrust = segments.Count == 0 ? thrustNow : row.MassFlowKgPerSec * row.ExhaustVelocityMetresPerSecond;
            var mass = segments.Count == 0 ? massNow : row.MassAtIgnitionKg;
            segments.Add(new LandingPrediction.BurnSegment(row.BurnTimeSeconds, mass, thrust, row.MassFlowKgPerSec));
        }
        return segments;
    }

    /// <summary>
    /// Plan 2169: true when the craft is inside the air of <paramref name="body"/> (under its atmosphere's top), moving down, on a conic whose periapsis is under the body's radius: the
    /// first thing the path meets is the ground of this body (the other bodies' spheres are far outside the air), a spot <see cref="AirlessOnly"/> drops.
    /// </summary>
    public static bool FallingThroughAirOntoItsBody(BodyRecord body, StateVector state, OrbitalElements elements)
    {
        if (!LandingPrediction.HasAtmosphere(body) || body.EquatorialRadius is not double radius || body.AtmosphereTopAltitude is not double top)
            return false;
        var r = state.Position.Magnitude;
        if (r >= radius + top || Vec3.Dot(state.Position, state.Velocity) >= 0.0)
            return false;
        var periapsis = TwoBody.PeriapsisRadius(elements.SemiMajorAxis, elements.Eccentricity);
        return double.IsFinite(periapsis) && periapsis < radius * (1.0 - 1e-6);
    }

    /// <summary>The spot when its body has no atmosphere (a body with air shows no landing aids), else null.</summary>
    private LandingSpot? AirlessOnly(LandingSpot? spot)
    {
        if (spot is not { } s)
            return null;
        foreach (var candidate in World.Bodies)
        {
            if (candidate.Id == s.BodyId)
                return LandingPrediction.HasAtmosphere(candidate) ? null : spot;
        }
        return null;
    }

    /// <summary>
    /// Plan 386: where a landing spot is now, in the inertial frame centred on its body (the ground point turns with the body, so it sits where the surface point is at the current
    /// time, which is where the map's globe has it).
    /// </summary>
    public Vec3 LandingSpotInertialRelative(LandingSpot spot)
    {
        foreach (var body in World.Bodies)
        {
            if (body.Id == spot.BodyId)
                return Periapsis.Sim.Frames.BodyFixedFrame.ToInertial(spot.BodyFixed, body.RotationAngleAt(UniversalTime));
        }
        return spot.BodyFixed;
    }
}
