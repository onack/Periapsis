// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Contracts;

namespace Periapsis.Sim.Contracts;

/// <summary>
/// Plan 426: the survey, station, base and tour makers. The install states the types' base numbers, the survey definitions (experiment, allowed places, what is needed) and the request rows; the rest
/// (waypoint placement, crew and capability counts, itinerary size) is in <see cref="ContractTuning"/> and <c>docs/36</c> section 9 as labelled stand-ins.
/// </summary>
public sealed partial class ContractGenerator
{
    private static readonly WaypointBand[] AllBands = { WaypointBand.Ground, WaypointBand.Low, WaypointBand.High };

    private static string Id(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static bool IsTrue(string? text) => string.Equals(text?.Trim(), "True", StringComparison.OrdinalIgnoreCase);

    // ---- survey -----------------------------------------------------------------------------------------------------------------------

    private sealed record SurveyOption(ContractRequestDef Definition, ContractRequestDef Param, ContractBodyInfo Body, WaypointBand Band);

    /// <summary>True when the experiment of <paramref name="param"/> may be asked for at <paramref name="body"/> in <paramref name="band"/> (the install's <c>AllowGround</c>, <c>AllowLow</c>, <c>AllowHigh</c>, <c>AllowVacuum</c>; <c>AllowWater</c> is false everywhere).</summary>
    public static bool BandAllowed(ContractRequestDef param, ContractBodyInfo body, WaypointBand band)
    {
        var allowed = band switch
        {
            WaypointBand.Ground => IsTrue(param.First("AllowGround")),
            WaypointBand.Low => IsTrue(param.First("AllowLow")),
            _ => IsTrue(param.First("AllowHigh")),
        };
        if (!allowed)
            return false;
        // A parameter that does not allow vacuum needs a body with air.
        return body.HasAtmosphere || IsTrue(param.First("AllowVacuum"));
    }

    /// <summary>True when the player can be where a waypoint of <paramref name="band"/> at <paramref name="body"/> is (<c>[H]</c>: the places the progress tree says have been reached).</summary>
    public static bool BandReachable(ContractBook book, ContractWorldInfo world, ContractBodyInfo body, WaypointBand band)
    {
        var landed = body.IsHome || book.Has("Land:" + body.Name);
        switch (band)
        {
            case WaypointBand.Ground:
                return landed;
            case WaypointBand.Low:
                return landed || (!body.HasAtmosphere && book.Has("Orbit:" + body.Name));
            default:
                return body.IsHome ? book.Has("Space") : landed || book.Has("Orbit:" + body.Name) || book.Has("Flyby:" + body.Name);
        }
    }

    /// <summary>The altitude that divides a body's low waypoints from its high ones: the top of the air, or for a body without, a share of its radius between the data's minimum and maximum threshold (<c>[H]</c>).</summary>
    public double BandThreshold(ContractTypeDef def, ContractBodyInfo body, ContractRandom rng)
    {
        if (body.HasAtmosphere && body.AtmosphereTop > 0.0)
            return body.AtmosphereTop;
        var min = def.Number("MinimumThreshold", 1400.0);
        var max = def.Number("MaximumThreshold", 30000.0);
        var deviancy = def.Number("ThresholdDeviancy", 10.0) / 100.0;
        var baseline = System.Math.Clamp(body.Radius * 0.05, min, max);
        return System.Math.Round(baseline * (1.0 + deviancy * (rng.NextDouble() * 2.0 - 1.0)));
    }

    /// <summary>
    /// Plan 814: <paramref name="threshold"/> (an altitude above sea level) raised, when it lies less than <see cref="ContractTuning.SurveyTerrainMarginMetres"/> above the ground of height
    /// <paramref name="terrainMetres"/>, to that height rounded up to 100 m: a "below 1,500 m" waypoint over 2,000 m mountains could never be met. Unchanged when it clears the ground.
    /// </summary>
    public double ClearOfTerrain(double threshold, double terrainMetres)
    {
        var floor = System.Math.Max(0.0, terrainMetres) + _tuning.SurveyTerrainMarginMetres;
        return threshold >= floor ? threshold : System.Math.Ceiling(floor / 100.0) * 100.0;
    }

    /// <summary>The trigger range of a waypoint in <paramref name="band"/>: the data's minimum on the ground and maximum high up, a stand-in between (<c>[H]</c>).</summary>
    public double TriggerRange(ContractTypeDef def, WaypointBand band) => band switch
    {
        WaypointBand.Ground => def.Number("MinimumTriggerRange", 500.0),
        WaypointBand.Low => _tuning.SurveyLowRangeMetres,
        _ => def.Number("MaximumTriggerRange", 15000.0),
    };

    /// <summary>The surface distance from a body's launch site to a place, metres; null when the body has no known launch site (plan 483).</summary>
    public static double? DistanceFromSite(ContractBodyInfo body, double latitude, double longitude)
    {
        if (!body.IsHome || body.Site is not { } site || body.Radius <= 0.0)
            return null;
        const double ToRad = System.Math.PI / 180.0;
        var a = site.LatitudeDegrees * ToRad;
        var b = latitude * ToRad;
        var dLon = (longitude - site.LongitudeDegrees) * ToRad;
        var cos = System.Math.Sin(a) * System.Math.Sin(b) + System.Math.Cos(a) * System.Math.Cos(b) * System.Math.Cos(dLon);
        return body.Radius * System.Math.Acos(System.Math.Clamp(cos, -1.0, 1.0));
    }

    /// <summary>
    /// Plan 483: the type of a survey waypoint <paramref name="distanceMetres"/> from the launch site (null: no site known, treated as far) and its reward factor. Near the site only the loose type with the normal
    /// reward; beyond <see cref="ContractTuning.SurveyPreciseMinMetres"/> the precise type, with probability <see cref="ContractTuning.SurveyPreciseChance"/>, paying a factor that rises with the distance.
    /// </summary>
    public (bool Precise, double RewardMultiplier) ChooseSurveyType(double? distanceMetres, ContractRandom rng)
    {
        if (distanceMetres is { } near && near < _tuning.SurveyPreciseMinMetres)
            return (false, 1.0);
        if (rng.NextDouble() >= _tuning.SurveyPreciseChance)
            return (false, 1.0);
        return (true, PreciseRewardMultiplier(distanceMetres));
    }

    /// <summary>The precise reward factor at a distance from the launch site: the base factor at the minimum distance, the maximum at the full distance and beyond (and with no site known).</summary>
    public double PreciseRewardMultiplier(double? distanceMetres)
    {
        if (distanceMetres is not { } d)
            return _tuning.SurveyPreciseMaxRewardMultiplier;
        var span = _tuning.SurveyPreciseFullMetres - _tuning.SurveyPreciseMinMetres;
        var t = span > 0.0 ? System.Math.Clamp((d - _tuning.SurveyPreciseMinMetres) / span, 0.0, 1.0) : 1.0;
        return _tuning.SurveyPreciseRewardMultiplier + t * (_tuning.SurveyPreciseMaxRewardMultiplier - _tuning.SurveyPreciseRewardMultiplier);
    }

    /// <summary>The radius of a waypoint of the given type in <paramref name="band"/>: the data's range for the precise type, that times the band's factor for the loose one.</summary>
    public double SurveyRadius(ContractTypeDef def, WaypointBand band, bool precise, double? distanceMetres = null)
    {
        if (precise)
            return TriggerRange(def, band);
        if (band == WaypointBand.Ground)
            return GroundLooseRadius(distanceMetres);
        return TriggerRange(def, band) * _tuning.SurveyLooseRadiusFactor.GetValueOrDefault(band, 1.0);
    }

    /// <summary>
    /// Plan 589 (owner design choice, 2026-10-24): the accepted radius of a loose ground waypoint grows with its distance from the space centre,
    /// clamp(k x distance, min, max); an unknown distance gets the maximum. 7 km is under 0.5 km, 100 km and beyond is 2.5 km (<c>[H]</c> numbers, owner's bounds).
    /// </summary>
    public double GroundLooseRadius(double? distanceMetres)
        => distanceMetres is { } d
            ? System.Math.Clamp(_tuning.SurveyGroundRadiusPerMetre * d, _tuning.SurveyGroundRadiusMinMetres, _tuning.SurveyGroundRadiusMaxMetres)
            : _tuning.SurveyGroundRadiusMaxMetres;

    /// <summary>
    /// A place for a waypoint: near the space centre for an easy survey at home, else anywhere (uniform on the sphere), on dry land (the world says; no check when it does not). Null when no land was found.
    /// </summary>
    public (double Latitude, double Longitude)? PlaceWaypoint(ContractWorldInfo world, ContractBodyInfo body, ContractPrestige prestige, ContractRandom rng)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            double lat, lon;
            if (body.IsHome && body.Site is { } site && prestige == ContractPrestige.Trivial && body.Radius > 0.0)
            {
                var distance = System.Math.Sqrt(rng.NextDouble()) * _tuning.SurveyHomeNearbyMetres;
                var bearing = rng.NextDouble() * 2.0 * System.Math.PI;
                var dLat = distance * System.Math.Cos(bearing) / body.Radius * 180.0 / System.Math.PI;
                var cosLat = System.Math.Max(0.05, System.Math.Cos(site.LatitudeDegrees * System.Math.PI / 180.0));
                var dLon = distance * System.Math.Sin(bearing) / (body.Radius * cosLat) * 180.0 / System.Math.PI;
                lat = System.Math.Clamp(site.LatitudeDegrees + dLat, -89.0, 89.0);
                lon = site.LongitudeDegrees + dLon;
            }
            else
            {
                lat = System.Math.Asin(rng.Range(-1.0, 1.0)) * 180.0 / System.Math.PI;
                lon = rng.Range(-180.0, 180.0);
            }
            lat = System.Math.Round(lat, 3);
            lon = System.Math.Round(lon > 180.0 ? lon - 360.0 : lon < -180.0 ? lon + 360.0 : lon, 3);
            if (world.IsLand is null || world.IsLand(body.Name, lat, lon))
                return (lat, lon);
        }
        return null;
    }

    private Contract? MakeSurvey(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        var options = new List<SurveyOption>();
        foreach (var definition in def.RequestsOf("SURVEY_DEFINITION"))
        {
            foreach (var param in definition.Children)
            {
                if (param.First("Experiment") is null || param.First("Description") is null)
                    continue;
                if (param.First("Tech") is { } tech && !world.PartUnlocked(tech))
                    continue;
                foreach (var body in world.Bodies.Where(b => !b.IsSun && b.Radius > 0.0))
                {
                    foreach (var band in AllBands)
                    {
                        if (BandAllowed(param, body, band) && BandReachable(book, world, body, band))
                            options.Add(new SurveyOption(definition, param, body, band));
                    }
                }
            }
        }
        // One contract per definition and body at a time.
        options = options.Where(o => !Duplicate(book, def.Name, c => c.Body == o.Body.Name && c.Parameters.Any(p => p.Kind == ParameterKind.SurveyPoint && p.SiteName is { } site && site.EndsWith("|" + o.Definition.First("DataName"), StringComparison.Ordinal)))).ToList();
        if (options.Count == 0)
            return null;
        var groups = options.GroupBy(o => (o.Definition, o.Body)).ToList();
        var group = groups[rng.Next(groups.Count)].ToList();
        var definitionPick = group[0].Definition;
        var body0 = group[0].Body;
        var prestige = body0.IsHome ? PickPrestige(allowed, rep, rng) : PickPrestige(allowed, rep, rng, ContractPrestige.Significant);
        var count = _tuning.SurveyWaypoints.TryGetValue(prestige, out var wanted) ? wanted : 1;
        var dataName = definitionPick.First("DataName") ?? "";
        var anomalyName = definitionPick.First("AnomalyName") ?? "";
        var resultName = definitionPick.First("ResultName") ?? "";
        var contract = new Contract
        {
            Body = body0.Name,
            Prestige = prestige,
            TitleKey = ContractTextKeys.SurveyTitleOne,
            TitleArgs = new List<string> { dataName, body0.Name },
            SynopsisKey = ContractTextKeys.SurveySynopsisOne,
            SynopsisArgs = new List<string> { body0.Name, dataName, resultName },
            CompleteKey = ContractTextKeys.SurveyComplete,
            CompleteArgs = new List<string> { " " + dataName, resultName },
        };
        var used = new List<(double Lat, double Lon)>();
        var waypoints = new List<(bool Ground, double? DistanceMetres)>();
        var anyPrecise = false;
        for (var i = 0; i < count; i++)
        {
            bool Taken((double Latitude, double Longitude) s) => used.Any(u => System.Math.Abs(u.Lat - s.Latitude) < 0.01 && System.Math.Abs(u.Lon - s.Longitude) < 0.01);
            SurveyOption? option = null;
            (double Latitude, double Longitude)? place = null;
            // Plan 782 (owner, 2026-10-30): a waypoint's experiment must still have science to give there (body, situation, biome); random only when nothing pays.
            if (world.ScienceRemainingAt is not null)
            {
                for (var attempt = 0; attempt < _tuning.SurveyScienceAttempts && option is null; attempt++)
                {
                    var tryOption = rng.Pick(group);
                    if (PlaceWaypoint(world, tryOption.Body, prestige, rng) is not { } trySpot || Taken(trySpot) || tryOption.Param.First("Experiment") is not { } experiment)
                        continue;
                    if (world.ScienceRemainingFor(experiment, tryOption.Body.Name, tryOption.Band, trySpot.Latitude, trySpot.Longitude) is { } left && left >= _tuning.SurveyMinScience)
                    {
                        option = tryOption;
                        place = trySpot;
                    }
                }
            }
            if (option is null)
            {
                option = rng.Pick(group);
                place = PlaceWaypoint(world, option.Body, prestige, rng);
            }
            if (place is not { } spot || Taken(spot))
                continue;
            used.Add((spot.Latitude, spot.Longitude));
            var siteDistance = DistanceFromSite(option.Body, spot.Latitude, spot.Longitude);
            var (precise, _) = ChooseSurveyType(siteDistance, rng);
            waypoints.Add((option.Band == WaypointBand.Ground, siteDistance));
            anyPrecise |= precise;
            var bandThreshold = BandThreshold(def, option.Body, rng);
            // Plan 814: the altitude window of a flying or high waypoint lies above the ground there.
            if (option.Band != WaypointBand.Ground && world.TerrainHeight(option.Body.Name, spot.Latitude, spot.Longitude) is { } terrain)
                bandThreshold = ClearOfTerrain(bandThreshold, terrain);
            contract.Parameters.Add(new ContractParameter
            {
                Id = contract.Parameters.Count + 1,
                Kind = ParameterKind.SurveyPoint,
                Body = option.Body.Name,
                Latitude = spot.Latitude,
                Longitude = spot.Longitude,
                RangeMetres = SurveyRadius(def, option.Band, precise, siteDistance),
                Band = option.Band,
                BandThreshold = bandThreshold,
                ExperimentId = option.Param.First("Experiment"),
                NeedsEva = IsTrue(option.Param.First("EVARequired")),
                NeedsCrew = IsTrue(option.Param.First("CrewRequired")),
                SiteName = "@" + ContractTextKeys.SurveySite + "|" + dataName,
                TitleKey = option.Param.First("Description")!,
                TitleArgs = new List<string>(),
            });
        }
        if (contract.Parameters.Count == 0)
            return null;
        if (contract.Parameters.Count > 1)
        {
            contract.TitleKey = ContractTextKeys.SurveyTitleMany;
            contract.SynopsisKey = ContractTextKeys.SurveySynopsisMany;
            contract.SynopsisArgs = new List<string> { dataName, anomalyName, body0.Name, resultName };
        }
        // Plan 782 (our own design, owner principles of 2026-10-29): the funds are priced per waypoint (place x distance from the launch site), stars set only how many there are; science and reputation keep the
        // install's per-waypoint rewards times the place and the mean distance factor.
        var meanDistance = waypoints.Average(w => Pricing.SurveyDistanceFactor(w.DistanceMetres));
        var rewards = SurveyRewards(def, definitionPick, prestige, PlaceFactor(body0, landing: waypoints.Any(w => w.Ground)), contract.Parameters.Count, meanDistance);
        var surveyPay = Pricing.SurveyPay(body0, waypoints);
        var installRewardFunds = rewards.RewardFunds;
        rewards.AdvanceFunds = System.Math.Round(surveyPay * _tuning.AdvanceShare);
        rewards.RewardFunds = System.Math.Round(surveyPay) - rewards.AdvanceFunds;
        // The install's own failure-to-reward ratio of the survey applies to the new pay.
        rewards.FailureFunds = installRewardFunds > 0.0 ? System.Math.Round(surveyPay * rewards.FailureFunds / installRewardFunds) : 0.0;
        contract.Rewards = rewards;
        if (anyPrecise)
            contract.Prestige = (ContractPrestige)System.Math.Min((int)ContractPrestige.Exceptional, (int)prestige + _tuning.SurveyPreciseStarBonus);
        return contract;
    }

    /// <summary>The survey's rewards: the definition's own numbers once, plus the data's per-waypoint reward for each waypoint (<c>[H]</c> reading: the two add up), then the prestige and body factors.</summary>
    public ContractRewards SurveyRewards(ContractTypeDef def, ContractRequestDef definition, ContractPrestige prestige, double bodyFactor, int waypoints, double typeMultiplier = 1.0)
    {
        var funds = _tuning.PrestigeFunds[prestige] * bodyFactor;
        var science = _tuning.PrestigeScience[prestige] * bodyFactor;
        var reputation = _tuning.PrestigeReputation[prestige] * bodyFactor;
        var fundsReward = definition.Number("FundsReward", def.Block("Funds", "DefaultReward")) + waypoints * def.Block("Funds", "WaypointDefaultReward");
        var scienceReward = definition.Number("ScienceReward", def.Block("Science", "DefaultReward")) + waypoints * def.Block("Science", "WaypointDefaultReward");
        var reputationReward = definition.Number("ReputationReward", def.Block("Reputation", "DefaultReward")) + waypoints * def.Block("Reputation", "WaypointDefaultReward");
        var reputationFailure = definition.Number("ReputationFailure", def.Block("Reputation", "DefaultFailure"));
        return new ContractRewards
        {
            AdvanceFunds = System.Math.Round(def.Block("Funds", "DefaultAdvance") * funds),
            RewardFunds = System.Math.Round(fundsReward * funds * typeMultiplier),
            FailureFunds = System.Math.Round(definition.Number("FundsFailure", def.Block("Funds", "DefaultFailure")) * funds),
            RewardScience = System.Math.Round(scienceReward * science * typeMultiplier, 1),
            RewardReputation = System.Math.Round(reputationReward * reputation * typeMultiplier),
            FailureReputation = System.Math.Round(reputationFailure * reputation),
            DeclineReputation = System.Math.Round(reputationFailure * reputation * _tuning.DeclineReputationFraction),
        };
    }

    // ---- station and base -------------------------------------------------------------------------------------------------------------

    private sealed record BuildRequest(ContractRequestDef Row, string Kind, string? PartName);

    private static string CapabilityKey(string capability) => capability switch
    {
        ContractCapabilities.Antenna => ContractTextKeys.CapabilityAntenna,
        ContractCapabilities.DockingPort => ContractTextKeys.CapabilityDock,
        _ => ContractTextKeys.CapabilityPower,
    };

    /// <summary>The argument that writes a list of capabilities as the install's joined phrase ("has an antenna and can generate power").</summary>
    public static string CapabilitiesPhrase(IReadOnlyList<string> capabilities)
    {
        if (capabilities.Count == 0)
            return "";
        var key = capabilities.Count switch { 1 => ContractTextKeys.JoinOne, 2 => ContractTextKeys.JoinTwo, _ => ContractTextKeys.JoinThree };
        return "@" + key + "|" + string.Join(",", capabilities.Select(CapabilityKey));
    }

    private Contract? MakeBuild(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep, bool station)
    {
        // Plan 783: once the player has stations (outposts) around a body, the install's ContextualChance offers to expand one of them instead of building another.
        if (MakeExpansion(book, world, def, allowed, rng, rep, station) is { } expansion)
            return expansion;
        // A station needs an orbit of its body; an outpost a landing there (home needs none) and, like everything that costs this much, an orbit of the home body first (<c>[H]</c>).
        var orbitedHome = world.Home is { } homeBody && book.Has("Orbit:" + homeBody.Name);
        var bodies = world.Bodies
            // Plan 636: an outpost is never built on the home body (owner's rule, [H]: the install's Base block names no exclusion).
            // Plan 783: an expansion of an existing vessel does not hold the body's new-build slot.
            .Where(b => !b.IsSun && (station ? book.Has("Orbit:" + b.Name) : orbitedHome && !b.IsHome && book.Has("Land:" + b.Name)) && !Duplicate(book, def.Name, c => c.Body == b.Name && !IsExpansion(c)))
            .ToList();
        if (bodies.Count == 0)
            return null;
        var body = rng.Pick(bodies);
        var prestige = PickPrestige(allowed, rep, rng);
        var crew = _tuning.BuildCrew.TryGetValue(prestige, out var wantedCrew) ? wantedCrew : 2;
        var capabilityCount = System.Math.Clamp(_tuning.BuildCapabilities.TryGetValue(prestige, out var wantedCaps) ? wantedCaps : 1, 0, ContractCapabilities.All.Length);
        // Plan 636: only capabilities the player has a part for; a build that asks for more than that is not offered yet.
        var pool = ContractCapabilities.All.Where(world.CapabilityUnlocked).ToList();
        if (pool.Count < capabilityCount)
            return null;
        // Plan 1488: a crewed build is offered only when a part with a seat is unlocked (any one will do: completion adds up the seats of the whole craft).
        if (crew > 0 && !world.CrewSeatUnlocked)
            return null;
        var capabilities = new List<string>();
        while (capabilities.Count < capabilityCount && pool.Count > 0)
        {
            var pick = rng.Pick(pool);
            pool.Remove(pick);
            capabilities.Add(pick);
        }
        capabilities.Sort(StringComparer.Ordinal);
        var capabilityUnits = Pricing.CapabilityUnits(capabilities);
        var vesselWord = "@" + (station ? ContractTextKeys.StationWord : ContractTextKeys.OutpostWord);
        var contract = new Contract
        {
            Body = body.Name,
            Prestige = prestige,
            TitleKey = station ? ContractTextKeys.StationTitle : ContractTextKeys.BaseTitle,
            TitleArgs = new List<string> { body.Name },
            SynopsisKey = station ? ContractTextKeys.StationSynopsis : ContractTextKeys.BaseSynopsis,
            SynopsisArgs = new List<string> { Id(crew), body.Name },
            CompleteKey = station ? ContractTextKeys.StationComplete : ContractTextKeys.BaseComplete,
            CompleteArgs = new List<string> { body.Name },
        };
        var build = new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.BuildVessel,
            Body = body.Name,
            VesselType = station ? "Station" : "Base",
            Goal = station ? SituationGoal.Orbit : SituationGoal.Landed,
            Count = crew,
            Capabilities = capabilities,
            TitleKey = ContractTextKeys.BuildParameter,
            // <<1>> is the place word, as in "Build a new orbital station" and "Build a new surface outpost" (7001020, 7001080) [H].
            TitleArgs = new List<string> { station ? "orbital" : "surface", vesselWord, CapabilitiesPhrase(capabilities) },
        };
        contract.Parameters.Add(build);

        double sciMult = 1.0, repMult = 1.0;
        // Plan 783: the install's variants of a new build: a mobile outpost (a rover: the build line adds motorized wheels) and an asteroid station (the build line adds a captured asteroid), each at the install's
        // chance for the prestige and with its funds, science and reputation multipliers.
        var variant = station ? ContractCapabilities.Asteroid : ContractCapabilities.Motorized;
        var variantFunds = 1.0;
        if (VariantOffered(def, world, prestige, station, rng))
        {
            build.Capabilities.Add(variant);
            var block = station ? "AsteroidMultiplier" : "MobileMultiplier";
            variantFunds = def.Block("Funds", block, 1.0);
            sciMult *= def.Block("Science", block, 1.0);
            repMult *= def.Block("Reputation", block, 1.0);
        }
        var request = PickBuildRequest(def, world, prestige, rng);
        if (request is not null && rng.NextDouble() < _tuning.BuildRequestChance)
        {
            AddRequestParameters(contract, request, world, vesselWord, prestige.ToString(), null);
            sciMult = request.Row.TierNumber(prestige.ToString(), "ScienceMultiplier", 1.0);
            repMult = request.Row.TierNumber(prestige.ToString(), "ReputationMultiplier", 1.0);
        }
        // Plan 782 (owner, 2026-10-29): price what is required, not just the place. A request's own funds multiplier no longer applies; its stored resources cost what lifting them costs (per tonne), a requested part
        // or crew trait its own price, all times the place's factor. A fuel depot around a far moon pays far more than an empty can in home orbit.
        var requiredTonnes = contract.Parameters.Where(p => p.Kind == ParameterKind.HasResource).Sum(p => (p.Amount ?? 0.0) * _tuning.ResourceTonnesPerUnit);
        var partRequests = contract.Parameters.Count(p => p.Kind == ParameterKind.HasPart);
        var crewRequests = contract.Parameters.Where(p => p.Kind == ParameterKind.HasCrewTrait).Sum(p => System.Math.Max(1, p.Count ?? 1));
        var buildPay = Pricing.BuildPay(body, station, crew, capabilityUnits, requiredTonnes, partRequests, crewRequests);
        contract.Rewards = Priced(def, prestige, buildPay * variantFunds, PlaceFactor(body, landing: !station), sciMult, repMult);
        if (contract.Parameters.Count > 1 && request is { Kind: "PART_REQUEST" } && request.Row.Number("MinimumScience") > 0.0)
            contract.Rewards.RewardScience = System.Math.Max(contract.Rewards.RewardScience, request.Row.Number("MinimumScience"));
        return contract;
    }

    /// <summary>
    /// Adds the companion parameter(s) of a request row (a part, a resource, a crew trait) to a build or an expansion. <paramref name="existing"/> is the vessel an expansion enlarges (plan 789): what it already
    /// holds of a resource or of a trait is added to the amount asked, so the request is "this much more" and not met on the day it is offered; null for a new build.
    /// </summary>
    private static void AddRequestParameters(Contract contract, BuildRequest request, ContractWorldInfo world, string vesselWord, string tier, VesselObservation? existing)
    {
        var row = request.Row;
        switch (request.Kind)
        {
            case "PART_REQUEST":
                contract.Parameters.Add(new ContractParameter
                {
                    Id = 2,
                    Kind = ParameterKind.HasPart,
                    PartName = request.PartName,
                    TitleKey = ContractTextKeys.SatellitePartParameter,
                    TitleArgs = new List<string> { row.First("PartDescription") ?? world.PartTitle(request.PartName ?? ""), vesselWord },
                });
                break;
            case "RESOURCE_REQUEST":
                var amount = row.TierNumber(tier, "Amount", 1000.0);
                // Plan 752 (our own design, an improvement on the original): a liquid fuel request is split between liquid fuel and oxidizer in the stock tank ratio, so the total stays the install amount and ordinary tanks meet it.
                var fuelRequest = row.First("Name") == "LiquidFuel";
                var fuelAmount = fuelRequest ? System.Math.Round(amount * StockFuelShare) : amount;
                fuelAmount += existing is null ? 0.0 : System.Math.Round(existing.ResourceAmount(row.First("Name") ?? ""));
                contract.Parameters.Add(new ContractParameter
                {
                    Id = 2,
                    Kind = ParameterKind.HasResource,
                    ResourceName = row.First("Name"),
                    Amount = fuelAmount,
                    TitleKey = ContractTextKeys.ResourceParameter,
                    TitleArgs = new List<string> { fuelAmount.ToString("N0", CultureInfo.InvariantCulture), row.First("Title") ?? row.First("Name") ?? "", vesselWord },
                });
                if (fuelRequest)
                {
                    var oxidizer = System.Math.Round(amount * (1.0 - StockFuelShare)) + (existing is null ? 0.0 : System.Math.Round(existing.ResourceAmount("Oxidizer")));
                    contract.Parameters.Add(new ContractParameter
                    {
                        Id = 3,
                        Kind = ParameterKind.HasResource,
                        ResourceName = "Oxidizer",
                        Amount = oxidizer,
                        TitleKey = ContractTextKeys.ResourceParameter,
                        TitleArgs = new List<string> { oxidizer.ToString("N0", CultureInfo.InvariantCulture), "Oxidizer", vesselWord },
                    });
                }
                break;
            default:
                var trait = row.First("Trait") ?? "Pilot";
                var number = (int)System.Math.Max(1.0, row.Number("Crew", 1.0))
                    + (existing is null ? 0 : existing.TraitsAboard.Count(t => string.Equals(t, trait, StringComparison.OrdinalIgnoreCase)));
                contract.Parameters.Add(new ContractParameter
                {
                    Id = 2,
                    Kind = ParameterKind.HasCrewTrait,
                    Trait = trait,
                    Count = number,
                    TitleKey = ContractTextKeys.CrewParameter,
                    TitleArgs = new List<string> { trait, vesselWord },
                });
                break;
        }
    }

    /// <summary>Liquid fuel share of a stock tank's propellant (0.9 of 0.9 + 1.1 units per unit of capacity; measured from the install's tank configs, plan 752).</summary>
    private const double StockFuelShare = 0.9 / 2.0;

    /// <summary>
    /// One of the type's request rows the player's parts and crew allow, chosen by the row's weight for the prestige (<c>null</c> when there is none). For an expansion (<paramref name="existing"/>, plan 789) a
    /// part the vessel already carries is not asked for again.
    /// </summary>
    private BuildRequest? PickBuildRequest(ContractTypeDef def, ContractWorldInfo world, ContractPrestige prestige, ContractRandom rng, VesselObservation? existing = null)
    {
        var eligible = new List<BuildRequest>();
        foreach (var row in def.Requests)
        {
            switch (row.Kind)
            {
                case "PART_REQUEST":
                    if (row.All("Part").FirstOrDefault(name => world.PartUnlocked(name) && (existing is null || !existing.Parts.Any(r => ContractPartNames.Same(r.Name, name)))) is { } part)
                        eligible.Add(new BuildRequest(row, row.Kind, part));
                    break;
                case "RESOURCE_REQUEST":
                    if (row.First("Name") is not null && ((row.All("Part").Any(world.PartUnlocked)) || (row.First("Module") is { } module && world.UnlockedPartHasModule?.Invoke(module) == true)))
                        eligible.Add(new BuildRequest(row, row.Kind, null));
                    break;
                case "CREW_REQUEST":
                    // The parts and modules the row lists encourage the request (<c>[H]</c>: they are required here, but a command module is always there).
                    if (row.First("Trait") is not null && (row.All("Part").Any(world.PartUnlocked) || (row.First("Module") is { } crewModule && world.UnlockedPartHasModule?.Invoke(crewModule) == true)))
                        eligible.Add(new BuildRequest(row, row.Kind, null));
                    break;
            }
        }
        if (eligible.Count == 0)
            return null;
        return eligible[rng.PickWeighted(eligible.Select(r => r.Row.TierNumber(prestige.ToString(), "Weight", 1.0)).ToList())];
    }

    // ---- tour -------------------------------------------------------------------------------------------------------------------------

    private sealed record TourStop(ContractBodyInfo Body, SituationGoal Goal);

    private Contract? MakeTour(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        if (!world.CanSpawnRescue || world.Home is null)
            return null;
        var prestige = PickPrestige(allowed, rep, rng);
        var stops = new List<TourStop>();
        foreach (var body in world.Bodies.Where(b => !b.IsSun))
        {
            // Plan 636: the original's tourists also ask for a short hop to space (suborbital) over the home body; only orbits were drawn before. [H]: the install's Tour block names no destination list.
            if (body.IsHome && book.Has("Space"))
                stops.Add(new TourStop(body, SituationGoal.Space));
            if (book.Has("Orbit:" + body.Name))
                stops.Add(new TourStop(body, SituationGoal.Orbit));
            if (book.Has("Flyby:" + body.Name) && !body.IsHome)
                stops.Add(new TourStop(body, SituationGoal.Flyby));
            if (book.Has("Land:" + body.Name) && !body.IsHome)
                stops.Add(new TourStop(body, SituationGoal.Landed));
        }
        // The harder the tour, the more it asks of the places: easy ones fly by or orbit, the hardest land.
        var preferred = prestige switch
        {
            ContractPrestige.Trivial => stops.Where(s => s.Goal != SituationGoal.Landed).ToList(),
            ContractPrestige.Significant => stops.Where(s => s.Goal != SituationGoal.Flyby).ToList(),
            _ => stops.Where(s => s.Goal == SituationGoal.Landed || (!s.Body.IsHome && s.Goal != SituationGoal.Space)).ToList(),
        };
        if (preferred.Count == 0)
            preferred = stops;
        if (preferred.Count == 0)
            return null;
        // Plan 636, owner design choice (departs from the original, whose tourists of one contract could have different destinations): every tourist of a contract takes the same trip, one destination and one kind of visit.
        var destinationCount = 1;
        var chosen = new List<TourStop>();
        var pool = preferred.ToList();
        while (chosen.Count < destinationCount && pool.Count > 0)
        {
            var pick = rng.Pick(pool);
            chosen.Add(pick);
            pool.RemoveAll(s => s.Body.Name == pick.Body.Name);
        }
        var touristCount = _tuning.TourTourists.TryGetValue(prestige, out var wantedTourists) ? wantedTourists : 1;
        var names = new List<string>();
        for (var i = 0; i < touristCount; i++)
        {
            var name = world.NewPersonName!(rng.Next(1_000_000) + i * 7919);
            var guard = 0;
            while (names.Contains(name) && guard++ < 20)
                name = world.NewPersonName(rng.Next(1_000_000) + guard * 104729);
            if (!names.Contains(name))
                names.Add(name);
        }
        if (names.Count == 0)
            return null;
        var home = world.Home.Name;
        var bodyNames = chosen.Select(c => c.Body.Name).ToList();
        // "to see the sights of Moon and Home": the install's text has the place for the list, and no word to start it, so the first body is written "of ...".
        var places = bodyNames.Count switch
        {
            1 => "of " + bodyNames[0],
            _ => "@" + ContractTextKeys.JoinTwo + "|of " + bodyNames[0] + "," + bodyNames[1],
        };
        var nameList = names.Count == 1 ? names[0] : names.Count == 2 ? "@" + ContractTextKeys.JoinTwo + "|" + names[0] + "," + names[1] : "@" + ContractTextKeys.JoinThree + "|" + names[0] + "," + names[1] + "," + names[2];
        var contract = new Contract
        {
            Body = chosen[0].Body.Name,
            Prestige = prestige,
            TitleKey = ContractTextKeys.TourTitle,
            TitleArgs = new List<string> { names[0] },
            SynopsisKey = ContractTextKeys.TourSynopsis,
            SynopsisArgs = new List<string> { nameList, Id(names.Count), places, "1" },
            CompleteKey = ContractTextKeys.TourComplete,
            CompleteArgs = new List<string> { nameList },
        };
        // Plan 744: each tourist has their own visits and their own trip home; they complete whenever that tourist is aboard a vessel that meets them, on any flight, together with the others or not.
        foreach (var person in names)
        {
            foreach (var stop in chosen)
            {
                contract.Parameters.Add(new ContractParameter
                {
                    Id = contract.Parameters.Count + 1,
                    Kind = ParameterKind.ReachSituation,
                    Body = stop.Body.Name,
                    Goal = stop.Goal,
                    People = new List<string> { person },
                    TitleKey = stop.Goal switch { SituationGoal.Landed => ContractTextKeys.LandOn, SituationGoal.Orbit => ContractTextKeys.OrbitOf, SituationGoal.Space => ContractTextKeys.SuborbitalOf, _ => ContractTextKeys.FlybyOf },
                    TitleArgs = new List<string> { stop.Body.Name },
                });
            }
            contract.Parameters.Add(new ContractParameter
            {
                Id = contract.Parameters.Count + 1,
                Kind = ParameterKind.ReturnPeople,
                Body = home,
                People = new List<string> { person },
                TitleKey = ContractTextKeys.TourReturnParameter,
                TitleArgs = new List<string> { Id(1), "1", home },
            });
        }
        var bodyFactor = chosen.Max(c => c.Body.RewardFactor);
        var fundsFactor = _tuning.PrestigeFunds[prestige] * bodyFactor;
        // Plan 748, our own design (an improvement on the original, [H] owner-chosen): the fare of each destination is place factor x (base + per tourist x tourists), summed;
        // reputation scales by the same place factors (a one-tourist home orbit stays at the install's base). The fare takes no prestige factor: more stars
        // already mean more tourists and harder trips (owner, 2026-10-29).
        // Plan 789: the place factor is plan 782's (landing, reach, fly-by, hop), not the recovery slot.
        var fare = chosen.Sum(c => Pricing.TourStopFactor(c.Body, c.Goal) * (_tuning.TourFareBase + _tuning.TourFarePerTourist * names.Count));
        var tripSum = chosen.Sum(c => Pricing.TourStopFactor(c.Body, c.Goal));
        var reputationFactor = _tuning.PrestigeReputation[prestige] * tripSum;
        contract.Rewards = new ContractRewards
        {
            AdvanceFunds = System.Math.Round(def.Block("Funds", "BaseAdvance") * fundsFactor),
            RewardFunds = System.Math.Round(fare),
            FailureFunds = System.Math.Round(def.Block("Funds", "BaseFailure") * fundsFactor),
            RewardScience = System.Math.Round(def.Block("Science", "BaseReward") * _tuning.PrestigeScience[prestige] * bodyFactor, 1),
            RewardReputation = System.Math.Round(def.Block("Reputation", "BaseReward") * reputationFactor),
            FailureReputation = System.Math.Round(def.Block("Reputation", "BaseFailure") * reputationFactor),
            DeclineReputation = System.Math.Round(def.Block("Reputation", "BaseFailure") * reputationFactor * _tuning.DeclineReputationFraction),
        };
        return contract;
    }
}
