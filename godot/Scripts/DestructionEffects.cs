// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 480: what a destroyed piece looks and sounds like. The session queues a <see cref="DestructionEvent"/> for debris the ground destroys, parts it tears off a piece or the
/// controlled craft, and an overheated part; each frame this drains them, merges and caps them (<see cref="ExplosionRules.Merge"/>, so a stage that breaks into forty parts is one
/// large fireball, not forty), and for each draws a short fireball (an additive flash, a rising smoke puff, a brief light) of the rule's size and plays the install's boom
/// (<see cref="FlightSound.PlayExplosion"/>; not for the controlled craft, whose crash sound is the flight sound's own). The smoke's picture is the install's <c>Squad/FX/smokepuff1</c>,
/// read at run time and never copied; the fire is a soft procedural disc. Effects hang on the body's spin root at the wreck's body-fixed place, so they stay where it fell.
/// </summary>
public sealed class DestructionEffects
{
    /// <summary>The farthest from the camera an explosion is still drawn, metres (the sound has its own range).</summary>
    public const double DrawRangeMetres = 25_000.0;

    private sealed class Live
    {
        public Node3D Node = null!;
        public double Age, Life;
    }

    private readonly Node3D _container = new() { Name = "Destruction" };
    private readonly List<Live> _live = new();
    private readonly Action<string> _log;
    private Texture2D? _soft;
    private Texture2D? _smoke;
    private bool _smokeTried;
    private int _variant;
    private readonly List<CpuParticles3D> _warm = new();

    public DestructionEffects(Action<string> log) => _log = log;

    /// <summary>Explosions drawn so far (harness).</summary>
    public int Spawned { get; private set; }

    /// <summary>Destructions the session reported so far, before merging (harness).</summary>
    public int Reported { get; private set; }

    /// <summary>The largest scale drawn so far (harness).</summary>
    public double LargestScale { get; private set; }

    /// <summary>Live effects now (harness).</summary>
    public int LiveCount => _live.Count;

    /// <summary>Adds the container to the scene (once).</summary>
    /// <remarks>
    /// Plan 2306: the two particle pictures are read and made here, at scene build, not on the first explosion (the smoke picture's file read and
    /// edge softening cost 90 ms of one frame of a launch).
    /// </remarks>
    public void AttachTo(Node parent)
    {
        parent.AddChild(_container);
        SoftTexture();
        SmokeTexture();
        WarmParticleVariants();
    }

    /// <summary>
    /// Plan 2327: the first mesh a particle node takes builds the shader variant of its material on the calling thread (about 65 to 80 ms each for the
    /// additive fire and the mixed smoke), so the first explosion of a session stalled one frame and a later one did not. The two variants are built here,
    /// at scene build, by one fire and one smoke node that are never drawn. The nodes are kept: freed at once, the first explosion paid the same 65 to 80 ms
    /// again (measured), so the variant does not outlive its nodes' materials. A fade tween is made here too (see below).
    /// </summary>
    private void WarmParticleVariants()
    {
        _warm.Add(MakeFire(1f, 1f));
        _warm.Add(MakeSmoke(1f, 1f, Vector3.Up));
        // The flash's fade: the first CreateTween and TweenProperty of a session JIT their types on the frame of the first explosion (4 to 6 ms). A tween
        // on a light that is never shown, killed at once, pays that here.
        var probe = new OmniLight3D();
        var tween = _container.CreateTween();
        tween.TweenProperty(probe, "light_energy", 0f, 0.5f);
        tween.Kill();
        probe.Free();
    }

    /// <summary>One frame: drains the session's destructions and draws them; ages and frees the live effects.</summary>
    public void Update(DemoFreePlaySession session, Func<int, Node3D?> bodyNodeFor, Camera3D camera, FlightSound? sound, double realDelta)
    {
        for (var i = _live.Count - 1; i >= 0; i--)
        {
            _live[i].Age += realDelta;
            if (_live[i].Age >= _live[i].Life)
            {
                if (GodotObject.IsInstanceValid(_live[i].Node))
                    _live[i].Node.QueueFree();
                _live.RemoveAt(i);
            }
        }
        var events = session.DrainDestructions();
        if (events.Count == 0)
            return;
        Reported += events.Count;
        // Plan 729: a crash is one destruction per part; they are merged only when they sit close together, and up to eight are drawn in a frame.
        foreach (var e in ExplosionRules.Merge(events, ExplosionRules.CrashMaxEffectsPerFrame, ExplosionRules.CrashMergeRadiusMetres))
        {
            if (bodyNodeFor(e.BodyId) is not { } root || !GodotObject.IsInstanceValid(root) || !root.IsInsideTree())
                continue;
            var local = GodotFrames.Position(e.BodyFixedPosition);
            var world = root.ToGlobal(local);
            if ((world - camera.GlobalPosition).Length() > DrawRangeMetres)
                continue;
            Spawn(root, local, ExplosionRules.Scale(e.MassKg, e.FuelKg, e.ReachMetres), withBoom: !e.Primary, sound);
        }
    }

