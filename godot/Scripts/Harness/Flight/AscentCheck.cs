// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Time;

namespace Periapsis.GodotHead;

/// <summary>
/// The harness scenario <c>ascent</c> (plan 268, roadmap step 4's "done when"): Kerbal X from the pad to an orbit whose periapsis is above the
/// atmosphere, flown the way a player flies it, and nothing else. The script has no access to the sim: it reads only what the HUD shows
/// (<see cref="FlightHudSnapshot"/>: altitude, vertical and surface speed, heading, pitch, apoapsis, periapsis, the vessel axes the navball is drawn
/// from, the stage stack's fuel bars) and its output is one <see cref="FlightKeyState"/> per frame (the keys W/S/A/D, Z, X, T, Space, the warp
/// keys) handed to <see cref="FlightInput.Apply(in FlightKeyState, double)"/>, the code the keyboard goes through, plus presses of the HUD's
/// stability-assist hold buttons. It is a test of the controls and the HUD wiring, not an autopilot.
/// </summary>
/// <remarks>
/// <para>Phases: stability assist on, full throttle, stage; climb straight up to <see cref="KickAltitudeMetres"/>; tilt the nose east to
/// <see cref="KickPitchDegrees"/> with the pitch and yaw keys (closed on the nose direction against the vessel axes, with the predicted error, so the
/// pulses end before the nose arrives); hold that attitude until the velocity has come round to the nose, then the Prograde hold button; stage when the
/// fuel bar of the burning stage is empty; cut the throttle at <see cref="TargetApoapsisMetres"/>; coast under warp (the warp keys, a step at a time)
/// to just before the apoapsis; burn prograde until the periapsis clears <see cref="TargetPeriapsisMetres"/>; cut.</para>
/// </remarks>
public sealed class AscentCheck
{
    /// <summary>Plan 2371 D: the apoapsis the scenario cuts the throttle at, above the atmosphere top by this margin (80 km on the stock body).</summary>
    public const double AtmosphereApoapsisMarginMetres = 10_000.0;
    /// <summary>Plan 2371 D: the apoapsis when the pad body has no atmosphere (and the stock body's 80 km).</summary>
    public const double NoAtmosphereApoapsisMetres = 80_000.0;
    public const double KickAltitudeMetres = 600.0;
    /// <summary>Plan 2373 D: the pitch programme's horizon on the stock body (atmosphere top 70 km), and the atmosphere top it scales from.</summary>
    public const double StockHorizonAltitudeMetres = 45_000.0;
    public const double StockAtmosphereTopMetres = 70_000.0;
    public const double SteerDeadbandDegrees = 0.7;
    public const double SteerLeadSeconds = 1.2;
    /// <summary>The circularisation burn starts this many seconds before the apoapsis (the player reads the time to apoapsis off the orbit display).</summary>
    public const double BurnLeadSeconds = 8.0;
    private const double StageCooldownSeconds = 1.5;
    /// <summary>After the cut the orbit is coasted for this long (a little over one orbit) at <see cref="CoastWarp"/>, and must be unchanged.</summary>
    public const double StabilityCoastSeconds = 2_000.0;
    public const double CoastWarp = 100.0;
    public const double StabilityToleranceMetres = 1_000.0;
    private const double LogEverySeconds = 10.0;
    /// <summary>Plan 2371 B: the engines of a fired stage must burn this long after the press, or the ignition was refused.</summary>
    public const double IgnitionSeconds = 3.0;
    /// <summary>Plan 2371 B: the run fails when the simulated time does not move for this long (harness time).</summary>
    public const double UtStallSeconds = 5.0;

    private enum Phase { Wait, Vertical, Turn, Coast, Circularise, Done }

    private readonly DemoFreePlaySession _session;
    private readonly Hud _hud;
    private readonly FlightInput _input;
    private readonly Action _finish;
    private readonly Action<string> _saveShot;
    private readonly string _outDir;
    private readonly Action<string> _log;
    private readonly double _atmosphereTopMetres;
    private readonly double _padMu, _padRadiusMetres;
    /// <summary>Plan 2373 D: the largest |pitch error| of the Turn phase, and the altitude where it was (NaN until the turn runs).</summary>
    private double _turnPitchErrorMax = double.NaN, _turnPitchErrorMaxAltitude = double.NaN;
    private readonly List<Dictionary<string, object?>> _samples = new();
    private readonly List<string> _events = new();
    private Phase _phase = Phase.Wait;
    private double _phaseStart;
    private double _lastStage = -100.0;
    private double _lastLog = -100.0;
    private double _prevPitchError = double.NaN, _prevYawError = double.NaN;
    private int _stagePresses;
    private int _keyFrames;
    private int _inputChanges;
    private FlightKeyState _previousKeys;
    private bool _sasPressed, _maxPressed, _launched;
    private bool _done;
    private bool _failed;
    private string? _failReason;
    private double? _finalApoapsis, _finalPeriapsis, _finalUt;
    private double _startUt;
    private double? _lastUt;
    private double _thrustDeltaV;
    private double _maxWarp = 1.0;
    private double _maxApoapsis;
    private bool _shot;
    private double _cutUt;
    private double? _cutApoapsis, _cutPeriapsis;
    private double? _coastedSeconds;
    private SpinWindow? _spin;
    private readonly List<Dictionary<string, object?>> _spinWindows = new();

