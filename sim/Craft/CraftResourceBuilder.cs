// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Craft;

/// <summary>One parsed <c>RESOURCE</c> block under a PART definition or craft instance.</summary>
public readonly record struct PartResourceSpec(
    string Name,
    double Amount,
    double MaxAmount,
    int? Stage,
    ResourceFlowMode FlowMode);

/// <summary>Result of building wet inventory from craft + parts + densities.</summary>
public readonly record struct CraftInventoryBuild(
    ResourceInventory Inventory,
    double DryMassKg,
    double PropellantMassKg,
    double WetMassKg,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> UnknownResourceNames);

/// <summary>
/// Map PART nested <c>RESOURCE</c> blocks → <see cref="ResourceTank"/> list for a craft.
/// Density from a name→density table; unknown names use density <b>1.0</b> and a warning (no throw).
/// </summary>
public static class CraftResourceBuilder
{
    public const string ResourceNodeName = "RESOURCE";
    public const double DefaultUnknownDensity = 1.0;

    /// <summary>
    /// Collect <c>RESOURCE</c> children of a PART config node (definition or craft instance).
    /// </summary>
    public static IReadOnlyList<PartResourceSpec> ParseResourceNodes(ConfigNode partNode)
    {
        Guard.ThrowIfNull(partNode);
        var list = new List<PartResourceSpec>();
        foreach (var child in partNode.Nodes)
        {
            if (!string.Equals(child.Name, ResourceNodeName, StringComparison.Ordinal))
                continue;
            if (TryParseResourceNode(child, out var spec))
                list.Add(spec);
        }

        return list;
    }

    /// <summary>
    /// Resources for a craft part instance: craft-instance <c>RESOURCE</c> children if any,
    /// else resources from the catalogue part definition.
    /// </summary>
    public static IReadOnlyList<PartResourceSpec> ResourcesForInstance(
        CraftPart craftPart,
        PartDefinition? definition)
    {
        Guard.ThrowIfNull(craftPart);

        // Instance-level RESOURCE (stock craft often stores amounts here)
        var fromInstance = new List<PartResourceSpec>();
        foreach (var child in craftPart.ChildNodes)
        {
            if (!string.Equals(child.Name, ResourceNodeName, StringComparison.Ordinal))
                continue;
            if (TryParseResourceNode(child, out var spec))
                fromInstance.Add(spec);
        }

        if (definition is null)
            return fromInstance.Count > 0 ? fromInstance : Array.Empty<PartResourceSpec>();

        if (ExternalModules.Provider is null)
            return fromInstance.Count > 0 ? fromInstance : ParseResourceNodes(definition.SourceNode);

        // Plan 2360: the part as a DLL mod leaves it (the life-support mod's supplies on a crewed pod), asked with the part's saved modules so a mod that
        // sizes or switches tanks by its saved state reports that state's tanks. A fresh list each call: the answer may change once a scene's mods ran.
        var modules = craftPart.ChildNodes.Where(n => string.Equals(n.Name, "MODULE", StringComparison.Ordinal)).ToList();
        var asLeft = EditorPartResources.Of(definition, modules);
        if (fromInstance.Count == 0)
            return asLeft; // saved without RESOURCE nodes: what the editor would have given it
        // A part is made from its prefab and the craft's RESOURCE nodes set what they name; a resource the mod added that the craft does not name (and
        // the config does not list) keeps the part's own amount, as in the original.
        var named = new HashSet<string>(fromInstance.Select(r => r.Name), StringComparer.Ordinal);
        var config = new HashSet<string>(ParseResourceNodes(definition.SourceNode).Select(r => r.Name), StringComparer.Ordinal);
        foreach (var extra in asLeft)
            if (!named.Contains(extra.Name) && !config.Contains(extra.Name))
                fromInstance.Add(extra);
        return fromInstance;
    }

    /// <summary>
    /// Plan 2332 (G): the resources a craft part holds when a flight spawns it from its saved craft. The instance's <c>RESOURCE</c> nodes when the craft
    /// saved them (the editor always does). Otherwise, with a provider, the list the editor shows for the part (<see cref="EditorPartResources.Of"/>: a DLL
    /// module's tanks, filled as the module leaves them, with the kept module nodes); else the config's. A craft written by hand has no RESOURCE nodes, so a
    /// DLL tank (the fuel mod's <c>ModuleFuelTanks</c>) would otherwise spawn empty.
    /// </summary>
    public static IReadOnlyList<PartResourceSpec> ResourcesForSpawn(CraftPart craftPart, PartDefinition? definition, IReadOnlyDictionary<string, PartDefinition>? catalogue)
    {
        Guard.ThrowIfNull(craftPart);
        if (definition is null || catalogue is null || ExternalModules.Provider is null
            || craftPart.ChildNodes.Any(child => string.Equals(child.Name, ResourceNodeName, StringComparison.Ordinal)))
            return ResourcesForInstance(craftPart, definition);
        return EditorPartResources.Of(definition, CraftModuleMass.NodesOf(craftPart, ModuleSupport.For(catalogue)));
    }

