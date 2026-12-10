// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Thermal;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 119: a deployed canopy has its own temperature and burns away above its limit. The model is a designed
/// reading ([H]) of the <c>ModuleParachute</c> canopy keys, so these tests check the plan's stated cases.
/// </summary>
public class CanopyHeatTests
{
    private readonly ITestOutputHelper _out;
    public CanopyHeatTests(ITestOutputHelper o) => _out = o;

    private static readonly ParachuteEntry Mk16 = new("parachuteSingle", 0.04, 1000, 0.5, 0.12, 0.5, 650, 1.0, 0.085);

    // Representative deployed-canopy windward area, m^2 (the model tests are independent of the corpus).
    private const double Area = 20.0;

    /// <summary>The flow the session builds: recovery temperature and convective coefficient from ambient, speed, density.</summary>
    private static ThermalFlow Flow(double ambientKelvin, double density, double speed, double speedOfSound)
    {
        var mach = speed / speedOfSound;
        return new ThermalFlow(ambientKelvin,
            PartThermalModel.RecoveryTemperature(ambientKelvin, speed, mach, 21.0, 0.75),
            PartThermalModel.ConvectiveCoefficient(density, speed));
    }

    // Sea level, 250 m/s.
    private static ThermalFlow SeaLevel250() => Flow(288, 1.225, 250, 340);

    // 20 km, 900 m/s (Mach about 3): the recovery temperature is far above 650 K.
    private static ThermalFlow Fast() => Flow(217, 0.089, 900, 295);

    private static double TimeToBurn(ParachuteEntry module, ThermalFlow flow, double seed, double limitSeconds, double dt = 0.02)
    {
        var t = seed;
        for (var s = 0.0; s < limitSeconds; s += dt)
        {
            t = CanopyThermalModel.Step(t, Area, module, flow, dt);
            if (CanopyThermalModel.IsBurnt(t, module))
                return s + dt;
        }
        return double.PositiveInfinity;
    }

    [Fact]
    public void OpenedAt250MetresPerSecondNearSeaLevel_StaysBelowTheLimit()
    {
        var flow = SeaLevel250();
        var t = 300.0;
        var peak = t;
        for (var i = 0; i < 6000; i++) // two minutes
        {
            t = CanopyThermalModel.Step(t, Area, Mk16, flow, 0.02);
            peak = System.Math.Max(peak, t);
        }
        _out.WriteLine($"recovery {flow.RecoveryKelvin:F0} K, peak {peak:F1} K");
        Assert.True(peak < 650, $"peak {peak}");
        Assert.True(t < flow.RecoveryKelvin + 1e-6, "never driven past the recovery temperature");
    }

    [Fact]
    public void OpenedWhereTheRecoveryTemperatureFarExceedsTheLimit_IsCutWithinSeconds()
    {
        var flow = Fast();
        Assert.True(flow.RecoveryKelvin > 1.5 * Mk16.CanopyMaxTempKelvin, $"recovery {flow.RecoveryKelvin}");
        var seconds = TimeToBurn(Mk16, flow, seed: 217, limitSeconds: 30);
        _out.WriteLine($"recovery {flow.RecoveryKelvin:F0} K, burns after {seconds:F2} s");
        Assert.True(seconds < 10, $"burned after {seconds} s");
    }

    [Fact]
    public void MachHeatMultBase_SlowsTheHeating()
    {
        var flow = Fast();
        var slow = Mk16 with { MachHeatMultBase = 0.5 };
        var slower = Mk16 with { MachHeatMultBase = 0.25 };
        var a = CanopyThermalModel.Step(217, Area, Mk16, flow, 1.0);
        var b = CanopyThermalModel.Step(217, Area, slow, flow, 1.0);
        var c = CanopyThermalModel.Step(217, Area, slower, flow, 1.0);
        Assert.True(a > b && b > c, $"{a} {b} {c}");
        Assert.True(TimeToBurn(slow, flow, 217, 60) > TimeToBurn(Mk16, flow, 217, 60));
    }

    [Fact]
    public void CanopyHeatsAndCoolsOverTheSameArea_AndHoldsWithNoFlowAndNoArea()
    {
        // No exposed area: nothing to heat or radiate.
        Assert.Equal(400.0, CanopyThermalModel.Step(400, 0, Mk16, Fast(), 1.0), 9);
        // Vacuum: radiation alone cools it toward ambient and never past.
        var t = 500.0;
        for (var i = 0; i < 200; i++)
            t = CanopyThermalModel.Step(t, Area, Mk16, ThermalFlow.Vacuum(280), 0.5);
        Assert.InRange(t, 280, 500);
    }

    [Fact]
    public void Step_AgreesAcrossStepSizes()
    {
        var flow = Fast();
        var once = CanopyThermalModel.Step(217, Area, Mk16, flow, 1.0);
        var t = 217.0;
        for (var i = 0; i < 50; i++)
            t = CanopyThermalModel.Step(t, Area, Mk16, flow, 0.02);
        Assert.InRange(t, once - 1.0, once + 1.0); // the implicit scheme's step-size error, not a different answer
    }

