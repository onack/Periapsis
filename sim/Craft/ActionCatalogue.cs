// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Craft;

/// <summary>What a catalogued action does when its group is triggered (plan 375). The flight session implements each kind once.</summary>
public enum PartActionKind
{
    /// <summary>Start an engine.</summary>
    EngineActivate,
    /// <summary>Stop an engine.</summary>
    EngineShutdown,
    /// <summary>Flip an engine on or off.</summary>
    EngineToggle,
    /// <summary>Switch a multi-mode engine's mode.</summary>
    EngineMode,
    /// <summary>Decouple at the part.</summary>
    Decouple,
    /// <summary>Open a parachute.</summary>
    ParachuteDeploy,
    /// <summary>Cut a parachute.</summary>
    ParachuteCut,
    /// <summary>Flip a panel, antenna or radiator between extended and retracted.</summary>
    DeployToggle,
    /// <summary>Extend a panel, antenna or radiator.</summary>
    DeployExtend,
    /// <summary>Retract a panel, antenna or radiator.</summary>
    DeployRetract,
    /// <summary>Open or close an animated part (a bay, a shield).</summary>
    AnimationToggle,
    /// <summary>Extend or retract a telescopic ladder.</summary>
    LadderToggle,
    /// <summary>Deploy or retract a surface drill.</summary>
    DrillDeployToggle,
    /// <summary>Switch a light.</summary>
    Light,
    /// <summary>Lower or raise a leg or gear.</summary>
    GearToggle,
    /// <summary>A wheel's brake (follows the Brakes input).</summary>
    WheelBrake,
    /// <summary>An airbrake (follows the Brakes input).</summary>
    AirBrake,
    /// <summary>Start or stop a converter.</summary>
    ConverterToggle,
    /// <summary>Hibernate or wake a probe core.</summary>
    HibernateToggle,
    /// <summary>Undock at a docking port.</summary>
    Undock,
    /// <summary>Run a science experiment (plan 405).</summary>
    ExperimentRun,
    /// <summary>Reset a science experiment (plan 405).</summary>
    ExperimentReset,
    /// <summary>A science container's collect-all (plan 405; a person outside does it).</summary>
    ContainerCollectAll,
    /// <summary>Plan 432: engage a servo's motor so it travels to its target.</summary>
    ServoMoveToTarget,
    /// <summary>Plan 432: lock or unlock a servo.</summary>
    ServoToggleLock,
    /// <summary>Plan 432: a servo's motor on or off.</summary>
    ServoToggleMotor,
    /// <summary>Plan 432: a servo's target one step up.</summary>
    ServoIncrement,
    /// <summary>Plan 432: a servo's target one step down.</summary>
    ServoDecrement,
    /// <summary>Plan 432: reverse a servo's direction.</summary>
    ServoReverse,
    /// <summary>plan 458: raise a rotor's blade pitch one step.</summary>
    RotorPitchUp,
    /// <summary>plan 458: lower a rotor's blade pitch one step.</summary>
    RotorPitchDown,
    /// <summary>plan 459: a KAL controller plays or pauses (<c>TogglePlayAction</c>).</summary>
    KalToggle,
    /// <summary>plan 459: a KAL goes to the next loop mode (<c>ToggleLoopModeAction</c>).</summary>
    KalToggleLoopMode,
    /// <summary>plan 459: a KAL flips its direction (<c>ToggleDirectionAction</c>).</summary>
    KalToggleDirection,
    /// <summary>plan 459: a KAL plays its program in the direction it last played (<c>PlaySequenceAction</c>).</summary>
    KalPlay,
    /// <summary>plan 459: a KAL stops and its play head goes back to the start (<c>StopSequenceAction</c>).</summary>
    KalStop,
    /// <summary>plan 459: a KAL plays forward (<c>SequenceForwardAction</c>).</summary>
    KalPlayForward,
    /// <summary>plan 459: a KAL plays in reverse (<c>SequenceReverseAction</c>).</summary>
    KalPlayReverse,
    /// <summary>plan 459: loop mode once (<c>SequenceLoopOnceAction</c>).</summary>
    KalLoopOnce,
    /// <summary>plan 459: loop mode repeat (<c>SequenceLoopRepeatAction</c>).</summary>
    KalLoopRepeat,
    /// <summary>plan 459: loop mode ping-pong (<c>SequenceLoopPingPongAction</c>).</summary>
    KalLoopPingPong,
    /// <summary>plan 459: play speed zero (<c>SequencePlaySpeedZeroAction</c>).</summary>
    KalSpeedZero,
    /// <summary>plan 459: play speed full (<c>SequencePlaySpeedFullAction</c>).</summary>
    KalSpeedFull,
    /// <summary>Plan 1397: an action of a registered plugin module behaviour (<c>ModuleBehaviourRegistry</c>); the key's module and action name it.</summary>
    ModuleBehaviour,
    /// <summary>Plan 1612: an action of a module supplied from outside the sim (<c>ExternalModules</c>); the key names the module, its ordinal and the action.</summary>
    External,
}

