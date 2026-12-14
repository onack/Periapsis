// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Members the background-simulation and life-support mod (GameData/Kerbalism, Kerbalism.dll) binds that no other mod in the corpus needed. Signatures
// from modsigs over the mod's DLL; behaviour from the modder API reference and the mod's published source where the mod relies on it, inert otherwise
// ([H] where a value is the host's choice). Every name is a loader literal.

public partial class AvailablePart
{
    /// <summary>The icon's scale in the part list (drawn by the head, kept).</summary>
    public float iconScale = 1f;
}

/// <summary>An input axis binding (the mouse wheel the mod's windows scroll with). No axis moves here [H].</summary>
public class AxisBinding
{
    public AxisBinding_Single primary = new AxisBinding_Single();
}

public class AxisBinding_Single
{
    public float scale = 1f;
}

public partial class GameSettings
{
    public static AxisBinding AXIS_MOUSEWHEEL = new AxisBinding();
}

public partial class BaseConverter
{
    /// <summary>The crew skill that improves the converter and its bonus figures (config keys, kept).</summary>
    [KSPField]
    public string ExperienceEffect = "";

    [KSPField]
    public float SpecialistBonusBase = 0.05f;

    [KSPField]
    public float SpecialistEfficiencyFactor = 0.1f;
}

public partial class BaseDrill
{
    [KSPField]
    public float Efficiency = 1f;
}

public partial class ModuleResourceHarvester
{
    [KSPField]
    public float HarvestThreshold;

    [KSPField]
    public int HarvesterType;
}

public partial class CelestialBody
{
    /// <summary>The body's mean density (kg/m^3), a field (modsigs); the host sets it with the body's mass and radius (<see cref="PeriapsisDerive"/>).</summary>
    public double Density;

    /// <summary>1 / rotation period (0 for a body that does not turn), a field set by <see cref="PeriapsisDerive"/>.</summary>
    public double rotPeriodRecip;

    /// <summary>Sets the fields derived from the mass, radius and rotation the host gave the body (host side, not a loader literal).</summary>
    public void PeriapsisDerive()
    {
        Density = Radius > 0 && Mass > 0 ? Mass / (4.0 / 3.0 * Math.PI * Radius * Radius * Radius) : 0;
        rotPeriodRecip = Math.Abs(rotationPeriod) > 1e-9 ? 1.0 / rotationPeriod : 0;
        if (solarDayLength <= 0 && Math.Abs(rotationPeriod) > 1e-9 && orbit != null && orbit.period > 1e-9)
            solarDayLength = 1.0 / Math.Abs(1.0 / rotationPeriod - 1.0 / orbit.period);
        else if (solarDayLength <= 0)
            solarDayLength = Math.Abs(rotationPeriod);
    }

    /// <summary>The length of a solar day (s). The host sets it per body; until then the sidereal period [H].</summary>
    public double solarDayLength;

    /// <summary>The frame's velocity (the stand-in's world does not move: zero [H]).</summary>
    public Vector3d GetFrameVel() => new Vector3d(0, 0, 0);

    /// <summary>The sunlight's path through the atmosphere: no extinction is modelled through the stand-in, so the full light reaches the ground [H].</summary>
    public void GetSolarAtmosphericEffects(double sunDot, double density, out double solarAirMass, out double solarFluxMultiplier)
    {
        solarAirMass = 1.0;
        solarFluxMultiplier = 1.0;
    }
}

namespace CommNet
{
    /// <summary>A hop's kind. <c>Home</c> is 2: found by running the life-support mod's own link check with each value 0 to 3 (only 2 reads
    /// <c>direct_link</c>; plan 2360 follow-up). <c>Relay</c> is the host's choice of a value that is not home [H].</summary>
    public enum HopType
    {
        Relay = 1,
        Home = 2,
    }

    /// <summary>The range model: the maximum range of two antennas of the given powers (the geometric mean, as the stock standard model [P]).</summary>
    public interface IRangeModel
    {
        double GetMaximumRange(double aPower, double bPower);
    }

    internal sealed class PeriapsisStandardRangeModel : IRangeModel
    {
        public double GetMaximumRange(double aPower, double bPower) => Math.Sqrt(aPower * bPower);
    }

    namespace Network
    {
        /// <summary>A node of a network (the generic base of <see cref="CommNode"/>).</summary>
        public class Node<_Net, _Node, _Link, _Path>
        {
            public string name { get; set; } = "";
            public string displayName { get; set; } = "";
            public Vector3d position { get; set; }
        }

