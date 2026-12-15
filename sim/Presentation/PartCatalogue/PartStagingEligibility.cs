// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Whether a part belongs in the numbered staging list — the mechanism this class exists for —
/// as opposed to action groups, a separate KSP mechanism Periapsis has not implemented yet
/// (docs/plans/018-editor-staging.md). Deployable parts like solar panels, landing legs, and
/// antennas are commonly bound to action groups in practice rather than given a stage; that is a
/// different trigger mechanism, not a variant of staging, and <see cref="HasStageAction"/> does
/// not model it or decide those parts are "stageable" on the strength of it —
/// <see cref="IsActionGroupCandidate"/> tracks them separately, for display only, and only for a
/// part that actually deploys — a fixed/static variant sharing the same module name (a static
/// solar panel, a fixed landing gear) is deliberately excluded; see that method's own module sets
/// for how each case is told apart. What follows in <see cref="HasStageAction"/> is only the set
/// that belongs in the numbered stage list proper: engines, decouplers/clamps, parachutes,
/// fairings — the parts a craft cannot fly without staging correctly.
///
/// docs/01-config-container-format.md §12.6.2.7's <c>sqor</c> census fitted this exact module set
/// with zero counter-examples — always staged in the observed corpus, because for these modules
/// there is no other way to trigger them. A <c>PART</c>'s own config has no explicit "is this
/// stageable" flag, so module type is the only signal that actually discriminates cleanly.
///
/// Zero Unity types — pure data mapping over <see cref="PartDefinition"/>, so it is
/// unit-testable headlessly (ADR-002: <c>sim/</c> has no <c>UnityEngine</c>) and reusable by
/// plan 018b's <c>.craft</c> writer for deriving <c>sqor</c> on write, not just by the editor UI.
/// </summary>
public static class PartStagingEligibility
{
    /// <summary>
    /// Module names the §12.6.2.7 census fitted with zero counter-examples:
    /// <c>ModuleEngines</c>/<c>ModuleEnginesFX</c>/<c>MultiModeEngine</c> (471/447/19
    /// occurrences), <c>ModuleDecouple</c>/<c>ModuleAnchoredDecoupler</c> (252 vs 6 / 215 vs 0),
    /// <c>LaunchClamp</c> (192 vs 0), <c>ModuleParachute</c> (152 vs 1),
    /// <c>ModuleProceduralFairing</c>/<c>ModuleServiceModule</c> (29 vs 0 / 6 vs 0). <b>[C]</b>
    /// </summary>
    private static readonly HashSet<string> StageActionModuleNames = new(StringComparer.Ordinal)
    {
        "ModuleEngines",
        "ModuleEnginesFX",
        "MultiModeEngine",
        "ModuleDecouple",
        "ModuleAnchoredDecoupler",
        "LaunchClamp",
        "ModuleParachute",
        "ModuleProceduralFairing",
        "ModuleServiceModule",
    };

    /// <summary>
    /// Modules for parts that physically deploy/retract and whose deployed state has real flight
    /// consequences — solar panels (power), antennas (comms range) — commonly bound to an action
    /// group in practice rather than given a stage. <b>[C]</b>, verified directly against the
    /// reference install's stock <c>GameData</c> (not just corpus census inference, unlike the
    /// earlier draft of this set): <c>ModuleDeployableSolarPanel</c> and
    /// <c>ModuleDeployableAntenna</c> both carry an <c>animationName</c> key on every part that
    /// actually deploys, and are missing it on parts that don't — see
    /// <see cref="AnimationNameKey"/>'s doc comment for the evidence behind why presence of the
    /// module name alone is not enough. Landing legs are a separate case; see
    /// <see cref="UnconditionalDeployModuleNames"/>.
    /// </summary>
    private static readonly HashSet<string> AnimatedDeployModuleNames = new(StringComparer.Ordinal)
    {
        "ModuleDeployableSolarPanel",
        "ModuleDeployableAntenna",
    };

    /// <summary>
    /// Modules from <see cref="AnimatedDeployModuleNames"/> that a static/fixed variant of the
    /// same part type can also carry, with no <c>animationName</c> key, because there is nothing
    /// to animate. Confirmed directly in the reference install: the OX-STAT solar panel
    /// (<c>radialFlatSolarPanel.cfg</c>) carries <c>ModuleDeployableSolarPanel</c> and its own
    /// description says "no sun-tracking or deployment mechanics" — its <c>MODULE</c> block has
    /// no <c>animationName</c>, unlike every genuinely deployable panel checked (Gigantor,
    /// 1x6SolarPanels, …). A whole-install scan of stock <c>GameData</c> found 11
    /// <c>ModuleDeployableSolarPanel</c> parts total, 2 without <c>animationName</c> (the OX-STAT
    /// family); all 6 <c>ModuleDeployableAntenna</c> parts had one, so antennas may never actually
    /// hit this exclusion in stock data, but the check is applied uniformly since it is free and
    /// the shape of the risk (a fixed variant reusing the deployable module) is the same for both.
    /// </summary>
    private const string AnimationNameKey = "animationName";

