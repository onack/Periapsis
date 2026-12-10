// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Data.Science;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Career;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 425 (commnet steps 01 and 02): the antenna combination rule by hand-solved sets, a vessel's antenna groups with deployable antennas, ground station positions on a rotating body,
/// and the DSN power by tracking station level (<c>docs/38-communication-network.md</c>). The install-backed tests return early without an install.
/// </summary>
public class CommNet425Tests
{
    private readonly ITestOutputHelper _out;

    public CommNet425Tests(ITestOutputHelper output) => _out = output;

    private static AntennaDefinition Antenna(AntennaType type, double power, bool combinable = true, double exponent = 1.0) =>
        new(type, power, combinable, exponent, true, true, 2, 0.35, 18);

    private static DataTransmitterModule Module(string type, double power, bool? combinable = null, double? exponent = null) =>
        new(0, type, 0.35, 2, 18.0, "ElectricCharge", power, 0, combinable, exponent);

    // ---- the combination rule (VERIFY: hand-solved from the candidate rule) ---------------------------------------------------------

    [Fact]
    public void One_antenna_is_its_own_power_an_empty_group_is_nothing_and_identical_combinable_antennas_with_exponent_one_add_up()
    {
        var one = AntennaCombination.Combine(new[] { Antenna(AntennaType.Direct, 500_000) });
        Assert.Equal(500_000, one.CombinedMetres, 6);
        Assert.Equal(500_000, one.StrongestMetres, 6);
        Assert.Equal(1, one.Count);
        Assert.Equal(AntennaGroupPower.None, AntennaCombination.Combine(Array.Empty<AntennaDefinition>()));

        // Merged from Identical_combinable_antennas_with_exponent_one_add_up.
        var two = AntennaCombination.Combine(Enumerable.Repeat(Antenna(AntennaType.Direct, 500_000), 2).ToList());
        var three = AntennaCombination.Combine(Enumerable.Repeat(Antenna(AntennaType.Direct, 500_000), 3).ToList());
        Assert.Equal(1_000_000, two.CombinedMetres, 3);   // 500 km x (1000 / 500)^1
        Assert.Equal(1_500_000, three.CombinedMetres, 3); // 500 km x (1500 / 500)^1
        Assert.Equal(3, three.CombinableCount);
    }

    [Fact]
    public void A_mixed_set_takes_the_power_weighted_exponent_and_the_sum_of_the_combinable_ones_and_the_exponent_bends_the_sum()
    {
        // 100 (e 0.5), 50 (e 1) and 10 (e 1): P = 100, S = 160, e = (100 x 0.5 + 50 + 10) / 160 = 0.6875 (plan 444, the wiki's rule), so 100 x 1.6^0.6875.
        var group = AntennaCombination.Combine(new[]
        {
            Antenna(AntennaType.Direct, 10, exponent: 1.0), Antenna(AntennaType.Direct, 100, exponent: 0.5), Antenna(AntennaType.Direct, 50, exponent: 1.0),
        });
        Assert.Equal(100.0 * System.Math.Pow(1.6, 0.6875), group.CombinedMetres, 9);
        Assert.Equal(100.0, group.StrongestMetres, 9);

        // Merged from The_exponent_bends_the_sum: two identical antennas of power 100 with e = 0.5: 100 x 2^0.5; three with e = 0.75: 100 x 3^0.75.
        Assert.Equal(100.0 * System.Math.Sqrt(2.0), AntennaCombination.Combine(Enumerable.Repeat(Antenna(AntennaType.Relay, 100, exponent: 0.5), 2).ToList()).CombinedMetres, 9);
        Assert.Equal(100.0 * System.Math.Pow(3.0, 0.75), AntennaCombination.Combine(Enumerable.Repeat(Antenna(AntennaType.Relay, 100, exponent: 0.75), 3).ToList()).CombinedMetres, 9);
        // Exponent 0: the strongest alone.
        Assert.Equal(100.0, AntennaCombination.Combine(Enumerable.Repeat(Antenna(AntennaType.Relay, 100, exponent: 0.0), 4).ToList()).CombinedMetres, 9);
    }