        /// <summary>A link between two nodes.</summary>
        public class Link<_Net, _Node, _Link, _Path>
        {
            public _Node start { get; set; }
            public _Node end { get; set; }
        }

        /// <summary>A path: the links from a node home.</summary>
        public class Path<_Net, _Node, _Link, _Path> : List<_Link>
        {
            public _Link First => Count > 0 ? this[0] : default;
        }
    }

    /// <summary>The network (none is built through the stand-in [H]).</summary>
    public class CommNetwork
    {
    }

    public partial class CommNode : Network.Node<CommNetwork, CommNode, CommLink, CommPath>
    {
        public bool isHome;
        public Vector3d precisePosition => position;
        public Transform transform { get; set; }
    }

    public class CommLink : Network.Link<CommNetwork, CommNode, CommLink, CommPath>
    {
        public HopType hopType;
        public double signalStrength => PeriapsisSignal;

        /// <summary>Plan 2360: the link's signal (0 to 1) from the sim's network.</summary>
        public double PeriapsisSignal { get; set; } = 1.0;
    }

    public class CommPath : Network.Path<CommNetwork, CommNode, CommLink, CommPath>
    {
    }

    public partial class CommNetNetwork
    {
        private static readonly CommNetwork Shared = new CommNetwork();

        /// <summary>Whether the network is set up. Plan 2360: it is: the vessels' links come from the sim's network (<c>Vessel.connection</c>).</summary>
        public static bool Initialized => true;

        /// <summary>Plan 2360: the graph object (it holds no nodes here: a path is read from each vessel's link).</summary>
        public CommNetwork CommNet => Shared;
    }

    public partial class CommNetScenario
    {
        public static IRangeModel RangeModel { get; } = new PeriapsisStandardRangeModel();
    }

    public partial class CommNetVessel
    {
        public bool CanComm => true;
        public CommPath ControlPath { get; } = new CommPath();
        public bool InPlasma => false;
    }
}

public partial class Vessel
{
    /// <summary>The vessel's link to the network (the stand-in link: always connected [H]).</summary>
    public CommNet.CommNetVessel Connection => connection;

    /// <summary>Removes a crew member from whichever part holds them; true when one did.</summary>
    public bool RemoveCrew(ProtoCrewMember crew)
    {
        foreach (var p in parts)
            if (p != null && p.protoModuleCrew.Remove(crew))
                return true;
        return protoVessel != null && protoVessel.RemoveCrew(crew);
    }
}

public partial class ProtoVessel
{
    public bool RemoveCrew(ProtoCrewMember crew)
    {
        foreach (var p in protoPartSnapshots)
            if (p.protoModuleCrew.Remove(crew))
            {
                p.protoCrewNames.Remove(crew?.name ?? "");
                return true;
            }
        return false;
    }
}

public partial class ProtoPartSnapshot
{
    /// <summary>The loaded part of this snapshot, when the vessel is loaded (the host sets it when it mirrors a loaded vessel; null for an unloaded one).</summary>
    public Part partRef;

    public int inverseStageIndex;
    public int resourcePriorityOffset;
    public bool shielded;

    public ProtoPartModuleSnapshot FindModule(string moduleName) => modules.Find(m => m.moduleName == moduleName);

    public void RemoveCrew(string crewName)
    {
        protoModuleCrew.RemoveAll(c => c.name == crewName);
        protoCrewNames.Remove(crewName);
    }
}

namespace Contracts
{
    public partial class Contract
    {
        public void SetFunds(float advance, float completion, CelestialBody body)
        {
        }
    }
}

/// <summary>An image element of a dialog.</summary>
public class DialogGUIImage : DialogGUIBase
{
    public Texture image;
    public Color tint;
    public Vector2 position;
    public Vector2 size;

    public DialogGUIImage(Vector2 s, Vector2 p, Color tint, Texture image)
    {
        size = s;
        position = p;
        this.tint = tint;
        this.image = image;
    }
}

public partial class DragCubeList
{
    /// <summary>The cube area seen along a direction: the drag cubes are our sim's, so none is read here [H].</summary>
    public float GetCubeAreaDir(Vector3 dir) => 0f;
}

public partial class DragPanel
{
    public int edgeOffset;
}

public partial class EditorLogic
{
    /// <summary>Saves an undo step: the editor's undo is the head's [H].</summary>
    public void SetBackup()
    {
    }
}

namespace Experience
{
    public partial class ExperienceEffect
    {
        public string Name => GetType().Name;
    }
}

