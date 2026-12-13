// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Godot;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2340: the editor's limits as the loaded mods widen them (<see cref="IExternalModuleProvider.EditorLimits"/>, the hangar extender's factors). The
/// room's own camera frame and hall stay the base; the factors multiply the camera's distance limits and top height and the hall the camera and the craft in
/// hand are held in. A widened build space no longer holds the camera to the shell's walls, and a building the mod hides is not drawn. Without a provider, or
/// when no mod changes anything, the room's own limits apply unchanged.
/// </summary>
public sealed partial class VesselEditor
{
    private Periapsis.Data.Scene.EditorCameraFrame? _roomFrame;
    private ExternalEditorLimits _modLimits = ExternalEditorLimits.Identity;

    /// <summary>The limits in force now (the harness reads them).</summary>
    public ExternalEditorLimits EditorLimits => _modLimits;

    /// <summary>Reads the provider's limits (a cheap property) and applies them when they changed.</summary>
    private void PollEditorLimits()
    {
        var now = ExternalModules.Provider?.EditorLimits ?? ExternalEditorLimits.Identity;
        if (now.Equals(_modLimits))
            return;
        _modLimits = now;
        ApplyEditorLimits();
    }

    /// <summary>Applies <see cref="_modLimits"/> over the room's own frame and hall (also when the room is first ready).</summary>
    private void ApplyEditorLimits()
    {
        if (_scene is null || _interior is null)
            return;
        var l = _modLimits;
        _scene.HallScale = new Vector3((float)l.ConstructionX, (float)l.ConstructionY, (float)l.ConstructionZ);
        if (_roomFrame is { } frame)
            _scene.Camera.ScaleLimits(frame, l.CameraMinDistance, l.CameraMaxDistance, l.CameraHeight);
        // Plan 556: the camera stays inside the walls (the shell's box above the floor and a sphere cast against its triangles); plan 2340: a widened build
        // space reaches past the walls, so the camera is held only to the widened hall.
        if (l.ConstructionWidened)
        {
            _scene.Camera.Hall = _scene.HallBounds();
            _scene.Camera.UseWalls = false;
        }
        else
        {
            _scene.Camera.Hall = CameraHall(_scene.HallBounds(), _interior.ShellBounds, _scene.GroundHeight);
            _scene.Camera.UseWalls = _interior.WallTriangles > 0;
        }
        _interior.HallVisible = !l.BuildingHidden;
        _interior.BuildingScale = l.BuildingScale;
    }
}

