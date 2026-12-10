// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Reaction-wheel and RCS control authority (plan 021d), and the corpus-wide reader counts the
/// original implementation of that plan never checked.
/// </summary>
public sealed class ControlAuthorityTests
{
    private static FlightControls RollCommand(double rollRate) =>
        new(Throttle: 0, Attitude: Quat.Identity, RollRate: rollRate);

    private static AttitudeState AtRest => new(Quat.Identity, Vec3.Zero);

    // ---- reaction wheels -------------------------------------------------------------------

    [Fact]
    public void No_wheels_and_no_rcs_produces_exactly_zero_torque()
    {
        var result = FlightControls.ControlTorque(
            RollCommand(1.0),
            AtRest,
            momentOfInertia: 1000,
            reactionWheelTorque: default,
            rcsThrusters: null,
            rcsEnabled: false);

        Assert.Equal(0, result.Torque.Magnitude);
        Assert.Equal(0, result.RcsPropellantMassFlowKgPerSec);
        Assert.Null(result.RcsResourceName);
    }

    [Fact]
    public void Wheel_torque_is_capped_by_capacity_not_by_demand()
    {
        var wheels = new ReactionWheelData.TorquePerAxis(Pitch: 500, Yaw: 500, Roll: 500);

        // Demand for a heavy craft far exceeds 500 N·m, so the wheels saturate.
        var heavy = FlightControls.ControlTorque(
            RollCommand(1.0), AtRest, momentOfInertia: 1_000_000, wheels, null, false);

        Assert.Equal(500, heavy.Torque.Z, 6);
    }

    [Fact]
    public void Same_wheels_spin_a_heavier_craft_up_more_slowly()
    {
        // This is the property plan 021d exists to produce, and the one that
        // `controlGain: momentOfInertia` silently destroyed: with gain == I, angular acceleration
        // is I·error/I == error for every craft, so mass stops mattering entirely.
        var wheels = new ReactionWheelData.TorquePerAxis(200, 200, 200);
        const double lightI = 500;
        const double heavyI = 50_000;

        var light = FlightControls.ControlTorque(RollCommand(1.0), AtRest, lightI, wheels, null, false);
        var heavy = FlightControls.ControlTorque(RollCommand(1.0), AtRest, heavyI, wheels, null, false);

        // Angular acceleration is torque / I — the quantity the integrator actually applies.
        var lightAlpha = light.Torque.Z / lightI;
        var heavyAlpha = heavy.Torque.Z / heavyI;

        Assert.True(
            heavyAlpha < lightAlpha * 0.5,
            $"heavy craft should spin up far slower: {heavyAlpha} vs {lightAlpha} rad/s²");
    }

    [Fact]
    public void Torque_falls_to_zero_as_the_commanded_rate_is_reached()
    {
        var wheels = new ReactionWheelData.TorquePerAxis(1e9, 1e9, 1e9);
        var atCommandedRate = new AttitudeState(Quat.Identity, new Vec3(0, 0, 1.0));

        var result = FlightControls.ControlTorque(
            RollCommand(1.0), atCommandedRate, momentOfInertia: 1000, wheels, null, false);

        Assert.Equal(0, result.Torque.Magnitude, 9);
    }

    // ---- RCS -------------------------------------------------------------------------------

    private static IReadOnlyList<FlightControls.RcsThruster> FourBlocks(double thrustNewtons = 1000) =>
        new[]
        {
            new FlightControls.RcsThruster(new Vec3(1, 0, 0), thrustNewtons, 240, "MonoPropellant"),
            new FlightControls.RcsThruster(new Vec3(-1, 0, 0), thrustNewtons, 240, "MonoPropellant"),
            new FlightControls.RcsThruster(new Vec3(0, 1, 0), thrustNewtons, 240, "MonoPropellant"),
            new FlightControls.RcsThruster(new Vec3(0, -1, 0), thrustNewtons, 240, "MonoPropellant"),
        };

    [Fact]
    public void Rcs_disabled_contributes_no_torque_and_no_propellant_and_enabled_produces_bounded_torque_and_costs_propellant()
    {
        var off = FlightControls.ControlTorque(
            RollCommand(1.0), AtRest, 5000, default, FourBlocks(), rcsEnabled: false);

        Assert.Equal(0, off.Torque.Magnitude);
        Assert.Equal(0, off.RcsPropellantMassFlowKgPerSec);

        var result = FlightControls.ControlTorque(
            RollCommand(1.0), AtRest, 5000, default, FourBlocks(), rcsEnabled: true);

        Assert.True(result.Torque.Magnitude > 0, "enabled RCS with a rate error must produce torque");
        Assert.True(result.RcsPropellantMassFlowKgPerSec > 0, "firing RCS must cost propellant");
        Assert.Equal("MonoPropellant", result.RcsResourceName);

        // Roll capacity is Σ F·√(x²+y²) = 4 × 1000 N × 1 m.
        Assert.True(result.Torque.Z <= 4000 + 1e-9, $"torque {result.Torque.Z} exceeded capacity 4000");
    }

