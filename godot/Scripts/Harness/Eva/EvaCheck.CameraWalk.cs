// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2304: the person's walk keys are relative to the camera. Script <c>-eva-script camwalk</c> (on the ground, after going outside): W walks for about 4 s and is
/// measured along the camera's own forward on the ground (and the person's facing against it), then the person rests, then D walks for about 4 s and is measured
/// along the camera's right on the screen. The camera heading is set beforehand with <c>PERIAPSIS_EVA_CAM_YAW</c> (degrees, the eva script's camera yaw); the flat
/// camera directions are written to the JSON as body-local vectors, so the heading is on record. Pictures <c>eva-cam-walk-w.png</c> and <c>eva-cam-walk-d.png</c>.
/// </summary>
public sealed partial class EvaCheck
{
    private bool CameraWalk => _site == "camwalk";

    private Vector3 _cwStart, _cwCamForward, _cwCamRight;

    /// <summary>A direction flattened onto the ground plane of the person (their body-local up) and normalised.</summary>
    private Vector3 CwFlat(Vector3 bodyLocal)
    {
        var up = BodyLocalDirection(DrawnUp());
        return (bodyLocal - up * bodyLocal.Dot(up)).Normalized();
    }

    /// <summary>
    /// The camera goes behind the person, along their facing (as the jump's camera does), so the camera's forward is their facing and S walks them back, away from the
    /// craft they came out of. The scripts that walk backwards to turn or to clear the craft need this: their keys are relative to the camera now.
    /// </summary>
    private void PlaceCameraBehindPerson()
    {
        // The simulation's facing, not the drawn figure's (which lags a turn): the walk keys follow the sim's own camera direction.
        var facing = SimFacing();
        var centre = _vessel.Root.GlobalPosition + DrawnUp() * 0.1f;
        _camera.SetFreeView(centre - facing * 3.0f + DrawnUp() * 0.9f, centre, DrawnUp());
    }

    /// <summary>The walk keys of the camera-walk script, read in the frame's key step.</summary>
    private void CameraWalkKeys(ref FlightKeyState keys)
    {
        switch (_stage)
        {
            case "cw_w":
                keys.EvaForward = true;
                break;
            case "cw_d":
                keys.EvaYawRight = true;
                break;
        }
    }

    /// <summary>Reads the camera-walk script after the step.</summary>
    private void CameraWalkSample()
    {
        switch (_stage)
        {
            case "cw_settle" when InStage >= 1.0:
                _cwCamForward = CwFlat(BodyLocalDirection(-_camera.GlobalBasis.Z));
                _cwCamRight = CwFlat(BodyLocalDirection(_camera.GlobalBasis.X));
                _cwStart = PersonLocal();
                Go("cw_w");
                break;
            // A walk turns the person first (about 1.3 s from a facing away from the camera's forward), then walks at 2 m/s: 6 s is long enough to see the walk.
            case "cw_w" when InStage >= 6.0:
                CameraWalkMeasure("cameraWalkW", "eva-cam-walk-w.png", "forward");
                Go("cw_rest");
                break;
            case "cw_rest" when InStage >= 1.5:
                _cwStart = PersonLocal();
                Go("cw_d");
                break;
            case "cw_d" when InStage >= 6.0:
                CameraWalkMeasure("cameraWalkD", "eva-cam-walk-d.png", "right");
                Go("end");
                break;
        }
    }

    /// <summary>
    /// The D key on the ground since the stage began (<see cref="_kStartLocal"/>): the walk must go to the right of the camera's view, most of it along the camera's right.
    /// </summary>
    private void CameraRightResult(string where)
    {
        var moved = PersonLocal() - _kStartLocal;
        var up = BodyLocalDirection(DrawnUp());
        var flat = moved - up * moved.Dot(up);
        var along = flat.Dot(CwFlat(BodyLocalDirection(_camera.GlobalBasis.X)));
        Step("walkRightOnScreen-" + where, new Dictionary<string, object?>
        {
            ["metres"] = Math.Round(flat.Length(), 3),
            ["alongCameraRight"] = Math.Round(along, 3),
            ["clip"] = FigureClip(),
        }, flat.Length() > 2.0 && along > 0.9 * flat.Length());
    }

    /// <summary>
    /// One walk, measured against the camera: how far it went, how much of it went along the camera's forward (W) or right (D), and whether the person's facing ended
    /// along that same direction. Passes when the walk is at least 4 m, 95 % of it is along the axis and the facing is within about 11 degrees of it.
    /// </summary>
    private void CameraWalkMeasure(string name, string picture, string axis)
    {
        var moved = PersonLocal() - _cwStart;
        var up = BodyLocalDirection(DrawnUp());
        var flat = moved - up * moved.Dot(up);
        var metres = flat.Length();
        var target = axis == "forward" ? _cwCamForward : _cwCamRight;
        var along = flat.Dot(target);
        var facing = CwFlat(BodyLocalDirection(DrawnFacing()));
        var facingCos = facing.Dot(target);
        _saveShot(System.IO.Path.Combine(_outDir, picture));
        Step(name, new Dictionary<string, object?>
        {
            ["metres"] = Math.Round(metres, 3),
            ["alongCameraAxis"] = Math.Round(along, 3),
            ["facingCosToCameraAxis"] = Math.Round(facingCos, 4),
            ["cameraForwardBodyLocal"] = _cwCamForward.ToString(),
            ["cameraRightBodyLocal"] = _cwCamRight.ToString(),
            ["clip"] = FigureClip(),
        }, metres >= 4.0 && along >= 0.95 * metres && facingCos >= 0.98);
    }
}
