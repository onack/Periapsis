// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Contracts;

/// <summary>One contract tuning value with its source (plan 421): <c>[C]</c> read from the install, <c>[H]</c> a stand-in the owner's observation will replace.</summary>
public sealed record ContractTuningRow(string Id, double Value, string Source, string Note);

/// <summary>
/// The numbers behind the generator and the engine (plan 421). Everything the install states is read from its <see cref="ContractsCatalogue"/> where it lives; everything it does not state is a
/// default here, in one place, labelled in <see cref="Rows"/> so an owner observation can correct it. Tests set the properties to fixed values.
/// </summary>
public sealed class ContractTuning
{
    public ContractTuning(ContractsCatalogue catalogue)
    {
        Catalogue = catalogue;
        OfferTarget = (int)System.Math.Round(catalogue.Setting("AverageAvailableContracts", 10.0));
        WeightDefault = catalogue.Setting("WeightDefault", 30.0);
        WeightMinimum = catalogue.Setting("WeightMinimum", 10.0);
        WeightMaximum = catalogue.Setting("WeightMaximum", 90.0);
        WeightAcceptDelta = catalogue.Setting("WeightAcceptDelta", 12.0);
        WeightDeclineDelta = catalogue.Setting("WeightDeclineDelta", -8.0);
        WeightWithdrawReadDelta = catalogue.Setting("WeightWithdrawReadDelta", -2.0);
        WeightWithdrawSeenDelta = catalogue.Setting("WeightWithdrawSeenDelta", -1.0);
        SubjectsToRepeat = (int)System.Math.Round(catalogue.Find(ContractTypes.Test)?.Number("SubjectsToRepeat", 6.0) ?? 6.0);
        HomeMilestoneFraction = catalogue.Find(ContractTypes.Progression)?.Number("PassiveBaseRatio", 0.2) ?? 0.2;
        BodyMilestoneFraction = catalogue.Find(ContractTypes.Progression)?.Number("PassiveBodyRatio", 0.3) ?? 0.3;
        // The only prestige tables in the file are the comet and rover types'; the comet detection's three rows (funds 1, 2, 3; science 1, 1.5, 2; reputation 1, 1.5, 2) stand in for every type.
        if (catalogue.Find("CometDetection") is { } comet)
        {
            PrestigeFunds[ContractPrestige.Significant] = comet.Tiers.TryGetValue("Significant", out var s) && s.TryGetValue("FundsMultiplier", out var sf) ? sf : PrestigeFunds[ContractPrestige.Significant];
            PrestigeFunds[ContractPrestige.Exceptional] = comet.Tiers.TryGetValue("Exceptional", out var e) && e.TryGetValue("FundsMultiplier", out var ef) ? ef : PrestigeFunds[ContractPrestige.Exceptional];
            PrestigeScience[ContractPrestige.Significant] = comet.Tiers.TryGetValue("Significant", out s) && s.TryGetValue("ScienceMultiplier", out var ss) ? ss : PrestigeScience[ContractPrestige.Significant];
            PrestigeScience[ContractPrestige.Exceptional] = comet.Tiers.TryGetValue("Exceptional", out e) && e.TryGetValue("ScienceMultiplier", out var es) ? es : PrestigeScience[ContractPrestige.Exceptional];
            PrestigeReputation[ContractPrestige.Significant] = comet.Tiers.TryGetValue("Significant", out s) && s.TryGetValue("ReputationMultiplier", out var sr) ? sr : PrestigeReputation[ContractPrestige.Significant];
            PrestigeReputation[ContractPrestige.Exceptional] = comet.Tiers.TryGetValue("Exceptional", out e) && e.TryGetValue("ReputationMultiplier", out var er) ? er : PrestigeReputation[ContractPrestige.Exceptional];
        }
    }

    public ContractsCatalogue Catalogue { get; }

    /// <summary>How many offers Mission Control tries to hold (the data's average).</summary>
    public int OfferTarget { get; set; }

    /// <summary>Offers made at least when anything is eligible, however low the target (<c>[H]</c>: a game must never be left with nothing to do).</summary>
    public int MinimumOffers { get; set; } = 2;

    /// <summary>How many offers of one type Mission Control holds at once, so a type with many subjects (part tests) does not crowd the list out (<c>[H]</c>; the install gives per-type caps of 1 or 9999 only).</summary>
    public int MaxOffersPerType { get; set; } = 3;

    /// <summary>The shortest time between two generation runs, days (<c>[H]</c>).</summary>
    public double GenerationIntervalDays { get; set; } = 1.0;

    /// <summary>Plan 588 (owner design, <c>[H]</c>; the install has no per-prestige offer count): the share of the offer target that is 2 stars once the progress allows them.</summary>
    public double SignificantShare { get; set; } = 0.25;

    /// <summary>The share of the offer target that is 3 stars once the progress allows them (8 offers: 2 of 2 stars and 1 of 3).</summary>
    public double ExceptionalShare { get; set; } = 0.125;

