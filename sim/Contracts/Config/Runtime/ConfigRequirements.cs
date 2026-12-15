// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Contracts.Config;

/// <summary>
/// Plan 1399: the <c>REQUIREMENT</c> nodes of a contract (and its groups): checked when an offer is made. Meanings are from the requirement pages of the wiki
/// (https://github.com/jrossignol/ContractConfigurator/wiki, <c>CompleteContract-Requirement</c>, <c>Facility-Requirement</c>, <c>Any-Requirement</c>, <c>Orbit-Requirement</c>, <c>ReachSpace-Requirement</c>, ...) [P]; a progress requirement
/// reads the stock milestones of the book (<see cref="ContractEngine.Milestone"/>) and the facts <see cref="ContractBook.Progress"/> keeps. <c>invertRequirement</c> turns any of them round.
/// </summary>
public static class ConfigRequirements
{
    /// <summary>Progress facts the book keeps beyond the milestones.</summary>
    public static class Fact
    {
        public static string Escape(string body) => "Escape:" + body;

        public const string Spacewalk = "Spacewalk";

        public static string SurfaceEva(string body) => "SurfaceEVA:" + body;

        public const string Docking = "Docking";

        public const string Rendezvous = "Rendezvous";

        public static string ReturnFromOrbit(string body) => "ReturnFromOrbit:" + body;

        public static string ReturnFromSurface(string body) => "ReturnFromSurface:" + body;

        public static string LandedHome(string body) => "Land:" + body;
    }

    /// <summary>Every requirement of the contract and of its groups, nearest group last.</summary>
    public static IEnumerable<ConfigContractNode> RequirementsOf(ConfigContractType type, ConfigContractSet set) =>
        type.Root.Of(ConfigNodeKind.Requirement).Concat(set.GroupChain(type).SelectMany(g => g.Root.Of(ConfigNodeKind.Requirement)));

    /// <summary>The first requirement that is not met, as a sentence, or null when all are.</summary>
    public static string? FirstUnmet(ConfigContractType type, ConfigContractSet set, ConfigContractEvaluator evaluator, ContractBook book, string? contractBody, string home)
    {
        foreach (var requirement in RequirementsOf(type, set))
        {
            if (!Met(requirement, evaluator, book, contractBody, home))
                return requirement.Name;
        }
        return null;
    }

    public static bool Met(ConfigContractNode node, ConfigContractEvaluator evaluator, ContractBook book, string? contractBody, string home)
    {
        var met = Check(node, evaluator, book, contractBody, home);
        return ReadFlag(node, evaluator, "invertRequirement") ? !met : met;
    }

    private static bool ReadFlag(ConfigContractNode node, ConfigContractEvaluator evaluator, string key) =>
        node.Entry(key) is { } entry && ExprValues.ToBool(evaluator.Evaluate(node, entry));

    private static string BodyOf(ConfigContractNode node, ConfigContractEvaluator evaluator, string? contractBody)
    {
        if (node.Entry("targetBody") is { } entry && evaluator.Evaluate(node, entry) is { } value)
            return ExprValues.Text(value);
        return contractBody ?? "";
    }

    private static double Num(ConfigContractNode node, ConfigContractEvaluator evaluator, string key, double fallback) =>
        node.Entry(key) is { } entry && evaluator.Evaluate(node, entry) is { } value ? ExprValues.ToDouble(value) : fallback;

    private static string Text(ConfigContractNode node, ConfigContractEvaluator evaluator, string key) =>
        node.Entry(key) is { } entry && evaluator.Evaluate(node, entry) is { } value ? ExprValues.Text(value) : "";

