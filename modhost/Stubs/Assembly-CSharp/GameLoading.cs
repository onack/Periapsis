// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1628: the loader-side stand-ins ModuleManager binds (load screen, trait configs, part upgrades, the timing manager), and the scenario runner,
// the in-game manual and the UI camera SCANsat and ModuleManager reach. Names and signatures are the corpus's member references (modsigs); behaviour
// is ours. The layer never runs a load screen: ModuleManager's loader is not started through it, so these let its types load [H].

/// <summary>The load screen: its loading steps and screens. Empty lists; no load screen is shown through the stand-in [H].</summary>
public partial class LoadingScreen : MonoBehaviour
{
    private static LoadingScreen _instance;

    /// <summary>One screen of the load screen (times in seconds).</summary>
    public partial class LoadingScreenState
    {
        public float displayTime;
        public float fadeInTime;
        public float fadeOutTime;
    }

    public List<LoadingSystem> loaders = new List<LoadingSystem>();

    public List<LoadingScreenState> Screens { get; } = new List<LoadingScreenState>();

    public static LoadingScreen Instance => _instance != null ? _instance : _instance = Make();

    /// <summary>
    /// Plan 1629: the load screen carries its canvas (ModuleManager puts its status lines on the first canvas under it). The canvas is disabled: the layer
    /// shows no load screen, so nothing on it is drawn [H].
    /// </summary>
    private static LoadingScreen Make()
    {
        var screen = new GameObject("LoadingScreen").AddComponent<LoadingScreen>();
        var canvas = new GameObject("LoadingScreenCanvas").AddComponent<Canvas>();
        canvas.transform.SetParent(screen.transform);
        canvas.enabled = false;
        UnityEngine.Object.DontDestroyOnLoad(screen.gameObject);
        return screen;
    }
}

namespace Experience
{
    /// <summary>The crew trait configs. None are loaded through the stand-in [H].</summary>
    public partial class ExperienceSystemConfig
    {
        public void LoadTraitConfigs()
        {
        }
    }
}

/// <summary>Part upgrades: the handler that fills them from the database. No upgrades through the stand-in [H].</summary>
public class PartUpgradeHandler
{
    private readonly Dictionary<string, Upgrade> _upgrades = new Dictionary<string, Upgrade>(StringComparer.Ordinal);
    private bool _filled;

    /// <summary>Plan 2365 (D): the upgrades, enumerated as the database holds them (RealFuels' <c>EntryCostDatabase.FillUpgradeList</c> walks them). Threw
    /// MissingMethodException there (the method was absent) and the entry costs were lost.</summary>
    public System.Collections.IEnumerator GetEnumerator() => ((System.Collections.IEnumerable)_upgrades.Values).GetEnumerator();

    /// <summary>Plan 2110: reads the database's <c>PARTUPGRADE</c> nodes (name, title, tech node).</summary>
    public void FillUpgrades()
    {
        _upgrades.Clear();
        foreach (var n in GameDatabase.Instance.GetConfigNodes("PARTUPGRADE"))
            if (n.GetValue("name") is { } name)
                _upgrades[name] = new Upgrade { name = name, title = n.GetValue("title") ?? "", techRequired = n.GetValue("techRequired") ?? "" };
        _filled = true;
    }

    /// <summary>
    /// Plan 2110: whether a part upgrade applies to a part. A sandbox game applies them when the difficulty setting allows part upgrades
    /// (<see cref="GameParameters.AdvancedParams.PartUpgradesInSandbox"/>); any other game applies an upgrade whose tech node is researched (all of them
    /// when the head gates nothing by tech). An upgrade no <c>PARTUPGRADE</c> config names is not applied outside sandbox [H].
    /// </summary>
    public bool IsEnabled(string name)
    {
        if (HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX)
            return HighLogic.CurrentGame.Parameters.CustomParams<GameParameters.AdvancedParams>().PartUpgradesInSandbox;
        if (!_filled)
            FillUpgrades();
        if (!_upgrades.TryGetValue(name, out var upgrade))
            return false;
        var researched = ResearchAndDevelopment.ResearchedNodes;
        return researched is null || upgrade.techRequired.Length == 0 || researched.Contains(upgrade.techRequired);
    }

