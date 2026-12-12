// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1755: a <see cref="VesselLink"/> the flight holds between two craft (or a craft and an anchor) acts on the physics ticks after the vessels move.
/// Two craft in one orbit come from <c>TrySpawnOrbitalDockingPair</c> (about 40 m apart, inside the physics bubble, as <c>DockingTargetTests</c> uses).
/// </summary>
public class VesselLinkTests
{
    private static (DemoFreePlaySession Session, PartCatalogue Catalogue, System.Collections.Generic.IReadOnlyDictionary<string, double> Densities, string CraftPath)
        PairSession()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        var dir = Path.Combine(TestTemp.Root, "periapsis-link1755-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "link.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        Assert.True(session.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities));
        session.Step(0.05); // the pair is in the physics bubble from here on
        Assert.True(session.IsNearbyVesselInPhysics(1));
        return (session, catalogue, densities, craftPath);
    }

    private static double Separation(DemoFreePlaySession session, int a, int b)
    {
        Assert.True(session.TryVesselInertialPosition(a, out var pa));
        Assert.True(session.TryVesselInertialPosition(b, out var pb));
        return (pa - pb).Magnitude;
    }

    [Fact]
    public void Links_AreRefusedForTheSameCraftOrAMissingOne()
    {
        var (session, _, _, _) = PairSession();
        Assert.Null(session.LinkVessels(0, 0, TetherKind.Rope, 10));
        Assert.Null(session.LinkVessels(0, 7, TetherKind.Rope, 10));
        Assert.Null(session.LinkVesselToAnchor(9, Vec3.Zero, TetherKind.Rope, 10));
        Assert.Empty(session.VesselLinks);
    }

    [Fact]
    public void RopeBetweenTwoCraft_PastItsRestLength_HoldsTheSeparationEachTick()
    {
        var (session, _, _, _) = PairSession();
        var d0 = Separation(session, 0, 1);
        Assert.True(d0 > 30, $"the pair starts about 40 m apart, got {d0:F3} m");

        var link = session.LinkVessels(0, 1, TetherKind.Rope, 30);
        Assert.NotNull(link);
        Assert.Single(session.VesselLinks);

        for (var i = 0; i < 20; i++)
        {
            session.Step(0.05);
            Assert.Equal(2, session.World.Vessels.Count);
            // The rope acts once per tick after both craft moved: after the tick it is never longer than its rest length.
            Assert.True(Separation(session, 0, 1) <= 30 + 1e-6, $"tick {i}: separation {Separation(session, 0, 1):F6} m");
        }
    }

    [Fact]
    public void RigidLinkBetweenTwoCraft_HoldsItsLength_EvenUnderTheDockingPull()
    {
        var (session, _, _, _) = PairSession();
        var d0 = Separation(session, 0, 1);
        session.LinkVessels(0, 1, TetherKind.Rigid, d0);

        for (var i = 0; i < 20; i++)
        {
            session.Step(0.05);
            Assert.Equal(2, session.World.Vessels.Count);
            Assert.True(System.Math.Abs(Separation(session, 0, 1) - d0) < 1e-6,
                $"tick {i}: separation {Separation(session, 0, 1):F6} m against {d0:F6} m");
        }
    }

    [Fact]
    public void AnchoredRope_HoldsTheCraftWithinItsRestLengthOfThePoint()
    {
        var (session, _, _, _) = PairSession();
        // The anchor is in the physics frame (the body-relative position the physics states use), 60 m from the first craft; the rope is 20 m long, so
        // the craft is pulled to within 20 m of the point.
        Assert.True(session.TryPrimaryPhys(out var phys, out _));
        var anchor = phys.Position + new Vec3(60, 0, 0);
        session.LinkVesselToAnchor(0, anchor, TetherKind.Rope, 20);

        for (var i = 0; i < 10; i++)
        {
            session.Step(0.05);
            Assert.True(session.TryPrimaryPhys(out var now, out _));
            Assert.True((now.Position - anchor).Magnitude <= 20 + 1e-6, $"tick {i}: {(now.Position - anchor).Magnitude:F6} m from the anchor");
        }
    }

    [Fact]
    public void RemovedLink_IsNoLongerHeld()
    {
        var (session, _, _, _) = PairSession();
        var link = session.LinkVessels(0, 1, TetherKind.Rope, 30);
        Assert.NotNull(link);
        Assert.True(session.RemoveVesselLink(link!));
        Assert.Empty(session.VesselLinks);
        Assert.False(session.RemoveVesselLink(link!));
    }

    /// <summary>
    /// Plan 1812 (KAS cable at rest): a craft standing on the pad (its primary at rest is on rails, not in physics) and a second craft held on the
    /// ground 4 m away, joined by a rope whose rest length is 1 m shorter than that gap. The rope is taut, so it must pull the pad craft in until the
    /// gap is the rest length, and keep it there. Before plan 1812 nothing acted: the pad craft is on rails and the held craft is not in physics.
    /// </summary>
    [Fact]
    public void RopeFromAPadCraftToAHeldCraft_PullsTheStretchedGapToItsRestLength()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true);
        var pad = session.PadBodyFixedPosition;
        var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
        // Raised by the aft clearance, as the session raises its own pad craft (the same placement as the KAS winch test).
        var beside = (pad + east * 7.0).Normalized * (pad.Magnitude + session.AftClearance);
        var body = session.World.Bodies.First(b => b.Id == session.PadBodyId);
        var index = session.World.Vessels.Count;
        // Its rails orbit only names the body: a held vessel's place is its body-fixed point.
        var elements = new OrbitalElements((body.EquatorialRadius ?? 600_000) + 100_000, 0, 0, 0, 0, 0, 0, session.PadBodyId);
        session.World.AddVessel(new RailsVessel(session.PadBodyId, elements, 0, "Port"), new ResourceInventory(500));
        session.World.SetLandedBodyFixed(index, beside);
        session.Step(0.05);
        Assert.Equal(2, session.World.Vessels.Count);
        Assert.True(session.World.Vessels[index].LandedBodyFixed is not null);

        var gap0 = Separation(session, 0, index);
        Assert.True(gap0 > 6.5 && gap0 < 7.5, $"the held craft starts about 7 m from the pad craft, got {gap0:F3} m");
        // Clear of the two craft's own contact spheres (about 4 m here), so only the rope acts on the gap.
        session.LinkVessels(0, index, TetherKind.Rope, 5.5);

        for (var i = 0; i < 60; i++)
        {
            session.Step(0.05);
            Assert.Equal(2, session.World.Vessels.Count);
            Assert.True(session.World.Vessels[index].LandedBodyFixed is not null, "the held craft stays held");
        }
        var gap1 = Separation(session, 0, index);
        Assert.True(gap1 < gap0 - 0.5, $"the rope pulled the pad craft toward the held one: {gap0:F3} m to {gap1:F3} m");
        Assert.True(gap1 <= 5.5 + 0.02, $"the gap is held at the rope's rest length: {gap1:F3} m");
    }

    /// <summary>
    /// Plan 1760: two craft in one flight session, linked by their pids through the link service a provider holds (the handle it is given back). The
    /// rope holds them to the distance they had when linked, and the handle removes the link once.
    /// </summary>
    [Fact]
    public void ServiceLinkByPid_HoldsTwoCraftOfOneSession_AndTheHandleRemovesIt()
    {
        var (session, _, _, _) = PairSession();
        var pidA = session.World.Vessels[0].Pid!;
        var pidB = session.World.Vessels[1].Pid!;
        IExternalVesselLinks service = session;

        Assert.Null(service.Link(pidA, "no-such-craft", TetherKind.Rope, 10));
        Assert.Null(service.Link(pidA, pidA, TetherKind.Rope, 10));
        var handle = service.Link(pidA, pidB, TetherKind.Rope, 0); // zero: the distance now, about 40 m
        Assert.True(handle.HasValue);
        Assert.Single(session.VesselLinks);
        var rest = session.VesselLinks[0].Tether.RestLength;
        Assert.True(rest > 30, $"the rest length is the distance the pair has now, got {rest:F3} m");

        for (var i = 0; i < 20; i++)
            session.Step(0.05);
        Assert.True(Separation(session, 0, 1) <= rest + 0.5, "a rope holds the pair to its rest length");

        Assert.True(service.Unlink(handle!.Value));
        Assert.Empty(session.VesselLinks);
        Assert.False(service.Unlink(handle.Value));
    }

    [Fact]
    public void PidLinks_NameOnlyTheirOwnCraft_AndRemoveByPairInEitherOrder()
    {
        var (session, _, _, _) = PairSession();
        var pidA = session.World.Vessels[0].Pid!;
        var pidB = session.World.Vessels[1].Pid!;

        Assert.Null(session.LinkVessels("missing", pidB, TetherKind.Rigid, 5));
        Assert.NotNull(session.LinkVessels(pidA, pidB, TetherKind.Rigid, 5));
        Assert.True(session.RemoveVesselLink(pidB, pidA));
        Assert.Empty(session.VesselLinks);
        Assert.False(session.RemoveVesselLink(pidA, pidB));
    }

    /// <summary>
    /// Plan 2310: a linked craft's spin inertia follows its mass now, not the mass it had when the angular limits were set. The second craft's parts are
    /// replaced with twice the mass (a new list, as the flight makes one when a mass changes); its inertia doubles, and the link reads the new one.
    /// </summary>
    [Fact]
    public void LinkInertia_follows_the_linked_craft_mass_after_it_changes()
    {
        var (session, _, _, _) = PairSession();
        var pidA = session.World.Vessels[0].Pid!;
        var pidB = session.World.Vessels[1].Pid!;
        IExternalVesselLinks service = session;
        var handle = service.Link(pidA, pidB, TetherKind.Rigid, 0);
        Assert.True(handle.HasValue);
        service.SetLinkAngular(handle!.Value, double.PositiveInfinity, new[] { (1.0, 0.0, 0.0) });
        Assert.NotNull(session.VesselLinks[0].Angular);

        var before = session.LinkInertiaOf(1);
        Assert.True(before > 0, "the linked craft has no inertia to follow");
        var heavier = session.World.Vessels[1].AssemblyParts!
            .Select(part => part with { MassKg = part.MassKg * 2 })
            .ToList();
        session.World.ReplaceAssemblyParts(1, heavier);
        var after = session.LinkInertiaOf(1);
        Assert.True(System.Math.Abs(after / before - 2.0) < 1e-6, $"inertia went from {before} to {after} kg m² when the mass doubled");

        session.Step(0.05); // the link still acts on the new inertia (no exception, the link still held)
        Assert.Single(session.VesselLinks);
    }
}
