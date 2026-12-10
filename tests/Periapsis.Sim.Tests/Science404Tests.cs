// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Science;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 404 (career step 04): the situation classifier, the subject identity and the live readout (<c>docs/33-science-data.md</c> sections 5 and 6).</summary>
public class Science404Tests
{
    private readonly ITestOutputHelper _out;

    public Science404Tests(ITestOutputHelper output) => _out = output;

    // A body with an atmosphere to 70 km, a flying threshold of 18 km and a space threshold of 250 km.
    private static ScienceSituationInput Air(double altitude, bool landed = false, bool water = false) =>
        new(altitude, landed, water, 70_000, 18_000, 250_000);

    // An airless body: no atmosphere top, a space threshold of 60 km (the flying threshold is stored anyway and unused).
    private static ScienceSituationInput Vacuum(double altitude, bool landed = false) =>
        new(altitude, landed, false, 0, 18_000, 60_000);

    [Theory]
    [InlineData(17_999.9, ScienceSituation.FlyingLow)]
    [InlineData(18_000, ScienceSituation.FlyingHigh)]
    [InlineData(69_999.9, ScienceSituation.FlyingHigh)]
    [InlineData(70_000, ScienceSituation.InSpaceLow)]
    [InlineData(249_999.9, ScienceSituation.InSpaceLow)]
    [InlineData(250_000, ScienceSituation.InSpaceHigh)]
    public void Over_a_body_with_an_atmosphere_the_boundaries_are_the_thresholds(double altitude, ScienceSituation expected) =>
        Assert.Equal(expected, ScienceSituations.Classify(Air(altitude)));

    [Theory]
    [InlineData(18_500, ScienceSituation.InSpaceLow)] // the stored flying threshold means nothing without an atmosphere
    [InlineData(59_999.9, ScienceSituation.InSpaceLow)]
    [InlineData(60_000, ScienceSituation.InSpaceHigh)]
    public void Over_an_airless_body_there_is_no_flying(double altitude, ScienceSituation expected) =>
        Assert.Equal(expected, ScienceSituations.Classify(Vacuum(altitude)));

    [Fact]
    public void On_the_ground_it_is_landed_and_in_the_sea_it_is_splashed()
    {
        Assert.Equal(ScienceSituation.Landed, ScienceSituations.Classify(Air(70, landed: true)));
        Assert.Equal(ScienceSituation.Landed, ScienceSituations.Classify(Vacuum(1_200, landed: true)));
        Assert.Equal(ScienceSituation.Splashed, ScienceSituations.Classify(Air(0, water: true)));
        Assert.Equal(ScienceSituation.Splashed, ScienceSituations.Classify(Air(-1, landed: true, water: true)));
    }

    [Fact]
    public void Hysteresis_holds_the_previous_situation_inside_the_band_and_releases_outside_it()
    {
        // Band 1 % of 18,000 m = 180 m each side.
        Assert.Equal(ScienceSituation.FlyingLow, ScienceSituations.Classify(Air(18_100), ScienceSituation.FlyingLow));
        Assert.Equal(ScienceSituation.FlyingHigh, ScienceSituations.Classify(Air(18_300), ScienceSituation.FlyingLow));
        Assert.Equal(ScienceSituation.FlyingHigh, ScienceSituations.Classify(Air(17_900), ScienceSituation.FlyingHigh));
        Assert.Equal(ScienceSituation.FlyingLow, ScienceSituations.Classify(Air(17_700), ScienceSituation.FlyingHigh));
        // Atmosphere top (700 m band) and the space threshold (2,500 m band).
        Assert.Equal(ScienceSituation.FlyingHigh, ScienceSituations.Classify(Air(70_300), ScienceSituation.FlyingHigh));
        Assert.Equal(ScienceSituation.InSpaceLow, ScienceSituations.Classify(Air(69_800), ScienceSituation.InSpaceLow));
        Assert.Equal(ScienceSituation.InSpaceLow, ScienceSituations.Classify(Air(251_000), ScienceSituation.InSpaceLow));
        Assert.Equal(ScienceSituation.InSpaceHigh, ScienceSituations.Classify(Air(249_000), ScienceSituation.InSpaceHigh));
        // No history: the exact boundary.
        Assert.Equal(ScienceSituation.FlyingHigh, ScienceSituations.Classify(Air(18_100)));
        // Zero band: exact.
        Assert.Equal(ScienceSituation.FlyingHigh, ScienceSituations.Classify(Air(18_001), ScienceSituation.FlyingLow, 0.0));
    }

