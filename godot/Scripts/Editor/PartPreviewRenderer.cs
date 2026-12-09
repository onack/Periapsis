// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Periapsis.Data.Scene;

namespace Periapsis.GodotHead;

/// <summary>
/// Renders the small catalogue pictures of the vessel editor's parts (plan 317), at run time and in memory only: each part's model (the same template the editor places, built from the
/// install's <c>.mu</c>) is put on a stage in an off-screen <see cref="SubViewport"/> with a world of its own, framed by its bounds from one fixed three-quarter direction under a key light,
/// and the picture is read back into an <see cref="ImageTexture"/>. Nothing is written to disk (the install's content is never copied into the repository or anywhere else), so there is no cache
/// across sessions: a part's first request in a session pays its render, later ones are free.
/// <para>Requests are lazy and budgeted: <see cref="Request"/> replaces the queue with what the panel shows now; each frame a few stages (the pool) are set up while the frame's time budget
/// lasts (at least one), and read back on the next frame, so the editor stays responsive while pictures arrive.</para>
/// </summary>
public sealed partial class PartPreviewRenderer : Node
{
    /// <summary>The picture's edge in pixels.</summary>
    public const int Size = 160;

    private const double StrayMetres = 30.0;
    private const int PoolSize = 4;
    private const double BudgetMilliseconds = 5.0;

    /// <summary>
    /// Plan 1505: the time one frame may spend setting up stages after the first one, in milliseconds. 5 in play; the editor raises it while its loading screen is up (the pictures of the first page
    /// were drawn one a frame, a frame being 17 to 33 ms for a few ms of work) and puts it back when the first frame is ready.
    /// </summary>
    public double BudgetMs { get; set; } = BudgetMilliseconds;
    private const float ThreeQuarterYaw = 0.7f;
    private static readonly Vector3 ViewDirection = new Vector3(0.8f, 0.55f, 1.0f).Normalized();

    private sealed class Slot
    {
        public SubViewport Viewport = null!;
        public Node3D Stage = null!;
        public Camera3D Camera = null!;
        public string? Part;
    }

    private readonly EditorPartModels _models;
    private readonly Dictionary<string, ImageTexture> _done = new(StringComparer.Ordinal);
    private readonly List<string> _queue = new();
    private readonly List<Slot> _slots = new();

    public PartPreviewRenderer(EditorPartModels models)
    {
        _models = models;
        Name = "PartPreviews";
    }

    /// <summary>Raised on the main thread with the name of a part whose picture is ready.</summary>
    public new event Action<string>? Ready;

    /// <summary>Parts waiting to be rendered or being rendered now.</summary>
    public int Pending
    {
        get
        {
            var inFlight = 0;
            foreach (var slot in _slots)
                if (slot.Part is not null)
                    inFlight++;
            return _queue.Count + inFlight;
        }
    }

    /// <summary>Pictures rendered so far.</summary>
    public int Rendered => _done.Count;

    /// <summary>The longest time one frame spent setting up stages (model builds included), in milliseconds, since the last <see cref="ResetStats"/>.</summary>
    public double MaxSetupMilliseconds { get; private set; }

    /// <summary>Clears <see cref="MaxSetupMilliseconds"/>.</summary>
    public void ResetStats()
    {
        MaxSetupMilliseconds = 0;
        SetupSamples.Clear();
    }

    /// <summary>The set-up time of each frame that set up at least one stage, in milliseconds (the harness reads the distribution).</summary>
    public List<double> SetupSamples { get; } = new();

    /// <summary>The picture of a part, or null while it is not rendered.</summary>
    public ImageTexture? Get(string partName) => _done.GetValueOrDefault(partName);

    /// <summary>
    /// Plan 2198: asks for one part's picture without dropping what the panel asked for (a mod's item icon asks while the catalogue is open). Asked again by
    /// the caller each frame until it is rendered, because a <see cref="Request"/> drops the queue; a part with no model is not asked for.
    /// </summary>
    public void Ensure(string partName)
    {
        if (_done.ContainsKey(partName) || _unmodelled.Contains(partName) || InFlight(partName) || _queue.Contains(partName))
            return;
        _queue.Add(partName);
    }

    private readonly HashSet<string> _unmodelled = new(StringComparer.Ordinal);

