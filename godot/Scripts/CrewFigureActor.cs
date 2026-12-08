// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.Data.Model;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// A crew figure from the install (plan 348): the walking figure prefab of <c>sharedassets0.assets</c> (<see cref="CrewFigureReader"/>) as Godot nodes, skinned to its skeleton and played
/// by the shared clip player (<see cref="FigureAnimator"/>) under the shared clip table (<see cref="CrewAnimationController"/>). The node tree is the prefab's own (237 nodes for the male figure,
/// 242 for the female): the bones are plain <see cref="Node3D"/>s, the clips set their local transforms every frame, and the meshes follow. A mesh bound to one bone is a child of that bone with the
/// bind pose as its transform (a rigid part: helmet, backpack, eyes); the three bound to several (body, neck ring, head) are skinned on the CPU by <see cref="SkinNodes"/>.
/// The figure is built in the model axes the part models use (<see cref="GodotFrames.ModelNodeTransform"/>), so it sits under a vessel root like any part model: +Y up and +Z facing in the model's own numbers.
/// </summary>
public sealed partial class CrewFigureActor : Node3D
{
    /// <summary>The node's name under the part holder (the project-authored stand-in used the same).</summary>
    public const string ActorName = "CrewFigure";

    /// <summary>Env <c>PERIAPSIS_CREW_SHOW_ALL=1</c>: nothing is hidden, so the pack and parachute variants can be told apart (diagnostic).</summary>
    public const string ShowAllVariable = "PERIAPSIS_CREW_SHOW_ALL";

    private CrewFigureModel _model = null!;
    private FigureAnimator _animator = null!;
    private FigurePose _pose = null!;
    private Node3D[] _nodes = Array.Empty<Node3D>();
    private SkinNodes? _skin;
    private CrewAnimationController _controller = null!;
    private bool _female;
    private Dictionary<string, Node3D> _byName = new(StringComparer.Ordinal);

    // Plan 403: the nodes of the head (its meshes and the rigid ones hung from the head bones), hidden while this figure is the one the first-person camera looks out of.
    private readonly List<Node3D> _headPieces = new();
    private bool _headShown = true;

    /// <summary>True while the head is drawn (harness).</summary>
    public bool HeadShown => _headShown;

    /// <summary>How many nodes the head is drawn by (harness).</summary>
    public int HeadPieceCount => _headPieces.Count;

    // Plan 395: the helmet and visor meshes (hidden while the helmet is off) and the headlamp's light (made when the lamp first comes on).
    private readonly List<Node3D> _helmetPieces = new();
    private bool _helmetShown = true;
    private SpotLight3D? _lamp;

    /// <summary>True while the helmet and visor are drawn (harness).</summary>
    public bool HelmetShown => _helmetShown;

    /// <summary>How many nodes the helmet and visor are drawn by (harness).</summary>
    public int HelmetPieceCount => _helmetPieces.Count;

    /// <summary>Plan 403: shows or hides the head (the helmet is <see cref="ShowHelmet"/>'s): the figure the first-person camera sits in has no head to see.</summary>
    public void ShowHead(bool shown)
    {
        if (shown == _headShown)
            return;
        _headShown = shown;
        foreach (var piece in _headPieces)
        {
            if (GodotObject.IsInstanceValid(piece))
                piece.Visible = shown;
        }
    }

    /// <summary>Plan 403: shows or hides the helmet and visor (an interior that does not allow a crew helmet shows none).</summary>
    public void ShowHelmet(bool shown) => SetHelmet(shown);

    /// <summary>The headlamp's light while it is on; null when it is off (harness).</summary>
    public SpotLight3D? LampLight => _lamp is { Visible: true } ? _lamp : null;

    /// <summary>The headlamp beam's range, m. [H]</summary>
    public const float LampRangeMetres = 40f;

    /// <summary>The headlamp beam's full cone angle's half, degrees. [H]</summary>
    public const float LampAngleDegrees = 32f;

    // Plan 352: the in-cockpit figure of a crew portrait: the body animator above is layer 0; the head and face clips play over it.
    private bool _portrait;
    private FigureAnimator _headLayer = null!;
    private FigureAnimator _faceLayer = null!;
    private CrewPortraitController _portraitController = null!;
    private float _headWeight, _faceWeight;
    private string? _headLast, _faceLast, _bodyLast;

