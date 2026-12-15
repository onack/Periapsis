// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Physics;
using Periapsis.Sim.World;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// One action available on a part (plan 072b). Read-only query result; commands go through
/// <see cref="DemoFreePlaySession.ExecuteAction"/>.
/// </summary>
public readonly record struct PartAction(
    string ActionId,
    string Label,
    bool Enabled,
    string? DisabledReason);

/// <summary>
/// Partial class: action list and command execution for the part info window (plan 072b/072c).
/// </summary>
public sealed partial class DemoFreePlaySession
{
    // ── Action ID constants ──────────────────────────────────────────────────────────────

    /// <summary>Stage just this part (engine, parachute, or decoupler).</summary>
    public const string ActionActivatePart = "ActivatePart";

    /// <summary>Plan 370: switch a running engine off (the original's Shutdown Engine); <see cref="ActionActivatePart"/> relights it.</summary>
    public const string ActionShutdownEngine = "ShutdownEngine";

    /// <summary>Decouple at this part.</summary>
    public const string ActionDecoupleHere = "DecoupleHere";

    /// <summary>Undock at this docking port.</summary>
    public const string ActionUndockHere = "UndockHere";

    /// <summary>Plan 1380: make this command part or docking port the vessel's control reference ("Control from here").</summary>
    public const string ActionControlFromHere = "ControlFromHere";

    /// <summary>Plan 358: the person plants a flag where they stand (the person's own menu).</summary>
    public const string ActionEvaPlantFlag = "EvaPlantFlag";


    /// <summary>Plan 358: the person opens a stowed parachute or cuts an open one (P).</summary>
    public const string ActionEvaChute = "EvaChute";

    /// <summary>Prefix: <c>GoEva:&lt;crewName&gt;</c> per crew member.</summary>
    public const string ActionGoEvaPrefix = "GoEva:";

    /// <summary>Set thrust limit (the slider is UI-side; the command takes a double 0..1 via <c>value</c>).</summary>
    public const string ActionThrustLimit = "ThrustLimit";

    /// <summary>Switch a multi-mode engine between its two modes (plan 092). Label: <c>Mode: &lt;engineID&gt;</c>.</summary>
    public const string ActionToggleEngineMode = "ToggleEngineMode";

    /// <summary>Toggle a multi-mode engine's automatic mode switching (plan 092).</summary>
    public const string ActionToggleEngineAutoSwitch = "ToggleEngineAutoSwitch";

    /// <summary>Arm the parachute for deployment.</summary>
    public const string ActionParachuteDeploy = "ParachuteDeploy";

    /// <summary>Cut the parachute canopy.</summary>
    public const string ActionParachuteCut = "ParachuteCut";

    /// <summary>Plan 693: cycle the parachute's Deploy Mode (When Safe, When Risky, Immediate).</summary>
    public const string ActionChuteMode = "ChuteDeployMode";

    /// <summary>Extend a deployable solar panel.</summary>
    public const string ActionDeployPanel = "DeployPanel";

    /// <summary>Retract a deployable solar panel.</summary>
    public const string ActionRetractPanel = "RetractPanel";

    /// <summary>Extend a landing leg.</summary>
    public const string ActionDeployLeg = "DeployLeg";

    /// <summary>Retract a landing leg.</summary>
    public const string ActionRetractLeg = "RetractLeg";

    /// <summary>Extend a deployable antenna (state only: nothing models comms yet).</summary>
    public const string ActionDeployAntenna = "DeployAntenna";

    /// <summary>Retract a deployable antenna.</summary>
    public const string ActionRetractAntenna = "RetractAntenna";

    /// <summary>Extend a deployable radiator (plan 074; state only, nothing models heat rejection).</summary>
    public const string ActionDeployRadiator = "DeployRadiator";

    /// <summary>Retract a deployable radiator.</summary>
    public const string ActionRetractRadiator = "RetractRadiator";

    /// <summary>
    /// Open or close a part with a generic animation: a cargo or service bay, shield or heat shield (plan 193). The
    /// action reverses the part's present direction, so the label is neutral.
    /// </summary>
    public const string ActionToggleAnimation = "ToggleAnimation";

    /// <summary>The part window's "Run test": counts the test of an accepted part-test contract for a part that is not staged, when the vessel meets the contract's parameters.</summary>
    public const string ActionRunTest = "RunTest";

    /// <summary>Toggle all landing legs on the vessel.</summary>
    public const string ActionToggleGear = "ToggleGear";

    /// <summary>Plan 756: a command part's "Rename vessel" (the original's name-and-type dialog for the controlled vessel).</summary>
    public const string ActionRenameVessel = "RenameVessel";

    // ── Action list ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Available actions for a part on any vessel. Read-only info works on any vessel;
    /// commands are only enabled on the controlled vessel (<see cref="PrimaryVesselIndex"/>).
    /// </summary>
    public IReadOnlyList<PartAction> GetAvailableActions(int vesselIndex, string partInstanceId)
    {
        if (string.IsNullOrEmpty(partInstanceId))
            return Array.Empty<PartAction>();
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return Array.Empty<PartAction>();

        var entry = World.Vessels[vesselIndex];
        var asmParts = entry.AssemblyParts;
        if (asmParts is null || asmParts.Count == 0)
            return Array.Empty<PartAction>();

        CraftAssemblyPart? asmPart = null;
        for (var i = 0; i < asmParts.Count; i++)
        {
            if (string.Equals(asmParts[i].PartInstanceId, partInstanceId, StringComparison.Ordinal))
            {
                asmPart = asmParts[i];
                break;
            }
        }
        if (asmPart is null)
            return Array.Empty<PartAction>();

        var part = asmPart.Value;
        var partName = part.PartName ?? string.Empty;
        var isControlled = vesselIndex == PrimaryVesselIndex;
        // Plan 581: a person outside another craft's part: deployables are reach-gated instead of refused as not controlled.
        // Plan 2178: and what needs the craft under control is not offered to that person at all.
        var evaOutside = !isControlled && PrimaryKind == VesselKind.Eva && entry.Kind == VesselKind.Craft;
        var actions = new List<PartAction>();

        // Plan 358: the controlled person's own menu.
        if (isControlled && PrimaryKind == VesselKind.Eva && string.Equals(partName, EvaPartName, StringComparison.Ordinal))
        {
            AddEvaActions(actions);
            AddScienceActions(actions, vesselIndex, entry, partInstanceId, partName);
            // The person's own module events from the mods (KAS's "Pickup connector" while a cable connector is within reach of them).
            AddExternalActions(actions, vesselIndex, partInstanceId, true);
            return actions;
        }

        var isEngine = IsEnginePartByName(partName, partInstanceId);
        var isParachute = _parachuteDataByPartName is not null && _parachuteDataByPartName.ContainsKey(partName);
        var isDecoupler = _decouplerPartNames is not null && _decouplerPartNames.Contains(partName);
        var isDockingPort = DockingMagnet.IsDockingPort(partName);
        var isDeployablePanel = _solarPanelsByPartName is not null
            && _solarPanelsByPartName.TryGetValue(partName, out var solar)
            && solar.IsDeployable;
        var isLeg = _wheelsByPartName is not null
            && _wheelsByPartName.TryGetValue(partName, out var wheel)
            && (wheel.Kind == WheelKind.Leg || wheel.Deployable);

        // Plan 131: a payload fairing deploys through the same activation as an engine or chute.
        var isFairing = part.Fairing is not null;

        // Plan 1534: a part whose module lets go of named objects offers "Jettison panels" through the same activation.
        var canJettison = _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var jettisonDef)
            && Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.ObjectJettisonOf(jettisonDef) is not null;
        if (canJettison)
        {
            var gone = part.JettisonedObjects is not null;
            actions.Add(new PartAction(ActionActivatePart, Txt.Get("#PERI_act_jettison_panels"), isControlled && !gone,
                !isControlled ? ActionText.NotControlled : gone ? Txt.Get("#PERI_act_already_jettisoned") : null));
        }

        // ActivatePart: enabled when the part is an engine, parachute, decoupler, or fairing
        if (isEngine || isParachute || isDecoupler || isFairing)
        {
            var alreadyActivated = entry.ActivatedPartIds?.Contains(partInstanceId) ?? false;
            if (isEngine && alreadyActivated && !EngineAllowsShutdown(partName, partInstanceId, entry))
            {
                // Plan 411: allowShutdown = False (a solid booster): once lit it burns to empty, so no Shutdown action is offered.
            }
            else if (isEngine && alreadyActivated)
            {
                // Plan 370: a running engine offers Shutdown (the activated set is the one shared state staging, thrust and effects read).
                actions.Add(new PartAction(ActionShutdownEngine, Txt.Get("#PERI_act_shutdown_engine"), isControlled, isControlled ? null : ActionText.NotControlled));
            }
            else
            actions.Add(new PartAction(
                ActionActivatePart,
                isEngine ? Txt.Get("#PERI_act_activate_engine") : isParachute ? Txt.Get("#PERI_act_arm_chute") : isFairing ? Txt.Get("#PERI_act_deploy") : Txt.Get("#PERI_act_stage_decoupler"),
                isControlled && !alreadyActivated,
                !isControlled ? ActionText.NotControlled : alreadyActivated ? Txt.Get("#PERI_act_already_active") : null));
        }

