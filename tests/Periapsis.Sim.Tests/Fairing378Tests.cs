// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 378: a payload fairing's shell as the craft file saves it. The profile, panel count and ejection force are read (and written back by the editor), the shell's mass
/// rides on the closed part and leaves on deploy, and the render snapshot says when it has deployed. The stock Ariane 5 is the fixture (corpus-guarded).
/// </summary>
public class Fairing378Tests
{
    private readonly ITestOutputHelper _out;
    public Fairing378Tests(ITestOutputHelper o) => _out = o;

    private const string Module = """
        MODULE
        {
            name = ModuleProceduralFairing
            nArcs = 3
            ejectionForce = 120
            XSECTION
            {
                h = 0
                r = 1
            }
            XSECTION
            {
                h = 2
                r = 1
            }
            XSECTION
            {
                h = 3
                r = 0.5
            }
        }
        """;

    private static ConfigNode ModuleNode()
    {
        var file = ConfigParser.Parse(Module).File!;
        return file.Nodes.First();
    }

    [Fact]
    public void Module_reads_profile_panel_count_and_ejection_force()
    {
        var shell = FairingShell.FromModule(ModuleNode());
        Assert.NotNull(shell);
        Assert.Equal(3, shell!.Profile.Count);
        Assert.Equal(3, shell.ArcCount);
        Assert.Equal(120.0, shell.EjectionForce, 6);
        Assert.Equal(3.0, shell.MaxHeight, 9);
        // Without the arc and ejection fields the defaults are taken.
        var text = Module.Replace("nArcs = 3", "").Replace("ejectionForce = 120", "");
        var bare = FairingShell.FromModule(ConfigParser.Parse(text).File!.Nodes.First());
        Assert.NotNull(bare);
        Assert.Equal(FairingShell.DefaultArcCount, bare!.ArcCount);
        Assert.Equal(FairingShell.DefaultEjectionForce, bare.EjectionForce, 6);
    }

    [Fact]
    public void Shell_mass_is_side_area_times_unit_area_mass()
    {
        var shell = FairingShell.FromModule(ModuleNode())!;
        // Independent arithmetic: a cylinder r 1, h 2 (2 pi r h = 12.566) and a frustum r 1 to 0.5 over h 1 (pi (1 + 0.5) sqrt(1 + 0.25) = 5.268).
        var area = 2 * System.Math.PI * 1 * 2 + System.Math.PI * 1.5 * System.Math.Sqrt(1.25);
        Assert.Equal(area * 0.012, shell.ShellMassTonnes(0.012), 9);
        Assert.Equal(area * 0.02, shell.ShellMassTonnes(0.02), 9);
    }

