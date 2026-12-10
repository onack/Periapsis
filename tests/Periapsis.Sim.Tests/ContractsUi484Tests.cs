// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 484: the contracts' numbers (short, kept, saved, never shared while alive), the difficulty stars, a survey waypoint as the target (its direction and distance, range, exclusivity, save and finish), the
/// waypoint labels and the tracking station's filter, the places in words, and the launch sites the station marks.
/// </summary>
public class ContractsUi484Tests
{
    private const int HomeId = 20;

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
            rotPeriod = 21600
        }
        """;

    // ---- numbers ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_offer_gets_its_own_short_number_and_accepting_or_finishing_does_not_change_it()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 12).WithProgress("Space", "Orbit:Home", "Land:Moon");
        f.Engine.ActiveLimit = () => 5;
        f.Engine.RefreshOffers(f.Ut, false);
        var offers = f.Engine.Offered;
        Assert.True(offers.Count >= 6);
        Assert.All(offers, o => Assert.InRange(o.Number, 1, ContractBook.MaxShortNumber));
        Assert.Equal(offers.Count, offers.Select(o => o.Number).Distinct().Count());
        // A milestone is a record, not a contract the player chose: no number.
        Assert.All(f.Engine.Book.Contracts.Where(c => c.IsMilestone), c => Assert.Equal(0, c.Number));
        var before = offers.ToDictionary(o => o.Id, o => o.Number);
        Assert.Null(f.Engine.Accept(offers[0].Id, f.Ut, Array.Empty<VesselObservation>()));
        f.Engine.Decline(offers[1].Id, f.Ut);
        Assert.Null(f.Engine.Accept(offers[2].Id, f.Ut, Array.Empty<VesselObservation>()));
        f.Engine.Cancel(offers[2].Id, f.Ut);
        foreach (var (id, number) in before)
            Assert.Equal(number, f.Engine.Book.Find(id)!.Number);
    }

    [Fact]
    public void A_number_is_not_given_to_another_contract_while_it_is_offered_or_active_and_the_count_goes_round()
    {
        var book = new ContractBook();
        Contract Make(ContractState state)
        {
            var c = new Contract { Id = book.NextId++, State = state, TypeName = ContractTypes.Flag };
            book.AssignNumber(c);
            book.Contracts.Add(c);
            return c;
        }
        var first = Make(ContractState.Offered);
        var second = Make(ContractState.Active);
        var third = Make(ContractState.Offered);
        Assert.Equal(new[] { 1, 2, 3 }, new[] { first.Number, second.Number, third.Number });
        // The next goes on counting; a finished contract's number is free again, but only after the count comes round to it.
        second.State = ContractState.Completed;
        var fourth = Make(ContractState.Offered);
        Assert.Equal(4, fourth.Number);
        // Go round: 95 more take 5..99, then the count wraps, skips 1 (held) and takes 2 (free since its contract finished).
        for (var i = 0; i < 95; i++)
            Make(ContractState.Offered);
        Assert.Equal(99, book.Contracts.Max(c => c.Number));
        var wrapped = Make(ContractState.Offered);
        Assert.Equal(2, wrapped.Number);
        var next = Make(ContractState.Offered); // every one of the 99 is held now: the numbers go on above 99, and none is shared
        Assert.True(next.Number > ContractBook.MaxShortNumber);
        // Every number in use is held by one alive contract only.
        var alive = book.Contracts.Where(c => c.IsAlive).Select(c => c.Number).ToList();
        Assert.Equal(alive.Count, alive.Distinct().Count());
        // With all 99 held the numbers continue above 99 and are still not shared.
        var over = Make(ContractState.Offered);
        Assert.True(over.Number > ContractBook.MaxShortNumber);
        Assert.Equal(book.Contracts.Count(c => c.IsAlive), book.Contracts.Where(c => c.IsAlive).Select(c => c.Number).Distinct().Count());
    }

    [Fact]
    public void Numbers_come_back_from_the_career_file_and_from_a_revert_and_an_old_file_is_numbered_when_the_engine_starts()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 8).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var offers = f.Engine.Offered;
        Assert.Null(f.Engine.Accept(offers[0].Id, f.Ut, Array.Empty<VesselObservation>()));
        var numbers = f.Engine.Book.Contracts.ToDictionary(c => c.Id, c => c.Number);
        var next = f.Engine.Book.NextNumber;
        var dir = Path.Combine(TestTemp.Root, "periapsis-numbers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        CareerStore.Save(dir, f.State);
        var back = CareerStore.Load(dir)!.Contracts!;
        Assert.Equal(next, back.NextNumber);
        foreach (var (id, number) in numbers)
            Assert.Equal(number, back.Find(id)!.Number);

        // A revert puts the numbers (and the counter) back as they were at the launch.
        f.Engine.MarkLaunch();
        f.Engine.RefreshOffers(f.Ut, true);
        f.Engine.Book.NextNumber = 77;
        f.Engine.RestoreLaunch();
        Assert.Equal(next, f.Engine.Book.NextNumber);
        foreach (var (id, number) in numbers)
            Assert.Equal(number, f.Engine.Book.Find(id)!.Number);

        // A book saved before there were numbers: JSON without them reads as zero, and the engine numbers what is alive.
        var json = Newtonsoft.Json.Linq.JObject.Parse(f.Engine.Book.ToJson());
        foreach (var c in json["contracts"]!)
            ((Newtonsoft.Json.Linq.JObject)c).Remove("number");
        json.Remove("nextNumber");
        var old = ContractBook.FromJson(json.ToString());
        Assert.All(old.Contracts, c => Assert.Equal(0, c.Number));
        var state = new CareerState { Contracts = old };
        _ = new ContractEngine(state, f.Catalogue, f.Rewards, () => f.Difficulty, 3);
        var alive = old.Contracts.Where(c => c.IsAlive).ToList();
        Assert.All(alive, c => Assert.True(c.Number > 0));
        Assert.Equal(alive.Count, alive.Select(c => c.Number).Distinct().Count());
    }

    // ---- stars and numbered rows ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Difficulty_is_one_to_three_stars()
    {
        Assert.Equal(1, ContractPrestigeRules.Stars(ContractPrestige.Trivial));
        Assert.Equal(2, ContractPrestigeRules.Stars(ContractPrestige.Significant));
        Assert.Equal(3, ContractPrestigeRules.Stars(ContractPrestige.Exceptional));
    }

    [Fact]
    public void The_rows_the_details_and_the_tracker_carry_the_stars_and_the_number()
    {
        var (s, state) = Career();
        var book = state.Contracts!;
        Contract Add(ContractState st, ContractPrestige prestige)
        {
            var c = new Contract { Id = book.NextId++, TypeName = ContractTypes.Satellite, Body = "Home", State = st, Prestige = prestige, TitleKey = ContractTextKeys.SatelliteSpecificTitle, TitleArgs = new() { "Home" } };
            book.AssignNumber(c);
            book.Contracts.Add(c);
            return c;
        }
        var trivial = Add(ContractState.Offered, ContractPrestige.Trivial);
        var significant = Add(ContractState.Offered, ContractPrestige.Significant);
        var exceptional = Add(ContractState.Active, ContractPrestige.Exceptional);
        var model = s.MissionControl;
        model.Tab = MissionControlTab.Available;
        var rows = model.Rows();
        Assert.Equal(1, rows.Single(r => r.Id == trivial.Id).Stars);
        Assert.Equal(2, rows.Single(r => r.Id == significant.Id).Stars);
        var row = rows.Single(r => r.Id == significant.Id);
        Assert.Equal(significant.Number, row.Number);
        Assert.StartsWith("#" + significant.Number + " ", row.NumberedTitle);
        var detail = model.DetailOf(significant.Id)!;
        Assert.Equal(2, detail.Stars);
        Assert.Equal(row.NumberedTitle, detail.NumberedTitle);
        var tracker = Assert.Single(model.Tracker());
        Assert.Equal(3, tracker.Stars);
        Assert.StartsWith(exceptional.NumberText + " ", tracker.Title);
        // The list the contract is in, for the tracking station's way back.
        Assert.Equal(MissionControlTab.Available, model.TabOf(significant.Id));
        Assert.Equal(MissionControlTab.Active, model.TabOf(exceptional.Id));
        Assert.Null(model.TabOf(9999));
    }

    // ---- waypoints: labels, target, filter ---------------------------------------------------------------------------------------------

    private static ContractParameter Survey(int id, double latitude, double longitude) => new()
    {
        Id = id,
        Kind = ParameterKind.SurveyPoint,
        Body = "Home",
        Latitude = latitude,
        Longitude = longitude,
        RangeMetres = 500,
        Band = WaypointBand.Ground,
        BandThreshold = 1000,
        ExperimentId = "barometerScan",
        SiteName = "@" + ContractTextKeys.SurveySite + "|observational",
        TitleKey = ContractTextKeys.SurveyTitleOne,
    };

    private static Contract AddSurvey(CareerState state, ContractState st, params ContractParameter[] sites)
    {
        var book = state.Contracts!;
        var c = new Contract { Id = book.NextId++, TypeName = ContractTypes.Survey, Body = "Home", State = st, Prestige = ContractPrestige.Significant, TitleKey = ContractTextKeys.SurveyTitleOne, TitleArgs = new() { "#autoLOC_7001056", "Home" } };
        c.Parameters.AddRange(sites);
        book.AssignNumber(c);
        book.Contracts.Add(c);
        return c;
    }

    private static (DemoFreePlaySession S, CareerState State) Career(CareerState? state = null)
    {
        var s = TestCraftHelper.CreateSession(bodyId: HomeId, altitudeAboveSurface: 100_000, bodiesConfigText: BodiesText, spawnOnPad: false);
        s.GameMode = GameModeRules.Career;
        s.Difficulty = DifficultyPresets.ForMode(GameModeRules.Career);
        s.ContractCatalogue = ContractsCatalogue.FromText(ContractFixture426.CatalogueText, ContractFixture.AgentsText);
        state ??= new CareerState { Funds = 50_000 };
        s.Funds = new FundsAccount(state, () => s.Difficulty);
        s.BindContracts(state, 5, null);
        return (s, state);
    }

    private static (double Latitude, double Longitude) Beneath(DemoFreePlaySession s)
    {
        var here = Assert.Single(s.BuildContractObservations());
        var (latitude, longitude, _) = BodyFixedFrame.ToSpherical(here.BodyFixed!.Value);
        return (latitude * 180.0 / System.Math.PI, longitude * 180.0 / System.Math.PI);
    }

    [Fact]
    public void A_waypoints_label_is_its_contracts_number_and_its_place_in_the_contract()
    {
        var (s, state) = Career();
        var (lat, lon) = Beneath(s);
        AddSurvey(state, ContractState.Active, Survey(1, lat, lon), Survey(2, lat + 1, lon), Survey(3, lat - 1, lon), Survey(4, lat, lon + 1));
        var other = AddSurvey(state, ContractState.Offered, Survey(1, lat + 2, lon));
        var targets = s.ContractTargets(true);
        var sites = targets.Waypoints.Where(w => w.ContractNumber == state.Contracts!.ActiveContracts.Single().Number).OrderBy(w => w.SiteIndex).ToList();
        Assert.Equal(4, sites.Count);
        var n = state.Contracts!.ActiveContracts.Single().Number;
        Assert.Equal(new[] { n + "-1", n + "-2", n + "-3", n + "-4" }, sites.Select(w => w.Label));
        Assert.Equal("Site 2 of 4", sites[1].SiteText);
        Assert.StartsWith("#" + n + " ", sites[0].NumberedTitle);
        Assert.NotEqual(n, other.Number);
        var offeredSite = Assert.Single(targets.Waypoints, w => w.ContractId == other.Id);
        Assert.Equal(other.Number + "-1", offeredSite.Label);
        // A done site is no longer a waypoint, but the others keep their place numbers.
        state.Contracts.ActiveContracts.Single().Parameters[1].State = ParameterState.Complete;
        s.Contracts!.Decline(other.Id, s.UniversalTime); // any change of a contract makes the targets again
        var after = s.ContractTargets(true).Waypoints.Where(w => w.ContractNumber == n).OrderBy(w => w.SiteIndex).ToList();
        Assert.Equal(new[] { n + "-1", n + "-3", n + "-4" }, after.Select(w => w.Label));
    }

    [Fact]
    public void The_stations_filter_shows_accepted_offered_or_no_waypoints_and_always_the_chosen_contracts()
    {
        Assert.True(TrackingWaypointRules.Visible(WaypointFilter.All, offered: true, highlighted: false));
        Assert.True(TrackingWaypointRules.Visible(WaypointFilter.All, offered: false, highlighted: false));
        Assert.False(TrackingWaypointRules.Visible(WaypointFilter.Accepted, offered: true, highlighted: false));
        Assert.True(TrackingWaypointRules.Visible(WaypointFilter.Accepted, offered: false, highlighted: false));
        Assert.False(TrackingWaypointRules.Visible(WaypointFilter.Off, offered: false, highlighted: false));
        Assert.False(TrackingWaypointRules.Visible(WaypointFilter.Off, offered: true, highlighted: false));
        // The chosen contract stays visible whatever the filter says, offered or accepted.
        foreach (var filter in new[] { WaypointFilter.All, WaypointFilter.Accepted, WaypointFilter.Off })
        {
            Assert.True(TrackingWaypointRules.Visible(filter, offered: true, highlighted: true));
            Assert.True(TrackingWaypointRules.Visible(filter, offered: false, highlighted: true));
        }
        Assert.Equal(new[] { "All", "Accepted only", "Off" }, new[] { WaypointFilter.All, WaypointFilter.Accepted, WaypointFilter.Off }.Select(TrackingWaypointRules.Label));
    }

    [Fact]
    public void A_waypoint_target_has_a_direction_and_a_distance_and_replaces_the_other_targets()
    {
        var (s, state) = Career();
        var (lat, lon) = Beneath(s);
        var contract = AddSurvey(state, ContractState.Active, Survey(1, lat, lon), Survey(2, lat + 20.0, lon));
        Assert.Null(s.SetTargetWaypoint(contract.Id, 2));
        Assert.Equal(TargetKind.Waypoint, s.TargetKind);
        Assert.True(s.HasTarget);
        Assert.Equal(contract.Number + "-2", s.TargetName!.Split(' ')[0]);
        var waypoint = s.TargetWaypoint!;
        var radius = s.ContractWaypointSurfaceRadius(waypoint)!.Value;
        Assert.True(s.TryGetPrimaryRelativeState(out var self, out var body));
        var inertial = BodyFixedFrame.ToInertial(waypoint.BodyFixedUnit * radius, body.RotationAngleAt(s.UniversalTime));
        var expected = inertial - self.Position;
        var hud = s.BuildFlightHudSnapshot()!.Value;
        Assert.Equal(TargetKind.Waypoint, hud.TargetKind);
        Assert.NotNull(hud.NavReference.TargetDirection);
        Assert.True(Vec3.Dot(hud.NavReference.TargetDirection!.Value, expected.Normalized) > 1 - 1e-9);
        // The distance is checked against the body-fixed geometry (turning with the body changes nothing there).
        var here = Assert.Single(s.BuildContractObservations());
        Assert.Equal((here.BodyFixed!.Value - (waypoint.BodyFixedUnit * radius)).Magnitude, hud.TargetDistanceMetres!.Value, 3);
        Assert.Equal(expected.Magnitude, hud.TargetDistanceMetres.Value, 3);
        // 20 degrees of latitude on a 600 km body is about 209 km along the ground, so the range of 500 m is far off.
        Assert.InRange(hud.TargetWaypointSurfaceMetres!.Value, 200_000.0, 400_000.0);
        Assert.Equal(500.0, hud.TargetWaypointRangeMetres);
        var readout = HudText.TargetReadout(hud)!.Value;
        Assert.Contains("(waypoint)", readout.Name);
        Assert.Contains(waypoint.Label, readout.Name);
        Assert.Contains("to go", readout.Approach!);

        // Another target kind replaces it, and it replaces them.
        Assert.Null(s.SetTargetBody(HomeId));
        Assert.Null(s.TargetWaypoint);
        Assert.Equal(TargetKind.Body, s.TargetKind);
        Assert.Null(s.SetTargetWaypoint(contract.Id, 1));
        Assert.Null(s.TargetBodyId);
        Assert.Equal(TargetKind.Waypoint, s.TargetKind);
        s.ClearTarget();
        Assert.Equal(TargetKind.None, s.TargetKind);
        Assert.Null(s.TargetName);
    }

    [Fact]
    public void The_vessel_over_a_waypoint_is_inside_its_range()
    {
        var (s, state) = Career();
        var (lat, lon) = Beneath(s);
        var contract = AddSurvey(state, ContractState.Active, Survey(1, lat, lon));
        Assert.Null(s.SetTargetWaypoint(contract.Id, 1));
        var reach = s.TargetWaypointReach()!.Value;
        Assert.InRange(reach.SurfaceMetres, 0.0, 500.0);
        Assert.Equal(500.0, reach.RangeMetres);
        var readout = HudText.TargetReadout(s.BuildFlightHudSnapshot()!.Value)!.Value;
        Assert.Equal("RANGE 500 m  inside", readout.Approach);
        Assert.Equal("RANGE 500 m  inside", HudText.WaypointRangeText(120.0, 500.0));
        Assert.Equal("RANGE 500 m  1500 m to go", HudText.WaypointRangeText(2000.0, 500.0));
        Assert.Null(HudText.WaypointRangeText(null, 500.0));
    }

    [Fact]
    public void An_offered_contracts_waypoint_can_be_the_target_and_a_finished_or_missing_one_cannot()
    {
        var (s, state) = Career();
        var (lat, lon) = Beneath(s);
        var offered = AddSurvey(state, ContractState.Offered, Survey(1, lat, lon));
        Assert.Null(s.SetTargetWaypoint(offered.Id, 1));
        Assert.True(s.TargetWaypoint!.Offered);
        Assert.NotNull(s.SetTargetWaypoint(offered.Id, 9)); // no such parameter
        Assert.NotNull(s.SetTargetWaypoint(9999, 1)); // no such contract
        Assert.Equal(offered.Id, s.TargetWaypoint!.ContractId); // a refusal leaves the target as it was
        var done = AddSurvey(state, ContractState.Completed, Survey(1, lat, lon));
        Assert.Equal("no such waypoint", s.SetTargetWaypoint(done.Id, 1));
        var finishedSite = AddSurvey(state, ContractState.Active, Survey(1, lat, lon));
        finishedSite.Parameters[0].State = ParameterState.Complete;
        Assert.Equal("no such waypoint", s.SetTargetWaypoint(finishedSite.Id, 1));
    }

    [Fact]
    public void The_target_goes_when_its_contract_is_cancelled_or_its_site_is_done()
    {
        var (s, state) = Career();
        var (lat, lon) = Beneath(s);
        var contract = AddSurvey(state, ContractState.Active, Survey(1, lat, lon));
        Assert.Null(s.SetTargetWaypoint(contract.Id, 1));
        s.Contracts!.Cancel(contract.Id, s.UniversalTime); // the engine's own notice makes the session look again
        Assert.Null(s.TargetWaypoint);
        Assert.Equal(TargetKind.None, s.TargetKind);
        var again = AddSurvey(state, ContractState.Active, Survey(1, lat, lon), Survey(2, lat + 1, lon));
        Assert.Null(s.SetTargetWaypoint(again.Id, 2));
        again.Parameters[1].State = ParameterState.Complete;
        // The check is repeated once a second of game time, or at once when a contract changes.
        s.World.SetUniversalTime(s.UniversalTime + 2.0);
        Assert.Null(s.TargetWaypoint);
        Assert.False(s.HasTarget);
    }

    [Fact]
    public void A_waypoint_target_is_saved_with_the_vessel_by_its_contract_and_site()
    {
        var (s, state) = Career();
        var (lat, lon) = Beneath(s);
        var contract = AddSurvey(state, ContractState.Active, Survey(1, lat, lon), Survey(2, lat + 1, lon));
        Assert.Null(s.SetTargetWaypoint(contract.Id, 2));
        Assert.Equal("wp:" + contract.Id + ":2", s.TargetKey);

        s.PrepareWorldForSave();
        var saveText = s.World.ToFlightSaveText();
        var (resumed, _) = Career(state);
        var loaded = Periapsis.Sim.World.World.FromFlightSave(saveText, resumed.World.Bodies, resumed.World.BodyPositions, resumed.World.BodyVelocities);
        while (resumed.World.Vessels.Count > 0)
            resumed.World.RemoveVessel(resumed.World.Vessels.Count - 1);
        foreach (var v in loaded.Vessels)
            resumed.World.AddVessel(v);
        resumed.World.SetUniversalTime(loaded.UniversalTime);
        resumed.ApplyLoadedVesselState();
        Assert.Equal(TargetKind.Waypoint, resumed.TargetKind);
        Assert.Equal(contract.Id, resumed.TargetWaypoint!.ContractId);
        Assert.Equal(2, resumed.TargetWaypoint.ParameterId);
        Assert.Equal("wp:" + contract.Id + ":2", resumed.TargetKey);

        // A stale or odd key is ignored.
        resumed.ClearTarget();
        Assert.False(resumed.ResolveTargetKey("wp:9999:1"));
        Assert.False(resumed.ResolveTargetKey("wp:1"));
        Assert.False(resumed.ResolveTargetKey("wp:a:b"));
        Assert.False(resumed.HasTarget);
        Assert.True(resumed.ResolveTargetKey("wp:" + contract.Id + ":1"));
    }

    [Fact]
    public void A_waypoints_id_packs_and_unpacks_and_a_contracts_text_places_each_site()
    {
        Assert.Equal((12, 7), WaypointIds.Unpack(WaypointIds.Pack(12, 7)));
        var (s, state) = Career();
        var (lat, lon) = Beneath(s);
        var contract = AddSurvey(state, ContractState.Active, Survey(1, lat, lon), Survey(2, lat, lon + 1.0));
        var parameter = contract.Parameters[1];
        var lines = s.MissionControl.ParameterOf(contract, parameter).Lines;
        Assert.Contains(lines, l => l.StartsWith("Site 2 of 2 (" + contract.Number + "-2)", StringComparison.Ordinal));
        // The pad of the test session is not at this place: the text says how far and which way, from the space centre.
        _ = s.SurveyPlaceText(parameter);
        Assert.True(s.MissionControl.ParameterOf(contract, parameter).IsWaypoint);
        Assert.Equal(2, s.MissionControl.ParameterOf(contract, parameter).ParameterId);
        Assert.Equal(contract.Id, s.MissionControl.ParameterOf(contract, parameter).ContractId);
        parameter.State = ParameterState.Complete;
        Assert.False(s.MissionControl.ParameterOf(contract, parameter).IsWaypoint);
    }

    // ---- places in words ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0, 1.0, 90.0, "E")]
    [InlineData(1.0, 0.0, 0.0, "N")]
    [InlineData(-1.0, 0.0, 180.0, "S")]
    public void A_place_is_described_by_its_distance_and_compass_point_from_another(double latitudeOffset, double longitudeOffset, double bearing, string compass)
    {
        const double radius = 600_000.0;
        var from = BodyFixedFrame.ToCartesian(0.1, 0.5, 1.0);
        var to = BodyFixedFrame.ToCartesian(0.1 + (latitudeOffset * System.Math.PI / 180.0), 0.5 + (longitudeOffset * System.Math.PI / 180.0), 1.0);
        var (distance, found) = SurfacePlaces.Between(from, to, radius);
        Assert.InRange(System.Math.Abs((((found - bearing) + 540.0) % 360.0) - 180.0), 0.0, 1.0); // a bearing is a circle: 359.99999 is north
        Assert.InRange(distance, radius * System.Math.PI / 180.0 * 0.98 * (longitudeOffset != 0 ? System.Math.Cos(0.1) : 1.0), radius * System.Math.PI / 180.0 * 1.02);
        Assert.Equal(compass, SurfacePlaces.Compass(found));
        Assert.EndsWith(" " + compass, SurfacePlaces.Describe(distance, found));
    }

    [Fact]
    public void The_compass_has_eight_points_and_a_place_under_a_hundred_metres_is_here()
    {
        Assert.Equal(new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW", "N" }, new[] { 0.0, 45, 90, 135, 180, 225, 270, 315, 359.9 }.Select(SurfacePlaces.Compass));
        Assert.Equal("here", SurfacePlaces.Describe(50.0, 10.0));
        Assert.Equal("142.0 km W", SurfacePlaces.Describe(142_000.0, 268.0));
        Assert.Equal("4200 m NE", SurfacePlaces.Describe(4200.0, 44.0));
    }

    // ---- launch sites ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_station_marks_the_sites_the_craft_picker_offers_in_its_order_and_leaves_out_one_without_a_place()
    {
        var pad = BodyFixedFrame.ToCartesian(-0.0017, -1.3, 600_000.0);
        var runway = BodyFixedFrame.ToCartesian(-0.0009, -1.304, 600_000.0);
        var sites = SurfaceSites.LaunchSites;
        var places = sites.Select((site, i) => (site, (Vec3?)(i == 1 ? null : BodyFixedFrame.ToCartesian(0.1 * i, -1.0, 600_000.0)))).ToList();
        var markers = LaunchSiteMarkers.Build(HomeId, pad, runway, places);
        Assert.Equal(2 + sites.Count - 1, markers.Count);
        Assert.Equal(new[] { SpawnSite.Pad, SpawnSite.Runway }, markers.Take(2).Select(m => m.Site));
        Assert.Equal(LaunchSiteMarkers.PadLabel, markers[0].Label);
        Assert.Equal(LaunchSiteMarkers.RunwayLabel, markers[1].Label);
        Assert.False(markers[0].IsRunway);
        Assert.True(markers[1].IsRunway);
        // The picker's own labels, in its order, minus the one that has no place.
        Assert.Equal(sites.Where((_, i) => i != 1).Select(site => site.Label), markers.Skip(2).Select(m => m.Label));
        Assert.All(markers, m => Assert.Equal(1.0, m.BodyFixedUnit.Magnitude, 9));
        Assert.All(markers, m => Assert.Equal(HomeId, m.BodyId));
        // No pad place: no pad marker.
        Assert.DoesNotContain(LaunchSiteMarkers.Build(HomeId, Vec3.Zero, null, Array.Empty<(SurfaceLaunchSite, Vec3?)>()), m => m.Site == SpawnSite.Pad);
    }
}
