// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections;
using System.Collections.Generic;
using Periapsis.ModHost.Native.Game;
using UnityEngine;

// Plan 1612 (ADR-020): resources, colour changer and part-window control stand-ins for Near Future Electrical's DischargeCapacitor. Every name
// and signature is one NearFutureElectrical.dll references (modsigs). Amounts are mirrored from our sim each step; a request goes through
// GameHooks.RequestPartResource, which the host answers from that mirror and reports back to the session as a change. Enum numbers are [H].

/// <summary>How a request reaches the vessel's tanks. Values <c>[H]</c>; the host honours NO_FLOW only, every other mode takes the part's own first and then the vessel's pool (see <see cref="Part.RequestResource(string, double, ResourceFlowMode)"/>).</summary>
public enum ResourceFlowMode
{
    NO_FLOW = 0,
    ALL_VESSEL = 1,
    STAGE_PRIORITY_FLOW = 2,
    STACK_PRIORITY_SEARCH = 3,
    NULL = 4,
    ALL_VESSEL_BALANCE = 5,
    STAGE_PRIORITY_FLOW_BALANCE = 6,
    STAGE_STACK_FLOW = 7,
    STAGE_STACK_FLOW_BALANCE = 8,
}

/// <summary>A resource's definition: its name, a number for it and its density (t/unit).</summary>
public class PartResourceDefinition
{
    public string name = "";

    public int id => name.GetHashCode();

    public float density { get; set; }

    /// <summary>Plan 1625: the display name (the name itself [H]: the host keeps no localised resource titles here).</summary>
    public string displayName => name;

    /// <summary>Plan 1627: 3 corpus DLLs call the name's getter (others read the field): a plain method with the getter's name, so both bind.</summary>
    public string get_name() => name;

    /// <summary>Plan 1627: shown and adjustable in a part's window, its flow mode and unit cost (B9PartSwitch, RasterPropMonitor). Defaults [H]: no definition
    /// values beyond density are carried to the layer.</summary>
    public bool isTweakable { get; set; } = true;

    public bool isVisible { get; set; } = true;

    public ResourceFlowMode resourceFlowMode { get; set; } = ResourceFlowMode.ALL_VESSEL;

    public float unitCost { get; set; }

    /// <summary>Plan 1635: how the player may move this resource between parts. SystemHeat's fuel container sets it by reflection on a private field of
    /// this name (its literal `_resourceTransferMode`), so the value lives in that field. Default PUMP [H].</summary>
    private ResourceTransferMode _resourceTransferMode = ResourceTransferMode.PUMP;

    public ResourceTransferMode resourceTransferMode => _resourceTransferMode;
}

/// <summary>The resource definitions, by name (made on first ask; density from the host).</summary>
public partial class PartResourceLibrary
{
    private static PartResourceLibrary _instance;
    private readonly Dictionary<string, PartResourceDefinition> _byName = new Dictionary<string, PartResourceDefinition>();

    // Plan 1653: made once even when two threads ask first.
    public static PartResourceLibrary Instance => System.Threading.LazyInitializer.EnsureInitialized(ref _instance);

    /// <summary>Plan 1628: reloads the definitions (ModuleManager after patching). The host gives them once; nothing to reload [H].</summary>
    public void LoadDefinitions()
    {
    }

    public PartResourceLibrary() => resourceDefinitions = new PartResourceDefinitionList(this);

    /// <summary>Plan 1626: every definition (3 corpus DLLs; the names come from the host's resource list).</summary>
    public PartResourceDefinitionList resourceDefinitions;

    /// <summary>Plan 1622: electric charge's id (a definition's id is its name's hash here, <see cref="PartResourceDefinition.id"/>).</summary>
    public static int ElectricityHashcode = "ElectricCharge".GetHashCode();

    /// <summary>Drops the instance (a fresh world).</summary>
    public static void ResetForHost() => _instance = null;

    public PartResourceDefinition GetDefinition(string name)
    {
        if (string.IsNullOrEmpty(name))
            return PeriapsisMiss.Report<PartResourceDefinition>("resource definition", this, name ?? "(null)");
        // Plan 1653: one lock over the table. Parts are built on worker threads too (the flight bootstrap's parallel load), and two first asks at once
        // corrupted the dictionary (the flaky autopilot-menu test of plan 1642).
        lock (_byName)
        {
            if (!_byName.TryGetValue(name, out var d))
                _byName[name] = d = new PartResourceDefinition
                {
                    name = name, density = (float)(GameHooks.ResourceDensity?.Invoke(name) ?? 0.0), resourceFlowMode = FlowModeOf(name),
                };
            return d;
        }
    }

