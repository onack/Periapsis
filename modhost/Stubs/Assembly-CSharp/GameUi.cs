// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.ModHost.Native.Engine;
using Periapsis.ModHost.Native.Game;
using UnityEngine;
using UnityEngine.UI;

// Plan 1622 (ADR-020): the game's UI roots, vessel modules, physics globals, input locks, key bindings, skins and popup dialogs that the load census
// ranked highest (names and member shapes from modsigs over the corpus DLLs; behaviour from the archived modder API reference where it says, otherwise
// marked). Popup dialogs are built as canvas UI under the dialog canvas, so the canvas recorder draws them through the GUI model.

/// <summary>
/// A per-vessel behaviour. The host adds every loaded subclass to each stand-in vessel's object (script reference of the modder API: "VesselModules are
/// added to every vessel"); <c>Awake</c> sets <see cref="vessel"/> and calls <see cref="OnAwake"/>, <c>Start</c> calls <see cref="OnStart"/>.
/// </summary>
public partial class VesselModule : MonoBehaviour
{
    /// <summary>When a module runs. Values <c>[H]</c>: only the host reads them, and it treats any value as "runs".</summary>
    [Flags]
    public enum Activation
    {
        Never = 0,
        FlightScene = 1,
        LoadedVessels = 2,
        UnloadedVessels = 4,
        AlwaysActive = 7,
    }

    public Vessel vessel;

    public VesselModule()
    {
    }

    protected void Awake()
    {
        vessel = GetComponent<Vessel>();
        OnAwake();
    }

    protected void Start() => OnStart();

    protected virtual void OnAwake()
    {
    }

    protected virtual void OnStart()
    {
    }

    protected virtual void OnLoad(ConfigNode node)
    {
    }

    protected virtual void OnSave(ConfigNode node)
    {
    }

    public virtual Activation GetActivation() => Activation.AlwaysActive;

    public virtual bool ShouldBeActive() => true;

    public virtual int GetOrder() => 999;

    public Vessel Vessel => vessel;

    /// <summary>Plan 1625 (not a loader literal): the host loads the module's saved node (its <c>OnLoad</c>).</summary>
    public void PeriapsisLoad(ConfigNode node) => OnLoad(node);

    /// <summary>Plan 1625 (not a loader literal): the host saves the module into <paramref name="node"/> (its <c>OnSave</c>).</summary>
    public void PeriapsisSave(ConfigNode node) => OnSave(node);
}

/// <summary>
/// Plan 1910: a window's drag handle, a type in the global namespace. Kopernicus's missing-textures window names it (its IL binds the type; it reads no
/// member of it), so a load of that method threw <c>TypeLoadException</c> until the type existed. Nothing drags here: the window is a canvas the host draws.
/// </summary>
public partial class DragPanel : MonoBehaviour
{
}

/// <summary>The editor's screens. Values <c>[H]</c>.</summary>
public enum EditorScreen
{
    Parts = 0,
    Actions = 1,
    Crew = 2,
    Cargo = 3,
}

namespace KSP.UI.Screens
{
    /// <summary>The craft browser (only its load type is named).</summary>
    public class CraftBrowserDialog : MonoBehaviour
    {
        /// <summary>How a craft was loaded. Values <c>[H]</c>.</summary>
        public enum LoadType
        {
            Normal = 0,
            Merge = 1,
        }
    }

    /// <summary>
    /// Plan 1752: the editor's part-list categories, which a mod adds its own filters to (Kerbal Planetary Base Systems' surface structures). The stand-in
    /// keeps the categories as data. Plan 2158: the filters a mod adds while the editor's toolbar is ready (<see cref="PeriapsisBeginEditor"/> starts that
    /// pass, then the scene start fires <c>GameEvents.onGUIEditorToolbarReady</c>) are read by the head (<see cref="PeriapsisCustomFilters"/>) and drawn as
    /// part-list buttons: a subcategory that came with a test lists the parts the test accepts.
    /// </summary>
    public class PartCategorizer
    {
        /// <summary>The display name of the stock "Filter by function" category, the one Community Category Kit finds by it [P: the key it compares with].</summary>
        public const string FunctionDisplayName = "#autoLOC_453547";

        /// <summary>A category or a subcategory of the part list (its button is data here).</summary>
        public class Category
        {
            public PartCategorizerButton button;
            public List<Category> subcategories = new List<Category>();

            /// <summary>Plan 2158: the test a custom subcategory came with (null: a stock category or a custom one that gave none).</summary>
            public Func<AvailablePart, bool> PeriapsisFilter;

            /// <summary>Plan 2158: the picture a custom category came with (null: none given).</summary>
            public RUI.Icons.Selectable.Icon PeriapsisIcon;

            /// <summary>Plan 2158: the category this one was added under (null: a top-level one).</summary>
            public Category PeriapsisParent;

            /// <summary>Plan 2158: true when a mod added it during the editor's toolbar-ready pass, so the next editor start takes it away [H].</summary>
            public bool PeriapsisFromEditorStart;

