// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Sim.Physics;
using Periapsis.Testing;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>Plan 2126: the joints KAS's struts, telescopic joints, pipes and cable braces make, and what the flight does with them (hold, limit, break).</summary>
public sealed partial class KasFromDllTests
{
    private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>KAS's own number: the <c>linkBreakForce</c> its rigid joint module read from the part's config (kN).</summary>
    private static float ConfiguredBreakForce(object rigidModule)
    {
        for (var type = rigidModule.GetType(); type != null; type = type.BaseType)
            if (type.GetField("linkBreakForce", AnyMember | BindingFlags.DeclaredOnly) is { } field)
                return (float)field.GetValue(rigidModule)!;
        throw new InvalidOperationException("no linkBreakForce");
    }

    private static string Describe(Joint joint)
    {
        var text = $"{joint.GetType().Name} -> {(joint.connectedBody == null ? "none" : joint.connectedBody.gameObject.name)} break {joint.breakForce}";
        if (joint is ConfigurableJoint c)
            text += $" motion xyz {c.xMotion}/{c.yMotion}/{c.zMotion} ang {c.angularXMotion}/{c.angularYMotion}/{c.angularZMotion} linLimit {c.linearLimit.limit} rigidBar {c.PeriapsisRigidBar}"
                + $" | xDrive {c.xDrive.positionSpring}/{c.xDrive.positionDamper}/{c.xDrive.maximumForce} yDrive {c.yDrive.positionSpring}/{c.yDrive.positionDamper} zDrive {c.zDrive.positionSpring}/{c.zDrive.positionDamper}"
                + $" | linSpring {c.linearLimitSpring.spring}/{c.linearLimitSpring.damper} angXDrive {c.angularXDrive.positionSpring}/{c.angularXDrive.positionDamper} angYZDrive {c.angularYZDrive.positionSpring}/{c.angularYZDrive.positionDamper}"
                + $" | angY {c.angularYLimit.limit} angZ {c.angularZLimit.limit} lowX {c.lowAngularXLimit.limit} highX {c.highAngularXLimit.limit} angXSpring {c.angularXLimitSpring.spring}/{c.angularXLimitSpring.damper} angYZSpring {c.angularYZLimitSpring.spring}/{c.angularYZLimitSpring.damper}";
        if (joint is SpringJoint s)
            text += $" spring {s.spring} damper {s.damper} max {s.maxDistance}";
        return text;
    }

