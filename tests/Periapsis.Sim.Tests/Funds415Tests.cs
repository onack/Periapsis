// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Newtonsoft.Json;
using Periapsis.Data.Parts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 415 (career step 02): part and craft costs, the funds account, the launch charge and its refusal, the recovery refund by distance, the summary and the mode gating. The expected numbers are
/// worked by hand from the part and resource figures written in the fixtures below (liquid fuel 0.8, oxidizer 0.18 per unit; the recovery table of <see cref="FundsTuning"/>), not from the code under test.
/// </summary>
public class Funds415Tests
{
    private readonly ITestOutputHelper _out;

    public Funds415Tests(ITestOutputHelper output) => _out = output;

    // A tank of 100 liquid fuel and 120 oxidizer costing 300 with them: full content 100 x 0.8 + 120 x 0.18 = 80 + 21.6 = 101.6, so dry 198.4. Half full: 40 + 10.8 = 50.8.
    private const string Parts = """
        PART
        {
            name = test.tank
            mass = 1
            cost = 300
            RESOURCE
            {
                name = LiquidFuel
            amount = 100
            maxAmount = 100
        }
            RESOURCE
            {
                name = Oxidizer
            amount = 120
            maxAmount = 120
        }
        }
        PART
        {
            name = test.pod
            mass = 0.8
            cost = 1000
            CrewCapacity = 1
            category = Pods
        }
        PART
        {
            name = test.clamp
            mass = 0.1
            cost = 200
            MODULE
            {
                name = LaunchClamp
            }
        }
        PART
        {
            name = test.bell
            mass = 2
            cost = 500
            MODULE
            {
                name = ModulePartVariants
                baseVariant = Double
                VARIANT
                {
                    name = Double
                }
                VARIANT
                {
                    name = Single
                    cost = 20
                }
            }
        }
        PART
        {
            name = demo.probeCore
            mass = 0.0015
            cost = 600
        }
        PART
        {
            name = demo.fuelTank
            mass = 0.004
            cost = 400
            RESOURCE
            {
                name = LiquidFuel
            amount = 30
            maxAmount = 30
        }
            RESOURCE
            {
                name = LiquidFuel
            amount = 50
            maxAmount = 50
        }
        }
        PART
        {
            name = test.costly
            mass = 1
            cost = 900
            entryCost = 700
            TechRequired = start
        }
        """;

    private static readonly PartCatalogue Catalogue = PartCatalogue.FromText(Parts);

    private static readonly Dictionary<string, double> Units = new(StringComparer.Ordinal) { ["LiquidFuel"] = 0.8, ["Oxidizer"] = 0.18 };

    private static PartDefinition Def(string name) => Lookup(name)!;

    private static PartDefinition? Lookup(string name) => Catalogue.TryGet(name, out var d) ? d : null;

    // ---- part and craft cost ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_tank_costs_its_cost_full_and_the_cost_less_the_full_content_empty_and_half_filled_is_dry_plus_half_the_fuel()
    {
        var tank = Def("test.tank");
        Assert.Equal(101.6, PartCostRules.FullResourceValue(tank, Units), 9);
        Assert.Equal(198.4, PartCostRules.Dry(tank, null, Units), 9);
        var full = CraftCostRules.OfPart(tank, null, null, Units);
        Assert.Equal(198.4, full.Dry, 9);
        Assert.Equal(101.6, full.Resources, 9);
        Assert.Equal(300.0, full.Total, 9);

        var amounts = new Dictionary<string, double> { ["LiquidFuel"] = 50, ["Oxidizer"] = 60 };
        var half = CraftCostRules.OfPart(tank, null, amounts, Units);
        Assert.Equal(50.8, half.Resources, 9);
        Assert.Equal(198.4 + 50.8, half.Total, 9);
        var empty = CraftCostRules.OfPart(tank, null, new Dictionary<string, double>(), Units);
        Assert.Equal(198.4, empty.Total, 9);
    }

