// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// The primary vessel: one root node and one child per render part, plus the part models built by <see cref="ModelBuilder"/>.
/// </summary>
/// <remarks>
/// <para><b>Frame chain, sim part pose → Godot node transform.</b> Every step is exact, and each one has a self-test in
/// <see cref="GodotFrames.SelfTest"/>.</para>
/// <list type="number">
/// <item>Model vertex <c>m</c> (the <c>.mu</c> numbers, Unity-authored) → sim-assembly numbers <c>s = S·m</c>, the one
/// reflection of the import (<see cref="GodotFrames.MeshPosition"/>). Parts are authored in the assembly frame, whose stack
/// axis is +Y, so <c>s</c> is a right-handed assembly-frame point.</item>
/// <item>Assembly → body (plan 281): the snapshot already carries <c>VesselBodyLocalPosition = T·p_a</c> and
/// <c>VesselBodyLocalRotation = T·q·T⁻¹</c> (<c>CraftAssembly.AssemblyToBodyPose</c>), with <c>T = B·M</c>: the reflection M negates X (the craft file's numbers are left-handed, the sim's frame
/// right-handed) and B is the 90° about X <c>AssemblyToBodyBasis</c>. The body frame is the craft as built. The reflected mesh point is <c>M·s'</c> for the import's <c>s' = M·m</c>, so the
/// body-frame point is <c>b = P + (T·q·T⁻¹)·B·s' = P + (B·M·q·M)·s'</c>, which Unity's <c>ToUnityPartRotation</c> recovers (after its own X mirror) as <c>VesselBodyLocalRotation · B</c>.
/// This head uses that composition, <c>Q = VesselBodyLocalRotation · B</c>.</item>
/// <item>Part node (plan 281): basis <c>Rotation(Q)</c> and origin <c>Position(P)</c>, through <see cref="GodotFrames.VesselPartTransform"/>, the plain sim-to-Godot map of the body-frame
/// pose. A model point then sits at <c>S·(P + Q·(M·m))</c>. (Plans 258 and 278 posed the parts from a body frame that held the mirror image of the craft, with the X mirror applied
/// here: <c>M·S·P</c> and <c>M·(S·Q·S)·M⁻¹</c>. The same picture; the mirror now lives in the sim's map from the file, so the physics acts on the craft as drawn.)</item>
/// <item>Vessel root: position <c>Position(cameraLocal)</c>, basis <see cref="GodotFrames.RotationFromBodyAxes(Periapsis.Sim.Math.Float3, Periapsis.Sim.Math.Float3)"/>
/// from the snapshot's nose (body +Z) and up (body +Y). That is the conjugation of the sim attitude by the sim-to-Godot rotation, so a body
/// point <c>b</c> sits at <c>S·(pos + R·b)</c>.</item>
/// <item>Model nodes inside a part (<c>.mu</c> object tree): each Unity local TRS becomes <c>F·T·F⁻¹</c>
/// (<see cref="GodotFrames.ModelNodeTransform"/>), so a child of the model keeps its own authored pose under the same frame.</item>
/// </list>
/// <para><b>No X mirror here (plan 281).</b> Unity casts body-frame numbers into its root's local space through a mirror, because its display is left-handed and its root a
/// proper rotation built with <c>LookRotation</c> (docs/23 §1.2); that mirror is the Unity display's own. This head's world is right-handed, so the body frame goes through
/// the sim-to-Godot rotation as it is, for the part poses and for a body-frame vector drawn on screen alike. The oracle is the craft file composed by hand (<see cref="MirrorParityCheck"/>).</para>
/// <para>Part poses are the snapshot's. Gimbal nozzles and wheels (steer, spin, suspension) are posed each frame by
/// <see cref="PartPoseNodes"/> from the shared <see cref="PartPoseRules"/>, and launch clamp towers are unfolded to the ground by
/// <see cref="LaunchClampNodes"/> (plan 264). Plan 265 adds the rest of a part's state: deploy animation and sun tracking
/// (<see cref="DeployNodes"/>), chute canopies (<see cref="ChuteNodes"/>), linked meshes (<see cref="LinkedMeshNodes"/>), the shroud and variant
/// objects (<see cref="PartVisibility"/>), part lights (<see cref="PartLightNodes"/>) and the reentry heat tint (<see cref="PartHeatNodes"/>).
/// Plan 277 adds the engine plumes (<see cref="PlumeNodes"/>), kept in a container of their own so a click on a part never picks one.</para>
/// </remarks>
public sealed class VesselNodes
{
    private readonly Node3D _parent;
    private readonly ModelBuilder _models;
    private readonly PartCatalogue? _catalogue;
    private readonly string? _gameDataDirectory;
    private PartVariantSkin? _skin;
    private readonly Action<string> _log;
    private readonly Dictionary<string, Node3D> _templates;
    private readonly HashSet<string> _placeholderLogged;
    private readonly List<Node3D> _partNodes = new();
    private readonly List<string> _partIds = new();
    private readonly List<PartPoseNodes?> _partPoses = new();
    private readonly List<LaunchClampNodes?> _clamps = new();
    private readonly List<PartDefinition?> _definitions = new();
    private readonly List<DeployNodes?> _deploys = new();
    private readonly List<ChuteNodes?> _chutes = new();
    private readonly List<LinkedMeshNodes?> _linked = new();
    private readonly List<PartLightNodes?> _lights = new();
    private readonly Dictionary<string, (double Level, double ColourLevel)> _lightCarry = new(StringComparer.Ordinal);
    private readonly List<PartHeatNodes?> _heat = new();
    private readonly List<PartGlowNodes?> _glows = new();
    private readonly List<FairingShellNodes?> _fairings = new();
    private readonly List<PlumeNodes?> _plumes = new();
    private readonly List<FlagPaint?> _flagPaints = new();
    private readonly HashSet<int> _figureParts = new();
    private Transform3D _lastRootTransform;
    private bool _rootPosed;
    private readonly List<Transform3D> _lastPartTransforms = new();
    private readonly HashSet<int> _lastPartTransformValid = new();
    private readonly Node3D _plumeContainer;
    private double _plumeTime;
    private ulong _plumeUsec;
    private readonly Dictionary<string, ModelExtract> _modelExtracts;
    private const string ProbeLayout = "probe";

    /// <summary>Plan 1551: the layout of a craft that had parts and lost every one (destroyed): nothing is drawn, not even the probe stand-in.</summary>
    private const string DestroyedLayout = "destroyed";
    private string? _layout;
    private bool _rebuiltPending;
    private readonly HandoverStore _handover;

    /// <summary>
    /// Plan 362: the built parts of a craft that stopped being a vessel's layout (the controlled craft when a person goes outside), kept for a few seconds so the vessel that now draws that same
    /// craft (the other-vessel entry it became) takes the nodes over instead of building them all again (some 190 ms for 73 parts). Shared by the vessels of one flight.
    /// </summary>
    private sealed class HandoverStore
    {
        public readonly Dictionary<string, Stash> Items = new(StringComparer.Ordinal);

        /// <summary>
        /// Plan 391: where each part of the stashed layouts is, by part instance id. A staging splits one craft into several vessels whose parts are the old craft's: a part that
        /// is still a part of some vessel keeps its built nodes and state (a vessel takes them out of the stash by id) instead of being built again, which for a 600-part craft
        /// was 2 ms a part, a few seconds for every stage.
        /// </summary>
        public readonly Dictionary<string, (Stash Stash, int Index)> Parts = new(StringComparer.Ordinal);

        /// <summary>Plan 468: numbers the stashes of parts a vessel gave up while the rest stayed (their keys never equal a layout, so no vessel adopts one whole).</summary>
        public int ShrinkSerial;
    }

    private sealed class Stash
    {
        /// <summary>False once the stash was freed or taken over whole: its parts can no longer be taken one by one.</summary>
        public bool Alive = true;
        public HashSet<int> Taken = new();
        public ulong Frame;
        public double Lowest;
        public bool LowestStale;
        public bool Hidden;
        /// <summary>Plan 401: the parts' nodes stay where they were (under the old owner's root and plume container) until the frame is over; only a part another vessel takes moves.</summary>
        public bool Settled;
        public Node3D OwnerRoot = null!;
        public Node3D OwnerPlumes = null!;
        public Node3D Holders = null!;
        public Node3D Plumes = null!;
        public List<Node3D> PartNodes = null!;
        public List<string> PartIds = null!;
        public List<PartPoseNodes?> PartPoses = null!;
        public List<LaunchClampNodes?> Clamps = null!;
        public List<PartDefinition?> Definitions = null!;
        public List<DeployNodes?> Deploys = null!;
        public List<ChuteNodes?> Chutes = null!;
        public List<LinkedMeshNodes?> Linked = null!;
        public List<PartLightNodes?> Lights = null!;
        public List<PartHeatNodes?> Heat = null!;
        public List<PartGlowNodes?> Glows = null!;
        public List<FairingShellNodes?> Fairings = null!;
        public List<PlumeNodes?> Plumes_ = null!;
        public List<FlagPaint?> FlagPaints = null!;
        public HashSet<int> FigureParts = null!;
    }

    /// <summary>Frames a handed-over layout is kept waiting for its taker.</summary>
    private const ulong HandoverFrames = 300;

    /// <summary>The part nodes and plume tubes a stash left under this vessel's root for the length of a layout change (<see cref="ClearChildren"/> must not free them).</summary>
    private HashSet<Node>? _inPlace;
    private int _clampRedosLeft = 2;

    /// <summary>The snapshot list the built parts were last settled for (plan 468), so a later layout change can see which parts' draw-time state differs.</summary>
    private IReadOnlyList<RenderPartSnapshot>? _layoutParts;

    /// <summary>
    /// Plan 1782: the snapshot whose visibility rules (<see cref="PartVisibility"/>) the built nodes show, or null when they are not known for any (an adopted craft). A layout is the part
    /// names in order, so a change of a part's hidden objects, shrouds or variant switch does not change it: <see cref="SettleVisibility"/> applies it to the nodes.
    /// </summary>
    private IReadOnlyList<RenderPartSnapshot>? _visibilityOf;

    private static Vector3? ModelBlockScale(PartDefinition def)
    {
        var (x, y, z) = PartModelBlockScale.Read(def);
        return x == 1 && y == 1 && z == 1 ? null : new Vector3((float)x, (float)y, (float)z);
    }

    private Vector3? ModelBlockPosition(PartDefinition def)
    {
        // Plan 1010: the first block's own position, for a part with several blocks too (plan 890 read it for a single block only).
        var (placement, applies) = _gameDataDirectory is null ? (default(PartPlacement), false) : PartModelBlocks.FirstPlacement(def, _gameDataDirectory);
        var (x, y, z) = applies ? placement.Position : PartModelBlockPosition.Read(def);
        return x == 0 && y == 0 && z == 0 ? null : new Vector3((float)x, (float)y, (float)z);
    }

    private Quaternion? ModelBlockRotation(PartDefinition def)
    {
        var (placement, applies) = _gameDataDirectory is null ? (default(PartPlacement), false) : PartModelBlocks.FirstPlacement(def, _gameDataDirectory);
        return applies && placement.RotationDegrees != (0, 0, 0) ? ModelBuilder.UnityEuler(placement.RotationDegrees.X, placement.RotationDegrees.Y, placement.RotationDegrees.Z) : null;
    }

    private static List<T> PickBy<T>(List<T> source, int[] map)
    {
        var result = new List<T>(map.Length);
        foreach (var o in map)
            result.Add(source[o]);
        return result;
    }

    private static List<T> PickWhere<T>(List<T> source, bool[] kept, bool keep, int count)
    {
        var result = new List<T>(count);
        for (var i = 0; i < kept.Length; i++)
        {
            if (kept[i] == keep)
                result.Add(source[i]);
        }
        return result;
    }

    private static void Replace<T>(List<T> target, List<T> with)
    {
        target.Clear();
        target.AddRange(with);
    }

