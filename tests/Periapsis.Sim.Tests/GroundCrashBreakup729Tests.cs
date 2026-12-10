// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using System.Linq;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 729 phase 1: a ground crash breaks the craft apart. The pure parts (joint load, the split's velocities, which piece is controlled) run on toy data; the acceptance cases
/// fly the stock plane (Aeris 4A, as it spawns on the runway, gear down) into flat ground at 150 m/s with the session's own steps and need the install (they return early without
/// one, as the other install-backed tests do). Fixture per AGENTS.md: a runway spawn on a rotating body, the install's physics config, real fuel.
/// </summary>
public class GroundCrashBreakup729Tests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;
    private readonly ITestOutputHelper _out;

    public GroundCrashBreakup729Tests(ITestOutputHelper output) => _out = output;

    // ---- pure: ImpactJointLoad ---------------------------------------------------------------------------------------------------------------------

    private static CraftAssemblyPart Part(string id, string name, double massKg, string? parent) =>
        new(id, name, new Pose(Vec3.Zero, Quat.Identity), massKg, ParentInstanceId: parent);

    private static IReadOnlyList<CraftAssemblyPart> Chain() => new[]
    {
        Part("root", "cockpit", 1000, null),
        Part("mid", "tank", 2000, "root"),
        Part("tail", "engine", 500, "mid"),
    };

    private static double? Limits(string name) => name switch { "tank" => 200.0, "engine" => 50.0, _ => null };

    [Fact]
    public void A_joint_under_its_limit_holds_and_one_over_it_breaks()
    {
        // The engine is stopped by the ground; the tank and the cockpit hang on it. The joint root-mid carries the cockpit (1000 kg), mid-tail the tank and cockpit (3000 kg).
        // Limit of the mid part: 200 kN x 50 x 0.02 s = 200 kN s; of the engine: 50 kN x 50 x 0.02 = 50 kN s. The change of speed is 1.2 x the closing speed.
        var slow = ImpactJointLoad.Find(Chain(), new HashSet<string>(), new[] { "tail" }, 10.0, Limits, 50.0);
        Assert.Empty(slow); // 3000 kg x 12 m/s = 36 kN s < 50
        var fast = ImpactJointLoad.Find(Chain(), new HashSet<string>(), new[] { "tail" }, 30.0, Limits, 50.0);
        // 3000 x 36 = 108 kN s > the engine's 50; the cockpit's joint carries 1000 x 36 = 36 kN s < the tank's 200.
        var broken = Assert.Single(fast);
        Assert.Equal("tail", broken.ChildPartId);
        Assert.True(broken.LoadNewtonSeconds > broken.LimitNewtonSeconds);
    }

    [Fact]
    public void A_part_with_no_limit_takes_the_default_tied_to_its_mass()
    {
        Assert.Equal(ImpactJointLoad.MinimumDefaultLimitKilonewtons, ImpactJointLoad.DefaultLimitKilonewtons(100), 9);
        Assert.Equal(40.0 * 5.0, ImpactJointLoad.DefaultLimitKilonewtons(5000), 9);
        // The cockpit has no key: a joint of a part with no limit is judged with the default (mid-root: the tank has its own limit, the engine its own; test the root's child).
        var parts = new[] { Part("a", "x", 100, null), Part("b", "x", 100, "a") };
        var none = ImpactJointLoad.Find(parts, new HashSet<string>(), new[] { "a" }, 1.0, _ => null, 50.0);
        Assert.Empty(none); // 100 kg x 1.2 m/s is nothing against the default 20 kN x 50 x 0.02
        var huge = ImpactJointLoad.Find(parts, new HashSet<string>(), new[] { "a" }, 5000.0, _ => null, 50.0);
        Assert.Single(huge);
    }

    [Fact]
    public void A_side_held_by_the_ground_at_both_ends_carries_nothing_and_no_contact_judges_no_joint()
    {
        var both = ImpactJointLoad.Find(Chain(), new HashSet<string>(), new[] { "root", "tail" }, 200.0, Limits, 50.0);
        Assert.Empty(both);
        var none = ImpactJointLoad.Find(Chain(), new HashSet<string>(), null, 200.0, Limits, 50.0);
        Assert.Empty(none);
        var still = ImpactJointLoad.Find(Chain(), new HashSet<string>(), new[] { "tail" }, 0.0, Limits, 50.0);
        Assert.Empty(still);
    }

    [Fact]
    public void Destroyed_parts_are_gone_from_the_walk_and_a_loose_piece_loads_no_joint()
    {
        // The tank is destroyed: the cockpit is loose (nothing of it touches the ground) and the engine is a piece of its own; no surviving joint is left to judge.
        var result = ImpactJointLoad.Find(Chain(), new HashSet<string> { "mid" }, new[] { "tail" }, 300.0, Limits, 50.0);
        Assert.Empty(result);
    }

    [Fact]
    public void The_stopping_layer_is_reported_by_the_cascade()
    {
        var spheres = new[]
        {
            new CollisionSphere(new Vec3(0, 0, 0), 0.3, "weak"),
            new CollisionSphere(new Vec3(0, 1, 0), 0.3, "strong"),
        };
        var tolerance = new Dictionary<string, double>(StringComparer.Ordinal) { ["weak"] = 5.0, ["strong"] = 50.0 };
        var result = ImpactResolution.Resolve(spheres, new Vec3(0, -20, 0), Vec3.Zero, new Vec3(0, 1, 0), tolerance);
        Assert.Equal(ImpactVerdict.Partial, result.Verdict);
        Assert.Equal("weak", Assert.Single(result.Destroyed).PartInstanceId);
        Assert.Equal("strong", Assert.Single(result.StoppingPartIds!));
        var total = ImpactResolution.Resolve(spheres, new Vec3(0, -80, 0), Vec3.Zero, new Vec3(0, 1, 0), tolerance);
        Assert.Equal(ImpactVerdict.Total, total.Verdict);
        Assert.Null(total.StoppingPartIds);
    }

    // ---- the split: velocity, momentum, severed joints, the controlled piece ---------------------------------------------------------------------------

    private static SimWorld MakeWorld(out RailsVessel rails)
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        rails = new RailsVessel(2, new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, "TestVessel");
        return world;
    }

    private static CraftAssemblyPart At(string id, double y, double massKg, string? parent, string name = "p") =>
        new(id, name, new Pose(new Vec3(0, y, 0), Quat.Identity), massKg, ParentInstanceId: parent);

    [Fact]
    public void A_severed_joint_splits_the_vessel_and_destroys_nothing()
    {
        var world = MakeWorld(out var rails);
        var parts = new[] { At("pod", 4, 800, null), At("tank", 2, 1200, "pod"), At("eng", 0, 500, "tank") };
        world.AddVessel(rails, new ResourceInventory(2500), parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        var dry = new Dictionary<string, double> { ["pod"] = 800, ["tank"] = 1200, ["eng"] = 500 };

        var pieces = world.RemoveParts(0, Array.Empty<string>(), dry, new[] { "tank" });

        Assert.Equal(1, pieces);
        Assert.Equal(2, world.Vessels.Count);
        Assert.Single(world.Vessels[0].AssemblyParts!); // the pod
        Assert.Equal(2, world.Vessels[1].AssemblyParts!.Count); // tank and engine
        Assert.Contains(world.Vessels[1].AssemblyParts!, p => p.PartInstanceId == "tank");
    }

    [Fact]
    public void Pieces_keep_the_vessels_momentum_and_move_with_omega_cross_r()
    {
        var world = MakeWorld(out var rails);
        var parts = new[] { At("pod", 4, 800, null), At("tank", 2, 1200, "pod"), At("eng", 0, 500, "tank") };
        world.AddVessel(rails, new ResourceInventory(2500), parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        var dry = new Dictionary<string, double> { ["pod"] = 800, ["tank"] = 1200, ["eng"] = 500 };
        var v0 = world.Vessels[0].Vessel.RelativeState(3.5316e12).Velocity;
        // A turning rate about a body axis that is not along the stack (the stack lies along one assembly axis).
        var omega = new Vec3(0.6, 0.0, 0.0);

        world.RemoveParts(0, Array.Empty<string>(), dry, new[] { "tank", "eng" }, omega);

        Assert.Equal(3, world.Vessels.Count);
        double total = 0;
        var momentum = Vec3.Zero;
        var speedsDiffer = false;
        for (var vi = 0; vi < world.Vessels.Count; vi++)
        {
            var v = world.Vessels[vi];
            var mass = v.Inventory!.TotalMassKg;
            total += mass;
            var velocity = v.Vessel.RelativeState(3.5316e12).Velocity;
            momentum += velocity * mass;
            if ((velocity - v0).Magnitude > 0.1)
                speedsDiffer = true;
            if (vi > 0)
            {
                Assert.NotNull(v.AngularVelocity); // each loose piece keeps the rate
                Assert.Equal(omega.X, v.AngularVelocity!.Value.X, 9);
            }
        }
        Assert.True(speedsDiffer); // omega x r moved the pieces apart
        var mean = momentum / total;
        Assert.True((mean - v0).Magnitude < 1e-3 * v0.Magnitude, $"momentum drifted: {(mean - v0).Magnitude}");
    }

    [Fact]
    public void Without_a_turning_rate_every_piece_takes_the_vessels_velocity()
    {
        var world = MakeWorld(out var rails);
        var parts = new[] { At("pod", 4, 800, null), At("tank", 2, 1200, "pod") };
        world.AddVessel(rails, new ResourceInventory(2000), parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        var v0 = world.Vessels[0].Vessel.RelativeState(3.5316e12).Velocity;
        world.RemoveParts(0, Array.Empty<string>(), new Dictionary<string, double> { ["pod"] = 800, ["tank"] = 1200 }, new[] { "tank" });
        foreach (var v in world.Vessels)
            Assert.True((v.Vessel.RelativeState(3.5316e12).Velocity - v0).Magnitude < 1e-6 * v0.Magnitude);
    }

    [Fact]
    public void The_controlled_piece_is_the_heaviest_one_with_a_command_part_else_the_heaviest()
    {
        var parts = new[] { At("pod", 6, 800, null), At("dec", 4, 100, "pod"), At("tank", 2, 3000, "dec"), At("eng", 0, 500, "tank") };
        var dry = new Dictionary<string, double> { ["pod"] = 800, ["dec"] = 100, ["tank"] = 3000, ["eng"] = 500 };

        var withCommand = MakeWorld(out var r1);
        withCommand.AddVessel(r1, new ResourceInventory(4400), parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        withCommand.RemoveParts(0, Array.Empty<string>(), dry, new[] { "dec" }, null, new HashSet<string> { "pod" });
        Assert.Equal("pod", Assert.Single(withCommand.Vessels[0].AssemblyParts!).PartInstanceId); // the light cockpit piece stays the controlled one

        var noCommand = MakeWorld(out var r2);
        noCommand.AddVessel(r2, new ResourceInventory(4400), parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        noCommand.RemoveParts(0, Array.Empty<string>(), dry, new[] { "dec" }, null, new HashSet<string>());
        Assert.Contains(noCommand.Vessels[0].AssemblyParts!, p => p.PartInstanceId == "tank"); // no command anywhere: the heaviest piece is the one the camera follows
    }

    // ---- the crash itself, on the install ------------------------------------------------------------------------------------------------------------

    /// <summary>The stock plane on the runway, then put in the air over it: height metres above the runway, speed m/s along east, descent angle degrees, gear as spawned (down) or brought up first.</summary>
    internal static DemoFreePlaySession? MakePlane(double heightMetres, double speed, double descentDeg, bool gearDown, string craftName = "Aeris 4A")
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "SPH", craftName + ".craft");
        if (!File.Exists(craft)) return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft,
            RequestRunway = true, SpawnOnPad = true,
        });
        var s = r.Session;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        if (!gearDown)
        {
            s.ExecuteAction(P, null!, DemoFreePlaySession.ActionToggleGear);
            for (var i = 0; i < 60 * 8; i++) s.Step(1.0 / 60);
        }
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var theta = body.RotationAngleAt(s.UniversalTime);
        var here = BodyFixedFrame.FromInertial(phys.Position, theta);
        var up = here.Normalized;
        var north = (Vec3.UnitZ - up * Vec3.Dot(Vec3.UnitZ, up)).Normalized;
        var east = Vec3.Cross(north, up).Normalized;
        var d = descentDeg * System.Math.PI / 180;
        var vBf = east * (speed * System.Math.Cos(d)) - up * (speed * System.Math.Sin(d));
        var position = BodyFixedFrame.ToInertial(up * (here.Magnitude + heightMetres), theta);
        var velocity = BodyFixedFrame.ToInertial(vBf, theta) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        // Nose along the flight path, wings level (the stock placement of the handling tests, with no angle of attack).
        var nose = vBf.Normalized;
        var aim = Plane355.FromTo(Vec3.UnitZ, nose);
        var wantedTop = (up - nose * Vec3.Dot(up, nose)).Normalized;
        var top = aim.Rotate(Vec3.UnitY);
        var roll = System.Math.Atan2(Vec3.Dot(Vec3.Cross(top, wantedTop), nose), Vec3.Dot(top, wantedTop));
        aim = (Quat.FromAxisAngle(nose, roll) * aim).Normalized;
        var att = (aim * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude((Quat.FromAxisAngle(Vec3.UnitZ, theta) * att).Normalized);
        return s;
    }

    private sealed class CrashRun
    {
        public double ImpactAt = -1;
        public double ClosingSpeed;
        public int PartsBefore, Destroyed, PeakVessels, VesselsAtEnd, PrimaryPartsAtEnd, DestroyedStillPresent = -1, EventsAtImpact;
        public double FastestPieceTwoStepsAfter, FastestPiece;
        public bool CrashedWhole, Crashed;
        public int Despawned, Tracked;
        public double BreakupMs;
        public readonly List<string> Timeline = new();
        public HashSet<string> DestroyedIds = new(StringComparer.Ordinal);
        public List<int> VesselCounts = new();
    }

    private static double SpeedOver(DemoFreePlaySession s, int index)
    {
        var entry = s.World.Vessels[index];
        var body = s.World.Bodies.First(b => b.Id == entry.Vessel.DominantBodyId);
        var state = entry.Vessel.RelativeState(body.Mu);
        return (state.Velocity - BodyFixedFrame.SurfaceVelocity(state.Position, body.RotationPeriod)).Magnitude;
    }

    private static CrashRun Fly(DemoFreePlaySession s, double seconds)
    {
        var run = new CrashRun { PartsBefore = s.World.Vessels[P].AssemblyParts!.Count };
        var steps = 0;
        var impactStep = -1;
        var nextMark = 0.0;
        for (var i = 0; i < (int)(seconds * 60); i++)
        {
            s.Step(1.0 / 60);
            var t = i / 60.0;
            var vessels = s.World.Vessels;
            if (run.ImpactAt < 0 && s.BreakupCount > 0)
            {
                run.ImpactAt = t;
                impactStep = i;
                run.ClosingSpeed = s.LastImpact?.Speed ?? 0.0;
                if (s.LastImpact is { } last)
                    foreach (var d in last.Destroyed)
                        run.DestroyedIds.Add(d.PartInstanceId);
                run.Destroyed = run.DestroyedIds.Count;
                run.CrashedWhole = s.IsCrashed && (vessels[P].AssemblyParts?.Count ?? 0) > 0;
                run.EventsAtImpact = s.DrainDestructions().Count;
                run.BreakupMs = s.LastBreakupMilliseconds;
                nextMark = t;
            }
            if (run.ImpactAt >= 0)
            {
                steps++;
                run.PeakVessels = System.Math.Max(run.PeakVessels, vessels.Count);
                var fastest = 0.0;
                for (var k = P + 1; k < vessels.Count; k++)
                    if (vessels[k].LandedBodyFixed is null)
                        fastest = System.Math.Max(fastest, SpeedOver(s, k));
                run.FastestPiece = System.Math.Max(run.FastestPiece, fastest);
                if (i - impactStep == 2)
                    run.FastestPieceTwoStepsAfter = fastest;
                if (i - impactStep == 3)
                {
                    run.DestroyedStillPresent = 0;
                    foreach (var v in vessels)
                        if (v.AssemblyParts is { } list)
                            run.DestroyedStillPresent += list.Count(p => run.DestroyedIds.Contains(p.PartInstanceId));
                }
                if (t >= nextMark)
                {
                    run.VesselCounts.Add(vessels.Count);
                    run.Timeline.Add(string.Create(CultureInfo.InvariantCulture, $"+{t - run.ImpactAt,5:F1}s vessels={vessels.Count} tracked={s.CrashPieceCount} despawned={s.CrashPiecesDespawnedCount}"));
                    nextMark += 5.0;
                }
            }
        }
        run.VesselsAtEnd = s.World.Vessels.Count;
        run.PrimaryPartsAtEnd = s.World.Vessels[P].AssemblyParts?.Count ?? 0;
        run.Crashed = s.IsCrashed;
        run.Despawned = s.CrashPiecesDespawnedCount;
        run.Tracked = s.CrashPieceCount;
        return run;
    }

    private string Describe(CrashRun r) =>
        $"impact at {r.ImpactAt:F2}s closing {r.ClosingSpeed:F1} m/s, {r.Destroyed} of {r.PartsBefore} destroyed, peak {r.PeakVessels} vessels, fastest piece {r.FastestPiece:F1} m/s, breakup {r.BreakupMs:F2} ms, events {r.EventsAtImpact}, end {r.VesselsAtEnd} vessels, primary {r.PrimaryPartsAtEnd} parts, crashed={r.Crashed}\n  "
        + string.Join("\n  ", r.Timeline);

    /// <summary>The owner's acceptance case (2026-10-29): the stock plane flown into flat ground at 150 m/s must end in several pieces, the parts past their crashTolerance gone, the debris despawned later.</summary>
    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData(8.0, true)]
    [InlineData(8.0, false)]
    public void The_plane_flown_into_flat_ground_at_150_ends_in_pieces_that_despawn(double descentDegrees, bool gearDown)
    {
        var s = MakePlane(30, 150, descentDegrees, gearDown);
        Assert.NotNull(s);
        var run = Fly(s, 75);
        _out.WriteLine(Describe(run));

        Assert.True(run.ImpactAt >= 0, "the plane hit the ground and the breakup ran");
        Assert.True(run.Destroyed >= 1);
        Assert.Equal(0, run.DestroyedStillPresent); // the parts past their tolerance are gone from every vessel
        Assert.False(run.CrashedWhole);
        Assert.False(run.Crashed);
        Assert.True(run.PeakVessels >= 4, $"several pieces: {run.PeakVessels}");
        Assert.True(run.FastestPieceTwoStepsAfter > 5.0 || run.FastestPiece > 5.0, "the pieces fly on with the speed they had, they are not held where they were");
        Assert.True(run.EventsAtImpact >= 1 && run.EventsAtImpact <= DemoFreePlaySession.MaxCrashExplosions + 1, $"one explosion per destroyed part, capped: {run.EventsAtImpact}");
        // Later the debris is gone: only the controlled vessel and any piece somebody could fly remain.
        var flyable = 0;
        for (var i = P + 1; i < s.World.Vessels.Count; i++)
            if (!s.IsUncontrollableVessel(i))
                flyable++;
        Assert.Equal(1 + flyable, s.World.Vessels.Count);
        Assert.Equal(0, s.CrashPieceCount);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_dive_where_every_part_is_past_its_tolerance_removes_everything_instead_of_leaving_a_whole_wreck()
    {
        // 150 m/s at 60 degrees: the cascade destroys every layer (the owner's picture: an explosion and every part still in place).
        var s = MakePlane(30, 150, 60, gearDown: false);
        Assert.NotNull(s);
        var run = Fly(s, 12);
        _out.WriteLine(Describe(run));
        Assert.True(run.ImpactAt >= 0);
        Assert.Equal(run.PartsBefore, run.Destroyed);
        Assert.Equal(0, run.PrimaryPartsAtEnd); // nothing is left standing
        Assert.True(run.Crashed); // and the flight is over
        Assert.Equal(1, run.VesselsAtEnd);
        Assert.False(run.CrashedWhole);
        Assert.True(run.EventsAtImpact is >= 1 and <= DemoFreePlaySession.MaxCrashExplosions + 1);

        // 150 m/s into the ground on the gear too: the suspension must not absorb it in one step with nothing broken (the owner saw it stay whole).
        var onGear = MakePlane(30, 150, 60, gearDown: true);
        Assert.NotNull(onGear);
        var onGearRun = Fly(onGear, 12);
        _out.WriteLine(Describe(onGearRun));
        Assert.True(onGearRun.ImpactAt >= 0 && onGearRun.Destroyed >= 1);
        Assert.Equal(0, onGearRun.DestroyedStillPresent);
        Assert.Equal(0, onGearRun.PrimaryPartsAtEnd);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_same_crash_twice_is_the_same_crash()
    {
        var a = MakePlane(30, 150, 8, true);
        var b = MakePlane(30, 150, 8, true);
        if (a == null || b == null) return;
        var ra = Fly(a, 30);
        var rb = Fly(b, 30);
        Assert.Equal(ra.ImpactAt, rb.ImpactAt, 9);
        Assert.Equal(ra.ClosingSpeed, rb.ClosingSpeed, 9);
        Assert.Equal(ra.DestroyedIds.OrderBy(x => x), rb.DestroyedIds.OrderBy(x => x));
        Assert.Equal(ra.VesselCounts, rb.VesselCounts);
        Assert.Equal(ra.FastestPiece, rb.FastestPiece, 6);
    }

    // ---- regression: nothing of this changes normal flight -----------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_hard_but_survivable_landing_on_the_gear_breaks_nothing_and_makes_no_pieces()
    {
        // 70 m/s along the runway, sinking at about 2.4 m/s onto the gear (tolerance 50 m/s on the gear, 6 on the belly tank, 7 and more on the rest: the cascade's own rule,
        // a hit of 5 to 8 m/s does break the tank, as it did before plan 729).
        var s = MakePlane(1.2, 70, 0.0, gearDown: true);
        Assert.NotNull(s);
        var parts = s.World.Vessels[P].AssemblyParts!;
        var firstBreak = "";
        for (var i = 0; i < 60 * 15; i++)
        {
            s.Step(1.0 / 60);
            if (firstBreak == "" && s.BreakupCount > 0)
                firstBreak = $"t={i / 60.0:F2} " + string.Join(",", s.LastImpact!.Value.Destroyed.Select(d => d.PartInstanceId + "@" + d.Tolerance.ToString("F0", CultureInfo.InvariantCulture) + "/" + d.ClosingSpeed.ToString("F1", CultureInfo.InvariantCulture)));
        }
        var why = firstBreak;
        var unused = s.LastImpact is { } li ? string.Join(",", li.Destroyed.Select(d => d.PartInstanceId + "@" + d.Tolerance.ToString("F0", CultureInfo.InvariantCulture))) : "";
        Assert.True(s.BreakupCount == 0, $"breakups {s.BreakupCount}: closing {s.LastImpact?.Speed:F1}, destroyed {why}");
        Assert.False(s.IsCrashed);
        Assert.Equal(parts.Count, s.World.Vessels[P].AssemblyParts!.Count);
        Assert.Single(s.World.Vessels);
        Assert.Equal(0, s.CrashPieceCount);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_long_rocket_under_full_thrust_neither_breaks_nor_moves_a_part_in_its_frame()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craft = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        Assert.True(File.Exists(craft), "missing in the install: " + craft);
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft, SpawnOnPad = true,
        });
        var s = r.Session;
        for (var i = 0; i < 60; i++) s.Step(1.0 / 60);
        var before = s.World.Vessels[P].AssemblyParts!.Select(p => (p.PartInstanceId, p.LocalPose.Position.X, p.LocalPose.Position.Y, p.LocalPose.Position.Z)).ToList();
        var vesselsBefore = s.World.Vessels.Count;
        s.SetControls(new FlightControls { Throttle = 1.0 });
        for (var i = 0; i < 60 * 20; i++)
            s.Step(1.0 / 60);
        var after = s.World.Vessels[P].AssemblyParts!.Select(p => (p.PartInstanceId, p.LocalPose.Position.X, p.LocalPose.Position.Y, p.LocalPose.Position.Z)).ToList();
        Assert.Equal(0, s.BreakupCount); // the impact path never ran
        Assert.Equal(0, s.CrashPieceCount);
        Assert.False(s.IsCrashed);
        Assert.Equal(vesselsBefore, s.World.Vessels.Count); // no joint broke, nothing split off
        Assert.Equal(before, after); // every part is exactly where it was in the craft's frame: the joints are rigid, nothing wobbles
    }
}
