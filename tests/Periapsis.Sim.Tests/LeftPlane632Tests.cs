// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 632: a plane on the runway whose crew steps out must not jump, the wheels must be drawn as compressed as they were, and a person walking into the plane must not push
/// a wheel through the ground. Install-backed (corpus-guarded). The head's wheel-hit reports (the paving under each wheel) are not in these tests; the harness covers them
/// (<c>-harness rover-terrain -site runway -rt-body site -rt-left free</c>, the <c>leftCraft</c> block).
/// </summary>
[Trait("Tier", "Install")]
public class LeftPlane632Tests
{
    private readonly ITestOutputHelper _out;
    public LeftPlane632Tests(ITestOutputHelper o) => _out = o;

    public sealed record Measure(double PeakVertical, double HeightChange, int WheelsLeftGround, int WheelCount, double WorstCompressionChange);

    internal static DemoFreePlaySession? Runway(string craftPath)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null || !File.Exists(craftPath))
            return null;
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craftPath, RequestRunway = true, SpawnOnPad = true,
        }).Session;
    }

    internal static string StockCraft(string name) => Path.Combine(Periapsis.Data.Tests.KspCorpus.InstallRoot ?? "", "Ships", "SPH", name + ".craft");

    /// <summary>The owner's small plane (a cockpit, tanks, two LY-01 fixed gear and a free-castering nose wheel), saved in the reference install's save folder; skipped where it is not there.</summary>
    /// <remarks>
    /// Plan 2339: the file also carries mod parts the stock install does not hold (one <c>EngineerChip</c>, ten <c>restock-materialbay-radial-1</c>, all leaves). Plan 2293 made a
    /// direct flight start refuse such a craft, as the original does, where plan 663 used to fly it without them; the test flies the copy <see cref="StockOnlyCopy"/> writes,
    /// which is the craft plan 632 measured.
    /// </remarks>
    internal static string SmallPlane() => StockOnlyCopy(Path.Combine(Periapsis.Data.Tests.KspCorpus.InstallRoot ?? "", "saves", "Hard-", "Ships", "SPH", "Untitled Space Craft.craft"));

    private static readonly object CopyGate = new();

    /// <summary>
    /// Plan 2339: a copy of <paramref name="craftPath"/> under the test temp folder without its top-level <c>PART</c> blocks whose part the install does not hold, and without the
    /// <c>link</c>/<c>sym</c> lines naming them. Throws if a kept part is attached to a dropped one (the copy would not be the same craft). Returns the path unchanged when it does not exist.
    /// </summary>
    internal static string StockOnlyCopy(string craftPath)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null || !File.Exists(craftPath))
            return craftPath;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var lines = File.ReadAllLines(craftPath);
        var blocks = new List<(int Start, int End, string Id)>();
        for (int i = 0, depth = 0; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (depth == 0 && t == "PART")
            {
                var start = i;
                var id = "";
                var d = 0;
                for (i++; i < lines.Length; i++)
                {
                    var u = lines[i].Trim();
                    if (u == "{") d++;
                    else if (u == "}" && --d == 0) break;
                    else if (d == 1 && id.Length == 0 && u.StartsWith("part = ", System.StringComparison.Ordinal)) id = u.Substring("part = ".Length);
                }
                blocks.Add((start, i, id));
                continue;
            }
            if (t == "{") depth++;
            else if (t == "}") depth--;
        }
        static string NameOf(string id) { var cut = id.LastIndexOf('_'); return cut < 0 ? id : id.Substring(0, cut); }
        var dropped = blocks.Where(b => !catalogue.TryGet(NameOf(b.Id), out var def) || def is null).ToList();
        if (dropped.Count == 0)
            return craftPath;
        var droppedIds = new HashSet<string>(dropped.Select(b => b.Id), System.StringComparer.Ordinal);
        var skip = new bool[lines.Length];
        foreach (var b in dropped)
            for (var i = b.Start; i <= b.End; i++)
                skip[i] = true;
        var kept = new List<string>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            if (skip[i])
                continue;
            var t = lines[i].Trim();
            var eq = t.IndexOf(" = ", System.StringComparison.Ordinal);
            if (eq > 0)
            {
                var key = t.Substring(0, eq);
                var value = t.Substring(eq + 3);
                if ((key == "link" || key == "sym") && droppedIds.Contains(value))
                    continue;
                if ((key.StartsWith("attN", System.StringComparison.Ordinal) || key.StartsWith("srfN", System.StringComparison.Ordinal)) && droppedIds.Any(id => value.EndsWith(id, System.StringComparison.Ordinal)))
                    throw new System.InvalidOperationException($"{craftPath}: a kept part is attached to a dropped one ({t})");
            }
            kept.Add(lines[i]);
        }
        var target = Path.Combine(TestTemp.Root, "left-plane-632", Path.GetFileName(craftPath));
        lock (CopyGate)
        {
            if (!File.Exists(target))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllLines(target, kept);
            }
        }
        return target;
    }

    private static int CraftIndex(DemoFreePlaySession s) => Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);

    private static (double Height, double Vertical) Read(DemoFreePlaySession s, int index)
    {
        var body = s.World.Bodies.First(b => b.Id == s.World.Vessels[index].Vessel.DominantBodyId);
        var v = s.World.Vessels[index].Vessel;
        var rel = v.RelativeState(body.Mu);
        var bf = BodyFixedFrame.FromInertial(rel.Position, body.RotationAngleAt(v.UniversalTime));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bf);
        var height = bf.Magnitude - Periapsis.Sim.Bodies.SurfaceQuery.ContactRadius(body, s.ElevationSampler, lat, lon);
        var surf = rel.Velocity - BodyFixedFrame.SurfaceVelocity(rel.Position, body.RotationPeriod);
        return (height, Vec3.Dot(surf, rel.Position.Normalized));
    }

    /// <summary>What the head draws for each wheel part of vessel <paramref name="index"/> of the frame: compression by part instance id.</summary>
    private static Dictionary<string, double> DrawnCompression(DemoFreePlaySession s, int index)
    {
        var snapshot = s.CaptureFrame().Vessels[index];
        return (snapshot.Parts ?? new List<RenderPartSnapshot>()).Where(p => p.PartInstanceId is not null && p.PartName.IndexOf("ear", System.StringComparison.OrdinalIgnoreCase) >= 0)
            .ToDictionary(p => p.PartInstanceId!, p => p.WheelCompressionMetres);
    }

    /// <summary>The drawn wheel compression right after the crew steps out, against what was drawn while controlled: the head must not see the wheels pop.</summary>
    private static (double WorstChange, string Detail) DrawnWheelChange(string craftPath)
    {
        var s = Runway(craftPath);
        if (s is null)
            return (0, "");
        for (var i = 0; i < 60 * 6; i++)
            s.Step(1.0 / 60);
        var before = DrawnCompression(s, DemoFreePlaySession.PrimaryVesselIndex);
        Assert.Null(s.GoEva(s.PrimaryCrew.Values.SelectMany(n => n).First()));
        var craft = CraftIndex(s);
        for (var i = 0; i < 60; i++)
            s.Step(1.0 / 60);
        var after = DrawnCompression(s, craft);
        Assert.NotEmpty(before);
        var worst = 0.0;
        foreach (var kv in before)
            worst = System.Math.Max(worst, System.Math.Abs(kv.Value - (after.TryGetValue(kv.Key, out var v) ? v : 0.0)));
        return (worst, string.Join(" ", before.Values.Select(v => v.ToString("F3", CultureInfo.InvariantCulture))) + " -> " + string.Join(" ", after.Values.Select(v => v.ToString("F3", CultureInfo.InvariantCulture))));
    }

    /// <summary>A plane settled on the runway for <paramref name="settleSeconds"/> loses its crew member; the craft is read for six seconds.</summary>
    internal static Measure? MeasureEva(string craftPath, ITestOutputHelper? output, string label, double settleSeconds = 6.0, bool ladder = true)
    {
        var s = Runway(craftPath);
        if (s is null)
            return null;
        s.EvaStartsOnLadder = ladder;
        for (var i = 0; i < (int)(60 * settleSeconds); i++)
            s.Step(1.0 / 60);
        Assert.True(s.IsLanded);
        var crew = s.PrimaryCrew.Values.SelectMany(n => n).First();
        var before = s.ContactReadouts.Select(c => c.CompressionMetres).ToArray();
        Assert.Null(s.GoEva(crew));
        var craft = CraftIndex(s);
        var h0 = Read(s, craft).Height;
        double peakV = 0, worstDh = 0, worstC = 0;
        var offGround = 0;
        var n = 0;
        for (var i = 0; i < 60 * 6; i++)
        {
            s.Step(1.0 / 60);
            var (h, v) = Read(s, craft);
            peakV = System.Math.Max(peakV, System.Math.Abs(v));
            worstDh = System.Math.Max(worstDh, System.Math.Abs(h - h0));
            var contacts = s.LeftCraftContacts(craft);
            n = contacts.Count;
            offGround = System.Math.Max(offGround, contacts.Count(c => !c.InContact));
            for (var k = 0; k < contacts.Count && k < before.Length; k++)
                worstC = System.Math.Max(worstC, System.Math.Abs(contacts[k].CompressionMetres - before[k]));
        }
        output?.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}: on wheels {1}; peak vertical {2:F4} m/s, height change {3:F4} m, wheels off the ground at worst {4}/{5}, largest compression change {6:F4} m",
            label, s.IsLeftCraftOnWheels(craft), peakV, worstDh, offGround, n, worstC));
        return new Measure(peakV, worstDh, offGround, n, worstC);
    }

    /// <summary>The person walks into each wheel of the left craft in turn at <paramref name="speed"/> m/s; returns the worst height lost, the fewest wheels in contact, and the worst wheel compression lost.</summary>
    internal static (double WorstDrop, int FewestInContact, double PeakVertical, double WorstCompressionLoss) WalkIntoWheels(string craftPath, double speed, ITestOutputHelper? output, string label)
    {
        var s = Runway(craftPath);
        if (s is null)
            return (0, 99, 0, 0);
        s.EvaStartsOnLadder = false;
        for (var i = 0; i < 60 * 6; i++)
            s.Step(1.0 / 60);
        Assert.Null(s.GoEva(s.PrimaryCrew.Values.SelectMany(n => n).First()));
        var craft = CraftIndex(s);
        for (var i = 0; i < 60; i++)
            s.Step(1.0 / 60);
        var contacts0 = s.LeftCraftContacts(craft);
        var compression0 = contacts0.Select(c => c.CompressionMetres).ToArray();
        var h0 = Read(s, craft).Height;
        double worstDrop = 0, peakV = 0, worstLoss = 0, minDistance = double.MaxValue;
        var fewest = contacts0.Count;
        for (var wheel = 0; wheel < contacts0.Count; wheel++)
        {
            for (var step = 0; step < 60 * 4; step++)
            {
                Assert.True(s.TryPrimaryPhys(out var person, out var body));
                var att = s.World.Vessels[craft].Attitude ?? Quat.Identity;
                var craftState = s.World.Vessels[craft].Vessel.RelativeState(body.Mu);
                var anchor = s.LeftCraftContacts(craft)[wheel].AnchorVesselFrame;
                var target = craftState.Position + att.Rotate(anchor);
                var up = person.Position.Normalized;
                var outward = att.Rotate(anchor);
                outward -= up * Vec3.Dot(outward, up);
                outward = outward.SqrMagnitude < 1e-6 ? att.Rotate(Vec3.UnitX) : outward.Normalized;
                outward -= up * Vec3.Dot(outward, up);
                outward = outward.Normalized;
                var toTarget = target - person.Position;
                toTarget -= up * Vec3.Dot(toTarget, up);
                var dir = toTarget.SqrMagnitude < 1e-9 ? -outward : toTarget.Normalized;
                if (step == 0)
                    person = person with { Position = (target + outward * 2.0).Normalized * person.Position.Magnitude };
                var vel = BodyFixedFrame.SurfaceVelocity(person.Position, body.RotationPeriod) + dir * speed;
                var moved = step == 0 ? person.Position : (person.Position + dir * (speed / 60.0)).Normalized * person.Position.Magnitude;
                s.SetPrimaryPhysicsOnGround(person with { Position = moved, Velocity = vel });
                s.Step(1.0 / 60);
                var (h, v) = Read(s, craft);
                if (s.TryPrimaryPhys(out var after, out _))
                    minDistance = System.Math.Min(minDistance, (after.Position - (s.World.Vessels[craft].Vessel.RelativeState(body.Mu).Position + att.Rotate(anchor))).Magnitude);
                peakV = System.Math.Max(peakV, System.Math.Abs(v));
                worstDrop = System.Math.Max(worstDrop, h0 - h);
                var cs = s.LeftCraftContacts(craft);
                fewest = System.Math.Min(fewest, cs.Count(c => c.InContact));
                for (var k = 0; k < cs.Count; k++)
                    worstLoss = System.Math.Max(worstLoss, compression0[k] - cs[k].CompressionMetres);
            }
        }
        output?.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}: walking into every wheel at {1} m/s: worst height drop {2:F4} m, fewest wheels in contact {3}/{4}, peak vertical {5:F4} m/s, worst wheel compression loss {6:F4} m, closest the person got to a wheel anchor {7:F3} m",
            label, speed, worstDrop, fewest, contacts0.Count, peakV, worstLoss, minDistance));
        Assert.True(minDistance < 1.2, $"the person never reached the wheel ({minDistance:F2} m away): the test measured nothing");
        return (worstDrop, fewest, peakV, worstLoss);
    }

    [InstallTheory]
    [InlineData("Aeris 4A", true)]
    [InlineData("Aeris 4A", false)]
    [InlineData("Aeris 3A", true)]
    [InlineData("Aeris 3A", false)]
    public void A_stock_plane_does_not_jump_when_its_crew_steps_out(string name, bool ladder)
    {
        var m = MeasureEva(StockCraft(name), _out, $"{name} (ladder {ladder})", 6.0, ladder);
        if (m is null)
            return;
        Assert.True(m.PeakVertical < 0.05, $"{name} peaked at {m.PeakVertical:F3} m/s");
        Assert.Equal(0, m.WheelsLeftGround);
    }

    [InstallFact]
    public void A_small_plane_on_LY01_rear_gear_does_not_jump_when_its_crew_steps_out()
    {
        var m = MeasureEva(SmallPlane(), _out, "small plane");
        if (m is null)
            return;
        Assert.True(m.PeakVertical < 0.05, $"peaked at {m.PeakVertical:F3} m/s");
        Assert.Equal(0, m.WheelsLeftGround);
    }

    [InstallTheory]
    [InlineData("Aeris 4A")]
    [InlineData("Aeris 3A")]
    [InlineData("")]
    public void The_wheels_are_drawn_as_compressed_after_the_crew_steps_out_as_before(string name)
    {
        var (change, detail) = DrawnWheelChange(name.Length == 0 ? SmallPlane() : StockCraft(name));
        _out.WriteLine($"{(name.Length == 0 ? "small plane" : name)}: drawn compression {detail}; largest change {change:F4} m");
        Assert.True(change < 0.01, $"{name}: the drawn wheel compression changed by {change:F3} m when the crew left ({detail})");
    }

    [InstallTheory]
    [InlineData(1.5)]
    [InlineData(3.0)]
    [InlineData(6.0)]
    public void A_person_walking_into_the_wheels_of_the_small_plane_does_not_push_one_through_the_ground(double speed)
    {
        var (drop, fewest, _, loss) = WalkIntoWheels(SmallPlane(), speed, _out, "small plane");
        if (fewest == 99)
            return;
        Assert.True(drop < 0.05, $"the craft lost {drop:F3} m of height");
        Assert.True(fewest >= 3, $"{fewest} wheels in contact");
        Assert.True(loss < 0.05, $"a wheel lost {loss:F3} m of compression");
    }
}