    /// <summary>How many offers of <paramref name="level"/> the pool is filled to hold.</summary>
    public int QuotaOf(ContractPrestige level) => level switch
    {
        ContractPrestige.Significant => (int)System.Math.Floor(OfferTarget * SignificantShare + 1e-9),
        ContractPrestige.Exceptional => (int)System.Math.Floor(OfferTarget * ExceptionalShare + 1e-9),
        _ => OfferTarget,
    };

    public double WeightDefault { get; set; }

    public double WeightMinimum { get; set; }

    public double WeightMaximum { get; set; }

    public double WeightAcceptDelta { get; set; }

    public double WeightDeclineDelta { get; set; }

    public double WeightWithdrawReadDelta { get; set; }

    public double WeightWithdrawSeenDelta { get; set; }

    /// <summary>How many other test subjects must be completed before a completed one is offered again (the data's <c>SubjectsToRepeat</c>, read as that).</summary>
    public int SubjectsToRepeat { get; set; }

    /// <summary>Share of a milestone's base reward paid for a milestone at the home body (the data's <c>PassiveBaseRatio</c>, <c>[H]</c> reading of the name).</summary>
    public double HomeMilestoneFraction { get; set; }

    /// <summary>
    /// Plan 789: share of a milestone's base reward paid when the step is reached at another body (the data's <c>PassiveBodyRatio</c>, <c>[H]</c> reading of the name, like <see cref="HomeMilestoneFraction"/>).
    /// The explore offer for the step pays the rest, so a step is paid once in all (it was paid in full and then again by the offer).
    /// </summary>
    public double BodyMilestoneFraction { get; set; } = 0.3;

    /// <summary>The share of a step paid when it is reached (the offer pays the rest): the home body's or another body's.</summary>
    public double MilestoneFraction(bool isHome) => isHome ? HomeMilestoneFraction : BodyMilestoneFraction;

    /// <summary>The funds multiplier by prestige (<c>[H]</c> stand-in, see the constructor).</summary>
    public Dictionary<ContractPrestige, double> PrestigeFunds { get; } = new() { [ContractPrestige.Trivial] = 1.0, [ContractPrestige.Significant] = 1.5, [ContractPrestige.Exceptional] = 2.0 };

    public Dictionary<ContractPrestige, double> PrestigeScience { get; } = new() { [ContractPrestige.Trivial] = 1.0, [ContractPrestige.Significant] = 1.5, [ContractPrestige.Exceptional] = 2.0 };

    public Dictionary<ContractPrestige, double> PrestigeReputation { get; } = new() { [ContractPrestige.Trivial] = 1.0, [ContractPrestige.Significant] = 1.5, [ContractPrestige.Exceptional] = 2.0 };

    /// <summary>How strongly an agent's mentality bends a contract's stakes (commercial: funds up, stern: reputation up, easy-going: reputation down), times the mentality's weight in <c>Agents.cfg</c> (<c>[H]</c>: the file's comments give the direction, not the size).</summary>
    public double MentalityStrength { get; set; } = 0.25;

    /// <summary>The share of a contract's failure penalty charged for cancelling it once accepted (<c>[H]</c>: the failure penalty in full).</summary>
    public double CancelPenaltyFraction { get; set; } = 1.0;

    /// <summary>The share of the reputation failure value charged for declining an offer (<c>[H]</c>: none; the difficulty's decline multiplier scales it).</summary>
    public double DeclineReputationFraction { get; set; }

    /// <summary>Probability that a satellite contract asks for an extra part when one is eligible (<c>[H]</c>).</summary>
    public double SatellitePartChance { get; set; } = 0.5;

    /// <summary>The stranded person's orbit above the atmosphere (or the surface, with none), as a share of the body's radius (<c>[H]</c>).</summary>
    public double RescueAltitudeRadiusFraction { get; set; } = 0.15;

    // ---- plan 426: survey, station, base and tour ----------------------------------------------------------------------------------

    /// <summary>How many waypoints a survey has, by prestige (<c>[H]</c>: the data has no count).</summary>
    public Dictionary<ContractPrestige, int> SurveyWaypoints { get; } = new() { [ContractPrestige.Trivial] = 1, [ContractPrestige.Significant] = 2, [ContractPrestige.Exceptional] = 3 };

    /// <summary>How far from the space centre an easy survey's waypoints can be, metres (<c>[H]</c>: the data says home surveys stay near the space centre while progress is low, not how near).</summary>
    public double SurveyHomeNearbyMetres { get; set; } = 12_000.0;

    /// <summary>The trigger range of a waypoint in the air below its threshold, metres (<c>[H]</c>: between the data's ground and high ranges).</summary>
    public double SurveyLowRangeMetres { get; set; } = 5_000.0;

    /// <summary>Plan 814: how far above the ground at a waypoint its altitude threshold must lie, metres (owner: a waypoint "below 1,500 m" over 2,000 m mountains cannot be met) [H].</summary>
    public double SurveyTerrainMarginMetres { get; set; } = 1_000.0;

