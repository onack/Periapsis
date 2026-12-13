// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;

// The part, staging, field and message members a procedural fairing mod (fairing bases and sides shaped around a payload) reads and calls, from the
// mod DLL's metadata (modsigs). Each is kept as the engine's own name; the stand-in's value is the engine's default unless a note says otherwise.

public partial class Part
{
    /// <summary>The part's staging was turned on or off by a module; the stand-in's stage list reads <see cref="PartModule.stagingEnabled"/> [H: nothing to rebuild].</summary>
    public void UpdateStageability(bool propagate, bool iconUpdate)
    {
    }

    /// <summary>
    /// An impulse on the part (the fairing decoupler pushes its sides away). It goes to the part's body as an impulse, the load path every vessel's
    /// parts reach the sim by (a part's own force is read as aerodynamics, only for the vessels the aerodynamics asks about); without a body, kept with the
    /// part's force (one step's force times the step) [H].
    /// </summary>
    public void AddImpulse(Vector3d impulse)
    {
        if (Rigidbody != null)
        {
            Rigidbody.AddForce(new Vector3((float)impulse.x, (float)impulse.y, (float)impulse.z), ForceMode.Impulse);
            return;
        }
        var dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
        AddForce(impulse * (1.0 / dt));
    }

    /// <summary>A part event without options (the overload the fairing mod calls); goes to no one, as the three-argument one [H].</summary>
    public void SendEvent(string eventName, BaseEventDetails eventDetails) => SendEvent(eventName, eventDetails, 0);
}

public partial class ModulePartVariants
{
    /// <summary>The selected variant's index in <see cref="variantList"/>; 0 when none is selected or listed (the engine's first variant) [H].</summary>
    public int GetCurrentVariantIndex()
    {
        var i = SelectedVariant == null ? -1 : variantList.IndexOf(SelectedVariant);
        return i < 0 ? 0 : i;
    }
}

public partial class AttachNode
{
    /// <summary>The node's second axis (the engine's default is the part's forward axis [H]).</summary>
    public Vector3 secondaryAxis = Vector3.forward;
}

namespace TMPro
{
    public partial class TMP_Text
    {
        /// <summary>The width of the rendered text; the stand-in lays out no glyphs, so it is zero [H].</summary>
        public float renderedWidth => 0f;
    }
}

public partial class PhysicsGlobals
{
    /// <summary>The joint break force and torque factors (the engine's defaults are 20 [H]).</summary>
    public static float JointBreakForceFactor => 20f;

    public static float JointBreakTorqueFactor => 20f;
}

public partial class BaseField
{
    /// <summary>Shown in the part window of a craft that is not the active one.</summary>
    public bool guiActiveUnfocused { get; set; }
}

public partial class ModuleAnimateGeneric
{
    /// <summary>How far the animation goes when deployed, 0 to 100 (the engine's default is the whole way).</summary>
    [KSPField(isPersistant = true)]
    public float deployPercent = 100f;
}

public partial class ScreenMessages
{
    /// <summary>A message with a colour; the stand-in posts it as the plain message (the colour is not kept) [H].</summary>
    public static ScreenMessage PostScreenMessage(string message, float duration, ScreenMessageStyle style, Color color) => PostScreenMessage(message, duration, style);
}

public partial class UI_Control
{
    /// <summary>The control's part-window item; null, the head draws the part window [H].</summary>
    public UIPartActionItem partActionItem;
}

public static partial class GameEvents
{
    /// <summary>A saved game's state was loaded.</summary>
    public static EventData<ConfigNode> onGameStateLoad = new EventData<ConfigNode>("onGameStateLoad");
}

public partial class DragCubeList
{
    /// <summary>The cube of that name, or null.</summary>
    public DragCube GetCube(string cubeName) => Cubes.Find(c => c.Name == cubeName);

    /// <summary>Every cube's weight back to zero (the engine's reset before a weight is set) [H].</summary>
    public void ResetCubeWeights()
    {
        foreach (var c in Cubes)
            c.Weight = 0f;
    }

    /// <summary>Copies <paramref name="values"/> into <paramref name="cubeArray"/>, a face it lacks taking <paramref name="defaultValue"/> [H: the copy a cube clone uses].</summary>
    public static void SetCubeArray(float[] cubeArray, float[] values, float defaultValue)
    {
        if (cubeArray == null)
            return;
        for (var i = 0; i < cubeArray.Length; i++)
            cubeArray[i] = values != null && i < values.Length ? values[i] : defaultValue;
    }
}

public partial class DragCubeSystem
{
    /// <summary>Prepares a part's copy for a cube render; nothing is rendered here [H].</summary>
    public void SetupPartForRender(Part p, GameObject partObject)
    {
    }
}

/// <summary>The part window's aerodynamics readout; the head draws its own part window, so none is made [H].</summary>
public class UIPartActionAeroDisplay : UIPartActionItem
{
    public void Setup(UIPartActionWindow window, Part part, UI_Scene scene)
    {
    }
}

public partial class UIPartActionWindow
{
    public bool CanActivateAeroDisplay(Part part) => false;

    public UIPartActionAeroDisplay TrySetAeroControl(Part part) => null;
}
