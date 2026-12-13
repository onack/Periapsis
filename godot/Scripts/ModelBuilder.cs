// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;

namespace Periapsis.GodotHead;

/// <summary>
/// Turns an extracted <c>.mu</c> model into a Godot node tree. Mirrors the Unity <c>PartLoader</c> composition: a clone root
/// carries the model's root rotation and <c>RootScale × ModelScale</c>, the root object's meshes hang from it, and every
/// child object keeps its own local TRS. All of it goes through <see cref="GodotFrames"/> (see the frame chain in
/// <see cref="VesselNodes"/>). One surface per submesh, with the material its material-table index names.
/// </summary>
public sealed class ModelBuilder
{
    private readonly TextureCache _textures;
    private IReadOnlyDictionary<string, string>? _textureMap;

    /// <summary>
    /// Plan 403: leave out the meshes whose material is a depth mask (a surface the original draws only to hide what lies behind it: an interior's shell mask, the original's way of
    /// carving the outside away). An interior built here is seen through its windows into the one world, where a mask would hide the very view it is there to keep.
    /// </summary>
    public bool SkipDepthMask { get; set; }

    /// <summary>
    /// Plan 1454: give a material its <c>_BumpMap</c> as the surface's normal map. Off for parts (the head's choice, docs/27: polish); on for a crewed part's room, where the
    /// light is close and the panels' relief is what the eye reads. The number of materials that got one is <see cref="NormalMapsApplied"/>.
    /// </summary>
    public bool UseNormalMaps { get; set; }

    /// <summary>Materials given a normal map since this builder was made (the interior check reads it).</summary>
    public int NormalMapsApplied { get; private set; }

    public ModelBuilder(TextureCache textures) => _textures = textures;

    /// <summary>The texture cache this builder loads from (plan 380: a variant swaps in a texture of its own, from the same cache).</summary>
    public TextureCache Textures => _textures;

    /// <summary>Builds the clone root for one part model. Not yet in a scene tree.</summary>
    /// <param name="model">The extracted model.</param>
    /// <param name="modelDirectory">Directory holding the model's textures.</param>
    /// <param name="modelScale">The part definition's model scale (Unity <c>partDef.ModelScale</c>).</param>
    /// <param name="rootObject">The object tree to build instead of <c>model.RootObject</c> (the part's tree after <see cref="WheelColliderPose.Neutralise"/>).</param>
    /// <param name="buildInactive">Build the objects the file marks inactive too, hidden (plan 265: a part variant can show one).</param>
    /// <param name="textureMap">The part's <c>MODEL</c> texture replacements (<see cref="PartTextureMap.Read"/>, plan 353), or null.</param>
    public Node3D Build(ModelExtract model, string modelDirectory, double modelScale, ObjectNode? rootObject = null, bool buildInactive = false, IReadOnlyDictionary<string, string>? textureMap = null, Vector3? blockScale = null, Vector3? blockPosition = null, Quaternion? blockRotation = null)
    {
        _textureMap = textureMap;
        var materials = new Dictionary<int, StandardMaterial3D>();
        var clone = new Node3D { Name = "clone" };
        clone.SetMeta(ModelNodeNameMeta, (rootObject ?? model.RootObject)?.Name ?? "clone");

        var scale = model.RootScale is { Length: >= 3 } rs ? new Vector3(rs[0], rs[1], rs[2]) : Vector3.One;
        scale *= modelScale;
        if (blockScale is { } bs)
            scale *= bs; // plan 526: the MODEL block's own scale line
        var rotation = model.RootRotation is { Length: >= 4 } rr
            ? new Quaternion(rr[0], rr[1], rr[2], rr[3])
            : Quaternion.Identity;
        if (blockRotation is { } br)
            rotation = br * rotation; // plan 990: a later MODEL block's own rotation line
        clone.Transform = GodotFrames.ModelNodeTransform(blockPosition ?? Vector3.Zero, rotation, scale); // plan 840: the MODEL block's position line

        var skins = new List<SkinNodes.Pending>();
        if ((rootObject ?? model.RootObject) is { } root)
        {
            AddMeshes(clone, root.Name, root.Meshes, root.MaterialIndices, model, modelDirectory, materials, skins, root.HasMeshCollider);
            AddLight(clone, root);
            foreach (var child in root.Children)
                AddNode(clone, child, model, modelDirectory, materials, buildInactive, skins);
        }
        else
        {
            AddMeshes(clone, null, model.Meshes, null, model, modelDirectory, materials, skins);
        }
        // Plan 335: the skinned meshes are drawn by their bones (SkinNodes), once the whole tree exists.
        SkinNodes.Attach(clone, skins);
        return clone;
    }

