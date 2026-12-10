// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 693: parachute deploy safety (docs/09 section 1.4.4c). The rule is designed, [H], so these tests pin the numbers the plan states:
/// the bands, the three modes, the safe speed at home, the destruction and the saved mode.
/// </summary>
public class ChuteSafety693Tests
{
    private readonly ITestOutputHelper _out;
    public ChuteSafety693Tests(ITestOutputHelper o) => _out = o;

    private static readonly ParachuteEntry Mk16 = new("parachuteSingle", 0.04, 1000, 0.5, 0.12, 0.5, 650, 1.0, 0.085);
    private static readonly ParachuteEntry Mk25 = new("parachuteDrogue", 0.02, 2500, 0.5, 0.16667, 0.5, 1600, 0.25, 0.09);
    private static readonly ParachuteEntry Mk12R = new("radialDrogue", 0.02, 2500, 0.5, 0.16667, 0.5, 1100, 0.5, 0.08);

    // ---- the rule, by numbers -------------------------------------------------------------------------------

    [Fact]
    public void MaxDynamicPressure_IsThirtyFourPointFivePascalsPerKelvinOfTheCanopyLimit()
    {
        Assert.Equal(22425.0, ParachuteSafety.MaxDynamicPressure(Mk16), 6);
        Assert.Equal(55200.0, ParachuteSafety.MaxDynamicPressure(Mk25), 6);
    }

    [Theory]
    [InlineData(0.0, ChuteSafety.Safe)]
    [InlineData(0.7499, ChuteSafety.Safe)]
    [InlineData(0.75, ChuteSafety.Risky)]
    [InlineData(0.9999, ChuteSafety.Risky)]
    [InlineData(1.0, ChuteSafety.Unsafe)]
    public void Classify_BandsOfTheLoadRatio(double ratio, ChuteSafety expected) =>
        Assert.Equal(expected, ParachuteSafety.Classify(ratio));

    [Fact]
    public void LoadRatio_IsTheLargerOfPressureAndHeat()
    {
        // Mk16: 11,212.5 Pa is half its limit; a 585 K recovery temperature is 0.9 of 650 K.
        Assert.Equal(0.5, ParachuteSafety.LoadRatio(11212.5, 288, Mk16), 6);
        Assert.Equal(0.9, ParachuteSafety.LoadRatio(11212.5, 585, Mk16), 6);
        Assert.Equal(ChuteSafety.Safe, ParachuteSafety.Classify(11212.5, 288, Mk16));
        Assert.Equal(ChuteSafety.Risky, ParachuteSafety.Classify(11212.5, 585, Mk16));
        Assert.Equal(ChuteSafety.Unsafe, ParachuteSafety.Classify(30000, 288, Mk16));
        Assert.Equal(ChuteSafety.Unsafe, ParachuteSafety.Classify(100, 700, Mk16)); // heat alone can make it unsafe
    }

    [Theory]
    [InlineData(ChuteDeployMode.WhenSafe, ChuteSafety.Safe, true)]
    [InlineData(ChuteDeployMode.WhenSafe, ChuteSafety.Risky, false)]
    [InlineData(ChuteDeployMode.WhenSafe, ChuteSafety.Unsafe, false)]
    [InlineData(ChuteDeployMode.WhenRisky, ChuteSafety.Risky, true)]
    [InlineData(ChuteDeployMode.WhenRisky, ChuteSafety.Unsafe, false)]
    [InlineData(ChuteDeployMode.Immediate, ChuteSafety.Unsafe, true)]
    public void Allows_EachModeOpensAtItsOwnLevel(ChuteDeployMode mode, ChuteSafety safety, bool opens) =>
        Assert.Equal(opens, ParachuteSafety.Allows(mode, safety));

