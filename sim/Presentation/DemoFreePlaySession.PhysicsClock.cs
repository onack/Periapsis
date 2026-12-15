// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Time;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 1485: the fixed physics tick in the session. A head hands <see cref="StepFrame"/> the real time of each rendered frame and the session runs the whole simulation in steps of
/// <see cref="PhysicsTickSeconds"/>, never in steps of the frame time (the head cannot forget the accumulator: it lives here). Rails warp (10x and above) is not physics and keeps one step per frame.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    private PhysicsClock _physicsClock = new(PhysicsTick.DefaultSeconds);
    private PhysicsRateGovernor _rateGovernor = new(PhysicsTick.DefaultHz, PhysicsTick.DefaultHz);
    private bool _clockInPhysics;
    private double? _renderBlendAlpha;
    private bool _stepInsideFrame;
    private readonly PoseBlend _poseBlend = new();

    /// <summary>
    /// Plan 1578: the real seconds the head has played on rails warp through <see cref="StepFrame"/> (one step per frame, each 100s to 1000s of game seconds long), and whether the last
    /// frame was one. Upkeep that works from game time alone (the unfocused craft's charge catch-up, the network solve) would run in every such frame; it gates on this clock instead
    /// (<see cref="RailsUpkeepDue"/>), so it runs <see cref="RailsUpkeepRealSeconds"/> apart in real time. A step taken by hand (a test, <see cref="Step"/>) never advances it and is never gated.
    /// </summary>
    private double _railsRealClock;
    private bool _railsFrameDriven;
    private bool _inRailsStepFrame;
    private double _lastEcCatchUpRealClock;
    private double _lastCommNetRealClock;

    /// <summary>The real time between two runs of per-game-time upkeep while a head plays rails warp (plan 1578): 10 Hz, imperceptible for a charge or a link state.</summary>
    public const double RailsUpkeepRealSeconds = 0.1;

    /// <summary>
    /// True when upkeep last run at <paramref name="lastRealClock"/> (a value of <see cref="_railsRealClock"/>) is due again: always, unless a head is playing rails warp and less than
    /// <see cref="RailsUpkeepRealSeconds"/> of its real time has passed since.
    /// </summary>
    private bool RailsUpkeepDue(double lastRealClock) => !_railsFrameDriven || _railsRealClock - lastRealClock >= RailsUpkeepRealSeconds;

    /// <summary>
    /// Plan 1485: keep the state before the last tick so <see cref="CaptureFrame"/> can draw between two ticks (<see cref="RenderBlendAlpha"/>). Off by default: a harness frame
    /// is one tick and a test steps by hand, so neither pays for it. The player's flight turns it on.
    /// </summary>
    public bool InterpolateRender { get; set; }

    /// <summary>Forgets the earlier pose: the next frame draws the current state whole (a teleport the head or a mode knows of).</summary>
    public void InvalidatePoseBlend()
    {
        _poseBlend.Invalidate();
        _hudBefore = null;
    }

    /// <summary>
    /// Plan 1696: the HUD snapshot of the state before the last tick, and the universal time it was taken at. Taken in <see cref="StepFrame"/> with the pose
    /// (<see cref="InterpolateRender"/> only), so the HUD's continuous readouts can be drawn between the same two ticks as the picture.
    /// </summary>
    private FlightHudSnapshot? _hudBefore;
    private double _hudBeforeUt;

    /// <summary>
    /// Plan 1696: the HUD snapshot drawn at <see cref="RenderBlendAlpha"/> between the last two ticks (<see cref="FlightHudBlend"/>): the altitudes, speeds, apsides and the
    /// burn's remaining Δv and countdown move smoothly at a low physics rate. The plain snapshot when no blend is in force (rails warp, a frame with no tick before it,
    /// a step taken by hand, a reset).
    /// </summary>
    public FlightHudSnapshot? BuildFlightHudSnapshotBlended()
    {
        var current = BuildFlightHudSnapshot();
        if (current is not { } later || _hudBefore is not { } earlier || _renderBlendAlpha is not { } alpha)
            return current;
        return FlightHudBlend.Blend(earlier, later, alpha);
    }

    /// <summary>
    /// Plan 1696: the universal time the HUD draws, between the last two ticks at <see cref="RenderBlendAlpha"/> (the time a readout shows follows the picture); equal to
    /// <see cref="DemoFreePlaySession.UniversalTime"/> when no blend is in force.
    /// </summary>
    public double RenderUniversalTime =>
        _hudBefore is not null && _renderBlendAlpha is { } alpha && World.UniversalTime > _hudBeforeUt
            ? _hudBeforeUt + (World.UniversalTime - _hudBeforeUt) * System.Math.Clamp(alpha, 0.0, 1.0)
            : World.UniversalTime;

    /// <summary>The accumulator of this session (read-only view for the debug line, the warp indicator and tests).</summary>
    public PhysicsClock PhysicsClock => _physicsClock;

    /// <summary>
    /// The length of one physics tick of this session right now, seconds. The two rates are set when the flight starts (<see cref="SetPhysicsRates"/>); between them the
    /// governor switches (plan 1494), only between frames, never inside one.
    /// </summary>
    public double PhysicsTickSeconds => _physicsClock.TickSeconds;

    /// <summary>The physics rate in force now, Hz (the high or the low one; plan 1494).</summary>
    public double PhysicsRateHz => _rateGovernor.CurrentHz;

    /// <summary>Plan 2365: the substeps of the current flight that <see cref="PhysicsStepGuard"/> refused (state put back). Zero when none was impossible.</summary>
    public int RejectedPhysicsSteps => _flight?.RejectedSteps ?? 0;

    /// <summary>The high physics rate of this flight, Hz.</summary>
    public double PhysicsHighHz => _rateGovernor.HighHz;

    /// <summary>The low physics rate of this flight, Hz (equal to the high one: a fixed rate).</summary>
    public double PhysicsLowHz => _rateGovernor.LowHz;

    /// <summary>Why the high rate held at the last frame (<see cref="PhysicsRateReason.None"/> in the low rate, or in the 3 s hold after the last reason).</summary>
    public PhysicsRateReason PhysicsRateReasons => _rateGovernor.LastReasons;

    /// <summary>The last changes of the rate (up to 64, oldest first), for the harness log.</summary>
    public IReadOnlyList<PhysicsRateTransition> PhysicsRateTransitions => _rateGovernor.Transitions;

    /// <summary>How many times the rate changed since the flight started.</summary>
    public int PhysicsRateTransitionCount => _rateGovernor.TransitionCount;

    /// <summary>True while the last frame's ticks were longer than the base tick to hold a physics warp (plan 1486 colours the warp marker yellow from it).</summary>
    public bool PhysicsTicksStretched => _physicsClock.Stretched;

    /// <summary>True while the last frame dropped time, so the game ran slower than the chosen rate (plan 1486: red). Frame time over the cap at 1x counts.</summary>
    public bool PhysicsTimeSlowed => _physicsClock.Slowed;

    /// <summary>The warp the last frame was asked for (plan 1486's tooltip gives <see cref="PhysicsActualRate"/> against it).</summary>
    public double PhysicsTargetRate { get; private set; } = 1.0;

    /// <summary>
    /// The time rate the game actually ran at, smoothed over about a second: sim seconds run per real second (equal to <see cref="PhysicsTargetRate"/> when the whole rate was held,
    /// lower when time was dropped, and a frame time over the cap shows here). On rails warp the target itself. For plan 1486's tooltip.
    /// </summary>
    public double PhysicsActualRate => _smoothedReal > 1e-9 ? _smoothedRan / _smoothedReal : PhysicsTargetRate;

    private double _smoothedRan;
    private double _smoothedReal;

    private void NoteRate(double warp, double real, double ran)
    {
        PhysicsTargetRate = warp;
        var keep = System.Math.Exp(-real);
        _smoothedRan = _smoothedRan * keep + ran;
        _smoothedReal = _smoothedReal * keep + real;
    }

    /// <summary>Ticks the last <see cref="StepFrame"/> ran (0 for a frame between two ticks).</summary>
    public int PhysicsTicksLastFrame { get; private set; }

    /// <summary>Steps taken through <see cref="StepFrame"/> since the session was built (rails frames count one each).</summary>
    public long PhysicsTicksTotal { get; private set; }

    /// <summary>
    /// How far between the last two ticks the picture is, for <see cref="CaptureFrame"/> (<c>blendAlpha</c>): null on rails warp or when nothing was stepped by the clock, where the
    /// current state is drawn as it is.
    /// </summary>
    public double? RenderBlendAlpha => _renderBlendAlpha;

    /// <summary>Sets one fixed tick rate (sanitised): high and low the same. Called once when the flight is built, before the first step.</summary>
    public void SetPhysicsTick(double hz) => SetPhysicsRates(hz, hz);

    /// <summary>
    /// Sets the two rates (plan 1494; both sanitised, low lowered to high when it is above it) and starts a new clock and governor at the high rate.
    /// Called once when the flight is built, before the first step. Equal rates are a fixed rate.
    /// </summary>
    public void SetPhysicsRates(double highHz, double lowHz)
    {
        var high = PhysicsTick.Sanitise(highHz);
        var low = System.Math.Min(PhysicsTick.Sanitise(lowHz), high);
        _rateGovernor = new PhysicsRateGovernor(high, low);
        _physicsClock = new PhysicsClock(1.0 / high, 1.0 / high);
        _clockInPhysics = false;
        _renderBlendAlpha = null;
        _hudBefore = null;
        ResetRateTracking();
    }

    /// <summary>Empties the accumulator: stepping stopped (a hold, a pause, a scene change, a quickload) or is about to resume. See <see cref="PhysicsClock.Reset"/>.</summary>
    public void ResetPhysicsClock()
    {
        _physicsClock.Reset();
        _rateGovernor.Reset();
        _physicsClock.SetTickSeconds(1.0 / _rateGovernor.CurrentHz);
        ResetRateTracking();
        _clockInPhysics = false;
        _railsFrameDriven = false;
        _renderBlendAlpha = null;
        _poseBlend.Invalidate();
        _hudBefore = null;
        _smoothedRan = 0.0;
        _smoothedReal = 0.0;
    }

    /// <summary>
    /// One rendered frame of a flight: runs the physics ticks the real time <paramref name="realDeltaSeconds"/> owes (0 to <see cref="PhysicsClock.MaxTicksPerFrame"/>), each a <see cref="Step"/> of
    /// <see cref="PhysicsTickSeconds"/> (longer when a physics warp stretches it). On rails warp (above <see cref="TimeWarp.PhysicsMaxRate"/>) there is no accumulator: one step of
    /// <c>real × warp</c>, as before the plan. Returns the number of steps taken.
    /// </summary>
    public int StepFrame(double realDeltaSeconds, double warpRate)
    {
        if (double.IsNaN(realDeltaSeconds) || realDeltaSeconds <= 0.0)
        {
            PhysicsTicksLastFrame = 0;
            return 0;
        }
        if (!TimeWarp.AllowsPhysics(warpRate))
        {
            if (_clockInPhysics)
            {
                _physicsClock.Reset();
                _clockInPhysics = false;
            }
            _renderBlendAlpha = null;
            _hudBefore = null;
            _railsFrameDriven = true;
            _railsRealClock += realDeltaSeconds;
            PhysicsTicksLastFrame = 1;
            PhysicsTicksTotal++;
            NoteRate(warpRate, realDeltaSeconds, realDeltaSeconds * warpRate);
            _inRailsStepFrame = true;
            try
            {
                Step(realDeltaSeconds * warpRate, warpRate);
            }
            finally
            {
                _inRailsStepFrame = false;
            }
            return 1;
        }

        _railsFrameDriven = false;
        if (!_clockInPhysics)
        {
            _physicsClock.Reset();
            _clockInPhysics = true;
        }
        // Plan 1494: the rate is chosen once per frame, before its ticks (never inside a frame, so a tick is never cut). It goes up at once and comes down after the hold.
        var hz = _rateGovernor.IsFixed
            ? _rateGovernor.HighHz
            : _rateGovernor.Update(System.Math.Min(realDeltaSeconds, _physicsClock.CatchUpCapSeconds), PhysicsRateSelector.Reasons(ReadPhysicsRateInputs()), World.UniversalTime);
        _physicsClock.SetTickSeconds(1.0 / hz);
        var frame = _physicsClock.Advance(realDeltaSeconds, warpRate);
        NoteRate(warpRate, realDeltaSeconds, frame.Ticks * frame.TickSeconds);
        _stepInsideFrame = true;
        try
        {
            for (var i = 0; i < frame.Ticks; i++)
            {
                // The state before the last tick of the frame is the earlier end of the blend the picture shows until the next tick.
                if (InterpolateRender && i == frame.Ticks - 1)
                {
                    _poseBlend.Capture(World, EffectiveAttitude, PrimaryVesselIndex);
                    // Plan 1696: the HUD's readouts take the same earlier state, so they move between the same two ticks as the picture.
                    _hudBefore = BuildFlightHudSnapshot();
                    _hudBeforeUt = World.UniversalTime;
                }
                _externalGuiPassDue = i == frame.Ticks - 1; // plan 2169: the mods draw once for the frame, after its last tick
                Step(frame.TickSeconds, warpRate);
            }
        }
        finally
        {
            _stepInsideFrame = false;
            _externalGuiPassDue = true;
        }
        _renderBlendAlpha = InterpolateRender ? frame.Alpha : null;
        PhysicsTicksLastFrame = frame.Ticks;
        PhysicsTicksTotal += frame.Ticks;
        return frame.Ticks;
    }
}
