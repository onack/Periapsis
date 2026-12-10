// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1396: the expression language of Contract-Configurator-style configs (grammar and library from the public wiki and source, [P]): precedence, references, lambdas, the library over the sim's bodies,
/// vessels and kerbals, and the text form with embedded references. The world is <see cref="ConfigWorld.Fake"/>.
/// </summary>
public class ConfigExpressionTests
{
    private static object? Eval(string text, ConfigWorld? world = null) => ExprEvaluator.Eval(text, new ExprContext(world ?? ConfigWorld.Fake()));

    private static double Num(string text) => Assert.IsType<double>(Eval(text));

    [Theory]
    [InlineData("2 * 3 + 10 / 2", 11.0)]
    [InlineData("- 10 + 4", -6.0)]
    [InlineData("7 % 4 * 2", 6.0)]
    [InlineData("(1 + 2) * 3", 9.0)]
    [InlineData("1 > 2 ? 5 : 2 > 1 ? 7 : 8", 7.0)]
    [InlineData("Max(3, 9) - Min(3, 9)", 6.0)]
    [InlineData("Log(100, 10)", 2.0)]
    public void Arithmetic_precedence_and_functions(string text, double expected) => Assert.True(System.Math.Abs(Num(text) - expected) < 1e-9);

    [Theory]
    [InlineData("true && false || true", true)]
    [InlineData("true || false && false", true)]
    [InlineData("!true || false", false)]
    [InlineData("2 <= 2 && 2 >= 3", false)]
    [InlineData("Kerbin == Kerbin", true)]
    [InlineData("Prestige() == Exceptional", false)]
    public void Booleans_and_bare_words_compare_by_what_is_on_the_other_side(string text, bool expected) => Assert.Equal(expected, Eval(text));

    [Fact]
    public void Duration_literals_use_the_Kerbin_calendar()
    {
        Assert.Equal(120.0, ExprValues.ToDouble(Eval("2m")));
        Assert.Equal(4 * 3600.0, ExprValues.ToDouble(Eval("4h")));
        Assert.Equal(10 * 21600.0, ExprValues.ToDouble(Eval("10d")));
        Assert.Equal(426 * 21600.0, ExprValues.ToDouble(Eval("1y")));
    }

    [Fact]
    public void Random_stays_in_its_range_and_a_seeded_world_repeats()
    {
        for (var i = 0; i < 50; i++)
            Assert.InRange(Num("Random(5.0, 10.0)"), 5.0, 10.0);
        var a = ExprEvaluator.Eval("Random(0.0, 100.0)", new ExprContext(ConfigWorld.Fake(7)));
        var b = ExprEvaluator.Eval("Random(0.0, 100.0)", new ExprContext(ConfigWorld.Fake(7)));
        Assert.Equal(a, b);
    }

    [Fact]
    public void Bodies_lists_lambdas_and_methods()
    {
        Assert.Equal(2.0, Num("HomeWorld().Children().Count()"));
        Assert.Equal(7.0, Num("AllBodies().Where(b => b.IsPlanet()).Count()"));
        Assert.Equal(9.0, Num("AllBodies().Where(b => b.IsMoon()).Count()"));
        Assert.Equal("Kerbin", Assert.IsType<Periapsis.Sim.Contracts.ContractBodyInfo>(Eval("HomeWorld()")).Name);
        Assert.Equal("Sun", Assert.IsType<Periapsis.Sim.Contracts.ContractBodyInfo>(Eval("HomeWorld().Parent()")).Name);
        Assert.Null(Eval("HomeWorld().Parent().Parent()"));
        Assert.Equal(true, Eval("Mun.Parent().IsHomeWorld()"));
        Assert.Equal(true, Eval("HomeWorld().Children().Contains(Mun)"));
        Assert.Equal(1.0, Num("HomeWorld().Children().Exclude(Mun).Count()"));
        Assert.Equal(1.0, Num("HomeWorld().Children().ExcludeAll([Mun]).Count()"));
        Assert.Equal(3.0, Num("[Mun, Minmus].Concat([Duna]).Count()"));
        Assert.Equal(3.0, Num("AllBodies().Where(b => b.HasAtmosphere() && b.IsPlanet()).Where(b => b.Radius() > 400000).Count()"));
        Assert.Equal(7.0, Num("HomeWorld().Parent().Children().Where(b => b.IsPlanet()).Count()"));
        Assert.Equal("Mun", ExprValues.Text(Eval("HomeWorld().Children().First()")));
        Assert.Equal("Minmus", ExprValues.Text(Eval("HomeWorld().Children().ElementAt(1)")));
        Assert.Equal(600000.0 / 2, Num("HomeWorld().Radius() / 2.0"));
    }

