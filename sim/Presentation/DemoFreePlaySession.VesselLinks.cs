// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 1755: a link the flight holds between two vessels, or between one vessel and a fixed point of its body (an anchor). The link is a
/// <see cref="VesselTether"/> on the vessels' physics states; it is identified by the vessels' ids (<c>Pid</c>), so it follows a vessel whose index moves.
/// </summary>
public sealed class VesselLink
{
    internal VesselLink(string pidA, string? pidB, Vec3 anchor, VesselTether tether)
    {
        PidA = pidA;
        PidB = pidB;
        Anchor = anchor;
        Tether = tether;
    }

    /// <summary>The id of the first vessel.</summary>
    public string PidA { get; }

    /// <summary>The id of the second vessel, or null when the link is anchored to <see cref="Anchor"/>.</summary>
    public string? PidB { get; }

    /// <summary>The fixed point the link holds one end to, in the physics frame (m); used only when <see cref="PidB"/> is null.</summary>
    public Vec3 Anchor { get; }

    /// <summary>The link's solver: its kind and rest length.</summary>
    public VesselTether Tether { get; }

    /// <summary>Plan 2120: the instance id of the part of vessel A the link is tied to (null: the vessel's centre of mass).</summary>
    public string? PartA { get; internal set; }

    /// <summary>Plan 2120: the instance id of the part of vessel B the link is tied to (null: the vessel's centre of mass).</summary>
    public string? PartB { get; internal set; }

    /// <summary>Plan 2122: the link's end on part <see cref="PartA"/>, from the part's origin in the assembly frame (m): a cable's end at the winch's node.</summary>
    public Vec3 OffsetA { get; internal set; }

    /// <summary>Plan 2122: the link's end on part <see cref="PartB"/>, from the part's origin in the assembly frame (m): at the hook's node.</summary>
    public Vec3 OffsetB { get; internal set; }

    /// <summary>Plan 2126: the force (N) the link breaks at: when the force it holds in a physics tick exceeds this the flight removes it. Infinity: never.</summary>
    public double BreakForceNewtons { get; internal set; } = double.PositiveInfinity;

    /// <summary>Plan 2126: the force (N) the link broke at; zero while it has not broken.</summary>
    public double BrokenAtNewtons { get; internal set; }

    /// <summary>Plan 2126: the largest force (N) the link has held in one physics tick (what a test reads against the break force).</summary>
    public double PeakForceNewtons { get; internal set; }

    /// <summary>Plan 2305: the link's angular limits (a joint's cone, its locked axes), or null: the link turns nothing.</summary>
    public VesselAngularLink? Angular { get; internal set; }

}

public sealed partial class DemoFreePlaySession : IExternalVesselLinks
{
    private readonly List<VesselLink> _vesselLinks = new();

    /// <summary>Plan 1755: the links the flight holds (cables, struts between craft). Each acts on the physics ticks in which both of its ends are in physics.</summary>
    public IReadOnlyList<VesselLink> VesselLinks => _vesselLinks;

    /// <summary>
    /// Plan 1755: links vessel <paramref name="indexA"/> to vessel <paramref name="indexB"/>. Returns null when either index is not a vessel or they are
    /// the same vessel.
    /// </summary>
    public VesselLink? LinkVessels(int indexA, int indexB, TetherKind kind, double restLength)
    {
        if (indexA == indexB || !IsLinkableVessel(indexA) || !IsLinkableVessel(indexB))
            return null;
        var link = new VesselLink(PidOf(indexA), PidOf(indexB), Vec3.Zero, new VesselTether(kind, restLength));
        _vesselLinks.Add(link);
        return link;
    }

    /// <summary>Plan 1755: links vessel <paramref name="index"/> to a fixed point of the physics frame (a winch anchored to the ground). Null when the index is not a vessel.</summary>
    public VesselLink? LinkVesselToAnchor(int index, Vec3 anchor, TetherKind kind, double restLength)
    {
        if (!IsLinkableVessel(index))
            return null;
        var link = new VesselLink(PidOf(index), null, anchor, new VesselTether(kind, restLength));
        _vesselLinks.Add(link);
        return link;
    }

    /// <summary>Plan 1755: removes a link. False when it was not held.</summary>
    public bool RemoveVesselLink(VesselLink link) => _vesselLinks.Remove(link);

    /// <summary>
    /// Plan 1760: links the vessels with pids <paramref name="pidA"/> and <paramref name="pidB"/> (the keys a provider names them by). A rest length of zero
    /// or less is the distance the two have now. Null when a pid names no vessel of the flight or they are the same vessel.
    /// </summary>
    public VesselLink? LinkVessels(string pidA, string pidB, TetherKind kind, double restLength)
    {
        var a = IndexOfPid(pidA);
        var b = IndexOfPid(pidB);
        if (a < 0 || b < 0)
            return null;
        if (restLength <= 0)
            restLength = TryVesselInertialPosition(a, out var pa) && TryVesselInertialPosition(b, out var pb) ? (pa - pb).Magnitude : 0.0;
        return LinkVessels(a, b, kind, restLength);
    }

