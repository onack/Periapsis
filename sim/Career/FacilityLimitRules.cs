// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Career;

/// <summary>What a facility limit looks at on a craft: its parts, its launch mass and (where the part models are known) its size.</summary>
/// <param name="Parts">How many parts the craft has.</param>
/// <param name="MassTonnes">The launch mass with the tanks as filled. <c>[H]</c>: launch clamps count as parts and mass (owner observation needed).</param>
/// <param name="Size">Width, height and length in metres of the box round the craft, or null when the head has not measured it (a craft file picked in the hub has no models loaded).</param>
public readonly record struct CraftLimitStats(int Parts, double MassTonnes, (double Width, double Height, double Length)? Size);

/// <summary>One limit a craft is over.</summary>
/// <param name="Building">The building whose level sets the limit.</param>
/// <param name="Level">Its level now.</param>
/// <param name="Key">The <see cref="FacilityLimitKeys"/> key.</param>
/// <param name="Actual">What the craft has.</param>
/// <param name="Limit">What the level allows.</param>
public readonly record struct FacilityViolation(string Building, int Level, string Key, double Actual, double Limit)
{
    /// <summary>"40 parts: the Vehicle Assembly Building (level 1) supports 30; upgrade it." and the like.</summary>
    public string Text()
    {
        var name = Txt.Get("#PERI_fl_building", HubFacilityRules.DisplayName(Building), Level.ToString(CultureInfo.InvariantCulture));
        var actual = Actual.ToString("0.##", CultureInfo.InvariantCulture);
        var limit = Limit.ToString("0.##", CultureInfo.InvariantCulture);
        return Key switch
        {
            FacilityLimitKeys.MaxParts => Txt.Get("#PERI_fl_v_parts", actual, name, limit),
            FacilityLimitKeys.MaxMassTonnes => Txt.Get("#PERI_fl_v_mass", actual, name, limit),
            FacilityLimitKeys.MaxHeightMetres => Txt.Get("#PERI_fl_v_height", actual, name, limit),
            FacilityLimitKeys.MaxWidthMetres => Txt.Get("#PERI_fl_v_width", actual, name, limit),
            FacilityLimitKeys.MaxLengthMetres => Txt.Get("#PERI_fl_v_length", actual, name, limit),
            _ => Txt.Get("#PERI_fl_v_other", FacilityLimitKeys.Label(Key), actual, name, limit),
        };
    }
}

/// <summary>
/// The rules that turn a craft and the building levels into a yes or a list of reasons (plan 417, career step 03). The editor building (vessel assembly or spaceplane hangar) limits the part
/// count; the launch site (pad or runway) limits mass and size. Only career has limits (<see cref="FacilityLevels.LimitsOf"/> is empty elsewhere), and a stat with no recorded figure is
/// not limited, so every check is a plain comparison against what the table says.
/// </summary>
public static class FacilityLimitRules
{
    /// <summary>The craft file's own facility's building, by the editor that built it.</summary>
    public static string EditorBuildingOf(CraftFacility facility) => facility == CraftFacility.Sph ? FacilityBuildings.Sph : FacilityBuildings.Vab;

