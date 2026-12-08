// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Inventory;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// The editor's rows of <see cref="PartWindowModel"/> (plan 276): the launch settings of a part in the draft as editable rows. The row set and its order are the model's (deploy toggle,
/// resources as sliders, thrust limit, the wheel's steering toggles, the symmetry note); a click or a slider move is one of the action ids below, run on the draft by
/// <see cref="ApplyEditor"/>, which writes through <see cref="EditorAssemblyDraft.SetLaunchSettings"/> so the whole symmetry set follows. The Unity <c>EditorPartWindow</c> and the Godot
/// editor window both render this.
/// </summary>
public sealed partial class PartWindowModel
{
    /// <summary>The deploy toggle's action: flips what the part launches as (extended or retracted).</summary>
    public const string EditorActionDeploy = "editor.deploy";

    /// <summary>A resource slider's action id is this prefix and the resource's name; the value is the amount in units.</summary>
    public const string EditorActionFillPrefix = "editor.fill:";

    /// <summary>The wheel steering toggle's action id (the same id the Unity harness presses).</summary>
    public const string EditorActionSteering = "ToggleWheelSteering";

    /// <summary>The wheel steering direction toggle's action id.</summary>
    public const string EditorActionSteerDirection = "ToggleWheelSteerDirection";

    /// <summary>The crossfeed toggle of a decoupler or pylon (plan 634, <c>ModuleToggleCrossfeed</c>); the flight menu's action has the same id.</summary>
    public const string EditorActionCrossfeed = "ToggleCrossfeed";

    /// <summary>The flag decal's show and hide toggle (plan 350, the original's <c>flagDisplayed</c>).</summary>
    public const string EditorActionFlagShown = "ToggleFlagDecal";

    /// <summary>The flag decal's mirror toggle (plan 350, the original's <c>isMirrored</c>).</summary>
    public const string EditorActionFlagMirrored = "MirrorFlagDecal";
    /// <summary>Plan 930: the shroud switch (<see cref="PartShroud"/>).</summary>
    public const string EditorActionShroud = "ToggleShroud";

    /// <summary>A fairing base's "Build fairing" button (plan 485): the head puts the editor into fairing build mode for the part; the draft is changed by the build itself, not by this action.</summary>
    public const string EditorActionFairingBuild = "editor.fairingBuild";

    /// <summary>Plan 1250: the "Remove fairing" row of a fairing base's window: deletes the built sections.</summary>
    public const string EditorActionFairingRemove = "editor.fairingRemove";

    /// <summary>Plan 1719: the "Expand fairing" / "Fold fairing" row of a fairing with a shell: the head spreads the shell open in the editor (a view; the draft is not changed).</summary>
    public const string EditorActionFairingExpand = "editor.fairingExpand";

    /// <summary>Plan 751: the "Save as subassembly" row: the head opens its save window for the part (the draft is not changed). Every placed part's window has it; <see cref="BuildEditor"/> does not add it (a part with no setting has no rows), the head's window host does, with <see cref="SaveSubassemblyRow"/>.</summary>
    public const string EditorActionSaveSubassembly = "editor.subassembly.save";

    /// <summary>Plan 751: the row the head adds to the end of every editor part window's actions.</summary>
    public static PartWindowActionRow SaveSubassemblyRow => new(EditorActionSaveSubassembly, Txt.Get("#PERI_l4_pe_save_sub"), true, null);

    /// <summary>A variant selector option's action id is this prefix and the variant's name (plan 380); the base is <see cref="PartVariantsEntry.BaseName"/>.</summary>
    public const string EditorActionVariantPrefix = "editor.variant:";

    /// <summary>The label of a variant in the selector: its <c>displayName</c> through the localisation, else its name.</summary>
    public static string VariantLabel(PartVariant variant, LocalizationDictionary? localization)
    {
        var text = variant.Label;
        if (localization is not null && LocalizationDictionary.IsAutoLocReference(text) && localization.KeyExists(PartNameResolver.DefaultLanguage, text))
        {
            var resolved = localization.Resolve(PartNameResolver.DefaultLanguage, text);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved;
        }
        return text.StartsWith('#') ? variant.Name : text;
    }