    [Fact]
    public void A_single_body_stands_for_a_one_element_list_where_a_list_method_is_asked()
    {
        Assert.Equal("Mun", ExprValues.Text(Eval("Mun.First()")));
        Assert.Equal(200000.0, Num("Mun.First().Radius()"));
    }

    [Fact]
    public void Vessels_kerbals_and_parts()
    {
        Assert.Equal(2.0, Num("AllVessels().Count()"));
        Assert.Equal("Rover One", ExprValues.Text(Eval("AllVessels().Where(v => v.VesselType() == Rover && v.IsLanded() == true).SelectUnique()")));
        Assert.Equal(true, Eval("AllVessels().Where(v => v.IsOrbiting()).First().CelestialBody().IsHomeWorld()"));
        Assert.Equal(2.0, Num("AllVessels().Where(v => v.CrewCount() >= 2).First().CrewCount()"));
        Assert.Equal(1.0, Num("AllVessels().Where(v => v.IsLanded()).First().Parts().Where(p => p == sensorAccelerometer).Count()"));
        Assert.Equal(1.0, Num("AllVessels().Where(v => v.IsOrbiting()).First().Crew().Where(k => k.ExperienceTrait() == \"Scientist\").Count()"));
        Assert.Equal(2.0, Num("AllKerbals().Where(k => k.Type() == Crew && k.ExperienceLevel() >= 2).Count()"));
        Assert.Equal(3.0, Num("NewKerbals(3).Count()"));
        Assert.Equal(2.0, Num("AllParts().Where(p => p.IsUnlocked() && p.Category() == Science).Count()"));
        Assert.Equal(true, Eval("Vessel(BaseRover).IsLanded()"));
        Assert.Equal(2.0, Num("AllVessels().Where(v => v.Orbit().Apoapsis() > 100).Count() + AllVessels().Where(v => v.EmptyCrewSpace() > 0).Count()"));
    }

    [Fact]
    public void Science_subjects_experiments_and_biomes()
    {
        Assert.True(Num("AllScienceSubjectsByBodyExperiment([Mun], [crewReport]).Count()") > 0);
        Assert.Equal(true, Eval("AllScienceSubjectsByBody([Mun]).First().Biome().CelestialBody().HaveReached()"));
        Assert.Equal(true, Eval("AllScienceSubjects().Where(s => s.Experiment().ID().StartsWith(\"crew\")).Count() > 0"));
        Assert.Equal(3.0, Num("Kerbin.Biomes().Count()"));
        Assert.Equal(1.0, Num("Kerbin.Biomes().Where(b => b.IsKSC()).Count()"));
        Assert.Equal("Landed", ExprValues.Text(Eval("1 > 0 ? \"Landed\" : \"x\"")));
        Assert.Equal(true, Eval("AllScienceSubjects().First().CollectedScience() == 0.0"));
    }

    [Fact]
    public void The_data_store_reads_with_a_dollar_and_bare_inside_an_expression_context()
    {
        var world = ConfigWorld.Fake();
        world.Store["TouristCount"] = 3.0;
        Assert.Equal(5.0, ExprValues.ToDouble(ExprEvaluator.Eval("$TouristCount + 2", new ExprContext(world))));
        Assert.Equal(true, ExprEvaluator.Eval("TouristCount > 2", new ExprContext(world) { StoreIdentifiers = true }));
        Assert.Equal(false, ExprEvaluator.Eval("Unset > 2", new ExprContext(world) { StoreIdentifiers = true }));
        Assert.Equal(true, ExprEvaluator.Eval("bool($Missing) == false", new ExprContext(world)));
    }

