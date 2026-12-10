// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 265: which child objects a part variant shows, the rule both heads call.</summary>
public class PartVariantsVisibleObjects265Tests
{
    private readonly ITestOutputHelper _out;
    public PartVariantsVisibleObjects265Tests(ITestOutputHelper o) => _out = o;

    private static PartVariantsEntry Entry() => new(
        new[]
        {
            new PartVariant("A", 0, 0, new[] { new System.Collections.Generic.KeyValuePair<string, bool>("Shroud", true), new System.Collections.Generic.KeyValuePair<string, bool>("Truss", false) }),
            new PartVariant("B", 0, 0, new[] { new System.Collections.Generic.KeyValuePair<string, bool>("Shroud", false), new System.Collections.Generic.KeyValuePair<string, bool>("Truss", true) }),
        },
        "A");

    [Fact]
    public void A_shown_shroud_is_left_to_the_shroud_rule_and_a_hidden_one_is_kept_and_an_unknown_name_gives_the_default()
    {
        var shroud = new[] { "Shroud" };
        var a = PartVariantsData.VisibleObjects(Entry(), "A", shroud);
        Assert.Equal(new[] { "Truss=False" }, a.Select(p => p.Key + "=" + p.Value).ToArray());
        var b = PartVariantsData.VisibleObjects(Entry(), "B", shroud);
        Assert.Equal(new[] { "Shroud=False", "Truss=True" }, b.Select(p => p.Key + "=" + p.Value).ToArray());
        // Merged from An_unknown_or_missing_name_gives_the_default_variant.
        var none = PartVariantsData.VisibleObjects(Entry(), null, null);
        Assert.Equal(new[] { "Shroud=True", "Truss=False" }, none.Select(p => p.Key + "=" + p.Value).ToArray());
        Assert.Equal(none, PartVariantsData.VisibleObjects(Entry(), "nonsense", null));
    }

    /// <summary>
    /// The stock engine liquidEngine3_v2 (config GAMEOBJECTS lines, hand-read): variant TrussMount lists TallShroud=true,
    /// ShortShroud=false, Toroid=false, LgTruss=true, SmTruss=false; the jettison names are TallShroud and ShortShroud.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_engine_variants_match_their_gameobjects_lines()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts"));
        Assert.True(catalogue.TryGet("liquidEngine3_v2", out var def) && def is not null);
        var entry = PartVariantsData.ReadPart(def!);
        Assert.NotNull(entry);
        Assert.True(EnginePartData.TryParseJettison(def!, out var jettisons));
        var shrouds = jettisons.SelectMany(j => j.JettisonNames).ToArray();
        Assert.Equal(new[] { "ShortShroud", "TallShroud" }, shrouds.OrderBy(s => s).ToArray());

        string Show(string variant) => string.Join(",", PartVariantsData.VisibleObjects(entry!, variant, shrouds).Select(p => p.Key + "=" + p.Value.ToString().ToLowerInvariant()));
        // The shown shroud entries are dropped (TallShroud for TrussMount and Bare, ShortShroud for Shroud).
        Assert.Equal("ShortShroud=false,Toroid=false,LgTruss=true,SmTruss=false", Show("TrussMount"));
        Assert.Equal("TallShroud=false,Toroid=true,LgTruss=false,SmTruss=true", Show("Shroud"));
        Assert.Equal("ShortShroud=false,Toroid=false,LgTruss=false,SmTruss=true", Show("Bare"));
        // No saved selection reads the declared default (baseVariant = Shroud).
        Assert.Equal(Show("Shroud"), Show(null!));
    }
}