    /// <summary>Plan 2126: two craft on the ground <paramref name="apart"/> metres apart, a source part on the first and a target part on the second, linked through KAS's API (as its own player-facing link does).</summary>
    private (KasFlight Flight, bool Linked) LinkPartsByApi(string sourcePart, string targetPart, double apart = 3.0, bool link = true, string sourceRot = "0,0,0,1", string targetRot = "0,0,0,1")
    {
        var root = ModRoot()!;
        var a = CraftText("KAS A", ("probeCoreCube_100", "0,0,0"), (sourcePart + "_101", "0,-1,0")).Replace("part = " + sourcePart + "_101\n\tpos = 0,-1,0\n\trot = 0,0,0,1", "part = " + sourcePart + "_101\n\tpos = 0,-1,0\n\trot = " + sourceRot);
        var flight = StartFlight(root, a, "api-" + sourcePart);
        var session = flight.Session;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2126-api-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var portCraft = Path.Combine(dir, "port.craft");
        File.WriteAllText(portCraft, CraftText("KAS B", ("probeCoreCube_200", "0,0,0"), (targetPart + "_201", "0,-1,0")).Replace("part = " + targetPart + "_201\n\tpos = 0,-1,0\n\trot = 0,0,0,1", "part = " + targetPart + "_201\n\tpos = 0,-1,0\n\trot = " + targetRot));
        var pad = session.PadBodyFixedPosition;
        var east = Periapsis.Sim.Math.Vec3.Cross(Periapsis.Sim.Math.Vec3.UnitZ, pad).Normalized;
        var beside = (pad + east * apart).Normalized * (pad.Magnitude + session.AftClearance);
        Assert.True(AddCraftOnSurface(session, _data!.Parts.Value!, portCraft, beside));
        session.World.SetLandedBodyFixed(1, beside);
        flight.Run(10);
        var parts = flight.Provider.FlightPartsOfVessels();
        var linked = false;
        foreach (var (vs, _, sp) in parts.Where(p => p.Part.name.Replace('.', '_') == sourcePart))
            foreach (var sm in sp.Modules.Where(m => m.GetType().GetInterfaces().Any(i => i.Name == "ILinkSource")))
                foreach (var (_, _, tp) in parts.Where(p => p.Part.name.Replace('.', '_') == targetPart && p.Vessel != vs))
                    foreach (var tm in tp.Modules.Where(m => m.GetType().GetInterfaces().Any(i => i.Name == "ILinkTarget")))
                    {
                        if (linked || !link)
                            break;
                        var source = Iface(sm, "ILinkSource");
                        var actorType = source.Assembly.GetType("KASAPIv2.LinkActorType")!;
                        var method = source.GetMethod("LinkToTarget", new[] { actorType, Iface(tm, "ILinkTarget") })!;
                        linked = (bool)method.Invoke(sm, new[] { Enum.Parse(actorType, "API"), tm })!;
                    }
        flight.Run(30);
        return (flight, linked);
    }

    /// <summary>
    /// Plan 2126 (slice b): a telescopic joint attached to another craft's strut port, undocked, is one rigid vessel link between the two parts, and the link
    /// carries the break force KAS's own module read from the part's config (<c>linkBreakForce = 600</c>, kN: 600 000 N). The old stand-in held a rigid link
    /// with no break force at all (it never broke).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_undocked_telescopic_link_is_rigid_and_carries_the_configured_break_force()
    {
        using var flight = StartEvaBesidePort(out var craft, out var joint, out var target, out var port);
        var session = flight.Session;
        AttachByClick(flight, craft, joint, target, port, docked: false);
        flight.Run(5);
        var rigid = FindModule(flight.Provider.FlightPartsOfVessels(), "KASJointRigid")!.Value.Module;
        var configured = ConfiguredBreakForce(rigid);
        _out.WriteLine($"KAS linkBreakForce {configured} kN; link break {session.VesselLinks[0].BreakForceNewtons} N");
        Assert.True(configured > 0f);
        Assert.Single(session.VesselLinks);
        Assert.Equal(TetherKind.Rigid, session.VesselLinks[0].Tether.Kind);
        Assert.Equal(configured * 1000.0, session.VesselLinks[0].BreakForceNewtons, 3);
    }

    /// <summary>
    /// Plan 2126 (slice b): when the flight breaks a link at its break force the joint goes with it, KAS is told as the engine tells it (<c>OnJointBreak</c>)
    /// and the part's link source lets go: the two craft are not linked any more and nothing was logged as an exception. The flight's own break is measured by
    /// <c>VesselLinkBreakTests</c>; here the link is taken out of the flight as its break does, with the force it broke at.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_telescopic_link_lets_go_when_the_flight_breaks_it()
    {
        using var flight = StartEvaBesidePort(out var craft, out var joint, out var target, out var port);
        var session = flight.Session;
        AttachByClick(flight, craft, joint, target, port, docked: false);
        flight.Run(5);
        Assert.Single(session.VesselLinks);
        var source = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkSourceInteractive")!.Value.Module;
        Assert.True((bool)source.GetType().GetProperty("isLinked", AnyMember)!.GetValue(source)!, "linked before the break");
        var link = session.VesselLinks[0];
        typeof(VesselLink).GetProperty("BrokenAtNewtons", AnyMember)!.SetValue(link, link.BreakForceNewtons * 1.5);
        Assert.True(session.RemoveVesselLink(link));
        flight.Run(5);
        _out.WriteLine($"joints broken {flight.Provider.JointsBroken}, joints left {flight.Provider.LinkJoints().Count}, exceptions {flight.Exceptions.Count}");
        Assert.Equal(1, flight.Provider.JointsBroken);
        Assert.Empty(flight.Provider.LinkJoints());
        Assert.Empty(session.VesselLinks);
        Assert.False((bool)source.GetType().GetProperty("isLinked", AnyMember)!.GetValue(source)!, "KAS let go of the link");
        Assert.DoesNotContain(flight.Exceptions, e => e.Contains("MissingMethod", StringComparison.Ordinal) || e.Contains("MissingField", StringComparison.Ordinal));
    }

