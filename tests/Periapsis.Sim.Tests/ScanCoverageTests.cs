// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Parts.Modules;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Scanning;
using Xunit.Abstractions;
using static Periapsis.Sim.Tests.ScanCoverageTests;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1402 (S1 and S3 of plan 1400): the generic scan coverage model on an analytic polar orbit (no install), and a flown synthetic scanner part. The numbers checked: the swath of the equator row after N orbits against
/// the analytic count, warp invariance, the altitude and light gates, the polar gap of an equatorial orbit, the small-body scale, save round trip, the electric draw, a stopped scanner.
/// </summary>
public class ScanCoverageTests
{
    private readonly ITestOutputHelper _out;

    public ScanCoverageTests(ITestOutputHelper output) => _out = output;

    internal const double Radius = 600_000.0, Mu = 3.5316e12, RotationPeriod = 21_600.0;
    private static readonly ScanBody Earth = new("Earth", Radius, 84_159_286.0);

    /// <summary>A scanner of fov 5 degrees, best altitude 100 km, working from 0 to 1000 km.</summary>
    private static readonly ScannerSpec Radar = new(ScanTypes.AltimetryLoRes, 5.0, 0.0, 1_000_000.0, 100_000.0, false, "RADAR", 1.0);

    internal static double Period(double altitude) => 2.0 * System.Math.PI * System.Math.Sqrt(System.Math.Pow(Radius + altitude, 3) / Mu);

    /// <summary>A circular orbit of the given inclination over a rotating body: the ground point below at time t (the node on the zero longitude at t = 0).</summary>
    private static Func<double, ScanSample?> Track(double altitude, double inclinationDegrees, Func<double, bool>? sunlit = null) => t =>
    {
        var inclination = inclinationDegrees * System.Math.PI / 180.0;
        var u = 2.0 * System.Math.PI * t / Period(altitude);
        var lat = System.Math.Asin(System.Math.Sin(inclination) * System.Math.Sin(u));
        var lonInertial = System.Math.Atan2(System.Math.Cos(inclination) * System.Math.Sin(u), System.Math.Cos(u));
        var lon = lonInertial - 2.0 * System.Math.PI * t / RotationPeriod;
        lon -= 2.0 * System.Math.PI * System.Math.Floor((lon + System.Math.PI) / (2.0 * System.Math.PI));
        return new ScanSample(lat * 180.0 / System.Math.PI, lon * 180.0 / System.Math.PI, altitude, sunlit?.Invoke(t) ?? true);
    };

    private static int EquatorRow(ScanCoverageStore store, int bit)
    {
        var map = store.Map("Earth", bit);
        var n = 0;
        for (var x = 0; x < ScanCoverage.Width; x++)
            if (map.IsCovered(x, 90) || map.IsCovered(x, 89))
                n++;
        return n;
    }

    private static ScanCoverageStore RunOrbits(double altitude, double inclination, int orbits, ScannerSpec spec, double stepSeconds, Func<double, bool>? sunlit = null)
    {
        var store = new ScanCoverageStore();
        var track = Track(altitude, inclination, sunlit);
        var end = orbits * Period(altitude);
        for (var t = 0.0; t < end; t += stepSeconds)
            ScanPass.Run(store, Earth, new[] { spec }, t, System.Math.Min(t + stepSeconds, end), Period(altitude) / 16.0, track);
        return store;
    }

    [Fact]
    public void A_polar_orbit_covers_the_swath_width_at_the_equator_per_pass()
    {
        // Half swath 5 degrees at the best altitude: a box of 11 cells across (the mod's -f..+f). Each orbit crosses the equator twice, 180 degrees apart, and the body turns 32 degrees under the next orbit,
        // so after 5 orbits the ten crossings are apart by more than a swath. The two equator rows are inside the box while the track is within 12 cells of latitude of them, which takes
        // 12 / (360 / period) seconds, and the body turns 360 / 21600 degrees a second under it: the strip is 11 + that drift + 1 (cell quantisation) cells wide.
        var drift = 12.0 / (360.0 / Period(100_000.0)) * 360.0 / RotationPeriod;
        var expected = 10.0 * (11.0 + drift + 1.0);
        var store = RunOrbits(100_000.0, 90.0, 5, Radar, 60.0);
        var row = EquatorRow(store, ScanTypes.AltimetryLoRes);
        _out.WriteLine($"equator row after 5 orbits: {row} cells (analytic {expected:F0}, drift {drift:F2} degrees); whole body {store.Percent("Earth", ScanTypes.AltimetryLoRes):F2}%");
        Assert.InRange(row, expected * 0.92, expected * 1.08);
    }

