// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1629: part, vessel, body and flight-globals members the census ranked next (each referenced by at most 2 corpus DLLs). Names and signatures are
// the corpus's member references (modsigs). Values the host does not mirror keep the defaults given here and are labelled [H].

public partial class Part
{
    /// <summary>Plan 1758: whether the part's vessel is an EVA (a kerbal is never the host's vessel here [H]).</summary>
    public bool isVesselEVA => false;

    /// <summary>The part's attachment nodes and its surface node (none built through the stand-in [H]).</summary>
    public List<AttachNode> attachNodes = new List<AttachNode>();

    public AttachNode srfAttachNode = new AttachNode { id = "srfAttach", nodeType = AttachNode.NodeType.Surface };

    public int CrewCapacity;
    public float crashTolerance = 9f;
    public string flagURL = "";
    public InternalModel internalModel;
    public uint launchID;
    public uint missionID;
    public double machNumber;
    public float scaleFactor = 1f;
    public float dragScalar;
    public float bodyLiftScalar;
    public float minimum_drag = 0.2f;
    public float maximum_drag = 0.2f;
    public double emissiveConstant = 0.4;
    public double heatConvectiveConstant = 1.0;
    public double thermalConductionFlux;
    public double thermalInternalFlux;
    public double staticPressureAtm;
    public int stackSymmetry;
    public bool hasLiftModule;
    public Vector3 CoMOffset;
    public Vector3 CoPOffset;
    public Vector3 CoLOffset;
    public Vector3 CenterOfBuoyancy;
    public Vector3 CenterOfDisplacement;
    public Vector3 attPos0;
    public Vector3 dragVectorDir;
    public Transform airlock;
    public List<string> partRendererBoundsIgnore = new List<string>();
    public PartSet crossfeedPartSet;

    /// <summary>Editor callbacks (the editor does not call them through the stand-in [H]).</summary>
    public Callback OnEditorAttach;
    public Callback OnEditorDetach;
    public Callback OnEditorDestroy;

    /// <summary>The root of the part's local tree (the vessel's first part [H: no tree is built]).</summary>
    public Part localRoot => vessel != null && vessel.parts.Count > 0 ? vessel.parts[0] : this;

    public Transform GetReferenceTransform() => transform;

    /// <summary>Seats a crew member when the part has room.</summary>
    public bool AddCrewmember(ProtoCrewMember crew)
    {
        if (crew == null || protoModuleCrew.Count >= CrewCapacity)
            return false;
        protoModuleCrew.Add(crew);
        return true;
    }

    public bool AddCrewmemberAt(ProtoCrewMember crew, int seatIndex) => AddCrewmember(crew);

    public void RemoveCrewmember(ProtoCrewMember crew) => protoModuleCrew.Remove(crew);

    /// <summary>The first animation below the part's model with the clip name.</summary>
    public Animation FindModelAnimator(string clipName)
    {
        foreach (var a in GetComponentsInChildren<Animation>())
            if (a[clipName] != null)
                return a;
        return null;
    }

    /// <summary>A part effect by name, with no power. Plan 1631: each behaviour of the group gets <c>OnEvent()</c> (see the power overload).</summary>
    public void Effect(string effectName, int transformIndex = -1)
    {
        if (effectName is null || !PeriapsisEffects.TryGetValue(effectName, out var list)) // (builds a deferred EFFECTS node first)
            return;
        PeriapsisEffectEvents++;
        foreach (var e in list)
            e.OnEvent();
    }

    public bool HasValidContractObjective(string objectiveType) => false;

    public void UpdateOrgPosAndRot(Part newRoot)
    {
    }

    /// <summary>Plan 1937: whether the part has started (KIS's lone-part path waits for it, or for the part to be dead; a part made by a drop is started when it is promoted).</summary>
    public bool started;

    /// <summary>Plan 1937: the part becomes a physical part (KIS's lone-part path). The stand-in part has its rigid body from the start [H].</summary>
    public void PromoteToPhysicalPart()
    {
        started = true;
        State = PartStates.ACTIVE;
    }

    /// <summary>Plan 1937: the part's modules unpack (the stand-in's modules are built with it [H]).</summary>
    public void Unpack()
    {
    }

    /// <summary>Plan 1937: the part's parent becomes <paramref name="newParent"/> (null: the part has none).</summary>
    public void setParent(Part newParent) => parent = newParent;

    /// <summary>Plan 1937: the part leaves the links it has with its neighbours (KIS's lone-part path: the part is alone) [H: only the parent link].</summary>
    public void disconnect(bool onlyIfPhysical) => parent = null;

    /// <summary>The part's module costs (no module changes the cost through the stand-in [H]).</summary>
    public float GetModuleCosts(float defaultCost, ModifierStagingSituation sit = ModifierStagingSituation.CURRENT)
    {
        var sum = 0f;
        foreach (var m in Modules)
            if (m is IPartCostModifier c)
                sum += c.GetModuleCost(defaultCost, sit);
        return sum;
    }