    [Fact]
    public void A_non_combinable_antenna_never_adds_and_only_stands_alone()
    {
        // Two combinable 100s make 200; a lone non-combinable 150 does not add to them and is beaten by them.
        var beaten = AntennaCombination.Combine(new[] { Antenna(AntennaType.Direct, 100), Antenna(AntennaType.Direct, 100), Antenna(AntennaType.Direct, 150, combinable: false) });
        Assert.Equal(200.0, beaten.CombinedMetres, 9);
        Assert.Equal(2, beaten.CombinableCount);
        // A non-combinable 400 beats the 200 and is not added to.
        var winner = AntennaCombination.Combine(new[] { Antenna(AntennaType.Direct, 100), Antenna(AntennaType.Direct, 100), Antenna(AntennaType.Direct, 400, combinable: false) });
        Assert.Equal(400.0, winner.CombinedMetres, 9);
        // Two non-combinable 100s: still 100.
        Assert.Equal(100.0, AntennaCombination.Combine(new[] { Antenna(AntennaType.Direct, 100, combinable: false), Antenna(AntennaType.Direct, 100, combinable: false) }).CombinedMetres, 9);
    }

    [Fact]
    public void Absent_combinability_takes_the_tuning_default_and_a_stated_value_wins()
    {
        var absent = AntennaDefinition.From(Module("RELAY", 1000))!;
        Assert.False(absent.Combinable);
        Assert.False(absent.CombinableStated);
        Assert.Equal(0.75, absent.CombinableExponent); // plan 444: the wiki's default [P]
        Assert.False(absent.ExponentStated);
        var stated = AntennaDefinition.From(Module("RELAY", 1000, combinable: true, exponent: 0.5))!;
        Assert.True(stated.Combinable && stated.CombinableStated && stated.ExponentStated);
        Assert.Equal(0.5, stated.CombinableExponent);
        var tuning = new CommNetTuning(new[]
        {
            new CommNetTuningRow(CommNetTuning.DefaultCombinableKey, 1.0, "[OBS] test", ""), new CommNetTuningRow(CommNetTuning.DefaultCombinableExponentKey, 0.5, "[OBS] test", ""),
        });
        var tuned = AntennaDefinition.From(Module("RELAY", 1000), tuning)!;
        Assert.True(tuned.Combinable);
        Assert.Equal(0.5, tuned.CombinableExponent);
        Assert.Equal(10, CommNetTuning.Default.Rows.Count);
        Assert.All(CommNetTuning.Default.Rows, r => Assert.True(r.Source == "[H]" || r.Source == "[P] " + CommNetTuning.WikiCommNetUrl, r.Key + " " + r.Source));
        Assert.Null(AntennaDefinition.From(Module("SATELLITE", 1000)));
    }

    // ---- a vessel's antennas ---------------------------------------------------------------------------------------------------------

    private static VesselAntennaPart Part(string id, string type, double power, bool deployable = false, bool extended = false, bool? combinable = true) =>
        new(id, "p-" + id, new[] { Module(type, power, combinable) }, deployable, extended);

    [Fact]
    public void Relay_and_direct_antennas_form_separate_groups_and_internal_stands_apart()
    {
        var s = VesselAntennas.Summarise(new[]
        {
            Part("a", "INTERNAL", 5_000, combinable: null), Part("b", "DIRECT", 500_000), Part("c", "DIRECT", 500_000), Part("d", "RELAY", 2_000_000_000),
        });
        Assert.Equal(5_000, s.Internal.CombinedMetres, 9);
        Assert.Equal(500_000 * System.Math.Pow(2.0, 0.75), s.Direct.CombinedMetres, 3); // no stated exponent: the default 0.75 (plan 444)
        Assert.Equal(2_000_000_000, s.Relay.CombinedMetres, 3);
        Assert.True(s.HasRelay);
        // The vessel's own link combines its direct and relay antennas (plan 444): 2 Gm and two 500 km, e = 0.75.
        Assert.Equal(2e9 * System.Math.Pow(1.0 + 1e6 / 2e9, 0.75), s.BestCombinedMetres, 3);
        Assert.Equal(4, s.Antennas.Count);
        Assert.Equal("direct 841 km (2 antennas, 2 combine) | relay 2 Gm | internal 5 km", s.DebugLine);

        // Merged from An_unrecognised_type_is_counted_and_a_vessel_with_no_antennas_reads_as_none.
        var unknown = VesselAntennas.Summarise(new[] { Part("a", "SATELLITE", 1_000) });
        Assert.Equal(1, unknown.Unrecognised);
        Assert.Empty(unknown.Antennas);
        Assert.Equal(0, unknown.BestCombinedMetres);
        Assert.Empty(VesselAntennas.Summarise(Array.Empty<VesselAntennaPart>()).Antennas);
    }

