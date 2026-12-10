// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Data.Scene;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.SpaceObjects;
using Periapsis.Sim.World;
using Xunit;
using OrbitalElements = Periapsis.Sim.Orbit.OrbitalElements;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 799 (docs/41 section 11): comets. The orbit types, classes and spawn rules are the install's <c>CometDefs.cfg</c> (compared with the file in the install tier), the generator keeps every
/// comet inside its type's ranges, the saved form reads back, the effect follows the install's curve and fades, the spawn chance is the install's curve, and a person at a comet takes its own sample.
/// </summary>
public class CometTests
{
    private const double HomeSma = 1.3599840256e10;
    private const int StarId = 0;

    [Fact]
    public void A_comet_captured_by_a_planet_is_placed_about_the_star_by_adding_the_planets_own_position()
    {
        var star = new Periapsis.Sim.Bodies.BodyRecord(1, 1e14, 1e18, null, 6.957e8);
        var planet = new Periapsis.Sim.Bodies.BodyRecord(2, 1e10, 1e12, 1, 6e6,
            new Periapsis.Sim.Bodies.BodyEphemeris(new OrbitalElements(1e7, 0, 0, 0, 0, 0, 0, 1)));
        var bodies = new[] { star, planet };
        var local = new StateVector(new Periapsis.Sim.Math.Vec3(0.0, 2e6, 0.0), new Periapsis.Sim.Math.Vec3(100.0, 0.0, 0.0));

        var about = CometStarFrame.AboutStar(local, planet, id => bodies.FirstOrDefault(b => b.Id == id), 0.0);
        var planetState = TwoBody.StateFromElements(1e14, planet.Ephemeris!.Value.Elements, 0.0);

        Assert.Equal((planetState.Position + local.Position).X, about.Position.X, 3);
        Assert.Equal((planetState.Position + local.Position).Y, about.Position.Y, 3);
        Assert.Equal((planetState.Velocity + local.Velocity).Magnitude, about.Velocity.Magnitude, 6);
        // A comet on a star orbit is returned as it is.
        Assert.Equal(local.Position.Y, CometStarFrame.AboutStar(local, star, id => bodies.FirstOrDefault(b => b.Id == id), 0.0).Position.Y, 9);
    }

    // ---- the install's numbers -------------------------------------------------------------------------------------------------------

