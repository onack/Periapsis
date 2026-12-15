// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;
using UnityEngine.Rendering;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2367 slice D: the reflection probe type Deferred and TexturesUnlimited reference. Without it the Deferred addon's start threw a TypeLoad and
/// RealHeat's DLL tests failed on the same type (plan 2365).
/// </summary>
[Collection("NativeWorld")]
public sealed class ReflectionProbeStandInTests
{
    [Fact]
    public void Reflection_probe_holds_the_settings_a_mod_writes_and_renders_nothing()
    {
        var probe = new GameObject("ProbeHost").AddComponent<ReflectionProbe>();

        probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
        probe.resolution = 256;
        probe.size = new Vector3(20f, 20f, 20f);
        probe.shadowDistance = 50f;

        Assert.Equal(ReflectionProbeClearFlags.SolidColor, probe.clearFlags);
        Assert.Equal(256, probe.resolution);
        Assert.Equal(20f, probe.size.x, 3);
        Assert.Equal(0, probe.RenderProbe());
    }
}
