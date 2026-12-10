// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using System.Linq;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Config;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 338: a craft put on another body by the debug window reads and drives as it does at home (speed, climb rate, heading, height over the terrain).</summary>
public class BodyReadouts338Tests
{
    private readonly ITestOutputHelper _out;
    public BodyReadouts338Tests(ITestOutputHelper o) => _out = o;

    private static string Bodies(string moonRotation) =>
        "BODY\n{\nid = 2\nname = Earth\nmu = 3.5316e12\nradius = 600000\nsoi = 84159286\nparent = 0\nrotPeriod = 21600\n}\n"
        + "BODY\n{\nid = 3\nname = Moon\nmu = 6.5138398e10\nradius = 200000\nsoi = 2429559\nparent = 2\nsemiMajorAxis = 12000000\n" + moonRotation + "\n}\n";

    [Theory]
    [InlineData("")]
    [InlineData("rotPeriod = 138984")]
    public void A_rover_debug_landed_on_the_moon_drives_and_the_hud_reads_it(string moonRotation)
    {
        var catalogue = PartCatalogue.FromText(WheelSpeed333Tests.PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-338-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var craftPath = Path.Combine(dir, "rover.craft");
            File.WriteAllText(craftPath, WheelSpeed333Tests.RoverCraft);
            var session = DemoFreePlaySession.Create(
                bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: Bodies(moonRotation), spawnOnPad: false,
                elevationSampler: null, externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities);
            session.UnlimitedPropellant = true;
            Assert.True(session.DebugLandOnSurface(3, 10.0, 20.0, out var message), message);
            for (var i = 0; i < 150; i++)
                session.Step(0.02, warpRate: 1.0);
            Assert.True(session.TryPrimaryPhys(out _, out var body));
            Assert.Equal(3, body.Id);
            Assert.True(session.IsLanded);
            Assert.True(session.IsDrivable);
            var rest = session.BuildFlightHudSnapshot()!.Value;
            _out.WriteLine($"at rest: surface {rest.SurfaceSpeedMetresPerSecond:F3}, vertical {rest.VerticalSpeedMetresPerSecond:F3}, above terrain {rest.AboveTerrainMetres:F2}, heading {rest.HeadingDegrees:F1}, lat {rest.LatitudeDegrees:F3}");
            Assert.InRange(rest.SurfaceSpeedMetresPerSecond, 0.0, 0.2);

            double peak = 0;
            FlightHudSnapshot hud = rest;
            for (var i = 0; i < 25 * 50; i++)
            {
                session.SetControls(session.CurrentControls with { Throttle = 1.0, PitchRate = 0 });
                session.Step(0.02, warpRate: 1.0);
                if (i % 50 == 0)
                {
                    hud = session.BuildFlightHudSnapshot()!.Value;
                    peak = System.Math.Max(peak, hud.SurfaceSpeedMetresPerSecond);
                }
            }
            session.TryGetPrimaryViewSpeed(out var viewSpeed, out _);
            _out.WriteLine($"driving: HUD surface {hud.SurfaceSpeedMetresPerSecond:F2} (peak {peak:F2}), view speed {viewSpeed:F2}, vertical {hud.VerticalSpeedMetresPerSecond:F3}, above terrain {hud.AboveTerrainMetres:F2}, heading {hud.HeadingDegrees:F1}, orbital {hud.OrbitalSpeedMetresPerSecond:F1}");
            Assert.True(session.IsLanded);
            Assert.False(session.IsCrashed);
            Assert.True(viewSpeed > 3.0, $"the rover must move on the moon (view speed {viewSpeed:F2})");
            Assert.True(hud.SurfaceSpeedMetresPerSecond > 3.0, $"the HUD surface speed must read the motion ({hud.SurfaceSpeedMetresPerSecond:F2})");
            Assert.InRange(System.Math.Abs(hud.VerticalSpeedMetresPerSecond), 0.0, 1.0);
            Assert.InRange(hud.AboveTerrainMetres, -0.5, 5.0);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
