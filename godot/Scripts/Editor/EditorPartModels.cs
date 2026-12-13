// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The part models of the vessel editor (plan 274): one template per part, built from the part's <c>.mu</c> by the flight head's <see cref="ModelBuilder"/>
/// and copied for each placement. A part with no model file gets a one-metre box, as in flight. Every copy sits under a holder node (the node
/// <see cref="EditorFrames.PartTransform"/> poses) and is on the editor's own visual layer, so the editor camera and light see nothing of the space centre behind it.
/// </summary>
public sealed class EditorPartModels
{
    /// <summary>The visual layer of everything in the editor (bit 3): the editor camera shows only this, the editor light lights only this.</summary>
    public const uint EditorLayer = 1u << 2;

    private readonly PartCatalogue _catalogue;
    private readonly string _gameData;
    private readonly ModelBuilder _builder;
    private readonly PartVariantSkin _skin;
    private readonly Action<string> _log;
    private readonly Dictionary<string, Node3D> _templates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModelExtract> _extracts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    public EditorPartModels(PartCatalogue catalogue, string gameDataDirectory, Action<string> log)
    {
        _catalogue = catalogue;
        _gameData = gameDataDirectory;
        _log = log;
        _builder = new ModelBuilder(new TextureCache(log)) { BuildColliders = true };
        _skin = new PartVariantSkin(_builder.Textures, gameDataDirectory);
    }

    /// <summary>Plan 700: frees the part templates (models outside the tree that the editor copies); call it once, when the editor is leaving.</summary>
    public void FreeTemplates()
    {
        foreach (var template in _templates.Values)
        {
            if (GodotObject.IsInstanceValid(template) && template.GetParent() == null)
                template.Free();
        }
        _templates.Clear();
    }

    /// <summary>The extracted model of a part whose template has been built (plan 332: the deploy preview needs its animation clips), or null.</summary>
    public ModelExtract? Extract(string partName)
    {
        Template(partName);
        return _extracts.TryGetValue(partName, out var model) ? model : null;
    }

    /// <summary>The texture cache the editor's models load from (plan 380: the harness compares a drawn texture with a file's).</summary>
    public TextureCache Textures => _builder.Textures;

    /// <summary>The flag url the craft being edited has (plan 350): what a part's flag decal shows when it is instanced.</summary>
    public Func<string?>? FlagProvider { get; set; }

    /// <summary>Paints <paramref name="url"/> on the flag decals of a part holder built by <see cref="Instance"/>.</summary>
    public void RepaintFlag(Node3D holder, string url, bool shown = true, bool mirrored = false)
    {
        if (holder.HasMeta("part") && Definition(holder.GetMeta("part").AsString()) is { } definition && FlagLibrary.DecalsOf(definition) is { } decal)
            FlagLibrary.PaintDecals(holder, decal.QuadNames, url, shown, mirrored);
    }

    /// <summary>The catalogue definition of a part, or null.</summary>
    public PartDefinition? Definition(string partName) => _catalogue.TryGet(partName, out var def) ? def : null;