    /// <summary>
    /// Survey types (plan 483, owner design choice; the data has one trigger range per band, which is the precise type's). A loose waypoint's radius is the data's range times its band's factor here, and it pays the normal reward.
    /// </summary>
    public Dictionary<WaypointBand, double> SurveyLooseRadiusFactor { get; } = new() { [WaypointBand.Ground] = 10.0, [WaypointBand.Low] = 2.0, [WaypointBand.High] = 2.0 };

    /// <summary>Plan 589: a loose ground waypoint's radius is clamp(this x distance from the space centre, min, max); this is the share of the distance (0.05: 30 km gives 1.5 km).</summary>
    public double SurveyGroundRadiusPerMetre { get; set; } = 0.05;

    /// <summary>Plan 589: the smallest loose ground radius, metres (near the space centre; the data's own range).</summary>
    public double SurveyGroundRadiusMinMetres { get; set; } = 500.0;

    /// <summary>Plan 589: the largest loose ground radius, metres (far away, 50 km and beyond; owner: 2-3 km is fine when far).</summary>
    public double SurveyGroundRadiusMaxMetres { get; set; } = 2_500.0;

    /// <summary>
    /// Plan 2355 slice B [H]: a waypoint nearer the launch site than this share of the home body's radius (surface distance) is always loose, with the normal reward. Stock 0.05 R = 30,000 m.
    /// </summary>
    public double SurveyPreciseMinDistanceRadiusFraction { get; set; } = 0.05;

    /// <summary>Plan 2355 slice B: the home body's radius the distance shares scale by (metres). The engine sets it from the home body; stock 600,000 m.</summary>
    public double HomeRadiusMetres { get; set; } = 600_000.0;

    /// <summary>The precise minimum distance in metres on the current home body.</summary>
    public double SurveyPreciseMinMetres => SurveyPreciseMinDistanceRadiusFraction * HomeRadiusMetres;

    /// <summary>The precise full distance in metres on the current home body.</summary>
    public double SurveyPreciseFullMetres => SurveyPreciseFullDistanceRadiusFraction * HomeRadiusMetres;

    /// <summary>The field-research travel near distance in metres on the current home body.</summary>
    public double FieldResearchTravelNearMetres => FieldResearchTravelNearRadiusFraction * HomeRadiusMetres;

    /// <summary>The field-research travel far distance in metres on the current home body.</summary>
    public double FieldResearchTravelFarMetres => FieldResearchTravelFarRadiusFraction * HomeRadiusMetres;

    /// <summary>Beyond the minimum distance, the chance that a waypoint is the precise type.</summary>
    public double SurveyPreciseChance { get; set; } = 0.5;

    /// <summary>The reward factor (funds, science and reputation) of a precise waypoint just past the minimum distance.</summary>
    public double SurveyPreciseRewardMultiplier { get; set; } = 2.0;

    /// <summary>The reward factor of a precise waypoint at or beyond <see cref="SurveyPreciseFullMetres"/>, and at a body with no known launch site.</summary>
    public double SurveyPreciseMaxRewardMultiplier { get; set; } = 3.0;

    /// <summary>The distance from the launch site at which the precise reward factor reaches its maximum, as a share of the home body's radius (stock 0.5 R = 300,000 m).</summary>
    public double SurveyPreciseFullDistanceRadiusFraction { get; set; } = 0.5;

    /// <summary>How many prestige steps (stars) a contract with a precise waypoint is raised above its normal prestige, capped at the highest.</summary>
    public int SurveyPreciseStarBonus { get; set; }

    /// <summary>The crew capacity a new station or outpost has to have, by prestige (<c>[H]</c>).</summary>
    public Dictionary<ContractPrestige, int> BuildCrew { get; } = new() { [ContractPrestige.Trivial] = 2, [ContractPrestige.Significant] = 4, [ContractPrestige.Exceptional] = 6 };

    /// <summary>How many of the three capabilities (antenna, docking port, power) a new station or outpost has to have, by prestige (<c>[H]</c>).</summary>
    public Dictionary<ContractPrestige, int> BuildCapabilities { get; } = new() { [ContractPrestige.Trivial] = 1, [ContractPrestige.Significant] = 2, [ContractPrestige.Exceptional] = 3 };

    /// <summary>The chance that a station or outpost contract carries one request row (a part, a resource or crew) (<c>[H]</c>).</summary>
    public double BuildRequestChance { get; set; } = 0.6;

    /// <summary>How many tourists a tour carries, by prestige (<c>[H]</c>).</summary>
    public Dictionary<ContractPrestige, int> TourTourists { get; } = new() { [ContractPrestige.Trivial] = 1, [ContractPrestige.Significant] = 2, [ContractPrestige.Exceptional] = 3 };

