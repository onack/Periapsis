// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Plan 1635: the last game names Contract Configurator binds (the load census's 311 missing references): the mission-control screen and its list,
// the instructor portrait, the message system, flight logs, vessel creation from nodes, the planetary system's setup, achievements per body, DDS headers
// and the contract parameter host. Names and signatures are the census's (modsigs); behaviour is ours. The screen objects hold what the mod puts in them
// and draw nothing (the head lists offered contracts from the contract system instead). Enum numbers are [H] unless marked; DDS values are [C] (the
// format's public specification).

public partial class Planetarium
{
    /// <summary>A body's rotating frame: three axes. A value type [H: the census reads its kind from the signatures that name it].</summary>
    public partial struct CelestialFrame
    {
        public Vector3d X;
        public Vector3d Y;
        public Vector3d Z;
    }
}

public partial class CelestialBody
{
    /// <summary>The body's frame (the world axes, Z the rotation axis [H]).</summary>
    public Planetarium.CelestialFrame BodyFrame = new Planetarium.CelestialFrame { X = new Vector3d(1, 0, 0), Y = new Vector3d(0, 1, 0), Z = new Vector3d(0, 0, 1) };

    /// <summary>True for a body with ground (a field: the host sets it false for the sun [H]; true otherwise).</summary>
    public bool hasSolidSurface = true;

    /// <summary>
    /// The frame velocity of the world point <paramref name="worldPos"/>: the rotation's ω × (point − centre). Plan 1686: a world point [P: the
    /// autopilot passes its centre of mass in world coordinates and subtracts the result from its orbital velocity for its surface velocity]; the
    /// spin <see cref="angularVelocity"/> is set by the host's body mirror (it was zero, and the autopilot read the ground's 175 m/s as airspeed).
    /// </summary>
    public Vector3d getRFrmVel(Vector3d worldPos) => Vector3d.Cross(angularVelocity, worldPos - position);
}

public partial class Orbit
{
    /// <summary>Plan 1635: an orbit from its elements (inclination, eccentricity, semi-major axis, LAN, argument of periapsis, mean anomaly at epoch,
    /// epoch, body), as a saved orbit gives them.</summary>
    public Orbit(double inc, double e, double sma, double lan, double argPe, double mEp, double t, CelestialBody body) : this()
    {
        inclination = inc;
        eccentricity = e;
        semiMajorAxis = sma;
        LAN = lan;
        argumentOfPeriapsis = argPe;
        meanAnomalyAtEpoch = mEp;
        epoch = t;
        referenceBody = body;
    }

    /// <summary>The specific angular momentum and the position relative to the body, as last updated (zero until the host sets them [H]).</summary>
    public Vector3d h;

    public Vector3d pos;
}

public partial class Part
{
    /// <summary>The first component of a type on an object or any of its parents.</summary>
    public static T GetComponentUpwards<T>(GameObject obj) where T : Component
    {
        for (var t = obj != null ? obj.transform : null; t != null; t = t.parent)
            if (t.gameObject.GetComponent<T>() is { } c)
                return c;
        return null;
    }
}

public partial class Vessel
{
    /// <summary>Puts the saved crew in their seats (the host seats crew itself: nothing to do [H]).</summary>
    public void SpawnCrew()
    {
    }
}

/// <summary>A joint between two parts (the type and the break event only).</summary>
public class PartJoint : MonoBehaviour
{
    public Part Host;
    public Part Target;

    /// <summary>Plan 1762: the part a joint holds on its far side (KAS's cable reads it); the target [H].</summary>
    public Part Child => Target;

    /// <summary>Plan 1762: the part on the host side of the joint.</summary>
    public Part Parent => Host;

    /// <summary>Plan 1762: the physical joints the part joint holds (none here: the stand-in keeps the parts, it builds no PhysX joint).</summary>
    public readonly List<ConfigurableJoint> joints = new List<ConfigurableJoint>();

    /// <summary>
    /// Plan 2332: makes the joint's physical joints unbreakable (the joint mod calls it on every part joint of a loaded vessel), or gives them their break
    /// force back. Only the break force and torque change [H: <paramref name="rigid"/> is kept; the stand-in's joints are already rigid, every motion locked].
    /// It reaches the sim only for a joint between two vessels (<c>NativeModuleProvider.SpecOf</c>): parts of one vessel are one body there.
    /// </summary>
    public void SetUnbreakable(bool unbreakable, bool rigid)
    {
        PeriapsisUnbreakable = unbreakable;
        foreach (var joint in joints)
        {
            if (joint == null)
                continue;
            if (unbreakable)
            {
                if (!_savedBreak.ContainsKey(joint))
                    _savedBreak[joint] = (joint.breakForce, joint.breakTorque);
                joint.breakForce = float.PositiveInfinity;
                joint.breakTorque = float.PositiveInfinity;
            }
            else if (_savedBreak.TryGetValue(joint, out var saved))
            {
                joint.breakForce = saved.Force;
                joint.breakTorque = saved.Torque;
            }
        }
        if (!unbreakable)
            _savedBreak.Clear();
    }

    /// <summary>
    /// Plan 2332: sets the break force and torque of the joint's physical joints (the joint mod scales them by the parts' masses). They reach the sim as a
    /// link's break force only for a joint between two vessels, as <see cref="SetUnbreakable"/>.
    /// </summary>
    public void SetBreakingForces(float breakForce, float breakTorque)
    {
        foreach (var joint in joints)
            if (joint != null)
            {
                joint.breakForce = breakForce;
                joint.breakTorque = breakTorque;
            }
    }

    /// <summary>Not a loader literal: the last <see cref="SetUnbreakable"/> state (a test reads it).</summary>
    public bool PeriapsisUnbreakable { get; private set; }

    private readonly Dictionary<ConfigurableJoint, (float Force, float Torque)> _savedBreak = new Dictionary<ConfigurableJoint, (float Force, float Torque)>();

    public void DestroyJoint()
    {
        foreach (var joint in joints)
            if (joint != null)
                Destroy(joint);
        joints.Clear();
    }

    /// <summary>
    /// Plan 1762: a joint between two parts (the attach nodes and the attach mode are kept). Plan 2123: and one rigid joint (every motion locked) on the host part's
    /// object, connected to the target's body, when both parts have one: the original's joint holds the two parts as one body, and the host's link reading
    /// (<c>NativeModuleProvider.SpecOf</c>) turns it into a rigid link between the two vessels when the parts are on different ones (Kerbal Attachment System's
    /// strut, telescopic joint and tow bar, undocked).
    /// </summary>
    public static PartJoint Create(Part host, Part target, AttachNode hostNode, AttachNode targetNode, AttachModes modes)
    {
        var joint = new PartJoint { Host = host, Target = target };
        if (host != null && target != null && host.rb != null && target.rb != null)
        {
            var rigid = host.gameObject.AddComponent<ConfigurableJoint>();
            rigid.PeriapsisRigidBar = true;
            rigid.xMotion = rigid.yMotion = rigid.zMotion = ConfigurableJointMotion.Locked;
            rigid.angularXMotion = rigid.angularYMotion = rigid.angularZMotion = ConfigurableJointMotion.Locked;
            rigid.connectedBody = target.rb;
            joint.joints.Add(rigid);
        }
        return joint;
    }
}


/// <summary>A part a test contract can name.</summary>
public class ModuleTestSubject : PartModule
{
    [KSPField]
    public bool isTestSubject = true;
}

/// <summary>A part test's conditions (the repeatability only).</summary>
public class PartTestConstraint
{
    public enum TestRepeatability
    {
        Once = 0,
        BodyAndSituation = 1,
        CelestialBody = 2,
        Always = 3,
    }
}

/// <summary>Kinds of money. Values [H].</summary>
public enum Currency
{
    Funds = 0,
    Science = 1,
    Reputation = 2,
}

/// <summary>A query the career strategies change a reward through. No strategy runs here: the input comes back unchanged [H].</summary>
public class CurrencyModifierQuery
{
    private readonly Dictionary<Currency, float> _input = new Dictionary<Currency, float>();

    public TransactionReasons reason { get; private set; }

