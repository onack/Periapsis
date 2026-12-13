// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Reflection;
using Periapsis.Sim.Math;
using Periapsis.Testing;
using Periapsis.Sim.World;
using Periapsis.Sim.Presentation;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2125: a person on EVA takes a Kerbal Attachment System winch's cable connector, carries it and plugs it into a socket, run from the mod's own DLL. The
/// original's order of play (its language file's own hints and event names): a person within reach of a connector presses the pick-up key (Y: the hint
/// "[Y]: Pickup connector" shows while one is in reach) or presses "Grab connector" on the winch's window; the cable is as long as the winch allows; a target's
/// window then offers "Attach connector" (it plugs the carried connector in and the cable is as long as the gap); the same key drops the connector it carries and
/// the winch's "Return connector" puts it back.
/// </summary>
public sealed partial class KasFromDllTests
{
    /// <summary>The winch craft (a pod and a winch, nothing on its node), a second craft <paramref name="portMetres"/> east with a socket (<c>KAS.JS1</c>) and the person outside on the ground.</summary>
    private KasFlight StartEvaWithWinchAndPort(out int craft, out string winch, out int port, out string socket, double portMetres = 1.9)
    {
        var flight = StartFlight(ModRoot()!, PodWinchCraft(), "winch-pod-eva");
        var session = flight.Session;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2125-kas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var portCraft = Path.Combine(dir, "port.craft");
        File.WriteAllText(portCraft, CraftText("KAS Port", ("probeCoreCube_200", "0,0,0"), ("KAS_JS1_201", "0,-1,0")));
        var pad = session.PadBodyFixedPosition;
        var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
        var beside = (pad + east * portMetres).Normalized * (pad.Magnitude + session.AftClearance);
        Assert.True(AddCraftOnSurface(session, _data!.Parts.Value!, portCraft, beside), "the second craft was not added on the ground");
        session.World.SetLandedBodyFixed(1, beside);
        flight.Run(10);
        session.EvaStartsOnLadder = false; // out of the hatch and onto the ground, free to walk
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        flight.Run(80);
        Assert.True(session.EvaOnGround, "the person is not on the ground");
        var winchCraft = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft && session.World.Vessels[i].AssemblyParts!.Any(p => p.PartName == "KAS_W1"));
        var portCraftIndex = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft && i != winchCraft);
        craft = winchCraft;
        port = portCraftIndex;
        winch = session.World.Vessels[winchCraft].AssemblyParts!.First(p => p.PartName == "KAS_W1").PartInstanceId;
        socket = session.World.Vessels[portCraftIndex].AssemblyParts!.First(p => p.PartName == "KAS_JS1").PartInstanceId;
        return flight;
    }

    private static PartWindowActionRow? ButtonOf(DemoFreePlaySession session, int vessel, string part, string label)
    {
        foreach (var row in PartWindowModel.Build(session, session.GetPartInfo(vessel, part)!.Value).Actions)
            if (row.Label == label)
                return row;
        return null;
    }

    private static PartModule WinchModule(KasFlight flight, string winchId) =>
        flight.Provider.FlightPartsOfVessels().First(p => p.PartId == winchId).Part.Modules.First(m => m.GetType().Name == "KASLinkWinch");

    private static bool IsLinked(PartModule winch) => (bool)winch.GetType().GetProperty("isLinked")!.GetValue(winch)!;

    /// <summary>A key tap as the head sends it: the claim is read first (it names the key), the key is down for a frame, then up.</summary>
    private static void Tap(KasFlight flight, string key)
    {
        Assert.NotNull(flight.Provider.InputClaim());
        flight.Provider.Input(new ExternalKeyState(new[] { key }, 960, 540, 0));
        flight.Run(2, 0.02, gui: true);
        flight.Provider.Input(new ExternalKeyState(Array.Empty<string>(), 960, 540, 0));
        flight.Run(30, 0.02, gui: true);
    }

    /// <summary>The person's place from the winch craft (m), read from the sim's inertial positions of the two vessels.</summary>
    private static double PersonDistanceFrom(DemoFreePlaySession session, int craft)
    {
        var eva = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Eva);
        session.TryVesselInertialPosition(eva, out var person);
        session.TryVesselInertialPosition(craft, out var other);
        return (person - other).Magnitude;
    }

    /// <summary>
    /// Plan 2125 (the grab): a person beside the winch presses "Grab connector" in the winch's window: the winch links to the person (one rope between the craft and the
    /// person, as long as the winch allows: 50 m) and the winch's window now offers "Return connector" in place of the grab. A person too far away is refused in the
    /// window (the event's own 2 m).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_person_takes_the_connector_from_the_winch_window()
    {
        using var flight = StartEvaWithWinchAndPort(out var craft, out var winchId, out _, out _);
        var session = flight.Session;
        var winch = WinchModule(flight, winchId);
        var far = ButtonOf(session, craft, winchId, "Grab connector");
        Assert.NotNull(far);
        Assert.False(far!.Value.Enabled, "the person is beyond the winch's reach but the button is on");
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(5);
        var grab = ButtonOf(session, craft, winchId, "Grab connector")!.Value;
        Assert.True(grab.Enabled, grab.DisabledReason);
        Assert.False(IsLinked(winch));
        Assert.Null(session.ExecuteAction(craft, winchId, grab.Id));
        flight.Run(20);
        Assert.True(IsLinked(winch));
        Assert.Single(session.VesselLinks);
        Assert.Equal(Periapsis.Sim.Physics.TetherKind.Rope, session.VesselLinks[0].Tether.Kind);
        Assert.True(session.VesselLinks[0].Tether.RestLength > 49.0, "the cable is not as long as the winch allows: " + session.VesselLinks[0].Tether.RestLength);
        Assert.NotNull(ButtonOf(session, craft, winchId, "Return connector"));
        Assert.Null(ButtonOf(session, craft, winchId, "Grab connector"));
        Assert.DoesNotContain(flight.Exceptions, e => e.Contains("MissingMethod", StringComparison.Ordinal) || e.Contains("MissingField", StringComparison.Ordinal));
    }

    /// <summary>
    /// Plan 2125 (the carry): the person walks away with the connector: the cable pays out behind them (the rope's rest is the winch's 50 m and the person stays on it,
    /// stopped by it when it is taut) and the cable is drawn from the winch to them (the mod's pipe mesh reaches the person, not the winch's own end).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_person_walks_away_with_the_connector_and_the_cable_pays_out_behind()
    {
        using var flight = StartEvaWithWinchAndPort(out var craft, out var winchId, out _, out _, 14.0);
        var session = flight.Session;
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(5);
        Assert.Null(session.ExecuteAction(craft, winchId, ButtonOf(session, craft, winchId, "Grab connector")!.Value.Id));
        flight.Run(20);
        var start = PersonDistanceFrom(session, craft);
        // The person's heading after being put beside the winch is whatever it was: walk the way that leaves the craft (a try of two seconds says which).
        var direction = 1.0;
        void Walk(int seconds)
        {
            for (var s = 0; s < seconds; s++)
            {
                session.SetEvaInputOverride(new Periapsis.Sim.Physics.EvaInput(Forward: direction), 60);
                flight.Run(60);
            }
        }

        Walk(2);
        if (PersonDistanceFrom(session, craft) < start)
            direction = -1.0;

        double PipeReach()
        {
            var reach = 0.0;
            foreach (var r in flight.Provider.RenderObjects().Where(o => !o.IsLine && o.PartId == winchId && (o.TexturePath ?? "").Contains("Cable", StringComparison.Ordinal)))
                for (var i = 0; i < r.Vertices.Length / 3; i++)
                    reach = Math.Max(reach, new Vector3((float)r.Vertices[3 * i], (float)r.Vertices[3 * i + 1], (float)r.Vertices[3 * i + 2]).magnitude);
            return reach;
        }

        Walk(10);
        var middle = PersonDistanceFrom(session, craft);
        _out.WriteLine($"carried: {start:F1} m, after 10 s {middle:F1} m, pipe reaches {PipeReach():F1} m, rest {session.VesselLinks[0].Tether.RestLength:F1}");
        Assert.True(middle > start + 8.0, $"the person did not walk away: {start:F1} to {middle:F1}");
        Assert.Single(session.VesselLinks);
        Assert.True(PipeReach() > middle - 3.0, $"the cable is not drawn to the person: it reaches {PipeReach():F1} m of {middle:F1}");
        Walk(40);
        var end = PersonDistanceFrom(session, craft);
        _out.WriteLine($"after 50 s: {end:F1} m, pipe reaches {PipeReach():F1} m");
        Assert.True(end < 52.5, $"the person walked past the cable's end: {end:F1} m"); // between the vessels' centres: the cable's ends are a metre or two off them
        Assert.True(end > 44.0, $"the person is stopped short of the cable's end: {end:F1} m");
        Assert.Single(session.VesselLinks);
        Assert.True(PipeReach() > end - 3.0);
    }

    /// <summary>
    /// Plan 2125 (the plug): carrying the connector, the person beside the socket of another craft opens its window and presses "Attach connector" (a button the
    /// carrying person's module puts into the target's window, so the window's open is what raises the game's event for it): the winch is then linked to the socket, the
    /// cable is as long as the gap, and the person has no link. The button is not there for a person who carries nothing.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_person_plugs_the_connector_into_a_socket_on_another_craft()
    {
        using var flight = StartEvaWithWinchAndPort(out var craft, out var winchId, out var port, out var socketId);
        var session = flight.Session;
        var winch = WinchModule(flight, winchId);
        Assert.Null(session.PlaceEvaNearPart(port, socketId, 0.4));
        flight.Run(5);
        Assert.Null(ButtonOf(session, port, socketId, "Attach connector"));
        flight.Run(10);
        System.Threading.Thread.Sleep(900); // the window closed (nobody read it for steps and for real time, the head's reads being 0.2 s apart): the next one is new
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(5);
        Assert.Null(session.ExecuteAction(craft, winchId, ButtonOf(session, craft, winchId, "Grab connector")!.Value.Id));
        flight.Run(20);
        Assert.Null(session.PlaceEvaNearPart(port, socketId, 0.4));
        flight.Run(5);
        var attach = ButtonOf(session, port, socketId, "Attach connector");
        Assert.NotNull(attach);
        Assert.True(attach!.Value.Enabled, attach.Value.DisabledReason);
        Assert.Null(session.ExecuteAction(port, socketId, attach.Value.Id));
        flight.Run(40);
        var eva = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Eva);
        Assert.True(IsLinked(winch));
        Assert.Single(session.VesselLinks);
        var link = session.VesselLinks[0];
        _out.WriteLine($"plugged: rest {link.Tether.RestLength:F2} m, link {link.PidA} {link.PidB}, person {session.World.Vessels[eva].Pid}");
        Assert.Equal(Periapsis.Sim.Physics.TetherKind.Rope, link.Tether.Kind);
        Assert.DoesNotContain(session.World.Vessels[eva].Pid, new[] { link.PidA, link.PidB });
        Assert.Contains(session.World.Vessels[craft].Pid, new[] { link.PidA, link.PidB });
        Assert.Contains(session.World.Vessels[port].Pid, new[] { link.PidA, link.PidB });
        Assert.True(link.Tether.RestLength < 12.0, "the cable is not as long as the gap: " + link.Tether.RestLength);
        var winchPart = ((PartModule)winch).part;
        Assert.Contains(winchPart.GetComponentsInChildren<Joint>(), j => j.connectedBody != null && j.connectedBody.GetComponentInParent<Part>()?.name == "KAS.JS1");
        Assert.DoesNotContain(flight.Exceptions, e => e.Contains("MissingMethod", StringComparison.Ordinal) || e.Contains("MissingField", StringComparison.Ordinal));
    }

    /// <summary>
    /// Plan 2125 (the key, the drop and the return): a connector hanging on its cable is picked up with the key while the person is within its reach (the hint "[Y]:
    /// Pickup connector" is on screen then and not before), the same key drops what is carried (the connector hangs on the cable again), and "Return connector" on
    /// the winch's window puts a carried connector back in the winch (no link; the winch offers the grab again).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_person_picks_up_drops_and_returns_the_connector()
    {
        using var flight = StartEvaWithWinchAndPort(out var craft, out var winchId, out _, out _, 14.0);
        var session = flight.Session;
        var winch = WinchModule(flight, winchId);
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(5);
        var claim = flight.Provider.InputClaim();
        Assert.NotNull(claim);
        Assert.Contains(claim!.Keys, k => k.KeyName == "Y" && k.Owner == "KAS");
        Assert.DoesNotContain("[Y]: Pickup connector", session.ExternalScreenMessages());
        winch.Events["ReleaseCableEvent"].Invoke(); // the connector hangs on its cable under the winch, within the person's reach
        flight.Run(100, 0.02, gui: true);
        Assert.False(IsLinked(winch));
        Assert.Contains("[Y]: Pickup connector", session.ExternalScreenMessages());
        Tap(flight, "Y");
        Assert.True(IsLinked(winch), "the key did not pick the connector up");
        Assert.Single(session.VesselLinks);
        flight.Run(10, 0.02, gui: true);
        Assert.Contains(session.ExternalScreenMessages(), m => m.StartsWith("To drop the connector press", StringComparison.Ordinal));
        Tap(flight, "Y");
        Assert.False(IsLinked(winch), "the key did not drop the connector");
        Assert.Empty(session.VesselLinks);
        // The connector is on its cable again: pick it up once more and put it back.
        Tap(flight, "Y");
        Assert.True(IsLinked(winch));
        var back = ButtonOf(session, craft, winchId, "Return connector");
        Assert.NotNull(back);
        Assert.True(back!.Value.Enabled, back.Value.DisabledReason);
        Assert.Null(session.ExecuteAction(craft, winchId, back.Value.Id));
        flight.Run(30);
        Assert.False(IsLinked(winch));
        Assert.Empty(session.VesselLinks);
        Assert.NotNull(ButtonOf(session, craft, winchId, "Grab connector"));
        Assert.DoesNotContain(flight.Exceptions, e => e.Contains("MissingMethod", StringComparison.Ordinal) || e.Contains("MissingField", StringComparison.Ordinal));
    }

    private static PartWindowActionRow? PersonButton(DemoFreePlaySession session, string label)
    {
        var eva = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Eva);
        var part = session.World.Vessels[eva].AssemblyParts!.First().PartInstanceId;
        return ButtonOf(session, eva, part, label);
    }

    /// <summary>
    /// The person's own window offers "Pickup connector" (the person's module event, KAS's) while a cable connector hangs or lies within reach of them, and not
    /// before: the way to take a connector that is away from its winch (the original shows it in the right-click menu of the person). Pressing it takes the
    /// connector. Pressing "Eject connector" on the winch no longer throws on a missing rigid-body member (the connector's collision mode).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_person_window_offers_pickup_only_within_reach_of_a_hanging_connector()
    {
        // The owner's case (a quicksave: the cable out, the connector hanging on it beside the person): offered inside the connector's trigger reach, not 6 m off
        // (negative control), and offered again on walking back in.
        using var flight = StartEvaWithWinchAndPort(out var craft, out var winchId, out _, out _, 14.0);
        var session = flight.Session;
        var winch = WinchModule(flight, winchId);
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(5, 0.02, gui: true);
        winch.Events["ReleaseCableEvent"].Invoke();
        flight.Run(100, 0.02, gui: true);
        Assert.NotNull(PersonButton(session, "Pickup connector"));
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 6.0));
        flight.Run(60, 0.02, gui: true);
        Assert.Null(PersonButton(session, "Pickup connector"));
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(60, 0.02, gui: true);
        Assert.NotNull(PersonButton(session, "Pickup connector"));
    }

    [ModFact("KAS")]
    public void Kas_person_window_offers_pickup_for_a_connector_on_the_ground_and_eject_works()
    {
        using var flight = StartEvaWithWinchAndPort(out var craft, out var winchId, out _, out _, 14.0);
        var session = flight.Session;
        var winch = WinchModule(flight, winchId);
        Assert.Null(session.PlaceEvaNearPart(craft, winchId, 0.4));
        flight.Run(5, 0.02, gui: true);
        Assert.Null(PersonButton(session, "Pickup connector")); // negative control: the connector is locked in the winch
        winch.Events["ReleaseCableEvent"].Invoke(); // the connector hangs on its cable within the person's reach
        flight.Run(100, 0.02, gui: true);
        var pickup = PersonButton(session, "Pickup connector");
        Assert.NotNull(pickup);
        Assert.True(pickup!.Value.Enabled, pickup.Value.DisabledReason);
        var eva = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Eva);
        Assert.Null(session.ExecuteAction(eva, session.World.Vessels[eva].AssemblyParts!.First().PartInstanceId, pickup.Value.Id));
        flight.Run(20, 0.02, gui: true);
        Assert.True(IsLinked(winch), "the person's Pickup connector did not take the connector");
        Assert.Single(session.VesselLinks);
        // Put it back and eject it: the coroutine reads the connector body's collision mode.
        Assert.Null(session.ExecuteAction(craft, winchId, ButtonOf(session, craft, winchId, "Return connector")!.Value.Id));
        flight.Run(30, 0.02, gui: true);
        var eject = ButtonOf(session, craft, winchId, "Eject connector");
        Assert.NotNull(eject);
        Assert.Null(session.ExecuteAction(craft, winchId, eject!.Value.Id));
        flight.Run(60, 0.02, gui: true);
        Assert.DoesNotContain(flight.Exceptions, e => e.Contains("MissingMethod", StringComparison.Ordinal) || e.Contains("MissingField", StringComparison.Ordinal));
    }
}
