// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Headless;
using Periapsis.Sim.Config;

namespace Periapsis.Sim.Tests;

[Collection(SerialCollection.Name)] // redirects Console.Out / Console.Error
public class HeadlessAtmosphereTests
{
    private static readonly object ConsoleLock = new();

    /// <summary>
    /// Runs <see cref="Program.Main"/> with stdout/stderr redirected to strings, the same pattern
    /// <c>HeadlessContentRootTests</c> uses for CLI-level coverage.
    /// </summary>
    private static (int ExitCode, string StdOut, string StdErr) RunMain(params string[] args)
    {
        lock (ConsoleLock)
        {
            var prevOut = Console.Out;
            var prevErr = Console.Error;
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            try
            {
                Console.SetOut(stdout);
                Console.SetError(stderr);
                var code = Program.Main(args);
                return (code, stdout.ToString(), stderr.ToString());
            }
            finally
            {
                Console.SetOut(prevOut);
                Console.SetError(prevErr);
            }
        }
    }

    private static string NewTempSettingsPath() =>
        Path.Combine(TestTemp.Root, "periapsis-aero-probe-" + Guid.NewGuid().ToString("N") + ".json");

    /// <summary>
    /// The reference install root (containing <c>GameData</c>/<c>Physics.cfg</c>/<c>PartDatabase.cfg</c>
    /// directly), derived from <c>KspCorpus</c>'s discovery — never hardcoded, per CLAUDE.md. Returns
    /// <c>null</c> when no install is present on this machine (corpus-backed tests return early then).
    /// </summary>
    private static string? ReferenceInstallRoot
    {
        get
        {
            var dataDir = Periapsis.Data.Tests.KspCorpus.KspDataDirectory;
            if (dataDir is null)
                return null;

            // KspDataDirectory is either <install>/KSP_x64_Data or <install> itself.
            foreach (var candidate in new[] { dataDir, Path.GetDirectoryName(dataDir) })
            {
                if (string.IsNullOrEmpty(candidate))
                    continue;
                if (File.Exists(Path.Combine(candidate!, "Physics.cfg")) &&
                    File.Exists(Path.Combine(candidate!, "PartDatabase.cfg")))
                    return candidate;
            }

            return null;
        }
    }
    private const string InlineBodiesWithAtmosphere = """
        BODY
        {
            id = 1
            name = Sun
            mu = 1.32712440018e20
            radius = 261600000
            soi = 1000000000000
            parent = 0
        }
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 1
            rotPeriod = 21600
            atmRho0 = 1.225
            atmScaleHeight = 8500
            atmTop = 70000
        }
        BODY
        {
            id = 3
            name = Moon
            mu = 4.9048695e12
            radius = 200000
            soi = 1300000
            parent = 2
            semiMajorAxis = 6000000
        }
        """;

    [Fact]
    public void Demo_body_2_builds_atmosphere_from_catalogue()
    {
        var cat = BodyCatalogueConfig.Parse(InlineBodiesWithAtmosphere);
        Assert.True(cat.Atmospheres.TryGetValue(2, out var atm));
        Assert.True(atm.SeaLevelDensity > 0);
        Assert.True(atm.ScaleHeight > 0);
        Assert.True(atm.TopAltitude > 0);
        // 15 km is well inside atmTop=70 km
        var sample = atm.SampleRadialDistance(atm.BodyRadius + 15_000);
        Assert.True(sample.Density > 0);
        // 200 km above top → vacuum
        var high = atm.SampleRadialDistance(atm.BodyRadius + 200_000);
        Assert.Equal(0, high.Density, precision: 12);
    }

    [Fact]
    public void Atmosphere_is_configured_only_with_the_flag_and_is_zero_above_its_top()
    {
        // 15 km, inside the atmosphere: the flag configures it, the vacuum run has none.
        const double lowAlt = 15_000;
        var vacuum = HeadlessSession.Create(
            bodiesConfigText: InlineBodiesWithAtmosphere,
            preferDemoCraft: false,
            physicsMode: false,
            burnSeconds: 0,
            enableHandoff: false,
            useAtmosphere: false,
            altitudeAboveSurface: lowAlt);
        var aero = HeadlessSession.Create(
            bodiesConfigText: InlineBodiesWithAtmosphere,
            preferDemoCraft: false,
            physicsMode: false,
            burnSeconds: 0,
            enableHandoff: false,
            useAtmosphere: true,
            altitudeAboveSurface: lowAlt);
        Assert.NotNull(aero.Atmosphere);
        Assert.Null(vacuum.Atmosphere);
        Assert.NotNull(aero.Aero);
        Assert.True(aero.Atmosphere!.Value.SeaLevelDensity > 0);

        // Without the flag and no atmosphere asked for, a physics session is vacuum too.
        var defaultFlag = HeadlessSession.Create(
            bodiesConfigText: InlineBodiesWithAtmosphere,
            preferDemoCraft: false, physicsMode: false, burnSeconds: 0, enableHandoff: false);
        Assert.Null(defaultFlag.Atmosphere);

        // At 200 km (above atmTop=70 km) the density is zero.
        const double highAlt = 200_000;
        var high = HeadlessSession.Create(
            bodiesConfigText: InlineBodiesWithAtmosphere,
            preferDemoCraft: false, physicsMode: false, burnSeconds: 0,
            enableHandoff: false, useAtmosphere: true, altitudeAboveSurface: highAlt);
        Assert.True(high.Atmosphere.HasValue);
        var sampleAlt = high.Atmosphere!.Value.SampleRadialDistance(
            high.Atmosphere.Value.BodyRadius + highAlt);
        Assert.Equal(0, sampleAlt.Density, precision: 12);
    }