    /// <summary>The "mass +0.0100 t, cost +7" line of a variant against the part's own figures, or empty when it changes neither.</summary>
    public static string VariantDeltaText(PartVariant variant)
    {
        var ci = CultureInfo.InvariantCulture;
        var parts = new List<string>();
        if (System.Math.Abs(variant.MassDeltaTonnes) > 1e-12)
            parts.Add(Txt.Get("#PERI_l4_pe_mass", (variant.MassDeltaTonnes > 0 ? "+" : "") + variant.MassDeltaTonnes.ToString("0.#####", ci)));
        if (System.Math.Abs(variant.CostDelta) > 1e-9)
            parts.Add(Txt.Get("#PERI_l4_pe_cost", (variant.CostDelta > 0 ? "+" : "") + variant.CostDelta.ToString("0.##", ci)));
        return string.Join(", ", parts);
    }

    /// <summary>A part switch option's action id is this prefix, the module's id, <see cref="B9ActionSeparator"/> and the subtype's name (plan 678).</summary>
    public const string EditorActionB9Prefix = "editor.b9:";

    /// <summary>Between a module id and a subtype name in a part switch action id (neither holds it).</summary>
    public const char B9ActionSeparator = '\u001f';

    /// <summary>The action id that sets part switch <paramref name="moduleId"/> to the subtype named <paramref name="subtypeName"/>.</summary>
    public static string B9Action(string moduleId, string subtypeName) => EditorActionB9Prefix + moduleId + B9ActionSeparator + subtypeName;

    private static string ResolveText(string raw, LocalizationDictionary? localization)
    {
        if (localization is not null && LocalizationDictionary.IsAutoLocReference(raw) && localization.KeyExists(PartNameResolver.DefaultLanguage, raw)
            && localization.Resolve(PartNameResolver.DefaultLanguage, raw) is { } resolved && !string.IsNullOrWhiteSpace(resolved))
            return resolved;
        return raw;
    }

    /// <summary>The label of a subtype in a switch: its title (else its name) through the language file; a key nothing resolves shows without its marks.</summary>
    public static string B9SubtypeLabel(B9Subtype subtype, LocalizationDictionary? localization)
    {
        var text = ResolveText(subtype.Title ?? subtype.Name, localization);
        return text.StartsWith('#') ? text.TrimStart('#') : text;
    }

    /// <summary>The label of a switch: its <c>switcherDescription</c> through the language file, else "Subtype" (the module's own id says what it is when there are several).</summary>
    public static string B9ModuleLabel(B9SwitchModule module, LocalizationDictionary? localization)
    {
        if (!string.IsNullOrWhiteSpace(module.Description))
        {
            var text = ResolveText(module.Description!, localization);
            return text.StartsWith('#') ? text.TrimStart('#') : text;
        }
        return string.IsNullOrWhiteSpace(module.ModuleId) ? Txt.Get("#PERI_l4_pe_subtype") : module.ModuleId;
    }

    /// <summary>The dim line under a switch: the part's mass and cost as the subtypes leave it and what its tanks hold.</summary>
    public static string B9DetailText(B9Resolved state)
    {
        var ci = CultureInfo.InvariantCulture;
        var parts = new List<string> { Txt.Get("#PERI_l4_pe_mass", state.MassTonnes.ToString("0.#####", ci)) };
        if (state.Cost is { } cost && cost > 0.0)
            parts.Add(Txt.Get("#PERI_l4_pe_cost", cost.ToString("0.##", ci)));
        foreach (var resource in state.Resources)
            if (resource.MaxAmount > 0.0)
                parts.Add(resource.Name + " " + resource.MaxAmount.ToString("0.##", ci));
        return string.Join(", ", parts);
    }

    /// <summary>True when the part has anything to deploy: a deployable wheel or leg, or a panel, antenna or radiator module.</summary>
    public static bool IsEditorDeployable(PartDefinition part) =>
        (WheelPartData.TryParseWheel(part, out var spec) && CraftDeployStates.IsDeployableWheel(spec))
        || CraftDeployStates.DeployableModuleName(part) is not null
        || IsEditorLadderOrDrill(part)
        || IsEditorAnimation(part);