    public static CurrencyModifierQuery RunQuery(TransactionReasons reason, float f0, float f1, float f2)
    {
        var q = new CurrencyModifierQuery { reason = reason };
        q._input[Currency.Funds] = f0;
        q._input[Currency.Science] = f1;
        q._input[Currency.Reputation] = f2;
        return q;
    }

    public float GetInput(Currency c) => _input.TryGetValue(c, out var v) ? v : 0f;

    public float GetEffectDelta(Currency c) => 0f;
}

/// <summary>Names for new crew.</summary>
public static class CrewGenerator
{
    /// <summary>A random name [H: the original's name tables are not data here; "Crew" and a number].</summary>
    public static string GetRandomName(ProtoCrewMember.Gender gender, System.Random generator) =>
        "Crew " + ((generator ?? new System.Random()).Next(1000, 10000)).ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>How a save is written over an existing one. Values [H].</summary>
public enum SaveMode
{
    OVERWRITE = 0,
    APPEND = 1,
    ABORT = 2,
}

/// <summary>Saving the game (the host saves; a mod's request is logged and not written [H]).</summary>
public static partial class GamePersistence
{
    public static string SaveGame(string saveFileName, string saveFolder, SaveMode saveMode)
    {
        Debug.Log("[GamePersistence] save requested: " + saveFolder + "/" + saveFileName + " (the host saves the game)");
        return saveFileName;
    }
}

/// <summary>The saved world's vessels and time.</summary>
public class FlightState
{
    public List<ProtoVessel> protoVessels = new List<ProtoVessel>();
    public double universalTime;
    public int activeVesselIdx;

    /// <summary>
    /// Plan 1934: whether a saved part already holds this flight id (KIS's CreatePart asks before it gives a dropped part a new one; the drop threw
    /// MissingMethodException without it). [H]: the stock check is over the saved parts of every protovessel.
    /// </summary>
    public bool ContainsFlightID(uint flightID)
    {
        foreach (var pv in protoVessels)
            foreach (var pp in pv.protoPartSnapshots)
                if (pp.flightID == flightID)
                    return true;
        return false;
    }
}

public partial class Game
{
    public FlightState flightState = new FlightState();
}

/// <summary>Building craft from files.</summary>
public static class ShipConstruction
{
    /// <summary>The crew a craft's manifest holds, read by a DLL that names the field (Scale.dll, plan 1768); none is set in the editor stand-in.</summary>
    public static VesselCrewManifest ShipManifest;

    /// <summary>The last craft node loaded.</summary>
    public static ConfigNode ShipConfig;

    private static uint _nextId = 0x10000000;

    /// <summary>A flight id no saved part uses.</summary>
    public static uint GetUniqueFlightID(FlightState flightState)
    {
        var used = new HashSet<uint>();
        if (flightState != null)
            foreach (var pv in flightState.protoVessels)
                foreach (var pp in pv.protoPartSnapshots)
                    used.Add(pp.flightID);
        while (used.Contains(_nextId))
            _nextId++;
        return _nextId++;
    }

    /// <summary>Reads a craft file's node; the host builds craft itself, so the result holds the name and node only [H].</summary>
    public static ShipConstruct LoadShip(string filePath)
    {
        ShipConfig = File.Exists(filePath) ? ConfigNode.Load(filePath) : null;
        return ShipConfig == null ? null : new ShipConstruct();
    }
}

public partial class ProtoPartModuleSnapshot
{
    /// <summary>The live module the snapshot was taken of (null for an unloaded part).</summary>
    public PartModule moduleRef;
}

/// <summary>
/// Plan 1931: the stock saved attach node (its id and the part it is attached to, as "id,partId"). KIS's PartSnapshot makes one for the surface node.
/// </summary>
public class AttachNodeSnapshot
{
    public string id = "";
    public uint attachedPartId;

    public AttachNodeSnapshot()
    {
    }

    public AttachNodeSnapshot(string value)
    {
        var parts = (value ?? "").Split(',');
        id = parts[0];
        if (parts.Length > 1 && uint.TryParse(parts[1], out var attached))
            attachedPartId = attached;
    }
}

public partial class ProtoPartSnapshot
{
    public ProtoPartSnapshot parent;
    public Vector3d position;
    // Plan 1931: the stock snapshot's attach nodes, surface attach node and symmetry links. KIS's PartSnapshot (KISAPIv1) makes a snapshot with them
    // (the surface node "attach,-1"); without these members its method cannot be compiled (TypeLoadException, then MissingFieldException). [H]: the
    // element types are the stock ones (List<AttachNodeSnapshot>, AttachNodeSnapshot, List<ProtoPartSnapshot>, List<int>).
    public List<AttachNodeSnapshot> attachNodes = new List<AttachNodeSnapshot>();
    public AttachNodeSnapshot srfAttachNode;
    public List<ProtoPartSnapshot> symLinks = new List<ProtoPartSnapshot>();
    public List<int> symLinkIdxs = new List<int>();
    public List<string> protoCrewNames = new List<string>();
    public List<ProtoCrewMember> protoModuleCrew = new List<ProtoCrewMember>();

    /// <summary>
    /// Plan 1937: the fields KIS's <c>KIS_Shared.CreatePart</c> sets on a snapshot it makes for a dropped item (the stock names and types: its parent's index in
    /// the vessel's part list, the rotation, the stage and attach fields, the flag). Missing, the drop stopped at the first store (MissingFieldException).
    /// [H]: the stock defaults are the ones a new snapshot has (-1 for the sequence and in-stage overrides).
    /// </summary>
    public int parentIdx;
    public Quaternion rotation = Quaternion.identity;
    public int stageIndex;
    public int defaultInverseStage;
    public int seqOverride = -1;
    public int inStageIndex = -1;
    public int attachMode;
    public bool attached;
    public string flagURL = "";

    /// <summary>
    /// Plan 1937: the stock <c>ProtoPartSnapshot.Load(Vessel, bool)</c> makes the live part of a snapshot. The stand-in makes it in the native host (a full
    /// instance of the part, its modules and model), which sets <see cref="LoadHook"/> for the length of a drop; with no hook there is no part to make and the
    /// result is null.
    /// </summary>
    public static Func<ProtoPartSnapshot, Vessel, Part> LoadHook;

    public Part Load(Vessel vessel, bool allowRecursion) => LoadHook?.Invoke(this, vessel);

    public ProtoPartSnapshot()
    {
    }

    /// <summary>The saved form of a live part.</summary>
    public ProtoPartSnapshot(Part part, ProtoVessel vessel)
    {
        pVesselRef = vessel;
        if (part == null)
            return;
        partName = part.partInfo?.name ?? "";
        partInfo = part.partInfo;
        flightID = part.flightID;
    }

    /// <summary>
    /// Plan 1934: the snapshot a part node makes (KIS's drop makes the dropped part this way, <c>KIS_Shared.CreatePart</c>, and threw MissingMethodException
    /// on the missing constructor). Takes the node's name [H: the stock constructor reads the whole node; the fields KIS reads next are set by its own code].
    /// </summary>
    public ProtoPartSnapshot(ConfigNode node, ProtoVessel vessel, Game game)
    {
        pVesselRef = vessel;
        if (node == null)
            return;
        partName = node.GetValue("name") ?? "";
    }

    public bool HasCrew(string crewName) => protoCrewNames.Contains(crewName) || protoModuleCrew.Exists(c => c.name == crewName);

    public void RemoveCrew(ProtoCrewMember crew)
    {
        protoModuleCrew.Remove(crew);
        if (crew != null)
            protoCrewNames.Remove(crew.name);
    }

    /// <summary>Writes the part's node (name, id and crew; the host saves the full part).</summary>
    public void Save(ConfigNode node)
    {
        node.AddValue("name", partName);
        node.AddValue("uid", flightID);
        foreach (var c in protoModuleCrew)
            node.AddValue("crew", c.name);
    }

    public void storePartRefs()
    {
    }
}

public partial class ProtoVessel
{
    public ProtoVessel()
    {
    }

