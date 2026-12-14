// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plan 1641: the per-vessel physics integrator and the pre-step module, as the flight-integrator mod (which replaces both with its own subclasses and lets
/// other mods hook their steps) binds to them. Names and signatures from the census of that mod's references (plan 1620). Our sim integrates aerodynamics
/// and heat itself; plan 1673 drives only the per-part airflow step (<see cref="FixedUpdate"/>, <see cref="UpdateAerodynamics"/>), which the aerodynamics
/// mod hooks for its dynamic pressure; the other steps are no-ops.
/// </summary>
public partial class FlightIntegrator : VesselModule
{
    public static int sunLayerMask;

    public Part partRef;
    public int partCount;
    public List<PartThermalData> partThermalDataList = new List<PartThermalData>();
    public int partThermalDataCount;
    public bool recreateThermalGraph;
    public bool wasMachConvectionEnabled;
    public CelestialBody currentMainBody;
    public Transform integratorTransform;
    public double deltaTime;
    public double fDeltaTime;
    public double fDeltaTimeRecip;
    public double fTimeSinceThermo;
    public double fTimeSinceThermoRecip;
    public double densityThermalLerp;

    public FlightIntegrator()
    {
    }

    protected override void OnStart()
    {
    }

    /// <summary>
    /// Plan 1673: the part of the stock step an aerodynamics mod depends on: each part's airflow, dynamic pressure and drag/body-lift scalars, through the
    /// virtual <see cref="UpdateAerodynamics"/> (the flight-integrator mod's subclass routes it to the hooks other mods register, the aerodynamics mod's among
    /// them). The aerodynamics mod's part modules multiply their section forces by <c>part.dragScalar</c> and <c>bodyLiftScalar</c>; with no step those stayed
    /// 0 and every voxel section's force was 0 (plan 1665) [C: measured]. No force is applied here, no heat is integrated: our sim does both.
    /// </summary>
    protected virtual void FixedUpdate()
    {
        if (vessel == null || vessel.parts == null)
            return;
        currentMainBody = vessel.mainBody;
        mach = vessel.mach;
        fDeltaTime = TimeWarp.fixedDeltaTime > 0f ? TimeWarp.fixedDeltaTime : 0.02;
        fDeltaTimeRecip = 1.0 / fDeltaTime;
        partRef = vessel.parts.Count > 0 ? vessel.parts[0] : null;
        partCount = vessel.parts.Count;
        // Plan 2359 (slice A): the flow constants the host wrote before this step are the "before" of the thermal step's mod hooks.
        PeriapsisCoefficientBefore = convectiveCoefficient;
        PeriapsisThermoRan = false;
        foreach (var part in vessel.parts)
        {
            if (part == null)
                continue;
            part.machNumber = mach;
            UpdateAerodynamics(part);
        }
        // Plan 2359 (slice A): the stock order, aerodynamics then heat, so the heating mod's pre-hook (through the flight-integrator mod's override) edits the
        // constants before the base records them.
        UpdateThermodynamics();
    }

    /// <summary>
    /// Plan 1673: the stock per-part airflow: the air's velocity past the part (its body's velocity plus the frame's), dynamic pressure from the part's air
    /// density, and the drag and body-lift scalars [P: the published flight-integrator mod's override computes them this way; the stock drag-cube forces
    /// are not applied: our sim has them].
    /// </summary>
    protected virtual void UpdateAerodynamics(Part part)
    {
        var rb = part.rb;
        var v = (rb != null ? rb.velocity : Vector3.zero) + Krakensbane.GetFrameVelocityV3f();
        part.dragVector = v;
        part.dragVectorSqrMag = v.sqrMagnitude;
        if (part.dragVectorSqrMag <= 0f || part.ShieldedFromAirstream)
        {
            part.dynamicPressurekPa = 0;
            part.dragVectorMag = 0f;
            part.dragVectorDir = Vector3.zero;
            part.dragVectorDirLocal = Vector3.zero;
            part.dragScalar = 0f;
            part.bodyLiftScalar = 0f;
            return;
        }
        part.dragVectorMag = (float)System.Math.Sqrt(part.dragVectorSqrMag);
        part.dragVectorDir = v / part.dragVectorMag;
        part.dragVectorDirLocal = part.partTransform != null ? -part.partTransform.InverseTransformDirection(part.dragVectorDir) : -part.dragVectorDir;
        part.dynamicPressurekPa = part.atmDensity * 0.0005 * part.dragVectorSqrMag;
        part.dragScalar = (float)(part.dynamicPressurekPa * System.Math.Max(pseudoReDragMult, 1.0));
        part.bodyLiftScalar = (float)part.dynamicPressurekPa * part.bodyLiftMultiplier;
    }

