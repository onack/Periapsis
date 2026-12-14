// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Contracts;

namespace Periapsis.Sim.Contracts;

/// <summary>
/// Makes contract offers (plan 421, career step 09). It owns no state: given the book (progress, the tests already done, the offers already out), what the game knows (<see cref="ContractWorldInfo"/>),
/// a seeded random source and a type, it returns a new offer or null when that type has nothing eligible. The install supplies every base number (<see cref="ContractsCatalogue"/>); what it does not
/// (prestige choice, body scaling, where a satellite goes) is in <see cref="ContractTuning"/> or stated in <c>docs/36</c> section 6 as a labelled stand-in.
/// </summary>
public sealed partial class ContractGenerator
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly ContractSituation[] AllSituations =
    {
        ContractSituation.Landed, ContractSituation.Splashed, ContractSituation.PreLaunch, ContractSituation.Flying,
        ContractSituation.SubOrbital, ContractSituation.Orbiting, ContractSituation.Escaping,
    };

    private readonly ContractTuning _tuning;
    private readonly ContractsCatalogue _catalogue;

    public ContractGenerator(ContractTuning tuning)
    {
        _tuning = tuning;
        _catalogue = tuning.Catalogue;
        Pricing = new ContractPricing(tuning);
    }

    /// <summary>Plan 782: the place and goal factors every type's pay is built from.</summary>
    public ContractPricing Pricing { get; }

    /// <summary>
    /// Plan 782: rewards of a contract whose total funds pay <paramref name="totalFunds"/> (our own design, <c>[H]</c>): the advance share is paid at acceptance and the rest on completion, a failure costs its share
    /// of the total. Science and reputation keep the install's base times the prestige and <paramref name="placeFactor"/>.
    /// </summary>
    public ContractRewards Priced(ContractTypeDef def, ContractPrestige prestige, double totalFunds, double placeFactor, double sciMult, double repMult, double? advanceShare = null, double? failureShare = null)
    {
        var r = Rewards(def, prestige, placeFactor, 1.0, sciMult, repMult);
        var advance = System.Math.Round(totalFunds * (advanceShare ?? _tuning.AdvanceShare));
        r.AdvanceFunds = advance;
        r.RewardFunds = System.Math.Round(totalFunds) - advance;
        // A type the install charges nothing for on failure (rescue, recovery) still charges nothing; one it does charge pays its share of the total.
        var installReward = def.Block("Funds", "BaseReward");
        var installRatio = installReward > 0.0 ? def.Block("Funds", "BaseFailure") / installReward : 0.0;
        r.FailureFunds = installRatio <= 0.0 ? 0.0 : System.Math.Round(totalFunds * (failureShare ?? installRatio));
        return r;
    }

    private double PlaceFactor(ContractBodyInfo body, bool landing) => body.IsHome ? 1.0 : landing ? Pricing.Land(body) : Pricing.Reach(body);

    // ---- progress ---------------------------------------------------------------------------------------------------------------------

    /// <summary>True when the player has been at <paramref name="body"/>: it is the home body, or an orbit, fly-by or landing there is a milestone.</summary>
    public static bool Reached(ContractBook book, ContractWorldInfo world, string body)
    {
        if (world.Find(body) is { IsHome: true })
            return true;
        return book.Has("Orbit:" + body) || book.Has("Flyby:" + body) || book.Has("Land:" + body);
    }

    /// <summary>The prestiges the player's progress allows: significant once an orbit of the home body is done, exceptional once another body is reached (<c>[H]</c>).</summary>
    public static IReadOnlyList<ContractPrestige> Allowed(ContractBook book, ContractWorldInfo world)
    {
        var list = new List<ContractPrestige> { ContractPrestige.Trivial };
        var home = world.Home?.Name;
        // Plan 588 (owner): the first orbit unlocks both harder levels; the offers' mix (ContractTuning.QuotaOf) decides how many of each.
        if (home is not null && book.Has("Orbit:" + home))
        {
            list.Add(ContractPrestige.Significant);
            list.Add(ContractPrestige.Exceptional);
        }
        else if (world.Bodies.Any(b => !b.IsHome && !b.IsSun && Reached(book, world, b.Name)))
        {
            list.Add(ContractPrestige.Significant);
            list.Add(ContractPrestige.Exceptional);
        }
        return list;
    }

    /// <summary>
    /// Picks a prestige from <paramref name="allowed"/>: trivial weighs 3 (halved for each harder prestige the progress allows), significant 2 and exceptional 1, with reputation shifting the weight toward the harder ones as it rises (<c>[H]</c>; the data has no curve).
    /// </summary>
    public static ContractPrestige PickPrestige(IReadOnlyList<ContractPrestige> allowed, double reputationFraction, ContractRandom rng, ContractPrestige minimum = ContractPrestige.Trivial)
    {
        var usable = allowed.Where(p => p >= minimum).ToList();
        if (usable.Count == 0)
            usable = allowed.ToList();
        var f = System.Math.Clamp(reputationFraction, 0.0, 1.0);
        // Plan 588: progress moves the weight too. Each harder prestige the player's progress allows halves the easy contracts' weight, so after the first orbit one offer in three is easy rather than three in five.
        var easy = 3.0 * System.Math.Pow(0.5, allowed.Count - 1);
        var weights = usable.Select(p => p switch
        {
            ContractPrestige.Trivial => easy,
            ContractPrestige.Significant => 2.0 * (0.5 + f),
            _ => 2.0 * f,
        }).ToList();
        return usable[rng.PickWeighted(weights)];
    }

    // ---- one offer --------------------------------------------------------------------------------------------------------------------

    /// <summary>A new offer of <paramref name="type"/>, or null when nothing of that type is eligible now.</summary>
    public Contract? TryMake(ContractBook book, ContractWorldInfo world, string type, ContractRandom rng, double ut, double reputationFraction)
    {
        // Plan 783: field research is our own type; the install has no block for it, so it reads the science type's rewards and expiry.
        if (_catalogue.Find(type == ContractTypes.FieldResearch ? ContractTypes.Science : type) is not { } def || world.Home is null)
            return null;
        if (TypeLimitReached(book, def, type))
            return null;
        var allowed = Allowed(book, world);
        var contract = type switch
        {
            ContractTypes.Flag => MakeFlag(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Science => MakeScience(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Test => MakeTest(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Satellite => MakeSatellite(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Recovery => MakeRescue(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Survey => MakeSurvey(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Station => MakeBuild(book, world, def, allowed, rng, reputationFraction, station: true),
            ContractTypes.Base => MakeBuild(book, world, def, allowed, rng, reputationFraction, station: false),
            ContractTypes.Tour => MakeTour(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.FieldResearch => MakeFieldResearch(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Arm => MakeArm(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.Sentinel => MakeSentinel(book, world, def, allowed, rng, reputationFraction),
            ContractTypes.CometDetection => MakeCometDetection(world, def, allowed, rng, reputationFraction),
            ContractTypes.CometSample => MakeCometSample(book, world, def, allowed, rng),
            _ => null,
        };
        if (contract is null)
            return null;
        contract.TypeName = type;
        contract.OfferedUt = ut;
        contract.State = ContractState.Offered;
        contract.Seed = (int)(rng.NextUInt64() & 0x7FFFFFFF);
        ApplyAgentAndTimes(contract, def, world, rng, ut);
        return contract;
    }

    private bool TypeLimitReached(ContractBook book, ContractTypeDef def, string type)
    {
        var offered = book.OfferedContracts.Count(c => c.TypeName == type);
        var active = book.ActiveContracts.Count(c => c.TypeName == type);
        if (offered >= _tuning.MaxOffersPerType)
            return true;
        // Plan 783: the science type's own caps are its own; field research is held by its own count (MakeFieldResearch).
        if (type == ContractTypes.FieldResearch)
            return false;
        if (def.Scalars.ContainsKey("MaximumAvailable") && offered >= def.Number("MaximumAvailable"))
            return true;
        if (def.Scalars.ContainsKey("MaximumActive") && active >= def.Number("MaximumActive"))
            return true;
        return def.Scalars.ContainsKey("MaximumExistent") && offered + active >= def.Number("MaximumExistent");
    }

    private static bool Duplicate(ContractBook book, string type, Func<Contract, bool> same) =>
        book.Contracts.Any(c => (c.State == ContractState.Offered || c.State == ContractState.Active) && c.TypeName == type && same(c));

    // ---- flag -------------------------------------------------------------------------------------------------------------------------

    private Contract? MakeFlag(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        var bodies = world.Bodies
            .Where(b => !b.IsSun && Reached(book, world, b.Name) && !book.Has("Flag:" + b.Name) && !Duplicate(book, def.Name, c => c.Body == b.Name))
            .ToList();
        if (bodies.Count == 0)
            return null;
        var body = rng.Pick(bodies);
        var prestige = body.IsHome ? ContractPrestige.Trivial : PickPrestige(allowed, rep, rng, ContractPrestige.Significant);
        var contract = new Contract
        {
            Body = body.Name,
            Prestige = prestige,
            TitleKey = ContractTextKeys.FlagTitle,
            TitleArgs = new List<string> { body.Name },
            SynopsisKey = ContractTextKeys.FlagSynopsis,
            SynopsisArgs = new List<string> { body.Name },
            CompleteKey = ContractTextKeys.FlagComplete,
            CompleteArgs = new List<string> { body.Name },
        };
        contract.Parameters.Add(new ContractParameter { Id = 1, Kind = ParameterKind.PlantFlag, Body = body.Name, TitleKey = ContractTextKeys.FlagParameter, TitleArgs = new List<string> { body.Name } });
        contract.Rewards = Priced(def, prestige, Pricing.FlagPay(body), PlaceFactor(body, landing: true), 1.0, 1.0);
        return contract;
    }

    // ---- science ----------------------------------------------------------------------------------------------------------------------

    private Contract? MakeScience(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        var options = new List<(ContractBodyInfo Body, ScienceScope Scope)>();
        foreach (var b in world.Bodies.Where(b => !b.IsSun))
        {
            if (book.Has("Orbit:" + b.Name) || book.Has("Flyby:" + b.Name) || (b.IsHome && book.Has("Space")))
                options.Add((b, ScienceScope.Space));
            // Plan 768: no surface science at the home body (a thermometer on the pad); its other situations stay.
            if (!b.IsHome && book.Has("Land:" + b.Name))
                options.Add((b, ScienceScope.Surface));
        }
        options = options.Where(o => !Duplicate(book, def.Name, c => c.Body == o.Body.Name && c.Parameters.Any(p => p.Scope == o.Scope))).ToList();
        if (options.Count == 0)
            return null;
        var (body, scope) = rng.Pick(options);
        var prestige = body.IsHome ? ContractPrestige.Trivial : PickPrestige(allowed, rep, rng, ContractPrestige.Significant);
        var space = scope == ScienceScope.Space;
        var contract = new Contract
        {
            Body = body.Name,
            Prestige = prestige,
            TitleKey = space ? ContractTextKeys.ScienceSpaceTitle : ContractTextKeys.ScienceSurfaceTitle,
            TitleArgs = new List<string> { body.Name },
            SynopsisKey = space ? ContractTextKeys.ScienceSpaceSynopsis : ContractTextKeys.ScienceSurfaceSynopsis,
            SynopsisArgs = new List<string> { body.Name },
            CompleteKey = space ? ContractTextKeys.ScienceSpaceComplete : ContractTextKeys.ScienceSurfaceComplete,
            CompleteArgs = new List<string> { body.Name },
        };
        contract.Parameters.Add(new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.ReturnScience,
            Body = body.Name,
            Scope = scope,
            // Plan 789: the stars are the number of different experiments asked for.
            Count = ContractPricing.ScienceResults(prestige),
            TitleKey = space ? ContractTextKeys.ScienceSpaceParameter : ContractTextKeys.ScienceSurfaceParameter,
            TitleArgs = new List<string> { body.Name },
        });
        contract.Rewards = Priced(def, prestige, Pricing.SciencePay(body, scope, ContractPricing.ScienceResults(prestige)), PlaceFactor(body, landing: !space), 1.0, 1.0);
        return contract;
    }

    // ---- part test --------------------------------------------------------------------------------------------------------------------

    private sealed record TestCandidate(ContractTestPart Part, ContractBodyInfo Body, ContractSituation Situation, List<ParamConstraint> Constraints);

    private Contract? MakeTest(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        var prestige = PickPrestige(allowed, rep, rng);
        var candidates = new List<TestCandidate>();
        foreach (var part in world.TestParts)
        {
            // A part that cannot work with the parts available (a jet with no intake to be had) is not asked for.
            if (world.PartCanWork is { } canWork && !canWork(part.PartName))
                continue;
            if (world.PartUnlocked(part.PartName) || Duplicate(book, def.Name, c => c.Parameters.Any(p => ContractPartNames.Same(p.PartName, part.PartName))))
                continue;
            foreach (var body in world.Bodies.Where(b => !b.IsSun && Reached(book, world, b.Name)))
            {
                foreach (var situation in AllSituations)
                {
                    if (!SituationReachable(book, world, body, situation))
                        continue;
                    if (PlanTest(part.Module, prestige, body, situation) is not { } constraints)
                        continue;
                    if (RepeatBlocked(part.Module, prestige, body.Name, situation, book.CompletedTests, _tuning.SubjectsToRepeat))
                        continue;
                    candidates.Add(new TestCandidate(part, body, situation, constraints));
                }
            }
        }
        if (candidates.Count == 0)
            return null;
        var pick = rng.Pick(candidates);
        // The second argument is the situation phrase: "@" + its dictionary key + "|" + its own arguments (the texts resolve it at render time).
        var phrase = "@" + SituationKey(pick.Situation) + "|" + (pick.Situation == ContractSituation.PreLaunch ? "" : pick.Body.Name);
        var contract = new Contract
        {
            Body = pick.Body.Name,
            Prestige = prestige,
            TitleKey = ContractTextKeys.TestTitle,
            TitleArgs = new List<string> { pick.Part.Title, phrase },
            SynopsisKey = ContractTextKeys.TestSynopsis,
            SynopsisArgs = new List<string> { pick.Part.Title, phrase },
            CompleteKey = ContractTextKeys.TestComplete,
            CompleteArgs = new List<string> { pick.Part.Title },
        };
        var parameter = new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.TestPart,
            Body = pick.Body.Name,
            PartName = pick.Part.PartName,
            TestSituation = pick.Situation,
            Constraints = pick.Constraints,
            UseStaging = pick.Part.Module.UseStaging,
            TitleKey = ContractTextKeys.TestParameter,
            TitleArgs = new List<string> { pick.Part.Title },
        };
        contract.Parameters.Add(parameter);
        contract.Rewards = Priced(def, prestige, Pricing.TestPay(pick.Body, pick.Situation, prestige), PlaceFactor(pick.Body, pick.Situation == ContractSituation.Landed), 1.0, 1.0, _tuning.TestAdvanceShare, _tuning.TestFailureShare);
        return contract;
    }

    /// <summary>The key of the phrase that says where a part is tested (<c>docs/36</c> section 7).</summary>
    public static string SituationKey(ContractSituation situation) => situation switch
    {
        ContractSituation.PreLaunch => ContractTextKeys.TestAtLaunchSite,
        ContractSituation.Flying => ContractTextKeys.TestFlying,
        ContractSituation.Landed => ContractTextKeys.TestLanded,
        ContractSituation.Orbiting => ContractTextKeys.TestOrbiting,
        ContractSituation.Splashed => ContractTextKeys.TestSplashed,
        ContractSituation.SubOrbital => ContractTextKeys.TestSubOrbital,
        _ => ContractTextKeys.TestEscaping,
    };

    private static bool SituationReachable(ContractBook book, ContractWorldInfo world, ContractBodyInfo body, ContractSituation situation)
    {
        if (body.IsHome)
        {
            return situation switch
            {
                ContractSituation.Landed or ContractSituation.PreLaunch or ContractSituation.Splashed => true,
                ContractSituation.Flying => body.HasAtmosphere,
                ContractSituation.SubOrbital => book.Has("Space"),
                ContractSituation.Orbiting => book.Has("Orbit:" + body.Name),
                _ => book.Has("Orbit:" + body.Name),
            };
        }
        return situation switch
        {
            ContractSituation.PreLaunch or ContractSituation.Splashed => false,
            ContractSituation.Landed => book.Has("Land:" + body.Name),
            ContractSituation.Flying => body.HasAtmosphere && book.Has("Land:" + body.Name),
            ContractSituation.SubOrbital => book.Has("Land:" + body.Name),
            ContractSituation.Orbiting => book.Has("Orbit:" + body.Name),
            _ => book.Has("Flyby:" + body.Name) || book.Has("Orbit:" + body.Name),
        };
    }

    private static bool BodyMatches(string? filter, ContractBodyInfo body) => filter switch
    {
        null => true,
        "_Home" => body.IsHome,
        "_NotHome" => !body.IsHome,
        "_NotSun" => !body.IsSun,
        _ => string.Equals(filter, body.Name, StringComparison.Ordinal),
    };

    private static int BitOf(ContractSituation s) => s switch
    {
        ContractSituation.Landed => TestSituationBits.Landed,
        ContractSituation.Splashed => TestSituationBits.Splashed,
        ContractSituation.PreLaunch => TestSituationBits.PreLaunch,
        ContractSituation.Flying => TestSituationBits.Flying,
        ContractSituation.SubOrbital => TestSituationBits.SubOrbital,
        ContractSituation.Orbiting => TestSituationBits.Orbiting,
        _ => TestSituationBits.Escaping,
    };

    /// <summary>
    /// The limits a test of <paramref name="module"/> must meet at <paramref name="body"/> in <paramref name="situation"/> for <paramref name="prestige"/> (the module's constraints that apply), or null when that
    /// test cannot be set (the situation is not in the part's mask, a constraint needs an atmosphere or oxygen the body lacks, or two bounds contradict each other).
    /// </summary>
    public static List<ParamConstraint>? PlanTest(TestSubjectModule module, ContractPrestige prestige, ContractBodyInfo body, ContractSituation situation)
    {
        var mask = module.SituationMask;
        foreach (var c in module.Constraints)
        {
            if (c.Type == "SITUATION" && BodyMatches(c.Body, body) && c.Number is double v)
                mask &= (int)v;
        }
        var bit = BitOf(situation);
        if ((mask & bit) == 0)
            return null;
        var result = new List<ParamConstraint>();
        var lower = new Dictionary<string, double>(StringComparer.Ordinal);
        var upper = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var c in module.For(prestige.ToString()))
        {
            if (!BodyMatches(c.Body, body) || (c.SituationMask is int m && (m & bit) == 0))
                continue;
            switch (c.Type)
            {
                case "ATMOSPHERE":
                    if (bool.TryParse(c.Value, out var wantAir) && wantAir != body.HasAtmosphere)
                        return null;
                    break;
                case "OXYGEN":
                    if (bool.TryParse(c.Value, out var wantOxygen) && wantOxygen != body.HasOxygen)
                        return null;
                    break;
                case "ALTITUDE":
                case "ALTITUDEENV":
                case "SPEED":
                case "SPEEDENV":
                case "DENSITY":
                    // A ground situation (landed, splashed, the launch site) carries no altitude band and no speed limit: they belong to the flying situations.
                    if (OnGround(situation) && c.Type != "DENSITY")
                        break;
                    if (c.Number is double n && (c.Test == "LT" || c.Test == "GT"))
                    {
                        result.Add(new ParamConstraint { Type = c.Type, Test = c.Test, Number = n });
                        // The plain and the ENV variants of a type are separate limits in the data, so each tightens only its own kind.
                        var bounds = c.Test == "GT" ? lower : upper;
                        bounds[c.Type] = bounds.TryGetValue(c.Type, out var old) ? (c.Test == "GT" ? System.Math.Max(old, n) : System.Math.Min(old, n)) : n;
                    }
                    break;
            }
        }
        foreach (var kv in lower)
        {
            if (upper.TryGetValue(kv.Key, out var up) && kv.Value >= up)
                return null;
        }
        // A density bound means air; a body without any cannot meet it.
        if (result.Any(c => c.Type == "DENSITY" && c.Test == "GT" && c.Number > 0) && !body.HasAtmosphere)
            return null;
        // Every limit set has to be satisfiable in the situation: the limits must leave room inside the altitudes the situation can occur at.
        return Satisfiable(result, body, situation) ? result : null;
    }

    private static bool OnGround(ContractSituation s) => s is ContractSituation.Landed or ContractSituation.Splashed or ContractSituation.PreLaunch;

    /// <summary>
    /// True when a vessel in <paramref name="situation"/> at <paramref name="body"/> can meet every limit at once: flying is below the atmosphere's top, the three space situations are above it, and air only
    /// exists below it. The ground situations never carry an altitude or speed limit (<see cref="PlanTest"/> leaves them out), and air density at the surface is whatever the body's air gives there.
    /// </summary>
    public static bool Satisfiable(IReadOnlyList<ParamConstraint> constraints, ContractBodyInfo body, ContractSituation situation)
    {
        var top = body.AtmosphereTop;
        var low = double.NegativeInfinity;
        var high = double.PositiveInfinity;
        switch (situation)
        {
            case ContractSituation.Flying:
                if (!body.HasAtmosphere || top <= 0.0)
                    return false; // no air to fly in
                low = 0.0;
                high = top;
                break;
            case ContractSituation.SubOrbital:
            case ContractSituation.Orbiting:
            case ContractSituation.Escaping:
                low = top;
                break;
        }
        var speedLow = 0.0;
        foreach (var c in constraints)
        {
            if (c.Number is not double n)
                continue;
            var gt = c.Test == "GT";
            switch (c.Type)
            {
                case "ALTITUDE":
                case "ALTITUDEENV":
                    if (OnGround(situation))
                        return false;
                    if (gt ? n >= high : n <= low)
                        return false;
                    break;
                case "SPEED":
                case "SPEEDENV":
                    if (OnGround(situation) || (!gt && n <= speedLow))
                        return false;
                    break;
                case "DENSITY":
                    // No air above the atmosphere: a lower bound above zero cannot be met there.
                    if (gt && n >= 0.0 && situation is ContractSituation.SubOrbital or ContractSituation.Orbiting or ContractSituation.Escaping)
                        return false;
                    break;
            }
        }
        return true;
    }

    /// <summary>A part's repeatability for a prestige (<c>ALWAYS</c>, <c>BODYANDSITUATION</c> or <c>ONCEPERPART</c>): the data states one per prestige, and a part with none repeats always.</summary>
    public static string RepeatabilityOf(TestSubjectModule module, ContractPrestige prestige) =>
        module.Constraints
            .Where(c => c.Type == "REPEATABILITY" && (c.Prestige is null || c.Prestige == prestige.ToString()))
            .OrderBy(c => c.Prestige is null ? 1 : 0)
            .FirstOrDefault()?.Value ?? "ALWAYS";

    /// <summary>How a completed test is remembered: the part, the body and the situation.</summary>
    public static string SubjectKey(string part, string body, ContractSituation situation) => ContractPartNames.Normal(part) + "|" + body + "|" + situation;

    /// <summary>
    /// True when a test may not be offered again yet (<c>docs/36</c> section 4.5): a part that is <c>ONCEPERPART</c> for the prestige is done for good once any test of it is; <c>BODYANDSITUATION</c> blocks the same
    /// body and situation for good; <c>ALWAYS</c> blocks only while the same subject is among the last <paramref name="window"/> completed (the data's <c>SubjectsToRepeat</c>, read as slowing a repeat).
    /// </summary>
    public static bool RepeatBlocked(TestSubjectModule module, ContractPrestige prestige, string body, ContractSituation situation, IReadOnlyList<string> completed, int window)
    {
        var key = SubjectKey(module.PartName, body, situation);
        switch (RepeatabilityOf(module, prestige))
        {
            case "ONCEPERPART":
                return completed.Any(k => k.StartsWith(module.PartName + "|", StringComparison.Ordinal));
            case "BODYANDSITUATION":
                return completed.Contains(key, StringComparer.Ordinal);
            default:
                var start = System.Math.Max(0, completed.Count - System.Math.Max(0, window));
                for (var i = start; i < completed.Count; i++)
                {
                    if (string.Equals(completed[i], key, StringComparison.Ordinal))
                        return true;
                }
                return false;
        }
    }

    // ---- satellite --------------------------------------------------------------------------------------------------------------------

    private Contract? MakeSatellite(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        if (!world.ProbeCoreAvailable)
            return null; // plan 636: a satellite needs a probe core to be built from
        var bodies = world.Bodies.Where(b => !b.IsSun && book.Has("Orbit:" + b.Name) && !Duplicate(book, def.Name, c => c.Body == b.Name)).ToList();
        if (bodies.Count == 0)
            return null;
        var body = rng.Pick(bodies);
        var prestige = PickPrestige(allowed, rep, rng);
        var kinds = new List<string>();
        if (def.Flag("AllowEquatorial", true))
            kinds.Add("Equatorial");
        if (def.Flag("AllowPolar", true))
            kinds.Add("Polar");
        kinds.Add("Specific");
        var kind = rng.Pick(kinds);

        // Plan 2355 slice A [P]: AltitudeDifficulty is the share of the body's sphere of influence that the highest
        // orbit may reach (the realism pack's ContractModifier.cfg comments on its 10x home body: 0.009 = "LEO to MEO",
        // 0.05 = "MEO to HEO", 0.6 = "550,000km"). A body without a finite sphere (the star) keeps the 3 R cap.
        var floor = body.AtmosphereTop > 0 ? body.AtmosphereTop : 0.0;
        var minAlt = floor + 0.1 * body.Radius;
        var altDifficulty = def.Number(prestige + "AltitudeDifficulty", 0.2);
        var soi = body.SphereOfInfluence;
        var reachLimit = double.IsFinite(soi) && soi > minAlt ? soi : 3.0 * body.Radius;
        var maxAlt = System.Math.Max(minAlt * 1.5, minAlt + altDifficulty * (reachLimit - minAlt));
        var u = rng.NextDouble();
        var periapsis = minAlt + (maxAlt - minAlt) * u * u;
        var incDifficulty = def.Number(prestige + "InclinationDifficulty", 0.2);
        var apoapsis = periapsis * (1.0 + altDifficulty * rng.NextDouble());
        var inclination = kind switch
        {
            "Equatorial" => 0.0,
            "Polar" => 90.0,
            _ => rng.Range(0.0, 90.0 * incDifficulty),
        };
        var deviation = def.Number(prestige + "Deviation", 5.0);
        var deviationWord = prestige switch
        {
            ContractPrestige.Trivial => ContractTextKeys.DeviationReasonable,
            ContractPrestige.Significant => ContractTextKeys.DeviationMarginal,
            _ => ContractTextKeys.DeviationMinimal,
        };
        var (titleKey, synopsisKey, completeKey, args) = kind switch
        {
            "Equatorial" => (ContractTextKeys.SatelliteEquatorialTitle, ContractTextKeys.SatelliteEquatorialSynopsis, ContractTextKeys.SatelliteEquatorialComplete, new List<string> { body.Name }),
            "Polar" => (ContractTextKeys.SatellitePolarTitle, ContractTextKeys.SatellitePolarSynopsis, ContractTextKeys.SatellitePolarComplete, new List<string> { body.Name }),
            _ => (ContractTextKeys.SatelliteSpecificTitle, ContractTextKeys.SatelliteSpecificSynopsis, ContractTextKeys.SatelliteSpecificComplete, new List<string> { body.Name }),
        };
        var contract = new Contract
        {
            Body = body.Name,
            Prestige = prestige,
            TitleKey = titleKey,
            TitleArgs = args,
            SynopsisKey = synopsisKey,
            SynopsisArgs = new List<string>(args),
            CompleteKey = completeKey,
            CompleteArgs = new List<string>(args),
        };
        contract.Parameters.Add(new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.ReachOrbit,
            Body = body.Name,
            PeriapsisAltitude = System.Math.Round(periapsis),
            ApoapsisAltitude = System.Math.Round(apoapsis),
            InclinationDegrees = System.Math.Round(inclination, 1),
            AltitudeTolerance = deviation,
            AngleTolerance = System.Math.Round(deviation / 100.0 * 180.0, 1),
            TitleKey = ContractTextKeys.SatelliteOrbitParameter,
            TitleArgs = new List<string> { body.Name, deviationWord },
        });

        // Plan 782: the funds follow the pricing (no home multiplier, an orbit factor for the polar kind); science and reputation keep the install's home and polar multipliers.
        double sciMult = 1.0, repMult = 1.0;
        if (body.IsHome)
        {
            sciMult *= def.Block("Science", "HomeMultiplier", 1.0);
            repMult *= def.Block("Reputation", "HomeMultiplier", 1.0);
        }
        if (kind == "Polar")
        {
            sciMult *= def.Block("Science", "PolarMultiplier", 1.0);
            repMult *= def.Block("Reputation", "PolarMultiplier", 1.0);
        }

        // An extra part the satellite has to carry, from the requests whose part the player has.
        var requests = def.RequestsOf("PART_REQUEST")
            .Where(r => r.All("Part").Count > 0 && r.All("Part").Any(world.PartUnlocked))
            .ToList();
        if (requests.Count > 0 && rng.NextDouble() < _tuning.SatellitePartChance)
        {
            var request = requests[rng.PickWeighted(requests.Select(r => r.TierNumber(prestige.ToString(), "Weight", 1.0)).ToList())];
            var partName = request.All("Part").First(world.PartUnlocked);
            contract.Parameters.Add(new ContractParameter
            {
                Id = 2,
                Kind = ParameterKind.HasPart,
                PartName = partName,
                TitleKey = ContractTextKeys.SatellitePartParameter,
                TitleArgs = new List<string> { request.First("PartDescription") ?? world.PartTitle(partName), request.First("VesselDescription") ?? "satellite" },
            });
            sciMult *= request.TierNumber(prestige.ToString(), "ScienceMultiplier", 1.0);
            repMult *= request.TierNumber(prestige.ToString(), "ReputationMultiplier", 1.0);
            // Plan 782: the funds are the satellite's own price plus the extra part's, not the install's multiplier.
            contract.Rewards = Priced(def, prestige, Pricing.SatellitePay(body, kind, 1), PlaceFactor(body, landing: false), sciMult, repMult);
            var minimumScience = request.Number("MinimumScience");
            contract.Rewards.RewardScience = System.Math.Max(contract.Rewards.RewardScience, minimumScience);
            return contract;
        }
        contract.Rewards = Priced(def, prestige, Pricing.SatellitePay(body, kind, 0), PlaceFactor(body, landing: false), sciMult, repMult);
        return contract;
    }

    // ---- rescue -----------------------------------------------------------------------------------------------------------------------

    private Contract? MakeRescue(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        // Plan 609: the type's three variants (the install's AllowKerbalRescue, AllowPartRecovery, AllowCompoundRecovery). With only the rescue possible nothing is drawn, so a game without parts to strand offers what it did.
        // Plan 1515: no person is stranded while crew cannot go outside (the rescue could not be finished).
        var person = world.CanSpawnRescue && world.EvaUnlocked && def.Flag("AllowKerbalRescue", true);
        // Plan 636: recovering a part needs a grappling unit to take hold of it. Owner's rule (2026-10-24, [H]): the install's Contracts.cfg states no such requirement. A game that is not asked (a fixture) is not gated.
        var grapple = world.UnlockedPartHasModule?.Invoke("ModuleGrappleNode") ?? true;
        var part = world.CanSpawnPart && grapple && def.Flag("AllowPartRecovery", true);
        var compound = world.CanSpawnPart && grapple && world.CanSpawnRescue && world.EvaUnlocked && def.Flag("AllowCompoundRecovery", true);
        var kinds = new List<int>();
        if (person)
            kinds.Add(0);
        if (part)
            kinds.Add(1);
        if (compound)
            kinds.Add(2);
        if (kinds.Count == 0)
            return null;
        var kind = kinds.Count == 1 ? kinds[0] : rng.Pick(kinds);
        var made = kind == 0 ? null : MakePartRecovery(book, world, def, allowed, rng, rep, kind == 2);
        if (kind != 0 && made is not null)
            return made;
        return person ? MakePersonRescue(book, world, def, allowed, rng, rep) : null;
    }

    /// <summary>
    /// Plan 609: a stranded part (or, for the compound variant, a part and a person) to bring home. The part is put in orbit or on the ground when the contract is accepted (<c>docs/36</c>): in orbit of a body the
    /// player has orbited, on the surface of the home body or one landed on (the install's <c>AllowLandedVacuum</c> and <c>AllowLandedAtmosphere</c> say which kinds of body). The compound variant is orbit only (<c>[H]</c>:
    /// the install's text asks for the person's vessel, which Periapsis stands in for with a part beside the person). The pay is the rescue's; a compound pays half as much again (<c>[H]</c>).
    /// </summary>
    private Contract? MakePartRecovery(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep, bool compound)
    {
        var home = world.Home!.Name;
        bool Landable(ContractBodyInfo b) => !b.IsSun && b.HasSurface && (b.IsHome || book.Has("Land:" + b.Name))
            && (b.HasAtmosphere ? def.Flag("AllowLandedAtmosphere", true) : def.Flag("AllowLandedVacuum", true));
        bool Free(ContractBodyInfo b) => !Duplicate(book, def.Name, c => c.Body == b.Name);
        var orbitBodies = world.Bodies.Where(b => !b.IsSun && book.Has("Orbit:" + b.Name) && Free(b)).ToList();
        var surfaceBodies = compound ? new List<ContractBodyInfo>() : world.Bodies.Where(b => Landable(b) && Free(b)).ToList();
        if (orbitBodies.Count == 0 && surfaceBodies.Count == 0)
            return null;
        var onSurface = surfaceBodies.Count > 0 && (orbitBodies.Count == 0 || rng.Next(2) == 1);
        var body = rng.Pick(onSurface ? surfaceBodies : orbitBodies);
        double? latitude = null, longitude = null;
        if (onSurface)
        {
            // A spot on dry ground: near the launch site on the home body, anywhere else. [H]
            for (var attempt = 0; attempt < 24 && latitude is null; attempt++)
            {
                var lat = System.Math.Round(rng.Range(-30.0, 30.0), 3);
                var lon = System.Math.Round(rng.Range(-180.0, 180.0), 3);
                if (world.IsLand is null || world.IsLand(body.Name, lat, lon))
                {
                    latitude = lat;
                    longitude = lon;
                }
            }
            if (latitude is null)
                return null;
        }
        var option = rng.Pick(world.StrandableParts!);
        var prestige = body.IsHome ? ContractPrestige.Trivial : PickPrestige(allowed, rep, rng, ContractPrestige.Significant);
        var who = world.NewPersonName is { } name ? name(rng.Next(1_000_000)) : "A crew member";
        var thing = compound ? who + " and " + option.Title : option.Title;
        var contract = new Contract
        {
            Body = body.Name,
            Prestige = prestige,
            TitleKey = onSurface ? ContractTextKeys.RecoverSurfaceTitle : ContractTextKeys.RecoverOrbitTitle,
            TitleArgs = new List<string> { thing, body.Name },
            SynopsisKey = compound ? ContractTextKeys.CompoundOrbitSynopsis : onSurface ? ContractTextKeys.RecoverSurfaceSynopsis : ContractTextKeys.RecoverOrbitSynopsis,
            SynopsisArgs = compound ? new List<string> { who, body.Name, home } : new List<string> { who, option.Title, body.Name, home },
            CompleteKey = ContractTextKeys.RecoverComplete,
            CompleteArgs = new List<string> { thing },
        };
        contract.Parameters.Add(new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.RecoverPart,
            Body = body.Name,
            PartName = option.PartName,
            TestSituation = onSurface ? ContractSituation.Landed : ContractSituation.Orbiting,
            Latitude = latitude,
            Longitude = longitude,
            TitleKey = ContractTextKeys.RecoverParameter,
            TitleArgs = new List<string> { option.Title, home },
        });
        if (compound)
        {
            contract.Parameters.Add(new ContractParameter
            {
                Id = 2,
                Kind = ParameterKind.RescuePerson,
                Body = body.Name,
                PersonName = who,
                TitleKey = ContractTextKeys.RescueParameter,
                TitleArgs = new List<string> { who },
            });
        }
        // Plan 782 (owner play-test): a part recovery pays clearly above a rescue at the same place, a landed one the landing and the way home on top; the reputation follows by the same factor over a rescue's.
        var pay = Pricing.RescuePay(body, person: compound, part: true, onSurface);
        var rescue = Pricing.RescuePay(body, person: true, part: false, onSurface: false);
        contract.Rewards = Priced(def, prestige, pay, PlaceFactor(body, landing: onSurface), 1.0, pay / System.Math.Max(1.0, rescue));
        return contract;
    }

    private Contract? MakePersonRescue(ContractBook book, ContractWorldInfo world, ContractTypeDef def, IReadOnlyList<ContractPrestige> allowed, ContractRandom rng, double rep)
    {
        var bodies = world.Bodies.Where(b => !b.IsSun && book.Has("Orbit:" + b.Name) && !Duplicate(book, def.Name, c => c.Body == b.Name)).ToList();
        if (bodies.Count == 0)
            return null;
        var body = rng.Pick(bodies);
        var prestige = body.IsHome ? ContractPrestige.Trivial : PickPrestige(allowed, rep, rng, ContractPrestige.Significant);
        var person = world.NewPersonName!(rng.Next(1_000_000));
        var home = world.Home!.Name;
        var contract = new Contract
        {
            Body = body.Name,
            Prestige = prestige,
            TitleKey = ContractTextKeys.RescueTitle,
            TitleArgs = new List<string> { person, body.Name },
            SynopsisKey = ContractTextKeys.RescueSynopsis,
            SynopsisArgs = new List<string> { person, body.Name, home },
            CompleteKey = ContractTextKeys.RescueComplete,
            CompleteArgs = new List<string> { person, "our" },
        };
        contract.Parameters.Add(new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.RescuePerson,
            Body = body.Name,
            PersonName = person,
            // Plan 742 (owner design decision, 2026-10-29, an improvement on the original, which stranded people inside cockpits and capsules): a stranded person is floating alone outside, or sits in a
            // crewed part the game lists as having a usable EVA hatch and no cockpit (PartName set); never in a cockpit. A game that lists no such part draws nothing here.
            PartName = world.CanSpawnCabinRescue && rng.Next(2) == 1 ? rng.Pick(world.RescueCabins!).PartName : null,
            TitleKey = ContractTextKeys.RescueParameter,
            TitleArgs = new List<string> { person },
        });
        contract.Rewards = Priced(def, prestige, Pricing.RescuePay(body, person: true, part: false, onSurface: false), PlaceFactor(body, landing: false), 1.0, 1.0);
        return contract;
    }

    /// <summary>The altitude a stranded person is put at: above the atmosphere (or the surface) by a share of the body's radius.</summary>
    public double RescueAltitude(ContractBodyInfo body) => (body.AtmosphereTop > 0 ? body.AtmosphereTop : 0.0) + _tuning.RescueAltitudeRadiusFraction * body.Radius;

    // ---- rewards, agent, times --------------------------------------------------------------------------------------------------------

    /// <summary>The contract's base rewards before the difficulty (<c>docs/36</c> section 6): the type's base numbers times the prestige and body factors and any request multipliers.</summary>
    public ContractRewards Rewards(ContractTypeDef def, ContractPrestige prestige, double bodyFactor, double fundsMult, double sciMult, double repMult)
    {
        var funds = _tuning.PrestigeFunds[prestige] * bodyFactor * fundsMult;
        var science = _tuning.PrestigeScience[prestige] * bodyFactor * sciMult;
        var reputation = _tuning.PrestigeReputation[prestige] * bodyFactor * repMult;
        return new ContractRewards
        {
            AdvanceFunds = System.Math.Round(def.Block("Funds", "BaseAdvance") * funds),
            RewardFunds = System.Math.Round(def.Block("Funds", "BaseReward") * funds),
            FailureFunds = System.Math.Round(def.Block("Funds", "BaseFailure") * funds),
            RewardScience = System.Math.Round(def.Block("Science", "BaseReward") * science, 1),
            RewardReputation = System.Math.Round(def.Block("Reputation", "BaseReward") * reputation),
            FailureReputation = System.Math.Round(def.Block("Reputation", "BaseFailure") * reputation),
            DeclineReputation = System.Math.Round(def.Block("Reputation", "BaseFailure") * reputation * _tuning.DeclineReputationFraction),
        };
    }

    private void ApplyAgentAndTimes(Contract contract, ContractTypeDef def, ContractWorldInfo world, ContractRandom rng, double ut)
    {
        if (_catalogue.Agents.Count > 0)
        {
            var weights = _catalogue.Agents.Select(a => 1.0 + (contract.TypeName is ContractTypes.Science or ContractTypes.Test or ContractTypes.FieldResearch && a.Has("Scientific") ? 2.0 : 0.0)).ToList();
            var agent = _catalogue.Agents[rng.PickWeighted(weights)];
            contract.Agent = agent.Name;
            // Direction from the file's own header comments (commercial: bigger funds stakes, stern and easy-going: bigger and smaller reputation stakes); the size is a stand-in.
            var fundsScale = 1.0 + (agent.Has("Commercial") ? _tuning.MentalityStrength * Math1(agent.WeightOf("Commercial")) : 0.0);
            var repScale = 1.0 + (agent.Has("Stern") ? _tuning.MentalityStrength * Math1(agent.WeightOf("Stern")) : 0.0)
                - (agent.Has("EasyGoing") ? _tuning.MentalityStrength * Math1(agent.WeightOf("EasyGoing")) : 0.0);
            var r = contract.Rewards;
            r.AdvanceFunds = System.Math.Round(r.AdvanceFunds * fundsScale);
            r.RewardFunds = System.Math.Round(r.RewardFunds * fundsScale);
            r.FailureFunds = System.Math.Round(r.FailureFunds * fundsScale);
            r.RewardReputation = System.Math.Round(r.RewardReputation * repScale);
            r.FailureReputation = System.Math.Round(r.FailureReputation * repScale);
            r.DeclineReputation = System.Math.Round(r.DeclineReputation * repScale);
        }
        var days = _tuning.DaySeconds;
        var min = def.Block("Expiration", "MinimumExpireDays", 1.0);
        var max = def.Block("Expiration", "MaximumExpireDays", 7.0);
        contract.ExpireUt = ut + rng.Range(min, System.Math.Max(min, max)) * days;
        contract.DeadlineSeconds = def.Block("Expiration", "DeadlineDays", 365.0) * days;
    }

    private static double Math1(double weight) => weight <= 0.0 ? 1.0 : weight;

    /// <summary>A short line saying what a contract's number is, for logs and tests.</summary>
    public static string Describe(Contract c) =>
        c.TypeName + " " + c.Prestige + " " + (c.Body ?? "-") + " advance " + c.Rewards.AdvanceFunds.ToString("0", Inv) + " reward " + c.Rewards.RewardFunds.ToString("0", Inv);
}
