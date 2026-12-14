// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Sim.World;

/// <summary>
/// Plan 1617: what an external module provider's immediate-mode windows drew in its last GUI pass, engine-neutral (ADR-002), for a head to draw and
/// answer (<see cref="IExternalModuleProvider.GuiWindows"/>, <see cref="IExternalModuleProvider.GuiInput"/>). Pixels, origin top left, y down; an
/// element's rectangle is in its window's coordinates.
/// </summary>
/// <param name="Id">The window id the mod gave (unique per mod, not across mods: <see cref="Owner"/> tells them apart).</param>
/// <param name="Owner">The type that drew it.</param>
/// <param name="Screen">True for drawing outside any window (the whole screen is its frame).</param>
/// <param name="TitleStrip">Plan 2034: the height of the strip at the window's top the title is drawn in, px (the window style's top padding, at least 20). The
/// content of a layout window starts below it, so no element of a titled window starts above it.</param>
/// <param name="Look">Plan 2050: the window style's look (background, title colour), or null: the head draws its own frame.</param>
public sealed record ExternalGuiWindow(int Id, string Owner, bool Screen, double X, double Y, double Width, double Height, string Title, bool Draggable,
    IReadOnlyList<ExternalGuiElement> Elements, double TitleStrip = 20, ExternalGuiStyle? Look = null);

/// <summary>
/// Plan 2050: what a style paints (<see cref="ExternalGuiElement.Look"/>, <see cref="ExternalGuiWindow.Look"/>). Backgrounds are published textures' keys
/// (<see cref="ExternalTextures"/>), one per state in the order normal, hover, active, on; "" where the state paints nothing. Texts are each state's
/// text colour (RGBA 0 to 1). The border slices the background (texture pixels; all zero: the picture is stretched).
/// </summary>
public sealed record ExternalGuiStyle(IReadOnlyList<string> Backgrounds, IReadOnlyList<(double R, double G, double B, double A)> Texts,
    (int Left, int Right, int Top, int Bottom) Border)
{
    public const int Normal = 0, Hover = 1, Active = 2, On = 3;

    /// <summary>The state a control draws in (on, held over, hovered or normal): its background, or the normal one when that state has none.</summary>
    public int Pick(bool on, bool hovered, bool held)
    {
        var want = on ? On : hovered && held ? Active : hovered ? Hover : Normal;
        return Backgrounds[want].Length > 0 ? want : Normal;
    }
}

/// <summary>What an element is.</summary>
public enum ExternalGuiKind
{
    Label,
    Box,
    Button,
    Toggle,
    Slider,
    TextField,
    TextArea,
    Texture,
    ScrollView,
    Toolbar,
}