    private static string? Install => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_Ariane_shell_is_what_the_craft_file_says_and_its_mass_matches_the_saved_one()
    {
        Assert.NotNull(Install);
        var craftPath = Path.Combine(Install, "Ships", "VAB", "Ariane 5.craft");
        Assert.True(File.Exists(craftPath), "missing in the install: " + craftPath);
        var doc = CraftDocument.Parse(File.ReadAllText(craftPath));
        var part = Assert.Single(doc.Parts, p => p.GetPartName() == "fairingSize2");
        var shell = FairingShell.FromCraftPart(part)!;
        Assert.Equal(8, shell.Profile.Count);
        Assert.Equal(2, shell.ArcCount);
        Assert.Equal(245.0, shell.EjectionForce, 6);
        // The last cross-section of the file: h 6.79122162, r 0.375 (read off the file by hand).
        Assert.Equal(6.79122162, shell.MaxHeight, 6);
        Assert.Equal(0.375, shell.TopRadius, 6);
        // The file saves the panels' mass as modMass (0.574970 t); the area rule must land within 3 % of it.
        var modMass = double.Parse(part.GetValues("modMass")[0], CultureInfo.InvariantCulture);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(Install, "GameData"));
        var unit = FairingShell.UnitAreaMassOf(catalogue.ByName["fairingSize2"]);
        Assert.Equal(0.012, unit, 9);
        _out.WriteLine($"shell {shell.ShellMassTonnes(unit):F4} t against the file's modMass {modMass:F4} t");
        Assert.InRange(shell.ShellMassTonnes(unit) / modMass, 0.97, 1.03);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_Ariane_editor_keeps_the_shell_through_load_save_and_load()
    {
        Assert.NotNull(Install);
        var craftPath = Path.Combine(Install, "Ships", "VAB", "Ariane 5.craft");
        Assert.True(File.Exists(craftPath), "missing in the install: " + craftPath);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(Install, "GameData"));
        var doc = CraftDocument.Parse(File.ReadAllText(craftPath));
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, catalogue));
        var entry = Assert.Single(load.Draft.Entries, e => e.PartName == "fairingSize2");
        var shell = entry.LaunchSettings?.Fairing;
        Assert.NotNull(shell);
        Assert.Equal(8, shell!.Profile.Count);
        Assert.Equal(6.79122162, shell.MaxHeight, 6);

        var written = EditorAssemblyDraftCraftWriter.Write(load.Draft, catalogue, "RoundTrip");
        var text = written.ToConfigString();
        var again = CraftDocument.Parse(ConfigParser.Parse(text).File!);
        var shellAgain = FairingShell.FromCraftPart(Assert.Single(again.Parts, p => p.GetPartName() == "fairingSize2"));
        Assert.NotNull(shellAgain);
        Assert.Equal(shell.Profile.Count, shellAgain!.Profile.Count);
        for (var i = 0; i < shell.Profile.Count; i++)
        {
            Assert.Equal(shell.Profile[i].Height, shellAgain.Profile[i].Height, 6);
            Assert.Equal(shell.Profile[i].Radius, shellAgain.Profile[i].Radius, 6);
        }
        Assert.Equal(shell.ArcCount, shellAgain.ArcCount);
        Assert.Equal(shell.EjectionForce, shellAgain.EjectionForce, 6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_editor_part_variant_of_the_poodle_is_the_craft_files()
    {
        Assert.NotNull(Install);
        var craftPath = Path.Combine(Install, "Ships", "VAB", "Ariane 5.craft");
        Assert.True(File.Exists(craftPath), "missing in the install: " + craftPath);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(Install, "GameData"));
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(File.ReadAllText(craftPath)), catalogue));
        var poodle = Assert.Single(load.Draft.Entries, e => e.PartName == "liquidEngine2-2_v2");
        Assert.Equal("SingleBell", poodle.LaunchSettings?.SelectedVariant);
        // The decoupler below it sits at the variant's bottom node (2.67668 m below the poodle, plus the decoupler's own 0.1 m), not the base variant's 1.5 m.
        var decoupler = Assert.Single(load.Draft.Entries, e => e.PartName == "Decoupler_2");
        var drop = poodle.AssemblyPose.Position.Y - decoupler.AssemblyPose.Position.Y;
        _out.WriteLine($"poodle to decoupler: {drop:F4} m");
        Assert.Equal(2.67668 + 0.1, drop, 3);
    }

    // -- the session -----------------------------------------------------------------------------------------------

    private DemoFreePlaySession? FlyingAriane()
    {
        if (Install == null) { _out.WriteLine("no install"); return null; }
        var craftPath = Path.Combine(Install, "Ships", "VAB", "Ariane 5.craft");
        var partDatabase = Path.Combine(Install, "PartDatabase.cfg");
        var physicsCfg = Path.Combine(Install, "Physics.cfg");
        if (!File.Exists(craftPath) || !File.Exists(partDatabase) || !File.Exists(physicsCfg))
            return null;
        var dataDir = Path.Combine(Install, "KSP_x64_Data");
        var gameData = Path.Combine(Install, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var session = DemoFreePlaySession.Create(
            bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"),
            altitudeAboveSurface: 6500,
            bodiesConfigText: bodiesText,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: PhysicsConfig.ParseFile(physicsCfg),
            dragCubes: DragCubeSet.ParseFile(partDatabase));
        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var up = phys.Position.Normalized;
        var east = Vec3.Cross(Vec3.UnitZ, up);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.UnitX;
        var velocity = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod) + (east * 0.9 + up * 0.43).Normalized * 250.0;
        session.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, phys.Position, velocity, session.UniversalTime, phys.Mass));
        return session;
    }

    private static CraftAssemblyPart FairingPart(DemoFreePlaySession session) =>
        session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.Single(p => p.Fairing is not null);

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_session_deploying_takes_the_panels_mass_off_the_part_and_the_vessel()
    {
        var session = FlyingAriane();
        Assert.NotNull(session);
        session.Step(0.02);
        var before = FairingPart(session);
        var inventoryBefore = session.PrimaryInventory!.DryMassKg;
        var catalogueKg = 175.0; // fairingSize2's own mass in its config: 0.175 t
        _out.WriteLine($"closed: part {before.MassKg:F1} kg, inventory dry {inventoryBefore:F1} kg");
        Assert.InRange(before.MassKg!.Value, catalogueKg + 550.0, catalogueKg + 585.0);

        RenderPartSnapshot Rendered()
        {
            var vessel = session.CaptureFrame().Vessels[0];
            return vessel.Parts!.Single(p => p.PartInstanceId == before.PartInstanceId);
        }

        // The render snapshot carries the shell and says it is still closed.
        Assert.NotNull(Rendered().Fairing);
        Assert.Equal(8, Rendered().Fairing!.Profile.Count);
        Assert.False(Rendered().FairingDeployed);
        Assert.Null(Assert.Single(session.CaptureFrame().Vessels[0].Parts!, p => p.PartName == "probeStackSmall").Fairing);

        Assert.Null(session.ActivateThisPart(DemoFreePlaySession.PrimaryVesselIndex, before.PartInstanceId));
        session.Step(0.02);
        var after = FairingPart(session);
        var inventoryAfter = session.PrimaryInventory!.DryMassKg;
        _out.WriteLine($"deployed: part {after.MassKg:F1} kg, inventory dry {inventoryAfter:F1} kg");
        Assert.Equal(catalogueKg, after.MassKg!.Value, 1);
        Assert.Equal(before.MassKg.Value - after.MassKg.Value, inventoryBefore - inventoryAfter, 1);
        Assert.True(Rendered().FairingDeployed);

        // A second deploy is refused and takes nothing more.
        var inventoryAgain = session.PrimaryInventory!.DryMassKg;
        session.ActivateThisPart(DemoFreePlaySession.PrimaryVesselIndex, before.PartInstanceId);
        session.Step(0.02);
        Assert.Equal(catalogueKg, FairingPart(session).MassKg!.Value, 1);
        Assert.Equal(inventoryAgain, session.PrimaryInventory!.DryMassKg, 1);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_session_the_fairings_stage_drops_the_mass_too()
    {
        var session = FlyingAriane();
        Assert.NotNull(session);
        session.Step(0.02);
        var before = FairingPart(session).MassKg!.Value;
        var stages = 0;
        while (session.PrimaryInventory is { CurrentStage: > 1 } && stages < 30)
        {
            session.SetControls(session.CurrentControls with { StageRequested = true });
            session.Step(0.02);
            stages++;
        }
        Assert.Equal(before, FairingPart(session).MassKg!.Value, 1);
        session.SetControls(session.CurrentControls with { StageRequested = true });
        session.Step(0.02);
        var after = FairingPart(session).MassKg!.Value;
        _out.WriteLine($"fairing part {before:F1} kg closed, {after:F1} kg once its stage fired");
        Assert.True(before - after > 500.0);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_session_the_fairings_window_offers_a_deploy_button_and_it_deploys()
    {
        var session = FlyingAriane();
        Assert.NotNull(session);
        session.Step(0.02);
        var id = FairingPart(session).PartInstanceId;
        var info = session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, id)!.Value;
        var window = PartWindowModel.Build(session, info);
        var row = Assert.Single(window.Actions, a => a.Label == "Deploy");
        Assert.True(row.Enabled);
        Assert.Equal(DemoFreePlaySession.ActionActivatePart, row.Id);

        // The button's own action, the one the window sends.
        Assert.Null(session.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, id, row.Id));
        session.Step(0.02);
        Assert.True(Assert.Single(session.FairingReadouts()).Deployed);
        var after = Assert.Single(PartWindowModel.Build(session, session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, id)!.Value).Actions, a => a.Label == "Deploy");
        Assert.False(after.Enabled);
    }
}