    [Fact]
    public void Rcs_is_used_before_wheels_when_rcs_is_enabled_and_wheels_take_the_demand_when_it_is_disabled()
    {
        var wheels = new ReactionWheelData.TorquePerAxis(1e6, 1e6, 1e6);

        // With RCS enabled, RCS fires first and wheels stay idle — matching the original
        // game where RCS handles player input and wheels are reserved for SAS damping.
        var result = FlightControls.ControlTorque(
            RollCommand(0.01), AtRest, 1000, wheels, FourBlocks(), rcsEnabled: true);

        Assert.True(result.Torque.Magnitude > 0);
        Assert.True(result.RcsPropellantMassFlowKgPerSec > 0, "RCS should fire when enabled");
        Assert.Equal(0, result.ReactionWheelTorque.Magnitude, 6);

        // With RCS disabled, wheels take the demand as before.
        var wheelsOnly = FlightControls.ControlTorque(
            RollCommand(0.01), AtRest, 1000, wheels, FourBlocks(), rcsEnabled: false);

        Assert.True(wheelsOnly.Torque.Magnitude > 0);
        Assert.Equal(0, wheelsOnly.RcsPropellantMassFlowKgPerSec);
    }

    // ---- stability assist -------------------------------------------------------------------

    [Fact]
    public void With_stability_assist_an_uncommanded_axis_is_damped()
    {
        var wheels = new ReactionWheelData.TorquePerAxis(5000, 5000, 5000);
        var tumbling = new AttitudeState(Quat.Identity, new Vec3(0.5, 0, 0));
        var noInput = new FlightControls(Throttle: 0, Attitude: Quat.Identity);

        var held = FlightControls.ControlTorque(
            noInput, tumbling, momentOfInertia: 80_000, wheels, null, rcsEnabled: false,
            stabilityAssist: true);

        Assert.True(held.Torque.X < 0, "SAS must oppose an uncommanded positive rate");
        Assert.Equal(5000, System.Math.Abs(held.Torque.X), 6);
    }

    [Fact]
    public void A_commanded_axis_still_produces_torque_without_stability_assist()
    {
        var wheels = new ReactionWheelData.TorquePerAxis(5000, 5000, 5000);

        var result = FlightControls.ControlTorque(
            RollCommand(1.0), AtRest, momentOfInertia: 80_000, wheels, null, rcsEnabled: false,
            stabilityAssist: false);

        Assert.True(result.Torque.Z > 0, "holding a control must work with SAS off");
    }

    [Fact]
    public void Stability_assist_off_leaves_other_axes_free_while_one_is_commanded()
    {
        // Rolling deliberately while pitching uncommanded: the pitch axis must stay free.
        var wheels = new ReactionWheelData.TorquePerAxis(5000, 5000, 5000);
        var pitching = new AttitudeState(Quat.Identity, new Vec3(0.5, 0, 0));

        var result = FlightControls.ControlTorque(
            RollCommand(1.0), pitching, momentOfInertia: 80_000, wheels, null, rcsEnabled: false,
            stabilityAssist: false);

        Assert.Equal(0, result.Torque.X);
        Assert.True(result.Torque.Z > 0);
    }