    /// <summary>
    /// Plan 990: builds every <c>MODEL</c> block of the part after the first (<see cref="PartModelBlocks.Extras"/>) and puts each under <paramref name="built"/>, at the place the block's own
    /// transform gives it in the part (the first block's transform is taken out, so a root scale or rotation is not applied twice). Their objects are found by name like the first block's
    /// (the engine plates' shrouds). Returns how many blocks were added; a block that fails to read is skipped and reported through <paramref name="onError"/>.
    /// </summary>
    public int AddExtraBlocks(Node3D built, PartDefinition definition, string gameDataPath, bool buildInactive, IReadOnlyDictionary<string, string>? textureMap, Action<string>? onError = null)
    {
        var added = 0;
        foreach (var block in PartModelBlocks.Extras(definition, gameDataPath))
        {
            try
            {
                var extract = MuMeshExtractor.ExtractFile(block.Path).WithoutRootRotation(); // plan 1588
                var root = extract.RootObject is { } tree ? WheelColliderPose.Neutralise(tree, definition) : null;
                var euler = block.RotationDegrees;
                var rotation = Quaternion.Identity;
                if (euler.X != 0 || euler.Y != 0 || euler.Z != 0)
                    rotation = UnityEuler(euler.X, euler.Y, euler.Z);
                var scale = new Vector3((float)block.Scale.X, (float)block.Scale.Y, (float)block.Scale.Z);
                var extra = Build(extract, System.IO.Path.GetDirectoryName(block.Path)!, definition.ModelScale, root, buildInactive, textureMap,
                    scale == Vector3.One ? null : scale,
                    block.Position == (0, 0, 0) ? null : new Vector3((float)block.Position.X, (float)block.Position.Y, (float)block.Position.Z),
                    rotation == Quaternion.Identity ? null : rotation);
                extra.Name = "clone_" + System.IO.Path.GetFileNameWithoutExtension(block.Path);
                extra.Transform = built.Transform.AffineInverse() * extra.Transform; // world = built * local: the block lands where its own transform puts it
                built.AddChild(extra);
                GodotClipTree.Forget(built); // Plan 2329: the extra block's objects are model objects under a built model (a name index built before them would miss them)
                added++;
            }
            catch (Exception ex)
            {
                onError?.Invoke($"model block '{block.Reference}' failed to read ({ex.GetType().Name}: {ex.Message})");
            }
        }
        return added;
    }

    /// <summary>Unity's Euler order: the object turns about Z, then X, then Y (angles in degrees), the quaternion being Y * X * Z.</summary>
    public static Quaternion UnityEuler(double xDeg, double yDeg, double zDeg)
    {
        var qx = new Quaternion(Vector3.Right, (float)(xDeg * Math.PI / 180.0));
        var qy = new Quaternion(Vector3.Up, (float)(yDeg * Math.PI / 180.0));
        var qz = new Quaternion(Vector3.Back, (float)(zDeg * Math.PI / 180.0));
        return qy * qx * qz;
    }

    private void AddNode(Node3D parent, ObjectNode node, ModelExtract model, string dir,
        Dictionary<int, StandardMaterial3D> materials, bool buildInactive, List<SkinNodes.Pending> skins)
    {
        if (!node.IsActive && !buildInactive)
            return;

        var n = new Node3D { Name = string.IsNullOrEmpty(node.Name) ? "object" : node.Name, Visible = node.IsActive };
        n.SetMeta(ModelNodeNameMeta, node.Name ?? "");
        n.Transform = GodotFrames.ModelNodeTransform(
            new Vector3(node.Position[0], node.Position[1], node.Position[2]),
            new Quaternion(node.Rotation[0], node.Rotation[1], node.Rotation[2], node.Rotation[3]),
            new Vector3(node.Scale[0], node.Scale[1], node.Scale[2]));
        parent.AddChild(n);

        AddMeshes(n, node.Name, node.Meshes, node.MaterialIndices, model, dir, materials, skins, node.HasMeshCollider);
        AddLight(n, node);
        foreach (var child in node.Children)
            AddNode(n, child, model, dir, materials, buildInactive, skins);
    }

