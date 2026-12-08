// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// The engine plumes of one part (plan 277, the Godot form of the Unity <c>EngineExhaustEffect</c>): one flared tube per nozzle, drawn with the
/// project-authored <see cref="EffectShaders.Plume"/>. Which transforms emit (the engine's <c>thrustVectorTransformName</c>, every node of that name
/// in the model is a nozzle, plan 254), the style, the nozzle size, the regimes by ambient pressure, the length by throttle, the ground clip
/// and the bell exit are the shared <see cref="ExhaustRules"/>; this class places and draws them.
/// </summary>
/// <remarks>
/// <para>The plume leaves along the part frame's -Y (the clone's model -Y, docs/18 section 10.9), not along the thrust transform's own rotation. In the Godot
/// frames that is <c>clone.GlobalBasis * GodotFrames.ModelTranslationDelta((0, -1, 0))</c>: the same direction the Unity head gets from
/// <c>partRoot.TransformDirection(Vector3.down)</c>, through the one reflection of the import. The tube is drawn in the world straight from that axis,
/// the bell exit and the clipped length, so no parent scale (the part's model scale, a nozzle's own) can touch its size, which is in metres.</para>
/// <para>The tubes are not children of the part: a click picks every visible mesh under a part, and the plume is not part of the part.
/// <see cref="VesselNodes"/> keeps them in one container node of its own.</para>
/// </remarks>
public sealed class PlumeNodes
{
    /// <summary>One nozzle's plume.</summary>
    public sealed class Plume
    {
        internal Node3D Thrust = null!;

        /// <summary>Plan 385: <see cref="PoseNode"/>'s orientation in the model root's frame at rest (before any gimbal), so the exhaust can follow the nozzle's own turn.</summary>
        internal Basis PoseRest = Basis.Identity;

        /// <summary>Plan 385: the node whose turn the exhaust follows: the thrust transform when it hangs under the gimbal transform (it turns with it), else the gimbal transform itself, else null.</summary>
        internal Node3D? PoseNode;

        /// <summary>Plan 385: the engine has a gimbal and the thrust transform is the gimbal transform or below it (null: no gimbal).</summary>
        public bool? GimbalLinked { get; internal set; }
        internal MeshInstance3D Tube = null!;
        internal ShaderMaterial Material = null!;

        /// <summary>The plume style of the engine this nozzle belongs to (the propellant family; plan 357: <see cref="FlameStyle"/> is what its effects draw now).</summary>
        public PlumeStyle Style { get; internal set; }

        /// <summary>Plan 357: the flame the engine's effects draw in its current mode, or null when they define none (a jet).</summary>
        public PlumeStyle? FlameStyle { get; internal set; }

        /// <summary>The nozzle (bell exit) radius in metres.</summary>
        public double NozzleRadiusMetres { get; internal set; }

        /// <summary>Maximum thrust this nozzle makes, newtons (the engine's share); the plume length follows thrust times throttle (plan 322).</summary>
        public double MaxThrustNewtons { get; internal set; }

        /// <summary>Plan 414: 0 (sea-level-optimised nozzle) to 1 (vacuum-optimised), from the engine's atmosphereCurve (<see cref="ExhaustRules.NozzleOptimisation"/>); how much the plume over-expands in thin air.</summary>
        public double NozzleOptimisation { get; internal set; } = ExhaustRules.DefaultNozzleOptimisation;

        /// <summary>True when the width is the bell exit measured from the model; false for the thrust-based fallback radius (plan 322).</summary>
        public bool BellMeasured { get; internal set; }

        /// <summary>Plan 377: this nozzle is a plug nozzle's (aerospike): drawn as a ring plume that hugs the spike, necks in and runs on as a column (<see cref="AerospikeRules"/>).</summary>
        public bool IsRing { get; internal set; }

        /// <summary>Plan 377: the silhouette of the last <see cref="Apply"/> of a ring plume.</summary>
        public AerospikeShape RingShape { get; internal set; }

        /// <summary>Plan 385 (diagnostic): the deepest vertex of the nozzle's model below the thrust transform, metres, and the widest reach in ten equal slices of that depth.</summary>
        public double ProfileDepthMetres { get; internal set; }

        public double[] Profile { get; internal set; } = Array.Empty<double>();

        /// <summary>Metres from the thrust transform to the bell exit along the exhaust (0 when the model shows no bell; negative for a ring plume, whose lip is above it).</summary>
        public double ExitOffsetMetres { get; internal set; }

        /// <summary>The parameters of the last <see cref="Apply"/>.</summary>
        public PlumeParameters Parameters { get; internal set; }

        /// <summary>The drawn length after the ground clip, metres, from the last <see cref="Apply"/>.</summary>
        public double LengthMetres { get; internal set; }

