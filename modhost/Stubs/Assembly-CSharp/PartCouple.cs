// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;

/// <summary>
/// Plan 2119 (slice 5): <c>Part.Couple</c>, the call the original's coupling ends in (KIS's <c>CouplePart</c> after it moved a part onto another, a mod's docking of a
/// part to a craft). The part becomes a child of <c>tgtPart</c>, and it and everything below it join the target's vessel [P: the original merges the two vessels]. The
/// nodes between the two are the caller's business (KIS sets their <c>attachedPart</c> before the call). The events are the original's: <c>onPartCouple</c> first,
/// then <c>onPartCoupleComplete</c>, <c>onVesselPartCountChanged</c> and <c>onVesselWasModified</c> for the vessel that grew. The flight learns of it through
/// <see cref="PeriapsisCoupled"/> only by the event, so the provider needs no seam of its own here.
/// </summary>
public partial class Part
{
    /// <summary>
    /// Plan 2119 (slice 5): the part and everything below it join the stand-in vessel of <paramref name="tgtPart"/> (what <see cref="Couple"/> does for a part that was not
    /// cut off that parent: a part that lay free put on a craft; the flight is told by the event, plan 2119's attach intent). A part coupled back onto the parent it came
    /// off (plan 2120) is moved by the provider instead.
    /// </summary>
    private void JoinVesselOf(Part tgtPart)
    {
        var left = vessel;
        var joined = tgtPart.vessel;
        if (joined != null && left != joined)
        {
            var subtree = new List<Part>();
            Collect(this, subtree);
            foreach (var part in subtree)
            {
                if (left != null)
                {
                    left.parts.Remove(part);
                    left.PeriapsisLeaveCrossfeed(part);
                    if (part.protoPartSnapshot is { } snapshot)
                        left.protoVessel.protoPartSnapshots.Remove(snapshot);
                }
                if (part.protoPartSnapshot is { } moved)
                {
                    moved.pVesselRef = joined.protoVessel;
                    joined.protoVessel.protoPartSnapshots.Add(moved);
                }
                joined.parts.Add(part);
                part.vessel = joined;
                part.crossfeedPartSet = joined.PeriapsisJoinCrossfeed(part);
                part.transform.SetParent(joined.transform, true);
            }
            left?.PeriapsisRefreshRoot();
        }
        joined?.PeriapsisRefreshRoot();
    }

    /// <summary>Plan 2119 (slice 5): true while <see cref="Couple"/> puts a part back on the parent it was cut off (plan 2120's re-dock: the provider merges the pieces, not the attach intent).</summary>
    public bool PeriapsisRedocking { get; private set; }

    /// <summary>Plan 2119 (slice 5): the original starts a coupled part's modules here (KIS calls it once the part it made is alive); the host started them when it made the part.</summary>
    public void InitializeModules()
    {
    }

    /// <summary>Plan 2119 (slice 5): the original lets a part held on a body (a wing) take its lift from it; nothing here (no body lift).</summary>
    public void CheckBodyLiftAttachment()
    {
    }

    private static void Collect(Part part, List<Part> into)
    {
        into.Add(part);
        foreach (var child in part.children)
            Collect(child, into);
    }
}

/// <summary>
/// Plan 2119 (slice 5): the members of a docking port that KIS's coupling reads (<c>KIS_Shared.WaitAndCouple</c> and <c>GetDockingNode</c> compile only with them, whether
/// or not the part has a port): which port is which by its reference node, the state machine and its states, the gender and snap settings, the other port.
/// The stand-in never docks (docking is the sim's, <c>docs/</c> on docking); values are the stock defaults [H].
/// </summary>
public partial class ModuleDockingNode
{
    public int dockingNodeModuleIndex;
    public string referenceAttachNode = "";
    public bool gendered;
    public bool genderFemale;
    public bool snapRotation;
    public float snapOffset;
    public HashSet<string> nodeTypes = new HashSet<string>();
    public ModuleDockingNode otherNode;
    public float undockEjectionForce = 0.1f;
    public KerbalFSM fsm = new KerbalFSM();
    public KFSMEvent on_nodeDistance = new KFSMEvent("Node Distance");

    /// <summary>The original starts the port's state machine a physics frame after a part is coupled; here it starts at once.</summary>
    public System.Collections.IEnumerator lateFSMStart(PartModule.StartState startState)
    {
        fsm.StartFSM(st_ready);
        yield break;
    }
}

public partial class KFSMState
{
    /// <summary>Whether the state may be left by <paramref name="evt"/> (the stand-in's machines have no guards).</summary>
    public bool IsValid(KFSMEvent evt) => true;
}

/// <summary>Plan 2119 (slice 5): the stock component that keeps a part's collisions from tunnelling; KIS adds and removes it on a part it moves. No effect here.</summary>
public partial class CollisionEnhancer : UnityEngine.MonoBehaviour
{
}

public partial class Part
{
    public CollisionEnhancer collisionEnhancer;
}

public partial class Vessel
{
    /// <summary>Plan 2119 (slice 5): the original drops the vessel's staging after a part was added (KIS asks for it); the flight keeps the staging here.</summary>
    public void ClearStaging()
    {
    }

    /// <summary>Plan 2119 (slice 5): the original re-reads whether the vessel is landed after a part was added; the flight decides that here.</summary>
    public bool checkLanded() => false;
}

public partial class CollisionManager
{
    /// <summary>Plan 2119 (slice 5): the original stops a part's colliders from colliding with the rest of its vessel for a while (a part just coupled); the stand-in's parts do not collide with each other.</summary>
    public static void IgnoreCollidersOnVessel(Vessel vessel, params UnityEngine.Collider[] colliders)
    {
    }
}

public static partial class GameEvents
{
    /// <summary>Plan 2119 (slice 5): raised when a vessel's number of parts changed (a part coupled to it; KIS fires it after the part it made is in place).</summary>
    public static EventData<Vessel> onVesselPartCountChanged = new EventData<Vessel>("onVesselPartCountChanged");
}
