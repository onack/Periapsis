// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using System.Linq;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 341: the install's own four-wheel rover on the real terrain of the home body and its moon: how many wheels touch, and how far each spring is compressed, at rest and while driving.</summary>
public class RoverSuspension341Tests
{
    private readonly ITestOutputHelper _out;
    public RoverSuspension341Tests(ITestOutputHelper o) => _out = o;

    public sealed record Report(string Place, double RestFourPct, double RestMinCompression, double RestMaxCompression, double DriveFourPct, double DriveAtLeastThreePct,
        double DriveMinCompression, double DriveMaxCompression, double[] MeanCompressionPerWheel, double[] ContactPctPerWheel, double Speed, bool BottomedAny);

    public static Report? Measure(string place, int? bodyIndexOffset, double lat, double lon, double driveSeconds = 12, bool log = false, ITestOutputHelper? output = null)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var craft = Path.Combine(root, "Ships", "SPH", "Prospector Rover.craft");
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = craft, Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = false, AltitudeMetres = 100_000,
        });
        var session = result.Session;
        var home = result.BodyId;
        var target = home;
        if (bodyIndexOffset is int)
            target = session.DebugBodies().First(b => b.ParentId == home).Id;
        Assert.True(session.DebugLandOnSurface(target, lat, lon, out var message), message);
        session.UnlimitedPropellant = true;

        var wheels = 0;
        double[] sum = new double[8]; int[] contactSteps = new int[8]; var steps = 0;
        double restMin = 1e9, restMax = -1, driveMin = 1e9, driveMax = -1;
        int restFour = 0, restSteps = 0, driveFour = 0, driveThree = 0, driveSteps = 0; var bottomed = false;
        void Sample(ref int four, ref int three, ref double min, ref double max, bool collect)
        {
            var r = session.ContactReadouts.Where(c => c.Kind != Periapsis.Data.Parts.WheelKind.Leg).ToArray();
            wheels = r.Length;
            var n = r.Count(c => c.InContact);
            if (n >= wheels && wheels > 0) four++;
            if (n >= wheels - 1) three++;
            for (var i = 0; i < r.Length; i++)
            {
                if (r[i].InContact) { min = System.Math.Min(min, r[i].CompressionMetres); max = System.Math.Max(max, r[i].CompressionMetres); }
                if (collect) { sum[i] += r[i].CompressionMetres; if (r[i].InContact) contactSteps[i]++; }
                if (r[i].BottomedOut) bottomed = true;
            }
        }
        int dummy = 0;
        for (var i = 0; i < 200; i++)
        {
            session.Step(0.02, warpRate: 1.0);
            if (i >= 100) { restSteps++; Sample(ref restFour, ref dummy, ref restMin, ref restMax, false); }
        }
        for (var i = 0; i * 0.02 < driveSeconds; i++)
        {
            session.SetControls(session.CurrentControls with { Throttle = 1.0, PitchRate = 0 });
            session.Step(0.02, warpRate: 1.0);
            steps++; driveSteps++;
            Sample(ref driveFour, ref driveThree, ref driveMin, ref driveMax, true);
            if (log && output != null && i % 25 == 0)
            {
                session.TryGetPrimaryViewSpeed(out var sp, out _);
                var rd = session.ContactReadouts.Where(c => c.Kind != Periapsis.Data.Parts.WheelKind.Leg).ToArray();
                session.TryPrimaryPhys(out var ph, out _);
                output.WriteLine(string.Format(CultureInfo.InvariantCulture, "t {0,5:F1} v {1,5:F1} pitch {2,6:F1} deg  wheels {3}  hull {4}", i * 0.02, sp,
                    System.Math.Asin(System.Math.Clamp(Periapsis.Sim.Math.Vec3.Dot(session.EffectiveAttitude.Rotate(-Periapsis.Sim.Math.Vec3.UnitY), ph.Position.Normalized), -1, 1)) * 180 / System.Math.PI,
                    string.Join(" ", rd.Select(c => c.InContact ? c.CompressionMetres.ToString("F3", CultureInfo.InvariantCulture) : "air")), session.LastContactSummary.HullContactCount));
            }
        }
        session.TryGetPrimaryViewSpeed(out var speed, out _);
        var report = new Report(place, 100.0 * restFour / System.Math.Max(1, restSteps), restMin, restMax, 100.0 * driveFour / System.Math.Max(1, driveSteps),
            100.0 * driveThree / System.Math.Max(1, driveSteps), driveMin, driveMax,
            sum.Take(wheels).Select(s => s / System.Math.Max(1, steps)).ToArray(), contactSteps.Take(wheels).Select(c => 100.0 * c / System.Math.Max(1, steps)).ToArray(), speed, bottomed);
        var ci = CultureInfo.InvariantCulture;
        output?.WriteLine(string.Format(ci,
            "{0}: wheels {1}; rest: 4 in contact {2:F0}% compression {3:F4}..{4:F4} m; driving {5:F0} s: 4 in contact {6:F1}%, >=3 {7:F1}%, compression {8:F4}..{9:F4} m, mean per wheel [{10}] m, contact per wheel [{11}]%, speed {12:F1} m/s, bottomed {13}, landed {14}, crashed {15}",
            place, wheels, report.RestFourPct, restMin, restMax, driveSeconds, report.DriveFourPct, report.DriveAtLeastThreePct, driveMin, driveMax,
            string.Join(" ", report.MeanCompressionPerWheel.Select(v => v.ToString("F4", ci))), string.Join(" ", report.ContactPctPerWheel.Select(v => v.ToString("F0", ci))),
            speed, bottomed, session.IsLanded, session.IsCrashed));
        return report;
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData("moon 45,-60", true, 45.0, -60.0)]
    [InlineData("home -0.5,-74.7", false, -0.5, -74.7)]
    public void Report_rover_contacts(string place, bool moon, double lat, double lon)
    {
        var r = Measure(place, moon ? 1 : null, lat, lon, 12, log: false, output: _out);
        Assert.NotNull(r);
        Assert.True(r.RestFourPct > 99.0, $"{place}: all four wheels touch {r.RestFourPct:F1}% of the time at rest");
        Assert.True(r.DriveFourPct > 95.0, $"{place}: all four wheels touch {r.DriveFourPct:F1}% of the time while driving");
        Assert.False(r.BottomedAny, place + ": a suspension bottomed out");
    }

    private static double[] WheelSpins(DemoFreePlaySession session) =>
        session.CaptureFrame().Vessels[0].Parts!.Where(p => p.PartName.StartsWith("roverWheel")).OrderBy(p => p.PartInstanceId).Select(p => p.WheelSpinAngleRadians).ToArray();

    /// <summary>Plan 341: every wheel of the rover spins, each by about the distance rolled over its radius, on the moon and at home.</summary>
    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData(true, 10.0, 20.0)]
    [InlineData(false, -0.5, -74.7)]
    public void Every_wheel_spins_with_the_ground(bool moon, double lat, double lon)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "SPH", "Prospector Rover.craft"), Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), AltitudeMetres = 100_000,
        });
        var session = result.Session;
        var target = moon ? session.DebugBodies().First(b => b.ParentId == result.BodyId).Id : result.BodyId;
        Assert.True(session.DebugLandOnSurface(target, lat, lon, out var message), message);
        session.UnlimitedPropellant = true;
        for (var i = 0; i < 100; i++)
            session.Step(0.02, warpRate: 1.0);
        for (var i = 0; i < 250; i++)
        {
            session.SetControls(session.CurrentControls with { Throttle = 1.0, PitchRate = 0 });
            session.Step(0.02, warpRate: 1.0);
        }
        var before = WheelSpins(session);
        var distance = 0.0;
        for (var i = 0; i < 250; i++)
        {
            session.SetControls(session.CurrentControls with { Throttle = 1.0, PitchRate = 0 });
            session.Step(0.02, warpRate: 1.0);
            session.TryGetPrimaryViewSpeed(out var speed, out _);
            distance += speed * 0.02;
        }
        var after = WheelSpins(session);
        var radius = session.ContactReadouts.First(c => c.Kind != Periapsis.Data.Parts.WheelKind.Leg).RadiusMetres;
        var expected = distance / radius;
        var advances = after.Select((a, i) => System.Math.Abs(a - before[i])).ToArray();
        _out.WriteLine($"{(moon ? "moon" : "home")} {lat},{lon}: distance/radius {expected:F2} rad; wheel advances [{string.Join(" ", advances.Select(a => a.ToString("F2", CultureInfo.InvariantCulture)))}]");
        Assert.Equal(4, advances.Length);
        foreach (var a in advances)
            Assert.InRange(a, expected * 0.85, expected * 1.15);
    }

    [Fact]
    public void A_wheel_in_the_air_coasts_down_and_one_in_contact_follows_the_ground()
    {
        var rate = 20.0;
        for (var i = 0; i < 50; i++)
            rate = Periapsis.Sim.Physics.WheelSpin.Advance(rate, 0.0, false, 0.02);
        Assert.InRange(rate, 15.0, 16.5);            // one second in the air: slowed a little, not stopped
        for (var i = 0; i < 100; i++)
            rate = Periapsis.Sim.Physics.WheelSpin.Advance(rate, 5.0, true, 0.02);
        Assert.InRange(rate, 4.99, 5.01);            // two seconds on the ground: at the ground's rate
        Assert.Equal(7.0, Periapsis.Sim.Physics.WheelSpin.Advance(7.0, 3.0, true, 0.0), 12);
    }

    [Theory]
    [InlineData(28.0, 0.2)]
    [InlineData(144.0, 0.1)]
    public void A_wheel_sags_by_a_fixed_share_of_its_travel_at_the_weight_it_carries(double springRatio, double travel)
    {
        const double mass = 250.0, g = 1.62;
        var k = Periapsis.Sim.Physics.WheelSuspension.LoadSpringConstant(springRatio, mass, g, travel);
        var sag = mass * g / k;
        Assert.Equal(travel * Periapsis.Sim.Physics.WheelSuspension.SagConstant / springRatio, sag, 9);
        Assert.InRange(sag / travel, 0.04, 0.4);
    }

    [Fact]
    public void Drive_is_cut_as_the_leading_wheels_unload()
    {
        var spec = new Periapsis.Data.Parts.WheelSpec("w", 0.3, 28, 2, 0.2, 10, 1, 0, 30, true, Periapsis.Data.Parts.WheelKind.Motorized);
        Periapsis.Sim.Physics.ContactElement Make(double z) => Periapsis.Sim.Physics.ContactElement.FromSpec("w", spec,
            new Periapsis.Sim.Math.Vec3(0, -0.2, z), new Periapsis.Sim.Math.Vec3(0, -1, 0), Periapsis.Sim.Math.Vec3.UnitZ, 250);
        var elements = new[] { Make(1.2), Make(1.2), Make(-1.2), Make(-1.2) };
        Periapsis.Sim.Physics.ContactElementState[] States(double frontLoad, double rearLoad) => new[]
        {
            new Periapsis.Sim.Physics.ContactElementState(true, 0.02, 0.2, frontLoad, 0, Periapsis.Sim.Math.Vec3.UnitY, false, false, Periapsis.Sim.Math.Vec3.Zero),
            new Periapsis.Sim.Physics.ContactElementState(true, 0.02, 0.2, frontLoad, 0, Periapsis.Sim.Math.Vec3.UnitY, false, false, Periapsis.Sim.Math.Vec3.Zero),
            new Periapsis.Sim.Physics.ContactElementState(true, 0.08, 0.2, rearLoad, 0, Periapsis.Sim.Math.Vec3.UnitY, false, false, Periapsis.Sim.Math.Vec3.Zero),
            new Periapsis.Sim.Physics.ContactElementState(true, 0.08, 0.2, rearLoad, 0, Periapsis.Sim.Math.Vec3.UnitY, false, false, Periapsis.Sim.Math.Vec3.Zero),
        };
        Assert.Equal(1.0, Periapsis.Sim.Physics.GroundContactDynamics.TractionLimit(elements, States(500, 500), 1.0), 9);   // an even load: full drive
        Assert.Equal(1.0, Periapsis.Sim.Physics.GroundContactDynamics.TractionLimit(elements, States(100, 400), 1.0), 9);   // 20 % in front: still full
        Assert.InRange(Periapsis.Sim.Physics.GroundContactDynamics.TractionLimit(elements, States(50, 450), 1.0), 0.01, 0.99); // 10 %: partly cut
        Assert.Equal(0.0, Periapsis.Sim.Physics.GroundContactDynamics.TractionLimit(elements, States(0, 500), 1.0), 9);     // lifted: none
        Assert.Equal(1.0, Periapsis.Sim.Physics.GroundContactDynamics.TractionLimit(elements, States(0, 500), 0.0), 9);     // no throttle: nothing to cut
        // On a 45 degree slope the same unloaded front does not cut the drive: the weight has moved back by itself.
        Assert.True(Periapsis.Sim.Physics.GroundContactDynamics.TractionLimit(elements, States(30, 470), 1.0, 0.7071) > 0.5);
        // Reversing, the rear wheels lead.
        Assert.Equal(1.0, Periapsis.Sim.Physics.GroundContactDynamics.TractionLimit(elements, States(0, 500), -1.0), 9);
    }
}
