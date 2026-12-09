// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Data.Scene;

namespace Periapsis.GodotHead;

/// <summary>
/// One planted flag drawn from the install's own flag prefab (plan 1561, docs/31 section 6): the pole and the skinned cloth of <see cref="FlagModelReader"/>, built by the same
/// <see cref="FacilityTreeBuild"/> as the space centre's flag poles, and the deployment clip of the prefab's animation component played once (<see cref="FacilityAnimator"/>) and then held.
/// </summary>
public sealed partial class OriginalFlagFigure : Node3D
{
    /// <summary>The prefab's root object (the figure's one child that holds the model; moved so the pole's lowest point is at the figure's origin).</summary>
    public Node3D ModelRoot { get; init; } = null!;

    /// <summary>The animation of the prefab's animation owner, or null when it could not be bound.</summary>
    public FacilityAnimator? Animator { get; init; }

    /// <summary>The model objects whose material takes the flag picture.</summary>
    public IReadOnlyList<string> ClothObjects { get; init; } = Array.Empty<string>();

    /// <summary>Seconds after planting before the flag is drawn (the part's <c>deployVisibilityDelay</c>).</summary>
    public double DeployDelaySeconds { get; set; }

    /// <summary>The vessel index this figure was last started for (-1 before the first).</summary>
    public int BoundVessel { get; set; } = -1;

    /// <summary>The url the cloth shows now.</summary>
    public string? ShownUrl { get; set; }

    /// <summary>How far the pole's lowest point was below the prefab's origin in the end pose, m (the figure is lifted by it).</summary>
    public float FootBelowOrigin { get; init; }

    /// <summary>
    /// Starts the deployment for a flag planted <paramref name="ageSeconds"/> ago: from that point of the clip, or at its last pose when the age is null (a flag that already stood) or past
    /// the clip's length.
    /// </summary>
    public void Begin(double? ageSeconds)
    {
        if (Animator is null)
            return;
        var length = Animator.ClipLength;
        Animator.Seek(ageSeconds is { } age && age < length ? (float)Math.Max(0.0, age) : length);
    }

    /// <summary>True while the flag is drawn: the whole time once deployed, else from the visibility delay on.</summary>
    public bool ShouldShow => Animator is not { Settled: false } playing || playing.ClipTime >= DeployDelaySeconds;
}

/// <summary>
/// The install's flag prefab for the planted flags (plan 1561): read once in the background, then one figure built per planted flag on the main thread. When the install has no such prefab
/// (or its read failed) <see cref="TryBuild"/> returns null and the caller keeps the project-authored stand-in (<see cref="CrewFigureNodes.BuildFlag"/>).
/// </summary>
public static class FlagFigures
{
    private static readonly object Gate = new();
    private static FlagModel? _model;
    private static bool _done;
    private static bool _requested;
    private static FacilityTextures? _textures;
    private static Action<string> _log = _ => { };

    /// <summary>True once the prefab is read and its textures decoded: <see cref="TryBuild"/> then returns a figure.</summary>
    public static bool Ready
    {
        get
        {
            lock (Gate)
                return _done && _model is not null && _textures is not null;
        }
    }

    /// <summary>True once the read finished and found no prefab (the stand-in stays).</summary>
    public static bool Unavailable
    {
        get
        {
            lock (Gate)
                return _done && _model is null;
        }
    }