    /// <summary>
    /// The light a model object carries (plan 265), built switched off like the Unity head's part loader builds its lights: a part's
    /// light presenter turns on the ones of a <c>ModuleLight</c> part. Spot (0) and point (2) lights only. The Unity light shines
    /// along the object's +Z, Godot's along its −Z, so the light node looks along model +Z, which the import map sends to Godot +Y.
    /// </summary>
    private static void AddLight(Node3D parent, ObjectNode node)
    {
        if (node.Light is not { } data || data.Type is not (0 or 2))
            return;
        Light3D light = data.Type == 0
            ? new SpotLight3D { SpotRange = data.Range, SpotAngle = Mathf.Clamp(data.SpotAngle * 0.5f, 1f, 89f) }
            : new OmniLight3D { OmniRange = data.Range };
        light.Name = PartLightNodes.LightNodeName;
        light.LightColor = new Color(data.ColorR, data.ColorG, data.ColorB);
        light.LightEnergy = data.Intensity;
        light.ShadowEnabled = false;
        light.Visible = false;
        light.Basis = Basis.LookingAt(GodotFrames.ModelTranslationDelta(new Vector3(0, 0, 1)), new Vector3(0, 0, 1));
        parent.AddChild(light);
    }

    /// <summary>The metadata key holding an object's name as the model file gave it (Godot renames siblings that share a name).</summary>
    public const string ModelNodeNameMeta = "mu_name";

    /// <summary>Plan 593: true keeps each collision mesh of the model as a hidden <see cref="ColliderMeta"/> node (the vessel editor's part models); flight leaves them out.</summary>
    public bool BuildColliders { get; set; }

    /// <summary>Metadata key of the hidden collision-mesh nodes (plan 593).</summary>
    public const string ColliderMeta = "mu_collider";

    private const string ColliderNodeName = "collider";

    private static readonly Material ColliderMaterial = new StandardMaterial3D();

    private void AddMeshes(Node3D parent, string? objectName, IReadOnlyList<MeshData> meshes, IReadOnlyList<int>? materialIndices,
        ModelExtract model, string dir, Dictionary<int, StandardMaterial3D> materials, List<SkinNodes.Pending> skins, bool hasMeshCollider = false)
    {
        var submeshCursor = 0;
        foreach (var md in meshes)
        {
            if (!PartMaterialRules.IsRendered(objectName, materialIndices, meshes, md))
            {
                // Plan 593: a collision mesh (tag 25, or the mesh of an object that carries a mesh collider and no renderer) is kept as a hidden node the editor's surface mount casts against.
                if (BuildColliders && md.VertexCount > 0 && md.Submeshes.Count > 0 && (md.IsCollision || hasMeshCollider))
                {
                    var collider = new ArrayMesh();
                    AppendSurfaces(collider, md, _ => ColliderMaterial);
                    var holder = new MeshInstance3D { Name = ColliderNodeName, Mesh = collider, Visible = false };
                    holder.SetMeta(ColliderMeta, true);
                    parent.AddChild(holder);
                }
                // Plan 1472: the renderer's material list covers the object's mesh filter, not its collision mesh, so a collision mesh ahead of the drawn one does not use up entries
                // (the B9 HL cockpit's `Merged Exterior` took the flag's white material for its hull; 63 objects of the modded test copy, 10 of them in the stock install, took another material).
                if (!md.IsCollision)
                    submeshCursor += md.Submeshes.Count;
                continue;
            }
            var mesh = BuildMesh(md, materialIndices, ref submeshCursor, model, dir, materials);
            if (mesh is null)
                continue;
            var instance = new MeshInstance3D { Name = string.IsNullOrEmpty(md.Name) ? "mesh" : md.Name, Mesh = mesh };
            parent.AddChild(instance);
            if (md.Skin is not null)
                skins.Add(new SkinNodes.Pending { Instance = instance, Data = md, Carrier = parent });
        }
    }

