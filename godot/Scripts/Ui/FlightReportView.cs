// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// The flight-end report (plan 286), the Godot counterpart of the Unity head's report (plan 234). Shown when the controlled craft is destroyed or loses its command parts: the
/// cause, the flight's numbers and the ways out (revert to the launch site, revert to the assembly building, back to the space centre, continue). The content is the shared
/// <see cref="FlightReportModel"/>. While it is open the owner (<see cref="Boot"/>) does not step the session, as for the pause menu. A dim swallows every click behind it.
/// </summary>
public sealed partial class FlightReportView : Control
{
    private readonly FlightReportContent _content;
    private readonly Action _revertLaunch;
    private readonly Action _revertBuilding;
    private readonly Action _spaceCentre;
    private readonly Action _continue;
    private readonly bool _allowRevertLaunch;
    private readonly bool _allowRevertBuilding;
    private readonly List<(Label Label, Label Value)> _rows = new();
    private Label _title = null!;
    private Label _cause = null!;

    /// <summary>The revert-to-launch-site button.</summary>
    public Button RevertLaunchButton { get; private set; } = null!;

    /// <summary>The revert-to-building button.</summary>
    public Button RevertBuildingButton { get; private set; } = null!;

    /// <summary>The Space Centre button.</summary>
    public Button SpaceCentreButton { get; private set; } = null!;

    /// <summary>The Continue button.</summary>
    public Button ContinueButton { get; private set; } = null!;

    /// <summary>Plan 2300: the reason both reverts are greyed out (the flight has switched vessel or gone on EVA), or null when they may go ahead.</summary>
    private readonly string? _revertRefusal;

    public FlightReportView(FlightReportContent content, Action revertLaunch, Action revertBuilding, Action spaceCentre, Action @continue, bool allowRevertLaunch = true, bool allowRevertBuilding = true, string? revertRefusal = null)
    {
        _revertRefusal = revertRefusal;
        _allowRevertLaunch = allowRevertLaunch;
        _allowRevertBuilding = allowRevertBuilding;
        _content = content;
        _revertLaunch = revertLaunch;
        _revertBuilding = revertBuilding;
        _spaceCentre = spaceCentre;
        _continue = @continue;
        Name = "FlightReport";
    }

    /// <summary>The title as drawn.</summary>
    public string TitleText => _title.Text;

    /// <summary>The cause line as drawn.</summary>
    public string CauseText => _cause.Text;

    /// <summary>The rows as drawn: the label and the value, in order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> RowTexts
    {
        get
        {
            var rows = new List<KeyValuePair<string, string>>();
            foreach (var (label, value) in _rows)
                rows.Add(new KeyValuePair<string, string>(label.Text, value.Text));
            return rows;
        }
    }

    public override void _Ready()
    {
        Theme = UiKit.BuildTheme();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var dim = new ColorRect { Color = UiTheme.ModalDim, MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centre);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.FlightReportWidth), 0) };
        column.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap * 0.5f));
        _title = UiKit.Text(_content.Title, UiTheme.FontHeading);
        _title.Name = "Title";
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(_title);
        _cause = UiKit.Text(_content.Cause, UiTheme.FontBody, UiTheme.Warning);
        _cause.Name = "Cause";
        _cause.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _cause.HorizontalAlignment = HorizontalAlignment.Center;
        _cause.CustomMinimumSize = new Vector2(UiTheme.Px(UiTheme.FlightReportWidth), 0);
        column.AddChild(_cause);
        column.AddChild(UiKit.HorizontalDivider());
        foreach (var row in _content.Rows)
        {
            var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Name = "Row_" + row.Key };
            var label = UiKit.Text(row.Key, UiTheme.FontBody, UiTheme.TextDim);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var value = UiKit.Text(row.Value, UiTheme.FontBody, UiTheme.Text);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            line.AddChild(label);
            line.AddChild(value);
            column.AddChild(line);
            _rows.Add((label, value));
        }
        column.AddChild(UiKit.HorizontalDivider());
        RevertLaunchButton = Entry(column, "RevertLaunch", _content.RevertLaunchLabel, "Fly this craft again from the launch site", _revertLaunch);
        RevertBuildingButton = Entry(column, "RevertBuilding", _content.RevertBuildingLabel, "Back to the building the craft came from", _revertBuilding);
        // Plan 402: a revert the game's difficulty does not allow is hidden.
        RevertLaunchButton.Visible = _allowRevertLaunch;
        RevertBuildingButton.Visible = _allowRevertBuilding;
        // Plan 2300: a revert the flight has locked is shown greyed out, with the reason as its tooltip.
        if (_revertRefusal is not null)
        {
            foreach (var revert in new[] { RevertLaunchButton, RevertBuildingButton })
            {
                revert.Disabled = true;
                revert.TooltipText = _revertRefusal;
            }
        }
        SpaceCentreButton = Entry(column, "SpaceCentre", "Return to Space Center", "Save and go to the space centre (the flight is kept)", _spaceCentre);
        ContinueButton = Entry(column, "Continue", "Continue", "Close the report and go on", _continue);
        centre.AddChild(UiKit.Panel(column, active: true));
    }

    private static Button Entry(VBoxContainer column, string name, string text, string tooltip, Action pressed)
    {
        var button = UiKit.ActionButton(text, tooltip);
        button.Name = name;
        button.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
        button.Pressed += pressed;
        column.AddChild(button);
        return button;
    }
}
