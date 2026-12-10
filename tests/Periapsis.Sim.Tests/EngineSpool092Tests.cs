// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 092 Milestone 3: engine spool. The lag is checked against its closed form, then through the real session on a
/// pad launch (AGENTS.md "Writing a flight test": pad, physics config, fuel with real mass). Rates are the authored
/// <c>engineAccelerationSpeed</c> / <c>engineDecelerationSpeed</c> of the fixtures (0.2 and 0.4 as the stock turbofan,
/// 10 as a solid booster), and thrust is the authored <c>maxThrust</c> of 200 kN.
/// </summary>
public class EngineSpool092Tests
{
    private const double Eps = 1e-9;

    // ── The lag itself ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0.2, 0.1)]
    [InlineData(0.2, 1.0)]
    [InlineData(0.06, 0.02)]
    [InlineData(10.0, 0.001)]
    public void Rising_reaches_the_closed_form_whatever_the_step_length(double rate, double dt)
    {
        var t = 1.0 / rate;
        var steps = (int)System.Math.Round(t / dt);
        var x = 0.0;
        for (var i = 0; i < steps; i++)
            x = EngineSpool.Next(x, 1.0, rate, null, dt);
        var expected = 1.0 - System.Math.Exp(-rate * steps * dt);
        Assert.Equal(expected, x, 9);
        // 63.2% after 1/rate seconds (the step count rounds the span, hence the loose bound on the constant).
        Assert.InRange(x, 0.632 - 0.01, 0.632 + 0.01);
    }

    [Fact]
    public void Falling_uses_the_deceleration_rate_and_rising_the_acceleration_rate()
    {
        // From 1 to 0 over 1/decel seconds: 36.8% left.
        var x = 1.0;
        for (var i = 0; i < 250; i++)
            x = EngineSpool.Next(x, 0.0, 0.2, 0.4, 0.01);
        Assert.InRange(x, System.Math.Exp(-1) - 0.005, System.Math.Exp(-1) + 0.005);

        // The same span rising at 0.2 gets only 1 - exp(-0.2 * 2.5).
        var y = 0.0;
        for (var i = 0; i < 250; i++)
            y = EngineSpool.Next(y, 1.0, 0.2, 0.4, 0.01);
        Assert.Equal(1.0 - System.Math.Exp(-0.5), y, 6);
    }

    [Fact]
    public void A_missing_rate_is_instant_in_that_direction_only()
    {
        Assert.Equal(1.0, EngineSpool.Next(0.0, 1.0, null, 0.5, 0.02), Eps);
        Assert.Equal(0.0, EngineSpool.Next(1.0, 0.0, 0.5, null, 0.02), Eps);
        // The direction that has a rate still lags.
        Assert.InRange(EngineSpool.Next(1.0, 0.0, null, 0.5, 0.02), 0.98, 0.995);
        // At the target nothing moves.
        Assert.Equal(0.4, EngineSpool.Next(0.4, 0.4, 0.2, 0.2, 0.02), Eps);
    }

    // ── Physics: the effective throttle ───────────────────────────────────────

    private const string RocketParts = """
        PART
        {
            name = rocket
            mass = 1.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 200
                atmosphereCurve
                {
                    key = 0 320
                    key = 1 250
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 0.9
                }
                PROPELLANT
                {
                    name = Oxidizer
                    ratio = 1.1
                }
            }
        }
        """;

    private static readonly Dictionary<string, double> Densities = new()
    {
        ["LiquidFuel"] = 5.0,
        ["Oxidizer"] = 5.0,
    };