    /// <summary>Forgets what was read (tests, a changed install).</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            _model = null;
            _done = false;
            _requested = false;
            _textures = null;
        }
    }

    /// <summary>Reads the prefab and decodes its textures on a background thread (asking again does nothing). Touches no engine object; returns at once.</summary>
    public static void Prefetch(string dataDirectory, Action<string> log)
    {
        lock (Gate)
        {
            if (_requested)
                return;
            _requested = true;
            _log = log;
        }
        System.Threading.Tasks.Task.Run(() =>
        {
            FlagModel? model = null;
            FacilityTextures? textures = null;
            try
            {
                var started = System.Diagnostics.Stopwatch.StartNew();
                model = FlagModelReader.Read(dataDirectory);
                if (model is null)
                {
                    log($"[Periapsis.Godot] flag prefab '{FlagModelReader.RootName}' not found in {FlagModelReader.FileName}: the stand-in flag is drawn");
                }
                else
                {
                    textures = new FacilityTextures(dataDirectory, log);
                    foreach (var reference in model.Model.TextureReferences.Values)
                        textures.Prepare(reference);
                    log($"[Periapsis.Godot] flag prefab '{FlagModelReader.RootName}': clip '{model.PlantClip.Name}' {model.PlantClip.Length:0.###} s, {model.PlantClip.Curves.Count} curves, read in {started.ElapsedMilliseconds} ms");
                }
            }
            catch (Exception ex)
            {
                model = null;
                log($"[Periapsis.Godot] flag prefab failed to read ({ex.GetType().Name}: {ex.Message}): the stand-in flag is drawn");
            }
            lock (Gate)
            {
                _model = model;
                _textures = textures;
                _done = true;
            }
        });
    }

    /// <summary>
    /// Builds a figure from the prefab, standing with its lowest point at the origin and in the final pose of the clip, or null while the prefab is not read (or when the install has none). Main thread.
    /// </summary>
    /// <param name="deployDelaySeconds">The part's <c>deployVisibilityDelay</c>.</param>
    /// <param name="clothObjects">The part's <c>textureQuadName</c> objects; empty falls back to the cloth object of the prefab, <see cref="DefaultClothObject"/>.</param>
    public static OriginalFlagFigure? TryBuild(double deployDelaySeconds, IReadOnlyList<string>? clothObjects)
    {
        FlagModel model;
        FacilityTextures textures;
        lock (Gate)
        {
            if (!_done || _model is null || _textures is null)
                return null;
            model = _model;
            textures = _textures;
        }
        var modelRoot = new Node3D { Name = FlagModelReader.RootName };
        var tree = new FacilityTreeBuild(modelRoot, model.Model, textures);
        tree.Step(ulong.MaxValue);
        var animator = tree.Animators.FirstOrDefault(a => ReferenceEquals(a.Clip, model.PlantClip) || a.ClipName == FlagModelReader.PlantClipName);
        animator?.Seek(animator.ClipLength);
        var foot = LowestAlongUp(modelRoot);
        modelRoot.Transform = new Transform3D(Basis.Identity, new Vector3(0, 0, -foot));
        var figure = new OriginalFlagFigure
        {
            Name = "FlagFigure",
            ModelRoot = modelRoot,
            Animator = animator,
            ClothObjects = clothObjects is { Count: > 0 } ? clothObjects : new[] { DefaultClothObject },
            DeployDelaySeconds = deployDelaySeconds,
            FootBelowOrigin = foot,
        };
        figure.AddChild(modelRoot);
        // The plaque sign at the pole's foot, the same node the stand-in carries (FlagNodes shows it when the flag has plaque text).
        figure.AddChild(new Label3D
        {
            Name = "Plaque",
            Text = "",
            PixelSize = 0.0022f,
            FontSize = 48,
            OutlineSize = 10,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Position = new Vector3(0.0f, 0.1f, -0.45f),
            Visible = false,
        });
        return figure;
    }

    /// <summary>The name of the prefab's cloth object, which is the <c>textureQuadName</c> of the part's <c>FlagDecal</c> module in the install's <c>flag.cfg</c>.</summary>
    public const string DefaultClothObject = "mesh_flag";

    /// <summary>Paints the flag picture <paramref name="url"/> on the figure's cloth (does nothing when it already shows it).</summary>
    public static void SetFlag(OriginalFlagFigure figure, string? url)
    {
        var key = FlagLibrary.UrlOrDefault(url);
        if (figure.ShownUrl == key)
            return;
        figure.ShownUrl = key;
        FlagLibrary.PaintDecals(figure.ModelRoot, figure.ClothObjects, key, overWhite: true);
        foreach (var mesh in FlagLibrary.DecalMeshes(figure.ModelRoot, figure.ClothObjects))
        {
            // The cloth reads from both sides.
            if (mesh.MaterialOverride is StandardMaterial3D material)
                material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        }
    }

    /// <summary>How far below the model root's origin the lowest drawn point lies along the figure's up (root-local -Z), m (the largest root-local Z of every mesh's bounds).</summary>
    public static float LowestAlongUp(Node3D root)
    {
        var lowest = double.MinValue;
        void Walk(Node3D node, Transform3D accumulated)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is not Node3D n)
                    continue;
                var t = accumulated * n.Transform;
                if (n is MeshInstance3D { Mesh: not null } mesh)
                {
                    var box = t * mesh.GetAabb();
                    lowest = Math.Max(lowest, box.End.Z);
                }
                Walk(n, t);
            }
        }
        Walk(root, Transform3D.Identity);
        return lowest == double.MinValue ? 0f : (float)lowest;
    }
}
