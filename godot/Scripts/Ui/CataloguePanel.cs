// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Data.Parts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// The vessel editor's part catalogue (plan 274, regridded in plan 317), in the kit's style: a vertical bar of category icons on the left (the install's glyphs, in the shared
/// fixed order of <see cref="PartCatalogueQuery"/>, the same rules the Unity head's panel runs), and beside it a search field and a grid of tiles, each a rendered picture of the part
/// (<see cref="PartPreviewRenderer"/>) over its display name, of the chosen category (or of the search) sorted by display name.
/// A click on a tile asks the editor to pick the part; a click on the panel's empty space is a drop of the part in hand (it deletes it). It lists and asks: placing is not its business.
/// </summary>
public sealed partial class CataloguePanel : Control
{
    private readonly IReadOnlyList<PartDefinition> _parts;
    private readonly Func<PartDefinition, string> _displayName;
    private readonly Func<PartDefinition, string?>? _costLine;
    private readonly PartPreviewRenderer? _previews;
    private readonly CategoryGlyphs? _glyphs;
    private readonly Dictionary<string, (Button Button, TextureRect Icon)> _iconButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _partButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextureRect> _tilePictures = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _categories = Array.Empty<string>();
    private string _category = "";
    private string _search = "";
    private GridContainer? _grid;
    private LineEdit? _searchField;
    private Label? _count;
    private PanelContainer? _panel;
    private readonly Func<PartAvailability?>? _availability;
    private Button? _showLockedButton;
    private bool _showLocked;
    private readonly HashSet<string> _lockedShown = new(StringComparer.Ordinal);
    private readonly HashSet<string> _sizes = new(StringComparer.Ordinal);
    private OptionButton? _sizeDropdown;
    private IReadOnlyList<PartSizeChip> _sizeChips = Array.Empty<PartSizeChip>();
    private OptionButton? _sortDropdown;
    private Button? _sortDirection;

    /// <summary>Plan 1230: the sort key the parts grid uses, kept for the session (the editor has no settings store); the default is the name, ascending.</summary>
    public static PartSortKey SessionSortKey { get; private set; } = PartSortKey.Name;

    /// <summary>Plan 1230: true when the grid is in descending order (kept for the session).</summary>
    public static bool SessionSortDescending { get; private set; }

    /// <summary>The sort control (the harness reads it).</summary>
    public OptionButton? SortDropdown => _sortDropdown;

    /// <summary>Plan 2074: the keys the dropdown lists now, in its item order (the engine keys only while engines are listed).</summary>
    public IReadOnlyList<PartSortKey> SortKeys => _sortKeys;

    private readonly List<PartSortKey> _sortKeys = new();

    /// <summary>Plan 2074: the keys that read an engine (thrust, vacuum Isp): offered only in the Engines category, or while a search shows engines.</summary>
    public static bool IsEngineSortKey(PartSortKey key) => key is PartSortKey.Thrust or PartSortKey.Isp;

    /// <summary>Sets the grid's order and lists it again once (the filtered list is sorted on this change, never per frame).</summary>
    public void SetSort(PartSortKey key, bool descending)
    {
        SessionSortKey = key;
        SessionSortDescending = descending;
        var index = _sortKeys.IndexOf(key);
        if (_sortDropdown is not null && index >= 0 && _sortDropdown.Selected != index)
            _sortDropdown.Select(index);
        if (_sortDirection is not null)
            UiKit.RefreshGlyph(_sortDirection);
        Rebuild();
    }

    /// <param name="parts">The parts to list (the catalogue's listed parts).</param>
    /// <param name="displayName">A part's display name (the localisation is the head's).</param>
    /// <param name="previews">Renders the tiles' pictures (null: the tiles show no picture).</param>
    /// <param name="glyphs">The category glyphs of the icon bar (null: the bar shows each category's initial).</param>
    /// <param name="availability">Plan 407: which parts the game lets the player use (null: all). In a science or career game the grid lists the researched parts and, behind the "Show locked" toggle, the rest greyed with a lock.</param>
    public CataloguePanel(IReadOnlyList<PartDefinition> parts, Func<PartDefinition, string> displayName, PartPreviewRenderer? previews = null, CategoryGlyphs? glyphs = null, Func<PartAvailability?>? availability = null, Func<PartDefinition, string?>? costLine = null)
    {
        _availability = availability;
        _parts = parts;
        _displayName = displayName;
        _costLine = costLine;
        _previews = previews;
        _glyphs = glyphs;
    }

    /// <summary>Raised with the part a click picked.</summary>
    public event Action<PartDefinition>? PartPicked;

    /// <summary>Plan 407: raised with a locked part and the line saying what unlocks it, when its greyed tile is clicked (the part is not picked).</summary>
    public event Action<PartDefinition, string>? LockedPartPressed;

    /// <summary>Raised when a click landed on the panel's empty space (a drop of the part in hand).</summary>
    public event Action? BackgroundPressed;

    /// <summary>A click on the panel's empty space (what a drop of the part in hand is); the harness presses it.</summary>
    public void PressBackground() => BackgroundPressed?.Invoke();

    /// <summary>The category shown now.</summary>
    public string Category => _category;

    /// <summary>The search text now.</summary>
    public string SearchText => _search;

    /// <summary>The categories that have parts, in the shared order (the icon bar).</summary>
    public IReadOnlyList<string> Categories => _categories;

    /// <summary>The names of the parts listed now, in order.</summary>
    public IReadOnlyList<string> ListedPartNames => _partButtons.Keys.ToList();

    /// <summary>The search field (the editor stops its keys while it has the keyboard).</summary>
    public LineEdit? SearchField => _searchField;

    private ScrollContainer? _iconScroll;

    /// <summary>Plan 397: scrolls the icon bar until the category's button is inside it, so a click at the button's place lands on it (the bar scrolls when the screen is too short for every category).</summary>
    public void ScrollCategoryIntoView(string category)
    {
        if (_iconScroll is { } scroll && CategoryButton(category) is { } button)
            scroll.EnsureControlVisible(button);
    }

    /// <summary>The icon-bar button of a category (the harness clicks it), or null.</summary>
    public Button? CategoryButton(string category) => _iconButtons.TryGetValue(category, out var entry) ? entry.Button : null;