        /// <summary>The ground distance the clip used (infinity when nothing was in reach), metres.</summary>
        public double GroundDistanceMetres { get; internal set; } = double.PositiveInfinity;

        /// <summary>The throttle of the last <see cref="Apply"/>.</summary>
        public double Throttle { get; internal set; }

        /// <summary>
        /// Plan 618: the part's plumes; with <see cref="ExitStale"/> it lets a nozzle that draws nothing (an engine that is not burning) leave its exit and direction to be worked out when somebody reads
        /// them (the jet shimmer, the harness) from the nodes as they are then, instead of reading four node transforms from the engine for every idle nozzle of every part every frame.
        /// </summary>
        internal PlumeNodes? Owner;

        internal bool ExitStale;

        /// <summary>What <see cref="PlumeNodes.Apply"/> last set on the tube's visibility (the node is read back only by <see cref="Visible"/>).</summary>
        internal bool TubeShown;

        private Vector3 _exitWorld;
        private Vector3 _exhaustWorld;

        /// <summary>World position of the bell exit (where the plume starts).</summary>
        public Vector3 ExitWorld
        {
            get
            {
                if (ExitStale)
                    Owner?.RefreshExit(this);
                return _exitWorld;
            }
            internal set => _exitWorld = value;
        }

        /// <summary>World unit direction the exhaust leaves in.</summary>
        public Vector3 ExhaustWorld
        {
            get
            {
                if (ExitStale)
                    Owner?.RefreshExit(this);
                return _exhaustWorld;
            }
            internal set => _exhaustWorld = value;
        }

        /// <summary>True while the plume is drawn.</summary>
        public bool Visible => Tube.Visible;

        /// <summary>The tube node (harness).</summary>
        public MeshInstance3D Node => Tube;

        /// <summary>The thrust transform this plume starts at.</summary>
        public Node3D ThrustNode => Thrust;
    }

    /// <summary>Plan 385 diagnostic: <c>PERIAPSIS_BELL_WIDEST=1</c> measures the bell the old way, by the widest vertex anywhere below the thrust transform (for the before pictures).</summary>
    private static readonly bool WidestVertexBell = System.Environment.GetEnvironmentVariable("PERIAPSIS_BELL_WIDEST") == "1";

    private const int Segments = 24;
    private const int Rings = 60;
    private static ArrayMesh? _sharedTube;
    private static Shader? _sharedShader;

    private readonly Node3D _clone;
    private readonly List<Plume> _plumes = new();
    private EngineFlame[] _flames = Array.Empty<EngineFlame>();

    /// <summary>Plan 391: moves the plume tubes to another container (the part's nodes were taken over by another vessel's entry).</summary>
    public void MoveTubesTo(Node3D container)
    {
        foreach (var plume in _plumes)
        {
            var old = plume.Tube.GetParent();
            if (ReferenceEquals(old, container))
                continue;
            old?.RemoveChild(plume.Tube);
            container.AddChild(plume.Tube);
        }
    }

    /// <summary>The nozzles of the part, in the order the model lists them (the thrust transform's first).</summary>
    public IReadOnlyList<Plume> Nozzles => _plumes;

    /// <summary>The plume style of the engine.</summary>
    public PlumeStyle Style { get; }

    /// <summary>Plan 377: true when the engine's nozzle is a plug nozzle (a ring plume).</summary>
    public bool RingPlume => _plumes.Count > 0 && _plumes[0].IsRing;

    /// <summary>Plan 361: true when the engine, in the mode of the last <see cref="Apply"/>, is a jet (it draws the shimmer and the vapour trail).</summary>
    public bool IsJet { get; private set; }

    private PlumeNodes(Node3D clone, PlumeStyle style)
    {
        _clone = clone;
        Style = style;
    }

    /// <summary>
    /// Plan 448: the origins, in the holder's own frame, of the thrust transforms of an engine part that its current variant shows (the editor's thrust-centre marker sits
    /// at them); empty when the part is not an engine or its model has none. The same nozzles the plumes are built on, without the flame's own anchor.
    /// </summary>
    public static List<Vector3> ThrustOrigins(Node3D holder, PartDefinition definition)
    {
        var result = new List<Vector3>();
        if (!ExhaustRules.HasEngineModule(definition))
            return result;
        Node3D? clone = null;
        foreach (var child in holder.GetChildren())
        {
            if (child is Node3D node && node.HasMeta(ModelBuilder.ModelNodeNameMeta))
            {
                clone = node;
                break;
            }
        }
        if (clone is null)
            return result;
        var nozzles = FindNozzles(clone, definition, ExhaustRules.ThrustVectorTransformName(definition));
        if (nozzles.Count == 0)
            return result;
        foreach (var nozzle in ActiveNozzles(holder, clone, nozzles))
            result.Add(RelativeTo(holder, nozzle).Origin);
        return result;
    }