    /// <summary>
    /// Build inventory: dry mass from PART <c>mass</c>; tanks in craft PART order, then RESOURCE order.
    /// </summary>
    /// <param name="densities">Resource name → density (kg/unit). Missing → <see cref="DefaultUnknownDensity"/>.</param>
    public static CraftInventoryBuild BuildInventory(
        CraftDocument craft,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        IReadOnlyDictionary<string, double>? densities = null,
        int currentStage = 0)
    {
        Guard.ThrowIfNull(craft);
        Guard.ThrowIfNull(partCatalogue);

        densities ??= new Dictionary<string, double>(StringComparer.Ordinal);

        // Plan 1778: the dry mass of a part a mod module sizes is the module's (the same number the launched craft's CraftAssembly takes).
        var dryEst = CraftMassEstimate.EstimateDryMass(craft, partCatalogue, (cp, def) => CraftModuleMass.Bind(cp, def, partCatalogue));
        var dryMassKg = dryEst.TotalMassTonnes > 0 ? Units.MassUnits.TonnesToKg(dryEst.TotalMassTonnes) : 1.0;

        var tanks = new List<ResourceTank>();
        var warnings = new List<string>();
        var unknown = new List<string>();
        var unknownSet = new HashSet<string>(StringComparer.Ordinal);

        foreach (var craftPart in craft.Parts)
        {
            partCatalogue.TryGetValue(craftPart.GetPartName(), out var def);
            def = def?.WithB9Choices(B9PartSwitch.SavedChoices(craftPart.ChildNodes)); // plan 1390: the saved part switch subtypes' resources
            var specs = ResourcesForSpawn(craftPart, def, partCatalogue);

            // A tank with no explicit stage key inherits the owning part's istg.
            var partIstg = CraftAssembly.ReadStage(craftPart);

            foreach (var spec in specs)
            {
                double density;
                if (densities.TryGetValue(spec.Name, out var d))
                {
                    density = d;
                }
                else
                {
                    density = DefaultUnknownDensity;
                    if (unknownSet.Add(spec.Name))
                    {
                        unknown.Add(spec.Name);
                        warnings.Add(
                            $"Unknown resource '{spec.Name}': density defaulted to {DefaultUnknownDensity}.");
                    }
                }

                var defn = ResourceDefinition.Create(spec.Name, density);
                // Resolve tank stage: explicit spec.Stage if non-null, else part's istg if valid, else 0
                var tankStage = spec.Stage ?? partIstg ?? 0;
                // Plan 2360: an amount above the tank's maximum is filled to the maximum (a part switch's default subtype gave a smaller tank than
                // the config's amount; the original clamps a resource's amount to its maximum).
                var amount = spec.Amount;
                if (spec.MaxAmount >= 0 && (amount > spec.MaxAmount || amount < 0))
                {
                    if (amount - spec.MaxAmount > 1e-9)
                        warnings.Add($"Resource '{spec.Name}' on {craftPart.GetPartName()}: amount {amount} above its maximum {spec.MaxAmount}; filled to the maximum.");
                    amount = System.Math.Clamp(amount, 0.0, spec.MaxAmount);
                }
                tanks.Add(ResourceTank.Create(
                    defn, amount, spec.MaxAmount, tankStage, spec.FlowMode,
                    ownerPartInstanceId: craftPart.PartValue));
            }
        }

        var inv = new ResourceInventory(dryMassKg, tanks, currentStage);
        var propMass = inv.TotalMassKg - dryMassKg;
        return new CraftInventoryBuild(inv, dryMassKg, propMass, inv.TotalMassKg, warnings, unknown);
    }

    /// <summary>Overload using <see cref="PartCatalogue.ByName"/>.</summary>
    public static CraftInventoryBuild BuildInventory(
        CraftDocument craft,
        PartCatalogue partCatalogue,
        IReadOnlyDictionary<string, double>? densities = null,
        int currentStage = 0)
    {
        Guard.ThrowIfNull(partCatalogue);
        return BuildInventory(craft, partCatalogue.ByName, densities, currentStage);
    }

    /// <summary>
    /// Build name→density map from <see cref="ResourceDefinition"/> list (first wins).
    /// </summary>
    public static IReadOnlyDictionary<string, double> DensityMap(IEnumerable<ResourceDefinition> definitions)
    {
        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var d in definitions)
            map.TryAdd(d.Name, d.DensityKgPerUnit);
        return map;
    }

    public static bool TryParseResourceNode(ConfigNode node, out PartResourceSpec spec)
    {
        spec = default;
        Guard.ThrowIfNull(node);
        if (!string.Equals(node.Name, ResourceNodeName, StringComparison.Ordinal))
            return false;

        var names = node.GetValues("name");
        if (names.Count == 0 || string.IsNullOrWhiteSpace(names[0]))
            return false;

        var amount = 0.0;
        var amounts = node.GetValues("amount");
        if (amounts.Count > 0
            && !double.TryParse(amounts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out amount))
            return false;

        var maxAmount = amount;
        var maxVals = node.GetValues("maxAmount");
        if (maxVals.Count > 0)
        {
            if (!double.TryParse(maxVals[0], NumberStyles.Float, CultureInfo.InvariantCulture, out maxAmount))
                return false;
        }

        if (maxAmount < 0 || amount < 0)
            return false;
        if (amount > maxAmount)
            amount = maxAmount;

        int? stage = null;
        var stageVals = node.GetValues("stage");
        if (stageVals.Count > 0
            && int.TryParse(stageVals[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var st))
            stage = st;

        var flowMode = ResourceFlowMode.AllVessel;
        var flowVals = node.GetValues("flowMode");
        if (flowVals.Count > 0)
            flowMode = ResourceFlowModeParser.Parse(flowVals[0]);

        spec = new PartResourceSpec(names[0].Trim(), amount, maxAmount, stage, flowMode);
        return true;
    }
}