    /// <summary>How many destinations a tour visits, by prestige (<c>[H]</c>).</summary>
    public Dictionary<ContractPrestige, int> TourDestinations { get; } = new() { [ContractPrestige.Trivial] = 1, [ContractPrestige.Significant] = 1, [ContractPrestige.Exceptional] = 2 };

    /// <summary>Plan 748, our own design (an improvement on the original, <c>[H]</c> owner-chosen): a tour's fare per destination is body factor x (base + per tourist x tourists) x trip factor.</summary>
    public double TourFareBase { get; set; } = 10_000;

    /// <summary>Plan 748, our own design (<c>[H]</c> owner-chosen): the part of a tour's fare each tourist adds.</summary>
    public double TourFarePerTourist { get; set; } = 6_000;

    /// <summary>
    /// Plan 748, our own design (<c>[H]</c> owner-chosen): the fare and reputation factor of a trip by what it asks: suborbital hop 0.6, flyby 0.7, orbit 1.0. Plan 789: a landing is 1.0 too, because
    /// the place factor (<see cref="ContractPricing.TourStopFactor"/>) already carries the landing's delta-v and risk (it was 2.5 on the recovery slot).
    /// </summary>
    public double TourTripFactor(SituationGoal goal) => goal switch
    {
        SituationGoal.Space => 0.6,
        SituationGoal.Flyby => 0.7,
        _ => 1.0,
    };

    // ---- plan 782: the rebalance (our own design, owner principles of 2026-10-29, all [H]) ----------------------------------------------

    /// <summary>Delta-v that multiplies a contract's pay by e (see <see cref="ContractPricing"/>).</summary>
    public double DvScale { get; set; } = 1800.0;

    /// <summary>The largest place factor, so no place pays without bound.</summary>
    public double FactorCap { get; set; } = 120.0;

    /// <summary>The share of a contract's total pay paid when it is accepted (the rest on completion).</summary>
    public double AdvanceShare { get; set; } = 0.3;

    /// <summary>The share of a part test's pay paid at acceptance.</summary>
    public double TestAdvanceShare { get; set; } = 0.4;

    /// <summary>The share of a part test's pay charged on failure.</summary>
    public double TestFailureShare { get; set; } = 0.25;

    public double TestBase { get; set; } = 40_000;

    public double ScienceBase { get; set; } = 22_000;

    /// <summary>Plan 789, <c>[H]</c>: what each different experiment a science contract asks for beyond the first adds to its base (the owner review's 14,000 + 8,000 x R is the base 22,000 at one result).</summary>
    public double SciencePerResult { get; set; } = 8_000;

    public double FlagBase { get; set; } = 40_000;

    public double SatelliteBase { get; set; } = 40_000;

    public double RescueBase { get; set; } = 40_000;

    /// <summary>A part recovery pays this many times a person's rescue at the same place (a rendezvous, a grab, no crew gained).</summary>
    public double PartRecoveryFactor { get; set; } = 1.6;

    public double SurveyBase { get; set; } = 20_000;

    public double SurveyPerWaypoint { get; set; } = 25_000;

    public double MilestoneBase { get; set; } = 50_000;

    public double StationBase { get; set; } = 60_000;

    public double StationPerCrew { get; set; } = 10_000;

    public double StationPerCapability { get; set; } = 8_000;

    public double OutpostBase { get; set; } = 75_000;

    public double OutpostPerCrew { get; set; } = 12_000;

    public double OutpostPerCapability { get; set; } = 10_000;

    /// <summary>
    /// Plan 789, <c>[H]</c>: what one capability costs as a share of the per-capability price, by what it takes to build: an antenna is one part (0.75), a docking port needs a station built around it (1.0), power
    /// generation needs panels and batteries for the whole crew (1.25). The three weigh 3.0 together, as the flat price did.
    /// </summary>
    public double CapabilityWeight(string capability) => capability switch
    {
        ContractCapabilities.Antenna => 0.75,
        ContractCapabilities.Power => 1.25,
        _ => 1.0,
    };

    /// <summary>What lifting a tonne of required resources to the place costs, times the place's factor.</summary>
    public double ResourceTonnePrice { get; set; } = 3_000;

    /// <summary>Tonnes per unit of a required resource (stock fuel and oxidizer: 5 kg a unit).</summary>
    public double ResourceTonnesPerUnit { get; set; } = 0.005;

    /// <summary>Plan 783: the seats an expansion adds to a station or an outpost, by prestige (<c>[H]</c>: the install names the type, not the numbers).</summary>
    public Dictionary<ContractPrestige, int> ExpandCrew { get; } = new() { [ContractPrestige.Trivial] = 2, [ContractPrestige.Significant] = 3, [ContractPrestige.Exceptional] = 4 };

    /// <summary>Plan 783 (<c>[H]</c>): an expansion's pay is the new build's base times this, plus the new build's price per seat and per capability it adds, times the place's factor.</summary>
    public double ExpansionBaseShare { get; set; } = 0.4;