    /// <summary>
    /// Builds the plumes of an engine part under <paramref name="container"/>, or returns null when the part is not an engine or the model has
    /// no transform to emit from. <paramref name="holder"/> and <paramref name="clone"/> are the part's nodes (the clone is the model root).
    /// Plan 2184: <paramref name="engineThrustFactor"/> is the part's rescale of its engine's thrust (a DLL module, TweakScale); the plume is sized by the thrust it burns.
    /// </summary>
    public static PlumeNodes? Capture(Node3D holder, Node3D clone, PartDefinition definition, Node3D container, string? gameDataDirectory = null, double engineThrustFactor = 1.0)
    {
        if (!ExhaustRules.HasEngineModule(definition))
            return null;
        var thrustName = ExhaustRules.ThrustVectorTransformName(definition);
        // Plan 357: the flame is anchored where its own effect says (a jet's smokePoint), else at the engine's thrust transform.
        var flames = new[] { EngineEffects.Resolve(definition, false), EngineEffects.Resolve(definition, true) };
        var nozzles = new List<Node3D>();
        if (!string.IsNullOrEmpty(flames[0].TransformName))
            CollectByName(clone, flames[0].TransformName!, nozzles);
        if (nozzles.Count == 0)
            nozzles = FindNozzles(clone, definition, thrustName);
        if (nozzles.Count == 0)
            return null;
        // Plan 377: only the transforms the part's current variant shows emit (the Poodle's single bell and its two bells are both in the model; a variant hides the
        // other's objects), and transforms inside one bell draw one plume.
        nozzles = ActiveNozzles(holder, clone, nozzles);

        var style = ExhaustRules.StyleOf(definition);
        // maxThrust is kilonewtons; a twin-nozzle engine's nozzles each take their share for the sizing (plan 254).
        var perNozzleNewtons = ExhaustRules.MaxThrustKilonewtons(definition) * 1000.0 * engineThrustFactor / nozzles.Count; // plan 2184: a rescaled engine's flame is its rescaled thrust
        var optimisation = ExhaustRules.NozzleOptimisation(ExhaustRules.IspRatio(definition));
        var down = DownInHolder(holder, clone);
        var plumes = new PlumeNodes(clone, style) { _flames = flames, Hydrolox = ExhaustRules.IsHydrolox(definition) };
        var vertices = new List<Vector3>();
        CollectVertices(holder, holder, PartVisibility.ShroudNames(definition), vertices);
        var origins = new List<Vector3>();
        foreach (var n in nozzles)
            origins.Add(RelativeTo(holder, n).Origin);
        for (var index = 0; index < nozzles.Count; index++)
        {
            var thrust = nozzles[index];
            var radius = ExhaustRules.NozzleRadiusMetres(perNozzleNewtons);
            var exitOffset = 0.0;
            var measured = false;
            var ring = false;
            var points = NozzlePoints(vertices, origins, index, down);
            var profile = ExhaustRules.BellProfile(points, 10, out var profileDepth);
            if (flames[0].Style is null || flames[0].Style == style)
            {
                // Plan 377: a plug nozzle (the toroidal engine) is a ring around a spike; the ring is its width and the plume starts at the ring's lip.
                if (AerospikeRules.TryMeasure(points, out var ringRadius, out var lipAbove, out _))
                {
                    ring = true;
                    measured = true;
                    radius = ringRadius;
                    exitOffset = -lipAbove;
                }
            }
            if (!ring && ExhaustRules.TryMeasureBellExit(points, radius, out var offset, out var exitRadius, WidestVertexBell, flames[0].Style == PlumeStyle.AfterburnerFlame ? 0.8 : 0.6))
            {
                measured = true;
                exitOffset = offset;
                radius = exitRadius;
            }
            // Plan 357: neighbouring nozzles of one engine (the RAPIER's four chambers) do not overlap: a plume is at most half the distance to the nearest other axis.
            if (!ring && origins.Count > 1)
            {
                var nearestAxis = double.MaxValue;
                for (var j = 0; j < origins.Count; j++)
                {
                    if (j == index)
                        continue;
                    var d = origins[j] - origins[index];
                    nearestAxis = Math.Min(nearestAxis, (d - down * d.Dot(down)).Length());
                }
                if (nearestAxis > 1e-3 && radius > 0.5 * nearestAxis)
                    radius = 0.5 * nearestAxis;
            }
            var (gimbalNode, gimbalLinked) = FindGimbalNode(clone, definition, thrust);
            var material = new ShaderMaterial { Shader = SharedShader };
            SelectLook(material, flames[0].Style ?? style, ring, plumes.Hydrolox);
            SetColours(material, flames[0].Style ?? style, plumes.Hydrolox && !ring);
            if (ring)
                SetRingColours(material);
            var tube = new MeshInstance3D
            {
                Name = "EnginePlume",
                Mesh = SharedTube,
                MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false,
                ExtraCullMargin = 4096f,
            };
            container.AddChild(tube);
            plumes._plumes.Add(new Plume { Owner = plumes, Thrust = thrust, Style = style, Tube = tube, Material = material, NozzleRadiusMetres = radius, ExitOffsetMetres = exitOffset, MaxThrustNewtons = perNozzleNewtons, NozzleOptimisation = optimisation, BellMeasured = measured, IsRing = ring, Profile = profile, ProfileDepthMetres = profileDepth, PoseRest = RelativeTo(clone, gimbalLinked ? thrust : gimbalNode ?? thrust).Basis.Orthonormalized(), PoseNode = gimbalNode is null ? null : gimbalLinked ? thrust : gimbalNode, GimbalLinked = gimbalNode is null ? null : gimbalLinked });
        }
        // Plan 1444: effect models of the part's own (a modded engine's plume and glow) draw as particles from the emitters inside them.
        plumes.ModelEmitters = ModelEmitterNodes.ForEngine(clone, definition, gameDataDirectory, nozzles);
        return plumes;
    }

