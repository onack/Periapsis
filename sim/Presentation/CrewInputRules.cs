// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using Periapsis.Sim.Physics;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// One frame of the crew keys, as booleans already mapped from the head's keys (plan 285; the craft's own counterpart is <see cref="FlightInputFrame"/>).
/// "Pressed" means went down this frame, "Held" means down this frame. The flight-axis keys are the ones a craft uses; with a person controlled they
/// become the person's controls (<see cref="CrewInputRules.EvaInputFor"/>).
/// </summary>
public readonly record struct CrewKeyFrame
{
    public bool GoOutsidePressed { get; init; }
    public bool BoardPressed { get; init; }
    public bool PlantFlagPressed { get; init; }
    public bool TakeControlPressed { get; init; }
    public bool EvaChutePressed { get; init; }
    public bool GrabLadderPressed { get; init; }

    /// <summary>Plan 358: switch the person's jetpack on or off (R, the original's <c>EVA_TogglePack</c>), pressed this frame.</summary>
    public bool ToggleJetpackPressed { get; init; }

    /// <summary>Plan 395: switch the person's headlamp (U, the original's <c>EVA_Lights</c>), pressed this frame.</summary>
    public bool ToggleLampPressed { get; init; }

    // Plan 358: the person's own keys, the original's (Qwerty.cfg EVA_*): W/S walk (or fly) forward and back, A/D turn in free flight and walk across the camera's view on the ground (plan 2304), Q/E strafe (plan 362 swapped the original's pairs), Shift/Ctrl the jetpack up and down, Space jump.
    // With a person controlled these replace the flight-axis keys below, which a craft uses.
    public bool EvaForwardHeld { get; init; }
    public bool EvaBackHeld { get; init; }
    public bool EvaLeftHeld { get; init; }
    public bool EvaRightHeld { get; init; }
    public bool EvaYawLeftHeld { get; init; }
    public bool EvaYawRightHeld { get; init; }
    public bool EvaUpHeld { get; init; }
    public bool EvaDownHeld { get; init; }
    public bool EvaJumpHeld { get; init; }

    public bool PitchNoseDownHeld { get; init; }
    public bool PitchNoseUpHeld { get; init; }
    public bool YawPositiveHeld { get; init; }
    public bool YawNegativeHeld { get; init; }
    public bool ThrottleUpHeld { get; init; }
    public bool ThrottleDownHeld { get; init; }
    public bool TranslateUpPositiveHeld { get; init; }
    public bool TranslateUpNegativeHeld { get; init; }
    public bool TranslateRightPositiveHeld { get; init; }
    public bool TranslateRightNegativeHeld { get; init; }
    public bool RollPositiveHeld { get; init; }
    public bool RollNegativeHeld { get; init; }
}

/// <summary>What <see cref="CrewInputRules.Apply"/> did this frame.</summary>
/// <param name="BlockCraftControls">True while a person outside is controlled: the craft controls must not be applied this frame.</param>
/// <param name="Messages">Texts for the player (a refusal), in the order they arose.</param>
public readonly record struct CrewInputOutcome(bool BlockCraftControls, IReadOnlyList<string> Messages);