    /// <summary>Plan 783, field research (our own design, <c>[H]</c>): the most offers of the type at once, one per star level.</summary>
    public int FieldResearchMaxOffers { get; set; } = 2;

    /// <summary>Plan 783: the least science a subject must still give for field research to ask for it.</summary>
    public double FieldResearchMinScience { get; set; } = 1.0;

    /// <summary>Plan 783: the share of a subject's remaining science the contract asks to be gathered (a result transmitted at a loss still counts).</summary>
    public double FieldResearchValueShare { get; set; } = 0.8;

    /// <summary>Plan 783: field research pay per experiment = the science base times this times the place and situation factors.</summary>
    public double FieldResearchShare { get; set; } = 0.7;

    /// <summary>Plan 801 (owner design choice, <c>[H]</c>): field research units at the home body, in multiples of base x share: landed or splashed near the space centre.</summary>
    public double FieldResearchHomeSurface { get; set; } = 0.2;

    /// <summary>Plan 801 (<c>[H]</c>): home body, flying low (below the air's upper layer, a quarter of the way up).</summary>
    public double FieldResearchHomeFlyingLow { get; set; } = 0.3;

    /// <summary>Plan 801 (<c>[H]</c>): home body, flying high.</summary>
    public double FieldResearchHomeFlyingHigh { get; set; } = 0.5;

    /// <summary>Plan 801 (<c>[H]</c>): home body, in space low. Above every home surface place: at home space is harder than the ground (owner).</summary>
    public double FieldResearchHomeSpaceLow { get; set; } = 0.8;

    /// <summary>Plan 801 (<c>[H]</c>): home body, in space high.</summary>
    public double FieldResearchHomeSpaceHigh { get; set; } = 1.0;

    /// <summary>Plan 801 (owner design choice, <c>[H]</c>): distance from the launch site, as a share of the home body's radius, at or under which a surface line has no travel bonus (stock 0.025 R = 15,000 m).</summary>
    public double FieldResearchTravelNearRadiusFraction { get; set; } = 0.025;

    /// <summary>Plan 801 (<c>[H]</c>): distance, as a share of the home body's radius, at which the travel factor reaches its maximum (stock 2 R = 1,200,000 m, about a third of the stock half circumference).</summary>
    public double FieldResearchTravelFarRadiusFraction { get; set; } = 2.0;

    /// <summary>Plan 801 (<c>[H]</c>): the travel factor of a surface line at or beyond the far distance (1 at or under the near one, linear between). 3 x 0.2 = 0.6 stays under home space low (0.8).</summary>
    public double FieldResearchTravelMaxFactor { get; set; } = 3.0;

    /// <summary>Plan 801 (owner, <c>[H]</c>): away from home a surface line pays at least this times the space-high line of the same body (landing and returning is harder than orbiting).</summary>
    public double FieldResearchSurfaceOverSpace { get; set; } = 1.1;

    /// <summary>Plan 790, the install's ARM type (<c>[H]</c> numbers): the size classes (0..8, A..I) a recovery asks for, by prestige. The install says "Class X" in its texts and names no class per difficulty.</summary>
    public Dictionary<ContractPrestige, (int Min, int Max)> ArmClasses { get; } = new() { [ContractPrestige.Trivial] = (0, 2), [ContractPrestige.Significant] = (2, 4), [ContractPrestige.Exceptional] = (3, 6) };

    /// <summary>Plan 790: an asteroid recovery's pay is this base times (1 + <see cref="ArmPerClass"/> x the class index) times the place's factor (a landing the landing's, an orbit the reach's).</summary>
    public double ArmBase { get; set; } = 80_000;

    /// <summary>Plan 790: each size class above A adds this share of the base to an asteroid recovery's pay.</summary>
    public double ArmPerClass { get; set; } = 0.25;

    /// <summary>Plan 790: the pay of one mapped object (funds) before the install's <c>ScanTypeBaseMultiplier</c> or <c>ScanTypeClassMultiplier</c> (a base scan 0.25, a class scan 0.3).</summary>
    public double SentinelBase { get; set; } = 12_000;

    /// <summary>Plan 790: the chance (percent) that a mapping contract asks for one size class rather than any object (<c>[H]</c>; the install has the class variant, not its chance).</summary>
    public double SentinelClassChance { get; set; } = 40;

    /// <summary>Plan 1120: the chance (percent, after the class variant's) that a mapping contract asks for objects above an inclination or an eccentricity, half and half (<c>[H]</c>).</summary>
    public double SentinelOrbitChance { get; set; } = 20;

    public double PartRequestPrice { get; set; } = 10_000;

    public double CrewRequestPrice { get; set; } = 6_000;

    /// <summary>A part test's stars only add a small share: 1, 1.25, 1.5 (the repeat rule is what the stars are for).</summary>
    public double TestPrestigeFactor(ContractPrestige prestige) => prestige switch { ContractPrestige.Significant => 1.25, ContractPrestige.Exceptional => 1.5, _ => 1.0 };