    private static ResourceInventory RocketInventory() => new(1000, new[]
    {
        ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 5.0), 360, 360),
        ResourceTank.Create(ResourceDefinition.Create("Oxidizer", 5.0), 440, 440),
    });

    private static IReadOnlyList<ActiveEngines.ThrusterGroup> RocketGroups(ResourceInventory inv)
    {
        var parts = new[] { new CraftAssemblyPart("eng", "rocket", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0) };
        return ActiveEngines.BuildThrusterGroups(
            parts, new HashSet<string>(StringComparer.Ordinal) { "eng" }, PartCatalogue.FromText(RocketParts).ByName,
            null, inv, Densities);
    }

    [Fact]
    public void A_group_that_carries_the_vessel_throttle_flies_bit_for_bit_like_one_without_the_feature()
    {
        const double throttle = 0.73;
        var invPlain = RocketInventory();
        var invStamped = RocketInventory();
        var plain = RocketGroups(invPlain);
        var original = plain[0];
        // The same group carrying an effective throttle equal to the vessel throttle.
        var stamped = new[]
        {
            new ActiveEngines.ThrusterGroup(original.Thruster, original.FeedTankIndices, original.EnginePartIndices)
            {
                EffectiveThrottle = throttle,
            },
        };

        var a = new PhysicsState(1, new Vec3(600000 + 1e6, 0, 0), Vec3.Zero, 0, invPlain.TotalMassKg);
        var b = a;
        var combined = ActiveEngines.BuildThruster(
            new[] { new CraftAssemblyPart("eng", "rocket", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0) },
            new HashSet<string>(StringComparer.Ordinal) { "eng" }, PartCatalogue.FromText(RocketParts).ByName, Densities)!;

        for (var i = 0; i < 200; i++)
        {
            (a, invPlain, _) = PoweredPhysics.Step(a, invPlain, 3.5316e12, 0.05, combined, firing: true, throttle: throttle,
                thrustDirectionOverride: Vec3.UnitX, thrusterGroups: plain);
            (b, invStamped, _) = PoweredPhysics.Step(b, invStamped, 3.5316e12, 0.05, combined, firing: true, throttle: throttle,
                thrustDirectionOverride: Vec3.UnitX, thrusterGroups: stamped);
        }

        // Exact equality is right here, and only here: this asserts that the two inputs take the same code path (an
        // effective throttle equal to the vessel throttle must not change a single bit), not that a computation
        // landed near a value. Any tolerance would hide a path that rounds differently.
        Assert.Equal(a.Position.X, b.Position.X);
        Assert.Equal(a.Position.Y, b.Position.Y);
        Assert.Equal(a.Position.Z, b.Position.Z);
        Assert.Equal(a.Velocity.X, b.Velocity.X);
        Assert.Equal(a.Velocity.Y, b.Velocity.Y);
        Assert.Equal(a.Velocity.Z, b.Velocity.Z);
        Assert.Equal(a.Mass, b.Mass);
        Assert.Equal(invPlain.TotalMassKg, invStamped.TotalMassKg);
        Assert.True(a.Velocity.X > 1.0, "the fixture must actually have burned for this to mean anything");
    }

    [Fact]
    public void A_group_burns_at_its_own_effective_throttle_while_the_vessel_throttle_gate_is_open()
    {
        var inv = RocketInventory();
        var group = RocketGroups(inv)[0];
        var half = new[]
        {
            new ActiveEngines.ThrusterGroup(group.Thruster, group.FeedTankIndices, group.EnginePartIndices)
            {
                EffectiveThrottle = 0.5,
            },
        };
        var combined = group.Thruster;
        var state = new PhysicsState(1, new Vec3(600000 + 1e6, 0, 0), Vec3.Zero, 0, inv.TotalMassKg);

        // The vessel throttle passed to the step is the gate (1.0); the group's own 0.5 sets thrust and flow.
        var (after, invAfter, _) = PoweredPhysics.Step(state, inv, 0, 1.0, combined, firing: true, throttle: 1.0,
            thrustDirectionOverride: Vec3.UnitX, thrusterGroups: half);
        var burned = inv.TotalMassKg - invAfter.TotalMassKg;
        Assert.True(System.Math.Abs(burned - 0.5 * 200_000.0 / (320.0 * SimpleThruster.StandardGravity)) < 1e-6);
        Assert.True(System.Math.Abs(after.Velocity.X - 0.5 * 200_000.0 / inv.TotalMassKg) < 1.0);
    }

    // ── Session: spool through a real pad launch ──────────────────────────────

    private static string EnginePart(string name, string keys) => $@"
PART
{{
    name = {name}
    title = Spool Test Engine
    category = Engine
    mass = 1.5
    MODULE
    {{
        name = ModuleEnginesFX
        maxThrust = 200
        {keys}
        PROPELLANT
        {{
            name = LiquidFuel
            ratio = 1
        }}
        atmosphereCurve
        {{
            key = 0 300
        }}
    }}
    RESOURCE
    {{
        name = LiquidFuel
        amount = 800
        maxAmount = 800
        flowMode = ALL_VESSEL
    }}
}}";

    private static readonly string SessionParts = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
        }
        """
        + EnginePart("test.fan", "engineAccelerationSpeed = 0.2\n        engineDecelerationSpeed = 0.4")
        + EnginePart("test.srb", "engineAccelerationSpeed = 10")
        + EnginePart("test.plain", "");

    // Stock densities, t per unit: 5 kg per unit, so 800 units is 4 t.
    private const string StockResourcesText = """
        RESOURCE_DEFINITION
        {
            name = LiquidFuel
            density = 0.005
        }
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    private static string CraftWith(string engine) => $@"ship = Spool Test
version = periapsis-test
type = VAB

