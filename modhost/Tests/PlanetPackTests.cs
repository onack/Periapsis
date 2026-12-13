// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Scene;
using Periapsis.ModHost.Native.Bodies;
// The stand-in assembly's global ConfigNode would shadow the data layer's here (the using directives lose to it).
using DataConfigNode = Periapsis.Data.Config.ConfigNode;
using Periapsis.Sim.Config;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1641: a planet pack's bodies from the body-config mod's system node. The fixture tests use a small system node of our own; the corpus test
/// reads the mod corpus (<c>PERIAPSIS_MOD_CORPUS</c>, its patched config database) on top of the reference install's stock bodies and checks the outer
/// planets pack against its own config values (the names below are the pack's data literals).
/// </summary>
[Collection("NativeWorld")]
public sealed class PlanetPackTests
{
    /// <summary>The folders the corpus tests load (plan 2335): every <c>[ModFact]</c> on them names the same ones.</summary>
    internal static readonly string[] Needs = { "OPM", "Kopernicus" };

    private readonly ITestOutputHelper _out;

    public PlanetPackTests(ITestOutputHelper output) => _out = output;

    private const string StockText = """
        BODY
        {
            id = 1
            name = Star
            mu = 1.1723328E+18
            radius = 261600000
            soi = 1E+18
            parent = 0
        }
        BODY
        {
            id = 2
            name = Giant
            mu = 282528004209995
            radius = 6000000
            soi = 2455985185
            parent = 1
            rotPeriod = 36000
            atmTop = 200000
            atmSeaLevelPressureKPa = 1519.875
            atmMolarMass = 0.0022
            atmAdiabaticIndex = 1.43
            ATM_TEMPERATURE_CURVE
            {
                key = 0 200 0 0
                key = 200000 100 0 0
            }
            sma = 68773560320
            ecc = 0.05
            inc = 1.304
            lpe = 0
            lan = 52
            mna = 0.1
            epoch = 0
        }
        """;

    private const string SystemText = """
        Kopernicus
        {
            Body
            {
                name = Star
                identifier = Pack/Star
                Template
                {
                    name = Star
                }
            }
            Body
            {
                name = Giant
                identifier = Pack/Giant
                Orbit
                {
                    referenceBody = Pack/Star
                }
                Template
                {
                    name = Giant
                }
            }
            Body
            {
                name = NewGiant
                Template
                {
                    name = Giant
                }
                Properties
                {
                    radius = 5300000
                    geeASL = 0.298
                    rotationPeriod = 28500
                    ScienceValues
                    {
                        landedDataValue = 30
                        flyingAltitudeThreshold = 275000
                    }
                }
                Orbit
                {
                    referenceBody = Star
                    color = 0.870588,0.721569,0.529412,1
                    inclination = 2.02
                    eccentricity = 0.0534
                    semiMajorAxis = 125798522368
                    longitudeOfAscendingNode = 184
                    argumentOfPeriapsis = 0
                    meanAnomalyAtEpoch = 2.88114666938782
                    epoch = 359.28
                }
            }
            Body
            {
                name = Moon
                Template
                {
                    name = Giant
                    removeAtmosphere = true
                }
                Properties
                {
                    radius = 100000
                    geeASL = 0.05
                    tidallyLocked = true
                }
                Orbit
                {
                    referenceBody = NewGiant
                    semiMajorAxis = 20000000
                    eccentricity = 0
                    inclination = 0
                }
            }
        }
        """;

    private static (ConfigFile Stock, DataConfigNode System) Fixture()
    {
        var stock = ConfigParser.Parse(StockText).File!;
        var system = ConfigParser.Parse(SystemText).File!.Nodes.Single();
        return (stock, system);
    }

    [Fact]
    public void A_new_body_takes_its_template_and_the_config_values()
    {
        var (stock, system) = Fixture();
        var warnings = new List<string>();
        var text = ConfigWriter.WriteToString(KopernicusBodies.Apply(stock, system, new List<string>(), warnings));
        Assert.Empty(warnings);
        var catalogue = BodyCatalogueConfig.Parse(text);
        Assert.Equal(4, catalogue.Bodies.Count);
        var giant = catalogue.Bodies.Values.Single(b => b.Name == "NewGiant");
        Assert.Equal(3, giant.Id);
        Assert.Equal(1, giant.ParentId);
        Assert.True(System.Math.Abs(giant.EquatorialRadius!.Value - 5300000) < 1e-6);
        Assert.True(System.Math.Abs(giant.Mu - 0.298 * 9.80665 * 5300000.0 * 5300000.0) < 1.0);
        Assert.True(System.Math.Abs(giant.RotationPeriod!.Value - 28500) < 1e-9);
        var e = giant.Ephemeris!.Value.Elements;
        Assert.True(System.Math.Abs(e.SemiMajorAxis - 125798522368) < 1e-3);
        Assert.True(System.Math.Abs(e.Eccentricity - 0.0534) < 1e-12);
        Assert.True(System.Math.Abs(e.InclinationDegrees - 2.02) < 1e-9);
        Assert.True(System.Math.Abs(e.LongitudeOfAscendingNodeDegrees - 184) < 1e-9);
        Assert.True(System.Math.Abs(e.MeanAnomaly - 2.88114666938782) < 1e-12);
        Assert.True(System.Math.Abs(e.Epoch - 359.28) < 1e-9);
        // Sphere of influence a (mu / mu_parent)^0.4; atmosphere kept from the template; map colour from the orbit colour.
        Assert.True(System.Math.Abs(giant.SphereOfInfluenceRadius - 125798522368 * System.Math.Pow(giant.Mu / 1.1723328E+18, 0.4)) < 1.0);
        Assert.True(catalogue.Atmospheres.ContainsKey(3));
        Assert.True(System.Math.Abs(giant.MapColour![0] - 0.870588) < 1e-9);
    }

