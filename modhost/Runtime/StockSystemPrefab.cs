// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 1845: the stand-in stock planetary system prefab (<c>PSystemManager.systemPrefab</c>). In the original it exists from startup: a
/// <c>PSystem</c> whose <c>PSystemBody</c> tree holds one node per stock body, each with its <c>celestialBody</c> and a <c>scaledVersion</c> object.
/// Kopernicus's Injector reads it in Awake (<c>rootBody</c>, <c>children</c>, <c>celestialBody.bodyName</c> through <c>Utility.FindBody</c>), and
/// its <c>Templates</c> static constructor reads the "Jool" node's <c>scaledVersion</c> for a <c>MeshFilter</c>. Only those members are filled;
/// <c>pqsVersion</c> and <c>orbitDriver</c> stay null (no stand-in planet surface yet). The bodies come from the install's body catalogue
/// (the same bodies the sim uses), so the tree is the install's own, not a placeholder.
/// </summary>
public static class StockSystemPrefab
{
    /// <summary>
    /// The prefab for these bodies. <paramref name="bodies"/> lists each body's name and its parent's name (null for the root), the root first
    /// and then children after their parents. <paramref name="bodyFor"/> gives the stand-in <see cref="CelestialBody"/> of a name (the host's world makes
    /// it). A body whose parent is not listed hangs under the root, so every body is reachable from <c>rootBody</c>.
    /// </summary>
    public static PSystem Build(IReadOnlyList<(string Name, string? Parent)> bodies, Func<string, CelestialBody> bodyFor)
    {
        var nodes = new Dictionary<string, PSystemBody>(StringComparer.Ordinal);
        PSystemBody? root = null;
        foreach (var (name, parent) in bodies)
        {
            var celestial = bodyFor(name);
            // Plan 1879: a body node is a component on its own object (the original's is one); see BodyNode.
            var node = BodyNode(name, celestial != null ? celestial.flightGlobalsIndex : nodes.Count, celestial);
            // Plan 1904: the body's CelestialBody object is a child of its node, as the original's is. Kopernicus's template loader clones the node's object
            // and its copy's body is the clone of the CelestialBody inside it; with the body beside the node, every copy shared the template's body, and
            // Nissee's (Template Moho) rename of its body moved Moho, so Thatmo's search for Moho failed. The copy's body is then its own object.
            if (celestial != null)
                celestial.transform.SetParent(node.transform, false);
            node.scaledVersion = ScaledVersionOf(name);
            // Plan 1899: a planet's surface object (the stock one has it; the Sun does not). Kopernicus's PQSLoader reads it and copies its fields,
            // so a null here was a NullReferenceException (TargetException in CopyObjectFields) for Moho and the bodies after it.
            node.pqsVersion = name == "Sun" ? null : PqsVersionOf(name);
            nodes[name] = node;
            if (parent is not null && nodes.TryGetValue(parent, out var owner))
                owner.children.Add(node);
            else if (root is null)
                root = node;
            else
                root.children.Add(node);
        }
        var system = new GameObject("PSystem").AddComponent<PSystem>();
        system.rootBody = root ?? BodyNode("PSystemBody", 0, null);
        return system;
    }

    /// <summary>
    /// Plan 1845: the stock scene cameras that Kopernicus's ShadowMan looks up by name at start (the original has them from the loading screen on).
    /// Made once, as plain cameras with those names; nothing reads Camera.allCameras in the host, so no other path sees them.
    /// </summary>
    public static void MakeStockCameras()
    {
        foreach (var name in new[] { "Camera 00", "Camera 01", "Camera ScaledSpace", "Landscape Camera" })
        {
            if (Array.Exists(Camera.allCameras, c => c != null && c.name == name))
                continue;
            // Plan 1921: the stock cameras live across scene changes (the original keeps them from the loading screen on). Not kept, the host's scene
            // change destroyed "Camera ScaledSpace" once ShadowMan had added its own component to it, and ShadowMan's next Init threw on the null.
            var go = new GameObject(name);
            go.AddComponent<Camera>();
            UnityEngine.Object.DontDestroyOnLoad(go);
        }
    }

    /// <summary>
    /// Plan 1875: the in-flight-view sun object the stock game has from the loading screen on. Kopernicus's star copies the last one it finds
    /// (<c>Resources.FindObjectsOfTypeAll&lt;IVASun&gt;</c>) when it starts in the flight scene; none existed here, so its Start threw. Made once; the copy's
    /// transform is the star's (Kopernicus sets it), and nothing is drawn through it.
    /// </summary>
    public static void MakeStockIvaSun()
    {
        if (Resources.FindObjectsOfTypeAll<IVASun>().Length > 0)
            return;
        new GameObject("IVASun").AddComponent<IVASun>();
    }

