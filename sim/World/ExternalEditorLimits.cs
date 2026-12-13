// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Sim.World;

/// <summary>
/// Plan 2340: how far a mod has widened the editor's limits, as factors on the editor's own values (1 = unchanged). A mod writes the original editor's
/// limit objects (the build-space bounds, the camera's distance limits, the assembly building's and the hangar's camera height and sideways travel, the
/// building's scale and whether its hall is drawn); the provider seeds those objects with fixed values and reports what the mod made of them as ratios,
/// so the head multiplies its own room frame and hall by them. <see cref="Identity"/> when no mod changed anything.
/// </summary>
/// <param name="CameraMaxDistance">Factor on the camera's farthest distance from its target.</param>
/// <param name="CameraMinDistance">Factor on the camera's nearest distance.</param>
/// <param name="CameraHeight">Factor on the highest the camera's target may go (the larger of the two buildings' cameras).</param>
/// <param name="ConstructionX">Factor on the build space's width (across).</param>
/// <param name="ConstructionY">Factor on the build space's height.</param>
/// <param name="ConstructionZ">Factor on the build space's depth.</param>
/// <param name="BuildingScale">Factor on the building's drawn size.</param>
/// <param name="BuildingHidden">True when the mod turned the building's hall off (its renderers disabled).</param>
public sealed record ExternalEditorLimits(
    double CameraMaxDistance, double CameraMinDistance, double CameraHeight,
    double ConstructionX, double ConstructionY, double ConstructionZ,
    double BuildingScale, bool BuildingHidden)
{
    /// <summary>Nothing changed.</summary>
    public static readonly ExternalEditorLimits Identity = new(1, 1, 1, 1, 1, 1, 1, false);

    private const double Epsilon = 1e-6;

    /// <summary>True when every factor is 1 (within 1e-6) and the building is drawn.</summary>
    public bool IsIdentity =>
        !BuildingHidden && Near1(CameraMaxDistance) && Near1(CameraMinDistance) && Near1(CameraHeight)
        && Near1(ConstructionX) && Near1(ConstructionY) && Near1(ConstructionZ) && Near1(BuildingScale);

    /// <summary>True when the build space is larger than the editor's own on some axis.</summary>
    public bool ConstructionWidened => ConstructionX > 1 + Epsilon || ConstructionY > 1 + Epsilon || ConstructionZ > 1 + Epsilon;

    private static bool Near1(double v) => System.Math.Abs(v - 1.0) < Epsilon;
}