    /// <summary>Plan 643: a telescopic ladder or a surface drill: its launch state (extended or retracted) is a craft-file choice like a panel's; both start retracted.</summary>
    public static bool IsEditorLadderOrDrill(PartDefinition part) =>
        LadderData.IsRetractable(part) || AnimationGroupData.ReadPart(part) is { IsDrillDeploy: true };

    /// <summary>Plan 521: a part whose only deploy is a generic open / close animation (a service or cargo bay, a science unit's doors): the launch choice is its animation position, 1 open-end and 0 closed-end.</summary>
    public static bool IsEditorAnimation(PartDefinition part) =>
        AnimateGenericDeploy.IsEditorOpenable(part)
        && !(WheelPartData.TryParseWheel(part, out var spec) && CraftDeployStates.IsDeployableWheel(spec))
        && CraftDeployStates.DeployableModuleName(part) is null;

    /// <summary>
    /// Whether a deployable part starts extended at launch with these settings (plan 332: the editor draws that state and plays its animation when the choice changes):
    /// the player's choice, else the part's default (wheeled gear down, legs, panels, antennas and radiators folded).
    /// </summary>
    public static bool EditorStartsExtended(PartDefinition part, PartLaunchSettings settings) =>
        settings.Deploy == PartLaunchSettings.DeployChoice.Unset ? DefaultExtended(part) : settings.Deploy == PartLaunchSettings.DeployChoice.Extended;

    // Plan 521: an animated part starts at its closed end (the Mk2 and Mk3 bays are closed at animation position 1).
    private static bool DefaultExtended(PartDefinition part) =>
        IsEditorAnimation(part) ? AnimateGenericDeploy.ClosedPositionOf(part) >= 0.5 :
        WheelPartData.TryParseWheel(part, out var spec) && CraftDeployStates.IsDeployableWheel(spec) && CraftDeployStates.LaunchDefault(spec).IsExtended;

    private static PartLaunchSettings SettingsOf(EditorAssemblyDraft draft, string entryId) =>
        draft.TryGetEntry(entryId, out var entry) ? entry.LaunchSettings ?? default : default;

    /// <summary>
    /// Plan 1789: a resource's capacity in the editor: the one a DLL module's rescale left the part with (TweakScale's tank holds the scaled amount), else the
    /// config's. A part with no saved module is the config's (no provider call).
    /// </summary>
    public static double CapacityOf(EditorAssemblyDraft draft, string entryId, PartDefinition part, string resource, double configCapacity) =>
        draft.KeptModulesOf(entryId) is { Count: > 0 } kept && Periapsis.Sim.World.ExternalModules.PartScale(part, kept) is { ResourceMaxAmounts: var max }
            && max.TryGetValue(resource, out var scaled)
            ? scaled
            : configCapacity;

    /// <summary>A fill amount as the draft has it: the stored one, else full, kept between empty and the capacity.</summary>
    public static double EditorFill(PartLaunchSettings settings, string resource, double capacity) =>
        settings.ResourceFills is not null && settings.ResourceFills.TryGetValue(resource, out var fill)
            ? System.Math.Max(0.0, System.Math.Min(capacity, fill))
            : capacity;

