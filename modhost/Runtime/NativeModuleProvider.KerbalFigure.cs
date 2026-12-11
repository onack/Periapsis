// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Periapsis.Data.Bundles;
using Periapsis.Data.Model;
using Periapsis.Data.Scene;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2190: the stand-in kerbal part carries the person's figure, so a mod's camera that looks at the part draws the kerbal. KIS takes the portrait in its
/// inventory window (and a container's picture) from a camera that renders the part's model into a texture (<see cref="UnityEngine.CameraRaster"/> draws the
/// mesh renderers on the camera's layers). The stand-in had bones and no mesh, so the portrait was empty or showed whatever else the camera saw.
/// The figure is the walking prefab of the install's player file (<see cref="CrewFigureReader"/>, the one the head draws): its drawn nodes, hidden by the
/// head's own rule (<see cref="CrewFigureVisibility"/>), each as a static mesh at its rest pose and its skin texture (<c>_MainTex</c>) decoded to RGBA.
/// The read and the texture decode run on a worker (a 2048 x 2048 block-compressed skin is seconds of software decoding); the part gets its objects on a later
/// step, when the worker has finished. Skinned meshes are drawn in their bind pose (the rasteriser draws mesh renderers only); the bones the head sends stay on the
/// stand-in's own bones, so the portrait is the rest figure. [H: the figure is drawn in the part's model axes as the other stand-ins' models are.]
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>The install's data folder (<c>KSP_x64_Data</c>) the figure and its textures are read from; set by the provider of this run.</summary>
    internal static string? KerbalFigureDataDirectory;

    /// <summary>The name of the figure's object under the stand-in part's transform.</summary>
    internal const string KerbalFigureObjectName = "figure";

    private static readonly object FigureGate = new();
    private static readonly Dictionary<string, Task<KerbalFigureAssets?>> FigureReads = new(StringComparer.Ordinal);

    /// <summary>A texture's pixels, rows bottom first (the stand-in texture's order).</summary>
    internal sealed record FigureTexture(int Width, int Height, byte[] RgbaBottomFirst);

    /// <summary>One figure read from the install: the prefab, its decoded skin textures by texture key, and the Unity textures built from them (main thread only).</summary>
    internal sealed class KerbalFigureAssets
    {
        public KerbalFigureAssets(CrewFigureModel model, IReadOnlyDictionary<int, FigureTexture> textures)
        {
            Model = model;
            Textures = textures;
        }

        public CrewFigureModel Model { get; }
        public IReadOnlyDictionary<int, FigureTexture> Textures { get; }
        public Dictionary<int, Texture2D> Built { get; } = new();
    }

    /// <summary>
    /// Gives the stand-in part its figure once the read has finished (a worker starts it at the first call for this data folder and sex). Idempotent: a part that
    /// has its figure is left alone, and a figure the install does not have is never built. Main thread.
    /// </summary>
    internal static void EnsureKerbalFigure(Part part, bool female)
    {
        if (KerbalFigureDataDirectory is not { Length: > 0 } dataDirectory || part.transform.Find(KerbalFigureObjectName) != null)
            return;
        var key = dataDirectory + (female ? "|female" : "|male");
        Task<KerbalFigureAssets?> read;
        lock (FigureGate)
        {
            if (!FigureReads.TryGetValue(key, out read!))
                FigureReads[key] = read = Task.Run(() => ReadFigure(dataDirectory, female));
        }
        if (!read.IsCompleted || read.Result is not { } assets)
            return;
        var figure = new GameObject(KerbalFigureObjectName);
        figure.transform.SetParent(part.transform, false);
        var model = assets.Model.Model.RootNode;
        var helmetPieces = new List<GameObject>();
        if (model is not null)
            BuildFigureNode(assets, model, "", figure.transform, shown: true, helmetPieces);
        FigureHelmetPieces.AddOrUpdate(figure, helmetPieces);
        CentreHeadOnPortrait(figure, helmetPieces);
        FigureFrameDiagnostic(part, figure);
    }

    /// <summary>The height of the centre line of KIS's portrait camera above the stand-in part (its local (0, 0.35, 0.7), the pose plan 2236 read from KIS's IL).</summary>
    internal const float PortraitCentreHeight = 0.35f;

    /// <summary>
    /// Plan 2239: KIS frames the person's portrait for a head on the camera's centre line (local (0, 0.35, 0.7), looking back along -Z, orthographic half height
    /// 0.35, so the picture spans 0 to 0.7 m high). The walking figure's origin is at its hips (its feet are about 0.26 m below it), so its head sat in the top of
    /// the frame and the face was cut. The figure moves so the centre of its head pieces (the helmet and the visor, in the figure's own frame) is on that line:
    /// height <see cref="PortraitCentreHeight"/>, and x and z 0 (the head's centre about 0.7 m in front of the camera, between its near and far planes).
    /// The stand-in's other pictures and bones are not moved: the figure is a child of the part, and only its own offset changes.
    /// </summary>
    private static void CentreHeadOnPortrait(GameObject figure, List<GameObject> helmetPieces)
    {
        var lo = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var hi = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        foreach (var piece in helmetPieces)
        {
            if (piece.GetComponent<MeshFilter>()?.sharedMesh?.vertices is not { Length: > 0 } verts)
                continue;
            foreach (var v in verts)
            {
                var q = v;
                for (var cur = piece.transform; cur != null && cur != figure.transform; cur = cur.parent)
                    q = cur.localPosition + cur.localRotation * Vector3.Scale(cur.localScale, q);
                lo = Vector3.Min(lo, q);
                hi = Vector3.Max(hi, q);
            }
        }
        if (lo.x > hi.x)
            return; // no head piece in the figure (a model without one is left where the file puts it)
        var centre = (lo + hi) * 0.5f;
        figure.transform.localPosition = new Vector3(-centre.x, PortraitCentreHeight - centre.y, -centre.z);
    }

    /// <summary>
    /// Plan 2239: with <c>PERIAPSIS_CAMERA_DIAG=1</c>, one line per built figure: where each drawn node sits in the stand-in part's frame (the camera's frame
    /// too: a KIS portrait camera is a child of the part), so the portrait's view can be checked against the figure. Each origin is walked up its own local
    /// transforms (position, rotation, scale), not read through the world transform.
    /// </summary>
    private static void FigureFrameDiagnostic(Part part, GameObject figure)
    {
        var sink = Periapsis.ModHost.Native.Engine.EngineRuntime.Current?.LogSink;
        if (!CameraRaster.Diagnostics || sink is null)
            return;
        var root = part.transform;
        var nodes = new List<string>();
        var bounds = new List<string>();
        void Visit(Transform t)
        {
            if (t.GetComponent<MeshRenderer>() != null)
            {
                var p = PartFrame(t, root);
                nodes.Add($"{t.name} ({p.x:0.000},{p.y:0.000},{p.z:0.000})");
                if (t.name is "helmet" or "visor" or "headMesh02" or "body01" && t.GetComponent<MeshFilter>()?.sharedMesh is { } mesh && mesh.vertices is { Length: > 0 } verts)
                {
                    var lo = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                    var hi = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                    foreach (var v in verts)
                    {
                        var q = v;
                        for (var cur = t; cur != null && cur != root; cur = cur.parent)
                            q = cur.localPosition + cur.localRotation * Vector3.Scale(cur.localScale, q);
                        lo = Vector3.Min(lo, q);
                        hi = Vector3.Max(hi, q);
                    }
                    bounds.Add($"{t.name} x {lo.x:0.000}..{hi.x:0.000} y {lo.y:0.000}..{hi.y:0.000} z {lo.z:0.000}..{hi.z:0.000}");
                }
            }
            for (var i = 0; i < t.childCount; i++)
                Visit(t.GetChild(i));
        }
        Visit(figure.transform);
        var bones = new List<string>();
        foreach (var (name, _) in KerbalBones)
            if (root.Find(name) is { } bone)
            {
                var b = PartFrame(bone, root);
                bones.Add($"{name} ({b.x:0.000},{b.y:0.000},{b.z:0.000})");
            }
        var rootEuler = root.localEulerAngles;
        var rootScale = root.localScale;
        sink(Periapsis.ModHost.Native.Engine.LogKind.Info,
            $"[camera-diag] figure of part '{part.name}' euler ({rootEuler.x:0.#},{rootEuler.y:0.#},{rootEuler.z:0.#}) scale ({rootScale.x:0.###},{rootScale.y:0.###},{rootScale.z:0.###}); "
            + $"bones [{string.Join(", ", bones)}]; drawn nodes, origins in the part's frame [{string.Join(", ", nodes)}]; vertex bounds in the part's frame [{string.Join("; ", bounds)}]");
        // The part's own children (the stock model and the bones), with their local transforms: where the stock helmet ("octoBody") sits and turns.
        var children = new List<string>();
        for (var i = 0; i < root.childCount && children.Count < 40; i++)
        {
            var c = root.GetChild(i);
            if (c == figure.transform)
                continue;
            var lp = c.localPosition;
            var le = c.localEulerAngles;
            var ls = c.localScale;
            children.Add($"{c.name} ({lp.x:0.000},{lp.y:0.000},{lp.z:0.000}) euler ({le.x:0.#},{le.y:0.#},{le.z:0.#}) scale ({ls.x:0.###},{ls.y:0.###},{ls.z:0.###}) x{c.childCount}");
        }
        sink(Periapsis.ModHost.Native.Engine.LogKind.Info, $"[camera-diag] part '{part.name}' children [{string.Join(", ", children)}]");
    }

    /// <summary>A transform's origin in <paramref name="part"/>'s frame, by walking its local transforms up the chain.</summary>
    private static Vector3 PartFrame(Transform t, Transform part)
    {
        var p = Vector3.zero;
        for (var cur = t; cur != null && cur != part; cur = cur.parent)
            p = cur.localPosition + cur.localRotation * Vector3.Scale(cur.localScale, p);
        return p;
    }

    /// <summary>
    /// Plan 2195: the figure's helmet and visor follow the person's helmet, as the stand-in's own helmet object does (<c>KerbalEVA.PeriapsisSetHelmet</c>): the
    /// head hides them with its helmet state (<see cref="CrewFigureVisibility.IsHelmetPiece"/>), so the portrait shows the same kerbal. Main thread; a part with no
    /// figure yet is left alone (the figure is built with the helmet state the next call gives it).
    /// </summary>
    internal static void ApplyKerbalFigureHelmet(Part part, bool helmetOn)
    {
        if (part.transform.Find(KerbalFigureObjectName) is not { } figure || !FigureHelmetPieces.TryGetValue(figure.gameObject, out var pieces))
            return;
        foreach (var piece in pieces)
            if (piece.activeSelf != helmetOn)
                piece.SetActive(helmetOn);
    }

    /// <summary>The helmet and visor objects of each built figure, by the figure's object (the state is read back, never searched for every step).</summary>
    private static readonly ConditionalWeakTable<GameObject, List<GameObject>> FigureHelmetPieces = new();

    /// <summary>Reads the figure prefab and decodes its skin textures; null when the install's player file has no such prefab. Runs on a worker.</summary>
    private static KerbalFigureAssets? ReadFigure(string dataDirectory, bool female)
    {
        try
        {
            var model = CrewFigureReader.Read(dataDirectory, CrewFigureReader.PrefabNameFor(female));
            if (model is null)
                return null;
            var textures = new Dictionary<int, FigureTexture>();
            foreach (var entries in model.Model.MaterialsByGoName.Values)
                foreach (var entry in entries)
                    foreach (var (key, reference) in MainTextureReferences(model, entry))
                        if (!textures.ContainsKey(key) && DecodeFigureTexture(reference, dataDirectory) is { } image)
                            textures[key] = image;
            return new KerbalFigureAssets(model, textures);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The main texture references of a material entry (<c>_MainTex</c>), by texture key.</summary>
    private static IEnumerable<(int Key, FacilityModelExtractor.TextureReference Reference)> MainTextureReferences(CrewFigureModel model, SceneMaterialEntry entry)
    {
        foreach (var p in entry.Material.Properties)
        {
            if (p.Kind != MaterialPropertyKind.Texture || p.Name != "_MainTex" || p.TextureIndex is not { } index || index < 0 || index >= entry.TexturePPtrs.Count)
                continue;
            var (fileId, pathId) = entry.TexturePPtrs[index];
            if (fileId == 0 && pathId == 0)
                continue;
            var key = FacilityModelExtractor.TextureRefKey.For(fileId, pathId);
            if (model.Model.TextureReferences.TryGetValue(key, out var reference))
                yield return (key, reference);
        }
    }

    /// <summary>A texture decoded to RGBA (the base level, rows bottom first); null for a format the decoders do not read.</summary>
    private static FigureTexture? DecodeFigureTexture(FacilityModelExtractor.TextureReference reference, string dataDirectory)
    {
        try
        {
            var decoded = FacilityTextureDecoder.Decode(reference, dataDirectory, expandCrunched: true);
            if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
                return null;
            var w = decoded.Width;
            var h = decoded.Height;
            var rgba = decoded.Format == DecodedFormat.RGBA32 ? decoded.PixelData : BundleTextures.Pixels(decoded.PixelData, w, h, decoded.SourceFormat);
            if (rgba is null || rgba.Length < w * h * 4)
                return null;
            // The rows as stored are top down; the stand-in texture's rows are bottom first (as DdsTextureFile flips them).
            var stride = w * 4;
            var flipped = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
                Buffer.BlockCopy(rgba, y * stride, flipped, (h - 1 - y) * stride, stride);
            return new FigureTexture(w, h, flipped);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// One node of the figure under <paramref name="parent"/>: its name and local pose as the file has them, a mesh renderer when the node is drawn (the head's rule:
    /// <see cref="CrewFigureVisibility.IsHidden"/> and the active flags of the nodes above), then its children.
    /// </summary>
    private static void BuildFigureNode(KerbalFigureAssets assets, ObjectNode node, string path, Transform parent, bool shown, List<GameObject> helmetPieces)
    {
        var go = new GameObject(node.Name);
        go.transform.SetParent(parent, false);
        if (node.Position is { Length: >= 3 } p)
            go.transform.localPosition = new Vector3(p[0], p[1], p[2]);
        if (node.Rotation is { Length: >= 4 } r)
            go.transform.localRotation = new Quaternion(r[0], r[1], r[2], r[3]);
        if (node.Scale is { Length: >= 3 } s)
            go.transform.localScale = new Vector3(s[0], s[1], s[2]);
        var drawn = shown ? node.Meshes.Where(m => !m.IsCollision && m.VertexCount > 0 && m.Submeshes.Count > 0).ToList() : new List<MeshData>();
        if (drawn.Count > 0)
        {
            go.AddComponent<MeshFilter>().sharedMesh = NativePartHost.MeshOf(drawn, node.Name);
            var renderer = go.AddComponent<MeshRenderer>();
            // Plan 2287: the visor's install material is the Standard shader in its Transparent mode; its queue makes the picture blend it, so the face shows through.
            renderer.sharedMaterial = new Material(Shader.Find("KSP/Bumped"))
            {
                name = node.Name,
                mainTexture = FigureTextureOf(assets, node.Name),
                renderQueue = IsTransparentFigureNode(assets, node.Name) ? CameraRaster.TransparentQueue : 2000,
            };
            if (CrewFigureVisibility.IsHelmetPiece(path))
                helmetPieces.Add(go);
        }
        foreach (var child in node.Children)
        {
            var childPath = path.Length == 0 ? child.Name : path + "/" + child.Name;
            BuildFigureNode(assets, child, childPath, go.transform, shown && child.IsActive && !CrewFigureVisibility.IsHidden(childPath), helmetPieces);
        }
    }

    /// <summary>
    /// Plan 2287: whether the node's install material is the Standard shader in a transparent mode (<c>_Mode</c> 2 fade or 3 transparent; the visor is 3, with
    /// <c>_SrcBlend</c> one and <c>_DstBlend</c> one minus source alpha, <c>_ZWrite</c> 0, and its colour alpha 1: the alpha is the main texture's).
    /// </summary>
    private static bool IsTransparentFigureNode(KerbalFigureAssets assets, string nodeName)
    {
        if (!assets.Model.Model.MaterialsByGoName.TryGetValue(nodeName, out var entries))
            return false;
        foreach (var entry in entries)
        {
            if (!(entry.Material.ShaderName ?? "").StartsWith("Standard", StringComparison.Ordinal))
                continue;
            foreach (var p in entry.Material.Properties)
                if (p.Kind == MaterialPropertyKind.Scalar && p.Name == "_Mode" && p.Floats is { Length: >= 1 } mode && mode[0] >= 2f)
                    return true;
        }
        return false;
    }

    /// <summary>The skin texture of the node's material entries (<c>_MainTex</c>), built once per texture; null when the entry has none that was decoded.</summary>
    private static Texture2D? FigureTextureOf(KerbalFigureAssets assets, string nodeName)
    {
        if (!assets.Model.Model.MaterialsByGoName.TryGetValue(nodeName, out var entries))
            return null;
        foreach (var entry in entries)
            foreach (var (key, _) in MainTextureReferences(assets.Model, entry))
            {
                if (assets.Built.TryGetValue(key, out var built))
                    return built;
                if (assets.Textures.TryGetValue(key, out var image))
                {
                    var tex = new Texture2D(2, 2) { name = nodeName + "/_MainTex" };
                    tex.PeriapsisLoadRgba(image.Width, image.Height, image.RgbaBottomFirst, TextureFormat.RGBA32);
                    assets.Built[key] = tex;
                    return tex;
                }
            }
        return null;
    }
}
