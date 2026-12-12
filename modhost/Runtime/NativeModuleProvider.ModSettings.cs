// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Reflection;
using Periapsis.Sim.World;
using DataConfig = Periapsis.Data.Config;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2311 slice C: the mods' settings pages (<c>GameParameters.CustomParameterNode</c>). Every non-abstract node type of a loaded mod assembly is one
/// page; its node is the game's own instance (<c>HighLogic.CurrentGame.Parameters.CustomParams(type)</c>), so an edit is what the mod reads through
/// <c>CustomParams&lt;T&gt;()</c>. A field or property with a UI attribute is an editable field; the others are the mod's own state and are not shown.
/// The values are saved as one <c>SETTINGS</c> node per page (its <c>type</c> and a pair per field, invariant culture) in the game's
/// <c>modsettings.cfg</c>. Generic (ADR-019): nothing here names a mod.
/// </summary>
public sealed partial class NativeModuleProvider : IExternalModSettings
{
    /// <summary>One editable member of a page: the field or property, its kind and range, and the default the mod declared.</summary>
    private sealed record SettingMember(
        string Id,
        MemberInfo Member,
        Type ValueType,
        ExternalSettingKind Kind,
        string Label,
        string ToolTip,
        double Min,
        double Max,
        double Step,
        int Lines,
        string[] Choices,
        object? DefaultValue);

    /// <summary>One page: the node type, the game's node instance and its editable members.</summary>
    private sealed record SettingNodeModel(Type Type, GameParameters.CustomParameterNode Node, IReadOnlyList<SettingMember> Members);

    private List<SettingNodeModel>? _settingNodes;

    /// <summary>The pages of the loaded mods, found once (the loader is loaded on first ask). A node type that cannot be made is logged and skipped.</summary>
    private List<SettingNodeModel> SettingNodes()
    {
        if (_settingNodes is { } known)
            return known;
        using var installScope = new InstallFolderScope(_installRoot);
        var found = new List<SettingNodeModel>();
        var seen = new HashSet<Type>();
        foreach (var asm in LoadedLoader().Assemblies)
        {
            Type?[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types;
            }
            foreach (var t in types)
            {
                if (t is not { IsAbstract: false, ContainsGenericParameters: false } || !typeof(GameParameters.CustomParameterNode).IsAssignableFrom(t) || !seen.Add(t))
                    continue;
                try
                {
                    if (HighLogic.CurrentGame.Parameters.CustomParams(t) is not { } node)
                        continue;
                    found.Add(new SettingNodeModel(t, node, SettingMembersOf(t, node)));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Log?.Invoke("Error", "settings page " + t.FullName + " could not be made: " + ex.Message);
                }
            }
        }
        found.Sort((a, b) => a.Node.SectionOrder != b.Node.SectionOrder
            ? a.Node.SectionOrder.CompareTo(b.Node.SectionOrder)
            : string.CompareOrdinal(a.Node.Section + "\u0001" + a.Node.Title, b.Node.Section + "\u0001" + b.Node.Title));
        _settingNodes = found;
        return found;
    }

