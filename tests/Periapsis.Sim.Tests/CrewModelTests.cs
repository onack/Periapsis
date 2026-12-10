// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Crew;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 071a: crew model tests covering names, roster, config round-trip, and seat assignment.
/// </summary>
public class CrewModelTests
{
    private readonly ITestOutputHelper _out;

    public CrewModelTests(ITestOutputHelper output) => _out = output;

    #region CrewNames Tests

    [Fact]
    public void CrewNames_are_deterministic_for_a_seed_and_generate_distinct_names()
    {
        var names1 = CrewNames.Generate(seed: 42, count: 5);
        var names2 = CrewNames.Generate(seed: 42, count: 5);
        Assert.Equal(names1, names2);

        var count = 100;
        var names = CrewNames.Generate(seed: 71, count);
        Assert.Equal(count, names.Count);
        Assert.Equal(count, names.Distinct().Count());
    }

    [Fact]
    public void CrewNames_contains_no_forbidden_substring()
    {
        var names = CrewNames.Generate(seed: 71, count: 50);

        foreach (var name in names)
        {
            Assert.DoesNotContain("Kerman", name, StringComparison.OrdinalIgnoreCase);
        }
    }

    #endregion CrewNames Tests

    #region CrewRoster Tests

    [Fact]
    public void CrewRoster_Default_creates_correct_size_and_roles()
    {
        var roster = CrewRoster.Default();

        Assert.Equal(CrewRoster.DefaultSize, roster.Members.Count);
        Assert.All(roster.Members, m => Assert.Equal(CrewStatus.Available, m.Status));

        // Verify role cycle: pilot, engineer, scientist, pilot, engineer, scientist, ...
        for (var i = 0; i < roster.Members.Count; i++)
        {
            var expected = (CrewRole)(i % 3);
            Assert.Equal(expected, roster.Members[i].Role);
        }
    }

    [Fact]
    public void CrewRoster_Add_prevents_duplicate_names()
    {
        var roster = new CrewRoster();
        var member1 = new CrewMember("Alice Ashford", CrewRole.Pilot, CrewStatus.Available);
        var member2 = new CrewMember("Alice Ashford", CrewRole.Engineer, CrewStatus.Available);

        roster.Add(member1);
        var ex = Assert.Throws<ArgumentException>(() => roster.Add(member2));
        Assert.Contains("already in the roster", ex.Message);
    }

    #endregion CrewRoster Tests

    #region CrewRosterConfig Tests

    [Fact]
    public void CrewRosterConfig_round_trip_preserves_state()
    {
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Alice Ashford", CrewRole.Pilot, CrewStatus.Available, Female: true));
        roster.Add(new CrewMember("Bob Brookdale", CrewRole.Engineer, CrewStatus.Assigned, Female: false));

        var node = CrewRosterConfig.Write(roster);
        var loaded = CrewRosterConfig.Read(node);

        Assert.Equal(2, loaded.Members.Count);
        Assert.Equal("Alice Ashford", loaded.Members[0].Name);
        Assert.Equal(CrewRole.Pilot, loaded.Members[0].Role);
        Assert.Equal(CrewStatus.Available, loaded.Members[0].Status);
        Assert.True(loaded.Members[0].Female);

        Assert.Equal("Bob Brookdale", loaded.Members[1].Name);
        Assert.Equal(CrewRole.Engineer, loaded.Members[1].Role);
        Assert.Equal(CrewStatus.Assigned, loaded.Members[1].Status);
        Assert.False(loaded.Members[1].Female);
    }

    [Fact]
    public void CrewRosterConfig_state_numeric_values_read_correctly()
    {
        // State "1" → Assigned, "0" → Available
        var node = new ConfigNode(CrewRosterConfig.RosterNode, new List<ConfigElement>
        {
            new ConfigNode(CrewRosterConfig.EntryNode, new List<ConfigElement>
            {
                new ConfigPair("name", "TestPilot"),
                new ConfigPair("gender", "Male"),
                new ConfigPair("type", "Crew"),
                new ConfigPair("trait", "Pilot"),
                new ConfigPair("state", "1"),
            }),
            new ConfigNode(CrewRosterConfig.EntryNode, new List<ConfigElement>
            {
                new ConfigPair("name", "TestEngineer"),
                new ConfigPair("gender", "Female"),
                new ConfigPair("type", "Crew"),
                new ConfigPair("trait", "Engineer"),
                new ConfigPair("state", "0"),
            }),
        });

        var roster = CrewRosterConfig.Read(node);

        Assert.Equal(2, roster.Members.Count);
        Assert.Equal(CrewStatus.Assigned, roster.Members[0].Status);
        Assert.Equal(CrewStatus.Available, roster.Members[1].Status);
    }

