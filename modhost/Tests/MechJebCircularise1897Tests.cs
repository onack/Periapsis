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
/// Plan 1897: MechJeb's circularisation node at the apoapsis of a suborbital ascent asked for 1186 m/s where the vis-viva of the same orbit needs
/// about 933 m/s. MechJeb reads the state at its UT through <c>OrbitExtensions.RightHandedStateVectorsAtUT</c>, which passes the time since
/// periapsis to <c>Orbit.TrueAnomalyAtT</c>; the stand-in read that argument as a UT.
/// </summary>
[Collection("NativeWorld")]
public sealed class MechJebCircularise1897Tests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" };

    private const double KerbinRadius = 600000;
    private const double KerbinMu = 3.5316e12;
    private const double Ut = 11906;

    private readonly ITestOutputHelper _out;

    public MechJebCircularise1897Tests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>The ascent's orbit at its apoapsis (80 km altitude, periapsis at -456 km), as the host sets it at UT <see cref="Ut"/>.</summary>
    private static (Orbit Orbit, double Apoapsis, double Speed) AscentApoapsis()
    {
        Orbit.PeriapsisInertialToWorld = null;
        Orbit.PeriapsisWorldToInertial = null;
        var body = new GameObject("Kerbin").AddComponent<CelestialBody>();
        body.PeriapsisSetGravity(KerbinRadius, KerbinMu);
        var rAp = KerbinRadius + 80000.0;
        var rPe = KerbinRadius - 456386.0;
        var a = (rAp + rPe) / 2;
        var vAp = Math.Sqrt(KerbinMu * (2 / rAp - 1 / a));
        var orbit = new Orbit();
        // The apoapsis lies on +X at UT, so the state is taken there: the epoch is UT and the position is the apoapsis.
        orbit.UpdateFromStateVectors(new Vector3d(rAp, 0, 0), new Vector3d(0, 0, vAp), body, Ut);
        return (orbit, rAp, vAp);
    }

    [Fact]
    public void The_true_anomaly_at_a_time_since_periapsis_is_the_one_at_that_time()
    {
        var (orbit, rAp, _) = AscentApoapsis();
        var obt = orbit.getObtAtUT(Ut);

        // Half a period after periapsis is the apoapsis, true anomaly pi, at any UT (the epoch is 11906 s here).
        Assert.True(Math.Abs(orbit.TrueAnomalyAtT(obt) - Math.PI) < 1e-6, $"true anomaly {orbit.TrueAnomalyAtT(obt)}");
        Assert.True(Math.Abs(orbit.getRelativePositionAtUT(Ut).magnitude - rAp) < 1.0);
    }

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void MechJeb_circularise_at_the_ascent_apoapsis_is_the_vis_viva_burn()
    {
        var provider = CorpusCopy.Provider(new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" });
        Assert.True(provider.SuppliesModule("MechJebCore")); // loads the mod's DLLs (the loader is lazy)
        var asms = provider.Loader?.Assemblies ?? new List<Assembly>();
        var calc = asms.Select(a => a.GetTypes().FirstOrDefault(t => t.Name == "OrbitalManeuverCalculator")).FirstOrDefault(t => t is not null);
        Assert.NotNull(calc);
        var dvc = calc!.GetMethod("DeltaVToCircularize", new[] { typeof(Orbit), typeof(double) });
        Assert.NotNull(dvc);

        var (orbit, rAp, vAp) = AscentApoapsis();
        var vCirc = Math.Sqrt(KerbinMu / rAp);
        var visViva = vCirc - vAp;
        var dv = dvc!.Invoke(null, new object[] { orbit, Ut });
        _out.WriteLine("MechJeb DeltaVToCircularize = " + V(dv) + " |" + Mag(dv) + "|; vis-viva " + visViva.ToString("F2", CultureInfo.InvariantCulture));
        Assert.True(Math.Abs(double.Parse(Mag(dv), CultureInfo.InvariantCulture) - visViva) < 0.5, $"MechJeb {Mag(dv)} against vis-viva {visViva:F2}");
    }

    private static string V(object? v)
    {
        if (v is null)
            return "null";
        var t = v.GetType();
        var x = Convert.ToDouble(t.GetField("x")?.GetValue(v) ?? 0.0);
        var y = Convert.ToDouble(t.GetField("y")?.GetValue(v) ?? 0.0);
        var z = Convert.ToDouble(t.GetField("z")?.GetValue(v) ?? 0.0);
        return $"({x:F2}, {y:F2}, {z:F2})";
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