    /// <summary>The editable members of a page: a field or a writable property with a UI attribute whose kind fits its type (others are skipped).</summary>
    private static List<SettingMember> SettingMembersOf(Type type, object node)
    {
        var list = new List<SettingMember>();
        foreach (var member in type.GetMembers(BindingFlags.Instance | BindingFlags.Public))
        {
            Type valueType;
            switch (member)
            {
                case FieldInfo field:
                    valueType = field.FieldType;
                    break;
                case PropertyInfo { CanRead: true, CanWrite: true } property:
                    valueType = property.PropertyType;
                    break;
                default:
                    continue;
            }
            if (member.GetCustomAttributes(typeof(GameParameters.CustomParameterUI), inherit: true).FirstOrDefault() is not GameParameters.CustomParameterUI ui)
                continue;
            // A field the mod keeps itself (autoPersistance off, such as the life-support mod's CBstring strings) is not a player's setting: not listed, not saved.
            if (!ui.autoPersistance)
                continue;
            var kind = ui switch
            {
                GameParameters.CustomStringParameterUI => ExternalSettingKind.String,
                GameParameters.CustomIntParameterUI => ExternalSettingKind.Int,
                GameParameters.CustomFloatParameterUI => ExternalSettingKind.Float,
                _ when valueType == typeof(bool) => ExternalSettingKind.Bool,
                _ when valueType.IsEnum => ExternalSettingKind.Choice,
                _ when valueType == typeof(string) => ExternalSettingKind.String,
                _ => (ExternalSettingKind?)null,
            };
            if (kind is not { } k || !FitsKind(k, valueType))
                continue;
            double min = 0, max = 0, step = 0;
            int lines = 1;
            switch (ui)
            {
                case GameParameters.CustomIntParameterUI i:
                    min = i.minValue;
                    max = i.maxValue;
                    step = i.stepSize;
                    break;
                case GameParameters.CustomFloatParameterUI f:
                    // The attribute's floats as the decimal text they were written as (0.01, not 0.009999999776482582).
                    min = Clean(f.minValue);
                    max = Clean(f.maxValue);
                    step = f.stepCount > 1 ? (max - min) / (f.stepCount - 1) : 0;
                    break;
                case GameParameters.CustomStringParameterUI s:
                    lines = Math.Max(1, s.lines);
                    break;
            }
            var choices = k == ExternalSettingKind.Choice ? Enum.GetNames(valueType) : Array.Empty<string>();
            var label = string.IsNullOrEmpty(ui.title) ? member.Name : ui.title;
            list.Add(new SettingMember(member.Name, member, valueType, k, label, ui.toolTip ?? "", min, max, step, lines, choices, ReadMember(member, node)));
        }
        return list;
    }

    /// <summary>A mod's text as the game shows it: a localisation key (<c>#autoLOC_...</c>) through the game's dictionary (the head's hook), else the text itself.</summary>
    private static string Localized(string? text) => string.IsNullOrEmpty(text) ? "" : KSP.Localization.Localizer.Format(text);

    private static double Clean(float v) => double.Parse(v.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static bool FitsKind(ExternalSettingKind kind, Type t) => kind switch
    {
        ExternalSettingKind.Bool => t == typeof(bool),
        ExternalSettingKind.Int => t == typeof(int) || t == typeof(long) || t == typeof(short),
        ExternalSettingKind.Float => t == typeof(float) || t == typeof(double),
        ExternalSettingKind.String => t == typeof(string),
        ExternalSettingKind.Choice => t.IsEnum,
        _ => false,
    };

    private static object? ReadMember(MemberInfo member, object node) => member switch
    {
        FieldInfo field => field.GetValue(node),
        PropertyInfo property => property.GetValue(node),
        _ => null,
    };

    private static void WriteMember(MemberInfo member, object node, object? value)
    {
        switch (member)
        {
            case FieldInfo field:
                field.SetValue(node, value);
                break;
            case PropertyInfo property:
                property.SetValue(node, value);
                break;
        }
    }

    /// <summary>A value as the invariant text the settings file and the page show.</summary>
    private static string FormatSetting(object? value) => value switch
    {
        null => "",
        string s => s,
        bool b => b ? "True" : "False",
        Enum e => e.ToString(),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>Parses a text into the member's value; false when it does not parse or is outside the member's range.</summary>
    private static bool TryParseSetting(SettingMember m, string text, out object? value)
    {
        value = null;
        switch (m.Kind)
        {
            case ExternalSettingKind.Bool:
                if (!bool.TryParse(text.Trim(), out var b))
                    return false;
                value = b;
                return true;
            case ExternalSettingKind.Int:
                if (!long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < m.Min || n > m.Max)
                    return false;
                if (m.ValueType == typeof(int))
                    value = (int)n;
                else if (m.ValueType == typeof(short))
                    value = (short)n;
                else
                    value = n;
                return true;
            case ExternalSettingKind.Float:
                if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || double.IsNaN(d) || d < m.Min || d > m.Max)
                    return false;
                value = m.ValueType == typeof(float) ? (object)(float)d : d;
                return true;
            case ExternalSettingKind.String:
                if (m.Lines <= 1 && text.Contains('\n'))
                    return false;
                value = text;
                return true;
            case ExternalSettingKind.Choice:
                if (!Enum.TryParse(m.ValueType, text.Trim(), ignoreCase: true, out var e) || !Enum.IsDefined(m.ValueType, e))
                    return false;
                value = e;
                return true;
        }
        return false;
    }

    private SettingNodeModel? FindPage(string pageId) => SettingNodes().FirstOrDefault(n => string.Equals(n.Type.FullName, pageId, StringComparison.Ordinal));

    /// <inheritdoc />
    public IReadOnlyList<ExternalSettingsPage> SettingsPages()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        return SettingNodes().Select(n => new ExternalSettingsPage(
            n.Type.FullName ?? n.Type.Name,
            n.Node.Section ?? "",
            Localized(n.Node.Title),
            n.Node.SectionOrder,
            (int)n.Node.GameMode,
            n.Members.Select(m => new ExternalSettingField(
                m.Id,
                m.Kind,
                Localized(m.Label),
                Localized(m.ToolTip),
                m.Min,
                m.Max,
                m.Step,
                FormatSetting(ReadMember(m.Member, n.Node)),
                FormatSetting(m.DefaultValue),
                m.Choices,
                m.Lines)).ToList())).ToList();
    }

