// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>Plan 347: procedural terrain of the bodies without a height map, and the stored rotation periods.</summary>
public class ProceduralTerrainTests
{
    private static readonly int[] MaplessBodyIds = { 4, 7, 9, 15, 16 };

    private static SerializedFile? LoadAssets()
    {
        var dir = KspCorpus.KspDataDirectory;
        return dir == null ? null : SerializedFile.Parse(File.ReadAllBytes(Path.Combine(dir, "sharedassets9.assets")));
    }

    private static (double Mean, double Sd, double Max) Stats(ProceduralHeightTerm term)
    {
        var values = new List<double>();
        for (int la = -85; la <= 85; la += 2)
            for (int lo = -180; lo < 180; lo += 2)
            {
                var cl = Math.Cos(la * Math.PI / 180);
                values.Add(term.Metres(cl * Math.Cos(lo * Math.PI / 180), cl * Math.Sin(lo * Math.PI / 180), Math.Sin(la * Math.PI / 180)));
            }
        var mean = values.Average();
        return (mean, Math.Sqrt(values.Select(v => (v - mean) * (v - mean)).Average()), values.Max());
    }

    // ---- no install needed -------------------------------------------------------------------------------------------------

    [Fact]
    public void Terms_AddInStoredOrder_AndAreDeterministic()
    {
        var terrain = new ProceduralBodyTerrain(99, new ProceduralHeightTerm[]
        {
            new OffsetTerm(80, -700),
            new RollingNoiseTerm(10, seed: 12, amplitudeMetres: 8000, octaves: 3, persistence: 0.5, frequency: 0.5),
            new OctaveNoiseTerm(19, seed: 111111112, amplitudeMetres: 150, octaves: 6, persistence: 0.5, lacunarity: 2.5, frequency: 4),
        });
        Assert.Equal(new[] { 10, 19, 80 }, terrain.Terms.Select(t => t.Order).ToArray());
        var a = terrain.ElevationMetres(0.3, -1.1);
        Assert.Equal(a, terrain.ElevationMetres(0.3, -1.1));
        Assert.InRange(a, -700, 8000 + 150 - 700);
        Assert.Equal(8000 + 150 - 700, terrain.MaximumPossibleMetres(), 6);
        // Merged from MeanMetres_IsDeterministicAndInsideTheRange: the mean is deterministic and inside the range.
        var mean = new ProceduralBodyTerrain(7, new ProceduralHeightTerm[] { new RollingNoiseTerm(1, 5, 2000, 4, 0.5, 3) });
        var m = mean.MeanMetres();
        Assert.Equal(m, mean.MeanMetres());
        Assert.InRange(m, 400, 1600);
    }

    [Fact]
    public void Seed_ChangesTheField()
    {
        var a = new RollingNoiseTerm(1, 1, 1000, 6, 0.5, 6);
        var b = new RollingNoiseTerm(1, 2, 1000, 6, 0.5, 6);
        int differing = 0;
        for (int i = 0; i < 50; i++)
            if (Math.Abs(a.Metres(Math.Cos(i), Math.Sin(i) * 0.6, 0.8 * Math.Cos(i * 0.3)) - b.Metres(Math.Cos(i), Math.Sin(i) * 0.6, 0.8 * Math.Cos(i * 0.3))) > 1.0)
                differing++;
        Assert.True(differing > 40, $"{differing} of 50 points differ");
    }

    [Fact]
    public void Field_HasNoSeamAtTheDateLineOrPole()
    {
        var terrain = new ProceduralBodyTerrain(99, new ProceduralHeightTerm[] { new RollingNoiseTerm(1, 7, 5000, 8, 0.5, 8) });
        var eps = 1e-6;
        Assert.Equal(terrain.ElevationMetres(0.2, Math.PI), terrain.ElevationMetres(0.2, -Math.PI), 6);
        Assert.Equal(terrain.ElevationMetres(Math.PI / 2, 0.3), terrain.ElevationMetres(Math.PI / 2, -2.0), 6);
        // Continuous: a step of 1 m of arc moves the height by a small amount.
        var step = 1.0 / 60_000.0;
        for (int i = 0; i < 40; i++)
        {
            var la = -1.4 + i * 0.07; var lo = -3.0 + i * 0.15;
            Assert.InRange(Math.Abs(terrain.ElevationMetres(la, lo) - terrain.ElevationMetres(la + step, lo + step + eps)), 0, 5.0);
        }
    }