    [Fact]
    public void A_variant_adds_its_cost_delta_and_the_default_adds_none()
    {
        Assert.Equal(520.0, PartCostRules.Dry(Def("test.bell"), "Single", Units), 9);
        Assert.Equal(500.0, PartCostRules.Dry(Def("test.bell"), "Double", Units), 9);
        Assert.Equal(500.0, PartCostRules.Dry(Def("test.bell"), null, Units), 9);
    }

    [Fact]
    public void A_craft_file_costs_the_sum_of_its_parts_and_a_RESOURCE_node_sets_what_the_tank_holds()
    {
        var full = CraftCostRules.OfCraftText(TestCraftHelper.TestCraftText, Lookup, Units);
        // probe core 600 + fuel tank 400 (the file has no RESOURCE nodes: full tanks, 80 x 0.8 = 64 of the 400).
        Assert.Equal(1000.0, full.Total, 9);
        Assert.Equal(64.0, full.Resources, 9);
        Assert.Equal(0, full.Unpriced);

        var half = TestCraftHelper.TestCraftText.Replace("link = demo.probeCore_1\n}", "link = demo.probeCore_1\n    RESOURCE\n    {\n        name = LiquidFuel\n        amount = 40\n        maxAmount = 50\n    }\n}");
        var partial = CraftCostRules.OfCraftText(half, Lookup, Units);
        // Only the fuel tank's instance RESOURCE changes: 40 x 0.8 = 32 instead of 64.
        Assert.Equal(1000.0 - 32.0, partial.Total, 9);
    }

    [Fact]
    public void An_editor_draft_costs_what_is_in_it_with_the_fills_the_player_chose()
    {
        var draft = new EditorAssemblyDraft();
        var tank = draft.PlaceRoot("test.tank", massTonnes: 1.0);
        Assert.Equal(300.0, CraftCostRules.OfDraft(draft, Lookup, Units).Total, 9);
        draft.UpdateLaunchSettings(tank, s => s.WithResourceFill("LiquidFuel", 0).WithResourceFill("Oxidizer", 0));
        Assert.Equal(198.4, CraftCostRules.OfDraft(draft, Lookup, Units).Total, 9);
        draft.UpdateLaunchSettings(tank, s => s.WithResourceFill("LiquidFuel", 50));
        // 50 liquid fuel (40) and the oxidizer still empty.
        Assert.Equal(198.4 + 40.0, CraftCostRules.OfDraft(draft, Lookup, Units).Total, 9);
    }

