// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Science;

namespace Periapsis.Sim.Contracts;

/// <summary>
/// Plan 782, our own design (owner principles of 2026-10-29, <c>[H]</c>, an improvement on the original): what it costs in delta-v to do the three things a contract asks of a body. The numbers are
/// rough estimates worked out from the body data (<see cref="ContractPricing.ComputeAll"/>); a game with no such data uses <see cref="ContractPricing.FromRecoverySlot"/>.
/// </summary>
/// <param name="ReachDv">Transfer plus capture, from a low orbit of the home body to a parking orbit of this body, m/s (0 for the home body).</param>
/// <param name="LandDv">The descent from that parking orbit to the surface, m/s (less with air to use chutes in).</param>
/// <param name="ReturnDv">The ascent from the surface back to the parking orbit, m/s (more with high gravity and thick air).</param>
public readonly record struct BodyDifficulty(double ReachDv, double LandDv, double ReturnDv);

/// <summary>What the pricing reads of one body (plan 782): the sim's own body data, no engine types.</summary>
public sealed record PricingBody(string Name, string? Parent, double Mu, double Radius, double AtmosphereTop, double SemiMajorAxis);

/// <summary>
/// Plan 782: prices a contract's place. A factor is <c>exp(dv / DvScale)</c>, capped: every 1,800 m/s a goal needs beyond the home orbit multiplies the pay by e, so far places pay steeply more
/// (owner: push the player outward) while the home body stays modest. Reach (orbit, fly-by) counts the transfer and capture; land adds the descent; a landing with the way home adds the ascent and half the
/// transfer again for the trip back.
/// </summary>
public sealed class ContractPricing
{
    private readonly ContractTuning _tuning;

    public ContractPricing(ContractTuning tuning) => _tuning = tuning;

    /// <summary>The difficulty of <paramref name="body"/>: the one the game computed, or one made from its science recovery slot.</summary>
    public static BodyDifficulty Of(ContractBodyInfo body) => body.Difficulty ?? FromRecoverySlot(body);

    /// <summary>
    /// A stand-in for a body the game gave no orbit data for (a fixture): the home body costs nothing extra; any other body reaches at 1,800 m/s times the natural logarithm of its recovery slot, lands at
    /// 400 m/s and returns at 500 m/s.
    /// </summary>
    public static BodyDifficulty FromRecoverySlot(ContractBodyInfo body) =>
        body.IsHome || body.IsSun ? default : new BodyDifficulty(1800.0 * System.Math.Log(System.Math.Max(1.0, body.RewardFactor)), 400.0, 500.0);

    private double Factor(double dv) => System.Math.Min(_tuning.FactorCap, System.Math.Exp(System.Math.Max(0.0, dv) / _tuning.DvScale));

    /// <summary>The factor of an orbit or a fly-by of the body (1 at home).</summary>
    public double Reach(ContractBodyInfo body) => Factor(Of(body).ReachDv);

    /// <summary>The factor of a landing on the body, no way back (1 at home).</summary>
    public double Land(ContractBodyInfo body) => Factor(Of(body).ReachDv + Of(body).LandDv);

    /// <summary>The factor of landing, leaving again and coming home (1 at home).</summary>
    public double Return(ContractBodyInfo body)
    {
        var d = Of(body);
        return Factor(d.ReachDv + d.LandDv + d.ReturnDv + 0.5 * d.ReachDv);
    }

    // ---- per type ----------------------------------------------------------------------------------------------------------------------

    /// <summary>The total pay of a part test (funds): base x situation factor x the place's factor, then the stars' small share.</summary>
    public double TestPay(ContractBodyInfo body, ContractSituation situation, ContractPrestige prestige)
    {
        if (body.IsHome)
        {
            var home = situation switch
            {
                ContractSituation.PreLaunch => 0.15,
                ContractSituation.Landed => 0.3,
                ContractSituation.Splashed => 0.5,
                ContractSituation.Flying => 0.4,
                ContractSituation.SubOrbital => 0.6,
                ContractSituation.Escaping => 1.2,
                _ => 1.0,
            };
            return _tuning.TestBase * home * _tuning.TestPrestigeFactor(prestige);
        }
        var place = situation switch
        {
            ContractSituation.Landed => Land(body),
            ContractSituation.Flying or ContractSituation.SubOrbital => 0.8 * Land(body),
            _ => Reach(body),
        };
        return _tuning.TestBase * place * _tuning.TestPrestigeFactor(prestige);
    }

