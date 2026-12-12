// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using UnityEngine;

// Plan 1625 (ADR-020): the cockpit interior names a compiled mod refers to (5 corpus DLLs: Firespitter, MechJebRPM, NFPropUtils, RasterPropMonitor,
// SCANsat; member list from the load census). The host builds no interior (no head draws one), so a mod's prop module loads and its types resolve, and
// nothing calls it [H: an interior is built only when the player enters the cockpit view, which no head has].

/// <summary>A part's interior: its props.</summary>
public partial class InternalModel : MonoBehaviour
{
    public List<InternalProp> props = new List<InternalProp>();

    public Part part;

    /// <summary>Plan 1629: the seats and the config (none built [H]).</summary>
    public List<InternalSeat> seats = new List<InternalSeat>();

    public string internalName = "";

    public ConfigNode internalConfig = new ConfigNode("INTERNAL");

    public Transform FindModelTransform(string childName)
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
            if (t.name == childName)
                return t;
        return null;
    }

    public Animation[] FindModelAnimators(string clipName) => GetComponentsInChildren<Animation>();

    public T[] FindModelComponents<T>() where T : Component => GetComponentsInChildren<T>();
}

/// <summary>Plan 1629: a seat of an interior: who sits in it.</summary>
public partial class InternalSeat
{
    public ProtoCrewMember crew;
    public Kerbal kerbalRef;
    public bool taken;
    public string seatTransformName = "";
}

/// <summary>One prop of an interior: its model and its modules.</summary>
public class InternalProp : MonoBehaviour
{
    public int propID;
    public string propName = "";
    public bool hasModel;
    public InternalModel internalModel;
    public List<InternalModule> internalModules = new List<InternalModule>();

    public Part part => internalModel != null ? internalModel.part : null;

    /// <summary>Adds the module the node names (a mod's class by its name, found by the host's resolver) and loads the node into it; null when none.</summary>
    public InternalModule AddModule(ConfigNode node)
    {
        var name = node?.GetValue("name") ?? "";
        var type = Periapsis.ModHost.Native.Game.GameHooks.ResolveInternalModule?.Invoke(name);
        if (type == null || !typeof(InternalModule).IsAssignableFrom(type))
            return null;
        var m = (InternalModule)gameObject.AddComponent(type);
        m.internalProp = this;
        m.moduleID = internalModules.Count;
        internalModules.Add(m);
        m.Load(node);
        return m;
    }

    public Animation[] FindModelAnimators(string clipName)
    {
        var list = new List<Animation>();
        foreach (var a in gameObject.GetComponentsInChildren<Animation>())
            if (a[clipName] != null)
                list.Add(a);
        return list.ToArray();
    }

    public Transform FindModelTransform(string childName) => FindHeirarchyTransform(transform, childName);

    /// <summary>The first object named <paramref name="name"/> under <paramref name="parent"/> (itself included). The spelling is the original's.</summary>
    public static Transform FindHeirarchyTransform(Transform parent, string name)
    {
        if (parent == null)
            return null;
        if (parent.name == name)
            return parent;
        for (var i = 0; i < parent.childCount; i++)
            if (FindHeirarchyTransform(parent.GetChild(i), name) is { } hit)
                return hit;
        return null;
    }

    public T FindModelComponent<T>() where T : Component => gameObject.GetComponentInChildren<T>();

    public T FindModelComponent<T>(string childName) where T : Component => FindModelTransform(childName)?.GetComponent<T>();

    public T[] FindModelComponents<T>() where T : Component => gameObject.GetComponentsInChildren<T>();
}

/// <summary>A module of an interior prop (a mod's monitor, a switch).</summary>
public class InternalModule : MonoBehaviour
{
    public InternalProp internalProp;
    public int moduleID;

    public InternalModule()
    {
    }

    public string ClassName => GetType().Name;

    public Part part => internalProp != null ? internalProp.part : null;

    public Vessel vessel => part != null ? part.vessel : null;

    public InternalModel internalModel => internalProp != null ? internalProp.internalModel : null;

    /// <summary>Loads the module's fields from its node (the same field loading a part module's has), then its <see cref="OnLoad"/>.</summary>
    public void Load(ConfigNode node)
    {
        if (node == null)
            return;
        new BaseFieldList(this).Load(node);
        OnLoad(node);
    }

    public virtual void OnAwake()
    {
    }

    public virtual void OnLoad(ConfigNode node)
    {
    }

    public virtual void OnUpdate()
    {
    }

    public virtual void OnFixedUpdate()
    {
    }

    /// <summary>
    /// Plan 1647: a module's set-up from a node, called by name (RasterPropMonitor's page handler set-up asks every handler module for a public
    /// <c>Configure</c> and reads its parameters with no null check: without this member it threw 128 times, caught by the mod, and no page handler
    /// was wired [C: measured; with it, 0]). Nothing is done here; a module that declares its own (the page text switcher) is found first.
    /// [H: that the original's module base has such a member; inferred from the mod's unconditional call.]
    /// </summary>
    public void Configure(ConfigNode node)
    {
    }
}
