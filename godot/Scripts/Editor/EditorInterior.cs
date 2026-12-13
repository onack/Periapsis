// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.GodotHead;

/// <summary>
/// The building interior of the vessel editor (plan 276): the assembly building's or the hangar's room from the install, drawn around the build volume. The room's extraction
/// (<see cref="EditorInteriorCatalogue.ExtractInterior"/>, a few hundred milliseconds) runs on a worker thread; the shared <see cref="EditorInteriorLayout"/> then works out where the room
/// goes (its shift, the floor, the build volume's anchor height, the key lights, the camera frame) and the object tree is built under a per-frame budget by <see cref="FacilityTreeBuild"/>
/// (the space centre's builder, with the batched-object rule of an interior). The room is drawn in the Unity-numbered world mirrored once in X, as the editor's parts are
/// (<see cref="EditorFrames"/>): the holder's basis is the sim-to-Godot rotation's inverse and its origin the layout's shift, mirrored. It sits on the editor's own visual layer and is lit by the interior's own lights (plan 318: all of them, by <see cref="EditorLightRules"/>) and the editor's ambient.
/// </summary>
public sealed partial class EditorInterior : Node3D
{
    /// <summary>Per-frame budget for building room objects, in milliseconds.</summary>
    public const double BudgetMilliseconds = 6.0;

    /// <summary>Plan 420: the budget while the loading screen is up (the room is the thing it is waiting for), ms.</summary>
    public const double LoadingBudgetMilliseconds = 40.0;

    private static ulong BudgetMicroseconds => (ulong)((Ui.LoadingScreen.Current is not null ? LoadingBudgetMilliseconds : BudgetMilliseconds) * 1000.0);

    /// <summary>The tier of the room (the Unity editor builds tier 1).</summary>
    public const int Tier = 1;

    private readonly string _dataDirectory;
    private readonly EditorFacility _facility;
    private readonly Action<string> _log;
    private Task<(FacilityModelResult Result, EditorInteriorPlan Plan)>? _extract;
    private FacilityTreeBuild? _tree;
    private FacilityTextures? _textures;
    private Node3D? _holder;
    private readonly List<Light3D> _lights = new();
    private readonly List<Light3D> _keyLights = new();
    private ulong _startedMs;

    private readonly int _tier;
    private Node3D? _rootHolder;

    /// <param name="tier">Plan 546: the facility level whose room is built (1 to 3); the default is <see cref="Tier"/>.</param>
    public EditorInterior(string dataDirectory, EditorFacility facility, Action<string> log, int tier = Tier)
    {
        _dataDirectory = dataDirectory;
        _facility = facility;
        _log = log;
        _tier = tier;
        Name = "Interior";
    }

    /// <summary>Env <c>PERIAPSIS_EDITOR_AMBIENT=off</c> (harness): the room is built without its ambient figures.</summary>
    public const string AmbientVariable = "PERIAPSIS_EDITOR_AMBIENT";

    /// <summary>Plan 546: the scene's own animations that play on their own (the tier-3 rooms' truck loops and elevators, the lamps' flicker), available once the room is built.</summary>
    public IReadOnlyList<FacilityAnimator> Animators => _tree?.Animators ?? Array.Empty<FacilityAnimator>();

    /// <summary>The tier of the room this interior builds.</summary>
    public int BuiltTier => _tier;

    /// <summary>Plan 546: the ambient figures of the building (the ground crew, mechanics and scientists), read from the room's own scene; null before <see cref="Begin"/>.</summary>
    public EditorAmbientFigures? Ambient { get; private set; }

    /// <summary>Raised once the room is built and lit (the plan is the shared layout's).</summary>
    public event Action<EditorInteriorPlan>? RoomReady;

    /// <summary>The extraction the room was built from (materials, lights), or null until it finished.</summary>
    public FacilityModelResult? Extraction { get; private set; }

