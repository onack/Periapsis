// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The vessels of the frame that are not the controlled one (plan 286): the craft a person left behind, the other half of a docking pair, a stage that fell away. Each is a
/// <see cref="VesselNodes"/> of its own (built from the controlled vessel's part models, so a part is parsed once), posed from its snapshot exactly as the controlled vessel is: root at the
/// camera-local position, nose and up from the snapshot, every part at its body-frame pose. A flag is not drawn here (<see cref="FlagNodes"/> does) and the effects that belong to the
/// controlled vessel alone (plumes, the window clicks, the heat tint) are not driven. A vessel is followed by the key it is known by (its name and first part), not by its index, because
/// the indices move when control switches or a vessel docks.
/// </summary>
public sealed class OtherVesselNodes
{
    /// <summary>The most vessels drawn at once, nearest first. [H] our choice: a staged rocket leaves a dozen pieces, and more than this is debris nobody flies to.</summary>
    public const int MaxDrawn = 24;

    /// <summary>Vessels farther than this from the camera origin (the controlled vessel) are not drawn, metres. [H] our choice: past 100 km a craft is under a pixel at any camera distance this head allows.</summary>
    public const double MaxRangeMetres = 100_000.0;

    /// <summary>A node kept this many frames after its vessel last appeared, then freed (a vessel that docked and undocks again soon keeps its built parts).</summary>
    private const int KeepFrames = 120;

    private sealed class Entry
    {
        public VesselNodes Nodes = null!;
        public int Index;
        public int LastSeen;
    }

    private readonly Node3D _parent;
    private readonly VesselNodes _shared;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private int _frame;

    /// <summary>The role of the person a vessel is (by its index in the frame), for the suit colour; set by <see cref="Boot"/>.</summary>
    public Func<int, string?>? CrewRole { get; set; }

    /// <summary>Whether the person a vessel is is a woman (plan 348); set by <see cref="Boot"/>.</summary>
    public Func<int, bool>? CrewFemale { get; set; }

    /// <summary>Whether the person a vessel is wears the slim suit (plan 1469); set by <see cref="Boot"/>.</summary>
    public Func<int, bool>? CrewSlim { get; set; }

    /// <summary>What the person a vessel is is doing (plan 348); set by <see cref="Boot"/>.</summary>
    public Func<int, Periapsis.Sim.Presentation.CrewMotion>? CrewMotion { get; set; }

    /// <summary>The throttle another vessel burns at, by its index in the frame (plan 677: a dropped stage keeps the throttle it was left at); set by <see cref="Boot"/>.</summary>
    public Func<int, double>? ThrottleOf { get; set; }

    public OtherVesselNodes(Node3D parent, VesselNodes shared)
    {
        _parent = parent;
        _shared = shared;
    }

    /// <summary>How many vessels have nodes kept (drawn or waiting to be freed; plan 345).</summary>
    public int EntryCount => _entries.Count;

    /// <summary>How many of the kept vessels are drawn (plan 345).</summary>
    public int VisibleEntryCount => _entries.Values.Count(e => e.Nodes.Root.Visible);

    /// <summary>Frees every vessel's nodes at once (plan 345: the flight is put away behind the hub or the tracking station; the next flight frame builds what it shows).</summary>
    public void ReleaseAll()
    {
        foreach (var entry in _entries.Values)
            entry.Nodes.Release();
        _entries.Clear();
        Drawn = Array.Empty<(int, VesselNodes)>();
        Count = 0;
    }

    /// <summary>How many vessels were posed at the last <see cref="Update"/>.</summary>
    public int Count { get; private set; }

    /// <summary>The vessels posed at the last update: their index in the frame and their nodes.</summary>
    public IReadOnlyList<(int Index, VesselNodes Nodes)> Drawn { get; private set; } = Array.Empty<(int, VesselNodes)>();

    /// <summary>The nodes drawn for a vessel of the frame, or null (the controlled vessel, a flag, one out of range).</summary>
    public VesselNodes? NodesFor(int index)
    {
        foreach (var (drawnIndex, nodes) in Drawn)
        {
            if (drawnIndex == index)
                return nodes;
        }
        return null;
    }

