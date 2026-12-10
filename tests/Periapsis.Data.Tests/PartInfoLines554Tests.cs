// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 554: the hover info lines of an engine, a tank and a pod, from their configs.</summary>
[Collection("LanguageState")] // plan 1471: the labels are read in the active language
public class PartInfoLines554Tests
{
    [Fact]
    public void Engine_lists_mass_crash_temperature_thrust_isp_and_propellants()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = eng
                cost = 1100
                mass = 1.25
                crashTolerance = 7
                maxTemp = 2000
                skinMaxTemp = 2400
                bulkheadProfiles = size1
                MODULE
                {
                    name = ModuleEngines
                    maxThrust = 240
                    PROPELLANT { name = LiquidFuel }
                    PROPELLANT { name = Oxidizer }
                    atmosphereCurve
                    {
                        key = 0 310
                        key = 1 265
                    }
                }
            }
            """);
        var lines = PartInfoLines.For(def, "Engine");
        Assert.Equal("Engine", lines[0]);
        Assert.Contains("Cost 1,100", lines);
        Assert.Contains("Mass 1.25 t", lines);
        Assert.Contains("Size 1", lines);
        Assert.Contains("Crash tolerance 7 m/s", lines);
        Assert.Contains("Max temperature 2,000 K", lines);
        Assert.Contains("Skin max temperature 2,400 K", lines);
        Assert.Contains("Thrust 240 kN", lines);
        Assert.Contains("Isp 310 s vacuum, 265 s sea level", lines);
        Assert.Contains("Burns LiquidFuel, Oxidizer", lines);
        // Merged from Engine_shows_gimbal_range_and_zero_when_fixed.
        Assert.Contains("Gimbal 3°", EngineLines("MODULE { name = ModuleGimbal\n gimbalRange = 3 }"));
        Assert.Contains("Gimbal 0°", EngineLines(""));
        Assert.Contains("Gimbal 4° / 1.5°", EngineLines("MODULE { name = ModuleGimbal\n gimbalRangeXP = 4\n gimbalRangeXN = 4\n gimbalRangeYP = 1.5\n gimbalRangeYN = 1.5 }"));
    }

    [Fact]
    public void Cargo_part_lists_its_packed_volume_and_stack_and_a_container_its_slots_and_limits()
    {
        var cargo = PartDefinition.Parse("PART\n{\n name = c\n mass = 0.02\n MODULE\n {\n  name = ModuleCargoPart\n  packedVolume = 325\n  stackableQuantity = 4\n }\n}\n");
        var lines = PartInfoLines.For(cargo, "Pylon");
        Assert.Contains("Packed volume 325 L", lines);
        Assert.Contains("Stackable 4", lines);
        var box = PartDefinition.Parse("PART\n{\n name = b\n mass = 1\n MODULE\n {\n  name = ModuleInventoryPart\n  InventorySlots = 9\n  packedVolumeLimit = 650\n  massLimit = 0.5\n }\n}\n");
        var boxLines = PartInfoLines.For(box, "Box");
        Assert.Contains("Inventory slots 9", boxLines);
        Assert.Contains("Volume limit 650 L", boxLines);
        Assert.Contains("Mass limit 0.5 t", boxLines);
        var plain = PartDefinition.Parse("PART\n{\n name = p\n mass = 1\n MODULE\n {\n  name = ModuleCargoPart\n  packedVolume = -1\n }\n}\n");
        Assert.DoesNotContain(PartInfoLines.For(plain, "Plain"), l => l.StartsWith("Packed volume", StringComparison.Ordinal));
    }

    [Fact]
    public void Wing_and_control_surface_list_their_lift_number()
    {
        var wing = PartDefinition.Parse("PART\n{\n name = w\n mass = 0.1\n MODULE\n {\n  name = ModuleLiftingSurface\n  deflectionLiftCoeff = 3.5\n }\n}\n");
        Assert.Contains("Relative wing area 3.5", PartInfoLines.For(wing, "Wing"));
        var elevon = PartDefinition.Parse("PART\n{\n name = e\n mass = 0.1\n MODULE\n {\n  name = ModuleControlSurface\n  deflectionLiftCoeff = 1.2\n  ctrlSurfaceArea = 0.25\n  ctrlSurfaceRange = 15\n  actuatorSpeed = 40\n }\n}\n");
        var lines = PartInfoLines.For(elevon, "Elevon");
        Assert.Contains("Relative wing area 1.2", lines);
        Assert.Contains("Control surface portion 25 %", lines);
        Assert.Contains("Max deflection 15 °", lines);
        Assert.Contains("Actuator speed 40 °/s", lines);
    }

    private static IReadOnlyList<string> Antenna(string type, string power, string? combinable)
    {
        var def = PartDefinition.Parse("PART\n{\n name = a\n mass = 0.1\n MODULE\n {\n  name = ModuleDataTransmitter\n  antennaType = " + type
            + "\n  antennaPower = " + power + "\n  packetInterval = 0.35\n  packetResourceCost = 24" + (combinable is null ? "" : "\n  antennaCombinable = " + combinable) + "\n }\n}\n");
        return PartInfoLines.For(def, "Antenna");
    }

    [Fact]
    public void Direct_antenna_is_not_a_relay_and_a_probe_core_internal_antenna_shows_type_and_rating()
    {
        // Merged from Direct_antenna_is_not_a_relay and Probe_core_internal_antenna_shows_type_and_rating.
        var lines = Antenna("DIRECT", "500000", "False"); // Communotron 16 values
        Assert.Contains("Antenna type Direct", lines);
        Assert.DoesNotContain("Can act as a relay", lines);
        Assert.Contains("Antenna Rating 500k", lines);
        Assert.Contains("Combinable no", lines);
        var probe = Antenna("INTERNAL", "5000", null);
        Assert.Contains("Antenna type Internal", probe);
        Assert.Contains("Antenna Rating 5k", probe);
        // Merged from Relay_antenna_says_relay_rating_and_combinable.
        var relayLines = Antenna("RELAY", "5000000", "True"); // HG-5 values
        Assert.Contains("Antenna type Relay", relayLines);
        Assert.DoesNotContain("Can act as a relay", relayLines); // owner 2026-11-08: "Antenna type Relay" already says it
        Assert.Contains("Antenna Rating 5M", relayLines);
        Assert.Contains("Power while transmitting 68.6 EC/s", relayLines); // 24 EC per packet every 0.35 s
        Assert.Contains("Combinable yes", relayLines);
    }

    [Fact]
    public void Tank_lists_resource_capacities()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = tank
                mass = 0.5
                maxTemp = 2000
                RESOURCE { name = LiquidFuel
                    maxAmount = 180 }
                RESOURCE { name = Oxidizer
                    maxAmount = 220 }
            }
            """);
        var lines = PartInfoLines.For(def, "Tank", "Cost 800");
        Assert.Contains("Cost 800", lines);
        Assert.Contains("LiquidFuel 180 units", lines);
        Assert.Contains("Oxidizer 220 units", lines);
        Assert.Contains("Crash tolerance 9 m/s", lines);
    }

    [Fact]
    public void Pod_lists_crew_and_electric_charge()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = pod
                mass = 0.8
                CrewCapacity = 1
                maxTemp = 1200
                RESOURCE { name = ElectricCharge
                    maxAmount = 50 }
            }
            """);
        var lines = PartInfoLines.For(def, "Pod");
        Assert.Contains("Crew capacity 1", lines);
        Assert.Contains("ElectricCharge 50 units", lines);
        Assert.Contains("Max temperature 1,200 K", lines);
    }

    private static IReadOnlyList<string> EngineLines(string gimbalModule) => PartInfoLines.For(PartDefinition.Parse("""
        PART
        {
            name = eng
            mass = 1
            MODULE { name = ModuleEngines
                maxThrust = 100 }
        """ + gimbalModule + "}"), "Engine");

}
