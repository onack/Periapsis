// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 365: asparagus fuel flow. The tank that is separated soonest drains first (outer pair, then inner pair, then the core), the editor stages the engines that
/// share fuel through fuel lines together with one stage per decoupler pair (outermost first), and the per-stage delta-v splits at each decoupler drop, in the editor
/// and in flight, equal to the rocket equation per segment.
/// </summary>
public class FuelFlowAsparagus365Tests
{
    private readonly ITestOutputHelper _out;
    public FuelFlowAsparagus365Tests(ITestOutputHelper o) => _out = o;

    private const double G0 = 9.80665;
    private const double Isp = 345;

    // Tanks hold LF and Ox in the engine's own 0.9 : 1.1 ratio so a tank runs dry of both at once.
    private const string Parts = """
        PART { name = synthPod
          mass = 0.8
          node_stack_bottom = 0,-1,0,0,-1,0 }
        PART { name = synthTank
          mass = 0.5
          node_stack_top = 0,1,0,0,1,0
          node_stack_bottom = 0,-1,0,0,-1,0
          RESOURCE { name = LiquidFuel
            amount = 90
            maxAmount = 90 }
          RESOURCE { name = Oxidizer
            amount = 110
            maxAmount = 110 } }
        PART { name = synthDecoupler
          mass = 0.05
          fuelCrossFeed = False
          node_stack_top = 0,1,0,0,1,0
          node_stack_bottom = 0,-1,0,0,-1,0
          MODULE { name = ModuleAnchoredDecoupler
            ejectionForce = 10 } }
        PART { name = fuelLine
          mass = 0.05
          node_stack_top = 0,1,0,0,1,0
          MODULE { name = CModuleLinkedMesh
            lineObjName = obj_line }
          MODULE { name = CModuleFuelLine } }
        PART { name = synthEngine
          mass = 0.5
          node_stack_top = 0,1,0,0,1,0
          MODULE { name = ModuleEngines
            maxThrust = 60
            atmosphereCurve { key = 0 345
              key = 1 300 }
            PROPELLANT { name = LiquidFuel
              ratio = 0.9 }
            PROPELLANT { name = Oxidizer
              ratio = 1.1 } } }
        """;

    private static readonly Dictionary<string, double> Densities = new() { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0 };

    private sealed class Asparagus
    {
        public EditorAssemblyDraft Draft = new();
        public PartCatalogue Catalogue = PartCatalogue.FromText(Parts);
        public EditorStaging Staging = null!;
        public string Pod = "", CoreTank = "", CoreEngine = "";
        public string[] OuterDecouplers = Array.Empty<string>(), InnerDecouplers = Array.Empty<string>();
        public string[] OuterTanks = Array.Empty<string>(), InnerTanks = Array.Empty<string>();
        public string[] OuterEngines = Array.Empty<string>(), InnerEngines = Array.Empty<string>();
        public string[] Lines = Array.Empty<string>();
    }

