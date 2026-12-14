// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Plan 1617 (ADR-020): the recorder behind the immediate-mode GUI stand-in. Not a loader literal (no mod refers to it). A GUI pass is one call of
// every live behaviour's OnGUI; each GUI/GUILayout call appends a drawn element to the window being drawn, in window coordinates, and returns the
// answer the head queued for that control since the last pass (a click, a new value, new text, a scroll, a window move). Controls are keyed by their
// window and the order they are drawn in, which is how the engine itself tells controls apart (a control id from call order, script reference
// "GUIUtility.GetControlID") [P]. The engine calls OnGUI several times a frame, one pass per event (documented: Event, EventType, OnGUI) [P]: a Layout
// pass, then a Repaint pass that shows the window; each queued input is its own pass, with a Layout pass before it. Plan 1987 (the order and the event
// types of those passes; the layout pass records nothing the head reads, and only an input pass answers the queued input).
namespace Periapsis.ModHost.Native.Gui
{
    /// <summary>What a drawn element is.</summary>
    public enum GuiElementKind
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

    /// <summary>One drawn element, in its window's coordinates (pixels, origin top left, y down).</summary>
    public sealed class GuiElement
    {
        public GuiElementKind Kind;
        public float X;
        public float Y;
        public float Width;
        public float Height;
        public string Text = "";
        /// <summary>A toggle's state, a slider's value, a toolbar's selection.</summary>
        public float Value;
        public float Min;
        public float Max;
        public bool Vertical;
        /// <summary>The key a head answers this control by (empty for a label, box or texture).</summary>
        public string Key = "";
        public string Style = "";
        public int FontSize;
        public bool Bold;
        public int Alignment;
        /// <summary>The tint (<c>GUI.color</c> times the style's text colour for text), RGBA 0..1.</summary>
        public float R = 1f, G = 1f, B = 1f, A = 1f;
        public bool Enabled = true;
        /// <summary>A texture's name (a database path) and the part of it drawn (UV, origin bottom left).</summary>
        public string TextureName = "";
        public float U, V, UWidth = 1f, VHeight = 1f;
        /// <summary>Plan 1625: the texture object itself (the host publishes its pixels when it has any), or null.</summary>
        public Texture2D TextureObject;
        /// <summary>Plan 1901: a render texture drawn (KIS's item icons: a camera's picture), or null; the host publishes its pixels.</summary>
        public RenderTexture TextureRender;
        /// <summary>The scroll view this element is inside (index into the window's elements), or -1.</summary>
        public int ClipIndex = -1;
        /// <summary>A scroll view's content size and scroll position.</summary>
        public float ContentWidth, ContentHeight, ScrollX, ScrollY;
        /// <summary>A toolbar's choices.</summary>
        public string[] Choices = Array.Empty<string>();
        public int Columns = 1;
        /// <summary>Plan 2049: the padding of the style the element was drawn with (window units): the text's inset in the element.</summary>
        public int PadLeft, PadRight, PadTop, PadBottom;
        /// <summary>Plan 2049: a label whose text the layout wrapped to its width (<c>GUILayout.Label</c>); its text holds the wrapped lines.</summary>
        public bool Wrapped;
        /// <summary>Plan 2049: a control laid out in a horizontal group (a row of controls beside each other).</summary>
        public bool InRow;
        /// <summary>
        /// Plan 2325: the control's rectangle came from the layout (<c>GUILayout</c>, <c>GUILayoutUtility.GetRect</c>), not from the mod's own
        /// <c>GUI.*(Rect)</c> call. A stretched scroll view moves the layout items after it and leaves the others where the mod drew them.
        /// </summary>
        public bool FromLayout;
        /// <summary>Plan 2050: what the style the element was drawn with paints (its backgrounds per state, text colours, border), or null.</summary>
        public GuiStyleLook Look;

        /// <summary>Plan 1960: every field back to a new element's default, so a pooled element can be drawn again (keep in step with the fields above).</summary>
        internal void Reset()
        {
            Kind = default;
            X = Y = Width = Height = 0f;
            Text = "";
            Value = Min = Max = 0f;
            Vertical = false;
            Key = "";
            Style = "";
            FontSize = 0;
            Bold = false;
            Alignment = 0;
            R = G = B = A = 1f;
            Enabled = true;
            TextureName = "";
            U = V = 0f;
            UWidth = VHeight = 1f;
            TextureObject = null;
            TextureRender = null;
            ClipIndex = -1;
            ContentWidth = ContentHeight = ScrollX = ScrollY = 0f;
            Choices = Array.Empty<string>();
            Columns = 1;
            PadLeft = PadRight = PadTop = PadBottom = 0;
            Wrapped = false;
            InRow = false;
            FromLayout = false;
            Look = null;
        }
    }

    /// <summary>One window (or the screen, id <see cref="GuiRecorder.ScreenWindowId"/>) of one pass.</summary>
    public sealed class GuiWindow
    {
        public int Id;
        public float X, Y, Width, Height;
        public string Title = "";
        /// <summary>Plan 2034: the height of the title strip at the window's top (the style's top padding, at least 20); the head draws the title in it.</summary>
        public float TitleStrip = 20f;
        /// <summary>Plan 2050: the window style's look (its background and title colour), or null when the style paints nothing (the head's own frame).</summary>
        public GuiStyleLook Look;
        public bool Draggable;
        public string Owner = "";
        public List<GuiElement> Elements { get; } = new List<GuiElement>();
    }

    /// <summary>What a head queues for a control or a window.</summary>
    public enum GuiAnswerKind
    {
        Click,
        Value,
        Text,
        Scroll,
    }

    public static class GuiRecorder
    {
        public const int ScreenWindowId = int.MinValue;

        private static readonly Dictionary<string, (GuiAnswerKind Kind, float A, float B, string Text)> Answers = new();
        private static readonly Dictionary<(string Owner, int Id), (float Dx, float Dy)> Moves = new();
        private static readonly List<GuiWindow> Recording = new();
        private static IReadOnlyList<GuiWindow> _last = Array.Empty<GuiWindow>();

        /// <summary>
        /// Plan 2063: the object whose method a window's draw function is (the delegate's target, for a window a mod draws through an instance method),
        /// per window of the last pass that drew it. Host only: the head gets the window's model, never the object. Weak, so a destroyed mod object is not held.
        /// </summary>
        private static readonly Dictionary<(string Owner, int Id), WeakReference> Targets = new();

        /// <summary>Plan 2063: the draw target of a window (see <see cref="Targets"/>), or null when the window has none or its object is gone.</summary>
        public static object TargetOf(string owner, int id) =>
            Targets.TryGetValue((owner, id), out var r) && r.IsAlive ? r.Target : null;

        internal static Context Current;
        private static readonly Stack<Context> Outer = new();

        /// <summary>The windows of the last finished pass, in draw order (later ones on top).</summary>
        public static IReadOnlyList<GuiWindow> LastFrame => _last;

        /// <summary>The behaviour whose OnGUI runs (its type name labels its windows).</summary>
        public static string Owner { get; set; } = "";

        private static readonly List<string> Taken = new();
        private static List<string> _dropped = new();
        private static List<string> _takenLast = new();

        /// <summary>Plan 1684: the queued answers no control of the last pass took (dropped at its end), and the ones taken, by key.</summary>
        public static IReadOnlyList<string> LastDropped => _dropped;

        public static IReadOnlyList<string> LastTaken => _takenLast;

        /// <summary>Queues a click on control <paramref name="key"/> for the next pass.</summary>
        public static void Click(string key) => Answers[key] = (GuiAnswerKind.Click, 0, 0, null);

        /// <summary>Queues a new value (slider, toggle state, toolbar selection) for control <paramref name="key"/>.</summary>
        public static void SetValue(string key, float value) => Answers[key] = (GuiAnswerKind.Value, value, 0, null);

        /// <summary>Queues new text for a text control.</summary>
        public static void SetText(string key, string text) => SetText(key, text, -1);

        /// <summary>Plan 1619: queues new text with the cursor at <paramref name="cursor"/> (-1: at its end).</summary>
        public static void SetText(string key, string text, int cursor) => Answers[key] = (GuiAnswerKind.Text, cursor, 0, text ?? "");

        /// <summary>Plan 1619: the text control with the keyboard focus (empty: none) and its cursor.</summary>
        public static string FocusedKey { get; private set; } = "";

