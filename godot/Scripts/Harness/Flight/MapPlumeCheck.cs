// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.GodotHead.Map;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>map-plume</c> scenario (plan 1548): an engine flame must not be drawn on the frames after the map closes when the burn was stopped while the map was open (the craft behind the
/// map is posed five times a second, plan 1487). Kerbal X on the pad (<c>-craft</c>), staged at 1 s at full throttle. Four cycles, each: the map opens, 0.2 s later the throttle is cut, 0.07 s
/// after that (two frames, inside the 200 ms between two poses of the craft behind the map) the map closes, 0.63 s later the engines are lit again. Every frame the scenario counts the plume
/// tubes that are shown and the engines the snapshot says run.
/// <para>
/// Held: on every frame after the map closed and before the relight, no plume tube is shown and no engine runs. Also recorded, to show that the cut fell inside the gap between two poses at
/// least once: the frames behind the open map after the cut that still showed a flame.
/// </para>
/// </summary>
public sealed class MapPlumeCheck
{
    public const string Scenario = "map-plume";
    public const double ScenarioSeconds = 11.0;
    private const double StageAtSeconds = 1.0;
    private const double CutAfterOpen = 0.2, CloseAfterOpen = 0.27, RelightAfterOpen = 0.9;
    private static readonly double[] CycleStarts = { 3.0, 5.0, 7.0, 9.0 };

    public static bool IsScenario(string? scenario) => string.Equals(scenario, Scenario, StringComparison.OrdinalIgnoreCase);

    private readonly DemoFreePlaySession _session;
    private readonly VesselNodes _vessel;
    private readonly MapView _map;
    private bool _staged;
    private int _tubesBeforeCut;
    private int _framesBehindMap, _staleFramesBehindMap;
    private int _framesAfterClose, _framesFlameAfterClose, _framesRunningAfterClose, _firstFlameFrameTubes = -1;
    private double _lastFlameAfterClose = -1;
    private readonly List<object> _closeFrames = new();

    /// <summary>True when a flame was drawn after the map closed, or the run never exercised the case (the exit code is then 1).</summary>
    public bool Failed { get; private set; }

    // Orbit (plan 1554): one burn from 1 s to 4 s, the map open from 2.5 s (the burn stops behind it), closed at 15 s, long after the engine stopped and the physics rate dropped.
    private const double OrbitCutAt = 4.0, OrbitMapOpenAt = 2.5, OrbitMapCloseAt = 15.0, OrbitWarpFrom = 6.0, OrbitWarpTo = 12.0, OrbitWarpRate = 50.0;
    /// <summary>The scenario's length: the orbit run waits several seconds behind the open map after the burn, so it is longer.</summary>
    public static double SecondsFor(string? site) => string.Equals(site, "orbit", StringComparison.OrdinalIgnoreCase) ? OrbitMapCloseAt + 4.0 : ScenarioSeconds;

    private readonly bool _orbit;
    private double _glowBaseline;
    private bool _glowBaselineTaken;
    private double _glowBehindMapAtClose;
    private int _framesGlowAfterClose, _framesEmitterAfterClose, _framesRailsAfterClose, _framesPhysicsAfterClose;
    private double _maxGlowAfterClose;
    private double _lastGlowAfterClose = -1, _lastEmitterAfterClose = -1;
    private int _stalePartsAtClose = -1, _framesRailsBehindMap;

    public MapPlumeCheck(DemoFreePlaySession session, VesselNodes vessel, MapView map, bool orbit = false, Action<string>? saveShot = null, string? shotDir = null)
    {
        _session = session;
        _vessel = vessel;
        _map = map;
        _orbit = orbit;
        // Plan 2217: PERIAPSIS_MAP_PLUME_SHOTS=1 (orbit only) saves the picture of every frame from just before the close to 1.5 s after it, one PNG a frame.
        // PERIAPSIS_MAP_PLUME_PROBE=0 leaves out the stand-in particle emitter (stock engines only).
        _saveShot = saveShot;
        _shotDir = shotDir;
        _shotsOn = orbit && saveShot is not null && shotDir is not null && Environment.GetEnvironmentVariable("PERIAPSIS_MAP_PLUME_SHOTS") is { Length: > 0 } shots && shots != "0";
        _probeOn = Environment.GetEnvironmentVariable("PERIAPSIS_MAP_PLUME_PROBE") != "0";
    }

