// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1618: the joint stress sweep on hand-made craft with known answers (no install).</summary>
public class JointStressSolverTests
{
    private static CraftAssemblyPart Part(string id, string? parent, Vec3 at, double kg, string? strutTo = null) =>
        new(id, "p", new Pose(at, Quat.Identity), kg, ParentInstanceId: parent, StrutTargetInstanceId: strutTo);

    private static (StressTopology Topology, StressFrame Frame) Setup(IReadOnlyList<CraftAssemblyPart> parts, double limitForce = 1000.0, double limitMoment = 1000.0)
    {
        var topology = StressTopology.Build(parts, (_, _, _) => (limitForce, limitMoment));
        var frame = new StressFrame();
        frame.Resize(parts.Count);
        var mass = 0.0;
        var com = Vec3.Zero;
        foreach (var p in parts)
        {
            mass += p.MassKg!.Value;
            com += p.LocalPose.Position * p.MassKg!.Value;
        }
        com /= mass;
        for (var i = 0; i < parts.Count; i++)
        {
            frame.Mass[i] = parts[i].MassKg!.Value;
            frame.Position[i] = parts[i].LocalPose.Position - com;
        }
        return (topology, frame);
    }

    private static void Push(StressFrame frame, int i, Vec3 force)
    {
        frame.Force[i] += force;
        frame.Torque[i] += Vec3.Cross(frame.Position[i], force);
    }