    /// <summary>
    /// Plan 468: when the new layout is the old one with parts taken away (a staging: the vessel keeps the part of the tree that holds its root, the rest become other vessels), the
    /// kept parts stay where they are, under this root with their state, and only the parts that left go to a stash for the vessels that now draw them. Stashing the whole craft and taking
    /// the kept parts back one by one cost 7 to 9 ms for 560 parts. False (nothing touched) when the new layout is anything else: more parts, a part with a new name, variant or no id, a
    /// person or flag, or nodes that were not settled for a snapshot.
    /// </summary>
    private bool TryShrinkInPlace(IReadOnlyList<RenderPartSnapshot> parts)
    {
        var oldParts = _layoutParts;
        var oldCount = _partNodes.Count;
        if (oldParts is null || _layout is null || _layout == ProbeLayout || _layout == DestroyedLayout || _figureParts.Count > 0 || parts.Count == 0 || parts.Count >= oldCount
            || oldParts.Count != oldCount || _partIds.Count != oldCount || _lights.Count != oldCount || _plumes.Count != oldCount || _flagPaints.Count != oldCount
            || _definitions.Count != oldCount || _deploys.Count != oldCount || _chutes.Count != oldCount || _linked.Count != oldCount || _heat.Count != oldCount
            || _glows.Count != oldCount || _fairings.Count != oldCount || _partPoses.Count != oldCount || _clamps.Count != oldCount)
            return false;
        var oldIndexOf = new Dictionary<string, int>(oldCount, StringComparer.Ordinal);
        for (var i = 0; i < oldCount; i++)
        {
            if (_partIds[i].Length == 0 || !oldIndexOf.TryAdd(_partIds[i], i))
                return false;
        }
        var map = new int[parts.Count];
        var kept = new bool[oldCount];
        for (var j = 0; j < parts.Count; j++)
        {
            var part = parts[j];
            if (part.PartInstanceId is not { Length: > 0 } id || !oldIndexOf.TryGetValue(id, out var o) || kept[o])
                return false;
            var was = oldParts[o];
            if (!string.Equals(part.PartName, was.PartName, StringComparison.Ordinal) || !string.Equals(part.VariantName, was.VariantName, StringComparison.Ordinal)
                || !Periapsis.Data.Parts.B9PartSwitch.SameChoices(part.B9Choices, was.B9Choices) // plan 678: another subtype is another part to draw
                || CrewFigureRules.IsCrewOrFlagPart(part.PartName))
                return false;
            kept[o] = true;
            map[j] = o;
        }

        var removedCount = oldCount - parts.Count;
        var stash = new Stash
        {
            Frame = Engine.GetProcessFrames(),
            Lowest = _lowest,
            LowestStale = true,
            Holders = new Node3D { Name = "HandoverParts", ProcessMode = Node.ProcessModeEnum.Disabled },
            Plumes = new Node3D { Name = "HandoverPlumes", ProcessMode = Node.ProcessModeEnum.Disabled },
            PartNodes = PickWhere(_partNodes, kept, false, removedCount),
            PartIds = PickWhere(_partIds, kept, false, removedCount),
            PartPoses = PickWhere(_partPoses, kept, false, removedCount),
            Clamps = PickWhere(_clamps, kept, false, removedCount),
            Definitions = PickWhere(_definitions, kept, false, removedCount),
            Deploys = PickWhere(_deploys, kept, false, removedCount),
            Chutes = PickWhere(_chutes, kept, false, removedCount),
            Linked = PickWhere(_linked, kept, false, removedCount),
            Lights = PickWhere(_lights, kept, false, removedCount),
            Heat = PickWhere(_heat, kept, false, removedCount),
            Glows = PickWhere(_glows, kept, false, removedCount),
            Fairings = PickWhere(_fairings, kept, false, removedCount),
            Plumes_ = PickWhere(_plumes, kept, false, removedCount),
            FlagPaints = PickWhere(_flagPaints, kept, false, removedCount),
            FigureParts = new HashSet<int>(),
            OwnerRoot = Root,
            OwnerPlumes = _plumeContainer,
        };
        _parent.AddChild(stash.Holders);
        _parent.AddChild(stash.Plumes);
        _handover.Items["#shrunk" + (++_handover.ShrinkSerial)] = stash;
        for (var i = 0; i < stash.PartIds.Count; i++)
            _handover.Parts[stash.PartIds[i]] = (stash, i);

        // What can change while a part stays: the shrouds that hide under a stack child, and the linked mesh. Only a part whose snapshot says something new gets the call.
        var holders = PickBy(_partNodes, map);
        var linked = PickBy(_linked, map);
        for (var j = 0; j < parts.Count; j++)
        {
            var part = parts[j];
            var was = oldParts[map[j]];
            var visibilityChanged = VisibilityChanged(part, was);
            var linkChanged = !Equals(part.LinkedMesh, was.LinkedMesh);
            if (!visibilityChanged && !linkChanged)
                continue;
            if (_definitions[map[j]] is { } def && holders[j].GetChildCount() > 0 && holders[j].GetChild(0) is Node3D clone)
            {
                if (visibilityChanged)
                    PartVisibility.ApplyIfChanged(clone, def, part.VariantName, part.HasStackChildBelow, part.B9Choices, part.ShroudHidden, part.CradleReleased, part.CradleOnly, part.JettisonedObjects, part.JettisonOnly, part.HiddenModelObjects);
                if (linkChanged)
                    linked[j]?.Apply(part.LinkedMesh);
            }
        }

        var lastTransforms = new List<Transform3D>(map.Length);
        var lastValid = new HashSet<int>();
        for (var j = 0; j < map.Length; j++)
        {
            lastTransforms.Add(map[j] < _lastPartTransforms.Count ? _lastPartTransforms[map[j]] : default);
            if (_lastPartTransformValid.Contains(map[j]))
                lastValid.Add(j);
        }
        Replace(_lastPartTransforms, lastTransforms);
        _lastPartTransformValid.Clear();
        _lastPartTransformValid.UnionWith(lastValid);
        Replace(_partNodes, holders);
        Replace(_partIds, PickBy(_partIds, map));
        Replace(_partPoses, PickBy(_partPoses, map));
        Replace(_clamps, PickBy(_clamps, map));
        Replace(_definitions, PickBy(_definitions, map));
        Replace(_deploys, PickBy(_deploys, map));
        Replace(_chutes, PickBy(_chutes, map));
        Replace(_linked, linked);
        Replace(_lights, PickBy(_lights, map));
        Replace(_heat, PickBy(_heat, map));
        Replace(_glows, PickBy(_glows, map));
        Replace(_fairings, PickBy(_fairings, map));
        Replace(_plumes, PickBy(_plumes, map));
        Replace(_flagPaints, PickBy(_flagPaints, map));
        return true;
    }

    private void StashOutgoing()
    {
        if (_layout is null || _layout == ProbeLayout || _layout == DestroyedLayout || _partNodes.Count == 0)
            return;
        if (_handover.Items.Remove(_layout, out var older))
            FreeStash(older);
        var stash = new Stash
        {
            Frame = Engine.GetProcessFrames(),
            Lowest = _lowest,
            LowestStale = _lowestStale,
            Holders = new Node3D { Name = "HandoverParts", ProcessMode = Node.ProcessModeEnum.Disabled },
            Plumes = new Node3D { Name = "HandoverPlumes", ProcessMode = Node.ProcessModeEnum.Disabled },
            PartNodes = new List<Node3D>(_partNodes),
            PartIds = new List<string>(_partIds),
            PartPoses = new List<PartPoseNodes?>(_partPoses),
            Clamps = new List<LaunchClampNodes?>(_clamps),
            Definitions = new List<PartDefinition?>(_definitions),
            Deploys = new List<DeployNodes?>(_deploys),
            Chutes = new List<ChuteNodes?>(_chutes),
            Linked = new List<LinkedMeshNodes?>(_linked),
            Lights = new List<PartLightNodes?>(_lights),
            Heat = new List<PartHeatNodes?>(_heat),
            Glows = new List<PartGlowNodes?>(_glows),
            Fairings = new List<FairingShellNodes?>(_fairings),
            Plumes_ = new List<PlumeNodes?>(_plumes),
            FlagPaints = new List<FlagPaint?>(_flagPaints),
            FigureParts = new HashSet<int>(_figureParts),
        };
        stash.OwnerRoot = Root;
        stash.OwnerPlumes = _plumeContainer;
        _parent.AddChild(stash.Holders);
        _parent.AddChild(stash.Plumes);
        // Plan 401: the part nodes stay under this vessel's root (a staging moved all 600 of them to the stash and 450 back, 25 ms); only what is not a part's own node goes now.
        _inPlace = new HashSet<Node>(stash.PartNodes);
        var holderCount = _inPlace.Count;
        foreach (var plumes in stash.Plumes_)
        {
            if (plumes is null)
                continue;
            foreach (var nozzle in plumes.Nozzles)
                _inPlace.Add(nozzle.Tube);
        }
        // Plan 456: when the root holds nothing but the part holders (the usual case) there is nothing to move, and walking 600 children across the engine boundary to learn so was 4 ms of a stage press.
        var tubeCount = _inPlace.Count - holderCount;
        if (Root.GetChildCount() != holderCount)
        {
            foreach (var child in Root.GetChildren().ToList())
            {
                if (_inPlace.Contains(child))
                    continue;
                Root.RemoveChild(child);
                stash.Holders.AddChild(child);
            }
        }
        if (_plumeContainer.GetChildCount() != tubeCount)
        {
            foreach (var child in _plumeContainer.GetChildren().ToList())
            {
                if (_inPlace.Contains(child))
                    continue;
                _plumeContainer.RemoveChild(child);
                stash.Plumes.AddChild(child);
            }
        }
        for (var i = 0; i < stash.PartIds.Count; i++)
        {
            if (stash.PartIds[i].Length > 0 && !stash.FigureParts.Contains(i))
                _handover.Parts[stash.PartIds[i]] = (stash, i);
        }
        ForgetParts();
        _handover.Items[_layout] = stash;
    }

    /// <summary>
    /// Plan 391: takes the built nodes and state of the part with this instance id out of a stash, into this vessel, if a stash holds a part of that name under it. The holder moves under
    /// this vessel's root and its plume tubes under this vessel's plume container; every per-part object comes with it (so a deployed panel stays deployed and a lit lamp stays lit).
    /// </summary>
    private bool TryTakePart(RenderPartSnapshot part)
    {
        if (part.PartInstanceId is not { Length: > 0 } id || !_handover.Parts.TryGetValue(id, out var where))
            return false;
        var (stash, i) = where;
        // The holder's own name is not a safe key (the engine renames a node that shares its parent's child name); the part's definition object is.
        if (!stash.Alive || stash.Taken.Contains(i) || _catalogue is null || !_catalogue.TryGet(part.PartName, out var wanted)
            || wanted is null || !ReferenceEquals(stash.Definitions[i], wanted))
        {
            if (!stash.Alive)
                _handover.Parts.Remove(id);
            return false;
        }
        var lapTake = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        _handover.Parts.Remove(id);
        stash.Taken.Add(i);
        var holder = stash.PartNodes[i];
        if (!GodotObject.IsInstanceValid(holder))
        {
            // Plan 451: a node freed behind the stash's back is not a part that can be taken; the part is built fresh.
            stash.Taken.Add(i);
            return false;
        }
        // Plan 456: a part of this vessel's own outgoing layout is still under this vessel's root until the frame settles the stash; asking the engine for its parent was 560 calls of a stage press.
        var stillHere = !stash.Settled && ReferenceEquals(stash.OwnerRoot, Root);
        if (!stillHere && !ReferenceEquals(holder.GetParent(), Root))
        {
            holder.GetParent()?.RemoveChild(holder);
            Root.AddChild(holder);
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.take.holder", ref lapTake);
        if (!(!stash.Settled && ReferenceEquals(stash.OwnerPlumes, _plumeContainer)))
            stash.Plumes_[i]?.MoveTubesTo(_plumeContainer);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.take.tubes", ref lapTake);
        _partNodes.Add(holder);
        _partIds.Add(id);
        _partPoses.Add(stash.PartPoses[i]);
        _clamps.Add(stash.Clamps[i]);
        _definitions.Add(stash.Definitions[i]);
        _deploys.Add(stash.Deploys[i]);
        _chutes.Add(stash.Chutes[i]);
        _linked.Add(stash.Linked[i]);
        _lights.Add(stash.Lights[i]);
        _heat.Add(stash.Heat[i]);
        _glows.Add(stash.Glows[i]);
        _fairings.Add(stash.Fairings[i]);
        _plumes.Add(stash.Plumes_[i]);
        _flagPaints.Add(stash.FlagPaints[i]);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.take.lists", ref lapTake);
        // What can change while the part stays: the shrouds that hide under a stack child, and the linked mesh.
        if (stash.Definitions[i] is { } def && holder.GetChildCount() > 0 && holder.GetChild(0) is Node3D clone)
        {
            PartVisibility.ApplyIfChanged(clone, def, part.VariantName, part.HasStackChildBelow, part.B9Choices, part.ShroudHidden, part.CradleReleased, part.CradleOnly, part.JettisonedObjects, part.JettisonOnly, part.HiddenModelObjects);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.take.visibility", ref lapTake);
            stash.Linked[i]?.Apply(part.LinkedMesh);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.take.linked", ref lapTake);
        }
        return true;
    }

    private bool TryAdopt(string layout)
    {
        if (!_handover.Items.Remove(layout, out var stash))
            return false;
        if (stash.Taken.Count > 0 || stash.PartNodes.Any(n => !GodotObject.IsInstanceValid(n)))
        {
            // Plan 451: a stash some of whose parts another vessel took (they are drawn under that vessel's root, and freed with it) or whose node was freed cannot be adopted whole: the adopted
            // lists would hold nodes this vessel does not own. The layout is built fresh (the parts still in the stash are taken one by one; the stash stays until it expires).
            _handover.Items[layout] = stash;
            return false;
        }
        ClearChildren();
        _lowest = stash.Lowest;
        _lowestStale = stash.LowestStale;
        // Plan 401: the nodes of an unsettled stash are still under their old owner's root; every part not taken by another vessel comes over from wherever it is.
        for (var i = 0; i < stash.PartNodes.Count; i++)
        {
            if (stash.Taken.Contains(i))
                continue;
            var node = stash.PartNodes[i];
            if (!ReferenceEquals(node.GetParent(), Root))
            {
                node.GetParent()?.RemoveChild(node);
                Root.AddChild(node);
            }
            stash.Plumes_[i]?.MoveTubesTo(_plumeContainer);
        }
        foreach (var child in stash.Holders.GetChildren().ToList())
        {
            stash.Holders.RemoveChild(child);
            Root.AddChild(child);
        }
        foreach (var child in stash.Plumes.GetChildren().ToList())
        {
            stash.Plumes.RemoveChild(child);
            _plumeContainer.AddChild(child);
        }
        _partNodes.AddRange(stash.PartNodes);
        _partIds.AddRange(stash.PartIds);
        _partPoses.AddRange(stash.PartPoses);
        _clamps.AddRange(stash.Clamps);
        _definitions.AddRange(stash.Definitions);
        _deploys.AddRange(stash.Deploys);
        _chutes.AddRange(stash.Chutes);
        _linked.AddRange(stash.Linked);
        _lights.AddRange(stash.Lights);
        _heat.AddRange(stash.Heat);
        _glows.AddRange(stash.Glows);
        _fairings.AddRange(stash.Fairings);
        _plumes.AddRange(stash.Plumes_);
        _flagPaints.AddRange(stash.FlagPaints);
        foreach (var i in stash.FigureParts)
            _figureParts.Add(i);
        stash.Holders.QueueFree();
        stash.Plumes.QueueFree();
        stash.Alive = false;
        return true;
    }

    private void FreeStash(Stash stash)
    {
        stash.Alive = false;
        foreach (var id in stash.PartIds)
        {
            if (_handover.Parts.TryGetValue(id, out var entry) && ReferenceEquals(entry.Stash, stash))
                _handover.Parts.Remove(id);
        }
        Settle(stash);
        stash.Holders.QueueFree();
        stash.Plumes.QueueFree();
    }

    /// <summary>
    /// Plan 2329: true (the default) settles the handed-over stashes in <see cref="Update"/>. A vessel whose <see cref="Update"/> runs before other takers of the same stashes sets it
    /// false (<see cref="OtherVesselNodes"/> does for its pieces, the stashes are settled once after the last of them took its parts, through <see cref="SettleHandovers"/>): a
    /// settle that moves a stash's untaken holders out and a taker that moves them back in the same frame is two engine moves per handed-over holder for nothing.
    /// </summary>
    public bool SettlesHandoversInUpdate { get; set; } = true;

    /// <summary>
    /// Plan 2329: settles the stashes of the flight and hides the handed-over nodes nobody took (the same work <see cref="Update"/> does when <see cref="SettlesHandoversInUpdate"/>
    /// is true). Call it once, after every taker of the frame has taken its parts; a stash already settled is not touched again.
    /// </summary>
    public void SettleHandovers() => HideUnclaimedHandovers();

    /// <summary>
    /// Hides the handed-over nodes nobody took in this frame, so they are not drawn (a stash is left visible until then: switching a big tree's visibility twice for nothing costs more than
    /// the hand-over; a taker moves it back within the frame). The primary vessel's update, last in the frame, calls this.
    /// </summary>
    private void HideUnclaimedHandovers()
    {
        foreach (var stash in _handover.Items.Values)
        {
            Settle(stash);
            if (stash.Hidden)
                continue;
            stash.Hidden = true;
            stash.Holders.Visible = false;
            stash.Plumes.Visible = false;
        }
    }

    /// <summary>
    /// Plan 401: moves the nodes of a stash that nobody took (and are still under the owner's root and plume container) into the stash's own holders, where they wait hidden. Run once, when the
    /// frame's takers are done; a part that was taken stays with its taker.
    /// </summary>
    private static void Settle(Stash stash)
    {
        if (stash.Settled)
            return;
        stash.Settled = true;
        for (var i = 0; i < stash.PartNodes.Count; i++)
        {
            if (stash.Taken.Contains(i))
                continue;
            var node = stash.PartNodes[i];
            if (!GodotObject.IsInstanceValid(node))
                continue;
            if (!ReferenceEquals(node.GetParent(), stash.Holders))
            {
                node.GetParent()?.RemoveChild(node);
                stash.Holders.AddChild(node);
            }
            stash.Plumes_[i]?.MoveTubesTo(stash.Plumes);
        }
    }

    private readonly List<string> _expiredHandoverKeys = new();

    private void ExpireHandovers()
    {
        if (_handover.Items.Count == 0)
            return;
        // Plan 2308: the stashes that expired are found in a kept list (the LINQ chain and its list were made every frame while any stash was waiting).
        var now = Engine.GetProcessFrames();
        var expired = _expiredHandoverKeys;
        expired.Clear();
        foreach (var pair in _handover.Items)
        {
            if (now - pair.Value.Frame > HandoverFrames)
                expired.Add(pair.Key);
        }
        for (var i = 0; i < expired.Count; i++)
        {
            FreeStash(_handover.Items[expired[i]]);
            _handover.Items.Remove(expired[i]);
        }
        expired.Clear();
    }

    private void ForgetParts()
    {
        _lastPartTransforms.Clear();
        _lastPartTransformValid.Clear();
        _partNodes.Clear();
        _partIds.Clear();
        _partPoses.Clear();
        _clamps.Clear();
        _definitions.Clear();
        _deploys.Clear();
        _chutes.Clear();
        _linked.Clear();
        _lights.Clear();
        _heat.Clear();
        _glows.Clear();
        _fairings.Clear();
        _plumes.Clear();
        _flagPaints.Clear();
        _figureParts.Clear();
    }

    /// <summary>The vessel root (body frame origin = centre of mass).</summary>
    public Node3D Root { get; }

    /// <summary>The part nodes, in the snapshot's part order (empty for the probe fallback).</summary>
    public IReadOnlyList<Node3D> PartNodes => _partNodes;

    /// <summary>The part instance ids, in the snapshot's part order (empty for the probe fallback).</summary>
    public IReadOnlyList<string> PartIds => _partIds;

    /// <summary>
    /// The index of the part whose model contains <paramref name="node"/> (the holder itself or anything under it), or -1. Picking maps a hit
    /// mesh to its part through this.
    /// </summary>
    public int PartIndexOf(Node? node)
    {
        while (node is not null && !ReferenceEquals(node, Root))
        {
            if (node.GetParent() is { } parent && ReferenceEquals(parent, Root))
                return node is Node3D holder ? _partNodes.IndexOf(holder) : -1;
            node = node.GetParent();
        }
        return -1;
    }

    /// <summary>The drawn meshes a click can hit: every visible mesh of every part. Optionally only the meshes of one part.</summary>
    public IEnumerable<MeshInstance3D> PickMeshes(int? partIndex = null)
    {
        for (var i = 0; i < _partNodes.Count; i++)
        {
            if (partIndex is { } only && only != i)
                continue;
            foreach (var mesh in PartMeshes(_partNodes[i]))
                yield return mesh;
        }
    }

    private static IEnumerable<MeshInstance3D> PartMeshes(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            // Plan 373: a lamp's flare and diffuser are not part of the part a click or the cursor means.
            if (child is MeshInstance3D { Mesh: not null } mesh && mesh.IsVisibleInTree() && !mesh.HasMeta(PartLightNodes.EffectMeta) && !mesh.HasMeta(PartLightNodes.LensMeta))
                yield return mesh;
            foreach (var deeper in PartMeshes(child))
                yield return deeper;
        }
    }

