// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using UnityEngine;

// Plan 1701 (ADR-020): the stand-in types and members that KSPCommunityFixes' method bodies name and that no stand-in declares yet. Names and
// shapes come from the corpus DLL's metadata (the census's MethodGaps ranking, one member at a time, most methods unblocked first). None of them
// runs a stock behaviour here: they are the names the community fixes bind to, so their methods compile. Harmony members are not in this file.

namespace Expansions.Serenity
{
    /// <summary>The stock robotic servo base. KSPCommunityFixes' servo fix names the type and reads <c>servoInitComplete</c> [H].</summary>
    public class BaseServo
    {
        public bool servoInitComplete;
    }
}

namespace KSP.UI.Screens
{
    /// <summary>The stock craft browser search (its type only; no member is read here) [H].</summary>
    public class CraftSearch
    {
    }
}

namespace KSP.UI.Screens.Editor
{
    /// <summary>The editor's part-list tooltip: the part it shows (<c>partRef</c>) [H].</summary>
    public class PartListTooltip
    {
        public Part partRef;
    }
}

namespace KSP.UI.Screens.DebugToolbar
{
    /// <summary>The debug toolbar's console window (its type only) [H].</summary>
    public class DebugScreenConsole
    {
    }
}

/// <summary>Developer logging helper; the stock one writes to the log. The stand-in prints nothing [H].</summary>
public static class PDebug
{
    public static void Log(object message)
    {
    }
}

/// <summary>A stock game event's base class: its name and debug flag, and the registry of events by name [H].</summary>
public class BaseGameEvent
{
    public static Dictionary<string, BaseGameEvent> eventsByName = new Dictionary<string, BaseGameEvent>();

    public string eventName = "";
    public bool debugEvent;

    public string EventName => eventName;
}

/// <summary>The stock part-action group window (its type only) [H].</summary>
public class UIPartActionGroup
{
}

/// <summary>The stock orbit targeter (its type only) [H].</summary>
public class OrbitTargeter
{
}

/// <summary>The stock collision manager (its type only) [H].</summary>
public partial class CollisionManager
{
}

/// <summary>The stock maneuver tool (its type only) [H].</summary>
public class ManeuverTool
{
}

/// <summary>
/// The stock planetary quad-sphere cache: the terrain quality presets. <see cref="PresetList"/> is the install's <c>settings.cfg</c> TERRAIN node (its
/// <c>preset</c>, the selected quality, and one PRESET node per quality with that quality's PLANET nodes) [C: the reference install's settings.cfg].
/// Empty when the host gives no install root.
/// </summary>
public class PQSCache
{
    /// <summary>One body's level-of-detail settings inside a quality preset (a PLANET node).</summary>
    public class PQSSpherePreset
    {
        public string name;
        public double minDistance;
        public int minSubdivision;
        public int maxSubdivision;

        public PQSSpherePreset(string name, double minDistance, int minSubdivision, int maxSubdivision)
        {
            this.name = name;
            this.minDistance = minDistance;
            this.minSubdivision = minSubdivision;
            this.maxSubdivision = maxSubdivision;
        }
    }

    /// <summary>One terrain quality (a PRESET node): its name and the settings of each body.</summary>
    public class PQSPreset
    {
        public string name = "";
        public List<PQSSpherePreset> spherePresets = new List<PQSSpherePreset>();

        public PQSPreset()
        {
        }

        /// <summary>Reads a PRESET node: its name, and one sphere preset per PLANET node.</summary>
        public void Load(ConfigNode node)
        {
            name = node.GetValue("name") ?? "";
            spherePresets.Clear();
            foreach (ConfigNode planet in node.GetNodes("PLANET"))
            {
                double minDistance = 0;
                int minSubdivision = 0, maxSubdivision = 0;
                planet.TryGetValue("minDistance", ref minDistance);
                planet.TryGetValue("minSubdivision", ref minSubdivision);
                planet.TryGetValue("maxSubdivision", ref maxSubdivision);
                spherePresets.Add(new PQSSpherePreset(planet.GetValue("name") ?? "", minDistance, minSubdivision, maxSubdivision));
            }
        }
    }

