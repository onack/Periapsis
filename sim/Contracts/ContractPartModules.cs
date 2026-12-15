// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Contracts;

/// <summary>
/// Plan 2363 (E): the contract world's <c>partModuleType</c> check, as a pure function of the parts and the unlock test. The session passes its catalogue and
/// the unlock test (not hidden, and unlocked); a test passes its own parts and a fake provider's engines.
/// </summary>
public static class ContractPartModules
{
    /// <summary>
    /// True when some part passing <paramref name="unlocked"/> carries a module of <paramref name="type"/>. <c>Engine</c> is read as the definition reader
    /// reads an engine (<see cref="DemoEngineModule.TryParseDefinitionEngine"/>: a stock engine, or a DLL engine the provider supplies, with a vacuum Isp).
    /// Any other type is false, as it was before this check was made a function (no other type is read).
    /// </summary>
    public static bool AnyUnlockedWithModuleType(IEnumerable<PartDefinition> parts, Func<PartDefinition, bool> unlocked, string type)
    {
        if (!string.Equals(type, "Engine", StringComparison.Ordinal))
            return false;
        foreach (var part in parts)
        {
            if (unlocked(part) && DemoEngineModule.TryParseDefinitionEngine(part, false, out var engine) && engine is not null && engine.VacuumIspSeconds > 0)
                return true;
        }
        return false;
    }
}
