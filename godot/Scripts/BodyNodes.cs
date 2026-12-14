// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Periapsis.Data.Geometry;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// One node per celestial body in the snapshot: a spin root holding the body's sphere and, for a body with a height map that the
/// camera is near, its <see cref="TerrainNodes"/> (plan 261). Position is the camera-local snapshot position mapped through
/// <see cref="GodotFrames.Position(Periapsis.Sim.Math.Float3)"/>. Rotation is the body's spin about its polar axis (sim +Z,
/// which is Godot +Y), so the root's own Y axis is the polar axis. Colour maps come from the install's
/// <c>KSP_x64_Data</c> through <see cref="BodyTextureCatalog"/>, using the shared <see cref="BodyTextureNames"/> table.
/// </summary>
/// <remarks>
/// Terrain replaces the sphere by the same distance rule the Unity head uses (<see cref="TerrainDisplayRule"/>): from far out
/// the textured sphere, close in the quadtree terrain, and the sphere is hidden while terrain is drawn (plan 296: it was a backing for
/// cracks that came from skirt walls facing into their chunk).
/// </remarks>
public sealed class BodyNodes
{
    /// <summary>Body id of the star in stock content: unlit, emissive, no surface texture.</summary>
    private const int StarId = 1;

    private static readonly Color StarBaseColor = new(1.0f, 0.93f, 0.7f);

    private sealed class BodyEntry
    {
        public Node3D Root = null!;
        public MeshInstance3D Sphere = null!;
        public StandardMaterial3D Material = null!;
        public TerrainNodes? Terrain;
        public ShaderMaterial? TerrainMaterial;
        public ulong UnwantedSinceMs;
        /// <summary>Plan 372: the globe's relief shader material (null for the star, a body without a colour map, or with relief switched off), the nominal radius, and the fade-in of the baked maps.</summary>
        public ShaderMaterial? Globe;
        public double RadiusMetres;
        public bool ReliefRequested;
        public ulong ReliefAppliedMs;
        public ReliefLibrary.Maps? ReliefMaps;
        /// <summary>Plan 601: the camera came within <see cref="PrefetchRadii"/> before the terrain was wanted, so its assets are made ahead and the switch waits for them.</summary>
        public bool PrefetchBegun;
        /// <summary>Plan 1650: a visual mod's clouds and night lights (null when it has none); looked for once the overlays are read.</summary>
        public BodyOverlayNodes? Overlays;
        public bool OverlaysLooked;
        /// <summary>Plan 1550: the terrain's material and bake system are made (a frame of their own, ahead of the nodes), waiting for the camera's band to build the nodes or the show threshold.</summary>
        public bool SurfaceReady;
        public Material? PendingSurface;
        public TerrainBakeSystem? PendingBake;
        /// <summary>Plan 1669: the camera's distance at the last terrain update, when it was (real-time microseconds), and how fast the camera closes on the body (m per real second, warp included).</summary>
        public double LastDistance;
        public ulong LastDistanceUs;
        public double ClosingSpeed;
        /// <summary>Plan 1140: the globe's eclipse uniforms are set (another body shadows it).</summary>
        public bool EclipseOn;
    }

    /// <summary>
    /// Plan 601: the camera distance (as a multiple of what the terrain's own rule uses, <see cref="TerrainDisplayRule.DefaultDistanceMultiplier"/>) from which a body's terrain assets
    /// (biome images, detail textures) are made, a little at a time, so the switch to the terrain finds them ready. 1.6 is about 120 km over a moon of 200 km radius.
    /// </summary>
    public const double PrefetchRadii = 1.6;

    /// <summary>
    /// Plan 1550 (owner): a body's terrain is built hidden (the assets, the shader and bake arrays, the nodes, the first chunks and their bakes, a step a frame, the bakes on low-priority workers) from
    /// this multiple of its own show altitude, so that crossing the show threshold only shows it. 1.33 is the owner's moon case (shown at 30 km, built from 40 km); the altitude is each body's own
    /// (<see cref="TerrainDisplayRule.DefaultDistanceMultiplier"/> over its radius and highest ground), never one absolute number. 1 builds at the threshold as before.
    /// <c>PERIAPSIS_TERRAIN_PREBUILD_FACTOR=&lt;factor&gt;</c> overrides it for a run.
    /// </summary>
    public static double TerrainPrebuildAltitudeFactor { get; set; } =
        double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_PREBUILD_FACTOR"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var factor) ? Math.Max(1.0, factor) : 1.33;

    private readonly Dictionary<int, System.Threading.Tasks.Task<BiomeSurfaceImages?>> _biomeTasks = new();

    private readonly Node3D _parent;
    private readonly string? _kspDataDirectory;
    private readonly BodyElevationSampler? _sampler;
    private readonly Action<string> _log;
    private readonly Dictionary<int, BodyEntry> _nodes = new();
    private readonly ReliefLibrary _relief;
    private readonly bool _reliefAllowed;

    /// <summary>Plan 372: the bodies' relief maps, per body: bake time, texture time, highest point, memory. Filled as each finishes (the harness writes it).</summary>
    public Dictionary<int, ReliefLibrary.Maps> ReliefStats { get; } = new();

    /// <summary>Plan 372: camera distance, in body radii, within which a body's relief maps are baked (the globe is a few degrees wide from there).</summary>
    public const double ReliefRequestRadii = 60.0;

    private const ulong ReliefFadeMs = 800;

    /// <summary>Harness knob (plan 372, <c>PERIAPSIS_FORCE_GLOBE=1</c>): never draw terrain, so the far globe and the far terrain can be compared from one camera pose.</summary>
    public static readonly bool ForceGlobe = System.Environment.GetEnvironmentVariable("PERIAPSIS_FORCE_GLOBE") == "1";
    private BodyTextureCatalog? _catalog;
    private bool _catalogTried;

    private readonly BiomeCatalogue? _biomes;
    private readonly Dictionary<int, BiomeSurfaceImages?> _biomeImages = new();

    /// <summary>Plan 343: false draws every body's ground without its biomes (the harness's before pictures); it is read when a terrain material is built and applied to the ones that exist.</summary>
    public bool BiomeDressing
    {
        get => _biomeDressing;
        set
        {
            _biomeDressing = value;
            foreach (var entry in _nodes.Values)
            {
                if (entry.TerrainMaterial is { } material)
                    TerrainShader.SetBiomeEnabled(material, value);
                entry.Terrain?.SetBakeInputs(_lodBias, value);
            }
        }
    }

    private bool _biomeDressing = true;

    public BodyNodes(Node3D parent, string? installRoot, BodyElevationSampler? sampler, Action<string> log, BiomeCatalogue? biomes = null)
    {
        _parent = parent;
        _sampler = sampler;
        _biomes = biomes;
        _log = log;
        _relief = new ReliefLibrary(log);
        // PERIAPSIS_RELIEF=off draws the globes with the plain standard material (the plan 372 "before" look and its cost reference).
        _reliefAllowed = System.Environment.GetEnvironmentVariable("PERIAPSIS_RELIEF") != "off";
        _kspDataDirectory = Periapsis.Data.Content.InstallLayout.DataDirectoryOf(installRoot);
    }

    /// <summary>Plan 431: stops the relief bake thread (it makes Godot images, so it must be gone before the scene is torn down).</summary>
    public void Shutdown()
    {
        _relief.Stop();
        foreach (var entry in _nodes.Values)
        {
            entry.Terrain?.Bake?.Stop();
            // Plan 700: the chunks the scheduler holds (hidden, pooled or in flight) are not all under the tree; the engine's teardown crashed on the ones left.
            entry.Terrain?.FreeAll();
            entry.Terrain = null;
        }
    }

    /// <summary>The spin root of a body id (its origin is the body centre), or null before its first frame.</summary>
    public Node3D? NodeFor(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) ? entry.Root : null;

