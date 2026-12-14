// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using UnityEngine;

// Plan 1629: stock part modules and attachment types the census ranked next (each referenced by at most 2 corpus DLLs): attachment nodes, docking and
// grapple ports, command, light, alternator, jettison, transmitter, lifting surface, harvester and the wheel modules, with the small state machine the
// wheel modules expose. Names and signatures are the corpus's member references (modsigs). They hold their fields; none drives the sim [H]: a part
// running one of these is flown by our ports, and a mod reading them sees their configured values.

/// <summary>How a node attaches (values [P]).</summary>
public enum AttachNodeMethod
{
    FIXED_JOINT = 0,
    HINGE_JOINT = 1,
    LOCKED_JOINT = 2,
}

/// <summary>An attachment node of a part.</summary>
public partial class AttachNode
{
    /// <summary>A node's kind (values [P]).</summary>
    public enum NodeType
    {
        Stack = 0,
        Surface = 1,
        Dock = 2,
    }

    public string id = "";
    public Part owner;
    public Part attachedPart;
    /// <summary>Plan 1758: the stock field a mod reads for a link's far part (the host does not set it [H]: the link is <see cref="attachedPart"/>).</summary>
    public uint attachedPartId;
    public Vector3 position;
    public Vector3 orientation;
    public Vector3 originalPosition;
    public Vector3 originalOrientation;
    /// <summary>Plan 1768: the node's offset, read by TweakScale's Scale.dll (its signature names it; the stand-in keeps the value it is given).</summary>
    public Vector3 offset;
    public float radius = 0.4f;
    public int size = 1;
    public bool rigid;
    public bool ResourceXFeed = true;
    public AttachNodeMethod attachMethod = AttachNodeMethod.FIXED_JOINT;
    public NodeType nodeType = NodeType.Stack;

    /// <summary>Plan 1758: the node's marker and its transform, which a mod reads when it draws or places a node (no marker is drawn [H]).</summary>
    public GameObject icon;

    public Transform nodeTransform;

    /// <summary>
    /// Plan 2119 (slice 4): a copy of a node with its own fields (KIS's placement pointer keeps a copy of the part's attach node it places by). The copy holds
    /// nothing: no attached part, no marker.
    /// </summary>
    public static AttachNode Clone(AttachNode node)
    {
        if (node == null)
            return null;
        return new AttachNode
        {
            id = node.id,
            owner = node.owner,
            position = node.position,
            orientation = node.orientation,
            originalPosition = node.originalPosition,
            originalOrientation = node.originalOrientation,
            offset = node.offset,
            radius = node.radius,
            size = node.size,
            rigid = node.rigid,
            ResourceXFeed = node.ResourceXFeed,
            attachMethod = node.attachMethod,
            nodeType = node.nodeType,
            breakingForce = node.breakingForce,
            breakingTorque = node.breakingTorque,
        };
    }

    /// <summary>Plan 2119 (slice 4): <see cref="Clone(AttachNode)"/> of this node.</summary>
    public AttachNode Clone() => Clone(this);

    /// <summary>Plan 1758: removes the node's marker (there is none to remove).</summary>
    public void DestroyNodeIcon()
    {
    }
}

/// <summary>A docked vessel's identity (kept with a docking port). Plan 1865: it reads and writes itself as a config node (KAS's joint keeps its source and
/// target as these, and the config layer refuses a compound type that is neither); the identity is not written out here [H].</summary>
public class DockedVesselInfo : IConfigNode
{
    public string name = "";
    public VesselType vesselType = VesselType.Ship;
    public uint rootPartUId;

    public void Load(ConfigNode node)
    {
    }

    public void Save(ConfigNode node)
    {
    }
}

/// <summary>Plan 1663 (KSPCommunityFixes, modsigs): what a state runs on entering or leaving (the other state is passed [P: its lambdas take one state]).</summary>
public delegate void KFSMStateChange(KFSMState st);

/// <summary>Plan 1663: what an event runs.</summary>
public delegate void KFSMCallback();