    /// <summary>Plan 1760: removes the link between the vessels with pids <paramref name="pidA"/> and <paramref name="pidB"/> (either order). False when none is held.</summary>
    public bool RemoveVesselLink(string pidA, string pidB)
    {
        var link = _vesselLinks.Find(l => l.PidB is { } b && (l.PidA == pidA && b == pidB || l.PidA == pidB && b == pidA));
        return link is not null && _vesselLinks.Remove(link);
    }

    private int IndexOfPid(string? pid)
    {
        if (string.IsNullOrEmpty(pid))
            return -1;
        for (var i = 0; i < World.Vessels.Count; i++)
            if (string.Equals(World.Vessels[i].Pid, pid, StringComparison.Ordinal))
                return i;
        return -1;
    }

    /// <summary>Plan 2120: whether a rope tied to parts (a cable between a winch and a hook) joins vessels <paramref name="a"/> and <paramref name="b"/>.</summary>
    private bool IsRopedTo(int a, int b)
    {
        if (_vesselLinks.Count == 0 || a < 0 || b < 0 || a >= World.Vessels.Count || b >= World.Vessels.Count)
            return false;
        var pidA = World.Vessels[a].Pid;
        var pidB = World.Vessels[b].Pid;
        foreach (var link in _vesselLinks)
            if (link.PartA is not null && link.Tether.Kind == TetherKind.Rope
                && (link.PidA == pidA && link.PidB == pidB || link.PidA == pidB && link.PidB == pidA))
                return true;
        return false;
    }

    /// <summary>Plan 1760: the links a provider holds, by the handle the session gave it.</summary>
    private readonly Dictionary<int, VesselLink> _linkHandles = new();
    private int _nextLinkHandle = 1;

    int? IExternalVesselLinks.Link(string vesselKeyA, string vesselKeyB, TetherKind kind, double restLength)
    {
        if (LinkVessels(vesselKeyA, vesselKeyB, kind, restLength) is not { } link)
            return null;
        var handle = _nextLinkHandle++;
        _linkHandles[handle] = link;
        return handle;
    }

    int? IExternalVesselLinks.Link(string vesselKeyA, string vesselKeyB, TetherKind kind, double restLength, string? partIdA, string? partIdB)
    {
        if (LinkVessels(vesselKeyA, vesselKeyB, kind, restLength) is not { } link)
            return null;
        link.PartA = partIdA;
        link.PartB = partIdB;
        // Plan 2257: a rigid link tied to parts with no rest length given is as long as its two ends are now. LinkVessels measured the vessels' centres,
        // which a tow bar's ends do not sit on: the 2.0 m tow bar's ends were 1.655 m apart at the link, the solver pulled them out to the centres' 2.0 m, past
        // KAS's 1.68 m range, and KAS refused to make the joint again on resume.
        if (restLength <= 0 && kind == TetherKind.Rigid && partIdA is not null && partIdB is not null)
        {
            var ends = AnchoredDistance(vesselKeyA, partIdA, vesselKeyB, partIdB);
            if (ends > 0)
                link.Tether.SetRestLength(ends);
        }
        var handle = _nextLinkHandle++;
        _linkHandles[handle] = link;
        return handle;
    }

    /// <summary>
    /// Plan 2257: the distance now between the two ends of a link tied to parts: each vessel's centre plus the offset of its part (the solver's own ends,
    /// <see cref="LinkAnchorOffset"/>). NaN when a vessel is not in the flight.
    /// </summary>
    private double AnchoredDistance(string pidA, string partIdA, string pidB, string partIdB)
    {
        var a = IndexOfPid(pidA);
        var b = IndexOfPid(pidB);
        if (a < 0 || b < 0 || !TryVesselInertialPosition(a, out var pa) || !TryVesselInertialPosition(b, out var pb))
            return double.NaN;
        return (pa + LinkAnchorOffset(a, partIdA, Vec3.Zero) - (pb + LinkAnchorOffset(b, partIdB, Vec3.Zero))).Magnitude;
    }

    int? IExternalVesselLinks.Link(string vesselKeyA, string vesselKeyB, TetherKind kind, double restLength, string? partIdA, string? partIdB,
        (double X, double Y, double Z) offsetA, (double X, double Y, double Z) offsetB)
    {
        var handle = ((IExternalVesselLinks)this).Link(vesselKeyA, vesselKeyB, kind, restLength, partIdA, partIdB);
        if (handle is { } h && _linkHandles.TryGetValue(h, out var link))
        {
            link.OffsetA = new Vec3(offsetA.X, offsetA.Y, offsetA.Z);
            link.OffsetB = new Vec3(offsetB.X, offsetB.Y, offsetB.Z);
        }
        return handle;
    }

