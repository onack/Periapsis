// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Txt =Periapsis.Data.Localization.OwnText;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead.Ui;

/// <summary>What the pause menu asks of its owner (plan 324 grew the list from plan 279's four entries).</summary>
/// <param name="Resume">Back to the flight.</param>
/// <param name="Settings">The settings window.</param>
/// <param name="SpaceCentre">Save and go to the hub, the flight kept.</param>
/// <param name="Quit">Leave the game; the argument says whether to save first.</param>
/// <param name="MainMenu">Go to the start menu; the argument says whether to save first. Null hides the entry (a run started from the command line has no start menu).</param>
/// <param name="Revert">What a revert needs, or null (an old save, or a flight not launched from a building): the two revert entries are hidden then.</param>
/// <param name="RevertToLaunch">The craft again on its site, as launched.</param>
/// <param name="RevertToEditor">The craft as launched, in the building it came from.</param>
/// <param name="Save">Plan 332: writes the game's save now (the hub's menu has this entry; null hides it).</param>
/// <param name="Debug">Plan 332: opens the debug window; null hides the entry.</param>
/// <param name="RecoverRefusal">Plan 363: why the active vessel cannot be recovered now, or null when it can; null as a function hides the entry.</param>
/// <param name="Recover">Plan 363: asks to recover the active vessel (the owner shows the confirm).</param>
/// <param name="Difficulty">Plan 402: the game's difficulty; a revert it does not allow is hidden. Null allows both.</param>
/// <param name="ModeLine">Plan 402: the game's mode and difficulty, shown under the title (read-only); null shows none.</param>
/// <param name="InHub">Plan 332: the menu of the space-centre hub: no reverts and no Space Centre entry (the player is there).</param>
/// <param name="ReportBug">Plan 641: saves a screenshot and the log and opens the issue page (the owner does the work); null hides the entry.</param>
/// <param name="Load">Plan 850: enters the chosen save point of the game (the owner tears the scene down and loads, rewinding the career); null hides the Load entry.</param>
/// <param name="LoadFolder">Plan 850: the saves folder the Load page lists from.</param>
/// <param name="LoadSlug">Plan 850: the game whose save points the Load page lists.</param>
/// <param name="HasUnsavedProgress">Plan 850: whether a load would lose progress (the page asks first when it would); null never asks.</param>
/// <param name="RevertRefusal">Plan 2300: why the reverts are unavailable (greyed out, the reason as the tooltip), or null when they may go ahead; null for no lock.</param>
public sealed record PauseMenuActions(
    Action Resume, Action Settings, Action SpaceCentre, Action<bool> Quit, Action<bool>? MainMenu, RevertRecord? Revert, Action RevertToLaunch, Action RevertToEditor,
    Action? Save = null, Action? Debug = null, bool InHub = false, Func<string?>? RecoverRefusal = null, Action? Recover = null, Periapsis.Sim.Career.GameDifficulty? Difficulty = null, string? ModeLine = null, Action? SaveAs = null,
    Action? ReportBug = null, Action<string>? Load = null, GameFolder? LoadFolder = null, string? LoadSlug = null, Func<bool>? HasUnsavedProgress = null, Func<string?>? RevertRefusal = null,
    SaveValidity? Validity = null);

/// <summary>
/// The pause menu (plan 279): what Escape opens in flight. Resume, Settings, the reverts (plan 324: "Revert to launch" and "Revert to VAB" or "Revert to SPH", only when the flight
/// carries a revert record), Space Centre (save and go to the hub, the flight kept), Main menu and Quit (plan 324: each asks "Save and quit / Quit without saving / Cancel" first).
/// The Godot counterpart of the Unity pause menu's entries, in the kit style. While it is shown the owner (<see cref="Boot"/>) does not step the session; this class
/// only asks. Escape is read by the owner, which toggles the menu, so the key is not heard twice.
/// </summary>
public sealed partial class PauseMenu : Control
{
    private readonly PauseMenuActions _actions;
    private VBoxContainer _entries = null!;
    private VBoxContainer _prompt = null!;
    private Label _promptText = null!;
    private Button _promptSave = null!;
    private Button _promptDiscard = null!;
    private Action<bool>? _promptAction;

