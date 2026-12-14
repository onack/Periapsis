// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Periapsis.ModHost.Native.Engine;
using Periapsis.ModHost.Native.Game;
using UnityEngine;

/// <summary>
/// Plan 1610 (ADR-020): the base of every part module a compiled mod defines. Names from DMagic.dll's references and the published
/// PartModule page (archived, `class_part_module.html`). The lifecycle the host drives (<c>Periapsis.ModHost.Native.NativePartHost</c>):
/// the component is added (engine <c>Awake</c>, which calls <see cref="OnAwake"/>), <see cref="Load"/> with the part config's MODULE node
/// (the <c>[KSPField]</c> values, then <see cref="OnLoad"/>), <see cref="OnStart"/> with the start state, <see cref="OnStartFinished"/>;
/// the engine then sends <c>Update</c>/<c>FixedUpdate</c> if the class has them. Calling <c>OnUpdate</c>/<c>OnFixedUpdate</c> from the
/// part each tick while the module is enabled is <c>[H]</c> (the reference says "per-frame update" and "per-physics-frame update", not who calls).
/// </summary>
public partial class PartModule : MonoBehaviour
{
    /// <summary>
    /// Plan 1768: a mod's <c>Assembly.Location</c> call is retargeted here by <c>ModAssemblyRewriter</c> when a mod names no <c>ConfigNode</c>; the
    /// receiver is the Assembly object (see <see cref="StandInAssemblyLocation"/>).
    /// </summary>
    public string get_Location() => StandInAssemblyLocation.Location(System.Runtime.CompilerServices.Unsafe.As<Assembly>((object)this));

    /// <summary>Plan 1768: <c>Assembly.CodeBase</c>, the same receiver (see <see cref="get_Location"/>).</summary>
    public string get_CodeBase() => StandInAssemblyLocation.CodeBase(System.Runtime.CompilerServices.Unsafe.As<Assembly>((object)this));

    /// <summary>The start states. Values <c>[P]</c>: the archived reference's enum table (None 0, Editor 1, PreLaunch 2, ... Orbital 128).</summary>
    [Flags]
    public enum StartState
    {
        None = 0,
        Editor = 1,
        PreLaunch = 2,
        Landed = 4,
        Docked = 8,
        Flying = 16,
        Splashed = 32,
        SubOrbital = 64,
        Orbital = 128,
    }

    public string moduleName;
    public bool isEnabled = true;
    public bool stagingEnabled = true;
    public bool overrideStagingIconIfBlank = true;
    public ModuleResourceHandler resHandler = new ModuleResourceHandler();
    public ProtoPartModuleSnapshot snapshot;

    /// <summary>Plan 1634: a public field (RasterPropMonitor reads <c>events</c>), the list <see cref="Events"/> gives.</summary>
    public BaseEventList events;
    private BaseActionList _actions;
    private BaseFieldList _fields;

    /// <summary>The part this module sits on (set by the host before the module wakes).</summary>
    internal Part OwnerPart;

    public Part part
    {
        get => OwnerPart;
        set => OwnerPart = value;
    }

    public Vessel vessel => OwnerPart?.vessel;

    public string ClassName => GetType().Name;

    public int ClassID => GetType().Name.GetHashCode();

    public BaseEventList Events => events ??= new BaseEventList(this);

    public BaseActionList Actions => _actions ??= new BaseActionList(this);

    public BaseFieldList Fields => _fields ??= new BaseFieldList(this);

    // Plan 1638: protected, as a module that hides it calls it as its base (Firespitter's ground particles: a method access error when private) [C].
    protected void Awake()
    {
        OwnerPart ??= PartModuleAdding.PendingPart;
        moduleName ??= PartModuleAdding.PendingName ?? GetType().Name;
        // Plan 1821: listed on the part before OnAwake, as the original's part has it when a module wakes (TweakScale's awake reads the list).
        OwnerPart?.Modules.AddOnce(this);
        // Plan 2360: a module a mod adds to a part's object as a plain component (the life-support mod adds its habitat to the person prefabs at load)
        // knows its part, the part on its object; it is not listed (only the part's own module add lists one).
        if (OwnerPart == null && gameObject != null)
            OwnerPart = GetComponent<Part>();
        OnAwake();
    }

    public virtual void OnAwake()
    {
    }

    /// <summary>Turns the module's staging on or off (Procedural Fairings turns its base's decoupler staging with the decoupler toggle).</summary>
    public void SetStaging(bool newValue) => stagingEnabled = newValue;

    public virtual void OnLoad(ConfigNode node)
    {
    }

    public virtual void OnSave(ConfigNode node)
    {
    }