    [Fact]
    public void PlanetTerm_IsBoundedAndHasALevelFloor()
    {
        var term = new PlanetNoiseTerm(100, 23123, 5000, 4, 0.4, 10, 0.4, 50, 0.5);
        int floor = 0, total = 0;
        double max = 0;
        for (int la = -85; la <= 85; la += 3)
            for (int lo = -180; lo < 180; lo += 3)
            {
                var cl = Math.Cos(la * Math.PI / 180);
                var m = term.Metres(cl * Math.Cos(lo * Math.PI / 180), cl * Math.Sin(lo * Math.PI / 180), Math.Sin(la * Math.PI / 180));
                Assert.InRange(m, 0.0, term.MaximumMetres);
                if (m < 1e-9) floor++;
                max = Math.Max(max, m);
                total++;
            }
        Assert.InRange(floor / (double)total, 0.08, 0.40);
        Assert.InRange(max, 3500, term.MaximumMetres);
    }

    [Fact]
    public void Sampler_UsesTheProceduralTerrain_ForAnyQuery()
    {
        var sampler = BodyElevationSampler.BuildFromBindings(Array.Empty<HeightBinding>());
        Assert.False(sampler.HasTerrain(7));
        Assert.False(sampler.TryGetElevationMetres(7, 0.1, 0.2, out _));
        var terrain = new ProceduralBodyTerrain(7, new ProceduralHeightTerm[] { new RollingNoiseTerm(1, 5, 2000, 4, 0.5, 3) });
        var before = sampler.RenderInputsFingerprint(7);
        sampler.SetProceduralTerrain(7, terrain);
        Assert.True(sampler.HasTerrain(7));
        Assert.True(sampler.TryGetElevationMetres(7, 0.1, 0.2, out var contact));
        Assert.True(sampler.TryGetRenderElevationMetres(7, 0.1, 0.2, out var drawn));
        Assert.Equal(terrain.ElevationMetres(0.1, 0.2), contact, 9);
        Assert.Equal(contact, drawn, 9); // mesh and ground are the same function
        Assert.NotEqual(before, sampler.RenderInputsFingerprint(7)); // terrain caches rebuild
        Assert.Equal(terrain.MaximumPossibleMetres(), sampler.MaximumProceduralElevationMetres(7), 6);
        Assert.Equal(0.0, sampler.MaximumProceduralElevationMetres(5), 9);
    }

    [Fact]
    public void NaturalElevation_IsTheTerrain_AndALevelledSiteFlattensOnTopOfIt()
    {
        var sampler = BodyElevationSampler.BuildFromBindings(Array.Empty<HeightBinding>());
        var terrain = new ProceduralBodyTerrain(7, new ProceduralHeightTerm[] { new RollingNoiseTerm(1, 5, 2000, 4, 0.5, 40) });
        sampler.SetProceduralTerrain(7, terrain);
        const double lat = 0.4, lon = -1.0, radius = 60_000;
        Assert.True(sampler.TryGetNaturalElevationMetres(7, lat, lon, out var natural));
        Assert.Equal(terrain.ElevationMetres(lat, lon), natural, 9);
        sampler.AddSiteFlatten(new BodyElevationSampler.SiteFlatten(7, lat, lon, radius, InnerRadiusMetres: 300, OuterRadiusMetres: 900));
        // The site's centre keeps the ground's own height; the natural query ignores the site; far away both agree.
        Assert.True(sampler.TryGetElevationMetres(7, lat, lon, out var centre));
        Assert.Equal(natural, centre, 6);
        var near = lat + 600.0 / radius;
        Assert.True(sampler.TryGetNaturalElevationMetres(7, near, lon, out var nearNatural));
        Assert.Equal(terrain.ElevationMetres(near, lon), nearNatural, 9);
        Assert.True(sampler.TryGetElevationMetres(7, near, lon, out var nearGround));
        Assert.NotEqual(nearNatural, nearGround, 3); // 600 m out is in the blend band: the flatten has moved it
        var far = lat + 5_000.0 / radius;
        Assert.True(sampler.TryGetElevationMetres(7, far, lon, out var farGround));
        Assert.Equal(terrain.ElevationMetres(far, lon), farGround, 9);
        Assert.False(sampler.TryGetNaturalElevationMetres(1, lat, lon, out _)); // no map and no terrain
    }

