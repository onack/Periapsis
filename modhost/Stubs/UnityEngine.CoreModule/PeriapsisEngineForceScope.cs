// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Periapsis.ModHost.Native.Engine;

/// <summary>
/// Plan 2365 (slice A1): while the host sends <c>FixedUpdate</c> to an engine module, <see cref="Active"/> is true and the forces the module puts on a
/// part (<c>Part.AddForce</c>, <c>AddForceAtPosition</c>) are the engine's own thrust, not the air's. The engine solver mod applies its thrust that way
/// (<c>modil SolverEngines.dll</c>: <c>ModuleEngines.FixedUpdate</c> and <c>DeferredEngineExhaustDamage.FixedUpdate</c> call <c>AddForceAtPosition</c>).
/// The flag lives here, in the core stub, because <c>Part</c> is in another stub assembly; the engine classes are matched by name, which needs no reference
/// to their assembly.
/// </summary>
public static class PeriapsisEngineForceScope
{
    /// <summary>True while an engine module's <c>FixedUpdate</c> runs (set and cleared by the host's message send).</summary>
    public static bool Active { get; set; }

    /// <summary>Classes whose <c>FixedUpdate</c> applies engine thrust: a <c>ModuleEngines</c> subclass, the engine solver's module, or its exhaust push.</summary>
    private static readonly Dictionary<Type, bool> EngineTypes = new Dictionary<Type, bool>();

    /// <summary>Whether the behaviour's class (or a base) is an engine module by name, cached per type (the host sends <c>FixedUpdate</c> every tick).</summary>
    public static bool IsEngineForceModule(MonoBehaviour behaviour)
    {
        var type = behaviour.GetType();
        if (EngineTypes.TryGetValue(type, out var known))
            return known;
        var engine = false;
        for (var t = type; t is not null && !engine; t = t.BaseType)
            engine = t.Name is "ModuleEngines" or "ModuleEnginesSolver" or "DeferredEngineExhaustDamage";
        EngineTypes[type] = engine;
        return engine;
    }
}