/// <summary>One state of a part module's state machine.</summary>
public partial class KFSMState
{
    public KFSMState(string name) => this.name = name;

    public string name;

    /// <summary>Plan 1663: run on entering and leaving the state.</summary>
    public KFSMStateChange OnEnter;
    public KFSMStateChange OnLeave;
}

/// <summary>Plan 1663: an event of a state machine: its name, the state it goes to and its callback.</summary>
public partial class KFSMEvent
{
    public KFSMEvent(string name) => this.name = name;

    public string name;
    public KFSMState GoToStateOnEvent;
    public KFSMCallback OnEvent;
}

/// <summary>A part module's state machine: its current state; an event with a target state moves to it and runs the leave/enter callbacks [H].</summary>
public class KerbalFSM
{
    /// <summary>Plan 1663: a field, as the mods bind it (and a getter beside it).</summary>
    public KFSMState currentState;

    public KFSMState CurrentState => currentState;

    /// <summary>The current state's name as a field (modsigs: KIS and the background-simulation mod both bind <c>KerbalFSM::currentStateName</c> as a field); kept in step with <see cref="currentState"/>.</summary>
    public string currentStateName = "";

    /// <summary>The events added to the machine with the states they may fire from (kept; the stand-in fires an event only when asked).</summary>
    public readonly List<KFSMEvent> PeriapsisEvents = new List<KFSMEvent>();

    public void AddEvent(KFSMEvent ev, params KFSMState[] toStates)
    {
        if (ev != null)
            PeriapsisEvents.Add(ev);
    }

    public void StartFSM(KFSMState state)
    {
        currentState = state;
        currentStateName = state?.name ?? "";
        state?.OnEnter?.Invoke(state);
    }

    public void RunEvent(KFSMEvent evt)
    {
        if (evt == null)
            return;
        evt.OnEvent?.Invoke();
        if (evt.GoToStateOnEvent is { } next && next != currentState)
        {
            var from = currentState;
            from?.OnLeave?.Invoke(next);
            currentState = next;
            currentStateName = next.name ?? "";
            next.OnEnter?.Invoke(from);
        }
    }
}

/// <summary>
/// Plan 1663: the telescopic ladders' module (KSPCommunityFixes binds its state and animation root; the ladder itself is our sim's, <c>docs/28</c>).
/// Fields named as the part config's MODULE keys (loader literals); the stand-in neither extends nor retracts [H].
/// </summary>
public class RetractableLadder : PartModule
{
    [KSPField]
    public string ladderColliderName = "";

    [KSPField]
    public string ladderRetractAnimationName = "";

    [KSPField]
    public string ladderAnimationRootName = "";

    public KerbalFSM ladderFSM = new KerbalFSM();
    public KFSMState st_extended = new KFSMState("Extended");
    public KFSMState st_retracted = new KFSMState("Retracted");
}

/// <summary>A docking port: its state text and nodes; docking is our sim's [H: the stand-in neither docks nor undocks].</summary>
public partial class ModuleDockingNode : PartModule, ITargetable
{
    [KSPField(isPersistant = true)]
    public string state = "Ready";

    [KSPField]
    public string nodeType = "size1";

    [KSPField(isPersistant = true)]
    public uint dockedPartUId;

    /// <summary>Plan 1663 (KSPCommunityFixes): the port's states (named, never entered by the stand-in [H]).</summary>
    public KFSMState st_ready = new KFSMState("Ready");
    public KFSMState st_preattached = new KFSMState("PreAttached");
    public KFSMState st_docked_docker = new KFSMState("Docked (docker)");
    public KFSMState st_docked_dockee = new KFSMState("Docked (dockee)");

    public Transform nodeTransform;
    public Transform controlTransform;
    public DockedVesselInfo vesselInfo;

    public void Decouple()
    {
    }

    public void Undock()
    {
    }

    public void MakeReferenceTransform()
    {
    }

    public Transform GetTransform() => nodeTransform != null ? nodeTransform : transform;

