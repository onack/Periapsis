// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Aero;
using Periapsis.Sim.Config;

namespace Periapsis.Sim.World;

/// <summary>Plan 1624: a body's air at an altitude (pressure kPa, temperature K, density kg/m³, speed of sound m/s), or null for a body without air.</summary>
public delegate (double PressureKpa, double TemperatureK, double Density, double SpeedOfSound)? ExternalAtmosphere(string body, double altitude);

/// <summary>
/// Plan 1624: what an external-module provider is told about the system outside a flight: the bodies of a catalogue (root first, the home body marked)
/// and their air. Positions are the origin for every body [H: nothing outside a flight reads a body's position; a flight mirrors real positions].
/// </summary>
public static class ExternalSceneBodies
{
    /// <summary>The catalogue's bodies, in the flight's order (the root first).</summary>
    public static IReadOnlyList<ExternalBody> From(BodyCatalogue catalogue, string? home)
    {
        Guard.ThrowIfNull(catalogue);
        var list = new List<ExternalBody>();
        var bodies = catalogue.Bodies.Values.ToList();
        foreach (var b in bodies.OrderBy(b => b.ParentId.HasValue ? 1 : 0).ThenBy(b => b.Id))
        {
            var parent = b.ParentId is int pid && catalogue.Bodies.TryGetValue(pid, out var p) ? p.Name : null;
            var e = b.Ephemeris?.Elements;
            list.Add(new ExternalBody(b.Name ?? "", parent, b.EquatorialRadius ?? 0.0, b.Mu, b.RotationPeriod ?? 0.0, (b.AtmosphereTopAltitude ?? 0.0) > 0,
                b.AtmosphereTopAltitude ?? 0.0, e?.SemiMajorAxis ?? 0.0, e?.Eccentricity ?? 0.0, e?.InclinationDegrees ?? 0.0, e?.LongitudeOfAscendingNodeDegrees ?? 0.0,
                e?.ArgumentOfPeriapsisDegrees ?? 0.0, e?.MeanAnomaly ?? 0.0, e?.Epoch ?? 0.0, (0.0, 0.0, 0.0))
            { Home = home is not null && string.Equals(b.Name, home, StringComparison.Ordinal), ShownName = b.ShownName });
        }
        return list;
    }

    /// <summary>The air of the catalogue's bodies by name (see <see cref="Sample"/>).</summary>
    public static ExternalAtmosphere Atmosphere(BodyCatalogue catalogue)
    {
        Guard.ThrowIfNull(catalogue);
        var byName = new Dictionary<string, AtmosphereSource>(StringComparer.Ordinal);
        foreach (var (id, atm) in catalogue.Atmospheres)
            if (catalogue.Bodies.TryGetValue(id, out var b) && b.Name is { } n)
                byName[n] = atm;
        return (body, altitude) => byName.TryGetValue(body ?? "", out var a) ? Sample(a, altitude) : null;
    }

    /// <summary>
    /// One body's air: our model's pressure (Pa to kPa), temperature and density; the speed of sound from the stock model's adiabatic index and molar mass
    /// (√(γRT/M)). A synthetic model knows density only: its pressure, temperature and speed of sound read 0. At or above the top, all zero but the
    /// temperature.
    /// </summary>
    public static (double PressureKpa, double TemperatureK, double Density, double SpeedOfSound) Sample(AtmosphereSource atmosphere, double altitude)
    {
        var s = atmosphere.SampleAltitude(altitude);
        var t = s.Temperature ?? 0.0;
        var c = 0.0;
        if (atmosphere.Stock is { } stock && t > 0 && stock.MeanMolarMass > 0 && s.Density > 0)
            c = System.Math.Sqrt(stock.AdiabaticIndex * StockAtmosphere.UniversalGasConstant * t / stock.MeanMolarMass);
        return ((s.Pressure ?? 0.0) / 1000.0, t, s.Density, c);
    }
}