            /// <summary>Plan 2158: removes the subcategory from its parent (the head lists what is left).</summary>
            public void DeleteSubcategory() => PeriapsisParent?.subcategories.Remove(this);
        }

        public static PartCategorizer Instance = new PartCategorizer();

        public List<Category> filters = new List<Category>
        {
            new Category { button = new PartCategorizerButton { categoryName = "Filter by Function", categorydisplayName = FunctionDisplayName } },
        };

        private bool _inEditorStart;

        /// <summary>
        /// Plan 2158: the editor's toolbar is about to be ready. What a mod added in the last editor start goes (the game builds its categorizer again
        /// with the editor, so a handler that runs again does not add its filter twice); the filters added from here to <see cref="PeriapsisEndEditor"/>
        /// are tagged as this start's.
        /// </summary>
        public static void PeriapsisBeginEditor()
        {
            var self = Instance;
            self.filters.RemoveAll(c => c.PeriapsisFromEditorStart);
            foreach (var c in self.filters)
                c.subcategories.RemoveAll(s => s.PeriapsisFromEditorStart);
            self._inEditorStart = true;
        }

        /// <summary>Plan 2158: the toolbar-ready pass is over; a filter added now is not taken away by the next start.</summary>
        public static void PeriapsisEndEditor() => Instance._inEditorStart = false;

        /// <summary>Plan 2158: every subcategory a mod gave a test for, with the category it sits under (the head's filter buttons), in the order added.</summary>
        public static List<(Category Parent, Category Filter)> PeriapsisCustomFilters()
        {
            var found = new List<(Category, Category)>();
            foreach (var parent in Instance.filters)
            {
                foreach (var sub in parent.subcategories)
                    if (sub.PeriapsisFilter is not null)
                        found.Add((parent, sub));
            }
            return found;
        }

        public static Category AddCustomFilter(string name, string displayName, RUI.Icons.Selectable.Icon icon, Color color)
        {
            var category = new Category
            {
                button = new PartCategorizerButton { categoryName = name, categorydisplayName = displayName }, PeriapsisIcon = icon,
                PeriapsisFromEditorStart = Instance._inEditorStart,
            };
            Instance.filters.Add(category);
            return category;
        }

        public static Category AddCustomSubcategoryFilter(Category parent, string name, string displayName, RUI.Icons.Selectable.Icon icon,
            Func<AvailablePart, bool> filter)
        {
            var category = new Category
            {
                button = new PartCategorizerButton { categoryName = name, categorydisplayName = displayName }, PeriapsisFilter = filter, PeriapsisIcon = icon,
                PeriapsisParent = parent, PeriapsisFromEditorStart = Instance._inEditorStart,
            };
            parent?.subcategories.Add(category);
            return category;
        }
    }

    /// <summary>Plan 1752: a part-list category button (its names only; see <see cref="PartCategorizer"/>).</summary>
    public class PartCategorizerButton
    {
        public string categoryName;
        public string categorydisplayName;
    }
}

namespace RUI.Icons.Selectable
{
    /// <summary>Plan 1752: an icon for a part-list category (its textures are kept; nothing is drawn).</summary>
    public class Icon
    {
        public Icon(string name, Texture normal, Texture selected, bool useIconGradient)
        {
            Name = name;
            Normal = normal;
            Selected = selected;
            UseIconGradient = useIconGradient;
        }

        public string Name { get; }
        public Texture Normal { get; }
        public Texture Selected { get; }
        public bool UseIconGradient { get; }
    }
}

namespace KSP.UI
{
    /// <summary>
    /// The UI root: screen canvases a mod parents its windows to. Made on first ask, one object with four canvases (app, action, dialog, tooltip), each
    /// the screen's size and marked <see cref="Canvas.PeriapsisHostCanvas"/>, so every window under them is drawn as its own window [H: the original's
    /// canvas order and scaling are not mirrored].
    /// </summary>
    public partial class UIMasterController : MonoBehaviour
    {
        private static UIMasterController _instance;

        /// <summary>Whether the game's UI is shown. A mod's OnGUI returns at once while it is false: KIS draws its inventory window only when true
        /// (plan 1871; plan 1758 set it false so KAS's OnGUI stayed quiet). The head draws the mods' windows, so the UI is shown.</summary>
        public bool IsUIShowing => true;

        public Canvas appCanvas;
        public Canvas actionCanvas;
        public Canvas dialogCanvas;
        public Canvas tooltipCanvas;
        public Canvas mainCanvas;

