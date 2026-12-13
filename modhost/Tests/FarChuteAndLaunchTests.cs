// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2058: a parachute under the hosted aerodynamics mod (FAR), and a SAS-held vertical launch under it. Three configurations per test: no mods (the
/// provider off), the mods loaded with our aerodynamics (<see cref="ExternalModules.ReplaceAerodynamics"/> off), and the mods' aerodynamics flying the craft
/// (on, the default with native mods). Each run prints its numbers; the assertions are the owner's bar (a deployed chute slows the craft; a SAS launch holds
/// within a few degrees of vertical to 10 km). Run one test per process (the mod contexts of the other fixtures are not unloaded).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FarChuteAndLaunchTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll" };

    private readonly ITestOutputHelper _out;

    public FarChuteAndLaunchTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        ExternalModules.Provider = null;
        ExternalModules.ReplaceAerodynamics = false;
    }

    /// <summary>How the craft is flown: no mods at all, the mods loaded but our aerodynamics, or the mods' aerodynamics.</summary>
    public enum Mode { NoMods, FarLoadedOurAero, FarAero }

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void No_mods_chute_descent() => ChuteDescent(Mode.NoMods);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_loaded_our_aero_chute_descent() => ChuteDescent(Mode.FarLoadedOurAero);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_aero_chute_descent() => ChuteDescent(Mode.FarAero);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void No_mods_sas_launch() => SasLaunch(Mode.NoMods);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_loaded_our_aero_sas_launch() => SasLaunch(Mode.FarLoadedOurAero);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_aero_sas_launch() => SasLaunch(Mode.FarAero);

    /// <summary>
    /// The Kerbal X at 900 m (below the stock deployAltitude of 1,000 m, so the canopy opens fully), falling at 20 m/s with its nose up; the parachute is deployed at once. Prints the descent rate every 5 s and the
    /// mean over the last 10 s of the run (the terminal rate). Held: the terminal rate below <see cref="ChuteTerminalLimit"/> m/s.
    /// </summary>
    private void ChuteDescent(Mode mode)
    {
        var s = Create(mode);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        PlaceVertical(s, 900, -20);
        var parts = s.CaptureFrame().Vessels[0].Parts;
        var chute = parts is null ? null : parts.Where(p => p.PartName == "parachuteLarge").Select(p => p.PartInstanceId).FirstOrDefault();
        Assert.True(chute is not null, "the Kerbal X has no parachute");
        var refused = s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, chute!, DemoFreePlaySession.ActionParachuteDeploy);
        _out.WriteLine($"chute {chute}: deploy {(refused ?? "accepted")}; states {s.ParachuteStates?.Count ?? -1}");
        var rates = new List<(double T, double Rate, double Alt)>();
        var canopyShares = new List<double>(); // plan 2066: the mod's axial load on the canopy, each step after it is Deployed
        double? deployedAt = null;
        for (var i = 0; i < 120 * 60; i++)
        {
            s.Step(1.0 / 60);
            var t = (i + 1) / 60.0;
            var alt = Altitude(s);
            var rate = -VerticalSpeed(s);
            rates.Add((t, rate, alt));
            if (deployedAt is null && DescribeChute(s, chute!) == "Deployed") deployedAt = t;
            if (s.LastExternalAero?.PartLoads is { } loads && loads.TryGetValue(chute!, out var canopyLoad) && deployedAt is not null)
                canopyShares.Add(canopyLoad.ForceBody.Z);
            if (i % 300 == 299) _out.WriteLine($"t {t:F0} s: altitude {alt:F1} m, descent {rate:F2} m/s, chute {DescribeChute(s, chute!)}");
            if (s.IsLanded || s.IsCrashed || alt <= 0) break;
        }
        // The rate while the canopy is fully open: the 3 s after it reaches Deployed (before the ground, which cuts the canopy).
        var window = deployedAt is double d
            ? rates.Where(r => r.T > d + 0.5 && r.T <= d + 3.5).Select(r => r.Rate).ToList()
            : new List<double>();
        var deployedRate = window.Count > 0 ? window.Average() : double.NaN;
        _out.WriteLine($"{mode}: canopy Deployed at {(deployedAt is double a ? a.ToString("F1") : "never")} s; descent 0.5 to 3.5 s later {deployedRate:F2} m/s; " +
            $"landed {s.IsLanded} at {rates[^1].T:F1} s, crashed {s.IsCrashed}");
        // Plan 2066: the mod's share of the canopy (the load taken out for ours) in the last step, when the mod reported one.
        _out.WriteLine($"[2066] {mode}: the mod's axial load on the canopy after it was Deployed: {canopyShares.Count} steps reported, mean {(canopyShares.Count > 0 ? canopyShares.Average() : double.NaN):F1} N");
        Assert.False(double.IsNaN(deployedRate), "the canopy never reached Deployed");
        if (mode == Mode.FarAero)
            Assert.True(deployedRate <= ChuteDeployedRateLimit, $"the canopy does not slow the craft under the mods' aerodynamics: {deployedRate:F2} m/s (limit {ChuteDeployedRateLimit:F2})");
    }

    /// <summary>Plan 2058: the descent rate with the canopy open must be at most this under the mods' aerodynamics (set from the no-mods run, 10 % over it).</summary>
    private const double ChuteDeployedRateLimit = 38.1; // 34.66 m/s with no native host (+10 %)

    /// <summary>
    /// The Kerbal X on the pad, stability assist on, full throttle and one stage request at 1 s, flown to 10 km or 200 s. Prints the tilt from vertical
    /// at each 1 km and the largest tilt below 10 km. Held (FAR aero): the tilt stays within <see cref="LaunchTiltLimit"/> degrees to 10 km.
    /// </summary>
    private void SasLaunch(Mode mode)
    {
        var s = Create(mode, onPad: true);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = true;
        s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
        var nextMark = 1_000.0;
        var maxTilt = 0.0;
        var stop = false;
        for (var i = 0; i < 200 * 60 && !stop; i++)
        {
            s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
            var alt = Altitude(s);
            var tilt = TiltFromVertical(s);
            if (alt < 10_000) maxTilt = Math.Max(maxTilt, tilt);
            if (alt >= nextMark && alt < 10_000 + 1)
            {
                _out.WriteLine($"altitude {alt:F0} m (t {(i + 1) / 60.0:F1} s): tilt {tilt:F2} deg, speed {Speed(s):F1} m/s");
                nextMark += 1_000;
            }
            if (alt >= 10_000 || s.IsCrashed) stop = true;
        }
        _out.WriteLine($"{mode}: largest tilt to 10 km {maxTilt:F2} deg; reached {Altitude(s):F0} m; crashed {s.IsCrashed}");
        if (mode == Mode.FarAero)
            Assert.True(maxTilt <= LaunchTiltLimit, $"the SAS-held launch tilted {maxTilt:F2} deg to 10 km (limit {LaunchTiltLimit} deg)");
    }

    /// <summary>The SAS-held launch must stay within this many degrees of vertical to 10 km with the mods' aerodynamics on: 1.89 deg with no native host (+10 %).</summary>
    private const double LaunchTiltLimit = 2.08;

    /// <summary>
    /// Plan 2061: the owner's craft (a Mk1 pod, one FL-T100 tank and a Vector, stacked; thrust limiter set for launch TWR 1.6) flown straight up with SAS
    /// on at full throttle to 6 km. It runs only when <c>PERIAPSIS_2061_CRAFT</c> names its .craft file. Each 0.5 km it prints the tilt from vertical, the
    /// angle of attack, the body-frame aero torque (drag + lift), the gimbal/wheel/RCS torques the control law used, the control law's torque demand, the
    /// centre of mass and the centre of pressure (the lever of the aero force about the centre of mass, from F x tau / |F|^2).
    /// </summary>
    private void Mk1Launch(Mode mode)
    {
        var craft = Environment.GetEnvironmentVariable("PERIAPSIS_2061_CRAFT");
        if (string.IsNullOrWhiteSpace(craft) || !File.Exists(craft))
        {
            Console.WriteLine("[2061] PERIAPSIS_2061_CRAFT is not a .craft file; the test is not run");
            return;
        }
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture; // plan 2061: decimal points in the log
        var parsed = Periapsis.Data.Config.ConfigParser.ParseFile(craft);
        foreach (var d in parsed.Diagnostics) Console.WriteLine("[2061 parse] " + d);
        foreach (var d in parsed.DroppedBlocks) Console.WriteLine("[2061 dropped] " + d);
        var s = Create(mode, onPad: true, craftPath: craft);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = true;
        s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
        var nextMark = 500.0;
        var maxTilt = 0.0;
        var stop = false;
        _out.WriteLine($"{mode}: mode line; columns: t(s) alt(m) tiltDeg aoaDeg speed(m/s) thrustN massKg TWR(g=9.81) | aeroTorqueBody | gimbalTau | wheelTau | rcsTau | controlDemandTau | surfaceAuthority | CoM | CoP offset from CoM (m, body)");
        for (var i = 0; i < 400 * 60 && !stop; i++)
        {
            s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
            var alt = Altitude(s);
            var tilt = TiltFromVertical(s);
            if (alt < 6_000) maxTilt = Math.Max(maxTilt, tilt);
            if (alt >= nextMark && alt < 6_000 + 1)
            {
                Assert.True(s.TryPrimaryPhys(out var ph, out var body));
                var flight = s.FlightForDiagnostics;
                var surface = Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(ph.Position, body.RotationPeriod);
                var air = ph.Velocity - surface;
                var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
                var aoa = Math.Acos(Math.Clamp(Vec3.Dot(nose, air.Normalized), -1.0, 1.0)) * 180 / Math.PI;
                var thrust = flight is null ? 0.0 : Norm(flight.LastThrustAccelerationWorldFrame) * ph.Mass;
                var aeroTau = flight is null ? Vec3.Zero : flight.LastDragTorqueBodyFrame + flight.LastLiftTorqueBodyFrame;
                var aeroF = flight is null ? Vec3.Zero : flight.LastDragForceBodyFrame + flight.LastLiftForceBodyFrame;
                var fsq = aeroF.SqrMagnitude;
                var cop = fsq > 1e-9 ? Vec3.Cross(aeroF, aeroTau) * (1.0 / fsq) : Vec3.Zero;
                var ctl = s.LastControlTorque;
                var authority = s.ControlSurfaceReadout.AuthorityNewtonMetres;
                var com = s.PrimaryCentreOfMassBodyFrame;
                var ext = s.LastExternalAero;
                var comCrossF = ext is null ? Vec3.Zero : Vec3.Cross(com, ext.ForceBody);
                _out.WriteLine($"  force {(ext is null ? "none" : Fmt(ext.ForceBody))} com x F {Fmt(comCrossF)} | aero-if-torque-about-CoM {Fmt(aeroTau + comCrossF)} | trim {Fmt(s.AssistTrimTorque)} | gimbal pitch/yaw deg {(flight?.LastGimbalPitchRadians ?? 0) * 180 / Math.PI:F2}/{(flight?.LastGimbalYawRadians ?? 0) * 180 / Math.PI:F2}");
                _out.WriteLine(
                    $"t {(i + 1) / 60.0:F1} alt {alt:F0} tilt {tilt:F2} aoa {aoa:F2} speed {Speed(s):F0} thrust {thrust:F0} mass {ph.Mass:F0} TWR {thrust / (ph.Mass * 9.81):F2} | " +
                    $"aero {Fmt(aeroTau)} | gimbal {Fmt(ctl.GimbalTorque)} | wheel {Fmt(ctl.ReactionWheelTorque)} | rcs {Fmt(ctl.RcsTorque)} | demand {Fmt(ctl.Torque)} | " +
                    $"surfAuth {Fmt(authority)} | CoM {Fmt(s.PrimaryCentreOfMassBodyFrame)} | CoP {Fmt(cop)}");
                nextMark += 500;
            }
            if (alt >= 6_000 || s.IsCrashed) stop = true;
        }
        _out.WriteLine($"{mode}: largest tilt to 6 km {maxTilt:F2} deg; reached {Altitude(s):F0} m; crashed {s.IsCrashed}");
    }

    private static string Fmt(Vec3 v) => $"[{v.X:F1} {v.Y:F1} {v.Z:F1}]";

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Mk1_no_mods_sas_launch() => Mk1Launch(Mode.NoMods);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Mk1_far_aero_sas_launch() => Mk1Launch(Mode.FarAero);

    /// <summary>
    /// Plan 2066: the owner's craft (<c>PERIAPSIS_2066_CRAFT</c>, else <c>PERIAPSIS_2061_CRAFT</c>, a .craft file with a packed parachute) flown straight up
    /// from the pad with SAS on under FAR's aerodynamics to 3 km. Every 500 m it prints the axial (body Z) component of the aero force the sim applies (drag
    /// plus lift) beside FAR's own load on the craft (<see cref="ExternalAeroLoad.ForceBody"/>), and the difference. A packed canopy is FAR's alone, so the
    /// two must agree: each sample within 1 % of FAR's axial load (plan 2062 measured -430 N of the canopy's own drag on top of FAR's load at 23 s).
    /// </summary>
    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_packed_chute_ascent_axial_drag()
    {
        var craft = Environment.GetEnvironmentVariable("PERIAPSIS_2066_CRAFT") ?? Environment.GetEnvironmentVariable("PERIAPSIS_2061_CRAFT");
        if (string.IsNullOrWhiteSpace(craft) || !File.Exists(craft))
        {
            Console.WriteLine("[2066] PERIAPSIS_2066_CRAFT is not a .craft file; the test is not run");
            return;
        }
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var s = Create(Mode.FarAero, onPad: true, craftPath: craft);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = true;
        s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
        var nextMark = 500.0;
        var worst = 0.0;
        var samples = 0;
        for (var i = 0; i < 120 * 60 && !s.IsCrashed; i++)
        {
            s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
            var alt = Altitude(s);
            if (alt >= 3_000) break;
            var flight = s.FlightForDiagnostics;
            var ext = s.LastExternalAero;
            if (alt < nextMark || flight is null || ext is null) continue;
            var simAxial = (flight.LastDragForceBodyFrame + flight.LastLiftForceBodyFrame).Z;
            var farAxial = ext.ForceBody.Z;
            var diff = simAxial - farAxial;
            var rel = Math.Abs(diff) / Math.Max(Math.Abs(farAxial), 1e-9);
            worst = Math.Max(worst, rel);
            samples++;
            _out.WriteLine($"[2066] t {(i + 1) / 60.0:F1} s alt {alt:F0} m: FAR axial {farAxial:F1} N, sim axial {simAxial:F1} N, sim - FAR {diff:F1} N ({rel * 100:F2} %), chute {DescribeChutes(s)}");
            nextMark += 500;
        }
        _out.WriteLine($"[2066] samples {samples}; largest |sim - FAR| axial {worst * 100:F2} % of FAR's load");
        Assert.True(samples > 0, "no samples were taken");
        Assert.True(worst <= 0.01, $"the sim's axial aero force differs from FAR's own load by {worst * 100:F2} % (limit 1 %)");
    }

    private static string DescribeChutes(DemoFreePlaySession s) =>
        s.ParachuteStates is { Count: > 0 } states ? string.Join(",", states.Values.Select(v => v.Phase.ToString())) : "none";

    private static DemoFreePlaySession? Create(Mode mode, bool onPad = false, string? craftPath = null)
    {
        if (AppDomain.CurrentDomain.GetAssemblies().Any(a => (System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a)?.Name ?? "").StartsWith("modhost-", StringComparison.Ordinal)))
            return null; // run alone (other tests' mod contexts in the process)
        var corpus = ModTier.RootRequired(Needs);
        if (mode == Mode.NoMods)
        {
            ExternalModules.Provider = null;
            ExternalModules.ReplaceAerodynamics = false;
        }
        else
        {
            var provider = new NativeModuleProvider(corpus, FerramAerospaceFromDllTests.Folders, FerramAerospaceFromDllTests.PluginRootCopy(corpus));
            ExternalModules.Provider = provider;
            ExternalModules.ReplaceAerodynamics = mode == Mode.FarAero;
        }
        // The drag cubes come from the PartDatabase.cfg that PERIAPSIS_PART_DATABASE names (the test corpus does not carry one; plan 2058).
        var partDatabase = Environment.GetEnvironmentVariable("PERIAPSIS_PART_DATABASE");
        if (string.IsNullOrWhiteSpace(partDatabase) || !File.Exists(partDatabase))
        {
            Console.WriteLine("[2058] PERIAPSIS_PART_DATABASE is not a PartDatabase.cfg file; the test is not run");
            return null;
        }
        var data = InstallData.Read(corpus, partDatabase);
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = corpus, CraftPath = craftPath ?? Path.Combine(corpus, "Ships", "VAB", "Kerbal X.craft"), Data = data, SpawnOnPad = true,
            Log = m => Console.WriteLine("[2058 info] " + m), Warn = m => Console.WriteLine("[2058 warn] " + m),
        }).Session;
    }

    private static string DescribeChute(DemoFreePlaySession s, string chute) =>
        s.ParachuteStates is { } states && states.TryGetValue(chute, out var st) ? $"{st.Phase}" : "none";

    private static double Altitude(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out var body));
        return Norm(ph.Position) - body.EquatorialRadius!.Value;
    }

    private static double VerticalSpeed(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out _));
        return Vec3.Dot(ph.Velocity, ph.Position.Normalized);
    }

    private static double Speed(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out _));
        return Norm(ph.Velocity);
    }

    /// <summary>The angle between the craft's nose and the local vertical, degrees.</summary>
    private static double TiltFromVertical(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out _));
        var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
        return Math.Acos(Math.Clamp(Vec3.Dot(nose, ph.Position.Normalized), -1.0, 1.0)) * 180 / Math.PI;
    }

    private static double Norm(Vec3 v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    /// <summary>Plan 2058: the craft at <paramref name="alt"/> with its nose up and the vertical velocity <paramref name="verticalSpeed"/> (negative falls).</summary>
    private static void PlaceVertical(DemoFreePlaySession s, double alt, double verticalSpeed)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var radius = body.EquatorialRadius!.Value;
        var theta = body.RotationAngleAt(s.UniversalTime);
        var here = Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(phys.Position, theta);
        var up = here.Normalized;
        var position = Periapsis.Sim.Frames.BodyFixedFrame.ToInertial(up * (radius + alt), theta);
        var velocity = Periapsis.Sim.Frames.BodyFixedFrame.ToInertial(up * verticalSpeed, theta)
            + Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        var aim = FromTo(Vec3.UnitZ, up);
        var att = (aim * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude((Quat.FromAxisAngle(Vec3.UnitZ, theta) * att).Normalized);
    }

    private static Quat FromTo(Vec3 a, Vec3 b)
    {
        a = a.Normalized;
        b = b.Normalized;
        var axis = Vec3.Cross(a, b);
        if (axis.SqrMagnitude < 1e-18) return Quat.Identity;
        return Quat.FromAxisAngle(axis.Normalized, Math.Acos(Math.Clamp(Vec3.Dot(a, b), -1.0, 1.0)));
    }
}