    /// <summary>Plan 1669: true while a body's terrain is built or being built (shown, or hidden ahead of a descent): its surface objects are built from then on too.</summary>
    public bool TerrainUnderway(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) && entry.UnwantedSinceMs == 0 && (entry.Terrain is not null || entry.SurfaceReady);

    /// <summary>
    /// When set, terrain is built for this camera position (body-local Godot space of whichever body has terrain) instead of the
    /// real camera. The harness uses it to get the finest chunks at a measured point (plan 261). Null in normal play.
    /// </summary>
    public Vector3? TerrainCameraOverrideBodyLocal { get; set; }

    /// <summary>The camera's forward in Godot world space (plan 345): terrain chunks are requested starting where the camera looks. Null leaves the order to the distance alone.</summary>
    public Vector3? CameraForwardWorld { get; set; }

    /// <summary>Plan 1499: the camera's vertical field of view (degrees) and the viewport's height (pixels) the terrain's screen-space level of detail is measured in (0: the legacy distance rule).</summary>
    public double CameraFovDegrees { get; set; }

    /// <inheritdoc cref="CameraFovDegrees"/>
    public double ViewportHeightPixels { get; set; }

    /// <summary>Plan 1499: the graphics preset code (0 Low, 1 Medium, 2 High) the terrain's vertex spacing target follows.</summary>
    public int TerrainLodPreset { get; set; } = 2;

    /// <summary>How long a body's terrain stays built after the camera left it, milliseconds (plan 345).</summary>
    public const ulong FreeTerrainAfterMs = 8000;

    private float _lodBias = 1.5f;
    private float _detailQuality = 2.0f;

    /// <summary>
    /// Plan 345: the graphics preset's shader levels (<see cref="Periapsis.Data.Settings.GraphicsQualityRules.ShaderLevels"/>), on every terrain material now and on the ones made later.
    /// </summary>
    public void SetQuality(float lodBias, float detailQuality)
    {
        _lodBias = lodBias;
        _detailQuality = detailQuality;
        foreach (var entry in _nodes.Values)
        {
            if (entry.TerrainMaterial is { } material)
                TerrainShader.SetQuality(material, _lodBias, _detailQuality);
            entry.Terrain?.SetWaterLodBias(_lodBias);
            entry.Terrain?.SetBakeInputs(_lodBias, _biomeDressing);
        }
    }

    private Color _starTint = Colors.White;

    /// <summary>
    /// Tints the star's disc by the sunlight reaching the camera (plan 283, <see cref="AtmosphereRules.SunlightColour"/>): white above the air, orange near the
    /// horizon. The disc is unlit, so its colour is its albedo.
    /// </summary>
    public void SetStarTint(Periapsis.Sim.Math.Vec3 tint)
    {
        var next = new Color((float)tint.X, (float)tint.Y, (float)tint.Z);
        if (next.IsEqualApprox(_starTint) || !_nodes.TryGetValue(StarId, out var entry))
            return;
        _starTint = next;
        entry.Material.AlbedoColor = StarBaseColor * next;
    }

    /// <summary>The body's surface material (the map view draws its spheres with the same colour map), or null before its first frame.</summary>
    public Material? MaterialFor(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) ? (Material?)entry.Globe ?? entry.Material : null;

    /// <summary>The body's colour map as the globe draws it (plan 372 moved the globe to a shader, so the standard material is no longer what the sphere shows), or null.</summary>
    public Texture2D? ColourMapFor(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) ? entry.Material.AlbedoTexture : null;

    /// <summary>The standard material that holds the body's colour map and its UV transform (the globe shader reads both from it), or null.</summary>
    public StandardMaterial3D? StandardMaterialFor(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) ? entry.Material : null;

    /// <summary>The globe's relief material (plan 372), or null when the body has none.</summary>

    public ShaderMaterial? GlobeMaterialFor(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) ? entry.Globe : null;

    /// <summary>
    /// True when the body's globe has nothing left to wait for: no relief shader (the star, a body without a colour map or without terrain), or its maps are on and faded in (plan 372; the
    /// harness waits for this before a picture).
    /// </summary>
    public bool ReliefSettled(int bodyId)
    {
        if (!_nodes.TryGetValue(bodyId, out var entry) || entry.Globe is null || _sampler is null || !_sampler.HasTerrain(bodyId) || entry.RadiusMetres <= 0)
            return true;
        return entry.ReliefAppliedMs != 0 && Time.GetTicksMsec() - entry.ReliefAppliedMs > ReliefFadeMs + 300;
    }

    /// <summary>True once the body's relief maps are on its globe.</summary>
    public bool ReliefReady(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) && entry.ReliefAppliedMs != 0;

    /// <summary>
    /// Plan 372: asks for the body's relief maps to be baked in the background (idempotent; ignored for a body without terrain or a colour map). Called from <see cref="Update"/> for
    /// bodies the camera is near, and by the map view for the bodies it draws.
    /// </summary>
    public void WantRelief(int bodyId)
    {
        if (!_nodes.TryGetValue(bodyId, out var entry) || entry.Globe is null || entry.ReliefRequested || _sampler is null || !_sampler.HasTerrain(bodyId) || entry.RadiusMetres <= 0)
            return;
        entry.ReliefRequested = true;
        var sampler = _sampler;
        _relief.Request(bodyId, (lat, lon) => sampler.TryGetRenderElevationMetres(bodyId, lat, lon, out var e) ? e : 0.0, entry.RadiusMetres, TerrainDisplayRule.IsOceanBody(bodyId));
    }

    private void UpdateRelief(RenderBodySnapshot body, BodyEntry entry, Vector3 cameraWorld)
    {
        if (entry.Globe is null)
            return;
        if (!entry.ReliefRequested)
        {
            if ((cameraWorld - entry.Root.GlobalPosition).Length() < ReliefRequestRadii * entry.RadiusMetres)
                WantRelief(body.Id);
            return;
        }
        if (entry.ReliefAppliedMs == 0)
        {
            if (_relief.TryTake(body.Id) is not { } maps)
                return;
            GlobeShader.SetRelief(entry.Globe, maps.Slope, maps.HorizonA, maps.HorizonB);
            entry.ReliefMaps = maps;
            entry.ReliefAppliedMs = Time.GetTicksMsec();
            ReliefStats[body.Id] = maps;
            _log($"[Periapsis.Godot] relief maps for body '{body.Name ?? body.Id.ToString()}' (id {body.Id}): baked in {maps.BakeMilliseconds:F0} ms on a background thread, textures in {maps.TextureMilliseconds:F1} ms, "
                + $"highest point {maps.MaxElevationMetres:F0} m at lat {maps.MaxElevationLatitudeDegrees:F2} lon {maps.MaxElevationLongitudeDegrees:F2}, steepest slope {maps.MaxSlope:F2}, mean horizon {maps.MeanHorizonDegrees:F2} deg, {maps.Bytes / 1048576.0:F1} MiB");
        }
        var amount = ReliefOn ? Math.Min(1.0, (Time.GetTicksMsec() - entry.ReliefAppliedMs) / (double)ReliefFadeMs) : 0.0;
        GlobeShader.SetAmount(entry.Globe, (float)amount);
        if (entry.TerrainMaterial is { } terrain)
        {
            TerrainShader.SetRelief(terrain, entry.ReliefMaps!.Slope, entry.ReliefMaps.HorizonA, entry.ReliefMaps.HorizonB);
            TerrainShader.SetReliefAmount(terrain, (float)amount, SunDirection?.Invoke() ?? Vector3.Up);
        }
    }

    /// <summary>Plan 372: the sun's direction in Godot world space (toward the sun), for the far terrain's horizon shadows. Set by the boot once the sun exists.</summary>
    public Func<Vector3?>? SunDirection { get; set; }