    bool IExternalVesselLinks.Unlink(int handle) => _linkHandles.Remove(handle, out var link) && RemoveVesselLink(link);

    /// <summary>Plan 2302: a mod's joint limit with a spring and damper makes its link soft (Unity's soft limit); zero stiffness keeps it hard.</summary>
    void IExternalVesselLinks.SetLinkSpring(int handle, double stiffnessNewtonsPerMetre, double dampingNewtonSecondsPerMetre)
    {
        if (_linkHandles.TryGetValue(handle, out var link))
            link.Tether.SetSpring(new TetherSpring(stiffnessNewtonsPerMetre, dampingNewtonSecondsPerMetre));
    }

    /// <summary>
    /// Plan 2305: a mod's joint sets the angular limits of its link (a cone about each end's rest link direction, and the locked axes, given in vessel A's
    /// frame). The rest geometry is the link as it is now: the link direction from each end's point, and each craft's orientation. Nothing is set for a link
    /// with no cone, no twist limit and no locked axis. A link that ends on an anchor has no second craft to turn, so it gets none.
    /// Plan 2310: and the twist limit (<see cref="VesselAngularLink.TwistLowRadians"/> and the rest), read the same way.
    /// </summary>
    void IExternalVesselLinks.SetLinkAngular(int handle, double coneRadians, IReadOnlyList<(double X, double Y, double Z)> lockedAxesInA,
        double twistLowRadians, double twistHighRadians, double twistSpring, double twistDamping)
    {
        if (!_linkHandles.TryGetValue(handle, out var link))
            return;
        var twisted = !double.IsNegativeInfinity(twistLowRadians) || !double.IsPositiveInfinity(twistHighRadians);
        if (link.PidB is null || (!double.IsFinite(coneRadians) && lockedAxesInA.Count == 0 && !twisted))
        {
            link.Angular = null;
            return;
        }
        var indexA = IndexOfPid(link.PidA);
        var indexB = IndexOfPid(link.PidB);
        if (indexA < 0 || indexB < 0 || !TryLinkEnd(link.PidA, out _, out var bodyA, out _, out _) || !TryLinkEnd(link.PidB, out _, out var bodyB, out _, out _))
            return;
        var endA = bodyA.Position + LinkAnchorOffset(indexA, link.PartA, link.OffsetA);
        var endB = bodyB.Position + LinkAnchorOffset(indexB, link.PartB, link.OffsetB);
        var between = endB - endA;
        if (between.Magnitude < VesselTether.MinimumLength)
            return;
        var direction = between.Normalized;
        var restA = LinkEndOrientation(indexA);
        var restB = LinkEndOrientation(indexB);
        var locked = new Vec3[lockedAxesInA.Count];
        for (var i = 0; i < locked.Length; i++)
            locked[i] = new Vec3(lockedAxesInA[i].X, lockedAxesInA[i].Y, lockedAxesInA[i].Z).Normalized;
        // Both ends' link axes are the link's direction at the moment it was made (the cone is the angle between them).
        link.Angular = new VesselAngularLink(restA.Conjugate.Rotate(direction), restB.Conjugate.Rotate(direction), restA, restB, coneRadians, locked,
            twistLowRadians, twistHighRadians, twistSpring, twistDamping);
    }

    /// <summary>
    /// Plan 2305, live since plan 2310: the scalar moment of inertia of vessel <paramref name="index"/>'s craft (kg m²), as the flight's own dynamics take it,
    /// read at the vessel's current parts. The primary vessel reads the held sums (<see cref="MassOf"/>, which follow its fuel and its lost parts). Another
    /// vessel's sum is kept for its part list (a list is replaced, never edited, when its masses change), so it is summed again only when its list changed.
    /// Zero when the vessel has no parts; otherwise at least 0.1 (the flight's own floor).
    /// </summary>
    public double LinkInertiaOf(int index)
    {
        if (index < 0 || index >= World.Vessels.Count || World.Vessels[index].AssemblyParts is not { Count: > 0 } parts)
            return 0;
        var inertia = index == PrimaryVesselIndex
            ? MassOf(parts).Inertia
            : _linkInertiaByParts.GetValue(parts, list => new StrongBox<double>(MomentOfInertia.Compute(list, CraftAssembly.ComputeCom(list), _partExtentsByPartName))).Value;
        return inertia > 0 ? System.Math.Max(0.1, inertia) : 0;
    }

