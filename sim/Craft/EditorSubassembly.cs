// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;

namespace Periapsis.Sim.Craft;

/// <summary>
/// A subassembly read from its file (plan 751) and made ready to hold: the entries of the branch (the root part first, then what hangs under it), with fresh ids that no other instance shares,
/// in the target building's frame. The stage numbers are the file's own, not renumbered.
/// </summary>
/// <param name="Entries">The root part first, then its descendants, in the draft's order.</param>
/// <param name="GroupMethods">The symmetry method of each symmetry group inside the branch, by the group id the entries carry.</param>
/// <param name="Name">The ship name of the file.</param>
/// <param name="Description">The description of the file.</param>
public sealed record SubassemblyBranch(
    IReadOnlyList<EditorAssemblyDraftEntry> Entries,
    IReadOnlyDictionary<string, EditorSymmetryMethod> GroupMethods,
    string Name,
    string Description)
{
    /// <summary>The root part's name.</summary>
    public string RootPartName => Entries[0].PartName;
}

/// <summary>
/// Subassemblies of the vessel editor (plan 751): a part and everything attached beneath it, saved under a name as an ordinary <c>.craft</c> file (docs/01 section 12.6.2.5: same <c>PART</c> nodes, the
/// first part is the root, stage numbers and <c>pos</c> as they were in the source craft) and put on a craft again as one held part. This is the pure side: extracting a branch from a draft, reading a file into
/// a branch with fresh ids, and carrying what a plain re-attach does not (stages, flips, kept modules, group methods) onto the entries a commit made. Files and folders are <see cref="SubassemblyLibrary"/>'s.
/// </summary>
public static class EditorSubassembly
{
    /// <summary>The <c>vesselType</c> a subassembly file carries (the original's).</summary>
    public const string VesselType = "Debris";

    private static int _instanceCounter;

    /// <summary>
    /// The craft document of the branch under <paramref name="entryId"/>: only that side of a symmetry set, stage numbers and poses as they are
    /// (<see cref="EditorAssemblyDraft.ExtractBranch"/>). Throws for an unknown entry id.
    /// </summary>
    public static CraftDocument Extract(EditorAssemblyDraft draft, string entryId, PartCatalogue catalogue, string name, string description)
    {
        Guard.ThrowIfNull(draft);
        if (!draft.TryGetEntry(entryId, out _))
            throw new ArgumentException($"No entry with id '{entryId}'.", nameof(entryId));
        var branch = draft.ExtractBranch(entryId);
        return EditorAssemblyDraftCraftWriter.Write(branch, catalogue, name, EncodeDescription(description), EditorCraftFiles.TypeOf(draft.Facility), VesselType);
    }

    /// <summary>The line break of a description in a craft file (the original's <c>¨</c>: a header value is one line).</summary>
    public const char LineBreakGlyph = '¨';