    /// <summary>Harness switch (plan 372): draw the body's globe with the standard material it had before this plan (false) or the relief shader (true); the cost reference of the A/B run.</summary>
    public void SetGlobeShaderOn(int bodyId, bool on)
    {
        if (_nodes.TryGetValue(bodyId, out var entry) && entry.Globe is not null)
            entry.Sphere.MaterialOverride = on ? entry.Globe : entry.Material;
    }

    /// <summary>Harness switch (plan 372): the relief shading on the globes on or off (the maps stay baked).</summary>
    public bool ReliefOn { get; set; } = true;

    /// <summary>The body's terrain, or null while it has none (not near, no height map).</summary>
    public TerrainNodes? TerrainFor(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) ? entry.Terrain : null;

    /// <summary>Plan 2094 harness (sky trace): whether the body's far globe is drawn, and how many terrain chunks are (-1 with no terrain nodes).</summary>
    public (bool GlobeVisible, int Chunks, bool TerrainVisible) SurfaceState(int bodyId) =>
        _nodes.TryGetValue(bodyId, out var entry) ? (entry.Sphere.Visible, entry.Terrain?.DrawnChunkCount ?? -1, entry.Terrain?.Visible ?? false) : (false, -1, false);

    /// <summary>Places every body for this frame and updates the terrain of those the camera is near.</summary>
    /// <param name="frame">The captured frame.</param>
    /// <param name="cameraWorld">The camera's position in Godot world space (metres from the scene origin).</param>
    public void Update(RenderFrameSnapshot frame, Vector3 cameraWorld)
    {
        foreach (var body in frame.Bodies)
        {
            if (!_nodes.TryGetValue(body.Id, out var entry))
            {
                using (LoadTimeline.Time("body nodes"))
                    entry = Create(body);
                _nodes[body.Id] = entry;
            }

            // Plan 505: a write notifies the node's whole subtree (the terrain's chunks), so an unchanged pose is not written again.
            var position = GodotFrames.Position(body);
            if (entry.Root.Position != position)
                entry.Root.Position = position;
            var basis = new Basis(Vector3.Up, body.RotationAngle);
            if (entry.Root.Basis != basis)
                entry.Root.Basis = basis;
            var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
            UpdateTerrain(body, entry, cameraWorld);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("bodies.terrain", ref lap);
            UpdateRelief(body, entry, cameraWorld);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("bodies.relief", ref lap);
            if (!entry.OverlaysLooked && Periapsis.Data.Scene.BodyOverlays.TryGet(out var overlays))
            {
                entry.OverlaysLooked = true;
                if (body.Name is { } name)
                {
                    entry.Overlays = BodyOverlayNodes.Attach(entry.Root, name, body.RadiusMetres, overlays);
                    if (entry.Overlays is { } added)
                        _log($"[Periapsis.Godot] body '{name}': {added.CloudCount} cloud layers, night lights {(added.HasLights ? "on" : "off")}");
                }
            }
        }
        if (SunLight.Latest is { } sun)
            foreach (var entry in _nodes.Values)
                entry.Overlays?.Update(entry.Root, sun.DirectionToSun, frame.UniversalTime, cameraWorld);
        UpdateEclipses(frame);
    }

    private readonly List<Periapsis.Sim.Resources.SunExposure.Occluder> _occluders = new();

    /// <summary>Plan 1140: the share of the star's disc each body's centre sees past the other bodies (1 = full sun), from the last <see cref="Update"/>; the same function the panels use.</summary>
    public Dictionary<int, double> EclipseShare { get; } = new();

    /// <summary>Plan 1240 harness: per body, the share of the star at its centre, whether its globe material carries the eclipse and whether its terrain material does.</summary>
    public static Dictionary<int, (double Share, bool Globe, bool Terrain)> LastEclipse { get; } = new();

    /// <summary>
    /// Plan 1140: a body that another body shadows is darkened by its globe shader. Per body the strongest blocker (the other body whose disc covers most of the star at the
    /// body's centre, within a margin of the body's own size) goes to the shader as an offset and radius, with the star's offset and radius, so the shader works out the
    /// share per pixel (a moon half in the planet's shadow is half dark). Written only when the numbers change.
    /// </summary>
    private void UpdateEclipses(RenderFrameSnapshot frame)
    {
        RenderBodySnapshot star = default;
        var haveStar = false;
        foreach (var b in frame.Bodies)
        {
            if (b.Id == StarId)
            {
                star = b;
                haveStar = true;
            }
        }
        if (!haveStar || star.RadiusMetres <= 0)
            return;
        var starPos = GodotFrames.Position(star);
        _occluders.Clear();
        foreach (var b in frame.Bodies)
        {
            if (b.Id != StarId && b.RadiusMetres > 0)
            {
                var p = GodotFrames.Position(b);
                _occluders.Add(new Periapsis.Sim.Resources.SunExposure.Occluder(b.Id, new Periapsis.Sim.Math.Vec3(p.X, p.Y, p.Z), b.RadiusMetres));
            }
        }
        var sun = new Periapsis.Sim.Math.Vec3(starPos.X, starPos.Y, starPos.Z);
        foreach (var body in frame.Bodies)
        {
            if (body.Id == StarId || body.RadiusMetres <= 0 || !_nodes.TryGetValue(body.Id, out var entry))
                continue;
            var centre = GodotFrames.Position(body);
            var c = new Periapsis.Sim.Math.Vec3(centre.X, centre.Y, centre.Z);
            // The strongest blocker: the lowest share at the centre, else the one whose shadow comes nearest (so a limb in the penumbra is caught).
            var best = -1;
            var bestShare = 2.0;
            var others = _oneOccluder; // plan 1556: kept (cleared for every use below), not a new list for every body every frame
            for (var i = 0; i < _occluders.Count; i++)
            {
                if (_occluders[i].BodyId == body.Id)
                    continue;
                others.Clear();
                others.Add(_occluders[i]);
                // Sampled at the centre and at the four limb points around the sun axis would be exact; the centre and the two limbs along the occluder's line are enough.
                var share = System.Math.Min(Periapsis.Sim.Resources.SunExposure.Fraction(c, sun, star.RadiusMetres, others),
                    System.Math.Min(Periapsis.Sim.Resources.SunExposure.Fraction(c + Offset(c, _occluders[i].Centre, body.RadiusMetres), sun, star.RadiusMetres, others),
                                    Periapsis.Sim.Resources.SunExposure.Fraction(c - Offset(c, _occluders[i].Centre, body.RadiusMetres), sun, star.RadiusMetres, others)));
                if (share < bestShare)
                {
                    bestShare = share;
                    best = i;
                }
            }
            if (bestShare >= 2.0)
            {
                EclipseShare[body.Id] = 1.0; // nothing else to shade it
            }
            else
            {
                // The share every other body leaves, the occluders but itself in a kept list (the same order as a FindAll, without the list and the closure).
                _exceptScratch.Clear();
                for (var i = 0; i < _occluders.Count; i++)
                {
                    if (_occluders[i].BodyId != body.Id)
                        _exceptScratch.Add(_occluders[i]);
                }
                EclipseShare[body.Id] = Periapsis.Sim.Resources.SunExposure.Fraction(c, sun, star.RadiusMetres, _exceptScratch);
            }
            var on = best >= 0 && bestShare < 0.9999;
            // Plan 1240 harness reading: the share the body's centre sees, and which materials carry the eclipse.
            LastEclipse[body.Id] = (EclipseShare[body.Id], on && entry.Globe is not null, on && entry.TerrainMaterial is not null);
            if (!on)
            {
                if (entry.EclipseOn)
                {
                    entry.Globe?.SetShaderParameter("eclipse_on", 0f);
                    entry.TerrainMaterial?.SetShaderParameter("eclipse_on", 0f);
                    entry.EclipseOn = false;
                }
                continue;
            }
            entry.EclipseOn = true;
            var o = _occluders[best];
            var occRel = new Vector3((float)(o.Centre.X - c.X), (float)(o.Centre.Y - c.Y), (float)(o.Centre.Z - c.Z));
            var sunRel = new Vector3((float)(sun.X - c.X), (float)(sun.Y - c.Y), (float)(sun.Z - c.Z));
            // The globe and the terrain (when it is drawn) take the same numbers (plan 1141).
            SetEclipse(entry.Globe, body.RadiusMetres, occRel, (float)o.Radius, sunRel, (float)star.RadiusMetres);
            SetEclipse(entry.TerrainMaterial, body.RadiusMetres, occRel, (float)o.Radius, sunRel, (float)star.RadiusMetres);
        }
    }

