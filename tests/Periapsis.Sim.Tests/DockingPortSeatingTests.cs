// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Docking ports and how a docked pair sits (plans 1407, 1410): every stock port has an undock push, and a docked pair meets node to node, so the two mating faces touch
/// instead of the two ports overlapping by twice the node's distance from the part origin.
/// </summary>
[Trait("Tier", "Install")]
public sealed class DockingPortSeatingTests
{
    private const int BodyId = 2;
    private const double Mu = 1e14;
    private static readonly HashSet<string> Plain = new(StringComparer.Ordinal) { "dockingPort2", "dockingPort3", "dockingPortLarge" };
    private readonly ITestOutputHelper _out;

    public DockingPortSeatingTests(ITestOutputHelper output) => _out = output;

    [InstallFact]
    public void EveryStockDockingPort_HasAnUndockImpulse_and_a_node_and_config_and_model_agree()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var ports = catalogue.ByName.Where(kv => DockingMagnet.IsDockingPort(kv.Key)).ToList();
        Assert.NotEmpty(ports);
        foreach (var (name, def) in ports)
            Assert.True(DecouplerEjection.UndockImpulseNewtonSeconds(def) > 0, name + " has no undock impulse");

        var nodes = DockingNodeData.BuildByPartName(catalogue.Parts, root);
        foreach (var (name, def) in catalogue.ByName.Where(kv => DockingMagnet.IsDockingPort(kv.Key)))
        {
            Assert.True(nodes.TryGetValue(name, out var n), name + " has no docking node");
            var fromConfig = DockingNodeData.FromConfig(def);
            var path = PartMeshBounds.ModelPath(def, root);
            var fromModel = path is null ? null : DockingNodeData.FromModel(def, InstallCache.MuExtract(path));
            _out.WriteLine($"{name}: node ({n.Position.X:F4}, {n.Position.Y:F4}, {n.Position.Z:F4}) axis ({n.Axis.X:F3}, {n.Axis.Y:F3}, {n.Axis.Z:F3}); config {Show(fromConfig)}; model {Show(fromModel)}");
            if (fromConfig is { } c && fromModel is { } m)
            {
                Assert.True(Dist(c.Position, m.Position) < 0.01, $"{name}: config node {Show(c)} vs model node {Show(m)}");
                Assert.True(c.Axis.X * m.Axis.X + c.Axis.Y * m.Axis.Y + c.Axis.Z * m.Axis.Z > 0.99, $"{name}: config axis {Show(c)} vs model axis {Show(m)}");
            }
        }
    }

    private static string Show(DockingNode? n) => n is { } v ? $"pos ({v.Position.X:F4}, {v.Position.Y:F4}, {v.Position.Z:F4}) axis ({v.Axis.X:F3}, {v.Axis.Y:F3}, {v.Axis.Z:F3})" : "none";

    private static double Dist(Periapsis.Data.Geometry.Vec3d a, Periapsis.Data.Geometry.Vec3d b) =>
        System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

    [InstallFact]
    public void DockedStockPortPairs_SitNodeToNode()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var nodes = DockingNodeData.BuildByPartName(catalogue.Parts, root)
            .ToDictionary(kv => kv.Key, kv => new DockingMagnet.DockNode(new Vec3(kv.Value.Position.X, kv.Value.Position.Y, kv.Value.Position.Z), new Vec3(kv.Value.Axis.X, kv.Value.Axis.Y, kv.Value.Axis.Z)), StringComparer.Ordinal);
        var names = catalogue.ByName.Keys.Where(DockingMagnet.IsDockingPort).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.True(names.Count >= 6);
        // How far each port's drawn mesh reaches along its own node axis (the support point of the model's hull points).
        var reach = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var n in names)
        {
            var def = catalogue.ByName[n];
            var points = PartHullPoints.FromModel(InstallCache.MuExtract(PartMeshBounds.ModelPath(def, root)!), def, null, root)!;
            var axis = nodes[n].Axis;
            reach[n] = points.Max(p => p.X * axis.X + p.Y * axis.Y + p.Z * axis.Z);
        }

        var worst = 0.0;
        var worstBefore = 0.0;
        var worstAfter = 0.0;
        var worstClosedPortAfter = 0.0;
        foreach (var a in names)
            foreach (var b in names)
            {
                var before = Overlap(a, b, nodes, seated: false, reach, out var gapBefore);
                var after = Overlap(a, b, nodes, seated: true, reach, out var gapAfter);
                _out.WriteLine($"{a} + {b}: node gap {gapBefore * 1000:F1} mm -> {gapAfter * 1000:F1} mm; mesh overlap along the axis {before * 1000:F1} mm -> {after * 1000:F1} mm");
                worst = System.Math.Max(worst, gapAfter);
                if (Plain.Contains(a) && Plain.Contains(b))
                    worstBefore = System.Math.Max(worstBefore, before);
                // The mesh-overlap bound is for the three plain axial ports, whose mesh ends at the node. The shielded port's closed petals stand 0.2 m past its node (they fold away when the port
                // opens, which a dock needs), and the inline and Mk2 ports sit in a body that reaches past their node plane: their whole-model reach says nothing about the mating face.
                if (Plain.Contains(a) && Plain.Contains(b))
                    worstAfter = System.Math.Max(worstAfter, after);
                else
                    worstClosedPortAfter = System.Math.Max(worstClosedPortAfter, after);
            }
        _out.WriteLine($"worst node gap after {worst * 1000:F3} mm; worst mesh overlap of the plain ports {worstBefore * 1000:F1} mm before (plain pairs),{worstAfter * 1000:F1} mm after ({worstClosedPortAfter * 1000:F1} mm over the other pairs)");
        Assert.True(worst < 0.001, "the two docking nodes of a docked pair must coincide within 1 mm");
        Assert.True(worstAfter < 0.02, "the mating faces of a docked pair must meet (overlap under 2 cm)");
    }

    /// <summary>
    /// Docks one single-port vessel to another, each turned to face the other along its port's own axis, and returns how far the two drawn meshes overlap along that axis (positive: the faces
    /// are past each other). <paramref name="nodeGap"/> is the distance between the two docking nodes after the dock (metres).
    /// </summary>
    private static double Overlap(string hostPart, string targetPart, IReadOnlyDictionary<string, DockingMagnet.DockNode> nodes, bool seated, Dictionary<string, double> reach, out double nodeGap)
    {
        var w = new SimWorld(new[] { new BodyRecord(BodyId, Mu, 1e12, null, 600_000) }, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        Func<string, DockingMagnet.DockNode?> nodeOf = n => nodes.TryGetValue(n, out var v) ? v : null;
        if (seated)
            w.DockNodeOf = nodeOf;
        var hostParts = new[] { new CraftAssemblyPart("a.port", hostPart, new Pose(Vec3.Zero, Quat.Identity), 1.0) };
        var targetParts = new[] { new CraftAssemblyPart("b.port", targetPart, new Pose(Vec3.Zero, Quat.Identity), 1.0) };
        // Turn each so its port (read with the node, as the session does) faces the other along body +Z / -Z.
        var attHost = DockingMagnet.RotationFromTo(DockingMagnet.PortsOn(hostParts, nodeOf)[0].BodyOut, Vec3.UnitZ);
        var attTarget = DockingMagnet.RotationFromTo(DockingMagnet.PortsOn(targetParts, nodeOf)[0].BodyOut, Vec3.UnitZ * -1.0);
        var pos = new Vec3(700_000, 0, 0);
        AddVessel(w, "Host", pos, hostParts, attHost);
        AddVessel(w, "Target", pos + new Vec3(0, 0, 2), targetParts, attTarget);
        var r = w.TryDock(0, 1, maxDistance: 20, maxRelSpeed: 100);
        Assert.True(r.Success, r.Reason);
        var parts = w.Vessels[0].AssemblyParts!;
        var pa = parts.Single(p => p.PartInstanceId == "a.port");
        var pb = parts.Single(p => p.PartInstanceId == "b.port");
        var nA = nodes[hostPart];
        var nB = nodes[targetPart];
        var nodeA = pa.LocalPose.Position + pa.LocalPose.Rotation.Rotate(nA.Position);
        var nodeB = pb.LocalPose.Position + pb.LocalPose.Rotation.Rotate(nB.Position);
        nodeGap = (nodeA - nodeB).Magnitude;
        var axisA = pa.LocalPose.Rotation.Rotate(nA.Axis);
        var faceA = pa.LocalPose.Position + pa.LocalPose.Rotation.Rotate(nA.Axis * reach[hostPart]);
        var faceB = pb.LocalPose.Position + pb.LocalPose.Rotation.Rotate(nB.Axis * reach[targetPart]);
        return Vec3.Dot(faceA - faceB, axisA);
    }

    private static void AddVessel(SimWorld w, string name, Vec3 pos, CraftAssemblyPart[] parts, Quat attitude)
    {
        var vel = new Vec3(0, System.Math.Sqrt(Mu / 700_000.0), 0);
        var el = TwoBody.ElementsFromState(Mu, new StateVector(pos, vel), 0, BodyId);
        w.AddVessel(new RailsVessel(BodyId, el, 0, name), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts, attitude: attitude);
    }
}
