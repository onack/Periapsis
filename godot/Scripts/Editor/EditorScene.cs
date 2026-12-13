// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.GodotHead;

/// <summary>
/// What the vessel editor draws (plan 274): the draft's parts, one holder per entry in the draft's own order (so a holder index is an entry index), the ghost of the
/// part in hand with its branch and symmetry copies, the attach marker, a plain floor under the lowest part, and the camera and light. The building interior
/// (plan 276, <see cref="EditorInterior"/>) replaces the plain floor and the light once it is built. The scene holds no rules: it draws what the draft and the placement controller say, and answers which part a mesh belongs to.
/// </summary>
public sealed partial class EditorScene : Node3D
{
    /// <summary>The fixed lift of the assembly origin above the floor's starting height, in metres, so a craft that hangs below its root part clears the floor.</summary>
    public const double OriginHeightMetres = 8.0;

    /// <summary>How see-through a part is that is not connected to the root, and the ghost of the part in hand (0 is solid).</summary>
    public const float ParkedTransparency = 0.35f;
    public const float GhostTransparency = 0.35f;

    /// <summary>Plan 1719: how see-through a fairing or cargo bay is while the pointer is over it, so the parts inside show (0 is solid).</summary>
    public const float SeeThroughTransparency = 0.8f;

    /// <summary>Plan 1719: the placed part under the pointer that is drawn see-through (-1: none). Set by <see cref="SetSeeThrough"/>.</summary>
    private int _seeThrough = -1;

    /// <summary>Plan 1719: each placed part's transparency at rest (a parked part is see-through, the rest solid), by draft index.</summary>
    private readonly List<float> _restTransparency = new();

    /// <summary>Plan 1719: the entry ids of the placed parts by draft index (set by <see cref="Rebuild"/>).</summary>
    private readonly List<string> _entryIds = new();

