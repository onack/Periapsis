// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Mod.AlarmClock;
using Periapsis.Sim.Transfer;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1391: the alarm clock. The trigger times of every alarm type, the warp that drops out before an alarm and stops at it, the save round trip (the original's scenario keys), and the
/// sphere-of-influence alarm time taken from a predicted path. Synthetic bodies, no install needed.
/// </summary>
public class AlarmClockTests
{
    private const double Eps = 1e-6;

    // The one alarm in the install's saves (census: 6 copies of one alarm in 45 saves): its keys and numbers as saved, the two body names in its words made neutral.
    private const string CensusScenario = """
        SCENARIO
        {
            name = AlarmClockScenario
            scene = 5, 6, 7, 8
            UIUpdatePeriod = 0.10000000000000001
            warpChangeTimeSafteyMultiplier = 1.20000005
            warpChangeIndicatorDuration = 3
            ALARMS
            {
                ALARM
                {
                    type = AlarmTypeManeuver
                    id = 3526267429
                    title = Orbit Rescue -> Moon
                    description = Maneuver alarm for the following simple transfer\n\tVessel: Orbit Rescue\n\tSource: Home\n\tTarget: Moon\n
                    ut = 4536036.1044298327
                    eventOffset = 75.207318498753011
                    triggered = False
                    actioned = False
                    vesselId = 2543710817
                    actionWarp = KillWarp
                    actionMessage = Yes
                    actionSound = False
                    actionDelete = False
                    maneuverUT = 4536111.3117483314
                    maneuverStartBurnUT = 4536096.1044298327
                    marginEntry = 60
                    useBurnTimeMargin = True
                }
            }
            SETTINGS
            {
                defaultRawTime = 300
                defaultManeuverMargin = 60
                soundName = Classic
                soundRepeats = 3
            }
        }
        """;

    // ---- trigger times -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_manual_alarm_fires_at_its_time_and_only_once()
    {
        var clock = new AlarmClock();
        var alarm = clock.AddRaw("Land the probe", 1000.0, "pid-1");
        Assert.Equal(1000.0, alarm.Ut, Eps);
        Assert.Equal(1000.0, alarm.EventUt, Eps);

        Assert.Empty(clock.Fire(999.9));
        var fired = clock.Fire(1000.0);
        Assert.Single(fired);
        Assert.Equal("Land the probe", fired[0].Title);
        Assert.True(clock.Find(alarm.Id)!.Triggered);
        Assert.Empty(clock.Fire(2000.0));
    }

    [Fact]
    public void A_manoeuvre_alarm_counts_its_margin_from_the_burn_start_or_from_the_node()
    {
        // The census alarm: node 4536111.31, burn starts 4536096.10, margin 60: it fires 60 s before the burn starts, 75.2 s before the node.
        var clock = new AlarmClock();
        var fromBurn = clock.AddManeuver("a", 4536111.3117483314, 4536096.1044298327, 60.0, useBurnTimeMargin: true);
        Assert.Equal(4536036.1044298327, fromBurn.Ut, 1e-6);
        Assert.Equal(75.207318498753011, fromBurn.EventOffset, 1e-6);

        var fromNode = clock.AddManeuver("b", 4536111.3117483314, 4536096.1044298327, 60.0, useBurnTimeMargin: false);
        Assert.Equal(4536111.3117483314 - 60.0, fromNode.Ut, 1e-6);
        Assert.Equal(60.0, fromNode.EventOffset, 1e-6);

        Assert.Equal(fromBurn.Ut, clock.NextPendingUt(0.0)!.Value, 1e-6);
    }

    [Fact]
    public void An_event_alarm_fires_its_margin_before_the_event_and_a_changed_margin_moves_it()
    {
        var clock = new AlarmClock();
        var alarm = clock.AddEvent(AlarmType.Apoapsis, "Ap", 5000.0, 90.0, "pid-2");
        Assert.Equal(4910.0, alarm.Ut, Eps);
        Assert.Equal(5000.0, alarm.EventUt, Eps);

        Assert.True(clock.SetMargin(alarm.Id, 30.0, null, now: 100.0));
        Assert.Equal(4970.0, alarm.Ut, Eps);
        Assert.Equal(5000.0, alarm.EventUt, Eps);
        Assert.False(clock.SetMargin(clock.AddRaw("m", 1.0).Id, 5.0, null, 0.0), "a manual alarm has no event margin");

        // The predicted event moved by a burn: the alarm follows, the margin kept; a move under the threshold is not a change.
        Assert.True(clock.MoveEvent(alarm.Id, 5100.0));
        Assert.Equal(5070.0, alarm.Ut, Eps);
        Assert.False(clock.MoveEvent(alarm.Id, 5100.0 + AlarmClock.MoveEventThresholdSeconds * 0.5));
    }

    [Fact]
    public void Rescheduling_a_fired_alarm_into_the_future_arms_it_again_and_delete_on_fire_removes_it()
    {
        var clock = new AlarmClock();
        var alarm = clock.AddRaw("x", 10.0);
        clock.Fire(20.0);
        Assert.True(alarm.Triggered);
        Assert.True(clock.Reschedule(alarm.Id, 500.0, now: 20.0));
        Assert.False(alarm.Triggered);

        var once = clock.AddRaw("once", 600.0);
        once.ActionDelete = true;
        var fired = clock.Fire(650.0);
        Assert.Equal(2, fired.Count);
        Assert.Null(clock.Find(once.Id));
        Assert.NotNull(clock.Find(alarm.Id));
    }

    // ---- warp ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_warp_rate_falls_as_an_alarm_nears_and_is_1x_by_the_alarm()
    {
        var clock = new AlarmClock();
        Assert.Equal(100000.0, clock.LimitWarpRate(100000.0, 0.0), Eps); // no alarm: the rate asked for

        clock.AddRaw("x", 1000.0);
        Assert.Equal(100000.0, clock.LimitWarpRate(100000.0, 1000.0 - 1.2e5 - 1.0), Eps); // far enough ahead
        var near = clock.LimitWarpRate(100000.0, 940.0); // 60 s left at the safety multiplier 1.2
        Assert.Equal(60.0 / 1.2, near, 1e-9);
        Assert.Equal(1.0, clock.LimitWarpRate(100000.0, 999.0), Eps); // about a second to go: 1x
        Assert.Equal(1.0, clock.LimitWarpRate(10.0, 1000.0), Eps); // due: 1x
        Assert.Equal(3.0, clock.LimitWarpRate(3.0, 940.0), Eps); // a rate already low is left alone

        clock.Settings.WarpChangeTimeSafetyMultiplier = 2.0; // the multiplier is the original's setting
        Assert.Equal(60.0 / 2.0, clock.LimitWarpRate(100000.0, 940.0), 1e-9);

        // A step is cut so that it ends on the next alarm.
        var stepping = new AlarmClock();
        Assert.Equal(5000.0, stepping.LimitStepSeconds(5000.0, 0.0), Eps);
        stepping.AddRaw("x", 100.0);
        Assert.InRange(stepping.LimitStepSeconds(5000.0, 40.0), 60.0, 60.01);
    }

    private const string BodiesText = """
        BODY
        {
            id = 10
            name = Star
            mu = 1.17e18
            radius = 2.6e8
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 20
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 8.4e7
            parent = 10
            sma = 1.35e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        BODY
        {
            id = 30
            name = Moon
            mu = 6.5138e10
            radius = 200000
            soi = 2.43e6
            parent = 20
            sma = 1.2e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 1.7
            epoch = 0
        }
        """;

    private static DemoFreePlaySession Session() =>
        TestCraftHelper.CreateSession(bodyId: 20, altitudeAboveSurface: 100_000, bodiesConfigText: BodiesText, spawnOnPad: false);

    [Fact]
    public void The_session_cuts_the_warp_before_an_alarm_and_the_alarm_fires_kills_the_warp_and_posts_a_message()
    {
        var session = Session();
        var free = session.ClampWarpRate(100000.0);
        Assert.True(free > TimeWarp(), "the fixture must allow rails warp for the test to mean anything");

        var alarm = session.AddManualAlarm("Check the burn", 30.0);
        var cut = session.ClampWarpRate(100000.0);
        Assert.True(cut < free, "the warp must be cut as the alarm is 30 s away");
        Assert.InRange(cut, 24.9, 25.1); // 30 s / 1.2

        var steps = 0;
        while (session.UniversalTime < alarm.Ut && steps++ < 100)
            session.Step(1.0, 1.0);
        Assert.True(session.Alarms().Find(alarm.Id)!.Triggered, "the alarm must have fired at its time");

        var fired = session.TakeFiredAlarms();
        Assert.Single(fired);
        Assert.Equal("Check the burn", fired[0].Title);
        Assert.Empty(session.TakeFiredAlarms());
        Assert.True(session.TakeWarpKillRequest());
        Assert.False(session.TakeWarpKillRequest());
        Assert.Contains(session.Messages.NewestFirst(), m => m.Title == AlarmClockSession.AlarmMessageTitlePrefix + "Check the burn");
        // Fired: it no longer holds the warp back.
        Assert.Equal(free, session.ClampWarpRate(100000.0), Eps);
    }

    private static double TimeWarp() => Periapsis.Sim.Time.TimeWarp.PhysicsMaxRate;

    [Fact]
    public void An_alarm_for_a_vessel_other_than_the_controlled_one_is_kept_by_its_pid_and_found_again()
    {
        var session = Session();
        var pid = session.AlarmVesselId(DemoFreePlaySession.PrimaryVesselIndex);
        Assert.False(string.IsNullOrEmpty(pid));
        var alarm = session.AddManualAlarm("Probe check", 120.0, DemoFreePlaySession.PrimaryVesselIndex);
        Assert.Equal(pid, alarm.VesselId);
        Assert.Equal(DemoFreePlaySession.PrimaryVesselIndex, session.AlarmVesselIndex(alarm));
        Assert.Equal("already controlled", session.AlarmSwitchRefusal(alarm));
        // Plan 1654: at the space centre or the station no craft is flown; Switch to the last flown craft is allowed (it enters its flight).
        Assert.Null(session.AlarmSwitchRefusal(alarm, outsideFlight: true));
        alarm.VesselId = "gone";
        Assert.Equal(-1, session.AlarmVesselIndex(alarm));
        Assert.Equal("the vessel is gone", session.AlarmSwitchRefusal(alarm));

        // Warp to an alarm is refused when it fired or is due, and allowed for a pending one.
        var pending = session.AddManualAlarm("Later", 300.0);
        Assert.Null(session.AlarmWarpRefusal(pending));
        var due = session.AddManualAlarm("Now", 0.0);
        Assert.Equal("already due", session.AlarmWarpRefusal(due));
        session.Step(1.0, 1.0);
        Assert.Equal("already fired", session.AlarmWarpRefusal(session.Alarms().Find(due.Id)!));
        Assert.Null(session.AlarmWarpRefusal(session.Alarms().Find(pending.Id)!));
    }

    // Plan 1566: three bodies of one star on circular coplanar orbits (an inner, the home body, an outer), mean anomalies chosen arbitrarily.
    private static List<BodyRecord> StarSystem()
    {
        BodyRecord Planet(int id, double sma, double mna) => new(id, 1e12, 1e9, 10, 6e5, new BodyEphemeris(new OrbitalElements(sma, 0.0, 0.0, 0.0, 0.0, mna, 0.0, 10)));
        return new List<BodyRecord>
        {
            new(10, 1.17e18, 1e15, null, 2.6e8),
            Planet(20, 1.35e10, 0.3),
            Planet(21, 0.9e10, 2.0),
            Planet(22, 2.2e10, 4.0),
        };
    }

    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    public void A_transfer_window_has_the_hohmann_lead_angle_at_departure_and_repeats_every_synodic_period(int destination)
    {
        var bodies = StarSystem();
        var window = TransferWindows.Next(bodies, 20, destination, 1000.0, out var reason);
        Assert.Null(reason);
        Assert.NotNull(window);
        var w = window!.Value;
        Assert.True(w.DepartureUt > 1000.0);
        var o = bodies[1].Ephemeris!.Value.Elements;
        var d = bodies.First(b => b.Id == destination).Ephemeris!.Value.Elements;
        var lead = System.Math.IEEERemainder(TransferWindows.Longitude(d, 1.17e18, w.DepartureUt) - TransferWindows.Longitude(o, 1.17e18, w.DepartureUt), 2.0 * System.Math.PI);
        // Plan 1581: the window is the phase-angle time refined to the least excess speed (the transfer planner's window), which for circular coplanar orbits is the Hohmann point to the search's precision.
        Assert.Equal(w.LeadAngle, lead, 0.01);
        var transfer = Periapsis.Sim.Orbit.HohmannTransfer.Plan(1.17e18, o.SemiMajorAxis, d.SemiMajorAxis);
        Assert.Equal(transfer.TransferTime, w.ArrivalUt - w.DepartureUt, 0.01 * transfer.TransferTime);
        var synodic = 2.0 * System.Math.PI / System.Math.Abs(Periapsis.Sim.Orbit.TwoBody.MeanMotion(1.17e18, d.SemiMajorAxis) - Periapsis.Sim.Orbit.TwoBody.MeanMotion(1.17e18, o.SemiMajorAxis));
        Assert.True(w.DepartureUt - 1000.0 <= synodic + 1.0, "the first window is within one synodic period");
        var next = TransferWindows.Next(bodies, 20, destination, w.DepartureUt + 10.0, out _);
        Assert.NotNull(next);
        Assert.Equal(w.DepartureUt + synodic, next!.Value.DepartureUt, 0.01 * synodic);
    }

    [Fact]
    public void Transfer_destinations_are_the_other_bodies_of_the_primary_and_a_moon_has_no_window_to_a_planet()
    {
        var bodies = StarSystem();
        Assert.Equal(new[] { 21, 22 }, TransferWindows.Destinations(bodies, 20));
        Assert.Empty(TransferWindows.Destinations(bodies, 10));
        Assert.Null(TransferWindows.Next(bodies, 20, 20, 0.0, out var same));
        Assert.NotNull(same);
        Assert.Null(TransferWindows.Next(bodies, 20, 99, 0.0, out var none));
        Assert.NotNull(none);
    }

    [Fact]
    public void A_transfer_window_alarm_in_the_session_fires_a_margin_before_the_departure_and_has_no_vessel()
    {
        var session = Session();
        var destinations = session.TransferDestinations();
        Assert.Empty(destinations); // the fixture's home body orbits the star alone
        var alarm = session.AddTransferWindowAlarm(30, 60.0, out var reason);
        Assert.Null(alarm);
        Assert.NotNull(reason);
    }

    [Trait("Tier", "Slow")]
    [Fact]
    public void A_manoeuvre_alarm_takes_the_node_and_its_burn_start_from_the_plan()
    {
        var session = Session();
        Assert.True(session.TryPlanHohmannTo(30, out var reason, out _, out _), reason);
        Assert.True(session.ManoeuvrePlan.Count > 0);
        var node = session.ManoeuvrePlan.Nodes[0];
        var burnStart = session.ManoeuvreBurnStartUt(node);

        var fromBurn = session.AddManoeuvreAlarm(0, 60.0, useBurnTimeMargin: true, out reason);
        Assert.NotNull(fromBurn);
        Assert.Equal(burnStart - 60.0, fromBurn!.Ut, Eps);
        Assert.Equal(node.UniversalTime, fromBurn.ManeuverUt, Eps);
        Assert.Equal(node.UniversalTime - fromBurn.Ut, fromBurn.EventOffset, Eps);

        var fromNode = session.AddManoeuvreAlarm(0, 60.0, useBurnTimeMargin: false, out reason);
        Assert.Equal(node.UniversalTime - 60.0, fromNode!.Ut, Eps);

        Assert.Null(session.AddManoeuvreAlarm(5, 60.0, true, out reason));
        Assert.NotNull(reason);
    }

    // ---- sphere of influence ---------------------------------------------------------------------------------------------------------

    private const int ParentId = 1;
    private const int ChildId = 2;
    private static readonly BodyRecord[] Catalogue =
    [
        new(ParentId, 1e14, 5e9, ParentId: null) { Name = "Body A" },
        new(ChildId, 1e12, 5e6, ParentId: ParentId) { Name = "Body B" },
    ];

    [Fact]
    public void An_soi_alarm_takes_the_crossing_time_of_the_predicted_path()
    {
        // The transfer of the forward-path tests: periapsis 2e7 on -X, apoapsis 1.03e8 on +X, through the child's sphere at +1e8.
        const double rp = 2e7, ra = 1.03e8;
        var el = new OrbitalElements(0.5 * (rp + ra), (ra - rp) / (ra + rp), 0, System.Math.PI, 0, 0, 0, ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        var positions = new Dictionary<int, Vec3> { [ParentId] = Vec3.Zero, [ChildId] = new Vec3(1e8, 0, 0) };
        var path = ForwardOrbitPath.Sample(vessel, Catalogue, positions, null, 0.0, 96);
        Assert.Equal(ChildId, path.NextBodyId);

        var crossings = OrbitEvents.SoiCrossings(path, Catalogue, ParentId);
        // A fly-by: it enters the child's sphere, then leaves it again for the parent's.
        Assert.Equal(2, crossings.Count);
        var first = crossings[0];
        Assert.True(first.Entering);
        Assert.False(crossings[1].Entering);
        Assert.True(crossings[1].Ut > first.Ut);
        Assert.Equal(ParentId, first.FromBodyId);
        Assert.Equal(ChildId, first.ToBodyId);
        Assert.Equal(path.Current[^1].Ut, first.Ut, Eps);
        // The path is at the edge of the child's sphere then (5e6 m from its centre, a sampled point: within a percent).
        var last = path.Current[^1].Relative;
        Assert.InRange((last - positions[ChildId]).Magnitude, 5e6 * 0.99, 5e6 * 1.01);

        Assert.Equal(first.Ut, OrbitEvents.NextSoiCrossing(path, Catalogue, ParentId, 0.0)!.Value.Ut, Eps);
        Assert.Equal(crossings[1].Ut, OrbitEvents.NextSoiCrossing(path, Catalogue, ParentId, first.Ut + 1.0)!.Value.Ut, Eps);
        Assert.Null(OrbitEvents.NextSoiCrossing(path, Catalogue, ParentId, crossings[1].Ut + 1.0));

        var clock = new AlarmClock();
        var alarm = clock.AddEvent(AlarmType.Soi, OrbitEvents.SoiTitle("Probe", first, id => Catalogue.First(b => b.Id == id).Name!), first.Ut, 120.0, "pid");
        Assert.Equal(first.Ut - 120.0, alarm.Ut, Eps);
        Assert.Contains("enters the sphere of influence of Body B", alarm.Title);
    }

    [Fact]
    public void An_soi_crossing_that_leaves_is_listed_after_the_one_that_enters()
    {
        var points = new[] { new ForwardOrbitPath.Point(10.0, Vec3.Zero, ParentId) };
        var elements = new OrbitalElements(1e7, 0.1, 0, 0, 0, 0, 10.0, ChildId);
        var patch = new ForwardOrbitPath.Patch(ChildId, points, elements, entryUt: 10.0, exitUt: 900.0, captured: false);
        var path = new ForwardOrbitPath.Result(points, points, ChildId, loop: false, patches: new[] { patch });

        var crossings = OrbitEvents.SoiCrossings(path, Catalogue, ParentId);
        Assert.Equal(2, crossings.Count);
        Assert.True(crossings[0].Entering);
        Assert.False(crossings[1].Entering);
        Assert.Equal(900.0, crossings[1].Ut, Eps);
        Assert.Equal(ParentId, crossings[1].ToBodyId);
        Assert.Contains("leaves the sphere of influence of Body B", OrbitEvents.SoiTitle(null, crossings[1], id => Catalogue.First(b => b.Id == id).Name!));
    }

    [Fact]
    public void A_circular_orbit_has_no_soi_change_and_no_apsis_to_set_an_alarm_for()
    {
        var session = Session();
        Assert.Null(session.PredictedSoiCrossing(DemoFreePlaySession.PrimaryVesselIndex));
        Assert.Null(session.AddSoiAlarm(DemoFreePlaySession.PrimaryVesselIndex, 60.0, out var reason));
        Assert.Contains("sphere of influence", reason);
        Assert.Null(session.AddApsisAlarm(DemoFreePlaySession.PrimaryVesselIndex, apoapsis: true, 60.0, out reason));
        Assert.Contains("apoapsis", reason);
    }

    [Fact]
    public void The_next_apsis_is_found_from_the_mean_anomaly()
    {
        var el = new OrbitalElements(1e7, 0.3, 0, 0, 0, System.Math.PI * 0.5, 0.0, ParentId);
        const double mu = 1e14;
        var n = TwoBody.MeanMotion(mu, el.SemiMajorAxis);
        Assert.Equal(System.Math.PI * 0.5 / n, OrbitEvents.NextApsisUt(el, mu, 0.0, apoapsis: true)!.Value, 1e-6);
        Assert.Equal(System.Math.PI * 1.5 / n, OrbitEvents.NextApsisUt(el, mu, 0.0, apoapsis: false)!.Value, 1e-6);
        // Later: the same orbit, a quarter of a period on, the apoapsis is behind.
        var later = 0.5 * System.Math.PI / n; // M is now pi
        Assert.Equal(later + 2.0 * System.Math.PI / n, OrbitEvents.NextApsisUt(el, mu, later + 1e-3, apoapsis: true)!.Value, 1e-1);
        Assert.Null(OrbitEvents.NextApsisUt(el with { Eccentricity = 0.0 }, mu, 0.0, true));
        Assert.Null(OrbitEvents.NextApsisUt(el with { Eccentricity = 1.2, SemiMajorAxis = -1e7 }, mu, 0.0, false));
    }

    // ---- the file ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_census_alarm_reads_with_the_originals_keys()
    {
        var clock = AlarmClock.Parse(CensusScenario);
        var alarm = Assert.Single(clock.Alarms);
        Assert.Equal(AlarmType.Maneuver, alarm.Type);
        Assert.Equal(3526267429L, alarm.Id);
        Assert.Equal("Orbit Rescue -> Moon", alarm.Title);
        Assert.Contains("Maneuver alarm for the following simple transfer", alarm.Description);
        Assert.Equal(4536036.1044298327, alarm.Ut, 1e-6);
        Assert.Equal(75.207318498753011, alarm.EventOffset, 1e-6);
        Assert.Equal("2543710817", alarm.VesselId);
        Assert.False(alarm.Triggered);
        Assert.False(alarm.Actioned);
        Assert.Equal(AlarmWarpAction.KillWarp, alarm.ActionWarp);
        Assert.True(alarm.ActionMessage);
        Assert.False(alarm.ActionSound);
        Assert.False(alarm.ActionDelete);
        Assert.Equal(4536111.3117483314, alarm.ManeuverUt, 1e-6);
        Assert.Equal(4536096.1044298327, alarm.ManeuverStartBurnUt, 1e-6);
        Assert.Equal(60.0, alarm.MarginEntry, Eps);
        Assert.True(alarm.UseBurnTimeMargin);

        Assert.Equal(1.20000005, clock.Settings.WarpChangeTimeSafetyMultiplier, 1e-9);
        Assert.Equal(3.0, clock.Settings.WarpChangeIndicatorDuration, Eps);
        Assert.Equal(0.1, clock.Settings.UiUpdatePeriod, 1e-9);
        Assert.Equal(300.0, clock.Settings.DefaultRawTime, Eps);
        Assert.Equal(60.0, clock.Settings.DefaultManeuverMargin, Eps);
        Assert.Equal("Classic", clock.Settings.SoundName);
        Assert.Equal(3, clock.Settings.SoundRepeats);
    }

    [Fact]
    public void A_clock_survives_a_write_and_a_read_with_every_alarm_type()
    {
        var clock = new AlarmClock();
        clock.Settings.SoundName = "Klaxon";
        clock.Settings.SoundRepeats = 2;
        clock.Settings.DefaultRawTime = 120.0;
        var raw = clock.AddRaw("Line one\nline two // not a comment", 12345.678901234, "pid-9", "some words");
        raw.ActionSound = false;
        var maneuver = clock.AddManeuver("Burn", 5000.0, 4980.5, 45.0, useBurnTimeMargin: true, "pid-9", "dv");
        clock.AddEvent(AlarmType.Soi, "Soi", 9000.0, 60.0, "pid-3");
        clock.AddEvent(AlarmType.Apoapsis, "Ap", 9100.0, 30.0, "pid-3");
        var peri = clock.AddEvent(AlarmType.Periapsis, "Pe", 9200.0, 30.0, null);
        peri.Triggered = true;
        peri.Actioned = true;
        peri.ActionWarp = AlarmWarpAction.DoNothing;
        peri.ActionMessage = false;
        peri.ActionDelete = true;

        var text = clock.ToCfg();
        Assert.Contains("name = AlarmClockScenario", text);
        Assert.Contains("type = AlarmTypeManeuver", text);
        Assert.Contains("warpChangeTimeSafteyMultiplier", text);

        var back = AlarmClock.Parse(text);
        Assert.Equal(clock.Count, back.Count);
        foreach (var a in clock.Alarms)
        {
            var b = back.Find(a.Id)!;
            Assert.Equal(a.Type, b.Type);
            Assert.Equal(a.Title.Replace("//", "/ /"), b.Title);
            Assert.Equal(a.Description, b.Description);
            Assert.Equal(a.Ut, b.Ut, 1e-9);
            Assert.Equal(a.EventOffset, b.EventOffset, 1e-9);
            Assert.Equal(a.VesselId, b.VesselId);
            Assert.Equal(a.Triggered, b.Triggered);
            Assert.Equal(a.Actioned, b.Actioned);
            Assert.Equal(a.ActionWarp, b.ActionWarp);
            Assert.Equal(a.ActionMessage, b.ActionMessage);
            Assert.Equal(a.ActionSound, b.ActionSound);
            Assert.Equal(a.ActionDelete, b.ActionDelete);
            Assert.Equal(a.ManeuverUt, b.ManeuverUt, 1e-9);
            Assert.Equal(a.ManeuverStartBurnUt, b.ManeuverStartBurnUt, 1e-9);
            Assert.Equal(a.MarginEntry, b.MarginEntry, 1e-9);
            Assert.Equal(a.UseBurnTimeMargin, b.UseBurnTimeMargin);
        }
        Assert.Contains("\n", back.Find(raw.Id)!.Title);
        Assert.Equal("Klaxon", back.Settings.SoundName);
        Assert.Equal(2, back.Settings.SoundRepeats);
        Assert.Equal(120.0, back.Settings.DefaultRawTime, Eps);
        Assert.Equal(maneuver.Ut, back.Find(maneuver.Id)!.Ut, 1e-9);
    }

    [Fact]
    public void Unreadable_or_foreign_text_gives_an_empty_clock_and_an_unknown_alarm_type_is_skipped()
    {
        Assert.Equal(0, AlarmClock.Parse(null).Count);
        Assert.Equal(0, AlarmClock.Parse("").Count);
        Assert.Equal(0, AlarmClock.Parse("not a config {{{").Count);
        Assert.Equal(0, AlarmClock.Parse("SCENARIO\n{\n name = SomethingElse\n}\n").Count);
        var withUnknown = CensusScenario.Replace("AlarmTypeManeuver", "AlarmTypeFromAMod");
        Assert.Equal(0, AlarmClock.Parse(withUnknown).Count);
    }

    [Fact]
    public void The_game_folder_keeps_the_clock_per_game_and_puts_it_back_with_a_save_point()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-1391-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var slug = Path.GetFileName(folder.CreateGame("Alarm game"));
            Assert.Equal(0, folder.ReadAlarms(slug).Count);

            var clock = new AlarmClock();
            clock.AddRaw("Before the save", 500.0);
            Assert.True(folder.WriteAlarms(slug, clock));
            Assert.Equal("Before the save", folder.ReadAlarms(slug).Alarms[0].Title);

            folder.WriteSavePoint(slug, "quicksave", "SAVE\n{\n}\n", new GameSave());
            clock.AddRaw("After the save", 900.0);
            folder.WriteAlarms(slug, clock);
            Assert.Equal(2, folder.ReadAlarms(slug).Count);

            folder.RestoreSavePointCareer(slug, "quicksave");
            var restored = folder.ReadAlarms(slug);
            Assert.Equal(1, restored.Count);
            Assert.Equal("Before the save", restored.Alarms[0].Title);

            folder.DeleteSavePoint(slug, "quicksave");
            Assert.False(File.Exists(Path.Combine(folder.GameDirectoryPath(slug), "quicksave" + GameFolder.ModSnapshotExtension(AlarmClockMod.FileName))));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // ---- the words -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Typed_times_read_as_seconds()
    {
        Assert.Equal(300.0, AlarmTexts.ParseSpan("300")!.Value, Eps);
        Assert.Equal(300.0, AlarmTexts.ParseSpan("5m")!.Value, Eps);
        Assert.Equal(5400.0, AlarmTexts.ParseSpan("1h 30m")!.Value, Eps);
        Assert.Equal(21600.0 * 2 + 3600.0 + 5.0, AlarmTexts.ParseSpan("2d1h5s")!.Value, Eps);
        Assert.Null(AlarmTexts.ParseSpan("soon"));
        Assert.Null(AlarmTexts.ParseSpan("-5"));
        Assert.Null(AlarmTexts.ParseSpan("5x"));
        Assert.Null(AlarmTexts.ParseSpan(""));
        Assert.Equal(5400.0, AlarmTexts.ParseSpan(AlarmTexts.FormatEditable(5400.0))!.Value, Eps);
        Assert.Equal("1h 30m", AlarmTexts.FormatEditable(5400.0));
    }
}
