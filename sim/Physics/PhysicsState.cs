// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Physics;

/// <summary>
/// Numerically integrated vessel state about a dominant attractor (docs/09 §2.4 PHYSICS mode).
/// Position/velocity are relative to the dominant body centre (same convention as rails/SOI).
/// </summary>
public readonly record struct PhysicsState(
    int DominantBodyId,
    Vec3 Position,
    Vec3 Velocity,
    double UniversalTime,
    double Mass = 1.0)
{
    public StateVector RelativeState => new(Position, Velocity);

    /// <summary>Build physics state from on-rails elements at the vessel UT.</summary>
    public static PhysicsState FromRails(RailsVessel vessel, double muDominant, double mass = 1.0)
    {
        Guard.ThrowIfNull(vessel);
        if (mass <= 0)
            throw new ArgumentOutOfRangeException(nameof(mass), "Mass must be positive.");
        var rel = vessel.RelativeState(muDominant);
        return new PhysicsState(
            vessel.DominantBodyId,
            rel.Position,
            rel.Velocity,
            vessel.UniversalTime,
            mass);
    }

    /// <summary>Re-elementise to rails about the current dominant μ (continuous r,v).</summary>
    public RailsVessel ToRails(double muDominant, string? name = null)
    {
        var elements = TwoBody.ElementsFromState(
            muDominant,
            RelativeState,
            epoch: UniversalTime,
            bodyRefId: DominantBodyId);
        return new RailsVessel(DominantBodyId, elements, UniversalTime, name);
    }

    /// <summary>
    /// Plan 2371: <see cref="ToRails"/> for a state that may be radial or nearly so (a piece falling straight down on a body that does not turn, or a
    /// piece at rest there). Conics cannot hold a radial state (no angular momentum, or <c>e</c> within ε of 1), so such a state is written with the
    /// smallest tangential velocity that forms a valid conic (eastward, starting at 1 mm/s and doubling); the position is kept exactly. Any other
    /// state gives what <see cref="ToRails"/> gives. Never throws for a finite state with a non-zero position.
    /// </summary>
    public RailsVessel ToRailsAllowingRadial(double muDominant, string? name = null)
    {
        if (TryRails(muDominant, Velocity, name, out var rails))
            return rails;
        var r = Position;
        var tangent = Vec3.Cross(new Vec3(0, 0, 1), r);
        if (tangent.SqrMagnitude < 1e-12 * r.SqrMagnitude)
            tangent = Vec3.Cross(new Vec3(1, 0, 0), r);
        tangent = tangent.Normalized;
        var nudge = System.Math.Max(1e-3, Velocity.Magnitude * 1e-9);
        for (var k = 0; k < 64; k++, nudge *= 2.0)
        {
            if (TryRails(muDominant, Velocity + tangent * nudge, name, out rails))
                return rails;
        }
        // Unreachable for a finite state: a nudge of orbital speed forms a valid ellipse. Kept for a NaN state.
        return ToRails(muDominant, name);
    }

    private bool TryRails(double mu, Vec3 velocity, string? name, out RailsVessel rails)
    {
        rails = null!;
        if (Vec3.Cross(Position, velocity).SqrMagnitude <= 0)
            return false;
        try
        {
            var elements = TwoBody.ElementsFromState(mu, new StateVector(Position, velocity), epoch: UniversalTime, bodyRefId: DominantBodyId);
            rails = new RailsVessel(DominantBodyId, elements, UniversalTime, name);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