    /// <summary>
    /// Plan 806: why <paramref name="group"/> cannot be assigned to now, or null. The editor building's level 1 locks every group (the message says the building must be upgraded);
    /// level 2 opens the basic groups and keeps the ten custom ones locked; level 3 opens all. No levels (sandbox, none given) never refuses.
    /// </summary>
    public static string? ActionGroupRefusal(FacilityLevels? levels, CraftFacility facility, Periapsis.Sim.Craft.ActionGroupFlags group)
    {
        if (levels is null)
            return null;
        var building = EditorBuildingOf(facility);
        var limits = levels.LimitsOf(building);
        string? what = limits.ActionGroups == false ? Txt.Get("#PERI_fl_ag_locked")
            : group >= Periapsis.Sim.Craft.ActionGroupFlags.Custom01 && limits.CustomActionGroups == false ? Txt.Get("#PERI_fl_cag_locked")
            : null;
        return what is null ? null
            : Txt.Get("#PERI_fl_ag_upgrade", what, HubFacilityRules.DisplayName(building), levels.LevelOf(building).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The building a launch site belongs to: the runway's, or the pad's for any other site.</summary>
    public static string SiteBuildingOf(SpawnSite site) => site.IsRunway() ? FacilityBuildings.Runway : FacilityBuildings.LaunchPad;

    /// <summary>The limits a craft is over at the editor building and the launch site (empty: it may launch). Size is checked only when <paramref name="stats"/> has one.</summary>
    public static IReadOnlyList<FacilityViolation> Violations(FacilityLevels levels, string editorBuilding, string siteBuilding, CraftLimitStats stats)
    {
        var found = new List<FacilityViolation>();
        if (!levels.Leveled)
            return found;
        var editor = levels.LimitsOf(editorBuilding);
        var editorLevel = levels.LevelOf(editorBuilding);
        if (editor.MaxParts is { } maxParts && stats.Parts > maxParts)
            found.Add(new FacilityViolation(editorBuilding, editorLevel, FacilityLimitKeys.MaxParts, stats.Parts, maxParts));
        var site = levels.LimitsOf(siteBuilding);
        var siteLevel = levels.LevelOf(siteBuilding);
        if (site.MaxMassTonnes is { } maxMass && stats.MassTonnes > maxMass + 1e-9)
            found.Add(new FacilityViolation(siteBuilding, siteLevel, FacilityLimitKeys.MaxMassTonnes, stats.MassTonnes, maxMass));
        if (stats.Size is { } size)
        {
            if (site.MaxHeightMetres is { } maxHeight && size.Height > maxHeight + 1e-9)
                found.Add(new FacilityViolation(siteBuilding, siteLevel, FacilityLimitKeys.MaxHeightMetres, size.Height, maxHeight));
            if (site.MaxWidthMetres is { } maxWidth && size.Width > maxWidth + 1e-9)
                found.Add(new FacilityViolation(siteBuilding, siteLevel, FacilityLimitKeys.MaxWidthMetres, size.Width, maxWidth));
            if (site.MaxLengthMetres is { } maxLength && size.Length > maxLength + 1e-9)
                found.Add(new FacilityViolation(siteBuilding, siteLevel, FacilityLimitKeys.MaxLengthMetres, size.Length, maxLength));
        }
        return found;
    }

    /// <summary>The sentence refusing a launch, listing every limit the craft is over, or null when it may launch.</summary>
    public static string? LaunchRefusal(FacilityLevels levels, string editorBuilding, string siteBuilding, CraftLimitStats stats)
    {
        var violations = Violations(levels, editorBuilding, siteBuilding, stats);
        if (violations.Count == 0)
            return null;
        return Txt.Get("#PERI_fl_cannot_launch", string.Join(" ", violations.Select(v => v.Text())));
    }

    /// <summary>The part count the editor building supports, or null for no limit.</summary>
    public static int? PartLimit(FacilityLevels levels, string editorBuilding) => levels.LimitsOf(editorBuilding).MaxParts;

    // Plan 1483: the part count is not a placement limit. Like the launch mass it can be built over and is refused only at launch (Violations / LaunchRefusal).

    // ---- the numbers of a craft -------------------------------------------------------------------------------------------------------

    /// <summary>The stats of the editor's draft (size left for the head to measure).</summary>
    public static CraftLimitStats OfDraft(EditorAssemblyDraft draft, System.Func<string, PartDefinition?> lookup, IReadOnlyDictionary<string, double>? densitiesKgPerUnit)
    {
        var mass = 0.0;
        var count = 0;
        // Plan 1488: only the parts attached to the craft count (a loose "ghost" part is not saved or launched), for the count, the mass and the launch check alike.
        draft = draft.CopyConnectedToRoot();
        foreach (var e in draft.Entries)
        {
            var def = lookup(e.PartName);
            if (LaunchClampData.HasClamp(def))
                continue; // plan 1513: a launch clamp is not part of the craft for the part count, the mass or the size limits (it still costs)
            count++;
            var dry = e.MassTonnes ?? def?.MassTonnes ?? 0.0;
            IReadOnlyDictionary<string, double>? amounts = null;
            if (e.LaunchSettings?.ResourceFills is { } fills && def is not null)
            {
                var map = new Dictionary<string, double>(System.StringComparer.Ordinal);
                // Plan 2361: the tanks the editor holds, with a DLL mod's (EditorPartResources), not the config's RESOURCE nodes alone.
                foreach (var spec in EditorPartResources.Of(def, e.KeptModules))
                    map[spec.Name] = fills.TryGetValue(spec.Name, out var fill) ? System.Math.Max(0.0, System.Math.Min(spec.MaxAmount, fill)) : spec.MaxAmount;
                amounts = map;
            }
            mass += dry + ResourceTonnes(def, amounts, densitiesKgPerUnit, e.KeptModules);
        }
        return new CraftLimitStats(count, mass, null);
    }

    /// <summary>The stats of a craft file's text: its part count and launch mass (each part's own resource amounts, else the definition's full tanks). Null when the text is not a craft.</summary>
    public static CraftLimitStats? OfCraftText(string craftText, System.Func<string, PartDefinition?> lookup, IReadOnlyDictionary<string, double>? densitiesKgPerUnit)
    {
        CraftDocument document;
        try
        {
            document = CraftDocument.Parse(craftText);
        }
        catch (System.Exception ex) when (ex is System.InvalidOperationException or System.ArgumentException or System.FormatException)
        {
            return null;
        }
        var mass = 0.0;
        var count = 0;
        foreach (var p in document.Parts)
        {
            var def = lookup(p.GetPartName());
            if (LaunchClampData.HasClamp(def))
                continue; // plan 1513: launch clamps are not counted
            count++;
            IReadOnlyDictionary<string, double>? amounts = null;
            var hasInstance = p.ChildNodes.Any(child => string.Equals(child.Name, CraftResourceBuilder.ResourceNodeName, System.StringComparison.Ordinal));
            if (hasInstance)
            {
                var map = new Dictionary<string, double>(System.StringComparer.Ordinal);
                foreach (var spec in CraftResourceBuilder.ResourcesForInstance(p, def))
                    map[spec.Name] = spec.Amount;
                amounts = map;
            }
            mass += (def?.MassTonnes ?? 0.0) + ResourceTonnes(def, amounts, densitiesKgPerUnit);
        }
        return new CraftLimitStats(count, mass, null);
    }

    /// <summary>The tonnes of a part's resources: <paramref name="amounts"/>, or the full tanks the editor holds with the kept craft modules (plan 2361) when null.</summary>
    private static double ResourceTonnes(PartDefinition? def, IReadOnlyDictionary<string, double>? amounts, IReadOnlyDictionary<string, double>? densities, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? kept = null)
    {
        if (def is null || densities is null)
            return 0.0;
        var tonnes = 0.0;
        if (amounts is null)
        {
            foreach (var spec in EditorPartResources.Of(def, kept))
                tonnes += spec.MaxAmount * Density(densities, spec.Name) / 1000.0;
        }
        else
        {
            foreach (var (name, amount) in amounts)
                tonnes += System.Math.Max(0.0, amount) * Density(densities, name) / 1000.0;
        }
        return tonnes;
    }

    private static double Density(IReadOnlyDictionary<string, double> densities, string name) => densities.TryGetValue(name, out var d) ? d : 0.0;
}