        public static int FocusCursor { get; private set; }

        /// <summary>Plan 1619: gives <paramref name="key"/> the focus with its cursor at <paramref name="cursor"/>.</summary>
        public static void Focus(string key, int cursor)
        {
            FocusedKey = key ?? "";
            FocusCursor = Math.Max(0, cursor);
        }

        /// <summary>Queues a scroll position for a scroll view.</summary>
        public static void Scroll(string key, float x, float y) => Answers[key] = (GuiAnswerKind.Scroll, x, y, null);

        /// <summary>Plan 1953: mouse presses queued for the next pass that draws their window (owner, window id, x, y window-local, button 0 left or 1 right).</summary>
        private static readonly List<(string Owner, int Id, float X, float Y, int Button, bool Up)> Presses = new();

        /// <summary>
        /// Plan 1953: queues a mouse button down at (<paramref name="x"/>, <paramref name="y"/>), window-local, for the window <paramref name="windowId"/> of
        /// <paramref name="owner"/>. The window's function sees it as <c>Event.current</c> (a <c>MouseDown</c> with that button and position), so a slot
        /// that tests the event for its rectangle answers it, as the game's own hit test does.
        /// </summary>
        public static void Press(string owner, int windowId, float x, float y, int button, bool up = false)
        {
            LastPressStartsDrag = true; // until the window's own pass says a control used the press
            Presses.Add((owner ?? "", windowId, x, y, button, up));
        }

        /// <summary>
        /// Whether the last queued press was left to the window's drag area: <see cref="GUI.DragWindow()"/> starts a drag only for a mouse down no
        /// control drawn before it has used (the engine's order: controls first, the drag area takes what is left). True until the window's pass runs.
        /// </summary>
        public static bool LastPressStartsDrag { get; private set; } = true;

        private static bool _pressDragStarted;

        /// <summary>
        /// The window function's <c>GUI.DragWindow(rect)</c>: when the pass's event is a mouse down still unused inside <paramref name="rect"/>
        /// (window-local) the drag starts and the event is used.
        /// </summary>
        internal static void DragArea(Rect rect)
        {
            var e = Event.current;
            if (e.type == EventType.MouseDown && rect.Contains(e.mousePosition))
            {
                _pressDragStarted = true;
                e.Use();
            }
        }

        /// <summary>Plan 1953: the press queued for window <paramref name="windowId"/> of <paramref name="owner"/>, taken (null: none).</summary>
        private static (float X, float Y, int Button, bool Up)? TakePress(string owner, int windowId)
        {
            for (var i = 0; i < Presses.Count; i++)
            {
                var p = Presses[i];
                if (p.Owner == (owner ?? "") && p.Id == windowId)
                {
                    Presses.RemoveAt(i);
                    return (p.X, p.Y, p.Button, p.Up);
                }
            }
            return null;
        }

        /// <summary>Queues a move of window <paramref name="windowId"/> by the given pixels (summed until the next pass).</summary>
        public static void Move(string owner, int windowId, float dx, float dy)
        {
            Moves.TryGetValue((owner ?? "", windowId), out var m);
            Moves[(owner ?? "", windowId)] = (m.Dx + dx, m.Dy + dy);
        }

        // Plan 1960: the pass's event and the press event are two objects reused for every window and pass (a new Event per window and per pass was 2 to 3
        // objects a window). Plan 1987: the pass's event is the one every window sees that is not the target of a press.
        private static readonly Event AmbientEvent = new Event();
        private static readonly Event PressEvent = new Event();

        // Plan 2139: the engine's Event.current outside a GUI pass still carries the pointer. A mod's hover test read from Update (KIS's over-window check reads
        // Event.current.mousePosition) saw the input pass's reset (-1, -1) after every press, so a release over an open window was taken as over the world and
        // dropped the item there. The head publishes the pointer each frame (PublishPointer); the ambient event takes it between passes and after each one.
        private static bool _inPass;

        /// <summary>Plan 2139: the pointer in GUI pixels (origin top left) as the head last published it.</summary>
        public static Vector2 PointerTopLeft { get; private set; }

        /// <summary>Plan 2139: the head's pointer this frame (GUI pixels, origin top left). Between passes the ambient event carries it.</summary>
        public static void PublishPointer(float x, float y)
        {
            PointerTopLeft = new Vector2(x, y);
            if (!_inPass)
            {
                Event.current = AmbientEvent;
                AmbientEvent.mousePosition = PointerTopLeft;
            }
        }

        /// <summary>Plan 1987: the engine event type of the pass being recorded (Layout, Repaint, or an input's type).</summary>
        private static EventType _passType = EventType.Repaint;

        /// <summary>Plan 1987: whether a press queued for a window is in this input pass (its other windows then see <c>Ignore</c>).</summary>
        private static bool _pressPass;

        /// <summary>Plan 1987: an input event (anything but Layout and Repaint) is the pass that answers the queued input.</summary>
        public static bool IsInput(EventType type) => type is not (EventType.Layout or EventType.Repaint);

        /// <summary>Plan 1987: whether the pass being recorded is an input pass.</summary>
        public static bool InputPass => IsInput(_passType);

        // Plan 1960: the elements of a pass are kept in a pool and reused by the next pass (about 300 a frame on a 55-mod launch, each a fresh object of about
        // 180 bytes). A pass's elements are read (converted to the sim's model) before the next pass begins, so nothing holds one across passes.
        // Plan 1987: two pools, used by consecutive passes in turn, so the elements of the last published pass stay intact while a layout pass records
        // (the layout pass sits between the published repaint and the next one).
        private static readonly List<GuiElement>[] ElementPools = { new(), new() };
        private static int _poolIndex;
        private static int _elementsInUse;

        /// <summary>Plan 1960: an element for the pass being recorded, reset to a new element's defaults (a pooled one, or a new one when the pool has none free).</summary>
        internal static GuiElement NewElement()
        {
            var pool = ElementPools[_poolIndex];
            if (_elementsInUse < pool.Count)
            {
                var reused = pool[_elementsInUse++];
                reused.Reset();
                return reused;
            }
            var fresh = new GuiElement();
            pool.Add(fresh);
            _elementsInUse++;
            return fresh;
        }

        /// <summary>
        /// Starts a pass of engine event type <paramref name="type"/> (plan 1987; a Repaint pass by default): nothing recorded yet, the GUI state at its
        /// defaults. An input pass's event is seen by every window (at no position, so no hit test takes it); a press queued for one window is seen by that
        /// window only, and the others see <c>Ignore</c> (plan 1953).
        /// </summary>
        public static void BeginPass(EventType type = EventType.Repaint)
        {
            _passType = type;
            _inPass = true;
            _poolIndex ^= 1;
            _elementsInUse = 0;
            Recording.Clear();
            Taken.Clear();
            Outer.Clear();
            GUI.ResetState();
            var input = IsInput(type);
            _pressPass = input && Presses.Count > 0;
            var ambient = AmbientEvent.ResetTo(_pressPass ? EventType.Ignore : type);
            if (input)
                ambient.mousePosition = new Vector2(-1f, -1f);
            // Plan 2125: a key pass (the player's key press, as the engine delivers it to every OnGUI) carries the key and the held modifiers.
            if (type == EventType.KeyDown && PassKey != KeyCode.None)
            {
                ambient.keyCode = PassKey;
                ambient.modifiers = PassModifiers;
                var letter = (int)PassKey;
                ambient.character = letter >= 'a' && letter <= 'z' ? (char)letter : '\0';
            }
            Event.current = ambient;
            Current = null;
        }

        /// <summary>Plan 2125: the key the next <see cref="EventType.KeyDown"/> pass carries (set by the host around the pass, then cleared).</summary>
        public static KeyCode PassKey;

        /// <summary>Plan 2125: the modifier keys held for that pass.</summary>
        public static EventModifiers PassModifiers;

        /// <summary>Called before each behaviour's OnGUI: drawing outside a window goes to the screen layer.</summary>
        public static void BeginBehaviour(string owner)
        {
            Owner = owner;
            Current = new Context(ScreenOf(owner));
            Outer.Clear();
        }

        private static GuiWindow ScreenOf(string owner)
        {
            var w = new GuiWindow { Id = ScreenWindowId, Title = "", Owner = owner, Width = 1e6f, Height = 1e6f };
            Recording.Add(w);
            return w;
        }

