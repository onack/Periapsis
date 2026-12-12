// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Physics;
using Periapsis.Sim.World;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 1760: a mod's joint whose connected body sits on a part of another craft becomes one vessel link of the flight (a Kerbal Attachment System
/// winch's cable, a tow or a rigid link). The joint stand-in raises <see cref="Joint.PeriapsisChanged"/>; each step the provider reads every joint it
/// has seen and holds the link the joint names, through the flight's <see cref="IExternalVesselLinks"/>. Generic (ADR-019): nothing here names a mod.
/// Joint kinds: a <see cref="FixedJoint"/> is a rigid link; a <see cref="SpringJoint"/> or a <see cref="ConfigurableJoint"/> with a linear limit is a rope at
/// its <c>maxDistance</c> or limit (zero: the distance the craft have when the link is made). Two parts of one craft make no vessel link (the craft is one body).
/// </summary>
public sealed partial class NativeModuleProvider
{
    private IExternalVesselLinks? _vesselLinks;

    /// <summary>The flight part each stand-in part belongs to: its vessel key and part id (the parts of <see cref="LinkFlightPart"/>).</summary>
    private readonly Dictionary<Part, (string Vessel, string PartId)> _linkParts = new();

    /// <summary>The joints seen with a connected body or a changed limit, until they are destroyed.</summary>
    private readonly HashSet<Joint> _linkJoints = new();

    /// <summary>The link each joint currently holds (its spec and the handle the flight gave it); a joint whose link was refused holds none and is retried.</summary>
    private readonly Dictionary<Joint, (LinkSpec Spec, int Handle)> _heldLinks = new();

    /// <summary>
    /// What a joint asks of the flight: two vessel keys, the kind and the rest length (zero: the distance when made), its break force, and (plan 2302) the
    /// spring and damper of its linear limit (N/m, N s/m; a zero spring is a hard limit).
    /// </summary>
    private readonly record struct LinkSpec(string A, string B, TetherKind Kind, double Rest, string? PartA = null, string? PartB = null,
        (double X, double Y, double Z) OffsetA = default, (double X, double Y, double Z) OffsetB = default, double BreakN = double.PositiveInfinity,
        double SpringN = 0, double DampN = 0, double ConeRad = double.PositiveInfinity, (double X, double Y, double Z)[]? LockedAxes = null,
        double TwistLowRad = double.NegativeInfinity, double TwistHighRad = double.PositiveInfinity, double TwistSpringNm = 0, double TwistDampNms = 0);

    /// <inheritdoc />
    public void SupplyVesselLinks(IExternalVesselLinks links)
    {
        _vesselLinks = links;
        Joint.PeriapsisChanged = NoteJoint;
        HookDecoupling(); // plan 2118
    }

    /// <summary>Plan 1760: records a stand-in part's flight identity (set when its flight part is linked; a test seam too).</summary>
    public void RegisterLinkPart(Part part, string vesselKey, string partId) => _linkParts[part] = (vesselKey, partId);

    /// <summary>The stand-in part of the controlled vessel (the person outside, when one is), or null.</summary>
    internal Part? ActivePersonPart()
    {
        foreach (var entry in _flightParts)
            if (entry.Key.Vessel == _activeVesselKey)
                return entry.Value.Part;
        return null;
    }

    /// <summary>
    /// Plan 1762: the flight parts the provider holds (vessel key, part id, stand-in part), for a harness or a test that reaches a part's modules
    /// (a KAS winch's link to a port on another craft). A copy: the list is read, not kept.
    /// </summary>
    public IReadOnlyList<(string Vessel, string PartId, Part Part)> FlightPartsOfVessels() =>
        _flightParts.Select(entry => (entry.Key.Vessel, entry.Key.Part, entry.Value.Part)).ToList();

    /// <summary>
    /// Plan 1762: the modules of the class <paramref name="moduleClass"/> on the flight parts the provider holds, each with its part's vessel key. A
    /// harness reads what a module says through its own interfaces (the module is returned as an object).
    /// </summary>
    public IReadOnlyList<(string Vessel, object Module)> FlightModules(string moduleClass)
    {
        var rows = new List<(string Vessel, object Module)>();
        foreach (var ((vessel, _), (part, _)) in _flightParts)
            foreach (var module in part.Modules)
                if (module.GetType().Name == moduleClass)
                    rows.Add((vessel, module));
        return rows;
    }