    [Fact]
    public void Atmosphere_without_atm_fields_throws()
    {
        // Body id 1 (star) has no atmosphere in catalogue
        var ex = Assert.Throws<InvalidOperationException>(() =>
            HeadlessSession.Create(
                bodiesConfigText: InlineBodiesWithAtmosphere,
                bodyId: 1,
                preferDemoCraft: false,
                physicsMode: false,
                useAtmosphere: true));
        Assert.Contains("atmosphere", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // --- Block 6: --drag-cube-probe / --lift-surface-probe standalone diagnostics ------------------

    [Fact]
    public void DragCubeAndLiftSurfaceProbes_without_install_fail_with_usage_error()
    {
        var settings = NewTempSettingsPath();
        try
        {
            var (dragCode, _, dragErr) = RunMain(
                "--demo-only",
                "--drag-cube-probe", "Some/part", "Default", "0,0,-1", "0.3", "1.225",
                "--steps", "0", "--no-status",
                "--settings-path", settings);
            Assert.Equal(2, dragCode);
            Assert.Contains("--install", dragErr);

            var (liftCode, _, liftErr) = RunMain(
                "--demo-only",
                "--lift-surface-probe", "Default", "10", "100", "0.3", "1.225", "1.0",
                "--steps", "0", "--no-status",
                "--settings-path", settings);
            Assert.Equal(2, liftCode);
            Assert.Contains("--install", liftErr);
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Corpus-backed: probes a real cube out of the reference install's <c>PartDatabase.cfg</c> with
    /// airflow straight along -Z (part frame). Returns early (no assertion) when no install is present,
    /// per <c>KspCorpus</c>'s convention. The force must be finite and antiparallel to the airflow
    /// (positive Z, opposing the -Z velocity), and the reported speed must equal the velocity token's
    /// magnitude (per this probe's speed-from-velocity-magnitude convention).
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void DragCubeProbe_produces_plausible_force_for_a_real_part()
    {
        var installRoot = ReferenceInstallRoot;
        if (installRoot is null)
            return;

        var partDbPath = Path.Combine(installRoot, "PartDatabase.cfg");
        var cubes = Periapsis.Data.Parts.DragCubeSet.ParseFile(partDbPath);
        var part = cubes.Parts.First(p => p.ByLabel.ContainsKey("Default"));

        var settings = NewTempSettingsPath();
        try
        {
            var (code, stdout, stderr) = RunMain(
                "--install", installRoot,
                "--drag-cube-probe", part.Url, "Default", "0,0,-1", "0.3", "1.225",
                "--steps", "0", "--no-status",
                "--settings-path", settings);

            Assert.Equal(0, code);
            Assert.Contains("drag-cube-probe:", stdout);
            Assert.Contains("speed=1", stdout); // |(0,0,-1)| == 1

            var force = ExtractVector(stdout, "force");
            Assert.False(double.IsNaN(force.Z) || double.IsInfinity(force.Z), stderr);
            // Airflow along -Z: drag opposes it, so the force's Z component must be >= 0.
            Assert.True(force.Z >= 0, $"expected force.Z >= 0 opposing -Z airflow, got {force.Z}. stdout: {stdout}");
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Corpus-backed: probes the real <c>Default</c> <c>LIFTING_SURFACE_CURVES</c> set at a positive
    /// angle of attack. Returns early (no assertion) when no install is present.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void LiftSurfaceProbe_produces_plausible_lift_for_the_default_curve_set()
    {
        var installRoot = ReferenceInstallRoot;
        if (installRoot is null)
            return;

        var settings = NewTempSettingsPath();
        try
        {
            var (code, stdout, stderr) = RunMain(
                "--install", installRoot,
                "--lift-surface-probe", "Default", "10", "100", "0.3", "1.225", "1.0",
                "--steps", "0", "--no-status",
                "--settings-path", settings);

            Assert.Equal(0, code);
            Assert.Contains("lift-surface-probe:", stdout);

            var lift = ExtractScalar(stdout, "lift");
            Assert.False(double.IsNaN(lift) || double.IsInfinity(lift), stderr);
            // Default set's Cl(sin AoA) is monotone non-negative from 0; a positive AoA must not
            // produce negative lift.
            Assert.True(lift >= 0, $"expected lift >= 0 at +10 deg AoA, got {lift}. stdout: {stdout}");
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void LiftSurfaceProbe_unknown_curve_set_fails_with_usage_error()
    {
        var installRoot = ReferenceInstallRoot;
        if (installRoot is null)
            return;

        var settings = NewTempSettingsPath();
        try
        {
            var (code, _, err) = RunMain(
                "--install", installRoot,
                "--lift-surface-probe", "NoSuchSet", "10", "100", "0.3", "1.225", "1.0",
                "--steps", "0", "--no-status",
                "--settings-path", settings);

            Assert.Equal(2, code);
            Assert.Contains("NoSuchSet", err);
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
        }
    }

    private static (double X, double Y, double Z) ExtractVector(string stdout, string label)
    {
        var match = Regex.Match(stdout, label + @"=\(([^,]+),([^,]+),([^)]+)\)");
        Assert.True(match.Success, $"could not find '{label}=(...)' in: {stdout}");
        return (
            double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static double ExtractScalar(string stdout, string label)
    {
        var match = Regex.Match(stdout, label + @"=(-?[0-9.eE+-]+)");
        Assert.True(match.Success, $"could not find '{label}=...' in: {stdout}");
        return double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
