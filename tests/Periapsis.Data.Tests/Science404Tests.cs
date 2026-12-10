// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Data.Scene;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 404 (career step 04): the install's science definitions, per-body blocks and part modules, with denominators
/// (<c>docs/33-science-data.md</c>). Install-backed tests return early without an install (<see cref="KspCorpus"/>).
/// </summary>
public class Science404Tests
{
    private readonly ITestOutputHelper _out;

    public Science404Tests(ITestOutputHelper output) => _out = output;

    private static LocalizationDictionary? Dictionary(string root)
    {
        // Plan 629: every dictionary of GameData (the expansion's titles too).
        return Directory.Exists(Path.Combine(root, "GameData")) ? LocalizationDictionary.FromDatabase(Periapsis.Data.Content.ConfigDatabase.ForInstall(root)) : null;
    }

    private const string Sample = """
        EXPERIMENT_DEFINITION
        {
            id = probeScan
            title = #autoLOC_1 //#autoLOC_1 = Probe Scan
            baseValue = 12
            scienceCap = 15
            dataScale = 2.5
            requireAtmosphere = True
            situationMask = 13 //three bits
            biomeMask = 5
            RESULTS
            {
                default = #autoLOC_2
                BodyFlyingLowShores = #autoLOC_3
                BodyFlyingLowShores = #autoLOC_4
            }
        }
        """;

    [Fact]
    public void Parses_a_definition_with_masks_results_and_comments()
    {
        var catalogue = ExperimentCatalogue.FromText(Sample);
        Assert.Empty(catalogue.Problems);
        var e = Assert.Single(catalogue.All);
        Assert.Equal("probeScan", e.Id);
        Assert.Equal("#autoLOC_1", e.TitleKey);
        Assert.Equal(12, e.BaseValue, 9);
        Assert.Equal(15, e.ScienceCap, 9);
        Assert.Equal(2.5, e.DataScale, 9);
        Assert.True(e.RequireAtmosphere);
        Assert.False(e.RequireNoAtmosphere);
        Assert.Equal(ScienceSituationMask.SurfaceLanded | ScienceSituationMask.FlyingLow | ScienceSituationMask.FlyingHigh, e.SituationMask);
        Assert.Equal(ScienceSituationMask.SurfaceLanded | ScienceSituationMask.FlyingLow, e.BiomeMask);
        Assert.True(e.RunsIn(ScienceSituationMask.FlyingHigh));
        Assert.False(e.RunsIn(ScienceSituationMask.InSpaceLow));
        Assert.True(e.BiomeBoundIn(ScienceSituationMask.FlyingLow));
        Assert.False(e.BiomeBoundIn(ScienceSituationMask.FlyingHigh));
        Assert.Equal(2, e.ResultTexts["BodyFlyingLowShores"].Count);
        Assert.Empty(e.UnreadKeys);
    }

