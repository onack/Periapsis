// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1633 (ADR-020): the part-switching, variant, clamp, fairing and linked-mesh names that kept B9PartSwitch.dll and Restock.dll from binding
// whole (the load census; names and shapes from modsigs). Values a member returns that the published references do not state are marked [H].

/// <summary>How a part may attach (B9PartSwitch reads <see cref="srfAttach"/>). Defaults [H].</summary>
public class AttachRules
{
    public bool stack = true;
    public bool srfAttach;
    public bool allowStack = true;
    public bool allowSrfAttach;
    public bool allowCollision;
    public bool allowDock;
    public bool allowRotate = true;
    public bool allowRoot = true;
}

/// <summary>A part's symmetry kind (values [H]).</summary>
public enum SymmetryMethod
{
    Radial = 0,
    Mirror = 1,
}

/// <summary>What happened to a part in the editor (values [H]).</summary>
public enum ConstructionEventType
{
    Unknown = 0,
    PartCreated = 1,
    PartDeleted = 2,
    PartDetached = 3,
    PartAttached = 4,
    PartPicked = 5,
    PartDropped = 6,
    PartCopied = 7,
    PartRootSelected = 8,
    PartOffset = 9,
    PartRotated = 10,
    PartTweaked = 11,
    PartOffsetting = 12,
    PartRotating = 13,
}

/// <summary>
/// A module that adds a panel to the editor's part information (B9PartSwitch, RealChute, RealFuels, SolverEngines implement it). The two members are
/// the ones the realism set's implementers carry (modsigs: `GetModuleTitle` and `GetDrawModulePanelCallback` are `Final` interface implementations
/// in RealChute, RealFuels, SolverEngines and FerramAerospaceResearch; `GetInfo` is `PartModule`'s own virtual). A class that implements the
/// interface explicitly names the member it implements, so a member missing here stops the class from loading: Kopernicus's
/// `Assembly.GetTypes()` threw `ReflectionTypeLoadException` ("Method not found: Callback`1 IModuleInfo.GetDrawModulePanelCallback()"), its
/// injector stopped before it built the stock system prefab, and the planet set did not load (plan 2332 slice D).
/// The host draws its own part information; the members are declared, not called.
/// </summary>
public interface IModuleInfo
{
    /// <summary>The title of the module's panel in the part information (values [H]).</summary>
    string GetModuleTitle();

    /// <summary>The panel a module draws in the part information (null: no panel). Signature from modsigs; the host does not draw it.</summary>
    Callback<Rect> GetDrawModulePanelCallback();
}

/// <summary>Details sent with a module event (<see cref="BaseEventList.Send(string, BaseEventDetails)"/>): named values of any type.</summary>
public class BaseEventDetails
{
    /// <summary>Who sent the event (values [H]).</summary>
    public enum Sender
    {
        UNKNOWN = 0,
        USER = 1,
        AUTO = 2,
        STAGING = 3,
    }

    private readonly Dictionary<string, object> _values = new Dictionary<string, object>(StringComparer.Ordinal);

    public BaseEventDetails(Sender sender) => this.sender = sender;

    public Sender sender { get; }

    public void Set<T>(string valueName, T value) => _values[valueName ?? ""] = value;

    public T Get<T>(string valueName) => _values.TryGetValue(valueName ?? "", out var v) && v is T t ? t : default;
}

/// <summary>One stock variant of a part (ReStock's variant events carry it).</summary>
public class PartVariant
{
    public string Name { get; set; } = "";

    public string DisplayName { get; set; } = "";
}

/// <summary>The stock variant switcher (B9PartSwitch checks for it on a part). Never supplied by the host [H].</summary>
public partial class ModulePartVariants : PartModule
{
    /// <summary>The variant the part is shown in. Null here: the host keeps no variant list [H]. Plan 1871: KSPDev's <c>GetCurrentPartVariant</c>
    /// reads it, and KIS's inventory calls that when it opens, so the missing getter stopped the inventory from opening.</summary>
    public PartVariant SelectedVariant { get; set; }

    /// <summary>Plan 1901: the part's variant list (the stock field KIS's part bounds read, <c>ModulePartVariants.variantList</c>). Empty here: the host keeps no
    /// variants, so a part with a variant list reads as having none [H].</summary>
    public List<PartVariant> variantList = new List<PartVariant>();

    /// <summary>Plan 1901: selects a variant by name (KSPDev's <c>ExecuteAtPartVariant</c> calls it to measure a part in each variant). No variant is kept, so
    /// nothing is selected and false comes back [H].</summary>
    public bool SetVariant(string variantName) => false;