    private static double Inv(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static double One(ConfigNode node, string key) => Inv(node.GetValues(key)[0].Trim());

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_orbit_types_and_the_managers_numbers_are_the_files()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var file = ConfigParser.ParseFile(Path.Combine(root, "GameData", "Squad", "Resources", "CometDefs.cfg"));
        Assert.True(file.Success);
        var types = file.File!.Nodes.Where(n => n.Name == "COMET_ORBIT_TYPE").ToList();
        Assert.Equal(CometRules.OrbitTypes.Length, types.Count);
        foreach (var node in types)
        {
            var name = node.GetValues("name")[0].Trim();
            var t = CometRules.TypeOf(name) ?? throw new Xunit.Sdk.XunitException("unknown type " + name);
            Assert.Equal(One(node, "chanceWeight"), t.Weight);
            Assert.Equal(One(node, "inclination1Min"), t.Inclination1Min);
            Assert.Equal(One(node, "inclination1Max"), t.Inclination1Max);
            Assert.Equal(One(node, "inclination1Chance"), t.Inclination1Chance);
            Assert.Equal(One(node, "peMin"), t.PeMin);
            Assert.Equal(One(node, "peMax"), t.PeMax);
            Assert.Equal(node.GetValues("minCometClass")[0].Trim()[0] - 'A', t.MinClass);
            Assert.Equal(node.GetValues("maxCometClass")[0].Trim()[0] - 'A', t.MaxClass);
            var ecc = node.GetValues("useEccentricity").Count > 0;
            Assert.Equal(ecc, t.UseEccentricity);
            if (ecc)
            {
                Assert.Equal(One(node, "eccentricityMin"), t.EccentricityMin);
                Assert.Equal(One(node, "eccentricityMax"), t.EccentricityMax);
            }
            else
            {
                Assert.Equal(One(node, "inclination2Min"), t.Inclination2Min);
                Assert.Equal(One(node, "inclination2MAx"), t.Inclination2Max);
                Assert.Equal(One(node, "apMin"), t.ApMin);
                Assert.Equal(One(node, "apMax"), t.ApMax);
            }
        }

        var manager = file.File.Nodes.Single(n => n.Name == "COMET_MANAGER");
        Assert.Equal(CometRules.SpawnDistanceMin, One(manager, "minSpawnDistance"));
        Assert.Equal(CometRules.SpawnDistanceMax, One(manager, "maxSpawnDistance"));
        Assert.Equal(CometRules.VfxStartMin, One(manager, "minVFXStartDistance"));
        Assert.Equal(CometRules.VfxStartMax, One(manager, "maxVFXStartDistance"));
        Assert.Equal(CometRules.ComaRatioMin, One(manager, "minComaSizeRatio"));
        Assert.Equal(CometRules.ComaRatioMax, One(manager, "maxComaSizeRatio"));
        Assert.Equal(CometRules.TailLengthMin, One(manager, "minTailLengthRatio"));
        Assert.Equal(CometRules.TailLengthMax, One(manager, "maxTailLengthRatio"));
        Assert.Equal(CometRules.TailWidthRatio, One(manager, "maxTailWidthRatio"));
        Assert.Equal(CometRules.IonTailWidthRatio, One(manager, "maxIonTailWidthRatio"));
        Assert.Equal(CometRules.FadePressureKPa, One(manager, "atmospherePressureForVFXFade"));
        Assert.Equal(CometRules.GravityFadeStartAddition, One(manager, "gravityAdditionForVFXFadeStart"));
        Assert.Equal(CometRules.GravityFadeEndMultiplier, One(manager, "gravityMultiplierForVFXFadeEnd"));
        Assert.Equal(CometRules.GravityFadeEndSubtraction, One(manager, "gravitySubtractionForVFXFadeEnd"));

        Assert.Equal(CometRules.LoadRangeMetres, One(manager, "vesselRangeOrbitLoadOverride"));
        Assert.Equal(CometRules.UnloadRangeMetres, One(manager, "vesselRangeOrbitUnloadOverride"));

        // The curves, at their own keys.
        foreach (var key in manager.Nodes.Single(n => n.Name == "maxCometsPerUntrackedObjects").GetValues("key"))
        {
            var p = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal((int)Inv(p[1]), CometRules.MaxComets((int)Inv(p[0])));
        }
        foreach (var key in manager.Nodes.Single(n => n.Name == "spawnChance").GetValues("key"))
        {
            var p = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var x = Inv(p[0]);
            Assert.Equal(Inv(p[1]), CometRules.SpawnChance((int)(x * 1000), 1000), 3);
        }
        foreach (var key in manager.Nodes.Single(n => n.Name == "vfxSizeFromDistance").GetValues("key"))
        {
            var p = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(Inv(p[1]), CometVfx.SizeFromDistance(Inv(p[0])), 5);
        }

        // Plan 1535: geysers and near dust.
        Assert.Equal(CometDetail.GeyserRatioMin, One(manager, "minGeyserRadiusRatio"));
        Assert.Equal(CometDetail.GeyserRatioMax, One(manager, "maxGeyserRadiusRatio"));
        Assert.Equal(CometDetail.GeyserVisibleMetres, One(manager, "geyserVisibleDistance"));
        Assert.Equal(CometDetail.GeyserSizeRadiusMultiplier, One(manager, "geyserSizeRadiusMultiplier"));
        Assert.Equal(CometDetail.NearDustVisibleRadii, One(manager, "nearDustVisibleRadiusMultiplier"));
        Assert.Equal(CometDetail.NearDustRatioMin, One(manager, "minNearDustEmitterRadiusRatio"));
        Assert.Equal(CometDetail.NearDustRatioMax, One(manager, "maxNearDustEmitterRadiusRatio"));
        foreach (var key in manager.Nodes.Single(n => n.Name == "geyserVFXSizeFromDistance").GetValues("key"))
        {
            var p = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(Inv(p[1]), CometDetail.GeyserSizeFromDistance(Inv(p[0])), 5);
        }
        foreach (var key in manager.Nodes.Single(n => n.Name == "nearDustVFXSizeFromDistance").GetValues("key"))
        {
            var p = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(Inv(p[1]), CometDetail.NearDustSizeFromDistance(Inv(p[0])), 5);
        }
    }

