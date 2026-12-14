// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 1751 (Kerbal Attachment System): the game's interfaces and members that attachment mods' part modules use. A part module that implements one
// loads whole; the decouple call is made by the game's staging and decoupling, which the native layer does not run through these interfaces yet.
// The events are the ones the mod binds to (its census, plan 1751); nothing raises them yet except where the native layer already does.
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Plan 1751: a part module that acts when its part is decoupled (the game calls it after a decouple; the node name is the decoupler's).</summary>
public interface IActivateOnDecouple
{
    void DecoupleAction(string nodeName, bool weDecoupled);
}

/// <summary>Plan 1751: a joint that can be locked and unlocked (its members are not called by any mod here, so the interface has none).</summary>
public interface IJointLockState
{
    /// <summary>Plan 2332: whether the module's joint is free to move now (the joint mod skips such a part's joint). The mods implement it.</summary>
    bool IsJointUnlocked();
}

public partial class Part
{
    private BaseEventList _partEvents;

    /// <summary>
    /// Plan 2125 (Kerbal Attachment System): the part's own buttons, apart from its modules' (a mod adds one to another part's window in code: KAS's person module
    /// adds "Attach connector" to a target part when that part's window opens). The session's part window lists them with the modules' events.
    /// </summary>
    public BaseEventList Events => _partEvents ??= new BaseEventList();
}

public partial class PartModuleList
{
    /// <summary>Plan 1751 (Kerbal Attachment System): the position of a module in the part's list, or -1.</summary>
    public int IndexOf(PartModule module) => _list.IndexOf(module);
}

/// <summary>Plan 1751: a button's action (the game's delegate for a <c>BaseEvent</c> made in code).</summary>
public delegate void BaseEventDelegate();

public partial class BaseEvent
{
    /// <summary>Plan 1751 (Kerbal Attachment System): a button made by a module in code. It is added to the list and runs <paramref name="onInvoke"/>.</summary>
    public BaseEvent(BaseEventList list, string name, BaseEventDelegate onInvoke, KSPEvent attributes)
        : this(name, attributes ?? new KSPEvent(), () => onInvoke?.Invoke())
    {
        list?.Add(this);
    }

    /// <summary>Plan 1751: the button is shown while the part is not the focus (kept; the window shows the flag as the attribute says [H]).</summary>
    public bool guiActiveUncommand;
}

public partial class GameSettings
{
    /// <summary>Plan 1751 (Kerbal Attachment System): the translation tool's switches (kept; nothing is shown or logged from them here).</summary>
    public static bool SHOW_TRANSLATION_KEYS_ON_SCREEN = GameSettingsValues.Bool("SHOW_TRANSLATION_KEYS_ON_SCREEN", false);

    public static bool LOG_MISSING_KEYS_TO_FILE = GameSettingsValues.Bool("LOG_MISSING_KEYS_TO_FILE", false);
}

public static partial class KSPUtil
{
    /// <summary>Plan 1751 (Kerbal Attachment System): a module's class name as a title, the class's "Module" prefix dropped and each word split [H: the
    /// original's spacing rule is not measured; a title is for the part window only].</summary>
    public static string PrintModuleName(string moduleName)
    {
        if (string.IsNullOrEmpty(moduleName))
            return "";
        var name = moduleName.StartsWith("Module", StringComparison.Ordinal) && moduleName.Length > 6 ? moduleName.Substring(6) : moduleName;
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                sb.Append(' ');
            sb.Append(name[i]);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Plan 1762: the EVA construction mode's controller. KAS's <c>StartLinking</c> reads <see cref="Instance"/> and <see cref="IsOpen"/> (the census of its
/// references). No construction mode runs in the flight, so it is never open.
/// </summary>
public class EVAConstructionModeController
{
    public static EVAConstructionModeController Instance = new EVAConstructionModeController();

    public bool IsOpen => false;
}

public static partial class GameEvents
{
    /// <summary>Plan 1751: a part finished decoupling from its vessel (the event a decoupler mod listens for).</summary>
    public static EventData<Part> onPartDeCoupleComplete = new EventData<Part>("onPartDeCoupleComplete");

    /// <summary>Plan 1751: a decouple made a new vessel from the parts (old and new vessel).</summary>
    public static EventData<Vessel, Vessel> onPartDeCoupleNewVesselComplete = new EventData<Vessel, Vessel>("onPartDeCoupleNewVesselComplete");

    /// <summary>Plan 1751: two parts finished coupling (from and to).</summary>
    public static EventData<FromToAction<Part, Part>> onPartCoupleComplete = new EventData<FromToAction<Part, Part>>("onPartCoupleComplete");

    /// <summary>Plan 1751: a part's action window was built and dismissed.</summary>
    public static EventData<Part> onPartActionUICreate = new EventData<Part>("onPartActionUICreate");
    public static EventData<Part> onPartActionUIDismiss = new EventData<Part>("onPartActionUIDismiss");

    /// <summary>Plan 1751: a part was attached or detached in the construction mode of EVA (vessel and part).</summary>
    public static EventData<Vessel, Part> OnEVAConstructionModePartAttached = new EventData<Vessel, Part>("OnEVAConstructionModePartAttached");
    public static EventData<Vessel, Part> OnEVAConstructionModePartDetached = new EventData<Vessel, Part>("OnEVAConstructionModePartDetached");

    /// <summary>Plan 1751: a collision enhancer's ray hit a part (part and hit).</summary>
    public static EventData<Part, RaycastHit> OnCollisionEnhancerHit = new EventData<Part, RaycastHit>("OnCollisionEnhancerHit");

    /// <summary>Plan 1751: a part's snapshot is saved (the snapshot and the node it writes into).</summary>
    public static EventData<FromToAction<ProtoPartSnapshot, ConfigNode>> onProtoPartSnapshotSave =
        new EventData<FromToAction<ProtoPartSnapshot, ConfigNode>>("onProtoPartSnapshotSave");

    /// <summary>Plan 1751: a vessel left the rails (its physics runs again).</summary>
    public static EventData<Vessel> onVesselGoOffRails = new EventData<Vessel>("onVesselGoOffRails");
}