    [Fact]
    public void A_launch_clamp_is_in_the_total_and_left_out_of_the_launch_charge()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("test.pod", massTonnes: 0.8);
        draft.PlaceFree("test.clamp", Periapsis.Sim.Math.Pose.Identity, massTonnes: 0.1);
        var cost = CraftCostRules.OfDraft(draft, Lookup, Units);
        Assert.Equal(1200.0, cost.Total, 9);
        Assert.Equal(200.0, cost.ClampValue, 9);
        Assert.Equal(1000.0, cost.LaunchCharge, 9);
    }

    [Fact]
    public void A_part_the_catalogue_does_not_know_costs_nothing_and_is_counted()
    {
        var cost = CraftCostRules.Compute(new[] { new CostedPart("nope", null, null), new CostedPart("test.pod", null, null) }, Lookup, Units);
        Assert.Equal(1000.0, cost.Total, 9);
        Assert.Equal(1, cost.Unpriced);
    }

    // ---- the account -----------------------------------------------------------------------------------------------------------------------

    private static FundsAccount Account(double funds, out CareerState state, GameDifficulty? difficulty = null)
    {
        var s = new CareerState { Funds = funds };
        state = s;
        var d = difficulty ?? DifficultyPresets.ForMode(GameModeRules.Career);
        return new FundsAccount(s, () => d);
    }

    [Fact]
    public void Spending_takes_the_amount_with_a_reason_and_refuses_without_taking_when_short()
    {
        var account = Account(1000, out var state);
        var changes = new List<FundsChange>();
        account.Changed += changes.Add;
        Assert.True(account.TrySpend(400, FundsReason.EntryPurchase));
        Assert.Equal(600.0, state.Funds, 9);
        Assert.False(account.TrySpend(600.5, FundsReason.Launch));
        Assert.Equal(600.0, state.Funds, 9);
        Assert.True(account.TrySpend(600, FundsReason.Launch));
        Assert.Equal(0.0, account.Balance, 9);
        Assert.Equal(new[] { FundsReason.EntryPurchase, FundsReason.Launch }, changes.Select(c => c.Reason).ToArray());
        Assert.Equal(-400.0, changes[0].Amount, 9);
    }

    [Fact]
    public void A_hire_spends_through_the_crew_funds_interface()
    {
        var account = Account(15000, out _);
        ICrewFunds purse = account;
        Assert.True(purse.TrySpend(CrewHiring.CostOf(0)));
        Assert.Equal(5000.0, purse.Balance, 9);
        Assert.False(purse.TrySpend(CrewHiring.CostOf(1)));
    }

    [Fact]
    public void The_rewards_multiplier_scales_a_payout()
    {
        var d = DifficultyPresets.ForMode(GameModeRules.Career);
        d.FundsGainMultiplier = 1.5;
        var account = Account(0, out _, d);
        Assert.Equal(300.0, account.Rewarded(200.0), 9);
    }

    [Fact]
    public void Revert_to_launch_keeps_the_charge_paid_and_revert_to_the_building_gives_it_back_and_a_refused_charge_takes_nothing()
    {
        var account = Account(5000, out var state);
        Assert.True(account.TryCharge(1200));
        Assert.Equal(3800.0, state.Funds, 9);
        account.Earn(500, FundsReason.Recovery); // earned in the flight
        account.RestoreLaunch();
        Assert.Equal(3800.0, state.Funds, 9);
        account.RefundLaunch();
        Assert.Equal(5000.0, state.Funds, 9);
        Assert.False(account.HasLaunchMark);

        var poor = Account(100, out var poorState);
        Assert.False(poor.TryCharge(150));
        Assert.Equal(100.0, poorState.Funds, 9);
        Assert.False(poor.HasLaunchMark);
    }

    [Fact]
    public void The_launch_mark_survives_the_save_file()
    {
        var account = Account(5000, out var state);
        account.TryCharge(1200);
        var loaded = JsonConvert.DeserializeObject<CareerState>(JsonConvert.SerializeObject(state))!;
        Assert.Equal(3800.0, loaded.Funds, 9);
        Assert.Equal(3800.0, loaded.LaunchFundsAfter!.Value, 9);
        Assert.Equal(1200.0, loaded.LaunchCharge, 9);
    }

    // ---- recovery by distance -------------------------------------------------------------------------------------------------------------

    private const double Radius = 600_000.0;
    private static readonly double Half = System.Math.PI * Radius;

    [Fact]
    public void The_recovery_share_falls_linearly_from_the_ceiling_to_the_floor_and_stays_there()
    {
        // [H] table: 0.98 at the centre, 0.25 at half the circumference, linear between: 0.615 half-way, 0.4325 three quarters of the way.
        Assert.Equal(0.98, FundsTuning.RecoveryFraction(0, Half), 9);
        Assert.Equal(0.615, FundsTuning.RecoveryFraction(Half / 2, Half), 9);
        Assert.Equal(0.25, FundsTuning.RecoveryFraction(Half, Half), 9);
        Assert.Equal(0.25, FundsTuning.RecoveryFraction(Half * 3, Half), 9);
        Assert.Equal(0.98 + (0.25 - 0.98) * 0.25, FundsTuning.RecoveryFraction(Half / 4, Half), 9);
    }

    [Fact]
    public void The_payout_splits_parts_and_resources_and_leaves_the_clamps_out()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("test.tank", massTonnes: 1.0); // dry 198.4, resources 101.6
        draft.PlaceFree("test.pod", Periapsis.Sim.Math.Pose.Identity, massTonnes: 0.8); // 1000
        draft.PlaceFree("test.clamp", Periapsis.Sim.Math.Pose.Identity, massTonnes: 0.1); // 200, never paid back
        var cost = CraftCostRules.OfDraft(draft, Lookup, Units);
        var atCentre = RecoveryRules.Value(cost, 0, Radius, 1.0);
        Assert.Equal((198.4 + 1000.0) * 0.98, atCentre.PartsRefund, 9);
        Assert.Equal(101.6 * 0.98, atCentre.ResourcesRefund, 9);
        var halfway = RecoveryRules.Value(cost, Half / 2, Radius, 1.5);
        Assert.Equal((198.4 + 1000.0) * 0.615 * 1.5, halfway.PartsRefund, 9);
        Assert.Equal(101.6 * 0.615 * 1.5, halfway.ResourcesRefund, 9);
    }

    [Fact]
    public void Surface_distance_is_the_arc_between_two_body_fixed_points()
    {
        var a = new Vec3(Radius, 0, 0);
        var b = new Vec3(0, Radius, 0);
        Assert.Equal(Radius * System.Math.PI / 2, RecoveryRules.SurfaceDistance(a, b, Radius), 6);
        Assert.Equal(0.0, RecoveryRules.SurfaceDistance(a, a, Radius), 6);
    }

    // ---- the session ----------------------------------------------------------------------------------------------------------------------

    private static string WriteCraft()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-funds-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "probe.craft");
        File.WriteAllText(path, TestCraftHelper.TestCraftText);
        return path;
    }

    private static DemoFreePlaySession Session(string mode, double funds, out CareerState state, DemoFreePlaySession? baseSession = null)
    {
        var s = baseSession ?? TestCraftHelper.CreateSession();
        s.GameMode = mode;
        var d = DifficultyPresets.ForMode(mode);
        s.Difficulty = d;
        s.TechParts = Catalogue;
        s.ResourceUnitCosts = Units;
        state = new CareerState { Funds = funds };
        if (GameModeRules.HasFunds(mode))
            s.Funds = new FundsAccount(state, () => s.Difficulty);
        return s;
    }

    [Fact]
    public void A_career_launch_is_charged_its_cost_and_a_launch_the_funds_cannot_pay_is_refused_with_the_amounts_and_takes_nothing()
    {
        var s = Session(GameModeRules.Career, 5000, out var state);
        var path = WriteCraft();
        Assert.Null(s.LaunchFundsRefusalForCraftFile(path));
        Assert.Equal(1000.0, s.ChargeLaunch(path), 9);
        Assert.Equal(4000.0, state.Funds, 9);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Launch cost"));

        var poor = Session(GameModeRules.Career, 999, out var poorState);
        var refusal = poor.LaunchFundsRefusalForCraftFile(WriteCraft());
        Assert.NotNull(refusal);
        Assert.Contains("1,000", refusal);
        Assert.Contains("999", refusal);
        Assert.Equal(999.0, poorState.Funds, 9);
        _out.WriteLine(refusal!);
    }

    [Fact]
    public void Sandbox_and_science_have_no_funds_so_nothing_is_charged_or_refused()
    {
        foreach (var mode in new[] { GameModeRules.Sandbox, GameModeRules.Science })
        {
            var s = Session(mode, 0, out var state);
            Assert.Null(s.Funds);
            Assert.False(s.FundsActive);
            var path = WriteCraft();
            Assert.Null(s.LaunchFundsRefusalForCraftFile(path));
            Assert.Equal(0.0, s.ChargeLaunch(path), 9);
            Assert.Equal(0.0, state.Funds, 9);
            Assert.Null(s.RecoveryPreview(0));
        }
    }

    [Fact]
    public void A_craft_that_cannot_be_read_is_never_charged_or_refused()
    {
        var s = Session(GameModeRules.Career, 10, out var state);
        Assert.Null(s.LaunchFundsRefusalForCraftFile(Path.Combine(TestTemp.Root, "does-not-exist.craft")));
        Assert.Equal(0.0, s.ChargeLaunch(Path.Combine(TestTemp.Root, "does-not-exist.craft")), 9);
        Assert.Equal(10.0, state.Funds, 9);
    }

    private const string PodCatalogueText = """
        PART
        {
            name = test.pod
            mass = 0.8
            cost = 1000
            CrewCapacity = 1
            category = Pods
        }
        """;

    private static DemoFreePlaySession PodSession(string mode, double funds, out CareerState state, Action<GameDifficulty>? tune = null)
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        s.GameMode = mode;
        var d = DifficultyPresets.ForMode(mode);
        tune?.Invoke(d);
        s.Difficulty = d;
        s.TechParts = PartCatalogue.FromText(PodCatalogueText);
        s.ResourceUnitCosts = Units;
        state = new CareerState { Funds = funds };
        if (GameModeRules.HasFunds(mode))
            s.Funds = new FundsAccount(state, () => s.Difficulty);
        return s;
    }

    private static Vec3 BodyFixedOf(DemoFreePlaySession s, int index)
    {
        Assert.True(s.TryVesselInertialPosition(index, out var inertial));
        var body = s.World.Bodies.First(b => b.Id == s.PadBodyId);
        s.World.BodyPositions.TryGetValue(body.Id, out var centre);
        return BodyFixedFrame.FromInertial(inertial - centre, body.RotationAngleAt(s.UniversalTime));
    }

    [Fact]
    public void Recovering_at_the_pad_pays_the_ceiling_share_of_the_vessels_value()
    {
        var s = PodSession(GameModeRules.Career, 100, out var state);
        s.RelocatePad(BodyFixedOf(s, 0));
        var preview = s.RecoveryPreview(0)!;
        Assert.Equal(0.0, preview.DistanceMetres, 3);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        // One pod costing 1000, no tanks: 0.98 of it.
        Assert.Equal(100.0 + 980.0, state.Funds, 6);
        var funds = s.LastRecovery!.Funds!;
        Assert.Equal(980.0, funds.PartsRefund, 6);
        Assert.Equal(0.0, funds.ResourcesRefund, 6);
        Assert.Equal(0.98, funds.Fraction, 9);
        Assert.Equal(980.0, preview.Total, 6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Recovering_a_quarter_of_the_way_round_pays_the_share_the_table_gives_there_times_the_rewards_multiplier()
    {
        var s = PodSession(GameModeRules.Career, 0, out var state, d => d.FundsGainMultiplier = 2.0);
        var here = BodyFixedOf(s, 0);
        // A pad a quarter turn away over the surface: distance R x pi/2, which is half of half the circumference.
        var away = Vec3.Cross(here, Vec3.UnitZ).Normalized * here.Magnitude;
        s.RelocatePad(away);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        var funds = s.LastRecovery!.Funds!;
        Assert.Equal(Radius * System.Math.PI / 2, funds.DistanceMetres, 0);
        Assert.Equal(0.615, funds.Fraction, 6);
        Assert.Equal(1000.0 * 0.615 * 2.0, state.Funds, 3);
    }

    [Fact]
    public void The_summary_names_the_vessel_and_the_crew_with_their_experience_and_the_funds_lines()
    {
        var s = PodSession(GameModeRules.Career, 0, out _);
        s.RelocatePad(BodyFixedOf(s, 0));
        var name = s.PrimaryCrew.Values.Single().Single();
        var home = s.World.Bodies.First(b => b.Id == s.PadBodyId).Name!;
        s.World.Roster.Update(name, m => CrewFlightLog.Record(CrewFlightLog.Record(m, "Orbit", home), "Flight", home));
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        var summary = s.LastRecovery!;
        Assert.NotNull(summary.Funds);
        Assert.True(summary.ExperienceShown);
        var crew = Assert.Single(summary.Crew);
        Assert.Equal(name, crew.Name);
        // Home body: the orbit is worth 2 points, which is level 1 (thresholds 0, 2, 8, ...).
        Assert.Equal(2.0, crew.PointsGained, 9);
        Assert.Equal(0, crew.LevelBefore);
        Assert.Equal(1, crew.LevelAfter);
        Assert.True(crew.LevelledUp);
        var lines = summary.Lines();
        Assert.Contains(lines, l => l.StartsWith("Funds from recovered parts"));
        Assert.Contains(lines, l => l.Contains(name) && l.Contains("level 0 to 1"));
        foreach (var line in lines)
            _out.WriteLine(line);
    }

    [Fact]
    public void A_tourist_gets_no_experience_line_and_no_experience()
    {
        var s = PodSession(GameModeRules.Career, 0, out _);
        s.RelocatePad(BodyFixedOf(s, 0));
        var name = s.PrimaryCrew.Values.Single().Single();
        var home = s.World.Bodies.First(b => b.Id == s.PadBodyId).Name!;
        s.World.Roster.Update(name, m => m with { Role = CrewRole.Tourist });
        s.World.Roster.Update(name, m => CrewFlightLog.Record(CrewFlightLog.Record(m, "Orbit", home), "Flight", home)); // written directly, as the other test does
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        var summary = s.LastRecovery!;
        Assert.Empty(summary.Crew);
        Assert.DoesNotContain(summary.Lines(), l => l.Contains(name));
        // A contract's experience award does not reach a tourist either.
        var before = s.Roster.Find(name)!.ExtraPoints;
        s.AwardExperience(name, 5.0);
        Assert.Equal(before, s.Roster.Find(name)!.ExtraPoints, 9);
    }

    [Fact]
    public void Science_mode_shows_the_science_and_crew_but_no_funds_and_sandbox_shows_neither_funds_nor_science()
    {
        var s = PodSession(GameModeRules.Science, 0, out var state);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        var summary = s.LastRecovery!;
        Assert.Null(summary.Funds);
        Assert.True(summary.ScienceShown);
        Assert.Single(summary.Crew);
        Assert.DoesNotContain(summary.Lines(), l => l.Contains("Funds"));
        Assert.Contains(summary.Lines(), l => l.StartsWith("Science recovered"));
        Assert.Equal(0.0, state.Funds, 9);

        var sandbox = PodSession(GameModeRules.Sandbox, 0, out _);
        Assert.Null(sandbox.RemoveVessel(0, VesselRemoval.Recover));
        var sandboxSummary = sandbox.LastRecovery!;
        Assert.Null(sandboxSummary.Funds);
        Assert.False(sandboxSummary.ScienceShown);
        Assert.DoesNotContain(sandboxSummary.Lines(), l => l.StartsWith("Funds") || l.StartsWith("Science"));
    }

    [Fact]
    public void Terminating_a_vessel_pays_nothing_and_leaves_no_summary()
    {
        var s = PodSession(GameModeRules.Career, 50, out var state);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Terminate));
        Assert.Equal(50.0, state.Funds, 9);
        Assert.Null(s.LastRecovery);
    }

    // ---- entry purchase (plan 407's hook) ------------------------------------------------------------------------------------------------

    [Fact]
    public void An_entry_cost_is_asked_only_when_the_difficulty_does_not_bypass_it_and_is_paid_once()
    {
        var s = PodSession(GameModeRules.Career, 1000, out var state, d => d.BypassEntryPurchaseAfterResearch = false);
        var part = Def("test.costly");
        // Not a start node here (the session has no tree), so the entry is unpaid.
        Assert.False(s.EntryPaid(part));
        Assert.Null(s.TryPurchaseEntry(part));
        Assert.Equal(300.0, state.Funds, 9);
        Assert.True(s.EntryPaid(part));
        Assert.Equal("Nothing to pay for this part.", s.TryPurchaseEntry(part));
        Assert.Equal(300.0, state.Funds, 9);

        // Short of the entry cost the purchase is refused and takes nothing; with the bypass on by default nothing is asked.
        var poor = PodSession(GameModeRules.Career, 699, out var poorState, d => d.BypassEntryPurchaseAfterResearch = false);
        Assert.NotNull(poor.TryPurchaseEntry(part));
        Assert.Equal(699.0, poorState.Funds, 9);
        var normal = PodSession(GameModeRules.Career, 0, out _);
        Assert.True(normal.EntryPaid(part));
    }


    // ---- against the install ----------------------------------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_resource_unit_costs_are_read_from_the_definitions()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var costs = Periapsis.Sim.Config.ResourceDefinitionConfig.UnitCostsFromDirectory(Path.Combine(root, "GameData"));
        _out.WriteLine(string.Join(", ", costs.Select(kv => kv.Key + "=" + kv.Value)));
        Assert.Equal(0.8, costs["LiquidFuel"], 9);
        Assert.Equal(0.18, costs["Oxidizer"], 9);
        Assert.Equal(0.0, costs["ElectricCharge"], 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_stock_tank_costs_its_cfg_cost_full_and_that_less_the_fuel_empty()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var units = Periapsis.Sim.Config.ResourceDefinitionConfig.UnitCostsFromDirectory(Path.Combine(root, "GameData"));
        catalogue.TryGet("fuelTank", out var tank);
        // cost 500, 180 liquid fuel and 220 oxidizer: 180 x 0.8 + 220 x 0.18 = 144 + 39.6 = 183.6, so 316.4 dry.
        Assert.Equal(500.0, tank!.Cost!.Value, 9);
        var cost = CraftCostRules.OfPart(tank, null, null, units);
        Assert.Equal(500.0, cost.Total, 9);
        Assert.Equal(316.4, cost.Dry, 9);
        Assert.Equal(183.6, cost.Resources, 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_no_part_costs_less_than_the_fuel_in_it()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var units = Periapsis.Sim.Config.ResourceDefinitionConfig.UnitCostsFromDirectory(Path.Combine(root, "GameData"));
        var withCost = 0;
        var withResources = 0;
        var below = new List<string>();
        foreach (var part in catalogue.Parts)
        {
            if (part.Cost is not { } cost)
                continue;
            withCost++;
            var content = PartCostRules.FullResourceValue(part, units);
            if (content > 0)
                withResources++;
            if (cost + 1e-6 < content)
                below.Add(part.Name + " " + cost + " < " + content);
        }
        _out.WriteLine(withCost + " parts with a cost, " + withResources + " with resources, " + below.Count + " cost less than their full content");
        Assert.Empty(below);
        Assert.True(withCost > 200, "denominator: " + withCost);
    }

    private static DemoFreePlaySession? Pad(string mode)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        });
        var s = result.Session;
        s.GameMode = mode;
        s.Difficulty = DifficultyPresets.ForMode(mode);
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        return s;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_recovering_a_stock_craft_from_the_pad_pays_back_its_value_and_lists_the_science()
    {
        var s = Pad(GameModeRules.Career);
        if (s == null)
            return;
        var state = new CareerState { Funds = 0 };
        s.Funds = new FundsAccount(state, () => s.Difficulty);
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot!;
        var cost = s.CostOfCraftFile(Path.Combine(root, "Ships", "VAB", "Science Jr.craft"))!;
        _out.WriteLine("Science Jr. cost " + cost.Text() + ", resources " + cost.Resources.ToString("N1"));
        Assert.True(cost.Total > 1000 && cost.Resources > 100);
        Assert.Equal(0, cost.Unpriced);

        var ledgerBefore = s.ScienceBalance;
        var goo = s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == "GooExperiment").PartInstanceId;
        Assert.Null(s.RunExperiment(0, goo, 0));
        var vesselCost = CraftCostRules.OfVessel(s.World.Vessels[0], s.PartDefinitionByName, s.ResourceUnitCosts);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        var summary = s.LastRecovery!;
        var funds = summary.Funds!;
        _out.WriteLine(string.Join(" | ", summary.Lines()));
        // Recovered on the pad: the ceiling share of what the vessel was worth then (the tanks are full, no fuel has burned).
        Assert.InRange(funds.DistanceMetres, 0.0, 200.0);
        Assert.Equal(state.Funds, funds.Total, 6);
        Assert.Equal(vesselCost.Resources * funds.Fraction, funds.ResourcesRefund, 3);
        Assert.True(funds.Total > 0.9 * cost.Total * 0.9, "paid back " + funds.Total + " of " + cost.Total);
        // The science line equals what the ledger banked.
        Assert.Single(summary.Science);
        Assert.Equal(s.ScienceBalance - ledgerBefore, summary.ScienceTotal, 9);
        Assert.True(summary.ScienceTotal > 0.0);
    }
}