    private void NoteJoint(Joint joint) => _linkJoints.Add(joint);

    /// <summary>
    /// Plan 1760: brings every seen joint's vessel link up to date with what the joint holds now: a new or changed link is made, a link whose joint has
    /// no connected body on another craft, or was destroyed, is removed. Runs once a step, before the step's vessels move.
    /// </summary>
    public void SyncVesselLinks()
    {
        ReapBrokenLinks(); // plan 2126
        if (_vesselLinks is not { } links || _linkJoints.Count == 0)
            return;
        foreach (var joint in _linkJoints.ToList())
        {
            if (IsDestroyed(joint)) // its link goes with it
            {
                if (_heldLinks.Remove(joint, out var gone))
                    links.Unlink(gone.Handle);
                _linkJoints.Remove(joint);
                continue;
            }
            if (TryReelHome(joint)) // plan 2120: a hook reeled to nothing is back on its winch: the next read sees one craft
                continue;
            var want = SpecOf(joint);
            if (_heldLinks.TryGetValue(joint, out var held) && want is { } same && SameSpec(same, held.Spec))
                continue;
            var hadLink = _heldLinks.Remove(joint, out var previous);
            if (hadLink)
                links.Unlink(previous.Handle);
            if (want is not { } spec)
                continue;
            var renewed = hadLink && previous.Spec.A == spec.A && previous.Spec.B == spec.B; // a held link's length moving with the cable is not a new link
            // Plan 2122: a link is made when the joint asks for the same thing in two steps in a row. A winch's Release sets its joint up in steps (the limit is
            // the docked one, the part not yet in its new vessel): the first read made a rope of 7 cm with the ends in the wrong places that pulled the hook 0.3 m.
            var pendingKey = (spec.A, spec.B);
            if (!renewed && IsCutPieceJoint(joint) && (!_pendingLinks.TryGetValue(pendingKey, out var pending) || !SameSpec(pending with { Rest = spec.Rest }, spec)))
            {
                _pendingLinks[pendingKey] = spec;
                continue;
            }
            _pendingLinks.Remove(pendingKey);
            if (links.Link(spec.A, spec.B, spec.Kind, spec.Rest, spec.PartA, spec.PartB, spec.OffsetA, spec.OffsetB, spec.BreakN) is { } handle) // plans 2120, 2122: tied to the two joint anchors
            {
                _heldLinks[joint] = (spec, handle);
                if (spec.SpringN > 0) // plan 2302: a soft linear limit (its spring and damper) makes the link soft
                    links.SetLinkSpring(handle, spec.SpringN, spec.DampN);
                // Plan 2305: the joint's angular limits (a cone, locked axes) turn the two craft; a link with none is left as it is.
                // Plan 2310: and the twist limit (the joint's angular X limit) when it has one.
                if (!double.IsPositiveInfinity(spec.ConeRad) || spec.LockedAxes is { Length: > 0 } || HasTwistLimit(spec))
                    links.SetLinkAngular(handle, spec.ConeRad, spec.LockedAxes ?? System.Array.Empty<(double X, double Y, double Z)>(),
                        spec.TwistLowRad, spec.TwistHighRad, spec.TwistSpringNm, spec.TwistDampNms);
            }
        }
    }

    /// <summary>A destroyed object is null to the stand-in's own comparison (its reference is still held as a key).</summary>
    private static bool IsDestroyed(Joint joint) => joint == null;

    /// <summary>The same link asked for twice (the rest length is read from the joint each step, so it is compared within a tolerance).</summary>
    private static bool SameSpec(LinkSpec x, LinkSpec y) =>
        x.A == y.A && x.B == y.B && x.Kind == y.Kind && System.Math.Abs(x.Rest - y.Rest) < 1e-6
        && Near(x.OffsetA, y.OffsetA) && Near(x.OffsetB, y.OffsetB) && x.BreakN.Equals(y.BreakN)
        && System.Math.Abs(x.SpringN - y.SpringN) < 1e-6 && System.Math.Abs(x.DampN - y.DampN) < 1e-6
        && x.ConeRad.Equals(y.ConeRad) && SameAxes(x.LockedAxes, y.LockedAxes)
        && x.TwistLowRad.Equals(y.TwistLowRad) && x.TwistHighRad.Equals(y.TwistHighRad)
        && System.Math.Abs(x.TwistSpringNm - y.TwistSpringNm) < 1e-6 && System.Math.Abs(x.TwistDampNms - y.TwistDampNms) < 1e-6;

