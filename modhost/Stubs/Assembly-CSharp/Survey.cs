// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using UnityEngine;

// Plan 1627 (ADR-020): the resource survey and scanner types SCANsat and Contract Configurator bind to (census, modsigs). The resource distribution is
// read from the database's PLANETARY_RESOURCE, GLOBAL_RESOURCE and BIOME_RESOURCE nodes (the install's own config text, names a loader must match);
// no abundance is computed here: the stock survey is not run [H], our sim's own resource scan is the port's.

/// <summary>How a resource is harvested (values [P]: the install's ResourceType strings in this order).</summary>
public enum HarvestTypes
{
    Planetary = 0,
    Oceanic = 1,
    Atmospheric = 2,
    Exospheric = 3,
}

/// <summary>A distribution's numbers from its config node.</summary>
public class DistributionData
{
    public float PresenceChance { get; set; }
    public float MinAbundance { get; set; }
    public float MaxAbundance { get; set; }
    public float Variance { get; set; }
    public float Dispersal { get; set; }
    public float MinAltitude { get; set; }
    public float MaxAltitude { get; set; }
    public float MinRange { get; set; }
    public float MaxRange { get; set; }
}

/// <summary>One resource distribution node.</summary>
public class ResourceData
{
    public string ResourceName { get; set; } = "";
    public string PlanetName { get; set; } = "";
    public string BiomeName { get; set; } = "";
    public int ResourceType { get; set; }
    public DistributionData Distribution { get; set; } = new DistributionData();

    internal static ResourceData From(ConfigNode node)
    {
        var d = new ResourceData
        {
            ResourceName = node.GetValue("ResourceName") ?? "",
            PlanetName = node.GetValue("PlanetName") ?? "",
            BiomeName = node.GetValue("BiomeName") ?? "",
        };
        var type = 0;
        node.TryGetValue("ResourceType", ref type);
        d.ResourceType = type;
        var dist = node.GetNode("Distribution");
        if (dist != null)
        {
            float F(string n)
            {
                var v = 0f;
                dist.TryGetValue(n, ref v);
                return v;
            }

            d.Distribution = new DistributionData
            {
                PresenceChance = F("PresenceChance"), MinAbundance = F("MinAbundance"), MaxAbundance = F("MaxAbundance"), Variance = F("Variance"),
                Dispersal = F("Dispersal"), MinAltitude = F("MinAltitude"), MaxAltitude = F("MaxAltitude"), MinRange = F("MinRange"), MaxRange = F("MaxRange"),
            };
        }
        return d;
    }
}

/// <summary>The resource distribution lists, filled on first ask from the database.</summary>
public class ResourceCache : MonoBehaviour
{
    public class AbundanceSummary
    {
        public string ResourceName { get; set; } = "";
        public int BodyId { get; set; }
        public string BiomeName { get; set; } = "";
        public HarvestTypes HarvestType { get; set; }
        public float Abundance { get; set; }
    }

    private static ResourceCache _instance;

    public static ResourceCache Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = new ResourceCache();
                _instance.Fill();
            }
            return _instance;
        }
    }

    public List<ResourceData> PlanetaryResources { get; } = new List<ResourceData>();
    public List<ResourceData> GlobalResources { get; } = new List<ResourceData>();
    public List<ResourceData> BiomeResources { get; } = new List<ResourceData>();

    /// <summary>Computed abundances (none: the stock survey is not run [H]).</summary>
    public List<AbundanceSummary> AbundanceCache { get; } = new List<AbundanceSummary>();

    private void Fill()
    {
        foreach (var n in GameDatabase.Instance.GetConfigNodes("PLANETARY_RESOURCE"))
            PlanetaryResources.Add(ResourceData.From(n));
        foreach (var n in GameDatabase.Instance.GetConfigNodes("GLOBAL_RESOURCE"))
            GlobalResources.Add(ResourceData.From(n));
        foreach (var n in GameDatabase.Instance.GetConfigNodes("BIOME_RESOURCE"))
            BiomeResources.Add(ResourceData.From(n));
    }

    /// <summary>A fresh database (a new world) refills the lists on the next ask.</summary>
    public static void PeriapsisReset() => _instance = null;
}

/// <summary>
/// A request for a point's abundance (answered 0 [H]). Plan 1629: a value type, as SCANsat binds it (a class failed its zoom map's resource overlay with
/// "value type mismatch").
/// </summary>
public struct AbundanceRequest
{
    public double Altitude { get; set; }
    public string BiomeName { get; set; }
    public int BodyId { get; set; }
    public bool CheckForLock { get; set; }
    public bool ExcludeVariance { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string ResourceName { get; set; }
    public HarvestTypes ResourceType { get; set; }
}

/// <summary>Plan 1627: the stock resource map's queries (abundance 0 [H]).</summary>
public class ResourceMap
{
    public static ResourceMap Instance { get; } = new ResourceMap();

    public float GetAbundance(AbundanceRequest request) => 0f;

    private readonly HashSet<int> _unlocked = new HashSet<int>();

    /// <summary>Plan 1628: a body counts as surveyed once unlocked (SCANsat unlocks it after its own scan).</summary>
    public bool IsPlanetScanned(int bodyId) => _unlocked.Contains(bodyId);

    public bool IsBiomeUnlocked(int bodyId, string biomeName) => false;