    /// <summary>The shared layout of the room, or null until the extraction finished.</summary>
    public EditorInteriorPlan? Plan { get; private set; }

    /// <summary>True once the room is built and lit.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Objects built so far.</summary>
    public int Objects => _tree?.Objects ?? 0;

    /// <summary>The room's node (the shift applied), or null.</summary>
    public Node3D? Holder => _holder;

    /// <summary>The authored lights the shared rule chose (plan 318), in the interior's order.</summary>
    public IReadOnlyList<EditorKeptLight> Chosen { get; private set; } = Array.Empty<EditorKeptLight>();

    /// <summary>The key rig's lights (empty when the authored lights light the build centre).</summary>
    public IReadOnlyList<EditorRigLight> Rig { get; private set; } = Array.Empty<EditorRigLight>();

    /// <summary>Every light drawn: the chosen authored ones, then the rig's.</summary>
    public IReadOnlyList<Light3D> Lights => _lights;

    private bool _hallHidden;
    private double _buildingScale = 1.0;
    private Transform3D? _rootBase;
    private readonly Dictionary<Light3D, (Transform3D Transform, double Range)> _lightBase = new();

    /// <summary>
    /// Plan 2340: the factor a mod scales the building by (the hangar extender with its building shown). The room's root object takes it on its own scale,
    /// as the original scales that object, so the building grows about the root's pivot; the room's lights move out from that pivot and their ranges grow by
    /// the same factor. One gives the room as built. Applied again when the room finishes building.
    /// </summary>
    public double BuildingScale
    {
        get => _buildingScale;
        set
        {
            if (Math.Abs(value - _buildingScale) < 1e-9)
                return;
            _buildingScale = value;
            ApplyBuildingScale();
        }
    }

    private void ApplyBuildingScale()
    {
        if (_holder is null || _rootHolder is null || !IsReady)
            return;
        _rootBase ??= _rootHolder.Transform;
        var s = (float)_buildingScale;
        var root = _rootBase.Value;
        _rootHolder.Transform = new Transform3D(root.Basis.Scaled(new Vector3(s, s, s)), root.Origin);
        // The pivot in this node's frame (the lights' frame): the root object's origin through the holder.
        var pivot = _holder.Transform * root.Origin;
        foreach (var light in _lights)
        {
            if (!_lightBase.TryGetValue(light, out var kept))
            {
                kept = (light.Transform, light is OmniLight3D o ? o.OmniRange : light is SpotLight3D sp ? sp.SpotRange : 0.0);
                _lightBase[light] = kept;
            }
            light.Transform = new Transform3D(kept.Transform.Basis, pivot + (kept.Transform.Origin - pivot) * s);
            if (light is OmniLight3D omni)
                omni.OmniRange = (float)(kept.Range * s);
            else if (light is SpotLight3D spot)
                spot.SpotRange = (float)(kept.Range * s);
        }
    }

    /// <summary>
    /// Plan 2340: false hides the room's model (a mod turned the building off, the hangar extender's widened view); its lights stay, so the craft is still
    /// lit. Kept for a room that is still being built.
    /// </summary>
    public bool HallVisible
    {
        get => !_hallHidden;
        set
        {
            _hallHidden = !value;
            if (_holder is not null && _holder.IsInsideTree())
                _holder.Visible = value;
        }
    }

    /// <summary>The key lights (plan 383): the lamps above the build that cast shadows at a graphics level above Off, in the order of <see cref="EditorLightRules.KeyLightIndices"/>, or the one synthetic light.</summary>
    public IReadOnlyList<Light3D> KeyLights => _keyLights;

    /// <summary>The shadow profile in force (<see cref="ApplyShadows"/>).</summary>
    public EditorShadowProfile Shadows { get; private set; } = new(0, false, 0);

    /// <summary>The seconds from the start of the extraction to the room being ready (0 before).</summary>
    public double ReadySeconds { get; private set; }