    public float GetModuleMass(float defaultMass, ModifierStagingSituation sit = ModifierStagingSituation.CURRENT)
    {
        var sum = 0f;
        foreach (var m in Modules)
            if (m is IPartMassModifier c)
                sum += c.GetModuleMass(defaultMass, sit);
        return sum;
    }

    /// <summary>The part is destroyed (the host's part stays: the stand-in only drops its object [H]).</summary>
    public void Die()
    {
        PeriapsisDied?.Invoke(this);
        Destroy(gameObject);
    }

    /// <summary>Plan 2119 (slice 4, host side): a mod destroys a part (KIS consumes the part it takes into an inventory); the host tells the flight, which removes what the part was.</summary>
    public static Action<Part> PeriapsisDied;
}

public partial class Vessel
{
    public Vector3 CoM;
    public Vector3d CoMD;
    public double horizontalSrfSpeed;
    public double speed;
    public double mach;
    public double atmosphericTemperature;
    public double geeForce_immediate;
    public int currentStage;
    public Vector3d upAxis = new Vector3d(0, 1, 0);
    public VesselDeltaV VesselDeltaV;
    public CommNet.CommNetVessel connection;
    public ITargetable targetObject;
    public PartSet resourcePartSet;
    public FinePrint.Waypoint navigationWaypoint;

    private readonly DiscoveryInfo _discovery = new DiscoveryInfo();

    public DiscoveryInfo DiscoveryInfo => _discovery;

    /// <summary>The vessel's transform (a field: the host sets it to the vessel's own object).</summary>
    public Transform vesselTransform;

    /// <summary>Controllable when loaded [H: command and signal are not checked].</summary>
    public bool IsControllable => loaded;

    public bool IsRecoverable => Landed || Splashed;

    public string SituationString => situation.ToString();

    public Orbit GetOrbit() => orbit;

    public string GetDisplayName() => vesselName;

    public Vector3 GetFwdVector() => transform.up;

    public Vessel GetVessel() => this;

    public int GetCrewCapacity()
    {
        var n = 0;
        foreach (var p in parts)
            n += p.CrewCapacity;
        return n;
    }

    public int GetCrewCount()
    {
        var n = 0;
        foreach (var p in parts)
            n += p.protoModuleCrew.Count;
        // Plan 2318: an unloaded craft has no parts; its people are the crew of its saved parts (the original's proto vessel), which a mod's
        // unloaded processing counts (TAC's UpdateUnloadedVesselInfo reads numCrew from here).
        if (!loaded && parts.Count == 0 && protoVessel is { } proto)
            foreach (var snap in proto.protoPartSnapshots)
                n += snap.protoModuleCrew.Count;
        return n;
    }

    public Part GetReferenceTransformPart() => parts.Count > 0 ? parts[0] : null;

    public void SetReferenceTransform(Part part, bool updateHierarchy = true)
    {
    }

    public bool checkSplashed() => Splashed;

    public bool ContainsCollider(Collider c)
    {
        for (var t = c != null ? c.transform : null; t != null; t = t.parent)
            if (t == transform)
                return true;
        return false;
    }

    /// <summary>The host flies the vessel: these requests are not carried out through the stand-in [H].</summary>
    public void GoOnRails()
    {
    }

    public void ResumeStaging()
    {
    }

    public void IgnoreGForces(int frames)
    {
    }

    public void SetWorldVelocity(Vector3d velocity)
    {
    }

    /// <summary>
    /// Plan 2119 (slice 4): the vessel's transform moves (KIS's <c>PlaceVessel</c> puts a part down with it). The host's mirror sets the transform of a vessel the
    /// flight holds again at the next step, so a move that stays is the one the host reports through <see cref="PeriapsisPlaced"/>.
    /// </summary>
    public void SetPosition(Vector3d position, bool usePristineCoords = false)
    {
        transform.position = position;
        _placeAt = new Vector3((float)position.x, (float)position.y, (float)position.z);
    }

    /// <summary>The position a vessel was just asked to go to, until its turn follows (<see cref="SetRotation"/>); null otherwise.</summary>
    private Vector3? _placeAt;

    /// <summary>
    /// Plan 2119 (slice 4): turns the vessel's transform, and tells the host a vessel was placed (<c>PlaceVessel</c> sets the position first, then the turn).
    /// A mod that puts a vessel down means its root part to stand at that pose (the original's vessel frame is its root part's: KIS's pointer is the pose the part it
    /// holds takes). A piece the flight cut off a craft keeps its part at the pose it had in the craft (the vessel frame is the craft's assembly frame), so the frame
    /// is set so that the root part lands on the given position and turn; a vessel whose root part is at its frame's origin (a part a mod made) is set as given.
    /// </summary>
    public void SetRotation(Quaternion rotation)
    {
        var root = rootPart ?? (parts.Count > 0 ? parts[0] : null);
        if (_placeAt is { } at && root != null && root.transform.parent == transform)
        {
            var localRotation = root.transform.localRotation;
            var frameRotation = rotation * Quaternion.Inverse(localRotation);
            transform.rotation = frameRotation;
            transform.position = at - frameRotation * root.transform.localPosition;
        }
        else
            transform.rotation = rotation;
        _placeAt = null;
        PeriapsisPlaced?.Invoke(this);
    }