public partial class ExperimentResultDialogPage
{
    public bool showTransmitWarning;
}

namespace KSP.UI.Screens.Flight.Dialogs
{
    public partial class ExperimentsResultDialog
    {
        public List<ExperimentResultDialogPage> pages = new List<ExperimentResultDialogPage>();
        public ExperimentResultDialogPage currentPage;

        public void Dismiss() => Destroy(gameObject);
    }
}

/// <summary>A flag's decal (type only: flags are the head's).</summary>
public class FlagDecal : MonoBehaviour
{
}

public partial class FlightDriver
{
    /// <summary>Starts a flight on a saved vessel: the head starts flights, so this is logged and ignored [H].</summary>
    public static void StartAndFocusVessel(string saveName, int vesselIndex) =>
        Debug.Log($"[modhost-native] FlightDriver.StartAndFocusVessel({saveName}, {vesselIndex}) ignored: the head starts flights");
}

public partial class FlightGlobals
{
    public static bool FindLoadedPart(uint flightId, out Part part)
    {
        part = null;
        foreach (var v in Vessels)
        {
            if (v == null || !v.loaded)
                continue;
            part = v.parts.Find(p => p != null && p.flightID == flightId);
            if (part != null)
                return true;
        }
        return false;
    }

    public static bool FindUnloadedPart(uint flightId, out ProtoPartSnapshot part)
    {
        part = null;
        foreach (var v in Vessels)
        {
            if (v == null || v.loaded || v.protoVessel == null)
                continue;
            part = v.protoVessel.protoPartSnapshots.Find(p => p.flightID == flightId);
            if (part != null)
                return true;
        }
        return false;
    }

    /// <summary>The index of the home body in <see cref="Bodies"/>.</summary>
    public static int GetHomeBodyIndex()
    {
        var home = GetHomeBody();
        return home == null ? 0 : Math.Max(0, Bodies.IndexOf(home));
    }
}

public partial class GameEvents
{
    /// <summary>What the launch screen spawns with (type only).</summary>
    public struct VesselSpawnInfo
    {
    }

    public static EventVoid OnPartLoaderLoaded = new EventVoid("OnPartLoaderLoaded");
    public static EventData<KerbalEVA, bool> onCommandSeatInteraction = new EventData<KerbalEVA, bool>("onCommandSeatInteraction");
    public static EventData<VesselCrewManifest> onEditorShipCrewModified = new EventData<VesselCrewManifest>("onEditorShipCrewModified");
    public static EventVoid onGUILaunchScreenDespawn = new EventVoid("onGUILaunchScreenDespawn");
    public static EventData<VesselSpawnInfo> onGUILaunchScreenSpawn = new EventData<VesselSpawnInfo>("onGUILaunchScreenSpawn");
    public static EventData<ConfigNode> onGameStateSave = new EventData<ConfigNode>("onGameStateSave");
    public static EventData<ModuleInventoryPart> onModuleInventoryChanged = new EventData<ModuleInventoryPart>("onModuleInventoryChanged");

    public static EventData<ProtoVessel, KSP.UI.Screens.MissionRecoveryDialog, float> onVesselRecoveryProcessingComplete =
        new EventData<ProtoVessel, KSP.UI.Screens.MissionRecoveryDialog, float>("onVesselRecoveryProcessingComplete");
}

public partial class GameParameters
{
    public partial class DifficultyParams
    {
        /// <summary>Whether the comm network is on. The stand-in builds no network, so off [H].</summary>
        public bool EnableCommNet;
    }
}

public partial class KFSMEvent
{
    public KFSMUpdateMode updateMode;
}

public partial class KerbalEVA
{
    public KerbalFSM fsm = new KerbalFSM();
    public KFSMEvent On_seatDeboard = new KFSMEvent("Seat Deboard");
    public GameObject headLamp;
    public string propellantResourceName = "EVA Propellant";

    public int flagItems { get; set; }

    public bool IsSeated() => false;

    /// <summary>Boards a part: crew moves are the sim's, so this is logged and ignored [H].</summary>
    public void BoardPart(Part p) => Debug.Log($"[modhost-native] KerbalEVA.BoardPart({p?.partInfo?.name}) ignored: boarding is the flight's");
}

public partial class ModuleAnimateGeneric
{
    public bool animSwitch = true;
}

public partial class ModuleAnimationGroup
{
    [KSPField]
    public string deployAnimationName = "";

    public Animation DeployAnimation => null;
}

public partial class ModuleAsteroid
{
    [KSPField]
    public int experimentUsageMask;
}

