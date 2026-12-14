// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Periapsis.ModHost.Native.Engine;
using UnityEngine;

namespace Periapsis.ModHost.Native.Game
{
    /// <summary>
    /// Plan 1610: where the game-API stand-in asks our sim and data (not a loader literal; no mod refers to it). The host
    /// (<c>Periapsis.ModHost.Native</c>) sets these; unset, a call behaves as "nothing known".
    /// </summary>
    public static class GameHooks
    {
        static GameHooks()
        {
            // Plan 2159: Application.dataPath is under the root the mods see (the overlay for a protected install).
            UnityEngine.Application.DataPathSource = ModWriteOverlay.DataPath;
        }

        /// <summary>
        /// Plan 1631: the file each mod assembly came from, for an assembly loaded from rewritten bytes (its own <c>Location</c> is then empty).
        /// </summary>
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<System.Reflection.Assembly, string> AssemblyPaths =
            new System.Collections.Concurrent.ConcurrentDictionary<System.Reflection.Assembly, string>();

        /// <summary>Plan 1631: a model by url (the .mu under GameData without extension) as an inactive object tree; null when none.</summary>
        public static Func<string, UnityEngine.GameObject> Model;

        /// <summary>Plan 1647: a texture file under GameData (its full path) read into a readable texture; null when its format is not read.</summary>
        public static Func<string, UnityEngine.Texture2D> TextureFile;

        /// <summary>
        /// Plan 1636: a patch point. The stand-in method passes itself, its instance, its arguments and a result slot; the host runs the mods'
        /// recorded prefixes of that method and returns false when one says to skip the stand-in (the result slot then holds the answer).
        /// Unset: no prefix runs.
        /// </summary>
        public delegate bool PrefixRunner(System.Reflection.MethodBase target, object instance, object[] args, ref object result);

        public static PrefixRunner RunPrefixes;

        /// <summary>An experiment definition by id, or null.</summary>
        public static Func<string, ScienceExperiment> GetExperiment;

        /// <summary>
        /// Plan 1629: the terrain height above sea level in metres of a body (by name) at a latitude and longitude in degrees (the stand-in's convention,
        /// <c>CelestialBody.GetSurfaceNVector</c>); null where the body has no terrain. A body with terrain gets a <c>PQS</c> that answers through it.
        /// </summary>
        public static Func<string, double, double, double?> TerrainHeight;

        /// <summary>
        /// Plan 1685: the index into a body's biome map's attributes (<c>CBAttributeMapSO.Attributes</c>, filled by the host) at a latitude and longitude in
        /// degrees (as <see cref="TerrainHeight"/>); null off the map or for a body without one.
        /// </summary>
        public static Func<string, double, double, int?> BiomeIndex;

        /// <summary>The subject of an experiment in a situation at a body and biome: id and values from our science rules.</summary>
        public static Func<ScienceExperiment, ExperimentSituations, CelestialBody, string, ScienceSubject> GetSubject;

        /// <summary>Draws an amount of a resource from the active vessel; returns what was given.</summary>
        public static Func<string, double, double> RequestResource;

        /// <summary>A config node of the game database by url (<c>path/without/extension/NODENAME</c>), or null.</summary>
        public static Func<string, ConfigNode> DatabaseNode;

        /// <summary>Plan 1653: set when a mod asked to stop time warp (the stand-in's rate set to the first rate while warping); the host takes and clears it.</summary>
        public static bool WarpStopRequested;

        /// <summary>
        /// Plan 2081: the warp rate a loaded mod asked for with the stand-in's <c>TimeWarp.SetRate</c> (the lowest one this step), NaN when none. The head's rate clamp
        /// reads it (<see cref="LimitWarpRate"/>); the provider clears it at the start of each step (<see cref="ClearWarpRateCeiling"/>), so a mod that keeps slowing
        /// the warp (an alarm clock, as the warp nears its alarm) asks again each step, and one that stops asking lets the warp go back.
        /// </summary>
        public static double WarpRateCeiling = double.NaN;

        /// <summary>Plan 2081: the rate of <paramref name="rate"/> under the mods' warp ceiling (<see cref="WarpRateCeiling"/>), or <paramref name="rate"/> when none.</summary>
        public static double LimitWarpRate(double rate) =>
            double.IsNaN(WarpRateCeiling) ? rate : System.Math.Min(rate, WarpRateCeiling);

        /// <summary>Plan 2081: drops the mods' warp ceiling; the provider calls it at the head of each step, before the mods run.</summary>
        public static void ClearWarpRateCeiling() => WarpRateCeiling = double.NaN;

        /// <summary>Plan 1653: the install's own GameData folder (the stock folders the database root adds when the mods live elsewhere), or null.</summary>
        public static string StockGameData;

        /// <summary>The text of a localisation key, or the key.</summary>
        public static Func<string, string> Localize;

        /// <summary>Plan 1619: the language <see cref="Localize"/> resolves in.</summary>
        public static string Language;

        /// <summary>Every screen message posted, in order.</summary>
        public static readonly List<ScreenMessage> Messages = new List<ScreenMessage>();

        /// <summary>Every result page shown (the science dialog), in order.</summary>
        public static readonly List<ExperimentResultDialogPage> ResultPages = new List<ExperimentResultDialogPage>();

        /// <summary>Plan 1612: the sim's universal time, seconds (mirrored each step).</summary>
        public static double UniversalTime;

        /// <summary>Plan 1612: the sim's warp rate this step (1 = real time).</summary>
        public static double WarpRate = 1.0;

        /// <summary>Plan 1621: whether stand-in engines draw their propellant through the part (off: our sim's engine burns it, the stand-in reports).</summary>
        public static bool EnginesDrawResources;

        /// <summary>Plan 1612: a resource's density (t/unit) by name, or null.</summary>
        public static Func<string, double> ResourceDensity;

        /// <summary>
        /// Plan 1612: a part asks for an amount of a resource (negative puts it in): the host answers from its mirror of the part's vessel and returns the
        /// amount moved (same sign). Null: every request is met in full (a world with no host). Plan 1759: the flow mode is passed (NO_FLOW stays in the part).
        /// </summary>
        public static Func<Part, string, double, ResourceFlowMode, double> RequestPartResource;

        /// <summary>Plan 1612: the amount and capacity of a resource across the part's vessel, by name, or null.</summary>
        public static Func<Part, string, (double Amount, double Max)> VesselResourceTotals;