        /// <summary>
        /// Ends a pass: the recording becomes <see cref="LastFrame"/> (empty screen layers dropped) unless it is a layout pass (plan 1987: its windows are
        /// not shown; the repaint pass after it is). An input pass also ends the queued input: what no control took is dropped.
        /// </summary>
        /// <summary>Plan 2085: the windows a pass shows, kept between passes (<see cref="EndPass"/> clears it, it is not read outside the pass).</summary>
        private static readonly HashSet<(string Owner, int Id)> PresentScratch = new();

        /// <summary>Plan 2085: the keys a dictionary drops this pass, kept between passes.</summary>
        private static readonly List<(string Owner, int Id)> StaleScratch = new();

        /// <summary>Plan 2085: removes the keys a pass does not show from a per-window table (the copy of its keys each pass was an allocation).</summary>
        private static void DropAbsent<TValue>(Dictionary<(string Owner, int Id), TValue> table, HashSet<(string Owner, int Id)> present)
        {
            if (table.Count == 0)
                return;
            StaleScratch.Clear();
            foreach (var k in table.Keys)
                if (!present.Contains(k))
                    StaleScratch.Add(k);
            foreach (var k in StaleScratch)
                table.Remove(k);
        }

        public static void EndPass()
        {
            if (_passType != EventType.Layout)
            {
                // Plan 1621: other UI systems (the canvas UI stand-in) add their windows to the same pass.
                foreach (var contributor in Contributors)
                {
                    Current = null;
                    try
                    {
                        contributor();
                    }
                    catch (Exception e)
                    {
                        ContributorError?.Invoke(e);
                    }
                }
                var list = new List<GuiWindow>();
                // Plan 2085: the present set and the stale-key list are kept between passes (a pass allocated a set and three key copies a call).
                var present = PresentScratch;
                present.Clear();
                foreach (var w in Recording)
                    if (w.Id != ScreenWindowId || w.Elements.Count > 0)
                        list.Add(w);
                foreach (var w in Recording)
                    if (w.Id != ScreenWindowId)
                        present.Add((w.Owner, w.Id));
                PreviousRects.Clear(); // plan 2078: the obstacles of the next pass (OtherWindowRects)
                foreach (var w in Recording)
                    if (w.Id != ScreenWindowId && w.Width > 0f && w.Height > 0f)
                        PreviousRects.Add((w.Owner, w.Id, new Rect(w.X, w.Y, w.Width, w.Height)));
                // Plan 2022: a window this pass does not show is forgotten, so its next show is a first show (centred again if it opens at the top left).
                Shown.RemoveWhere(k => !present.Contains(k));
                PlayerPlaced.RemoveWhere(k => !present.Contains(k));
                HostPlaced.RemoveWhere(k => !present.Contains(k)); // plan 2043
                DropAbsent(PlayerMoves, present); // plan 2069
                DropAbsent(LastAnswers, present);
                DropAbsent(Centred, present);
                AttachOverlayTabs(list); // plan 2069: after the windows' final answers
                _last = list;
            }
            if (InputPass)
            {
                _dropped = new List<string>(Answers.Keys);
                _takenLast = new List<string>(Taken);
                Answers.Clear();
                Moves.Clear();
                Presses.Clear();
            }
            Current = null;
            // Plan 2139: between passes the ambient event is the pointer's again (an input pass reset it to -1, -1 for the windows' controls).
            _inPass = false;
            AmbientEvent.mousePosition = PointerTopLeft;
        }

        /// <summary>Plan 1621: called at the end of every pass, before it is published (the canvas UI stand-in records its windows here).</summary>
        public static readonly List<Action> Contributors = new List<Action>();

        /// <summary>Plan 1621: the head's clipboard (null: none), read and written by <c>GUIUtility.systemCopyBuffer</c>.</summary>
        public static Func<string> ClipboardGet;

        public static Action<string> ClipboardSet;

        /// <summary>Plan 1621: where a contributor's exception goes (the host logs it as the engine logs a script exception).</summary>
        public static Action<Exception> ContributorError;

        /// <summary>Plan 1621: adds a finished window to the pass being recorded.</summary>
        public static void AddWindow(GuiWindow window) => Recording.Add(window);

        /// <summary>Plan 1621: the queued answer for a control of a contributor's window, taken.</summary>
        public static bool TryTakeAnswer(string key, out GuiAnswerKind kind, out float a, out float b, out string text)
        {
            var ok = TakeAnswer(key, out var answer);
            (kind, a, b, text) = answer;
            return ok;
        }

        /// <summary>Plan 1621: the queued move of a contributor's window, taken (0, 0 when none).</summary>
        public static (float Dx, float Dy) TakeMove(string owner, int windowId)
        {
            if (InputPass && Moves.TryGetValue((owner ?? "", windowId), out var m))
            {
                Moves.Remove((owner ?? "", windowId));
                return m;
            }
            return (0f, 0f);
        }

