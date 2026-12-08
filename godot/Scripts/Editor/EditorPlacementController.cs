// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.GodotHead;

/// <summary>
/// The part in hand (plan 274), the Godot counterpart of the Unity <c>PlacementController</c>. This class owns only the interaction and the drawing: the cursor ray,
/// the mesh hits, the ghost nodes and the keys. Every rule is the shared one in <c>sim/Craft</c> and works in the assembly frame
/// (<see cref="EditorPlacement"/>, <see cref="EditorSurfaceAttach"/>, <see cref="EditorSymmetryCopies"/>): which node mates, legality and its reason, the ghost's pose,
/// the surface hit's refinement, the symmetry copies, the commit with its branch and copies.
/// <para>Keys: left click places, a still right click or Escape cancels (a part picked off the craft goes back where it was), a drop on the catalogue deletes it, W/S, A/D, Q/E
/// turn it a quarter (Shift: half) about the world's X, Z and Y (about the surface normal and in the surface frame once it lies on a hull), and a left click on a placed part
/// picks it, with everything attached beneath it, off the craft (Shift: a copy, the original stays; Alt, plan 1717: any part of the craft takes the whole craft, as the root does). With the Move or Rotate tool (plan 276) a click on a connected part selects it for the
/// offset gizmo (<see cref="EditorGizmo"/>, which takes the press when it lands on a handle) and a click on a parked one still picks it off; a still right click on a part with nothing in hand asks for the part window
/// (<see cref="PartWindowRequested"/>).</para>
/// </summary>
public sealed partial class EditorPlacementController : Node
{
    /// <summary>A still right button press and release shorter than this many pixels of movement is a click (cancels the part in hand), longer is the camera's drag.</summary>
    public const float RightClickSlopPixels = 5f;

    /// <summary>The longest gap between two clicks on one part that is a double click (the camera centres on the part), in seconds.</summary>
    public const double DoubleClickSeconds = 0.3;

    private readonly EditorScene _scene;
    private readonly EditorPartModels _models;
    private readonly Func<EditorAssemblyDraft> _draft;
    private readonly Func<KeyBindings> _bindings;
    private readonly MeshRayCast _rays = new();

    private PartDefinition? _hand;
    private IReadOnlyList<EditorAssemblyDraftEntry>? _subtree;
    private EditorAssemblyDraftEntry[]? _restoreOnCancel;
    private bool _wasRoot;
    private Quat _turnWorld = Quat.Identity;
    private Quat _baseRotation = Quat.Identity;
    private double _surfaceRoll;
    private Quat _surfaceTilt = Quat.Identity;

    private Vector2 _cursor;
    private bool _rightArmed;
    private bool _rightDragged;
    private Vector2 _rightPress;
    private ulong _lastClickMs;
    private string? _lastClickEntry;

    /// <summary>Plan 393: the grip on the whole craft while its root is in hand (null otherwise).</summary>
    private sealed class CraftGrip
    {
        /// <summary>The root's position relative to the point of the craft the player took hold of (assembly frame).</summary>
        public Vec3 Offset;
        /// <summary>The point the cursor ray is cast against the camera-facing plane through: where the craft was taken, then where it is held when the camera turns.</summary>
        public Vec3 HeldPoint;
        public Vec3 Forward;
        public Vec3 LastRoot;
        /// <summary>The Godot-world box the craft may be in: the hall, widened to the box the craft had when it was taken (a craft that was already out of the hall does not jump back in).</summary>
        public Vector3? Low;
        public Vector3? High;
    }

    private CraftGrip? _grip;
    private readonly List<int> _hiddenCraft = new();
    private EditorDraftState? _pickupState;

    private EditorCandidate? _candidate;
    private EditorSurfaceHit _surfaceHit;
    private Pose _ghostPose = Pose.Identity;
    private IReadOnlyList<EditorSymmetryCopy> _copies = Array.Empty<EditorSymmetryCopy>();
    private string _hoverText = "";

    public EditorPlacementController(EditorScene scene, EditorPartModels models, Func<EditorAssemblyDraft> draft, Func<KeyBindings> bindings)
    {
        _scene = scene;
        _rays.StateEpoch = () => _scene.RayEpoch;
        _models = models;
        _draft = draft;
        _bindings = bindings;
        _fairing = new EditorFairingBuild(scene, models, draft);
        _fairing.Changed += () => DraftChanged?.Invoke();
    }

    private readonly EditorFairingBuild _fairing;

    /// <summary>Plan 485: a part just picked from the catalogue (not picked off the craft); a fairing base placed so starts its build mode.</summary>
    private bool _fresh;

    /// <summary>Plan 485: the fairing build mode's state (the harness reads it).</summary>
    public EditorFairingBuild FairingMode => _fairing;

    /// <summary>True while a fairing is being built (plan 485): clicks add sections, a right click or Escape finishes, and nothing is picked, placed or opened.</summary>
    public bool FairingBuilding => _fairing.Active;

    /// <summary>
    /// Plan 485: puts the editor into fairing build mode for the base at a draft entry (placing one does it by itself; the part window's "Build fairing" button calls it).
    /// A part in hand is put away first. False for an entry that is not a fairing base.
    /// </summary>
    public bool BeginFairingBuild(string entryId)
    {
        Gizmo?.ClearSelection();
        if (Placing)
            Cancel();
        if (!_fairing.Begin(entryId))
            return false;
        _scene.SetMarker(null);
        _scene.SetNodeMarkers(Array.Empty<NodeMarker>());
        DraftChanged?.Invoke();
        return true;
    }

    /// <summary>Plan 485: ends the fairing build mode, keeping the shell as built so far.</summary>
    public void EndFairingBuild()
    {
        if (!_fairing.Active)
            return;
        _fairing.End();
        DraftChanged?.Invoke();
    }

    /// <summary>Raised after the draft changed (a part placed, picked off, restored or deleted).</summary>
    public event Action? DraftChanged;

    /// <summary>Plan 1517: raised after the first (root) part was placed, drawn and the draft reported changed (the editor frames the camera on it).</summary>
    public event Action? RootPlaced;

    /// <summary>Plan 393: raised with the entry id of the part a click chose while the Re-root tool is active (the editor re-roots the craft on it).</summary>
    public event Action<string>? ReRootClicked;

    /// <summary>True while the whole craft is in hand by its root (plan 393).</summary>
    public bool HoldingWholeCraft => _grip is not null;

    /// <summary>The root position the whole craft was last held at (assembly frame), or null.</summary>
    public Vec3? HeldRootPosition => _grip?.LastRoot;

    /// <summary>The point of the craft under the cursor while it is held (assembly frame): the point the player took hold of, carried with the craft. Null when the craft is not in hand.</summary>
    public Vec3? GripPoint => _grip is null ? null : _grip.LastRoot - _grip.Offset;

    /// <summary>Raised by a still right click on a placed part with nothing in hand: the part's index in the draft and the cursor (the editor opens its window).</summary>
    public event Action<int, Vector2>? PartWindowRequested;

    /// <summary>The offset gizmo, which the Move and Rotate tools use (null: the tools do nothing).</summary>
    public EditorGizmo? Gizmo { get; set; }

    /// <summary>True while a part is in hand.</summary>
    public bool Placing => _hand is not null;

    /// <summary>How many parts the hand carries (a branch picked off the craft carries several); 0 with nothing in hand.</summary>
    public int HandPartCount => _hand is null ? 0 : _subtree?.Count ?? 1;

    /// <summary>The part in hand, or null.</summary>
    public PartDefinition? Hand => _hand;

    /// <summary>The candidate the ghost is snapped to, or null (free, or nothing in hand).</summary>
    public EditorCandidate? Candidate => _candidate;

    /// <summary>The attach point and normal of the surface mount the hover decided (plan 353; meaningful while <see cref="Candidate"/> is a surface one).</summary>
    public EditorSurfaceHit SurfaceHit => _surfaceHit;

    /// <summary>The ghost's pose in the assembly frame.</summary>
    public Pose GhostPose => _ghostPose;

    /// <summary>The symmetry copies of the part in hand now (the shared rule's, in the assembly frame).</summary>
    public IReadOnlyList<EditorSymmetryCopy> Copies => _copies;

    /// <summary>One line on what the hover decided (the status line shows it).</summary>
    public string HoverText => _hoverText;

    /// <summary>The cursor (viewport pixels) the controller last saw; the harness's pushed motion events set it too.</summary>
    public Vector2 Cursor
    {
        get => _cursor;
        set => _cursor = value;
    }

    /// <summary>Set by the editor while a window or a text field has the keyboard.</summary>
    public bool KeysEnabled { get; set; } = true;

    // ---- picking from the catalogue -------------------------------------------------------------------------------------------

