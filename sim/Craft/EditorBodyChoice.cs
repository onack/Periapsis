// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Aero;
using Periapsis.Sim.Config;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Plan 592: the body the vessel editor's stage readout is computed for (the original's delta-v panel has the same selector). Thrust-to-weight reads the body's
/// surface gravity; delta-v and thrust read the engines' Isp at the ambient pressure of <see cref="EditorCondition"/> on that body (an airless body is vacuum
/// whatever the condition says).
/// </summary>
public sealed record EditorBodyChoice(string Name, double Mu, double RadiusMetres, AtmosphereSource? Atmosphere)
{
    private const double PaPerAtm = 101325.0;

    /// <summary>Plan 2351: the name the player reads in the body chooser (the planet pack's display name); null shows <see cref="Name"/>.</summary>
    public string? ShownName { get; init; }

    /// <summary>Surface gravity, m/s^2.</summary>
    public double SurfaceGravity => Mu / (RadiusMetres * RadiusMetres);

    /// <summary>Static pressure in atm at <paramref name="altitudeMetres"/> above the surface; 0 for an airless body or above the atmosphere.</summary>
    public double PressureAtm(double altitudeMetres)
    {
        if (Atmosphere is not { } atm)
            return 0;
        var sample = atm.SampleAltitude(System.Math.Max(0.0, altitudeMetres));
        return sample.Pressure is double p && p > 0 ? p / PaPerAtm : 0;
    }

    /// <summary>The ambient pressure (atm) a condition gives on this body.</summary>
    public double PressureAtm(EditorCondition condition) =>
        condition.AltitudeMetres is double alt ? PressureAtm(alt) : 0;

    /// <summary>Plan 1671: the delta-v a standard gravity-turn ascent spends reaching a low orbit just above the atmosphere: the circular speed there
    /// and half again for gravity and drag losses (the stock home body: 2,296 m/s circular, 3,445 m/s to orbit, the usual 3,400 figure).</summary>
    public const double AscentLossFactor = 1.5;

    /// <summary>Plan 1671: how the altitude of a gravity-turn ascent grows with the share of its delta-v spent (altitude = top * share^this): slow
    /// near the ground, where the climb is steep but slow, and fast once the turn is flat (stock home body: 4 km after 500 m/s, 20 km after
    /// 1,500, 44 km after 2,500).</summary>
    public const double AscentProfileExponent = 1.5;

    /// <summary>
    /// Plan 1671: the altitude (m) a standard gravity-turn ascent from this body's surface has reached after spending <paramref name="spentDeltaV"/>
    /// (m/s). An estimate for the editor readout, not a flight plan: the top of the atmosphere is reached when the ascent's delta-v is spent,
    /// and an airless body has no altitude that matters (0).
    /// </summary>
    public double AscentAltitudeMetres(double spentDeltaV)
    {
        if (Atmosphere is not { } atm || atm.TopAltitude is not > 0)
            return 0;
        var top = atm.TopAltitude;
        var toOrbit = AscentLossFactor * System.Math.Sqrt(Mu / (RadiusMetres + top));
        if (toOrbit <= 0)
            return 0;
        var share = System.Math.Clamp(spentDeltaV / toOrbit, 0.0, 1.0);
        return top * System.Math.Pow(share, AscentProfileExponent);
    }

    /// <summary>Plan 1671: the ambient pressure (atm) a stage burns in on that ascent, after <paramref name="spentDeltaV"/> spent by the stages before
    /// it: the launch stage reads the sea-level pressure exactly; above the atmosphere it is vacuum.</summary>
    public double AscentPressureAtm(double spentDeltaV) => PressureAtm(AscentAltitudeMetres(spentDeltaV));

    /// <summary>
    /// Every body a craft can stand on (the ones that orbit another), the home body first and the rest by id, from the generated body config text.
    /// Names are the install's own (data literals).
    /// </summary>
    public static IReadOnlyList<EditorBodyChoice> FromConfigText(string configText)
    {
        var catalogue = BodyCatalogueConfig.Parse(configText);
        var list = new List<EditorBodyChoice>();
        foreach (var body in catalogue.ToList().OrderBy(b => b.Id == FlightSessionBootstrap.HomeBodyId ? 0 : 1).ThenBy(b => b.Id))
        {
            if (body.ParentId is null || body.EquatorialRadius is not double radius || radius <= 0)
                continue;
            catalogue.Atmospheres.TryGetValue(body.Id, out var atm);
            list.Add(new EditorBodyChoice(body.Name ?? ("BODY" + body.Id), body.Mu, radius, atm) { ShownName = body.ShownName });
        }
        return list;
    }
}

/// <summary>Plan 592: where on the body the readout is for: an altitude above the surface, or vacuum (<see cref="AltitudeMetres"/> null).</summary>
public readonly record struct EditorCondition(string Label, double? AltitudeMetres, bool Ascent = false)
{
    /// <summary>What the player reads: <see cref="Label"/> (English, what code compares) in the active language for ascent, sea level and vacuum; the heights are numbers.</summary>
    public string DisplayLabel => Ascent
        ? Periapsis.Data.Localization.OwnText.Get("#PERI_ed_ascent")
        : AltitudeMetres is null
        ? Periapsis.Data.Localization.OwnText.Get("#PERI_ed_vacuum")
        : AltitudeMetres is <= 0.0 ? Periapsis.Data.Localization.OwnText.Get("#PERI_ed_sea_level") : Label;

    /// <summary>Plan 1671: each stage at the pressure it burns in on a standard ascent (<see cref="EditorBodyChoice.AscentPressureAtm"/>); the vertical
    /// building's default.</summary>
    public static EditorCondition AscentCondition { get; } = new("Ascent", 0.0, Ascent: true);

    /// <summary>Sea level, the hangar's default.</summary>
    public static EditorCondition SeaLevel => All[1];

    /// <summary>The choices the editor offers.</summary>
    public static IReadOnlyList<EditorCondition> All { get; } = new[]
    {
        AscentCondition,
        new EditorCondition("Sea level", 0.0),
        new EditorCondition("1 km", 1000.0),
        new EditorCondition("5 km", 5000.0),
        new EditorCondition("10 km", 10000.0),
        new EditorCondition("20 km", 20000.0),
        new EditorCondition("Vacuum", null),
    };
}