public partial class ModuleComet
{
    [KSPField]
    public int experimentUsageMask;
}

public partial class ModuleDataTransmitter
{
    public int[] DeployFxModuleIndices = Array.Empty<int>();

    /// <summary>The antenna's power as a field, as the background-simulation mod reads it (config key <c>antennaPower</c>).</summary>
    [KSPField]
    public double antennaPower;

    public string powerText = "";

    public float DataRate => packetSize / Math.Max(packetInterval, 1e-6f);
}

public partial class ModuleDeployableSolarPanel
{
    public RaycastHit hit;
}

public partial class ModuleEngines
{
    public void DeactivateLoopingFX()
    {
    }

    public void DeactivatePowerFX()
    {
    }

    public void DeactivateRunningFX()
    {
    }
}

public partial class ModuleRCS
{
    public void DeactivateFX()
    {
    }

    public void DeactivatePowerFX()
    {
    }
}

/// <summary>A surface experiment's controller (type only: deployed science is not run through the stand-in [H]).</summary>
public class ModuleGroundExpControl : PartModule
{
}

/// <summary>A surface experiment.</summary>
public class ModuleGroundExperiment : PartModule
{
    [KSPField]
    public string experimentId = "";
}

/// <summary>A part kept in an inventory slot.</summary>
public class StoredPart
{
    public string partName = "";
    public int quantity;
    public ProtoPartSnapshot snapshot;
}

public partial class ModuleInventoryPart
{
    public DictionaryValueList<int, StoredPart> storedParts = new DictionaryValueList<int, StoredPart>();

    public List<string> InventoryPartsList => new List<string>();
}

public partial class ModuleLight
{
    [KSPField]
    public string animationName = "";

    [KSPField]
    public bool useResources = true;
}

public partial class ModuleScienceExperiment
{
    public void SetInoperable() => Inoperable = true;
}

namespace ModuleWheels
{
    public partial class ModuleWheelDeployment
    {
        public string stateString = "";
    }

    /// <summary>A wheel motor (type only: wheels are the sim's).</summary>
    public class ModuleWheelMotor : PartModule
    {
    }

    public class ModuleWheelMotorSteering : PartModule
    {
    }
}

public partial class MultiOptionDialog
{
    public MultiOptionDialog(string name, string msg, string windowTitle, UISkinDef skin, float width, params DialogGUIBase[] options)
        : this(name, msg, windowTitle, skin, options) => dialogRect = new Rect(0.5f, 0.5f, width, 200f);
}

public partial class Orbit
{
    public double semiLatusRectum => semiMajorAxis * (1 - eccentricity * eccentricity);

    public double GetTrueAnomaly(double E) =>
        2.0 * Math.Atan2(Math.Sqrt(1 + eccentricity) * Math.Sin(E / 2), Math.Sqrt(Math.Max(0, 1 - eccentricity)) * Math.Cos(E / 2));

    /// <summary>The eccentric anomaly for a mean anomaly (Newton's method, as the reference solver for e &lt; 1).</summary>
    public double solveEccentricAnomaly(double M, double ecc, double maxError = 1e-7, int maxIterations = 8)
    {
        var e = M;
        for (var i = 0; i < Math.Max(maxIterations, 30); i++)
        {
            var d = (e - ecc * Math.Sin(e) - M) / (1 - ecc * Math.Cos(e));
            e -= d;
            if (Math.Abs(d) < maxError)
                break;
        }
        return e;
    }

    public Planetarium.CelestialFrame OrbitFrame;
}

public partial class Part
{
    /// <summary>Every part the stand-ins hold (the host keeps it: parts add themselves on Awake).</summary>
    public static List<Part> allParts = new List<Part>();

    public double absorptiveConstant = 0.4;
    public bool crewTransferAvailable = true;
    public bool editorStarted;

    public void CleanSymmetryReferences() => symmetryCounterparts.Clear();

    public void SpawnIVA()
    {
    }

    public void DespawnIVA()
    {
    }
}

public partial class PartCrewManifest
{
    public PartCrewManifest()
    {
    }

    public PartCrewManifest(VesselCrewManifest owner)
    {
    }

    public uint PartID { get; set; }
}

public partial class VesselCrewManifest
{
    public List<PartCrewManifest> PartManifests { get; } = new List<PartCrewManifest>();

    public int CrewCount => GetAllCrew(false).Count;