    // ---- install-backed (return early when no install is found; AGENTS.md "Install-backed tests") ----------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_MaplessBodies_AreExactlyTheFiveWithNoHeightMap()
    {
        var sf = LoadAssets();
        Assert.NotNull(sf);
        var mapless = ProceduralTerrainReader.ReadMaplessBodies(sf);
        Assert.Equal(MaplessBodyIds, mapless.Keys.OrderBy(k => k).ToArray()); // 5 of 5
        var all = ProceduralTerrainReader.ReadAll(sf);
        // Every solid body but the one with no modifier at all: 15 bodies with a terrain root; the gas giant and the star have none.
        Assert.Equal(15, all.Count);
        Assert.DoesNotContain(1, all.Keys);
        Assert.DoesNotContain(11, all.Keys);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_Terms_HaveSaneStoredParameters_and_the_home_body_noise_term_reproduces_the_recorded_rolling_layer()
    {
        var sf = LoadAssets();
        Assert.NotNull(sf);
        // Merged from Install_HomeBodyNoiseTerm_ReproducesTheRecordedRollingLayer (OBS-2026-10-14 section 1, plan 256): the home body's
        // positive rolling layer has mean 241.6 m and sd 52.9 m.
        var all = ProceduralTerrainReader.ReadAll(sf);
        var home = all[5];
        var homeTerm = home.Terms.OfType<RollingNoiseTerm>().Single();
        var (homeMean, homeSd, _) = Stats(homeTerm);
        Assert.InRange(homeMean, 241.6 - 10, 241.6 + 10);
        Assert.InRange(homeSd, 52.9 - 6, 52.9 + 6);
        int noise = 0, planets = 0, offsets = 0;
        foreach (var (id, terrain) in all)
            foreach (var term in terrain.Terms)
            {
                switch (term)
                {
                    case RollingNoiseTerm r:
                        noise++;
                        Assert.InRange(r.AmplitudeMetres, 50, 30_000);
                        Assert.InRange(r.Octaves, 1, 12);
                        Assert.InRange(r.Persistence, 0.3, 0.9);
                        Assert.InRange(r.Frequency, 0.1, 30);
                        Assert.NotEqual(0, r.Seed);
                        break;
                    case OctaveNoiseTerm o:
                        noise++;
                        Assert.InRange(o.AmplitudeMetres, 50, 30_000);
                        Assert.InRange(o.Octaves, 1, 12);
                        Assert.InRange(o.Persistence, 0.3, 0.9);
                        Assert.InRange(o.Lacunarity, 1.2, 4);
                        Assert.InRange(o.Frequency, 0.5, 30);
                        Assert.NotEqual(0, o.Seed);
                        break;
                    case OffsetTerm: offsets++; break;
                    case PlanetNoiseTerm p:
                        planets++;
                        Assert.Equal(7, id);
                        Assert.InRange(p.AmplitudeMetres, 1000, 20_000);
                        break;
                }
            }
        // 12 + 7 rolling and 8 octave instances corpus-wide, of which the enabled ones are read.
        Assert.Equal(27, noise);
        Assert.Equal(1, planets);
        Assert.Equal(1, offsets);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_MaplessBodies_HaveReliefUpToTheirStoredAmplitudes()
    {
        var sf = LoadAssets();
        Assert.NotNull(sf);
        var sampler = BodyElevationSampler.BuildFromBindings(Array.Empty<HeightBinding>());
        foreach (var (id, terrain) in ProceduralTerrainReader.ReadMaplessBodies(sf))
            sampler.SetProceduralTerrain(id, terrain);
        foreach (var id in MaplessBodyIds)
        {
            Assert.True(sampler.HasTerrain(id));
            double min = double.MaxValue, max = double.MinValue;
            for (int la = -88; la <= 88; la += 4)
                for (int lo = -180; lo < 180; lo += 4)
                {
                    Assert.True(sampler.TryGetElevationMetres(id, la * Math.PI / 180, lo * Math.PI / 180, out var m));
                    Assert.True(double.IsFinite(m));
                    min = Math.Min(min, m); max = Math.Max(max, m);
                }
            var bound = sampler.MaximumProceduralElevationMetres(id);
            Assert.True(max <= bound + 1e-6, $"body {id}: max {max} over the bound {bound}");
            Assert.True(max - min > 0.1 * bound, $"body {id}: relief {max - min} is flat against the bound {bound}");
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Plan609_Install_OnlyTheStarAndTheGasGiantHaveNoTerrain()
    {
        // Plan 609: a body with neither a height map nor procedural terrain has no ground to land on; the contract chain uses that to skip a landing step. Ids 1..17 are the install's bodies.
        var sf = LoadAssets();
        Assert.NotNull(sf);
        var withTerrain = new HashSet<int>(BodyElevationSampler.BodyMapNames.Keys);
        foreach (var id in MaplessBodyIds)
            withTerrain.Add(id);
        var without = Enumerable.Range(1, 17).Where(id => !withTerrain.Contains(id)).ToList();
        Assert.Equal(2, without.Count);
        Assert.Contains(1, without);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_GeneratedBodyConfig_GivesEveryOrbitingBodyAPeriod()
    {
        var dir = KspCorpus.KspDataDirectoryRequired;
        var text = InstallCache.StockBodiesText(dir);
        var periods = new Dictionary<string, double>();
        string? name = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("name = ", StringComparison.Ordinal)) name = line[7..];
            else if (line.StartsWith("rotPeriod = ", StringComparison.Ordinal) && name != null)
                periods[name] = double.Parse(line[12..], CultureInfo.InvariantCulture);
        }
        Assert.Equal(17, periods.Count); // every body; plan 1688: the star too, with its stored period (docs/15 11.1)
        Assert.InRange(periods["Sun"], 432_000 - 1e-6, 432_000 + 1e-6);
        // Plan 667: the home body stores its solar day (21,600 s); the sidereal day written is shorter (docs/15 11.2b).
        Assert.InRange(periods["Kerbin"], 21_549.425 - 1e-3, 21_549.425 + 1e-3);
        Assert.DoesNotContain(100.0, periods.Values); // the placeholder never reaches the config
        // A flagged body turns once per orbit about its parent (public body pages: 52,981 / 544,507 / 901,903 s).
        Assert.InRange(periods["Mun"], 10_000, 1_000_000);
        Assert.InRange(periods["Laythe"], 52_980, 52_982);
        Assert.InRange(periods["Bop"], 544_506, 544_508);
        Assert.InRange(periods["Pol"], 901_902, 901_904);
        Assert.Equal(65_517.859375, periods["Duna"], 6); // flag clear: the stored value
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_RotationFlags_SevenSynchronousBodies_HomeBodyStoresASolarDay_and_the_stored_periods_are_read()
    {
        var sf = LoadAssets();
        Assert.NotNull(sf);
        // Merged from Install_StoredRotationPeriods_AllSeventeenBodies: the stored periods of the 17 bodies.
        var periods = BodyRotationReader.ReadStoredPeriods(sf);
        Assert.Equal(17, periods.Count);
        Assert.Equal(StockBodyConfigGenerator.HomeBodySiderealDaySeconds, periods["Kerbin"]); // the independent value the project already used
        Assert.Equal(4, periods.Values.Count(BodyRotationReader.IsPlaceholder));
        foreach (var kv in periods.Where(k => !BodyRotationReader.IsPlaceholder(k.Value)))
            Assert.InRange(kv.Value, 5_000, 2_000_000);
        var rot = BodyRotationReader.ReadRotations(sf);
        Assert.Equal(17, rot.Count);
        var sync = rot.Where(k => k.Value.Synchronous).Select(k => StockBodyConfigGenerator.GetBodyId(k.Key)).OrderBy(i => i).ToArray();
        Assert.Equal(new[] { 6, 9, 12, 13, 14, 15, 16 }, sync);
        var solar = rot.Where(k => k.Value.StoredIsSolarDay).Select(k => k.Key).ToArray();
        Assert.Equal(new[] { "Kerbin" }, solar);
        Assert.Equal(StockBodyConfigGenerator.HomeBodySiderealDaySeconds, rot["Kerbin"].StoredSeconds);
    }
}