    /// <summary>A saved vessel from its node (name, type and parts' names) [H: the host makes vessels; this is what the mod reads back].</summary>
    public ProtoVessel(ConfigNode node, Game game)
    {
        if (node == null)
            return;
        vesselName = node.GetValue("name") ?? "";
        if (Enum.TryParse<VesselType>(node.GetValue("type"), out var t))
            vesselType = t;
        foreach (var p in node.GetNodes("PART"))
            protoPartSnapshots.Add(new ProtoPartSnapshot { partName = p.GetValue("name") ?? "", pVesselRef = this });
    }

    /// <summary>The saved form of a live vessel.</summary>
    public ProtoVessel(Vessel vessel)
    {
        vesselRef = vessel;
        if (vessel == null)
            return;
        vesselName = vessel.vesselName;
        foreach (var p in vessel.parts)
            protoPartSnapshots.Add(new ProtoPartSnapshot(p, this));
    }

    public List<ProtoCrewMember> GetVesselCrew()
    {
        var crew = new List<ProtoCrewMember>();
        foreach (var p in protoPartSnapshots)
            crew.AddRange(p.protoModuleCrew);
        return crew;
    }

    /// <summary>Adds the vessel to the saved world (kept in the flight state; the host spawns nothing from it [H]).</summary>
    public void Load(FlightState st)
    {
        if (st != null && !st.protoVessels.Contains(this))
            st.protoVessels.Add(this);
    }

    public static ConfigNode CreateDiscoveryNode(DiscoveryLevels level, UntrackedObjectClass size, double lifeTime, double maxLifetime)
    {
        var n = new ConfigNode("DISCOVERY");
        n.AddValue("state", ((int)level).ToString(System.Globalization.CultureInfo.InvariantCulture));
        n.AddValue("lifetime", lifeTime);
        n.AddValue("refTime", maxLifetime);
        n.AddValue("size", ((int)size).ToString(System.Globalization.CultureInfo.InvariantCulture));
        return n;
    }

    public static ConfigNode CreatePartNode(string partName, uint id, params ProtoCrewMember[] crew)
    {
        var n = new ConfigNode("PART");
        n.AddValue("name", partName);
        n.AddValue("uid", id);
        if (crew != null)
            foreach (var c in crew)
                n.AddValue("crew", c?.name ?? "");
        return n;
    }

    public static ConfigNode CreateVesselNode(string vesselName, VesselType type, Orbit orbit, int rootPartIndex, ConfigNode[] partNodes, params ConfigNode[] additionalNodes)
    {
        var n = new ConfigNode("VESSEL");
        n.AddValue("name", vesselName);
        n.AddValue("type", type.ToString());
        n.AddValue("root", rootPartIndex);
        if (partNodes != null)
            foreach (var p in partNodes)
                n.AddNode(p);
        if (additionalNodes != null)
            foreach (var a in additionalNodes)
                n.AddNode(a);
        return n;
    }
}

/// <summary>A crew member's or vessel's log of what it did.</summary>
public class FlightLog
{
    /// <summary>What an entry records. Values [H].</summary>
    public enum EntryType
    {
        Launch = 0,
        Flight = 1,
        Suborbit = 2,
        Orbit = 3,
        Flyby = 4,
        Escape = 5,
        Land = 6,
        Recover = 7,
        ExitVessel = 8,
        BoardVessel = 9,
        PlantFlag = 10,
        Die = 11,
        Spawn = 12,
    }

    public class Entry
    {
        public string type = "";
        public string target = "";
        public int flight;
    }

    public List<Entry> Entries { get; } = new List<Entry>();

    public void AddEntry(string type, string target) => Entries.Add(new Entry { type = type ?? "", target = target ?? "" });

    public bool HasEntry(EntryType type, string target) => Entries.Exists(e => e.type == type.ToString() && e.target == (target ?? ""));
}

public partial class ProtoCrewMember
{
    public FlightLog careerLog = new FlightLog();
    public FlightLog flightLog = new FlightLog();
}

/// <summary>A vessel's log for this flight.</summary>
public class VesselTripLog
{
    public FlightLog Log = new FlightLog();

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Vessel, VesselTripLog> Logs = new System.Runtime.CompilerServices.ConditionalWeakTable<Vessel, VesselTripLog>();

    /// <summary>The vessel's log (one per vessel, kept while it lives).</summary>
    public static VesselTripLog FromVessel(Vessel v) => v == null ? new VesselTripLog() : Logs.GetValue(v, _ => new VesselTripLog());
}

public partial class Kerbal
{
    /// <summary>The portrait the crew camera draws into (none here).</summary>
    public RenderTexture avatarTexture;

    /// <summary>The vessel the crew member sits in.</summary>
    public Vessel InVessel => FlightGlobals.Vessels?.Find(v => v != null && v.GetVesselCrew().Contains(protoCrewMember));
}

/// <summary>One of a crew member's animations.</summary>
public class KerbalAnimationState
{
    public AnimationState State => null;
}

public partial class KerbalAnimationManager
{
    public KerbalAnimationState walkFwd = new KerbalAnimationState();
    public KerbalAnimationState walkLowGee = new KerbalAnimationState();
}

/// <summary>One of the instructor's animations, with its sound.</summary>
public class CharacterAnimationState
{
    public AnimationClip clip;
    public AudioClip audioClip;
}

/// <summary>The animated instructor of a screen (a portrait; nothing is drawn here).</summary>
public class KerbalInstructorBase : MonoBehaviour
{
    public string CharacterName = "";
    public Camera instructorCamera;
    public Material PortraitRenderMaterial;

    public virtual void SetupAnimations()
    {
    }
}

public class KerbalInstructor : KerbalInstructorBase
{
    public CharacterAnimationState anim_idle = new CharacterAnimationState();
    public CharacterAnimationState anim_idle_lookAround = new CharacterAnimationState();
    public CharacterAnimationState anim_idle_sigh = new CharacterAnimationState();
    public CharacterAnimationState anim_idle_wonder = new CharacterAnimationState();
    public CharacterAnimationState anim_true_thumbUp = new CharacterAnimationState();
    public CharacterAnimationState anim_true_thumbsUp = new CharacterAnimationState();
    public CharacterAnimationState anim_true_nodA = new CharacterAnimationState();
    public CharacterAnimationState anim_true_nodB = new CharacterAnimationState();
    public CharacterAnimationState anim_true_smileA = new CharacterAnimationState();
    public CharacterAnimationState anim_true_smileB = new CharacterAnimationState();
    public CharacterAnimationState anim_false_disappointed = new CharacterAnimationState();
    public CharacterAnimationState anim_false_disagreeA = new CharacterAnimationState();
    public CharacterAnimationState anim_false_disagreeB = new CharacterAnimationState();
    public CharacterAnimationState anim_false_disagreeC = new CharacterAnimationState();
    public CharacterAnimationState anim_false_sadA = new CharacterAnimationState();

    /// <summary>The last emote asked for (kept, not played).</summary>
    public CharacterAnimationState PeriapsisLastEmote { get; private set; }

    public void PlayEmote(CharacterAnimationState state) => PeriapsisLastEmote = state;
}

/// <summary>Mission control's instructor animator.</summary>
public class MCAvatarController : MonoBehaviour
{
    /// <summary>An animator trigger (a class, as the census reads the signatures that name it).</summary>
    public class AvatarState
    {
        public string triggerName = "";
    }

    /// <summary>An animation loop (a class, as the signatures name it).</summary>
    public class AvatarAnimation
    {
        public string animationName = "";
    }

    public AvatarAnimation animLoop_default = new AvatarAnimation { animationName = "default" };
    public AvatarAnimation animLoop_excited = new AvatarAnimation { animationName = "excited" };
    public AvatarState animTrigger_accept = new AvatarState { triggerName = "accept" };
    public AvatarState animTrigger_cancel = new AvatarState { triggerName = "cancel" };
    public AvatarState animTrigger_decline = new AvatarState { triggerName = "decline" };
    public AvatarState animTrigger_selectEasy = new AvatarState { triggerName = "selectEasy" };
    public AvatarState animTrigger_selectNormal = new AvatarState { triggerName = "selectNormal" };
    public AvatarState animTrigger_selectHard = new AvatarState { triggerName = "selectHard" };
}

/// <summary>The planetary system's manager (made ready once the bodies exist).</summary>
public partial class PSystemManager : MonoBehaviour
{
    private static PSystemManager _instance;