        public static UIMasterController Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("_UIMaster");
                    _instance = go.AddComponent<UIMasterController>();
                    _instance.mainCanvas = HostCanvas("MainCanvas", go.transform);
                    _instance.appCanvas = HostCanvas("AppCanvas", go.transform);
                    _instance.actionCanvas = HostCanvas("ActionCanvas", go.transform);
                    _instance.dialogCanvas = HostCanvas("DialogCanvas", go.transform);
                    _instance.tooltipCanvas = HostCanvas("TooltipCanvas", go.transform);
                    UnityEngine.Object.DontDestroyOnLoad(go);
                }
                return _instance;
            }
        }

        /// <summary>Plan 1622 (not a loader literal): a fresh world forgets the UI root.</summary>
        public static void ResetForHost() => _instance = null;

        private static Canvas HostCanvas(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.AddComponent<RectTransform>();
            var c = go.AddComponent<Canvas>();
            c.PeriapsisHostCanvas = true;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(Screen.width, Screen.height);
            rt.anchoredPosition = new Vector2(Screen.width / 2f, Screen.height / 2f);
            // A canvas object has no parent canvas, so each of the four is a root canvas; the holder is a plain object.
            go.transform.SetParent(parent);
            return c;
        }

        /// <summary>Keeps a rectangle inside the screen (pixels, origin at the canvas centre) [P: the name; the clamp is ours].</summary>
        public static void ClampToScreen(RectTransform rect, Vector2 border)
        {
            if (rect == null)
                return;
            var p = rect.anchoredPosition;
            var halfW = Screen.width / 2f - border.x;
            var halfH = Screen.height / 2f - border.y;
            rect.anchoredPosition = new Vector2(Math.Max(-halfW, Math.Min(halfW, p.x)), Math.Max(-halfH, Math.Min(halfH, p.y)));
        }
    }
}

/// <summary>The physics settings of the install's <c>Physics.cfg</c>; each getter reads the key of its name (first letter lower case).</summary>
public partial class PhysicsGlobals : MonoBehaviour
{
    private static PhysicsGlobals _instance;

    public static PhysicsGlobals Instance => _instance ?? (_instance = new GameObject("PhysicsGlobals").AddComponent<PhysicsGlobals>());

    /// <summary>Standard gravity, m/s² (the defined value; our sim uses the same constant).</summary>
    public static double GravitationalAcceleration = 9.80665;

    public static string PhysicsDatabaseFilename { get; set; } = "Physics.cfg";

    public bool LoadDatabase() => true;

    private static double Value(string key, double fallback) => GameHooks.PhysicsValue?.Invoke(key) ?? fallback;

    // The fallbacks are the reference install's Physics.cfg values [C: read from the file]; the host gives the configured install's.
    public static double SolarLuminosityAtHome { get => Value("solarLuminosityAtHome", 1360.0); set { } }
    public static double SpaceTemperature => Value("spaceTemperature", 4.0);
    public static double InternalHeatProductionFactor => Value("internalHeatProductionFactor", 0.025);
    public static double NewtonianTemperatureFactor => Value("newtonianTemperatureFactor", 1.0);
    public static double NewtonianConvectionFactorBase => Value("newtonianConvectionFactorBase", 8.14);
    public static double NewtonianConvectionFactorTotal => Value("newtonianConvectionFactorTotal", 4.0);
    public static double NewtonianDensityExponent => Value("newtonianDensityExponent", 0.5);
    public static double NewtonianVelocityExponent => Value("newtonianVelocityExponent", 1.0);
    public static double NewtonianMachTempLerpStartMach => Value("newtonianMachTempLerpStartMach", 2.0);
    public static double NewtonianMachTempLerpEndMach => Value("newtonianMachTempLerpEndMach", 5.0);
    public static double NewtonianMachTempLerpExponent => Value("newtonianMachTempLerpExponent", 3.0);
    public static double MachConvectionFactor => Value("machConvectionFactor", 7.0);
    public static double MachConvectionDensityExponent => Value("machConvectionDensityExponent", 0.5);
    public static double MachConvectionVelocityExponent => Value("machConvectionVelocityExponent", 3.0);
    public static double MachTemperatureScalar => Value("machTemperatureScalar", 21.0);
    public static double MachTemperatureVelocityExponent => Value("machTemperatureVelocityExponent", 0.75);
    public static float MaxAngularVelocity => (float)Value("maxAngularVelocity", 50.0);

    /// <summary>kPa to standard atmospheres (1 atm = 101.325 kPa, the defined value).</summary>
    public static double KpaToAtmospheres => 1.0 / 101.325;
}

/// <summary>Which inputs a lock blocks. Underlying type <c>[P]</c> (64 bits); the named values <c>[H]</c> (a mod compiles its constants in; the host only ORs them).</summary>
[Flags]
public enum ControlTypes : ulong
{
    None = 0,
    PITCH = 1,
    ROLL = 2,
    YAW = 4,
    THROTTLE = 8,
    STAGING = 16,
    CAMERAMODES = 32,
    ALL = ulong.MaxValue,
}

/// <summary>Named input locks (each lock is a set of <see cref="ControlTypes"/>); the host's own input is not affected [H].</summary>
public static class InputLockManager
{
    private static readonly Dictionary<string, ControlTypes> Locks = new Dictionary<string, ControlTypes>();

    public static ControlTypes lockMask
    {
        get
        {
            ControlTypes m = 0;
            foreach (var l in Locks.Values)
                m |= l;
            return m;
        }
    }

    public static ControlTypes SetControlLock(ControlTypes locks, string lockID)
    {
        Locks[lockID ?? ""] = locks;
        return lockMask;
    }

