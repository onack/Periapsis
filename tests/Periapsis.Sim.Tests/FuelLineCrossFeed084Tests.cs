// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 084: a fuel line carries its target end through the data layer, the editor, flight saves and
/// docking; engines reach the tanks of every section a line (or chain of lines) feeds into theirs; and a
/// feed set drains the tanks that drop soonest first.
/// </summary>
public class FuelLineCrossFeed084Tests
{
    private readonly ITestOutputHelper _output;

    public FuelLineCrossFeed084Tests(ITestOutputHelper output) => _output = output;

    // ---- Block A: carrying the target -------------------------------------------------------

    private const string SyntheticCraft = """
        ship = Lines
        version = 1.12.5
        type = VAB
        PART
        {
            part = core_100
            pos = 0,0,0
            rot = 0,0,0,1
            link = tank_200
            link = tank_300
        }
        PART
        {
            part = tank_200
            pos = 1,0,0
            rot = 0,0,0,1
            link = fuelLine_400
        }
        PART
        {
            part = tank_300
            pos = -1,0,0
            rot = 0,0,0,1
        }
        PART
        {
            part = fuelLine_400
            pos = 1,0,0
            rot = 0,0,0,1
            srfN = srfAttach,tank_200
            PARTDATA
            {
                tgt = 300
            }
        }
        PART
        {
            part = fuelLine_500
            pos = 1,0,0
            rot = 0,0,0,1
            PARTDATA
            {
                tgt = 999
            }
        }
        """;

    [Fact]
    public void Build_resolves_the_PARTDATA_target_to_the_instance_id_and_drops_an_unknown_one()
    {
        var asm = CraftAssembly.Build(CraftDocument.Parse(SyntheticCraft));

        var line = asm.Parts.Single(p => p.PartInstanceId == "fuelLine_400");
        Assert.Equal("tank_300", line.FuelLineTargetInstanceId);
        Assert.Equal("tank_200", line.ParentInstanceId);
        Assert.Null(asm.Parts.Single(p => p.PartInstanceId == "fuelLine_500").FuelLineTargetInstanceId);
        Assert.Null(asm.Parts.Single(p => p.PartInstanceId == "tank_200").FuelLineTargetInstanceId);
    }

    private const string DraftCatalogue = """
        PART
        {
            name = structuralPart
            mass = 0.05
            node_stack_top = 0, 1, 0, 0, 1, 0, 1
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 1
        }
        PART
        {
            name = fuelLine
            mass = 0.01
            node_stack_top = 0, 1, 0, 0, 1, 0, 1
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 1
            MODULE
            {
                name = CModuleFuelLine
            }
        }
        """;

    [Fact]
    public void Draft_round_trip_keeps_a_fuel_line_target()
    {
        var catalogue = PartCatalogue.FromText(DraftCatalogue);
        Assert.True(AttachmentNode.TryParse("node_stack_top", "0,1,0,0,1,0", out var top));
        Assert.True(AttachmentNode.TryParse("node_stack_bottom", "0,-1,0,0,-1,0", out var bottom));

        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var midId = draft.Attach(rootId, top, "structuralPart", bottom, childMassTonnes: 1.0);
        var lastId = draft.Attach(midId, top, "fuelLine", bottom, childMassTonnes: 0.01);
        draft.SetFuelLineTarget(lastId, rootId);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Lines");
        var reparsed = CraftDocument.Parse(ConfigParser.Parse(doc.ToConfigString()).File!);

        var asm = CraftAssembly.Build(reparsed, catalogue);
        var withTarget = asm.Parts.Where(p => p.FuelLineTargetInstanceId is not null).ToList();
        var line = Assert.Single(withTarget);
        Assert.Equal(reparsed.Parts[2].PartValue, line.PartInstanceId);
        Assert.Equal(reparsed.Parts[0].PartValue, line.FuelLineTargetInstanceId);

        var result = EditorAssemblyDraftCraftLoader.Load(reparsed, catalogue);
        var failure = result as EditorAssemblyDraftCraftLoader.LoadResult.Failure;
        Assert.True(failure is null, failure is null ? "" : string.Join("; ", failure.Problems));
        var loaded = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;
        Assert.Equal(loaded.Entries[0].EntryId, loaded.Entries[2].FuelLineTargetEntryId);
        Assert.Null(loaded.Entries[1].FuelLineTargetEntryId);
    }