    /// <summary>Plan 1444: the particle emitters of the engine's own effect models (null for every part that names none, the stock ones included).</summary>
    public ModelEmitterNodes? ModelEmitters { get; private set; }

    /// <summary>
    /// Poses and draws every nozzle for this frame. <paramref name="throttle"/> is the part's throttle (0 for an engine that is not burning),
    /// <paramref name="ambientPressureAtm"/> the static pressure at the vessel. <paramref name="groundProbe"/> casts a ray against the drawn
    /// facilities (the first hit's point); <paramref name="radarAltitudeMetres"/> is the height of the centre of mass over the terrain and
    /// <paramref name="radialUp"/> the world up there, for the terrain below.
    /// </summary>
    public void Apply(bool firing, double throttle, double ambientPressureAtm, Func<Vector3, Vector3, Vector3?>? groundProbe,
        double radarAltitudeMetres, Vector3 radialUp, Vector3 vesselOrigin, double timeSeconds, bool secondaryMode = false)
    {
        ModelEmitters?.Apply(throttle, firing, secondaryMode);
        // Plan 618: read from the engine only when a nozzle draws (the exit and direction of the others are worked out when read, RefreshExit).
        Vector3? restDownNow = null;
        // Plan 357: what the engine's effects draw in this mode (a jet draws no flame; the dual-mode engine's two modes differ).
        var flame = _flames.Length == 0 ? new EngineFlame(Style, null, Array.Empty<(double, double)>(), false) : _flames[secondaryMode ? 1 : 0];
        var drawn = flame.Style ?? Style;
        IsJet = JetTrailRules.IsJet(Style, flame.Style);
        foreach (var plume in _plumes)
        {
            if (plume.FlameStyle != flame.Style)
            {
                plume.FlameStyle = flame.Style;
                if (flame.Style is { } changed)
                {
                    SelectLook(plume.Material, changed, plume.IsRing, Hydrolox);
                    SetColours(plume.Material, changed, Hydrolox && !plume.IsRing);
                    if (plume.IsRing)
                        SetRingColours(plume.Material);
                }
            }
            var p = flame.Style is null
                ? default
                : plume.IsRing
                    ? RingParameters(plume, throttle, firing, ambientPressureAtm)
                    : drawn is PlumeStyle.AfterburnerFlame or PlumeStyle.ShockBlue or PlumeStyle.ShockRed
                    ? ExhaustRules.EvaluateFlame(drawn, plume.MaxThrustNewtons, throttle, firing, ambientPressureAtm, flame.EmissionAt(throttle))
                    : ExhaustRules.EvaluateFromThrust(drawn, plume.MaxThrustNewtons, throttle, firing, ambientPressureAtm, ExpandOld ? null : plume.NozzleOptimisation);
            plume.Parameters = p;
            plume.Throttle = throttle;
            if (plume.TubeShown != p.Visible)
            {
                plume.Tube.Visible = p.Visible;
                plume.TubeShown = p.Visible;
            }
            if (!p.Visible)
            {
                // Plan 361: the exit and the exhaust direction are kept even while no flame is drawn (a jet's shimmer and trail start there); plan 618: as of when they are read.
                plume.ExitStale = true;
                plume.LengthMetres = 0.0;
                continue;
            }
            // Plan 385: the exhaust leaves along the nozzle's own turn (the gimbal), not the part's fixed -Y.
            restDownNow ??= RestDown();
            var down = ExhaustDirection(plume, restDownNow.Value);
            var exit = plume.Thrust.GlobalPosition + down * (float)plume.ExitOffsetMetres;
            plume.ExitStale = false;
            plume.ExitWorld = exit;
            plume.ExhaustWorld = down;

            var distance = double.PositiveInfinity;
            // The facility ray first, only when the ground can be near (the pad and its trench are under 300 m): where a facility lies below the bell
            // it is the ground (the flame trench runs 11 m below the deck, under the terrain's own surface, which the site lowers). Only where no
            // facility is hit is the ground the terrain, from the radar altitude and the plume's angle to the local up.
            if (radarAltitudeMetres < 300.0 && groundProbe?.Invoke(exit, down) is { } hit)
                distance = (hit - exit).Length();
            else if (radialUp.LengthSquared() > 0.5 && double.IsFinite(radarAltitudeMetres))
            {
                var height = radarAltitudeMetres + (exit - vesselOrigin).Dot(radialUp);
                distance = ExhaustRules.DistanceToGroundAlongAxis(height, down.Dot(-radialUp));
            }
            var length = ExhaustRules.ClipToGround(p.LengthMetres, plume.NozzleRadiusMetres, distance);
            plume.LengthMetres = length;
            plume.GroundDistanceMetres = distance;
            if (plume.IsRing)
                plume.RingShape = AerospikeRules.ShapeAt(ambientPressureAtm, plume.NozzleRadiusMetres);

            // Local +Y runs against the exhaust, so the tube (authored along -Y) leaves along it; right-handed.
            var ey = -down;
            var reference = Math.Abs(ey.Dot(Vector3.Up)) > 0.99 ? Vector3.Right : Vector3.Up;
            var ex = reference.Cross(ey).Normalized();
            var ez = ex.Cross(ey);
            var r = (float)(plume.NozzleRadiusMetres * (plume.IsRing ? 1.0 : EngineEffects.WidthScale(drawn)));
            plume.Tube.GlobalTransform = new Transform3D(new Basis(ex * r, ey * (float)length, ez * r), exit);

            var flicker = ExhaustRules.Flicker(timeSeconds);
            plume.Material.SetShaderParameter("spread", (float)p.Spread);
            plume.Material.SetShaderParameter("expand", (float)p.Expansion);
            plume.Material.SetShaderParameter("intensity", (float)(p.Intensity * flicker));
            plume.Material.SetShaderParameter("diamonds", (float)p.DiamondStrength);
            // Plan 566: the white-hot spot at the exit spans about two bell widths, whatever the plume's length.
            plume.Material.SetShaderParameter("near_gain", plume.IsRing ? 0.0f : 1.0f);
            plume.Material.SetShaderParameter("near_len", (float)Math.Clamp(1.5 * plume.NozzleRadiusMetres / Math.Max(length, 1e-3), 0.02, 0.3));
            if (plume.IsRing)
            {
                var shape = plume.RingShape;
                plume.Material.SetShaderParameter("ring_shape", 1.0f);
                plume.Material.SetShaderParameter("waist_t", (float)Math.Min(0.8, shape.WaistMetres / Math.Max(length, 1e-3)));
                plume.Material.SetShaderParameter("k_waist", (float)shape.WaistRatio);
                plume.Material.SetShaderParameter("k_col", (float)shape.ColumnRatio);
                plume.Material.SetShaderParameter("k_tail", (float)shape.TailRatio);
            }
        }
    }