    [Fact]
    public void MaxSafeSpeedAtHome_FollowsTheSameRule()
    {
        Assert.Equal(166.0, ParachuteSafety.MaxSafeSpeedAtHome(Mk16), 0);
        Assert.Equal(216.0, ParachuteSafety.MaxSafeSpeedAtHome(Mk12R), 0);
        Assert.Equal(260.0, ParachuteSafety.MaxSafeSpeedAtHome(Mk25), 0);
        Assert.Equal("Max Safe Deploy Speed at Home: Approx 166 m/s", ParachuteSafety.MaxSafeSpeedText(Mk16));
        // At that speed in sea-level air the chute is exactly at the edge of Safe.
        var q = 0.5 * ParachuteSafety.HomeSeaLevelDensity * System.Math.Pow(ParachuteSafety.MaxSafeSpeedAtHome(Mk16), 2);
        Assert.Equal(ParachuteSafety.SafeRatio, ParachuteSafety.LoadRatio(q, 0, Mk16), 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void ModeCyclesAndHasTheInstallsTexts()
    {
        Assert.Equal(ChuteDeployMode.WhenRisky, ParachuteSafety.NextMode(ChuteDeployMode.WhenSafe));
        Assert.Equal(ChuteDeployMode.Immediate, ParachuteSafety.NextMode(ChuteDeployMode.WhenRisky));
        Assert.Equal(ChuteDeployMode.WhenSafe, ParachuteSafety.NextMode(ChuteDeployMode.Immediate));
        Assert.Equal("When Safe", ParachuteSafety.ModeText(ChuteDeployMode.WhenSafe));
        Assert.Equal("Immediate", ParachuteSafety.ModeText(ChuteDeployMode.Immediate));
        Assert.Equal("Unsafe", ParachuteSafety.SafetyText(ChuteSafety.Unsafe));
        Assert.Equal("Chute destroyed by aero forces and heat", ParachuteSafety.DestroyedMessage);
    }

    // ---- armed chutes wait, and keep their setting --------------------------------------------------------------

    [Fact]
    public void ArmedChute_WaitsUntilItsModeAllows_AndKeepsItsModeAndSafety()
    {
        var armed = new ParachuteState(ParachutePhase.Armed, 0.0, Mode: ChuteDeployMode.WhenRisky, Safety: ChuteSafety.Risky);
        // Risky and the mode is When Safe: waits.
        var waits = ParachuteState.Step(armed with { Mode = ChuteDeployMode.WhenSafe }, Mk16, true, 1.0, 5000, false, 150, 0.1,
            safeToOpen: ParachuteSafety.Allows(ChuteDeployMode.WhenSafe, ChuteSafety.Risky));
        Assert.Equal(ParachutePhase.Armed, waits.Phase);
        // Risky and the mode is When Risky: opens.
        var opens = ParachuteState.Step(armed, Mk16, true, 1.0, 5000, false, 150, 0.1,
            safeToOpen: ParachuteSafety.Allows(ChuteDeployMode.WhenRisky, ChuteSafety.Risky));
        Assert.Equal(ParachutePhase.SemiDeploying, opens.Phase);
        Assert.Equal(ChuteDeployMode.WhenRisky, opens.Mode);
        Assert.Equal(ChuteSafety.Risky, opens.Safety);
        Assert.Equal(ChuteDeployMode.WhenRisky, opens.ManualCut().Mode);
        Assert.Equal(ParachutePhase.Cut, opens.ManualCut().Phase);
    }

    // ---- the saved key ------------------------------------------------------------------------------------------

    [Fact]
    public void SaveRoundTrip_KeepsTheDeployMode_AndReadsAnOldSaveAsWhenSafe()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new System.Collections.Generic.Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "pod", new Pose(new Vec3(0, 6, 0), Quat.Identity), 1.0, ParentInstanceId: null),
            new CraftAssemblyPart("chuteTop_2", "chute", new Pose(new Vec3(0, 7, 0), Quat.Identity), 0.1, ParentInstanceId: "pod_1"),
            new CraftAssemblyPart("chuteLow_3", "chute", new Pose(new Vec3(0, 3, 0), Quat.Identity), 0.1, ParentInstanceId: "pod_1"),
        };
        world.AddVessel(new RailsVessel(2, new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 0, 2), 0, "Persist"),
            partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetParachuteStates(0, new System.Collections.Generic.Dictionary<string, ParachuteState>(System.StringComparer.Ordinal)
        {
            ["chuteTop_2"] = new(ParachutePhase.Armed, 0.0, Mode: ChuteDeployMode.Immediate),
            ["chuteLow_3"] = new(ParachutePhase.Stowed, 0.0, Mode: ChuteDeployMode.WhenRisky),
        });