    public static ControlTypes SetControlLock(string lockID) => SetControlLock(ControlTypes.ALL, lockID);

    public static void RemoveControlLock(string lockID) => Locks.Remove(lockID ?? "");

    public static void ClearControlLocks() => Locks.Clear();

    /// <summary>The held locks as "id=mask" text (a host diagnostic: which lock keeps the head's keys away).</summary>
    public static string DescribeLocks()
    {
        var parts = new List<string>();
        foreach (var l in Locks)
            parts.Add(l.Key + "=" + (ulong)l.Value);
        return string.Join(", ", parts);
    }

    public static bool IsLocked(ControlTypes types) => (lockMask & types) != 0;

    public static bool IsUnlocked(ControlTypes types) => (lockMask & types) == 0;

    public static ControlTypes GetControlLock(string lockID) => Locks.TryGetValue(lockID ?? "", out var l) ? l : ControlTypes.None;
}

/// <summary>A key with modifiers (only the key is kept).</summary>
public class KeyCodeExtended
{
    public KeyCode code;

    public KeyCodeExtended()
    {
    }

    public KeyCodeExtended(KeyCode code) => this.code = code;
}

/// <summary>A configurable key: down while the player's key (forwarded by the head into the stand-in <c>Input</c>, plan 2119) is. The input locks are not
/// consulted [H]: KIS's placement pointer reads the rotation keys while its own lock is up.</summary>
public class KeyBinding
{
    public KeyCodeExtended primary = new KeyCodeExtended();
    public KeyCodeExtended secondary = new KeyCodeExtended();

    public KeyBinding()
    {
    }

    public KeyBinding(KeyCode code) => primary = new KeyCodeExtended(code);

    public string name => primary.code.ToString();

    public bool GetKey(bool ignoreInputLock = false) => Down(UnityEngine.Input.GetKey);

    public bool GetKeyDown(bool ignoreInputLock = false) => Down(UnityEngine.Input.GetKeyDown);

    public bool GetKeyUp(bool ignoreInputLock = false) => Down(UnityEngine.Input.GetKeyUp);

    private bool Down(System.Func<KeyCode, bool> read) =>
        (primary.code != KeyCode.None && read(primary.code)) || (secondary.code != KeyCode.None && read(secondary.code));
}

/// <summary>Plan 1865 (Kerbal Inventory System's editor pointer reads these when it updates): the editor's rotation keys. Plan 2119 (slice 2): bound to the
/// game's defaults (W and S pitch, A and D yaw, Q and E roll, Space resets, R toggles the symmetry method [H]); the head sets them from the player's own keys
/// when it forwards the keyboard (the key state's editor keys).</summary>
public partial class GameSettings
{
    public static KeyBinding Editor_pitchDown = new KeyBinding(KeyCode.S);
    public static KeyBinding Editor_pitchUp = new KeyBinding(KeyCode.W);
    public static KeyBinding Editor_resetRotation = new KeyBinding(KeyCode.Space);
    public static KeyBinding Editor_rollLeft = new KeyBinding(KeyCode.Q);
    public static KeyBinding Editor_rollRight = new KeyBinding(KeyCode.E);
    public static KeyBinding Editor_toggleSymMethod = new KeyBinding(KeyCode.R);
    public static KeyBinding Editor_yawLeft = new KeyBinding(KeyCode.A);
    public static KeyBinding Editor_yawRight = new KeyBinding(KeyCode.D);
}

/// <summary>A style state of a dialog skin.</summary>
public class UIStyleState
{
    public Sprite background;
    public Color textColor = Color.white;
}

/// <summary>A style of a dialog skin.</summary>
public partial class UIStyle
{
    public string name = "";
    public UIStyleState normal = new UIStyleState();
    public UIStyleState active = new UIStyleState();
    public UIStyleState highlight = new UIStyleState();
    public UIStyleState disabled = new UIStyleState();
    public TextAnchor alignment;
    public int fontSize = 14;
    public FontStyle fontStyle;
    public bool wordWrap;
    public bool stretchWidth;
    public bool stretchHeight;
    public float fixedWidth;
    public float fixedHeight;

    public UIStyle()
    {
    }

    public UIStyle(UIStyle style)
    {
        if (style == null)
            return;
        name = style.name;
        normal = style.normal;
        active = style.active;
        highlight = style.highlight;
        disabled = style.disabled;
        alignment = style.alignment;
        fontSize = style.fontSize;
        fontStyle = style.fontStyle;
        wordWrap = style.wordWrap;
    }
}

