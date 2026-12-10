// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Orbit;

/// <summary>
/// Plan 386: where a path comes down on a surface, and when a full-thrust burn has to start to stop above it. A point on the ground fixed to the body: the path is
/// followed in the body's inertial frame and the ground under it turns with the body, so the spot is found at the moment of impact (body rotation during the fall),
/// against the terrain height of that spot (an iteration of the impact against the elevation sampler: the descent is walked in steps, the crossing of the ground under
/// the path is bracketed and bisected).
/// </summary>
public readonly record struct LandingSpot(
    int BodyId,
    double UniversalTime,
    Vec3 BodyFixed,
    double ContactRadius,
    double ImpactSpeed,
    bool InPatch);

/// <summary>When a suicide burn must start (plan 386). <see cref="SecondsUntilStart"/> is 0 when it is already late.</summary>
public readonly record struct SuicideBurnTiming(double SecondsUntilStart, bool Late, bool Insufficient, double ImpactSpeed, double Deceleration);

/// <summary>The landing predictions of one path, from <see cref="LandingPrediction"/>.</summary>
public static class LandingPrediction
{
    /// <summary>Height over the contact radius at which a suicide burn is meant to have stopped the craft (m) when no <see cref="LandingMargins"/> is given.</summary>
    public const double StopMarginMetres = 5.0;

    [ThreadStatic]
    private static long _walkStates;

    /// <summary>How many states the ground walks of <see cref="FindImpact"/> have evaluated on this thread: a count of work for tests (a skipped walk adds none).</summary>
    public static long WalkStatesOnThisThread => _walkStates;

    /// <summary>
    /// Plan 1551: what the suicide-burn cue leaves for what the model does not know. <see cref="StopMarginMetres"/>: the height over the ground at which the burn is to have stopped the craft.
    /// <see cref="ReactionSeconds"/>: how long after the cue the thrust is taken to begin (the player's reaction; the cue is that much earlier). <see cref="SpoolRatePerSecond"/>:
    /// the rate (1/s) of the first-order lag of the engines' output after the throttle goes up (null: instant), as <c>EngineSpool</c> flies it.
    /// </summary>
    public readonly record struct LandingMargins(double StopMarginMetres, double ReactionSeconds, double? SpoolRatePerSecond)
    {
        /// <summary>The bare model (the margin of plan 386, no reaction, no spool): what the pure search flies when it is not given a margin.</summary>
        public static LandingMargins Bare => new(LandingPrediction.StopMarginMetres, 0.0, null);
    }

    /// <summary>True when <paramref name="body"/> has an atmosphere: the landing aids are hidden there (a descent through air is not a ballistic fall onto the ground).</summary>
    public static bool HasAtmosphere(BodyRecord body) => body.AtmosphereTopAltitude is > 0;

    /// <summary>Samples of the walk that finds where the path leaves its sphere of influence (a narrow sphere of influence needs a fine walk to be caught).</summary>
    private const int PathSamples = 256;

    /// <summary>Steps never to exceed in one search (a guard, not a limit anything reaches).</summary>
    private const int MaxSteps = 60000;

    /// <summary>
    /// Where <paramref name="vessel"/>'s path meets a surface between <paramref name="startUt"/> and <paramref name="endUt"/>, or null: about the body it is in, then (when
    /// that sphere of influence is left for another on the way) about that body too. A body's surface is only looked for on the path about it.
    /// </summary>
    public static LandingSpot? Predict(
        RailsVessel vessel,
        IReadOnlyList<BodyRecord> bodies,
        IReadOnlyDictionary<int, Vec3> positionsNow,
        IReadOnlyDictionary<int, Vec3>? velocitiesNow,
        BodyElevationSampler? sampler,
        double startUt,
        double endUt = double.PositiveInfinity)
    {
        Guard.ThrowIfNull(vessel);
        Guard.ThrowIfNull(bodies);
        var current = Find(bodies, vessel.DominantBodyId);
        if (current is null)
            return null;
        var lapP = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        var path = ForwardOrbitPath.Sample(vessel, bodies, positionsNow, velocitiesNow, startUt, PathSamples, 0.0, revolutions: 1); // plan 1587: the aids look at the path ahead of the first turn only (their cost on a star orbit is plan 1574's)
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("lp.sample", ref lapP);
        if (path.Current.Count < 2)
            return null;
        var firstEnd = System.Math.Min(endUt, path.Current[path.Current.Count - 1].Ut);
        if (FindImpact(current.Value, vessel.Elements, startUt, firstEnd, sampler) is { } onCurrent)
            return onCurrent;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("lp.impact-current", ref lapP);

        // Each patch after the first body (plan 384's chain: the encounter, then what follows it), from its entry to where it leaves again, or round once when it is captured.
        foreach (var patch in path.Patches)
        {
            if (Find(bodies, patch.BodyId) is not { } patchBody || patch.EntryUt >= endUt)
                continue;
            double to;
            if (patch.ExitUt is { } exit)
                to = exit;
            else
            {
                try
                {
                    to = patch.EntryUt + (patch.Elements.SemiMajorAxis > 0 && patch.Elements.Eccentricity < 1.0
                        ? TwoBody.Period(patchBody.Mu, patch.Elements.SemiMajorAxis)
                        : 2.0 * patchBody.SphereOfInfluenceRadius / System.Math.Max(TwoBody.StateFromElements(patchBody.Mu, patch.Elements, patch.EntryUt).Velocity.Magnitude, 1.0));
                }
                catch (ArgumentOutOfRangeException)
                {
                    continue;
                }
            }
            if (FindImpact(patchBody, patch.Elements, patch.EntryUt, System.Math.Min(endUt, to), sampler) is { } onPatch)
                return onPatch with { InPatch = true };
        }
        return null;
    }

