// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

public class CraftMassEstimateTests
{
    [Fact]
    public void Wet_mass_includes_resource_amount_times_density()
    {
        var parts = PartCatalogue.FromText("""
            PART
            {
            	name = tank
            	mass = 0.5
            }
            """);
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = tank_1
            	RESOURCE
            	{
            		name = LF
            		amount = 100
            		maxAmount = 100
            	}
            }
            """);
        var densities = new Dictionary<string, double>(StringComparer.Ordinal) { ["LF"] = 0.005 };

        var wet = CraftMassEstimate.EstimateWetMass(craft, parts.ByName, densities);
        Assert.Equal(0.5, wet.DryMassTonnes, precision: 12);
        Assert.Equal(0.5, wet.ResourceMassKg, precision: 12); // 100 * 0.005
        Assert.Empty(wet.MissingResourceNames);
        // No total: it summed 0.5 t + 0.5 kg as "1.0" before plan 053 (mixed units).
    }

    [Fact]
    public void Two_part_craft_sums_catalogue_mass()
    {
        var catText = """
            PART
            {
            	name = pod
            	mass = 1.25
            }
            PART
            {
            	name = tank
            	mass = 0.5
            }
            """;
        var catalogue = PartCatalogue.FromText(catText);

        var craftText = """
            ship = Test
            PART
            {
            	part = pod_100
            }
            PART
            {
            	part = tank_200
            }
            """;
        var craft = CraftDocument.Parse(craftText);
        var est = CraftMassEstimate.EstimateDryMass(craft, catalogue);

        Assert.Equal(1.75, est.TotalMassTonnes, precision: 12);
        Assert.Equal(2, est.PartsWithMass);
        Assert.Equal(2, est.PartCount);
        Assert.Empty(est.MissingNames);

        // A part the catalogue does not know adds no mass and is listed as missing, by its base name.
        var known = PartCatalogue.FromText("""
            PART
            {
            	name = known
            	mass = 2
            }
            """);
        var withMystery = CraftDocument.Parse("""
            PART
            {
            	part = known_1
            }
            PART
            {
            	part = mystery_9
            }
            PART
            {
            	part = mystery_10
            }
            """);
        var missing = CraftMassEstimate.EstimateDryMass(withMystery, known);
        Assert.Equal(2.0, missing.TotalMassTonnes, precision: 12);
        Assert.Equal(new[] { "mystery" }, missing.MissingNames);
        Assert.True(missing.HasMissing);
    }
}
