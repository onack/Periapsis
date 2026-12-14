// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Periapsis.Sim.Craft;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// The vessel editor's staging column (plan 275), in the kit's style: one card per stage with its title, delta-v and thrust-to-weight and the parts that fire in it as
/// chips, the stage that fires first at the bottom (as the Unity panel has it), then the unstaged row, a "+ Stage" button, and the craft's total delta-v as the footer.
/// A chip is dragged to another card (or the unstaged row) to move the part (and its symmetry set); a card's header is dragged to another card to reorder the stages; the
/// "-" on a card removes the stage. Hovering a chip or a header lights the parts on the craft (<see cref="Hovered"/>). Every rule is the shared <see cref="EditorStaging"/>
/// (auto-staging, which members show, the drops, the analysis) and the draft's own stage operations; this class lays the cards out and passes the drops on.
/// </summary>
public sealed partial class EditorStagingColumn : Control
{
    /// <summary>One part chip as drawn.</summary>
    public readonly record struct ChipInfo(string EntryId, string PartName, string Label, bool Secondary);

    /// <summary>One stage card as drawn: its raw stage, title, readout text and chips.</summary>
    public readonly record struct CardInfo(int RawStage, string Title, string Readout, bool Active, IReadOnlyList<ChipInfo> Chips);

    private readonly Func<EditorAssemblyDraft> _draft;
    private readonly EditorStaging _staging;
    private readonly Func<IReadOnlyDictionary<string, double>?> _densities;
    private readonly Func<string, string> _displayName;
    private readonly List<CardInfo> _cards = new();
    private readonly List<ChipInfo> _unstaged = new();
    private readonly Dictionary<int, StagingDropZone> _zones = new();
    private readonly Dictionary<int, Button> _removeButtons = new();
    private readonly Dictionary<int, StagingDragSource> _headers = new();
    private readonly Dictionary<string, StagingDragSource> _chips = new(StringComparer.Ordinal);
    private StagingDropZone? _unstagedZone;
    private VBoxContainer? _list;
    private Label? _footer;
    private Button? _addStage;
    private PanelContainer? _panel;
    private EditorStageReadout _readout = new(new Dictionary<int, EditorStageAnalysis.StageAnalysisRow>(), null);
    private bool _forceNext = true;

    /// <param name="draft">The draft being built (it changes when a craft is loaded).</param>
    /// <param name="staging">The shared staging rules for this editor.</param>
    /// <param name="densities">The install's resource densities, for the analysis.</param>
    /// <param name="displayName">A part's display name by part name.</param>
    public EditorStagingColumn(Func<EditorAssemblyDraft> draft, EditorStaging staging, Func<IReadOnlyDictionary<string, double>?> densities, Func<string, string> displayName)
    {
        _draft = draft;
        _staging = staging;
        _densities = densities;
        _displayName = displayName;
    }

    /// <summary>Raised with the entry ids to light on the craft while the pointer is over a chip or a header; empty when it left (or the rows were rebuilt).</summary>
    public event Action<IReadOnlyList<string>>? Hovered;

    /// <summary>The cards as drawn now, the stage that fires first last (bottom of the column).</summary>
    public IReadOnlyList<CardInfo> Cards => _cards;

    /// <summary>The chips of the unstaged row as drawn now.</summary>
    public IReadOnlyList<ChipInfo> Unstaged => _unstaged;

    /// <summary>The latest analysis the cards read.</summary>
    public EditorStageReadout Readout => _readout;

    /// <summary>The footer text.</summary>
    public string TotalText => _footer?.Text ?? "";

    /// <summary>The "+ Stage" button.</summary>
    public Button? AddStageButton => _addStage;

    /// <summary>The panel (the harness projects its position, and clicks over it must not reach the 3D view).</summary>
    public Control? Panel => _panel;

    /// <summary>The drop zone of a stage card by raw stage, or null.</summary>
    public StagingDropZone? ZoneOf(int rawStage) => _zones.GetValueOrDefault(rawStage);

    /// <summary>The unstaged row's drop zone.</summary>
    public StagingDropZone? UnstagedZone => _unstagedZone;

    /// <summary>The drag handle (header) of a stage card by raw stage, or null.</summary>
    public StagingDragSource? HeaderOf(int rawStage) => _headers.GetValueOrDefault(rawStage);

