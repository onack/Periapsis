// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.Physics;
using Periapsis.Testing;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// A flight saved with a Kerbal Attachment System link in it and resumed in a fresh session and a fresh provider (a new process: the part ids and the
/// objects of the first are gone). KAS saves the peer of a link by the peer part's flight id and finds it again at start through
/// <c>FlightGlobals.FindPartByID</c>, which the host lacked (a <c>MissingMethodException</c> in KAS's link restore).
/// </summary>
public sealed partial class KasFromDllTests
{
    /// <summary>The flight of <paramref name="saveText"/> in a new session with a new provider (the first flight's provider is let go).</summary>
    private KasFlight ResumeFlight(string saveText, string? startCraft = null, bool stepFirst = true)
    {
        var root = ModRoot()!;
        var flight = new KasFlight();
        flight.Provider = new NativeModuleProvider(root, new[] { "KAS" })
        {
            Log = (k, t) =>
            {
                if (k != "Exception")
                {
                    if (Environment.GetEnvironmentVariable("KAS_ALL_LOG") == "1")
                        _out.WriteLine($"  [{k}] " + t.Split('\n')[0]);
                    return;
                }
                flight.Exceptions.Add(t);
                _out.WriteLine("  exception: " + string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4)));
            },
        };
        ExternalModules.Provider = flight.Provider;
        _data = InstallDataCache.For(root);
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-kas-resume-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "placeholder.craft");
        File.WriteAllText(craft, startCraft ?? CraftText("Placeholder", ("probeCoreCube_100", "0,0,0")));
        flight.Session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, ElevationCatalog = InstallDataCache.ElevationFor(root), SpawnOnPad = true }).Session!;
        // Plan 2254: a head resumes before its first step (no part of the craft it started with is made); the default steps first.
        if (stepFirst)
            flight.Run(3);
        FlightResume.Apply(flight.Session, saveText, _data.Parts.Value);
        flight.Run(30);
        return flight;
    }

    /// <summary>The longest extent, on any axis, of a mesh drawn under one part of <paramref name="partName"/> (metres): a cable drawn between two parts is long on some axis.</summary>
    private static double LongestMesh(NativeModuleProvider provider, string partName)
    {
        var longest = 0.0;
        foreach (var o in provider.RenderObjects())
        {
            if (o.IsLine || !o.PartId.Contains(partName, StringComparison.Ordinal))
                continue;
            for (var axis = 0; axis < 3; axis++)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                for (var i = axis; i < o.Vertices.Length; i += 3)
                {
                    lo = Math.Min(lo, o.Vertices[i]);
                    hi = Math.Max(hi, o.Vertices[i]);
                }
                longest = Math.Max(longest, hi - lo);
            }
        }
        return longest;
    }

    private static string LinkState(PartModule module) => Iface(module, "ILinkPeer").GetProperty("linkState")!.GetValue(module)!.ToString()!;

    /// <summary>The link states of every KAS link peer in the flight, by part and module (for the report).</summary>
    private static List<string> PeerStates(KasFlight flight) =>
        flight.Provider.FlightPartsOfVessels()
            .SelectMany(p => p.Part.Modules.Where(m => m.GetType().GetInterfaces().Any(i => i.Name == "ILinkPeer")).Select(m => p.Part.name + "#" + p.Part.flightID + "/" + m.GetType().Name + ": " + LinkState(m)))
            .ToList();

    private void AssertResumedLinks(KasFlight before, KasFlight after, int linksBefore, TetherKind kind, double breakForce, params string[] linkedPartNames)
    {
        _out.WriteLine("before: " + string.Join("; ", PeerStates(before)));
        _out.WriteLine("after:  " + string.Join("; ", PeerStates(after)));
        foreach (var joint in (HashSet<Joint>)typeof(NativeModuleProvider).GetField("_linkJoints", AnyMember)!.GetValue(after.Provider)!)
            _out.WriteLine("  after joint: " + (joint == null ? "destroyed" : Describe(joint)));
        Assert.Empty(after.Exceptions);
        Assert.Equal(linksBefore, after.Session.VesselLinks.Count);
        Assert.Equal(kind, after.Session.VesselLinks[0].Tether.Kind);
        Assert.Equal(breakForce, after.Session.VesselLinks[0].BreakForceNewtons, 3);
        foreach (var name in linkedPartNames)
        {
            var states = after.Provider.FlightPartsOfVessels().SelectMany(p => p.Part.Modules.Select(m => (p.Part, m)))
                .Where(x => x.Part.name == name && x.m.GetType().GetInterfaces().Any(i => i.Name == "ILinkPeer")).Select(x => LinkState(x.m)).ToList();
            Assert.Contains("Linked", states); // a part with several link modules (a port's cable and strut targets): the one that holds the link
        }
    }

    /// <summary>A winch's cable linked to a port on a second craft, the flight saved and resumed: the link and its cable come back, with no exception.</summary>
    [ModFact("KAS")]
    public void Kas_winch_cable_to_a_port_is_restored_when_the_flight_is_resumed()
    {
        string saveText;
        KasFlight first;
        double rest, drawnBefore;
        {
            var linked = LinkPartsByApi("KAS_W1", "KAS_JS1", apart: 4.0);
            first = linked.Flight;
            Assert.True(linked.Linked, "KAS refused the link");
            var session = first.Session;
            var winch = FindModule(first.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;
            winch.Events["ReleaseCableEvent"].Invoke();
            first.Run(60);
            Assert.Single(session.VesselLinks);
            rest = session.VesselLinks[0].Tether.RestLength;
            saveText = session.World.ToFlightSaveText();
            drawnBefore = LongestMesh(first.Provider, "KAS_W1");
            _out.WriteLine("saved cable " + Cable(winch).ToString("F3", CultureInfo.InvariantCulture) + " m, rest " + rest.ToString("F3", CultureInfo.InvariantCulture) + " m");
        }
        using var second = ResumeFlight(saveText);
        AssertResumedLinks(first, second, 1, TetherKind.Rope, first.Session.VesselLinks[0].BreakForceNewtons, "KAS.W1", "KAS.JS1");
        var winch2 = FindModule(second.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;
        Assert.True(Math.Abs(Cable(winch2) - rest) < 0.5, $"the cable length is {Cable(winch2):F3} m, saved rest {rest:F3} m");
        Assert.True(Math.Abs(second.Session.VesselLinks[0].Tether.RestLength - rest) < 0.5, "the session's rope follows the cable");
        var drawnAfter = LongestMesh(second.Provider, "KAS_W1");
        _out.WriteLine($"cable drawn: {drawnBefore:F3} m before the save, {drawnAfter:F3} m after the resume");
        Assert.True(drawnBefore > 1.0, $"the cable is drawn before the save: {drawnBefore:F3} m");
        Assert.True(drawnAfter > drawnBefore * 0.9, $"the cable is drawn after the resume: {drawnAfter:F3} m (before {drawnBefore:F3} m)");
        first.Dispose();
    }

    /// <summary>A rigid strut (TJ-1) between two craft, undocked, saved and resumed.</summary>
    [ModFact("KAS")]
    public void Kas_undocked_strut_between_two_craft_is_restored_when_the_flight_is_resumed()
    {
        var linked = LinkPartsByApi("KAS_TJ1", "KAS_JS1", 1.3);
        Assert.True(linked.Linked, "KAS refused the link");
        var first = linked.Flight;
        Assert.Single(first.Session.VesselLinks);
        var kind = first.Session.VesselLinks[0].Tether.Kind;
        var force = first.Session.VesselLinks[0].BreakForceNewtons;
        var saveText = first.Session.World.ToFlightSaveText();
        using var second = ResumeFlight(saveText);
        AssertResumedLinks(first, second, 1, kind, force, "KAS.TJ1", "KAS.JS1");
        first.Dispose();
    }

    /// <summary>
    /// The player's own way of linking, a telescopic joint attached by a click to another craft's port with a person outside, undocked (two craft and a bar
    /// between them), saved and resumed: the person's part (KAS gives it link modules) and both craft come back with the link and no exception.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_eva_undocked_attach_is_restored_when_the_flight_is_resumed()
    {
        var first = StartEvaBesidePort(out var craft, out var joint, out var target, out var port);
        AttachByClick(first, craft, joint, target, port, docked: false);
        first.Run(5);
        Assert.Single(first.Session.VesselLinks);
        var kind = first.Session.VesselLinks[0].Tether.Kind;
        var force = first.Session.VesselLinks[0].BreakForceNewtons;
        var vessels = first.Session.World.Vessels.Count;
        var saveText = first.Session.World.ToFlightSaveText();
        using var second = ResumeFlight(saveText);
        AssertResumedLinks(first, second, 1, kind, force, "KAS.TJ1", "KAS.JS1");
        Assert.Equal(vessels, second.Session.World.Vessels.Count);
        first.Dispose();
    }

    /// <summary>
    /// Plan 2254: the tow bar (a connector body with a joint to each end, so one rigid link) inside its range, saved and resumed in a fresh session. The
    /// pad-craft harness run shows the saved link not coming back (KAS logs a failed joint on the bar's module).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_tow_bar_is_restored_when_the_flight_is_resumed()
    {
        var (first, linked) = LinkPartsByApi("KAS_TB60", "KAS_JS1", 1.2, true, TowBarFacing, "0,0,0,1");
        Assert.True(linked, "KAS refused the tow bar inside its range");
        Assert.Single(first.Session.VesselLinks);
        var saveText = first.Session.World.ToFlightSaveText();
        var vessels = first.Session.World.Vessels.Count;
        using var second = ResumeFlight(saveText);
        AssertResumedLinks(first, second, 1, TetherKind.Rigid, 600_000.0, "KAS.TB60", "KAS.JS1");
        Assert.Equal(vessels, second.Session.World.Vessels.Count);
        first.Dispose();
    }

    /// <summary>
    /// Plan 2254: the tow bar over a pad craft that carries one, resumed before the session's first step (the head's order: the save is applied at load,
    /// before any part of the craft it started with is made).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_tow_bar_is_restored_when_a_head_resumes_before_its_first_step()
    {
        var (first, linked) = LinkPartsByApi("KAS_TB60", "KAS_JS1", 1.2, true, TowBarFacing, "0,0,0,1");
        Assert.True(linked, "KAS refused the tow bar inside its range");
        var saveText = first.Session.World.ToFlightSaveText();
        var padCraft = CraftText("Pad", ("probeCoreCube_100", "0,0,0"), ("KAS.TB60_102", "0,-1.2,0"));
        using var second = ResumeFlight(saveText, padCraft, stepFirst: false);
        AssertResumedLinks(first, second, 1, TetherKind.Rigid, 600_000.0, "KAS.TB60", "KAS.JS1");
        first.Dispose();
    }

    /// <summary>
    /// Plan 2254: the same tow bar, resumed in a session that started with a craft of its own that carries a tow bar too (the harness's pad craft, which the
    /// head flies before the save is applied). The fresh launch loses the link here.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_tow_bar_is_restored_when_the_flight_resumes_over_a_craft_with_a_tow_bar()
    {
        var (first, linked) = LinkPartsByApi("KAS_TB60", "KAS_JS1", 1.2, true, TowBarFacing, "0,0,0,1");
        Assert.True(linked, "KAS refused the tow bar inside its range");
        var saveText = first.Session.World.ToFlightSaveText();
        var padCraft = CraftText("Pad", ("probeCoreCube_100", "0,0,0"), ("KAS.TB60_102", "0,-1.2,0"));
        using var second = ResumeFlight(saveText, padCraft);
        AssertResumedLinks(first, second, 1, TetherKind.Rigid, 600_000.0, "KAS.TB60", "KAS.JS1");
        // The replaced craft's tow bar (flight id 2 too) is gone from the flight part tree: one part holds the id the save gave the bar.
        Assert.Single(second.Provider.FlightPartsOfVessels(), p => p.Part.flightID == 2);
        first.Dispose();
    }

    /// <summary>The same attach in KAS's docked mode: the two craft are one vessel (five parts) when saved and when resumed, and the link states hold.</summary>
    [ModFact("KAS")]
    public void Kas_eva_docked_attach_is_restored_when_the_flight_is_resumed()
    {
        var first = StartEvaBesidePort(out var craft, out var joint, out var target, out var port);
        AttachByClick(first, craft, joint, target, port, docked: true);
        first.Run(5);
        Assert.Empty(first.Session.VesselLinks);
        var vessels = first.Session.World.Vessels.Count;
        var saveText = first.Session.World.ToFlightSaveText();
        using var second = ResumeFlight(saveText);
        _out.WriteLine("before: " + string.Join("; ", PeerStates(first)));
        _out.WriteLine("after:  " + string.Join("; ", PeerStates(second)));
        Assert.Empty(second.Exceptions);
        Assert.Equal(vessels, second.Session.World.Vessels.Count);
        Assert.Contains(second.Session.World.Vessels, v => v.Kind == VesselKind.Craft && v.AssemblyParts!.Count == 5);
        Assert.Empty(second.Session.VesselLinks);
        foreach (var name in new[] { "KAS.TJ1", "KAS.JS1" })
            Assert.Contains("Linked", second.Provider.FlightPartsOfVessels().SelectMany(p => p.Part.Modules.Select(m => (p.Part, m)))
                .Where(x => x.Part.name == name && x.m.GetType().GetInterfaces().Any(i => i.Name == "ILinkPeer")).Select(x => LinkState(x.m)).ToList());
        first.Dispose();
    }
}