    /// <summary>
    /// Pod, core tank with its engine, an inner pair and an outer pair of boosters (decoupler, tank, engine) on the core's sides, and fuel lines from each outer
    /// tank into the inner tank on its side and from each inner tank into the core. <paramref name="innerFirst"/> and <paramref name="linesFirst"/> vary the order in
    /// which the player places things.
    /// </summary>
    private static Asparagus Build(bool innerFirst, bool linesFirst, bool syncEachPart)
    {
        var a = new Asparagus();
        var d = a.Draft;
        a.Staging = new EditorStaging(a.Catalogue);
        Assert.True(AttachmentNode.TryParse("node_stack_top", "0,1,0,0,1,0", out var top));
        Assert.True(AttachmentNode.TryParse("node_stack_bottom", "0,-1,0,0,-1,0", out var bottom));
        var sides = new Queue<AttachmentNode>();
        foreach (var key in new[] { "node_stack_sideA", "node_stack_sideB", "node_stack_sideC", "node_stack_sideD" })
        {
            Assert.True(AttachmentNode.TryParse(key, "1,0,0,1,0,0", out var n));
            sides.Enqueue(n);
        }
        Assert.True(AttachmentNode.TryParse("node_stack_line", "1,0,0,1,0,0", out var lineNode));
        a.Staging.Sync(d);
        void Sync()
        {
            if (syncEachPart)
                a.Staging.Sync(d);
        }

        a.Pod = d.PlaceRoot("synthPod", 0.8);
        a.CoreTank = d.Attach(a.Pod, bottom, "synthTank", top, childMassTonnes: 0.5);
        a.CoreEngine = d.Attach(a.CoreTank, bottom, "synthEngine", top, childMassTonnes: 0.5);
        Sync();

        (string[] Decouplers, string[] Tanks, string[] Engines) Ring()
        {
            var decs = new[] { d.Attach(a.CoreTank, sides.Dequeue(), "synthDecoupler", top, childMassTonnes: 0.05), d.Attach(a.CoreTank, sides.Dequeue(), "synthDecoupler", top, childMassTonnes: 0.05) };
            d.FormGroup(decs);
            var tanks = decs.Select(x => d.Attach(x, bottom, "synthTank", top, childMassTonnes: 0.5)).ToArray();
            d.FormGroup(tanks);
            var engines = tanks.Select(x => d.Attach(x, bottom, "synthEngine", top, childMassTonnes: 0.5)).ToArray();
            d.FormGroup(engines);
            Sync();
            return (decs, tanks, engines);
        }

        if (innerFirst)
        {
            (a.InnerDecouplers, a.InnerTanks, a.InnerEngines) = Ring();
            (a.OuterDecouplers, a.OuterTanks, a.OuterEngines) = Ring();
        }
        else
        {
            (a.OuterDecouplers, a.OuterTanks, a.OuterEngines) = Ring();
            (a.InnerDecouplers, a.InnerTanks, a.InnerEngines) = Ring();
        }

        var lines = new List<string>();
        void Line(string from, string to)
        {
            var line = d.Attach(from, lineNode, "fuelLine", top, childMassTonnes: 0.05);
            d.SetFuelLineTarget(line, to);
            lines.Add(line);
            Sync();
        }
        _ = linesFirst;
        for (var i = 0; i < 2; i++)
            Line(a.OuterTanks[i], a.InnerTanks[i]);
        for (var i = 0; i < 2; i++)
            Line(a.InnerTanks[i], a.CoreTank);
        a.Lines = lines.ToArray();
        a.Staging.Sync(d);
        return a;
    }

    private static int StageOf(EditorAssemblyDraft d, string id)
    {
        Assert.True(d.TryGetEntry(id, out var e));
        Assert.NotNull(e.Stage);
        return e.Stage!.Value;
    }

    // ---- editor staging ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    public void Engines_fed_through_lines_light_in_one_stage_and_each_decoupler_pair_has_its_own_outermost_first(bool innerFirst, bool linesFirst, bool syncEach)
    {
        var a = Build(innerFirst, linesFirst, syncEach);
        var d = a.Draft;
        var engineStages = new[] { a.CoreEngine }.Concat(a.InnerEngines).Concat(a.OuterEngines).Select(id => StageOf(d, id)).Distinct().ToList();
        Assert.Single(engineStages);
        var first = engineStages[0];
        Assert.Equal(d.StageCount - 1, first);

        var outer = a.OuterDecouplers.Select(id => StageOf(d, id)).Distinct().ToList();
        var inner = a.InnerDecouplers.Select(id => StageOf(d, id)).Distinct().ToList();
        Assert.Single(outer);
        Assert.Single(inner);
        _out.WriteLine($"engines stage {first}, outer decouplers {outer[0]}, inner decouplers {inner[0]}, stage count {d.StageCount}");
        Assert.True(outer[0] > inner[0], "the outer pair separates first");
        Assert.True(first > outer[0], "the engines light before any separation");
        Assert.NotEqual(outer[0], inner[0]);
        Assert.Equal(3, d.StageCount);
    }

