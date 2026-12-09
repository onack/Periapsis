// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// One part's action window (plan 268): a kit panel with a title bar (the part's name, a pin and a close button; drag the bar to move it) over the
/// sections of a <see cref="PartWindowModel"/> in the model's order: the deploy toggle, resources (a bar each), the thrust limit (a slider), the info
/// lines, the crew and the action buttons. The window decides nothing: a click on a button or a move of the slider calls <see cref="Execute"/> with the
/// row's action id, and the next <see cref="SetModel"/> shows what the session did. When a new model has the same structure as the last
/// (<see cref="PartWindowModel.StructureKey"/>) only the values are rewritten in place, so a button is never rebuilt between a press and its release.
/// </summary>
public sealed partial class PartWindow : DraggablePanel
{
    private readonly Label _title;
    private readonly Button _pin;
    private readonly Button _close;
    private readonly HBoxContainer _titleBar;
    private readonly VBoxContainer _body;
    private readonly Dictionary<string, Label> _infoLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Label Text, Godot.Range Bar)> _resourceRows = new(StringComparer.Ordinal);
    private readonly HashSet<string> _fillDragging = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private OptionButton? _variantChoice;
    private readonly List<string> _variantOrder = new();
    private Button? _deploy;
    private string? _deployActionId;
    private HSlider? _thrust;
    private Label? _thrustText;
    private bool _thrustDragging;
    private string _structure = string.Empty;
    private readonly Dictionary<string, (PartWindowSliderRow Row, Label Text, HSlider Slider)> _sliderRows = new(StringComparer.Ordinal);
    private readonly List<string> _sliderOrder = new();
    private readonly HashSet<string> _sliderDragging = new(StringComparer.Ordinal);
    // Plan 2188: a slider over an unlimited range has a typed number beside it (the same action id as the slider).
    private readonly Dictionary<string, LineEdit> _sliderEntries = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1868: true while the window copies the model into its sliders. A range's own signal then is the model's write, not the player's: the
    /// change of a slider's minimum or maximum clamps its value and Godot emits a change, which would send the mod's field change again (Procedural Parts
    /// moves its length and diameter bounds with each change: the loop of 825 changes and the stalled frame).
    /// </summary>
    private bool _copyingModel;

    /// <summary>A round step for a slider over a range (plan 432): a power of ten with at least 500 notches (180 degrees: 0.1; 1.6 m: 0.001), so 40 degrees can be set exactly.</summary>
    internal static double SliderStep(double min, double max)
    {
        var range = System.Math.Max(1e-9, max - min);
        return System.Math.Pow(10.0, System.Math.Floor(System.Math.Log10(range / 500.0)));
    }

    /// <summary>Plan 2111: a slider row's step: the field's own increment when it has one, else the fine step the range suggests.</summary>
    internal static double RowStep(PartWindowSliderRow row) => row.Step > 0.0 ? row.Step : SliderStep(row.Min, row.Max);

    /// <summary>Plan 2111: the option choosers of the mod fields as drawn, by action id: the dropdown that shows the current option's label.</summary>
    private readonly Dictionary<string, (PartWindowChoiceRow Row, OptionButton Choice, Button Previous, Button Next)> _choiceRows = new(StringComparer.Ordinal);

    /// <summary>Plan 2111: the previous (<paramref name="next"/> false) or next arrow of an option chooser row by its action id, or null.</summary>
    public Button? ChoiceArrow(string actionId, bool next) => _choiceRows.TryGetValue(actionId, out var row) ? next ? row.Next : row.Previous : null;

    /// <summary>Plan 2111: the option chooser's action ids in order.</summary>
    public IReadOnlyList<string> ChoiceIds => _choiceRows.Keys.ToList();

    /// <summary>Plan 2111: the dropdown of an option chooser row by its action id, or null.</summary>
    public OptionButton? ChoiceFor(string actionId) => _choiceRows.TryGetValue(actionId, out var row) ? row.Choice : null;

    /// <summary>The slider of a servo or rotor row (plan 432) by its action id, or null.</summary>
    public HSlider? SliderFor(string actionId) => _sliderRows.TryGetValue(actionId, out var row) ? row.Slider : null;

    /// <summary>The slider rows as drawn (plan 432): the action ids in order.</summary>
    public IReadOnlyList<string> SliderIds => _sliderOrder;

    /// <summary>The text above a slider row (plan 432), or null.</summary>
    public string? SliderText(string actionId) => _sliderRows.TryGetValue(actionId, out var row) ? row.Text.Text : null;

    /// <summary>Plan 2188: the typed number beside an unlimited slider by its action id (the harness types into it), or null.</summary>
    public LineEdit? UnboundedEntryFor(string actionId) => _sliderEntries.TryGetValue(actionId, out var entry) ? entry : null;

    /// <summary>The vessel the part is on.</summary>
    public int VesselIndex { get; set; }

    /// <summary>The part instance id.</summary>
    public string PartId { get; }

    /// <summary>True while the window is pinned: a click elsewhere in the world does not close it.</summary>
    public bool Pinned { get; private set; }

    /// <summary>The window's title as drawn.</summary>
    public string Title => _title.Text;

    /// <summary>What a click on a row runs: the action id and the value (the thrust limit's, 0 otherwise). Set by the owner.</summary>
    public Action<string, double>? Execute { get; set; }

    /// <summary>Editor: a click on slot <c>n</c> of the container; the owner puts the part held on the cursor there, if one is held.</summary>
    public Action<int>? HandDrop { get; set; }

    /// <summary>The close button was pressed (the owner closes the window).</summary>
    public event Action<PartWindow>? CloseRequested;

    /// <summary>The title bar, for the harness to press and drag.</summary>
    public Control TitleBar => _titleBar;

    /// <summary>The close button.</summary>
    public Button CloseButton => _close;

    /// <summary>The pin button.</summary>
    public Button PinButton => _pin;

    /// <summary>The deploy toggle, or null.</summary>
    public Button? DeployButton => _deploy;

    /// <summary>The thrust-limit slider, or null.</summary>
    public HSlider? ThrustSlider => _thrust;

    /// <summary>The label under the thrust slider ("50%"), or null.</summary>
    public string? ThrustText => _thrustText?.Text;

    /// <summary>The action button of an action id, or null.</summary>
    public Button? ButtonFor(string actionId) => _buttons.TryGetValue(actionId, out var button) ? button : null;

    /// <summary>The bar (flight) or slider (editor) of a resource row, or null.</summary>
    public Godot.Range? ResourceControl(string resource) => _resourceRows.TryGetValue(resource, out var row) ? row.Bar : null;

    /// <summary>The variant dropdown (plans 380, 494), or null for a part with no variants.</summary>
    public OptionButton? VariantChoice => _variantChoice;

    /// <summary>The name of the variant the dropdown shows now, or null.</summary>
    public string? SelectedVariantName => _variantChoice is { Selected: >= 0 } c && c.Selected < _variantOrder.Count ? _variantOrder[c.Selected] : null;

    /// <summary>Chooses a variant by name as the player does in the dropdown; false when it is not listed (the harness uses it).</summary>
    public bool ChooseVariant(string variantName)
    {
        var index = _variantOrder.IndexOf(variantName);
        if (_variantChoice is null || index < 0)
            return false;
        _variantChoice.Select(index);
        _variantChoice.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        return true;
    }

    private readonly Dictionary<string, (OptionButton Choice, List<string> Names)> _b9Choices = new(StringComparer.Ordinal);

    /// <summary>The module ids of the part switches the window shows, in order drawn (plan 678); empty for a part with none.</summary>
    public IReadOnlyCollection<string> B9ModuleIds => _b9Choices.Keys;

    /// <summary>The subtype names of part switch <paramref name="moduleId"/>, in the order drawn (plan 678); empty when the window has no such switch.</summary>
    public IReadOnlyList<string> B9SubtypeNames(string moduleId) => _b9Choices.TryGetValue(moduleId, out var c) ? c.Names : Array.Empty<string>();

    /// <summary>The name of the subtype part switch <paramref name="moduleId"/> shows now, or null.</summary>
    public string? SelectedB9Subtype(string moduleId) => _b9Choices.TryGetValue(moduleId, out var c) && c.Choice.Selected >= 0 && c.Choice.Selected < c.Names.Count ? c.Names[(int)c.Choice.Selected] : null;

    /// <summary>Chooses a subtype by name as the player does in the dropdown; false when the switch or the subtype is not listed (the harness uses it).</summary>
    public bool ChooseB9(string moduleId, string subtypeName)
    {
        if (!_b9Choices.TryGetValue(moduleId, out var c))
            return false;
        var index = c.Names.IndexOf(subtypeName);
        if (index < 0)
            return false;
        c.Choice.Select(index);
        c.Choice.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        return true;
    }

    /// <summary>The variant selector's names, in the order drawn (plan 380); empty for a part with no variants.</summary>
    public IReadOnlyList<string> VariantNames => _variantOrder;

    /// <summary>The action ids of the buttons, in the order drawn.</summary>
    public IReadOnlyList<string> ButtonIds => _buttonOrder;

    private readonly List<string> _buttonOrder = new();

    /// <summary>The info lines as drawn: key and text.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> InfoLines
    {
        get
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (var key in _infoOrder)
                list.Add(new KeyValuePair<string, string>(key, _infoLabels[key].Text));
            return list;
        }
    }

    /// <summary>The drawn label of an info line by its key (plan 1697: the harness checks where a readout sits), or null.</summary>
    public Label? InfoLabelOf(string key) => _infoLabels.TryGetValue(key, out var label) ? label : null;

    private readonly List<string> _infoOrder = new();

    /// <summary>The resource rows as drawn: the text and the bar's fraction.</summary>
    public IReadOnlyList<(string Text, double Fraction)> ResourceLines
    {
        get
        {
            var list = new List<(string, double)>();
            foreach (var name in _resourceOrder)
                list.Add((_resourceRows[name].Text.Text, _resourceRows[name].Bar.Value));
            return list;
        }
    }

    private readonly List<string> _resourceOrder = new();

    public PartWindow(int vesselIndex, string partId)
    {
        VesselIndex = vesselIndex;
        PartId = partId;
        WindowKey = "part:" + partId; // plan 363: the place kept per game
        MouseFilter = MouseFilterEnum.Stop; // a click on the window must not reach the 3D view
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.WindowWidth), 0);

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.WindowSectionGap));

        _titleBar = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop };
        _titleBar.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _title = UiKit.Text("", UiTheme.FontBody, UiTheme.Text);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _title.ClipText = true;
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _pin = TitleButton(Txt.Get("#PERI_part_pin"), Txt.Get("#PERI_part_pin_tip"));
        _pin.Pressed += () => SetPinned(!Pinned);
        _close = UiKit.CloseButton(Txt.Get("#PERI_part_close"));
        _close.Pressed += () => CloseRequested?.Invoke(this);
        _titleBar.AddChild(_title);
        _titleBar.AddChild(_pin);
        _titleBar.AddChild(_close);
        Handle = _titleBar;

        // Plan 477: the rows sit in a scroll area whose height is the rows' own up to what the screen leaves (FitHeight), so a tall window (a pod, a person) never runs off a small screen.
        _body = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _body.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.WindowSectionGap));
        _scroll = UiKit.Scroll(_body);
        _scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.Name = "Scroll";
        _body.MinimumSizeChanged += FitHeight;
        column.AddChild(_titleBar);
        column.AddChild(_scroll);
        AddChild(column);
    }

    private readonly ScrollContainer _scroll;
    private readonly Dictionary<string, bool> _sectionOpen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _sectionHeaders = new(StringComparer.Ordinal);

    /// <summary>The scroll area the rows are in (the harness reads its size and scroll).</summary>
    public ScrollContainer Scroll => _scroll;

    /// <summary>The header button of a collapsible section by its id ("Inventory", "Crew", "Science", "Status", "Actions", "Resources"), or null.</summary>
    public Button? SectionHeader(string id) => _sectionHeaders.TryGetValue(id, out var button) ? button : null;

    /// <summary>The ids of the collapsible sections as drawn, in order.</summary>
    public IReadOnlyCollection<string> SectionIds => _sectionHeaders.Keys;

    public override void _EnterTree()
    {
        base._EnterTree();
        GetViewport().SizeChanged += FitHeight;
        Callable.From(FitHeight).CallDeferred();
    }

    public override void _ExitTree()
    {
        base._ExitTree();
        if (GetViewport() is { } viewport)
            viewport.SizeChanged -= FitHeight;
    }

    /// <summary>
    /// Plan 477: the scroll area is as tall as its rows, but never more than the screen leaves under the window's own title bar and padding (the screen less a margin above and below), so the
    /// window never runs off a small screen; the rest scrolls. The panel keeps its size when its content shrinks, so a change resets it.
    /// </summary>
    private void FitHeight()
    {
        if (!IsInsideTree())
            return;
        var view = GetViewport().GetVisibleRect().Size;
        var margin = UiTheme.Px(UiTheme.Margin);
        var chrome = _titleBar.GetCombinedMinimumSize().Y + 2f * UiTheme.Px(UiTheme.PanelPadding) + UiTheme.Px(UiTheme.WindowSectionGap);
        var most = Mathf.Max(UiTheme.Px(120f), view.Y - 2f * margin - chrome);
        var want = Mathf.Min(_body.GetCombinedMinimumSize().Y, most);
        if (Mathf.Abs(_scroll.CustomMinimumSize.Y - want) < 0.5f)
            return;
        _scroll.CustomMinimumSize = new Vector2(0, want);
        CallDeferred(Control.MethodName.ResetSize);
    }

    /// <summary>A collapsible section of the rows (plan 477): its header is kept by id, its state across rebuilds. Returns the box the section's rows go in.</summary>
    private VBoxContainer BeginSection(string id, string title, bool defaultOpen)
    {
        var open = _sectionOpen.TryGetValue(id, out var kept) ? kept : defaultOpen;
        var box = UiKit.CollapsibleSection(title, open, now => _sectionOpen[id] = now, out var content, out var header);
        _body.AddChild(box);
        _sectionHeaders[id] = header;
        return content;
    }

    /// <summary>Pins or unpins the window.</summary>
    public void SetPinned(bool pinned)
    {
        Pinned = pinned;
        UiKit.SetButtonLook(_pin, pinned ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
    }

    /// <summary>Shows a model: rebuilds the sections when the structure changed, rewrites the values otherwise.</summary>
    public void SetModel(PartWindowModel model)
    {
        _title.Text = model.Title;
        var key = model.StructureKey();
        if (key != _structure)
        {
            _structure = key;
            Rebuild(model);
        }
        else
        {
            Update(model);
        }
        _deployActionId = model.Deploy?.ActionId;
    }

    private void Rebuild(PartWindowModel m)
    {
        foreach (var child in _body.GetChildren())
        {
            _body.RemoveChild(child);
            child.QueueFree();
        }
        _infoLabels.Clear();
        _infoOrder.Clear();
        _resourceRows.Clear();
        _resourceOrder.Clear();
        _fillDragging.Clear();
        _buttons.Clear();
        _buttonOrder.Clear();
        _variantChoice = null;
        _variantOrder.Clear();
        _b9Choices.Clear();
        _deploy = null;
        _thrust = null;
        _thrustText = null;
        _thrustDragging = false;
        _sliderRows.Clear();
        _sliderOrder.Clear();
        _sliderDragging.Clear();
        _sliderEntries.Clear();
        _choiceRows.Clear();
        _invCells.Clear();
        _invChoices.Clear();
        _invSummaries.Clear();
        _invTrash = null;
        _sectionHeaders.Clear();

        if (m.Variant is { } variant)
        {
            // Plan 380, 494: one dropdown showing the current variant (plan 441's pattern); choosing one selects it (the symmetry set follows, the model redraws).
            Section(Txt.Get("#PERI_part_variant"));
            var choice = new OptionButton { Name = "VariantChoice", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, ClipText = true, TooltipText = Txt.Get("#PERI_l4_pw_tip_variant") };
            choice.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
            var selectedIndex = 0;
            foreach (var option in variant.Options)
            {
                if (option.Selected)
                    selectedIndex = _variantOrder.Count;
                choice.AddItem(option.Label);
                _variantOrder.Add(option.Name);
            }
            choice.Select(selectedIndex);
            var names = _variantOrder.ToArray();
            choice.ItemSelected += index =>
            {
                UiKit.Clicked?.Invoke();
                if (index >= 0 && index < names.Length)
                    Execute?.Invoke(PartWindowModel.EditorActionVariantPrefix + names[index], 0.0);
            };
            _body.AddChild(choice);
            _variantChoice = choice;
            if (!string.IsNullOrEmpty(variant.Detail))
                _body.AddChild(UiKit.Text(variant.Detail, UiTheme.FontCaption, UiTheme.TextDim));
        }

        // Plan 678: one dropdown per B9 part switch, showing the subtype in use (the same pattern as the variant's); choosing one sets it on the part and its symmetry set.
        foreach (var b9 in m.B9Switches)
        {
            Section(b9.Label);
            var choice = new OptionButton { Name = "B9Choice_" + b9.ModuleId, SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, ClipText = true, TooltipText = Txt.Get("#PERI_l4_pw_tip_subtype") };
            choice.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
            var names = new List<string>();
            var selectedIndex = 0;
            foreach (var option in b9.Options)
            {
                if (option.Selected)
                    selectedIndex = names.Count;
                choice.AddItem(option.Label);
                names.Add(option.Name);
            }
            choice.Select(selectedIndex);
            var moduleId = b9.ModuleId;
            choice.ItemSelected += index =>
            {
                UiKit.Clicked?.Invoke();
                if (index >= 0 && index < names.Count)
                    Execute?.Invoke(PartWindowModel.B9Action(moduleId, names[(int)index]), 0.0);
            };
            _body.AddChild(choice);
            _b9Choices[moduleId] = (choice, names);
            if (!string.IsNullOrEmpty(b9.Detail))
                _body.AddChild(UiKit.Text(b9.Detail, UiTheme.FontCaption, UiTheme.TextDim));
        }

        if (m.Deploy is { } deploy)
        {
            if (m.Variant is not null || m.B9Switches.Count > 0)
                Divider();
            Section(Txt.Get("#PERI_part_deploy"));
            _deploy = UiKit.ActionButton(deploy.Text);
            UiKit.SetButtonLook(_deploy, !deploy.Enabled ? UiKit.ButtonLook.Disabled : deploy.Extended ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
            _deploy.Pressed += () =>
            {
                if (_deployActionId is { } id)
                    Execute?.Invoke(id, 0.0);
            };
            _body.AddChild(_deploy);
        }

        // Plan 447 (inventory steps 4 and 5): the slots of this part, and beside them the person's own when one is outside.
        if (m.Inventory is { } inventory)
        {
            Divider();
            AddInventory(InventorySection, m.Carried is null ? Txt.Get("#PERI_part_inventory") : Txt.Get("#PERI_part_container"), inventory, m.Carried, offerItems: true);
        }
        if (m.Carried is { } carried)
        {
            Divider();
            AddInventory(CarriedSection, Txt.Get("#PERI_part_you_carry"), carried, m.Inventory, offerItems: false);
        }

        if (m.Resources.Count > 0)
        {
            Divider();
            var resourcesHost = BeginSection("Resources", Txt.Get("#PERI_part_resources"), defaultOpen: true);
            foreach (var resource in m.Resources)
            {
                var text = UiKit.Text(resource.Text, UiTheme.FontBody, UiTheme.Text);
                Godot.Range bar;
                if (resource.Editable)
                {
                    var slider = UiKit.Slider(resource.Fraction);
                    var name = resource.Name;
                    var max = resource.MaxAmount;
                    slider.DragStarted += () => _fillDragging.Add(name);
                    slider.DragEnded += _ => _fillDragging.Remove(name);
                    slider.ValueChanged += value =>
                    {
                        text.Text = PartWindowModel.ResourceText(name, value * max, max);
                        Execute?.Invoke(PartWindowModel.EditorActionFillPrefix + name, System.Math.Round(value * max, 4));
                    };
                    bar = slider;
                }
                else
                {
                    bar = UiKit.Bar(resource.Fraction, UiTheme.ResourceTint(resource.Name));
                }
                var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                box.AddThemeConstantOverride("separation", UiTheme.PxI(2f));
                box.AddChild(text);
                box.AddChild(bar);
                resourcesHost.AddChild(box);
                _resourceRows[resource.Name] = (text, bar);
                _resourceOrder.Add(resource.Name);
            }
        }

        if (m.Thrust is { } thrust)
        {
            Divider();
            _body.AddChild(UiKit.Text(Txt.Get("#PERI_part_thrust_limit"), UiTheme.FontBody, UiTheme.Text));
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
            _thrust = UiKit.Slider(thrust.Limit);
            _thrust.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            _thrustText = UiKit.Text(thrust.Text, UiTheme.FontBody, UiTheme.Text);
            _thrustText.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.SliderValueWidth), 0);
            _thrustText.HorizontalAlignment = HorizontalAlignment.Right;
            _thrust.DragStarted += () => _thrustDragging = true;
            _thrust.DragEnded += _ => _thrustDragging = false;
            _thrust.ValueChanged += value =>
            {
                _thrustText!.Text = PartWindowModel.PercentText(value);
                Execute?.Invoke(DemoFreePlaySession.ActionThrustLimit, System.Math.Round(value, 2));
            };
            row.AddChild(_thrust);
            row.AddChild(_thrustText);
            _body.AddChild(row);
        }

        if (m.Sliders.Count > 0)
        {
            // Plan 432: a servo's or rotor's sliders (target, speed, soft limits, drive, increment, preview): each over its own range, a change runs the row's id with the value in the range's unit.
            Divider();
            if (m.SlidersTitle is { Length: > 0 } slidersTitle)
                Section(slidersTitle);
            foreach (var row in m.Sliders)
            {
                var id = row.Id;
                var text = UiKit.Text(row.Text, UiTheme.FontBody, UiTheme.Text);
                var slider = UiKit.Slider(row.Value, row.Min, row.Max, row.Stops is null ? RowStep(row) : 0.0);
                slider.DragStarted += () => _sliderDragging.Add(id);
                slider.DragEnded += _ => _sliderDragging.Remove(id);
                slider.ValueChanged += value =>
                {
                    if (_copyingModel)
                        return; // plan 1868: the model's own write (a bound moved), not a player's change
                    var current = _sliderRows[id].Row;
                    // Plan 1804: a scale control snaps to its stock stops; holding Shift frees the drag (the value is sent marked free).
                    var free = current.Stops is not null && Input.IsKeyPressed(Key.Shift);
                    if (current.Stops is { Count: > 0 } stops && !free)
                    {
                        value = Periapsis.Sim.World.ExternalModules.NearestStop(stops, value);
                        if (System.Math.Abs(slider.Value - value) > 1e-9)
                            slider.SetValueNoSignal(value);
                    }
                    if (current.Step > 0.0 && current.Stops is null)
                        value = current.Snap(value); // plan 2111: a float range's own step increment
                    text.Text = (current with { Value = value }).Text;
                    Execute?.Invoke(free ? id + Periapsis.Sim.World.ExternalModules.FreeSliderSuffix : id, System.Math.Round(value, 6));
                };
                var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                box.AddThemeConstantOverride("separation", UiTheme.PxI(2f));
                box.AddChild(text);
                box.AddChild(row.Unbounded ? UnboundedLine(id, row, slider) : slider);
                _body.AddChild(box);
                _sliderRows[id] = (row, text, slider);
                _sliderOrder.Add(id);
            }
        }

        // Plan 2111: a mod field that is a list of options (a Procedural Parts tank's texture and shape): the label, then arrows around a dropdown naming the
        // current option; an arrow steps to the next option (wrapping), the dropdown picks one. The action takes the option index.
        if (m.Choices.Count > 0)
        {
            Divider();
            foreach (var row in m.Choices)
            {
                var id = row.Id;
                var options = row.Options;
                var count = options.Count;
                var dropdown = new OptionButton { Name = "OptionChoice",SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, ClipText = true };
                dropdown.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
                foreach (var option in options)
                    dropdown.AddItem(option);
                if (row.Index >= 0 && row.Index < count)
                    dropdown.Select(row.Index);
                dropdown.ItemSelected += index =>
                {
                    UiKit.Clicked?.Invoke();
                    Execute?.Invoke(id, index);
                };
                var previous = UiKit.GlyphButton("OptionPrevious", Txt.Get("#PERI_l4_pw_tip_prev_option"), false, (icon, _, s, tint) => UiKit.DrawChevron(icon, s, tint, true));
                var next = UiKit.GlyphButton("OptionNext", Txt.Get("#PERI_l4_pw_tip_next_option"), false, (icon, _, s, tint) => UiKit.DrawChevron(icon, s, tint, false));
                previous.Pressed += () => Execute?.Invoke(id, _choiceRows[id].Row.Stepped(-1));
                next.Pressed += () => Execute?.Invoke(id, _choiceRows[id].Row.Stepped(1));
                var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                line.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
                line.AddChild(previous);
                line.AddChild(dropdown);
                line.AddChild(next);
                var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                box.AddThemeConstantOverride("separation", UiTheme.PxI(2f));
                box.AddChild(UiKit.Text(row.Label, UiTheme.FontBody, UiTheme.Text));
                box.AddChild(line);
                _body.AddChild(box);
                _choiceRows[id] = (row, dropdown, previous, next);
            }
        }

        // Plan 477: the info lines in the model's order (the harness reads them so), drawn in three groups: the plain status lines, the people (a name over its traits) and the science lines.
        var status = new List<Label>();
        var science = new List<Label>();
        var modules = new List<Label>();
        var traits = new Dictionary<string, Label>(StringComparer.Ordinal);
        foreach (var info in m.Info)
        {
            var label = UiKit.Text(info.Text, UiTheme.FontBody, UiTheme.Text);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.WindowWidth - 2f * UiTheme.PanelPadding), 0);
            _infoLabels[info.Key] = label;
            _infoOrder.Add(info.Key);
            if (info.Section == PartWindowModel.CrewSection)
            {
                label.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
                label.AddThemeColorOverride("font_color", UiTheme.TextDim);
                traits[info.Key] = label;
            }
            else if (info.Section == PartWindowModel.ScienceSection)
                science.Add(label);
            else if (info.Section == PartWindowModel.ModulesSection)
                modules.Add(label);
            else
                status.Add(label);
        }

        if (status.Count > 0)
        {
            Divider();
            var host = BeginSection("Status", Txt.Get("#PERI_part_status"), defaultOpen: true);
            foreach (var label in status)
                host.AddChild(label);
        }

        if (m.Crew.Count > 0 || traits.Count > 0)
        {
            Divider();
            var count = System.Math.Max(m.Crew.Count, traits.Count);
            var host = BeginSection("Crew", Txt.Get("#PERI_part_crew_n", count.ToString(System.Globalization.CultureInfo.InvariantCulture)), defaultOpen: false);
            foreach (var name in m.Crew)
            {
                host.AddChild(UiKit.Text(name, UiTheme.FontBody, UiTheme.Text));
                if (traits.Remove(name, out var traitLabel))
                    host.AddChild(traitLabel);
            }
            foreach (var left in traits.Values)
                host.AddChild(left); // a person the model gives traits for and no name (never today): shown, not dropped
        }

        if (science.Count > 0)
        {
            Divider();
            var host = BeginSection("Science", Txt.Get("#PERI_part_science"), defaultOpen: false);
            foreach (var label in science)
                host.AddChild(label);
        }

        if (modules.Count > 0)
        {
            // Plan 1678: the module list in its own group, folded by default (a mod part's list can be long).
            Divider();
            var host = BeginSection(PartWindowModel.ModulesSection, Txt.Get("#PERI_part_modules"), defaultOpen: false);
            foreach (var label in modules)
                host.AddChild(label);
        }

        if (m.Actions.Count > 0)
        {
            Divider();
            var host = BeginSection("Actions", Txt.Get("#PERI_part_actions"), defaultOpen: true);
            foreach (var action in m.Actions)
            {
                var id = action.Id;
                var button = UiKit.ActionButton(action.Text);
                UiKit.SetButtonLook(button, action.Enabled ? UiKit.ButtonLook.Idle : UiKit.ButtonLook.Disabled);
                if (!action.Enabled && !string.IsNullOrEmpty(action.DisabledReason))
                    button.TooltipText = action.DisabledReason; // plan 535: the reason, as on the crew window's EVA button
                button.Pressed += () => Execute?.Invoke(id, 0.0);
                host.AddChild(button);
                _buttons[id] = button;
                _buttonOrder.Add(id);
            }
        }

        if (!string.IsNullOrEmpty(m.Note))
        {
            Divider();
            _body.AddChild(UiKit.Text(m.Note!, UiTheme.FontCaption, UiTheme.TextDim));
        }
    }

    private void Update(PartWindowModel m)
    {
        if (m.Deploy is { } deploy && _deploy is not null)
        {
            _deploy.Text = deploy.Text;
            UiKit.SetButtonLook(_deploy, !deploy.Enabled ? UiKit.ButtonLook.Disabled : deploy.Extended ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
        }
        foreach (var resource in m.Resources)
        {
            if (!_resourceRows.TryGetValue(resource.Name, out var row))
                continue;
            if (resource.Editable && _fillDragging.Contains(resource.Name))
                continue; // the slider is in the hand: its own value stands
            row.Text.Text = resource.Text;
            row.Bar.SetValueNoSignal(resource.Fraction);
        }
        if (m.Thrust is { } thrust && _thrust is not null && !_thrustDragging)
        {
            _thrust.SetValueNoSignal(thrust.Limit);
            _thrustText!.Text = thrust.Text;
        }
        foreach (var row in m.Sliders)
        {
            if (!_sliderRows.TryGetValue(row.Id, out var shown) || _sliderDragging.Contains(row.Id))
                continue; // the slider is in the hand: its own value stands
            // Plan 1868: the bounds and the value are the model's, so no change signal goes out (see _copyingModel).
            var wasCopying = _copyingModel;
            _copyingModel = true;
            try
            {
                shown.Slider.MinValue = row.Min;
                shown.Slider.MaxValue = row.Max;
                shown.Slider.Step = row.Stops is null ? RowStep(row) : 0.0; // plan 1804: stops snap in the handler
                shown.Slider.SetValueNoSignal(row.Value);
            }
            finally
            {
                _copyingModel = wasCopying;
            }
            shown.Text.Text = row.Text;
            _sliderRows[row.Id] = (row, shown.Text, shown.Slider);
            if (_sliderEntries.TryGetValue(row.Id, out var entry) && !entry.HasFocus())
                entry.Text = TypedText(row.Value);
        }
        foreach (var info in m.Info)
        {
            if (_infoLabels.TryGetValue(info.Key, out var label) && label.Text != info.Text)
                label.Text = info.Text;
        }
    }

    /// <summary>
    /// Plan 2188: a slider over an unlimited range with a typed number beside it. The slider stops at its drawn maximum; the number takes any value not below
    /// the minimum, and sends the same action as the slider does.
    /// </summary>
    private HBoxContainer UnboundedLine(string id, PartWindowSliderRow row, HSlider slider)
    {
        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        slider.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var entry = new LineEdit
        {
            Name = "UnboundedEntry", Text = TypedText(row.Value), ClearButtonEnabled = false,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.SliderValueWidth), 0), SizeFlagsHorizontal = SizeFlags.ShrinkEnd,
        };
        // Enter leaves the field, so the flight keys work again (as the debug window's fields).
        entry.TextSubmitted += _ => ApplyTyped(id, entry);
        entry.FocusExited += () => ApplyTyped(id, entry);
        _sliderEntries[id] = entry;
        line.AddChild(slider);
        line.AddChild(entry);
        return line;
    }

    /// <summary>Plan 2188: the typed number of an unlimited slider: read, clamped to the minimum, shown and sent as the slider's change.</summary>
    private void ApplyTyped(string id, LineEdit entry)
    {
        if (!_sliderRows.TryGetValue(id, out var shown))
            return;
        var current = shown.Row;
        var text = entry.Text.Trim().Replace(',', '.');
        if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var typed)
            || double.IsNaN(typed) || double.IsInfinity(typed))
        {
            entry.Text = TypedText(current.Value); // not a number: the value stands
            return;
        }
        var value = System.Math.Max(current.Min, typed);
        entry.Text = TypedText(value);
        if (System.Math.Abs(value - current.Value) < 1e-9)
            return;
        var next = current with { Value = value };
        shown.Slider.SetValueNoSignal(System.Math.Min(value, shown.Slider.MaxValue));
        shown.Text.Text = next.Text;
        _sliderRows[id] = (next, shown.Text, shown.Slider);
        Execute?.Invoke(id, System.Math.Round(value, 6));
    }

    private static string TypedText(double value) => value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The part's own slots (the section name the harness asks for).</summary>
    public const string InventorySection = "inv";

    /// <summary>The controlled person's slots shown in a container's window.</summary>
    public const string CarriedSection = "carried";

    private readonly Dictionary<string, List<InventorySlotButton>> _invCells = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InventorySlotButton> _invChoices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _invSummaries = new(StringComparer.Ordinal);
    private InventoryDropZone? _invTrash;

    /// <summary>The slot buttons of a section (<see cref="InventorySection"/> or <see cref="CarriedSection"/>), in slot order; empty when the window has none.</summary>
    public IReadOnlyList<InventorySlotButton> InventoryCells(string section = InventorySection) =>
        _invCells.TryGetValue(section, out var cells) ? cells : Array.Empty<InventorySlotButton>();

    /// <summary>The "2 of 3 slots, volume 40 of 100" line of a section, or null.</summary>
    public string? InventorySummary(string section = InventorySection) => _invSummaries.TryGetValue(section, out var label) ? label.Text : null;

    /// <summary>The button of an item on offer in the editor (a click adds it, a drag onto a slot puts it there), or null.</summary>
    public InventorySlotButton? InventoryChoice(string partName) => _invChoices.TryGetValue(partName, out var button) ? button : null;

    /// <summary>The "drop here to remove" strip of an editor window, or null.</summary>
    public InventoryDropZone? InventoryTrash => _invTrash;

    private void AddInventory(string section, string title, PartWindowInventoryRow row, PartWindowInventoryRow? other, bool offerItems)
    {
        var editor = VesselIndex < 0;
        var host = BeginSection(section, title, defaultOpen: true); // plan 477: foldable, open (the slots are what the window is for)
        var summary = UiKit.Text(row.Summary, UiTheme.FontCaption, UiTheme.TextDim);
        host.AddChild(summary);
        _invSummaries[section] = summary;

        var columns = System.Math.Clamp((int)System.Math.Ceiling(System.Math.Sqrt(row.Cells.Count)), 1, 4);
        var grid = new GridContainer { Columns = columns, MouseFilter = MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("h_separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        grid.AddThemeConstantOverride("v_separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        var cells = new List<InventorySlotButton>(row.Cells.Count);
        foreach (var cell in row.Cells)
        {
            var slot = cell.Index;
            var button = new InventorySlotButton
            {
                Row = row, Slot = slot, Editor = editor, Text = cell.Label, TooltipText = cell.Tooltip, FocusMode = FocusModeEnum.None, ClipText = true,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.InventoryCellWidth), UiTheme.Px(UiTheme.InventoryCellHeight)),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                DropAction = id => Execute?.Invoke(id, 0.0),
            };
            button.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
            UiKit.SetButtonLook(button, cell.PartName is null ? UiKit.ButtonLook.Dim : UiKit.ButtonLook.Idle);
            // A part held on the cursor goes into the slot clicked (the click is the GUI's, so it never reaches the placement's own click); a refusal leaves it in hand.
            if (editor)
                button.Pressed += () => HandDrop?.Invoke(slot);
            if (editor && cell.PartName is not null)
                button.RemoveFromSource = () => Execute?.Invoke(PartWindowModel.EditorActionInvRemovePrefix + slot.ToString(System.Globalization.CultureInfo.InvariantCulture), 0.0);
            // A click on a filled cell of a container with a person beside it sends the stack across (no drag needed); the editor has no such pair.
            if (!editor && other is not null && cell.PartName is not null)
                button.Pressed += () =>
                {
                    if (PartWindowModel.DropActionId(false, row, slot, other, -1) is { } id)
                        Execute?.Invoke(id, 0.0);
                };
            // Inventory step 6: a click on a filled cell of the person's own window (no container beside it) puts one of the item on the ground in front of them.
            if (!editor && other is null && row.Placeable && cell.PartName is not null && row.OwnerPart is { } ownerPart && section == InventorySection)
            {
                var ownerVessel = row.OwnerVessel;
                button.TooltipText = Txt.Get("#PERI_l4_pw_place", cell.Tooltip);
                button.Pressed += () => Execute?.Invoke(DemoFreePlaySession.ActionInvPlace + ownerVessel.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + ownerPart + ":" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture), 0.0);
            }
            // Plan 2131: released over the world (outside every window), a stack of a container or of the person's own slots puts one item on the ground in front of the person, as the original does;
            // the drop target is PartWindows' world overlay, which takes any inventory drag no window took.
            if (!editor && cell.PartName is not null && row.OwnerPart is { } dragOwner)
            {
                var ids = row.OwnerVessel.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + dragOwner + ":" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
                button.RemoveFromSource = () => Execute?.Invoke(DemoFreePlaySession.ActionInvPlace + ids, 0.0);
            }
            grid.AddChild(button);
            cells.Add(button);
        }
        _invCells[section] = cells;
        host.AddChild(grid);
        if (!string.IsNullOrEmpty(row.Detail))
            host.AddChild(UiKit.Text(row.Detail, UiTheme.FontCaption, UiTheme.TextDim));

        if (!offerItems || !editor || row.Choices.Count == 0)
            return;
        // The editor's items on offer: a click adds one to the first slot it fits; a drag drops it into a chosen slot. A refused one is dim and says why.
        host.AddChild(UiKit.Text(Txt.Get("#PERI_part_add_item"), UiTheme.FontCaption, UiTheme.TextDim));
        foreach (var choice in row.Choices)
        {
            var name = choice.PartName;
            var offer = new InventorySlotButton
            {
                Row = row, Slot = -1, Editor = true, IsTarget = false, NewItem = name, Usable = choice.Enabled, Text = choice.Label,
                TooltipText = choice.Enabled ? Txt.Get("#PERI_part_add_tip", choice.Label) : choice.Label + ": " + choice.DisabledReason,
                FocusMode = FocusModeEnum.None, ClipText = true,
            };
            offer.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontBody));
            UiKit.SetButtonLook(offer, choice.Enabled ? UiKit.ButtonLook.Idle : UiKit.ButtonLook.Dim);
            offer.Pressed += () =>
            {
                if (choice.Enabled)
                    Execute?.Invoke(PartWindowModel.EditorActionInvAddPrefix + name, 0.0);
                else
                    GD.PushWarning($"[Periapsis.Godot] inventory: {choice.Label}: {choice.DisabledReason}");
            };
            host.AddChild(offer);
            _invChoices[name] = offer;
        }
        var trash = new InventoryDropZone { MouseFilter = MouseFilterEnum.Stop };
        trash.AddThemeStyleboxOverride("panel", UiKit.TileStyle());
        trash.AddChild(UiKit.Text(Txt.Get("#PERI_part_drag_remove"), UiTheme.FontCaption, UiTheme.TextDim));
        host.AddChild(trash);
        _invTrash = trash;
    }

    private void Section(string text)
    {
        _body.AddChild(UiKit.Section(text));
    }

    private void Divider()
    {
        if (_body.GetChildCount() > 0)
            _body.AddChild(UiKit.HorizontalDivider());
    }

    private static Button TitleButton(string text, string tooltip)
    {
        var button = new Button
        {
            Text = text,
            TooltipText = tooltip,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.TitleButtonWidth), UiTheme.Px(UiTheme.WarpButtonHeight)),
        };
        button.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontButton));
        return button;
    }
}