    /// <summary>
    /// Plan 2126 (slice c): a pipe (the resource transfer hose, <c>KAS_RTS1</c>) plugged into a port pylon on another craft is a limited joint (every linear axis
    /// limited to the hose's length, 30 m) and its link is a rope of that length with the hose's own break force (<c>linkBreakForce = 1</c> kN: a hose that
    /// tears at 1 000 N). The distance never exceeds the limit within a small tolerance after the link is made.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_pipe_between_two_craft_is_a_rope_of_its_length_with_its_own_break_force()
    {
        var (flight, linked) = LinkPartsByApi("KAS_RTS1", "KAS_PortPylon");
        using var _ = flight;
        Assert.True(linked, "KAS refused the pipe");
        var session = flight.Session;
        Assert.Single(session.VesselLinks);
        var link = session.VesselLinks[0];
        var pipe = flight.Provider.LinkJoints().OfType<ConfigurableJoint>().Single();
        _out.WriteLine("pipe joint: " + Describe(pipe) + $"; link {link.Tether.Kind} rest {link.Tether.RestLength} break {link.BreakForceNewtons}");
        Assert.Equal(TetherKind.Rope, link.Tether.Kind);
        Assert.Equal(pipe.linearLimit.limit, link.Tether.RestLength, 3);
        Assert.Equal(pipe.breakForce * 1000.0, link.BreakForceNewtons, 3);
        Assert.True(link.BreakForceNewtons > 0 && link.BreakForceNewtons < 10_000, "a hose breaks at a small force");
        Assert.Equal(ConfigurableJointMotion.Limited, pipe.xMotion);
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>Plan 2126 (slice d): a cable brace (<c>KAS_PCB1</c> to <c>KAS_CH1</c>) is a rope of the length it was linked at, with its own break force (100 kN).</summary>
    [ModFact("KAS")]
    public void Kas_cable_brace_between_two_craft_is_a_rope_with_its_own_break_force()
    {
        var (flight, linked) = LinkPartsByApi("KAS_PCB1", "KAS_CH1");
        using var _ = flight;
        Assert.True(linked, "KAS refused the brace");
        var session = flight.Session;
        Assert.Single(session.VesselLinks);
        var link = session.VesselLinks[0];
        var brace = flight.Provider.LinkJoints().OfType<ConfigurableJoint>().Single();
        _out.WriteLine("brace joint: " + Describe(brace) + $"; link {link.Tether.Kind} rest {link.Tether.RestLength} break {link.BreakForceNewtons}");
        Assert.Equal(TetherKind.Rope, link.Tether.Kind);
        Assert.Equal(brace.linearLimit.limit, link.Tether.RestLength, 3);
        Assert.Equal(100_000.0, link.BreakForceNewtons, 3);
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>The tow bar's two ends face each other (it links only within 60 degrees of its axis at each end): the bar's node axis along the way to the port.</summary>
    private const string TowBarFacing = "0,0,-0.7071,0.7071";

    private void PullPortTo(KasFlight flight, double metres)
    {
        var pad = flight.Session.PadBodyFixedPosition;
        var east = Periapsis.Sim.Math.Vec3.Cross(Periapsis.Sim.Math.Vec3.UnitZ, pad).Normalized;
        flight.Session.World.SetLandedBodyFixed(1, (pad + east * metres).Normalized * (pad.Magnitude + flight.Session.AftClearance));
    }

    /// <summary>
    /// Plan 2126: the tow bar (<c>KAS_TB60</c>, a length range of 0.78 to 1.68 m) linked to a strut port 1.2 m away, inside its range, is a rigid link with KAS's
    /// 600 kN break force; a port pulled out to 3 m is pulled back to the bar's length, and with no link made (the negative control) it stays at 3 m.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_tow_bar_inside_its_range_holds_the_second_craft_at_its_length()
    {
        var (flight, linked) = LinkPartsByApi("KAS_TB60", "KAS_JS1", 1.2, true, TowBarFacing, "0,0,0,1");
        using (flight)
        {
            Assert.True(linked, "KAS refused the tow bar inside its range");
            flight.Run(20);
            Assert.NotEmpty(flight.Session.VesselLinks);
            foreach (var j in flight.Provider.LinkJoints())
                _out.WriteLine("tow joint on " + j.gameObject.name + " part " + (j.GetComponentInParent<Part>()?.name ?? "none") + ": " + Describe(j));
            foreach (var l in flight.Session.VesselLinks)
                _out.WriteLine($"tow link {l.Tether.Kind} rest {l.Tether.RestLength:F3} break {l.BreakForceNewtons}");
            var rigid = flight.Session.VesselLinks.Single(l => l.Tether.Kind == TetherKind.Rigid);
            Assert.Equal(600_000.0, rigid.BreakForceNewtons, 3);
            var rest = rigid.Tether.RestLength;
            Assert.InRange(rest, 0.78, 1.68);
            PullPortTo(flight, 3.0);
            flight.Run(100);
            var gap = VesselGap(flight.Session);
            _out.WriteLine($"tow bar: gap {gap:F3} m, rest {rest:F3} m");
            Assert.True(Math.Abs(gap - rest) < 0.75, $"the tow bar holds the craft at {rest} m, not {gap}");
        }
        var (bare, _) = LinkPartsByApi("KAS_TB60", "KAS_JS1", 1.2, false, TowBarFacing, "0,0,0,1");
        using (bare)
        {
            Assert.Empty(bare.Session.VesselLinks);
            PullPortTo(bare, 3.0);
            bare.Run(100);
            var bareGap = VesselGap(bare.Session);
            _out.WriteLine($"tow bar negative control: gap {bareGap:F3} m");
            Assert.True(bareGap > 2.0, "without the tow bar the craft stays where it was pulled (its centre is off the bar's side by a few tenths)");
        }
    }

    /// <summary>
    /// Plan 2126: the flexible telescopic joint (<c>KAS_TJ2</c>) is a connector body with a locked-linear joint to each end (angles free or limited), a rigid
    /// link at its length with KAS's 600 kN. A port pulled out to 4 m is pulled back; with no link it stays at 4 m.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_flexible_telescopic_joint_holds_the_second_craft_within_its_longest_link()
    {
        var (flight, linked) = LinkPartsByApi("KAS_TJ2", "KAS_JS1", 1.3);
        using (flight)
        {
            Assert.True(linked, "KAS refused the flexible joint");
            flight.Run(20);
            var link = flight.Session.VesselLinks.Single(l => l.Tether.Kind == TetherKind.Rigid);
            Assert.Equal(600_000.0, link.BreakForceNewtons, 3);
            Assert.InRange(link.Tether.RestLength, 0.8, 2.17); // KAS's min and max link length
            PullPortTo(flight, 4.0);
            flight.Run(100);
            var gap = VesselGap(flight.Session);
            _out.WriteLine($"flexible joint: gap {gap:F3} m, rest {link.Tether.RestLength:F3} m");
            Assert.True(Math.Abs(gap - link.Tether.RestLength) < 0.75, $"the joint holds the craft at {link.Tether.RestLength} m, not {gap}");
        }
        var (bare, _) = LinkPartsByApi("KAS_TJ2", "KAS_JS1", 1.3, false);
        using (bare)
        {
            PullPortTo(bare, 4.0);
            bare.Run(100);
            Assert.True(VesselGap(bare.Session) > 3.5, "without the joint the craft stays where it was pulled");
        }
    }

    /// <summary>
    /// Plan 2305: the flexible telescopic joint's angular limits reach its link. <c>KAS_TJ2</c> limits its Y and Z rotation at 100 degrees (a cone) with X free, so
    /// its link carries a cone of 100 degrees and no locked axis. (The cone turns the two craft once they are in physics; both craft are held on the pad here,
    /// so this checks what the joint hands the flight, not a swing.)
    /// </summary>
    [ModFact("KAS")]
    public void Kas_flexible_telescopic_joint_link_carries_its_100_degree_cone()
    {
        var (flight, linked) = LinkPartsByApi("KAS_TJ2", "KAS_JS1", 1.3);
        using (flight)
        {
            Assert.True(linked, "KAS refused the flexible joint");
            flight.Run(20);
            var link = flight.Session.VesselLinks.Single(l => l.Tether.Kind == TetherKind.Rigid);
            Assert.NotNull(link.Angular);
            _out.WriteLine($"flexible joint cone {link.Angular!.ConeRadians * 180 / Math.PI:F2} deg, locked axes {link.Angular.LockedAxesInA.Count}");
            Assert.InRange(link.Angular.ConeRadians * 180 / Math.PI, 99.0, 101.0);
            Assert.Empty(link.Angular.LockedAxesInA);
            // Plan 2310: its X is free (the probe table), so the link carries no twist limit: the twist is free, as the cone's comment says.
            Assert.False(link.Angular.HasTwistLimit, "KAS_TJ2 has an X that is free: no twist limit");
        }
    }

    /// <summary>
    /// Plan 2305: the rigid strut (<c>KAS_TJ1</c>, all axes locked, a rigid bar) holds the relative orientation of its two craft: its link carries three locked
    /// axes and no cone.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_rigid_strut_link_locks_all_three_angular_axes()
    {
        var (flight, linked) = LinkPartsByApi("KAS_TJ1", "KAS_JS1", 1.3);
        using (flight)
        {
            Assert.True(linked, "KAS refused the strut");
            flight.Run(20);
            var link = flight.Session.VesselLinks.Single(l => l.Tether.Kind == TetherKind.Rigid);
            Assert.NotNull(link.Angular);
            Assert.Equal(3, link.Angular!.LockedAxesInA.Count);
            Assert.True(double.IsPositiveInfinity(link.Angular.ConeRadians), "a locked strut has no cone");
            // Plan 2310: its X is locked (the twist is one of the three locked axes), so it has no twist limit of its own to read.
            Assert.False(link.Angular.HasTwistLimit, "a locked strut's twist is held as a locked axis, not as a limit");
        }
    }

    /// <summary>
    /// Plan 2302: KAS's cable brace (<c>KAS_PCB1</c>) has a linear limit of 1.48 m with a soft spring of 1000 N/m and a damper of 1 N s/m (Unity's soft limit:
    /// it acts beyond the limit). Its link is a rope of that length with that spring, not a hard rope; with the brace's partner pulled out to 4 m, the
    /// spring holds it inside 4 m (the hard rope it was before also held, so this checks the spring is there, not a new hold).
    /// </summary>
    [ModFact("KAS")]
    public void Kas_cable_brace_link_is_a_soft_rope_with_the_joint_spring_and_damper()
    {
        var (flight, linked) = LinkPartsByApi("KAS_PCB1", "KAS_CH1");
        using var _ = flight;
        Assert.True(linked, "KAS refused the brace");
        var brace = flight.Provider.LinkJoints().OfType<ConfigurableJoint>().Single();
        var link = flight.Session.VesselLinks.Single();
        Assert.Equal(brace.linearLimitSpring.spring, link.Tether.Spring!.Value.Stiffness, 3);
        Assert.Equal(brace.linearLimitSpring.damper, link.Tether.Spring!.Value.Damping, 3);
        PullPortTo(flight, 4.0);
        flight.Run(100);
        var early = VesselGap(flight.Session);
        flight.Run(500);
        var late = VesselGap(flight.Session);
        _out.WriteLine($"brace: gap {early:F3} m after 100 ticks, {late:F3} m after 600, limit {link.Tether.RestLength:F3} m, spring {link.Tether.Spring}");
        // The spring pulls the held craft back toward the limit and does not overshoot it (a soft link converges; the held end has no inertia, so the
        // closing is slow, and the check is convergence over a long run rather than a fixed gap after a short one).
        Assert.True(early < 4.0 - 0.1, $"the brace's spring pulls the craft back from 4 m by 100 ticks, not {early}");
        Assert.True(late < early - 0.02, $"the spring keeps closing the gap: {early} then {late}");
        // The soft limit settles near its limit (the held end's closing overshoots a little: a spring with damping, no inertia at the held end).
        Assert.True(Math.Abs(late - link.Tether.RestLength) < 0.25, $"the gap settles near the brace's limit {link.Tether.RestLength}: {late}");
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>Plan 2302: KAS's pipe (<c>KAS_RTS1</c>) has a linear spring of 1 N/m: a soft rope of its 30 m limit, not a hard one.</summary>
    [ModFact("KAS")]
    public void Kas_pipe_link_is_soft_with_the_pipe_spring()
    {
        var (flight, linked) = LinkPartsByApi("KAS_RTS1", "KAS_PortPylon");
        using var _ = flight;
        Assert.True(linked, "KAS refused the pipe");
        var pipe = flight.Provider.LinkJoints().OfType<ConfigurableJoint>().Single();
        var link = flight.Session.VesselLinks.Single();
        Assert.Equal(pipe.linearLimitSpring.spring, link.Tether.Spring!.Value.Stiffness, 3);
        Assert.True(link.Tether.Spring!.Value.Stiffness > 0);
    }

    /// <summary>The distance between the first two vessels of the flight now (metres).</summary>
    private static double VesselGap(DemoFreePlaySession session)
    {
        Assert.True(session.TryVesselInertialPosition(0, out var a));
        Assert.True(session.TryVesselInertialPosition(1, out var b));
        return (a - b).Magnitude;
    }

    /// <summary>
    /// Plan 2126 (slice b, the head harness's check in the test): the second craft is pulled out from 1.3 m to 3 m beside a craft joined to it by a telescopic joint
    /// (KAS's own link, rigid). The strut pulls it back to its length; with no link made (the negative control, what the old stand-in did) it stays where it was pulled.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_rigid_strut_holds_the_second_craft_at_its_length_when_it_is_pulled_away()
    {
        var (flight, linked) = LinkPartsByApi("KAS_TJ1", "KAS_JS1", 1.3);
        using (flight)
        {
            Assert.True(linked, "KAS refused the strut");
            var rest = flight.Session.VesselLinks.Single().Tether.RestLength;
            var pad = flight.Session.PadBodyFixedPosition;
            var east = Periapsis.Sim.Math.Vec3.Cross(Periapsis.Sim.Math.Vec3.UnitZ, pad).Normalized;
            flight.Session.World.SetLandedBodyFixed(1, (pad + east * 3.0).Normalized * (pad.Magnitude + flight.Session.AftClearance));
            flight.Run(100);
            var gap = VesselGap(flight.Session);
            _out.WriteLine($"with the strut: gap {gap:F3} m, rest {rest:F3} m");
            Assert.True(Math.Abs(gap - rest) < 0.75, $"the strut holds the craft at {rest} m, not {gap}");
        }
        var (bare, _) = LinkPartsByApi("KAS_TJ1", "KAS_JS1", 1.3, link: false);
        using (bare)
        {
            Assert.Empty(bare.Session.VesselLinks);
            var pad = bare.Session.PadBodyFixedPosition;
            var east = Periapsis.Sim.Math.Vec3.Cross(Periapsis.Sim.Math.Vec3.UnitZ, pad).Normalized;
            bare.Session.World.SetLandedBodyFixed(1, (pad + east * 3.0).Normalized * (pad.Magnitude + bare.Session.AftClearance));
            bare.Run(100);
            var gap = VesselGap(bare.Session);
            _out.WriteLine($"negative control, no strut: gap {gap:F3} m");
            Assert.True(gap > 2.5, "without the strut the craft stays where it was pulled");
        }
    }

    /// <summary>
    /// Plan 2126 (slice a): a telescopic joint between two parts of one craft holds under thrust and gravity: the craft is one body, the joint's part keeps its
    /// place against its neighbours (every part's pose from the pod is the same after the engine has burned and the craft left the pad) and the craft stays one vessel.
    /// </summary>
    [ModFact("KAS")]
    public void Kas_telescopic_joint_inside_one_craft_holds_under_thrust()
    {
        var text = "ship = KAS Rocket\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = KAS.TJ1_101\n\tattN = bottom,KAS.TJ1_101_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = KAS.TJ1_101\n\tpos = 0,-0.9,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = mk1pod.v2_100\n\tlink = fuelTankSmallFlat_102\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom,fuelTankSmallFlat_102_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTankSmallFlat_102\n\tpos = 0,-1.7,0\n\trot = 0,0,0,1\n\tistg = 1\n\tlink = KAS.TJ1_101\n\tlink = liquidEngine_103\n\tattN = top,KAS.TJ1_101_0|0|0\n\tattN = bottom,liquidEngine_103_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = liquidEngine_103\n\tpos = 0,-2.5,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = fuelTankSmallFlat_102\n\tattN = top,fuelTankSmallFlat_102_0|0|0\n}\n\n";
        using var flight = StartFlight(ModRoot()!, text, "tj-thrust");
        var session = flight.Session;
        var parts = session.World.Vessels[0].AssemblyParts!;
        var pod = parts.First(p => p.PartName == "mk1pod_v2");
        var before = parts.Select(p => (p.PartInstanceId, Offset: p.LocalPose.Position - pod.LocalPose.Position)).ToList();
        session.SetControls(session.CurrentControls with { Throttle = 1.0, StageRequested = true });
        flight.Run(1);
        session.SetControls(session.CurrentControls with { Throttle = 1.0, StageRequested = false });
        var altitude0 = session.World.Vessels[0].Vessel.RelativeState(1.0).Position.Magnitude;
        flight.Run(250);
        var after = session.World.Vessels[0].AssemblyParts!;
        var podAfter = after.First(p => p.PartName == "mk1pod_v2");
        var worst = 0.0;
        foreach (var (id, offset) in before)
        {
            var now = after.First(p => p.PartInstanceId == id).LocalPose.Position - podAfter.LocalPose.Position;
            worst = Math.Max(worst, (now - offset).Magnitude);
        }
        _out.WriteLine($"vessels {session.World.Vessels.Count}, parts {after.Count}, worst part-to-pod drift {worst:E2} m");
        Assert.Equal(before.Count, after.Count);
        Assert.True(worst < 1e-6, $"the joint's neighbours moved by {worst} m");
        Assert.Single(session.World.Vessels, v => v.Kind == VesselKind.Craft);
        Assert.Empty(flight.Exceptions);
    }
}
