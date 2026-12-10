// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

public class PartCatalogueTests
{
    [Fact]
    public void Parse_name_and_mass()
    {
        var text = """
            PART
            {
            	name = mk1pod
            	mass = 0.8
            	title = Command Pod
            	category = Pods
            }
            """;

        var def = PartDefinition.Parse(text);
        Assert.Equal("mk1pod", def.Name);
        Assert.Equal(0.8, def.MassTonnes);
        Assert.Equal("Command Pod", def.Title);
        Assert.Equal("Pods", def.Category);
        Assert.Equal("PART", def.SourceNode.Name);
        // Merged from Title_autoLOC_kept_raw: an #autoLOC title is kept raw.
        var autoLoc = PartDefinition.Parse("PART\n{\n\tname = fuelTank\n\ttitle = #autoLOC_500442\n\tmass = 0.125\n}\n");
        Assert.Equal("#autoLOC_500442", autoLoc.Title);
    }

    [Fact]
    public void Missing_name_skipped_in_catalogue()
    {
        var text = """
            PART
            {
            	mass = 1.0
            	title = Nameless
            }
            PART
            {
            	name = good
            	mass = 0.5
            }
            """;

        var cat = PartCatalogue.FromText(text);
        Assert.Single(cat.Parts);
        Assert.Equal("good", cat.Parts[0].Name);
        Assert.False(PartDefinition.TryParse(
            Periapsis.Data.Config.ConfigParser.Parse(text).File!.Nodes.First(), out _));
        // Merged from Multiple_parts_in_one_text: three parts in one text, the one with no mass has a null mass.
        var three = PartCatalogue.FromText("PART\n{\n name = a\n mass = 1\n}\nPART\n{\n name = b\n mass = 2\n}\nPART\n{\n name = c\n}\n");
        Assert.Equal(3, three.Parts.Count);
        Assert.True(three.ByName.ContainsKey("a"));
        Assert.Null(three.ByName["c"].MassTonnes);
    }

    [Fact]
    public void Duplicate_names_first_definition_wins_in_Parts_and_ByName()
    {
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = fuelTankSmall
            	title = First
            }
            PART
            {
            	name = fuelTankSmall
            	title = Second
            }
            """);

        Assert.Single(cat.Parts);
        Assert.Equal("First", cat.Parts[0].Title);
        Assert.Equal("First", cat.ByName["fuelTankSmall"].Title);
    }

    [Fact]
    public void FromDirectory_deprecated_part_resolves_but_is_not_listed()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-cat-" + Guid.NewGuid().ToString("N"));
        try
        {
            var live = Path.Combine(root, "Parts");
            var dead = Path.Combine(root, "zDeprecated", "Parts");
            Directory.CreateDirectory(live);
            Directory.CreateDirectory(dead);
            File.WriteAllText(Path.Combine(live, "live.cfg"), "PART\n{\n\tname = liveTank\n\tcategory = FuelTank\n}\n");
            File.WriteAllText(Path.Combine(dead, "dead.cfg"), "PART\n{\n\tname = deadTank\n}\n");

            var (cat, errors) = PartCatalogue.FromDirectory(root);
            Assert.Empty(errors);
            Assert.Equal(2, cat.Parts.Count);
            Assert.True(cat.TryGet("deadTank", out var dt) && dt is not null);
            Assert.True(cat.IsDeprecated("deadTank"));
            Assert.False(cat.IsDeprecated("liveTank"));
            Assert.Single(cat.ListedParts);
            Assert.Equal("liveTank", cat.ListedParts[0].Name);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }

        // Merged from FromDirectory_current_part_wins_shared_name_even_when_deprecated_path_sorts_first: the current part wins a shared name.
        var sharedRoot = Path.Combine(TestTemp.Root, "periapsis-cat-" + Guid.NewGuid().ToString("N"));
        try
        {
            var live = Path.Combine(sharedRoot, "zLive");
            var dead = Path.Combine(sharedRoot, "Deprecated", "zDeprecated");
            Directory.CreateDirectory(live);
            Directory.CreateDirectory(dead);
            File.WriteAllText(Path.Combine(live, "live.cfg"), "PART\n{\n\tname = sharedTank\n\ttitle = Current\n\tcategory = Structural\n}\n");
            File.WriteAllText(Path.Combine(dead, "dead.cfg"), "PART\n{\n\tname = sharedTank\n\ttitle = Old\n}\n");

            var (sharedCat, sharedErrors) = PartCatalogue.FromDirectory(sharedRoot);
            Assert.Empty(sharedErrors);
            Assert.True(sharedCat.TryGet("sharedTank", out var def) && def is not null);
            Assert.Equal("Current", def!.Title);
            Assert.False(sharedCat.IsDeprecated("sharedTank"));
            Assert.Single(sharedCat.Parts);
            Assert.Single(sharedCat.ListedParts);
        }
        finally
        {
            if (Directory.Exists(sharedRoot))
                Directory.Delete(sharedRoot, true);
        }
    }

}
