// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Data.Geometry;

namespace Periapsis.GodotHead;

/// <summary>
/// Height-mapped terrain for one body (plan 261): quadtree LOD chunks drawn as one <see cref="ArrayMesh"/> per chunk under the
/// body's spin node. What is built, kept and drawn is decided by the shared <see cref="TerrainChunkScheduler{TMesh}"/>; this
/// class only turns finished <see cref="TerrainChunk.MeshData"/> into meshes and nodes.
/// </summary>
/// <remarks>
/// <para><b>Frame.</b> Chunk geometry is in the quadtree's mesh space (Y is the pole, longitude = atan2(X, Z)). The sim body-fixed
/// frame is (x, y, z) = (X, Z, Y) (<c>BodyFixedFrame.FromElevationSpherical</c>), and sim → Godot is (x, y, z) → (x, z, −y), so
/// mesh space → Godot body-local is (X, Y, −Z): a mirror in Z (the same mirror the Unity head gets from its Y/Z display swap).
/// It is applied to every vertex, normal and chunk centre here, and nowhere else. A mirror reverses winding, and the shared
/// index buffer is wound counter-clockwise seen from outside in mesh space, which is clockwise in Godot, the front-face
/// order, so the indices are used as they are.</para>
/// <para><b>Precision.</b> Each chunk is a node at its centre (a double-precision position under the double-precision engine
/// build) with float vertex offsets from that centre, as <see cref="TerrainChunk.MeshData"/> gives them. The body node moves
/// camera-relative every frame like the sphere, so no extra rebasing is done here.</para>
/// <para><b>Not done.</b> No disk cache of elevation grids (every run samples), no sun shadow on terrain. Shading is the colour map with detail textures (plan 316, <see cref="TerrainShader"/>).</para>
/// </remarks>
public sealed class TerrainNodes : IDisposable
{
    /// <summary>Deepest quadtree level: about 7 m triangles on the home body (the Unity default is 11, 13 is about 3.6 m).</summary>
    public const int MaxLevel = 12;

    /// <summary>Main-thread time per frame for turning finished chunk data into meshes, as in the Unity head.</summary>
    public const double UploadBudgetMs = 2.0;

    /// <summary>Consecutive quiet frames after which <see cref="IsSettled"/> holds.</summary>
    private const int SettledFrames = 5;

    private sealed class ChunkMeshes
    {
        public MeshInstance3D Terrain = null!;
        public MeshInstance3D? Water;
        public Vector3[]? Faces;
        /// <summary>Plan 501: the chunk's baked-ground state, or null when it keeps the full shader (a deep level, or no baking on this body).</summary>
        public TerrainBakeSystem.Slot? Bake;
        /// <summary>The data the mesh was built from, kept so its edge normals can be built again when a neighbour's level changes (see <see cref="RefreshEdgeNormals"/>).</summary>
        public TerrainChunk.MeshData Data;
        /// <summary>The edges (bit 0 south, 1 east, 2 north, 3 west) whose neighbour is one level coarser, as the mesh's normals were built for.</summary>
        public int CoarserEdges;
        public TerrainQuadtreeKey Key;
        /// <summary>Plan 1499: the index step the terrain mesh is drawn with (1 whole grid, 2 every second vertex, 4 every fourth).</summary>
        public int Step = 1;
        /// <summary>Plan 1499: the cap each mesh lies in (the unit direction of its centre in body-local space, the largest angle from it to a vertex, the largest radius), for the horizon test.</summary>
        public (Vec3d Direction, double Angle, double MaxRadius) TerrainCap, WaterCap;
        /// <summary>Plan 1499: hidden by the horizon cull now (the node's <c>Visible</c> is false).</summary>
        public bool TerrainCulled, WaterCulled;
        /// <summary>Plan 1503: the water draws with the opaque material now; half the diagonal of its mesh's box (negative until read).</summary>
        public bool WaterOpaque;
        public float WaterExtent = -1f;
    }

    private readonly TerrainBakeSystem? _bake;
    private readonly int _bodyId;
    private readonly double _radiusMetres;
    private readonly Func<double, double, double> _elevation;
    private readonly Node3D _root;
    private readonly Material _terrainMaterial;
    private readonly Material? _waterMaterial;
    private Material? _waterOpaqueMaterial;
    /// <summary>Plan 1503: <c>PERIAPSIS_WATER_OPAQUE=0</c> keeps every chunk on the transparent material (the harness's before).</summary>
    private static readonly bool OpaqueWaterEnabled = System.Environment.GetEnvironmentVariable("PERIAPSIS_WATER_OPAQUE") != "0";
    private readonly TerrainChunkScheduler<ChunkMeshes> _scheduler;
    private readonly Dictionary<TerrainQuadtreeKey, ChunkMeshes> _drawn = new();
    private int _lastActive = -1;
    private int _quietFrames;
    private bool _viewKnown;
    private Vector3 _lastCamera;
    private Vector3? _lastForward;
    private int _skippedUpdates;
    private double _lastLodScale;
    private int _lastLodPreset;
    private bool _cullDirty;
    private bool _cullActive;
    private double _occluderRadius;
    private double _lodFovDegrees, _lodViewportHeight, _lodScale;
    private int _lodPreset = 2;

    /// <summary>Plan 1499: <c>PERIAPSIS_TERRAIN_LOD=legacy</c> keeps the old distance rule and the full water grid (the before picture of the same build).</summary>
    public static readonly bool LegacyLod = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_LOD") == "legacy";

    /// <summary>Plan 1499: <c>PERIAPSIS_TERRAIN_CULL=off</c> draws chunks behind the horizon too (the cull equality check, and the before picture). A harness may also set it.</summary>
    public static bool HorizonCullEnabled { get; set; } = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_CULL") != "off";

    /// <summary>Plan 1499: the radius of the ball inside the ground that the horizon test uses (0 until the lowest ground has been sampled, which turns the cull off meanwhile).</summary>
    public double OccluderRadiusMetres => System.Threading.Volatile.Read(ref _occluderRadius);

    /// <summary>Plan 1499: the camera's vertical field of view (degrees) and the viewport's height in pixels, which the screen-space split rule measures in. Called by the head each frame.</summary>
    public void SetLodView(double verticalFovDegrees, double viewportHeightPixels)
    {
        _lodFovDegrees = verticalFovDegrees;
        _lodViewportHeight = viewportHeightPixels;
        _lodScale = verticalFovDegrees > 0 && viewportHeightPixels > 0 ? TerrainLodRules.ProjectionScalePixels(verticalFovDegrees, viewportHeightPixels) : 0.0;
    }