    [Fact]
    public void A_lateral_force_on_the_tip_gives_the_shear_and_moment_of_the_beam()
    {
        // Two 100 kg parts 2 m apart; 100 N sideways on the child. The craft accelerates at 0.5 m/s^2, so the child's mass takes 50 N of the push and the joint the other 50 N,
        // at an arm of 1 m (the joint is midway): 50 N shear, 50 N m bending.
        var parts = new[] { Part("root", null, new Vec3(0, 0, 0), 100), Part("tip", "root", new Vec3(0, 2, 0), 100) };
        var (topology, frame) = Setup(parts);
        Push(frame, 1, new Vec3(100, 0, 0));
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);
        var expected = System.Math.Sqrt(0.05 * 0.05 + 0.05 * 0.05);
        Assert.True(System.Math.Abs(result.Ratio[1] - expected) < 1e-12, $"ratio {result.Ratio[1]}");
        Assert.True(System.Math.Abs(result.WorstForce - 50.0) < 1e-9);
        Assert.True(System.Math.Abs(result.WorstMoment - 50.0) < 1e-9);
    }

    [Fact]
    public void A_craft_with_no_external_force_carries_no_load()
    {
        var parts = new[] { Part("a", null, Vec3.Zero, 500), Part("b", "a", new Vec3(0, 1.5, 0), 200), Part("c", "b", new Vec3(1, 1.5, 0), 50) };
        var (topology, frame) = Setup(parts);
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);
        Assert.True(result.WorstRatio < 1e-15);
    }

    [Fact]
    public void A_uniform_push_through_the_centre_loads_only_by_where_the_mass_is()
    {
        // Thrust on the root of a two-part stack pushes the child: compression = the child's share of the thrust.
        var parts = new[] { Part("engine", null, Vec3.Zero, 300), Part("tank", "engine", new Vec3(0, 2, 0), 700) };
        var (topology, frame) = Setup(parts, limitForce: 10_000);
        Push(frame, 0, new Vec3(0, 10_000, 0));
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);
        // 7,000 N of compression; compression is held twice as well; the push is along the joint, so there is no moment about the joint.
        Assert.True(System.Math.Abs(result.Ratio[1] - 7000.0 / (2 * 10_000)) < 1e-12, $"ratio {result.Ratio[1]}");
    }

    [Fact]
    public void A_spinning_craft_pulls_its_tip_outward_with_m_omega_squared_r()
    {
        var parts = new[] { Part("hub", null, Vec3.Zero, 1e9), Part("tip", "hub", new Vec3(0, 4, 0), 10) };
        var (topology, frame) = Setup(parts, limitForce: 1000);
        frame.Omega = new Vec3(0, 0, 2); // 2 rad/s about z; the tip sits 4 m out
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);
        // 10 kg * 4 rad^2/s^2 * 4 m = 160 N of tension along the arm.
        Assert.True(System.Math.Abs(result.WorstForce - 160.0) < 1e-3, $"force {result.WorstForce}");
    }

    [Fact]
    public void A_strut_across_the_joint_halves_its_load()
    {
        var plain = new[] { Part("root", null, Vec3.Zero, 100), Part("tip", "root", new Vec3(0, 2, 0), 100), Part("strut", "root", new Vec3(0.5, 0, 0), 0.0001) };
        var strutted = new[] { Part("root", null, Vec3.Zero, 100), Part("tip", "root", new Vec3(0, 2, 0), 100), Part("strut", "root", new Vec3(0.5, 0, 0), 0.0001, strutTo: "tip") };
        double Ratio(CraftAssemblyPart[] parts)
        {
            var (topology, frame) = Setup(parts);
            Push(frame, 1, new Vec3(100, 0, 0));
            var result = new StressResult();
            JointStressSolver.Solve(topology, frame, result);
            return result.Ratio[1];
        }
        Assert.True(System.Math.Abs(Ratio(strutted) - Ratio(plain) / 2) < 1e-9);
    }

    [Fact]
    public void A_joint_breaks_only_after_three_ticks_over_its_limit()
    {
        var parts = new[] { Part("root", null, Vec3.Zero, 100), Part("tip", "root", new Vec3(0, 2, 0), 100) };
        var (topology, frame) = Setup(parts, limitForce: 10, limitMoment: 10);
        Push(frame, 1, new Vec3(1000, 0, 0));
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);
        Assert.Equal(0, result.BreakCount);
        JointStressSolver.Solve(topology, frame, result);
        Assert.Equal(0, result.BreakCount);
        JointStressSolver.Solve(topology, frame, result);
        Assert.Equal(1, result.BreakCount);
        Assert.Equal(1, result.Breaks[0]);
    }

    [Fact]
    public void A_tick_under_the_limit_starts_the_count_over()
    {
        var parts = new[] { Part("root", null, Vec3.Zero, 100), Part("tip", "root", new Vec3(0, 2, 0), 100) };
        var (topology, frame) = Setup(parts, limitForce: 10, limitMoment: 10);
        var result = new StressResult();
        Push(frame, 1, new Vec3(1000, 0, 0));
        JointStressSolver.Solve(topology, frame, result);
        JointStressSolver.Solve(topology, frame, result);
        frame.Strength = 1000; // a tick well under the limit
        JointStressSolver.Solve(topology, frame, result);
        frame.Strength = 1;
        JointStressSolver.Solve(topology, frame, result);
        JointStressSolver.Solve(topology, frame, result);
        Assert.Equal(0, result.BreakCount);
    }

    [Fact]
    public void The_threaded_and_inline_runs_are_the_same_to_the_bit()
    {
        var rng = new System.Random(1618);
        var parts = new List<CraftAssemblyPart> { Part("p0", null, Vec3.Zero, 500) };
        for (var i = 1; i < 601; i++)
            parts.Add(Part("p" + i, "p" + rng.Next(i), new Vec3(rng.NextDouble() * 10, rng.NextDouble() * 30, rng.NextDouble() * 10), 10 + rng.NextDouble() * 900));
        var (topology, frame) = Setup(parts, 1e5, 1e5);
        for (var i = 0; i < parts.Count; i++)
            Push(frame, i, new Vec3(rng.NextDouble() - 0.5, rng.NextDouble(), rng.NextDouble() - 0.5) * 2000);
        frame.Omega = new Vec3(0.1, 0.2, -0.05);
        frame.Alpha = new Vec3(0.3, -0.1, 0.2);
        var inline = new StressResult();
        var threaded = new StressResult();
        new TickWorker(() => JointStressSolver.Solve(topology, frame, inline), threaded: false).Start();
        var worker = new TickWorker(() => JointStressSolver.Solve(topology, frame, threaded), threaded: true);
        worker.Start();
        worker.Join();
        for (var i = 0; i < parts.Count; i++)
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(inline.Ratio[i]), System.BitConverter.DoubleToInt64Bits(threaded.Ratio[i]));
    }

    [Fact]
    public void The_sweep_allocates_nothing()
    {
        var parts = new List<CraftAssemblyPart> { Part("p0", null, Vec3.Zero, 500) };
        for (var i = 1; i < 601; i++)
            parts.Add(Part("p" + i, "p" + (i - 1), new Vec3(0, i, 0), 100));
        var (topology, frame) = Setup(parts, 1e5, 1e5);
        Push(frame, 600, new Vec3(10, 0, 0));
        var result = new StressResult();
        var worker = new TickWorker(() => JointStressSolver.Solve(topology, frame, result), threaded: false);
        worker.Start();
        worker.Join();
        // Plan 2218: the least of three rounds of 100 sweeps. A sweep that allocates does so in every round; one round in a parallel run once
        // counted 1,784 bytes that were not the sweep's (the runtime swapping in the optimised code mid-loop is the likely source).
        var least = long.MaxValue;
        for (var round = 0; round < 3 && least != 0; round++)
        {
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            for (var k = 0; k < 100; k++)
            {
                worker.Start();
                worker.Join();
            }
            least = System.Math.Min(least, System.GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, least);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var k = 0; k < 1000; k++)
            JointStressSolver.Solve(topology, frame, result);
        _out.WriteLine($"sweep of 601 parts: {watch.Elapsed.TotalMilliseconds:F1} us mean (1,000 runs)");
    }

    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public JointStressSolverTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    /// <summary>Plan 2093: a stack rooted at its top (a probe core), the engine at the bottom: every joint has the engine's side beyond it.</summary>
    private static CraftAssemblyPart[] TopRootedStack() => new[]
    {
        Part("core", null, new Vec3(0, 12, 0), 1_000),
        Part("wheel", "core", new Vec3(0, 11, 0), 500),
        Part("upperTank", "wheel", new Vec3(0, 8, 0), 9_000),
        Part("lowerTank", "upperTank", new Vec3(0, 3, 0), 60_000),
        Part("engine", "lowerTank", new Vec3(0, 0, 0), 6_000),
        Part("boosterLeft", "lowerTank", new Vec3(2.5, 2, 0), 30_000),
        Part("boosterRight", "lowerTank", new Vec3(-2.5, 2, 0), 30_000),
        Part("rcs", "upperTank", new Vec3(0, 9, 0), 50),
    };

    [Fact]
    public void A_frame_that_derives_its_rotation_leaves_nothing_at_the_root()
    {
        // Thrust along the stack with the nozzle turned (a side force at the engine), a reaction wheel's moment on the wheel part, an RCS jet on its part, a spin.
        var (topology, frame) = Setup(TopRootedStack(), 1e7, 1e7);
        Push(frame, 4, new Vec3(120_000, 2_000_000, -40_000));
        frame.Torque[1] += new Vec3(15_000, -5_000, 20_000);
        Push(frame, 7, new Vec3(0, 0, 1_000));
        frame.Omega = new Vec3(0.05, 0.02, -0.08);
        frame.DeriveAlpha = true;
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);
        // The loads are of the order of 1e6 N and 1e7 N m: what is left is rounding.
        Assert.True(result.RootForce.Magnitude < 1e-6, $"force left at the root {result.RootForce.Magnitude:E2} N");
        Assert.True(result.RootMoment.Magnitude < 1e-5, $"moment left at the root {result.RootMoment.Magnitude:E2} N m");
        Assert.True(result.Alpha.Magnitude > 0.01, "the loads turn the craft");

        // The same loads with the rotation stated as zero (the old way of a frame that lacks its cause) leave the whole moment at the root.
        frame.DeriveAlpha = false;
        frame.Alpha = Vec3.Zero;
        JointStressSolver.Solve(topology, frame, result);
        Assert.True(result.RootMoment.Magnitude > 1e5);
    }

    [Fact]
    public void A_gimbal_turn_loads_a_joint_with_what_is_above_it_not_with_the_whole_craft()
    {
        // A side force at the engine only (a deflected nozzle). The joint below the core holds the core on: it carries the core's mass at the core's acceleration
        // and nothing else, although the solver sums the engine's side of the joint (the root is at the top).
        var parts = TopRootedStack();
        var (topology, frame) = Setup(parts, limitForce: 1.0, limitMoment: 1e30);
        const double side = 300_000;
        Push(frame, 4, new Vec3(side, 0, 0));
        frame.DeriveAlpha = true;
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);

        // The rotation by hand: point masses about the centre of mass plus each part's own inertia, the moment of the side force about the centre of mass.
        var total = 0.0;
        var inertiaZ = 0.0;
        for (var i = 0; i < parts.Length; i++)
        {
            total += frame.Mass[i];
            var r = frame.Position[i];
            inertiaZ += frame.Mass[i] * (r.X * r.X + r.Y * r.Y + JointStressSolver.OwnGyrationRadiusSquared);
        }
        Assert.True(System.Math.Abs(result.Alpha.X) < 1e-9 && System.Math.Abs(result.Alpha.Y) < 1e-9, "a force in the plane turns the craft about z only");
        var coreAcceleration = new Vec3(side / total, 0, 0) + Vec3.Cross(result.Alpha, frame.Position[0]);
        var expected = frame.Mass[0] * coreAcceleration.Magnitude;
        // Joint 1 is the wheel on the core. With a force limit of 1 N and no moment limit its ratio is the force through it, N (the core's acceleration is sideways: shear).
        Assert.True(System.Math.Abs(result.Ratio[1] - expected) < 1e-6 * expected, $"joint force {result.Ratio[1]:F3} N, the core alone needs {expected:F3} N");

        // The moment the same joint carries is the core's, not the craft's: against the craft's whole inertia times the rotation it is a small share.
        (topology, frame) = Setup(parts, limitForce: 1e30, limitMoment: 1.0);
        Push(frame, 4, new Vec3(side, 0, 0));
        frame.DeriveAlpha = true;
        JointStressSolver.Solve(topology, frame, result);
        var wholeCraft = inertiaZ * System.Math.Abs(result.Alpha.Z);
        Assert.True(result.Ratio[1] < 0.02 * wholeCraft, $"joint moment {result.Ratio[1]:F0} N m against the craft's inertia times alpha {wholeCraft:F0} N m");

        // The frame of before plan 2093: the same rotation charged with the side force left out. The joint then carries the craft's inertia.
        System.Array.Clear(frame.Force, 0, parts.Length);
        System.Array.Clear(frame.Torque, 0, parts.Length);
        frame.DeriveAlpha = false;
        frame.Alpha = result.Alpha;
        var phantom = new StressResult();
        JointStressSolver.Solve(topology, frame, phantom);
        Assert.True(phantom.Ratio[1] > 0.5 * wholeCraft, $"without the cause in the frame the joint carried {phantom.Ratio[1]:F0} N m");
    }

    [Fact]
    public void A_roll_torque_on_a_straight_stack_has_an_answer()
    {
        // Every part on the axis: as points they have no inertia about it. Each part's own inertia gives the roll its acceleration, and nothing is left at the root.
        var parts = new[] { Part("a", null, new Vec3(0, 4, 0), 1_000), Part("b", "a", new Vec3(0, 2, 0), 3_000), Part("c", "b", new Vec3(0, 0, 0), 2_000) };
        var (topology, frame) = Setup(parts, 1e6, 1e6);
        frame.Torque[0] += new Vec3(0, 600, 0);
        frame.DeriveAlpha = true;
        var result = new StressResult();
        JointStressSolver.Solve(topology, frame, result);
        var expected = 600.0 / (6_000 * JointStressSolver.OwnGyrationRadiusSquared);
        Assert.True(System.Math.Abs(result.Alpha.Y - expected) < 1e-9, $"alpha {result.Alpha.Y}");
        Assert.True(result.RootMoment.Magnitude < 1e-9);
        // The joint under the wheel part passes on the torque the two parts below need: 5,000 of the 6,000 kg.
        Assert.True(System.Math.Abs(result.Ratio[1] - 500.0 / 1e6) < 1e-12, $"ratio {result.Ratio[1]}");
    }

    [Fact]
    public void The_bend_is_zero_in_normal_flight_and_a_few_degrees_at_the_limit()
    {
        Assert.Equal(0.0, Periapsis.Sim.Presentation.DemoFreePlaySession.BendAngle(0.5));
        Assert.Equal(0.0, Periapsis.Sim.Presentation.DemoFreePlaySession.BendAngle(0.65));
        Assert.True(Periapsis.Sim.Presentation.DemoFreePlaySession.BendAngle(0.8) > 0);
        var atLimit = Periapsis.Sim.Presentation.DemoFreePlaySession.BendAngle(1.0) * 180 / System.Math.PI;
        Assert.True(atLimit > 1 && atLimit <= 3, $"{atLimit} deg");
        Assert.Equal(Periapsis.Sim.Presentation.DemoFreePlaySession.BendAngle(1.0), Periapsis.Sim.Presentation.DemoFreePlaySession.BendAngle(2.0));
    }
}