/// <summary>A dialog skin: a style per control kind (drawn by the GUI model's own theme, so only the names matter here).</summary>
public partial class UISkinDef
{
    public string name = "";
    public UIStyle box = new UIStyle();
    public UIStyle button = new UIStyle();
    public UIStyle label = new UIStyle();
    public UIStyle textField = new UIStyle();
    public UIStyle textArea = new UIStyle();
    public UIStyle toggle = new UIStyle();
    public UIStyle window = new UIStyle();
    public UIStyle horizontalScrollbar = new UIStyle();
    public UIStyle horizontalScrollbarThumb = new UIStyle();
    public UIStyle horizontalSlider = new UIStyle();
    public UIStyle horizontalSliderThumb = new UIStyle();
    public UIStyle verticalScrollbar = new UIStyle();
    public UIStyle verticalScrollbarThumb = new UIStyle();
    public UIStyle verticalSlider = new UIStyle();
    public UIStyle verticalSliderThumb = new UIStyle();
    public UIStyle scrollView = new UIStyle();

    public UISkinDef()
    {
    }
}

/// <summary>The dialog skins: one default skin; a skin by any name is the default <c>[H]</c>.</summary>
public static partial class UISkinManager
{
    public static UISkinDef defaultSkin = new UISkinDef { name = "KSP window 2" };

    public static UISkinDef GetSkin(string skinName) => defaultSkin;

    /// <summary>Plan 1627: the game's text font (SCANsat gives it to the text it makes). One named asset with no glyphs; the head draws its own font [H].</summary>
    public static TMPro.TMP_FontAsset TMPFont { get; } = new TMPro.TMP_FontAsset { name = "Default UI font" };
}

/// <summary>Game-object helpers (modsigs: extension methods on GameObject and Component).</summary>
public static partial class GameObjectExtension
{
    public static T AddOrGetComponent<T>(this GameObject go) where T : Component => go.GetComponent<T>() ?? go.AddComponent<T>();

    /// <summary>The first object under <paramref name="go"/> (itself included, depth first) with that name.</summary>
    public static GameObject GetChild(this GameObject go, string name)
    {
        if (go == null)
            return null;
        if (go.name == name)
            return go;
        foreach (Transform child in go.transform)
            if (GetChild(child.gameObject, name) is GameObject hit)
                return hit;
        return null;
    }

    public static T GetComponentCached<T>(this Component c, ref T cache) where T : Component => cache != null ? cache : cache = c.GetComponent<T>();

    public static T GetComponentCached<T>(this GameObject go, ref T cache) where T : Component => cache != null ? cache : cache = go.GetComponent<T>();

    public static T GetComponentUpwards<T>(this GameObject go) where T : Component => go == null ? null : go.GetComponentInParent<T>();

    public static void SetLayerRecursive(this GameObject go, int layer, int ignoreLayersMask = 0)
    {
        if (go == null)
            return;
        if ((ignoreLayersMask & (1 << go.layer)) == 0)
            go.layer = layer;
        foreach (Transform child in go.transform)
            SetLayerRecursive(child.gameObject, layer, ignoreLayersMask);
    }
}

/// <summary>Double-precision maths helpers.</summary>
public static partial class UtilMath
{
    public static double Clamp01(double v) => v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : v;

    public static double Clamp(double v, double min, double max) => v < min ? min : v > max ? max : v;

    public static double LerpUnclamped(double a, double b, double t) => a + (b - a) * t;

    public static double Lerp(double a, double b, double t) => LerpUnclamped(a, b, Clamp01(t));

    public static double Max(params double[] values)
    {
        var m = double.NegativeInfinity;
        foreach (var v in values)
            if (v > m)
                m = v;
        return m;
    }

    public static double Min(params double[] values)
    {
        var m = double.PositiveInfinity;
        foreach (var v in values)
            if (v < m)
                m = v;
        return m;
    }
}

// ---- popup dialogs --------------------------------------------------------------------------------------------------------------------------------

/// <summary>A dialog element. <see cref="Create"/> builds it as canvas UI under a parent; <see cref="uiItem"/> is the object it built.</summary>
public class DialogGUIBase
{
    public GameObject uiItem;
    public string name = "";
    public string OptionText = "";
    public List<DialogGUIBase> children = new List<DialogGUIBase>();
    public float width = -1f;
    public float height = -1f;

    public DialogGUIBase()
    {
    }

    /// <summary>Builds this element (and its children) under <paramref name="parent"/>; <paramref name="dismiss"/> closes the dialog.</summary>
    internal virtual GameObject Create(Transform parent, Action dismiss)
    {
        uiItem = new GameObject(string.IsNullOrEmpty(name) ? GetType().Name : name);
        uiItem.AddComponent<RectTransform>();
        uiItem.transform.SetParent(parent);
        if (width > 0f || height > 0f)
        {
            var le = uiItem.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.preferredHeight = height;
        }
        foreach (var c in children)
            c?.Create(uiItem.transform, dismiss);
        return uiItem;
    }

    /// <summary>Plan 1622: refreshes text that a function gives (each GUI pass).</summary>
    internal virtual void Refresh()
    {
        foreach (var c in children)
            c?.Refresh();
    }
}

/// <summary>A text line; the text may come from a function, read again each pass.</summary>
public class DialogGUILabel : DialogGUIBase
{
    private readonly Func<string> _text;
    private Text _label;

    public DialogGUILabel(string message, UIStyle style, bool expandW = false, bool expandH = false) => OptionText = message ?? "";