    /// <summary>
    /// Plan 385: the exhaust direction of one nozzle: the part's own -Y turned by how far the nozzle's pose node has turned from its rest orientation (both in the model root's frame, so the part's
    /// own place in the world drops out). With no gimbal the node never turns and this is <paramref name="restDown"/>.
    /// </summary>
    /// <summary>Plan 385 diagnostic: <c>PERIAPSIS_PLUME_FIXED_AXIS=1</c> draws the old plume, on the part's fixed axis whatever the gimbal does (for the before pictures).</summary>
    private static readonly bool FixedAxis = System.Environment.GetEnvironmentVariable("PERIAPSIS_PLUME_FIXED_AXIS") == "1";

    /// <summary>Plan 414 diagnostic: <c>PERIAPSIS_PLUME_EXPAND_OLD=1</c> draws the plan 322 plume (a 1.2 bloom in vacuum, whatever the nozzle), for the before pictures.</summary>
    private static readonly bool ExpandOld = System.Environment.GetEnvironmentVariable("PERIAPSIS_PLUME_EXPAND_OLD") == "1";

    /// <summary>The part's own -Y in the world (the exhaust direction before a nozzle's own turn).</summary>
    private Vector3 RestDown() => (_clone.GlobalBasis * GodotFrames.ModelTranslationDelta(new Vector3(0, -1, 0))).Normalized();

