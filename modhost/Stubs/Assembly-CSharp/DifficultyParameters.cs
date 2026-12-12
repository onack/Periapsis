// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;

// Plan 1629: mods' own difficulty settings (GameParameters.CustomParameterNode and its UI attributes: 2 corpus DLLs). A mod declares a node type with
// fields carrying the UI attributes; the game makes one per type and saves it with the game. Here one instance per type is made on first ask and keeps
// the field values the mod declared [H: they are not shown in our difficulty screen nor saved with the game; see plan 1629 Outcome].

public partial class GameParameters
{
    /// <summary>The game modes a setting applies to (flags, values [P]).</summary>
    [Flags]
    public enum GameMode
    {
        ANY = 0,
        SANDBOX = 1,
        CAREER = 2,
        SCIENCE = 4,
        MISSION = 8,
    }

    /// <summary>A settings node: loads and saves its fields.</summary>
    public abstract class ParameterNode
    {
        public virtual void OnLoad(ConfigNode node)
        {
        }

        public virtual void OnSave(ConfigNode node)
        {
        }
    }

    /// <summary>A mod's settings page: its title, section, order and the game modes it shows in.</summary>
    public abstract class CustomParameterNode : ParameterNode
    {
        public abstract string Title { get; }

        public abstract string Section { get; }

        public virtual string DisplaySection => Section;

        public abstract int SectionOrder { get; }

        public abstract GameMode GameMode { get; }

        public abstract bool HasPresets { get; }

        public virtual void SetDifficultyPreset(Preset preset)
        {
        }

        public virtual bool Enabled(System.Reflection.MemberInfo member, GameParameters parameters) => true;

        public virtual bool Interactible(System.Reflection.MemberInfo member, GameParameters parameters) => true;

        public virtual System.Collections.IList ValidValues(System.Reflection.MemberInfo member) => null;
    }

    /// <summary>The difficulty presets (values [P]).</summary>
    public enum Preset
    {
        Easy = 0,
        Normal = 1,
        Moderate = 2,
        Hard = 3,
        Custom = 4,
    }

    /// <summary>A setting's UI: its title, tooltip and the modes it shows in.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class CustomParameterUI : Attribute
    {
        public CustomParameterUI(string title) => this.title = title;

        /// <summary>Plan 1634: properties, as SystemHeat's attribute blobs set them (named property arguments; they were fields).</summary>
        public string title { get; set; }

        public string toolTip { get; set; } = "";

        public bool autoPersistance = true;
        public bool newGameOnly;
        public GameMode gameMode = GameMode.ANY;
        public string unlockedDuringMission = "";
    }

    /// <summary>A float setting's range and step.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class CustomFloatParameterUI : CustomParameterUI
    {
        public CustomFloatParameterUI(string title) : base(title)
        {
        }

        public float minValue;
        public float maxValue = 1f;
        /// <summary>Plan 1634: an integer, as two corpus DLLs' attribute blobs give it (was a float).</summary>
        public int stepCount = 11;
        public string displayFormat = "N1";
        public bool asPercentage;
        public float logBase;
    }

    /// <summary>An integer setting's range and step.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class CustomIntParameterUI : CustomParameterUI
    {
        public CustomIntParameterUI(string title) : base(title)
        {
        }

        public int minValue;
        public int maxValue = 10;
        public int stepSize = 1;
        public string displayFormat = "N0";
    }

    /// <summary>Plan 2311 slice C: a text setting's title, tooltip, line count and persistence (the mods' attribute blobs set <c>lines</c> as an integer).</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class CustomStringParameterUI : CustomParameterUI
    {
        public CustomStringParameterUI(string title) : base(title)
        {
        }

        public int lines = 1;
    }

    private readonly Dictionary<Type, CustomParameterNode> _custom = new Dictionary<Type, CustomParameterNode>();

    /// <summary>The settings node types the game knows (the mods' loaded ones: filled on first ask [H]). Plan 1635: a field, as Contract Configurator binds it.</summary>
    public static List<Type> ParameterTypes = new List<Type>();

    /// <summary>A mod's settings node of a type, made on first ask with the values the mod declared.</summary>
    public CustomParameterNode CustomParams(Type type)
    {
        if (type == null || !typeof(CustomParameterNode).IsAssignableFrom(type) || type.IsAbstract)
            return null;
        if (!_custom.TryGetValue(type, out var node))
        {
            node = (CustomParameterNode)Activator.CreateInstance(type, nonPublic: true);
            _custom[type] = node;
            if (!ParameterTypes.Contains(type))
                ParameterTypes.Add(type);
        }
        return node;
    }

    public T CustomParams<T>() where T : CustomParameterNode => (T)CustomParams(typeof(T));
}