    /// <summary>How many attempts a survey makes at a waypoint that still leaves science to gain (owner, 2026-10-30) before it takes a random one.</summary>
    public int SurveyScienceAttempts { get; set; } = 30;

    /// <summary>The least science (points) a survey waypoint's experiment must still be able to bank for the waypoint to count as paying.</summary>
    public double SurveyMinScience { get; set; } = 0.05;

    /// <summary>Seconds in a day: the home body's day, as the date display counts it.</summary>
    public double DaySeconds { get; set; } = TrackingStationModel.DaySeconds;

    public IReadOnlyList<ContractTuningRow> Rows() => new[]
    {
        new ContractTuningRow("offerTarget", OfferTarget, "[C]", "AverageAvailableContracts of Contracts.cfg."),
        new ContractTuningRow("minimumOffers", MinimumOffers, "[H]", "Offers made whenever a type is eligible, whatever the target. No data."),
        new ContractTuningRow("maxOffersPerType", MaxOffersPerType, "[H]", "A type holds at most this many offers at once (the install's per-type caps are 1 or 9999). Owner observation: how the list is spread over types."),
        new ContractTuningRow("generationIntervalDays", GenerationIntervalDays, "[H]", "How often offers are topped up. No data; owner observation of how fast the list refills."),
        new ContractTuningRow("weightDefault", WeightDefault, "[C]", "WeightDefault; min, max, accept, decline and withdraw deltas are read from the same file."),
        new ContractTuningRow("subjectsToRepeat", SubjectsToRepeat, "[C]", "SubjectsToRepeat of the Test type, read as: another test must be done this many times before a completed one is offered again."),
        new ContractTuningRow("homeMilestoneFraction", HomeMilestoneFraction, "[H]", "PassiveBaseRatio of the Progression block read as the share paid for a milestone at the home body. The name is the only evidence."),
        new ContractTuningRow("bodyMilestoneFraction", BodyMilestoneFraction, "[H]", "Plan 789: PassiveBodyRatio of the Progression block read as the share paid when a step is reached at another body; the explore offer pays the rest (a step was paid in full and again by the offer). The name is the only evidence."),
        new ContractTuningRow("prestigeFundsSignificant", PrestigeFunds[ContractPrestige.Significant], "[H]", "The comet detection type's Significant funds multiplier stands in for every type; owner observation of rewards by prestige."),
        new ContractTuningRow("prestigeFundsExceptional", PrestigeFunds[ContractPrestige.Exceptional], "[H]", "As above."),
        new ContractTuningRow("cancelPenaltyFraction", CancelPenaltyFraction, "[H]", "Cancelling costs the failure penalties in full. Owner observation: the cancel penalty shown."),
        new ContractTuningRow("declineReputationFraction", DeclineReputationFraction, "[H]", "Declining costs no reputation by default; the difficulty page has a decline penalty multiplier, its base size is unknown. Owner observation."),
        new ContractTuningRow("satellitePartChance", SatellitePartChance, "[H]", "How often a satellite contract asks for an extra part."),
        new ContractTuningRow("surveyWaypoints", SurveyWaypoints[ContractPrestige.Exceptional], "[H]", "A survey has 1, 2 or 3 waypoints by prestige. The data has no count; the reward per waypoint and the trigger ranges are read. Owner observation."),
        new ContractTuningRow("surveyHomeNearbyMetres", SurveyHomeNearbyMetres, "[H]", "Easy home surveys put waypoints this near the space centre (the data only says they stay near while progress is low)."),
        new ContractTuningRow("surveyLowRangeMetres", SurveyLowRangeMetres, "[H]", "Trigger range of a waypoint in the air or below a body's threshold; the data's ground and high ranges (500 and 15,000 m) are read."),
        new ContractTuningRow("surveyTerrainMarginMetres", SurveyTerrainMarginMetres, "[H]", "How far above the ground at a waypoint its altitude threshold lies at least (plan 814)."),
        new ContractTuningRow("surveyLooseRadiusGround", SurveyLooseRadiusFactor[WaypointBand.Ground], "[H]", "Plan 483, superseded for the ground band by plan 589 (unused there); low and high bands: a loose waypoint's radius is the data's range times their own factor."),
        new ContractTuningRow("surveyGroundRadiusPerMetre", SurveyGroundRadiusPerMetre, "[H]", "Plan 589, owner design choice: a loose ground waypoint's radius is clamp(this x distance from the space centre, min, max)."),
        new ContractTuningRow("surveyGroundRadiusMinMetres", SurveyGroundRadiusMinMetres, "[H]", "Plan 589: smallest loose ground radius (near the space centre)."),
        new ContractTuningRow("surveyGroundRadiusMaxMetres", SurveyGroundRadiusMaxMetres, "[H]", "Plan 589: largest loose ground radius (far away; owner: 2-3 km)."),
        new ContractTuningRow("surveyPreciseMinDistanceRadiusFraction", SurveyPreciseMinDistanceRadiusFraction, "[H]", "Plan 483, scaled by the home radius (plan 2355): a survey waypoint nearer the launch site than this share of the home body's radius is always loose with the normal reward (0.05 R = 30 km at stock)."),
        new ContractTuningRow("surveyPreciseChance", SurveyPreciseChance, "[H]", "Plan 483:past the minimum distance, how often a waypoint is the precise type."),
        new ContractTuningRow("surveyPreciseRewardMultiplier", SurveyPreciseRewardMultiplier, "[H]", "Plan 483:funds, science and reputation factor of a precise waypoint just past the minimum distance, rising to the maximum at the full distance."),
        new ContractTuningRow("surveyPreciseMaxRewardMultiplier", SurveyPreciseMaxRewardMultiplier, "[H]", "Plan 483:the precise reward factor at the full distance and at a body with no launch site."),
        new ContractTuningRow("surveyPreciseFullDistanceRadiusFraction", SurveyPreciseFullDistanceRadiusFraction, "[H]", "Plan 483, scaled by the home radius (plan 2355): distance from the launch site, as a share of the home body's radius, at which the precise reward factor is at its maximum (0.5 R = 300 km at stock)."),
        new ContractTuningRow("surveyPreciseStarBonus", SurveyPreciseStarBonus, "[H]", "Plan 483:a survey with a precise waypoint shows this many more stars (prestige steps) than a loose one."),
        new ContractTuningRow("buildCrew", BuildCrew[ContractPrestige.Exceptional], "[H]", "Crew capacity of a new station or outpost: 2, 4 or 6 by prestige. The data names the request kinds, not the numbers. Owner observation."),
        new ContractTuningRow("buildCapabilities", BuildCapabilities[ContractPrestige.Exceptional], "[H]", "How many of antenna, docking port and power a new station or outpost needs: 1, 2 or 3 by prestige."),
        new ContractTuningRow("buildRequestChance", BuildRequestChance, "[H]", "How often a station or outpost contract carries one part, resource or crew request row (the rows and their weights are read)."),
        new ContractTuningRow("tourTourists", TourTourists[ContractPrestige.Exceptional], "[H]", "Tourists on a tour: 1, 2 or 3 by prestige."),
        new ContractTuningRow("tourDestinations", TourDestinations[ContractPrestige.Exceptional], "[H]", "Destinations on a tour: 1, 1 or 2 by prestige; the fare is plan 748's own design (owner-chosen), see tourFareBase."),
        new ContractTuningRow("tourFareBase", TourFareBase, "[H]", "Plan 748, our own design (an improvement on the original, whose fare is a flat DefaultFare per tourist and destination): fare per destination = place factor x (base + per-tourist x tourists), summed over destinations, with no prestige factor (owner 2026-10-29); the place factor is plan 782's (orbit the reach, flyby 0.7 of it, a hop to space 0.6, a landing the landing's factor, plan 789); reputation scales by the same place factors. Owner design decision 2026-10-29."),
        new ContractTuningRow("tourFarePerTourist", TourFarePerTourist, "[H]", "Plan 748, our own design: what each tourist adds to the fare base."),
        new ContractTuningRow("dvScale", DvScale, "[H]", "Plan 782, our own design: a place's pay factor is exp(delta-v beyond the home orbit / this), capped at factorCap; the delta-v is worked out from the body data (ContractPricing.ComputeAll)."),
        new ContractTuningRow("factorCap", FactorCap, "[H]", "Plan 782: the largest place factor."),
        new ContractTuningRow("advanceShare", AdvanceShare, "[H]", "Plan 782: share of a contract's total pay paid at acceptance (parts tests 40 %), failure 25 % of the pay."),
        new ContractTuningRow("testBase", TestBase, "[H]", "Plan 782: part test pay = base x situation factor (pad 0.15 .. orbit 1) x place; stars 1, 1.25, 1.5."),
        new ContractTuningRow("scienceBase", ScienceBase, "[H]", "Plan 782: science contract pay = base x place (home space half, home surface 0.15); plan 789: for R different experiments the base is 14,000 + 8,000 x R (22,000 at one)."),
        new ContractTuningRow("sciencePerResult", SciencePerResult, "[H]", "Plan 789: each different experiment beyond the first a science contract asks for (1, 2 or 3 by stars) adds this to its base."),
        new ContractTuningRow("flagBase", FlagBase, "[H]", "Plan 782: flag pay = base x (home 0.25, else the landing's factor)."),
        new ContractTuningRow("satelliteBase", SatelliteBase, "[H]", "Plan 782: satellite pay = base x orbit factor (equatorial 1, polar 1.3, specific 1.4) x reach; no home multiplier."),
        new ContractTuningRow("rescueBase", RescueBase, "[H]", "Plan 782: a person in orbit = base x reach; a part 1.6 times that; a part on a surface the whole landing-and-return factor; a compound adds half a rescue."),
        new ContractTuningRow("surveyBase", SurveyBase, "[H]", "Plan 782: survey pay = base + per-waypoint x sum of (place x distance factor 1 .. 2); stars set only the count of waypoints."),
        new ContractTuningRow("milestoneBase", MilestoneBase, "[H]", "Plan 782: milestone pay = base x goal (launch 0.15, space 0.6, splash 0.5, fly-by 0.7, orbit 1, landing 1.5) x place."),
        new ContractTuningRow("capabilityWeightPower", CapabilityWeight(ContractCapabilities.Power), "[H]", "Plan 789: a capability counts by what it takes to build in the per-capability price: antenna 0.75, docking port 1.0, power 1.25 (the three weigh 3.0 together, as the flat price did). Counts of ports or watts are not asked, so not priced."),
        new ContractTuningRow("stationBase", StationBase, "[H]", "Plan 782: station pay = reach x (base + per crew + per capability + required tonnes x tonne price + part and crew requests); an outpost the same with its own numbers and the landing's factor."),
        new ContractTuningRow("expandCrew", ExpandCrew[ContractPrestige.Exceptional], "[H]", "Plan 783: seats an expansion of a station or an outpost adds: 2, 3 or 4 by prestige. The chance of an expansion offer (ContextualChance, 75 %, full at 2 assets), of a mobile outpost and of an asteroid station are the install's own [C]."),
        new ContractTuningRow("expansionBaseShare", ExpansionBaseShare, "[H]", "Plan 783: expansion pay = place x (share x the new build's base + its per-seat and per-capability prices for what is added)."),
        new ContractTuningRow("fieldResearchMaxOffers", FieldResearchMaxOffers, "[H]", "Plan 783, our own design (owner wish, 2026-10-29): field research is offered at most twice at once, one per star level; 1, 2 or 3 stars ask for 1, 2 or 3 different experiments at one place."),
        new ContractTuningRow("fieldResearchMinScience", FieldResearchMinScience, "[H]", "Plan 783: a subject must still be worth this much science to be asked for."),
        new ContractTuningRow("fieldResearchHomeSurface", FieldResearchHomeSurface, "[H]", "Plan 801, owner design choice: home-body units of a field research line: surface 0.2, flying low 0.3, flying high 0.5, space low 0.8, space high 1.0 (space above the ground at home)."),
        new ContractTuningRow("fieldResearchTravelMaxFactor", FieldResearchTravelMaxFactor, "[H]", "Plan 801, owner design choice: a home surface line's pay grows linearly from 1 (within 15 km of the launch site) to this (1,200 km or more) with the great-circle distance to the nearest cell of its biome."),
        new ContractTuningRow("fieldResearchSurfaceOverSpace", FieldResearchSurfaceOverSpace, "[H]", "Plan 801, owner: away from home a surface line pays at least this times the space-high line of that body."),
        new ContractTuningRow("fieldResearchValueShare", FieldResearchValueShare, "[H]", "Plan 783: the science a research line asks for, as a share of what the subject would still bank (the owner's draft, 0.8)."),
        new ContractTuningRow("fieldResearchShare", FieldResearchShare, "[H]", "Plan 783: pay per experiment = science base x this x place x situation; plan 801 raised it 0.6 to 0.7 (owner: paid a tad too little)."),
        new ContractTuningRow("armClasses", ArmClasses[ContractPrestige.Exceptional].Max, "[H]", "Plan 790: the asteroid recovery asks for a class A to C (one star), C to E (two) or D to G (three) asteroid. The chance of a home landing (20 %), of a solar ejection and the multipliers are the install's own [C] (plan 1120 builds the ejection)."),
        new ContractTuningRow("armBase", ArmBase, "[H]", "Plan 790: asteroid recovery pay = base x (1 + per-class x class index) x place (an orbit the reach, a landing the landing's factor; home 1)."),
        new ContractTuningRow("armPerClass", ArmPerClass, "[H]", "Plan 790: the share of the base each class above A adds."),
        new ContractTuningRow("sentinelBase", SentinelBase, "[H]", "Plan 790: a mapping contract pays this x the objects x the install's ScanTypeBaseMultiplier (0.25) or ScanTypeClassMultiplier (0.3) [C]; the objects are the install's MinAsteroids and MaxAsteroids of the prestige [C]."),
        new ContractTuningRow("sentinelClassChance", SentinelClassChance, "[H]", "Plan 790: how often a mapping contract asks for one size class (the install has the variant, not its chance)."),
        new ContractTuningRow("sentinelOrbitChance", SentinelOrbitChance, "[H]", "Plan 1120: how often a mapping contract asks for objects above an inclination or an eccentricity (half each, multiplier 0.35 each [C]); the limit is 1/6, 1/3 or 1/2 of the ceiling the spawner draws below, by stars."),
        new ContractTuningRow("rescueAltitudeRadiusFraction", RescueAltitudeRadiusFraction, "[H]", "Where the stranded person is put, as a share of the body radius above the atmosphere."),
    };
}