    private readonly Action<string>? _saveShot;
    private readonly string? _shotDir;
    private readonly bool _shotsOn, _probeOn;
    private string? _pendingShot;
    private int _shotsSaved;
    private readonly List<string> _shotNames = new();

    private const double ProbeLifetime = 1.0;
    private Godot.GpuParticles3D? _probe;
    private int _framesProbeDrawnAfterClose;
    private double _lastProbeDrawnAfterClose = -1;

    /// <summary>
    /// Plan 1554: the stock parts have no model emitter, so a stand-in of the same kind (a GpuParticles3D in the model-emitter group under the vessel root, lifetime 1 s) burns with the engines.
    /// Made after the staging, which rebuilds the vessel's nodes and frees what hangs under the root.
    /// </summary>
    private void EnsureProbe()
    {
        if (!_probeOn || (_probe is not null && Godot.GodotObject.IsInstanceValid(_probe)))
            return;
        _probe = new Godot.GpuParticles3D
        {
            Name = "MapPlumeProbe",
            Amount = 32,
            Lifetime = ProbeLifetime,
            Emitting = false,
            OneShot = false,
            LocalCoords = true,
            ProcessMaterial = new Godot.ParticleProcessMaterial { Gravity = Godot.Vector3.Zero, InitialVelocityMin = 4f, InitialVelocityMax = 6f, Direction = new Godot.Vector3(0, -1, 0), Spread = 5f },
            DrawPass1 = new Godot.SphereMesh { Radius = 0.2f, Height = 0.4f },
            VisibilityAabb = new Godot.Aabb(new Godot.Vector3(-20, -20, -20), new Godot.Vector3(40, 40, 40)),
        };
        _probe.AddToGroup(ModelEmitterNodes.Group);
        _vessel.Root.AddChild(_probe);
    }

    /// <summary>True while the stand-in emitter's particle system is drawn: shown in the tree and not yet inactive (every particle dead).</summary>
    private bool ProbeDrawn() => _probe is { } p && Godot.GodotObject.IsInstanceValid(p) && p.IsVisibleInTree() && !Godot.RenderingServer.ParticlesIsInactive(p.GetBase());

    private (double Start, double Phase)? CycleAt(double t)
    {
        if (_orbit)
            return t >= OrbitMapOpenAt - 1e-9 ? (OrbitMapOpenAt, t - OrbitMapOpenAt) : null;
        foreach (var start in CycleStarts)
        {
            if (t >= start - 1e-9 && t < start + RelightAfterOpen - 1e-9)
                return (start, t - start);
        }
        return null;
    }

    /// <summary>The brightest glow channel of any slot of any part (what the nozzle and heat glow have applied to the materials).</summary>
    private double MaxGlow()
    {
        var best = 0.0;
        foreach (var glow in _vessel.Glows)
        {
            if (glow is null)
                continue;
            foreach (var slot in glow.Slots)
            {
                var c = slot.Applied;
                best = Math.Max(best, Math.Max(c.R, Math.Max(c.G, c.B)));
            }
        }
        return best;
    }

    /// <summary>Particle emitters of an engine's own effect models that are emitting.</summary>
    private int EmittingNodes()
    {
        var n = 0;
        foreach (var plumes in _vessel.Plumes)
        {
            if (plumes?.ModelEmitters is not { } emitters)
                continue;
            foreach (var e in emitters.Emitters)
            {
                if (e.NodeEmitting)
                    n++;
            }
        }
        return n;
    }

    /// <summary>The time warp of the orbit run (rails warp from 6 s to 12 s, behind the open map, as a player warps to the next burn); null on the pad run (rate 1).</summary>
    public double? Rate { get; private set; }