        // Plan 1987: a control takes its answer in an input pass only; a layout or repaint pass draws it with the answer still queued.
        internal static bool TakeAnswer(string key, out (GuiAnswerKind Kind, float A, float B, string Text) answer)
        {
            answer = default;
            if (InputPass && Answers.TryGetValue(key, out answer))
            {
                Answers.Remove(key);
                Taken.Add(key);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Plan 2022: the drawing area's size (width, height) in the window coordinates, set by the head through
        /// <c>NativeModuleProvider.GuiScreenSize</c>. Null (no head, or a test): no window is centred.
        /// </summary>
        public static Func<(double Width, double Height)> ScreenSizeProvider;

        /// <summary>
        /// Plan 2036: where the head's own panels (the editor's top bar, the space centre card, the staging panel) are now, in the drawing area's pixels,
        /// origin top left: the head sets it (<c>NativeModuleProvider.GuiReservedSource</c>) and it is read at each first show, so a panel that is not
        /// laid out yet is never a stale place. Null (no head, or a test): <see cref="ReservedRects"/>.
        /// </summary>
        public static Func<IReadOnlyList<(float X, float Y, float W, float H)>> ReservedSource;

        /// <summary>
        /// Plan 2036: whether a head panel is shown with no size yet (its first layout). A window's first show is then judged on a later pass, as a window
        /// with no size is. Null (no head, or a test): never pending.
        /// </summary>
        public static Func<bool> ReservedPending;

        private static IReadOnlyList<Rect> _reservedRects = Array.Empty<Rect>();

        /// <summary>
        /// Plan 2036: the panels a mod window first shown must not cover: <see cref="ReservedSource"/>'s, else the rectangles set here (a test). A mod
        /// window first shown over one of them is moved to the nearest place it does not cover (<see cref="FreeSpot"/>); later the player's position wins.
        /// </summary>
        public static IReadOnlyList<Rect> ReservedRects
        {
            get
            {
                if (ReservedSource is null)
                    return _reservedRects;
                var rects = new List<Rect>();
                foreach (var r in ReservedSource())
                    rects.Add(new Rect(r.X, r.Y, r.W, r.H));
                return rects;
            }
            set => _reservedRects = value ?? Array.Empty<Rect>();
        }

        /// <summary>
        /// Plan 2036: the place nearest (<paramref name="x"/>, <paramref name="y"/>) for a window of <paramref name="w"/> x <paramref name="h"/> in a
        /// <paramref name="screenW"/> x <paramref name="screenH"/> drawing area that covers none of <paramref name="reserved"/>. The window's own place is
        /// returned when it is clear already. Candidates: the places beside each reserved rectangle (its edges, the window's place kept on the other
        /// axis) and a grid of 8 px over the screen, each kept on the screen; the nearest clear one wins (the first on a tie). Null-safe: no clear place,
        /// the window's own place.
        /// </summary>
        /// <summary>
        /// A panel a mod draws on the screen layer (a layout area at the top level of its pass, outside any window and group, with a background or a text) is
        /// a window to the player, and is kept off the head's panels as a window is (<see cref="FreeSpot"/> against <see cref="ReservedRects"/>, then kept on
        /// the screen). The life-support mod's monitor is one: it anchors its area at the screen's right edge, over the tool rail and the flight readouts. A
        /// plain area (no background, no text) only lays controls out and keeps its place. The place is worked out again each pass from the mod's own
        /// rectangle, so it follows the panels; controls are answered by key, so a press is unchanged.
        /// </summary>
        internal static Rect KeptOffHeadPanels(Rect area, string text, GUIStyle style)
        {
            var c = Ctx;
            if (c.Window.Id != ScreenWindowId || c.Groups.Count > 0 || ScreenSizeProvider is null || area.width <= 0 || area.height <= 0)
                return area;
            // GUIStyle.none is a new style per read, named "none" (every other style paints its background: a read is never null, plan 1642).
            var painted = !string.IsNullOrEmpty(text) || (style is not null && style.name != "none");
            if (!painted)
                return area;
            var screen = ScreenSizeProvider();
            var (x, y) = FreeSpot(area.x, area.y, area.width, area.height, (float)screen.Width, (float)screen.Height, ReservedRects);
            return Math.Abs(x - area.x) < 0.5f && Math.Abs(y - area.y) < 0.5f ? area : new Rect(x, y, area.width, area.height);
        }

        public static (float X, float Y) FreeSpot(float x, float y, float w, float h, float screenW, float screenH, IReadOnlyList<Rect> reserved)
        {
            if (reserved is null || reserved.Count == 0 || !Covers(x, y, w, h, reserved))
                return (x, y);
            // Plan 2036: the clear place nearest the window's own, else (no place is clear: a window larger than the room beside a panel) the place that covers
            // the least area, nearest on a tie. A candidate is clamped on the screen first, so the result is always on it.
            (float X, float Y)? best = null;
            var bestOverlap = double.MaxValue;
            var bestDistance = double.MaxValue;
            void Consider(float cx, float cy)
            {
                cx = Math.Max(0f, Math.Min(cx, screenW - w));
                cy = Math.Max(0f, Math.Min(cy, screenH - h));
                var overlap = Overlap(cx, cy, w, h, reserved);
                var d = (double)(cx - x) * (cx - x) + (double)(cy - y) * (cy - y);
                if (overlap < bestOverlap || (overlap == bestOverlap && d < bestDistance))
                {
                    bestOverlap = overlap;
                    bestDistance = d;
                    best = (cx, cy);
                }
            }
            foreach (var r in reserved)
            {
                Consider(r.xMax, y);
                Consider(r.xMin - w, y);
                Consider(x, r.yMax);
                Consider(x, r.yMin - h);
            }
            // The grid is searched only when no edge candidate is clear (it is a few thousand places, and it runs on every pass a window is covered).
            if (bestOverlap > 0)
                for (var gx = 0f; gx <= screenW - w; gx += 16f)
                    for (var gy = 0f; gy <= screenH - h; gy += 16f)
                        Consider(gx, gy);
            return best ?? (x, y);
        }

        /// <summary>
        /// Plan 2043: where a mod window goes when the head moves it. The head's panels (<paramref name="reserved"/>) are the obstacles a window is moved off; the
        /// other mod windows already shown in this pass (<paramref name="windows"/>) are soft obstacles: a window moved by the host prefers a place clear of both,
        /// then a place clear of the head's panels (<see cref="FreeSpot"/>), then the least overlap. A window the host has not moved is moved only off a panel
        /// (its own place is kept over another window), and a window the host has moved before keeps to the windows too (<paramref name="relocatedBefore"/>).
        /// A window no rule applies to keeps its place.
        /// </summary>
        public static (float X, float Y) WindowSpot(float x, float y, float w, float h, float screenW, float screenH, IReadOnlyList<Rect> reserved,
            IReadOnlyList<Rect> windows, bool relocatedBefore)
        {
            reserved ??= Array.Empty<Rect>();
            windows ??= Array.Empty<Rect>();
            var overPanel = Covers(x, y, w, h, reserved);
            var overWindow = Covers(x, y, w, h, windows);
            if (!overPanel && !(relocatedBefore && overWindow))
                return (x, y);
            var all = new List<Rect>(reserved.Count + windows.Count);
            all.AddRange(reserved);
            all.AddRange(windows);
            if (NearestClear(x, y, w, h, screenW, screenH, all) is { } clear)
                return clear;
            // No place is clear of every obstacle. A window over a panel and no other window keeps to the panels (FreeSpot's clear or least-overlap place).
            // Plan 2078: a window the host keeps off the other windows takes the place with the least panel area, then the least window area (the cascade
            // of a crowded screen), so a window never stays on top of another where a place with less overlap exists. A window moved only for another
            // window and with no such place keeps its own place.
            if (!(relocatedBefore && overWindow))
                return overPanel ? FreeSpot(x, y, w, h, screenW, screenH, reserved) : (x, y);
            return LeastOverlapSpot(x, y, w, h, screenW, screenH, reserved, windows);
        }

        /// <summary>Plan 2078: a panel's area weighs this much more than a window's area in <see cref="LeastOverlapSpot"/>: the 3D view is used before a panel.</summary>
        private const double PanelAreaWeight = 1000.0;

        /// <summary>
        /// Plan 2078: the place for a window on a crowded screen: the one with the least weighted overlap (panels at <see cref="PanelAreaWeight"/>, the other
        /// windows at 1), nearest (<paramref name="x"/>, <paramref name="y"/>) on a tie. The candidates are the window's own place, the edges of every obstacle
        /// and a grid of 16 px over the drawing area, each kept on the screen. A place no better than the window's own keeps it.
        /// </summary>
        private static (float X, float Y) LeastOverlapSpot(float x, float y, float w, float h, float screenW, float screenH, IReadOnlyList<Rect> reserved,
            IReadOnlyList<Rect> windows)
        {
            (float X, float Y) best = (x, y);
            var bestCost = double.MaxValue;
            var bestDistance = double.MaxValue;
            void Consider(float cx, float cy)
            {
                cx = Math.Max(0f, Math.Min(cx, screenW - w));
                cy = Math.Max(0f, Math.Min(cy, screenH - h));
                var cost = PanelAreaWeight * Overlap(cx, cy, w, h, reserved) + Overlap(cx, cy, w, h, windows);
                var d = (double)(cx - x) * (cx - x) + (double)(cy - y) * (cy - y);
                if (cost < bestCost || (cost == bestCost && d < bestDistance))
                {
                    bestCost = cost;
                    bestDistance = d;
                    best = (cx, cy);
                }
            }
            Consider(x, y);
            foreach (var r in reserved)
                ConsiderEdges(r);
            foreach (var r in windows)
                ConsiderEdges(r);
            for (var gx = 0f; gx <= screenW - w; gx += 16f)
                for (var gy = 0f; gy <= screenH - h; gy += 16f)
                    Consider(gx, gy);
            return best;

            void ConsiderEdges(Rect r)
            {
                Consider(r.xMax, y);
                Consider(r.xMin - w, y);
                Consider(x, r.yMax);
                Consider(x, r.yMin - h);
            }
        }

        /// <summary>
        /// Plan 2043: the place nearest (<paramref name="x"/>, <paramref name="y"/>) that covers none of <paramref name="obstacles"/>, or null when no place on the
        /// screen is clear. Candidates as in <see cref="FreeSpot"/>: the edges of each obstacle, then (when none is clear) a grid of 16 px.
        /// </summary>
        private static (float X, float Y)? NearestClear(float x, float y, float w, float h, float screenW, float screenH, IReadOnlyList<Rect> obstacles)
        {
            (float X, float Y)? best = null;
            var bestDistance = double.MaxValue;
            void Consider(float cx, float cy)
            {
                cx = Math.Max(0f, Math.Min(cx, screenW - w));
                cy = Math.Max(0f, Math.Min(cy, screenH - h));
                if (Overlap(cx, cy, w, h, obstacles) > 0)
                    return;
                var d = (double)(cx - x) * (cx - x) + (double)(cy - y) * (cy - y);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = (cx, cy);
                }
            }
            foreach (var r in obstacles)
            {
                Consider(r.xMax, y);
                Consider(r.xMin - w, y);
                Consider(x, r.yMax);
                Consider(x, r.yMin - h);
            }
            if (best is null)
                for (var gx = 0f; gx <= screenW - w; gx += 16f)
                    for (var gy = 0f; gy <= screenH - h; gy += 16f)
                        Consider(gx, gy);
            return best;
        }

        /// <summary>Plan 2043 (harness diagnostic): whether the host has moved a window (its first-show centring or a head panel's push), not the mod.</summary>
        public static bool IsHostPlaced(string owner, int id) => HostPlaced.Contains((owner ?? "", id));

        /// <summary>
        /// Plan 2043 (harness diagnostic): whether some place on the drawing area (in the window's size) covers none of <paramref name="obstacles"/>. The grid is
        /// the one <see cref="WindowSpot"/> searches, so the answer is the one the host gives.
        /// </summary>
        public static bool ClearPlaceExists(float w, float h, float screenW, float screenH, IReadOnlyList<Rect> obstacles) =>
            NearestClear(0f, 0f, w, h, screenW, screenH, obstacles ?? Array.Empty<Rect>()) is not null;

        /// <summary>
        /// Plan 2043: the rectangles of the windows this pass has recorded so far, other than <paramref name="except"/> (the window being placed) and the
        /// screen layers: the soft obstacles <see cref="WindowSpot"/> avoids.
        /// </summary>
        public static List<Rect> OtherWindowRects(GuiWindow except)
        {
            var rects = new List<Rect>();
            var seen = new HashSet<(string Owner, int Id)>();
            foreach (var w in Recording)
                if (!ReferenceEquals(w, except) && w.Id != ScreenWindowId && w.Width > 0f && w.Height > 0f)
                {
                    rects.Add(new Rect(w.X, w.Y, w.Width, w.Height));
                    seen.Add((w.Owner, w.Id));
                }
            // Plan 2078: a window recorded later in this pass is still an obstacle, at the place it had in the last repaint pass (the order of the windows
            // in a pass must not decide which of two windows moves). The window being placed is not its own obstacle.
            foreach (var p in PreviousRects)
                if (!seen.Contains((p.Owner, p.Id)) && !(except is not null && p.Owner == except.Owner && p.Id == except.Id))
                    rects.Add(p.Rect);
            return rects;
        }

        /// <summary>Plan 2078: the windows of the last repaint pass (owner, id, rectangle): the obstacles a window placed earlier in a pass sees.</summary>
        private static readonly List<(string Owner, int Id, Rect Rect)> PreviousRects = new();

        /// <summary>Plan 2078 (tests): forgets the windows of the last pass and the places the player left windows at (a test starts from an empty screen).</summary>
        public static void ForgetWindowMemory()
        {
            PreviousRects.Clear();
            RememberedSpots.Clear();
        }

        /// <summary>
        /// Plan 2078: where a window the player moved was last answered, kept for the session (a window the pass no longer shows keeps it), so a window closed
        /// and shown again returns to the player's place, not to its home.
        /// </summary>
        private static readonly Dictionary<(string Owner, int Id), (float X, float Y)> RememberedSpots = new();

        /// <summary>The window of the last pass with this owner and id (null: none shown).</summary>
        public static GuiWindow ShownWindow(string owner, int id) =>
            _last.FirstOrDefault(w => w.Id == id && w.Owner == (owner ?? ""));

        /// <summary>
        /// Plan 2132: a window that is made again under a new id (a rebuilt part's module: its window id is the module's instance id) is shown where the old one was.
        /// The place is the player's from now on, as if the player had left the new window there.
        /// </summary>
        public static void CarryPlace(string owner, int newId, float x, float y) => RememberedSpots[(owner ?? "", newId)] = (x, y);

        /// <summary>Plan 2036: the area a window's rectangle shares with the reserved rectangles (summed; 0 when clear).</summary>
        internal static double Overlap(float x, float y, float w, float h, IReadOnlyList<Rect> reserved)
        {
            double area = 0;
            foreach (var r in reserved)
            {
                var ow = Math.Min(x + w, r.xMax) - Math.Max(x, r.xMin);
                var oh = Math.Min(y + h, r.yMax) - Math.Max(y, r.yMin);
                if (ow > 0 && oh > 0)
                    area += (double)ow * oh;
            }
            return area;
        }

        /// <summary>Plan 2036: whether a window's rectangle overlaps (with a positive area) one of the reserved rectangles.</summary>
        internal static bool Covers(float x, float y, float w, float h, IReadOnlyList<Rect> reserved)
        {
            foreach (var r in reserved)
                if (x < r.xMax && r.xMin < x + w && y < r.yMax && r.yMin < y + h)
                    return true;
            return false;
        }

        /// <summary>
        /// Plan 2023: a text's width in window units at a font size, measured by the head with the font it draws with (set through
        /// <c>NativeModuleProvider.TextMeasure</c>). Null (no head, or a test): the 0.6 em estimate of <c>GuiSizes</c>. The layout asks for the same
        /// texts every pass, so the answers are kept per text and size; a new measure clears them.
        /// </summary>
        public static Func<string, int, double> TextMeasure
        {
            get => _textMeasure;
            set
            {
                _textMeasure = value;
                GuiSizes.ClearMeasured();
            }
        }

        private static Func<string, int, double> _textMeasure;

        internal static Func<string, int, double> MeasureHook => _textMeasure;

        /// <summary>
        /// Plan 2022: a window's top-left corner within this many px of the drawing area's corner counts as "at the top left" (a mod's zero rectangle
        /// too, which is at 0,0).
        /// </summary>
        public const float TopLeftMargin = 10f;

        /// <summary>
        /// Plan 2102: the owners whose window the host never writes into the mod's own state: Kerbal Engineer's flight windows (its Flight Engineer window,
        /// the sections). Such a window is drawn where the mod asks for it (not centred) unless a head panel is in the way or the player drags it, and the mod is
        /// answered with its own place. (= <c>Periapsis.Sim.World.ExternalGuiOwners.KerFlightPrefix</c>, a test pins it.)
        /// </summary>
        public const string KeepsOwnPlaceOwnerPrefix = "KerbalEngineer.Flight.";

        /// <summary>Plan 2102: whether the owner's window is answered with the mod's own place (<see cref="KeepsOwnPlaceOwnerPrefix"/>).</summary>
        public static bool KeepsOwnPlace(string owner) => (owner ?? "").StartsWith(KeepsOwnPlaceOwnerPrefix, StringComparison.Ordinal);

        /// <summary>Plan 2022: a window a pass has shown (it has a size); a window no pass shows is forgotten, so its next show is a first show.</summary>
        private static readonly HashSet<(string Owner, int Id)> Shown = new();

        /// <summary>Plan 2036: a window the player has moved (a drag): the head's panels no longer move it (its place is the player's).</summary>
        private static readonly HashSet<(string Owner, int Id)> PlayerPlaced = new();

        /// <summary>Plan 2043: a window the host moved (a first-show centring or a head panel's push). Such a window also keeps off the other mod windows.</summary>
        private static readonly HashSet<(string Owner, int Id)> HostPlaced = new();

        /// <summary>
        /// Plan 2022: a window centred at its first show, with the rectangle the mod passed in and the one answered. A mod that keeps the rectangle it was
        /// answered with (<c>rect = GUI.Window(...)</c>) passes the answer back and the entry is dropped; a mod that ignores the answer passes its own
        /// rectangle again and is answered with the centred one again, and the player's moves go to that answer.
        /// </summary>
        private static readonly Dictionary<(string Owner, int Id), (Rect Passed, Rect Answered)> Centred = new();

        /// <summary>
        /// Plan 2069: the total of the player's moves of a window, while the window is shown (a window the pass no longer shows forgets it, as its
        /// <see cref="PlayerPlaced"/> does).
        /// </summary>
        private static readonly Dictionary<(string Owner, int Id), (float Dx, float Dy)> PlayerMoves = new();

        /// <summary>Plan 2069: the rectangle each window was answered with in the last pass it was shown (a window no pass shows forgets it).</summary>
        private static readonly Dictionary<(string Owner, int Id), Rect> LastAnswers = new();

        /// <summary>
        /// Plan 2069: the owners whose overlay is a window with a tab of its own: a Kerbal Engineer editor overlay (Vessel, Resources) draws its open/close tab
        /// (a toggle in its screen layer, <c>clickToOpen</c>) on the window's top-left corner, 15 px above it. <see cref="AttachOverlayTabs"/> places it there.
        /// </summary>
        public const string OverlayTabOwnerPrefix = "KerbalEngineer.Editor.BuildOverlay"; // = Periapsis.Sim.World.ExternalGuiOwners.KerOverlayPrefix (a test pins it)

        /// <summary>Plan 2069: where each overlay's window was last shown (its tab stays there while the window is closed).</summary>
        private static readonly Dictionary<string, (float X, float Y)> TabAnchors = new();

        /// <summary>Plan 2069 (diagnostic): per window, what its last input pass was passed, moved by, and answered with.</summary>
        public static readonly Dictionary<string, string> WindowNotes = new();

        /// <summary>
        /// Plan 2069: places each Kerbal Engineer overlay's tab (its screen-layer toggle) on its window's final top-left corner, 15 px above it, the place the
        /// mod draws it at when the window is at home. The mod's own tab position is not used: it varies between passes while the window is being moved.
        /// A window the pass does not show keeps the tab at its last place.
        /// </summary>
        private static void AttachOverlayTabs(List<GuiWindow> list)
        {
            foreach (var screen in list)
            {
                if (screen.Id != ScreenWindowId || !screen.Owner.StartsWith(OverlayTabOwnerPrefix, StringComparison.Ordinal))
                    continue;
                var window = list.FirstOrDefault(w => w.Id != ScreenWindowId && w.Owner == screen.Owner);
                if (window is not null)
                    TabAnchors[screen.Owner] = (window.X, window.Y);
                if (!TabAnchors.TryGetValue(screen.Owner, out var anchor))
                    continue;
                foreach (var e in screen.Elements)
                    if (e.Kind == GuiElementKind.Toggle)
                    {
                        e.X = anchor.X;
                        e.Y = anchor.Y - e.Height;
                    }
            }
        }

        /// <summary>Plan 2022: whether a window's rectangle is the same one (to a hundredth of a unit).</summary>
        internal static bool SameRect(Rect a, Rect b) =>
            Math.Abs(a.x - b.x) < 0.01f && Math.Abs(a.y - b.y) < 0.01f && Math.Abs(a.width - b.width) < 0.01f && Math.Abs(a.height - b.height) < 0.01f;

        /// <summary>Plan 2022: whether a window's top-left corner is at the drawing area's corner (within <see cref="TopLeftMargin"/>).</summary>
        private static bool AtTopLeft(Rect r) => Math.Abs(r.x) <= TopLeftMargin && Math.Abs(r.y) <= TopLeftMargin;

        /// <summary>
        /// Plan 2022: a window the harness draws in a pass through this same window path (its placement included), with one label and, when
        /// <paramref name="draggable"/>, a drag area over the whole window. No mod is involved. Returns the rectangle it was answered with: a caller
        /// that keeps it (as a mod does) passes it in again.
        /// </summary>
        public static (float X, float Y, float Width, float Height) DrawTestWindow(string owner, int id, float x, float y, float width, float height,
            string title, bool draggable, string label)
        {
            var saved = Owner;
            Owner = owner ?? "";
            try
            {
                var answer = Window(id, new Rect(x, y, width, height), _ =>
                {
                    GUI.Label(new Rect(8f, 24f, Math.Max(0f, width - 16f), 20f), label ?? "");
                    if (draggable)
                        GUI.DragWindow();
                }, title, null, false);
                return (answer.x, answer.y, answer.width, answer.height);
            }
            finally
            {
                Owner = saved;
            }
        }

        internal static Rect Window(int id, Rect rect, GUI.WindowFunction func, string title, GUIStyle style, bool layout)
        {
            var input = InputPass;
            var key = (Owner, id);
            var passed = rect; // what the mod gave (before the player's move and any answer kept)
            var move = (Dx: 0f, Dy: 0f);
            if (input && Moves.TryGetValue(key, out var m))
            {
                move = (m.Dx, m.Dy);
                Moves.Remove(key);
                if (move.Dx != 0f || move.Dy != 0f)
                    PlayerPlaced.Add(key); // plan 2036
            }
            // Plan 2022: a mod that passes back the rectangle it was answered with keeps the centred window; one that passes its own again is answered
            // with the centred rectangle again. Any other rectangle is the mod's, and the centring entry is dropped.
            // Plan 2069: a window the player has moved stays where the player put it: the move is added to the window's last answer (not to what the mod
            // passes, which a bottom-locked window sets again on every pass and which the mod may set to another place). A window the player has not
            // moved takes the rule above.
            if (move.Dx != 0f || move.Dy != 0f)
                PlayerMoves[key] = PlayerMoves.TryGetValue(key, out var total) ? (total.Dx + move.Dx, total.Dy + move.Dy) : (move.Dx, move.Dy);
            var kept = Centred.TryGetValue(key, out var centred) && SameRect(passed, centred.Passed);
            if (kept)
                rect = centred.Answered;
            else
                Centred.Remove(key);
            if (PlayerMoves.ContainsKey(key))
            {
                var basis = LastAnswers.TryGetValue(key, out var lastAnswer) ? lastAnswer
                    : RememberedSpots.TryGetValue(key, out var remembered) ? new Rect(remembered.X, remembered.Y, rect.width, rect.height)
                    : new Rect(passed.x + PlayerMoves[key].Dx, passed.y + PlayerMoves[key].Dy, rect.width, rect.height);
                rect = new Rect(basis.x + move.Dx, basis.y + move.Dy, rect.width, rect.height);
            }
            else if (!kept && RememberedSpots.TryGetValue(key, out var spot))
            {
                // Plan 2078: a window the player moved earlier in this session is shown where the player left it (the mod's home is not used).
                rect = new Rect(spot.X, spot.Y, rect.width, rect.height);
                PlayerPlaced.Add(key);
            }
            if (kept)
                Centred[key] = (centred.Passed, rect);
            // Plan 2022: the first show of a window the mod placed at the top left (or at a zero rectangle, sized by its layout below) is centred.
            // Plan 2078: a window the player placed before keeps its place (no centring).
            var firstShow = !kept && !Shown.Contains(key) && AtTopLeft(passed) && ScreenSizeProvider is not null && !RememberedSpots.ContainsKey(key)
                && !KeepsOwnPlace(Owner); // plan 2102: a Kerbal Engineer flight window is not centred by the host
            var w = new GuiWindow { Id = id, X = rect.x, Y = rect.y, Width = rect.width, Height = rect.height, Title = title ?? "", Owner = Owner };
            Recording.Add(w);
            Targets[key] = new WeakReference(func?.Target); // Plan 2063
            var outer = Current;
            Outer.Push(outer);
            var pad = style?.padding ?? new RectOffset(8, 8, 20, 8);
            // Plan 2034: the title strip is the style's top padding, at least TitleBandHeight (the head draws the title inside it). A GUILayout window's
            // content starts below the strip: a mod's compact skin has a top padding of 5, and its first row was drawn under the title.
            w.TitleStrip = Math.Max(pad.top, TitleBandHeight);
            // Plan 2050: the window style's background and title colour (the head draws them in place of its own frame).
            w.Look = GuiStyleLook.Of(style);
            Current = new Context(w) { Layout = new LayoutGroup(false, pad.left, w.TitleStrip) { RightEdge = w.Width - pad.right } };
            var press = input ? TakePress(Owner, id) : null;
            try
            {
                // Plan 1953: a queued press is the event the window's controls see (window-local position), until the function returns.
                if (press is { } p)
                {
                    Event.current = PressEvent.ResetTo(p.Up ? EventType.MouseUp : EventType.MouseDown);
                    Event.current.button = p.Button;
                    Event.current.mousePosition = new Vector2(p.X, p.Y);
                    _pressDragStarted = false;
                }
                func?.Invoke(id);
                if (press is { Up: false })
                    LastPressStartsDrag = _pressDragStarted;
            }
            finally
            {
                Event.current = AmbientEvent;
                if (Current.Stretch is { } stretch)
                    FitStretch(w, stretch, pad);
                if (!layout)
                {
                    FitWidth(w, pad);
                    FitOverflow(w, pad);
                }
                if (layout && Current.Layout != null)
                {
                    // A layout window grows to hold what it drew (script reference: GUILayout.Window sizes to its content).
                    w.Width = Math.Max(w.Width, Current.Layout.ExtentX + pad.right);
                    w.Height = Math.Max(w.Height, Current.Layout.ExtentY + pad.bottom);
                }
                // Plan 2022: a window is shown once it has a size. The size is final here (a layout window is sized by its content, a zero rectangle
                // gets its size from the layout), so a first show is centred on it; a window with no size yet is judged again on the next pass.
                if (w.Width > 0 && w.Height > 0 && !(ReservedPending?.Invoke() ?? false))
                {
                    var moved = false;
                    var first = !Shown.Contains(key); // plan 2078: a window's first show (after a pass that did not show it, too)
                    if (first)
                    {
                        Shown.Add(key);
                        if (firstShow)
                        {
                            var screen = ScreenSizeProvider();
                            w.X = (float)((screen.Width - w.Width) / 2.0);
                            w.Y = (float)((screen.Height - w.Height) / 2.0);
                            moved = true;
                        }
                    }
                    // Plan 2036: a window over one of the head's panels moves to the nearest place it does not cover. This is checked on every pass (the panels
                    // appear and change size after a window's first show, and a window shown first over a panel that is not laid out yet is moved when it is),
                    // until the player has moved the window (PlayerPlaced): the player's place wins.
                    // Plan 2043: the place avoids the other mod windows already shown in this pass too (soft obstacles, WindowSpot).
                    // Plan 2078: a window's first show avoids the other windows as well (the rule of WindowSpot for a host-placed window), and so does every later
                    // pass: a window the host placed keeps to the others.
                    if (ScreenSizeProvider is not null && !PlayerPlaced.Contains(key))
                    {
                        var screen = ScreenSizeProvider();
                        // Plan 2078: a Kerbal Engineer editor overlay is kept by KER's bottom lock and its tab, so it does not take the window rule (a move onto
                        // another overlay put the Vessel's close X under the Resources overlay, and the close press went to the Resources overlay).
                        var (fx, fy) = WindowSpot(w.X, w.Y, w.Width, w.Height, (float)screen.Width, (float)screen.Height, ReservedRects,
                            OtherWindowRects(w), HostPlaced.Contains(key) || first);
                        if (Math.Abs(fx - w.X) > 0.5f || Math.Abs(fy - w.Y) > 0.5f)
                        {
                            w.X = fx;
                            w.Y = fy;
                            moved = true;
                        }
                    }
                    if (first)
                        HostPlaced.Add(key); // plan 2078: placed by the host at its first show (it keeps to the other windows from now on)
                    if (moved)
                    {
                        HostPlaced.Add(key); // plan 2043: the host relocated this window (it avoids the other windows from now on)
                        Centred[key] = (passed, new Rect(w.X, w.Y, w.Width, w.Height));
                    }
                }
                Current = Outer.Pop();
            }
            // Plan 2078: a window the player has placed keeps its place for the session, shown again or not.
            if (PlayerPlaced.Contains(key))
                RememberedSpots[key] = (w.X, w.Y);
            // Plan 2069: the answer this pass gives (the next pass's basis for a window the player moved).
            LastAnswers[key] = new Rect(w.X, w.Y, w.Width, w.Height);
            if (input) // the input pass's own note (the repaint pass after it would overwrite it)
                WindowNotes[$"{Owner}|{id}"] = $"passed={passed.x:F0},{passed.y:F0} move={move.Dx:F0},{move.Dy:F0} total={PlayerMoves.GetValueOrDefault(key).Dx:F0},{PlayerMoves.GetValueOrDefault(key).Dy:F0} kept={kept} answer={w.X:F0},{w.Y:F0} placed={PlayerPlaced.Contains(key)}";
            // Plan 2102: a Kerbal Engineer flight window is drawn where the host put it (a head panel's push, the player's drag) but the mod is answered with its
            // own place. The mod saves the answer as its own window position (Settings/SectionLibrary.xml, DisplayStack.xml), so a drag or a push answered back came
            // back as the window's default in every later session (plan 2086: a stack dragged 200 px down started the next run at y 200).
            if (KeepsOwnPlace(Owner))
                return new Rect(passed.x, passed.y, w.Width, w.Height);
            return new Rect(w.X, w.Y, w.Width, w.Height);
        }

        /// <summary>Plan 2010: the shortest a stretched scroll view gets.</summary>
        private const float MinStretchHeight = 20f;

        /// <summary>
        /// Plan 2010: a scroll view in a window's top-level layout takes the height the window has left under it. The view is opened with a
        /// placeholder height; when the window is done, its height is the window's inner bottom less the view's top and the extent of what
        /// follows it, and the items that follow move by the change. The window is laid out in the same pass (no frame late).
        /// </summary>
        private static void FitStretch(GuiWindow w, StretchRecord s, RectOffset pad)
        {
            if (s.ScrollIndex < 0 || s.ScrollIndex >= w.Elements.Count)
                return;
            var e = w.Elements[s.ScrollIndex];
            var below = Math.Max(0f, s.Outer.ExtentY - (s.Top + s.Height));
            var height = Math.Max(MinStretchHeight, w.Height - pad.bottom - s.Top - below);
            var delta = height - s.Height;
            if (Math.Abs(delta) > 1e-3f)
            {
                e.Height = height;
                // Plan 2325: only the items the layout placed after the view move; a control the mod drew at its own rectangle (a footer GUI.Label
                // at the window's bottom) stays where the mod put it.
                for (var i = s.EndIndex; i < w.Elements.Count; i++)
                    if (w.Elements[i].FromLayout)
                        w.Elements[i].Y += delta;
            }
            e.ScrollY = Math.Min(e.ScrollY, Math.Max(0f, e.ContentHeight - e.Height));
        }

        /// <summary>Plan 2014: the key suffix of the scroll view a window's overflowing content is put in (the head's wheel and scroll track answer it).</summary>
        public const string WindowScrollKeySuffix = "window-scroll";

        /// <summary>Plan 2014: the line step of a multi-line label, as a multiple of its font size: the head's fallback font is 1.417 em high (harness `fontStepPerSize`).</summary>
        internal const float LabelLineStep = 1.42f;

        /// <summary>Plan 2014: the height of a window's title band, px (the head draws the title inside its top 20 px).</summary>
        internal const float TitleBandHeight = 20f;

        /// <summary>Plan 2014: the bottom inset of a scrolled view inside its frame, px (clear of the frame's border).</summary>
        internal const float FrameInset = 4f;

        /// <summary>Plan 2014: the scroll offset of each window's overflowing content, kept between passes (only while the content overflows).</summary>
        private static readonly Dictionary<(string Owner, int Id), float> WindowScrolls = new();

        private static string WindowScrollKey(GuiWindow w) => w.Id + "/" + w.Owner + "/" + WindowScrollKeySuffix;

        /// <summary>
        /// Plan 2014: a window's content taller than the window scrolls. A multi-line label that does not fit its rectangle is drawn from the top of it
        /// (a middle-aligned one was drawn above the window's frame, its first line out of sight) and grows to the height its lines need. Then the
        /// window's top-level content that reaches below its inner bottom is put in a scroll view over the inner area, shifted by the offset the
        /// player's wheel asked for (the answer to the view's key, taken here). The view is the window's first element, so a scroll view the mod
        /// opened itself, nested in it, is still the innermost one the wheel meets.
        /// </summary>
        /// <summary>
        /// Plan 2080: a window drawn with a rectangle (<c>GUI.Window</c>) grows to the right edge of its content when the content runs past its right edge.
        /// Nothing scrolls sideways, so the part past the edge was clipped (a font measured wider than the mod's layout assumed cut off a window's right-hand
        /// controls). Content inside a scroll view keeps the view's width; a window whose content fits is not changed.
        /// </summary>
        private static void FitWidth(GuiWindow w, RectOffset pad)
        {
            var right = float.NegativeInfinity;
            foreach (var e in w.Elements)
                if (e.ClipIndex < 0)
                    right = Math.Max(right, e.X + e.Width);
            if (float.IsNegativeInfinity(right))
                return;
            var needed = right + pad.right;
            if (needed > w.Width + 0.5f)
                w.Width = needed;
        }

        private static void FitOverflow(GuiWindow w, RectOffset pad)
        {
            var elements = w.Elements;
            // Plan 2034: a label that grows over the controls under its rectangle (KSPe's error box: the message's wrapped text ran under its OK button)
            // leaves those controls where they are, as a footer below the scroll view. Only a grown label makes a footer; the rest of the window scrolls as before.
            var grown = new List<GuiElement>();
            var grownFrom = float.PositiveInfinity;
            foreach (var e in elements)
            {
                if (e.ClipIndex >= 0 || e.Kind != GuiElementKind.Label || e.Text.IndexOf('\n') < 0)
                    continue;
                var lines = 1;
                foreach (var ch in e.Text)
                    if (ch == '\n')
                        lines++;
                var needed = lines * (e.FontSize > 0 ? e.FontSize : 12) * LabelLineStep + 4f;
                if (needed > e.Height + 0.5f)
                {
                    grownFrom = Math.Min(grownFrom, e.Y + e.Height);
                    e.Alignment %= 3; // top: the first line at the rectangle's top
                    e.Height = needed;
                    grown.Add(e);
                }
            }
            var footer = new List<GuiElement>();
            if (grown.Count > 0)
                foreach (var e in elements)
                    if (e.ClipIndex < 0 && !grown.Contains(e) && e.Y >= grownFrom - 1f)
                        footer.Add(e);
            var key = (w.Owner, w.Id);
            // The view starts below the title strip and stops above the frame's bottom border, whatever the style's padding is (the KSPe window's
            // padding left the view under the title). A footer's top is the view's bottom.
            var viewTop = w.TitleStrip;
            var viewBottom = w.Height - Math.Max((float)pad.bottom, FrameInset);
            if (footer.Count > 0)
            {
                var footerTop = float.PositiveInfinity;
                foreach (var e in footer)
                    footerTop = Math.Min(footerTop, e.Y);
                viewBottom = Math.Max(viewTop, Math.Min(viewBottom, footerTop));
            }
            var bottom = float.NegativeInfinity;
            foreach (var e in elements)
                if (e.ClipIndex < 0 && !footer.Contains(e))
                    bottom = Math.Max(bottom, e.Y + e.Height);
            if (bottom - viewBottom <= 0.5f)
            {
                WindowScrolls.Remove(key);
                return;
            }
            var contentHeight = bottom - viewTop;
            var range = bottom - viewBottom;
            var y = WindowScrolls.TryGetValue(key, out var kept) ? kept : 0f;
            if (TakeAnswer(WindowScrollKey(w), out var answer) && answer.Kind == GuiAnswerKind.Scroll)
                y = answer.B;
            y = Math.Clamp(y, 0f, range);
            WindowScrolls[key] = y;

            foreach (var e in elements)
                if (e.ClipIndex >= 0)
                    e.ClipIndex++;
            var view = GuiRecorder.NewElement();
            view.Kind = GuiElementKind.ScrollView;
            view.X = 0f;
            view.Y = viewTop;
            view.Width = w.Width;
            view.Height = viewBottom - viewTop;
            view.ContentWidth = w.Width;
            view.ContentHeight = contentHeight;
            view.ScrollY = y;
            view.Key = WindowScrollKey(w);
            elements.Insert(0, view);
            foreach (var e in elements)
            {
                if (e == view || e.ClipIndex >= 0 || footer.Contains(e))
                    continue;
                e.Y -= y;
                e.ClipIndex = 0;
            }
        }

        /// <summary>Plan 2010: a stretchable scroll view of a window, as it was opened (its element, the element index after it, its top and placeholder height).</summary>
        internal readonly record struct StretchRecord(int ScrollIndex, int EndIndex, float Top, float Height, LayoutGroup Outer);

        internal static Context Ctx => Current ??= new Context(ScreenOf(Owner));
    }