    /// <summary>Asks for the pictures of these parts, in this order, and drops what was asked for before and is not rendered yet (what the panel shows changed).</summary>
    public void Request(IEnumerable<string> partNames)
    {
        _queue.Clear();
        foreach (var name in partNames)
            if (!_done.ContainsKey(name) && !InFlight(name))
                _queue.Add(name);
    }

    private bool InFlight(string name)
    {
        foreach (var slot in _slots)
            if (slot.Part == name)
                return true;
        return false;
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        for (var i = 0; i < PoolSize; i++)
            _slots.Add(MakeSlot(i));
    }

    private Slot MakeSlot(int index)
    {
        var viewport = new SubViewport
        {
            Name = "Preview" + index,
            Size = new Vector2I(Size, Size),
            OwnWorld3D = true,
            TransparentBg = true,
            Msaa3D = Viewport.Msaa.Msaa2X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            RenderTargetClearMode = SubViewport.ClearMode.Always,
        };
        var stage = new Node3D { Name = "Stage" };
        viewport.AddChild(stage);
        var environment = new Godot.Environment
        {
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.62f, 0.68f, 0.78f),
            AmbientLightEnergy = 0.9f,
        };
        var camera = new Camera3D { Name = "Camera", Projection = Camera3D.ProjectionType.Orthogonal, Size = 2f, Environment = environment, Current = true };
        viewport.AddChild(camera);
        var key = new DirectionalLight3D { Name = "Key", LightEnergy = 1.25f, ShadowEnabled = false };
        viewport.AddChild(key);
        key.LookAtFromPosition(new Vector3(-2.5f, 4f, 3f), Vector3.Zero, Vector3.Up);
        var fill = new DirectionalLight3D { Name = "Fill", LightEnergy = 0.35f, LightColor = new Color(0.75f, 0.85f, 1f), ShadowEnabled = false };
        viewport.AddChild(fill);
        fill.LookAtFromPosition(new Vector3(3f, -1f, -2f), Vector3.Zero, Vector3.Up);
        AddChild(viewport);
        return new Slot { Viewport = viewport, Stage = stage, Camera = camera };
    }

    public override void _Process(double delta)
    {
        // Pictures set up on the previous frame are drawn now.
        foreach (var slot in _slots)
        {
            if (slot.Part is null)
                continue;
            var name = slot.Part;
            slot.Part = null;
            foreach (var child in slot.Stage.GetChildren())
            {
                slot.Stage.RemoveChild(child);
                child.QueueFree();
            }
            var image = slot.Viewport.GetTexture().GetImage();
            if (image is null || image.IsEmpty())
                continue;
            _done[name] = ImageTexture.CreateFromImage(image);
            Ready?.Invoke(name);
        }

        if (_queue.Count == 0)
            return;
        var clock = Stopwatch.StartNew();
        foreach (var slot in _slots)
        {
            if (_queue.Count == 0 || (slot != _slots[0] && clock.Elapsed.TotalMilliseconds > BudgetMs))
                break;
            var name = _queue[0];
            _queue.RemoveAt(0);
            if (_done.ContainsKey(name))
                continue;
            if (!SetUp(slot, name))
            {
                _unmodelled.Add(name); // plan 2198: Ensure does not ask again
                continue;
            }
            slot.Part = name;
        }
        MaxSetupMilliseconds = Math.Max(MaxSetupMilliseconds, clock.Elapsed.TotalMilliseconds);
        SetupSamples.Add(clock.Elapsed.TotalMilliseconds);
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return sorted[sorted.Length / 2];
    }

    private static readonly EditorFrames SphFrames = new(EditorFacility.SPH, Vector3.Zero);

    /// <summary>
    /// The pose a part has on the stage (plan 353): upright, as above (an identity-rotation pose in the assembly building), except for a part that lies nose forward
    /// (<see cref="Periapsis.Sim.Presentation.PartPreviewRules.LiesNoseForward"/>, the cockpits), which gets the pose the spaceplane hangar draws it in, along the build axis with its roof up.
    /// </summary>
    public static Transform3D HolderTransform(Periapsis.Data.Parts.PartDefinition? part) =>
        part is not null && Periapsis.Sim.Presentation.PartPreviewRules.LiesNoseForward(part)
            ? SphFrames.PartTransform(Periapsis.Sim.Math.Pose.Identity)
            : new Transform3D(GodotFrames.SimBasis.Inverse(), Vector3.Zero);

    /// <summary>
    /// Plan 490: the picture of a surface-mounted part (a radial parachute, an RCS block, a light) turned about the vertical so the side that faces away from the hull it mounts on
    /// (<see cref="Periapsis.Sim.Presentation.PartPreviewRules.OutwardDirection"/>) faces the camera; it showed the side against the hull. A part whose outward side is vertical is left as it stands.
    /// </summary>
    public static Transform3D TurnedToFaceCamera(Transform3D upright, Periapsis.Data.Parts.PartDefinition? part, Node3D holder)
    {
        if (part is null || Periapsis.Sim.Presentation.PartPreviewRules.LiesNoseForward(part) || EditorPartModels.MeshBoundsLocal(holder) is not { } bounds)
            return upright;
        if (Periapsis.Sim.Presentation.PartPreviewRules.OutwardDirection(part, bounds.Centre, bounds.Size) is not { } outward)
            return TurnedOffFlatFace(upright, bounds.Size);
        var stageOutward = upright.Basis * GodotFrames.ModelBasis * new Vector3((float)outward.X, (float)outward.Y, (float)outward.Z);
        var flat = new Vector3(stageOutward.X, 0f, stageOutward.Z);
        if (flat.Length() < 0.5f)
            return TurnedOffFlatFace(upright, bounds.Size);
        var toCamera = new Vector3(ViewDirection.X, 0f, ViewDirection.Z).Normalized();
        flat = flat.Normalized();
        // Plan 530: not square on. Facing the camera exactly drew a wheel (a disc whose outward side is its face) as a flat circle; a quarter turn short of that is the three-quarter view.
        var yaw = Mathf.Atan2(flat.Cross(toCamera).Y, flat.Dot(toCamera)) + ThreeQuarterYaw;
        // The outer side faces the camera at a slant now, but the part's broad face can be another one (a radial parachute's slab, a drill's plate): that face is checked too.
        return TurnedOffFlatFace(new Transform3D(new Basis(Vector3.Up, yaw) * upright.Basis, upright.Origin), bounds.Size);
    }

    /// <summary>
    /// Plan 530: a part with no outer side (a flat panel, a plate-like or boxy part) stands with its flat face toward the camera when the box round its meshes is much thinner along one horizontal
    /// axis than the other (under 0.5 times): it is turned about the vertical so that face is 45 degrees off the view, whichever way is the shorter turn. Parts that already read well are left alone.
    /// </summary>
    private static Transform3D TurnedOffFlatFace(Transform3D upright, Periapsis.Sim.Math.Vec3 size)
    {
        var basis = upright.Basis * GodotFrames.ModelBasis;
        // The box round the meshes has three axes; two of them lie along the ground (a turn about the vertical keeps that), and the thinner of those is the normal of the broad face.
        var axes = new (Vector3 Direction, double Extent)[] { (basis.X, size.X), (basis.Y, size.Y), (basis.Z, size.Z) };
        var ground = axes.Where(a => Math.Abs(a.Direction.Y) < 0.5f).ToArray();
        if (ground.Length != 2)
            return upright;
        var thin = ground[0].Extent <= ground[1].Extent ? ground[0] : ground[1];
        var wide = ground[0].Extent <= ground[1].Extent ? ground[1] : ground[0];
        var flatPart = thin.Extent <= 0.6 * wide.Extent;
        var toCamera = new Vector3(ViewDirection.X, 0f, ViewDirection.Z).Normalized();
        // The broad face's normal; for a footprint that is nearly square, whichever of the two faces is nearer the camera.
        float AngleOf(Vector3 n)
        {
            var a = (float)Mathf.Atan2(n.Cross(toCamera).Y, n.Dot(toCamera));
            if (a > MathF.PI / 2) a -= MathF.PI;
            if (a < -MathF.PI / 2) a += MathF.PI;
            return a;
        }
        var angleThin = AngleOf(new Vector3((float)thin.Direction.X, 0f, (float)thin.Direction.Z).Normalized());
        var angleWide = AngleOf(new Vector3((float)wide.Direction.X, 0f, (float)wide.Direction.Z).Normalized());
        var angle = flatPart || Math.Abs(angleThin) < Math.Abs(angleWide) ? angleThin : angleWide;
        // A flat part is turned when within 57 degrees of square on and ends 63 degrees off; a boxy one only when within 20 degrees of square on, and ends 45 degrees off (a corner view).
        if (Math.Abs(angle) > (flatPart ? 1.0f : 0.35f))
            return upright;
        var target = flatPart ? 1.1f : 0.785f;
        var turn = angle >= 0 ? angle - target : angle + target;
        return new Transform3D(new Basis(Vector3.Up, turn) * upright.Basis, upright.Origin);
    }

    private bool SetUp(Slot slot, string name)
    {
        var holder = _models.Instance(name, false);
        // Plan 2110: a part whose DLL module generates its mesh (Procedural Parts) is pictured as the module builds it, as the editor draws it once placed.
        if (_models.Definition(name) is { } generatedDefinition
            && Periapsis.Sim.World.ExternalModules.PartScale(generatedDefinition, null) is { GeneratedMeshes: { Count: > 0 } generatedMeshes } generatedScale)
            _models.ReplaceWithGeneratedMeshes(holder, generatedMeshes, generatedScale.ModelObjects);
        // Plan 327: the pose the editor gives a part with an identity rotation (EditorFrames.PartTransform): the import's own frame undone, so the part stands as the editor shows it
        // (stack axis up). Without it each part was drawn in the import frame, and a pod looked at from below or the side.
        var definition = _models.Definition(name);
        holder.Transform = TurnedToFaceCamera(HolderTransform(definition), definition, holder);
        slot.Stage.AddChild(holder);
        // Each mesh's box corners in the stage. Meshes of an animated part that the clip would pose (a drill head, a deployed arm) can stand far from the body in the model's rest pose; they
        // are left out of the framing when their centre is far (more than StrayMetres) from the median centre of all the part's meshes.
        var boxes = new List<(Vector3 Centre, Vector3[] Corners)>();
        foreach (var mesh in EditorPartModels.Meshes(holder))
        {
            if (mesh.Name.ToString().StartsWith("Collider", StringComparison.OrdinalIgnoreCase))
                continue;
            var box = mesh.Mesh.GetAabb();
            var cornerSet = new Vector3[8];
            for (var i = 0; i < 8; i++)
                cornerSet[i] = mesh.GlobalTransform * (box.Position + new Vector3((i & 1) != 0 ? box.Size.X : 0, (i & 2) != 0 ? box.Size.Y : 0, (i & 4) != 0 ? box.Size.Z : 0));
            boxes.Add((mesh.GlobalTransform * (box.Position + box.Size * 0.5f), cornerSet));
        }
        if (boxes.Count == 0)
        {
            slot.Stage.RemoveChild(holder);
            holder.QueueFree();
            return false;
        }
        var median = new Vector3(Median(boxes.Select(b => b.Centre.X)), Median(boxes.Select(b => b.Centre.Y)), Median(boxes.Select(b => b.Centre.Z)));
        var corners = new List<Vector3>();
        Vector3 min = default, max = default;
        var any = false;
        foreach (var (boxCentre, boxCorners) in boxes)
        {
            if ((boxCentre - median).Length() > StrayMetres)
                continue;
            foreach (var corner in boxCorners)
            {
                corners.Add(corner);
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
        var centre = (min + max) * 0.5f;
        var radius = ((max - min) * 0.5f).Length();
        slot.Camera.LookAtFromPosition(centre + ViewDirection * (radius * 2f + 1f), centre, Vector3.Up);
        // Orthographic: the picture's size is the largest extent of the bounds along the camera's right and up axes, with a margin.
        var basis = slot.Camera.GlobalTransform.Basis;
        var extent = 0.01;
        foreach (var corner in corners)
        {
            var offset = corner - centre;
            extent = Math.Max(extent, Math.Max(Math.Abs(offset.Dot(basis.X)), Math.Abs(offset.Dot(basis.Y))));
        }
        slot.Camera.Size = (float)(extent * 2.0 * 1.1);
        slot.Camera.Near = 0.05f;
        slot.Camera.Far = (float)(radius * 4.0 + 4.0);
        slot.Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        return true;
    }
}