    public static PSystemManager Instance => _instance != null ? _instance : _instance = new GameObject("PSystemManager").AddComponent<PSystemManager>();

    /// <summary>Plan 1837: the stock planetary system prefab (Kopernicus's Injector reads it). The host owns no prefab asset, so it is null [H].</summary>
    public PSystem systemPrefab;

    /// <summary>Fired once the system is ready (the host fires it when the scene's addons have started).</summary>
    public EventVoid OnPSystemReady { get; } = new EventVoid("OnPSystemReady");

    /// <summary>Plan 1635 (host side): a new world's system: the listeners of an earlier one go with it.</summary>
    public static void PeriapsisReset() => _instance = null;
}

/// <summary>The planetary system's setup: the launch sites.</summary>
public partial class PSystemSetup : MonoBehaviour
{
    private static PSystemSetup _instance;

    public static PSystemSetup Instance => _instance != null ? _instance : _instance = new GameObject("PSystemSetup").AddComponent<PSystemSetup>();

    /// <summary>The launch sites. The stock pair by their loader names [H: the host does not mirror launch sites to the layer].</summary>
    public LaunchSite[] StockLaunchSites { get; } =
    {
        new LaunchSite { name = "LaunchPad", launchSiteName = "LaunchPad" },
        new LaunchSite { name = "Runway", launchSiteName = "Runway" },
    };

    public LaunchSite[] NonStockLaunchSites { get; } = Array.Empty<LaunchSite>();

    private readonly HashSet<string> _removedLaunchSites = new HashSet<string>();

    /// <summary>The launch sites still listed (a copy, as before; the stock arrays are never edited).</summary>
    public List<LaunchSite> LaunchSites
    {
        get
        {
            var sites = new List<LaunchSite>();
            foreach (var site in StockLaunchSites)
                if (!_removedLaunchSites.Contains(site.name))
                    sites.Add(site);
            return sites;
        }
    }

    /// <summary>
    /// Plan 1851: the stock call Kopernicus makes for a removed site (it returns a Boolean: true when the site was listed). It leaves the listed sites
    /// (<see cref="LaunchSites"/>) and, as the stock game, not the stock array.
    /// </summary>
    public bool RemoveLaunchSite(string siteName)
    {
        if (string.IsNullOrEmpty(siteName) || !LaunchSites.Exists(s => s.name == siteName))
            return false;
        _removedLaunchSites.Add(siteName);
        return true;
    }
}

/// <summary>A surface feature definition's per-body entry.</summary>
public class RocCBDefinition
{
    public string name = "";
    public List<string> biomes = new List<string>();
}

/// <summary>A surface feature definition.</summary>
public partial class ROCDefinition
{
    public string type = "";
    public List<RocCBDefinition> myCelestialBodies = new List<RocCBDefinition>();
}

public partial class ROCManager
{
    /// <summary>The surface feature definitions (none loaded here [H]).</summary>
    public List<ROCDefinition> rocDefinitions { get; } = new List<ROCDefinition>();
}

public partial class ResearchAndDevelopment
{
    private static readonly HashSet<AvailablePart> Experimental = new HashSet<AvailablePart>();

    public static void AddExperimentalPart(AvailablePart ap)
    {
        if (ap != null)
            Experimental.Add(ap);
    }

    public static void RemoveExperimentalPart(AvailablePart ap)
    {
        if (ap != null)
            Experimental.Remove(ap);
    }

    /// <summary>
    /// Whether a part can be used (plan 2055: its <c>TechRequired</c> is researched in the career the head handed over; everything when no tech gate is given).
    /// </summary>
    public static bool PartTechAvailable(AvailablePart ap) =>
        ResearchedNodes is not { } nodes || string.IsNullOrEmpty(ap?.TechRequired) || nodes.Contains(ap.TechRequired);

    /// <summary>Science for data of a size on a subject: the size scaled by the subject's value and what is left of its cap [P: the published
    /// diminishing-returns rule].</summary>
    public static float GetScienceValue(float dataAmount, ScienceSubject subject, float xmitScalar = 1f)
    {
        if (subject == null || subject.dataScale <= 0f)
            return 0f;
        var full = dataAmount / subject.dataScale * subject.subjectValue * xmitScalar;
        var left = Math.Max(0f, subject.scienceCap - subject.science);
        return Math.Min(full * subject.scientificValue, left);
    }
}

public partial class ScienceExperiment
{
    /// <summary>Unlocked unless the host says otherwise [H: every experiment, as in a sandbox].</summary>
    public bool IsUnlocked() => true;
}

public partial class ScienceSubject
{
    /// <summary>True when the subject's id names the situation (its id is experiment@BodySituationBiome).</summary>
    public bool IsFromSituation(ExperimentSituations situation)
    {
        var at = id?.IndexOf('@') ?? -1;
        return at >= 0 && id.IndexOf(situation.ToString(), at, StringComparison.Ordinal) >= 0;
    }
}

public static partial class ScienceUtil
{
    public static string GetBiomedisplayName(CelestialBody body, string biomeName) => biomeName ?? "";

    /// <summary>Splits a subject id (experiment@BodySituationBiome) into the experiment, the body, the situation and the biome.</summary>
    public static void GetExperimentFieldsFromScienceID(string scienceID, out string BodyName, out ExperimentSituations Situation, out string BiomeName)
    {
        GetExperimentFieldsFromScienceID(scienceID, out BodyName, out string situation, out BiomeName);
        Situation = Enum.TryParse<ExperimentSituations>(situation, out var s) ? s : ExperimentSituations.SrfLanded;
    }

    public static void GetExperimentFieldsFromScienceID(string scienceID, out string BodyName, out string Situation, out string BiomeName)
    {
        BodyName = Situation = BiomeName = "";
        var at = scienceID?.IndexOf('@') ?? -1;
        if (at < 0)
            return;
        var rest = scienceID.Substring(at + 1);
        foreach (ExperimentSituations s in Enum.GetValues(typeof(ExperimentSituations)))
        {
            var i = rest.IndexOf(s.ToString(), StringComparison.Ordinal);
            if (i < 0)
                continue;
            BodyName = rest.Substring(0, i);
            Situation = s.ToString();
            BiomeName = rest.Substring(i + Situation.Length);
            return;
        }
        BodyName = rest;
    }

    /// <summary>The vessel's science situation from its own situation and height (the published low/high split: the body's
    /// <c>scienceValues</c> thresholds when the host gives them, else 0 [H]).</summary>
    public static ExperimentSituations GetExperimentSituation(Vessel vessel)
    {
        if (vessel == null)
            return ExperimentSituations.InSpaceHigh;
        switch (vessel.situation)
        {
            case Vessel.Situations.LANDED:
            case Vessel.Situations.PRELAUNCH:
                return ExperimentSituations.SrfLanded;
            case Vessel.Situations.SPLASHED:
                return ExperimentSituations.SrfSplashed;
            case Vessel.Situations.FLYING:
                return ExperimentSituations.FlyingLow;
            default:
                return ExperimentSituations.InSpaceLow;
        }
    }
}

public partial class ScreenMessages
{
    private static ScreenMessages _instance;

    public static ScreenMessages Instance => _instance != null ? _instance : _instance = new GameObject("ScreenMessages").AddComponent<ScreenMessages>();

    /// <summary>The messages posted (the host's record).</summary>
    public List<ScreenMessage> ActiveMessages => Periapsis.ModHost.Native.Game.GameHooks.Messages;
}

public partial class LoadingScreen
{
    public partial class LoadingScreenState
    {
        /// <summary>The loading tips (a mod adds its own).</summary>
        public string[] tips = Array.Empty<string>();
    }
}

/// <summary>The map's vessel type filter.</summary>
public class MapViewFiltering
{
    [Flags]
    public enum VesselTypeFilter
    {
        None = 0,
        Debris = 1,
        Unknown = 2,
        SpaceObjects = 4,
        Probes = 8,
        Rovers = 16,
        Landers = 32,
        Ships = 64,
        Stations = 128,
        Bases = 256,
        EVAs = 512,
        Flags = 1024,
        Plane = 2048,
        Relay = 4096,
        All = ~0,
    }

