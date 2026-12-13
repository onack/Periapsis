// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Launch deploy states read from a craft file (plan 074 follow-up). A craft saves each wheel's
/// deployment in its <c>ModuleWheelDeployment</c> block: <c>stateString = Deployed | Retracted</c>
/// and <c>position = 1 | 0</c>. Over the stock ships, 39 of 129 such blocks are saved retracted, so
/// 072c's blanket "legs and gear start extended" launched a craft built with its gear up with the
/// gear down.
/// Also reads deploy state for solar panels, antennas and radiators (plan 075 Block C).
/// </summary>
public static class CraftDeployStates
{
    /// <summary>The module whose state a craft saves for legs and gear.</summary>
    public const string WheelDeploymentModule = "ModuleWheelDeployment";

    /// <summary>Deployable module names that use <c>deployState = EXTENDED | RETRACTED</c>.</summary>
    private static readonly string[] DeployablePanelModules =
    {
        "ModuleDeployableSolarPanel",
        "ModuleDeployableAntenna",
        "ModuleDeployableRadiator",
    };

    /// <summary>
    /// Plan 1533: the stock deployable module <paramref name="moduleName"/> is or deploys like (plan 1445: a dish reflector of a mod deploys like an antenna, asked of its registered definition),
    /// or null when it is no deployable panel, antenna or radiator.
    /// </summary>
    public static string? DeployKindOf(string moduleName)
    {
        if (Array.IndexOf(DeployablePanelModules, moduleName) >= 0)
            return moduleName;
        return Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.DeploysLike(moduleName) is { } like && Array.IndexOf(DeployablePanelModules, like) >= 0 ? like : null;
    }

    /// <summary>True for a wheel part that deploys: a landing leg or retractable gear.</summary>
    public static bool IsDeployableWheel(WheelSpec spec) => spec.Kind == WheelKind.Leg || spec.Deployable;

    /// <summary>
    /// State a leg or gear part starts in when nothing saved one (owner's decision, 2026-10-06):
    /// landing legs retracted, wheeled landing gear extended.
    /// </summary>
    public static DeployState LaunchDefault(WheelSpec spec) =>
        spec.Kind == WheelKind.Leg
            ? new DeployState(DeployPhase.Retracted, 0.0)
            : new DeployState(DeployPhase.Extended, 1.0);

    /// <summary>
    /// Launch deploy states for a craft: the saved state where the craft has one
    /// (<see cref="ReadAllDeployStates"/>), otherwise defaults for every deployable part
    /// (legs retracted, gear extended, panels/antennas/radiators retracted).
    /// </summary>
    public static IReadOnlyDictionary<string, DeployState> ForLaunch(
        CraftDocument craft,
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, PartDefinition> catalogue,
        IReadOnlyDictionary<string, PartDragCubes>? dragCubes = null)
    {
        var result = new Dictionary<string, DeployState>(ReadAllDeployStates(craft), StringComparer.Ordinal);

        // Generic open/close animations (plan 193): the craft's saved animTime, else closed (the part state default).
        // Needs the part's cubes to tell a toggleable part from a fixed one, so it is skipped without them.
        foreach (var craftPart in craft.Parts)
        {
            if (result.ContainsKey(craftPart.PartValue))
                continue;
            var name = craftPart.GetPartName();
            if (!catalogue.TryGetValue(name, out var animDef) || !AnimateGenericDeploy.HasModule(animDef))
                continue;
            // Plan 529: a one-shot part (the inflatable shield; its model is stored inflated) with no saved animTime launches at its closed end, as the original.
            var animTime = AnimateGenericDeploy.ReadAnimTime(craftPart)
                ?? (AnimateGenericDeploy.IsOneShot(animDef) ? AnimateGenericDeploy.ClosedPositionOf(animDef) : (double?)null);
            if (animTime is not double time)
                continue;
            PartDragCubes? cubes = null;
            dragCubes?.TryGetValue(name, out cubes);
            result[craftPart.PartValue] = AnimateGenericDeploy.StateForAnimTime(
                time, AnimateGenericDeploy.IsToggleable(animDef, cubes) || AnimateGenericDeploy.IsArmable(animDef));
        }

        // Telescopic ladders (plan 214): the saved StateName (Extended / Retracted); a ladder with none starts retracted.
        foreach (var craftPart in craft.Parts)
        {
            if (result.ContainsKey(craftPart.PartValue)
                || !catalogue.TryGetValue(craftPart.GetPartName(), out var ladderDef)
                || !LadderData.IsRetractable(ladderDef))
                continue;
            result[craftPart.PartValue] = ReadLadderState(craftPart) ?? new DeployState(DeployPhase.Retracted, 0.0);
        }

        // Surface drills (plan 208): a saved ModuleAnimationGroup isDeployed = True launches the drill deployed.
        foreach (var craftPart in craft.Parts)
        {
            if (result.ContainsKey(craftPart.PartValue)
                || !catalogue.TryGetValue(craftPart.GetPartName(), out var drillDef)
                || Periapsis.Data.Parts.AnimationGroupData.ReadPart(drillDef) is not { IsDrillDeploy: true })
                continue;
            foreach (var node in craftPart.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0 || names[0].Trim() != Periapsis.Data.Parts.AnimationGroupData.ModuleName)
                    continue;
                if (IsTrue(node, "isDeployed"))
                    result[craftPart.PartValue] = new DeployState(DeployPhase.Extended, 1.0);
                break;
            }
        }