    /// <summary>The posed transforms of each part, in the snapshot's part order (null for a part with nothing to pose).</summary>
    public IReadOnlyList<PartPoseNodes?> PartPoses => _partPoses;

    /// <summary>The parsed model of a part by name, or null (placeholder parts; harness checks count nozzles from it).</summary>
    public ModelExtract? ModelExtractFor(string partName) => _modelExtracts.TryGetValue(partName, out var model) ? model : null;

    /// <summary>Plan 403: the part catalogue this vessel is drawn from.</summary>
    public PartCatalogue? Catalogue => _catalogue;

    /// <summary>Plan 403: the GameData folder the parts are read from.</summary>
    public string? GameDataDirectory => _gameDataDirectory;

    /// <summary>Plan 403: the node a part is drawn under (its model's clone is the first child), by instance id; null when the vessel has no such part built.</summary>
    public Node3D? PartHolder(string partInstanceId)
    {
        var i = _partIds.IndexOf(partInstanceId);
        return i >= 0 && i < _partNodes.Count && GodotObject.IsInstanceValid(_partNodes[i]) ? _partNodes[i] : null;
    }

    /// <summary>The catalogue definition of the part at a snapshot index, or null (placeholder parts).</summary>
    public PartDefinition? PartDefinitionAt(int index) => index >= 0 && index < _definitions.Count ? _definitions[index] : null;

    /// <summary>The deploy animation of each part, in the snapshot's part order (null for a part with none).</summary>
    public IReadOnlyList<DeployNodes?> Deploys => _deploys;

    /// <summary>The chute canopy of each part, in the snapshot's part order (null for a part with none).</summary>
    public IReadOnlyList<ChuteNodes?> Chutes => _chutes;

    /// <summary>The linked mesh of each part, in the snapshot's part order (null for a part with none).</summary>
    public IReadOnlyList<LinkedMeshNodes?> LinkedMeshes => _linked;

    /// <summary>The lights of each part, in the snapshot's part order (null for a part without a <c>ModuleLight</c>).</summary>
    public IReadOnlyList<PartLightNodes?> Lights => _lights;

    /// <summary>The heat tint of each part, in the snapshot's part order (null for a placeholder part).</summary>
    public IReadOnlyList<PartHeatNodes?> HeatTints => _heat;

    /// <summary>The throttle and heat emissive glow of each part, in the snapshot's part order (null for a part with no glow animation; plan 295).</summary>
    public IReadOnlyList<PartGlowNodes?> Glows => _glows;

    /// <summary>The fairing shell of each part (plan 378), by part index; null for a part that is not a fairing.</summary>
    public IReadOnlyList<FairingShellNodes?> Fairings => _fairings;

    /// <summary>The plumes of each part, in the snapshot's part order (null for a part that is not an engine).</summary>
    public IReadOnlyList<PlumeNodes?> Plumes => _plumes;

    /// <summary>Wall time of the plume updates of the last <see cref="Update"/>, milliseconds (harness cost reading).</summary>
    public double LastPlumeMilliseconds => _plumeUsec / 1000.0;

    /// <summary>
    /// The role of the person this vessel is (plan 285), for the colour of their suit; null for a craft or when the roster does not know them. Set by <see cref="Boot"/>.
    /// A person outside and a flag are drawn as the shared project-authored figures (<see cref="CrewFigureNodes"/>), never with the install's models.
    /// </summary>
    public Func<string?>? CrewRole { get; set; }

    /// <summary>Plan 348: whether the person this vessel is is a woman, for which of the install's two figures is drawn. Set by <see cref="Boot"/>.</summary>
    public Func<bool>? CrewFemale { get; set; }

    /// <summary>Plan 1469: whether the person this vessel is wears the slim suit (the roster's <c>suit = Slim</c>), so the slim walking figure is drawn. Set by <see cref="Boot"/>.</summary>
    public Func<bool>? CrewSlim { get; set; }

    /// <summary>Plan 348: what the person this vessel is is doing, for choosing the figure's animation clip. Set by <see cref="Boot"/>.</summary>
    public Func<Periapsis.Sim.Presentation.CrewMotion>? CrewMotion { get; set; }

    /// <summary>Plan 348: the figures drawn for people (one per person vessel: harness reads their clips and poses).</summary>
    public IEnumerable<CrewFigureActor> CrewFigures => Root.FindChildren("*", "Node3D", true, false).OfType<CrewFigureActor>();

    /// <summary>
    /// Plan 2119 (slice 7): the install's figure of the primary vessel when that is a person outside (the first part's holder's first child), or null: no person, or the
    /// project's stand-in figure while the install's is still being built. The head reads its bones' poses for a mod (<see cref="ExternalInputForwarder.SendBones"/>).
    /// </summary>
    public CrewFigureActor? PrimaryCrewFigure => _partNodes.Count > 0 && _partNodes[0].GetChildCount() > 0 ? _partNodes[0].GetChild(0) as CrewFigureActor : null;

    /// <summary>The throttle the engines burn at (the session's current controls). Set by <see cref="Boot"/>.</summary>
    public Func<double>? ThrottleProvider { get; set; }

    /// <summary>Plan 361: the surface-relative speed of the last pose, m/s (the jet trail's stretch).</summary>
    public double AirspeedMetresPerSecond { get; private set; }

    /// <summary>Plan 610: the direction the air moves past the craft in the last pose (world frame), null when unknown; the air effects' axis.</summary>
    public Vector3? AirflowWorld { get; private set; }

    /// <summary>Ambient static pressure at the vessel, atm (<c>PrimaryAmbientPressureAtm</c>). Set by <see cref="Boot"/>.</summary>
    public Func<double>? AmbientPressureProvider { get; set; }

    /// <summary>Height of the centre of mass over the terrain, metres (radar altitude); infinity when unknown. Set by <see cref="Boot"/>.</summary>
    public Func<double>? RadarAltitudeProvider { get; set; }

    /// <summary>The world up at the vessel (away from the body centre), for the ground under a plume. Set by <see cref="Boot"/>.</summary>
    public Func<Vector3>? RadialUpProvider { get; set; }

    /// <summary>
    /// Plan 411: whether the vessel floats in the sea (splashed, or a person swimming), with the radial up (world frame) and its body-local position (the water mesh's tiling frame).
    /// While it does, the drawn root rises and leans a little with the waves (<see cref="WaveBobRules"/>); the sim state is untouched.
    /// </summary>
    public Func<(bool Floating, Vector3 Up, Vector3 BodyLocal)>? FloatingProvider { get; set; }

    private IReadOnlyList<RenderPartSnapshot>? _extentParts;
    private double _extentMetres;

    /// <summary>The rise and lean of a floating vessel (plan 411) applied to its root transform.</summary>
    private Transform3D WithWaveBob(Transform3D root, IReadOnlyList<RenderPartSnapshot> parts)
    {
        if (FloatingProvider?.Invoke() is not { Floating: true } fl)
            return root;
        if (!ReferenceEquals(_extentParts, parts))
        {
            var extent = 0.0;
            foreach (var p in parts)
                extent = Math.Max(extent, 2.0 * Math.Sqrt(p.VesselBodyLocalPosition.X * p.VesselBodyLocalPosition.X + p.VesselBodyLocalPosition.Y * p.VesselBodyLocalPosition.Y + p.VesselBodyLocalPosition.Z * p.VesselBodyLocalPosition.Z) + 1.0);
            _extentParts = parts;
            _extentMetres = extent;
        }
        const double period = WaveBobRules.TilePeriodMetres;
        double Mod(double v) => v - Math.Floor(v / period) * period;
        var bob = WaveBobRules.At(Mod(fl.BodyLocal.X), Mod(fl.BodyLocal.Y), Mod(fl.BodyLocal.Z), Time.GetTicksMsec() / 1000.0 % 3600.0, _extentMetres);
        var up = fl.Up.Normalized();
        var origin = root.Origin + up * (float)bob.HeightMetres;
        var slope = new Vector3((float)bob.SlopeX, (float)bob.SlopeY, (float)bob.SlopeZ);
        slope -= up * slope.Dot(up);
        var angle = slope.Length();
        var basis = root.Basis;
        if (angle > 1e-6f)
            basis = new Basis(up.Cross(slope).Normalized(), angle) * basis;
        return new Transform3D(basis, origin);
    }

    /// <summary>The part model's clone node under the holder of the part at an index.</summary>
    public Node3D? CloneAt(int index) =>
        index >= 0 && index < _partNodes.Count && _partNodes[index].GetChildCount() > 0 ? _partNodes[index].GetChild(0) as Node3D : null;

    /// <summary>
    /// The direction a panel faces in the body frame (the session's tracking turn), by part instance id, or null. Set by <see cref="Boot"/>.
    /// The pivot then turns to it at once, like the Unity head, so the picture matches the electric charge the sim computes.
    /// </summary>
    public Func<string, Periapsis.Sim.Math.Vec3?>? SolarFacingBody { get; set; }

    /// <summary>Whether the light of a part is on, by part instance id. Set by <see cref="Boot"/>.</summary>
    public Func<string, bool>? LightOn { get; set; }

    /// <summary>Plan 1409: the parts a resource transfer takes from and gives to (part id to mark), or null/empty for none; the resource transfer window's marks, written to a part only when they change.</summary>
    public IReadOnlyDictionary<string, PartHeatNodes.TransferMark>? TransferMarks { get; set; }

    /// <summary>The temperature over the limit of each part that has one, by part instance id (the primary vessel only). Set by <see cref="Boot"/>.</summary>
    public Func<IReadOnlyDictionary<string, double>?>? HeatRatios { get; set; }