    public class FilterButton
    {
        public KSP.UI.Screens.TrackingStationObjectButton button;
    }

    public static MapViewFiltering Instance = new MapViewFiltering();

    public FilterButton[] FilterButtons = Array.Empty<FilterButton>();
}

/// <summary>Draws a target's orbit (nothing is drawn).</summary>
public class OrbitTargetRenderer : MonoBehaviour
{
    public void Cleanup()
    {
    }
}

public partial class ContractOrbitRenderer
{
    public static ContractOrbitRenderer Setup(Contracts.Contract contract, Orbit orbit, bool activeDraw = true) => new ContractOrbitRenderer();
}

public static partial class GameEvents
{
    public static EventData<MapViewFiltering.VesselTypeFilter> OnMapViewFiltersModified = new EventData<MapViewFiltering.VesselTypeFilter>("OnMapViewFiltersModified");
    public static EventData<PartJoint, float> onPartJointBreak = new EventData<PartJoint, float>("onPartJointBreak");

    public static EventData<HostTargetAction<RDTech, RDTech.OperationResult>> OnTechnologyResearched =
        new EventData<HostTargetAction<RDTech, RDTech.OperationResult>>("OnTechnologyResearched");

    /// <summary>A game event by its name (a static field of this class holding that name), or null.</summary>
    public static T FindEvent<T>(string eventName) where T : class
    {
        foreach (var f in typeof(GameEvents).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            if (f.Name == eventName && f.GetValue(null) is T e)
                return e;
        return null;
    }
}

namespace DDSHeaders
{
    /// <summary>The DDS signature and FourCC codes ([C]: the format's public specification).</summary>
    public static partial class DDSValues
    {
        public static uint uintMagic = 0x20534444; // "DDS "
        public static uint uintDXT1 = 0x31545844; // "DXT1"
        public static uint uintDXT3 = 0x33545844; // "DXT3"
        public static uint uintDXT5 = 0x35545844; // "DXT5"
        public static uint uintDX10 = 0x30315844; // "DX10"
    }

    /// <summary>The pixel format block of a DDS header (32 bytes).</summary>
    public class DDSPixelFormat
    {
        public uint dwSize;
        public uint dwFlags;
        public uint dwFourCC;
        public uint dwRGBBitCount;
        public uint dwRBitMask;
        public uint dwGBitMask;
        public uint dwBBitMask;
        public uint dwABitMask;

        public DDSPixelFormat(BinaryReader reader)
        {
            dwSize = reader.ReadUInt32();
            dwFlags = reader.ReadUInt32();
            dwFourCC = reader.ReadUInt32();
            dwRGBBitCount = reader.ReadUInt32();
            dwRBitMask = reader.ReadUInt32();
            dwGBitMask = reader.ReadUInt32();
            dwBBitMask = reader.ReadUInt32();
            dwABitMask = reader.ReadUInt32();
        }
    }

    /// <summary>The 124-byte DDS header after the signature.</summary>
    public partial class DDSHeader
    {
        public uint size;
        public uint dwFlags;
        public uint dwHeight;
        public uint dwWidth;
        public uint dwPitchOrLinearSize;
        public uint dwDepth;
        public uint dwMipMapCount;
        public uint[] dwReserved1 = new uint[11];
        public DDSPixelFormat ddspf;
        public uint dwCaps;
        public uint dwCaps2;
        public uint dwCaps3;
        public uint dwCaps4;
        public uint dwReserved2;

        public DDSHeader(BinaryReader reader)
        {
            size = reader.ReadUInt32();
            dwFlags = reader.ReadUInt32();
            dwHeight = reader.ReadUInt32();
            dwWidth = reader.ReadUInt32();
            dwPitchOrLinearSize = reader.ReadUInt32();
            dwDepth = reader.ReadUInt32();
            dwMipMapCount = reader.ReadUInt32();
            for (var i = 0; i < 11; i++)
                dwReserved1[i] = reader.ReadUInt32();
            ddspf = new DDSPixelFormat(reader);
            dwCaps = reader.ReadUInt32();
            dwCaps2 = reader.ReadUInt32();
            dwCaps3 = reader.ReadUInt32();
            dwCaps4 = reader.ReadUInt32();
            dwReserved2 = reader.ReadUInt32();
        }
    }

    /// <summary>The 20-byte extension header of a DX10 DDS file.</summary>
    public partial class DDSHeaderDX10
    {
        public uint dxgiFormat;
        public uint resourceDimension;
        public uint miscFlag;
        public uint arraySize;
        public uint reserved;

        public DDSHeaderDX10(BinaryReader reader)
        {
            dxgiFormat = reader.ReadUInt32();
            resourceDimension = reader.ReadUInt32();
            miscFlag = reader.ReadUInt32();
            arraySize = reader.ReadUInt32();
            reserved = reader.ReadUInt32();
        }
    }
}

namespace KSPAchievements
{
    public class CelestialBodyEscape : ProgressNode
    {
    }

    public class CelestialBodyFlyby : ProgressNode
    {
    }

    public class CelestialBodyLanding : ProgressNode
    {
    }

    public class CelestialBodyOrbit : ProgressNode
    {
    }

    public class CelestialBodyReturn : ProgressNode
    {
    }

    public class CelestialBodySplashdown : ProgressNode
    {
    }

    public class BaseConstruction : ProgressNode
    {
    }

    public class Docking : ProgressNode
    {
    }

    public class Rendezvous : ProgressNode
    {
    }

    public class Spacewalk : ProgressNode
    {
    }

    public class SurfaceEVA : ProgressNode
    {
    }

    public partial class CelestialBodySubtree
    {
        public CelestialBodyEscape escape = new CelestialBodyEscape();
        public CelestialBodyFlyby flyBy = new CelestialBodyFlyby();
        public CelestialBodyLanding landing = new CelestialBodyLanding();
        public CelestialBodyOrbit orbit = new CelestialBodyOrbit();
        public CelestialBodyReturn returnFromFlyby = new CelestialBodyReturn();
        public CelestialBodyReturn returnFromOrbit = new CelestialBodyReturn();
        public CelestialBodyReturn returnFromSurface = new CelestialBodyReturn();
        public CelestialBodySplashdown splashdown = new CelestialBodySplashdown();
        public BaseConstruction baseConstruction = new BaseConstruction();
        public Docking docking = new Docking();
        public Rendezvous rendezvous = new Rendezvous();
        public Spacewalk spacewalk = new Spacewalk();
        public SurfaceEVA surfaceEVA = new SurfaceEVA();
    }
}

namespace FinePrint
{
    public partial class Waypoint
    {
        /// <summary>The waypoint's map marker (none is drawn).</summary>
        public KSP.UI.Screens.Mapview.MapNode node;
    }

    public partial class WaypointManager
    {
        /// <summary>A random point on a body: latitude and longitude from the generator, uniform over the sphere [H: the original also avoids water
        /// and may keep to land; the stand-in has no ocean map].</summary>
        public static void ChooseRandomPosition(out double latitude, out double longitude, string celestialName, bool waterAllowed, bool equatorial, System.Random generator)
        {
            generator ??= new System.Random();
            latitude = equatorial ? 0.0 : Math.Asin(2.0 * generator.NextDouble() - 1.0) * 180.0 / Math.PI;
            longitude = generator.NextDouble() * 360.0 - 180.0;
        }
    }

    namespace Utilities
    {
        public static partial class VesselUtilities
        {
            /// <summary>The seats the vessel's parts have.</summary>
            public static int ActualCrewCapacity(Vessel vessel)
            {
                var n = 0;
                if (vessel != null)
                    foreach (var p in vessel.parts)
                        n += p.CrewCapacity;
                return n;
            }