    /// <summary>Plan 2305: the same locked axes, in the same order (a null list is none).</summary>
    private static bool SameAxes((double X, double Y, double Z)[]? x, (double X, double Y, double Z)[]? y)
    {
        var countX = x?.Length ?? 0;
        if (countX != (y?.Length ?? 0))
            return false;
        for (var i = 0; i < countX; i++)
            if (!Near(x![i], y![i]))
                return false;
        return true;
    }

    private static bool Near((double X, double Y, double Z) p, (double X, double Y, double Z) q) =>
        System.Math.Abs(p.X - q.X) + System.Math.Abs(p.Y - q.Y) + System.Math.Abs(p.Z - q.Z) < 1e-3;

    /// <summary>
    /// Plan 2122: where a joint's anchor is from its part's origin, in the part's vessel's assembly frame (m): the joint's own anchor point (a cable's end at the
    /// winch's node, at the hook's node) in the world, less the part's origin, turned back by the vessel's frame (the parts are posed in it).
    /// </summary>
    private static (double X, double Y, double Z) AnchorOffset(Component owner, Vector3 localAnchor)
    {
        var part = owner.GetComponentInParent<Part>();
        if (part == null)
            return default;
        var world = owner.transform.TransformPoint(localAnchor) - part.transform.position;
        var local = part.vessel != null ? Quaternion.Inverse(part.vessel.transform.rotation) * world : world;
        return (local.x, local.y, local.z);
    }

    /// <summary>
    /// What a joint asks of the flight now, or null: no connected body, a part that is not known, one craft, or a kind of joint that joins nothing. Plan 2305:
    /// a joint on a part carries its angular limits (<see cref="AngularOf"/>) with the spec, and a connector body's bridge carries its cone (<see cref="WithBridgeCone"/>).
    /// </summary>
    private LinkSpec? SpecOf(Joint joint)
    {
        if (joint.GetComponentInParent<Part>() == null)
            return BridgeSpec(joint) is { } bridge ? WithBridgeCone(bridge, joint) : SpecCore(joint);
        return SpecCore(joint) is { } spec ? WithAngular(spec, joint) : null;
    }

    /// <summary>
    /// Plan 2305: a bridge (a connector body joined to two parts, KAS's flexible telescopic joint) takes the cone of its two joints: the larger of the two
    /// cones, so a cone exists only when both joints limit their Y and Z rotation. Its locked axes are not given (the bridge has no part's frame to read them in).
    /// </summary>
    private LinkSpec WithBridgeCone(LinkSpec spec, Joint joint)
    {
        var joints = joint.gameObject.GetComponents<ConfigurableJoint>()
            .Where(j => j != null && j.connectedBody != null && TryFlightPartOf(j.connectedBody, out _))
            .Take(2)
            .ToList();
        if (joints.Count != 2)
            return spec;
        var cones = joints.Select(j => AngularOf(j).Cone).ToList();
        spec = spec with { ConeRad = System.Math.Max(cones[0], cones[1]) };
        // Plan 2310: the twist of a bridge is limited only when both its joints limit their X rotation: the looser bounds, the softer spring.
        var twists = joints.Select(TwistOf).ToList();
        if (HasTwistLimit(twists[0]) && HasTwistLimit(twists[1]))
            spec = spec with
            {
                TwistLowRad = System.Math.Min(twists[0].Low, twists[1].Low),
                TwistHighRad = System.Math.Max(twists[0].High, twists[1].High),
                TwistSpringNm = System.Math.Min(twists[0].Spring, twists[1].Spring),
                TwistDampNms = System.Math.Min(twists[0].Damp, twists[1].Damp),
            };
        return spec;
    }

    /// <summary>Plan 2310: whether a joint's twist limit bounds the twist (either side, in radians).</summary>
    private static bool HasTwistLimit(LinkSpec spec) => !double.IsNegativeInfinity(spec.TwistLowRad) || !double.IsPositiveInfinity(spec.TwistHighRad);

    /// <summary>Plan 2310: whether a joint's twist limit bounds the twist (see <see cref="TwistOf"/>).</summary>
    private static bool HasTwistLimit((double Low, double High, double Spring, double Damp) twist) =>
        !double.IsNegativeInfinity(twist.Low) || !double.IsPositiveInfinity(twist.High);

