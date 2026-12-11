// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Txt = Periapsis.Data.Localization.OwnText;
using Godot;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// Builders for the Godot head's UI (plan 266): a <see cref="Theme"/> made in code from <see cref="UiTheme"/>, and a few small
/// constructors (panel, pill, caption + value readout, button, bar, scroll). The Godot counterpart of the Unity <c>UiKit</c>. Screens call
/// these and never name a colour or a size themselves.
/// </summary>
public static class UiKit
{
    /// <summary>
    /// Called when a kit button is pressed (plan 315: the click sound); set once by the flight node. A button the kit does not build (a raw <see cref="Button"/>) has no click.
    /// </summary>
    public static System.Action? Clicked { get; set; }

    /// <summary>How a hold-style button is drawn.</summary>
    public enum ButtonLook
    {
        /// <summary>At rest.</summary>
        Idle,
        /// <summary>The armed or selected one: accent outline and glow.</summary>
        Active,
        /// <summary>Dim but clickable.</summary>
        Dim,
        /// <summary>Not clickable.</summary>
        Disabled,
        /// <summary>Plan 486: a tile a contract asks to test: green fill and outline.</summary>
        Test,
    }

    /// <summary>The Godot <see cref="Theme"/> for every control: default font size, label and button looks. The font is Godot's default.</summary>
    public static Theme BuildTheme()
    {
        var theme = new Theme { DefaultFontSize = UiTheme.PxI(UiTheme.FontBody) };
        theme.SetColor("font_color", "Label", UiTheme.Text);
        theme.SetColor("font_color", "Button", UiTheme.Text);
        theme.SetColor("font_hover_color", "Button", UiTheme.Text);
        theme.SetColor("font_pressed_color", "Button", UiTheme.Text);
        theme.SetColor("font_disabled_color", "Button", UiTheme.TextDisabled);
        theme.SetStylebox("normal", "Button", ButtonStyle(ButtonLook.Idle));
        theme.SetStylebox("hover", "Button", ButtonStyle(ButtonLook.Idle, hover: true));
        theme.SetStylebox("pressed", "Button", ButtonStyle(ButtonLook.Active));
        theme.SetStylebox("disabled", "Button", ButtonStyle(ButtonLook.Disabled));
        theme.SetStylebox("focus", "Button", new StyleBoxEmpty());
        // Plan 707: the dropdown (OptionButton) is the button's look with its popup list on the window fill, an accent-tinted hover row, accent text on the chosen one.
        foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            theme.SetColor(name, "OptionButton", UiTheme.Text);
        theme.SetColor("font_disabled_color", "OptionButton", UiTheme.TextDisabled);
        theme.SetStylebox("normal", "OptionButton", ButtonStyle(ButtonLook.Idle));
        theme.SetStylebox("hover", "OptionButton", ButtonStyle(ButtonLook.Idle, hover: true));
        theme.SetStylebox("pressed", "OptionButton", ButtonStyle(ButtonLook.Active));
        theme.SetStylebox("disabled", "OptionButton", ButtonStyle(ButtonLook.Disabled));
        theme.SetStylebox("focus", "OptionButton", new StyleBoxEmpty());
        theme.SetColor("icon_normal_color", "OptionButton", UiTheme.TextDim);
        var popup = WindowStyle();
        popup.BgColor = new Color(UiTheme.WindowBg.R, UiTheme.WindowBg.G, UiTheme.WindowBg.B, 1f);
        SetMargins(popup, UiTheme.Gap);
        theme.SetStylebox("panel", "PopupMenu", popup);
        var rowHover = new StyleBoxFlat { BgColor = UiTheme.AccentFill };
        SetRadius(rowHover, UiTheme.CornerRadius * 0.5f);
        theme.SetStylebox("hover", "PopupMenu", rowHover);
        theme.SetStylebox("separator", "PopupMenu", new StyleBoxEmpty());
        theme.SetColor("font_color", "PopupMenu", UiTheme.Text);
        theme.SetColor("font_hover_color", "PopupMenu", UiTheme.Text);
        theme.SetColor("font_disabled_color", "PopupMenu", UiTheme.TextDisabled);
        theme.SetConstant("v_separation", "PopupMenu", UiTheme.PxI(UiTheme.Gap));
        theme.SetConstant("item_start_padding", "PopupMenu", UiTheme.PxI(UiTheme.Gap));
        theme.SetConstant("item_end_padding", "PopupMenu", UiTheme.PxI(UiTheme.Gap));
        // Plan 272: the text field of the boot screens (the install path, the new game's name).
        // Plan 554: every tooltip sits on the near-opaque window fill, so the part tiles and craft behind it (very varied colours) do not show through its text.
        theme.SetStylebox("panel", "TooltipPanel", TooltipStyle());
        theme.SetColor("font_color", "TooltipLabel", UiTheme.Text);
        theme.SetStylebox("normal", "LineEdit", FieldStyle(false));
        theme.SetStylebox("focus", "LineEdit", FieldStyle(true));
        theme.SetStylebox("read_only", "LineEdit", FieldStyle(false));
        theme.SetColor("font_color", "LineEdit", UiTheme.Text);
        theme.SetColor("font_placeholder_color", "LineEdit", UiTheme.TextDim);
        theme.SetColor("caret_color", "LineEdit", UiTheme.Accent);
        theme.SetColor("selection_color", "LineEdit", UiTheme.PartHighlight);
        // Plan 268: the slider (the thrust limit): a thin track, the filled part in the accent, a round grabber.
        var track = new StyleBoxFlat { BgColor = UiTheme.GaugeTrack };
        SetRadius(track, UiTheme.SliderTrackHeight);
        SetMargins(track, 0, UiTheme.SliderTrackHeight * 0.5f);
        var filled = new StyleBoxFlat { BgColor = UiTheme.Accent };
        SetRadius(filled, UiTheme.SliderTrackHeight);
        SetMargins(filled, 0, UiTheme.SliderTrackHeight * 0.5f);
        theme.SetStylebox("slider", "HSlider", track);
        theme.SetStylebox("grabber_area", "HSlider", filled);
        theme.SetStylebox("grabber_area_highlight", "HSlider", filled);
        var grabber = GrabberTexture(UiTheme.Accent);
        theme.SetIcon("grabber", "HSlider", grabber);
        theme.SetIcon("grabber_highlight", "HSlider", grabber);
        theme.SetIcon("grabber_disabled", "HSlider", GrabberTexture(UiTheme.TextDisabled));
        return theme;
    }