    /// <summary>Plan 2371 C: one window of low-thrust burning (the spin motors), with the body-frame rates across it.</summary>
    private sealed class SpinWindow
    {
        private readonly double _startT, _startAltitude;
        private readonly Vec3 _startOmega;
        private double _endT, _endAltitude, _peak;
        private Vec3 _endOmega;

        public SpinWindow(double t, double altitude, Vec3 omega)
        {
            _startT = t;
            _startAltitude = altitude;
            _startOmega = omega;
            _endT = t;
            _endAltitude = altitude;
            _endOmega = omega;
            _peak = omega.Magnitude;
        }

        public void Extend(double t, double altitude, Vec3 omega)
        {
            _endT = t;
            _endAltitude = altitude;
            _endOmega = omega;
            _peak = Math.Max(_peak, omega.Magnitude);
        }

        public Dictionary<string, object?> ToReport()
        {
            var end = new[] { _endOmega.X, _endOmega.Y, _endOmega.Z };
            var dominant = Array.IndexOf(end.Select(Math.Abs).ToArray(), end.Select(Math.Abs).Max());
            return new Dictionary<string, object?>
            {
                ["startT"] = Math.Round(_startT, 2),
                ["endT"] = Math.Round(_endT, 2),
                ["altitudeStartMetres"] = Math.Round(_startAltitude, 1),
                ["altitudeEndMetres"] = Math.Round(_endAltitude, 1),
                ["omegaStartBodyRadPerSecond"] = new[] { _startOmega.X, _startOmega.Y, _startOmega.Z }.Select(v => Math.Round(v, 5)).ToArray(),
                ["omegaEndBodyRadPerSecond"] = end.Select(v => Math.Round(v, 5)).ToArray(),
                ["peakRadPerSecond"] = Math.Round(_peak, 5),
                ["dominantAxisAtEnd"] = dominant,
            };
        }
    }
    /// <summary>Plan 2371 B: the stage the last press fired (when it carried engines) and the harness time of the press, until its engines burn or leave.</summary>
    private (int Stage, double PressT)? _ignitionWatch;
    private double _utSeen = double.NaN, _utSinceT;

    /// <summary>True when the flight did not reach an orbit above the atmosphere (the exit code is then 1).</summary>
    public bool Failed { get; private set; }

    /// <summary>The warp rate the next step runs at (the warp keys set it through <see cref="FlightInput"/>).</summary>
    public double Rate => _input.Warp;

    /// <summary>The periapsis the flight must clear: the atmosphere top plus a margin.</summary>
    public double TargetPeriapsisMetres => _atmosphereTopMetres + 3_000.0;

    /// <summary>The apoapsis the flight is cut at (plan 2371 D): the argument when given, else the pad body's atmosphere top plus the margin.</summary>
    public double TargetApoapsisMetres { get; }

    /// <summary>The pitch programme's horizon (plan 2373 D): the nose reaches the horizon at this altitude. It scales with the pad body's atmosphere top.</summary>
    public double HorizonAltitudeMetres { get; }

