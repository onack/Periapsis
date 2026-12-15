// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Physics;

/// <summary>
/// Plan 2365 (slice A3): a substep whose result cannot be right is not taken. The first Two-Stage Lander flight under the realism mod set reached 1e31 m/s
/// inside one tick (a mod load scaled by a q ratio of 1e9); a finite runaway is not caught by a NaN check, so the test is the size of the change as well.
/// This is a guard, not a fix: <see cref="VesselAeroSampler"/>'s load bounds keep it from firing in the acceptance runs.
/// </summary>
public static class PhysicsStepGuard
{
    /// <summary>Plan 2365 (<c>[H]</c>): the largest speed change one substep may make. A tick of 1/30 s under 1e4 m/s is 3e5 m/s² of acceleration.</summary>
    public const double MaxStepSpeedChange = 1.0e4;

    /// <summary>
    /// Null when the step from <paramref name="before"/> to <paramref name="after"/> may be taken; otherwise the reason it may not (a non-finite position or
    /// velocity, or a speed change above <see cref="MaxStepSpeedChange"/>).
    /// </summary>
    public static string? Rejection(PhysicsState before, PhysicsState after)
    {
        if (!IsFinite(after.Position) || !IsFinite(after.Velocity) || !double.IsFinite(after.Mass))
            return "non-finite position or velocity";
        var change = (after.Velocity - before.Velocity).Magnitude;
        return change > MaxStepSpeedChange
            ? $"speed change {change:G4} m/s over MaxStepSpeedChange {MaxStepSpeedChange:G4}"
            : null;
    }

    private static bool IsFinite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
}