    /// <summary>Poses every other vessel of the frame (nearest <see cref="MaxDrawn"/> within <see cref="MaxRangeMetres"/>) and hides or frees the nodes of the ones gone.</summary>
    public void Update(RenderFrameSnapshot frame, SimWorld world, double deltaSeconds)
    {
        _frame++;
        // Plan 1556: the scratch lists and the key dictionary are kept; the sort and the order-by were closures and iterators made for every frame.
        var candidates = _candidates;
        candidates.Clear();
        for (var i = DemoFreePlaySession.PrimaryVesselIndex + 1; i < frame.Vessels.Count && i < world.Vessels.Count; i++)
        {
            var vessel = frame.Vessels[i];
            if (vessel.Parts is { Count: 1 } parts && parts[0].PartName == DemoFreePlaySession.FlagPartName)
                continue;
            if (world.Vessels[i].Kind == VesselKind.SpaceObject)
                continue; // plan 688: AsteroidNodes draws the rocks
            var p = vessel.CameraLocalPosition;
            var distance = Math.Sqrt((double)p.X * p.X + (double)p.Y * p.Y + (double)p.Z * p.Z);
            if (distance <= MaxRangeMetres)
                candidates.Add((i, distance));
        }
        candidates.Sort(ByDistance);
        // The nearest MaxDrawn, in the order of their index (the indices are distinct, so the order is the one a stable order-by gave).
        if (candidates.Count > MaxDrawn)
            candidates.RemoveRange(MaxDrawn, candidates.Count - MaxDrawn);
        candidates.Sort(ByIndex);

        var drawn = new List<(int, VesselNodes)>(candidates.Count);
        var occurrences = _occurrences;
        occurrences.Clear();
        for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            var index = candidates[candidateIndex].Index;
            var vessel = frame.Vessels[index];
            // Two copies of one craft share a name and their part ids (plan 122), so the same key is told apart by its order among the vessels that carry it.
            var baseKey = BaseKeyOf(vessel, out var memo);
            occurrences.TryGetValue(baseKey, out var seen);
            occurrences[baseKey] = seen + 1;
            var key = KeyWithOccurrence(baseKey, memo, seen);
            if (!_entries.TryGetValue(key, out var entry))
            {
                var capturedKey = key;
                entry = new Entry { Nodes = new VesselNodes(_parent, _shared) };
                entry.Nodes.Root.Name = "OtherVessel";
                entry.Nodes.SettlesHandoversInUpdate = false; // Plan 2329: Update settles once after every piece took its parts
                var holder = entry;
                entry.Nodes.ThrottleProvider = () => ThrottleOf?.Invoke(holder.Index) ?? 0.0;
                entry.Nodes.CrewRole = () => CrewRole?.Invoke(holder.Index);
                entry.Nodes.CrewFemale = () => CrewFemale?.Invoke(holder.Index) == true;
                entry.Nodes.CrewSlim = () => CrewSlim?.Invoke(holder.Index) == true;
                entry.Nodes.CrewMotion = () => CrewMotion?.Invoke(holder.Index) ?? Periapsis.Sim.Presentation.CrewMotion.Standing;
                _entries[capturedKey] = entry;
            }
            entry.Index = index;
            entry.LastSeen = _frame;
            entry.Nodes.Root.Visible = true;
            entry.Nodes.Update(vessel, deltaSeconds);
            drawn.Add((index, entry.Nodes));
        }
        // Plan 2329: every piece has taken its parts from the stashes of this frame, so the stashes are settled once here (not in each piece's update, which moved every untaken
        // holder out and the next piece moved its parts back in). Any piece shares the flight's handover store.
        if (drawn.Count > 0)
            drawn[0].Item2.SettleHandovers();

        // The entries not seen this frame (a few, most frames none): found without a LINQ chain and a list.
        if (_entries.Count > drawn.Count)
        {
            _gone.Clear();
            foreach (var pair in _entries)
            {
                if (pair.Value.LastSeen != _frame)
                    _gone.Add(pair.Key);
            }
            for (var g = 0; g < _gone.Count; g++)
            {
                var key = _gone[g];
                var entry = _entries[key];
                entry.Nodes.Root.Visible = false;
                if (_frame - entry.LastSeen > KeepFrames)
                {
                    entry.Nodes.Release();
                    _entries.Remove(key);
                }
            }
        }
        Drawn = drawn;
        Count = drawn.Count;
    }

    private readonly List<(int Index, double Distance)> _candidates = new();
    private readonly Dictionary<string, int> _occurrences = new(StringComparer.Ordinal);
    private readonly List<string> _gone = new();
    private static readonly Comparison<(int Index, double Distance)> ByDistance = static (a, b) => a.Distance.CompareTo(b.Distance);
    private static readonly Comparison<(int Index, double Distance)> ByIndex = static (a, b) => a.Index.CompareTo(b.Index);

    /// <summary>The keys of one part list (the list is the memoised render list, the same object for as long as nothing about the vessel changed): the base key and the key for each occurrence, made once.</summary>
    private sealed class KeyMemo
    {
        public string? Name;
        public string Base = "";
        public string?[] WithOccurrence = new string?[4];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<RenderPartSnapshot>, KeyMemo> KeyMemos = new();

    private static string BaseKeyOf(RenderVesselSnapshot vessel, out KeyMemo? memo)
    {
        if (vessel.Parts is not { Count: > 0 } parts)
        {
            memo = null;
            return KeyOf(vessel);
        }
        memo = KeyMemos.GetValue(parts, static _ => new KeyMemo { Name = null, Base = "" });
        if (memo.Base.Length == 0 || !string.Equals(memo.Name, vessel.Name, StringComparison.Ordinal))
        {
            memo.Name = vessel.Name;
            memo.Base = KeyOf(vessel);
            memo.WithOccurrence = new string?[4];
        }
        return memo.Base;
    }

    private static string KeyWithOccurrence(string baseKey, KeyMemo? memo, int seen)
    {
        if (memo is null || seen >= memo.WithOccurrence.Length)
            return baseKey + "#" + seen;
        return memo.WithOccurrence[seen] ??= baseKey + "#" + seen;
    }

    private static string KeyOf(RenderVesselSnapshot vessel) =>
        (vessel.Name ?? "") + "|" + (vessel.Parts is { Count: > 0 } parts ? (parts[0].PartInstanceId ?? parts[0].PartName) + "|" + parts.Count : "");
}