    private static readonly bool SpecularEnabled =
        !string.Equals(System.Environment.GetEnvironmentVariable("PERIAPSIS_PART_SPECULAR"), "off", StringComparison.OrdinalIgnoreCase);

    private StandardMaterial3D MaterialFor(int index, ModelExtract model, string dir, Dictionary<int, StandardMaterial3D> cache)
    {
        if (cache.TryGetValue(index, out var existing))
            return existing;

        var material = new StandardMaterial3D { Roughness = 0.8f, CullMode = BaseMaterial3D.CullModeEnum.Back };
        ImageTexture? texture = null;
        PartSurface? surface = null;
        if (index >= 0 && index < model.Materials.Count)
        {
            var data = model.Materials[index];
            material.ResourceName = data.Name ?? "";
            surface = PartMaterialRules.Describe(data);
            var reference = model.MainTextureRef(data);
            if (reference is not null)
                texture = _textures.Get(dir, reference, _textureMap);
            if (UseNormalMaps && TextureRefOf(model, data, "_BumpMap") is { } bumpRef
                && PartAssetResolver.ResolveTexture(dir, bumpRef, _textureMap) is { Success: true, ResolvedPath: { } bumpPath }
                && _textures.LoadNormal(bumpPath) is { } normalTexture)
            {
                material.NormalEnabled = true;
                material.NormalTexture = normalTexture;
                NormalMapsApplied++;
            }
            if (surface.EmissiveColor is { } emissive &&TextureRefOf(model, data, PartMaterialRules.EmissiveTextureProperty) is { } emissiveRef
                && _textures.Get(dir, emissiveRef, _textureMap) is { } emissiveTexture)
            {
                material.EmissionEnabled = true;
                material.EmissionTexture = emissiveTexture;
                // Plan 284: Godot's default operator ADDS the colour to the texture, so the authored black colour (the at-rest state; the game drives it
                // from heat and throttle) still drew the whole mask as glow (orange cones, white engine bells). Multiply gives colour x mask, as the Unity head has.
                material.EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply;
                material.Emission = new Color(emissive[0], emissive[1], emissive[2]);
            }
        }

        if (texture is not null)
        {
            material.AlbedoTexture = texture;
            material.AlbedoColor = Colors.White;
        }
        else
        {
            material.AlbedoColor = new Color(0.62f, 0.62f, 0.64f);
        }

        if (surface is not null)
            ApplySurface(material, surface, texture is not null);

        cache[index] = material;
        return material;
    }

    /// <summary>The texture reference a material names for <paramref name="property"/>, or null.</summary>
    private static string? TextureRefOf(ModelExtract model, MaterialData data, string property)
    {
        foreach (var p in data.Properties)
        {
            if (p.Kind == MaterialPropertyKind.Texture && p.Name == property && p.TextureIndex is int i && i >= 0 && i < model.TextureRefs.Count)
                return model.TextureRefs[i];
        }
        return null;
    }