    public virtual void OnStart(StartState state)
    {
    }

    /// <summary>Plan 1629: the editor makes a part icon (not called through the stand-in [H]).</summary>
    public virtual void OnIconCreate()
    {
    }

    /// <summary>Plan 1629: the module's display name (its class name unless overridden [P]).</summary>
    public virtual string GUIName => moduleName ?? GetType().Name;

    public virtual void OnStartFinished(StartState state)
    {
    }

    public virtual void OnUpdate()
    {
    }

    public virtual void OnFixedUpdate()
    {
    }

    public virtual void OnActive()
    {
    }

    public virtual void OnInactive()
    {
    }

    public virtual void OnInitialize()
    {
    }

    public virtual string GetInfo() => "";

    /// <summary>Plan 1633: the editor copies a part (B9PartSwitch overrides these). The host copies no part through the layer, so not called [H].</summary>
    public virtual void OnWillBeCopied(bool asSymCounterpart)
    {
    }

    public virtual void OnWasCopied(PartModule copyPartModule, bool asSymCounterpart)
    {
    }

    /// <summary>Plan 1633: whether the module counts as switched on (ReStock reads it) [H: true unless a mod clears it].</summary>
    public bool moduleIsEnabled = true;

    public virtual string GetModuleDisplayName() => GetType().Name;

    public virtual bool IsStageable() => false;

    /// <summary>Reads every <c>[KSPField]</c> the node names, the <c>RESOURCE</c> nodes into <see cref="resHandler"/>, then <see cref="OnLoad"/>.</summary>
    public void Load(ConfigNode node)
    {
        Fields.Load(node);
        ApplyUpgrades(node);
        resHandler.Load(node);
        // Event and action states saved by Save (EVENTS / ACTIONS): read back where present [H for the node names].
        if (node.GetNode("EVENTS") is { } events)
            foreach (var e in events.Nodes)
                if (Events[e.name] is { } be)
                {
                    if (e.GetValue("active") is { } a) be.active = string.Equals(a, "True", StringComparison.OrdinalIgnoreCase);
                    if (e.GetValue("guiActive") is { } g) be.guiActive = string.Equals(g, "True", StringComparison.OrdinalIgnoreCase);
                }
        OnLoad(node);
    }

    /// <summary>
    /// Plan 2110: the module config's <c>UPGRADES</c> node. Each <c>UPGRADE</c> whose <c>name__</c> is enabled (<see cref="PartUpgradeHandler.IsEnabled"/>: in
    /// sandbox when the difficulty allows part upgrades, otherwise when its tech node is researched) loads its values over the module's fields, in file order
    /// [H: the order and the load-as-fields behaviour are the original's as the mods' configs read; Procedural Parts' size limits are such fields].
    /// </summary>
    private void ApplyUpgrades(ConfigNode node)
    {
        if (node.GetNode("UPGRADES") is not { } upgrades)
            return;
        foreach (var upgrade in upgrades.GetNodes("UPGRADE"))
            if (upgrade.GetValue("name__") is { } name && PartUpgradeManager.Handler.IsEnabled(name))
                Fields.Load(upgrade);
    }

    /// <summary>Writes <c>name</c>, <c>isEnabled</c>, every persistent <c>[KSPField]</c>, then <see cref="OnSave"/> (the order the stock save files show: name first, then the fields; <c>[P]</c>).</summary>
    public void Save(ConfigNode node)
    {
        node.AddValue("name", moduleName ?? GetType().Name);
        node.AddValue("isEnabled", isEnabled);
        Fields.Save(node);
        OnSave(node);
    }

