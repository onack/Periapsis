// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.World;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 1898: the space centre's upgradable buildings as stand-in objects (<c>Upgradeables.UpgradeableFacility</c>), one per building of
/// <see cref="FacilityBuildings.All"/>. A building-levels mod (Custom Barn Kit) finds them in its space-centre addon and sets each one's level costs and
/// level count from its own config; the career then reads those figures back (<see cref="IExternalFacilityLevels"/>).
/// </summary>
public sealed partial class NativeModuleProvider : IExternalFacilityLevels
{
    private readonly Dictionary<string, Upgradeables.UpgradeableFacility> _buildingObjects = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1898: makes the buildings' stand-in objects (once; an object the world has destroyed is made again) and sets each one's current level from the
    /// head's levels (<c>ScenarioUpgradeableFacilities.PeriapsisLevels</c>, 1 to 3, read as the stock level 0 to 2). Called before the space centre's addons
    /// start, so an addon's <c>FindObjectsOfType</c> sees them. Their id is the stock form <c>SpaceCenter/&lt;building&gt;</c>.
    /// </summary>
    private void EnsureSpaceCentreBuildings()
    {
        foreach (var building in FacilityBuildings.All)
        {
            if (!_buildingObjects.TryGetValue(building, out var facility) || facility == null)
            {
                var go = new GameObject(building);
                facility = go.AddComponent<Upgradeables.UpgradeableFacility>();
                facility.id = "SpaceCenter/" + building;
                _buildingObjects[building] = facility;
            }
            if (ScenarioUpgradeableFacilities.PeriapsisLevels.TryGetValue(building, out var level))
                facility.setLevel(level - 1);
            // The stock registration: the building's saved node lists its live objects (a mod's addon reads them from there, as well as by a scene search).
            if (!ScenarioUpgradeableFacilities.protoUpgradeables.TryGetValue(facility.id, out var proto))
                ScenarioUpgradeableFacilities.protoUpgradeables[facility.id] = proto = new ScenarioUpgradeableFacilities.ProtoUpgradeable();
            proto.facilityRefs.RemoveAll(f => f == null);
            if (!proto.facilityRefs.Contains(facility))
                proto.facilityRefs.Add(facility);
        }
    }

    /// <summary>
    /// Plan 2160: the limit figures the mod's career-variables subclass (<c>GameVariables.Instance</c>, replaced by a building-levels mod's addon) answers, for each level of
    /// each building: the getter's value at the level's normalised position (0 at level 1, 1 at the top, as the stock game passes it). Only a getter the subclass overrides is
    /// asked, so the career keeps its own figure for every stat the mod leaves alone; the base class's "no limit" answers are never read as the mod's. A "no limit" answer
    /// (the largest value of the type, or a negative count) is a row with no value. Null when the instance is the stand-in's own or the mod overrides none.
    /// </summary>
    public IReadOnlyList<FacilityLimitRow>? FacilityLimitRows()
    {
        var vars = GameVariables.Instance;
        if (vars == null || vars.GetType() == typeof(GameVariables))
            return null;
        var rows = new List<FacilityLimitRow>();
        foreach (var building in FacilityBuildings.All)
        {
            var count = _buildingObjects.TryGetValue(building, out var facility) && facility != null && facility.UpgradeLevels is { Length: >= 2 } l ? l.Length : FacilityBuildings.MaxLevel;
            var isVab = building != FacilityBuildings.Sph && building != FacilityBuildings.Runway;
            for (var level = 1; level <= count; level++)
            {
                var norm = (level - 1) / (float)(count - 1);
                foreach (var key in FacilityLimitKeys.For(building))
                {
                    if (TryLimitAnswer(vars, building, key, norm, isVab, out var value))
                        rows.Add(new FacilityLimitRow(building, level, key, value, "[mod] the mod's own career variables", "Answered by the host's mod (plan 2160)."));
                }
            }
        }
        return rows.Count == 0 ? null : rows;
    }