    /// <summary>
    /// A catalogue row was picked. The first part goes straight on as the root (nothing yet to attach to); any later part is in hand until it is placed or
    /// cancelled. A part already in hand is discarded first.
    /// </summary>
    public void Pick(PartDefinition part)
    {
        var draft = _draft();
        draft.HangarTool = EditorHangarTool.Place;
        Gizmo?.ClearSelection();
        EndFairingBuild(); // plan 485: picking another part finishes the fairing being built
        if (Placing)
            Discard();
        if (draft.RootEntryId is null && !part.AllowRoot) // plan 1475: attachRules allowRoot = 0 (a landing gear) cannot be the first part
        {
            Refused?.Invoke(EditorAssemblyDraft.WhyNotFirstPart);
            return;
        }
        if (draft.RootEntryId is null && !EditorCompoundLink.IsCompound(part)) // plan 336: a fuel line or strut needs a part to start on
        {
            draft.PlaceRoot(part.Name);
            Changed();
            RootPlaced?.Invoke();
            // Plan 485: a fairing base placed as the root goes straight into its build mode, as one placed on the craft does.
            if (FairingBuild.IsFairingBase(part) && draft.RootEntryId is { } rootId)
                BeginFairingBuild(rootId);
            return;
        }
        _fresh = true;
        BeginHand(part, null, null, Quat.Identity, wasRoot: false);
    }

    /// <summary>Plan 751: the subassembly in hand (its branch is the held <see cref="_subtree"/>), or null; its stages, flips, modules and group methods are carried on at the commit (<see cref="EditorSubassembly.ApplyCarried"/>).</summary>
    private SubassemblyBranch? _subassembly;

    /// <summary>Plan 751: true while a subassembly is in hand.</summary>
    public bool HoldingSubassembly => _subassembly is not null;

    /// <summary>
    /// Plan 751: a subassembly tile was picked: its root part is in hand with the rest of its branch drawn as one ghost, and it attaches by the root part's nodes (stack or surface) like any part, with the
    /// symmetry settings as they are. With nothing built yet it becomes the craft at once, as a first part does. A part in hand is discarded first. False when the root part is not in the catalogue.
    /// </summary>
    public bool PickSubassembly(SubassemblyBranch branch)
    {
        var draft = _draft();
        draft.HangarTool = EditorHangarTool.Place;
        Gizmo?.ClearSelection();
        EndFairingBuild();
        if (Placing)
            Discard();
        if (branch.Entries.Count == 0 || _models.Definition(branch.RootPartName) is not { } part)
            return false;
        var root = branch.Entries[0];
        if (draft.RootEntryId is null && !part.AllowRoot) // plan 1475
        {
            Refused?.Invoke(EditorAssemblyDraft.WhyNotFirstPart);
            return false;
        }
        if (draft.RootEntryId is null)
        {
            var result = EditorPlacement.Commit(draft, _models.Definition, new EditorInHand(part, branch.Entries), null, new Pose(Vec3.Zero, root.AssemblyPose.Rotation), null, _scene.Frames.Up, PoseOf);
            EditorSubassembly.ApplyCarried(draft, branch, result.EntryMaps);
            foreach (var warning in result.Warnings)
                GD.PushWarning("[Periapsis.Godot] editor subassembly: " + warning);
            Changed();
            return true;
        }
        _subassembly = branch;
        BeginHand(part, branch.Entries, null, EditorPlacement.PickupBaseRotation(root), wasRoot: false);
        return true;
    }

    private void BeginHand(PartDefinition part, IReadOnlyList<EditorAssemblyDraftEntry>? subtree, EditorAssemblyDraftEntry[]? restore, Quat baseRotation, bool wasRoot, CraftGrip? grip = null)
    {
        _grip = grip;
        _hand = part;
        _subtree = subtree;
        _restoreOnCancel = restore;
        _wasRoot = wasRoot;
        _turnWorld = Quat.Identity;
        _baseRotation = baseRotation;
        _surfaceRoll = 0;
        _surfaceTilt = Quat.Identity;
        _candidate = null;
        _copies = Array.Empty<EditorSymmetryCopy>();
        Hover();
    }

    // ---- cancel, discard ---------------------------------------------------------------------------------------------------------

    /// <summary>Escape or a still right click: a part picked off the craft goes back where it was, anything else in hand is dropped.</summary>
    public void Cancel()
    {
        if (_fairing.Active)
        {
            EndFairingBuild(); // plan 485: Escape or a right click finishes the fairing build and keeps the shell
            return;
        }
        if (!Placing)
            return;
        var restore = _restoreOnCancel;
        var asRoot = _wasRoot;
        var before = _pickupState;
        Clear();
        if (before is not null)
        {
            _draft().RestoreState(before);
            Changed();
        }
        else if (restore is { Length: > 0 })
        {
            _draft().RestoreEntries(restore, asRoot);
            Changed();
        }
    }

    /// <summary>Drops the part in hand without restoring a pick-up (a drop on the catalogue deletes it).</summary>
    public void Discard()
    {
        if (!Placing)
            return;
        var wholeCraft = _grip is not null && _draft().RootEntryId is { } rootId ? rootId : null;
        Clear();
        if (wholeCraft is not null)
        {
            // Plan 393: a drop on the catalogue deletes what is in hand, and that is the whole craft (Ctrl+Z brings it back).
            // The root's own tree only: loose (not connected) parts and branches lying in the hall stay where they are.
            var tree = _draft().GetSubtree(wholeCraft);
            _draft().DetachTakingIds(tree.Select(x => x.EntryId).ToList());
            _draft().RemoveDanglingLinks();
            Changed();
            return;
        }
        if (_draft().RemoveDanglingLinks().Count > 0)
            Changed();
    }

    private void Clear()
    {
        ClearCompound();
        foreach (var index in _hiddenCraft)
            _scene.Hide(index, false);
        _hiddenCraft.Clear();
        _hand = null;
        _fresh = false;
        _subassembly = null;
        _grip = null;
        _pickupState = null;
        _subtree = null;
        _restoreOnCancel = null;
        _wasRoot = false;
        _candidate = null;
        _copies = Array.Empty<EditorSymmetryCopy>();
        _turnWorld = Quat.Identity;
        _baseRotation = Quat.Identity;
        _surfaceRoll = 0;
        _surfaceTilt = Quat.Identity;
        _hoverText = "";
        _scene.ClearGhost();
        _scene.SetMarker(null);
        _scene.SetNodeMarkers(Array.Empty<NodeMarker>());
    }

    private void Changed()
    {
        _draft().RemoveDanglingLinks(); // plan 336: a line whose far part is gone goes with it
        _scene.Rebuild(_draft());
        DraftChanged?.Invoke();
    }

    /// <summary>
    /// Plan 1766: a draft edit made by a script (a harness check, a loader) rather than by a placement: the same refresh a placement makes
    /// (dangling links, the building, the status and the mods' craft). Without it the building and the status show the draft as it was.
    /// </summary>
    public void DraftEdited() => Changed();