    /// <summary>
    /// Plan 2332 slice D: the stock game holds its built-in models loaded from the start, and a planet pack names them as <c>BUILTIN/&lt;name&gt;</c>
    /// (the realism set's ground stations: <c>model = BUILTIN/Dish</c>). Kopernicus finds such a model among the loaded objects by name and renames what it
    /// found, so with none loaded the body that holds it failed in <c>PostApply</c> and the pack showed its warning. As plan 1758 does for a mod's missing
    /// model, each built-in name the planet-pack configs use gets a neutral placeholder: an empty, inactive object of that name, kept across scenes. No
    /// game content is copied; nothing is drawn through it. Returns how many were made.
    /// </summary>
    public static int MakeBuiltinModelPlaceholders(IEnumerable<ConfigNode> roots)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var root in roots)
            CollectBuiltinNames(root, names, 0);
        var made = 0;
        foreach (var name in names)
        {
            if (Array.Exists(Resources.FindObjectsOfTypeAll<GameObject>(), g => g != null && g.name == name))
                continue;
            var go = new GameObject(name);
            go.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(go);
            made++;
        }
        return made;
    }

    private const string BuiltinPrefix = "BUILTIN/";

    private static void CollectBuiltinNames(ConfigNode node, ISet<string> names, int depth)
    {
        if (node is null || depth > 64)
            return;
        foreach (ConfigNode.Value value in node.values)
        {
            var text = value.value?.Trim();
            if (text is { Length: > 8 } && text.StartsWith(BuiltinPrefix, StringComparison.Ordinal))
                names.Add(text.Substring(BuiltinPrefix.Length));
        }
        foreach (ConfigNode child in node.nodes)
            CollectBuiltinNames(child, names, depth + 1);
    }

    /// <summary>
    /// Plan 1926: the galaxy-cube control the stock game has from the loading screen on (its static <c>Instance</c>). Kopernicus's star sets the
    /// control's sun reference in its <c>SetAsActive</c>, which read the null <c>Instance</c> once the star was bound (the next fault after the
    /// star-component fix). Made once, and kept across scene changes as the stock one is.
    /// </summary>
    public static void MakeStockGalaxyCube()
    {
        if (GalaxyCubeControl.Instance != null)
            return;
        var go = new GameObject("GalaxyCubeControl");
        GalaxyCubeControl.Instance = go.AddComponent<GalaxyCubeControl>();
        UnityEngine.Object.DontDestroyOnLoad(go);
    }

    /// <summary>
    /// Plan 1879: a body node on its own object, named after the body. The original's <c>PSystemBody</c> is a component: Kopernicus's template loader
    /// clones the object and reads the copy's <c>PSystemBody</c> with <c>GetComponent</c>, and the plain class it was made as had no gameObject to clone,
    /// so the sun's body (<c>Template { name = Sun }</c>) failed in its <c>PostApply</c>.
    /// </summary>
    private static PSystemBody BodyNode(string name, int flightGlobalsIndex, CelestialBody? celestial)
    {
        var node = new GameObject(name).AddComponent<PSystemBody>();
        node.flightGlobalsIndex = flightGlobalsIndex;
        node.celestialBody = celestial;
        return node;
    }

    /// <summary>
    /// The body's scaled-space object: a MeshFilter on it, so a mod's GetComponent&lt;MeshFilter&gt;() finds one (its shared mesh is null), and a
    /// MeshRenderer whose material carries the stock shader's name. Plan 1893: Kopernicus's <c>ScaledVersionLoader</c> makes its material loader from
    /// the renderer's material (<c>MaterialLoader.Create(shaderName, material)</c>); with no renderer the name was empty and the Sun's load threw
    /// "Could not determine which shader to load". The Sun's name is the one its emissive loader names (<c>Emissive Multi Ramp Sunspots</c>); the
    /// other bodies get the stock planet's scaled shader (<c>Terrain/Scaled Planet (RimAerial)</c>) [H: the names the install's loaders use, not read off the prefab].
    /// </summary>
    private static GameObject ScaledVersionOf(string name)
    {
        var scaled = new GameObject(name);
        scaled.layer = CameraRaster.ScaledSpaceLayer; // Plan 2237: its own layer, which no world camera draws
        scaled.AddComponent<MeshFilter>().sharedMesh = UnitGeosphere();
        var shader = name == "Sun" ? "Emissive Multi Ramp Sunspots" : "Terrain/Scaled Planet (RimAerial)";
        scaled.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find(shader)) { name = name };
        if (name == "Jool")
        {
            // Plan 1916: Kopernicus's gas-giant material control reads GetComponents<MonoBehaviour>() of the Jool template's scaled object and takes its
            // entries 2 and 3 (named as the object) to destroy when a body built from Jool strips the shader. With fewer than four behaviours the read
            // threw, and each of the three gas giants built from Jool (Neidon, Sarnus, Urlum) logged "Error stripping shaders!". Four inert faders
            // stand in for them (a fader draws nothing without a colour map) [H: the stock object's behaviours are not read off the install].
            for (var i = 0; i < 4; i++)
                scaled.AddComponent<ScaledSpaceFader>();
        }
        return scaled;
    }

    /// <summary>
    /// Plan 1899: a planet's surface object with its surface material. Kopernicus's PQSLoader takes the surface material's shader name
    /// (<c>GetInitialSurfaceMaterialLoader</c>, from <c>PQS.surfaceMaterial</c>); with none the name was empty and Moho's load threw
    /// "Could not determine which shader". The material type is found by shader name (<c>PQSMainExtras.UsesSameShader</c> and the other wrappers),
    /// so the name must be one of them: <c>Terrain/PQS/PQS Main - Extras</c> [H: a planet surface's stock shader, not read off the install].
    /// </summary>
    private static PQS PqsVersionOf(string name)
    {
        var pqs = new GameObject(name + " PQS").AddComponent<PQS>();
        pqs.surfaceMaterial = new Material(Shader.Find("Terrain/PQS/PQS Main - Extras")) { name = name + " surface" };
        // Plan 1904: the stock terrain carries its body-transform mod in PQS.mods. Kopernicus's GetMods returns PQS.mods whenever it is not null (the
        // stand-in's is an empty array, so the children are never searched), and PQSLoader's constructor takes its _transform from GetMod: none here,
        // and the setter of fadeStart (the first body whose config sets it, Squad/Eeloo) then reads planetFade of a null. The mod is listed in the array.
        var transformMod = new GameObject("CelestialBodyTransform").AddComponent<PQSMod_CelestialBodyTransform>();
        transformMod.transform.parent = pqs.transform;
        transformMod.sphere = pqs;
        pqs.PQSModCBTransform = transformMod;
        pqs.mods = new PQSMod[] { transformMod };
        // Plan 1899: the home body's surface holds its launch site object "KSC" (PQSLoader's home-world branch takes FindBody("Kerbin").pqsVersion
        // .gameObject.GetChild("KSC") and reads its transform; with no such child that was the NullReferenceException in the constructor).
        if (name == "Kerbin")
            new GameObject("KSC").transform.parent = pqs.transform;
        return pqs;
    }

    /// <summary>
    /// Plan 1899: a unit-radius geosphere (radius 1, the scaled-space base mesh), a new one each call. Kopernicus's <c>Templates</c> static constructor takes
    /// the "Jool" node's scaled mesh as its reference geosphere (<c>ReferenceGeosphere = FindBody("Jool").scaledVersion.GetComponent&lt;MeshFilter&gt;().sharedMesh</c>,
    /// read from the IL, plan 1899); <c>Utility.ComputeScaledSpaceMesh</c> then duplicates it for every body, so a null mesh there was the NRE in
    /// <c>CopyMesh</c>. The vertices and texture coordinates are the stand-in's own sphere (<see cref="PrimitiveMeshes"/>), scaled from diameter 1 to radius 1 [H].
    /// </summary>
    public static Mesh UnitGeosphere()
    {
        var mesh = PrimitiveMeshes.Build(PrimitiveType.Sphere);
        var verts = mesh.vertices;
        for (var i = 0; i < verts.Length; i++)
            verts[i] = verts[i] * 2f;
        mesh.vertices = verts;
        return mesh;
    }

    /// <summary>
    /// Plan 1845: the body list in the order the tree is built: the catalogue's bodies with the root (no parent) first, then each body after its parent.
    /// Bodies whose parent the catalogue does not name keep their catalogue order after the root.
    /// </summary>
    public static IReadOnlyList<(string Name, string? Parent)> OrderForTree(IEnumerable<(string Name, string? Parent)> catalogue)
    {
        var all = catalogue.ToList();
        var known = new HashSet<string>(all.Select(b => b.Name), StringComparer.Ordinal);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(string Name, string? Parent)>();
        while (result.Count < all.Count)
        {
            var before = result.Count;
            foreach (var b in all)
            {
                if (placed.Contains(b.Name))
                    continue;
                // A parent the catalogue does not name is treated as no parent (under the root, below).
                if (b.Parent is null || !known.Contains(b.Parent) || placed.Contains(b.Parent))
                {
                    result.Add((b.Name, b.Parent is not null && known.Contains(b.Parent) ? b.Parent : null));
                    placed.Add(b.Name);
                }
            }
            if (result.Count == before)
                break; // a cycle: the rest are added as they are, below the root
        }
        foreach (var b in all)
            if (!placed.Contains(b.Name))
                result.Add((b.Name, null));
        return result;
    }
}