    /// <summary>The spec of a joint on a part, before its angular limits (<see cref="SpecOf"/>).</summary>
    private LinkSpec? SpecCore(Joint joint)
    {
        if (joint.connectedBody is not { } other || !TryFlightPartOf(joint, out var a) || !TryFlightPartOf(other, out var b) || a.Vessel == b.Vessel)
            return null;
        switch (joint)
        {
            case FixedJoint:
                return new LinkSpec(a.Vessel, b.Vessel, TetherKind.Rigid, 0.0, BreakN: BreakForceNewtons(joint));
            case SpringJoint spring:
                // Plan 2302: a spring joint's spring and damper make its rope soft (a spring of zero is the hard rope it always was).
                return new LinkSpec(a.Vessel, b.Vessel, TetherKind.Rope, spring.maxDistance > 0 ? spring.maxDistance : 0.0, BreakN: BreakForceNewtons(joint),
                    SpringN: IsWinchCable(joint, other) ? 0 : SpringRate(spring.spring), DampN: IsWinchCable(joint, other) ? 0 : SpringRate(spring.damper));
            case ConfigurableJoint configurable when configurable.linearLimit.limit > 0 && float.IsFinite(configurable.linearLimit.limit): // plan 2126: an unlimited free joint joins nothing
                // Plan 2302: the linear limit's spring and damper (Unity's soft limit: acts beyond the limit only) make the rope soft; a KAS brace (1000 N/m), a pipe (1 N/m).
                return new LinkSpec(a.Vessel, b.Vessel, TetherKind.Rope, configurable.linearLimit.limit, a.PartId, b.PartId,
                    AnchorOffset(joint, joint.anchor), AnchorOffset(other, joint.connectedAnchor), BreakForceNewtons(joint),
                    SpringN: IsWinchCable(joint, other) ? 0 : SpringRate(configurable.linearLimitSpring.spring),
                    DampN: IsWinchCable(joint, other) ? 0 : SpringRate(configurable.linearLimitSpring.damper));
            // Plan 2123: the rigid joint of a part joint (the host's own mark: an unconfigured joint has every axis locked too) holds the two bodies at the distance they have
            // (a rigid bar between two vessels: KAS's undocked strut).
            case ConfigurableJoint locked when locked.PeriapsisRigidBar && locked.xMotion == ConfigurableJointMotion.Locked && locked.yMotion == ConfigurableJointMotion.Locked && locked.zMotion == ConfigurableJointMotion.Locked:
                return new LinkSpec(a.Vessel, b.Vessel, TetherKind.Rigid, 0.0, a.PartId, b.PartId, default, default, BreakForceNewtons(joint));
            case ConfigurableJoint modJoint when ModJointSpec(modJoint, a, b) is { } modSpec: // plan 2126: a tow bar's locked joint, a flexible joint's configured length
                return modSpec;
            default:
                return null;
        }
    }

    /// <summary>Plan 2122: whether the joint joins a part a mod cut off its parent (a winch's hook just let go) to another: the case that settles over a step.</summary>
    private static bool IsCutPieceJoint(Joint joint)
    {
        var a = joint.GetComponentInParent<Part>();
        var b = joint.connectedBody?.GetComponentInParent<Part>();
        return (a != null && a.parent == null && a.PeriapsisFormerParent != null) || (b != null && b.parent == null && b.PeriapsisFormerParent != null);
    }

    /// <summary>The limit under which a distance joint holds its two parts together (m): a cable reeled in to nothing (the mod's own floor for a docked pair is 0.07).</summary>
    private const float ReeledHomeLimit = 0.03f;

    private readonly Dictionary<Joint, float> _lastJointLimit = new();

    /// <summary>The radius a free body rests on the ground at (m): the half of a cable connector's head.</summary>
    private const float FreeBodyRadius = 0.1f;

