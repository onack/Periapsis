// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Sim.Presentation;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// The craft picker (plan 273): a modal window listing the craft of one building (the game's own, then the install's, in the shared
/// <see cref="CraftList"/> order). A click on an entry asks the hub to launch it; Cancel (or Escape) closes the window. The Godot counterpart of the Unity
/// <c>CraftPickerUI</c>, in the kit style. It lists and asks: reading the files and the launch are the caller's.
/// </summary>
public sealed partial class CraftPicker : Control
{
    private readonly string _title;
    private readonly string _siteLine;
    private readonly List<CraftListEntry> _entries;
    private readonly IReadOnlyList<(SpawnSite Site, string Label)> _sites;
    private OptionButton? _siteChoice;
    private readonly List<string> _names = new();
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.OrdinalIgnoreCase);
    private ScrollContainer? _scroll;
    private readonly Dictionary<CraftSource, Button> _tabButtons = new();
    private readonly Dictionary<CraftSource, List<Button>> _tabEntries = new();
    private readonly Dictionary<CraftSource, Label> _tabEmpty = new();

    /// <param name="title">The window's title (the site the pick launches at).</param>
    /// <param name="siteLine">A line under the title (what a pick replaces).</param>
    /// <param name="entries">The craft to offer, in list order.</param>
    /// <param name="sites">
    /// Plan 346: the launch sites the building offers (the first is the one clicked); more than one shows a "Launch site" choice, and
    /// <see cref="SelectedSite"/> is what a pick launches at. Null or one entry: no choice is shown.
    /// </param>
    public CraftPicker(string title, string siteLine, IReadOnlyList<CraftListEntry> entries, IReadOnlyList<(SpawnSite Site, string Label)>? sites = null)
    {
        _title = title;
        _siteLine = siteLine;
        _entries = new List<CraftListEntry>(entries);
        _sites = sites ?? Array.Empty<(SpawnSite, string)>();
    }

    /// <summary>The launch site chosen in the window (the first offered until the player picks another).</summary>
    public SpawnSite SelectedSite =>
        _siteChoice is { } choice && choice.Selected >= 0 && choice.Selected < _sites.Count ? _sites[choice.Selected].Site : _sites.Count > 0 ? _sites[0].Site : SpawnSite.Pad;

    /// <summary>The launch site choice control (the harness sets it), or null when the building offers one site.</summary>
    public OptionButton? SiteChoice => _siteChoice;

    /// <summary>Chooses a launch site by identity; false when it is not offered.</summary>
    public bool SelectSite(SpawnSite site)
    {
        for (var i = 0; i < _sites.Count; i++)
        {
            if (_sites[i].Site != site)
                continue;
            _siteChoice?.Select(i);
            return true;
        }
        return false;
    }

    /// <summary>Raised with the craft the player picked.</summary>
    public event Action<CraftListEntry>? Chosen;

    /// <summary>Raised when the player closed the window without picking.</summary>
    public event Action? Cancelled;

    /// <summary>The window's title.</summary>
    public string Title => _title;

    /// <summary>The names of the craft listed, in order (the harness reads them).</summary>
    public IReadOnlyList<string> ListedNames => _names;

    public override void _Ready()
    {
        Theme = UiKit.BuildTheme();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // The dim swallows every click, so nothing behind the window (the hub's facilities) hears one.
        var dim = new ColorRect { Color = UiTheme.ModalDim, MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centre);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.PickerWidth), 0) };
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        column.AddChild(UiKit.Text(_title, UiTheme.FontHeading));
        var site = UiKit.Text(_siteLine, UiTheme.FontCaption, UiTheme.TextDim);
        site.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(site);
        if (_sites.Count > 1)
        {
            var siteRow = new HBoxContainer();
            siteRow.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
            var siteLabel = UiKit.Text(Txt.Get("#PERI_cp_launch_site"), UiTheme.FontBody, UiTheme.TextDim);
            siteLabel.VerticalAlignment = VerticalAlignment.Center;
            siteRow.AddChild(siteLabel);
            _siteChoice = new OptionButton { Name = "LaunchSite", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
            foreach (var (_, label) in _sites)
                _siteChoice.AddItem(label);
            _siteChoice.Select(0);
            siteRow.AddChild(_siteChoice);
            column.AddChild(siteRow);
        }
        column.AddChild(UiKit.HorizontalDivider());

        // Plan 327: two tabs instead of one long list: "Own" (the game's craft for this building) and "Stock" (the install's).
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        foreach (var (source, caption, shown) in new[] { (CraftSource.Game, "Own", Txt.Get("#PERI_cp_own")), (CraftSource.Install, "Stock", Txt.Get("#PERI_pi_origin_stock")) })
        {
            var tab = UiKit.ActionButton(shown);
            tab.Name = caption + "Tab";
            tab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tab.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
            var captured = source;
            tab.Pressed += () => SelectTab(captured);
            _tabButtons[source] = tab;
            _tabEntries[source] = new List<Button>();
            tabs.AddChild(tab);
        }
        column.AddChild(tabs);

        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        foreach (var (source, text) in new[]
        {
            (CraftSource.Game, Txt.Get("#PERI_cp_no_own")),
            (CraftSource.Install, Txt.Get("#PERI_cp_no_stock")),
        })
        {
            var empty = UiKit.Text(text, UiTheme.FontBody, UiTheme.TextDim);
            empty.Name = source == CraftSource.Game ? "NoCraft" : "NoStockCraft";
            _tabEmpty[source] = empty;
            list.AddChild(empty);
        }
        foreach (var entry in _entries)
        {
            _names.Add(entry.Name);
            var button = EntryButton(entry);
            _buttons[entry.Name] = button;
            _tabEntries[entry.Source].Add(button);
            list.AddChild(button);
        }
        var scroll = UiKit.Scroll(list);
        _scroll = scroll;
        scroll.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.PickerListHeight));
        column.AddChild(scroll);

        var cancel = UiKit.ActionButton(Txt.Get("#PERI_menu_cancel"));
        cancel.Name = "Cancel";
        cancel.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
        cancel.Pressed += Cancel;
        column.AddChild(cancel);
        centre.AddChild(UiKit.Panel(column, active: true));
        // The picker opens on the player's own craft, or on the stock ones when there are none.
        SelectTab(_tabEntries[CraftSource.Game].Count > 0 || _tabEntries[CraftSource.Install].Count == 0 ? CraftSource.Game : CraftSource.Install);
        Fit();
        GetViewport().SizeChanged += Fit;
    }

    public override void _ExitTree() => GetViewport().SizeChanged -= Fit;

    /// <summary>Keeps the list inside the visible area (a larger UI scale makes the visible area smaller).</summary>
    private void Fit()
    {
        if (_scroll is null)
            return;
        var visible = GetViewport().GetVisibleRect().Size;
        _scroll.CustomMinimumSize = new Vector2(0, Mathf.Min(UiTheme.Px(UiTheme.PickerListHeight), Mathf.Max(100f, visible.Y - UiTheme.Px(UiTheme.PickerChrome))));
    }

    /// <summary>The tab shown now: <see cref="CraftSource.Game"/> is "Own", <see cref="CraftSource.Install"/> is "Stock".</summary>
    public CraftSource Tab { get; private set; } = CraftSource.Game;

    /// <summary>The tab button of a source (the harness clicks it).</summary>
    public Button TabButton(CraftSource source) => _tabButtons[source];

    /// <summary>The names of the craft the shown tab lists.</summary>
    public IReadOnlyList<string> VisibleNames
    {
        get
        {
            var visible = new List<string>();
            foreach (var entry in _entries)
                if (entry.Source == Tab)
                    visible.Add(entry.Name);
            return visible;
        }
    }

    /// <summary>Shows one tab's craft (what a click on its tab does).</summary>
    public void SelectTab(CraftSource source)
    {
        Tab = source;
        LoadPictures(source);
        foreach (var (key, buttons) in _tabEntries)
        {
            foreach (var button in buttons)
                button.Visible = key == source;
            _tabEmpty[key].Visible = key == source && buttons.Count == 0;
            UiKit.SetButtonLook(_tabButtons[key], key == source ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
        }
    }

    /// <summary>The size of a craft's picture in the list, in layout pixels (plan 649, doubled by plan 731; 16:9).</summary>
    public const float ThumbnailWidth = 192f;

    /// <summary>See <see cref="ThumbnailWidth"/>.</summary>
    public const float ThumbnailHeight = 108f;

    private readonly Dictionary<string, (CraftListEntry Entry, TextureRect Picture)> _pictures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of the craft whose picture is shown in the list now (the harness reads it).</summary>
    public IReadOnlyList<string> NamesWithPicture
    {
        get
        {
            var names = new List<string>();
            foreach (var (name, (_, picture)) in _pictures)
                if (picture.Texture is not null)
                    names.Add(name);
            return names;
        }
    }

    private void LoadPictures(CraftSource source)
    {
        foreach (var (entry, picture) in _pictures.Values)
            if (entry.Source == source && picture.Texture is null)
                picture.Texture = ThumbnailCapture.Load(entry.ThumbnailPath);
    }

    /// <summary>Picks a craft by name (what a click on its entry does). False when no craft of that name is listed.</summary>
    public bool Pick(string name)
    {
        foreach (var entry in _entries)
        {
            if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                Chosen?.Invoke(entry);
                return true;
            }
        }
        return false;
    }

    /// <summary>Raised after a craft was deleted from disk.</summary>
    public event Action<CraftListEntry>? Deleted;

    /// <summary>The confirm dialog of a pending delete (the harness answers it), or null.</summary>
    public ConfirmDialog? DeleteDialog { get; private set; }

    /// <summary>The trash button of a craft (the harness clicks it), or null for a stock craft.</summary>
    public Button? TrashFor(string name) => _buttons.GetValueOrDefault(name)?.GetNodeOrNull<Button>("Row/Delete");

    /// <summary>Asks whether to delete a craft (the trash icon); a yes deletes the file and its picture and drops the entry.</summary>
    public void AskDelete(CraftListEntry entry)
    {
        if (!CraftDeletion.CanDelete(entry) || DeleteDialog is not null)
            return;
        var dialog = new ConfirmDialog(Txt.Get("#PERI_pick_delete_title"), Txt.Get("#PERI_pick_delete_q", entry.Name), Txt.Get("#PERI_menu_delete"));
        DeleteDialog = dialog;
        dialog.Confirmed += () =>
        {
            CloseDeleteDialog();
            if (CraftDeletion.Delete(entry))
                RemoveEntry(entry);
        };
        dialog.Cancelled += CloseDeleteDialog;
        AddChild(dialog);
    }

    private void CloseDeleteDialog()
    {
        DeleteDialog?.QueueFree();
        DeleteDialog = null;
    }

    private void RemoveEntry(CraftListEntry entry)
    {
        _entries.Remove(entry);
        _names.Remove(entry.Name);
        if (_buttons.Remove(entry.Name, out var button))
        {
            _tabEntries[entry.Source].Remove(button);
            button.QueueFree();
        }
        _pictures.Remove(entry.Name);
        SelectTab(Tab);
        Deleted?.Invoke(entry);
    }

    /// <summary>The entry button of a craft (the harness clicks it), or null.</summary>
    public Button? ButtonFor(string name) => _buttons.GetValueOrDefault(name);

    /// <summary>Closes the window without a pick (the Cancel button).</summary>
    public void Cancel() => Cancelled?.Invoke();

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && DeleteDialog is null)
        {
            GetViewport().SetInputAsHandled();
            Cancel();
        }
    }

    private Button EntryButton(CraftListEntry entry)
    {
        var button = new Button
        {
            Name = entry.Name,
            CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FocusMode = FocusModeEnum.None,
        };
        var row = new HBoxContainer { Name = "Row", MouseFilter = MouseFilterEnum.Ignore };
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.OffsetLeft = UiTheme.Px(UiTheme.Gap * 1.5f);
        row.OffsetRight = -UiTheme.Px(UiTheme.Gap * 1.5f);
        row.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 2f));
        // Plan 649: the craft's picture (the game's own, or the install's in the same place); loaded when its tab is first shown.
        var picture = new TextureRect
        {
            Name = "Thumbnail",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            CustomMinimumSize = new Vector2(UiTheme.Px(ThumbnailWidth), UiTheme.Px(ThumbnailHeight)),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        // Plan 2286: a craft with a part that is not installed is marked first, at the row's left edge (a warning icon, its tooltip names the parts), so
        // the mark stays in view when the row is wider than the window. Pressing the row still opens the launch check, which lists the same parts.
        if (entry.MissingParts.Count > 0)
        {
            var mark = UiKit.GlyphButton("MissingParts", Txt.Get("#PERI_pick_missing_tip", string.Join(", ", entry.MissingParts)), false,
                (icon, _, s, _) => UiKit.DrawWarning(icon, s, UiTheme.Loss));
            mark.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(mark);
        }
        _pictures[entry.Name] = (entry, picture);
        row.AddChild(picture);
        button.CustomMinimumSize = new Vector2(0, UiTheme.Px(ThumbnailHeight + 8f));
        // Plan 2293: the name, and under it the source and the date, share one column that takes what the picture and the trash button leave. Each line
        // is clipped with an ellipsis, so a long name or a narrow window cannot push the trash button out of the window (it did at 1600x900 when the
        // name and the date stood side by side with their full widths).
        var text = new VBoxContainer { Name = "Text", MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        text.AddThemeConstantOverride("separation", 0);
        var name = UiKit.Text(entry.Name, UiTheme.FontBody);
        name.Name = "Name";
        ClipLine(name);
        text.AddChild(name);
        var meta = UiKit.Text(
            (entry.Source == CraftSource.Game ? Txt.Get("#PERI_cp_src_game") : Txt.Get("#PERI_cp_src_install")) + "   " + entry.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            UiTheme.FontCaption, UiTheme.TextDim);
        meta.Name = "Meta";
        ClipLine(meta);
        text.AddChild(meta);
        row.AddChild(text);
        // Plan 1488: a craft of the game's own has a trash icon; a stock craft cannot be deleted.
        if (CraftDeletion.CanDelete(entry))
        {
            var trash = UiKit.GlyphButton("Delete", Txt.Get("#PERI_pick_delete_tip"), false, (icon, _, s, tint) => UiKit.DrawTrash(icon, s, tint));
            trash.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            trash.Pressed += () => AskDelete(entry);
            row.AddChild(trash);
            // GlyphButton's click also reaches the kit's shared hook; the row itself ignores the mouse, the trash stops it.
        }
        button.AddChild(row);
        button.Pressed += () => Chosen?.Invoke(entry);
        return button;
    }

    /// <summary>A line of an entry: it takes the free width of its column and ends in an ellipsis instead of widening the row (plan 2293).</summary>
    private static void ClipLine(Label line)
    {
        line.ClipText = true;
        line.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        line.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.MouseFilter = MouseFilterEnum.Ignore;
    }
}