    [Fact]
    public void Geysers_show_within_150_km_and_dust_within_ten_radii_and_both_follow_the_star_distance()
    {
        // Merged from A_comet_is_drawn_from_150_km_and_stays_to_151_km_while_a_rock_keeps_its_own_range.
        Assert.Equal(150_000.0, CometRules.DrawRange(true, false, 100_000.0), 6);
        Assert.Equal(151_000.0, CometRules.DrawRange(true, true, 100_000.0), 6);
        Assert.Equal(100_000.0, CometRules.DrawRange(false, true, 100_000.0), 6);
        Assert.Equal(100_000.0, CometRules.DrawRange(false, false, 100_000.0), 6);

        // Merged from Geysers_and_dust_counts_follow_the_radius_and_the_files_ratios_and_each_emitter_is_the_same_every_time.
        for (var seed = 1; seed <= 200; seed++)
        {
            var sample = new CometInfo("intermediate", 6, seed * 7919, 90.0);
            var geysers = CometDetail.GeyserCount(sample);
            var dust = CometDetail.DustCount(sample);
            Assert.InRange(geysers, (int)(90 * CometDetail.GeyserRatioMin), (int)(90 * CometDetail.GeyserRatioMax));
            Assert.InRange(dust, (int)(90 * CometDetail.NearDustRatioMin), (int)(90 * CometDetail.NearDustRatioMax));
            Assert.Equal(geysers, CometDetail.GeyserCount(sample));
            var g = CometDetail.Geyser(sample, 0);
            Assert.Equal(1.0, g.Direction.Magnitude, 9);
            Assert.Equal(g, CometDetail.Geyser(sample, 0));
            var d = CometDetail.Dust(sample, geysers % dust);
            Assert.InRange(d.Distance, CometDetail.DustInnerRadii, CometDetail.NearDustVisibleRadii);
            Assert.InRange(d.Variation, 0.0, 1.0);
        }
        // A bigger nucleus has more of both, on average.
        Assert.True(CometDetail.GeyserCount(new CometInfo("long", 8, 5, 132.0)) >= 13 && CometDetail.GeyserCount(new CometInfo("short", 4, 5, 25.0)) <= 125);

        var comet = new CometInfo("intermediate", 6, 4242, 90.0);
        Assert.True(CometDetail.GeysersVisible(149_999.0));
        Assert.False(CometDetail.GeysersVisible(150_001.0));
        Assert.Equal(0.0, CometDetail.NearDustVisibility(comet, 900.0), 9);
        Assert.Equal(0.0, CometDetail.NearDustVisibility(comet, 5000.0), 9);
        Assert.Equal(1.0, CometDetail.NearDustVisibility(comet, 100.0), 9);
        Assert.InRange(CometDetail.NearDustVisibility(comet, 700.0), 0.01, 0.99);
        var start = CometVfx.StartDistanceRatio(comet) * HomeSma;
        Assert.Equal(0.0, CometDetail.GeyserScale(comet, start * 1.01, HomeSma), 9);
        Assert.Equal(0.0, CometDetail.NearDustScale(comet, start, HomeSma), 9);
        Assert.True(CometDetail.GeyserScale(comet, start * 0.5, HomeSma) > CometDetail.GeyserScale(comet, start * 0.8, HomeSma));
        Assert.Equal(CometDetail.GeyserScale(comet, start * 0.5, HomeSma) * 0.5, CometDetail.GeyserScale(comet, start * 0.5, HomeSma, 0.5), 9);
        Assert.Equal(90.0 * 0.025, CometDetail.GeyserSize(comet), 9);
    }

    // ---- the orbit types and the generator ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_draw_lands_in_an_orbit_type_by_its_chance_weight()
    {
        Assert.Equal("short", CometRules.PickType(0.0).Name);
        Assert.Equal("short", CometRules.PickType(0.4999).Name);
        Assert.Equal("intermediate", CometRules.PickType(0.5001).Name);
        Assert.Equal("intermediate", CometRules.PickType(0.8999).Name);
        Assert.Equal("long", CometRules.PickType(0.9001).Name);
        Assert.Equal("long", CometRules.PickType(0.9899).Name);
        Assert.Equal("interstellar", CometRules.PickType(0.9901).Name);
    }