    public DialogGUILabel(string message, bool centered = false, bool expandW = false) => OptionText = message ?? "";

    public DialogGUILabel(Func<string> getString, bool expandW = false, bool expandH = false) => _text = getString;

    public DialogGUILabel(Func<string> getString, UIStyle style, bool expandW = false, bool expandH = false) => _text = getString;

    internal override GameObject Create(Transform parent, Action dismiss)
    {
        var go = base.Create(parent, dismiss);
        _label = go.AddComponent<Text>();
        Refresh();
        return go;
    }

    internal override void Refresh()
    {
        if (_label != null)
            _label.text = _text != null ? SafeText(_text) : OptionText;
    }

    private static string SafeText(Func<string> f)
    {
        string s = null;
        EngineRuntime.Current.Guard(() => s = f());
        return s ?? "";
    }
}

/// <summary>A button; a click calls the callback and, when <c>dismissOnSelect</c>, closes the dialog.</summary>
public class DialogGUIButton : DialogGUIBase
{
    protected readonly Action OnClick;
    private readonly bool _dismiss;

    public DialogGUIButton(string optionText, Callback onSelected) : this(optionText, onSelected, true)
    {
    }

    public DialogGUIButton(string optionText, Callback onSelected, bool dismissOnSelect)
    {
        OptionText = optionText ?? "";
        OnClick = onSelected == null ? null : new Action(() => onSelected());
        _dismiss = dismissOnSelect;
    }

    public DialogGUIButton(string optionText, Callback onSelected, float w, float h, bool dismissOnSelect, params DialogGUIBase[] options)
        : this(optionText, onSelected, dismissOnSelect)
    {
        width = w;
        height = h;
        if (options != null)
            children.AddRange(options);
    }

    protected DialogGUIButton(string optionText, Action onSelected, bool dismissOnSelect)
    {
        OptionText = optionText ?? "";
        OnClick = onSelected;
        _dismiss = dismissOnSelect;
    }

    internal override GameObject Create(Transform parent, Action dismiss)
    {
        var go = base.Create(parent, dismiss);
        var button = go.AddComponent<Button>();
        var caption = new GameObject("Text");
        caption.AddComponent<RectTransform>();
        caption.transform.SetParent(go.transform);
        caption.AddComponent<Text>().text = OptionText;
        button.onClick.AddListener(() =>
        {
            OnClick?.Invoke();
            if (_dismiss)
                dismiss();
        });
        return go;
    }
}

/// <summary>A button whose callback takes a value.</summary>
public class DialogGUIButton<T> : DialogGUIButton
{
    public DialogGUIButton(string optionText, Callback<T> onSelected, T parameter)
        : base(optionText, onSelected == null ? null : new Action(() => onSelected(parameter)), true)
    {
    }
}

/// <summary>A layout of children (rows or columns).</summary>
public class DialogGUILayoutBase : DialogGUIBase
{
    protected bool Vertical;

    public DialogGUILayoutBase(params DialogGUIBase[] list)
    {
        if (list != null)
            children.AddRange(list);
    }

    internal override GameObject Create(Transform parent, Action dismiss)
    {
        var go = base.Create(parent, dismiss);
        if (Vertical)
            go.AddComponent<VerticalLayoutGroup>();
        else
            go.AddComponent<HorizontalLayoutGroup>();
        return go;
    }
}

public class DialogGUIVerticalLayout : DialogGUILayoutBase
{
    public DialogGUIVerticalLayout(params DialogGUIBase[] list) : base(list) => Vertical = true;

    public DialogGUIVerticalLayout(bool sw, bool sh, float spacing, RectOffset padding, TextAnchor anchor, params DialogGUIBase[] list) : base(list) => Vertical = true;
}

public class DialogGUIHorizontalLayout : DialogGUILayoutBase
{
    public DialogGUIHorizontalLayout(params DialogGUIBase[] list) : base(list)
    {
    }
}

/// <summary>A scroll view around one layout.</summary>
public class DialogGUIScrollList : DialogGUIBase
{
    public DialogGUIScrollList(Vector2 size, bool hScroll, bool vScroll, DialogGUILayoutBase layout)
    {
        width = size.x;
        height = size.y;
        if (layout != null)
            children.Add(layout);
    }

    internal override GameObject Create(Transform parent, Action dismiss)
    {
        var go = base.Create(parent, dismiss);
        go.AddComponent<ScrollRect>();
        return go;
    }
}

public class DialogGUISpace : DialogGUIBase
{
    public DialogGUISpace(float v) => height = v;
}

public class DialogGUIFlexibleSpace : DialogGUIBase
{
}

public class DialogGUIContentSizer : DialogGUIBase
{
    public DialogGUIContentSizer(ContentSizeFitter.FitMode widthMode, ContentSizeFitter.FitMode heightMode, bool useParentSize = false)
    {
    }
}