    /// <summary>The total pay of a science contract: one result at a body, in space (the place's reach) or on the surface (its landing); home space is a hop, half the base.</summary>
    public double SciencePay(ContractBodyInfo body, ScienceScope scope, int results = 1)
    {
        // Plan 789: a contract asking for R different experiments pays (base - per result) + per result x R, so one result is the base as before.
        var units = _tuning.ScienceBase + _tuning.SciencePerResult * (System.Math.Max(1, results) - 1);
        if (body.IsHome)
            return units * (scope == ScienceScope.Space ? 0.5 : 0.15);
        return units * (scope == ScienceScope.Space ? Reach(body) : Land(body));
    }

    /// <summary>Plan 789: how many different experiments a science contract asks for: its stars (1, 2 or 3).</summary>
    public static int ScienceResults(ContractPrestige prestige) => prestige switch { ContractPrestige.Significant => 2, ContractPrestige.Exceptional => 3, _ => 1 };

    /// <summary>The total pay of a flag: the landing itself is paid by its milestone, so the home flag is a quarter of the base and any other body its landing's factor.</summary>
    public double FlagPay(ContractBodyInfo body) => _tuning.FlagBase * (body.IsHome ? 0.25 : Land(body));

    /// <summary>Plan 789: what a list of capabilities counts as in the per-capability price: the sum of their weights (antenna 0.75, docking port 1, power 1.25).</summary>
    public double CapabilityUnits(IEnumerable<string> capabilities) => capabilities.Sum(_tuning.CapabilityWeight);

    /// <summary>The factor of a satellite's orbit: equatorial 1, polar 1.3 (more delta-v), a specific orbit 1.4.</summary>
    public static double SatelliteOrbitFactor(string kind) => kind switch { "Polar" => 1.3, "Specific" => 1.4, _ => 1.0 };

    /// <summary>The total pay of a satellite (no home multiplier): base x orbit factor x the place's reach, plus a part request's extra.</summary>
    public double SatellitePay(ContractBodyInfo body, string kind, int partRequests) =>
        _tuning.SatelliteBase * SatelliteOrbitFactor(kind) * Reach(body) + partRequests * _tuning.PartRequestPrice * Reach(body);

    /// <summary>
    /// Rescue and recovery (owner play-test): a person in orbit pays the base times the reach; a part in orbit 1.6 times that (a rendezvous and a grab, no crew gained); a part on a surface the landing and the way home
    /// (at home 1.2: a drive or a short flight); a compound (person and part) the part's goal plus half again.
    /// </summary>
    public double RescuePay(ContractBodyInfo body, bool person, bool part, bool onSurface)
    {
        if (!part)
            return _tuning.RescueBase * Reach(body);
        var pay = onSurface
            ? _tuning.RescueBase * (body.IsHome ? 1.2 : Return(body) * _tuning.PartRecoveryFactor)
            : _tuning.RescueBase * _tuning.PartRecoveryFactor * Reach(body);
        if (person)
            pay += 0.5 * _tuning.RescueBase * Reach(body);
        return pay;
    }

    /// <summary>The factor of one survey waypoint's distance from the launch site: 1 within 30 km, rising linearly to 2 at 300 km; with no site known (another body) the mean, 1.5.</summary>
    public double SurveyDistanceFactor(double? metres)
    {
        if (metres is not { } d)
            return 1.5;
        var span = _tuning.SurveyPreciseFullMetres - _tuning.SurveyPreciseMinMetres;
        var t = span > 0.0 ? System.Math.Clamp((d - _tuning.SurveyPreciseMinMetres) / span, 0.0, 1.0) : 1.0;
        return 1.0 + t;
    }

    /// <summary>The total pay of a survey: base plus a share per waypoint, each waypoint times its place's factor (a ground waypoint a landing, a waypoint above the ground the reach) and its distance factor.</summary>
    public double SurveyPay(ContractBodyInfo body, IReadOnlyList<(bool Ground, double? DistanceMetres)> waypoints)
    {
        var sum = 0.0;
        foreach (var (ground, distance) in waypoints)
            sum += (body.IsHome ? 1.0 : ground ? Land(body) : Reach(body)) * SurveyDistanceFactor(distance);
        return _tuning.SurveyBase + _tuning.SurveyPerWaypoint * sum;
    }