    /// <summary>Starts the extraction.</summary>
    public void Begin()
    {
        _startedMs = Time.GetTicksMsec();
        _extract = Task.Run(() =>
        {
            var result = EditorInteriorCatalogue.ExtractInterior(_dataDirectory, _facility, _tier);
            return (result, EditorInteriorLayout.Plan(result, _facility));
        });
        // Plan 546: the ambient figures are read in parallel with the room (they are built once the room is). Env PERIAPSIS_EDITOR_AMBIENT=off leaves them out (harness: the baseline of a frame-cost comparison).
        if (System.Environment.GetEnvironmentVariable(AmbientVariable) != "off")
        {
            Ambient = new EditorAmbientFigures(_dataDirectory, _facility, _tier, _log);
            Ambient.Begin();
        }
    }

    public override void _Process(double delta)
    {
        if (IsReady)
        {
            if (_oblique is not null && ++_readyFrames == 20)
                KeepObliqueUnderRoof();
            return;
        }
        if (_tree is null)
        {
            if (_extract is not { IsCompleted: true } done)
                return;
            _extract = null;
            Start(done);
            return;
        }
        _tree.Step(Time.GetTicksUsec() + BudgetMicroseconds);
        if (_tree.Done)
            Finish();
    }

    private void Start(Task<(FacilityModelResult Result, EditorInteriorPlan Plan)> done)
    {
        if (done.IsFaulted)
        {
            _log($"[Periapsis.Godot] editor interior failed to extract: {done.Exception?.GetBaseException().Message}");
            return;
        }
        var (result, plan) = done.Result;
        if (result.RootNode is not { } root || !plan.HasRoom)
        {
            _log($"[Periapsis.Godot] editor interior: no room found for {_facility} tier {_tier}");
            return;
        }
        Plan = plan;
        Extraction = result;
        // Room frame -> editor world: the Unity world mirrored once in X. A node's chain gives F·(T·v) with F = M·S the import map, so a holder with basis M^-1 and the mirrored shift
        // takes it to S·(shift + T·v).
        _holder = new Node3D
        {
            Name = $"{_facility}_Tier{_tier}",
            Transform = new Transform3D(GodotFrames.SimBasis.Inverse(), new Vector3(-(float)plan.OffsetX, (float)plan.OffsetY, (float)plan.OffsetZ)),
        };
        // The room is built detached and joins the scene when it is whole (and on the editor's layer), so no frame shows a half-built or wrongly-layered room.
        // The root object takes its own transform too (the Unity loader builds it so).
        var rootHolder = new Node3D
        {
            Name = string.IsNullOrEmpty(root.Name) ? "root" : root.Name,
            Transform = GodotFrames.ModelNodeTransform(
                new Vector3(root.Position[0], root.Position[1], root.Position[2]),
                new Quaternion(root.Rotation[0], root.Rotation[1], root.Rotation[2], root.Rotation[3]),
                new Vector3(root.Scale[0], root.Scale[1], root.Scale[2])),
        };
        _holder.AddChild(rootHolder);
        _rootHolder = rootHolder;
        _textures = new FacilityTextures(_dataDirectory, _log);
        _tree = new FacilityTreeBuild(rootHolder, result, _textures, batchedInRootSpace: true);
        _tree.Step(Time.GetTicksUsec() + BudgetMicroseconds);
    }

