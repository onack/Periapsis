// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 297: headless measurement of the stock Aeris 4A pitch moment against angle of attack. Corpus-guarded; prints a table.</summary>
public class AerisPitchTrim297Tests
{
    private readonly ITestOutputHelper _out;
    public AerisPitchTrim297Tests(ITestOutputHelper o) => _out = o;

    private static readonly Lazy<Periapsis.Data.Scene.BodyElevationCatalog?> SharedElevation =
        new(() => Periapsis.Data.Scene.BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    private static Quat FromTo(Vec3 a, Vec3 b)
    {
        a = a.Normalized; b = b.Normalized;
        var axis = Vec3.Cross(a, b);
        if (axis.SqrMagnitude < 1e-18) return Quat.Identity;
        return Quat.FromAxisAngle(axis.Normalized, System.Math.Acos(System.Math.Clamp(Vec3.Dot(a, b), -1.0, 1.0)));
    }

    private static DemoFreePlaySession? Make()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft");
        if (!File.Exists(craft)) return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = SharedElevation.Value, CraftPath = craft,
            RequestRunway = true, SpawnOnPad = true, AltitudeMetres = 100_000,
        });
        var s = r.Session;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        if (GearUp)
        {
            Place(s, 5800, 300, 0);
            s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, null!, DemoFreePlaySession.ActionToggleGear); // no part: the whole craft (ExecuteAction takes null for that)
            for (var i = 0; i < 60 * 8; i++) { Place(s, 5800, 300, 0); s.Step(1.0 / 60); }
        }
        return s;
    }

    private const bool GearUp = true;

    private static void SetFuel(DemoFreePlaySession s, double f)
    {
        var index = DemoFreePlaySession.PrimaryVesselIndex;
        var inv = s.World.Vessels[index].Inventory!;
        var tanks = new List<Periapsis.Sim.Resources.ResourceTank>(inv.Tanks);
        for (var i = 0; i < tanks.Count; i++)
        {
            var n = tanks[i].Definition.Name;
            if (n != "ElectricCharge" && n != "IntakeAir") tanks[i] = tanks[i].WithAmount(tanks[i].MaxAmount * f);
        }
        s.World.ReplaceInventory(index, inv.WithTanks(tanks));
        s.RefreshLiveMass(force: true);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Slope_by_fuel()
    {
        var s = Make();
        Assert.NotNull(s);
        s.CaptureDragBreakdown = true;
        var kInv = s.ControlFrame.Inverse;
        foreach (var fuel in new[] { 1.0, 0.5, 0.1 })
        {
            SetFuel(s, fuel);
            _out.WriteLine("fuel " + fuel + ": " + s.DescribeMassProperties().Split((char)10)[0]);
            foreach (var (alt, v) in new[] { (5800.0, 300.0), (5800.0, 1050.0) })
            {
                var m = new double[2];
                var aoas = new[] { -2.0, 2.0 };
                for (var k = 0; k < 2; k++)
                {
                    Place(s, alt, v, aoas[k]);
                    s.Step(0.02);
                    foreach (var p in s.LastDragBreakdown) m[k] += -kInv.Rotate(p.CubeTorque).X - kInv.Rotate(p.SurfaceTorque).X;
                }
                Assert.True((m[1] - m[0]) < 0, $"fuel {fuel}, {v} m/s: the pitch moment must fall with angle of attack (stable); slope {(m[1] - m[0]) / 4000:F2} kN.m/deg");
                _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "   {0} m/s: M(-2)={1:F0} M(+2)={2:F0} slope {3:F2} kN.m/deg  M(0)~{4:F1} kN.m", v, m[0], m[1], (m[1] - m[0]) / 4000, (m[0] + m[1]) / 2000));
            }
        }
    }

    /// <summary>Place like the harness's PlaceAtAngleOfAttack: prograde, wings level, then pitched nose-up by aoa.</summary>
    private static void Place(DemoFreePlaySession s, double alt, double speed, double aoaDeg)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var radius = body.EquatorialRadius!.Value;
        var theta = body.RotationAngleAt(s.UniversalTime);
        var here = Sim.Frames.BodyFixedFrame.FromInertial(phys.Position, theta);
        var up = here.Normalized;
        var north = (Vec3.UnitZ - up * Vec3.Dot(Vec3.UnitZ, up)).Normalized;
        var east = Vec3.Cross(north, up).Normalized;
        var vBf = east * speed;
        var position = Sim.Frames.BodyFixedFrame.ToInertial(up * (radius + alt), theta);
        var velocity = Sim.Frames.BodyFixedFrame.ToInertial(vBf, theta) + Sim.Frames.BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        s.SetPrimaryPhysics(new Sim.Physics.PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        var nose = vBf.Normalized;
        var aim = FromTo(Vec3.UnitZ, nose);
        var wantedTop = (up - nose * Vec3.Dot(up, nose)).Normalized;
        var top = aim.Rotate(Vec3.UnitY);
        var roll = System.Math.Atan2(Vec3.Dot(Vec3.Cross(top, wantedTop), nose), Vec3.Dot(top, wantedTop));
        aim = (Quat.FromAxisAngle(nose, roll) * aim).Normalized;
        var att = (aim * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude((Quat.FromAxisAngle(Vec3.UnitZ, theta) * att).Normalized);
        var c = s.ControlAttitude;
        var axis = Vec3.Cross(c.Rotate(Vec3.UnitZ), c.Rotate(Vec3.UnitY));
        var turned = (Quat.FromAxisAngle(axis.Normalized, aoaDeg * System.Math.PI / 180) * c * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude(turned);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Per_surface_lift_at_reference_case()
    {
        var s = Make();
        Assert.NotNull(s);
        s.CaptureDragBreakdown = true;
        var ci = CultureInfo.InvariantCulture;
        Place(s, 500, 160, 7);
        s.Step(0.02);
        // Reference lift per surface (OBS-2026-10-11 section 4.3, 160 m/s, AoA 7, 500 m): the sim must be within 5 %.
        var reference = new Dictionary<string, double>
        { ["deltaWing"] = 101_135, ["structuralWing"] = 49_700, ["R8winglet"] = 23_767, ["elevon2"] = 15_173, ["StandardCtrlSrf"] = 12_645 };
        foreach (var p in s.LastDragBreakdown.Where(q => reference.ContainsKey(q.PartName)))
            Assert.InRange(p.LiftNewtons / reference[p.PartName], 0.95, 1.05);
        foreach (var p in s.LastDragBreakdown.OrderByDescending(q => q.LiftNewtons).Take(14))
            _out.WriteLine(string.Format(ci, "  {0,-40} lift {1,8:F0} induced {2,7:F0} body {3,7:F0} |surf| {4,8:F0}",
                p.PartName + "/" + p.PartInstanceId, p.LiftNewtons, p.InducedDragNewtons, p.BodyLiftNewtons, p.SurfaceForce.Magnitude));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Free_flight_stick_neutral()
    {
        var s = Make();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = false;
        var ci = CultureInfo.InvariantCulture;
        foreach (var (fuel, aoa0) in new[] { (1.0, 0.0), (1.0, 3.0), (0.1, 3.0) })
        {
            SetFuel(s, fuel);
            Place(s, 5800, 300, aoa0);
            var line = $"fuel {fuel} start AoA {aoa0}, throttle 0, SAS off: AoA by second ";
            for (var step = 0; step < 60 * 12; step++)
            {
                s.SetControls(new FlightControls(0, s.CurrentControls.Attitude, 0, 0, 0));
                s.Step(1.0 / 60);
                if (step % 60 == 59)
                {
                    Assert.True(s.TryPrimaryPhys(out var ph, out var body));
                    var v = (ph.Velocity - Sim.Frames.BodyFixedFrame.SurfaceVelocity(ph.Position, body.RotationPeriod)).Normalized;
                    var c = s.ControlAttitude;
                    var aoa = System.Math.Atan2(-Vec3.Dot(v, c.Rotate(Vec3.UnitY)), Vec3.Dot(v, c.Rotate(Vec3.UnitZ))) * 180 / System.Math.PI;
                    line += string.Format(ci, "{0:F1} ", aoa);
                    Assert.True(System.Math.Abs(aoa) < 12, $"fuel {fuel}: hands off, the plane must not tumble; AoA {aoa:F1} at {step / 60 + 1} s");
                }
            }
            _out.WriteLine(line);
        }
    }

    [Fact]
    public void Mass_point_offset_moves_centre_of_mass_and_inertia()
    {
        // Two 1,000 kg parts 2 m apart on assembly Y; the second carries CoMOffset (0, 0, 0.5) in its own axes and is turned 90 degrees about Y,
        // which takes part +Z to assembly +X. By hand: its mass point is (0.5, 2, 0), the centre of mass (0.25, 1, 0).
        var rot = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2);
        var a = new Periapsis.Sim.Craft.CraftAssemblyPart("a", "x", new Pose(Vec3.Zero, Quat.Identity), 1000);
        var b = new Periapsis.Sim.Craft.CraftAssemblyPart("b", "x", new Pose(new Vec3(0, 2, 0), rot), 1000, CoMOffset: new Vec3(0, 0, 0.5));
        Assert.Equal(0.5, b.MassPoint.X, 9);
        Assert.Equal(2.0, b.MassPoint.Y, 9);
        Assert.Equal(0.0, b.MassPoint.Z, 9);
        var com = new Vec3(0.25, 1, 0);
        // I = sum m r^2 = 1000 (0.25^2 + 1) + 1000 (0.25^2 + 1) = 2125
        Assert.Equal(2125.0, MomentOfInertia.Compute(new[] { a, b }, com), 6);
    }

    [Fact]
    public void CoMOffset_survives_a_save_and_load()
    {
        var bodies = new List<Periapsis.Sim.Bodies.BodyRecord>
        {
            new(1, 3.5316e14, 1e18, null, 6.957e8),
            new(5, 3.2e12, 1e11, 1, 6.371e6),
        };
        var positions = new Dictionary<int, Vec3>();
        foreach (var b in bodies) positions[b.Id] = Vec3.Zero;
        var elements = new Periapsis.Sim.Orbit.OrbitalElements(250000, 0.1, 0.5, 0.3, 1.0, 1.5, 1000.0, 5);
        var parts = new List<Periapsis.Sim.Craft.CraftAssemblyPart>
        {
            new("pod_1", "test.pod", new Pose(Vec3.Zero, Quat.Identity), 800, Stage: 0),
            new("wing_1", "test.wing", new Pose(new Vec3(0, -1.5, 0.25), Quat.FromAxisAngle(Vec3.UnitY, 0.4)), 200, Stage: 0, CoMOffset: new Vec3(-1.2, 0.4, 0)),
        };
        var world = new Periapsis.Sim.World.World(bodies, positions, 1000.0);
        world.AddVessel(new Periapsis.Sim.Vessel.RailsVessel(5, elements, 1000.0, "Plane"), null, new[] { "test.pod", "test.wing" }, "ORBITING", parts,
            Quat.Identity, onRails: true);
        var loaded = Periapsis.Sim.World.World.FromFlightSave(world.ToFlightSaveText(), bodies);
        var back = loaded.Vessels[0].AssemblyParts!;
        Assert.Null(back[0].CoMOffset);
        Assert.NotNull(back[1].CoMOffset);
        Assert.Equal(-1.2, back[1].CoMOffset!.Value.X, 6);
        Assert.Equal(0.4, back[1].CoMOffset!.Value.Y, 6);
        Assert.Equal(parts[1].MassPoint.X, back[1].MassPoint.X, 6);
        Assert.Equal(parts[1].MassPoint.Z, back[1].MassPoint.Z, 6);
    }
}