    private void DriveOrbit(double t)
    {
        // Plan 2217: PERIAPSIS_MAP_PLUME_WARP=0 keeps the craft in physics behind the map (no rails warp).
        Rate = t >= OrbitWarpFrom && t < OrbitWarpTo && Environment.GetEnvironmentVariable("PERIAPSIS_MAP_PLUME_WARP") != "0" ? OrbitWarpRate : 1.0;
        var stageNow = !_staged && t >= StageAtSeconds;
        if (stageNow)
            _staged = true;
        var throttle = t >= StageAtSeconds && t < OrbitCutAt ? 1.0 : 0.0;
        if (t >= StageAtSeconds + 0.3)
            EnsureProbe();
        if (_probe is { } probe && Godot.GodotObject.IsInstanceValid(probe) && probe.Emitting != throttle > 0.0)
        {
            if (throttle > 0.0)
                probe.Visible = true; // what ModelEmitterNodes.Apply does when an emitter starts
            probe.Emitting = throttle > 0.0;
        }
        var held = _session.CurrentControls;
        _session.SetControls(new FlightControls(throttle, held.Attitude, 0.0, 0.0, 0.0, StageRequested: stageNow));
        var mapWanted = t >= OrbitMapOpenAt - 1e-9 && t < OrbitMapCloseAt - 1e-9;
        if (mapWanted != _map.Active)
            _map.SetShown(mapWanted);
    }

    /// <summary>
    /// Plan 2217: one picture per harness frame around the close. The viewport still holds the frame drawn before this sample (the harness samples before it renders this one),
    /// so the picture saved at sample k+1 is the render of sample k: the name carries the state of sample k.
    /// </summary>
    private void ShootSequence(double t, int tubes, int running, bool mapOpen)
    {
        if (!_shotsOn || _saveShot is null || _shotDir is null)
            return;
        if (_pendingShot is not null)
        {
            _saveShot(Path.Combine(_shotDir, _pendingShot));
            _shotsSaved++;
            _pendingShot = null;
        }
        var since = Math.Round(t - OrbitMapCloseAt, 4);
        if (since < -0.2 - 1e-6 || since > 1.5 + 1e-6)
            return;
        var name = $"shot-{_shotNames.Count:D3}-{(mapOpen ? "map" : "closed")}-{since:+0.000;-0.000;0.000}s-tubes{tubes}-run{running}.png";
        _shotNames.Add(name);
        _pendingShot = name;
    }

    private void SampleOrbit(double t, RenderFrameSnapshot frame, int tubes, int running)
    {
        ShootSequence(t, tubes, running, _map.Active);
        var glow = MaxGlow();
        var emitting = EmittingNodes();
        if (t < StageAtSeconds)
        {
            if (!_glowBaselineTaken)
                _glowBaseline = glow;
            _glowBaselineTaken = true;
            return;
        }
        if (t < OrbitCutAt)
        {
            _tubesBeforeCut = Math.Max(_tubesBeforeCut, tubes);
            return;
        }
        if (_map.Active)
        {
            _framesBehindMap++;
            if (tubes > 0)
                _staleFramesBehindMap++;
            if (_session.PrimaryPhysics is null)
                _framesRailsBehindMap++;
            _glowBehindMapAtClose = glow;
            _stalePartsAtClose = running;
            return;
        }
        var since = Math.Round(t - OrbitMapCloseAt, 3);
        _framesAfterClose++;
        var rails = _session.PrimaryPhysics is null;
        if (rails)
            _framesRailsAfterClose++;
        else
            _framesPhysicsAfterClose++;
        if (running > 0)
            _framesRunningAfterClose++;
        if (tubes > 0)
        {
            _framesFlameAfterClose++;
            if (_firstFlameFrameTubes < 0)
                _firstFlameFrameTubes = tubes;
            _lastFlameAfterClose = since;
        }
        if (emitting > 0)
        {
            _framesEmitterAfterClose++;
            _lastEmitterAfterClose = since;
        }
        if (ProbeDrawn())
        {
            _framesProbeDrawnAfterClose++;
            _lastProbeDrawnAfterClose = since;
        }
        if (glow > _glowBaseline + 0.02)
        {
            _framesGlowAfterClose++;
            _lastGlowAfterClose = since;
        }
        _maxGlowAfterClose = Math.Max(_maxGlowAfterClose, glow);
        if (_closeFrames.Count < 24)
            _closeFrames.Add(new { afterCloseSeconds = since, tubes, running, emittingNodes = emitting, glow = Math.Round(glow, 3), onRails = rails, physicsHz = _session.PhysicsRateHz });
    }