        var text = world.ToFlightSaveText();
        Assert.Contains("automateSafeDeploy", text);
        var loaded = SimWorld.FromFlightSave(text, new[] { body }).Vessels[0];
        Assert.Equal(ChuteDeployMode.Immediate, loaded.ParachuteStates!["chuteTop_2"].Mode);
        Assert.Equal(ChuteDeployMode.WhenRisky, loaded.ParachuteStates["chuteLow_3"].Mode);

        // A save written before the key reads as 0, the first option.
        var old = string.Join("\n", text.Split('\n').Where(l => !l.Contains("automateSafeDeploy")));
        var oldLoaded = SimWorld.FromFlightSave(old, new[] { body }).Vessels[0];
        Assert.Equal(ChuteDeployMode.WhenSafe, oldLoaded.ParachuteStates!["chuteTop_2"].Mode);
    }

    // ---- the session, on real data ---------------------------------------------------------------------------------

    private const string CraftText = """
        ship = chute safety test
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = parachuteSingle_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = parachuteSingle_2
        	pos = 0,0.6630246,0
        	rot = 0,0,0,1
        	attN = node_stack_top,mk1pod_v2_1
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        """;

    private const string ChuteId = "parachuteSingle_2";

    private DemoFreePlaySession? FallingSession(double altitude, double downSpeed, out string dir)
    {
        dir = "";
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) { _out.WriteLine("no install"); return null; }
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);

        dir = Path.Combine(TestTemp.Root, "periapsis-693-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "chute.craft");
        File.WriteAllText(craftPath, CraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"),
            altitudeAboveSurface: altitude,
            bodiesConfigText: bodiesText,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
            dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        SetDownSpeed(session, downSpeed);
        return session;
    }

    private static void SetDownSpeed(DemoFreePlaySession session, double downSpeed)
    {
        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var up = phys.Position.Normalized;
        var velocity = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod) + up * -downSpeed;
        session.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, phys.Position, velocity, session.UniversalTime, phys.Mass));
    }

    private static void Stage(DemoFreePlaySession s)
    {
        s.SetControls(s.CurrentControls with { StageRequested = true });
        s.Step(0.02);
    }

    private static int PartCount(DemoFreePlaySession s) => s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.Count;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_SlowAir_IsSafe_AndAStagedChuteOpens()
    {
        var s = FallingSession(8000, 100, out var dir);
        Assert.NotNull(s);
        try
        {
            s.Step(0.02);
            Assert.Equal(ChuteSafety.Safe, s.ChuteStateOf(DemoFreePlaySession.PrimaryVesselIndex, ChuteId)!.Value.Safety);
            Stage(s);
            for (var i = 0; i < 5; i++)
                s.Step(0.02);
            Assert.True(s.ParachuteStates![ChuteId].IsOpen);
            Assert.Null(s.LastOverheat);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_FastAir_IsUnsafe_AStagedChuteWaitsInWhenSafeAndWhenRisky()
    {
        var s = FallingSession(5000, 700, out var dir);
        Assert.NotNull(s);
        try
        {
            Stage(s);
            for (var i = 0; i < 3; i++)
                s.Step(0.02);
            var state = s.ChuteStateOf(DemoFreePlaySession.PrimaryVesselIndex, ChuteId)!.Value;
            Assert.Equal(ChuteSafety.Unsafe, state.Safety);
            Assert.Equal(ParachutePhase.Armed, state.Phase);
            Assert.Contains(ChuteId, s.ChutesWaitingForSafeOpen);

            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionChuteMode)); // When Risky
            Assert.Equal(ChuteDeployMode.WhenRisky, s.ChuteStateOf(DemoFreePlaySession.PrimaryVesselIndex, ChuteId)!.Value.Mode);
            SetDownSpeed(s, 700);
            s.Step(0.02);
            Assert.Equal(ParachutePhase.Armed, s.ParachuteStates![ChuteId].Phase);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_ImmediateChute_OpenedInUnsafeAir_IsDestroyed_WithTheInstallsMessage_AndThePartStays()
    {
        var s = FallingSession(5000, 700, out var dir);
        Assert.NotNull(s);
        try
        {
            var parts = PartCount(s);
            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionChuteMode, 3.0)); // value 3 = Immediate
            Stage(s);
            for (var i = 0; i < 10 && s.ParachuteStates![ChuteId].Phase != ParachutePhase.Cut; i++)
            {
                SetDownSpeed(s, 700);
                s.Step(0.02);
            }
            Assert.Equal(ParachutePhase.Cut, s.ParachuteStates![ChuteId].Phase);
            Assert.Equal(ChuteDeployMode.Immediate, s.ParachuteStates[ChuteId].Mode);
            Assert.Equal("Chute destroyed by aero forces and heat", s.LastOverheat!.Value.Message);
            Assert.Contains(ChuteId, s.LastOverheat.Value.PartIds);
            Assert.Equal(parts, PartCount(s));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_RiskyBand_WhenSafeWaits_WhenRiskyOpens()
    {
        var s = FallingSession(1000, 100, out var dir);
        Assert.NotNull(s);
        try
        {
            // Find a speed whose air load lands in the Risky band (ratio 0.75 to 1).
            var found = -1.0;
            for (var v = 120.0; v < 400 && found < 0; v += 4)
            {
                SetDownSpeed(s, v);
                s.Step(0.02);
                if (s.ChuteStateOf(DemoFreePlaySession.PrimaryVesselIndex, ChuteId)!.Value.Safety == ChuteSafety.Risky)
                    found = v;
            }
            _out.WriteLine($"Risky at {found:F0} m/s at 1000 m");
            Assert.True(found > 0, "no Risky speed found");

            Stage(s);
            SetDownSpeed(s, found);
            s.Step(0.02);
            Assert.Equal(ParachutePhase.Armed, s.ParachuteStates![ChuteId].Phase); // When Safe waits at Risky
            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionChuteMode)); // When Risky
            SetDownSpeed(s, found);
            s.Step(0.02);
            Assert.True(s.ParachuteStates![ChuteId].IsOpen, s.ParachuteStates![ChuteId].Phase.ToString());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_PartWindowAndStageIcon_ShowTheSafety_AndTheModeButtonCycles()
    {
        var s = FallingSession(5000, 700, out var dir);
        Assert.NotNull(s);
        try
        {
            s.Step(0.02);
            var info = s.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, ChuteId)!.Value;
            var model = PartWindowModel.Build(s, info);
            Assert.Contains(model.Info, r => r.Text == "Safe to deploy?: Unsafe (When Safe)");
            Assert.Contains(model.Actions, a => a.Label == "Deploy mode: When Safe" && a.Id == DemoFreePlaySession.ActionChuteMode && a.Enabled);

            var hud = s.BuildFlightHudSnapshot()!.Value;
            var icon = hud.StageStack!.SelectMany(r => r.IconGroups ?? System.Array.Empty<StageIconGroup>()).Single(g => g.Kind == StageIconKind.Parachute);
            Assert.Equal(ChuteSafety.Unsafe, icon.Safety);

            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionChuteMode));
            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionChuteMode));
            Assert.Equal(ChuteDeployMode.Immediate, s.ChuteStateOf(DemoFreePlaySession.PrimaryVesselIndex, ChuteId)!.Value.Mode);
            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionChuteMode));
            Assert.Equal(ChuteDeployMode.WhenSafe, s.ChuteStateOf(DemoFreePlaySession.PrimaryVesselIndex, ChuteId)!.Value.Mode);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
