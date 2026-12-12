// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Txt =Periapsis.Data.Localization.OwnText;
using Periapsis.Data.Content;
using Periapsis.Data.Settings;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Career;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The start menu (plan 272): Continue (the newest save point of the most recently played game), New Game, Load Game (the games, then the save
/// points of the chosen one) and a way back to the install folder. The Godot counterpart of the Unity <c>StartMenuUI</c>, in the kit style only. It
/// lists and asks: what a choice does (create the game, enter flight, delete a game) is <see cref="BootFlow"/>'s. Plan 310: a game in the Load list has a delete button, and both deleting a
/// game and giving a new game the name of an existing one ask first (a confirm page with the question and a Delete or Overwrite button); nothing is raised until the player confirms.
/// </summary>
public sealed partial class StartMenu : Control
{
    private readonly GameFolder _folder;
    private readonly Label _message = UiKit.Text("", UiTheme.FontCaption, UiTheme.TextDim);
    private readonly VBoxContainer _mainPage = new();
    private readonly VBoxContainer _newPage = new();
    private readonly VBoxContainer _loadPage = new();
    private readonly VBoxContainer _confirmPage = new();
    private readonly VBoxContainer _difficultyPage = new();
    private CareerTexts _texts;
    private readonly bool _deferData;
    private Button? _newGameButton;
    /// <summary>Plan 2268: the line under the pages that says what is loading, while the spinner shows (set and cleared with it, never a counter).</summary>
    private static string LoadingLine => Txt.Get("#PERI_menu_reading_data");
    private bool _loadingLineSet;
    private readonly Dictionary<string, Button> _modeButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _modeDescriptions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DifficultyRow> _rows = new(StringComparer.Ordinal);
    private readonly List<string> _rowIds = new();
    private readonly VBoxContainer _optionList = new();
    private readonly Label _presetNote = UiKit.Text("", UiTheme.FontCaption, UiTheme.TextDim);
    private Button _createButton = null!;
    private HBoxContainer _presetRow = null!;
    private GameDifficulty _difficulty = DifficultyPresets.Create(DifficultyPresets.NormalName);
    private bool _syncing;

    private sealed record DifficultyRow(DifficultyOption Option, Control Control, Label? Value);
    private readonly Label _confirmText = UiKit.Text("", UiTheme.FontBody);
    private Button _confirmYes = null!;
    private Control _confirmBack = null!;
    private Action? _confirmed;
    private readonly LineEdit _newName = new();
    private readonly VBoxContainer _gameList = new();
    private readonly VBoxContainer _pointList = new();
    private readonly Label _pointCaption = UiKit.Section(Txt.Get("#PERI_menu_save_points"));
    private readonly List<string> _listedGames = new();
    private readonly List<string> _listedPoints = new();

    /// <summary>Plan 2299: the game whose save points the Load page lists (null: none), so a change of the check can list it again.</summary>
    private string? _selectedSlug;
    private readonly List<string> _listedPictures = new();

    /// <summary>Plan 649: the save points listed with a picture (the harness reads it).</summary>
    public IReadOnlyList<string> ListedSavePointPictures => _listedPictures;

    private Button _continue = null!;
    private Button _flagButton = null!;
    private ScrollContainer _difficultyScroll = null!;

    /// <summary>Plan 412: true when a scene is drawn behind the menu, so it paints no backdrop. Set before the menu enters the tree.</summary>
    public bool TransparentBackdrop { get; init; }

    /// <summary>The difficulty page's scrolling option list (the harness turns its wheel).</summary>
    public ScrollContainer DifficultyScroll => _difficultyScroll;
    private Ui.FlagPicker? _flagPicker;

    // ---- plan 1449: the mods page ------------------------------------------------------------------------------------------------
    private readonly VBoxContainer _modsPage = new();
    private readonly ModListPanel _modPanel = new() { Name = "ModList" };
    private readonly Label _modsNote = UiKit.Text("", UiTheme.FontCaption, UiTheme.TextDim);
    private Button _modsRestart = null!;
    private Button _modsBack = null!;
    private Button _modsButton = null!;
    private bool _modsFromNewGame;
    private ModSet? _newGameMods;

    /// <summary>Plan 2256: asks whether the head still reads the game's data in the background (the planet, the catalogues, the crew figures); the loading spinner shows while it does.</summary>
    public Func<bool>? BackgroundLoading { get; set; }

    private LoadingSpinner? _spinner;

    /// <summary>Plan 2256: the loading spinner is on screen now (the harness reads it).</summary>
    public bool LoadingSpinnerShown => _spinner?.Spinning == true;

    /// <summary>Plan 2268: the line that says what is loading is under the pages now (the harness reads it; it goes with the spinner).</summary>
    public bool LoadingLineShown => _message.Text == LoadingLine;
    /// <summary>Plan 1449: the mods installed (with part counts) and the set this process loaded; null shows no mods page content.</summary>
    public ModMenuInfo? ModInfo { get; set; }

    /// <summary>Plan 2029: the bundled mods saved as switched off (the page's ticks start from it); null means none. Updated when the player ticks one.</summary>
    public IReadOnlySet<string>? SavedDisabledBundled { get; set; }

    /// <summary>Plan 2029: raised when the player ticks or unticks a bundled mod, with the ids now switched off (the start menu saves them).</summary>
    public event Action<IReadOnlySet<string>>? BundledModsChanged;

    /// <summary>
    /// Plan 1802: the set the player left enabled on the main menu's mods page (the saved set, what the next start loads). The page and the Mods button show it, not the set this
    /// process loaded, so a reopened page (or the menu after a flight) keeps the ticks. Null: the loaded set is shown.
    /// </summary>
    public ModSet? SavedEnabledMods { get; init; }

    /// <summary>Plan 1449: the mods the new game is made with: the loaded set until the player changes it on the mods page.</summary>
    public ModSet NewGameMods => _newGameMods ?? ModInfo?.Loaded ?? new ModSet(Array.Empty<string>());

    /// <summary>Plan 1449: raised when the player asks, on the main menu's mods page, to restart with the ticked mods.</summary>
    public event Action<ModSet>? RestartWithModsRequested;

    /// <summary>Plan 1746: raised when the main menu's mods page changes the ticks; the set is kept so the next start loads it.</summary>
    public event Action<ModSet>? EnabledModsChanged;

    /// <summary>Plan 2008: the order the mods page's arrows made; the head saves it (the next start loads it).</summary>
    public event Action<IReadOnlyList<string>>? ModOrderChanged;

    /// <summary>Plan 2008: the mods page's reset glyph; the head drops the saved order.</summary>
    public event Action? ModOrderReset;

    /// <summary>Plan 2008: the order the mods page starts from (the saved order and the default rules, as the head resolves them now).</summary>
    public Func<ModOrderPlan?>? OrderPlan { get; set; }

    /// <summary>Plan 1746: the main menu's Mods button (its text carries the count, harness).</summary>
    public Button MainModsButton => _mainModsButton!;

    private Button? _mainModsButton;
    private ModSet? _mainEnabled;

    /// <summary>
    /// Plan 1746: the main menu's Mods button reads "Mods n/m" (enabled of detected) and plain "Mods" when no mod is detected. The count follows the ticks on the
    /// main menu's mods page, which is what the next start loads.
    /// </summary>
    private void RefreshMainModsButton()
    {
        if (_mainModsButton is null)
            return;
        var installed = ModInfo?.Installed ?? Array.Empty<ModFolderInfo>();
        if (installed.Count == 0)
        {
            _mainModsButton.Text = Txt.Get("#PERI_menu_mods");
            return;
        }
        var enabled = _mainEnabled ?? SavedEnabledMods ?? ModInfo?.Loaded ?? NoneOfMods;
        var count = installed.Count(i => enabled.Includes(i.Folder));
        _mainModsButton.Text = Txt.Get("#PERI_menu_mods_short", count.ToString(), installed.Count.ToString());
    }

    private static ModSet NoneOfMods => new(Array.Empty<string>());

    /// <summary>True while the mods page is shown.</summary>
    public bool ModsPageVisible => _modsPage.Visible;

    /// <summary>The mod list on the mods page (the harness ticks it).</summary>
    public ModListPanel ModPanel => _modPanel;

    /// <summary>The mods page's restart button (visible when the main menu's page has a selection that differs from the loaded set).</summary>
    public Button ModsRestartButton => _modsRestart;

    /// <summary>The New Game page's button that opens the mods page.</summary>
    public Button ModsButton => _modsButton;

    /// <summary>The line under the mods page's list.</summary>
    public string ModsNoteText => _modsNote.Text;

    /// <summary>Opens the mods page: from the New Game page (<paramref name="fromNewGame"/>: the ticks are the new game's) or from the main menu (the ticks are what a restart would load).</summary>
    public void OpenMods(bool fromNewGame)
    {
        _modsFromNewGame = fromNewGame;
        var loaded = ModInfo?.Loaded ?? new ModSet(Array.Empty<string>());
        // Plan 1802: the main page shows the enabled set (the ticks it last saved), not this process's loaded set.
        // Plan 2029: the bundled mods' ticks are the saved switch (the start's own view is ModInfo.DisabledBundled).
        _modPanel.Show(ModInfo?.Installed ?? Array.Empty<ModFolderInfo>(), fromNewGame ? NewGameMods : _mainEnabled ?? SavedEnabledMods ?? loaded, OrderPlan?.Invoke(),
            ModInfo?.Bundled, SavedDisabledBundled);
        _modsBack.Text = fromNewGame ? Txt.Get("#PERI_menu_done") : Txt.Get("#PERI_menu_back");
        UpdateModsNote();
        ShowPage(_modsPage);
    }

    private VBoxContainer? _column;

    /// <summary>The menu column's minimum width in pixels (harness).</summary>
    public double ColumnMinWidth => _column?.CustomMinimumSize.X ?? 0.0;

    /// <summary>The on-screen rectangle of the menu's panel (harness).</summary>
    public Rect2 ModsPageBounds => _column?.GetParent<Control>().GetGlobalRect() ?? default;

    /// <summary>The mod list area's height in pixels (harness).</summary>
    public double ModListHeight => _modPanel.ListHeight;

    /// <summary>
    /// Plan 1470: the mods page can hold many lines, so on a large screen its column is wider (half the viewport at most, never below the menu width) and its list grows to most of the viewport
    /// height (the rest of the page, the margins and the version strip stay clear); the other pages keep the menu width. A small screen keeps the old size.
    /// </summary>
    private void ApplyModsSize()
    {
        if (_column is null || !IsInsideTree())
            return;
        var view = GetViewport().GetVisibleRect().Size;
        var width = (double)UiTheme.Px(UiTheme.MenuWidth);
        var cap = 0.0;
        if (_modsPage.Visible)
        {
            width = UiKit.ViewportShare(view.X, 0.5, width);
            cap = Math.Max(0.0, UiKit.ViewportShare(view.Y, 0.88, 0.0) - UiTheme.Px(380f) - (_helpBody is { Visible: true } ? _helpBody.GetCombinedMinimumSize().Y : 0f));
        }
        _column.CustomMinimumSize = new Vector2(width, 0);
        _modPanel.SetHeightCap((float)cap);
    }

    private void UpdateModsNote()
    {
        var loaded = ModInfo?.Loaded ?? new ModSet(Array.Empty<string>());
        var selected = _modPanel.Selected;
        if (_modsFromNewGame)
        {
            _newGameMods = selected;
            _modsRestart.Visible = false;
            _modsNote.Text = selected.Equals(loaded)
                ? Txt.Get("#PERI_menu_mods_new_now")
                : Txt.Get("#PERI_menu_mods_new_restart");
        }
        else
        {
            _mainEnabled = selected;
            RefreshMainModsButton();
            // Plan 2008: an order that differs from the loaded one needs the same restart as a change of the ticks.
            // Plan 2048: a bundled switch that differs from the one this process started with needs the restart too (the head reads it at start only).
            var bundledDiffers = BundledModsSettings.Differs(ModInfo?.Bundled?.Select(m => m.Id) ?? Array.Empty<string>(), ModInfo?.DisabledBundled, _modPanel.BundledDisabled);
            var same = selected.Equals(loaded) && !OrderDiffers(loaded) && !bundledDiffers;
            _modsRestart.Visible = !same;
            _modsNote.Text = same
                ? Txt.Get("#PERI_menu_mods_loaded_info")
                : Txt.Get("#PERI_menu_mods_restart_info");
        }
        RefreshModsButton();
    }

    /// <summary>Plan 2008: true when the mods page's order, restricted to the loaded set, is not the order this process loaded.</summary>
    private bool OrderDiffers(ModSet loaded)
    {
        var loadedOrder = ModInfo?.LoadedOrder ?? Array.Empty<string>();
        var shown = _modPanel.Order.Where(loaded.Includes).ToList();
        return !shown.SequenceEqual(loadedOrder, StringComparer.OrdinalIgnoreCase);
    }

    private void RefreshModsButton()
    {
        if (_modsButton is null)
            return;
        var installed = ModInfo?.Installed.Count ?? 0;
        _modsButton.Text = Txt.Get("#PERI_menu_mods_count", NewGameMods.Folders.Count.ToString(), installed.ToString());
    }

    private VBoxContainer? _helpBody;
    private Button? _helpHeader;
    private LineEdit? _gameDataField;
    private Button? _openFolderButton;

    /// <summary>Plan 1474: the folded "How to install a mod" header (the harness opens it).</summary>
    public Button? ModsHelpHeader => _helpHeader;

    /// <summary>Plan 1474: the help's body, hidden while folded.</summary>
    public Control? ModsHelpBody => _helpBody;

    /// <summary>Plan 1474: the read-only field showing the GameData folder mods go into (selectable, copyable).</summary>
    public LineEdit? ModsGameDataField => _gameDataField;

    /// <summary>Plan 1474: the button that shows the GameData folder in the file manager.</summary>
    public Button? ModsOpenFolderButton => _openFolderButton;

    /// <summary>The lines of the help text (harness).</summary>
    public IReadOnlyList<string> ModsHelpLines => _helpBody?.GetChildren().OfType<Label>().Select(l => l.Text).ToList() ?? new List<string>();

    /// <summary>
    /// Plan 1474: how to install a mod, folded by default so the list keeps its room. The folder shown is the one the game reads mods from (the configured install's <c>GameData</c>, <see cref="ModMenuInfo.GameDataPath"/>).
    /// </summary>
    private Control BuildModsHelp()
    {
        var box = UiKit.CollapsibleSection(Txt.Get("#PERI_menu_mods_help_title"), false, _ => Callable.From(ApplyModsSize).CallDeferred(), out var body, out var header);
        header.Name = "ModsHelpHeader";
        _helpHeader = header;
        _helpBody = body;
        var lines = new (string Key, bool Dim)[]
        {
            ("#PERI_menu_mods_help_step1", false),
            ("#PERI_menu_mods_help_step2", false),
            ("#PERI_menu_mods_help_step3", false),
            ("#PERI_menu_mods_help_patches", true),
            ("#PERI_menu_mods_help_off", true),
        };
        foreach (var (key, dim) in lines)
        {
            var line = UiKit.Text(Txt.Get(key), UiTheme.FontCaption, dim ? UiTheme.TextDim : UiTheme.Text);
            line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            line.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            body.AddChild(line);
        }
        var path = ModInfo?.GameDataPath ?? "";
        var row = new HBoxContainer { Name = "GameDataRow" };
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _gameDataField = new LineEdit
        {
            Name = "GameDataPath",
            Text = path,
            Editable = false,
            SelectingEnabled = true,
            TooltipText = Txt.Get("#PERI_menu_mods_help_folder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.SettingsRowHeight)),
        };
        _gameDataField.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
        row.AddChild(_gameDataField);
        _openFolderButton = UiKit.ActionButton(Txt.Get("#PERI_menu_mods_open_folder"), Txt.Get("#PERI_menu_mods_open_folder_tip"));
        _openFolderButton.Name = "ModsOpenFolder";
        _openFolderButton.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _openFolderButton.ClipText = false;
        _openFolderButton.CustomMinimumSize = new Vector2(UiTheme.Px(220f), _openFolderButton.CustomMinimumSize.Y);
        _openFolderButton.Pressed += () =>
        {
            if (!string.IsNullOrEmpty(path))
                ExternalOpen.Open(path);
        };
        row.AddChild(_openFolderButton);
        body.AddChild(row);
        return box;
    }

    private void BuildMods()
    {
        _modsPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _modsPage.AddChild(UiKit.Section(Txt.Get("#PERI_menu_mods")));
        _modsPage.AddChild(BuildModsHelp());
        _modPanel.SelectionChanged += UpdateModsNote;
        // Plan 2029: a bundled mod's tick is kept here (the page's next opening shows it) and passed on to be saved.
        _modPanel.BundledChanged += disabled =>
        {
            SavedDisabledBundled = disabled;
            BundledModsChanged?.Invoke(disabled);
            UpdateModsNote(); // Plan 2048: a bundled switch that differs from this process's start needs the same restart as a ticked mod
        };
        _modPanel.SelectionChanged += () =>
        {
            // Plan 1746: the main menu's ticks are the enabled set the next start loads (the New Game page's ticks are that game's own).
            if (_modsFromNewGame)
                return;
            _mainEnabled = _modPanel.Selected;
            RefreshMainModsButton();
            EnabledModsChanged?.Invoke(_mainEnabled);
        };
        // Plan 2008: the arrows save the order at once; the restart question follows (UpdateModsNote), as for a change of the ticks.
        _modPanel.OrderChanged += order =>
        {
            ModOrderChanged?.Invoke(order);
            UpdateModsNote();
        };
        _modPanel.OrderResetRequested += () =>
        {
            ModOrderReset?.Invoke();
            OpenMods(_modsFromNewGame);
        };
        _modsPage.AddChild(_modPanel);
        _modsNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _modsPage.AddChild(_modsNote);
        _modsRestart = MenuButton(Txt.Get("#PERI_menu_mods_apply_restart"), () => RestartWithModsRequested?.Invoke(_modPanel.Selected));
        _modsRestart.Name = "ModsRestart";
        _modsPage.AddChild(_modsRestart);
        _modsBack = MenuButton(Txt.Get("#PERI_menu_back"), () => ShowPage(_modsFromNewGame ? _newPage : _mainPage));
        _modsBack.Name = "ModsBack";
        _modsPage.AddChild(_modsBack);
    }

    /// <param name="folder">The saves folder the games live in.</param>
    /// <param name="texts">The install's words for the mode cards and difficulty page (plan 402); without them the page shows the dictionary keys.</param>
    /// <param name="deferData">
    /// Plan 2174: the menu is built without the install's career words and the mod scan (both wait on the config database, which a cold start reads for tens of seconds): New Game and Mods stay
    /// off, with a line saying why, until <see cref="SetData"/> brings them. Continue, Load, Settings and Exit work at once (a load waits for its data behind the loading screen).
    /// </param>
    public StartMenu(GameFolder folder, CareerTexts? texts = null, bool deferData = false)
    {
        _folder = folder;
        _texts = texts ?? new CareerTexts(null);
        _deferData = deferData;
    }

    /// <summary>True from the menu's build until <see cref="SetData"/> when it was made with <c>deferData</c>.</summary>
    public bool DataPending { get; private set; }

    /// <summary>Plan 2174: the career words and the mod scan have been read: builds the New Game, difficulty and mods pages and turns the two buttons on.</summary>
    public void SetData(CareerTexts texts, ModMenuInfo info)
    {
        _texts = texts;
        ModInfo = info;
        if (!DataPending)
            return;
        DataPending = false;
        BuildNew();
        BuildDifficulty();
        if (_newGameButton is not null)
            _newGameButton.Disabled = false;
        if (_mainModsButton is not null)
            _mainModsButton.Disabled = false;
        RefreshMainModsButton();
        RefreshModsButton();
    }

    public override void _Process(double delta)
    {
        // Plan 2256: the spinner is on while the menu waits for its data or the head reads something in the background (a change only is written).
        // Plan 2268: the line under the pages goes with it, on and off in the same frame. An error the menu shows meanwhile is kept, and the line is
        // cleared only while it is still there.
        var busy = DataPending || BackgroundLoading?.Invoke() == true;
        _spinner?.SetBusy(busy);
        if (busy)
        {
            if (_message.Text.Length == 0)
                ShowMessage(LoadingLine, false);
            _loadingLineSet = true;
        }
        else if (_loadingLineSet)
        {
            _loadingLineSet = false;
            if (_message.Text == LoadingLine)
                _message.Text = "";
        }
    }

    /// <summary>Raised with the name the player typed when New Game is confirmed; the second argument is true when a game of that name exists and the player agreed to replace it.</summary>
    public event Action<string, bool>? NewGameRequested;

    /// <summary>Raised with the slug of the game the player confirmed deleting (the flow deletes it, then calls <see cref="RefreshGames"/>).</summary>
    public event Action<string>? DeleteGameConfirmed;

    /// <summary>Raised with the game and save point to enter.</summary>
    public event Action<string, string>? ResumeRequested;

    /// <summary>Plan 328: raised with the slug of a game that has no save point yet, when the player starts it from the Load page (it opens at the space-centre hub).</summary>
    public event Action<string>? StartUnsavedRequested;

    /// <summary>Plan 1488: raised when the player opens Settings from the main menu (the same window as in the game, without what belongs to a save).</summary>
    public event Action? SettingsRequested;

    /// <summary>Plan 1488: the main page's Settings button (the harness presses it).</summary>
    public Button SettingsButton { get; private set; } = null!;

    /// <summary>Raised when the player asks to pick the install folder again.</summary>
    public event Action? ChangeInstallRequested;

    /// <summary>Raised when the player asks to leave.</summary>
    public event Action? ExitRequested;

    /// <summary>The games listed in the Load page, newest first (display names), as of the last refresh.</summary>
    public IReadOnlyList<string> ListedGames => _listedGames;

    /// <summary>
    /// Plan 2299: which save points are invalid games (a part the install does not hold). Null checks nothing: no game is marked, every save can be loaded
    /// (the load still refuses a save with a missing part). Set by the boot flow; <see cref="RefreshSaves"/> lists again when it changes.
    /// </summary>
    public SaveValidity? Validity
    {
        get => _validity;
        set
        {
            _validity = value;
            RefreshSaves();
        }
    }

    private SaveValidity? _validity;

    /// <summary>Plan 2299: lists the games and the Continue button again with the current <see cref="Validity"/> (the install's parts were read, or a save changed).</summary>
    public void RefreshSaves()
    {
        if (_continue is null)
            return;
        RefreshContinue();
        if (!_loadPage.Visible)
            return;
        RefreshGameList();
        if (_selectedSlug is { } slug)
            SelectGame(slug);
    }

    /// <summary>The save points listed for the selected game (names), as of the last selection.</summary>
    public IReadOnlyList<string> ListedSavePoints => _listedPoints;

    /// <summary>The text of the message line (an error from a failed load, or empty).</summary>
    public string MessageText => _message.Text;

    /// <summary>The question the confirm page is asking, or null when no confirmation is pending.</summary>
    public string? PendingConfirmation => _confirmPage.Visible ? _confirmText.Text : null;

    /// <summary>The caption of the confirm page's yes button (Delete or Overwrite), or null when no confirmation is pending.</summary>
    public string? PendingConfirmationButton => _confirmPage.Visible ? _confirmYes.Text : null;

    /// <summary>
    /// The agency flag the new game starts with (plan 350): the default until the player picks another in the flag picker. <see cref="BootFlow"/> writes it into the game it creates.
    /// </summary>
    public string NewGameFlag { get; private set; } = Periapsis.Data.Scene.FlagCatalogue.DefaultUrl;

    /// <summary>The mode the new game is created in (plan 402): Sandbox until the player picks Science or Career.</summary>
    public string NewGameMode { get; private set; } = GameModeRules.Sandbox;

    /// <summary>A copy of the difficulty the new game is created with (Normal's values until the player changes the difficulty page); only stored for a mode with difficulty options.</summary>
    public GameDifficulty NewGameDifficulty => _difficulty.Clone();

    /// <summary>True while the difficulty page is shown.</summary>
    public bool DifficultyPageVisible => _difficultyPage.Visible;

    /// <summary>True while the New Game page is shown.</summary>
    public bool NewGamePageVisible => _newPage.Visible;

    /// <summary>The ids of the option rows the difficulty page lists for the mode (<see cref="DifficultyOption.Id"/>), as of the last time it opened.</summary>
    public IReadOnlyList<string> DifficultyRowIds => _rowIds;

    /// <summary>The preset the page shows as selected (Easy, Normal, Moderate, Hard or Custom).</summary>
    public string SelectedPreset => _difficulty.Preset;

    /// <summary>The line under the presets: says when the chosen preset's values are not known yet, empty otherwise.</summary>
    public string PresetNoteText => _presetNote.Text;

    /// <summary>The caption of the New Game page's main button ("Create and launch" for sandbox, "Next: difficulty options" for the modes with options).</summary>
    public string CreateButtonText => _createButton.Text;

    /// <summary>The words of the mode picker and difficulty page.</summary>
    public CareerTexts Texts => _texts;

    /// <summary>The mode card of <paramref name="mode"/> (the harness presses it).</summary>
    public Button ModeButton(string mode) => _modeButtons[mode];

    /// <summary>The description label of the mode card of <paramref name="mode"/>.</summary>
    public Label ModeDescriptionLabel(string mode) => _modeDescriptions[mode];

    /// <summary>The control of a difficulty option row (a slider or an On/Off row), or null when the page does not list it.</summary>
    public Control? RowControl(string optionId) => _rows.TryGetValue(optionId, out var row) ? row.Control : null;

    /// <summary>The preset buttons row of the difficulty page.</summary>
    public HBoxContainer PresetRow => _presetRow;

    /// <summary>The New Game page's flag button (shows the flag; pressing it opens the picker).</summary>
    public Button FlagButton => _flagButton;

    /// <summary>The flag picker while it is open, or null.</summary>
    public Ui.FlagPicker? FlagPickerOpen => _flagPicker;

    /// <summary>The caption of the Continue button.</summary>
    public string ContinueText => _continue.Text;

    /// <summary>True while Continue is clickable (some game has a save point).</summary>
    public bool CanContinue => !_continue.Disabled;

    public override void _Ready()
    {
        Theme = UiKit.BuildTheme();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // Plan 412: with the planet scene behind it (BootFlow's MenuScene) the menu draws no backdrop of its own.
        if (!TransparentBackdrop)
        {
            var back = new ColorRect { Color = new Color(0.01f, 0.01f, 0.03f), MouseFilter = MouseFilterEnum.Ignore };
            back.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(back);
        }
        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centre);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.MenuWidth), 0) };
        _column = column;
        GetViewport().SizeChanged += ApplyModsSize;
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 1.5f));
        var title = UiKit.Text("PERIAPSIS", UiTheme.FontTitle);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);
        var subtitle = UiKit.Text(Txt.Get("#PERI_menu_subtitle"),UiTheme.FontCaption, UiTheme.TextDim);
        subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(subtitle);
        column.AddChild(UiKit.HorizontalDivider());

        BuildMain();
        DataPending = _deferData;
        if (!DataPending)
            BuildNew();
        BuildLoad();
        BuildMods();
        BuildConfirm();
        if (!DataPending)
            BuildDifficulty();
        else
        {
            _newGameButton!.Disabled = true;
            _mainModsButton!.Disabled = true;
        }
        column.AddChild(_mainPage);
        column.AddChild(_newPage);
        column.AddChild(_loadPage);
        column.AddChild(_modsPage);
        column.AddChild(_confirmPage);
        column.AddChild(_difficultyPage);
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_message);
        centre.AddChild(UiKit.Panel(column, active: true));
        // Plan 2256: the loading spinner in the bottom-right corner, above the menu and taking no mouse input.
        _spinner = new LoadingSpinner(Txt.Get("#PERI_menu_loading"));
        _spinner.AnchorLeft = _spinner.AnchorRight = 1f;
        _spinner.AnchorTop = _spinner.AnchorBottom = 1f;
        _spinner.GrowHorizontal = GrowDirection.Begin;
        _spinner.GrowVertical = GrowDirection.Begin;
        _spinner.OffsetRight = _spinner.OffsetBottom = -UiTheme.PxI(UiTheme.Margin);
        AddChild(_spinner);
        ShowPage(_mainPage);
    }

    /// <summary>Shows a line under the pages (a failed load); <paramref name="error"/> colours it as one.</summary>
    public void ShowMessage(string text, bool error)
    {
        _message.Text = text;
        _message.AddThemeColorOverride("font_color", error ? UiTheme.Danger : UiTheme.TextDim);
    }

    /// <summary>Continue: enters the persistent save of the most recently played game that has one (what the button does).</summary>
    public void Continue()
    {
        if (FindContinue() is { } found)
            ResumeRequested?.Invoke(found.Slug, found.Point.Name);
    }

    /// <summary>Opens the Load page with the games listed.</summary>
    public void OpenLoad()
    {
        RefreshGameList();
        ClearList(_pointList);
        _listedPoints.Clear();
        _pointCaption.Text = "SAVE POINTS";
        ShowPage(_loadPage);
    }

    /// <summary>Selects a game in the Load page: lists its save points.</summary>
    public void SelectGame(string slug)
    {
        ClearList(_pointList);
        _listedPoints.Clear();
        _listedPictures.Clear();
        _selectedSlug = slug;
        var game = _folder.TryGetGame(slug);
        _pointCaption.Text = Txt.Get("#PERI_menu_save_points_of", game?.Info.Name ?? slug).ToUpperInvariant();
        var points = _folder.ListSavePoints(slug);
        if (points.Count == 0)
        {
            _pointList.AddChild(UiKit.Text(Txt.Get("#PERI_menu_no_save_yet"), UiTheme.FontBody, UiTheme.TextDim));
            var start = UiKit.ActionButton(Txt.Get("#PERI_menu_start_game"));
            start.Name = "StartUnsaved_" + slug;
            start.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
            start.Pressed += () => StartUnsavedRequested?.Invoke(slug);
            _pointList.AddChild(start);
        }
        // Plan 850: the rows are the shared SavePointList's (the pause menu's Load page uses it too).
        // Plan 2299: an invalid save is marked and cannot be pressed (see SavePointList.Fill).
        SavePointList.Fill(_pointList, _folder, slug, point => ResumeRequested?.Invoke(slug, point), _listedPoints, _listedPictures,
            point => _validity?.MissingFor(point.SfsPath, slug) ?? Array.Empty<string>());
    }

    /// <summary>Enters a save point (what clicking it in the list does).</summary>
    public void Load(string slug, string point) => ResumeRequested?.Invoke(slug, point);

    /// <summary>Plan 1449: opens a game that has no save point yet, at its space centre (what the Load page's Start this game does).</summary>
    public void StartUnsaved(string slug) => StartUnsavedRequested?.Invoke(slug);

    /// <summary>Sets the agency flag the new game starts with and shows it on the flag button.</summary>
    public void SetNewGameFlag(string url)
    {
        NewGameFlag = FlagLibrary.UrlOrDefault(url);
        _flagButton.Icon = FlagLibrary.PreviewTexture(NewGameFlag);
        _flagButton.Text = "";
        _flagButton.TooltipText = Txt.Get("#PERI_menu_change_flag");
        _flagButton.SetMeta("flagName", FlagLibrary.DisplayName(NewGameFlag));
    }

    /// <summary>Opens the flag picker over the menu (what the flag button does).</summary>
    public void OpenFlagPicker()
    {
        if (_flagPicker is not null)
            return;
        FlagLibrary.EnsureUserFolder();
        FlagLibrary.Rescan();
        var picker = new Ui.FlagPicker(Txt.Get("#PERI_menu_agency_flag"), NewGameFlag);
        picker.Chosen += url =>
        {
            SetNewGameFlag(url);
            CloseFlagPicker();
        };
        picker.Cancelled += CloseFlagPicker;
        _flagPicker = picker;
        AddChild(picker);
    }

    private void CloseFlagPicker()
    {
        if (_flagPicker is null)
            return;
        RemoveChild(_flagPicker);
        _flagPicker.QueueFree();
        _flagPicker = null;
    }

    /// <summary>Picks the mode of the new game (what pressing a mode card does); an unknown mode is ignored.</summary>
    public void SetNewGameMode(string mode)
    {
        if (GameModeRules.Canonical(mode) is not { } canonical || !_modeButtons.ContainsKey(canonical))
            return;
        NewGameMode = canonical;
        foreach (var (name, button) in _modeButtons)
            UiKit.SetButtonLook(button, name == canonical ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
        _createButton.Text = GameModeRules.HasDifficultyOptions(canonical) ? Txt.Get("#PERI_menu_next_difficulty") : Txt.Get("#PERI_menu_create_launch");
    }

    /// <summary>
    /// The New Game page's main button: a blank name is refused; a sandbox game is created as before; a science or career game goes on to the difficulty page first (the game is
    /// created from that page).
    /// </summary>
    public void Proceed(string name)
    {
        if (!GameModeRules.HasDifficultyOptions(NewGameMode))
        {
            CreateGame(name);
            return;
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowMessage(Txt.Get("#PERI_menu_name_required"), true);
            return;
        }
        _message.Text = "";
        OpenDifficulty();
    }

    /// <summary>Opens the difficulty page for the chosen mode: the preset row and the option rows (those the mode has) with the current values.</summary>
    public void OpenDifficulty()
    {
        BuildOptionRows();
        ShowPage(_difficultyPage);
    }

    /// <summary>Picks a preset (what pressing its button does): every option takes the preset's values; Custom keeps the values and only names them.</summary>
    public void SetPreset(string preset)
    {
        if (string.Equals(preset, DifficultyPresets.CustomName, StringComparison.OrdinalIgnoreCase))
            _difficulty.Preset = DifficultyPresets.CustomName;
        else if (DifficultyPresets.TryGet(preset, out var row))
            _difficulty = DifficultyPresets.Create(row.Name);
        else
            return;
        SyncRows();
    }

    /// <summary>Sets one option from the value the player reads (a percentage, hours, a number; a toggle 0 or 1), as moving its control does; the preset becomes Custom when the values no longer match it.</summary>
    public void SetOption(string optionId, double shown)
    {
        if (DifficultyOptions.Find(optionId) is not { } option)
            return;
        option.SetShown(_difficulty, shown);
        _difficulty.Preset = _difficulty.DetectedPreset();
        SyncRows();
    }

    /// <summary>Opens the New Game page.</summary>
    public void OpenNewGame()
    {
        _newName.Text = "";
        _difficulty = DifficultyPresets.Create(DifficultyPresets.NormalName);
        // Plan 2311 slice C: a new game starts from the mods' own defaults (the values the last game held are not carried over).
        (ExternalModules.Provider as IExternalModSettings)?.ResetSettings();
        SetNewGameMode(GameModeRules.Sandbox);
        SetNewGameFlag(Periapsis.Data.Scene.FlagCatalogue.DefaultUrl);
        _newGameMods = null;
        RefreshModsButton();
        ShowPage(_newPage);
        _newName.GrabFocus();
    }

    /// <summary>
    /// Confirms New Game with <paramref name="name"/> (blank is refused with a message). When a game of that name already exists (the shared
    /// <see cref="GameFolder.FindGameByName"/> rule) the menu asks before replacing it and raises <see cref="NewGameRequested"/> only on Overwrite.
    /// </summary>
    public void CreateGame(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowMessage(Txt.Get("#PERI_menu_name_required"), true);
            return;
        }
        name = name.Trim();
        if (_folder.FindGameByName(name) is { } existing)
        {
            var captured = name;
            Ask(Txt.Get("#PERI_menu_overwrite_q", existing.Info.Name), Txt.Get("#PERI_menu_overwrite"), _newPage, () => NewGameRequested?.Invoke(captured, true));
            return;
        }
        NewGameRequested?.Invoke(name, false);
    }

    /// <summary>The delete button of a game in the Load list: asks first, and raises <see cref="DeleteGameConfirmed"/> only on Delete.</summary>
    public void RequestDeleteGame(string slug)
    {
        var game = _folder.TryGetGame(slug);
        var points = _folder.ListSavePoints(slug).Count;
        var name = game?.Info.Name ?? slug;
        Ask(Txt.Get("#PERI_menu_delete_game_q", name, points.ToString()), Txt.Get("#PERI_menu_delete"), _loadPage, () => DeleteGameConfirmed?.Invoke(slug));
    }

    /// <summary>The confirm page's yes button (Delete or Overwrite): runs what was asked.</summary>
    public void ConfirmPending()
    {
        var action = _confirmed;
        if (action is null)
            return;
        _confirmed = null;
        action();
    }

    /// <summary>The confirm page's Cancel: nothing happens, the page it came from is shown again.</summary>
    public void CancelPending()
    {
        if (_confirmed is null)
            return;
        _confirmed = null;
        ShowPage(_confirmBack);
    }

    /// <summary>Lists the games again and returns to the Load page (after the flow deleted one).</summary>
    public void RefreshGames()
    {
        RefreshGameList();
        ClearList(_pointList);
        _listedPoints.Clear();
        _pointCaption.Text = "SAVE POINTS";
        ShowPage(_loadPage);
    }

    private void Ask(string question, string yesText, Control back, Action onYes)
    {
        _message.Text = "";
        _confirmText.Text = question;
        _confirmYes.Text = yesText;
        _confirmBack = back;
        _confirmed = onYes;
        ShowPage(_confirmPage);
    }

    private void BuildMain()
    {
        _mainPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _continue = MenuButton(Txt.Get("#PERI_menu_continue"), Continue);
        _mainPage.AddChild(_continue);
        _newGameButton = MenuButton(Txt.Get("#PERI_menu_new_game"), OpenNewGame);
        _mainPage.AddChild(_newGameButton);
        _mainPage.AddChild(MenuButton(Txt.Get("#PERI_menu_load_game"), OpenLoad));
        _mainModsButton = MenuButton(Txt.Get("#PERI_menu_mods"), () => OpenMods(false));
        _mainModsButton.Name = "MainMods";
        _mainPage.AddChild(_mainModsButton);
        SettingsButton = MenuButton(Txt.Get("#PERI_pause_settings"), () => SettingsRequested?.Invoke());
        SettingsButton.Name = "Settings";
        _mainPage.AddChild(SettingsButton);
        _mainPage.AddChild(MenuButton(Txt.Get("#PERI_menu_change_install"), () => ChangeInstallRequested?.Invoke()));
        _mainPage.AddChild(MenuButton(Txt.Get("#PERI_menu_exit"), () => ExitRequested?.Invoke()));
    }

    private void BuildNew()
    {
        _newPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _newPage.AddChild(UiKit.Section(Txt.Get("#PERI_menu_new_game_title")));
        _newName.PlaceholderText = Txt.Get("#PERI_menu_name_placeholder");
        _newName.TextSubmitted += Proceed;
        _newPage.AddChild(_newName);
        _flagButton = new Button
        {
            Name = "AgencyFlag",
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Left,
            Alignment = HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight + 22f)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FocusMode = FocusModeEnum.None,
            ClipText = true,
        };
        _flagButton.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontBody));
        _flagButton.Pressed += () =>
        {
            // Plan 409: whatever the click sound or the picker throws is shown and logged: a press that does nothing and says nothing is the worst way to fail.
            try
            {
                UiKit.Clicked?.Invoke();
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[Periapsis.Godot] click sound failed: {ex.Message}");
            }
            try
            {
                OpenFlagPicker();
            }
            catch (Exception ex)
            {
                GD.PushError($"[Periapsis.Godot] the flag picker failed to open: {ex}");
                ShowMessage(Txt.Get("#PERI_menu_flag_error", ex.Message), true);
            }
        };
        _newPage.AddChild(UiKit.FormRow(Txt.Get("#PERI_menu_agency_flag"), _flagButton));
        SetNewGameFlag(NewGameFlag);
        _newPage.AddChild(UiKit.FormRow(_texts.Get(CareerTexts.ModeCaptionKey).TrimEnd(':'), BuildModeCards()));
        _modsButton = MenuButton(Txt.Get("#PERI_menu_mods"), () => OpenMods(true));
        _modsButton.Name = "NewGameMods";
        _newPage.AddChild(UiKit.FormRow(Txt.Get("#PERI_menu_mods"), _modsButton));
        RefreshModsButton();
        _createButton = MenuButton(Txt.Get("#PERI_menu_create_launch"), () => Proceed(_newName.Text));
        _createButton.Name = "CreateGame";
        _newPage.AddChild(_createButton);
        _newPage.AddChild(MenuButton(Txt.Get("#PERI_menu_back"), () => ShowPage(_mainPage)));
        SetNewGameMode(GameModeRules.Sandbox);
    }

    /// <summary>The three mode cards side by side: a button with the mode's name and the install's description under it.</summary>
    private Control BuildModeCards()
    {
        var cards = new HBoxContainer { Name = "ModeCards", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cards.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        foreach (var mode in GameModeRules.Modes)
        {
            var card = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(UiTheme.Px(100f), 0) };
            card.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
            var captured = mode;
            var button = MenuButton(_texts.ModeName(mode), () => SetNewGameMode(captured));
            button.Name = "Mode_" + mode;
            _modeButtons[mode] = button;
            var description = UiKit.Text(_texts.ModeDescription(mode), UiTheme.FontCaption, UiTheme.TextDim);
            description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            description.Name = "ModeDescription_" + mode;
            description.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _modeDescriptions[mode] = description;
            card.AddChild(button);
            card.AddChild(description);
            cards.AddChild(card);
        }
        return cards;
    }

    private void BuildDifficulty()
    {
        _difficultyPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _difficultyPage.AddChild(UiKit.Section(_texts.Get(CareerTexts.DifficultyHeadingKey)));
        var names = new List<string>();
        foreach (var row in DifficultyPresets.Rows)
            names.Add(_texts.PresetName(row.Name));
        names.Add(_texts.PresetName(DifficultyPresets.CustomName));
        _presetRow = UiKit.Segmented(names, 1, index => SetPreset(index < DifficultyPresets.Rows.Count ? DifficultyPresets.Rows[index].Name : DifficultyPresets.CustomName));
        _presetRow.Name = "Presets";
        _presetRow.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _difficultyPage.AddChild(_presetRow);
        _presetNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _presetNote.Name = "PresetNote";
        _difficultyPage.AddChild(_presetNote);
        _optionList.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        _optionList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // Plan 409: the list is about 350 px tall, so the kit's 300 px step was nearly a page a notch: three option rows a notch.
        var scroll = UiKit.Scroll(_optionList, UiTheme.SettingsRowHeight * 3f);
        _difficultyScroll = scroll;
        scroll.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuListHeight * 1.6f));
        _difficultyPage.AddChild(scroll);
        var create = MenuButton(Txt.Get("#PERI_menu_create_launch"), () => CreateGame(_newName.Text));
        create.Name = "CreateGameWithDifficulty";
        _difficultyPage.AddChild(create);
        _difficultyPage.AddChild(MenuButton(Txt.Get("#PERI_menu_back"), () => ShowPage(_newPage)));
    }

    /// <summary>Lists the options the chosen mode has, in the original's three groups, each with a control showing the current value.</summary>
    private void BuildOptionRows()
    {
        ClearList(_optionList);
        _rows.Clear();
        _rowIds.Clear();
        DifficultyGroup? group = null;
        foreach (var option in DifficultyOptions.For(NewGameMode))
        {
            if (group != option.Group)
            {
                group = option.Group;
                _optionList.AddChild(UiKit.Section(_texts.GroupHeading(option.Group)));
            }
            var captured = option;
            Control control;
            Control rowBody;
            Label? value = null;
            if (option.Kind == DifficultyKind.Toggle)
            {
                var segmented = UiKit.Segmented(new[] { "On", "Off" }, option.Get(_difficulty) >= 0.5 ? 0 : 1, index => SetOption(captured.Id, index == 0 ? 1 : 0));
                segmented.Name = "Option_" + option.Id;
                control = segmented;
                rowBody = segmented;
            }
            else
            {
                var slider = UiKit.Slider(option.Shown(_difficulty), option.Min, option.Max, option.Step);
                slider.Name = "Option_" + option.Id;
                value = UiKit.Text(FormatShown(option, option.Shown(_difficulty)), UiTheme.FontBody);
                value.HorizontalAlignment = HorizontalAlignment.Right;
                value.CustomMinimumSize = new Vector2(UiTheme.Px(70f), 0);
                var box = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                box.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
                box.AddChild(slider);
                box.AddChild(value);
                slider.ValueChanged += v =>
                {
                    if (!_syncing)
                        SetOption(captured.Id, v);
                };
                control = slider;
                rowBody = box;
            }
            var formRow = OptionRow(_texts.OptionLabel(option), rowBody);
            formRow.TooltipText = EffectTooltip(option);
            formRow.Name = "Row_" + option.Id;
            _optionList.AddChild(formRow);
            _rows[option.Id] = new DifficultyRow(option, control, value);
            _rowIds.Add(option.Id);
        }
        // Plan 2311 slice C: the loaded mods' settings pages follow the game's own options, in the same list.
        if (ExternalModules.Provider is IExternalModSettings modSettings)
            ModSettingsPage.Build(_optionList, modSettings);
        SyncRows();
    }

    /// <summary>A difficulty row: the label in a column wide enough for the longest of the original's labels, the control after it.</summary>
    private static HBoxContainer OptionRow(string caption, Control control)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.SettingsRowHeight)) };
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 2f));
        var label = UiKit.Text(caption, UiTheme.FontBody);
        label.CustomMinimumSize = new Vector2(UiTheme.Px(300f), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        control.SizeFlagsHorizontal |= Control.SizeFlags.ExpandFill;
        row.AddChild(control);
        return row;
    }

    private static string EffectTooltip(DifficultyOption option) => option.Effect == DifficultyEffect.Active
        ? Txt.Get("#PERI_menu_takes_effect")
        : Txt.Get("#PERI_menu_stored_later");

    private static string FormatShown(DifficultyOption option, double shown) => option.Kind switch
    {
        DifficultyKind.Percent => shown.ToString("0", CultureInfo.InvariantCulture) + "%",
        DifficultyKind.Hours => shown.ToString("0.#", CultureInfo.InvariantCulture) + " h",
        _ => shown.ToString("N0", CultureInfo.InvariantCulture),
    };

    /// <summary>Moves every row's control and the preset buttons to the difficulty without raising a change.</summary>
    private void SyncRows()
    {
        _syncing = true;
        try
        {
            foreach (var row in _rows.Values)
            {
                var shown = row.Option.Shown(_difficulty);
                if (row.Control is HSlider slider)
                    slider.SetValueNoSignal(shown);
                else if (row.Control is HBoxContainer segmented)
                    UiKit.SetSegment(segmented, shown >= 0.5 ? 0 : 1);
                if (row.Value is { } label)
                    label.Text = FormatShown(row.Option, shown);
            }
            var preset = _difficulty.Preset;
            var index = DifficultyPresets.Rows.Count;
            for (var i = 0; i < DifficultyPresets.Rows.Count; i++)
            {
                if (string.Equals(DifficultyPresets.Rows[i].Name, preset, StringComparison.OrdinalIgnoreCase))
                    index = i;
            }
            UiKit.SetSegment(_presetRow, index);
            _presetNote.Text = DifficultyPresets.TryGet(preset, out var found) && !found.Known
                ? Txt.Get("#PERI_menu_preset_unknown")
                : "";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void BuildLoad()
    {
        _loadPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 2f));
        columns.AddChild(ListColumn(UiKit.Section(Txt.Get("#PERI_menu_games")), _gameList));
        columns.AddChild(ListColumn(_pointCaption, _pointList));
        _loadPage.AddChild(columns);
        _loadPage.AddChild(MenuButton(Txt.Get("#PERI_menu_back"), () => ShowPage(_mainPage)));
    }

    private void BuildConfirm()
    {
        _confirmPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _confirmPage.AddChild(UiKit.Section(Txt.Get("#PERI_menu_are_you_sure")));
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _confirmPage.AddChild(_confirmText);
        _confirmYes = MenuButton(Txt.Get("#PERI_menu_delete"), ConfirmPending);
        _confirmYes.AddThemeColorOverride("font_color", UiTheme.Danger);
        _confirmYes.AddThemeColorOverride("font_hover_color", UiTheme.Danger);
        _confirmPage.AddChild(_confirmYes);
        _confirmPage.AddChild(MenuButton(Txt.Get("#PERI_menu_cancel"), CancelPending));
    }

    private static Button MenuButton(string text, Action pressed)
    {
        var button = UiKit.ActionButton(text);
        button.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
        button.Pressed += pressed;
        return button;
    }

    private static VBoxContainer ListColumn(Label caption, VBoxContainer list)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        box.AddChild(caption);
        list.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var scroll = UiKit.Scroll(list);
        scroll.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuListHeight));
        box.AddChild(scroll);
        return box;
    }

    private void RefreshGameList()
    {
        ClearList(_gameList);
        _listedGames.Clear();
        var games = _folder.EnumerateGames();
        if (games.Count == 0)
            _gameList.AddChild(UiKit.Text(Txt.Get("#PERI_menu_no_games"),UiTheme.FontBody, UiTheme.TextDim));
        foreach (var game in games)
        {
            _listedGames.Add(game.Info.Name);
            var slug = game.Slug;
            var button = UiKit.ActionButton((_folder.HasSave(slug) ? game.Info.Name : game.Info.Name + " (no save yet)"), game.Info.Name);
            button.Alignment = HorizontalAlignment.Left;
            button.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
            button.Pressed += () => SelectGame(slug);
            // Plan 2299: a game with a save that holds a part the install does not hold is marked (the name's left edge); it is greyed when none of its saves can be loaded.
            var points = _folder.ListSavePoints(slug);
            var missingBy = points.Select(p => _validity?.MissingFor(p.SfsPath, slug) ?? Array.Empty<string>()).ToList();
            var missing = missingBy.SelectMany(m => m).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (missing.Count > 0)
            {
                SavePointList.AddMissingMark(button, missing);
                button.Disabled = points.Count > 0 && missingBy.All(m => m.Count > 0);
            }
            var delete = UiKit.ActionButton("x", Txt.Get("#PERI_menu_delete_game_tip"));
            delete.Name = "Delete_" + slug;
            delete.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
            delete.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.MenuButtonHeight), UiTheme.Px(UiTheme.MenuButtonHeight));
            delete.AddThemeColorOverride("font_color", UiTheme.Danger);
            delete.AddThemeColorOverride("font_hover_color", UiTheme.Danger);
            delete.Pressed += () => RequestDeleteGame(slug);
            var row = new HBoxContainer { Name = "Game_" + slug };
            row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
            row.AddChild(button);
            // plan 713: the mode tag is its own label, so a long name ends in an ellipsis and the tag stays whole.
            // Plan 724: it sits inside the name button's box at the right edge, in a column as wide for every row (the widest mode name), and the button keeps that column
            // free of text, so the tags line up and never leave the box.
            var tag = UiKit.Text(ModeTag(game.Info.Mode).Trim(), UiTheme.FontBody, UiTheme.TextDim);
            tag.Name = "ModeTag_" + slug;
            tag.HorizontalAlignment = HorizontalAlignment.Right;
            tag.VerticalAlignment = VerticalAlignment.Center;
            var tagWidth = ModeTagColumnWidth(tag);
            var gap = UiTheme.Px(UiTheme.Gap);
            tag.SetAnchorsPreset(LayoutPreset.RightWide);
            tag.OffsetRight = -gap;
            tag.OffsetLeft = -gap - tagWidth;
            button.AddChild(tag);
            foreach (var (state, look, hover) in new[]
                     {
                         ("normal", UiKit.ButtonLook.Idle, false), ("hover", UiKit.ButtonLook.Idle, true),
                         ("pressed", UiKit.ButtonLook.Active, false), ("disabled", UiKit.ButtonLook.Disabled, false),
                     })
            {
                var style = UiKit.ButtonStyle(look, hover);
                style.ContentMarginRight = tagWidth + gap * 2;
                if (missing.Count > 0)
                    style.ContentMarginLeft = UiTheme.Px(SavePointList.MarkInset); // Plan 2299: the warning mark sits in this margin
                button.AddThemeStyleboxOverride(state, style);
            }
            row.AddChild(delete);
            _gameList.AddChild(row);
        }
    }

    private void RefreshContinue()
    {
        var found = FindContinue();
        _continue.Disabled = found is null;
        _continue.Text = found is { } f ? Txt.Get("#PERI_menu_continue_with", f.Name, f.Point.Name) : Txt.Get("#PERI_menu_continue_none");
    }

    /// <summary>Plan 1741: the save Continue enters (the game's persistent save, never a quicksave or a named save).</summary>
    private (string Slug, string Name, SavePointEntry Point)? FindContinue()
    {
        // Plan 2299: an invalid game (a part the install does not hold) is passed over.
        if (_folder.FindResumePoint((game, point) => _validity is null || _validity.MissingFor(point.SfsPath, game.Slug).Count == 0) is { } found)
            return (found.Game.Slug, found.Game.Info.Name, found.Point);
        return null;
    }

    private void ShowPage(Control page)
    {
        _mainPage.Visible = page == _mainPage;
        _newPage.Visible = page == _newPage;
        _loadPage.Visible = page == _loadPage;
        _modsPage.Visible = page == _modsPage;
        _confirmPage.Visible = page == _confirmPage;
        _difficultyPage.Visible = page == _difficultyPage;
        ApplyModsSize();
        if (page == _mainPage)
        {
            RefreshContinue();
            RefreshMainModsButton();
        }
    }

    private static void ClearList(Control list)
    {
        foreach (var child in list.GetChildren())
        {
            list.RemoveChild(child);
            child.QueueFree();
        }
    }

    /// <summary>Plan 402: the mode beside a game's name in the list, nothing for a sandbox game.</summary>
    private static float ModeTagColumnWidth(Label sample)
    {
        var font = sample.GetThemeFont("font");
        var size = sample.GetThemeFontSize("font_size");
        var widest = 0f;
        foreach (var mode in new[] { "Sandbox", "Science", "Career" })
            widest = Math.Max(widest, (float)font.GetStringSize("[" + GameModeRules.DisplayName(mode) + "]", HorizontalAlignment.Left, -1, size).X);
        return widest + 2;
    }

    private static string ModeTag(string? mode) => "   [" + GameModeRules.DisplayName(mode) + "]";

}