    /// <summary>
    /// The reference install's landing legs are not <c>ModuleLandingLeg</c> (that module does not
    /// exist in this corpus — an earlier, unverified guess) but a composite of
    /// <c>ModuleWheelBase</c>/<c>ModuleWheelSuspension</c>/etc.; the part of that composite that
    /// exists only on a leg which actually retracts is <c>ModuleWheelDeployment</c>. Confirmed
    /// directly: present on <c>landingLegLT-1/2/5</c>, absent from both static gear variants
    /// checked (<c>GearFixed</c>, no deployment at all; <c>GearFree</c>, steerable but not
    /// deployable). <b>[C]</b>. Unlike <see cref="AnimatedDeployModuleNames"/>, presence of this
    /// module name alone is the whole signal — there is no shared "sometimes has no animation"
    /// module to gate further.
    /// </summary>
    private static readonly HashSet<string> UnconditionalDeployModuleNames = new(StringComparer.Ordinal)
    {
        "ModuleWheelDeployment",
    };

    /// <summary>
    /// The engine subset of <see cref="StageActionModuleNames"/> — used by
    /// <see cref="IsEngine"/> to pair an engine with a directly node-connected decoupler/clamp
    /// (docs/plans/018-editor-staging.md: they separate and ignite at the same moment, so the
    /// editor's auto-stager puts them in one stage rather than two).
    /// </summary>
    private static readonly HashSet<string> EngineModuleNames = new(StringComparer.Ordinal)
    {
        "ModuleEngines",
        "ModuleEnginesFX",
        "MultiModeEngine",
    };

    /// <summary>The decoupler/clamp subset of <see cref="StageActionModuleNames"/> — see <see cref="IsEngine"/>.</summary>
    private static readonly HashSet<string> DecouplerModuleNames = new(StringComparer.Ordinal)
    {
        "ModuleDecouple",
        "ModuleAnchoredDecoupler",
        "LaunchClamp",
    };

    /// <summary>
    /// The parachute subset of <see cref="StageActionModuleNames"/> — used by the editor's
    /// auto-stager to give parachutes their own dedicated stage at the very bottom of the raw
    /// sequence (fires last) rather than whatever stage an engine/decoupler is currently claiming
    /// (docs/plans/018-editor-staging.md: chutes deploy at the end of the flight, not alongside
    /// liftoff/separation events).
    /// </summary>
    private static readonly HashSet<string> ParachuteModuleNames = new(StringComparer.Ordinal)
    {
        "ModuleParachute",
    };

    /// <summary>
    /// Plan 468: what a part's <c>MODULE</c> names say, read once per definition (the stage rows, the stage press and the drag occlusion asked for it of every part of a 600-part craft, each
    /// time scanning the part's config nodes).
    /// </summary>
    private sealed class ModuleFlags
    {
        public bool Engine, Decoupler, StagedDecoupler, Parachute, StageAction, Compound;
    }

