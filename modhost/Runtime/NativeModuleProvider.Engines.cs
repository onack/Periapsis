// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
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
        return new ExternalEngineState(engine.maxThrust, engine.minThrust, keys, propellants, engine.EngineIgnited, engine.flameout, null,
            engine.engineID, engine.engineType.ToString())
        {
            ThrottleLocked = engine.throttleLocked,
            AllowShutdown = engine.allowShutdown,
        };
    }
}
