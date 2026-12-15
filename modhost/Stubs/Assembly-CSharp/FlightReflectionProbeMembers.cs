// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 2367 slice D: the stock flight reflection probe that Deferred's lighting reads from the flight camera (`FlightCamera.reflectionProbe`, its
// `probeComponent` and `OnSettingsUpdate`; `modil --refs FlightReflectionProbe` over Deferred.dll). Placeholders: it holds the probe component a mod
// reads and updates nothing.

/// <summary>Plan 2367: the flight scene's reflection probe (kept; the stock one re-applies its settings in <see cref="OnSettingsUpdate"/>).</summary>
public partial class FlightReflectionProbe
{
    public UnityEngine.ReflectionProbe probeComponent;

    public void OnSettingsUpdate()
    {
    }
}

/// <summary>Plan 2367: the flight camera's reflection probe (kept; null until a mod sets it).</summary>
public partial class FlightCamera
{
    public FlightReflectionProbe reflectionProbe;
}
