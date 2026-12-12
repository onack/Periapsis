// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// Plan 2311 slice C: the rows of the mods' settings pages (<see cref="IExternalModSettings"/>), in the kit's style. A page is a section heading (its
/// title) and one row per field: an On/Off switch for a bool, a slider with its value for an integer or float range, a segmented choice for an enum and a
/// text box for a text. Every edit goes to the provider at once (the mod reads it through its own <c>CustomParams</c>); the start menu's difficulty page and
/// the pause menu's mod settings page both build their rows here.
/// </summary>
public static class ModSettingsPage
{
    /// <summary>Adds the rows of every page of <paramref name="settings"/> to <paramref name="target"/>; <paramref name="changed"/> runs after each edit.</summary>
    public static void Build(VBoxContainer target, IExternalModSettings settings, Action? changed = null)
    {
        foreach (var page in settings.SettingsPages())
        {
            target.AddChild(UiKit.Section(string.IsNullOrEmpty(page.Title) ? page.Section : page.Title));
            foreach (var field in page.Fields)
                target.AddChild(Row(settings, page, field, changed));
        }
    }

    private static HBoxContainer Row(IExternalModSettings settings, ExternalSettingsPage page, ExternalSettingField field, Action? changed)
    {
        Control body;
        switch (field.Kind)
        {
            case ExternalSettingKind.Bool:
                body = UiKit.Segmented(new[] { "On", "Off" }, Truthy(field.Value) ? 0 : 1, index => Set(settings, page, field, index == 0 ? "True" : "False", changed));
                break;
            case ExternalSettingKind.Int:
            case ExternalSettingKind.Float:
                body = SliderBody(settings, page, field, changed);
                break;
            case ExternalSettingKind.Choice:
                var names = field.Choices.ToArray();
                body = UiKit.Segmented(names, Math.Max(0, Array.IndexOf(names, field.Value)), index => Set(settings, page, field, names[index], changed));
                break;
            default:
                body = TextBody(settings, page, field, changed);
                break;
        }
        var row = UiKit.FormRow(field.Label, body);
        row.Name = "ModRow_" + page.Id + "_" + field.Id;
        row.TooltipText = field.ToolTip;
        return row;
    }

    private static HBoxContainer SliderBody(IExternalModSettings settings, ExternalSettingsPage page, ExternalSettingField field, Action? changed)
    {
        var isInt = field.Kind == ExternalSettingKind.Int;
        var start = double.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : field.Min;
        var slider = UiKit.Slider(start, field.Min, field.Max, field.Step);
        slider.Name = "ModSlider_" + page.Id + "_" + field.Id;
        var value = UiKit.Text(Shown(isInt, start), UiTheme.FontBody);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.CustomMinimumSize = new Vector2(UiTheme.Px(90f), 0);
        slider.ValueChanged += shown =>
        {
            // An integer's slider moves in whole steps; the text is what the mod will read.
            var text = isInt ? Math.Round(shown).ToString("0", CultureInfo.InvariantCulture) : shown.ToString("R", CultureInfo.InvariantCulture);
            value.Text = Shown(isInt, shown);
            Set(settings, page, field, text, changed);
        };
        var box = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        box.AddChild(slider);
        box.AddChild(value);
        return box;
    }

    private static LineEdit TextBody(IExternalModSettings settings, ExternalSettingsPage page, ExternalSettingField field, Action? changed)
    {
        var edit = new LineEdit
        {
            Text = field.Value,
            Name = "ModText_" + page.Id + "_" + field.Id,
            CustomMinimumSize = new Vector2(UiTheme.Px(360f), 0),
        };
        var last = field.Value;
        void Commit()
        {
            if (edit.Text == last)
                return;
            last = edit.Text;
            Set(settings, page, field, edit.Text, changed);
        }
        edit.TextSubmitted += _ => Commit();
        edit.FocusExited += Commit;
        return edit;
    }

    private static void Set(IExternalModSettings settings, ExternalSettingsPage page, ExternalSettingField field, string text, Action? changed)
    {
        // A value the provider refuses is left as it was (the page shows the value the mod holds).
        settings.SetSettingValue(page.Id, field.Id, text);
        changed?.Invoke();
    }

    private static bool Truthy(string text) => bool.TryParse(text, out var b) && b;

    private static string Shown(bool isInt, double value) => isInt
        ? value.ToString("0", CultureInfo.InvariantCulture)
        : value.ToString("G4", CultureInfo.InvariantCulture);
}