    /// <summary>Plan 1871: applies a variant to a model's materials (KIS's inventory icon calls it for a part with a variant list). The host applies
    /// no variant here, so the icon keeps the model's own shaders [H].</summary>
    public static void ApplyVariant(Part part, Transform model, PartVariant variant, Material[] materials, bool skipVariantsShader)
    {
    }
}

/// <summary>A variant button of the part window (B9PartSwitch builds its own selector from these). Not drawn [H].</summary>
public class UIPartActionVariantButton : MonoBehaviour
{
    public UnityEngine.UI.Button buttonMain;
    public UnityEngine.UI.Image imageInvalid;
    public UnityEngine.UI.Image imagePrimaryColor;

    // The misspelling is the loader literal B9PartSwitch.dll binds.
    public UnityEngine.UI.Image imageSecomdaryColor;
    public UnityEngine.UI.Image imageSelected;
}

/// <summary>The part window's variant selector (B9PartSwitch). Not drawn [H]. Plan 1634: a part-window control (the controller's field prefabs list
/// holds it, and B9PartSwitch looks it up there).</summary>
public class UIPartActionVariantSelector : UIPartActionFieldItem
{
    public UnityEngine.UI.Button buttonNext;
    public UnityEngine.UI.Button buttonPrevious;
    public GameObject prefabVariantButton;
    public UnityEngine.UI.ScrollRect scrollMain;
    public TMPro.TextMeshProUGUI variantName;

    /// <summary>
    /// Plan 1634: the selector prefab the controller lists (B9PartSwitch builds its subtype selector from a copy and threw "Could not find
    /// FieldVariantSelector prefab" without one). Its parts are the fields above, a "Label_Variants" caption (a name the mod looks up: its user strings)
    /// and a variant button prefab with its four images. Layout and sizes are not modelled [H]: nothing draws it.
    /// </summary>
    internal static UIPartActionVariantSelector PeriapsisPrefab()
    {
        var root = new GameObject("UIPartActionVariantSelector");
        root.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(root);
        var s = root.AddComponent<UIPartActionVariantSelector>();
        GameObject Child(string name, GameObject parent)
        {
            var c = new GameObject(name);
            c.transform.parent = parent.transform;
            return c;
        }
        Child("Label_Variants", root).AddComponent<TMPro.TextMeshProUGUI>();
        s.variantName = Child("VariantName", root).AddComponent<TMPro.TextMeshProUGUI>();
        s.buttonPrevious = Child("ButtonPrevious", root).AddComponent<UnityEngine.UI.Button>();
        s.buttonNext = Child("ButtonNext", root).AddComponent<UnityEngine.UI.Button>();
        var scroll = Child("Scroll", root);
        s.scrollMain = scroll.AddComponent<UnityEngine.UI.ScrollRect>();
        s.scrollMain.content = Child("Content", scroll).AddComponent<RectTransform>();
        var button = new GameObject("UIPartActionVariantButton");
        button.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(button);
        var b = button.AddComponent<UIPartActionVariantButton>();
        b.buttonMain = button.AddComponent<UnityEngine.UI.Button>();
        b.imageInvalid = Child("Invalid", button).AddComponent<UnityEngine.UI.Image>();
        b.imagePrimaryColor = Child("PrimaryColor", button).AddComponent<UnityEngine.UI.Image>();
        b.imageSecomdaryColor = Child("SecondaryColor", button).AddComponent<UnityEngine.UI.Image>();
        b.imageSelected = Child("Selected", button).AddComponent<UnityEngine.UI.Image>();
        s.prefabVariantButton = button;
        return s;
    }
}

/// <summary>
/// A launch clamp (ReStock's clamp derives from it). The tower's transform names and heights are config fields; the stand-in does not stretch the
/// tower (our sim's clamp port does) [H].
/// </summary>
public class LaunchClamp : PartModule
{
    [KSPField]
    public string trf_towerPivot_name = "";

    [KSPField]
    public string trf_towerStretch_name = "";

    [KSPField]
    public string trf_anchor_name = "";

    [KSPField]
    public float height;

    [KSPField(isPersistant = true)]
    public float initialHeight;

    public override void OnLoad(ConfigNode node)
    {
    }

    public override void OnStart(StartState state)
    {
    }
}

namespace ProceduralFairings
{
    /// <summary>One panel of a procedural fairing (its object).</summary>
    public class FairingPanel
    {
        public GameObject go;

        /// <summary>Plan 1648 (the aerodynamics mod): the panel's collider object, bounds and view settings (kept; the head draws the fairing).</summary>
        public GameObject ColliderContainer;