    private static void SetEclipse(ShaderMaterial? m, float bodyRadius, Vector3 occRel, float occRadius, Vector3 sunRel, float sunRadius)
    {
        if (m is null)
            return;
        m.SetShaderParameter("eclipse_on", 1f);
        m.SetShaderParameter("body_radius", bodyRadius);
        m.SetShaderParameter("occ_rel", occRel);
        m.SetShaderParameter("occ_radius", occRadius);
        m.SetShaderParameter("sun_rel", sunRel);
        m.SetShaderParameter("sun_radius", sunRadius);
    }

    private readonly List<Periapsis.Sim.Resources.SunExposure.Occluder> _oneOccluder = new(1);
    private readonly List<Periapsis.Sim.Resources.SunExposure.Occluder> _exceptScratch = new();

    /// <summary>A vector of the body's radius across the line to the occluder (perpendicular to it), to sample the limb.</summary>
    private static Periapsis.Sim.Math.Vec3 Offset(Periapsis.Sim.Math.Vec3 from, Periapsis.Sim.Math.Vec3 to, double radius)
    {
        var axis = (to - from).Normalized;
        var up = System.Math.Abs(axis.Y) > 0.9 ? new Periapsis.Sim.Math.Vec3(1, 0, 0) : new Periapsis.Sim.Math.Vec3(0, 1, 0);
        return Periapsis.Sim.Math.Vec3.Cross(axis, up).Normalized * radius;
    }

    /// <summary>Plan 345: frees a body's terrain (chunks, build workers, material, bake system); the globe is the surface again.</summary>
    private void FreeTerrain(BodyEntry entry, string name, int id)
    {
        if (entry.Terrain is not null)
            entry.Terrain.FreeAll();
        else
            entry.PendingBake?.Dispose();
        entry.SurfaceReady = false;
        entry.PendingSurface = null;
        entry.PendingBake = null;
        entry.Terrain = null;
        entry.TerrainMaterial = null;
        entry.UnwantedSinceMs = 0;
        entry.Sphere.Visible = true;
        _log($"[Periapsis.Godot] terrain for body '{name}' (id {id}) freed");
    }

    /// <summary>Plan 1669: real seconds of lead for the time-based prebuild; <c>PERIAPSIS_TERRAIN_PREBUILD_LEAD=&lt;s&gt;</c> overrides it for a run (0 = the fixed band only, as before).</summary>
    public static double PrebuildLeadSeconds { get; set; } =
        double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_PREBUILD_LEAD"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lead) ? Math.Max(0.0, lead) : TerrainDisplayRule.PrebuildLeadSeconds;

    /// <summary>Plan 1669: the camera's closing speed on a body in metres per real second (rises at once, falls back slowly so one still frame does not drop a build under way).</summary>
    private static double UpdateClosingSpeed(BodyEntry entry, double distance)
    {
        var now = Time.GetTicksUsec();
        if (entry.LastDistanceUs != 0)
        {
            var dt = (now - entry.LastDistanceUs) / 1e6;
            if (dt > 1e-4 && dt < 1.0)
            {
                // A camera jump (a scene or focus change) reads as an absurd speed: capped at 200 km/s.
                var raw = Math.Min((entry.LastDistance - distance) / dt, 200_000.0);
                entry.ClosingSpeed = raw > entry.ClosingSpeed ? raw : entry.ClosingSpeed + (raw - entry.ClosingSpeed) * Math.Min(1.0, dt / 2.0);
            }
        }
        entry.LastDistance = distance;
        entry.LastDistanceUs = now;
        return entry.ClosingSpeed;
    }

    /// <summary>Plan 1669: frees, now, every other body's terrain that is waiting out its grace period (the camera has left it).</summary>
    private void FreeLeftTerrains(int exceptId)
    {
        foreach (var (id, other) in _nodes)
        {
            if (id != exceptId && other.UnwantedSinceMs != 0 && (other.Terrain is not null || other.SurfaceReady))
                FreeTerrain(other, id.ToString(), id);
        }
    }