    [Fact]
    public void Moment_of_inertia_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FlightControls.ControlTorque(RollCommand(1), AtRest, 0, default, null, false));
    }

    // ---- Plan 029: directional RCS torque coupling ----

    /// <summary>Helper: directional thruster for torque tests.</summary>
    private static FlightControls.RcsThruster DirectionalThruster(
        Vec3 position, Vec3 direction, double thrust = 1000) =>
        new(position, thrust, 240, "MonoPropellant", Direction: direction);

    [Fact]
    public void Balanced_torque_pair_produces_zero_residual_translation()
    {
        // Two thrusters at (0,1,0) and (0,-1,0) pushing in opposite directions (+X and -X).
        // They produce roll torque but their forces cancel → zero residual translation.
        var thrusters = new[]
        {
            DirectionalThruster(new Vec3(0, 1, 0), Vec3.UnitX),
            DirectionalThruster(new Vec3(0, -1, 0), new Vec3(-1, 0, 0)),
        };

        var result = FlightControls.ControlTorque(
            RollCommand(1.0), AtRest, 1000, default, thrusters, rcsEnabled: true);

        // Torque should be produced (roll from the pair).
        Assert.True(result.Torque.Z > 0, "balanced pair should produce roll torque");

        // Residual force should be zero (forces cancel).
        Assert.Equal(0, result.ResidualTranslationForce.Magnitude, 3);
    }

    [Fact]
    public void Unbalanced_torque_pair_produces_nonzero_residual()
    {
        // Two thrusters at (0,1,0) and (0,0,1) pushing +X. They produce torque but their
        // forces don't cancel (both push +X) → non-zero residual translation.
        var thrusters = new[]
        {
            DirectionalThruster(new Vec3(0, 1, 0), Vec3.UnitX),
            DirectionalThruster(new Vec3(0, 0, 1), Vec3.UnitX),
        };

        // Plan 376: only the nozzle whose own torque helps fires; the roll sense it helps is -Z (axis (0,1,0) x +X = (0,0,-1)).
        var result = FlightControls.ControlTorque(
            RollCommand(-1.0), AtRest, 1000, default, thrusters, rcsEnabled: true);

        // The one nozzle that fires pushes +X, so the residual is along +X.
        Assert.True(result.ResidualTranslationForce.Magnitude > 0,
            "unbalanced pair should produce residual translation");
    }

    [Fact]
    public void Rcs_firing_thrusters_output_has_correct_length()
    {
        var thrusters = FourBlocks();
        var result = FlightControls.ControlTorque(
            RollCommand(1.0), AtRest, 5000, default, thrusters, rcsEnabled: true);

        Assert.NotNull(result.RcsFiringThrusters);
        Assert.Equal(4, result.RcsFiringThrusters!.Length);
    }

    [Fact]
    public void Directional_capacity_uses_cross_product_formula()
    {
        // A single directional thruster at (1,0,0) pushing +Y.
        // Torque axis = cross((1,0,0), (0,1,0)) = (0,0,1). Capacity for roll = |1| * 1000 = 1000.
        var thruster = DirectionalThruster(new Vec3(1, 0, 0), Vec3.UnitY, 1000);

        var result = FlightControls.ControlTorque(
            RollCommand(10.0), AtRest, 1000, default, new[] { thruster }, rcsEnabled: true);

        // Roll capacity = 1000 N·m. Demand = 1000 * 10 / 0.25 = 40000, clamped to 1000.
        Assert.True(result.Torque.Z <= 1000 + 1e-6,
            $"torque {result.Torque.Z} should not exceed directional capacity 1000");
        Assert.True(result.Torque.Z > 0, "should produce some roll torque");
    }

    // ---- corpus reader counts --------------------------------------------------------------

    private static PartCatalogue? StockParts()
    {
        var dataDir = Periapsis.Data.Tests.KspCorpus.KspDataDirectory;
        if (dataDir == null)
            return null;
        var installRoot = System.IO.Path.GetDirectoryName(dataDir);
        var partsPath = System.IO.Path.Combine(installRoot!, "GameData", "Squad", "Parts");
        if (!System.IO.Directory.Exists(partsPath))
            return null;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(partsPath);
        return catalogue;
    }

    private static int PartsCarryingModules(PartCatalogue catalogue)
    {
        var n = 0;
        foreach (var def in catalogue.Parts)
        {
            foreach (var node in def.SourceNode.Nodes)
            {
                if (string.Equals(node.Name, ReactionWheelData.ModuleNodeName, StringComparison.Ordinal))
                {
                    n++;
                    break;
                }
            }
        }
        return n;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Reaction_wheel_reader_resolves_stock_parts()
    {
        var catalogue = StockParts();
        if (catalogue is null)
            return; // No reference install on this machine.

        var byName = ReactionWheelData.BuildByPartName(catalogue.Parts);
        var denominator = PartsCarryingModules(catalogue);

        Assert.True(
            byName.Count > 0,
            $"reaction-wheel reader resolved 0 of {denominator} parts carrying MODULE nodes "
            + $"({catalogue.Parts.Count} parts total)");

        foreach (var (name, torque) in byName)
            Assert.False(torque.IsZero, $"{name} matched ModuleReactionWheel but has no torque on any axis");

        // One vessel built from a single wheel-bearing part must get that part's capacity —
        // not the sum over every part in the game, which is what `Build(catalogue.Parts)` returned.
        if (byName.Count >= 2)
        {
            var first = byName.First();
            var one = ReactionWheelData.SumForParts(byName, new[] { first.Key });
            Assert.Equal(first.Value.Pitch, one.Pitch, 9);
            Assert.Equal(first.Value.Yaw, one.Yaw, 9);
            Assert.Equal(first.Value.Roll, one.Roll, 9);

            // And two of the same part get twice as much.
            var two = ReactionWheelData.SumForParts(byName, new[] { first.Key, first.Key });
            Assert.Equal(first.Value.Pitch * 2, two.Pitch, 9);
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Rcs_reader_resolves_stock_parts()
    {
        var catalogue = StockParts();
        if (catalogue is null)
            return;

        var byName = RcsData.BuildByPartName(catalogue.Parts);
        var denominator = PartsCarryingModules(catalogue);

        Assert.True(
            byName.Count > 0,
            $"RCS reader resolved 0 of {denominator} parts carrying MODULE nodes "
            + $"({catalogue.Parts.Count} parts total)");

        foreach (var (name, entry) in byName)
        {
            Assert.True(entry.ThrustNewtons > 0, $"{name} has non-positive RCS thrust");
            Assert.True(entry.VacuumIspSeconds > 0, $"{name} has non-positive RCS Isp");
            Assert.False(string.IsNullOrEmpty(entry.ResourceName));
        }
    }

    // ---- control authority saturation (plan 026) --------------------------------------------
    //
    // These are the properties whose absence let the defect 026 fixes survive review. Before 026
    // the outer hold loop clamped commanded rate to a flat 0.25 rad/s and the inner loop converted
    // rate error to torque as I × omega / 2.0 s, so the largest torque assist could ever ask for
    // was 0.125 × I. The integrator divides by I again, leaving a FIXED 0.125 rad/s² ceiling that
    // did not depend on the craft's torque at all: a stock pod used 5 % of its 5000 N·m of wheels,
    // and fitting stronger wheels changed the answer by exactly nothing.
    //
    // The reason it survived is worth stating, because it governs how these tests are written: the
    // tests around it computed the expected torque as I × omega / tau and compared it against the
    // controller's own I × omega / tau. That is a tautology, not a test. Everything below asserts
    // against a figure known INDEPENDENTLY of the controller — the part's declared capacity, a
    // ratio between two runs, or a sign — and never against a re-derivation of the gain product.

    /// <summary>Stock-Mk1-pod-scale fixture: the numbers 026's measurement table was taken on.</summary>
    private const double PodInertia = 2_000;

    /// <summary>The pod's declared per-axis wheel capacity in N·m. Asserted against directly.</summary>
    private const double PodWheelTorque = 5_000;

    private static readonly Quat FortyFiveDegreesOffAboutX =
        Quat.FromAxisAngle(Vec3.UnitX, 45.0 * System.Math.PI / 180.0);

    private static FlightControls.ControlTorqueResult HoldAt(
        double momentOfInertia,
        double wheelTorque,
        Quat hold,
        AttitudeState state,
        bool stabilityAssist = true) =>
        FlightControls.ControlTorque(
            new FlightControls(Throttle: 0, Attitude: state.Orientation),
            state,
            momentOfInertia,
            new ReactionWheelData.TorquePerAxis(wheelTorque, wheelTorque, wheelTorque),
            rcsThrusters: null,
            rcsEnabled: false,
            stabilityAssist: stabilityAssist,
            holdAttitude: hold);

    [Fact]
    public void Attitude_hold_can_reach_the_wheels_the_craft_actually_carries()
    {
        // 45 degrees off, at rest, on the declared capacity of a stock Mk1 pod's wheels. The
        // assertion is against 5000 N·m — the PART'S DECLARED FIGURE — and deliberately not against
        // any expression the controller also computes. Measured before 026: 250 N·m, 5 % of it.
        var result = HoldAt(PodInertia, PodWheelTorque, FortyFiveDegreesOffAboutX, AtRest);

        var share = System.Math.Abs(result.Torque.X) / PodWheelTorque;
        Assert.True(
            share > 0.5,
            $"attitude hold asked for {result.Torque.X:F0} N·m of the {PodWheelTorque:F0} N·m the " +
            $"craft carries ({share:P0}). The controller is discarding the craft's authority: " +
            "before 026 this figure was 5 %, and a flat angular-acceleration ceiling is the symptom.");
    }

    [Fact]
    public void Stronger_wheels_produce_more_torque_at_the_same_attitude_error()
    {
        // The whole bug expressed as one property. Same craft, same error, twice the wheels.
        // Before 026 these two numbers were bit-identical, because the demand never reached the
        // saturation comparison — the only place a craft's real capacity enters the result.
        var standard = HoldAt(PodInertia, PodWheelTorque, FortyFiveDegreesOffAboutX, AtRest);
        var doubled = HoldAt(PodInertia, PodWheelTorque * 2, FortyFiveDegreesOffAboutX, AtRest);

        Assert.True(
            System.Math.Abs(doubled.Torque.X) > System.Math.Abs(standard.Torque.X) * 1.05,
            $"doubling the wheels changed commanded torque from {standard.Torque.X:F1} to " +
            $"{doubled.Torque.X:F1} N·m. Equal figures mean the craft's capacity is not reaching " +
            "the result at all, which is the 026 defect exactly.");
    }

    [Fact]
    public void The_same_wheels_turn_a_heavier_craft_more_slowly()
    {
        // 021d's mass-awareness property, which 026 must not trade away to get the authority back.
        // Angular acceleration is the quantity the integrator actually applies, so that is what is
        // compared — comparing torque alone would pass on a controller that had lost the property.
        var light = HoldAt(PodInertia, PodWheelTorque, FortyFiveDegreesOffAboutX, AtRest);
        var heavy = HoldAt(PodInertia * 8, PodWheelTorque, FortyFiveDegreesOffAboutX, AtRest);

        var lightAlpha = System.Math.Abs(light.Torque.X) / PodInertia;
        var heavyAlpha = System.Math.Abs(heavy.Torque.X) / (PodInertia * 8);

        Assert.True(
            heavyAlpha < lightAlpha,
            $"an 8x heavier craft on the same wheels accelerated at {heavyAlpha:F4} rad/s² against " +
            $"the light craft's {lightAlpha:F4}. Equal figures mean mass has stopped mattering, " +
            "which is the on-rails rotation the whole 021 series exists to remove.");
    }

    [Fact]
    public void Attitude_hold_settles_without_a_limit_cycle()
    {
        // The plausible failure mode of making the loop stiff: a saturating controller chattering
        // around zero error, flipping the sign of its own torque every step forever. Hold for 60 s
        // of simulated time at the integrator's real substep and check both halves — that the error
        // actually settles, and that the settled state is quiet rather than a fast oscillation.
        const double dt = 0.05;                       // DemoFreePlaySession.PhysicsMaxStep
        const int steps = (int)(60.0 / dt);           // 60 s of simulated holding
        var hold = FortyFiveDegreesOffAboutX;
        var state = new AttitudeState(Quat.Identity, Vec3.Zero);

        var lastSign = 0;
        var alternations = 0;
        var settledAlternations = 0;

        for (var i = 0; i < steps; i++)
        {
            var result = HoldAt(PodInertia, PodWheelTorque, hold, state);
            state = AttitudeState.Integrate(state, result.Torque, PodInertia, dt);

            var sign = System.Math.Abs(result.Torque.X) < 1e-9 ? 0 : System.Math.Sign(result.Torque.X);
            if (sign != 0 && lastSign != 0 && sign != lastSign)
            {
                alternations++;
                if (i > steps / 2)
                    settledAlternations++;
            }
            if (sign != 0)
                lastSign = sign;
        }

        // Residual error after 60 s, as an angle: Quat.W is the cosine of the half-angle of the
        // remaining rotation, so the error angle is 2·acos(|W|).
        var residual = (state.Orientation.Inverse * hold).Normalized;
        var residualAngle = 2.0 * System.Math.Acos(System.Math.Min(1.0, System.Math.Abs(residual.W)));

        Assert.True(
            residualAngle < 1.0 * System.Math.PI / 180.0,
            $"60 s of holding left {residualAngle * 180.0 / System.Math.PI:F3} degrees of error; " +
            "the loop has not settled onto the attitude it was asked to hold.");

        // A converging loop may reverse a handful of times while damping out. A limit cycle
        // reverses on a large fraction of all steps, and keeps doing it long after it should be
        // settled — so the second half of the run is where the assertion bites.
        Assert.True(
            settledAlternations < 10,
            $"commanded torque reversed sign {settledAlternations} times in the last 30 s " +
            $"({alternations} times over the full 60 s). That is a limit cycle, not a hold.");
    }

    [Fact]
    public void A_weak_craft_brakes_onto_the_target_rather_than_sailing_past_it()
    {
        // The braking-distance limit exists so that authority and overshoot protection stop
        // fighting each other: a craft that cannot decelerate must not be allowed to build a rate
        // it cannot shed. Weak wheels, heavy craft, large error — the signed error must approach
        // zero and stay there, not cross it and come back from the other side.
        const double dt = 0.05;
        const double weakWheels = 200;
        const double heavyInertia = 20_000;
        var hold = Quat.FromAxisAngle(Vec3.UnitX, 90.0 * System.Math.PI / 180.0);
        var state = new AttitudeState(Quat.Identity, Vec3.Zero);

        var worstOvershoot = 0.0;   // most negative signed error seen, i.e. furthest past the target

        for (var i = 0; i < 4_000; i++)   // 200 s, long enough for a weak craft to arrive
        {
            var result = HoldAt(heavyInertia, weakWheels, hold, state);
            state = AttitudeState.Integrate(state, result.Torque, heavyInertia, dt);

            // Signed error about X: positive while still short of the target, negative once past it.
            var error = (state.Orientation.Inverse * hold).Normalized;
            var signedError = 2.0 * System.Math.Atan2(
                error.W < 0 ? -error.X : error.X,
                System.Math.Abs(error.W));
            if (signedError < worstOvershoot)
                worstOvershoot = signedError;
        }

        Assert.True(
            worstOvershoot > -2.0 * System.Math.PI / 180.0,
            $"the craft sailed {-worstOvershoot * 180.0 / System.Math.PI:F2} degrees past its hold " +
            "attitude before coming back. The braking limit is not bounding the commanded rate.");
    }

    [Fact]
    public void With_assist_off_an_uncommanded_axis_still_produces_exactly_zero_torque()
    {
        // 021d's deliberate property, and the one 026 must not weaken: with assist off the wheels
        // are not a permanently-engaged SAS, so an aerodynamic departure is free to build. Asserted
        // from a state that is BOTH off its hold attitude and already rotating — either condition
        // alone would pass against a controller that damps rate unconditionally.
        // The defect this covers: wheels acted as permanently-engaged SAS, so releasing the
        // controls mid-flip spent full capacity opposing the rotation and no aerodynamic departure
        // could ever build.
        var tumbling = new AttitudeState(Quat.Identity, new Vec3(0.4, -0.3, 0.2));

        // With no attitude hold asked for, the same toggle holds too.
        var noInput = new FlightControls(Throttle: 0, Attitude: Quat.Identity);
        var free = FlightControls.ControlTorque(
            noInput, new AttitudeState(Quat.Identity, new Vec3(0.5, 0, 0)), momentOfInertia: 80_000,
            new ReactionWheelData.TorquePerAxis(5000, 5000, 5000), null, rcsEnabled: false, stabilityAssist: false);
        Assert.Equal(0, free.Torque.Magnitude);

        var off = HoldAt(PodInertia, PodWheelTorque, FortyFiveDegreesOffAboutX, tumbling,
            stabilityAssist: false);

        Assert.Equal(0.0, off.Torque.Magnitude, 12);
        Assert.Equal(0.0, off.RcsPropellantMassFlowKgPerSec, 12);

        // And the same state with assist ON must produce something, or the assertion above proves
        // nothing about the toggle — only that this fixture happens to be quiet.
        var on = HoldAt(PodInertia, PodWheelTorque, FortyFiveDegreesOffAboutX, tumbling);
        Assert.True(on.Torque.Magnitude > 1e-6, "assist on produced no torque either");
    }

    // ---- capacity-resolution seam (plan 023b) ----
    //
    // The hold modes in 023b command large mixed-axis slews with full roll, and a real craft's
    // roll capacity differs sharply from pitch and yaw. The capacity-resolution weighting (026)
    // squares each axis's component in the error direction to resolve per-axis capacities onto
    // the error axis. These tests run an anisotropic fixture through the mixed-axis scenarios
    // the hold modes create, asserted against per-axis capacity figures known independently.

    [Fact]
    public void Roll_capacity_does_not_leak_into_pure_pitch_slew()
    {
        // A craft with strong roll and weak pitch commands the *same* torque as one with that weak
        // pitch and zero roll. The square-weighting must give zero weight to the off-axis roll.
        const double weakPitch = 200;
        const double strongRoll = 5000;
        const double zeroRoll = 0;

        var weakPitchStrongRoll = new ReactionWheelData.TorquePerAxis(weakPitch, weakPitch, strongRoll);
        var weakPitchZeroRoll = new ReactionWheelData.TorquePerAxis(weakPitch, weakPitch, zeroRoll);

        var hold = Quat.FromAxisAngle(Vec3.UnitX, 45 * System.Math.PI / 180);

        // Create explicit fixtures with different per-axis capacities.
        var strongRollResult = FlightControls.ControlTorque(
            new FlightControls(Throttle: 0, Attitude: AtRest.Orientation),
            AtRest,
            PodInertia,
            weakPitchStrongRoll,
            rcsThrusters: null,
            rcsEnabled: false,
            stabilityAssist: true,
            holdAttitude: hold);

        var zeroRollResult = FlightControls.ControlTorque(
            new FlightControls(Throttle: 0, Attitude: AtRest.Orientation),
            AtRest,
            PodInertia,
            weakPitchZeroRoll,
            rcsThrusters: null,
            rcsEnabled: false,
            stabilityAssist: true,
            holdAttitude: hold);

        // X-axis torque (pitch) should be the same; roll capacity should not increase it.
        Assert.True(
            System.Math.Abs(strongRollResult.Torque.X - zeroRollResult.Torque.X) < 1.0,
            $"pitch torque leaked roll capacity: strong-roll {strongRollResult.Torque.X:F1} vs " +
            $"zero-roll {zeroRollResult.Torque.X:F1}");
    }

    [Fact]
    public void Mixed_axis_error_settles_without_overshoot_on_weak_axis()
    {
        // A 45° mixed pitch-and-roll error on an anisotropic craft (weak pitch, strong roll) settles
        // without the weak axis overshooting (error crossing zero).
        const double dt = 0.05;
        const double weakPitch = 200;
        const double strongRoll = 5000;
        var holdAngle = Quat.FromAxisAngle(Vec3.UnitX, 45.0 * System.Math.PI / 180.0) *
                        Quat.FromAxisAngle(Vec3.UnitZ, 45.0 * System.Math.PI / 180.0);
        var state = new AttitudeState(Quat.Identity, Vec3.Zero);
        var wheels = new ReactionWheelData.TorquePerAxis(weakPitch, weakPitch, strongRoll);

        var pitchOvershoot = 0.0;   // Most negative (past target) signed pitch error seen

        for (var i = 0; i < 1_200; i++)   // 60 s
        {
            var result = FlightControls.ControlTorque(
                new FlightControls(Throttle: 0, Attitude: state.Orientation),
                state,
                PodInertia,
                wheels,
                rcsThrusters: null,
                rcsEnabled: false,
                stabilityAssist: true,
                holdAttitude: holdAngle);
            state = AttitudeState.Integrate(state, result.Torque, PodInertia, dt);

            // Signed pitch error: positive before target, negative after.
            var error = (state.Orientation.Inverse * holdAngle).Normalized;
            var signedPitch = 2.0 * System.Math.Atan2(error.X, System.Math.Abs(error.W));
            if (signedPitch < pitchOvershoot)
                pitchOvershoot = signedPitch;
        }

        Assert.True(
            pitchOvershoot > -5.0 * System.Math.PI / 180.0,
            $"weak pitch axis overshot by {-pitchOvershoot * 180.0 / System.Math.PI:F2}° " +
            "(capacity weighting is not protecting weak axes)");
    }

    // ---- NEGATIVE RESULT: the capacity-resolution weighting is not observable from outside -------
    //
    // 023b's Verification table asked for a fourth property here: "resolved capacity for any error
    // direction lies between the smallest and largest per-axis capacity", asserted against the
    // fixture's declared figures. It cannot be written against the public API, and the reason is
    // worth recording so the next person does not spend the afternoon rediscovering it.
    //
    // ControlTorque exposes the commanded TORQUE. The square-weighted resolution governs the
    // commanded RATE, one loop further in, and between the two sits the per-axis clamp. That clamp
    // is a CUBE, not a sphere, so a craft with equal capacity C about all three axes genuinely
    // produces C*sqrt(3) about its body diagonal. Both observables anyone reaches for first are
    // dominated by that factor rather than by the weighting:
    //
    //   * Torque magnitude. Isotropic craft, same 45-degree error: 2000 N.m about X, 3464 N.m about
    //     the diagonal. Exactly C*sqrt(3), and correct — the craft really can push that hard that
    //     way. An equality assertion here fails against correct code.
    //   * Settle time. Isotropic, weak (200 N.m) and heavy (20,000 kg.m2), 90-degree error: 445
    //     steps about X against 398 about the diagonal, ratio 0.894. The diagonal arrives sooner
    //     because the clamp lets it accelerate at 346/20000 rather than 200/20000, while the
    //     conservative resolution had promised only the latter.
    //
    // The regime where the weighting WOULD be visible — braking term binding, inner loop tracking
    // the commanded rate rather than saturating — does not exist. Braking binds only while
    // capacity/inertia is below roughly 0.1-0.4 (angle-dependent); the inner loop is unsaturated
    // only above 17-100. The two bands are four to five orders of magnitude apart at every error
    // angle, because DefaultResponseTimeSeconds = 0.25 s is far stiffer than anything the braking
    // limit hands it. So the commanded rate is always clamp-limited before it reaches the
    // integrator, and the resolution's contribution never survives to an observable.
    //
    // What that leaves, and what the two tests above actually pin: no off-axis leak on a
    // single-axis error, and the right ORDERING between strong-axis, mixed and weak-axis slews.
    // Both discriminate against a weighting that sums capacities or takes their minimum. Neither
    // distinguishes the square weights from raw dot products — nothing reachable from here does.
    // Verifying that distinction needs the resolution made visible on purpose (returning alphaMax
    // on ControlTorqueResult, say), which is a change to production code for a test's benefit and
    // was not worth making unprompted. Flagged in 023b's Verification table instead.


    [Fact]
    public void A_slew_about_a_strong_axis_arrives_sooner_than_about_a_weak_one()
    {
        // The behavioural half of the same property, on an ANISOTROPIC craft: the resolution must
        // actually track which axis the error is about. Asserted as an ordering between three runs,
        // which is independent of how the capacity is combined.
        const double dt = 0.05;
        const double weak = 200;
        const double strong = 5_000;
        var wheels = new ReactionWheelData.TorquePerAxis(weak, weak, strong);
        var angle = 45.0 * System.Math.PI / 180.0;

        var aboutWeakPitch = StepsToSettle(wheels, Quat.FromAxisAngle(Vec3.UnitX, angle), dt);
        var aboutStrongRoll = StepsToSettle(wheels, Quat.FromAxisAngle(Vec3.UnitZ, angle), dt);
        var aboutMixed = StepsToSettle(wheels, Quat.FromAxisAngle(new Vec3(1, 0, 1), angle), dt);

        Assert.True(
            aboutStrongRoll < aboutMixed && aboutMixed < aboutWeakPitch,
            $"settle times were roll {aboutStrongRoll}, mixed {aboutMixed}, pitch {aboutWeakPitch} " +
            "steps. The mixed-axis slew must fall between the two single-axis ones: outside that " +
            "band, the error axis is not selecting the capacity that brakes it.");
    }

    /// <summary>
    /// Steps for a hold to bring the attitude error within 1 degree, capped so a craft that never
    /// arrives returns the cap rather than looping forever.
    /// </summary>
    private static int StepsToSettle(
        ReactionWheelData.TorquePerAxis wheels,
        Quat hold,
        double dt,
        double momentOfInertia = PodInertia,
        int maxSteps = 20_000)
    {
        var state = new AttitudeState(Quat.Identity, Vec3.Zero);
        var tolerance = 1.0 * System.Math.PI / 180.0;

        for (var i = 0; i < maxSteps; i++)
        {
            var result = FlightControls.ControlTorque(
                new FlightControls(Throttle: 0, Attitude: state.Orientation),
                state,
                momentOfInertia,
                wheels,
                rcsThrusters: null,
                rcsEnabled: false,
                stabilityAssist: true,
                holdAttitude: hold);
            state = AttitudeState.Integrate(state, result.Torque, momentOfInertia, dt);

            var error = (state.Orientation.Inverse * hold).Normalized;
            var errorAngle = 2.0 * System.Math.Acos(System.Math.Min(1.0, System.Math.Abs(error.W)));
            if (errorAngle < tolerance)
                return i;
        }

        return maxSteps;
    }

    [Fact]
    public void Mixed_axis_holds_settle_without_limit_cycle()
    {
        // A large mixed-axis error (45° pitch + roll) on an anisotropic craft (weak pitch, strong
        // roll) settles in 60 s without the torque alternating sign in the settled state. This is
        // the same test as the existing limit-cycle property, but on a mixed axis and anisotropic
        // capacity — the hold modes create scenarios the existing tests never saw.
        const double dt = 0.05;
        const double steps = 1_200;  // 60 s
        const double weakPitch = 200;
        const double strongRoll = 5000;

        var hold = Quat.FromAxisAngle(Vec3.UnitX, 45.0 * System.Math.PI / 180.0) *
                   Quat.FromAxisAngle(Vec3.UnitZ, 45.0 * System.Math.PI / 180.0);
        var state = new AttitudeState(Quat.Identity, Vec3.Zero);
        var wheels = new ReactionWheelData.TorquePerAxis(weakPitch, weakPitch, strongRoll);

        var lastSign = 0;
        var alternations = 0;
        var settledAlternations = 0;

        for (var i = 0; i < steps; i++)
        {
            var result = FlightControls.ControlTorque(
                new FlightControls(Throttle: 0, Attitude: state.Orientation),
                state,
                PodInertia,
                wheels,
                rcsThrusters: null,
                rcsEnabled: false,
                stabilityAssist: true,
                holdAttitude: hold);

            state = AttitudeState.Integrate(state, result.Torque, PodInertia, dt);

            var mag = result.Torque.Magnitude;
            var sign = mag < 1e-9 ? 0 : System.Math.Sign(result.Torque.X + result.Torque.Z);
            if (sign != 0 && lastSign != 0 && sign != lastSign)
            {
                alternations++;
                if (i > steps / 2)
                    settledAlternations++;
            }
            if (sign != 0)
                lastSign = sign;
        }

        Assert.True(
            settledAlternations < 10,
            $"commanded torque reversed sign {settledAlternations} times in the last 30 s " +
            "({alternations} over 60 s). That is a limit cycle on a mixed axis.");
    }
}