    /// <summary>
    /// The terrain quality presets: the selected quality's name (the host's, see <see cref="ReadPresetList(ConfigNode)"/>) and the presets in order (Low,
    /// Default, High first). <see cref="InstallPreset"/> is the install's own selection.
    /// </summary>
    public class PQSGlobalPresetList
    {
        public string preset = "";
        public string InstallPreset = "";
        public List<PQSPreset> presets = new List<PQSPreset>();
    }

    /// <summary>The terrain quality presets of the install's settings (read once, when the type is first used).</summary>
    public static PQSGlobalPresetList PresetList = ReadPresetList(Periapsis.ModHost.Native.Game.GameHooks.InstallRoot);

    /// <summary>The presets of an install root's <c>settings.cfg</c>; empty when the root or the file is missing.</summary>
    public static PQSGlobalPresetList ReadPresetList(string installRoot)
    {
        if (string.IsNullOrEmpty(installRoot))
            return new PQSGlobalPresetList();
        return ReadPresetList(ConfigNode.Load(System.IO.Path.Combine(installRoot, "settings.cfg")));
    }

    /// <summary>The presets of a parsed settings file (its TERRAIN node); empty when the file has none.</summary>
    public static PQSGlobalPresetList ReadPresetList(ConfigNode settings)
    {
        var list = new PQSGlobalPresetList();
        ConfigNode terrain = settings?.GetNode("TERRAIN");
        if (terrain == null)
            return list;
        foreach (ConfigNode presetNode in terrain.GetNodes("PRESET"))
        {
            var preset = new PQSPreset();
            preset.Load(presetNode);
            list.presets.Add(preset);
        }
        // Plan 2056: the selected quality the host reports is the highest preset the install defines (the last PRESET node: High in the stock
        // install). Periapsis draws its own terrain at its own detail, so the install's selection (its `preset`, Default in the reference install)
        // says nothing about what the host draws. Kopernicus compares this name with its own shipped selection (High) in its update and shows
        // "You have changed the Terrain Detail setting" when they differ. The install's own selection stays in InstallPreset.
        list.InstallPreset = terrain.GetValue("preset") ?? "";
        list.preset = list.presets.Count > 0 ? list.presets[list.presets.Count - 1].name : list.InstallPreset;
        return list;
    }
}

/// <summary>A stock module that reports a space object's information (its type only) [H].</summary>
public partial class ModuleSpaceObjectInfo
{
}

/// <summary>Part geometry helpers; the list of variant objects that are switched off [H].</summary>
public static class PartGeometryUtil
{
    public static List<string> disabledVariantGOs = new List<string>();

    /// <summary>Plan 1865 (KAS asks for a part's collider bounds when it places a link end): the host keeps no collider volumes for a model object, so
    /// the bounds are empty at the object's position [H: the real bounds are the colliders' union].</summary>
    public static Bounds GetColliderBounds(GameObject go) => new Bounds(go != null ? go.transform.position : Vector3.zero, Vector3.zero);

    /// <summary>The bounds of the part's renderers in world space, one per renderer (a procedural fairing's shielding reads them).</summary>
    public static Bounds[] GetRendererBounds(Part p)
    {
        if (p == null)
            return System.Array.Empty<Bounds>();
        var renderers = p.gameObject.GetComponentsInChildren<Renderer>(false);
        var list = new List<Bounds>(renderers.Length);
        foreach (var r in renderers)
            list.Add(r.bounds);
        return list.ToArray();
    }

    /// <summary>The union of <paramref name="bounds"/> in <paramref name="relativeTo"/>'s frame (each box's eight corners carried into it).</summary>
    public static Bounds MergeBounds(Bounds[] bounds, Transform relativeTo)
    {
        var merged = new Bounds();
        var first = true;
        foreach (var b in bounds)
            for (var i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var local = relativeTo != null ? relativeTo.InverseTransformPoint(corner) : corner;
                if (first)
                {
                    merged = new Bounds(local, Vector3.zero);
                    first = false;
                }
                else
                    merged.Encapsulate(local);
            }
        return merged;
    }

    /// <summary>The mean of the boxes' centres in <paramref name="relativeTo"/>'s frame.</summary>
    public static Vector3 FindBoundsCentroid(Bounds[] bounds, Transform relativeTo)
    {
        if (bounds == null || bounds.Length == 0)
            return Vector3.zero;
        var sum = Vector3.zero;
        foreach (var b in bounds)
            sum += relativeTo != null ? relativeTo.InverseTransformPoint(b.center) : b.center;
        return sum / bounds.Length;
    }
}