    /// <summary>The chip of a part by entry id, or null when it is not shown.</summary>
    public StagingDragSource? ChipOf(string entryId) => _chips.GetValueOrDefault(entryId);

    /// <summary>A card's remove button by raw stage, or null.</summary>
    public Button? RemoveButtonOf(int rawStage) => _removeButtons.GetValueOrDefault(rawStage);

    public override void _Ready()
    {
        Theme = UiKit.BuildTheme();
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        var head = new HBoxContainer();
        var title = UiKit.Text(Txt.Get("#PERI_stg_staging"), UiTheme.FontHeading);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        _addStage = UiKit.ActionButton(Txt.Get("#PERI_stg_add_stage"), Txt.Get("#PERI_stg_add_stage_tip"));
        _addStage.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _addStage.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.SettingsButtonWidth), UiTheme.Px(UiTheme.ActionButtonHeight));
        _addStage.Name = "AddStage";
        _addStage.Pressed += () => _draft().AddStage();
        head.AddChild(_addStage);
        column.AddChild(head);
        var hint = UiKit.Text(Txt.Get("#PERI_stg_hint"), UiTheme.FontCaption, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart; // a longer translation wraps instead of widening the column
        column.AddChild(hint);
        BuildBodyChoice(column);
        column.AddChild(UiKit.HorizontalDivider());

        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.StageCardGap));
        var scroll = UiKit.Scroll(_list);
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(scroll);
        _footer = UiKit.Text(Txt.Get("#PERI_stg_total_dv_none"), UiTheme.FontBody);
        _footer.HorizontalAlignment = HorizontalAlignment.Right;
        column.AddChild(_footer);

        _panel = UiKit.Panel(column);
        ModReservedHud.Add(_panel); // plan 2036: the staging panel (the control itself covers the editor) is what a mod window first shown over it moves off
        _panel.Name = "StagingPanel";
        _panel.MouseFilter = MouseFilterEnum.Stop;
        _panel.SetAnchorsPreset(LayoutPreset.RightWide);
        PlacePanel();
        _panel.OffsetTop = UiTheme.Px(UiTheme.EditorStagingTop);
        _panel.OffsetBottom = -UiTheme.Px(UiTheme.Margin);
        AddChild(_panel);
        Refresh(force: true);
    }

    private float _rightReserve;

    /// <summary>
    /// Plan 2015: the width the staging panel leaves free at the right edge (the editor's mod launcher rail, when it has buttons, is there). The panel moves
    /// left by it and keeps its width; it does not overlap the rail.
    /// </summary>
    public float RightReserve
    {
        get => _rightReserve;
        set
        {
            _rightReserve = Mathf.Max(0f, value);
            PlacePanel();
        }
    }

    private void PlacePanel()
    {
        if (_panel is null)
            return;
        _panel.OffsetLeft = -UiTheme.Px(UiTheme.Margin + UiTheme.EditorStagingWidth) - _rightReserve;
        _panel.OffsetRight = -UiTheme.Px(UiTheme.Margin) - _rightReserve;
    }

    /// <summary>Plan 592: the body dropdown (default the home body) and the altitude dropdown (sea level ... vacuum) the stage readout is computed for.</summary>
    public OptionButton? BodyChoice { get; private set; }

    /// <summary>Plan 592: the altitude / vacuum dropdown.</summary>
    public OptionButton? ConditionChoice { get; private set; }

    private void BuildBodyChoice(VBoxContainer column)
    {
        var bodies = _staging.Bodies;
        if (bodies.Count == 0)
            return;
        var row = new HBoxContainer { Name = "BodyChoiceRow" };
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        BodyChoice = new OptionButton { Name = "BodyChoice", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, TooltipText = Txt.Get("#PERI_stg_body_tip") };
        ConditionChoice = new OptionButton { Name = "ConditionChoice", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, TooltipText = Txt.Get("#PERI_stg_condition_tip") };
        foreach (var option in new[] { BodyChoice, ConditionChoice })
            option.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
        foreach (var body in bodies)
            BodyChoice.AddItem(body.ShownName ?? body.Name);
        foreach (var condition in EditorCondition.All)
            ConditionChoice.AddItem(condition.DisplayLabel);
        BodyChoice.Select(Math.Max(0, bodies.ToList().FindIndex(b => b == _staging.Body)));
        ConditionChoice.Select(Math.Max(0, EditorCondition.All.ToList().FindIndex(c => c == _staging.Condition)));
        void Apply(long _)
        {
            UiKit.Clicked?.Invoke();
            _staging.Choose(bodies[BodyChoice.Selected], EditorCondition.All[ConditionChoice.Selected]);
        }
        BodyChoice.ItemSelected += Apply;
        ConditionChoice.ItemSelected += Apply;
        row.AddChild(BodyChoice);
        row.AddChild(ConditionChoice);
        column.AddChild(row);
    }

    public override void _Process(double delta)
    {
        using var _ = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.staging-column");
        Refresh(force: false);
    }

    /// <summary>Follows the draft: auto-stages what the player placed and rebuilds the cards when the stage assignments changed (or <paramref name="force"/>).</summary>
    public void Refresh(bool force)
    {
        if (_list is null)
            return;
        var draft = _draft();
        if (!_staging.Sync(draft, force || _forceNext))
            return;
        _forceNext = false;
        Rebuild(draft);
    }

    private void Rebuild(EditorAssemblyDraft draft)
    {
        Hovered?.Invoke(Array.Empty<string>());
        foreach (var child in _list!.GetChildren())
        {
            _list.RemoveChild(child);
            child.QueueFree();
        }
        _cards.Clear();
        _unstaged.Clear();
        _zones.Clear();
        _headers.Clear();
        _chips.Clear();
        _removeButtons.Clear();

        try
        {
            _readout = _staging.Analyse(draft, _densities());
        }
        catch (Exception ex)
        {
            // The cards still draw, without the readout; the failure is not silent.
            GD.PushWarning($"[Periapsis.Godot] staging column: the stage analysis failed: {ex}");
            _readout = new EditorStageReadout(new Dictionary<int, EditorStageAnalysis.StageAnalysisRow>(), null);
        }
        _footer!.Text = EditorStaging.TotalText(_readout);

        foreach (var row in EditorStaging.ColumnRows(draft))
            BuildCard(draft, row);
        BuildUnstagedRow(draft);
    }

    private static StyleBoxFlat CardStyle(bool active, bool over)
    {
        var box = UiKit.PanelStyle(active || over);
        box.ContentMarginTop = box.ContentMarginBottom = UiTheme.Px(UiTheme.Gap);
        return box;
    }

    private void BuildCard(EditorAssemblyDraft draft, EditorStageRow row)
    {
        var raw = row.Index;
        var active = EditorStaging.IsActive(draft, raw);
        var title = EditorStaging.Title(draft, raw);
        var zone = new StagingDropZone(CardStyle(active, false), CardStyle(true, true)) { Name = "Stage" + raw.ToString(CultureInfo.InvariantCulture) };
        zone.Accepts = payload => payload.StartsWith("part:", StringComparison.Ordinal) || payload.StartsWith("stage:", StringComparison.Ordinal);
        zone.Insertion = payload => InsertionSide(payload, raw);
        zone.Dropped += payload => Drop(payload, raw);
        _zones[raw] = zone;

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        var header = new StagingDragSource("stage:" + raw.ToString(CultureInfo.InvariantCulture), title) { Name = "Header" };
        header.AddThemeStyleboxOverride("panel", UiKit.TileStyle());
        header.TooltipText = Txt.Get("#PERI_stg_drag_tip");
        header.MouseEntered += () => Hovered?.Invoke(EditorStaging.HighlightIds(_draft(), raw));
        header.MouseExited += () => Hovered?.Invoke(Array.Empty<string>());
        _headers[raw] = header;
        var headRow = new HBoxContainer();
        headRow.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        var titleLabel = UiKit.Text(title, UiTheme.FontBody);
        titleLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleLabel.ClipText = true;
        headRow.AddChild(titleLabel);

        var readoutText = "";
        if (_readout.ByStage.TryGetValue(raw, out var analysis))
        {
            readoutText = EditorStaging.ReadoutText(analysis);
            if (readoutText.Length > 0)
            {
                var low = active && analysis.ThrustToWeightRatio > 0 && analysis.ThrustToWeightRatio < EditorStaging.LowTwr;
                var readoutLabel = UiKit.Text(readoutText, UiTheme.FontChip, low ? UiTheme.Danger : UiTheme.TextDim);
                readoutLabel.Name = "Readout";
                // Plan 1671: in the ascent mode the stage says the altitude and pressure it was read at.
                if (EditorStaging.AscentTipText(analysis) is { } tip)
                {
                    readoutLabel.TooltipText = tip;
                    readoutLabel.MouseFilter = MouseFilterEnum.Pass;
                }
                headRow.AddChild(readoutLabel);
            }
        }
        var remove = UiKit.ActionButton("-", Txt.Get("#PERI_stg_remove_tip"));
        remove.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        remove.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.WarpButtonWidth), UiTheme.Px(UiTheme.WarpButtonHeight));
        remove.Name = "Remove";
        remove.Pressed += () => _draft().RemoveStage(raw);
        _removeButtons[raw] = remove;
        headRow.AddChild(remove);
        header.AddChild(headRow);
        body.AddChild(header);

        var chips = new List<ChipInfo>();
        var members = _staging.FilterShowable(row.Members);
        if (members.Count == 0)
            body.AddChild(UiKit.Text("(drop a part here)", UiTheme.FontCaption, UiTheme.TextDim));
        foreach (var member in members)
            chips.Add(AddChip(body, member));
        zone.AddChild(body);
        _list!.AddChild(zone);
        _cards.Add(new CardInfo(raw, title, readoutText, active, chips));
    }

    private void BuildUnstagedRow(EditorAssemblyDraft draft)
    {
        var zone = new StagingDropZone(CardStyle(false, false), CardStyle(true, true)) { Name = "Unstaged" };
        zone.Accepts = payload => payload.StartsWith("part:", StringComparison.Ordinal);
        zone.Dropped += payload => Drop(payload, null);
        _unstagedZone = zone;
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        body.AddChild(UiKit.Text(Txt.Get("#PERI_stg_unstaged"), UiTheme.FontBody));
        foreach (var member in _staging.FilterShowable(draft.GetUnstagedEntries()))
            _unstaged.Add(AddChip(body, member));
        zone.AddChild(body);
        _list!.AddChild(zone);
    }

    private ChipInfo AddChip(VBoxContainer parent, EditorAssemblyDraftEntry member)
    {
        var secondary = _staging.IsSecondary(member);
        var label = _displayName(member.PartName);
        var chip = new StagingDragSource("part:" + member.EntryId, label)
        {
            Name = "Chip_" + member.EntryId,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.EditorChipHeight)),
            TooltipText = member.PartName,
        };
        chip.AddThemeStyleboxOverride("panel", UiKit.TileStyle());
        var text = UiKit.Text(label, UiTheme.FontChip, secondary ? UiTheme.TextDim : UiTheme.Text);
        text.ClipText = true; // a long part name never widens the column
        chip.AddChild(text);
        var id = member.EntryId;
        chip.MouseEntered += () => Hovered?.Invoke(new[] { id });
        chip.MouseExited += () => Hovered?.Invoke(Array.Empty<string>());
        _chips[id] = chip;
        parent.AddChild(chip);
        return new ChipInfo(id, member.PartName, label, secondary);
    }

    /// <summary>
    /// Plan 494: where a dragged whole stage lands against the card of <paramref name="raw"/> (the column lists the highest stage first). A stage dropped on a card takes
    /// that card's number and the stages between shift, so moved up it sits above the card (-1), moved down it sits below (+1), on itself nothing moves (0). A part chip
    /// joins the card it is dropped on, so it has no side (null).
    /// </summary>
    public static int? InsertionSide(string payload, int raw)
    {
        if (!payload.StartsWith("stage:", StringComparison.Ordinal)
            || !int.TryParse(payload.AsSpan(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out var from))
            return null;
        // Plan 707: raw numbers rise down the column (the raw-highest stage is at the bottom), so a stage from a higher number is dragged up and lands above the card.
        return from == raw ? 0 : from > raw ? -1 : 1;
    }

    /// <summary>
    /// A payload dropped on a stage card (<paramref name="targetStage"/>) or on the unstaged row (null): the shared <see cref="EditorStaging.DropPart"/> or
    /// <see cref="EditorStaging.DropStage"/>. The harness calls it too, as the drop zone's own signal does.
    /// </summary>
    public void Drop(string payload, int? targetStage)
    {
        var draft = _draft();
        if (payload.StartsWith("part:", StringComparison.Ordinal))
            EditorStaging.DropPart(draft, payload.Substring(5), targetStage);
        else if (payload.StartsWith("stage:", StringComparison.Ordinal) && int.TryParse(payload.AsSpan(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out var from))
            EditorStaging.DropStage(draft, from, targetStage);
    }
}
