// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1887: the stand-in members and types the Kopernicus body path (Configuration, Components and the callees in Kopernicus.dll) names. Generated from
// the census (ModLoadCensusTests, PERIAPSIS_BODY_GAPS_OUT): one partial declaration per owner, neutral bodies, names and signatures as the census reads them.

public partial class DiscoveryInfo
{
    public KnowledgeItem<string> name;
}

public partial class GameEvents
{
    public static EventData<Vessel> onAsteroidSpawned = new EventData<Vessel>("onAsteroidSpawned");
    public static EventData<Vessel> onNewVesselCreated = new EventData<Vessel>("onNewVesselCreated");
}

public partial class KSPUtil
{
    public static UnityEngine.Texture2DArray GenerateTexture2DArray(System.Collections.Generic.List<UnityEngine.Texture2D> p0, UnityEngine.TextureFormat p1, bool p2) { return default; }
}

public partial class PQSROCControl : PQSMod
{
    public System.Collections.Generic.List<LandClassROC> rocs;
}

public partial class PSystemManager
{
    public static System.Collections.Generic.Dictionary<CelestialBody, OrbitRendererData> OrbitRendererDataCache;
}

public partial class SpaceObjectCollider : MonoBehaviour
{
    public System.Collections.Generic.List<SpaceObjectCollider.CompositeSolid> solids;
    public partial class CompositeSolid
    {
        public System.Collections.Generic.List<SpaceObjectCollider.Chunk> chunks;
    }
}


namespace KSP.UI
{
    public partial class UICascadingList
    {
        public KSP.UI.UICascadingList.CascadingListItem AddCascadingItem(KSP.UI.UIListItem p0, KSP.UI.UIListItem p1, System.Collections.Generic.List<KSP.UI.UIListItem> p2, UnityEngine.UI.Button p3, int p4) { return default; }
    }

}

namespace KSP.UI.Screens
{
    public partial class KbApp_PlanetParameters
    {
        public System.Collections.Generic.List<KSP.UI.UIListItem> CreatePhysicalCharacteristics() { return new System.Collections.Generic.List<KSP.UI.UIListItem>(); }
    }

}

namespace LibNoise.Modifiers
{
    public partial class Terrace
    {
        public System.Collections.Generic.List<double> ControlPoints;
    }

}


/// <summary>Plan 1887: a value of the stock generic knowledge item (the mod reads its Value; nothing is shown).</summary>
public partial class KnowledgeItem<T>
{
    public string get_Value() { return default; }
}

/// <summary>Plan 1887: the rock-control land class type the body path names (type only).</summary>
public class LandClassROC { }

/// <summary>Plan 1887: the nested owners whose outer type had no other member in the census (the generator emitted none of them).</summary>
public partial class PQSLandControl
{
    public partial class LandClassScatter
    {
        public System.Collections.Generic.Stack<PQSMod_LandClassScatterQuad> cacheUnassigned;
        public System.Collections.Generic.List<PQSMod_LandClassScatterQuad> cacheAssigned;
    }
}

public partial class AssemblyLoader
{
    public partial class LoadedAssembyList
    {
        public bool Contains(string p0) { return default; }
    }
}