            /// <summary>Whether the vessel has a part launched after the id (the stand-in compares the part flight ids [H]).</summary>
            public static bool VesselLaunchedAfterID(uint ID, Vessel vessel, params string[] partsToIgnore)
            {
                if (vessel == null)
                    return false;
                foreach (var p in vessel.parts)
                    if (p.flightID > ID && (partsToIgnore == null || Array.IndexOf(partsToIgnore, p.partInfo?.name) < 0))
                        return true;
                return false;
            }
        }
    }
}

namespace Contracts
{
    /// <summary>
    /// Plan 1635: a minimal contract system. The host lists the mods' contract classes in <see cref="ContractTypes"/> (every concrete subclass of
    /// <see cref="Contract"/> in a loaded mod assembly, as the original finds them by reflection [P]); <see cref="PeriapsisOffer"/> asks each type to generate
    /// one contract per prestige level, and those that generate are offered. Accepting, declining and completing go through the contract's own methods.
    /// What the original adds (weights per body and agency, the offer limits by reputation, expiry, rewards into the career) is not done here [H].
    /// </summary>
    public partial class ContractSystem
    {
        private int _seed = 1;

        /// <summary>Offers contracts of every registered type: up to <paramref name="perPrestige"/> generation attempts for each prestige level. Returns those
        /// offered this call. <paramref name="guard"/> runs each of the mod's calls (an exception is the mod's and is logged there).</summary>
        public List<Contract> PeriapsisOffer(Func<Func<Contract>, Contract> guard, int perPrestige = 1)
        {
            var offered = new List<Contract>();
            foreach (var type in ContractTypes.ToArray())
            {
                if (type.IsAbstract || type.ContainsGenericParameters)
                    continue;
                foreach (Contract.ContractPrestige prestige in Enum.GetValues(typeof(Contract.ContractPrestige)))
                    for (var i = 0; i < perPrestige; i++)
                    {
                        var seed = _seed++;
                        var c = guard(() => Contract.Generate(type, prestige, seed, Contract.State.Offered));
                        if (c == null)
                            continue;
                        Contracts.Add(c);
                        offered.Add(c);
                        guard(() =>
                        {
                            c.PeriapsisOffered();
                            return c;
                        });
                    }
            }
            return offered;
        }
    }

    public partial class Contract
    {
        /// <summary>Plan 1635 (host side): the contract is now offered: registered and told so.</summary>
        public void PeriapsisOffered()
        {
            OnRegister();
            OnOffered();
        }
    }

    public partial interface IContractParameterHost
    {
        int ParameterCount { get; }

        IContractParameterHost Parent { get; }

        ContractParameter this[int index] { get; }

        ContractParameter GetParameter(int index);

        ContractParameter AddParameter(ContractParameter parameter, string id = null);

        void ParameterStateUpdate(ContractParameter parameter);
    }

    public partial class Contract
    {
        /// <summary>A contract hosts the top of its parameter tree: no parent.</summary>
        public IContractParameterHost Parent => null;

        public ContractParameter this[int index] => GetParameter(index);

        /// <summary>A parameter changed state: the contract's handler hears it, and when every required parameter is complete the contract is.</summary>
        public void ParameterStateUpdate(ContractParameter p)
        {
            OnParameterStateChange(p);
            if (ContractState != State.Active)
                return;
            foreach (var c in AllParameters)
                if (!c.Optional && c.State != ParameterState.Complete)
                    return;
            Complete();
        }

        /// <summary>Completes the contract (the career rewards are the host's [H]).</summary>
        public bool Complete()
        {
            dateFinished = GameTime;
            SetState(State.Completed);
            OnCompleted();
            OnFinished();
            return true;
        }
    }

    public partial class ContractParameter
    {
        public void ParameterStateUpdate(ContractParameter p)
        {
            OnParameterStateChange(p);
            Parent?.ParameterStateUpdate(this);
        }
    }

    /// <summary>Back stories for generated crew contracts.</summary>
    public static class TextGen
    {
        /// <summary>One plain sentence [H: the original's story tables are not data here].</summary>
        public static string GenerateBackStories(string contractType, string agentName, string topic, string subject, int seed, bool allowGenericIntroduction,
            bool allowGenericProblem, bool allowGenericConclusion) =>
            agentName + ": " + topic + " " + subject + ".";
    }

    namespace Agents
    {
        public partial class Agent
        {
            public string Title { get; set; } = "";

            /// <summary>The agency's logo (by its file name; no pixels are loaded [H]).</summary>
            public Texture2D Logo { get; set; }

            public Texture2D LogoScaled { get; set; }

            public string LogoURL { get; set; } = "";

            public string Description { get; set; } = "";

            /// <summary>Plan 1635: the AGENT node's name as written (often a localisation tag; <see cref="Name"/> is its text).</summary>
            public string PeriapsisConfigName { get; set; } = "";

            public List<string> Mentalities { get; set; } = new List<string>();
        }

        public partial class AgentList
        {
            private readonly List<Agent> _agencies = new List<Agent>();

            /// <summary>The agencies: the AGENT nodes of the loaded configs (read on first ask).</summary>
            public List<Agent> Agencies
            {
                get
                {
                    PeriapsisEnsureLoaded();
                    return _agencies;
                }
            }

            /// <summary>An agency for a contract: the contract's own, else the first [H: the original weighs agency mentalities].</summary>
            public Agent GetSuitableAgentForContract(Contract contract) => contract?.agent ?? (Agencies.Count > 0 ? Agencies[0] : null);
        }
    }

    namespace Parameters
    {
        /// <summary>Test a part (the stock part-test parameter).</summary>
        public class PartTest : ContractParameter
        {
            public AvailablePart tgtPartInfo;

            public PartTest()
            {
            }

            public PartTest(AvailablePart tgtPart, string testNotes, PartTestConstraint.TestRepeatability repeatability, CelestialBody body, Vessel.Situations situation,
                string location, bool requiresStaging)
            {
                tgtPartInfo = tgtPart;
            }
        }

        /// <summary>Reach a situation (the stock parameter).</summary>
        public class ReachSituation : ContractParameter
        {
            public static string GetTitleStringShort(Vessel.Situations situation) => situation.ToString().ToLowerInvariant();
        }
    }
}

namespace KSP.UI
{
    public partial class UIRadioButton
    {
        public enum State
        {
            False = 0,
            True = 1,
        }

        public enum CallType
        {
            USER = 0,
            APPLICATION = 1,
            APPLICATIONSILENT = 2,
        }

        /// <summary>The on/off event (the button, why, the pointer).</summary>
        public class StateChangeEvent2<T0, T1, T2> : UnityEngine.Events.UnityEvent<T0, T1, T2>
        {
        }

        public StateChangeEvent2<UIRadioButton, CallType, UnityEngine.EventSystems.PointerEventData> onTrueBtn =
            new StateChangeEvent2<UIRadioButton, CallType, UnityEngine.EventSystems.PointerEventData>();

        public StateChangeEvent2<UIRadioButton, CallType, UnityEngine.EventSystems.PointerEventData> onFalseBtn =
            new StateChangeEvent2<UIRadioButton, CallType, UnityEngine.EventSystems.PointerEventData>();

        public State CurrentState { get; private set; }

        public void SetState(State st, CallType callType, UnityEngine.EventSystems.PointerEventData data, bool callChildren = true)
        {
            CurrentState = st;
            if (callType == CallType.APPLICATIONSILENT)
                return;
            (st == State.True ? onTrueBtn : onFalseBtn).Invoke(this, callType, data);
        }
    }

    /// <summary>An image with named states (kept, not drawn).</summary>
    public class UIStateImage : MonoBehaviour
    {
        [Serializable]
        public class ImageState
        {
            public string name = "";
            public Sprite sprite;

            public ImageState()
            {
            }
        }

        public UnityEngine.UI.Image image;
        public ImageState[] states = Array.Empty<ImageState>();

        public int PeriapsisState { get; private set; }

        public void SetState(int index) => PeriapsisState = index;

        public void SetState(string name) => PeriapsisState = Math.Max(0, Array.FindIndex(states, s => s.name == name));
    }

    /// <summary>One item of a list.</summary>
    public class UIListItem : MonoBehaviour
    {
        public object Data;
    }

    /// <summary>A list entry: its datum and its item.</summary>
    public class UIListData<T>
    {
        public T data;
        public UIListItem listItem;