        foreach (var p in parts)
        {
            if (result.ContainsKey(p.PartInstanceId) || p.PartName is null
                || !catalogue.TryGetValue(p.PartName, out var def))
                continue;

            // Wheel/leg deploy defaults
            if (WheelPartData.TryParseWheel(def, out var spec) && IsDeployableWheel(spec))
            {
                result[p.PartInstanceId] = LaunchDefault(spec);
                continue;
            }

            // Surface drills (plan 208): the animation group deploys; the craft's isDeployed wins, else stowed.
            if (Periapsis.Data.Parts.AnimationGroupData.ReadPart(def) is { IsDrillDeploy: true })
            {
                result[p.PartInstanceId] = new DeployState(DeployPhase.Retracted, 0.0);
                continue;
            }

            // Panel/antenna/radiator deploy defaults (retracted)
            if (DeployableModuleName(def) is not null)
            {
                result[p.PartInstanceId] = new DeployState(DeployPhase.Retracted, 0.0);
            }
        }
        return result;
    }

    /// <summary>The key a craft file saves a telescopic ladder's state under (<c>Extended</c> or <c>Retracted</c>, 23 of 23 stock blocks).</summary>
    public const string LadderStateKey = "StateName";

    /// <summary>
    /// The saved state of a craft part's <c>RetractableLadder</c> block (plan 214), or null when it has none or says
    /// something else.
    /// </summary>
    public static DeployState? ReadLadderState(CraftPart part)
    {
        foreach (var node in part.ChildNodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = node.GetValues("name");
            if (names.Count == 0 || !string.Equals(names[0].Trim(), LadderData.RetractableModuleName, StringComparison.Ordinal))
                continue;
            var state = node.GetValues(LadderStateKey);
            if (state.Count == 0)
                return null;
            var s = state[0].Trim();
            if (string.Equals(s, "Extended", StringComparison.OrdinalIgnoreCase))
                return new DeployState(DeployPhase.Extended, 1.0);
            if (string.Equals(s, "Retracted", StringComparison.OrdinalIgnoreCase))
                return new DeployState(DeployPhase.Retracted, 0.0);
            return null;
        }
        return null;
    }

    /// <summary>
    /// The deployable panel/antenna/radiator MODULE name a part carries, or null. Only a block
    /// with an <c>animationName</c> key counts: a static variant of the same module (e.g. a fixed
    /// solar panel) has nothing to deploy (same rule as
    /// <c>PartStagingEligibility.IsActionGroupCandidate</c>). Shared by launch, the craft writer
    /// and the editor part window so all three agree on which parts deploy (plan 075).
    /// </summary>
    public static string? DeployableModuleName(PartDefinition def)
    {
        foreach (var node in def.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = node.GetValues("name");
            if (names.Count == 0)
                continue;
            var moduleName = names[0].Trim();
            if (DeployKindOf(moduleName) is not null && node.GetValues("animationName").Count > 0)
                return moduleName;
        }
        return null;
    }

    /// <summary>
    /// Per part instance id, the saved wheel deployment state. Parts without a
    /// <c>ModuleWheelDeployment</c> block, or with no readable state, are absent (the session's
    /// launch default then applies). A non-empty <c>stateString</c> wins; otherwise
    /// <c>position</c> ≥ 0.5 reads as deployed. [P]: on the stock ships both agree wherever both
    /// are set, and <c>stateString</c> is empty on 34 blocks, all with <c>position = 1</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, DeployState> Read(CraftDocument craft)
    {
        var result = new Dictionary<string, DeployState>(StringComparer.Ordinal);
        foreach (var part in craft.Parts)
        {
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0 || !string.Equals(names[0].Trim(), WheelDeploymentModule, StringComparison.Ordinal))
                    continue;

                bool? deployed = null;
                var state = node.GetValues("stateString");
                if (state.Count > 0)
                {
                    var s = state[0].Trim();
                    if (string.Equals(s, "Deployed", StringComparison.OrdinalIgnoreCase))
                        deployed = true;
                    else if (string.Equals(s, "Retracted", StringComparison.OrdinalIgnoreCase))
                        deployed = false;
                }
                if (deployed is null)
                {
                    var pos = node.GetValues("position");
                    if (pos.Count > 0 && double.TryParse(pos[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
                        deployed = p >= 0.5;
                }

                if (deployed is bool d)
                    result[part.PartValue] = d
                        ? new DeployState(DeployPhase.Extended, 1.0)
                        : new DeployState(DeployPhase.Retracted, 0.0);
                break;
            }
        }
        return result;
    }

    /// <summary>
    /// Read deploy states for ALL deployable module types: wheels (<see cref="Read"/>) plus
    /// solar panels, antennas and radiators (plan 075 Block C). Keyed by part instance id
    /// (PartValue from the craft document).
    /// </summary>
    public static IReadOnlyDictionary<string, DeployState> ReadAllDeployStates(CraftDocument craft)
    {
        var result = new Dictionary<string, DeployState>(Read(craft), StringComparer.Ordinal);

        foreach (var part in craft.Parts)
        {
            if (result.ContainsKey(part.PartValue))
                continue; // wheel deploy already captured this part

            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0)
                    continue;
                var moduleName = names[0].Trim();

                if (DeployKindOf(moduleName) is null)
                    continue;

                var stateValues = node.GetValues("deployState");
                if (stateValues.Count == 0)
                    continue;

                var stateStr = stateValues[0].Trim();
                if (string.Equals(stateStr, "EXTENDED", StringComparison.OrdinalIgnoreCase))
                {
                    result[part.PartValue] = new DeployState(DeployPhase.Extended, 1.0);
                }
                else if (string.Equals(stateStr, "RETRACTED", StringComparison.OrdinalIgnoreCase))
                {
                    result[part.PartValue] = new DeployState(DeployPhase.Retracted, 0.0);
                }
                break; // first matching module per part wins
            }
        }

        return result;
    }

    /// <summary>
    /// Read per-engine thrust limits from a craft document (plan 075 Block C). Iterates PART
    /// nodes, finds <c>ModuleEngines</c>/<c>ModuleEnginesFX</c> MODULE blocks, reads
    /// <c>thrustPercentage</c>, and returns a dictionary keyed by part instance id (PartValue)
    /// with values as fractions (0–1). Parts at 100% are omitted (the default).
    /// </summary>
    public static IReadOnlyDictionary<string, double> ReadThrustLimits(CraftDocument craft)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var part in craft.Parts)
        {
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0)
                    continue;
                var moduleName = names[0].Trim();

                if (!EngineModuleNames.IsEngine(moduleName)) // plan 2332 (F2): and a supplied engine-family module
                    continue;

                var pctValues = node.GetValues("thrustPercentage");
                if (pctValues.Count == 0
                    || !double.TryParse(pctValues[0].Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var pct))
                    continue;

                // Only store non-default limits (not 100%)
                if (System.Math.Abs(pct - 100.0) > 1e-9)
                {
                    result[part.PartValue] = System.Math.Clamp(pct / 100.0, 0.0, 1.0);
                }
                break; // first engine module per part wins
            }
        }

        return result;
    }

    /// <summary>
    /// Read each wheel's saved steering fields (plan 228): <c>steeringEnabled</c>, <c>steeringInvert</c> and
    /// <c>autoSteeringAdjust</c> of its <c>ModuleWheelSteering</c> node, keyed by part instance id. Sparse: Enabled holds
    /// every wheel that states the key, True or False (a wheel without it takes the position default), Invert only wheels saved <c>True</c> (default False), AutoAdjust
    /// every wheel that states the key (its default is the part config's). Unreadable values are ignored.
    /// </summary>
    public static (IReadOnlyDictionary<string, bool> Enabled, IReadOnlyDictionary<string, bool> Invert, IReadOnlyDictionary<string, bool> AutoAdjust)
        ReadWheelSteering(CraftDocument craft)
    {
        var enabled = new Dictionary<string, bool>(StringComparer.Ordinal);
        var invert = new Dictionary<string, bool>(StringComparer.Ordinal);
        var auto = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var part in craft.Parts)
        {
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0 || !string.Equals(names[0].Trim(), WheelSteering.ModuleName, StringComparison.Ordinal))
                    continue;
                // Plan 808: both values are kept as stated (a saved True is an explicit choice: a rear wheel the player enabled stays enabled); a missing key leaves the position default.
                if (TryReadBool(node, WheelSteering.EnabledKey) is { } stated)
                    enabled[part.PartValue] = stated;
                if (TryReadBool(node, WheelSteering.InvertKey) is true)
                    invert[part.PartValue] = true;
                if (TryReadBool(node, WheelSteering.AutoAdjustKey) is { } a)
                    auto[part.PartValue] = a;
            }
        }
        return (enabled, invert, auto);
    }

    /// <summary>A module key read as a bool; null when absent or not <c>True</c>/<c>False</c>.</summary>
    internal static bool? TryReadBool(Periapsis.Data.Config.ConfigNode node, string key)
    {
        var v = node.GetValues(key);
        if (v.Count == 0)
            return null;
        var t = v[0].Trim();
        return string.Equals(t, "true", StringComparison.OrdinalIgnoreCase) ? true
            : string.Equals(t, "false", StringComparison.OrdinalIgnoreCase) ? false : null;
    }

    /// <summary>
    /// Read the saved <c>MultiModeEngine</c> state of each part (plan 092): <paramref name="modes"/> holds only the
    /// parts with <c>runningPrimary = False</c> (value true = running the secondary mode, sparse like thrust limits),
    /// <paramref name="autoSwitch"/> every explicit <c>autoSwitch</c> value. Keys are <c>[C]</c> (19 of 19 saved
    /// modules carry both); keyed by part instance id (PartValue).
    /// </summary>
    public static void ReadEngineModes(
        CraftDocument craft,
        out IReadOnlyDictionary<string, bool> modes,
        out IReadOnlyDictionary<string, bool> autoSwitch)
    {
        var m = new Dictionary<string, bool>(StringComparer.Ordinal);
        var a = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var part in craft.Parts)
        {
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0 || names[0].Trim() != "MultiModeEngine")
                    continue;

                var rp = node.GetValues("runningPrimary");
                if (rp.Count > 0 && string.Equals(rp[0].Trim(), "false", StringComparison.OrdinalIgnoreCase))
                    m[part.PartValue] = true;
                var au = node.GetValues("autoSwitch");
                if (au.Count > 0)
                    a[part.PartValue] = string.Equals(au[0].Trim(), "true", StringComparison.OrdinalIgnoreCase);
                break;
            }
        }
        modes = m;
        autoSwitch = a;
    }

    /// <summary>
    /// Read which resource converters (fuel cells) a craft saved running (plan 195): the parts whose
    /// <c>ModuleResourceConverter</c> block says <c>IsActivated = True</c>, by part instance id (PartValue), sparse like
    /// thrust limits. Stock craft save every one off (6 of 6 blocks in 3 craft, M1 census) [C].
    /// </summary>
    public static IReadOnlyDictionary<string, bool> ReadConverterStates(CraftDocument craft)
    {
        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var part in craft.Parts)
        {
            // Plan 208: a part can carry several converter modules (the ore processors have four); each is keyed by its
            // position among them (ConverterKey), module 0 by the bare part id as before. Harvester blocks key as drills.
            var converterIndex = 0;
            var harvesterIndex = 0;
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0)
                    continue;
                var moduleName = names[0].Trim();
                var isConverter = moduleName == ConverterModuleName;
                if (!isConverter && moduleName != Periapsis.Data.Parts.ResourceHarvesterData.ModuleName)
                    continue;
                var key = isConverter
                    ? Periapsis.Sim.Resources.ConverterKey.Converter(part.PartValue, converterIndex++)
                    : Periapsis.Sim.Resources.ConverterKey.Harvester(part.PartValue, harvesterIndex++);
                var active = node.GetValues("IsActivated");
                if (active.Count > 0 && string.Equals(active[0].Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    result[key] = true;
            }
        }
        return result;
    }

    /// <summary>
    /// The variant each variant part of a craft is built in (plan 209, docs/26): the craft's saved
    /// <c>selectedVariant</c> when it names a variant of the part, else the part's <c>baseVariant</c>, else its first
    /// variant. Keyed by part instance id (PartValue); parts with no <c>ModulePartVariants</c> are absent.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadSelectedVariants(
        CraftDocument craft, IReadOnlyDictionary<string, PartDefinition> catalogue)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var craftPart in craft.Parts)
        {
            if (!catalogue.TryGetValue(craftPart.GetPartName(), out var def)
                || PartVariantsData.ReadPart(def) is not { } variants)
                continue;
            result[craftPart.PartValue] = variants.Active(PartVariantsData.SavedSelection(craftPart)).Name;
        }
        return result;
    }

    /// <summary>The module whose <c>IsActivated</c> a craft saves for a fuel cell (plan 195).</summary>
    public const string ConverterModuleName = "ModuleResourceConverter";

    /// <summary>Whether a module block's key reads <c>True</c> (plan 197).</summary>
    internal static bool IsTrue(Periapsis.Data.Config.ConfigNode node, string key)
    {
        var v = node.GetValues(key);
        return v.Count > 0 && string.Equals(v[0].Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Read which command parts a craft saved hibernating, and which hibernate in warp (plan 197): the
    /// <c>ModuleCommand</c> keys <c>hibernation</c> and <c>hibernateOnWarp</c>, by part instance id, sparse. Stock
    /// craft: hibernation True in 1 of 65 blocks, hibernateOnWarp never (M1 census) [C].
    /// </summary>
    public static (IReadOnlyDictionary<string, bool> Asleep, IReadOnlyDictionary<string, bool> OnWarp) ReadHibernationStates(CraftDocument craft)
    {
        var asleep = new Dictionary<string, bool>(StringComparer.Ordinal);
        var onWarp = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var part in craft.Parts)
        {
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                var names = node.GetValues("name");
                if (names.Count == 0 || names[0].Trim() != "ModuleCommand")
                    continue;
                if (IsTrue(node, "hibernation"))
                    asleep[part.PartValue] = true;
                if (IsTrue(node, "hibernateOnWarp"))
                    onWarp[part.PartValue] = true;
            }
        }
        return (asleep, onWarp);
    }
}