    /// <summary>
    /// The total pay of a station (the place's reach) or an outpost (the place's landing): a base, a share per crew seat and per capability, and the requirements priced as what they cost to lift:
    /// <paramref name="requiredTonnes"/> of resources, parts asked for. A fuel depot at a far body pays far more than an empty can in home orbit.
    /// </summary>
    public double BuildPay(ContractBodyInfo body, bool station, int crew, double capabilities, double requiredTonnes, int partRequests, int crewRequests)
    {
        var place = station ? Reach(body) : Land(body);
        var units = station
            ? _tuning.StationBase + _tuning.StationPerCrew * crew + _tuning.StationPerCapability * capabilities
            : _tuning.OutpostBase + _tuning.OutpostPerCrew * crew + _tuning.OutpostPerCapability * capabilities;
        units += requiredTonnes * _tuning.ResourceTonnePrice + partRequests * _tuning.PartRequestPrice + crewRequests * _tuning.CrewRequestPrice;
        return units * place;
    }

    /// <summary>
    /// Plan 783: the pay of expanding a station (the place's reach) or an outpost (the place's landing): a share of the new build's base, plus its price per seat and per capability that the expansion adds, times the place.
    /// </summary>
    public double ExpansionPay(ContractBodyInfo body, bool station, int addedCrew, double addedCapabilities, double requiredTonnes = 0.0, int partRequests = 0, int crewRequests = 0)
    {
        var place = station ? Reach(body) : Land(body);
        var units = station
            ? _tuning.StationBase * _tuning.ExpansionBaseShare + _tuning.StationPerCrew * addedCrew + _tuning.StationPerCapability * addedCapabilities
            : _tuning.OutpostBase * _tuning.ExpansionBaseShare + _tuning.OutpostPerCrew * addedCrew + _tuning.OutpostPerCapability * addedCapabilities;
        // Plan 789: the request rows an expansion carries are priced as a new build's.
        units += requiredTonnes * _tuning.ResourceTonnePrice + partRequests * _tuning.PartRequestPrice + crewRequests * _tuning.CrewRequestPrice;
        return units * place;
    }

    /// <summary>
    /// Plan 783: what one field research experiment is worth in multiples of the science base: the surface contract's place (home 0.15, else the landing's factor) for a result landed or splashed, a flight in the
    /// air 0.4 (low) or 0.6 (high) of it (home: a quarter), space the science contract's place (home 0.5, else the reach) at 1 low and 1.2 high.
    /// </summary>
    public double FieldResearchUnit(ContractBodyInfo body, ScienceSituation situation, double? siteDistanceMetres = null)
    {
        // Plan 801 (owner): at home space pays more than the ground; anywhere else the surface pays more than the space around it.
        switch (situation)
        {
            case ScienceSituation.Landed:
            case ScienceSituation.Splashed:
                return body.IsHome
                    ? _tuning.FieldResearchHomeSurface * FieldResearchTravelFactor(siteDistanceMetres)
                    : System.Math.Max(Land(body), _tuning.FieldResearchSurfaceOverSpace * 1.2 * Reach(body)) * FieldResearchTravelFactor(siteDistanceMetres);
            case ScienceSituation.FlyingLow:
                return body.IsHome ? _tuning.FieldResearchHomeFlyingLow : 0.4 * Land(body);
            case ScienceSituation.FlyingHigh:
                return body.IsHome ? _tuning.FieldResearchHomeFlyingHigh : 0.6 * Land(body);
            case ScienceSituation.InSpaceLow:
                return body.IsHome ? _tuning.FieldResearchHomeSpaceLow : Reach(body);
            default:
                return body.IsHome ? _tuning.FieldResearchHomeSpaceHigh : 1.2 * Reach(body);
        }
    }