        public Bounds GetBounds() => go == null ? default : new Bounds(go.transform.position, Vector3.zero);

        public void SetExplodedView(float delta)
        {
        }

        public void SetTgtExplodedView(float delta)
        {
        }

        public void SetOpacity(float o)
        {
        }

        public void SetTgtOpacity(float o)
        {
        }
    }
}

/// <summary>
/// A procedural fairing (ReStock reads its materials and panels). The stand-in builds no panels [H]. Plan 1975: its four materials are made here, as the
/// game makes them for a fairing; a null material reached ReStock's colour pass (ColorPropertyMaterialModifier.Modify, a null-reference a run of the
/// editor stack hit once plan 1838 made this module exist).
/// </summary>
public partial class ModuleProceduralFairing : PartModule
{
    public Material FairingMaterial = NewFairingMaterial("FairingMaterial");
    public Material FairingConeMaterial = NewFairingMaterial("FairingConeMaterial");
    public Material FairingFlightMaterial = NewFairingMaterial("FairingFlightMaterial");
    public Material FairingFlightConeMaterial = NewFairingMaterial("FairingFlightConeMaterial");

    private static Material NewFairingMaterial(string name) => new Material(Shader.Find("KSP/Bumped")) { name = name };

    public List<ProceduralFairings.FairingPanel> Panels = new List<ProceduralFairings.FairingPanel>();
}

namespace CompoundParts
{
    /// <summary>
    /// A compound part's linking mesh (a strut or fuel line; ReStock's derives from it). The target is not resolved through the stand-in, so the
    /// target calls are not made by the host [H].
    /// </summary>
    public class CModuleLinkedMesh : PartModule
    {
        /// <summary>The model object of the stretched line: the config's <c>lineObjName</c>, found by name in the part's model (plan 1836).</summary>
        [KSPField]
        public string lineObjName = "";

        /// <summary>The line's transform, found in <see cref="OnLoad"/> (plan 1836: a mod's OnStart reads it, and it was never set here, so it was null).</summary>
        public Transform line;

        public override void OnLoad(ConfigNode node)
        {
            line = part == null || string.IsNullOrEmpty(lineObjName) ? null : part.FindModelTransform(lineObjName);
        }

        public override void OnStart(StartState state)
        {
        }

        public virtual void OnTargetSet(Part target)
        {
        }

        public virtual void OnTargetUpdate()
        {
        }

        public virtual void OnPreviewAttachment(Vector3 rDir, Vector3 rPos, Quaternion rRot)
        {
        }
    }
}

namespace KSP.UI
{
    /// <summary>A tooltip's prefab (B9PartSwitch).</summary>
    public class Tooltip : MonoBehaviour
    {
    }
}

namespace KSP.UI.TooltipTypes
{
    /// <summary>A tooltip with a title and text (B9PartSwitch). Not drawn [H].</summary>
    public class TooltipController_TitleAndText : KSP.UI.TooltipController
    {
        public string titleString = "";
        public string textString = "";
    }
}

public partial class Part
{
    /// <summary>Plan 1633: how the part may attach (B9PartSwitch).</summary>
    public AttachRules attachRules = new AttachRules();

    /// <summary>Plan 1633: the symmetry kind it was placed with (B9PartSwitch) [H: radial].</summary>
    public SymmetryMethod symMethod = SymmetryMethod.Radial;

    private MaterialPropertyBlock _mpb;

    /// <summary>Plan 1633: the part's shared renderer overrides (ReStock).</summary>
    public MaterialPropertyBlock mpb => _mpb ??= new MaterialPropertyBlock();

    /// <summary>Plan 1633: the resources a simulation reads (B9PartSwitch). The host keeps one list: the same as <see cref="Resources"/> [H].</summary>
    public PartResourceList SimulationResources => Resources;

    /// <summary>Plan 1633: takes a module off the part and destroys it (B9PartSwitch).</summary>
    public void RemoveModule(PartModule module)
    {
        if (module == null)
            return;
        Modules.Remove(module);
        Destroy(module);
    }

    /// <summary>Plan 1633: removes a resource by name (B9PartSwitch); false when the part holds none.</summary>
    public bool RemoveResource(string resourceName) => Resources.Remove(Resources[resourceName]);

    /// <summary>Plan 1774: removes the resource (Procedural Parts' tank switcher drops a tank's resource it no longer holds); false when the part holds none.</summary>
    public bool RemoveResource(PartResource resource) => Resources.Remove(resource);
}
