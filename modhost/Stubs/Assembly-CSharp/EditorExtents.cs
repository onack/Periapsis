// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;

// Plan 2340: the editor's limit objects a mod widens (the hangar extender, FShangarExtender: modsigs on HangerExtenderExtended.dll). The host makes one
// of each when the editor scene starts, seeded with its fixed values (NativeModuleProvider.EditorExtents), and reads back what the mods made of them as
// factors (IExternalModuleProvider.EditorLimits). Nothing here moves a camera or clamps a part: the head does that with the factors.

/// <summary>Plan 2340: the editor's build space and camera distance limits [P: the member names; the values are the host's seeds, H].</summary>
public class EditorBounds : MonoBehaviour
{
    /// <summary>The scene's instance, set when the host makes it; null outside the editor.</summary>
    public static EditorBounds Instance;

    /// <summary>The box parts may be built in.</summary>
    public Bounds constructionBounds;

    /// <summary>The box the camera's target may be moved through.</summary>
    public Bounds cameraOffsetBounds;

    /// <summary>The camera's nearest distance from its target.</summary>
    public float cameraMinDistance;

    /// <summary>The camera's farthest distance from its target.</summary>
    public float cameraMaxDistance;

    /// <summary>The camera's distance when the editor opens.</summary>
    public float cameraStartDistance;
}

/// <summary>Plan 2340: the editor camera's handle [P: the member names].</summary>
public class EditorCamera : MonoBehaviour
{
    /// <summary>The scene's instance, set when the host makes it.</summary>
    public static EditorCamera Instance { get; set; }

    /// <summary>The camera the editor draws through.</summary>
    public Camera cam;
}

/// <summary>Plan 2340: the assembly building's camera limits [P: the member names].</summary>
public class VABCamera : MonoBehaviour
{
    /// <summary>The farthest distance from the target.</summary>
    public float maxDistance;

    /// <summary>The highest the target may go.</summary>
    public float maxHeight;
}

/// <summary>Plan 2340: the hangar's camera limits [P: the member names].</summary>
public class SPHCamera : MonoBehaviour
{
    /// <summary>The farthest distance from the target.</summary>
    public float maxDistance;

    /// <summary>The highest the target may go.</summary>
    public float maxHeight;

    /// <summary>How far the target may go sideways.</summary>
    public float maxDisplaceX;

    /// <summary>How far the target may go along the hangar.</summary>
    public float maxDisplaceZ;
}

public partial class EditorLogic
{
    /// <summary>Plan 2340: the button that switches between the two buildings (the host makes it with the editor; nothing presses it here [H]).</summary>
    public UnityEngine.UI.Button switchEditorBtn;
}
