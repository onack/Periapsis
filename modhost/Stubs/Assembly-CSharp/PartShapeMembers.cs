// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using UnityEngine;

// Plan 1769 (procedural parts): the part, node, event and editor members a part-shaping mod reads while it builds a part. Each is kept as the
// engine's own name; the stand-in's value is the engine's default unless a note says otherwise.

public partial class AttachNode
{
    /// <summary>The node's breaking force (the part's own value; the stand-in keeps what a config or a mod writes).</summary>
    public float breakingForce;

    /// <summary>The node's breaking torque (the same kind of value as <see cref="breakingForce"/>).</summary>
    public float breakingTorque;

    /// <summary>The node on the attached part that points back at this node's owner, or null when nothing is attached.</summary>
    public AttachNode FindOpposingNode() => attachedPart?.attachNodes?.FirstOrDefault(n => n.attachedPart == owner);
}

public partial class Part
{
    /// <summary>The part's joint breaking force and torque (Procedural Fairings writes them from its size; the stand-in keeps what is written).</summary>
    public float breakingForce = 22f;

    public float breakingTorque = 22f;

    /// <summary>A mouse-down handler on the part (Procedural Fairings adds one to its sides); the stand-in keeps the list and never raises it [H].</summary>
    public delegate void OnActionDelegate(Part p);

    private readonly System.Collections.Generic.List<OnActionDelegate> _onMouseDown = new();

    public void AddOnMouseDown(OnActionDelegate method) => _onMouseDown.Add(method);

    public void RemoveOnMouseDown(OnActionDelegate method) => _onMouseDown.Remove(method);

    /// <summary>
    /// The nodes whose id starts with <paramref name="nodeId"/> (Procedural Fairings asks for its numbered <c>connect</c> nodes by the stem) [H: a prefix
    /// match; the mod's numbered nodes are found by it].
    /// </summary>
    public AttachNode[] FindAttachNodes(string nodeId) => attachNodes.Where(n => n.id != null && n.id.StartsWith(nodeId, System.StringComparison.Ordinal)).ToArray();

    /// <summary>Whether the part is a symmetry copy of another (the engine sets it on the copies; the stand-in makes none [H]).</summary>
    public bool isClone;

    /// <summary>The part's position and rotation at its prefab, as a mod that rescales it reads them back.</summary>
    public Vector3 orgPos;

    public Quaternion orgRot = Quaternion.identity;

    /// <summary>The part's variant module (null for a part without variants).</summary>
    public ModulePartVariants variants;

    /// <summary>The node of this part whose attached part is <paramref name="other"/>, or null.</summary>
    public AttachNode FindAttachNodeByPart(Part other) => attachNodes.FirstOrDefault(n => n.attachedPart == other);
}

public partial class ModulePartVariants
{
    /// <summary>Whether the variant's drag cubes are one set per multiple-cube part (the stock variant switcher reads it; off here [H]).</summary>
    public bool useMultipleDragCubes;
}

public partial class ModuleGimbal
{
    /// <summary>The name of the transform the gimbal turns (set from the module's config).</summary>
    public string gimbalTransformName = "";

    /// <summary>Plan 2110: the range in each direction (Procedural Parts' SRB sets all four from its bell's range). Kept; our gimbal reads <c>gimbalRange</c> [H].</summary>
    public float gimbalRangeXP;
    public float gimbalRangeXN;
    public float gimbalRangeYP;
    public float gimbalRangeYN;
}

public partial class ModuleEngines
{
    /// <summary>Rebuilds the engine's propellant list from the part's resources. The stand-in reads the part's resources live, so nothing is rebuilt [H].</summary>
    public void SetupPropellant()
    {
    }
}

public partial class AvailablePart
{
    /// <summary>The part's editor icon prefab (none is built here [H]).</summary>
    public UnityEngine.GameObject iconPrefab;
}

public partial class UI_Control
{
    /// <summary>Called when a field changes in a symmetry copy as well (the part window's symmetry hook).</summary>
    public Callback<BaseField, object> onSymmetryFieldChanged;
}

public static partial class MonoUtilities
{
    /// <summary>Redraws a part's context window. The stand-in draws no part window, so nothing is redrawn [H].</summary>
    public static void RefreshPartContextWindow(Part part)
    {
    }
}

public static partial class GameEvents
{
    /// <summary>Fired when the time-warp rate changes (the stand-in's warp is set by the session; no caller raises it [H]).</summary>
    public static EventVoid onTimeWarpRateChanged = new EventVoid("onTimeWarpRateChanged");
}

public partial class GameParameters
{
    public partial class AdvancedParams
    {
        /// <summary>Whether part upgrades are allowed in sandbox (the difficulty default is off).</summary>
        public bool PartUpgradesInSandbox;
    }
}
