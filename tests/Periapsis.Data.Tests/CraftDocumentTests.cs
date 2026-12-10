// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;

namespace Periapsis.Data.Tests;

public class CraftDocumentTests
{
    [Fact]
    public void Minimal_craft_one_part()
    {
        var text = """
            ship = Probe
            version = 1.0
            type = VAB
            size = 1,1,1
            PART
            {
            	part = foo_1
            	pos = 0,0,0
            	rot = 0,0,0,1
            }
            """;

        var craft = CraftDocument.Parse(text);
        Assert.Equal("Probe", craft.Ship);
        Assert.Equal("1.0", craft.Version);
        Assert.Equal("VAB", craft.Type);
        Assert.Equal("1,1,1", craft.Size);
        Assert.Single(craft.Parts);
        Assert.Equal("foo_1", craft.Parts[0].PartValue);
        Assert.Equal("foo", craft.Parts[0].GetPartName());
        Assert.NotNull(craft.Parts[0].Position);
        Assert.Equal(0, craft.Parts[0].Position![0], precision: 12);
        Assert.NotNull(craft.Parts[0].Rotation);
        Assert.Equal(1, craft.Parts[0].Rotation![3], precision: 12);
    }

    [Fact]
    public void Two_parts_ordered_links()
    {
        var text = """
            ship = Duo
            PART
            {
            	part = pod_10
            	link = tank_20
            }
            PART
            {
            	part = tank_20
            	link = pod_10
            }
            """;

        var craft = CraftDocument.Parse(text);
        Assert.Equal(2, craft.Parts.Count);
        Assert.Equal(new[] { "tank_20" }, craft.Parts[0].Links);
        Assert.Equal(new[] { "pod_10" }, craft.Parts[1].Links);

        var groups = craft.BuildLinkGroups();
        Assert.Equal("tank_20", groups[0][0]);
        Assert.Equal("pod_10", groups[1][0]);

        var adj = craft.BuildLinkAdjacency();
        Assert.Equal(new[] { 1 }, adj[0]);
        Assert.Equal(new[] { 0 }, adj[1]);
    }

    [Fact]
    public void Duplicate_link_keys_all_kept()
    {
        var text = """
            PART
            {
            	part = hub_1
            	link = a_2
            	link = b_3
            	link = a_2
            }
            """;

        var craft = CraftDocument.Parse(text);
        Assert.Equal(new[] { "a_2", "b_3", "a_2" }, craft.Parts[0].Links);
    }

    [Fact]
    public void Zero_parts_yields_empty_list()
    {
        var text = """
            ship = EmptyHull
            version = 0
            """;

        var craft = CraftDocument.Parse(text);
        Assert.Equal("EmptyHull", craft.Ship);
        Assert.Empty(craft.Parts);
        Assert.Empty(craft.BuildLinkGroups());
    }

    [Fact]
    public void Missing_part_key_throws()
    {
        var text = """
            PART
            {
            	pos = 0,0,0
            }
            """;

        Assert.Throws<InvalidOperationException>(() => CraftDocument.Parse(text));
    }

    [Fact]
    public void GetPartName_heuristic_and_maps_a_retired_part_to_its_replacement()
    {
        Assert.Equal("mk1pod_v2", CraftDocument.GetPartName("mk1pod.v2_4292451412"));
        Assert.Equal("foo", CraftDocument.GetPartName("foo_1"));
        Assert.Equal("no_id_here", CraftDocument.GetPartName("no_id_here")); // last _ not all digits after
        Assert.Equal("plain", CraftDocument.GetPartName("plain"));

        // Plan 207: the reference loads a craft's RCSBlock as RCSBlock.v2.
        Assert.Equal("RCSBlock_v2", CraftDocument.GetPartName("RCSBlock_4294809534"));
        Assert.Equal("RCSBlock_v2", CraftDocument.GetPartName("RCSBlock.v2_4294809534"));
        Assert.Equal("linearRcs", CraftDocument.GetPartName("linearRcs_4294811464")); // retired too, but no replacement measured
    }

    [Fact]
    public void Round_trip_part_count_and_link_multiset()
    {
        var text = """
            ship = RT
            type = SPH
            size = 2,1,2
            unknownHeader = keep
            PART
            {
            	part = a_1
            	link = b_2
            	link = c_3
            	attN = bottom,0
            	MODULE
            	{
            		name = Dummy
            	}
            }
            PART
            {
            	part = b_2
            	stateString = 
            }
            """;

        var craft = CraftDocument.Parse(text);
        Assert.Equal("", craft.Parts[1].GetFirst("stateString"));
        Assert.Equal(new[] { "bottom,0" }, craft.Parts[0].AttachmentNodes);

        var written = craft.ToConfigString();
        var again = CraftDocument.Parse(written);

        // An empty value survives the writer.
        Assert.Equal("", again.Parts[1].GetFirst("stateString"));
        Assert.Equal(craft.Parts.Count, again.Parts.Count);
        Assert.Equal(craft.Ship, again.Ship);
        Assert.Equal(craft.Type, again.Type);
        Assert.Equal("keep", again.GetHeader("unknownHeader"));
        Assert.Equal(craft.Parts[0].Links, again.Parts[0].Links);
        Assert.Equal(craft.Parts[1].GetFirst("stateString"), again.Parts[1].GetFirst("stateString"));
        Assert.Single(again.Parts[0].ChildNodes);
        Assert.Equal("MODULE", again.Parts[0].ChildNodes[0].Name);
    }

    [Fact]
    public void Parse_from_ConfigFile_tree()
    {
        var file = new ConfigFile(new ConfigElement[]
        {
            new ConfigPair("ship", "Tree"),
            new ConfigNode("PART", new ConfigElement[]
            {
                new ConfigPair("part", "p_9"),
            }),
        });

        var craft = CraftDocument.Parse(file);
        Assert.Equal("Tree", craft.Ship);
        Assert.Equal("p_9", craft.Parts[0].PartValue);
    }
}