    public void DriveBeforeStep(double t)
    {
        if (_orbit)
        {
            DriveOrbit(t);
            return;
        }
        var stageNow = !_staged && t >= StageAtSeconds;
        if (stageNow)
            _staged = true;
        var cycle = CycleAt(t);
        var cut = cycle is { Phase: >= CutAfterOpen - 1e-9 };
        var throttle = t < StageAtSeconds || cut ? 0.0 : 1.0;
        var held = _session.CurrentControls;
        _session.SetControls(new FlightControls(throttle, held.Attitude, 0.0, 0.0, 0.0, StageRequested: stageNow));
        var mapWanted = cycle is { Phase: < CloseAfterOpen - 1e-9 };
        if (mapWanted != _map.Active)
            _map.SetShown(mapWanted);
    }

    private int ShownTubes() => _vessel.Plumes.Where(p => p is not null).Sum(p => p!.Nozzles.Count(n => n.Visible));

    public void Sample(double t, RenderFrameSnapshot frame)
    {
        if (frame.Vessels.Count == 0 || frame.Vessels[0].Parts is not { } parts)
            return;
        var tubes = ShownTubes();
        var running = parts.Count(p => p.EngineRunning);
        if (_orbit)
        {
            SampleOrbit(t, frame, tubes, running);
            return;
        }
        if (CycleAt(t) is not { } cycle)
        {
            if (t >= StageAtSeconds + 0.5)
                _tubesBeforeCut = Math.Max(_tubesBeforeCut, tubes);
            return;
        }
        if (cycle.Phase < CutAfterOpen - 1e-9)
            return;
        if (_map.Active)
        {
            _framesBehindMap++;
            if (tubes > 0)
                _staleFramesBehindMap++;
            return;
        }
        _framesAfterClose++;
        if (running > 0)
            _framesRunningAfterClose++;
        if (tubes > 0)
        {
            _framesFlameAfterClose++;
            if (_firstFlameFrameTubes < 0)
                _firstFlameFrameTubes = tubes;
            _lastFlameAfterClose = Math.Round(cycle.Phase - CloseAfterOpen, 3);
        }
        if (_closeFrames.Count < 16)
            _closeFrames.Add(new { cycleStart = cycle.Start, afterCloseSeconds = Math.Round(cycle.Phase - CloseAfterOpen, 3), tubes, running });
    }

    public object Report()
    {
        Failed = _tubesBeforeCut == 0 || _framesAfterClose == 0 || _framesFlameAfterClose > 0 || _framesRunningAfterClose > 0
            || _framesEmitterAfterClose > 0 || _framesProbeDrawnAfterClose > 0;
        return new
        {
            stockOnly = !_probeOn,
            shotsSaved = _shotsSaved,
            shotNames = _shotNames,
            framesStoppedEmitterDrawnAfterClose = _framesProbeDrawnAfterClose,
            lastStoppedEmitterDrawnAfterCloseSeconds = _lastProbeDrawnAfterClose,
            orbit = _orbit,
            glowBaseline = Math.Round(_glowBaseline, 3),
            glowLastFrameBehindMap = Math.Round(_glowBehindMapAtClose, 3),
            enginesRunningLastFrameBehindMap = _stalePartsAtClose,
            framesGlowAfterClose = _framesGlowAfterClose,
            lastGlowAfterCloseSeconds = _lastGlowAfterClose,
            maxGlowAfterClose = Math.Round(_maxGlowAfterClose, 3),
            framesEmitterNodeEmittingAfterClose = _framesEmitterAfterClose,
            lastEmitterAfterCloseSeconds = _lastEmitterAfterClose,
            framesOnRailsBehindMap = _framesRailsBehindMap,
            framesOnRailsAfterClose = _framesRailsAfterClose,
            framesPhysicsAfterClose = _framesPhysicsAfterClose,
            tubesShownWhileBurning = _tubesBeforeCut,
            framesBehindOpenMapAfterCut = _framesBehindMap,
            framesBehindOpenMapStillShowingFlame = _staleFramesBehindMap,
            framesAfterClose = _framesAfterClose,
            framesFlameShownAfterClose = _framesFlameAfterClose,
            firstFlameFrameTubes = _firstFlameFrameTubes,
            lastFlameAfterCloseSeconds = _lastFlameAfterClose,
            framesEngineRunningAfterClose = _framesRunningAfterClose,
            firstFramesAfterClose = _closeFrames,
            failed = Failed,
        };
    }
}