    [Fact]
    public void BurnMessage_NamesTheCanopy()
    {
        Assert.Equal("Mk16 Parachute canopy burned", DemoFreePlaySession.FormatCanopyBurnMessage(new[] { "Mk16 Parachute" }));
        Assert.Equal("A, B canopies burned", DemoFreePlaySession.FormatCanopyBurnMessage(new[] { "A", "B" }));
    }

    // --- the session, on real data -----------------------------------------------------------------------------

    private const string CraftText = """
        ship = canopy heat test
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
    private const string PodId = "mk1pod_v2_1";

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

        dir = Path.Combine(TestTemp.Root, "periapsis-119-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "canopy.craft");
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

        // Falling straight down at downSpeed relative to the surface, nose up so the canopy leads into the flow.
        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var up = phys.Position.Normalized;
        var velocity = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod) + up * -downSpeed;
        session.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, phys.Position, velocity, session.UniversalTime, phys.Mass));
        return session;
    }

    private static int PartCount(DemoFreePlaySession s) =>
        s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.Count;

    private static void Stage(DemoFreePlaySession s)
    {
        s.SetControls(s.CurrentControls with { StageRequested = true });
        s.Step(0.02);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_StowedChute_HasNoCanopyLine()
    {
        var s = FallingSession(8000, 100, out var dir);
        Assert.NotNull(s);
        try
        {
            for (var i = 0; i < 10; i++)
                s.Step(0.02);
            Assert.Equal(ParachutePhase.Stowed, s.ParachuteStates![ChuteId].Phase);
            Assert.DoesNotContain(s.ThermalReadouts, r => r.InstanceId.EndsWith(CanopyThermalModel.ReadoutSuffix));
            Assert.False(s.TryGetCanopyKelvin(ChuteId, out _));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_OpenCanopy_ShowsALineAndIsSeededFromThePart()
    {
        var s = FallingSession(8000, 100, out var dir);
        Assert.NotNull(s);
        try
        {
            Assert.True(s.SetPartTemperature(ChuteId, 333));
            Stage(s);
            for (var i = 0; i < 5; i++)
                s.Step(0.02);
            Assert.True(s.ParachuteStates![ChuteId].IsOpen, s.ParachuteStates![ChuteId].Phase.ToString());
            Assert.True(s.TryGetCanopyKelvin(ChuteId, out var k));
            Assert.InRange(k, 300, 400);
            var line = s.ThermalReadouts.Single(r => r.InstanceId == ChuteId + CanopyThermalModel.ReadoutSuffix);
            Assert.EndsWith(" canopy", line.Title);
            Assert.Equal(650, line.LimitKelvin, 9);
            Assert.Equal(k, line.Kelvin, 9);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_CanopyAboveItsLimit_IsCutWithAMessage_AndThePartStays()
    {
        var s = FallingSession(8000, 100, out var dir);
        Assert.NotNull(s);
        try
        {
            Stage(s);
            for (var i = 0; i < 5; i++)
                s.Step(0.02);
            var parts = PartCount(s);
            Assert.True(s.SetCanopyTemperature(ChuteId, 700));
            s.Step(0.02);

            Assert.Equal(ParachutePhase.Cut, s.ParachuteStates![ChuteId].Phase);
            Assert.Equal(parts, PartCount(s));
            Assert.False(s.IsCrashed);
            Assert.NotNull(s.LastOverheat);
            Assert.EndsWith(" canopy burned", s.LastOverheat!.Value.Message);
            Assert.Contains(ChuteId, s.LastOverheat.Value.PartIds);
            // A cut chute has no canopy line, and the part is still on the vessel.
            Assert.DoesNotContain(s.ThermalReadouts, r => r.InstanceId.EndsWith(CanopyThermalModel.ReadoutSuffix));
            Assert.False(s.TryGetCanopyKelvin(ChuteId, out _));
            Assert.Contains(s.ThermalReadouts, r => r.InstanceId == ChuteId);
            Assert.Contains(s.ThermalReadouts, r => r.InstanceId == PodId);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_StagedChute_AtReentrySpeed_WaitsArmed_OpensOnceSlow_AndLands()
    {
        // 13 km, not 20 km: with the stored pressure profile (docs/16 §5.5, plan 146) the air at 20 km is ~4x thinner than
        // the old scale-height placeholder gave, thin enough that the canopy is safe to open at once. 13 km restores
        // the regime this test is about: fast, dense enough to burn the canopy, so it must wait.
        var s = FallingSession(13000, 1400, out var dir);
        Assert.NotNull(s);
        try
        {
            Stage(s);
            var armedAt = s.ParachuteStates![ChuteId].Phase;
            Assert.Equal(ParachutePhase.Armed, armedAt);
            Assert.Contains(ChuteId, s.ChutesWaitingForSafeOpen);

            var openedAfter = -1.0;
            var speedAtOpen = 0.0;
            var sawBurn = false;
            for (var i = 0; i < 40000 && !s.IsLanded && !s.IsCrashed; i++)
            {
                s.Step(0.02);
                if (openedAfter < 0 && s.ParachuteStates![ChuteId].IsOpen)
                {
                    openedAfter = i * 0.02;
                    s.TryPrimaryPhys(out var p, out var body);
                    speedAtOpen = (p.Velocity - BodyFixedFrame.SurfaceVelocity(p.Position, body.RotationPeriod)).Magnitude;
                    Assert.DoesNotContain(ChuteId, s.ChutesWaitingForSafeOpen);
                }
                if (s.LastOverheat is { } o && o.Message.EndsWith(" canopy burned"))
                    sawBurn = true;
            }
            _out.WriteLine($"opened after {openedAfter:F1} s at {speedAtOpen:F0} m/s; landed {s.IsLanded}; crashed {s.IsCrashed}");
            Assert.True(openedAfter > 1.0, "it opened at once");
            Assert.True(speedAtOpen < 1000, $"opened at {speedAtOpen} m/s");
            Assert.False(sawBurn);
            Assert.True(s.IsLanded && !s.IsCrashed, "did not land");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_ManualDeploy_AtReentrySpeed_OpensAtOnce_AndBurns()
    {
        // Plan 578: 13 km at 1,800 m/s (was 20 km at 2,000). With Physics.cfg's convective law (fitted to a re-entry reading) the air at
        // 20 km heats a deployed canopy about 9 times less than the old stand-in law did, too little to burn it within the loop's 30 s.
        // Plan 172 (was 1400 m/s at 20 km): the pod's Cd-1 body drag now sheds speed before the canopy opens; the canopy's own burn is
        // Session_CanopyAboveItsLimit_IsCutWithAMessage_AndThePartStays.
        var s = FallingSession(13000, 1800, out var dir);
        Assert.NotNull(s);
        try
        {
            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionParachuteDeploy));
            var burnt = -1.0;
            var opened = false;
            for (var i = 0; i < 1500 && burnt < 0; i++)
            {
                s.Step(0.02);
                opened |= s.ParachuteStates![ChuteId].IsOpen;
                if (s.ParachuteStates![ChuteId].Phase == ParachutePhase.Cut)
                    burnt = i * 0.02;
            }
            _out.WriteLine($"cut after {burnt:F2} s; message: {s.LastOverheat?.Message}; crashed {s.IsCrashed}");
            // The manual deploy acts at once (no waiting for a safe open); the chute is destroyed in that same step, so it is never seen open.
            Assert.True(burnt >= 0 && burnt < 0.5, "never cut at once");
            // Plan 693: at 1,800 m/s the air load is far past the canopy's limit, so the chute is destroyed by aero forces and heat before its own heating burns it.
            Assert.Equal(ParachuteSafety.DestroyedMessage, s.LastOverheat!.Value.Message);
            Assert.Empty(s.ChutesWaitingForSafeOpen);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_StagedChute_ForcedByHandWhileWaiting_OpensAtOnce()
    {
        var s = FallingSession(13000, 1400, out var dir); // 13 km: see the note on the test above
        Assert.NotNull(s);
        try
        {
            Stage(s);
            for (var i = 0; i < 5; i++)
                s.Step(0.02);
            Assert.Contains(ChuteId, s.ChutesWaitingForSafeOpen);
            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, ChuteId, DemoFreePlaySession.ActionParachuteDeploy));
            s.Step(0.02);
            Assert.True(s.ParachuteStates![ChuteId].IsOpen || s.ParachuteStates![ChuteId].Phase == ParachutePhase.Cut);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData(584.9, true)]
    [InlineData(585.1, false)]
    [InlineData(1600.0, false)]
    public void SafeOpen_IsRecoveryBelowNinetyPercentOfTheLimit(double recovery, bool safe) =>
        Assert.Equal(safe, CanopyThermalModel.IsSafeToOpen(recovery, Mk16));

    [Fact]
    public void ParachuteState_ArmedAndUnsafe_StaysArmed_UnlessForced()
    {
        var module = Mk16;
        var armed = new ParachuteState(ParachutePhase.Armed);
        var waits = ParachuteState.Step(armed, module, true, 1.0, 5000, false, 300, 0.1, safeToOpen: false);
        Assert.Equal(ParachutePhase.Armed, waits.Phase);
        var forced = ParachuteState.Step(armed with { Forced = true }, module, true, 1.0, 5000, false, 300, 0.1, safeToOpen: false);
        Assert.Equal(ParachutePhase.SemiDeploying, forced.Phase);
        var safe = ParachuteState.Step(armed, module, true, 1.0, 5000, false, 300, 0.1, safeToOpen: true);
        Assert.Equal(ParachutePhase.SemiDeploying, safe.Phase);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_CanopyBelowItsLimit_StaysOpen()
    {
        var s = FallingSession(8000, 100, out var dir);
        Assert.NotNull(s);
        try
        {
            Stage(s);
            for (var i = 0; i < 100; i++)
                s.Step(0.02);
            Assert.True(s.ParachuteStates![ChuteId].IsOpen);
            Assert.Null(s.LastOverheat);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