    /// <inheritdoc />
    public bool SetSettingValue(string pageId, string fieldId, string text)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (FindPage(pageId) is not { } page || page.Members.FirstOrDefault(m => m.Id == fieldId) is not { } member)
            return false;
        if (!TryParseSetting(member, text ?? "", out var value))
            return false;
        WriteMember(member.Member, page.Node, value);
        return true;
    }

    /// <inheritdoc />
    public void ResetSettings()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        foreach (var page in SettingNodes())
            foreach (var m in page.Members)
                WriteMember(m.Member, page.Node, m.DefaultValue);
    }

    /// <inheritdoc />
    public string? SaveSettings()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var pages = SettingNodes();
        if (pages.Count == 0)
            return null;
        var elements = new List<DataConfig.ConfigElement>();
        foreach (var page in pages)
        {
            var node = new DataConfig.ConfigNode("SETTINGS");
            node.Add(new DataConfig.ConfigPair("type", page.Type.FullName ?? page.Type.Name));
            foreach (var m in page.Members)
                node.Add(new DataConfig.ConfigPair(m.Id, FormatSetting(ReadMember(m.Member, page.Node))));
            elements.Add(node);
        }
        return DataConfig.ConfigWriter.WriteToString(new DataConfig.ConfigFile(elements));
    }

    /// <inheritdoc />
    public void LoadSettings(string? text)
    {
        ResetSettings();
        if (string.IsNullOrWhiteSpace(text))
            return;
        using var installScope = new InstallFolderScope(_installRoot);
        DataConfig.ConfigFile? file;
        try
        {
            file = DataConfig.ConfigParser.Parse(text).File;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return;
        }
        if (file is null)
            return;
        foreach (var node in file.Nodes)
        {
            if (node.Name != "SETTINGS" || node.GetValues("type") is not { Count: > 0 } types || FindPage(types[0].Trim()) is not { } page)
                continue;
            foreach (var pair in node.Pairs)
            {
                if (page.Members.FirstOrDefault(m => m.Id == pair.Key) is not { } member)
                    continue;
                if (TryParseSetting(member, pair.Value ?? "", out var value))
                    WriteMember(member.Member, page.Node, value);
            }
        }
    }
}