    /// <summary>A description as one header line: line breaks become <see cref="LineBreakGlyph"/>.</summary>
    public static string EncodeDescription(string? description) =>
        (description ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\n', LineBreakGlyph);

    /// <summary>A description read from a header line: <see cref="LineBreakGlyph"/> becomes a line break.</summary>
    public static string DecodeDescription(string? description) => (description ?? "").Replace(LineBreakGlyph, '\n');

    /// <summary>The number of parts a branch under <paramref name="entryId"/> would save (the lines that reach outside it are left out).</summary>
    public static int PartCount(EditorAssemblyDraft draft, string entryId) => draft.ExtractBranch(entryId).Entries.Count;

    /// <summary>
    /// Reads a subassembly file into a branch. Null with <paramref name="problem"/> when the file does not read, or when a part of it is not in the catalogue
    /// (a subassembly with a missing part cannot be attached; <paramref name="problem"/> is the notice). A file saved in either building (its <c>type</c>) is the same rigid assembly in both
    /// (see <see cref="FromDraft"/>); a file of no building (<c>None</c>, the install's) is read as the assembly building's.
    /// </summary>
    public static SubassemblyBranch? Instantiate(string path, PartCatalogue catalogue, out string problem)
    {
        problem = "";
        var draft = EditorCraftFiles.Load(path, catalogue, out _, out var error);
        if (draft is null)
        {
            problem = error;
            return null;
        }
        if (draft.Entries.Count == 0)
        {
            problem = "The subassembly holds no parts.";
            return null;
        }
        var parsed = Periapsis.Data.Config.ConfigParser.ParseFile(path);
        var document = parsed.File is null ? null : CraftDocument.Parse(parsed.File);
        return FromDraft(draft, document?.Ship ?? Path.GetFileNameWithoutExtension(path), DecodeDescription(document?.Description));
    }

    /// <summary>
    /// The branch of a loaded draft, with fresh entry and group ids (an instance never shares one with another). The poses stay in the draft frame they were saved in: both buildings build a stack along the draft's
    /// +Y (the hangar's presentation root only lays it down), so a branch is a rigid assembly of the same shape in either, and it is the root part's nodes that decide how it stands where it attaches. Carrying
    /// the poses through the world frame instead stood a stage saved in the assembly building upright in the hangar, across the stack axis, where no node of the craft mates with it.
    /// </summary>
    public static SubassemblyBranch FromDraft(EditorAssemblyDraft source, string name, string description)
    {
        var prefix = "sub" + Interlocked.Increment(ref _instanceCounter).ToString(CultureInfo.InvariantCulture) + ":";

        var entries = new List<EditorAssemblyDraftEntry>(source.Entries.Count);
        var methods = new Dictionary<string, EditorSymmetryMethod>(StringComparer.Ordinal);
        foreach (var e in source.Entries)
        {
            var group = e.SymmetryGroupId is { Length: > 0 } g ? prefix + g : null;
            if (e.SymmetryGroupId is { Length: > 0 } og && group is not null && source.TryGetGroupSymmetryMethod(og, out var method))
                methods[group] = method;
            entries.Add(e with
            {
                EntryId = prefix + e.EntryId,
                ParentEntryId = e.ParentEntryId is { } p ? prefix + p : null,
                FuelLineTargetEntryId = e.FuelLineTargetEntryId is { } f ? prefix + f : null,
                StrutTargetEntryId = e.StrutTargetEntryId is { } s ? prefix + s : null,
                SymmetryGroupId = group,
            });
        }
        return new SubassemblyBranch(entries, methods, name, description);
    }

    /// <summary>
    /// Carries what a plain re-attach of a held branch does not onto the entries a commit made (plan 751). <paramref name="entryMaps"/> is <see cref="EditorCommitResult.EntryMaps"/>: for each landed copy, the
    /// branch's entry id to the new one. Stage numbers merge into the craft's same-numbered stages (the original's rule: a subassembly can sit anywhere in the stack, so it is not stacked on top): stages
    /// beyond the craft's last are added, and the empty ones a gap between would leave are closed. Descendants keep the flip of a Radial twin and the modules this build does not implement; a symmetry set
    /// inside the branch keeps its method. The root keeps what the commit gave it (its flip is the copy's own).
    /// </summary>
    public static void ApplyCarried(EditorAssemblyDraft draft, SubassemblyBranch branch, IReadOnlyList<IReadOnlyDictionary<string, string>>? entryMaps)
    {
        Guard.ThrowIfNull(draft);
        Guard.ThrowIfNull(branch);
        if (entryMaps is null)
            return;
        var stagesBefore = draft.StageCount;
        var stagedAny = false;
        foreach (var map in entryMaps)
        {
            for (var i = 0; i < branch.Entries.Count; i++)
            {
                var old = branch.Entries[i];
                if (!map.TryGetValue(old.EntryId, out var id) || !draft.TryGetEntry(id, out var placed))
                    continue;
                if (old.Stage is int stage && stage >= 0)
                {
                    while (draft.StageCount <= stage)
                        draft.AddStage();
                    draft.AssignStage(id, stage);
                    stagedAny = true;
                }
                if (i > 0 && old.MirrorAxis >= 0 && placed.MirrorAxis < 0)
                    draft.SetMirrorAxis(id, old.MirrorAxis);
                if (old.KeptModules is { Count: > 0 } kept)
                    draft.SetKeptModules(id, kept);
                if (i > 0 && old.SymmetryGroupId is { } oldGroup && placed.SymmetryGroupId is { } newGroup && branch.GroupMethods.TryGetValue(oldGroup, out var method))
                    draft.SetGroupMethod(newGroup, method);
            }
        }
        if (stagedAny)
            draft.RemoveEmptyStagesFrom(stagesBefore);
    }

    /// <summary>
    /// The parts of a branch the part catalogue does not hold, or the first part not yet unlocked by <paramref name="isUnlocked"/> (a career): the reason a subassembly cannot be attached, or null when it can.
    /// The message for a locked part is the one <paramref name="lockedMessage"/> gives for that part.
    /// </summary>
    public static string? BlockedReason(SubassemblyBranch branch, Func<string, bool>? isUnlocked, Func<string, string>? lockedMessage)
    {
        if (isUnlocked is null)
            return null;
        foreach (var e in branch.Entries)
        {
            if (!isUnlocked(e.PartName))
                return lockedMessage is null ? $"{e.PartName} is not unlocked yet." : lockedMessage(e.PartName);
        }
        return null;
    }

    /// <summary>The dry mass (tonnes) and cost (funds) of the parts a branch is made of, from the catalogue: a tile's one-line summary. A part the catalogue does not hold counts for nothing.</summary>
    public static (double MassTonnes, double Cost) Totals(IEnumerable<string> partNames, PartCatalogue catalogue)
    {
        double mass = 0, cost = 0;
        foreach (var name in partNames)
        {
            if (catalogue.TryGet(name, out var def) && def is not null)
            {
                mass += def.MassTonnes ?? 0.0;
                cost += def.Cost ?? 0.0;
            }
        }
        return (mass, cost);
    }
}