    /// <summary>A layout group (vertical or horizontal), in the coordinates of the clip it was opened in.</summary>
    internal sealed class LayoutGroup
    {
        public readonly bool Horizontal;
        public readonly float X, Y;
        public float CurX, CurY;
        public float ExtentX, ExtentY;
        public float? FixedWidth, FixedHeight, MinWidth, MinHeight;
        public int ScrollIndex = -1;
        public LayoutGroup Parent;

        /// <summary>
        /// Plan 2050: the controls of a horizontal group whose style stretches them vertically (IMGUI's stretchHeight): each takes the row's height when
        /// the group ends. Controls that do not stretch keep their own height at the row's top.
        /// </summary>
        public List<GuiElement> Stretched;

        /// <summary>Plan 2010: the right edge the group's items may reach, in the group's own coordinates (+infinity: no window, no expansion).</summary>
        public float RightEdge = float.PositiveInfinity;

        /// <summary>Plan 2010: a group with ExpandWidth takes the width left in its parent.</summary>
        public bool ExpandWidth;

        /// <summary>Plan 2010: a scroll view's content group: the viewport's height is fitted to the window once its window is laid out.</summary>
        public bool StretchHeight;
        public float ViewportY, ViewportH;

        /// <summary>Plan 2010: the group a scroll view was opened in (its height is fitted against that group's extent).</summary>
        public LayoutGroup Outer;

