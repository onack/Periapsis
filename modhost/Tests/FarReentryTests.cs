// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2171: a crew pod (Mk1 pod, with and without its heat shield) coming in from a re-entry state with the stability assist off, flown three ways:
/// no mods, the mods loaded with our aerodynamics, and the hosted aerodynamics mod's (FAR). The capsule's centre of pressure is behind its centre of mass
/// when it flies heat shield first, so it settles there. Each run prints the angle between the shield direction and the airflow ("alpha": 0 is shield
/// first) from a start at <see cref="StartAlphaDegrees"/>. Run one test per process (the mod contexts of the other fixtures stay loaded).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FarReentryTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll" };

    private readonly ITestOutputHelper _out;

    public FarReentryTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        ExternalModules.Provider = null;
        ExternalModules.ReplaceAerodynamics = false;
    }

    public enum Mode { NoMods, FarLoadedOurAero, FarAero }

    /// <summary>The start angle between the shield direction and the airflow, degrees.</summary>
    private const double StartAlphaDegrees = 20.0;

    private readonly record struct Result(double MaxAlphaLate, double MeanAlphaLate, double EndAlpha, double PeakGLoadSpeedKmps, bool Crashed, double Seconds);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void No_mods_pod_shield() => Entry(Mode.NoMods, shield: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_loaded_our_aero_pod_shield() => Entry(Mode.FarLoadedOurAero, shield: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_aero_pod_shield() => Entry(Mode.FarAero, shield: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void No_mods_pod_alone() => Entry(Mode.NoMods, shield: false);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_aero_pod_alone() => Entry(Mode.FarAero, shield: false);

    /// <summary>The craft file: the Mk1 pod with its stack node down and, when asked, the stock heat shield on it.</summary>
    private static string CraftText(bool shield, bool chute = false) =>
        "ship = Pod\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,15,0\n\trot = 0,0,0,1\n"
        + (shield ? "\tlink = HeatShield1_200\n\tattN = bottom,HeatShield1_200_0|-0.405|0\n" : "")
        + (chute ? "\tlink = parachuteSingle_300\n\tattN = top,parachuteSingle_300_0|0.6423756|0\n" : "")
        + "}\n"
        + (chute
            ? "\nPART\n{\n\tpart = parachuteSingle_300\n\tpos = 0,15.6574574,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|-0.01508113|0\n}\n"
            : "")
        + (shield
            ? "\nPART\n{\n\tpart = HeatShield1_200\n\tpos = 0,14.573,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = top,mk1pod.v2_100_0|0.022|0\n}\n"
            : "");

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void No_mods_pod_chute_shield() => Entry(Mode.NoMods, shield: true, chute: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_aero_pod_chute_shield() => Entry(Mode.FarAero, shield: true, chute: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void No_mods_pod_chute() => Entry(Mode.NoMods, shield: false, chute: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_aero_pod_chute() => Entry(Mode.FarAero, shield: false, chute: true);

    private void Entry(Mode mode, bool shield, bool chute = false)
    {
        var s = Create(mode, shield, chute);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = false;
        PlaceEntry(s, 60_000, 2300, -6.0, StartAlphaDegrees);
        var peakQ = 0.0;
        var samples = new List<(double T, double Alt, double Speed, double Alpha, double Rate)>();
        var result = new Result();
        var crashed = false;
        var t = 0.0;
        var next = 0.0;
        for (var i = 0; i < 400 * 60; i++)
        {
            s.SetControls(new FlightControls(0, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
            t = (i + 1) / 60.0;
            var (alt, speed, alpha) = Measure(s);
            var rate = AngularRate(s);
            if (t >= next)
            {
                var ext = s.LastExternalAero;
                var fl = s.FlightForDiagnostics;
                var ourTau = fl is null ? Vec3.Zero : fl.LastDragTorqueBodyFrame + fl.LastLiftTorqueBodyFrame;
                _out.WriteLine($"t {t:F0} s: alt {alt / 1000:F1} km, airspeed {speed:F0} m/s, alpha {alpha:F1} deg, rate {rate:F1} deg/s, landed {s.IsLanded}"
                    + $" | FAR F [{ext?.ForceBody.X:F0} {ext?.ForceBody.Y:F0} {ext?.ForceBody.Z:F0}] N tau [{ext?.TorqueBody.X:F0} {ext?.TorqueBody.Y:F0} {ext?.TorqueBody.Z:F0}] q {ext?.DynamicPressurePa:F0}"
                    + $" | sim tau [{ourTau.X:F0} {ourTau.Y:F0} {ourTau.Z:F0}] CoM {s.PrimaryCentreOfMassBodyFrame.X:F2} {s.PrimaryCentreOfMassBodyFrame.Y:F2} {s.PrimaryCentreOfMassBodyFrame.Z:F2}");
                next += 10;
            }
            samples.Add((t, alt, speed, alpha, rate));
            if (s.IsCrashed) { crashed = true; break; }
            if (alt < 12_000 || s.IsLanded) break;
        }
        // The dense part of the entry: below 50 km. Held: the shield stays toward the airflow there.
        var dense = samples.Where(x => x.Alt < 50_000 && x.Speed > 500).ToList();
        var maxAlpha = dense.Count > 0 ? dense.Max(x => x.Alpha) : double.NaN;
        var meanAlpha = dense.Count > 0 ? dense.Average(x => x.Alpha) : double.NaN;
        var minAlpha = dense.Count > 0 ? dense.Min(x => x.Alpha) : double.NaN;
        _out.WriteLine($"[2171] {mode} shield={shield} chute={chute}: {dense.Count} dense steps; alpha below 50 km: min {minAlpha:F1}, mean {meanAlpha:F1}, max {maxAlpha:F1} deg; crashed {crashed}; ended t {t:F0} s");
        _ = peakQ; _ = result;
        Assert.True(dense.Count > 100, "the entry never reached the dense air");
        if (mode == Mode.FarAero && shield && chute)
            Assert.True(maxAlpha <= 30.0, $"the pod with its heat shield does not hold the shield toward the airflow under the mods' aerodynamics: alpha up to {maxAlpha:F1} deg");
    }

    private static DemoFreePlaySession? Create(Mode mode, bool shield, bool chute = false)
    {
        if (AppDomain.CurrentDomain.GetAssemblies().Any(a => (System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a)?.Name ?? "").StartsWith("modhost-", StringComparison.Ordinal)))
            return null;
        var corpus = ModTier.RootRequired(Needs);
        if (mode == Mode.NoMods)
        {
            ExternalModules.Provider = null;
            ExternalModules.ReplaceAerodynamics = false;
        }
        else
        {
            // PERIAPSIS_2171_FULL_SET=1 adds the owner's other mods (ModSetEditorTests.Folders) to the aerodynamics mod and its dependencies.
            var folders = Environment.GetEnvironmentVariable("PERIAPSIS_2171_FULL_SET") == "1"
                ? FerramAerospaceFromDllTests.Folders.Concat(ModSetEditorTests.Folders).Distinct().ToArray()
                : FerramAerospaceFromDllTests.Folders;
            var provider = new NativeModuleProvider(corpus, folders, FerramAerospaceFromDllTests.PluginRootCopy(corpus));
            ExternalModules.Provider = provider;
            ExternalModules.ReplaceAerodynamics = mode == Mode.FarAero;
        }
        var partDatabase = Environment.GetEnvironmentVariable("PERIAPSIS_PART_DATABASE");
        if (string.IsNullOrWhiteSpace(partDatabase) || !File.Exists(partDatabase))
        {
            Console.WriteLine("[2171] PERIAPSIS_PART_DATABASE is not a PartDatabase.cfg file; the test is not run");
            return null;
        }
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2171-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craft, CraftText(shield, chute));
        var data = InstallData.Read(corpus, partDatabase);
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = corpus, CraftPath = craft, Data = data, SpawnOnPad = true,
            Log = m => Console.WriteLine("[2171 info] " + m), Warn = m => Console.WriteLine("[2171 warn] " + m),
        }).Session;
    }

    /// <summary>Altitude (m), air speed (m/s) and alpha: the angle between the shield direction (the control frame's -Z) and the airflow, degrees.</summary>
    private static (double Alt, double Speed, double Alpha) Measure(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out var body));
        var air = ph.Velocity - BodyFixedFrame.SurfaceVelocity(ph.Position, body.RotationPeriod);
        var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
        var cos = Vec3.Dot(-nose, air.Normalized);
        return (ph.Position.Magnitude - body.EquatorialRadius!.Value, air.Magnitude, Math.Acos(Math.Clamp(cos, -1.0, 1.0)) * 180 / Math.PI);
    }

    private static double AngularRate(DemoFreePlaySession s) => s.AngularVelocity.Magnitude * 180 / Math.PI;

    /// <summary>The craft at <paramref name="alt"/> flying at <paramref name="speed"/> (surface-relative) on a path <paramref name="gammaDeg"/> to the horizon, shield first but turned <paramref name="alphaDeg"/> off.</summary>
    private static void PlaceEntry(DemoFreePlaySession s, double alt, double speed, double gammaDeg, double alphaDeg)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var radius = body.EquatorialRadius!.Value;
        var theta = body.RotationAngleAt(s.UniversalTime);
        var here = BodyFixedFrame.FromInertial(phys.Position, theta);
        var up = here.Normalized;
        var east = Vec3.Cross(Vec3.UnitZ, up).Normalized;
        if (east.SqrMagnitude < 0.5) east = Vec3.UnitY;
        var g = gammaDeg * Math.PI / 180;
        var vdir = (east * Math.Cos(g) + up * Math.Sin(g)).Normalized;
        var position = BodyFixedFrame.ToInertial(up * (radius + alt), theta);
        var velocity = BodyFixedFrame.ToInertial(vdir * speed, theta) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        // The nose is opposite to the velocity (shield first), turned alphaDeg about the axis across the path.
        var across = Vec3.Cross(vdir, up).Normalized;
        var a = alphaDeg * Math.PI / 180;
        var noseBf = ((-vdir) * Math.Cos(a) + Vec3.Cross(across, -vdir) * Math.Sin(a)).Normalized;
        var aim = FromTo(Vec3.UnitZ, noseBf);
        var att = (aim * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude((Quat.FromAxisAngle(Vec3.UnitZ, theta) * att).Normalized);
    }

    private static Quat FromTo(Vec3 a, Vec3 b)
    {
        a = a.Normalized;
        b = b.Normalized;
        var axis = Vec3.Cross(a, b);
        if (axis.SqrMagnitude < 1e-18) return Vec3.Dot(a, b) > 0 ? Quat.Identity : Quat.FromAxisAngle(Vec3.UnitX, Math.PI);
        return Quat.FromAxisAngle(axis.Normalized, Math.Acos(Math.Clamp(Vec3.Dot(a, b), -1.0, 1.0)));
    }
}
