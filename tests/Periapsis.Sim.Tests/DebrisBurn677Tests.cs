// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 677: a stage dropped with its engine lit keeps burning beside the controlled vessel (thrust, propellant, plume set), at the throttle it was
/// left at; a solid motor burns at full thrust whatever the throttle; a stage dropped at zero throttle with a liquid engine coasts.
/// </summary>
[Trait("Tier", "Install")]
public class DebrisBurn677Tests
{
    private readonly ITestOutputHelper _out;
    public DebrisBurn677Tests(ITestOutputHelper o) => _out = o;

    private static string Craft(string lowerStage) => """
        ship = burn677
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = Decoupler.1_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = Decoupler.1_2
        	pos = 0,-0.455,0
        	rot = 0,0,0,1
        	link = LOWER_3
        	attN = top,mk1pod_v2_1
        	istg = 0
        	dstg = 1
        	sqor = 0
        }
        """.Replace("link = LOWER_3", "link = " + (lowerStage == "srb" ? "solidBooster_v2_3" : "fuelTank_3"))
        + (lowerStage == "srb"
            ? """
        PART
        {
        	part = solidBooster_v2_3
        	pos = 0,-2.4,0
        	rot = 0,0,0,1
        	attN = node_stack_top,Decoupler.1_2
        	istg = 1
        	dstg = 1
        	sqor = 1
        }
        """
            : """
        PART
        {
        	part = fuelTank_3
        	pos = 0,-1.4,0
        	rot = 0,0,0,1
        	link = liquidEngine2_6
        	attN = top,Decoupler.1_2
        	istg = -1
        	dstg = 1
        	sqor = -1
        }
        PART
        {
        	part = liquidEngine2_6
        	pos = 0,-3.3,0
        	rot = 0,0,0,1
        	attN = top,fuelTank_3
        	istg = 1
        	dstg = 1
        	sqor = 1
        }
        """);

    private sealed record Result(double SpeedGain, double MassDrop, bool Burning, int Vessels, double PrimarySpeedGain);

    /// <summary>Lights the lower stage in vacuum at <paramref name="throttle"/>, drops it a second later, and flies the piece for <paramref name="seconds"/>.</summary>
    private Result Fly(string lowerStage, double throttle, double seconds, bool unlimited = false)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot!;
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var dir = Path.Combine(TestTemp.Root, "periapsis-burn677-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var craftPath = Path.Combine(dir, "t.craft");
            File.WriteAllText(craftPath, Craft(lowerStage));
            var session = DemoFreePlaySession.Create(
                bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"), bodiesConfigText: bodiesText, spawnOnPad: true,
                externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
                physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
                dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
            session.UnlimitedPropellant = unlimited;
            Assert.True(session.TryPrimaryPhys(out var phys, out var body));
            var up = phys.Position.Normalized;
            var pos = up * (body.EquatorialRadius!.Value + 300_000);
            var vel = BodyFixedFrame.SurfaceVelocity(pos, body.RotationPeriod) + up * 50.0;
            session.SetPrimaryPhysics(phys with { Position = pos, Velocity = vel });
            session.SpawnedOnPad = false;
            session.SetControls(session.CurrentControls with { Throttle = throttle, StageRequested = true });
            session.Step(0.02);
            session.SetControls(session.CurrentControls with { StageRequested = false });
            for (var i = 0; i < 50; i++)
                session.Step(0.02);
            session.SetControls(session.CurrentControls with { StageRequested = true });
            session.Step(0.02);
            session.SetControls(session.CurrentControls with { StageRequested = false });
            Assert.Equal(2, session.VesselCount);

            var piece = session.World.Vessels[1];
            var v0 = piece.Vessel.RelativeState(body.Mu).Velocity;
            var primary0 = session.World.Vessels[0].Vessel.RelativeState(body.Mu).Velocity;
            var m0 = piece.Inventory!.TotalMassKg;
            var burnedEver = false;
            for (var i = 0; i < (int)(seconds / 0.02); i++)
            {
                session.Step(0.02);
                if (session.VesselCount > 1 && session.BurningEnginesOfVessel(1) is { Count: > 0 })
                    burnedEver = true;
            }
            var end = session.World.Vessels[1];
            var v1 = end.Vessel.RelativeState(body.Mu).Velocity;
            var primary1 = session.World.Vessels[0].Vessel.RelativeState(body.Mu).Velocity;
            // The piece and the pod fall alike under gravity: the piece's speed over the pod's is what the engine gave.
            var gain = ((v1 - v0) - (primary1 - primary0)).Magnitude;
            return new Result(gain, m0 - end.Inventory!.TotalMassKg, burnedEver, session.VesselCount, (primary1 - primary0).Magnitude);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [InstallFact]
    public void A_dropped_liquid_stage_left_burning_thrusts_and_uses_its_propellant_and_one_left_at_zero_throttle_coasts_and_a_solid_motor_keeps_full_thrust()
    {
        Assert.NotNull(Periapsis.Data.Tests.KspCorpus.InstallRoot);
        var burning = Fly("liquid", 1.0, 3.0);
        var cold = Fly("liquid", 0.0, 3.0);
        _out.WriteLine($"throttle 1: gain {burning.SpeedGain:F2} m/s, propellant used {burning.MassDrop:F2} kg, plume set {burning.Burning}; throttle 0: gain {cold.SpeedGain:F3} m/s, used {cold.MassDrop:F3} kg");
        Assert.True(burning.Burning, "the dropped stage's engine shows as burning");
        Assert.True(burning.SpeedGain > 10.0, $"a burning stage gained {burning.SpeedGain:F2} m/s over the pod");
        Assert.True(burning.MassDrop > 5.0, $"propellant used {burning.MassDrop:F2} kg");
        Assert.False(cold.Burning);
        Assert.True(cold.SpeedGain < 1.0 && cold.MassDrop < 1e-6, $"a stage left at zero throttle gained {cold.SpeedGain:F3} m/s and used {cold.MassDrop:F3} kg");

        // A solid motor left burning keeps its full thrust whatever the throttle was.
        var solid = Fly("srb", 0.0, 3.0);
        _out.WriteLine($"solid motor at throttle 0: gain {solid.SpeedGain:F2} m/s, used {solid.MassDrop:F2} kg, plume set {solid.Burning}");
        Assert.True(solid.Burning);
        Assert.True(solid.SpeedGain > 10.0, $"gain {solid.SpeedGain:F2} m/s");
        Assert.True(solid.MassDrop > 5.0, $"used {solid.MassDrop:F2} kg");
    }

}