    // ---- the hover ---------------------------------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        using var _ = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.placement-hover");
        if (Placing)
            Hover();
        else if (_fairing.Active)
            _fairing.Update(_cursor, Input.IsKeyPressed(Key.Alt));
    }

    /// <summary>
    /// Plan 375: while the editor is in its Action Groups mode a left click is not a pick or a drop but <see cref="ActionGroupPartClicked"/>, a right click opens no part window,
    /// and nothing is placed.
    /// </summary>
    public bool ActionGroupsMode { get; set; }

    /// <summary>Plan 375: raised with the draft index of the part under the cursor (-1 for empty space) when the left button goes down in Action Groups mode.</summary>
    public event Action<int>? ActionGroupPartClicked;

    /// <summary>Plan 375: the draft index of the placed part under the cursor (parked parts too), or -1.</summary>
    public int PartIndexUnderCursor() => SurfaceHitUnderCursor(includeParked: true) is { } hit ? hit.Index : -1;

    /// <summary>The cursor ray in the assembly frame: origin and unit direction.</summary>
    public (Vec3 Origin, Vec3 Direction) CursorRay()
    {
        var camera = _scene.Camera;
        var frames = _scene.Frames;
        return (frames.ToAssembly(camera.ProjectRayOrigin(_cursor)), frames.DirectionToAssembly(camera.ProjectRayNormal(_cursor)).Normalized);
    }

    /// <summary>The rotation the part has while free (and as the stack snap starts from), in the assembly frame.</summary>
    public Quat FreeRotation
    {
        get
        {
            var root = _scene.Frames.Root;
            return (root.Inverse * _turnWorld * root * _baseRotation).Normalized;
        }
    }

    /// <summary>
    /// One hover step: the ghost follows the cursor on the editor plane, snaps to the nearest legal stack node (the shared rule), or lies on the hull under the cursor
    /// (a surface mount), and the symmetry copies are worked out from where it is. Runs every frame while a part is in hand; the harness calls it after moving the cursor.
    /// </summary>
    public void Hover()
    {
        if (_hand is not { } stockHand)
            return;
        // Plan 1806: a picked-up part mates by its scaled nodes (the module size it keeps, as a rescaled part's nodes move); a catalogue part by its stock nodes.
        var hand = EditorPlacement.BoundForHand(stockHand, _subtree); // plan 2110: a catalogue part by the nodes its modules give it
        if (_compoundStart is not null)
        {
            HoverCompound();
            return;
        }
        var draft = _draft();
        var frames = _scene.Frames;
        var rotation = FreeRotation;
        var free = _grip is { } grip ? HoldPosition(grip) : FreeHoverPosition(draft);
        _candidate = null;
        _hoverText = _grip is not null ? "Moving the whole craft: click to put it down" : "Free: not attached";
        _ghostPose = new Pose(free, rotation);

        if (!_wasRoot)
        {
            var found = EditorPlacement.FindStackCandidate(draft, _models.Definition, PoseOf, hand, free, rotation, ProjectToScreen,
                (entryId, node) => draft.TryGetEntry(entryId, out var owner) && NodeVisible(draft, owner, node)); // plan 754: nodes behind parts are not offered
            // Plan 528: a radial-first part (its stack node is its surface node) lies on the hull under the cursor unless a free node is really close.
            if (found is { } far && far.DistanceMetres > EditorPlacement.SurfaceBeatsFarStackMetres && EditorPlacement.IsRadialFirst(hand))
            {
                EvaluateSurface(draft, hand);
                if (_candidate is not null)
                    found = null;
            }
            // Plan 754: a surface hit at the cursor beats a node that is farther from the camera than that hit (the node is behind the part under the cursor).
            if (found is { } behind && SurfaceNearerThanNode(draft, hand, behind))
            {
                EvaluateSurface(draft, hand);
                if (_candidate is not null)
                    found = null;
            }
            if (found is { } stack)
            {
                _candidate = new EditorCandidate(stack.ParentEntryId, stack.ParentNode, stack.ChildNode, Surface: false);
                _hoverText = $"Attach {stack.ChildNode.Key} to {PartNameOf(draft, stack.ParentEntryId)} {stack.ParentNode.Key}";
            }
            else
            {
                EvaluateSurface(draft, hand);
            }
        }

        if (_candidate is { } c)
        {
            if (!draft.TryGetEntry(c.ParentEntryId, out var parent))
            {
                _candidate = null;
            }
            else if (c.Surface)
            {
                var lean = EditorPlacement.GearLean(hand, _surfaceHit.Normal, frames.Up, draft.Facility == Periapsis.Data.Scene.EditorFacility.SPH);
                var centre = GhostMeshCentre();
                var flushAxes = FlushAxes(draft, parent);
                // Plan 633b: a gear whose wheel hangs off to one side of its strut (the LY-01's) starts on the roll, of the two that keep its wheel along the fuselage (the half turn about the normal),
                // that puts the wheel lower: wheels below the attach point, not level with it.
                var baseRoll = 0.0;
                if (centre is { } meshCentre && EditorPlacement.HasGearAxle(hand) && System.Math.Abs(lean.W) < 0.99999)
                {
                    double HeightOf(double roll)
                    {
                        var pose = EditorSurfaceAttach.GhostPose(parent.AssemblyPose, _surfaceHit, c.ChildNode, centre, roll, Quat.Identity, flushAxes, lean);
                        return Vec3.Dot(pose.TransformPoint(meshCentre), frames.Up);
                    }
                    baseRoll = HeightOf(180.0) < HeightOf(0.0) - 1e-3 ? 180.0 : 0.0;
                }
                _ghostPose = EditorSurfaceAttach.GhostPose(parent.AssemblyPose, _surfaceHit, c.ChildNode, centre, _surfaceRoll + baseRoll, _surfaceTilt, flushAxes, lean);
            }
            else
            {
                _ghostPose = EditorPlacement.StackGhostPose(parent.AssemblyPose, c.ParentNode, c.ChildNode, rotation);
            }
        }

        _copies = _candidate is { } cand
            ? EditorSymmetryCopies.Collect(draft, cand.ParentEntryId, cand.Surface, _ghostPose, frames.Up, PoseOf, EditorPlacement.KeepsForwardWhenMirrored(hand), EditorPlacement.SurfaceNodeDirection(hand), EditorPlacement.MirrorNegatedAxis(hand), EditorCompoundLink.IsCompound(hand))
            : Array.Empty<EditorSymmetryCopy>();
        // Plan 1001: a stack mount on a part with several matching nodes (an engine plate) puts the copies on its other free nodes.
        if (_copies.Count == 0 && _candidate is { Surface: false } stackCand)
            _copies = EditorSymmetryCopies.CollectStackNodes(draft, _models.Definition, hand, stackCand, _ghostPose, PoseOf);
        ShowGhost();
        if (_grip is { } held)
        {
            ClampWholeCraft(held);
            held.LastRoot = _ghostPose.Position;
        }
    }

    /// <summary>
    /// Plan 393: where the root goes while the whole craft is in hand. The cursor ray meets the plane that faces the camera through the point of the craft the player took hold of, so the craft
    /// follows the pointer anywhere in the hall (up, down and across; turn the camera to bring it nearer or further); the grip offset keeps the root where it was relative to that point, so
    /// nothing jumps when the craft is lifted. When the camera turns, the plane is carried to the point as it is now.
    /// </summary>
    private Vec3 HoldPosition(CraftGrip grip)
    {
        var camera = _scene.Camera;
        var forward = _scene.Frames.DirectionToAssembly(-camera.GlobalTransform.Basis.Z).Normalized;
        if ((forward - grip.Forward).Magnitude > 1e-4)
        {
            grip.HeldPoint = grip.LastRoot - grip.Offset;
            grip.Forward = forward;
        }
        var (origin, direction) = CursorRay();
        var denominator = Vec3.Dot(forward, direction);
        var point = grip.HeldPoint;
        if (System.Math.Abs(denominator) > 1e-9)
        {
            var t = Vec3.Dot(forward, grip.HeldPoint - origin) / denominator;
            if (t > 0)
                point = origin + direction * t;
        }
        return point + grip.Offset;
    }

    /// <summary>
    /// Plan 393: keeps the craft in hand inside the hall and above the floor. The box of the ghost (every part of it) is moved back inside <see cref="EditorScene.HallBounds"/>, whose floor is
    /// <see cref="EditorScene.GroundHeight"/>; a box that is wider than the hall is held to its low side. A craft that was already out of the hall when it was taken keeps the room it had. Without the
    /// room (the plain floor follows the lowest part) nothing is clamped.
    /// </summary>
    private void ClampWholeCraft(CraftGrip grip)
    {
        if (_scene.HallBounds() is not { } hall || _scene.GhostBounds() is not { } box)
            return;
        if (grip.Low is null || grip.High is null)
        {
            var low = hall.Position;
            low.Y = System.Math.Max(low.Y, (float)_scene.GroundHeight);
            var high = hall.End;
            grip.Low = new Vector3(System.Math.Min(low.X, box.Position.X), System.Math.Min(low.Y, box.Position.Y), System.Math.Min(low.Z, box.Position.Z));
            grip.High = new Vector3(System.Math.Max(high.X, box.End.X), System.Math.Max(high.Y, box.End.Y), System.Math.Max(high.Z, box.End.Z));
        }
        var lo = grip.Low.Value;
        var hi = grip.High.Value;
        var shift = Vector3.Zero;
        var start = box.Position;
        var end = box.End;
        shift.X = start.X < lo.X ? lo.X - start.X : end.X > hi.X ? hi.X - end.X : 0f;
        shift.Y = start.Y < lo.Y ? lo.Y - start.Y : end.Y > hi.Y ? hi.Y - end.Y : 0f;
        shift.Z = start.Z < lo.Z ? lo.Z - start.Z : end.Z > hi.Z ? hi.Z - end.Z : 0f;
        if (shift.LengthSquared() < 1e-10f)
            return;
        _ghostPose = new Pose(_ghostPose.Position + _scene.Frames.DirectionToAssembly(shift), _ghostPose.Rotation);
        ShowGhost();
    }

    /// <summary>An assembly-frame point in viewport pixels, or null when it is behind the camera (plan 353: the stack snap is judged on screen).</summary>
    private (double X, double Y)? ProjectToScreen(Vec3 point)
    {
        var camera = _scene.Camera;
        var world = _scene.Frames.ToGodot(point);
        if (camera.IsPositionBehind(world))
            return null;
        var screen = camera.UnprojectPosition(world);
        return (screen.X, screen.Y);
    }

    /// <summary>The farthest (metres) a node may lie behind the first drawn surface on the view ray to it and still count as in view (a tank's dome stands 0.03 m over the flat end its node is on).</summary>
    private const double NodeViewToleranceMetres = 0.05;

    private readonly Dictionary<(string Entry, string Node), bool> _nodeSeen = new();
    private int _nodeSeenEpoch = int.MinValue;
    private Transform3D _nodeSeenCamera;

    /// <summary>
    /// Plan 754 (the original's behaviour): whether the view ray from the camera to a free node of <paramref name="owner"/> is clear of the other placed parts' drawn surfaces. A node behind a part is not
    /// shown and not snapped to. The owner's own meshes are not blockers (its end-face nodes are on the far side of its own body from some views), and a part not connected to the root is not one either.
    /// Kept while neither the camera nor the placed parts change.
    /// </summary>
    private bool NodeVisible(EditorAssemblyDraft draft, EditorAssemblyDraftEntry owner, AttachmentNode node)
    {
        var camera = _scene.Camera;
        var cameraTransform = camera.GlobalTransform;
        if (_scene.RayEpoch != _nodeSeenEpoch || !cameraTransform.IsEqualApprox(_nodeSeenCamera))
        {
            _nodeSeen.Clear();
            _nodeSeenEpoch = _scene.RayEpoch;
            _nodeSeenCamera = cameraTransform;
        }
        var key = (owner.EntryId, node.Key);
        if (_nodeSeen.TryGetValue(key, out var cached))
            return cached;
        var ownerIndex = -1;
        for (var i = 0; i < draft.Entries.Count; i++)
        {
            if (string.Equals(draft.Entries[i].EntryId, owner.EntryId, StringComparison.Ordinal))
            {
                ownerIndex = i;
                break;
            }
        }
        var target = _scene.Frames.ToGodot(owner.AssemblyPose.TransformPoint(EditorPlacement.Position(node)));
        var origin = cameraTransform.Origin;
        var toNode = target - origin;
        var distance = toNode.Length();
        var seen = true;
        if (distance > 1e-4f)
        {
            // Plan 921: the parts that touch the owner (its parent and what hangs on it) are in contact with it, so they do not hide its nodes: a separator's far node stays offered with the tank above it in the way,
            // and so do the free nodes of a plate with parts on its other nodes. Parts one step further away still hide a node.
            var touching = new HashSet<int>();
            for (var i = 0; i < draft.Entries.Count; i++)
            {
                var e = draft.Entries[i];
                // Only a neighbour joined by a stack node: a part lying on the owner's side (a surface mount) still stands in the way.
                if (string.Equals(e.ParentEntryId, owner.EntryId, StringComparison.Ordinal) && IsStackJoin(e))
                    touching.Add(i);
                else if (string.Equals(owner.ParentEntryId, e.EntryId, StringComparison.Ordinal) && IsStackJoin(owner))
                    touching.Add(i);
            }
            var meshes = _scene.PlacedMeshes(i => i != ownerIndex && !touching.Contains(i) && IsConnectedIndex(i));
            seen = !(_rays.TryCast(meshes, origin, toNode / distance, out var hit, out _) && (hit - origin).Length() < distance - NodeViewToleranceMetres);
        }
        _nodeSeen[key] = seen;
        return seen;
    }

    private static bool IsStackJoin(EditorAssemblyDraftEntry child) =>
        child.ParentNodeKey is { } parentKey && child.ChildNodeKey is { } childKey && !AttachmentNode.IsSurfaceKey(parentKey) && !AttachmentNode.IsSurfaceKey(childKey);

    /// <summary>Plan 754: whether the cursor is over another placed part whose surface is nearer the camera than <paramref name="stack"/>'s node, so the part would rather lie on that surface than reach behind it.</summary>
    private bool SurfaceNearerThanNode(EditorAssemblyDraft draft, PartDefinition hand, EditorStackCandidate stack)
    {
        if (!EditorPlacement.TryGetSurfaceNode(hand.GetAttachmentNodes(), out _) || !draft.TryGetEntry(stack.ParentEntryId, out var owner))
            return false;
        if (SurfaceHitUnderCursor(skipLines: EditorCompoundLink.IsCompound(hand)) is not { } hit || hit.Index >= draft.Entries.Count)
            return false;
        if (string.Equals(draft.Entries[hit.Index].EntryId, owner.EntryId, StringComparison.Ordinal))
            return false;
        var cameraPosition = _scene.Frames.ToAssembly(_scene.Camera.GlobalTransform.Origin);
        var node = owner.AssemblyPose.TransformPoint(EditorPlacement.Position(stack.ParentNode));
        return (hit.Point - cameraPosition).Magnitude + NodeViewToleranceMetres < (node - cameraPosition).Magnitude;
    }

    private Pose? PoseOf(string entryId) => _draft().TryGetEntry(entryId, out var e) ? e.AssemblyPose : null;

    private static string PartNameOf(EditorAssemblyDraft draft, string entryId) => draft.TryGetEntry(entryId, out var e) ? e.PartName : entryId;

    /// <summary>
    /// Plan 754 (the original's behaviour): the cursor ray's meeting with the plane that faces the camera through the root part's centre, so a part held free moves across the screen at the craft's
    /// depth whichever way the camera turns (the old fixed plane, across the build axis and the vertical, ran through the camera when it was turned along it). Without a root (the root itself is in hand) the
    /// centre of the placed parts stands in.
    /// </summary>
    private Vec3 FreeHoverPosition(EditorAssemblyDraft draft)
    {
        Vec3 anchor;
        if (draft.RootEntryId is { } rootId && draft.TryGetEntry(rootId, out var root))
        {
            anchor = root.AssemblyPose.Position;
        }
        else
        {
            anchor = Vec3.Zero;
            var count = 0;
            foreach (var e in draft.Entries)
            {
                anchor += e.AssemblyPose.Position;
                count++;
            }
            if (count == 0)
                return Vec3.Zero;
            anchor /= count;
        }
        var (origin, direction) = CursorRay();
        var normal = _scene.Frames.DirectionToAssembly(-_scene.Camera.GlobalTransform.Basis.Z).Normalized;
        var denominator = Vec3.Dot(normal, direction);
        if (System.Math.Abs(denominator) < 1e-12)
            return anchor;
        var t = Vec3.Dot(normal, anchor - origin) / denominator;
        return t < 0 ? anchor : origin + direction * t;
    }

    /// <summary>
    /// The nearest drawn hit of the cursor ray on a placed part, in the assembly frame, or null (plan 319: the nearest drawn triangle wins for every part, the radial
    /// decoupler included; plan 275's "a part with no collision mesh loses to one that has it" copied a Unity bug and is gone). Only the placed parts' meshes are cast
    /// against: a ghost (the part in hand, its branch and symmetry copies) is never a target, see <see cref="EditorScene.IsGhost"/>.
    /// </summary>
    private bool IsConnectedIndex(int index)
    {
        var entries = _draft().Entries;
        return index >= 0 && index < entries.Count && _draft().IsConnectedToRoot(entries[index].EntryId);
    }

    /// <param name="skipLines">A fuel line or strut in hand starts on a real part (plan 336).</param>
    /// <param name="includeParked">Plan 353: true for picking (a click, a right click): a part not connected to the root (parked, drawn see-through) can be grabbed and dragged again, though it is never a snap target (false: the mount's search).</param>
    private (int Index, Vec3 Point, Vec3 Normal)? SurfaceHitUnderCursor(bool skipLines = false, bool includeParked = false)
    {
        // Plan 336: a fuel line or strut in hand starts on a real part, never on another line lying across it.
        Func<int, bool> take = includeParked ? (_ => true) : IsConnectedIndex;
        var hit = CastSurface(skipLines, take);
        // Plan 1719 (pick-through): a fairing or cargo bay the ray meets first is see-through, so a part inside it that the ray also meets, inside the part's box, is the hit.
        // A part behind it that is outside the box, or nothing behind it, leaves the fairing as the hit.
        if (hit is { } first && SeeThroughEligible(first.Index))
        {
            var behind = CastSurface(skipLines, i => i != first.Index && take(i));
            if (behind is { } inside && PointInsidePart(first.Index, inside.Point))
                return inside;
        }
        return hit;
    }

    /// <summary>
    /// Plan 1719: the part the ray under the cursor meets first, before any see-through rule (the hover asks which fairing or bay the pointer is over), or -1.
    /// </summary>
    public int RawTopIndexUnderCursor() => CastSurface(false, _ => true) is { } top ? top.Index : -1;

    /// <summary>
    /// Plan 1719: whether a placed part is drawn see-through while the pointer is over it and the parts inside it can be picked: a fairing with a shell built, or a cargo bay.
    /// A bare base ring holds nothing, so it is not.
    /// </summary>
    public bool SeeThroughEligible(int index)
    {
        var entries = _draft().Entries;
        if (index < 0 || index >= entries.Count || _models.Definition(entries[index].PartName) is not { } definition)
            return false;
        if (Periapsis.Data.Craft.FairingBuild.IsFairingBase(definition))
            return entries[index].LaunchSettings?.Fairing is not null;
        return EditorPlacement.IsCargoBay(definition);
    }

    /// <summary>Plan 1719: whether a point (assembly frame) lies inside a placed part's box, with a few centimetres of slack for the shell's skin.</summary>
    private bool PointInsidePart(int index, Vec3 point)
    {
        const double slack = 0.02;
        var entries = _draft().Entries;
        if (index < 0 || index >= entries.Count || _scene.HolderAt(index) is not { } holder || EditorPartModels.MeshBoundsLocal(holder) is not { } box)
            return false;
        var local = entries[index].AssemblyPose.Inverse.TransformPoint(point);
        return System.Math.Abs(local.X - box.Centre.X) <= box.Size.X / 2.0 + slack
            && System.Math.Abs(local.Y - box.Centre.Y) <= box.Size.Y / 2.0 + slack
            && System.Math.Abs(local.Z - box.Centre.Z) <= box.Size.Z / 2.0 + slack;
    }

    /// <summary>The first hit of the ray under the cursor over the meshes <paramref name="take"/> admits (the drawn meshes, then the collision boxes of decouplers and clamps).</summary>
    private (int Index, Vec3 Point, Vec3 Normal)? CastSurface(bool skipLines, Func<int, bool> take)
    {
        var camera = _scene.Camera;
        var frames = _scene.Frames;
        var origin = camera.ProjectRayOrigin(_cursor);
        var direction = camera.ProjectRayNormal(_cursor);
        var meshes = (skipLines ? OtherPartMeshes(take) : _scene.PlacedMeshes(take));
        var drawn = _rays.TryCast(meshes, origin, direction, out var hit, out var mesh, out var normal) && mesh is not null;
        var index = drawn ? _scene.PartIndexOf(mesh!) : -1;
        // Plan 1280: a radial decoupler's drawn mesh is open where the player aims (the hydraulic manifold's plate), so the ray went through it to the tank behind and the
        // tank became a child of the core with no decoupler between. A decoupler's collision mesh is solid: when the ray meets one in front of the drawn hit, that part is the one aimed at.
        var best = drawn ? (hit - origin).Length() : double.PositiveInfinity;
        var entries = _draft().Entries;
        var rayO = frames.ToAssembly(origin);
        var rayD = frames.DirectionToAssembly(direction).Normalized;
        for (var i = 0; i < entries.Count; i++)
        {
            if (!take(i) || _scene.HolderAt(i) is not { } holder
                || _models.Definition(entries[i].PartName) is not { } def
                || !EditorSurfaceAttach.UsesBoxPick(entries[i].PartName, Periapsis.Sim.Presentation.PartStagingEligibility.IsDecouplerOrClamp(def))
                || EditorPartModels.MeshBoundsLocal(holder) is not { } box)
                continue;
            var pose = entries[i].AssemblyPose;
            var inv = pose.Inverse;
            var o = inv.TransformPoint(rayO);
            var d = inv.Rotation.Rotate(rayD);
            // Plan 1434: the drawn hit may be on this very part (a strut of its far side seen through a gap of its near side); the box face then wins when it is clearly nearer.
            if (!EditorSurfaceAttach.RayBox(o, d, box.Centre, box.Size, out var t, out var localNormal) || !EditorSurfaceAttach.BoxFaceBeatsDrawnHit(t, best, i == index))
                continue;
            best = t;
            index = i;
            var worldPoint = rayO + rayD * t;
            hit = frames.ToGodot(worldPoint);
            normal = frames.DirectionToGodot(pose.Rotation.Rotate(localNormal));
            drawn = true;
        }
        return !drawn || index < 0 ? null : (index, frames.ToAssembly(hit), frames.DirectionToAssembly(normal).Normalized);
    }

    /// <summary>
    /// Plan 557: the index of a placed cargo bay whose hollow holds <paramref name="point"/> when the hit (on another part) faces along the bay's axis, else null. The hollow is the bay's length
    /// between its end nodes and the radius of its hull (half its middle mesh dimension). The hit part is the one stacked on an inner node, whose end face is the bay's roof or floor.
    /// </summary>
    private int? FindEnclosingBay(EditorAssemblyDraft draft, int hitIndex, Vec3 point, Vec3 normal)
    {
        for (var i = 0; i < draft.Entries.Count; i++)
        {
            if (i == hitIndex || !IsConnectedIndex(i) || _models.Definition(draft.Entries[i].PartName) is not { } definition || !EditorPlacement.IsCargoBay(definition))
                continue;
            if (_scene.HolderAt(i) is not { } holder || EditorPartModels.MeshBoundsLocal(holder) is not { } box)
                continue;
            var pose = draft.Entries[i].AssemblyPose;
            var axis = pose.Rotation.Rotate(Vec3.UnitY);
            if (System.Math.Abs(Vec3.Dot(normal, axis)) < 0.9)
                continue;
            var local = pose.Inverse.TransformPoint(point);
            var half = 0.0;
            foreach (var node in definition.GetAttachmentNodes())
            {
                if (AttachmentNode.IsStackKey(node.Key))
                    half = System.Math.Max(half, System.Math.Abs(node.PosY));
            }
            var sizes = new[] { System.Math.Abs(box.Size.X), System.Math.Abs(box.Size.Y), System.Math.Abs(box.Size.Z) };
            System.Array.Sort(sizes);
            var radius = sizes[1] / 2.0;
            if (System.Math.Abs(local.Y) <= half + 0.01 && System.Math.Sqrt(local.X * local.X + local.Z * local.Z) <= radius)
                return i;
        }
        return null;
    }

    /// <summary>
    /// Plan 593 (widened by plan 754): a tank's collision-mesh hit is what a part lies on, wherever it stands along the ray. A tank's dome stands over its flat-ended collider at the middle of the end and falls
    /// away under it toward the rim, so near the rim the collider is the first thing the ray meets (plan 593 asked for "at or beyond", and a part near the rim followed the drawn curve again). Colliders are only
    /// looked at for propellant and resource tanks since plan 628, so the cases plan 593 guarded against (a wing's inset hull, a closed hull over an open bay, a pod's cone) cannot come here. The one guard left
    /// is a collider hit that is nowhere near the drawn one (a malformed collision mesh).
    /// </summary>
    private static bool ColliderHitCounts(double apart) => apart <= MaxColliderGap;

    /// <summary>Plan 754: the farthest (metres) a tank's collision-mesh hit may lie from the drawn hit on the same ray and still be the one a part mounts on. The dome's fall to the rim of the widest stock tanks is about 0.3 m.</summary>
    private const double MaxColliderGap = 0.5;

    private void EvaluateSurface(EditorAssemblyDraft draft, PartDefinition hand)
    {
        if (!EditorPlacement.TryGetSurfaceNode(hand.GetAttachmentNodes(), out _))
            return;
        if (SurfaceHitUnderCursor(skipLines: EditorCompoundLink.IsCompound(hand)) is not { } hit)
            return;
        var entries = draft.Entries;
        if (hit.Index >= entries.Count)
            return;
        var parentEntry = entries[hit.Index];
        // Plan 557: the roof and floor of a service bay are the faces of the parts stacked on its inner nodes (the bay has no cap of its own there): a hit on one belongs to the bay.
        var creditedToBay = false;
        if (FindEnclosingBay(draft, hit.Index, hit.Point, hit.Normal) is { } bayIndex)
        {
            parentEntry = entries[bayIndex];
            creditedToBay = true;
        }
        if (_models.Definition(parentEntry.PartName) is not { } parentPart)
            return;
        if (!EditorSurfaceAttach.EvaluateMount(hand, parentPart, out var childNode, out var parentNode, out var reason))
        {
            _hoverText = reason;
            return;
        }

        var frames = _scene.Frames;
        var camera = _scene.Camera;
        var rayOrigin = frames.ToAssembly(camera.ProjectRayOrigin(_cursor));
        var rayDirection = frames.DirectionToAssembly(camera.ProjectRayNormal(_cursor)).Normalized;
        var parentMeshes = creditedToBay ? Array.Empty<MeshInstance3D>() : _scene.MeshesOf(hit.Index);
        // Plan 593: the part's collision meshes (a tank's flat-ended cylinder), not its drawn dome, are what a part lies on.
        // Plan 628: only a propellant tank; every other part (a pod, a wing, a science part) lies on its drawn mesh.
        var colliders = creditedToBay || !EditorPartModels.IsTank(parentPart) || _scene.HolderAt(hit.Index) is not { } colliderHolder ? new List<MeshInstance3D>() : EditorPartModels.Colliders(colliderHolder);
        // The part's mesh answers the rule's probes (the same ray, and again inward along a snapped normal).
        bool Probe(Vec3 origin, Vec3 direction, out Vec3 point, out Vec3 normal)
        {
            var originGodot = frames.ToGodot(origin);
            var directionGodot = frames.DirectionToGodot(direction);
            var drawnHit = _rays.TryCast(parentMeshes, originGodot, directionGodot, out var p, out var m, out var n) && m is not null;
            // Plan 1434: the cursor ray's own probe must not reach past the surface the pick chose to a strut of the part's far side (the pick took the box face in front of it).
            if (drawnHit && (origin - rayOrigin).SqrMagnitude < 1e-12 && (frames.ToAssembly(p) - rayOrigin).Magnitude > (hit.Point - rayOrigin).Magnitude + EditorSurfaceAttach.BoxFaceMarginMetres)
                drawnHit = false;
            if (colliders.Count > 0 && _rays.TryCast(colliders, originGodot, directionGodot, out var cp, out _, out var cn)
                && (!drawnHit || ColliderHitCounts((cp - p).Length())))
            {
                point = frames.ToAssembly(cp);
                normal = frames.DirectionToAssembly(cn).Normalized;
                return true;
            }
            if (drawnHit)
            {
                point = frames.ToAssembly(p);
                normal = frames.DirectionToAssembly(n).Normalized;
                return true;
            }
            point = default;
            normal = default;
            return false;
        }

        var surfacePoint = hit.Point;
        var surfaceNormal = hit.Normal;
        if (colliders.Count > 0 && Probe(rayOrigin, rayDirection, out var colliderPoint, out var colliderNormal))
        {
            surfacePoint = colliderPoint;
            surfaceNormal = colliderNormal;
        }
        _surfaceHit = EditorSurfaceAttach.Resolve(parentEntry.AssemblyPose, surfacePoint, surfaceNormal, rayOrigin, rayDirection, draft.SurfaceSnap && !Input.IsKeyPressed(Key.Alt), Probe);
        if (_scene.HolderAt(hit.Index) is { } parentHolder && EditorPartModels.MeshBoundsLocal(parentHolder) is { } parentBox && EditorSurfaceAttach.FlatAxisOf(parentBox.Size) is var plate and >= 0)
        {
            // Plan 353: on a flat plate (a wing) an edge hit lies out of the edge, not along the bevel's slope.
            var thin = parentEntry.AssemblyPose.Rotation.Rotate(plate == 0 ? Vec3.UnitX : plate == 1 ? Vec3.UnitY : Vec3.UnitZ);
            _surfaceHit = new EditorSurfaceHit(_surfaceHit.Point, EditorSurfaceAttach.FlattenEdgeNormal(_surfaceHit.Normal, thin));
        }
        _candidate = new EditorCandidate(parentEntry.EntryId, parentNode, childNode, Surface: true);
        _hoverText = $"Mount on {parentEntry.PartName} surface";
    }

    /// <summary>
    /// Plan 353: when the part in hand and the parent are both flat plates (a control surface on a wing's edge), the thin axis of each (the part's own local axis, the parent's in the
    /// assembly frame), so the roll about the node axis lays the part flush with the parent. Null otherwise.
    /// </summary>
    private (Vec3, Vec3)? FlushAxes(EditorAssemblyDraft draft, EditorAssemblyDraftEntry parent)
    {
        if (_scene.InHandHolder is not { } held || EditorPartModels.MeshBoundsLocal(held) is not { } own)
            return null;
        var index = -1;
        for (var i = 0; i < draft.Entries.Count; i++)
        {
            if (draft.Entries[i].EntryId == parent.EntryId)
                index = i;
        }
        if (index < 0 || _scene.HolderAt(index) is not { } holder || EditorPartModels.MeshBoundsLocal(holder) is not { } theirs)
            return null;
        var ownAxis = EditorSurfaceAttach.FlatAxisOf(own.Size);
        var parentAxis = EditorSurfaceAttach.FlatAxisOf(theirs.Size);
        if (ownAxis < 0 || parentAxis < 0)
            return null;
        static Vec3 Unit(int i) => i == 0 ? Vec3.UnitX : i == 1 ? Vec3.UnitY : Vec3.UnitZ;
        return (Unit(ownAxis), parent.AssemblyPose.Rotation.Rotate(Unit(parentAxis)));
    }

    /// <summary>The centre of the part in hand's visible meshes in its own numbers (it tells the surface rule which way the part faces).</summary>
    private Vec3? GhostMeshCentre() => _scene.InHandHolder is { } holder ? EditorPartModels.MeshCentreLocal(holder) : null;

    /// <summary>Draws the ghost: the part in hand, its picked-up branch, and each symmetry copy of both.</summary>
    private void ShowGhost()
    {
        if (_hand is not { } hand)
            return;
        // Plan 409: the whole craft in hand is one rigid body: after the first frame the ghost is moved by one transform, with no list of parts built and no part written.
        if (_grip is { } rigid && _copies.Count == 0 && _scene.HasRigidGhost(rigid))
        {
            _scene.MoveRigidGhost(_ghostPose);
            return;
        }
        var parts = new List<(string, Pose)> { (hand.Name, _ghostPose) };
        var flips = new List<int> { -1 }; // plan 638: a Radial twin is drawn flipped; its picked-up branch is not
        var sizes = new List<double> { HandSize() }; // plan 1804: the picked-up part keeps its module size (TweakScale) in the hand
        var kept = new List<IReadOnlyList<Periapsis.Data.Config.ConfigNode>?> { HandKept() }; // plan 2182: and its kept module nodes (a procedural part's meshes)
        AppendBranch(parts, sizes, kept, _ghostPose);
        while (flips.Count < parts.Count)
            flips.Add(-1);
        foreach (var copy in _copies)
        {
            parts.Add((hand.Name, copy.Pose));
            sizes.Add(HandSize());
            kept.Add(HandKept());
            flips.Add(EditorCompoundLink.IsCompound(hand) ? -1 : copy.FlipAxis);
            AppendBranch(parts, sizes, kept, copy.Pose);
            while (flips.Count < parts.Count)
                flips.Add(-1);
        }
        var deploy = GhostDeploy(parts.Count);
        if (_grip is { } whole && _copies.Count == 0)
            _scene.SetGhostRigid(parts, whole, _ghostPose, deploy, sizes, kept);
        else
            _scene.SetGhost(parts, deploy, flips, sizes, kept);
        if (_grip is null)
            ShowNodeMarkers(hand);
        else
            _scene.SetNodeMarkers(Array.Empty<NodeMarker>());
        _scene.SetMarker(_candidate is { } c && !c.Surface && _draft().TryGetEntry(c.ParentEntryId, out var parent)
            ? parent.AssemblyPose.TransformPoint(EditorPlacement.Position(c.ParentNode))
            : _candidate is { Surface: true } ? _surfaceHit.Point : null);
    }

    /// <summary>
    /// Plan 319: while a part is in hand, a marker on every free stack node of the placed parts (green when the shared rule lets the held part mate there, dim when it
    /// does not) and on the held part's own nodes (green when one of them is the mating node of some legal free node, or, for its surface node, when it can lie on a placed
    /// part; the accent otherwise). Hidden when nothing is held (<see cref="Clear"/>).
    /// </summary>
    private void ShowNodeMarkers(PartDefinition hand)
    {
        var draft = _draft();
        var markers = new List<NodeMarker>();
        var matingKeys = new HashSet<string>(StringComparer.Ordinal);
        var canLie = false;
        var free = 0;
        foreach (var entry in draft.Entries)
        {
            // Plan 335: a part not connected to the root takes no snap, so it shows no node markers.
            if (!draft.IsConnectedToRoot(entry.EntryId) || _models.Definition(entry.PartName) is not { } parent)
                continue;
            if (!_wasRoot && !canLie && EditorPlacement.TryGetSurfaceNode(hand.GetAttachmentNodes(), out _)
                && EditorSurfaceAttach.EvaluateMount(hand, parent, out _, out _, out _))
                canLie = true;
            foreach (var node in EditorPlacement.BoundTo(parent, entry).GetAttachmentNodes()) // plan 753: the placed part's own variant and mount layout
            {
                if (AttachmentNode.IsSurfaceKey(node.Key) || FairingBuild.IsInterstageNode(node.Key) || draft.IsNodeOccupied(entry.EntryId, node.Key)
                    || EditorPlacement.IsStackNodeUsedBySurfaceMount(entry, parent, node))
                    continue;
                free++;
                if (!NodeVisible(draft, entry, node))
                    continue; // plan 754: a node behind another part is not marked (and the part does not snap to it)
                var verdict = EditorPlacement.EvaluateStackMate(hand, parent, node, occupied: false, FreeRotation, entry.AssemblyPose.Rotation);
                var compatible = !_wasRoot && verdict.IsLegal;
                if (compatible)
                    matingKeys.Add(verdict.ChildNode.Key);
                markers.Add(new NodeMarker(entry.AssemblyPose.TransformPoint(EditorPlacement.Position(node)), Held: false, compatible));
            }
        }
        foreach (var node in hand.GetAttachmentNodes())
        {
            if (FairingBuild.IsInterstageNode(node.Key))
                continue; // plan 485: a base's interstage nodes inside its shell are not offered
            var compatible = AttachmentNode.IsSurfaceKey(node.Key) ? canLie : EditorPlacement.MatesLikeAny(node, hand.GetAttachmentNodes(), matingKeys);
            markers.Add(new NodeMarker(_ghostPose.TransformPoint(EditorPlacement.Position(node)), Held: true, compatible));
        }
        _scene.SetNodeMarkers(markers);
        _freeNodes754 = free;
        _shownNodes754 = markers.Count(m => !m.Held);
    }

    private int _freeNodes754;
    private int _shownNodes754;

    /// <summary>Plan 754 (the harness reads it): the free attach nodes of the placed parts at the last hover, and how many of them were marked (the others are hidden behind parts).</summary>
    public (int Free, int Shown) NodeMarkerCounts754 => (_freeNodes754, _shownNodes754);

    /// <summary>The picked-up branch's descendants keep their pose relative to the held part, under the root pose <paramref name="root"/>.</summary>
    /// <summary>Plan 557: the deploy fraction each ghost part shows (the picked-up entries' own launch choice, repeated for each symmetry copy), or null when nothing was picked up.</summary>
    private double?[]? GhostDeploy(int count)
    {
        if (_subtree is not { Count: > 0 } subtree)
            return null;
        var result = new double?[count];
        var perSet = subtree.Count;
        for (var i = 0; i < count; i++)
        {
            var entry = subtree[i % perSet];
            if (_models.Definition(entry.PartName) is { } definition && Periapsis.Sim.Presentation.PartWindowModel.IsEditorDeployable(definition))
                result[i] = Periapsis.Sim.Presentation.PartWindowModel.EditorStartsExtended(definition, entry.LaunchSettings ?? default) ? 1.0 : 0.0;
        }
        return result;
    }

    private void AppendBranch(List<(string, Pose)> parts, List<double> sizes, List<IReadOnlyList<Periapsis.Data.Config.ConfigNode>?> kept, Pose root)
    {
        if (_subtree is not { Count: > 1 } subtree)
            return;
        var back = subtree[0].AssemblyPose.Inverse;
        for (var i = 1; i < subtree.Count; i++)
        {
            parts.Add((subtree[i].PartName, root.Compose(back.Compose(subtree[i].AssemblyPose))));
            sizes.Add(_scene.SizeRatioOf(subtree[i])); // plan 1804
            kept.Add(subtree[i].KeptModules); // plan 2182
        }
    }

    /// <summary>Plan 1804: the size factor of the part in hand: its picked-up entry's module size (1 for a part from the catalogue).</summary>
    private double HandSize() => _subtree is { Count: > 0 } subtree ? _scene.SizeRatioOf(subtree[0]) : 1.0;

    /// <summary>Plan 2182: the module nodes of the part in hand's picked-up entry (null for a part from the catalogue).</summary>
    private IReadOnlyList<Periapsis.Data.Config.ConfigNode>? HandKept() => _subtree is { Count: > 0 } subtree ? subtree[0].KeptModules : null;

    // ---- the commit -----------------------------------------------------------------------------------------------------------

    /// <summary>The click that places the part in hand: the shared commit onto the draft (with the picked-up branch and the symmetry copies).</summary>
    public EditorCommitResult? Commit()
    {
        if (_hand is not { } hand)
            return null;
        if (EditorCompoundLink.IsCompound(hand))
            return CommitCompound(hand); // plan 336: a fuel line or strut takes two clicks
        Hover();
        var draft = _draft();
        if (_grip is not null)
        {
            // Plan 393: the whole craft is put down where the ghost is: every part follows the root rigidly, nothing is re-created.
            var rootId = draft.RootEntryId ?? "";
            draft.MoveWholeCraft(_ghostPose);
            Clear();
            Changed();
            return new EditorCommitResult(rootId, Array.Empty<string>(), Array.Empty<string>());
        }
        // Plan 485: a fairing base placed from the catalogue goes straight into its build mode; note the entries it is not to be found among.
        var buildAfter = _fresh && FairingBuild.IsFairingBase(hand);
        var idsBefore = buildAfter ? new HashSet<string>(draft.Entries.Select(e => e.EntryId), StringComparer.Ordinal) : null;
        var result = EditorPlacement.Commit(
            draft, _models.Definition, new EditorInHand(hand, _subtree, _wasRoot), _wasRoot ? null : _candidate, _ghostPose,
            drawnParentPose: null, _scene.Frames.Up, PoseOf);
        if (_subassembly is { } carried)
            EditorSubassembly.ApplyCarried(draft, carried, result.EntryMaps); // plan 751: stages merge, flips and modules ride along
        foreach (var warning in result.Warnings)
            GD.PushWarning("[Periapsis.Godot] editor placement: " + warning);
        Clear();
        Changed();
        if (idsBefore is not null)
        {
            // The base that was just placed (the one in hand, not a symmetry copy): the first new entry of its part.
            foreach (var entry in draft.Entries)
            {
                if (!idsBefore.Contains(entry.EntryId) && string.Equals(entry.PartName, hand.Name, StringComparison.Ordinal))
                {
                    // Plan 1250: as in the original, the build starts only when the base is attached to the craft; a loose drop (a parked ghost) does not start it.
                    if (draft.IsConnectedToRoot(entry.EntryId))
                        BeginFairingBuild(entry.EntryId);
                    break;
                }
            }
        }
        return result;
    }

    /// <summary>Raised with the reason when a placement was refused (the first part must be a command part).</summary>
    public event Action<string>? Refused;

    // ---- picking a placed part off the craft ---------------------------------------------------------------------------------

    /// <summary>
    /// Picks the placed part under the cursor, with everything attached beneath it, into the hand: the other members of its symmetry set are deleted
    /// (one copy is kept), and a cancel puts the branch back. With <paramref name="duplicate"/> the branch is copied and the original stays.
    /// <paramref name="wholeCraft"/> (plan 1717, Alt) takes a part connected to the root the way the root is taken: the whole craft, moved by its root, with the grip on the point clicked.
    /// </summary>
    public bool PickOff(bool duplicate, bool wholeCraft = false)
    {
        if (Placing || SurfaceHitUnderCursor(includeParked: true) is not { } hit)
            return false;
        var draft = _draft();
        if (hit.Index >= draft.Entries.Count)
            return false;
        var entry = draft.Entries[hit.Index];
        if (wholeCraft && !duplicate && draft.IsConnectedToRoot(entry.EntryId) && draft.RootEntryId is { } rootId && draft.TryGetEntry(rootId, out var root))
            entry = root; // plan 1717: from here the root's own pick (its part, its tree, its pose); the grip still holds the point that was clicked
        // Plan 633 (owner choice): a click on any part of a loose (not connected to the root) assembly takes the whole assembly, from its top part down.
        // A copy (Shift) of a part of a loose assembly is that one part only (owner, 2026-11-01); a copy of an attached part keeps the branch beneath it, as the original's copy does.
        var looseSingleCopy = duplicate && !draft.IsConnectedToRoot(entry.EntryId);
        if (!looseSingleCopy && !draft.IsConnectedToRoot(entry.EntryId))
        {
            var guard = 0;
            while (entry.ParentEntryId is string upId && draft.TryGetEntry(upId, out var up) && guard++ < 10000)
                entry = up;
        }
        if (_models.Definition(entry.PartName) is not { } part)
            return false;
        var subtree = looseSingleCopy ? (IReadOnlyList<EditorAssemblyDraftEntry>)new[] { entry } : draft.GetSubtree(entry.EntryId);
        if (subtree.Count == 0)
            return false;
        var copy = new EditorAssemblyDraftEntry[subtree.Count];
        for (var i = 0; i < copy.Length; i++)
            copy[i] = subtree[i];
        if (duplicate)
        {
            draft.AdoptSymmetryOf(entry.EntryId);
            BeginHand(part, copy, null, EditorPlacement.PickupBaseRotation(entry), wasRoot: false);
            return true;
        }
        var pickingRoot = string.Equals(entry.EntryId, draft.RootEntryId, StringComparison.Ordinal);
        if (pickingRoot)
        {
            // Plan 393: the root takes the whole craft with it. The draft is left as it is (a detach and re-place would lose the stages and the symmetry); the craft is hidden and drawn as the ghost, held where the
            // player took hold of it, and it moves with the pointer anywhere in the hall. The click that puts it down moves every part rigidly (MoveWholeCraft); a cancel just shows it again.
            var grip = new CraftGrip
            {
                Offset = entry.AssemblyPose.Position - hit.Point, HeldPoint = hit.Point, LastRoot = entry.AssemblyPose.Position,
                Forward = _scene.Frames.DirectionToAssembly(-_scene.Camera.GlobalTransform.Basis.Z).Normalized,
            };
            var ids = new HashSet<string>(subtree.Select(x => x.EntryId), StringComparer.Ordinal);
            _hiddenCraft.Clear();
            for (var i = 0; i < draft.Entries.Count; i++)
            {
                if (ids.Contains(draft.Entries[i].EntryId))
                {
                    _hiddenCraft.Add(i);
                    _scene.Hide(i, true);
                }
            }
            BeginHand(part, copy, null, entry.AssemblyPose.Rotation, wasRoot: true, grip);
            return true;
        }
        var before = draft.CaptureState();
        // Plan 477: the part's own set comes along in the hand: the tool takes its method and count before the copies are removed (a loaded craft's sets included).
        draft.AdoptSymmetryOf(entry.EntryId);
        var taken = draft.DetachBranchBreakingSymmetry(entry.EntryId);
        var restore = new EditorAssemblyDraftEntry[taken.Count];
        for (var i = 0; i < restore.Length; i++)
            restore[i] = taken[i];
        _scene.Rebuild(draft);
        BeginHand(part, copy, restore, EditorPlacement.PickupBaseRotation(entry), pickingRoot);
        _pickupState = before; // plan 393: a cancel puts the draft back exactly (the order, the symmetry methods and the stages the pick-up dissolved)
        DraftChanged?.Invoke();
        return true;
    }

    // ---- input ---------------------------------------------------------------------------------------------------------------------

    public override void _Input(InputEvent @event)
    {
        if (_fairing.Active && !ActionGroupsMode)
        {
            // Plan 485: while a fairing is built the mouse belongs to the build: a still right click finishes it, a drag is still the camera's.
            switch (@event)
            {
                case InputEventMouseMotion motion:
                    _cursor = motion.Position;
                    if (_rightArmed && (motion.Position - _rightPress).LengthSquared() > RightClickSlopPixels * RightClickSlopPixels)
                        _rightDragged = true;
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } press:
                    _rightArmed = true;
                    _rightDragged = false;
                    _rightPress = press.Position;
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false }:
                    var finish = _rightArmed && !_rightDragged;
                    _rightArmed = false;
                    _rightDragged = false;
                    if (finish && !_fairing.RemoveLast()) // plan 514: a right click steps back one section; the build stays open
                        EndFairingBuild(); // plan 1250: on the first step (no section placed) it cancels the build and leaves the base bare
                    break;
            }
            return;
        }
        switch (@event)
        {
            case InputEventMouseMotion motion:
                _cursor = motion.Position;
                if (_rightArmed && (motion.Position - _rightPress).LengthSquared() > RightClickSlopPixels * RightClickSlopPixels)
                    _rightDragged = true;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } when ActionGroupsMode:
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } press:
                _rightArmed = true;
                _rightDragged = false;
                _rightPress = press.Position;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false }:
                var click = _rightArmed && !_rightDragged;
                _rightArmed = false;
                _rightDragged = false;
                if (click && Placing)
                    Cancel();
                else if (click && SurfaceHitUnderCursor(includeParked: true) is { } windowHit && windowHit.Index < _draft().Entries.Count)
                    PartWindowRequested?.Invoke(windowHit.Index, _cursor);
                else if (click)
                    PartWindowRequested?.Invoke(-1, _cursor); // plan 332: a right click on empty space closes the unpinned windows too
                break;
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_fairing.Active && !ActionGroupsMode)
        {
            // Plan 485: a left click adds the section the cursor shows; Escape finishes; Backspace takes the last section away.
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click && !_rightArmed)
            {
                _cursor = click.Position;
                _fairing.Update(_cursor, Input.IsKeyPressed(Key.Alt));
                _fairing.AddSection();
            }
            else if (@event is InputEventKey { Pressed: true, Echo: false } fairingKey && KeysEnabled)
            {
                if (fairingKey.Keycode == Key.Escape)
                    EndFairingBuild();
                else if (fairingKey.Keycode == Key.Backspace)
                    _fairing.RemoveLast();
                else
                    return;
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press && !_rightArmed)
        {
            _cursor = press.Position;
            if (ActionGroupsMode)
                ActionGroupPartClicked?.Invoke(PartIndexUnderCursor());
            else if (Placing)
                Commit();
            else
                IdleClick(press.ShiftPressed, press.AltPressed);
            return;
        }
        if (@event is not InputEventKey { Pressed: true, Echo: false } key || !KeysEnabled)
            return;
        if (key.Keycode == Key.Escape && Placing)
        {
            Cancel();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!Placing)
            return;
        var bindings = _bindings();
        foreach (var (action, step) in RotationActions)
        {
            if (bindings.Matches(action, key))
            {
                Rotate(step, key.ShiftPressed);
                GetViewport().SetInputAsHandled();
                return;
            }
        }
    }

    private static readonly (string Action, EditorRotationStep Step)[] RotationActions =
    {
        ("editor.rotate_x_positive", EditorRotationStep.XPositive),
        ("editor.rotate_x_negative", EditorRotationStep.XNegative),
        ("editor.rotate_z_positive", EditorRotationStep.ZPositive),
        ("editor.rotate_z_negative", EditorRotationStep.ZNegative),
        ("editor.rotate_y_positive", EditorRotationStep.YPositive),
        ("editor.rotate_y_negative", EditorRotationStep.YNegative),
    };

    /// <summary>
    /// A rotation step of the part in hand. Free, it turns about the world's axes (the shared <see cref="EditorPlacement.Rotate"/>); lying on a hull, W/S and A/D tilt
    /// it in the surface frame and Q/E roll it about the normal, which the surface pose keeps (it is rebuilt from the normal every frame).
    /// </summary>
    public void Rotate(EditorRotationStep step, bool flip)
    {
        if (!Placing)
            return;
        if (_candidate is { Surface: true })
        {
            var angle = EditorPlacement.StepDegrees(flip) * (EditorPlacement.StepIsNegative(step) ? -1.0 : 1.0);
            switch (step)
            {
                case EditorRotationStep.XPositive or EditorRotationStep.XNegative:
                    _surfaceTilt = Quat.FromAxisAngle(Vec3.UnitX, angle * System.Math.PI / 180.0) * _surfaceTilt;
                    break;
                case EditorRotationStep.ZPositive or EditorRotationStep.ZNegative:
                    _surfaceTilt = Quat.FromAxisAngle(Vec3.UnitY, angle * System.Math.PI / 180.0) * _surfaceTilt;
                    break;
                default:
                    _surfaceRoll = (_surfaceRoll + angle) % 360.0;
                    break;
            }
        }
        else
        {
            _turnWorld = EditorPlacement.Rotate(_turnWorld, step, flip);
        }
        Hover();
    }

    private void IdleClick(bool shift, bool alt)
    {
        var draft = _draft();
        var tool = draft.HangarTool;
        // Plan 393: the Re-root tool makes the clicked part the root.
        if (tool == EditorHangarTool.ReRoot)
        {
            if (SurfaceHitUnderCursor(includeParked: true) is { } rootHit && rootHit.Index < draft.Entries.Count)
                ReRootClicked?.Invoke(draft.Entries[rootHit.Index].EntryId);
            return;
        }
        // A press on a handle of the selected part's gizmo is the gizmo's.
        if (tool != EditorHangarTool.Place && Gizmo is { } gizmo && gizmo.TryBegin(_cursor))
            return;
        if (SurfaceHitUnderCursor(includeParked: true) is not { } hit || hit.Index >= draft.Entries.Count)
        {
            Gizmo?.ClearSelection();
            return;
        }
        var entry = draft.Entries[hit.Index];
        var now = Time.GetTicksMsec();
        if (string.Equals(entry.EntryId, _lastClickEntry, StringComparison.Ordinal) && (now - _lastClickMs) / 1000.0 < DoubleClickSeconds)
        {
            // A double click centres the camera on the part and picks nothing up.
            _scene.Camera.CentreOn(_scene.Frames.ToGodot(hit.Point));
            _lastClickMs = 0;
            _lastClickEntry = null;
            return;
        }
        _lastClickMs = now;
        _lastClickEntry = entry.EntryId;
        // Plan 1717: the rule is EditorPickRule (Shift the copy; Alt on a part of the craft takes the whole craft as the root does; the Move and Rotate tools select).
        var pick = EditorPickRule.ClickPick(placeTool: tool == EditorHangarTool.Place, hasGizmo: Gizmo is not null, connectedToRoot: draft.IsConnectedToRoot(entry.EntryId),
            isRoot: string.Equals(entry.EntryId, draft.RootEntryId, StringComparison.Ordinal), shift, alt);
        if (pick == EditorClickPick.Copy)
        {
            PickOff(duplicate: true);
            return;
        }
        if (pick == EditorClickPick.Select)
        {
            Gizmo!.Select(entry.EntryId);
            return;
        }
        Gizmo?.ClearSelection();
        PickOff(duplicate: false, wholeCraft: pick == EditorClickPick.WholeCraft);
    }

    /// <summary>A short line on the part in hand (the status line shows it): its name, the symmetry it will make, what it is snapped to.</summary>
    public string DescribeHand()
    {
        if (_fairing.Active)
            return _fairing.Describe();
        if (_hand is not { } hand)
            return "";
        var ci = CultureInfo.InvariantCulture;
        var copies = _copies.Count > 0 ? string.Format(ci, " + {0} cop{1}", _copies.Count, _copies.Count == 1 ? "y" : "ies") : "";
        return $"In hand: {hand.Name}{copies}. {_hoverText}";
    }
}
