// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 355: shared stock-plane fixture (Aeris 4A at altitude, gear up) for the handling measurements.</summary>
internal static class Plane355
{
    internal static readonly Lazy<Periapsis.Data.Scene.BodyElevationCatalog?> SharedElevation =
        new(() => Periapsis.Sim.Tests.SharedElevation.Get(Periapsis.Data.Tests.KspCorpus.InstallRoot!)); // plan 2218: the run's one catalogue, not a second copy

    internal static Quat FromTo(Vec3 a, Vec3 b)
    {
        a = a.Normalized; b = b.Normalized;
        var axis = Vec3.Cross(a, b);
        if (axis.SqrMagnitude < 1e-18) return Quat.Identity;
        return Quat.FromAxisAngle(axis.Normalized, System.Math.Acos(System.Math.Clamp(Vec3.Dot(a, b), -1.0, 1.0)));
    }

    internal static DemoFreePlaySession? Make()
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

    internal const bool GearUp = true;

    internal static void SetFuel(DemoFreePlaySession s, double f)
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

    /// <summary>Place like the harness's PlaceAtAngleOfAttack: prograde, wings level, then pitched nose-up by aoa.</summary>
    internal static void Place(DemoFreePlaySession s, double alt, double speed, double aoaDeg)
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


    /// <summary>Place as <see cref="Place"/>, then turn the craft about its control-frame up axis by betaDeg (the flow then meets it from the side).</summary>
    internal static void PlaceSideslip(DemoFreePlaySession s, double alt, double speed, double aoaDeg, double betaDeg)
    {
        Place(s, alt, speed, aoaDeg);
        var c = s.ControlAttitude;
        var up = c.Rotate(Vec3.UnitY);
        var turned = (Quat.FromAxisAngle(up, betaDeg * System.Math.PI / 180) * c * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude(turned);
    }
}
