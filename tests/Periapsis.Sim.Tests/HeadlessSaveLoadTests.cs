// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Headless;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Tests;

public class HeadlessSaveLoadTests
{
    private const string InlineBodies = """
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
    public void Save_writes_flightstate_with_vessel()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "demo-flight.cfg");

        try
        {
            var session = HeadlessSession.Create(
                bodiesConfigText: InlineBodies,
                preferDemoCraft: false,
                altitudeAboveSurface: 200_000);
            session.Step(1.0);
            session.Step(1.0);
            var ut = session.CurrentUniversalTime;
            var a0 = session.CurrentElements!.Value.SemiMajorAxis;

            session.SaveFlightState(path);
            Assert.True(File.Exists(path));

            var text = File.ReadAllText(path);
            Assert.Contains("FLIGHTSTATE", text);
            Assert.Contains("VESSEL", text);
            Assert.Contains("ORBIT", text);

            var file = ConfigParser.Parse(text).File!;
            var fs = file.Nodes.First(n => n.Name == "FLIGHTSTATE");
            var utStr = fs.GetValues("UT")[0];
            Assert.True(double.TryParse(utStr, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var utFile));
            Assert.Equal(ut, utFile, precision: 6);

            var vessels = FlightSave.FindVessels(text);
            Assert.Single(vessels);

            // SMA preserved in elements
            Assert.Equal(a0, vessels[0].Orbit.SemiMajorAxis, precision: 3);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Save_two_vessels()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-save2-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "two.cfg");
        try
        {
            var session = HeadlessSession.Create(
                bodiesConfigText: InlineBodies,
                preferDemoCraft: false,
                altitudeAboveSurface: 200_000,
                targetAlt: 200_000,
                targetPhaseDeg: 20);
            Assert.Equal(2, session.VesselCount);
            session.Step(1.0);
            session.SaveFlightState(path);

            var vessels = FlightSave.FindVessels(File.ReadAllText(path));
            Assert.Equal(2, vessels.Count);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Save_load_round_trip_sma_and_count()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-rt-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "rt.cfg");
        try
        {
            var original = HeadlessSession.Create(
                bodiesConfigText: InlineBodies,
                preferDemoCraft: false,
                altitudeAboveSurface: 200_000,
                targetAlt: 250_000,
                targetPhaseDeg: 15);
            original.Step(2.0);
            var n0 = original.VesselCount;
            var a0 = original.CurrentElements!.Value.SemiMajorAxis;
            original.SaveFlightState(path);

            var loaded = HeadlessSession.Create(
                bodiesConfigText: InlineBodies,
                loadPath: path,
                preferDemoCraft: false);
            Assert.Equal(n0, loaded.VesselCount);
            Assert.Equal(a0, loaded.CurrentElements!.Value.SemiMajorAxis, precision: 3);
            Assert.NotNull(loaded.LoadSource);

            loaded.Step(1.0);
            Assert.True(loaded.CurrentUniversalTime > 0);
            if (loaded.VesselCount >= 2)
            {
                var m = loaded.SampleRelativeMetrics();
                Assert.NotNull(m);
                Assert.True(m!.Value.Distance >= 0);
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Load_missing_file_throws()
    {
        Assert.Throws<FileNotFoundException>(() =>
            HeadlessSession.Create(loadPath: Path.Combine(TestTemp.Root, "no-such-periapsis-save.cfg")));
    }

    [Fact]
    public void Load_plus_physics_or_craft_throws()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-lp-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "x.cfg");
        try
        {
            var s = HeadlessSession.Create(
                bodiesConfigText: InlineBodies,
                preferDemoCraft: false);
            s.SaveFlightState(path);
            Assert.Throws<InvalidOperationException>(() =>
                HeadlessSession.Create(
                    bodiesConfigText: InlineBodies,
                    loadPath: path,
                    physicsMode: true,
                    burnSeconds: 0));
            Assert.Throws<InvalidOperationException>(() =>
                HeadlessSession.Create(
                    bodiesConfigText: InlineBodies,
                    loadPath: path,
                    craftPath: "some-craft.craft"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Save_after_dock_writes_one_vessel()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-docksave-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "docked.cfg");
        try
        {
            var session = HeadlessSession.Create(
                bodiesConfigText: InlineBodies,
                preferDemoCraft: false,
                altitudeAboveSurface: 200_000,
                targetAlt: 200_000,
                targetPhaseDeg: 0,
                tryDock: true,
                dockDistance: 1000);
            session.Step(1.0);
            Assert.True(session.DockSucceeded);
            Assert.Equal(1, session.VesselCount);
            session.SaveFlightState(path);
            Assert.Single(FlightSave.FindVessels(File.ReadAllText(path)));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }
}
