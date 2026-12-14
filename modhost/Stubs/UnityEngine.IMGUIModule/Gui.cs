// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.ModHost.Native.Gui;

// Plan 1617 (ADR-020): the immediate-mode GUI a mod draws its windows with in OnGUI (Near Future Electrical's reactor and capacitor windows; the
// members it binds to are listed by docs/analysis-tools/modsigs). Names, overloads, field/property shapes and enum values are loader literals from the
// engine vendor's public script reference; behaviour (sizes, spacing, the one pass a frame) is ours and labelled. Every call records into GuiRecorder.
namespace UnityEngine
{
    /// <summary>Plan 1646: whether a control takes keyboard focus (script reference FocusType; values in its documented order [P]).</summary>
    public enum FocusType
    {
        Native = 0,
        Keyboard = 1,
        Passive = 2,
    }

    /// <summary>Script reference EventType; values in its documented order [P].</summary>
    public enum EventType
    {
        MouseDown = 0,
        MouseUp = 1,
        MouseMove = 2,
        MouseDrag = 3,
        KeyDown = 4,
        KeyUp = 5,
        ScrollWheel = 6,
        Repaint = 7,
        Layout = 8,
        DragUpdated = 9,
        DragPerform = 10,
        Ignore = 11,
        Used = 12,
        ValidateCommand = 13,
        ExecuteCommand = 14,
        DragExited = 15,
        ContextClick = 16,
        MouseEnterWindow = 20,
        MouseLeaveWindow = 21,
    }

    /// <summary>Script reference EventModifiers; values in its documented order [P].</summary>
    [Flags]
    public enum EventModifiers
    {
        None = 0,
        Shift = 1,
        Control = 2,
        Alt = 4,
        Command = 8,
        Numeric = 16,
        CapsLock = 32,
        FunctionKey = 64,
    }

    /// <summary>The event a GUI pass is for (plan 1987: a Layout or Repaint pass, or an input's event pass; see <see cref="GuiRecorder"/>).</summary>
    public class Event
    {
        public static Event current { get; set; } = new Event { type = EventType.Repaint };

        /// <summary>Plan 1758: a keyboard event for a key name (no key is held by the host; the event carries the type only [H]).</summary>
        public static Event KeyboardEvent(string key)
        {
            // Plan 2109: the modifier prefixes of the script reference's key syntax (^ control, % command, & alt, # shift) set the flags a formatter reads.
            var e = new Event { type = EventType.KeyDown };
            foreach (var c in key ?? "")
            {
                if (c == '^' || c == '%')
                    e.control = true;
                else if (c == '&')
                    e.alt = true;
                else if (c == '#')
                    e.shift = true;
                else
                {
                    e.keyCode = KeyFromName(key.Substring(key.IndexOf(c)));
                    break;
                }
            }
            return e;
        }

        private static KeyCode KeyFromName(string name)
        {
            if (name.Length == 1)
            {
                var c = char.ToLowerInvariant(name[0]);
                // The engine's key codes of a printable key are its lower-case character code (letters, digits, backslash) [P].
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '\\')
                    return (KeyCode)c;
            }
            return Enum.TryParse<KeyCode>(name.Trim('[', ']'), true, out var k) ? k : KeyCode.None;
        }

        /// <summary>Plan 2109: the held modifier keys as flags (KSPDev's keyboard-event formatter reads it; the missing member threw in the winch window's title).</summary>
        public EventModifiers modifiers
        {
            get => (shift ? EventModifiers.Shift : 0) | (control ? EventModifiers.Control : 0) | (alt ? EventModifiers.Alt : 0);
            set
            {
                shift = (value & EventModifiers.Shift) != 0;
                control = (value & EventModifiers.Control) != 0;
                alt = (value & EventModifiers.Alt) != 0;
            }
        }

        public EventType type { get; set; }
        public EventType rawType => type;
        public Vector2 mousePosition { get; set; }
        public Vector2 delta { get; set; }
        public int button { get; set; }
        public int clickCount { get; set; }
        public KeyCode keyCode { get; set; }
        public char character { get; set; }
        public bool shift { get; set; }
        public bool control { get; set; }
        public bool alt { get; set; }
        public string commandName { get; set; } = "";

        public bool isMouse => type == EventType.MouseDown || type == EventType.MouseUp || type == EventType.MouseMove || type == EventType.MouseDrag;
        public bool isKey => type == EventType.KeyDown || type == EventType.KeyUp;
        public bool isScrollWheel => type == EventType.ScrollWheel;

        public void Use() => type = EventType.Used;

        /// <summary>
        /// Plan 2125: the engine's equality of two events: the same type and, for a key event, the same key code and the same held modifiers (a mod compares the
        /// pressed key with a key it configured: KAS's cable pick-up). Other events are equal when their type is [P: the script reference's member list, H: the rest].
        /// </summary>
        public override bool Equals(object obj)
        {
            if (obj is not Event other)
                return false;
            if (ReferenceEquals(this, other))
                return true;
            if (type != other.type)
                return false;
            return !isKey || (keyCode == other.keyCode && modifiers == other.modifiers);
        }

        public override int GetHashCode() => isKey ? ((int)type * 397) ^ ((int)keyCode * 31) ^ (int)modifiers : (int)type;