    /// <summary>
    /// Plan 2359 (slice A): the stock thermal step, which integrates nothing (our sim integrates heat). It records what the flow constants are after the
    /// step's mod hooks ran (a heating mod's pre-hook, through the flight-integrator mod's override, edits them first): the external temperature and the
    /// convective coefficient's factor against the value the host wrote (<see cref="PeriapsisCoefficientBefore"/>). The provider reads the record.
    /// </summary>
    protected virtual void UpdateThermodynamics()
    {
        PeriapsisExternalAfter = externalTemperature;
        PeriapsisCoefficientAfter = convectiveCoefficient;
        PeriapsisThermoRan = true;
    }
    protected virtual void UpdateThermalGraph() { }
    protected virtual void UpdateConduction() { }
    protected virtual void UpdateCompoundParts() { }
    protected virtual void UpdateMassStats() { }
    protected virtual void UpdateOcclusion(bool all) { }
    protected virtual void UpdateRadiation(PartThermalData ptd) { }
    protected virtual void SetSkinProperties(PartThermalData ptd) { }
    protected virtual void Integrate(Part part) { }
    protected virtual void IntegratePhysicalObjects(List<physicalObject> pObjs, double atmDensity) { }
    protected virtual void CalculatePressure() { }
    protected virtual void CalculateSunBodyFlux() { }
    protected virtual void CalculateConstantsVacuum() { }
    protected virtual void CalculateConstantsAtmosphere() { }
    protected virtual double CalculateAerodynamicArea(Part part) => 0.0;
    protected virtual double CalculateAreaExposed(Part part) => 0.0;
    protected virtual double CalculateAreaRadiative(Part part) => 0.0;
    protected virtual double CalculateDragValue(Part part) => 0.0;
    protected virtual double CalculateAnalyticTemperature() => 0.0;
    protected virtual double CalculateBackgroundRadiationTemperature(double ambientTemp) => ambientTemp;
    protected virtual double CalculateConvectiveCoefficient() => 0.0;
    protected virtual double CalculateConvectiveCoefficientMach() => 0.0;
    protected virtual double CalculateConvectiveCoefficientNewtonian() => 0.0;
    protected virtual double CalculateDensityThermalLerp() => 0.0;
    protected virtual double CalculateShockTemperature() => 0.0;
    protected virtual double GetSunArea(PartThermalData ptd) => 0.0;
    protected virtual double GetBodyArea(PartThermalData ptd) => 0.0;
    protected virtual float GetPhysicslessChildMass(Part part) => 0f;
}

/// <summary>Plan 1641: the step run before the physics of a vessel (gravity, rails, velocity correction); no-ops here, see <see cref="FlightIntegrator"/>.</summary>
public partial class VesselPrecalculate : MonoBehaviour
{
    public VesselPrecalculate()
    {
    }

    protected virtual void MainPhysics(bool doKillChecks) { }
    protected virtual void CalculatePhysicsStats() { }
    protected virtual void CalculateGravity() { }
    protected virtual void ApplyVelocityCorrection() { }
    protected virtual void RunFirst() { }

    /// <summary>Plan 2332 slice E3: the landed vessel's pose fix and the easing of a vessel set down; no-ops (the census of the flight-integrator mod).</summary>
    protected virtual void SetLandedPosRot() { }
    protected virtual void StartEasing() { }
    protected virtual void StopEasing() { }
    public virtual void GoOnRails() { }
    public virtual void GoOffRails() { }
}

public static partial class GameEvents
{
    /// <summary>Plan 1641: a vessel's pre-step module is being assigned (the flight-integrator mod puts its own in).</summary>
    public static EventData<Vessel> onVesselPrecalcAssign = new EventData<Vessel>("onVesselPrecalcAssign");
}

/// <summary>Plan 1641: the list of vessel module types and whether each runs (a mod swaps the integrator by turning the stock one off).</summary>
public class VesselModuleManager
{
    public class VesselModuleWrapper
    {
        public Type type;
        public bool active = true;
        public int order;

        public VesselModuleWrapper(Type type)
        {
            this.type = type;
        }
    }

    private static readonly List<VesselModuleWrapper> Wrappers = new List<VesselModuleWrapper>
    {
        new VesselModuleWrapper(typeof(FlightIntegrator)),
    };

    public static List<VesselModuleWrapper> GetModules(bool activeOnly, bool includeEmpty)
    {
        var list = new List<VesselModuleWrapper>();
        foreach (var w in Wrappers)
            if (!activeOnly || w.active)
                list.Add(w);
        return list;
    }

    public static VesselModuleWrapper GetWrapper(Type t)
    {
        foreach (var w in Wrappers)
            if (w.type == t)
                return w;
        var added = new VesselModuleWrapper(t);
        Wrappers.Add(added);
        return added;
    }

    public static void SetWrapperActive(Type t, bool active) => GetWrapper(t).active = active;

    /// <summary>Plan 1865 (SerializationFix's cleanup): removes the wrappers of one module type; true when one was removed.</summary>
    public static bool RemoveModuleOfType(Type t) => Wrappers.RemoveAll(w => w.type == t) > 0;
}
