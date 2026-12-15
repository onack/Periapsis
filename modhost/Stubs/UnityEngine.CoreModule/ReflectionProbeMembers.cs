// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 2367 slice D: the reflection probe type and the members the mod DLLs reference (Deferred's lighting, TexturesUnlimited's editor probe; `modil --refs
// ReflectionProbe` over the realism set). Placeholders, as the rest of this assembly: a probe holds what a mod wrote and renders nothing. Names and
// signatures are the public script reference's, and the enums are in UnityEngine.Rendering as the mods' IL names them.
namespace UnityEngine
{
    /// <summary>Plan 2367: a reflection probe (kept; nothing is rendered). <see cref="RenderProbe"/> returns the render id a real probe returns.</summary>
    public partial class ReflectionProbe : Behaviour
    {
        public Rendering.ReflectionProbeClearFlags clearFlags { get; set; }

        public Color backgroundColor { get; set; }

        public int cullingMask { get; set; }

        public float farClipPlane { get; set; } = 1000f;

        public float nearClipPlane { get; set; } = 0.3f;

        public float shadowDistance { get; set; } = 100f;

        public bool boxProjection { get; set; }

        public bool hdr { get; set; } = true;

        public Rendering.ReflectionProbeMode mode { get; set; }

        public Rendering.ReflectionProbeRefreshMode refreshMode { get; set; }

        public Rendering.ReflectionProbeTimeSlicingMode timeSlicingMode { get; set; }

        public int resolution { get; set; } = 128;

        public Vector3 size { get; set; } = new Vector3(10f, 10f, 10f);

        public int RenderProbe() => 0;
    }
}

namespace UnityEngine.Rendering
{
    /// <summary>Plan 2367: what a reflection probe clears to (the stock values).</summary>
    public enum ReflectionProbeClearFlags
    {
        Skybox = 1,
        SolidColor = 2,
    }

    /// <summary>Plan 2367: when a reflection probe is rendered.</summary>
    public enum ReflectionProbeMode
    {
        Baked = 0,
        Realtime = 1,
        Custom = 2,
    }

    /// <summary>Plan 2367: how often a realtime reflection probe re-renders.</summary>
    public enum ReflectionProbeRefreshMode
    {
        OnAwake = 0,
        EveryFrame = 1,
        ViaScripting = 2,
    }

    /// <summary>Plan 2367: how a realtime reflection probe spreads its faces over frames.</summary>
    public enum ReflectionProbeTimeSlicingMode
    {
        AllFacesAtOnce = 0,
        IndividualFaces = 1,
        NoTimeSlicing = 2,
    }
}