    /// <summary>Plan 1633: one upgrade (B9PartSwitch).</summary>
    public class Upgrade
    {
        public string name = "";
        public string title = "";
        public string techRequired = "";

        /// <summary>Plan 2365 (D): the upgrade's entry cost (RealFuels' entry-cost database reads and writes it: <c>ldfld ... entryCost : float</c>).</summary>
        public float entryCost;
    }

    /// <summary>Plan 1633: an upgrade by name. The stand-in has none: null [H].</summary>
    public Upgrade GetUpgrade(string name) => null;

    /// <summary>Plan 1633: whether an upgrade is unlocked. True [H: the host does not track upgrades; a sandbox game has every upgrade].</summary>
    public bool IsUnlocked(string name) => true;

    /// <summary>Plan 2365 (D): marks an upgrade unlocked (RealFuels' <c>EntryCostDatabase.UpdateEntryCosts</c>). Nothing to store: every upgrade reads as
    /// unlocked here [H].</summary>
    public void SetUnlocked(string name, bool unlocked)
    {
    }
}

public class PartUpgradeManager
{
    public static PartUpgradeHandler Handler { get; } = new PartUpgradeHandler();
}

/// <summary>
/// The physics-step callback list (ModuleManager hooks a step). Plan 1629: the callbacks run every physics tick in stage order, the stages up to
/// <see cref="TimingStage.Earlyish"/> before the behaviours' FixedUpdate and the rest after it [H: where the game's own FixedUpdate falls among the
/// stages], each guarded (an exception is logged and the next runs).
/// </summary>
public class TimingManager : MonoBehaviour
{
    static TimingManager() => Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisFixedStages = PeriapsisRunStages;

    /// <summary>Plan 1629 (not a loader literal): runs the stages before (<paramref name="afterBehaviours"/> false) or after the behaviours' FixedUpdate.</summary>
    public static void PeriapsisRunStages(bool afterBehaviours)
    {
        foreach (TimingStage s in Enum.GetValues(typeof(TimingStage)))
            if ((s > TimingStage.Earlyish) == afterBehaviours && Fixed.TryGetValue(s, out var list))
                foreach (var a in list.ToArray())
                {
                    // Plan 1659 (diagnostics): a timing callback is not a script message, so the message watchdog never saw one stall.
                    Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisPhase = "timing " + s + " " + a.Method.DeclaringType?.FullName + "." + a.Method.Name;
                    Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Guard(() => a());
                }
    }

    /// <summary>The stages of a physics step (values [H]).</summary>
    public enum TimingStage
    {
        ObscenelyEarly = 0,
        Early = 1,
        Precalc = 2,
        Earlyish = 3,
        Normal = 4,
        FashionablyLate = 5,
        FlightIntegrator = 6,
        Late = 7,
        BetterLateThanNever = 8,
    }

    /// <summary>A callback without arguments (a delegate type: the compiler emits the (object, IntPtr) constructor).</summary>
    public delegate void UpdateAction();

    private static readonly Dictionary<TimingStage, List<UpdateAction>> Fixed = new Dictionary<TimingStage, List<UpdateAction>>();

    public static void FixedUpdateAdd(TimingStage stage, UpdateAction action)
    {
        if (action == null)
            return;
        if (!Fixed.TryGetValue(stage, out var list))
            Fixed[stage] = list = new List<UpdateAction>();
        list.Add(action);
    }

    public static void FixedUpdateRemove(TimingStage stage, UpdateAction action)
    {
        if (Fixed.TryGetValue(stage, out var list))
            list.Remove(action);
    }

    /// <summary>Plan 1628 (not a loader literal): runs the callbacks in stage order.</summary>
    public static void PeriapsisRunFixed()
    {
        foreach (TimingStage s in Enum.GetValues(typeof(TimingStage)))
            if (Fixed.TryGetValue(s, out var list))
                foreach (var a in list.ToArray())
                    a();
    }
}