    /// <summary>One stat's answer at a normalised level: true with the value (null = "no limit"), or false when the mod does not answer it.</summary>
    private static bool TryLimitAnswer(GameVariables vars, string building, string key, float norm, bool isVab, out double? value)
    {
        const float BigFloat = float.MaxValue / 2f;
        const int BigInt = int.MaxValue / 2;
        value = null;
        switch (key)
        {
            case FacilityLimitKeys.MaxParts when Overrides(vars, nameof(GameVariables.GetPartCountLimit)):
                { var v = vars.GetPartCountLimit(norm, isVab); value = v < 0 || v >= BigInt ? null : v; return true; }
            case FacilityLimitKeys.ActionGroups when Overrides(vars, nameof(GameVariables.UnlockedActionGroupsStock)):
                value = vars.UnlockedActionGroupsStock(norm, isVab) ? 1.0 : 0.0; return true;
            case FacilityLimitKeys.CustomActionGroups when Overrides(vars, nameof(GameVariables.UnlockedActionGroupsCustom)):
                value = vars.UnlockedActionGroupsCustom(norm, isVab) ? 1.0 : 0.0; return true;
            case FacilityLimitKeys.MaxMassTonnes when Overrides(vars, nameof(GameVariables.GetCraftMassLimit)):
                { var v = vars.GetCraftMassLimit(norm, isVab); value = v < 0 || v >= BigFloat ? null : v; return true; }
            case FacilityLimitKeys.MaxHeightMetres when Overrides(vars, nameof(GameVariables.GetCraftSizeLimit)):
                {
                    // Two frames, one vector. The runway's box is width x, length y, height z (the mod's 15, 20, 15 at level 1 is span 15, length 20,
                    // height 15 in the original's SPH dialog, plan 2179: the craft's long axis is its up axis there). The launch pad's vector is read as
                    // before (height y), which matches its stock 20 m at level 1 (plan 2160).
                    var s = vars.GetCraftSizeLimit(norm, isVab);
                    var v = building == FacilityBuildings.LaunchPad ? s.y : s.z;
                    value = v < 0 || v >= BigFloat ? null : v;
                    return true;
                }
            case FacilityLimitKeys.MaxWidthMetres when Overrides(vars, nameof(GameVariables.GetCraftSizeLimit)):
                {
                    // The pad's width is a diameter: the corner-to-corner span of its footprint (x and z, the pad's frame; stock 15 x 15 reads 21.2); the runway's is the box's own width x.
                    var s = vars.GetCraftSizeLimit(norm, isVab);
                    var unlimited = s.x < 0 || s.x >= BigFloat || s.z < 0 || s.z >= BigFloat;
                    value = unlimited ? null : building == FacilityBuildings.LaunchPad ? Math.Sqrt((double)s.x * s.x + (double)s.z * s.z) : s.x;
                    return true;
                }
            case FacilityLimitKeys.MaxLengthMetres when Overrides(vars, nameof(GameVariables.GetCraftSizeLimit)):
                {
                    // The runway's length is y (the SPH frame above); the pad keeps its z.
                    var s = vars.GetCraftSizeLimit(norm, isVab);
                    var v = building == FacilityBuildings.LaunchPad ? s.z : s.y;
                    value = v < 0 || v >= BigFloat ? null : v;
                    return true;
                }
            case FacilityLimitKeys.MaxContracts when Overrides(vars, nameof(GameVariables.GetActiveContractsLimit)):
                { var v = vars.GetActiveContractsLimit(norm); value = v < 0 || v >= BigInt ? null : v; return true; }
            case FacilityLimitKeys.FlightPlanning when Overrides(vars, nameof(GameVariables.UnlockedFlightPlanning)):
                value = vars.UnlockedFlightPlanning(norm) ? 1.0 : 0.0; return true;
            case FacilityLimitKeys.MaxCrew when Overrides(vars, nameof(GameVariables.GetActiveCrewLimit)):
                { var v = vars.GetActiveCrewLimit(norm); value = v < 0 || v >= BigInt ? null : v; return true; }
            case FacilityLimitKeys.Eva when Overrides(vars, nameof(GameVariables.UnlockedEVA)):
                value = vars.UnlockedEVA(norm) ? 1.0 : 0.0; return true;
            case FacilityLimitKeys.EvaFlags when Overrides(vars, nameof(GameVariables.UnlockedEVAFlags)):
                value = vars.UnlockedEVAFlags(norm) ? 1.0 : 0.0; return true;
            case FacilityLimitKeys.ScienceLimit when Overrides(vars, nameof(GameVariables.GetScienceCostLimit)):
                { var v = vars.GetScienceCostLimit(norm); value = v < 0 || v >= BigFloat ? null : v; return true; }
            case FacilityLimitKeys.ResourceTransfer when Overrides(vars, nameof(GameVariables.UnlockedFuelTransfer)):
                value = vars.UnlockedFuelTransfer(norm) ? 1.0 : 0.0; return true;
            case FacilityLimitKeys.TrackedObjectClass when Overrides(vars, nameof(GameVariables.UnlockedSpaceObjectDiscovery)):
                value = vars.UnlockedSpaceObjectDiscovery(norm) ? 1.0 : 0.0; return true;
            case FacilityLimitKeys.MaxStrategies when Overrides(vars, nameof(GameVariables.GetActiveStrategyLimit)):
                { var v = vars.GetActiveStrategyLimit(norm); value = v < 0 || v >= BigInt ? null : v; return true; }
            case FacilityLimitKeys.MaxCommitmentPercent when Overrides(vars, nameof(GameVariables.GetStrategyCommitRange)):
                value = vars.GetStrategyCommitRange(norm) * 100.0; return true;
            default:
                return false;
        }
    }

    /// <summary>True when the instance's class (a mod's subclass) overrides the named getter of <see cref="GameVariables"/>.</summary>
    private static bool Overrides(GameVariables vars, string method)
    {
        foreach (var m in vars.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
        {
            if (m.Name == method && m.DeclaringType != typeof(GameVariables) && m.GetBaseDefinition().DeclaringType == typeof(GameVariables))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Plan 1898: the upgrade cost of each level of each building the space centre's stand-in objects carry, by roster name (index = level - 1). A building
    /// with no level above the first priced is left out, so the career keeps its install figures for it. Null when none is priced.
    /// </summary>
    public IReadOnlyDictionary<string, double[]>? FacilityCosts()
    {
        var costs = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var pair in _buildingObjects)
        {
            if (pair.Value == null || pair.Value.UpgradeLevels is not { Length: >= 2 } levels)
                continue;
            var list = new double[levels.Length];
            var priced = false;
            for (var i = 0; i < list.Length; i++)
            {
                list[i] = levels[i] == null ? 0.0 : levels[i].levelCost;
                if (i > 0 && list[i] > 0.0)
                    priced = true;
            }
            if (priced)
                costs[pair.Key] = list;
        }
        return costs.Count == 0 ? null : costs;
    }
}