    /// <summary>Plan 1440: the colour animators' scalars of each part (a radiator's loop temperature over its range, a tank's fill), by part instance id then animator id (the primary vessel only). Set by <see cref="Boot"/>.</summary>
    public Func<IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>?>? ModuleScalars { get; set; }

    private IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>? _moduleScalars;

    /// <summary>Plan 448: the ablator left as a fraction of full of each part that carries ablator, by part instance id (the primary vessel only). Set by <see cref="Boot"/>.</summary>
    public Func<IReadOnlyDictionary<string, double>?>? AblatorFractions { get; set; }

    /// <summary>Harness: when set, every shield shows the char of this ablator fraction instead of the session's.</summary>
    public double? ForcedAblatorFraction { get; set; }

    private IReadOnlyDictionary<string, double>? _ablatorFractions;

    /// <summary>Harness: false makes the panels seek the sun at the tracking rate instead of turning to the session's facing at once.</summary>
    public bool UseSimFacing { get; set; } = true;

    /// <summary>Harness: when set, every part shows the tint of this temperature ratio instead of the session's.</summary>
    public double? ForcedHeatRatio { get; set; }

    /// <summary>Plan 1618: the parts drawn bent by a joint near its limit (<see cref="DemoFreePlaySession.StressBends"/>), or null.</summary>
    public IReadOnlyDictionary<string, (Periapsis.Sim.Math.Quat Rotation, Periapsis.Sim.Math.Vec3 Offset)>? StressBends { get; set; }

    /// <summary>Plan 1618: the stress overlay's per-part load ratios (green to red), or null while the overlay is off.</summary>
    public IReadOnlyDictionary<string, double>? StressRatios { get; set; }

    /// <summary>Harness: when set, the canopies trail along this airflow (Godot world) at <see cref="AirspeedOverride"/> instead of the snapshot's.</summary>
    public Vector3? AirflowOverride { get; set; }

    /// <summary>Harness: the airspeed that goes with <see cref="AirflowOverride"/>.</summary>
    public double AirspeedOverride { get; set; }

    /// <summary>The launch clamp of each part, in the snapshot's part order (null for a part that is not a clamp).</summary>
    public IReadOnlyList<LaunchClampNodes?> Clamps => _clamps;

    /// <summary>
    /// First surface below an origin along a direction, in the Godot world (the drawn facility surfaces), for the clamp towers; null
    /// until the head can answer. Set by <see cref="Boot"/> once the space centre exists.
    /// </summary>
    public Func<Vector3, Vector3, Vector3?>? GroundProbe { get; set; }

    /// <summary>
    /// First collision surface below an origin along a direction, in the Godot world, for the plumes (plan 277): the same triangles the Unity head's colliders are,
    /// from the facility collision world, so a visual-only mesh (the grating over the flame trench) is not ground. Null until the head can answer.
    /// </summary>
    public Func<Vector3, Vector3, Vector3?>? PlumeGroundProbe { get; set; }

    /// <summary>Radial up at the vessel's site in the Godot world, for the clamp towers; null until the head can answer.</summary>
    public Func<Vector3>? UpProvider { get; set; }

    /// <summary>Plan 697: makes the node of a held asteroid from its shape seed and radius (the part has no model file); null draws nothing for it.</summary>
    public Func<int, double, Node3D>? HeldRockBuilder { get; set; }

    /// <summary>
    /// Lowest point of the built vessel along the body's up axis, in metres relative to the root (negative: below the centre of
    /// mass). Measured from the rendered geometry once the parts are posed. NaN until the first update.
    /// </summary>
    public double LowestPointMetres
    {
        get
        {
            if (_lowestStale)
            {
                _lowestStale = false;
                _lowest = MeasureLowestPoint();
            }
            return _lowest;
        }
        private set
        {
            _lowest = value;
            _lowestStale = false;
        }
    }

    private double _lowest = double.NaN;
    private bool _lowestStale;