    /// <summary>
    /// The editor window of a draft entry: launch settings as rows. A part with none of them (a strut) has no rows. The note counts the other parts of the symmetry
    /// set the settings apply to.
    /// </summary>
    public static PartWindowModel BuildEditor(EditorAssemblyDraft draft, string entryId, PartDefinition part, string title, LocalizationDictionary? localization = null, string? costLine = null,
        Periapsis.Sim.Robotics.ServoCatalogue? servos = null, EditorInventoryContext? inventory = null, bool fairingExpanded = false)
    {
        var settings = SettingsOf(draft, entryId);
        part = EditorB9Rules.BoundPart(draft, entryId, part); // plan 678: the part as its saved subtypes leave it (resources, mass)
        var m = new PartWindowModel { Title = title };
        // Plan 415: in a career game the part's cost (dry, and with what its tanks hold) is the first line.
        if (!string.IsNullOrEmpty(costLine))
            m.Info.Add(new PartWindowInfoRow("Cost", costLine!));

        // Plan 663: a module this build does not implement stays inert; the window says so, and the craft keeps its config and state.
        if (part.UnsupportedModules.Count > 0)
            m.Info.Add(new PartWindowInfoRow("Unsupported", Txt.Get("#PERI_l4_pw_inert", string.Join(", ", part.UnsupportedModules)), ModulesSection));

        // Plan 1615: a mod DLL's own editor fields (shown as their values; nothing without a provider).
        // Plan 1616: its editor sliders and switches, with the values the part's kept craft nodes give; an edit reaches the DLL and the craft (ApplyEditor).
        var kept = draft.KeptModulesOf(entryId);
        var externalFields = Periapsis.Sim.World.ExternalModules.EditorFields(part, kept);
        foreach (var (label, value) in Periapsis.Sim.World.ExternalModules.EditorReadouts(part))
            if (!externalFields.Any(f => f.Label == label))
                m.Info.Add(new PartWindowInfoRow("ext:" + label, label + ": " + value));
        foreach (var field in externalFields)
            if (field.Kind == Periapsis.Sim.World.ExternalFieldKind.Slider)
                m.Sliders.Add(new PartWindowSliderRow(DemoFreePlaySession.ActionExternalFieldPrefix + field.Id, field.Label, field.Value, field.Min, field.Max, "", Stops: field.Stops, Step: field.Step, Unbounded: field.Unbounded));
            else if (field.Kind == Periapsis.Sim.World.ExternalFieldKind.Choice && field.Options is { Count: > 0 } optionLabels)
                m.Choices.Add(new PartWindowChoiceRow(DemoFreePlaySession.ActionExternalFieldPrefix + field.Id, field.Label, optionLabels, (int)System.Math.Round(field.Value)));
            else
                m.Actions.Add(new PartWindowActionRow(DemoFreePlaySession.ActionExternalFieldPrefix + field.Id, field.Label + ": " + field.Text, true, null));

        // Plan 2132: the buttons a mod's modules show on the part in the editor (KIS's "Inventory", which opens the container's own window).
        foreach (var ev in Periapsis.Sim.World.ExternalModules.EditorEvents(entryId))
            m.Actions.Add(new PartWindowActionRow(EditorActionExternalEventPrefix + ev.Id, ev.Label, true, null));

        // Plan 693: a chute's safe deploy speed in the home planet's sea-level air, from the same rule the flight uses.
        if (Periapsis.Data.Parts.ParachuteData.TryRead(part, out var chuteModule))
            m.Info.Add(new PartWindowInfoRow("Max safe deploy speed", Periapsis.Sim.Craft.ParachuteSafety.MaxSafeSpeedText(chuteModule)));

        if (part.Variants is { } variants)
        {
            var active = variants.Active(settings.SelectedVariant);
            var options = new List<PartWindowVariantOption>();
            foreach (var option in variants.Options)
                options.Add(new PartWindowVariantOption(option.Name, VariantLabel(option, localization), ReferenceEquals(option, active)));
            m.Variant = new PartWindowVariantRow(options, VariantDeltaText(active));
        }

        // Plan 678: one switch per B9 part switcher with a choice to make (a module with one subtype has nothing to switch).
        if (part.B9State is { } b9State)
        {
            var switchable = part.B9Modules.Where(module => module.Subtypes.Count >= 2).ToList();
            foreach (var module in switchable)
            {
                b9State.Chosen.TryGetValue(module.ModuleId, out var chosenName);
                var options = new List<PartWindowVariantOption>();
                foreach (var subtype in module.Subtypes)
                    options.Add(new PartWindowVariantOption(subtype.Name, B9SubtypeLabel(subtype, localization), string.Equals(subtype.Name, chosenName, StringComparison.Ordinal)));
                // The detail line is about the whole part (every switch changes it), so it stands under the last switch only.
                m.B9Switches.Add(new PartWindowB9Row(module.ModuleId, B9ModuleLabel(module, localization), options, ReferenceEquals(module, switchable[^1]) ? B9DetailText(b9State) : string.Empty));
            }
        }

        // Plan 753: the mount layout of an engine plate or a rotor (ModuleDynamicNodes): one switch, shown with the part switches; its options are the set indexes.
        if (DynamicNodesData.ReadPart(part) is { Sets.Count: >= 2 } nodeSets)
        {
            var chosenSet = EditorNodeSetRules.ActiveIndexOf(draft, entryId, part);
            var layoutOptions = new List<PartWindowVariantOption>();
            for (var i = 0; i < nodeSets.Sets.Count; i++)
            {
                var text = ResolveText(nodeSets.Sets[i].DisplayText, localization);
                layoutOptions.Add(new PartWindowVariantOption(i.ToString(System.Globalization.CultureInfo.InvariantCulture), text.StartsWith('#') ? text.TrimStart('#') : text, i == chosenSet));
            }
            m.B9Switches.Add(new PartWindowB9Row(DynamicNodesData.ChoiceKey, Txt.Get("#PERI_l4_pe_mount_layout"), layoutOptions,
                Txt.Get(nodeSets.NodesOf(chosenSet).Count != 1 ? "#PERI_l4_pe_mounts_n" : "#PERI_l4_pe_mounts_one", nodeSets.NodesOf(chosenSet).Count.ToString(CultureInfo.InvariantCulture))));
        }

        if (IsEditorDeployable(part))
        {
            var extended = settings.Deploy == PartLaunchSettings.DeployChoice.Unset ? DefaultExtended(part) : settings.Deploy == PartLaunchSettings.DeployChoice.Extended;
            var label = IsEditorAnimation(part)
                ? ((AnimateGenericDeploy.ClosedPositionOf(part) >= 0.5 ? extended : !extended) ? Txt.Get("#PERI_l4_pe_closed_launch") : Txt.Get("#PERI_l4_pe_open_launch"))
                : extended ? Txt.Get("#PERI_l4_pe_extended_launch") : Txt.Get("#PERI_l4_pe_retracted_launch");
            m.Deploy = new PartWindowDeployRow(extended, label, true, null, EditorActionDeploy);
        }

        // Plan 447 (inventory step 4): a part with slots shows them; the items on offer are the storable cargo parts.
        if (inventory is not null)
            m.Inventory = BuildInventoryRow(entryId, part, settings, inventory);

        // Plan 1789: the rescaled capacity; plan 1868: the tanks a DLL module adds or sizes at runtime too (EditorPartResources).
        foreach (var res in EditorPartResources.Of(part, kept))
            m.Resources.Add(new PartWindowResourceRow(res.Name, EditorFill(settings, res.Name, res.MaxAmount), res.MaxAmount, Editable: true));

        if (PartStagingEligibility.IsEngine(part))
            m.Thrust = new PartWindowThrustRow(settings.ThrustLimit ?? 1.0);

        // Plan 432: a hinge, piston, rotation servo or rotor: its settings as sliders and toggles, from the part's config.
        if (part.Robotics?.Servo is { } roboticSpec)
            AddServoRows(m, draft, entryId, part, roboticSpec, settings.Robotics ?? new Periapsis.Sim.Robotics.RoboticSettings(), servos);

        // plan 459: a KAL controller: what its program holds, and the button that opens the program window.
        if (part.Robotics?.Controller is not null)
        {
            var program = settings.Kal ?? Periapsis.Sim.Robotics.KalProgram.Empty;
            m.Info.Add(new PartWindowInfoRow("KAL program", KalProgramText(program)));
            m.Actions.Add(new PartWindowActionRow(EditorActionKalOpen, Txt.Get("#PERI_l4_pe_edit_program"), true, null));
        }

        if (WheelPartData.TryParseWheel(part, out var wheel) && WheelSteering.IsSteerable(wheel))
        {
            m.Actions.Add(new PartWindowActionRow(EditorActionSteering, Txt.Get(draft.EffectiveSteeringEnabled(entryId) ? "#PERI_l4_pe_steer_on" : "#PERI_l4_pe_steer_off"), true, null));
            m.Actions.Add(new PartWindowActionRow(EditorActionSteerDirection, Txt.Get((settings.SteeringInvert ?? false) ? "#PERI_l4_pe_dir_inv" : "#PERI_l4_pe_dir_norm"), true, null));
        }

        // Plan 634: a decoupler or pylon whose crossfeed the editor may toggle.
        if (PartCrossfeed.CanToggleInEditor(part))
            m.Actions.Add(new PartWindowActionRow(EditorActionCrossfeed, Txt.Get((settings.CrossFeed ?? PartCrossfeed.DefaultOf(part)) ? "#PERI_l4_pe_cf_on" : "#PERI_l4_pe_cf_off"), true, null));

        // Plan 930: a part with a shroud (an engine, an engine plate): the Shroud switch of its part menu.
        if (PartShroud.Has(part))
            m.Actions.Add(new PartWindowActionRow(EditorActionShroud, Txt.Get((settings.ShroudHidden ?? false) ? "#PERI_l4_pe_shroud_off" : "#PERI_l4_pe_shroud_on"), true, null));

        if (FlagDecalData.ReadPart(part) is not null)
        {
            m.Actions.Add(new PartWindowActionRow(EditorActionFlagShown, Txt.Get((settings.FlagShown ?? true) ? "#PERI_l4_pe_flag_shown" : "#PERI_l4_pe_flag_hidden"), true, null));
            m.Actions.Add(new PartWindowActionRow(EditorActionFlagMirrored, Txt.Get((settings.FlagMirrored ?? false) ? "#PERI_l4_pe_flag_mir" : "#PERI_l4_pe_flag_notmir"), true, null));
        }

        // Plan 485: a fairing base's shell is shaped section by section; the button puts the editor back into that build mode.
        if (Periapsis.Data.Craft.FairingBuild.IsFairingBase(part))
        {
            m.Actions.Add(new PartWindowActionRow(EditorActionFairingBuild, Txt.Get("#PERI_l4_pe_fair_build"), true, null));
            // Plan 1250: takes the built sections away and leaves the base bare (a draft change, so undo puts them back).
            if (settings.Fairing is not null)
            {
                m.Actions.Add(new PartWindowActionRow(EditorActionFairingRemove, Txt.Get("#PERI_l4_pe_fair_remove"), true, null));
                // Plan 1719: the editor's view of the shell spread open (or folded again); the draft is not changed.
                m.Actions.Add(new PartWindowActionRow(EditorActionFairingExpand, Txt.Get(fairingExpanded ? "#PERI_l4_pe_fair_fold" : "#PERI_l4_pe_fair_expand"), true, null));
            }
        }

        var others = draft.GetGroupMembers(entryId).Count - 1;
        if (others > 0)
            m.Note = Txt.Get(others != 1 ? "#PERI_l4_pe_applies_n" : "#PERI_l4_pe_applies_one", others.ToString(CultureInfo.InvariantCulture));
        return m;
    }

