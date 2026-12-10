// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Curves;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 091 Block 3: intake production, the vessel-wide feed of intake air, and a jet plane on the runway. Expected
/// numbers come from the cfg keys (shock-cone <c>area</c> 0.0075, <c>intakeSpeed</c> 5; turbofan 130 kN, Isp 4000 s,
/// <c>IntakeAir</c> ratio 8) and stock densities (5 kg per unit), not from the code under test.
/// </summary>
public class AirIntake091Tests
{
    private const double G0 = SimpleThruster.StandardGravity;

    // ── Pure production ──────────────────────────────────────────────────────

    private static readonly IntakeEntry ShockCone = new(0, 0.0075, 5.0, null);
    private static readonly AirState SeaLevelAtRest = new(1.225, 1.0, 0.0, 0.0);

    private static ResourceInventory IntakeInventory(double amount, double capacity = 2.0) => new(100, new[]
    {
        ResourceTank.Create(ResourceDefinition.Create("IntakeAir", 5.0), amount, capacity, ownerPartInstanceId: "i1"),
    });

    [Fact]
    public void Two_shock_cones_at_rest_at_sea_level_gather_11_units_per_second_and_no_air_gathers_nothing()
    {
        // K * area * rho * (0 + intakeSpeed) per intake: 120 * 0.0075 * 1.225 * 5 = 5.5125; two of them 11.025.
        var two = new[] { ShockCone, ShockCone };
        Assert.True(System.Math.Abs(IntakeAir.TotalUnitsPerSecond(two, SeaLevelAtRest) - 11.025) < 1e-9);
        Assert.Equal(0.0, IntakeAir.UnitsPerSecond(ShockCone, new AirState(0, 0, 200, 0.6)));
        var inv = IntakeInventory(0.5);
        Assert.Same(inv, IntakeAir.Produce(inv, new[] { ShockCone }, new AirState(0, 0, 200, 0.6), 1.0));
        Assert.Same(inv, IntakeAir.Produce(inv, new[] { ShockCone }, default, 1.0));
    }

    [Fact]
    public void Production_is_proportional_to_area_and_to_speed_plus_intake_speed_and_follows_the_mach_curve()
    {
        var air = new AirState(1.225, 1.0, 100.0, 0.3);
        var narrow = IntakeAir.UnitsPerSecond(new IntakeEntry(0, 0.005, 5.0, null), air);
        var wide = IntakeAir.UnitsPerSecond(new IntakeEntry(0, 0.010, 5.0, null), air);
        Assert.True(System.Math.Abs(wide / narrow - 2.0) < 1e-9);

        var slow = IntakeAir.UnitsPerSecond(ShockCone, new AirState(1.225, 1.0, 5.0, 0.0));   // v + 5 = 10
        var fast = IntakeAir.UnitsPerSecond(ShockCone, new AirState(1.225, 1.0, 95.0, 0.3));  // v + 5 = 100
        Assert.True(System.Math.Abs(fast / slow - 10.0) < 1e-9);

        var thin = IntakeAir.UnitsPerSecond(ShockCone, new AirState(0.6125, 0.5, 100.0, 0.3));
        var thick = IntakeAir.UnitsPerSecond(ShockCone, new AirState(1.225, 1.0, 100.0, 0.3));
        Assert.True(System.Math.Abs(thick / thin - 2.0) < 1e-9);

        // CircularIntake-style curve: key 1.5 reads 0.9 (the cfg value).
        var curve = new HermiteCurve(new[] { Keyframe.Implicit(0, 1.0), Keyframe.Implicit(1.5, 0.9), Keyframe.Implicit(3, 0.5) });
        var withCurve = new IntakeEntry(0, 0.0075, 5.0, curve);
        var atMach = new AirState(1.225, 1.0, 100.0, 1.5);
        Assert.True(System.Math.Abs(
            IntakeAir.UnitsPerSecond(withCurve, atMach) / IntakeAir.UnitsPerSecond(ShockCone, atMach) - 0.9) < 1e-9);
    }