    /// <summary>Plan 1628: marks the body surveyed for this session [H: not saved through the stand-in].</summary>
    public void UnlockPlanet(int bodyId) => _unlocked.Add(bodyId);
}

/// <summary>Which bodies have been surveyed, per game.</summary>
public class PlanetScanData
{
    public int PlanetId { get; set; }

    public PlanetScanData()
    {
    }

    public PlanetScanData(int planetId) => PlanetId = planetId;
}

public class ResourceGameSettings
{
    private readonly List<PlanetScanData> _scans = new List<PlanetScanData>();

    public List<PlanetScanData> GetPlanetScanInfo() => _scans;

    /// <summary>
    /// Plan 1628: the game's resource seed (SCANsat seeds its map noise with it; its missing getter stopped the big map painting). A fixed seed per
    /// process [H: the original keeps one per save].
    /// </summary>
    public int Seed { get; set; } = 1;
}

/// <summary>The resource scenario: its per-game settings.</summary>
public class ResourceScenario : ScenarioModule
{
    private static ResourceScenario _instance;

    public static ResourceScenario Instance => _instance ??= new ResourceScenario();

    public ResourceGameSettings gameSettings { get; } = new ResourceGameSettings();
}

/// <summary>The stock overlay drawer (nothing is drawn).</summary>
public class OverlayGenerator : MonoBehaviour
{
    private static OverlayGenerator _instance;

    public static OverlayGenerator Instance => _instance ??= new OverlayGenerator();

    public void ClearDisplay()
    {
    }
}

/// <summary>Scaled space (map scale 1 / 6000 [P: the scaled-space convention mods assume]).</summary>
public class ScaledSpace : MonoBehaviour
{
    public const float ScaleFactor = 6000f;

    /// <summary>Plan 1861: the inverse scale as the engine's float property (Kopernicus's sun-flare patch reads it every frame; the signature is Single).</summary>
    public static float InverseScaleFactor => 1f / ScaleFactor;

    /// <summary>Plan 1861: the scale factor as an instance field a mod reads; equal to <see cref="ScaleFactor"/> [P].</summary>
    public float scaleFactor = ScaleFactor;

    private static ScaledSpace _instance;

    /// <summary>
    /// Plan 1861: the one scaled-space object, made on first read. Each read gives it a child named for every FlightGlobals body that has none: the stock
    /// object has one child per body, and Kopernicus's shadow fix looks a body's child up by name (<c>Instance.transform.Find</c>) right after this read.
    /// </summary>
    public static ScaledSpace Instance
    {
        get
        {
            _instance ??= new GameObject("Scaled space").AddComponent<ScaledSpace>();
            foreach (var body in FlightGlobals.fetch.bodies)
                if (body != null && !string.IsNullOrEmpty(body.name) && _instance.transform.Find(body.name) == null)
                    new GameObject(body.name).transform.SetParent(_instance.transform);
            return _instance;
        }
    }

    public static Vector3d LocalToScaledSpace(Vector3d localSpace) => localSpace * (1.0 / ScaleFactor);

    /// <summary>Plan 1884: the in-place form a mod calls by reference (its IL takes the address of the vector).</summary>
    public static void LocalToScaledSpace(ref Vector3d localSpace) => localSpace = localSpace * (1.0 / ScaleFactor);

    /// <summary>Plan 1884: the scale factor as the engine's static method (Kopernicus's sun-flare patch reads it every frame).</summary>
    public static float get_ScaleFactor() => ScaleFactor;

    public static Vector3d ScaledToLocalSpace(Vector3d scaledSpace) => scaledSpace * ScaleFactor;
}

/// <summary>Surface features (none in this game [H]). Plan 1638: a behaviour, as SCANsat calls a component member on one (the base-type census).</summary>
public class ROC : MonoBehaviour
{
    public bool canbetaken;
    public string displayName = "";
    public int rocID;
    public bool smallROC;
}

public partial class ROCManager : MonoBehaviour
{
    private static ROCManager _instance;

    public static ROCManager Instance => _instance ??= new ROCManager();

    public bool RocsEnabledInCurrentGame => false;
}

/// <summary>Stock scanner modules (types for mods that disable them; none of their behaviour runs [H]).</summary>
public class ModuleOrbitalScanner : PartModule
{
    public void DisableModule()
    {
    }

    public void EnableModule()
    {
    }
}

public class ModuleOrbitalSurveyor : PartModule
{
    public void DisableModule()
    {
    }

    public void EnableModule()
    {
    }
}

public class ModuleResourceScanner : PartModule
{
    [KSPField] public string ResourceName = "";
    [KSPField] public int ScannerType;
    [KSPField] public float MaxAbundanceAltitude;
    [KSPField] public bool RequiresUnlock;

    public void DisableModule()
    {
    }

    public void EnableModule()
    {
    }
}

public partial class ModuleAnimationGroup : PartModule
{
    [KSPField(isPersistant = true)] public bool isDeployed;

    public void DeployModule() => isDeployed = true;

    public void RetractModule() => isDeployed = false;
}

/// <summary>A crash site's name.</summary>
public class CrashObjectName : MonoBehaviour
{
    public string objectName = "";
}

/// <summary>Player waypoints (kept in the waypoint list).</summary>
public class ScenarioCustomWaypoints : ScenarioModule
{
    public static void AddWaypoint(FinePrint.Waypoint waypoint) => FinePrint.WaypointManager.AddWaypoint(waypoint);

    public static void RemoveWaypoint(FinePrint.Waypoint waypoint) => FinePrint.WaypointManager.RemoveWaypoint(waypoint);
}
