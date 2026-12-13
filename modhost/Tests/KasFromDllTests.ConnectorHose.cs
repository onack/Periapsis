// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Periapsis.Sim.Presentation;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2133: a person on EVA carries the hose connector of the RTS-1 Resource Transfer Station (a pipe renderer whose target is the person): the hose and the
/// connector are drawn objects the head can put in the scene, with geometry that spans the station and the person.
/// </summary>
public sealed partial class KasFromDllTests
{
    /// <summary>A pod with the RTS-1 surface-attached beside it and a second craft with the pylon (<c>KAS.PortPylon</c>, a hose target) east of it.</summary>
    private KasFlight StartEvaWithStation(out int craft, out string station, out int port, out string pylon, double portMetres = 6.0)
    {
        var flight = StartFlight(ModRoot()!, CraftText("KAS Station", ("mk1pod.v2_200", "0,0,0")).Replace("}\n\n", "\tlink = KAS.RTS1_201\n}\n\n") +
            "PART\n{\n\tpart = KAS.RTS1_201\n\tpos = 0.9,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = mk1pod.v2_200\n\tsrfN = srfAttach,mk1pod.v2_200_0|0|0\n}\n\n", "rts-pod-eva");
        var session = flight.Session;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2133-kas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var portCraft = Path.Combine(dir, "pylon.craft");
        File.WriteAllText(portCraft, CraftText("KAS Pylon", ("probeCoreCube_200", "0,0,0"), ("KAS_PortPylon_201", "0,-1,0")));
        var pad = session.PadBodyFixedPosition;
        var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
        var beside = (pad + east * portMetres).Normalized * (pad.Magnitude + session.AftClearance);
        Assert.True(AddCraftOnSurface(session, _data!.Parts.Value!, portCraft, beside), "the second craft was not added on the ground");
        session.World.SetLandedBodyFixed(1, beside);
        flight.Run(10);
        session.EvaStartsOnLadder = false;
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        flight.Run(80);
        Assert.True(session.EvaOnGround, "the person is not on the ground");
        foreach (var v in session.World.Vessels)
            _out.WriteLine($"vessel {v.Kind}: " + string.Join(",", v.AssemblyParts?.Select(p => p.PartName) ?? Array.Empty<string>()));
        var stationCraft = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft && session.World.Vessels[i].AssemblyParts!.Any(p => p.PartName == "KAS_RTS1"));
        var pylonCraft = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft && i != stationCraft);
        craft = stationCraft;
        port = pylonCraft;
        station = session.World.Vessels[stationCraft].AssemblyParts!.First(p => p.PartName == "KAS_RTS1").PartInstanceId;
        pylon = session.World.Vessels[pylonCraft].AssemblyParts!.First(p => p.PartName == "KAS_PortPylon").PartInstanceId;
        return flight;
    }

    private static string HoseReport(NativeModuleProvider provider, string station, out double reach, out int hoseObjects)
    {
        reach = 0;
        hoseObjects = 0;
        var text = new System.Text.StringBuilder();
        foreach (var r in provider.RenderObjects())
        {
            var n = r.Vertices.Length / 3;
            double max = 0;
            for (var i = 0; i < n; i++)
                max = Math.Max(max, new Vector3(r.Vertices[3 * i], r.Vertices[3 * i + 1], r.Vertices[3 * i + 2]).magnitude);
            text.AppendLine($"  obj part={r.PartId} id={r.Id} active={r.Active} line={r.IsLine} verts={n} tris={(r.Triangles?.Length ?? 0) / 3} reach={max:F2} tex={r.TexturePath}");
            if (r.PartId == station && (r.TexturePath ?? "").Contains("hose", StringComparison.OrdinalIgnoreCase))
            {
                hoseObjects++;
                reach = Math.Max(reach, max);
            }
        }
        return text.ToString();
    }

    private static string DrawnReport(KasFlight flight, string part)
    {
        var text = new System.Text.StringBuilder();
        foreach (var r in flight.Provider.RenderObjects().Where(o => o.Vertices.Length > 0 && ((o.TexturePath ?? "").Contains("KAS", StringComparison.Ordinal) || o.PartId == part)))
        {
            var n = r.Vertices.Length / 3;
            Vector3 lo = new(1e9f, 1e9f, 1e9f), hi = new(-1e9f, -1e9f, -1e9f);
            for (var i = 0; i < n; i++)
            {
                var p = new Vector3(r.Vertices[3 * i], r.Vertices[3 * i + 1], r.Vertices[3 * i + 2]);
                lo = Vector3.Min(lo, p);
                hi = Vector3.Max(hi, p);
            }
            text.AppendLine($"    obj part={r.PartId} id={r.Id} active={r.Active} line={r.IsLine} verts={n} tris={(r.Triangles?.Length ?? 0) / 3} size={(hi - lo).magnitude:F2} tex={r.TexturePath}");
        }
        return text.ToString();
    }

    /// <summary>Plan 2133: the owner's order on the winch: grab, walk, drop with the key, grab again (button and key), walk: what is drawn at each stage, with the GUI pass running.</summary>
    [ModFact("KAS")]
    public void Kas_winch_connector_is_drawn_through_grab_drop_grab()
    {
        using var flight = StartEvaWithWinchAndPort(out var craft, out var winchId, out _, out _, 14.0);
        var session = flight.Session;
        var winch = WinchModule(flight, winchId);
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(5, 0.02, true);
        void Walk(int seconds)
        {
            for (var s = 0; s < seconds; s++)
            {
                session.SetEvaInputOverride(new Periapsis.Sim.Physics.EvaInput(Forward: 1.0), 60);
                flight.Run(60, 0.02, true);
            }
        }
        // What is read while the connector is carried: the cable under the winch's own vessel, the connector's head and its sphere under the person's part; when it hangs on
        // its cable (dropped), the head is under the winch.
        void Report(string stage, bool carried)
        {
            _out.WriteLine($"{stage}: linked={IsLinked(winch)}\n{DrawnReport(flight, winchId)}");
            var objects = flight.Provider.RenderObjects().Where(o => o.Vertices.Length > 0).ToList();
            var craftKey = session.World.Vessels[craft].Pid;
            Assert.Contains(objects, o => o.PartId == winchId && o.VesselKey == craftKey && (o.TexturePath ?? "").Contains("Cable", StringComparison.Ordinal) && o.Vertices.Length / 3 == 70);
            var head = objects.Where(o => (o.TexturePath ?? "").Contains("portm", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Single(head);
            Assert.Equal(carried, head[0].PartId.StartsWith("kerbalEVA", StringComparison.Ordinal));
            Assert.Equal(carried, head[0].Active);
            Assert.True(head[0].Vertices.Length / 3 > 100, "the connector head has no geometry");
        }
        Assert.Null(session.ExecuteAction(craft, winchId, ButtonOf(session, craft, winchId, "Grab connector")!.Value.Id));
        flight.Run(20, 0.02, true);
        Walk(3);
        Report("grab 1", true);
        Tap(flight, "Y");
        Report("dropped", false);
        flight.Run(60, 0.02, true);
        Tap(flight, "Y");
        Walk(3);
        Report("key pickup", true);
        Tap(flight, "Y");
        Report("key drop 2", false);
        // Taken again where it was dropped, and carried on.
        Tap(flight, "Y");
        Walk(3);
        Report("grab after drop", true);
        foreach (var e in flight.Exceptions)
            _out.WriteLine("EXC " + e.Split('\n')[0]);
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>
    /// Plan 2133: an earlier launch of the same craft lies on the pad (a craft's part ids are unique in a vessel, not in the world, so the two winches share an id): the
    /// person takes the connector of the later one, and the objects the provider reads for it carry that vessel's key, apart from the older craft's.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_connector_of_a_craft_launched_twice_is_read_under_its_own_vessel()
    {
        using var flight = StartEvaWithWinchAndPort(out var older, out var winchId, out _, out _, 14.0);
        var session = flight.Session;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2133-dup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "again.craft");
        File.WriteAllText(path, PodWinchCraft());
        var pad = session.PadBodyFixedPosition;
        var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
        var spot = (pad - east * 20.0).Normalized * (pad.Magnitude + session.AftClearance);
        Assert.True(AddCraftOnSurface(session, _data!.Parts.Value!, path, spot));
        var later = session.World.Vessels.Count - 1;
        session.World.SetLandedBodyFixed(later, spot);
        flight.Run(20, 0.02, true);
        Assert.NotEqual(older, later);
        Assert.Equal(winchId, session.World.Vessels[later].AssemblyParts!.First(p => p.PartName == "KAS_W1").PartInstanceId);
        Assert.Null(session.PlaceEvaNearPart(later, winchId, 0.4));
        flight.Run(5, 0.02, true);
        var grab = ButtonOf(session, later, winchId, "Grab connector");
        Assert.NotNull(grab);
        Assert.True(grab!.Value.Enabled, grab.Value.DisabledReason);
        Assert.Null(session.ExecuteAction(later, winchId, grab.Value.Id));
        flight.Run(20, 0.02, true);
        for (var s = 0; s < 3; s++)
        {
            session.SetEvaInputOverride(new Periapsis.Sim.Physics.EvaInput(Forward: 1.0), 60);
            flight.Run(60, 0.02, true);
        }
        var laterKey = session.World.Vessels[later].Pid;
        var olderKey = session.World.Vessels[older].Pid;
        var objects = flight.Provider.RenderObjects();
        foreach (var o in objects.Where(o => o.Vertices.Length > 0))
            _out.WriteLine($"obj vessel={o.VesselKey} part={o.PartId} tex={Path.GetFileName(o.TexturePath)} verts={o.Vertices.Length / 3}");
        _out.WriteLine($"older {olderKey}, later {laterKey}");
        Assert.Contains(objects, o => o.PartId == winchId && o.VesselKey == laterKey && (o.TexturePath ?? "").Contains("Cable", StringComparison.Ordinal));
        Assert.DoesNotContain(objects, o => o.VesselKey == olderKey && (o.TexturePath ?? "").Contains("Cable", StringComparison.Ordinal) && o.Vertices.Length / 3 == 70);
    }

    /// <summary>Plan 2133: the carried hose of the RTS-1 is drawn: render objects under the station with the hose texture, reaching the person.</summary>
    [ModFact("KAS")]
    public void Kas_person_carries_the_station_hose_and_it_is_drawn()
    {
        using var flight = StartEvaWithStation(out var craft, out var stationId, out _, out _);
        var session = flight.Session;
        Assert.Null(session.PlaceEvaNearPart(craft, stationId, 0.4));
        flight.Run(5);
        var labels = string.Join(", ", PartWindowModel.Build(session, session.GetPartInfo(craft, stationId)!.Value).Actions.Select(a => a.Label));
        _out.WriteLine("station actions: " + labels);
        _out.WriteLine("before:\n" + HoseReport(flight.Provider, stationId, out _, out _));
        var grab = ButtonOf(session, craft, stationId, "Grab connector");
        Assert.NotNull(grab);
        Assert.Null(session.ExecuteAction(craft, stationId, grab!.Value.Id));
        flight.Run(20);
        for (var s = 0; s < 4; s++)
        {
            session.SetEvaInputOverride(new Periapsis.Sim.Physics.EvaInput(Forward: 1.0), 60);
            flight.Run(60);
        }
        var person = PersonDistanceFrom(session, craft);
        _out.WriteLine("carried (person " + person.ToString("F1") + " m):\n" + HoseReport(flight.Provider, stationId, out var reach, out var objects));
        Assert.Single(session.VesselLinks);
        Assert.True(objects > 0, "no hose object is read for the carried connector");
        Assert.True(reach > person - 3.0, $"the hose reaches {reach:F1} m of {person:F1} m");
    }
}