    /// <summary>
    /// Plan 1659: the definition's <c>flowMode</c> from its <c>RESOURCE_DEFINITION</c> node (stock: the fuels <c>STACK_PRIORITY_SEARCH</c>, solid fuel
    /// <c>NO_FLOW</c>, electric charge <c>ALL_VESSEL</c>); a definition without one, or no database, keeps <c>ALL_VESSEL</c> [H: the original's default].
    /// The flight engineer's simulation finds an engine's tanks by this mode.
    /// </summary>
    private static ResourceFlowMode FlowModeOf(string name)
    {
        var nodes = GameHooks.DatabaseConfigs?.Invoke("RESOURCE_DEFINITION");
        if (nodes != null)
            foreach (var entry in nodes)
                if (entry.Node.GetValue("name") == name)
                    return Enum.TryParse<ResourceFlowMode>(entry.Node.GetValue("flowMode"), true, out var mode) ? mode : ResourceFlowMode.ALL_VESSEL;
        return ResourceFlowMode.ALL_VESSEL;
    }

    /// <summary>The definition whose <see cref="PartResourceDefinition.id"/> is <paramref name="id"/>, or null.</summary>
    internal PartResourceDefinition ById(int id)
    {
        lock (_byName)
            foreach (var d in _byName.Values)
                if (d.id == id)
                    return d;
        // Plan 1626: a definition not asked for by name yet, from the host's list.
        foreach (var name in GameHooks.ResourceNames?.Invoke() ?? Array.Empty<string>())
            if (name.GetHashCode() == id)
                return GetDefinition(name);
        // Plan 1622: electric charge by its well-known id before anyone asked for it by name.
        return id == ElectricityHashcode ? GetDefinition("ElectricCharge") : null;
    }
}

/// <summary>One resource a part holds.</summary>
public class PartResource
{
    public string resourceName = "";
    public double amount;
    public double maxAmount;
    public Part part;

    /// <summary>Plan 2332 (G): the resource's flow state flag (RealFuels' tank code sets it on a tank it adds; the census's PartResource._flowState). [H] off.</summary>
    public bool _flowState;

    /// <summary>Plan 2332 (G): the resource's flow mode field (RealFuels' tank code reads it on a tank it adds; the census's PartResource._flowMode). [H] both ways.</summary>
    public FlowMode _flowMode = FlowMode.Both;

    /// <summary>Plan 1626: the flow modes a part's resource is set to (values in the modder reference's order [P]).</summary>
    public enum FlowMode
    {
        None = 0,
        Out = 1,
        In = 2,
        Both = 3,
    }

    public PartResource()
    {
    }

    public PartResource(Part p) => part = p;

    /// <summary>Plan 1626: a copy of another resource (amounts, flags and definition).</summary>
    public PartResource(PartResource r)
    {
        resourceName = r.resourceName;
        amount = r.amount;
        maxAmount = r.maxAmount;
        part = r.part;
        flowState = r.flowState;
        flowMode = r.flowMode;
        info = r.info;
        hideFlow = r.hideFlow;
        isTweakable = r.isTweakable;
        isVisible = r.isVisible;
    }

    /// <summary>Plan 1626: whether the resource may flow (a property, as 3 corpus DLLs bind <c>get_/set_flowState</c>; was a field).</summary>
    public bool flowState { get; set; } = true;

    public FlowMode flowMode { get; set; } = FlowMode.Both;

    public bool hideFlow;
    public bool isTweakable = true;
    public bool isVisible = true;
    public bool simulationResource;

    /// <summary>Plan 1626: the definition (a field, as 2 corpus DLLs bind it; was a property). Set when the resource is made or named (<see cref="SetInfo"/>).</summary>
    public PartResourceDefinition info;

    /// <summary>Plan 1626: sets the definition (and the name from it).</summary>
    public void SetInfo(PartResourceDefinition definition)
    {
        info = definition;
        if (definition != null)
            resourceName = definition.name;
    }
}

/// <summary>The resources of a part.</summary>
public partial class PartResourceList : IEnumerable<PartResource>
{
    /// <summary>Plan 1630: the store itself, keyed by the definition id (the name's hash code), in insertion order. B9 Part Switch adds to it
    /// and Firespitter replaces it with a new one (modsigs: the field, `Add`, the constructor), so every member below reads it, never a copy.</summary>
    public DictionaryValueList<int, PartResource> dict = new DictionaryValueList<int, PartResource>();

    private IEnumerable<PartResource> All()
    {
        for (var i = 0; i < dict.Count; i++)
            yield return dict.At(i);
    }

    public int Count => dict.Count;

    public PartResource this[string name] => name != null && dict.TryGetValue(name.GetHashCode(), out var r) ? r : null;

    public PartResource this[int index] => dict.At(index);

    public bool Contains(string name) => this[name] != null;

    /// <summary>Plan 1630: removes that resource (B9 Part Switch, modsigs); false when it is not in the list.</summary>
    public bool Remove(PartResource resource) => resource?.resourceName != null && dict.Remove(resource.resourceName.GetHashCode());

    /// <summary>The resource whose definition id is <paramref name="id"/>, or null.</summary>
    public PartResource Get(int id) => dict.TryGetValue(id, out var r) ? r : PeriapsisMiss.Report<PartResource>("resource id " + id + " (" + (PartResourceLibrary.Instance.ById(id)?.name ?? "?") + ")", this, "");