    [Fact]
    public void A_craft_bobbing_at_a_threshold_does_not_flip_the_tracked_situation()
    {
        var tracker = new ScienceSituationTracker();
        Assert.Equal(ScienceSituation.FlyingLow, tracker.Update(Air(17_000)));
        var flips = 0;
        var last = tracker.Last;
        for (var i = 0; i < 200; i++)
        {
            var altitude = 18_000 + (i % 2 == 0 ? 60 : -60); // +-60 m of noise on the boundary
            var s = tracker.Update(Air(altitude));
            if (s != last)
                flips++;
            last = s;
        }
        Assert.Equal(0, flips);
        Assert.Equal(ScienceSituation.FlyingLow, tracker.Last);
        Assert.Equal(ScienceSituation.FlyingHigh, tracker.Update(Air(19_000)));
        tracker.Reset();
        Assert.Null(tracker.Last);
    }

    private static ExperimentDefinition Experiment(string id, int situations, int biomes, bool air = false, bool noAir = false) =>
        ExperimentCatalogue.FromText(
            $"EXPERIMENT_DEFINITION\n{{\n id = {id}\n baseValue = 1\n scienceCap = 1\n dataScale = 1\n requireAtmosphere = {air}\n requireNoAtmosphere = {noAir}\n situationMask = {situations}\n biomeMask = {biomes}\n}}\n").All[0];

    [Fact]
    public void The_biome_joins_the_subject_only_in_biome_bound_situations()
    {
        var probe = Experiment("probe", 63, 5); // landed and flying low are biome-bound
        Assert.Equal("probe@BodySrfLandedIceCaps", ScienceSubjects.Build(probe, "Body", ScienceSituation.Landed, "Ice Caps").Id);
        Assert.Equal("probe@BodyFlyingLowShores", ScienceSubjects.Build(probe, "Body", ScienceSituation.FlyingLow, "Shores").Id);
        Assert.Equal("probe@BodyFlyingHigh", ScienceSubjects.Build(probe, "Body", ScienceSituation.FlyingHigh, "Shores").Id);
        Assert.Equal("probe@BodyInSpaceLow", ScienceSubjects.Build(probe, "Body", ScienceSituation.InSpaceLow, "Shores").Id);
        Assert.Equal("probe@BodySrfLanded", ScienceSubjects.Build(probe, "Body", ScienceSituation.Landed, null).Id);
        Assert.Equal("probe@BodySrfLanded", ScienceSubjects.Build(probe, "Body", ScienceSituation.Landed, "").Id);
        Assert.Null(ScienceSubjects.Build(probe, "Body", ScienceSituation.Splashed, "Water").BiomeKey);
        var unbound = Experiment("flat", 63, 0);
        Assert.Equal("flat@BodySrfLanded", ScienceSubjects.Build(unbound, "Body", ScienceSituation.Landed, "Shores").Id);
    }

    [Fact]
    public void Availability_follows_the_situation_mask_and_the_atmosphere_flags_and_situation_tokens_are_the_install_key_words()
    {
        var airOnly = Experiment("air", 13, 13, air: true); // landed, flying low, flying high
        Assert.Equal(ExperimentAvailability.Available, ScienceSubjects.Availability(airOnly, ScienceSituation.FlyingLow, true));
        Assert.Equal(ExperimentAvailability.NeedsAtmosphere, ScienceSubjects.Availability(airOnly, ScienceSituation.Landed, false));
        Assert.Equal(ExperimentAvailability.WrongSituation, ScienceSubjects.Availability(airOnly, ScienceSituation.InSpaceLow, true));
        var vacuumOnly = Experiment("vac", 63, 0, noAir: true);
        Assert.Equal(ExperimentAvailability.NeedsNoAtmosphere, ScienceSubjects.Availability(vacuumOnly, ScienceSituation.Landed, true));
        Assert.Equal(ExperimentAvailability.Available, ScienceSubjects.Availability(vacuumOnly, ScienceSituation.Landed, false));
        Assert.Equal(new[] { "SrfLanded", "SrfSplashed", "FlyingLow", "FlyingHigh", "InSpaceLow", "InSpaceHigh" },
            new[]
            {
                ScienceSituation.Landed, ScienceSituation.Splashed, ScienceSituation.FlyingLow,
                ScienceSituation.FlyingHigh, ScienceSituation.InSpaceLow, ScienceSituation.InSpaceHigh,
            }.Select(s => s.Token()).ToArray());
        Assert.Equal(ScienceSituationMask.InSpaceHigh, ScienceSituation.InSpaceHigh.ToMask());
        Assert.Equal(ScienceSituationMask.SurfaceSplashed, ScienceSituation.Splashed.ToMask());
    }

    // ---- install-backed: subjects at known spots -------------------------------------------------------------

