// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;

namespace Periapsis.Sim.World;

/// <summary>The kind of a mod setting's value (the attribute it carries decides it: a float range, an integer range, a text, a switch or a choice).</summary>
public enum ExternalSettingKind
{
    Bool,
    Int,
    Float,
    String,
    Choice,
}

/// <summary>
/// Plan 2311 slice C: one editable field of a mod's settings page. Values are text in the invariant culture (<see cref="Value"/>, <see cref="Default"/>),
/// so the head shows and edits every kind the same way. <see cref="Min"/>, <see cref="Max"/> and <see cref="Step"/> apply to Int and Float; <see cref="Choices"/>
/// to Choice; <see cref="Lines"/> to String.
/// </summary>
public sealed record ExternalSettingField(
    string Id,
    ExternalSettingKind Kind,
    string Label,
    string ToolTip,
    double Min,
    double Max,
    double Step,
    string Value,
    string Default,
    IReadOnlyList<string> Choices,
    int Lines);

/// <summary>
/// Plan 2311 slice C: one mod's settings page (a <c>CustomParameterNode</c> type): its section and title, the game-mode flags it applies to (the
/// original's <c>GameParameters.GameMode</c> bits, 0 for any), and its fields in declaration order. <see cref="Id"/> is the node type's full name.
/// </summary>
public sealed record ExternalSettingsPage(
    string Id,
    string Section,
    string Title,
    int SectionOrder,
    int GameModes,
    IReadOnlyList<ExternalSettingField> Fields);

/// <summary>
/// Plan 2311 slice C: the mods' settings pages the provider holds (the difficulty screen and the pause menu list them; edits reach the mod's own
/// <c>CustomParams&lt;T&gt;()</c>). The provider implements it; a head finds it through <see cref="ExternalModules.Provider"/>. Records and text only, no
/// engine types (ADR-002). A page is saved with the game (<c>modsettings.cfg</c>) and read back before the game's scenes start.
/// </summary>
public interface IExternalModSettings
{
    /// <summary>The pages, sorted by section order then title. Empty when no loaded mod declares a settings page.</summary>
    IReadOnlyList<ExternalSettingsPage> SettingsPages();

    /// <summary>
    /// Sets one field of a page to <paramref name="text"/> (invariant culture). False, with the value unchanged, when the page or field is unknown or the
    /// text does not parse or is outside the field's range.
    /// </summary>
    bool SetSettingValue(string pageId, string fieldId, string text);

    /// <summary>Puts every field of every page back to the default the mod declared.</summary>
    void ResetSettings();

    /// <summary>The settings as text (one node per page with a value per field), or null when there are no pages.</summary>
    string? SaveSettings();

    /// <summary>
    /// Resets every field, then applies the values of <paramref name="text"/> (a text from <see cref="SaveSettings"/>). A value that does not parse, or
    /// names an unknown page or field, keeps its default; a null or unreadable text leaves every default.
    /// </summary>
    void LoadSettings(string? text);
}