    /// <summary>
    /// Plan 490: a module that says <c>stagingEnabled = False</c> is not in the numbered stage list unless the player stages it (the heat shields' <c>ModuleDecouple</c> reads "HS Jettison
    /// Not Staged": a capsule's shield is let go from its part menu, and the 10 m inflatable one inflates first). Read from the install's own config, never from a part's name.
    /// </summary>
    private static bool StagingDisabledByModule(ConfigNode module)
    {
        var values = module.GetValues("stagingEnabled");
        return values.Count > 0 && string.Equals(values[0].Trim(), "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Plan 2361 (F): the flags of one definition, kept with the provider generation they were read under: a provider set after the flags were read
    /// (the flags of a DLL engine need its state) makes them stale, so they are read again.
    /// </summary>
    private sealed class FlagsEntry
    {
        public FlagsEntry(int generation, ModuleFlags flags)
        {
            Generation = generation;
            Flags = flags;
        }

        public int Generation { get; }
        public ModuleFlags Flags { get; }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, FlagsEntry> FlagsByDefinition = new();

    private static ModuleFlags FlagsOf(PartDefinition part)
    {
        Guard.ThrowIfNull(part);
        var generation = Periapsis.Sim.World.ExternalModules.ProviderGeneration;
        if (FlagsByDefinition.TryGetValue(part, out var kept) && kept.Generation == generation)
            return kept.Flags;
        var flags = ReadFlags(part);
        FlagsByDefinition.AddOrUpdate(part, new FlagsEntry(generation, flags));
        return flags;
    }

    private static ModuleFlags ReadFlags(PartDefinition p)
    {
        var flags = new ModuleFlags();
        // Plan 2363 (B): a definition a provider may supply an engine for takes its engine family's answer from the definition reader (the answer the
        // flight and the editor read), not from the module's name alone: a name and a reader can disagree. Stock names still decide alone.
        var candidate = Periapsis.Sim.Craft.EngineModuleNames.HasSuppliedEngineCandidate(p);
        var suppliedEngine = candidate && Periapsis.Sim.Craft.DemoEngineModule.TryParseDefinitionEngine(p, false, out var spec) && spec is not null
            && spec.VacuumIspSeconds > 0;
        foreach (var node in StageActionModules(p))
        {
            // Plan 1522: a mod's module that does a stock module's job counts as that module (ModuleFamilies).
            var name = Periapsis.Data.Parts.Modules.ModuleFamilies.Resolve(GetModuleName(node));
            // Plan 2332 (G): a DLL engine (the engine family, a provider supplies it) is an engine and a stage action like the stock ones.
            var familyModule = name.StartsWith(Periapsis.Sim.Craft.EngineModuleNames.FamilyPrefix, StringComparison.Ordinal);
            var engine = EngineModuleNames.Contains(name) || (candidate && familyModule && suppliedEngine);
            flags.Engine |= engine;
            var staged = !StagingDisabledByModule(node);
            // Plan 1844: a renamed launch clamp (ReStock's) is a clamp by its tower transforms, as the clamp reader says (LaunchClampData.IsClampModuleNode): it
            // releases on its stage like the stock one. Without this the clamp held the craft on the pad after its stage fired.
            var clamp = Periapsis.Data.Parts.LaunchClampData.IsClampModuleNode(node);
            flags.Decoupler |= clamp || DecouplerModuleNames.Contains(name);
            flags.StagedDecoupler |= staged && (clamp || DecouplerModuleNames.Contains(name));
            flags.Parachute |= ParachuteModuleNames.Contains(name);
            flags.StageAction |= staged && (clamp || engine || StageActionModuleNames.Contains(name));
            flags.Compound |= Periapsis.Data.Parts.LinkedMeshData.IsLinkedMeshNode(node);
        }
        return flags;
    }

    /// <summary>True if <paramref name="part"/> carries an engine module (see <see cref="EngineModuleNames"/>).</summary>
    public static bool IsEngine(PartDefinition part) => FlagsOf(part).Engine;

    /// <summary>True if <paramref name="part"/> carries a decoupler/clamp module (see <see cref="DecouplerModuleNames"/>).</summary>
    public static bool IsDecouplerOrClamp(PartDefinition part) => FlagsOf(part).Decoupler;

    /// <summary>Plan 490: a decoupler or clamp that is in the stage list by default (not one that says <c>stagingEnabled = False</c>, a heat shield): the one the auto-stager pairs with an engine.</summary>
    public static bool IsStagedDecouplerOrClamp(PartDefinition part) => FlagsOf(part).StagedDecoupler;

    /// <summary>True if <paramref name="part"/> carries a parachute module (see <see cref="ParachuteModuleNames"/>).</summary>
    public static bool IsParachute(PartDefinition part) => FlagsOf(part).Parachute;

    /// <summary>
    /// True if <paramref name="part"/> is a compound part (plan 114): a strut or fuel line, whose
    /// <c>CModuleLinkedMesh</c> stretches its mesh between two arbitrary attach points. Its drag-cube box
    /// does not say where the part is, so it takes no part in vessel-vessel collision.
    /// </summary>
    public static bool IsCompoundPart(PartDefinition part) => FlagsOf(part).Compound;

    /// <summary>
    /// True if <paramref name="part"/> carries at least one <c>MODULE</c> node whose <c>name</c>
    /// is in <see cref="StageActionModuleNames"/>. Scans <see cref="PartDefinition.SourceNode"/>
    /// directly (the same generic-tree-access pattern <c>CraftPart</c> uses) rather than adding a
    /// typed module list to <see cref="PartDefinition"/> — this is the only consumer today.
    /// </summary>
    public static bool HasStageAction(PartDefinition part) => FlagsOf(part).StageAction;

    /// <summary>
    /// True if <paramref name="part"/> carries a module that actually deploys — a candidate for a
    /// future action-group feature, not for the numbered staging list. A module in
    /// <see cref="AnimatedDeployModuleNames"/> only counts when its own <c>MODULE</c> block also
    /// has an <c>animationName</c> key (see that set's doc comment for why); a module in
    /// <see cref="UnconditionalDeployModuleNames"/> counts on presence alone.
    /// </summary>
    public static bool IsActionGroupCandidate(PartDefinition part)
    {
        // Plan 1534: a part whose module lets go of named objects (a reactor's aeroshell panels) is offered dimmed, so the player can stage the jettison.
        if (Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.ObjectJettisonOf(part) is not null)
            return true;
        foreach (var node in StageActionModules(part))
        {
            var name = Periapsis.Data.Parts.Modules.ModuleFamilies.Resolve(GetModuleName(node));
            if (UnconditionalDeployModuleNames.Contains(name))
                return true;
            if (AnimatedDeployModuleNames.Contains(name) && node.GetValues(AnimationNameKey).Count > 0)
                return true;
            // Plan 490: a decoupler that is not staged by default (a heat shield's "HS Jettison Not Staged") is offered dimmed, so the player can still stage it.
            if ((DecouplerModuleNames.Contains(name) || Periapsis.Data.Parts.LaunchClampData.IsClampModuleNode(node)) && StagingDisabledByModule(node))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True if <paramref name="part"/> is a solar panel that actually deploys (plan 1436): a <c>ModuleDeployableSolarPanel</c> block with an <c>animationName</c> key.
    /// The original game gives such a part no stage of its own; Periapsis lets the player put it in one (owner design choice), and staging then deploys it.
    /// </summary>
    public static bool IsDeployableSolarPanel(PartDefinition part)
    {
        foreach (var node in StageActionModules(part))
        {
            if (string.Equals(GetModuleName(node), "ModuleDeployableSolarPanel", StringComparison.Ordinal)
                && node.GetValues(AnimationNameKey).Count > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// True if <paramref name="part"/> is an antenna that actually deploys (plan 072c): a
    /// <c>ModuleDeployableAntenna</c> block with an <c>animationName</c> key, the same test
    /// <see cref="IsActionGroupCandidate"/> applies.
    /// </summary>
    public static bool IsDeployableAntenna(PartDefinition part)
    {
        foreach (var node in StageActionModules(part))
        {
            // Plan 1445, 1533: a dish reflector of a mod deploys through the same animation and actions (its definition says it deploys like an antenna).
            if (GetModuleName(node) is { } moduleName
                && string.Equals(Periapsis.Sim.Craft.CraftDeployStates.DeployKindOf(moduleName), "ModuleDeployableAntenna", StringComparison.Ordinal)
                && node.GetValues(AnimationNameKey).Count > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// True if <paramref name="part"/> is a radiator that actually deploys (plan 074): a
    /// <c>ModuleDeployableRadiator</c> block with an <c>animationName</c> key (docs/21 §2.1, 3 parts).
    /// </summary>
    public static bool IsDeployableRadiator(PartDefinition part)
    {
        foreach (var node in StageActionModules(part))
        {
            if (string.Equals(GetModuleName(node), "ModuleDeployableRadiator", StringComparison.Ordinal)
                && node.GetValues(AnimationNameKey).Count > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The button text a decoupler module names for itself (plan 493): <c>ModuleDecouple.menuName</c>, resolved through the install's
    /// localization dictionary (the five heat shields say "Jettison Heat Shield"). Null when the part names none.
    /// </summary>
    public static string? DecoupleMenuName(PartDefinition part)
    {
        foreach (var node in StageActionModules(part))
        {
            if (!string.Equals(GetModuleName(node), "ModuleDecouple", StringComparison.Ordinal))
                continue;
            var named = node.GetValues("menuName");
            if (named.Count > 0 && Periapsis.Data.Localization.LocalizationDictionary.GuiText(named[0]) is { Length: > 0 } text)
                return text;
        }

        return null;
    }

    private static IEnumerable<ConfigNode> StageActionModules(PartDefinition part)
    {
        Guard.ThrowIfNull(part);

        foreach (var node in part.SourceNode.Nodes)
        {
            if (string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                yield return node;
        }
    }

    private static string GetModuleName(ConfigNode moduleNode)
    {
        var names = moduleNode.GetValues("name");
        return names.Count > 0 ? names[0] : string.Empty;
    }
}