    [Fact]
    public void Coverage_does_not_depend_on_the_step_the_time_is_taken_in()
    {
        // The same five orbits taken in 1 s steps (1x), 60 s steps, and one single jump (a warp of the whole span): the ground track is stepped by angle.
        var fine = RunOrbits(100_000.0, 90.0, 5, Radar, 1.0).Percent("Earth", ScanTypes.AltimetryLoRes);
        var medium = RunOrbits(100_000.0, 90.0, 5, Radar, 600.0).Percent("Earth", ScanTypes.AltimetryLoRes);
        var whole = RunOrbits(100_000.0, 90.0, 5, Radar, 5 * Period(100_000.0) + 1.0).Percent("Earth", ScanTypes.AltimetryLoRes);
        _out.WriteLine($"coverage after 5 orbits: 1 s steps {fine:F3}%, 600 s steps {medium:F3}%, one jump {whole:F3}%");
        Assert.InRange(System.Math.Abs(fine - medium), 0.0, 0.5);
        Assert.InRange(System.Math.Abs(fine - whole), 0.0, 0.5);

        // A jump over many orbits is not mistaken for no movement: 12 orbits in one call, the aliasing guard splits the span by the orbit fraction,
        // so the coverage is what stepping through it gives, not that of a track that "returned" to its start.
        var jump = RunOrbits(100_000.0, 90.0, 12, Radar, 12 * Period(100_000.0) + 1.0).Percent("Earth", ScanTypes.AltimetryLoRes);
        var steps = RunOrbits(100_000.0, 90.0, 12, Radar, 30.0).Percent("Earth", ScanTypes.AltimetryLoRes);
        _out.WriteLine($"12 orbits: one jump {jump:F2}%, 30 s steps {steps:F2}%");
        Assert.InRange(System.Math.Abs(jump - steps), 0.0, 1.0);
        Assert.True(jump > 20.0);
    }

    [Fact]
    public void Nothing_is_sensed_outside_the_altitude_band_and_a_light_scanner_scans_the_day_side_only()
    {
        var capped = Radar with { MaxAlt = 250_000.0 };
        Assert.Equal(0.0, RunOrbits(300_000.0, 90.0, 3, capped, 60.0).Percent("Earth", ScanTypes.AltimetryLoRes), 9);
        Assert.True(RunOrbits(200_000.0, 90.0, 3, capped, 60.0).Percent("Earth", ScanTypes.AltimetryLoRes) > 5.0);
        var floored = Radar with { MinAlt = 150_000.0 };
        Assert.Equal(0.0, RunOrbits(100_000.0, 90.0, 3, floored, 60.0).Percent("Earth", ScanTypes.AltimetryLoRes), 9);

        var light = Radar with { RequireLight = true };
        var never = RunOrbits(100_000.0, 90.0, 5, light, 60.0, _ => false).Percent("Earth", ScanTypes.AltimetryLoRes);
        var always = RunOrbits(100_000.0, 90.0, 5, light, 60.0, _ => true).Percent("Earth", ScanTypes.AltimetryLoRes);
        // The ascending half of each orbit is lit, the descending half is dark: half the track.
        var half = RunOrbits(100_000.0, 90.0, 5, light, 60.0, t => System.Math.Sin(2.0 * System.Math.PI * t / Period(100_000.0)) >= 0.0).Percent("Earth", ScanTypes.AltimetryLoRes);
        _out.WriteLine($"light scanner: never lit {never:F2}%, half lit {half:F2}%, always lit {always:F2}%");
        Assert.Equal(0.0, never, 9);
        Assert.InRange(half / always, 0.4, 0.65);
    }

