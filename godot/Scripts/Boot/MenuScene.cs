// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 412: the picture behind the main menu and the New Game pages: the home planet seen from space, slowly turning, lit by the sun and drawn over the starfield. It is the flight
/// scene's own parts and nothing new: <see cref="BodyNodes"/> draws the globe (the colour map, with the relief shading once its maps are baked in the background) and
/// <see cref="AtmosphereNodes"/> the starfield, the air's glow at the limb and the distance haze, with one <see cref="SunLight"/>. It reads only the install's body files (a catalogue and the
/// home body's height maps for the relief); the rest of a game is not loaded. The body data is read on a worker thread, so the menu appears at once and the planet fades in when it is ready.
/// Cheap by construction: no terrain (the camera is a few radii out), no shadows, one body, the menu's own frame cap (plan 360) holds.
/// </summary>
public sealed partial class MenuScene : Node3D
{
    /// <summary>Camera distance from the planet's centre, in planet radii.</summary>
    public const double DistanceRadii = 3.1;

    /// <summary>How far the view's aim sits above the planet's centre, in radii: the planet fills the lower part of the screen and the menu sits over its sky.</summary>
    public const double AimRaisedRadii = 0.72;

    /// <summary>The planet's turn, radians per second (one revolution in about nine minutes).</summary>
    public const double SpinRadiansPerSecond = 0.0115;

    /// <summary>The sun's direction in the scene (toward the sun): from the left, a little above and in front, so the terminator crosses the view.</summary>
    public static readonly Vector3 TowardsSun = new Vector3(-0.50f, 0.32f, 0.80f).Normalized();

    private readonly string _installRoot;
    private readonly Action<string> _log;
    private Camera3D _camera = null!;
    private SunLight _sun = null!;
    private AtmosphereNodes _atmosphere = null!;
    private BodyNodes? _bodies;
    private Task<Loaded?>? _loading;
    private Loaded? _loaded;
    private double _angle = 1.9;
    private double _shownFor;
    private float _fade;

    private sealed record Loaded(BodyRecord Body, BodyElevationCatalog? Elevation);

    public MenuScene(string installRoot, Action<string> log)
    {
        _installRoot = installRoot;
        _log = log;
        Name = "MenuScene";
    }

    /// <summary>True once the planet is drawn (the body files were read and the globe built).</summary>
    public bool PlanetShown => _bodies?.NodeFor(FlightSessionBootstrap.HomeBodyId) is not null;

    /// <summary>Plan 2256: true while the body catalogue and the height maps are still being read on the worker (the menu's loading spinner reads it).</summary>
    public bool Reading => _loading is not null;

    /// <summary>The home planet's spin root, or null before it is built.</summary>
    public Node3D? Planet => _bodies?.NodeFor(FlightSessionBootstrap.HomeBodyId);

    /// <summary>The scene's camera.</summary>
    public Camera3D Camera => _camera;

    /// <summary>True when the relief maps of the globe were baked and applied (the harness waits for it before a picture).</summary>
    public bool ReliefReady => _bodies?.ReliefReady(FlightSessionBootstrap.HomeBodyId) == true;

    /// <summary>Turns the planet to <paramref name="radians"/> and stops its spin (a repeatable picture).</summary>
    public void PinAngle(double radians)
    {
        _angle = radians;
        Pinned = true;
    }

    /// <summary>True while the planet's turn is held (<see cref="PinAngle"/>).</summary>
    public bool Pinned { get; private set; }

