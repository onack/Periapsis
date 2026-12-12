// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Physics;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2126: the joint model of the native layer. A mod's joint (<see cref="ConfigurableJoint"/>, <see cref="SpringJoint"/>, <see cref="FixedJoint"/>) is a
/// record of what the mod asked for (its anchors, its motion per axis, its linear limit, its break force); the sim enforces it as a link between two vessels
/// (<see cref="NativeModuleProvider.SyncVesselLinks"/> hands it over, plan 1760). This file holds what is joint-specific: how a joint reads as a model, and what
/// happens when the sim breaks a link at the joint's break force. Generic (ADR-019): nothing here names a mod.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>The force unit of a joint's break force in the engine's numbers is kN (masses in tonnes); the sim's is N.</summary>
    internal const double NewtonsPerBreakForceUnit = 1000.0;

    /// <summary>
    /// Plan 2302: a joint spring or damper number as the sim takes it (N/m or N s/m). A value that is not finite, or not positive, is zero: no spring (a hard
    /// link), as a Unity soft limit with no spring holds.
    /// </summary>
    internal static double SpringRate(float value) => float.IsFinite(value) && value > 0f ? value : 0.0;

    /// <summary>
    /// Plan 2302 (decision: soft links for fixed-length joints only): a cable of a winch keeps its length by the winch, so its joint stays hard even when the
    /// mod gives it a spring. True when either end's part carries a winch module (a module type whose name has "Winch").
    /// </summary>
    internal static bool IsWinchCable(Joint joint, Component other)
    {
        static bool HasWinch(Part? part) => part != null && part.Modules.Any(m => m != null && m.GetType().Name.IndexOf("Winch", System.StringComparison.OrdinalIgnoreCase) >= 0);
        return HasWinch(joint.GetComponentInParent<Part>()) || HasWinch(other.GetComponentInParent<Part>());
    }

    /// <summary>
    /// Plan 2305: a joint's angular limits as the sim takes them: the cone (rad, the swing each craft's link axis may take from the link's direction) and the
    /// locked angular axes (unit vectors in the joint owner's vessel frame). A cone exists when both the Y and the Z angular limits are limited: the smaller
    /// of the two (Unity's limits are in degrees; a limit of zero or less is none). A locked axis is one whose motion is Locked; a fixed joint locks all three.
    /// Infinity and no axes: nothing turns. Limited-free combinations other than Y and Z are not a cone (not in any probed KAS joint).
    /// </summary>
    internal static (double Cone, (double X, double Y, double Z)[]? LockedAxes) AngularOf(Joint joint)
    {
        if (joint is FixedJoint)
            return (double.PositiveInfinity, LockedAxesInVessel(joint, new[] { Vector3.right, Vector3.up, Vector3.forward }));
        if (joint is not ConfigurableJoint configurable)
            return (double.PositiveInfinity, null);
        var cone = double.PositiveInfinity;
        if (configurable.angularYMotion == ConfigurableJointMotion.Limited && configurable.angularZMotion == ConfigurableJointMotion.Limited)
        {
            var degrees = System.Math.Min(System.Math.Abs(configurable.angularYLimit.limit), System.Math.Abs(configurable.angularZLimit.limit));
            if (degrees > 0f && float.IsFinite(degrees))
                cone = degrees * System.Math.PI / 180.0;
        }
        // The joint frame (Unity's): X is the axis, Z is the axis crossed with the secondary axis, Y is Z crossed with X.
        var x = configurable.axis.normalized;
        var z = Vector3.Cross(configurable.axis, configurable.secondaryAxis).normalized;
        var y = Vector3.Cross(z, x);
        var locked = new List<Vector3>();
        if (configurable.angularXMotion == ConfigurableJointMotion.Locked)
            locked.Add(x);
        if (configurable.angularYMotion == ConfigurableJointMotion.Locked)
            locked.Add(y);
        if (configurable.angularZMotion == ConfigurableJointMotion.Locked)
            locked.Add(z);
        return (cone, locked.Count == 0 ? null : LockedAxesInVessel(joint, locked.ToArray()));
    }

    /// <summary>
    /// Plan 2305: the spec with the joint's angular limits added. Only a joint on a part (the caller checks); a joint with no limit gets none.
    /// Plan 2310: and its twist limit (<see cref="TwistOf"/>).
    /// </summary>
    private static LinkSpec WithAngular(LinkSpec spec, Joint joint)
    {
        var (cone, locked) = AngularOf(joint);
        var twist = TwistOf(joint);
        return spec with { ConeRad = cone, LockedAxes = locked, TwistLowRad = twist.Low, TwistHighRad = twist.High, TwistSpringNm = twist.Spring, TwistDampNms = twist.Damp };
    }

    /// <summary>
    /// Plan 2310: a joint's twist limit, the angular X limit about the joint's axis (the link's direction): low and high bounds in radians (negative and
    /// positive infinity: none), and the soft limit's spring (N m/rad) and damper (N m s/rad; zero: a hard limit). The bounds are read when the joint's X motion
    /// is Limited and at least one bound is not zero (a zero pair is none, as a zero cone is). A Locked X is not a limit here: <see cref="AngularOf"/> holds it as a
    /// locked axis. Unity's limits are in degrees; the spring's unit is taken as the torque per radian [H, unprobed: the KAS joints have none set].
    /// </summary>
    internal static (double Low, double High, double Spring, double Damp) TwistOf(Joint joint)
    {
        const double none = double.NegativeInfinity;
        if (joint is not ConfigurableJoint configurable || configurable.angularXMotion != ConfigurableJointMotion.Limited)
            return (none, double.PositiveInfinity, 0, 0);
        var lowDegrees = configurable.lowAngularXLimit.limit;
        var highDegrees = configurable.highAngularXLimit.limit;
        if (!float.IsFinite(lowDegrees) || !float.IsFinite(highDegrees) || (lowDegrees == 0f && highDegrees == 0f))
            return (none, double.PositiveInfinity, 0, 0);
        var low = lowDegrees * System.Math.PI / 180.0;
        var high = highDegrees * System.Math.PI / 180.0;
        var spring = configurable.angularXLimitSpring;
        return (low, high, SpringRate(spring.spring), SpringRate(spring.damper));
    }

    /// <summary>Plan 2305: directions given in the joint's own space, turned into the vessel's frame (the parts are posed in it, as <see cref="AnchorOffset"/>).</summary>
    private static (double X, double Y, double Z)[] LockedAxesInVessel(Component owner, Vector3[] localAxes)
    {
        var part = owner.GetComponentInParent<Part>();
        var result = new (double X, double Y, double Z)[localAxes.Length];
        for (var i = 0; i < localAxes.Length; i++)
        {
            var world = owner.transform.TransformDirection(localAxes[i]);
            var local = part?.vessel != null ? Quaternion.Inverse(part.vessel.transform.rotation) * world : world;
            result[i] = (local.x, local.y, local.z);
        }
        return result;
    }

    /// <summary>What a joint's break force is, in newtons: infinity (or any non-finite or non-positive value) is a joint that never breaks.</summary>
    internal static double BreakForceNewtons(Joint joint)
    {
        var force = joint.breakForce;
        if ((float.IsNaN(force) || float.IsInfinity(force) || force <= 0f) && joint is ConfigurableJoint { PeriapsisRigidBar: true })
            force = ConfiguredLinkBreakForce(joint);
        return float.IsNaN(force) || float.IsInfinity(force) || force <= 0f ? double.PositiveInfinity : force * NewtonsPerBreakForceUnit;
    }

    /// <summary>
    /// Plan 2126: the break force a mod's own module configured for the link a rigid bar makes (a field named <c>linkBreakForce</c> on one of the part's
    /// modules: Kerbal Attachment System's <c>linkBreakForce = 600</c> of a telescopic joint). The mod applies it to the joint with its own call in the
    /// original, a call the stand-in's bar does not reach (its module sees no stock part joint), so the host reads the configured number [H]. Zero: none.
    /// </summary>
    private static float ConfiguredLinkBreakForce(Joint joint)
    {
        var part = joint.GetComponentInParent<Part>();
        if (part == null)
            return 0f;
        foreach (var module in part.Modules)
            for (var type = module.GetType(); type != null && type != typeof(PartModule); type = type.BaseType)
                if (type.GetField("linkBreakForce", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly) is { FieldType: var kind } field && kind == typeof(float))
                    return (float)field.GetValue(module)!;
        return 0f;
    }

    /// <summary>
    /// Plan 2126: the link of a joint a mod configured itself, other than the rigid bar and the limited joint (those are read first). A joint with every linear
    /// axis locked and a break force a mod set holds the two bodies at the distance they have: a rigid link (an unconfigured joint is locked too, so the break
    /// force says a mod meant it). A joint free in every axis with no limit joins nothing (null).
    /// </summary>
    private LinkSpec? ModJointSpec(ConfigurableJoint joint, (string Vessel, string PartId) a, (string Vessel, string PartId) b)
    {
        var locked = joint.xMotion == ConfigurableJointMotion.Locked && joint.yMotion == ConfigurableJointMotion.Locked && joint.zMotion == ConfigurableJointMotion.Locked;
        if (locked && !double.IsInfinity(BreakForceNewtons(joint)))
            return new LinkSpec(a.Vessel, b.Vessel, TetherKind.Rigid, 0.0, a.PartId, b.PartId, default, default, BreakForceNewtons(joint));
        return null;
    }

    /// <summary>
    /// Plan 2126: a body a mod made that is no part (a link's connector, KAS's tow bar: <c>ConnectorObj</c>) with a joint to each of two parts holds the two parts
    /// together through itself. When every linear axis of both is locked and a break force is set, that is one rigid link between the two parts, with the lower
    /// break force. Only the first joint of the pair answers (the other returns null, so the pair is one link). Null: not such a pair.
    /// </summary>
    private LinkSpec? BridgeSpec(Joint joint)
    {
        var pair = joint.gameObject.GetComponents<ConfigurableJoint>().Where(j => j != null && j.connectedBody != null && TryFlightPartOf(j.connectedBody, out _)).Take(2).ToList();
        if (pair.Count < 2 || pair[0] != joint || !TryFlightPartOf(pair[0].connectedBody, out var a) || !TryFlightPartOf(pair[1].connectedBody, out var b) || a.Vessel == b.Vessel)
            return null;
        if (pair.Any(j => j.xMotion != ConfigurableJointMotion.Locked || j.yMotion != ConfigurableJointMotion.Locked || j.zMotion != ConfigurableJointMotion.Locked))
            return null;
        var force = System.Math.Min(BreakForceNewtons(pair[0]), BreakForceNewtons(pair[1]));
        return double.IsInfinity(force) ? null : new LinkSpec(a.Vessel, b.Vessel, TetherKind.Rigid, 0.0, a.PartId, b.PartId, default, default, force);
    }

    /// <summary>The joints the provider holds a vessel link for or watches (a harness or a test reads what a mod set up).</summary>
    public IReadOnlyList<Joint> LinkJoints() => _linkJoints.Where(j => j != null).ToList();

    /// <summary>The joints that broke at their break force so far (a count for a harness and a test).</summary>
    public int JointsBroken { get; private set; }

    /// <summary>
    /// Plan 2126: the joint's own mod learns of the break as the engine tells it (<c>OnJointBreak</c>), but a mod whose handler needs a stock part joint
    /// the stand-in's bar is not (Kerbal Attachment System's rigid joint reads none and does nothing) still holds its link. So the host also asks the part's
    /// modules to let go through the one call a link source offers its API: a public <c>BreakCurrentLink</c> taking the actor of the break (named "Physics",
    /// else "API") [H]. A module with no such method is left as it is.
    /// </summary>
    private static void ReleaseOwnerLink(Part? owner)
    {
        if (owner == null)
            return;
        foreach (var module in owner.Modules.ToList())
        {
            var method = module.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "BreakCurrentLink" && m.GetParameters() is { Length: >= 1 } ps && ps[0].ParameterType.IsEnum);
            if (method is null)
                continue;
            var parameters = method.GetParameters();
            var actor = System.Enum.GetNames(parameters[0].ParameterType).FirstOrDefault(n => n == "Physics") ?? "API";
            var arguments = new object?[parameters.Length];
            arguments[0] = System.Enum.Parse(parameters[0].ParameterType, actor);
            for (var i = 1; i < parameters.Length; i++)
                arguments[i] = parameters[i].HasDefaultValue ? parameters[i].DefaultValue : (parameters[i].ParameterType.IsValueType ? System.Activator.CreateInstance(parameters[i].ParameterType) : null);
            method.Invoke(module, arguments);
        }
    }

    /// <summary>
    /// Plan 2126: a link the sim broke at its joint's break force takes the joint with it: the engine sends <c>OnJointBreak</c> (the force, in the joint's
    /// own unit) to the joint's object, then destroys the joint, as the original does, so the mod that made it (a strut) lets go of its link. Runs once a step
    /// before the links are synchronised.
    /// </summary>
    private void ReapBrokenLinks()
    {
        if (_vesselLinks is not { } links || _heldLinks.Count == 0)
            return;
        foreach (var (joint, held) in _heldLinks.ToList())
        {
            if (links.IsHeld(held.Handle))
                continue;
            _heldLinks.Remove(joint);
            _linkJoints.Remove(joint);
            JointsBroken++;
            if (joint == null)
                continue;
            var force = (float)(links.BrokenForce(held.Handle) / NewtonsPerBreakForceUnit);
            var owner = joint.GetComponentInParent<Part>();
            joint.SendMessage("OnJointBreak", force, SendMessageOptions.DontRequireReceiver);
            UnityEngine.Object.Destroy(joint);
            ReleaseOwnerLink(owner);
        }
    }
}