    private void Finish()
    {
        if (_holder is null || Plan is null)
            return;
        SetLayer(_holder);
        // Plan 546: the ambient figures hang from the room's root object (their own layer and no shadows are theirs to set), so they take its transform, the mirror and the shift.
        if (Ambient is not null && _rootHolder is not null)
            _rootHolder.AddChild(Ambient);
        AddChild(_holder);
        _holder.Visible = !_hallHidden;
        BuildWalls();
        // Plan 318: every authored positional light (up to the rule's cap) with its own type, colour, range and angle, and the build volume's key rig when they leave the craft dark.
        // The earlier four kept lights with a brightening (plan 276, the Unity editor's rule) left the hall dark; the clustered renderer takes them all.
        Chosen = EditorLightRules.Select(Plan.AllLights);
        // Plan 383: the key lights. The oblique one (first, so it is the one that casts at the Low level) stands on the bearing of the strongest ceiling lamp over the build, and that lamp is the second.
        var keyIndices = EditorLightRules.KeyLightIndices(Chosen, Plan.AnchorY, EditorLightRules.MaxAuthoredKeys);
        var lampBearing = keyIndices.Count > 0 ? Chosen[keyIndices[0]] : null;
        var oblique = EditorLightRules.ObliqueKey(
            Plan.Volume, Plan.AnchorY, lampBearing?.WorldX ?? 0.0, lampBearing?.WorldZ ?? 0.0,
            lampBearing is null ? EditorLightRules.ObliqueMaxDistance : Math.Sqrt(lampBearing.WorldX * lampBearing.WorldX + Math.Pow(lampBearing.WorldY - Plan.AnchorY, 2) + lampBearing.WorldZ * lampBearing.WorldZ));
        if (oblique is not null)
        {
            var spot = new SpotLight3D
            {
                Name = oblique.Name, SpotRange = (float)oblique.Range, SpotAngle = (float)oblique.HalfAngle, SpotAttenuation = (float)EditorLightRules.KeyAttenuation, LightEnergy = (float)oblique.Energy,
                Layers = EditorPartModels.EditorLayer, LightCullMask = EditorPartModels.EditorLayer,
            };
            var position = new Vector3(-(float)oblique.X, (float)oblique.Y, (float)oblique.Z);
            var target = new Vector3(0f, (float)Plan.AnchorY, 0f);
            spot.Transform = new Transform3D(Basis.LookingAt(target - position, Vector3.Up), position);
            _oblique = spot;
            _obliqueTarget = target;
            AddChild(spot);
            _lights.Add(spot);
            _keyLights.Add(spot);
        }
        for (var i = 0; i < Chosen.Count; i++)
        {
            var isKey = keyIndices.Contains(i);
            var light = BuildLight(Chosen[i], isKey);
            if (light is null)
                continue;
            AddChild(light);
            _lights.Add(light);
            if (isKey)
                _keyLights.Add(light);
        }
        Rig = EditorLightRules.KeyRig(Chosen, Plan.Volume, Plan.AnchorY);
        foreach (var rig in Rig)
        {
            var light = new OmniLight3D { Name = rig.Name, OmniRange = (float)rig.Range, OmniAttenuation = 1f, LightEnergy = (float)rig.Energy, Layers = EditorPartModels.EditorLayer, LightCullMask = EditorPartModels.EditorLayer, ShadowEnabled = false, Position = new Vector3(-(float)rig.X, (float)rig.Y, (float)rig.Z) };
            AddChild(light);
            _lights.Add(light);
        }
        ApplyShadows(_shadowLevel);
        IsReady = true;
        if (Math.Abs(_buildingScale - 1.0) > 1e-9)
            ApplyBuildingScale();
        ReadySeconds = (Time.GetTicksMsec() - _startedMs) / 1000.0;
        _log($"[Periapsis.Godot] editor interior ready: {_facility} tier {_tier}, {Objects} objects, {_lights.Count} lights, floor {Plan.FloorHeight.ToString("F2", CultureInfo.InvariantCulture)} m (shifted to 0), "
            + $"assembly origin {Plan.AnchorY.ToString("F1", CultureInfo.InvariantCulture)} m up, {_textures?.Unavailable ?? 0} textures without a Godot loader, {ReadySeconds.ToString("F1", CultureInfo.InvariantCulture)} s");
        RoomReady?.Invoke(Plan);
    }