    [Fact]
    public void Every_generated_comet_is_inside_its_types_ranges_and_reads_back()
    {
        var counts = new Dictionary<string, int>();
        const int n = 3000;
        for (var i = 0; i < n; i++)
        {
            var c = CometGenerator.Generate(20261031, i, 1000.0, StarId, HomeSma);
            var info = c.Comet!.Value;
            var type = CometRules.TypeOf(info.Type)!.Value;
            counts[info.Type] = counts.GetValueOrDefault(info.Type) + 1;
            Assert.True(c.IsComet);
            Assert.Equal(CometRules.PartName, c.PartName);
            Assert.StartsWith("Comet ", c.Name, StringComparison.Ordinal);
            Assert.InRange(info.SizeClass, type.MinClass, type.MaxClass);
            Assert.Equal(info.SizeClass, c.SizeClass);
            Assert.Equal(CometRules.Radius(info.SizeClass), c.RadiusMetres);
            Assert.False(c.IsTracked);

            var o = c.Orbit;
            Assert.Equal(StarId, o.BodyRefId);
            var peRatio = o.SemiMajorAxis * (1.0 - o.Eccentricity) / HomeSma;
            Assert.InRange(peRatio, type.PeMin - 1e-9, type.PeMax + 1e-9);
            Assert.InRange(o.InclinationDegrees, 0.0, 180.0);
            if (type.UseEccentricity)
            {
                Assert.True(o.SemiMajorAxis < 0.0);
                Assert.InRange(o.Eccentricity, type.EccentricityMin - 1e-9, type.EccentricityMax + 1e-9);
            }
            else
            {
                var apRatio = o.SemiMajorAxis * (1.0 + o.Eccentricity) / HomeSma;
                Assert.InRange(apRatio, type.ApMin - 1e-9, type.ApMax + 1e-9);
                Assert.True(o.Eccentricity < 1.0);
            }

            // Where it first appears: the install's spawn distance, on the way in, or just inside its apoapsis when the orbit does not reach that far.
            var r = TwoBody.StateFromElements(1.1723328e18, o, 1000.0).Position.Magnitude / HomeSma;
            var reach = type.UseEccentricity ? double.PositiveInfinity : o.SemiMajorAxis * (1.0 + o.Eccentricity) / HomeSma;
            Assert.True(r <= CometRules.SpawnDistanceMax + 1e-6 && r <= reach + 1e-6, $"comet {i} appears at {r}");
            Assert.True(r >= System.Math.Min(CometRules.SpawnDistanceMin, reach * 0.98) - 1e-6, $"comet {i} appears at {r}");

            Assert.True(AsteroidState.TryFromNode(c.Node, out var back));
            Assert.Equal(c.Comet, back!.Comet);
            Assert.True(ConfigTreeEquality.Equals(c.Node, back.Node));
        }

        // The weights 50 : 40 : 9 : 1 of 100, within sampling noise of 3000 draws.
        Assert.InRange(counts["short"] / (double)n, 0.45, 0.55);
        Assert.InRange(counts["intermediate"] / (double)n, 0.35, 0.45);
        Assert.InRange(counts["long"] / (double)n, 0.06, 0.12);
        Assert.InRange(counts.GetValueOrDefault("interstellar") / (double)n, 0.0, 0.03);

        // Merged from A_comet_is_made_the_same_from_the_same_seed_and_differs_by_index.
        var a = CometGenerator.Generate(5, 12, 100.0, StarId, HomeSma);
        var b = CometGenerator.Generate(5, 12, 100.0, StarId, HomeSma);
        Assert.True(ConfigTreeEquality.Equals(a.Node, b.Node));
        Assert.NotEqual(a.Pid, CometGenerator.Generate(5, 13, 100.0, StarId, HomeSma).Pid);
    }

    [Fact]
    public void An_interstellar_comet_is_hyperbolic_and_appears_on_the_way_in()
    {
        var found = 0;
        for (var i = 0; i < 20000 && found < 5; i++)
        {
            var c = CometGenerator.Generate(77, i, 0.0, StarId, HomeSma);
            if (c.Comet!.Value.Type != "interstellar")
                continue;
            found++;
            Assert.True(c.Orbit.MeanAnomaly < 0.0, "before periapsis");
            var s0 = TwoBody.StateFromElements(1.1723328e18, c.Orbit, 0.0);
            var s1 = TwoBody.StateFromElements(1.1723328e18, c.Orbit, 100.0);
            Assert.True(s1.Position.Magnitude < s0.Position.Magnitude, "falling inward");
            Assert.InRange(c.Comet.Value.SizeClass, 6, 8);
        }
        Assert.True(found >= 3);
    }