    private static bool Check(ConfigContractNode node, ConfigContractEvaluator evaluator, ContractBook book, string? contractBody, string home)
    {
        var world = evaluator.World;
        bool Fact(string key) => book.Progress.Contains(key, StringComparer.Ordinal);
        switch (node.Type)
        {
            case "Expression":
                return node.Entry("expression") is { } expression && ExprValues.ToBool(evaluator.EvaluateLive(node, expression));
            case "ReachSpace":
                return book.Has(ContractEngine.Milestone.Space);
            case "FirstLaunch":
                return book.Has(ContractEngine.Milestone.Launch);
            case "Orbit":
                return BodyOf(node, evaluator, contractBody) is { Length: > 0 } orbited ? book.Has(ContractEngine.Milestone.Orbit(orbited)) : book.Milestones.Any(m => m.StartsWith("Orbit:", StringComparison.Ordinal));
            case "FlyBy":
                return book.Has(ContractEngine.Milestone.Flyby(BodyOf(node, evaluator, contractBody)));
            case "Landing":
            {
                var body = BodyOf(node, evaluator, contractBody);
                return body.Length == 0 ? book.Milestones.Any(m => m.StartsWith("Land:", StringComparison.Ordinal)) : book.Has(ContractEngine.Milestone.Land(body)) || Fact(ConfigRequirements.Fact.LandedHome(body));
            }
            case "SplashDown":
                return book.Has(ContractEngine.Milestone.Splash(BodyOf(node, evaluator, contractBody)));
            case "Escape":
                return Fact(ConfigRequirements.Fact.Escape(BodyOf(node, evaluator, contractBody)));
            case "Spacewalk":
                return Fact(ConfigRequirements.Fact.Spacewalk);
            case "SurfaceEVA":
                return Fact(ConfigRequirements.Fact.SurfaceEva(BodyOf(node, evaluator, contractBody)));
            case "Docking":
                return Fact(ConfigRequirements.Fact.Docking);
            case "Rendezvous":
                return Fact(ConfigRequirements.Fact.Rendezvous);
            case "ReturnFromOrbit":
                return Fact(ConfigRequirements.Fact.ReturnFromOrbit(BodyOf(node, evaluator, contractBody)));
            case "ReturnFromSurface":
                return Fact(ConfigRequirements.Fact.ReturnFromSurface(BodyOf(node, evaluator, contractBody)));
            case "PartUnlocked":
                return world.PartUnlocked?.Invoke(Text(node, evaluator, "part")) ?? false;
            case "TechResearched":
                return world.TechResearched?.Invoke(Text(node, evaluator, "part")) ?? false;
            case "PartModuleUnlocked":
                return world.ModuleUnlocked?.Invoke(Text(node, evaluator, "partModule")) ?? false;
            case "PartModuleTypeUnlocked":
            {
                var type = Text(node, evaluator, "partModuleType");
                var capability = type switch { "Antenna" => "antenna", "Dock" => "dock", "Generator" => "power", _ => "" };
                // Plan 2361 (E): an engine is any engine module (the stock ones and a DLL engine), not the exact name "ModuleEngine" that no part has.
                if (type == "Engine" && world.ModuleTypeUnlocked is { } engineUnlocked)
                    return engineUnlocked(type);
                return capability.Length > 0 ? world.CapabilityUnlocked?.Invoke(capability) ?? false : world.ModuleUnlocked?.Invoke("Module" + type) ?? false;
            }
            case "Facility":
            {
                var level = world.FacilityLevel?.Invoke(Text(node, evaluator, "facility")) ?? 1;
                return level >= Num(node, evaluator, "minLevel", 1.0) && level <= Num(node, evaluator, "maxLevel", 3.0);
            }
            case "HasAstronaut":
                return world.Kerbals.Any(k => k.Type == "Crew" && k.ExperienceLevel >= Num(node, evaluator, "minExperience", 0.0));
            case "CompleteContract":
            {
                var (count, last) = world.CompletedContracts?.Invoke(Text(node, evaluator, "contractType")) ?? (0, null);
                if (count < Num(node, evaluator, "minCount", 1.0) || count > Num(node, evaluator, "maxCount", int.MaxValue))
                    return false;
                return node.Entry("cooldownDuration") is not { } cooldown || last is null || world.UniversalTime - last.Value >= ExprValues.ToDurationSeconds(evaluator.Evaluate(node, cooldown), world.DaySeconds);
            }
            case "Any":
                return node.Of(ConfigNodeKind.Requirement).Any(c => Met(c, evaluator, book, contractBody, home));
            case "All":
                return node.Of(ConfigNodeKind.Requirement).All(c => Met(c, evaluator, book, contractBody, home));
            case "SCANsatCoverage":
            {
                // plan 1405 [P, SCANsatCoverage-Requirement]: the scan coverage of the body for the type lies between minCoverage (default 0) and maxCoverage (default 100); the bounds are inclusive [H], the wiki does not say
                var scanType = Text(node, evaluator, "scanType");
                if (scanType.Length == 0)
                    throw new ExprException("SCANsatCoverage requirement needs a scanType");
                var percent = world.ScanCoverage?.Invoke(BodyOf(node, evaluator, contractBody), ExprLibrary.ScanBitsOf(scanType)) ?? 0.0;
                return percent >= Num(node, evaluator, "minCoverage", 0.0) && percent <= Num(node, evaluator, "maxCoverage", 100.0);
            }
            case "SCANsatLocationCoverage":
            {
                // plan 1405 [P, SCANsatLocationCoverage-Requirement]: the place has been scanned; no default scan type is documented, the anomaly scan is the one the packs' titles name [H]
                var scanType = Text(node, evaluator, "scanType");
                var bits = scanType.Length == 0 ? Periapsis.Data.Parts.Modules.ScanTypes.Anomaly : ExprLibrary.ScanBitsOf(scanType);
                var targetBody = BodyOf(node, evaluator, contractBody);
                if (node.Has("pqsCity"))
                {
                    // plan 1415: a named place stands where the game's surface object of that name does
                    var city = Text(node, evaluator, "pqsCity");
                    var place = world.CityLocation?.Invoke(targetBody, city) ?? throw new ExprException($"no place called '{city}' on {targetBody}");
                    return world.ScanLocationCovered?.Invoke(targetBody, bits, place.Latitude, place.Longitude) ?? false;
                }
                return world.ScanLocationCovered?.Invoke(targetBody, bits, Num(node, evaluator, "latitude", 0.0), Num(node, evaluator, "longitude", 0.0)) ?? false;
            }
            case "AtLeast":
                return node.Of(ConfigNodeKind.Requirement).Count(c => Met(c, evaluator, book, contractBody, home)) >= Num(node, evaluator, "count", 1.0);
        }
        throw new ExprException($"requirement {node.Type} has no runtime body");
    }
}