    /// <summary>The Resume button (the harness presses it).</summary>
    public Button ResumeButton { get; private set; } = null!;

    /// <summary>The Settings button.</summary>
    public Button SettingsButton { get; private set; } = null!;

    /// <summary>The Revert to launch button, or null when the flight cannot be reverted.</summary>
    public Button? RevertToLaunchButton { get; private set; }

    /// <summary>The Revert to VAB / Revert to SPH button, or null when the flight cannot be reverted.</summary>
    public Button? RevertToEditorButton { get; private set; }

    /// <summary>Plan 532: the arrow beside Save that opens the "Save as" name box, or null when the menu has none.</summary>
    public Button? SaveAsButton { get; private set; }

    /// <summary>The Recover vessel button (plan 363), or null when the menu has none. Disabled, with the reason as its tooltip, when the vessel cannot be recovered.</summary>
    public Button? RecoverButton { get; private set; }

    /// <summary>Plan 641: the Report bug button, or null when the menu has none.</summary>
    public Button? ReportBugButton { get; private set; }

    /// <summary>The Space Centre button.</summary>
    public Button? SpaceCentreButton { get; private set; }

    /// <summary>The Main menu button, or null when there is no start menu to go to.</summary>
    public Button? MainMenuButton { get; private set; }

    /// <summary>The Quit button.</summary>
    public Button QuitButton { get; private set; } = null!;

    /// <summary>The prompt's "Save and ..." button.</summary>
    public Button SaveButton => _promptSave;

    /// <summary>The prompt's "... without saving" button.</summary>
    public Button DiscardButton => _promptDiscard;

    /// <summary>The prompt's Cancel button.</summary>
    public Button CancelButton { get; private set; } = null!;

    /// <summary>True while the save prompt is shown instead of the entries.</summary>
    public bool PromptShown => _prompt.Visible;

    /// <summary>The prompt's question while it is shown (the harness reads it).</summary>
    public string PromptText => _promptText.Text;

    public PauseMenu(PauseMenuActions actions)
    {
        _actions = actions;
        Name = "PauseMenu";
    }