    [Fact]
    public void A_comet_of_a_class_has_the_classes_radius_and_a_class_G_one_is_90_metres()
    {
        Assert.Equal(90.0, CometRules.Radius(6));
        Assert.True(CometRules.Radius(4) < CometRules.Radius(5) && CometRules.Radius(5) < CometRules.Radius(6) && CometRules.Radius(6) < CometRules.Radius(7) && CometRules.Radius(7) < CometRules.Radius(8));
        var comet = CometGenerator.GenerateAt(1, 1, 0.0, OrbitalElements.FromSaveDegrees(HomeSma * 3, 0.9, 10, 0, 0, 0, 0.0, StarId), "long", 6);
        Assert.Equal(90.0, comet.RadiusMetres);
        // Density 0.03 t/m3 of the nucleus sphere times a fill share: between 10 % and 100 % of it.
        var sphere = 0.03 * 4.0 / 3.0 * System.Math.PI * 90.0 * 90.0 * 90.0;
        Assert.InRange(comet.MassTonnes, sphere * 0.1 - 1e-6, sphere + 1e-6);
        Assert.Throws<ArgumentException>(() => CometGenerator.GenerateAt(1, 1, 0.0, comet.Orbit, "medium", 6));
    }

    [Fact]
    public void A_comet_node_that_names_an_unknown_type_or_class_is_not_read_as_a_comet()
    {
        var c = CometGenerator.GenerateAt(2, 2, 0.0, OrbitalElements.FromSaveDegrees(HomeSma * 3, 0.9, 10, 0, 0, 0, 0.0, StarId), "short", 5);
        var node = AsteroidState.CloneNode(c.Node);
        var cometNode = node.Nodes.Single(n => n.Name == CometRules.NodeName);
        cometNode.Children.Clear();
        cometNode.Add(new ConfigPair("type", "medium"));
        cometNode.Add(new ConfigPair("class", "F"));
        cometNode.Add(new ConfigPair("seed", "1"));
        cometNode.Add(new ConfigPair("radius", "50"));
        Assert.True(AsteroidState.TryFromNode(node, out var read));
        Assert.False(read!.IsComet);
    }

    // ---- the spawn rule ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_allowance_of_comets_and_the_chance_of_one_follow_the_installs_curves()
    {
        Assert.Equal(1, CometRules.MaxComets(10));
        Assert.Equal(1, CometRules.MaxComets(20)); // 1.33
        Assert.Equal(2, CometRules.MaxComets(40));
        Assert.Equal(3, CometRules.MaxComets(80));
        Assert.Equal(5, CometRules.MaxComets(250));
        Assert.Equal(5, CometRules.MaxComets(1000));
        Assert.Equal(0.1, CometRules.SpawnChance(0, 1), 9);
        Assert.Equal(0.0, CometRules.SpawnChance(1, 1), 9);
        Assert.Equal(0.1, CometRules.SpawnChance(0, 5), 9);
        Assert.Equal(0.065, CometRules.SpawnChance(5, 10), 9);
        Assert.Equal(0.0, CometRules.SpawnChance(0, 0), 9);

        // Merged from About_a_tenth_of_spawns_are_comets_while_none_is_there_and_none_when_the_allowance_is_full.
        var comets = 0;
        const int n = 5000;
        for (var i = 0; i < n; i++)
        {
            if (SpaceObjectScenario.SpawnsComet(20261031, i, 0, SpaceObjectRules.HomeMaxUntracked))
                comets++;
            Assert.False(SpaceObjectScenario.SpawnsComet(20261031, i, 1, SpaceObjectRules.HomeMaxUntracked));
        }
        Assert.InRange(comets / (double)n, 0.08, 0.12);
    }