    [Fact]
    public void Unknown_keys_are_reported_not_dropped()
    {
        var catalogue = ExperimentCatalogue.FromText("EXPERIMENT_DEFINITION\n{\n id = a\n baseValue = 1\n mystery = 3\n EXTRA\n {\n }\n}\n");
        var e = Assert.Single(catalogue.All);
        Assert.Equal(new[] { "mystery", "EXTRA{}" }, e.UnreadKeys);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_every_experiment_parses_with_no_unread_keys()
    {
        var root = KspCorpus.InstallRootRequired;
        var catalogue = ExperimentCatalogue.FromInstall(root, Dictionary(root));
        Assert.Empty(catalogue.Problems);
        Assert.Equal(56, catalogue.All.Count); // plan 629: 18 base + 38 from the expansion's ScienceDefs.cfg
        Assert.Equal(56, catalogue.All.Select(e => e.Id).Distinct().Count());
        Assert.All(catalogue.All, e => Assert.Empty(e.UnreadKeys));
        // Every title resolved to text (the stored value is a localization key).
        Assert.All(catalogue.All, e =>
        {
            Assert.StartsWith("#autoLOC_", e.TitleKey);
            Assert.DoesNotContain("#autoLOC_", e.Title);
            Assert.True(e.ScienceCap >= e.BaseValue, e.Id);
            Assert.True(e.DataScale > 0, e.Id);
        });

        // Plan 2218 merge: the named experiments' values (was Install_experiment_values_read_from_the_file) run in this test.
        Install_experiment_values_read_from_the_file();

        // Census with denominators (docs/33 section 2).
        foreach (var bit in new[] { 1, 2, 4, 8, 16, 32 })
        {
            var mask = (ScienceSituationMask)bit;
            _out.WriteLine($"situation bit {bit}: runs in {catalogue.All.Count(e => e.RunsIn(mask))} of 18, biome-bound in {catalogue.All.Count(e => e.BiomeBoundIn(mask))} of {catalogue.All.Count}");
        }
        _out.WriteLine($"requireAtmosphere {catalogue.All.Count(e => e.RequireAtmosphere)} of 56, requireNoAtmosphere {catalogue.All.Count(e => e.RequireNoAtmosphere)} of 56, requiredExperimentLevel {catalogue.All.Count(e => e.RequiredExperimentLevel != null)} of 56");
        _out.WriteLine($"with biome-bound situations {catalogue.All.Count(e => e.BiomeMask != ScienceSituationMask.None)} of 56; with RESULTS keys {catalogue.All.Count(e => e.ResultTexts.Count > 0)} of 56");

        // A biome-bound situation is always one the experiment can run in.
        Assert.All(catalogue.All, e => Assert.Equal(ScienceSituationMask.None, e.BiomeMask & ~e.SituationMask));
        // Both masks are within the six bits.
        Assert.All(catalogue.All, e => Assert.Equal(ScienceSituationMask.None, (e.SituationMask | e.BiomeMask) & ~ScienceSituationMask.All));
        // The one definition that needs an atmosphere, and the ones that need none, as the data says.
        // Plan 629: the expansion's definitions are read too (18 base + 38 = 56); of those only the deployed weather report needs an atmosphere as well.
        Assert.Equal(new[] { "atmosphereAnalysis", "deployedWeatherReport" }, catalogue.All.Where(e => e.RequireAtmosphere).Select(e => e.Id).ToArray());
        // requireNoAtmosphere appears on 6 definitions, False on each.
        // Plan 629: the expansion's definitions are read too; one of them (the deployed seismic sensor's neighbour) needs no atmosphere.
        Assert.Equal(1, catalogue.All.Count(e => e.RequireNoAtmosphere));
        Assert.Equal(0, catalogue.All.Take(18).Count(e => e.RequireNoAtmosphere)); // the base file's 18: False on each
    }

    private static void Install_experiment_values_read_from_the_file()
    {
        var root = KspCorpus.InstallRootRequired;
        var catalogue = ExperimentCatalogue.FromInstall(root, Dictionary(root));
        var crew = catalogue.Find("crewReport")!;
        Assert.Equal(5, crew.BaseValue, 9);
        Assert.Equal(5, crew.ScienceCap, 9);
        Assert.Equal(ScienceSituationMask.All, crew.SituationMask);
        Assert.Equal(7, (int)crew.BiomeMask);
        Assert.Equal("Crew Report", crew.Title);
        var seismic = catalogue.Find("seismicScan")!;
        Assert.Equal(ScienceSituationMask.SurfaceLanded, seismic.SituationMask);
        Assert.Equal(2.5, seismic.DataScale, 9);
        var infrared = catalogue.Find("infraredTelescope")!;
        Assert.Equal(ScienceSituationMask.InSpaceHigh, infrared.SituationMask);
        Assert.Equal(ScienceSituationMask.None, infrared.BiomeMask);
        Assert.Equal(0.5, catalogue.Find("surfaceSample")!.RequiredExperimentLevel!.Value, 9);
        Assert.Null(catalogue.Find("nope"));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_every_body_has_thresholds_and_multipliers()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var table = BodyScienceReader.ReadFromDataDirectory(data);
        var bodies = CelestialBodyReader.ReadBodies(SerializedFile.Parse(File.ReadAllBytes(Path.Combine(data, "sharedassets9.assets"))));
        var atmospheres = AtmosphereReader.ReadAtmospheres(SerializedFile.Parse(File.ReadAllBytes(Path.Combine(data, "sharedassets9.assets"))))
            .ToDictionary(a => a.Name, a => a.AtmosphereDepthMetres);
        Assert.Equal(17, bodies.Count);
        Assert.Equal(17, table.Count);
        foreach (var body in bodies)
        {
            Assert.True(table.TryGetValue(body.Name, out var v), body.Name);
            Assert.True(v!.Landed > 0 && v.Splashed > 0 && v.FlyingLow > 0 && v.FlyingHigh > 0 && v.InSpaceLow > 0 && v.InSpaceHigh > 0 && v.Recovery > 0, body.Name);
            Assert.True(v.FlyingAltitudeThreshold >= 1000 && v.SpaceAltitudeThreshold >= 1000, body.Name);
            _out.WriteLine($"{body.Name,-7} mult {v.Landed},{v.Splashed},{v.FlyingLow},{v.FlyingHigh},{v.InSpaceLow},{v.InSpaceHigh},{v.Recovery}  thresholds fly {v.FlyingAltitudeThreshold} space {v.SpaceAltitudeThreshold}");
        }
        // Independent check on the meaning of the two thresholds: for each of the 5 atmosphere-bearing bodies (an
        // oracle docs/16 decodes separately) the flying threshold lies inside the atmosphere and the space threshold above it.
        Assert.Equal(5, atmospheres.Count);
        foreach (var (name, depth) in atmospheres)
        {
            var v = table[name];
            Assert.True(v.FlyingAltitudeThreshold < depth, name + " flying threshold below the atmosphere top");
            Assert.True(v.SpaceAltitudeThreshold > depth, name + " space threshold above the atmosphere top");
        }
        // Census: the flying threshold shared by most bodies; the recovery slot against the in-space-high slot.
        var shared = table.Values.GroupBy(v => v.FlyingAltitudeThreshold).OrderByDescending(g => g.Count()).First();
        _out.WriteLine($"flying threshold {shared.Key} on {shared.Count()} of 17; recovery slot equals the in space high slot on {table.Values.Count(v => Math.Abs(v.Recovery - v.InSpaceHigh) < 1e-9)} of 17");
        Assert.Equal(13, shared.Count());
        Assert.Equal(15, table.Values.Count(v => Math.Abs(v.Recovery - v.InSpaceHigh) < 1e-9));
        // Values as the bytes hold them, home body and the large moon of its sky.
        var home = table["Kerbin"];
        AssertSlots(new[] { 0.3, 0.4, 0.7, 0.9, 1.0, 1.5, 1.0 }, home);
        Assert.Equal(18000, home.FlyingAltitudeThreshold, 6);
        Assert.Equal(250000, home.SpaceAltitudeThreshold, 6);
        var moon = table["Mun"];
        AssertSlots(new[] { 4.0, 1.0, 1.0, 1.0, 3.0, 2.0, 2.0 }, moon);
        Assert.Equal(60000, moon.SpaceAltitudeThreshold, 6);
    }

    private static void AssertSlots(double[] expected, BodyScienceValues v)
    {
        var actual = new[] { v.Landed, v.Splashed, v.FlyingLow, v.FlyingHigh, v.InSpaceLow, v.InSpaceHigh, v.Recovery };
        for (var i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i], 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_every_experiment_module_resolves_to_an_experiment()
    {
        var root = KspCorpus.InstallRootRequired;
        // The base game's parts only (expansions are out of scope; their experiments live in their own ScienceDefs.cfg).
        var parts = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Item1.Parts.ToList();
        var catalogue = ExperimentCatalogue.FromInstall(root, Dictionary(root));
        var byPart = ScienceExperimentModules.BuildByPartName(parts);
        var modules = byPart.Values.SelectMany(m => m).ToList();
        var carriers = ScienceExperimentModules.CarriersByExperiment(byPart);
        _out.WriteLine($"{modules.Count} ModuleScienceExperiment modules over {byPart.Count} of {parts.Count} parts; {carriers.Count} of {catalogue.All.Count} experiments have a carrying part");
        foreach (var kv in carriers.OrderBy(k => k.Key, StringComparer.Ordinal))
            _out.WriteLine($"  {kv.Key}: {kv.Value.Count} parts");
        // Base game: 36 modules over 28 of 358 parts (24 parts with one, the 4 EVA suits with three each).
        Assert.Equal(28, byPart.Count);
        Assert.Equal(36, modules.Count);
        Assert.Equal(13, carriers.Count);
        Assert.Equal(0, modules.Count(m => m.SituationMask != null)); // the suits' situationMask keys sit on other modules, not on these
        // The five with no carrying part are the asteroid and four comet samples (no asteroids or comets exist yet).
        Assert.Equal(
            new[] { "asteroidSample", "cometSample_intermediate", "cometSample_interstellar", "cometSample_long", "cometSample_short" },
            ExperimentCatalogue.FromText(File.ReadAllText(Path.Combine(root, "GameData", "Squad", "Resources", "ScienceDefs.cfg"))).All.Select(e => e.Id).Where(id => !carriers.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal).ToArray());
        Assert.All(modules, m => Assert.True(m.ExperimentId.Length > 0 && catalogue.Find(m.ExperimentId) != null, "unknown experiment " + m.ExperimentId));
        // The goo canister: a collectable experiment that a person takes from outside.
        var goo = modules.First(m => m.ExperimentId == "mysteryGoo");
        Assert.True(goo.DataIsCollectable);
        Assert.Equal(0.3, goo.TransmitScalar!.Value, 9);
        Assert.Equal(1, goo.UsageReqMaskInternal);
        Assert.Equal(8, goo.UsageReqMaskExternal);
    }
}
