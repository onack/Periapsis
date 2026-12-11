// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Craft;

/// <summary>One subassembly of the library (plan 751), as the parts list shows it.</summary>
/// <param name="Name">The ship name (the file name when the file names none).</param>
/// <param name="Description">The description.</param>
/// <param name="PartCount">How many parts the file holds.</param>
/// <param name="Path">The craft file.</param>
/// <param name="PicturePath">Where its picture is (the file may not exist).</param>
/// <param name="SourceBuilding">The <c>type</c> header (VAB, SPH, or what the file says), or null.</param>
/// <param name="MassTonnes">The dry mass of its parts from the catalogue, tonnes.</param>
/// <param name="Cost">The cost of its parts from the catalogue.</param>
/// <param name="Problem">Why it cannot be attached (a part the catalogue lacks, a file that does not read), or null.</param>
/// <param name="PartNames">The part names of the file (a career game checks them against what is unlocked).</param>
/// <param name="MissingParts">Plan 2293: the parts of the file the install does not hold (the list marks the tile with them), empty when all exist.</param>
public sealed record SubassemblyInfo(
    string Name, string Description, int PartCount, string Path, string PicturePath, string? SourceBuilding, double MassTonnes, double Cost, string? Problem,
    IReadOnlyList<string>? PartNames = null, IReadOnlyList<string>? MissingParts = null);

/// <summary>
/// The subassembly files of a game (plan 751): <c>&lt;game&gt;/Subassemblies/&lt;name&gt;.craft</c>, the original's own place beside <c>Ships</c>, one list for both buildings (owner decision). A picture sits at
/// <c>Subassemblies/@thumbs/&lt;name&gt;.png</c>. Which folder is the head's to say; every function takes it.
/// </summary>
public static class SubassemblyLibrary
{
    /// <summary>The folder name under a game's save folder.</summary>
    public const string FolderName = "Subassemblies";

    /// <summary>The folder under the subassembly folder that holds the pictures.</summary>
    public const string PictureFolderName = "@thumbs";

    /// <summary>The subassembly folder of a game's save folder.</summary>
    public static string FolderOf(string gameDirectory) => System.IO.Path.Combine(gameDirectory, FolderName);

    /// <summary>The file a name is saved as: <c>&lt;folder&gt;/&lt;sanitised name&gt;.craft</c>.</summary>
    public static string PathFor(string folder, string name) => System.IO.Path.Combine(folder, EditorCraftFiles.SanitiseFileName(name) + ".craft");

    /// <summary>The picture of a subassembly file: <c>&lt;folder&gt;/@thumbs/&lt;file name&gt;.png</c>.</summary>
    public static string PicturePathFor(string craftPath)
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(craftPath)) ?? "";
        return System.IO.Path.Combine(folder, PictureFolderName, System.IO.Path.GetFileNameWithoutExtension(craftPath) + ".png");
    }

    /// <summary>True when a subassembly of this name is already saved (the editor asks before it overwrites).</summary>
    public static bool Exists(string folder, string name) => File.Exists(PathFor(folder, name));

    /// <summary>
    /// Every subassembly in <paramref name="folder"/>, by name. A file that does not read is listed with its problem; one with a part the catalogue lacks is listed with the notice. An absent folder is an empty list.
    /// </summary>
    public static IReadOnlyList<SubassemblyInfo> List(string folder, PartCatalogue catalogue)
    {
        var result = new List<SubassemblyInfo>();
        if (!Directory.Exists(folder))
            return result;
        foreach (var path in Directory.EnumerateFiles(folder, "*.craft", SearchOption.TopDirectoryOnly).Where(p => !EditorLooseParts.IsSidecar(p)))
        {
            var fallbackName = System.IO.Path.GetFileNameWithoutExtension(path);
            var picture = PicturePathFor(path);
            var parsed = ConfigParser.ParseFile(path);
            if (!parsed.Success || parsed.File is null)
            {
                result.Add(new SubassemblyInfo(fallbackName, "", 0, path, picture, null, 0, 0, "The file does not read."));
                continue;
            }
            var document = CraftDocument.Parse(parsed.File);
            var names = new List<string>(document.Parts.Count);
            foreach (var part in document.Parts)
                names.Add(part.GetPartName());
            // Plan 2286: a subassembly with a part that is not installed cannot be attached; the list says which parts.
            var missing = CraftMissingParts.NamesMissing(document, catalogue);
            var (mass, cost) = EditorSubassembly.Totals(names, catalogue);
            result.Add(new SubassemblyInfo(
                string.IsNullOrWhiteSpace(document.Ship) ? fallbackName : document.Ship!, EditorSubassembly.DecodeDescription(document.Description), document.Parts.Count, path, picture, document.Type, mass, cost,
                document.Parts.Count == 0 ? "The subassembly holds no parts." : missing.Count > 0 ? Periapsis.Data.Localization.OwnText.Get("#PERI_craft_missing_parts_x", string.Join(", ", missing)) : null, names, missing));
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>Saves the branch under <paramref name="entryId"/> as <paramref name="name"/> in <paramref name="folder"/> (replacing a file of that name), creating the folder. Returns the file.</summary>
    public static string Save(EditorAssemblyDraft draft, string entryId, PartCatalogue catalogue, string name, string description, string folder)
    {
        var document = EditorSubassembly.Extract(draft, entryId, catalogue, name, description);
        Directory.CreateDirectory(folder);
        var path = PathFor(folder, name);
        ConfigWriter.WriteFile(document.ToConfigFile(), path);
        return path;
    }

    /// <summary>Deletes the file and its picture, and nothing else. False when the file was not there.</summary>
    public static bool Delete(string craftPath)
    {
        var picture = PicturePathFor(craftPath);
        if (File.Exists(picture))
            File.Delete(picture);
        if (!File.Exists(craftPath))
            return false;
        File.Delete(craftPath);
        return true;
    }
}