    [Fact]
    public void A_craft_without_fuel_lines_is_staged_as_before()
    {
        var a = new Asparagus();
        var d = a.Draft;
        a.Staging = new EditorStaging(a.Catalogue);
        Assert.True(AttachmentNode.TryParse("node_stack_top", "0,1,0,0,1,0", out var top));
        Assert.True(AttachmentNode.TryParse("node_stack_bottom", "0,-1,0,0,-1,0", out var bottom));
        Assert.True(AttachmentNode.TryParse("node_stack_side", "1,0,0,1,0,0", out var side));
        a.Staging.Sync(d);
        var pod = d.PlaceRoot("synthPod", 0.8);
        var tank = d.Attach(pod, bottom, "synthTank", top, childMassTonnes: 0.5);
        var engine = d.Attach(tank, bottom, "synthEngine", top, childMassTonnes: 0.5);
        var dec = d.Attach(tank, side, "synthDecoupler", top, childMassTonnes: 0.05);
        var boosterTank = d.Attach(dec, bottom, "synthTank", top, childMassTonnes: 0.5);
        var boosterEngine = d.Attach(boosterTank, bottom, "synthEngine", top, childMassTonnes: 0.5);
        a.Staging.Sync(d);
        // No fuel line (plan 411): engines light together in the first stage and the booster's decoupler follows it.
        Assert.Equal(StageOf(d, engine), StageOf(d, boosterEngine));
        Assert.True(StageOf(d, dec) < StageOf(d, boosterEngine));
    }

    // ---- flow priority -----------------------------------------------------------------------------------------------------

    private static (CraftDocument Craft, CraftAssembly Assembly, HashSet<string> Decouplers) Written(Asparagus a)
    {
        var text = ConfigWriter.WriteToString(EditorAssemblyDraftCraftWriter.Write(a.Draft, a.Catalogue, "Asparagus").ToConfigFile());
        var craft = CraftDocument.Parse(text);
        var asm = CraftAssembly.Build(craft, a.Catalogue, Densities);
        var decouplers = new HashSet<string>(StringComparer.Ordinal) { "synthDecoupler" };
        return (craft, asm, decouplers);
    }

    private static double Level(ResourceInventory inv, IEnumerable<string> owners, string resource)
    {
        var set = owners.ToHashSet(StringComparer.Ordinal);
        double sum = 0;
        foreach (var t in inv.Tanks)
            if (t.OwnerPartInstanceId is { } o && set.Contains(o) && t.Definition.Name == resource)
                sum += t.Amount;
        return sum;
    }