    [Fact]
    public void A_strut_style_PARTDATA_target_is_not_read_as_a_fuel_line()
    {
        var catalogue = PartCatalogue.FromText(DraftCatalogue);
        var asm = CraftAssembly.Build(CraftDocument.Parse("""
            PART
            {
                part = structuralPart_1
                pos = 0,0,0
                rot = 0,0,0,1
                PARTDATA
                {
                    tgt = 2
                }
            }
            PART
            {
                part = structuralPart_2
                pos = 0,1,0
                rot = 0,0,0,1
            }
            """), catalogue);

        Assert.All(asm.Parts, p => Assert.Null(p.FuelLineTargetInstanceId));
    }

    [Fact]
    public void Writer_omits_a_target_that_is_not_in_the_written_craft()
    {
        var catalogue = PartCatalogue.FromText(DraftCatalogue);
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("fuelLine", massTonnes: 1.0);
        draft.SetFuelLineTarget(rootId, "no-such-entry");

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Lines");

        Assert.Null(doc.Parts[0].FuelLineTarget);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_every_stock_fuel_line_keeps_its_target_through_editor_load_write_and_build()
    {
        var installRoot = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(installRoot, "GameData"));

        var files = new List<string>();
        foreach (var facility in new[] { "VAB", "SPH" })
        {
            var dir = Path.Combine(installRoot, "Ships", facility);
            if (Directory.Exists(dir))
                files.AddRange(Directory.EnumerateFiles(dir, "*.craft").OrderBy(f => f, StringComparer.Ordinal));
        }
        Assert.NotEmpty(files);

        static List<string> Edges(CraftAssembly asm)
        {
            var byId = asm.Parts.ToDictionary(p => p.PartInstanceId, StringComparer.Ordinal);
            var edges = new List<string>();
            foreach (var p in asm.Parts)
            {
                if (p.FuelLineTargetInstanceId is not { } t)
                    continue;
                var source = p.ParentInstanceId is { } pid && byId.TryGetValue(pid, out var sp) ? sp.PartName : "?";
                edges.Add($"{source}->{byId[t].PartName}");
            }
            edges.Sort(StringComparer.Ordinal);
            return edges;
        }

        var filesWithLines = 0;
        var lines = 0;
        var linesBefore = 0;
        var linesAfter = 0;
        var excludedFiles = 0;
        var excludedLines = 0;
        var failures = new List<string>();
        foreach (var file in files)
        {
            var parsed = ConfigParser.ParseFile(file);
            Assert.True(parsed.Success, file);
            var doc = CraftDocument.Parse(parsed.File!);
            var tgtCount = doc.Parts.Count(p => p.FuelLineTarget is not null
                && CraftAssembly.IsFuelLine(catalogue.TryGet(p.GetPartName(), out var d) ? d : null, p.GetPartName()));
            if (tgtCount == 0)
                continue;
            filesWithLines++;
            lines += tgtCount;
            var label = Path.GetFileName(file);

            var before = Edges(CraftAssembly.Build(doc, catalogue));
            linesBefore += before.Count;
            if (before.Count != tgtCount)
                failures.Add($"{label}: Build resolved {before.Count} of {tgtCount} targets");

            var loadResult = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);
            if (loadResult is EditorAssemblyDraftCraftLoader.LoadResult.Failure)
            {
                // Plan 663: parts the install does not define are left out now (the editor used to refuse the file): the fuel lines are not whole, so the file is excluded as before.
                // Parts the install does not define (plan 081's exclusion): the editor cannot open the file at all.
                excludedFiles++;
                excludedLines += tgtCount;
                continue;
            }
            if (loadResult is not EditorAssemblyDraftCraftLoader.LoadResult.Success ok)
            {
                failures.Add($"{label}: editor load failed: "
                    + string.Join("; ", ((EditorAssemblyDraftCraftLoader.LoadResult.Failure)loadResult).Problems.Take(2)));
                continue;
            }

            var written = EditorAssemblyDraftCraftWriter.Write(ok.Draft, catalogue, "RoundTrip");
            var reparsed = CraftDocument.Parse(ConfigParser.Parse(written.ToConfigString()).File!);
            var after = Edges(CraftAssembly.Build(reparsed, catalogue));
            linesAfter += after.Count;
            if (!before.SequenceEqual(after))
                failures.Add($"{label}: before [{string.Join(", ", before)}] after [{string.Join(", ", after)}]");
        }