    [Fact]
    public void CrewRosterConfig_Lost_status_reads_as_Dead()
    {
        var node = new ConfigNode(CrewRosterConfig.RosterNode, new List<ConfigElement>
        {
            new ConfigNode(CrewRosterConfig.EntryNode, new List<ConfigElement>
            {
                new ConfigPair("name", "DeadCrew"),
                new ConfigPair("gender", "Male"),
                new ConfigPair("type", "Crew"),
                new ConfigPair("trait", "Pilot"),
                new ConfigPair("state", "Dead"),
            }),
        });

        var roster = CrewRosterConfig.Read(node);
        Assert.Equal(CrewStatus.Lost, roster.Members[0].Status);

        // Write and verify Lost becomes Dead
        var written = CrewRosterConfig.Write(roster);
        var state = written.Nodes.Single().GetValues("state").FirstOrDefault();
        Assert.Equal("Dead", state);

        // An EVA crew member is written as Assigned.
        var eva = new CrewRoster();
        eva.Add(new CrewMember("EvaCrew", CrewRole.Pilot, CrewStatus.Eva));
        var evaState = CrewRosterConfig.Write(eva).Nodes.Single().GetValues("state").FirstOrDefault();
        Assert.Equal("Assigned", evaState);
    }

    [Fact]
    public void CrewRosterConfig_preserves_extra_pairs_verbatim()
    {
        var node = new ConfigNode(CrewRosterConfig.RosterNode, new List<ConfigElement>
        {
            new ConfigNode(CrewRosterConfig.EntryNode, new List<ConfigElement>
            {
                new ConfigPair("name", "TestCrew"),
                new ConfigPair("gender", "Male"),
                new ConfigPair("type", "Crew"),
                new ConfigPair("trait", "Pilot"),
                new ConfigPair("state", "Available"),
                new ConfigPair("brave", "0.5"),
                new ConfigPair("idx", "3"),
                new ConfigNode("CAREER_LOG", new List<ConfigElement>
                {
                    new ConfigPair("flight", "0"),
                }),
            }),
        });

        var roster = CrewRosterConfig.Read(node);
        var written = CrewRosterConfig.Write(roster);

        // Extra pairs (brave, idx) and child nodes (CAREER_LOG) are preserved verbatim.
        var member = roster.Members[0];
        Assert.NotNull(member.Preserved);
        Assert.Contains(member.Preserved!, p => p is ConfigPair pair && pair.Key == "brave" && pair.Value == "0.5");
        Assert.Contains(member.Preserved!, p => p is ConfigPair pair && pair.Key == "idx" && pair.Value == "3");
        Assert.Contains(member.Preserved!, p => p is ConfigNode n && n.Name == "CAREER_LOG");
    }

    [Fact]
    public void CrewRosterConfig_Unowned_entry_not_player_crew()
    {
        var node = new ConfigNode(CrewRosterConfig.RosterNode, new List<ConfigElement>
        {
            new ConfigNode(CrewRosterConfig.EntryNode, new List<ConfigElement>
            {
                new ConfigPair("name", "UnownedCrew"),
                new ConfigPair("gender", "Male"),
                new ConfigPair("type", "Unowned"),
                new ConfigPair("trait", "Tourist"),
                new ConfigPair("state", "Available"),
            }),
        });

        var roster = CrewRosterConfig.Read(node);
        var member = roster.Members[0];

        Assert.False(member.IsPlayerCrew);
        Assert.False(member.IsAssignable);
    }

    #endregion CrewRosterConfig Tests

    #region CrewAssignment Tests