    /// <summary>Plan 2310: the inertia of a neighbour's part list, keyed by the list (see <see cref="LinkInertiaOf"/>); a list that is gone takes its entry with it.</summary>
    private readonly ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, StrongBox<double>> _linkInertiaByParts = new();

    /// <summary>
    /// Plan 2305: the orientation of vessel <paramref name="index"/> as a link end sees it: the primary's effective attitude, a held craft's pose on the
    /// ground, or a neighbour's attitude (identity when it has none).
    /// </summary>
    private Quat LinkEndOrientation(int index)
    {
        if (index == PrimaryVesselIndex)
            return EffectiveAttitude;
        var entry = World.Vessels[index];
        return entry.LandedBodyFixed is not null
            ? HeldPieceAt(index, FindBody(World, entry.Vessel.DominantBodyId), LinkTime()).Attitude
            : entry.Attitude ?? Quat.Identity;
    }

    /// <summary>
    /// Plan 2305: one end of an angular link as the solver sees it: its orientation, its world angular velocity and its inverse inertia. A held end (not in
    /// physics, or the primary without attitude dynamics) has zero inverse inertia and no spin, so the other end takes the whole couple.
    /// </summary>
    private AngularBody LinkAngularEnd(int index, bool free)
    {
        var orientation = LinkEndOrientation(index);
        if (!free || index < 0 || index >= World.Vessels.Count)
            return new AngularBody { Orientation = orientation, AngularVelocity = Vec3.Zero, InverseInertia = 0 };
        // Plan 2310: the inertia is the craft's current one (LinkInertiaOf reads the held sums: no part is summed here unless the craft's parts changed).
        var inertia = LinkInertiaOf(index);
        var inverse = inertia > 0 ? 1.0 / inertia : 0;
        if (index == PrimaryVesselIndex)
        {
            if (!AttitudeDynamicsAvailable() || _attitude is not { } primary)
                return new AngularBody { Orientation = orientation, AngularVelocity = Vec3.Zero, InverseInertia = 0 };
            return new AngularBody { Orientation = primary.Orientation, AngularVelocity = primary.Orientation.Rotate(primary.AngularVelocity), InverseInertia = inverse };
        }
        var spin = World.Vessels[index].AngularVelocity ?? Vec3.Zero;
        return new AngularBody { Orientation = orientation, AngularVelocity = orientation.Rotate(spin), InverseInertia = inverse };
    }

    /// <summary>
    /// Plan 2305: writes a free end's turn back after the angular solve: the primary's attitude state (and the flight that holds it), a neighbour's
    /// attitude and spin. A held end is not written.
    /// </summary>
    private void StoreLinkAngularEnd(int index, bool free, AngularBody body)
    {
        if (!free || body.InverseInertia <= 0 || index < 0 || index >= World.Vessels.Count)
            return;
        var spin = body.Orientation.Conjugate.Rotate(body.AngularVelocity);
        if (index == PrimaryVesselIndex)
        {
            _attitude = new AttitudeState(body.Orientation, spin);
            _flight = _flight?.WithAttitude(_attitude);
            return;
        }
        World.SetAttitudeState(index, body.Orientation, spin.SqrMagnitude > 0 ? spin : null);
    }

    private bool IsLinkableVessel(int index) =>
        index >= 0 && index < World.Vessels.Count && !string.IsNullOrEmpty(World.Vessels[index].Pid);

    private string PidOf(int index) => World.Vessels[index].Pid ?? string.Empty;

