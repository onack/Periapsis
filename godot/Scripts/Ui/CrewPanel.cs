// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// The crew tool's panel (plan 285, portraits plan 352), the Godot counterpart of the Unity head's crew tool. The content is the shared <see cref="CrewPanelModel"/>: aboard, a live portrait
/// per person (<see cref="CrewPortraitTile"/>: the in-cockpit figure, name, trait), at most <see cref="PageSize"/> to a page with a pager when more are aboard; a click on a portrait shows that
/// person's details (role, status, mood, g-load) and their EVA button; outside, who and how they move, with a Board button. A press goes to the session (<c>GoEva</c>, <c>Board</c>), the same
/// calls the keys make through <see cref="CrewInputRules"/>; a refusal is said through <see cref="Message"/>. Hidden, the panel's portraits do no work.
/// </summary>
public sealed partial class CrewPanel : DraggablePanel
{
    /// <summary>Portraits per page (three columns, two rows).</summary>
    public const int PageSize = 6;

    private const int Columns = 3;

    /// <summary>Tiles made in one refresh.</summary>
    private const int TilesPerRefresh = 1;

    private readonly DemoFreePlaySession _session;
    private readonly Func<string> _goOutsideKeyName;
    private readonly string _dataDirectory;
    private readonly Action<string> _log;
    private readonly Func<CrewMood> _mood;
    private readonly Label _header;
    private readonly VBoxContainer _rows;
    private readonly Dictionary<string, CrewPortraitTile> _tiles = new();
    private readonly List<string> _aboard = new();
    private readonly GridContainer _grid;
    private readonly HBoxContainer _pager;
    private readonly Label _pageLabel;
    private readonly VBoxContainer _details;
    private readonly Label _detailName;
    private readonly Label _detailLines;
    private readonly Button _detailEva;
    private readonly Button _detailReport;
    private readonly CrewContextMenu _menu = new();
    private Button? _board;
    private string _shown = "";
    private string _constructionShown = "";

    /// <summary>Plan 1460: what the construction rows show, so the window is drawn again when it changes.</summary>
    private string ConstructionSignature() =>
        _session.ConstructionMode
            ? "on|" + _session.ConstructionSelectedSlot + "|" + _session.ConstructionStatusText() + "|" + string.Join(",", _session.ConstructionCarried().Select(c => c.Slot + c.Title))
            : "off|" + _session.ConstructionRefusal();

    /// <summary>Plan 1460: the slot buttons of the construction grid (one for each filled slot of the person's inventory), by name <c>ConstructionSlotN</c>.</summary>
    public IReadOnlyList<Button> ConstructionSlotButtons => _constructionSlots;

    private readonly List<Button> _constructionSlots = new();