    /// <summary>The clips the three layers asked for last (harness): body, head and face, null for none.</summary>
    public (string? Body, string? Head, string? Face) PortraitClips => (_bodyLast, _headLast, _faceLast);

    /// <summary>The mood the portrait showed last.</summary>
    public CrewMood PortraitMood { get; private set; }

    /// <summary>A bone or node of the figure by name, or null.</summary>
    public Node3D? NodeNamed(string name) => _byName.TryGetValue(name, out var n) ? n : null;

    /// <summary>The person's motion each frame; null keeps the idle clip. Set by <see cref="VesselNodes"/>.</summary>
    public Func<CrewMotion>? Motion { get; set; }

    /// <summary>Whether this is the female figure.</summary>
    public bool Female => _female;

    /// <summary>The clip playing now (harness).</summary>
    public string? CurrentClip => _animator.CurrentClip;

    /// <summary>The clip the table chose last (harness).</summary>
    public string LastRequestedClip => _controller.LastClip;

    /// <summary>Seconds into the playing clip (harness).</summary>
    public float ClipTime => _animator.CurrentTime;

    /// <summary>True while a crossfade runs (harness).</summary>
    public bool Fading => _animator.Fading;

    /// <summary>Number of bones the figure moves (the nodes of the prefab).</summary>
    public int NodeCount => _nodes.Length;

    /// <summary>The skinned meshes the CPU skin moves (null when none resolved).</summary>
    public SkinNodes? Skin => _skin;

    /// <summary>The figure's node at a path from its root (empty: the root), or null.</summary>
    public Node3D? NodeAt(string path)
    {
        var i = _animator.NodeIndex(path);
        return i >= 0 ? _nodes[i] : null;
    }

    /// <summary>Distance from the figure's origin (the prefab root) down to the lowest point of the body mesh at the idle pose, metres, in the model's up (the feet).</summary>
    public float FeetBelowOrigin { get; private set; }

    /// <summary>Plays a clip directly, bypassing the table (harness: a fixed pose for a picture). Returns false when the figure has no clip of that name.</summary>
    public bool ForceClip(string clip, bool loop = true, float fade = 0f) => _animator.Play(clip, loop, 1f, fade);

    /// <summary>Stops the table driving the figure (harness): only <see cref="ForceClip"/> plays.</summary>
    public bool TableOff { get; set; }

    /// <summary>
    /// Builds one figure. <paramref name="materials"/> turns a material entry into a Godot material (shared across figures of one prefab).
    /// </summary>
    public static CrewFigureActor Build(CrewFigureModel model, bool female, Func<SceneMaterialEntry, Material> materials)
    {
        var actor = new CrewFigureActor { Name = ActorName, _model = model, _female = female };
        actor._animator = new FigureAnimator(model);
        actor._pose = new FigurePose(actor._animator.NodeCount);
        actor._controller = new CrewAnimationController(name => model.Clips.TryGetValue(name, out var clip) ? clip.Length : 0.0);
        actor.BuildNodes(materials);
        // The idle pose first, then the feet: the lowest point of the skinned body at that pose is where the sim's ground is.
        actor._animator.Play(CrewClipTable.Idle, true, 1f, 0f);
        actor.ApplyPose();
        actor.MeasureFeet();
        return actor;
    }

    /// <summary>
    /// Plan 352: the in-cockpit figure (kerbalMale / kerbalFemale read with their non-legacy clips) for a crew portrait: built like the walking figure and played in three layers by
    /// <see cref="CrewPortraitController"/> through <see cref="PortraitTick"/>. <paramref name="seed"/> varies the timings per person.
    /// </summary>
    public static CrewFigureActor BuildPortrait(CrewFigureModel model, bool female, Func<SceneMaterialEntry, Material> materials, int seed)
    {
        var actor = new CrewFigureActor { Name = ActorName, _model = model, _female = female, _portrait = true };
        actor._animator = new FigureAnimator(model);
        actor._headLayer = new FigureAnimator(model);
        actor._faceLayer = new FigureAnimator(model);
        actor._pose = new FigurePose(actor._animator.NodeCount);
        actor._portraitController = new CrewPortraitController(name => model.Clips.TryGetValue(name, out var clip) ? clip.Length : 0.0, seed);
        actor.BuildNodes(materials);
        actor.PortraitTick(0.0166f, CrewMood.Calm);
        return actor;
    }