        public LayoutGroup(bool horizontal, float x, float y)
        {
            Horizontal = horizontal;
            X = CurX = ExtentX = x;
            Y = CurY = ExtentY = y;
        }

        public const float Spacing = 4f; // [H] the default skin's margins

        public Rect Take(float w, float h)
        {
            var r = new Rect(CurX, CurY, w, h);
            if (Horizontal)
                CurX += w + Spacing;
            else
                CurY += h + Spacing;
            ExtentX = Math.Max(ExtentX, r.x + w);
            ExtentY = Math.Max(ExtentY, r.y + h);
            return r;
        }

        public void Skip(float px)
        {
            if (Horizontal)
                CurX += px;
            else
                CurY += px;
            ExtentX = Math.Max(ExtentX, CurX);
            ExtentY = Math.Max(ExtentY, CurY);
        }
    }

    /// <summary>The drawing state inside one window: the clip/group offsets, the layout stack, the control counter.</summary>
    internal sealed class Context
    {
        public readonly GuiWindow Window;
        public LayoutGroup Layout;
        public readonly Stack<(float Ox, float Oy, int Clip, LayoutGroup Layout)> Groups = new();
        public float OffsetX, OffsetY;
        public int Clip = -1;
        public int ControlCount;
        public Rect LastRect;