    /// <summary>Draws one explosion of <paramref name="scale"/> under <paramref name="parent"/> at <paramref name="localPosition"/> and plays its boom unless told not to.</summary>
    public void Spawn(Node3D parent, Vector3 localPosition, double scale, bool withBoom, FlightSound? sound)
    {
        var radius = (float)ExplosionRules.RadiusMetres(scale);
        var life = ExplosionRules.DurationSeconds(scale);
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        var holder = new Node3D { Name = "Explosion" };
        parent.AddChild(holder); // on the body's spin root, so it turns with the ground it fell on
        holder.Position = localPosition;
        // The body's up at this place: smoke rises along it, and the fireball's flat side is not buried.
        var up = localPosition.Normalized();
        var fire = MakeFire(radius, (float)life);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("dx.make-fire", ref lap);
        holder.AddChild(fire);
        holder.AddChild(MakeSmoke(radius, (float)life * 2.4f, up));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("dx.make-smoke", ref lap);
        holder.AddChild(new OmniLight3D
        {
            Name = "Flash", LightColor = new Color(1f, 0.72f, 0.38f), LightEnergy = (float)Math.Min(8.0, 2.0 + scale * 1.6), OmniRange = radius * 7f,
            LightCullMask = 1,
        });
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("dx.light", ref lap);
        var tween = holder.CreateTween();
        var flash = (OmniLight3D)holder.GetNode("Flash");
        tween.TweenProperty(flash, "light_energy", 0f, 0.5f + 0.1f * (float)scale);
        _live.Add(new Live { Node = holder, Life = life * 2.4 + 0.5 });
        Spawned++;
        LargestScale = Math.Max(LargestScale, scale);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("dx.tween", ref lap);
        if (withBoom && sound is not null)
            sound.PlayExplosion(holder.GlobalPosition, scale, _variant++);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("dx.sound", ref lap);
    }

    private CpuParticles3D MakeFire(float radius, float life)
    {
        var gradient = new Gradient();
        gradient.SetColor(0, new Color(1f, 0.85f, 0.45f, 0.9f));
        gradient.AddPoint(0.25f, new Color(1f, 0.5f, 0.12f, 0.8f));
        gradient.AddPoint(0.65f, new Color(0.8f, 0.2f, 0.04f, 0.4f));
        gradient.SetColor(gradient.GetPointCount() - 1, new Color(0.25f, 0.05f, 0.02f, 0f));
        return Particles("Fire", radius * 0.7f, life, 14 + (int)radius, gradient, SoftTexture(), additive: true, speed: radius * 1.6f, growth: 2.2f, gravity: Vector3.Zero);
    }

    private CpuParticles3D MakeSmoke(float radius, float life, Vector3 up)
    {
        var gradient = new Gradient();
        gradient.SetColor(0, new Color(0.3f, 0.27f, 0.25f, 0.0f));
        gradient.AddPoint(0.12f, new Color(0.34f, 0.31f, 0.28f, 0.42f));
        gradient.AddPoint(0.6f, new Color(0.45f, 0.43f, 0.41f, 0.25f));
        gradient.SetColor(gradient.GetPointCount() - 1, new Color(0.55f, 0.54f, 0.52f, 0f));
        return Particles("Smoke", radius, life, 10 + (int)radius, gradient, SmokeTexture(), additive: false, speed: radius * 0.6f, growth: 3.4f, gravity: up * 1.8f);
    }