    private static float Toward(float value, float target, float step) =>
        value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);

    private static void PlayLayer(FigureAnimator layer, CrewLayerRequest request, ref string? last, ref float weight, float dt)
    {
        if (request.Clip is { } clip)
        {
            // A clip asked for after a gap starts from its beginning, even when it is the one that played last.
            layer.Play(clip, request.Loop, 1f, (float)request.FadeSeconds, restart: last is null);
            weight = Toward(weight, 1f, dt / 0.25f);
        }
        else
        {
            weight = Toward(weight, 0f, dt / 0.25f);
            if (weight <= 0f)
                layer.Stop();
        }
        last = request.Clip;
    }

    /// <summary>One portrait frame (dt seconds since the last): the layers' clips for the mood, the clocks on, the pose written and the skin re-derived.</summary>
    public void PortraitTick(float dt, CrewMood mood)
    {
        var started = Time.GetTicksUsec();
        var request = _portraitController.Update(dt, mood);
        PortraitMood = mood;
        if (request.Body.Clip is { } body)
            _animator.Play(body, true, 1f, (float)request.Body.FadeSeconds);
        _bodyLast = request.Body.Clip;
        PlayLayer(_headLayer, request.Head, ref _headLast, ref _headWeight, dt);
        PlayLayer(_faceLayer, request.Face, ref _faceLast, ref _faceWeight, dt);
        _animator.Advance(dt);
        _headLayer.Advance(dt);
        _faceLayer.Advance(dt);
        _animator.Evaluate(_pose);
        _headLayer.EvaluateOver(_pose, _headWeight);
        _faceLayer.EvaluateOver(_pose, _faceWeight);
        WritePose();
        _skin?.Refresh();
        LastTickMicroseconds = Time.GetTicksUsec() - started;
    }

    private void BuildNodes(Func<SceneMaterialEntry, Material> materials)
    {
        var root = _model.Model.RootNode!;
        var nodes = new List<Node3D>();
        var byName = new Dictionary<string, Node3D>(StringComparer.Ordinal);
        var pending = new List<SkinNodes.Pending>();
        var rigid = new List<(MeshInstance3D Instance, string Bone, Transform3D Bind, bool Visible)>();
        var showAll = System.Environment.GetEnvironmentVariable(ShowAllVariable) == "1";
        var packFollowers = new List<(MeshInstance3D Instance, Node3D Holder, bool Visible)>();
        string? packBone = null;

        void Walk(ObjectNode node, Node3D parent, string path, bool isRoot, bool visible)
        {
            Node3D holder = isRoot ? this : new Node3D { Name = string.IsNullOrEmpty(node.Name) ? "node" : node.Name };
            if (!isRoot)
            {
                holder.Transform = GodotFrames.ModelNodeTransform(
                    new Vector3(node.Position[0], node.Position[1], node.Position[2]),
                    new Quaternion(node.Rotation[0], node.Rotation[1], node.Rotation[2], node.Rotation[3]),
                    new Vector3(node.Scale[0], node.Scale[1], node.Scale[2]));
                parent.AddChild(holder);
            }
            holder.SetMeta(ModelBuilder.ModelNodeNameMeta, node.Name ?? "");
            var isHelmetPiece = path.EndsWith("helmet01/helmet", StringComparison.Ordinal) || path.EndsWith("helmet01/visor", StringComparison.Ordinal);
            if (isHelmetPiece)
                _helmetPieces.Add(holder);
            var isHeadPiece = path == "model01/head02" || path.StartsWith("model01/head02/", StringComparison.Ordinal);
            if (isHeadPiece)
                _headPieces.Add(holder);
            nodes.Add(holder);
            byName.TryAdd(node.Name ?? "", holder);
            var shown = isRoot || (visible && node.IsActive && (showAll || !CrewFigureVisibility.IsHidden(path)));
            holder.Visible = isRoot || shown;
            _model.Model.MaterialsByGoName.TryGetValue(node.Name ?? "", out var entries);
            var cursor = 0;
            foreach (var md in node.Meshes)
            {
                // A node that is not drawn gets no mesh (its textures are never decoded): the pack variants are most of the prefab's texture bytes.
                if (md.IsCollision || md.VertexCount == 0 || md.Submeshes.Count == 0 || (!shown && !isRoot))
                    continue;
                var first = cursor;
                var local = new ArrayMesh();
                ModelBuilder.AppendSurfaces(local, md, k => MaterialFor(materials, entries, first + k));
                cursor += md.Submeshes.Count;
                if (md.Skin is { } skin)
                {
                    var instance = new MeshInstance3D { Name = "skin_" + (md.Name ?? "mesh"), Mesh = local };
                    if (skin.BoneNames.Length == 1)
                    {
                        // One bone, weight 1: a rigid part. It hangs from its bone with the bind pose as its own transform.
                        rigid.Add((instance, skin.BoneNames[0], SkinNodes.BindPose(skin.BindPoses, 0), shown));
                        if (path == PackBasePath)
                        {
                            packBone = skin.BoneNames[0];
                            PackBase = instance;
                        }
                        if (isHelmetPiece)
                            _helmetPieces.Add(instance);
                        if (isHeadPiece)
                            _headPieces.Add(instance);
                    }
                    else
                    {
                        holder.AddChild(instance);
                        instance.Visible = shown;
                        pending.Add(new SkinNodes.Pending { Instance = instance, Data = md, Carrier = holder });
                    }
                }
                else
                {
                    var instance = new MeshInstance3D { Name = "mesh", Mesh = local };
                    if (path.StartsWith(JetpackPrefix, StringComparison.Ordinal))
                    {
                        // Plan 2166: an unskinned piece of the pack (the flag patch) hangs from a node that no clip moves; it is moved to the pack's bone below.
                        packFollowers.Add((instance, holder, shown));
                    }
                    else
                    {
                        holder.AddChild(instance);
                    }
                }
            }
            foreach (var child in node.Children)
                Walk(child, holder, path.Length == 0 ? child.Name : path + "/" + child.Name, false, shown || isRoot);
        }

        Walk(root, this, "", true, true);
        _nodes = nodes.ToArray();
        _byName = byName;

        foreach (var (instance, boneName, bind, visible) in rigid)
        {
            if (!byName.TryGetValue(boneName, out var bone))
            {
                instance.Free();
                continue;
            }
            instance.Transform = bind;
            instance.Visible = visible;
            bone.AddChild(instance);
        }
        HangPackFollowers(packFollowers, packBone, byName);
        _skin = SkinNodes.Attach(this, pending);
        _skin?.SetProcess(false);
    }

    /// <summary>Env <c>PERIAPSIS_CREW_PACK_FLAG=rest</c>: the flag patch stays on its prefab node, as before plan 2166 (diagnostic: the before picture and measurement).</summary>
    public const string PackFlagVariable = "PERIAPSIS_CREW_PACK_FLAG";

    /// <summary>The flag patch's mesh on the pack, or null (harness).</summary>
    public MeshInstance3D? PackFlagDecal { get; private set; }

    /// <summary>The pack's base mesh, the one the flag patch is measured against (harness).</summary>
    public MeshInstance3D? PackBase { get; private set; }

    /// <summary>The prefab node the pack hangs under: a plain node, not a bone, so no clip moves it.</summary>
    private const string JetpackPrefix = "model01/jetpack01/";

    /// <summary>The pack's base mesh, a rigid mesh on the pack's bone: its bone is the one the pack's unskinned pieces are hung from.</summary>
    private const string PackBasePath = "model01/jetpack01/jetpack_base01";

    /// <summary>
    /// Plan 2166: an unskinned mesh under the pack's node (<c>kbEVA_flagDecals</c>, the agency flag patch) hung from that node, which no clip moves, so it stayed where the prefab's rest
    /// pose put it while the pack followed the body. It now hangs from the pack's own bone at the pose it has in the prefab's rest pose (the bone's rest transform undone, then the
    /// patch's own chain), so it moves with the bone in every clip. The mesh moves, not its holder, because the clip player writes every holder's transform each frame.
    /// </summary>
    private void HangPackFollowers(List<(MeshInstance3D Instance, Node3D Holder, bool Visible)> followers, string? boneName, Dictionary<string, Node3D> byName)
    {
        foreach (var (instance, holder, visible) in followers)
        {
            PackFlagDecal = instance;
            if (boneName is null || !byName.TryGetValue(boneName, out var bone) || System.Environment.GetEnvironmentVariable(PackFlagVariable) == "rest")
            {
                holder.AddChild(instance);
                continue;
            }
            instance.Transform = SkinNodes.RelativeTo(bone, this).AffineInverse() * SkinNodes.RelativeTo(holder, this);
            instance.Visible = visible;
            bone.AddChild(instance);
        }
        PaintPackFlag();
    }

    /// <summary>The agency flag url the pack's flag patch shows now (null before it is first painted).</summary>
    private string? _packFlagShown;

    /// <summary>
    /// Plan 2181: paints the agency flag on the pack's flag patch (the prefab's own picture is a placeholder). The same flag the planted flag and the craft's decals use
    /// (<see cref="FlagLibrary.Agency"/>); repainted only when that flag changes, so a frame costs one comparison.
    /// </summary>
    private void PaintPackFlag()
    {
        if (PackFlagDecal is not { } decal)
            return;
        var key = FlagLibrary.Agency;
        if (key == _packFlagShown)
            return;
        if (FlagLibrary.PaintMesh(decal, key))
            _packFlagShown = key;
    }

    private static Material MaterialFor(Func<SceneMaterialEntry, Material>? materials, SceneMaterialEntry[]? entries, int index)
    {
        if (entries is { Length: > 0 } && index >= entries.Length)
            index = entries.Length - 1;
        if (entries is null || entries.Length == 0 || index < 0 || materials is null)
            return new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.62f, 0.62f), Roughness = 0.9f };
        return materials(entries[index]);
    }

    /// <summary>Re-derives the skinned meshes and measures the lowest point of the body at the current pose.</summary>
    private void MeasureFeet()
    {
        _skin?.Refresh();
        var lowest = 0f;
        var any = false;
        foreach (var node in _nodes)
        {
            if (node.GetParent() is null || !node.Visible)
                continue;
            foreach (var child in node.GetChildren())
            {
                if (child is not MeshInstance3D mi || mi.Mesh is not ArrayMesh mesh || mesh.GetSurfaceCount() == 0 || !mi.Name.ToString().StartsWith("skin_", StringComparison.Ordinal))
                    continue;
                if (!mi.Name.ToString().Contains("body", StringComparison.OrdinalIgnoreCase))
                    continue;
                var toRoot = SkinNodes.RelativeTo(mi, this);
                var aabb = mesh.GetAabb();
                for (var c = 0; c < 8; c++)
                {
                    var corner = aabb.Position + new Vector3((c & 1) != 0 ? aabb.Size.X : 0, (c & 2) != 0 ? aabb.Size.Y : 0, (c & 4) != 0 ? aabb.Size.Z : 0);
                    var p = toRoot * corner;
                    // The model's up is -Z in this frame (GodotFrames.ModelBasis): the model's y is -z.
                    var modelY = (float)-p.Z;
                    if (!any || modelY < lowest)
                    {
                        lowest = modelY;
                        any = true;
                    }
                }
            }
        }
        FeetBelowOrigin = any ? -lowest : 0f;
    }

    public override void _Process(double delta)
    {
        if (!_portrait)
            Tick((float)delta);
    }

    /// <summary>One frame: the table's clip for the person's motion, the clocks on, the pose written to the nodes, the skin re-derived.</summary>
    public void Tick(float deltaSeconds)
    {
        var started = Time.GetTicksUsec();
        PaintPackFlag();
        var motion = Motion?.Invoke() ?? CrewMotion.Standing;
        if (!TableOff)
        {
            var request = _controller.Update(motion, deltaSeconds);
            _animator.Play(request.Clip, request.Loop, (float)request.Speed, (float)request.FadeSeconds, request.Restart);
        }
        SetHelmet(motion.HelmetOn);
        _animator.Advance(deltaSeconds);
        var posed = Time.GetTicksUsec();
        ApplyPose();
        var applied = Time.GetTicksUsec();
        _skin?.Refresh();
        UpdateLamp(motion.Lamp);
        LastTickMicroseconds = Time.GetTicksUsec() - started;
        LastSkinMicroseconds = Time.GetTicksUsec() - applied;
        LastPoseMicroseconds = applied - posed;
    }

    /// <summary>Plan 395: shows or hides the helmet and visor (the head shows when the helmet is off).</summary>
    private void SetHelmet(bool on)
    {
        if (on == _helmetShown)
            return;
        _helmetShown = on;
        foreach (var piece in _helmetPieces)
        {
            if (GodotObject.IsInstanceValid(piece))
                piece.Visible = on;
        }
    }

    /// <summary>
    /// Plan 395: the headlamp. A spot light made on first use, in the actor's own frame, at the helmet's node (the actor's root when the prefab has none), shining along the
    /// person's facing (model +Z, a little down) in the colour the roster gives; switched off with <see cref="Node3D.Visible"/> when the lamp is off.
    /// </summary>
    private void UpdateLamp(in (double R, double G, double B)? lamp)
    {
        if (lamp is not { } colour)
        {
            if (_lamp is not null)
                _lamp.Visible = false;
            return;
        }
        if (_lamp is null)
        {
            _lamp = new SpotLight3D { Name = "Headlamp", SpotRange = LampRangeMetres, SpotAngle = LampAngleDegrees, LightEnergy = 4f, ShadowEnabled = false };
            AddChild(_lamp);
        }
        _lamp.Visible = true;
        _lamp.LightColor = new Color((float)colour.R, (float)colour.G, (float)colour.B);
        var head = NodeAt("model01/helmet01") ?? this;
        var origin = head == this ? Vector3.Zero : ToLocal(head.GlobalPosition);
        var forward = GodotFrames.ModelBasis * new Vector3(0f, -0.08f, 1f).Normalized();
        var up = GodotFrames.ModelBasis * Vector3.Up;
        _lamp.Transform = new Transform3D(Basis.LookingAt(forward, up), origin + forward * 0.2f);
    }

    /// <summary>Wall time of the last <see cref="Tick"/> (clip choice, pose, bone transforms and the CPU skin), microseconds (harness cost reading).</summary>
    public ulong LastTickMicroseconds { get; private set; }

    /// <summary>Of <see cref="LastTickMicroseconds"/>: writing the pose to the nodes, and re-deriving the skinned meshes.</summary>
    public ulong LastPoseMicroseconds { get; private set; }

    public ulong LastSkinMicroseconds { get; private set; }

    private void ApplyPose()
    {
        _animator.Evaluate(_pose);
        WritePose();
    }

    private void WritePose()
    {
        for (var i = 1; i < _nodes.Length; i++)
        {
            _nodes[i].Transform = GodotFrames.ModelNodeTransform(
                new Vector3(_pose.Position[i * 3], _pose.Position[i * 3 + 1], _pose.Position[i * 3 + 2]),
                new Quaternion(_pose.Rotation[i * 4], _pose.Rotation[i * 4 + 1], _pose.Rotation[i * 4 + 2], _pose.Rotation[i * 4 + 3]),
                new Vector3(_pose.Scale[i * 3], _pose.Scale[i * 3 + 1], _pose.Scale[i * 3 + 2]));
        }
    }
}

/// <summary>Which nodes of a figure prefab are left out of the picture (plan 348): the prefab carries every pack and parachute variant, the headlamp flares, the physics proxies and the effect anchors.</summary>
public static class CrewFigureVisibility
{
    /// <summary>
    /// True when the node at <paramref name="path"/> (from the prefab root) and everything under it is not drawn. [H], our choice of what the figure wears: the figure's own
    /// jetpack (<c>model01/jetpack01</c>: the base and two tanks) stays, and every pack under <c>model/</c> (the parachute container, the storage packs, the cargo pack) is left out, being
    /// variants the original shows in states this head does not have; the headlamp flares are additive sprites, the collider proxy and the thruster effect anchors have nothing to draw.
    /// </summary>
    public static bool IsHidden(string path) =>
        path == "model" || path.StartsWith("model/", StringComparison.Ordinal)
        || path.EndsWith("headlamp", StringComparison.Ordinal) || path.Contains("/headlamp/", StringComparison.Ordinal)
        || path.EndsWith("jetpackColliderModel", StringComparison.Ordinal)
        || path.EndsWith("FXGroupHolder", StringComparison.Ordinal) || path.Contains("/FXGroupHolder/", StringComparison.Ordinal);
}