    /// <summary>Plan 1719: the fairings the editor shows spread open (an editor view, not saved in the craft file).</summary>
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);

    private const float MarkerRadius = 0.07f;
    private const float CentreMarkerRadius = 0.2f;
    private const float FloorSize = 120f;
    private const float FloorClearance = 0.02f;

    private readonly EditorPartModels _models;
    private readonly EditorDeployPreview _deploy;
    private readonly List<Node3D> _holders = new();
    private int _externalHiddenVersion; // plan 1763: the provider's editor-craft version the hidden objects were last applied for
    private readonly List<Node3D> _ghosts = new();
    // Plan 2182: the kept module nodes each ghost was drawn with (by identity), parallel to _ghosts: a ghost is reused only for the same part, size and nodes.
    private readonly List<IReadOnlyList<Periapsis.Data.Config.ConfigNode>?> _ghostKept = new();
    private readonly List<LinkedMeshNodes?> _linked = new();
    private readonly List<LaunchClampNodes?> _clamps = new();
    private readonly Node3D _placed = new() { Name = "Placed" };
    private readonly Node3D _ghostRoot = new() { Name = "Ghosts" };

    /// <summary>Plan 409: the ghost parts hang under this node, so a whole craft in hand moves by one transform written here instead of one per part.</summary>
    private readonly Node3D _ghostPivot = new() { Name = "GhostPivot" };
    private readonly Node3D _nodeRoot = new() { Name = "NodeMarkers" };
    private readonly List<MeshInstance3D> _nodeMarkers = new();
    private readonly List<NodeMarker> _nodeInfo = new();
    private readonly Dictionary<Color, StandardMaterial3D> _nodeMaterials = new();
    private readonly MeshInstance3D _floor;
    private readonly MeshInstance3D _marker;
    private readonly MeshInstance3D _comMarker;
    private readonly MeshInstance3D _cotMarker;
    private readonly Node3D _cotArrow;
    private const float ArrowLength = 1.6f, ArrowHead = 0.4f;
    private readonly MeshInstance3D _colMarker;
    private readonly DirectionalLight3D _sun;
    private double _placedLowest;
    private readonly List<int> _highlighted = new();
    private StandardMaterial3D? _highlightMaterial;

    /// <summary>The definition of a part by name (null when unknown).</summary>
    public PartDefinition? DefinitionOf(string partName) => _models.Definition(partName);

    public EditorScene(EditorFacility facility, EditorPartModels models)
    {
        _models = models;
        _deploy = new EditorDeployPreview(models);
        Frames = new EditorFrames(facility, new Vector3(0, OriginHeightMetres, 0));
        Camera = new EditorCamera { Name = "EditorCamera" };

        var floorMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.22f, 0.25f), Roughness = 0.95f };
        _floor = new MeshInstance3D
        {
            Name = "Floor",
            Mesh = new PlaneMesh { Size = new Vector2(FloorSize, FloorSize) },
            MaterialOverride = floorMaterial,
            Layers = EditorPartModels.EditorLayer,
        };
        _marker = new MeshInstance3D
        {
            Name = "AttachMarker",
            Mesh = new SphereMesh { Radius = MarkerRadius, Height = MarkerRadius * 2f, RadialSegments = 12, Rings = 6 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.86f, 0.95f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true },
            Layers = EditorPartModels.EditorLayer,
            Visible = false,
        };
        _comMarker = CentreMarker("CentreOfMassMarker", Colors.Yellow);
        _cotMarker = CentreMarker("CentreOfThrustMarker", Colors.Cyan);
        _cotArrow = CentreArrow("CentreOfThrustArrow", Colors.Cyan);
        _colMarker = CentreMarker("CentreOfLiftMarker", new Color(0.35f, 0.55f, 1f));
        _sun = new DirectionalLight3D
        {
            Name = "EditorLight",
            LightCullMask = EditorPartModels.EditorLayer,
            LightEnergy = 1.1f,
            RotationDegrees = new Vector3(-48, -35, 0),
        };
        AddChild(Camera);
        AddChild(_sun);
        AddChild(_floor);
        AddChild(_placed);
        AddChild(_ghostRoot);
        _ghostRoot.AddChild(_ghostPivot);
        AddChild(_nodeRoot);
        AddChild(_marker);
        AddChild(_comMarker);
        AddChild(_cotMarker);
        AddChild(_cotArrow);
        AddChild(_colMarker);
        PlaceFloor(0);
    }

    /// <summary>Plan 670: the visual layer the craft picture's camera shows (the placed parts only, none of the hall, floor or markers).</summary>
    public const uint CraftLayer = 1u << 17; // a visual layer has 20 bits

    /// <summary>Plan 670: adds <see cref="CraftLayer"/> to every placed part's visuals (the editor camera still sees them by their editor layer), so a thumbnail can draw the craft alone.</summary>
    public void MarkCraftLayer(IReadOnlyCollection<int>? only = null)
    {
        void Walk(Node node, bool on)
        {
            if (node is VisualInstance3D visual)
                visual.Layers = on ? visual.Layers | CraftLayer : visual.Layers & ~CraftLayer;
            foreach (var child in node.GetChildren())
                Walk(child, on);
        }
        if (only is null)
        {
            Walk(_placed, true);
            return;
        }
        // Plan 751: a subassembly's picture shows only its own parts: the layer goes on those and off every other part (an earlier full-craft picture left it on all).
        for (var i = 0; i < _holders.Count; i++)
            Walk(_holders[i], only.Contains(i));
    }

    /// <summary>Plan 670: the eight corners of the world box of every drawn mesh of the placed parts (what a thumbnail frames); empty when nothing is drawn.</summary>
    public List<Vector3> CraftBoundsPoints(IReadOnlyCollection<int>? only = null)
    {
        var points = new List<Vector3>();
        void Walk(Node node)
        {
            if (node is Node3D { Visible: false })
                return;
            if (node is MeshInstance3D { Mesh: not null } mesh && mesh.Visible && !mesh.HasMeta(Periapsis.GodotHead.ModelBuilder.ColliderMeta))
            {
                var box = mesh.GetAabb();
                var to = mesh.GlobalTransform;
                for (var i = 0; i < 8; i++)
                    points.Add(to * (box.Position + new Vector3((i & 1) != 0 ? box.Size.X : 0, (i & 2) != 0 ? box.Size.Y : 0, (i & 4) != 0 ? box.Size.Z : 0)));
            }
            foreach (var child in node.GetChildren())
                Walk(child);
        }
        if (only is null)
            Walk(_placed);
        else
            for (var i = 0; i < _holders.Count; i++)
                if (only.Contains(i))
                    Walk(_holders[i]);
        return points;
    }

    /// <summary>A debug sphere drawn over everything, so it shows even inside a tank (the Unity editor's yellow and cyan markers).</summary>
    private static MeshInstance3D CentreMarker(string name, Color colour) => new()
    {
        Name = name,
        Mesh = new SphereMesh { Radius = CentreMarkerRadius, Height = CentreMarkerRadius * 2f, RadialSegments = 16, Rings = 8 },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = colour, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true },
        Layers = EditorPartModels.EditorLayer,
        Visible = false,
    };

    /// <summary>The centre-of-mass marker (yellow).</summary>
    public MeshInstance3D CentreOfMassMarker => _comMarker;

    /// <summary>The centre-of-thrust marker (cyan).</summary>
    public MeshInstance3D CentreOfThrustMarker => _cotMarker;

    /// <summary>The centre-of-lift marker (blue; plan 353).</summary>
    public MeshInstance3D CentreOfLiftMarker => _colMarker;

    /// <summary>Puts the centre-of-lift marker at an assembly-frame point (plan 353, the shared <see cref="EditorCentreOfLift"/>); hidden when the craft has no lifting surface (<paramref name="lift"/> null) or while <paramref name="show"/> is false.</summary>
    public void SetCentreOfLift(Vec3? lift, bool show)
    {
        _colMarker.Visible = show && lift is not null;
        if (lift is { } l)
            _colMarker.Position = Frames.ToGodot(l);
    }

    /// <summary>
    /// Puts the two markers at assembly-frame points (plan 309, the shared <see cref="EditorCentres"/>). The thrust marker is hidden when the craft has no engine
    /// (<paramref name="thrust"/> null), the mass marker when the draft is empty; both are hidden while <paramref name="show"/> is false.
    /// </summary>
    public void SetCentres(Vec3? mass, Vec3? thrust, Vec3? thrustDirection, bool showMass, bool showThrust)
    {
        _comMarker.Visible = showMass && mass is not null;
        _cotMarker.Visible = showThrust && thrust is not null;
        if (mass is { } m)
            _comMarker.Position = Frames.ToGodot(m);
        if (thrust is { } t)
            _cotMarker.Position = Frames.ToGodot(t);
        // Plan 573: the thrust direction arrow starts at the thrust centre and points where the engines push.
        _cotArrow.Visible = _cotMarker.Visible && thrustDirection is not null;
        if (thrust is { } at && thrustDirection is { } d)
        {
            var from = Frames.ToGodot(at);
            var dir = (Frames.ToGodot(at + d) - from).Normalized();
            _cotArrow.Position = from;
            _cotArrow.Quaternion = new Quaternion(Vector3.Up, dir);
        }
    }

    /// <summary>The centre-of-thrust direction arrow (plan 573), a child of the scene: hidden with the marker.</summary>
    public Node3D CentreOfThrustArrow => _cotArrow;

    private static Node3D CentreArrow(string name, Color colour)
    {
        var material = new StandardMaterial3D { AlbedoColor = colour, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true };
        var root = new Node3D { Name = name, Visible = false };
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.04f, Height = ArrowLength - ArrowHead, RadialSegments = 8 },
            Position = new Vector3(0, (ArrowLength - ArrowHead) / 2f, 0),
            MaterialOverride = material,
            Layers = EditorPartModels.EditorLayer,
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.12f, Height = ArrowHead, RadialSegments = 12 },
            Position = new Vector3(0, ArrowLength - ArrowHead / 2f, 0),
            MaterialOverride = material,
            Layers = EditorPartModels.EditorLayer,
        });
        return root;
    }

    /// <summary>
    /// Plan 448: the thrust centre at the engines' thrust transforms rather than their part origins: the mean of the nozzle positions as the model has them (read from the
    /// holders, converted to the assembly frame), each engine's max thrust shared among its shown nozzles. A part whose model shows no thrust transform counts at its origin.
    /// Null when the draft has no engine.
    /// </summary>
    public Vec3? NozzleThrustCentre(EditorAssemblyDraft draft)
    {
        var weighted = Vec3.Zero;
        var total = 0.0;
        var entries = draft.Entries;
        for (var i = 0; i < entries.Count && i < _holders.Count; i++)
        {
            var entry = entries[i];
            if (!draft.IsConnectedToRoot(entry.EntryId)) // plan 573: a loose part is not in the craft
                continue;
            if (_models.Definition(entry.PartName) is not { } definition)
                continue;
            var thrust = DemoEngineModule.TryReadStockEngineThrust(definition);
            if (thrust <= 0)
                continue;
            var origins = PlumeNodes.ThrustOrigins(_holders[i], definition);
            if (origins.Count == 0)
            {
                weighted += entry.AssemblyPose.Position * thrust;
            }
            else
            {
                var transform = Frames.PartTransform(entry.AssemblyPose, entry.MirrorAxis);
                foreach (var origin in origins)
                    weighted += Frames.ToAssembly(transform * origin) * (thrust / origins.Count);
            }
            total += thrust;
        }
        return total > 0 ? weighted / total : null;
    }

    /// <summary>The deploy state of the placed parts (plan 332): folded or extended as each part's launch choice says, animated when the choice changes.</summary>
    public EditorDeployPreview Deploy => _deploy;

    /// <summary>
    /// A launch setting changed (plan 332): every part's deploy state is read from the draft again and the ones that differ play their animation. The floor settles under the
    /// lowest part when the animations end (a gear that folds up lifts the craft's lowest point).
    /// </summary>
    public void RefreshDeploy(EditorAssemblyDraft draft) => _deploy.Refresh(draft);

    public override void _Process(double delta)
    {
        using var _ = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.scene");
        // Plan 1763: the provider takes the editor craft a little after a rebuild; when its version moves, the parts' hidden objects are applied where they changed.
        if (Periapsis.Sim.World.ExternalModules.Provider is { } hiddenProvider && hiddenProvider.EditorHiddenVersion != _externalHiddenVersion)
        {
            _externalHiddenVersion = hiddenProvider.EditorHiddenVersion;
            RefreshHiddenObjects();
        }
        if (_deploy.Count == 0)
            return;
        var wasAnimating = _deploy.Animating;
        if (wasAnimating)
            RayEpoch++;
        if (_deploy.Process(delta) && wasAnimating && !_deploy.Animating)
        {
            _placedLowest = LowestPoint();
            PlaceFloor(_placedLowest);
        }
    }

    /// <summary>The frames of this building.</summary>
    public EditorFrames Frames { get; }

    /// <summary>The camera.</summary>
    public EditorCamera Camera { get; }

    /// <summary>The number of placed holders (the draft's entry count at the last rebuild).</summary>
    public int PlacedCount => _holders.Count;

    /// <summary>The line nodes of the fuel line or strut at an index (the draft's order), or null for any other part (plan 336).</summary>
    public LinkedMeshNodes? LinkedAt(int index) => index >= 0 && index < _linked.Count ? _linked[index] : null;

    /// <summary>The holder of the entry at an index (the draft's order), or null.</summary>
    public Node3D? HolderAt(int index) => index >= 0 && index < _holders.Count ? _holders[index] : null;

    /// <summary>The indices of the placed parts lit by the staging column's hover (empty when none).</summary>
    public IReadOnlyList<int> Highlighted => _highlighted;

    /// <summary>Lights the placed parts at the given indices with the kit's part highlight (an additive overlay over their own materials), and clears the rest; an empty list clears it.</summary>
    public void SetHighlight(IReadOnlyList<int> indices)
    {
        _highlightMaterial ??= UiKit.PartHighlightMaterial();
        foreach (var i in _highlighted)
            Overlay(i, null);
        _highlighted.Clear();
        foreach (var i in indices)
        {
            if (i < 0 || i >= _holders.Count || _highlighted.Contains(i))
                continue;
            _highlighted.Add(i);
            Overlay(i, _highlightMaterial);
        }
    }

    /// <summary>Name of the outline copies of a selected part's meshes (plan 353); they are not part of the part, so <see cref="EditorPartModels.Meshes"/> skips them.</summary>
    public const string OutlineName = "SelectionOutline";

    /// <summary>Counts every <see cref="Rebuild"/>: the holders are new after one, so the editor draws the selection again.</summary>
    public int Version { get; private set; }

    /// <summary>Plan 409: counts every change that moves, shows or hides a placed mesh (a rebuild, new poses, a part hidden, a deploy animation running): a ray cast keeps what it read from the engine until it changes.</summary>
    public int RayEpoch { get; private set; }

    private List<MeshInstance3D>?[] _partMeshes = Array.Empty<List<MeshInstance3D>?>();
    private int _partMeshesEpoch = -1;

    private IReadOnlyList<MeshInstance3D> CachedMeshesOf(int index)
    {
        if (_partMeshesEpoch != RayEpoch || _partMeshes.Length != _holders.Count)
        {
            _partMeshes = new List<MeshInstance3D>?[_holders.Count];
            _partMeshesEpoch = RayEpoch;
        }
        return _partMeshes[index] ??= EditorPartModels.Meshes(_holders[index]).ToList();
    }

    /// <summary>The indices of the placed parts drawn with the selection outline (plan 353).</summary>
    public IReadOnlyList<int> Selected => _selected;

    private readonly List<int> _selected = new();
    private ShaderMaterial? _outlineMaterial;

    /// <summary>
    /// Plan 353: draws the selected parts (the one the Move or Rotate tool has, and its symmetry copies) with an outline in the kit's accent colour, a few pixels wide at any distance: a
    /// second, slightly grown copy of each mesh drawn back-faces only. An empty list clears it.
    /// </summary>
    public void SetSelection(IReadOnlyList<int> indices)
    {
        ClearOutlines();
        _outlineMaterial ??= BuildOutlineMaterial();
        _outlineMaterial.SetShaderParameter("outline_colour", UiTheme.Accent);
        AddOutlines(indices, _selected, OutlineName, _outlineMaterial);
    }

    /// <summary>Plan 393: name of the outline copies of a hovered part's meshes (the part under the cursor); like <see cref="OutlineName"/> they are not part of the part.</summary>
    public const string HoverOutlineName = "HoverOutline";

    /// <summary>True for the name of any outline copy (<see cref="OutlineName"/>, <see cref="HoverOutlineName"/>): a part's own meshes never include them.</summary>
    public static bool IsOutlineName(string? name) => name == OutlineName || name == HoverOutlineName;

    /// <summary>The green of the hover outline on the root part (plan 393).</summary>
    public static readonly Color HoverRootColour = new(0.25f, 0.9f, 0.3f);

    /// <summary>The blue of the hover outline on every other part (plan 393).</summary>
    public static readonly Color HoverPartColour = new(0.3f, 0.55f, 1f);

    /// <summary>The indices of the placed parts drawn with the hover outline (plan 393).</summary>
    public IReadOnlyList<int> Hovered => _hovered;

    /// <summary>The colour the hover outline has now.</summary>
    public Color HoverColour { get; private set; }

    private readonly List<int> _hovered = new();
    private ShaderMaterial? _hoverMaterial;

    /// <summary>
    /// Plan 393: outlines the placed parts under the cursor (the part and its symmetry counterparts) in <paramref name="colour"/>, green for the root and blue for the others, beside the selection
    /// outline (which keeps its own colour: a selected part is left out here, so the two never fight over the same pixels). An empty list clears it.
    /// </summary>
    public void SetHoverOutline(IReadOnlyList<int> indices, Color colour)
    {
        ClearOutlines(_hovered, HoverOutlineName);
        _hoverMaterial ??= BuildOutlineMaterial();
        _hoverMaterial.SetShaderParameter("outline_colour", colour);
        _hoverMaterial.SetShaderParameter("pixel_width", OutlinePixels);
        HoverColour = colour;
        AddOutlines(indices, _hovered, HoverOutlineName, _hoverMaterial, skip: _selected);
    }

    private void AddOutlines(IReadOnlyList<int> indices, List<int> store, string name, ShaderMaterial material, List<int>? skip = null)
    {
        foreach (var i in indices)
        {
            if (i < 0 || i >= _holders.Count || store.Contains(i) || (skip is not null && skip.Contains(i)))
                continue;
            store.Add(i);
            foreach (var mesh in MeshesOf(i).ToList())
            {
                if (mesh.GetParent() is null)
                    continue;
                var outline = new MeshInstance3D
                {
                    Name = name, Mesh = mesh.Mesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Layers = mesh.Layers,
                };
                mesh.AddChild(outline);
            }
        }
    }

    private void ClearOutlines() => ClearOutlines(_selected, OutlineName);

    private void ClearOutlines(List<int> store, string name)
    {
        foreach (var i in store)
        {
            if (HolderAt(i) is not { } holder)
                continue;
            foreach (var outline in FindOutlines(holder, name).ToList())
            {
                outline.GetParent()?.RemoveChild(outline);
                outline.QueueFree();
            }
        }
        store.Clear();
    }

    private static IEnumerable<MeshInstance3D> FindOutlines(Node node, string name)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D outline && outline.Name == name)
                yield return outline;
            else
            {
                foreach (var deeper in FindOutlines(child, name))
                    yield return deeper;
            }
        }
    }

    /// <summary>
    /// Plan 412: how far the highlight's skin stands off the part's surface, in screen pixels at any distance (the shader's default is the same): enough to win the depth test against the
    /// part itself, too little to show as a gap. The highlight is a see-through fill over the whole part, plus a soft glow toward its silhouette (plan 409's thin outline showed only at the top
    /// and bottom of a tank).
    /// </summary>
    public const float OutlinePixels = 1.0f;

    private static ShaderMaterial BuildOutlineMaterial()
    {
        var shader = new Shader
        {
            Code = @"shader_type spatial;
render_mode unshaded, cull_back, depth_draw_never, blend_mix, shadows_disabled;
uniform vec4 outline_colour : source_color = vec4(0.3, 0.86, 0.95, 1.0);
uniform float pixel_width = 1.0;
uniform float inflate = 0.08;
uniform float fill = 0.38;
uniform float rim_strength = 0.4;
uniform float rim_power = 2.2;
void vertex() {
    vec3 n = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    vec4 world = MODEL_MATRIX * vec4(VERTEX, 1.0);
    float dist = length(world.xyz - CAMERA_POSITION_WORLD);
    float per_pixel = 2.0 * dist / (PROJECTION_MATRIX[1][1] * VIEWPORT_SIZE.y);
    world.xyz += n * (inflate + per_pixel * pixel_width);
    POSITION = PROJECTION_MATRIX * VIEW_MATRIX * world;
}
void fragment() {
    float facing = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float rim = pow(1.0 - facing, rim_power);
    ALBEDO = outline_colour.rgb;
    ALPHA = clamp((fill + rim * rim_strength) * outline_colour.a, 0.0, 0.85);
}
",
        };
        return new ShaderMaterial { Shader = shader };
    }

    private void Overlay(int index, Material? material)
    {
        foreach (var mesh in MeshesOf(index))
            mesh.MaterialOverlay = material;
    }

    /// <summary>The ghost holders now shown.</summary>
    public IReadOnlyList<Node3D> Ghosts => _ghosts;

    /// <summary>The floor's height in the Godot world (the plain floor's; with the interior the room's floor is at 0).</summary>
    public double FloorHeight => _floor.Position.Y;

    /// <summary>The building interior, or null before it was added.</summary>
    public EditorInterior? Interior { get; private set; }

    /// <summary>
    /// Adds the building interior (plan 276). Its floor replaces the plain one and its own lights replace the scene's stand-in directional light (which would shine through
    /// the walls); the assembly origin moves to the build volume's centre height. The draft is drawn again at the new origin.
    /// </summary>
    public void UseInterior(EditorInterior interior, EditorInteriorPlan plan, EditorAssemblyDraft draft)
    {
        Interior = interior;
        _floor.Visible = false;
        if (interior.Lights.Count > 0)
            _sun.Visible = false;
        Camera.UseInteriorAmbient();
        Frames.SetOriginHeight(plan.AnchorY);
        Rebuild(draft);
    }

    /// <summary>Poses every placed holder again from the draft's stored poses (the same entries in the same order: a gizmo drag moved some of them) and keeps the plain floor under the lowest part.</summary>
    public void RefreshPoses(EditorAssemblyDraft draft)
    {
        var entries = draft.Entries;
        for (var i = 0; i < entries.Count && i < _holders.Count; i++)
            _holders[i].Transform = Frames.PartTransform(entries[i].AssemblyPose, entries[i].MirrorAxis);
        RayEpoch++;
        _placedLowest = LowestPoint();
        PlaceFloor(_placedLowest);
        UnfoldClamps();
    }

    /// <summary>
    /// Plan 485: draws the shell of the placed part at an index again (null: the bare ring) without rebuilding the craft. The fairing build mode calls it after each section, and a variant
    /// change reaches the panels through the ordinary rebuild.
    /// </summary>
    public void SetFairingShell(int index, string partName, FairingShell? shell, string? variantName)
    {
        if (HolderAt(index) is not { } holder)
            return;
        _models.SetFairing(holder, partName, shell, variantName);
        // Plan 1719: a new shell keeps the editor's view of it (spread open, see-through while hovered).
        if (index < _entryIds.Count && _expanded.Contains(_entryIds[index]))
            FairingShellNodes.Of(holder)?.Expand(true);
        if (index == _seeThrough)
            FadeGeometry(holder, SeeThroughTransparency);
        RayEpoch++;
    }

    /// <summary>Plan 1719: the placed part (draft index) the pointer is over and that is drawn see-through, or -1.</summary>
    public int SeeThroughIndex => _seeThrough;

    /// <summary>
    /// Plan 1719: draws the placed fairing or cargo bay at <paramref name="index"/> see-through (its shell and walls fade, the parts inside show), and puts the one
    /// drawn so before back to its rest. -1 puts the last one back. Only the transparency of the part's own geometry changes; no ray result does.
    /// </summary>
    public void SetSeeThrough(int index)
    {
        if (index == _seeThrough)
            return;
        if (_seeThrough >= 0 && _seeThrough < _holders.Count)
            FadeGeometry(_holders[_seeThrough], _seeThrough < _restTransparency.Count ? _restTransparency[_seeThrough] : 0f);
        _seeThrough = -1;
        if (index >= 0 && index < _holders.Count)
        {
            _seeThrough = index;
            FadeGeometry(_holders[index], SeeThroughTransparency);
        }
    }

    /// <summary>Plan 1719: whether the editor shows the fairing of an entry spread open.</summary>
    public bool IsFairingExpanded(string entryId) => _expanded.Contains(entryId);

    /// <summary>
    /// Plan 1719: spreads the fairing of an entry open (or folds it again) in the editor. Only the view changes: the draft, the shell and the launch are not touched.
    /// </summary>
    public void SetFairingExpanded(string entryId, bool expanded)
    {
        if (expanded ? !_expanded.Add(entryId) : !_expanded.Remove(entryId))
            return;
        var index = _entryIds.IndexOf(entryId);
        if (index >= 0 && HolderAt(index) is { } holder)
            FairingShellNodes.Of(holder)?.Expand(expanded);
        RayEpoch++;
    }

    /// <summary>Plan 1719: sets the transparency of every geometry under a placed part (the blue overlay of a parked part is left as it is).</summary>
    private static void FadeGeometry(Node node, float transparency)
    {
        if (node is GeometryInstance3D geometry)
            geometry.Transparency = transparency;
        foreach (var child in node.GetChildren())
            FadeGeometry(child, transparency);
    }

    /// <summary>Plan 485: the translucent next-section shape of the fairing build mode on the placed part at an index (null: none).</summary>
    public void SetFairingPreview(int index, FairingSection? from, FairingSection? to)
    {
        if (HolderAt(index) is not { } holder)
            return;
        _models.SetFairingPreview(holder, from, to);
    }

    /// <summary>The height of the ground the launch clamps stand on in the Godot world: the building's floor (0 once the interior is up), else the plain floor.</summary>
    public double GroundHeight => Interior is not null ? 0.0 : _floor.Position.Y + FloorClearance;

    /// <summary>
    /// Plan 378: every launch clamp's tower is unfolded from its head down to the floor under it, by the flight head's own <see cref="LaunchClampNodes.Unfold"/> (the shared
    /// <c>LaunchClampRule</c>), with radial up the editor's up and the ground the floor plane. Safe to repeat: the unfold starts from the nodes' current global pose.
    /// </summary>
    public void UnfoldClamps()
    {
        if (!IsInsideTree())
            return;
        var ground = GroundHeight;
        foreach (var clamp in _clamps)
            clamp?.Unfold(Vector3.Up, (origin, direction) => direction.Y < -1e-6f ? new Vector3(origin.X, (float)ground, origin.Z) : null);
    }

    /// <summary>The clamp nodes of the placed part at an index (null for a part that is not a clamp).</summary>
    public LaunchClampNodes? ClampAt(int index) => index >= 0 && index < _clamps.Count ? _clamps[index] : null;

    /// <summary>Plan 1763: the model objects the editor part's modules have turned off (the provider's editor craft), comma separated; null when none.</summary>
    private static string? HiddenObjectsOf(string entryId) =>
        Periapsis.Sim.World.ExternalModules.Provider?.EditorHiddenObjects(entryId) is { Count: > 0 } names ? string.Join(",", names) : null;

    /// <summary>
    /// Plan 1789: the size factor a DLL module (TweakScale) left the part at, from its saved modules; 1 for a part no module resized (no saved modules,
    /// or none that reports a size). The answer is kept per part and node text by the provider, so a rebuild costs a lookup.
    /// </summary>
    public double SizeRatioOf(EditorAssemblyDraftEntry entry) =>
        entry.KeptModules is { Count: > 0 } kept && _models.Definition(entry.PartName) is { } definition
            && Periapsis.Sim.World.ExternalModules.PartScale(definition, kept) is { } size ? size.ScaleRatio : 1.0;

    /// <summary>Plan 1763: applies each part's hidden objects where they changed (a part whose set is the same costs one comparison).</summary>
    private void RefreshHiddenObjects()
    {
        for (var i = 0; i < _holders.Count && i < _entryIds.Count; i++)
        {
            if (_holders[i].GetChildCount() > 0 && _holders[i].GetChild(0) is Node3D clone)
                PartVisibility.ApplyModuleHiddenIfChanged(clone, HiddenObjectsOf(_entryIds[i]));
            // A mesh a module rebuilt from the parts around it (a procedural fairing side shaped around its payload): only the craft the provider holds has
            // it, so it is applied when the provider takes the craft, not from the per-definition part scale of the rebuild.
            if (Periapsis.Sim.World.ExternalModules.Provider?.EditorGeneratedMeshes(_entryIds[i]) is { Count: > 0 } shipMeshes)
                _models.ReplaceWithGeneratedMeshes(_holders[i], shipMeshes);
        }
    }

    /// <summary>
    /// Redraws every part of the draft at its stored pose. A part not connected to the root is drawn see-through (it is parked, and a launch leaves it out).
    /// The floor moves under the lowest part.
    /// </summary>
    public void Rebuild(EditorAssemblyDraft draft)
    {
        foreach (var holder in _holders)
        {
            _placed.RemoveChild(holder);
            holder.QueueFree();
        }
        _holders.Clear();
        _linked.Clear();
        _clamps.Clear();
        _servoNodes.Clear();
        _restTransparency.Clear();
        _entryIds.Clear();
        _seeThrough = -1; // plan 1719: the holders are new; the hover applies its see-through again
        PreviewActive = false;
        _highlighted.Clear();
        _selected.Clear();
        _hovered.Clear();
        Version++;
        RayEpoch++;
        var entries = draft.Entries;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var launch = entry.LaunchSettings ?? default;
            var holder = _models.Instance(entry.PartName, BottomOccupied(entries, entry.EntryId), launch.FlagShown ?? true, launch.FlagMirrored ?? false, launch.SelectedVariant, launch.Fairing,
                Periapsis.Data.Parts.B9PartSwitch.ChoicesOf(entry.KeptModules), launch.ShroudHidden ?? false, HiddenObjectsOf(entry.EntryId), SizeRatioOf(entry)); // plan 678 (the saved part switch subtypes); plan 930 (the shroud switch): the saved part switch subtypes decide which objects show
            holder.Transform = Frames.PartTransform(entry.AssemblyPose, entry.MirrorAxis);
            // Plan 1868: a part whose DLL module generates its mesh (Procedural Parts' tank: the sides and ends follow its length and diameter) is drawn as
            // the module built it, not as the config's model.
            if (_models.Definition(entry.PartName) is { } generatedDefinition
                && Periapsis.Sim.World.ExternalModules.PartScale(generatedDefinition, entry.KeptModules) is { GeneratedMeshes: { Count: > 0 } generated } generatedScale)
                _models.ReplaceWithGeneratedMeshes(holder, generated, generatedScale.ModelObjects);
            // Plan 336: a fuel line or strut is drawn from its mount to the part it reaches (hidden when that part is gone).
            var linked = EditorLinkedMesh.Capture(holder, _models.Definition(entry.PartName));
            linked?.Apply(entry.LinkedMesh);
            _linked.Add(linked);
            // Plan 378: a launch clamp's tower is stretched from its head to the floor, as in flight.
            _clamps.Add(_models.Definition(entry.PartName) is { } clampDefinition ? LaunchClampNodes.Capture(holder, clampDefinition) : null);
            // Plan 432: a hinge, piston or rotation servo's own moving node.
            CaptureServo(holder, entry.PartName);
            if (linked is not null && !EditorLinkedMesh.TargetPresent(draft, entry))
                holder.Visible = false;
            var parked = !draft.IsConnectedToRoot(entry.EntryId);
            if (parked)
                SetTransparency(holder, ParkedTransparency);
            // Plan 1719: a fairing the editor shows spread open keeps its panels apart in its new holder.
            if (launch.Fairing is not null && _expanded.Contains(entry.EntryId))
                FairingShellNodes.Of(holder)?.Expand(true);
            _restTransparency.Add(parked ? ParkedTransparency : 0f);
            _entryIds.Add(entry.EntryId);
            _placed.AddChild(holder);
            _holders.Add(holder);
        }
        // Plan 332: the deploy animations, each part straight in its chosen state.
        _deploy.Rebuild(draft, _holders);
        RefreshServos(draft); // plan 432: each servo's own node at the draft's coordinate
        _placedLowest = LowestPoint();
        PlaceFloor(_placedLowest);
        UnfoldClamps();
    }

    /// <summary>Paints a flag on every flag decal of the placed parts (plan 350: the craft's flag changed).</summary>
    public void RefreshFlags(EditorAssemblyDraft draft, string url)
    {
        for (var i = 0; i < _holders.Count && i < draft.Entries.Count; i++)
        {
            var settings = draft.Entries[i].LaunchSettings ?? default;
            _models.RepaintFlag(_holders[i], url, settings.FlagShown ?? true, settings.FlagMirrored ?? false);
        }
    }

    /// <summary>Whether something is stack-mounted under the entry (the shroud rule).</summary>
    private static bool BottomOccupied(IReadOnlyList<EditorAssemblyDraftEntry> entries, string entryId)
    {
        foreach (var e in entries)
        {
            if (e.ParentEntryId == entryId && e.ParentNodeKey == "node_stack_bottom")
                return true;
        }
        return false;
    }

    /// <summary>
    /// Plan 417: the box round the placed parts' meshes in metres (Godot world: x across, y up, z along), the craft's size for the launch pad's and the runway's limits. A clamp's tower and
    /// anchor reach to the floor and are left out (<c>[H]</c>: the original's measure is not known). Null with no placed part.
    /// </summary>
    public Aabb? CraftBounds()
    {
        Aabb? total = null;
        for (var i = 0; i < _holders.Count; i++)
        {
            if (i < _clamps.Count && _clamps[i] is not null)
                continue; // plan 1514: a launch clamp part is left out of the size readout and the size limits altogether
            foreach (var mesh in EditorPartModels.Meshes(_holders[i]))
            {
                var box = mesh.GlobalTransform * mesh.Mesh.GetAabb();
                total = total is { } t ? t.Merge(box) : box;
            }
        }
        return total;
    }

    /// <summary>Every visible mesh of every placed part (what a ray can hit), in the draft's order.</summary>
    public IEnumerable<MeshInstance3D> PlacedMeshes()
    {
        foreach (var holder in _holders)
        {
            foreach (var mesh in EditorPartModels.Meshes(holder))
                yield return mesh;
        }
    }

    /// <summary>Every visible mesh of the placed parts for which <paramref name="include"/> is true (called with the part's index in the draft's order).</summary>
    public IEnumerable<MeshInstance3D> PlacedMeshes(Func<int, bool> include)
    {
        for (var i = 0; i < _holders.Count; i++)
        {
            if (!include(i))
                continue;
            foreach (var mesh in CachedMeshesOf(i))
                yield return mesh;
        }
    }

    /// <summary>The visible meshes of the placed part at an index.</summary>
    public IEnumerable<MeshInstance3D> MeshesOf(int index) =>
        HolderAt(index) is { } holder ? EditorPartModels.Meshes(holder) : Array.Empty<MeshInstance3D>();

    /// <summary>The index of the placed part whose model contains <paramref name="node"/>, or -1.</summary>
    public int PartIndexOf(Node? node)
    {
        while (node is not null && !ReferenceEquals(node, _placed))
        {
            if (node.GetParent() is { } parent && ReferenceEquals(parent, _placed))
                return node is Node3D holder ? _holders.IndexOf(holder) : -1;
            node = node.GetParent();
        }
        return -1;
    }

    /// <summary>Hides or shows the placed part at an index (the harness hides an occluder).</summary>
    public void Hide(int index, bool hidden)
    {
        if (HolderAt(index) is { } holder)
            holder.Visible = !hidden;
        RayEpoch++;
    }

    /// <summary>Shows the ghost: one holder per entry of <paramref name="parts"/>, posed in the assembly frame (the first is the part in hand).</summary>
    public void SetGhost(IReadOnlyList<(string Part, Pose Pose)> parts, IReadOnlyList<double?>? deploy = null, IReadOnlyList<int>? flips = null, IReadOnlyList<double>? sizes = null,
        IReadOnlyList<IReadOnlyList<Periapsis.Data.Config.ConfigNode>?>? kept = null)
    {
        _rigidKey = null;
        _ghostPivot.Transform = Transform3D.Identity;
        while (_ghosts.Count > parts.Count)
        {
            var last = _ghosts[^1];
            _ghosts.RemoveAt(_ghosts.Count - 1);
            _ghostKept.RemoveAt(_ghostKept.Count - 1);
            _ghostPivot.RemoveChild(last);
            last.QueueFree();
        }
        for (var i = 0; i < parts.Count; i++)
        {
            var flip = flips is not null && i < flips.Count ? flips[i] : -1; // plan 638: a Radial twin is drawn flipped
            // Plan 1804: a picked-up part is drawn at the size its modules gave it (TweakScale), so the ghost keeps the size the draft entry has.
            var size = sizes is not null && i < sizes.Count ? sizes[i] : 1.0;
            // Plan 2182: the picked-up entry's kept module nodes, as the placed part gets them (a procedural part's size and meshes come from them).
            var nodes = kept is not null && i < kept.Count ? kept[i] : null;
            if (i < _ghosts.Count && (string)_ghosts[i].GetMeta("part") == parts[i].Part && Math.Abs(_ghosts[i].GetMeta("size", 1.0).AsDouble() - size) < 1e-9
                && ReferenceEquals(_ghostKept[i], nodes))
            {
                _ghosts[i].Transform = Frames.PartTransform(parts[i].Pose, flip);
                continue;
            }
            var holder = _models.Instance(parts[i].Part, bottomOccupied: false, sizeRatio: size);
            holder.SetMeta("size", size);
            // Plan 2110: a part whose DLL module generates its mesh (Procedural Parts) is drawn in hand as the module builds it, as a placed one is
            // (the config's model is another height: the decoupler was drawn 1 m tall in hand and 0.2 m once placed). Plan 2182: built from the picked-up entry's nodes.
            if (_models.Definition(parts[i].Part) is { } handDefinition
                && Periapsis.Sim.World.ExternalModules.PartScale(handDefinition, nodes) is { GeneratedMeshes: { Count: > 0 } handMeshes } handScale)
                _models.ReplaceWithGeneratedMeshes(holder, handMeshes, handScale.ModelObjects);
            SetTransparency(holder, GhostTransparency);
            holder.Transform = Frames.PartTransform(parts[i].Pose, flip);
            // Plan 557: a picked-up part keeps its launch choice: an open service bay stays open in the hand and what is inside it is seen.
            if (deploy is not null && i < deploy.Count && deploy[i] is { } fraction && _models.Definition(parts[i].Part) is { } ghostDefinition
                && holder.GetChildCount() > 0 && holder.GetChild(0) is Node3D ghostClone
                && DeployNodes.Capture(ghostClone, ghostDefinition, _models.Extract(parts[i].Part), 0.0) is { } ghostNodes)
                ghostNodes.Apply(fraction, null, 0.0);
            if (i < _ghosts.Count)
            {
                _ghostPivot.RemoveChild(_ghosts[i]);
                _ghosts[i].QueueFree();
                _ghosts[i] = holder;
                _ghostKept[i] = nodes;
            }
            else
            {
                _ghosts.Add(holder);
                _ghostKept.Add(nodes);
            }
            _ghostPivot.AddChild(holder);
        }
        FloorUnderGhost();
    }

    private object? _rigidKey;
    private Transform3D _rigidBase;
    private Vector3[] _rigidCorners = Array.Empty<Vector3>();

    /// <summary>Plan 409: true when the ghost on show is the whole craft in hand under <paramref name="key"/> (the grip), laid out once and moved as one piece since.</summary>
    public bool HasRigidGhost(object key) => ReferenceEquals(_rigidKey, key) && _ghosts.Count > 0;

    /// <summary>
    /// Plan 409: shows the ghost as <see cref="SetGhost"/> does and remembers it as a rigid body under <paramref name="key"/> with its root at <paramref name="root"/>: later <see cref="MoveRigidGhost"/> calls
    /// move the pivot only, and the box of the ghost (the hall clamp, the floor) is worked out from the corners of every mesh box taken once, not from every mesh each frame (600 parts: 50 ms a frame).
    /// </summary>
    public void SetGhostRigid(IReadOnlyList<(string Part, Pose Pose)> parts, object key, Pose root, IReadOnlyList<double?>? deploy = null, IReadOnlyList<double>? sizes = null,
        IReadOnlyList<IReadOnlyList<Periapsis.Data.Config.ConfigNode>?>? kept = null)
    {
        SetGhost(parts, deploy, sizes: sizes, kept: kept);
        _rigidBase = Frames.PartTransform(root);
        var corners = new List<Vector3>();
        foreach (var ghost in _ghosts)
        {
            foreach (var mesh in EditorPartModels.Meshes(ghost))
            {
                var box = mesh.Mesh.GetAabb();
                var to = mesh.GlobalTransform;
                for (var c = 0; c < 8; c++)
                    corners.Add(to * new Vector3(box.Position.X + ((c & 1) != 0 ? box.Size.X : 0f), box.Position.Y + ((c & 2) != 0 ? box.Size.Y : 0f), box.Position.Z + ((c & 4) != 0 ? box.Size.Z : 0f)));
            }
        }
        _rigidCorners = corners.ToArray();
        _rigidKey = key;
    }

    /// <summary>Plan 409: moves the whole rigid ghost so its root is at <paramref name="root"/>: one transform written to the pivot.</summary>
    public void MoveRigidGhost(Pose root)
    {
        _ghostPivot.Transform = Frames.PartTransform(root) * _rigidBase.AffineInverse();
        FloorUnderGhost();
    }

    private Transform3D RigidWorld()
    {
        var parent = _ghostRoot.GlobalTransform;
        return parent * _ghostPivot.Transform * parent.AffineInverse();
    }

    private Aabb? RigidBounds()
    {
        if (_rigidCorners.Length == 0)
            return null;
        var m = RigidWorld();
        var first = m * _rigidCorners[0];
        var lo = first;
        var hi = first;
        for (var i = 1; i < _rigidCorners.Length; i++)
        {
            var p = m * _rigidCorners[i];
            lo = new Vector3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z));
            hi = new Vector3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z));
        }
        return new Aabb(lo, hi - lo);
    }

    /// <summary>
    /// Plan 393: the Godot-world box the hall allows a craft to be in, from the room's bounds (<see cref="EditorInteriorPlan"/>: the room frame is centred on the build axis with the floor at 0, and
    /// the interior is mirrored in X like every Unity-authored model). Null before the room is up. The floor is the lower bound of Y: <see cref="GroundHeight"/> plus the clearance.
    /// </summary>
    public Aabb? HallBounds()
    {
        if (Interior?.Plan is not { HasRoom: true } plan)
            return null;
        var min = new Vector3(-(float)(plan.RoomMax.X + plan.OffsetX), (float)(plan.RoomMin.Y + plan.OffsetY), (float)(plan.RoomMin.Z + plan.OffsetZ));
        var max = new Vector3(-(float)(plan.RoomMin.X + plan.OffsetX), (float)(plan.RoomMax.Y + plan.OffsetY), (float)(plan.RoomMax.Z + plan.OffsetZ));
        // Plan 2340: a mod's widened build space scales the hall about its floor's centre (the floor stays where it is).
        var scale = HallScale;
        if (!scale.IsEqualApprox(Vector3.One))
        {
            var centreX = (min.X + max.X) * 0.5f;
            var centreZ = (min.Z + max.Z) * 0.5f;
            var half = (max - min) * 0.5f;
            min = new Vector3(centreX - half.X * scale.X, min.Y, centreZ - half.Z * scale.Z);
            max = new Vector3(centreX + half.X * scale.X, min.Y + half.Y * 2f * scale.Y, centreZ + half.Z * scale.Z);
        }
        return new Aabb(min, max - min);
    }

    /// <summary>Plan 2340: the factors a mod widened the build space by (across, up, along); one when no mod changed it. <see cref="HallBounds"/> applies them.</summary>
    public Vector3 HallScale { get; set; } = Vector3.One;

    /// <summary>The Godot-world box round every ghost mesh (the part in hand with its branch), or null with no ghost.</summary>
    public Aabb? GhostBounds()
    {
        if (_rigidKey is not null)
            return RigidBounds();
        Aabb? total = null;
        foreach (var ghost in _ghosts)
        {
            foreach (var mesh in EditorPartModels.Meshes(ghost))
            {
                var box = mesh.GlobalTransform * mesh.Mesh.GetAabb();
                total = total is { } t ? t.Merge(box) : box;
            }
        }
        return total;
    }

    /// <summary>Removes the ghost.</summary>
    public void ClearGhost() => SetGhost(Array.Empty<(string, Pose)>());

    /// <summary>The floor goes under the lowest of the placed parts and the ghost, so a part in hand is never below it.</summary>
    private void FloorUnderGhost()
    {
        var lowest = _placedLowest;
        if (_rigidKey is not null)
        {
            if (RigidBounds() is { } rigid)
                lowest = Math.Min(lowest, rigid.Position.Y);
            PlaceFloor(lowest);
            return;
        }
        foreach (var ghost in _ghosts)
        {
            foreach (var mesh in EditorPartModels.Meshes(ghost))
            {
                var box = mesh.GlobalTransform * mesh.Mesh.GetAabb();
                lowest = Math.Min(lowest, box.Position.Y);
            }
        }
        PlaceFloor(lowest);
    }

    /// <summary>The in-hand part's own holder (the first ghost), or null.</summary>
    public Node3D? InHandHolder => _ghosts.Count > 0 ? _ghosts[0] : null;

    /// <summary>
    /// True when <paramref name="node"/> is part of the ghost (the part in hand, its picked-up branch or a symmetry copy of either). A ghost is never a hit-test target
    /// and never a parent for a snap (plan 319).
    /// </summary>
    public bool IsGhost(Node? node)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, _ghostRoot))
                return true;
            node = node.GetParent();
        }
        return false;
    }

    /// <summary>The attach-node markers now shown, in the order they were set (assembly-frame positions, their kind).</summary>
    public IReadOnlyList<NodeMarker> NodeMarkers => _nodeInfo;

    /// <summary>The Godot world position of the shown marker at an index in <see cref="NodeMarkers"/>.</summary>
    public Vector3 NodeMarkerWorld(int index) => _nodeMarkers[index].GlobalPosition;

    /// <summary>The apparent radius of a node marker as a fraction of the camera's distance to it (so it reads the same at any zoom), and its radius in pixels at 900 px height is about 6 (8 for a compatible one).</summary>
    public const float NodeMarkerSizeFraction = 0.0065f;

    /// <summary>
    /// Shows one marker per entry of <paramref name="markers"/> (an empty list hides them all): unshaded spheres drawn over everything, scaled by the camera's distance
    /// so they are the same size on screen at any zoom. Colours are the kit's: the compatible ones green, a free node of a placed part dim, the held part's own nodes
    /// the accent.
    /// </summary>
    public void SetNodeMarkers(IReadOnlyList<NodeMarker> markers)
    {
        while (_nodeMarkers.Count > markers.Count)
        {
            var last = _nodeMarkers[^1];
            _nodeMarkers.RemoveAt(_nodeMarkers.Count - 1);
            _nodeRoot.RemoveChild(last);
            last.QueueFree();
        }
        while (_nodeMarkers.Count < markers.Count)
        {
            var marker = new MeshInstance3D
            {
                Name = "NodeMarker" + _nodeMarkers.Count,
                Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 12, Rings = 6 },
                Layers = EditorPartModels.EditorLayer,
            };
            _nodeMarkers.Add(marker);
            _nodeRoot.AddChild(marker);
        }
        _nodeInfo.Clear();
        var camera = Camera.GlobalPosition;
        for (var i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            _nodeInfo.Add(m);
            var marker = _nodeMarkers[i];
            marker.Position = Frames.ToGodot(m.Position);
            var scale = Math.Max(0.004f, (float)(marker.Position.DistanceTo(camera)) * NodeMarkerSizeFraction * (m.Compatible ? 1.35f : 1f));
            marker.Scale = new Vector3(scale, scale, scale);
            marker.MaterialOverride = NodeMaterial(m);
        }
    }

    /// <summary>The world radius of the shown marker at an index, in metres.</summary>
    public float NodeMarkerRadius(int index) => (float)_nodeMarkers[index].Scale.X;

    private StandardMaterial3D NodeMaterial(NodeMarker marker)
    {
        var colour = marker.Compatible ? UiTheme.Good : marker.Held ? UiTheme.Accent : UiTheme.TextDim;
        if (!_nodeMaterials.TryGetValue(colour, out var material))
        {
            // Alpha pass (opaque alpha) with a high priority, so the markers are drawn after the see-through ghost and never sit under it.
            material = new StandardMaterial3D
            {
                AlbedoColor = colour, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 20,
            };
            _nodeMaterials[colour] = material;
        }
        return material;
    }

    /// <summary>Shows the attach marker at an assembly-frame point (the node the part will mate at), or hides it.</summary>
    public void SetMarker(Vec3? point)
    {
        _marker.Visible = point is not null;
        if (point is { } p)
            _marker.Position = Frames.ToGodot(p);
    }

    /// <summary>The marker's world position when it is shown, or null.</summary>
    public Vector3? MarkerPosition => _marker.Visible ? _marker.Position : null;

    /// <summary>The lowest point of the placed parts' boxes in the Godot world (0 with none).</summary>
    private double LowestPoint()
    {
        var lowest = double.PositiveInfinity;
        foreach (var mesh in PlacedMeshes())
        {
            // A clamp's tower and anchor reach down to the floor (plan 378): the floor is not set by them.
            if (IsClampPiece(mesh))
                continue;
            var box = mesh.GlobalTransform * mesh.Mesh.GetAabb();
            lowest = Math.Min(lowest, box.Position.Y);
        }
        return double.IsPositiveInfinity(lowest) ? Frames.Origin.Y - OriginHeightMetres : lowest;
    }

    private bool IsClampPiece(Node mesh)
    {
        foreach (var clamp in _clamps)
        {
            if (clamp is null)
                continue;
            for (var n = mesh; n is not null; n = n.GetParent())
            {
                if (ReferenceEquals(n, clamp.Truss) || ReferenceEquals(n, clamp.Anchor))
                    return true;
            }
        }
        return false;
    }

    private void PlaceFloor(double lowest)
    {
        var at = new Vector3(0, (float)(lowest - FloorClearance), 0);
        if (_floor.Position != at)
            _floor.Position = at;
    }

    /// <summary>Plan 335: the light blue wash laid over a ghost (a see-through part: the part in hand and every part not connected to the root). Lit parts under it keep their own shading.</summary>
    private static readonly StandardMaterial3D GhostTint = new()
    {
        AlbedoColor = new Color(0.45f, 0.75f, 1f, 0.16f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
    };

    internal static void SetTransparency(Node node, float transparency)
    {
        if (node is GeometryInstance3D geometry)
        {
            geometry.Transparency = transparency;
            if (node is MeshInstance3D)
                geometry.MaterialOverlay = GhostTint;
        }
        foreach (var child in node.GetChildren())
            SetTransparency(child, transparency);
    }
}

/// <summary>One attach-node marker (plan 319): where it is in the assembly frame, whether it is a node of the part in hand, and whether the held part can mate there.</summary>
public readonly record struct NodeMarker(Vec3 Position, bool Held, bool Compatible);
