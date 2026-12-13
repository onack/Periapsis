// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 2332 slice G (ADR-020): the part-side member the realism set's fuel mod (RealFuels) calls when it rebuilds a part's tanks, which the
// census lists as missing (Part.ResetSimulationResources, called by ModuleFuelTanks.RaiseResourceListChanged and FuelTank.RaiseResourceListChanged).
// The rest of the tank path is in the files of the classes it belongs to (PartModule.cs, Resources.cs, FlightState.cs, UniLinq.cs).

public partial class Part
{
    /// <summary>
    /// Plan 2332 (G): KSP rebuilds the part's simulation copy of its resources after a tank changed its list. The sim reads the list a module leaves
    /// (<c>ExternalModules.PartScale</c>), so there is nothing to rebuild here [H].
    /// </summary>
    public void ResetSimulationResources()
    {
    }

    /// <summary>
    /// Plan 2332 (G): the reciprocal of the part's thermal mass, which the tank module's cooling and boil-off read in its physics step (the census's
    /// <c>Part.thermalMassReciprocal</c>). One [H]: the sim has no per-part thermal model yet.
    /// </summary>
    public double thermalMassReciprocal = 1d;

    /// <summary>Plan 2332 (G): the part's heat conductivity, read by the tank module's insulation (census: Part.heatConductivity). One [H].</summary>
    public double heatConductivity = 1d;

    /// <summary>Plan 2332 (G): the analytic insulation factor of the part (census). One [H]: the analytic mode is off.</summary>
    public double analyticInternalInsulationFactor = 1d;

    /// <summary>
    /// Plan 2332 (G): a request for a resource with the flow mode and a flag the tank module's boil-off passes (census: Part.RequestResource(int, double,
    /// ResourceFlowMode, bool)). The flag is not read here: the request is the one <see cref="RequestResource(int, double, ResourceFlowMode)"/> makes [H].
    /// </summary>
    public double RequestResource(int resourceID, double demand, ResourceFlowMode flowMode, bool allVessel) =>
        RequestResource(resourceID, demand, flowMode);
}

public partial class PhysicsGlobals
{
    /// <summary>Plan 2332 (G): the conduction factor the tank module's insulation reads (census: PhysicsGlobals.get_ConductionFactor). One [H].</summary>
    public static double ConductionFactor => 1d;

    /// <summary>Plan 2332 (G): the skin's internal conduction factor (census). One [H].</summary>
    public static double SkinInternalConductionFactor => 1d;

    /// <summary>Plan 2332 (G): the analytic temperature lerp rate (census). One [H]: the analytic mode is off.</summary>
    public static double AnalyticLerpRateInternal => 1d;

    /// <summary>Plan 2332 (G): the thermal convergence factor (census). One [H].</summary>
    public static double ThermalConvergenceFactor => 1d;

    /// <summary>Plan 2332 (G): the skin's analytic lerp rate (census). One [H]: the analytic mode is off.</summary>
    public static double AnalyticLerpRateSkin => 1d;
}

public partial class FlightIntegrator
{
    /// <summary>
    /// Plan 2332 (G): whether the vessel is integrated analytically (KSP's analytic temperature mode), which the tank module's physics step reads before it
    /// adds its tanks. False: the sim integrates heat itself [H].
    /// </summary>
    public bool isAnalytical;

    /// <summary>Plan 2332 (G): the seconds since the flight integrator last ran (the tank module's analytic path reads it). Zero [H].</summary>
    public double timeSinceLastUpdate;
}
