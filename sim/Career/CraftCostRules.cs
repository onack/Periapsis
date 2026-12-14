// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Career;

/// <summary>
/// What a part is worth (plan 415, career step 02). The cfg <c>cost</c> includes the part's full resource content <c>[P]</c> (<see cref="FundsTuning"/>), so the dry cost is the cost less the full
/// content at the install's unit costs, a variant adds its own delta, and the part as it stands is the dry cost plus what it holds. Resource unit costs come from the install's resource
/// definitions at run time (<see cref="Periapsis.Sim.Config.ResourceDefinitionConfig.UnitCostsFromDirectory"/>).
/// </summary>
public static class PartCostRules
{
    /// <summary>The value of the part's full resources at <paramref name="unitCosts"/> (a resource with no unit cost is free).</summary>
    public static double FullResourceValue(PartDefinition part, IReadOnlyDictionary<string, double>? unitCosts)
    {
        var sum = 0.0;
        foreach (var spec in CraftResourceBuilder.ParseResourceNodes(part.SourceNode))
            sum += spec.MaxAmount * UnitCost(unitCosts, spec.Name);
        return sum;
    }

    /// <summary>
    /// Plan 2361: the value of the part's full tanks as the editor holds them, with the kept craft modules (a DLL mod's tanks count, <see cref="EditorPartResources"/>).
    /// With no provider it is <see cref="FullResourceValue(PartDefinition, IReadOnlyDictionary{string, double}?)"/> exactly.
    /// </summary>
    public static double FullContentValue(PartDefinition part, IReadOnlyDictionary<string, double>? unitCosts, IReadOnlyList<ConfigNode>? kept)
    {
        var sum = 0.0;
        foreach (var spec in EditorPartResources.Of(part, kept))
            sum += spec.MaxAmount * UnitCost(unitCosts, spec.Name);
        return sum;
    }

    /// <summary>
    /// The cost of a part with empty tanks: its cost less its full content, plus the variant's delta; never below zero. The content is the config's
    /// <c>RESOURCE</c> nodes only (plan 2361): RealFuels' tanks are not in the config cost (<c>Jumping Flea</c>'s booster: cost 200, no config resource,
    /// a full RF tank worth 2,110), so they are added on top in <see cref="CraftCostRules"/>, never subtracted here.
    /// </summary>
    public static double Dry(PartDefinition part, string? variant, IReadOnlyDictionary<string, double>? unitCosts) =>
        System.Math.Max(0.0, (part.Cost ?? 0.0) - FullResourceValue(part, unitCosts)) + VariantDelta(part, variant);

    /// <summary>The variant's cost delta (0 for a part with no variants or the default one).</summary>
    public static double VariantDelta(PartDefinition part, string? variant) => part.Variants is { } entry ? entry.Active(variant).CostDelta : 0.0;

    /// <summary>The value of resource amounts (name to units) at the unit costs.</summary>
    public static double ResourceValue(IEnumerable<KeyValuePair<string, double>> amounts, IReadOnlyDictionary<string, double>? unitCosts)
    {
        var sum = 0.0;
        foreach (var (name, amount) in amounts)
            sum += System.Math.Max(0.0, amount) * UnitCost(unitCosts, name);
        return sum;
    }

    /// <summary>True for a launch clamp (the part has a <c>LaunchClamp</c> module).</summary>
    public static bool IsLaunchClamp(PartDefinition part) => Periapsis.Data.Parts.LaunchClampData.HasClamp(part);

    private static double UnitCost(IReadOnlyDictionary<string, double>? unitCosts, string name) =>
        unitCosts is not null && unitCosts.TryGetValue(name, out var c) ? c : 0.0;
}

/// <summary>One part of a craft for costing: its name, its variant, what its tanks hold (null: full) and the funds the items stored in its slots are worth (plan 447, joins the dry cost).</summary>
public readonly record struct CostedPart(string PartName, string? Variant, IReadOnlyDictionary<string, double>? Amounts, double Items = 0.0, IReadOnlyDictionary<string, string>? B9Choices = null, IReadOnlyList<ConfigNode>? Kept = null); // plan 678: the B9 subtypes the part is set to (module id to saved text; null: the defaults); plan 2361: the kept craft modules (a DLL mod's tanks, when Amounts is null)