    public VesselNodes(Node3D parent, PartCatalogue? catalogue, string? gameDataDirectory, Action<string> log)
        : this(parent, catalogue, gameDataDirectory, log, new ModelBuilder(new TextureCache(log)),
            new Dictionary<string, Node3D>(StringComparer.Ordinal), new Dictionary<string, ModelExtract>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal), new HandoverStore())
    {
    }

    /// <summary>
    /// A second vessel drawn from the same part models as <paramref name="shared"/> (plan 286: another vessel of the flight): the model builder, the textures, the part templates and the parsed
    /// models are shared, so a craft already built for the controlled vessel costs the other one no second parse.
    /// </summary>
    public VesselNodes(Node3D parent, VesselNodes shared)
        : this(parent, shared._catalogue, shared._gameDataDirectory, shared._log, shared._models, shared._templates, shared._modelExtracts, shared._placeholderLogged, shared._handover)
    {
        HeldRockBuilder = shared.HeldRockBuilder; // plan 697
    }

    private VesselNodes(Node3D parent, PartCatalogue? catalogue, string? gameDataDirectory, Action<string> log, ModelBuilder models,
        Dictionary<string, Node3D> templates, Dictionary<string, ModelExtract> modelExtracts, HashSet<string> placeholderLogged, HandoverStore handover)
    {
        _handover = handover;
        _parent = parent;
        _catalogue = catalogue;
        _gameDataDirectory = gameDataDirectory;
        _log = log;
        _models = models;
        _templates = templates;
        _modelExtracts = modelExtracts;
        _placeholderLogged = placeholderLogged;
        Root = new Node3D { Name = "Vessel" };
        _parent.AddChild(Root);
        _plumeContainer = new Node3D { Name = "Plumes" };
        _parent.AddChild(_plumeContainer);
    }

    /// <summary>
    /// Forgets the layout, so the next <see cref="Update"/> rebuilds every part node (a new craft was launched in the same session, plan 273: the same craft
    /// again must not keep the animation state of the last flight).
    /// </summary>
    public void Invalidate()
    {
        _layout = null;
        _layoutKey = null;
        _layoutParts = null;
    }

    /// <summary>Frees every part node and effect of the vessel and forgets the layout (plan 345: the vessel was removed; the next <see cref="Update"/> builds whatever craft is then primary).</summary>
    public void Clear()
    {
        ClearChildren();
        _layout = null;
        _layoutKey = null;
        _layoutParts = null;
    }

    /// <summary>Plan 700: frees the part templates (models outside the tree that the vessels copy); they are shared, so call it once, when the game is leaving.</summary>
    public void FreeTemplates()
    {
        foreach (var template in _templates.Values)
        {
            if (GodotObject.IsInstanceValid(template) && template.GetParent() == null)
                template.Free();
        }
        _templates.Clear();
    }

    /// <summary>Frees the root and the plume container (a vessel that is no longer drawn, plan 286).</summary>
    public void Release()
    {
        // Plan 451: a stash this vessel left (an unsettled one keeps its part nodes under this root) is shared with the other vessels; its nodes move to the stash's own holders first, or
        // freeing the root frees them at the end of the frame while a taker in the next frame still holds them (an ObjectDisposedException in Update).
        foreach (var stash in _handover.Items.Values)
        {
            if (ReferenceEquals(stash.OwnerRoot, Root))
                Settle(stash);
        }
        Root.QueueFree();
        _plumeContainer.QueueFree();
    }

    /// <summary>
    /// Plan 362: brings the built parts up to the vessel's layout now, before the frame's other vessels are updated, so a craft this vessel just stopped drawing is in the handover store when
    /// the vessel that now draws it looks for it. <see cref="Update"/> does the same when it has not been called.
    /// </summary>
    public void Prepare(RenderVesselSnapshot vessel)
    {
        if (vessel.Parts is { Count: > 0 } parts)
            EnsureLayout(parts, vessel.PartNames);
    }

    /// <summary>The part-name list the layout was last settled for, with its length: while the snapshot carries the same list (the world replaces it when the parts change) the layout is the same.</summary>
    private object? _layoutKey;
    private int _layoutKeyCount;
    private bool _layoutKeyUsable;
    private string? _layoutFirstName;
    private string? _layoutLastName;

    private void EnsureLayout(IReadOnlyList<RenderPartSnapshot> parts, IReadOnlyList<string>? partsKey = null)
    {
        // Plan 401: the layout key was a string of every part's name, joined, for every vessel on every frame (a 600-part craft made 10 KB of text sixty times a second to learn nothing changed).
        if (partsKey is not null && _layoutKeyUsable && ReferenceEquals(partsKey, _layoutKey) && parts.Count == _layoutKeyCount && _layout is not null
            && ReferenceEquals(parts[0].PartName, _layoutFirstName) && ReferenceEquals(parts[parts.Count - 1].PartName, _layoutLastName))
            return;
        // Plan 2168: a part drawn at another size than stock (a rescaled part) is another node set than the same part at stock size, so its factor is part of the layout.
        // Plan 2184: and an engine's thrust factor (its flame is sized by it).
        // Plan 2308: the same text, built in one pass with a builder and no LINQ (a press built a 600-part string through three enumerators and a closure each time).
        var layoutText = new System.Text.StringBuilder(parts.Count * 16);
        var hasCrewOrFlag = false;
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (i > 0)
                layoutText.Append('|');
            layoutText.Append(p.PartName);
            if (Math.Abs(p.ModelScale - 1.0) > 1e-9)
                layoutText.Append('*').Append(p.ModelScale.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            if (Math.Abs(p.EngineThrustFactor - 1.0) > 1e-9)
                layoutText.Append('^').Append(p.EngineThrustFactor.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            hasCrewOrFlag |= CrewFigureRules.IsCrewOrFlagPart(p.PartName);
        }
        layoutText.Append('#').Append(parts.Count);
        var layout = layoutText.ToString();
        if (hasCrewOrFlag)
            layout += "|" + (CrewRole?.Invoke() ?? "") + "|" + (CrewFemale?.Invoke() == true ? "f" : "m") + (CrewSlim?.Invoke() == true ? "s" : "");
        if (layout == _layout)
            return;
        using var layoutScope = PerfLog.Begin("vessel-layout");
        var lapLayout = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        // Plan 468: a staging that only took parts away leaves the rest as they are; only the parts that went are handed on.
        var shrunk = TryShrinkInPlace(parts);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vl.shrink", ref lapLayout);
        var adopted = false;
        if (!shrunk)
        {
            // Plan 295: a part that is still there after a layout change (staging) keeps its glow, not a cold start.
            var glowCarry = new Dictionary<string, double[]>(StringComparer.Ordinal);
            for (var i = 0; i < _glows.Count && i < _partIds.Count; i++)
            {
                if (_glows[i] is { } oldGlow && _partIds[i].Length > 0)
                    glowCarry[_partIds[i]] = oldGlow.Glow.Positions;
            }
            // Plan 373: a lit lamp or cabin light that is still there after staging stays lit, not faded up again from dark.
            _lightCarry.Clear();
            for (var i = 0; i < _lights.Count && i < _partIds.Count; i++)
            {
                if (_lights[i] is { } oldLight && _partIds[i].Length > 0)
                    _lightCarry[_partIds[i]] = (oldLight.Level, oldLight.ColourLevel);
            }
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vl.carry", ref lapLayout);
            // A craft that is leaving this vessel is kept for whoever draws it next; one that was kept for this layout is taken over whole.
            StashOutgoing();
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vl.stash", ref lapLayout);
            adopted = TryAdopt(layout);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vl.adopt", ref lapLayout);
            if (!adopted)
                Rebuild(parts, glowCarry);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vl.rebuild", ref lapLayout);
        }
        _inPlace = null;
        // Plan 468: the snapshot the nodes were settled for (what a later shrink compares against); an adopted craft's nodes were settled for another vessel's snapshot, so none.
        _layoutParts = adopted ? null : parts;
        _visibilityOf = adopted ? null : parts; // plan 1782: a rebuilt part was given its visibility from this snapshot; an adopted one is checked against the stash
        _layout = layout;
        // A layout that holds a person or a flag also depends on who it is (the role and sex callbacks), so it is checked by its string every time.
        _layoutKey = partsKey;
        _layoutKeyCount = parts.Count;
        _layoutFirstName = parts[0].PartName;
        _layoutLastName = parts[parts.Count - 1].PartName;
        _layoutKeyUsable = partsKey is not null && !parts.Any(p => CrewFigureRules.IsCrewOrFlagPart(p.PartName));
        // An adopted craft brings its measured lowest point; walking the faces of every mesh again is tens of milliseconds.
        _rebuiltPending = !adopted;
    }

    /// <summary>
    /// Plan 1782: whether a part's visibility rules differ from the snapshot the nodes were settled for. Shared by the in-place shrink and <see cref="SettleVisibility"/>.
    /// </summary>
    private static bool VisibilityChanged(RenderPartSnapshot part, RenderPartSnapshot was) =>
        part.HasStackChildBelow != was.HasStackChildBelow || part.ShroudHidden != was.ShroudHidden || part.CradleReleased != was.CradleReleased || part.CradleOnly != was.CradleOnly
        || part.JettisonedObjects != was.JettisonedObjects || part.JettisonOnly != was.JettisonOnly || part.HiddenModelObjects != was.HiddenModelObjects // plan 1763
        || !Periapsis.Data.Parts.B9PartSwitch.SameChoices(part.B9Choices, was.B9Choices);

    /// <summary>
    /// Plan 1782: applies the visibility rules of the parts whose snapshot changed while the layout stayed the same. The names that a module hides (a mod's
    /// replaced mesh, a corridor's open end) are often known a step after the part was built, and the layout key ignores them, so without this pass a hidden object
    /// was never hidden. Each part is compared with the snapshot its nodes were settled for; <see cref="PartVisibility.ApplyIfChanged"/> writes only a change.
    /// </summary>
    private void SettleVisibility(IReadOnlyList<RenderPartSnapshot> parts)
    {
        var settled = _visibilityOf;
        if (ReferenceEquals(settled, parts))
            return;
        _visibilityOf = parts;
        if (_layout is null || _layout == ProbeLayout || _layout == DestroyedLayout || _partNodes.Count != parts.Count)
            return;
        var sameLength = settled is not null && settled.Count == parts.Count;
        for (var j = 0; j < parts.Count; j++)
        {
            var part = parts[j];
            if (sameLength && !VisibilityChanged(part, settled![j]))
                continue;
            if (_catalogue is not null && _catalogue.TryGet(part.PartName, out var def) && def is not null && _partNodes[j].GetChildCount() > 0
                && _partNodes[j].GetChild(0) is Node3D clone)
                PartVisibility.ApplyIfChanged(clone, def, part.VariantName, part.HasStackChildBelow, part.B9Choices, part.ShroudHidden, part.CradleReleased, part.CradleOnly, part.JettisonedObjects, part.JettisonOnly, part.HiddenModelObjects);
        }
    }

    /// <summary>Poses the root and every part for this frame, rebuilding the parts when the layout changes.</summary>
    /// <param name="vessel">The vessel's snapshot.</param>
    /// <param name="deltaSeconds">Frame time, for the sun tracking rate and the canopy smoothing.</param>
    public void Update(RenderVesselSnapshot vessel, double deltaSeconds = 1.0 / 60.0)
    {
        SwapCrewFigure();
        if (vessel.Parts is not { Count: > 0 } parts)
        {
            // Plan 1551: a craft that had parts and has none now is destroyed; the stand-in column would stay on the ground as a coloured square after the crash report's Continue.
            if (_layout is not null && _layout != ProbeLayout && _layout != DestroyedLayout)
            {
                ClearChildren();
                _layout = DestroyedLayout;
                _layoutKey = null;
                _layoutParts = null;
                LowestPointMetres = 0.0;
            }
            // Probe fallback (no assembly): a stand-in column along the nose axis, as the Unity head draws it.
            if (_layout != ProbeLayout && _layout != DestroyedLayout)
            {
                ClearChildren();
                var column = new MeshInstance3D
                {
                    Name = "probe",
                    Mesh = new BoxMesh { Size = new Vector3(1.6, 6.0, 1.6) },
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.5f, 0.2f) },
                };
                Root.AddChild(column);
                _layout = ProbeLayout;
                LowestPointMetres = -3.0;
            }
            Root.Transform = new Transform3D(
                GodotFrames.RotationFromBodyAxes(vessel.CameraLocalForward, vessel.CameraLocalUp),
                GodotFrames.Position(vessel));
            return;
        }

        _clampRedosLeft = 2;
        _clampUpFrameKnown = false;
        _clampTestedNow = false;
        _clampRedoPendingPrev = _clampRedoPendingNow;
        _clampRedoPendingNow = false;
        var lap =Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        EnsureLayout(parts, vessel.PartNames);
        SettleVisibility(parts); // plan 1782: a kept layout's parts that changed visibility
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.ensure-layout", ref lap);
        var rebuilt = _rebuiltPending;
        _rebuiltPending = false;
        ExpireHandovers();
        if (SettlesHandoversInUpdate)
            HideUnclaimedHandovers();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.handovers", ref lap);

        var rootTransform = new Transform3D(
            GodotFrames.RotationFromBodyAxes(vessel.CameraLocalForward, vessel.CameraLocalUp),
            GodotFrames.Position(vessel));
        rootTransform = WithWaveBob(rootTransform, parts);
        // Plan 391: a write of the same transform still notifies every node under the root and updates the renderer's instance of each; the part holders below do the same.
        if (!_rootPosed || RootMoved(rootTransform, _lastRootTransform))
        {
            Root.Transform = rootTransform;
            _lastRootTransform = rootTransform;
            _rootPosed = true;
            Periapsis.Sim.Diagnostics.FrameProfiler.Add("vn.root-written", 0);
        }

        AirspeedMetresPerSecond = vessel.AirspeedMetresPerSecond;
        AirflowWorld = AirflowOverride ?? (vessel.CameraLocalAirflow is { } airflowNow ? GodotFrames.Direction(airflowNow) : null);
        // Plan 618: what every canopy of the vessel trails along this frame (it was worked out again for each chute).
        _chuteFlow = AirflowOverride;
        _chuteAirspeed = AirspeedOverride;
        if (_chuteFlow is null && AirflowWorld is { } flowNow)
        {
            _chuteFlow = flowNow;
            _chuteAirspeed = vessel.AirspeedMetresPerSecond;
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.root-transform", ref lap);
        var heatRatios = ForcedHeatRatio is null ? HeatRatios?.Invoke() : null;
        _moduleScalars = ModuleScalars?.Invoke();
        _ablatorFractions = ForcedAblatorFraction is null ? AblatorFractions?.Invoke() : null;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.heat-ratios", ref lap);
        _plumeTime += deltaSeconds;
        _plumeUsec = 0;
        var throttle = ThrottleProvider?.Invoke() ?? 0.0;
        var pressure = AmbientPressureProvider?.Invoke() ?? 0.0;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.throttle-pressure", ref lap);
        var radar = RadarAltitudeProvider?.Invoke() ?? double.PositiveInfinity;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.radar", ref lap);
        var up = RadialUpProvider?.Invoke() ?? Vector3.Zero;
        Vector3? rootOrigin = null;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.root-providers", ref lap);
        // Plan 618: a lap reads the clock, which costs 0.3 to 0.5 microseconds on some machines (virtual ones), and the 13 laps of a part made the 600-part craft's posing look three times
        // as dear as it is; they run only for PERIAPSIS_PART_LAPS=1.
        var partLap = PartLapsOn ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        for (var i = 0; i < parts.Count && i < _partNodes.Count; i++)
        {
            var part = parts[i];
            if (_figureParts.Contains(i))
            {
                // A figure is built in the root's own frame (plan 285), so its holder stays at the root.
                _partNodes[i].Transform = Transform3D.Identity;
                continue;
            }
            var bodyPosition = part.VesselBodyLocalPosition;
            var bodyRotation = part.VesselBodyLocalRotation;
            // Plan 1618: a joint near its limit is drawn bent (the sim stays rigid); nothing to look up while no joint is.
            if (StressBends is { Count: > 0 } bends && part.PartInstanceId is { } bentId && bends.TryGetValue(bentId, out var bend))
            {
                bodyPosition = bend.Rotation.Rotate(bodyPosition) + bend.Offset;
                bodyRotation = bend.Rotation * bodyRotation;
            }
            var q = bodyRotation * CraftAssembly.AssemblyToBodyBasis;
            var partTransform = GodotFrames.VesselPartTransform(bodyPosition, q);
            if (part.MirrorAxis >= 0)
                partTransform = GodotFrames.FlippedPartTransform(partTransform, part.MirrorAxis);
            if (i >= _lastPartTransforms.Count)
                _lastPartTransforms.AddRange(Enumerable.Repeat(default(Transform3D), i + 1 - _lastPartTransforms.Count));
            _partWrittenNow = false;
            if (!_lastPartTransformValid.Contains(i) || partTransform != _lastPartTransforms[i])
            {
                _partWrittenNow = true;
                _partNodes[i].Transform = partTransform;
                _lastPartTransforms[i] = partTransform;
                _lastPartTransformValid.Add(i);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("vn.part-written", 0);
            }
            PartLaps.Lap(9, ref partLap);
            PosePart(i, part, vessel, deltaSeconds, heatRatios);
            PartLaps.Lap(10, ref partLap);
            if (i < _flagPaints.Count && _flagPaints[i] is { } paint)
                paint.Apply(part.FlagUrl, part.FlagShown, part.FlagMirrored);
            PartLaps.Lap(11, ref partLap);
            if (i < _plumes.Count && _plumes[i] is { } plumes)
            {
                // An engine burns when the sim says it did on the last step (plan 046), at the vessel's throttle.
                var firing = part.EngineRunning;
                var plumeStart = Time.GetTicksUsec();
                rootOrigin ??= Root.GlobalPosition; // plan 618: the root does not move inside this loop
                // Plan 656: a solid motor cannot be throttled, so its plume is full whatever the vessel's throttle (as its sound and its thrust are).
                var plumeThrottle = Periapsis.Sim.Presentation.SoundRules.EnginePower(firing, plumes.Style == PlumeStyle.Solid, throttle);
                plumes.Apply(firing, plumeThrottle, pressure, PlumeGroundProbe ?? GroundProbe, radar, up, rootOrigin.Value, _plumeTime, part.EngineSecondaryMode);
                _plumeUsec += Time.GetTicksUsec() - plumeStart;
                PartLaps.Lap(12, ref partLap);
            }
        }

        if (_clampTestedNow)
        {
            _clampRootAtTest = _lastRootTransform;
            if (_clampUpFrame.LengthSquared() > 1e-6f)
                _clampUpLast = _clampUpFrame.Normalized();
        }
        lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        ChooseRealLights();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("vn.choose-lights", ref lap);
        // Plan 391: measured when somebody asks (walking every face of every mesh allocated some 20 MB and took tens of milliseconds for each rebuilt vessel, and only the
        // primary vessel's ground calibration reads it).
        if (rebuilt)
            _lowestStale = true;
    }

    /// <summary>
    /// The most part lights that are real lights at once (plan 373, the graphics setting "Maximum active lights"). Set by <see cref="Boot"/> from the settings and when they
    /// change. Lamps beyond it keep their glow and flare and throw no light.
    /// </summary>
    public int MaxActiveLights { get; set; } = 32;

    /// <summary>Where the camera is, for choosing which lamps are real lights. Set by <see cref="Boot"/>; null chooses by brightness alone (a lamp counts as at the vessel).</summary>
    public Func<Vector3?>? LightViewpoint { get; set; }

    /// <summary>How many lamp lights were real lights after the last <see cref="Update"/>, and how many were lit (the harness reads them).</summary>
    public (int Real, int Lit, int Changes) LightBudgetState { get; private set; }

    private readonly List<LightCandidate> _candidates = new();
    private readonly List<(PartLightNodes Part, int Light)> _candidateOwners = new();
    private bool[] _candidateReal = Array.Empty<bool>();

    private void ChooseRealLights()
    {
        _candidates.Clear();
        _candidateOwners.Clear();
        var eye = LightViewpoint?.Invoke() ?? Root.GlobalPosition;
        foreach (var lights in _lights)
        {
            if (lights is null || lights.Lights.Count == 0)
                continue;
            for (var i = 0; i < lights.Lights.Count; i++)
            {
                var energy = lights.Energy(i);
                if (energy <= 0.0)
                {
                    // An unlit lamp has no light to give up or take; it is held real so that it comes up as one if the budget has room.
                    lights.SetReal(i, true);
                    continue;
                }
                var distance = (double)eye.DistanceTo(lights.Lights[i].GlobalPosition);
                _candidates.Add(new LightCandidate(energy, lights.Range(i), distance));
                _candidateOwners.Add((lights, i));
            }
        }
        if (_candidateReal.Length != _candidates.Count)
            _candidateReal = new bool[_candidates.Count];
        for (var k = 0; k < _candidates.Count; k++)
            _candidateReal[k] = _candidateOwners[k].Part.IsReal(_candidateOwners[k].Light);
        var changes = ActiveLightSelector.Select(_candidates, MaxActiveLights, _candidateReal);
        var real = 0;
        for (var k = 0; k < _candidates.Count; k++)
        {
            _candidateOwners[k].Part.SetReal(_candidateOwners[k].Light, _candidateReal[k]);
            if (_candidateReal[k])
                real++;
        }
        LightBudgetState = (real, _candidates.Count, changes);
    }

    /// <summary>The flag decal of one part (plan 350): the model nodes the part's decal quads name, and the flag painted on them now.</summary>
    private sealed class FlagPaint
    {
        private readonly Node _clone;
        private readonly IReadOnlyList<string> _quads;
        private string? _applied;

        public FlagPaint(Node clone, IReadOnlyList<string> quads)
        {
            _clone = clone;
            _quads = quads;
        }

        /// <summary>Paints the part's flag (its own, else the agency's); does nothing when that is what it shows already.</summary>
        public void Apply(string? partFlag, bool shown, bool mirrored)
        {
            var url = FlagLibrary.UrlOrDefault(partFlag ?? FlagLibrary.Agency);
            var state = url + (shown ? "|s" : "|h") + (mirrored ? "|m" : "|n");
            if (state == _applied)
                return;
            _applied = state;
            FlagLibrary.PaintDecals(_clone, _quads, url, shown, mirrored);
        }
    }

    /// <summary>Gimbal, deploy, wheel, chute, light, heat and clamp state of one part for this frame, in the Unity head's order.</summary>
    /// <summary>
    /// Plan 401: true when the root moved enough to be written: more than half a millimetre, or a turn of more than about 6e-4 degrees (1e-5 of a unit in any basis element: 0.6 mm at the end
    /// of a 60 m stack). A craft standing on a turning planet changed every frame by a millionth of a radian and notified all of its nodes for it. The tolerance is against the last
    /// transform written, so it never adds up.
    /// </summary>
    private static bool RootMoved(Transform3D now, Transform3D last)
    {
        if ((now.Origin - last.Origin).LengthSquared() > 2.5e-7f)
            return true;
        return Math.Abs(now.Basis.X.X - last.Basis.X.X) > 1e-5f || Math.Abs(now.Basis.X.Y - last.Basis.X.Y) > 1e-5f || Math.Abs(now.Basis.X.Z - last.Basis.X.Z) > 1e-5f
            || Math.Abs(now.Basis.Y.X - last.Basis.Y.X) > 1e-5f || Math.Abs(now.Basis.Y.Y - last.Basis.Y.Y) > 1e-5f || Math.Abs(now.Basis.Y.Z - last.Basis.Y.Z) > 1e-5f
            || Math.Abs(now.Basis.Z.X - last.Basis.Z.X) > 1e-5f || Math.Abs(now.Basis.Z.Y - last.Basis.Z.Y) > 1e-5f || Math.Abs(now.Basis.Z.Z - last.Basis.Z.Z) > 1e-5f;
    }

    private Vector3? _chuteFlow;
    private double _chuteAirspeed;

    private readonly HashSet<Node3D> _hiddenHolders = new();

    // Plan 1487: what lets an unfolded launch clamp skip its per-frame test (see PosePart).
    private bool _partWrittenNow;
    private bool _clampTestedNow;
    private Transform3D _clampRootAtTest;

    /// <summary>True when the root is more than a few millimetres or a tenth of a milliradian from <paramref name="then"/> (a clamp's head and up follow the root, whose basis is a rotation).</summary>
    private static bool RootDrifted(Transform3D now, Transform3D then)
    {
        if ((now.Origin - then.Origin).LengthSquared() > 1e-5f)
            return true;
        return Math.Abs(now.Basis.X.X - then.Basis.X.X) > 1e-4f || Math.Abs(now.Basis.X.Y - then.Basis.X.Y) > 1e-4f || Math.Abs(now.Basis.X.Z - then.Basis.X.Z) > 1e-4f
            || Math.Abs(now.Basis.Y.X - then.Basis.Y.X) > 1e-4f || Math.Abs(now.Basis.Y.Y - then.Basis.Y.Y) > 1e-4f || Math.Abs(now.Basis.Y.Z - then.Basis.Y.Z) > 1e-4f
            || Math.Abs(now.Basis.Z.X - then.Basis.Z.X) > 1e-4f || Math.Abs(now.Basis.Z.Y - then.Basis.Z.Y) > 1e-4f || Math.Abs(now.Basis.Z.Z - then.Basis.Z.Z) > 1e-4f;
    }
    private bool _clampUpFrameKnown;
    private Vector3 _clampUpFrame;
    private Vector3 _clampUpLast;
    private bool _clampRedoPendingNow;
    private bool _clampRedoPendingPrev;

    private void PosePart(int index, RenderPartSnapshot part, RenderVesselSnapshot vessel, double deltaSeconds, IReadOnlyDictionary<string, double>? heatRatios)
    {
        var ppLap = PartLapsOn ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        // Plan 430: a broken solar panel is not drawn until an engineer repairs it. Plan 440: a broken leg or wheel keeps its mount and shows the broken
        // look (the damaged transform, or a bent strut without its wheel), so it is visibly there to repair.
        var drawsBroken = index < _partPoses.Count && _partPoses[index] is { Wheel: not null };
        // Plan 1424: the broken look is applied after the deploy pose below (the deploy clip writes the strut's transform and undid the bend on the first frame after a load).
        var hide = part.Broken && !drawsBroken;
        // Plan 1487: only this line writes a part holder's visibility, so the holders it hid are kept by reference and the other 600 are not asked (a call into the engine each, every frame).
        if (index < _partNodes.Count && (hide || _hiddenHolders.Count > 0))
        {
            var holder = _partNodes[index];
            if (hide)
            {
                if (_hiddenHolders.Add(holder) || holder.Visible)
                    holder.Visible = false;
            }
            else if (_hiddenHolders.Remove(holder) || !holder.Visible)
                holder.Visible = true;
        }
        if (index < _partPoses.Count && _partPoses[index] is { } flipPoses)
            flipPoses.SetFlip(part.MirrorAxis, index < _partNodes.Count ? _partNodes[index] : null);
        if (index < _partPoses.Count && _partPoses[index] is { } poses)
        {
            // The deflection is vessel-wide, so only engines that are burning swivel (plan 046); the rest get zero, which is the rest pose.
            var burning = part.EngineRunning;
            poses.ApplyGimbal(burning ? vessel.GimbalPitchRadians : 0.0, burning ? vessel.GimbalYawRadians : 0.0, part.ControlAxes);
        }

        PartLaps.Lap(0, ref ppLap);
        // Plan 265: the deploy pose first; the wheel offsets compose onto it (docs/21 section 3.5).
        var deployWrote = false;
        if (index < _deploys.Count && _deploys[index] is { } deploy)
        {
            Vector3? sunWorld = vessel.CameraLocalSunDirection is { } sun ? GodotFrames.Direction(sun) : null;
            deploy.SimFacingWorld = null;
            if (UseSimFacing && deploy.TracksSun && part.PartInstanceId is { } id && SolarFacingBody?.Invoke(id) is { } facing)
                deploy.SimFacingWorld = (Root.GlobalBasis * GodotFrames.Direction(facing)).Normalized();
            var fractionBefore = deploy.LastFraction;
            deploy.Apply(part.DeployFraction, sunWorld, deltaSeconds);
            deployWrote = Math.Abs(deploy.LastFraction - fractionBefore) >= 1e-9;
        }
        if (drawsBroken)
            _partPoses[index]!.ApplyBroken(part.Broken, deployWrote);
        PartLaps.Lap(1, ref ppLap);
        if (index < _partPoses.Count && _partPoses[index] is { } wheelPoses)
        {
            wheelPoses.ApplyWheel(part.WheelSteeringAngleRadians, part.WheelSpinAngleRadians, part.WheelCompressionMetres);
            wheelPoses.ApplySurface(part.ControlSurfaceDeflectionRadians, part.ControlSurfaceForwardPart);
            // Plan 432: a servo's own moving node (its children are other parts, posed by the sim's list).
            wheelPoses.ApplyServo(part.ServoJoint);
        }

        PartLaps.Lap(2, ref ppLap);
        if (index < _lights.Count && _lights[index] is { } lights)
            lights.Apply(part.PartInstanceId is { } lightId && LightOn?.Invoke(lightId) == true, deltaSeconds);

        PartLaps.Lap(3, ref ppLap);
        if (index < _heat.Count && _heat[index] is { } heat)
        {
            var ratio = ForcedHeatRatio
                ?? (heatRatios is not null && part.PartInstanceId is { } heatId && heatRatios.TryGetValue(heatId, out var r) ? r : 0.0);
            if (TransferMarks is { Count: > 0 } marks)
                heat.SetMark(part.PartInstanceId is { } markId && marks.TryGetValue(markId, out var mark) ? mark : PartHeatNodes.TransferMark.None);
            else if (heat.Mark != PartHeatNodes.TransferMark.None)
                heat.SetMark(PartHeatNodes.TransferMark.None);
            // Plan 1618: the stress overlay tints each part by its joint's load.
            if (StressRatios is { } stress)
                heat.SetStress(part.PartInstanceId is { } stressId && stress.TryGetValue(stressId, out var s) ? s : 0.0);
            else if (heat.StressShown)
                heat.SetStress(null);
            heat.Apply(ratio);
            // Plan 448: the shield's char follows the ablator left (full when no figure is known).
            if (heat.Char is { } charNodes)
                charNodes.Apply(ForcedAblatorFraction
                    ?? (_ablatorFractions is not null && part.PartInstanceId is { } charId && _ablatorFractions.TryGetValue(charId, out var fraction) ? fraction : 1.0));
        }

        PartLaps.Lap(4, ref ppLap);
        // Plan 295: the emissive glow follows the engine's throttle and the part's temperature.
        if (index < _glows.Count && _glows[index] is { } glow)
        {
            var glowRatio = ForcedHeatRatio
                ?? (heatRatios is not null && part.PartInstanceId is { } glowId && heatRatios.TryGetValue(glowId, out var gr) ? gr : 0.0);
            var running = part.EngineRunning;
            // A solid motor burns at full thrust whatever the throttle says; the others follow it.
            var thrust = !running ? 0.0 : index < _plumes.Count && _plumes[index]?.Style == PlumeStyle.Solid ? 1.0 : ThrottleProvider?.Invoke() ?? 0.0;
            glow.Apply(deltaSeconds, new GlowInputs(running, thrust, glowRatio, SecondaryMode: part.EngineSecondaryMode, ModuleState: part.ModuleState,
                Scalars: _moduleScalars is not null && part.PartInstanceId is { } scalarId && _moduleScalars.TryGetValue(scalarId, out var scalars) ? scalars : null));
        }

        // Plan 732, plan 2112: last of the part's poses, after the glow's clips too: a turbofan's nozzle is moved by its throttle clips (the glow's motion channels write its transform)
        // and then follows the gimballed point it is tied to, as the original runs its constraint after the animations. Before this the clip's write undid the follow on most frames.
        if (index < _partPoses.Count && _partPoses[index] is { } constrained && constrained.Constraints.Count > 0)
            constrained.ApplyConstraints();

        PartLaps.Lap(5, ref ppLap);
        if (index < _fairings.Count && _fairings[index] is { } fairingShell)
            fairingShell.Apply(part.FairingDeployed, deltaSeconds, part.Fairing?.EjectionForce ?? FairingShell.DefaultEjectionForce);

        PartLaps.Lap(6, ref ppLap);
        if (index < _chutes.Count && _chutes[index] is { } chute)
        {
            chute.Apply(part.Parachute, _chuteFlow, _chuteAirspeed, deltaSeconds);
        }

        PartLaps.Lap(7, ref ppLap);
        if (index < _clamps.Count && _clamps[index] is { } clamp && GroundProbe is { } probe && UpProvider is { } up)
        {
            // Plan 1487: an unfolded clamp whose holder was not written this frame, under a root that was not written and with the same site up, is where it was: its test (the node's world
            // position, a call into the engine that also settles the pending transform of the whole chain) was 1.3 ms a frame of the 600-part craft on the pad.
            if (!_clampUpFrameKnown)
            {
                _clampUpFrame = up();
                _clampUpFrameKnown = true;
            }
            var upNow = _clampUpFrame;
            // The root of a craft standing on the pad is rewritten every other frame (the physics settling is a fraction of a millimetre), which would run the test every second frame; it is
            // run when the root is a few millimetres from where it was at the last test (the unfold's own tolerance is a centimetre and 0.7 mrad).
            if ((clamp.HasUnfolded || clamp.WaitingForGround) && !_partWrittenNow && !_clampRedoPendingPrev && upNow.LengthSquared() > 1e-6f && upNow.Normalized().Dot(_clampUpLast) > 1.0 - 2.5e-9 && !RootDrifted(_lastRootTransform, _clampRootAtTest))
            {
                PartLaps.Lap(8, ref ppLap);
                return;
            }
            _clampTestedNow = true;
            if (PartLapsOn)
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("vn.clamp-tested", 0);
            // Plan 401: a redo of an unfolded clamp costs a ground probe of some 3 ms; at most two a frame, the rest next frame (a tower of eight did all of them in one 25 ms frame).
            if (!clamp.HasUnfolded || _clampRedosLeft > 0 || !clamp.NeedsUnfold(upNow))
            {
                var redo = clamp.HasUnfolded;
                if (clamp.Unfold(upNow, probe) && redo)
                    --_clampRedosLeft;
            }
            // A clamp that still needs its redo (no budget left, or no ground under the probe) is tested again next frame whatever else stands still.
            if (clamp.HasUnfolded && clamp.NeedsUnfold(upNow))
                _clampRedoPendingNow = true;
        }
        PartLaps.Lap(8, ref ppLap);
    }

    /// <summary>
    /// Plan 618: the laps of the per-part loop, kept per slot and given to the profiler once a frame by <see cref="FlushProfile"/> (a lap by name is six dictionary updates, more than a part's work
    /// between two laps, and 600 parts at 13 laps was 1.5 to 2 ms of the profile's own cost).
    /// </summary>
    private static readonly bool PartLapsOn = System.Environment.GetEnvironmentVariable("PERIAPSIS_PART_LAPS") == "1";

    private static readonly Periapsis.Sim.Diagnostics.LapSet PartLaps = new(
        "pp.gimbal", "pp.deploy", "pp.wheel", "pp.lights", "pp.heat", "pp.glow", "pp.fairing", "pp.chute", "pp.clamp",
        "vn.part-transform", "vn.pose-part", "vn.flag-paint", "vn.plumes");

    /// <summary>Gives the per-part laps of every vessel posed since the last call to the profiler (once a frame, after the last vessel).</summary>
    public static void FlushProfile() => PartLaps.Flush();

    private void ClearChildren()
    {
        // Plan 401: a layout change leaves the stashed part nodes in place for the rebuild to take; any other clear first settles this vessel's own stashes (the nodes of a part nobody took are
        // freed with the stash, not with this root).
        var keep = _inPlace;
        _hiddenHolders.RemoveWhere(node => !GodotObject.IsInstanceValid(node));
        if (keep is null)
        {
            foreach (var stash in _handover.Items.Values)
            {
                if (ReferenceEquals(stash.OwnerRoot, Root))
                    Settle(stash);
            }
        }
        _standInWaiting = false;
        _lastPartTransforms.Clear();
        _lastPartTransformValid.Clear();
        _rootPosed = false;
        foreach (var child in Root.GetChildren().ToList())
        {
            if (keep is not null && keep.Contains(child))
                continue;
            Root.RemoveChild(child);
            child.Free();
        }
        _partNodes.Clear();
        _partIds.Clear();
        _partPoses.Clear();
        _clamps.Clear();
        _definitions.Clear();
        _deploys.Clear();
        _chutes.Clear();
        _linked.Clear();
        _lights.Clear();
        _heat.Clear();
        _glows.Clear();
        _fairings.Clear();
        _plumes.Clear();
        _flagPaints.Clear();
        _figureParts.Clear();
        foreach (var child in _plumeContainer.GetChildren().ToList())
        {
            if (keep is not null && keep.Contains(child))
                continue;
            _plumeContainer.RemoveChild(child);
            child.Free();
        }
    }

    private void Rebuild(IReadOnlyList<RenderPartSnapshot> parts, Dictionary<string, double[]> glowCarry)
    {
        var rebuildStarted = Time.GetTicksUsec();
        using var rebuildScope = PerfLog.Begin("vessel-rebuild");
        ClearChildren();

        foreach (var part in parts)
        {
            var lapR = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
            if (TryTakePart(part))
            {
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.take", ref lapR);
                continue;
            }
            var holder = new Node3D { Name = part.PartName };
            Root.AddChild(holder);
            var figure = CrewFigureRules.IsCrewOrFlagPart(part.PartName);
            // Plan 697: a held asteroid has no model file; its rock is drawn from the seed and the class radius.
            var rock = !figure && part.RockSeed >= 0 && HeldRockBuilder is not null;
            var clone = figure
                ? (string.Equals(part.PartName, DemoFreePlaySession.FlagPartName, StringComparison.Ordinal) ? CrewFigureNodes.BuildFlag(part.FlagUrl ?? FlagLibrary.Agency) : BuildCrew())
                : rock ? HeldRockBuilder!(part.RockSeed, part.RockRadiusMetres) : InstancePart(part.PartName);
            // Plan 2168: a part a DLL module resized (TweakScale) is drawn at that size, as the editor draws it; once here, when the node is built (before the rest poses are captured), never per frame.
            if (!figure && !rock && Math.Abs(part.ModelScale - 1.0) > 1e-9)
                clone.Scale *= (float)part.ModelScale;
            holder.AddChild(clone);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.instance-part", ref lapR);
            if (figure)
                _figureParts.Add(_partNodes.Count);
            _partNodes.Add(holder);
            _partIds.Add(part.PartInstanceId ?? string.Empty);
            if (!figure && !rock && _catalogue is not null && _catalogue.TryGet(part.PartName, out var def) && def is not null)
            {
                _definitions.Add(def);
                _modelExtracts.TryGetValue(part.PartName, out var model);
                var mask = CaptureMaskOf(def);
                var poses = mask.Poses ? PartPoseNodes.Capture(holder, def, model) : null;
                _partPoses.Add(poses);
                _clamps.Add(mask.Clamp ? LaunchClampNodes.Capture(holder, def) : null);
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.poses-clamps", ref lapR);

                // Plan 265: the rest of a part's state. The shroud and variant objects and the linked mesh are fixed for the layout;
                // the deploy pose, chute, light and heat are posed each frame.
                PartVisibility.Apply(clone, def, part.VariantName, part.HasStackChildBelow, part.B9Choices, part.ShroudHidden, part.CradleReleased, part.CradleOnly, part.JettisonedObjects, part.JettisonOnly, part.HiddenModelObjects);
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.visibility", ref lapR);
                SkinVariant(clone, def, part.VariantName, part.B9Choices); // plan 380: the variant's texture; plan 679: the B9 subtypes'
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.skin", ref lapR);
                var linked = mask.Linked ? LinkedMeshNodes.Capture(clone, def) : null;
                linked?.Apply(part.LinkedMesh);
                _linked.Add(linked);
                var deploy = mask.Deploy ? DeployNodes.Capture(clone, def, model, DefaultDeployFraction(def)) : null;
                _deploys.Add(deploy);
                if (poses is not null && deploy is not null)
                {
                    poses.DeployPosedRest = deploy.PosedRest;
                    poses.DeployStroke = deploy.StrokeOf;
                }
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.linked-deploy", ref lapR);
                _chutes.Add(mask.Chute ? ChuteNodes.Capture(clone, def, model) : null);
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.chute", ref lapR);
                var lightNodes = mask.Light ? PartLightNodes.Capture(holder, clone, def, model, part.ModelScale) : null;
                if (lightNodes is not null && part.PartInstanceId is { } lightCarryId && _lightCarry.TryGetValue(lightCarryId, out var carriedLight))
                    lightNodes.Restore(carriedLight.Level, carriedLight.ColourLevel);
                _lights.Add(lightNodes);
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.lights", ref lapR);
                var heatNodes = PartHeatNodes.Capture(holder);
                heatNodes.Char = PartCharNodes.Capture(clone, def);
                _heat.Add(heatNodes);
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.heat", ref lapR);
                var glowNodes = mask.Glow ? PartGlowNodes.Capture(clone, def, model) : null;
                if (glowNodes is not null && part.PartInstanceId is { } glowCarryId && glowCarry.TryGetValue(glowCarryId, out var carried))
                    glowNodes.Glow.Restore(carried);
                _glows.Add(glowNodes);
                // Plan 1447: the part's look-at constraints (a node under the model that aims transforms after the head's update; nothing for a part without any).
                if (Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.LookConstraintsOf(def).Count > 0)
                    PartLookNodes.Capture(clone, def);
                // Plan 1464: the part's rotors (a node under the model that turns them from the part's module scalars).
                if (Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.PropSpinsOf(def).Count > 0 && part.PartInstanceId is { } spinId)
                    PartSpinNodes.Capture(clone, def, () => _moduleScalars is not null && _moduleScalars.TryGetValue(spinId, out var spinScalars) ? spinScalars : null);
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.glow", ref lapR);
                // Plan 378: the fairing's shell from the craft's cross-sections (the model's own catalogue picture is hidden); the panels fly off when it deploys.
                if (!ReferenceEquals(mask, CaptureMask.All))
                {
                    if (mask.IconPath is { } iconPath && clone.GetNodeOrNull<Node3D>(iconPath) is { } icon)
                        icon.Visible = false;
                }
                else
                    FairingShellNodes.HideIcon(clone);
                _fairings.Add(FairingShellNodes.Build(holder, def, part.Fairing, part.FairingDeployed, _gameDataDirectory, part.VariantName));
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.fairing", ref lapR);
                _plumes.Add(mask.Plume ? PlumeNodes.Capture(holder, clone, def, _plumeContainer, _gameDataDirectory, part.EngineThrustFactor) : null); // plan 2184: the flame of a rescaled engine is its rescaled thrust
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rb.plumes", ref lapR);
                // Plan 350: a part with a flag decal draws the craft's flag (painted in the pose loop, and again when the flag changes).
                _flagPaints.Add(mask.Flag && FlagLibrary.DecalsOf(def) is { } decal ? new FlagPaint(clone, decal.QuadNames) : null);
            }
            else
            {
                _flagPaints.Add(null);
                _plumes.Add(null);
                _definitions.Add(null);
                _partPoses.Add(null);
                _clamps.Add(null);
                _deploys.Add(null);
                _chutes.Add(null);
                _linked.Add(null);
                _lights.Add(null);
                _heat.Add(null);
                _glows.Add(null);
                _fairings.Add(null);
            }
        }
        var rebuildMs = (Time.GetTicksUsec() - rebuildStarted) / 1000.0;
        if (rebuildMs > 50.0)
            _log($"[Periapsis.Godot] hitch: vessel nodes rebuilt for {parts.Count} parts in {rebuildMs:0.0} ms");
    }

    /// <summary>
    /// The fraction a deployable part shows when the sim carries no deploy state for it: the session's launch default (wheeled gear
    /// extended, legs, panels, antennas and radiators retracted), the same call the Unity renderer makes.
    /// </summary>
    private static double DefaultDeployFraction(PartDefinition definition) =>
        WheelPartData.TryParseWheel(definition, out var wheel) && CraftDeployStates.IsDeployableWheel(wheel)
            ? CraftDeployStates.LaunchDefault(wheel).FractionTowardExtended
            : 0.0;

    /// <summary>
    /// Plan 322 harness: every engine part of the catalogue built under <paramref name="parent"/> with its plume nodes (the plumes' own container is a throwaway one
    /// under the part's holder). The caller frees <paramref name="parent"/> when done.
    /// </summary>
    /// <summary>Plan 357 harness: one engine part built under <paramref name="parent"/> with its plume nodes, or null when the catalogue has no such engine.</summary>
    /// <summary>Plan 380: swaps the texture of a part model for the selected variant's (the saved name, else the default); the objects it shows are <see cref="PartVisibility"/>'s.</summary>
    private void SkinVariant(Node3D clone, PartDefinition def, string? variantName, IReadOnlyDictionary<string, string>? b9Choices = null)
    {
        if (_gameDataDirectory is null || (def.Variants is null && def.B9Modules.Count == 0))
            return;
        _skin ??= new PartVariantSkin(_models.Textures, _gameDataDirectory);
        _skin.Apply(clone, def, variantName);
        if (def.B9Modules.Count > 0)
            _skin.ApplyB9(clone, def, b9Choices); // plan 679: the saved B9 subtypes' textures and colours
    }

    /// <summary>Plan 385 harness: <see cref="BuildEnginePart"/> that also returns the part's gimbal poses (null when it has none).</summary>
    public PlumeNodes? BuildEnginePartPosed(string partName, Node3D parent, out PartPoseNodes? poses, string? variant = null)
    {
        poses = null;
        if (_catalogue is null || !_catalogue.TryGet(partName, out var def) || !ExhaustRules.HasEngineModule(def))
            return null;
        var holder = new Node3D { Name = def.Name };
        parent.AddChild(holder);
        var clone = InstancePart(def.Name);
        holder.AddChild(clone);
        PartVisibility.Apply(clone, def, variant, false);
        SkinVariant(clone, def, variant);
        var container = new Node3D { Name = "plumes" };
        parent.AddChild(container);
        poses = PartPoseNodes.Capture(holder, def, ModelExtractFor(def.Name));
        return PlumeNodes.Capture(holder, clone, def, container);
    }

    public PlumeNodes? BuildEnginePart(string partName, Node3D parent)
    {
        if (_catalogue is null || !_catalogue.TryGet(partName, out var def) || !ExhaustRules.HasEngineModule(def))
            return null;
        var holder = new Node3D { Name = def.Name };
        parent.AddChild(holder);
        var clone = InstancePart(def.Name);
        holder.AddChild(clone);
        PartVisibility.Apply(clone, def, null, false);
        SkinVariant(clone, def, null);
        var container = new Node3D { Name = "plumes" };
        parent.AddChild(container);
        return PlumeNodes.Capture(holder, clone, def, container);
    }

    /// <summary>Plan 377 harness: every engine part that has variants, built once per variant, with its plume nodes (the nozzles that show are the variant's own).</summary>
    public List<(string Part, string Variant, PlumeNodes? Plumes)> BuildEngineVariantCensus(Node3D parent)
    {
        var result = new List<(string, string, PlumeNodes?)>();
        if (_catalogue is null)
            return result;
        foreach (var def in _catalogue.Parts)
        {
            if (!ExhaustRules.HasEngineModule(def) || PartVariantsData.ReadPart(def) is not { } variants)
                continue;
            foreach (var variant in variants.Variants)
            {
                var holder = new Node3D { Name = def.Name };
                parent.AddChild(holder);
                var clone = InstancePart(def.Name);
                holder.AddChild(clone);
                PartVisibility.Apply(clone, def, variant.Name, false);
                var container = new Node3D { Name = "plumes" };
                parent.AddChild(container);
                result.Add((def.Name, variant.Name, PlumeNodes.Capture(holder, clone, def, container)));
            }
        }
        return result;
    }

    /// <summary>Plan 385 harness: every engine part with a gimbal, built with its plumes and its gimbal poses (the nozzle nodes the flight turns).</summary>
    public List<(string Part, PlumeNodes? Plumes, PartPoseNodes? Poses)> BuildEngineGimbalCensus(Node3D parent)
    {
        var result = new List<(string, PlumeNodes?, PartPoseNodes?)>();
        if (_catalogue is null)
            return result;
        foreach (var def in _catalogue.Parts)
        {
            if (!ExhaustRules.HasEngineModule(def) || !EnginePartData.TryParseGimbal(def, out var gimbals) || gimbals.Count == 0)
                continue;
            var holder = new Node3D { Name = def.Name };
            parent.AddChild(holder);
            var clone = InstancePart(def.Name);
            holder.AddChild(clone);
            PartVisibility.Apply(clone, def, null, false);
            SkinVariant(clone, def, null);
            var container = new Node3D { Name = "plumes" };
            parent.AddChild(container);
            var poses = PartPoseNodes.Capture(holder, def, ModelExtractFor(def.Name));
            result.Add((def.Name, PlumeNodes.Capture(holder, clone, def, container), poses));
        }
        return result;
    }

    /// <summary>
    /// Plan 694 harness: every engine part with every mode that can change its plume: one entry per variant (the part's own default when it has none) and, for a
    /// <c>MultiModeEngine</c>, a second entry for its secondary mode. The part name, the variant (null for the default) and whether the secondary mode is drawn.
    /// </summary>
    public List<(string Part, string? Variant, bool Secondary)> EngineFitModes()
    {
        var result = new List<(string, string?, bool)>();
        if (_catalogue is null)
            return result;
        foreach (var def in _catalogue.Parts)
        {
            if (!ExhaustRules.HasEngineModule(def))
                continue;
            var multi = def.SourceNode is { } node && node.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name").Any(v => v.Trim() == "MultiModeEngine"));
            var variants = PartVariantsData.ReadPart(def)?.Variants.Select(v => (string?)v.Name).ToList() ?? new List<string?> { null };
            foreach (var variant in variants)
            {
                result.Add((def.Name, variant, false));
                if (multi)
                    result.Add((def.Name, variant, true));
            }
        }
        return result;
    }

    /// <summary>Plan 694 harness: the names of the part's shroud objects (empty for an unknown part).</summary>
    public HashSet<string> ShroudNamesOf(string partName) =>
        _catalogue is not null && _catalogue.TryGet(partName, out var def) ? PartVisibility.ShroudNames(def) : new HashSet<string>();

    public List<(string Part, PlumeNodes? Plumes)> BuildEngineCensus(Node3D parent)
    {
        var result = new List<(string, PlumeNodes?)>();
        if (_catalogue is null)
            return result;
        foreach (var def in _catalogue.Parts)
        {
            if (!ExhaustRules.HasEngineModule(def))
                continue;
            var holder = new Node3D { Name = def.Name };
            parent.AddChild(holder);
            var clone = InstancePart(def.Name);
            holder.AddChild(clone);
            PartVisibility.Apply(clone, def, null, false);
            SkinVariant(clone, def, null);
            var container = new Node3D { Name = "plumes" };
            parent.AddChild(container);
            result.Add((def.Name, PlumeNodes.Capture(holder, clone, def, container)));
        }
        return result;
    }

    /// <summary>
    /// Plan 348: the figure of a person outside: the install's walking figure of their sex (<see cref="CrewFigureLibrary"/>), grounded so its feet are the sim's
    /// <see cref="CrewFigureRules.FeetBelowCentreMetres"/> below the vessel's centre and driven by their motion. The project-authored stand-in (<see cref="CrewFigureNodes.BuildPerson"/>) is drawn
    /// only when the install's figure cannot be read, which is logged.
    /// </summary>
    private Node3D BuildCrew()
    {
        using var crewScope = PerfLog.Begin("eva-figure");
        var dataDirectory = CrewFigureLibrary.DataDirectoryOf(_gameDataDirectory);
        // PERIAPSIS_CREW_STANDIN=1 draws the project-authored stand-in (diagnostic, for before and after pictures).
        var standInOnly = dataDirectory is null || System.Environment.GetEnvironmentVariable("PERIAPSIS_CREW_STANDIN") == "1";
        var actor = standInOnly ? null : CrewFigureLibrary.Create(dataDirectory!, CrewFemale?.Invoke() == true, _log, CrewSlim?.Invoke() == true);
        if (actor is null)
        {
            // Plan 367: the install's figure is not built yet (the warm-up is still at it): the stand-in is drawn now and SwapCrewFigure puts the figure in when it is there.
            _standInWaiting = !standInOnly;
            return CrewFigureNodes.BuildPerson(CrewRole?.Invoke());
        }
        return ConfigureCrewFigure(actor);
    }

    private CrewFigureActor ConfigureCrewFigure(CrewFigureActor actor)
    {
        actor.Motion = () => CrewMotion?.Invoke() ?? Periapsis.Sim.Presentation.CrewMotion.Standing;
        // The model's own up and facing are the person's (+Y, +Z); the origin goes where the feet reach the sim's ground, the radius of the person's sphere below its centre.
        actor.Transform = GodotFrames.ModelNodeTransform(new Vector3(0, (float)(-CrewFigureRules.FeetBelowCentreMetres) + actor.FeetBelowOrigin, 0), Quaternion.Identity, Vector3.One);
        return actor;
    }

    // Plan 367: a person's stand-in is on screen until the install's figure is built.
    private bool _standInWaiting;

    /// <summary>
    /// Plan 367: when the person of this vessel is drawn as the stand-in because their figure was not built when they went outside, takes the figure in as soon as the warm-up has built it
    /// (the swap is two node moves; nothing is built on this frame). Called every frame; one flag test when nothing waits.
    /// </summary>
    private void SwapCrewFigure()
    {
        if (!_standInWaiting)
            return;
        var dataDirectory = CrewFigureLibrary.DataDirectoryOf(_gameDataDirectory);
        if (dataDirectory is null)
        {
            _standInWaiting = false;
            return;
        }
        if (CrewFigureLibrary.Create(dataDirectory, CrewFemale?.Invoke() == true, _log, CrewSlim?.Invoke() == true) is not { } actor)
            return;
        _standInWaiting = false;
        foreach (var index in _figureParts)
        {
            if (index >= _partNodes.Count || _partNodes[index].GetChildCount() == 0 || _partNodes[index].GetChild(0) is CrewFigureActor)
                continue;
            if (string.Equals(_partNodes[index].Name, DemoFreePlaySession.FlagPartName, StringComparison.Ordinal))
                continue;
            var holder = _partNodes[index];
            var old = holder.GetChild(0);
            holder.RemoveChild(old);
            old.QueueFree();
            holder.AddChild(ConfigureCrewFigure(actor));
            if (_figureParts.Count == _partNodes.Count)
                LowestPointMetres = -CrewFigureRules.FeetBelowCentreMetres;
            return;
        }
        actor.QueueFree();
    }

    /// <summary>Plan 2119 (slice 5): a copy of the part's model for something that is not a part of a vessel (a mod's placement preview); the caller owns it.</summary>
    public Node3D CreatePreviewModel(string partName) => InstancePart(partName);

    /// <summary>A fresh copy of the part's model (shares meshes and materials with the template).</summary>
    private Node3D InstancePart(string partName)
    {
        if (!_templates.TryGetValue(partName, out var template))
        {
            using (LoadTimeline.Time("part templates (all)"))
                template = FlattenTemplate(partName, BuildTemplate(partName));
            _templates[partName] = template;
        }
        using var dupScope = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("tpl.duplicate");
        var copy = (Node3D)template.Duplicate();
        SkinNodes.CopyFor(template, copy); // plan 672 (as 664 in the editor): its own skinned meshes, not the template's
        return copy;
    }

    private Node3D BuildTemplate(string partName)
    {
        if (_catalogue is not null && _catalogue.TryGet(partName, out var def) && def is not null)
        {
            var path = _gameDataDirectory is null ? null : PartModelPathResolver.Resolve(def, _gameDataDirectory)?.Path;
            if (path is not null && File.Exists(path))
            {
                try
                {
                    var tplLap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
                    ModelExtract model;
                    using (LoadTimeline.Time("part models extract"))
                        model = MuMeshExtractor.ExtractFile(path).WithoutRootRotation(); // plan 1588
                    Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tpl.extract", ref tplLap);
                    _modelExtracts[partName] = model;
                    var root = model.RootObject is { } tree ? WheelColliderPose.Neutralise(tree, def) : null;
                    // A part variant can show an object the file marks inactive, so those are built too (hidden) for such a part.
                    var built = _models.Build(model, Path.GetDirectoryName(path)!, def.ModelScale, root, buildInactive: PartVariantsData.ReadPart(def) is not null || def.B9Modules.Count > 0, textureMap: PartTextureMap.Read(def, _gameDataDirectory!), blockScale: ModelBlockScale(def), blockPosition: ModelBlockPosition(def), blockRotation: ModelBlockRotation(def));
                    // Plan 990: the part's later MODEL blocks (an engine plate's shrouds) are part of the same template.
                    _models.AddExtraBlocks(built, def, _gameDataDirectory!, PartVariantsData.ReadPart(def) is not null || def.B9Modules.Count > 0, PartTextureMap.Read(def, _gameDataDirectory!), error => LogOnce(partName, $"part '{partName}': {error}"));
                    Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tpl.models-build", ref tplLap);
                    PartVisibility.HideDepthMasks(built, def); // plan 1472
                    PartLightNodes.PrepareTemplate(built, def, model);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tpl.lights-prep", ref tplLap);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("tpl.count", 0);
                    if (System.Environment.GetEnvironmentVariable("PERIAPSIS_DUMP_TREE") == "1")
                        DumpTemplate(partName, built);
                    return built;
                }
                catch (Exception ex)
                {
                    LogOnce(partName, $"part '{partName}': model '{path}' failed to parse ({ex.GetType().Name}: {ex.Message}); placeholder");
                }
            }
            else
            {
                LogOnce(partName, $"part '{partName}': no model file resolved; placeholder");
            }
        }
        else
        {
            LogOnce(partName, $"part '{partName}': not in the part catalogue; placeholder");
        }

        var placeholder = new Node3D { Name = "placeholder" };
        placeholder.AddChild(new MeshInstance3D
        {
            Name = "box",
            Mesh = new BoxMesh { Size = new Vector3(1, 1, 1) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.5f, 0.5f, 0.5f) },
        });
        return placeholder;
    }

    /// <summary>Plan 401: the number of part models drawn flattened (the harness reads it).</summary>
    public static int FlattenedTemplates { get; private set; }

    /// <summary>
    /// Plan 401: the template of a part whose nodes nothing captures (no gimbal, deploy, chute, light, glow, plume, clamp, flag or linked mesh), with no hidden object, no shroud, no variant that
    /// shows or hides an object, and nothing but plain transforms and meshes in its tree, collapsed so that every mesh hangs directly under the model root with the transform of its old chain.
    /// A nose cone was a holder, a model root and two empty transforms above its one mesh, built and notified for every part of the craft. Anything else keeps its tree: the part window, the
    /// variants and the state objects look nodes up by name. The model's own catalogue picture (<c>icon</c>, hidden for every part) goes too. <c>PERIAPSIS_FLATTEN_PARTS=0</c> keeps all trees.
    /// </summary>
    private Node3D FlattenTemplate(string partName, Node3D template)
    {
        if (_catalogue is null || !_catalogue.TryGet(partName, out var def) || def is null)
            return template;
        if (!CaptureMasks.TryGetValue(def, out _))
        {
            _modelExtracts.TryGetValue(partName, out var probeModel);
            CaptureMasks.Add(def, ProbeCaptures(def, probeModel, template));
        }
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_FLATTEN_PARTS") == "0")
            return template;
        if (PartVisibility.ShroudNames(def).Count > 0 || Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.LookConstraintsOf(def).Count > 0
            || Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.PropSpinsOf(def).Count > 0)
            return template;
        // Plan 2121: a part whose B9 switcher shows or hides model objects by name (Near Future's truss: three profiles in one model), or whose mount layout does, is
        // looked up by those names when each part is posed (PartVisibility); a collapsed template has no names, so every profile was drawn at once.
        if (def.ShowsObjectsByName)
            return template;
        if (def.Variants is { } variants)
        {
            foreach (var variant in variants.Variants)
            {
                if (variant.GameObjects.Count > 0)
                    return template;
            }
            if (variants.Base is { } baseVariant && baseVariant.GameObjects.Count > 0)
                return template;
        }
        if (!CaptureMasks.TryGetValue(def, out var probed) || probed.Any)
        {
            return template;
        }

        var icon = GodotClipTree.Find(template, FairingShellNodes.IconNodeName);
        var meshes = new List<(MeshInstance3D Mesh, Transform3D Local)>();
        var ok = true;
        var plain = 0;
        void Walk(Node3D node, Transform3D accumulated)
        {
            foreach (var child in node.GetChildren())
            {
                if (!ok || ReferenceEquals(child, icon))
                    continue;
                if (child is not Node3D c || !c.Visible)
                {
                    ok = false;
                    return;
                }
                var local = accumulated * c.Transform;
                if (child.GetType() == typeof(MeshInstance3D))
                {
                    var mesh = (MeshInstance3D)child;
                    if (child.GetChildCount() > 0 || mesh.HasMeta(PartLightNodes.EffectMeta) || mesh.HasMeta(PartLightNodes.LensMeta) || mesh.Skin is not null || (!mesh.Skeleton.IsEmpty && mesh.Skeleton != new NodePath("..")))
                    {
                        ok = false;
                        return;
                    }
                    meshes.Add((mesh, local));
                }
                else if (child.GetType() == typeof(Node3D))
                {
                    ++plain;
                    Walk(c, local);
                }
                else
                {
                    ok = false;
                    return;
                }
            }
        }
        Walk(template, Transform3D.Identity);
        if (!ok || meshes.Count == 0 || (plain == 0 && icon is null))
        {
            return template;
        }
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_DUMP_TREE") == "1")
            _log($"[Periapsis.Godot] flatten {partName}: collapsed {meshes.Count} meshes, {plain} transforms");
        foreach (var (mesh, local) in meshes)
        {
            mesh.GetParent()?.RemoveChild(mesh);
            mesh.Transform = local;
            template.AddChild(mesh);
        }
        foreach (var child in template.GetChildren().ToList())
        {
            if (child is MeshInstance3D)
                continue;
            template.RemoveChild(child);
            child.Free();
        }
        ++FlattenedTemplates;
        return template;
    }

    /// <summary>
    /// Plan 401: which of the captures that look nodes of a part up find any in the part's model. Decided once per part definition on a throwaway copy of the template, so the 600 parts of a craft
    /// that are 44 kinds do not each run (and re-read the part's config for) the eight captures that find nothing in them. Used for a definition without variants only: a variant
    /// shows and hides objects, so what a part captures depends on the variant it is built in.
    /// </summary>
    private sealed record CaptureMask(bool Poses, bool Clamp, bool Linked, bool Deploy, bool Chute, bool Light, bool Glow, bool Plume, bool Flag, string? IconPath)
    {
        public static readonly CaptureMask All = new(true, true, true, true, true, true, true, true, true, null);
        public bool Any => Poses || Clamp || Linked || Deploy || Chute || Light || Glow || Plume || Flag;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, CaptureMask> CaptureMasks = new();

    private static CaptureMask CaptureMaskOf(PartDefinition def) =>
        def.Variants is null && CaptureMasks.TryGetValue(def, out var mask) ? mask : CaptureMask.All;

    private CaptureMask ProbeCaptures(PartDefinition def, ModelExtract? model, Node3D template)
    {
        var holder = new Node3D();
        try
        {
            var clone = (Node3D)template.Duplicate();
            holder.AddChild(clone);
            var container = new Node3D();
            holder.AddChild(container);
            var iconNode = GodotClipTree.Find(clone, FairingShellNodes.IconNodeName);
            return new CaptureMask(
                Poses: PartPoseNodes.Capture(holder, def, model) is not null,
                Clamp: LaunchClampNodes.Capture(holder, def) is not null,
                Linked: LinkedMeshNodes.Capture(clone, def) is not null,
                Deploy: DeployNodes.Capture(clone, def, model, DefaultDeployFraction(def)) is not null,
                Chute: ChuteNodes.Capture(clone, def, model) is not null,
                Light: PartLightNodes.Capture(holder, clone, def, model) is not null,
                Glow: PartGlowNodes.Capture(clone, def, model) is not null,
                Plume: PlumeNodes.Capture(holder, clone, def, container) is not null,
                Flag: FlagLibrary.DecalsOf(def) is not null,
                IconPath: iconNode is null ? null : clone.GetPathTo(iconNode).ToString());
        }
        finally
        {
            holder.Free();
        }
    }

    private void DumpTemplate(string partName, Node3D built)
    {
        int nodes = 0, meshes = 0, plain = 0, other = 0, surfaces = 0, hidden = 0;
        var sb = new System.Text.StringBuilder();
        void Walk(Node n, int depth)
        {
            nodes++;
            if (n is MeshInstance3D mi)
            {
                meshes++;
                surfaces += mi.Mesh?.GetSurfaceCount() ?? 0;
            }
            else if (n.GetType() == typeof(Node3D))
                plain++;
            else
                other++;
            if (n is Node3D n3 && !n3.Visible)
                hidden++;
            if (depth <= 3)
                sb.Append(new string(' ', depth * 2)).Append(n.Name).Append(n is MeshInstance3D ? " [mesh]" : "").Append('\n');
            foreach (var c in n.GetChildren())
                Walk(c, depth + 1);
        }
        Walk(built, 0);
        _log($"[Periapsis.Godot] tree {partName}: nodes {nodes} meshes {meshes} surfaces {surfaces} plain {plain} other {other} hidden {hidden}\n{sb}");
    }

    private void LogOnce(string key, string message)
    {
        if (_placeholderLogged.Add(key))
            _log("[Periapsis.Godot] " + message);
    }

    /// <summary>
    /// Lowest vertex of the posed geometry along the root's up axis (= body +Z = Godot +Y in the root frame), in metres.
    /// Vertices are taken in the root's local frame, so the value is the height of the contact below the centre of mass.
    /// </summary>
    private double MeasureLowestPoint()
    {
        // Plan 362: a person's feet are where the figure was placed (the sim's person radius below the centre); walking every face of the skinned figure (some 100,000) cost 50 ms.
        if (_figureParts.Count > 0 && _figureParts.Count == _partNodes.Count && CloneAt(0) is CrewFigureActor)
            return -CrewFigureRules.FeetBelowCentreMetres;
        var inverse = Root.GlobalTransform.AffineInverse();
        var lowest = double.PositiveInfinity;
        foreach (var mi in AllMeshInstances(Root))
        {
            var toRoot = inverse * mi.GlobalTransform;
            foreach (var v in mi.Mesh.GetFaces())
            {
                var y = (toRoot * v).Y;
                if (y < lowest)
                    lowest = y;
            }
        }
        return double.IsPositiveInfinity(lowest) ? double.NaN : lowest;
    }

    private static IEnumerable<MeshInstance3D> AllMeshInstances(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D mi && mi.Mesh is not null && mi.IsVisibleInTree())
                yield return mi;
            foreach (var deeper in AllMeshInstances(child))
                yield return deeper;
        }
    }
}