    [Fact]
    public void Below_the_best_altitude_the_swath_shrinks_in_proportion_and_a_small_body_is_covered_faster()
    {
        // 50 km under a best altitude of 100 km: fov 2.5, so 5 cells across instead of 11 (1 + 2 x 2, the rounded half cell of 0.5 goes down).
        var low = RunOrbits(50_000.0, 90.0, 5, Radar, 60.0);
        var row = EquatorRow(low, ScanTypes.AltimetryLoRes);
        var drift = 6.0 / (360.0 / Period(50_000.0)) * 360.0 / RotationPeriod;
        var expected = 10.0 * (5.0 + drift + 1.0);
        _out.WriteLine($"equator row at half the best altitude: {row} cells (analytic {expected:F0}; the full-altitude swath gives {10 * 13})");
        Assert.InRange(row, expected * 0.88, expected * 1.15);
        Assert.True(row < EquatorRow(RunOrbits(100_000.0, 90.0, 5, Radar, 60.0), ScanTypes.AltimetryLoRes) * 0.65);
        Assert.Equal(2.5, Radar.FovAt(50_000.0), 9);
        // A small body is covered faster by the root of its radius ratio (the fov is held to 20 degrees).
        var small = new ScanBody("Pebble", 200_000.0, 2_000_000.0);
        Assert.Equal(5.0 * System.Math.Sqrt(3.0), ScanPass.EffectiveFov(Radar, small, 100_000.0, true), 6);
        Assert.Equal(5.0, ScanPass.EffectiveFov(Radar, Earth, 100_000.0, true), 6);
        Assert.Equal(20.0, ScanPass.EffectiveFov(Radar with { Fov = 15.0 }, small, 100_000.0, true), 6);
        Assert.Equal(0.0, ScanPass.EffectiveFov(Radar, Earth, 2_000_000.0, true), 6);
    }

    [Fact]
    public void An_equatorial_orbit_leaves_the_poles_unscanned()
    {
        var store = RunOrbits(100_000.0, 0.0, 6, Radar, 60.0);
        var map = store.Map("Earth", ScanTypes.AltimetryLoRes);
        Assert.False(map.IsScanned(80.0, 10.0));
        Assert.False(map.IsScanned(-80.0, 100.0));
        var sum = 0;
        for (var x = 0; x < ScanCoverage.Width; x++)
            sum += map.IsCovered(x, 90) ? 1 : 0;
        Assert.Equal(ScanCoverage.Width, sum); // the equator row is entirely covered
        // 11 of 180 rows hold the track (the rows within 5 degrees of it).
        Assert.InRange(map.Count, 11 * 360 - 360, 11 * 360 + 360);
    }