    /// <summary>
    /// The first time in [<paramref name="fromUt"/>, <paramref name="toUt"/>] the Kepler path <paramref name="elements"/> about <paramref name="body"/> is at or under the
    /// ground below it, or null. A path that starts under the ground has no landing.
    /// </summary>
    public static LandingSpot? FindImpact(BodyRecord body, OrbitalElements elements, double fromUt, double toUt, BodyElevationSampler? sampler)
    {
        if (body.EquatorialRadius is not double radius || radius <= 0 || body.Mu <= 0 || !(toUt > fromUt))
            return null;
        // Above this the ground cannot be (the highest terrain of any body is well under it): no terrain lookup until the path is inside.
        var high = radius + System.Math.Max(12000.0, 0.04 * radius);
        // Plan 1567: a conic whose periapsis is over that height never gets under the ground, whatever the time: no walk (it took 300 s steps over a whole star orbit, 39000 states, about 20 ms).
        var periapsis = TwoBody.PeriapsisRadius(elements.SemiMajorAxis, elements.Eccentricity);
        if (double.IsFinite(periapsis) && elements.Eccentricity >= 0.0 && periapsis > high * (1.0 + 1e-9))
            return null;
        var span = toUt - fromUt;

        var t = fromUt;
        var previous = double.NaN;
        for (var step = 0; step < MaxSteps && t <= toUt + 1e-9; step++)
        {
            if (!TryState(body, elements, t, sampler, high, out var r, out var ground, out var speed))
                return null;
            if (r <= ground)
            {
                if (double.IsNaN(previous))
                    return null;
                return Bisect(body, elements, previous, t, sampler, high);
            }
            previous = t;
            var height = r - ground;
            double dt;
            if (r > high)
                dt = System.Math.Clamp((r - high) / (speed + 1.0) * 0.5, 0.5, System.Math.Max(0.5, System.Math.Min(300.0, span / 20.0)));
            else
                dt = System.Math.Clamp(height / (speed * 3.0 + 1e-3), 0.02, 0.5);
            if (t >= toUt)
                break;
            t = System.Math.Min(t + dt, toUt);
        }
        return null;
    }

    private static LandingSpot? Bisect(BodyRecord body, OrbitalElements elements, double above, double below, BodyElevationSampler? sampler, double high)
    {
        for (var i = 0; i < 48; i++)
        {
            var mid = 0.5 * (above + below);
            if (!TryState(body, elements, mid, sampler, high, out var r, out var ground, out _))
                return null;
            if (r > ground)
                above = mid;
            else
                below = mid;
        }
        var ut = below;
        var state = TwoBody.StateFromElements(body.Mu, elements, ut);
        var bodyFixed = BodyFixedFrame.FromInertial(state.Position, body.RotationAngleAt(ut));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
        var contact = SurfaceQuery.ContactRadius(body, sampler, lat, lon);
        var onSurface = bodyFixed.Normalized * contact;
        var relative = state.Velocity - BodyFixedFrame.SurfaceVelocity(state.Position, body.RotationPeriod);
        return new LandingSpot(body.Id, ut, onSurface, contact, relative.Magnitude, InPatch: false);
    }

