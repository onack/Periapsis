// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Concurrent;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.World;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2332 (F1): the numbers of a DLL engine (an engine-family module from a mod's own assembly, such as the fuel mod's <c>ModuleEnginesRF</c>) as the
/// module holds them after its own code ran, so the sim burns the engine it reads (<see cref="IExternalModuleProvider.EngineState"/>). A stock engine
/// (the stand-in's own type) is the sim's from the part's config and is not reported here.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>The engine state of the flight part <paramref name="partId"/>'s module <paramref name="moduleIndex"/> (its config index), or null.</summary>
    public ExternalEngineState? EngineState(string partId, int moduleIndex)
    {
        var part = _parts.FirstOrDefault(p => p.PartId == partId);
        if (part is null)
            return null;
        foreach (var (module, configIndex) in part.Host.Modules)
        {
            if (configIndex != moduleIndex)
                continue;
            if (module is not ModuleEngines engine || module.GetType().Assembly == typeof(ModuleEngines).Assembly)
                return null;
            return EngineStateOf(engine);
        }
        return null;
    }

    /// <summary>Plan 2332 (N): the modules of the flight part <paramref name="partId"/> in config order (empty when the provider holds no such part); a test reads and sets a module's own fields.</summary>
    internal IReadOnlyList<PartModule> ModulesOf(string partId)
    {
        var part = _parts.FirstOrDefault(p => p.PartId == partId);
        return part is null ? Array.Empty<PartModule>() : part.Host.Modules.Select(m => m.Item1).ToList();
    }

    /// <summary>
    /// Plan 2332 (K): the engine state of the module <paramref name="moduleIndex"/> (its config index) of a part definition, read from a throwaway editor part
    /// after its modules started (<see cref="WithEditorPart"/>'s callback runs after UpdateModules), or null.
    /// </summary>
    public ExternalEngineState? EditorEngineState(PartDefinition definition, int moduleIndex)
    {
        ExternalEngineState? state = null;
        WithEditorPart(definition, null, host =>
        {
            foreach (var (module, configIndex) in host.Modules)
            {
                if (configIndex != moduleIndex)
                    continue;
                if (module is ModuleEngines engine && module.GetType().Assembly != typeof(ModuleEngines).Assembly)
                    state = EngineStateOf(engine);
                return;
            }
        });
        return state;
    }

    private static ExternalEngineState EngineStateOf(ModuleEngines engine)
    {
        var keys = new List<(double Time, double Isp)>();
        foreach (var key in engine.atmosphereCurve.Curve.keys)
            keys.Add((key.time, key.value));
        var propellants = new List<PropellantEntry>();
        foreach (var propellant in engine.propellants)
            propellants.Add(new PropellantEntry(propellant.name, propellant.ratio, propellant.ignoreForIsp));
        // Plan 2332 (L): the throttle lock and the shutdown rule are the module's own fields (the config's throttleLocked, allowShutdown).
        // Plan 2332 (N): the mod's ignition count (its own field, null when it has none or the count is below 0) and its status line.
        // Plan 2332 (N2): the solver mods leave `flameout` set on a throttle-locked engine from its ignition tick while it burns (slice N2); their thrust is
        // `finalThrust`, so an engine is flamed out only when its flag is set and it gives no thrust.
        return new ExternalEngineState(engine.maxThrust, engine.minThrust, keys, propellants, engine.EngineIgnited, engine.flameout && engine.finalThrust <= 0f, IgnitionsLeftOf(engine),
            engine.engineID, engine.engineType.ToString())
        {
            ThrottleLocked = engine.throttleLocked,
            AllowShutdown = engine.allowShutdown,
            Status = engine.status,
        };
    }

    /// <summary>Plan 2332 (N): the public instance field <c>ignitions</c> of a module type (the fuel mod's count), cached per type; null when there is none.</summary>
    private static readonly ConcurrentDictionary<Type, System.Reflection.FieldInfo?> IgnitionFields = new();

    /// <summary>
    /// Plan 2332 (N): the ignitions left of an engine module: its <c>ignitions</c> field when its type has one and the value is 0 or more; null when the type has no
    /// such field or the value is negative (the fuel mod's "unlimited" [P]).
    /// </summary>
    internal static int? IgnitionsLeftOf(ModuleEngines engine)
    {
        var field = IgnitionFields.GetOrAdd(engine.GetType(), static t =>
            t.GetField("ignitions", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) is { FieldType: var ft } f && ft == typeof(int) ? f : null);
        if (field is null)
            return null;
        var value = (int)field.GetValue(engine)!;
        return value < 0 ? null : value;
    }
}
