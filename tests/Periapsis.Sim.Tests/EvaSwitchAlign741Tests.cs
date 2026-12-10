// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 741: switching control to a person who is already outside turns them to the camera.</summary>
public class EvaSwitchAlign741Tests
{
    private static int PersonIndex(DemoFreePlaySession s) => s.World.Vessels.ToList().FindIndex(v => v.Kind == VesselKind.Eva);

    private static int CraftIndex(DemoFreePlaySession s) => s.World.Vessels.ToList().FindIndex(v => v.Kind == VesselKind.Craft);

    [Theory]
    [InlineData(0.0, 1.0, 0.0)]
    [InlineData(0.7, -0.7, 0.1)]
    public void SwitchToPerson_OnTheGround_HeadingFollowsTheCamera_FeetStayDown(double cx, double cy, double cz)
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        session.EvaStartsOnLadder = false;
        session.EvaCameraForward = new Vec3(1, 0, 0);
        Assert.Null(session.GoEva(name));
        Assert.Null(session.SwitchControlTo(CraftIndex(session))); // back to the craft
        Assert.Equal(VesselKind.Craft, session.PrimaryKind);

        var cam = new Vec3(cx, cy, cz).Normalized;
        session.EvaCameraForward = cam;
        Assert.Null(session.SwitchControlTo(PersonIndex(session)));
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
        session.TryPrimaryPhys(out var phys, out _);
        var up = phys.Position.Normalized;
        var want = (cam - up * Vec3.Dot(cam, up)).Normalized;
        var att = session.EffectiveAttitude;
        Assert.InRange(Vec3.Dot(att.Rotate(Vec3.UnitZ), want), 1 - 1e-6, 1 + 1e-6);
        Assert.InRange(Vec3.Dot(att.Rotate(Vec3.UnitY), up), 1 - 1e-6, 1 + 1e-6);
    }

    [Fact]
    public void SwitchToPerson_WithNoCamera_KeepsTheirFacing()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        session.EvaStartsOnLadder = false;
        session.EvaCameraForward = null;
        Assert.Null(session.GoEva(name));
        var before = session.EffectiveAttitude.Rotate(Vec3.UnitZ);
        Assert.Null(session.SwitchControlTo(CraftIndex(session)));
        Assert.Null(session.SwitchControlTo(PersonIndex(session)));
        Assert.InRange(Vec3.Dot(session.EffectiveAttitude.Rotate(Vec3.UnitZ), before), 1 - 1e-6, 1 + 1e-6);
    }

    [Fact]
    public void SwitchToPersonOnRails_LikeARescueTarget_AlignsToo()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.True(session.DebugSetCircularOrbit(2, 100_000, out var message), message);
        for (var i = 0; i < 50; i++) session.Step(0.02);
        session.EvaStartsOnLadder = false;
        Assert.Null(session.GoEva(name));
        Assert.Null(session.SwitchControlTo(CraftIndex(session)));
        session.World.SetOnRails(PersonIndex(session), true); // a stranded person nobody has flown: only a record
        var camForward = new Vec3(-0.6, 0.3, 0.5).Normalized;
        var camUp = (new Vec3(0.2, 0.4, 1.0) - camForward * Vec3.Dot(new Vec3(0.2, 0.4, 1.0), camForward)).Normalized;
        session.EvaCameraForward = camForward;
        session.EvaCameraUp = camUp;
        Assert.Null(session.SwitchControlTo(PersonIndex(session)));
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
        var att = session.EffectiveAttitude;
        Assert.True(Vec3.Dot(att.Rotate(Vec3.UnitY), camUp) > System.Math.Cos(1 * System.Math.PI / 180.0));
        Assert.True(Vec3.Dot(att.Rotate(Vec3.UnitZ), camForward) > System.Math.Cos(1 * System.Math.PI / 180.0));

        // Off the rails again, in orbit: switching to the person turns them to the camera the same way.
        Assert.Null(session.SwitchControlTo(CraftIndex(session)));
        session.World.SetOnRails(PersonIndex(session), false);
        var otherForward = new Vec3(0.3, 0.8, 0.1).Normalized;
        var otherUp = (new Vec3(0.2, -0.1, 1.0) - otherForward * Vec3.Dot(new Vec3(0.2, -0.1, 1.0), otherForward)).Normalized;
        session.EvaCameraForward = otherForward;
        session.EvaCameraUp = otherUp;
        Assert.Null(session.SwitchControlTo(PersonIndex(session)));
        var again = session.EffectiveAttitude;
        Assert.True(Vec3.Dot(again.Rotate(Vec3.UnitY), otherUp) > System.Math.Cos(1 * System.Math.PI / 180.0));
        Assert.True(Vec3.Dot(again.Rotate(Vec3.UnitZ), otherForward) > System.Math.Cos(1 * System.Math.PI / 180.0));
    }

    private static (double Forward, double Up) AnglesToCamera(DemoFreePlaySession s, Vec3 camForward, Vec3 camUp)
    {
        var att = s.EffectiveAttitude;
        double Deg(Vec3 a, Vec3 b) => System.Math.Acos(System.Math.Clamp(Vec3.Dot(a, b), -1.0, 1.0)) * 180.0 / System.Math.PI;
        return (Deg(att.Rotate(Vec3.UnitZ), camForward), Deg(att.Rotate(Vec3.UnitY), camUp));
    }

    /// <summary>Plan 1545: the person ends up looking the way the camera looks (forward and up), after steps of play, from a normal pod and from a stranded rescue cabin.</summary>
    [Theory]
    [InlineData(false, StabilityHoldMode.Current)]
    [InlineData(true, StabilityHoldMode.Current)]
    [InlineData(true, StabilityHoldMode.Prograde)]
    [InlineData(true, StabilityHoldMode.RadialOut)]
    public void EvaFromAPodOrARescueCabin_IsAlignedWithTheCamera(bool rescueCabin, StabilityHoldMode holdBefore)
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        Assert.True(session.DebugSetCircularOrbit(2, 100_000, out var message), message);
        for (var i = 0; i < 50; i++) session.Step(0.02);
        session.EvaStartsOnLadder = false;
        session.SasRuleEnforced = false;
        var name = session.PrimaryCrew.Values.Single().Single();
        if (rescueCabin)
        {
            session.TechParts = Periapsis.Data.Parts.PartCatalogue.FromText("PART\n{\n\tname = test.pod\n\tmass = 1\n\tcost = 100\n\ttitle = Test Pod\n\tcategory = Pods\n\tCrewCapacity = 1\n}\n");
            Assert.NotNull(session.SpawnStrandedCabin("Cabin (stranded)", "test.pod", "Rescued Kerman", "Earth", 150_000));
            var cabin = session.World.Vessels.ToList().FindIndex(v => v.Vessel.Name == "Cabin (stranded)");
            Assert.True(cabin >= 0);
            session.StabilityHoldMode = holdBefore;
            Assert.Null(session.SwitchControlTo(cabin));
            name = "Rescued Kerman";
        }
        var camForward = new Vec3(0.3, 0.8, 0.1).Normalized;
        var camUp = (new Vec3(0.2, -0.1, 1.0) - camForward * Vec3.Dot(new Vec3(0.2, -0.1, 1.0), camForward)).Normalized;
        session.EvaCameraForward = camForward;
        session.EvaCameraUp = camUp;
        Assert.Null(session.GoEva(name));
        var (f0, u0) = AnglesToCamera(session, camForward, camUp);
        for (var i = 0; i < 60; i++) session.Step(0.02);
        var (f1, u1) = AnglesToCamera(session, camForward, camUp);
        Assert.True(f0 < 1.0 && u0 < 1.0, $"at the moment of stepping out: forward {f0:F2} deg, up {u0:F2} deg off the camera");
        Assert.True(f1 < 1.0 && u1 < 1.0, $"after 1.2 s: forward {f1:F2} deg, up {u1:F2} deg off the camera");
    }

}