    [Fact]
    public void Flight_burn_empties_the_outer_pair_while_the_core_is_full_then_the_inner_pair_then_the_core()
    {
        var a = Build(innerFirst: false, linesFirst: false, syncEachPart: true);
        var (craft, asm, decouplers) = Written(a);
        var top = asm.Parts.Max(p => p.Stage ?? -1);
        var inv = CraftResourceBuilder.BuildInventory(craft, a.Catalogue, Densities, currentStage: top).Inventory;
        var parts = asm.Parts.ToList();

        // The ids the writer gave the draft's parts: the part values, in entry order.
        string Id(string entry) => asm.Parts[a.Draft.Entries.ToList().FindIndex(e => e.EntryId == entry)].PartInstanceId;
        var outerTanks = a.OuterTanks.Select(Id).ToList();
        var innerTanks = a.InnerTanks.Select(Id).ToList();
        var coreTank = Id(a.CoreTank);
        var outerDecouplers = a.OuterDecouplers.Select(Id).ToList();
        var innerDecouplers = a.InnerDecouplers.Select(Id).ToList();
        var engines = parts.Where(p => p.PartName == "synthEngine").Select(p => p.PartInstanceId).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(5, engines.Count);

        const double dt = 0.1;
        double t = 0, tOuterEmpty = -1, tInnerEmpty = -1, tCoreEmpty = -1;
        var outerDropped = false;
        var innerDropped = false;
        double outerAtOuterEmpty = 0;
        for (var step = 0; step < 20000 && tCoreEmpty < 0; step++)
        {
            var groups = ActiveEngines.BuildThrusterGroups(parts, engines, a.Catalogue.ByName, decouplers, inv, Densities);
            foreach (var g in ActiveEngines.LiveGroups(groups, inv))
                inv = inv.DrainMix(g.Thruster.PropellantMix, g.Thruster.PropellantMassFlowKgPerSec * dt, g.FeedTankIndices);
            t += dt;

            var outerLf = Level(inv, outerTanks, "LiquidFuel");
            var innerLf = Level(inv, innerTanks, "LiquidFuel");
            var coreLf = Level(inv, new[] { coreTank }, "LiquidFuel");
            if (!outerDropped)
            {
                // Everything that is not an outer tank stays full until the outer pair is dry.
                if (outerLf > 1e-6)
                {
                    Assert.True(System.Math.Abs(innerLf - 180) < 1e-6, $"inner tanks drew fuel at t={t:F1} while the outer pair still held {outerLf:F2}");
                    Assert.True(System.Math.Abs(coreLf - 90) < 1e-6, $"the core drew fuel at t={t:F1} while the outer pair still held {outerLf:F2}");
                }
                else
                {
                    tOuterEmpty = t;
                    outerAtOuterEmpty = outerLf;
                    parts = DropOf(parts, outerDecouplers);
                    inv = Without(inv, parts);
                    outerDropped = true;
                }
            }
            else if (!innerDropped)
            {
                if (innerLf > 1e-6)
                    Assert.True(System.Math.Abs(coreLf - 90) < 1e-6, $"the core drew fuel at t={t:F1} while the inner pair still held {innerLf:F2}");
                else
                {
                    tInnerEmpty = t;
                    parts = DropOf(parts, innerDecouplers);
                    inv = Without(inv, parts);
                    innerDropped = true;
                }
            }
            else if (coreLf <= 1e-6)
            {
                tCoreEmpty = t;
            }
        }

        _out.WriteLine($"outer empty at {tOuterEmpty:F1} s, inner at {tInnerEmpty:F1} s, core at {tCoreEmpty:F1} s");
        Assert.True(tOuterEmpty > 0 && tInnerEmpty > tOuterEmpty && tCoreEmpty > tInnerEmpty);
        Assert.True(System.Math.Abs(outerAtOuterEmpty) < 1e-6);

        // By hand: five engines at 60 kN / (345 s x g0) = 17.73 kg/s each draw the outer pair's 2 x 1000 kg: 2000 / (5 x 17.73) = 22.6 s. The inner pair's 2000 kg
        // go to three engines (51.2 kg/s... 53.2 kg/s): 37.6 s. The core's 1000 kg to one engine: 56.4 s.
        var mdot = 60000.0 / (Isp * G0);
        Assert.True(System.Math.Abs(tOuterEmpty - 2000 / (5 * mdot)) < 0.3, $"outer {tOuterEmpty:F2} against {2000 / (5 * mdot):F2}");
        Assert.True(System.Math.Abs(tInnerEmpty - tOuterEmpty - 2000 / (3 * mdot)) < 0.3);
        Assert.True(System.Math.Abs(tCoreEmpty - tInnerEmpty - 1000 / mdot) < 0.3);
    }