        /// <summary>Plan 1960: sets every field to a new event's defaults, so the pass reuses one object for its repaint and press events.</summary>
        internal Event ResetTo(EventType eventType)
        {
            type = eventType;
            mousePosition = default;
            delta = default;
            button = 0;
            clickCount = 0;
            keyCode = default;
            character = default;
            shift = false;
            control = false;
            alt = false;
            commandName = "";
            return this;
        }
    }

    /// <summary>A style's colours and background for one state.</summary>
    public class GUIStyleState
    {
        /// <summary>
        /// The state's background. Plan 1642: never null (a shared 1 x 1 texture until a mod sets one): every style of the game's skins has one, and the
        /// toolbar wrapper's options window reads its size [C: it threw a null reference on the unset one] [H: the blank picture].
        /// </summary>
        public Texture2D background
        {
            get => _background ?? (_blank ??= new Texture2D(1, 1));
            set => _background = value;
        }

        private Texture2D _background;
        private static Texture2D _blank;

        /// <summary>Plan 2050: the background the mod set, or null (the getter's shared blank is not one).</summary>
        internal Texture2D OwnBackground => _background;

        public Color textColor { get; set; } = Color.white; // [H] the default skin's text is light
        public Texture2D[] scaledBackgrounds { get; set; } = Array.Empty<Texture2D>();
    }

    /// <summary>A style. Only the text size, weight, alignment, padding and colours are read by the layer.</summary>
    public partial class GUIStyle
    {
        public GUIStyle()
        {
        }

        /// <summary>The size of content of the given size inside this style: the size itself (padding is not modelled here) [H].</summary>
        public Vector2 CalcScreenSize(Vector2 contentSize) => contentSize;

        public GUIStyle(GUIStyle other)
        {
            if (other == null)
                return;
            name = other.name;
            normal = Copy(other.normal);
            hover = Copy(other.hover);
            active = Copy(other.active);
            focused = Copy(other.focused);
            onNormal = Copy(other.onNormal);
            onHover = Copy(other.onHover);
            onActive = Copy(other.onActive);
            onFocused = Copy(other.onFocused);
            border = CopyOffset(other.border);
            padding = CopyOffset(other.padding);
            margin = CopyOffset(other.margin);
            overflow = CopyOffset(other.overflow);
            font = other.font;
            fontSize = other.fontSize;
            fontStyle = other.fontStyle;
            alignment = other.alignment;
            wordWrap = other.wordWrap;
            richText = other.richText;
            fixedWidth = other.fixedWidth;
            fixedHeight = other.fixedHeight;
            stretchWidth = other.stretchWidth;
            stretchHeight = other.stretchHeight;
            contentOffset = other.contentOffset;
        }

        private static GUIStyleState Copy(GUIStyleState s) => s == null ? new GUIStyleState() : new GUIStyleState { background = s.background, textColor = s.textColor };

        private static RectOffset CopyOffset(RectOffset o) => o == null ? new RectOffset() : new RectOffset(o.left, o.right, o.top, o.bottom);

        public static GUIStyle none => new GUIStyle { name = "none" };

        public string name { get; set; } = "";
        public GUIStyleState normal { get; set; } = new GUIStyleState();
        public GUIStyleState hover { get; set; } = new GUIStyleState();
        public GUIStyleState active { get; set; } = new GUIStyleState();
        public GUIStyleState focused { get; set; } = new GUIStyleState();
        public GUIStyleState onNormal { get; set; } = new GUIStyleState();
        public GUIStyleState onHover { get; set; } = new GUIStyleState();
        public GUIStyleState onActive { get; set; } = new GUIStyleState();
        public GUIStyleState onFocused { get; set; } = new GUIStyleState();
        public RectOffset border { get; set; } = new RectOffset();
        public RectOffset padding { get; set; } = new RectOffset();
        public RectOffset margin { get; set; } = new RectOffset();
        public RectOffset overflow { get; set; } = new RectOffset();
        public Font font { get; set; }
        public int fontSize { get; set; }
        public FontStyle fontStyle { get; set; }
        public TextAnchor alignment { get; set; }
        public bool wordWrap { get; set; }
        public bool richText { get; set; }
        public float fixedWidth { get; set; }
        public float fixedHeight { get; set; }
        public bool stretchWidth { get; set; }
        public bool stretchHeight { get; set; }
        public Vector2 contentOffset { get; set; }
        public float lineHeight => (fontSize > 0 ? fontSize : 12) * 1.25f;

        /// <summary>A style named in the current skin (script reference: a string converts to the skin's style of that name).</summary>
        public static implicit operator GUIStyle(string str) => GUI.skin.GetStyle(str);

        public Vector2 CalcSize(GUIContent content) => GuiSizes.Text(content?.text, this);

        public float CalcHeight(GUIContent content, float width) => GuiSizes.Text(content?.text, this).y;

        public void CalcMinMaxWidth(GUIContent content, out float minWidth, out float maxWidth) => minWidth = maxWidth = GuiSizes.Text(content?.text, this).x;
    }

    /// <summary>A set of styles (HighLogic.Skin is one).</summary>
    public class GUISkin : ScriptableObject
    {
        public GUISkin()
        {
            box = Named("box");
            label = Named("label");
            label.wordWrap = true; // Plan 2010: the built-in label style wraps (a label in a fixed-width window wraps at its edge) [H]
            textField = Named("textfield");
            textArea = Named("textarea");
            button = Named("button");
            toggle = Named("toggle");
            window = Named("window");
            window.padding = new RectOffset(8, 8, 20, 8); // [H] room for the title
            horizontalSlider = Named("horizontalslider");
            horizontalSliderThumb = Named("horizontalsliderthumb");
            verticalSlider = Named("verticalslider");
            verticalSliderThumb = Named("verticalsliderthumb");
            horizontalScrollbar = Named("horizontalscrollbar");
            verticalScrollbar = Named("verticalscrollbar");
            scrollView = Named("scrollview");
        }

        /// <summary>
        /// A skin style. Plan 1646: its normal and active states carry a 1 x 1 background texture named after the style, as the engine's skins have one
        /// (the toolbar wrapper's intro window reads the window background's members on its first frame; a null one threw) [H: the size; never drawn].
        /// </summary>
        private static GUIStyle Named(string n)
        {
            var bg = new Texture2D(1, 1) { name = "skin-" + n };
            return new GUIStyle
            {
                name = n,
                normal = new GUIStyleState { background = bg },
                hover = new GUIStyleState { background = bg },
                active = new GUIStyleState { background = bg },
                focused = new GUIStyleState { background = bg },
                onNormal = new GUIStyleState { background = bg },
            };
        }

        public Font font { get; set; }
        public GUIStyle box { get; set; }
        public GUIStyle label { get; set; }
        public GUIStyle textField { get; set; }
        public GUIStyle textArea { get; set; }
        public GUIStyle button { get; set; }
        public GUIStyle toggle { get; set; }
        public GUIStyle window { get; set; }
        public GUIStyle horizontalSlider { get; set; }
        public GUIStyle horizontalSliderThumb { get; set; }
        public GUIStyle verticalSlider { get; set; }
        public GUIStyle verticalSliderThumb { get; set; }
        public GUIStyle horizontalScrollbar { get; set; }
        public GUIStyle horizontalScrollbarThumb { get; set; } = new GUIStyle();
        public GUIStyle horizontalScrollbarLeftButton { get; set; } = new GUIStyle();
        public GUIStyle horizontalScrollbarRightButton { get; set; } = new GUIStyle();
        public GUIStyle verticalScrollbar { get; set; }
        public GUIStyle verticalScrollbarThumb { get; set; } = new GUIStyle();
        public GUIStyle verticalScrollbarUpButton { get; set; } = new GUIStyle();
        public GUIStyle verticalScrollbarDownButton { get; set; } = new GUIStyle();
        public GUIStyle scrollView { get; set; }
        public GUIStyle[] customStyles { get; set; } = Array.Empty<GUIStyle>();

        public GUIStyle FindStyle(string styleName)
        {
            foreach (var s in All())
                if (s != null && string.Equals(s.name, styleName, StringComparison.OrdinalIgnoreCase))
                    return s;
            return null;
        }

        public GUIStyle GetStyle(string styleName) => FindStyle(styleName) ?? new GUIStyle { name = styleName ?? "" };

        private IEnumerable<GUIStyle> All()
        {
            yield return box;
            yield return label;
            yield return textField;
            yield return textArea;
            yield return button;
            yield return toggle;
            yield return window;
            yield return horizontalSlider;
            yield return verticalSlider;
            yield return scrollView;
            foreach (var s in customStyles)
                yield return s;
        }
    }

    /// <summary>Text, an image and a tooltip.</summary>
    public class GUIContent
    {
        public GUIContent()
        {
        }

        public GUIContent(string text) => this.text = text;

        public GUIContent(Texture image) => this.image = image;

        public GUIContent(string text, Texture image)
        {
            this.text = text;
            this.image = image;
        }

        public GUIContent(string text, string tooltip)
        {
            this.text = text;
            this.tooltip = tooltip;
        }

        /// <summary>Plan 1631 (Kerbal Actuators): an image with a tooltip.</summary>
        public GUIContent(Texture image, string tooltip)
        {
            this.image = image;
            this.tooltip = tooltip;
        }

        public GUIContent(string text, Texture image, string tooltip)
        {
            this.text = text;
            this.image = image;
            this.tooltip = tooltip;
        }

        public GUIContent(GUIContent src)
        {
            if (src == null)
                return;
            text = src.text;
            image = src.image;
            tooltip = src.tooltip;
        }

        /// <summary>Plan 1642: a static field, as Kerbal Engineer binds it (a property gave "field not found").</summary>
        public static GUIContent none = new GUIContent("");

        public string text { get; set; } = "";
        public Texture image { get; set; }
        public string tooltip { get; set; } = "";
    }

    /// <summary>A layout option (GUILayout.Width and the rest).</summary>
    public sealed class GUILayoutOption
    {
        internal enum Kind
        {
            Width,
            Height,
            MinWidth,
            MaxWidth,
            MinHeight,
            MaxHeight,
            ExpandWidth,
            ExpandHeight,
        }

        internal readonly Kind What;
        internal readonly float Value;

        internal GUILayoutOption(Kind what, float value)
        {
            What = what;
            Value = value;
        }

        // Plan 1960: an option is immutable, so the one for a kind and a value is shared; a mod that writes GUILayout.Width(x) in its OnGUI gets no new object each pass.
        private static readonly Dictionary<(Kind What, float Value), GUILayoutOption> Shared = new();

        internal static GUILayoutOption Of(Kind what, float value)
        {
            if (Shared.TryGetValue((what, value), out var option))
                return option;
            if (Shared.Count >= 512)
                Shared.Clear();
            option = new GUILayoutOption(what, value);
            Shared[(what, value)] = option;
            return option;
        }
    }

    /// <summary>
    /// Text sizes the layout uses: the width of the widest line at the font size (plan 2023: the head's measure of the font it draws with, see
    /// <c>GuiRecorder.TextMeasure</c>; unset, 0.6 em a character [H]) plus the style's padding and 8 px; a line 1.6 times the font size.
    /// </summary>
    internal static class GuiSizes
    {
        /// <summary>Plan 2023: the head's measures, kept per (line, size): the layout asks for the same texts every pass.</summary>
        private static readonly Dictionary<(string Line, int Size), double> Measured = new();

        /// <summary>Plan 2023: a new measure gives new widths; the kept ones go.</summary>
        public static void ClearMeasured() => Measured.Clear();

        /// <summary>Plan 2023: the width of one line (no line break in it) at a font size, in window units.</summary>
        public static double LineWidth(string line, int size)
        {
            var measure = GuiRecorder.MeasureHook;
            if (measure == null)
                return line.Length * size * 0.6;
            if (Measured.TryGetValue((line, size), out var known))
                return known;
            if (Measured.Count >= 4096)
                Measured.Clear();
            var w = measure(line.Replace("\r", ""), size);
            Measured[(line, size)] = w;
            return w;
        }

        public static Vector2 Text(string text, GUIStyle style)
        {
            var fs = style != null && style.fontSize > 0 ? style.fontSize : 12;
            var pad = style?.padding ?? new RectOffset();
            var lines = (text ?? "").Split('\n');
            var widest = 0.0;
            foreach (var line in lines)
                widest = Math.Max(widest, LineWidth(line, fs));
            // Plan 2050: a style's fixed height overrides the height the text would take (IMGUI's GUIStyle.fixedHeight: "overrides the height that the
            // control would calculate for itself"). fixedWidth is not applied here (the width is the callers' own).
            var height = style != null && style.fixedHeight > 0f ? style.fixedHeight : Math.Max(20f, lines.Length * fs * 1.6f + pad.top + pad.bottom);
            return new Vector2((float)widest + 8f + pad.left + pad.right, height);
        }

        /// <summary>
        /// Plan 2010: the text wrapped at words to a width (the widths of <see cref="Text"/>), the lines joined with line breaks.
        /// A word longer than a line is broken; the text's own line breaks stay.
        /// </summary>
        public static string Wrap(string text, float width, GUIStyle style)
        {
            var fs = style != null && style.fontSize > 0 ? style.fontSize : 12;
            var pad = style?.padding ?? new RectOffset();
            var usable = width - 8f - pad.left - pad.right;
            bool Fits(string s) => s.Length <= 1 || LineWidth(s, fs) <= usable;
            var lines = new List<string>();
            foreach (var hard in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var line = "";
                foreach (var word in hard.Split(' '))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (Fits(candidate))
                    {
                        line = candidate;
                        continue;
                    }
                    if (line.Length > 0)
                        lines.Add(line);
                    line = word;
                    while (!Fits(line))
                    {
                        // The longest prefix that fits (one character at least).
                        var cut = line.Length - 1;
                        while (cut > 1 && !Fits(line[..cut]))
                            cut--;
                        lines.Add(line[..cut]);
                        line = line[cut..];
                    }
                }
                lines.Add(line);
            }
            return string.Join("\n", lines);
        }
    }

    /// <summary>The fixed-position GUI.</summary>
    public partial class GUI
    {
        public delegate void WindowFunction(int id);

        private static GUISkin _default;
        private static GUISkin _skin;

        public static GUISkin skin
        {
            get => _skin ??= _default ??= new GUISkin();
            set => _skin = value;
        }

        /// <summary>
        /// Plan 2032: drops the default skin, so the next read builds a fresh one. A mod that writes into <c>GUI.skin</c> (its styles' padding, font
        /// size, word wrap) changes the default skin for the whole process; <see cref="ResetState"/> clears only the pass's own skin. A new world
        /// (<c>NativeWorld</c>) calls this, and so does a test that depends on the engine's default styles.
        /// </summary>
        public static void ResetDefaultSkin()
        {
            _skin = null;
            _default = null;
        }

        public static Color color { get; set; } = Color.white;
        public static Color backgroundColor { get; set; } = Color.white;
        public static Color contentColor { get; set; } = Color.white;
        public static bool enabled { get; set; } = true;
        public static bool changed { get; set; }
        public static int depth { get; set; }
        public static string tooltip { get; set; } = "";

        /// <summary>Back to the defaults at the start of a pass (the engine resets them each frame [P]).</summary>
        internal static void ResetState()
        {
            _skin = null;
            color = backgroundColor = contentColor = Color.white;
            enabled = true;
            changed = false;
        }

        private static Context C => GuiRecorder.Ctx;

        internal static GuiElement Draw(GuiElementKind kind, Rect r, string text, GUIStyle style, bool interactive)
        {
            var c = C;
            c.LastRect = r;
            // Plan 2325: a draw of the rectangle the layout took just before is a layout item; the mod's own rectangle is not (FitStretch).
            var fromLayout = c.TakenPending && GuiRecorder.SameRect(c.TakenRect, r);
            c.TakenPending = false;
            var e = c.Add(kind, r, text, style);
            e.FromLayout = fromLayout;
            if (interactive)
                e.Key = c.NextKey();
            // Plan 2050: a control that stretches vertically takes the height of the horizontal row it is in (set when the row ends).
            if (style?.stretchHeight == true && c.Layout is { Horizontal: true } row)
                (row.Stretched ??= new List<GuiElement>()).Add(e);
            return e;
        }

        internal static bool Answer(GuiElement e, out (GuiAnswerKind Kind, float A, float B, string Text) a)
        {
            a = default;
            if (e.Key.Length == 0 || !GuiRecorder.TakeAnswer(e.Key, out a) || !e.Enabled)
                return false;
            changed = true;
            return true;
        }

        // ---- labels, boxes, textures ---------------------------------------------------------------------------------------

        public static void Label(Rect position, string text) => Draw(GuiElementKind.Label, position, WrapIn(position, text, skin.label), skin.label, false);
        public static void Label(Rect position, string text, GUIStyle style) => Draw(GuiElementKind.Label, position, WrapIn(position, text, style), style, false);
        public static void Label(Rect position, GUIContent content) => Draw(GuiElementKind.Label, position, WrapIn(position, content?.text, skin.label), skin.label, false);
        public static void Label(Rect position, GUIContent content, GUIStyle style) => Draw(GuiElementKind.Label, position, WrapIn(position, content?.text, style), style, false);

        /// <summary>
        /// Plan 2012: a label whose style wraps takes its lines at the width of the rectangle it is given (the original's GUI.Label wraps inside its rect).
        /// Without this, a message in a GUI.Label of a fixed-width window (KSPe's error box) ran past the window's right edge. Text that fits is unchanged.
        /// </summary>
        internal static string WrapIn(Rect position, string text, GUIStyle style)
        {
            if (style?.wordWrap != true || string.IsNullOrEmpty(text) || GuiSizes.Text(text, style).x <= position.width + 0.5f)
                return text;
            return GuiSizes.Wrap(text, position.width, style);
        }
        public static void Label(Rect position, Texture image) => DrawTexture(position, image);
        public static void Label(Rect position, Texture image, GUIStyle style) => DrawTexture(position, image);

        public static void Box(Rect position, string text) => Draw(GuiElementKind.Box, position, text, skin.box, false);
        public static void Box(Rect position, string text, GUIStyle style) => Draw(GuiElementKind.Box, position, text, style, false);
        public static void Box(Rect position, GUIContent content) => Draw(GuiElementKind.Box, position, content?.text, skin.box, false);
        public static void Box(Rect position, GUIContent content, GUIStyle style) => Draw(GuiElementKind.Box, position, content?.text, style, false);
        public static void Box(Rect position, Texture image) => DrawTexture(position, image);

        public static void DrawTexture(Rect position, Texture image) => DrawTextureWithTexCoords(position, image, new Rect(0f, 0f, 1f, 1f));
        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode) => DrawTexture(position, image);
        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode, bool alphaBlend) => DrawTexture(position, image);
        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode, bool alphaBlend, float imageAspect) => DrawTexture(position, image);

        public static void DrawTextureWithTexCoords(Rect position, Texture image, Rect texCoords) => DrawTextureWithTexCoords(position, image, texCoords, true);

        public static void DrawTextureWithTexCoords(Rect position, Texture image, Rect texCoords, bool alphaBlend)
        {
            var e = Draw(GuiElementKind.Texture, position, "", null, false);
            e.TextureName = image?.name ?? "";
            e.TextureObject = image as Texture2D;
            if (image is RenderTexture rt)
            {
                // Plan 1901: a camera's picture is made (or made again, once a second) when it is drawn, and the element names the picture.
                CameraRaster.Refresh(rt);
                e.TextureRender = rt;
            }
            e.U = texCoords.x;
            e.V = texCoords.y;
            e.UWidth = texCoords.width;
            e.VHeight = texCoords.height;
        }

        // ---- buttons and toggles ---------------------------------------------------------------------------------------------

        public static bool Button(Rect position, string text) => Button(position, text, skin.button);
        public static bool Button(Rect position, GUIContent content) => ImageButton(position, content?.text, content?.image, skin.button);
        public static bool Button(Rect position, GUIContent content, GUIStyle style) => ImageButton(position, content?.text, content?.image, style);

        /// <summary>
        /// Plan 2023: a button with a picture is drawn with the picture (the head draws it in the button when the button has no text). It was a button
        /// labelled with the picture's database name, which is empty for an icon the mod loaded itself, so the button drew nothing (Kerbal Alarm Clock's
        /// picture buttons).
        /// </summary>
        internal static bool ImageButton(Rect position, string text, Texture image, GUIStyle style)
        {
            var e = Draw(GuiElementKind.Button, position, text ?? "", style, true);
            SetPicture(e, image);
            return Answer(e, out var a) && a.Kind == GuiAnswerKind.Click;
        }

        /// <summary>
        /// Plan 2046: a control's picture, recorded as the texture draws record it (the name, the 2D object for its pixels, a render texture for a camera's
        /// picture). The head draws it inside the control, with or without text.
        /// </summary>
        internal static void SetPicture(GuiElement e, Texture image)
        {
            if (image == null)
                return;
            e.TextureName = image.name ?? "";
            e.TextureObject = image as Texture2D;
            e.TextureRender = image as RenderTexture;
        }

        public static bool Button(Rect position, Texture image) => ImageButton(position, "", image, skin.button);
        public static bool Button(Rect position, Texture image, GUIStyle style) => ImageButton(position, "", image, style);

        public static bool Button(Rect position, string text, GUIStyle style)
        {
            var e = Draw(GuiElementKind.Button, position, text, style, true);
            return Answer(e, out var a) && a.Kind == GuiAnswerKind.Click;
        }

        public static bool RepeatButton(Rect position, string text) => Button(position, text);
        public static bool RepeatButton(Rect position, string text, GUIStyle style) => Button(position, text, style);

        public static bool Toggle(Rect position, bool value, string text) => Toggle(position, value, text, skin.toggle);
        public static bool Toggle(Rect position, bool value, GUIContent content) => ToggleImage(position, value, content?.text, content?.image, skin.toggle);
        public static bool Toggle(Rect position, bool value, GUIContent content, GUIStyle style) => ToggleImage(position, value, content?.text, content?.image, style);

        /// <summary>Plan 2046: a toggle with a picture (GUI.Toggle(rect, value, texture)) keeps the picture; it was dropped, so the toggle drew nothing.</summary>
        public static bool Toggle(Rect position, bool value, Texture image) => ToggleImage(position, value, "", image, skin.toggle);
        public static bool Toggle(Rect position, bool value, Texture image, GUIStyle style) => ToggleImage(position, value, "", image, style);

        public static bool Toggle(Rect position, bool value, string text, GUIStyle style) => ToggleImage(position, value, text, null, style);

        internal static bool ToggleImage(Rect position, bool value, string text, Texture image, GUIStyle style)
        {
            var e = Draw(GuiElementKind.Toggle, position, text ?? "", style, true);
            SetPicture(e, image);
            e.Value = value ? 1f : 0f;
            if (!Answer(e, out var a))
                return value;
            return a.Kind == GuiAnswerKind.Value ? a.A > 0.5f : !value;
        }

        public static int Toolbar(Rect position, int selected, string[] texts) => Toolbar(position, selected, texts, skin.button);

        public static int Toolbar(Rect position, int selected, string[] texts, GUIStyle style) => Grid(position, selected, texts, texts?.Length ?? 1, style);

        public static int Toolbar(Rect position, int selected, GUIContent[] contents) => Grid(position, selected, Texts(contents), contents?.Length ?? 1, skin.button);

        public static int SelectionGrid(Rect position, int selected, string[] texts, int xCount) => Grid(position, selected, texts, xCount, skin.button);

        public static int SelectionGrid(Rect position, int selected, string[] texts, int xCount, GUIStyle style) => Grid(position, selected, texts, xCount, style);

        internal static string[] Texts(GUIContent[] contents)
        {
            if (contents == null)
                return Array.Empty<string>();
            var t = new string[contents.Length];
            for (var i = 0; i < t.Length; i++)
                t[i] = contents[i]?.text ?? "";
            return t;
        }

        internal static int Grid(Rect position, int selected, string[] texts, int xCount, GUIStyle style)
        {
            var e = Draw(GuiElementKind.Toolbar, position, "", style, true);
            e.Choices = texts ?? Array.Empty<string>();
            e.Columns = Math.Max(1, xCount);
            e.Value = selected;
            if (!Answer(e, out var a))
                return selected;
            return a.Kind == GuiAnswerKind.Value ? Math.Clamp((int)Math.Round(a.A), 0, Math.Max(0, e.Choices.Length - 1)) : selected;
        }

        // ---- sliders ---------------------------------------------------------------------------------------------------------

        public static float HorizontalSlider(Rect position, float value, float leftValue, float rightValue) =>
            Slider(position, value, leftValue, rightValue, skin.horizontalSlider, false);

        public static float HorizontalSlider(Rect position, float value, float leftValue, float rightValue, GUIStyle slider, GUIStyle thumb) =>
            Slider(position, value, leftValue, rightValue, slider, false);

        public static float VerticalSlider(Rect position, float value, float topValue, float bottomValue) =>
            Slider(position, value, topValue, bottomValue, skin.verticalSlider, true);

        public static float VerticalSlider(Rect position, float value, float topValue, float bottomValue, GUIStyle slider, GUIStyle thumb) =>
            Slider(position, value, topValue, bottomValue, slider, true);

        internal static float Slider(Rect position, float value, float a0, float a1, GUIStyle style, bool vertical)
        {
            var e = Draw(GuiElementKind.Slider, position, "", style, true);
            e.Value = value;
            e.Min = a0;
            e.Max = a1;
            e.Vertical = vertical;
            if (!Answer(e, out var a) || a.Kind != GuiAnswerKind.Value)
                return value;
            return Math.Clamp(a.A, Math.Min(a0, a1), Math.Max(a0, a1));
        }

        // ---- text ------------------------------------------------------------------------------------------------------------

        public static string TextField(Rect position, string text) => Text(position, text, -1, skin.textField, GuiElementKind.TextField);
        public static string TextField(Rect position, string text, int maxLength) => Text(position, text, maxLength, skin.textField, GuiElementKind.TextField);
        public static string TextField(Rect position, string text, GUIStyle style) => Text(position, text, -1, style, GuiElementKind.TextField);
        public static string TextField(Rect position, string text, int maxLength, GUIStyle style) => Text(position, text, maxLength, style, GuiElementKind.TextField);
        public static string TextArea(Rect position, string text) => Text(position, text, -1, skin.textArea, GuiElementKind.TextArea);
        public static string TextArea(Rect position, string text, int maxLength) => Text(position, text, maxLength, skin.textArea, GuiElementKind.TextArea);
        public static string TextArea(Rect position, string text, GUIStyle style) => Text(position, text, -1, style, GuiElementKind.TextArea);
        public static string TextArea(Rect position, string text, int maxLength, GUIStyle style) => Text(position, text, maxLength, style, GuiElementKind.TextArea);

        internal static string Text(Rect position, string text, int maxLength, GUIStyle style, GuiElementKind kind)
        {
            var e = Draw(kind, position, text, style, true);
            e.Max = maxLength;
            text ??= "";
            // Plan 1619: a click focuses the field with the cursor at the end; typed text carries its cursor. Value is the cursor (-1 without focus).
            var result = text;
            if (Answer(e, out var a))
            {
                if (a.Kind == GuiAnswerKind.Click)
                    GuiRecorder.Focus(e.Key, text.Length);
                else if (a.Kind == GuiAnswerKind.Text)
                {
                    var t = a.Text ?? "";
                    result = maxLength >= 0 && t.Length > maxLength ? t.Substring(0, maxLength) : t;
                    GuiRecorder.Focus(e.Key, a.A < 0 ? result.Length : (int)a.A);
                }
            }
            e.Value = GuiRecorder.FocusedKey == e.Key ? Math.Min(GuiRecorder.FocusCursor, result.Length) : -1;
            return result;
        }

        // ---- groups, scroll views, windows -----------------------------------------------------------------------------------

        public static void BeginGroup(Rect position) => BeginGroup(position, "", GUIStyle.none);
        public static void BeginGroup(Rect position, GUIStyle style) => BeginGroup(position, "", style);
        public static void BeginGroup(Rect position, string text) => BeginGroup(position, text, GUIStyle.none);
        public static void BeginGroup(Rect position, GUIContent content) => BeginGroup(position, content?.text, GUIStyle.none);
        public static void BeginGroup(Rect position, GUIContent content, GUIStyle style) => BeginGroup(position, content?.text, style);

        public static void BeginGroup(Rect position, string text, GUIStyle style)
        {
            var c = C;
            // Plan 2360: a group (and a layout area) paints its style's background with no text too, as the original does: a mod's panel drawn as
            // GUILayout.BeginArea(rect, skin.window) had no frame.
            if (!string.IsNullOrEmpty(text) || (style is not null && !ReferenceEquals(style, GUIStyle.none) && style.normal?.background is not null))
                Draw(GuiElementKind.Box, position, text, style, false);
            c.Groups.Push((c.OffsetX, c.OffsetY, c.Clip, c.Layout));
            c.OffsetX += position.x;
            c.OffsetY += position.y;
            c.Layout = null;
        }

        public static void EndGroup()
        {
            var c = C;
            if (c.Groups.Count == 0)
                return;
            var g = c.Groups.Pop();
            c.OffsetX = g.Ox;
            c.OffsetY = g.Oy;
            c.Clip = g.Clip;
            c.Layout = g.Layout;
        }

        public static Vector2 BeginScrollView(Rect position, Vector2 scrollPosition, Rect viewRect) =>
            BeginScrollView(position, scrollPosition, viewRect, false, false);

        public static Vector2 BeginScrollView(Rect position, Vector2 scrollPosition, Rect viewRect, bool alwaysShowHorizontal, bool alwaysShowVertical)
        {
            var c = C;
            var e = Draw(GuiElementKind.ScrollView, position, "", skin.scrollView, true);
            e.ContentWidth = viewRect.width;
            e.ContentHeight = viewRect.height;
            var pos = scrollPosition;
            if (Answer(e, out var a) && a.Kind == GuiAnswerKind.Scroll)
                pos = new Vector2(a.A, a.B);
            pos = new Vector2(Math.Clamp(pos.x, 0f, Math.Max(0f, viewRect.width - position.width)), Math.Clamp(pos.y, 0f, Math.Max(0f, viewRect.height - position.height)));
            e.ScrollX = pos.x;
            e.ScrollY = pos.y;
            c.Groups.Push((c.OffsetX, c.OffsetY, c.Clip, c.Layout));
            c.OffsetX += position.x - pos.x;
            c.OffsetY += position.y - pos.y;
            c.Clip = c.Window.Elements.Count - 1;
            c.Layout = null;
            return pos;
        }

        public static void EndScrollView() => EndGroup();

        public static void EndScrollView(bool handleScrollWheel) => EndGroup();

        public static Rect Window(int id, Rect clientRect, WindowFunction func, string text) => GuiRecorder.Window(id, clientRect, func, text, skin.window, false);
        public static Rect Window(int id, Rect clientRect, WindowFunction func, string text, GUIStyle style) => GuiRecorder.Window(id, clientRect, func, text, style, false);
        public static Rect Window(int id, Rect clientRect, WindowFunction func, GUIContent content) => GuiRecorder.Window(id, clientRect, func, content?.text, skin.window, false);
        public static Rect Window(int id, Rect clientRect, WindowFunction func, GUIContent title, GUIStyle style) => GuiRecorder.Window(id, clientRect, func, title?.text, style, false);
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, string text) => GuiRecorder.Window(id, clientRect, func, text, skin.window, false);

        // Plan 1646: the click-through blocker wraps every window form; a texture title draws as an untitled window [H], a modal one as a plain one.
        public static Rect Window(int id, Rect clientRect, WindowFunction func, Texture image) => GuiRecorder.Window(id, clientRect, func, "", skin.window, false);
        public static Rect Window(int id, Rect clientRect, WindowFunction func, Texture image, GUIStyle style) => GuiRecorder.Window(id, clientRect, func, "", style, false);
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, string text, GUIStyle style) => GuiRecorder.Window(id, clientRect, func, text, style, false);
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, GUIContent content) => GuiRecorder.Window(id, clientRect, func, content?.text, skin.window, false);
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, GUIContent content, GUIStyle style) => GuiRecorder.Window(id, clientRect, func, content?.text, style, false);
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, Texture image) => GuiRecorder.Window(id, clientRect, func, "", skin.window, false);
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, Texture image, GUIStyle style) => GuiRecorder.Window(id, clientRect, func, "", style, false);

        /// <summary>Plan 1646: the GUI transform. Identity; a set is kept but not applied to drawing [H] (the head lays windows out itself).</summary>
        public static Matrix4x4 matrix { get; set; } = Matrix4x4.identity;

        public static void DragWindow()
        {
            C.Window.Draggable = true;
            GuiRecorder.DragArea(new Rect(0f, 0f, 1e6f, 1e6f)); // the whole window (its height may not be final yet in a layout window)
        }

        public static void DragWindow(Rect position)
        {
            C.Window.Draggable = true;
            GuiRecorder.DragArea(position);
        }

        public static void FocusWindow(int windowID) { }

        public static void BringWindowToFront(int windowID) { }

        public static void BringWindowToBack(int windowID) { }

        public static void UnfocusWindow() { }

        public static void FocusControl(string name) { }

        public static void SetNextControlName(string name) { }

        public static string GetNameOfFocusedControl() => "";
    }

    /// <summary>The automatic-layout GUI: each call takes the next rectangle of the current group [H sizes, see GuiSizes].</summary>
    public partial class GUILayout
    {
        public static GUILayoutOption Width(float width) => GUILayoutOption.Of(GUILayoutOption.Kind.Width, width);
        public static GUILayoutOption Height(float height) => GUILayoutOption.Of(GUILayoutOption.Kind.Height, height);
        public static GUILayoutOption MinWidth(float minWidth) => GUILayoutOption.Of(GUILayoutOption.Kind.MinWidth, minWidth);
        public static GUILayoutOption MaxWidth(float maxWidth) => GUILayoutOption.Of(GUILayoutOption.Kind.MaxWidth, maxWidth);
        public static GUILayoutOption MinHeight(float minHeight) => GUILayoutOption.Of(GUILayoutOption.Kind.MinHeight, minHeight);
        public static GUILayoutOption MaxHeight(float maxHeight) => GUILayoutOption.Of(GUILayoutOption.Kind.MaxHeight, maxHeight);
        public static GUILayoutOption ExpandWidth(bool expand) => GUILayoutOption.Of(GUILayoutOption.Kind.ExpandWidth, expand ? 1f : 0f);
        public static GUILayoutOption ExpandHeight(bool expand) => GUILayoutOption.Of(GUILayoutOption.Kind.ExpandHeight, expand ? 1f : 0f);

        internal static Rect Take(Vector2 natural, GUILayoutOption[] options)
        {
            var g = GuiRecorder.Ctx.EnsureLayout();
            return TakeSized(WidthOf(natural.x, options, g), natural.y, options);
        }

        /// <summary>Plan 2010: the width a layout item takes: its natural width, its Width option, or (ExpandWidth) what its group has left.</summary>
        internal static float WidthOf(float natural, GUILayoutOption[] options, LayoutGroup g)
        {
            float w = natural;
            var fixedWidth = false;
            var expand = false;
            if (options != null)
                foreach (var o in options)
                    switch (o?.What)
                    {
                        case GUILayoutOption.Kind.Width: w = o.Value; fixedWidth = true; break;
                        case GUILayoutOption.Kind.MinWidth: w = Math.Max(w, o.Value); break;
                        case GUILayoutOption.Kind.MaxWidth: w = Math.Min(w, o.Value); break;
                        case GUILayoutOption.Kind.ExpandWidth: expand = o.Value > 0.5f; break;
                    }
            if (expand && !fixedWidth)
            {
                var left = Remaining(g);
                if (left > w)
                    w = left;
            }
            return w;
        }

        /// <summary>Plan 2010: the width a vertical group has left from its current position to its right edge; -1 where there is no edge (a horizontal group, no window).</summary>
        internal static float Remaining(LayoutGroup g) => g == null || g.Horizontal || float.IsPositiveInfinity(g.RightEdge) ? -1f : g.RightEdge - g.CurX;

        /// <summary>The rectangle a layout item of a given width and natural height takes (its height options apply; the width is final).</summary>
        internal static Rect TakeSized(float w, float natural, GUILayoutOption[] options)
        {
            float h = natural;
            if (options != null)
                foreach (var o in options)
                    switch (o?.What)
                    {
                        case GUILayoutOption.Kind.Height: h = o.Value; break;
                        case GUILayoutOption.Kind.MinHeight: h = Math.Max(h, o.Value); break;
                        case GUILayoutOption.Kind.MaxHeight: h = Math.Min(h, o.Value); break;
                    }
            var c = GuiRecorder.Ctx;
            var r = c.EnsureLayout().Take(w, h);
            c.LastRect = r;
            c.TakenRect = r; // Plan 2325
            c.TakenPending = true;
            return r;
        }

        /// <summary>Plan 2010: the value of the last option of a kind, if one is given.</summary>
        private static float? OptionValue(GUILayoutOption[] options, GUILayoutOption.Kind kind)
        {
            float? value = null;
            if (options != null)
                foreach (var o in options)
                    if (o?.What == kind)
                        value = o.Value;
            return value;
        }

        private static Vector2 Size(string text, GUIStyle style) => GuiSizes.Text(text, style);

        public static void Label(string text, params GUILayoutOption[] options) => Label(text, GUI.skin.label, options);
        public static void Label(GUIContent content, params GUILayoutOption[] options) => Label(content?.text, GUI.skin.label, options);
        public static void Label(GUIContent content, GUIStyle style, params GUILayoutOption[] options) => Label(content?.text, style, options);
        public static void Label(Texture image, params GUILayoutOption[] options) => GUI.DrawTexture(Take(new Vector2(32f, 32f), options), image);
        public static void Label(Texture image, GUIStyle style, params GUILayoutOption[] options) => GUI.DrawTexture(Take(new Vector2(32f, 32f), options), image);
        /// <summary>
        /// Plan 2010: a label takes the width it is given (its natural width, an expanded or fixed one). With the style's word wrap, text wider than
        /// that width is wrapped to it, as the original's labels are inside a fixed-width window; otherwise it is cut at the edge.
        /// </summary>
        public static void Label(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            var g = GuiRecorder.Ctx.EnsureLayout();
            var natural = Size(text, style);
            var w = WidthOf(natural.x, options, g);
            var shown = text ?? "";
            var h = natural.y;
            // Plan 2049: a label in a row takes its one-line width, at least its natural one, and is not wrapped. A width the mod gave it is
            // measured in the original's font; in this one a word or two it was sized for wrapped onto a second line in the row ("Alarm / List" in
            // Kerbal Alarm Clock's header, the row's other controls pushed off it). A label in a column still wraps at the width it is given.
            var inRow = g.Horizontal;
            if (inRow)
                w = Math.Max(w, natural.x);
            else if (style?.wordWrap == true)
            {
                var left = Remaining(g);
                if (left > 0 && w > left)
                    w = left;
                if (natural.x > w + 0.5f)
                {
                    shown = GuiSizes.Wrap(shown, w, style);
                    h = GuiSizes.Text(shown, style).y;
                }
            }
            var drawn = GuiRecorder.Ctx.Window.Elements;
            var before = drawn.Count;
            GUI.Label(TakeSized(w, h, options), shown, style);
            if (drawn.Count > before)
            {
                drawn[^1].Wrapped = shown != (text ?? "");
                drawn[^1].InRow = inRow;
            }
        }

        public static void Box(string text, params GUILayoutOption[] options) => Box(text, GUI.skin.box, options);
        public static void Box(GUIContent content, params GUILayoutOption[] options) => Box(content?.text, GUI.skin.box, options);
        public static void Box(GUIContent content, GUIStyle style, params GUILayoutOption[] options) => Box(content?.text, style, options);
        public static void Box(string text, GUIStyle style, params GUILayoutOption[] options) => GUI.Box(Take(Size(text, style), options), text, style);

        public static bool Button(string text, params GUILayoutOption[] options) => Button(text, GUI.skin.button, options);
        public static bool Button(GUIContent content, params GUILayoutOption[] options) => ImageButtonOf(content?.text, content?.image, GUI.skin.button, options);
        public static bool Button(GUIContent content, GUIStyle style, params GUILayoutOption[] options) => ImageButtonOf(content?.text, content?.image, style, options);
        public static bool Button(Texture image, params GUILayoutOption[] options) => ImageButtonOf("", image, GUI.skin.button, options);
        public static bool Button(Texture image, GUIStyle style, params GUILayoutOption[] options) => ImageButtonOf("", image, style, options);

        /// <summary>
        /// Plan 2023: a button with a picture and no text is a 32 px square (as the picture button always was); with text it is sized to the text, and the
        /// picture, when there is one, is drawn in it.
        /// </summary>
        private static bool ImageButtonOf(string text, Texture image, GUIStyle style, GUILayoutOption[] options)
        {
            var size = PictureSize(text, image, Size(text ?? "", style), 0f);
            return GUI.ImageButton(Take(size, options), text ?? "", image, style);
        }

        /// <summary>
        /// Plan 2052: the natural size of a control with a picture. A picture alone is a 32 px square. A picture with text takes the text's size plus the
        /// picture's square (the control's height less 6 px, as the head draws it) and its 6 px gap, so the text is not laid out over the picture (it was
        /// sized to the text alone, and the head drew the picture over the text's room). <paramref name="box"/> is a toggle's box, when it has no picture.
        /// </summary>
        private static Vector2 PictureSize(string text, Texture image, Vector2 textSize, float box)
        {
            if (image == null)
                return new Vector2(textSize.x + box, textSize.y);
            if (string.IsNullOrEmpty(text))
                return new Vector2(32f, 32f);
            return new Vector2(textSize.x + textSize.y, textSize.y);
        }
        public static bool Button(string text, GUIStyle style, params GUILayoutOption[] options) => GUI.Button(Take(Size(text, style), options), text, style);
        public static bool RepeatButton(string text, params GUILayoutOption[] options) => Button(text, options);

        /// <summary>Plan 1631 (Kerbal Actuators): an image button that is down while held (here: a click, as the text form).</summary>
        public static bool RepeatButton(Texture image, params GUILayoutOption[] options) => Button(image, options);
        public static bool RepeatButton(string text, GUIStyle style, params GUILayoutOption[] options) => Button(text, style, options);

        /// <summary>Plan 2109: the content form (KSPDev's push-button helper, the winch remote's motor buttons); a click, as the other forms.</summary>
        public static bool RepeatButton(GUIContent content, GUIStyle style, params GUILayoutOption[] options) => Button(content, style, options);
        public static bool RepeatButton(GUIContent content, params GUILayoutOption[] options) => Button(content, options);

        public static bool Toggle(bool value, string text, params GUILayoutOption[] options) => Toggle(value, text, GUI.skin.toggle, options);
        public static bool Toggle(bool value, GUIContent content, params GUILayoutOption[] options) => ToggleOf(value, content?.text, content?.image, GUI.skin.toggle, options);
        public static bool Toggle(bool value, GUIContent content, GUIStyle style, params GUILayoutOption[] options) => ToggleOf(value, content?.text, content?.image, style, options);

        public static bool Toggle(bool value, string text, GUIStyle style, params GUILayoutOption[] options) => ToggleOf(value, text, null, style, options);

        /// <summary>
        /// Plan 2046: a toggle's layout. A picture with no text is a 32 px square, as a picture button is (Plan 2023); with text it is the text plus the box's
        /// 20 px; with a picture and text, the text plus the picture's square (Plan 2052, <see cref="PictureSize"/>). The picture (when there is one) is kept by the toggle's recorder (GUI.ToggleImage).
        /// </summary>
        internal static bool ToggleOf(bool value, string text, Texture image, GUIStyle style, GUILayoutOption[] options)
        {
            var size = PictureSize(text, image, Size(text ?? "", style), 20f);
            return GUI.ToggleImage(Take(size, options), value, text ?? "", image, style);
        }

        public static string TextField(string text, params GUILayoutOption[] options) => TextField(text, -1, GUI.skin.textField, options);
        public static string TextField(string text, int maxLength, params GUILayoutOption[] options) => TextField(text, maxLength, GUI.skin.textField, options);
        public static string TextField(string text, GUIStyle style, params GUILayoutOption[] options) => TextField(text, -1, style, options);

        public static string TextField(string text, int maxLength, GUIStyle style, params GUILayoutOption[] options) =>
            GUI.Text(Take(new Vector2(Math.Max(80f, Size(text, style).x), Size(text, style).y), options), text, maxLength, style, GuiElementKind.TextField);

        public static string TextArea(string text, params GUILayoutOption[] options) => TextArea(text, -1, GUI.skin.textArea, options);
        public static string TextArea(string text, int maxLength, params GUILayoutOption[] options) => TextArea(text, maxLength, GUI.skin.textArea, options);
        public static string TextArea(string text, GUIStyle style, params GUILayoutOption[] options) => TextArea(text, -1, style, options);

        public static string TextArea(string text, int maxLength, GUIStyle style, params GUILayoutOption[] options) =>
            GUI.Text(Take(new Vector2(Math.Max(80f, Size(text, style).x), Size(text, style).y), options), text, maxLength, style, GuiElementKind.TextArea);

        public static float HorizontalSlider(float value, float leftValue, float rightValue, params GUILayoutOption[] options) =>
            GUI.Slider(Take(new Vector2(100f, 20f), options), value, leftValue, rightValue, GUI.skin.horizontalSlider, false);

        public static float HorizontalSlider(float value, float leftValue, float rightValue, GUIStyle slider, GUIStyle thumb, params GUILayoutOption[] options) =>
            GUI.Slider(Take(new Vector2(100f, 20f), options), value, leftValue, rightValue, slider, false);

        public static float VerticalSlider(float value, float topValue, float bottomValue, params GUILayoutOption[] options) =>
            GUI.Slider(Take(new Vector2(20f, 100f), options), value, topValue, bottomValue, GUI.skin.verticalSlider, true);

        public static int Toolbar(int selected, string[] texts, params GUILayoutOption[] options) => Toolbar(selected, texts, GUI.skin.button, options);

        public static int Toolbar(int selected, string[] texts, GUIStyle style, params GUILayoutOption[] options) =>
            GUI.Grid(Take(new Vector2(GridWidth(texts, style, Math.Max(1, texts?.Length ?? 1)), 22f), options), selected, texts, texts?.Length ?? 1, style);

        /// <summary>
        /// Plan 2023: a grid's cells are all as wide as its widest text (plus the style's padding), as Unity's grids size them, so a tab's text is not cut
        /// (FAR's debug window's tabs were 80 px each, and "Difficulty and Scale" was cut to "Difficulty an"). No text: 80 px a cell.
        /// </summary>
        private static float GridWidth(string[] texts, GUIStyle style, int columns)
        {
            float widest = 0f;
            if (texts != null)
                foreach (var t in texts)
                    widest = Math.Max(widest, GuiSizes.Text(t, style ?? GUI.skin.button).x);
            return (widest > 0f ? widest : 80f) * columns;
        }

        public static int Toolbar(int selected, GUIContent[] contents, params GUILayoutOption[] options) => Toolbar(selected, GUI.Texts(contents), GUI.skin.button, options);

        public static int SelectionGrid(int selected, string[] texts, int xCount, params GUILayoutOption[] options) => SelectionGrid(selected, texts, xCount, GUI.skin.button, options);

        public static int SelectionGrid(int selected, string[] texts, int xCount, GUIStyle style, params GUILayoutOption[] options)
        {
            var n = texts?.Length ?? 1;
            var cols = Math.Max(1, xCount);
            var rows = (n + cols - 1) / cols;
            return GUI.Grid(Take(new Vector2(GridWidth(texts, style, cols), 22f * Math.Max(1, rows)), options), selected, texts, cols, style);
        }

        public static void Space(float pixels) => GuiRecorder.Ctx.EnsureLayout().Skip(pixels);

        /// <summary>Takes no room: the layer does not stretch groups to a window's width [H].</summary>
        public static void FlexibleSpace()
        {
        }

        private static void Begin(bool horizontal, string text, GUIStyle style, GUILayoutOption[] options)
        {
            var c = GuiRecorder.Ctx;
            var parent = c.EnsureLayout();
            var g = new LayoutGroup(horizontal, parent.CurX, parent.CurY) { Parent = parent, RightEdge = parent.RightEdge };
            if (options != null)
                foreach (var o in options)
                    switch (o?.What)
                    {
                        case GUILayoutOption.Kind.Width: g.FixedWidth = o.Value; break;
                        case GUILayoutOption.Kind.Height: g.FixedHeight = o.Value; break;
                        case GUILayoutOption.Kind.MinWidth: g.MinWidth = o.Value; break;
                        case GUILayoutOption.Kind.MinHeight: g.MinHeight = o.Value; break;
                        case GUILayoutOption.Kind.ExpandWidth: g.ExpandWidth = o.Value > 0.5f; break;
                    }
            c.Layout = g;
        }

        private static LayoutGroup End()
        {
            var c = GuiRecorder.Ctx;
            var g = c.Layout;
            if (g?.Parent == null)
                return g;
            // Plan 2023: a group with a Width option is at least that wide, and as wide as its content when the content is wider. The content is laid
            // out in the group's own width, so a column given 250 px whose rows need 421 px took the rows' width (FAR's debug window drew its third field
            // and swatch over the right column); the items after the group move with it, and the window is as wide as its content.
            var content = g.ExtentX - g.X;
            var w = g.FixedWidth is { } fixedWidth ? Math.Max(fixedWidth, content) : Math.Max(content, g.MinWidth ?? 0f);
            if (g.ExpandWidth && g.FixedWidth == null)
            {
                var left = Remaining(g.Parent);
                if (left > w)
                    w = left;
            }
            // A Height option is the group's least height, as a Width option is its least width (above): a group never ends above its content (the
            // engine's vertical group takes the larger of its option and its children's total). FAR's flight window opens its column with Height(100), and the
            // window, which is the column's height, ended 130 px tall with its rows drawn below the frame.
            var contentHeight = g.ExtentY - g.Y;
            var h = g.FixedHeight is { } fixedHeight ? Math.Max(fixedHeight, contentHeight) : Math.Max(contentHeight, g.MinHeight ?? 0f);
            // Plan 2050: the stretching controls of a row take the row's height.
            if (g.Horizontal && g.Stretched != null)
                foreach (var e in g.Stretched)
                    e.Height = h;
            c.Layout = g.Parent;
            c.LastRect = c.Layout.Take(w, h);
            return g;
        }

        public static void BeginHorizontal(params GUILayoutOption[] options) => Begin(true, "", null, options);
        public static void BeginHorizontal(GUIStyle style, params GUILayoutOption[] options) => Begin(true, "", style, options);
        public static void BeginHorizontal(string text, GUIStyle style, params GUILayoutOption[] options) => Begin(true, text, style, options);
        public static void BeginHorizontal(GUIContent content, GUIStyle style, params GUILayoutOption[] options) => Begin(true, content?.text, style, options);
        public static void EndHorizontal() => End();
        public static void BeginVertical(params GUILayoutOption[] options) => Begin(false, "", null, options);
        public static void BeginVertical(GUIStyle style, params GUILayoutOption[] options) => Begin(false, "", style, options);
        public static void BeginVertical(string text, GUIStyle style, params GUILayoutOption[] options) => Begin(false, text, style, options);
        public static void BeginVertical(GUIContent content, GUIStyle style, params GUILayoutOption[] options) => Begin(false, content?.text, style, options);
        public static void EndVertical() => End();

        public static Vector2 BeginScrollView(Vector2 scrollPosition, params GUILayoutOption[] options) => Scroll(scrollPosition, options);
        public static Vector2 BeginScrollView(Vector2 scrollPosition, GUIStyle style) => Scroll(scrollPosition, null);
        public static Vector2 BeginScrollView(Vector2 scrollPosition, GUIStyle style, params GUILayoutOption[] options) => Scroll(scrollPosition, options);
        public static Vector2 BeginScrollView(Vector2 scrollPosition, bool alwaysShowHorizontal, bool alwaysShowVertical, params GUILayoutOption[] options) => Scroll(scrollPosition, options);

        public static Vector2 BeginScrollView(Vector2 scrollPosition, GUIStyle horizontalScrollbar, GUIStyle verticalScrollbar, params GUILayoutOption[] options) =>
            Scroll(scrollPosition, options);

        public static Vector2 BeginScrollView(Vector2 scrollPosition, bool alwaysShowHorizontal, bool alwaysShowVertical, GUIStyle horizontalScrollbar, GUIStyle verticalScrollbar,
            GUIStyle background, params GUILayoutOption[] options) => Scroll(scrollPosition, options);

        /// <summary>
        /// A layout scroll view: the viewport is the options' size, or 200 x 200 [H] as its placeholder. Plan 2010: without a Width or Height option, a
        /// scroll view in a vertical group takes the width the group has left, and one in the window's top-level layout takes the height the window
        /// has left under it (fitted when the window is done). The content is laid out from the viewport's corner and its size is known at
        /// <see cref="EndScrollView"/>, so the scroll range applies from the next pass [H] (one pass a frame, as the mods expect sizes a frame late).
        /// </summary>
        private static Vector2 Scroll(Vector2 scrollPosition, GUILayoutOption[] options)
        {
            var c = GuiRecorder.Ctx;
            var outer = c.EnsureLayout();
            var vertical = !outer.Horizontal;
            var left = Remaining(outer);
            var expandWidth = vertical && left > 0 && OptionValue(options, GUILayoutOption.Kind.Width) == null
                && (OptionValue(options, GUILayoutOption.Kind.ExpandWidth) ?? 1f) > 0.5f;
            var topLevel = vertical && outer.Parent == null && c.Groups.Count == 0 && c.Stretch == null;
            var expandHeight = topLevel && OptionValue(options, GUILayoutOption.Kind.Height) == null
                && (OptionValue(options, GUILayoutOption.Kind.ExpandHeight) ?? 1f) > 0.5f;
            var viewport = TakeSized(WidthOf(expandWidth ? left : 200f, options, outer), 200f, options);
            var e = GUI.Draw(GuiElementKind.ScrollView, viewport, "", GUI.skin.scrollView, true);
            var pos = scrollPosition;
            if (GUI.Answer(e, out var a) && a.Kind == GuiAnswerKind.Scroll)
                pos = new Vector2(a.A, a.B);
            pos = new Vector2(Math.Max(0f, pos.x), Math.Max(0f, pos.y));
            e.ScrollX = pos.x;
            e.ScrollY = pos.y;
            c.Groups.Push((c.OffsetX, c.OffsetY, c.Clip, c.Layout));
            c.OffsetX += viewport.x - pos.x;
            c.OffsetY += viewport.y - pos.y;
            c.Clip = c.Window.Elements.Count - 1;
            // Plan 2010: the content's right edge is the viewport's, less the scroll bar's 8 units; a stretched height is fitted at the window's end.
            var inner = new LayoutGroup(false, 0f, 0f)
            {
                ScrollIndex = c.Clip,
                Outer = outer,
                RightEdge = viewport.width - 8f,
                StretchHeight = expandHeight,
                ViewportY = viewport.y,
                ViewportH = viewport.height,
            };
            c.Layout = inner;
            return pos;
        }

        public static void EndScrollView()
        {
            var c = GuiRecorder.Ctx;
            var inner = c.Layout;
            if (inner != null && inner.ScrollIndex >= 0 && inner.ScrollIndex < c.Window.Elements.Count)
            {
                var e = c.Window.Elements[inner.ScrollIndex];
                e.ContentWidth = inner.ExtentX;
                e.ContentHeight = inner.ExtentY;
                e.ScrollY = Math.Min(e.ScrollY, Math.Max(0f, e.ContentHeight - e.Height));
                e.ScrollX = Math.Min(e.ScrollX, Math.Max(0f, e.ContentWidth - e.Width));
                // Plan 2010: a stretchable view is fitted when its window is done; the items after it are the ones from this index on.
                if (inner.StretchHeight && c.Stretch == null && inner.Outer != null)
                    c.Stretch = new GuiRecorder.StretchRecord(inner.ScrollIndex, c.Window.Elements.Count, inner.ViewportY, inner.ViewportH, inner.Outer);
            }
            GUI.EndGroup();
        }

        public static void BeginArea(Rect screenRect) => BeginArea(screenRect, "", GUIStyle.none);
        public static void BeginArea(Rect screenRect, string text) => BeginArea(screenRect, text, GUIStyle.none);
        public static void BeginArea(Rect screenRect, GUIStyle style) => BeginArea(screenRect, "", style);

        public static void BeginArea(Rect screenRect, string text, GUIStyle style)
        {
            screenRect = GuiRecorder.KeptOffHeadPanels(screenRect, text, style);
            GUI.BeginGroup(screenRect, text, style);
            GuiRecorder.Ctx.Layout = new LayoutGroup(false, 0f, 0f) { RightEdge = screenRect.width };
        }

        public static void EndArea() => GUI.EndGroup();

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, string text, params GUILayoutOption[] options) =>
            GuiRecorder.Window(id, screenRect, func, text, GUI.skin.window, true);

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, string text, GUIStyle style, params GUILayoutOption[] options) =>
            GuiRecorder.Window(id, screenRect, func, text, style, true);

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, GUIContent content, params GUILayoutOption[] options) =>
            GuiRecorder.Window(id, screenRect, func, content?.text, GUI.skin.window, true);

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, GUIContent content, GUIStyle style, params GUILayoutOption[] options) =>
            GuiRecorder.Window(id, screenRect, func, content?.text, style, true);

        /// <summary>Plan 1646: a texture title (the click-through blocker's wrapper) draws as an untitled window [H].</summary>
        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, Texture image, params GUILayoutOption[] options) =>
            GuiRecorder.Window(id, screenRect, func, "", GUI.skin.window, true);

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, Texture image, GUIStyle style, params GUILayoutOption[] options) =>
            GuiRecorder.Window(id, screenRect, func, "", style, true);

        /// <summary>Plan 1646: a texture box (the toolbar wrapper's intro window) draws the texture.</summary>
        public static void Box(Texture image, params GUILayoutOption[] options) => GUI.DrawTexture(Take(new Vector2(32f, 32f), options), image);
    }

    /// <summary>Layout queries.</summary>
    public class GUILayoutUtility
    {
        public static Rect GetRect(float width, float height) => GUILayout.Take(new Vector2(width, height), null);
        public static Rect GetRect(float width, float height, params GUILayoutOption[] options) => GUILayout.Take(new Vector2(width, height), options);
        public static Rect GetRect(float width, float height, GUIStyle style) => GUILayout.Take(new Vector2(width, height), null);
        public static Rect GetRect(float width, float height, GUIStyle style, params GUILayoutOption[] options) => GUILayout.Take(new Vector2(width, height), options);
        public static Rect GetRect(GUIContent content, GUIStyle style) => GUILayout.Take(GuiSizes.Text(content?.text, style), null);
        public static Rect GetRect(GUIContent content, GUIStyle style, params GUILayoutOption[] options) => GUILayout.Take(GuiSizes.Text(content?.text, style), options);
        public static Rect GetLastRect() => GuiRecorder.Ctx.LastRect;
    }

    /// <summary>GUI helpers.</summary>
    public partial class GUIUtility
    {
        public static int hotControl { get; set; }
        public static int keyboardControl { get; set; }

        private static int _nextControlId = 1;

        /// <summary>Plan 1646: a fresh control id per call (the toolbar wrapper takes one for its window) [H: the engine reuses ids per pass].</summary>
        public static int GetControlID(FocusType focus) => _nextControlId++;

        public static int GetControlID(int hint, FocusType focus) => _nextControlId++;

        public static Vector2 GUIToScreenPoint(Vector2 guiPoint) => guiPoint;
        public static Vector2 ScreenToGUIPoint(Vector2 screenPoint) => screenPoint;

        /// <summary>Plan 1621: the system clipboard (the head's, through <see cref="Periapsis.ModHost.Native.Gui.GuiRecorder.ClipboardGet"/>/<c>Set</c>; a local buffer without a head).</summary>
        public static string systemCopyBuffer
        {
            get => Periapsis.ModHost.Native.Gui.GuiRecorder.ClipboardGet?.Invoke() ?? _buffer;
            set
            {
                _buffer = value ?? "";
                Periapsis.ModHost.Native.Gui.GuiRecorder.ClipboardSet?.Invoke(_buffer);
            }
        }

        private static string _buffer = "";
    }

}