    private void UpdateTerrain(RenderBodySnapshot body, BodyEntry entry, Vector3 cameraWorld)
    {
        if (_sampler is null || body.RadiusMetres <= 0 || !_sampler.HasTerrain(body.Id))
            return;

        var radius = (double)body.RadiusMetres;
        var distance = (cameraWorld - entry.Root.GlobalPosition).Length();
        // Plan 347: a body whose ground rises well above its radius (the procedural bodies: up to 8 km on a 13 km body) draws its terrain from that much further
        // out, or the camera is inside the ground before the terrain appears.
        var want = TerrainDisplayRule.WantsTerrain(distance, radius + _sampler.MaximumProceduralElevationMetres(body.Id));
        if (ForceGlobe)
            want = false;
        // Plan 1550: the prebuild band (hidden terrain, built ahead) lies above the show threshold.
        var showAltitude = TerrainDisplayRule.DefaultDistanceMultiplier * (radius + _sampler.MaximumProceduralElevationMetres(body.Id)) - radius;
        // Plan 1669 (owner): and from the moment the camera, closing at its present speed (descent rate times warp), would reach the show threshold within PrebuildLeadSeconds.
        var closing = UpdateClosingSpeed(entry, distance);
        var prebuild = !ForceGlobe && (want || TerrainDisplayRule.WantsPrebuild(distance, radius + showAltitude, radius + showAltitude * TerrainPrebuildAltitudeFactor, closing, PrebuildLeadSeconds));
        // Plan 345: terrain of a body the camera has been away from for a while is freed (chunks, build workers, material), not kept hidden: a flight over five bodies and a return
        // to the hub left the nodes and the memory of all five. It is built again, a few seconds' work, if the camera comes back.
        if (!prebuild && (entry.Terrain is not null || entry.SurfaceReady))
        {
            var now = Time.GetTicksMsec();
            if (entry.UnwantedSinceMs == 0)
                entry.UnwantedSinceMs = now;
            if (now - entry.UnwantedSinceMs >= FreeTerrainAfterMs)
            {
                FreeTerrain(entry, body.Name ?? body.Id.ToString(), body.Id);
                return;
            }
        }
        else
        {
            entry.UnwantedSinceMs = 0;
        }
        // Plan 1669: a new body's terrain is about to be built: a terrain the camera has left (still in its grace period) is freed now, so its ground-bake texture arrays go back to the
        // pool for this one instead of a second set being allocated beside them (349 ms in one frame on the owner's machine while the home body's terrain was still held).
        if (prebuild && entry.Terrain is null && !entry.SurfaceReady)
            FreeLeftTerrains(body.Id);
        if (entry.Terrain is null)
        {
            // Plan 601: well before the switch, the biome images are baked on a worker and the detail textures read one a frame; the terrain waits for them (the globe stays) when this began ahead of time.
            var nearEnough = prebuild || TerrainDisplayRule.WantsTerrain(distance, radius + _sampler.MaximumProceduralElevationMetres(body.Id), TerrainDisplayRule.DefaultDistanceMultiplier * PrefetchRadii);
            if (nearEnough)
            {
                var ready = PrefetchTerrainAssets(body.Id, entry);
                if (!want)
                {
                    entry.PrefetchBegun = true;
                    if (!ready)
                        return;
                }
                else if (!ready && entry.PrefetchBegun)
                    return;
            }
        }
        if (prebuild && entry.Terrain is null)
        {
            var id = body.Id;
            var sampler = _sampler;
            Material surface = entry.PendingSurface ?? entry.Material;
            TerrainBakeSystem? bake = entry.PendingBake;
            // Plan 1550: the material and the bake system (the shader programs, the texture arrays) take a frame of their own, the nodes the next one (unless the terrain is wanted now).
            if (!entry.SurfaceReady && entry.Material.AlbedoTexture is { } colourMap)
            {
                // Plan 316: the colour map shaded close up with detail textures (colour-matched, mean-preserving).
                using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.create-material"))
                {
                    var (detail, means) = DetailTextures(id);
                    entry.TerrainMaterial = TerrainShader.CreateMaterial("Terrain " + (body.Name ?? id.ToString()), colourMap, detail, means, id, radius, BiomeImagesFor(id));
                }
                TerrainShader.SetBiomeEnabled(entry.TerrainMaterial, _biomeDressing);
                TerrainShader.SetQuality(entry.TerrainMaterial, _lodBias, _detailQuality);
                surface = entry.TerrainMaterial;
                // Plan 501: the home body's mid and far chunks draw a ground colour baked on a background thread.
                // Plan 1524: the other bodies' ground (their colour map dressed by the macro field, slopes and craters) is baked too.
                if (BakeAllowed && TerrainBakeSystem.IsSupported)
                {
                    using var bakeScope = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.create-bake");
                    if (!TerrainShadingRules.UsesMapAsBase(id))
                        bake = MakeBake(entry.TerrainMaterial, colourMap, radius, BiomeImagesFor(id));
                    else if (AirlessBakeAllowed)
                        bake = MakeAirlessBake(entry.TerrainMaterial, colourMap, id, radius, BiomeImagesFor(id));
                }
                entry.PendingSurface = surface;
                entry.PendingBake = bake;
                entry.SurfaceReady = true;
                if (!want)
                    return;
            }
            using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.create-nodes"))
                entry.Terrain = new TerrainNodes(
                    entry.Root, radius,
                    (lat, lon) => sampler.TryGetRenderElevationMetres(id, lat, lon, out var elevation) ? elevation : 0.0,
                    surface,
                    withWater: TerrainDisplayRule.IsOceanBody(id), bodyId: id, bake: bake);
            entry.Terrain.SetWaterLodBias(_lodBias);
            _log($"[Periapsis.Godot] terrain for body '{body.Name ?? id.ToString()}' (id {id}): max level {TerrainNodes.MaxLevel}, "
                + $"radius {radius:F0} m");
        }

        if (entry.Terrain is null)
            return;
        entry.Terrain.Visible = want;
        if (prebuild)
        {
            entry.Terrain.SetLodView(CameraFovDegrees, ViewportHeightPixels);
            entry.Terrain.SetLodPreset(TerrainLodPreset);
            Vector3? forward = TerrainCameraOverrideBodyLocal is null && CameraForwardWorld is { } look ? entry.Root.GlobalBasis.Inverse() * look : null;
            entry.Terrain.Update(TerrainCameraOverrideBodyLocal ?? entry.Root.ToLocal(cameraWorld), forward);
        }
        // Once chunks are drawn the sphere stops being the surface. Plan 296: it no longer backs the terrain (the skirt walls now face the way they
        // should, so no crack needs a backing); a brief hole before the first chunks are built is what the Unity head has too.
        var terrainShown = want && entry.Terrain.DrawnChunkCount > 0;
        entry.Sphere.Visible = !terrainShown;
    }

    /// <summary>Plan 501: <c>PERIAPSIS_TERRAIN_BAKE=off</c> draws every chunk with the full ground shader (the before picture, and the cost reference of the A/B run).</summary>
    public static readonly bool BakeAllowed = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_BAKE") != "off";

    /// <summary>Plan 1524: <c>PERIAPSIS_TERRAIN_BAKE=home</c> bakes the home body only (the other bodies draw the full ground shader, the before picture of plan 1524).</summary>
    public static readonly bool AirlessBakeAllowed = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_BAKE") != "home";

    private System.Threading.Tasks.Task<(TerrainGroundBake.MapMip Mid, TerrainGroundBake.MapMip Broad)>? _homeMapMips;
    private readonly Dictionary<int, System.Threading.Tasks.Task<(TerrainGroundBake.MapMip Mip5, TerrainGroundBake.MapMip Mip6)>> _bodyMapMips = new();

    /// <summary>
    /// Plan 1524: the ground bake of a body whose colour map is the base. The map's two blurred copies the palette reads (mips 5 and 6) are made once per body on a worker; chunks bake with
    /// <see cref="TerrainGroundBake.BakeAirlessChunk"/>.
    /// </summary>
    /// <summary>Plan 1550: the colour map's read-back and its two blurred copies, started once per body (from the prefetch, ahead of the switch, or by the bake itself).</summary>
    private System.Threading.Tasks.Task<(TerrainGroundBake.MapMip Mip5, TerrainGroundBake.MapMip Mip6)> StartAirlessMapMips(int bodyId, Texture2D colourMap)
    {
        if (_bodyMapMips.TryGetValue(bodyId, out var mips))
            return mips;
        using var mapScope = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.bake-map-readback");
        var image = colourMap.GetImage();
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        image.ClearMipmaps();
        var bytes = image.GetData();
        int width = image.GetWidth(), height = image.GetHeight();
        image.Dispose();
        return _bodyMapMips[bodyId] = System.Threading.Tasks.Task.Run(() => (TerrainGroundBake.MapMip.FromRgba8(bytes, width, height, 5), TerrainGroundBake.MapMip.FromRgba8(bytes, width, height, 6)));
    }

    private TerrainBakeSystem MakeAirlessBake(ShaderMaterial material, Texture2D colourMap, int bodyId, double radius, BiomeSurfaceImages? biome)
    {
        var mips = StartAirlessMapMips(bodyId, colourMap);
        var weightFix = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_WEIGHTFIX") != "0";
        var cratersOn = System.Environment.GetEnvironmentVariable("PERIAPSIS_CRATER_EDGE") != "off";
        var edgeFade = System.Environment.GetEnvironmentVariable("PERIAPSIS_CRATER_EDGE") != "0";
        var surface = System.Threading.Tasks.Task.Run(() => new TerrainGroundBake.AirlessSurface(radius, bodyId, biome, mips.Result.Mip5, mips.Result.Mip6, weightFix, cratersOn, edgeFade));
        return new TerrainBakeSystem(material, (attributes, lodBias, biomeOn) => TerrainGroundBake.BakeAirlessChunk(surface.Result, attributes, TerrainBakeSystem.TextureSize, lodBias, biomeOn), true, _lodBias, _biomeDressing && biome is not null, _log);
    }

