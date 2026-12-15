// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Career;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 417 (career step 03): facility levels in the session. <see cref="Facilities"/> holds each building's level and what it allows (a career game only; elsewhere every ask answers "no limit"), and
/// the methods here turn a limit into the refusal a rule shows: a launch over the pad's mass, going outside before the astronaut complex allows it, a flag, a manoeuvre node, a hire past the
/// capacity, a technology dearer than the research building's limit. A limit with no recorded figure never refuses (<see cref="FacilityLimitsTable"/>).
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The building levels of this game (set by the head from <c>career.json</c> and the install's prices); null in a session with none, which limits nothing.</summary>
    public FacilityLevels? Facilities { get; set; }

    /// <summary>True when buildings have their own levels and limits apply: a career game.</summary>
    public bool FacilityLimitsActive => Facilities is { Leveled: true };

    private FacilityLimits LimitsOf(string building) => Facilities?.LimitsOf(building) ?? FacilityLimits.None;

    private string NeedsUpgrade(string building, string what) =>
        Periapsis.Data.Localization.OwnText.Get("#PERI_fl_ag_upgrade", what, HubFacilityRules.DisplayName(building), (Facilities?.LevelOf(building) ?? FacilityBuildings.MaxLevel).ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Why a person cannot go outside now, or null: the astronaut complex's level does not allow it.</summary>
    public string? EvaFacilityRefusal()
    {
        if (LimitsOf(FacilityBuildings.AstronautComplex).Eva != false || OnHomeBodySurface())
            return null;
        // Plan 520 (owner): name the building and the level that allows it ("Needs Astronaut Complex level 2").
        var needed = 0;
        if (Facilities is { } levels)
            for (var level = 1; level <= levels.MaxLevelOf(FacilityBuildings.AstronautComplex) && needed == 0; level++)
                if (levels.Table.For(FacilityBuildings.AstronautComplex, level).Eva != false)
                    needed = level;
        return needed > 0
            ? Periapsis.Data.Localization.OwnText.Get("#PERI_fac_eva_need", HubFacilityRules.DisplayName(FacilityBuildings.AstronautComplex), needed.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : NeedsUpgrade(FacilityBuildings.AstronautComplex, Periapsis.Data.Localization.OwnText.Get("#PERI_fac_eva_no"));
    }

    /// <summary>Why a person outside cannot plant a flag now, or null.</summary>
    public string? FlagFacilityRefusal() =>
        LimitsOf(FacilityBuildings.AstronautComplex).EvaFlags == false && !OnHomeBodySurface() ? NeedsUpgrade(FacilityBuildings.AstronautComplex, Periapsis.Data.Localization.OwnText.Get("#PERI_fac_flag_no")) : null;

    /// <summary>
    /// Plan 477 (owner, 2026-10-21): the original lets crew go outside, and plant flags, before the astronaut complex upgrade while the vessel is landed or splashed on the home body; only
    /// in space or on other bodies does the level matter.
    /// </summary>
    public bool OnHomeBodySurface() =>
        PrimaryVesselIndex >= 0 && PrimaryVesselIndex < World.Vessels.Count
        && TryGetPrimaryRelativeState(out _, out var body) && body.Id == PadBodyId
        && (IsLanded || IsSplashed || _evaOnGround);

    /// <summary>Why surface samples cannot be collected on foot now, or null (the research building's level).</summary>
    public string? SurfaceSampleFacilityRefusal() =>
        LimitsOf(FacilityBuildings.ResearchAndDevelopment).EvaSurfaceSamples == false ? NeedsUpgrade(FacilityBuildings.ResearchAndDevelopment, Periapsis.Data.Localization.OwnText.Get("#PERI_fac_sample_no")) : null;

    /// <summary>
    /// Why a manoeuvre node cannot be placed now, or null. Plan 1381 (owner, 2026-11-02): both the Tracking Station (patched conics) and Mission Control (flight planning) must be at
    /// level 2 or higher; the install's text names the tracking station and plan 423 named mission control, the owner chose both. Sandbox and a session with no levels are never gated.
    /// </summary>
    public string? ManeuverFacilityRefusal() =>
        ManeuverBuildingsRefusal() ?? ManeuverControlRefusal(); // plan 429: a vessel with no connection cannot be burned

    private string? ManeuverBuildingsRefusal()
    {
        var trackingShort = LimitsOf(FacilityBuildings.TrackingStation).PatchedConics == false;
        var controlShort = LimitsOf(FacilityBuildings.MissionControl).FlightPlanning == false;
        if (!trackingShort && !controlShort)
            return null;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        int LevelOfBuilding(string building) => Facilities?.LevelOf(building) ?? FacilityBuildings.MaxLevel;
        return Periapsis.Data.Localization.OwnText.Get("#PERI_map_lock_nodes_need", HubFacilityRules.DisplayName(FacilityBuildings.TrackingStation), HubFacilityRules.DisplayName(FacilityBuildings.MissionControl),
            LevelOfBuilding(FacilityBuildings.TrackingStation).ToString(ci), LevelOfBuilding(FacilityBuildings.MissionControl).ToString(ci));
    }

    /// <summary>False when the map shows only the current orbit (the tracking station's level does not draw patched conics yet).</summary>
    public bool PatchedConicsAllowed => LimitsOf(FacilityBuildings.TrackingStation).PatchedConics != false;

    /// <summary>
    /// Plan 1482 (owner, 2026-11-04): the notice a click on something the map's buildings lock posts (replaces the standing line under the map), or null when nothing is locked.
    /// It carries the manoeuvre refusal (with the buildings and their levels) and, when the tracking station does not draw patched conics yet, the level that does.
    /// </summary>
    public string? MapLockNotice()
    {
        var nodes = ManeuverBuildingsRefusal();
        if (nodes is null && PatchedConicsAllowed)
            return null;
        var text = nodes ?? "";
        if (!PatchedConicsAllowed)
        {
            var needed = LevelAllowing(FacilityBuildings.TrackingStation, limits => limits.PatchedConics != false);
            var conics = Periapsis.Data.Localization.OwnText.Get("#PERI_map_lock_conics", HubFacilityRules.DisplayName(FacilityBuildings.TrackingStation), needed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            text = text.Length == 0 ? conics : text + "\n" + conics; // the toast shows the first line; the message log keeps both
        }
        return text;
    }

    /// <summary>The title of the map's lock notice.</summary>
    public static string MapLockTitle => Periapsis.Data.Localization.OwnText.Get("#PERI_map_lock_title");

    /// <summary>The lowest level of <paramref name="building"/> whose limits satisfy <paramref name="allows"/> (the top level when none does, or no table is known).</summary>
    private int LevelAllowing(string building, System.Func<FacilityLimits, bool> allows)
    {
        if (Facilities is { } levels)
            for (var level = 1; level <= levels.MaxLevelOf(building); level++)
                if (allows(levels.Table.For(building, level)))
                    return level;
        return Facilities?.MaxLevelOf(building) ?? FacilityBuildings.MaxLevel;
    }


    /// <summary>Whether actions can be assigned to the basic groups (the vessel assembly building's level); false only when the level says no. The groups' default actions work at every level.</summary>
    public bool ActionGroupsAllowed(CraftFacility facility) => LimitsOf(FacilityLimitRules.EditorBuildingOf(facility)).ActionGroups != false;

    /// <summary>Whether the ten custom groups can be used (the level that allows them, plan 423); false only when the level says no.</summary>
    public bool CustomActionGroupsAllowed(CraftFacility facility) => LimitsOf(FacilityLimitRules.EditorBuildingOf(facility)).CustomActionGroups != false;

    /// <summary>
    /// Plan 806: why <paramref name="group"/> cannot be assigned to now, or null. The editor building's level 1 locks every group (the message says the building must be upgraded);
    /// level 2 opens the basic groups and keeps the ten custom ones locked; level 3 opens all. Sandbox and a session with no levels are never refused.
    /// </summary>
    public string? ActionGroupRefusal(CraftFacility facility, Periapsis.Sim.Craft.ActionGroupFlags group) =>
        FacilityLimitRules.ActionGroupRefusal(Facilities, facility, group);

    /// <summary>The crew the astronaut complex's level holds, or null for no limit: the smaller of that and an explicit <see cref="CrewCapacity"/>.</summary>
    public int? EffectiveCrewCapacity
    {
        get
        {
            var level = LimitsOf(FacilityBuildings.AstronautComplex).MaxCrew;
            return level is { } l && CrewCapacity is { } c ? System.Math.Min(l, c) : level ?? CrewCapacity;
        }
    }

    /// <summary>The most active contracts at once the mission control level allows, or null for no limit (a hook for the contracts step).</summary>
    public int? ActiveContractLimit => LimitsOf(FacilityBuildings.MissionControl).MaxContracts;

    /// <summary>The most strategies at once the administration level allows, or null for no limit (a hook for the strategies step).</summary>
    public int? ActiveStrategyLimit => LimitsOf(FacilityBuildings.Administration).MaxStrategies;

    /// <summary>The deep space network's power at the tracking station's level, or null when not recorded (a hook for the communications step).</summary>
    public double? DsnPower => LimitsOf(FacilityBuildings.TrackingStation).DsnPower;

    /// <summary>The dearest technology the research building allows, or null for no limit.</summary>
    public double? ScienceLimit => LimitsOf(FacilityBuildings.ResearchAndDevelopment).ScienceLimit;

    /// <summary>True when the research building's level does not let the node be bought: its cost is over the science limit.</summary>
    public bool TechOverResearchLimit(double nodeCost) => ScienceLimit is { } limit && nodeCost > limit + 1e-9;

    // ---- launch -----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The sentence refusing a launch of a craft with these stats from <paramref name="facility"/>'s editor to <paramref name="site"/>, or null (always null outside career).
    /// Parts are checked against the editor building, mass and size against the pad or the runway.
    /// </summary>
    public string? LaunchFacilityRefusal(CraftLimitStats stats, CraftFacility facility, SpawnSite site) =>
        Facilities is { Leveled: true } levels
            ? FacilityLimitRules.LaunchRefusal(levels, FacilityLimitRules.EditorBuildingOf(facility), FacilityLimitRules.SiteBuildingOf(site), stats)
            : null;

    /// <summary>The same for a craft file's text (part count and launch mass; size is not known without the part models). Null when the file cannot be read: the spawn reports its own failure.</summary>
    public string? LaunchFacilityRefusalForCraftText(string craftText, CraftFacility facility, SpawnSite site)
    {
        if (!FacilityLimitsActive || TechParts is null)
            return null;
        var stats = FacilityLimitRules.OfCraftText(craftText, PartDefinitionByName, ResourceDensitiesKgPerUnit, TechParts is { } tech ? ModuleSupport.For(tech) : null);
        return stats is { } s ? LaunchFacilityRefusal(s, facility, site) : null;
    }

    /// <summary>The same for a craft file.</summary>
    public string? LaunchFacilityRefusalForCraftFile(string path, CraftFacility facility, SpawnSite site)
    {
        if (!FacilityLimitsActive)
            return null;
        try
        {
            return LaunchFacilityRefusalForCraftText(System.IO.File.ReadAllText(path), facility, site);
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Plan 2100: every launch check a craft file fails, gathered before anything loads: the facility limits (parts, mass, size), the parts not researched yet (with the node each needs) and the funds.
    /// Empty when it may launch (always in sandbox) or when the file cannot be read (the spawn reports its own failure). <paramref name="revert"/>: a revert launches what was launched before,
    /// so only the parts are checked, as the hub's launch always did.
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<LaunchCheckFailure> CheckLaunchForCraftFile(string path, PartCatalogue catalogue, CraftFacility facility, SpawnSite site, bool revert = false)
    {
        string text;
        try
        {
            text = System.IO.File.ReadAllText(path);
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            return System.Array.Empty<LaunchCheckFailure>();
        }
        System.Collections.Generic.IReadOnlyList<FacilityViolation> violations = System.Array.Empty<FacilityViolation>();
        if (!revert && Facilities is { Leveled: true } levels && TechParts is not null
            && FacilityLimitRules.OfCraftText(text, PartDefinitionByName, ResourceDensitiesKgPerUnit, TechParts is { } tech ? ModuleSupport.For(tech) : null) is { } stats)
            violations = FacilityLimitRules.Violations(levels, FacilityLimitRules.EditorBuildingOf(facility), FacilityLimitRules.SiteBuildingOf(site), stats);
        var locked = new System.Collections.Generic.List<(string Part, string Node)>();
        try
        {
            foreach (var part in LockedPartsInCraftText(text, catalogue))
                locked.Add((PartDisplayName(part), PartAvailability.LockOf(part)?.NodeTitle ?? "?"));
        }
        catch (System.InvalidOperationException)
        {
            // an unreadable file is the spawn's to report
        }
        double? charge = null;
        if (!revert && FundsActive && CostOfCraftText(text) is { } cost)
            charge = LaunchChargeOf(cost);
        // Plan 2286: a craft that names a part the install does not hold cannot be launched (nor loaded); the check lists which parts.
        return LaunchChecks.Build(violations, locked, charge, _funds?.Balance ?? 0.0, MissingPartsOfCraftText(text, catalogue));
    }

    /// <summary>
    /// Plan 2286: the parts a craft file names that <paramref name="catalogue"/> does not hold, in ordinal order; empty when all exist, or when the file cannot be read or parsed
    /// (its own failure is reported when it is loaded). The picker marks a craft with any of them and the launch refuses it.
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<string> CraftFileMissingParts(string path, PartCatalogue catalogue)
    {
        try
        {
            return MissingPartsOfCraftText(System.IO.File.ReadAllText(path), catalogue);
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            return System.Array.Empty<string>();
        }
    }

    /// <summary>
    /// Plan 2294: a craft that is about to be launched (a revert to the launch, a contract's craft, a hub launch that reaches the session) with parts the install does not hold is
    /// refused: the message (<c>#PERI_craft_missing_parts_x</c>) is posted as a toast and the log, and true is returned. Nothing of the session changes. False, and nothing posted,
    /// for an empty list (the craft's parts all exist).
    /// </summary>
    public bool RefuseCraftWithMissingParts(System.Collections.Generic.IReadOnlyList<string> missingNames)
    {
        if (missingNames.Count == 0)
            return false;
        PostMessage(Periapsis.Sim.Messages.MessageCategory.Vessel, Periapsis.Sim.Messages.MessageSeverity.Warning, MissingPartsTitle,
            Periapsis.Data.Localization.OwnText.Get("#PERI_craft_missing_parts_x", string.Join(", ", missingNames)), toast: true);
        return true;
    }

    private static System.Collections.Generic.IReadOnlyList<string> MissingPartsOfCraftText(string text, PartCatalogue catalogue)
    {
        try
        {
            return Periapsis.Sim.Craft.CraftMissingParts.NamesMissing(CraftDocument.Parse(text), catalogue);
        }
        catch (System.InvalidOperationException)
        {
            // an unreadable file is the load's to report
            return System.Array.Empty<string>();
        }
    }

    /// <summary>The install's resource densities in kg per unit (set by the bootstrap); null when none were read.</summary>
    public System.Collections.Generic.IReadOnlyDictionary<string, double>? ResourceDensitiesKgPerUnit { get; set; }

    /// <summary>The debug cheat: every building at the top level (a career game).</summary>
    public void UpgradeAllFacilities()
    {
        if (Facilities is not { Leveled: true } levels)
            return;
        foreach (var building in FacilityBuildings.All)
            levels.SetLevel(building, levels.MaxLevelOf(building));
    }
}
