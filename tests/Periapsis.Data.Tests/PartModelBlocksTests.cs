// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

public sealed class PartModelBlocksTests
{
    private static PartDefinition Part(string text) => PartCatalogue.FromText(text).Parts.Single();

    private static string GameDataWith(params string[] models)
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-blocks-" + Guid.NewGuid().ToString("N"));
        foreach (var model in models)
        {
            var file = Path.Combine(root, model.Replace('/', Path.DirectorySeparatorChar) + ".mu");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, new byte[] { 1 });
        }
        return root;
    }

    [Fact]
    public void The_blocks_after_the_first_are_returned_with_their_own_placement_and_a_single_block_or_part_level_model_has_no_extras()
    {
        var gameData = GameDataWith("a/plate", "a/shroudA", "a/shroudB");
        var def = Part("PART { name = p\n MODEL { model = a/plate }\n MODEL { model = a/shroudA }\n MODEL { model = a/shroudB\n position = 0,1,0\n scale = 2,2,2\n rotation = 0,90,0 }\n MODEL { model = a/missing } }");
        var extras = PartModelBlocks.Extras(def, gameData);
        Assert.Equal(new[] { "a/shroudA", "a/shroudB" }, extras.Select(e => e.Reference)); // a block whose file does not exist is left out
        Assert.Equal((0.0, 0.0, 0.0), extras[0].Position);
        Assert.Equal((1.0, 1.0, 1.0), extras[0].Scale);
        Assert.Equal((0.0, 1.0, 0.0), extras[1].Position);
        Assert.Equal((2.0, 2.0, 2.0), extras[1].Scale);
        Assert.Equal((0.0, 90.0, 0.0), extras[1].RotationDegrees);
        // Merged from A_single_block_or_a_part_level_model_has_no_extras.
        Assert.Empty(PartModelBlocks.Extras(Part("PART { name = p\n MODEL { model = a/plate } }"), gameData));
        Assert.Empty(PartModelBlocks.Extras(Part("PART { name = p\n model = a/plate\n MODEL { model = a/shroudA } }"), gameData));
    }
}