        // DecoupleHere
        if (isDecoupler)
        {
            // Plan 493: a module that names its own button (the heat shields' "Jettison Heat Shield") is read from the install.
            var decoupleLabel = _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var decoupleDef)
                && PartStagingEligibility.DecoupleMenuName(decoupleDef) is { } menuName
                ? menuName
                : Txt.Get("#PERI_act_decouple_here");
            actions.Add(new PartAction(
                ActionDecoupleHere,
                decoupleLabel,
                isControlled,
                isControlled ? null : ActionText.NotControlled));
        }

        // Plan 634: crossfeed through the part
        AddCrossfeedAction(actions, vesselIndex, partInstanceId, partName, isControlled);

        // UndockHere
        if (isDockingPort)
        {
            actions.Add(new PartAction(
                ActionUndockHere,
                Txt.Get("#PERI_act_undock_here"),
                isControlled && DockedCutId(entry, part) is not null,
                !isControlled ? ActionText.NotControlled : DockedCutId(entry, part) is null ? Txt.Get("#PERI_act_not_docked") : null));
        }

        // Plan 1380: Control from here, on every command part and docking port; the active reference is greyed.
        if (isDockingPort || IsCommandPartName(partName))
        {
            var isReference = isControlled && string.Equals(ControlPartId, partInstanceId, StringComparison.Ordinal);
            actions.Add(new PartAction(
                ActionControlFromHere,
                Txt.Get("#PERI_act_control_here"),
                isControlled && !isReference,
                !isControlled ? ActionText.NotControlled : isReference ? Txt.Get("#PERI_act_already_control_point") : null));
        }

        // Grabbing unit (plan 606): Release, Decouple node, Free / Lock pivot.
        AddGrappleActions(actions, vesselIndex, entry, partInstanceId, isControlled);

        // GoEva: one per crew member in the part. Plan 2178: a person outside gets none of these rows (Go EVA, Transfer crew, Transfer resources): hidden, not greyed.
        if (!evaOutside)
        {
            var crew = BuildPartCrew(entry.Crew, partInstanceId);
            foreach (var name in crew)
            {
                // Plan 535: the same rule as the crew window's button (EvaRefusal), reason as the tooltip.
                var evaRefusal = isControlled ? EvaRefusal(name) : Txt.Get("#PERI_act_not_available");
                actions.Add(new PartAction(
                    ActionGoEvaPrefix + name,
                    Txt.Get("#PERI_act_go_eva", name),
                    evaRefusal is null,
                    evaRefusal));
                // Plan 758: and one to move the person to another part with a free seat.
                AddTransferCrewAction(actions, vesselIndex, name, isControlled);
            }

            // Plan 758: resources held in tanks that can be moved.
            AddTransferResourcesAction(actions, vesselIndex, partInstanceId, isControlled);
        }

        // Plan 2167 (owner): boarding is the board key and the on-screen prompt, not a menu entry (plan 323's Board row of a seat part is gone; BoardPart is still the prompt's path).

        // ThrustLimit: only on engine parts
        if (isEngine)
        {
            var currentLimit = entry.ThrustLimits is { } limits && limits.TryGetValue(partInstanceId, out var l)
                ? l : 1.0;
            actions.Add(new PartAction(
                ActionThrustLimit,
                Txt.Get("#PERI_act_thrust_limit", ((int)(currentLimit * 100)).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                isControlled && !EngineThrottleLocked(partName, partInstanceId, entry),
                !isControlled ? ActionText.NotControlled : EngineThrottleLocked(partName, partInstanceId, entry) ? Txt.Get("#PERI_act_set_in_editor") : null));
        }

        // Engine mode (plan 092): only on a part with a MultiModeEngine module and two engine modules.
        if (isEngine && _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var modeDef)
            && EngineModes.TryReadMultiMode(modeDef, out var modeSpec) && modeSpec is not null
            && EngineModes.ListModes(modeDef) is { Count: 2 } modeSpecs)
        {
            var secondary = ActiveEngines.IsSecondary(entry.EngineModes, partInstanceId);
            actions.Add(new PartAction(
                ActionToggleEngineMode,
                Txt.Get("#PERI_act_mode", modeSpecs[secondary ? 1 : 0].EngineId ?? (secondary ? Txt.Get("#PERI_act_mode_secondary") : Txt.Get("#PERI_act_mode_primary"))),
                isControlled,
                isControlled ? null : ActionText.NotControlled));
            if (modeSpec.AutoSwitchAvailable)
            {
                var auto = EngineModes.IsAutoSwitchOn(modeSpec, entry.EngineAutoSwitch, partInstanceId);
                actions.Add(new PartAction(
                    ActionToggleEngineAutoSwitch,
                    auto ? Txt.Get("#PERI_act_autoswitch_on") : Txt.Get("#PERI_act_autoswitch_off"),
                    isControlled,
                    isControlled ? null : ActionText.NotControlled));
            }
        }

        // ParachuteDeploy / ParachuteCut
        if (isParachute)
        {
            var chutePhase = entry.ParachuteStates is { } chutes && chutes.TryGetValue(partInstanceId, out var ps)
                ? ps.Phase : ParachutePhase.Stowed;

            // Plan 119 §6: an armed chute waiting for a safe open can still be opened by hand.
            var canForce = chutePhase == ParachutePhase.Armed && ChutesWaitingForSafeOpen.Contains(partInstanceId);
            actions.Add(new PartAction(
                ActionParachuteDeploy,
                Txt.Get("#PERI_act_deploy_chute"),
                isControlled && (chutePhase == ParachutePhase.Stowed || canForce),
                !isControlled ? ActionText.NotControlled : chutePhase != ParachutePhase.Stowed && !canForce ? Txt.Get("#PERI_act_phase_is", ParachuteSafety.PhaseWord(chutePhase)) : null));

            var isOpen = chutePhase is ParachutePhase.SemiDeploying or ParachutePhase.SemiDeployed
                or ParachutePhase.Deploying or ParachutePhase.Deployed;
            actions.Add(new PartAction(
                ActionParachuteCut,
                Txt.Get("#PERI_act_cut_chute"),
                isControlled && isOpen,
                !isControlled ? ActionText.NotControlled : !isOpen ? Txt.Get("#PERI_act_not_deployed") : null));

            // Plan 693: the Deploy Mode, one button that names the current mode and cycles on a click.
            var chuteMode = entry.ParachuteStates is { } modeStates && modeStates.TryGetValue(partInstanceId, out var modeState) ? modeState.Mode : ChuteDeployMode.WhenSafe;
            actions.Add(new PartAction(
                ActionChuteMode,
                Txt.Get("#PERI_act_deploy_mode", ParachuteSafety.ModeText(chuteMode)),
                isControlled && !isOpen,
                !isControlled ? ActionText.NotControlled : isOpen ? Txt.Get("#PERI_act_already_deployed") : null));
        }

        // One toggle per deployable (plan 072c): Deploy while retracted or retracting, Retract
        // while extended or extending (reverses mid-move). A panel with no stow state gets no
        // button once it is deploying: it can only expand.
        var evaReach = evaOutside ? ReachRefusal(vesselIndex, partInstanceId, DefaultScienceReachMetres) : null;
        if (isDeployablePanel)
            AddDeployToggle(actions, entry, partInstanceId, isControlled, "panel",
                ActionDeployPanel, ActionRetractPanel, IsRetractablePanelName(partName), evaOutside: evaOutside, evaReach: evaReach);
        if (IsAntennaName(partName))
            AddDeployToggle(actions, entry, partInstanceId, isControlled, "antenna",
                ActionDeployAntenna, ActionRetractAntenna, canRetract: true, evaOutside: evaOutside, evaReach: evaReach);
        if (IsRadiatorName(partName))
            AddDeployToggle(actions, entry, partInstanceId, isControlled, "radiator",
                ActionDeployRadiator, ActionRetractRadiator, canRetract: true, evaOutside: evaOutside, evaReach: evaReach);
        if (isLeg)
            AddDeployToggle(actions, entry, partInstanceId, isControlled,
                _wheelsByPartName![partName].Kind == WheelKind.Leg ? "leg" : "gear",
                ActionDeployLeg, ActionRetractLeg, canRetract: true,
                retractBlockedReason: GearCarriesLoad(vesselIndex, partInstanceId) ? Txt.Get("#PERI_act_carrying_load") : null);

        // Wheel steering (plan 228): the two toggles the reference offers on a wheel that can steer.
        if (IsSteerableWheel(vesselIndex, partInstanceId))
        {
            actions.Add(new PartAction(
                ActionToggleWheelSteering,
                WheelSteeringEnabledLabel(vesselIndex, partInstanceId),
                isControlled,
                isControlled ? null : ActionText.NotControlled));
            actions.Add(new PartAction(
                ActionToggleWheelSteerDirection,
                WheelSteeringDirectionLabel(vesselIndex, partInstanceId),
                isControlled,
                isControlled ? null : ActionText.NotControlled));
        }

        // Generic open/close animation (plan 193): one neutral toggle. A one-shot part (the inflatable heat shield)
        // can be started once and never reversed.
        if (IsAnimateGenericToggleName(partName))
        {
            var animOpen = DeployStateOf(entry, partInstanceId).Phase is DeployPhase.Extended or DeployPhase.Extending;
            var spent = animOpen && IsAnimateGenericOneShotName(partName);
            // Plan 477: the button names what a press does (the module's start or end event name for the state), never the action-group name.
            var animLabel = _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var animDef)
                ? AnimateGenericDeploy.ButtonLabel(animDef, animOpen)
                : Txt.Get("#PERI_act_toggle");
            actions.Add(new PartAction(
                ActionToggleAnimation,
                animLabel,
                (isControlled || evaOutside && evaReach is null) && !spent,
                !isControlled && !evaOutside ? ActionText.NotControlled : spent ? Txt.Get("#PERI_act_already_played") : isControlled ? null : evaReach));
        }

        // Lights (plan 121): one toggle per light part. Switching on needs charge; an empty pool turns lights off.
        if (IsLightPart(partName))
        {
            var lightOn = IsLightOn(vesselIndex, partInstanceId);
            var noPower = !lightOn && LightRateOf(partName) > 0.0 && LightsHaveNoPower(entry);
            actions.Add(new PartAction(
                ActionToggleLight,
                lightOn ? Txt.Get("#PERI_act_lights_off") : Txt.Get("#PERI_act_lights_on"),
                isControlled && !noPower,
                !isControlled ? ActionText.NotControlled : noPower ? Txt.Get("#PERI_act_no_power") : null));
        }

        // Converters (plans 195, 208): a part with one converter module (a fuel cell) gets Start / Stop; one with several (an
        // ore processor) gets Start <name> / Stop <name> per module. Always allowed; with no fuel, no charge or a full tank it
        // runs at fraction 0.
        if (IsConverterPart(partName) && ConverterEntriesByPartName.TryGetValue(partName, out var converterModules))
        {
            var single = converterModules.Count == 1;
            foreach (var module in converterModules)
            {
                var converterOn = IsConverterOn(vesselIndex, partInstanceId, module.ModuleIndex);
                actions.Add(new PartAction(
                    single ? ActionToggleConverter
                        : ActionToggleConverterPrefix + module.ModuleIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    single ? (converterOn ? Txt.Get("#PERI_act_stop") : Txt.Get("#PERI_act_start"))
                        : converterOn ? Txt.Get("#PERI_act_stop_x", ConverterDisplayName(module)) : Txt.Get("#PERI_act_start_x", ConverterDisplayName(module)),
                    isControlled,
                    isControlled ? null : ActionText.NotControlled));
            }
        }

        // Telescopic ladders (plan 214): Extend / Retract ladder.
        if (IsRetractableLadderPart(partName))
        {
            var ladderOut = DeployStateOf(entry, partInstanceId).Phase is DeployPhase.Extended or DeployPhase.Extending;
            actions.Add(new PartAction(
                ladderOut ? ActionRetractLadder : ActionExtendLadder,
                ladderOut ? Txt.Get("#PERI_act_retract_ladder") : Txt.Get("#PERI_act_extend_ladder"),
                isControlled || evaOutside && evaReach is null,
                isControlled ? null : evaOutside ? evaReach : ActionText.NotControlled));
        }

        // Surface drills (plan 208): Deploy / Retract the animation group, and Start / Stop the harvester.
        if (IsAnimationGroupDeployPart(partName))
            AddDeployToggle(actions, entry, partInstanceId, isControlled, "drill",
                ActionDeployDrill, ActionRetractDrill, canRetract: true, evaOutside: evaOutside, evaReach: evaReach);
        if (IsDrillPart(partName))
        {
            var drillOn = IsDrillOn(vesselIndex, partInstanceId);
            actions.Add(new PartAction(
                ActionToggleDrill,
                drillOn ? Txt.Get("#PERI_act_stop") : Txt.Get("#PERI_act_start"),
                isControlled,
                isControlled ? null : ActionText.NotControlled));
        }

        // Plan 685: a survey scanner surveys the body it orbits (the refusal says what orbit it needs).
        if (IsSurveyPart(partName))
            actions.Add(new PartAction(
                ActionSurvey,
                Txt.Get("#PERI_act_orbital_survey"),
                isControlled,
                isControlled ? null : ActionText.NotControlled));

        // Plan 756: a command part renames the vessel and sets its type, in flight like the original (a craft only: a person or a flag has no command part).
        if (isControlled && entry.Kind == VesselKind.Craft && PartDefinitionByName(partName) is { } commandDefinition && Periapsis.Sim.Contracts.ContractModules.Has(commandDefinition, "ModuleCommand"))
            actions.Add(new PartAction(ActionRenameVessel, Txt.Get("#PERI_act_vessel_properties"), true, null));

        // Probe hibernation (plan 197): Hibernate / Wake, and Hibernate in warp on / off. Waking stays possible asleep.
        if (IsHibernationPart(partName))
        {
            var asleep = IsHibernationOn(vesselIndex, partInstanceId);
            actions.Add(new PartAction(
                ActionToggleHibernation,
                asleep ? Txt.Get("#PERI_act_wake") : Txt.Get("#PERI_act_hibernate"),
                isControlled,
                isControlled ? null : ActionText.NotControlled));
            var onWarp = IsHibernateOnWarp(vesselIndex, partInstanceId);
            actions.Add(new PartAction(
                ActionToggleHibernateOnWarp,
                onWarp ? Txt.Get("#PERI_act_hib_warp_on") : Txt.Get("#PERI_act_hib_warp_off"),
                isControlled,
                isControlled ? null : ActionText.NotControlled));
        }

        // Plan 697: an asteroid drill, Start / Stop (the rock it digs is the one the craft holds).
        if (IsAsteroidDrillPart(partName))
        {
            var asteroidDrillOn = IsAsteroidDrillOn(vesselIndex, partInstanceId);
            actions.Add(new PartAction(
                ActionToggleAsteroidDrill,
                asteroidDrillOn ? Txt.Get("#PERI_act_stop_asteroid") : Txt.Get("#PERI_act_start_asteroid"),
                isControlled,
                isControlled ? null : ActionText.NotControlled));
        }

        // Plan 432: servos (move to target, lock, motor, target steps, direction).
        AddServoActions(actions, vesselIndex, partInstanceId, partName, isControlled);
        // Plan 459: the KAL controller (play, pause, stop, direction).
        AddKalActions(actions, vesselIndex, partInstanceId, partName, isControlled);
        // Plan 405: experiments, containers and labs (a person outside also reaches the parts of other craft).
        AddScienceActions(actions, vesselIndex, entry, partInstanceId, partName);
        // Plan 1465: the survey telescope's own switch (the install's Start and Stop Object Tracking).
        AddSurveyTelescopeActions(actions, vesselIndex, partName);
        // Plan 408: what a level opens (repacking a used chute).
        AddCrewSkillActions(actions, vesselIndex, partInstanceId);
        // A part an accepted test contract asks for and that is not staged is tested by hand.
        if (RunTestAction(vesselIndex, partName, isControlled) is { } runTest)
            actions.Add(runTest);
        // Plan 1390: a part switch whose module says switchInFlight offers each other subtype.
        AddB9SwitchActions(actions, part, isControlled);
        // Plan 1397: the actions of the registered plugin modules of this part.
        AddModuleActions(actions, vesselIndex, partInstanceId, isControlled);
        // Plan 1612: the events of modules supplied from outside the sim (nothing without a provider).
        AddExternalActions(actions, vesselIndex, partInstanceId, isControlled);

        // Plan 581 and plan 2178 (owner 2026-12-08): what needs the craft itself under control (staging, engines, lights, converters, control from here,
        // transfers, ...) is not offered to a person outside at all: the row is dropped, not greyed with a reason.
        if (evaOutside)
            actions.RemoveAll(a => string.Equals(a.DisabledReason, ActionText.NotControlled, StringComparison.Ordinal));

        return actions;
    }

    /// <summary>True when a vessel has charge storage and its pool is empty (a light cannot be switched on).</summary>
    private static bool LightsHaveNoPower(WorldVessel entry) =>
        entry.Inventory is Periapsis.Sim.Resources.ResourceInventory inv
        && inv.PoolElectricChargeCapacity > Periapsis.Sim.Resources.ElectricalSystem.Epsilon
        && inv.PoolElectricCharge <= Periapsis.Sim.Resources.ElectricalSystem.Epsilon;

    private void AddDeployToggle(List<PartAction> actions, WorldVessel entry, string partInstanceId,
        bool isControlled, string noun, string deployId, string retractId, bool canRetract,
        string? retractBlockedReason = null, bool evaOutside = false, string? evaReach = null)
    {
        // Plan 581: a person outside works the deployables of another craft within reach (the original's EVA-reachable events).
        var can = isControlled || evaOutside && evaReach is null;
        var why = isControlled ? null : evaOutside ? evaReach : ActionText.NotControlled;
        // Plan 430: a broken part cannot be moved until it is repaired.
        if (IsBroken(entry, partInstanceId))
        {
            actions.Add(new PartAction(deployId, ActionText.Deploy(noun), false, Txt.Get("#PERI_act_broken")));
            return;
        }
        var state = DeployStateOf(entry, partInstanceId);
        var deploying = state.Phase is DeployPhase.Extended or DeployPhase.Extending;
        if (!deploying)
        {
            actions.Add(new PartAction(deployId, ActionText.Deploy(noun), can, why));
        }
        else if (canRetract)
        {
            actions.Add(new PartAction(retractId, ActionText.Retract(noun),
                can && retractBlockedReason is null,
                !can ? why : retractBlockedReason));
        }
    }

    /// <summary>Plan 581: the deploy-type actions a person outside may use on another craft's part (reach-gated).</summary>
    private static bool IsEvaReachableDeployAction(string actionId) =>
        actionId is ActionDeployPanel or ActionRetractPanel or ActionDeployAntenna or ActionRetractAntenna
            or ActionDeployRadiator or ActionRetractRadiator or ActionToggleAnimation or ActionExtendLadder or ActionRetractLadder
            or ActionDeployDrill or ActionRetractDrill;

    // ── Command execution ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Execute an action on a part. Returns null on success, an error string on failure.
    /// Refuses commands on non-controlled vessel (except read-only queries).
    /// </summary>
    /// <param name="vesselIndex">Which vessel the part is on.</param>
    /// <param name="partInstanceId">The part to act on.</param>
    /// <param name="actionId">One of the <c>Action*</c> constants.</param>
    /// <param name="value">Continuous value for <see cref="ActionThrustLimit"/> (0..1).</param>
    public string? ExecuteAction(int vesselIndex, string partInstanceId, string actionId, double value = 0)
    {
        // Plan 447: inventory moves (a drag between slots, store and take).
        if (actionId.StartsWith(ActionInvPrefix, StringComparison.Ordinal) && !string.IsNullOrEmpty(partInstanceId))
            return ExecuteInventoryAction(vesselIndex, partInstanceId, actionId);
        // Plan 1390: a part switch subtype chosen on the vessel.
        if (actionId.StartsWith(ActionB9Prefix, StringComparison.Ordinal) && !string.IsNullOrEmpty(partInstanceId))
            return ExecuteB9Action(vesselIndex, partInstanceId, actionId);
        // Plan 358: the person's own menu (Board and the ladder are keys and prompts only, plan 2167).
        if (vesselIndex == PrimaryVesselIndex && PrimaryKind == VesselKind.Eva)
        {
            switch (actionId)
            {
                case ActionEvaPlantFlag: return RequestPlantFlag();
                case ActionEvaChute: return ToggleEvaChute();
                case ActionEvaHelmet: return ToggleEvaHelmet();
            }
        }
        // Plan 1612: an event of a module supplied from outside the sim decides for itself who may press it.
        if (actionId.StartsWith(ActionExternalPrefix, StringComparison.Ordinal) && !string.IsNullOrEmpty(partInstanceId))
            return ExecuteExternalAction(vesselIndex, partInstanceId, actionId);
        // Plan 1614: a slider or switch of such a module.
        if (actionId.StartsWith(ActionExternalFieldPrefix, StringComparison.Ordinal) && !string.IsNullOrEmpty(partInstanceId))
            return ExecuteExternalField(vesselIndex, partInstanceId, actionId, value);
        // Plan 1460: EVA construction on a part of another craft.
        if (actionId.StartsWith(ActionConstructPrefix, StringComparison.Ordinal) && !string.IsNullOrEmpty(partInstanceId))
            return ExecuteConstructionAction(vesselIndex, partInstanceId, actionId);
        // Plan 758: the transfer windows are the head's; the session only says whether this vessel may open one.
        if (IsTransferActionId(actionId))
            return TransferWindowRefusal(vesselIndex);
        // Plan 405: science actions carry their own rule for who may act (a person outside reaches another craft's parts).
        if (string.Equals(actionId, ActionSurveyTelescopeToggle, StringComparison.Ordinal))
            return ExecuteSurveyTelescopeAction(vesselIndex);
        if (IsScienceActionId(actionId) && !string.IsNullOrEmpty(partInstanceId))
            return ExecuteScienceAction(vesselIndex, partInstanceId, actionId);
        if ((string.Equals(actionId, ActionRepackChute, StringComparison.Ordinal) || string.Equals(actionId, ActionRepairPart, StringComparison.Ordinal)
                || string.Equals(actionId, ActionTakeItem, StringComparison.Ordinal))
            && !string.IsNullOrEmpty(partInstanceId))
            return ExecuteCrewSkillAction(vesselIndex, partInstanceId, actionId);
        if (vesselIndex != PrimaryVesselIndex)
        {
            // Plan 581: a person outside deploys what the original lets an EVA reach, within reach of the part.
            if (PrimaryKind != VesselKind.Eva || !IsEvaReachableDeployAction(actionId) || vesselIndex < 0 || vesselIndex >= World.Vessels.Count
                || World.Vessels[vesselIndex].Kind != VesselKind.Craft)
                return Txt.Get("#PERI_act_only_controlled");
            if (ReachRefusal(vesselIndex, partInstanceId, DefaultScienceReachMetres) is { } far)
                return far;
        }
        if (string.IsNullOrEmpty(actionId))
            return "no action";
        // Plan 727: a wreck with no command part takes no part action.
        if (vesselIndex == PrimaryVesselIndex && HasLostCommand)
            return NoCommandNoControlMessage;

        // ToggleGear is vessel-wide: the G key passes no part.
        if (string.Equals(actionId, ActionToggleGear, StringComparison.Ordinal))
        {
            return ToggleAllGear(vesselIndex);
        }

        if (string.IsNullOrEmpty(partInstanceId))
            return "no part";

        if (string.Equals(actionId, ActionRunTest, StringComparison.Ordinal))
            return RunContractTest(vesselIndex, partInstanceId);

        // Plan 1397: an action of a registered plugin module.
        if (actionId.StartsWith(ActionModulePrefix, StringComparison.Ordinal))
            return ExecuteModuleAction(vesselIndex, partInstanceId, actionId);

        // Servos (plan 432): lock, motor, target steps, direction
        if (IsServoActionId(actionId))
            return ExecuteServoAction(vesselIndex, partInstanceId, actionId);
        // KAL controller (plan 459)
        if (IsKalActionId(actionId))
            return ExecuteKalAction(vesselIndex, partInstanceId, actionId);

        // ThrustLimit
        if (string.Equals(actionId, ActionThrustLimit, StringComparison.Ordinal))
        {
            if (double.IsNaN(value))
                return "invalid thrust limit";
            return SetThrustLimit(vesselIndex, partInstanceId, System.Math.Clamp(value, 0.0, 1.0));
        }

        // Engine mode and auto-switch (plan 092)
        if (string.Equals(actionId, ActionToggleEngineMode, StringComparison.Ordinal))
            return ToggleEngineMode(vesselIndex, partInstanceId);
        if (string.Equals(actionId, ActionToggleEngineAutoSwitch, StringComparison.Ordinal))
            return ToggleEngineAutoSwitch(vesselIndex, partInstanceId);

        // Wheel steering (plan 228)
        if (string.Equals(actionId, ActionToggleWheelSteering, StringComparison.Ordinal))
            return ToggleWheelSteeringEnabled(vesselIndex, partInstanceId);
        if (string.Equals(actionId, ActionToggleWheelSteerDirection, StringComparison.Ordinal))
            return ToggleWheelSteerDirection(vesselIndex, partInstanceId);

        // Light on/off (plan 121)
        if (string.Equals(actionId, ActionToggleLight, StringComparison.Ordinal))
            return SetLight(vesselIndex, partInstanceId, !IsLightOn(vesselIndex, partInstanceId));

        // Converter start / stop (plan 195; per module plan 208) and drill start / stop (plan 208)
        if (string.Equals(actionId, ActionToggleConverter, StringComparison.Ordinal))
            return SetConverter(vesselIndex, partInstanceId, !IsConverterOn(vesselIndex, partInstanceId));
        if (actionId.StartsWith(ActionToggleConverterPrefix, StringComparison.Ordinal))
        {
            if (!int.TryParse(actionId.Substring(ActionToggleConverterPrefix.Length), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var moduleIndex))
                return "unknown converter";
            return SetConverter(vesselIndex, partInstanceId, !IsConverterOn(vesselIndex, partInstanceId, moduleIndex), moduleIndex);
        }
        if (string.Equals(actionId, ActionToggleDrill, StringComparison.Ordinal))
            return SetDrill(vesselIndex, partInstanceId, !IsDrillOn(vesselIndex, partInstanceId));

        // Asteroid drill start / stop (plan 697)
        if (string.Equals(actionId, ActionToggleAsteroidDrill, StringComparison.Ordinal))
            return SetAsteroidDrill(vesselIndex, partInstanceId, !IsAsteroidDrillOn(vesselIndex, partInstanceId));

        // Orbital survey (plan 685)
        if (string.Equals(actionId, ActionSurvey, StringComparison.Ordinal))
            return PerformSurvey(vesselIndex, partInstanceId);

        // Plan 756: the head's name and type dialog (no dialog, nothing to ask: refused).
        if (string.Equals(actionId, ActionRenameVessel, StringComparison.Ordinal))
        {
            if (RenameVesselPrompt is null)
                return "no dialog to ask the name";
            RenameVesselPrompt(vesselIndex);
            return null;
        }

        // Probe hibernation (plan 197)
        if (string.Equals(actionId, ActionToggleHibernation, StringComparison.Ordinal))
            return SetHibernation(vesselIndex, partInstanceId, !IsHibernationOn(vesselIndex, partInstanceId));
        if (string.Equals(actionId, ActionToggleHibernateOnWarp, StringComparison.Ordinal))
            return SetHibernateOnWarp(vesselIndex, partInstanceId, !IsHibernateOnWarp(vesselIndex, partInstanceId));

        // GoEva: the crew member must be in this part.
        if (actionId.StartsWith(ActionGoEvaPrefix, StringComparison.Ordinal))
        {
            var crewName = actionId.Substring(ActionGoEvaPrefix.Length);
            if (vesselIndex >= World.Vessels.Count
                || !BuildPartCrew(World.Vessels[vesselIndex].Crew, partInstanceId).Contains(crewName))
                return "crew member not in this part";
            return GoEva(crewName);
        }

        // All remaining actions need a valid part
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        var entry = World.Vessels[vesselIndex];
        if (!HasPart(entry, partInstanceId))
            return "part not found";

        if (string.Equals(actionId, ActionShutdownEngine, StringComparison.Ordinal))
            return ShutdownEngine(vesselIndex, partInstanceId);

        // Plan 634: crossfeed through a decoupler or pylon
        if (string.Equals(actionId, ActionToggleCrossfeed, StringComparison.Ordinal))
            return ToggleCrossfeed(vesselIndex, partInstanceId);

        // ActivatePart
        if (string.Equals(actionId, ActionActivatePart, StringComparison.Ordinal))
        {
            return ActivateThisPart(vesselIndex, partInstanceId);
        }

        // DecoupleHere
        if (string.Equals(actionId, ActionDecoupleHere, StringComparison.Ordinal))
        {
            return DecoupleAtPart(vesselIndex, partInstanceId);
        }

        // Plan 1380: Control from here
        if (string.Equals(actionId, ActionControlFromHere, StringComparison.Ordinal))
        {
            if (vesselIndex != PrimaryVesselIndex)
                return ActionText.NotControlled;
            if (!DockingMagnet.IsDockingPort(PartNameOf(entry, partInstanceId)) && !IsCommandPartName(PartNameOf(entry, partInstanceId)))
                return "not a command part or docking port";
            World.SetControlPart(vesselIndex, partInstanceId);
            return null;
        }

        // UndockHere
        if (string.Equals(actionId, ActionUndockHere, StringComparison.Ordinal))
        {
            return UndockAtPart(vesselIndex, partInstanceId);
        }

        // Grabbing unit (plan 606)
        if (actionId is ActionGrappleRelease or ActionGrappleDecouple or ActionGrappleFreePivot)
            return ExecuteGrappleAction(vesselIndex, partInstanceId, actionId);

        var partName = PartNameOf(entry, partInstanceId);
        var isChute = _parachuteDataByPartName is not null && _parachuteDataByPartName.ContainsKey(partName);
        var isPanel = IsDeployablePanelName(partName);
        var isLeg = IsLegName(partName);

        if ((actionId == ActionParachuteDeploy || actionId == ActionParachuteCut || actionId == ActionChuteMode) && !isChute)
            return "not a parachute";
        if ((actionId == ActionDeployPanel || actionId == ActionRetractPanel) && !isPanel)
            return "not a deployable panel";
        if (actionId == ActionRetractPanel && !IsRetractablePanelName(partName))
            return "not retractable";
        if ((actionId == ActionDeployLeg || actionId == ActionRetractLeg) && !isLeg)
            return "not a landing leg";
        if (actionId == ActionRetractLeg && GearCarriesLoad(vesselIndex, partInstanceId))
            return Txt.Get("#PERI_act_carrying_load");
        if (string.Equals(actionId, ActionToggleAnimation, StringComparison.Ordinal))
        {
            if (!IsAnimateGenericToggleName(partName))
                return "nothing to open or close";
            var animOpen = DeployStateOf(entry, partInstanceId).Phase is DeployPhase.Extended or DeployPhase.Extending;
            if (animOpen && IsAnimateGenericOneShotName(partName))
                return Txt.Get("#PERI_act_already_played");
            return SetDeployState(vesselIndex, partInstanceId, extending: !animOpen);
        }
        if (actionId == ActionExtendLadder || actionId == ActionRetractLadder)
        {
            if (!IsRetractableLadderPart(partName))
                return "not a telescopic ladder";
            return SetDeployState(vesselIndex, partInstanceId, extending: actionId == ActionExtendLadder);
        }
        if (actionId == ActionDeployDrill || actionId == ActionRetractDrill)
        {
            if (!IsAnimationGroupDeployPart(partName))
                return "not a deployable drill";
            return SetDeployState(vesselIndex, partInstanceId, extending: actionId == ActionDeployDrill);
        }
        if (actionId == ActionDeployAntenna || actionId == ActionRetractAntenna)
        {
            if (!IsAntennaName(partName))
                return "not a deployable antenna";
            return SetDeployState(vesselIndex, partInstanceId, extending: actionId == ActionDeployAntenna);
        }

        if (actionId == ActionDeployRadiator || actionId == ActionRetractRadiator)
        {
            if (!IsRadiatorName(partName))
                return "not a deployable radiator";
            return SetDeployState(vesselIndex, partInstanceId, extending: actionId == ActionDeployRadiator);
        }

        // ParachuteDeploy
        if (string.Equals(actionId, ActionParachuteDeploy, StringComparison.Ordinal))
        {
            return DeployParachuteAtPart(vesselIndex, partInstanceId);
        }

        // ParachuteCut
        if (string.Equals(actionId, ActionParachuteCut, StringComparison.Ordinal))
        {
            return CutParachuteAtPart(vesselIndex, partInstanceId);
        }

        // Plan 693: the Deploy Mode; value 0 cycles, 1 to 3 sets When Safe / When Risky / Immediate.
        if (string.Equals(actionId, ActionChuteMode, StringComparison.Ordinal))
        {
            return value >= 1.0 && value <= 3.0
                ? SetChuteMode(vesselIndex, partInstanceId, (ChuteDeployMode)((int)value - 1))
                : SetChuteMode(vesselIndex, partInstanceId, null);
        }

        // DeployPanel / RetractPanel
        if (string.Equals(actionId, ActionDeployPanel, StringComparison.Ordinal))
        {
            return SetDeployState(vesselIndex, partInstanceId, extending: true);
        }
        if (string.Equals(actionId, ActionRetractPanel, StringComparison.Ordinal))
        {
            return SetDeployState(vesselIndex, partInstanceId, extending: false);
        }

        // DeployLeg / RetractLeg
        if (string.Equals(actionId, ActionDeployLeg, StringComparison.Ordinal))
        {
            return SetDeployState(vesselIndex, partInstanceId, extending: true);
        }
        if (string.Equals(actionId, ActionRetractLeg, StringComparison.Ordinal))
        {
            return SetDeployState(vesselIndex, partInstanceId, extending: false);
        }

        return $"unknown action: {actionId}";
    }

    // ── Block B1: shared per-part activation ─────────────────────────────────────────────

    /// <summary>
    /// Activate a single part without changing <see cref="CurrentStage"/>. Shared path used by
    /// both staging and the per-part action (plan 072b Block B1).
    /// </summary>
    /// <summary>
    /// Plan 401: <see cref="ActivateThisPart"/> for a list of engines, chutes and fairings of one vessel (staging): one copy of the activated set, one thruster recompute. A fairing
    /// that was not deployed yet takes its panels' mass with it, as the single path does.
    /// </summary>
    private void ActivatePartsTogether(int vesselIndex, List<(string Id, bool Fairing)> parts)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return;
        var activated = new HashSet<string>(World.Vessels[vesselIndex].ActivatedPartIds ?? new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var (id, fairing) in parts)
        {
            if (fairing && !activated.Contains(id))
                DropFairingMass(vesselIndex, id);
            activated.Add(id);
        }
        World.SetActivatedPartIds(vesselIndex, activated);
        if (vesselIndex == PrimaryVesselIndex)
            RecomputeThrusterFromActivated();
    }

    public string? ActivateThisPart(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        if (_partCatalogueByName is null)
            return "no part catalogue";

        var entry = World.Vessels[vesselIndex];
        var asmParts = entry.AssemblyParts;
        if (asmParts is null || asmParts.Count == 0)
            return "no parts";

        // Find the part
        CraftAssemblyPart? target = null;
        foreach (var p in asmParts)
        {
            if (string.Equals(p.PartInstanceId, partInstanceId, StringComparison.Ordinal))
            {
                target = p;
                break;
            }
        }
        if (target is null)
            return "part not found";

        var part = target.Value;
        var isEngine = IsEnginePart(part, _partCatalogueByName);
        var isParachute = _parachuteDataByPartName?.ContainsKey(part.PartName) ?? false;
        var isDecoupler = _decouplerPartNames?.Contains(part.PartName) ?? false;

        // Plan 131: a fairing is deployed once it is in the activated set (nothing else to start).
        var isFairing = part.Fairing is not null;

        if (isEngine || isParachute || isFairing)
        {
            // Add to activated set
            var activated = new HashSet<string>(
                entry.ActivatedPartIds ?? new HashSet<string>(StringComparer.Ordinal),
                StringComparer.Ordinal);
            // Plan 378: a closed fairing takes its panels' mass with it when it deploys.
            if (isFairing && !activated.Contains(partInstanceId))
                DropFairingMass(vesselIndex, partInstanceId);
            activated.Add(partInstanceId);
            World.SetActivatedPartIds(vesselIndex, activated);

            // If this is the controlled vessel, recompute the thruster
            if (vesselIndex == PrimaryVesselIndex)
                RecomputeThrusterFromActivated();
            return null;
        }
        if (isDecoupler)
            return DecoupleAtPart(vesselIndex, partInstanceId);
        // Plan 1534: the part's module lets go of named objects.
        if (_partCatalogueByName.TryGetValue(part.PartName, out var jettisonDef)
            && Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.ObjectJettisonOf(jettisonDef) is not null)
            return ReleaseObjects(vesselIndex, new[] { partInstanceId }) > 0 ? null : Txt.Get("#PERI_act_already_jettisoned");
        return Txt.Get("#PERI_act_nothing_to_activate");
    }

    /// <summary>
    /// Plan 370: shut an engine down by taking it out of the activated set, the state staging, thrust, the burning set and the effects all read.
    /// Activating it again (<see cref="ActivateThisPart"/>) relights it; a jet that has flamed out still needs air (plan 369).
    /// </summary>
    public string? ShutdownEngine(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        var entry = World.Vessels[vesselIndex];
        if (entry.ActivatedPartIds is not { } current || !current.Contains(partInstanceId))
            return Txt.Get("#PERI_act_not_running");
        if (!IsEnginePartByName(PartNameOf(entry, partInstanceId), partInstanceId))
            return "not an engine";
        if (!EngineAllowsShutdown(PartNameOf(entry, partInstanceId), partInstanceId, entry))
            return Txt.Get("#PERI_act_cannot_shut_down");
        var activated = new HashSet<string>(current, StringComparer.Ordinal);
        activated.Remove(partInstanceId);
        World.SetActivatedPartIds(vesselIndex, activated);
        if (vesselIndex == PrimaryVesselIndex)
            RecomputeThrusterFromActivated();
        return null;
    }

    // ── Thrust limit helpers ─────────────────────────────────────────────────────────────

    /// <summary>Set the thrust limit for one engine. Returns null on success.</summary>
    private string? SetThrustLimit(int vesselIndex, string partInstanceId, double limit)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";

        var entry = World.Vessels[vesselIndex];
        if (!HasPart(entry, partInstanceId))
            return "part not found";
        if (!IsEnginePartByName(entry, partInstanceId))
            return "not an engine";

        var dict = new Dictionary<string, double>(
            entry.ThrustLimits ?? new Dictionary<string, double>(StringComparer.Ordinal),
            StringComparer.Ordinal);

        if (System.Math.Abs(limit - 1.0) < 1e-12)
            dict.Remove(partInstanceId); // default is 1.0, no need to store
        else
            dict[partInstanceId] = limit;

        World.SetThrustLimits(vesselIndex, dict.Count > 0 ? dict : null);

        // Recompute thruster to apply the new limit
        if (vesselIndex == PrimaryVesselIndex)
            RecomputeThrusterFromActivated();

        return null;
    }

    // ── Engine mode helpers (plan 092) ───────────────────────────────────────────────────

    private bool TryGetMultiMode(WorldVessel entry, string partInstanceId, out MultiModeSpec? mode)
    {
        mode = null;
        if (_partCatalogueByName is null || entry.AssemblyParts is null)
            return false;
        foreach (var p in entry.AssemblyParts)
        {
            if (!string.Equals(p.PartInstanceId, partInstanceId, StringComparison.Ordinal))
                continue;
            return p.PartName is not null && _partCatalogueByName.TryGetValue(p.PartName, out var def)
                   && EngineModes.ListModes(def).Count == 2 && EngineModes.TryReadMultiMode(def, out mode);
        }
        return false;
    }

    /// <summary>Switch one multi-mode engine to its other mode. Throttle is kept (carryOverThrottle). Null on success.</summary>
    private string? ToggleEngineMode(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        var entry = World.Vessels[vesselIndex];
        if (!TryGetMultiMode(entry, partInstanceId, out _))
            return "not a multi-mode engine";
        return SetEngineMode(vesselIndex, partInstanceId, !ActiveEngines.IsSecondary(entry.EngineModes, partInstanceId));
    }

    /// <summary>
    /// Set a multi-mode engine's mode (true = secondary) and rebuild thrust like a thrust-limit change does.
    /// The map stays sparse: only secondary entries are stored. Null on success.
    /// </summary>
    private string? SetEngineMode(int vesselIndex, string partInstanceId, bool secondary)
    {
        var entry = World.Vessels[vesselIndex];
        var dict = new Dictionary<string, bool>(
            entry.EngineModes ?? new Dictionary<string, bool>(StringComparer.Ordinal), StringComparer.Ordinal);
        if (secondary)
            dict[partInstanceId] = true;
        else
            dict.Remove(partInstanceId);
        World.SetEngineModes(vesselIndex, dict.Count > 0 ? dict : null);
        if (vesselIndex == PrimaryVesselIndex)
            RecomputeThrusterFromActivated();
        return null;
    }

    private string? ToggleEngineAutoSwitch(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        var entry = World.Vessels[vesselIndex];
        if (!TryGetMultiMode(entry, partInstanceId, out var mode) || mode is null)
            return "not a multi-mode engine";
        if (!mode.AutoSwitchAvailable)
            return Txt.Get("#PERI_act_autoswitch_unavailable");
        var now = EngineModes.IsAutoSwitchOn(mode, entry.EngineAutoSwitch, partInstanceId);
        var dict = new Dictionary<string, bool>(
            entry.EngineAutoSwitch ?? new Dictionary<string, bool>(StringComparer.Ordinal), StringComparer.Ordinal);
        dict[partInstanceId] = !now;
        World.SetEngineAutoSwitch(vesselIndex, dict);
        return null;
    }

    /// <summary>
    /// Whether a multi-mode engine's auto-switch is on (plan 092); null when the part is not a two-mode engine or
    /// does not offer auto-switch.
    /// </summary>
    public bool? EngineAutoSwitchState(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return null;
        var entry = World.Vessels[vesselIndex];
        if (!TryGetMultiMode(entry, partInstanceId, out var mode) || mode is null || !mode.AutoSwitchAvailable)
            return null;
        return EngineModes.IsAutoSwitchOn(mode, entry.EngineAutoSwitch, partInstanceId);
    }

    /// <summary>Whether an engine part runs its secondary mode (plan 092).</summary>
    public bool IsEngineSecondaryMode(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count
        && ActiveEngines.IsSecondary(World.Vessels[vesselIndex].EngineModes, partInstanceId);

    /// <summary>
    /// Get the thrust limit for an engine part. Returns 1.0 when no limit is set.
    /// </summary>
    public double GetThrustLimit(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return 1.0;
        var entry = World.Vessels[vesselIndex];
        if (entry.ThrustLimits is { } limits && limits.TryGetValue(partInstanceId, out var l))
            return l;
        return 1.0;
    }

    // ── Decouple / undock helpers ────────────────────────────────────────────────────────

    /// <summary>Decouple at a single decoupler part. Returns null on success.</summary>
    private string? DecoupleAtPart(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        if (_decouplerPartNames is null)
            return "no decoupler data";
        var partName = PartNameOf(World.Vessels[vesselIndex], partInstanceId);
        if (partName.Length == 0)
            return "part not found";
        if (!_decouplerPartNames.Contains(partName))
            return "not a decoupler";
        NoteDecouplersFiring(vesselIndex, new[] { partInstanceId });
        return SplitAtParts(vesselIndex, new[] { partInstanceId }, withEjection: true);
    }

    /// <summary>
    /// Plan 747: for each decoupler among <paramref name="cutPartIds"/>, the edges to cut so the part at its explosive node (with everything beyond) leaves
    /// and the decoupler stays: an explosive node that holds a child gives a cut at that child (the decoupler may be the root); one that faces the parent, or
    /// names no node, gets no entry (the decoupler leaves with its subtree, the long-standing cut at its parent edge). An omni decoupler cuts every edge. Null when no entry.
    /// </summary>
    public static Dictionary<string, DecouplerCut>? ExplosiveCuts(IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyCollection<string> cutPartIds, IReadOnlyDictionary<string, PartDefinition> catalogue)
    {
        Dictionary<string, DecouplerCut>? result = null;
        foreach (var id in cutPartIds)
        {
            CraftAssemblyPart? found = null;
            foreach (var p in parts)
                if (string.Equals(p.PartInstanceId, id, StringComparison.Ordinal)) { found = p; break; }
            if (found is not { } part || !catalogue.TryGetValue(part.PartName, out var def))
                continue;
            var (nodeId, omni) = DecouplerEjection.CutSpec(def);
            var children = new List<string>();
            foreach (var q in parts)
            {
                if (!string.Equals(q.ParentInstanceId, id, StringComparison.Ordinal))
                    continue;
                if (omni)
                {
                    children.Add(q.PartInstanceId);
                    continue;
                }
                if (nodeId is null || part.AttachLinks is null)
                    continue;
                var key = CraftAssembly.ToDefinitionNodeKey(nodeId, surface: false);
                foreach (var link in part.AttachLinks)
                    if (string.Equals(link.NodeKey, key, StringComparison.Ordinal)
                        && string.Equals(link.OtherInstanceId, q.PartInstanceId, StringComparison.Ordinal))
                        children.Add(q.PartInstanceId);
            }
            if (omni)
                (result ??= new Dictionary<string, DecouplerCut>(StringComparer.Ordinal))[id] = new DecouplerCut(children, CutParentEdge: true);
            else if (children.Count > 0)
                (result ??= new Dictionary<string, DecouplerCut>(StringComparer.Ordinal))[id] = new DecouplerCut(children, CutParentEdge: false);
        }
        return result;
    }

    /// <summary>
    /// Cut the vessel tree at each part's parent edge in one split, the way a stage fires all its
    /// decouplers together (plan 072b Block B1: staging and "decouple here" share this path).
    /// Returns null on success.
    /// </summary>
    /// <param name="pieceNameByCutPartId">Plan 094: non-null for an undock; see <see cref="World.World.DecouplerSplit"/>.</param>
    internal string? SplitAtParts(int vesselIndex, IReadOnlyCollection<string> cutPartIds, bool withEjection,
        IReadOnlyDictionary<string, string>? pieceNameByCutPartId = null)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        var entry = World.Vessels[vesselIndex];
        if (entry.AssemblyParts is null || entry.AssemblyParts.Count < 2)
            return Txt.Get("#PERI_act_not_enough_parts");
        if (cutPartIds.Count == 0)
            return Txt.Get("#PERI_act_nothing_to_cut");

        // Each decoupler's ejection push, from its part definition.
        Dictionary<string, double>? ejection = null;
        if (withEjection && _partCatalogueByName is not null)
        {
            ejection = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var id in cutPartIds)
            {
                if (_partCatalogueByName.TryGetValue(PartNameOf(entry, id), out var decDef))
                {
                    var j = DecouplerEjection.ImpulseNewtonSeconds(decDef);
                    if (j > 0)
                        ejection[id] = j;
                }
            }
        }

        // Plan 1380: an undock pushes the halves apart along the port's axis with the port's own ejection impulse, equal and opposite.
        Dictionary<string, Periapsis.Sim.Math.Vec3>? ejectionAxis = null;
        if (pieceNameByCutPartId is not null && _partCatalogueByName is not null)
        {
            ejection = new Dictionary<string, double>(StringComparer.Ordinal);
            ejectionAxis = new Dictionary<string, Periapsis.Sim.Math.Vec3>(StringComparer.Ordinal);
            foreach (var id in cutPartIds)
            {
                foreach (var p in entry.AssemblyParts)
                {
                    if (!string.Equals(p.PartInstanceId, id, StringComparison.Ordinal))
                        continue;
                    if (p.PartName is { } pn && _partCatalogueByName.TryGetValue(pn, out var portDef)
                        && DecouplerEjection.UndockImpulseNewtonSeconds(portDef) is var jp && jp > 0)
                    {
                        ejection[id] = jp;
                        ejectionAxis[id] = p.LocalPose.Rotation.Rotate(Periapsis.Sim.Math.Vec3.UnitY);
                    }
                    break;
                }
            }
        }

        // Plan 747: a decoupler cuts at its explosive node, root or not.
        Dictionary<string, DecouplerCut>? cuts = null;
        if (withEjection && pieceNameByCutPartId is null && _partCatalogueByName is not null)
        {
            cuts = ExplosiveCuts(entry.AssemblyParts, cutPartIds, _partCatalogueByName);
            if (cuts is not null && ejection is not null)
                foreach (var (decId, cut) in cuts)
                    if (ejection.TryGetValue(decId, out var jd))
                        foreach (var childId in cut.ChildIds)
                            ejection[childId] = jd; // the piece that leaves is the child's; the decoupler stays
        }

        // Plan 1070: a capsule whose decoupler lets go of what hangs under it sheds its cradle as a debris vessel of its own, before the split reads the masses.
        SyncSplitAttitude(vesselIndex);
        var cradleIndex = cuts is not null ? ReleaseCradles(vesselIndex, cuts) : -1;

        var lapSp = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        var stagingDryMass = BuildDryMassByInstanceId();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("split.dry-mass", ref lapSp);

        // The split places both pieces, and gives the debris its attitude, from the world
        // record's attitude. Sync the live attitude first, as TryDockWithTarget does.
        SyncSplitAttitude(vesselIndex);
        SyncThrottleToWorld(vesselIndex); // plan 677: a piece with a lit engine keeps burning at the throttle it was left at
        var pieces = World.DecouplerSplit(vesselIndex, cutPartIds,
            ejectionImpulseByDecouplerId: ejection,
            dryMassByPartId: stagingDryMass,
            pieceNameByCutPartId: pieceNameByCutPartId,
            angularVelocityBody: vesselIndex == PrimaryVesselIndex ? AngularVelocity : null, // plan 608: the debris keeps the turning rate
            partExtentsByPartName: _partExtentsByPartName, // plan 639: the push's turn uses the piece's real inertia
            cutByDecouplerId: cuts,
            ejectionAxisAssemblyById: ejectionAxis);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("split.world-split", ref lapSp);
        if (cradleIndex >= 0 && vesselIndex == PrimaryVesselIndex)
            RecordSeparatingPieces(cradleIndex); // plan 1070: the cradle is clear of the capsule as a stage piece is
        if (pieces == 0)
            return Txt.Get("#PERI_act_nothing_separated");

        // Plan 078, decision 1: a piece made of launch clamps alone is a ground fixture from this moment.
        MarkClampFixtures(World.Vessels.Count - pieces);
        ClassifyNewPieces(World.Vessels.Count - pieces); // plan 626: a piece with no pod or core is debris
        ConvertReleasedRocks(World.Vessels.Count - pieces); // plan 697: a piece that is only a held asteroid is an asteroid again
        if (vesselIndex == PrimaryVesselIndex)
            RecordSeparatingPieces(World.Vessels.Count - pieces);

        // Rebuild flight state from the new (re-anchored) vessel
        if (vesselIndex == PrimaryVesselIndex && _flight is { Mode: FlightMode.Physics } fs)
        {
            var body = FindBody(World, fs.DominantBodyId);
            var newVessel = World.Vessels[vesselIndex].Vessel;
            var mass = PrimaryInventory?.TotalMassKg ?? 1.0;
            var newPhys = PhysicsState.FromRails(newVessel, body.Mu, mass);
            // Plan 105: a landed craft stands still on the ground. The re-anchored record can carry a stale
            // orbital velocity (a clamp release on a non-rotating body read 2,426 m/s), which the old landed hold
            // overwrote at once, but the ground-contact path integrates from it, so a craft with any wheel or leg
            // part left the pad as a satellite.
            if (IsLanded && newPhys.Position.SqrMagnitude > 0)
                newPhys = newPhys with { Velocity = Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(newPhys.Position, body.RotationPeriod) };
            _flight = FlightSession.FromPhysics(newPhys, fs.Policy, fs.Name)
                .WithAttitude(fs.Attitude ?? _attitude);
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("split.flight-rebuild", ref lapSp);
        RecomputeThrusterFromActivated();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("split.recompute-thruster", ref lapSp);
        return null;
    }

    /// <summary>
    /// Plan 2149: writes the attitude the split reads into the vessel's world record. The controlled vessel's is the live one; any other vessel (a landed craft
    /// a mod's detach cuts a part from, while a person on foot is the controlled one) keeps its own, where it stands now. Before this every split wrote the
    /// controlled vessel's attitude into the vessel it cut, so a craft turned to the person's attitude (89.7 degrees on its side, measured) and its debris with it.
    /// </summary>
    private void SyncSplitAttitude(int vesselIndex)
    {
        if (vesselIndex == PrimaryVesselIndex)
        {
            World.SetAttitude(vesselIndex, EffectiveAttitude);
            return;
        }
        var entry = World.Vessels[vesselIndex];
        World.SetAttitude(vesselIndex, PoseNow(vesselIndex, FindBody(World, entry.Vessel.DominantBodyId)).Attitude);
    }

    /// <summary>
    /// Undock at a docking port (plan 072b). Docking parents the captured port to the host port
    /// (<see cref="DockingMagnet.MergeTargetIntoHost"/>), so the docked joint is the edge between
    /// two ports: cut it whichever side was clicked. Returns null on success.
    /// </summary>
    private string? UndockAtPart(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        var entry = World.Vessels[vesselIndex];
        var parts = entry.AssemblyParts;
        if (parts is null)
            return "part not found";

        CraftAssemblyPart? port = null;
        foreach (var p in parts)
        {
            if (string.Equals(p.PartInstanceId, partInstanceId, StringComparison.Ordinal))
            {
                port = p;
                break;
            }
        }
        if (port is null)
            return "part not found";
        if (!DockingMagnet.IsDockingPort(port.Value.PartName))
            return "not a docking port";

        var cutId = DockedCutId(entry, port.Value);
        if (cutId is null)
            return Txt.Get("#PERI_act_not_docked");

        // Plan 094: the piece that leaves holds the cut part, and takes the name its port arrived with.
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (entry.DockedNames is { } docked && docked.TryGetValue(cutId, out var recorded))
            names[cutId] = recorded;
        var before = World.Vessels.Count;
        var error = SplitAtParts(vesselIndex, new[] { cutId }, withEjection: false, pieceNameByCutPartId: names);
        // Plan 1407: the halves start with their ports face to face, inside the magnet's capture range, so without a hold the
        // next step pulled them back together and the undock looked like it did nothing. The hold ends when the ports clear the pull range.
        if (error is null && World.Vessels.Count > before)
            _undockHoldIndices.UnionWith(Enumerable.Range(before, World.Vessels.Count - before));
        if (error is null)
        {
            LockRevertIfControlled(vesselIndex); // plan 2301: an undock of the controlled vessel is a switch for the revert lock
            NoteDockingSound(DockingSoundKind.Undock, partInstanceId); // plan 1459
        }
        return error;
    }

    /// <summary>Plan 1407: vessels that just undocked from the primary; the docking magnet leaves them alone until they are out of its range.</summary>
    private readonly HashSet<int> _undockHoldIndices = new();

    /// <summary>Plan 1380: a part that has a command module (a pod or a probe core).</summary>
    private bool IsCommandPartName(string? partName) =>
        partName is not null && _partCatalogueByName is not null
        && _partCatalogueByName.TryGetValue(partName, out var def) && CommandModuleData.HasCommandModule(def);

    /// <summary>The part whose parent edge is the docked joint at this port, or null when undocked.</summary>
    private static string? DockedCutId(WorldVessel entry, CraftAssemblyPart port)
    {
        if (entry.AssemblyParts is null)
            return null;
        var parentId = port.ParentInstanceId;
        if (!string.IsNullOrEmpty(parentId) && DockingMagnet.IsDockingPort(PartNameOf(entry, parentId!)))
            return port.PartInstanceId;
        foreach (var p in entry.AssemblyParts)
        {
            if (string.Equals(p.ParentInstanceId, port.PartInstanceId, StringComparison.Ordinal)
                && DockingMagnet.IsDockingPort(p.PartName))
                return p.PartInstanceId;
        }
        return null;
    }

    // ── Parachute helpers ────────────────────────────────────────────────────────────────

    /// <summary>Arm a parachute by adding its part id to the activated set.</summary>
    private string? DeployParachuteAtPart(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";

        var entry = World.Vessels[vesselIndex];
        if (!HasPart(entry, partInstanceId))
            return "part not found";

        // Add to activated set — ParachuteState.Step will transition from Stowed to Armed
        var activated = new HashSet<string>(
            entry.ActivatedPartIds ?? new HashSet<string>(StringComparer.Ordinal),
            StringComparer.Ordinal);
        activated.Add(partInstanceId);
        World.SetActivatedPartIds(vesselIndex, activated);

        // Plan 119 §6: a hand deploy is the player's risk. It opens as soon as the pressure allows, without the
        // safe-open wait that staging gets, so mark the chute Armed and Forced.
        var phase = entry.ParachuteStates is { } known && known.TryGetValue(partInstanceId, out var current)
            ? current.Phase : ParachutePhase.Stowed;
        if (phase is ParachutePhase.Stowed or ParachutePhase.Armed)
        {
            var forced = entry.ParachuteStates is { } existing
                ? new Dictionary<string, ParachuteState>(existing, StringComparer.Ordinal)
                : new Dictionary<string, ParachuteState>(StringComparer.Ordinal);
            forced[partInstanceId] = new ParachuteState(ParachutePhase.Armed, 0.0, Forced: true,
                Mode: entry.ParachuteStates is { } kept && kept.TryGetValue(partInstanceId, out var keptState) ? keptState.Mode : ChuteDeployMode.WhenSafe);
            World.SetParachuteStates(vesselIndex, forced);
        }
        return null;
    }

    /// <summary>
    /// Plan 693: set a chute's Deploy Mode, or cycle it when <paramref name="mode"/> is null. A chute that has no state yet gets one
    /// (stowed, the chosen mode). Returns null on success.
    /// </summary>
    private string? SetChuteMode(int vesselIndex, string partInstanceId, ChuteDeployMode? mode)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        var entry = World.Vessels[vesselIndex];
        if (!HasPart(entry, partInstanceId))
            return "part not found";
        var next = entry.ParachuteStates is { } existing
            ? new Dictionary<string, ParachuteState>(existing, StringComparer.Ordinal)
            : new Dictionary<string, ParachuteState>(StringComparer.Ordinal);
        next.TryGetValue(partInstanceId, out var state);
        if (state.IsOpen)
            return Txt.Get("#PERI_act_already_deployed");
        next[partInstanceId] = state with { Mode = mode ?? ParachuteSafety.NextMode(state.Mode) };
        World.SetParachuteStates(vesselIndex, next);
        return null;
    }

    /// <summary>Plan 693: a chute's stored state (phase, Deploy Mode, last evaluated safety), or null when the part has none.</summary>
    public ParachuteState? ChuteStateOf(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count && World.Vessels[vesselIndex].ParachuteStates is { } states
            && states.TryGetValue(partInstanceId, out var state) ? state : null;

    /// <summary>Cut a parachute canopy.</summary>
    private string? CutParachuteAtPart(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";

        var entry = World.Vessels[vesselIndex];
        var chutes = entry.ParachuteStates;
        if (chutes is null || !chutes.TryGetValue(partInstanceId, out var ps))
            return "no parachute state";

        var cut = ps.ManualCut();
        var newChutes = new Dictionary<string, ParachuteState>(chutes, StringComparer.Ordinal)
        {
            [partInstanceId] = cut
        };
        World.SetParachuteStates(vesselIndex, newChutes);
        return null;
    }

    // ── Deploy state helpers ─────────────────────────────────────────────────────────────

    /// <summary>Begin extending or retracting a deployable part.</summary>
    private string? SetDeployState(int vesselIndex, string partInstanceId, bool extending)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";

        var entry = World.Vessels[vesselIndex];
        if (!HasPart(entry, partInstanceId))
            return "part not found";

        if (IsBroken(entry, partInstanceId))
            return Txt.Get("#PERI_act_broken");

        var current = DeployStateOf(entry, partInstanceId);

        var next = extending ? current.BeginExtend() : current.BeginRetract();

        var newStates = new Dictionary<string, DeployState>(
            entry.DeployStates ?? new Dictionary<string, DeployState>(StringComparer.Ordinal),
            StringComparer.Ordinal)
        {
            [partInstanceId] = next
        };
        World.SetDeployStates(vesselIndex, newStates);
        return null;
    }

    /// <summary>Toggle all landing legs between Extended and Retracted.</summary>
    private string? ToggleAllGear(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "invalid vessel";
        if (_wheelsByPartName is null)
            return "no wheel data";

        var entry = World.Vessels[vesselIndex];
        var asmParts = entry.AssemblyParts;
        if (asmParts is null || asmParts.Count == 0)
            return "no parts";

        // Find all leg parts
        var legIds = new List<string>();
        foreach (var part in asmParts)
        {
            if (part.PartName is not null
                && _wheelsByPartName.TryGetValue(part.PartName, out var spec)
                && (spec.Kind == WheelKind.Leg || spec.Deployable))
            {
                legIds.Add(part.PartInstanceId);
            }
        }

        if (legIds.Count == 0)
            return "no landing legs";

        return ToggleLegs(vesselIndex, legIds).Refusal;
    }

    /// <summary>
    /// Switch the given legs and gear together (plan 340's rule, shared by the G key and the Gear group, plan 375): if any is up (retracted or
    /// retracting) lower them all, only when all are down (or going down) raise them all. Lowering first is the safe direction, and with legs
    /// starting up and gear down (<see cref="CraftDeployStates.LaunchDefault"/>) the old "any extended: retract all" made G try to raise loaded
    /// gear on the runway and do nothing. Returns whether they are going down and a refusal (raising loaded gear) or null.
    /// </summary>
    private (bool Lowering, string? Refusal) ToggleLegs(int vesselIndex, IReadOnlyList<string> legIds)
    {
        var entry = World.Vessels[vesselIndex];
        // Plan 430: broken legs and gear stay as they are.
        if (entry.BrokenParts is { Count: > 0 })
        {
            legIds = legIds.Where(id => !IsBroken(entry, id)).ToList();
            if (legIds.Count == 0)
                return (true, "gear is broken");
        }
        var anyUp = false;
        foreach (var id in legIds)
        {
            var phase = DeployStateOf(entry, id).Phase;
            if (phase is DeployPhase.Retracted or DeployPhase.Retracting)
            {
                anyUp = true;
                break;
            }
        }
        var anyExtended = !anyUp;

        if (anyExtended)
        {
            foreach (var id in legIds)
            {
                if (GearCarriesLoad(vesselIndex, id))
                    return (true, "gear is carrying load");
            }
        }

        var newStates = new Dictionary<string, DeployState>(
            entry.DeployStates ?? new Dictionary<string, DeployState>(StringComparer.Ordinal),
            StringComparer.Ordinal);

        foreach (var id in legIds)
        {
            var current = newStates.TryGetValue(id, out var d)
                ? d
                : DeployStateOf(entry, id);
            newStates[id] = anyExtended ? current.BeginRetract() : current.BeginExtend();
        }

        World.SetDeployStates(vesselIndex, newStates);
        return (!anyExtended, null);
    }

    // ── Private helpers ──────────────────────────────────────────────────────────────────

    private static string PartNameOf(WorldVessel entry, string partInstanceId)
    {
        if (entry.AssemblyParts is null)
            return string.Empty;
        foreach (var p in entry.AssemblyParts)
        {
            if (string.Equals(p.PartInstanceId, partInstanceId, StringComparison.Ordinal))
                return p.PartName ?? string.Empty;
        }
        return string.Empty;
    }

    private bool IsDeployablePanelName(string partName) =>
        _solarPanelsByPartName is not null
        && _solarPanelsByPartName.TryGetValue(partName, out var solar)
        && solar.IsDeployable;

    private bool IsRetractablePanelName(string partName) =>
        _solarPanelsByPartName is not null
        && _solarPanelsByPartName.TryGetValue(partName, out var solar)
        && solar.IsRetractable;

    private bool IsAntennaName(string partName) =>
        _partCatalogueByName is not null
        && _partCatalogueByName.TryGetValue(partName, out var def)
        && PartStagingEligibility.IsDeployableAntenna(def);

    /// <summary>
    /// Plan 1571: true when the part's antenna works only while the part is deployed: a stock deployable antenna, or a mod part whose transmitter is tied to its deploy clip
    /// (<c>DeployFxModules</c> beside a module that drives the animation, such as DMagic's SIGINT dish). The deploy toggle itself stays with <see cref="IsAntennaName"/>.
    /// </summary>
    private bool IsDeployGatedAntenna(string partName) =>
        IsAntennaName(partName)
        || _partCatalogueByName is not null
        && _partCatalogueByName.TryGetValue(partName, out var def)
        && Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.TransmitterFollowsPartAnimation(def);

    /// <summary>True when the part carries a <c>ModuleAnimateGeneric</c> block (plan 193).</summary>
    private bool IsAnimateGenericName(string partName) =>
        _partCatalogueByName is not null
        && _partCatalogueByName.TryGetValue(partName, out var def)
        && AnimateGenericDeploy.HasModule(def);

    /// <summary>True when the part opens and closes by a toggle: the rule of <see cref="AnimateGenericDeploy.IsToggleable"/>.</summary>
    private bool IsAnimateGenericToggleName(string partName)
    {
        if (_partCatalogueByName is null || !_partCatalogueByName.TryGetValue(partName, out var def))
            return false;
        if (AnimateGenericDeploy.IsArmable(def))
            return true; // plan 531: the claw's Arm / Disarm toggle
        PartDragCubes? cubes = null;
        _dragCubesByPartName?.TryGetValue(partName, out cubes);
        return AnimateGenericDeploy.IsToggleable(def, cubes);
    }

    private bool IsAnimateGenericOneShotName(string partName) =>
        _partCatalogueByName is not null
        && _partCatalogueByName.TryGetValue(partName, out var def)
        && AnimateGenericDeploy.IsOneShot(def);

    private bool IsRadiatorName(string partName) =>
        _partCatalogueByName is not null
        && _partCatalogueByName.TryGetValue(partName, out var def)
        && PartStagingEligibility.IsDeployableRadiator(def);

    /// <summary>
    /// True when this leg/gear part is a ground-contact element carrying load right now (plan 072c) and the craft has no
    /// hull to fall back on. Plan 072c refused to retract loaded gear because the craft was then left to the legacy
    /// surface hold, which stands it nose-up (a plane on the runway ended 7.8 m up on its tail). Since plans 105/106 the
    /// hull holds the craft, so retracting loaded gear is a belly landing; only a craft without hull points still refuses.
    /// </summary>
    private bool GearCarriesLoad(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex != PrimaryVesselIndex || _wheelParts is not { } wheels || _contactStates is not { } states)
            return false;
        if (HullPointCount > 0)
            return false;
        for (var i = 0; i < wheels.Count && i < states.Length; i++)
        {
            if (string.Equals(wheels[i].PartInstanceId, partInstanceId, StringComparison.Ordinal))
                return states[i].InContact && states[i].LoadNewtons > 0;
        }
        return false;
    }

    private bool IsLegName(string partName) =>
        _wheelsByPartName is not null
        && _wheelsByPartName.TryGetValue(partName, out var wheel)
        && (wheel.Kind == WheelKind.Leg || wheel.Deployable);

    /// <summary>
    /// A part's deploy state with the launch default when none is stored: landing legs and
    /// panels start retracted, wheeled gear extended (<see cref="CraftDeployStates.LaunchDefault"/>).
    /// </summary>
    public DeployState DeployStateOf(WorldVessel entry, string partInstanceId)
    {
        if (entry.DeployStates is { } ds && ds.TryGetValue(partInstanceId, out var d))
            return d;
        var partName = PartNameOf(entry, partInstanceId);
        return IsLegName(partName)
            ? CraftDeployStates.LaunchDefault(_wheelsByPartName![partName])
            : new DeployState(DeployPhase.Retracted, 0.0);
    }

    private static bool HasPart(WorldVessel entry, string partInstanceId)
    {
        if (entry.AssemblyParts is null)
            return false;
        foreach (var p in entry.AssemblyParts)
        {
            if (string.Equals(p.PartInstanceId, partInstanceId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>Plan 411: the engine cfg's <c>allowShutdown</c> (default true); false for a solid booster.</summary>
    private bool EngineAllowsShutdown(string? partName, string partInstanceId, WorldVessel entry) =>
        !EngineSpecOf(partName, partInstanceId, entry, out var spec) || spec.AllowShutdown;

    /// <summary>Plan 411: the engine cfg's <c>throttleLocked</c>; true for a solid booster (the throttle never moves it).</summary>
    private bool EngineThrottleLocked(string? partName, string partInstanceId, WorldVessel entry) =>
        EngineSpecOf(partName, partInstanceId, entry, out var spec) && spec.ThrottleLocked;

    /// <summary>
    /// The engine of the part instance's selected mode (plan 2332 L: a supplied DLL engine's state too, see <see cref="DemoEngineModule.TryParseEngine"/>).
    /// </summary>
    private bool EngineSpecOf(string? partName, string partInstanceId, WorldVessel entry, out StockEngineSpec spec)
    {
        spec = null!;
        if (_partCatalogueByName is null || string.IsNullOrEmpty(partName) || !_partCatalogueByName.TryGetValue(partName, out var def))
            return false;
        if (!DemoEngineModule.TryParseEngine(def, partInstanceId, ActiveEngines.IsSecondary(entry.EngineModes, partInstanceId), out var parsed) || parsed is null)
            return false;
        spec = parsed;
        return true;
    }

    /// <summary>
    /// Plan 2332 (L): whether a part instance is an engine: a stock engine, or a DLL engine the provider supplies to it (as the session's
    /// <c>IsEnginePart</c> counts it, plan 2332 G). Without the supplied engine the part window offers no shutdown, throttle or activation for it.
    /// </summary>
    private bool IsEnginePartByName(string partName, string partInstanceId)
    {
        if (_partCatalogueByName is null || string.IsNullOrEmpty(partName) || !_partCatalogueByName.TryGetValue(partName, out var def))
            return false;
        if (DemoEngineModule.TryParseEngine(def, partInstanceId, false, out var engine) && engine is not null && engine.VacuumIspSeconds > 0)
            return true;
        return DemoEngineModule.TryFindOnPart(def, out var demoSpec) && demoSpec.IspSeconds > 0;
    }

    private bool IsEnginePartByName(string partName)
    {
        if (_partCatalogueByName is null || string.IsNullOrEmpty(partName))
            return false;
        if (!_partCatalogueByName.TryGetValue(partName, out var def))
            return false;
        if (DemoEngineModule.TryParseDefinitionEngine(def, false, out var stockSpec) && stockSpec is not null // plan 2361 (C): a supplied DLL engine too
            && stockSpec.VacuumIspSeconds > 0)
            return true;
        if (DemoEngineModule.TryFindOnPart(def, out var demoSpec) && demoSpec.IspSeconds > 0)
            return true;
        return false;
    }

    private bool IsEnginePartByName(WorldVessel entry, string partInstanceId)
    {
        if (entry.AssemblyParts is null || _partCatalogueByName is null)
            return false;
        foreach (var p in entry.AssemblyParts)
        {
            if (!string.Equals(p.PartInstanceId, partInstanceId, StringComparison.Ordinal))
                continue;
            return IsEnginePartByName(p.PartName ?? "");
        }
        return false;
    }
}