    [Fact]
    public void A_scanner_of_several_bits_marks_all_of_them_and_percent_is_their_mean()
    {
        var store = new ScanCoverageStore();
        var both = Radar with { TypeBits = ScanTypes.Biome | ScanTypes.Anomaly };
        ScanPass.Mark(store, Earth, both, new ScanSample(0.0, 0.0, 100_000.0, true));
        Assert.True(store.IsScanned("Earth", ScanTypes.Biome | ScanTypes.Anomaly, 0.0, 0.0));
        Assert.False(store.IsScanned("Earth", ScanTypes.Biome | ScanTypes.VisualHiRes, 0.0, 0.0));
        var biome = store.Percent("Earth", ScanTypes.Biome);
        Assert.Equal(biome, store.Percent("Earth", ScanTypes.Anomaly), 9);
        Assert.Equal(biome / 2.0, store.Percent("Earth", ScanTypes.Biome | ScanTypes.VisualHiRes), 9);
        Assert.Equal(121.0 / 64800.0 * 100.0, biome, 9); // 11 x 11 cells
        Assert.Equal(0.0, store.Percent("Mars", ScanTypes.Biome), 9);
        Assert.Equal(ScanTypes.AltimetryLoRes | ScanTypes.AltimetryHiRes, ScanTypes.Parse("altimetry"));
        Assert.Equal(ScanTypes.ResourceHiRes, ScanTypes.Parse("ResourceHiRes"));
        Assert.Equal(0, ScanTypes.Parse("nonsense"));
        // Coverage round-trips through the scenario text; writing twice replaces, never duplicates.
        var saved = RunOrbits(100_000.0, 90.0, 3, Radar, 60.0);
        var scenario = new Periapsis.Data.Config.ConfigNode("SCENARIO");
        saved.WriteTo(scenario);
        saved.WriteTo(scenario);
        Assert.Single(scenario.Nodes);
        var back = ScanCoverageStore.ReadFrom(scenario);
        Assert.Equal(saved.Percent("Earth", ScanTypes.AltimetryLoRes), back.Percent("Earth", ScanTypes.AltimetryLoRes), 9);
        Assert.Equal(saved.Map("Earth", 1).Count, back.Map("Earth", 1).Count);
        Assert.True(back.IsScanned("Earth", ScanTypes.AltimetryLoRes, 0.0, 0.0) == saved.IsScanned("Earth", ScanTypes.AltimetryLoRes, 0.0, 0.0));
        Assert.Null(ScanCoverage.Decode("not base64!"));
    }

}

/// <summary>Plan 1402 (plan 2096: the scanner module is a test double, the mod port is gone): a synthetic scanner part flown in orbit for thousands of simulated seconds (the registry route, warp, save); slow tier, a few seconds each.</summary>
[Trait("Tier", "Slow")]
public class ScanCoverageFlightTests : IDisposable
{
    private readonly ITestOutputHelper _out;

    public ScanCoverageFlightTests(ITestOutputHelper output)
    {
        _out = output;
        ModuleBehaviourRegistry.Register(new FlightScannerDefinition());
    }

    public void Dispose() => ModuleBehaviourRegistry.Unregister(FlightScannerDefinition.ModuleName);

