// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Newtonsoft.Json;
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 402 (career step 01): the mode table, the difficulty presets and options, game.json and career.json, and the rules that read a difficulty today.</summary>
public class CareerModes402Tests
{
    private static string TempRoot() => Path.Combine(TestTemp.Root, "periapsis-402-" + System.Guid.NewGuid().ToString("N"));

    private static void Cleanup(string root)
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
    }

    // ---- the mode table ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Sandbox", false, false, false, false, false, false, false, false, false)]
    [InlineData("Science", false, true, false, false, false, true, false, false, true)]
    [InlineData("Career", true, true, true, true, true, true, true, true, true)]
    public void The_mode_table_gives_each_mode_its_systems(string mode, bool funds, bool science, bool reputation, bool contracts, bool facilities, bool tech, bool strategies, bool hireable, bool options)
    {
        Assert.Equal(funds, GameModeRules.HasFunds(mode));
        Assert.Equal(science, GameModeRules.HasScience(mode));
        Assert.Equal(reputation, GameModeRules.HasReputation(mode));
        Assert.Equal(contracts, GameModeRules.HasContracts(mode));
        Assert.Equal(facilities, GameModeRules.HasFacilityLevels(mode));
        Assert.Equal(tech, GameModeRules.HasTechTree(mode));
        Assert.Equal(strategies, GameModeRules.HasStrategies(mode));
        Assert.Equal(hireable, GameModeRules.CrewHireable(mode));
        Assert.Equal(options, GameModeRules.HasDifficultyOptions(mode));
    }

    [Theory]
    [InlineData(null, "Sandbox")]
    [InlineData("career", "Career")]
    [InlineData(" SCIENCE ", "Science")]
    [InlineData("Scenario", null)]
    public void A_mode_name_is_matched_ignoring_case_and_an_unknown_one_has_no_canonical_name(string? text, string? expected) =>
        Assert.Equal(expected, GameModeRules.Canonical(text));

    [Fact]
    public void The_crew_rule_of_plan_344_reads_through_the_flags_and_an_unknown_mode_has_no_system_but_keeps_it()
    {
        Assert.True(GameModeRules.CrewReturnsAtOnce(null));
        Assert.True(GameModeRules.CrewReturnsAtOnce("sandbox"));
        Assert.False(GameModeRules.CrewReturnsAtOnce("Science"));
        Assert.False(GameModeRules.CrewReturnsAtOnce("Career"));
        Assert.Equal(new[] { "Sandbox", "Science", "Career" }, GameModeRules.Modes);
        // An unknown mode has no system of its own, but still follows the crew rule of plan 344.
        Assert.False(GameModeRules.HasFunds("Scenario"));
        Assert.False(GameModeRules.HasDifficultyOptions("Scenario"));
        Assert.False(GameModeRules.CrewReturnsAtOnce("Scenario"));
        Assert.Equal("Scenario", GameModeRules.DisplayName(" Scenario "));
    }

    // ---- presets and options ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_presets_are_the_five_names_of_the_dictionary_and_only_normal_is_known()
    {
        Assert.Equal(new[] { "Easy", "Normal", "Moderate", "Hard" }, DifficultyPresets.Rows.Select(r => r.Name).ToArray());
        Assert.Equal(new[] { false, true, false, false }, DifficultyPresets.Rows.Select(r => r.Known).ToArray());
        Assert.All(DifficultyPresets.Rows, r => Assert.False(string.IsNullOrWhiteSpace(r.Source)));
    }

    [Fact]
    public void Normal_values_are_the_install_readings_with_neutral_multipliers()
    {
        var normal = DifficultyPresets.Create("normal");
        Assert.Equal("Normal", normal.Preset);
        Assert.Equal(7200.0, normal.RespawnTimerSeconds, 6);
        Assert.Equal(25000.0, normal.StartingFunds, 6);
        Assert.Equal(0.0, normal.StartingScience, 6);
        Assert.Equal(0.0, normal.StartingReputation, 6);
        Assert.Equal(1.0, normal.ReentryHeatScale, 6);
        Assert.Equal(1.0, normal.FundsGainMultiplier, 6);
        Assert.True(normal.AllowRevertToLaunch && normal.AllowRevertToEditor && normal.AllowQuicksave && normal.AllowQuickload && normal.MissingCrewsRespawn);
        Assert.False(normal.AutoHireCrews || normal.IndestructibleFacilities || normal.AllowStockVessels);
    }

    [Fact]
    public void Create_hands_out_copies_and_an_unknown_name_starts_a_custom_game_from_normal()
    {
        var a = DifficultyPresets.Create("Normal");
        a.StartingFunds = 1;
        Assert.Equal(25000.0, DifficultyPresets.Create("Normal").StartingFunds, 6);
        var custom = DifficultyPresets.Create("Custom");
        Assert.Equal("Custom", custom.Preset);
        Assert.Equal(25000.0, custom.StartingFunds, 6);
        Assert.Equal("Custom", DifficultyPresets.Create("nonsense").Preset);
    }

    [Fact]
    public void Custom_is_detected_when_any_value_differs_from_the_preset()
    {
        var d = DifficultyPresets.Create("Normal");
        Assert.Equal("Normal", d.DetectedPreset());
        d.FundsGainMultiplier = 0.5;
        Assert.Equal("Custom", d.DetectedPreset());
        d.FundsGainMultiplier = 1.0;
        Assert.Equal("Normal", d.DetectedPreset());
        d.AllowQuickload = false;
        Assert.Equal("Custom", d.DetectedPreset());
    }

    [Fact]
    public void A_preset_whose_values_are_not_known_keeps_its_name_until_a_value_changes()
    {
        var hard = DifficultyPresets.Create("Hard");
        Assert.Equal("Hard", hard.Preset);
        Assert.Equal("Hard", hard.DetectedPreset());
        hard.ReentryHeatScale = 1.5;
        Assert.Equal("Custom", hard.DetectedPreset());
        // Normal's values with no stored preset are Normal, not the first unknown row.
        var plain = DifficultyPresets.Create("Normal");
        plain.Preset = "Custom";
        Assert.Equal("Normal", plain.DetectedPreset());
    }

    [Fact]
    public void Every_option_reads_and_writes_in_the_unit_the_player_sees()
    {
        var d = DifficultyPresets.Create("Normal");
        var respawn = DifficultyOptions.Find("respawnTimerSeconds")!;
        Assert.Equal(2.0, respawn.Shown(d), 9);
        respawn.SetShown(d, 5);
        Assert.Equal(18000.0, d.RespawnTimerSeconds, 6);
        var heat = DifficultyOptions.Find("reentryHeatScale")!;
        Assert.Equal(100.0, heat.Shown(d), 9);
        heat.SetShown(d, 50);
        Assert.Equal(0.5, d.ReentryHeatScale, 9);
        heat.SetShown(d, 9999);
        Assert.Equal(2.0, d.ReentryHeatScale, 9);
        var revert = DifficultyOptions.Find("allowRevertToLaunch")!;
        revert.SetShown(d, 0);
        Assert.False(d.AllowRevertToLaunch);
        Assert.Equal(DifficultyOptions.All.Count, DifficultyOptions.All.Select(o => o.Id).Distinct().Count());
        Assert.All(DifficultyOptions.All, o => Assert.Contains(o.Effect, new[] { DifficultyEffect.Active, DifficultyEffect.Stored }));
    }

    [Fact]
    public void The_difficulty_page_lists_only_what_the_mode_has()
    {
        Assert.Empty(DifficultyOptions.For("Sandbox"));
        var science = DifficultyOptions.For("Science").Select(o => o.Id).ToArray();
        var career = DifficultyOptions.For("Career").Select(o => o.Id).ToArray();
        Assert.Contains("startingScience", science);
        Assert.Contains("scienceGainMultiplier", science);
        Assert.DoesNotContain("startingFunds", science);
        Assert.DoesNotContain("fundsGainMultiplier", science);
        Assert.DoesNotContain("reputationGainMultiplier", science);
        Assert.Contains("startingFunds", career);
        Assert.Contains("startingReputation", career);
        Assert.Contains("declinePenaltyMultiplier", career);
        Assert.True(career.Length > science.Length);
        Assert.Contains("reentryHeatScale", science);
        Assert.Contains("allowQuicksave", science);
    }

    [Theory]
    [InlineData("Starting Funds: <<1>>", "Starting Funds")]
    [InlineData("Crew respawn timer: <<1>> hours", "Crew respawn timer")]
    [InlineData("Missing Crews Respawn", "Missing Crews Respawn")]
    [InlineData("Part Upgrades: yes", "Part Upgrades: yes")]
    public void An_option_label_drops_its_value_placeholder(string text, string expected) => Assert.Equal(expected, DifficultyOptions.LabelStem(text));

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_text_key_is_in_the_installs_dictionary_and_the_mode_cards_read()
    {
        var root = KspCorpus.InstallRootRequired;
        var texts = CareerTexts.Load(root, out var error);
        Assert.Null(error);
        foreach (var key in CareerTexts.AllKeys())
            Assert.NotEqual(key, texts.Get(key));
        Assert.Empty(texts.Missing);
        Assert.Equal("Sandbox", texts.ModeName("Sandbox"));
        Assert.Equal("Science", texts.ModeName("Science"));
        Assert.Equal("Career", texts.ModeName("Career"));
        Assert.Contains("gather scientific data", texts.ModeDescription("Science"));
        Assert.Contains("space program. Funds, Reputation", texts.ModeDescription("Career"));
        Assert.Equal("Moderate", texts.PresetName("Moderate"));
        Assert.Equal("Custom", texts.PresetName("Custom"));
        foreach (var option in DifficultyOptions.All)
            Assert.DoesNotContain("<<", texts.OptionLabel(option));
    }

    [Fact]
    public void Texts_without_a_dictionary_show_their_keys_and_list_them()
    {
        var texts = new CareerTexts(null);
        Assert.Equal("#autoLOC_190722", texts.ModeName("Career"));
        Assert.Contains("#autoLOC_190722", texts.Missing);
    }

    // ---- game.json and career.json ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_sandbox_game_is_written_as_before_with_no_difficulty_and_no_career_file()
    {
        var root = TempRoot();
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Free play");
            var json = File.ReadAllText(Path.Combine(root, slug, "game.json"));
            Assert.DoesNotContain("difficulty", json);
            Assert.False(File.Exists(Path.Combine(root, slug, "career.json")));
            Assert.Equal("Sandbox", folder.ReadMode(slug));
            var read = folder.ReadDifficulty(slug);
            Assert.True(read.AllowRevertToLaunch && read.AllowRevertToEditor && read.AllowQuicksave && read.AllowQuickload);
            Assert.Equal(CareerState.Empty().Funds, folder.ReadCareer(slug).Funds);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void A_career_game_stores_its_mode_difficulty_and_a_career_file_with_the_starting_values()
    {
        var root = TempRoot();
        try
        {
            var folder = new GameFolder(root);
            var d = DifficultyPresets.Create("Normal");
            d.StartingFunds = 40000;
            d.StartingScience = 12;
            d.StartingReputation = 3;
            d.AllowQuickload = false;
            d.Preset = d.DetectedPreset();
            var slug = folder.CreateGame("Space program", "career", d);

            Assert.Equal("Career", folder.ReadMode(slug));
            var json = File.ReadAllText(Path.Combine(root, slug, "game.json"));
            Assert.Contains("\"mode\": \"Career\"", json);
            Assert.Contains("\"difficulty\"", json);
            var read = folder.ReadDifficulty(slug);
            Assert.Equal("Custom", read.Preset);
            Assert.False(read.AllowQuickload);
            Assert.Equal(40000.0, read.StartingFunds, 6);

            var career = folder.ReadCareer(slug);
            Assert.Equal(CareerState.CurrentVersion, career.Version);
            Assert.Equal(40000.0, career.Funds, 6);
            Assert.Equal(12.0, career.Science, 6);
            Assert.Equal(3.0, career.Reputation, 6);
            Assert.Empty(career.UnlockedTechNodes);
            Assert.True(File.Exists(Path.Combine(root, slug, "career.json")));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void A_science_game_has_science_but_no_funds_or_reputation()
    {
        var root = TempRoot();
        try
        {
            var folder = new GameFolder(root);
            var d = DifficultyPresets.Create("Normal");
            d.StartingScience = 25;
            var slug = folder.CreateGame("Lab", "Science", d);
            var career = folder.ReadCareer(slug);
            Assert.Equal(0.0, career.Funds, 6);
            Assert.Equal(25.0, career.Science, 6);
            Assert.Equal(0.0, career.Reputation, 6);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void A_science_or_career_game_with_no_difficulty_given_stores_normal()
    {
        var root = TempRoot();
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Defaults", "Career");
            var read = folder.ReadDifficulty(slug);
            Assert.Equal("Normal", read.Preset);
            Assert.True(read.SameValues(DifficultyPresets.ForMode("Career"))); // Normal's values with the network off (plan 444: only a chosen preset turns it on)
            Assert.Equal(25000.0, folder.ReadCareer(slug).Funds, 6);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void A_game_file_written_before_the_difficulty_existed_reads_as_the_defaults()
    {
        var root = TempRoot();
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Old", "Career");
            var path = Path.Combine(root, slug, "game.json");
            var text = File.ReadAllText(path);
            var node = Newtonsoft.Json.Linq.JObject.Parse(text);
            node.Remove("difficulty");
            File.WriteAllText(path, node.ToString());
            File.Delete(Path.Combine(root, slug, "career.json"));

            Assert.Equal("Career", folder.ReadMode(slug));
            Assert.True(folder.ReadDifficulty(slug).SameValues(DifficultyPresets.ForMode("Career")));
            Assert.Equal(0.0, folder.ReadCareer(slug).Funds, 6);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void A_difficulty_with_missing_fields_keeps_normals_values_for_them()
    {
        var read = JsonConvert.DeserializeObject<GameDifficulty>("{\"preset\":\"Custom\",\"allowQuicksave\":false}")!;
        Assert.False(read.AllowQuicksave);
        Assert.True(read.AllowQuickload);
        Assert.Equal(7200.0, read.RespawnTimerSeconds, 6);
    }

    [Fact]
    public void Career_state_round_trips_and_a_missing_or_damaged_file_reads_empty()
    {
        var root = TempRoot();
        try
        {
            Directory.CreateDirectory(root);
            Assert.False(CareerStore.Exists(root));
            Assert.Equal(0.0, CareerStore.Load(root, out var missing).Funds, 6);
            Assert.Null(missing);

            var state = new CareerState { Funds = 123.5, Science = 7, Reputation = -2 };
            state.UnlockedTechNodes.Add("start");
            state.Strategies.Add(new StrategyEntry { Name = "a", Commitment = 0.25, ActivatedUT = 9 });
            CareerStore.Save(root, state);
            CareerStore.Save(root, state);
            var read = CareerStore.Load(root);
            Assert.Equal(123.5, read.Funds, 6);
            Assert.Equal(-2.0, read.Reputation, 6);
            Assert.Equal(new[] { "start" }, read.UnlockedTechNodes);
            Assert.Equal(new[] { "a" }, read.Strategies.Select(e => e.Name).ToArray());
            Assert.False(File.Exists(CareerStore.PathIn(root) + ".tmp"));

            File.WriteAllText(CareerStore.PathIn(root), "{ not json");
            var damaged = CareerStore.Load(root, out var error);
            Assert.NotNull(error);
            Assert.Equal(0.0, damaged.Funds, 6);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Deleting_a_game_takes_its_career_file_with_it_and_overwriting_starts_fresh()
    {
        var root = TempRoot();
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Gone", "Career");
            folder.DeleteGame(slug);
            Assert.False(Directory.Exists(Path.Combine(root, slug)));
            Assert.Equal(0.0, folder.ReadCareer(slug).Funds, 6);
            Assert.True(folder.ReadDifficulty(slug).AllowQuicksave);
        }
        finally
        {
            Cleanup(root);
        }
    }

    // ---- rules that read a difficulty today --------------------------------------------------------------------------------------

    private static SimWorld MakeWorld()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        return new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
    }

    private static SimWorld CrashedWorld(bool respawn, double delaySeconds)
    {
        var world = MakeWorld();
        world.CrewReturnsAtOnce = false;
        world.MissingCrewsRespawn = respawn;
        world.CrewRespawnDelaySeconds = delaySeconds;
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Pilot_1", CrewRole.Pilot, CrewStatus.Available));
        world.SetRoster(roster);
        var parts = new[] { new CraftAssemblyPart("pod_1", "mk1pod", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0, ParentInstanceId: null) };
        world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, "Test"), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(System.StringComparer.Ordinal) { ["pod_1"] = new[] { "Pilot_1" } });
        return world;
    }

    [Fact]
    public void The_respawn_timer_sets_when_a_lost_person_returns()
    {
        var world = CrashedWorld(respawn: true, delaySeconds: 5400);
        world.LoseAllCrew(0);
        var member = world.Roster.Find("Pilot_1")!;
        Assert.Equal(CrewStatus.Missing, member.Status);
        Assert.Equal(world.UniversalTime + 5400.0, member.RespawnAtUt!.Value, 3);
        Assert.Empty(world.Roster.ReleaseRespawned(world.UniversalTime + 5399.0));
        Assert.Equal(new[] { "Pilot_1" }, world.Roster.ReleaseRespawned(world.UniversalTime + 5400.0));
    }

    [Fact]
    public void With_missing_crews_not_respawning_a_lost_person_has_no_return_time_and_never_comes_back()
    {
        var world = CrashedWorld(respawn: false, delaySeconds: 5400);
        world.LoseAllCrew(0);
        var member = world.Roster.Find("Pilot_1")!;
        Assert.Equal(CrewStatus.Missing, member.Status);
        Assert.Null(member.RespawnAtUt);
        Assert.Null(world.MissingReturnUt);
        Assert.Empty(world.Roster.ReleaseRespawned(1e12));
        Assert.Equal(CrewStatus.Missing, world.Roster.Find("Pilot_1")!.Status);
    }

    [Fact]
    public void The_default_respawn_delay_is_the_installs_two_hours()
    {
        Assert.Equal(7200.0, CrewRoster.RespawnDelaySeconds, 6);
        Assert.Equal(2.0, TrackingStationModel.RespawnHours, 9);
        Assert.Contains("2 hours", TrackingStationModel.TerminateText(1, false));
        Assert.Contains("do not return", TrackingStationModel.TerminateText(1, false, double.PositiveInfinity));
        Assert.Contains("back in the roster at once", TrackingStationModel.TerminateText(1, true, 2.0));
    }

    [Fact]
    public void The_messages_say_when_missing_crews_never_return()
    {
        var lost = new[] { "Jeb" };
        Assert.Contains("do not return", Periapsis.Sim.Messages.MessageTexts.CrewLostBody(lost, "Ship", false, ""));
        Assert.Contains("Missing until 5 Jan", Periapsis.Sim.Messages.MessageTexts.CrewLostBody(lost, "Ship", false, "5 Jan"));
        Assert.Contains("do not return", Periapsis.Sim.Messages.MessageTexts.TerminatedBody("Ship", lost, false, ""));
    }

    [Fact]
    public void A_revert_needs_a_record_and_the_difficultys_permission()
    {
        var record = new RevertRecord("Craft", "c.craft", "VAB", "Pad", 0.0, "x");
        var allow = DifficultyPresets.Create("Normal");
        Assert.True(RevertRule.CanRevertToLaunch(record, allow));
        Assert.True(RevertRule.CanRevertToEditor(record, allow));
        Assert.False(RevertRule.CanRevertToLaunch(null, allow));
        var launchOff = allow.Clone();
        launchOff.AllowRevertToLaunch = false;
        Assert.False(RevertRule.CanRevertToLaunch(record, launchOff));
        Assert.True(RevertRule.CanRevertToEditor(record, launchOff));
        var editorOff = allow.Clone();
        editorOff.AllowRevertToEditor = false;
        Assert.True(RevertRule.CanRevertToLaunch(record, editorOff));
        Assert.False(RevertRule.CanRevertToEditor(record, editorOff));
    }

    // ---- the seams of plans 406 and 407 ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null, false)]
    [InlineData("Scenario", false)]
    [InlineData("science", true)]
    [InlineData("Career", true)]
    public void The_science_gate_is_the_mode_tables_flag(string? mode, bool expected)
    {
        Assert.Equal(expected, Periapsis.Sim.Science.ScienceModeGate.Enabled(mode));
        Assert.Equal(GameModeRules.HasScience(mode), Periapsis.Sim.Science.ScienceModeGate.Enabled(mode));
    }

    [Fact]
    public void The_career_state_is_the_ledgers_balance_and_holds_the_folded_texts()
    {
        var state = new CareerState { Science = 30 };
        var ledger = new Periapsis.Sim.Science.ScienceLedger { Enabled = true };
        ledger.UseBalance(state);
        Assert.Equal(30.0, ledger.Balance, 6);
        state.Points = 12;
        Assert.Equal(12.0, state.Science, 6);
        state.ScienceArchiveText = "a";
        state.TechStateText = "b";
        var read = JsonConvert.DeserializeObject<CareerState>(JsonConvert.SerializeObject(state))!;
        Assert.Equal("a", read.ScienceArchiveText);
        Assert.Equal("b", read.TechStateText);
        Assert.Equal(12.0, read.Science, 6);
        Assert.DoesNotContain("points", JsonConvert.SerializeObject(state));
    }
}
