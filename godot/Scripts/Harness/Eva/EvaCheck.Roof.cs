// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>roof</c> script of the <c>eva</c> scenario (plan 1492; <c>-site pad -eva-script roof -craft "Ships/SPH/Crater Crawler.craft"</c>): the person goes out of the hatch (the install's airlock, which puts
/// them on the vehicle's own truss), must stand there (on the ground, not crashed, not sliding off), walks along it with W, boards again from the roof, goes out again and walks until they step off onto the
/// ground. <c>PERIAPSIS_EVA_ROOF_ROLL=1</c> sets the craft rolling slowly (1.5 m/s) before the first exit: the person must be carried with it (their place against the craft drifts under 0.3 m over 1.5 s).
/// </summary>
public sealed partial class EvaCheck
{
    private static readonly bool RoofRoll = System.Environment.GetEnvironmentVariable("PERIAPSIS_EVA_ROOF_ROLL") == "1";

    private Vec3 _roofStart;
    private Vec3 _roofRelative; // the person against the craft, body-fixed, at the start of the carry stage
    private int _roofOffGroundFrames;
    private double _roofTopHeight = double.NaN;
    // Plan 2304: the walk's line and the person's place on the planet's body frame (the frame of the axis), for the sideways and fall measures.
    private Godot.Vector3 _roofStartLocal, _roofStandLocal, _roofAxis;
    private double _roofTurnMetres;

    private bool Roof => _site == "roof";

    /// <summary>Radial height of the person over the craft's own body-fixed point (its centre of mass): the roof's height while they stand on it.</summary>
    private double HeightOverCraft()
    {
        var craft = CraftIndex();
        if (craft < 0 || !_session.TryPrimaryPhys(out var person, out var body))
            return double.NaN;
        var theta = body.RotationAngleAt(person.UniversalTime);
        var craftBf = _session.World.Vessels[craft].LandedBodyFixed
                      ?? Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(_session.World.Vessels[craft].Vessel.RelativeState(body.Mu).Position, theta);
        return person.Position.Magnitude - craftBf.Magnitude;
    }

    private Vec3 PersonAgainstCraft()
    {
        var craft = CraftIndex();
        if (craft < 0 || !_session.TryPrimaryPhys(out var person, out var body))
            return Vec3.Zero;
        var theta = body.RotationAngleAt(person.UniversalTime);
        var craftBf = _session.World.Vessels[craft].LandedBodyFixed
                      ?? Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(_session.World.Vessels[craft].Vessel.RelativeState(body.Mu).Position, theta);
        return Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(person.Position, theta) - craftBf;
    }

    /// <summary>Keys of the roof stages.</summary>
    private void RoofKeys(ref FlightKeyState keys)
    {
        switch (_stage)
        {
            // Plan 2304: the walk keys are relative to the camera. The turn walks back (S) from the camera behind the hatch, which turns them round; the walk then goes
            // forward (W) with the camera put behind their new facing (PlaceCameraBehindPerson at the end of the turn), so W is along the truss.
            case "roofTurn":
                keys.EvaBack = true;
                break;
            case "roofWalk" or "roofDown":
                keys.EvaForward = true;
                break;
            case "roofBoard" when InStage < 0.01:
                keys.Board = true;
                break;
            case "roofOut2" when InStage < 0.01:
                keys.GoOutside = true;
                break;
        }
    }

