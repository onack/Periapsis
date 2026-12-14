// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1660 (ADR-020): what the building-levels mod (CustomBarnKit.dll, modsigs) binds to beyond plan 1629's career factors: the career variables
// as an overridable component (the mod replaces the instance with its own subclass, which overrides every limit), the facility upgrade objects it
// re-levels, the comm network's reset and range settings, and the advanced and comm-network game settings. Values are the stand-in's everything-unlocked
// sandbox [H] unless labelled; the mod's own numbers come from its config.

/// <summary>A curve of doubles keyed by double (the comm network's range curves); keys load from a node's <c>key</c> values (time value).</summary>
public class DoubleCurve
{
    private readonly List<(double T, double V)> _keys = new List<(double T, double V)>();

    public DoubleCurve()
    {
    }

    public void Load(ConfigNode node)
    {
        _keys.Clear();
        if (node == null)
            return;
        foreach (var v in node.GetValues("key"))
        {
            var p = v.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 2 && double.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t)
                && double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y))
                _keys.Add((t, y));
        }
        _keys.Sort((a, b) => a.T.CompareTo(b.T));
    }

    /// <summary>Linear between keys, clamped at the ends [H: the original eases with tangents].</summary>
    public double Evaluate(double t)
    {
        if (_keys.Count == 0)
            return 0;
        if (t <= _keys[0].T)
            return _keys[0].V;
        for (var i = 1; i < _keys.Count; i++)
            if (t <= _keys[i].T)
            {
                var (t0, v0) = _keys[i - 1];
                var (t1, v1) = _keys[i];
                return t1 - t0 > 1e-12 ? v0 + (v1 - v0) * (t - t0) / (t1 - t0) : v1;
            }
        return _keys[_keys.Count - 1].V;
    }
}

/// <summary>A level's descriptive text in the building's upgrade window (a type the mod names; nothing reads it here).</summary>
public class KSCUpgradeableLevelText : ScriptableObject
{
}

/// <summary>The eva parachute module (a type the mod names; crews here carry none [H]).</summary>
public class ModuleEvaChute : ModuleParachute
{
}

/// <summary>
/// Plan 1861: the game's events the planet-pack mods read or fire. <c>OnKSCFacilityUpgraded</c> is raised with the upgraded facility and its new level
/// (Kopernicus's space-centre patch adds a handler); nothing of the stand-in raises it yet [H].
/// </summary>
public static partial class GameEvents
{
    public static EventData<Upgradeables.UpgradeableFacility, int> OnKSCFacilityUpgraded = new EventData<Upgradeables.UpgradeableFacility, int>("OnKSCFacilityUpgraded");

    /// <summary>Plan 1861: raised when a space-centre structure is repaired (Kopernicus's space-centre patch adds a handler; nothing raises it here [H]).</summary>
    public static EventData<DestructibleBuilding> OnKSCStructureRepaired = new EventData<DestructibleBuilding>("OnKSCStructureRepaired");
}

/// <summary>Plan 1861: a space-centre structure that can be damaged and repaired (its type only; the stand-in builds none [H]).</summary>
public partial class DestructibleBuilding : MonoBehaviour
{
}

namespace Upgradeables
{
    /// <summary>The stat lines of a building level.</summary>
    public class KSCFacilityLevelText
    {
        public SpaceCenterFacility facility;
        public string linePrefix = "";
        public string textBase = "";

        public KSCFacilityLevelText()
        {
        }
    }

    /// <summary>A building with levels: the mod sets each level's cost and text and the level count.</summary>
    public class UpgradeableObject : MonoBehaviour
    {
        public string id = "";

        private int _level;

        /// <summary>One level: its cost, texts and the model it shows (none here).</summary>
        public class UpgradeLevel
        {
            public float levelCost;
            public KSCUpgradeableLevelText levelText;
            public KSCFacilityLevelText levelStats;
            public GameObject facilityInstance;
            public GameObject facilityPrefab;

            /// <summary>Plan 1898: the game gives each level its text object; a mod's addon reads it when it rebuilds the levels (a null one threw in Custom Barn Kit's upgrade pricing).</summary>
            public UpgradeLevel()
            {
                levelText = new KSCUpgradeableLevelText();
                levelStats = new KSCFacilityLevelText();
                facilityPrefab = new GameObject("FacilityLevelPrefab");
            }

            public bool Spawned => facilityInstance != null;

            public void Setup(UpgradeableObject host)
            {
            }

            public void Despawn() => facilityInstance = null;
        }

        public UpgradeLevel[] UpgradeLevels { get; set; } = { new UpgradeLevel(), new UpgradeLevel(), new UpgradeLevel() };

        public int FacilityLevel => _level;

        public int MaxLevel => Math.Max(0, (UpgradeLevels?.Length ?? 1) - 1);

        public void SetupLevels()
        {
        }

        public void setLevel(int level) => _level = Math.Max(0, Math.Min(MaxLevel, level));
    }

    /// <summary>A space-centre building's upgradeable part.</summary>
    public class UpgradeableFacility : UpgradeableObject
    {
        public void Load(ConfigNode node)
        {
            if (node != null && int.TryParse(node.GetValue("lvl") ?? "", out var l))
                setLevel(l);
        }
    }
}

public partial class ScenarioUpgradeableFacilities
{
    /// <summary>A building's saved node and its live objects (empty: our hub's buildings are not stand-in objects [H]).</summary>
    public class ProtoUpgradeable
    {
        public ConfigNode configNode = new ConfigNode();
        public List<Upgradeables.UpgradeableFacility> facilityRefs = new List<Upgradeables.UpgradeableFacility>();
    }

    public static Dictionary<string, ProtoUpgradeable> protoUpgradeables = new Dictionary<string, ProtoUpgradeable>();
}

public partial class GameParameters
{
    /// <summary>The advanced settings (custom parameters' form).</summary>
    public partial class AdvancedParams : CustomParameterNode
    {
        public bool ActionGroupsAlways;

        public override string Title => "Advanced";
        public override string Section => "Advanced";
        public override int SectionOrder => 0;
        public override GameMode GameMode => GameMode.ANY;
        public override bool HasPresets => false;
    }
}

namespace CommNet
{
    /// <summary>The comm network settings (custom parameters' form); the normal preset's ground-station modifier 1 [P].</summary>
    public partial class CommNetParams : GameParameters.CustomParameterNode
    {
        public float DSNModifier = 1f;

        public override string Title => "CommNet";
        public override string Section => "CommNet";
        public override int SectionOrder => 0;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override bool HasPresets => false;
    }

    /// <summary>The comm network's live object: none runs here (the network is off), so the instance is null and a reset does nothing.</summary>
    public partial class CommNetNetwork : MonoBehaviour
    {
        private static CommNetNetwork _instance;

        /// <summary>Plan 2360: the network object (one, made when first asked). Each vessel's link comes from the sim's network through
        /// <c>Vessel.connection</c>; a mod's comms wait for this and <see cref="Initialized"/> before they read it.</summary>
        public static CommNetNetwork Instance => _instance != null ? _instance : _instance = new GameObject("CommNetNetwork").AddComponent<CommNetNetwork>();

        public static void Reset()
        {
        }
    }
}
