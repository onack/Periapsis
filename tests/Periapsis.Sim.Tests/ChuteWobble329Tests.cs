// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1993: an install-tier theory that also needs the install's <c>PartDatabase.cfg</c>, the drag-cube cache the original game writes once it has
/// loaded its parts. A mod test copy may not have that file, so the case reports Skipped with the reason instead of failing on the missing file.
/// </summary>
public sealed class InstallCubeTheoryAttribute : TheoryAttribute
{
    public InstallCubeTheoryAttribute()
    {
        if (!Periapsis.Data.Tests.KspCorpus.Present)
            Skip = "no reference install found; set PERIAPSIS_KSP_INSTALL to the install root to run the install tier";
        else if (!File.Exists(Path.Combine(Periapsis.Data.Tests.KspCorpus.RealInstallRoot!, "PartDatabase.cfg")))
            Skip = "the install has no PartDatabase.cfg (the drag-cube cache the game writes); this install cannot run the chute wobble cases";
    }
}

/// <summary>Plan 329: a pod under one chute, dropped from 2.5 km and staged at once: how hard it wobbles when the canopy opens.</summary>
[Trait("Tier", "Install")]
public class ChuteWobble329Tests
{
    private readonly ITestOutputHelper _out;
    public ChuteWobble329Tests(ITestOutputHelper o) => _out = o;

    private const string CraftText = """
        ship = chute wobble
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
        	pos = 0,0.2,0
        	rot = 0,0,0,1
        	attN = node_stack_top,mk1pod_v2_1
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        """;

