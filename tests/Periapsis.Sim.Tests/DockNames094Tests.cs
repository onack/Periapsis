// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 094 milestone 1: docking records which vessel each joined port arrived with, and undocking
/// (a decoupler-style split with piece names) gives each piece its own name back.
/// </summary>
public class DockNames094Tests
{
    private const int BodyId = 2;
    private const double Mu = 1e14;
    private static readonly Quat FaceBack = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI);

    private static BodyRecord[] Bodies => new[] { new BodyRecord(BodyId, 1e14, 1e12, null, 600_000) };

    private static SimWorld MakeWorld() =>
        new(Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });

    private static CraftAssemblyPart Part(string id, string name, double y, string? parent, Quat? rot = null) =>
        new(id, name, new Pose(new Vec3(0, y, 0), rot ?? Quat.Identity), 1.0, ParentInstanceId: parent);

    /// <summary>Host stack: pod at 0, port at y=1 (optionally hung under a decoupler at y=0.5).</summary>
    private static CraftAssemblyPart[] HostStack(string p, bool withDecoupler = false) => withDecoupler
        ? new[]
        {
            Part(p + ".pod", "test.pod", 0, null),
            Part(p + ".dec", "test.decoupler", 0.5, p + ".pod"),
            Part(p + ".port", "test.dockingPort", 1, p + ".dec"),
        }
        : new[]
        {
            Part(p + ".pod", "test.pod", 0, null),
            Part(p + ".port", "test.dockingPort", 1, p + ".pod"),
        };

    /// <summary>Two-port stack: a port at each end of a pod.</summary>
    private static CraftAssemblyPart[] TwoPortStack(string p) => new[]
    {
        Part(p + ".pod", "test.pod", 0, null),
        Part(p + ".portA", "test.dockingPort", 1, p + ".pod"),
        Part(p + ".portC", "test.dockingPort", -1, p + ".pod", Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI)),
    };

    private static RailsVessel Rails(string name, Vec3 pos)
    {
        var vel = new Vec3(0, System.Math.Sqrt(Mu / 700_000.0), 0);
        var el = TwoBody.ElementsFromState(Mu, new StateVector(pos, vel), 0, BodyId);
        return new RailsVessel(BodyId, el, 0, name);
    }

    private static readonly Vec3 PosA = new(700_000, 0, 0);

    private static void Add(SimWorld w, string name, Vec3 pos, CraftAssemblyPart[] parts, Quat att) =>
        w.AddVessel(Rails(name, pos), partNames: parts.Select(p => p.PartName).ToList(),
            assemblyParts: parts, attitude: att);

    private static void Dock(SimWorld w, int host, int target)
    {
        var r = w.TryDock(host, target, maxDistance: 20, maxRelSpeed: 100);
        Assert.True(r.Success, r.Reason);
    }

    /// <summary>The same cut <c>UndockAtPart</c> makes: the piece holding <paramref name="cutId"/> is named from its record.</summary>
    private static int Undock(SimWorld w, int index, string cutId)
    {
        var entry = w.Vessels[index];
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (entry.DockedNames is { } d && d.TryGetValue(cutId, out var n))
            names[cutId] = n;
        return w.DecouplerSplit(index, new[] { cutId }, pieceNameByCutPartId: names);
    }

    private static SimWorld DockedAB(string nameA = "Alpha", string nameB = "Beta", bool decoupler = false)
    {
        var w = MakeWorld();
        Add(w, nameA, PosA, HostStack("a", decoupler), Quat.Identity);
        Add(w, nameB, PosA + new Vec3(0, 0, 2), HostStack("b"), FaceBack);
        Dock(w, 0, 1);
        Assert.Single(w.Vessels);
        return w;
    }

    [Fact]
    public void Undock_AtTheCapturedPort_RestoresBothNames_and_dock_records_the_name_each_port_arrived_with()
    {
        var w = DockedAB();
        var names = w.Vessels[0].DockedNames;
        Assert.NotNull(names);
        Assert.Equal("Alpha", names!["a.port"]);
        Assert.Equal("Beta", names["b.port"]);
        Assert.Equal(2, names.Count);

        Assert.Equal(1, Undock(w, 0, "b.port"));
        Assert.Equal(2, w.Vessels.Count);
        Assert.Equal("Alpha", w.Vessels[0].Vessel.Name);
        Assert.Equal("Beta", w.Vessels[1].Vessel.Name);
        Assert.Contains(w.Vessels[1].AssemblyParts!, p => p.PartInstanceId == "b.pod");
        Assert.Null(w.Vessels[0].DockedNames);
        Assert.Null(w.Vessels[1].DockedNames);
    }

    [Fact]
    public void Nested_DockThenUndock_EachPieceGetsItsOwnName()
    {
        var w = MakeWorld();
        Add(w, "Alpha", PosA, HostStack("a"), Quat.Identity);
        Add(w, "Beta", PosA + new Vec3(0, 0, 2), TwoPortStack("b"), FaceBack);
        Dock(w, 0, 1);
        Assert.Equal("b.portA", w.Vessels[0].AssemblyParts!.Single(p => p.PartInstanceId == "b.portA").PartInstanceId);

        // Gamma arrives at Beta's far port: place it 0.5 m beyond that port, facing it.
        var merged = w.Vessels[0];
        var attitude = merged.Attitude ?? Quat.Identity;
        var comWorld = merged.Vessel.RelativeState(Mu).Position;
        var portC = DockingMagnet.PortsOn(merged.AssemblyParts).Single(p => p.PartInstanceId == "b.portC");
        var portCWorld = comWorld + attitude.Rotate(portC.BodyPosition);
        var outC = attitude.Rotate(portC.BodyOut);
        // Gamma's port sits 0.5 m along its CoM's +Z (identity pose, mirrored), facing back at Beta.
        var gammaCom = portCWorld + outC * 0.5 - (attitude * FaceBack).Rotate(new Vec3(0, 0, 0.5));
        Add(w, "Gamma", gammaCom, HostStack("c"), attitude * FaceBack);
        Dock(w, 0, 1);
        Assert.Single(w.Vessels);
        Assert.Equal("Gamma", w.Vessels[0].DockedNames!["c.port"]);
        Assert.Equal("Alpha", w.Vessels[0].DockedNames!["a.port"]);
        Assert.Equal("Beta", w.Vessels[0].DockedNames!["b.portA"]);

        // Undock Gamma first, then Beta.
        Assert.Equal(1, Undock(w, 0, "c.port"));
        Assert.Equal("Alpha", w.Vessels[0].Vessel.Name);
        Assert.Equal("Gamma", w.Vessels[1].Vessel.Name);
        Assert.Contains(w.Vessels[0].AssemblyParts!, p => p.PartInstanceId == "b.portA");

        Assert.Equal(1, Undock(w, 0, "b.portA"));
        Assert.Equal(3, w.Vessels.Count);
        Assert.Equal("Alpha", w.Vessels[0].Vessel.Name);
        Assert.Equal("Beta", w.Vessels[2].Vessel.Name);
        Assert.Contains(w.Vessels[2].AssemblyParts!, p => p.PartInstanceId == "b.pod");
        Assert.All(w.Vessels, v => Assert.DoesNotContain("-debris", v.Vessel.Name));
    }

    [Fact]
    public void WithoutARecord_TheSplitOffPieceIsStillDebris()
    {
        // A vessel launched already docked: a port-to-port edge exists but nothing was recorded.
        var w = MakeWorld();
        var parts = new[]
        {
            Part("x.pod", "test.pod", 0, null),
            Part("x.port1", "test.dockingPort", 1, "x.pod"),
            Part("x.port2", "test.dockingPort", 2, "x.port1"),
            Part("x.tank", "test.tank", 3, "x.port2"),
        };
        Add(w, "Launched", PosA, parts, Quat.Identity);
        Assert.Null(w.Vessels[0].DockedNames);
        Assert.Equal(1, Undock(w, 0, "x.port2"));
        Assert.Equal("Launched", w.Vessels[0].Vessel.Name);
        Assert.Equal("Launched-debris", w.Vessels[1].Vessel.Name);
    }

    [Fact]
    public void ADecouplerSplit_KeepsEachRecordOnThePieceHoldingThatPort()
    {
        // Alpha's port hangs under its decoupler, so the docked pair leaves with the decoupler's subtree.
        var w = DockedAB(decoupler: true);
        Assert.Equal(1, w.DecouplerSplit(0, new[] { "a.dec" }));
        Assert.Equal(2, w.Vessels.Count);
        Assert.Null(w.Vessels[0].DockedNames);
        var leaving = w.Vessels[1];
        Assert.Equal("Alpha-debris", leaving.Vessel.Name);
        Assert.Equal("Alpha", leaving.DockedNames!["a.port"]);
        Assert.Equal("Beta", leaving.DockedNames["b.port"]);

        // The leaving piece can still be undocked afterwards, and the names come back.
        Assert.Equal(1, Undock(w, 1, "b.port"));
        Assert.Equal("Beta", w.Vessels[2].Vessel.Name);
    }

    [Fact]
    public void SaveLoad_WhileDocked_ThenUndock_RestoresTheNames()
    {
        // A name with a comma, an equals sign and a percent sign must round-trip.
        var w = DockedAB(nameB: "Probe, v=2 at 100%");
        var loaded = SimWorld.FromFlightSave(w.ToFlightSaveText(), Bodies,
            new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });

        Assert.Single(loaded.Vessels);
        Assert.Equal("Probe, v=2 at 100%", loaded.Vessels[0].DockedNames!["b.port"]);
        Assert.Equal("Alpha", loaded.Vessels[0].DockedNames!["a.port"]);

        Assert.Equal(1, Undock(loaded, 0, "b.port"));
        Assert.Equal("Alpha", loaded.Vessels[0].Vessel.Name);
        Assert.Equal("Probe, v=2 at 100%", loaded.Vessels[1].Vessel.Name);
    }

    [Fact]
    public void Codec_RoundTripsAwkwardNames_AndIgnoresGarbage()
    {
        var map = new Dictionary<string, string>
        {
            ["p#dock"] = "a,b=c%2C\nd",
            ["q"] = "plain name-1",
        };
        var parsed = DockedNamesCodec.Parse(DockedNamesCodec.Format(map))!;
        Assert.Equal(2, parsed.Count);
        Assert.Equal("a,b=c%2C\nd", parsed["p#dock"]);
        Assert.Equal("plain name-1", parsed["q"]);
        Assert.Null(DockedNamesCodec.Parse(""));
        Assert.Null(DockedNamesCodec.Parse(null));
        Assert.Equal("100%", DockedNamesCodec.Parse("p=100%")!["p"]);
    }

    private const string SessionBody = """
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

    internal const string SessionParts = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
        }
        PART
        {
            name = test.dockingPort
            title = Test Port
            category = Coupling
            mass = 0.05
        }
        """;

    private const string SessionCraft = """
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
    public void Session_UndockHere_NamesTheLeavingPieceFromItsRecord()
    {
        var catalogue = PartCatalogue.FromText(SessionParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-094-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "undock.craft");
        File.WriteAllText(craftPath, SessionCraft);
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: SessionBody,
            spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());

        var a = s.World.Vessels[0];
        var hostName = a.Vessel.Name;
        var attA = a.Attitude ?? Quat.Identity;
        var mu = 3.5316e12;
        var stateA = a.Vessel.RelativeState(mu);
        var portA = DockingMagnet.PortsOn(a.AssemblyParts).Single();
        // Beta: pod + port (CoM at the mean, port arm 0.5 m), facing back, 0.5 m from Alpha's port.
        var attB = attA * FaceBack;
        var posB = stateA.Position + attA.Rotate(portA.BodyPosition + portA.BodyOut * 0.5 + new Vec3(0, 0, 0.5));
        var elB = TwoBody.ElementsFromState(mu, new StateVector(posB, stateA.Velocity), a.Vessel.UniversalTime, 2);
        var partsB = HostStack("b");
        s.World.AddVessel(new RailsVessel(2, elB, a.Vessel.UniversalTime, "Beta"),
            partNames: partsB.Select(p => p.PartName).ToList(), assemblyParts: partsB, attitude: attB);
        Dock(s.World, 0, 1);
        Assert.Equal("Beta", s.World.Vessels[0].DockedNames!["b.port"]);

        var hostPort = s.World.Vessels[0].AssemblyParts!.Single(p => p.PartInstanceId.EndsWith("dockingPort_2")).PartInstanceId;
        Assert.Null(s.ExecuteAction(0, hostPort, DemoFreePlaySession.ActionUndockHere));

        Assert.Equal(2, s.VesselCount);
        Assert.Equal(hostName, s.World.Vessels[0].Vessel.Name);
        Assert.Equal("Beta", s.World.Vessels[1].Vessel.Name);
    }

    /// <summary>The same craft with its port hung under the pod, pointing down (assembly -Y).</summary>
    private const string BottomPortCraft = """
        ship = Undock Test Bottom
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
            pos = 0,-1,0
            rot = 0,0,1,0
        }
        """;

    internal static DemoFreePlaySession NewSessionFixture(out string craftPath, string? craftText = null)
    {
        var catalogue = PartCatalogue.FromText(SessionParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-094p-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        craftPath = Path.Combine(dir, "dock.craft");
        File.WriteAllText(craftPath, craftText ?? SessionCraft);
        return DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: SessionBody,
            spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrbitPair_PortsFaceEachOther_SoTheDockJoinsThemAndUndockNamesTheTwoPieces(bool portOnBottom)
    {
        var craftText = portOnBottom ? BottomPortCraft : SessionCraft;
        var s = NewSessionFixture(out var craftPath, craftText);
        var catalogue = PartCatalogue.FromText(SessionParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        Assert.True(s.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities));
        Assert.Equal(1, s.TargetVesselIndex);

        // At spawn each craft's port points along the line to the other (within the merge's 60 degree gate).
        var w0 = s.World.Vessels[0];
        var w1 = s.World.Vessels[1];
        var mu = 3.5316e12;
        var line = (w1.Vessel.RelativeState(mu).Position - w0.Vessel.RelativeState(mu).Position).Normalized;
        var out0 = (w0.Attitude ?? Quat.Identity).Rotate(DockingMagnet.PortsOn(w0.AssemblyParts)[0].BodyOut);
        var out1 = (w1.Attitude ?? Quat.Identity).Rotate(DockingMagnet.PortsOn(w1.AssemblyParts)[0].BodyOut);
        Assert.True(Vec3.Dot(out0, line) > 0.95, "host port should face the target");
        Assert.True(Vec3.Dot(out1, line * -1.0) > 0.95, "target port should face the host");

        var docked = false;
        for (var i = 0; i < 3000 && !docked; i++)
        {
            s.Step(0.02);
            if (s.World.Vessels.Count == 1)
            {
                docked = true;
                break;
            }
            if (s.BuildFlightHudSnapshot() is { CanDock: true })
            {
                Assert.True(s.TryDockWithTarget(), s.LastDockFailureReason);
                docked = true;
            }
        }
        Assert.True(docked, "the pair never came inside the dock gate");
        // Plan 286: the target is gone, so the docking view (target velocity) is left.
        Assert.NotEqual(FlightViewMode.Docking, s.ViewMode);
        Assert.Single(s.World.Vessels);

        var parts = s.World.Vessels[0].AssemblyParts!;
        var joinedPort = parts.FirstOrDefault(p => DockingMagnet.IsDockingPort(p.PartName)
            && p.ParentInstanceId is { } par && parts.Any(q => q.PartInstanceId == par && DockingMagnet.IsDockingPort(q.PartName)));
        Assert.NotNull(joinedPort.PartInstanceId);

        Assert.Null(s.ExecuteAction(0, joinedPort.PartInstanceId, DemoFreePlaySession.ActionUndockHere));
        Assert.Equal(2, s.VesselCount);
        Assert.All(s.World.Vessels, v => Assert.DoesNotContain("-debris", v.Vessel.Name));
    }

    [Fact]
    public void OrbitPair_AfterAPadFlight_HoldsTheSeededAttitude_ThenDocksAndUndocks()
    {
        // Stability assist is on by default; some steps on the pad make it keep a hold-current attitude
        // (nose up). The orbital spawn must not inherit that hold, or the craft swings away from the target.
        var catalogue = PartCatalogue.FromText(SessionParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-094h-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "dock.craft");
        File.WriteAllText(craftPath, SessionCraft);
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: 0, bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
        s.SasRuleEnforced = false;
        Assert.True(s.StabilityAssistEnabled);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        Assert.NotNull(s.HoldAttitude);

        Assert.True(s.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities));
        Assert.Null(s.HoldAttitude);
        for (var i = 0; i < 500; i++)
            s.Step(0.02);

        // Body-frame direction to the target against the port's body-frame outward axis: within 5 degrees (inertial hold; the line itself turns ~1 degree in 10 s).
        var hud = s.BuildFlightHudSnapshot()!.Value;
        var portOut = DockingMagnet.PortsOn(s.World.Vessels[0].AssemblyParts)[0].BodyOut;
        Assert.True(hud.TargetDirectionBodyFrame.HasValue);
        var dot = Vec3.Dot(hud.TargetDirectionBodyFrame!.Value.Normalized, portOut);
        Assert.True(dot > System.Math.Cos(5.0 * System.Math.PI / 180.0), "port drifted off the target, cos=" + dot);

        var docked = false;
        for (var i = 0; i < 3000 && !docked; i++)
        {
            s.Step(0.02);
            if (s.World.Vessels.Count == 1)
                docked = true;
            else if (s.BuildFlightHudSnapshot() is { CanDock: true })
            {
                Assert.True(s.TryDockWithTarget(), s.LastDockFailureReason);
                docked = true;
            }
        }
        Assert.True(docked);
        var parts = s.World.Vessels[0].AssemblyParts!;
        var joined = parts.First(p => DockingMagnet.IsDockingPort(p.PartName)
            && p.ParentInstanceId is { } par && parts.Any(q => q.PartInstanceId == par && DockingMagnet.IsDockingPort(q.PartName)));
        Assert.Null(s.ExecuteAction(0, joined.PartInstanceId, DemoFreePlaySession.ActionUndockHere));
        Assert.Equal(2, s.VesselCount);
        Assert.All(s.World.Vessels, v => Assert.DoesNotContain("-debris", v.Vessel.Name));
    }

    private const string MassParts = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
        }
        PART
        {
            name = test.dockingPort
            title = Test Port
            category = Coupling
            mass = 0.05
        }
        PART
        {
            name = test.tank
            title = Test Tank
            category = FuelTank
            mass = 0.5
            RESOURCE
            {
                name = LiquidFuel
                amount = 100
                maxAmount = 100
            }
        }
        """;

    private const string MassCraft = """
        ship = Mass Test
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.dockingPort_2
            link = test.tank_3
        }
        PART
        {
            part = test.dockingPort_2
            pos = 0,1,0
            rot = 0,0,0,1
        }
        PART
        {
            part = test.tank_3
            pos = 0,-1,0
            rot = 0,0,0,1
        }
        """;

    [Fact]
    public void DockedVessel_KeepsBothDryMasses_ThroughSaveLoadAndUndock()
    {
        var catalogue = PartCatalogue.FromText(MassParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-094m-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "dock.craft");
        File.WriteAllText(craftPath, MassCraft);
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: SessionBody,
            spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        Assert.True(s.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities));
        var singleDry = s.World.Vessels[0].Inventory!.DryMassKg;
        var singleWet = s.World.Vessels[0].Inventory!.TotalMassKg;

        for (var i = 0; i < 3000 && s.World.Vessels.Count > 1; i++)
        {
            s.Step(0.02);
            if (s.World.Vessels.Count > 1 && s.BuildFlightHudSnapshot() is { CanDock: true })
                Assert.True(s.TryDockWithTarget(), s.LastDockFailureReason);
        }
        Assert.Single(s.World.Vessels);
        var inv = s.PrimaryInventory!;
        Assert.Equal(2 * singleDry, inv.DryMassKg, 1);
        Assert.Equal(2 * singleWet, inv.TotalMassKg, 1);
        for (var i = 0; i < 500; i++)
            s.Step(0.02);
        Assert.Equal(2 * singleDry, s.PrimaryInventory!.DryMassKg, 1);

        // Quicksave then Quickload the way the host does: write the save, parse it, replace the vessels, re-derive.
        s.PrepareWorldForSave();
        var text = s.World.ToFlightSaveText();
        var loaded = SimWorld.FromFlightSave(text, s.World.Bodies, s.World.BodyPositions, s.World.BodyVelocities);
        // A fresh session, as the scene reload makes: it spawns the craft, then the saved vessels replace it.
        s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: 0, bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
        while (s.World.Vessels.Count > 0)
            s.World.RemoveVessel(s.World.Vessels.Count - 1);
        foreach (var v in loaded.Vessels)
            s.World.AddVessel(v);
        s.World.SetUniversalTime(loaded.UniversalTime);
        s.ApplyLoadedVesselState();
        Assert.Equal(2 * singleDry, s.PrimaryInventory!.DryMassKg, 1);
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        Assert.Equal(2 * singleDry, s.PrimaryInventory!.DryMassKg, 1);
        Assert.Equal(2 * singleWet, s.PrimaryInventory!.TotalMassKg, 1);

        var parts = s.World.Vessels[0].AssemblyParts!;
        var joined = parts.First(p => DockingMagnet.IsDockingPort(p.PartName)
            && p.ParentInstanceId is { } par && parts.Any(q => q.PartInstanceId == par && DockingMagnet.IsDockingPort(q.PartName)));
        Assert.Null(s.ExecuteAction(0, joined.PartInstanceId, DemoFreePlaySession.ActionUndockHere));
        Assert.Equal(2, s.VesselCount);
        var dry = s.World.Vessels[0].Inventory!.DryMassKg + s.World.Vessels[1].Inventory!.DryMassKg;
        Assert.Equal(2 * singleDry, dry, 1);
        // Each craft's propellant goes with it: the merge renamed the target's parts, and its tanks followed.
        Assert.Equal(singleWet, s.World.Vessels[0].Inventory!.TotalMassKg, 1);
        Assert.Equal(singleWet, s.World.Vessels[1].Inventory!.TotalMassKg, 1);
        Assert.Equal(singleDry, s.World.Vessels[0].Inventory!.DryMassKg, 1);
    }
}