    /// <summary>
    /// Runs one editor row on the draft (the whole symmetry set takes it). <paramref name="value"/> is the thrust limit (0 to 1) for
    /// <see cref="DemoFreePlaySession.ActionThrustLimit"/> and the amount in units for a fill slider; the toggles ignore it. A full thrust limit is stored as no limit, as the file keeps it.
    /// Returns null when it ran, else why not.
    /// </summary>
    public static string? ApplyEditor(EditorAssemblyDraft draft, string entryId, PartDefinition part, string actionId, double value = 0.0, Periapsis.Sim.Robotics.ServoCatalogue? servos = null, EditorInventoryContext? inventory = null)
    {
        if (!draft.TryGetEntry(entryId, out _))
            return Txt.Get("#PERI_l4_pe_no_draft_part");
        part = EditorB9Rules.BoundPart(draft, entryId, part); // plan 678: a fill is capped by the part as its subtypes leave it
        if (IsEditorInventoryAction(actionId))
            return ApplyInventoryEditor(draft, entryId, part, SettingsOf(draft, entryId), actionId, inventory);
        if (IsEditorServoAction(actionId))
            return ApplyServoEditor(draft, entryId, part, actionId, value, servos);
        // Plan 1616: a mod DLL's editor control: the DLL module takes the value (its own clamp and onFieldChanged) and its saved node becomes the part's
        // kept craft node, for every member of the symmetry set. A switch flips (its value is ignored).
        if (actionId.StartsWith(DemoFreePlaySession.ActionExternalFieldPrefix, StringComparison.Ordinal))
        {
            var fieldId = actionId.Substring(DemoFreePlaySession.ActionExternalFieldPrefix.Length);
            // Plan 1804: a value sent with Shift held (a free drag, no stock stops) carries FreeSliderSuffix; the provider keeps it unsnapped.
            var free = fieldId.EndsWith(Periapsis.Sim.World.ExternalModules.FreeSliderSuffix, StringComparison.Ordinal);
            if (free)
                fieldId = fieldId.Substring(0, fieldId.Length - Periapsis.Sim.World.ExternalModules.FreeSliderSuffix.Length);
            var field = Periapsis.Sim.World.ExternalModules.EditorFields(part, draft.KeptModulesOf(entryId)).FirstOrDefault(f => f.Id == fieldId);
            if (field is null)
                return Txt.Get("#PERI_l4_pe_unknown_action", actionId);
            var wanted = field.Kind == Periapsis.Sim.World.ExternalFieldKind.Toggle ? (field.Value > 0.5 ? 0.0 : 1.0) : value;
            using var freeScope = Periapsis.Sim.World.ExternalModules.FreeSliderScope(free);
            foreach (var member in draft.GetGroupMembers(entryId))
            {
                if (Periapsis.Sim.World.ExternalModules.SetEditorField(part, member.KeptModules, fieldId, wanted, out var error) is not { } nodes)
                    return error ?? Txt.Get("#PERI_l4_pe_unknown_action", actionId);
                draft.SetKeptModules(member.EntryId, nodes);
                // Plan 1761: the part's mass follows the size its modules now give it (the draft and the part window's readout).
                if (Periapsis.Sim.World.ExternalModules.PartScale(part, nodes) is { } scale)
                    draft.SetEntryMass(member.EntryId, scale.MassTonnes);
                // Plan 1804: a rescaled part's attach nodes moved; it stays on its parent by its own node and its children follow their nodes.
                draft.FollowNodeChange(member.EntryId, EditorPlacement.BoundTo(part, member), EditorPlacement.BoundTo(part, member with { KeptModules = nodes }));
            }
            return null;
        }
        // Plan 2132: a mod module's editor button: the module's own handler runs (it opens its window; the craft does not change here).
        if (actionId.StartsWith(EditorActionExternalEventPrefix, StringComparison.Ordinal))
            return Periapsis.Sim.World.ExternalModules.EditorInvokeEvent(entryId, actionId.Substring(EditorActionExternalEventPrefix.Length));
        // plan 459: the head opens the KAL window (the program is edited there, through KalEdit and SetKalProgram).
        if (actionId == EditorActionKalOpen)
            return part.Robotics?.Controller is null ? Txt.Get("#PERI_l4_pe_not_kal") : null;
        // Plan 751: the head opens the subassembly save window; nothing in the draft changes.
        if (actionId == EditorActionSaveSubassembly)
            return null;
        // Plan 485: the head starts the fairing build mode (the shell is then shaped by clicks, not by this action).
        if (actionId == EditorActionFairingBuild)
            return Periapsis.Data.Craft.FairingBuild.IsFairingBase(part) ? null : Txt.Get("#PERI_l4_pe_not_fairing");
        var settings = SettingsOf(draft, entryId);
        if (actionId == EditorActionFairingRemove)
        {
            if (!Periapsis.Data.Craft.FairingBuild.IsFairingBase(part))
                return Txt.Get("#PERI_l4_pe_not_fairing");
            draft.SetLaunchSettings(entryId, settings.WithFairing(null));
            return null;
        }
        if (actionId.StartsWith(EditorActionVariantPrefix, StringComparison.Ordinal))
            return EditorVariantRules.Select(draft, entryId, part, actionId.Substring(EditorActionVariantPrefix.Length));
        if (actionId.StartsWith(EditorActionB9Prefix, StringComparison.Ordinal))
        {
            var rest = actionId.Substring(EditorActionB9Prefix.Length);
            var at = rest.IndexOf(B9ActionSeparator);
            if (at >= 0 && string.Equals(rest.Substring(0, at), DynamicNodesData.ChoiceKey, StringComparison.Ordinal)) // plan 753: the mount layout rides the same switch row
                return int.TryParse(rest.Substring(at + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var layout)
                    ? EditorNodeSetRules.Select(draft, entryId, part, layout) : Txt.Get("#PERI_l4_pe_layout_num");
            return at < 0 ? Txt.Get("#PERI_l4_pe_switch_names") : EditorB9Rules.Select(draft, entryId, part, rest.Substring(0, at), rest.Substring(at + 1));
        }
        if (actionId == EditorActionDeploy)
        {
            if (!IsEditorDeployable(part))
                return Txt.Get("#PERI_l4_pe_no_deploy");
            var extended = settings.Deploy == PartLaunchSettings.DeployChoice.Unset ? DefaultExtended(part) : settings.Deploy == PartLaunchSettings.DeployChoice.Extended;
            draft.SetLaunchSettings(entryId, settings.WithDeploy(extended ? PartLaunchSettings.DeployChoice.Retracted : PartLaunchSettings.DeployChoice.Extended));
            return null;
        }
        if (actionId == DemoFreePlaySession.ActionThrustLimit)
        {
            if (!PartStagingEligibility.IsEngine(part))
                return Txt.Get("#PERI_l4_pe_not_engine");
            draft.SetLaunchSettings(entryId, settings.WithThrustLimit(value >= 1.0 ? null : System.Math.Max(0.0, value)));
            return null;
        }
        if (actionId.StartsWith(EditorActionFillPrefix, StringComparison.Ordinal))
        {
            var name = actionId.Substring(EditorActionFillPrefix.Length);
            foreach (var res in EditorPartResources.Of(part, draft.KeptModulesOf(entryId)))
            {
                if (string.Equals(res.Name, name, StringComparison.Ordinal))
                {
                    draft.SetLaunchSettings(entryId, settings.WithResourceFill(name, System.Math.Max(0.0, System.Math.Min(res.MaxAmount, value))));
                    return null;
                }
            }
            return Txt.Get("#PERI_l4_pe_has_no", name);
        }
        if (actionId == EditorActionSteering)
        {
            draft.SetLaunchSettings(entryId, settings.WithSteering(!draft.EffectiveSteeringEnabled(entryId), settings.SteeringInvert));
            return null;
        }
        if (actionId == EditorActionSteerDirection)
        {
            draft.SetLaunchSettings(entryId, settings.WithSteering(settings.SteeringEnabled, !(settings.SteeringInvert ?? false)));
            return null;
        }
        if (actionId == EditorActionCrossfeed)
        {
            if (!PartCrossfeed.CanToggleInEditor(part))
                return Txt.Get("#PERI_l4_pe_no_crossfeed");
            var wasOn = settings.CrossFeed ?? PartCrossfeed.DefaultOf(part);
            // Back at the config's default it is stored as unset, as the craft file would read it.
            draft.SetLaunchSettings(entryId, settings.WithCrossFeed(!wasOn == PartCrossfeed.DefaultOf(part) ? null : !wasOn));
            return null;
        }
        if (actionId == EditorActionShroud)
        {
            if (!PartShroud.Has(part))
                return Txt.Get("#PERI_l4_pe_no_shroud");
            draft.SetLaunchSettings(entryId, settings.WithShroudHidden((settings.ShroudHidden ?? false) ? null : true));
            return null;
        }
        if (actionId == EditorActionFlagShown || actionId == EditorActionFlagMirrored)
        {
            if (FlagDecalData.ReadPart(part) is null)
                return Txt.Get("#PERI_l4_pe_no_flag");
            draft.SetLaunchSettings(entryId, actionId == EditorActionFlagShown
                ? settings.WithFlagDecal(!(settings.FlagShown ?? true), settings.FlagMirrored)
                : settings.WithFlagDecal(settings.FlagShown, !(settings.FlagMirrored ?? false)));
            return null;
        }
        return Txt.Get("#PERI_l4_pe_unknown_action", actionId);
    }
}