    internal static bool HasAttribute<T>(MemberInfo m) where T : Attribute
    {
        try
        {
            return m.GetCustomAttribute<T>(false) != null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>A module's button: a method with <c>[KSPEvent]</c>.</summary>
public partial class BaseEvent
{
    private readonly Action _invoke;

    /// <summary>Plan 1627: the part-window group the button shows under (B9PartSwitch, SystemHeat); kept, our window does not group by it [H].</summary>
    public BasePAWGroup group = new BasePAWGroup();

    internal BaseEvent(string name, KSPEvent a, Action invoke)
    {
        this.name = name;
        _invoke = invoke;
        guiName = string.IsNullOrEmpty(a.guiName) ? name : a.guiName;
        active = a.active;
        guiActive = a.guiActive;
        guiActiveEditor = a.guiActiveEditor;
        guiActiveUnfocused = a.guiActiveUnfocused;
        externalToEVAOnly = a.externalToEVAOnly;
        unfocusedRange = a.unfocusedRange;
        isDefault = a.isDefault;
        category = a.category;
    }

    public string name { get; }

    public string id => name;

    /// <summary>Plan 1634 (RasterPropMonitor): the shown name's getter.</summary>
    public string GUIName => guiName;

    public string guiName { get; set; }

    public string category { get; set; }

    public bool active;
    public bool guiActive;
    public bool guiActiveEditor;
    public bool guiActiveUnfocused;
    public bool externalToEVAOnly;
    public float unfocusedRange;
    public bool isDefault;
    public bool requireFullControl;

    /// <summary>Plan 1633: shown only with the advanced tweakables setting (B9PartSwitch); kept, our window shows it [H].</summary>
    public bool advancedTweakable;

    public void Invoke() => _invoke();
}

/// <summary>
/// A module's events by method name. Plan 1633: a list of events itself (the original's base class): B9PartSwitch, Firespitter and RasterPropMonitor call
/// <c>List`1&lt;BaseEvent&gt;.GetEnumerator()</c> on it (modsigs) [C]. As a wrapper, that call ran a list method on an object that is not a list and the
/// test host died with an access violation (B9PartSwitch's group setup); nothing in the load census can see it, because the reference is into the core library.
/// </summary>
public class BaseEventList : List<BaseEvent>
{
    private List<BaseEvent> _list => this;

    /// <summary>Plan 2332 (G): the event at that index (RealFuels' tank window, the census's BaseEventList.GetByIndex).</summary>
    public BaseEvent GetByIndex(int index) => this[index];

    /// <summary>
    /// Every method with <c>[KSPEvent]</c> on the module's class or a base class, bound to the most derived public instance method of that
    /// name with no parameters. <c>[H]</c>: a mod hides a base event method with <c>new</c> and no attribute (DMagic's DeployExperiment) and
    /// its published code only works if the button then calls the hiding method.
    /// </summary>
    private readonly PartModule _module;

    /// <summary>Plan 2125: a part's own event list (the buttons a module adds to another part's window in code): no module's events are scanned into it.</summary>
    internal BaseEventList()
    {
    }

    internal BaseEventList(PartModule module)
    {
        _module = module;
        foreach (var (name, attr) in Declared<KSPEvent>(module.GetType()))
        {
            var target = MostDerived(module.GetType(), name, 0);
            if (target != null)
            {
                _list.Add(new BaseEvent(name, attr, () => target.Invoke(module, null)));
                continue;
            }
            // Plan 1776: a [KSPEvent] that takes the sender's details is an event of the module too (Procedural Parts' OnPartVolumeChanged(BaseEventDetails),
            // which its tank switcher reads as Events["OnPartVolumeChanged"] and sets active). Called as a button press, with an empty details object.
            var withData = MostDerived(module.GetType(), name, 1);
            if (withData != null && withData.GetParameters()[0].ParameterType == typeof(BaseEventDetails))
                _list.Add(new BaseEvent(name, attr, () => withData.Invoke(module, new object[] { new BaseEventDetails(BaseEventDetails.Sender.USER) })));
        }
    }

    /// <summary>
    /// Plan 1633: calls the event of that name on this module with details (B9PartSwitch). A <c>[KSPEvent]</c> method taking one
    /// <see cref="BaseEventDetails"/> gets them; an event with no parameters is called as a button press [P]. False when no such event exists.
    /// </summary>
    public bool Send(string eventName, BaseEventDetails data)
    {
        if (_module is null || string.IsNullOrEmpty(eventName))
            return false;
        var withData = MostDerived(_module.GetType(), eventName, 1);
        if (withData != null && withData.GetParameters()[0].ParameterType == typeof(BaseEventDetails))
        {
            withData.Invoke(_module, new object[] { data });
            return true;
        }
        var e = this[eventName];
        if (e == null)
            return false;
        e.Invoke();
        return true;
    }

    internal static List<(string Name, T Attr)> Declared<T>(Type type) where T : Attribute
    {
        var chain = new List<Type>();
        for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            chain.Insert(0, t);
        var found = new List<(string, T)>();
        foreach (var t in chain)
        {
            MethodInfo[] methods;
            try
            {
                methods = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var m in methods)
            {
                T a;
                try
                {
                    a = m.GetCustomAttribute<T>(false);
                }
                catch (Exception)
                {
                    continue;
                }
                if (a == null)
                    continue;
                var i = found.FindIndex(x => x.Item1 == m.Name);
                if (i >= 0)
                    found[i] = (m.Name, a); // a derived declaration's attribute wins
                else
                    found.Add((m.Name, a));
            }
        }
        return found;
    }

    internal static MethodInfo MostDerived(Type type, string name, int arity)
    {
        for (var t = type; t != null; t = t.BaseType)
        {
            MethodInfo[] methods;
            try
            {
                methods = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var m in methods)
            {
                if (m.Name != name)
                    continue;
                try
                {
                    if (m.GetParameters().Length == arity)
                        return m;
                }
                catch (Exception)
                {
                    // a method whose parameter types the stand-ins lack is not the one
                }
            }
        }
        return null;
    }

    public BaseEvent this[string name] => _list.Find(e => e.name == name) ?? PeriapsisMiss.Report<BaseEvent>("event", _module, name);

    public bool Contains(string name) => this[name] != null;

    /// <summary>
    /// An event added under a name the list already holds replaces that one, in place: the game's list keeps one event for a name (a mod that makes its
    /// button each time a window opens, KAS's "Attach connector", would otherwise add one more every time: 35 buttons after half a minute).
    /// </summary>
    public new void Add(BaseEvent item)
    {
        if (item != null)
        {
            var at = FindIndex(e => e.name == item.name);
            if (at >= 0)
            {
                base[at] = item;
                return;
            }
        }
        base.Add(item);
    }
}

/// <summary>A module's action: a method with <c>[KSPAction]</c> taking a <see cref="KSPActionParam"/>.</summary>
public partial class BaseAction
{
    private readonly Action<KSPActionParam> _invoke;

    /// <summary>Plan 1629: an action group's index (the flag's bit position) [P].</summary>
    public static int GetGroupIndex(KSPActionGroup group)
    {
        var v = (int)group;
        for (var i = 0; i < 32; i++)
            if (v == 1 << i)
                return i;
        return -1;
    }

    internal BaseAction(string name, KSPAction a, Action<KSPActionParam> invoke)
    {
        this.name = name;
        _invoke = invoke;
        guiName = string.IsNullOrEmpty(a.guiName) ? name : a.guiName;
        actionGroup = a.actionGroup;
        defaultActionGroup = a.actionGroup;
    }

    /// <summary>Plan 1634: a field, as RasterPropMonitor binds it (was a read-only property).</summary>
    public string name;

    public string guiName { get; set; }

    public bool active = true;
    public KSPActionGroup actionGroup;
    public KSPActionGroup defaultActionGroup;

    public void Invoke(KSPActionParam param) => _invoke(param);
}

/// <summary>
/// A module's actions by method name. Plan 1633: a list of actions itself, as <see cref="BaseEventList"/> is: Firespitter, Kerbal Actuators and
/// RasterPropMonitor call <c>List`1&lt;BaseAction&gt;</c>'s enumerator, count and indexer on it (modsigs) [C].
/// </summary>
public class BaseActionList : List<BaseAction>
{
    private List<BaseAction> _list => this;

    private readonly PartModule _module;

    internal BaseActionList(PartModule module)
    {
        _module = module;
        foreach (var (name, attr) in BaseEventList.Declared<KSPAction>(module.GetType()))
        {
            var target = BaseEventList.MostDerived(module.GetType(), name, 1);
            if (target == null)
                continue;
            _list.Add(new BaseAction(name, attr, p => target.Invoke(module, new object[] { p })));
        }
    }

    public BaseAction this[string name] => _list.Find(e => e.name == name) ?? PeriapsisMiss.Report<BaseAction>("action", _module, name);
}

/// <summary>
/// Plan 1611: the generic base of a module field (<c>BaseField`1</c>): DMagic.dll binds <c>BaseField`1&lt;KSPField&gt;.GetValue&lt;T&gt;(object)</c> and
/// <c>set_guiName</c> on it (modsigs), so those live here, and <see cref="BaseField"/> derives from it with <c>KSPField</c>.
/// </summary>
public partial class BaseField<TAttr> where TAttr : Attribute
{
    private readonly FieldInfo _field;
    private readonly PropertyInfo _property;
    private readonly object _host;

    internal BaseField(MemberInfo member, object host)
    {
        _field = member as FieldInfo;
        _property = member as PropertyInfo;
        _host = host;
        name = member.Name;
        originalValue = host != null && _field != null ? _field.GetValue(host) : null;
    }

    /// <summary>Plan 1635 (Contract Configurator): the value the member held when the field list was built (a field's; a property's is not read, so no
    /// getter of the mod runs early [H: null for a property]).</summary>
    public object originalValue { get; }

    public string name { get; }

    public string guiName { get; set; }

    public string guiUnits { get; set; }

    public string guiFormat { get; set; }

    public object host => _host;

    public Type FieldType => _field?.FieldType ?? _property.PropertyType;

    /// <summary>Plan 1633: the field behind it (null for a property) (B9PartSwitch).</summary>
    public FieldInfo FieldInfo => _field;

    public object GetValue(object target) => _field != null ? _field.GetValue(target) : _property.GetValue(target);

    public T GetValue<T>(object target) => (T)GetValue(target);

    /// <summary>
    /// Plan 1934: returns true once the value is set. The stock method returns a bool (KIS calls it as <c>callvirt SetValue; pop</c> and threw
    /// MissingMethodException on the void stand-in, which made the item prefab's setup check drop the module). What a stock method returns on a
    /// failure is not known [H]: a stand-in set does not fail.
    /// </summary>
    public bool SetValue(object newValue, object target)
    {
        if (_field != null)
            _field.SetValue(target, newValue);
        else
            _property.SetValue(target, newValue);
        return true;
    }

    /// <summary>Sets the field from config text. False when the text does not parse as the field's type (the field keeps its value).</summary>
    public bool Read(string text, object target)
    {
        if (!FieldParse.TryParse(FieldType, text, out var value))
            return false;
        SetValue(value, target);
        return true;
    }
}

/// <summary>A module's field with <c>[KSPField]</c>.</summary>
public partial class BaseField : BaseField<KSPField>
{
    /// <summary>Plan 1627: the part-window group the field shows under (B9PartSwitch, SystemHeat); kept, our window does not group by it [H].</summary>
    public BasePAWGroup group = new BasePAWGroup();

    internal BaseField(KSPField a, MemberInfo member, object host) : base(member, host)
    {
        guiName = string.IsNullOrEmpty(a.guiName) ? name : a.guiName;
        isPersistant = a.isPersistant;
        guiActive = a.guiActive;
        guiActiveEditor = a.guiActiveEditor;
        guiUnits = a.guiUnits;
        guiFormat = a.guiFormat;
        // Plan 1612: the field's part-window control (a UI_Control attribute on it), else a slider with default settings.
        UI_Control control = null;
        try
        {
            control = member.GetCustomAttribute<UI_Control>(true);
        }
        catch (Exception)
        {
            control = null;
        }
        PeriapsisDeclaredControl = control != null;
        uiControlFlight = control ?? new UI_FloatRange();
        uiControlEditor = control != null ? member.GetCustomAttribute<UI_Control>(true) : new UI_FloatRange();
    }

    /// <summary>Plan 1614 (host only, not an original member): true when the field declares its control (a <c>UI_Control</c> attribute), so the part window draws it as a slider or switch, not a readout.</summary>
    public bool PeriapsisDeclaredControl { get; }

    /// <summary>Plan 1633: shown only with the advanced tweakables setting (B9PartSwitch); kept [H].</summary>
    public bool advancedTweakable { get; set; }

    public bool guiActive { get; set; }

    public bool guiActiveEditor { get; set; }

    public bool isPersistant { get; set; }

    /// <summary>Plan 1612: the field's control in flight.</summary>
    public UI_Control uiControlFlight { get; }

    /// <summary>Plan 1612: the field's control in the editor.</summary>
    public UI_Control uiControlEditor { get; set; } // plan 2110: settable (Procedural Parts' SRB gives its burn-time field the flight control's range)
}

/// <summary>
/// Plan 1611: the generic base of a field list (<c>BaseFieldList`2</c>): DMagic.dll binds its indexer by name and <c>GetValue&lt;T&gt;(string)</c> on
/// <c>BaseFieldList`2&lt;BaseField, KSPField&gt;</c> (modsigs).
/// </summary>
public class BaseFieldList<TField, TAttr> : IEnumerable<TField> where TField : BaseField<TAttr> where TAttr : Attribute
{
    protected readonly List<TField> _list = new List<TField>();
    protected readonly object _host;

    internal BaseFieldList(object host) => _host = host;

    public TField this[string name] => _list.Find(f => f.name == name) ?? PeriapsisMiss.Report<TField>("field", _host, name);

    public TField this[int index]
    {
        get => _list[index];
        set => _list[index] = value; // Plan 2332 (G): RealFuels' tank module sets its fields by index (BaseFieldList`2.set_Item, the census).
    }

    public int Count => _list.Count;

    /// <summary>The value of the field of that name on the host, or the type's default when there is none.</summary>
    public T GetValue<T>(string name) => this[name] is { } f ? f.GetValue<T>(_host) : default;

    /// <summary>Plan 1624: the value of the field of that name as an object, or null (Dynamic Battery Storage's handlers, modsigs).</summary>
    public object GetValue(string name) => this[name] is { } f ? f.GetValue(_host) : null;

    /// <summary>Plan 1615: the list's own struct enumerator (Near Future Electrical binds <c>List`1/Enumerator&lt;!0&gt; GetEnumerator()</c>, modsigs).</summary>
    public List<TField>.Enumerator GetEnumerator() => _list.GetEnumerator();

    IEnumerator<TField> IEnumerable<TField>.GetEnumerator() => _list.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _list.GetEnumerator();
}

/// <summary>
/// Plan 1634 (host only, not an original member): a lookup by name that found nothing (a field, event or action a mod asks its module for). The test
/// and the host can listen; it is how a mod's null-reference is traced to the name it asked for, without reading the mod's code.
/// </summary>
public static class PeriapsisMiss
{
    public static Action<string> Listener;

    internal static T Report<T>(string kind, object host, string name) where T : class
    {
        Listener?.Invoke(kind + " '" + name + "' on " + (host?.GetType().Name ?? "?"));
        return null;
    }
}

/// <summary>A module's <c>[KSPField]</c>s by name.</summary>
public class BaseFieldList : BaseFieldList<BaseField, KSPField>
{
    internal BaseFieldList(object host) : base(host)
    {
        var seen = new HashSet<string>();
        for (var t = host.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
        {
            MemberInfo[] members;
            try
            {
                members = t.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var m in members)
            {
                if (!(m is FieldInfo) && !(m is PropertyInfo))
                    continue;
                KSPField a;
                try
                {
                    a = m.GetCustomAttribute<KSPField>(false);
                }
                catch (Exception)
                {
                    continue;
                }
                if (a != null && seen.Add(m.Name))
                    _list.Add(new BaseField(a, m, host));
            }
        }
    }

    /// <summary>Every field the node has a value for (the first value of a repeated key); a value that does not parse is logged and skipped.</summary>
    public void Load(ConfigNode node)
    {
        foreach (var f in _list)
        {
            // Plan 1615: a field of a self-loading type (a FloatCurve) reads the child node of its name.
            if (typeof(IConfigNode).IsAssignableFrom(f.FieldType))
            {
                if (node.GetNode(f.name) is { } child)
                {
                    var value = f.GetValue(_host) as IConfigNode ?? Activator.CreateInstance(f.FieldType) as IConfigNode;
                    if (value != null)
                    {
                        value.Load(child);
                        f.SetValue(value, _host);
                    }
                }
                continue;
            }
            var text = node.GetValue(f.name);
            if (text == null)
                continue;
            if (!f.Read(text, _host))
                Debug.LogWarning("[compat] field " + f.name + " of " + _host.GetType().Name + ": cannot read '" + text + "' as " + f.FieldType.Name);
        }
    }

    /// <summary>Every persistent field, as text.</summary>
    public void Save(ConfigNode node)
    {
        foreach (var f in _list)
            if (f.isPersistant)
                node.AddValue(f.name, ConfigNode.Format(f.GetValue(_host)));
    }

    public object ReadValue(string name) => this[name]?.GetValue(_host);
}

/// <summary>How a config text becomes a field value.</summary>
internal static class FieldParse
{
    /// <summary>Booleans accept any case of true/false <c>[H]</c> ("True" is what the configs write); numbers are invariant culture; enums by name or number, any case <c>[H]</c>.</summary>
    public static bool TryParse(Type type, string text, out object value)
    {
        text = text?.Trim() ?? "";
        var inv = CultureInfo.InvariantCulture;
        value = null;
        if (type == typeof(string)) { value = text; return true; }
        if (type == typeof(bool)) { if (bool.TryParse(text, out var b)) { value = b; return true; } return false; }
        if (type == typeof(int)) { if (int.TryParse(text, NumberStyles.Integer, inv, out var i)) { value = i; return true; } return false; }
        if (type == typeof(uint)) { if (uint.TryParse(text, NumberStyles.Integer, inv, out var u)) { value = u; return true; } return false; }
        if (type == typeof(long)) { if (long.TryParse(text, NumberStyles.Integer, inv, out var l)) { value = l; return true; } return false; }
        if (type == typeof(float)) { if (float.TryParse(text, NumberStyles.Float, inv, out var f)) { value = f; return true; } return false; }
        if (type == typeof(double)) { if (double.TryParse(text, NumberStyles.Float, inv, out var d)) { value = d; return true; } return false; }
        if (type.IsEnum)
        {
            try
            {
                value = Enum.Parse(type, text, ignoreCase: true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
        // Plan 1636: the vector types by their comma-separated components (RasterPropMonitor's display modules read Vector2 and Vector4 fields;
        // "320,302" and "320, 22, 128, 18" both occur). Each needs exactly its count of components [P].
        var count = type == typeof(Vector2) ? 2 : type == typeof(Vector3) || type == typeof(Vector3d) ? 3
            : type == typeof(Vector4) || type == typeof(Quaternion) || type == typeof(Color) ? 4 : 0;
        if (count == 0)
            return false;
        // The vector's own text form "(0.0, 0.0, 1.0)" (what a vector field is written as in a save) reads as well as "0,0,1".
        var parts = text.Trim('(', ')').Split(',');
        var c = new double[count];
        if (parts.Length != count && !(type == typeof(Color) && parts.Length == 3))
            return false;
        if (type == typeof(Color) && parts.Length == 3)
            c[3] = 1.0;
        for (var i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, inv, out c[i]))
                return false;
        value = type == typeof(Vector2) ? new Vector2((float)c[0], (float)c[1])
            : type == typeof(Vector3) ? new Vector3((float)c[0], (float)c[1], (float)c[2])
            : type == typeof(Vector3d) ? new Vector3d(c[0], c[1], c[2])
            : type == typeof(Vector4) ? new Vector4((float)c[0], (float)c[1], (float)c[2], (float)c[3])
            : type == typeof(Quaternion) ? new Quaternion((float)c[0], (float)c[1], (float)c[2], (float)c[3])
            : (object)new Color((float)c[0], (float)c[1], (float)c[2], (float)c[3]);
        return true;
    }
}

/// <summary>A module's input and output resources (the MODULE's RESOURCE nodes).</summary>
public class ModuleResourceHandler
{
    public List<ModuleResource> inputResources = new List<ModuleResource>();
    public List<ModuleResource> outputResources = new List<ModuleResource>();

    /// <summary>Plan 1628: the part-info text of the inputs, one line each ("name: rate/s", rates times <paramref name="rateMultiplier"/>) [H: layout].</summary>
    public string PrintModuleResources(double rateMultiplier = 1.0)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var r in inputResources)
            sb.Append(r.title.Length > 0 ? r.title : r.name).Append(": ").Append((r.rate * rateMultiplier).ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture)).Append("/s\n");
        return sb.ToString();
    }

    /// <summary>Reads each <c>RESOURCE</c> node (<c>name</c>, <c>rate</c>).</summary>
    public void Load(ConfigNode node)
    {
        foreach (var r in node.GetNodes("RESOURCE"))
        {
            var res = new ModuleResource { name = r.GetValue("name") ?? "" };
            res.title = res.name;
            if (double.TryParse(r.GetValue("rate"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rate))
                res.rate = rate;
            inputResources.Add(res);
        }
    }

    /// <summary>
    /// Takes every input at its rate times <paramref name="rateMultiplier"/> for one tick; true when each is met to at least <paramref name="threshold"/>.
    /// Drawn through <see cref="GameHooks.RequestResource"/> (the host's resource pool); with no hook every request is met <c>[H]</c>.
    /// </summary>
    public bool UpdateModuleResourceInputs(ref string error, double rateMultiplier, double threshold, bool returnOnFirstLack, bool stringOps)
    {
        var ok = UpdateModuleResourceInputs(ref error, rateMultiplier, threshold, returnOnFirstLack, false, stringOps);
        return ok >= threshold;
    }

    public double UpdateModuleResourceInputs(ref string error, double rateMultiplier, double threshold, bool returnOnFirstLack, bool average, bool stringOps)
    {
        var worst = 1.0;
        foreach (var r in inputResources)
        {
            var want = r.rate * rateMultiplier * Time.fixedDeltaTime;
            var got = GameHooks.RequestResource?.Invoke(r.name, want) ?? want;
            var share = want > 0 ? got / want : 1.0;
            if (share < worst)
                worst = share;
            if (share < threshold)
            {
                error = r.name;
                if (returnOnFirstLack)
                    return worst;
            }
        }
        return worst;
    }
}

/// <summary>One resource a module uses.</summary>
public class ModuleResource
{
    public string name = "";
    public string title = "";
    public int id;
    public double rate;
    public double currentRequest;
    public double currentAmount;
    public bool available = true;

    /// <summary>Plan 1631 (Dynamic Battery Storage): the amount the resource is used by (a lab's processing input) [H: kept, not set by the layer].</summary>
    public double amount;

    /// <summary>
    /// Plan 2332 (E1): reads a resource's config node (<c>name</c>, <c>title</c>, <c>id</c> from the name, <c>rate</c>, <c>amount</c>) [H: the keys the
    /// fuel mod writes; the stock reader's full key set is not measured here].
    /// </summary>
    public void Load(ConfigNode node)
    {
        if (node == null)
            return;
        name = node.GetValue("name") ?? name;
        title = node.GetValue("title") ?? name;
        id = name.GetHashCode();
        if (double.TryParse(node.GetValue("rate"), NumberStyles.Float, CultureInfo.InvariantCulture, out var r))
            rate = r;
        if (double.TryParse(node.GetValue("amount"), NumberStyles.Float, CultureInfo.InvariantCulture, out var a))
            amount = a;
    }
}

/// <summary>The saved state of a module (not filled in slice 1).</summary>
public partial class ProtoPartModuleSnapshot
{
    public string moduleName;
    public ConfigNode moduleValues;
}

/// <summary>The modules of a part, in config order.</summary>
public partial class PartModuleList : IEnumerable<PartModule>
{
    private readonly List<PartModule> _list;

    /// <summary>Plan 1652: the list itself as a field (the community fixes' fast module search reads it, modsigs); the same object as the wrapper's.</summary>
    public List<PartModule> modules;

    public PartModuleList()
    {
        _list = new List<PartModule>();
        modules = _list;
    }

    internal void Add(PartModule m) => _list.Add(m);

    /// <summary>Plan 1821: lists a module once (a module lists itself when it wakes, and the host's add then finds it listed).</summary>
    internal void AddOnce(PartModule m)
    {
        if (!_list.Contains(m))
            _list.Add(m);
    }

    /// <summary>Plan 1633: takes a module out of the list (B9PartSwitch; <c>Part.RemoveModule</c> also destroys it).</summary>
    public void Remove(PartModule m) => _list.Remove(m);

    public int Count => _list.Count;

    public PartModule this[int index] => _list[index];

    /// <summary>Plan 1615: the module at <paramref name="index"/> (Near Future Electrical binds the method, modsigs).</summary>
    public PartModule GetModule(int index) => _list[index];

    /// <summary>Plan 1634 (SystemHeat): the first module of that class name, or null.</summary>
    public PartModule GetModule(string className) => this[className];

    public PartModule this[string className] => _list.Find(m => m.moduleName == className || m.GetType().Name == className);

    public bool Contains(string className) => this[className] != null;

    public bool Contains<T>() where T : class
    {
        foreach (var m in _list)
            if (m is T)
                return true;
        return false;
    }

    /// <summary>
    /// Plan 1628 (SCANsat), corrected by plan 1826: the <paramref name="index"/>-th module of type <typeparamref name="T"/>, in list order (null when
    /// there are not that many). The index counts the modules of that type, not the part's list: TweakScale's <c>IsPartMatchesPrefab</c> reads
    /// <c>GetModule&lt;TweakScale&gt;(0)</c> on a B9 part whose first module is <c>ModuleB9PartSwitch</c>, and a list index gave null there (its
    /// <c>ScaleType</c> read threw, which aborted the part's load and left the scale unrestored).
    /// </summary>
    public T GetModule<T>(int index) where T : class
    {
        if (index < 0)
            return null;
        var seen = 0;
        foreach (var m in _list)
        {
            if (m is not T t)
                continue;
            if (seen == index)
                return t;
            seen++;
        }
        return null;
    }

    public T GetModule<T>() where T : class
    {
        foreach (var m in _list)
            if (m is T t)
                return t;
        return null;
    }

    public List<T> GetModules<T>() where T : class
    {
        var list = new List<T>();
        foreach (var m in _list)
            if (m is T t)
                list.Add(t);
        return list;
    }

    /// <summary>Plan 1621: the list's own enumerator (4 corpus DLLs bind <c>List`1+Enumerator&lt;PartModule&gt; GetEnumerator()</c>, modsigs).</summary>
    public List<PartModule>.Enumerator GetEnumerator() => _list.GetEnumerator();

    IEnumerator<PartModule> IEnumerable<PartModule>.GetEnumerator() => _list.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _list.GetEnumerator();
}

/// <summary>A module that follows a part's deploy animation.</summary>
public interface IAnimatedModule
{
    void EnableModule();

    void DisableModule();

    bool ModuleIsActive();

    bool IsSituationValid();
}

/// <summary>A module whose state is a 0..1 scalar another module can drive.</summary>
public interface IScalarModule
{
    string ScalarModuleID { get; }

    float GetScalar { get; }

    bool CanMove { get; }

    bool IsMoving();

    void SetScalar(float t);

    void SetUIRead(bool state);

    void SetUIWrite(bool state);
}

/// <summary>Plan 1627: a named, collapsible group of a part window's rows (name, title, and whether it starts collapsed).</summary>
public class BasePAWGroup
{
    public string name = "";
    public string displayName = "";
    public bool startCollapsed;

    public BasePAWGroup()
    {
    }

    public BasePAWGroup(string groupName, string groupDisplayName, bool startCollapsed)
    {
        name = groupName ?? "";
        displayName = groupDisplayName ?? "";
        this.startCollapsed = startCollapsed;
    }
}