    /// <summary>Plan 618: works out the exit and direction of a nozzle that drew nothing at its last <see cref="Apply"/>, from the nodes as they are now (the same values <see cref="Apply"/> sets for a nozzle that draws).</summary>
    internal void RefreshExit(Plume plume)
    {
        if (!GodotObject.IsInstanceValid(_clone) || !GodotObject.IsInstanceValid(plume.Thrust) || !plume.Thrust.IsInsideTree() || !_clone.IsInsideTree())
            return;
        plume.ExitStale = false;
        var down = ExhaustDirection(plume, RestDown());
        plume.ExitWorld = plume.Thrust.GlobalPosition + down * (float)plume.ExitOffsetMetres;
        plume.ExhaustWorld = down;
    }

    private Vector3 ExhaustDirection(Plume plume, Vector3 restDown)
    {
        if (FixedAxis || plume.PoseNode is not { } pose || !GodotObject.IsInstanceValid(pose))
            return restDown;
        var cloneBasis = _clone.GlobalBasis.Orthonormalized();
        var relative = cloneBasis.Inverse() * pose.GlobalBasis.Orthonormalized();
        var turn = relative * plume.PoseRest.Inverse();
        return (cloneBasis * turn * (cloneBasis.Inverse() * restDown)).Normalized();
    }

    /// <summary>
    /// Plan 385: the model node the part's gimbal turns (<c>gimbalTransformName</c>) and whether the thrust transform turns with it (it is that node or below it). Null when the engine has no
    /// gimbal or the model has no such node. Of several nodes of that name, the one the thrust transform hangs under.
    /// </summary>
    private static (Node3D? Node, bool Linked) FindGimbalNode(Node3D clone, PartDefinition definition, Node3D thrust)
    {
        if (!EnginePartData.TryParseGimbal(definition, out var gimbals) || gimbals.Count == 0)
            return (null, false);
        Node3D? first = null;
        foreach (var spec in gimbals)
        {
            if (string.IsNullOrEmpty(spec.GimbalTransformName))
                continue;
            var found = new List<Node3D>();
            CollectByName(clone, spec.GimbalTransformName, found);
            foreach (var node in found)
            {
                first ??= node;
                for (Node? a = thrust; a is not null && !ReferenceEquals(a, clone); a = a.GetParent())
                {
                    if (ReferenceEquals(a, node))
                        return (node, true);
                }
            }
        }
        return (first, false);
    }

    /// <summary>Plan 570 diagnostic: <c>PERIAPSIS_PLUME_LIQUID_OFF=1</c> draws kerosene plumes with the additive look (for the frame-cost baseline).</summary>
    private static readonly bool LiquidOff = System.Environment.GetEnvironmentVariable("PERIAPSIS_PLUME_LIQUID_OFF") == "1";

    /// <summary>Plan 570: a liquid fuel and oxidizer (kerosene-class) flame uses the blended plume (opaque white exit, soot streaks); every other style and the ring plume keep the additive one.</summary>
    private static void SelectLook(ShaderMaterial material, PlumeStyle style, bool ring, bool hydrolox = false)
    {
        // Plan 597: the Vector's config lists liquid fuel only (LiquidFuelOnly): a hydrolox engine draws its look in either liquid style.
        var hydro = hydrolox && !ring && style is PlumeStyle.LiquidFuelOxidizer or PlumeStyle.LiquidFuelOnly;
        var liquid = style == PlumeStyle.LiquidFuelOxidizer && !ring && !LiquidOff;
        var want = hydro ? HydroloxShader : liquid ? LiquidShader : SharedShader;
        if (!ReferenceEquals(material.Shader, want))
            material.Shader = want;
    }

    /// <summary>Plan 597: true when the part is one of the hydrolox engines (<see cref="ExhaustRules.IsHydrolox"/>): its kerosene-class flame draws the hydrolox look.</summary>
    public bool Hydrolox { get; private init; }

    private static void SetColours(ShaderMaterial material, PlumeStyle style, bool hydrolox = false)
    {
        var (core, edge) = hydrolox && style is PlumeStyle.LiquidFuelOxidizer or PlumeStyle.LiquidFuelOnly ?ExhaustRules.HydroloxColours : ExhaustRules.Colours(style);
        material.SetShaderParameter("core_color", new Vector3((float)core.R, (float)core.G, (float)core.B));
        material.SetShaderParameter("edge_color", new Vector3((float)edge.R, (float)edge.G, (float)edge.B));
    }