        /// <summary>Plan 1620: the top-level nodes of a type in the game database, as (url, node), or null.</summary>
        public static Func<string, List<(string Url, ConfigNode Node)>> DatabaseConfigs;

        /// <summary>Plan 1620: the install's root folder (ends with a separator), or null.</summary>
        public static string InstallRoot;

        /// <summary>Plan 1622: a top-level value of the install's <c>Physics.cfg</c> by key, or null.</summary>
        public static Func<string, double?> PhysicsValue;

        /// <summary>Plan 1622: a body's air at an altitude (pressure kPa, temperature K, density kg/m³, speed of sound m/s), or null (vacuum). Not set yet.</summary>
        public static Func<string, double, (double, double, double, double)?> Atmosphere;

        /// <summary>Plan 1624: whether the map view is open (the head sets it each step), false when unset.</summary>
        public static bool MapViewOpen;

        /// <summary>Plan 1624: the current game's save folder name (the host sets it), "default" when unset [H].</summary>
        public static string SaveFolder = "default";

        /// <summary>Plan 1625: a mod's interior prop module class by its MODULE name (the host's resolver), or null.</summary>
        public static Func<string, Type> ResolveInternalModule;

        /// <summary>Plan 1626: every resource definition's name (the library's list), or null.</summary>
        public static Func<IEnumerable<string>> ResourceNames;

        /// <summary>Clears every hook and record (a fresh world).</summary>
        public static void Reset()
        {
            WarpStopRequested = false; // plan 1653
            global::GameDatabase.PeriapsisResetRoot(); // plan 1653
            PhysicsValue = null;
            ResourceNames = null;
            Model = null; // plan 1631
            PartLoader.ResetForHost(); // plan 1626
            ScenarioUpgradeableFacilities.PeriapsisLevels.Clear();
            ScenarioUpgradeableFacilities.protoUpgradeables.Clear(); // plan 1660
            GameVariables.PeriapsisReset(); // plan 1660
            MapViewOpen = false;
            SaveFolder = "default";
            KSP.UI.UIMasterController.ResetForHost(); // plan 1622
            InputLockManager.ClearControlLocks();
            PopupDialog.PeriapsisOpen.Clear();
            KSP.UI.Screens.EngineersReport.Instance = new UnityEngine.GameObject("EngineersReport").AddComponent<KSP.UI.Screens.EngineersReport>();
            // Plan 1622: the game UI's own tooltip that mods borrow (Dynamic Battery Storage, SystemHeat: the editor's sort-by-name button under its list
            // sorter, elsewhere any text tooltip) [H: a stand-in object of those names; tooltips are not drawn].
            var sorter = new UnityEngine.GameObject("UIListSorter").AddComponent<KSP.UI.UIListSorter>();
            var stateButton = new UnityEngine.GameObject("StateButtonName");
            stateButton.transform.SetParent(sorter.transform);
            stateButton.AddComponent<KSP.UI.TooltipTypes.TooltipController_Text>().prefab =
                new UnityEngine.GameObject("Tooltip_Text").AddComponent<KSP.UI.TooltipTypes.Tooltip_Text>();
            // A fresh world drops every handler a mod added (GameEvents is static: one world's mods otherwise stay subscribed in the next).
            foreach (var type in System.Linq.Enumerable.Concat(new[] { typeof(GameEvents) }, typeof(GameEvents).GetNestedTypes()))
                foreach (var f in type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                    if (f.GetValue(null) is object ev && ev.GetType().GetProperty("eventName")?.GetValue(ev) is string eventName)
                        f.SetValue(null, Activator.CreateInstance(f.FieldType, eventName));
            DatabaseConfigs = null;
            UniversalTime = 0.0;
            WarpRate = 1.0;
            ResourceDensity = null;
            RequestPartResource = null;
            VesselResourceTotals = null;
            PartResourceLibrary.ResetForHost();
            KSP.UI.Screens.ApplicationLauncher.ResetForHost(); // plan 1619
            GetExperiment = null;
            GetSubject = null;
            RequestResource = null;
            DatabaseNode = null;
            Localize = null;
            Language = null;
            Messages.Clear();
            ResultPages.Clear();
            ResearchAndDevelopment.Instance = new ResearchAndDevelopment();
            ResearchAndDevelopment.ClearSubjects();
        }
    }
}

/// <summary>
/// The science situations. Values <c>[C]</c>: the bit each situation has in every <c>situationMask</c> and <c>biomeMask</c> of the
/// experiment definitions (<c>docs/33</c>): SrfLanded 1, SrfSplashed 2, FlyingLow 4, FlyingHigh 8, InSpaceLow 16, InSpaceHigh 32.
/// </summary>
[Flags]
public enum ExperimentSituations
{
    SrfLanded = 1,
    SrfSplashed = 2,
    FlyingLow = 4,
    FlyingHigh = 8,
    InSpaceLow = 16,
    InSpaceHigh = 32,
}

/// <summary>Who may run an experiment. Values <c>[C]</c>: the bits of <c>usageReqMask*</c> in the configs (docs/33).</summary>
[Flags]
public enum ExperimentUsageReqs
{
    Always = 0,
    VesselControl = 1,
    CrewInVessel = 2,
    CrewInPart = 4,
    ScientistCrew = 8,
}

/// <summary>Why science was added. Values <c>[H]</c>.</summary>
public enum TransactionReasons
{
    None = 0,
    ScienceTransmission = 1,
    VesselRecovery = 2,
    Cheating = 3,
}

/// <summary>An experiment definition (the EXPERIMENT_DEFINITION node, fields as the mod references them).</summary>
public partial class ScienceExperiment
{
    public string id = "";
    public string experimentTitle = "";
    public float baseValue;
    public float scienceCap;
    public float dataScale = 1f;
    public uint situationMask;
    public uint biomeMask;
    public bool requireAtmosphere;
    public bool requireNoAtmosphere;
    public float requiredExperimentLevel;

    public bool IsAvailableWhile(ExperimentSituations situation, CelestialBody body) =>
        (situationMask & (uint)situation) != 0 && (!requireAtmosphere || body.atmosphere) && (!requireNoAtmosphere || !body.atmosphere);

    public bool BiomeIsRelevantWhile(ExperimentSituations situation) => (biomeMask & (uint)situation) != 0;
}

/// <summary>A science subject: an experiment at a body, situation and biome.</summary>
public partial class ScienceSubject
{
    public string id = "";
    public string title = "";
    public float dataScale = 1f;
    public float subjectValue = 1f;
    public float scienceCap;
    public float science;
    public float scientificValue = 1f;

