// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;

namespace Periapsis.Sim.Thermal;

/// <summary>
/// Plan 2359 (slice B): applies a provider's heating mods' change to the flow of a vessel (<see cref="ExternalThermalFlow"/>, what the mods' hooks left in the
/// stock flight integrator) to our flow. The shock (recovery) temperature is replaced and the convective coefficient is scaled; ablation, the skin and
/// interior split, wake and occlusion stay ours. In vacuum (no coefficient) there is nothing to change, and no change means the flow is returned as it is.
/// </summary>
public static class ModHeatFlow
{
    public static ThermalFlow Apply(ThermalFlow flow, ExternalThermalFlow? heated)
    {
        if (heated is null || !(flow.ConvectiveCoefficient > 0))
            return flow;
        return flow with
        {
            RecoveryKelvin = heated.ExternalKelvin,
            ConvectiveCoefficient = flow.ConvectiveCoefficient * heated.CoefficientMultiplier,
        };
    }
}
