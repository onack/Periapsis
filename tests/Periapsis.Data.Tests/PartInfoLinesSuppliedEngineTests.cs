// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2361 (D): the catalogue card and the catalogue's sort values read an engine a provider supplies (a DLL engine whose config has no stock engine
/// module). Without a supplied engine the card is the config's, as before.
/// </summary>
[Collection("LanguageState")] // plan 1471: the labels are read in the active language
public class PartInfoLinesSuppliedEngineTests
{
    /// <summary>A part whose config names only a DLL engine module: no stock engine module, so no thrust or Isp in the config.</summary>
    private const string DllEnginePart = "PART\n{\n name = dllEngine\n mass = 0.5\n MODULE\n {\n  name = ModuleEnginesRF\n }\n}\n";

    [Fact]
    public void A_supplied_engine_gives_the_card_its_thrust_and_isp_and_the_sort_values()
    {
        var def = PartDefinition.Parse(DllEnginePart);
        var previous = PartInfoLines.ExternalEngine;
        try
        {
            PartInfoLines.ExternalEngine = _ => (533.3, 250.0, 200.0);
            var lines = PartInfoLines.For(def, "DLL");
            Assert.Contains("Thrust 533.3 kN", lines);
            Assert.Contains("Isp 250 s vacuum, 200 s sea level", lines);
            Assert.Equal(533.3, PartInfoLines.EngineMaxThrustKn(def) ?? -1.0, 6);
            Assert.Equal(250.0, PartInfoLines.EngineVacuumIsp(def) ?? -1.0, 6);
        }
        finally
        {
            PartInfoLines.ExternalEngine = previous;
        }
    }

    [Fact]
    public void Without_a_supplied_engine_the_card_has_no_thrust_line_and_the_sort_values_are_null()
    {
        var def = PartDefinition.Parse(DllEnginePart);
        var previous = PartInfoLines.ExternalEngine;
        try
        {
            PartInfoLines.ExternalEngine = null;
            var lines = PartInfoLines.For(def, "DLL");
            Assert.DoesNotContain(lines, line => line.StartsWith("Thrust", StringComparison.Ordinal));
            Assert.Null(PartInfoLines.EngineMaxThrustKn(def));
            Assert.Null(PartInfoLines.EngineVacuumIsp(def));
        }
        finally
        {
            PartInfoLines.ExternalEngine = previous;
        }
    }
}