    public ScienceSubject()
    {
    }

    public ScienceSubject(string id, string title, float dataScale, float subjectValue, float scienceCap)
    {
        this.id = id;
        this.title = title;
        this.dataScale = dataScale;
        this.subjectValue = subjectValue;
        this.scienceCap = scienceCap;
    }

    /// <summary>The subject of <paramref name="exp"/> there, from the host's rules (<see cref="Periapsis.ModHost.Native.Game.GameHooks.GetSubject"/>).</summary>
    public ScienceSubject(ScienceExperiment exp, ExperimentSituations sit, CelestialBody body, string biome, string displaybiome)
    {
        var s = Periapsis.ModHost.Native.Game.GameHooks.GetSubject?.Invoke(exp, sit, body, biome ?? "");
        if (s != null)
        {
            id = s.id;
            title = s.title;
            dataScale = s.dataScale;
            subjectValue = s.subjectValue;
            scienceCap = s.scienceCap;
            science = s.science;
            scientificValue = s.scientificValue;
        }
    }
}

/// <summary>
/// A result held in a part. Constructor <c>(amount, xmitValue, labBoost, id, dataName, triggered, container)</c> as DMagic.dll calls it.
/// Saved as <c>data</c>, <c>subjectID</c>, <c>xmit</c>, <c>xmitBonus</c>, <c>labBoost</c>, <c>title</c>, <c>triggered</c>, <c>container</c>:
/// <c>[H]</c> (no stock save in the install carries a result, docs/33 "Save form"; our own reading of each other's writes is what the test checks).
/// </summary>
public class ScienceData
{
    public float dataAmount;
    public float baseTransmitValue;
    public float transmitBonus;
    public float labValue;
    public string subjectID = "";
    public string title = "";
    public bool triggered;
    public uint container;
    public float extraResearch;

    public ScienceData(float amount, float xmitValue, float labBoost, string id, string dataName, bool triggered = false, uint container = 0)
    {
        dataAmount = amount;
        baseTransmitValue = xmitValue;
        labValue = labBoost;
        subjectID = id ?? "";
        title = dataName ?? "";
        this.triggered = triggered;
        this.container = container;
    }

    public ScienceData(ConfigNode node)
    {
        var inv = CultureInfo.InvariantCulture;
        float F(string k) => float.TryParse(node.GetValue(k), NumberStyles.Float, inv, out var v) ? v : 0f;
        dataAmount = F("data");
        baseTransmitValue = F("xmit");
        transmitBonus = F("xmitBonus");
        labValue = F("labBoost");
        subjectID = node.GetValue("subjectID") ?? "";
        title = node.GetValue("title") ?? "";
        triggered = string.Equals(node.GetValue("triggered"), "True", StringComparison.OrdinalIgnoreCase);
        container = uint.TryParse(node.GetValue("container"), NumberStyles.Integer, inv, out var c) ? c : 0u;
    }

    public void Save(ConfigNode node)
    {
        node.AddValue("data", dataAmount);
        node.AddValue("subjectID", subjectID);
        node.AddValue("xmit", baseTransmitValue);
        node.AddValue("xmitBonus", transmitBonus);
        node.AddValue("labBoost", labValue);
        node.AddValue("title", title);
        node.AddValue("triggered", triggered);
        node.AddValue("container", container);
    }
}

/// <summary>A module that lives in a game save rather than on a part.</summary>
public class ScenarioModule : MonoBehaviour
{
    public virtual void OnLoad(ConfigNode node)
    {
    }

    public virtual void OnSave(ConfigNode node)
    {
    }

    public virtual void OnAwake()
    {
    }

    /// <summary>Plan 1628: the module's class name (SCANsat finds its scenario by it).</summary>
    public string ClassName => GetType().Name;

    private BaseFieldList _fields;

    /// <summary>Plan 1631: the module's <c>[KSPField]</c>s (SCANsat keeps its data version in one; without it a load took the save for a pre-19 one).</summary>
    public BaseFieldList Fields => _fields ??= new BaseFieldList(this);

    /// <summary>Plan 1631: reads the persistent fields the node names, then <see cref="OnLoad"/> (as a part module loads) [P].</summary>
    public void Load(ConfigNode node)
    {
        Fields.Load(node);
        OnLoad(node);
    }

    /// <summary>Plan 1631: writes every persistent field, then <see cref="OnSave"/> [P].</summary>
    public void Save(ConfigNode node)
    {
        Fields.Save(node);
        OnSave(node);
    }
}

/// <summary>Research: the experiment definitions and subjects, through the host.</summary>
public partial class ResearchAndDevelopment : ScenarioModule
{
    public static ResearchAndDevelopment Instance = new ResearchAndDevelopment();

    private static readonly Dictionary<string, ScienceSubject> Subjects = new Dictionary<string, ScienceSubject>();

    public float Science { get; private set; }

    /// <summary>Plan 1639: the career's science points, from the host.</summary>
    public void PeriapsisSetScience(float science) => Science = science;

    /// <summary>Plan 2055: the researched tech nodes the head hands over (the career or science game's); null when the game does not gate by tech.</summary>
    internal static HashSet<string> ResearchedNodes { get; private set; }

    /// <summary>Plan 2055: the head's researched tech nodes (<see cref="Periapsis.Sim.World.ExternalCareer.Researched"/>); null for no tech gate.</summary>
    public static void PeriapsisSetResearched(IEnumerable<string> nodes) =>
        ResearchedNodes = nodes is null ? null : new HashSet<string>(nodes, StringComparer.Ordinal);

    public static ScienceExperiment GetExperiment(string experimentID) => Periapsis.ModHost.Native.Game.GameHooks.GetExperiment?.Invoke(experimentID);

    /// <summary>The ids of every experiment definition in the game database (the background-simulation mod builds its science database from them).</summary>
    public static List<string> GetExperimentIDs()
    {
        var ids = new List<string>();
        foreach (var n in GameDatabase.Instance?.GetConfigNodes("EXPERIMENT_DEFINITION") ?? Array.Empty<ConfigNode>())
            if (n?.GetValue("id") is { Length: > 0 } id && !ids.Contains(id))
                ids.Add(id);
        return ids;
    }