    public List<ProtoCrewMember> GetAllCrew(bool includeNulls)
    {
        var crew = new List<ProtoCrewMember>();
        foreach (var m in PartManifests)
            foreach (var c in m.GetPartCrew())
                if (c != null || includeNulls)
                    crew.Add(c);
        return crew;
    }

    public void UpdatePartManifest(uint id, PartCrewManifest manifest)
    {
    }
}

public partial class Planetarium
{
    /// <summary>Whether the clock is paused (the game's pause menu); the host's flight is stepping when the mods run, so false [H].</summary>
    public static bool Pause => false;
}

public partial class PopupDialog
{
    public void SetDraggable(bool draggable)
    {
    }
}

public partial class ProtoCrewMember
{
    public string GetKerbalEVAPartName() => gender == Gender.Female ? "kerbalEVAfemale" : "kerbalEVA";

    public void SaveInventory(ModuleInventoryPart inventory)
    {
    }
}

public partial class ROCDefinition
{
    public string displayName = "";
    public bool smallRoc;
}

public partial class Reputation
{
    public float AddReputation(float delta, TransactionReasons reason)
    {
        reputation += delta;
        return delta;
    }
}

public partial class ResearchAndDevelopment
{
    public static ScienceSubject GetExperimentSubject(ScienceExperiment experiment, ExperimentSituations situation, string sourceUid, string sourceTitle,
        CelestialBody body, string biome, string displayBiome) => GetExperimentSubject(experiment, situation, body, biome, displayBiome);

    public static float GetSubjectValue(float subjectScience, ScienceSubject subject) =>
        subject == null ? 0f : Math.Max(0f, (subject.scienceCap - subject.science) / Math.Max(subject.scienceCap, 1e-6f));
}

public partial class ScenarioUpgradeableFacilities
{
    public static ScenarioUpgradeableFacilities Instance;
}

public partial class ScienceExperiment
{
    public bool applyScienceScale = true;
}

