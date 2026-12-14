// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.ModHost.Native.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2359 (slice E, amended in slice H): a realism capsule (a Mk1 pod with the Gemini-rated LEO heat shield, <c>RO_LEOHeatShield125m</c>, which the
/// realism overhaul gives <c>heatShieldTag = Gemini</c>) comes in from 120 km at 7,800 m/s inertial on a -2 degree path, held retrograde, under the realism
/// set on the set's Earth (the native body sources are installed first; a stock-body fallback fails the radius assert). The sim's thermal model takes the
/// heating mods' flow (slices A, B). Each run prints a per-second table (altitude, speed, shield skin and pod interior temperatures, the shield's
/// convective flux, ablator units, the shield's recovery temperature) and the peaks. The full set and the set without <c>RealHeat</c> are two tests, one run
/// per process (their mod contexts stay loaded), so the negative control prints its own numbers; the full set asserts survival and limits, the control
/// asserts the heating the comparison is for (recovery above 15,000 K, flux above 2,000 kW/m2) and may be destroyed. Install tier, rss set.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class RealismReentryHeatingTests : IDisposable
{
    private readonly ITestOutputHelper _out;

    public RealismReentryHeatingTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed

    /// <summary>The Gemini-rated LEO heat shield of the realism overhaul (1.25 m; a copy of the stock HeatShield1).</summary>
    private const string ShieldName = "RO_LEOHeatShield125m";

    /// <summary>The craft: the Mk1 pod with the shield below it (the stock nodes of the pod and shield, as the plan 2171 craft).</summary>
    private const string CraftText = "ship = Realism capsule\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,15,0\n\trot = 0,0,0,1\n\tlink = RO_LEOHeatShield125m_200\n\tattN = bottom,RO_LEOHeatShield125m_200_0|-0.405|0\n}\n"
        + "\nPART\n{\n\tpart = RO_LEOHeatShield125m_200\n\tpos = 0,14.573,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = top,mk1pod.v2_100_0|0.022|0\n}\n";

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Full_realism_set_reentry_heating() => Entry(withRealHeat: true);

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Realism_set_without_RealHeat_reentry_heating() => Entry(withRealHeat: false);

    private void Entry(bool withRealHeat)
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        NativeModuleProvider.ProtectHarnessInstall(root);
        var folders = NativeModuleProvider.OrderFolders(root, RssCorpus.ModFolders()).ToArray();
        if (!withRealHeat)
            folders = folders.Where(f => !f.Equals("RealHeat", StringComparison.OrdinalIgnoreCase)).ToArray();
        using var mods = ModSelectionScope.Set(new ModSet(folders));
        NativeBodySources.Install(); // the set's planet pack; without it the session flies on the stock home body (plan 2359 amendment 2)
        var provider = new NativeModuleProvider(root, folders);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "2359-reentry-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "capsule.craft");
        File.WriteAllText(craft, CraftText);
        var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
        for (var i = 0; i < 30; i++)
            session.Step(1.0 / 60);
        _out.WriteLine($"[2359 E] mods: {(withRealHeat ? "full realism set" : "without RealHeat")}; {folders.Length} folders; part count {session.ExternalPartCount}");

        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        Assert.True(body.EquatorialRadius > 6_000_000, $"the session flies on {body.Name} (radius {body.EquatorialRadius:F0} m), not the realism set's Earth");
        var radius = body.EquatorialRadius!.Value;
        var theta = body.RotationAngleAt(session.UniversalTime);
        var up = BodyFixedFrame.FromInertial(phys.Position, theta).Normalized;
        var east = Vec3.Cross(Vec3.UnitZ, up).Normalized;
        if (east.SqrMagnitude < 0.5)
            east = Vec3.UnitY;
        var gamma = -2.0 * Math.PI / 180;
        var vdir = (east * Math.Cos(gamma) + up * Math.Sin(gamma)).Normalized;
        var position = BodyFixedFrame.ToInertial(up * (radius + 120_000), theta);
        var velocity = BodyFixedFrame.ToInertial(vdir * 7800.0, theta); // inertial speed: no surface velocity added
        session.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, session.UniversalTime, phys.Mass));

        var rows = new List<Row>();
        var t = 0.0;
        var nextSecond = 0.0;
        for (var i = 0; i < 600 * 60; i++)
        {
            if (session.TryPrimaryPhys(out var p, out var b))
            {
                var vAtm = p.Velocity - BodyFixedFrame.SurfaceVelocity(p.Position, b.RotationPeriod);
                if (vAtm.SqrMagnitude > 1)
                {
                    // Retrograde hold: the nose (the shield's end of the craft) points against the airflow.
                    var nose = session.ControlAttitude.Rotate(Vec3.UnitZ);
                    session.SetPrimaryAttitude((FromTo(nose, -vAtm) * session.EffectiveAttitude).Normalized);
                }
            }
            session.Step(1.0 / 60);
            t = (i + 1) / 60.0;
            if (t + 1e-9 < nextSecond)
                continue;
            nextSecond += 1.0;
            var r = Sample(session, t);
            if (r is not null)
                rows.Add(r);
            if (session.IsCrashed || session.IsLanded || r is null || r.Alt < 12_000)
                break;
        }

        _out.WriteLine("t s | alt km | speed m/s | shield skin K (limit) | pod interior K (limit) | shield flux kW/m2 | ablator units (fraction) | recovery K | ambient K");
        foreach (var r in rows)
            _out.WriteLine($"{r.T,4:F0} | {r.Alt / 1000,6:F1} | {r.Speed,7:F0} | {r.ShieldSkin,8:F0} ({r.ShieldSkinLimit:F0}) | {r.PodInterior,8:F0} ({r.PodLimit:F0}) | "
                + $"{r.ShieldFluxKw,9:F1} | {r.AblatorUnits,7:F1} ({r.AblatorFraction:P0}) | {r.Recovery,7:F0} | {r.Ambient:F0}");
        var first = rows.FirstOrDefault();
        var peakSkin = rows.Count == 0 ? double.NaN : rows.Max(x => x.ShieldSkin);
        var peakFlux = rows.Count == 0 ? double.NaN : rows.Max(x => x.ShieldFluxKw);
        var peakInterior = rows.Count == 0 ? double.NaN : rows.Max(x => x.PodInterior);
        var minAblator = rows.Count == 0 ? double.NaN : rows.Min(x => x.AblatorFraction);
        _out.WriteLine($"[2359 E] peaks: shield skin {peakSkin:F0} K (limit {first?.ShieldSkinLimit:F0}), pod interior {peakInterior:F0} K (limit {first?.PodLimit:F0}), "
            + $"shield flux {peakFlux:F1} kW/m2; ablator left at the end {rows.LastOrDefault()?.AblatorFraction:P1} (lowest {minAblator:P1}); "
            + $"run ended at t {rows.LastOrDefault()?.T:F0} s, crashed {session.IsCrashed}");

        Assert.NotEmpty(rows);
        Assert.NotNull(first);
        if (!withRealHeat)
        {
            // The negative control: the stock heating at these speeds. It may be destroyed; the comparison needs the heating, not the survival.
            var peakRecovery = rows.Max(x => x.Recovery);
            _out.WriteLine($"[2359 H] without RealHeat: peak recovery {peakRecovery:F0} K, peak shield flux {peakFlux:F1} kW/m2; "
                + (session.IsCrashed ? $"destroyed at t {rows.LastOrDefault()?.T:F0} s" : "not destroyed"));
            Assert.True(peakRecovery > 15_000, $"peak recovery temperature {peakRecovery:F0} K is not above 15,000 K");
            Assert.True(peakFlux > 2_000, $"peak shield flux {peakFlux:F0} kW/m2 is not above 2,000 kW/m2");
            return;
        }
        Assert.False(session.IsCrashed, "the capsule was destroyed in the entry");
        Assert.True(peakSkin < first!.ShieldSkinLimit, $"shield skin peak {peakSkin:F0} K is above its limit {first.ShieldSkinLimit:F0} K");
        Assert.True(peakInterior < first.PodLimit, $"pod interior peak {peakInterior:F0} K is above its limit {first.PodLimit:F0} K");
        Assert.True(minAblator < 1.0 - 1e-6, "the shield's ablator was not used");
        Assert.True(minAblator > 0.0, "the shield's ablator is used up");
        Assert.True(peakFlux < 10_000, $"shield flux {peakFlux:F0} kW/m2 is above 10 MW/m2 (the order of a low-orbit return is 1 MW/m2)");
    }

    /// <summary>One printed second of the entry.</summary>
    private sealed record Row(double T, double Alt, double Speed, double ShieldSkin, double ShieldSkinLimit, double PodInterior, double PodLimit,
        double ShieldFluxKw, double AblatorUnits, double AblatorFraction, double Recovery, double Ambient);

    /// <summary>The shield and the pod this second, or null when either is not on the craft.</summary>
    private static Row? Sample(DemoFreePlaySession s, double t)
    {
        if (!s.TryPrimaryPhys(out var p, out var b))
            return null;
        var budget = s.ThermalBudget("");
        var shield = budget.FirstOrDefault(x => x.PartName.StartsWith(ShieldName, StringComparison.Ordinal));
        var pod = budget.FirstOrDefault(x => x.PartName.StartsWith("mk1pod", StringComparison.Ordinal));
        if (shield is null || pod is null)
            return null;
        var readout = s.ThermalReadouts.FirstOrDefault(x => x.InstanceId == shield.InstanceId); // default when not found
        var alt = p.Position.Magnitude - (b.EquatorialRadius ?? 600_000);
        var speed = (p.Velocity - BodyFixedFrame.SurfaceVelocity(p.Position, b.RotationPeriod)).Magnitude;
        var flux = shield.ExposedArea > 0 ? shield.ConvectiveWatts / shield.ExposedArea / 1000.0 : 0.0;
        // A readout not found (the part has none) reads as no ablator: its fields are zero.
        return new Row(t, alt, speed, shield.SkinKelvin, shield.SkinLimitKelvin, pod.Kelvin, pod.LimitKelvin, flux,
            readout.AblatorUnits, readout.AblatorFraction, shield.RecoveryKelvin, shield.AmbientKelvin);
    }

    /// <summary>The rotation that turns <paramref name="a"/> onto <paramref name="b"/> (both unit directions).</summary>
    private static Quat FromTo(Vec3 a, Vec3 b)
    {
        a = a.Normalized;
        b = b.Normalized;
        var axis = Vec3.Cross(a, b);
        if (axis.SqrMagnitude < 1e-18)
            return Quat.Identity;
        return Quat.FromAxisAngle(axis.Normalized, Math.Acos(Math.Clamp(Vec3.Dot(a, b), -1.0, 1.0)));
    }
}
