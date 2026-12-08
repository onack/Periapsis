// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Reading and writing the editor's craft files (plan 274): the file name a ship name becomes, the save into a building's folder, the launch file and the load
/// into a draft. The writer and loader are <see cref="EditorAssemblyDraftCraftWriter"/> and <see cref="EditorAssemblyDraftCraftLoader"/>; this is the part
/// around them that every head repeats. Which folder is the head's to say (the active game's <c>Ships/&lt;facility&gt;</c> and <c>Editor</c> folders).
/// </summary>
public static class EditorCraftFiles
{
    /// <summary>The ship name given to the file a launch writes.</summary>
    public const string LaunchShipName = "Launch Vehicle";

    /// <summary>The placeholder the editor shows for a craft nobody named.</summary>
    public const string UntitledShipName = "Untitled Ship";

    /// <summary>The name a new (cleared) craft starts with, as in the original (plan 1180). <see cref="IsUntitled"/> treats it as unnamed.</summary>
    public const string DefaultNewCraftName = "Untitled Space Craft";

    /// <summary>True when a save must be refused for this name (plan 563): empty, blank, or still a placeholder.</summary>
    public static bool IsUntitled(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return true;
        var trimmed = name.Trim();
        return string.Equals(trimmed, UntitledShipName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Untitled Space Craft", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Plan 1483: true when a click into the name field clears it: it holds exactly the default name of a new craft (any other name is kept and the click only places the caret).</summary>
    public static bool ClearsOnClick(string? text) =>
        text is not null && string.Equals(text.Trim(), DefaultNewCraftName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Plan 1483: the name the field holds after focus leaves it. Typing and keeping something (or Enter) keeps the current text; leaving without typing, or with nothing left in the field,
    /// puts back the name it had when it was entered.
    /// </summary>
    public static string NameAfterLeaving(string previous, string current, bool typed) =>
        typed && !string.IsNullOrWhiteSpace(current) ? current : previous;

    /// <summary>The file a launch writes into the game's editor folder.</summary>
    public const string LaunchFileName = "launch.craft";

    /// <summary>The craft's <c>type</c> value of a building.</summary>
    public static string TypeOf(EditorFacility facility) => facility == EditorFacility.SPH ? "SPH" : "VAB";

    /// <summary>
    /// Plan 1180/1270: whether a Save to <paramref name="target"/> asks before overwriting: the file exists and it is not the file this craft was loaded from or last saved as
    /// (<paramref name="savedPath"/>; null after Clear or for a craft never saved).
    /// </summary>
    public static bool SaveNeedsOverwriteConfirm(string? target, string? savedPath)
    {
        if (target is null || !File.Exists(target))
            return false;
        return savedPath is null || !string.Equals(Path.GetFullPath(target), Path.GetFullPath(savedPath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Strips characters that are invalid in file names or could escape the craft folder (path separators, dots), collapses runs to one underscore and trims
    /// them. <c>untitled</c> when nothing is left.
    /// </summary>
    public static string SanitiseFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "untitled";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = new char[name.Length];
        var length = 0;
        foreach (var c in name)
        {
            if (c == '/' || c == '\\' || c == '.' || Array.IndexOf(invalid, c) >= 0)
            {
                if (length > 0 && chars[length - 1] != '_')
                    chars[length++] = '_';
            }
            else
            {
                chars[length++] = c;
            }
        }
        var result = new string(chars, 0, length).Trim().Trim('_');
        return string.IsNullOrEmpty(result) ? "untitled" : result;
    }

    /// <summary>
    /// Saves the draft as <c>&lt;directory&gt;/&lt;sanitised name&gt;.craft</c> through the shared writer, creating the folder. Returns the path.
    /// </summary>
    public static string Save(EditorAssemblyDraft draft, PartCatalogue catalogue, string shipName, string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, SanitiseFileName(shipName) + ".craft");
        var document = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, shipName, "", TypeOf(draft.Facility));
        ConfigWriter.WriteFile(document.ToConfigFile(), path);
        EditorLooseParts.WriteSidecar(draft, catalogue, path); // plan 2189: the loose parts go beside the craft
        return path;
    }

    /// <summary>
    /// Saves the draft to exactly <paramref name="path"/> (plan 393: a craft that came from a file, or a revert's craft that was saved under a name, is saved over its own file
    /// whatever the file is called), creating the folder. Returns the path.
    /// </summary>
    public static string SaveTo(EditorAssemblyDraft draft, PartCatalogue catalogue, string shipName, string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var document = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, shipName, "", TypeOf(draft.Facility));
        ConfigWriter.WriteFile(document.ToConfigFile(), path);
        EditorLooseParts.WriteSidecar(draft, catalogue, path); // plan 2189: the loose parts go beside the craft
        return path;
    }

    /// <summary>True for a file the editor itself writes for its own bookkeeping (the launch file, an autosave, a revert's copy): a craft in one of these has no saved file of its own.</summary>
    public static bool IsBookkeepingFile(string? path)
    {
        var name = Path.GetFileName(path ?? "");
        return string.Equals(name, LaunchFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, RevertFileName, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("autosave-", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Writes the draft as the launch file of <paramref name="editorDirectory"/> (a game's editor folder). Returns the path. Plan 777: the file carries the craft's own name (<paramref name="shipName"/>, the one typed
    /// or saved in the editor), because the launched vessel is called by it, as in the original; a craft nobody named keeps <see cref="LaunchShipName"/>.
    /// </summary>
    public static string WriteLaunch(EditorAssemblyDraft draft, PartCatalogue catalogue, string editorDirectory, string? shipName = null)
    {
        Directory.CreateDirectory(editorDirectory);
        var path = Path.Combine(editorDirectory, LaunchFileName);
        var document = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, IsUntitled(shipName) ? LaunchShipName : shipName!.Trim());
        ConfigWriter.WriteFile(document.ToConfigFile(), path);
        return path;
    }

    /// <summary>The name of an autosave file: <c>autosave-&lt;VAB|SPH&gt;.craft</c>, one per building (plan 309; the Unity editor's rule since plan 060).</summary>
    public static string AutosaveFileName(EditorFacility facility) => "autosave-" + TypeOf(facility) + ".craft";

    /// <summary>Where a building's autosave is: in the game's editor folder (<paramref name="editorDirectory"/>), never in a <c>Ships</c> list.</summary>
    public static string AutosavePath(string editorDirectory, EditorFacility facility) =>
        Path.Combine(editorDirectory, AutosaveFileName(facility));

    /// <summary>
    /// Writes the draft as the building's autosave. The file carries the craft's own name (<paramref name="shipName"/>) and description, so the craft comes back under them; a craft nobody named
    /// keeps <see cref="LaunchShipName"/>. Returns the path.
    /// </summary>
    public static string WriteAutosave(EditorAssemblyDraft draft, PartCatalogue catalogue, string editorDirectory, string? shipName = null, string description = "")
    {
        Directory.CreateDirectory(editorDirectory);
        var path = AutosavePath(editorDirectory, draft.Facility);
        var document = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, IsUntitled(shipName) ? LaunchShipName : shipName!.Trim(), description);
        ConfigWriter.WriteFile(document.ToConfigFile(), path);
        EditorLooseParts.WriteSidecar(draft, catalogue, path); // plan 2189: the loose parts go beside the autosave too
        return path;
    }

    /// <summary>Mirrors a written launch file to the building's autosave, so returning to the building restores the craft just flown. Returns the autosave path.</summary>
    public static string CopyLaunchToAutosave(string launchPath, string editorDirectory, EditorFacility facility)
    {
        Directory.CreateDirectory(editorDirectory);
        var path = AutosavePath(editorDirectory, facility);
        File.Copy(launchPath, path, overwrite: true);
        return path;
    }

    /// <summary>Loads the building's autosave from the game's editor folder; null (with <paramref name="error"/> empty) when there is none.</summary>
    public static EditorAssemblyDraft? LoadAutosave(string editorDirectory, EditorFacility facility, PartCatalogue catalogue, out IReadOnlyList<string> warnings, out string error)
    {
        var path = AutosavePath(editorDirectory, facility);
        if (!File.Exists(path))
        {
            warnings = Array.Empty<string>();
            error = "";
            return null;
        }
        return Load(path, catalogue, out warnings, out error);
    }

    /// <summary>The name a restored craft file shows in the editor: the file's ship name when it is a real one, "" for a craft nobody named (the launch placeholder is not a name).</summary>
    public static string RestoredShipName(string text)
    {
        var name = ShipNameOf(text);
        return IsUntitled(name) || string.Equals(name!.Trim(), LaunchShipName, StringComparison.Ordinal) ? "" : name!.Trim();
    }

    /// <summary>
    /// Plan 804: the name the editor shows for a restored autosave. The file's own name when it is a real one; otherwise <paramref name="fallbackName"/> (the name the last launch was recorded
    /// under: an autosave written before plan 777 or 788 carries the "Launch Vehicle" placeholder and would restore blank), else "".
    /// </summary>
    public static string RestoredShipName(string text, string? fallbackName)
    {
        var own = RestoredShipName(text);
        if (own.Length > 0)
            return own;
        return string.IsNullOrWhiteSpace(fallbackName) || IsUntitled(fallbackName) || string.Equals(fallbackName.Trim(), LaunchShipName, StringComparison.Ordinal) ? "" : fallbackName.Trim();
    }

    /// <summary>The ship name in craft file text (plan 324: the craft a save kept for its revert), or null when it has none or does not parse.</summary>
    public static string? ShipNameOf(string text)
    {
        var parsed = ConfigParser.Parse(text);
        return parsed.Success && parsed.File is not null ? CraftDocument.Parse(parsed.File).Ship : null;
    }

    /// <summary>The file name <see cref="WriteRevertFile"/> writes.</summary>
    public const string RevertFileName = "revert.craft";

    /// <summary>The file a revert launches from and loads into the editor: <c>revert.craft</c> in <paramref name="directory"/>, holding <paramref name="craftText"/>. Returns the path.</summary>
    public static string WriteRevertFile(string craftText, string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, RevertFileName);
        File.WriteAllText(path, craftText);
        return path;
    }

    /// <summary>
    /// Loads a craft file into a new draft. On failure <paramref name="error"/> holds the parse diagnostics or the loader's problems, one per line.
    /// </summary>
    public static EditorAssemblyDraft? Load(string path, PartCatalogue catalogue, out IReadOnlyList<string> warnings, out string error) =>
        Load(path, catalogue, out warnings, out error, out _);

    /// <summary>
    /// As <see cref="Load(string, PartCatalogue, out IReadOnlyList{string}, out string)"/>, and says which parts of the file the catalogue does not hold (plan 663): they are left out of the draft,
    /// <paramref name="missing"/> names them, and the first of <paramref name="warnings"/> is the notice to show the player.
    /// </summary>
    public static EditorAssemblyDraft? Load(string path, PartCatalogue catalogue, out IReadOnlyList<string> warnings, out string error, out MissingPartsReport missing)
    {
        warnings = Array.Empty<string>();
        error = "";
        missing = MissingPartsReport.None;
        var parsed = ConfigParser.ParseFile(path);
        if (!parsed.Success || parsed.File is null)
        {
            error = "Failed to parse craft file:\n" + string.Join("\n", parsed.Diagnostics.Select(d => d.Message));
            return null;
        }
        switch (EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(parsed.File), catalogue))
        {
            case EditorAssemblyDraftCraftLoader.LoadResult.Success success:
                // Plan 2189: the loose parts saved beside the craft come back with it (their problems are warnings, the craft still loads).
                EditorLooseParts.RestoreSidecar(success.Draft, catalogue, path, out var looseProblems);
                warnings = looseProblems.Count == 0 ? success.Warnings : success.Warnings.Concat(looseProblems).ToList();
                missing = success.Missing ?? MissingPartsReport.None;
                return success.Draft;
            case EditorAssemblyDraftCraftLoader.LoadResult.Failure failure:
                error = string.Join("\n", failure.Problems);
                return null;
            default:
                error = "Unexpected load result.";
                return null;
        }
    }
}