    /// <summary>True when the category's icon-bar button shows an install glyph (not the initial).</summary>
    public bool CategoryHasGlyph(string category) => _iconButtons.TryGetValue(category, out var entry) && entry.Icon.Texture is not null;

    /// <summary>Plan 412: the size chips above the grid, in order (the install's bulkhead profiles).</summary>
    public IReadOnlyList<PartSizeChip> SizeChips => _sizeChips;

    /// <summary>Plan 412: the profile ids switched on now (empty: no size filter).</summary>
    public IReadOnlyCollection<string> SelectedSizes => _sizes;

    /// <summary>Plan 441: the size dropdown (item 0 is Txt.Get("#PERI_cat_all_sizes"), then one item per profile), or null without any.</summary>
    public OptionButton? SizeDropdown => _sizeDropdown;

    /// <summary>Plan 441: picks one size profile (or, with on false, back to all sizes); the grid follows.</summary>
    public void SetSizeSelected(string id, bool on)
    {
        if (_sizeDropdown is null)
            return;
        _sizes.Clear();
        if (on && _sizeChips.Any(c => c.Id == id))
            _sizes.Add(id);
        SyncSizeDropdown();
        Rebuild();
    }

    /// <summary>Plan 441: back to all sizes.</summary>
    public void ClearSizes()
    {
        _sizes.Clear();
        SyncSizeDropdown();
        Rebuild();
    }

    private void SyncSizeDropdown()
    {
        if (_sizeDropdown is null)
            return;
        var index = 0;
        for (var i = 0; i < _sizeChips.Count; i++)
            if (_sizes.Contains(_sizeChips[i].Id))
                index = i + 1;
        if (_sizeDropdown.Selected != index)
            _sizeDropdown.Select(index);
    }

    /// <summary>Plan 407: true while the grid also lists the parts that are not unlocked yet (greyed, with a lock).</summary>
    public bool ShowingLocked => _showLocked;

    /// <summary>Plan 407: the names of the greyed (locked) tiles in the grid shown now.</summary>
    public IReadOnlyCollection<string> LockedPartNames => _lockedShown;

    /// <summary>Plan 407: the "Show locked" toggle (visible only in a game that gates parts).</summary>
    public Button? ShowLockedButton => _showLockedButton;

    /// <summary>Plan 407: shows or hides the locked parts (what the toggle does).</summary>
    public void SetShowLocked(bool show)
    {
        _showLocked = show;
        if (_showLockedButton is not null && _showLockedButton.ButtonPressed != show)
            _showLockedButton.SetPressedNoSignal(show);
        Rebuild();
    }

    /// <summary>Plan 407: redraws the grid after what is researched may have changed (the editor calls it when it is entered), moving to a category that has parts when the one shown has none.</summary>
    public void RefreshAvailability()
    {
        if (_grid is null)
            return;
        if (_category != SubassembliesCategory && ShownIn(_category).Count == 0 && string.IsNullOrWhiteSpace(_search))
            _category = FirstCategoryWithParts();
        Rebuild();
        UpdateSubassembliesButton();
    }

    // ---- plan 751: subassemblies ---------------------------------------------------------------------------------------------

    /// <summary>The name of the category that lists the player's subassemblies (after the parts' categories in the icon bar).</summary>
    public const string SubassembliesCategory = "Subassemblies";

    /// <summary>The subassemblies of the game, read when the category is drawn (set by the editor; null lists none).</summary>
    public Func<IReadOnlyList<SubassemblyInfo>>? SubassemblySource { get; set; }

    /// <summary>The reason a subassembly cannot be attached now (a part that is not unlocked), as the line to show, or null (set by the editor). A file's own problem (a missing part) is always a reason.</summary>
    public Func<SubassemblyInfo, string?>? SubassemblyBlocked { get; set; }

    /// <summary>True when the cost belongs on a subassembly's tile (the game has funds).</summary>
    public Func<bool>? ShowSubassemblyCost { get; set; }

    /// <summary>Raised with the subassembly a click on its tile picked.</summary>
    public event Action<SubassemblyInfo>? SubassemblyPicked;

    /// <summary>Raised with a subassembly whose tile is greyed (a missing or locked part) and the line saying why, when the tile is clicked.</summary>
    public event Action<SubassemblyInfo, string>? BlockedSubassemblyPressed;

    /// <summary>Raised with the subassembly whose delete button was pressed (the editor asks before it deletes the file).</summary>
    public event Action<SubassemblyInfo>? SubassemblyDeleteRequested;

