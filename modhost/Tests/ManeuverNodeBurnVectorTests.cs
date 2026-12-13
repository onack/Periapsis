// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Periapsis.Sim.World;
using UnityEngine;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1909: a node's burn vector is the world burn its components were made from. MechJeb places a node with
/// <c>DeltaVToManeuverNodeCoordinates</c> (world dV to radial, normal, prograde); the stand-in's <c>ManeuverNode.GetBurnVector</c> must map those
/// components back to the same world vector, or the executor steers along the wrong axes and the remaining burn grows.
/// </summary>
[Collection("NativeWorld")]
public sealed class ManeuverNodeBurnVectorTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" };

    private const double Radius = 600000;
    private const double Mu = 3.5316e12;
    private const double Ut = 1000;

    private readonly ITestOutputHelper _out;

    public ManeuverNodeBurnVectorTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>An inclined elliptical orbit at <paramref name="ut"/>, off every axis, so each node component has a part in the world frame.</summary>
    private static Orbit InclinedOrbit(double ut)
    {
        Orbit.PeriapsisInertialToWorld = null;
        Orbit.PeriapsisWorldToInertial = null;
        var body = new GameObject("Body").AddComponent<CelestialBody>();
        body.PeriapsisSetGravity(Radius, Mu);
        var orbit = new Orbit();
        orbit.UpdateFromStateVectors(new Vector3d(Radius + 650000, 120000, -80000), new Vector3d(-120, 1050, 610), body, ut);
        return orbit;
    }

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void Node_placed_by_mechjeb_reads_back_as_the_same_world_burn()
    {
        var provider = CorpusCopy.Provider(new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" });
        Assert.True(provider.SuppliesModule("MechJebCore"));
        var asms = provider.Loader?.Assemblies ?? new List<Assembly>();
        var ext = asms.Select(a => a.GetTypes().FirstOrDefault(t => t.Name == "OrbitExtensions")).FirstOrDefault(t => t is not null);
        Assert.NotNull(ext);
        var toNode = ext!.GetMethods().FirstOrDefault(m => m.Name == "DeltaVToManeuverNodeCoordinates");
        Assert.NotNull(toNode);
        var vecType = toNode!.GetParameters()[2].ParameterType;
        var ctor = vecType.GetConstructor(new[] { typeof(double), typeof(double), typeof(double) });
        Assert.NotNull(ctor);

        var orbit = InclinedOrbit(Ut);
        // An arbitrary world dV: not aligned with prograde, radial or normal, so all three components are non-zero.
        var world = new Vector3d(100, 300, -500);
        var dv = ctor!.Invoke(new object[] { world.x, world.y, world.z });
        var comps = toNode.Invoke(null, new object[] { orbit, Ut, dv! });
        var (cx, cy, cz) = Xyz(comps);
        _out.WriteLine($"world {world.magnitude:F3} -> components ({cx:F3}, {cy:F3}, {cz:F3})");

        var node = new ManeuverNode { UT = Ut, DeltaV = new Vector3d(cx, cy, cz), patch = orbit };
        var back = node.GetBurnVector(orbit);
        _out.WriteLine($"GetBurnVector ({back.x:F3}, {back.y:F3}, {back.z:F3}); difference {(back - world).magnitude:E3}");

        Assert.True((back - world).magnitude < 0.01, $"GetBurnVector ({back.x:F3}, {back.y:F3}, {back.z:F3}) is not the world dV ({world.x}, {world.y}, {world.z})");
    }

    [Fact]
    public void A_burn_along_the_remaining_vector_brings_it_to_zero()
    {
        // A 100 m/s prograde node at UT, burnt at 5 m/s^2 over 20 s centred on the node (the executor's lead is half the burn). Each step thrusts along
        // the remaining burn as the executor does, and the orbit is updated to the new state.
        // A circular orbit at 80 km, inclined 30 degrees, so the burn is off the equator and the remaining burn is not in a single axis.
        Orbit.PeriapsisInertialToWorld = null;
        Orbit.PeriapsisWorldToInertial = null;
        var body = new GameObject("Body").AddComponent<CelestialBody>();
        body.PeriapsisSetGravity(Radius, Mu);
        const double r = Radius + 80000;
        var vc = Math.Sqrt(Mu / r);
        var orbit = new Orbit();
        orbit.UpdateFromStateVectors(new Vector3d(r, 0, 0), new Vector3d(0, vc * Math.Cos(Math.PI / 6), vc * Math.Sin(Math.PI / 6)), body, 0);
        var node = new ManeuverNode { UT = 0, DeltaV = new Vector3d(0, 0, 100), patch = orbit };
        var first = node.GetBurnVector(orbit);
        Assert.True(Math.Abs(first.magnitude - 100) < 1e-3, $"planned {first.magnitude}");

        // The executor's cut: it thrusts along the remaining burn until that is under 0.1 m/s, and lights half a burn before the node.
        const double accel = 5.0;
        const double dt = 0.1;
        var t = -10.0;
        var steps = 0;
        var largest = 0.0;
        var left = first;
        while (steps < 4000)
        {
            left = node.GetBurnVector(orbit);
            largest = Math.Max(largest, left.magnitude);
            if (left.magnitude < 0.1)
                break;
            var dir = left.normalized;
            if (steps % 100 == 0)
                _out.WriteLine($"t {t:F1} remaining {left.magnitude:F3} along prograde {Vector3d.Dot(dir, orbit.Prograde(0)):F4} ap {orbit.ApA:F0} pe {orbit.PeA:F0}");
            var pos = orbit.getRelativePositionAtUT(t + dt);
            var vel = orbit.getOrbitalVelocityAtUT(t + dt) + dir * (accel * dt);
            orbit.UpdateFromStateVectors(pos, vel, orbit.referenceBody, t + dt);
            t += dt;
            steps++;
        }

        _out.WriteLine($"steps {steps}, end time {t:F1}, remaining at the cut {left.magnitude:F4}, largest remaining {largest:F3}, ap {orbit.ApA:F0} pe {orbit.PeA:F0}");
        Assert.True(left.magnitude < 0.1, $"no cut: remaining {left.magnitude:F3} m/s after {steps} steps (the largest was {largest:F3})");
        Assert.True(largest < 100.5, $"the remaining burn grew to {largest:F3} m/s");
    }

    private static (double, double, double) Xyz(object? v)
    {
        if (v is null)
            return (0, 0, 0);
        var t = v.GetType();
        return (Convert.ToDouble(t.GetField("x")?.GetValue(v) ?? 0.0, CultureInfo.InvariantCulture),
            Convert.ToDouble(t.GetField("y")?.GetValue(v) ?? 0.0, CultureInfo.InvariantCulture),
            Convert.ToDouble(t.GetField("z")?.GetValue(v) ?? 0.0, CultureInfo.InvariantCulture));
    }
}