        public UIListData(T data, UIListItem listItem)
        {
            this.data = data;
            this.listItem = listItem;
        }
    }

    /// <summary>A list of items of a kind. Its entries are a private list of list data (Contract Configurator finds that field by its type, plan 1635).</summary>
    public class UIList<T> : MonoBehaviour where T : UIListItem
    {
        public RectTransform listAnchor;

        private readonly List<UIListData<T>> listData = new List<UIListData<T>>();

        internal List<UIListData<T>> PeriapsisData => listData;

        public int Count => listData.Count;
    }

    /// <summary>A list of items (mission control's contract list). It holds a typed list as a private field (Contract Configurator finds the field by its
    /// type and reads the entries through it, plan 1635).</summary>
    public class UIList : MonoBehaviour
    {
        private UIList<UIListItem> childUIList;

        private UIList<UIListItem> Child => childUIList != null ? childUIList : childUIList = gameObject.AddComponent<UIList<UIListItem>>();

        public int Count => Child.Count;

        public void AddItem(UIListItem item, bool force = false) => Child.PeriapsisData.Add(new UIListData<UIListItem>(item, item));

        public bool RemoveItem(UIListItem item, bool deleteItem = true) => Child.PeriapsisData.RemoveAll(d => d.listItem == item) > 0;

        public void Clear(bool deleteItems = true) => Child.PeriapsisData.Clear();

        public int GetIndex(UIListItem item) => Child.PeriapsisData.FindIndex(d => d.listItem == item);

        public List<UIListData<UIListItem>>.Enumerator GetEnumerator() => Child.PeriapsisData.GetEnumerator();
    }
    /// <summary>A list with folding headers.</summary>
    public partial class UICascadingList : MonoBehaviour
    {
        public class CascadingListItem
        {
            public List<UIListItem> items { get; } = new List<UIListItem>();
        }
    }
}

namespace KSP.UI.Screens.Mapview
{
    /// <summary>A map marker (none is drawn).</summary>
    public class MapNode : MonoBehaviour
    {
        /// <summary>Plan 1857: Kopernicus's orbit icon patch sets the marker's icon and material; the stand-in keeps none (nothing is drawn).</summary>
        public void SetIcon(UnityEngine.Sprite icon, UnityEngine.Material material)
        {
        }
    }
}

namespace KSP.UI.Screens
{
    /// <summary>The flight contracts window (the type and its instance).</summary>
    public class ContractsApp : MonoBehaviour
    {
        public static ContractsApp Instance;

        /// <summary>The contract list's entries by contract (Contract Configurator finds this field by its type, plan 1635; kept empty: no flight contracts
        /// window is drawn).</summary>
        private Dictionary<Guid, UICascadingList.CascadingListItem> contractList = new Dictionary<Guid, UICascadingList.CascadingListItem>();

        internal int PeriapsisCount => contractList.Count;
    }

    /// <summary>A tracking station filter button.</summary>
    public class TrackingStationObjectButton : MonoBehaviour
    {
        public UnityEngine.UI.Button.ButtonClickedEvent OnClickLeft = new UnityEngine.UI.Button.ButtonClickedEvent();
        public UnityEngine.UI.Button.ButtonClickedEvent OnClickRight = new UnityEngine.UI.Button.ButtonClickedEvent();
        public Sprite spriteTrue;
        public Sprite spriteFalse;

        public bool PeriapsisState { get; private set; }

        public void SetState(bool st) => PeriapsisState = st;
    }

    /// <summary>The message list of the space centre and flight (kept; the head shows none yet [H]).</summary>
    public class MessageSystem : MonoBehaviour
    {
        public class Message
        {
            public string messageTitle;
            public string message;
            public bool IsRead;
            public MessageSystemButton button;
            public MessageSystemButton.MessageButtonColor color;
            public MessageSystemButton.ButtonIcons icon;

            public Message(string title, string message, MessageSystemButton.MessageButtonColor color, MessageSystemButton.ButtonIcons icon)
            {
                messageTitle = title;
                this.message = message;
                this.color = color;
                this.icon = icon;
            }
        }

        private static MessageSystem _instance;

        public static MessageSystem Instance => _instance != null ? _instance : _instance = new GameObject("MessageSystem").AddComponent<MessageSystem>();

        public List<Message> PeriapsisMessages { get; } = new List<Message>();

        /// <summary>The message buttons (Contract Configurator finds this field by its type, plan 1635).</summary>
        private List<MessageSystemButton> messageList = new List<MessageSystemButton>();

        public void AddMessage(Message message, bool animate = true)
        {
            if (message == null)
                return;
            message.button ??= new GameObject("MessageSystemButton").AddComponent<MessageSystemButton>();
            message.button.message = message;
            PeriapsisMessages.Add(message);
            messageList.Add(message.button);
            Debug.Log("[message] " + message.messageTitle + ": " + message.message);
        }

        public void DiscardMessage(MessageSystemButton button)
        {
            PeriapsisMessages.RemoveAll(m => m.button == button);
            messageList.Remove(button);
        }

        public List<Message> FindMessages(Func<Message, bool> match) => PeriapsisMessages.FindAll(m => match == null || match(m));
    }

    public class MessageSystemButton : MonoBehaviour
    {
        public enum MessageButtonColor
        {
            RED = 0,
            YELLOW = 1,
            GREEN = 2,
            BLUE = 3,
            ORANGE = 4,
        }

        public enum ButtonIcons
        {
            ALERT = 0,
            COMPLETE = 1,
            FAIL = 2,
            MESSAGE = 3,
            DEADLINE = 4,
            ACHIEVE = 5,
        }

        public MessageSystem.Message message;
    }

    /// <summary>One contract in mission control's list.</summary>
    public class MCListItem : MonoBehaviour
    {
        public UIListItem container;
        public UIStateImage difficulty;
        public UnityEngine.UI.RawImage logoSprite;
        public UIRadioButton radioButton;
        public TMPro.TextMeshProUGUI title;

        public Contracts.Contract PeriapsisContract { get; private set; }

        public void Setup(Contracts.Contract contract, string label)
        {
            PeriapsisContract = contract;
            if (title != null)
                title.text = label;
        }
    }

    /// <summary>
    /// Mission control: the screen that offers, lists and archives contracts. The screen's objects exist and keep what a mod puts in them; nothing is
    /// drawn (the head lists the contract system's contracts itself). <see cref="RebuildContractList"/> fills the list from the contract system.
    /// </summary>
    public class MissionControl : MonoBehaviour
    {
        public enum DisplayMode
        {
            Available = 0,
            Active = 1,
            Archive = 2,
        }

        public class MissionSelection
        {
            public bool available;
            public Contracts.Contract contract;
            public UIListItem listItem;

            public MissionSelection(bool available, Contracts.Contract contract, UIListItem listItem)
            {
                this.available = available;
                this.contract = contract;
                this.listItem = listItem;
            }
        }

        private static MissionControl _instance;

        public static MissionControl Instance => _instance;

        /// <summary>Plan 1635 (host side): makes the screen (the space centre's mission control building opens it).</summary>
        public static MissionControl PeriapsisOpen()
        {
            if (_instance == null)
            {
                _instance = new GameObject("MissionControl").AddComponent<MissionControl>();
                _instance.PeriapsisBuild();
            }
            return _instance;
        }

        /// <summary>Plan 1635 (host side): closes the screen.</summary>
        public static void PeriapsisClose() => _instance = null;

        public MCAvatarController avatarController;
        public UnityEngine.UI.Button btnAccept;
        public UnityEngine.UI.Button btnAgentBack;
        public UnityEngine.UI.Button btnCancel;
        public UnityEngine.UI.Button btnDecline;
        public TMPro.TextMeshProUGUI contractText;
        public UnityEngine.UI.ScrollRect contractTextRect;
        public DisplayMode displayMode = DisplayMode.Available;
        public UnityEngine.UI.RawImage logoRenderer;
        public RectTransform panelView;
        public MCListItem PrfbMissionListItem;
        public UIList scrollListContracts;
        public MissionSelection selectedMission;
        public TMPro.TextMeshProUGUI textContractInfo;
        public TMPro.TextMeshProUGUI textDateInfo;
        public TMPro.TextMeshProUGUI textMCStats;
        public RectTransform toggleArchiveGroup;
        public UnityEngine.UI.Toggle toggleDisplayModeActive;
        public UnityEngine.UI.Toggle toggleDisplayModeArchive;
        public UnityEngine.UI.Toggle toggleDisplayModeAvailable;

