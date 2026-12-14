// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Sim.World;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2359 (slice A): the sim's thermal flow reaches the heating mods' flight integrator, and what the mods' hooks changed comes back. The stock
/// integrator's constants (air and shock temperatures, convective coefficient, density, speed, Mach, pressures) are written before each step; the base
/// thermal step records the constants after the hooks ran; <see cref="ThermalFlowOf"/> reads that record as a change to the sim's flow.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>Plan 2359: the flow the sim sent each vessel this step (the vessels with a <see cref="ExternalVesselState.ThermalFlowIn"/>).</summary>
    private readonly Dictionary<string, ExternalThermalFlowIn> _thermalFlowSent = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 2359 (slice A): writes the sim's flow into a flight integrator's constants. The coefficient goes in kW m^-2 K^-1 (the stock unit [H]); only the
    /// ratio the hooks leave crosses back, so the unit does not change the result. The main body is the step's own (<c>FixedUpdate</c> sets it).
    /// </summary>
    public static void WriteThermalFlow(FlightIntegrator integrator, ExternalThermalFlowIn flow)
    {
        integrator.atmosphericTemperature = flow.AmbientKelvin;
        integrator.externalTemperature = flow.RecoveryKelvin;
        integrator.convectiveCoefficient = flow.CoefficientWm2K / 1000.0;
        integrator.density = flow.Density;
        integrator.spd = flow.Speed;
        integrator.mach = flow.Mach;
        integrator.staticPressurekPa = flow.StaticPressureKpa;
        integrator.dynamicPressurekPa = flow.DynamicPressureKpa;
    }

    /// <summary>
    /// Plan 2359 (slice A): the change the heating mods made to the flow <paramref name="sent"/> in one step, read from an integrator whose thermal step ran
    /// (<see cref="FlightIntegrator.PeriapsisThermoRan"/>). Null when it did not run, or when the external temperature and the coefficient's factor are
    /// both unchanged (the same numbers as no mod: the no-mods path stays bit for bit as it is).
    /// </summary>
    public static ExternalThermalFlow? ThermalFlowOf(FlightIntegrator integrator, ExternalThermalFlowIn sent)
    {
        if (!integrator.PeriapsisThermoRan)
            return null;
        var external = integrator.PeriapsisExternalAfter;
        var ratio = integrator.PeriapsisCoefficientBefore > 0 ? integrator.PeriapsisCoefficientAfter / integrator.PeriapsisCoefficientBefore : 1.0;
        if (Math.Abs(external - sent.RecoveryKelvin) < 1e-9 && Math.Abs(ratio - 1.0) < 1e-12)
            return null;
        return new ExternalThermalFlow(external, ratio);
    }

    /// <summary>
    /// Plan 2359 (slice E2): the stand-in part's temperatures from the sim: the interior (<c>temperature</c>) and the skin, which is the part's own skin node
    /// where the sim has one (<see cref="ExternalVesselState.PartSkinTemperatures"/>) and the interior otherwise, as before.
    /// </summary>
    public static void SetPartTemperatures(Part part, ExternalVesselState v, string partId, double interior)
    {
        part.temperature = interior;
        part.skinTemperature = v.PartSkinTemperatures is { } skins && skins.TryGetValue(partId, out var skin) ? skin : interior;
    }

    /// <inheritdoc />
    public ExternalThermalFlow? ThermalFlowOverride(string vesselKey)
    {
        if (!_thermalFlowSent.TryGetValue(vesselKey, out var sent) || _world?.ExistingVessel(vesselKey) is not { } vessel)
            return null;
        foreach (var integrator in vessel.gameObject.GetComponents<FlightIntegrator>())
            if (integrator.PeriapsisThermoRan)
                return ThermalFlowOf(integrator, sent);
        return null;
    }
}