    private const string BodiesText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    private const string PartsText = """
        PART
        {
            name = demo.probe
            title = Demo Probe
            category = Pods
            mass = 0.05
            MODULE
            {
                name = ModuleCommand
                minimumCrew = 0
            }
            RESOURCE
            {
                name = ElectricCharge
                amount = 200000
                maxAmount = 200000
                flowMode = ALL_VESSEL
            }
        }
        PART
        {
            name = demo.scanner
            title = Demo Scanner
            mass = 0.1
            MODULE
            {
                name = TestFlightScanner
                sensorType = 1
                fov = 5
                min_alt = 0
                max_alt = 1000000
                best_alt = 100000
                requireLight = False
                scanName = RADAR
                RESOURCE
                {
                    name = ElectricCharge
                    rate = 2
                }
            }
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    private const string CraftText =
        "ship = Scan Test\nversion = periapsis-test\ntype = VAB\n"
        + "\nPART\n{\npart = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.scanner_2\n}\n"
        + "\nPART\n{\npart = demo.scanner_2\npos = 0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1\n}\n";

    private const string Scanner = "demo.scanner_2";

    private static DemoFreePlaySession Session(double altitude, double inclination)
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-1402-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "scan1402.craft");
        File.WriteAllText(craftPath, CraftText);
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: altitude, bodiesConfigText: BodiesText, spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        var r = Radius + altitude;
        var speed = System.Math.Sqrt(Mu / r);
        var i = inclination * System.Math.PI / 180.0;
        s.SetPrimaryPhysics(new PhysicsState(2, new Vec3(r, 0, 0), new Vec3(0, speed * System.Math.Cos(i), speed * System.Math.Sin(i)), s.UniversalTime, 1000.0));
        return s;
    }

    private static double Pool(DemoFreePlaySession s) =>
        s.PrimaryInventory!.Tanks.Where(t => t.Definition.Name == "ElectricCharge").Sum(t => t.Amount);

    private static void Run(DemoFreePlaySession s, double seconds, double rate)
    {
        // A step is sim seconds: one head frame (1/60 s of real time) at this warp rate.
        var dt = rate / 60.0;
        var steps = (int)System.Math.Round(seconds / dt);
        for (var k = 0; k < steps; k++)
            s.Step(dt, rate);
    }

    [Fact]
    public void A_scanner_part_in_orbit_covers_ground_the_same_at_1x_and_at_high_warp()
    {
        var span = Period(200_000.0) * 2.0;
        var a = Session(200_000.0, 90.0);
        Run(a, span, 1.0);
        var slow = a.ScanPercent("Earth", "AltimetryLoRes");

        var b = Session(200_000.0, 90.0);
        Run(b, span, 100.0);
        var fast = b.ScanPercent("Earth", ScanTypes.AltimetryLoRes);
        var c = Session(200_000.0, 90.0);
        Run(c, span, 1000.0);
        var faster = c.ScanPercent("Earth", ScanTypes.AltimetryLoRes);
        _out.WriteLine($"two orbits at 200 km: coverage at 1x {slow:F3}%, at 100x {fast:F3}%, at 1000x {faster:F3}%; UT after the runs {a.UniversalTime:F0}, {b.UniversalTime:F0}, {c.UniversalTime:F0}");
        Assert.True(slow > 1.0);
        Assert.InRange(System.Math.Abs(slow - fast), 0.0, 0.4);
        Assert.InRange(System.Math.Abs(slow - faster), 0.0, 0.6);
        // The cost of warp does not grow with it: the scan is not tied to the physics ticks.
    }

    [Fact]
    public void A_module_readout_stays_in_the_part_window_outside_the_modules_group_plan1697()
    {
        // Plan 1697: the Modules group holds the module name list only; the scanner's RADAR readout is an ordinary row, and the buttons are actions.
        var s = Session(200_000.0, 90.0);
        var vessel = DemoFreePlaySession.PrimaryVesselIndex;
        var id = s.World.Vessels[vessel].AssemblyParts!.First(p => p.PartName == "demo_scanner").PartInstanceId;
        var model = PartWindowModel.Build(s, s.GetPartInfo(vessel, id)!.Value);
        var radar = Assert.Single(model.Info, r => r.Key == "RADAR");
        Assert.Equal("", radar.Section);
        Assert.StartsWith("RADAR: ", radar.Text, System.StringComparison.Ordinal);
        Assert.DoesNotContain(model.Info, r => r.Section == PartWindowModel.ModulesSection);
    }

    [Fact]
    public void A_scanner_above_its_maximum_altitude_covers_nothing_and_says_so()
    {
        var s = Session(1_500_000.0, 90.0); // the part works up to 1000 km
        var id = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName == "demo_scanner").PartInstanceId;
        Run(s, 600.0, 10.0);
        Assert.Equal(0.0, s.ScanPercent("Earth", ScanTypes.AltimetryLoRes), 9);
        Assert.Contains(s.GetModuleStatuses(DemoFreePlaySession.PrimaryVesselIndex, id).SelectMany(m => m.Fields), f => f.Label == "RADAR" && f.Value == "Too high");
    }

    [Fact]
    public void The_coverage_is_saved_with_the_game_and_comes_back()
    {
        var s = Session(200_000.0, 90.0);
        Run(s, 1200.0, 10.0);
        var percent = s.ScanPercent("Earth", ScanTypes.AltimetryLoRes);
        Assert.True(percent > 0.5);
        s.PrepareWorldForSave();
        var text = s.World.ToFlightSaveText();
        Assert.Contains("SCANCOVERAGE", text);
        var loaded = Periapsis.Sim.World.World.FromFlightSave(text, s.World.Bodies);
        var fresh = Session(200_000.0, 90.0);
        fresh.LoadResourceScenario(loaded.ResourceScenario!);
        Assert.Equal(percent, fresh.ScanPercent("Earth", ScanTypes.AltimetryLoRes), 6);
    }

    [Fact]
    public void A_module_of_another_mod_registers_a_scanner_through_the_same_registry()
    {
        var def = new TestScannerDefinition();
        ModuleBehaviourRegistry.Register(def);
        try
        {
            var part = PartDefinition.Parse("PART\n{\n name = mod.scanner\n mass = 1\n MODULE\n {\n  name = OtherModScanner\n  width = 3\n }\n}");
            var specs = ScannerSpecs.Of(part);
            var (module, spec) = Assert.Single(specs);
            Assert.Equal("OtherModScanner", module);
            Assert.Equal(3.0, spec.Fov, 9);
            Assert.Equal(ScanTypes.VisualHiRes, spec.TypeBits);
        }
        finally
        {
            ModuleBehaviourRegistry.Unregister("OtherModScanner");
        }
    }

    /// <summary>
    /// Plan 2096: a scanner module for the flown fixture, with the keys and the readout the removed hand-written SCANsat port had (sensorType, fov, min_alt, max_alt, best_alt, scanName, an
    /// ElectricCharge RESOURCE rate), so the session's scan driver, the electric draw and the part window are still exercised through the generic registry.
    /// </summary>
    private sealed class FlightScannerDefinition : ScannerModuleDefinition
    {
        public const string ModuleName = "TestFlightScanner";

        public override string Name => ModuleName;

        public override ScannerSpec? ReadSpec(Periapsis.Data.Config.ConfigNode module)
        {
            var bits = (int)ModuleBehaviourRegistry.Number(module, "sensorType", 0.0);
            if (bits == 0)
                return null;
            var ec = 0.0;
            foreach (var child in module.Nodes)
                if (child.Name == "RESOURCE" && ModuleBehaviourRegistry.Text(child, "name") == "ElectricCharge")
                    ec += ModuleBehaviourRegistry.Number(child, "rate", 0.0);
            return new ScannerSpec(bits, ModuleBehaviourRegistry.Number(module, "fov", 3.0), ModuleBehaviourRegistry.Number(module, "min_alt", 5000.0),
                ModuleBehaviourRegistry.Number(module, "max_alt", 500000.0), ModuleBehaviourRegistry.Number(module, "best_alt", 250000.0),
                ModuleBehaviourRegistry.Bool(module, "requireLight", false), ModuleBehaviourRegistry.Text(module, "scanName") ?? "Scanner", ec);
        }

        public override IModuleBehaviour? Create(Periapsis.Data.Config.ConfigNode module) => ReadSpec(module) is { } spec ? new Instance(spec) : null;

        private sealed class Instance : IModuleBehaviour
        {
            private readonly ScannerSpec _spec;

            public Instance(ScannerSpec spec) => _spec = spec;

            public string ModuleName => FlightScannerDefinition.ModuleName;

            public IReadOnlyList<ModuleAction> Actions { get; } = Array.Empty<ModuleAction>();

            public ModuleStepOutput Step(IModuleStepContext c) =>
                _spec.EcRate > 0.0 && c.PoolCharge > 0.0 ? new ModuleStepOutput(EcDrawRate: _spec.EcRate) : ModuleStepOutput.None;

            public IReadOnlyList<ModuleField> Fields(IModuleStepContext c)
            {
                var status = c.Scan is null
                    ? "Scanning"
                    : _spec.Refusal(c.Scan.Altitude, c.Scan.Sunlit) switch { "no light" => "No light", "too low" => "Too low", "too high" => "Too high", _ => "Scanning" };
                return new[] { new ModuleField("Status", _spec.ScanName, status) };
            }

            public IReadOnlyList<FlagChange> Invoke(string actionId, IModuleStepContext c) => Array.Empty<FlagChange>();
        }
    }

    private sealed class TestScannerDefinition : ScannerModuleDefinition
    {
        public override string Name => "OtherModScanner";

        public override ScannerSpec? ReadSpec(Periapsis.Data.Config.ConfigNode module) =>
            new(ScanTypes.VisualHiRes, double.Parse(module.GetValues("width")[0], System.Globalization.CultureInfo.InvariantCulture), 0, 1e6, 1e5, false, "Other", 0);
    }

}