/// <summary>
/// The crew keys and the controls of a person outside, shared by both heads (plan 285, moved out of the Unity host): going outside, boarding, planting a flag,
/// grabbing or leaving a ladder, the person's parachute, the jetpack switch, taking control of the focused vessel, and the person's own controls (plan 358: the original's keys, W/S
/// walk, A/D strafe, Q/E turn, Space jump; ladder: forward climbs; free flight: the jetpack translate, pitch, turn and roll axes). The head only maps its keys
/// onto a <see cref="CrewKeyFrame"/> and shows the messages.
/// </summary>
public static class CrewInputRules
{
    /// <summary>
    /// Applies one frame of crew keys to <paramref name="session"/>. With a person controlled the session's EVA input is set (held for two steps: a frame may run
    /// more than one sim step; the next frame replaces it) and <see cref="CrewInputOutcome.BlockCraftControls"/> is true.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="keys">This frame's keys.</param>
    /// <param name="focusVesselIndex">The vessel the camera is focused on (take-control acts on it when it is not the primary), or null when the head has no focus.</param>
    public static CrewInputOutcome Apply(DemoFreePlaySession session, in CrewKeyFrame keys, int? focusVesselIndex)
    {
        var messages = new List<string>();

        if (keys.TakeControlPressed && focusVesselIndex is int focus && focus > DemoFreePlaySession.PrimaryVesselIndex)
        {
            if (session.SwitchControlTo(focus) is { } failed)
                messages.Add("Cannot take control: " + failed);
        }

        if (session.PrimaryKind == VesselKind.Craft)
        {
            if (keys.GoOutsidePressed)
            {
                var first = FirstCrewName(session);
                var failed = first is null ? "nobody aboard" : session.GoEva(first);
                if (failed is not null)
                    messages.Add("Cannot go outside: " + failed);
            }
            // The frame that went outside is already the person's: the craft's controls must not reach them.
            return new CrewInputOutcome(session.PrimaryKind != VesselKind.Craft, messages);
        }

        if (session.PrimaryKind != VesselKind.Eva)
            return new CrewInputOutcome(false, messages);

        if (keys.BoardPressed)
        {
            if (session.Board() is { } failed)
                messages.Add("Cannot board: " + failed);
            return new CrewInputOutcome(true, messages);
        }

        if (keys.ToggleJetpackPressed && session.ToggleEvaJetpack() is { } packFailed)
            messages.Add("Jetpack: " + packFailed);

        if (keys.ToggleLampPressed && session.ToggleEvaLamp() is { } lampFailed)
            messages.Add("Lamp: " + lampFailed);

        if (keys.PlantFlagPressed && session.RequestPlantFlag() is { } plantFailed)
            messages.Add("Cannot plant a flag: " + plantFailed);

        if (keys.GrabLadderPressed)
        {
            var holding = session.EvaHeld;
            if ((holding ? session.ReleaseLadder() : session.GrabLadder()) is { } ladderFailed)
                messages.Add((holding ? "Cannot let go: " : "Cannot grab: ") + ladderFailed);
        }

        if (keys.EvaChutePressed && session.ToggleEvaChute() is { } chuteFailed)
            messages.Add("Chute: " + chuteFailed);

        session.SetEvaInputOverride(EvaInputFor(keys, session.EvaHeld, session.EvaOnGround), 2);
        return new CrewInputOutcome(true, messages);
    }

    /// <summary>
    /// The person's controls from the keys (plan 358, the original's defaults). Holding a ladder: W/S climb, Space jumps off. On the ground (plan 2304): W/S walk away from or toward the camera, A/D walk right or left on the screen (the person turns to the walk), Q/E strafe, Space
    /// jumps, Shift is the jetpack's lift (it lifts only with the jetpack on and thrust beating gravity). In free flight: W/S and Q/E thrust forward and sideways, Shift/Ctrl up and
    /// down, A/D turn about the person's up, I/K pitch, J/L roll (the original has no pitch or roll key; these two pairs are our own [H]). The jetpack being off is the session's rule, not the keys'.
    /// </summary>
    public static EvaInput EvaInputFor(in CrewKeyFrame keys, bool holdingLadder, bool onGround)
    {
        var forward = Axis(keys.EvaForwardHeld, keys.EvaBackHeld);
        var sideways = Axis(keys.EvaRightHeld, keys.EvaLeftHeld);
        var turn = Axis(keys.EvaYawRightHeld, keys.EvaYawLeftHeld);
        var jump = keys.EvaJumpHeld ? 1.0 : 0.0;
        if (holdingLadder)
            return new EvaInput(Forward: forward, Up: jump);
        if (onGround)
        {
            // Plan 2304: W/S and A/D walk relative to the camera (the session turns them toward the walk); Q/E strafe the person's own sideways.
            var across = Axis(keys.EvaYawRightHeld, keys.EvaYawLeftHeld);
            return new EvaInput(Forward: forward, Right: sideways, Up: keys.EvaUpHeld ? 1.0 : 0.0, Jump: jump, AlongCamera: true, Across: across);
        }
        return new EvaInput(
            Forward: forward,
            Right: sideways,
            Up: Axis(keys.EvaUpHeld, keys.EvaDownHeld),
            Pitch: Axis(keys.TranslateUpPositiveHeld, keys.TranslateUpNegativeHeld),
            Turn: turn,
            Roll: Axis(keys.TranslateRightPositiveHeld, keys.TranslateRightNegativeHeld),
            Jump: jump);
    }