    public override void _Ready()
    {
        Theme = UiKit.BuildTheme();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // The dim swallows every click, so the flight behind the menu hears none.
        var dim = new ColorRect { Color = UiTheme.ModalDim, MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centre);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.PauseMenuWidth), 0) };
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        var title = UiKit.Text(Txt.Get("#PERI_pause_title"),UiTheme.FontHeading);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);
        if (_actions.ModeLine is { Length: > 0 } modeLine)
        {
            var mode = UiKit.Text(modeLine, UiTheme.FontCaption, UiTheme.TextDim);
            mode.Name = "ModeLine";
            mode.HorizontalAlignment = HorizontalAlignment.Center;
            column.AddChild(mode);
        }
        column.AddChild(UiKit.HorizontalDivider());

        _entries = new VBoxContainer();
        _entries.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        // Plan 494: Recover vessel heads the list (greyed, with the reason, while the vessel cannot be recovered).
        if (!_actions.InHub && _actions.Recover is { } recover)
        {
            RecoverButton = Entry(_entries, "Recover", Txt.Get("#PERI_pause_recover"), Txt.Get("#PERI_pause_recover_tip"), recover);
            var refusal = _actions.RecoverRefusal?.Invoke();
            if (refusal is not null)
            {
                RecoverButton.Disabled = true;
                RecoverButton.TooltipText = Txt.Get("#PERI_pause_cannot_recover", refusal);
            }
        }
        ResumeButton = Entry(_entries, "Resume", Txt.Get("#PERI_pause_resume"), Txt.Get("#PERI_pause_resume_tip"), _actions.Resume);
        SettingsButton = Entry(_entries, "Settings", Txt.Get("#PERI_pause_settings"), Txt.Get("#PERI_pause_settings_tip"), _actions.Settings);
        if (_actions.Save is { } save)
        {
            Entry(_entries, "Save", Txt.Get("#PERI_pause_save"), Txt.Get("#PERI_pause_save_tip"), save);
            // Plan 547: "Save as..." is an ordinary full-width entry right below Save (it was an arrow beside Save, plan 532).
            if (_actions.SaveAs is { } saveAs)
                SaveAsButton = Entry(_entries, "SaveAs", Txt.Get("#PERI_pause_save_as"), Txt.Get("#PERI_pause_save_as_tip"), saveAs);
        }
        // Plan 850: Load lists the game's save points (the start menu's list) and enters the chosen one.
        if (_actions is { Load: not null, LoadFolder: not null, LoadSlug: { Length: > 0 } })
            LoadButton = Entry(_entries, "Load", Txt.Get("#PERI_pause_load"), Txt.Get("#PERI_pause_load_tip"), ShowLoadPage);
        // Plan 2311 slice C: the mods' settings pages, when a loaded mod declares one (an edit applies at once).
        if (ExternalModules.Provider is IExternalModSettings modSettings && modSettings.SettingsPages().Count > 0)
            ModSettingsButton = Entry(_entries, "ModSettings", Txt.Get("#PERI_menu_mods"), "", ShowModSettings);
        if (_actions.Debug is { } debug)
            Entry(_entries, "Debug", Txt.Get("#PERI_pause_debug"), Txt.Get("#PERI_pause_debug_tip"), debug);
        // Plan 402: each revert is also a difficulty option (allow revert to launch, allow revert to editor); a refused one is not offered.
        var difficulty = _actions.Difficulty ?? Periapsis.Sim.Career.DifficultyPresets.ForMode(null);
        // Plan 2300: a revert the flight has locked (it switched vessel or went on EVA) stays listed and is greyed out, with the reason as its tooltip.
        var revertRefusal = _actions.RevertRefusal?.Invoke();
        if (!_actions.InHub && RevertRule.CanRevertToLaunch(_actions.Revert, difficulty))
        {
            RevertToLaunchButton = Entry(_entries, "RevertToLaunch", RevertRule.RevertToLaunchLabel, Txt.Get("#PERI_pause_revert_launch_tip"), _actions.RevertToLaunch);
            GreyOutIfRefused(RevertToLaunchButton, revertRefusal);
        }
        if (!_actions.InHub && RevertRule.CanRevertToEditor(_actions.Revert, difficulty))
        {
            RevertToEditorButton = Entry(_entries, "RevertToEditor", RevertRule.RevertToEditorLabel(_actions.Revert!), Txt.Get("#PERI_pause_revert_editor_tip"), _actions.RevertToEditor);
            GreyOutIfRefused(RevertToEditorButton, revertRefusal);
        }
        if (_actions.ReportBug is { } reportBug)
            ReportBugButton = Entry(_entries, "ReportBug", Txt.Get("#PERI_pause_report_bug"), Txt.Get("#PERI_pause_report_bug_tip"), reportBug);
        if (!_actions.InHub)
            SpaceCentreButton = Entry(_entries, "SpaceCentre", Txt.Get("#PERI_pause_space_centre"), Txt.Get("#PERI_pause_space_centre_tip"), _actions.SpaceCentre);
        if (_actions.MainMenu is { } mainMenu)
            MainMenuButton = Entry(_entries, "MainMenu", Txt.Get("#PERI_pause_main_menu"), Txt.Get("#PERI_pause_main_menu_tip"), () => Ask(Txt.Get("#PERI_pause_leave_menu_q"), Txt.Get("#PERI_pause_save_menu"), Txt.Get("#PERI_pause_go_no_save"), mainMenu));
        QuitButton = Entry(_entries, "Quit", Txt.Get("#PERI_pause_quit"), Txt.Get("#PERI_pause_quit_tip"), () => Ask(Txt.Get("#PERI_pause_quit_q"), Txt.Get("#PERI_pause_save_quit"), Txt.Get("#PERI_pause_quit_no_save"), _actions.Quit));
        column.AddChild(_entries);

        // The save prompt takes the entries' place (plan 324).
        _prompt = new VBoxContainer { Visible = false };
        _prompt.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _promptText = UiKit.Text("", UiTheme.FontBody);
        _promptText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _promptText.HorizontalAlignment = HorizontalAlignment.Center;
        _promptText.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.PauseMenuWidth), 0);
        _prompt.AddChild(_promptText);
        _promptSave = Entry(_prompt, "SaveAndLeave", "", Txt.Get("#PERI_pause_save_leave_tip"), () => Answer(true));
        _promptDiscard = Entry(_prompt, "LeaveWithoutSaving", "", Txt.Get("#PERI_pause_leave_keep_tip"), () => Answer(false));
        CancelButton = Entry(_prompt, "CancelPrompt", Txt.Get("#PERI_menu_cancel"), Txt.Get("#PERI_pause_cancel_tip"), ShowEntries);
        column.AddChild(_prompt);

        // Plan 850: the Load page takes the entries' place: the save points, then Back.
        _loadPage = new VBoxContainer { Visible = false };
        _loadPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _loadPage.AddChild(UiKit.Text(Txt.Get("#PERI_pause_load_title"),UiTheme.FontBody));
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.PauseMenuWidth), UiTheme.Px(UiTheme.MenuButtonHeight * 5f)) };
        _loadList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _loadList.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        scroll.AddChild(_loadList);
        _loadPage.AddChild(scroll);
        Entry(_loadPage, "LoadBack", Txt.Get("#PERI_menu_back"), Txt.Get("#PERI_pause_cancel_tip"), ShowEntries);
        column.AddChild(_loadPage);

        // Plan 2311 slice C: the mod settings page takes the entries' place: the loaded mods' pages (ModSettingsPage), then Back.
        _modPage = new VBoxContainer { Visible = false };
        _modPage.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        _modPage.AddChild(UiKit.Text(Txt.Get("#PERI_menu_mods"), UiTheme.FontBody));
        var modScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.PauseMenuWidth), UiTheme.Px(UiTheme.MenuButtonHeight * 8f)) };
        _modList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _modList.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        modScroll.AddChild(_modList);
        _modPage.AddChild(modScroll);
        Entry(_modPage, "ModSettingsBack", Txt.Get("#PERI_menu_back"), Txt.Get("#PERI_pause_cancel_tip"), ShowEntries);
        column.AddChild(_modPage);
        centre.AddChild(UiKit.Panel(column, active: true));
    }

    private VBoxContainer _modPage = null!;
    private VBoxContainer _modList = null!;

    /// <summary>Plan 2311 slice C: the Mods entry that opens the settings pages, or null when no loaded mod has one.</summary>
    public Button? ModSettingsButton { get; private set; }

    /// <summary>Plan 2311 slice C: true while the mod settings page is shown.</summary>
    public bool ModSettingsPageShown => _modPage.Visible;

    /// <summary>Plan 2311 slice C: opens the mod settings page: lists every loaded mod's page afresh (the values the mods hold now).</summary>
    public void ShowModSettings()
    {
        if (ExternalModules.Provider is not IExternalModSettings settings)
            return;
        foreach (var child in _modList.GetChildren())
        {
            _modList.RemoveChild(child);
            child.QueueFree();
        }
        ModSettingsPage.Build(_modList, settings);
        _entries.Visible = false;
        _prompt.Visible = false;
        _loadPage.Visible = false;
        _modPage.Visible = true;
    }

    private VBoxContainer _loadPage = null!;
    private VBoxContainer _loadList = null!;
    private readonly List<string> _loadPoints = new();
    private readonly List<string> _loadPictures = new();
    private IReadOnlyDictionary<string, Button> _loadButtons = new Dictionary<string, Button>();

    /// <summary>Plan 850: the Load entry, or null when the menu has none (no game, or a run with nothing to load).</summary>
    public Button? LoadButton { get; private set; }

    /// <summary>Plan 850: true while the Load page is shown.</summary>
    public bool LoadPageShown => _loadPage.Visible;

    /// <summary>Plan 850: the save points the Load page lists, newest first (names).</summary>
    public IReadOnlyList<string> LoadListedPoints => _loadPoints;

    /// <summary>Plan 850: the Load page's row of a save point, or null.</summary>
    public Button? LoadRow(string point) => _loadButtons.TryGetValue(point, out var button) ? button : null;

    /// <summary>Plan 850: the question the load prompt asks while it is shown (Load / Cancel), or null.</summary>
    public string? LoadPromptText => _prompt.Visible && !_promptSave.Visible ? _promptText.Text : null;

    /// <summary>Plan 2299: lists the Load page again when it is on screen (a save check finished in the background).</summary>
    public void RefreshLoadPage()
    {
        if (_loadPage.Visible)
            ShowLoadPage();
    }

    /// <summary>Plan 850: opens the Load page: lists the game's save points afresh.</summary>
    public void ShowLoadPage()
    {
        if (_actions.LoadFolder is not { } folder || _actions.LoadSlug is not { } slug)
            return;
        foreach (var child in _loadList.GetChildren())
        {
            _loadList.RemoveChild(child);
            child.QueueFree();
        }
        _loadPoints.Clear();
        _loadPictures.Clear();
        // Plan 2299: an invalid save (a part the install does not hold) is marked and cannot be chosen.
        _loadButtons = SavePointList.Fill(_loadList, folder, slug, ChooseLoad, _loadPoints, _loadPictures,
            point => _actions.Validity?.MissingFor(point.SfsPath, slug) ?? Array.Empty<string>());
        // Plan 402: only the quicksave follows the difficulty's quickload permission (as F9 does).
        if (_actions.Difficulty is { AllowQuickload: false } && _loadButtons.TryGetValue(GameFolder.QuicksaveName, out var quick))
        {
            quick.Disabled = true;
            quick.TooltipText = Txt.Get("#PERI_pause_quickload_denied");
        }
        if (_loadPoints.Count == 0)
            _loadList.AddChild(UiKit.Text(Txt.Get("#PERI_pause_no_save_point"),UiTheme.FontBody, UiTheme.TextDim));
        _entries.Visible = false;
        _prompt.Visible = false;
        _loadPage.Visible = true;
    }

    /// <summary>Plan 850: a save point was chosen on the Load page: loads it, after a Load / Cancel question when progress would be lost.</summary>
    public void ChooseLoad(string point)
    {
        if (_actions.Load is not { } load)
            return;
        if (_actions.HasUnsavedProgress?.Invoke() == true)
        {
            _promptText.Text = Txt.Get("#PERI_pause_load_confirm", SavePointList.Label(point));
            _promptSave.Visible = false;
            _promptDiscard.Text = Txt.Get("#PERI_pause_load_button");
            _promptAction = _ => load(point);
            _loadPage.Visible = false;
            _entries.Visible = false;
            _prompt.Visible = true;
            return;
        }
        load(point);
    }

    /// <summary>Shows the entries (and hides the save prompt).</summary>
    public void ShowEntries()
    {
        _prompt.Visible = false;
        _promptSave.Visible = true;
        _loadPage.Visible = false;
        _modPage.Visible = false;
        _entries.Visible = true;
        _promptAction = null;
    }

    private void Ask(string question, string save, string discard, Action<bool> then)
    {
        _promptText.Text = question;
        _promptSave.Text = save;
        _promptDiscard.Text = discard;
        _promptAction = then;
        _entries.Visible = false;
        _prompt.Visible = true;
    }

    private void Answer(bool save)
    {
        var then = _promptAction;
        ShowEntries();
        then?.Invoke(save);
    }

    /// <summary>Plan 2300: a button the refusal applies to is disabled, and its tooltip says why.</summary>
    private static void GreyOutIfRefused(Button button, string? refusal)
    {
        if (refusal is null)
            return;
        button.Disabled = true;
        button.TooltipText = refusal;
    }

    private static Button Entry(Container column, string name, string text, string tooltip, Action pressed)
    {
        var button = UiKit.ActionButton(text, tooltip);
        button.Name = name;
        button.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
        button.Pressed += pressed;
        column.AddChild(button);
        return button;
    }
}
