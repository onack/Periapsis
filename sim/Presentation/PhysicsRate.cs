// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;

namespace Periapsis.Sim.Presentation;

using Math = System.Math; // inside the namespace so it wins over the Periapsis.Sim.Math namespace

/// <summary>Why the physics tick runs at the high rate (plan 1494). Several can hold at once; none holds in empty space with nothing happening.</summary>
[Flags]
public enum PhysicsRateReason
{
    /// <summary>Nothing needs the high rate.</summary>
    None = 0,

    /// <summary>Wheels, legs or hull on the ground, landed, on the pad, splashed, held by a clamp, or about to touch down (<see cref="PhysicsRateInputs.NearSurface"/>).</summary>
    Surface = 1,

    /// <summary>Another craft (a docking target, a piece just decoupled, a person on EVA) within <see cref="PhysicsRateSelector.NearCraftMetres"/>.</summary>
    NearCraft = 2,

    /// <summary>Inside an atmosphere (aerodynamic forces are stiff and change with the speed).</summary>
    Atmosphere = 4,

    /// <summary>RCS thrusters firing.</summary>
    Rcs = 8,

    /// <summary>A stage press or a decoupling, until the governor's hold has run out.</summary>
    Staging = 16,

    /// <summary>The player is steering, translating or braking.</summary>
    Input = 32,

    /// <summary>The throttle changed or an engine is still spooling.</summary>
    EngineSpool = 64,

    /// <summary>A hover engine's controller is holding (a feedback loop on the climb rate).</summary>
    Hover = 128,

    /// <summary>A robotic part is moving: a hinge, piston or rotation servo travelling or settling, or a rotor spinning (plan 1495). Its parts are re-posed every tick, which a 10 Hz tick shows as steps.</summary>
    Robotics = 256,

    /// <summary>A part's deploy clip is advancing: an antenna, panel, radiator, leg, bay or any other animation (plan 1543). At 10 Hz its pose would step.</summary>
    PartAnimation = 512,

    /// <summary>An engine is producing thrust (<see cref="PhysicsRateInputs.ThrustActive"/>). A steady burn changes nothing from one tick to the next, so without this reason the rate would drop to low after the hold and the readouts would step (plan 1696).</summary>
    Thrust = 1024,

    /// <summary>The controlled craft is joined by a rope to another vessel (plan 2247): the rope acts only between two ends in physics, so both stay there while it holds.</summary>
    LinkedVessel = 2048,
}

/// <summary>What the session knows about the primary vessel at the start of a frame (plan 1494). Plain values, so the choice is a pure function.</summary>
/// <param name="SurfaceContact">Wheel, leg or hull contact, landed, on the pad, splashed or held by a clamp.</param>
/// <param name="NearSurface">Descending toward the surface so that the next few seconds reach it (see <see cref="PhysicsRateSelector.NearSurfaceSeconds"/>).</param>
/// <param name="NearestCraftMetres">Distance to the nearest other craft, person or piece; infinity when there is none.</param>
/// <param name="InAtmosphere">The vessel is inside its body's atmosphere.</param>
/// <param name="RcsFiring">RCS is on and a thruster is commanded.</param>
/// <param name="StageEvent">A stage press or a decoupling happened since the last frame.</param>
/// <param name="PlayerInput">Pitch, yaw, roll, translation, wheel steer or brake is commanded.</param>
/// <param name="EngineChanging">The throttle changed since the last frame or an engine's output moved.</param>
/// <param name="HoverActive">A hover controller is holding.</param>
/// <param name="RoboticsMoving">A servo moved or a rotor spins in the last step (plan 1495).</param>
/// <param name="PartAnimating">A deploy clip advanced in the last step (plan 1543).</param>
/// <param name="ThrustActive">An engine produced thrust in the last step (plan 1696): a steady burn holds the high rate for as long as it lasts.</param>
/// <param name="LinkedToVessel">The controlled craft is joined by a rope to another vessel (plan 2247), or two neighbours joined by a rope are in the load range (plan 2252).</param>
public readonly record struct PhysicsRateInputs(
    bool SurfaceContact = false,
    bool NearSurface = false,
    double NearestCraftMetres = double.PositiveInfinity,
    bool InAtmosphere = false,
    bool RcsFiring = false,
    bool StageEvent = false,
    bool PlayerInput = false,
    bool EngineChanging = false,
    bool HoverActive = false,
    bool RoboticsMoving = false,
    bool PartAnimating = false,
    bool ThrustActive = false,
    bool LinkedToVessel = false)
{
    /// <summary>Empty space, nothing happening. (<c>new PhysicsRateInputs()</c> and <c>default</c> are not this: a struct's own default puts a craft at 0 m.)</summary>
    public static PhysicsRateInputs Quiet => new(SurfaceContact: false);
}