    private void AddConstructionRows()
    {
        _constructionSlots.Clear();
        if (!_session.ConstructionMode)
            return;
        _rows.AddChild(UiKit.Text(Txt.Get("#PERI_crew_construction_x", _session.ConstructionStatusText()), UiTheme.FontBody, UiTheme.Text));
        _rows.AddChild(UiKit.Text(Txt.Get("#PERI_crew_click_a_part_of_a_craft_its_window_o"), UiTheme.FontChip, UiTheme.TextDim));
        var carried = _session.ConstructionCarried();
        if (carried.Count == 0)
            _rows.AddChild(UiKit.Text(Txt.Get("#PERI_crew_you_carry_no_parts"), UiTheme.FontChip, UiTheme.TextDim));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 4);
        foreach (var (slot, title) in carried)
        {
            var chosen = _session.ConstructionSelectedSlot == slot;
            var button = UiKit.ActionButton((chosen ? "> " : "") + title, Txt.Get("#PERI_crew_build_with_this_part_only_click_agai"));
            button.Name = "ConstructionSlot" + slot;
            button.Pressed += () => _session.SelectConstructionSlot(_session.ConstructionSelectedSlot == slot ? null : slot);
            grid.AddChild(button);
            _constructionSlots.Add(button);
        }
        _rows.AddChild(grid);
    }
    // Plan 362: a tile is a viewport with a world of its own, some ten milliseconds to make: at most one is made per refresh, so a window opened before the warm-up got to it never stops a frame
    // for all of them (the others are empty slots of the tile's size until their turn).
    private bool _tilesMissing;
    private string? _selected;
    private int _page;

    /// <summary>Where a refusal goes (the flight messages); null drops it.</summary>
    public Action<string>? Message { get; set; }

    /// <param name="session">The session the buttons command.</param>
    /// <param name="goOutsideKeyName">The display name of the go-outside key (the header names it).</param>
    /// <param name="dataDirectory">The install's <c>KSP_x64_Data</c> folder (the portrait figures are read from it).</param>
    /// <param name="log">Log sink.</param>
    /// <param name="mood">The mood the people aboard show (from the vessel's load).</param>
    public CrewPanel(DemoFreePlaySession session, Func<string> goOutsideKeyName, string dataDirectory, Action<string> log, Func<CrewMood> mood)
    {
        _session = session;
        _goOutsideKeyName = goOutsideKeyName;
        _dataDirectory = dataDirectory;
        _log = log;
        _mood = mood;
        MouseFilter = MouseFilterEnum.Stop; // a click on the panel must not reach the 3D view
        WindowKey = "crew"; // plan 363: movable, the place kept per game
        Visible = false;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.ResourcesPanelWidth), 0);

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.ResourceRowGap));
        column.AddChild(UiKit.TitleBar(this, Txt.Get("#PERI_fx_crew"), out _));
        _header = UiKit.Text("", UiTheme.FontCaption, UiTheme.TextDim);
        _header.Name = "Header";
        _header.ClipText = true;
        column.AddChild(_header);
        _rows = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Name = "Rows" };
        _rows.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.ResourceRowGap));
        column.AddChild(_rows);
        AddChild(column);

        _grid = new GridContainer { Name = "Portraits", Columns = Columns, MouseFilter = MouseFilterEnum.Ignore };
        _grid.AddThemeConstantOverride("h_separation", UiTheme.PxI(6f));
        _grid.AddThemeConstantOverride("v_separation", UiTheme.PxI(8f));
        _pager = new HBoxContainer { Name = "Pager", MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        var previous = UiKit.ActionButton("<", Txt.Get("#PERI_crew_previous_page"));
        previous.Pressed += () => ShowPage(_page - 1);
        var next = UiKit.ActionButton(">", Txt.Get("#PERI_crew_next_page"));
        next.Pressed += () => ShowPage(_page + 1);
        _pageLabel = UiKit.Text("", UiTheme.FontCaption, UiTheme.TextDim);
        _pager.AddChild(previous);
        _pager.AddChild(_pageLabel);
        _pager.AddChild(next);
        _details = new VBoxContainer { Name = "Details", MouseFilter = MouseFilterEnum.Ignore };
        _detailName = UiKit.Text("", UiTheme.FontHeading, UiTheme.Text);
        _detailLines = UiKit.Text("", UiTheme.FontCaption, UiTheme.TextDim);
        _detailEva = UiKit.IconButton(null, Txt.Get("#PERI_crew_eva"), Txt.Get("#PERI_crew_send_this_person_outside"));
        _detailEva.Name = "Eva";
        _detailEva.Pressed += () =>
        {
            PerfLog.Event("EVA pressed for " + _selected);
            using var evaScope = PerfLog.Begin("eva-press");
            if (_selected is { } who && _session.GoEva(who) is { } failed)
                Message?.Invoke(Txt.Get("#PERI_crew_cannot_go_outside_x", failed));
        };
        _details.AddChild(UiKit.HorizontalDivider());
        _details.AddChild(_detailName);
        _details.AddChild(_detailLines);
        // Plan 412: Crew report beside EVA, for a person whose part carries the crew report experiment (plan 405's dialog opens with the result).
        _detailReport = UiKit.IconButton(null, Txt.Get("#PERI_crew_report"), Txt.Get("#PERI_crew_run_the_crew_report_of_the_part_this"));
        _detailReport.Name = "CrewReport";
        _detailReport.Pressed += () => RunCrewReport(_selected);
        var buttons = new HBoxContainer { Name = "DetailButtons", MouseFilter = MouseFilterEnum.Ignore };
        buttons.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _detailEva.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _detailReport.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _detailReport.Visible = false;
        buttons.AddChild(_detailEva);
        buttons.AddChild(_detailReport);
        _details.AddChild(buttons);
        AddChild(_menu);
    }

    /// <summary>Plan 412: the Crew report button of the details (visible only for a person whose part has the experiment), for the harness.</summary>
    public Button CrewReportButton => _detailReport;

    /// <summary>Plan 412: the portrait right-click menu.</summary>
    public CrewContextMenu ContextMenu => _menu;

    /// <summary>Plan 412: runs the person's crew report (what the button and the menu entry do); a refusal is said through <see cref="Message"/>.</summary>
    public void RunCrewReport(string? name)
    {
        if (name is null)
            return;
        if (_session.RunCrewReport(name) is { } failed)
            Message?.Invoke(Txt.Get("#PERI_crew_cannot_run_the_crew_report_x", failed));
    }

    /// <summary>Plan 412: opens the right-click menu for a person at a viewport position: EVA, and Crew report where the person's part has it.</summary>
    public void OpenContextMenu(string name, Vector2 at)
    {
        if (!_aboard.Contains(name))
            return;
        Select(name);
        var entries = new List<(string, string, string, bool, Action)>
        {
            ("Eva", Txt.Get("#PERI_crew_eva"), _session.EvaRefusal(name) ?? Txt.Get("#PERI_crew_send_this_person_outside"), _session.EvaRefusal(name) is null, () =>
            {
                if (_session.GoEva(name) is { } failed)
                    Message?.Invoke(Txt.Get("#PERI_crew_cannot_go_outside_x", failed));
            }),
        };
        if (_session.CrewReportAvailable(name))
        {
            var refusal = _session.CrewReportRefusal(name);
            var holds = refusal == ActionText.HoldsResult;
            var enabled = refusal is null || holds;
            var badge = DemoFreePlaySession.ScienceRemainingBadge(_session.CrewReportScienceRemaining(name));
            entries.Add(("CrewReport", holds ? Txt.Get("#PERI_crew_review_report") : Txt.Get("#PERI_crew_report_label") + badge, enabled ? Txt.Get("#PERI_crew_run_the_crew_report_of_the_part_this") : Txt.Get("#PERI_crew_not_now_x", refusal ?? ""), enabled, () => RunCrewReport(name)));
        }
        _menu.OpenAt(at, entries);
    }

    /// <summary>The header line as drawn.</summary>
    public string HeaderText => _header.Text;

    /// <summary>The person whose details are shown, or null.</summary>
    public string? SelectedName => _selected;

    /// <summary>Plan 668: the text of the selected person's details (level, experience, g lines), for the harness.</summary>
    public string DetailText => _detailLines.Text;

    /// <summary>The page shown (0 based).</summary>
    public int Page => _page;

    /// <summary>The pager's row (hidden with one page).</summary>
    public Control Pager => _pager;

    /// <summary>The portrait of a person aboard, or null.</summary>
    public CrewPortraitTile? TileFor(string name) => _tiles.TryGetValue(name, out var tile) ? tile : null;

    /// <summary>The portraits built (harness).</summary>
    public IReadOnlyCollection<CrewPortraitTile> Tiles => _tiles.Values;

    /// <summary>
    /// Plan 362: builds the portrait tiles while the panel is hidden (the warm-up calls it), so the first opening has them. A hidden tile does no work; the figures are built by
    /// <see cref="CrewPortraitTile.Prebuild"/>. Returns false while tiles are still to be made (call again: one is made per call).
    /// </summary>
    public bool Prewarm()
    {
        if (!Visible)
            Refresh();
        return !_tilesMissing;
    }

    /// <summary>Shows a person's details, as a click on their portrait does.</summary>
    public void Select(string name)
    {
        if (!_aboard.Contains(name))
            return;
        _selected = name;
        foreach (var (key, tile) in _tiles)
            tile.SetSelected(key == name);
        UpdateDetails();
    }

    /// <summary>The EVA button of a person aboard (the details' button, showing that person: it selects them first), or null.</summary>
    public Button? EvaButtonFor(string name)
    {
        if (!_aboard.Contains(name))
            return null;
        if (_selected != name)
            Select(name);
        return _detailEva;
    }

    private readonly List<(Button Button, Func<string?> Refusal, string Tip, string Text, Func<double?>? Science)> _evaButtons = new();

    /// <summary>Plan 438: the buttons of the person outside by name (PlantFlag, EvaReport, SurfaceSample); empty otherwise.</summary>
    public IReadOnlyList<Button> EvaButtons => _evaButtons.ConvertAll(e => e.Button);

    private void AddEvaButton(string name, string text, string tip, Func<string?> refusal, Func<string?> run, string? hotkeyAction = null, Func<double?>? science = null)
    {
        var button = UiKit.ActionButton(text, tip);
        button.Name = name;
        if (hotkeyAction is not null)
            UiKit.WithHotkey(button, hotkeyAction);
        button.Pressed += () =>
        {
            if (run() is { } failed)
                Message?.Invoke(Txt.Get("#PERI_crew_cannot_do_that_x", failed));
        };
        _rows.AddChild(button);
        _evaButtons.Add((button, refusal, tip, text, science));
        UpdateEvaButtons();
    }

    private void UpdateEvaButtons()
    {
        foreach (var (button, refusal, tip, text, science) in _evaButtons)
        {
            var why = refusal();
            button.Disabled = why is not null;
            button.TooltipText = why is null ? tip : Txt.Get("#PERI_crew_not_now_x", why);
            // Plan 494: an experiment shows the science still to gain after its label, in the situation and biome of now (a middle dot and a plus, never a bracket, which is the hotkey's).
            if (science is not null)
            {
                var label = text + DemoFreePlaySession.ScienceRemainingBadge(science());
                if (button.Text != label)
                    button.Text = label;
            }
        }
    }

    /// <summary>The Board button while a person outside is controlled, or null.</summary>
    public Button? BoardButton => _board;

    /// <summary>The names aboard as drawn (all pages), in order.</summary>
    public IReadOnlyList<string> RowNames => _aboard;

    /// <summary>Redraws from the session when the model changed, and keeps the details current.</summary>
    public void Refresh()
    {
        var model = CrewPanelModel.Build(_session, _goOutsideKeyName());
        // Plan 1460: construction mode adds rows (status, the carried parts); they follow the mode, the lift limit, what is carried and what is in hand.
        var construction = model.Mode == CrewPanelMode.Outside ? ConstructionSignature() : "";
        if (model.Signature != _shown || construction != _constructionShown || _tilesMissing)
        {
            _constructionShown = construction;
            _shown = model.Signature;
            _header.Text = model.Header;
            Rebuild(model);
            // A container does not shrink on its own when its content does (a person who left): ask for the smallest size again.
            CallDeferred(Control.MethodName.ResetSize);
        }
        UpdateEvaButtons();
        UpdateDetails();
    }

    private void Rebuild(CrewPanelModel model)
    {
        foreach (var child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            if (child != _grid && child != _pager && child != _details)
                child.QueueFree();
        }
        _board = null;
        _evaButtons.Clear(); // freed with the rows above; a stale entry would be touched by UpdateEvaButtons
        _aboard.Clear();

        switch (model.Mode)
        {
            case CrewPanelMode.Outside:
                DropTiles();
                _selected = null;
                _rows.AddChild(UiKit.Text(model.Hint, UiTheme.FontBody, UiTheme.Text));
                _rows.AddChild(UiKit.Text(model.Details, UiTheme.FontBody, UiTheme.Text));
                _board = UiKit.ActionButton(Txt.Get("#PERI_crew_board"), Txt.Get("#PERI_crew_climb_back_into_the_nearest_free_sea"));
                _board.Name = "Board";
                UiKit.WithHotkey(_board, "crew.board");
                _board.Pressed += () =>
                {
                    if (_session.Board() is { } failed)
                        Message?.Invoke(Txt.Get("#PERI_crew_cannot_board_x", failed));
                };
                _rows.AddChild(_board);
                // Plan 438: the original's kerbal menu entries, here in the crew window: plant a flag, the EVA report, a surface sample.
                _evaButtons.Clear();
                AddEvaButton("PlantFlag", Txt.Get("#PERI_crew_plant_flag"), Txt.Get("#PERI_crew_plant_a_flag_where_you_stand"), () => _session.PlantFlagRefusal(), () => _session.RequestPlantFlag(), "crew.plant_flag");
                if (_session.EvaExperimentAvailable(DemoFreePlaySession.EvaReportExperimentId))
                    AddEvaButton("EvaReport", Txt.Get("#PERI_crew_eva_report"), Txt.Get("#PERI_crew_take_an_eva_report_here"), () => _session.EvaExperimentRefusal(DemoFreePlaySession.EvaReportExperimentId), () => _session.RunEvaExperiment(DemoFreePlaySession.EvaReportExperimentId), science: () => _session.EvaExperimentScienceRemaining(DemoFreePlaySession.EvaReportExperimentId));
                if (_session.EvaExperimentAvailable(DemoFreePlaySession.SurfaceSampleExperimentId))
                    AddEvaButton("SurfaceSample", Txt.Get("#PERI_crew_take_surface_sample"), Txt.Get("#PERI_crew_scoop_a_sample_of_the_ground_here"), () => _session.EvaExperimentRefusal(DemoFreePlaySession.SurfaceSampleExperimentId), () => _session.RunEvaExperiment(DemoFreePlaySession.SurfaceSampleExperimentId), science: () => _session.EvaExperimentScienceRemaining(DemoFreePlaySession.SurfaceSampleExperimentId));
                // Plan 790: a sample of a rock the person stands at (the install's asteroidSample); the tooltip says "walk up to an asteroid first" until one is within reach.
                if (_session.EvaExperimentAvailable(DemoFreePlaySession.SurfaceSampleExperimentId))
                    AddEvaButton("AsteroidSample", Txt.Get("#PERI_crew_take_asteroid_sample"), Txt.Get("#PERI_crew_take_a_sample_of_the_asteroid_you_st"), () => _session.AsteroidSampleRefusal(), () => _session.TakeAsteroidSample(), science: () => _session.AsteroidSampleScienceRemaining());
                // Inventory step 7 and plan 2177: the EVA science run needs a kit in the person's inventory; without one the button is not listed at all (EvaExperimentAvailable), as in the original.
                if (_session.EvaExperimentAvailable(DemoFreePlaySession.EvaScienceExperimentId))
                    AddEvaButton("EvaScience", Txt.Get("#PERI_crew_eva_science"), Txt.Get("#PERI_crew_perform_eva_science_with_the_kit_you"), () => _session.EvaExperimentRefusal(DemoFreePlaySession.EvaScienceExperimentId), () => _session.RunEvaExperiment(DemoFreePlaySession.EvaScienceExperimentId), science: () => _session.EvaExperimentScienceRemaining(DemoFreePlaySession.EvaScienceExperimentId));
                // Plan 1460: EVA construction mode (the wiki's crane hook), for an engineer; the others see the button disabled with the reason.
                // Plan 2119 (slice 8): a person with a mod's own backpack builds with its tools; the crane button is not offered for them.
                if (!_session.PersonUsesExternalInventory)
                {
                    AddEvaButton("Construction", _session.ConstructionMode ? Txt.Get("#PERI_crew_leave_construction_mode") : Txt.Get("#PERI_crew_construction"),
                        Txt.Get("#PERI_crew_attach_move_and_take_off_parts_of_a"),
                        () => _session.ConstructionMode ? null : _session.ConstructionRefusal(),
                        () => _session.SetConstructionMode(!_session.ConstructionMode));
                    AddConstructionRows();
                }
                break;
            case CrewPanelMode.Aboard:
                var rows = new Dictionary<string, CrewPanelRow>();
                foreach (var row in model.Rows)
                {
                    _aboard.Add(row.Name);
                    rows[row.Name] = row;
                }
                // Portraits of people who left go; new ones are made (their figures build on their first visible frame).
                foreach (var name in new List<string>(_tiles.Keys))
                {
                    if (!rows.ContainsKey(name))
                    {
                        _tiles[name].QueueFree();
                        _tiles.Remove(name);
                    }
                }
                _tilesMissing = false;
                var made = 0;
                foreach (var row in model.Rows)
                {
                    if (_tiles.ContainsKey(row.Name))
                        continue;
                    if (made >= TilesPerRefresh)
                    {
                        _tilesMissing = true;
                        continue;
                    }
                    made++;
                    var female = _session.Roster.Find(row.Name)?.Female == true;
                    var slim = CrewFigureLibrary.IsSlim(_session.Roster.Find(row.Name));
                    var tile = new CrewPortraitTile(row.Name, (row.Role.Length == 0 ? "Crew" : row.Role) + (row.Level.Length > 0 ? " " + row.Level : ""), female, _dataDirectory, _mood, _log, slim);
                    tile.Clicked += Select;
                    tile.ContextRequested += OpenContextMenu;
                    _tiles[row.Name] = tile;
                }
                if (_selected is not null && !_aboard.Contains(_selected))
                    _selected = null;
                _page = Math.Clamp(_page, 0, Math.Max(0, PageCount - 1));
                _rows.AddChild(_grid);
                _rows.AddChild(_pager);
                _rows.AddChild(_details);
                ShowPage(_page);
                break;
        }
    }

    private int PageCount => Math.Max(1, (_aboard.Count + PageSize - 1) / PageSize);

    private void ShowPage(int page)
    {
        _page = Math.Clamp(page, 0, PageCount - 1);
        foreach (var child in _grid.GetChildren())
        {
            _grid.RemoveChild(child);
            // Plan 700: an empty slot is not a tile that is kept; a removed one was never freed (a leaked canvas item at exit).
            if (child is not CrewPortraitTile)
                child.QueueFree();
        }
        var first = _page * PageSize;
        for (var i = first; i < Math.Min(_aboard.Count, first + PageSize); i++)
        {
            if (_tiles.TryGetValue(_aboard[i], out var tile))
            {
                _grid.AddChild(tile);
                tile.SetSelected(_aboard[i] == _selected);
            }
            else
            {
                // Not made yet: an empty slot the size of a tile (a picture and two lines of text).
                _grid.AddChild(new Control { Name = "Slot", MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(UiTheme.Px(CrewPortraitTile.DisplayPixels), UiTheme.Px(CrewPortraitTile.DisplayPixels) + UiTheme.Px(40f)) });
            }
        }
        _pager.Visible = PageCount > 1;
        _pageLabel.Text = " " + (_page + 1).ToString(CultureInfo.InvariantCulture) + " / " + PageCount.ToString(CultureInfo.InvariantCulture) + " ";
        CallDeferred(Control.MethodName.ResetSize);
    }

    /// <summary>
    /// Plan 450: the flight is gone (the craft was terminated): frees the portrait tiles, each a viewport with a world of its own (some 340 scene nodes for a three-person crew) that the hub
    /// would otherwise carry, and draw, for ever. The next launch makes them again (<see cref="Prewarm"/>). Does nothing when there are none. <paramref name="immediate"/> frees them at once (at exit).
    /// </summary>
    public void ReleaseTiles(bool immediate = false)
    {
        if (_tiles.Count == 0)
            return;
        if (immediate)
        {
            // At exit nothing runs another frame to free a queued node: free them now, while the renderer is still there.
            foreach (var tile in _tiles.Values)
            {
                if (GodotObject.IsInstanceValid(tile))
                {
                    tile.GetParent()?.RemoveChild(tile);
                    tile.Free();
                }
            }
            _tiles.Clear();
        }
        DropTiles();
        _shown = "";
        _selected = null;
        _aboard.Clear();
    }

    private void DropTiles()
    {
        foreach (var tile in _tiles.Values)
            tile.QueueFree();
        _tiles.Clear();
        foreach (var child in _grid.GetChildren())
            _grid.RemoveChild(child);
    }

    /// <summary>Plan 494: ". Science still to gain here: 5" for a tooltip, empty when the game shows no figure.</summary>
    private static string ScienceTip(double? remaining) =>
        remaining is null ? "" : ". Science still to gain here: " + Math.Round(Math.Max(0.0, remaining.Value), 1).ToString("0.#", CultureInfo.InvariantCulture);

    private void UpdateDetails()
    {
        _details.Visible = _selected is not null;
        if (_selected is not { } name)
            return;
        var member = _session.Roster.Find(name);
        var text = string.Join("\n", CrewPanelModel.TraitLines(member, member is null ? null : _session.LevelText(member)))
            + (member is not null && _session.ExperienceLine(member) is { } experience ? "\n" + experience : "")
            + (member is null ? "" : string.Concat(_session.CrewGLines(member).Select(l => "\n" + l)))
            + "\n" + Txt.Get("#PERI_crew_status_aboard")
            + "\n" + Txt.Get("#PERI_crew_sex_x", member?.Female == true ? Txt.Get("#PERI_crew_female") : Txt.Get("#PERI_crew_male"))
            + "\n" + Txt.Get("#PERI_crew_mood_x", CrewPortraitRules.Label(_mood()))
            + "\n" + Txt.Get("#PERI_crew_load_x_g", _session.CrewGLoad.ToString("0.0", CultureInfo.InvariantCulture));
        if (_detailLines.Text != text)
            _detailLines.Text = text;
        if (_detailName.Text != name)
            _detailName.Text = name;
        // Plan 520: EVA is greyed with the reason as its tooltip when the session would refuse it, not an error after the press.
        var evaRefusal = _session.EvaRefusal(name);
        _detailEva.Disabled = evaRefusal is not null;
        _detailEva.TooltipText = evaRefusal ?? Txt.Get("#PERI_crew_send_this_person_outside");
        // Plan 412: Crew report only where the person's part has the experiment; a refusal (not in this situation, ...) greys it with the reason, a held report is reviewed instead.
        var available = _session.CrewReportAvailable(name);
        _detailReport.Visible = available;
        if (available)
        {
            var refusal = _session.CrewReportRefusal(name);
            // Plan 438: short labels that fit the half-width button; the detail is in the tooltip.
            var reportLabel = _session.CrewReportButtonLabel(name);
            if (_detailReport.Text != reportLabel)
                _detailReport.Text = reportLabel;
            _detailReport.ClipText = true;
            _detailReport.Disabled = refusal is not null && refusal != ActionText.HoldsResult;
            _detailReport.TooltipText = _detailReport.Disabled ? Txt.Get("#PERI_crew_not_now_x", refusal ?? "")
                : refusal == ActionText.HoldsResult ? Txt.Get("#PERI_crew_review_tip")
                : Txt.Get("#PERI_crew_run_the_crew_report_of_the_part_this") + ScienceTip(_session.CrewReportScienceRemaining(name));
        }
    }
}