/// <summary>The running scenario modules. The host sets the list for the scene (<see cref="PeriapsisLoaded"/>).</summary>
public class ScenarioRunner : MonoBehaviour
{
    /// <summary>Plan 1628 (not a loader literal): the scene's live scenario modules, kept by the host.</summary>
    public static List<ScenarioModule> PeriapsisLoaded { get; } = new List<ScenarioModule>();

    public static List<ScenarioModule> GetLoadedModules() => new List<ScenarioModule>(PeriapsisLoaded);
}

namespace KSPAssets.KSPedia
{
    /// <summary>The in-game manual. Not offered through the stand-in: show and hide do nothing [H].</summary>
    public class KSPediaSpawner : MonoBehaviour
    {
        public static void Show(KSP.UI.Screens.ApplicationLauncherButton button)
        {
        }

        public static void Show(string pageName, UnityEngine.UI.Button button)
        {
        }

        public static void Hide()
        {
        }
    }
}

namespace KSP.UI
{
    /// <summary>The UI camera. None: the host draws the UI [H].</summary>
    public class UIMainCamera : MonoBehaviour
    {
        public static Camera Camera => null;
    }
}

/// <summary>Plan 1630: the game's named prefab store (B9 Part Switch's generic and Contract Configurator's object lookup, modsigs). The stand-in has
/// no stock prefabs, so every lookup finds none (null) [H: the original's store holds the game's own UI prefabs, none of which we ship].</summary>
public partial class AssetBase : MonoBehaviour
{
    /// <summary>
    /// Plan 1633: the game's prefab of a component type by name. The layer holds none of the game's prefabs; a component type gets an inactive object of
    /// that name carrying one, kept per name, so a mod that copies it (B9PartSwitch's tooltip prefab: measured, a null here threw in its loader) goes on [H].
    /// Anything else is null.
    /// </summary>
    public static T GetPrefab<T>(string name)
    {        if (!typeof(Component).IsAssignableFrom(typeof(T)) || typeof(T).IsAbstract)
            return default;
        var key = (name ?? "") + "|" + typeof(T).FullName;
        if (!Made.TryGetValue(key, out var made) || made == null)
        {
            var go = new GameObject(name ?? typeof(T).Name);
            go.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(go);
            Made[key] = made = go.AddComponent(typeof(T));
            if (name == "Tooltip_TitleAndText")
                PeriapsisTitleAndText(go);
        }
        return (T)(object)made;
    }

    /// <summary>
    /// Plan 1634: the title-and-text tooltip prefab's structure (B9PartSwitch builds its subtype tooltip from a copy of it): two children, "Title" and
    /// "Text", each a text-mesh label with a layout element. The names are the mod's literals (its user strings); the layout values are the defaults [H].
    /// Nothing draws it: the head shows its own tooltips.
    /// </summary>
    private static void PeriapsisTitleAndText(GameObject root)
    {
        foreach (var child in new[] { "Title", "Text" })
        {
            var c = new GameObject(child);
            c.transform.parent = root.transform;
            c.AddComponent<TMPro.TextMeshProUGUI>();
            c.AddComponent<UnityEngine.UI.LayoutElement>();
        }
        root.AddComponent<UnityEngine.UI.LayoutElement>();
    }

    private static readonly System.Collections.Generic.Dictionary<string, Component> Made = new System.Collections.Generic.Dictionary<string, Component>();

    /// <summary>The game's prefab object by name: an inactive, empty object of that name, kept per name, so a mod that adds its component to the stock
    /// dialog prefab (the background-simulation mod's science-dialog hook: a null here stopped its whole start-up) goes on. Nothing is drawn from it [H].</summary>
    public static GameObject GetPrefab(string name)
    {
        var key = (name ?? "") + "|GameObject";
        if (!MadeObjects.TryGetValue(key, out var go) || go == null)
        {
            go = new GameObject(name ?? "Prefab");
            go.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(go);
            MadeObjects[key] = go;
        }
        return go;
    }

    private static readonly System.Collections.Generic.Dictionary<string, GameObject> MadeObjects = new System.Collections.Generic.Dictionary<string, GameObject>();
}