    /// <summary>
    /// A holder node with a fresh copy of the part's model under it, on the editor layer. The shroud rule is applied: a shroud shows only when something stands
    /// under the part (<paramref name="bottomOccupied"/>), as in flight. <paramref name="fairing"/> is the craft's fairing shell (plan 378; null takes the part config's default).
    /// </summary>
    /// <param name="variantName">The part's saved variant (plan 380), or null for its default: the objects shown, the texture drawn.</param>
    /// <param name="b9Choices">The part's saved B9 part switch subtypes (plan 678), or null for the defaults: the objects shown.</param>
    public Node3D Instance(string partName, bool bottomOccupied, bool flagShown = true, bool flagMirrored = false, string? variantName = null, FairingShell? fairing = null,
        IReadOnlyDictionary<string, string>? b9Choices = null, bool shroudHidden = false, string? hiddenModelObjects = null, double sizeRatio = 1.0)
    {
        // (Plan 350: the flag decals of the part show the craft's flag, FlagProvider.)
        var holder = new Node3D { Name = partName };
        holder.SetMeta("part", partName);
        var template = Template(partName);
        var clone = (Node3D)template.Duplicate();
        SkinNodes.CopyFor(template, clone); // plan 664: its own skinned meshes, posed by its own bones (a duplicate shares the template's mesh)
        // Plan 1789: a part a DLL module resized (TweakScale's size) is drawn at that size; the factor is the one the module left (1 = stock).
        if (Math.Abs(sizeRatio - 1.0) > 1e-9)
            clone.Scale *= (float)sizeRatio;
        if (Definition(partName) is { } definition)
        {
            PartVisibility.Apply(clone, definition, variantName, bottomOccupied, b9Choices, shroudHidden, hiddenModelObjects: hiddenModelObjects); // plan 1763: the objects the part's modules turned off
            PartVisibility.HideBrokenWheelObject(clone, definition); // plan 1745: an editor wheel is intact; its broken object is hidden as the flight model's is
            _skin.Apply(clone, definition, variantName); // plan 380: the variant's texture, after the objects it shows are known
            // Plan 1472: the glow of a part at rest (engine off, cold). The models carry the colour a throttle or heat colour changer starts from at full (a ReStock booster's nozzle is authored
            // white), and the module sets its curve's start (black) when the part starts; flight does it every frame, the editor never ran it.
            if (_extracts.TryGetValue(partName, out var extract) && PartGlowNodes.Capture(clone, definition, extract) is { } rest)
                rest.Apply(0.0, new Periapsis.Sim.Presentation.GlowInputs(false, 0.0, 0.0));
            if (definition.B9Modules.Count > 0)
                _skin.ApplyB9(clone, definition, b9Choices); // plan 679: the B9 subtypes' textures and colours
        }
        if (Definition(partName) is { } flagged && FlagLibrary.DecalsOf(flagged) is { } decal)
            FlagLibrary.PaintDecals(clone, decal.QuadNames, FlagProvider?.Invoke(), flagShown, flagMirrored);
        // Plan 378: a fairing's model carries only its base and a catalogue picture; the shell is built from the craft's cross-sections.
        // Plan 485: a base with no shell built (null) is drawn as its bare ring, in the catalogue, in hand and as placed.
        FairingShellNodes.HideIcon(clone);
        holder.AddChild(clone);
        if (Definition(partName) is { } fairingPart && fairing is not null)
            FairingShellNodes.Build(holder, fairingPart, fairing, deployed: false, _gameData, variantName);
        SetLayer(holder);
        return holder;
    }

    /// <summary>
    /// Plan 485: draws a placed base's shell again (<paramref name="shell"/> null: the bare ring) without rebuilding the part: the fairing build mode adds a section at a time.
    /// </summary>
    public void SetFairing(Node3D holder, string partName, FairingShell? shell, string? variantName)
    {
        if (holder.GetNodeOrNull<Node3D>(FairingShellNodes.RootNodeName) is { } old)
        {
            holder.RemoveChild(old);
            old.QueueFree();
        }
        if (shell is not null && Definition(partName) is { } definition)
            FairingShellNodes.Build(holder, definition, shell, deployed: false, _gameData, variantName);
        SetLayer(holder);
    }

    /// <summary>Plan 485: shows the shape the next section would give (between the last section and the candidate), or removes it.</summary>
    public void SetFairingPreview(Node3D holder, FairingSection? from, FairingSection? to)
    {
        FairingShellNodes.SetBuildPreview(holder, from, to);
        SetLayer(holder);
    }

    /// <summary>
    /// The centre of the part's visible meshes in the part's own (assembly-frame, <c>.mu</c>) numbers, or null for a part with no mesh. It tells the surface rule
    /// whether the mesh extends along or against the part's <c>node_attach</c>.
    /// </summary>
    public static Vec3? MeshCentreLocal(Node3D holder) => MeshBoundsLocal(holder)?.Centre;

