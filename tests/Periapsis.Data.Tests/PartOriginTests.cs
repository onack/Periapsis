// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1471: a part knows which mod it comes from (its top-level GameData folder; "Stock" for Squad; the .version name when the mod has one).</summary>
[Collection("LanguageState")]
public class PartOriginTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-origin-" + Guid.NewGuid().ToString("N"));

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    private static string Part(string name) => "PART\n{\n\tname = " + name + "\n\tmass = 1\n}\n";

    [Fact]
    public void Origin_is_stock_for_squad_the_version_name_for_a_mod_with_one_and_the_folder_otherwise()
    {
        Write("Squad/Parts/a.cfg", Part("stockPart"));
        Write("SquadExpansion/Parts/b.cfg", Part("expansionPart"));
        Write("FuelThing/Parts/c.cfg", Part("fuelPart"));
        Write("FuelThing/FuelThing.version", "{ \"NAME\": \"Fuel Thing (FT) by Somebody\", \"VERSION\": { \"MAJOR\": 1 } }");
        Write("PlainMod/Parts/d.cfg", Part("plainPart"));
        var (catalogue, _) = PartCatalogue.FromDirectory(_root);
        string? OriginOf(string name) => catalogue.TryGet(name, out var p) ? p.Origin : "(missing)";
        Assert.Equal(ModOrigin.StockLabel, OriginOf("stockPart"));
        Assert.Equal(ModOrigin.StockLabel, OriginOf("expansionPart"));
        Assert.Equal("Fuel Thing (FT)", OriginOf("fuelPart"));
        Assert.Equal("PlainMod", OriginOf("plainPart"));
        // Merged from A_part_parsed_from_text_has_no_origin_and_the_card_carries_it: a text-parsed part has no origin, and the card carries the stock one.
        Assert.Null(PartDefinition.Parse(Part("x")).Origin);
        Assert.True(catalogue.TryGet("stockPart", out var stockPart));
        var card = PartInfoLines.Card(stockPart!, "Title");
        Assert.Equal(Periapsis.Data.Localization.OwnText.Get("#PERI_pi_origin_stock"), card.Origin);
    }

    [Theory]
    [InlineData("Fuel Tanks Plus (FTP) by NecroBones(aka Orvidius)", "Fuel Tanks Plus (FTP)")]
    [InlineData("by itself", "by itself")]
    public void Tidy_drops_the_author(string name, string expected) => Assert.Equal(expected, ModOrigin.Tidy(name));
}