    // ---- the effect ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_effect_starts_at_the_comets_distance_and_follows_the_installs_curve()
    {
        Assert.Equal(1.0, CometVfx.SizeFromDistance(0.0), 9);
        Assert.Equal(0.0, CometVfx.SizeFromDistance(1.0), 9);
        Assert.Equal(0.0, CometVfx.SizeFromDistance(1.5), 9);
        Assert.Equal(0.948, CometVfx.SizeFromDistance(0.1), 6);
        Assert.Equal(0.182, CometVfx.SizeFromDistance(0.3), 6);
        Assert.Equal(0.0848, CometVfx.SizeFromDistance(0.5), 6);
        var previous = CometVfx.SizeFromDistance(0.1);
        for (var t = 0.11; t < 1.0; t += 0.01)
        {
            var s = CometVfx.SizeFromDistance(t);
            Assert.True(s <= previous + 1e-9 && s >= 0.0, $"t {t}: {s} after {previous}");
            previous = s;
        }

        var comet = CometGenerator.GenerateAt(3, 3, 0.0, OrbitalElements.FromSaveDegrees(HomeSma * 3, 0.9, 10, 0, 0, 0, 0.0, StarId), "intermediate", 6).Comet!.Value;
        var start = CometVfx.StartDistanceRatio(comet);
        Assert.InRange(start, CometRules.VfxStartMin, CometRules.VfxStartMax);
        Assert.True(CometVfx.Shape(comet, start * HomeSma * 1.001, HomeSma).IsNone);
        Assert.True(CometVfx.Shape(comet, start * HomeSma * 0.5, HomeSma).IsNone == false);

        // Close in the coma is the nucleus radius times a ratio in the install's range and the tail 45 to 105 coma radii.
        var near = CometVfx.Shape(comet, 0.05 * HomeSma, HomeSma);
        Assert.InRange(near.ComaRadius / comet.RadiusMetres, CometRules.ComaRatioMin, CometRules.ComaRatioMax * 1.001);
        Assert.InRange(near.TailLength / near.ComaRadius, CometRules.TailLengthMin, CometRules.TailLengthMax);
        Assert.Equal(near.ComaRadius * 2.0, near.TailWidth, 3);
        Assert.Equal(near.TailWidth * CometRules.IonTailWidthRatio, near.IonTailWidth, 3);
        // The effect shrinks as the comet goes out and is switched off by the fade.
        Assert.True(CometVfx.Shape(comet, 0.6 * HomeSma, HomeSma).ComaRadius < near.ComaRadius);
        Assert.True(CometVfx.Shape(comet, 0.05 * HomeSma, HomeSma, fade: 0.0).IsNone);
        Assert.Equal(near.ComaRadius * 0.5, CometVfx.Shape(comet, 0.05 * HomeSma, HomeSma, fade: 0.5).ComaRadius, 3);

        // Merged from The_fades_follow_the_formulas_in_the_files_comments.
        // Gravity: end = |g| * 100 - 20, start = end + 300, strength = (speed - end) / (start - end).
        Assert.Equal(1.0, CometVfx.GravityFade(0.006, 30_000.0), 9);
        Assert.Equal(0.0, CometVfx.GravityFade(1.63, 0.0), 9); // a comet at rest on a moon: end 143
        Assert.Equal((200.0 - 143.0) / 300.0, CometVfx.GravityFade(1.63, 200.0), 9);
        Assert.Equal(0.0, CometVfx.GravityFade(9.81, 500.0), 9); // end 961
        // Pressure: 1 - p / 0.05 kPa through the curve: 1 in vacuum, 0.1 at half, 0 at 50 Pa.
        Assert.Equal(1.0, CometVfx.PressureFade(0.0), 9);
        Assert.Equal(0.1, CometVfx.PressureFade(0.025), 9);
        Assert.Equal(0.0, CometVfx.PressureFade(0.05), 9);
        Assert.Equal(0.0, CometVfx.PressureFade(101.3), 9);
        Assert.Equal(0.5, CometVfx.PressureFade(0.01), 9); // x = 0.8
        Assert.Equal(0.0, CometVfx.Fade(1.63, 0.0, 0.0), 9);
    }

    // ---- in a session --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_tracking_station_calls_a_tracked_comet_a_comet_and_an_unknown_one_an_unknown_object()
    {
        var comet = CometGenerator.GenerateAt(4, 4, 0.0, OrbitalElements.FromSaveDegrees(HomeSma * 3, 0.9, 10, 0, 0, 0, 0.0, StarId), "long", 6);
        var row = new SpaceObjectRow(false, comet.SizeClass, comet.RadiusMetres, comet.MassTonnes, 1000.0, comet.Comet!.Value.Type);
        Assert.Equal("long", row.CometType);
        var entry = new VesselListEntry(1, comet.Name, VesselKind.SpaceObject, 0, "Sun", VesselSituation.Orbiting, null, false, false, false, null, false, SpaceObject: row);
        Assert.Equal("unknown object", TrackingStationModel.TypeText(entry));
        Assert.Equal("Unknown Object", TrackingStationModel.DisplayName(entry));
        Assert.Equal("a comet cannot be recovered", TrackingStationRules.Recover(entry, 1));
        var tracked = entry with { SpaceObject = row with { Tracked = true } };
        Assert.Equal("comet", TrackingStationModel.TypeText(tracked));
        Assert.Equal(comet.Name, TrackingStationModel.DisplayName(tracked));
        Assert.Equal("Class G comet, Sun orbit", TrackingStationModel.SubtitleText(tracked));
        Assert.Equal(TrackingClass.Asteroid, TrackingStationModel.ClassOf(tracked));
    }

