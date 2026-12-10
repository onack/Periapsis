// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 611: stock planes sit level on their gear on the runway. The Ravenspear Mk1, Mk3 and Thunderbird spawned level, the lowest wheel (a nose gear 14 cm below
/// the main gear on the Thunderbird) hit the runway alone, the impact swung the craft past its tipping angle and it came to rest on its tail (pitch 14, 2.5 and 11 degrees).
/// Install-backed (corpus-guarded).
/// </summary>
[Trait("Tier", "Install")]
public class RunwaySeating611Tests
{
    private readonly ITestOutputHelper _out;
    public RunwaySeating611Tests(ITestOutputHelper output) { _out = output; }

    private static DemoFreePlaySession? Runway(string craftName)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "SPH", craftName + ".craft");
        if (!File.Exists(craft)) return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft, RequestRunway = true, SpawnOnPad = true,
        });
        return r.Session;
    }

    private static double PitchDegrees(DemoFreePlaySession s)
    {
        var up = s.PrimaryPhysics!.Value.Position.Normalized;
        var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
        return System.Math.Asin(Vec3.Dot(nose, up)) * 180 / System.Math.PI;
    }

    [InstallTheory]
    [InlineData("Ravenspear Mk1")]
    [InlineData("Thunderbird")]
    [InlineData("Aeris 4A")]
    public void A_stock_plane_stays_level_on_its_gear_for_ten_seconds_after_spawn(string craftName)
    {
        var s = Runway(craftName);
        Assert.NotNull(s);
        var worst = 0.0;
        for (var i = 0; i < 60 * 10; i++)
        {
            s.Step(1.0 / 60);
            worst = System.Math.Max(worst, System.Math.Abs(PitchDegrees(s)));
        }
        var loaded = s.ContactReadouts.Count(c => c.LoadNewtons > 500);
        _out.WriteLine($"{craftName}: worst pitch {worst:F2} deg, final {PitchDegrees(s):F2}, {loaded} of {s.ContactReadouts.Count} wheels carry load, hull points in contact {s.HullPointsInContact}");
        Assert.Equal(0, s.HullPointsInContact);
        Assert.True(loaded >= 2);
        Assert.True(worst < 3.0, $"{craftName} pitched {worst:F2} degrees (the old spawn tipped these three back by 2.5 to 17)");
    }

    /// <summary>The spawn's height of the centre of mass over the ground radius a settled craft rests at, and the fastest the craft fell in the next seconds.</summary>
    private (double StartRadius, double Fall, double FinalRadius) Respawn(DemoFreePlaySession s, string craft, string label)
    {
        var path = Path.Combine(Periapsis.Data.Tests.KspCorpus.InstallRoot!, "Ships", "SPH", craft + ".craft");
        // Plan 796: a craft standing on the strip refuses the launch; the player's "recover it and proceed" comes first.
        Assert.Null(s.ClearLaunchSite(Periapsis.Sim.Presentation.SpawnSite.Runway));
        var r = s.TrySpawnCraftAtSite(path, s.TechParts, s.ResourceDensitiesKgPerUnit, Periapsis.Sim.Presentation.SpawnSite.Runway);
        Assert.True(r.Spawned);
        s.TryPrimaryPhys(out var p0, out _);
        var start = p0.Position.Magnitude;
        var fall = 0.0;
        for (var i = 0; i < 60 * 8; i++)
        {
            s.Step(1.0 / 60);
            s.TryPrimaryPhys(out var ph, out var bd);
            var rel = ph.Velocity - Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(ph.Position, bd.RotationPeriod);
            fall = System.Math.Min(fall, Vec3.Dot(rel, ph.Position.Normalized));
        }
        s.TryPrimaryPhys(out var pf, out _);
        _out.WriteLine($"{label}: {craft} start radius {start:F3}, fastest fall {-fall:F2} m/s, rest radius {pf.Position.Magnitude:F3}, pitch {PitchDegrees(s):F2}, hull {s.HullPointsInContact}");
        return (start, -fall, pf.Position.Magnitude);
    }

    [InstallTheory]
    [InlineData("Aeris 4A")]
    public void Reverting_to_launch_from_any_state_puts_the_craft_where_a_fresh_launch_does(string craft)
    {
        var fresh = Runway(craft);
        Assert.NotNull(fresh);
        var (startFresh, fallFresh, restFresh) = Respawn(fresh, craft, "fresh   ");

        // After a flight: in the air at 5 km, 300 m/s, 40 s on.
        var s = Runway(craft)!;
        for (var i = 0; i < 120; i++) s.Step(1.0 / 60);
        Plane355.Place(s, 5000, 300, 3);
        for (var i = 0; i < 60 * 40; i++) s.Step(1.0 / 60);
        var (startAir, fallAir, restAir) = Respawn(s, craft, "after air");

        // After rolling down the strip and a second revert straight after the first, with the time warped between.
        var t = Runway(craft)!;
        for (var i = 0; i < 120; i++) t.Step(1.0 / 60);
        t.TryPrimaryPhys(out var ph, out var body);
        var east = Vec3.Cross(Vec3.UnitZ, ph.Position.Normalized).Normalized;
        t.SetPrimaryPhysics(new Sim.Physics.PhysicsState(ph.DominantBodyId, ph.Position, ph.Velocity + east * 60.0, t.UniversalTime, ph.Mass));
        for (var i = 0; i < 60 * 20; i++) t.Step(1.0 / 60);
        var (startRoll, fallRoll, restRoll) = Respawn(t, craft, "after roll");
        var (startTwice, fallTwice, restTwice) = Respawn(t, craft, "twice    ");

        foreach (var (start, fall, rest) in new[] { (startAir, fallAir, restAir), (startRoll, fallRoll, restRoll), (startTwice, fallTwice, restTwice) })
        {
            Assert.True(System.Math.Abs(start - startFresh) < 0.05, $"start radius {start:F3} against the fresh launch's {startFresh:F3}");
            Assert.True(System.Math.Abs(rest - restFresh) < 0.1, $"rest radius {rest:F3} against {restFresh:F3}");
            Assert.True(fall < System.Math.Max(0.5, fallFresh * 1.5), $"fell at {fall:F2} m/s (a fresh launch: {fallFresh:F2})");
        }
    }

    [InstallFact]
    public void A_lone_wheel_that_would_carry_most_of_the_weight_is_not_seated()
    {
        // The Albatross 3: two main wheels 8.25 m behind the centre of mass, one small wheel 2.2 m ahead of it (79 % of the weight on one wheel).
        Assert.Null(GearSeating.Solve(new[] { (-8.25, 1.838), (-8.25, 1.838), (2.17, 1.96) }, 0.2));
    }

    [InstallFact]
    public void A_nose_wheel_that_reaches_lower_than_the_main_gear_pitches_the_craft_nose_up_until_both_touch()
    {
        // Nose 5.4 m ahead reaching 14 cm lower than the mains just behind the centre of mass (the Thunderbird's gear).
        var seat = GearSeating.Solve(new[] { (-0.09, 1.449), (-0.09, 1.449), (5.35, 1.59) }, 0.2)!.Value;
        Assert.Equal(System.Math.Atan(0.141 / 5.44), seat.PitchRadians, 3);
        Assert.True(seat.PitchRadians > 0);
        // Both wheels end at one depth, and the centre of mass has not left the span between them.
        var c = System.Math.Cos(seat.PitchRadians);
        var sn = System.Math.Sin(seat.PitchRadians);
        Assert.Equal(1.449 * c + 0.09 * sn, 1.59 * c - 5.35 * sn, 6);
        Assert.Equal(1.449 * c + 0.09 * sn, seat.DepthBelowCentreMetres, 6);
    }

    [InstallFact]
    public void A_nose_wheel_that_reaches_higher_pitches_the_craft_nose_down()
    {
        var seat = GearSeating.Solve(new[] { (-0.3, 1.55), (-0.3, 1.55), (6.8, 1.34) }, 0.2)!.Value;
        Assert.True(seat.PitchRadians < 0);
    }

    [InstallFact]
    public void Wheels_all_ahead_of_the_centre_of_mass_give_no_seat_and_a_pitch_over_the_limit_is_refused()
    {
        Assert.Null(GearSeating.Solve(new[] { (1.0, 1.5), (3.0, 1.5) }, 0.2));
        Assert.Null(GearSeating.Solve(new[] { (-1.0, 1.0), (1.0, 2.0) }, 0.1));
    }

    [InstallFact]
    public void A_third_wheel_lower_than_the_line_between_two_others_decides_which_pair_carries_the_craft()
    {
        // Mains at -0.5, a tail wheel at -5 and a nose wheel at +5: the line from tail to nose lies below the mains, so a rigid craft rests on tail and nose and the mains hang just clear.
        var seat = GearSeating.Solve(new[] { (-0.5, 1.5), (-0.5, 1.5), (-5.0, 1.45), (5.0, 1.6) }, 0.2)!.Value;
        var c = System.Math.Cos(seat.PitchRadians);
        var sn = System.Math.Sin(seat.PitchRadians);
        Assert.Equal(1.45 * c + 5.0 * sn, seat.DepthBelowCentreMetres, 6);
        Assert.True(1.5 * c + 0.5 * sn < seat.DepthBelowCentreMetres, "the mains are above the resting depth");
    }
}