    private static DemoFreePlaySession? PadSession()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Kerbal 1.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        });
        return result.Session;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private string Subject(DemoFreePlaySession s, string experiment)
    {
        var subject = s.CurrentScienceSubject(experiment);
        Assert.NotNull(subject);
        _out.WriteLine(s.CurrentScienceSubjectText(experiment));
        return subject!.Value.Id;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_pad_the_orbit_bands_and_the_large_moon_surface()
    {
        var s = PadSession();
        if (s == null)
            return;
        Assert.NotNull(s.ScienceExperiments);
        Assert.Equal(17, s.ScienceBodies!.Count);
        var home = s.DebugBodies().First(b => b.Name == "Kerbin");
        var moon = s.DebugBodies().First(b => b.Name == "Mun");
        var homeBlock = s.ScienceBodies.Find("Kerbin")!;
        var moonBlock = s.ScienceBodies.Find("Mun")!;
        Run(s, 2);

        // The pad: landed, the facility biome; biome-bound for landed in the crew report and the thermometer, not in an unbound one.
        Assert.Equal(ScienceSituation.Landed, s.CurrentScienceSituation());
        Assert.Equal("crewReport@KerbinSrfLandedLaunchPad", Subject(s, "crewReport"));
        Assert.Equal("temperatureScan@KerbinSrfLandedLaunchPad", Subject(s, "temperatureScan"));
        Assert.Equal("magnetometer@KerbinSrfLanded", Subject(s, "magnetometer"));
        Assert.Equal("seismicScan@KerbinSrfLandedLaunchPad", Subject(s, "seismicScan"));

        // Low orbit (100 km, inside the atmosphere top .. below the space threshold): in space low, no biome for the thermometer.
        Assert.True(100_000 > homeBlock.FlyingAltitudeThreshold && 100_000 < homeBlock.SpaceAltitudeThreshold);
        Assert.True(s.DebugSetCircularOrbit(home.Id, 100_000, out var message), message);
        Run(s, 1);
        Assert.Equal(ScienceSituation.InSpaceLow, s.CurrentScienceSituation());
        Assert.Equal("temperatureScan@KerbinInSpaceLow", Subject(s, "temperatureScan"));
        Assert.Equal("crewReport@KerbinInSpaceLow", Subject(s, "crewReport"));
        Assert.DoesNotContain("Launch Pad", s.CurrentScienceSubjectText(null)); // no stale pad biome in orbit

        // Above the space threshold: in space high.
        Assert.True(s.DebugSetCircularOrbit(home.Id, homeBlock.SpaceAltitudeThreshold + 50_000, out message), message);
        Run(s, 1);
        Assert.Equal(ScienceSituation.InSpaceHigh, s.CurrentScienceSituation());
        Assert.Equal("temperatureScan@KerbinInSpaceHigh", Subject(s, "temperatureScan"));

        // The large moon's surface: landed, with a biome from its map (the crew report and thermometer are biome-bound there).
        Assert.True(s.DebugLandOnSurface(moon.Id, 5, 5, out message), message);
        Run(s, 3);
        Assert.Equal(ScienceSituation.Landed, s.CurrentScienceSituation());
        var biome = s.Biomes!.AtGeodeticDegrees(moon.Id, 5, 5);
        Assert.NotNull(biome);
        Assert.False(biome!.Value.IsFacility);
        Assert.Equal("Mun", moonBlock.BodyName);
        Assert.Equal("temperatureScan@MunSrfLanded" + biome.Value.Key, Subject(s, "temperatureScan"));
        Assert.Equal("seismicScan@MunSrfLanded" + biome.Value.Key, Subject(s, "seismicScan"));
        Assert.Equal("infraredTelescope@MunSrfLanded", Subject(s, "infraredTelescope")); // never biome-bound
        _out.WriteLine($"moon thresholds: space {moonBlock.SpaceAltitudeThreshold} m; surface biome {biome.Value.Name}");

        // A moon orbit below its own space threshold is in space low; there is no flying over an airless body.
        Assert.True(s.DebugSetCircularOrbit(moon.Id, moonBlock.SpaceAltitudeThreshold - 20_000, out message), message);
        Run(s, 1);
        Assert.Equal(ScienceSituation.InSpaceLow, s.CurrentScienceSituation());
        Assert.True(s.DebugSetCircularOrbit(moon.Id, moonBlock.SpaceAltitudeThreshold + 20_000, out message), message);
        Run(s, 1);
        Assert.Equal(ScienceSituation.InSpaceHigh, s.CurrentScienceSituation());

        // Back at home inside the atmosphere (the dangerous option): the readout is taken before it decays.
        Assert.True(s.DebugSetCircularOrbit(home.Id, homeBlock.FlyingAltitudeThreshold - 3_000, out message, allowUnsafe: true), message);
        Run(s, 0.1);
        Assert.Equal(ScienceSituation.FlyingLow, s.CurrentScienceSituation());
        Assert.True(s.DebugSetCircularOrbit(home.Id, homeBlock.FlyingAltitudeThreshold + 12_000, out message, allowUnsafe: true), message);
        Run(s, 0.1);
        Assert.Equal(ScienceSituation.FlyingHigh, s.CurrentScienceSituation());
        Assert.Equal("temperatureScan@KerbinFlyingHigh", s.CurrentScienceSubject("temperatureScan")!.Value.Id); // flying high is not biome-bound for the thermometer
    }

}