    [Fact]
    public void Unknown_and_unsupported_names_throw_and_are_told_apart()
    {
        Assert.Contains("unknown function", Assert.Throws<ExprException>(() => Eval("Nope(1)")).Message);
        Assert.Contains("unknown method", Assert.Throws<ExprException>(() => Eval("HomeWorld().Nope()")).Message);
        Assert.Contains("not supported", Assert.Throws<ExprException>(() => Eval("HomeWorld().RemoteTechCoverage(\"x\")")).Message);
        Assert.Contains("does not take", Assert.Throws<ExprException>(() => Eval("HomeWorld().Where()")).Message);
        Assert.Contains("does not apply", Assert.Throws<ExprException>(() => Eval("HomeWorld().CrewCount()")).Message);
        Assert.Equal(LibrarySupport.Unknown, ExprLibrary.GlobalSupport("Nope", out _));
        Assert.Equal(LibrarySupport.Implemented, ExprLibrary.GlobalSupport("HomeWorld", out _));
        Assert.Equal(LibrarySupport.Unsupported, ExprLibrary.MethodSupport("RemoteTechCoverage", out var reason));
        Assert.NotNull(reason);
    }

    [Theory]
    [InlineData("1 +")]
    [InlineData("(1")]
    [InlineData("Random(1,")]
    [InlineData("x => ")]
    [InlineData("a b")]
    [InlineData("1 ? 2")]
    public void A_broken_expression_does_not_parse(string text)
    {
        Assert.False(ExprParser.TryParse(text, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Reference_forms_parse_to_their_paths()
    {
        static RefPath P(string text) => Assert.IsType<RefExpr>(ExprParser.Parse(text)).Path;
        Assert.Equal(("targetBody", false, 0, (string?)null), (P("@targetBody").Key, P("@targetBody").FromRoot, P("@targetBody").Up, P("@targetBody").Group));
        Assert.True(P("@/targetBody").FromRoot);
        Assert.Equal(2, P("@../../id").Up);
        Assert.Equal("Tourism", P("@Tourism:touristCount").Group);
        Assert.Equal(new[] { "A", "B", "x" }, P("@/A/B/x").Segments);
        // a '/' before a digit, a space or another '@' is a division
        var div = Assert.IsType<BinaryExpr>(ExprParser.Parse("@/sma/1000.0"));
        Assert.Equal("/", div.Op);
        Assert.IsType<BinaryExpr>(ExprParser.Parse("@a/@b"));
    }

    [Fact]
    public void Text_values_embed_references_and_stop_at_a_full_stop()
    {
        var parts = ExprParser.ParseTemplate("Do a flyby of @targetBody.Children().First() and @a:b. Then @x.");
        Assert.Equal(new[] { "Do a flyby of ", null, " and ", null, ". Then ", null, "." }, parts.Select(p => p.Text).ToArray());
        Assert.IsType<MethodExpr>(parts[1].Expression);
        Assert.IsType<RefExpr>(parts[5].Expression);
        Assert.Equal("no references here", Assert.Single(ExprParser.ParseTemplate("no references here")).Text);
    }

    [Fact]
    public void Method_receivers_can_be_lambda_free_and_chains_stay_one_expression()
    {
        Assert.Equal(1.0, Num("HomeWorld().Children().Where(c => c.Radius() < 100000).Count()"));
        Assert.Equal(3.0, Num("[1, 2, 3].Count()"));
        Assert.Equal("3", ExprValues.Text(Eval("[1, 2, 3].Count().Print()")));
        Assert.Equal("2.5", ExprValues.Text(Eval("2.5.Print()")));
    }
}