    private static void SetRingColours(ShaderMaterial material)
    {
        var (core, edge) = AerospikeRules.Colours();
        material.SetShaderParameter("core_color", new Vector3((float)core.R, (float)core.G, (float)core.B));
        material.SetShaderParameter("edge_color", new Vector3((float)edge.R, (float)edge.G, (float)edge.B));
    }

    /// <summary>The ring plume's parameters (plan 377): the thrust-based length times the ring plume's scale, no diamonds, the regime as for any plume.</summary>
    private static PlumeParameters RingParameters(Plume plume, double throttle, bool firing, double ambientPressureAtm)
    {
        var p = ExhaustRules.EvaluateFromThrust(plume.Style, plume.MaxThrustNewtons, throttle, firing, ambientPressureAtm);
        return p with { LengthMetres = AerospikeRules.LengthMetres(plume.MaxThrustNewtons * Math.Clamp(throttle, 0.0, 1.0), ambientPressureAtm), DiamondStrength = 0.0, Spread = 1.0, Intensity = p.Intensity * 0.6 };
    }

    /// <summary>Hides every plume (the part is gone or the effects are off).</summary>
    public void HideAll()
    {
        foreach (var plume in _plumes)
            plume.Tube.Visible = false;
        ModelEmitters?.HideAll();
    }

    // ---- nozzles ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The nodes that emit: the model transform the engine names, and every other node of that name in the model (a twin-nozzle engine, plan 254);
    /// else the gimbal transform; else the lowest direct child of the model root; else the root itself (the Unity head's cascade).
    /// </summary>
    private static List<Node3D> FindNozzles(Node3D clone, PartDefinition definition, string? thrustName)
    {
        var found = new List<Node3D>();
        if (!string.IsNullOrEmpty(thrustName))
        {
            CollectByName(clone, thrustName, found);
            if (found.Count > 0)
                return found;
        }
        if (EnginePartData.TryParseGimbal(definition, out var gimbals) && gimbals.Count > 0 && !string.IsNullOrEmpty(gimbals[0].GimbalTransformName))
        {
            CollectByName(clone, gimbals[0].GimbalTransformName, found);
            if (found.Count > 0)
            {
                found.RemoveRange(1, found.Count - 1);
                return found;
            }
        }
        Node3D? lowest = null;
        var lowestY = double.MaxValue;
        foreach (var child in GodotClipTree.Children(clone))
        {
            var y = GodotFrames.ToModelTrs(child.Transform).Position.Y;
            if (y < lowestY)
            {
                lowestY = y;
                lowest = child;
            }
        }
        found.Add(lowest ?? clone);
        return found;
    }

    /// <summary>Plan 377: the nozzles with no hidden object (a variant's, a shroud's) on the way up to the part, minus any that sits inside the bell of one already kept (lateral distance under <see cref="SameBellMetres"/>).</summary>
    internal static List<Node3D> ActiveNozzles(Node3D holder, Node3D clone, List<Node3D> nozzles)
    {
        var down = DownInHolder(holder, clone);
        var kept = new List<Node3D>();
        var keptOrigins = new List<Vector3>();
        foreach (var n in nozzles)
        {
            var hidden = false;
            for (Node? a = n; a is Node3D a3 && !ReferenceEquals(a, holder); a = a.GetParent())
            {
                if (!a3.Visible)
                {
                    hidden = true;
                    break;
                }
            }
            if (hidden)
                continue;
            var origin = RelativeTo(holder, n).Origin;
            var duplicate = false;
            foreach (var other in keptOrigins)
            {
                var d = origin - other;
                if ((d - down * d.Dot(down)).Length() < SameBellMetres)
                    duplicate = true;
            }
            if (duplicate)
                continue;
            kept.Add(n);
            keptOrigins.Add(origin);
        }
        return kept.Count > 0 ? kept : nozzles;
    }

    /// <summary>Two thrust transforms closer than this (across the exhaust axis) are in the same bell.</summary>
    private const double SameBellMetres = 0.05;

