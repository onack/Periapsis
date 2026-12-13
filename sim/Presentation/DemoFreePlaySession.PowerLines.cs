// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// One electric-charge line of a part for its window (plan 394): what the part draws or makes now, EC per second.
/// <see cref="Kind"/> names the source ("Command", "SAS", "Radiator", "Light", "RTG", "Alternator"); <see cref="IsDraw"/> is true for a draw;
/// <see cref="Note"/> is a short qualifier ("asleep", "supplied by the launch clamps"), empty when there is none.
/// </summary>
public readonly record struct PartPowerLine(string Kind, double EcPerSecond, bool IsDraw, string Note);

/// <summary>
/// Plan 394: per-part lines for the constant draws and generators that the EC step pools into one vessel total
/// (plan 245 gave solar panels, reaction wheels and drive motors their own lines; this adds probe cores, SAS, active radiators, lights,
/// RTGs and engine alternators). The figures are read from the part data the step itself reads, so a line and the HUD's net rate agree.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>
    /// The electric-charge lines of a part: draws (command part, SAS, active radiator, a light that is on) and constant generation (RTG,
    /// alternator now). A draw is shown at the rate the step uses: a hibernating command part at its multiplier (plan 197), and every draw
    /// of the primary noted when the launch clamps supply it (plan 078). Empty for a part with none.
    /// </summary>
    public IReadOnlyList<PartPowerLine> GetPartPowerLines(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count
            || !TryFindPart(World.Vessels[vesselIndex], partInstanceId, out var part) || part.PartName is not { } name)
            return Array.Empty<PartPowerLine>();
        var entry = World.Vessels[vesselIndex];
        var lines = new List<PartPowerLine>(2);
        var clamp = vesselIndex == PrimaryVesselIndex && IsClampHeld ? Periapsis.Data.Localization.OwnText.Get("#PERI_l4_pl_note_clamps") : "";

        if (_commandModulesByPartName is not null && _commandModulesByPartName.TryGetValue(name, out var cmd) && cmd.EcRatePerSecond > 0)
        {
            var asleep = IsHibernationPart(name) && IsHibernating(entry, part);
            var rate = asleep ? cmd.EcRatePerSecond * HibernationByPartName[name].DrawMultiplier : cmd.EcRatePerSecond;
            lines.Add(new PartPowerLine("Command", rate, true, asleep ? Periapsis.Data.Localization.OwnText.Get("#PERI_l4_pl_note_hib") : clamp));
        }
        if (_sasModulesByPartName is not null && _sasModulesByPartName.TryGetValue(name, out var sas) && sas.EcRatePerSecond > 0)
            lines.Add(new PartPowerLine("SAS", sas.EcRatePerSecond, true, clamp));
        if (_activeRadiatorsByPartName is not null && _activeRadiatorsByPartName.TryGetValue(name, out var radiator) && radiator.EcRatePerSecond > 0 && !IsBroken(entry, partInstanceId))
            lines.Add(new PartPowerLine("Radiator", radiator.EcRatePerSecond, true, clamp));
        if (IsLightPart(name) && LightRateOf(name) > 0.0 && IsLightOn(vesselIndex, partInstanceId))
            lines.Add(new PartPowerLine("Light", LightRateOf(name), true, clamp));

        if (_generatorsByPartName is not null && _generatorsByPartName.TryGetValue(name, out var generator)
            && !generator.IsGroundFixture && generator.EcRatePerSecond > 0)
            lines.Add(new PartPowerLine("RTG", generator.EcRatePerSecond, false, ""));
        if (_alternatorsByPartName is not null && _alternatorsByPartName.TryGetValue(name, out var alternator) && System.Math.Abs(alternator.EcRatePerSecond) > 1e-12)
        {
            // The alternator follows its engine's thrust (plan 076 Block F); only the primary's engines are stepped live.
            var fraction = 0.0;
            if (vesselIndex == PrimaryVesselIndex
                && EngineThrustFractions(entry).TryGetValue(partInstanceId, out var f))
                fraction = System.Math.Clamp(f, 0.0, 1.0);
            // A negative alternator rate is a draw while the engine burns.
            var draws = alternator.EcRatePerSecond < 0;
            var peak = System.Math.Abs(alternator.EcRatePerSecond);
            lines.Add(new PartPowerLine("Alternator", peak * fraction, draws,
                Periapsis.Data.Localization.OwnText.Get("#PERI_l4_pl_note_upto", PartWindowModel.RateText(peak))));
        }
        return lines;
    }
}