    /// <summary>
    /// Plan 501: the ground bake of the home terrain. The colour map's pixels are read once (a read-back of the image), the two blurred copies the ground tint needs (mip 5 and mip 8) and the bake
    /// surface are made on a background thread.
    /// </summary>
    private TerrainBakeSystem MakeBake(ShaderMaterial material, Texture2D colourMap, double radius, BiomeSurfaceImages? biome)
    {
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.warm-baked-shaders"))
            TerrainShader.WarmBakedShaders(); // plan 1550: the other bodies' variant too, here in the load, not in the frame a moon's terrain comes up
        if (_homeMapMips is null)
        {
            // The map's pixels are read once (the image and the copy of its bytes are dropped as soon as the two blurred copies are made, on a worker).
            var image = colourMap.GetImage();
            if (image.IsCompressed())
                image.Decompress();
            image.Convert(Image.Format.Rgba8);
            image.ClearMipmaps();
            var bytes = image.GetData();
            int width = image.GetWidth(), height = image.GetHeight();
            image.Dispose();
            _homeMapMips = System.Threading.Tasks.Task.Run(() => (TerrainGroundBake.MapMip.FromRgba8(bytes, width, height, 5), TerrainGroundBake.MapMip.FromRgba8(bytes, width, height, 8)));
        }
        var mips = _homeMapMips;
        var beachVaries = System.Environment.GetEnvironmentVariable("PERIAPSIS_BEACH_VARY") != "0";
        var weightFix = System.Environment.GetEnvironmentVariable("PERIAPSIS_TERRAIN_WEIGHTFIX") != "0";
        var surface = System.Threading.Tasks.Task.Run(() => new TerrainGroundBake.Surface(radius, biome, mips.Result.Mid, mips.Result.Broad, beachVaries, weightFix));
        return new TerrainBakeSystem(material, (attributes, lodBias, biomeOn) => TerrainGroundBake.BakeChunk(surface.Result, attributes, TerrainBakeSystem.TextureSize, lodBias, biomeOn), false, _lodBias, _biomeDressing && biome is not null, _log);
    }

    /// <summary>Plan 343: the baked biome images of a body, made once per run (the terrain is freed and rebuilt as the camera comes and goes), or null for a body with no biome map.</summary>
    private BiomeSurfaceImages? BiomeImagesFor(int bodyId)
    {
        if (_biomes is null)
            return null;
        if (_biomeImages.TryGetValue(bodyId, out var cached))
            return cached;
        var started = System.Diagnostics.Stopwatch.StartNew();
        StartBiomeBake(bodyId);
        // Plan 601: normally finished long before (PrefetchTerrainAssets); a body the camera appears at (a jump, the first frame) waits for the worker here, as the bake always ran.
        var images = _biomeTasks.Remove(bodyId, out var task) ? task.Result : null;
        if (images is not null)
            _log($"[Periapsis.Godot] biome images for body {bodyId}: {images.Width}x{images.Height} baked, waited {started.ElapsedMilliseconds} ms on the main thread");
        _biomeImages[bodyId] = images;
        return images;
    }

    /// <summary>Plan 601: starts the biome image bake of a body on a worker (once; nothing for a body without a biome map).</summary>
    private void StartBiomeBake(int bodyId)
    {
        if (_biomes is null || _biomeImages.ContainsKey(bodyId) || _biomeTasks.ContainsKey(bodyId))
            return;
        if (_biomes.TryGetMap(bodyId, out var map))
            _biomeTasks[bodyId] = System.Threading.Tasks.Task.Run<BiomeSurfaceImages?>(() => BiomeSurfaceImages.Bake(map, bodyId, overrides: BiomeSurfaceRules.OverridesFor(bodyId)));
        else
            _biomeTasks[bodyId] = System.Threading.Tasks.Task.FromResult<BiomeSurfaceImages?>(null);
    }

    /// <summary>
    /// Plan 601: makes what a body's terrain needs before it is built, off the frame that builds it: the biome images on a worker, and the detail textures not yet read (one per call, each a
    /// decode and a high-pass pass). True once everything is ready.
    /// </summary>
    private bool PrefetchTerrainAssets(int bodyId, BodyEntry entry)
    {
        StartBiomeBake(bodyId);
        var biomeReady = _biomeImages.ContainsKey(bodyId) || !_biomeTasks.TryGetValue(bodyId, out var task) || task.IsCompleted;
        if (entry.Material.AlbedoTexture is null)
            return biomeReady;
        foreach (DetailFamily family in Enum.GetValues(typeof(DetailFamily)))
        {
            foreach (var name in TerrainShadingRules.TextureNames(bodyId, family))
            {
                if (!_detailTextures.TryGetValue(name, out var loaded))
                {
                    using var scope = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.prefetch-detail");
                    _detailTextures[name] = LoadDetail(name);
                    return false;
                }
                if (loaded.Texture is not null)
                    break;
            }
        }
        // Plan 1550: the one-time setup of a map-based body's ground bake, one step a call: the baked programs' parse, then the colour map's read-back (its blurred copies on a worker).
        if (BakeAllowed && AirlessBakeAllowed && TerrainShadingRules.UsesMapAsBase(bodyId) && TerrainBakeSystem.IsSupported)
        {
            if (!TerrainShader.BakedWarmed)
            {
                using var scope = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("terrain.warm-baked-shaders");
                TerrainShader.WarmBakedShaders();
                return false;
            }
            if (!_bodyMapMips.ContainsKey(bodyId))
            {
                StartAirlessMapMips(bodyId, entry.Material.AlbedoTexture);
                return false;
            }
        }
        return biomeReady;
    }