    /// <summary>A text field's look: the control fill, a thin outline, the accent outline while it has the focus.</summary>
    public static StyleBoxFlat FieldStyle(bool focused)
    {
        var box = new StyleBoxFlat { BgColor = UiTheme.ControlBg };
        SetRadius(box, UiTheme.CornerRadius * 0.6f);
        SetMargins(box, UiTheme.Gap);
        SetBorder(box, focused ? UiTheme.Accent : new Color(UiTheme.Outline.R, UiTheme.Outline.G, UiTheme.Outline.B, UiTheme.BorderIdleAlpha), UiTheme.OutlineWidth);
        return box;
    }

    /// <summary>A filled circle of <see cref="UiTheme.SliderGrabberSize"/> pixels, for the slider's grabber.</summary>
    private static ImageTexture GrabberTexture(Color color)
    {
        var size = Mathf.Max(4, UiTheme.PxI(UiTheme.SliderGrabberSize));
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        var centre = (size - 1) * 0.5f;
        var radius = size * 0.5f;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var distance = Mathf.Sqrt((x - centre) * (x - centre) + (y - centre) * (y - centre));
                // One pixel of soft edge, so the circle is not jagged.
                var alpha = Mathf.Clamp(radius - distance, 0f, 1f);
                image.SetPixel(x, y, new Color(color.R, color.G, color.B, alpha));
            }
        }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>The fill, outline and glow of a panel: dark, translucent, thin accent outline; <paramref name="active"/> adds the glow.</summary>
    public static StyleBoxFlat PanelStyle(bool active = false, float radius = UiTheme.CornerRadius)
    {
        var box = new StyleBoxFlat { BgColor = UiTheme.PanelBg };
        SetBorder(box, active ? UiTheme.Accent : UiTheme.Outline, UiTheme.OutlineWidth);
        SetRadius(box, radius);
        SetMargins(box, UiTheme.PanelPadding);
        if (active)
        {
            box.ShadowColor = UiTheme.Glow;
            box.ShadowSize = UiTheme.PxI(UiTheme.GlowSize);
        }
        return box;
    }

    /// <summary>
    /// Plan 427: the look of a building window (Mission Control, R&amp;D, the archive, Administration, the Astronaut Complex, a facility's panel, the recovery summary): the panel style with the glow, on a nearly
    /// opaque fill (<see cref="UiTheme.WindowBg"/>), so the space centre's own panels and labels behind a large window do not show through its text.
    /// </summary>
    public static StyleBoxFlat WindowStyle()
    {
        var box = PanelStyle(active: true);
        box.BgColor = UiTheme.WindowBg;
        return box;
    }

    /// <summary>Plan 554: a tooltip's look: the window panel at alpha 0.98 (readable over any colour), no glow, the panel padding.</summary>
    public static StyleBoxFlat TooltipStyle()
    {
        var box = PanelStyle();
        box.BgColor = new Color(UiTheme.WindowBg.R, UiTheme.WindowBg.G, UiTheme.WindowBg.B, 0.98f);
        return box;
    }

    /// <summary>A button's look in one state.</summary>
    public static StyleBoxFlat ButtonStyle(ButtonLook look, bool hover = false)
    {
        var box = new StyleBoxFlat { BgColor = look == ButtonLook.Test ? (hover ? UiTheme.TestFillHover : UiTheme.TestFill) : look == ButtonLook.Active ? UiTheme.AccentFill : hover ? UiTheme.ControlHover : UiTheme.ControlBg };
        SetRadius(box, UiTheme.CornerRadius * 0.6f);
        SetMargins(box, UiTheme.Gap * 0.5f);
        var border = look switch
        {
            ButtonLook.Active => UiTheme.Accent,
            ButtonLook.Test => UiTheme.Good,
            ButtonLook.Idle => new Color(UiTheme.Outline.R, UiTheme.Outline.G, UiTheme.Outline.B, hover ? UiTheme.BorderHoverAlpha : UiTheme.BorderIdleAlpha),
            _ => new Color(UiTheme.TextDisabled.R, UiTheme.TextDisabled.G, UiTheme.TextDisabled.B, UiTheme.BorderIdleAlpha),
        };
        SetBorder(box, border, UiTheme.OutlineWidth);
        if (look == ButtonLook.Active)
        {
            box.ShadowColor = UiTheme.Glow;
            box.ShadowSize = UiTheme.PxI(UiTheme.GlowSize);
        }
        return box;
    }

    /// <summary>
    /// Plan 486: a window opened from another (Settings from the pause menu, a confirm from it) hides the window that opened it while it is open, and shows it again
    /// when the new one leaves the tree. The panels stay translucent, so the opener would otherwise read through the new window.
    /// </summary>
    public static void HideOpenerWhileOpen(Control? opener, Control child)
    {
        if (opener is null || !GodotObject.IsInstanceValid(opener))
            return;
        opener.Visible = false;
        child.TreeExited += () =>
        {
            if (GodotObject.IsInstanceValid(opener))
                opener.Visible = true;
        };
    }

    /// <summary>A dark translucent panel with a thin accent outline, holding <paramref name="content"/>.</summary>
    public static PanelContainer Panel(Control content, bool active = false)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        panel.AddThemeStyleboxOverride("panel", PanelStyle(active));
        panel.AddChild(content);
        return panel;
    }

    /// <summary>
    /// Plan 363: <see cref="Panel"/> as a movable window: the player drags it by its top strip, and its place is kept per game under <paramref name="windowKey"/>
    /// (see <see cref="DraggablePanel"/>).
    /// </summary>
    public static DraggablePanel MovablePanel(Control content, string windowKey, bool active = false)
    {
        var panel = new DraggablePanel { MouseFilter = Control.MouseFilterEnum.Stop, WindowKey = windowKey };
        panel.AddThemeStyleboxOverride("panel", PanelStyle(active));
        panel.AddChild(content);
        return panel;
    }

    /// <summary>A pill-shaped tab holding one text (the heading tab, the mode chip). Returns the pill and its label.</summary>
    public static (PanelContainer Pill, Label Label) Pill(string text, int fontSize = UiTheme.FontBody, bool active = true)
    {
        var label = Text(text, fontSize, UiTheme.Text);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var box = PanelStyle(active, UiTheme.PillRadius);
        SetMargins(box, UiTheme.Gap * 1.5f, UiTheme.Gap * 0.4f);
        var pill = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pill.AddThemeStyleboxOverride("panel", box);
        pill.AddChild(label);
        return (pill, label);
    }

    /// <summary>A label in the theme's font at <paramref name="size"/> (unscaled) and <paramref name="color"/>.</summary>
    public static Label Text(string text, int size = UiTheme.FontBody, Color? color = null)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", UiTheme.PxI(size));
        label.AddThemeColorOverride("font_color", color ?? UiTheme.Text);
        return label;
    }

    /// <summary>Gives a label drawn straight on the world a black outline so it reads on any ground (owner 2026-11-01: the burn text on bright green).</summary>
    public static Label WorldOutlined(Label label)
    {
        label.AddThemeConstantOverride("outline_size", UiTheme.PxI(5));
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        return label;
    }

    /// <summary>A small dim caption over a big value (the flanking readouts). Returns the box and the value label to update.</summary>
    public static (VBoxContainer Box, Label Value) Readout(string caption, string value, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 0);
        var cap = Text(caption, UiTheme.FontCaption, UiTheme.TextDim);
        cap.HorizontalAlignment = align;
        var val = Text(value, UiTheme.FontValue, UiTheme.Text);
        val.HorizontalAlignment = align;
        box.AddChild(cap);
        box.AddChild(val);
        return (box, val);
    }

    /// <summary>A caption on the left and a value on the right (altitude rows).</summary>
    public static (HBoxContainer Row, Label Value) Row(string caption, string value)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 2f));
        var cap = Text(caption, UiTheme.FontCaption, UiTheme.TextDim);
        cap.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var val = Text(value, UiTheme.FontBody, UiTheme.Text);
        val.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(cap);
        row.AddChild(val);
        return (row, val);
    }

    /// <summary>A button with an icon, a text or both. The look (<see cref="SetButtonLook"/>) is set separately.</summary>
    public static Button IconButton(Texture2D? icon, string text, string tooltip)
    {
        var button = new Button
        {
            Text = text,
            Icon = icon,
            ExpandIcon = icon is not null,
            TooltipText = tooltip,
            IconAlignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.ButtonWidth), UiTheme.Px(UiTheme.ButtonHeight)),
            FocusMode = Control.FocusModeEnum.None,
        };
        button.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontButton));
        button.Pressed += () => Clicked?.Invoke();
        return button;
    }

    private sealed class LookBox
    {
        public (ButtonLook, float, Color) Key;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, LookBox> LooksSet = new();

    /// <summary>Sets a button's look: the armed one glows, a dim one is clickable but faded, a disabled one is not clickable.</summary>
    public static void SetButtonLook(Button button, ButtonLook look)
    {
        // Plan 391: the flight HUD sets the looks of a dozen buttons every frame, and each call built three style boxes and three theme overrides; nothing changes unless
        // the look, the UI scale or the accent did.
        var key = (look, UiTheme.Scale, UiTheme.Accent);
        if (LooksSet.TryGetValue(button, out var shown) && shown.Key.Equals(key))
            return;
        LooksSet.Remove(button);
        LooksSet.Add(button, new LookBox { Key = key });
        button.Disabled = look == ButtonLook.Disabled;
        button.Modulate = look == ButtonLook.Dim ? UiTheme.DimModulate : UiTheme.NoModulate;
        button.AddThemeStyleboxOverride("normal", ButtonStyle(look));
        button.AddThemeStyleboxOverride("hover", ButtonStyle(look, hover: true));
        button.AddThemeStyleboxOverride("disabled", ButtonStyle(ButtonLook.Disabled));
    }

    /// <summary>Plan 2021: the look last set on a button (null when none was set): the harness reads a toggle's state through it.</summary>
    public static ButtonLook? LookOf(Button button) => LooksSet.TryGetValue(button, out var shown) ? shown.Key.Item1 : null;

    private sealed class HotkeyBox
    {
        public string Action = "";
        public string BaseText = "";
        public string BaseTip = "";
        public bool InText;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, HotkeyBox> Hotkeys = new();
    private static readonly List<System.WeakReference<Button>> HotkeyButtons = new();
    private static System.Func<string, string> _hotkeyLabel = _ => "";

    /// <summary>
    /// Plan 439: sets where hotkey labels come from (the live key bindings: the label of an action's key, "" for none) and rewrites every button bound with
    /// <see cref="WithHotkey"/>, so a remapped key shows at once.
    /// </summary>
    public static void SetHotkeyLabeler(System.Func<string, string> label)
    {
        _hotkeyLabel = label;
        HotkeyButtons.RemoveAll(w => !w.TryGetTarget(out var b) || !GodotObject.IsInstanceValid(b));
        foreach (var w in HotkeyButtons)
            if (w.TryGetTarget(out var button) && Hotkeys.TryGetValue(button, out var box))
                ApplyHotkey(button, box);
    }

    /// <summary>
    /// Plan 439: marks a button as the click twin of an input action, so its label shows the action's key in parentheses ("Plant flag (G)"), read from the bindings.
    /// <paramref name="inText"/> false puts the key in the tooltip instead (a narrow icon button). The text is clipped, and a clipped label gets a tooltip.
    /// Set the button's text and tooltip before binding; a later change of either is not tracked.
    /// </summary>
    public static T WithHotkey<T>(T button, string actionId, bool inText = true) where T : Button
    {
        var box = new HotkeyBox { Action = actionId, BaseText = button.Text, BaseTip = button.TooltipText, InText = inText };
        Hotkeys.Remove(button);
        Hotkeys.Add(button, box);
        HotkeyButtons.Add(new System.WeakReference<Button>(button));
        // Clip only a button that is given a width to fill; a button sized by its text (a row's "Snap") must keep it.
        if (inText && (button.SizeFlagsHorizontal & Control.SizeFlags.Expand) != 0)
            button.ClipText = true;
        ApplyHotkey(button, box);
        return button;
    }

    private static void ApplyHotkey(Button button, HotkeyBox box)
    {
        var key = _hotkeyLabel(box.Action);
        var suffix = key.Length == 0 ? "" : " (" + key + ")";
        if (box.InText)
        {
            button.Text = box.BaseText + suffix;
            // Clipped text can hide the key, so the tooltip always carries the full label.
            button.TooltipText = box.BaseTip.Length == 0 ? button.Text : box.BaseTip;
        }
        else
            button.TooltipText = box.BaseTip + suffix;
    }

    /// <summary>A thin horizontal bar, <paramref name="fraction"/> filled in <paramref name="fill"/> (default the accent).</summary>
    public static ProgressBar Bar(double fraction, Color? fill = null)
    {
        var bar = new ProgressBar
        {
            MinValue = 0, MaxValue = 1, Step = 0.0005, Value = fraction, ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.BarHeight)),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var back = new StyleBoxFlat { BgColor = UiTheme.GaugeTrack };
        SetRadius(back, UiTheme.BarHeight);
        bar.AddThemeStyleboxOverride("background", back);
        bar.AddThemeStyleboxOverride("fill", BarFillStyle(fill ?? UiTheme.Accent));
        return bar;
    }

    /// <summary>The filled part of a <see cref="Bar"/> in <paramref name="fill"/>; also how a bar is re-tinted.</summary>
    public static StyleBoxFlat BarFillStyle(Color fill)
    {
        var front = new StyleBoxFlat { BgColor = fill };
        SetRadius(front, UiTheme.BarHeight);
        return front;
    }

    /// <summary>
    /// A vertical <see cref="ScrollContainer"/> whose wheel step is at least <see cref="UiTheme.ScrollStep"/> (the Unity kit's rule: the
    /// engine default is about a tenth of a usable step).
    /// </summary>
    /// <param name="stepPixels">Plan 409: the wheel step in unscaled pixels when a list wants a smaller one than the kit's (a list of short rows in a short window, where 300 px is nearly a page); null is <see cref="UiTheme.ScrollStep"/>.</param>
    public static ScrollContainer Scroll(Control content, float? stepPixels = null)
    {
        return ScrollCore(content, stepPixels);
    }

    /// <summary>
    /// Plan 1470: a size that is a share of the viewport, never below <paramref name="minimum"/> (unscaled pixels are the caller's: pass scaled values) and never above the viewport less
    /// <paramref name="reserved"/> (the scaled space the rest of the window and the screen's margins take). A list that can hold many lines uses it so it grows on a large screen.
    /// </summary>
    public static double ViewportShare(double viewport, double fraction, double minimum, double reserved = 0.0)
        => System.Math.Max(minimum, System.Math.Min(viewport * fraction, viewport - reserved));

    private static ScrollContainer ScrollCore(Control content, float? stepPixels)
    {
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(content);
        scroll.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { Pressed: true } mouse && (mouse.ButtonIndex == MouseButton.WheelUp || mouse.ButtonIndex == MouseButton.WheelDown))
            {
                var direction = mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
                scroll.ScrollVertical += direction * UiTheme.PxI(stepPixels ?? UiTheme.ScrollStep);
                scroll.AcceptEvent();
            }
        };
        return scroll;
    }

    /// <summary>A rounded square tile (a stage icon): the control fill with a thin outline.</summary>
    public static StyleBoxFlat TileStyle()
    {
        var box = new StyleBoxFlat { BgColor = UiTheme.ControlBg };
        SetBorder(box, new Color(UiTheme.Outline.R, UiTheme.Outline.G, UiTheme.Outline.B, UiTheme.BorderIdleAlpha), UiTheme.OutlineWidth);
        SetRadius(box, UiTheme.TileRadius);
        return box;
    }

    /// <summary>An icon: a <see cref="TextureRect"/> of <paramref name="size"/> (unscaled) pixels, tinted.</summary>
    public static TextureRect Icon(Texture2D? texture, float size, Color? tint = null)
    {
        return new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(UiTheme.Px(size), UiTheme.Px(size)),
            Modulate = tint ?? UiTheme.IconTint,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
    }

    /// <summary>
    /// Plan 1479: a compact square button with a drawn glyph and a tooltip, for toggles, sort direction and filters (owner: an icon, not a word, in a compact control).
    /// <paramref name="draw"/> paints the glyph into the square <c>icon</c> of side <c>size</c>, reading the button's state (<see cref="BaseButton.ButtonPressed"/> or its own); call
    /// <see cref="RefreshGlyph"/> after the state changes. A toggle button is a <paramref name="toggle"/>.
    /// </summary>
    public static Button GlyphButton(string name, string tooltip, bool toggle, System.Action<Control, Button, float, Color> draw)
    {
        var side = UiTheme.Px(UiTheme.ActionButtonHeight);
        var button = new Button
        {
            Name = name,
            TooltipText = tooltip,
            ToggleMode = toggle,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(side, side),
        };
        var icon = new Control { Name = "Glyph", MouseFilter = Control.MouseFilterEnum.Ignore };
        icon.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect, Control.LayoutPresetMode.KeepSize, (int)(side * 0.2f));
        icon.Draw += () =>
        {
            var s = (float)Mathf.Min(icon.Size.X, icon.Size.Y);
            draw(icon, button, s, button.ButtonPressed ? UiTheme.Text : UiTheme.TextDim);
        };
        button.AddChild(icon);
        button.Pressed += () => Clicked?.Invoke();
        return button;
    }

    /// <summary>Plan 1488: draws a trash can (lid, handle and a bin with two slits) into the square <paramref name="s"/>.</summary>
    public static void DrawTrash(Control icon, float s, Color tint)
    {
        var line = Mathf.Max(1.5f, s * 0.09f);
        icon.DrawLine(new Vector2(s * 0.1f, s * 0.22f), new Vector2(s * 0.9f, s * 0.22f), tint, line, true);
        icon.DrawPolyline(new[] { new Vector2(s * 0.35f, s * 0.22f), new Vector2(s * 0.35f, s * 0.08f), new Vector2(s * 0.65f, s * 0.08f), new Vector2(s * 0.65f, s * 0.22f) }, tint, line, true);
        icon.DrawPolyline(new[] { new Vector2(s * 0.2f, s * 0.22f), new Vector2(s * 0.27f, s * 0.92f), new Vector2(s * 0.73f, s * 0.92f), new Vector2(s * 0.8f, s * 0.22f) }, tint, line, true);
        icon.DrawLine(new Vector2(s * 0.42f, s * 0.36f), new Vector2(s * 0.43f, s * 0.78f), tint, line, true);
        icon.DrawLine(new Vector2(s * 0.58f, s * 0.36f), new Vector2(s * 0.57f, s * 0.78f), tint, line, true);
    }

    /// <summary>Plan 2286: a warning triangle with an exclamation mark (a craft with parts that are not installed) into the square <paramref name="s"/>.</summary>
    public static void DrawWarning(Control icon, float s, Color tint)
    {
        var line = Mathf.Max(1.5f, s * 0.09f);
        icon.DrawPolyline(new[] { new Vector2(s * 0.5f, s * 0.1f), new Vector2(s * 0.92f, s * 0.86f), new Vector2(s * 0.08f, s * 0.86f), new Vector2(s * 0.5f, s * 0.1f) }, tint, line, true);
        icon.DrawLine(new Vector2(s * 0.5f, s * 0.38f), new Vector2(s * 0.5f, s * 0.62f), tint, line, true);
        icon.DrawCircle(new Vector2(s * 0.5f, s * 0.74f), line * 0.8f, tint);
    }

    /// <summary>Plan 1731: a square outline (a check box) into the square <paramref name="s"/>.</summary>
    private static void DrawCheckBox(Control icon, float s, Color tint)
    {
        var line = Mathf.Max(1.5f, s * 0.09f);
        var a = s * 0.12f;
        var b = s * 0.88f;
        icon.DrawPolyline(new[] { new Vector2(a, a), new Vector2(b, a), new Vector2(b, b), new Vector2(a, b), new Vector2(a, a) }, tint, line, true);
    }

    /// <summary>Plan 1731: a check box with a tick (select all) into the square <paramref name="s"/>.</summary>
    public static void DrawSelectAll(Control icon, float s, Color tint)
    {
        DrawCheckBox(icon, s, tint);
        var line = Mathf.Max(1.5f, s * 0.1f);
        icon.DrawPolyline(new[] { new Vector2(s * 0.26f, s * 0.52f), new Vector2(s * 0.43f, s * 0.7f), new Vector2(s * 0.75f, s * 0.32f) }, tint, line, true);
    }

    /// <summary>Plan 1731: an empty check box (select none) into the square <paramref name="s"/>.</summary>
    public static void DrawSelectNone(Control icon, float s, Color tint) => DrawCheckBox(icon, s, tint);

    /// <summary>Plan 1479: redraws the glyph of a <see cref="GlyphButton"/> after its state changed.</summary>
    public static void RefreshGlyph(Button button) => button.GetNodeOrNull<Control>("Glyph")?.QueueRedraw();

    /// <summary>Plan 1479: draws an eye (open: shown; crossed out: hidden things are not listed) into the square <paramref name="s"/>.</summary>
    public static void DrawEye(Control icon, float s, Color tint, bool open)
    {
        var line = Mathf.Max(1.5f, s * 0.1f);
        var mid = new Vector2(s * 0.5f, s * 0.5f);
        var upper = new Vector2[13];
        var lower = new Vector2[13];
        for (var i = 0; i < 13; i++)
        {
            var t = i / 12f;
            var x = s * 0.04f + t * s * 0.92f;
            var h = Mathf.Sin(t * (float)Mathf.Pi) * s * 0.3f;
            upper[i] = new Vector2(x, mid.Y - h);
            lower[i] = new Vector2(x, mid.Y + h);
        }
        icon.DrawPolyline(upper, tint, line, true);
        icon.DrawPolyline(lower, tint, line, true);
        icon.DrawCircle(mid, s * 0.14f, tint);
        if (!open)
            icon.DrawLine(new Vector2(s * 0.12f, s * 0.92f), new Vector2(s * 0.88f, s * 0.08f), tint, line, true);
    }

    /// <summary>Plan 1479: draws an arrow pointing up or down (the sort direction) into the square <paramref name="s"/>.</summary>
    public static void DrawArrow(Control icon, float s, Color tint, bool up)
    {
        var line = Mathf.Max(1.5f, s * 0.12f);
        var x = s * 0.5f;
        var tail = up ? s * 0.92f : s * 0.08f;
        var tip = up ? s * 0.08f : s * 0.92f;
        var dir = up ? 1f : -1f;
        icon.DrawLine(new Vector2(x, tail), new Vector2(x, tip + dir * s * 0.2f), tint, line, true);
        icon.DrawColoredPolygon(new[] { new Vector2(x - s * 0.3f, tip + dir * s * 0.38f), new Vector2(x + s * 0.3f, tip + dir * s * 0.38f), new Vector2(x, tip) }, tint);
    }

    /// <summary>Plan 2111: draws a chevron pointing left or right (the step arrows of an option chooser) into the square <paramref name="s"/>.</summary>
    public static void DrawChevron(Control icon, float s, Color tint, bool left)
    {
        var line = Mathf.Max(1.5f, s * 0.14f);
        var tip = left ? s * 0.3f : s * 0.7f;
        var back = left ? s * 0.7f : s * 0.3f;
        icon.DrawLine(new Vector2(back, s * 0.15f), new Vector2(tip, s * 0.5f), tint, line, true);
        icon.DrawLine(new Vector2(tip, s * 0.5f), new Vector2(back, s * 0.85f), tint, line, true);
    }

    /// <summary>Plan 2021: draws a cross (the close X of a title bar) into the square <paramref name="s"/>.</summary>
    public static void DrawCross(Control icon, float s, Color tint)
    {
        var line = Mathf.Max(1.5f, s * 0.12f);
        var a = s * 0.27f;
        var b = s * 0.73f;
        icon.DrawLine(new Vector2(a, a), new Vector2(b, b), tint, line, true);
        icon.DrawLine(new Vector2(b, a), new Vector2(a, b), tint, line, true);
    }

    /// <summary>
    /// Plan 2021: the close button of a window's title bar, a drawn cross named <c>Close</c> at the title button's size, with <paramref name="tooltip"/>. The caller connects
    /// what it does: a title bar hides its window (or runs the <c>onClose</c> it is given), and a window with its own close path runs that path.
    /// </summary>
    public static Button CloseButton(string tooltip)
    {
        var button = new Button
        {
            Name = "Close",
            TooltipText = tooltip,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.TitleButtonWidth), UiTheme.Px(UiTheme.WarpButtonHeight)),
        };
        var icon = new Control { Name = "Glyph", MouseFilter = Control.MouseFilterEnum.Ignore };
        icon.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect, Control.LayoutPresetMode.KeepSize, (int)(UiTheme.Px(UiTheme.WarpButtonHeight) * 0.25f));
        var hovered = false;
        icon.Draw += () => DrawCross(icon, (float)Mathf.Min(icon.Size.X, icon.Size.Y), hovered ? UiTheme.Text : UiTheme.TextDim);
        button.AddChild(icon);
        button.MouseEntered += () => { hovered = true; icon.QueueRedraw(); };
        button.MouseExited += () => { hovered = false; icon.QueueRedraw(); };
        button.Pressed += () => Clicked?.Invoke();
        return button;
    }

    /// <summary>Plan 386: the radar-altitude icon, drawn: an arrow pointing down onto a ground line. <paramref name="size"/> is unscaled pixels.</summary>
    public static Control RadarIcon(float size, Color? color = null)
    {
        var icon = new Control { CustomMinimumSize = new Vector2(UiTheme.Px(size), UiTheme.Px(size)), MouseFilter = Control.MouseFilterEnum.Ignore, Name = "RadarIcon" };
        var tint = color ?? UiTheme.Text;
        icon.Draw += () =>
        {
            var s = icon.Size.X;
            var line = Mathf.Max(1.5f, s * 0.1f);
            var x = s * 0.5f;
            var ground = s * 0.88f;
            var tip = ground - s * 0.12f;
            icon.DrawLine(new Vector2(x, s * 0.06f), new Vector2(x, tip - s * 0.2f), tint, line, true);
            icon.DrawColoredPolygon(new[] { new Vector2(x - s * 0.24f, tip - s * 0.3f), new Vector2(x + s * 0.24f, tip - s * 0.3f), new Vector2(x, tip) }, tint);
            icon.DrawLine(new Vector2(s * 0.06f, ground), new Vector2(s * 0.94f, ground), tint, line, true);
        };
        return icon;
    }

    /// <summary>Plan 386: the sea-level icon, drawn: two waves. <paramref name="size"/> is unscaled pixels.</summary>
    public static Control WavesIcon(float size, Color? color = null)
    {
        var icon = new Control { CustomMinimumSize = new Vector2(UiTheme.Px(size), UiTheme.Px(size)), MouseFilter = Control.MouseFilterEnum.Ignore, Name = "WavesIcon" };
        var tint = color ?? UiTheme.Text;
        icon.Draw += () =>
        {
            var s = icon.Size.X;
            var line = Mathf.Max(1.5f, s * 0.1f);
            foreach (var y in new[] { s * 0.38f, s * 0.68f })
            {
                var points = new Vector2[17];
                for (var i = 0; i < points.Length; i++)
                {
                    var t = i / 16f;
                    points[i] = new Vector2(s * 0.04f + t * s * 0.92f, y + Mathf.Sin(t * Mathf.Tau * 1.5f) * s * 0.11f);
                }
                icon.DrawPolyline(points, tint, line, true);
            }
        };
        return icon;
    }

    /// <summary>
    /// Plan 484: a difficulty rating, drawn: <paramref name="max"/> five-pointed stars, the first <paramref name="filled"/> of them filled (<see cref="UiTheme.Star"/>), the rest an outline. <paramref name="size"/> is the
    /// unscaled height of one star.
    /// </summary>
    public static Control Stars(int filled, int max, float size)
    {
        var gap = size * 0.25f;
        var stars = new Control
        {
            CustomMinimumSize = new Vector2(UiTheme.Px((size * max) + (gap * (max - 1))), UiTheme.Px(size)),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Name = "Stars",
        };
        stars.SetMeta("filled", filled);
        stars.Draw += () =>
        {
            // A star is as high as the control, but never so wide that the row of them is wider than the control (a box laid out taller than it asked for).
            var s = Mathf.Min(stars.Size.Y, stars.Size.X / (max + (0.25f * (max - 1))));
            var step = s + (s * 0.25f);
            var top = (stars.Size.Y - s) * 0.5f;
            for (var i = 0; i < max; i++)
            {
                var centre = new Vector2((i * step) + (s * 0.5f), top + (s * 0.54f));
                var points = new Vector2[10];
                for (var k = 0; k < 10; k++)
                {
                    var angle = (-Mathf.Pi / 2f) + (k * Mathf.Pi / 5f);
                    var radius = (k % 2 == 0 ? 0.5f : 0.22f) * s * 1.05f;
                    points[k] = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                }
                if (i < filled)
                    stars.DrawColoredPolygon(points, UiTheme.Star);
                else
                    stars.DrawPolyline(new[] { points[0], points[1], points[2], points[3], points[4], points[5], points[6], points[7], points[8], points[9], points[0] }, new Color(UiTheme.TextDim, 0.7f), Mathf.Max(1f, s * 0.07f), true);
            }
        };
        return stars;
    }

    /// <summary>A thin vertical divider line (inside a horizontal pill).</summary>
    public static ColorRect Divider() => new()
    {
        Color = UiTheme.Divider,
        CustomMinimumSize = new Vector2(Mathf.Max(1, UiTheme.PxI(UiTheme.OutlineWidth * 0.7f)), UiTheme.Px(UiTheme.WarpButtonHeight)),
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    /// <summary>A pill-shaped panel (fully rounded ends) holding <paramref name="content"/>: the warp bar and the tool rail.</summary>
    public static PanelContainer PillPanel(Control content, float radius = UiTheme.PillRadius)
    {
        var box = PanelStyle(false, radius);
        SetMargins(box, UiTheme.PanelPadding, UiTheme.Gap);
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop }; // a click on it must not reach the 3D view
        panel.AddThemeStyleboxOverride("panel", box);
        panel.AddChild(content);
        return panel;
    }

    /// <summary>
    /// A tool rail button: an icon over a small label, drawn as a <see cref="Button"/> (so <see cref="SetButtonLook"/> applies). Returns the
    /// button and the icon, so the caller can dim it.
    /// </summary>
    public static (Button Button, TextureRect Icon) RailButton(Texture2D? icon, string label, string tooltip)
    {
        var button = new Button
        {
            TooltipText = tooltip,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.RailButtonWidth), UiTheme.Px(UiTheme.RailButtonHeight)),
        };
        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        column.AddThemeConstantOverride("separation", 0);
        column.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var glyph = Icon(icon, UiTheme.RailIconSize);
        glyph.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        var caption = Text(label, UiTheme.FontTile, UiTheme.TextDim);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(glyph);
        column.AddChild(caption);
        button.AddChild(column);
        button.Pressed += () => Clicked?.Invoke();
        return (button, glyph);
    }

    /// <summary>
    /// Plan 364: a small count badge on the top right corner of <paramref name="host"/> (the message icons' unread count): a round red pill with the number, hidden at 0 and
    /// shown as "9+" above nine. Returns the pill and its label; <see cref="SetBadge"/> sets the count.
    /// </summary>
    public static (PanelContainer Badge, Label Label) AttachBadge(Control host)
    {
        var label = Text("", UiTheme.FontTile, UiTheme.Text);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var box = new StyleBoxFlat { BgColor = UiTheme.Danger };
        SetRadius(box, UiTheme.PillRadius);
        SetMargins(box, 4f, 0f);
        var badge = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, Name = "Badge" };
        badge.AddThemeStyleboxOverride("panel", box);
        badge.AddChild(label);
        badge.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        badge.GrowHorizontal = Control.GrowDirection.Begin;
        badge.OffsetTop = UiTheme.Px(2f);
        badge.OffsetRight = -UiTheme.Px(2f);
        host.AddChild(badge);
        return (badge, label);
    }

    /// <summary>Plan 364: shows <paramref name="count"/> on a badge made by <see cref="AttachBadge"/> (hidden at 0 or less, "9+" above nine).</summary>
    public static void SetBadge((PanelContainer Badge, Label Label) badge, int count)
    {
        badge.Badge.Visible = count > 0;
        badge.Label.Text = count > 9 ? "9+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The material a hovered part is highlighted with (plan 268): unshaded, additive, in <see cref="UiTheme.PartHighlight"/>.</summary>
    public static StandardMaterial3D PartHighlightMaterial() => PartTintMaterial(UiTheme.PartHighlight);

    /// <summary>Plan 1409: an additive unshaded overlay of one colour, for a part highlighted by a transfer.</summary>
    public static StandardMaterial3D PartTintMaterial(Color color) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        CullMode = BaseMaterial3D.CullModeEnum.Back,
        AlbedoColor = color,
    };

    /// <summary>A horizontal slider from 0 to 1 in hundredths (the thrust limit), <paramref name="value"/> set without a signal.</summary>
    public static HSlider Slider(double value)
    {
        var slider = new HSlider
        {
            MinValue = 0, MaxValue = 1, Step = 0.01,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.SliderHeight)),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.None,
            Scrollable = false,
        };
        slider.SetValueNoSignal(value);
        return slider;
    }

    /// <summary>A horizontal slider over a range (plan 402: the difficulty options), <paramref name="value"/> set without a signal.</summary>
    public static HSlider Slider(double value, double min, double max, double step)
    {
        var slider = new HSlider
        {
            MinValue = min, MaxValue = max, Step = step,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.SliderWidth), UiTheme.Px(UiTheme.SliderHeight)),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            FocusMode = Control.FocusModeEnum.None,
            Scrollable = false,
        };
        slider.SetValueNoSignal(value);
        return slider;
    }

    /// <summary>A thin horizontal divider line between window sections.</summary>
    public static ColorRect HorizontalDivider() => new()
    {
        Color = UiTheme.Divider,
        CustomMinimumSize = new Vector2(0, Mathf.Max(2, UiTheme.PxI(UiTheme.OutlineWidth * 0.7f))),
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    /// <summary>
    /// Plan 1668: an action button as wide as its text (at the end of a row), not filling the row. A plain <see cref="ActionButton"/> clips and
    /// trims its text, which lets Godot take its minimum width to zero: given <c>ShrinkEnd</c> it collapsed to a few pixels (the transfer
    /// window's Stop, plan 1597's Subassembly).
    /// </summary>
    public static Button CompactActionButton(string text, string tooltip = "")
    {
        var button = ActionButton(text, tooltip);
        FitToText(button);
        return button;
    }

    /// <summary>Plan 1668: makes an action button as wide as its text and puts it at the end of its row (see <see cref="CompactActionButton"/>).</summary>
    public static void FitToText(Button button)
    {
        button.ClipText = false;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        button.CustomMinimumSize = new Vector2(Mathf.Max(button.CustomMinimumSize.X, UiTheme.Px(UiTheme.ActionButtonHeight * 2f)), button.CustomMinimumSize.Y);
    }

    /// <summary>A full-width action button: a text, a tooltip, the kit's button look.</summary>
    public static Button ActionButton(string text, string tooltip = "")
    {
        var button = new Button
        {
            Text = text,
            TooltipText = tooltip,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.ActionButtonHeight)),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.None,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, // plan 539: a label too long for the button ends in an ellipsis
        };
        button.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontBody));
        button.Pressed += () => Clicked?.Invoke();
        return button;
    }

    /// <summary>
    /// A row of toggle buttons of which exactly one is selected (a segmented control): the settings screen's choice between a few values. Pressing one
    /// selects it and calls <paramref name="chosen"/> with its index; <see cref="SetSegment"/> moves the selection without a call.
    /// </summary>
    public static HBoxContainer Segmented(IReadOnlyList<string> labels, int selected, System.Action<int> chosen)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            var button = new Button
            {
                Text = labels[i],
                CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.SettingsRowHeight)),
                FocusMode = Control.FocusModeEnum.None,
            };
            button.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontButton + 2));
            button.Pressed += () =>
            {
                Clicked?.Invoke();
                SetSegment(row, index);
                chosen(index);
            };
            row.AddChild(button);
        }
        SetSegment(row, selected);
        return row;
    }

    /// <summary>A settings row: <paramref name="caption"/> on the left (a fixed column), <paramref name="control"/> on the right.</summary>
    public static HBoxContainer FormRow(string caption, Control control)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.SettingsRowHeight)) };
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 2f));
        var label = Text(caption, UiTheme.FontBody);
        label.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.SettingsCaptionWidth), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        control.SizeFlagsHorizontal |= Control.SizeFlags.ExpandFill;
        row.AddChild(control);
        return row;
    }

    /// <summary>Selects one button of a <see cref="Segmented"/> row (no call).</summary>
    public static void SetSegment(HBoxContainer row, int selected)
    {
        for (var i = 0; i < row.GetChildCount(); i++)
        {
            if (row.GetChild(i) is Button button)
                SetButtonLook(button, i == selected ? ButtonLook.Active : ButtonLook.Idle);
        }
    }

    /// <summary>A section heading in a window: small, dim, upper case.</summary>
    public static Label Section(string text) => Text(text.ToUpperInvariant(), UiTheme.FontCaption, UiTheme.TextDim);

    /// <summary>The text of a collapsible section's header: "- TITLE" while open, "+ TITLE" while folded (plain characters: every font has them).</summary>
    public static string SectionHeaderText(string title, bool open) => (open ? "- " : "+ ") + title.ToUpperInvariant();

    /// <summary>
    /// Plan 477: a window section the player can fold: a flat header button in the look of <see cref="Section"/> ("- CREW") over <paramref name="content"/>, which holds the section's rows and is hidden while folded.
    /// A press flips it, plays the kit's click and calls <paramref name="toggled"/> with the new state (the owner keeps it across a rebuild). The header is named <c>Section_</c> plus the title.
    /// </summary>
    public static VBoxContainer CollapsibleSection(string title, bool open, System.Action<bool>? toggled, out VBoxContainer content, out Button header)
    {
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Name = "Group_" + title };
        box.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.WindowSectionGap));
        var head = new Button
        {
            Text = SectionHeaderText(title, open),
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            FocusMode = Control.FocusModeEnum.None,
            Name = "Section_" + title,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.FontCaption) * 1.9f),
            TooltipText = Txt.Get("#PERI_uik_click_to_fold_or_unfold"),
        };
        head.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
        foreach (var color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            head.AddThemeColorOverride(color, UiTheme.TextDim);
        head.AddThemeColorOverride("font_hover_color", UiTheme.Text);
        foreach (var state in new[] { "normal", "hover", "pressed", "focus" })
            head.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        var body = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = open, Name = "Rows" };
        body.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.WindowSectionGap));
        head.Pressed += () =>
        {
            // Plan 1479: the fold comes first and the click sound is guarded: a sound that throws (a stopped player, a missing clip) must not leave the section shut.
            body.Visible = !body.Visible;
            head.Text = SectionHeaderText(title, body.Visible);
            try
            {
                Clicked?.Invoke();
            }
            catch (System.Exception ex)
            {
                GD.PushWarning($"[Periapsis.Godot] click sound failed: {ex.Message}");
            }
            toggled?.Invoke(body.Visible);
        };
        box.AddChild(head);
        box.AddChild(body);
        content = body;
        header = head;
        return box;
    }

    /// <summary>
    /// Plan 427: the title bar every building window has: the heading in the heading font at the left (<paramref name="extra"/>, when given, between it and the button: a status line, a search box), the
    /// Close button (a drawn cross, named <c>Close</c>, plan 2021) at the right, and the whole bar the window's drag handle. <paramref name="window"/> is the draggable panel the bar is for;
    /// pressing Close hides it.
    /// </summary>
    public static HBoxContainer TitleBar(DraggablePanel window, string title, out Button close, params Control[] extra) => TitleBar(window, title, out close, null, extra);

    /// <summary>
    /// Plan 2021: the title bar with its Close X wired to <paramref name="onClose"/> (a window whose close path is an event of its own: the X does what that path does). Null: the X hides the window,
    /// as Escape does for a window that closes on it.
    /// </summary>
    public static HBoxContainer TitleBar(DraggablePanel window, string title, out Button close, System.Action? onClose, params Control[] extra)
    {
        var bar = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Stop, Name = "TitleBar" };
        bar.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        var heading = Text(title, UiTheme.FontHeading, UiTheme.Text);
        heading.Name = "Heading";
        heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        bar.AddChild(heading);
        foreach (var control in extra)
            bar.AddChild(control);
        close = CloseButton(Txt.Get("#PERI_l4_ui_close"));
        if (onClose is null)
            close.Pressed += () => window.Visible = false;
        else
            close.Pressed += onClose;
        bar.AddChild(close);
        window.Handle = bar;
        return bar;
    }

    private static void SetBorder(StyleBoxFlat box, Color color, float width)
    {
        box.BorderColor = color;
        var w = Mathf.Max(1, UiTheme.PxI(width));
        box.BorderWidthLeft = box.BorderWidthRight = box.BorderWidthTop = box.BorderWidthBottom = w;
    }

    private static void SetRadius(StyleBoxFlat box, float radius)
    {
        var r = UiTheme.PxI(radius);
        box.CornerRadiusTopLeft = box.CornerRadiusTopRight = box.CornerRadiusBottomLeft = box.CornerRadiusBottomRight = r;
        box.AntiAliasing = true;
    }

    private static void SetMargins(StyleBoxFlat box, float margin, float? vertical = null)
    {
        var h = UiTheme.Px(margin);
        var v = UiTheme.Px(vertical ?? margin);
        box.ContentMarginLeft = box.ContentMarginRight = h;
        box.ContentMarginTop = box.ContentMarginBottom = v;
    }
}