    private static DemoFreePlaySession? Orbiter()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var session = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, SpawnSpaceObjects = true,
        }).Session;
        session.SetResourceSeed(424242);
        return session;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_game_that_spawns_makes_comets_among_the_rocks_and_never_more_untracked_ones_than_the_allowance()
    {
        var s = Orbiter();
        if (s is null)
            return;
        s.Step(0.02);
        var allowance = CometRules.MaxComets(SpaceObjectRules.HomeMaxUntracked);
        var pids = new HashSet<string>();
        var types = new HashSet<string>();
        var ut = s.World.UniversalTime;
        for (var step = 0; step < 1500; step++)
        {
            ut += 7_000.0;
            s.World.SetUniversalTime(ut);
            s.Step(0.02);
            var comets = 0;
            for (var i = 0; i < s.World.Vessels.Count; i++)
            {
                if (s.SpaceObjectAt(i) is not { IsComet: true } c)
                    continue;
                if (!c.IsTracked)
                    comets++;
                if (pids.Add(c.Pid))
                    types.Add(c.Comet!.Value.Type);
                Assert.False(c.IsExpired(s.World.UniversalTime));
            }
            Assert.True(comets <= allowance, $"{comets} untracked comets at step {step}");
            Assert.InRange(s.UntrackedSpaceObjectCount(), SpaceObjectRules.HomeMinUntracked, SpaceObjectRules.HomeMaxUntracked);
        }
        Assert.True(pids.Count >= 3, $"{pids.Count} comets over 1500 passes");
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_person_at_a_comet_takes_the_installs_sample_of_its_orbit_type_once()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        Assert.NotNull(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "SPH", "Crater Crawler.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, RequestRunway = true,
        }).Session;
        var moon = s.DebugBodies().First(b => b.Name == "Mun");
        Assert.True(s.DebugLandOnSurface(moon.Id, 5, 5, out var landMessage), landMessage);
        Run(s, 3);
        var crew = s.PrimaryCrew.Values.SelectMany(n => n).First();
        s.EvaStartsOnLadder = false;
        Assert.Null(s.GoEva(crew));
        s.TryPrimaryPhys(out var standing, out var body);
        var bodyFixed = BodyFixedFrame.FromInertial(standing.Position, body.RotationAngleAt(standing.UniversalTime));
        var up = bodyFixed.Normalized;
        s.SetEvaGroundProbeOverride(new PlaneGroundProbe(bodyFixed - up * EvaMotion.RadiusMetres, up));
        Run(s, 3);
        Assert.Equal(VesselKind.Eva, s.PrimaryKind);

        s.TryPrimaryPhys(out var phys, out body);
        var centre = phys.Position + phys.Position.Normalized * (CometRules.Radius(6) + EvaMotion.RadiusMetres + 1.0);
        var comet = CometGenerator.GenerateAt(786, 5, phys.UniversalTime, TwoBody.ElementsFromState(body.Mu, new StateVector(centre, phys.Velocity), phys.UniversalTime, body.Id), "intermediate", 6);
        s.AddSpaceObject(comet);
        Assert.Equal(new AsteroidSampleSource(comet.Name, 6, false, "cometSample_intermediate", "intermediate"), s.AsteroidSampleSourceNear());
        Assert.Null(s.AsteroidSampleRefusal());

        Assert.Null(s.TakeAsteroidSample());
        var data = s.ScienceDataOf(DemoFreePlaySession.PrimaryVesselIndex).Single(d => d.Data.ExperimentId == "cometSample_intermediate").Data;
        Assert.StartsWith("cometSample_intermediate@Mun", data.SubjectId);
        Assert.Equal(135.0, data.Amount, 9); // baseValue 135, dataScale 1 [C]
        Assert.Contains("already have", s.AsteroidSampleRefusal());
        Assert.DoesNotContain(s.ScienceDataOf(DemoFreePlaySession.PrimaryVesselIndex), d => d.Data.ExperimentId == DemoFreePlaySession.AsteroidSampleExperimentId);
    }
}