    /// <summary>Sets the craft rolling before the first exit (<c>PERIAPSIS_EVA_ROOF_ROLL=1</c>), along the ground in the craft's own forward direction.</summary>
    private void RollTheCraft()
    {
        if (!RoofRoll || !_session.TryPrimaryPhys(out var phys, out var body))
            return;
        var up = phys.Position.Normalized;
        var along = Vec3.Cross(up, Vec3.UnitZ).Normalized;
        _session.SetPrimaryPhysicsOnGround(phys with { Velocity = Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod) + along * 1.5 });
    }

    private string _roofAfterTurn = "roofWalk";

    private void BeginRoofTurn()
    {
        _facingAtStart = DrawnFacing();
        _facingAtStartLocal = BodyLocalDirection(_facingAtStart);
        PlaceCameraBehindPerson(); // plan 2304: S (walk back) is camera-relative
        Go("roofTurn");
    }

    private bool RoofSample()
    {
        switch (_stage)
        {
            case "roofLand":
                if (_session.PrimaryKind == VesselKind.Eva && _session.EvaOnGround && InStage >= 1.0)
                {
                    _roofTopHeight = HeightOverCraft();
                    var craft = CraftIndex();
                    Step("roofStand", new Dictionary<string, object?>
                    {
                        ["seconds"] = Math.Round(InStage, 2),
                        ["heightOverCraftCentreMetres"] = Math.Round(_roofTopHeight, 3),
                        ["onGround"] = _session.EvaOnGround,
                        ["crashed"] = _session.IsCrashed,
                        ["limp"] = _session.EvaLimp,
                        ["craftRolling"] = craft >= 0 && _session.IsRolling(craft),
                    }, !_session.IsCrashed && !_session.EvaLimp);
                    _saveShot(System.IO.Path.Combine(_outDir, "eva-roof-stand.png"));
                    _roofStart = PersonAgainstCraft();
                    _roofRelative = _roofStart;
                    _roofStandLocal = PersonLocal();
                    _roofAfterTurn = "roofWalk";
                    if (RoofRoll)
                        Go("roofCarry");
                    else
                        BeginRoofTurn();
                }
                else if (InStage > 12.0)
                {
                    Step("roofStand", new Dictionary<string, object?> { ["error"] = "never stood (on the craft or the ground)", ["onGround"] = _session.EvaOnGround, ["crashed"] = _session.IsCrashed }, false);
                    Go("end");
                }
                return true;
            case "roofCarry":
                if (InStage >= 1.5)
                {
                    var drift = (PersonAgainstCraft() - _roofRelative).Magnitude;
                    Step("roofCarried", new Dictionary<string, object?>
                    {
                        ["driftAgainstCraftMetres"] = Math.Round(drift, 3),
                        ["onGround"] = _session.EvaOnGround,
                        ["heightOverCraftCentreMetres"] = Math.Round(HeightOverCraft(), 3),
                    }, drift < 0.3 && _session.EvaOnGround);
                    BeginRoofTurn();
                }
                return true;
            case "roofTurn":
                // The person comes out of the hatch facing the craft: turned about before they walk away along it (as the ground script does).
                // Plan 2304: the walk waits until the turn has settled (under about 5 degrees off), so it goes along the truss, not off its side.
                if (BodyLocalDirection(DrawnFacing()).Dot(_facingAtStartLocal) < -0.996 || InStage > 5.0)
                {
                    _roofStart = PersonAgainstCraft();
                    _roofTurnMetres = (PersonLocal() - _roofStandLocal).Length();
                    PlaceCameraBehindPerson(); // plan 2304: the camera behind the new facing, so W walks along the truss
                    _roofAxis = CwFlat(BodyLocalDirection(SimFacing()));
                    _roofStartLocal = PersonLocal();
                    Go(_roofAfterTurn);
                }
                return true;
            case "roofWalk":
                if (!_session.EvaOnGround)
                    _roofOffGroundFrames++;
                if (InStage >= 0.8) // the truss of the Crater Crawler is a few metres long: this stays on it
                {
                    var walkedVec = PersonAgainstCraft() - _roofStart;
                    var moved = walkedVec.Magnitude;
                    var height = HeightOverCraft();
                    // The walk measured in the body-local frame (the axis's frame): how far it went sideways of the line set at the turn's end (the sim's facing then),
                    // horizontally (a fall is not a sideways walk), and how far it dropped.
                    var axis = _roofAxis;
                    var walked = PersonLocal() - _roofStartLocal;
                    var upNow = BodyLocalDirection(DrawnUp());
                    var flatWalked = walked - upNow * walked.Dot(upNow);
                    var lateral = (flatWalked - axis * flatWalked.Dot(axis)).Length();
                    var facingOff = Math.Round(Math.Acos(Math.Clamp(CwFlat(BodyLocalDirection(DrawnFacing())).Dot(axis), -1.0, 1.0)) * 180.0 / Math.PI, 2);
                    Step("roofWalk", new Dictionary<string, object?>
                    {
                        ["metresAlongTheCraft"] = Math.Round(moved, 2),
                        ["lateralMetres"] = Math.Round(lateral, 3),
                        ["facingOffAxisDegrees"] = facingOff,
                        ["turnMetresFromStand"] = Math.Round(_roofTurnMetres, 3),
                        ["horizontalAlongMetres"] = Math.Round(flatWalked.Dot(axis), 3),
                        ["dropMetres"] = Math.Round(-walked.Dot(upNow), 3),
                        ["framesOffGround"] = _roofOffGroundFrames,
                        ["heightOverCraftCentreMetres"] = Math.Round(height, 3),
                        ["heightWhenStanding"] = Math.Round(_roofTopHeight, 3),
                    }, moved >= 1.0 && _roofOffGroundFrames == 0 && !_session.IsCrashed);
                    _saveShot(System.IO.Path.Combine(_outDir, "eva-roof-walk.png"));
                    Go("roofBoard");
                }
                return true;
            case "roofBoard":
                if (InStage >= 0.4)
                {
                    Step("roofBoard", new Dictionary<string, object?>
                    {
                        ["kind"] = _session.PrimaryKind.ToString(),
                        ["persons"] = Persons(),
                        ["whyNot"] = _session.WhyCannotBoard(),
                    }, _session.PrimaryKind == VesselKind.Craft && Persons() == 0);
                    if (_session.PrimaryKind != VesselKind.Craft)
                    {
                        Go("end");
                        return true;
                    }
                    Go("roofOut2");
                }
                return true;
            case "roofOut2":
                if (_session.PrimaryKind == VesselKind.Eva && _session.EvaOnGround && InStage >= 1.5)
                {
                    _roofAfterTurn = "roofDown";
                    BeginRoofTurn();
                }
                else if (InStage > 12.0)
                {
                    Step("roofOutAgain", new Dictionary<string, object?> { ["error"] = "never stood after the second exit" }, false);
                    Go("end");
                }
                return true;
            case "roofDown":
            {
                // Walk on until the person has stepped off the vehicle onto the ground: their height over the craft's centre falls by a metre or more, and they stand there.
                var height = HeightOverCraft();
                if (_session.EvaOnGround && _roofTopHeight - height >= 0.5 && InStage >= 1.0)
                {
                    Step("roofStepOff", new Dictionary<string, object?>
                    {
                        ["seconds"] = Math.Round(InStage, 2),
                        ["droppedMetres"] = Math.Round(_roofTopHeight - height, 2),
                        ["onGround"] = _session.EvaOnGround,
                        ["crashed"] = _session.IsCrashed,
                    }, !_session.IsCrashed && !_session.EvaLimp);
                    _saveShot(System.IO.Path.Combine(_outDir, "eva-roof-ground.png"));
                    Go("end");
                }
                else if (InStage > 25.0)
                {
                    Step("roofStepOff", new Dictionary<string, object?>
                    {
                        ["error"] = "never stepped off the vehicle in 25 s",
                        ["heightOverCraftCentreMetres"] = Math.Round(height, 3),
                        ["heightWhenStanding"] = Math.Round(_roofTopHeight, 3),
                        ["onGround"] = _session.EvaOnGround,
                    }, false);
                    Go("end");
                }
                return true;
            }
        }
        return false;
    }
}