/// <summary>One action the editor can assign (plan 375): its key, our label, what it does and the groups a new part carries it in.</summary>
public sealed record CatalogueAction(ActionKey Key, string Label, PartActionKind Kind, ActionGroupFlags Default);

/// <summary>
/// The actions a part offers for assignment and their default groups (plan 375), derived from the part's modules. Labels are ours;
/// the ids are the original's, matched byte for byte. Actions of a craft that nothing here offers are not shown in the editor but
/// are kept verbatim by <see cref="ActionAssignments"/> (and so by the craft writer).
/// </summary>
public static class ActionCatalogue
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, IReadOnlyList<CatalogueAction>> ByDefinition = new();

    /// <summary>
    /// The actions <paramref name="def"/> offers, in module order. Empty for a part with none. Read once per definition (plan 468: the brake wheels of a 600-part craft asked it for every part when a
    /// staging gave the vessel a new assignment map, 3 ms of the press); the list is shared and never edited.
    /// </summary>
    public static IReadOnlyList<CatalogueAction> For(PartDefinition def) => ByDefinition.GetValue(def, Build);

    private static IReadOnlyList<CatalogueAction> Build(PartDefinition def)
    {
        var list = new List<CatalogueAction>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var engineDone = false;
        var lightChangerDone = false;
        var wheelDeployable = WheelPartData.TryParseWheel(def, out var wheel) && CraftDeployStates.IsDeployableWheel(wheel);
        var deployModule = CraftDeployStates.DeployableModuleName(def);
        foreach (var module in def.SourceNode.Nodes)
        {
            if (!string.Equals(module.Name, "MODULE", StringComparison.Ordinal) || module.GetValues("name") is not { Count: > 0 } names)
                continue;
            var name = names[0].Trim();
            seen.TryGetValue(name, out var ordinal);
            seen[name] = ordinal + 1;
            ActionGroupFlags DefaultOf(ActionGroupFlags module0) =>
                module.GetValues("defaultActionGroup") is { Count: > 0 } v ? ActionGroups.Parse(v[0]) : module0;
            ActionKey K(string action) => new(name, ordinal, action);

            // Plan 2332 (F2): the stock engines and a supplied engine-family module (the first ordinal of an engine module offers its actions).
            if (EngineModuleNames.IsEngine(name) && ordinal == 0 && !engineDone)
            {
                engineDone = true;
                list.Add(new CatalogueAction(K("ActivateAction"), "Activate engine", PartActionKind.EngineActivate, DefaultOf(ActionGroupFlags.None)));
                // Plan 411: allowShutdown = False (a solid booster) has no Shutdown or Toggle action.
                if (!(module.GetValues("allowShutdown") is { Count: > 0 } allow
                    && string.Equals(allow[0].Trim(), "false", StringComparison.OrdinalIgnoreCase)))
                {
                    list.Add(new CatalogueAction(K("ShutdownAction"), "Shutdown engine", PartActionKind.EngineShutdown, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("OnAction"), "Toggle engine", PartActionKind.EngineToggle, DefaultOf(ActionGroupFlags.None)));
                }
                continue;
            }
            // Plan 1397: a registered plugin module offers its behaviour's actions, assignable like a stock module's. The module's ordinal is part of the key as for every module.
            if (Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.TryGet(name, out var registered) && registered.Create(module) is { } behaviour)
            {
                foreach (var moduleAction in behaviour.Actions)
                    list.Add(new CatalogueAction(K(moduleAction.Id), moduleAction.Label, PartActionKind.ModuleBehaviour, DefaultOf(ActionGroupFlags.None)));
                continue;
            }
            switch (name)
            {
                case "MultiModeEngine" when ordinal == 0:
                    list.Add(new CatalogueAction(K("ModeAction"), "Switch engine mode", PartActionKind.EngineMode, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "ModuleDecouple" or "ModuleAnchoredDecoupler" when ordinal == 0:
                    list.Add(new CatalogueAction(K("DecoupleAction"), "Decouple", PartActionKind.Decouple, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "ModuleParachute" when ordinal == 0:
                    list.Add(new CatalogueAction(K("DeployAction"), "Deploy parachute", PartActionKind.ParachuteDeploy, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("CutAction"), "Cut parachute", PartActionKind.ParachuteCut, DefaultOf(ActionGroupFlags.None)));
                    break;
                // Plan 1533: a module of a mod that deploys like a stock one (a dish reflector is an antenna) is asked of its definition (CraftDeployStates.DeployKindOf).
                case var deployName when ordinal == 0 && CraftDeployStates.DeployKindOf(deployName) is { } deployKind && string.Equals(deployModule, deployName, StringComparison.Ordinal):
                    var noun = deployKind == "ModuleDeployableSolarPanel" ? "panels" : deployKind == "ModuleDeployableAntenna" ? "antenna" : "radiator";
                    list.Add(new CatalogueAction(K("ExtendPanelsAction"), "Toggle " + noun, PartActionKind.DeployToggle, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ExtendAction"), "Extend " + noun, PartActionKind.DeployExtend, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("RetractAction"), "Retract " + noun, PartActionKind.DeployRetract, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "ModuleAnimateGeneric" when ordinal == 0 && AnimateGenericDeploy.HasModule(def):
                    list.Add(new CatalogueAction(K("ToggleAction"), AnimateGenericDeploy.ActionLabel(def, "Toggle"), PartActionKind.AnimationToggle, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "RetractableLadder" when ordinal == 0 && LadderData.IsRetractable(def):
                    list.Add(new CatalogueAction(K("ToggleAction"), "Toggle ladder", PartActionKind.LadderToggle, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "ModuleAnimationGroup" when ordinal == 0 && AnimationGroupData.ReadPart(def) is { IsDrillDeploy: true }:
                    list.Add(new CatalogueAction(K("ToggleModuleAction"), "Toggle drill", PartActionKind.DrillDeployToggle, DefaultOf(ActionGroupFlags.None)));
                    break;
                // Plan 373: the cabin and docking-port lights are a ModuleColorChanger on the emissive colour in the Light group; the light switch drives them like a lamp.
                case "ModuleColorChanger" when !lightChangerDone && ColorChangerSpec.TryRead(def) is not null && IsLightChanger(module):
                    lightChangerDone = true;
                    list.Add(new CatalogueAction(K("ToggleAction"), "Toggle cabin light", PartActionKind.Light, DefaultOf(ActionGroupFlags.Light)));
                    break;
                case "ModuleLight":
                    list.Add(new CatalogueAction(K("ToggleLightAction"), "Toggle light", PartActionKind.Light, DefaultOf(ActionGroupFlags.Light)));
                    break;
                case "ModuleWheelDeployment" when ordinal == 0 && wheelDeployable:
                    list.Add(new CatalogueAction(K("ActionToggle"), "Toggle gear", PartActionKind.GearToggle, DefaultOf(ActionGroupFlags.Gear)));
                    break;
                case "ModuleWheelBrakes" when ordinal == 0:
                    list.Add(new CatalogueAction(K("BrakeAction"), "Brakes", PartActionKind.WheelBrake, DefaultOf(ActionGroupFlags.Brakes)));
                    break;
                case "ModuleAeroSurface" when ordinal == 0:
                    list.Add(new CatalogueAction(K("ActionToggleBrakes"), "Toggle airbrake", PartActionKind.AirBrake, DefaultOf(ActionGroupFlags.Brakes)));
                    break;
                case "ModuleResourceConverter" when ResourceConverterData.ReadPart(def).Count > 0:
                    list.Add(new CatalogueAction(K("ToggleResourceConverterAction"),
                        ordinal == 0 ? "Toggle converter" : "Toggle converter " + (ordinal + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        PartActionKind.ConverterToggle, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "ModuleCommand" when ordinal == 0 && CommandModuleData.ReadHibernation(def) is not null:
                    list.Add(new CatalogueAction(K("HibernateToggle"), "Toggle hibernation", PartActionKind.HibernateToggle, DefaultOf(ActionGroupFlags.None)));
                    break;
                // Plan 405: the install's own craft files name these actions (DeployAction / ResetAction on the experiment, CollectAllAction on the container).
                case "ModuleScienceExperiment":
                    list.Add(new CatalogueAction(K("DeployAction"), "Run experiment", PartActionKind.ExperimentRun, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ResetAction"), "Reset experiment", PartActionKind.ExperimentReset, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "ModuleScienceContainer" when ordinal == 0:
                    list.Add(new CatalogueAction(K("CollectAllAction"), "Collect all data", PartActionKind.ContainerCollectAll, DefaultOf(ActionGroupFlags.None)));
                    break;
                case "ModuleDockingNode" when ordinal == 0:
                    list.Add(new CatalogueAction(K("UndockAction"), "Undock", PartActionKind.Undock, DefaultOf(ActionGroupFlags.None)));
                    break;
                // Plan 432: a hinge, piston or rotation servo. The action ids are [H] (the install has no craft with a servo): ours, in one place.
                case "ModuleRoboticServoHinge" or "ModuleRoboticServoPiston" or "ModuleRoboticRotationServo" when ordinal == 0:
                    list.Add(new CatalogueAction(K("MoveToTargetAction"), "Move servo to target", PartActionKind.ServoMoveToTarget, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ToggleLockAction"), "Toggle servo lock", PartActionKind.ServoToggleLock, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ToggleMotorAction"), "Toggle servo motor", PartActionKind.ServoToggleMotor, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("IncrementAction"), "Servo target up", PartActionKind.ServoIncrement, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("DecrementAction"), "Servo target down", PartActionKind.ServoDecrement, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ReverseAction"), "Reverse servo direction", PartActionKind.ServoReverse, DefaultOf(ActionGroupFlags.None)));
                    break;
                // plan 458: a rotor or rotor engine. [H] ids and labels, as the servos': the brake is the lock, the rpm target is the target.
                case "ModuleRoboticServoRotor" when ordinal == 0:
                    list.Add(new CatalogueAction(K("MoveToTargetAction"), "Spin up rotor", PartActionKind.ServoMoveToTarget, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ToggleLockAction"), "Toggle rotor brake", PartActionKind.ServoToggleLock, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ToggleMotorAction"), "Toggle rotor motor", PartActionKind.ServoToggleMotor, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("IncrementAction"), "Rotor rpm target up", PartActionKind.ServoIncrement, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("DecrementAction"), "Rotor rpm target down", PartActionKind.ServoDecrement, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ReverseAction"), "Reverse rotor direction", PartActionKind.ServoReverse, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("PitchUpAction"), "Blade pitch up", PartActionKind.RotorPitchUp, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("PitchDownAction"), "Blade pitch down", PartActionKind.RotorPitchDown, DefaultOf(ActionGroupFlags.None)));
                    break;
                // plan 459: the KAL controller. The 12 action ids are the install's own (the ACTIONS node of the 8 KAL modules its crafts save, [C]); the labels are ours, and what each does is [H].
                case "ModuleRoboticController" when ordinal == 0:
                    list.Add(new CatalogueAction(K("TogglePlayAction"), "KAL play or pause", PartActionKind.KalToggle, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ToggleLoopModeAction"), "KAL next loop mode", PartActionKind.KalToggleLoopMode, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("ToggleDirectionAction"), "KAL flip direction", PartActionKind.KalToggleDirection, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("PlaySequenceAction"), "KAL play", PartActionKind.KalPlay, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("StopSequenceAction"), "KAL stop", PartActionKind.KalStop, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("SequenceForwardAction"), "KAL play forward", PartActionKind.KalPlayForward, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("SequenceReverseAction"), "KAL play in reverse", PartActionKind.KalPlayReverse, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("SequenceLoopOnceAction"), "KAL loop once", PartActionKind.KalLoopOnce, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("SequenceLoopRepeatAction"), "KAL loop repeat", PartActionKind.KalLoopRepeat, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("SequenceLoopPingPongAction"), "KAL loop ping-pong", PartActionKind.KalLoopPingPong, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("SequencePlaySpeedZeroAction"), "KAL speed zero", PartActionKind.KalSpeedZero, DefaultOf(ActionGroupFlags.None)));
                    list.Add(new CatalogueAction(K("SequencePlaySpeedFullAction"), "KAL speed full", PartActionKind.KalSpeedFull, DefaultOf(ActionGroupFlags.None)));
                    break;
            }
        }
        return list;
    }

    private static bool IsLightChanger(ConfigNode module) =>
        module.GetValues("shaderProperty") is { Count: > 0 } shader && string.Equals(shader[0].Trim(), ColorChangerSpec.EmissiveProperty, StringComparison.Ordinal)
        && module.GetValues("defaultActionGroup") is { Count: > 0 } group && string.Equals(group[0].Trim(), ColorChangerSpec.LightGroup, StringComparison.OrdinalIgnoreCase);

    /// <summary>The groups an offered action is in: the override when there is one, else its default.</summary>
    public static ActionGroupFlags Effective(CatalogueAction action, ActionAssignments? assignments) =>
        assignments is null ? action.Default : assignments.GetOr(action.Key, action.Default);

    /// <summary>The overrides after putting <paramref name="action"/> in exactly <paramref name="flags"/>.</summary>
    public static ActionAssignments Set(ActionAssignments? assignments, CatalogueAction action, ActionGroupFlags flags) =>
        (assignments ?? ActionAssignments.Empty).With(action.Key, flags, action.Default);

    /// <summary>
    /// The catalogued actions of <paramref name="def"/> that sit in <paramref name="group"/> under <paramref name="assignments"/>.
    /// </summary>
    public static IEnumerable<CatalogueAction> InGroup(PartDefinition def, ActionAssignments? assignments, ActionGroupFlags group)
    {
        foreach (var a in For(def))
            if ((Effective(a, assignments) & group) != 0)
                yield return a;
    }
}