    public Orbit GetOrbit() => vessel != null ? vessel.orbit : null;

    public string GetName() => part != null ? part.partInfo?.title ?? part.name : name;

    public string GetDisplayName() => GetName();

    public Vector3 GetFwdVector() => GetTransform().forward;

    public Vessel GetVessel() => vessel;
}

/// <summary>A grappling device (the claw): its state text [H: it never grapples through the stand-in].</summary>
public class ModuleGrappleNode : PartModule
{
    [KSPField(isPersistant = true)]
    public string state = "Disabled";

    [KSPField(isPersistant = true)]
    public uint dockedPartUId;

    [KSPField]
    public int deployAnimationController = -1;

    public Transform controlTransform;
    public DockedVesselInfo otherVesselInfo;

    public void Release()
    {
    }

    public void MakeReferenceTransform()
    {
    }
}

/// <summary>A command module: never hibernating [H].</summary>
public class ModuleCommand : PartModule
{
    [KSPField]
    public int minimumCrew;

    public bool IsHibernating => false;

    public void MakeReference()
    {
    }
}

/// <summary>A crew seat module: the type a mod asks a part for (<c>FindModuleImplementing&lt;KerbalSeat&gt;</c>). Plan 1871: KIS's pod inventory did that in
/// its context menu; the type was missing, so the lookup threw a TypeLoadException and the rest of the menu setup was lost. Carries no state.</summary>
public class KerbalSeat : PartModule
{
}

/// <summary>A light: on or off and what it draws [H: the head draws lights from its own port].</summary>
public partial class ModuleLight : PartModule
{
    [KSPField(isPersistant = true)]
    public bool isOn;

    [KSPField]
    public float resourceAmount = 0.04f;

    public List<Light> lights = new List<Light>();

    /// <summary>Plan 1663 (KSPCommunityFixes' ladder light): the config's module id (a loader literal).</summary>
    [KSPField]
    public string moduleID = "";

    /// <summary>Plan 1663: switch the light (the flag only; the head draws lights from its port [H]).</summary>
    public void LightsOn() => isOn = true;

    public void LightsOff() => isOn = false;
}

/// <summary>An engine's alternator: its output rate as configured.</summary>
public class ModuleAlternator : PartModule
{
    [KSPField]
    public float outputRate;

    [KSPField]
    public bool preferMultiMode;
}

/// <summary>A jettisonable shroud or fairing: its configured state [H: our port jettisons it].</summary>
public class ModuleJettison : PartModule
{
    [KSPField(isPersistant = true)]
    public bool isJettisoned;

    [KSPField]
    public bool isFairing;

    [KSPField]
    public bool decoupleEnabled = true;

    [KSPField]
    public bool useMultipleDragCubes = true;

    [KSPField]
    public string jettisonName = "";

    public Transform jettisonTransform => part != null && !string.IsNullOrEmpty(jettisonName) ? part.FindModelTransform(jettisonName) : null;

    public void JettisonAction(KSPActionParam param) => isJettisoned = true;
}

/// <summary>What an antenna module implements to be counted as an antenna. The type must exist so a mod's class that lists it loads; no member is
/// declared because no mod of the corpus calls one through it (CommNet is not simulated through the stand-in).</summary>
public interface ICommAntenna
{
}

/// <summary>A data transmitter: its configured kind and packets; never busy [H: transmission is our science's].</summary>
public partial class ModuleDataTransmitter : PartModule, ICommAntenna
{
    [KSPField]
    public AntennaType antennaType = AntennaType.DIRECT;

    [KSPField]
    public float packetInterval = 1f;

    [KSPField]
    public float packetSize = 1f;

    [KSPField]
    public double packetResourceCost = 10;

    public double DataResourceCost => packetSize > 0 ? packetResourceCost / packetSize : 0;

    public bool CanComm() => true;

    public bool IsBusy() => false;