    /// <summary>The subject for those inputs (the same object for the same id within a world).</summary>
    public static ScienceSubject GetExperimentSubject(ScienceExperiment experiment, ExperimentSituations situation, CelestialBody body, string biome, string displayBiome)
    {
        var fresh = new ScienceSubject(experiment, situation, body, biome, displayBiome);
        if (string.IsNullOrEmpty(fresh.id))
            return null;
        lock (Subjects)
        {
            if (Subjects.TryGetValue(fresh.id, out var known))
                return known;
            Subjects[fresh.id] = fresh;
            return fresh;
        }
    }

    public static ScienceSubject GetSubjectByID(string subjectId)
    {
        lock (Subjects)
            return Subjects.TryGetValue(subjectId, out var s) ? s : null;
    }

    public static List<ScienceSubject> GetSubjects()
    {
        lock (Subjects)
            return new List<ScienceSubject>(Subjects.Values);
    }

    internal static void ClearSubjects()
    {
        lock (Subjects)
            Subjects.Clear();
    }

    public void AddScience(float value, TransactionReasons reason) => Science += value;

    public static bool PartModelPurchased(AvailablePart ap) => true;
}

/// <summary>Science helpers.</summary>
public static partial class ScienceUtil
{
    /// <summary>Whether a person outside may run it. Slice 1: allowed when the experiment's mask is 0 or the outsider is on EVA <c>[H]</c>.</summary>
    public static bool RequiredUsageExternalAvailable(Vessel v, Vessel vExternal, ExperimentUsageReqs reqs, ScienceExperiment exp, ref string message)
    {
        if (reqs == ExperimentUsageReqs.Always || vExternal != null && vExternal.isEVA)
            return true;
        message = "Cannot run from here.";
        return false;
    }

    public static bool RequiredUsageInternalAvailable(Vessel v, Part p, ExperimentUsageReqs reqs, ScienceExperiment exp, ref string message) => true;

    public static string GetExperimentBiome(CelestialBody body, double lat, double lon) =>
        body?.BiomeMap?.GetAtt(lat * Mathf.Deg2Rad, lon * Mathf.Deg2Rad).name ?? "";

    /// <summary>No transmitter is reachable through the stand-in in slice 1 (transmission stays the sim's).</summary>
    public static IScienceDataTransmitter GetBestTransmitter(Vessel v) => null;

    public static IScienceDataTransmitter GetBestTransmitter(List<IScienceDataTransmitter> list) => null;
}

/// <summary>Something that holds results. The seven methods are the ones DMagic.dll implements explicitly (modsigs: its MethodImpl rows).</summary>
public interface IScienceDataContainer
{
    ScienceData[] GetData();

    int GetScienceCount();

    bool IsRerunnable();

    void ReviewData();

    void ReviewDataItem(ScienceData data);

    void DumpData(ScienceData data);

    void ReturnData(ScienceData data);
}

/// <summary>Something that sends results home.</summary>
public interface IScienceDataTransmitter
{
    void TransmitData(List<ScienceData> dataQueue);

    bool CanTransmit();
}

/// <summary>
/// The stock experiment module as a base class for mods that extend it. Fields are the keys the stock configs carry (docs/33) and the
/// names DMagic.dll references; persistence of <c>Deployed</c>/<c>Inoperable</c> is <c>[P]</c> (save files carry them). The base methods
/// carry the events and actions; their own behaviour is a stand-in only (slice 1 runs the stock experiment in the sim, not here): they
/// record the call and do nothing else.
/// </summary>
public partial class ModuleScienceExperiment : PartModule, IScienceDataContainer
{
    [KSPField] public string experimentID = "";
    [KSPField] public string experimentActionName = "Deploy";
    [KSPField] public string resetActionName = "Reset";
    [KSPField] public string reviewActionName = "Review Data";
    [KSPField] public string collectActionName = "Collect Data";
    [KSPField] public string transmitWarningText = "";
    [KSPField] public string collectWarningText = "";
    [KSPField] public bool useStaging;
    [KSPField] public bool useActionGroups;
    [KSPField] public bool hideUIwhenUnavailable;
    [KSPField] public bool rerunnable;
    [KSPField] public bool resettable;
    [KSPField] public bool resettableOnEVA;
    [KSPField] public float xmitDataScalar = 1f;
    [KSPField] public bool dataIsCollectable;
    [KSPField] public float interactionRange = 1.5f;
    [KSPField] public int usageReqMaskInternal = -1;
    [KSPField] public int usageReqMaskExternal = -1;
    [KSPField] public string resourceToReset = "";
    [KSPField] public float resourceResetCost;
    [KSPField(isPersistant = true)] public bool Deployed;
    [KSPField(isPersistant = true)] public bool Inoperable;

    public bool hasContainer;
    public string usageReqMessage = "";

    /// <summary>Calls of the base methods, for a check that a mod's own method ran instead.</summary>
    public readonly List<string> StandInCalls = new List<string>();

    private void Base(string name) => StandInCalls.Add(name);

    public void Update()
    {
    }

    public void OnVesselModified(Vessel v)
    {
    }

    public override string GetInfo() => experimentID;

    [KSPEvent(guiActive = true, guiName = "Deploy", active = true)]
    public void DeployExperiment() => Base(nameof(DeployExperiment));

    [KSPAction("Deploy")]
    public void DeployAction(KSPActionParam param) => Base(nameof(DeployAction));

    [KSPEvent(guiActive = true, guiName = "Review Data", active = false)]
    public void ReviewDataEvent() => Base(nameof(ReviewDataEvent));

    [KSPEvent(guiActive = true, guiName = "Reset", active = false)]
    public void ResetExperiment() => Base(nameof(ResetExperiment));

    [KSPAction("Reset")]
    public void ResetAction(KSPActionParam param) => Base(nameof(ResetAction));

    [KSPEvent(guiActiveUnfocused = true, externalToEVAOnly = true, guiName = "Reset", active = false)]
    public void ResetExperimentExternal() => Base(nameof(ResetExperimentExternal));

    [KSPEvent(guiActiveUnfocused = true, externalToEVAOnly = true, guiName = "Collect Data", active = false)]
    public void CollectDataExternalEvent() => Base(nameof(CollectDataExternalEvent));

    [KSPEvent(guiActiveUnfocused = true, externalToEVAOnly = true, guiName = "Deploy", active = false)]
    public void DeployExperimentExternal() => Base(nameof(DeployExperimentExternal));

    [KSPEvent(guiActiveUnfocused = true, externalToEVAOnly = true, guiName = "Restore", active = false)]
    public void CleanUpExperimentExternal() => Base(nameof(CleanUpExperimentExternal));

    [KSPEvent(guiActive = true, guiName = "Transfer Data", active = false)]
    public void TransferDataEvent() => Base(nameof(TransferDataEvent));

