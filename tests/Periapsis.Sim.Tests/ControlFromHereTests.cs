// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1380: "Control from here". The control reference part is chosen by the player, saved with the vessel (the save's
/// <c>ref</c>), kept through a dock by the active vessel, and dropped when its part leaves. Undocking pushes the halves apart.
/// </summary>
public class ControlFromHereTests
{
    private const int BodyId = 2;
    private const double Mu = 3.5316e12;
    private static readonly Quat FaceBack = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI);
    private static readonly Quat QuarterTurnX = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2);

    private const string Parts = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
            MODULE
            {
                name = ModuleCommand
            }
        }
        PART
        {
            name = test.hub
            title = Test Hub
            category = Structural
            mass = 0.8
        }
        PART
        {
            name = test.dockingPort
            title = Test Port
            category = Coupling
            mass = 0.05
            MODULE
            {
                name = ModuleDockingNode
            }
        }
        """;

    private const string BodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    // The catalogue's keys use underscores; the fixtures' part names are dotted, as the other dock tests'.
    private static readonly IReadOnlyDictionary<string, PartDefinition> Catalogue =
        PartCatalogue.FromText(Parts).ByName.ToDictionary(kv => kv.Key.Replace('_', '.'), kv => kv.Value, StringComparer.Ordinal);

    private static CraftAssemblyPart Part(string id, string name, double y, string? parent, Quat? rot = null) =>
        new(id, name, new Pose(new Vec3(0, y, 0), rot ?? Quat.Identity), 1.0, ParentInstanceId: parent);

    private static SimWorld MakeWorld() =>
        new(new[] { new BodyRecord(BodyId, Mu, 1e12, null, 600_000) }, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });

    private static void Add(SimWorld w, string name, Vec3 pos, CraftAssemblyPart[] parts, Quat att)
    {
        var vel = new Vec3(0, System.Math.Sqrt(Mu / 700_000.0), 0);
        var el = TwoBody.ElementsFromState(Mu, new StateVector(pos, vel), 0, BodyId);
        w.AddVessel(new RailsVessel(BodyId, el, 0, name), partNames: parts.Select(p => p.PartName).ToList(),
            assemblyParts: parts, attitude: att);
    }

    private static readonly Vec3 PosA = new(700_000, 0, 0);

    /// <summary>Host with a pod and a port, target with a pod and a port facing it.</summary>
    private static SimWorld Pair(out CraftAssemblyPart[] host, out CraftAssemblyPart[] target, bool hostHasPod = true)
    {
        host = hostHasPod
            ? new[] { Part("a.pod", "test.pod", 0, null), Part("a.port", "test.dockingPort", 1, "a.pod") }
            : new[] { Part("a.hub", "test.hub", 0, null), Part("a.port", "test.dockingPort", 1, "a.hub") };
        target = new[] { Part("b.pod", "test.pod", 0, null), Part("b.port", "test.dockingPort", 1, "b.pod") };
        var w = MakeWorld();
        Add(w, "Alpha", PosA, host, Quat.Identity);
        Add(w, "Beta", PosA + new Vec3(0, 0, 2), target, FaceBack);
        return w;
    }

    private static void Dock(SimWorld w)
    {
        var r = w.TryDock(0, 1, maxDistance: 20, maxRelSpeed: 100);
        Assert.True(r.Success, r.Reason);
    }

    [Fact]
    public void Frame_FollowsTheChosenPart_NotTheFirstCommandPart_and_a_chosen_port_points_along_the_docking_axis()
    {
        var parts = new[]
        {
            Part("pod1", "test.pod", 0, null),
            Part("pod2", "test.pod", 1, "pod1", QuarterTurnX),
        };
        var first = ControlFrames.Compute(parts, Catalogue);
        Assert.True(ControlFrames.IsIdentity(first));

        var chosen = ControlFrames.Compute(parts, Catalogue, "pod2");
        Assert.False(ControlFrames.IsIdentity(chosen));
        var forward = CraftAssembly.PartAxisToBody(QuarterTurnX, Vec3.UnitY);
        Assert.True(Vec3.Dot(chosen.Rotate(Vec3.UnitZ), forward) > 0.999);

        // An id that matches nothing falls back to the first command part.
        Assert.True(ControlFrames.IsIdentity(ControlFrames.Compute(parts, Catalogue, "nope")));

        // A chosen port points along the docking axis.
        var portParts = new[]
        {
            Part("pod", "test.pod", 0, null),
            Part("port", "test.dockingPort", 1, "pod", QuarterTurnX),
        };
        var frame = ControlFrames.Compute(portParts, Catalogue, "port");
        var axis = DockingMagnet.PortsOn(portParts).Single().BodyOut;
        Assert.True(Vec3.Dot(frame.Rotate(Vec3.UnitZ), axis) > 0.999);
    }

    [Fact]
    public void Dock_WithoutAChoice_LetsTheDockedCraftsPodTakeOver_ThenTheChoiceKeepsTheStation()
    {
        // The reported bug: a station without a command part in its list. The visitor's pod, merged in after it, became the reference.
        var w = Pair(out _, out _, hostHasPod: false);
        Dock(w);
        var merged = w.Vessels[0].AssemblyParts!;
        var overridden = ControlFrames.Compute(merged, Catalogue, w.Vessels[0].ControlPartId);
        Assert.False(ControlFrames.IsIdentity(overridden), "the visitor's pod points the other way: " + overridden + " idx " + ControlFrames.ResolveIndex(merged, Catalogue, null) + " " + string.Join("; ", merged.Select(p => p.PartInstanceId + " " + p.LocalPose.Position + " " + p.LocalPose.Rotation)));

        var w2 = Pair(out _, out _, hostHasPod: false);
        w2.SetControlPart(0, "a.port");
        w2.SetControlPart(1, "b.pod"); // the target's choice is ignored: the active vessel's choice is kept
        Dock(w2);
        Assert.Equal("a.port", w2.Vessels[0].ControlPartId);
        var kept = ControlFrames.Compute(w2.Vessels[0].AssemblyParts!, Catalogue, w2.Vessels[0].ControlPartId);
        Assert.True(ControlFrames.IsIdentity(kept) || Vec3.Dot(kept.Rotate(Vec3.UnitZ), Vec3.UnitZ) > 0.999);
    }

    [Fact]
    public void Choice_SurvivesSaveAndReload_AsTheRefKey()
    {
        var w = Pair(out _, out _);
        w.SetControlPart(0, "a.port");
        var text = w.ToFlightSaveText();
        Assert.Contains("ref = a.port", text.Replace("\r", ""));
        var loaded = SimWorld.FromFlightSave(text, new[] { new BodyRecord(BodyId, Mu, 1e12, null, 600_000) },
            new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        Assert.Equal("a.port", loaded.Vessels[0].ControlPartId);
        Assert.Null(loaded.Vessels[1].ControlPartId);
    }

    [Fact]
    public void Undock_EachHalfFallsBackToItsOwnCommandPart_UnlessTheChoiceStayedWithIt()
    {
        var w = Pair(out _, out _);
        Dock(w);
        w.SetControlPart(0, "b.port");
        Assert.Equal("b.port", w.Vessels[0].ControlPartId);

        Assert.Equal(1, w.DecouplerSplit(0, new[] { "b.port" }, pieceNameByCutPartId: new Dictionary<string, string>()));
        Assert.Equal(2, w.Vessels.Count);
        Assert.Null(w.Vessels[0].ControlPartId); // the host half: its own pod again
        Assert.Contains(w.Vessels[0].AssemblyParts!, p => p.PartInstanceId == "a.pod");
        Assert.Equal("b.port", w.Vessels[1].ControlPartId); // the choice left with its part
    }

    [Fact]
    public void SetControlPart_OnAPartNotOnTheVessel_ClearsTheChoice()
    {
        var w = Pair(out _, out _);
        w.SetControlPart(0, "a.port");
        w.SetControlPart(0, "ghost");
        Assert.Null(w.Vessels[0].ControlPartId);
    }

    private static DemoFreePlaySession Session(string craftText)
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-1380-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "c.craft");
        File.WriteAllText(craftPath, craftText);
        return DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: BodyText,
            spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    private const string SidePortCraft = """
        ship = Control Test
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.dockingPort_2
        }
        PART
        {
            part = test.dockingPort_2
            pos = 0,1,0
            rot = 0.7071068,0,0,0.7071068
        }
        """;

    [Fact]
    public void Session_ControlFromHere_MovesTheNavballFrameToThePortAxis_AndGreysTheActiveEntry()
    {
        var s = Session(SidePortCraft);
        const string pod = "test.pod_1", port = "test.dockingPort_2";
        Assert.Equal(pod, s.ControlPartId);
        Assert.True(ControlFrames.IsIdentity(s.ControlFrame));
        var attitudeBefore = s.ControlAttitude;

        var podEntry = s.GetAvailableActions(0, pod).Single(a => a.ActionId == DemoFreePlaySession.ActionControlFromHere);
        Assert.False(podEntry.Enabled);
        var portEntry = s.GetAvailableActions(0, port).Single(a => a.ActionId == DemoFreePlaySession.ActionControlFromHere);
        Assert.True(portEntry.Enabled);

        Assert.Null(s.ExecuteAction(0, port, DemoFreePlaySession.ActionControlFromHere));
        Assert.Equal(port, s.ControlPartId);
        Assert.False(ControlFrames.IsIdentity(s.ControlFrame));

        var axis = DockingMagnet.PortsOn(s.World.Vessels[0].AssemblyParts).Single().BodyOut;
        Assert.True(Vec3.Dot(s.ControlFrame.Rotate(Vec3.UnitZ), axis) > 0.999);
        // The navball and the hold read the same attitude: it is the body attitude turned by the new frame.
        Assert.True(Vec3.Dot(s.ControlAttitude.Rotate(Vec3.UnitZ), s.EffectiveAttitude.Rotate(axis)) > 0.999);
        Assert.NotEqual(attitudeBefore.Rotate(Vec3.UnitZ).X + attitudeBefore.Rotate(Vec3.UnitZ).Y + attitudeBefore.Rotate(Vec3.UnitZ).Z,
            s.ControlAttitude.Rotate(Vec3.UnitZ).X + s.ControlAttitude.Rotate(Vec3.UnitZ).Y + s.ControlAttitude.Rotate(Vec3.UnitZ).Z, 6);

        Assert.False(s.GetAvailableActions(0, port).Single(a => a.ActionId == DemoFreePlaySession.ActionControlFromHere).Enabled);
        Assert.True(s.GetAvailableActions(0, pod).Single(a => a.ActionId == DemoFreePlaySession.ActionControlFromHere).Enabled);
    }

    private const string StackCraft = """
        ship = Undock Test
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.dockingPort_2
        }
        PART
        {
            part = test.dockingPort_2
            pos = 0,1,0
            rot = 0,0,0,1
        }
        """;

    [Fact]
    public void Session_UndockHere_PushesTheHalvesApartAlongThePortAxis_ConservingMomentum()
    {
        var s = Session(StackCraft);
        var a = s.World.Vessels[0];
        var attA = a.Attitude ?? Quat.Identity;
        var stateA = a.Vessel.RelativeState(Mu);
        var portA = DockingMagnet.PortsOn(a.AssemblyParts).Single();
        var partsB = new[]
        {
            new CraftAssemblyPart("b.pod", a.AssemblyParts!.First(p => !DockingMagnet.IsDockingPort(p.PartName)).PartName, new Pose(Vec3.Zero, Quat.Identity), 800),
            new CraftAssemblyPart("b.port", a.AssemblyParts!.First(p => DockingMagnet.IsDockingPort(p.PartName)).PartName, new Pose(new Vec3(0, 1, 0), Quat.Identity), 50, ParentInstanceId: "b.pod"),
        };
        var attB = attA * FaceBack;
        var posB = stateA.Position + attA.Rotate(portA.BodyPosition + portA.BodyOut * 0.5 + new Vec3(0, 0, 0.5));
        var elB = TwoBody.ElementsFromState(Mu, new StateVector(posB, stateA.Velocity), a.Vessel.UniversalTime, 2);
        s.World.AddVessel(new RailsVessel(2, elB, a.Vessel.UniversalTime, "Beta"),
            partNames: partsB.Select(p => p.PartName).ToList(), assemblyParts: partsB, attitude: attB);
        var r = s.World.TryDock(0, 1, 20, 100);
        Assert.True(r.Success, r.Reason);

        var before = s.World.Vessels[0];
        var massBefore = before.Inventory!.TotalMassKg;
        var momentumBefore = before.Vessel.RelativeState(Mu).Velocity * massBefore;
        var port = before.AssemblyParts!.Single(p => p.PartInstanceId.EndsWith("dockingPort_2")).PartInstanceId;

        var mergedAxis = DockingMagnet.PortsOn(before.AssemblyParts).First(p => p.PartInstanceId == port).BodyOut;
        var liveAttitude = s.EffectiveAttitude;
        Assert.Null(s.ExecuteAction(0, port, DemoFreePlaySession.ActionUndockHere));
        Assert.Equal(2, s.VesselCount);

        var v0 = s.World.Vessels[0];
        var v1 = s.World.Vessels[1];
        // The split shares the parent's mass by each piece's share of the part masses (the same rule the push uses).
        var share0 = v0.AssemblyParts!.Sum(p => p.MassKg ?? 0.0);
        var share1 = v1.AssemblyParts!.Sum(p => p.MassKg ?? 0.0);
        var m0 = massBefore * share0 / (share0 + share1);
        var m1 = massBefore * share1 / (share0 + share1);
        var vel0 = v0.Vessel.RelativeState(Mu).Velocity;
        var vel1 = v1.Vessel.RelativeState(Mu).Velocity;

        // Equal and opposite: the total momentum is what it was.
        var momentumAfter = vel0 * m0 + vel1 * m1;
        Assert.True((momentumAfter - momentumBefore).Magnitude < 1e-6 * momentumBefore.Magnitude, $"momentum changed: {momentumBefore} -> {momentumAfter}; m {massBefore} -> {m0} + {m1}; v {vel0} {vel1}");

        // The separation speed is the impulse over the reduced mass (default 0.1 kN for one second, [H]).
        var expected = DecouplerEjection.DefaultUndockImpulseNewtonSeconds * (1.0 / m0 + 1.0 / m1);
        var speed = (vel1 - vel0).Magnitude;
        Assert.True(speed > 0);
        Assert.InRange(speed, expected * 0.9, expected * 1.1);

        // Along the port's axis.
        var axis = liveAttitude.Rotate(mergedAxis);
        Assert.True(System.Math.Abs(Vec3.Dot((vel1 - vel0).Normalized, axis)) > 0.99);
    }
}