/// <summary>The cost of a craft (plan 415): what it is without fuel, the fuel and other contents, and the launch clamps' share of the total.</summary>
/// <param name="Dry">Cost with empty tanks, variants included.</param>
/// <param name="Resources">Value of what the tanks hold.</param>
/// <param name="ClampValue">The part of <see cref="Total"/> that is launch clamps (left out of <see cref="LaunchCharge"/>, <c>[H]</c>).</param>
/// <param name="Unpriced">Parts the catalogue does not know (they cost nothing here).</param>
public sealed record CraftCost(double Dry, double Resources, double ClampValue, int Unpriced)
{
    /// <summary>Dry cost plus the contents: what the editor shows.</summary>
    public double Total => Dry + Resources;

    /// <summary>What a launch takes: the total without the launch clamps.</summary>
    public double LaunchCharge => System.Math.Max(0.0, Total - ClampValue);

    /// <summary>"12,345 (dry 8,000)" or just the total when there is no fuel.</summary>
    public string Text()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return Resources > 0.5 ? Periapsis.Data.Localization.OwnText.Get("#PERI_cc_dry", Total.ToString("N0", inv), Dry.ToString("N0", inv)) : Total.ToString("N0", inv);
    }
}

/// <summary>Costing a craft from a list of parts, an editor draft, a craft file's text or a flying vessel (plan 415).</summary>
public static class CraftCostRules
{
    /// <summary>The cost of the parts. <paramref name="lookup"/> finds a part by name (null: unknown, counted in <see cref="CraftCost.Unpriced"/>).</summary>
    public static CraftCost Compute(IEnumerable<CostedPart> parts, Func<string, PartDefinition?> lookup, IReadOnlyDictionary<string, double>? unitCosts)
    {
        double dry = 0.0, resources = 0.0, clamps = 0.0;
        var unpriced = 0;
        foreach (var p in parts)
        {
            if (lookup(p.PartName) is not { } def)
            {
                unpriced++;
                continue;
            }
            def = def.WithB9Choices(p.B9Choices); // plan 678: the cost and content of the saved subtypes
            var partDry = PartCostRules.Dry(def, p.Variant, unitCosts) + p.Items;
            var content = p.Amounts is null
                ? PartCostRules.FullContentValue(def, unitCosts, p.Kept)
                : PartCostRules.ResourceValue(p.Amounts, unitCosts);
            dry += partDry;
            resources += content;
            if (PartCostRules.IsLaunchClamp(def))
                clamps += partDry + content;
        }
        return new CraftCost(dry, resources, clamps, unpriced);
    }

    /// <summary>The cost of one part with the contents in <paramref name="amounts"/> (null: full).</summary>
    public static CraftCost OfPart(PartDefinition part, string? variant, IReadOnlyDictionary<string, double>? amounts, IReadOnlyDictionary<string, double>? unitCosts) =>
        Compute(new[] { new CostedPart(part.Name, variant, amounts) }, n => string.Equals(n, part.Name, StringComparison.Ordinal) ? part : null, unitCosts);

    /// <summary>The cost of an editor draft: each entry's variant and fills (a resource the player did not touch is full).</summary>
    public static CraftCost OfDraft(EditorAssemblyDraft draft, Func<string, PartDefinition?> lookup, IReadOnlyDictionary<string, double>? unitCosts)
    {
        var parts = new List<CostedPart>(draft.Entries.Count);
        foreach (var e in draft.Entries)
            parts.Add(CostedPartOf(e, lookup(e.PartName), lookup));
        return Compute(parts, lookup, unitCosts);
    }

    /// <summary>
    /// One draft entry for costing: its variant and, when the player set fills, each resource's amount (one the player did not touch is full). With <paramref name="lookup"/> the items
    /// stored in its slots are costed too (plan 447).
    /// </summary>
    public static CostedPart CostedPartOf(EditorAssemblyDraftEntry entry, PartDefinition? definition, Func<string, PartDefinition?>? lookup = null)
    {
        var items = lookup is null ? 0.0 : Periapsis.Sim.Inventory.EditorInventory.ItemsCost(entry.LaunchSettings?.InventoryModule, lookup);
        IReadOnlyDictionary<string, double>? amounts = null;
        var b9 = B9PartSwitch.ChoicesOf(entry.KeptModules);
        definition = definition?.WithB9Choices(b9);
        if (entry.LaunchSettings?.ResourceFills is { } fills && definition is not null)
        {
            var map = new Dictionary<string, double>(StringComparer.Ordinal);
            // Plan 2361: the tanks the editor holds (a DLL mod's tanks with the config's), not the config's RESOURCE nodes alone.
            foreach (var spec in EditorPartResources.Of(definition, entry.KeptModules))
                map[spec.Name] = fills.TryGetValue(spec.Name, out var fill) ? System.Math.Max(0.0, System.Math.Min(spec.MaxAmount, fill)) : spec.MaxAmount;
            amounts = map;
        }
        return new CostedPart(entry.PartName, entry.LaunchSettings?.SelectedVariant, amounts, items, b9, entry.KeptModules);
    }

