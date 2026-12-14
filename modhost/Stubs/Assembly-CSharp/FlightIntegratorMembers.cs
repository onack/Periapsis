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

/// <summary>
/// Plan 2332 slice E3: the members the engine solver binds that kept it from compiling whole (census of SolverEngines.dll). Without
/// <see cref="Part.AddSkinThermalFlux"/> its exhaust-damage step (<c>DeferredEngineExhaustDamage.FixedUpdate</c>) threw and was muted every frame of the
/// realism booster's burn.
/// </summary>
public partial class Part
{
    /// <summary>Heat into the part's skin, kW. Our sim has one heat pool per part, so it joins the part's flux (<see cref="AddThermalFlux"/>) [P].</summary>
    public void AddSkinThermalFlux(double kilowatts) => ThermalFluxKw += kilowatts;
}

public partial class ModuleResourceIntake
{
    /// <summary>Whether the intake shuts below water [P: the field's role; nothing here submerges an intake].</summary>
    [KSPField]
    public bool disableUnderwater = true;

    /// <summary>The stock intake step, which the solver's inlet calls from its own; a no-op (our sim's intake fills the tanks) [H].</summary>
    public virtual void FixedUpdate()
    {
    }
}

public static partial class VectorExtensions
{
    /// <summary>Whether the vector is shorter than <paramref name="length"/> [H: the name's meaning].</summary>
    public static bool IsSmallerThan(this UnityEngine.Vector3 v, float length) => v.sqrMagnitude < length * length;
}

public partial class TimeWarp
{
    /// <summary>The highest physics-warp rate (the stock physics table is 1, 2, 3, 4) [P]. Above it the ullage step treats the craft as on rails.</summary>
    public static float MaxPhysicsRate => 4f;
}

/// <summary>
/// Plan 2332 slice E3: the flight integrator's per-step air state and thermal steps that the heating mod (RealHeat.dll) and the flight-integrator mod
/// (ModularFlightIntegrator.dll) read and override (census of both DLLs). Plan 2359 (slice A): the host writes the flow constants from our thermal flow
/// before each step (<c>NativeModuleProvider</c>, <c>ThermalFlowIn</c>), the stock step calls <c>UpdateThermodynamics</c> after the aerodynamics, and the
/// record fields below carry what the constants are after the mods' hooks. Our sim still integrates heat itself.
/// </summary>
public partial class FlightIntegrator
{
    public double backgroundRadiationTemp;
    public double backgroundRadiationTempExposed;
    public double atmosphericTemperature;
    public double externalTemperature;
    public double convectiveCoefficient;
    public double density;
    public double dynamicPressurekPa;
    public double staticPressurekPa;
    public double spd;
    /// <summary>Plan 2359 (host only): <see cref="convectiveCoefficient"/> as the host wrote it before this step's hooks.</summary>
    public double PeriapsisCoefficientBefore;
    /// <summary>Plan 2359 (host only): <see cref="externalTemperature"/> after this step's hooks (set by the base thermal step).</summary>
    public double PeriapsisExternalAfter;
    /// <summary>Plan 2359 (host only): <see cref="convectiveCoefficient"/> after this step's hooks (set by the base thermal step).</summary>
    public double PeriapsisCoefficientAfter;
    /// <summary>Plan 2359 (host only): true once the thermal step ran in this step (the record fields are then this step's).</summary>
    public bool PeriapsisThermoRan;

    protected virtual void SetSkinThermalMass(Part part) { }
    protected virtual void PrecalcConduction(PartThermalData ptd) { }
    protected virtual void PrecalcConvection(PartThermalData ptd) { }
    protected virtual void PrecalcRadiation(PartThermalData ptd) { }
    protected virtual void UnifySkinTemp(PartThermalData ptd) { }
    protected virtual void UpdateConvection(PartThermalData ptd) { }
    protected virtual void ThermalIntegrationPass(bool averageWithPrevious) { }
    protected virtual void ThermoPrecalculate() { }
    protected virtual void SmoothVelocity() { }
    protected virtual double CalculateDragValue_Spherical(Part part) => 0.0;
    protected virtual double CalculateDragValue_Cylindrical(Part part) => 0.0;
    protected virtual double CalculateDragValue_Conic(Part part) => 0.0;
    protected virtual double CalculateDragValue_Cube(Part part) => 0.0;
}

/// <summary>
/// Plan 2332 slice E3: the shock-cone multipliers of the stock occlusion pass, which the heating mod sets at its start (census of RealHeat.dll). Kept,
/// not read: no occlusion pass runs [H: the mod overwrites them; 1 is the neutral multiplier].
/// </summary>
public class OcclusionCone
{
    public static double detachedShockHeatMult = 1.0;
    public static double detachedShockCoeffMult = 1.0;
    public static double detachedBehindShockHeatMult = 1.0;
    public static double detachedBehindShockCoeffMult = 1.0;
    public static double detachedShockMachAngleMult = 1.0;
    public static double detachedShockStartAngle;
    public static double detachedShockEndAngle;
    public static double obliqueShockAngleMult = 1.0;
    public static double obliqueShockPartAngleMult = 1.0;
    public static double obliqueShockMinAngleMult = 1.0;
    public static double obliqueShockConeHeatMult = 1.0;
    public static double obliqueShockConeCoeffMult = 1.0;
    public static double obliqueShockCylHeatMult = 1.0;
    public static double obliqueShockCylCoeffMult = 1.0;
}