    public ScienceData[] GetData() => Array.Empty<ScienceData>();

    public int GetScienceCount() => 0;

    public bool IsRerunnable() => rerunnable;

    public void ReviewData() => Base(nameof(ReviewData));

    public void ReviewDataItem(ScienceData data) => Base(nameof(ReviewDataItem));

    public void DumpData(ScienceData data) => Base(nameof(DumpData));

    public void ReturnData(ScienceData data) => Base(nameof(ReturnData));
}

/// <summary>A part's data store (slice 1: refuses every store, so data stays in the module).</summary>
public partial class ModuleScienceContainer : PartModule
{
    [KSPField] public bool canBeTransferredToInVessel;

    public bool StoreData(List<IScienceDataContainer> containers, bool dumpRepeats) => false;

    public bool StoreData(List<IScienceDataContainer> containers, bool dumpRepeats, bool something, bool other) => false;
}

/// <summary>A lab (not simulated through the stand-in).</summary>
public partial class ModuleScienceLab : PartModule
{
    public System.Collections.IEnumerator ProcessData(ScienceData data, Callback<ScienceData> onComplete)
    {
        yield break;
    }
}

/// <summary>The lab finder of the science dialog: never finds one in slice 1.</summary>
public class ScienceLabSearch
{
    public ModuleScienceLab NextLabForData;

    public ScienceLabSearch(Vessel vessel, ScienceData data)
    {
    }

    public bool NextLabForDataFound => NextLabForData != null;

    public void PostErrorToScreen()
    {
    }
}

/// <summary>A stock environment sensor (the base of a mod's sensor). Readings are not simulated through the stand-in in slice 1.</summary>
public class ModuleEnviroSensor : PartModule
{
    /// <summary>The sensor kinds; names are the stock configs' <c>sensorType</c> values, the numbers <c>[H]</c>.</summary>
    public enum SensorType
    {
        TEMP = 0,
        GRAV = 1,
        ACC = 2,
        PRES = 3,
    }

    [KSPField] public SensorType sensorType;
    [KSPField(isPersistant = true)] public bool sensorActive;
    [KSPField(guiActive = true, guiName = "Display")] public string readoutInfo = "";
}

/// <summary>An asteroid (none exist through the stand-in in slice 1).</summary>
public partial class ModuleAsteroid : PartModule
{
    [KSPField(isPersistant = true)] public int seed;
    [KSPField(isPersistant = true)] public string prefabBaseURL = "";
}

/// <summary>A page of the science result dialog: recorded, not drawn.</summary>
public partial class ExperimentResultDialogPage
{
    public ExperimentResultDialogPage(Part host, ScienceData experimentData, float xmitDataScalar, float labDataBoost, bool showTransmitWarning, string transmitWarningMessage,
        bool showResetOption, ScienceLabSearch labSearch, Callback<ScienceData> onDiscardData, Callback<ScienceData> onKeepData, Callback<ScienceData> onTransmitData, Callback<ScienceData> onSendToLab)
    {
        this.host = host;
        pageData = experimentData;
        this.xmitDataScalar = xmitDataScalar;
        OnDiscardData = onDiscardData;
        OnKeepData = onKeepData;
        OnTransmitData = onTransmitData;
        OnSendToLab = onSendToLab;
    }

    public Part host;
    public ScienceData pageData;
    public float xmitDataScalar;
    public Callback<ScienceData> OnDiscardData;
    public Callback<ScienceData> OnKeepData;
    public Callback<ScienceData> OnTransmitData;
    public Callback<ScienceData> OnSendToLab;
}

namespace KSP.UI.Screens.Flight.Dialogs
{
    /// <summary>The science result dialog: a page shown is recorded in <see cref="Periapsis.ModHost.Native.Game.GameHooks.ResultPages"/>.</summary>
    public partial class ExperimentsResultDialog : MonoBehaviour
    {
        public static ExperimentsResultDialog DisplayResult(ExperimentResultDialogPage page)
        {
            Periapsis.ModHost.Native.Game.GameHooks.ResultPages.Add(page);
            return new GameObject("ExperimentsResultDialog").AddComponent<ExperimentsResultDialog>();
        }
    }
}

/// <summary>Where a screen message is drawn. Order as the reference lists them; values <c>[H]</c>.</summary>
public enum ScreenMessageStyle
{
    UPPER_LEFT = 0,
    UPPER_CENTER = 1,
    UPPER_RIGHT = 2,
    LOWER_CENTER = 3,
    KERBAL_EVA = 4,
}

/// <summary>A message on screen.</summary>
public partial class ScreenMessage
{
    public ScreenMessage(string text, float duration, ScreenMessageStyle style)
    {
        message = text;
        this.duration = duration;
        this.style = style;
    }

    public string message;
    public float duration;
    public ScreenMessageStyle style;

    /// <summary>Plan 2125: the wall-clock time (milliseconds) of the last post, so a message a mod posts again every frame (a hint) lasts its duration from the last one.</summary>
    internal long PeriapsisPostedMs;
}

/// <summary>Screen messages: recorded in <see cref="Periapsis.ModHost.Native.Game.GameHooks.Messages"/> (the host forwards them).</summary>
public partial class ScreenMessages : MonoBehaviour
{
    public static ScreenMessage PostScreenMessage(string message) => PostScreenMessage(message, 3f, ScreenMessageStyle.UPPER_CENTER);

    public static ScreenMessage PostScreenMessage(string message, float duration) => PostScreenMessage(message, duration, ScreenMessageStyle.UPPER_CENTER);

    public static ScreenMessage PostScreenMessage(string message, float duration, ScreenMessageStyle style)
    {
        var m = new ScreenMessage(message, duration, style) { PeriapsisPostedMs = System.Environment.TickCount64 };
        Periapsis.ModHost.Native.Game.GameHooks.Messages.Add(m);
        EngineRuntime.Current.Guard(() => Debug.Log("[screen] " + message));
        return m;
    }

    /// <summary>
    /// Plan 1624: posts a message the mod built (5 corpus DLLs). Plan 2125: a message posted again while it is still in the list (a mod's hint, posted every
    /// frame while it applies) is the same message with its time renewed and its place last, as the original's, not one more entry a frame.
    /// </summary>
    public static ScreenMessage PostScreenMessage(ScreenMessage msg)
    {
        if (msg == null)
            return null;
        msg.PeriapsisPostedMs = System.Environment.TickCount64;
        var list = Periapsis.ModHost.Native.Game.GameHooks.Messages;
        var at = list.LastIndexOf(msg);
        if (at >= 0)
        {
            if (at != list.Count - 1)
            {
                list.RemoveAt(at);
                list.Add(msg);
            }
            return msg;
        }
        list.Add(msg);
        EngineRuntime.Current.Guard(() => Debug.Log("[screen] " + msg.message));
        return msg;
    }