    [Fact]
    public void CrewAssignment_DefaultFill_seats_pilot_in_root_first_seat()
    {
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));
        roster.Add(new CrewMember("Bob", CrewRole.Engineer, CrewStatus.Available));

        var parts = new List<SeatPart>
        {
            new("root", 2, IsRoot: true),
        };

        var occupancy = CrewAssignment.DefaultFill(parts, roster);

        Assert.Single(occupancy);
        Assert.Equal(new[] { "Alice", "Bob" }, occupancy["root"]);
    }

    [Fact]
    public void CrewAssignment_DefaultFill_fills_remaining_seats_by_part_order()
    {
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Pilot1", CrewRole.Pilot, CrewStatus.Available));
        roster.Add(new CrewMember("Engineer1", CrewRole.Engineer, CrewStatus.Available));
        roster.Add(new CrewMember("Scientist1", CrewRole.Scientist, CrewStatus.Available));

        var parts = new List<SeatPart>
        {
            new("root", 1, IsRoot: true),
            new("module1", 2, IsRoot: false),
        };

        var occupancy = CrewAssignment.DefaultFill(parts, roster);

        Assert.Equal(2, occupancy.Count);
        Assert.Equal(new[] { "Pilot1" }, occupancy["root"]);
        Assert.Equal(new[] { "Engineer1", "Scientist1" }, occupancy["module1"]);
    }

    [Fact]
    public void CrewAssignment_DefaultFill_respects_part_capacity()
    {
        var roster = new CrewRoster();
        for (var i = 0; i < 10; i++)
        {
            roster.Add(new CrewMember($"Member{i}", CrewRole.Pilot, CrewStatus.Available));
        }

        var parts = new List<SeatPart>
        {
            new("root", 2, IsRoot: true),
            new("module1", 3, IsRoot: false),
        };

        var occupancy = CrewAssignment.DefaultFill(parts, roster);

        Assert.Equal(2, occupancy.Count);
        Assert.Equal(2, occupancy["root"].Count);
        Assert.Equal(3, occupancy["module1"].Count);
    }

    [Fact]
    public void CrewAssignment_DefaultFill_omits_zero_capacity_and_unseated_parts_and_an_empty_roster_fills_nothing()
    {
        {
            var roster = new CrewRoster();
            roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));
            var parts = new List<SeatPart>
            {
                new("zero_cap", 0, IsRoot: false),
                new("root", 1, IsRoot: true),
            };
            var occupancy = CrewAssignment.DefaultFill(parts, roster);
            Assert.Single(occupancy);
            Assert.False(occupancy.ContainsKey("zero_cap"));
            Assert.Contains("root", occupancy.Keys);
        }
        {
            var roster = new CrewRoster();
            roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));
            var parts = new List<SeatPart>
            {
                new("root", 1, IsRoot: true),
                new("module1", 5, IsRoot: false),
            };
            var occupancy = CrewAssignment.DefaultFill(parts, roster);
            Assert.Single(occupancy);
            Assert.Contains("root", occupancy.Keys);
            Assert.False(occupancy.ContainsKey("module1"));
        }
        {
            var parts = new List<SeatPart>
            {
                new("root", 2, IsRoot: true),
                new("module1", 3, IsRoot: false),
            };
            Assert.Empty(CrewAssignment.DefaultFill(parts, new CrewRoster()));
        }
    }

    [Fact]
    public void CrewAssignment_DefaultFill_keeps_seated_within_capacity_and_assignable_limits_with_no_duplicates()
    {
        var roster = new CrewRoster();
        for (var i = 0; i < 5; i++)
        {
            roster.Add(new CrewMember($"Member{i}", CrewRole.Pilot, CrewStatus.Available));
        }

        {
            var parts = new List<SeatPart>
            {
                new("root", 2, IsRoot: true),
                new("module1", 3, IsRoot: false),
            };
            var occupancy = CrewAssignment.DefaultFill(parts, roster);
            var seatedCount = occupancy.Values.Sum(names => names.Count);
            Assert.True(seatedCount <= parts.Sum(p => p.Capacity));
            Assert.True(seatedCount <= roster.Assignable.Count());
        }
        {
            var parts = new List<SeatPart>
            {
                new("root", 3, IsRoot: true),
                new("module1", 3, IsRoot: false),
            };
            var occupancy = CrewAssignment.DefaultFill(parts, roster);
            var allNames = occupancy.Values.SelectMany(names => names).ToList();
            Assert.Equal(allNames.Count, allNames.Distinct().Count());
        }
    }

    [Fact]
    public void CrewAssignment_ApplyManifest_drops_unknown_and_unavailable_names()
    {
        var parts = new List<SeatPart>
        {
            new("root", 2, IsRoot: true),
        };

        {
            var roster = new CrewRoster();
            roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));
            var manifest = new Dictionary<string, IReadOnlyList<string>>
            {
                { "root", new[] { "Alice", "Unknown" } },
            };
            var occupancy = CrewAssignment.ApplyManifest(parts, roster, manifest);
            Assert.Single(occupancy["root"]);
            Assert.Equal("Alice", occupancy["root"][0]);
        }
        {
            var roster = new CrewRoster();
            roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));
            roster.Add(new CrewMember("Bob", CrewRole.Engineer, CrewStatus.Assigned)); // Not available
            var manifest = new Dictionary<string, IReadOnlyList<string>>
            {
                { "root", new[] { "Alice", "Bob" } },
            };
            var occupancy = CrewAssignment.ApplyManifest(parts, roster, manifest);
            Assert.Single(occupancy["root"]);
            Assert.Equal("Alice", occupancy["root"][0]);
        }
    }

    [Fact]
    public void CrewAssignment_ApplyManifest_respects_capacity()
    {
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));
        roster.Add(new CrewMember("Bob", CrewRole.Engineer, CrewStatus.Available));
        roster.Add(new CrewMember("Charlie", CrewRole.Scientist, CrewStatus.Available));

        var parts = new List<SeatPart>
        {
            new("root", 2, IsRoot: true),
        };

        var manifest = new Dictionary<string, IReadOnlyList<string>>
        {
            { "root", new[] { "Alice", "Bob", "Charlie" } },
        };

        var occupancy = CrewAssignment.ApplyManifest(parts, roster, manifest);

        Assert.Equal(2, occupancy["root"].Count);
    }

    [Fact]
    public void CrewAssignment_ApplyManifest_ignores_unknown_parts()
    {
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));

        var parts = new List<SeatPart>
        {
            new("root", 1, IsRoot: true),
        };

        var manifest = new Dictionary<string, IReadOnlyList<string>>
        {
            { "unknown_part", new[] { "Alice" } },
        };

        var occupancy = CrewAssignment.ApplyManifest(parts, roster, manifest);

        Assert.Empty(occupancy);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void CrewAssignment_MarkAssigned_sets_all_seated_to_Assigned()
    {
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Alice", CrewRole.Pilot, CrewStatus.Available));
        roster.Add(new CrewMember("Bob", CrewRole.Engineer, CrewStatus.Available));
        roster.Add(new CrewMember("Charlie", CrewRole.Scientist, CrewStatus.Available));

        var occupancy = new Dictionary<string, IReadOnlyList<string>>
        {
            { "root", new[] { "Alice", "Bob" } },
        };

        CrewAssignment.MarkAssigned(roster, occupancy);

        Assert.Equal(CrewStatus.Assigned, roster.Find("Alice")!.Status);
        Assert.Equal(CrewStatus.Assigned, roster.Find("Bob")!.Status);
        Assert.Equal(CrewStatus.Available, roster.Find("Charlie")!.Status);
    }

    #endregion CrewAssignment Tests

    #region Corpus Tests

    [Trait("Tier", "Install")]
    [InstallFact]
    public void PartCrewCapacity_catalogue_has_crewed_parts()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
        {
            _out.WriteLine("no install");
            return;
        }

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));

        var total = catalogue.Parts.Count;
        var withCapacity = 0;
        var totalSeats = 0;

        foreach (var part in catalogue.Parts)
        {
            var capacity = PartCrewCapacity.Read(part);
            if (capacity > 0)
            {
                withCapacity++;
                totalSeats += capacity;
            }
        }

        _out.WriteLine($"CrewCapacity: {withCapacity} of {total} parts have capacity > 0, total seats {totalSeats}");
        Assert.True(withCapacity > 0, "catalogue should have crewed parts");
    }

    #endregion Corpus Tests
}