    public static (DemoFreePlaySession Session, string Dir) Build(string craftText)
    {
        // The stock-only view copies every top-level install file, PartDatabase.cfg included when the install has it (KspCorpus.StockView).
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var dir = Path.Combine(TestTemp.Root, "periapsis-wobble-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "wobble.craft");
        File.WriteAllText(craftPath, craftText);
        var session = DemoFreePlaySession.Create(
            bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"),
            bodiesConfigText: bodiesText,
            spawnOnPad: true,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
            dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        return (session, dir);
    }

    /// <summary>Drops the pod from 2.5 km (tilted, with a sideways speed), stages at once, returns the peak angular rate after the canopy starts to open and the last time above 0.1 rad/s.</summary>
    private const string KerbalXPodText = """
        ship = kx pod
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1-3pod_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = parachuteLarge_2
        	link = HeatShield2_3
        	attN = bottom,HeatShield2_3_0|-0.47924|0
        	attN = top,parachuteLarge_2_0|1.19319|0
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = parachuteLarge_2
        	pos = 0,1.19525528,0
        	rot = 0,0,0,1
        	attN = bottom,mk1-3pod_1
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        PART
        {
        	part = HeatShield2_3
        	pos = 0,-0.51324,0
        	rot = 0,0,0,1
        	attN = top,mk1-3pod_1
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        """;

    public (double Peak, double LastAbove, double LandingSpeed, string Trace) Drop(double tiltDegrees, double sideSpeed, bool print, double downSpeed = 0.0, bool assist = true, string? craft = null)
    {
        var (session, dir) = Build(craft ?? CraftText);
        try
        {
            for (var i = 0; i < 25; i++)
                session.Step(0.02);
            var body = session.World.Bodies.First(b => b.Id == session.PadBodyId);
            var mass = session.PrimaryPhysics!.Value.Mass;
            var pad = session.PadBodyFixedPosition;
            var high = pad.Normalized * (pad.Magnitude + 2500.0);
            var phys = CraftSpawn.SurfacePhysicsState(body, session.UniversalTime, mass, bodyFixedPosition: high);
            var up = phys.Position.Normalized;
            var side = Vec3.Cross(up, Vec3.UnitZ).Normalized;
            session.SetPrimaryPhysics(phys with { Velocity = phys.Velocity + side * sideSpeed - up * downSpeed });
            if (tiltDegrees != 0)
                session.SetPrimaryAttitude((Quat.FromAxisAngle(side, tiltDegrees * System.Math.PI / 180.0) * session.EffectiveAttitude).Normalized);
            session.StabilityAssistEnabled = assist;
                        session.SetControls(session.CurrentControls with { StageRequested = true });
            var ci = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            var peak = 0.0;
            var lastBig = 0.0;
            var speed = 0.0;
            for (var i = 0; i < 6000 && !session.IsLanded; i++)
            {
                session.Step(0.02);
                var t = (i + 1) * 0.02;
                var w = session.AngularVelocity.Magnitude;
                if (w > peak) peak = w;
                if (w > 0.5) lastBig = t;
                var hud = session.BuildFlightHudSnapshot();
                speed = hud?.SurfaceSpeedMetresPerSecond ?? 0;
                if (print && i % 25 == 0 && false)
                    sb.AppendLine(string.Format(ci, "t {0,6:F2}  w {1,7:F3} rad/s  speed {2,7:F1}  alt {3,7:F0}  chute {4} {5}", t, w, speed, hud?.RadarAltitudeMetres,
                        session.ParachuteStates!.Values.First().Phase, string.Join(" ", session.LastDragBreakdown.Select(b => $"[{b.PartName} F {b.CubeDragNewtons:F0} N tq {b.CubeTorque.Magnitude:F0} sq {b.SurfaceTorque.Magnitude:F0} lift {b.LiftNewtons:F0}]"))));
            }
            return (peak, lastBig, speed, sb.ToString());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// A pod falling roughly along its axis when the chute opens (the re-entry case: heat shield down, canopy up) swings once and settles. Measured 2026-10-17
    /// (plan 329): 10 degrees off at 150 m/s peaks at 0.6 rad/s and is under 0.1 rad/s after 0.9 s; 25 degrees peaks at 1.9 rad/s and settles in 1.3 s.
    /// </summary>
    [InstallCubeTheory]
    // Plan 541: 0.05 became 0.5. The loop runs to touchdown, and the pod now lands on the points of its drawn heat shield (a ring of rim points, not four box corners): 0.28 rad/s at the touch, the wobble this guards was 7-9 rad/s.
    [InlineData(0.0, 0.0, 150.0, 0.5, 0.5)]
    [InlineData(10.0, 0.0, 150.0, 1.0, 2.0)]
    [InlineData(25.0, 0.0, 150.0, 2.5, 3.0)]
    public void Aligned_deploy_swings_once_and_settles(double tilt, double side, double down, double maxPeak, double maxSettleSeconds)
    {
        var (peak, last, speed, _) = Drop(tilt, side, false, down);
        _out.WriteLine($"tilt {tilt}: peak {peak:F3} rad/s, last above 0.5 rad/s at {last:F1} s, touchdown {speed:F1} m/s");
        Assert.True(peak <= maxPeak, $"peak angular rate {peak:F3} rad/s over {maxPeak}");
        Assert.True(last <= maxSettleSeconds, $"still above 0.5 rad/s at {last:F1} s (limit {maxSettleSeconds})");
        Assert.InRange(speed, 4.5, 6.0);
    }

    /// <summary>The broadside cases of plan 329, asserted since plan 333.</summary>
    [InstallCubeTheory]
    [InlineData(90.0, 0.0, 0.0)]
    [InlineData(0.0, 60.0, 0.0)]
    public void Broadside_deploy_peaks_stay_low_and_settle(double tilt, double side, double down)
    {
        var (peak, last, speed, _) = Drop(tilt, side, false, down);
        _out.WriteLine($"tilt {tilt} side {side} down {down}: peak {peak:F3} rad/s, last above 0.5 rad/s at {last:F1} s, touchdown {speed:F1} m/s");
        // Plan 333: the canopy drags straight against the airflow and makes no body lift (the 50 kN m of lift from its side faces was the wobble).
        // Before: 7.8 to 9.3 rad/s, ringing 3 to 9 s.
        Assert.True(peak <= 3.5, $"peak angular rate {peak:F3} rad/s");
        Assert.True(last <= 6.0, $"still above 0.5 rad/s at {last:F1} s");
}
}
