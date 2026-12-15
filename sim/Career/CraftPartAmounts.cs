// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Career;

/// <summary>
/// Plan 2363 (D): what a craft file's part holds and the kept craft modules it carries, read as the editor's draft reads them. A saved craft is priced and
/// weighed by the same rule as the draft (<see cref="CraftCostRules.OfDraft"/>, <see cref="FacilityLimitRules.OfDraft"/>): the tanks the part really has
/// (<see cref="EditorPartResources.Of"/>, a DLL mod's tanks included), each filled to the file's <c>RESOURCE</c> amount of that name clamped to
/// <c>[0, MaxAmount]</c>, else full. A file resource the part has no tank for is dropped.
/// </summary>
public static class CraftPartAmounts
{
    /// <summary>The part's tank amounts (name to units), or null when the file names no <c>RESOURCE</c> (the part is full), and the kept modules to price with.</summary>
    /// <param name="Amounts">Each tank's content, or null: full.</param>
    /// <param name="Kept">The kept module nodes and the part's <c>RESOURCE</c>/<c>ATTACHNODE</c> nodes, as the draft keeps them; null when the part keeps none.</param>
    public readonly record struct Result(IReadOnlyDictionary<string, double>? Amounts, IReadOnlyList<ConfigNode>? Kept);

    /// <summary>
    /// The amounts and kept nodes of <paramref name="part"/>. <paramref name="def"/> is its definition (null: unknown, the file's own amounts are kept);
    /// <paramref name="modules"/> is the table of the catalogue's modules (null: no kept modules, the config's tanks only).
    /// </summary>
    public static Result Of(CraftPart part, PartDefinition? def, ModuleSupport? modules)
    {
        var kept = KeptOf(part, modules);
        var fileAmounts = FileAmounts(part);
        if (fileAmounts is null)
            return new Result(null, kept);

        var map = new Dictionary<string, double>(System.StringComparer.Ordinal);
        if (def is null)
        {
            // Not priced or weighed without a definition (the caller's unknown part): the file's own amounts stand.
            foreach (var (name, amount) in fileAmounts)
                map[name] = amount;
            return new Result(map, kept);
        }
        foreach (var spec in EditorPartResources.Of(def, kept))
            map[spec.Name] = fileAmounts.TryGetValue(spec.Name, out var amount)
                ? System.Math.Max(0.0, System.Math.Min(spec.MaxAmount, amount))
                : spec.MaxAmount;
        return new Result(map, kept);
    }

    /// <summary>
    /// The part's dry mass (tonnes) as the draft has it (the loader's mass overrides): a B9 subtype's mass, else a mod-rescaled part's mass from its kept
    /// modules, else a part with no saved module state's mass from its module; otherwise the config's. <paramref name="modules"/> null: the config's.
    /// </summary>
    public static double DryTonnes(CraftPart part, PartDefinition def, ModuleSupport? modules)
    {
        if (modules is null)
            return def.MassTonnes ?? 0.0;
        if (modules.KeptNodesOf(part.ChildNodes) is { } keptModuleNodes)
        {
            var kept = keptModuleNodes.Concat(part.ChildNodes.Where(n => n.Name is "RESOURCE" or "ATTACHNODE")).ToList();
            if (def.B9Modules.Count > 0 && def.WithSavedB9(kept) is { MassTonnes: > 0 } bound && !ReferenceEquals(bound, def))
                return bound.MassTonnes ?? 0.0;
            if (ExternalModules.PartScale(def, kept) is { } scale)
                return scale.MassTonnes;
        }
        else if (ExternalModules.PartScale(def, CraftModuleMass.NodesOf(part, modules)) is { MassTonnes: > 0 } moduleMass)
            return moduleMass.MassTonnes;
        return def.MassTonnes ?? 0.0;
    }

    /// <summary>The kept nodes the draft keeps for a part: the module nodes the module table keeps, with the part's own <c>RESOURCE</c> and <c>ATTACHNODE</c> nodes.</summary>
    private static IReadOnlyList<ConfigNode>? KeptOf(CraftPart part, ModuleSupport? modules)
    {
        if (modules?.KeptNodesOf(part.ChildNodes) is not { } keptModuleNodes)
            return null;
        return keptModuleNodes.Concat(part.ChildNodes.Where(n => n.Name is "RESOURCE" or "ATTACHNODE")).ToList();
    }

    /// <summary>The file's <c>RESOURCE</c> amounts by name, read as the draft reads them (name, amount and maxAmount all present and numeric); null when the part has no <c>RESOURCE</c> node.</summary>
    private static Dictionary<string, double>? FileAmounts(CraftPart part)
    {
        Dictionary<string, double>? fills = null;
        foreach (var node in part.ChildNodes)
        {
            if (!string.Equals(node.Name, CraftResourceBuilder.ResourceNodeName, System.StringComparison.Ordinal))
                continue;
            var nameValues = node.GetValues("name");
            var amountValues = node.GetValues("amount");
            var maxValues = node.GetValues("maxAmount");
            if (nameValues.Count == 0 || amountValues.Count == 0 || maxValues.Count == 0)
                continue;
            if (!double.TryParse(amountValues[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
                continue;
            if (!double.TryParse(maxValues[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                continue;
            fills ??= new Dictionary<string, double>(System.StringComparer.Ordinal);
            fills[nameValues[0].Trim()] = amount;
        }
        return fills;
    }
}