    private readonly Dictionary<string, Button> _subassemblyButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _subassemblyDeleteButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Stamp, Texture2D? Texture)> _subassemblyPictures = new(StringComparer.Ordinal);

    /// <summary>True while the grid lists subassemblies (their category is chosen).</summary>
    public bool InSubassemblies => _category == SubassembliesCategory;

    /// <summary>The names of the subassemblies listed now, in order.</summary>
    public IReadOnlyList<string> ListedSubassemblyNames => _subassemblyButtons.Keys.ToList();

    /// <summary>The names of the greyed subassembly tiles.</summary>
    public IReadOnlyCollection<string> BlockedSubassemblyNames => _subassembliesBlocked;

    private readonly HashSet<string> _subassembliesBlocked = new(StringComparer.Ordinal);

    /// <summary>The tile of a subassembly in the grid shown now (the harness presses it), or null.</summary>
    public Button? SubassemblyButton(string name) => _subassemblyButtons.GetValueOrDefault(name);

    /// <summary>The delete button of a subassembly tile, or null.</summary>
    public Button? SubassemblyDeleteButton(string name) => _subassemblyDeleteButtons.GetValueOrDefault(name);

    /// <summary>The picture a subassembly's tile shows now (null when it has none).</summary>
    public Texture2D? SubassemblyPicture(string name) => _subassemblyButtons.TryGetValue(name, out var button) && button.FindChild("Picture", true, false) is TextureRect rect ? rect.Texture : null;

    /// <summary>Picks a subassembly by name through its tile, as a click does. False when it is not in the grid shown now.</summary>
    public bool PickSubassembly(string name)
    {
        if (SubassemblyButton(name) is not { } button)
            return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    /// <summary>Reads the subassemblies again and redraws the grid when it shows them (after a save or a delete, in either building).</summary>
    public void RefreshSubassemblies()
    {
        if (_grid is not null && _category == SubassembliesCategory)
            Rebuild();
        UpdateSubassembliesButton();
    }

    /// <summary>True when the game has at least one subassembly (read from the folder at the last refresh): the category's button is drawn at full strength, dimmed when there are none.</summary>
    public bool SubassembliesEnabled { get; private set; }

    /// <summary>Reads the library and sets the category button's strength: the folder is read here, not when the editor was built, so a subassembly saved earlier (or in the other building) always counts.</summary>
    private void UpdateSubassembliesButton()
    {
        SubassembliesEnabled = (SubassemblySource?.Invoke()?.Count ?? 0) > 0;
        if (_iconButtons.TryGetValue(SubassembliesCategory, out var entry))
        {
            entry.Button.Disabled = false;
            entry.Button.Modulate = SubassembliesEnabled || _category == SubassembliesCategory ? UiTheme.NoModulate : new Color(1f, 1f, 1f, 0.5f);
        }
    }

    private IReadOnlyList<SubassemblyInfo> ShownSubassemblies()
    {
        var all = SubassemblySource?.Invoke() ?? Array.Empty<SubassemblyInfo>();
        if (string.IsNullOrWhiteSpace(_search))
            return all;
        var result = new List<SubassemblyInfo>();
        foreach (var info in all)
        {
            if (info.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) || info.Description.Contains(_search, StringComparison.OrdinalIgnoreCase))
                result.Add(info);
        }
        return result;
    }

    private void BuildSubassemblyGrid()
    {
        _subassemblyButtons.Clear();
        _subassemblyDeleteButtons.Clear();
        _subassembliesBlocked.Clear();
        var shown = ShownSubassemblies();
        foreach (var info in shown)
        {
            var tile = BuildSubassemblyTile(info);
            _subassemblyButtons[info.Name] = tile;
            _grid!.AddChild(tile);
        }
        foreach (var (name, entry) in _iconButtons)
        {
            var active = name == _category;
            UiKit.SetButtonLook(entry.Button, active ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
            entry.Icon.Modulate = active || entry.Icon.Texture is null ? UiTheme.NoModulate : new Color(1f, 1f, 1f, 0.7f);
            entry.Button.Modulate = UiTheme.NoModulate;
        }
        if (_showLockedButton is not null)
            _showLockedButton.Visible = false;
        if (_showHiddenButton is not null)
            _showHiddenButton.Visible = false;
        if (_count is not null)
        {
            var searching = !string.IsNullOrWhiteSpace(_search);
            _count.Text = shown.Count == 0
                ? (searching ? Txt.Get("#PERI_cat_no_subassembly_matches") : Txt.Get("#PERI_cat_no_subassemblies_yet_right_click_a_p"))
                : Txt.Get(shown.Count == 1 ? (searching ? "#PERI_cat_sub_one_match" : "#PERI_cat_sub_one") : (searching ? "#PERI_cat_sub_n_match" : "#PERI_cat_sub_n"), shown.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private Button BuildSubassemblyTile(SubassemblyInfo info)
    {
        var captionHeight = UiTheme.Px(UiTheme.FontCaption) * 2.6f;
        var blocked = info.Problem ?? SubassemblyBlocked?.Invoke(info);
        var label = UiKit.Text(info.Name, UiTheme.FontCaption);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.MaxLinesVisible = 2;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.CustomMinimumSize = new Vector2(0, captionHeight);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var line = Txt.Get(info.PartCount == 1 ? "#PERI_cat_sub_line_one" : "#PERI_cat_sub_line", info.PartCount.ToString(System.Globalization.CultureInfo.InvariantCulture), info.MassTonnes.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
            + (ShowSubassemblyCost?.Invoke() == true ? ", " + info.Cost.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "");
        var detail = UiKit.Text(line, UiTheme.FontCaption, UiTheme.TextDim);
        detail.HorizontalAlignment = HorizontalAlignment.Center;
        detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        detail.Name = "Detail";
        var picture = new TextureRect
        {
            Texture = SubassemblyPictureOf(info), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.EditorTilePreview), UiTheme.Px(UiTheme.EditorTilePreview)),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore, Name = "Picture",
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        };
        var stack = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        stack.AddThemeConstantOverride("separation", 0);
        stack.AddChild(picture);
        stack.AddChild(label);
        stack.AddChild(detail);
        stack.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, UiTheme.PxI(3));
        var button = new Button
        {
            Name = "Sub_" + info.Name,
            FocusMode = FocusModeEnum.None,
            ClipContents = true,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.EditorTileWidth), UiTheme.Px(UiTheme.EditorTilePreview) + captionHeight * 1.8f + UiTheme.Px(8)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = info.Name + (info.Description.Length > 0 ? "\n" + info.Description : "") + "\n" + line + (blocked is null ? "" : "\n" + blocked),
        };
        button.AddChild(stack);
        var picked = info;
        if (blocked is null)
            button.Pressed += () => SubassemblyPicked?.Invoke(picked);
        else
        {
            stack.Modulate = new Color(1f, 1f, 1f, 0.4f);
            _subassembliesBlocked.Add(info.Name);
            var reason = blocked;
            button.Pressed += () => BlockedSubassemblyPressed?.Invoke(picked, reason);
        }
        // A small delete button in the corner; it asks the editor, which asks the player.
        var delete = UiKit.ActionButton("x", Txt.Get("#PERI_cat_delete_this_subassembly_asks_first"));
        delete.Name = "Delete";
        delete.CustomMinimumSize = new Vector2(UiTheme.Px(22), UiTheme.Px(22));
        delete.AnchorLeft = 1f;
        delete.AnchorRight = 1f;
        delete.OffsetLeft = -UiTheme.Px(26);
        delete.OffsetRight = -UiTheme.Px(4);
        delete.OffsetTop = UiTheme.Px(4);
        delete.OffsetBottom = UiTheme.Px(26);
        delete.Pressed += () => SubassemblyDeleteRequested?.Invoke(picked);
        button.AddChild(delete);
        _subassemblyDeleteButtons[info.Name] = delete;
        // Plan 2293: a subassembly with a part the install does not hold is marked as a craft is (plan 2286): a warning icon at the tile's top-left,
        // its tooltip names the parts, and a press says why it cannot be placed. The tile is greyed as any blocked tile is.
        if (info.MissingParts is { Count: > 0 } missingParts)
        {
            var mark = UiKit.GlyphButton("MissingParts", Txt.Get("#PERI_pick_missing_tip", string.Join(", ", missingParts)), false,
                (icon, _, s, _) => UiKit.DrawWarning(icon, s, UiTheme.Loss));
            mark.CustomMinimumSize = new Vector2(UiTheme.Px(22), UiTheme.Px(22));
            mark.AnchorLeft = 0f;
            mark.AnchorRight = 0f;
            mark.OffsetLeft = UiTheme.Px(4);
            mark.OffsetRight = UiTheme.Px(26);
            mark.OffsetTop = UiTheme.Px(4);
            mark.OffsetBottom = UiTheme.Px(26);
            var reason = blocked ?? "";
            mark.Pressed += () => BlockedSubassemblyPressed?.Invoke(picked, reason);
            button.AddChild(mark);
        }
        return button;
    }

    private Texture2D? SubassemblyPictureOf(SubassemblyInfo info)
    {
        long stamp = 0;
        try
        {
            if (System.IO.File.Exists(info.PicturePath))
                stamp = System.IO.File.GetLastWriteTimeUtc(info.PicturePath).Ticks;
        }
        catch (System.IO.IOException)
        {
        }
        if (stamp == 0)
            return null;
        if (_subassemblyPictures.TryGetValue(info.PicturePath, out var cached) && cached.Stamp == stamp)
            return cached.Texture;
        var texture = ThumbnailCapture.Load(info.PicturePath);
        _subassemblyPictures[info.PicturePath] = (stamp, texture);
        return texture;
    }

    private IReadOnlyList<PartDefinition> ShownPool()
    {
        var availability = _availability?.Invoke();
        var hidden = _showHidden ? null : HiddenParts?.Invoke();
        var gate = availability is { Gated: true } && !_showLocked;
        if (!gate && (hidden is null || hidden.Count == 0))
            return _parts;
        var list = new List<PartDefinition>();
        foreach (var part in _parts)
            if ((!gate || availability!.IsAvailable(part)) && (hidden is null || !hidden.Contains(part.Name)))
                list.Add(part);
        return list;
    }

    // ---- plan 1452: the parts a game hides from its editor ----------------------------------------------------------------

    /// <summary>The names of the parts this game hides (read on every redraw; null or empty: none). A hidden part is not listed unless Txt.Get("#PERI_cat_show_hidden_parts") is on.</summary>
    public Func<IReadOnlySet<string>?>? HiddenParts { get; set; }

    /// <summary>Raised with a part and true when a right click asks to hide it from this game, false to show it again.</summary>
    public event Action<PartDefinition, bool>? HideRequested;

    private Button? _showHiddenButton;
    private bool _showHidden;

    /// <summary>The Txt.Get("#PERI_cat_show_hidden_parts") toggle (visible only while the game hides a part), or null before the panel is built.</summary>
    public Button? ShowHiddenButton => _showHiddenButton;

    /// <summary>True while the grid also lists the hidden parts, dimmed.</summary>
    public bool ShowingHidden => _showHidden;

    /// <summary>Switches the listing of hidden parts.</summary>
    public void SetShowHidden(bool show)
    {
        _showHidden = show;
        if (_showHiddenButton is not null && _showHiddenButton.ButtonPressed != show)
            _showHiddenButton.SetPressedNoSignal(show);
        if (_showHiddenButton is not null)
            UiKit.RefreshGlyph(_showHiddenButton);
        Rebuild();
    }

    /// <summary>The names of the tiles dimmed as hidden now (the harness reads it).</summary>
    public IReadOnlyList<string> HiddenTilesShown => _hiddenShown;

    private readonly List<string> _hiddenShown = new();

    /// <summary>What a right click on a part's tile does: asks to hide it, or to show it again when it is hidden now.</summary>
    public void ToggleHidden(PartDefinition part) => HideRequested?.Invoke(part, !(HiddenParts?.Invoke()?.Contains(part.Name) ?? false));

    private IReadOnlyList<PartDefinition> ShownIn(string category) => PartsOf(ShownPool(), category);

    // ---- plan 2158: part-list filters a mod added ----------------------------------------------------------------------------

    /// <summary>The key prefix of a mod filter's category (never a part category's name).</summary>
    public const string ModFilterPrefix = "mod:";

    private VBoxContainer? _iconBar;
    private readonly List<(string Category, string Title, HashSet<string> Parts)> _modFilters = new();

    /// <summary>The categories of the mod filters now in the icon bar, in order (the harness reads it).</summary>
    public IReadOnlyList<string> ModFilterCategories => _modFilters.Select(f => f.Category).ToList();

    /// <summary>The icon-bar button of a mod filter's category, or null.</summary>
    public Button? ModFilterButton(string category) => CategoryButton(category);

    /// <summary>
    /// Plan 2158: puts the filters the loaded mods added to the editor into the icon bar, between the part categories and the subassemblies: each is a button with
    /// the mod's picture and its name as the tooltip, and lists the parts the mod's own test accepted (a filter of Community Category Kit under the original's
    /// "Filter by function"). The ones from the last start go first; a filter shown when its list goes falls back to the first category.
    /// </summary>
    public void SetModFilters(IReadOnlyList<Periapsis.Sim.World.ExternalPartFilter> filters)
    {
        if (_iconBar is null)
            return;
        foreach (var (category, _, _) in _modFilters)
        {
            if (_iconButtons.Remove(category, out var old))
            {
                _iconBar.RemoveChild(old.Button);
                old.Button.QueueFree();
            }
        }
        var wasShown = _modFilters.Any(f => f.Category == _category) ? _category : null;
        _modFilters.Clear();
        _iconButtons.TryGetValue(SubassembliesCategory, out var subassemblies);
        foreach (var filter in filters)
        {
            var category = ModFilterPrefix + filter.Key;
            _modFilters.Add((category, filter.Title, new HashSet<string>(filter.Parts, StringComparer.Ordinal)));
            var button = BuildModFilterButton(category, filter);
            _iconBar.AddChild(button);
            if (subassemblies.Button is { } before)
                _iconBar.MoveChild(button, before.GetIndex());
        }
        if (wasShown is not null && !_modFilters.Any(f => f.Category == wasShown))
            _category = FirstCategoryWithParts();
        Rebuild();
    }

    private Button BuildModFilterButton(string category, Periapsis.Sim.World.ExternalPartFilter filter)
    {
        var size = UiTheme.Px(UiTheme.EditorIconButton);
        var button = new Button { Name = "Category_" + category, TooltipText = filter.Title, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(size, size) };
        var picture = ExternalGuiLayer.ToolbarTexture(filter.TextureName);
        var icon = new TextureRect
        {
            Texture = picture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore, Name = "Glyph",
        };
        icon.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, UiTheme.PxI(5));
        button.AddChild(icon);
        if (picture is null)
        {
            button.Text = filter.Title.Length > 0 ? filter.Title[..1] : "?";
            button.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontButton));
        }
        button.Pressed += () => SelectCategory(category);
        _iconButtons[category] = (button, icon);
        return button;
    }

    private bool IsModFilter(string category) => category.StartsWith(ModFilterPrefix, StringComparison.Ordinal);

    /// <summary>The parts of <paramref name="pool"/> in a category: a part category's, or the parts a mod filter lists (in the display-name order).</summary>
    private IReadOnlyList<PartDefinition> PartsOf(IEnumerable<PartDefinition> pool, string category)
    {
        if (IsModFilter(category))
        {
            foreach (var (name, _, parts) in _modFilters)
                if (name == category)
                    return PartCatalogueQuery.Sort(pool.Where(p => parts.Contains(p.Name)), _displayName);
            return Array.Empty<PartDefinition>();
        }
        return PartCatalogueQuery.Filter(pool, _displayName, null, category);
    }

    /// <summary>The name a category goes by in the count line: a mod filter's title, else the category.</summary>
    private string CategoryLabel(string category)
    {
        foreach (var (name, title, _) in _modFilters)
            if (name == category)
                return title;
        return category;
    }

    private string FirstCategoryWithParts()
    {
        foreach (var category in _categories)
            if (ShownIn(category).Count > 0)
                return category;
        return _categories.Count > 0 ? _categories[0] : "";
    }

    /// <summary>The picture a part's tile shows now (null while the tile has none yet, or when the part is not listed).</summary>
    public Texture2D? TilePicture(string partName) => _tilePictures.TryGetValue(partName, out var rect) ? rect.Texture : null;

    /// <summary>The columns of the tile grid.</summary>
    public int TileColumns => _grid?.Columns ?? 0;

    public override void _Ready()
    {
        Theme = UiKit.BuildTheme();
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (_previews is not null)
            _previews.Ready += OnPreviewReady;

        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        column.AddChild(UiKit.Text(Txt.Get("#PERI_ed_parts"), UiTheme.FontHeading));
        _searchField = new LineEdit { PlaceholderText = Txt.Get("#PERI_cat_search"), ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _searchField.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontBody));
        _searchField.TextChanged += text =>
        {
            _search = text;
            Rebuild();
        };
        column.AddChild(_searchField);
        // Plan 407: in a science or career game the grid lists only what is unlocked; this toggle adds the rest, greyed with a lock.
        _showLockedButton = UiKit.ActionButton(Txt.Get("#PERI_cat_show_locked_parts"), Txt.Get("#PERI_cat_also_list_the_parts_that_are_not_unl"));
        _showLockedButton.Name = "ShowLocked";
        _showLockedButton.ToggleMode = true;
        _showLockedButton.Toggled += on => SetShowLocked(on);
        column.AddChild(_showLockedButton);
        // Plan 1452: a game can hide single parts from its editor (right click on a tile); this toggle lists them again, dimmed, so a right click shows one.
        // Plan 1479: an eye icon at the end of the sort row (a full-width text button took the list's height); crossed out while hidden parts are not listed.
        _showHiddenButton = UiKit.GlyphButton("ShowHidden", Txt.Get("#PERI_cat_show_hidden_parts") + ": " + Txt.Get("#PERI_cat_also_list_the_parts_this_game_hides"), true,
            (icon, button, s, tint) => UiKit.DrawEye(icon, s, tint, button.ButtonPressed));
        _showHiddenButton.Toggled += on => SetShowHidden(on);
        // Plan 412: a row of size chips (the parts' bulkhead profiles); any number on, combined with the category and the search.
        _sizeChips = PartSizeRules.ChipsFor(_parts);
        // Plan 1230: the sort control sits in one row with the size filter: the key (name, mass, cost, size) and an ascending/descending toggle.
        var filterRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        filterRow.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        column.AddChild(filterRow);
        if (_sizeChips.Count > 0)
        {
            // Plan 441: one dropdown showing the active size filter, instead of a row of chips.
            _sizeDropdown = new OptionButton { Name = "SizeFilter", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, TooltipText = Txt.Get("#PERI_l4_cat_tip_size") };
            _sizeDropdown.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
            _sizeDropdown.AddItem(Txt.Get("#PERI_cat_all_sizes"));
            foreach (var chip in _sizeChips)
                _sizeDropdown.AddItem(chip.Label + " (" + chip.Count + ")");
            _sizeDropdown.Select(0);
            _sizeDropdown.ItemSelected += index =>
            {
                UiKit.Clicked?.Invoke();
                _sizes.Clear();
                if (index > 0 && index <= _sizeChips.Count)
                    _sizes.Add(_sizeChips[(int)index - 1].Id);
                Rebuild();
            };
            filterRow.AddChild(_sizeDropdown);
        }
        _sortDropdown = new OptionButton { Name = "SortBy", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, TooltipText = Txt.Get("#PERI_cat_sort_tip") };
        _sortDropdown.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontCaption));
        // Plan 2074: the engine keys are listed only when a rebuild finds engines (ReconcileSortKeys); the category is not chosen yet here.
        ReconcileSortKeys(false);
        _sortDropdown.ItemSelected += index =>
        {
            UiKit.Clicked?.Invoke();
            if (index >= 0 && index < _sortKeys.Count)
                SetSort(_sortKeys[(int)index], SessionSortDescending);
        };
        filterRow.AddChild(_sortDropdown);
        // Plan 1479: the direction is an arrow (up: ascending, down: descending), not the words Asc and Desc.
        _sortDirection = UiKit.GlyphButton("SortDirection", Txt.Get("#PERI_cat_switch_between_ascending_and_descend"), false,
            (icon, _, s, tint) => UiKit.DrawArrow(icon, s, UiTheme.Text, !SessionSortDescending));
        _sortDirection.Pressed += () => SetSort(SessionSortKey, !SessionSortDescending);
        filterRow.AddChild(_sortDirection);
        filterRow.AddChild(_showHiddenButton);
        column.AddChild(UiKit.HorizontalDivider());

        _grid = new GridContainer { Columns = UiTheme.EditorTileColumns, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("h_separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        _grid.AddThemeConstantOverride("v_separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        var scroll = UiKit.Scroll(_grid);
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(scroll);
        _count = UiKit.Text("", UiTheme.FontCaption, UiTheme.TextDim);
        column.AddChild(_count);

        // The category icon bar on the left of everything else.
        _categories = PartCatalogueQuery.CategoriesWithParts(_parts);
        var iconBar = _iconBar = new VBoxContainer();
        iconBar.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        foreach (var category in _categories)
            iconBar.AddChild(BuildIconButton(category));
        // Plan 751: the player's subassemblies are one more category, after the parts' own (not in Categories, which lists the part categories).
        iconBar.AddChild(BuildIconButton(SubassembliesCategory));
        var iconScroll = UiKit.Scroll(iconBar);
        _iconScroll = iconScroll;
        iconScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        iconScroll.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.EditorIconButton) + UiTheme.Px(8), 0);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        row.AddChild(iconScroll);
        row.AddChild(new VSeparator());
        row.AddChild(column);

        _panel = UiKit.Panel(row, active: true);
        _panel.Name = "CataloguePanel";
        Periapsis.GodotHead.Ui.ModReservedHud.Add(_panel); // plan 2069: the parts list is a panel a mod window first shown, or moved, stays off
        _panel.MouseFilter = MouseFilterEnum.Stop;
        _panel.SetAnchorsPreset(LayoutPreset.LeftWide);
        _panel.OffsetLeft = UiTheme.Px(UiTheme.Margin);
        _panel.OffsetRight = UiTheme.Px(UiTheme.Margin + UiTheme.EditorCatalogueWidth);
        _panel.OffsetTop = UiTheme.Px(UiTheme.EditorCatalogueTop);
        _panel.OffsetBottom = -UiTheme.Px(UiTheme.Margin);
        // Plan 447: a stack dragged out of a slot and dropped on the part list is taken out of its container.
        _panel.SetDragForwarding(new Callable(),
            Callable.From<Vector2, Variant, bool>((_, data) => InventoryDrag.IsInventory(data) && InventoryDrag.Current?.RemoveFromSource is not null),
            Callable.From<Vector2, Variant>((_, data) =>
            {
                var remove = InventoryDrag.IsInventory(data) ? InventoryDrag.Current?.RemoveFromSource : null;
                InventoryDrag.Current = null;
                remove?.Invoke();
            }));
        _panel.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                BackgroundPressed?.Invoke();
        };
        AddChild(_panel);

        SelectCategory(FirstCategoryWithParts());
    }

    public override void _ExitTree()
    {
        if (_previews is not null)
            _previews.Ready -= OnPreviewReady;
    }

    /// <summary>True when a viewport point is over the panel.</summary>
    public bool ContainsPoint(Vector2 point) => _panel is not null && _panel.GetGlobalRect().HasPoint(point);

    /// <summary>The right edge of the panel in viewport pixels (the editor camera could centre the craft in what is left).</summary>
    public double RightEdge => _panel?.GetGlobalRect().End.X ?? 0.0;

    /// <summary>Shows a category's parts (clears the search).</summary>
    public void SelectCategory(string category)
    {
        _category = category;
        _search = "";
        if (_searchField is not null)
            _searchField.Text = "";
        Rebuild();
        UpdateSubassembliesButton();
    }

    /// <summary>Sets the search text (what typing in the field does).</summary>
    public void SetSearch(string text)
    {
        _search = text;
        if (_searchField is not null)
            _searchField.Text = text;
        Rebuild();
    }

    /// <summary>The tile of a part in the grid shown now (the harness presses it), or null when it is not listed.</summary>
    public Button? ButtonFor(string partName) => _partButtons.GetValueOrDefault(partName);

    /// <summary>Picks a part by name through its tile, as a click does. False when it is not in the grid shown now.</summary>
    public bool Pick(string partName)
    {
        if (ButtonFor(partName) is not { } button)
            return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    private Button BuildIconButton(string category)
    {
        var size = UiTheme.Px(UiTheme.EditorIconButton);
        var button = new Button { Name = "Category_" + category, TooltipText = category, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(size, size) };
        var glyph = _glyphs?.Get(category, true);
        var icon = new TextureRect
        {
            Texture = glyph, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore, Name = "Glyph",
        };
        icon.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, UiTheme.PxI(5));
        button.AddChild(icon);
        if (glyph is null)
        {
            button.Text = category.Length > 0 ? category[..1] : "?";
            button.AddThemeFontSizeOverride("font_size", UiTheme.PxI(UiTheme.FontButton));
        }
        var name = category;
        button.Pressed += () => SelectCategory(name);
        _iconButtons[category] = (button, icon);
        return button;
    }

    /// <summary>
    /// Plan 2074: lists the sort keys the grid offers now. The thrust and Isp keys are offered while engines are listed (the Engines category, or a search that finds
    /// one); a session key that is no longer offered falls back to name, the direction staying as it was.
    /// </summary>
    private void ReconcileSortKeys(bool enginesListed)
    {
        if (!enginesListed && IsEngineSortKey(SessionSortKey))
            SessionSortKey = PartSortKey.Name;
        _sortKeys.Clear();
        foreach (var key in Enum.GetValues<PartSortKey>())
        {
            if (enginesListed || !IsEngineSortKey(key))
                _sortKeys.Add(key);
        }
        if (_sortDropdown is null)
            return;
        _sortDropdown.Clear();
        foreach (var key in _sortKeys)
            _sortDropdown.AddItem(Txt.Get("#PERI_cat_sort_x", Txt.Get(SortKeyLabel(key))));
        _sortDropdown.Select(_sortKeys.IndexOf(SessionSortKey));
    }

    private static string SortKeyLabel(PartSortKey key) => key switch
    {
        PartSortKey.Mass => "#PERI_cat_key_mass",
        PartSortKey.Cost => "#PERI_cat_key_cost",
        PartSortKey.Size => "#PERI_cat_key_size",
        PartSortKey.Thrust => "#PERI_cat_key_thrust",
        PartSortKey.Isp => "#PERI_cat_key_isp",
        _ => "#PERI_cat_key_name",
    };

    private void Rebuild()
    {
        if (_grid is null)
            return;
        foreach (var child in _grid.GetChildren())
        {
            _grid.RemoveChild(child);
            child.QueueFree();
        }
        _partButtons.Clear();
        _tilePictures.Clear();
        if (_category == SubassembliesCategory)
        {
            BuildSubassemblyGrid();
            return;
        }
        _subassemblyButtons.Clear();
        _subassemblyDeleteButtons.Clear();
        _subassembliesBlocked.Clear();
        var searching = !string.IsNullOrWhiteSpace(_search);
        foreach (var (name, entry) in _iconButtons)
        {
            var active = name == _category && !searching;
            UiKit.SetButtonLook(entry.Button, active ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
            if (IsModFilter(name)) // plan 2158: the mod's own picture stays; only its strength follows the selection
                entry.Icon.Modulate = active ? UiTheme.NoModulate : new Color(1f, 1f, 1f, 0.7f);
            else if (_glyphs?.Get(name, true) is { } glyph)
            {
                entry.Icon.Texture = glyph;
                entry.Icon.Modulate = active ? UiTheme.NoModulate : new Color(1f, 1f, 1f, 0.7f);
            }
        }

        var availability = _availability?.Invoke();
        var gated = availability is { Gated: true };
        if (_showLockedButton is not null)
            _showLockedButton.Visible = gated;
        var hiddenNow = HiddenParts?.Invoke();
        if (_showHiddenButton is not null)
            _showHiddenButton.Visible = hiddenNow is { Count: > 0 };
        _hiddenShown.Clear();
        var pool = ShownPool();
        var shown = searching
            ? PartCatalogueQuery.Filter(pool, _displayName, _search)
            : PartsOf(pool, _category);
        // Plan 412: the size chips narrow whatever the category or the search found.
        // Plan 2074: the engine sort keys are offered where engines are listed: the Engines category, or a search that finds one.
        var enginesListed = searching
            ? shown.Any(p => PartInfoLines.EngineMaxThrustKn(p) is not null || PartInfoLines.EngineVacuumIsp(p) is not null)
            : string.Equals(_category, "Engine", StringComparison.Ordinal);
        ReconcileSortKeys(enginesListed);
        shown = PartSizeRules.Filter(shown, _sizes);
        if (SessionSortKey != PartSortKey.Name || SessionSortDescending)
            shown = PartCatalogueQuery.SortBy(shown, _displayName, SessionSortKey, SessionSortDescending);
        _lockedShown.Clear();
        foreach (var part in shown)
        {
            var partLock = gated ? availability!.LockOf(part) : null;
            var tile = BuildTile(part, partLock);
            _partButtons[part.Name] = tile;
            if (hiddenNow?.Contains(part.Name) == true)
            {
                _hiddenShown.Add(part.Name);
                tile.Modulate = new Color(1f, 1f, 1f, 0.4f);
            }
            if (partLock is not null)
                _lockedShown.Add(part.Name);
            _grid.AddChild(tile);
        }
        _previews?.Request(shown.Select(part => part.Name));
        // A category with nothing unlocked in it is dimmed in the bar.
        foreach (var (name, entry) in _iconButtons)
            entry.Button.Modulate = gated && ShownIn(name).Count == 0 ? new Color(1f, 1f, 1f, 0.4f) : UiTheme.NoModulate;
        // Plan 810: the loop above treats the Subassemblies category as a part category with no parts (dimmed in every game that gates parts); its strength is the library's.
        UpdateSubassembliesButton();
        if (_count is not null)
        {
            var hidden = gated && !_showLocked ? PartSizeRules.Filter(searching ? PartCatalogueQuery.Filter(_parts, _displayName, _search) : PartsOf(_parts, _category), _sizes).Count - shown.Count : 0;
            var one = shown.Count == 1;
            var n = shown.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _count.Text = (searching ? Txt.Get(one ? "#PERI_cat_n_match_one" : "#PERI_cat_n_match", n) : Txt.Get(one ? "#PERI_cat_n_in_one" : "#PERI_cat_n_in", n, CategoryLabel(_category)))
                + (_sizes.Count > 0 ? " " + Txt.Get("#PERI_cat_of_size", string.Join(", ", _sizes.Select(PartSizeRules.LabelOf))) : "")
                + (hidden > 0 ? " " + Txt.Get("#PERI_cat_hidden_locked", hidden.ToString(System.Globalization.CultureInfo.InvariantCulture)) : "");
        }
    }

    private Button BuildTile(PartDefinition part, PartLock? partLock = null)
    {
        var captionHeight = UiTheme.Px(UiTheme.FontCaption) * 2.6f;
        var label = UiKit.Text(_displayName(part), UiTheme.FontCaption);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        // Plan 327: the tile keeps its size; a long name wraps to two lines and then ends in an ellipsis (the full name is the tooltip).
        label.MaxLinesVisible = 2;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.CustomMinimumSize = new Vector2(0, captionHeight);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var picture = new TextureRect
        {
            Texture = _previews?.Get(part.Name), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.EditorTilePreview), UiTheme.Px(UiTheme.EditorTilePreview)),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore, Name = "Preview",
        };
        var stack = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        stack.AddThemeConstantOverride("separation", 0);
        stack.AddChild(picture);
        stack.AddChild(label);
        stack.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, UiTheme.PxI(3));
        var notes = new List<PartInfoCardView.Note>();
        var button = new PartTile
        {
            Name = part.Name,
            FocusMode = FocusModeEnum.None,
            ClipContents = true,
            CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.EditorTileWidth), UiTheme.Px(UiTheme.EditorTilePreview) + captionHeight + UiTheme.Px(8)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        // Plan 554: the tooltip is the part's info (mass, size, crash tolerance, temperature limits, modules); the lock words follow the title.
        // Plan 1471: drawn as a card (title, mod, rows, notes); TooltipText keeps the same facts as plain text, which is what makes the engine ask for the card.
        var card = PartInfoLines.Card(part, _displayName(part), _costLine?.Invoke(part), Description?.Invoke(part));
        if (partLock?.Words is { Length: > 0 } lockWords)
            notes.Add(new PartInfoCardView.Note(lockWords, UiTheme.Warning));
        button.AddChild(stack);
        // Plan 486: a part an accepted contract asks to test is a green tile, and its tooltip names the contract.
        if (partLock is null && ContractTest?.Invoke(part) is { Length: > 0 } testLabel)
        {
            UiKit.SetButtonLook(button, UiKit.ButtonLook.Test);
            button.AddThemeStyleboxOverride("pressed", UiKit.ButtonStyle(UiKit.ButtonLook.Test, hover: true));
            notes.Add(new PartInfoCardView.Note(testLabel, UiTheme.Good));
            button.SetMeta("contractTest", testLabel);
        }
        var picked = part;
        if (partLock is null)
        {
            button.Pressed += () => PartPicked?.Invoke(picked);
            // Plan 447 (inventory step 4): a part that can be stored is dragged from its tile onto a slot of a part window; any other tile gives no drag.
            button.SetDragForwarding(Callable.From<Vector2, Variant>(_ => BeginItemDrag(button, picked)), new Callable(), new Callable());
        }
        else
        {
            // Plan 407: a locked part is greyed with a lock, shows what unlocks it, and cannot be picked.
            stack.Modulate = new Color(1f, 1f, 1f, 0.4f);
            var glyph = new LockGlyph { Name = "Lock", MouseFilter = MouseFilterEnum.Ignore };
            glyph.AnchorLeft = 1f;
            glyph.AnchorRight = 1f;
            glyph.OffsetLeft = -UiTheme.Px(22);
            glyph.OffsetRight = -UiTheme.Px(5);
            glyph.OffsetTop = UiTheme.Px(5);
            glyph.OffsetBottom = UiTheme.Px(25);
            button.AddChild(glyph);
            var words = partLock.Words;
            button.Pressed += () => LockedPartPressed?.Invoke(picked, words);
        }
        // Plan 1452: a right click hides the part from this game's editor (or shows it again).
        notes.Add(new PartInfoCardView.Note(Txt.Get("#PERI_pi_hint_hide")));
        button.TooltipText = PartInfoCardView.PlainText(card, notes);
        button.TooltipCard = () => PartInfoCardView.Build(card, notes);
        button.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
            {
                ToggleHidden(picked);
                button.AcceptEvent();
            }
        };
        _tilePictures[part.Name] = picture;
        return button;
    }

    /// <summary>Plan 1517: a part's localised description for the tile's hover card (set by the editor); null or unset shows none.</summary>
    public Func<PartDefinition, string?>? Description { get; set; }

    /// <summary>Plan 486: the label ("Test for #7") of a part an accepted contract asks to test, or null; set by the editor.</summary>
    public Func<PartDefinition, string?>? ContractTest { get; set; }

    private string _marksShown = "";

    /// <summary>Plan 486: redraws the grid when a contract was accepted, finished or cancelled since the tiles were made (their green marks change); cheap when nothing did.</summary>
    public void RefreshContractMarks()
    {
        if (ContractTest is null || _grid is null)
            return;
        var signature = string.Join("|", _parts.Where(p => _partButtons.ContainsKey(p.Name)).Select(p => ContractTest(p) ?? ""));
        if (signature == _marksShown)
            return;
        _marksShown = signature;
        Rebuild();
    }

    /// <summary>Plan 447: true for a part a slot can hold (set by the editor); only such a tile starts an inventory drag.</summary>
    public Func<PartDefinition, bool>? IsStorableItem { get; set; }

    /// <summary>Plan 554: the hover text of a tile: the part's info lines (<see cref="PartInfoLines"/>), the lock words after the title, the funds line in place of the plain cost.</summary>
    /// <summary>Plan 1471: a part tile whose hover is the part's info card (<see cref="PartInfoCardView"/>) in place of the engine's plain text tooltip.</summary>
    private sealed partial class PartTile : Button
    {
        public Func<Control>? TooltipCard { get; set; }

        public override GodotObject _MakeCustomTooltip(string forText) => TooltipCard?.Invoke() ?? new Control();
    }

    private Variant BeginItemDrag(Control tile, PartDefinition part)
    {
        if (IsStorableItem?.Invoke(part) != true)
            return default;
        InventoryDrag.Current = new InventoryDrag.Payload(null, -1, part.Name, _displayName(part), null);
        if (tile.GetViewport()?.GuiIsDragging() == true)
            tile.SetDragPreview(InventoryDrag.Preview(_displayName(part)));
        return InventoryDrag.Tag;
    }

    /// <summary>A small padlock, drawn so no font has to carry it (plan 407).</summary>
    private sealed partial class LockGlyph : Control
    {
        public override void _Draw()
        {
            var w = Size.X;
            var h = Size.Y;
            var color = UiTheme.Warning;
            DrawRect(new Rect2(0, h * 0.42f, w, h * 0.58f), color);
            DrawArc(new Vector2(w * 0.5f, h * 0.42f), w * 0.30f, Mathf.Pi, Mathf.Pi * 2f, 12, color, Mathf.Max(2f, w * 0.13f), true);
        }
    }

    private void OnPreviewReady(string partName)
    {
        if (_tilePictures.TryGetValue(partName, out var rect))
            rect.Texture = _previews?.Get(partName);
    }
}