    /// <summary>
    /// Plan 1755: the physics state of a vessel by id, when it is in physics this tick (the primary, or a neighbour in the unpacked bubble). Null for a
    /// vessel on rails, which a link does not act on.
    /// </summary>
    private bool TryLinkedPhysics(string pid, out int index, out PhysicsState state)
    {
        index = -1;
        state = default;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (!string.Equals(World.Vessels[i].Pid, pid, StringComparison.Ordinal))
                continue;
            index = i;
            if (i == PrimaryVesselIndex)
            {
                if (_flight?.ActivePhysics is not { } primary)
                    return false;
                state = primary;
                return true;
            }
            return _unpacked.TryGetValue(i, out state);
        }
        return false;
    }

    /// <summary>
    /// Plan 1755: writes a vessel's physics state back where it was read (the primary's flight, a neighbour's unpacked state).
    /// </summary>
    private void StoreLinkedPhysics(int index, PhysicsState state)
    {
        if (index == PrimaryVesselIndex)
        {
            if (_flight is not { } flight)
                return;
            _flight = FlightSession.FromPhysics(state, flight.Policy, flight.Name).WithAttitude(flight.Attitude ?? _attitude);
        }
        else
            _unpacked[index] = state;
    }

    /// <summary>
    /// Plan 1812: one end of a link as the solver sees it. A vessel in physics is a free end (the rope moves it, <paramref name="free"/> true, its physics
    /// state in <paramref name="state"/>). A vessel held on the ground (<c>LandedBodyFixed</c>, not in physics) is a fixed end: its body-fixed point,
    /// carried round by the body, with the surface's velocity and inverse mass zero, so the rope pulls the other end only. A vessel on rails with no
    /// hold is no end at all (false): the link does nothing to it.
    /// </summary>
    private bool TryLinkEnd(string pid, out int index, out TetherBody body, out bool free, out PhysicsState state)
    {
        if (TryLinkedPhysics(pid, out index, out state))
        {
            body = TetherBodyOf(state);
            // A craft on the pad deck is pinned there by the surface hold (PinToPad) after every step, so the rope cannot move it: it is a fixed end.
            if (index == PrimaryVesselIndex && IsOnPadDeck(state))
                body.InverseMass = 0;
            free = true;
            return true;
        }
        body = default;
        free = false;
        if (index < 0 || World.Vessels[index].LandedBodyFixed is null)
            return false;
        var bodyRecord = FindBody(World, World.Vessels[index].Vessel.DominantBodyId);
        var (position, _) = HeldPieceAt(index, bodyRecord, LinkTime());
        // A craft held on the ground is moved along it by the rope (StoreLinkEnd), by its own mass.
        var massKg = World.Vessels[index].Inventory?.TotalMassKg ?? 0;
        body = new TetherBody
        {
            Position = position,
            Velocity = BodyFixedFrame.SurfaceVelocity(position, bodyRecord.RotationPeriod),
            InverseMass = massKg > 0 ? 1.0 / massKg : 1.0,
        };
        return true;
    }

    /// <summary>
    /// Plan 1812: writes one end back after the solve. A free end (in physics) gets its physics state; a held end keeps its radius on the ground and its
    /// new place along it (its body-fixed point). An end with inverse mass zero is fixed and is not written.
    /// </summary>
    private void StoreLinkEnd(int index, bool free, PhysicsState state, TetherBody body)
    {
        if (index < 0 || body.InverseMass <= 0)
            return;
        if (free)
        {
            StoreLinkedPhysics(index, state with { Position = body.Position, Velocity = body.Velocity });
            return;
        }
        var held = World.Vessels[index].LandedBodyFixed;
        if (held is not { } fixedPoint)
            return;
        var bodyRecord = FindBody(World, World.Vessels[index].Vessel.DominantBodyId);
        var onGround = body.Position.Normalized * fixedPoint.Magnitude;
        World.SetLandedBodyFixed(index, BodyFixedFrame.FromInertial(onGround, bodyRecord.RotationAngleAt(LinkTime())));
    }

    /// <summary>
    /// Plan 1877: the time a link's held end is placed at. The rope solves in the step that has just advanced the primary's physics state, and that state
    /// is one tick ahead of the world clock until the step commits. A held craft turns with its body (175 m/s at a Kerbin-sized pad), so placing
    /// it at the world clock put it 5.8 m (one tick of turn) behind the free end: the rope measured 2.2 m where the craft were 8 m apart, and never pulled.
    /// </summary>
    private double LinkTime() => _flight?.ActivePhysics?.UniversalTime ?? World.UniversalTime;

    /// <summary>
    /// Plan 1812: a vessel's body-relative position (the frame the physics states use) whatever its state: in physics, held on the ground, or on rails.
    /// </summary>
    private bool TryRelativePosition(string pid, out int index, out Vec3 relative)
    {
        relative = Vec3.Zero;
        index = -1;
        if (TryLinkedPhysics(pid, out index, out var state))
        {
            relative = state.Position;
            return true;
        }
        if (index < 0)
            return false;
        var vessel = World.Vessels[index];
        if (vessel.LandedBodyFixed is not null)
        {
            relative = HeldPieceAt(index, FindBody(World, vessel.Vessel.DominantBodyId), LinkTime()).Position;
            return true;
        }
        relative = vessel.Vessel.RelativeState(FindBody(World, vessel.Vessel.DominantBodyId).Mu).Position;
        return true;
    }

    /// <summary>
    /// Plan 2247: whether a rope joins the controlled craft to another vessel (not an anchor). Such a rope acts only between two ends in physics, so the
    /// controlled craft stays in physics while it holds (no rails warp: the rails branch returns before this is asked), and the neighbour with it
    /// (<see cref="LinkedToPrimary"/>). A coasting craft otherwise hands back to rails and the pair would never pull together (plan 2245).
    /// </summary>
    private bool PrimaryLinkedToVessel() =>
        _vesselLinks.Count > 0 && World.Vessels.Count > PrimaryVesselIndex && VesselLinkJoinsAnyVessel(_vesselLinks, PidOf(PrimaryVesselIndex));

    /// <summary>Plan 2247: whether vessel <paramref name="index"/> is joined to the controlled craft by a rope (<see cref="PrimaryLinkedToVessel"/>).</summary>
    private bool LinkedToPrimary(int index) =>
        _vesselLinks.Count > 0 && index != PrimaryVesselIndex && World.Vessels.Count > PrimaryVesselIndex && VesselLinkJoins(_vesselLinks, PidOf(PrimaryVesselIndex), PidOf(index));

    /// <summary>
    /// Plan 2252: whether a link holds two neighbours (neither the controlled craft) that are both in the load range of it. Such a pair is in physics
    /// while no rails warp runs (<see cref="MaintainNearbyPhysics"/> unpacks both; the rails branch packs both), so its rope acts between two ends in
    /// physics. The controlled craft is then in physics too: its coasting path runs the neighbours' step only from the powered path.
    /// </summary>
    private bool LinkedNeighbourPairInLoad()
    {
        if (_vesselLinks.Count == 0 || World.Vessels.Count <= PrimaryVesselIndex || !TryGetPrimaryRelativeState(out var self, out var body))
            return false;
        var primary = PidOf(PrimaryVesselIndex);
        foreach (var link in _vesselLinks)
            if (IsNeighbourLink(link, primary) && link.PidB is { } other && NeighbourPairWithinLoad(NeighbourDistance(link.PidA, self.Position, body.Id),
                NeighbourDistance(other, self.Position, body.Id), ExternalModules.LoadRangeMetres))
                return true;
        return false;
    }

    /// <summary>Plan 2252: whether neighbour vessel <paramref name="index"/> is kept in physics with its rope partner (<see cref="LinkedNeighbourPairInLoad"/>).</summary>
    private bool NeighbourKeptInLoad(int index, Vec3 self, int bodyId)
    {
        if (_vesselLinks.Count == 0 || index == PrimaryVesselIndex || index >= World.Vessels.Count || World.Vessels.Count <= PrimaryVesselIndex)
            return false;
        var pid = World.Vessels[index].Pid;
        var primary = PidOf(PrimaryVesselIndex);
        foreach (var link in _vesselLinks)
        {
            if (!IsNeighbourLink(link, primary) || pid is null)
                continue;
            var other = link.PidA == pid ? link.PidB : link.PidB == pid ? link.PidA : null;
            if (other is not null && NeighbourPairWithinLoad(NeighbourDistance(pid, self, bodyId), NeighbourDistance(other, self, bodyId), ExternalModules.LoadRangeMetres))
                return true;
        }
        return false;
    }

    /// <summary>Plan 2252: the distance (m) of vessel <paramref name="pid"/> from <paramref name="self"/> in body <paramref name="bodyId"/>; infinity when it is not on that body.</summary>
    private double NeighbourDistance(string pid, Vec3 self, int bodyId)
    {
        var index = IndexOfPid(pid);
        if (index < 0 || World.Vessels[index].Vessel.DominantBodyId != bodyId || !TryRelativePosition(pid, out _, out var at))
            return double.PositiveInfinity;
        return (at - self).Magnitude;
    }

    /// <summary>Plan 2252: whether a rope keeps the controlled craft or a neighbour pair in physics now (the one rule the powered path, the rails entry and the rate use).</summary>
    private bool LinkKeepsPhysics() => PrimaryLinkedToVessel() || LinkedNeighbourPairInLoad();

    /// <summary>
    /// Plan 2252: whether <paramref name="link"/> joins two vessels, neither of them the controlled craft (<paramref name="primaryPid"/>). Such a link is a
    /// neighbour pair: it keeps both in physics while they are in the load range, and none of it runs while the controlled craft is elsewhere.
    /// </summary>
    internal static bool IsNeighbourLink(VesselLink link, string? primaryPid) =>
        !string.IsNullOrEmpty(primaryPid) && link.PidA.Length > 0 && link.PidB is { Length: > 0 } other && link.PidA != primaryPid && other != primaryPid;

    /// <summary>
    /// Plan 2252: whether a neighbour pair is in the load range: both distances from the controlled craft (m) within <paramref name="loadRange"/>. The pair is
    /// kept or packed as one, so a neighbour whose partner is out of range is out of range too.
    /// </summary>
    internal static bool NeighbourPairWithinLoad(double distanceA, double distanceB, double loadRange) => distanceA <= loadRange && distanceB <= loadRange;

    /// <summary>Plan 2247: whether a rope in <paramref name="links"/> has vessel <paramref name="pid"/> at one end and another vessel at the other (no anchor).</summary>
    internal static bool VesselLinkJoinsAnyVessel(IEnumerable<VesselLink> links, string? pid)
    {
        if (string.IsNullOrEmpty(pid))
            return false;
        foreach (var link in links)
            if (link.PidB is { Length: > 0 } other && (link.PidA == pid || other == pid))
                return true;
        return false;
    }

    /// <summary>Plan 2247: whether a rope in <paramref name="links"/> joins vessels <paramref name="pidA"/> and <paramref name="pidB"/> (in either order).</summary>
    internal static bool VesselLinkJoins(IEnumerable<VesselLink> links, string? pidA, string? pidB)
    {
        if (string.IsNullOrEmpty(pidA) || string.IsNullOrEmpty(pidB))
            return false;
        foreach (var link in links)
            if (link.PidB is { } other && ((link.PidA == pidA && other == pidB) || (link.PidA == pidB && other == pidA)))
                return true;
        return false;
    }

    /// <summary>
    /// Plan 1812: whether a link that names vessel <paramref name="index"/> is stretched past its rest length now. The primary at rest on rails is not
    /// in physics, so a link cannot act on it; a stretched link wakes it (the flight's rule for a craft that needs physics, as a firing RCS does).
    /// </summary>
    private bool VesselLinkStretchedFor(int index)
    {
        if (index < 0 || index >= World.Vessels.Count || string.IsNullOrEmpty(World.Vessels[index].Pid))
            return false;
        var pid = World.Vessels[index].Pid!;
        foreach (var link in _vesselLinks)
        {
            if (link.PidA != pid && link.PidB != pid)
                continue;
            if (!TryRelativePosition(link.PidA, out _, out var a))
                continue;
            if (link.PidB is null)
            {
                if ((a - link.Anchor).Magnitude > link.Tether.RestLength + 1e-6)
                    return true;
                continue;
            }
            if (!TryRelativePosition(link.PidB, out _, out var b))
                continue;
            if ((a - b).Magnitude > link.Tether.RestLength + 1e-6)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Plan 1755: steps every link once, after the vessels have moved this tick. A link acts when at least one of its ends is free (in physics); a
    /// vessel held on the ground is a fixed end (plan 1812, <see cref="TryLinkEnd"/>), and a vessel on rails with no hold is not an end. An anchored end
    /// has inverse mass zero, so the free vessel takes the whole correction.
    /// </summary>
    private void ApplyVesselLinks(double deltaTime)
    {
        List<VesselLink>? broken = null;
        foreach (var link in _vesselLinks)
        {
            if (!TryLinkEnd(link.PidA, out var indexA, out var bodyA, out var freeA, out var stateA))
                continue;
            var bodyB = default(TetherBody);
            var indexB = -1;
            var freeB = false;
            PhysicsState stateB = default;
            if (link.PidB is null)
            {
                bodyB = new TetherBody { Position = link.Anchor, Velocity = Vec3.Zero, InverseMass = 0 };
            }
            else
            {
                if (!TryLinkEnd(link.PidB, out indexB, out bodyB, out freeB, out stateB))
                    continue;
            }
            // Plan 2120: a rope tied to a part is measured between the two parts (a hook hangs the cable's length below its winch), so each end's
            // position moves to its part's for the solve and back after it (the correction moves the vessel's centre, the offset is kept).
            var offsetA = LinkAnchorOffset(indexA, link.PartA, link.OffsetA);
            var offsetB = link.PidB is null ? Vec3.Zero : LinkAnchorOffset(indexB, link.PartB, link.OffsetB);
            // Plan 2120: a piece that came to rest on the ground with a rope pulling it up and away is lifted by it, as a hook is when the winch reels in:
            // it leaves its hold and is a free body again (a part lying on the ground stays held; only a taut rope with the other end above it wakes one).
            if (link.PidB is not null && link.Tether.Kind == TetherKind.Rope)
            {
                if (!freeA && TryWakeHeldForRope(indexA, bodyA.Position + offsetA, bodyB.Position + offsetB, link.Tether.RestLength)
                    && TryLinkEnd(link.PidA, out indexA, out bodyA, out freeA, out stateA))
                    offsetA = LinkAnchorOffset(indexA, link.PartA, link.OffsetA);
                if (!freeB && TryWakeHeldForRope(indexB, bodyB.Position + offsetB, bodyA.Position + offsetA, link.Tether.RestLength)
                    && TryLinkEnd(link.PidB, out indexB, out bodyB, out freeB, out stateB))
                    offsetB = LinkAnchorOffset(indexB, link.PartB, link.OffsetB);
            }
            if (bodyA.InverseMass <= 0 && bodyB.InverseMass <= 0)
                continue; // two fixed ends (a pad-deck craft and an anchor, say): the rope has nothing to move

            bodyA.Position += offsetA;
            bodyB.Position += offsetB;
            var velocityA = bodyA.Velocity;
            var velocityB = bodyB.Velocity;
            var impulse = link.Tether.Solve(ref bodyA, ref bodyB, deltaTime); // plan 2302: a soft link (a spring) needs the tick
            var between = (bodyB.Position + offsetB) - (bodyA.Position + offsetA); // plan 2305: the link's direction after the linear solve
            bodyA.Position -= offsetA;
            bodyB.Position -= offsetB;
            // Plan 2302: a soft link moves its ends through their velocities only, and a held end's velocity is not kept (it is the surface's each tick), so a
            // held end takes the displacement its impulse gives over this tick here. A free end is stepped by the physics next tick with its new velocity.
            if (link.Tether.Spring is not null)
            {
                if (!freeA)
                    bodyA.Position += (bodyA.Velocity - velocityA) * deltaTime;
                if (!freeB && link.PidB is not null)
                    bodyB.Position += (bodyB.Velocity - velocityB) * deltaTime;
            }

            StoreLinkEnd(indexA, freeA, stateA, bodyA);
            if (link.PidB is not null)
                StoreLinkEnd(indexB, freeB, stateB, bodyB);
            // Plan 2305: the cone and the locked axes turn the two craft by equal and opposite couples (the pair's angular momentum is unchanged). A held end
            // takes none; a link whose ends are at one point has no direction to turn about.
            if (link.Angular is { } angular && link.PidB is not null && between.Magnitude >= VesselTether.MinimumLength)
            {
                var spinA = LinkAngularEnd(indexA, freeA);
                var spinB = LinkAngularEnd(indexB, freeB);
                angular.Solve(ref spinA, ref spinB, deltaTime);
                StoreLinkAngularEnd(indexA, freeA, spinA);
                StoreLinkAngularEnd(indexB, freeB, spinB);
            }
            if (NoteLinkForce(link, impulse, deltaTime))
                (broken ??= new List<VesselLink>()).Add(link); // plan 2126
        }
        if (broken is not null)
            foreach (var link in broken)
                _vesselLinks.Remove(link);
    }

    /// <summary>
    /// Plan 2120: where the part <paramref name="partId"/> of vessel <paramref name="index"/> is from the vessel's centre of mass now, in the physics frame
    /// (m): the part's pose in the assembly, from the centre of mass, turned by the vessel's attitude. Zero for a link tied to no part.
    /// </summary>
    private Vec3 LinkAnchorOffset(int index, string? partId, Vec3 onPart)
    {
        if (partId is null || index < 0 || index >= World.Vessels.Count || World.Vessels[index].AssemblyParts is not { Count: > 0 } parts)
            return Vec3.Zero;
        foreach (var part in parts)
        {
            if (!string.Equals(part.PartInstanceId, partId, StringComparison.Ordinal))
                continue;
            var entry = World.Vessels[index];
            var attitude = index == PrimaryVesselIndex
                ? EffectiveAttitude
                : entry.LandedBodyFixed is not null
                    ? HeldPieceAt(index, FindBody(World, entry.Vessel.DominantBodyId), LinkTime()).Attitude
                    : entry.Attitude ?? Quat.Identity;
            return attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Position + onPart - CraftAssembly.ComputeCom(parts)));
        }
        return Vec3.Zero;
    }

    /// <summary>
    /// Plan 2120: wakes a held piece (not the controlled vessel) whose rope is taut and pulls it up: the piece's anchor is farther from the other end than the
    /// rope allows and the other end is well above it. The piece leaves its hold at its place on the surface's velocity and is stepped as debris from the
    /// next tick. True when it woke.
    /// </summary>
    private bool TryWakeHeldForRope(int index, Vec3 mine, Vec3 other, double rest)
    {
        if (index <= PrimaryVesselIndex || index >= World.Vessels.Count || World.Vessels[index].LandedBodyFixed is null)
            return false;
        var along = other - mine;
        var distance = along.Magnitude;
        if (distance <= rest + 0.02 || mine.SqrMagnitude <= 0)
            return false;
        if (Vec3.Dot(along, mine.Normalized) < 0.25 * distance)
            return false;
        var entry = World.Vessels[index];
        var body = FindBody(World, entry.Vessel.DominantBodyId);
        var (position, attitude) = HeldPieceAt(index, body, LinkTime());
        World.SetLandedBodyFixed(index, null);
        _heldAttitudeBodyFixed.Remove(index);
        World.SetAttitude(index, attitude);
        var mass = entry.Inventory?.TotalMassKg ?? 1.0;
        _unpacked[index] = new PhysicsState(body.Id, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), LinkTime(), mass > 0 ? mass : 1.0);
        return true;
    }

    private static TetherBody TetherBodyOf(PhysicsState state) => new()
    {
        Position = state.Position,
        Velocity = state.Velocity,
        InverseMass = state.Mass > 0 ? 1.0 / state.Mass : 0,
    };
}