    /// <summary>Plan 1499: the graphics preset (0 Low, 1 Medium, 2 High), which sets how far apart the vertices may be on screen.</summary>
    public void SetLodPreset(int preset) => _lodPreset = preset;

    /// <summary>Plan 1499: the lowest ground over the whole body, on a worker (one sample a degree), for the occluder ball of the horizon test. 15 % of the relief range is added under it.</summary>
    private void StartOccluderScan()
    {
        var elevation = _elevation;
        var radius = _radiusMetres;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                double min = 0.0, max = 0.0;
                for (var lat = -90; lat <= 90; lat++)
                {
                    for (var lon = -180; lon < 180; lon++)
                    {
                        var e = elevation(lat * Math.PI / 180.0, lon * Math.PI / 180.0);
                        if (e < min) min = e;
                        if (e > max) max = e;
                    }
                }
                System.Threading.Volatile.Write(ref _occluderRadius, Math.Max(radius * 0.5, radius + min - 0.15 * (max - min) - 50.0));
            }
            catch (Exception)
            {
                // No occluder, no cull: the chunks stay drawn.
            }
        });
    }

    /// <param name="parent">The body's spin node: terrain turns with the body.</param>
    /// <param name="radiusMetres">Body radius used for the chunk grid (the elevation is added to it).</param>
    /// <param name="elevation">(lat, lon) → drawn elevation in metres; called from worker threads.</param>
    /// <param name="terrainMaterial">The body's colour-map material.</param>
    /// <param name="withWater">Sea-level water chunks where a chunk dips below 0 m.</param>
    /// <param name="bodyId">The body, for the detail family rule (<see cref="TerrainShadingRules"/>).</param>
    /// <param name="bake">Plan 501: the home ground bake (null: every chunk runs the full ground shader).</param>
    public TerrainNodes(
        Node3D parent, double radiusMetres, Func<double, double, double> elevation, Material terrainMaterial, bool withWater, int bodyId = 0, TerrainBakeSystem? bake = null)
    {
        _bake = bake;
        _bodyId = bodyId;
        _radiusMetres = radiusMetres;
        _elevation = elevation;
        _terrainMaterial = terrainMaterial;
        if (withWater)
        {
            _waterMaterial = WaterShader.CreateMaterial(bodyId);
            _waterOpaqueMaterial = WaterShader.CreateOpaqueMaterial(bodyId);
        }
        _root = new Node3D { Name = "Terrain" };
        parent.AddChild(_root);

        _scheduler = new TerrainChunkScheduler<ChunkMeshes>(
            radiusMetres, elevation,
            upload: Upload,
            release: Release,
            show: Show,
            hide: Hide,
            maxLevel: MaxLevel,
            buildWater: withWater,
            waterMaxSagMetres: LegacyLod ? 0.0 : TerrainChunk.DefaultWaterSagMetres)
        {
            UploadBudgetMs = UploadBudgetMs,
        };
        StartOccluderScan();
    }

    public int DrawnChunkCount => _scheduler.ActiveChunkCount;
    public int CachedChunkCount => _scheduler.CachedChunkCount;
    public int PendingChunkCount => _scheduler.PendingChunkCount;
    public double LastUploadMs => _scheduler.LastUploadMs;
    public int DeepestDrawnLevel
    {
        get
        {
            var deepest = 0;
            foreach (var key in _drawn.Keys)
                deepest = Math.Max(deepest, key.Level);
            return deepest;
        }
    }

    /// <summary>True once no build is pending or waiting and the drawn set has stopped changing.</summary>
    public bool IsSettled => _scheduler.Queue.IsIdle && _scheduler.PendingChunkCount == 0 && _quietFrames >= SettledFrames;

    /// <summary>Plan 501 harness: the ground bake, or null when this terrain has none.</summary>
    public TerrainBakeSystem? Bake => _bake;

    /// <summary>Plan 501: drawn chunks that draw from a baked layer (current inputs), and those the bake covers (a level it takes) whether baked yet or not.</summary>
    public (int Baked, int Eligible) BakedDrawn()
    {
        int baked = 0, eligible = 0;
        if (_bake is null)
            return (0, 0);
        foreach (var chunk in _drawn.Values)
        {
            if (chunk.Bake is not { } slot)
                continue;
            eligible++;
            if (slot.IsBaked(_bake))
                baked++;
        }
        return (baked, eligible);
    }

    /// <summary>Plan 501: the preset's lod bias and the biome switch changed: the baked ground is made again (drawn chunks first, the old layers showing meanwhile).</summary>
    public void SetBakeInputs(float lodBias, bool biomeOn)
    {
        if (_bake is null || !_bake.SetInputs(lodBias, biomeOn))
            return;
        foreach (var chunk in _drawn.Values)
            if (chunk.Bake is { } slot)
                _bake.Request(slot);
    }

    /// <summary>The last exception a build job threw, or null.</summary>
    public Exception? LastError => _scheduler.Queue.LastError;

    /// <summary>
    /// Plan 345: frees everything this terrain holds (every chunk's nodes, the build workers and the root): the body is not the one the camera is at any more. The object is not usable
    /// afterwards.
    /// </summary>
    public void FreeAll()
    {
        _bake?.Stop();
        _scheduler.ReleaseAll();
        _drawn.Clear();
        _drawnVersion++;
        if (GodotObject.IsInstanceValid(_root))
        {
            _root.GetParent()?.RemoveChild(_root);
            _root.Free();
        }
        // Plan 501: the texture array (85 MiB) goes with the terrain, not whenever the garbage collector reaches its handle.
        _bake?.Dispose();
    }

    /// <summary>Plan 345: the graphics preset's wave level on this terrain's water.</summary>
    public void SetWaterLodBias(float lodBias)
    {
        if (_waterMaterial is ShaderMaterial water)
            WaterShader.SetQuality(water, lodBias);
        if (_waterOpaqueMaterial is ShaderMaterial opaque)
            WaterShader.SetQuality(opaque, lodBias);
    }

    /// <summary>Plan 1503 harness: the water chunks drawn now (not culled) and how many of them use the opaque material.</summary>
    public (int Shown, int Opaque) WaterCounts()
    {
        int shown = 0, opaque = 0;
        foreach (var chunk in _drawn.Values)
        {
            if (chunk.Water is null || chunk.WaterCulled)
                continue;
            shown++;
            if (chunk.WaterOpaque)
                opaque++;
        }
        return (shown, opaque);
    }

    /// <summary>Plan 345 harness: shows or hides the drawn water chunks (to measure what the water costs).</summary>
    public void SetWaterVisible(bool visible)
    {
        foreach (var chunk in _drawn.Values)
        {
            if (chunk.Water is not null)
                chunk.Water.Visible = visible && !chunk.WaterCulled;
        }
    }

    /// <summary>Plan 1499 measurement: what the camera could see of the drawn chunks.</summary>
    public readonly record struct ViewStatsResult(
        int Drawn, int InFrustum, int InFrustumBelowHorizon, int Water, int WaterInFrustum, int WaterBelowHorizon, string VisibleLevels, double MedianVertexSpacingPixels, double MaxVertexSpacingPixels,
        int Culled = 0, int WaterCulled = 0, double OccluderDepthMetres = 0, string Steps = "");

    /// <summary>
    /// Plan 1499 measurement: the drawn terrain and water chunks against the camera's frustum (the box of each mesh, as the renderer culls), those of them that lie wholly below the body's horizon seen
    /// from the camera (the chunk's direction further from the camera's than the horizon angle over the highest ground plus the chunk's own angular half size), the levels in the frustum, and the
    /// vertex spacing in pixels (the chunk edge over 32, at the distance of its centre, for a viewport of <paramref name="viewportHeight"/> pixels).
    /// </summary>
    public ViewStatsResult ViewStats(Camera3D camera, double maxElevationMetres, double viewportHeight)
    {
        var planes = camera.GetFrustum();
        var cameraBody = _root.ToLocal(camera.GlobalPosition);
        var d = cameraBody.Length();
        var up = cameraBody / d;
        var horizonAngle = d > _radiusMetres ? Math.Acos(_radiusMetres / d) : Math.PI;
        var highAngle = Math.Acos(_radiusMetres / (_radiusMetres + maxElevationMetres));
        var tanHalf = Math.Tan(Mathf.DegToRad(camera.Fov) * 0.5);
        var inFrustum = 0;
        var belowHorizon = 0;
        var water = 0;
        var waterIn = 0;
        var waterBelow = 0;
        var levels = new SortedDictionary<int, int>();
        var spacings = new List<double>();
        bool Hidden(MeshInstance3D node, double boundRadius)
        {
            var angle = Math.Acos(Math.Clamp(node.Position.Normalized().Dot(up), -1.0, 1.0));
            return angle > horizonAngle + highAngle + boundRadius / _radiusMetres;
        }
        bool InView(MeshInstance3D node)
        {
            var box = node.GlobalTransform * node.Mesh.GetAabb();
            foreach (var plane in planes)
            {
                var n = plane.Normal;
                // The planes' normals point out of the frustum: the box is outside when even its corner furthest against the normal is in front.
                var p = new Vector3(n.X >= 0 ? box.Position.X : box.End.X, n.Y >= 0 ? box.Position.Y : box.End.Y, n.Z >= 0 ? box.Position.Z : box.End.Z);
                if (n.Dot(p) > plane.D)
                    return false;
            }
            return true;
        }
        var culled = 0;
        var waterCulled = 0;
        var steps = new SortedDictionary<int, int>();
        foreach (var (key, chunk) in _drawn)
        {
            var edge = 2.0 / (1 << key.Level) * _radiusMetres;
            var bound = edge * 0.75;
            if (chunk.TerrainCulled)
                culled++;
            if (chunk.WaterCulled)
                waterCulled++;
            if (chunk.Water is { } w)
            {
                water++;
                // Plan 1499: a node the horizon cull hid is not in the picture (the counts below are of what is drawn).
                if (!chunk.WaterCulled && InView(w))
                {
                    waterIn++;
                    if (Hidden(w, bound))
                        waterBelow++;
                }
            }
            if (chunk.TerrainCulled || !InView(chunk.Terrain))
                continue;
            inFrustum++;
            levels[key.Level] = levels.GetValueOrDefault(key.Level) + 1;
            if (Hidden(chunk.Terrain, bound))
            {
                belowHorizon++;
                continue;
            }
            var distance = (chunk.Terrain.Position - cameraBody).Length();
            spacings.Add(edge / 32.0 * chunk.Step / Math.Max(distance, 1.0) * viewportHeight * 0.5 / tanHalf);
            steps[chunk.Step] = steps.GetValueOrDefault(chunk.Step) + 1;
        }
        spacings.Sort();
        return new ViewStatsResult(
            _drawn.Count, inFrustum, belowHorizon, water, waterIn, waterBelow, string.Join(" ", levels.Select(l => l.Key + ":" + l.Value)),
            spacings.Count == 0 ? 0 : spacings[spacings.Count / 2], spacings.Count == 0 ? 0 : spacings[^1], culled, waterCulled, OccluderRadiusMetres - _radiusMetres, string.Join(" ", steps.Select(s => "1/" + s.Key + ":" + s.Value)));
    }

    /// <summary>Plan 1499 harness: the keys of the chunks drawn now (a copy), to count the chunks that changed between two frames.</summary>
    public HashSet<TerrainQuadtreeKey> DrawnKeySnapshot() => new(_drawn.Keys);

    /// <summary>Plan 1499 harness: the quadtree's rule in force (the pixel target, 0 for the legacy distance rule).</summary>
    public double TargetSpacingPixelsInForce => _scheduler.Quadtree.TargetSpacingPixels;

    /// <summary>Plan 466 harness: how many chunks are drawn at each quadtree level, as "level:count" pairs (which levels the triangles are spent on).</summary>
    public string DrawnLevelHistogram() =>
        string.Join(" ", _drawn.Keys.GroupBy(k => k.Level).OrderBy(g => g.Key).Select(g => g.Key + ":" + g.Count()));

    /// <summary>Plan 466 harness: draws every drawn terrain chunk with <paramref name="material"/> (null: the body's own), to price the vertex and raster work apart from the shader.</summary>
    public void SetMaterialForHarness(Material? material)
    {
        foreach (var chunk in _drawn.Values)
            chunk.Terrain.MaterialOverride = material ?? (_bake is not null ? _bake.MaterialFor(chunk.Bake) : _terrainMaterial);
    }

    public bool Visible
    {
        get => _root.Visible;
        set => _root.Visible = value && !HideForMeasurement;
    }

    /// <summary>Plan 1499 measurement: <c>PERIAPSIS_TERRAIN_HIDE=1</c> never draws the terrain chunks (the water has <c>PERIAPSIS_NO_WATER=1</c>), to price the terrain against the rest of the scene in the same view.</summary>
    private static readonly bool PlainForMeasurement = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_PLAIN") == "1";
    private static StandardMaterial3D? PlainMaterial;
    private static readonly bool HideForMeasurement = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_HIDE") == "1";

    /// <summary>
    /// Updates the quadtree for a camera position given in the body's local Godot space (metres from the body centre, the spin
    /// node's own space), then uploads finished chunks and chooses what is drawn.
    /// </summary>
    public void Update(Vector3 cameraBodyLocal, Vector3? cameraForwardBodyLocal = null)
    {
        // Plan 505: a camera that has not moved (the hub between clicks) with every build done asks the quadtree the same question: the level-of-detail ground lookup, the
        // quadtree walk and the display choice are repeated for the answer it already has. Once a second the scheduler runs anyway.
        _cullDirty = (HorizonCullEnabled && OccluderRadiusMetres > 0) != _cullActive;
        var sameView = _viewKnown && cameraBodyLocal == _lastCamera && cameraForwardBodyLocal == _lastForward && _lodScale == _lastLodScale && _lodPreset == _lastLodPreset && !_cullDirty;
        _lastCamera = cameraBodyLocal;
        _lastForward = cameraForwardBodyLocal;
        _lastLodScale = _lodScale;
        _lastLodPreset = _lodPreset;
        _viewKnown = true;
        if (sameView && _quietFrames >= SettledFrames && _scheduler.Queue.IsIdle && _scheduler.PendingChunkCount == 0 && !_edgesDirty && ++_skippedUpdates < 60)
        {
            Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.update-skipped", 0);
            _bake?.Pump();
            ++_quietFrames;
            return;
        }
        _skippedUpdates = 0;
        if (PlainForMeasurement)
            SetMaterialForHarness(PlainMaterial ??= new StandardMaterial3D { AlbedoColor = new Color(0.5f, 0.5f, 0.5f) });
        using var scheduled = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.scheduler");
        // Plan 345: the chunks the camera looks at are built first (the forward is mapped like the position).
        var tree = _scheduler.Quadtree;
        tree.TargetSpacingPixels = LegacyLod || _lodScale <= 0 ? 0.0 : TerrainLodRules.TargetSpacingPixels(_lodPreset);
        tree.ProjectionScalePixels = _lodScale;
        _scheduler.Update(LodCamera(MeshSpace(cameraBodyLocal)), cameraForwardBodyLocal is { } look ? MeshSpace(look) : null);
        _bake?.Pump();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.edge-normals"))
            RefreshEdgeNormals();
        // Plan 1508: the cull, the water switch and the index steps are functions of the view and the drawn set; the scheduler's once-a-second refresh of an unchanged view found the same
        // answers again (1.5 to 2 ms in the hub). They run when the view, the preset, the drawn set or a budgeted step change asks for it.
        if (!sameView || _viewStamp != _drawnVersion || _decimationPending)
        {
            using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.cull"))
                CullHorizon(cameraBodyLocal);
            using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.decimation"))
                UpdateDecimation(cameraBodyLocal);
            _viewStamp = _drawnVersion;
        }
        var active = _scheduler.ActiveChunkCount;
        _quietFrames = active == _lastActive && _scheduler.Queue.IsIdle && !_edgesDirty ? _quietFrames + 1 : 0;
        _lastActive = active;
    }

    /// <summary>
    /// Casts a ray against the drawn chunks' triangles (the geometry that was uploaded, not the sampler) and returns the nearest
    /// hit and the quadtree level of the chunk it is in. Both vectors are in the body's local Godot space. Skirts are part of the mesh; a ray from above meets the surface
    /// first.
    /// </summary>
    public bool TryRayCast(Vector3 originBodyLocal, Vector3 directionBodyLocal, out Vector3 hitBodyLocal, out int hitLevel)
    {
        var direction = directionBodyLocal.Normalized();
        var best = double.PositiveInfinity;
        hitBodyLocal = default;
        hitLevel = -1;
        foreach (var (key, chunk) in _drawn)
        {
            var node = chunk.Terrain;
            var box = node.Mesh.GetAabb();
            box.Position += node.Position;
            if (!RayHitsBox(originBodyLocal, direction, box.Position, box.End))
                continue;
            chunk.Faces ??= node.Mesh.GetFaces();
            var faces = chunk.Faces;
            for (var i = 0; i + 2 < faces.Length; i += 3)
            {
                var t = RayTriangle(originBodyLocal, direction, node.Position + faces[i], node.Position + faces[i + 1],
                    node.Position + faces[i + 2]);
                if (t is { } hit && hit < best)
                {
                    best = hit;
                    hitLevel = key.Level;
                }
            }
        }
        if (double.IsPositiveInfinity(best))
            return false;
        hitBodyLocal = originBodyLocal + direction * best;
        return true;
    }

    /// <summary>Slab test of a ray against an axis-aligned box.</summary>
    private static bool RayHitsBox(Vector3 origin, Vector3 direction, Vector3 min, Vector3 max)
    {
        double tMin = 0.0, tMax = double.PositiveInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            var o = origin[axis];
            var d = direction[axis];
            if (Math.Abs(d) < 1e-12)
            {
                if (o < min[axis] || o > max[axis])
                    return false;
                continue;
            }
            var t1 = (min[axis] - o) / d;
            var t2 = (max[axis] - o) / d;
            tMin = Math.Max(tMin, Math.Min(t1, t2));
            tMax = Math.Min(tMax, Math.Max(t1, t2));
            if (tMin > tMax)
                return false;
        }
        return true;
    }

    /// <summary>Möller–Trumbore, two-sided. Returns the distance along the ray, or null on a miss.</summary>
    private static double? RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = direction.Cross(e2);
        var det = e1.Dot(p);
        if (Math.Abs(det) < 1e-12)
            return null;
        var inv = 1.0 / det;
        var s = origin - a;
        var u = s.Dot(p) * inv;
        if (u < 0.0 || u > 1.0)
            return null;
        var q = s.Cross(e1);
        var v = direction.Dot(q) * inv;
        if (v < 0.0 || u + v > 1.0)
            return null;
        var t = e2.Dot(q) * inv;
        return t > 0.0 ? t : null;
    }

    /// <summary>
    /// Plan 341: the camera position the level of detail is chosen from. The quadtree measures distance to chunk centres that sit on the sea-level sphere, so a camera on
    /// high ground (a moon's plateau, thousands of metres up) was always far from every fine chunk and the ground under a craft stayed at level 7: tens of metres between vertices,
    /// 0.27 m above the surface the craft rests on. The camera is moved radially down by the ground's height under it (never up: sea floors keep their old behaviour), so
    /// the distance is the camera's height over the ground.
    /// </summary>
    private Vec3d LodCamera(Vec3d camera)
    {
        var length = camera.Length;
        if (length < 1.0)
            return camera;
        var dir = camera * (1.0 / length);
        var ground = _elevation(Math.Asin(Math.Clamp(dir.Y, -1.0, 1.0)), Math.Atan2(dir.X, dir.Z));
        if (!(ground > 0.0))
            return camera;
        var height = Math.Max(length - _radiusMetres - ground, 0.0);
        return dir * (_radiusMetres + height);
    }

    /// <summary>Harness result of <see cref="NormalSteps"/>: vertices a chunk edge shares with a neighbour, the angle between the two chunks' normals there (mean, worst, degrees), and the same angle between adjacent interior vertices (the baseline).</summary>
    public readonly record struct NormalStepStats(
        int SharedVertices, double EdgeMeanDegrees, double EdgeMaxDegrees, double InteriorMeanDegrees, double InteriorMaxDegrees,
        int CrossLevelVertices, double CrossLevelMeanDegrees, double CrossLevelMaxDegrees, string Levels);

    /// <summary>
    /// Harness measure of the shading seam between chunks (known-bugs, the moon's seam): within <paramref name="withinMetres"/> of a body-local point, the angle between the
    /// normals two drawn chunks give the same edge position, against the angle between neighbouring interior vertices of one chunk.
    /// </summary>
    public NormalStepStats NormalSteps(Vector3 pointLocal, double withinMetres, List<(Vector3 Position, double Degrees)>? crossLevel = null)
    {
        const int side = TerrainChunk.VertsPerSide;
        var byPosition = new Dictionary<(long, long, long), List<(Vector3 Normal, int Level)>>();
        double interiorSum = 0.0, interiorMax = 0.0;
        var interiorCount = 0;
        var levels = new SortedDictionary<int, int>();
        var positionByKey = new Dictionary<(long, long, long), Vector3>();
        foreach (var (chunkKey, chunk) in _drawn)
        {
            var centre = chunk.Terrain.Position;
            if (Math.Abs(centre.X - pointLocal.X) < withinMetres + 2000.0 && Math.Abs(centre.Y - pointLocal.Y) < withinMetres + 2000.0 && Math.Abs(centre.Z - pointLocal.Z) < withinMetres + 2000.0)
                levels[chunkKey.Level] = levels.GetValueOrDefault(chunkKey.Level) + 1;
            var arrays = chunk.Terrain.Mesh.SurfaceGetArrays(0);
            var positions = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            for (var j = 0; j < side; j++)
            {
                for (var i = 0; i < side; i++)
                {
                    var index = j * side + i;
                    var world = new Vector3d(centre.X + positions[index].X, centre.Y + positions[index].Y, centre.Z + positions[index].Z);
                    if (Math.Abs(world.X - pointLocal.X) > withinMetres || Math.Abs(world.Y - pointLocal.Y) > withinMetres || Math.Abs(world.Z - pointLocal.Z) > withinMetres)
                        continue;
                    if (i == 0 || j == 0 || i == side - 1 || j == side - 1)
                    {
                        var key = ((long)Math.Round(world.X * 20.0), (long)Math.Round(world.Y * 20.0), (long)Math.Round(world.Z * 20.0));
                        if (!byPosition.TryGetValue(key, out var list))
                            byPosition[key] = list = new List<(Vector3, int)>();
                        list.Add((normals[index], chunkKey.Level));
                        if (crossLevel is not null)
                            positionByKey[key] = new Vector3((float)world.X, (float)world.Y, (float)world.Z);
                    }
                    else
                    {
                        var angle = Mathf.RadToDeg(normals[index].AngleTo(normals[index + 1]));
                        interiorSum += angle;
                        interiorMax = Math.Max(interiorMax, angle);
                        interiorCount++;
                    }
                }
            }
        }
        double edgeSum = 0.0, edgeMax = 0.0, crossSum = 0.0, crossMax = 0.0;
        int shared = 0, cross = 0;
        foreach (var (positionKey, list) in byPosition)
        {
            if (list.Count < 2)
                continue;
            var angle = Mathf.RadToDeg(list[0].Normal.AngleTo(list[1].Normal));
            if (list[0].Level != list[1].Level)
            {
                if (crossLevel is not null)
                    crossLevel.Add((positionByKey[positionKey], angle));
                crossSum += angle;
                crossMax = Math.Max(crossMax, angle);
                cross++;
                continue;
            }
            edgeSum += angle;
            edgeMax = Math.Max(edgeMax, angle);
            shared++;
        }
        return new NormalStepStats(
            shared, shared == 0 ? 0.0 : edgeSum / shared, edgeMax, interiorCount == 0 ? 0.0 : interiorSum / interiorCount, interiorMax,
            cross, cross == 0 ? 0.0 : crossSum / cross, crossMax, string.Join(" ", levels.Select(l => $"L{l.Key}x{l.Value}")));
    }

    private readonly record struct Vector3d(double X, double Y, double Z);

    // Mesh space (X, Y, Z) <-> Godot body-local (X, Y, -Z): the same self-inverse map both ways.
    private static Vec3d MeshSpace(Vector3 godotLocal) => new(godotLocal.X, godotLocal.Y, -godotLocal.Z);

    private ChunkMeshes Upload(TerrainBuildQueue.Result result)
    {
        var step = InitialStep(result.Key, result.Terrain.CentreWorld);
        var chunk = new ChunkMeshes
        {
            Terrain = MakeNode("TerrainChunk", BuildMesh(result.Terrain, withUv: true, _bodyId, _bake is not null && result.Key.Level <= TerrainBakeSystem.MaxBakedLevel, out var bakeAttributes, 0, result.Key.Face, step), _terrainMaterial, result.Terrain.CentreWorld),
            Data = result.Terrain,
            Key = result.Key,
            Step = step,
        };
        if (_bake is not null && bakeAttributes is not null)
            chunk.Bake = _bake.CreateSlot(result.Key.Level, result.Terrain.MinElevationMetres, result.Terrain.MaxElevationMetres, chunk.Terrain, bakeAttributes);
        chunk.TerrainCap = CapOf(result.Terrain);
        if (result.Water is { } water && _waterMaterial is not null)
        {
            chunk.Water = MakeNode("TerrainChunkWater", BuildMesh(water, withUv: false, _bodyId, false, out _), _waterMaterial, water.CentreWorld);
            chunk.WaterCap = CapOf(water);
        }
        return chunk;
    }

    /// <summary>
    /// Plan 1499: the cap one chunk's mesh lies in, from its vertices (the skirt's too): the direction of its centre (Godot body-local: the mesh space with Z mirrored), the largest angle between that and a
    /// vertex's direction, and the largest radius. Every triangle between the vertices is inside the cap (a cap under a quarter turn is convex).
    /// </summary>
    private static (Vec3d Direction, double Angle, double MaxRadius) CapOf(TerrainChunk.MeshData data)
    {
        var centre = data.CentreWorld;
        var dir = centre.Normalized();
        var maxAngle = 0.0;
        var maxRadius = 0.0;
        foreach (var p in data.PositionsLocal)
        {
            var w = centre + p;
            var r = w.Length;
            maxRadius = Math.Max(maxRadius, r);
            maxAngle = Math.Max(maxAngle, Math.Acos(Math.Clamp(w.Dot(dir) / r, -1.0, 1.0)));
        }
        return (new Vec3d(dir.X, dir.Y, -dir.Z), maxAngle * 1.000001 + 1e-9, maxRadius * 1.000001);
    }

    private readonly System.Diagnostics.Stopwatch _decimationClock = new();

    /// <summary>Plan 1499: the index step a chunk wants from the camera, or 1 when the screen-space rules are off.</summary>
    private int WantedStep(TerrainQuadtreeKey key, Vector3 centreBodyLocal, Vector3 camera, int current)
    {
        if (LegacyLod || !DecimationEnabled || _lodScale <= 0)
            return 1;
        var distance = (centreBodyLocal - camera).Length();
        var edgeMetres = TerrainQuadtree.NodeEdgeLength(key) * _radiusMetres;
        var spacing = TerrainQuadtree.SpacingPixels(key, _radiusMetres, distance, _lodScale);
        // A chunk that reaches the 1 km disc round the camera is drawn whole (its far corner is the half diagonal of its edge away from the centre).
        var near = distance - 0.71 * edgeMetres < _scheduler.Quadtree.NearGuardMetres;
        return TerrainLodRules.DecimationStep(current, spacing, TerrainLodRules.TargetSpacingPixels(_lodPreset), near);
    }

    private int InitialStep(TerrainQuadtreeKey key, Vec3d centreMesh) =>
        _viewKnown ? WantedStep(key, new Vector3(centreMesh.X, centreMesh.Y, -centreMesh.Z), _lastCamera, 1) : 1;

    /// <summary>Plan 1499: <c>PERIAPSIS_TERRAIN_DECIMATE=off</c> keeps every chunk whole (for the before pictures and the A/B).</summary>
    public static bool DecimationEnabled { get; set; } = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_DECIMATE") != "off";

    /// <summary>Plan 1499: chunks whose index step changed with the camera are drawn again with the new step (the vertex data is rebuilt, a fraction of a millisecond to two); finer first, within a budget.</summary>
    private const double DecimationBudgetMs = 1.5;

    private int _drawnVersion, _viewStamp = -1;
    private bool _decimationPending;

    private void UpdateDecimation(Vector3 camera)
    {
        _decimationPending = false;
        _decimationClock.Restart();
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var (key, chunk) in _drawn)
            {
                if (chunk.TerrainCulled)
                    continue;
                var want = WantedStep(key, chunk.Terrain.Position, camera, chunk.Step);
                if (want == chunk.Step || (pass == 0) != (want < chunk.Step))
                    continue;
                if (pass == 1 && _decimationClock.Elapsed.TotalMilliseconds > DecimationBudgetMs)
                {
                    _decimationPending = true;
                    return;
                }
                chunk.Step = want;
                chunk.Terrain.Mesh = BuildMesh(chunk.Data, withUv: true, _bodyId, false, out _, chunk.CoarserEdges, key.Face, want);
            }
        }
    }

    /// <summary>
    /// Plan 1499: hides the drawn chunks (terrain and water) that lie wholly behind the horizon seen from the camera (<see cref="TerrainHorizon"/>). They stay in the drawn set, so the scheduler and the cache are
    /// unchanged and the chunks are drawn again the moment the camera moves back. Runs after every scheduler update; a node is written only when its state changes.
    /// </summary>
    private void CullHorizon(Vector3 cameraBodyLocal)
    {
        var occluder = OccluderRadiusMetres;
        var active = HorizonCullEnabled && occluder > 0;
        _cullActive = active;
        var camera = new Vec3d(cameraBodyLocal.X, cameraBodyLocal.Y, cameraBodyLocal.Z);
        foreach (var chunk in _drawn.Values)
        {
            var hidden = active && TerrainHorizon.IsHiddenCap(camera, chunk.TerrainCap.Direction, chunk.TerrainCap.Angle, chunk.TerrainCap.MaxRadius, occluder);
            if (hidden != chunk.TerrainCulled)
            {
                chunk.TerrainCulled = hidden;
                chunk.Terrain.Visible = !hidden;
            }
            if (chunk.Water is { } water)
            {
                var waterHidden = active && TerrainHorizon.IsHiddenCap(camera, chunk.WaterCap.Direction, chunk.WaterCap.Angle, chunk.WaterCap.MaxRadius, occluder);
                if (waterHidden != chunk.WaterCulled)
                {
                    chunk.WaterCulled = waterHidden;
                    water.Visible = !waterHidden;
                }
                if (!waterHidden && _waterOpaqueMaterial is not null)
                {
                    // Plan 1503: a chunk wholly beyond OpaqueBeyondMetres of a camera above the sea draws opaque (what the transparent material already looks like there); back below 90 % of it.
                    if (chunk.WaterExtent < 0f)
                        chunk.WaterExtent = (float)(water.GetAabb().Size.Length() * 0.5);
                    var near = (water.Position - cameraBodyLocal).Length() - chunk.WaterExtent;
                    var above = cameraBodyLocal.Length() > (float)_radiusMetres + 2f;
                    var limit = WaterShader.OpaqueBeyondMetres * (chunk.WaterOpaque ? 0.9f : 1f);
                    var wantOpaque = OpaqueWaterEnabled && above && near > limit;
                    if (wantOpaque != chunk.WaterOpaque)
                    {
                        chunk.WaterOpaque = wantOpaque;
                        water.MaterialOverride = wantOpaque ? _waterOpaqueMaterial : _waterMaterial;
                    }
                }
            }
        }
    }

    private static MeshInstance3D MakeNode(string name, ArrayMesh mesh, Material material, Vec3d centre) =>
        new()
        {
            Name = name,
            Mesh = mesh,
            MaterialOverride = material,
            Position = new Vector3(centre.X, centre.Y, -centre.Z),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };

    private void Show(TerrainQuadtreeKey key, ChunkMeshes chunk)
    {
        _root.AddChild(chunk.Terrain);
        if (chunk.Water is not null && System.Environment.GetEnvironmentVariable("PERIAPSIS_NO_WATER") != "1")
            _root.AddChild(chunk.Water);
        _drawn[key] = chunk;
        _drawnVersion++;
        _edgesDirty = true;
        if (chunk.Bake is { } slot)
            _bake?.OnShow(slot);
    }

    private bool _edgesDirty;
    private readonly Dictionary<TerrainQuadtreeKey, TerrainQuadtreeKey[]> _neighbours = new();

    /// <summary>Chunk meshes whose normals may be built again per update: a rebuild is a few milliseconds, the rest wait for the next frame.</summary>
    private const int EdgeRebuildsPerUpdate = 2;

    /// <summary>
    /// The drawn chunks whose neighbour across an edge is one level coarser take their edge normals over twice the step (see <see cref="TerrainShadingRules.VertexNormals"/>), so the two meshes
    /// light the shared edge alike: before, a fine chunk beside a coarse one lit its edge differently (up to 8 degrees at 10 km on the major moon), a straight line across the ground.
    /// Runs when the drawn set changed; a mesh whose wanted edges differ from the ones it was built for is rebuilt from its kept data.
    /// </summary>
    private void RefreshEdgeNormals()
    {
        if (!_edgesDirty)
            return;
        var rebuilt = 0;
        var pending = false;
        foreach (var (key, chunk) in _drawn)
        {
            if (chunk.Data.EdgeNeighboursLocal is null)
                continue;
            if (!_neighbours.TryGetValue(key, out var around))
                _neighbours[key] = around = key.AllNeighbours();
            // AllNeighbours: north (v+), south (v-), east (u+), west (u-); the mask: south, east, north, west.
            var mask = 0;
            if (IsCoarser(around[1])) mask |= 1;
            if (IsCoarser(around[2])) mask |= 2;
            if (IsCoarser(around[0])) mask |= 4;
            if (IsCoarser(around[3])) mask |= 8;
            if (mask == chunk.CoarserEdges)
                continue;
            if (rebuilt >= EdgeRebuildsPerUpdate)
            {
                pending = true;
                continue;
            }
            chunk.Terrain.Mesh = BuildMesh(chunk.Data, withUv: true, _bodyId, false, out _, mask, key.Face, chunk.Step);
            chunk.CoarserEdges = mask;
            rebuilt++;
        }
        _edgesDirty = pending;
    }

    /// <summary>True when the same-level neighbour is not drawn but its parent is (the quadtree is 2:1 balanced: a coarser neighbour is one level up).</summary>
    private bool IsCoarser(TerrainQuadtreeKey neighbour) => !_drawn.ContainsKey(neighbour) && !neighbour.IsRoot && _drawn.ContainsKey(neighbour.Parent);

    private void Hide(TerrainQuadtreeKey key, ChunkMeshes chunk)
    {
        _root.RemoveChild(chunk.Terrain);
        if (chunk.Water is not null)
            _root.RemoveChild(chunk.Water);
        _drawn.Remove(key);
        _drawnVersion++;
        _edgesDirty = true;
        if (chunk.Bake is { } slot)
            _bake?.OnHide(slot);
    }

    /// <summary>Evicted from the scheduler's LRU: neither drawn nor in the tree, so the nodes are freed directly.</summary>
    private void Release(ChunkMeshes chunk)
    {
        if (chunk.Bake is { } slot)
            _bake?.Release(slot);
        chunk.Terrain.Free();
        chunk.Water?.Free();
    }

    /// <summary>
    /// One mesh from chunk data: positions are the chunk-local offsets mapped to Godot, normals are radial, UV is the
    /// equirectangular map coordinate and UV2 carries the elevation in metres in x (the same channel the Unity head uses).
    /// </summary>
    private static ArrayMesh BuildMesh(TerrainChunk.MeshData data, bool withUv, int bodyId, bool wantBake, out TerrainGroundBake.ChunkAttributes? bakeAttributes, int coarserEdges = 0, int face = 0, int step = 1)
    {
        bakeAttributes = null;
        var count = data.PositionsLocal.Length;
        var centre = data.CentreWorld;
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            var p = data.PositionsLocal[i];
            positions[i] = new Vector3(p.X, p.Y, -p.Z);
            var world = new Vector3(centre.X + p.X, centre.Y + p.Y, -(centre.Z + p.Z));
            normals[i] = world.Normalized();
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        var flags = (Mesh.ArrayFormat)0;
        if (withUv)
        {
            // Plan 316: smooth surface normals (relief lighting) instead of radial ones, the detail family weights per vertex and the
            // tiling position (body-local metres modulo the tile period) for the shader. Water chunks keep radial normals.
            var surfaceNormals = TerrainShadingRules.VertexNormals(data.PositionsLocal, centre, data.EdgeNeighboursLocal, coarserEdges);
            var uvs = new Vector2[count];
            var elevations = new Vector2[count];
            var weights = new float[count * 4];
            var tile = new float[count * 3];
            var period = TerrainShadingRules.TilePeriodMetres;
            var originX = Mod(centre.X, period);
            var originY = Mod(centre.Y, period);
            var originZ = Mod(-centre.Z, period);
            for (var i = 0; i < count; i++)
            {
                var n = surfaceNormals[i];
                normals[i] = new Vector3((float)n.X, (float)n.Y, (float)-n.Z);
                var radial = normals[i];
                var world = new Vector3(centre.X + data.PositionsLocal[i].X, centre.Y + data.PositionsLocal[i].Y, -(centre.Z + data.PositionsLocal[i].Z)).Normalized();
                var cosSlope = Math.Clamp(radial.Dot(world), 0.0f, 1.0f);
                uvs[i] = new Vector2(data.Uvs[i].U, data.Uvs[i].V);
                elevations[i] = new Vector2(data.ElevationsMetres[i], cosSlope);
                var w = TerrainShadingRules.FamilyWeights(bodyId, data.ElevationsMetres[i], cosSlope);
                weights[i * 4] = (float)w.Grass;
                weights[i * 4 + 1] = (float)w.Rock;
                weights[i * 4 + 2] = (float)w.Sand;
                weights[i * 4 + 3] = (float)w.Snow;
                tile[i * 3] = (float)(originX + data.PositionsLocal[i].X);
                tile[i * 3 + 1] = (float)(originY + data.PositionsLocal[i].Y);
                tile[i * 3 + 2] = (float)(originZ - data.PositionsLocal[i].Z);
            }
            if (NanCheck)
            {
                int badNormals = 0, badElevations = 0, badWeights = 0, steep = 0;
                for (var i = 0; i < count; i++)
                {
                    var n = normals[i];
                    if (!double.IsFinite(n.X + n.Y + n.Z) || n.LengthSquared() < 0.5) badNormals++;
                    if (!double.IsFinite(elevations[i].X + elevations[i].Y)) badElevations++;
                    if (!float.IsFinite(weights[i * 4] + weights[i * 4 + 1] + weights[i * 4 + 2] + weights[i * 4 + 3])) badWeights++;
                    if (elevations[i].Y < 0.6)
                    {
                        steep++;
                        if (steep == 1)
                        {
                            var wp = new Vector3(centre.X + data.PositionsLocal[i].X, centre.Y + data.PositionsLocal[i].Y, -(centre.Z + data.PositionsLocal[i].Z)).Normalized();
                            GD.Print($"[Periapsis.Godot] terrain nancheck: steep vertex at lat {Math.Asin(Math.Clamp(wp.Y, -1.0, 1.0)) * 180.0 / Math.PI:F4} lon {Math.Atan2(wp.X, -wp.Z) * 180.0 / Math.PI:F4} elevation {elevations[i].X:F0} m cos {elevations[i].Y:F3}");
                        }
                    }
                }
                if (badNormals + badElevations + badWeights > 0 || steep > 0)
                    GD.Print($"[Periapsis.Godot] terrain nancheck: chunk {count} vertices, bad normals {badNormals}, bad elevations {badElevations}, bad weights {badWeights}, slopes past 53 degrees {steep}");
            }
            // Plan 501: each vertex's place on the chunk's grid (0 to 1), which the baked ground is looked up by; a skirt vertex sits where the edge vertex it hangs from does.
            var gridT = new float[count * 2];
            const int side = TerrainChunk.VertsPerSide;
            const int grid = TerrainChunk.GridVertexCount;
            for (var i = 0; i < count; i++)
            {
                int gi, gj;
                if (i < grid)
                {
                    gi = i % side;
                    gj = i / side;
                }
                else
                {
                    var edge = (i - grid) / side;
                    var k = (i - grid) % side;
                    (gi, gj) = edge switch { 0 => (k, 0), 1 => (side - 1, k), 2 => (k, side - 1), _ => (0, k) };
                }
                gridT[i * 2] = gi / (float)(side - 1);
                gridT[i * 2 + 1] = gj / (float)(side - 1);
            }
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            arrays[(int)Mesh.ArrayType.TexUV2] = elevations;
            arrays[(int)Mesh.ArrayType.Custom0] = weights;
            arrays[(int)Mesh.ArrayType.Custom1] = tile;
            arrays[(int)Mesh.ArrayType.Custom2] = gridT;
            flags = TerrainShader.CustomFlags;
            if (wantBake)
            {
                var au = new float[grid];
                var av = new float[grid];
                var ae = new float[grid];
                var ac = new float[grid];
                var fam = new float[grid * 4];
                var til = new float[grid * 3];
                for (var i = 0; i < grid; i++)
                {
                    au[i] = (float)uvs[i].X;
                    av[i] = (float)uvs[i].Y;
                    ae[i] = (float)elevations[i].X;
                    ac[i] = (float)elevations[i].Y;
                    Array.Copy(weights, i * 4, fam, i * 4, 4);
                    Array.Copy(tile, i * 3, til, i * 3, 3);
                }
                bakeAttributes = new TerrainGroundBake.ChunkAttributes(au, av, ae, ac, fam, til);
            }
        }
        else
        {
            // Water chunks carry the tiling position for the wave noise (plan 326).
            var tile = new float[count * 3];
            var period = TerrainShadingRules.TilePeriodMetres;
            var originX = Mod(centre.X, period);
            var originY = Mod(centre.Y, period);
            var originZ = Mod(-centre.Z, period);
            for (var i = 0; i < count; i++)
            {
                tile[i * 3] = (float)(originX + data.PositionsLocal[i].X);
                tile[i * 3 + 1] = (float)(originY + data.PositionsLocal[i].Y);
                tile[i * 3 + 2] = (float)(originZ - data.PositionsLocal[i].Z);
            }
            arrays[(int)Mesh.ArrayType.Custom1] = tile;
            flags = WaterShader.CustomFlags;
        }
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        // Plan 1499: a terrain chunk far enough for its vertices to be closer than the preset needs draws every second or fourth one (the vertex data is the full chunk's).
        arrays[(int)Mesh.ArrayType.Index] = withUv && step > 1 ? TerrainChunk.DecimatedTriangles(face, step) : data.Triangles;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, flags);
        return mesh;
    }

    /// <summary>Plan 354 diagnostic: <c>PERIAPSIS_TERRAIN_NANCHECK=1</c> reports chunks with non-finite or zero normals, elevations or family weights.</summary>
    private static readonly bool NanCheck = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_NANCHECK") == "1";

    private static double Mod(double value, double period) => value - Math.Floor(value / period) * period;

    /// <summary>Stops the build workers. Nodes go with the scene.</summary>
    public void Dispose() => _scheduler.Dispose();
}
