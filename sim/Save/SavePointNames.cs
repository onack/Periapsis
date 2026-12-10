// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Periapsis.Sim.Save;

/// <summary>
/// Plan 532: turns what the player typed in the pause menu's "Save as" box into a save point name that is safe as a file name
/// (<c>&lt;name&gt;.sfs</c> in the game's folder). Pure, so it is tested without a window.
/// </summary>
public static class SavePointNames
{
    /// <summary>The longest name kept, in characters.</summary>
    public const int MaxLength = 48;

    /// <summary>
    /// The characters a Windows file name cannot hold (the set <c>Path.GetInvalidFileNameChars</c> gives on Windows, written out so it does not depend on the
    /// OS): a save made on Linux or macOS opens on Windows, and a name means the same file on every platform. The control characters are caught by
    /// <see cref="char.IsControl(char)"/>.
    /// </summary>
    private const string InvalidNameChars = "\"<>|:*?";

    private static readonly string[] DeviceNames =
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// The safe name for <paramref name="typed"/>: path separators and characters a file name cannot hold become an underscore, runs of white space one space, ends
    /// trimmed of spaces and dots, the length capped, and a Windows device name (CON, NUL, ...) gets an underscore in front. Empty when nothing usable is left.
    /// </summary>
    public static string Sanitize(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed))
            return "";
        var sb = new StringBuilder();
        var lastSpace = false;
        foreach (var ch in typed!.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace)
                    sb.Append(' ');
                lastSpace = true;
                continue;
            }
            lastSpace = false;
            sb.Append(char.IsControl(ch) || ch == '/' || ch == '\\' || InvalidNameChars.Contains(ch) ? '_' : ch);
        }
        var name = sb.ToString();
        if (name.Length > MaxLength)
            name = name.Substring(0, MaxLength);
        name = name.Trim(' ', '.');
        if (name.Length == 0 || name.All(c => c == '_'))
            return "";
        var stem = name.Split('.')[0].Trim();
        if (DeviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase))
            name = "_" + name;
        return name;
    }

    /// <summary>True when <paramref name="name"/> is one the game writes itself (the autosave and the quicksave), so a named save may not take it.</summary>
    public static bool IsReserved(string name) => GameFolder.IsReservedName(name);

    /// <summary>The path of the save point's <c>.sfs</c> in a game.</summary>
    public static string SfsPath(GameFolder folder, string slug, string name) => Path.Combine(folder.GameDirectoryPath(slug), name + ".sfs");

    /// <summary>True when the game already has a save point of this name (a named save over it asks first).</summary>
    public static bool Exists(GameFolder folder, string slug, string name) => File.Exists(SfsPath(folder, slug, name));
}