    /// <summary>
    /// Plan 2122: a body a mod made that hangs on a part's distance joint and is not a flight part (a winch's own connector with nothing on it: the
    /// original makes it an object of its own on the cable, not a vessel) falls under gravity, is held by the cable at its limit and rests on the ground
    /// (the plane <see cref="CastAtGround"/> uses). Nothing else of the engine moves it. A joint with no limit holds it at its anchor (the connector locked
    /// in its winch). Generic: any distance joint to a body that is no part.
    /// </summary>
    private void StepFreeBodies(double seconds)
    {
        if (seconds <= 0 || _linkJoints.Count == 0)
            return;
        var step = (float)System.Math.Min(seconds, 0.1);
        foreach (var joint in _linkJoints)
        {
            if (joint == null || joint is not ConfigurableJoint configurable || configurable.connectedBody is not { } body || body == null || body.isKinematic)
                continue;
            var owner = joint.GetComponentInParent<Part>();
            if (owner == null || (body.GetComponentInParent<Part>() is { } bodyPart && bodyPart != owner))
                continue; // a flight part (the hook) is the session's, not this body
            // Under its winch's part the body's mesh is drawn with the part (a render object is read under its part): its world place is still what moves.
            if (body.transform.parent == null)
                body.transform.SetParent(owner.transform, true);
            if (owner.vessel is not { } vessel || vessel.mainBody == null || !_groundBelow.TryGetValue(vessel, out var ground) || double.IsNaN(ground.Below))
                continue;
            var up = vessel.transform.rotation * ground.Up;
            var groundPoint = vessel.transform.position - up * (float)ground.Below;
            var anchor = joint.transform.TransformPoint(joint.anchor);
            var limit = configurable.linearLimit.limit;
            var radius = (float)(vessel.mainBody.Radius + vessel.altitude);
            var g = radius > 1f ? (float)(vessel.mainBody.gravParameter / ((double)radius * radius)) : 9.81f;
            var offset = body.transform.rotation * Vector3.Scale(body.transform.localScale, configurable.connectedAnchor);
            var position = body.transform.position;
            var velocity = body.velocity;
            if (limit < ReeledHomeLimit)
            {
                body.transform.position = anchor - offset;
                body.velocity = Vector3.zero;
                continue;
            }
            for (var remaining = step; remaining > 1e-6f;)
            {
                var dt = System.Math.Min(remaining, 1f / 60f);
                remaining -= dt;
                velocity -= up * g * dt;
                position += velocity * dt;
                var pivot = position + offset;
                var toPivot = pivot - anchor;
                var length = toPivot.magnitude;
                if (length > limit && length > 1e-6f)
                {
                    var along = toPivot / length;
                    position -= along * (length - limit);
                    var outward = Vector3.Dot(velocity, along);
                    if (outward > 0f)
                        velocity -= along * outward;
                }
                var height = Vector3.Dot(position - groundPoint, up);
                if (height < FreeBodyRadius)
                {
                    position += up * (FreeBodyRadius - height);
                    var down = Vector3.Dot(velocity, up);
                    if (down < 0f)
                        velocity -= up * down;
                    velocity *= 0.9f;
                }
            }
            body.transform.position = position;
            body.velocity = velocity;
        }
    }

    /// <summary>Plan 2122: what a joint asked for at its last read, until the same is asked again (then the link is made).</summary>
    private readonly Dictionary<(string A, string B), LinkSpec> _pendingLinks = new();

    /// <summary>
    /// Plan 2120: a distance joint whose limit is nothing between a part that was cut off its parent and that parent is the part reeled home: it is coupled
    /// to its parent again (<see cref="Part.Couple"/>), which puts the stand-in parts in one vessel and asks the flight to merge its pieces. Generic: it
    /// reads the part's own record of what it came off, not a mod's names. True when it coupled a part.
    /// </summary>
    private bool TryReelHome(Joint joint)
    {
        if (joint is not ConfigurableJoint { } configurable || joint.connectedBody is not { } other)
            return false;
        // Only a limit that is getting shorter: a cable paying out from nothing starts at zero too, and must not bring the part home again.
        var limit = configurable.linearLimit.limit;
        var shrinking = _lastJointLimit.TryGetValue(joint, out var before) && limit < before - 1e-6f;
        _lastJointLimit[joint] = limit;
        if (limit >= ReeledHomeLimit || !shrinking)
            return false;
        var a = joint.GetComponentInParent<Part>();
        var b = other.GetComponentInParent<Part>();
        if (a == null || b == null)
            return false;
        var cut = b.parent == null && b.PeriapsisFormerParent == a ? b : a.parent == null && a.PeriapsisFormerParent == b ? a : null;
        if (cut == null)
            return false;
        cut.Couple(cut.PeriapsisFormerParent);
        return cut.parent != null;
    }

    private bool TryFlightPartOf(Component component, out (string Vessel, string PartId) key)
    {
        key = default;
        var part = component.GetComponentInParent<Part>();
        return part != null && _linkParts.TryGetValue(part, out key);
    }
}