/// <summary>One drawn element of an <see cref="ExternalGuiWindow"/>.</summary>
public sealed record ExternalGuiElement
{
    public ExternalGuiKind Kind { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public string Text { get; init; } = "";
    /// <summary>A toggle's state (0/1), a slider's value, a toolbar's selection.</summary>
    public double Value { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public bool Vertical { get; init; }
    /// <summary>The key to answer the control by (<see cref="ExternalGuiInput.Key"/>); empty for a label, box or texture.</summary>
    public string Key { get; init; } = "";
    public string Style { get; init; } = "";
    public int FontSize { get; init; }
    public bool Bold { get; init; }
    /// <summary>0 to 8: upper/middle/lower by left/centre/right.</summary>
    public int Alignment { get; init; }
    public (double R, double G, double B, double A) Tint { get; init; } = (1, 1, 1, 1);
    public bool Enabled { get; init; } = true;
    /// <summary>A texture's database name and the drawn part of it (UV, origin bottom left).</summary>
    public string TextureName { get; init; } = "";
    public (double U, double V, double Width, double Height) Uv { get; init; } = (0, 0, 1, 1);
    /// <summary>The scroll view (index in the window's elements) that clips this element, or -1.</summary>
    public int ClipIndex { get; init; } = -1;
    public double ContentWidth { get; init; }
    public double ContentHeight { get; init; }
    public double ScrollX { get; init; }
    public double ScrollY { get; init; }
    public IReadOnlyList<string> Choices { get; init; } = Array.Empty<string>();
    public int Columns { get; init; } = 1;
    /// <summary>Plan 2049: the style's padding (the text's inset in the element), in window units.</summary>
    public int PadLeft { get; init; }
    public int PadRight { get; init; }
    public int PadTop { get; init; }
    public int PadBottom { get; init; }
    /// <summary>Plan 2049: a label the layout wrapped to its width (its text holds the lines).</summary>
    public bool Wrapped { get; init; }
    /// <summary>Plan 2049: a control laid out in a horizontal group.</summary>
    public bool InRow { get; init; }
    /// <summary>Plan 2050: what the element's style paints under it (backgrounds per state, text colours, border), or null.</summary>
    public ExternalGuiStyle? Look { get; init; }
}

/// <summary>
/// Plan 2069: the owners (type names) of the Kerbal Engineer editor windows. The editor's overlays (Vessel, Resources) are windows the mod locks to the
/// bottom of the screen; each has a tab, a toggle the mod draws in its screen layer above the window (KER's clickToOpen). A click on the tab is the
/// overlay's own open/close, the head draws the tab in the window style, and the tab moves with its window. The modhost's GUI stand-in keeps the same
/// prefix as a literal (it is a separate assembly that does not reference the sim); a test pins the two equal.
/// </summary>
public static class ExternalGuiOwners
{
    /// <summary>The prefix of the Kerbal Engineer editor overlays' owners (their tabs are their screen layers' toggles).</summary>
    public const string KerOverlayPrefix = "KerbalEngineer.Editor.BuildOverlay";

    /// <summary>The prefix of every Kerbal Engineer editor window's owner: the player may move these windows.</summary>
    public const string KerEditorPrefix = "KerbalEngineer.Editor.";

    /// <summary>
    /// Plan 2086: the prefix of every Kerbal Engineer flight window's owner (the top readout stack, the flight engineer's DisplayStack). The mod never
    /// calls its drag, so the head makes these windows movable (an owner design choice that improves on the original, owner 2026-11-27).
    /// </summary>
    public const string KerFlightPrefix = "KerbalEngineer.Flight.";
}

/// <summary>
/// Plan 2086: what a control draws when its style paints nothing. A Box or Button with no text and no picture is a spacer or an invisible
/// control: the original draws nothing for it (its style's background is transparent), so the head draws no frame for it either.
/// </summary>
public static class ExternalGuiPaint
{
    /// <summary>True when a control with no style background (<paramref name="hasLook"/> false) has no content, so no frame is drawn for it.</summary>
    public static bool DrawsNoFrame(ExternalGuiKind kind, bool hasLook, string text, string textureName, string style = "") =>
        !hasLook && (kind == ExternalGuiKind.Box || kind == ExternalGuiKind.Button)
        && string.IsNullOrWhiteSpace(text) && string.IsNullOrEmpty(textureName)
        // An empty box in the skin's own "box" style is a visible square in the original (a slot of a grid: KIS's inventory slots); only a mod's own
        // style with a transparent background (Kerbal Engineer's spacer, style name empty) draws nothing.
        && !(kind == ExternalGuiKind.Box && style == "box")
        // Plan 2360: nor is one in the skin's "window" style (a panel drawn as a layout area in that style: the life-support mod's monitor).
        && !(kind == ExternalGuiKind.Box && style == "window");
}

/// <summary>What the player did to an external window.</summary>
public enum ExternalGuiInputKind
{
    /// <summary>Pressed a button or a toggle (a toggle flips).</summary>
    Click,
    /// <summary>Set a slider, toggle (0/1) or toolbar selection to <see cref="ExternalGuiInput.A"/>.</summary>
    Value,
    /// <summary>Typed <see cref="ExternalGuiInput.Text"/> into a text control.</summary>
    Text,
    /// <summary>Scrolled a scroll view to (<see cref="ExternalGuiInput.A"/>, <see cref="ExternalGuiInput.B"/>).</summary>
    Scroll,
    /// <summary>Dragged window <see cref="ExternalGuiInput.WindowId"/> of <see cref="ExternalGuiInput.Owner"/> by (A, B) pixels.</summary>
    Move,
    /// <summary>
    /// Plan 1953: a mouse button went down at (A, B) window-local pixels inside window <see cref="ExternalGuiInput.WindowId"/> of
    /// <see cref="ExternalGuiInput.Owner"/>, for the next pass that draws that window (<see cref="ExternalGuiInput.Mouse"/>: 0 left, 1 right). A
    /// control that reads the event (a slot's hit test, not a button) takes it; a press no window took is dropped at the end of the pass.
    /// Plan 1967: with no window (<see cref="ExternalGuiInput.WindowId"/> -1, owner empty) A and B are screen pixels, origin top left: a world press
    /// (a release in the world, which a mod's Update reads as the mouse button; see <c>UnityEngine.Input.PeriapsisMouse</c>).
    /// </summary>
    Press,
}

/// <summary>Plan 1619: a provider's toolbar button (<see cref="IExternalModuleProvider.ToolbarButtons"/>).</summary>
/// <param name="Key">What to press it by (<see cref="IExternalModuleProvider.ToolbarPress"/>).</param>
/// <param name="Owner">The type that added it.</param>
/// <param name="TextureName">Its picture's database name (a path under GameData without extension), or empty.</param>
/// <param name="On">True while it is on (its window open).</param>
/// <param name="Title">Plan 2067: the readable name its tooltip shows (the mod's own name, never a type name); "" when none is known.</param>
public sealed record ExternalToolbarButton(string Key, string Owner, string TextureName, bool On, string Title = "");

/// <summary>
/// Plan 2158: a part-list filter a mod added to the editor (<see cref="IExternalModuleProvider.PartFilters"/>): a button with a picture and a name that lists the
/// parts the mod's own test accepts. The test has run already: <see cref="Parts"/> is its answer over the part list.
/// </summary>
/// <param name="Key">A name unique among the filters of one editor start.</param>
/// <param name="Group">The display name of the category it sits under (the original's "Filter by function" for Community Category Kit's), or "".</param>
/// <param name="Title">The readable name its tooltip shows (localised).</param>
/// <param name="TextureName">Its picture's database name (a path under GameData without extension), or empty.</param>
/// <param name="Parts">The names of the parts it lists.</param>
public sealed record ExternalPartFilter(string Key, string Group, string Title, string TextureName, IReadOnlyList<string> Parts);

/// <summary>Plan 1621: the system clipboard as a head offers it (set by the head; null outside one). A mod's copy buffer reads and writes it.</summary>
public static class ExternalClipboard
{
    /// <summary>Reads the clipboard text.</summary>
    public static Func<string>? Get { get; set; }

    /// <summary>Writes the clipboard text.</summary>
    public static Action<string>? Set { get; set; }
}

/// <summary>
/// Plan 1625: pictures a provider made itself (a mod's bundle texture or a texture it painted), by key, for a head to draw a
/// <see cref="ExternalGuiKind.Texture"/> element whose <see cref="ExternalGuiElement.TextureName"/> is such a key. RGBA bytes, top row first;
/// <see cref="Picture.Version"/> changes when the pixels do, so a head re-uploads only then. Thread-safe.
/// </summary>
public static class ExternalTextures
{
    /// <summary>The key prefix that marks a provider's own picture (not a database name).</summary>
    public const string Prefix = "external-texture:";

    public sealed record Picture(int Width, int Height, int Version, byte[] Rgba);

    private static readonly Dictionary<string, Picture> Pictures = new();

    /// <summary>Plan 2198: the part a provider's picture shows (a mod's item icon names the part it draws), by key.</summary>
    private static readonly Dictionary<string, string> Parts = new(StringComparer.Ordinal);

    /// <summary>Plan 2198: names the part a picture shows, so a head can draw that part's own picture instead of the provider's.</summary>
    public static void SetPart(string key, string partName)
    {
        lock (Pictures)
            Parts[key] = partName;
    }

    /// <summary>Plan 2198: the part a picture shows (<see cref="SetPart"/>), or null.</summary>
    public static string? PartOf(string key)
    {
        lock (Pictures)
            return Parts.TryGetValue(key, out var part) ? part : null;
    }

    /// <summary>Stores (or replaces) a picture.</summary>
    public static void Publish(string key, int width, int height, int version, byte[] rgba)
    {
        lock (Pictures)
            Pictures[key] = new Picture(width, height, version, rgba);
    }

    /// <summary>The version stored for <paramref name="key"/>, or null.</summary>
    public static int? VersionOf(string key)
    {
        lock (Pictures)
            return Pictures.TryGetValue(key, out var p) ? p.Version : null;
    }

    public static bool TryGet(string key, out Picture picture)
    {
        lock (Pictures)
            return Pictures.TryGetValue(key, out picture!);
    }

    public static int Count
    {
        get
        {
            lock (Pictures)
                return Pictures.Count;
        }
    }

    public static void Clear()
    {
        lock (Pictures)
            Pictures.Clear();
    }
}

/// <summary>Plan 1622: the size in pixels of the screen a head draws external windows on (set by the head; null outside one: 1920 x 1080 is used).</summary>
public static class ExternalScreen
{
    public static Func<(int Width, int Height)>? Size { get; set; }
}

/// <summary>
/// Plan 1619: editing a text control's text with a cursor, as a head does for a focused external text field (engine-neutral, so it is tested without a head).
/// The cursor is a character index, 0 to the text's length.
/// </summary>
public static class ExternalGuiTextEdit
{
    /// <summary>The keys a text field answers besides typed characters.</summary>
    public enum EditKey
    {
        Backspace,
        Delete,
        Left,
        Right,
        Home,
        End,
    }

    /// <summary>Types <paramref name="c"/> at the cursor (a field at <paramref name="maxLength"/>, when above 0, takes nothing).</summary>
    public static (string Text, int Cursor) Type(string text, int cursor, char c, int maxLength = 0)
    {
        cursor = System.Math.Clamp(cursor, 0, text.Length);
        if (maxLength > 0 && text.Length >= maxLength)
            return (text, cursor);
        return (text.Insert(cursor, c.ToString()), cursor + 1);
    }

    /// <summary>Plan 1621: the selected span between the cursor and the anchor (-1: no anchor), as start and length.</summary>
    public static (int Start, int Length) Selection(string text, int cursor, int anchor)
    {
        if (anchor < 0)
            return (System.Math.Clamp(cursor, 0, text.Length), 0);
        var a = System.Math.Clamp(anchor, 0, text.Length);
        var c = System.Math.Clamp(cursor, 0, text.Length);
        return (System.Math.Min(a, c), System.Math.Abs(a - c));
    }

    /// <summary>
    /// Plan 1621: replaces the selection (or inserts at the cursor) with <paramref name="insert"/>: typing over a selection, a paste, a cut (empty insert).
    /// A single-line field (<paramref name="multiline"/> false) takes line breaks as spaces; a field at <paramref name="maxLength"/> (above 0) takes what fits.
    /// The result has no selection.
    /// </summary>
    public static (string Text, int Cursor) Replace(string text, int cursor, int anchor, string insert, bool multiline, int maxLength = 0)
    {
        insert ??= "";
        insert = insert.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!multiline)
            insert = insert.Replace('\n', ' ');
        var (start, length) = Selection(text, cursor, anchor);
        var kept = text.Remove(start, length);
        if (maxLength > 0 && kept.Length + insert.Length > maxLength)
            insert = insert[..System.Math.Max(0, maxLength - kept.Length)];
        return (kept.Insert(start, insert), start + insert.Length);
    }

    /// <summary>Plan 1621: the selected text (empty without a selection).</summary>
    public static string Selected(string text, int cursor, int anchor)
    {
        var (start, length) = Selection(text, cursor, anchor);
        return text.Substring(start, length);
    }

    /// <summary>
    /// Plan 1621: a text area's lines when wrapped to <paramref name="width"/>: each line's start index and length in <paramref name="text"/>. A line
    /// break always starts a new line; otherwise a line breaks after the last space that keeps it within the width, or mid-word when one word is wider
    /// (<paramref name="measure"/> gives a piece's width in the head's units).
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> Wrap(string text, double width, Func<string, double> measure)
    {
        var lines = new List<(int, int)>();
        var start = 0;
        while (true)
        {
            var hard = text.IndexOf('\n', start);
            var end = hard < 0 ? text.Length : hard;
            var lineStart = start;
            while (end - lineStart > 0 && measure(text.Substring(lineStart, end - lineStart)) > width)
            {
                // The longest prefix that fits, broken at a space when there is one.
                var fit = lineStart + 1;
                while (fit < end && measure(text.Substring(lineStart, fit + 1 - lineStart)) <= width)
                    fit++;
                var space = text.LastIndexOf(' ', fit - 1, fit - lineStart);
                var cut = space > lineStart ? space + 1 : fit;
                lines.Add((lineStart, cut - lineStart));
                lineStart = cut;
            }
            lines.Add((lineStart, end - lineStart));
            if (hard < 0)
                return lines;
            start = hard + 1;
        }
    }

    /// <summary>One edit key at the cursor.</summary>
    public static (string Text, int Cursor) Apply(string text, int cursor, EditKey key)
    {
        cursor = System.Math.Clamp(cursor, 0, text.Length);
        return key switch
        {
            EditKey.Backspace => cursor > 0 ? (text.Remove(cursor - 1, 1), cursor - 1) : (text, cursor),
            EditKey.Delete => cursor < text.Length ? (text.Remove(cursor, 1), cursor) : (text, cursor),
            EditKey.Left => (text, System.Math.Max(0, cursor - 1)),
            EditKey.Right => (text, System.Math.Min(text.Length, cursor + 1)),
            EditKey.Home => (text, 0),
            EditKey.End => (text, text.Length),
            _ => (text, cursor),
        };
    }
}

/// <summary>One input for an external window (<see cref="IExternalModuleProvider.GuiInput"/>).</summary>
/// <param name="Mouse">Plan 1953: for <see cref="ExternalGuiInputKind.Press"/>, the button (0 left, 1 right).</param>
public sealed record ExternalGuiInput(ExternalGuiInputKind Kind, string Key, double A = 0, double B = 0, string Text = "", int WindowId = 0, string Owner = "",
    int Mouse = 0);
