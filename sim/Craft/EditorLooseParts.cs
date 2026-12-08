// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Craft;

/// <summary>
/// The editor's loose parts (plan 1716): the entries not connected to the root, drawn see-through in the building. A craft file holds only the craft (a parentless
/// part makes it fail to load), so each loose part and everything hanging under it is written as a craft file of its own, the way a subassembly is (poses, stages,
/// settings and symmetry sets as they stand). The group of texts travels with the launch record (<see cref="Save.RevertRecord.LooseCraftTexts"/>), and a revert to the
/// building reads them back at their own poses.
/// </summary>
public static class EditorLooseParts
{
    /// <summary>The file name suffix of a loose-parts sidecar: <c>&lt;craft&gt;.loose.craft</c> beside the craft file it belongs to (plan 2189).</summary>
    public const string SidecarSuffix = ".loose.craft";

    /// <summary>The top-level node a sidecar wraps each loose group in: one per loose part and what hangs under it, each holding a craft's elements.</summary>
    public const string SidecarGroupNode = "LOOSE";

    /// <summary>One craft text per loose part (the free entry and what hangs under it), in draft order. Empty when every part is connected to the root.</summary>
    public static IReadOnlyList<string> WriteGroups(EditorAssemblyDraft draft, PartCatalogue catalogue) =>
        GroupFiles(draft, catalogue).Select(ConfigWriter.WriteToString).ToList();

    /// <summary>True for a loose-parts sidecar (<c>*.loose.craft</c>): never a craft of its own, so a craft list leaves it out (plan 2189).</summary>
    public static bool IsSidecar(string? path) =>
        path is not null && Path.GetFileName(path).EndsWith(SidecarSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The sidecar that belongs to a craft file: the same folder, the craft's file name without <c>.craft</c>, plus <c>.loose.craft</c>.</summary>
    public static string SidecarPathFor(string craftPath)
    {
        var directory = Path.GetDirectoryName(craftPath) ?? "";
        return Path.Combine(directory, Path.GetFileNameWithoutExtension(craftPath) + SidecarSuffix);
    }

    /// <summary>
    /// Writes the draft's loose parts as the sidecar of <paramref name="craftPath"/> (plan 2189), or deletes that sidecar when no part is loose, so a craft written
    /// after its loose parts were removed does not bring them back. The craft file itself is not changed.
    /// </summary>
    public static void WriteSidecar(EditorAssemblyDraft draft, PartCatalogue catalogue, string craftPath)
    {
        Guard.ThrowIfNull(draft);
        Guard.ThrowIfNull(catalogue);
        var path = SidecarPathFor(craftPath);
        var groups = GroupFiles(draft, catalogue);
        if (groups.Count == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }
        var file = new ConfigFile(groups.Select(g => (ConfigElement)new ConfigNode(SidecarGroupNode, g.Elements)));
        ConfigWriter.WriteFile(file, path);
    }

    /// <summary>
    /// Puts back the loose parts saved beside <paramref name="craftPath"/> (plan 2189) as free entries of <paramref name="draft"/>. Returns the number restored (0 when there
    /// is no sidecar); <paramref name="problems"/> names what did not come back.
    /// </summary>
    public static int RestoreSidecar(EditorAssemblyDraft draft, PartCatalogue catalogue, string craftPath, out IReadOnlyList<string> problems)
    {
        Guard.ThrowIfNull(draft);
        Guard.ThrowIfNull(catalogue);
        var path = SidecarPathFor(craftPath);
        problems = Array.Empty<string>();
        if (!File.Exists(path))
            return 0;
        var parsed = ConfigParser.ParseFile(path);
        if (!parsed.Success || parsed.File is null)
        {
            problems = new[] { "The loose parts file does not parse; the loose parts are not restored." };
            return 0;
        }
        var texts = parsed.File.Nodes
            .Where(n => string.Equals(n.Name, SidecarGroupNode, StringComparison.Ordinal))
            .Select(n => ConfigWriter.WriteToString(new ConfigFile(n.Children)))
            .ToList();
        return Restore(draft, catalogue, texts, out problems);
    }

    /// <summary>The loose groups of a draft as craft files (one per loose part and what hangs under it), in draft order.</summary>
    private static List<ConfigFile> GroupFiles(EditorAssemblyDraft draft, PartCatalogue catalogue)
    {
        Guard.ThrowIfNull(draft);
        Guard.ThrowIfNull(catalogue);
        var files = new List<ConfigFile>();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in draft.Entries)
        {
            if (draft.IsConnectedToRoot(entry.EntryId) || covered.Contains(entry.EntryId))
                continue;
            var top = TopOf(draft, entry.EntryId);
            foreach (var member in draft.GetSubtree(top))
                covered.Add(member.EntryId);
            var branch = draft.ExtractBranch(top);
            files.Add(EditorAssemblyDraftCraftWriter.Write(branch, catalogue, EditorCraftFiles.LaunchShipName, "", EditorCraftFiles.TypeOf(draft.Facility)).ToConfigFile());
        }
        return files;
    }

    /// <summary>
    /// Puts the loose parts of <paramref name="texts"/> back into <paramref name="draft"/> as free entries at their saved poses (fresh ids, stages and symmetry sets kept).
    /// Returns the number of parts restored; <paramref name="problems"/> names what did not come back (a text that does not read, a part the catalogue does not hold).
    /// </summary>
    public static int Restore(EditorAssemblyDraft draft, PartCatalogue catalogue, IReadOnlyList<string>? texts, out IReadOnlyList<string> problems)
    {
        Guard.ThrowIfNull(draft);
        Guard.ThrowIfNull(catalogue);
        var found = new List<string>();
        problems = found;
        if (texts is null || texts.Count == 0)
            return 0;
        var restored = 0;
        foreach (var text in texts)
        {
            var parsed = ConfigParser.Parse(text);
            if (!parsed.Success || parsed.File is null)
            {
                found.Add("A loose part's file does not parse; the part is not restored.");
                continue;
            }
            var document = CraftDocument.Parse(parsed.File);
            if (EditorAssemblyDraftCraftLoader.Load(document, catalogue) is not EditorAssemblyDraftCraftLoader.LoadResult.Success success)
            {
                found.Add("A loose part's file does not load; the part is not restored.");
                continue;
            }
            if (success.Missing is { Any: true } missing)
                found.Add(missing.Notice);
            if (success.Draft.Entries.Count == 0)
            {
                found.Add("A loose part's file holds no part; it is not restored.");
                continue;
            }
            var branch = EditorSubassembly.FromDraft(success.Draft, document.Ship ?? "", "");
            draft.RestoreEntries(branch.Entries);
            foreach (var (group, method) in branch.GroupMethods)
                draft.SetGroupMethod(group, method);
            var highest = branch.Entries.Max(e => e.Stage ?? -1);
            while (draft.StageCount <= highest)
                draft.AddStage();
            restored += branch.Entries.Count;
        }
        return restored;
    }

    /// <summary>The free entry a loose part hangs from: its parents walked up to the one with no parent (cycle-guarded).</summary>
    private static string TopOf(EditorAssemblyDraft draft, string entryId)
    {
        var current = entryId;
        var visited = new HashSet<string>(StringComparer.Ordinal) { current };
        while (draft.TryGetEntry(current, out var entry) && entry.ParentEntryId is { } parent && visited.Add(parent))
            current = parent;
        return current;
    }
}
