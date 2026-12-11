// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.World;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 606: a grabbing unit (<c>ModuleGrappleNode</c>) that is armed latches onto whatever it touches, another vessel or the ground, and offers
/// Release, Decouple and Free Pivot in its part menu. A latch on a vessel is a dock-style union (<see cref="World.World.TryDock"/> with the two touching
/// parts named, nothing re-posed) whose joint is a tree edge, recorded in the docked names of both parts; a latch on the ground is the
/// <see cref="GrappleCapture.SurfaceMarker"/> record on the claw. All of it rides existing saved state (docked names) plus the Free Pivot map.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>Let go of what the unit holds (vessel or ground). The unit stays armed.</summary>
    public const string ActionGrappleRelease = "GrappleRelease";

    /// <summary>Cut the unit off the part it is mounted on, taking what it holds with it.</summary>
    public const string ActionGrappleDecouple = "GrappleDecouple";

    /// <summary>Toggle whether the held pair may pivot about the unit (Free Pivot / Lock Pivot).</summary>
    public const string ActionGrappleFreePivot = "GrappleFreePivot";

    /// <summary>Seconds after a release during which the units do not latch again, so a release is not undone by the touch it leaves behind.</summary>
    public const double GrappleCooldownSeconds = 3.0;

    private bool _primaryInventoryMerged;
    private double _grappleCooldownUntilUt = double.NegativeInfinity;
    private (int OtherIndex, string PartA, string PartB)? _pendingGrapple;
    private VesselPartContact? _grappleContact;
    private readonly Dictionary<string, GrappleSpec?> _grappleSpecByPartName = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, string[]> ClawIdsByParts = new();

    /// <summary>What the latest latch, release or decouple did, for the harness and the message line; null before the first.</summary>
    public string? LastGrappleEvent { get; private set; }

    /// <summary>How many times a grabbing unit has latched onto a vessel or the ground this session.</summary>
    public int GrappleLatchCount { get; private set; }

    /// <summary>The capture numbers of a part by name, or null when it is no grabbing unit.</summary>
    private GrappleSpec? GrappleSpecOfName(string? partName)
    {
        if (partName is null || _partCatalogueByName is null)
            return null;
        if (_grappleSpecByPartName.TryGetValue(partName, out var cached))
            return cached;
        var spec = _partCatalogueByName.TryGetValue(partName, out var def) ? GrappleCapture.SpecOf(def) : null;
        _grappleSpecByPartName[partName] = spec;
        return spec;
    }

    /// <summary>The capture numbers of a grabbing-unit part on a vessel (read from its config), or null when the part is none.</summary>
    public GrappleSpec? GrappleSpecOfPart(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count
        && TryFindPart(World.Vessels[vesselIndex], partInstanceId, out var part)
            ? GrappleSpecOfName(part.PartName)
            : null;

    /// <summary>True when the part is a grabbing unit.</summary>
    public bool IsGrappleUnit(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count
        && TryFindPart(World.Vessels[vesselIndex], partInstanceId, out var part)
        && GrappleSpecOfName(part.PartName) is not null;

    /// <summary>True when the unit is armed (its arming animation is at the end).</summary>
    public bool IsGrappleArmed(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count
        && AnimateGenericDeploy.IsArmed(DeployStateOf(World.Vessels[vesselIndex], partInstanceId));

    /// <summary>True when the unit holds another vessel or the ground.</summary>
    public bool IsGrappleLatched(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count
        && (GrappleCapture.HoldsSurface(World.Vessels[vesselIndex].DockedNames, partInstanceId)
            || GrappleCapture.LatchCutId(World.Vessels[vesselIndex].AssemblyParts, World.Vessels[vesselIndex].DockedNames, partInstanceId) is not null);

    /// <summary>True when the unit holds the ground.</summary>
    public bool IsGrappleHoldingSurface(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count
        && GrappleCapture.HoldsSurface(World.Vessels[vesselIndex].DockedNames, partInstanceId);

    /// <summary>The unit's Free Pivot choice (false when unset).</summary>
    public bool GrappleFreePivotOf(int vesselIndex, string partInstanceId) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count
        && World.Vessels[vesselIndex].GrappleFreePivot is { } map && map.TryGetValue(partInstanceId, out var v) && v;

    /// <summary>True when any unit of the controlled vessel holds the ground: such a vessel does not lift off.</summary>
    private bool PrimaryHoldsSurface()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].DockedNames is not { Count: > 0 } names)
            return false;
        foreach (var name in names.Values)
            if (string.Equals(name, GrappleCapture.SurfaceMarker, StringComparison.Ordinal))
                return true;
        return false;
    }

    private string[] ClawIdsOf(IReadOnlyList<CraftAssemblyPart> parts) =>
        ClawIdsByParts.GetValue(parts, list =>
        {
            var ids = new List<string>();
            foreach (var p in list)
                if (GrappleSpecOfName(p.PartName) is not null)
                    ids.Add(p.PartInstanceId);
            return ids.ToArray();
        });

    // ── Menu ────────────────────────────────────────────────────────────────────────────

    private void AddGrappleActions(List<PartAction> actions, int vesselIndex, WorldVessel entry, string partInstanceId, bool isControlled)
    {
        if (!IsGrappleUnit(vesselIndex, partInstanceId))
            return;
        var latched = IsGrappleLatched(vesselIndex, partInstanceId);
        actions.Add(new PartAction(ActionGrappleRelease, Txt.Get("#PERI_act_grapple_release"), isControlled && latched,
            !isControlled ? ActionText.NotControlled : !latched ? Txt.Get("#PERI_act_grapple_holds_nothing") : null));
        var mounted = TryFindPart(entry, partInstanceId, out var part) && part.ParentInstanceId is not null
            && !string.Equals(GrappleCapture.LatchCutId(entry.AssemblyParts, entry.DockedNames, partInstanceId), partInstanceId, StringComparison.Ordinal);
        actions.Add(new PartAction(ActionGrappleDecouple, Txt.Get("#PERI_act_grapple_decouple"), isControlled && mounted,
            !isControlled ? ActionText.NotControlled : !mounted ? Txt.Get("#PERI_act_grapple_not_mounted") : null));
        actions.Add(new PartAction(ActionGrappleFreePivot, GrappleFreePivotOf(vesselIndex, partInstanceId) ? Txt.Get("#PERI_act_grapple_lock_pivot") : Txt.Get("#PERI_act_grapple_free_pivot"),
            isControlled, isControlled ? null : ActionText.NotControlled));
    }

    private string? ExecuteGrappleAction(int vesselIndex, string partInstanceId, string actionId)
    {
        if (!IsGrappleUnit(vesselIndex, partInstanceId))
            return "not a grabbing unit";
        var entry = World.Vessels[vesselIndex];
        if (string.Equals(actionId, ActionGrappleFreePivot, StringComparison.Ordinal))
        {
            World.SetGrappleFreePivot(vesselIndex, WithFlag(entry.GrappleFreePivot, partInstanceId, !GrappleFreePivotOf(vesselIndex, partInstanceId), false));
            return null;
        }
        if (string.Equals(actionId, ActionGrappleRelease, StringComparison.Ordinal))
            return GrappleRelease(vesselIndex, partInstanceId);
        return GrappleDecouple(vesselIndex, partInstanceId);
    }

    /// <summary>Let go of what the unit holds. Null on success, or why not.</summary>
    public string? GrappleRelease(int vesselIndex, string partInstanceId)
    {
        if (!IsGrappleUnit(vesselIndex, partInstanceId))
            return "not a grabbing unit";
        var entry = World.Vessels[vesselIndex];
        if (GrappleCapture.HoldsSurface(entry.DockedNames, partInstanceId))
        {
            World.SetDockedName(vesselIndex, partInstanceId, null);
            _grappleCooldownUntilUt = UniversalTime + GrappleCooldownSeconds;
            LastGrappleEvent = "released the ground";
            return null;
        }
        var cutId = GrappleCapture.LatchCutId(entry.AssemblyParts, entry.DockedNames, partInstanceId);
        if (cutId is null)
            return Periapsis.Data.Localization.OwnText.Get("#PERI_act_grapple_holds_nothing");
        // The piece that leaves takes the name its joined part arrived with, as an undock does (plan 094).
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (entry.DockedNames is { } docked && docked.TryGetValue(cutId, out var recorded))
            names[cutId] = recorded;
        _grappleCooldownUntilUt = UniversalTime + GrappleCooldownSeconds;
        var error = SplitAtParts(vesselIndex, new[] { cutId }, withEjection: false, pieceNameByCutPartId: names);
        if (error is null)
        {
            LockRevertIfControlled(vesselIndex); // plan 2301: letting go of a latched vessel is an undock
            LastGrappleEvent = "released the vessel";
        }
        return error;
    }

    /// <summary>Cut the unit off the part it is mounted on; it keeps what it holds. Null on success, or why not.</summary>
    public string? GrappleDecouple(int vesselIndex, string partInstanceId)
    {
        if (!IsGrappleUnit(vesselIndex, partInstanceId))
            return "not a grabbing unit";
        var entry = World.Vessels[vesselIndex];
        if (!TryFindPart(entry, partInstanceId, out var part) || part.ParentInstanceId is null)
            return Periapsis.Data.Localization.OwnText.Get("#PERI_act_grapple_not_mounted");
        // A unit that came in as the captured side hangs under the part it holds: its parent edge is the latch, and cutting it is a release.
        if (string.Equals(GrappleCapture.LatchCutId(entry.AssemblyParts, entry.DockedNames, partInstanceId), partInstanceId, StringComparison.Ordinal))
            return GrappleRelease(vesselIndex, partInstanceId);
        _grappleCooldownUntilUt = UniversalTime + GrappleCooldownSeconds;
        var error = SplitAtParts(vesselIndex, new[] { partInstanceId }, withEjection: false);
        if (error is null)
            LastGrappleEvent = "decoupled the grabbing unit";
        return error;
    }

    // ── Capture ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Called for a vessel-vessel box contact the primary just had with <paramref name="otherIndex"/> (plan 606): when either contact part is an armed,
    /// unlatched grabbing unit that faces the contact squarely and closes slowly enough, the latch is queued for the end of the step.
    /// </summary>
    private void NoteGrappleContact(int otherIndex, in VesselPartContact contact, Quat primaryAttitude, in PhysicsState primary, Quat otherAttitude, in PhysicsState other)
    {
        if (UniversalTime < _grappleCooldownUntilUt || _pendingGrapple is not null || _partCatalogueByName is null)
            return;
        var closing = (other.Velocity - primary.Velocity).Magnitude;
        if (ClawCanLatch(World.Vessels[PrimaryVesselIndex], contact.PartA, primaryAttitude, contact.Normal, closing, out var facing)
            || ClawCanLatch(World.Vessels[otherIndex], contact.PartB, otherAttitude, contact.Normal * -1.0, closing, out facing))
        {
            _pendingGrapple = (otherIndex, contact.PartA, contact.PartB);
            LastGrappleClosingSpeed = closing;
            LastGrappleFacingDot = facing;
        }
    }

    /// <summary>The closing speed (m/s) and the facing (dot of the claw's open axis with the contact direction) of the latest vessel latch, for the harness; NaN before the first.</summary>
    public double LastGrappleClosingSpeed { get; private set; } = double.NaN;

    /// <summary>See <see cref="LastGrappleClosingSpeed"/>.</summary>
    public double LastGrappleFacingDot { get; private set; } = double.NaN;

    private bool ClawCanLatch(WorldVessel entry, string partId, Quat attitude, Vec3 towardContact, double closingSpeed, out double facing)
    {
        facing = double.NaN;
        if (!TryFindPart(entry, partId, out var part) || GrappleSpecOfName(part.PartName) is not { } spec)
            return false;
        if (entry.DockedNames is { } names && names.ContainsKey(partId))
            return false; // already holds something
        var armed = AnimateGenericDeploy.IsArmed(DeployStateOf(entry, partId));
        facing = Vec3.Dot(GrappleCapture.WorldOut(part, attitude), towardContact);
        return GrappleCapture.CanLatch(spec, armed, 0.0, facing, closingSpeed);
    }

    private void ProcessPendingGrapple()
    {
        if (_pendingGrapple is not { } g)
            return;
        _pendingGrapple = null;
        if (g.OtherIndex < 0 || g.OtherIndex >= World.Vessels.Count || g.OtherIndex == PrimaryVesselIndex)
            return;

        World.SetAttitude(PrimaryVesselIndex, EffectiveAttitude);
        if (_flight?.ActivePhysics is { } live)
        {
            var body = FindBody(World, live.DominantBodyId);
            World.ReplaceVessel(PrimaryVesselIndex, RailsFromPhysics(live, body, _flight.Name));
            if (_unpacked.TryGetValue(g.OtherIndex, out var otherLive))
                World.ReplaceVessel(g.OtherIndex, otherLive.ToRails(body.Mu, World.Vessels[g.OtherIndex].Vessel.Name));
        }

        var result = World.TryDock(PrimaryVesselIndex, g.OtherIndex, DockMaxDistanceMetres, 1e9, g.PartA, g.PartB);
        if (!result.Success)
        {
            LastGrappleEvent = "could not latch: " + result.Reason;
            return;
        }

        if (TargetVesselIndex is int t)
        {
            if (t == g.OtherIndex)
            {
                TargetVesselIndex = null;
                if (ViewMode == FlightViewMode.Docking)
                    ViewMode = FlightViewMode.Auto;
            }
            else if (t > g.OtherIndex)
                TargetVesselIndex = t - 1;
        }
        _unpacked.Clear();
        _separating.Clear();
        _primaryInventoryMerged = true;
        LockRevertIfControlled(PrimaryVesselIndex); // plan 2301: a latch onto a vessel is a dock
        GrappleLatchCount++;
        LastGrappleEvent = "latched onto a vessel";
        SyncPhysicsAfterDock();
    }

    /// <summary>
    /// A landed vessel whose armed grabbing unit rests on the ground, facing it squarely, latches onto the surface (plan 606): the vessel holds its place
    /// until a Release. The ground contact is the claw's lowest point within the capture range of the vessel's lowest point.
    /// </summary>
    private void TryGrappleSurface(PhysicsState phys, BodyRecord body)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || UniversalTime < _grappleCooldownUntilUt || _partExtentsByPartName is null
            || World.Vessels[PrimaryVesselIndex] is not { AssemblyParts: { Count: > 0 } parts } entry)
            return;
        var claws = ClawIdsOf(parts);
        if (claws.Length == 0)
            return;
        var up = phys.Position.Normalized;
        var attitude = EffectiveAttitude;
        double? all = null;
        foreach (var id in claws)
        {
            if (entry.DockedNames is { } names && names.ContainsKey(id))
                continue;
            if (!AnimateGenericDeploy.IsArmed(DeployStateOf(entry, id)) || !TryFindPart(entry, id, out var claw)
                || GrappleSpecOfName(claw.PartName) is not { } spec)
                continue;
            var facing = Vec3.Dot(GrappleCapture.WorldOut(claw, attitude), up * -1.0);
            if (facing < spec.MinForwardDot)
                continue;
            all ??= VesselCollisionShape.BoxClearanceBelowCentre(parts, _partExtentsByPartName, attitude, up, _launchClampPartNames);
            var others = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in parts)
                if (p.PartName is { } n && !string.Equals(n, claw.PartName, StringComparison.Ordinal))
                    others.Add(n);
            var own = VesselCollisionShape.BoxClearanceBelowCentre(parts, _partExtentsByPartName, attitude, up, others);
            if (all is not double lowest || own is not double clawLowest)
                continue;
            if (!GrappleCapture.CanLatch(spec, true, lowest - clawLowest, facing, SurfaceRelativeSpeed(phys, body)))
                continue;
            World.SetDockedName(PrimaryVesselIndex, id, GrappleCapture.SurfaceMarker);
            GrappleLatchCount++;
            LastGrappleEvent = "latched onto the ground";
            return;
        }
    }
}
