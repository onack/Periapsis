// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Plan 1778: the dry mass a placed part weighs when a mod module sizes it. The editor draft takes that mass from the module
/// (<c>EditorAssemblyDraftCraftLoader</c>, plan 1761) and the craft file keeps the module's state; the launch builds the craft from
/// that file, so its dry mass is the same number. A part no module sizes keeps its catalogue mass.
/// </summary>
public static class CraftModuleMass
{
    /// <summary>The definition bound to the mass its craft part's modules report (the definition itself when none reports one).</summary>
    public static PartDefinition Bind(CraftPart craftPart, PartDefinition definition, IReadOnlyDictionary<string, PartDefinition> catalogue)
    {
        if (ExternalModules.Provider is null)
            return definition;
        return ExternalModules.PartScale(definition, NodesOf(craftPart, ModuleSupport.For(catalogue))) is { MassTonnes: > 0 } scale
            ? definition.WithModuleMass(scale.MassTonnes)
            : definition;
    }

    /// <summary>
    /// Plan 2055: the factor a DLL module's rescale puts on a stock engine's maximum thrust (its <c>maxThrust</c> as the module left it over the config's). The
    /// engine's thrust and fuel flow follow it (<see cref="CraftAssemblyPart.EngineThrustFactor"/>). 1 for a part that is no engine or that no module resized.
    /// </summary>
    public static double EngineThrustFactor(CraftPart craftPart, PartDefinition? definition, IReadOnlyDictionary<string, PartDefinition> catalogue) =>
        EngineThrustFactorOf(definition, NodesOf(craftPart, ModuleSupport.For(catalogue)));

    /// <summary>
    /// Plan 2184: the same factor from the saved module nodes alone (a flight read with no catalogue keeps its part's nodes as <c>KeptModules</c> only,
    /// and the resumed flight must burn at the rescaled thrust the launch did).
    /// </summary>
    public static double EngineThrustFactorOf(PartDefinition? definition, IReadOnlyList<ConfigNode>? nodes)
    {
        if (ExternalModules.Provider is null || definition is null || !DemoEngineModule.TryParseStockEngine(definition, out var spec) || spec is null
            || spec.MaxThrustKiloNewtons <= 0)
            return 1.0;
        return ExternalModules.PartScale(definition, nodes) is { EngineMaxThrustKn: > 0 } scale
            ? scale.EngineMaxThrustKn!.Value / spec.MaxThrustKiloNewtons
            : 1.0;
    }

    /// <summary>
    /// Plan 2168: the factor a DLL module's rescale (TweakScale) drew the part at against its stock size: the same <see cref="ExternalPartScale.ScaleRatio"/> the editor
    /// scales the part's model by (<c>EditorScene.SizeRatioOf</c>). 1 for a part no module resized, one with no saved module state, or without a provider.
    /// </summary>
    public static double ModelScale(CraftPart craftPart, PartDefinition? definition, IReadOnlyDictionary<string, PartDefinition> catalogue)
    {
        if (ExternalModules.Provider is null || definition is null)
            return 1.0;
        var kept = ModuleSupport.For(catalogue).KeptNodesOf(craftPart.ChildNodes);
        if (kept is not { Count: > 0 })
            return 1.0;
        return ExternalModules.PartScale(definition, kept) is { } scale && scale.ScaleRatio > 0 ? scale.ScaleRatio : 1.0;
    }

    /// <summary>
    /// Plan 2168: <paramref name="parts"/> of a saved flight (read with no catalogue, so no part has its size yet) with each rescaled part's <see cref="CraftAssemblyPart.ModelScale"/>
    /// and its extent key set from its saved module state, as <see cref="CraftAssembly.Build"/> does for a craft launched from the editor. The same list when no part is resized.
    /// </summary>
    public static IReadOnlyList<CraftAssemblyPart> WithModelScales(IReadOnlyList<CraftAssemblyPart> parts, Periapsis.Data.Parts.PartCatalogue catalogue)
    {
        if (ExternalModules.Provider is null)
            return parts;
        List<CraftAssemblyPart>? changed = null;
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (p.KeptModules is not { Count: > 0 } kept || !catalogue.TryGet(p.PartName, out var def) || def is null
                || ExternalModules.PartScale(def, kept) is not { } scale)
                continue;
            // Plan 2184: the engine's thrust factor comes from the same saved nodes (a rescaled engine with no size change still needs it).
            var ratio = scale.ScaleRatio > 0 ? scale.ScaleRatio : 1.0;
            var thrust = EngineThrustFactorOf(def, kept);
            if (System.Math.Abs(ratio - 1.0) < 1e-9 && System.Math.Abs(thrust - 1.0) < 1e-9)
                continue;
            changed ??= new List<CraftAssemblyPart>(parts);
            changed[i] = p with
            {
                ModelScale = ratio,
                B9Key = Periapsis.Data.Parts.PartExtentKey.WithSize(def.B9ExtentKey, ratio),
                EngineThrustFactor = thrust,
                // Plan 2184: the attach-node extent below the origin is the stock part's, at its size (a save read without a catalogue leaves it unset).
                AftExtentBelowOrigin = CraftAssembly.AftExtentBelowOrigin(def.WithVariant(p.Variant)) is { } aft ? aft * ratio : p.AftExtentBelowOrigin,
            };
        }
        return changed ?? parts;
    }

    /// <summary>
    /// The saved state a module sizes a craft part from: its kept MODULE nodes with its RESOURCE and ATTACHNODE nodes (plan 1775), or null when the part saved none
    /// (a default tank: the module gives its default size).
    /// </summary>
    public static IReadOnlyList<ConfigNode>? NodesOf(CraftPart craftPart, ModuleSupport modules)
    {
        var kept = modules.KeptNodesOf(craftPart.ChildNodes) ?? Array.Empty<ConfigNode>();
        var nodes = kept.Concat(craftPart.ChildNodes.Where(n => n.Name is "RESOURCE" or "ATTACHNODE")).ToList();
        return nodes.Count > 0 ? nodes : null;
    }
}