    [Fact]
    public void A_retracted_deployable_antenna_is_listed_but_adds_nothing()
    {
        var retracted = VesselAntennas.Summarise(new[] { Part("a", "DIRECT", 500_000, deployable: true, extended: false), Part("b", "RELAY", 1_000_000, deployable: true) });
        Assert.Equal(2, retracted.Antennas.Count);
        Assert.All(retracted.Antennas, a => Assert.False(a.Active));
        Assert.Equal(0, retracted.Direct.CombinedMetres);
        Assert.False(retracted.HasRelay);
        Assert.Equal("direct none | relay none | internal none", retracted.DebugLine);

        var extended = VesselAntennas.Summarise(new[] { Part("a", "DIRECT", 500_000, deployable: true, extended: true), Part("b", "DIRECT", 500_000, deployable: true, extended: false) });
        Assert.Equal(500_000, extended.Direct.CombinedMetres, 3); // only the extended one counts
        Assert.Equal(1, extended.Direct.Count);
        Assert.Equal(2, extended.Antennas.Count);
        // A part that is not deployable works whatever its flag says.
        Assert.Equal(500_000, VesselAntennas.Summarise(new[] { Part("c", "DIRECT", 500_000, deployable: false, extended: false) }).Direct.CombinedMetres, 3);
    }

    [Fact]
    public void Ranges_are_written_in_the_unit_that_reads_best()
    {
        Assert.Equal("5 km", AntennaUnits.Format(5_000));
        Assert.Equal("500 km", AntennaUnits.Format(500_000));
        Assert.Equal("1 Mm", AntennaUnits.Format(1_000_000));
        Assert.Equal("5 Mm", AntennaUnits.Format(5_000_000));
        Assert.Equal("2 Gm", AntennaUnits.Format(2_000_000_000));
        Assert.Equal("15 Gm", AntennaUnits.Format(15_000_000_000));
        Assert.Equal("100 Gm", AntennaUnits.Format(100_000_000_000));
        Assert.Equal("1.5 Tm", AntennaUnits.Format(1.5e12));
        Assert.Equal("800 m", AntennaUnits.Format(800));
        Assert.Equal("0 m", AntennaUnits.Format(0));
    }

    // ---- ground stations ------------------------------------------------------------------------------------------------------------

    private const double Radius = 600_000.0;
    private const double Period = 21_600.0;

    private static BodyRecord Body(double phase = 0.0) => new(5, 3.5e12, 1e10, null, Radius, null, Period, phase);