    /// <summary>
    /// Plan 801 (owner design choice, <c>[H]</c>): the travel factor of a surface line: 1 up to <see cref="ContractTuning.FieldResearchTravelNearMetres"/> from the launch site, rising linearly to
    /// <see cref="ContractTuning.FieldResearchTravelMaxFactor"/> at the far distance; 1 when no distance is known (a body with no launch site).
    /// </summary>
    public double FieldResearchTravelFactor(double? metres)
    {
        if (metres is not { } d)
            return 1.0;
        var span = _tuning.FieldResearchTravelFarMetres - _tuning.FieldResearchTravelNearMetres;
        var t = span > 0.0 ? System.Math.Clamp((d - _tuning.FieldResearchTravelNearMetres) / span, 0.0, 1.0) : 1.0;
        return 1.0 + (_tuning.FieldResearchTravelMaxFactor - 1.0) * t;
    }

    /// <summary>Plan 789: the factor of one tour destination, the plan 782 place factors: a landing the landing's, an orbit the reach's, a fly-by 0.7 of it, a hop to space (home only) 0.6; home is 1.</summary>
    public double TourStopFactor(ContractBodyInfo body, SituationGoal goal) =>
        _tuning.TourTripFactor(goal) * (goal == SituationGoal.Landed ? Land(body) : Reach(body));

    /// <summary>Plan 790: the total pay of an asteroid recovery: the base, more for each size class above A, times the place (home 1, else the landing's factor for a landing, the reach's for an orbit).</summary>
    public double ArmPay(ContractBodyInfo body, int sizeClass, bool landing) =>
        _tuning.ArmBase * (1.0 + _tuning.ArmPerClass * System.Math.Max(0, sizeClass)) * (body.IsHome ? 1.0 : landing ? Land(body) : Reach(body));

    /// <summary>Plan 790: the total pay of a mapping contract: the objects times the per-object pay times the install's multiplier of the variant (0.25 any object, 0.3 one class).</summary>
    public double SentinelPay(int objects, double typeMultiplier) => _tuning.SentinelBase * objects * typeMultiplier;

    /// <summary>Plan 783: the total pay of a field research contract: the science base times the share, times each experiment's unit at the place.</summary>
    public double FieldResearchPay(ContractBodyInfo body, ScienceSituation situation, int experiments, double? siteDistanceMetres = null) =>
        _tuning.ScienceBase * _tuning.FieldResearchShare * FieldResearchUnit(body, situation, siteDistanceMetres) * experiments;

    /// <summary>
    /// The funds a progress milestone pays (the step's total): base x goal factor x the place. Launch 0.15, reaching space 0.6, splashing down 0.5, a fly-by 0.7 of the reach, an orbit its reach, a landing 1.5 of
    /// its landing factor; a flag and a science milestone are priced as the flag and the science contract.
    /// </summary>
    public double MilestonePay(string kind, ContractBodyInfo? body)
    {
        var home = body is null || body.IsHome;
        switch (kind)
        {
            case "Launch":
                return _tuning.MilestoneBase * 0.15;
            case "Space":
                return _tuning.MilestoneBase * 0.6;
            case "Splash":
                return _tuning.MilestoneBase * 0.5 * (home ? 1.0 : Land(body!));
            case "Orbit":
                return _tuning.MilestoneBase * (home ? 1.0 : Reach(body!));
            case "Flyby":
                return _tuning.MilestoneBase * 0.7 * (home ? 1.0 : Reach(body!));
            case "Land":
                return _tuning.MilestoneBase * 1.5 * (home ? 1.0 : Land(body!));
            case "Flag":
                return body is null ? _tuning.FlagBase : FlagPay(body);
            default:
                return body is null ? _tuning.ScienceBase : SciencePay(body, ScienceScope.Space);
        }
    }

    // ---- difficulty from body data --------------------------------------------------------------------------------------------------------

    private static double Park(PricingBody b) => b.Radius + System.Math.Max(b.AtmosphereTop * 1.1, 0.15 * b.Radius);

    private static double Capture(double vInf, double mu, double r, bool aerobrake)
    {
        var c = System.Math.Sqrt(vInf * vInf + 2.0 * mu / r) - System.Math.Sqrt(mu / r);
        return aerobrake ? 0.4 * c : c;
    }