    public override void _Ready()
    {
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.01f, 0.01f, 0.03f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.30f, 0.33f, 0.40f),
            AmbientLightEnergy = 0.9f,
        };
        AddChild(new WorldEnvironment { Environment = environment });
        // The starfield of the flight scene's sky (plan 382): fixed to the inertial frame, full strength in space.
        _atmosphere = new AtmosphereNodes(environment);
        _sun = new SunLight(this);
        _sun.SetWorldDirectionToSun(TowardsSun);
        _camera = new Camera3D { Name = "MenuCamera", Fov = 38f, Near = 1000f, Far = 2e8f };
        AddChild(_camera);
        _camera.MakeCurrent();
        var root = _installRoot;
        _loading = Task.Run(() => Read(root, _log));
    }

    private static Loaded? Read(string installRoot, Action<string> log)
    {
        try
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var data = Periapsis.Data.Content.InstallLayout.DataDirectory(installRoot);
            var stock = Periapsis.Data.Scene.BodyCatalogue.BuildFromInstall(data);
            var text = StockBodyConfigGenerator.Generate(stock, data);
            var home = BodyCatalogueConfig.Parse(text).ToList().FirstOrDefault(b => b.Id == FlightSessionBootstrap.HomeBodyId);
            if (home.EquatorialRadius is not double radius || radius <= 0)
                return null;
            log($"[Periapsis.Godot] menu scene: body catalogue read in {started.ElapsedMilliseconds} ms");
            var elevation = BodyElevationCatalog.Load(installRoot);
            log($"[Periapsis.Godot] menu scene: height maps read in {started.ElapsedMilliseconds} ms");
            return new Loaded(home, elevation);
        }
        catch (Exception ex)
        {
            log("[Periapsis.Godot] menu scene: the planet could not be prepared: " + ex.Message);
            return null;
        }
    }

    public override void _Process(double delta)
    {
        if (_loaded is null)
        {
            if (_loading is { IsCompleted: true } done)
            {
                _loaded = done.Result;
                _loading = null;
                if (_loaded is not null)
                    Build(_loaded);
            }
            if (_loaded is null)
                return;
        }
        if (_bodies is null)
            return;
        if (!Pinned)
            _angle += SpinRadiansPerSecond * delta;
        var radius = _loaded.Body.EquatorialRadius!.Value;
        var distance = radius * DistanceRadii;
        // The planet sits on the sim -Y axis in front of a camera at the origin; the camera then moves round it, so only the planet's own turn changes between frames.
        var body = new RenderBodySnapshot(_loaded.Body.Id, _loaded.Body.Name, new Float3(0f, (float)distance, 0f), (float)radius, _angle);
        var frame = new RenderFrameSnapshot(0.0, Vec3.Zero, new[] { body }, Array.Empty<RenderVesselSnapshot>());
        _bodies.Update(frame, Vector3.Zero);
        var centre = _bodies.NodeFor(_loaded.Body.Id)!.GlobalPosition;
        // The camera looks along the planet's equator plane, a little north of it, with the aim raised so the planet fills the lower part of the screen.
        var up = Vector3.Up;
        var offset = new Vector3(0f, (float)(0.16 * distance), (float)distance);
        _camera.GlobalPosition = centre + offset;
        _camera.LookAt(centre + up * (float)(AimRaisedRadii * radius), up);
        _atmosphere.Update(frame, null, id => _bodies.NodeFor(id), _camera, TowardsSun, _loaded.Body.Id, null, new Vec3(TowardsSun.X, -TowardsSun.Z, TowardsSun.Y),
            id => _bodies.GlobeMaterialFor(id));
        // The planet eases in once built, rather than popping over the stars.
        if (_fade < 1f)
        {
            _fade = Mathf.Min(1f, _fade + (float)delta * 1.2f);
            _bodies.NodeFor(_loaded.Body.Id)!.Visible = _fade > 0.02f;
        }
        _shownFor += delta;
    }

    private void Build(Loaded loaded)
    {
        // No terrain at this distance (it starts at 1.17 radii); the sampler is for the relief maps baked in the background.
        _bodies = new BodyNodes(this, _installRoot, loaded.Elevation?.Sampler, _log, loaded.Elevation?.Biomes);
        _bodies.SunDirection = () => TowardsSun;
        _atmosphere.SetVisual(loaded.Body.Id, loaded.Body.AtmosphereVisual);
        _log($"[Periapsis.Godot] menu scene: the planet '{loaded.Body.Name}' (radius {loaded.Body.EquatorialRadius:F0} m) is drawn behind the menu");
    }
}