        private void PeriapsisBuild()
        {
            var go = gameObject;
            avatarController = go.AddComponent<MCAvatarController>();
            btnAccept = new GameObject("btnAccept").AddComponent<UnityEngine.UI.Button>();
            btnAgentBack = new GameObject("btnAgentBack").AddComponent<UnityEngine.UI.Button>();
            btnCancel = new GameObject("btnCancel").AddComponent<UnityEngine.UI.Button>();
            btnDecline = new GameObject("btnDecline").AddComponent<UnityEngine.UI.Button>();
            contractText = new GameObject("contractText").AddComponent<TMPro.TextMeshProUGUI>();
            contractTextRect = new GameObject("contractTextRect").AddComponent<UnityEngine.UI.ScrollRect>();
            logoRenderer = new GameObject("logoRenderer").AddComponent<UnityEngine.UI.RawImage>();
            panelView = new GameObject("panelView").AddComponent<RectTransform>();
            toggleArchiveGroup = new GameObject("toggleArchiveGroup").AddComponent<RectTransform>();
            scrollListContracts = new GameObject("scrollListContracts").AddComponent<UIList>();
            textContractInfo = new GameObject("textContractInfo").AddComponent<TMPro.TextMeshProUGUI>();
            textDateInfo = new GameObject("textDateInfo").AddComponent<TMPro.TextMeshProUGUI>();
            textMCStats = new GameObject("textMCStats").AddComponent<TMPro.TextMeshProUGUI>();
            toggleDisplayModeActive = new GameObject("toggleDisplayModeActive").AddComponent<UnityEngine.UI.Toggle>();
            toggleDisplayModeArchive = new GameObject("toggleDisplayModeArchive").AddComponent<UnityEngine.UI.Toggle>();
            toggleDisplayModeAvailable = new GameObject("toggleDisplayModeAvailable").AddComponent<UnityEngine.UI.Toggle>();
            // Plan 1636: the display-mode toggles sit in a sorting group under the screen, each with a text child. Contract Configurator finds them by
            // these names (its literals "Sorting Group", "Toggle Available", "Text") and clones the available toggle into a "Toggle All"; with no
            // such children its screen script threw every frame [names: C, the mod's strings; the active/archive names and the layout: H].
            var sorting = new GameObject("Sorting Group");
            sorting.transform.SetParent(go.transform, false);
            sorting.AddComponent<RectTransform>();
            sorting.AddComponent<UnityEngine.UI.ToggleGroup>();
            foreach (var (toggle, name) in new[] { (toggleDisplayModeAvailable, "Toggle Available"), (toggleDisplayModeActive, "Toggle Active"), (toggleDisplayModeArchive, "Toggle Archive") })
            {
                toggle.gameObject.name = name;
                toggle.transform.SetParent(sorting.transform, false);
                if (toggle.GetComponent<RectTransform>() == null)
                    toggle.gameObject.AddComponent<RectTransform>();
                var text = new GameObject("Text");
                text.transform.SetParent(toggle.transform, false);
                text.AddComponent<TMPro.TextMeshProUGUI>();
                if (text.GetComponent<RectTransform>() == null)
                    text.AddComponent<RectTransform>();
                var background = new GameObject("Background"); // plan 1636: the mod resizes it (its literal)
                background.transform.SetParent(toggle.transform, false);
                background.AddComponent<RectTransform>();
                var check = new GameObject("Checkmark"); // plan 1636: the mod moves it (its literal)
                check.transform.SetParent(background.transform, false);
                check.AddComponent<RectTransform>();
            }
            foreach (var t in new Component[] { textMCStats, textContractInfo, textDateInfo, contractText })
                if (t.GetComponent<RectTransform>() == null)
                    t.gameObject.AddComponent<RectTransform>(); // plan 1636: the mod moves the stats text
            var prefab = new GameObject("MCListItem");
            PrfbMissionListItem = prefab.AddComponent<MCListItem>();
            PrfbMissionListItem.container = prefab.AddComponent<UIListItem>();
            PrfbMissionListItem.radioButton = prefab.AddComponent<UIRadioButton>();
            prefab.AddComponent<UnityEngine.UI.Image>(); // plan 1636: the item's own image (the mod sets a group row's sprite on it)
            prefab.AddComponent<UnityEngine.UI.LayoutElement>(); // plan 1636: the mod sets the row's height to its title's
            // Plan 1636: the item's parts are children of the item (the mod hides the difficulty object and sets its image's sprite; on the item
            // itself that hid the whole item) [H: the original's layout].
            GameObject Child(string name)
            {
                var c = new GameObject(name);
                c.transform.SetParent(prefab.transform, false);
                c.AddComponent<RectTransform>();
                return c;
            }
            var difficulty = Child("difficulty");
            PrfbMissionListItem.difficulty = difficulty.AddComponent<UIStateImage>();
            // Plan 1636: one state per prestige (the mod sets the sprites of states 0 to 2) [names: H].
            PrfbMissionListItem.difficulty.states = new[]
            {
                new UIStateImage.ImageState { name = "Trivial" }, new UIStateImage.ImageState { name = "Significant" }, new UIStateImage.ImageState { name = "Exceptional" },
            };
            PrfbMissionListItem.difficulty.image = difficulty.AddComponent<UnityEngine.UI.Image>();
            PrfbMissionListItem.title = Child("Text").AddComponent<TMPro.TextMeshProUGUI>(); // plan 1636: the mod moves its "Text" child [name: C, its literal; that it is the title: H]
            PrfbMissionListItem.logoSprite = Child("logo").AddComponent<UnityEngine.UI.RawImage>();
        }

        /// <summary>The contracts listed for the display mode.</summary>
        public List<Contracts.Contract> PeriapsisListed { get; } = new List<Contracts.Contract>();

        public void ClearInfoPanel()
        {
            selectedMission = null;
            if (contractText != null)
                contractText.text = "";
        }

        public void OnClickAvailable(bool st)
        {
            if (st)
            {
                displayMode = DisplayMode.Available;
                RebuildContractList();
            }
        }

        public void OnClickActive(bool st)
        {
            if (st)
            {
                displayMode = DisplayMode.Active;
                RebuildContractList();
            }
        }

        public void OnClickArchive(bool st)
        {
            if (st)
            {
                displayMode = DisplayMode.Archive;
                RebuildContractList();
            }
        }

        /// <summary>Lists the contract system's contracts of the display mode (offered, active, or finished).</summary>
        public void RebuildContractList()
        {
            PeriapsisListed.Clear();
            scrollListContracts?.Clear(true);
            var system = Contracts.ContractSystem.Instance;
            IEnumerable<Contracts.Contract> source = displayMode == DisplayMode.Archive ? system.ContractsFinished : system.Contracts;
            foreach (var c in source)
            {
                var keep = displayMode switch
                {
                    DisplayMode.Available => c.ContractState == Contracts.Contract.State.Offered,
                    DisplayMode.Active => c.ContractState == Contracts.Contract.State.Active,
                    _ => true,
                };
                if (!keep)
                    continue;
                PeriapsisListed.Add(c);
                var item = new GameObject("MCListItem").AddComponent<UIListItem>();
                item.Data = new MissionSelection(displayMode == DisplayMode.Available, c, item);
                scrollListContracts?.AddItem(item);
            }
        }

        public void UpdateInfoPanelContract(Contracts.Contract contract)
        {
            if (contractText != null)
                contractText.text = contract == null ? "" : contract.Title + "\n" + contract.Description;
        }

        public void UpdateInfoPanelAgent(Contracts.Agents.Agent agent)
        {
            if (contractText != null)
                contractText.text = agent == null ? "" : agent.Name + "\n" + agent.Description;
        }

        public void UpdateInstructor(MCAvatarController.AvatarState state, MCAvatarController.AvatarAnimation animation)
        {
        }
    }
}