        /// <summary>Plan 2325: the rectangle the layout last took, until the next draw. A draw of that rectangle is a layout item.</summary>
        public Rect TakenRect;
        public bool TakenPending;

        /// <summary>Plan 2010: the window's stretchable scroll view, fitted when the window is done (one a window).</summary>
        public GuiRecorder.StretchRecord? Stretch;

        public Context(GuiWindow window) => Window = window;

        // Plan 1960: a control's key is the same string every pass (window, owner and the control's index), so it is made once and kept; the
        // concatenation was three strings for each interactive control in each pass.
        private static readonly Dictionary<(string Owner, int WindowId, int Index), string> KeyStrings = new();

        public string NextKey()
        {
            var index = ControlCount++;
            var at = (Window.Owner, Window.Id, index);
            if (KeyStrings.TryGetValue(at, out var key))
                return key;
            if (KeyStrings.Count >= 8192)
                KeyStrings.Clear();
            key = Window.Id + "/" + Window.Owner + "/" + index;
            KeyStrings[at] = key;
            return key;
        }

        public GuiElement Add(GuiElementKind kind, Rect r, string text, GUIStyle style)
        {
            var e = GuiRecorder.NewElement();
            e.Kind = kind;
            e.X = OffsetX + r.x;
            e.Y = OffsetY + r.y;
            e.Width = r.width;
            e.Height = r.height;
            e.Text = text ?? "";
            e.Style = style?.name ?? "";
            e.FontSize = style?.fontSize ?? 0;
            e.Bold = style != null && (style.fontStyle == FontStyle.Bold || style.fontStyle == FontStyle.BoldAndItalic);
            e.Alignment = style == null ? 0 : (int)style.alignment;
            // Plan 2049: the style's padding is the text's inset in the element (the layout already counts it in the element's width).
            if (style?.padding is { } pad)
            {
                e.PadLeft = pad.left;
                e.PadRight = pad.right;
                e.PadTop = pad.top;
                e.PadBottom = pad.bottom;
            }
            e.Enabled = GUI.enabled;
            e.ClipIndex = Clip;
            // Plan 2050: the picture the style paints under the control (null for a style with no visible background: most do not).
            e.Look = GuiStyleLook.Of(style);
            var c = GUI.color;
            var tc = kind == GuiElementKind.Label && style != null ? style.normal.textColor : Color.white;
            e.R = c.r * tc.r;
            e.G = c.g * tc.g;
            e.B = c.b * tc.b;
            e.A = c.a * tc.a;
            Window.Elements.Add(e);
            return e;
        }

        public LayoutGroup EnsureLayout() => Layout ??= new LayoutGroup(false, 0f, 0f);
    }
}
