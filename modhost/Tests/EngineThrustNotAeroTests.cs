// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.ModHost.Native.Engine;
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2365 (slice A1): the force a mod's engine module puts on a part while its <c>FixedUpdate</c> runs is the engine's thrust, which our thruster group
/// already flies, so it is kept out of the vessel's aerodynamic load. A force put on the part outside that scope (a plain part module, a drag mod) stays
/// aerodynamic. Before this, the engine solver mod's 50 kN doubled the Jumping Flea's thrust along a line that turned with the craft.
/// </summary>
public sealed class EngineThrustNotAeroTests
{
    [Fact]
    public void Force_put_on_a_part_inside_the_engine_scope_is_not_aerodynamic()
    {
        var part = new Part();
        PeriapsisEngineForceScope.Active = true;
        try
        {
            part.AddForceAtPosition(new Vector3d(0, 0, 50_000), default);
        }
        finally
        {
            PeriapsisEngineForceScope.Active = false;
        }
        part.AddForce(new Vector3d(0, 0, 1_000));

        var (aero, _) = part.PeriapsisTakeForces();

        Assert.True(Math.Abs(aero.z - 1_000) < 1e-9, $"aero z {aero.z}: the engine's 50 kN must not be in the load, the plain 1 kN is");
        Assert.Equal(0.0, part.PeriapsisEngineForce.z, 9);
    }

    [Fact]
    public void Engine_scope_is_off_outside_the_send_that_sets_it()
    {
        var part = new Part();

        part.AddForce(new Vector3d(0, 0, 2_000));

        var (aero, _) = part.PeriapsisTakeForces();
        Assert.True(Math.Abs(aero.z - 2_000) < 1e-9, $"aero z {aero.z}");
        Assert.False(PeriapsisEngineForceScope.Active);
    }
}