    /// <summary>The Hohmann leg inside one primary from a circular orbit of radius <paramref name="r1"/> to a body orbiting at <paramref name="r2"/>: the departure burn and the capture at the body.</summary>
    private static double Leg(double muPrimary, double r1, double r2, PricingBody body)
    {
        var dv1 = System.Math.Abs(System.Math.Sqrt(muPrimary / r1) * (System.Math.Sqrt(2.0 * r2 / (r1 + r2)) - 1.0));
        var arrival = System.Math.Sqrt(muPrimary / r2) * System.Math.Sqrt(2.0 * r1 / (r1 + r2));
        var vInf = System.Math.Abs(System.Math.Sqrt(muPrimary / r2) - arrival);
        return dv1 + Capture(vInf, body.Mu, Park(body), body.AtmosphereTop > 0.0);
    }

    /// <summary>
    /// The difficulty of every body but the home body and the root, worked out from the body data: a Hohmann transfer from a low home orbit (a body of the root; a moon adds its planet's reach and its own leg
    /// inside the planet), a capture burn (a body with air takes 40 % of it: aerobraking), the descent (15 % of the orbital speed plus 100 m/s with air for chutes, 110 % of it without) and the ascent (the
    /// orbital speed plus gravity loss: 120 s of surface gravity with air, 40 s without). <c>[H]</c> throughout: rough estimates of what a stock-parts craft needs.
    /// </summary>
    public static IReadOnlyDictionary<string, BodyDifficulty> ComputeAll(IReadOnlyList<PricingBody> bodies, string home)
    {
        var byName = bodies.ToDictionary(b => b.Name, StringComparer.Ordinal);
        var result = new Dictionary<string, BodyDifficulty>(StringComparer.Ordinal);
        if (!byName.TryGetValue(home, out var homeBody) || homeBody.Parent is null || !byName.TryGetValue(homeBody.Parent, out var root))
            return result;
        double? ReachOf(PricingBody b, int depth)
        {
            if (depth > 4 || b.Parent is null || b.Mu <= 0.0 || b.Radius <= 0.0 || b.SemiMajorAxis <= 0.0)
                return null;
            if (string.Equals(b.Name, home, StringComparison.Ordinal))
                return 0.0;
            if (!byName.TryGetValue(b.Parent, out var parent))
                return null;
            if (string.Equals(parent.Name, home, StringComparison.Ordinal))
                return Leg(homeBody.Mu, Park(homeBody), b.SemiMajorAxis, b);
            if (string.Equals(parent.Name, root.Name, StringComparison.Ordinal))
            {
                var r1 = homeBody.SemiMajorAxis;
                var r2 = b.SemiMajorAxis;
                if (r1 <= 0.0 || r2 <= 0.0 || root.Mu <= 0.0)
                    return null;
                var vInfOut = System.Math.Abs(System.Math.Sqrt(root.Mu / r1) * (System.Math.Sqrt(2.0 * r2 / (r1 + r2)) - 1.0));
                var rPark = Park(homeBody);
                var departure = System.Math.Sqrt(vInfOut * vInfOut + 2.0 * homeBody.Mu / rPark) - System.Math.Sqrt(homeBody.Mu / rPark);
                var arrival = System.Math.Sqrt(root.Mu / r2) * System.Math.Sqrt(2.0 * r1 / (r1 + r2));
                var vInfIn = System.Math.Abs(System.Math.Sqrt(root.Mu / r2) - arrival);
                return departure + Capture(vInfIn, b.Mu, Park(b), b.AtmosphereTop > 0.0);
            }
            // A moon of a planet: reach the planet, then the leg inside it from its parking orbit.
            var planet = ReachOf(parent, depth + 1);
            return planet is null ? null : planet + Leg(parent.Mu, Park(parent), b.SemiMajorAxis, b);
        }
        foreach (var b in bodies)
        {
            if (string.Equals(b.Name, home, StringComparison.Ordinal) || string.Equals(b.Name, root.Name, StringComparison.Ordinal) || ReachOf(b, 0) is not { } reach || double.IsNaN(reach))
                continue;
            var vc = System.Math.Sqrt(b.Mu / b.Radius);
            var g = b.Mu / (b.Radius * b.Radius);
            var air = b.AtmosphereTop > 0.0;
            result[b.Name] = new BodyDifficulty(reach, air ? 0.15 * vc + 100.0 : 1.1 * vc, vc + g * (air ? 120.0 : 40.0));
        }
        return result;
    }
}