    /// <summary>
    /// Plan 538: the key lights' shadow bias (m of depth in the light's view). The assembly building's floor is several layers of coplanar slabs, decals and rails within a few centimetres of
    /// one another, and at the earlier 0.04 they shadowed one another in broad stripes across the whole floor, the look of a row of fixtures' shadows under a lamp that should light it; 0.5 is where
    /// those stripes are gone (0.04 with a normal bias of 3 did not remove them), and what stays is the craft's, the towers' and the props' shadows. The craft's own self-shadow is of parts a
    /// metre or more apart, kept.
    /// </summary>
    public const float KeyShadowBias = 0.5f;

    /// <summary>Plan 564: how far under the room's highest point the oblique key light is kept (m).</summary>
    public const float RoofClearance = 2f;

    private SpotLight3D? _oblique;
    private Vector3 _obliqueTarget;
    private int _readyFrames;

    /// <summary>
    /// Plan 564: a roof over the build centre shadows the whole interior from a key light that stands above it (the level-2 assembly building's roof is 86 m up, the key stood at 111 m). The shell's collider
    /// (plan 556) is asked what is straight above the build centre; the key is brought down along its line to the centre until it is <see cref="RoofClearance"/> under that roof. A room open above
    /// the centre (nothing hit) keeps the key where it was.
    /// </summary>
    private void KeepObliqueUnderRoof()
    {
        // Only the assembly building from level 2: level 1's roof and the hangar's do not shadow the interior from above (their keys stood above them and lit the hall well, measured), so they stay where the rule put them.
        if (_facility != EditorFacility.VAB || _tier < 2 || _oblique is null || !IsInsideTree() || GetWorld3D()?.DirectSpaceState is not { } space)
            return;
        var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(_obliqueTarget, _obliqueTarget + new Vector3(0f, 600f, 0f), WallLayer));
        if (hit.Count == 0)
            return;
        var ceiling = (float)((Vector3)hit["position"]).Y - RoofClearance;
        var position = _oblique.Position;
        if (ceiling <= _obliqueTarget.Y + 1f)
            return;
        // Where the key can stand: under the roof and seeing the build volume. Candidates are tried from the rule's own bearing and elevation outward (steeper, then turned round the build axis, then nearer
        // the axis); the first from which no shell triangle lies between it and a spread of points in the volume is taken. None clear: the first under the roof.
        var old = position - _obliqueTarget;
        var oldDistance = old.Length();
        var bearing = Mathf.Atan2(old.X, old.Z);
        var elevation = Mathf.Asin(old.Y / oldDistance);
        var height = (float)(Plan?.Volume?.ExtentY ?? 10f);
        var points = new List<Vector3>();
        for (var k = 0; k < 8; k++)
        {
            var a = k * Mathf.Pi / 4f;
            for (var dy = -1; dy <= 1; dy++)
                points.Add(_obliqueTarget + new Vector3(Mathf.Cos(a) * 1.5f, dy * height * 0.3f, Mathf.Sin(a) * 1.5f));
        }
        Vector3? chosen = null;
        Vector3? firstUnderRoof = null;
        foreach (var elDegrees in new[] { 0f, 10f, 20f, 30f })
        {
            var el = elevation + Mathf.DegToRad(elDegrees);
            if (el > Mathf.DegToRad(75f))
                continue;
            foreach (var azDegrees in new[] { 0f, 20f, -20f, 40f, -40f, 60f, -60f, 90f, -90f, 120f, -120f, 150f, -150f, 180f })
            {
                var az = bearing + Mathf.DegToRad(azDegrees);
                var distance = Math.Min(oldDistance, (ceiling - _obliqueTarget.Y) / Mathf.Sin(el));
                if (distance < 12f)
                    continue;
                var candidate = _obliqueTarget + new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)) * distance;
                firstUnderRoof ??= candidate;
                var clear = true;
                foreach (var p in points)
                    if (space.IntersectRay(PhysicsRayQueryParameters3D.Create(candidate, p, WallLayer)).Count > 0)
                    {
                        clear = false;
                        break;
                    }
                if (clear)
                {
                    chosen = candidate;
                    break;
                }
            }
            if (chosen is not null)
                break;
        }
        position = chosen ?? firstUnderRoof ?? position;
        // The same craft seen from nearer fills a wider cone: the cone is widened so the build volume stays inside it (the key was darker on the craft when it was not).
        var scale = (position - _obliqueTarget).Length() / oldDistance;
        _oblique.SpotAngle = Math.Min(80f, Mathf.RadToDeg(Mathf.Atan(Mathf.Tan(Mathf.DegToRad(_oblique.SpotAngle)) / scale)));
        _oblique.LightEnergy *= RelocatedKeyEnergyScale;
        _oblique.Transform = new Transform3D(Basis.LookingAt(_obliqueTarget - position, Vector3.Up), position);
    }

    /// <summary>Plan 564: the key moved under the roof lights the craft more by direct light only if it is stronger (measured: the craft with the key off 0.2385, with the unscaled key 0.2612).</summary>
    public const float RelocatedKeyEnergyScale = 4f;

    private int _shadowLevel;
    private (int Size, Viewport.PositionalShadowAtlasQuadrantSubdiv[] Quads)? _savedAtlas;

    /// <summary>Gives the viewport's positional shadow atlas back as it was before <see cref="ApplyShadows"/> changed it (the editor is left; the hub and flight draw no positional shadows of their own to size it for).</summary>
    public void ReleaseShadows()
    {
        if (_savedAtlas is not { } saved || GetViewport() is not { } viewport)
            return;
        viewport.PositionalShadowAtlasSize = saved.Size;
        for (var q = 0; q < 4; q++)
            viewport.SetPositionalShadowAtlasQuadrantSubdiv(q, saved.Quads[q]);
        _savedAtlas = null;
    }

    /// <summary>
    /// Sets the editor's shadows from a graphics shadow level (plan 383, <see cref="EditorLightRules.ShadowProfile"/>): the first <c>Casters</c> key lights cast (hard or soft, with the profile's map size), the rest and
    /// every other light do not. The positional shadow atlas of the viewport is sized for it (two quadrants of one map each). May be called before the room is ready: the level is kept and applied when it is.
    /// </summary>
    public void ApplyShadows(int level)
    {
        _shadowLevel = level;
        var profile = EditorLightRules.ShadowProfile(level);
        Shadows = profile;
        for (var i = 0; i < _keyLights.Count; i++)
        {
            var light = _keyLights[i];
            light.ShadowEnabled = i < profile.Casters;
            light.ShadowBias = KeyShadowBias;
            light.ShadowNormalBias = 1.0f;
            light.ShadowBlur = profile.Soft ? 2.0f : 1.0f;
        }
        var viewport = GetViewport();
        if (viewport is null)
            return;
        if (_savedAtlas is null)
        {
            var quads = new Viewport.PositionalShadowAtlasQuadrantSubdiv[4];
            for (var q = 0; q < 4; q++)
                quads[q] = viewport.GetPositionalShadowAtlasQuadrantSubdiv(q);
            _savedAtlas = (viewport.PositionalShadowAtlasSize, quads);
        }
        viewport.PositionalShadowAtlasSize = profile.MapTexels * 2;
        viewport.SetPositionalShadowAtlasQuadrantSubdiv(0, Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv1);
        viewport.SetPositionalShadowAtlasQuadrantSubdiv(1, Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv1);
        viewport.SetPositionalShadowAtlasQuadrantSubdiv(2, Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled);
        viewport.SetPositionalShadowAtlasQuadrantSubdiv(3, Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled);
        RenderingServer.PositionalSoftShadowFilterSetQuality(profile.Soft ? RenderingServer.ShadowQuality.SoftMedium : RenderingServer.ShadowQuality.Hard);
    }

    /// <summary>A light from an authored light: the same type, colour, range and cone, the shared rule's energy, at its place in the mirrored world, on the editor's layer.</summary>
    private static Light3D? BuildLight(EditorKeptLight kept, bool key)
    {
        var data = kept.Node.Light;
        if (data is null)
            return null;
        var range = (float)EditorLightRules.RangeOf(data.Range);
        var energy = (float)(key ? EditorLightRules.KeyEnergy(data.Intensity) : EditorLightRules.Energy(data.Intensity));
        var colour = new Color(data.ColorR, data.ColorG, data.ColorB);
        var position = new Vector3(-(float)kept.WorldX, (float)kept.WorldY, (float)kept.WorldZ);
        Light3D light;
        if (!EditorLightRules.IsSpot(data.Type))
        {
            light = new OmniLight3D { OmniRange = range, OmniAttenuation = 1f };
        }
        else
        {
            var spot = new SpotLight3D { SpotRange = range, SpotAngle = (float)EditorLightRules.SpotHalfAngle(data.SpotAngle), SpotAttenuation = key ? (float)EditorLightRules.KeyAttenuation : 1f };
            light = spot;
        }
        light.Name = $"Light_{kept.Node.Name}";
        light.LightColor = colour;
        light.LightEnergy = energy;
        // A light is culled by the camera's mask like any visual instance: on the default layer it never reached the editor camera (which sees only the editor layer), and the interior had no light at all (plan 318).
        light.Layers = EditorPartModels.EditorLayer;
        light.LightCullMask = EditorPartModels.EditorLayer;
        light.ShadowEnabled = false;
        if (light is SpotLight3D)
        {
            var forward = new Vector3(-(float)kept.ForwardX, (float)kept.ForwardY, (float)kept.ForwardZ);
            var up = Math.Abs(forward.Normalized().Y) > 0.99f ? Vector3.Right : Vector3.Up;
            light.Transform = new Transform3D(Basis.LookingAt(forward, up), position);
        }
        else
        {
            light.Position = position;
        }
        return light;
    }

    /// <summary>Plan 564: a room mesh that is a ceiling lamp's fixture (its node or a parent is named for the interior lights).</summary>
    public static bool IsLampFixture(Node node)
    {
        for (var n = node; n is not null; n = n.GetParent())
            if (n.Name.ToString().Contains("interior_lights", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>Plan 538: the ground plane outside the building (the grass seen through the door) is a room mesh whose node, or a parent's, is named for the ground plane.</summary>
    public static bool IsExteriorGround(Node node)
    {
        for (var n = node; n is not null; n = n.GetParent())
            if (n.Name.ToString().Contains("groundPlane", StringComparison.OrdinalIgnoreCase) || n.Name.ToString().Contains("exterior_ground", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// Plan 538: the outside ground still takes the key lights' light but not their shadows: the hexagonal lamp fixture's shadow lay on the grass seen through the door. Each surface's material is
    /// copied (the import's is shared) with shadow receiving off: <c>DisableReceiveShadows</c> on a standard material, <c>shadows_disabled</c> in a shader's render modes.
    /// </summary>
    private static void DisableReceivingShadows(MeshInstance3D mesh)
    {
        for (var s = 0; s < mesh.Mesh.GetSurfaceCount(); s++)
        {
            var material = mesh.GetActiveMaterial(s);
            if (material is BaseMaterial3D standard)
            {
                var copy = (BaseMaterial3D)standard.Duplicate();
                copy.DisableReceiveShadows = true;
                mesh.SetSurfaceOverrideMaterial(s, copy);
            }
            else if (material is ShaderMaterial shaderMaterial && shaderMaterial.Shader is { } shader && !shader.Code.Contains("shadows_disabled"))
            {
                var copy = (ShaderMaterial)shaderMaterial.Duplicate();
                var code = shader.Code;
                var at = code.IndexOf("render_mode", StringComparison.Ordinal);
                var patched = new Shader { Code = at >= 0 ? code.Insert(at + "render_mode".Length, " shadows_disabled,") : code.Replace("shader_type spatial;", "shader_type spatial;\nrender_mode shadows_disabled;") };
                copy.Shader = patched;
                mesh.SetSurfaceOverrideMaterial(s, copy);
            }
        }
        mesh.SetMeta("PeriapsisNoShadowReceive", true);
    }

    private static void SetLayer(Node node)
    {
        if (node is VisualInstance3D visual)
            visual.Layers = EditorPartModels.EditorLayer;
        // Plan 564: a lamp fixture does not shadow the light it holds (the key light stands at a ceiling lamp's bearing, in its fixture's housing, and the housing darkened the craft).
        if (node is MeshInstance3D lamp && IsLampFixture(lamp))
            lamp.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        if (node is MeshInstance3D ground && IsExteriorGround(node))
            DisableReceivingShadows(ground);
        foreach (var child in node.GetChildren())
            SetLayer(child);
    }

    /// <summary>The physics layer of the room's shell, which only the editor camera's cast looks at (plan 556).</summary>
    public const uint WallLayer = 1u << 19;

    /// <summary>How many triangles the shell collision holds (0 before the room is up).</summary>
    public int WallTriangles { get; private set; }

    /// <summary>The Godot-world box round the shell's meshes (plan 556), or null before the room is up.</summary>
    public Aabb? ShellBounds { get; private set; }

    /// <summary>
    /// Plan 556: the room's shell (its walls, floor and roof) as a trimesh collider the camera is kept inside by. The shell is the room's big pieces: every mesh whose bounds hold at least a quarter of the
    /// volume the largest one holds, leaving out the outside ground and the decals (a ground plane spans 400 m against a building of 80). The props, the cranes and the trucks are not walls and are left
    /// out, so the camera moves through the gantries as it did.
    /// </summary>
    private void BuildWalls()
    {
        if (_holder is null)
            return;
        var shell = new List<(MeshInstance3D Mesh, double Volume)>();
        foreach (var m in Meshes())
        {
            if (m.Mesh is null || IsExteriorGround(m) || m.Name.ToString().Contains("ground", StringComparison.OrdinalIgnoreCase) || m.Name.ToString().Contains("decal", StringComparison.OrdinalIgnoreCase))
                continue;
            var size = (m.GlobalTransform * m.Mesh.GetAabb()).Size;
            // A flat plate (an apron, a yard, a slab) is not a wall: it is lower than a tenth of its width.
            if (size.Y < 0.1f * Math.Max(size.X, size.Z))
                continue;
            shell.Add((m, (double)size.X * size.Y * size.Z));
        }
        if (shell.Count == 0)
            return;
        var largest = shell.Max(s => s.Volume);
        foreach (var (mesh, volume) in shell)
        {
            if (volume < largest * 0.25)
                continue;
            var box = mesh.GlobalTransform * mesh.Mesh.GetAabb();
            ShellBounds = ShellBounds is { } so ? so.Merge(box) : box;
            mesh.CreateTrimeshCollision();
            foreach (var child in mesh.GetChildren())
            {
                if (child is StaticBody3D body)
                {
                    body.CollisionLayer = WallLayer;
                    body.CollisionMask = 0;
                    foreach (var shape in body.GetChildren())
                    {
                        if (shape is CollisionShape3D { Shape: ConcavePolygonShape3D concave } holder)
                        {
                            concave.BackfaceCollision = true;
                            WallTriangles += concave.GetFaces().Length / 3;
                        }
                    }
                }
            }
        }
    }

    /// <summary>Every drawn mesh of the room (a ray can hit; the harness casts down to the floor through them).</summary>
    public IEnumerable<MeshInstance3D> Meshes() => _holder is null ? Array.Empty<MeshInstance3D>() : EditorPartModels.Meshes(_holder);
}