    private BodyEntry Create(RenderBodySnapshot body)
    {
        var radius = body.RadiusMetres > 0 ? body.RadiusMetres : 1000f;
        // Plan 347: a body with procedural terrain has its typical ground above the nominal radius; the far globe is sized to it so it neither sinks into the
        // terrain nor leaves a gap when the terrain takes over.
        if (_sampler?.GetProceduralTerrain(body.Id) is { } procedural && !_sampler.UsesStoredMaps(body.Id))
            radius += (float)Math.Max(0.0, procedural.MeanMetres());
        var sphere = new SphereMesh
        {
            Radius = radius,
            Height = radius * 2f,
            RadialSegments = 128,
            Rings = 64,
        };

        var material = new StandardMaterial3D { Roughness = 0.95f };
        var packMap = false;
        if (body.Id == StarId)
        {
            material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            material.AlbedoColor = StarBaseColor;
        }
        else if (BodyTextureNames.TryGet(body.Id, out var names) && LoadFirst(names.Diffuse) is { } texture)
        {
            material.AlbedoTexture = texture;
            material.AlbedoColor = Colors.White;
            // Plan 349: the colour map is laid out like the elevation map (EquirectMap: u = elevation longitude / 2 pi, lon = atan2(X, Y) on the body-fixed sim axes; v = 0.5 + lat / pi, the first stored row
            // is the south), which the terrain chunks use. The engine's sphere has u = 0 at -Z growing toward +X (so u = 0.25 + geodetic longitude / 2 pi) and v = 0 at the north pole:
            // u' = 0.5 - u and v' = 1 - v put every texel where the chunks and the sampler have it (measured: the harness's globe alignment, plan 349).
            material.Uv1Scale = new Vector3(-1f, -1f, 1f);
            material.Uv1Offset = new Vector3(0.5f, 1f, 0f);
        }
        else if (Periapsis.Data.Scene.BodySurfaces.For(body.Id)?.ColourMap is { } modMap)
        {
            // Plan 1645: a planet pack's colour map, laid out like the stock maps (rows bottom first), so the same UV turn as above. Drawn with the plain
            // material (the globe shader's relief and looks are keyed by stock body).
            var image = Image.CreateFromData(modMap.Width, modMap.Height, false, Image.Format.Rgba8, modMap.Rgba);
            image.GenerateMipmaps();
            material.AlbedoTexture = ImageTexture.CreateFromImage(image);
            material.AlbedoColor = Colors.White;
            material.Uv1Scale = new Vector3(-1f, -1f, 1f);
            material.Uv1Offset = new Vector3(0.5f, 1f, 0f);
            packMap = true;
        }
        else if (body.MapColour is { Length: 3 } rgb)
        {
            // Plan 1641: a planet pack's body (no colour map read yet) in its pack's orbit colour.
            material.AlbedoColor = new Color((float)rgb[0], (float)rgb[1], (float)rgb[2]);
            _log($"[Periapsis.Godot] body '{body.Name ?? body.Id.ToString()}' (id {body.Id}): no colour map; its config colour");
        }
        else
        {
            material.AlbedoColor = new Color(0.55f, 0.6f, 0.62f);
            _log($"[Periapsis.Godot] body '{body.Name ?? body.Id.ToString()}' (id {body.Id}): no colour map; grey fallback");
        }
        // Plan 1664: a planet pack's rim ramp, drawn as a second, added pass over the same sphere (the map view takes the material with it).
        if (Periapsis.Data.Scene.BodySurfaces.For(body.Id)?.Rim is { } rim)
            material.NextPass = RimMaterial(rim);

        // Plan 372: a body with a colour map is drawn by the globe shader (the same colours, plus the relief maps once they are baked).
        ShaderMaterial? globe = null;
        if (_reliefAllowed && !packMap && body.Id != StarId && material.AlbedoTexture is { } colourMap)
            globe = GlobeShader.CreateMaterial("Globe " + (body.Name ?? body.Id.ToString()), colourMap, material.Uv1Scale, material.Uv1Offset);
        var root = new Node3D { Name = body.Name ?? ("body" + body.Id) };
        var node = new MeshInstance3D { Name = "Sphere", Mesh = sphere, MaterialOverride = (Material?)globe ?? material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        root.AddChild(node);
        if (Periapsis.Data.Scene.BodySurfaces.For(body.Id) is { Rings.Count: > 0 } surface)
            foreach (var ring in surface.Rings)
                root.AddChild(RingNode(ring));
        _parent.AddChild(root);
        if (globe is not null)
        {
            GlobeShader.SetHomeLook(globe, !Periapsis.Data.Geometry.TerrainShadingRules.UsesMapAsBase(body.Id) && body.Id != StarId);
            if (System.Environment.GetEnvironmentVariable("PERIAPSIS_CRATERS") != "old" && Periapsis.Data.Geometry.TerrainShadingRules.UsesMapAsBase(body.Id))
                GlobeShader.SetCraterLook(globe, Periapsis.Data.Geometry.TerrainShadingRules.BodyLook(body.Id).Crater);
        }
        return new BodyEntry { Root = root, Sphere = node, Material = material, Globe = globe, RadiusMetres = body.RadiusMetres };
    }

    /// <summary>
    /// Plan 1645: a planet pack's ring: a flat annulus in the body's equatorial plane (the root's XZ, the pole is Y), turned about X by the ring's tilt,
    /// textured along the radius by its strip (u 0 = inner edge), drawn from both sides, unshaded and blended by the strip's alpha.
    /// </summary>
    /// <param name="ring">The ring.</param>
    /// <param name="unitsPerMetre">Scale of the parent (1 in flight; 1 / body radius under the map's unit sphere).</param>
    private static Shader? _rimShader;

    /// <summary>
    /// Plan 1664: the rim pass: <c>1 - (1 - facing)^power</c> reads the ramp (0 at the limb, 1 facing the viewer), and <c>blend</c> parts of it are added,
    /// lit by the sun like the globe under it (so the night side gets none).
    /// </summary>
    private static Shader RimShader => _rimShader ??= new Shader
    {
        Code = @"shader_type spatial;
render_mode blend_add, depth_draw_never, cull_back, specular_disabled;
uniform sampler2D ramp : source_color, filter_linear, repeat_disable;
uniform float rim_power = 2.06;
uniform float rim_blend = 0.3;
void fragment() {
    float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
    float position = 1.0 - pow(1.0 - facing, rim_power);
    ALBEDO = texture(ramp, vec2(position, 0.5)).rgb * rim_blend;
}
",
    };

    /// <summary>Plan 1664: the material of a body's rim pass, its ramp baked from the config's keys.</summary>
    public static ShaderMaterial RimMaterial(Periapsis.Data.Scene.BodyRim rim)
    {
        var gradient = new Gradient
        {
            Offsets = rim.Keys.Select(k => (float)k.Position).ToArray(),
            Colors = rim.Keys.Select(k => new Color((float)k.Rgba[0], (float)k.Rgba[1], (float)k.Rgba[2], (float)k.Rgba[3])).ToArray(),
        };
        var material = new ShaderMaterial { Shader = RimShader };
        material.SetShaderParameter("ramp", new GradientTexture1D { Gradient = gradient, Width = 256 });
        material.SetShaderParameter("rim_power", (float)rim.Power);
        material.SetShaderParameter("rim_blend", (float)rim.Blend);
        return material;
    }

    /// <summary>Plan 1664: the half-width of the shadow's soft edge on a ring, in body radii per unit of the config's penumbra multiplier [H: chosen so the pack's 10 gives a visibly soft edge].</summary>
    public const double RingPenumbraPerMultiplier = 0.005;

    private static Shader? _ringShader;

    /// <summary>
    /// Plan 1664: a ring's shader. Colour and alpha are the strip's times the tint; unlit draws that as is. Lit, the sun lights either face (a ring is a
    /// cloud of particles, so it is bright from both sides and half as bright edge-on), times the share of the sun's direction not blocked by the body
    /// (a sphere of <c>body_radius</c> at the node's origin; <c>penumbra</c> is the soft edge's half-width in radii).
    /// </summary>
    private static Shader RingShader => _ringShader ??= new Shader
    {
        Code = @"shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_never, specular_disabled;
uniform sampler2D strip : source_color, filter_linear, repeat_disable, hint_default_white;
uniform vec4 tint : source_color = vec4(1.0);
uniform float unlit = 0.0;
uniform float body_radius = 0.0;
uniform float penumbra = 0.005;
varying vec3 v_pos;
varying vec3 v_centre;
varying float v_radius;
void fragment() {
    vec4 c = texture(strip, vec2(UV.x, 0.5)) * tint;
    ALPHA = c.a;
    v_pos = VERTEX;
    v_centre = (VIEW_MATRIX * vec4(NODE_POSITION_WORLD, 1.0)).xyz;
    v_radius = body_radius * length(MODEL_MATRIX[0].xyz);
    if (unlit > 0.5) {
        ALBEDO = vec3(0.0);
        EMISSION = c.rgb;
    } else {
        ALBEDO = c.rgb;
    }
}
void light() {
    float lit = 1.0;
    if (v_radius > 0.0) {
        vec3 to_centre = v_centre - v_pos;
        float along = dot(to_centre, LIGHT);
        if (along > 0.0) {
            float miss = length(to_centre - along * LIGHT);
            lit = smoothstep(v_radius * (1.0 - penumbra), v_radius * (1.0 + penumbra), miss);
        }
    }
    float facing = 0.5 + 0.5 * abs(dot(NORMAL, LIGHT));
    DIFFUSE_LIGHT += LIGHT_COLOR / PI * ATTENUATION * lit * facing;
}
",
    };

    public static MeshInstance3D RingNode(Periapsis.Data.Scene.BodyRing ring, double unitsPerMetre = 1.0)
    {
        const int segments = 256;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var inner = (float)(ring.InnerRadiusMetres * unitsPerMetre);
        var outer = (float)(ring.OuterRadiusMetres * unitsPerMetre);
        void V(Vector3 d, float r, float u)
        {
            st.SetNormal(Vector3.Up);
            st.SetUV(new Vector2(u, 0.5f));
            st.AddVertex(d * r);
        }
        for (var i = 0; i < segments; i++)
        {
            var a0 = Mathf.Tau * i / segments;
            var a1 = Mathf.Tau * (i + 1) / segments;
            var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0));
            var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
            V(d0, inner, 0); V(d0, outer, 1); V(d1, outer, 1);
            V(d0, inner, 0); V(d1, outer, 1); V(d1, inner, 0);
        }
        // Plan 1664: the config's shading: the strip's alpha times the colour's makes the ring see-through; a lit ring takes the sun from either face
        // and darkens where the body stands between it and the sun, with a soft edge the config's penumbra widens.
        var material = new ShaderMaterial { Shader = RingShader };
        material.SetShaderParameter("tint", new Color((float)ring.Colour[0], (float)ring.Colour[1], (float)ring.Colour[2], (float)ring.Alpha));
        material.SetShaderParameter("unlit", ring.Unlit ? 1f : 0f);
        material.SetShaderParameter("body_radius", (float)(ring.BodyRadiusMetres * unitsPerMetre));
        material.SetShaderParameter("penumbra", (float)(RingPenumbraPerMultiplier * ring.PenumbraMultiplier));
        if (ring.Strip is { } strip)
        {
            var image = Image.CreateFromData(strip.Width, strip.Height, false, Image.Format.Rgba8, strip.Rgba);
            material.SetShaderParameter("strip", ImageTexture.CreateFromImage(image));
        }
        return new MeshInstance3D
        {
            Name = "Ring",
            Mesh = st.Commit(),
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Basis = new Basis(Vector3.Right, Mathf.DegToRad((float)ring.TiltDegrees)),
        };
    }

    /// <summary>The terrain shading material of a body (plan 316), or null before its terrain exists or when it has no colour map.</summary>
    public ShaderMaterial? TerrainMaterialFor(int bodyId) => _nodes.TryGetValue(bodyId, out var entry) ? entry.TerrainMaterial : null;

    private readonly Dictionary<string, (ImageTexture? Texture, double MeanLuminance)> _detailTextures = new();

    /// <summary>The four detail textures of a body (grass, rock, sand, snow) by the shared rule; a missing one is null (logged) and contributes no detail.</summary>
    private (ImageTexture?[] Textures, float[] MeanLuminance) DetailTextures(int bodyId)
    {
        var result = new ImageTexture?[4];
        var means = new float[] { 1f, 1f, 1f, 1f };
        foreach (DetailFamily family in Enum.GetValues(typeof(DetailFamily)))
        {
            foreach (var name in TerrainShadingRules.TextureNames(bodyId, family))
            {
                if (!_detailTextures.TryGetValue(name, out var loaded))
                {
                    loaded = LoadDetail(name);
                    _detailTextures[name] = loaded;
                }
                if (loaded.Texture is not null)
                {
                    result[(int)family] = loaded.Texture;
                    means[(int)family] = (float)loaded.MeanLuminance;
                    break;
                }
            }
            if (result[(int)family] is null)
                _log($"[Periapsis.Godot] terrain detail texture for {family} on body {bodyId} not found; no detail from that family");
        }
        return (result, means);
    }

    /// <summary>
    /// A detail image by texture name: of the catalogue's entries with that name, the biggest in DXT1/DXT5 up to 1024 square, turned into the detail image
    /// (<see cref="BuildDetailImage"/>).
    /// </summary>
    private (ImageTexture? Texture, double MeanLuminance) LoadDetail(string name)
    {
        var catalog = Catalog();
        if (catalog is null)
            return (null, 1.0);
        TextureEntry? best = null;
        foreach (var entry in catalog.FindByName(name))
        {
            if (entry.TextureFormat is not (10 or 12) || entry.Width > 1024)
                continue;
            if (best is null || entry.Width > best.Width)
                best = entry;
        }
        if (best is null)
        {
            _log($"[Periapsis.Godot] terrain detail texture '{name}': no entry with mips in DXT1/DXT5 up to 1024");
            return (null, 1.0);
        }
        var image = CatalogImages.Decode(catalog, best, name, _log);
        if (image is null)
            return (null, 1.0);
        var (detail, mean) = BuildDetailImage(image);
        _log($"[Periapsis.Godot] terrain detail texture '{name}': {best.Width}x{best.Height} read, detail image mean ratio {mean:F4}");
        return (ImageTexture.CreateFromImage(detail), mean);
    }

    /// <summary>
    /// The detail image of a texture (plan 316): per texel, the linear luminance divided by the average of its <see cref="TerrainShadingRules.ReferenceBlockTexels"/> square
    /// block (a high-pass, so blotches larger than the block cancel), limited to <see cref="TerrainShadingRules.MaxDetailRatio"/>, in a one-channel half-float image
    /// with a mip chain (so the far field averages to the same mean). The second result is the mean of that image, which the shader divides by so a patch averages 1.
    /// </summary>
    private static (Image Detail, double Mean) BuildDetailImage(Image source)
    {
        var image = (Image)source.Duplicate();
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        image.ClearMipmaps();
        var data = image.GetData();
        var table = new double[256];
        for (var i = 0; i < 256; i++)
        {
            var c = i / 255.0;
            table[i] = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        int w = image.GetWidth(), h = image.GetHeight();
        const int block = TerrainShadingRules.ReferenceBlockTexels;
        var lum = new double[w * h];
        for (var p = 0; p < lum.Length; p++)
            lum[p] = 0.2126 * table[data[p * 4]] + 0.7152 * table[data[p * 4 + 1]] + 0.0722 * table[data[p * 4 + 2]];
        // The block average is wrapped (the texture tiles), so the ratio is defined for every texel.
        var bytes = new byte[w * h * 2];
        var ratios = new double[w * h];
        for (var by = 0; by < h; by += block)
        {
            for (var bx = 0; bx < w; bx += block)
            {
                double sum = 0.0;
                var n = 0;
                for (var y = by; y < Math.Min(by + block, h); y++)
                    for (var x = bx; x < Math.Min(bx + block, w); x++)
                    {
                        sum += lum[y * w + x];
                        n++;
                    }
                var average = Math.Max(sum / n, 1e-4);
                for (var y = by; y < Math.Min(by + block, h); y++)
                    for (var x = bx; x < Math.Min(bx + block, w); x++)
                        ratios[y * w + x] = Math.Min(lum[y * w + x] / average, TerrainShadingRules.MaxDetailRatio);
            }
        }
        double total = 0.0;
        for (var p = 0; p < ratios.Length; p++)
        {
            var half = (Half)ratios[p];
            total += (double)half;
            BitConverter.TryWriteBytes(new Span<byte>(bytes, p * 2, 2), half);
        }
        var detail = Image.CreateFromData(w, h, false, Image.Format.Rh, bytes);
        detail.GenerateMipmaps();
        return (detail, Math.Max(total / ratios.Length, 1e-4));
    }

    private ImageTexture? LoadFirst(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var texture = LoadNamed(name);
            if (texture is not null)
                return texture;
        }
        return null;
    }

    private ImageTexture? LoadNamed(string name)
    {
        var catalog = Catalog();
        if (catalog is null)
            return null;
        var entry = catalog.FindFirst(name);
        if (entry is null)
        {
            _log($"[Periapsis.Godot] body texture '{name}' not in the install catalogue");
            return null;
        }
        Image? image;
        using (LoadTimeline.Time("body textures decode"))
            image = CatalogImages.Decode(catalog, entry, name, _log);
        using (LoadTimeline.Time("body textures upload"))
            return image is null ? null : ImageTexture.CreateFromImage(image);

    }

    /// <summary>The install's texture catalogue (built on first use), or null when the data folder is missing. Shared with the UI's stage icon atlas (plan 267).</summary>
    public BodyTextureCatalog? SharedCatalog => Catalog();

    private BodyTextureCatalog? Catalog()
    {
        if (_catalogTried)
            return _catalog;
        _catalogTried = true;
        if (_kspDataDirectory is null || !Directory.Exists(_kspDataDirectory))
        {
            _log("[Periapsis.Godot] KSP_x64_Data not found; all bodies untextured");
            return null;
        }
        using (LoadTimeline.Time("body texture catalogue"))
            _catalog = LoadingMode.Legacy ? BodyTextureCatalog.Build(_kspDataDirectory) : SharedBodyTextures.Get(_kspDataDirectory);
        _log($"[Periapsis.Godot] body texture catalogue: {_catalog?.Count ?? 0} textures indexed");
        return _catalog;
    }
}
