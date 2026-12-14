// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// Plan 1617: draws the immediate-mode windows an external module provider recorded (<see cref="IExternalModuleProvider.GuiWindows"/>, the native mod DLL
/// layer's OnGUI windows) and routes the player's input back (<see cref="IExternalModuleProvider.GuiInput"/>): buttons and toggles by click, sliders by
/// click and drag, text by typing into a clicked field, scroll views by the wheel, a draggable window by dragging where no control is. Drawn by hand
/// (no nodes per element): a window is rebuilt every step, so the layer only redraws when the provider's list changes. The mods give screen pixels; they
/// are drawn 1:1 [H] (the original scales its GUI with the UI scale setting).
/// Plan 1619: each window and each scroll view is drawn into its own canvas item, a scroll view's clipped to its viewport, so an element partly inside
/// is cut at the edge; a text field keeps a cursor (typing, backspace, delete, arrows, home, end through <see cref="ExternalGuiTextEdit"/>); the
/// provider's toolbar buttons are shown in the tool rail (<see cref="Rail"/>).
/// </summary>
public sealed partial class ExternalGuiLayer : Control
{
    private IReadOnlyList<ExternalGuiWindow> _windows = Array.Empty<ExternalGuiWindow>();
    private readonly Dictionary<string, (int Version, ImageTexture Texture)> _provided = new();

    /// <summary>
    /// Plan 2198: the editor's part pictures (its catalogue renders them). A mod's picture that shows a part (KIS's item icons, <see cref="ExternalTextures.PartOf"/>)
    /// is drawn as the editor draws that part; null outside the editor, where the mod's own picture stays.
    /// </summary>
    public static PartPreviewRenderer? PartPictures { get; set; }

    /// <summary>
    /// Plan 2198 (flight): makes the part pictures on the first window that shows a part (a flight sets it; the editor sets <see cref="PartPictures"/>
    /// itself). Called at most once by this layer, so a flight with no such window makes no renderer.
    /// </summary>
    public Func<PartPreviewRenderer?>? PartPictureMaker { get; set; }