    /// <summary>
    /// Plan 280: the drawing mode of a material by the shared <see cref="PartMaterialRules"/>. Before, every surface was opaque and lit, so a light flare (an
    /// additive quad on a black background) was a black box. The additive tint is multiplied by the legacy particle shader's gain of two.
    /// </summary>
    private static void ApplySurface(StandardMaterial3D material, PartSurface surface, bool textured)
    {
        // Plan 400: a lit surface that names a specular colour and a shininess (old index 2, 4, 6, 7, 11 and the same named shaders) draws its highlight by them.
        // PERIAPSIS_PART_SPECULAR=off draws the flat 0.8 roughness of before (the before pictures).
        if (SpecularEnabled)
        {
            if (surface.Roughness is { } roughness) material.Roughness = roughness;
            if (surface.SpecularStrength is { } strength) material.MetallicSpecular = strength;
        }
        switch (surface.Mode)
        {
            case PartSurfaceMode.AlphaScissor:
                material.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                material.AlphaScissorThreshold = surface.Cutoff;
                break;
            case PartSurfaceMode.AlphaBlend:
                material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                material.AlbedoColor = new Color(surface.BaseColor[0], surface.BaseColor[1], surface.BaseColor[2], surface.BaseColor[3]);
                break;
            case PartSurfaceMode.Additive:
            {
                material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                material.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
                material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                material.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled;
                var g = PartMaterialRules.AdditiveGain;
                material.AlbedoColor = new Color(surface.Tint[0] * g, surface.Tint[1] * g, surface.Tint[2] * g, surface.Tint[3]);
                break;
            }
            case PartSurfaceMode.Unlit:
                material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                material.AlbedoColor = new Color(surface.Tint[0], surface.Tint[1], surface.Tint[2]);
                break;
            case PartSurfaceMode.DepthMask:
                material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                material.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Always;
                material.AlbedoColor = new Color(0f, 0f, 0f, 0f);
                break;
        }
    }


    /// <summary>The vertices of a mesh in Godot local model space (plan 335: shared with the skinned path).</summary>
    internal static Vector3[] ConvertPositions(MeshData md)
    {
        var positions = new Vector3[md.VertexCount];
        for (var i = 0; i < positions.Length; i++)
            positions[i] = GodotFrames.ModelPoint(new Vector3(md.Positions[i * 3], md.Positions[i * 3 + 1], md.Positions[i * 3 + 2]));
        return positions;
    }

    internal static Vector3[]? ConvertNormals(MeshData md)
    {
        var vertexCount = md.VertexCount;
        if (md.Normals is not { Length: >= 3 } n || n.Length < vertexCount * 3)
            return null;
        var normals = new Vector3[vertexCount];
        for (var i = 0; i < vertexCount; i++)
            normals[i] = GodotFrames.ModelNormal(new Vector3(n[i * 3], n[i * 3 + 1], n[i * 3 + 2]));
        return normals;
    }

    internal static float[]? ConvertTangents(MeshData md)
    {
        var vertexCount = md.VertexCount;
        if (md.Tangents is not { Length: >= 4 } t || t.Length < vertexCount * 4)
            return null;
        var tangents = new float[vertexCount * 4];
        Array.Copy(t, tangents, vertexCount * 4);
        for (var i = 0; i < vertexCount; i++)
            GodotFrames.ModelTangentInPlace(tangents, i * 4);
        return tangents;
    }

    internal static int[] ConvertIndices(int[] source)
    {
        var indices = new int[source.Length];
        for (var k = 0; k + 2 < source.Length; k += 3)
        {
            // The reflection keeps the visual winding (plan 271). See GodotFrames.MeshTriangle.
            var (a, b, c) = GodotFrames.MeshTriangle(source[k], source[k + 1], source[k + 2]);
            indices[k] = a;
            indices[k + 1] = b;
            indices[k + 2] = c;
        }
        return indices;
    }

    private ArrayMesh? BuildMesh(MeshData md, IReadOnlyList<int>? materialIndices, ref int submeshCursor,
        ModelExtract model, string dir, Dictionary<int, StandardMaterial3D> materials)
    {
        if (md.VertexCount == 0 || md.Submeshes.Count == 0)
            return null;

        if (SkipDepthMask)
        {
            var firstIndex = PartMaterialRules.SubmeshMaterial(materialIndices, md, submeshCursor, 0);
            if (firstIndex >= 0 && firstIndex < model.Materials.Count && model.Materials[firstIndex].Family == MaterialFamily.DepthMask)
            {
                submeshCursor += md.Submeshes.Count;
                return null;
            }
        }
        var mesh = new ArrayMesh();
        var first = submeshCursor;
        var bmLap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        AppendSurfaces(mesh, md, k =>
        {
            var materialIndex = PartMaterialRules.SubmeshMaterial(materialIndices, md, first, k);
            return MaterialFor(materialIndex, model, dir, materials);
        });
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("mb.surfaces-incl-material", ref bmLap);
        submeshCursor += md.Submeshes.Count;
        return mesh;
    }