    /// <summary>Plan 2119 (slice 4, host side): a mod put a vessel somewhere (position and turn set); the host carries it into the flight.</summary>
    public static Action<Vessel> PeriapsisPlaced;

    public void Die()
    {
    }

    /// <summary>Plan 1937: a vessel made from a part (KIS's lone-part path) is initialised; true so that the path goes on [H: the stand-in keeps no vessel setup].</summary>
    public bool Initialize(bool allowAutoRecovery)
    {
        // Plan 2119 (slice 4): KIS puts the new vessel on the part's own object (the lone-part path), and the original's initialisation gathers the parts below the
        // object into the vessel and tells each its vessel. The part leaves the vessel it was made on; a vessel with a part of its own is the vessel of that part now.
        vesselTransform ??= transform;
        var own = GetComponent<Part>();
        if (own != null && !ReferenceEquals(own.vessel, this))
        {
            own.vessel?.parts.Remove(own);
            parts.Clear();
            parts.Add(own);
            own.vessel = this;
            PeriapsisRefreshRoot();
        }
        return true;
    }

    /// <summary>Plan 1937: a vessel's name made unique among the vessels of <paramref name="vessel"/>'s game (KIS's lone-part path). The stand-in keeps the name as given [H].</summary>
    public static string AutoRename(Vessel vessel, string name) => name;
}

public partial class CelestialBody
{
    public Orbit GetOrbit() => orbit;

    public string GetDisplayName() => displayName;

    public Vector3 GetFwdVector() => transform.forward;

    public Vessel GetVessel() => null;
}

public partial class FlightGlobals
{
    /// <summary>The speed readout's modes (values [P]).</summary>
    public enum SpeedDisplayModes
    {
        Orbit = 0,
        Surface = 1,
        Target = 2,
    }

    public static SpeedDisplayModes speedDisplayMode { get; private set; } = SpeedDisplayModes.Surface;

    public static void CycleSpeedModes() => speedDisplayMode = (SpeedDisplayModes)(((int)speedDisplayMode + 1) % 3);

    /// <summary>The active vessel's speeds and height, from the mirror [H: orbital speed is the orbit's, surface speed as mirrored].</summary>
    public static double ship_obtSpeed => ActiveVessel != null ? ActiveVessel.obt_speed : 0.0;

    public static double ship_srfSpeed => ActiveVessel != null ? ActiveVessel.srfSpeed : 0.0;

    public static double ship_altitude => ActiveVessel != null ? ActiveVessel.altitude : 0.0;

    public static double ship_verticalSpeed => ActiveVessel != null ? ActiveVessel.verticalSpeed : 0.0;

    public static double ship_tgtSpeed;
    public static Vector3d ship_tgtVelocity;
    public static float ship_heading;
    public Vector3 vesselTargetDirection;
    public static Vector3d camera_position;

    public static Vector3d upAxis => ActiveVessel != null ? ActiveVessel.upAxis : new Vector3d(0, 1, 0);

    /// <summary>A vessel by id among the stand-in vessels.</summary>
    public static Vessel FindVessel(Guid id)
    {
        foreach (var v in fetch.vessels)
            if (v != null && v.id == id)
                return v;
        return null;
    }

    /// <summary>
    /// A part by its flight id among the stand-in vessels' parts (KAS restores a saved link through it: the peer it saved is named by that id). The original's
    /// searches every vessel's parts for the id and gives null for none.
    /// </summary>
    public static Part FindPartByID(uint id)
    {
        foreach (var v in fetch.vessels)
        {
            if (v == null)
                continue;
            foreach (var p in v.parts)
                if (p != null && p.flightID == id)
                    return p;
        }
        return null;
    }

    /// <summary>Plan 1634 (Firespitter): how the target is shown on the ball (none set by the layer [H]).</summary>
    public VesselTargetModes vesselTargetMode { get; set; } = VesselTargetModes.None;

    public void SetVesselTarget(ITargetable target, bool overrideInputLock = false)
    {
        if (ActiveVessel != null)
            ActiveVessel.targetObject = target;
    }
}

public partial class ProtoCrewMember
{
    public Kerbal KerbalRef;
    public float experience;
    public float courage = 0.5f;
    public float stupidity = 0.5f;
    public bool isBadass;
    public bool hasToured;
    public int seatIdx = -1;
}