/// <summary>A dialog's content: a name, a message, a title and its elements.</summary>
public partial class MultiOptionDialog
{
    public string name;
    public string message;
    public string title;
    public UISkinDef skin;
    public Rect dialogRect = new Rect(0.5f, 0.5f, 300f, 200f);
    public DialogGUIBase[] Options;

    public MultiOptionDialog(string name, string msg, string windowTitle, UISkinDef skin, params DialogGUIBase[] options)
    {
        this.name = name;
        message = msg;
        title = windowTitle;
        this.skin = skin;
        Options = options ?? Array.Empty<DialogGUIBase>();
    }

    public MultiOptionDialog(string name, string msg, string windowTitle, UISkinDef skin, Rect rct, params DialogGUIBase[] options)
        : this(name, msg, windowTitle, skin, options) => dialogRect = rct;
}

/// <summary>
/// A spawned dialog: a window under the dialog canvas holding the title, the message and the elements as canvas UI, so the canvas recorder draws it. A
/// function-fed label is read again every frame. <see cref="Dismiss"/> destroys it.
/// </summary>
public partial class PopupDialog : MonoBehaviour
{
    public MultiOptionDialog dialogToDisplay;

    /// <summary>Plan 1622 (not a loader literal): every open dialog.</summary>
    public static readonly List<PopupDialog> PeriapsisOpen = new List<PopupDialog>();

    public static PopupDialog SpawnPopupDialog(MultiOptionDialog dialog, bool persistAcrossScenes, UISkinDef skin, bool isModal = true, string titleExtra = "") =>
        SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), dialog, persistAcrossScenes, skin, isModal, titleExtra);

    public static PopupDialog SpawnPopupDialog(Vector2 anchorMin, Vector2 anchorMax, MultiOptionDialog dialog, bool persistAcrossScenes, UISkinDef skin,
        bool isModal = true, string titleExtra = "")
    {
        // Plan 2027: a stock popup the stand-in shows is logged once with its name and message, so a dialog a mod raises at start-up is in the log.
        Debug.Log($"[modhost-native] popup dialog shown: {dialog?.name}: {dialog?.message}");
        var go = new GameObject(dialog?.name ?? "PopupDialog");
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.sizeDelta = new Vector2(dialog != null && dialog.dialogRect.width > 1f ? dialog.dialogRect.width : 300f, 200f);
        go.transform.SetParent(KSP.UI.UIMasterController.Instance.dialogCanvas.transform);
        var popup = go.AddComponent<PopupDialog>();
        popup.dialogToDisplay = dialog;
        if (dialog != null)
        {
            // Plan 1789: the dialog's rows are laid out by the window itself: a vertical group over the whole window, with a size fitter that takes the
            // window's height from its rows (a long message grows the box, it is not cut). A child layout object of default size (a 100-unit square) put
            // the message in a box narrower than its line, so long lines were cut at its edge.
            var group = go.AddComponent<VerticalLayoutGroup>();
            group.padding = new RectOffset(10, 10, 8, 8);
            group.spacing = 6f;
            var fitter = go.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (!string.IsNullOrEmpty(dialog.title))
                AddText(go.transform, "Title", dialog.title + (titleExtra ?? ""), FontStyle.Bold);
            if (!string.IsNullOrEmpty(dialog.message))
                AddText(go.transform, "Message", dialog.message, FontStyle.Normal);
            foreach (var o in dialog.Options)
                o?.Create(go.transform, popup.Dismiss);
        }
        if (persistAcrossScenes)
            DontDestroyOnLoad(go);
        PeriapsisOpen.Add(popup);
        return popup;
    }

    public static PopupDialog SpawnPopupDialog(Vector2 anchorMin, Vector2 anchorMax, string dialogName, string title, string message, string buttonMessage,
        bool persistAcrossScenes, UISkinDef skin, bool isModal = true, string titleExtra = "") =>
        SpawnPopupDialog(anchorMin, anchorMax, new MultiOptionDialog(dialogName, message, title, skin, new DialogGUIButton(buttonMessage, () => { })),
            persistAcrossScenes, skin, isModal, titleExtra);

    private static void AddText(Transform parent, string name, string text, FontStyle style)
    {
        var go = new GameObject(name);
        var rect = go.AddComponent<RectTransform>();
        rect.sizeDelta = Vector2.zero; // plan 1789: the row's height is its wrapped lines (a 100-unit default would be a 100-high row)
        go.transform.SetParent(parent);
        var t = go.AddComponent<Text>();
        t.text = text;
        t.fontStyle = style;
    }

    private void Update()
    {
        if (dialogToDisplay != null)
            foreach (var o in dialogToDisplay.Options)
                o?.Refresh();
    }

    public void Dismiss()
    {
        PeriapsisOpen.Remove(this);
        if (gameObject != null)
            Destroy(gameObject);
    }
}

namespace KSP.UI
{
    /// <summary>Plan 1622: a hover tooltip's controller (SystemHeat, Dynamic Battery Storage). Tooltips are not drawn [H].</summary>
    public class TooltipController : MonoBehaviour
    {
        public bool RequireInteractable;