        foreach (var f in failures)
            _output.WriteLine(f);
        _output.WriteLine(
            $"{lines} fuel lines in {filesWithLines} of {files.Count} stock craft; "
            + $"{linesBefore} resolved by Build, {linesAfter} after editor load -> write -> parse -> Build; "
            + $"{excludedLines} lines in {excludedFiles} files excluded (editor cannot open them: parts defined nowhere in the install)");
        Assert.Empty(failures);
        // Plan 2339: 30 lines in 13 files until 2026-12-11, when the owner took the Mk2 Expansion mod's M2X craft out of the install's Ships/SPH (59 craft -> 50).
        Assert.Equal(29, lines);
        Assert.Equal(12, filesWithLines);
        Assert.Equal(lines, linesBefore);
        Assert.Equal(lines - excludedLines, linesAfter);
    }

    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);

    [Fact]
    public void Flight_save_round_trip_keeps_the_fuel_line_target()
    {
        var parts = new[]
        {
            new CraftAssemblyPart("core_1", "core", new Pose(Vec3.Zero, Quat.Identity), 1.0),
            new CraftAssemblyPart("tankA_2", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "core_1"),
            new CraftAssemblyPart("tankB_3", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "core_1"),
            new CraftAssemblyPart("line_4", "fuelLine", new Pose(Vec3.Zero, Quat.Identity), 0.01,
                ParentInstanceId: "tankA_2", FuelLineTargetInstanceId: "tankB_3"),
        };
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        world.AddVessel(
            new RailsVessel(2, new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 0, 2), 0, "Lines"),
            partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);

        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { Body }).Vessels[0];

        var line = loaded.AssemblyParts!.Single(p => p.PartInstanceId == "line_4");
        Assert.Equal("tankB_3", line.FuelLineTargetInstanceId);
        Assert.Equal("tankA_2", line.ParentInstanceId);
        Assert.All(loaded.AssemblyParts!.Where(p => p.PartInstanceId != "line_4"),
            p => Assert.Null(p.FuelLineTargetInstanceId));
    }

    // ---- Block B/C: cross-feed and drain order ---------------------------------------------

    private const string Catalogue = """
        PART
        {
            name = engineA
            category = Engine
            mass = 0.001
            MODULE
            {
                name = ModuleEngines
                maxThrust = 250
                atmosphereCurve
                {
                    key = 0 350
                    key = 1 280
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1.0
                }
            }
        }
        """;

    private static readonly HashSet<string> Decouplers = new(StringComparer.Ordinal) { "decA", "decB", "decC" };
    private static readonly ResourceDefinition Lf = ResourceDefinition.Create("LiquidFuel", 5.0);

    private static CraftAssemblyPart P(string id, string name, string? parent, string? lineTarget = null, int? stage = null) =>
        new(id, name, new Pose(Vec3.Zero, Quat.Identity), 1.0, stage, ParentInstanceId: parent,
            FuelLineTargetInstanceId: lineTarget);

    // Pod root with three decoupler-bounded sections A, B, C hanging off it:  decX -> tankX -> engX.
    private static List<CraftAssemblyPart> ThreeSections(string? lineAB, string? lineBC)
    {
        var parts = new List<CraftAssemblyPart> { P("pod", "pod", null) };
        foreach (var x in new[] { "A", "B", "C" })
        {
            parts.Add(P("dec" + x, "dec" + x, "pod"));
            parts.Add(P("tank" + x, "tank", "dec" + x));
            parts.Add(P("eng" + x, "engineA", "tank" + x));
        }

        if (lineAB is not null)
            parts.Add(P("lineAB", "fuelLine", "tankA", lineAB));
        if (lineBC is not null)
            parts.Add(P("lineBC", "fuelLine", "tankB", lineBC));
        return parts;
    }

    private static ResourceInventory ThreeTankInventory(int stageA = 0, int stageB = 0, int stageC = 0) => new(1000, new[]
    {
        ResourceTank.Create(Lf, 100, 100, stageA, ownerPartInstanceId: "tankA"),  // 0
        ResourceTank.Create(Lf, 100, 100, stageB, ownerPartInstanceId: "tankB"),  // 1
        ResourceTank.Create(Lf, 100, 100, stageC, ownerPartInstanceId: "tankC"),  // 2
    });

    private static IReadOnlyList<ActiveEngines.ThrusterGroup> Groups(
        IReadOnlyList<CraftAssemblyPart> parts, ResourceInventory inv, params string[] engines) =>
        ActiveEngines.BuildThrusterGroups(
            parts, new HashSet<string>(engines, StringComparer.Ordinal),
            PartCatalogue.FromText(Catalogue).ByName, Decouplers, inv);

    [Fact]
    public void A_chain_A_to_B_to_C_lets_B_burn_A_but_not_the_reverse_and_gives_C_every_tank()
    {
        var parts = ThreeSections(lineAB: "tankB", lineBC: "tankC");
        var groups = Groups(parts, ThreeTankInventory(), "engA", "engB", "engC");

        Assert.Equal(3, groups.Count);
        HashSet<int> Feed(string engine) => groups
            .Single(g => g.EnginePartIndices.Any(i => parts[i].PartInstanceId == engine)).FeedTankIndices;
        Assert.Equal(new[] { 0 }, Feed("engA").OrderBy(i => i));
        Assert.Equal(new[] { 0, 1 }, Feed("engB").OrderBy(i => i));
        Assert.Equal(new[] { 0, 1, 2 }, Feed("engC").OrderBy(i => i));
    }

    [Fact]
    public void A_cycle_of_lines_terminates_and_merges_the_two_sections_into_one_group()
    {
        var parts = ThreeSections(lineAB: "tankB", lineBC: null);
        parts.Add(P("lineBA", "fuelLine", "tankB", "tankA"));

        var groups = Groups(parts, ThreeTankInventory(), "engA", "engB");

        var g = Assert.Single(groups);
        Assert.Equal(2, g.EnginePartIndices.Count);
        Assert.Equal(new[] { 0, 1 }, g.FeedTankIndices.OrderBy(i => i));
    }

    [Fact]
    public void A_line_to_a_part_that_is_gone_or_within_one_section_changes_nothing()
    {
        var parts = ThreeSections(lineAB: "tankGone", lineBC: null);
        parts.Add(P("lineSame", "fuelLine", "tankC", "engC"));

        var withLines = Groups(parts, ThreeTankInventory(), "engA", "engB", "engC");
        var without = Groups(ThreeSections(null, null), ThreeTankInventory(), "engA", "engB", "engC");

        Assert.Equal(without.Count, withLines.Count);
        for (var i = 0; i < without.Count; i++)
            Assert.Equal(without[i].FeedTankIndices.OrderBy(x => x), withLines[i].FeedTankIndices.OrderBy(x => x));
    }

    [Fact]
    public void Thrust_shares_across_groups_still_sum_to_the_total_thrust()
    {
        var parts = ThreeSections(lineAB: "tankB", lineBC: "tankC");
        var catalogue = PartCatalogue.FromText(Catalogue).ByName;
        var ids = new HashSet<string>(StringComparer.Ordinal) { "engA", "engB", "engC" };

        var groups = ActiveEngines.BuildThrusterGroups(parts, ids, catalogue, Decouplers, ThreeTankInventory());
        var total = ActiveEngines.BuildThruster(parts, ids, catalogue)!;

        Assert.Equal(3, groups.Count);
        Assert.True(System.Math.Abs(groups.Sum(g => g.Thruster.ThrustForceNewtons) - total.ThrustForceNewtons) < 1e-6);
        Assert.True(System.Math.Abs(
            groups.Sum(g => g.Thruster.PropellantMassFlowKgPerSec) - total.PropellantMassFlowKgPerSec) < 1e-9);
    }

    [Fact]
    public void Drain_takes_the_higher_stage_tank_first_and_equal_stages_share_ignoring_tanks_outside_the_set()
    {
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 100, 100, stage: 3),  // 0: core
            ResourceTank.Create(Lf, 100, 100, stage: 6),  // 1: outer pair
        });

        var (after, drained) = inv.Drain("LiquidFuel", 40, new HashSet<int> { 0, 1 });

        Assert.True(System.Math.Abs(drained - 40) < 1e-9);
        Assert.True(System.Math.Abs(after.Tanks[1].Amount - 60) < 1e-9);
        Assert.True(System.Math.Abs(after.Tanks[0].Amount - 100) < 1e-9);

        // Past the outer tank's contents the rest comes from the inner one.
        var (after2, drained2) = inv.Drain("LiquidFuel", 130, new HashSet<int> { 0, 1 });
        Assert.True(System.Math.Abs(drained2 - 130) < 1e-9);
        Assert.True(System.Math.Abs(after2.Tanks[1].Amount) < 1e-9);
        Assert.True(System.Math.Abs(after2.Tanks[0].Amount - 70) < 1e-9);

        // Plan 086: equal-stage tanks drain together, not in list order; a tank outside the set is ignored.
        var shared = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 100, 100, stage: 2),  // 0
            ResourceTank.Create(Lf, 100, 100, stage: 2),  // 1
            ResourceTank.Create(Lf, 100, 100, stage: 9),  // 2, not allowed
        });

        var (sharedAfter, _) = shared.Drain("LiquidFuel", 50, new HashSet<int> { 0, 1 });

        Assert.True(System.Math.Abs(sharedAfter.Tanks[0].Amount - 75) < 1e-9);
        Assert.True(System.Math.Abs(sharedAfter.Tanks[1].Amount - 75) < 1e-9);
        Assert.True(System.Math.Abs(sharedAfter.Tanks[2].Amount - 100) < 1e-9);
    }

    [Fact]
    public void A_cross_fed_burn_drains_the_dropped_first_tank_and_conserves_mass()
    {
        // tankA is dropped at stage 6, tankB (the engine's own) at stage 3. engB burns, reaching both.
        var parts = ThreeSections(lineAB: "tankB", lineBC: null);
        var inv = ThreeTankInventory(stageA: 6, stageB: 3, stageC: 3);
        var groups = Groups(parts, inv, "engB");
        var group = Assert.Single(groups);
        var total = ActiveEngines.BuildThruster(parts, new HashSet<string>(StringComparer.Ordinal) { "engB" },
            PartCatalogue.FromText(Catalogue).ByName)!;

        var state = new PhysicsState(1, new Vec3(1e7, 0, 0), Vec3.Zero, 0, inv.TotalMassKg);
        const double dt = 1.0;
        var (_, after, _) = PoweredPhysics.Step(
            state, inv, mu: 0, deltaTime: dt, thruster: total, firing: true,
            thrustDirectionOverride: Vec3.UnitX, thrusterGroups: groups);

        var burnedKg = group.Thruster.PropellantMassFlowKgPerSec * dt;
        Assert.True(burnedKg > 0);
        Assert.True(System.Math.Abs(inv.TotalMassKg - after.TotalMassKg - burnedKg) < 1e-6);
        // All of it came from the stage-6 tank; the engine's own tank and the third section's are untouched.
        Assert.True(System.Math.Abs((100 - after.Tanks[0].Amount) * Lf.DensityKgPerUnit - burnedKg) < 1e-6);
        Assert.True(System.Math.Abs(after.Tanks[1].Amount - 100) < 1e-9);
        Assert.True(System.Math.Abs(after.Tanks[2].Amount - 100) < 1e-9);
    }
}