    internal static void CollectByName(Node3D node, string name, List<Node3D> into)
    {
        if (node.HasMeta(ModelBuilder.ModelNodeNameMeta) && node.GetMeta(ModelBuilder.ModelNodeNameMeta).AsString() == name)
            into.Add(node);
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D n && n.HasMeta(ModelBuilder.ModelNodeNameMeta))
                CollectByName(n, name, into);
        }
    }

    // ---- bell exit -------------------------------------------------------------------------------------------

    /// <summary>The transform of a node relative to an ancestor, from the local transforms (the part is not posed yet when it is built).</summary>
    private static Transform3D RelativeTo(Node3D ancestor, Node3D node)
    {
        var t = Transform3D.Identity;
        for (Node? n = node; n is Node3D n3 && !ReferenceEquals(n, ancestor); n = n.GetParent())
            t = n3.Transform * t;
        return t;
    }

    /// <summary>The exhaust direction in the holder's own frame (the clone's model -Y).</summary>
    private static Vector3 DownInHolder(Node3D holder, Node3D clone) =>
        (RelativeTo(holder, clone).Basis * GodotFrames.ModelTranslationDelta(new Vector3(0, -1, 0))).Normalized();

    /// <summary>
    /// The bell of one nozzle (plan 322): the vertices of the part's visible meshes that lie nearer this nozzle's axis than any other nozzle's
    /// (a twin or a four-nozzle engine keeps each bell to itself), as (metres below the thrust transform, metres from its axis), measured by <see cref="ExhaustRules.TryMeasureBellExit"/> or, for a plug nozzle, <see cref="AerospikeRules.TryMeasure"/>.
    /// </summary>
    private static List<(double Below, double Lateral)> NozzlePoints(List<Vector3> vertices, IReadOnlyList<Vector3> origins, int index, Vector3 down)
    {
        var origin = origins[index];
        var points = new List<(double Below, double Lateral)>();
        foreach (var v in vertices)
        {
            var q = v - origin;
            var below = q.Dot(down);
            var lateral = (q - down * below).Length();
            var nearest = true;
            for (var i = 0; i < origins.Count && nearest; i++)
            {
                if (i == index)
                    continue;
                var r = v - origins[i];
                if ((r - down * r.Dot(down)).Length() < lateral - 1e-6)
                    nearest = false;
            }
            if (nearest)
                points.Add((below, lateral));
        }
        return points;
    }

    /// <summary>Every vertex of the part's drawn meshes in the holder's frame; a hidden object (a variant not shown, a collider) and the engine shroud (it encloses the bell; the plume leaves the bell) are skipped.</summary>
    private static void CollectVertices(Node3D holder, Node node, HashSet<string> shrouds, List<Vector3> points)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D { Visible: false } || shrouds.Contains(child.Name.ToString()))
                continue;
            if (child is MeshInstance3D { Mesh: { } mesh } instance)
            {
                var toHolder = RelativeTo(holder, instance);
                foreach (var v in mesh.GetFaces())
                    points.Add(toHolder * v);
            }
            if (child is Node3D)
                CollectVertices(holder, child, shrouds, points);
        }
    }

    // ---- shared resources ------------------------------------------------------------------------------------

    private static Shader? _liquidShader;
    private static Shader LiquidShader => _liquidShader ??= new Shader { Code = EffectShaders.PlumeLiquid };

    private static Shader? _hydroloxShader;
    private static Shader HydroloxShader => _hydroloxShader ??= new Shader { Code = EffectShaders.PlumeHydrolox };

    private static Shader SharedShader => _sharedShader ??= new Shader { Code = EffectShaders.Plume };

    /// <summary>A unit tube along -Y: radius 1 at y = 0 (the nozzle), y = -1 at the tail. UV: x around, y along.</summary>
    internal static ArrayMesh SharedTube
    {
        get
        {
            if (_sharedTube is not null)
                return _sharedTube;
            var verts = new Vector3[(Segments + 1) * (Rings + 1)];
            var normals = new Vector3[verts.Length];
            var uvs = new Vector2[verts.Length];
            for (var ring = 0; ring <= Rings; ring++)
            {
                var t = (float)ring / Rings;
                for (var s = 0; s <= Segments; s++)
                {
                    var a = s * Mathf.Pi * 2f / Segments;
                    var i = ring * (Segments + 1) + s;
                    verts[i] = new Vector3(Mathf.Cos(a), -t, Mathf.Sin(a));
                    normals[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    uvs[i] = new Vector2((float)s / Segments, t);
                }
            }
            var indices = new int[Segments * Rings * 6];
            var k = 0;
            for (var ring = 0; ring < Rings; ring++)
            {
                for (var s = 0; s < Segments; s++)
                {
                    var a0 = ring * (Segments + 1) + s;
                    var b0 = a0 + Segments + 1;
                    indices[k++] = a0; indices[k++] = b0; indices[k++] = a0 + 1;
                    indices[k++] = a0 + 1; indices[k++] = b0; indices[k++] = b0 + 1;
                }
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            // The flare widens the tube in the shader, past the authored bounds.
            mesh.CustomAabb = new Aabb(new Vector3(-6, -1.2f, -6), new Vector3(12, 1.4f, 12));
            _sharedTube = mesh;
            return mesh;
        }
    }
}