PART
{{
    part = test.pod_1
    pos = 0,0,0
    rot = 0,0,0,1
    link = {engine}_2
}}
PART
{{
    part = {engine}_2
    pos = 0,-2,0
    rot = 0,0,0,1
    link = test.pod_1
}}
";

    private static (DemoFreePlaySession Session, string CraftPath, PartCatalogue Catalogue, IReadOnlyDictionary<string, double> Densities)
        Fixture(string engine, bool onPad = true)
    {
        var catalogue = PartCatalogue.FromText(SessionParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(StockResourcesText));
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-092s-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "spool.craft");
        System.IO.File.WriteAllText(craftPath, CraftWith(engine));
        return (NewSession(craftPath, catalogue, densities, onPad), craftPath, catalogue, densities);
    }

    private static DemoFreePlaySession NewSession(
        string craftPath, PartCatalogue catalogue, IReadOnlyDictionary<string, double> densities, bool onPad) =>
        DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 0,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: onPad,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());

    private static void Run(DemoFreePlaySession s, double throttle, double seconds)
    {
        s.UnlimitedPropellant = false;
        s.SetControls(s.CurrentControls with { Throttle = throttle });
        var steps = (int)System.Math.Round(seconds / 0.02);
        for (var i = 0; i < steps; i++)
            s.Step(0.02);
    }

    [Fact]
    public void A_turbofan_rate_engine_climbs_to_63_percent_at_one_over_the_rate_then_winds_down_at_its_deceleration_rate()
    {
        var (s, _, _, _) = Fixture("test.fan");

        Run(s, 1.0, 0.02);
        var first = s.AppliedThrustNewtons;
        Assert.True(first < 0.05 * 200_000.0, $"a cold engine must not start at full thrust: {first} N");

        // 1/0.2 = 5 s in total.
        Run(s, 1.0, 4.98);
        var at5 = s.AppliedThrustNewtons;
        Assert.InRange(at5, 0.632 * 200_000.0 * 0.95, 0.632 * 200_000.0 * 1.05);

        Run(s, 1.0, 20);
        Assert.True(s.AppliedThrustNewtons > 0.97 * 200_000.0);
        Assert.True(s.AppliedThrustNewtons <= 200_000.0 * 1.0001);

        // Cutting the throttle winds the engine down at the deceleration rate, and it keeps pushing while it does.
        var full = s.AppliedThrustNewtons;
        Assert.True(full > 0.97 * 200_000.0);

        // The vessel throttle is 0 from here; the spooling engine must still burn (the gate is not the vessel throttle).
        Run(s, 0.0, 0.02);
        Assert.True(s.AppliedThrustNewtons > 0.9 * full, $"thrust vanished on the cut: {s.AppliedThrustNewtons} N");

        // 1/0.4 = 2.5 s after the cut: 36.8% of what it was.
        Run(s, 0.0, 2.48);
        var at25 = s.AppliedThrustNewtons;
        Assert.InRange(at25 / full, System.Math.Exp(-1) - 0.05, System.Math.Exp(-1) + 0.05);

        Run(s, 0.0, 20);
        Assert.True(s.AppliedThrustNewtons < 0.01 * 200_000.0);
    }

    [Fact]
    public void A_solid_booster_rate_reaches_full_thrust_within_half_a_second()
    {
        var (s, _, _, _) = Fixture("test.srb");
        Run(s, 1.0, 0.5);
        Assert.True(s.AppliedThrustNewtons >= 0.99 * 200_000.0, $"{s.AppliedThrustNewtons} N after 0.5 s");
    }

    [Fact]
    public void An_engine_without_spool_keys_is_instant_and_reports_no_output_fraction()
    {
        var (s, _, _, _) = Fixture("test.plain");
        Run(s, 1.0, 0.02);
        Assert.True(s.AppliedThrustNewtons > 0.999 * 200_000.0, $"{s.AppliedThrustNewtons} N on the first step");
        Assert.Null(s.EngineOutputFraction("test.plain_2"));
        Run(s, 0.0, 0.02);
        Assert.True(s.AppliedThrustNewtons < 1e-6);
    }

    [Fact]
    public void A_resumed_flight_starts_its_engines_at_the_target()
    {
        var (flying, craftPath, catalogue, densities) = Fixture("test.fan");
        Run(flying, 1.0, 25);
        var before = flying.AppliedThrustNewtons;
        Assert.True(before > 0.97 * 200_000.0);
        flying.PrepareWorldForSave();
        var saveText = flying.World.ToFlightSaveText();

        // Resume the way the host does: a fresh session, the loaded records swapped in, ApplyLoadedVesselState.
        var resumed = NewSession(craftPath, catalogue, densities, onPad: false);
        var loaded = SimWorld.FromFlightSave(
            saveText, resumed.World.Bodies, resumed.World.BodyPositions, resumed.World.BodyVelocities);
        while (resumed.World.Vessels.Count > 0)
            resumed.World.RemoveVessel(resumed.World.Vessels.Count - 1);
        foreach (var v in loaded.Vessels)
            resumed.World.AddVessel(v);
        resumed.World.SetUniversalTime(loaded.UniversalTime);
        resumed.ApplyLoadedVesselState();
        resumed.UnlimitedPropellant = false;

        resumed.Step(0.02);
        Assert.True(resumed.AppliedThrustNewtons > 0.95 * before,
            $"quickload cut the engine: {before} N before, {resumed.AppliedThrustNewtons} N after");
    }
}
