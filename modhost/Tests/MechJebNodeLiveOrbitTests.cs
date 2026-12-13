// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Reflection;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using UnityEngine;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1902: the live ascent orbit at a circularisation node, as the run measured it (the apoapsis at 680,024 m, speed 1,565.39 m/s, sma 444,997 m,
/// e 0.52815, node UT 11,946.15). MechJeb's own DeltaVToCircularize on that state should give the vis-viva burn (713.5 m/s), not the 931 m/s its node asked.
/// </summary>
[Collection("NativeWorld")]
public sealed class MechJebNodeLiveOrbitTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" };

    private const double KerbinRadius = 600000;
    private const double KerbinMu = 3.5316e12;
    private const double NodeUt = 11946.15;
    private const double ApoapsisRadius = 680024.0;
    private const double ApoapsisSpeed = 1565.39;

    private readonly ITestOutputHelper _out;

    public MechJebNodeLiveOrbitTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>The live orbit at the node: at its apoapsis on +X at <see cref="NodeUt"/>, speed on +Z (the stand-in's inertial frame).</summary>
    private static Orbit LiveApoapsis()
    {
        Orbit.PeriapsisInertialToWorld = null;
        Orbit.PeriapsisWorldToInertial = null;
        var body = new GameObject("Kerbin").AddComponent<CelestialBody>();
        body.PeriapsisSetGravity(KerbinRadius, KerbinMu);
        var orbit = new Orbit();
        orbit.UpdateFromStateVectors(new Vector3d(ApoapsisRadius, 0, 0), new Vector3d(0, 0, ApoapsisSpeed), body, NodeUt);
        return orbit;
    }

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void MechJeb_circularise_on_the_live_ascent_orbit_is_the_vis_viva_burn()
    {
        var provider = CorpusCopy.Provider(new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" });
        Assert.True(provider.SuppliesModule("MechJebCore")); // loads the mod's DLLs (the loader is lazy)
        var asms = provider.Loader?.Assemblies ?? new List<Assembly>();
        var calc = asms.Select(a => a.GetTypes().FirstOrDefault(t => t.Name == "OrbitalManeuverCalculator")).FirstOrDefault(t => t is not null);
        Assert.NotNull(calc);
        var dvc = calc!.GetMethod("DeltaVToCircularize", new[] { typeof(Orbit), typeof(double) });
        Assert.NotNull(dvc);

        var orbit = LiveApoapsis();
        var circular = Math.Sqrt(KerbinMu / ApoapsisRadius);
        var visViva = circular - ApoapsisSpeed;
        var dv = dvc!.Invoke(null, new object[] { orbit, NodeUt });
        _out.WriteLine("MechJeb DeltaVToCircularize on the live orbit = " + Mag(dv) + "; vis-viva " + visViva.ToString("F2", CultureInfo.InvariantCulture));
        Assert.True(Math.Abs(double.Parse(Mag(dv), CultureInfo.InvariantCulture) - visViva) < 0.5, $"MechJeb {Mag(dv)} against vis-viva {visViva:F2}");
    }

    /// <summary>
    /// The node's delta-v is the circularisation and an inclination change together (MechJeb's DriveCircularizationBurn calls both). The live
    /// node state (the probe's r and v at UT 11946.15): the inclination change that would make 931.15 m/s with the 713.5 m/s circularisation.
    /// </summary>
    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void Live_node_state_gives_the_circularisation_and_an_inclination_change()
    {
        var provider = CorpusCopy.Provider(new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" });
        Assert.True(provider.SuppliesModule("MechJebCore"));
        var asms = provider.Loader?.Assemblies ?? new List<Assembly>();
        var calc = asms.Select(a => a.GetTypes().FirstOrDefault(t => t.Name == "OrbitalManeuverCalculator")).FirstOrDefault(t => t is not null);
        Assert.NotNull(calc);
        var dvc = calc!.GetMethod("DeltaVToCircularize", new[] { typeof(Orbit), typeof(double) });
        var dvi = calc.GetMethods().FirstOrDefault(m => m.Name == "DeltaVToChangeInclination" && m.GetParameters().Length == 3);
        Assert.NotNull(dvi);

        Orbit.PeriapsisInertialToWorld = null;
        Orbit.PeriapsisWorldToInertial = null;
        var body = new GameObject("Kerbin").AddComponent<CelestialBody>();
        body.PeriapsisSetGravity(KerbinRadius, KerbinMu);
        var orbit = new Orbit();
        orbit.UpdateFromStateVectors(new Vector3d(-571049, -771, 369205), new Vector3d(-849.81, 0.52, -1314.40), body, NodeUt);
        _out.WriteLine("live state: sma " + orbit.semiMajorAxis.ToString("F0", CultureInfo.InvariantCulture) + " e " + orbit.eccentricity.ToString("F5", CultureInfo.InvariantCulture)
            + " inclination(stand-in, rad) " + orbit.inclination.ToString("F5", CultureInfo.InvariantCulture) + " LAN " + orbit.LAN.ToString("F5", CultureInfo.InvariantCulture)
            + " argPe " + orbit.argumentOfPeriapsis.ToString("F5", CultureInfo.InvariantCulture));
        var circ = dvc!.Invoke(null, new object[] { orbit, NodeUt });
        var inc0 = dvi!.Invoke(null, new object[] { orbit, NodeUt, 0.0 });
        _out.WriteLine("DeltaVToCircularize = " + Mag(circ) + "; DeltaVToChangeInclination to 0 rad = " + Mag(inc0));
    }

    /// <summary>
    /// Plan 1906: DriveCircularizationBurn's call chain on the live state, as its IL has it: inc = DeltaVToChangeInclination(orbit, UT, incl);
    /// circ = DeltaVToCircularize(PerturbedOrbit(orbit, UT, inc), UT); the node is PlaceManeuverNode(vessel, orbit, inc + circ, UT).
    /// </summary>
    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void Drive_circularisation_chain_on_the_live_state()
    {
        var provider = CorpusCopy.Provider(new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" });
        Assert.True(provider.SuppliesModule("MechJebCore"));
        var asms = provider.Loader?.Assemblies ?? new List<Assembly>();
        var calc = asms.Select(a => a.GetTypes().FirstOrDefault(t => t.Name == "OrbitalManeuverCalculator")).FirstOrDefault(t => t is not null);
        var ext = asms.Select(a => a.GetTypes().FirstOrDefault(t => t.Name == "OrbitExtensions")).FirstOrDefault(t => t is not null);
        Assert.NotNull(calc);
        Assert.NotNull(ext);
        var dvc = calc!.GetMethod("DeltaVToCircularize", new[] { typeof(Orbit), typeof(double) });
        var dvi = calc.GetMethods().First(m => m.Name == "DeltaVToChangeInclination" && m.GetParameters().Length == 3);
        var perturbed = ext!.GetMethod("PerturbedOrbit", new[] { typeof(Orbit), typeof(double), dvi.ReturnType });
        Assert.NotNull(perturbed);
        var add = dvi.ReturnType.GetMethod("op_Addition", new[] { dvi.ReturnType, dvi.ReturnType });
        Assert.NotNull(add);

        Orbit.PeriapsisInertialToWorld = null;
        Orbit.PeriapsisWorldToInertial = null;
        var body = new GameObject("Kerbin").AddComponent<CelestialBody>();
        body.PeriapsisSetGravity(KerbinRadius, KerbinMu);
        var orbit = new Orbit();
        orbit.UpdateFromStateVectors(new Vector3d(-571049, -771, 369205), new Vector3d(-849.81, 0.52, -1314.40), body, NodeUt);

        var inc = dvi.Invoke(null, new object[] { orbit, NodeUt, 0.0 });
        var orbit2 = (Orbit)perturbed!.Invoke(null, new object[] { orbit, NodeUt, inc! })!;
        var circ = dvc!.Invoke(null, new object[] { orbit2, NodeUt });
        var total = add!.Invoke(null, new[] { inc, circ });
        _out.WriteLine("inc " + Mag(inc) + "; circ on the perturbed orbit " + Mag(circ) + "; inc + circ " + Mag(total) + "; circ on the live orbit " + Mag(dvc.Invoke(null, new object[] { orbit, NodeUt })));
        _out.WriteLine("perturbed orbit: sma " + orbit2.semiMajorAxis.ToString("F0", CultureInfo.InvariantCulture) + " e " + orbit2.eccentricity.ToString("F5", CultureInfo.InvariantCulture)
            + " live sma " + orbit.semiMajorAxis.ToString("F0", CultureInfo.InvariantCulture) + " e " + orbit.eccentricity.ToString("F5", CultureInfo.InvariantCulture));

        // PlaceManeuverNode: node.DeltaV = DeltaVToManeuverNodeCoordinates(orbit, UT, dV) (MechJeb's conversion), read back by the stand-in's GetBurnVector.
        var toNode = ext.GetMethod("DeltaVToManeuverNodeCoordinates", new[] { typeof(Orbit), typeof(double), dvi.ReturnType });
        var radialPlus = ext.GetMethod("RadialPlus", new[] { typeof(Orbit), typeof(double) });
        var normalPlus = ext.GetMethod("NormalPlus", new[] { typeof(Orbit), typeof(double) });
        Assert.NotNull(toNode);
        Assert.NotNull(radialPlus);
        Assert.NotNull(normalPlus);
        var comps = toNode!.Invoke(null, new object[] { orbit, NodeUt, total! });
        _out.WriteLine("dV world " + Mag(total) + " -> node components " + Mag(comps) + " = " + Comp(comps));
        _out.WriteLine("prograde " + Mag(orbit.Prograde(NodeUt)) + " radial " + Mag(radialPlus!.Invoke(null, new object[] { orbit, NodeUt })) + " normal " + Mag(normalPlus!.Invoke(null, new object[] { orbit, NodeUt })));
        var normalPlusV = normalPlus!.Invoke(null, new object[] { orbit, NodeUt });
        var radialPlusV = radialPlus!.Invoke(null, new object[] { orbit, NodeUt });
        var prog = orbit.Prograde(NodeUt);
        _out.WriteLine("basis: prograde " + Comp(prog) + "; NormalPlus " + Comp(normalPlusV) + "; RadialPlus " + Comp(radialPlusV));
        _out.WriteLine("stand-in Normal(UT) " + Comp(orbit.Normal(NodeUt)) + "; GetOrbitNormal() " + Comp(orbit.GetOrbitNormal())
            + "; velocity " + Comp(orbit.getOrbitalVelocityAtUT(NodeUt)) + "; position " + Comp(orbit.getRelativePositionAtUT(NodeUt)));
        _out.WriteLine("dot(prograde, NormalPlus) = " + Dot(prog, normalPlusV) + "; dot(prograde, Normal(UT)) = " + Dot(prog, orbit.Normal(NodeUt))
            + "; dot(prograde, GetOrbitNormal()) = " + Dot(prog, orbit.GetOrbitNormal()) + "; dot(dV, prograde) = " + Dot(total, prog) + "; |dV| = " + Mag(total));
        var node = new ManeuverNode { UT = NodeUt, DeltaV = (Vector3d)comps!, patch = orbit };
        _out.WriteLine("node.DeltaV magnitude " + node.DeltaV.magnitude.ToString("F2", CultureInfo.InvariantCulture) + "; GetBurnVector(orbit) " + Mag(node.GetBurnVector(orbit)));

        // Plan 1906: the node's dv is the world dv, not 931 m/s: the basis is orthonormal (the normal is perpendicular to the prograde) and the
        // circularisation has no normal part.
        var worldDv = (Vector3d)total!;
        Assert.True(Math.Abs(Vector3d.Dot(prog, (Vector3d)normalPlusV!)) < 1e-6, "the NormalPlus basis vector is not perpendicular to the prograde");
        Assert.True(Math.Abs(node.DeltaV.magnitude - worldDv.magnitude) < 0.5, $"node dv {node.DeltaV.magnitude:F2} against the world dv {worldDv.magnitude:F2}");
        Assert.True(Math.Abs(node.GetBurnVector(orbit).magnitude - worldDv.magnitude) < 0.5, $"burn vector {node.GetBurnVector(orbit).magnitude:F2}");
    }

    private static string Dot(object? a, object? b)
    {
        var (ax, ay, az) = Xyz(a);
        var (bx, by, bz) = Xyz(b);
        return (ax * bx + ay * by + az * bz).ToString("F4", CultureInfo.InvariantCulture);
    }

    private static (double, double, double) Xyz(object? v)
    {
        if (v is null)
            return (0, 0, 0);
        var t = v.GetType();
        return (Convert.ToDouble(t.GetField("x")?.GetValue(v) ?? 0.0), Convert.ToDouble(t.GetField("y")?.GetValue(v) ?? 0.0), Convert.ToDouble(t.GetField("z")?.GetValue(v) ?? 0.0));
    }

    private static string Comp(object? v)
    {
        if (v is null)
            return "null";
        var t = v.GetType();
        return "(" + Convert.ToDouble(t.GetField("x")?.GetValue(v) ?? 0.0).ToString("F2", CultureInfo.InvariantCulture) + ", "
            + Convert.ToDouble(t.GetField("y")?.GetValue(v) ?? 0.0).ToString("F2", CultureInfo.InvariantCulture) + ", "
            + Convert.ToDouble(t.GetField("z")?.GetValue(v) ?? 0.0).ToString("F2", CultureInfo.InvariantCulture) + ")";
    }

    private static string Mag(object? v)
    {
        if (v is null)
            return "null";
        var t = v.GetType();
        var x = Convert.ToDouble(t.GetField("x")?.GetValue(v) ?? 0.0);
        var y = Convert.ToDouble(t.GetField("y")?.GetValue(v) ?? 0.0);
        var z = Convert.ToDouble(t.GetField("z")?.GetValue(v) ?? 0.0);
        return Math.Sqrt(x * x + y * y + z * z).ToString("F2", CultureInfo.InvariantCulture);
    }
}