    [Fact]
    public void A_station_turns_with_the_body_and_keeps_its_radius()
    {
        var station = new GroundStation("s", "S", 5, 45.0 * System.Math.PI / 180.0, 30.0 * System.Math.PI / 180.0, 1_000.0, false);
        var body = Body();
        var r = Radius + 1_000.0;
        Assert.Equal(r, station.BodyFixedPosition(Radius).Magnitude, 6);
        // Hand-solved: at UT 0 (phase 0) the inertial position is the body-fixed one; a sixth of a rotation later the longitude has grown by 60 degrees, to 90.
        var p0 = station.InertialPosition(body, 0);
        Assert.Equal(r * System.Math.Cos(System.Math.PI / 4) * System.Math.Cos(System.Math.PI / 6), p0.X, 6);
        Assert.Equal(r * System.Math.Cos(System.Math.PI / 4) * System.Math.Sin(System.Math.PI / 6), p0.Y, 6);
        var p1 = station.InertialPosition(body, Period / 6.0);
        Assert.Equal(0.0, p1.X, 6);
        Assert.Equal(r * System.Math.Cos(System.Math.PI / 4), p1.Y, 6);
        Assert.Equal(r * System.Math.Sin(System.Math.PI / 4), p1.Z, 6);
        // A full rotation returns it; half a rotation turns x and y round; the radius never changes.
        var full = station.InertialPosition(body, Period);
        Assert.Equal(p0.X, full.X, 6);
        Assert.Equal(p0.Y, full.Y, 6);
        var half = station.InertialPosition(body, Period / 2.0);
        Assert.Equal(-p0.X, half.X, 6);
        Assert.Equal(-p0.Y, half.Y, 6);
        for (var i = 0; i < 24; i++)
            Assert.Equal(r, station.InertialPosition(body, i * Period / 24.0).Magnitude, 6);
        // The initial phase turns it too.
        var shifted = station.InertialPosition(Body(phase: System.Math.PI / 2.0), 0);
        Assert.Equal(-p0.Y, shifted.X, 6);
        Assert.Equal(p0.X, shifted.Y, 6);
        Assert.True(station.IsRelay && station.IsHomeConnected);
    }