    /// <summary>Plan 2198: the parts a window asked a picture of that are not rendered yet; the window is drawn again when one is.</summary>
    private readonly HashSet<string> _waitingParts = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 2198: the editor's (or the flight's) picture of the part a picture key shows, or null (no part, no renderer, or not rendered yet: the provider's
    /// picture is drawn).
    /// </summary>
    private ImageTexture? PartPictureOf(string key)
    {
        if (key.Length == 0 || ExternalTextures.PartOf(key) is not { } part)
            return null;
        if (PartPictures is null && PartPictureMaker is { } make)
        {
            PartPictureMaker = null;
            if (make() is { } made)
            {
                AddChild(made);
                PartPictures = made;
                made.TreeExited += () =>
                {
                    if (ReferenceEquals(PartPictures, made))
                        PartPictures = null;
                };
            }
        }
        if (PartPictures is null)
            return null;
        if (PartPictures.Get(part) is { } picture)
        {
            _waitingParts.Remove(part);
            return picture;
        }
        PartPictures.Ensure(part);
        _waitingParts.Add(part);
        return null;
    }

    /// <summary>
    /// Plan 1625: a picture the provider made itself (<see cref="ExternalTextures"/>: a mod's bundle texture or one it painted), uploaded once per
    /// version; null for any other name (the caller looks it up as a database texture).
    /// </summary>
    private ImageTexture? ProvidedTexture(string key)
    {
        if (!key.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal) || !ExternalTextures.TryGet(key, out var p) || p.Width <= 0 || p.Height <= 0)
            return null;
        if (_provided.TryGetValue(key, out var hit) && hit.Version == p.Version)
            return hit.Texture;
        var image = Image.CreateFromData(p.Width, p.Height, false, Image.Format.Rgba8, p.Rgba);
        ImageTexture tex;
        if (hit.Texture is not null && hit.Texture.GetSize() == new Vector2(p.Width, p.Height))
        {
            hit.Texture.Update(image);
            tex = hit.Texture;
        }
        else
            tex = ImageTexture.CreateFromImage(image);
        _provided[key] = (p.Version, tex);
        return tex;
    }
    private static readonly Dictionary<string, ImageTexture> ToolbarPictures = new();

    /// <summary>
    /// Plan 1642: a toolbar button's picture: a provider-made one (a mod that loads its icon from a file, as the toolbar wrapper does, has no database
    /// name; <see cref="ExternalTextures"/>), else the database texture of that name.
    /// </summary>
    public static ImageTexture? ToolbarTexture(string key)
    {
        if (key.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal) && ExternalTextures.TryGet(key, out var p) && p.Width > 0 && p.Height > 0)
        {
            if (!ToolbarPictures.TryGetValue(key, out var tex))
                ToolbarPictures[key] = tex = ImageTexture.CreateFromImage(Image.CreateFromData(p.Width, p.Height, false, Image.Format.Rgba8, p.Rgba));
            return tex;
        }
        return AgencyLogos.Texture(key);
    }

    private IReadOnlyList<ExternalToolbarButton> _toolbar = Array.Empty<ExternalToolbarButton>();
    private (ExternalGuiWindow Window, ExternalGuiElement Element)? _slider;
    private (string Owner, int Id)? _dragging;
    // Plan 1621: Anchor is the other end of a selection (-1: none); a text area takes line breaks and wraps.
    private (string Key, string Text, int Cursor, int MaxLength, int Anchor, bool Multiline)? _typing;
    private readonly List<Rid> _items = new();
    private int _used;
    private Rid _target;

    public ExternalGuiLayer()
    {
        Name = "ExternalGuiLayer";
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.Click;
        SetAnchorsPreset(LayoutPreset.FullRect);
        // Plan 1621: a mod's copy buffer is the system clipboard.
        ExternalClipboard.Get ??= () => DisplayServer.ClipboardGet();
        ExternalClipboard.Set ??= DisplayServer.ClipboardSet;
        // Plan 1622: the screen size mods lay their canvas windows out against (the window's visible size).
        // Plan 1625: the screen a mod lays out against is the drawing area in canvas units (the root viewport's visible rectangle), not the OS window's
        // pixels: with a content scale they differ, and a window a mod placed at the right edge of the larger size was cut off.
        ExternalScreen.Size ??= ScreenSize;
    }

    /// <summary>Plan 1619: the rail the provider's toolbar buttons are shown in (null: not shown).</summary>
    public ToolRail? Rail { get; set; }

    /// <summary>The windows drawn now (for the harness).</summary>
    public IReadOnlyList<ExternalGuiWindow> Windows => _windows;

    /// <summary>Plan 1619: how many clipped canvas items (one per scroll view with content) the last redraw used (the harness reads it).</summary>
    public int ClippedItems { get; private set; }

    /// <summary>Plan 1789: the canvas UI stand-in wraps a label's lines at the width the head's font measures (the font the lines are drawn with).</summary>
    public override void _Ready()
    {
        Periapsis.ModHost.Native.NativeModuleProvider.TextMeasure = (s, size) => Font.GetStringSize(s, HorizontalAlignment.Left, -1, size).X;
        // Plan 2022: a mod window first shown at the top left is centred on the drawing area (its size in the window coordinates).
        // Plan 2036: the head's panels a mod window first shown must not cover, read at each first show (ModReservedHud).
        Periapsis.ModHost.Native.NativeModuleProvider.GuiReservedSource = ModReservedHud.Reserved;
        Periapsis.ModHost.Native.NativeModuleProvider.GuiReservedPending = ModReservedHud.Pending;
        Periapsis.ModHost.Native.NativeModuleProvider.GuiScreenSize = () =>
        {
            var size = ScreenSize();
            return ((double)size.Width, (double)size.Height);
        };
    }

    public override void _Process(double delta)
    {
        using var whole = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("gui.layer-process"); // plan 2076
        // Plan 2198: a part picture the editor has rendered since the window was drawn: the window is drawn again to show it. A catalogue request drops the
        // editor's queue, so a waiting part is asked again here.
        if (_waitingParts.Count > 0 && PartPictures is { } pictures)
        {
            foreach (var name in _waitingParts)
                pictures.Ensure(name);
            if (_waitingParts.RemoveWhere(name => pictures.Get(name) is not null) > 0)
                Redraw();
        }
        var provider = ExternalModules.Provider;
        var now = provider?.GuiWindows() ?? Array.Empty<ExternalGuiWindow>();
        if (!ReferenceEquals(now, _source))
        {
            _source = now;
            _pendingScroll = null; // Plan 2012: the views' offsets now come from the mods' answer
            _windows = Ordered(now);
            using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("gui.redraw"))
                Redraw();
        }
        var toolbar = provider?.ToolbarButtons() ?? Array.Empty<ExternalToolbarButton>();
        if (!ReferenceEquals(toolbar, _toolbar))
        {
            _toolbar = toolbar;
            Rail?.SetExternalButtons(toolbar, key => ExternalModules.Provider?.ToolbarPress(key), (key, over) => ExternalModules.Provider?.ToolbarHover(key, over));
        }
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("gui.rail-rects"))
            Rail?.ReportExternalRects(); // plan 2033: a mod anchors its window to the button where the rail draws it
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("gui.hover"))
            UpdateHover();
    }

    /// <summary>The control the pointer is over (a control with a style look), and whether the left button is held over it.</summary>
    private ExternalGuiElement? _hovered;
    private bool _hoveredHeld;

    /// <summary>
    /// Plan 2052: the screen spans of the pictures the mod drew over the element being drawn (<see cref="PictureCovers"/>). A text is drawn in the free
    /// part of its element's width (<see cref="NarrowAroundPictures"/>), so an icon drawn on a button's left is not drawn over its text.
    /// </summary>
    private List<(double X, double Width)> _covers = new();

    /// <summary>
    /// Plan 2052: the single-line texts the head drew in the last redraw, per window id and element index: the screen x of the text's left edge, its width
    /// and whether it was drawn beside the control's own picture. What the harness's picture check reads: the drawn position, not the placement rule.
    /// </summary>
    public static readonly Dictionary<(int Window, int Element), (double Left, double Width, bool Beside)> DrawnTexts = new();

    private int _drawingWindow = -1;
    private int _drawingElement = -1;
    private bool _textBeside;

    /// <summary>
    /// Plan 2050: the hover and held states a style's hover and active pictures are drawn in. Only a control with a look is redrawn when the pointer
    /// moves over or off it (a control drawn without a look looks the same under the pointer). Reads the pointer; the press itself is <see cref="Press"/>'s.
    /// </summary>
    private void UpdateHover()
    {
        if (_windows.Count == 0)
            return;
        var (_, e) = Hit(GetLocalMousePosition());
        var held = Input.IsMouseButtonPressed(MouseButton.Left);
        var changed = !ReferenceEquals(e, _hovered) || held != _hoveredHeld;
        var styled = e?.Look is not null || _hovered?.Look is not null;
        _hovered = e;
        _hoveredHeld = held;
        if (changed && styled)
            Redraw();
    }

    private IReadOnlyList<ExternalGuiWindow> _source = Array.Empty<ExternalGuiWindow>();
    private readonly List<(string Owner, int Id)> _front = new();

    /// <summary>
    /// Plan 1619: the windows in front-to-back order the player sees: a window that newly appears comes to the front, and so does one clicked (as the engine
    /// focuses a clicked window [P]); the screen layers stay at the back in the mod's order.
    /// </summary>
    /// <summary>
    /// Plan 2067: whether a mod window has anything the player can see: a title, or an element (other than a scroll view, which only clips) that lies
    /// partly inside its clip with a visible area and carries text or is not a label. The KAC toolbar's tooltip window had no title and its one label sat in
    /// a scroll view of negative height, so the head drew an empty dark box with a close X for about a second. A window that gains content is drawn then.
    /// </summary>
    internal static bool HasDrawableContent(ExternalGuiWindow w)
    {
        if (w.Screen || w.Title.Length > 0)
            return true;
        if (w.Width < MinWindowSide || w.Height < MinWindowSide)
            return false;
        for (var i = 0; i < w.Elements.Count; i++)
        {
            var e = w.Elements[i];
            if (e.Kind == ExternalGuiKind.ScrollView || !InClip(w, e))
                continue;
            if (e.Kind == ExternalGuiKind.Label && string.IsNullOrEmpty(e.Text))
                continue;
            var visible = RectOf(Vector2.Zero, e);
            if (e.ClipIndex >= 0 && e.ClipIndex < w.Elements.Count)
                visible = visible.Intersection(ClipRect(w, Vector2.Zero, w.Elements[e.ClipIndex]));
            if (visible.Size.X > 0 && visible.Size.Y > 0)
                return true;
        }
        return false;
    }

    private IReadOnlyList<ExternalGuiWindow> Ordered(IReadOnlyList<ExternalGuiWindow> windows)
    {
        var present = new HashSet<(string, int)>();
        foreach (var w in windows)
            if (!w.Screen && HasDrawableContent(w)) // Plan 2067: a window with nothing to show is not drawn (nor takes a click)
            {
                present.Add((w.Owner, w.Id));
                if (!_front.Contains((w.Owner, w.Id)))
                    _front.Add((w.Owner, w.Id));
            }
        _front.RemoveAll(k => !present.Contains(k));
        var result = new List<ExternalGuiWindow>(windows.Count);
        var screen = ScreenSize();
        var inset = RailInset(screen.Width);
        foreach (var w in windows)
            if (w.Screen)
                result.Add(w);
        foreach (var key in _front)
            foreach (var w in windows)
                if (!w.Screen && w.Owner == key.Owner && w.Id == key.Id)
                {
                    result.Add(KeptOnScreen(w, screen, inset)); // plan 1625; plan 1630: the whole extent, a margin, left of the rail
                    break;
                }
        return result;
    }

    private static (int Width, int Height) ScreenSize()
    {
        var size = (Engine.GetMainLoop() as SceneTree)?.Root?.GetVisibleRect().Size ?? new Vector2(DisplayServer.WindowGetSize().X, DisplayServer.WindowGetSize().Y);
        return ((int)size.X, (int)size.Y);
    }

    /// <summary>
    /// Plan 1625: a window wholly or partly off the drawing area is moved back onto it (its right and bottom edges inside, then its left and top) [H: the
    /// original keeps a dragged window on screen; a window placed off it by a mod is assumed to be meant on it]. Its elements keep their window coordinates,
    /// so drawing and input agree.
    /// </summary>
    /// <remarks>
    /// Plan 1630: the rule for a window a mod places by its saved position (SCANsat's tool strip sat with its frame's right edge on the last pixel column and
    /// over the tool rail, its right border off the screen). What is kept inside is the window's whole drawn extent (the frame, its 1 px border and any
    /// element lying past the frame), a <see cref="ScreenMargin"/> in from every edge, and left of <paramref name="rightInset"/> (the tool rail's column when
    /// the rail is shown). A window larger than the free area keeps its left and top edges in.
    /// </remarks>
    internal static ExternalGuiWindow KeptOnScreen(ExternalGuiWindow w, (int Width, int Height) screen, double rightInset = 0)
    {
        if (w.Screen)
            return w;
        double left = 0, top = 0, right = w.Width + 1, bottom = w.Height + 1; // +1: the border line drawn on the frame's far edges
        foreach (var e in w.Elements)
        {
            // Plan 2012: an element inside a scroll view is clipped to its viewport (the view itself is an element and bounds it). Its position is
            // the content's, which a wheel scroll moves above the window's top; counting it moved the whole window down by the scroll.
            if (e.ClipIndex >= 0)
                continue;
            left = Math.Min(left, e.X);
            top = Math.Min(top, e.Y);
            right = Math.Max(right, e.X + e.Width);
            bottom = Math.Max(bottom, e.Y + e.Height);
        }
        var maxX = screen.Width - Math.Max(0.0, rightInset) - ScreenMargin - right;
        var maxY = screen.Height - ScreenMargin - bottom;
        var x = Math.Max(ScreenMargin - left, Math.Min(w.X, maxX));
        var y = Math.Max(ScreenMargin - top, Math.Min(w.Y, maxY));
        return Math.Abs(x - w.X) < 0.5 && Math.Abs(y - w.Y) < 0.5 ? w : w with { X = x, Y = y };
    }

    /// <summary>Plan 1630: how far in from the screen's edges a placed window is kept, px.</summary>
    internal const double ScreenMargin = 4.0;

    /// <summary>Plan 2041: a mod window narrower or lower than this (px) is not drawn: its frame would be a dot.</summary>
    internal const double MinWindowSide = 2.0;

    /// <summary>
    /// Plan 1630: the width the tool rail takes at the right edge (0 when no rail is shown), canvas units. Plan 2068: a horizontal row (the editor's, the station's)
    /// takes no width at the edge.
    /// </summary>
    private double RailInset(int screenWidth) =>
        Rail is { } rail && rail.IsVisibleInTree() && !rail.Horizontal ? Math.Max(0.0, screenWidth - rail.GetGlobalRect().Position.X) : 0.0;

    private void ToFront(ExternalGuiWindow w)
    {
        if (_front.Count > 0 && _front[^1] == (w.Owner, w.Id))
            return;
        _front.Remove((w.Owner, w.Id));
        _front.Add((w.Owner, w.Id));
        _windows = Ordered(_source);
        Redraw();
    }

    public override void _ExitTree()
    {
        foreach (var rid in _items)
            RenderingServer.FreeRid(rid);
        _items.Clear();
        _used = 0;
    }

    /// <summary>Only a window's area takes the mouse; elsewhere clicks reach the flight.</summary>
    public override bool _HasPoint(Vector2 point)
    {
        foreach (var w in _windows)
            if (Contains(w, point))
                return true;
        return _slider is not null || _dragging is not null || _scrollDrag is not null;
    }

    /// <summary>Plan 2036 (harness diagnostic): the last press's hit and close X test.</summary>
    internal static string LastPressNote = "";

    /// <summary>Plan 2036: the width a window's title leaves free for its close X (the box and a gap).</summary>
    internal const float CloseSpace = 22f;

    /// <summary>Plan 2036: the side of the close X's box, px.</summary>
    private const float CloseSide = 14f;

    /// <summary>
    /// Plan 2036: the close X's box at the top right of a window's title strip (the kit's close button's size, 14 px, 4 px in from the frame's right
    /// edge, centred in the strip, at least 16 px tall). Window coordinates are screen pixels, so the box is in the same frame as the window.
    /// </summary>
    internal static Rect2 CloseBox(ExternalGuiWindow w)
    {
        var strip = Math.Max(16.0, w.TitleStrip);
        return new Rect2((float)(w.X + w.Width - CloseSide - 4), (float)(w.Y + (strip - CloseSide) / 2), CloseSide, CloseSide);
    }

    /// <summary>Plan 2036: whether a point is on a mod window's close X (a screen layer has none).</summary>
    internal static bool OnCloseBox(ExternalGuiWindow w, Vector2 p) => !w.Screen && CloseBox(w).HasPoint(p);

    /// <summary>Plan 2036: draws the close X: two strokes inset 3 px in its box, in the window's text colour.</summary>
    private void DrawCloseBox(ExternalGuiWindow w)
    {
        var r = CloseBox(w);
        var a = r.Position + new Vector2(3f, 3f);
        var b = r.End - new Vector2(3f, 3f);
        Line(a, b, UiTheme.Text, 1.5f);
        Line(new Vector2(b.X, a.Y), new Vector2(a.X, b.Y), UiTheme.Text, 1.5f);
    }

    private static bool Contains(ExternalGuiWindow w, Vector2 p) =>
        w.Screen ? false : p.X >= w.X && p.X < w.X + w.Width && p.Y >= w.Y && p.Y < w.Y + w.Height;

    // ---- drawing ---------------------------------------------------------------------------------------------------------------

    private static Font Font => ThemeDB.FallbackFont;

    private static Color Tint(ExternalGuiElement e) => new((float)e.Tint.R, (float)e.Tint.G, (float)e.Tint.B, (float)e.Tint.A);

    /// <summary>The next pooled canvas item, cleared, in draw order; clipped to <paramref name="clip"/> when given.</summary>
    private Rid Item(Rect2? clip)
    {
        if (_used == _items.Count)
        {
            var rid = RenderingServer.CanvasItemCreate();
            RenderingServer.CanvasItemSetParent(rid, GetCanvasItem());
            _items.Add(rid);
        }
        var item = _items[_used];
        RenderingServer.CanvasItemClear(item);
        RenderingServer.CanvasItemSetDrawIndex(item, _used);
        RenderingServer.CanvasItemSetClip(item, clip is not null);
        // Plan 2015: a clip with a negative side is merged by the engine as a custom rect (the "Rect2 size is negative" error); it is clamped to zero.
        RenderingServer.CanvasItemSetCustomRect(item, clip is not null, clip is { } c ? NonNegative(c) : default);
        _used++;
        return item;
    }

    private void Redraw()
    {
        if (!IsInsideTree())
            return;
        _used = 0;
        ClippedItems = 0;
        DrawnTexts.Clear();
        foreach (var w in _windows)
        {
            // Plan 2023: a mod window with no size (a rectangle it has not laid out yet) is not drawn. Its frame is two lines of one pixel at the
            // kept-on-screen margin (4, 4): the blue dot 5 px from the editor's top-left corner.
            // Plan 2041: the same dot came back from FAR's editor GUI, three untitled 1 x 1 windows with no elements: a window under 2 px a side is
            // not drawn either (its frame is one dot at the margin).
            if (!w.Screen && (w.Width < MinWindowSide || w.Height < MinWindowSide))
                continue;
            var origin = w.Screen ? Vector2.Zero : new Vector2((float)w.X, (float)w.Y);
            var main = Item(null);
            _target = main;
            if (!w.Screen)
            {
                var frame = new Rect2(origin, new Vector2((float)w.Width, (float)w.Height));
                // Plan 2050: a window whose style paints a background draws it in place of the head's frame, and its title takes the style's colour.
                // Plan 1789: opaque. At 0.95 the window below (an earlier dialog still open) showed faintly through the one in front of it.
                var look = w.Look;
                if (look is null || !DrawStyleBackground(frame, look.Backgrounds[ExternalGuiStyle.Normal], look.Border, Colors.White))
                {
                    Rect(frame, new Color(UiTheme.WindowBg.R, UiTheme.WindowBg.G, UiTheme.WindowBg.B, 1f));
                    Frame(frame, UiTheme.Outline);
                }
                if (w.Title.Length > 0)
                {
                    // Plan 1631: a title wider than its window (SCANsat's tool strip showed "SCA") is set smaller to fit, down to 6 px, and centred
                    // when it had to shrink; the window is the mod's size, so the title gives way, not the window.
                    // Plan 2034: the title sits in the window's title strip (the style's top padding, at least 20 px): its baseline 5 px above the strip's bottom
                    // (15 at the 20 px strip the default window has).
                    var (text, size, room, shrunk) = FitTitle(w.Title, (float)w.Width - CloseSpace);
                    // Plan 2043: an unshrunk title is centred in the strip (Unity's default window title), so a title bar's own buttons at the left (MechJeb's E and C) do not cover it.
                    var titleWidth = (float)Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
                    var titleX = shrunk ? 4f : TitleLeft(w, titleWidth);
                    var titleColor = look is null ? UiTheme.Text : LookColor(look, ExternalGuiStyle.Normal, Colors.White);
                    Font.DrawString(_target, origin + new Vector2(titleX, (float)w.TitleStrip - 5f), text, shrunk ? HorizontalAlignment.Center : HorizontalAlignment.Left, room, size, titleColor);
                }
                // Plan 2036: every mod window has the close X in its title strip (a canvas window has no title text, only the X and its drag area).
                DrawCloseBox(w);
            }
            // Each scroll view's elements go into a canvas item clipped to its viewport, drawn after the window's own (where they overlap the scroll view's
            // content is on top [H]).
            var clipped = new Dictionary<int, Rid>();
            for (var i = 0; i < w.Elements.Count; i++)
            {
                var e = w.Elements[i];
                if (e.ClipIndex >= 0 && e.ClipIndex < w.Elements.Count)
                {
                    if (!InClip(w, e))
                        continue;
                    if (!clipped.TryGetValue(e.ClipIndex, out var item))
                    {
                        item = clipped[e.ClipIndex] = Item(ClipRect(w, origin, w.Elements[e.ClipIndex]));
                        ClippedItems++;
                    }
                    _target = item;
                }
                else
                    _target = main;
                var rect = RectOf(origin, e);
                _covers = PictureCovers(w, i, e, rect);
                _drawingWindow = w.Id;
                _drawingElement = i;
                _textBeside = false;
                // Plan 2069: a Kerbal Engineer overlay's tab (its header, drawn by the mod without a look) gets the window style's opaque background, so
                // its caption reads over the editor.
                if (w.Screen && e.Kind == ExternalGuiKind.Toggle && e.Look is null && e.Text.Length > 0
                    && w.Owner.StartsWith(Periapsis.Sim.World.ExternalGuiOwners.KerOverlayPrefix, StringComparison.Ordinal))
                {
                    Rect(rect, new Color(UiTheme.WindowBg.R, UiTheme.WindowBg.G, UiTheme.WindowBg.B, 1f));
                    Frame(rect, UiTheme.Outline);
                }
                DrawElement(e, rect);
            }
        }
        for (var i = _used; i < _items.Count; i++)
            RenderingServer.CanvasItemClear(_items[i]);
    }

    /// <summary>A scroll view's viewport on screen (its own, intersected with an outer scroll view's when nested).</summary>
    private static Rect2 ClipRect(ExternalGuiWindow w, Vector2 origin, ExternalGuiElement c, int depth = 0)
    {
        var r = new Rect2(origin + new Vector2((float)c.X, (float)c.Y), new Vector2((float)c.Width, (float)c.Height));
        if (depth < 8 && c.ClipIndex >= 0 && c.ClipIndex < w.Elements.Count)
            r = r.Intersection(ClipRect(w, origin, w.Elements[c.ClipIndex], depth + 1));
        return r;
    }

    private void Rect(Rect2 r, Color c) => RenderingServer.CanvasItemAddRect(_target, NonNegative(r), c);

    /// <summary>
    /// Plan 2015: a rect with a negative side (a mod's element smaller than the inset or cell a control takes out of it, or a clip of such an element) drawn or
    /// used as a clip or custom rect makes the engine merge it with a negative size ("Rect2 size is negative", logged once per draw). It is drawn at zero size.
    /// </summary>
    internal static Rect2 NonNegative(Rect2 r) => new(r.Position, new Vector2(Mathf.Max(0f, r.Size.X), Mathf.Max(0f, r.Size.Y)));

    private static readonly Dictionary<(string Title, float Width), (string Text, int Size, float Room, bool Shrunk)> FittedTitles = new();

    /// <summary>
    /// Plan 1631: a title wider than its window (SCANsat's tool strip showed "SCA") is set smaller to fit, down to 6 px, and centred when it had to
    /// shrink; the window is the mod's size, so the title gives way, not the window. Plan 1633: a title that still does not fit at 6 px is cut with an
    /// ellipsis ("SCAN_Tool…") rather than at the window's edge. The answer is kept per title and width (the window is drawn every frame).
    /// </summary>
    /// <summary>
    /// Plan 2036: the horizontal extent (window coordinates) of the title text as the layer draws it: its left edge and its width, in the title strip.
    /// The harness uses it to tell a title bar's control that sits beside the title from one that covers it.
    /// </summary>
    internal static (float X, float W) TitleBox(ExternalGuiWindow w)
    {
        var (text, size, room, shrunk) = FitTitle(w.Title, (float)w.Width - CloseSpace);
        var textWidth = (float)Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        return shrunk ? (4f + (room - textWidth) / 2f, textWidth) : (TitleLeft(w, textWidth), textWidth);
    }

    /// <summary>
    /// Plan 2043: the left edge of an unshrunk title in its strip. The title is centred in the strip's room (the window's width less the close X's room and the
    /// 8 px inset); when a title-bar control of the window (a button or toggle that starts in the strip) would cover it there, the title takes the first clear
    /// place among the left inset and the right of each such control. A title wider than the room is shrunk instead (<see cref="FitTitle"/>).
    /// </summary>
    internal static float TitleLeft(ExternalGuiWindow w, float textWidth)
    {
        const float inset = 8f;
        var right = (float)w.Width - CloseSpace;
        var controls = new List<(float X0, float X1)>();
        foreach (var e in w.Elements)
            if (e.ClipIndex < 0 && e.Kind is ExternalGuiKind.Button or ExternalGuiKind.Toggle && e.Y < w.TitleStrip && e.Y + e.Height > 0)
                controls.Add(((float)e.X, (float)(e.X + e.Width)));
        bool Clear(float x) => x >= inset && x + textWidth <= right && controls.TrueForAll(c => x + textWidth <= c.X0 || x >= c.X1);
        var centred = inset + Math.Max(0f, (right - inset - textWidth) / 2f);
        if (Clear(centred))
            return centred;
        if (Clear(inset))
            return inset;
        foreach (var c in controls)
            if (Clear(c.X1 + 2f))
                return c.X1 + 2f;
        return centred;
    }

    internal static (string Text, int Size, float Room, bool Shrunk) FitTitle(string title, float width)
    {
        if (FittedTitles.TryGetValue((title, width), out var fitted))
            return fitted;
        var room = Mathf.Max(1f, width - 16);
        var size = 13;
        if (Font.GetStringSize(title, HorizontalAlignment.Left, -1, size).X > room)
            room = Mathf.Max(1f, width - 8); // a narrow window: 4 px each side
        while (size > 6 && Font.GetStringSize(title, HorizontalAlignment.Left, -1, size).X > room)
            size--;
        var text = title;
        if (Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X > room)
        {
            var cut = title.Length;
            do
                text = title[..--cut].TrimEnd() + "…";
            while (cut > 1 && Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X > room);
        }
        var shrunk = size < 13 || room > width - 16;
        if (FittedTitles.Count > 256)
            FittedTitles.Clear();
        return FittedTitles[(title, width)] = (text, size, room, shrunk);
    }

    private void Frame(Rect2 r, Color c)
    {
        // Plan 2023: a frame of a rectangle with no width or height is four one-pixel lines at one point: a single dot (the blue pixel near the editor's
        // top-left corner). Nothing is drawn for it.
        if (r.Size.X <= 0f || r.Size.Y <= 0f)
            return;
        var a = r.Position;
        var b = new Vector2(r.End.X, r.Position.Y);
        var d = r.End;
        var e = new Vector2(r.Position.X, r.End.Y);
        Line(a, b, c, 1f);
        Line(b, d, c, 1f);
        Line(d, e, c, 1f);
        Line(e, a, c, 1f);
    }

    private void Line(Vector2 a, Vector2 b, Color c, float width) => RenderingServer.CanvasItemAddLine(_target, a, b, c, width);

    private static Rect2 RectOf(Vector2 origin, ExternalGuiElement e) => new(origin + new Vector2((float)e.X, (float)e.Y), new Vector2((float)e.Width, (float)e.Height));

    /// <summary>False when the element lies wholly outside its scroll view (a partly visible one is drawn and cut at the viewport's edge).</summary>
    private static bool InClip(ExternalGuiWindow w, ExternalGuiElement e)
    {
        if (e.ClipIndex < 0 || e.ClipIndex >= w.Elements.Count)
            return true;
        var c = w.Elements[e.ClipIndex];
        return e.Y + e.Height > c.Y && e.Y < c.Y + c.Height && e.X + e.Width > c.X && e.X < c.X + c.Width;
    }

    private static int SizeOf(ExternalGuiElement e) => e.FontSize > 0 ? e.FontSize : 12;

    /// <summary>The baseline height of a text in <paramref name="r"/> for the element's vertical alignment.</summary>
    private static double Baseline(Rect2 r, ExternalGuiElement e, int? fontSize = null)
    {
        var size = fontSize ?? SizeOf(e);
        // Plan 2049: a top-aligned text starts below the style's top padding (0 for a style without one).
        return (e.Alignment / 3) switch { 1 => r.Position.Y + (r.Size.Y + size) * 0.5f - 2, 2 => r.End.Y - 4, _ => r.Position.Y + size + 2 + e.PadTop };
    }

    /// <summary>
    /// Plan 2049: the room a text has in its element: the element's width less the head's 2 px inset on each side and the style's padding (what the
    /// layout counted in the element's width). The text starts at the left inset plus the style's left padding.
    /// </summary>
    private static float TextRoom(Rect2 r, ExternalGuiElement e) => (float)Math.Max(1.0, r.Size.X - 4 - e.PadLeft - e.PadRight);

    /// <summary>
    /// Plan 2052: the pictures the mod drew over a label, button, toggle or box: the textures after it in its clip, drawn with a picture the head holds, that
    /// overlap its height. Their spans are in screen units (the element's rectangle <paramref name="r"/> maps its own x).
    /// </summary>
    private List<(double X, double Width)> PictureCovers(ExternalGuiWindow w, int index, ExternalGuiElement e, Rect2 r)
    {
        var found = new List<(double X, double Width)>();
        if (e.Kind is not (ExternalGuiKind.Label or ExternalGuiKind.Button or ExternalGuiKind.Toggle or ExternalGuiKind.Box))
            return found;
        for (var j = index + 1; j < w.Elements.Count; j++)
        {
            var t = w.Elements[j];
            if (t.Kind != ExternalGuiKind.Texture || t.ClipIndex != e.ClipIndex || t.Width <= 0 || t.Height <= 0 || !PictureLoaded(t.TextureName))
                continue;
            if (t.Y >= e.Y + e.Height || t.Y + t.Height <= e.Y)
                continue;
            found.Add((r.Position.X + (t.X - e.X), t.Width));
        }
        return found;
    }

    /// <summary>Plan 2052: the part of a rectangle a text is drawn in: its width less the pictures drawn over it (<see cref="FreeSpan"/>).</summary>
    private Rect2 NarrowAroundPictures(Rect2 r)
    {
        if (_covers.Count == 0)
            return r;
        var (x, width) = FreeSpan(r.Position.X, r.Size.X, _covers);
        return new Rect2(new Vector2((float)x, (float)r.Position.Y), new Vector2((float)width, (float)r.Size.Y));
    }

    /// <summary>
    /// Plan 2052: the widest horizontal span of [<paramref name="x"/>, x + <paramref name="width"/>] that no covering span takes (the first one on a tie).
    /// When the spans leave none, the whole width is returned: the text is then drawn over them, as nothing else can be done. Pure, shared with the
    /// harness's picture-and-text check.
    /// </summary>
    internal static (double X, double Width) FreeSpan(double x, double width, IEnumerable<(double X, double Width)> covered)
    {
        var cuts = new List<(double Start, double End)>();
        foreach (var c in covered)
        {
            var start = Math.Max(x, c.X);
            var end = Math.Min(x + width, c.X + c.Width);
            if (end > start)
                cuts.Add((start, end));
        }
        if (cuts.Count == 0)
            return (x, width);
        cuts.Sort((a, b) => a.Start.CompareTo(b.Start));
        var best = (X: x, Width: 0.0);
        var cursor = x;
        foreach (var c in cuts)
        {
            if (c.Start - cursor > best.Width)
                best = (cursor, c.Start - cursor);
            cursor = Math.Max(cursor, c.End);
        }
        if (x + width - cursor > best.Width)
            best = (cursor, x + width - cursor);
        return best.Width > 0 ? best : (x, width);
    }

    private void Text(Rect2 r, string text, ExternalGuiElement e, Color color, HorizontalAlignment? align = null)
    {
        if (string.IsNullOrEmpty(text))
            return;
        r = NarrowAroundPictures(r);
        var h = align ?? (e.Alignment % 3) switch { 1 => HorizontalAlignment.Center, 2 => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        if (text.Contains('\n'))
        {
            // Plan 1660: a label of several lines (the aerodynamics mod's Flight Data window is two such columns); DrawString drew only the first.
            var size = SizeOf(e);
            var lines = text.Replace("\r", "").Split('\n');
            // A text that ends in a line break (KIS's info box: three lines, each appended with AppendLine) has no fourth line to centre on.
            var count = lines.Length;
            while (count > 1 && lines[count - 1].Length == 0)
                count--;
            if (count < lines.Length)
                lines = lines[..count];
            // The original's line is about 1.2 times the size (the info box of KIS's inventory window holds three lines of 11 in 45 px); the head's font is
            // taller than that, so the last line fell on the box's edge.
            var step = Math.Min((float)Font.GetHeight(size), size * 1.25f);
            var block = step * lines.Length;
            var top = (e.Alignment / 3) switch
            {
                1 => r.Position.Y + (r.Size.Y - block) * 0.5f,
                2 => r.End.Y - block - 2,
                _ => r.Position.Y + 2 + e.PadTop,
            };
            var ascent = (float)Font.GetAscent(size);
            for (var i = 0; i < lines.Length; i++)
                if (lines[i].Length > 0)
                    Font.DrawString(_target, new Vector2(r.Position.X + 2 + e.PadLeft, top + ascent + i * step), lines[i], h, TextRoom(r, e), size, color);
            return;
        }
        // Plan 2040: a line wider than its element is drawn smaller to fit (down to 7 px), not cut at the element's edge.
        var room = TextRoom(r, e);
        var fitted = FitTextSize(text, SizeOf(e), room);
        Font.DrawString(_target, new Vector2(r.Position.X + 2 + e.PadLeft, Baseline(r, e, fitted)), text, h, room, fitted, color);
        // Plan 2052: where the line was drawn (the alignment within the room, as DrawString aligns it), for the harness's picture check.
        var width = Font.GetStringSize(text, HorizontalAlignment.Left, -1, fitted).X;
        var offset = h switch { HorizontalAlignment.Center => (room - width) / 2, HorizontalAlignment.Right => room - width, _ => 0.0 };
        DrawnTexts[(_drawingWindow, _drawingElement)] = (r.Position.X + 2 + e.PadLeft + offset, width, _textBeside);
    }

    /// <summary>
    /// Plan 2040: the font size a single line of text is drawn at in a room of <paramref name="room"/> px: its own size when it fits, else the largest
    /// size (down to 7 px) at which it does. Kerbal Engineer's title toggles ("ATMOSPHERIC", "COMPACT") are fixed-width controls laid out in the original's
    /// font; in this font they were cut at their edge (plan 2023's cut was a layout width; these widths are the mod's own). The answer is kept per text,
    /// size and room (the window is drawn every frame).
    /// </summary>
    internal static int FitTextSize(string text, int size, float room)
    {
        if (string.IsNullOrEmpty(text) || Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X <= room)
            return size;
        var key = (text, size, (int)Math.Floor(room));
        if (FittedText.TryGetValue(key, out var known))
            return known;
        var fit = size;
        while (fit > 7 && Font.GetStringSize(text, HorizontalAlignment.Left, -1, fit).X > room)
            fit--;
        if (FittedText.Count > 4096)
            FittedText.Clear();
        return FittedText[key] = fit;
    }

    private static readonly Dictionary<(string Text, int Size, int Room), int> FittedText = new();

    /// <summary>
    /// A picture in a rectangle: the element's texture and its part (UV, origin bottom left); a picture the element names without a part (a button's) is
    /// the whole texture. A picture that is not loaded draws its frame.
    /// </summary>
    private void DrawPicture(Rect2 r, ExternalGuiElement e, Color tint)
    {
        var partPicture = PartPictureOf(e.TextureName);
        if ((partPicture ?? ProvidedTexture(e.TextureName) ?? AgencyLogos.Texture(e.TextureName)) is not { } tex)
        {
            Frame(r, UiTheme.GaugeTrack);
            return;
        }
        // Plan 2198: the editor's picture is the whole part (the mod's UV names its own picture's part).
        var part = partPicture is null && e.Uv.Width > 0 && e.Uv.Height > 0 ? e.Uv : (U: 0.0, V: 0.0, Width: 1.0, Height: 1.0);
        // UV origin is bottom left; the loaded picture is top row first.
        var size = tex.GetSize();
        var region = new Rect2((float)part.U * size.X, (1f - (float)(part.V + part.Height)) * size.Y, (float)part.Width * size.X, (float)part.Height * size.Y);
        RenderingServer.CanvasItemAddTextureRectRegion(_target, NonNegative(r), tex.GetRid(), region, tint);
    }

    /// <summary>
    /// Plan 2050: a style's background picture in a rectangle. With no border the picture is stretched over it; with one, its corners and edges keep
    /// their size and the middle is stretched (IMGUI's nine-slice by the style's border, in texture pixels; a border larger than the rectangle is halved).
    /// False when there is no picture to draw (no key, or a picture the provider does not hold).
    /// </summary>
    private bool DrawStyleBackground(Rect2 r, string key, (int Left, int Right, int Top, int Bottom) border, Color tint)
    {
        if (key.Length == 0 || ProvidedTexture(key) is not { } tex || r.Size.X <= 0f || r.Size.Y <= 0f)
            return false;
        var size = tex.GetSize();
        if (size.X <= 0f || size.Y <= 0f)
            return false;
        var (bl, br, bt, bb) = (border.Left, border.Right, border.Top, border.Bottom);
        if (bl + br + bt + bb <= 0)
        {
            RenderingServer.CanvasItemAddTextureRectRegion(_target, NonNegative(r), tex.GetRid(), new Rect2(Vector2.Zero, size), tint);
            return true;
        }
        // The Godot build here is double precision (Vector2 and Rect2 hold doubles), so the cut positions are doubles.
        double[] sx = { 0, bl, size.X - br, size.X };
        double[] sy = { 0, bt, size.Y - bb, size.Y };
        var dl = Math.Min(bl, r.Size.X / 2.0);
        var dr = Math.Min(br, r.Size.X / 2.0);
        var dt = Math.Min(bt, r.Size.Y / 2.0);
        var db = Math.Min(bb, r.Size.Y / 2.0);
        double[] dx = { r.Position.X, r.Position.X + dl, r.End.X - dr, r.End.X };
        double[] dy = { r.Position.Y, r.Position.Y + dt, r.End.Y - db, r.End.Y };
        for (var j = 0; j < 3; j++)
            for (var i = 0; i < 3; i++)
            {
                var src = new Rect2(sx[i], sy[j], sx[i + 1] - sx[i], sy[j + 1] - sy[j]);
                var dst = new Rect2(dx[i], dy[j], dx[i + 1] - dx[i], dy[j + 1] - dy[j]);
                if (src.Size.X <= 0 || src.Size.Y <= 0 || dst.Size.X <= 0 || dst.Size.Y <= 0)
                    continue;
                RenderingServer.CanvasItemAddTextureRectRegion(_target, dst, tex.GetRid(), src, tint);
            }
        return true;
    }

    /// <summary>Plan 2050: a state's text colour of a style look, multiplied by the tint the control is drawn in.</summary>
    private static Color LookColor(ExternalGuiStyle look, int state, Color tint)
    {
        var t = look.Texts[state];
        return new Color((float)t.R, (float)t.G, (float)t.B, (float)t.A) * tint;
    }

    /// <summary>
    /// Plan 2050: the style's picture under a control, in the state the control is in (on, held, hovered, normal). Returns the state drawn, or -1 when the
    /// control has no look or its picture is not drawn (the head then draws its own fill and frame).
    /// </summary>
    private int StyleFill(ExternalGuiElement e, Rect2 r, Color pictureTint)
    {
        if (e.Look is not { } look)
            return -1;
        var hovered = ReferenceEquals(e, _hovered);
        var state = look.Pick(e.Kind == ExternalGuiKind.Toggle && e.Value > 0.5, hovered, hovered && _hoveredHeld);
        return DrawStyleBackground(r, look.Backgrounds[state], look.Border, pictureTint) ? state : -1;
    }

    /// <summary>Plan 2050: a control's text colour in the state its look drew it in; <paramref name="fallback"/> when no look was drawn or it is disabled.</summary>
    private static Color LookText(ExternalGuiElement e, int state, Color fallback, Color tint) =>
        state >= 0 && e.Enabled && e.Look is { } look ? LookColor(look, state, tint) : fallback;

    /// <summary>Plan 2046: whether a control's picture resolves to a texture the head can draw (a provider's picture or an install file).</summary>
    private bool PictureLoaded(string name) => PartPictureOf(name) is not null || ProvidedTexture(name) is not null || AgencyLogos.Texture(name) is not null;

    /// <summary>
    /// Plan 2046: a control's picture and text. A picture with no text fills the control as before (a 3 px inset). A picture with text is a square at the
    /// control's left (its height less 6 px, 3 px in) and the text centred in what is left; a picture that does not load leaves the text alone, as an
    /// unnamed picture never drew a frame of its own in a control with text. A disabled control's picture is dimmed, as its text is.
    /// </summary>
    private void ContentIn(Rect2 r, ExternalGuiElement e, Color textColor, Color pictureTint, HorizontalAlignment align)
    {
        if (e.TextureName.Length == 0)
        {
            Text(r, e.Text, e, textColor, align);
            return;
        }
        if (string.IsNullOrEmpty(e.Text))
        {
            DrawPicture(new Rect2(r.Position + new Vector2(3, 3), r.Size - new Vector2(6, 6)), e, pictureTint);
            return;
        }
        var side = Math.Max(0f, r.Size.Y - 6f);
        // Plan 2052: a text that does not fit beside the picture even at the smallest size is drawn alone (it was drawn over the picture, as the centred
        // text overflowed both sides of its room).
        var restRoom = r.Size.X - side - 6f - 4 - e.PadLeft - e.PadRight;
        var tooNarrow = !e.Text.Contains('\n') && Font.GetStringSize(e.Text, HorizontalAlignment.Left, -1, 7).X > restRoom;
        if (!PictureLoaded(e.TextureName) || side < 8f || side + 14f > r.Size.X || tooNarrow)
        {
            Text(r, e.Text, e, textColor, align);
            return;
        }
        DrawPicture(new Rect2(r.Position + new Vector2(3, 3), new Vector2(side, side)), e, pictureTint);
        var rest = new Rect2(r.Position + new Vector2(side + 6f, 0), new Vector2(r.Size.X - side - 6f, r.Size.Y));
        _textBeside = true;
        Text(rest, e.Text, e, textColor, HorizontalAlignment.Center);
        _textBeside = false;
    }

    private void DrawElement(ExternalGuiElement e, Rect2 r)
    {
        var tint = Tint(e);
        var text = e.Enabled ? UiTheme.Text * new Color(1, 1, 1, tint.A) : UiTheme.TextDisabled;
        // A disabled control's picture is dimmed to half, as its text is greyed (the mod's GUI.enabled false).
        var pictureTint = e.Enabled ? tint : new Color(0.5f, 0.5f, 0.5f, tint.A * 0.5f);
        switch (e.Kind)
        {
            case ExternalGuiKind.Label:
                // Plan 2050: a label whose style paints a background draws it first (its text keeps the label's own colour).
                StyleFill(e, r, pictureTint);
                Text(r, e.Text, e, e.Enabled ? tint * UiTheme.Text : UiTheme.TextDisabled);
                break;
            case ExternalGuiKind.Box:
            {
                // Plan 2050: a box whose style paints a background is drawn with it (in place of the fill and frame below).
                var state = StyleFill(e, r, pictureTint);
                if (state < 0)
                {
                    // A box styled as a button is a filled bar (a mod draws gauges this way); otherwise a frame.
                    if (e.Style == "button")
                        Rect(r, tint * new Color(0.55f, 0.65f, 0.75f));
                    else if (e.Style == "window" && string.IsNullOrEmpty(e.Text))
                    {
                        // Plan 2360: a panel in the skin's window style (a layout area a mod draws its window in) is a window: the head's opaque
                        // window fill and outline, as a mod window's frame (the control fill let what lies under it show through).
                        Rect(r, new Color(UiTheme.WindowBg.R, UiTheme.WindowBg.G, UiTheme.WindowBg.B, 1f));
                        Frame(r, UiTheme.Outline);
                    }
                    else if (!ExternalGuiPaint.DrawsNoFrame(e.Kind, hasLook: false, e.Text, e.TextureName, e.Style))
                    {
                        // Plan 2086: a box with no text, picture or background (a spacer) draws no frame.
                        Rect(r, UiTheme.ControlBg * tint);
                        Frame(r, UiTheme.GaugeTrack);
                    }
                }
                Text(r, e.Text, e, LookText(e, state, text, tint), HorizontalAlignment.Center);
                break;
            }
            case ExternalGuiKind.Button:
            {
                // Plan 2050: a button whose style paints a background (in the state the pointer puts it in) is drawn with it, its text in the state's colour.
                var state = StyleFill(e, r, pictureTint);
                if (state < 0 && e.Style != "label" && !ExternalGuiPaint.DrawsNoFrame(e.Kind, hasLook: false, e.Text, e.TextureName))
                {
                    Rect(r, UiTheme.ControlBg * tint);
                    Frame(r, UiTheme.GaugeTrack);
                }
                // Plan 2023: a button with a picture and no text draws the picture inside its frame (a 3 px inset), as the original's image buttons do.
                // Plan 2046: with text as well, the picture is at the left and the text beside it (ContentIn).
                ContentIn(r, e, LookText(e, state, text, tint), pictureTint, e.Style == "label" ? HorizontalAlignment.Left : HorizontalAlignment.Center);
                break;
            }
            case ExternalGuiKind.Toggle:
            {
                var on = e.Value > 0.5;
                // Plan 2046: a toggle with a picture is drawn as a button (filled when on): a picture toggle drew nothing at all (Kerbal Alarm Clock's
                // blank toggles beside its alarm list).
                if (string.IsNullOrEmpty(e.Text) || e.Width <= 40 || e.TextureName.Length > 0)
                {
                    // A toggle drawn as a button (its text inside it). Plan 2050: its style's picture (on, held or hovered) replaces the fill and frame.
                    var state = StyleFill(e, r, pictureTint);
                    if (state < 0)
                    {
                        Rect(r, on ? UiTheme.AccentFill : UiTheme.ControlBg);
                        Frame(r, on ? UiTheme.Outline : UiTheme.GaugeTrack);
                    }
                    ContentIn(r, e, LookText(e, state, text, tint), pictureTint, HorizontalAlignment.Center);
                }
                else
                {
                    var box = new Rect2(r.Position + new Vector2(0, (r.Size.Y - 14) * 0.5f), new Vector2(14, 14));
                    Rect(box, on ? UiTheme.Accent : UiTheme.ControlBg);
                    Frame(box, UiTheme.GaugeTrack);
                    Text(new Rect2(r.Position + new Vector2(18, 0), r.Size - new Vector2(18, 0)), e.Text, e, text, HorizontalAlignment.Left);
                }
                break;
            }
            case ExternalGuiKind.Slider:
            {
                var f = Fraction(e);
                if (e.Vertical)
                {
                    var x = r.Position.X + r.Size.X * 0.5f;
                    Line(new Vector2(x, r.Position.Y), new Vector2(x, r.End.Y), UiTheme.GaugeTrack, 3f);
                    Rect(new Rect2(new Vector2(r.Position.X, r.Position.Y + f * (r.Size.Y - 10)), new Vector2(r.Size.X, 10)), UiTheme.Accent);
                }
                else
                {
                    var y = r.Position.Y + Math.Min(r.Size.Y * 0.5f, 6f);
                    Line(new Vector2(r.Position.X, y), new Vector2(r.End.X, y), UiTheme.GaugeTrack, 3f);
                    Rect(new Rect2(new Vector2(r.Position.X + f * (r.Size.X - 10), y - 5), new Vector2(10, 10)), e.Enabled ? UiTheme.Accent : UiTheme.TextDisabled);
                }
                break;
            }
            case ExternalGuiKind.TextField:
            case ExternalGuiKind.TextArea:
            {
                var focused = _typing is { } t && t.Key == e.Key;
                Rect(r, UiTheme.BezelBg);
                Frame(r, focused ? UiTheme.Outline : UiTheme.GaugeTrack);
                var shown = focused ? _typing!.Value.Text : e.Text;
                var size = SizeOf(e);
                var (selStart, selLength) = focused ? ExternalGuiTextEdit.Selection(shown, _typing!.Value.Cursor, _typing.Value.Anchor) : (0, 0);
                if (e.Kind == ExternalGuiKind.TextArea)
                {
                    // Plan 1621: a text area wraps at its width and keeps its line breaks; lines below its bottom are cut.
                    var lineHeight = size + 4f;
                    var lines = ExternalGuiTextEdit.Wrap(shown, Math.Max(1.0, r.Size.X - 4), s => Font.GetStringSize(s, HorizontalAlignment.Left, -1, size).X);
                    var cursor = focused ? Math.Clamp(_typing!.Value.Cursor, 0, shown.Length) : -1;
                    for (var i = 0; i < lines.Count; i++)
                    {
                        var (start, length) = lines[i];
                        var top = r.Position.Y + 2 + i * lineHeight;
                        if (top + lineHeight > r.End.Y + 1)
                            break;
                        var piece = shown.Substring(start, length);
                        Highlight(shown, start, length, selStart, selLength, r.Position.X + 2, top, lineHeight, size);
                        Font.DrawString(_target, new Vector2(r.Position.X + 2, top + size), piece, HorizontalAlignment.Left, -1, size, text);
                        var lastLine = i == lines.Count - 1 || lines[i + 1].Start > cursor;
                        if (cursor >= start && cursor <= start + length && lastLine)
                        {
                            var x = Math.Min(r.Position.X + 2 + Font.GetStringSize(shown.Substring(start, cursor - start), HorizontalAlignment.Left, -1, size).X, r.End.X - 2);
                            Line(new Vector2(x, top), new Vector2(x, top + lineHeight - 2), UiTheme.Text, 1f);
                            cursor = -1;
                        }
                    }
                    break;
                }
                Highlight(shown, 0, shown.Length, selStart, selLength, r.Position.X + 2, Baseline(r, e) - size, size + 4f, size);
                Text(r, shown, e, text, HorizontalAlignment.Left);
                if (focused)
                {
                    // The cursor: a bar after the characters before it.
                    var cursor = Math.Clamp(_typing!.Value.Cursor, 0, shown.Length);
                    var y = Baseline(r, e);
                    // Text wider than the field is cut, not scrolled [H]: the bar stays inside the field.
                    var x = Math.Min(r.Position.X + 2 + Font.GetStringSize(shown[..cursor], HorizontalAlignment.Left, -1, size).X, r.End.X - 2);
                    Line(new Vector2(x, y - size), new Vector2(x, y + 2), UiTheme.Text, 1f);
                }
                break;
            }
            case ExternalGuiKind.Texture:
                DrawPicture(r, e, tint);
                break;
            case ExternalGuiKind.ScrollView:
                if (e.ContentHeight > e.Height + 0.5)
                {
                    var track = new Rect2(new Vector2(r.End.X - 6, r.Position.Y), new Vector2(6, r.Size.Y));
                    Rect(track, UiTheme.ControlBg);
                    var share = (float)(e.Height / e.ContentHeight);
                    var at = (float)(e.ScrollY / Math.Max(1, e.ContentHeight - e.Height));
                    Rect(new Rect2(track.Position + new Vector2(0, at * track.Size.Y * (1 - share)), new Vector2(6, track.Size.Y * share)), UiTheme.GaugeTrack);
                }
                break;
            case ExternalGuiKind.Toolbar:
            {
                var n = Math.Max(1, e.Choices.Count);
                var cols = Math.Max(1, e.Columns);
                var rows = (n + cols - 1) / cols;
                var cell = new Vector2(r.Size.X / cols, r.Size.Y / rows);
                for (var i = 0; i < e.Choices.Count; i++)
                {
                    var c = new Rect2(r.Position + new Vector2(i % cols * cell.X, i / cols * cell.Y), cell - new Vector2(2, 2));
                    var sel = (int)Math.Round(e.Value) == i;
                    Rect(c, sel ? UiTheme.AccentFill : UiTheme.ControlBg);
                    Text(c, e.Choices[i], e, text, HorizontalAlignment.Center);
                }
                break;
            }
        }
    }

    /// <summary>Plan 1621: the selection's part of one line (<paramref name="start"/>, <paramref name="length"/> in the text) as a filled band.</summary>
    private void Highlight(string text, int start, int length, int selStart, int selLength, double x, double top, double height, int size)
    {
        if (selLength <= 0)
            return;
        var a = Math.Max(start, selStart);
        var b = Math.Min(start + length, selStart + selLength);
        if (b <= a)
            return;
        var x0 = x + Font.GetStringSize(text.Substring(start, a - start), HorizontalAlignment.Left, -1, size).X;
        var x1 = x + Font.GetStringSize(text.Substring(start, b - start), HorizontalAlignment.Left, -1, size).X;
        Rect(new Rect2(new Vector2(x0, top), new Vector2(x1 - x0, height)), UiTheme.AccentFill);
    }

    private static float Fraction(ExternalGuiElement e)
    {
        var span = e.Max - e.Min;
        return Math.Abs(span) < 1e-12 ? 0f : (float)Math.Clamp((e.Value - e.Min) / span, 0, 1);
    }

    // ---- input -----------------------------------------------------------------------------------------------------------------

    private static void Send(ExternalGuiInput input) => ExternalModules.Provider?.GuiInput(input);

    /// <summary>
    /// The topmost window under <paramref name="p"/> and its topmost control there, if any (a control outside its scroll view's viewport is not hit).
    /// Plan 2028: a screen layer has no frame, so it takes a press only on one of its own controls (MechJeb's menu tab, drawn at the top of the screen
    /// outside any window: the layer's origin is the screen's, and a press on empty screen falls through to the windows and the scene beneath).
    /// </summary>
    private (ExternalGuiWindow? Window, ExternalGuiElement? Element) Hit(Vector2 p)
    {
        for (var i = _windows.Count - 1; i >= 0; i--)
        {
            var w = _windows[i];
            if (!w.Screen && !Contains(w, p))
                continue;
            var origin = w.Screen ? Vector2.Zero : new Vector2((float)w.X, (float)w.Y);
            var local = p - origin;
            for (var j = w.Elements.Count - 1; j >= 0; j--)
            {
                var e = w.Elements[j];
                if (e.Key.Length == 0 || e.Kind == ExternalGuiKind.ScrollView || !e.Enabled || !InClip(w, e))
                    continue;
                if (e.ClipIndex >= 0 && e.ClipIndex < w.Elements.Count && !ClipRect(w, origin, w.Elements[e.ClipIndex]).HasPoint(p))
                    continue;
                if (local.X >= e.X && local.X < e.X + e.Width && local.Y >= e.Y && local.Y < e.Y + e.Height)
                    return (w, e);
            }
            if (!w.Screen)
                return (w, null);
        }
        return (null, null);
    }

    /// <summary>True from a press the mod was sent (a press on a window's area that is no keyed control) until the button comes up.</summary>
    private bool _pressSent;
    /// <summary>The mouse button of the press the mod was sent (0 left, 1 right, 2 middle).</summary>
    private int _pressButton;

    /// <summary>
    /// The button came up at <paramref name="p"/> after a press sent to the mod: the mod gets the mouse up in the window under the pointer (a slot of
    /// another window takes a carried item dropped on it), or at the screen when none is (a drop in the world).
    /// </summary>
    private void ReleasePress(Vector2 p)
    {
        if (!_pressSent)
            return;
        _pressSent = false;
        var (w, _) = Hit(p);
        if (w is not null && !w.Screen)
            Send(new ExternalGuiInput(ExternalGuiInputKind.Press, "", p.X - w.X, p.Y - w.Y, "up", w.Id, w.Owner, _pressButton));
        else
            Send(new ExternalGuiInput(ExternalGuiInputKind.Press, "", p.X, p.Y, "up", -1, "", _pressButton));
    }

    /// <summary>Plan 2132: asked when a press lands on a (non-screen) window: true when the scene took it as the drop of a carried part (the editor's hand).</summary>
    public Func<ExternalGuiWindow, bool>? HandDrop { get; set; }

    /// <summary>
    /// A right (1) or middle (2) button down at <paramref name="p"/>: sent to the mod as a mouse down of that button in the window under the pointer
    /// (KIS's inventory slot reads <c>Event.current.button == 1</c> to open the item's menu); it never starts a window drag. True when a window took it.
    /// </summary>
    public bool PressOther(Vector2 p, int mouse)
    {
        var (w, _) = Hit(p);
        if (w is null || w.Screen || ExternalModules.Provider is null)
            return false;
        CommitTyping();
        ToFront(w);
        Send(new ExternalGuiInput(ExternalGuiInputKind.Press, "", p.X - w.X, p.Y - w.Y, "", w.Id, w.Owner, mouse));
        _pressSent = true;
        _pressButton = mouse;
        Redraw();
        return true;
    }

    /// <summary>A click (or drag) at <paramref name="p"/>; true when a window took it. Public so the harness can press a control as a player does.</summary>
    public bool Press(Vector2 p)
    {
        var (w, e) = Hit(p);
        // Plan 2036 (harness diagnostic): what this press hit and whether it was on a close X.
        LastPressNote = $"p={p.X:F0},{p.Y:F0} hit={w?.Owner ?? "none"}|{w?.Id} at {w?.X:F0},{w?.Y:F0} {w?.Width:F0}x{w?.Height:F0} element={e?.Kind} close={w is not null && OnCloseBox(w, p)}";
        // Plan 2036: the close X takes the press (it is not a control of the window, and it does not start a drag).
        if (w is not null && OnCloseBox(w, p))
        {
            CommitTyping();
            ExternalModules.Provider?.GuiClose(w.Owner, w.Id);
            return true;
        }
        if (e is null || e.Kind is not (ExternalGuiKind.TextField or ExternalGuiKind.TextArea))
            CommitTyping();
        if (w is null)
            return false;
        // Plan 2132: a part carried in the editor and released on a window: the scene may take it (KIS's inventory window takes a part dropped on it).
        if (!w.Screen && HandDrop is { } handDrop && handDrop(w))
            return true;
        if (!w.Screen)
            ToFront(w);
        if (e is null)
        {
            // Plan 2014: a scroll view's track takes the press (the view itself is never the hit control).
            if (PressScrollTrack(w, p))
                return true;
            // The press is the mod's first: a control that reads the mouse event (KIS's inventory slot) uses it, and the window's drag area
            // (GUI.DragWindow, drawn after the controls) takes only a press no control used, as the engine does. Before this the layer started
            // the drag on every press that hit no keyed control, so a press on a slot moved the window and KIS never saw the mouse.
            if (!w.Screen && ExternalModules.Provider is { } provider)
            {
                Send(new ExternalGuiInput(ExternalGuiInputKind.Press, "", p.X - w.X, p.Y - w.Y, "", w.Id, w.Owner, 0));
                _pressSent = true;
                _pressButton = 0;
                if (w.Draggable && provider.GuiPressStartsDrag)
                    _dragging = (w.Owner, w.Id);
                return true;
            }
            if (w.Draggable)
                _dragging = (w.Owner, w.Id);
            return true;
        }
        switch (e.Kind)
        {
            case ExternalGuiKind.Button:
            case ExternalGuiKind.Toggle:
                Send(new ExternalGuiInput(ExternalGuiInputKind.Click, e.Key));
                break;
            case ExternalGuiKind.Slider:
                _slider = (w, e);
                SlideTo(p);
                break;
            case ExternalGuiKind.TextField:
            case ExternalGuiKind.TextArea:
                // Focus with the cursor at the end (the provider's field takes the focus too).
                _typing = (e.Key, e.Text, e.Text.Length, (int)e.Max, -1, e.Kind == ExternalGuiKind.TextArea);
                Send(new ExternalGuiInput(ExternalGuiInputKind.Click, e.Key));
                GrabFocus();
                break;
            case ExternalGuiKind.Toolbar:
            {
                var cols = Math.Max(1, e.Columns);
                var rows = Math.Max(1, (e.Choices.Count + cols - 1) / cols);
                var local = p - new Vector2((float)(w.X + e.X), (float)(w.Y + e.Y));
                var index = (int)(local.Y / (e.Height / rows)) * cols + (int)(local.X / (e.Width / cols));
                Send(new ExternalGuiInput(ExternalGuiInputKind.Value, e.Key, index));
                break;
            }
        }
        Redraw();
        return true;
    }

    /// <summary>
    /// Plan 2014: a press on a scroll view's track (its right edge, where the scroll bar is drawn) starts a drag of the thumb: the view's scroll follows
    /// the pointer, the thumb's travel being the track less the thumb (as drawn). True when the press took a track.
    /// </summary>
    private bool PressScrollTrack(ExternalGuiWindow w, Vector2 p)
    {
        var origin = new Vector2((float)w.X, (float)w.Y);
        for (var i = w.Elements.Count - 1; i >= 0; i--)
        {
            var e = w.Elements[i];
            if (e.Kind != ExternalGuiKind.ScrollView || e.ContentHeight <= e.Height + 0.5 || e.Key.Length == 0)
                continue;
            var track = new Rect2(origin + new Vector2((float)(e.X + e.Width - TrackWidth), (float)e.Y), new Vector2(TrackWidth, (float)e.Height));
            if (!track.HasPoint(p) || (e.ClipIndex >= 0 && e.ClipIndex < w.Elements.Count && !ClipRect(w, origin, w.Elements[e.ClipIndex]).HasPoint(p)))
                continue;
            _scrollDrag = new ScrollDrag(e.Key, e.ScrollX, e.ScrollY, e.ContentHeight - e.Height, e.Height * (1 - e.Height / e.ContentHeight), p.Y);
            _pendingScroll = (e.Key, e.ScrollY);
            return true;
        }
        return false;
    }

    /// <summary>Plan 2014: the width of a scroll view's track, px (the bar drawn at its right edge).</summary>
    private const float TrackWidth = 6f;

    /// <summary>Plan 2014: a scroll drag: the view, its scroll at the press, the scroll's range, the thumb's travel and the pointer's Y at the press.</summary>
    private readonly record struct ScrollDrag(string Key, double ScrollX, double StartY, double Range, double Travel, double PressY);

    private ScrollDrag? _scrollDrag;

    /// <summary>Plan 2014: the scroll of the dragged view follows the pointer (the travel of the thumb maps to the scroll's range).</summary>
    private void DragScroll(Vector2 p)
    {
        if (_scrollDrag is not { } d || d.Travel <= 0.5)
            return;
        var y = Math.Clamp(d.StartY + (p.Y - d.PressY) * d.Range / d.Travel, 0.0, Math.Max(0.0, d.Range));
        _pendingScroll = (d.Key, y);
        Send(new ExternalGuiInput(ExternalGuiInputKind.Scroll, d.Key, d.ScrollX, y));
    }

    private void SlideTo(Vector2 p)
    {
        if (_slider is not { } s)
            return;
        var (w, e) = s;
        var local = p - new Vector2((float)(w.X + e.X), (float)(w.Y + e.Y));
        var f = e.Vertical ? Math.Clamp(local.Y / (float)Math.Max(1, e.Height), 0f, 1f) : Math.Clamp(local.X / (float)Math.Max(1, e.Width), 0f, 1f);
        Send(new ExternalGuiInput(ExternalGuiInputKind.Value, e.Key, e.Min + f * (e.Max - e.Min)));
    }

    private void CommitTyping() => _typing = null;

    /// <summary>Plan 1619: the focused text field's text and cursor (null: none), for the harness.</summary>
    public (string Text, int Cursor)? Typing => _typing is { } t ? (t.Text, t.Cursor) : null;

    /// <summary>Plan 1619: one key for the focused text field; true when one took it. Public so the harness can type as a player does.</summary>
    public bool Key(InputEventKey key)
    {
        if (_typing is not { } t || !key.Pressed)
            return false;
        var ctrl = key.CtrlPressed || key.MetaPressed;
        // Plan 1621: a text area takes Enter as a line break; Escape (and Enter in a one-line field) ends the edit.
        if (key.Keycode is Godot.Key.Escape || (!t.Multiline && key.Keycode is Godot.Key.Enter or Godot.Key.KpEnter))
        {
            CommitTyping();
            Redraw();
            return true;
        }
        (string Text, int Cursor)? replaced = null;
        var anchor = -1;
        if (ctrl && key.Keycode == Godot.Key.A)
        {
            _typing = t with { Cursor = t.Text.Length, Anchor = 0 };
            Redraw();
            return true;
        }
        if (ctrl && key.Keycode is Godot.Key.C or Godot.Key.X)
        {
            var selected = ExternalGuiTextEdit.Selected(t.Text, t.Cursor, t.Anchor);
            if (selected.Length > 0)
                DisplayServer.ClipboardSet(selected);
            if (key.Keycode == Godot.Key.X && selected.Length > 0)
                replaced = ExternalGuiTextEdit.Replace(t.Text, t.Cursor, t.Anchor, "", t.Multiline, t.MaxLength);
            else
                return true;
        }
        else if (ctrl && key.Keycode == Godot.Key.V)
            replaced = ExternalGuiTextEdit.Replace(t.Text, t.Cursor, t.Anchor, DisplayServer.ClipboardGet(), t.Multiline, t.MaxLength);
        else if (t.Multiline && key.Keycode is Godot.Key.Enter or Godot.Key.KpEnter)
            replaced = ExternalGuiTextEdit.Replace(t.Text, t.Cursor, t.Anchor, "\n", true, t.MaxLength);
        else if (key.ShiftPressed && key.Keycode is Godot.Key.Left or Godot.Key.Right or Godot.Key.Home or Godot.Key.End)
            anchor = t.Anchor >= 0 ? t.Anchor : t.Cursor; // a shifted move extends the selection
        else if (t.Anchor >= 0 && key.Keycode is Godot.Key.Backspace or Godot.Key.Delete)
            replaced = ExternalGuiTextEdit.Replace(t.Text, t.Cursor, t.Anchor, "", t.Multiline, t.MaxLength);
        else if (t.Anchor >= 0 && !ctrl && key.Unicode >= 32)
            replaced = ExternalGuiTextEdit.Replace(t.Text, t.Cursor, t.Anchor, ((char)key.Unicode).ToString(), t.Multiline, t.MaxLength);
        if (replaced is { } done)
        {
            _typing = (t.Key, done.Text, done.Cursor, t.MaxLength, -1, t.Multiline);
            if (done.Text != t.Text || done.Cursor != t.Cursor)
                Send(new ExternalGuiInput(ExternalGuiInputKind.Text, t.Key, done.Cursor, Text: done.Text));
            Redraw();
            return true;
        }
        if (ctrl)
            return true;
        ExternalGuiTextEdit.EditKey? edit = key.Keycode switch
        {
            Godot.Key.Backspace => ExternalGuiTextEdit.EditKey.Backspace,
            Godot.Key.Delete => ExternalGuiTextEdit.EditKey.Delete,
            Godot.Key.Left => ExternalGuiTextEdit.EditKey.Left,
            Godot.Key.Right => ExternalGuiTextEdit.EditKey.Right,
            Godot.Key.Home => ExternalGuiTextEdit.EditKey.Home,
            Godot.Key.End => ExternalGuiTextEdit.EditKey.End,
            _ => null,
        };
        (string Text, int Cursor) next;
        if (edit is { } k)
            next = ExternalGuiTextEdit.Apply(t.Text, t.Cursor, k);
        else if (key.Unicode >= 32)
            next = ExternalGuiTextEdit.Type(t.Text, t.Cursor, (char)key.Unicode, t.MaxLength);
        else
            return true;
        _typing = (t.Key, next.Text, next.Cursor, t.MaxLength, anchor, t.Multiline);
        if (next.Text != t.Text || next.Cursor != t.Cursor)
            Send(new ExternalGuiInput(ExternalGuiInputKind.Text, t.Key, next.Cursor, Text: next.Text));
        Redraw();
        return true;
    }

    /// <summary>Plan 2047 (harness diagnostic): how many input events the layer's GUI input got, and the last one's text.</summary>
    internal static int GuiInputCount;
    internal static string LastGuiInputNote = "";

    /// <summary>
    /// Plan 2047: a press on one of a screen-level mod control (MechJeb's "MechJeb" tab, drawn at the top of the screen outside any window) is taken
    /// before the GUI routing. The routing gave a pushed click at the tab to the controls of the HUD, so the tab never got its press (the owner's
    /// "does nothing" at the top of the screen, in the editor and in flight). Only the screen layer's own controls are taken here; windows and the
    /// rest of the head keep the routing they had.
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } down && HitsScreenControl(down.Position))
        {
            if (Press(down.Position))
                GetViewport().SetInputAsHandled();
        }
        // Plan 2146: a button that went down in the world (KIS's grab: a part picked up with G held and carried over the person's window) comes up over a
        // window. The engine's GUI sees every mouse up wherever the press began, and an empty slot takes the carried part on its up. The viewport routes an up
        // to the control that took the press, so with a world press nothing reaches this layer's _GuiInput; it is taken here. A press the layer sent has its
        // up in _GuiInput (ReleasePress). Only a window takes it: the world's own release reaches the mods' Update through the physical buttons.
        else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } up && !_pressSent && Hit(up.Position) is { Item1: { Screen: false } w })
            Send(new ExternalGuiInput(ExternalGuiInputKind.Press, "", up.Position.X - w.X, up.Position.Y - w.Y, "up", w.Id, w.Owner, 0));
    }

    /// <summary>Plan 2047: true when a screen layer's enabled control holds <paramref name="p"/> (the same test as <see cref="Hit"/>).</summary>
    private bool HitsScreenControl(Vector2 p)
    {
        foreach (var w in _windows)
        {
            if (!w.Screen)
                continue;
            foreach (var e in w.Elements)
                if (e.Key.Length > 0 && (e.Kind == ExternalGuiKind.Button || e.Kind == ExternalGuiKind.Toggle) && e.Enabled && InClip(w, e)
                    && (e.ClipIndex < 0 || e.ClipIndex >= w.Elements.Count || ClipRect(w, Vector2.Zero, w.Elements[e.ClipIndex]).HasPoint(p))
                    && p.X >= e.X && p.X < e.X + e.Width && p.Y >= e.Y && p.Y < e.Y + e.Height)
                    return true;
        }
        return false;
    }

    public override void _GuiInput(InputEvent @event)
    {
        GuiInputCount++;
        LastGuiInputNote = @event.AsText();
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } down:
                if (Press(down.Position))
                    AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right or MouseButton.Middle, Pressed: true } other:
                if (PressOther(other.Position, other.ButtonIndex == MouseButton.Right ? 1 : 2))
                    AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right or MouseButton.Middle, Pressed: false } otherUp:
                if (_pressSent && _pressButton == (otherUp.ButtonIndex == MouseButton.Right ? 1 : 2))
                    ReleasePress(otherUp.Position);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } up:
                _slider = null;
                _dragging = null;
                _scrollDrag = null;
                ReleasePress(up.Position);
                break;
            case InputEventMouseButton { Pressed: true } wheel when wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown:
                Wheel(wheel.Position, wheel.ButtonIndex == MouseButton.WheelUp ? -30f : 30f);
                AcceptEvent();
                break;
            case InputEventMouseMotion motion:
                if (_slider is not null)
                    SlideTo(motion.Position);
                else if (_scrollDrag is not null)
                    DragScroll(motion.Position);
                else if (_dragging is { } d)
                    Send(new ExternalGuiInput(ExternalGuiInputKind.Move, "", motion.Relative.X, motion.Relative.Y, WindowId: d.Id, Owner: d.Owner));
                break;
            case InputEventKey key when _typing is not null:
                if (Key(key))
                    AcceptEvent();
                break;
        }
    }

    /// <summary>Plan 2012: the scroll offset the last wheel notch asked for, until the windows change (see <see cref="Wheel"/>).</summary>
    private (string Key, double Y)? _pendingScroll;

    private void Wheel(Vector2 p, float dy)
    {
        var (w, _) = Hit(p);
        if (w is null)
            return;
        var local = p - new Vector2((float)w.X, (float)w.Y);
        for (var i = w.Elements.Count - 1; i >= 0; i--)
        {
            var e = w.Elements[i];
            if (e.Kind != ExternalGuiKind.ScrollView || local.X < e.X || local.X >= e.X + e.Width || local.Y < e.Y || local.Y >= e.Y + e.Height)
                continue;
            // Plan 2012: the notches of one burst add up. The view's ScrollY only changes when the mod's next input pass answers, so a second notch
            // before that started from the same offset and the view moved one notch for five; the pending offset is the base until the windows change.
            var from = _pendingScroll is { } pending && pending.Key == e.Key ? pending.Y : e.ScrollY;
            var y = Math.Clamp(from + dy, 0, Math.Max(0, e.ContentHeight - e.Height));
            _pendingScroll = (e.Key, y);
            Send(new ExternalGuiInput(ExternalGuiInputKind.Scroll, e.Key, e.ScrollX, y));
            return;
        }
    }
}