    /// <param name="apoapsisMetres">The <c>-ascent-apoapsis</c> argument, or null to follow the pad body.</param>
    /// <param name="horizonMetres">The <c>-ascent-horizon</c> argument, or null to scale the horizon with the pad body.</param>
    public AscentCheck(DemoFreePlaySession session, Hud hud, FlightInput input, Action finish, Action<string> saveShot, string outDir, Action<string> log,
        double? apoapsisMetres = null, double? horizonMetres = null)
    {
        _session = session;
        _hud = hud;
        _input = input;
        _finish = finish;
        _saveShot = saveShot;
        _outDir = outDir;
        _log = log;
        // Plan 2371 D: the stock body's numbers are the fallback (a body the catalogue gives no radius or atmosphere to).
        double top = StockAtmosphereTopMetres;
        double mu = 3.5316e12, radius = 600_000.0;
        bool hasAtmosphere = false;
        foreach (var body in session.World.Bodies)
        {
            if (body.Id != session.PadBodyId)
                continue;
            if (body.AtmosphereTopAltitude is { } atmosphere)
            {
                top = atmosphere;
                hasAtmosphere = true;
            }
            mu = body.Mu;
            radius = body.EquatorialRadius ?? radius;
        }
        _atmosphereTopMetres = top;
        _padMu = mu;
        _padRadiusMetres = radius;
        TargetApoapsisMetres = apoapsisMetres ?? (hasAtmosphere ? top + AtmosphereApoapsisMarginMetres : NoAtmosphereApoapsisMetres);
        // Plan 2373 D: the horizon scales with the atmosphere top (0.65 of it; 45 km of the stock 70 km), so a body with a thicker air ascends on a
        // programme that reaches its horizon in the air. A body with no atmosphere keeps the stock 45 km.
        HorizonAltitudeMetres = horizonMetres ?? (hasAtmosphere ? StockHorizonAltitudeMetres * top / StockAtmosphereTopMetres : StockHorizonAltitudeMetres);
        _startUt = session.UniversalTime;
    }