    [Fact]
    public void Production_is_capped_at_the_tank_capacity_and_fill_tops_up_only_intake_air_tanks()
    {
        var inv = IntakeInventory(0.0, capacity: 2.0);
        var step = IntakeAir.Produce(inv, new[] { ShockCone }, SeaLevelAtRest, 0.1);
        Assert.True(System.Math.Abs(step.Tanks[0].Amount - 5.5125 * 0.1) < 1e-9);

        var capped = IntakeAir.Produce(inv, new[] { ShockCone }, SeaLevelAtRest, 10.0);
        Assert.True(System.Math.Abs(capped.Tanks[0].Amount - 2.0) < 1e-12);

        var mixed = new ResourceInventory(100, new[]
        {
            ResourceTank.Create(ResourceDefinition.Create("IntakeAir", 5.0), 0, 2),
            ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 5.0), 10, 100),
        });
        var filled = IntakeAir.Fill(mixed);
        Assert.True(System.Math.Abs(filled.Tanks[0].Amount - 2.0) < 1e-12);
        Assert.True(System.Math.Abs(filled.Tanks[1].Amount - 10.0) < 1e-12);
    }

    // ── Feed scope ───────────────────────────────────────────────────────────

    private const string FanPartText = """
        PART
        {
            name = fan
            mass = 2.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 130
                useVelCurve = True
                useAtmCurve = True
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1
                }
                PROPELLANT
                {
                    name = IntakeAir
                    ratio = 8
                    ignoreForIsp = True
                }
                atmosphereCurve
                {
                    key = 0 4000
                }
                velCurve
                {
                    key = 0 1
                    key = 0.72 1.716
                    key = 2.4 0.6
                }
                atmCurve
                {
                    key = 0 0
                    key = 0.16 0.5
                    key = 1 1
                }
            }
        }
        """;

    [Fact]
    public void A_jet_draws_intake_air_from_any_section_but_other_resources_only_from_its_own()
    {
        // Upper section: pod, intake (owns the air tank), fuel tank. A decoupler cuts it off from the lower section,
        // which holds the engine and its own fuel tank.
        var parts = new[]
        {
            new CraftAssemblyPart("pod", "pod", new Pose(Vec3.Zero, Quat.Identity), 1.0),
            new CraftAssemblyPart("intake", "intake", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "pod"),
            new CraftAssemblyPart("tankU", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "pod"),
            new CraftAssemblyPart("dec", "dec", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "tankU"),
            new CraftAssemblyPart("tankL", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "dec"),
            new CraftAssemblyPart("eng", "fan", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, ParentInstanceId: "tankL"),
        };
        var lf = ResourceDefinition.Create("LiquidFuel", 5.0);
        var air = ResourceDefinition.Create("IntakeAir", 5.0);
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(lf, 100, 100, ownerPartInstanceId: "tankU"),   // 0: other section's fuel
            ResourceTank.Create(air, 1, 2, ownerPartInstanceId: "intake"),     // 1: other section's air
            ResourceTank.Create(lf, 100, 100, ownerPartInstanceId: "tankL"),   // 2: the engine's own fuel
        });
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["IntakeAir"] = 5.0 };

        var groups = ActiveEngines.BuildThrusterGroups(
            parts, new HashSet<string>(StringComparer.Ordinal) { "eng" }, PartCatalogue.FromText(FanPartText).ByName,
            new HashSet<string>(StringComparer.Ordinal) { "dec" }, inv, densities);

        var feed = Assert.Single(groups).FeedTankIndices;
        Assert.Contains(2, feed);       // own section's fuel
        Assert.Contains(1, feed);       // intake air from the other section
        Assert.DoesNotContain(0, feed); // the other section's fuel stays out of reach
    }

    // ── A jet plane on the runway ────────────────────────────────────────────

    private const string BodiesText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            atmRho0 = 1.225
            atmScaleHeight = 5600
            atmTop = 70000
        }
        """;

    private const string AirlessBodiesText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
        }
        """;

    private const string StockResourcesText = """
        RESOURCE_DEFINITION
        {
            name = LiquidFuel
            density = 0.005
        }
        RESOURCE_DEFINITION
        {
            name = IntakeAir
            density = 0.005
        }
        """;

    // A 30 t tank keeps the plane slow enough (about 7 m/s2 at full thrust) to stay near the runway for a minute.
    private const string PlanePartsText = """
        PART
        {
            name = test.cockpit
            title = Test Cockpit
            category = Pods
            mass = 1.0
            MODULE
            {
                name = ModuleCommand
            }
        }

        PART
        {
            name = test.tank
            title = Test Tank
            category = FuelTank
            mass = 30
            RESOURCE
            {
                name = LiquidFuel
                amount = 400
                maxAmount = 400
                flowMode = ALL_VESSEL
                stage = 0
            }
        }

        PART
        {
            name = test.fan
            title = Test Turbofan
            category = Engine
            mass = 2.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 130
                useVelCurve = True
                useAtmCurve = True
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1
                }
                PROPELLANT
                {
                    name = IntakeAir
                    ratio = 8
                    ignoreForIsp = True
                }
                atmosphereCurve
                {
                    key = 0 4000
                }
                velCurve
                {
                    key = 0 1
                    key = 0.72 1.716
                    key = 2.4 0.6
                }
                atmCurve
                {
                    key = 0 0
                    key = 0.16 0.5
                    key = 1 1
                }
            }
        }

        PART
        {
            name = test.intake
            title = Test Shock Cone
            category = Aero
            mass = 0.1
            RESOURCE
            {
                name = IntakeAir
                amount = 0
                maxAmount = 2
                flowMode = ALL_VESSEL
            }
            MODULE
            {
                name = ModuleResourceIntake
                resourceName = IntakeAir
                checkForOxygen = true
                area = 0.0075
                intakeSpeed = 5
                intakeTransformName = Intake
            }
        }

        PART
        {
            name = test.gear
            title = Test Gear
            category = Ground
            mass = 0.05
            MODULE
            {
                name = ModuleWheelBase
                wheelType = FREE
                radius = 0.1
            }
            MODULE
            {
                name = ModuleWheelSuspension
                springRatio = 33
                damperRatio = 2.2
                suspensionDistance = 0.5
                maximumLoad = 5
            }
            MODULE
            {
                name = ModuleWheelDeployment
            }
        }
        """;

    private const string PlaneRot = "0.70710678,0,0,0.70710678";

    private static string PlanePart(string name, string id, string pos, string rot, string link) =>
        "\nPART\n{\n    part = " + name + "_" + id + "\n    pos = " + pos + "\n    rot = " + rot
        + "\n    link = " + link + "\n}\n";

    private static string PlaneCraft() =>
        "ship = Test Jet\nversion = periapsis-test\ntype = SPH\n"
        + PlanePart("test.cockpit", "1", "0,0,0", PlaneRot, "test.tank_2")
        + PlanePart("test.tank", "2", "0,0,-2", PlaneRot, "test.cockpit_1")
        + PlanePart("test.fan", "3", "0.6,0,-4", PlaneRot, "test.tank_2")
        + PlanePart("test.fan", "4", "-0.6,0,-4", PlaneRot, "test.tank_2")
        + PlanePart("test.intake", "5", "1,0,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.intake", "6", "-1,0,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "7", "1,-0.5,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "8", "-1,-0.5,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "9", "1,-0.5,-3", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "10", "-1,-0.5,-3", "0,0,0,1", "test.cockpit_1");

    private static DemoFreePlaySession CreatePlane(string bodies, Vec3? position, Vec3? nose)
    {
        var catalogue = PartCatalogue.FromText(PlanePartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(StockResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-091-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "jet.craft");
        File.WriteAllText(path, PlaneCraft());

        return DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: bodies,
            spawnOnPad: true,
            externalCraftPath: path,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            surfaceSpawnBodyFixed: position,
            surfaceSpawnNoseBodyFixed: nose,
            physicsConfig: DragCubeSamplerTests.Fixture());
    }

    private static DemoFreePlaySession Runway(string bodies)
    {
        var pad = CreatePlane(bodies, null, null).PadBodyFixedPosition;
        var radialOut = pad.Normalized;
        var east = Vec3.Cross(Vec3.UnitY, radialOut);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.Cross(Vec3.UnitZ, radialOut).Normalized;
        var position = (pad + east * 1000.0).Normalized * pad.Magnitude;
        return CreatePlane(bodies, position, east);
    }

    private static double AirInTanks(DemoFreePlaySession s) =>
        s.PrimaryInventory!.Tanks.Where(t => t.Definition.Name == "IntakeAir").Sum(t => t.Amount);

    private const double TwoFansN = 260_000.0;

    [Fact]
    public void Intake_tanks_fill_while_the_plane_sits_on_the_runway_before_takeoff()
    {
        var s = Runway(BodiesText);
        Assert.True(s.IsLanded, "fixture sanity: the plane starts on the ground");
        Assert.True(AirInTanks(s) < 1e-9, "the intake tanks start empty");

        for (var i = 0; i < 40; i++)   // 2 s, engines off
            s.Step(0.05);

        // Two intakes of capacity 2, each gathering 5.5 units/s at rest.
        Assert.True(System.Math.Abs(AirInTanks(s) - 4.0) < 1e-6, $"air aboard {AirInTanks(s)}");
        Assert.True(System.Math.Abs(s.LastIntakeProductionUnitsPerSecond - 11.025) < 0.05,
            $"production {s.LastIntakeProductionUnitsPerSecond}");
    }

    [Fact]
    public void A_jet_on_the_runway_has_demand_and_supply_at_first_and_keeps_over_90_percent_of_its_curve_scaled_thrust_for_60_seconds()
    {
        var s = Runway(BodiesText);
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });

        s.Step(0.05);
        Assert.True(s.LastJetAirDemandUnitsPerSecond > 10.0 && s.LastJetAirDemandUnitsPerSecond < 11.0,
            $"demand {s.LastJetAirDemandUnitsPerSecond} (expected 10.6 from F / (Isp g0) x 8 / 5 kg)");
        Assert.True(s.LastIntakeProductionUnitsPerSecond / s.LastJetAirDemandUnitsPerSecond >= 1.0,
            $"supply {s.LastIntakeProductionUnitsPerSecond} vs demand {s.LastJetAirDemandUnitsPerSecond}");

        double worstRatio = double.MaxValue, peakScale = 0;
        for (var i = 0; i < 1200; i++)
        {
            s.Step(0.05);
            var expected = TwoFansN * s.LastJet.Scale;
            peakScale = System.Math.Max(peakScale, s.LastJet.Scale);
            if (i >= 1)
                worstRatio = System.Math.Min(worstRatio, s.AppliedThrustNewtons / expected);
        }

        // The scale moved (speed and altitude change it), so "equal to the curve value" is a real check.
        Assert.True(peakScale > 1.05, $"peak scale {peakScale}");
        Assert.True(worstRatio > 0.9, $"worst applied/expected thrust {worstRatio:F3}");
        Assert.True(s.LastIntakeProductionUnitsPerSecond / s.LastJetAirDemandUnitsPerSecond >= 1.0);
        Assert.True(s.PrimaryInventory!.PropellantMass("LiquidFuel") > 0, "fuel left");
    }

    [Fact]
    public void The_same_jet_in_vacuum_has_zero_thrust()
    {
        var s = Runway(AirlessBodiesText);
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 40; i++)
            s.Step(0.05);

        Assert.True(s.AppliedThrustNewtons < 1e-6, $"thrust {s.AppliedThrustNewtons}");
        Assert.True(s.LastJet.IsJet);
        Assert.True(s.LastJet.Scale < 1e-9);
    }

    [Fact]
    public void Unlimited_propellant_keeps_the_intake_tanks_full()
    {
        var s = Runway(BodiesText);
        s.UnlimitedPropellant = true;
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        s.Step(0.05);
        Assert.True(System.Math.Abs(AirInTanks(s) - 4.0) < 1e-9, $"air aboard {AirInTanks(s)}");
    }

    [Fact]
    public void A_rail_warp_step_gathers_nothing()
    {
        var s = Runway(BodiesText);
        for (var i = 0; i < 4; i++)
            s.Step(1.0, warpRate: 100.0);
        Assert.True(AirInTanks(s) < 1e-9, $"air aboard {AirInTanks(s)}");
        Assert.True(s.LastIntakeProductionUnitsPerSecond < 1e-9);
    }
}