    private static List<CraftAssemblyPart> DropOf(List<CraftAssemblyPart> parts, IEnumerable<string> decouplers)
    {
        var drop = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in decouplers)
        {
            drop.Add(id);
            drop.UnionWith(StageWalk.CollectDescendants(id, parts));
        }
        return parts.Where(p => !drop.Contains(p.PartInstanceId)).ToList();
    }

    private static ResourceInventory Without(ResourceInventory inv, List<CraftAssemblyPart> parts)
    {
        var alive = parts.Select(p => p.PartInstanceId).ToHashSet(StringComparer.Ordinal);
        return new ResourceInventory(inv.DryMassKg, inv.Tanks.Where(t => t.OwnerPartInstanceId is { } o && alive.Contains(o)).ToList(), inv.CurrentStage);
    }

    // ---- per-stage delta-v -------------------------------------------------------------------------------------------------

    [Fact]
    public void Stage_dv_splits_at_each_decoupler_drop_in_the_editor_and_in_flight_and_equals_the_rocket_equation_per_segment()
    {
        var a = Build(innerFirst: false, linesFirst: false, syncEachPart: true);
        var (craft, asm, decouplers) = Written(a);
        var d = a.Draft;

        // Masses by hand (kg): pod 800; every tank 500 dry + 1000 propellant (90 LF + 110 Ox at 5 kg); engine 500; decoupler 50; line 50.
        const double tankWet = 1500;
        var m0 = 800 + 5 * tankWet + 5 * 500 + 4 * 50 + 4 * 50;
        var boosterDry = 500 + 500 + 50 + 50; // tank, engine, decoupler, line (lines hang on the tanks)
        double Ve() => Isp * G0;
        var dv1 = Ve() * System.Math.Log(m0 / (m0 - 2000));
        var m1 = m0 - 2000 - 2 * boosterDry;
        var dv2 = Ve() * System.Math.Log(m1 / (m1 - 2000));
        var m2 = m1 - 2000 - 2 * boosterDry;
        var dv3 = Ve() * System.Math.Log(m2 / (m2 - 1000));
        _out.WriteLine($"by hand: stage 1 {dv1:F2}  stage 2 {dv2:F2}  stage 3 {dv3:F2}  total {dv1 + dv2 + dv3:F2}  (m0 {m0:F0}, m1 {m1:F0}, m2 {m2:F0})");

        var editorRows = EditorStageAnalysis.Analyse(d, a.Catalogue.ByName, Densities, 3.5316e12, 600000, decouplers, null)
            .OrderByDescending(r => r.Stage).ToList();
        _out.WriteLine("editor rows: " + string.Join(" | ", editorRows.Select(r => $"s{r.Stage} {r.DeltaVMetresPerSecond:F2}")));
        Assert.Equal(3, editorRows.Count);
        Assert.True(System.Math.Abs(editorRows[0].DeltaVMetresPerSecond - dv1) < 0.5, $"editor stage 1 {editorRows[0].DeltaVMetresPerSecond:F2} against {dv1:F2}");
        Assert.True(System.Math.Abs(editorRows[1].DeltaVMetresPerSecond - dv2) < 0.5, $"editor stage 2 {editorRows[1].DeltaVMetresPerSecond:F2} against {dv2:F2}");
        Assert.True(System.Math.Abs(editorRows[2].DeltaVMetresPerSecond - dv3) < 0.5, $"editor stage 3 {editorRows[2].DeltaVMetresPerSecond:F2} against {dv3:F2}");

        var top = asm.Parts.Max(p => p.Stage ?? -1);
        var inv = CraftResourceBuilder.BuildInventory(craft, a.Catalogue, Densities, currentStage: top).Inventory;
        var flight = FlightStageAnalysis.Analyse(asm.Parts, inv, new HashSet<string>(StringComparer.Ordinal), top, a.Catalogue.ByName, decouplers, Densities);
        _out.WriteLine("flight rows: " + string.Join(" | ", flight.Rows.Select(r => $"s{r.Stage} {r.DeltaVMetresPerSecond:F2} ({r.BurnTimeSeconds:F1} s)")));
        Assert.Equal(3, flight.Rows.Count);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(editorRows[i].Stage, flight.Rows[i].Stage);
            Assert.True(System.Math.Abs(flight.Rows[i].DeltaVMetresPerSecond - editorRows[i].DeltaVMetresPerSecond) < 1e-3,
                $"stage row {i}: flight {flight.Rows[i].DeltaVMetresPerSecond:F3} editor {editorRows[i].DeltaVMetresPerSecond:F3}");
        }
        Assert.True(System.Math.Abs(flight.CraftTotalDeltaVMetresPerSecond - (dv1 + dv2 + dv3)) < 1.0);
        // The first stage reads only the dV until the outer boosters are empty, not the combined total.
        Assert.True(editorRows[0].DeltaVMetresPerSecond < 0.5 * (dv1 + dv2 + dv3));
    }

    // ---- a stock craft with fuel lines -------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Kerbal_X_rows_split_at_each_decoupler_drop_and_editor_and_flight_agree()
    {
        var installRoot = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(installRoot, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var decouplers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in catalogue.Parts)
            if (Periapsis.Sim.Presentation.PartStagingEligibility.IsDecouplerOrClamp(def))
                decouplers.Add(def.JoinKey);

        var doc = CraftDocument.Parse(ConfigParser.ParseFile(Path.Combine(installRoot, "Ships", "VAB", "Kerbal X.craft")).File!);
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, catalogue));
        Assert.Equal(6, load.Draft.Entries.Count(e => e.FuelLineTargetEntryId is not null));

        var editorRows = EditorStageAnalysis.Analyse(load.Draft, catalogue.ByName, densities, 3.5316e12, 600000, decouplers, null)
            .OrderByDescending(r => r.Stage).ToList();
        _out.WriteLine("editor rows: " + string.Join(" | ", editorRows.Select(r => $"s{r.Stage} {r.DeltaVMetresPerSecond:F1}")));

        var asm = CraftAssembly.Build(doc, catalogue, densities);
        var top = asm.Parts.Max(p => p.Stage ?? -1);
        var inv = CraftResourceBuilder.BuildInventory(doc, catalogue, densities, currentStage: top).Inventory;
        var flight = FlightStageAnalysis.Analyse(asm.Parts, inv, new HashSet<string>(StringComparer.Ordinal), top, catalogue.ByName, decouplers, densities);
        _out.WriteLine("flight rows: " + string.Join(" | ", flight.Rows.Select(r => $"s{r.Stage} {r.DeltaVMetresPerSecond:F1}")));

        foreach (var row in flight.Rows)
        {
            var e = editorRows.Single(r => r.Stage == row.Stage);
            Assert.True(System.Math.Abs(row.DeltaVMetresPerSecond - e.DeltaVMetresPerSecond) < 0.5, $"stage {row.Stage}: flight {row.DeltaVMetresPerSecond:F2} editor {e.DeltaVMetresPerSecond:F2}");
        }
        Assert.True(System.Math.Abs(flight.CraftTotalDeltaVMetresPerSecond - EditorStageAnalysis.TotalDeltaV(editorRows)) < 1.0);

        // Per row, the rocket equation over the row's own mass change: dV = ve ln(m0 / (m0 - mdot t)).
        foreach (var row in flight.Rows.Where(r => r.DeltaVMetresPerSecond > 0))
        {
            var m1 = row.MassAtIgnitionKg - row.MassFlowKgPerSec * row.BurnTimeSeconds;
            var byHand = row.ExhaustVelocityMetresPerSecond * System.Math.Log(row.MassAtIgnitionKg / m1);
            Assert.True(System.Math.Abs(byHand - row.DeltaVMetresPerSecond) < 0.5, $"stage {row.Stage}: row {row.DeltaVMetresPerSecond:F2} hand {byHand:F2}");
        }
    }
}
