// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;
using Vec3d = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 194: a part inside a closed cargo or service bay is shielded like a part inside a closed fairing (plan 131); opening the
/// bay exposes it. Synthetic bays first (a closed box 2 x 4 x 2 m, +Y along the bay), then the install's own bays (corpus-guarded).
/// </summary>
public class CargoBayShielding194Tests
{
    private readonly ITestOutputHelper _out;
    public CargoBayShielding194Tests(ITestOutputHelper o) => _out = o;

    private const double Rho = 0.6;
    private const double Mach = 0.3;
    private const double Speed = 100;

    private static DragCube Box(string label, double x, double y, double z) => new(
        label,
        new[]
        {
            new DragCubeFace(y * z, 0.6, 1), new DragCubeFace(y * z, 0.6, 1),
            new DragCubeFace(x * z, 0.6, 1), new DragCubeFace(x * z, 0.6, 1),
            new DragCubeFace(x * y, 0.6, 1), new DragCubeFace(x * y, 0.6, 1),
        },
        new Vec3d(0, 0, 0), new Vec3d(x, y, z));

    /// <summary>
    /// A bay whose closed end is <paramref name="closedPosition"/>: the closed cube is 2 x 4 x 2 m and the open one 20 m on every
    /// side, so a rule that read the wrong end would swallow the outsider.
    /// </summary>
    private static (PartDefinition Def, PartDragCubes Cubes) Bay(string name, int closedPosition, double lookupRadius = 5)
    {
        var module = new ConfigNode("MODULE", new ConfigElement[]
        {
            new ConfigPair("name", "ModuleCargoBay"),
            new ConfigPair("DeployModuleIndex", "0"),
            new ConfigPair("closedPosition", closedPosition.ToString()),
            new ConfigPair("lookupRadius", lookupRadius.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new ConfigPair("nodeOuterForeID", "top"),
            new ConfigPair("nodeOuterAftID", "bottom"),
        });
        var def = new PartDefinition(name, 1.0, name, "Parts", null,
            new ConfigNode("PART", new ConfigElement[]
            {
                new ConfigPair("name", name), module,
                new ConfigNode("MODULE", new ConfigElement[] { new ConfigPair("name", "ModuleAnimateGeneric") }),
            }));
        var closed = closedPosition == 1 ? "A" : "B";
        var open = closedPosition == 1 ? "B" : "A";
        var cubes = new PartDragCubes("Test/" + name, new[]
        {
            Box("Default", 2, 4, 2), Box(closed, 2, 4, 2), Box(open, 20, 20, 20),
        });
        return (def, cubes);
    }

    private static PartDefinition Plain(string name) =>
        new(name, 1.0, name, "Parts", null, new ConfigNode("PART", new ConfigElement[] { new ConfigPair("name", name) }));

    private static CraftAssemblyPart Part(string id, string name, Vec3 position, params CraftAttachLink[] links) =>
        new(id, name, new Pose(position, Quat.Identity), 100, AttachLinks: links.Length == 0 ? null : links);

    private sealed class Fixture
    {
        public List<CraftAssemblyPart> Parts = new();
        public Dictionary<string, PartDefinition> Defs = new(System.StringComparer.Ordinal);
        public Dictionary<string, PartDragCubes> Cubes = new(System.StringComparer.Ordinal);

        public VesselDragOcclusion Occlusion() =>
            DragOcclusion.Compute(Parts, Defs, Cubes, VesselAeroSampler.DefaultDragCubeLabel);
    }

    /// <summary>A bay at the origin with a 0.5 m payload inside it, one outside it, and one stacked on its outer top node.</summary>
    private static Fixture Stack(int closedPosition, double lookupRadius = 5)
    {
        var (bayDef, bayCubes) = Bay("bay", closedPosition, lookupRadius);
        var f = new Fixture();
        f.Defs["bay"] = bayDef;
        f.Cubes["bay"] = bayCubes;
        foreach (var n in new[] { "pay", "out", "stacked" })
        {
            f.Defs[n] = Plain(n);
            f.Cubes[n] = new PartDragCubes("Test/" + n, new[] { Box("Default", 0.5, 0.5, 0.5) });
        }
        f.Parts.Add(Part("bay_1", "bay", Vec3.Zero, new CraftAttachLink("top", "stacked_4", false)));
        f.Parts.Add(Part("pay_2", "pay", new Vec3(0, 0.5, 0)));
        f.Parts.Add(Part("out_3", "out", new Vec3(3, 0, 0)));
        // Inside the bay's box, but on its outer node: a part on the end of the bay, never inside.
        f.Parts.Add(Part("stacked_4", "stacked", new Vec3(0, 0.2, 0)));
        return f;
    }

    private static DeployState At(double fraction) =>
        fraction <= 0 ? new DeployState(DeployPhase.Retracted, 0.0)
        : fraction >= 1 ? new DeployState(DeployPhase.Extended, 1.0)
        : new DeployState(DeployPhase.Extending, fraction);

    private static IReadOnlyDictionary<string, DeployState> States(double bayFraction) =>
        new Dictionary<string, DeployState> { ["bay_1"] = At(bayFraction) };

    private static VesselAeroResult Aero(Fixture f, VesselDragOcclusion occlusion, IReadOnlyList<CraftAssemblyPart>? only = null)
    {
        var body = DemoFreePlaySession.ToBodyFrameAboutCom(only ?? f.Parts, Vec3.Zero);
        return VesselAeroSampler.Sample(Quat.Identity, Vec3.UnitZ * Speed, Mach, Rho, body, f.Cubes,
            DragCubeSamplerTests.Fixture(withBodyLift: true), dragOcclusion: occlusion);
    }

    // -- spec from data --------------------------------------------------------------------------------

    [Fact]
    public void The_spec_is_read_from_the_module_block_and_a_part_without_one_has_none()
    {
        var (def, _) = Bay("bay", 1, 3.5);
        var spec = CargoBayAero.ReadSpec(def)!;
        Assert.Equal(1.0, spec.ClosedPosition, 12);
        Assert.Equal(3.5, spec.LookupRadius, 12);
        Assert.Equal(0, spec.DeployModuleIndex);
        Assert.Equal(new[] { "top", "bottom" }, spec.OuterNodeKeys);
        Assert.Null(CargoBayAero.ReadSpec(Plain("pay")));
    }

    [Fact]
    public void A_bay_is_closed_within_a_hundredth_of_its_closed_position_and_open_anywhere_else()
    {
        Assert.True(CargoBayAero.IsClosed(1.0, 1));
        Assert.True(CargoBayAero.IsClosed(0.995, 1));
        Assert.False(CargoBayAero.IsClosed(0.98, 1));
        Assert.False(CargoBayAero.IsClosed(0.5, 1));
        Assert.True(CargoBayAero.IsClosed(0.0, 0));
        Assert.True(CargoBayAero.IsClosed(0.005, 0));
        Assert.False(CargoBayAero.IsClosed(1.0, 0));
    }

    // -- enclosure -------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_part_inside_the_closed_box_is_enclosed_and_the_outsider_the_bay_and_the_outer_node_part_are_not(int closedPosition)
    {
        var bay = Assert.Single(Stack(closedPosition).Occlusion().Bays!);
        Assert.Equal("bay_1", bay.BayInstanceId);
        Assert.Equal((double)closedPosition, bay.ClosedPosition, 12);
        Assert.Equal(new[] { "pay_2" }, bay.EnclosedPartIds);
    }

    [Fact]
    public void A_box_that_pokes_out_of_the_closed_box_is_not_enclosed()
    {
        // The payload's box spans y 0.65..1.15 against the bay's half-height of 2 (+0.1): inside. Moved to y = 2, it reaches 2.25.
        var f = Stack(1);
        f.Parts[1] = Part("pay_2", "pay", new Vec3(0, 2.0, 0));
        Assert.Empty(f.Occlusion().Bays![0].EnclosedPartIds);
    }

    // Plan 194 live check: a part with no drag cube is never inside (no existing test relied on the old cube-less-is-a-point rule).
    [Fact]
    public void A_part_with_no_drag_cube_at_the_bay_centre_is_not_inside()
    {
        var f = Stack(1);
        f.Defs["nocube"] = Plain("nocube");
        f.Parts.Add(Part("nocube_5", "nocube", Vec3.Zero));
        Assert.DoesNotContain("nocube_5", f.Occlusion().Bays![0].EnclosedPartIds);
    }

    [Fact]
    public void A_part_flush_on_the_bays_side_skin_is_not_inside()
    {
        // Bay half-width is 1 m. Box x 0.26..1.03: outer face 0.03 m outside the side, inner face 0.74 m in (0.2 m inside is not
        // needed; the outer corners alone break the 0.1 m side inset).
        var f = Stack(1);
        f.Cubes["pay"] = new PartDragCubes("Test/pay", new[] { Box("Default", 0.77, 0.5, 0.5) });
        f.Parts[1] = Part("pay_2", "pay", new Vec3(0.645, 0, 0));
        Assert.DoesNotContain("pay_2", f.Occlusion().Bays![0].EnclosedPartIds);
    }

    [Fact]
    public void A_part_ending_just_past_the_bays_long_end_but_well_within_the_sides_is_inside()
    {
        // Bay half-length is 2 m; the payload's top face is at 2.05 m, inside the 0.1 m outward margin along Y.
        var f = Stack(1);
        f.Parts[1] = Part("pay_2", "pay", new Vec3(0, 1.8, 0));
        Assert.Contains("pay_2", f.Occlusion().Bays![0].EnclosedPartIds);
    }

    [Fact]
    public void The_lookup_radius_bounds_the_enclosure_as_well_as_the_box()
    {
        // A corner of the 0.5 m box at y = 0.5 is 0.25 + 0.5 high and 0.25 across: about 0.79 m from the centre.
        Assert.Contains("pay_2", Stack(1, 0.9).Occlusion().Bays![0].EnclosedPartIds);
        Assert.Empty(Stack(1, 0.7).Occlusion().Bays![0].EnclosedPartIds);
    }

    [Fact]
    public void Enclosure_follows_the_bays_own_axes()
    {
        // The bay is rolled onto its side (+Y along world +X). A part 1.5 m along world +X is inside; 1.5 m along +Y is not.
        var f = Stack(1);
        var rolled = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2));
        f.Parts[0] = new CraftAssemblyPart("bay_1", "bay", rolled, 100, AttachLinks: f.Parts[0].AttachLinks);
        f.Parts[1] = Part("pay_2", "pay", new Vec3(1.5, 0, 0));
        f.Parts[2] = Part("out_3", "out", new Vec3(0, 1.5, 0));
        Assert.Equal(new[] { "pay_2" }, f.Occlusion().Bays![0].EnclosedPartIds);
    }

    [Fact]
    public void A_craft_without_a_bay_has_no_bay_state_and_apply_changes_nothing()
    {
        var f = new Fixture();
        f.Defs["pay"] = Plain("pay");
        f.Cubes["pay"] = new PartDragCubes("Test/pay", new[] { Box("Default", 0.5, 0.5, 0.5) });
        f.Parts.Add(Part("pay_1", "pay", Vec3.Zero));
        var occlusion = f.Occlusion();
        Assert.Null(occlusion.Bays);
        Assert.Same(occlusion, CargoBayAero.Apply(occlusion, States(1)));
    }

    // -- shielding -------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 1.0, true)]
    [InlineData(1, 0.5, false)]
    [InlineData(0, 0.0, true)]
    [InlineData(0, 0.5, false)]
    public void The_enclosed_part_is_shielded_exactly_while_the_bay_is_closed(int closedPosition, double fraction, bool shielded)
    {
        var applied = CargoBayAero.Apply(Stack(closedPosition).Occlusion(), States(fraction));
        Assert.Equal(shielded, applied.ShieldedParts?.Contains("pay_2") == true);
        Assert.False(applied.ShieldedParts?.Contains("out_3") == true);
        Assert.False(applied.ShieldedParts?.Contains("stacked_4") == true);
        Assert.False(applied.ShieldedParts?.Contains("bay_1") == true);
    }

    [Fact]
    public void A_bay_with_no_stored_state_is_at_fraction_zero()
    {
        var closed0 = CargoBayAero.Apply(Stack(0).Occlusion(), null);
        var closed1 = CargoBayAero.Apply(Stack(1).Occlusion(), null);
        Assert.Contains("pay_2", closed0.ShieldedParts!);
        Assert.Null(closed1.ShieldedParts);
    }

    [Fact]
    public void A_closed_bay_takes_the_drag_of_its_payload_away_and_an_open_one_gives_it_back()
    {
        var f = Stack(1);
        var occlusion = f.Occlusion();
        var closed = Aero(f, CargoBayAero.Apply(occlusion, States(1)));
        var open = Aero(f, CargoBayAero.Apply(occlusion, States(0)));
        var payload = Aero(f, occlusion, only: new[] { f.Parts[1] });
        _out.WriteLine($"closed {closed.DragForce.Magnitude:F2} N, open {open.DragForce.Magnitude:F2} N, payload alone {payload.DragForce.Magnitude:F2} N");
        Assert.True(payload.DragForce.Magnitude > 1e-6);
        Assert.Equal(open.DragForce.Magnitude - payload.DragForce.Magnitude, closed.DragForce.Magnitude, 6);
    }

    [Fact]
    public void A_shielded_payload_has_no_exposed_area_but_keeps_its_radiating_area()
    {
        var f = Stack(1);
        var occlusion = f.Occlusion();
        var body = DemoFreePlaySession.ToBodyFrameAboutCom(f.Parts, Vec3.Zero);
        var flow = new Vec3(0, 0, 100);
        var closed = VesselAeroSampler.SampleExposure(Quat.Identity, flow, body, f.Cubes,
            dragOcclusion: CargoBayAero.Apply(occlusion, States(1)));
        var open = VesselAeroSampler.SampleExposure(Quat.Identity, flow, body, f.Cubes,
            dragOcclusion: CargoBayAero.Apply(occlusion, States(0)));
        Assert.Equal(0.0, closed["pay_2"].ExposedArea, 12);
        Assert.True(closed["pay_2"].TotalArea > 0);
        Assert.Equal(open["pay_2"].TotalArea, closed["pay_2"].TotalArea, 12);
        Assert.True(open["pay_2"].ExposedArea > 0);
    }

    [Fact]
    public void A_part_inside_both_a_closed_fairing_and_a_closed_bay_is_shielded_once_and_the_fairing_shielding_is_kept()
    {
        var f = Stack(1);
        // A fairing around the payload as well, with a payload of its own that only the fairing encloses.
        f.Defs["fair"] = Plain("fair");
        f.Cubes["fair"] = new PartDragCubes("Test/fair", new[] { Box("Default", 2, 0.2, 2) });
        f.Defs["only_fair"] = Plain("only_fair");
        f.Cubes["only_fair"] = new PartDragCubes("Test/only_fair", new[] { Box("Default", 0.5, 0.5, 0.5) });
        var shell = new FairingShell(new[] { new FairingSection(0, 1.0), new FairingSection(1.5, 1.0) });
        f.Parts.Add(new CraftAssemblyPart("fair_5", "fair", new Pose(new Vec3(30, -0.25, 0), Quat.Identity), 100, Fairing: shell));
        f.Parts[1] = Part("pay_2", "pay", new Vec3(30, 0.5, 0));
        f.Parts.Add(Part("only_fair_6", "only_fair", new Vec3(30, 1.0, 0)));
        f.Parts[0] = Part("bay_1", "bay", new Vec3(30, 0, 0), new CraftAttachLink("top", "stacked_4", false));
        f.Parts[3] = Part("stacked_4", "stacked", new Vec3(30, 0.2, 0));
        f.Parts[2] = Part("out_3", "out", new Vec3(40, 0, 0));
        var occlusion = f.Occlusion();
        Assert.Contains("pay_2", occlusion.Fairings![0].EnclosedPartIds);
        Assert.Contains("only_fair_6", occlusion.Fairings![0].EnclosedPartIds);
        var applied = CargoBayAero.Apply(FairingAero.Apply(occlusion, System.Array.Empty<string>()), States(1));
        Assert.Contains("only_fair_6", applied.ShieldedParts!);
        Assert.Contains("pay_2", applied.ShieldedParts!);
        Assert.Equal(1, applied.ShieldedParts!.Count(x => x == "pay_2"));
        // The bay open: the fairing's own shielding stays, the bay's goes only where the fairing does not hold it.
        var open = CargoBayAero.Apply(FairingAero.Apply(occlusion, System.Array.Empty<string>()), States(0));
        Assert.Contains("only_fair_6", open.ShieldedParts!);
    }

    // -- the install's own bays ------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_every_stock_bay_has_a_spec_and_a_closed_cube_and_the_stock_craft_enclose_parts()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var partDatabase = Path.Combine(root, "PartDatabase.cfg");
        var gameData = Path.Combine(root, "GameData");
        var ships = Path.Combine(root, "Ships");
        if (!File.Exists(partDatabase) || !Directory.Exists(gameData) || !Directory.Exists(ships))
        {
            _out.WriteLine("no PartDatabase, GameData or Ships");
            return;
        }

        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var cubes = VesselAeroSampler.ResolveByPartName(DragCubeSet.ParseFile(partDatabase));
        var withModule = 0;
        var withSpec = 0;
        var withClosedCube = 0;
        foreach (var def in catalogue.Parts)
        {
            if (!def.SourceNode.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } v && v[0].Trim() == "ModuleCargoBay"))
                continue;
            withModule++;
            if (CargoBayAero.ReadSpec(def) is not { } spec)
                continue;
            withSpec++;
            if (AnimateGenericDeploy.HasModule(def) && cubes.TryGetValue(def.Name, out var set)
                && CargoBayAero.ClosedCube(set, spec.ClosedPosition) is not null)
                withClosedCube++;
            _out.WriteLine($"{def.Name}: closedPosition {spec.ClosedPosition}, lookupRadius {spec.LookupRadius}, outer {string.Join("/", spec.OuterNodeKeys)}");
        }
        _out.WriteLine($"bay parts: {withModule}; with spec {withSpec}; with closed cube {withClosedCube}");
        // 18 parts carry the module; only the 10 with a ModuleAnimateGeneric and A and B cubes open (plan 193's census of Squad/Parts counted 8; the two v1 service bays were not in it). The other 8 are the
        // fairing bases, service modules and v1 service bays, whose enclosure is the fairing's (plan 131) or none.
        Assert.Equal(18, withModule);
        Assert.Equal(withModule, withSpec);
        Assert.Equal(10, withClosedCube);

        // Every stock craft: bays found and the parts they enclose. An enclosed part must be a different part from every bay.
        int craft = 0, craftWithBays = 0, bays = 0, baysWithPayload = 0, enclosedTotal = 0;
        foreach (var path in CraftCorpus.EnumerateCraftFiles(ships))
        {
            craft++;
            var assembly = CraftAssembly.Build(CraftDocument.Parse(File.ReadAllText(path)), catalogue);
            var occlusion = DragOcclusion.Compute(assembly.Parts, catalogue.ByName, cubes, VesselAeroSampler.DefaultDragCubeLabel);
            if (occlusion.Bays is not { Count: > 0 } found)
                continue;
            craftWithBays++;
            var bayIds = found.Select(b => b.BayInstanceId).ToHashSet(System.StringComparer.Ordinal);
            foreach (var bay in found)
            {
                bays++;
                if (bay.EnclosedPartIds.Count > 0)
                    baysWithPayload++;
                enclosedTotal += bay.EnclosedPartIds.Count;
                Assert.DoesNotContain(bay.EnclosedPartIds, id => bayIds.Contains(id));
            }
            _out.WriteLine($"{Path.GetFileName(path)}: " + string.Join("; ", found.Select(b =>
                $"{b.BayInstanceId} encloses {string.Join(",", b.EnclosedPartIds)}")));
        }
        _out.WriteLine($"stock craft {craft}; with bays {craftWithBays}; bays {bays}; bays with a payload {baysWithPayload}; enclosed parts {enclosedTotal}");
        Assert.True(craftWithBays > 0);
    }
}