    /// <summary>
    /// Adds one surface per submesh of <paramref name="md"/> to <paramref name="mesh"/>, converted from Unity-authored numbers
    /// (one reflection, winding kept; see <see cref="GodotFrames"/>). Shared with the facility builder (plan 262). Texture coordinates pass through unchanged: the
    /// images are given to Godot in the Unity head's row order instead (<see cref="TextureCache"/>, plan 278).
    /// </summary>
    /// <param name="mesh">The mesh to append to.</param>
    /// <param name="md">The decoded mesh.</param>
    /// <param name="materialForSubmesh">The material for the submesh with this ordinal within <paramref name="md"/>.</param>
    /// <param name="siteFromMesh">
    /// Plan 280: the mesh node's transform to the site's space (the Godot import space of the facility tree). When given, a submesh whose material is a
    /// <see cref="ShaderMaterial"/> (the ground splat) also carries the second texture coordinate and the site-plane coordinates the ground shader tiles by
    /// (<see cref="GroundSplatShader"/>).
    /// </param>
    internal static void AppendSurfaces(ArrayMesh mesh, MeshData md, Func<int, Material> materialForSubmesh, Transform3D? siteFromMesh = null)
    {
        var vertexCount = md.VertexCount;
        if (vertexCount == 0 || md.Submeshes.Count == 0)
            return;

        var positions = ConvertPositions(md);
        var normals = ConvertNormals(md);
        var tangents = ConvertTangents(md);

        Vector2[]? uvs = null;
        if (md.Uv0 is { Length: >= 2 } uv && uv.Length >= vertexCount * 2)
        {
            uvs = new Vector2[vertexCount];
            for (var i = 0; i < vertexCount; i++)
                uvs[i] = new Vector2(uv[i * 2], uv[i * 2 + 1]);
        }

        Vector2[]? uvs2 = null;
        // Plan 765: a ground mesh that carries a single texture set (the level-1 assembly building's ground plane and the crater's: 303 vertices, u 0.067..0.933 over the whole
        // hexagon, the range every other ground's second set has) has the mask in its first set, so that one is the mask's coordinate; read at (0, 0) the whole hexagon was grass.
        // Only when that set lies in 0..1: the tier-3 research buildings' meshes tile their first set far outside it.
        var maskUv = md.Uv1 is { Length: >= 2 } second && second.Length >= vertexCount * 2 ? second : (md.Uv0 is { } first && first.All(c => c >= -0.001f && c <= 1.001f) ? first : null);
        if (siteFromMesh is not null && maskUv is { Length: >= 2 } uv1 && uv1.Length >= vertexCount * 2)
        {
            uvs2 = new Vector2[vertexCount];
            for (var i = 0; i < vertexCount; i++)
                uvs2[i] = new Vector2(uv1[i * 2], uv1[i * 2 + 1]);
        }

        // The site plane is the Unity horizontal plane (x, z) of the site; the import space F sends Unity (x, y, z) to (-x, z, -y), so it reads (-X, Y) there.
        float[]? sitePlane = null;
        if (siteFromMesh is { } toSite)
        {
            sitePlane = new float[vertexCount * 2];
            for (var i = 0; i < vertexCount; i++)
            {
                var s = toSite * positions[i];
                sitePlane[i * 2] = (float)-s.X;
                sitePlane[i * 2 + 1] = (float)s.Y;
            }
        }

        var ordinal = 0;
        foreach (var submesh in md.Submeshes)
        {
            var material = materialForSubmesh(ordinal);
            var source = submesh.Indices;
            var indices = ConvertIndices(source);

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = positions;
            if (normals is not null) arrays[(int)Mesh.ArrayType.Normal] = normals;
            if (tangents is not null) arrays[(int)Mesh.ArrayType.Tangent] = tangents;
            if (uvs is not null) arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            var ground = material is ShaderMaterial && sitePlane is not null;
            if (ground && uvs2 is not null) arrays[(int)Mesh.ArrayType.TexUV2] = uvs2;
            if (ground) arrays[(int)GroundSplatShader.SitePlaneArray] = sitePlane!;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            if (ground)
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, GroundSplatShader.SitePlaneFlags);
            else
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
            ordinal++;
        }
    }
}
