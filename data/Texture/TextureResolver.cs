// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Texture;

/// <summary>
/// Stem-based texture reference resolution (docs/03 §3).
/// References stored in model files are stems with an advisory extension that is usually wrong.
/// </summary>
public static class TextureResolver
{
    /// <summary>Search order for extension substitution (docs/03 §3.1).</summary>
    public static readonly string[] FallbackExtensions = [".dds", ".png", ".tga", ".mbm"];

    /// <summary>
    /// Resolve a model texture reference against files in <paramref name="directory"/>.
    /// </summary>
    /// <param name="directory">Directory containing the model (and sibling textures).</param>
    /// <param name="reference">Reference string as stored (often a fossil extension).</param>
    /// <returns>Resolved path and how it was found, or unresolved.</returns>
    public static TextureResolveResult Resolve(string directory, string reference)
    {
        Guard.ThrowIfNullOrEmpty(directory);
        Guard.ThrowIfNull(reference);

        if (string.IsNullOrWhiteSpace(reference))
            return TextureResolveResult.Unresolved(reference);

        // Normalise path separators in the reference (models use forward slashes).
        var normalised = reference.Replace('\\', '/');
        var literalPath = Path.Combine(directory, normalised.Replace('/', Path.DirectorySeparatorChar));

        if (File.Exists(literalPath))
            return TextureResolveResult.Literal(reference, Path.GetFullPath(literalPath));

        var fileName = Path.GetFileName(normalised);
        var relativeDir = Path.GetDirectoryName(normalised.Replace('/', Path.DirectorySeparatorChar));
        var searchDir = string.IsNullOrEmpty(relativeDir)
            ? directory
            : Path.Combine(directory, relativeDir);

        if (!Directory.Exists(searchDir))
            return TextureResolveResult.Unresolved(reference);

        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrEmpty(stem))
            return TextureResolveResult.Unresolved(reference);

        List<string>? sameStem = null;
        foreach (var ext in FallbackExtensions)
        {
            var candidate = Path.Combine(searchDir, stem + ext);
            if (File.Exists(candidate))
                return TextureResolveResult.ExtensionSubstituted(reference, Path.GetFullPath(candidate), ext);
            // Windows matches the file name and extension whatever their case (shared.DDS for shared.dds); Linux does not, so the listing decides.
            sameStem ??= FilesWithStem(searchDir, stem);
            if (sameStem.FirstOrDefault(f => string.Equals(Path.GetExtension(f), ext, StringComparison.OrdinalIgnoreCase)) is { } found)
                return TextureResolveResult.ExtensionSubstituted(reference, Path.GetFullPath(found), ext);
        }

        return TextureResolveResult.Unresolved(reference);
    }

    /// <summary>
    /// The files in <paramref name="directory"/> whose name without its extension is <paramref name="stem"/> (case ignored, as on Windows), in ordinal order so a
    /// pick is the same on every platform and every run.
    /// </summary>
    private static List<string> FilesWithStem(string directory, string stem)
    {
        if (!Directory.Exists(directory))
            return new List<string>();
        return Directory.EnumerateFiles(directory)
            .Where(f => string.Equals(Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// List all candidate extensions present for (directory, stem), for ambiguity logging (docs/03 §3.2).
    /// </summary>
    public static IReadOnlyList<string> ListCandidateExtensions(string directory, string stem)
    {
        Guard.ThrowIfNullOrEmpty(directory);
        Guard.ThrowIfNullOrEmpty(stem);

        var found = new List<string>();
        var sameStem = FilesWithStem(directory, stem);
        foreach (var ext in FallbackExtensions)
        {
            if (File.Exists(Path.Combine(directory, stem + ext))
                || sameStem.Any(f => string.Equals(Path.GetExtension(f), ext, StringComparison.OrdinalIgnoreCase)))
                found.Add(ext);
        }

        return found;
    }
}

/// <summary>How a texture reference was resolved.</summary>
public enum TextureResolveKind
{
    Unresolved = 0,
    Literal = 1,
    ExtensionSubstituted = 2,
}

/// <summary>Outcome of <see cref="TextureResolver.Resolve"/>.</summary>
public sealed class TextureResolveResult
{
    private TextureResolveResult(
        TextureResolveKind kind,
        string reference,
        string? resolvedPath,
        string? substitutedExtension)
    {
        Kind = kind;
        Reference = reference;
        ResolvedPath = resolvedPath;
        SubstitutedExtension = substitutedExtension;
    }

    public TextureResolveKind Kind { get; }
    public string Reference { get; }
    public string? ResolvedPath { get; }
    public string? SubstitutedExtension { get; }
    public bool Success => Kind != TextureResolveKind.Unresolved;

    public static TextureResolveResult Literal(string reference, string path) =>
        new(TextureResolveKind.Literal, reference, path, null);

    public static TextureResolveResult ExtensionSubstituted(string reference, string path, string ext) =>
        new(TextureResolveKind.ExtensionSubstituted, reference, path, ext);

    public static TextureResolveResult Unresolved(string reference) =>
        new(TextureResolveKind.Unresolved, reference, null, null);
}