public partial class ScienceSubject
{
    public ScienceSubject(ConfigNode node)
    {
        if (node == null)
            return;
        id = node.GetValue("id") ?? "";
        title = node.GetValue("title") ?? "";
        float.TryParse(node.GetValue("dsc"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dataScale);
        float.TryParse(node.GetValue("scv"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scientificValue);
        float.TryParse(node.GetValue("sbv"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out subjectValue);
        float.TryParse(node.GetValue("sci"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out science);
        float.TryParse(node.GetValue("cap"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scienceCap);
    }

    public void Save(ConfigNode node)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        node.AddValue("id", id);
        node.AddValue("title", title);
        node.AddValue("dsc", dataScale.ToString(inv));
        node.AddValue("scv", scientificValue.ToString(inv));
        node.AddValue("sbv", subjectValue.ToString(inv));
        node.AddValue("sci", science.ToString(inv));
        node.AddValue("cap", scienceCap.ToString(inv));
    }
}

public partial class ScreenMessage
{
    public Color color = Color.white;
}

public partial class ScreenMessages
{
    public static ScreenMessage PostScreenMessage(string message, bool overrideMessage) => PostScreenMessage(message);
}

namespace SentinelMission
{
    /// <summary>The asteroid-tracking telescope's module (type and its fields; no tracking runs through the stand-in [H]).</summary>
    public class SentinelModule : PartModule
    {
        public bool isTracking;
        public string status = "";

        public void StartTracking() => isTracking = true;

        public void StopTracking() => isTracking = false;
    }

    /// <summary>The telescope's helpers: no asteroid survey runs through the stand-in, so it can never scan [H].</summary>
    public static class SentinelUtilities
    {
        public static string SentinelPartTitle => "Sentinel";

        public static float CalculateReadDuration(string partName) => 0f;

        public static bool FindInnerAndOuterBodies(Vessel vessel, out CelestialBody innerBody, out CelestialBody outerBody)
        {
            innerBody = null;
            outerBody = null;
            return false;
        }

        public static bool SentinelCanScan(Vessel vessel, CelestialBody innerBody, CelestialBody outerBody) => false;
    }
}

public partial class UIPartActionController
{
    public List<UIPartActionWindow> windows = new List<UIPartActionWindow>();
}

public partial class UIPartActionWindow
{
    public enum DisplayType
    {
        Selected = 0,
        Pinned = 1,
    }

    public DisplayType Display => DisplayType.Selected;
}

public partial struct Vector3d
{
    public Vector3d(double x, double y) : this(x, y, 0)
    {
    }
}

/// <summary>The recovery of a vessel (type only: recovery is the head's).</summary>
public class VesselRecovery : MonoBehaviour
{
}

public partial class kerbalExpressionSystem
{
    public Animator animator;
}

namespace Expansions.Serenity.DeployedScience.Runtime
{
    /// <summary>The deployed-science registry: no clusters through the stand-in [H].</summary>
    public class DeployedScience : MonoBehaviour
    {
        public static DeployedScience Instance => null;

        public DictionaryValueList<uint, DeployedScienceCluster> DeployedScienceClusters { get; } = new DictionaryValueList<uint, DeployedScienceCluster>();
    }

    public class DeployedScienceCluster
    {
        public List<DeployedSciencePart> AntennaParts { get; } = new List<DeployedSciencePart>();
        public uint ControlModulePartId { get; set; }
        public bool IsPowered { get; set; }
    }

    public class DeployedSciencePart : MonoBehaviour
    {
        public bool Enabled { get; set; }
    }

    public class DeployedScienceExperiment : MonoBehaviour
    {
        public DeployedScienceCluster Cluster;
        public ScienceExperiment Experiment;
        public Vessel ExperimentVessel;
        public DeployedSciencePart sciencePart;

        public bool ExperimentSituationValid => false;
    }
}

namespace KSP.UI
{
    public partial class BaseCrewAssignmentDialog
    {
        public void RefreshCrewLists(VesselCrewManifest manifest, bool setAsDefault, bool updateUI, Func<PartCrewManifest, bool> filter = null)
        {
        }
    }

    public partial class UIMasterController
    {
        public Camera uiCamera;
    }

    public partial class UIRadioButton
    {
        public bool Value { get; set; }
    }

    namespace Util
    {
        /// <summary>An image with a text label.</summary>
        public class ImgText : MonoBehaviour
        {
            public Sprite sprite { get; set; }
            public string text { get; set; } = "";
        }
    }

    namespace TooltipTypes
    {
        public class TooltipController_CrewAC : MonoBehaviour
        {
            public string descriptionString = "";
        }
    }
}

namespace KSP.UI.Screens
{
    public partial class ApplicationLauncher
    {
        public bool IsPositionedAtTop => true;

        /// <summary>A stock application's button (the background-simulation mod adds its buttons this way): a mod button shown in every scene.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public ApplicationLauncherButton AddApplication(Callback onTrue, Callback onFalse, Callback onHover, Callback onHoverOut, Callback onEnable,
            Callback onDisable, Texture texture)
        {
            var button = AddModApplication(onTrue, onFalse, onHover, onHoverOut, onEnable, onDisable, AppScenes.ALWAYS, texture);
            // Plan 2360: a button with no callbacks is named by the assembly that added it (its owner and title).
            button.PeriapsisAddedBy ??= System.Reflection.Assembly.GetCallingAssembly();
            return button;
        }

        public void RemoveApplication(ApplicationLauncherButton button) => RemoveModApplication(button);
    }

    /// <summary>The recovery dialog (type and fields: recovery is the head's).</summary>
    public class MissionRecoveryDialog : MonoBehaviour
    {
        public float scienceEarned;
        public float totalScience;

        public void AddDataWidget(SpaceCenter.MissionSummaryDialog.ScienceSubjectWidget widget)
        {
        }
    }

    namespace SpaceCenter.MissionSummaryDialog
    {
        public class ScienceSubjectWidget : MonoBehaviour
        {
            public Util.ImgText scienceWidgetDataContent;
            public Util.ImgText scienceWidgetScienceContent;
            public Util.ImgText scienceWidgetValueContent;

            public static ScienceSubjectWidget Create(ScienceSubject subject, float data, float science, MissionRecoveryDialog dialog) =>
                new GameObject("ScienceSubjectWidget").AddComponent<ScienceSubjectWidget>();
        }
    }

    /// <summary>The research screen (none is open through the stand-in: <see cref="Instance"/> is null [H]).</summary>
    public class RDController : MonoBehaviour
    {
        public static RDController Instance;
        public TMPro.TextMeshProUGUI node_description;
        public RDNode node_selected;
    }

    public class RDNode : MonoBehaviour
    {
        public RDTech tech;
    }

    public class StageIcon : MonoBehaviour
    {
    }

    public partial class ProtoStageIcon
    {
        public StageIcon CreateIcon(bool sort = true) => null;

        public void RemoveIcon(bool sort = true)
        {
        }
    }

    public partial class StageManager
    {
        /// <summary>Sorts the staging icons (an instance method, modsigs): the stack is the head's [H].</summary>
        public void SortIcons(bool instant)
        {
        }
    }
}