    /// <summary>Reads the HUD, decides this frame's keys and hands them to the input code. Called before each step.</summary>
    public void DriveBeforeStep(double t)
    {
        // Plan 1671: the delta-v the engines actually gave (thrust over mass through the flight, at the pressure each burn was in, no losses taken off),
        // the number the editor's Ascent readout estimates beforehand.
        var ut = _session.UniversalTime;
        if (_lastUt is { } last && ut > last && _session.PrimaryPhysics is { Mass: > 0 } phys)
            _thrustDeltaV += _session.AppliedThrustNewtons / phys.Mass * (ut - last);
        _lastUt = ut;
        if (_done)
        {
            _input.Apply(default, Harness.FixedStepSeconds);
            return;
        }
        if (_session.BuildFlightHudSnapshot() is not { } hud)
        {
            _input.Apply(default, Harness.FixedStepSeconds);
            return;
        }

        var keys = new FlightKeyState();
        var altitude = hud.SeaLevelAltitudeMetres;
        var vertical = hud.VerticalSpeedMetresPerSecond;
        var speed = hud.SurfaceSpeedMetresPerSecond;

        if (_session.IsCrashed)
            Fail("the vessel crashed");
        // Plan 2371 B: a lost command part ends the flight, and a frozen UT (the run hung for 4 minutes after "Command lost" with UT at 179.5)
        // is a failure after 5 s of harness time, not a run that presses on until the wallclock limit.
        if (_session.LastFlightEnd is { Cause: FlightEndCause.CommandLost })
            Fail("command lost");
        if (ut != _utSeen)
        {
            _utSeen = ut;
            _utSinceT = t;
        }
        else if (t - _utSinceT >= UtStallSeconds)
            Fail($"simulated time stopped at {ut:F1} s (UT unchanged for {UtStallSeconds:F0} s of harness time)");

        switch (_phase)
        {
            case Phase.Wait:
                // The first frames: stability assist on (T, only if the HUD shows it off), full throttle (Z), then stage (Space).
                if (!_sasPressed)
                {
                    keys.ToggleStabilityAssist = !hud.StabilityAssistEnabled;
                    _sasPressed = true;
                }
                else if (!_maxPressed && t >= 0.2)
                {
                    keys.ThrottleMax = true;
                    _maxPressed = true;
                }
                else if (_maxPressed && !_launched && t >= 0.6)
                {
                    keys.Stage = true;
                    _launched = true;
                    _lastStage = t;
                    _stagePresses++;
                    Enter(Phase.Vertical, t, "liftoff");
                }
                break;
            case Phase.Vertical:
                if (altitude >= KickAltitudeMetres && speed >= 60.0)
                    Enter(Phase.Turn, t, $"pitch programme from {altitude:F0} m, {speed:F0} m/s");
                break;
            case Phase.Turn:
            {
                // The nose follows the pitch programme (a function of altitude) toward the east, by the keys; the throttle is cut at the target apoapsis.
                var programme = PitchProgramme(altitude);
                Steer(hud, programme, ref keys);
                // Plan 2373 D: the error is the nose's elevation (the navball pitch the player reads) against the programme. Steer's own pitch error is the
                // angle in the vessel's pitch plane, which reads 0 when the craft is rolled 90 degrees whatever the elevation, so it is not the report's.
                var turnPitchError = hud.PitchDegrees - programme;
                if (double.IsNaN(_turnPitchErrorMax) || Math.Abs(turnPitchError) > _turnPitchErrorMax)
                {
                    _turnPitchErrorMax = Math.Abs(turnPitchError);
                    _turnPitchErrorMaxAltitude = altitude;
                }
                if (hud.ApoapsisAltitudeMetres is { } apoapsis && apoapsis >= TargetApoapsisMetres)
                {
                    keys.ThrottleCut = true;
                    PressHold(StabilityHoldMode.Prograde);
                    Enter(Phase.Coast, t, $"apoapsis {apoapsis:F0} m: throttle cut, prograde hold");
                }
                break;
            }
            case Phase.Coast:
            {
                // Warp up while there is time to the apoapsis, down again before it; the burn starts at BurnLeadSeconds to go.
                var gravity = _padMu / Math.Pow(_padRadiusMetres + altitude, 2.0);
                var secondsToApoapsis = vertical > 0 ? vertical / gravity : 0.0;
                var target = WarpTarget(secondsToApoapsis, altitude);
                SteerWarp(target, ref keys);
                if (secondsToApoapsis < BurnLeadSeconds && vertical < 400.0)
                {
                    keys.WarpReset = true;
                    keys.ThrottleMax = true;
                    Enter(Phase.Circularise, t, $"burn at {secondsToApoapsis:F1} s to apoapsis, alt {altitude:F0} m");
                }
                break;
            }
            case Phase.Circularise:
                if (hud.PeriapsisAltitudeMetres >= TargetPeriapsisMetres)
                {
                    keys.ThrottleCut = true;
                    _cutUt = _session.UniversalTime;
                    _cutApoapsis = hud.ApoapsisAltitudeMetres;
                    _cutPeriapsis = hud.PeriapsisAltitudeMetres;
                    Enter(Phase.Done, t, $"periapsis {hud.PeriapsisAltitudeMetres:F0} m: throttle cut");
                }
                else if (hud.ApoapsisAltitudeMetres is { } ap && ap > TargetApoapsisMetres * 1.8)
                {
                    Fail($"apoapsis ran away to {ap:F0} m");
                }
                break;
            case Phase.Done:
                // The orbit must hold: coast under rails warp (the warp keys, up to 100x) for a bit more than one orbit, then read the elements again.
                SteerWarp(CoastWarp, ref keys);
                if (_session.UniversalTime - _cutUt >= StabilityCoastSeconds)
                    Complete(hud, t);
                break;
        }

        // Plan 2371 B: after a press, the engines of the stage that was fired must light within 3 s; if none of them burns the ignition was refused,
        // and the stager does not press into the rest of the stack (the rule below would press every 1.5 s, into the payload).
        if (_ignitionWatch is { } watch)
        {
            var row = RowOf(hud, watch.Stage);
            // Judged at the end of the window, not on the first burning frame: an engine the mod refuses (the realism core RD-100, ground start only)
            // reads burning for one frame after the press and then goes out (run 2371i-out-4: row 1/0/1 the frame after, 1/0/0 and T/W 0 at 1.5 s).
            // Plan 2373: a motor that carries its own propellant and has burnt it all within the window (a 1-unit spin motor burns for about a second) burnt out,
            // it was not refused (run 2373d-out-2: the stage-3 spin motors lit, emptied their own tanks and were failed as "refused").
            if (row is not { } watched || watched.EngineCount == 0 || (t - watch.PressT >= IgnitionSeconds && (watched.BurningEngineCount > 0 || OwnPropellantSpent(watch.Stage))))
            {
                // Still burning after the window, or the stage with its engines left the stack.
                var state = row is { } shown ? $"eng={shown.EngineCount}/{shown.ActivatedEngineCount}/{shown.BurningEngineCount}" : "gone";
                _log($"[Periapsis.Godot] ascent ignition watch stage {watch.Stage} cleared t={t:F1}: row {state}");
                _ignitionWatch = null;
            }
            else if (t - watch.PressT >= IgnitionSeconds)
            {
                LogStageFeed(watch.Stage, t, "refused");
                Fail($"engine refused ignition at stage {watch.Stage}: {watched.EngineCount} engine(s), {watched.ActivatedEngineCount} activated, none burning {IgnitionSeconds:F0} s after the press (stage fuel {watched.FuelFraction:F3})");
            }
        }

        // Staging, as a player does it: when the stack's fuel bar of the stage that burns is empty, Space.
        if (_phase is Phase.Vertical or Phase.Turn or Phase.Circularise && t - _lastStage > StageCooldownSeconds && _ignitionWatch is null && StageDue(hud))
        {
            var pressedStage = _session.CurrentStage;
            keys.Stage = true;
            _lastStage = t;
            _stagePresses++;
            _events.Add($"t={t:F1}: stage (was {pressedStage}) at alt {altitude:F0} m");
            var rows = hud.StageStack is { } stack
                ? string.Join("; ", stack.Select(r => $"s{r.Stage} eng={r.EngineCount}/{r.ActivatedEngineCount}/{r.BurningEngineCount} dec={r.DecouplerCount} fuel={r.FuelFraction:F3}"))
                : "-";
            _log($"[Periapsis.Godot] ascent stage press t={t:F1} was={pressedStage} thr={hud.Throttle:F2} tw={hud.ThrustToWeightRatio:F2} rows: {rows}");
            if (RowOf(hud, pressedStage) is { EngineCount: > 0 })
                _ignitionWatch = (pressedStage, t);
            LogStageFeed(pressedStage, t, "press");
            LogStageFeed(pressedStage - 1, t, "press");
        }

        // Plan 2371 C: the spin motors' window, a stage that burns with the T/W under 0.2 (the main engines are far above it): the body-frame rates at its start
        // and end, the peak rate across it. A window still open at the end of the flight is closed by Report().
        var omega = _session.AngularVelocity;
        if (hud.ThrustToWeightRatio < 0.2 && hud.StageStack?.Any(r => r.BurningEngineCount > 0) == true)
        {
            _spin ??= new SpinWindow(t, altitude, omega);
            _spin.Extend(t, altitude, omega);
            // Plan 2373: whether the spin motors' step runs attitude dynamics at all (a frozen rate with no dynamics reads as "no torque").
            if (t - _lastSpinLog >= 0.5)
            {
                _lastSpinLog = t;
                _log(string.Create(CultureInfo.InvariantCulture,
                    $"[Periapsis.Godot] ascent spin t={t:F2} omega=({omega.X:F5},{omega.Y:F5},{omega.Z:F5}) dynamics={_session.AttitudeDynamicsActive} live={_session.PrimaryPhysics is not null} thrusting={_session.IsThrusting} tw={hud.ThrustToWeightRatio:F3} rate={_session.PhysicsRateHz:F0}"));
            }
        }
        else if (_spin is { } closedSpin)
        {
            _spinWindows.Add(closedSpin.ToReport());
            _spin = null;
        }

        if (!keys.Equals(_previousKeys))
            _inputChanges++;
        if (keys.Any)
            _keyFrames++;
        _previousKeys = keys;
        _input.Apply(keys, Harness.FixedStepSeconds);
        _maxWarp = Math.Max(_maxWarp, _input.Warp);
        if (hud.ApoapsisAltitudeMetres is { } a)
            _maxApoapsis = Math.Max(_maxApoapsis, a);

        if (t - _lastLog >= LogEverySeconds || _phaseChanged)
        {
            _lastLog = t;
            _phaseChanged = false;
            var line = $"t={t:F1} ut={_session.UniversalTime - _startUt:F1} {_phase} alt={altitude:F0} vz={vertical:F0} v={speed:F0} pitch={hud.PitchDegrees:F1} roll={hud.RollDegrees:F1} hdg={hud.HeadingDegrees:F1}"
                + $"hold={hud.ActiveHoldMode} sas={hud.StabilityAssistEnabled} view={hud.EffectiveViewMode} dirHold={hud.DirectionalHoldAvailable} "
                + $"ap={(hud.ApoapsisAltitudeMetres is { } x ? x.ToString("F0", CultureInfo.InvariantCulture) : "-")} pe={hud.PeriapsisAltitudeMetres:F0} thr={hud.Throttle:F2} tw={hud.ThrustToWeightRatio:F2} stage={_session.CurrentStage} warp={_input.Warp:F0}";
            _log("[Periapsis.Godot] ascent " + line);
            if (t - _lastFeedLog >= FeedLogEverySeconds && _session.World.Vessels.Count > 0
                && _session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts is { } feedParts)
            {
                _lastFeedLog = t;
                foreach (var s in feedParts.Select(p => p.Stage ?? -1).Where(s => s >= 0).Distinct().OrderByDescending(s => s))
                    LogStageFeed(s, t, "periodic");
            }
            _samples.Add(new Dictionary<string, object?> { ["line"] = line });
        }
    }