    private static bool TryState(BodyRecord body, OrbitalElements elements, double ut, BodyElevationSampler? sampler, double high,
        out double radius, out double ground, out double speed)
    {
        radius = ground = speed = 0;
        _walkStates++;
        StateVector state;
        try
        {
            state = TwoBody.StateFromElements(body.Mu, elements, ut);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
        radius = state.Position.Magnitude;
        speed = state.Velocity.Magnitude;
        if (!double.IsFinite(radius) || radius <= 0)
            return false;
        if (radius > high)
        {
            ground = high;
            return true;
        }
        var bodyFixed = BodyFixedFrame.FromInertial(state.Position, body.RotationAngleAt(ut));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
        ground = SurfaceQuery.ContactRadius(body, sampler, lat, lon);
        return true;
    }

    /// <summary>Longest burn the suicide-burn search flies (s); a craft that needs more than this to stop is reported as too late.</summary>
    private const double MaxBurnSeconds = 1500.0;

    /// <summary>Step of the burn the suicide-burn search flies (s).</summary>
    private const double BurnStepSeconds = 0.05;

    /// <summary>
    /// The time until a full-thrust retrograde burn has to start so the craft is stopped <see cref="StopMarginMetres"/> over the ground at <paramref name="spot"/>, walking the
    /// Kepler path <paramref name="elements"/> from <paramref name="nowUt"/> to the landing. A burn is flown from a start time: full thrust <c>thrust / mass</c> against the
    /// velocity relative to the turning ground, the body's gravity at the place it has got to; it ends when the speed over the ground is under 1 m/s. The latest start whose burn
    /// ends at least the margin over the landing spot is bisected out, so a shallow arc and a straight drop are treated the same. The mass is the present one (a burn only gets
    /// lighter, so the figure is on the safe side). Null when there is no thrust or mass.
    /// </summary>
    public static SuicideBurnTiming? SuicideBurn(BodyRecord body, OrbitalElements elements, double nowUt, LandingSpot spot, double thrustNewtons, double massKg, LandingMargins? margins = null)
    {
        if (thrustNewtons <= 0 || massKg <= 0)
            return null;
        // One stage that burns for ever at its present mass (a burn only gets lighter, so the figure is on the safe side).
        return SuicideBurn(body, elements, nowUt, spot, new[] { new BurnSegment(double.PositiveInfinity, massKg, thrustNewtons, 0.0) }, margins);
    }

    /// <summary>One stage of the burn to fly (plan 980): how long it burns, the craft's mass when it lights, its thrust and mass flow. The next segment's mass already has the separated stage taken off.</summary>
    public readonly record struct BurnSegment(double Seconds, double MassKg, double ThrustNewtons, double MassFlowKgPerSecond);

    /// <summary>
    /// Plan 980: <see cref="SuicideBurn(BodyRecord, OrbitalElements, double, LandingSpot, double, double)"/> flown through the stage sequence: each segment's thrust against its mass as it burns
    /// (the mass falling by the flow), then the next stage's, so a craft whose present stage cannot stop it alone starts the burn early enough for the whole sequence to. After the last segment
    /// there is no thrust. Insufficient only when no stage can out-push the gravity at the spot. Null for no segments.
    /// </summary>
    public static SuicideBurnTiming? SuicideBurn(BodyRecord body, OrbitalElements elements, double nowUt, LandingSpot spot, IReadOnlyList<BurnSegment> segments, LandingMargins? margins = null)
    {
        if (segments.Count == 0 || body.Mu <= 0 || spot.UniversalTime <= nowUt)
            return null;
        var m = margins ?? LandingMargins.Bare;
        var reaction = double.IsFinite(m.ReactionSeconds) ? System.Math.Max(0.0, m.ReactionSeconds) : 0.0;
        var spoolRate = m.SpoolRatePerSecond is { } sr && double.IsFinite(sr) && sr > 0 ? sr : (double?)null;
        var first = segments[0];
        if (first.ThrustNewtons <= 0 || first.MassKg <= 0)
            return null;
        var acceleration = first.ThrustNewtons / first.MassKg;
        var best = 0.0;
        foreach (var segment in segments)
            if (segment.MassKg > 0)
                best = System.Math.Max(best, segment.ThrustNewtons / segment.MassKg);

        // The gravity at the landing spot against the thrust: a craft that cannot out-push it cannot stop.
        var surfaceGravity = body.Mu / (spot.ContactRadius * spot.ContactRadius);
        if (best <= surfaceGravity)
            return new SuicideBurnTiming(0.0, Late: true, Insufficient: true, spot.ImpactSpeed, best - surfaceGravity);

        // Seconds since the cue: nothing for the reaction time, then the stages' thrust, rising along the engines' spool lag.
        double AccelerationAt(double sinceCue)
        {
            var burnSeconds = sinceCue - reaction;
            if (burnSeconds < 0.0)
                return 0.0;
            var ramp = spoolRate is { } rate ? 1.0 - System.Math.Exp(-rate * burnSeconds) : 1.0;
            return ramp * StageAcceleration(burnSeconds);
        }

        double StageAcceleration(double burnSeconds)
        {
            var start = 0.0;
            foreach (var segment in segments)
            {
                var end = start + segment.Seconds;
                if (burnSeconds < end)
                {
                    var mass = System.Math.Max(1e-3, segment.MassKg - segment.MassFlowKgPerSecond * (burnSeconds - start));
                    return segment.ThrustNewtons / mass;
                }
                start = end;
            }
            return 0.0;
        }

        // Margin left over the ground by a burn started at each time (decreasing as the start gets later).
        double Margin(double startUt) => BurnEndHeight(body, elements, startUt, spot, AccelerationAt) - spot.ContactRadius;
        var needed = double.IsFinite(m.StopMarginMetres) ? System.Math.Max(0.0, m.StopMarginMetres) : StopMarginMetres;
        var above = nowUt;
        // Plan 1423: a craft that is still climbing has no burn to start yet; the burn belongs to the descent after the top of the path (the spot is on that branch). Braking
        // against an upward velocity now would only push it down, so "late" there is no verdict: the search starts at the top, and nothing is shown if even that is late.
        var climbing = RadialSpeed(body, elements, nowUt) > 0.0;
        if (climbing)
        {
            above = TopOfClimb(body, elements, nowUt, spot.UniversalTime);
            if (Margin(above) < needed)
                return null;
        }
        else if (Margin(nowUt) < needed)
            return new SuicideBurnTiming(0.0, Late: true, Insufficient: false, spot.ImpactSpeed, acceleration);
        var below = spot.UniversalTime;
        if (Margin(below) >= needed)
            return new SuicideBurnTiming(System.Math.Max(0.0, below - nowUt), Late: false, Insufficient: false, spot.ImpactSpeed, acceleration);
        for (var k = 0; k < 40 && below - above > 0.01; k++)
        {
            var mid = 0.5 * (above + below);
            if (Margin(mid) >= needed)
                above = mid;
            else
                below = mid;
        }
        return new SuicideBurnTiming(System.Math.Max(0.0, above - nowUt), Late: false, Insufficient: false, spot.ImpactSpeed, acceleration);
    }

    /// <summary>The speed along the radius at <paramref name="ut"/> (positive going up); 0 when the state cannot be made.</summary>
    private static double RadialSpeed(BodyRecord body, OrbitalElements elements, double ut)
    {
        try
        {
            var s = TwoBody.StateFromElements(body.Mu, elements, ut);
            var r = s.Position.Magnitude;
            return r > 0 ? Vec3.Dot(s.Position, s.Velocity) / r : 0.0;
        }
        catch (ArgumentOutOfRangeException)
        {
            return 0.0;
        }
    }

    /// <summary>When the radial speed first turns from up to down between <paramref name="fromUt"/> and <paramref name="toUt"/> (the landing time when it does not).</summary>
    private static double TopOfClimb(BodyRecord body, OrbitalElements elements, double fromUt, double toUt)
    {
        const int Samples = 512;
        var previous = fromUt;
        for (var i = 1; i <= Samples; i++)
        {
            var t = fromUt + (toUt - fromUt) * i / Samples;
            if (RadialSpeed(body, elements, t) <= 0.0)
            {
                var lo = previous;
                var hi = t;
                for (var k = 0; k < 40 && hi - lo > 0.01; k++)
                {
                    var mid = 0.5 * (lo + hi);
                    if (RadialSpeed(body, elements, mid) > 0.0)
                        lo = mid;
                    else
                        hi = mid;
                }
                return hi;
            }
            previous = t;
        }
        return toUt;
    }

    /// <summary>The radius the craft is at when a burn started at <paramref name="startUt"/> has stopped it over the ground (or the lowest it reached, when it met the ground first).</summary>
    private static double BurnEndHeight(BodyRecord body, OrbitalElements elements, double startUt, LandingSpot spot, Func<double, double> accelerationAt)
    {
        StateVector start;
        try
        {
            start = TwoBody.StateFromElements(body.Mu, elements, startUt);
        }
        catch (ArgumentOutOfRangeException)
        {
            return 0.0;
        }
        var position = start.Position;
        var velocity = start.Velocity;
        var lowest = position.Magnitude;
        const double dt = BurnStepSeconds;
        for (var i = 0; i < (int)(MaxBurnSeconds / dt); i++)
        {
            var r = position.Magnitude;
            lowest = System.Math.Min(lowest, r);
            if (r <= spot.ContactRadius)
                return lowest;
            var relative = velocity - BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
            var speed = relative.Magnitude;
            if (speed < 1.0)
                return r;
            var gravity = position * (-body.Mu / (r * r * r));
            var brake = relative * (-accelerationAt(i * dt) / speed);
            // Semi-implicit Euler: the velocity first, the position with the new velocity.
            velocity += (gravity + brake) * dt;
            position += velocity * dt;
        }
        return lowest;
    }

    private static BodyRecord? Find(IReadOnlyList<BodyRecord> bodies, int id)
    {
        for (var i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].Id == id)
                return bodies[i];
        }
        return null;
    }
}