    private static GroundStationData FakeInstallData(double nodeHeight)
    {
        // The space centre's record: a direction vector along scene +x (body-fixed +x: latitude 0, longitude 0), standing on the datum with no offset.
        var ksc = new SurfaceObjectRecord
        {
            Name = "KSC", BodyName = "B", BodyId = 5, IsStaticObject = true, Placement = SurfaceObjectPlacement.DirectionVector,
            DirectionVector = (1f, 0f, 0f), RadialOffsetMetres = 0f, IsActive = true,
        };
        var dishes = new[]
        {
            new GroundStationDish("Dish A", "#a", "B", 5, 9.45, -172.11, 0, 1), new GroundStationDish("Dish B", "#b", "B", 5, -59.59, -25.87, 0, 2),
            new GroundStationDish("Dish elsewhere", "#c", "C", 9, 1.0, 1.0, 0, 3),
        };
        return new GroundStationData(new GroundStationHome(ksc, "Home", nodeHeight), dishes);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_set_is_the_home_then_the_remote_stations_on_known_bodies()
    {
        var set = GroundStationSet.FromInstall(FakeInstallData(20.0), new[] { Body() });
        Assert.Equal(3, set.Stations.Count); // the dish on body 9 is left out: that body is not in the world
        Assert.Equal("home", set.Stations[0].Id);
        Assert.True(set.Stations[0].IsHome);
        Assert.Same(set.Home, set.Stations[0]);
        Assert.Equal(0.0, set.Home!.LatitudeRadians, 9);
        Assert.Equal(0.0, set.Home.LongitudeRadians, 9);
        Assert.Equal(20.0, set.Home.AltitudeMetres, 6); // the datum plus the node's height
        Assert.Equal(new[] { "home", "dish-1", "dish-2" }, set.Stations.Select(s => s.Id));
        Assert.Equal(9.45 * System.Math.PI / 180.0, set.Stations[1].LatitudeRadians, 9);
        Assert.Equal(-172.11 * System.Math.PI / 180.0, set.Stations[1].LongitudeRadians, 9);
        Assert.Equal("Dish B", set.Stations[2].Name);
        Assert.Single(set.Active(includeRemote: false));
        Assert.Equal(3, set.Active().Count);
        Assert.Empty(GroundStationSet.FromInstall(null, new[] { Body() }).Stations);
        Assert.Empty(GroundStationSet.FromInstall(FakeInstallData(20.0), Array.Empty<BodyRecord>()).Stations);
    }

    // ---- the DSN power by tracking station level ------------------------------------------------------------------------------------

    private static FacilityLimitsTable TestFigures()
    {
        // A fixture, not figures of the game: the install holds none and none is recorded yet.
        var table = FacilityLimitsTable.Parse("TrackingStation 1 dsnPower 1000\nTrackingStation 2 dsnPower 20000\nTrackingStation 3 dsnPower 300000\n", "[OBS] test fixture", out var problems);
        Assert.Empty(problems);
        return table;
    }

    [Fact]
    public void The_default_table_records_the_wikis_dsn_powers_and_a_figure_file_gives_each_level()
    {
        // Plan 444 [P]: 2 Gm, 50 Gm and 250 Gm by tracking station level.
        Assert.Equal(new double?[] { 2e9, 5e10, 2.5e11 }, DsnPowerRules.ByLevel(FacilityLimitsTable.Default));
        Assert.All(FacilityLimitsTable.Default.Rows.Where(r => r.Key == FacilityLimitKeys.DsnPower), r => Assert.StartsWith("[P] " + CommNetTuning.WikiCommNetUrl, r.Source));
        Assert.Null(DsnPowerRules.StationPower(null));
        var figures = TestFigures();
        Assert.Equal(new double?[] { 1000, 20000, 300000 }, DsnPowerRules.ByLevel(figures));
        Assert.Equal(300000, DsnPowerRules.AtLevel(figures, 7)); // levels past the top read the top
        Assert.Equal(2500.0, DsnPowerRules.StationPower(1000, 2.5));
        Assert.Equal(1000, DsnPowerRules.StationPower(1000));
    }

    [Fact]
    public void A_career_session_reads_the_dsn_power_at_the_tracking_stations_level()
    {
        var figures = TestFigures();
        var session = TestCraftHelper.CreateSession();
        Assert.Equal(2.5e11, session.DsnPowerNow); // no career facilities: the top level of the shipped table
        foreach (var (level, expected) in new[] { (1, 1000.0), (2, 20000.0), (3, 300000.0) })
        {
            var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
            state.FacilityLevels![FacilityBuildings.TrackingStation] = level;
            session.Facilities = new FacilityLevels("Career", state, 3, FacilityPrices.None, null, null, figures);
            Assert.Equal(level, session.DsnLevel);
            Assert.Equal(expected, session.DsnPowerNow);
            Assert.Equal(expected, session.DsnPower); // plan 417's hook agrees
        }
        // Other levels do not move it: upgrading the astronaut complex leaves the DSN alone.
        var other = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        other.FacilityLevels![FacilityBuildings.AstronautComplex] = 3;
        session.Facilities = new FacilityLevels("Career", other, 3, FacilityPrices.None, null, null, figures);
        Assert.Equal(1000.0, session.DsnPowerNow);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Without_facility_levels_the_top_level_applies_and_the_readout_says_the_power()
    {
        var session = TestCraftHelper.CreateSession();
        Assert.Equal(FacilityBuildings.MaxLevel, session.DsnLevel);
        session.SetGroundStations(GroundStationSet.FromInstall(FakeInstallData(20.0), session.World.Bodies));
        var lines = session.CommNetReadout(0);
        foreach (var line in lines)
            _out.WriteLine(line);
        Assert.StartsWith("Antennas: ", lines[0]);
        Assert.Contains(lines, l => l == "DSN power (tracking station level 3): 250 Gm");
        Assert.Contains(lines, l => l.StartsWith("Ground stations: ", StringComparison.Ordinal));
    }

    // ---- install-backed -------------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession? Pad(string craft, bool runway = false)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", runway ? "SPH" : "VAB", craft),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, RequestRunway = runway,
        });
        return result.Session;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_stock_craft_on_the_pad_against_a_hand_count()
    {
        // "Viewmatic Survey Satellite", counted from the craft file: one probe core (internal antenna, 5 km), two short direct antennas (500 km each, deployable, combine, exponent
        // 1 stated), two HG-type relay antennas (5 Mm each, deployable, combine) and one big relay (100 Gm, not deployable, combines). The file saves every deployable extended.
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        Run(s, 1);
        var before = s.AntennaSummaryOf(0);
        foreach (var line in s.CommNetReadout(0))
            _out.WriteLine(line);
        Assert.Equal(6, before.Antennas.Count);
        Assert.All(before.Antennas, a => Assert.True(a.Active));
        Assert.Equal(5_000, before.Internal.CombinedMetres, 6);
        Assert.Equal(1_000_000, before.Direct.CombinedMetres, 3);                 // two 500 km, exponent 1 stated: 1 Mm
        Assert.Equal(100e9 * System.Math.Pow(1.0 + 2 * 5e6 / 100e9, 0.75), before.Relay.CombinedMetres, 0); // one 100 Gm and two 5 Mm, no stated exponent: the default 0.75 (plan 444)
        Assert.Equal(3, before.Relay.CombinableCount);
        Assert.True(before.HasRelay);
        // Retract the two HG-type relays: only the big one is left, 100 Gm. Retract the two direct antennas: none works.
        foreach (var antenna in before.Antennas.Where(a => a.PartName == "HighGainAntenna5"))
            Assert.Null(s.ExecuteAction(0, antenna.PartId, DemoFreePlaySession.ActionRetractAntenna));
        Run(s, 20);
        var relayOnly = s.AntennaSummaryOf(0);
        Assert.Equal(2, relayOnly.Antennas.Count(a => !a.Active));
        Assert.Equal(100e9, relayOnly.Relay.CombinedMetres, 0);
        Assert.Equal(1, relayOnly.Relay.Count);
        Assert.Equal(1_000_000, relayOnly.Direct.CombinedMetres, 3);
        foreach (var antenna in relayOnly.Antennas.Where(a => a.PartName == "longAntenna"))
            Assert.Null(s.ExecuteAction(0, antenna.PartId, DemoFreePlaySession.ActionRetractAntenna));
        Run(s, 20);
        var last = s.AntennaSummaryOf(0);
        foreach (var line in s.CommNetReadout(0))
            _out.WriteLine(line);
        Assert.Equal(4, last.Antennas.Count(a => !a.Active));
        Assert.Equal(0, last.Direct.CombinedMetres);
        Assert.Equal("direct none | relay 100 Gm | internal 5 km", last.DebugLine);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_ground_stations_are_the_home_and_the_remote_dishes_and_turn_with_the_home_body()
    {
        var s = Pad("Kerbal X.craft");
        if (s == null)
            return;
        var data = GroundStationCatalogue.ReadInstall(Path.GetDirectoryName(Periapsis.Data.Tests.KspCorpus.KspDataDirectory!)!);
        var set = GroundStationSet.FromInstall(data, s.World.Bodies);
        foreach (var st in set.Stations)
            _out.WriteLine($"{st.Id} '{st.Name}' lat {st.LatitudeRadians * 180 / System.Math.PI:F3} lon {st.LongitudeRadians * 180 / System.Math.PI:F3} alt {st.AltitudeMetres:F1}");
        Assert.Equal(6, set.Stations.Count);
        Assert.Equal(1, set.Stations.Count(x => x.IsHome));
        Assert.True(set.Stations[0].IsHome);
        // The home station coincides with the space centre site: within a few hundred metres of the pad constants the site is built around.
        var home = set.Home!;
        Assert.InRange(home.LatitudeRadians * 180 / System.Math.PI, DemoFreePlaySession.StockPadLatitudeDegrees - 0.05, DemoFreePlaySession.StockPadLatitudeDegrees + 0.05);
        Assert.InRange(home.LongitudeRadians * 180 / System.Math.PI, DemoFreePlaySession.StockPadLongitudeDegrees - 0.05, DemoFreePlaySession.StockPadLongitudeDegrees + 0.05);
        var body = s.World.Bodies.First(b => b.Id == home.BodyId);
        var period = body.RotationPeriod!.Value;
        foreach (var st in set.Stations)
        {
            Assert.Equal(body.EquatorialRadius!.Value + st.AltitudeMetres, st.BodyFixedPosition(body.EquatorialRadius.Value).Magnitude, 4);
            var p0 = st.InertialPosition(body, 1234.0);
            var p1 = st.InertialPosition(body, 1234.0 + period);
            Assert.Equal(0.0, (p1 - p0).Magnitude, 3);
            for (var i = 0; i < 12; i++)
                Assert.Equal(body.EquatorialRadius.Value + st.AltitudeMetres, st.InertialPosition(body, i * period / 12.0).Magnitude, 4);
        }
        // The session builds the same set from the reader the bootstrap hands it.
        Assert.Equal(6, s.GroundStations.Stations.Count);
    }
}
