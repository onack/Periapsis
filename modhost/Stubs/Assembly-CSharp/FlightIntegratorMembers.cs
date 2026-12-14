// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

/// <summary>
/// Plan 2332 slice E3: the members the fuel mod's ullage step reads (<c>UllageModule.FixedUpdate</c>, census of RealFuels.dll; the two were the
/// <c>MissingFieldException</c>/<c>MissingMethodException</c> that muted it in the realism booster's burn).
/// </summary>
public partial class Vessel
{
    /// <summary>
    /// The vessel's acceleration less gravity in world axes, m/s² (what an accelerometer on it reads: on the pad, about g upwards; under thrust in space,
    /// the thrust's acceleration). The host writes it each step from the change of <c>obt_velocity</c> (<c>NativeModuleProvider</c>) [P: the stock
    /// field's meaning from the published modding API; the finite difference is ours].
    /// </summary>
    public Vector3d perturbation;
}

public partial class TimeWarp
{
    /// <summary>The highest physics-warp rate (the stock physics table is 1, 2, 3, 4) [P]. Above it the ullage step treats the craft as on rails.</summary>
    public static float MaxPhysicsRate => 4f;
}