    /// <summary>The first person aboard the controlled craft (the go-outside key's choice), or null when nobody is.</summary>
    public static string? FirstCrewName(DemoFreePlaySession session)
    {
        foreach (var names in session.PrimaryCrew.Values)
        {
            if (names.Count > 0)
                return names[0];
        }
        return null;
    }

    /// <summary>The name of the next flag: "Flag N", N one more than the flags already planted in this flight.</summary>
    public static string NextFlagName(DemoFreePlaySession session)
    {
        var planted = 0;
        foreach (var vessel in session.World.Vessels)
        {
            if (vessel.Kind == VesselKind.Flag)
                planted++;
        }
        return "Flag " + (planted + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static double Axis(bool positive, bool negative) => (positive ? 1.0 : 0.0) - (negative ? 1.0 : 0.0);
}

/// <summary>What the camera does after control moved to another vessel.</summary>
public enum CameraRetarget
{
    /// <summary>Control did not move.</summary>
    None = 0,

    /// <summary>Focus the new vessel, keeping the orbit distance.</summary>
    Refocus = 1,

    /// <summary>Focus the new vessel at <see cref="CameraSwitchRules.EvaCameraMetres"/> (a person outside).</summary>
    FocusPerson = 2,

    /// <summary>Focus the new vessel at <see cref="CameraSwitchRules.CraftCameraMetres"/> (control came back to a craft from a person).</summary>
    FocusCraft = 3,
}

/// <summary>
/// When control has moved to another vessel the camera follows (plan 285, moved out of the Unity host): onto the new primary, closer for a person outside and back
/// out when control returns to a craft. A head calls <see cref="Observe"/> once per frame and after a switch it makes itself.
/// </summary>
public sealed class CameraSwitchRules
{
    /// <summary>Camera distance for a person outside, m. [H]</summary>
    public const double EvaCameraMetres = 6.0;

    /// <summary>Camera distance when control returns to a craft from a person outside, m. [H]</summary>
    public const double CraftCameraMetres = 25.0;

    private string? _lastKey;

    /// <summary>Forgets the controlled vessel (a new flight began), so the next call only takes note and the camera is left alone.</summary>
    public void Reset() => _lastKey = null;

    /// <summary>Compares the controlled vessel with the last call's. The first call never retargets.</summary>
    public CameraRetarget Observe(DemoFreePlaySession session)
    {
        if (session.World.Vessels.Count == 0)
            return CameraRetarget.None;
        var primary = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        var parts = primary.AssemblyParts;
        // The switch count is in the key: two copies of one craft share part ids and a name (plan 122).
        var key = primary.Kind + "|" + (parts is { Count: > 0 } ? parts[0].PartInstanceId : primary.Vessel.Name)
            + "|" + session.ControlSwitchCount.ToString(CultureInfo.InvariantCulture);
        if (key == _lastKey)
            return CameraRetarget.None;
        var first = _lastKey is null;
        var wasEva = _lastKey is not null && _lastKey.StartsWith("Eva|", System.StringComparison.Ordinal);
        _lastKey = key;
        if (first)
            return CameraRetarget.None;
        if (primary.Kind == VesselKind.Eva)
            return CameraRetarget.FocusPerson;
        return wasEva ? CameraRetarget.FocusCraft : CameraRetarget.Refocus;
    }
}