    private static CpuParticles3D Particles(string name, float radius, float life, int amount, Gradient colours, Texture2D texture, bool additive, float speed, float growth, Vector3 gravity)
    {
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = texture,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DisableReceiveShadows = true,
        };
        var curve = new Curve();
        curve.AddPoint(new Vector2(0f, 0.35f));
        curve.AddPoint(new Vector2(1f, 1f));
        return new CpuParticles3D
        {
            Name = name,
            Mesh = new QuadMesh { Size = new Vector2(radius * 1.1f, radius * 1.1f), Material = material },
            Emitting = true,
            OneShot = true,
            Amount = amount,
            Lifetime = life,
            Explosiveness = 0.95f,
            LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = radius * 0.25f,
            Direction = Vector3.Up,
            Spread = 180f,
            InitialVelocityMin = speed * 0.4f,
            InitialVelocityMax = speed,
            DampingMin = speed * 0.6f,
            DampingMax = speed * 0.9f,
            Gravity = gravity,
            ScaleAmountMin = 0.8f,
            ScaleAmountMax = growth,
            ScaleAmountCurve = curve,
            ColorRamp = colours,
            AngleMin = -180f,
            AngleMax = 180f,
            // A burst is never culled by a bounding box that does not know how far it spreads.
            VisibilityAabb = new Aabb(new Vector3(-radius * 6f, -radius * 6f, -radius * 6f), new Vector3(radius * 12f, radius * 12f, radius * 12f)),
        };
    }

    /// <summary>Fades the picture's alpha to nothing toward its edge (from 0.30 to 0.48 of the half size), so a puff turned at any angle shows no square outline.</summary>
    /// <remarks>
    /// Plan 2306: the picture's bytes are worked in one array (a 512 by 512 picture was 262,144 GetPixel and SetPixel calls, about 90 ms on the first
    /// explosion of a launch). Rgba8 only, the format <see cref="SmokeTexture"/> converts to before it calls this.
    /// </remarks>
    private static Image SoftenEdges(Image image)
    {
        var w = image.GetWidth();
        var h = image.GetHeight();
        var data = image.GetData();
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var dx = (x + 0.5f) / w - 0.5f;
                var dy = (y + 0.5f) / h - 0.5f;
                var d = Mathf.Sqrt(dx * dx + dy * dy);
                var k = 1f - Mathf.SmoothStep(0.30f, 0.48f, d);
                var i = (y * w + x) * 4 + 3;
                data[i] = (byte)Math.Clamp(Math.Round(data[i] * k), 0, 255);
            }
        }
        return Image.CreateFromData(w, h, false, Image.Format.Rgba8, data);
    }

    /// <summary>A soft round disc, white at the middle and clear at the edge (the fire).</summary>
    private Texture2D SoftTexture() => _soft ??= new GradientTexture2D
    {
        Gradient = new Gradient { Colors = new[] { new Color(1, 1, 1, 1), new Color(1, 1, 1, 0) }, Offsets = new[] { 0f, 1f } },
        Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f),
        FillTo = new Vector2(1f, 0.5f),
        Width = 64,
        Height = 64,
    };

    /// <summary>The install's smoke puff picture (read at run time); the soft disc when this install lacks it (an individual missing asset, logged once).</summary>
    private Texture2D SmokeTexture()
    {
        if (_smoke is not null)
            return _smoke;
        if (!_smokeTried)
        {
            _smokeTried = true;
            try
            {
                if (FlagLibrary.GameDataDirectory is { } gameData && Path.Combine(gameData, "Squad", "FX", "smokepuff1.dds") is var path && File.Exists(path))
                {
                    var image = new Image();
                    if (image.LoadDdsFromBuffer(File.ReadAllBytes(path)) == Error.Ok)
                    {
                        if (image.IsCompressed())
                            image.Decompress();
                        image.Convert(Image.Format.Rgba8);
                        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_FX_TEXDUMP") is { Length: > 0 } dump)
                        {
                            Directory.CreateDirectory(dump);
                            image.SavePng(Path.Combine(dump, "smokepuff1-as-read.png"));
                        }
                        _smoke = ImageTexture.CreateFromImage(SoftenEdges(image));
                    }
                }
            }
            catch (Exception ex)
            {
                _log($"[Periapsis.Godot] explosion smoke picture failed to load ({ex.Message})");
            }
            if (_smoke is null)
                _log("[Periapsis.Godot] Squad/FX/smokepuff1 not read; the explosion's smoke uses a soft disc");
        }
        return _smoke ??= SoftTexture();
    }
}