    // The transmitter's buttons and action (names are loader literals: the life-support mod hides them by name and threw on the missing entries).
    // Transmission is our science's (or the mod's), so they do nothing here [H].
    [KSPEvent(guiActive = true, guiName = "Transmit Incomplete")]
    public void TransmitIncompleteToggle()
    {
    }

    [KSPEvent(guiActive = true, guiName = "Transmit Data")]
    public void StartTransmission()
    {
    }

    [KSPEvent(guiActive = false, guiName = "Stop Transmitting")]
    public void StopTransmission()
    {
    }

    [KSPAction("Transmit Data")]
    public void StartTransmissionAction(KSPActionParam param)
    {
    }
}

/// <summary>A lifting surface: its configured coefficient; forces zero [H: our aero computes them].</summary>
public class ModuleLiftingSurface : PartModule
{
    [KSPField]
    public float deflectionLiftCoeff = 1f;

    public Vector3 liftForce;
    public Vector3 dragForce;
}

/// <summary>Plan 1634 (SystemHeat): the drill base: where the drill head is and how far it reaches (kept).</summary>
public partial class BaseDrill : BaseConverter
{
    [KSPField]
    public string ImpactTransform = "";

    [KSPField]
    public float ImpactRange;
}

/// <summary>Plan 1634 (SystemHeat subclasses it): an asteroid drill (a converter; mining is not run through the stand-in [H]).</summary>
public class ModuleAsteroidDrill : BaseDrill
{
    /// <summary>Each drill class declares its own (a field reference resolves on the named class only: measured, plan 1634).</summary>
    public Transform impactTransformCache;

    public override string GetInfo() => "";

    protected override void PostProcess(ConverterResults result, double deltaTime)
    {
    }
}

/// <summary>Plan 1634 (SystemHeat subclasses it): a comet drill.</summary>
public class ModuleCometDrill : BaseDrill
{
    public Transform impactTransformCache;

    public override string GetInfo() => "";

    protected override void PostProcess(ConverterResults result, double deltaTime)
    {
    }
}

/// <summary>Plan 1634: a comet's own module (the type only).</summary>
public partial class ModuleComet : PartModule
{
}

/// <summary>A resource harvester (a converter fed by the ground or air): its info line only [H: harvesting is our port's]. Plan 1634: a drill.</summary>
public partial class ModuleResourceHarvester : BaseDrill
{
    [KSPField]
    public string ResourceName = "";

    public Transform impactTransformCache;

    public override string GetInfo() => ResourceName;

    protected override void PostProcess(ConverterResults result, double deltaTime)
    {
    }
}

namespace ModuleWheels
{
    /// <summary>A wheel's brakes: the tweakable force [H: braking is our wheel model's].</summary>
    public class ModuleWheelBrakes : PartModule
    {
        [KSPField(isPersistant = true)]
        public float brakeTweakable = 100f;

        public void BrakeAction(KSPActionParam param)
        {
        }
    }

    /// <summary>A wheel's deployment: its position and state machine (deployed unless the host says otherwise [H]).</summary>
    public partial class ModuleWheelDeployment : PartModule
    {
        [KSPField(isPersistant = true)]
        public float position = 1f;

        [KSPField]
        public float deployedPosition = 1f;

        [KSPField]
        public float retractedPosition;

        public KerbalFSM fsm = new KerbalFSM();
        public KFSMState st_deployed = new KFSMState("Deployed");
        public KFSMState st_deploying = new KFSMState("Deploying");
        public KFSMState st_retracted = new KFSMState("Retracted");
        public KFSMState st_retracting = new KFSMState("Retracting");
        public KFSMState st_inoperable = new KFSMState("Inoperable");

        public ModuleWheelDeployment() => fsm.StartFSM(st_deployed);
    }

    /// <summary>A wheel's damage: intact [H].</summary>
    public class ModuleWheelDamage : PartModule
    {
        [KSPField(isPersistant = true)]
        public bool isDamaged;

        [KSPField]
        public bool isRepairable = true;

        public float stressPercent;
    }
}