    /// <summary>Plan 2125: the texts of the messages still within their duration, oldest first (a duration of nothing counts as the original's default, 3 s).</summary>
    public static System.Collections.Generic.List<string> PeriapsisLiveTexts(int most)
    {
        var now = System.Environment.TickCount64;
        var live = new System.Collections.Generic.List<string>();
        var messages = Periapsis.ModHost.Native.Game.GameHooks.Messages;
        for (var i = messages.Count - 1; i >= 0 && live.Count < most; i--)
        {
            var m = messages[i];
            if (m.PeriapsisPostedMs == 0 || string.IsNullOrWhiteSpace(m.message))
                continue;
            var age = now - m.PeriapsisPostedMs;
            if (age > 30000)
                break; // the list is in post order: the rest is older still
            if (age <= (m.duration > 0f ? m.duration : 3f) * 1000f && !live.Contains(m.message))
                live.Insert(0, m.message);
        }
        return live;
    }

    public static void RemoveMessage(ScreenMessage msg) => Periapsis.ModHost.Native.Game.GameHooks.Messages.Remove(msg);
}

/// <summary>Yes/no text.</summary>
public static class RUIutils
{
    public static string GetYesNoUIString(bool value) => value ? "Yes" : "No";
}

/// <summary>
/// The loaded config database (the host's lookup). Plan 1636: a loading step, as in the original (RasterPropMonitor's vessel computer asks it
/// <c>IsReady()</c> through the loading-step base; on a plain class that call was not type-safe and the runtime crashed with an access violation
/// [C: measured]). It lives on its own object, kept across scenes.
/// </summary>
public partial class GameDatabase : LoadingSystem
{
    public class TextureInfo
    {
        public string name = "";

        /// <summary>Plan 1633: the texture (ReStock). No pixels are loaded through the database [H].</summary>
        public UnityEngine.Texture2D texture;

        /// <summary>Plan 1633: the texture as a normal map (ReStock): the same texture [H].</summary>
        public UnityEngine.Texture2D normalMap => texture;
    }

    private static GameDatabase _instance;

    /// <summary>Plan 1653: a fresh world reads the folder tree again (a mod edits its file lists: ReStock's blacklist replaces files in place).</summary>
    public static void PeriapsisResetRoot()
    {
        if (_instance != null)
        {
            _instance._root = null;
            _instance._gameDataTextures = null; // plan 1771: the texture stand-ins are listed again
        }
    }

    public static GameDatabase Instance
    {
        get
        {
            if (_instance == null)
            {
                var go = new UnityEngine.GameObject("GameDatabase");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _instance = go.AddComponent<GameDatabase>();
            }
            return _instance;
        }
    }

    public List<TextureInfo> databaseTexture = new List<TextureInfo>();

    private readonly Dictionary<string, UnityEngine.Texture2D> _textures = new Dictionary<string, UnityEngine.Texture2D>();

    /// <summary>
    /// Plan 1615: a texture by url. Plan 1647: the file's pixels when the host reads its format (<see cref="Periapsis.ModHost.Native.Game.GameHooks.TextureFile"/>:
    /// PNG, and the renamed PNGs a mod ships as <c>.truecolor</c>), one shared texture per url; otherwise an empty texture of that name, as before.
    /// Plan 1771: a texture file the host does not decode (DDS, the rest) is a stand-in named by its url whose width and height are read from the file's
    /// header when first asked; a PNG gets its pixels on the first call here. A url with no file is an empty texture, as before.
    /// </summary>
    public UnityEngine.Texture2D GetTexture(string url, bool asNormalMap)
    {
        url ??= "";
        var path = FindFile(url, TextureExtensions);
        if (path is null)
            return _textures.TryGetValue(url, out var known) ? known : new UnityEngine.Texture2D { name = url };
        var tex = StandInFor(url, path);
        // Plan 2035: a DDS file is read by the hook too (its DXT1/DXT5 base level); the hook refuses the rest.
        if (_pixelsTried.Add(url) && Periapsis.ModHost.Native.Game.GameHooks.TextureFile is { } load && (HasPngSignature(path) || path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) && load(path) is { } read)
            tex.PeriapsisAdoptPixels(read);
        return tex;
    }

    /// <summary>Plan 1771: the stand-in of a url, made once from its file and kept (the same object for the database and the engine search).</summary>
    private UnityEngine.Texture2D StandInFor(string url, string path)
    {
        if (_textures.TryGetValue(url, out var tex))
            return tex;
        tex = new UnityEngine.Texture2D { name = url, PeriapsisSizeFromFile = () => TextureHeaderSize(path) };
        _textures[url] = tex;
        return tex;
    }

    /// <summary>Plan 1771: the pixels of the PNG files were tried (a file is decoded at most once).</summary>
    private readonly System.Collections.Generic.HashSet<string> _pixelsTried = new(System.StringComparer.Ordinal);

    private List<UnityEngine.Texture2D> _gameDataTextures;

    /// <summary>
    /// Plan 1771: a stand-in named by its url for every texture file under GameData (the install's textures are loaded for the whole session, and a mod
    /// finds one by name through <c>Resources.FindObjectsOfTypeAll</c>). Built once per world, sizes read from the headers on demand, no pixels decoded.
    /// </summary>
    public IEnumerable<UnityEngine.Texture2D> GameDataTextureStandIns()
    {
        if (_gameDataTextures is not null)
            return _gameDataTextures;
        _gameDataTextures = new List<UnityEngine.Texture2D>();
        var dataRoot = System.IO.Path.Combine(Periapsis.ModHost.Native.Game.GameHooks.InstallRoot ?? "", "GameData");
        if (!System.IO.Directory.Exists(dataRoot))
            return _gameDataTextures;
        // One file per url, the first extension in TextureExtensions order (the one FindFile would return).
        var best = new Dictionary<string, (int Rank, string Path)>(System.StringComparer.Ordinal);
        foreach (var file in System.IO.Directory.EnumerateFiles(dataRoot, "*", System.IO.SearchOption.AllDirectories))
        {
            var ext = System.IO.Path.GetExtension(file);
            var rank = System.Array.IndexOf(TextureExtensions, ext.ToLowerInvariant());
            if (rank < 0)
                continue;
            var rel = System.IO.Path.GetRelativePath(dataRoot, file);
            var stem = rel.Substring(0, rel.Length - ext.Length).Replace(System.IO.Path.DirectorySeparatorChar, '/');
            if (!best.TryGetValue(stem, out var current) || rank < current.Rank)
                best[stem] = (rank, file);
        }
        var urls = new List<string>(best.Keys);
        urls.Sort(System.StringComparer.Ordinal);
        foreach (var url in urls)
            _gameDataTextures.Add(StandInFor(url, best[url].Path));
        return _gameDataTextures;
    }