    /// <summary>The cost of a craft file's text: each part's own <c>RESOURCE</c> amounts (else the definition's full tanks) and its saved variant.</summary>
    public static CraftCost OfCraftText(string craftText, Func<string, PartDefinition?> lookup, IReadOnlyDictionary<string, double>? unitCosts)
    {
        var document = CraftDocument.Parse(craftText);
        var parts = new List<CostedPart>(document.Parts.Count);
        foreach (var p in document.Parts)
        {
            var name = p.GetPartName();
            var def = lookup(name);
            IReadOnlyDictionary<string, double>? amounts = null;
            var hasInstance = false;
            foreach (var child in p.ChildNodes)
                if (string.Equals(child.Name, CraftResourceBuilder.ResourceNodeName, StringComparison.Ordinal))
                    hasInstance = true;
            if (hasInstance)
            {
                var map = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var spec in CraftResourceBuilder.ResourcesForInstance(p, def))
                    map[spec.Name] = spec.Amount;
                amounts = map;
            }
            string? variant = null;
            var items = 0.0;
            foreach (var child in p.ChildNodes)
            {
                if (Periapsis.Data.Inventory.InventoryModuleState.IsInventoryModule(child))
                    items += Periapsis.Sim.Inventory.EditorInventory.ItemsCost(Periapsis.Sim.Inventory.InventoryStateCodec.ModuleText(child), lookup);
                if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal) || !child.GetValues("name").Contains(PartVariantsData.ModuleName))
                    continue;
                var chosen = child.GetValues(PartVariantsData.SelectedVariantKey);
                if (chosen.Count > 0 && !string.IsNullOrWhiteSpace(chosen[0]))
                    variant = chosen[0].Trim();
            }
            parts.Add(new CostedPart(name, variant, amounts, items, B9PartSwitch.SavedChoices(p.ChildNodes) is { Count: > 0 } b9 ? b9 : null));
        }
        return Compute(parts, lookup, unitCosts);
    }

    /// <summary>The cost of a flying vessel as it stands: its assembly parts, their selected variants and what each part's tanks hold now.</summary>
    public static CraftCost OfVessel(WorldVessel vessel, Func<string, PartDefinition?> lookup, IReadOnlyDictionary<string, double>? unitCosts)
    {
        var parts = new List<CostedPart>();
        var held = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);
        if (vessel.Inventory is { } inventory)
        {
            foreach (var tank in inventory.Tanks)
            {
                if (tank.OwnerPartInstanceId is not { } owner)
                    continue;
                if (!held.TryGetValue(owner, out var map))
                    held[owner] = map = new Dictionary<string, double>(StringComparer.Ordinal);
                map[tank.Definition.Name] = map.TryGetValue(tank.Definition.Name, out var before) ? before + tank.Amount : tank.Amount;
            }
        }
        foreach (var part in vessel.AssemblyParts ?? Array.Empty<CraftAssemblyPart>())
        {
            string? variant = null;
            vessel.SelectedVariants?.TryGetValue(part.PartInstanceId, out variant);
            // A part whose tanks the inventory does not list holds nothing (a tank the flight emptied and dropped) when the vessel has an inventory at all.
            IReadOnlyDictionary<string, double>? amounts = held.TryGetValue(part.PartInstanceId, out var m) ? m
                : vessel.Inventory is not null ? new Dictionary<string, double>() : null;
            string? stored = null;
            vessel.InventoryStates?.TryGetValue(part.PartInstanceId, out stored);
            parts.Add(new CostedPart(part.PartName, variant, amounts, Periapsis.Sim.Inventory.EditorInventory.ItemsCost(stored, lookup), B9PartSwitch.ChoicesOf(part.KeptModules), part.KeptModules));
        }
        return Compute(parts, lookup, unitCosts);
    }
}