/// <summary>The choice of the physics rate (plan 1494), a pure function of <see cref="PhysicsRateInputs"/>.</summary>
public static class PhysicsRateSelector
{
    /// <summary>Another craft closer than this keeps the high rate, metres (owner 2026-11-05: about 200 m: docking, decoupling, EVA near a craft).</summary>
    public const double NearCraftMetres = 200.0;

    /// <summary>How far ahead a descent looks for the surface, seconds: a vessel that reaches the ground within this time is already at the high rate.</summary>
    public const double NearSurfaceSeconds = 5.0;

    /// <summary>The least height above the surface that counts as near it, metres.</summary>
    public const double NearSurfaceMinimumMetres = 100.0;

    /// <summary>The reasons the high rate is wanted now (<see cref="PhysicsRateReason.None"/> when none is).</summary>
    public static PhysicsRateReason Reasons(in PhysicsRateInputs inputs)
    {
        var reasons = PhysicsRateReason.None;
        if (inputs.SurfaceContact || inputs.NearSurface)
            reasons |= PhysicsRateReason.Surface;
        if (inputs.NearestCraftMetres <= NearCraftMetres)
            reasons |= PhysicsRateReason.NearCraft;
        if (inputs.InAtmosphere)
            reasons |= PhysicsRateReason.Atmosphere;
        if (inputs.RcsFiring)
            reasons |= PhysicsRateReason.Rcs;
        if (inputs.StageEvent)
            reasons |= PhysicsRateReason.Staging;
        if (inputs.PlayerInput)
            reasons |= PhysicsRateReason.Input;
        if (inputs.EngineChanging)
            reasons |= PhysicsRateReason.EngineSpool;
        if (inputs.HoverActive)
            reasons |= PhysicsRateReason.Hover;
        if (inputs.RoboticsMoving)
            reasons |= PhysicsRateReason.Robotics;
        if (inputs.PartAnimating)
            reasons |= PhysicsRateReason.PartAnimation;
        if (inputs.ThrustActive)
            reasons |= PhysicsRateReason.Thrust;
        if (inputs.LinkedToVessel)
            reasons |= PhysicsRateReason.LinkedVessel;
        return reasons;
    }

    /// <summary>Whether a descent at <paramref name="radialSpeedMetresPerSecond"/> (negative is toward the ground) from <paramref name="heightMetres"/> is near the surface.</summary>
    public static bool IsNearSurface(double heightMetres, double radialSpeedMetresPerSecond)
    {
        if (double.IsNaN(heightMetres))
            return false;
        var closing = radialSpeedMetresPerSecond < 0.0 && !double.IsNaN(radialSpeedMetresPerSecond) ? -radialSpeedMetresPerSecond : 0.0;
        return heightMetres < NearSurfaceMinimumMetres + NearSurfaceSeconds * closing;
    }
}

/// <summary>One change of the physics rate, for the harness log and the debug line.</summary>
/// <param name="UniversalTime">The sim clock when the change took effect.</param>
/// <param name="Hz">The rate it changed to.</param>
/// <param name="Reasons">Why: the reasons that raised it, or none for a drop after the hold.</param>
public readonly record struct PhysicsRateTransition(double UniversalTime, double Hz, PhysicsRateReason Reasons);