    /// <summary>Plan 1771: true when the file starts with the PNG signature (the only format the host decodes; checked before a whole-file read).</summary>
    private static bool HasPngSignature(string path)
    {
        try
        {
            using var f = System.IO.File.OpenRead(path);
            var head = new byte[8];
            return f.Read(head, 0, 8) == 8 && head[0] == 0x89 && head[1] == (byte)'P' && head[2] == (byte)'N' && head[3] == (byte)'G';
        }
        catch (System.IO.IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Plan 1771: a texture file's width and height from its header, read without decoding: DDS (the header's height and width), PNG (IHDR), JPEG (the
    /// first frame header) and TGA (the image header). Any other file, or one that does not parse: (0, 0) [H: MBM has no size read here].
    /// </summary>
    internal static (int Width, int Height) TextureHeaderSize(string path)
    {
        try
        {
            using var f = System.IO.File.OpenRead(path);
            var head = new byte[32];
            var n = f.Read(head, 0, head.Length);
            if (n >= 20 && head[0] == 'D' && head[1] == 'D' && head[2] == 'S' && head[3] == ' ')
                return (System.BitConverter.ToInt32(head, 16), System.BitConverter.ToInt32(head, 12));
            if (n >= 24 && head[0] == 0x89 && head[1] == (byte)'P' && head[2] == (byte)'N' && head[3] == (byte)'G')
                return (BigEndian32(head, 16), BigEndian32(head, 20));
            if (n >= 2 && head[0] == 0xFF && head[1] == 0xD8)
                return JpegSize(f);
            if (n >= 16 && string.Equals(System.IO.Path.GetExtension(path), ".tga", System.StringComparison.OrdinalIgnoreCase))
                return (head[12] | (head[13] << 8), head[14] | (head[15] << 8));
        }
        catch (System.IO.IOException)
        {
        }
        return (0, 0);
    }

    private static int BigEndian32(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

    /// <summary>Plan 1771: the size of a JPEG from its start-of-frame segment (the file is read segment by segment, not whole).</summary>
    private static (int Width, int Height) JpegSize(System.IO.Stream f)
    {
        f.Position = 2;
        var b = new byte[2];
        while (f.Read(b, 0, 2) == 2 && b[0] == 0xFF)
        {
            var marker = b[1];
            if (marker == 0xFF)
            {
                f.Position--;
                continue;
            }
            // Start-of-frame markers, except DHT (C4), JPG (C8) and DAC (CC).
            if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                var frame = new byte[7];
                if (f.Read(frame, 0, 7) != 7)
                    break;
                return ((frame[5] << 8) | frame[6], (frame[3] << 8) | frame[4]);
            }
            if (f.Read(b, 0, 2) != 2)
                break;
            var length = (b[0] << 8) | b[1];
            f.Position += length - 2;
        }
        return (0, 0);
    }

    /// <summary>A node by url: the file's path under GameData without extension, then the node's name (e.g. <c>Mod/Resources/File/NODE</c>).</summary>
    public ConfigNode GetConfigNode(string url) => Periapsis.ModHost.Native.Game.GameHooks.DatabaseNode?.Invoke(url);

    /// <summary>
    /// Plan 1620: every top-level node of a type (<c>PART</c>, a mod's own settings node), across the database (patches applied). Plan 2020: each config's
    /// <c>parent</c> is its file (the url is the path without the node's name), as the original's configs have: a mod that reads <c>parent.url</c> threw without it.
    /// </summary>
    public UrlDir.UrlConfig[] GetConfigs(string typeName)
    {
        var files = new Dictionary<string, UrlDir.UrlFile>(StringComparer.Ordinal);
        var configs = new List<UrlDir.UrlConfig>();
        foreach (var (url, node) in Periapsis.ModHost.Native.Game.GameHooks.DatabaseConfigs?.Invoke(typeName) ?? new List<(string, ConfigNode)>())
        {
            var cut = url.LastIndexOf('/');
            var fileUrl = cut < 0 ? "" : url[..cut];
            if (!files.TryGetValue(fileUrl, out var file))
                files[fileUrl] = file = new UrlDir.UrlFile(fileUrl);
            configs.Add(new UrlDir.UrlConfig(url, node) { parent = file });
        }
        return configs.ToArray();
    }

    /// <summary>Plan 1620: the nodes of <see cref="GetConfigs"/>.</summary>
    public ConfigNode[] GetConfigNodes(string typeName) => Array.ConvertAll(GetConfigs(typeName), c => c.config);

    /// <summary>Plan 1620: true when <see cref="GetConfigNode"/> finds the url.</summary>
    public bool ExistsConfigNode(string url) => GetConfigNode(url) is not null;

    /// <summary>Plan 1628: the crew trait configs (ModuleManager reloads them after patching).</summary>
    public Experience.ExperienceSystemConfig ExperienceConfigs { get; } = new Experience.ExperienceSystemConfig();

    /// <summary>
    /// Plan 1629: a model by its url. Plan 1631: the host's object tree of the .mu file (inactive; a mod instantiates it), or null when there is none.
    /// </summary>
    public UnityEngine.GameObject GetModel(string url) => Periapsis.ModHost.Native.Game.GameHooks.Model?.Invoke(url);

    /// <summary>Plan 1751 (Kerbal Attachment System): the model of a url as a prefab (the same object tree; a mod copies it, nothing is drawn from it here).</summary>
    public UnityEngine.GameObject GetModelPrefab(string url)
    {
        if (GetModel(url) is { } model)
            return model;
        // Plan 1758: KAS 1.12 asks for "KAS/Models/Joint/model", which its zip does not ship; its telescopic pipe takes the model's children "Joint" and
        // "PivotAxle" by name at once. That model is an empty object with those two children, logged once, so the pipe's lookup finds them (no mesh is
        // drawn). Any other missing model stays null, as before.
        if (!url.EndsWith("Joint/model", System.StringComparison.Ordinal))
            return null;
        if (_missingModels.Add(url))
            UnityEngine.Debug.LogWarning("model not in the install, an empty joint stands in (no mesh): " + url);
        var joint = new UnityEngine.GameObject(url);
        foreach (var child in new[] { "Joint", "PivotAxle" })
            new UnityEngine.GameObject(child).transform.SetParent(joint.transform, false);
        return joint;
    }

    private readonly System.Collections.Generic.HashSet<string> _missingModels = new(System.StringComparer.Ordinal);
    private UrlDir _root;

    /// <summary>Plan 1627: the GameData folder tree (3 corpus DLLs: ModuleManager, ReStock, Contract Configurator), read from disk as it is walked.</summary>
    public UrlDir root => _root ??= new UrlDir(null, System.IO.Path.Combine(Periapsis.ModHost.Native.Game.ModWriteOverlay.ModsRootOr(Periapsis.ModHost.Native.Game.GameHooks.InstallRoot) ?? "", "GameData"), UrlDir.DirectoryType.GameData); // plan 1912: the mods' root

    /// <summary>Plan 1627: the file under GameData a url names (its path without extension), with one of the given extensions; null if none.</summary>
    private static string FindFile(string url, string[] extensions)
    {
        if (string.IsNullOrEmpty(url) || Periapsis.ModHost.Native.Game.GameHooks.InstallRoot is null)
            return null;
        var stem = System.IO.Path.Combine(Periapsis.ModHost.Native.Game.GameHooks.InstallRoot, "GameData", url.Replace('/', System.IO.Path.DirectorySeparatorChar));
        foreach (var e in extensions)
            if (System.IO.File.Exists(stem + e))
                return stem + e;
        return null;
    }

    private static readonly string[] TextureExtensions = { ".dds", ".png", ".jpg", ".jpeg", ".tga", ".mbm", ".truecolor" };
    private static readonly string[] AudioExtensions = { ".wav", ".ogg" };

    /// <summary>Plan 1627: true when a texture file of that url is under GameData (3 corpus DLLs).</summary>
    public bool ExistsTexture(string url) => FindFile(url, TextureExtensions) is not null;

    /// <summary>Plan 1627: the texture's entry (its name), or null when no such file exists.</summary>
    public TextureInfo GetTextureInfo(string url) => ExistsTexture(url) ? new TextureInfo { name = url } : null;

    /// <summary>Plan 1627: true when a sound file of that url is under GameData.</summary>
    public bool ExistsAudioClip(string url) => FindFile(url, AudioExtensions) is not null;

    /// <summary>Plan 1627: a sound by url: a named clip with no samples (the layer plays nothing [H]), or null when no such file exists.</summary>
    public UnityEngine.AudioClip GetAudioClip(string url) => ExistsAudioClip(url) ? new UnityEngine.AudioClip { name = url } : null;

    /// <summary>Plan 1627: a recompile request (ModuleManager, Contract Configurator); nothing is recompiled here [H].</summary>
    public bool Recompile { get; set; }
}

namespace KSP.Localization
{
    /// <summary>Localisation: a key becomes its text through the host, any other string is returned as is.</summary>
    public sealed class Localizer
    {
        /// <summary>Plan 1628: the one instance (ModuleManager asks for it; a class, no longer static, so the getter can return it).</summary>
        public static Localizer Instance { get; } = new Localizer();

        private Localizer()
        {
        }

        /// <summary>The formatter's tag pass over parameters (each <c>#tag</c> replaced by its text). The background-simulation mod binds it by reflection
        /// (instance, any visibility) into a delegate in a static constructor, so without it none of its resource brokers, rules or processes load.</summary>
        private System.Collections.Generic.List<string> ReplaceTags(string[] args)
        {
            var list = new System.Collections.Generic.List<string>();
            if (args != null)
                foreach (var a in args)
                    list.Add(a != null && a.StartsWith("#", System.StringComparison.Ordinal) ? Format(a) : a);
            return list;
        }

        /// <summary>Plan 1628: the host chooses the language; a mod's switch is refused [H: false, the language stays].</summary>
        public static bool SwitchToLanguage(string lang) => string.Equals(lang, CurrentLanguage, System.StringComparison.OrdinalIgnoreCase);

        public static string Format(string template) => Periapsis.ModHost.Native.Game.GameHooks.Localize?.Invoke(template) ?? template;

        /// <summary>Plan 1619 (Contract Configurator binds it): the text of a tag in the chosen language (falling back to en-us), or the tag.</summary>
        public static string GetStringByTag(string tag) => Format(tag);

        /// <summary>Plan 1619: false when no dictionary holds the tag (the lookup returned it unchanged).</summary>
        public static bool TryGetStringByTag(string tag, out string value)
        {
            value = Format(tag);
            return !string.Equals(value, tag, System.StringComparison.Ordinal);
        }

        /// <summary>Plan 1619: the chosen language's code (e.g. <c>en-us</c>).</summary>
        public static string CurrentLanguage => Periapsis.ModHost.Native.Game.GameHooks.Language ?? "en-us";

        public static string Format(string template, params string[] list)
        {
            var text = Format(template);
            // Plan 1636: a placeholder may carry modifiers before a colon (<<C:1>>: the argument with its first letter capitalised); the
            // modifiers other than capitalisation (grammatical case and gender) are dropped [P: the localisation format's public description].
            return PlaceholderPattern.Replace(text, m =>
            {
                var i = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) - 1;
                if (i < 0 || i >= list.Length)
                    return m.Value;
                var arg = list[i] ?? "";
                return m.Groups[1].Value.IndexOf('C') >= 0 && arg.Length > 0 ? char.ToUpperInvariant(arg[0]) + arg.Substring(1) : arg;
            });
        }

        private static readonly System.Text.RegularExpressions.Regex PlaceholderPattern =
            new System.Text.RegularExpressions.Regex(@"<<(?:([A-Za-z0-9]*):)?(\d+)>>", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        public static string Format(string template, params object[] list)
        {
            var s = new string[list.Length];
            for (var i = 0; i < list.Length; i++)
                s[i] = list[i]?.ToString() ?? "";
            return Format(template, s);
        }
    }
}

namespace CommNet
{
    /// <summary>The comm network scenario (off in the stand-in).</summary>
    public partial class CommNetScenario : ScenarioModule
    {
        public static bool CommNetEnabled => false;
    }
}
