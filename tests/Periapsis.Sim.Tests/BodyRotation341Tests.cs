// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Config;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 341: a body with a rotation period spins in the sim and in the drawing, and what stands on it turns with it.</summary>
public class BodyRotation341Tests
{
    private readonly ITestOutputHelper _out;
    public BodyRotation341Tests(ITestOutputHelper o) => _out = o;

    private static string Bodies(double moonPeriod) =>
        "BODY\n{\nid = 2\nname = Earth\nmu = 3.5316e12\nradius = 600000\nsoi = 84159286\nparent = 0\nrotPeriod = 21600\n}\n"
        + "BODY\n{\nid = 3\nname = Moon\nmu = 6.5138398e10\nradius = 200000\nsoi = 2429559\nparent = 2\nsemiMajorAxis = 12000000\nrotPeriod = " + moonPeriod.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n}\n";

    private static DemoFreePlaySession Landed(double moonPeriod, string dir)
    {
        var catalogue = PartCatalogue.FromText(WheelSpeed333Tests.PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var craftPath = Path.Combine(dir, "rover.craft");
        File.WriteAllText(craftPath, WheelSpeed333Tests.RoverCraft);
        var session = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: Bodies(moonPeriod), spawnOnPad: false,
            elevationSampler: null, externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities);
        Assert.True(session.DebugLandOnSurface(3, 25.0, 40.0, out var message), message);
        for (var i = 0; i < 150; i++)
            session.Step(0.02, warpRate: 1.0);
        return session;
    }

    private static (Periapsis.Sim.Math.Vec3 BodyFixed, double Surface, double Inertial) Read(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out var body);
        var fixedPosition = BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(session.UniversalTime));
        var surface = (phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod)).Magnitude;
        return (fixedPosition, surface, phys.Velocity.Magnitude);
    }

    [Theory]
    [InlineData(3600.0)]
    [InlineData(138984.0)]
    public void A_landed_rover_turns_with_a_spinning_moon_and_stays_where_it_is(double period)
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-341-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var session = Landed(period, dir);
            Assert.True(session.IsLanded);
            // A fast spin tilts the effective down (a 7 degree slope at this latitude for 3600 s), so a free-wheeling rover would roll away like it does on any hill: park it.
            session.SetControls(session.CurrentControls with { Brake = 1.0 });
            for (var i = 0; i < 50; i++)
                session.Step(0.02, warpRate: 1.0);
            var start = Read(session);
            var expectedInertial = 2 * System.Math.PI / period * 200000.0 * System.Math.Cos(25.0 * System.Math.PI / 180.0);
            for (var i = 0; i < 3000; i++)
            {
                session.SetControls(session.CurrentControls with { Brake = 1.0 });
                session.Step(0.02, warpRate: 1.0);
            }
            var end = Read(session);
            var drift = (end.BodyFixed - start.BodyFixed).Magnitude;
            _out.WriteLine($"period {period}: surface speed {end.Surface:F4} m/s, inertial speed {end.Inertial:F2} (surface rotation {expectedInertial:F2}), body-fixed drift over 60 s {drift:F3} m, landed {session.IsLanded}");
            Assert.True(session.IsLanded);
            Assert.False(session.IsCrashed);
            Assert.InRange(end.Surface, 0.0, 0.15);
            Assert.InRange(end.Inertial, expectedInertial * 0.97, expectedInertial * 1.03 + 0.15);
            Assert.True(drift < 0.5, $"drift {drift:F3} m");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_landed_rover_stays_put_under_time_warp_on_a_spinning_moon_and_the_drawn_moon_turns_by_its_period()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-341-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var session = Landed(3600.0, dir);
            var start = Read(session);
            for (var i = 0; i < 400; i++)
                session.Step(0.02, warpRate: 100.0);
            var end = Read(session);
            var drift = (end.BodyFixed - start.BodyFixed).Magnitude;
            _out.WriteLine($"warp 100x, 800 s: body-fixed drift {drift:F3} m, surface speed {end.Surface:F4}, landed {session.IsLanded}");
            Assert.True(session.IsLanded);
            Assert.False(session.IsCrashed);
            Assert.True(drift < 1.0, $"drift {drift:F3} m");

            // Merged from The_drawn_body_turns_by_its_period: the drawn moon turns by its period on the same session.
            double Angle() => session.CaptureFrame().Bodies.First(b => b.Id == 3).RotationAngle;
            var a0 = Angle();
            for (var i = 0; i < 500; i++)
                session.Step(0.02, warpRate: 1.0);
            var delta = Angle() - a0;
            var expected = 2 * System.Math.PI * 10.0 / 3600.0;
            _out.WriteLine($"drawn rotation over 10 s: {delta:F6} rad, expected {expected:F6}");
            Assert.InRange(delta, expected * 0.999, expected * 1.001);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Rotation_periods_come_from_one_sourced_table()
    {
        // Plan 667: the table is empty (the home body's sidereal day is derived from the install's flags); a row still wins when one is added.
        foreach (var row in StockBodyConfigGenerator.RotationPeriods)
        {
            Assert.False(string.IsNullOrWhiteSpace(row.Source), row.BodyName + " has no source");
            Assert.True(row.PeriodSeconds > 0);
            Assert.Equal(row.PeriodSeconds, StockBodyConfigGenerator.RotationPeriodSeconds(row.BodyName));
        }
        Assert.Null(StockBodyConfigGenerator.RotationPeriodSeconds("no such body"));
    }
}
