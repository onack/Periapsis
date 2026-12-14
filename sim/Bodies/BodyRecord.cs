// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Sim.Bodies;

/// <summary>
/// Minimal celestial body input for patched-conic domain selection (docs/09 §1.2 schema subset).
/// Values are supplied by the caller; stock catalogue is not loaded here.
/// </summary>
/// <param name="Id">Stable integer id (maps save REF roles in a full product).</param>
/// <param name="Name">Body name (data literal from config, e.g. "Kerbin").</param>
/// <param name="Mu">Gravitational parameter μ = GM (m³/s²).</param>
/// <param name="SphereOfInfluenceRadius">R_SOI (m). Root may use a large sentinel.</param>
/// <param name="ParentId">Parent body id, or null for the system root.</param>
/// <param name="EquatorialRadius">
/// Optional spherical radius R (m) for altitude gates. Synthetic only when set; not stock.
/// </param>
/// <param name="Ephemeris">
/// Optional orbital elements defining this body's orbit around its parent (docs/09 §1.2).
/// When present, <see cref="BodyPropagator"/> computes live positions instead of static layout.
/// </param>
/// <param name="RotationPeriod">
/// Sidereal rotation period T_rot (seconds). Defines body-fixed frame angular rate.
/// </param>
/// <param name="InitialPhase">
/// Rotation angle θ₀ (radians) at epoch t=0. Body-fixed orientation at UT=0.
/// </param>
public readonly record struct BodyRecord(
    int Id,
    double Mu,
    double SphereOfInfluenceRadius,
    int? ParentId,
    double? EquatorialRadius = null,
    BodyEphemeris? Ephemeris = null,
    double? RotationPeriod = null,
    double? InitialPhase = null)
{
    /// <summary>Body name (data literal from config, e.g. "Kerbin"). Null when not specified.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// Atmosphere outer altitude (m, sea-level), from catalogue <c>atmTop</c> when
    /// the body has one. <see cref="SpaceBoundary"/> uses this as the "reached
    /// space" / stable-orbit line; airless bodies leave it null and get the default.
    /// </summary>
    public double? AtmosphereTopAltitude { get; init; }

    /// <summary>
    /// Plan 602: the install's time-warp altitude limits for this body (m above sea level), one per rate of the rails ladder
    /// (1, 5, 10, 50, 100, 1000, 10000, 100000): the rate is allowed from that altitude up. Null for a body that carries none
    /// (a synthetic test body), which then falls back to <see cref="SpaceBoundary"/>.
    /// </summary>
    public double[]? WarpAltitudeLimits { get; init; }

    /// <summary>
    /// Plan 2332 (slice H): the body's space centre, geodetic latitude and longitude in degrees, when its catalogue entry gives one (a planet pack's
    /// <c>SpaceCenter</c> node). Null for the stock home body, whose pad is the install's own (<c>DemoFreePlaySession.StockPadLatitudeDegrees</c>).
    /// </summary>
    public (double LatitudeDegrees, double LongitudeDegrees)? SpaceCentre { get; init; }

    /// <summary>
    /// Plan 2341: the height (m above the datum) of the levelled ground the space centre stands on, when the planet pack's <c>SpaceCenter</c> gives one
    /// (its <c>repositionRadiusOffset</c>). Null for the stock home body, whose levelled site takes the natural ground at its centre.
    /// </summary>
    public double? SpaceCentreGroundMetres { get; init; }

    /// <summary>
    /// Plan 2341: the radius (m) of the planet pack's space-centre decal (its <c>SpaceCenter</c> <c>radius</c>): the levelled site blends back to the natural
    /// ground by it. Null for the stock home body.
    /// </summary>
    public double? SpaceCentreSiteRadiusMetres { get; init; }

    /// <summary>
    /// Plan 2332 (slice O): the surface objects this body's template removes, as the tokens the planet pack wrote (<c>PQSCity[Name]</c>,
    /// <c>PQSCity2</c>, <c>*</c> for all; see <c>SurfaceObjectRemovals</c>). Null for a body that removes none, and for the stock bodies.
    /// </summary>
    public IReadOnlyList<string>? RemovedSurfaceObjects { get; init; }

    /// <summary>
    /// Visual atmosphere parameters (plan 240, docs/16 §9). Present only for a body that has both an atmosphere
    /// shell in the install and an <see cref="AtmosphereTopAltitude"/>. Null for every other body, including the star.
    /// </summary>
    public BodyAtmosphereVisual? AtmosphereVisual { get; init; }

    /// <summary>Plan 1641: the colour (r, g, b in 0 to 1) a body with no colour map of its own is drawn in (a planet pack's orbit colour). Null for the stock bodies.</summary>
    public double[]? MapColour { get; init; }

    /// <summary>Plan 1645: the name a player reads (a planet pack's localised name), or null to show <see cref="Name"/>.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Plan 2351: the name every player-facing readout shows: <see cref="DisplayName"/> when set, else <see cref="Name"/>. Identity (saves, logs, node names) keeps <see cref="Name"/>.</summary>
    public string? ShownName => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;

    /// <summary>
    /// Rotation angle at the given universal time: θ(t) = θ₀ + 2π · t / T_rot.
    /// Returns 0 when rotation is not defined.
    /// </summary>
    public double RotationAngleAt(double universalTime)
    {
        if (RotationPeriod is not double tRot || tRot == 0)
            return 0;
        var theta0 = InitialPhase ?? 0;
        return theta0 + 2.0 * System.Math.PI * universalTime / tRot;
    }
}