    /// <summary>Plan 1624: the resource of that name, or null (Dynamic Battery Storage, modsigs).</summary>
    public PartResource Get(string name) => this[name];

    /// <summary>Adds or returns the resource of that name (the host's mirror).</summary>
    public PartResource Ensure(string name, Part part)
    {
        var r = this[name];
        if (r == null)
            dict.Add(name.GetHashCode(), r = new PartResource { resourceName = name, part = part, info = PartResourceLibrary.Instance.GetDefinition(name) });
        return r;
    }

    public IEnumerator<PartResource> GetEnumerator() => All().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => All().GetEnumerator();
}

/// <summary>A part's sound and effect group (inert). Plan 1634: serializable, so a module's never-assigned group field comes back empty from the prefab
/// copy (Firespitter's sound module) [P].</summary>
[Serializable]
public class FXGroup
{
    public string name = "";
    public bool active;

    public FXGroup(string groupID) => name = groupID;

    public void setActive(bool value) => active = value;

    /// <summary>Plan 1627: the group's sound (Firespitter, RasterPropMonitor); kept, not heard [H].</summary>
    public AudioSource audio;

    /// <summary>Plan 1627: a one-shot effect (nothing is drawn or played).</summary>
    public void Burst()
    {
    }
}

/// <summary>Drives a part's colour from a 0..1 value (the value is kept; nothing is drawn by the stand-in).</summary>
public class ModuleColorChanger : PartModule
{
    [KSPField]
    public string moduleID = "";

    /// <summary>The last value set.</summary>
    public float Scalar { get; private set; }

    public void SetScalar(float t) => Scalar = t;
}

/// <summary>The scenes a part-window control shows in. Values <c>[H]</c>.</summary>
[Flags]
public enum UI_Scene
{
    None = 0,
    // Plan 1634: Editor is 1 and Flight 2 (they were the other way round): B9PartSwitch's subtype selector, an editor-only field (guiActiveEditor
    // true, guiActive false), sets scene = 1 in its attribute blob [P].
    Editor = 1,
    Flight = 2,
    All = 3,
}

/// <summary>A part-window control on a field (an attribute; the stand-in keeps its settings, it draws nothing).</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public partial class UI_Control : Attribute
{
    public UI_Scene scene = UI_Scene.All;
    public bool controlEnabled = true;
    /// <summary>Plan 1634: the scenes in which a change reaches the symmetry twins (SystemHeat's attribute blobs give it as this enum; it was a bool) [P].</summary>
    public UI_Scene affectSymCounterparts = UI_Scene.All;

    /// <summary>Plan 1634 (SystemHeat): whether a change skips the editor's ship-changed event (kept).</summary>
    public bool suppressEditorShipModified;
    public Callback<BaseField, object> onFieldChanged;
}

/// <summary>Plan 1634 (SystemHeat): a choice among named options (kept; the head draws its own part window).</summary>
public class UI_ChooseOption : UI_Control
{
    public string[] options = new string[0];
    public string[] display;

    public UI_ChooseOption()
    {
    }
}

/// <summary>A slider.</summary>
public class UI_FloatRange : UI_Control
{
    public float minValue;
    public float maxValue = 1f;
    public float stepIncrement = 0.1f;

    public UI_FloatRange()
    {
    }
}

/// <summary>An on/off switch.</summary>
public class UI_Toggle : UI_Control
{
    public string enabledText = "";
    public string disabledText = "";

    public UI_Toggle()
    {
    }
}

/// <summary>
/// Plan 1757: TweakScale's scale control (KSP's editor control for a scale: a number with a unit and a slider). The members are those its attributes name
/// (<c>minValue</c>, <c>maxValue</c>, <c>stepIncrement</c>, <c>incrementSlide</c>, <c>unit</c>). The stand-in is a slider, so the head draws it as one [P].
/// Plan 1761: <c>incrementSlide</c> is a <c>float[]</c> in the DLL's own references (Scale.dll's member reference reads
/// <c>UI_ScaleEdit::incrementSlide : float32[]</c>, read from the metadata with System.Reflection.Metadata, not guessed). A <c>float</c> made the attribute's
/// object initializer fail with MissingFieldException, which left the slider at the 0 to 1 default of <see cref="UI_FloatRange"/>.
/// </summary>
public class UI_ScaleEdit : UI_FloatRange
{
    public float[] incrementSlide = new float[0];
    public float[] intervals = new float[0];
    public int sigFigs; // plan 1761: an int in the DLL's references (metadata probe), read by the attribute's initializer
    public string unit = "";

    public UI_ScaleEdit()
    {
    }
}

/// <summary>Plan 1757: a label control (a field the part window shows as text, not an input). The stand-in keeps its settings; the head draws a readout.</summary>
public class UI_Label : UI_Control
{
    public UI_Label()
    {
    }
}