    private bool _phaseChanged;
    private double _lastFeedLog = double.NegativeInfinity;
    private double _lastSpinLog = double.NegativeInfinity;
    private const double FeedLogEverySeconds = 20.0;

    /// <summary>
    /// Plan 2373: true when every engine of <paramref name="stage"/> carries a tank of its own and every such tank is empty (a solid or spin motor that
    /// burnt out). False for an engine fed from other parts (a liquid engine under its tank), whose silence after the window is a refusal.
    /// </summary>
    private bool OwnPropellantSpent(int stage)
    {
        if (_session.World.Vessels.Count <= DemoFreePlaySession.PrimaryVesselIndex
            || _session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts is not { } parts
            || _session.PrimaryInventory is not { } inventory)
            return false;
        // The stage's engines as the hosted engine modules report them (a stock engine has none: it falls back to "refused", as before).
        var engines = parts.Where(p => p.Stage == stage).Select(p => p.PartInstanceId)
            .Where(id => Enumerable.Range(0, 24).Any(m => Periapsis.Sim.World.ExternalModules.EngineStateOf(id, m) is not null)).ToList();
        if (engines.Count == 0)
            return false;
        foreach (var id in engines)
        {
            var own = inventory.Tanks.Where(k => k.OwnerPartInstanceId == id && k.MaxAmount > 0 && k.Definition.DensityKgPerUnit > 0).ToList();
            if (own.Count == 0 || own.Any(k => k.Amount > 1e-6 * k.MaxAmount))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Plan 2373: one line per engine of <paramref name="stage"/> on the primary vessel: the engine module's state as the external module reports it
    /// (ignited, flameout, ignitions left, status, propellants) and every tank of the vessel holding one of those propellants (owner, amount/max, flow).
    /// Says whether a stage that refuses ignition has its propellant, and what the engine's own module wrote.
    /// </summary>
    private void LogStageFeed(int stage, double t, string why)
    {
        if (stage < 0 || _session.World.Vessels.Count <= DemoFreePlaySession.PrimaryVesselIndex)
            return;
        var vessel = _session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        if (vessel.AssemblyParts is not { } parts)
            return;
        var inventory = _session.PrimaryInventory;
        foreach (var part in parts.Where(p => p.Stage == stage))
        {
            for (var m = 0; m < 24; m++)
            {
                if (Periapsis.Sim.World.ExternalModules.EngineStateOf(part.PartInstanceId, m) is not { } state)
                    continue;
                var names = new HashSet<string>(state.Propellants.Select(p => p.Name), StringComparer.Ordinal);
                var tanks = inventory is null ? "-" : string.Join("; ", inventory.Tanks.Where(k => names.Contains(k.Definition.Name))
                    .Select(k => string.Create(CultureInfo.InvariantCulture, $"{k.Definition.Name}@{k.OwnerPartInstanceId} {k.Amount:F2}/{k.MaxAmount:F2} st={k.Stage} {k.FlowMode}")));
                var props = string.Join(",", state.Propellants.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Name}:{p.Ratio:F3}")));
                _log($"[Periapsis.Godot] ascent feed {why} t={t:F1} s{stage} {part.PartName}#{part.PartInstanceId} module {m}: ignited={state.Ignited} flameOut={state.FlameOut} "
                    + $"ignitions={state.IgnitionsLeft?.ToString(CultureInfo.InvariantCulture) ?? "-"} status='{state.Status}' props={props} tanks: {(tanks.Length == 0 ? "none" : tanks)}");
            }
        }
    }

    private void Enter(Phase phase, double t, string why)
    {
        _phase = phase;
        _phaseStart = t;
        _phaseChanged = true;
        _events.Add($"t={t:F1}: {phase}: {why}");
    }

    private void Fail(string reason)
    {
        if (_failed)
            return;
        _failed = true;
        _failReason = reason;
        _events.Add("FAILED: " + reason);
        _log("[Periapsis.Godot] ascent FAILED: " + reason);
        Complete(_session.BuildFlightHudSnapshot(), double.NaN);
    }

    private void Complete(FlightHudSnapshot? hud, double t)
    {
        if (_done)
            return;
        _done = true;
        _finalApoapsis = hud?.ApoapsisAltitudeMetres;
        _finalPeriapsis = hud?.PeriapsisAltitudeMetres;
        _coastedSeconds = _cutUt > 0 ? _session.UniversalTime - _cutUt : null;
        _finalUt = _session.UniversalTime - _startUt;
        _saveShot(System.IO.Path.Combine(_outDir, "ascent-orbit.png"));
        _finish();
    }

    /// <summary>Called after the HUD was refreshed for this step: one early screenshot of the climb.</summary>
    public void Sample(double t)
    {
        if (!_shot && _phase == Phase.Turn && t - _phaseStart > 5.0)
        {
            _shot = true;
            _saveShot(System.IO.Path.Combine(_outDir, "ascent-climb.png"));
        }
    }

    // ---- what the player does with the navball -----------------------------------------------------------------------------------

    /// <summary>
    /// Steers the nose toward heading east at <paramref name="pitchDegrees"/> above the horizon with the pitch and yaw keys. The direction is
    /// taken in the navball frame (east, up, north) and the vessel's axes in that frame (the nose and the top, as the ball is drawn), and the error is
    /// the angle of the wanted direction around the nose's own axes. A key is held while the error predicted a short time ahead is outside the dead band,
    /// so the nose is let go before it arrives.
    /// </summary>
    private (double Pitch, double Yaw) Steer(FlightHudSnapshot hud, double pitchDegrees, ref FlightKeyState keys)
    {
        var radians = pitchDegrees * Math.PI / 180.0;
        var wanted = new Vec3(Math.Cos(radians), Math.Sin(radians), 0.0); // east, up, north
        var forward = hud.VesselForwardInFrame;
        var up = hud.VesselUpInFrame;
        var right = Vec3.Cross(up, forward);
        var pitchError = Math.Atan2(Vec3.Dot(wanted, up), Vec3.Dot(wanted, forward)) * 180.0 / Math.PI;
        var yawError = Math.Atan2(Vec3.Dot(wanted, right), Vec3.Dot(wanted, forward)) * 180.0 / Math.PI;
        var pitchRate = double.IsNaN(_prevPitchError) ? 0.0 : (pitchError - _prevPitchError) / Harness.FixedStepSeconds;
        var yawRate = double.IsNaN(_prevYawError) ? 0.0 : (yawError - _prevYawError) / Harness.FixedStepSeconds;
        _prevPitchError = pitchError;
        _prevYawError = yawError;
        var pitchPredicted = pitchError + pitchRate * SteerLeadSeconds;
        var yawPredicted = yawError + yawRate * SteerLeadSeconds;
        if (pitchPredicted > SteerDeadbandDegrees)
            keys.PitchNoseUp = true;
        else if (pitchPredicted < -SteerDeadbandDegrees)
            keys.PitchNoseDown = true;
        // The positive yaw key (D) swings the nose to the right (plan 278; before it swung left, and this script pressed the opposite key to work around it).
        if (yawPredicted > SteerDeadbandDegrees)
            keys.YawPositive = true;
        else if (yawPredicted < -SteerDeadbandDegrees)
            keys.YawNegative = true;
        return (pitchError, yawError);
    }

    /// <summary>The pitch above the horizon the nose is steered to at an altitude: 90 deg at the ground, the horizon at <see cref="HorizonAltitudeMetres"/>.</summary>
    private double PitchProgramme(double altitudeMetres) =>
        90.0 * (1.0 - Math.Sqrt(Math.Clamp(altitudeMetres / HorizonAltitudeMetres, 0.0, 1.0)));

    /// <summary>Presses a stability-assist hold button on the HUD (its signal, so the real handler runs).</summary>
    private void PressHold(StabilityHoldMode mode)
    {
        _hud.Readouts!.HoldButton(mode).EmitSignal(BaseButton.SignalName.Pressed);
    }

    /// <summary>The stack row of one stage, or null when the stage has left the stack.</summary>
    private static StageStackRow? RowOf(FlightHudSnapshot hud, int stage)
    {
        if (hud.StageStack is not { } rows)
            return null;
        foreach (var row in rows)
        {
            if (row.Stage == stage)
                return row;
        }
        return null;
    }

    /// <summary>True when the fuel bar of a stage that has burning engines is empty: the stage that burns will not burn again.</summary>
    private bool StageDue(FlightHudSnapshot hud)
    {
        if (hud.StageStack is not { } rows)
            return false;
        var burning = rows.Where(r => r.BurningEngineCount > 0).ToList();
        if (burning.Count > 0)
            return burning.All(r => r.FuelFraction <= 0.003);
        // Nothing burns: stage while the throttle is up (an engine stage that is next), never into the chute stage.
        return hud.Throttle > 0.5 && hud.ThrustToWeightRatio < 0.05 && _session.CurrentStage > 0;
    }

    /// <summary>The warp rate wanted with this many seconds to the apoapsis: as high as leaves ten times the step to spare; 1x in the atmosphere's physics limit.</summary>
    private double WarpTarget(double secondsToApoapsis, double altitude)
    {
        var limit = secondsToApoapsis / 12.0;
        var best = 1.0;
        foreach (var rate in Periapsis.Sim.Time.TimeWarp.Steps)
        {
            if (rate <= limit && _session.ClampWarpRate(rate) >= rate - 1e-9)
                best = rate;
        }
        return altitude > _atmosphereTopMetres ? best : Math.Min(best, 4.0);
    }

    private int _warpWait;

    /// <summary>One warp-key press at a time toward <paramref name="target"/>.</summary>
    private void SteerWarp(double target, ref FlightKeyState keys)
    {
        if (_warpWait > 0)
        {
            _warpWait--;
            return;
        }
        var current = _input.Warp;
        // Plan 436: the physics rates are walked with the Alt modifier, the on-rails ones with the plain keys.
        keys.WarpPhysics = target <= TimeWarp.PhysicsMaxRate;
        if (target > current + 1e-9)
        {
            keys.WarpFaster = true;
            _warpWait = 10;
        }
        else if (target < current - 1e-9)
        {
            keys.WarpSlower = true;
            _warpWait = 10;
        }
    }

    // ---- report ----------------------------------------------------------------------------------------------------------------

    /// <summary>The report object for the JSON.</summary>
    public object Report()
    {
        var hud = _session.BuildFlightHudSnapshot();
        var held = _finalPeriapsis is { } fp && _cutPeriapsis is { } cp && _finalApoapsis is { } fa && _cutApoapsis is { } ca
            && Math.Abs(fp - cp) < StabilityToleranceMetres && Math.Abs(fa - ca) < StabilityToleranceMetres && _coastedSeconds is >= StabilityCoastSeconds - 1.0;
        var pass = !_failed && _done && _finalPeriapsis is { } pe && pe > _atmosphereTopMetres && held && hud?.Situation == VesselSituation.Orbiting;
        Failed |= !pass;
        var spinWindows = new List<Dictionary<string, object?>>(_spinWindows);
        if (_spin is { } open)
            spinWindows.Add(open.ToReport());
        return new Dictionary<string, object?>
        {
            ["atmosphereTopMetres"] = Math.Round(_atmosphereTopMetres, 1),
            ["horizonAltitudeMetres"] = Math.Round(HorizonAltitudeMetres, 1),
            // Plan 2373 D: a craft that cannot follow the programme reads as this, not as a short apoapsis.
            ["turnPitchErrorMaxDegrees"] = double.IsNaN(_turnPitchErrorMax) ? null : Math.Round(_turnPitchErrorMax, 2),
            ["turnPitchErrorMaxAtMetres"] = double.IsNaN(_turnPitchErrorMaxAltitude) ? null : Math.Round(_turnPitchErrorMaxAltitude, 1),
            ["targetApoapsisMetres"] = Math.Round(TargetApoapsisMetres, 1),
            ["deltaVDeliveredMetresPerSecond"] = Math.Round(_thrustDeltaV, 1),
            ["deltaVRemainingVacuumEnd"] = hud is { } h1 ? Math.Round(h1.CraftTotalDeltaV, 1) : null,
            ["deltaVFlownTotal"] = hud is { } h2 ? Math.Round(_thrustDeltaV + h2.CraftTotalDeltaV, 1) : null,
            ["finalApoapsisMetres"] = _finalApoapsis is { } a ? Math.Round(a, 1) : null,
            ["finalPeriapsisMetres"] = _finalPeriapsis is { } p ? Math.Round(p, 1) : null,
            ["flightSeconds"] = _finalUt is { } u ? Math.Round(u, 1) : null,
            ["inputLogLength"] = _inputChanges,
            ["framesWithAKeyDown"] = _keyFrames,
            ["stagePresses"] = _stagePresses,
            ["maxWarp"] = _maxWarp,
            ["maxApoapsisMetres"] = Math.Round(_maxApoapsis, 1),
            ["atCutoff"] = new Dictionary<string, object?>
            {
                ["apoapsisMetres"] = _cutApoapsis is { } ca2 ? Math.Round(ca2, 1) : null,
                ["periapsisMetres"] = _cutPeriapsis is { } cp2 ? Math.Round(cp2, 1) : null,
            },
            ["coastedSecondsAfterCutoff"] = _coastedSeconds is { } cs ? Math.Round(cs, 1) : null,
            ["orbitHeldWithinMetres"] = StabilityToleranceMetres,
            ["orbitHeld"] = held,
            ["failReason"] = _failReason,
            ["currentStageEnd"] = _session.CurrentStage,
            ["situationEnd"] = hud?.Situation.ToString(),
            ["events"] = _events,
            ["spinWindows"] = spinWindows,
            ["samples"] = _samples,
            ["pass"] = pass,
        };
    }
}