    /// <summary>The box round the part's visible meshes in the part's own (assembly-frame, <c>.mu</c>) numbers (its centre and its full size along each axis), or null for a part with no mesh.</summary>
    public static (Vec3 Centre, Vec3 Size)? MeshBoundsLocal(Node3D holder)
    {
        var any = false;
        Vector3 min = default, max = default;
        void Walk(Node node, Transform3D toHolder)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is not Node3D n || !n.Visible)
                    continue;
                var t = toHolder * n.Transform;
                if (n is MeshInstance3D { Mesh: { } mesh })
                {
                    var box = mesh.GetAabb();
                    for (var i = 0; i < 8; i++)
                    {
                        var corner = t * (box.Position + new Vector3((i & 1) != 0 ? box.Size.X : 0, (i & 2) != 0 ? box.Size.Y : 0, (i & 4) != 0 ? box.Size.Z : 0));
                        if (!any)
                        {
                            min = max = corner;
                            any = true;
                        }
                        else
                        {
                            min = new Vector3(Math.Min(min.X, corner.X), Math.Min(min.Y, corner.Y), Math.Min(min.Z, corner.Z));
                            max = new Vector3(Math.Max(max.X, corner.X), Math.Max(max.Y, corner.Y), Math.Max(max.Z, corner.Z));
                        }
                    }
                }
                Walk(n, t);
            }
        }
        Walk(holder, Transform3D.Identity);
        if (!any)
            return null;
        var centre = GodotFrames.ToModelVector((min + max) * 0.5);
        var size = GodotFrames.ToModelVector(max - min);
        return (new Vec3(centre.X, centre.Y, centre.Z), new Vec3(Math.Abs(size.X), Math.Abs(size.Y), Math.Abs(size.Z)));
    }

    /// <summary>
    /// Plan 1868: draws a placed part with the meshes its DLL modules generated (<see cref="ExternalPartMesh"/>) in place of the config model's meshes of the
    /// same names. Each generated mesh is one surface, converted from the mod's own numbers as the model reader converts a model's
    /// (<see cref="ModelBuilder.ConvertIndices"/>, <see cref="GodotFrames"/>), in the material and layer of the model mesh it replaces (the first model mesh's
    /// when none has its name). The holder's clone is the one the editor copied from the template.
    /// </summary>
    public void ReplaceWithGeneratedMeshes(Node3D holder, IReadOnlyList<ExternalPartMesh> generated, IReadOnlyList<ExternalModelObject>? modelObjects = null)
    {
        if (holder.GetChildCount() == 0 || holder.GetChild(0) is not Node3D clone || generated.Count == 0)
            return;
        ApplyModelObjects(clone, modelObjects);
        var models = Meshes(clone).ToList();
        var fallback = models.FirstOrDefault();
        foreach (var g in generated)
        {
            var source = models.FirstOrDefault(m => m.Name == g.Name) ?? fallback;
            var parent = clone; // the copy's root: the model's own nodes ("sides" and such) may be hidden by the module's hidden-object list
            var layers = source?.Layers ?? EditorLayer;
            var material = source?.Mesh?.SurfaceGetMaterial(0);
            // Plan 1910: the texture the mod's renderer draws with (Procedural Parts sets it on the renderer's instance, so the config model's material has
            // none of it and the tank was drawn white). Its file loads through the model builder's cache; the material's scale and offset go with it.
            if (g.TexturePath is not null && Textures.Load(g.TexturePath) is { } texture)
            {
                var textured = new StandardMaterial3D { AlbedoTexture = texture, CullMode = BaseMaterial3D.CullModeEnum.Disabled, Roughness = 0.6f };
                if (g.UvTransform is { Length: 4 } uv)
                {
                    textured.Uv1Scale = new Vector3(uv[0], uv[1], 1f);
                    textured.Uv1Offset = new Vector3(uv[2], uv[3], 0f);
                }
                material = textured;
            }
            var positions = new Vector3[g.Positions.Length / 3];
            for (var i = 0; i < positions.Length; i++)
                positions[i] = GodotFrames.ModelPoint(new Vector3(g.Positions[i * 3], g.Positions[i * 3 + 1], g.Positions[i * 3 + 2]));
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = positions;
            if (g.Normals.Length == g.Positions.Length)
            {
                var normals = new Vector3[positions.Length];
                for (var i = 0; i < normals.Length; i++)
                    normals[i] = GodotFrames.ModelNormal(new Vector3(g.Normals[i * 3], g.Normals[i * 3 + 1], g.Normals[i * 3 + 2]));
                arrays[(int)Mesh.ArrayType.Normal] = normals;
            }
            // Plan 1910: the mesh's texture coordinates, as the provider read them (the same rows, no flip, as ModRenderNodes draws a mod's mesh).
            if (g.TexturePath is not null && g.Uvs is { } uvs && uvs.Length == 2 * positions.Length)
            {
                var texCoords = new Vector2[positions.Length];
                for (var i = 0; i < texCoords.Length; i++)
                    texCoords[i] = new Vector2(uvs[2 * i], uvs[2 * i + 1]);
                arrays[(int)Mesh.ArrayType.TexUV] = texCoords;
            }
            arrays[(int)Mesh.ArrayType.Index] = ModelBuilder.ConvertIndices(g.Triangles);
            var built = new ArrayMesh();
            built.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            if (material is not null)
                built.SurfaceSetMaterial(0, material);
            // Named apart from the model's objects: a module's hidden-object list names those ("sides", "ends") and would hide the generated mesh too.
            // A mesh drawn before for the same object (the editor ship's meshes are applied again when the provider takes the craft) is replaced, not doubled.
            if (parent.GetNodeOrNull<MeshInstance3D>("generated " + g.Name) is { } earlier)
            {
                parent.RemoveChild(earlier);
                earlier.QueueFree();
            }
            parent.AddChild(new MeshInstance3D { Name = "generated " + g.Name, Mesh = built, Layers = layers });
        }
        // The config model's meshes the mod generated are the mod's to replace. Plan 2110: the others stay (the procedural SRB's bell is a model object the
        // mod does not generate; it was removed with the rest and the placed booster drew as a bare cylinder).
        var replaced = generated.Select(g => g.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var old in models.Where(m => replaced.Contains(m.Name.ToString())))
        {
            old.GetParent()?.RemoveChild(old);
            old.QueueFree();
        }
    }

    /// <summary>
    /// Plan 2113: the objects of the model blocks after the first (<c>clone_NAME</c> under the copy's root) stand where the modules left them. Procedural Parts
    /// takes the SRB's bell models (<c>LowRatioBell</c>, <c>HighRatioBell</c>, each in a block of its own in the config) under its bell object, puts that at
    /// the bottom of the new length and switches the bell models on and off; the editor's copy has them where the config puts them (at the default length's
    /// bottom: the bell sank into the tank when the length grew, and the booster looked bell-less). An object moves by its position only (its turn and scale are
    /// the config's); it is found by its model object name (only names that are the only one in the part are reported).
    /// </summary>
    private static void ApplyModelObjects(Node3D clone, IReadOnlyList<ExternalModelObject>? modelObjects)
    {
        if (modelObjects is null)
            return;
        var byName = new Dictionary<string, ExternalModelObject>(StringComparer.Ordinal);
        foreach (var o in modelObjects)
            byName[o.Name] = o;
        foreach (var child in clone.GetChildren())
            if (child is Node3D block && block.Name.ToString().StartsWith("clone_", StringComparison.Ordinal))
                ApplyObjects(block, Transform3D.Identity, byName);
    }

    /// <summary>Applies the reported pose to <paramref name="node"/> and the objects under it; <paramref name="parentToClone"/> is the node's parent's transform in the copy's root frame.</summary>
    private static void ApplyObjects(Node3D node, Transform3D parentToClone, Dictionary<string, ExternalModelObject> byName)
    {
        if (node is not MeshInstance3D && node.HasMeta(ModelBuilder.ModelNodeNameMeta) && byName.TryGetValue(node.GetMeta(ModelBuilder.ModelNodeNameMeta).AsString(), out var o))
        {
            // The block's own frame is the copy's (the copy's root carries the first block's transform, taken out of the later blocks): the part-frame point, in
            // the model's axes, is the copy's own point, and the node's origin goes there.
            var target = GodotFrames.ModelPoint(new Vector3(o.X, o.Y, o.Z));
            node.Position = parentToClone.AffineInverse() * target;
            if (node.Visible != o.Active)
                node.Visible = o.Active;
        }
        var here = parentToClone * node.Transform;
        foreach (var child in node.GetChildren())
            if (child is Node3D inner)
                ApplyObjects(inner, here, byName);
    }


    /// <summary>Every visible mesh under a holder (the meshes a ray can hit).</summary>
    public static IEnumerable<MeshInstance3D> Meshes(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D { Mesh: not null } mesh && mesh.IsVisibleInTree() && !EditorScene.IsOutlineName(mesh.Name)
                && !mesh.HasMeta(PartLightNodes.EffectMeta) && !mesh.HasMeta(PartLightNodes.LensMeta))
                yield return mesh;
            foreach (var deeper in Meshes(child))
                yield return deeper;
        }
    }

    private static readonly HashSet<string> PropellantNames = new(StringComparer.OrdinalIgnoreCase) { "LiquidFuel", "Oxidizer", "MonoPropellant", "XenonGas", "Ore" };
    private static readonly HashSet<string> TankModuleNames = new(StringComparer.OrdinalIgnoreCase) { "ModuleFuelTanks", "ModulePartVariants", "ModuleCargoPart", "ModuleInventoryPart", "ModuleFuelJettison" };

    /// <summary>
    /// Plan 628: whether a part is a propellant tank, the only kind a surface mount lies on the collision mesh of (plan 593; pods and science parts take the drawn mesh).
    /// The rule from config data: it holds resources, every one a propellant (liquid fuel, oxidiser, monopropellant, xenon; so no battery or solid-fuel booster; plan 754 adds ore, whose tanks
    /// have the same domed ends), and it has no module but the tank's own (fuel tanks, part variants, the inert cargo and inventory flags, the jettison valve of an ore tank): a pod, an engine, a
    /// science bay or a decoupler all carry others.
    /// </summary>
    public static bool IsTank(PartDefinition definition)
    {
        var resources = 0;
        foreach (var node in definition.SourceNode.Nodes)
        {
            if (node.Name == "RESOURCE")
            {
                resources++;
                if (node.GetValues("name").FirstOrDefault()?.Trim() is not { } name || !PropellantNames.Contains(name))
                    return false;
            }
            else if (node.Name == "MODULE" && (node.GetValues("name").FirstOrDefault()?.Trim() is not { } module || !TankModuleNames.Contains(module)))
                return false;
        }
        return resources > 0;
    }

    /// <summary>Plan 593: the collision meshes of a part holder (hidden nodes; a mesh under a hidden object is left out): what a surface mount lies on. Empty for a part with none.</summary>
    public static List<MeshInstance3D> Colliders(Node node)
    {
        var found = new List<MeshInstance3D>();
        void Walk(Node n)
        {
            foreach (var child in n.GetChildren())
            {
                if (child is MeshInstance3D { Mesh: not null } mesh && mesh.HasMeta(ModelBuilder.ColliderMeta))
                {
                    if (n is not Node3D carrier || carrier.IsVisibleInTree())
                        found.Add(mesh);
                    continue;
                }
                Walk(child);
            }
        }
        Walk(node);
        return found;
    }

    private static void SetLayer(Node node)
    {
        if (node is VisualInstance3D visual)
            visual.Layers = EditorLayer;
        foreach (var child in node.GetChildren())
            SetLayer(child);
    }

    private Node3D Template(string partName)
    {
        if (_templates.TryGetValue(partName, out var template))
            return template;
        template = BuildTemplate(partName);
        _templates[partName] = template;
        return template;
    }

    private static Vector3? BlockScale(PartDefinition def)
    {
        var (x, y, z) = PartModelBlockScale.Read(def);
        return x == 1 && y == 1 && z == 1 ? null : new Vector3((float)x, (float)y, (float)z);
    }

    private Vector3? BlockPosition(PartDefinition def)
    {
        // Plan 1010: the first block's own position, for a part with several blocks too (plan 890 read it for a single block only).
        var (placement, applies) = PartModelBlocks.FirstPlacement(def, _gameData);
        var (x, y, z) = applies ? placement.Position : PartModelBlockPosition.Read(def);
        return x == 0 && y == 0 && z == 0 ? null : new Vector3((float)x, (float)y, (float)z);
    }

    private Quaternion? BlockRotation(PartDefinition def)
    {
        var (placement, applies) = PartModelBlocks.FirstPlacement(def, _gameData);
        return applies && placement.RotationDegrees != (0, 0, 0) ? ModelBuilder.UnityEuler(placement.RotationDegrees.X, placement.RotationDegrees.Y, placement.RotationDegrees.Z) : null;
    }

    private Node3D BuildTemplate(string partName)
    {
        if (Definition(partName) is { } def)
        {
            var path = PartModelPathResolver.Resolve(def, _gameData)?.Path;
            if (path is not null && File.Exists(path))
            {
                try
                {
                    var model = MuMeshExtractor.ExtractFile(path).WithoutRootRotation(); // plan 1588
                    _extracts[partName] = model;
                    var root = model.RootObject is { } tree ? WheelColliderPose.Neutralise(tree, def) : null;
                    // Plan 2113: a part whose modules generate its meshes (Procedural Parts) switches model objects on and off (the SRB's bell models): they are built hidden too.
                    var modelSwitches = Periapsis.Sim.World.ExternalModules.PartScale(def, null)?.ModelObjects is not null;
                    var built = _builder.Build(model, Path.GetDirectoryName(path)!, def.ModelScale, root, buildInactive: modelSwitches || PartVariantsData.ReadPart(def) is not null || def.B9Modules.Count > 0, textureMap: PartTextureMap.Read(def, _gameData), blockScale: BlockScale(def), blockPosition: BlockPosition(def), blockRotation: BlockRotation(def));
                    // Plan 990: the part's later MODEL blocks (an engine plate's shrouds) are part of the same template.
                    _builder.AddExtraBlocks(built, def, _gameData, modelSwitches || PartVariantsData.ReadPart(def) is not null || def.B9Modules.Count > 0, PartTextureMap.Read(def, _gameData), error => LogOnce(partName, $"editor part '{partName}': {error}"));
                    // Plan 373: a lamp's flare is drawn only while lit (never in the editor), and its flare and diffuser are not part of a hover, an outline or a ray's target.
                    PartVisibility.HideDepthMasks(built, def); // plan 1472
                    PartLightNodes.PrepareTemplate(built, def, model);
                    return built;
                }
                catch (Exception ex)
                {
                    LogOnce(partName, $"editor part '{partName}': model '{path}' failed to parse ({ex.GetType().Name}: {ex.Message}); placeholder");
                }
            }
            else
            {
                LogOnce(partName, $"editor part '{partName}': no model file resolved; placeholder");
            }
        }
        else
        {
            LogOnce(partName, $"editor part '{partName}': not in the part catalogue; placeholder");
        }
        var placeholder = new Node3D { Name = "placeholder" };
        placeholder.AddChild(new MeshInstance3D
        {
            Name = "box",
            Mesh = new BoxMesh { Size = new Vector3(1, 1, 1) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.5f, 0.5f, 0.5f) },
        });
        return placeholder;
    }

    private void LogOnce(string key, string message)
    {
        if (_logged.Add(key))
            _log("[Periapsis.Godot] " + message);
    }
}
