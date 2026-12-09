// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Units;

/// <summary>
/// Boundary conversions between config-facing mass units (tonnes) and sim-facing mass units (kg).
/// Config values stay in the config's unit and are named so (<c>MassTonnes</c>); sim values are
/// kg and named so (<c>MassKg</c>). Conversion happens only through this helper, never by
/// rebuilding a catalogue in place (plan 053).
/// </summary>
public static class MassUnits
{
    /// <summary>Convert tonnes to kg. 1 t = 1000 kg.</summary>
    public static double TonnesToKg(double tonnes) => tonnes * 1000.0;

    /// <summary>Kilograms to tonnes (plan 471: the editor's mass readout is in tonnes, the crew's mass is summed in kg).</summary>
    public static double KgToTonnes(double kg) => kg / 1000.0;

    /// <summary>
    /// Convert an optional config-facing mass in tonnes to kg. Returns null when the input
    /// is null or not positive.
    /// </summary>
    public static double? TonnesToKgOrNull(double? tonnes)
    {
        if (tonnes is not double t || t <= 0)
            return null;
        return TonnesToKg(t);
    }

    /// <summary>
    /// Part dry mass in kg from a config-facing <see cref="PartDefinition"/> (whose
    /// <see cref="PartDefinition.MassTonnes"/> is in tonnes). Returns null when the part has
    /// no mass key or the mass is not positive.
    /// </summary>
    public static double? PartMassKg(PartDefinition? definition)
    {
        if (definition is null)
            return null;
        return TonnesToKgOrNull(definition.MassTonnes);
    }

    /// <summary>
    /// A mass in kg for a readout, three decimals with a point, whatever the machine's culture (plan 2203). A readout that
    /// formats with the current culture writes 115.000 kg as "115,000 kg" on a Norwegian machine, which reads as 115,000 kg.
    /// </summary>
    public static string FormatKg(double kg) => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.000} kg", kg);
}
