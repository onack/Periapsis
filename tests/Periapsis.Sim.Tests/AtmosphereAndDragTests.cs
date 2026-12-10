// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Aero;
using Periapsis.Sim.Config;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class AtmosphereAndDragTests
{
    private static readonly AtmosphereSource Atm = AtmosphereSource.FromExponential(ExponentialAtmosphere.Create(
        seaLevelDensity: 1.225,
        scaleHeight: 8500,
        topAltitude: 100_000,
        bodyRadius: 6_000_000));

    private static readonly AeroProfile Aero = AeroProfile.Create(dragCoefficient: 1.0, referenceArea: 2.0);

    [Fact]
    public void Density_at_sea_level_and_top_and_below_the_surface_clamps_to_sea_level()
    {
        Assert.Equal(1.225, Atm.SampleAltitude(0).Density, precision: 12);
        Assert.Equal(0, Atm.SampleAltitude(100_000).Density, precision: 12);
        Assert.Equal(0, Atm.SampleAltitude(150_000).Density, precision: 12);
        Assert.Equal(1.225, Atm.SampleAltitude(-100).Density, precision: 12);
    }

    [Fact]
    public void Density_monotone_decreasing_with_altitude()
    {
        double? prev = null;
        for (var h = 0.0; h < 100_000; h += 5000)
        {
            var rho = Atm.SampleAltitude(h).Density;
            if (prev is double p)
                Assert.True(rho <= p, $"ρ({h})={rho} should be ≤ ρ(prev)={p}");
            prev = rho;
        }
    }

    [Fact]
    public void Vacuum_drag_is_zero()
    {
        var r = new Vec3(6_000_000 + 200_000, 0, 0); // above top
        var v = new Vec3(0, 7000, 0);
        var a = DragForce.Acceleration(r, v, mass: 1000, Atm, Aero);
        Assert.Equal(0, a.Magnitude, precision: 12);
    }

    [Fact]
    public void Drag_opposes_velocity()
    {
        var r = new Vec3(6_000_000 + 10_000, 0, 0);
        var v = new Vec3(0, 500, 0);
        var a = DragForce.Acceleration(r, v, 1000, Atm, Aero);
        Assert.True(a.Y < 0, $"drag should oppose +Y velocity, a={a}");
        Assert.Equal(0, a.X, precision: 9);
    }

    [Fact]
    public void Doubling_area_or_cd_doubles_drag_magnitude()
    {
        var r = new Vec3(6_000_000 + 5_000, 0, 0);
        var v = new Vec3(100, 0, 0);
        var a1 = DragForce.Acceleration(r, v, 500, Atm, Aero);
        var aero2A = AeroProfile.Create(1.0, 4.0);
        var a2 = DragForce.Acceleration(r, v, 500, Atm, aero2A);
        Assert.Equal(a1.Magnitude * 2, a2.Magnitude, precision: 9);

        var aero2Cd = AeroProfile.Create(2.0, 2.0);
        var a3 = DragForce.Acceleration(r, v, 500, Atm, aero2Cd);
        Assert.Equal(a1.Magnitude * 2, a3.Magnitude, precision: 9);
    }

    [Fact]
    public void Lower_altitude_higher_drag()
    {
        var v = new Vec3(200, 0, 0);
        var aHigh = DragForce.Acceleration(new Vec3(6_000_000 + 50_000, 0, 0), v, 1000, Atm, Aero);
        var aLow = DragForce.Acceleration(new Vec3(6_000_000 + 5_000, 0, 0), v, 1000, Atm, Aero);
        Assert.True(aLow.Magnitude > aHigh.Magnitude);
    }

    [Fact]
    public void Circular_orbit_above_atmosphere_unchanged_smoke()
    {
        const double mu = 1e14;
        const double R = 6e6;
        const double a = R + 200_000; // above 100 km top
        var el = new OrbitalElements(a, 0, 0, 0, 0, 0, 0, 1);
        var rails = new RailsVessel(1, el, 0);
        var state = PhysicsState.FromRails(rails, mu, mass: 1000);
        var T = TwoBody.Period(mu, a);
        var dt = T / 100.0;
        for (var i = 0; i < 20; i++)
            state = PoweredPhysics.StepCoast(state, mu, dt, 1000, Atm, Aero);

        var rel = System.Math.Abs(state.Position.Magnitude - a) / a;
        Assert.True(rel < 1e-4, $"radius drift {rel:E4} above atmosphere");
    }

    [Fact]
    public void Drag_in_atmosphere_decreases_specific_energy()
    {
        const double mu = 1e14;
        const double R = 6e6;
        // Low circular-ish: h = 20 km inside atmosphere
        var r0 = R + 20_000;
        var vCirc = System.Math.Sqrt(mu / r0);
        var state = new PhysicsState(1, new Vec3(r0, 0, 0), new Vec3(0, vCirc, 0), 0, 1000);
        var e0 = 0.5 * state.Velocity.SqrMagnitude - mu / state.Position.Magnitude;

        for (var i = 0; i < 200; i++)
            state = PoweredPhysics.StepCoast(state, mu, 1.0, 1000, Atm, Aero);

        var e1 = 0.5 * state.Velocity.SqrMagnitude - mu / state.Position.Magnitude;
        Assert.True(e1 < e0, $"energy should drop under drag: e0={e0}, e1={e1}");
    }

    [Fact]
    public void Ballistic_with_drag_falls_short_of_vacuum_arc()
    {
        const double mu = 1e14;
        const double R = 6e6;
        // Lofted suborbital: outward + horizontal components
        var r0 = new Vec3(R + 5_000, 0, 0);
        var v0 = new Vec3(800, 2800, 0);
        var vacuum = new PhysicsState(1, r0, v0, 0, 1000);
        var draggy = vacuum;

        double maxRVac = r0.Magnitude, maxRDrag = r0.Magnitude;
        for (var i = 0; i < 500; i++)
        {
            vacuum = PoweredPhysics.StepCoast(vacuum, mu, 0.25, 1000, atmosphere: null, aeroProfile: null);
            draggy = PoweredPhysics.StepCoast(draggy, mu, 0.25, 1000, Atm, Aero);
            maxRVac = System.Math.Max(maxRVac, vacuum.Position.Magnitude);
            maxRDrag = System.Math.Max(maxRDrag, draggy.Position.Magnitude);
            // Stop if both re-entered deep (optional)
            if (vacuum.Position.Magnitude < R && draggy.Position.Magnitude < R)
                break;
        }

        Assert.True(maxRDrag < maxRVac,
            $"drag apo proxy {maxRDrag} should be < vacuum {maxRVac}");
    }

    /// <summary>
    /// End-to-end for the real <see cref="StockAtmosphere"/> path added in Block 4: a body catalogue built
    /// from the reference install, run through <see cref="StockBodyConfigGenerator.Generate"/> with the
    /// install's data directory, re-parsed via <see cref="BodyCatalogueConfig"/>, must reproduce the
    /// atmosphere <see cref="AtmosphereReader"/>/<see cref="StockAtmosphere"/> compute directly from the
    /// same corpus bytes. Returns early (no assertion) when no reference install is present, per
    /// <c>KspCorpus</c>'s convention for machine-local corpus prerequisites.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void StockAtmosphere_RoundTrips_ThroughGeneratedConfig()
    {
        var dataDirectory = Periapsis.Data.Tests.KspCorpus.KspDataDirectoryRequired;

        var catalogue = InstallCache.BodiesFromInstall(dataDirectory);
        var configText = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, dataDirectory);
        var parsed = BodyCatalogueConfig.Parse(configText);

        var kerbinId = Periapsis.Data.Scene.StockBodyConfigGenerator.GetBodyId("Kerbin");
        Assert.True(parsed.Atmospheres.TryGetValue(kerbinId, out var source));
        Assert.True(source.IsStock);
        var stock = source.Stock!;

        // Independently decode the same corpus bytes, bypassing the generator/parser round trip, and
        // build the atmosphere the same way StockAtmosphere.Create does.
        var assetsPath = System.IO.Path.Combine(dataDirectory, "sharedassets9.assets");
        var sf = Periapsis.Data.Scene.SerializedFile.Parse(System.IO.File.ReadAllBytes(assetsPath));
        var kerbinData = Periapsis.Data.Scene.AtmosphereReader.ReadAtmospheres(sf).Single(a => a.Name == "Kerbin");
        var bodyRadius = parsed[kerbinId].EquatorialRadius!.Value;
        var expected = StockAtmosphere.Create(
            "Kerbin",
            kerbinData.SeaLevelPressureKPa,
            kerbinData.MeanMolarMass,
            kerbinData.AdiabaticIndex,
            kerbinData.TemperatureCurveKeyframes(),
            kerbinData.AtmosphereDepthMetres,
            bodyRadius,
            kerbinData.PressureCurveKeyframes());

        // docs/16 §5.5: the stored pressure curve survives decode -> generate -> parse, and is what is sampled.
        Assert.NotNull(kerbinData.PressureCurve);
        Assert.True(stock.HasStoredPressureCurve);
        Assert.Equal(21, stock.PressureKeyframes!.Count);

        Assert.Equal(expected.SeaLevelPressure, stock.SeaLevelPressure, 6);
        Assert.Equal(expected.MeanMolarMass, stock.MeanMolarMass, 9);
        Assert.Equal(expected.AdiabaticIndex, stock.AdiabaticIndex, 9);
        Assert.Equal(expected.SeaLevelTemperature, stock.SeaLevelTemperature, 6);
        Assert.Equal(expected.SeaLevelDensity, stock.SeaLevelDensity, 6);
        Assert.Equal(expected.ScaleHeight, stock.ScaleHeight, 6);
        Assert.Equal(expected.TopAltitude, stock.TopAltitude, 6);

        foreach (var altitude in new[] { 0.0, 15_000.0, 40_000.0, 69_999.0, 70_000.0 })
        {
            var expectedSample = expected.SampleAltitude(altitude);
            var actualSample = stock.SampleAltitude(altitude);
            Assert.Equal(expectedSample.Density, actualSample.Density, 9);
            Assert.Equal(expectedSample.Pressure!.Value, actualSample.Pressure!.Value, 6);
            Assert.Equal(expectedSample.Temperature!.Value, actualSample.Temperature!.Value, 3);
        }
    }
}