/// <summary>
/// Hysteresis around <see cref="PhysicsRateSelector"/> (plan 1494). The rate goes up the moment a reason appears and comes down only after
/// <see cref="HoldSeconds"/> of real time with none, so a short event (an RCS puff, a stage press) is not followed by a drop and a rise a moment later. The rate is
/// read once per frame, before the frame's ticks: a tick is never cut in the middle. High equal to low is a fixed rate (the governor never changes anything).
/// Pure: no clock of its own, the head feeds it the real time of each frame.
/// </summary>
public sealed class PhysicsRateGovernor
{
    /// <summary>How long no reason may hold before the rate drops, seconds (owner 2026-11-05: about 3 s).</summary>
    public const double HoldSeconds = 3.0;

    private const int MaxLoggedTransitions = 64;

    private readonly List<PhysicsRateTransition> _transitions = new();
    private bool _high = true;
    private double _quietSeconds;

    /// <summary>A governor between <paramref name="lowHz"/> and <paramref name="highHz"/> (low is lowered to high when it is above it). Starts at the high rate.</summary>
    public PhysicsRateGovernor(double highHz, double lowHz)
    {
        HighHz = highHz;
        LowHz = Math.Min(lowHz, highHz);
    }

    /// <summary>The high rate, Hz.</summary>
    public double HighHz { get; }

    /// <summary>The low rate, Hz (never above <see cref="HighHz"/>).</summary>
    public double LowHz { get; }

    /// <summary>True when the two rates are equal: nothing changes.</summary>
    public bool IsFixed => Math.Abs(HighHz - LowHz) < 1e-9;

    /// <summary>The rate now, Hz.</summary>
    public double CurrentHz => _high ? HighHz : LowHz;

    /// <summary>True while the high rate is in force.</summary>
    public bool IsHigh => _high;

    /// <summary>The reasons of the last <see cref="Update"/>.</summary>
    public PhysicsRateReason LastReasons { get; private set; }

    /// <summary>Real seconds with no reason so far (counts toward <see cref="HoldSeconds"/>; 0 while a reason holds).</summary>
    public double QuietSeconds => _quietSeconds;

    /// <summary>How many times the rate changed since the governor was made.</summary>
    public int TransitionCount { get; private set; }

    /// <summary>The last 64 changes, oldest first.</summary>
    public IReadOnlyList<PhysicsRateTransition> Transitions => _transitions;

    /// <summary>
    /// One frame: <paramref name="realDeltaSeconds"/> of real time passed and <paramref name="reasons"/> hold now. Returns the rate for this frame's ticks.
    /// <paramref name="universalTime"/> is only for the log.
    /// </summary>
    public double Update(double realDeltaSeconds, PhysicsRateReason reasons, double universalTime = 0.0)
    {
        LastReasons = reasons;
        if (IsFixed)
        {
            _high = true;
            return HighHz;
        }
        if (reasons != PhysicsRateReason.None)
        {
            _quietSeconds = 0.0;
            if (!_high)
            {
                _high = true;
                Log(universalTime, reasons);
            }
        }
        else if (_high)
        {
            if (realDeltaSeconds > 0.0 && !double.IsNaN(realDeltaSeconds))
                _quietSeconds += realDeltaSeconds;
            if (_quietSeconds >= HoldSeconds)
            {
                _high = false;
                Log(universalTime, PhysicsRateReason.None);
            }
        }
        return CurrentHz;
    }

    /// <summary>Back to the high rate with the hold cleared: stepping stopped (a hold, a pause, a scene change, a load) or the flight changed.</summary>
    public void Reset()
    {
        _high = true;
        _quietSeconds = 0.0;
        LastReasons = PhysicsRateReason.None;
    }

    private void Log(double universalTime, PhysicsRateReason reasons)
    {
        TransitionCount++;
        if (_transitions.Count >= MaxLoggedTransitions)
            _transitions.RemoveAt(0);
        _transitions.Add(new PhysicsRateTransition(universalTime, CurrentHz, reasons));
    }
}