    [Fact]
    public void A_tidally_locked_moon_without_air_turns_once_per_orbit()
    {
        var (stock, system) = Fixture();
        var catalogue = BodyCatalogueConfig.Parse(ConfigWriter.WriteToString(KopernicusBodies.Apply(stock, system, new List<string>(), new List<string>())));
        var moon = catalogue.Bodies.Values.Single(b => b.Name == "Moon");
        var giant = catalogue.Bodies.Values.Single(b => b.Name == "NewGiant");
        Assert.Equal(giant.Id, moon.ParentId);
        Assert.False(catalogue.Atmospheres.ContainsKey(moon.Id));
        Assert.Null(moon.AtmosphereTopAltitude);
        var period = 2 * System.Math.PI * System.Math.Sqrt(System.Math.Pow(20000000, 3) / giant.Mu);
        Assert.True(System.Math.Abs(moon.RotationPeriod!.Value - period) < 1e-6);
    }

    [Fact]
    public void Colours_read_in_every_form_the_configs_write()
    {
        Assert.Equal(new[] { 1.0, 0.0, 0.5 }, KopernicusBodies.ParseColour("1,0,0.5,1"));
        Assert.Equal(new[] { 1.0, 0.0, 0.0 }, KopernicusBodies.ParseColour("255,0,0,255"));
        Assert.Equal(new[] { 1.0, 1.0, 1.0 }, KopernicusBodies.ParseColour("#ffffff"));
        Assert.Equal(new[] { 1.0, 0.0, 0.0 }, KopernicusBodies.ParseColour("RGBA(255, 0, 0, 255)"));
        Assert.Null(KopernicusBodies.ParseColour("red"));
    }