        /// <summary>Plan 1633: the prefab the tooltip is shown with (B9PartSwitch); kept.</summary>
        public Tooltip TooltipPrefabType { get; set; }
    }
}

namespace KSP.UI.TooltipTypes
{
    /// <summary>A text tooltip's prefab.</summary>
    public class Tooltip_Text : MonoBehaviour
    {
    }

    /// <summary>A text tooltip: its text and the prefab it would show.</summary>
    public class TooltipController_Text : KSP.UI.TooltipController
    {
        public Tooltip_Text prefab;
        public string textString = "";

        public void SetText(string text) => textString = text ?? "";
    }
}

namespace PreFlightTests
{
    /// <summary>Plan 1622: how serious a design concern is. Values <c>[H]</c>.</summary>
    public enum DesignConcernSeverity
    {
        NOTICE = 0,
        WARNING = 1,
        CRITICAL = 2,
    }

    /// <summary>A check of the editor's craft that the engineer's report lists.</summary>
    public interface IDesignConcern
    {
        bool TestCondition();

        string GetConcernTitle();

        string GetConcernDescription();

        DesignConcernSeverity GetSeverity();

        /// <summary>Plan 1648: runs the check (the aerodynamics mod calls it on the interface: census) [P: the result is the condition's].</summary>
        bool Test();
    }

    /// <summary>A design concern's base. Its members are virtual (a mod overrides the four; none is abstract, so a subclass that leaves one out still loads).</summary>
    public class DesignConcernBase : IDesignConcern
    {
        public DesignConcernBase()
        {
        }

        public virtual bool TestCondition() => true;

        public virtual string GetConcernTitle() => "";

        public virtual string GetConcernDescription() => "";

        public virtual DesignConcernSeverity GetSeverity() => DesignConcernSeverity.NOTICE;

        public bool Test() => TestCondition();
    }
}

namespace KSP.UI.Screens
{
    /// <summary>
    /// Plan 1622: the editor's engineer's report: the concerns mods add. Our editor has no such report, so they are kept and never shown [H];
    /// <see cref="Instance"/> exists from the start (the host fires onGUIEngineersReportReady when the editor starts).
    /// </summary>
    public class EngineersReport : MonoBehaviour
    {
        public static EngineersReport Instance = new GameObject("EngineersReport").AddComponent<EngineersReport>();

        /// <summary>Plan 1622 (not a loader literal): the concerns added.</summary>
        public readonly System.Collections.Generic.List<PreFlightTests.IDesignConcern> PeriapsisTests = new System.Collections.Generic.List<PreFlightTests.IDesignConcern>();

        public void AddTest(PreFlightTests.IDesignConcern test)
        {
            if (test != null && !PeriapsisTests.Contains(test))
                PeriapsisTests.Add(test);
        }

        public void RemoveTest(PreFlightTests.IDesignConcern test) => PeriapsisTests.Remove(test);

        public bool ShouldTest(PreFlightTests.IDesignConcern test) => true;

        /// <summary>
        /// Plan 1673: the report redraws its concerns. The aerodynamics mod's editor analysis looks this private method up by name when the report is ready
        /// and calls it after each voxel update; without it the lookup gave null and every completed update threw a null reference in its
        /// <c>FixedUpdate</c> (plan 1665's harness) [C: <c>FerramAerospaceFromDllTests</c>]. Nothing is drawn: our editor has no such report [H].
        /// </summary>
        private void UpdateDesignConcern()
        {
        }
    }
}

namespace KSP.UI
{
    /// <summary>Plan 1622: a list sorter of the game's UI (SystemHeat looks for one to borrow its tooltip); none exists in the stand-in scene [H].</summary>
    public class UIListSorter : MonoBehaviour
    {
    }
}

/// <summary>Plan 1622: a hex colour field (Dynamic Battery Storage parses its colours with it).</summary>
public class HexColorField : MonoBehaviour
{
    /// <summary>"RRGGBB" or "RRGGBBAA", with or without a leading '#'; false when the text is not hex [P: the name; the accepted forms are ours].</summary>
    public static bool HexToColor(string hex, out Color32 color)
    {
        color = new Color32(255, 255, 255, 255);
        if (string.IsNullOrEmpty(hex))
            return false;
        var s = hex.Trim().TrimStart('#');
        if (s.Length != 6 && s.Length != 8)
            return false;
        var bytes = new byte[4] { 0, 0, 0, 255 };
        for (var i = 0; i < s.Length / 2; i++)
            if (!byte.TryParse(s.Substring(2 * i, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out bytes[i]))
                return false;
        color = new Color32(bytes[0], bytes[1], bytes[2], bytes[3]);
        return true;
    }
}

/// <summary>Plan 1622: localisation helpers on strings. The gender markers ("^m", "^f", "^n" and the like after a word) are cut [P: the marker form of the dictionaries].</summary>
public static class LingoonaGrammarExtensions
{
    public static string LocalizeRemoveGender(this string text)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? "";
        var caret = text.IndexOf('^');
        return caret >= 0 ? text.Substring(0, caret) : text;
    }
}