    /// <summary>The outer planets pack on the corpus: every body built, the orbits, one atmosphere and the moved stock body against the pack's configs.</summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void The_outer_planets_pack_builds_from_the_corpus()
    {
        var corpus = ModTier.Root(Needs);
        var dataDirectory = StockInstall.Root is { } install ? Path.Combine(install, "KSP_x64_Data") : null;
        if (corpus is null || dataDirectory is null || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        var database = ConfigDatabase.Build(Path.Combine(corpus, "GameData"));
        var stock = StockBodyConfigGenerator.Generate(Periapsis.Data.Scene.BodyCatalogue.BuildFromInstall(dataDirectory), dataDirectory);
        var infos = new List<string>();
        var warnings = new List<string>();
        var text = new KopernicusBodies().Extend(stock, database, infos, warnings);
        Assert.NotNull(text);
        foreach (var line in infos.Concat(warnings))
            _out.WriteLine(line);
        var catalogue = BodyCatalogueConfig.Parse(text!);
        foreach (var b in catalogue.Bodies.Values.OrderBy(b => b.Id))
            _out.WriteLine($"{b.Id} {b.Name} parent={b.ParentId} R={b.EquatorialRadius} mu={b.Mu:G6} soi={b.SphereOfInfluenceRadius:G6} sma={b.Ephemeris?.Elements.SemiMajorAxis:G6} atm={catalogue.Atmospheres.ContainsKey(b.Id)}");
        Assert.Empty(warnings);
        Assert.Equal(17 + 15, catalogue.Bodies.Count);
        // Every new body has a map colour (its orbit colour, in whichever of the three forms its config writes).
        Assert.Equal(15, catalogue.Bodies.Values.Count(b => b.Id > 17 && b.MapColour is not null));
        var byName = catalogue.Bodies.Values.ToDictionary(b => b.Name!);
        var sarnus = byName["Sarnus"];
        var e = sarnus.Ephemeris!.Value.Elements;
        Assert.Equal(1, sarnus.ParentId);
        Assert.True(System.Math.Abs(e.SemiMajorAxis - 125798522368) < 1e-3);
        Assert.True(System.Math.Abs(e.Eccentricity - 0.0534) < 1e-12);
        Assert.True(System.Math.Abs(e.InclinationDegrees - 2.02) < 1e-9);
        Assert.True(System.Math.Abs(e.LongitudeOfAscendingNodeDegrees - 184) < 1e-9);
        Assert.True(System.Math.Abs(e.MeanAnomaly - 2.88114666938782) < 1e-12);
        Assert.True(System.Math.Abs(sarnus.EquatorialRadius!.Value - 5300000) < 1e-6);
        Assert.True(System.Math.Abs(sarnus.Mu / (5300000.0 * 5300000.0) / 9.80665 - 0.298) < 1e-9);
        // The pack moves the stock outermost dwarf planet to a moon of its first giant.
        var moved = byName["Eeloo"];
        Assert.Equal(sarnus.Id, moved.ParentId);
        Assert.True(System.Math.Abs(moved.Ephemeris!.Value.Elements.SemiMajorAxis - 19105978) < 1e-6);
        // An atmosphere moon: sea-level pressure and top from its config.
        var tekto = byName["Tekto"];
        Assert.Equal(sarnus.Id, tekto.ParentId);
        var air = catalogue.Atmospheres[tekto.Id];
        Assert.True(System.Math.Abs(air.TopAltitude - 95000) < 1e-9);
        var sea = air.SampleAltitude(0);
        _out.WriteLine($"Tekto air at 0 m: p={sea.Pressure} T={sea.Temperature} rho={sea.Density}; at 20 km: p={air.SampleAltitude(20000).Pressure}");
        Assert.True(System.Math.Abs(sea.Pressure!.Value - 124.62975) / 124.62975 < 0.01 || System.Math.Abs(sea.Pressure!.Value - 124629.75) / 124629.75 < 0.01);

        // Plan 1661: every pack body against its own config: radius, the orbit's parent and elements, the atmosphere's top, and the sky colour
        // (`lightColor`) on every body with air. Counts with denominators in the output.
        var system = database.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
        int checkedValues = 0, mismatches = 0, skies = 0, airBodies = 0;
        void Check(string body, string what, double? config, double? ours, double relative = 1e-9)
        {
            if (config is not double c)
                return;
            checkedValues++;
            if (ours is not double o || System.Math.Abs(o - c) > relative * System.Math.Max(1.0, System.Math.Abs(c)))
            {
                mismatches++;
                _out.WriteLine($"MISMATCH {body} {what}: config {c}, ours {ours}");
            }
        }
        double? D(Periapsis.Data.Config.ConfigNode? n, string key) => n?.GetValues(key) is { Count: > 0 } v
            && double.TryParse(v[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
        var packBodies = system.Nodes.Where(n => n.Name == "Body").Select(n => (Name: n.GetValues("name")[0].Trim(), Node: n))
            .Where(b => b.Name is "Eeloo" || byName.TryGetValue(b.Name, out var r) && r.Id > 17).ToList();
        foreach (var (name, config) in packBodies)
        {
            var ours = byName[name];
            var props = config.Nodes.FirstOrDefault(n => n.Name == "Properties");
            var orbit = config.Nodes.FirstOrDefault(n => n.Name == "Orbit");
            var atmosphere = config.Nodes.FirstOrDefault(n => n.Name == "Atmosphere");
            Check(name, "radius", D(props, "radius"), ours.EquatorialRadius);
            if (ours.Ephemeris is { } eph)
            {
                Check(name, "sma", D(orbit, "semiMajorAxis"), eph.Elements.SemiMajorAxis);
                Check(name, "ecc", D(orbit, "eccentricity"), eph.Elements.Eccentricity);
                Check(name, "inc", D(orbit, "inclination"), eph.Elements.InclinationDegrees);
                Check(name, "lan", D(orbit, "longitudeOfAscendingNode"), eph.Elements.LongitudeOfAscendingNodeDegrees);
            }
            if (orbit?.GetValues("referenceBody") is { Count: > 0 } reference && byName.TryGetValue(reference[0].Trim(), out var parentBody))
                Check(name, "parent", parentBody.Id, ours.ParentId);
            if (D(atmosphere, "altitude") is double top)
            {
                airBodies++;
                Check(name, "atmTop", top, catalogue.Atmospheres.TryGetValue(ours.Id, out var a) ? a.TopAltitude : null);
                if (atmosphere!.GetValues("lightColor") is { Count: > 0 } light && KopernicusBodies.ParseColour(light[0]) is { } wave)
                {
                    skies++;
                    Check(name, "sky R", wave[0], ours.AtmosphereVisual?.WavelengthRMicrometres);
                    Check(name, "sky G", wave[1], ours.AtmosphereVisual?.WavelengthGMicrometres);
                    Check(name, "sky B", wave[2], ours.AtmosphereVisual?.WavelengthBMicrometres);
                }
            }
        }
        _out.WriteLine($"pack walk: {packBodies.Count} bodies, {checkedValues} config values checked, {mismatches} mismatches; air on {airBodies}, sky colour on {skies}");
        Assert.Equal(16, packBodies.Count);
        Assert.Equal(0, mismatches);
        Assert.Equal(5, skies);
    }

    private static readonly Periapsis.Data.Science.BodyScienceValues GiantScience = new("Giant", 1, 2, 3, 4, 5, 6, 7, 18000, 1000000);

    /// <summary>Plan 1643: a body's ScienceValues keys over its template's block; a body with no block takes the template's under its own name.</summary>
    [Fact]
    public void Science_values_take_the_config_keys_over_the_template_block()
    {
        var (_, system) = Fixture();
        var stock = new Dictionary<string, Periapsis.Data.Science.BodyScienceValues> { ["Giant"] = GiantScience };
        var warnings = new List<string>();
        var science = KopernicusBodies.ApplyScience(stock, system, warnings);
        Assert.Empty(warnings);
        var giant = science["NewGiant"];
        Assert.Equal("NewGiant", giant.BodyName);
        Assert.True(System.Math.Abs(giant.Landed - 30) < 1e-12);
        Assert.True(System.Math.Abs(giant.FlyingAltitudeThreshold - 275000) < 1e-9);
        Assert.True(System.Math.Abs(giant.Splashed - 2) < 1e-12);
        Assert.True(System.Math.Abs(giant.SpaceAltitudeThreshold - 1000000) < 1e-9);
        var moon = science["Moon"];
        Assert.True(System.Math.Abs(moon.InSpaceHigh - 6) < 1e-12);
        Assert.Equal("Moon", moon.BodyName);
    }

    /// <summary>Plan 1643: every new outer-planets body has a science block, and the first giant's matches its config.</summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void The_outer_planets_pack_science_values_from_the_corpus()
    {
        var corpus = ModTier.Root(Needs);
        var dataDirectory = StockInstall.Root is { } install ? Path.Combine(install, "KSP_x64_Data") : null;
        if (corpus is null || dataDirectory is null || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        var database = ConfigDatabase.Build(Path.Combine(corpus, "GameData"));
        var stock = Periapsis.Data.Science.BodyScienceReader.ReadFromDataDirectory(dataDirectory);
        var warnings = new List<string>();
        var science = new KopernicusBodies().ExtendScience(stock, database, warnings)!;
        foreach (var w in warnings)
            _out.WriteLine(w);
        Assert.Empty(warnings);
        _out.WriteLine($"science blocks: stock {stock.Count}, with the pack {science.Count}");
        foreach (var name in new[] { "Sarnus", "Hale", "Ovok", "Slate", "Tekto", "Urlum", "Polta", "Priax", "Tal", "Wal", "Neidon", "Thatmo", "Nissee", "Plock", "Karen" })
            Assert.True(science.ContainsKey(name), name);
        var sarnus = science["Sarnus"];
        Assert.True(System.Math.Abs(sarnus.Landed - 30) < 1e-12);
        Assert.True(System.Math.Abs(sarnus.FlyingLow - 13) < 1e-12);
        Assert.True(System.Math.Abs(sarnus.InSpaceHigh - 7) < 1e-12);
        Assert.True(System.Math.Abs(sarnus.FlyingAltitudeThreshold - 275000) < 1e-9);
        Assert.True(System.Math.Abs(sarnus.SpaceAltitudeThreshold - 3500000) < 1e-9);
    }

    /// <summary>
    /// Plan 1645: the outer planets pack's surfaces from its bundle: terrain on every body with a height map, the height map term equal to the config's
    /// offset + deformity x grey at sample points, a biome everywhere on a biome map, the ringed bodies' rings, the colour maps, the display names, and the
    /// ids the same as the body catalogue's.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void The_outer_planets_pack_surfaces_from_the_corpus()
    {
        var corpus = ModTier.Root(Needs);
        var dataDirectory = StockInstall.Root is { } install ? Path.Combine(install, "KSP_x64_Data") : null;
        if (corpus is null || dataDirectory is null || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        var database = ConfigDatabase.Build(Path.Combine(corpus, "GameData"));
        var system = database.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
        var infos = new List<string>();
        var warnings = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var surfaces = KopernicusSurfaces.Read(system, database, infos, warnings);
        _out.WriteLine($"read in {clock.ElapsedMilliseconds} ms");
        foreach (var line in infos.Concat(warnings))
            _out.WriteLine(line);
        Assert.Empty(warnings);

        // Ids agree with the catalogue the body text gives.
        var stock = StockBodyConfigGenerator.Generate(Periapsis.Data.Scene.BodyCatalogue.BuildFromInstall(dataDirectory), dataDirectory);
        var text = new KopernicusBodies().Extend(stock, database, new List<string>(), new List<string>())!;
        var catalogue = BodyCatalogueConfig.Parse(text);
        var idByName = catalogue.Bodies.Values.ToDictionary(b => b.Name!, b => b.Id);
        foreach (var s in surfaces)
            Assert.Equal(idByName[s.BodyName], s.BodyId);
        Assert.Equal(15, surfaces.Count);
        Assert.Equal("Sarnus", catalogue.Bodies[idByName["Sarnus"]].DisplayName);
        Assert.Equal(15, catalogue.Bodies.Values.Count(b => b.Id > 17 && b.DisplayName is not null));

        // Terrain: every body whose config has an enabled height map has a height map term; the term is offset + deformity x grey.
        var withMap = system.Nodes.Where(n => n.Name == "Body" && n.Nodes.Any(p => p.Name == "PQS" && p.Nodes.Any(m => m.Name == "Mods" && m.Nodes.Any(v => v.Name == "VertexHeightMap"))))
            .Select(n => n.GetValues("name")[0].Trim()).ToList();
        var byName = surfaces.ToDictionary(s => s.BodyName);
        int checkedPoints = 0;
        foreach (var name in withMap)
        {
            var term = byName[name].Terrain!.Terms.OfType<HeightMapTerm>().Single();
            var mod = system.Nodes.First(n => n.Name == "Body" && n.GetValues("name")[0].Trim() == name).Nodes.First(p => p.Name == "PQS").Nodes.First(m => m.Name == "Mods").Nodes.First(v => v.Name == "VertexHeightMap");
            var deformity = double.Parse(mod.GetValues("deformity")[0], System.Globalization.CultureInfo.InvariantCulture);
            var offset = mod.GetValues("offset") is { Count: > 0 } o ? double.Parse(o[0], System.Globalization.CultureInfo.InvariantCulture) : 0.0;
            double min = double.MaxValue, max = double.MinValue;
            for (var lat = -80; lat <= 80; lat += 20)
                for (var lon = -180; lon < 180; lon += 30)
                {
                    var la = lat * System.Math.PI / 180;
                    var lo = lon * System.Math.PI / 180;
                    var x = System.Math.Cos(la) * System.Math.Cos(lo);
                    var y = System.Math.Cos(la) * System.Math.Sin(lo);
                    var z = System.Math.Sin(la);
                    var h = term.Metres(x, y, z);
                    Assert.True(System.Math.Abs(h - (offset + deformity * term.Grey(la, lo))) < 1e-6);
                    Assert.InRange(h, offset - 1e-6, offset + deformity + 1e-6);
                    min = System.Math.Min(min, h); max = System.Math.Max(max, h);
                    checkedPoints++;
                }
            _out.WriteLine($"{name}: deformity {deformity}, map {term.Width}x{term.Height}, height at 117 points {min:F0}..{max:F0} m, total max {byName[name].Terrain!.MaximumPossibleMetres():F0} m");
            Assert.True(max - min > 0.05 * deformity, $"{name}: the map is flat at the sample points");
        }
        _out.WriteLine($"height map points checked: {checkedPoints}");
        Assert.Equal(11, withMap.Count);

        // Biomes: every texel names a listed biome.
        foreach (var s in surfaces.Where(s => s.Biomes is not null))
        {
            var map = s.Biomes!;
            var unmatched = 0;
            for (var y = 0; y < map.Height; y += 7)
                for (var x = 0; x < map.Width; x += 7)
                    if (map.AttributeIndexAtTexel(x, y) < 0) unmatched++;
            Assert.Equal(0, unmatched);
        }
        _out.WriteLine($"biome maps: {surfaces.Count(s => s.Biomes is not null)} of {surfaces.Count}");

        // Rings: Sarnus and Urlum, radii in body radii x the config's units / 1000.
        var ringed = surfaces.Where(s => s.Rings.Count > 0).Select(s => s.BodyName).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "Sarnus", "Urlum" }, ringed);
        var ring = byName["Sarnus"].Rings[0];
        Assert.True(System.Math.Abs(ring.InnerRadiusMetres - 1.25 * 5300000) < 1e-3, ring.InnerRadiusMetres.ToString());
        Assert.NotNull(ring.Strip);
        // Plan 1664: the ring's shading keys (lit, penumbra 10, the shadow cast by the body's radius, a see-through strip), and the five rim ramps.
        Assert.False(ring.Unlit);
        Assert.True(System.Math.Abs(ring.PenumbraMultiplier - 10) < 1e-9);
        Assert.True(System.Math.Abs(ring.BodyRadiusMetres - 5300000) < 1e-3);
        Assert.Contains(ring.Strip!.Rgba.Where((_, i) => i % 4 == 3), a => a < 255);
        var rims = surfaces.Where(s => s.Rim is not null).Select(s => s.BodyName).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "Neidon", "Sarnus", "Tekto", "Thatmo", "Urlum" }, rims);
        Assert.Equal(3, byName["Sarnus"].Rim!.Keys.Count);
        Assert.Equal(15, surfaces.Count(s => s.ColourMap is not null));
    }

    /// <summary>Plan 1664: a scaled material's ramp is read sorted, with the material's rim keys or the defaults, and a colour's alpha from its fourth channel.</summary>
    [Fact]
    public void A_rim_ramp_and_a_colour_alpha_are_read()
    {
        var body = ConfigParser.Parse("""
            Body
            {
                ScaledVersion
                {
                    Material
                    {
                        rimBlend = 0.5
                        Gradient
                        {
                            1.0 = 0,0,0,1
                            0.0 = 1,0.5,0.25,1
                        }
                    }
                }
            }
            """).File!.Nodes.Single();
        var rim = KopernicusSurfaces.ReadRim(body)!;
        Assert.Equal(2, rim.Keys.Count);
        Assert.True(rim.Keys[0].Position < 1e-9 && System.Math.Abs(rim.Keys[0].Rgba[1] - 0.5) < 1e-9);
        Assert.True(System.Math.Abs(rim.Blend - 0.5) < 1e-9);
        Assert.True(System.Math.Abs(rim.Power - KopernicusSurfaces.DefaultRimPower) < 1e-9);
        Assert.True(System.Math.Abs(KopernicusSurfaces.ColourAlpha("1,1,1,0.4") - 0.4) < 1e-9);
        Assert.True(System.Math.Abs(KopernicusSurfaces.ColourAlpha("RGBA(10,10,10,51)") - 0.2) < 1e-9);
        Assert.True(System.Math.Abs(KopernicusSurfaces.ColourAlpha("1,1,1") - 1) < 1e-9);
    }

    /// <summary>
    /// Plan 1645: through the elevation catalogue of the corpus install (the installed source found like any mod), an outer moon has terrain, contact
    /// follows its ground (not the datum sphere), the sampler's height is the terrain's, and the biome lookup names one of its config's biomes.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void An_outer_moon_has_ground_and_biomes_through_the_elevation_catalogue()
    {
        var corpus = ModTier.Root(Needs);
        if (corpus is null || !File.Exists(Path.Combine(corpus, "KSP_x64_Data", "sharedassets9.assets")) || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        NativeBodySources.Install();
        Assert.Contains(BodySystemSources.Installed, s => s is KopernicusBodies);
        var catalogue = BodyElevationCatalog.Load(corpus, _out.WriteLine, _out.WriteLine);
        Assert.NotNull(catalogue);
        var system = ConfigDatabase.ForInstall(corpus).TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
        var ovok = KopernicusSurfaces.BodyIds(system)["Ovok"];
        var sampler = catalogue!.Sampler;
        Assert.True(sampler.HasTerrain(ovok));
        Assert.False(sampler.FloorsContactAtDatum(ovok));
        var terrain = sampler.GetProceduralTerrain(ovok)!;
        var names = new HashSet<string> { "Macula Oblongata", "Tasi Region", "Scarring" };
        for (var lat = -60; lat <= 60; lat += 30)
            for (var lon = -150; lon <= 150; lon += 60)
            {
                var la = lat * System.Math.PI / 180;
                var lo = lon * System.Math.PI / 180;
                Assert.True(sampler.TryGetElevationMetres(ovok, la, lo, out var h));
                Assert.True(System.Math.Abs(h - terrain.ElevationMetres(la, lo)) < 1e-6);
                var biome = catalogue.Biomes!.Lookup(ovok, la, lo);
                Assert.NotNull(biome);
                Assert.Contains(biome!.Value.Name, names);
            }
    }

    /// <summary>
    /// Plan 1645: flights into the outer planets pack's spheres on the corpus's bodies (moving ephemerides, the world's own rails warp with its sphere search):
    /// a craft on a star-centred path meeting the ringed giant is handed to it, and a craft orbiting the giant on a path meeting one of its moons is handed
    /// to the moon, which it then passes near the miss distance asked for.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void Flights_into_an_outer_planet_and_its_moon_are_handed_over()
    {
        var corpus = ModTier.Root(Needs);
        var dataDirectory = StockInstall.Root is { } install ? Path.Combine(install, "KSP_x64_Data") : null;
        if (corpus is null || dataDirectory is null || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        var database = ConfigDatabase.Build(Path.Combine(corpus, "GameData"));
        var stock = StockBodyConfigGenerator.Generate(Periapsis.Data.Scene.BodyCatalogue.BuildFromInstall(dataDirectory), dataDirectory);
        var text = new KopernicusBodies().Extend(stock, database, new List<string>(), new List<string>())!;
        var bodies = BodyCatalogueConfig.Parse(text).ToList();
        var byName = bodies.ToDictionary(b => b.Name!);
        var star = bodies.First(b => b.ParentId is null).Id;

        (int Body, double Closest, int Steps) Fly(int fromId, int toId, double te, double miss, double closing, double lead)
        {
            var from = bodies.First(b => b.Id == fromId);
            var to = bodies.First(b => b.Id == toId);
            Assert.True(Periapsis.Sim.Orbit.TargetApproach.TryBodyRelative(bodies, fromId, toId, te, out var p, out var v));
            var approach = v.Normalized * -closing;
            var state = new Periapsis.Sim.Orbit.StateVector(p + p.Normalized * miss, v + approach);
            var elements = Periapsis.Sim.Orbit.TwoBody.ReelementiseAbout(from.Mu, state, te, fromId);
            var start = te - lead;
            var world = new Periapsis.Sim.World.World(bodies, Periapsis.Sim.Bodies.BodyPropagator.ComputePositions(bodies, start), start);
            world.AddVessel(new Periapsis.Sim.Vessel.RailsVessel(fromId, elements, start, "Probe"));
            var closest = double.MaxValue;
            var steps = 0;
            while (world.UniversalTime < te + lead && steps < 100_000)
            {
                world.AdvanceRails(lead / 200.0, lead / 2000.0);
                steps++;
                var vessel = world.Vessels[0].Vessel;
                if (vessel.DominantBodyId == toId)
                    closest = System.Math.Min(closest, vessel.RelativeState(to.Mu).Position.Magnitude);
            }
            return (world.Vessels[0].Vessel.DominantBodyId == toId || closest < double.MaxValue ? toId : world.Vessels[0].Vessel.DominantBodyId, closest, steps);
        }

        var sarnus = byName["Sarnus"];
        var toGiant = Fly(star, sarnus.Id, 2.0e8, 0.3 * sarnus.SphereOfInfluenceRadius, 3000.0, 2.0e6);
        _out.WriteLine($"star -> Sarnus: handed to {toGiant.Body}, closest {toGiant.Closest:F0} m of SOI {sarnus.SphereOfInfluenceRadius:F0} m in {toGiant.Steps} steps");
        Assert.Equal(sarnus.Id, toGiant.Body);
        Assert.True(toGiant.Closest < sarnus.SphereOfInfluenceRadius);

        var tekto = byName["Tekto"];
        var miss = tekto.EquatorialRadius!.Value + 100_000.0;
        var toMoon = Fly(sarnus.Id, tekto.Id, 3.0e7, miss, 400.0, 2.0e5);
        _out.WriteLine($"Sarnus -> Tekto: handed to {toMoon.Body}, closest {toMoon.Closest:F0} m (asked {miss:F0} m, SOI {tekto.SphereOfInfluenceRadius:F0} m)");
        Assert.Equal(tekto.Id, toMoon.Body);
        Assert.InRange(toMoon.Closest, tekto.EquatorialRadius!.Value, tekto.SphereOfInfluenceRadius);
    }

    /// <summary>
    /// Plan 1646: the pack's sea moon has a sea: its config has an <c>Ocean</c> node (its template's own sea is removed), so it is the one body of the pack
    /// with <see cref="BodySurface.HasOcean"/>; the elevation catalogue floors contact at its datum (the water path takes over below it) and the heads'
    /// rule draws water there. A dry moon keeps contact on its ground.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void The_sea_moon_of_the_outer_planets_pack_has_a_sea()
    {
        var corpus = ModTier.Root(Needs);
        if (corpus is null || !File.Exists(Path.Combine(corpus, "KSP_x64_Data", "sharedassets9.assets")) || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        var catalogue = BodyElevationCatalog.Load(corpus, _out.WriteLine, _out.WriteLine);
        Assert.NotNull(catalogue);
        var system = ConfigDatabase.ForInstall(corpus).TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
        var ids = KopernicusSurfaces.BodyIds(system);
        var tekto = ids["Tekto"];
        var ovok = ids["Ovok"];
        var withSea = BodySurfaces.Current.Values.Where(s => s.HasOcean).Select(s => s.BodyName).ToList();
        _out.WriteLine($"pack bodies with a sea: {withSea.Count} of {BodySurfaces.Current.Count}: {string.Join(", ", withSea)}");
        Assert.Equal(new[] { "Tekto" }, withSea);
        Assert.Contains(tekto, catalogue!.OceanBodyIds);
        Assert.True(catalogue.Sampler.HasTerrain(tekto));
        Assert.True(catalogue.Sampler.FloorsContactAtDatum(tekto));
        Assert.False(catalogue.Sampler.FloorsContactAtDatum(ovok));
        Assert.True(Periapsis.Data.Geometry.TerrainDisplayRule.IsOceanBody(tekto));
        Assert.False(Periapsis.Data.Geometry.TerrainDisplayRule.IsOceanBody(ovok));
        int total = 0, below = 0;
        for (var lat = -80; lat <= 80; lat += 10)
            for (var lon = -180; lon < 180; lon += 10)
            {
                total++;
                if (catalogue.Sampler.TryGetElevationMetres(tekto, lat * System.Math.PI / 180, lon * System.Math.PI / 180, out var h) && h < 0)
                    below++;
            }
        _out.WriteLine($"Tekto: {below} of {total} sample points below the datum (under the sea)");
    }

    /// <summary>
    /// Plan 1646: the pack's asteroid groups (the body-config mod's <c>Asteroid</c> nodes): one group per <c>Around</c> location, each about a pack body with
    /// its semi-major axis range; a session with spawning on fills each group to its lower limit with rocks orbiting that body inside the range.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void The_outer_planets_pack_asteroid_groups_spawn_around_their_bodies()
    {
        var corpus = ModTier.Root(Needs);
        if (corpus is null || !File.Exists(Path.Combine(corpus, "KSP_x64_Data", "sharedassets9.assets")) || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        var system = ConfigDatabase.ForInstall(corpus).TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
        var warnings = new List<string>();
        var groups = KopernicusAsteroids.Read(system, warnings);
        foreach (var g in groups)
            _out.WriteLine($"group {g.Name} about {g.BodyName}: untracked {g.MinUntracked}..{g.MaxUntracked}, a {g.SemiMajorAxis.Min:F0}..{g.SemiMajorAxis.Max:F0} m, e {g.Eccentricity.Min}..{g.Eccentricity.Max}");
        Assert.Empty(warnings);
        Assert.NotEmpty(groups);
        var sarnus = Assert.Single(groups, g => g.BodyName == "Sarnus");
        Assert.Equal(17225000, sarnus.SemiMajorAxis.Min, 6);
        Assert.Equal(22909250, sarnus.SemiMajorAxis.Max, 6);
        Assert.Equal(4, sarnus.MinUntracked);
        Assert.Equal(8, sarnus.MaxUntracked);

        var result = Periapsis.Sim.Presentation.FlightSessionBootstrap.Create(new Periapsis.Sim.Presentation.FlightSessionRequest { InstallRoot = corpus, SpawnSpaceObjects = true });
        var session = result.Session;
        Assert.Equal(groups.Count, session.SpaceObjectGroups.Count);
        session.RunSpaceObjectPass();
        foreach (var g in groups)
        {
            var body = session.World.Bodies.First(b => b.Name == g.BodyName);
            var rocks = session.World.Vessels.Where(v => v.Kind == Periapsis.Sim.World.VesselKind.SpaceObject && v.SpaceObject is { } a && a.Orbit.BodyRefId == body.Id)
                .Select(v => v.SpaceObject!).ToList();
            _out.WriteLine($"{g.BodyName}: {rocks.Count} rocks after one pass (lower limit {g.MinUntracked})");
            Assert.InRange(rocks.Count, 1, g.MaxUntracked);
            foreach (var r in rocks)
                Assert.InRange(r.Orbit.SemiMajorAxis, g.SemiMajorAxis.Min - 1, g.SemiMajorAxis.Max + 1);
        }
    }

    /// <summary>
    /// Plan 1646: a dropped landing on a pack moon in a whole flight session over the corpus install: the craft is let go 40 m above the ground of a moon whose
    /// terrain comes from the pack's height map, falls, and comes to rest landed and not crashed with its lowest point on the sampled terrain.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("OPM", "Kopernicus")]
    public void A_craft_dropped_on_an_outer_moon_lands_on_its_terrain()
    {
        var corpus = ModTier.Root(Needs);
        if (corpus is null || !File.Exists(Path.Combine(corpus, "KSP_x64_Data", "sharedassets9.assets")) || !Directory.Exists(Path.Combine(corpus, "GameData", "OPM")))
            return;
        var result = Periapsis.Sim.Presentation.FlightSessionBootstrap.Create(new Periapsis.Sim.Presentation.FlightSessionRequest { InstallRoot = corpus });
        var session = result.Session;
        var ovok = session.World.Bodies.First(b => b.Name == "Ovok");
        var sampler = session.ElevationSampler!;
        Assert.True(sampler.HasTerrain(ovok.Id));
        // A place well above the datum, so resting there can only be the pack's ground.
        // The readout's latitude and longitude (what the placement takes) map to the elevation map's through the body-fixed direction.
        double GroundAt(double latDeg, double lonDeg)
        {
            var (la, lo, _) = Periapsis.Sim.Frames.BodyFixedFrame.ToElevationSpherical(
                Periapsis.Sim.Frames.BodyFixedFrame.ToCartesian(latDeg * System.Math.PI / 180, lonDeg * System.Math.PI / 180, 1.0));
            return sampler.TryGetElevationMetres(ovok.Id, la, lo, out var e) ? e : double.NaN;
        }
        var (dropLat, dropLon, dropGround) = (0.0, 0.0, double.MinValue);
        for (var lat = -40; lat <= 40; lat += 4)
            for (var lon = -180; lon < 180; lon += 4)
                if (GroundAt(lat, lon) is var e && e > dropGround)
                    (dropLat, dropLon, dropGround) = (lat, lon, e);
        _out.WriteLine($"drop point {dropLat}, {dropLon}: ground {dropGround:F0} m");
        Assert.True(dropGround > 1000);
        Assert.True(session.DebugLandOnSurface(ovok.Id, dropLat, dropLon, out var message, dropMetres: 40.0), message);
        Assert.False(session.IsLanded);
        var touchdown = double.NaN;
        // Ovok's gravity is small: a 40 m fall takes about half a minute, and the craft may hop before it settles.
        for (var i = 0; i < 240 * 30 && !session.IsCrashed; i++)
        {
            session.Step(1.0 / 30.0);
            if (double.IsNaN(touchdown) && session.IsLanded)
                touchdown = i / 30.0;
            if (i % 300 == 0 && session.BuildFlightHudSnapshot() is { } h)
                _out.WriteLine($"  t {i / 30.0,5:F0} s: radar {h.RadarAltitudeMetres,8:F2} m, surface speed {h.SurfaceSpeedMetresPerSecond:F2} m/s, landed {session.IsLanded}");
        }
        var hud = session.BuildFlightHudSnapshot()!.Value;
        var ground = GroundAt(hud.LatitudeDegrees, hud.LongitudeDegrees);
        _out.WriteLine($"Ovok drop: touchdown after {touchdown:F2} s; landed {session.IsLanded}, crashed {session.IsCrashed}; ground {ground:F1} m, above terrain {hud.AboveTerrainMetres:F2} m, radar {hud.RadarAltitudeMetres:F2} m, surface speed {hud.SurfaceSpeedMetresPerSecond:F3} m/s");
        Assert.False(session.IsCrashed);
        Assert.True(session.IsLanded);
        Assert.False(double.IsNaN(touchdown));
        Assert.True(hud.SurfaceSpeedMetresPerSecond < 0.5);
        // The craft rests on the pack's ground, over a kilometre above the datum: the readout's height over the terrain is zero there.
        Assert.True(ground > 1000);
        Assert.InRange(hud.AboveTerrainMetres, -1.0, 1.0);
        Assert.InRange(hud.SeaLevelAltitudeMetres, ground - 1.0, ground + 30.0);
    }
}
