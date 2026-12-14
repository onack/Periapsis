// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;

namespace Periapsis.Sim.Bodies;

/// <summary>
/// Plan 2353: the internal name to shown name map of a world's bodies (a planet pack's display names), for player-visible text only. Identity,
/// saves and lookups keep <see cref="BodyRecord.Name"/>. Empty for the stock system.
/// </summary>
public static class BodyShownNames
{
    /// <summary>The internal name → shown name of each body whose shown name differs from its internal name.</summary>
    public static Dictionary<string, string> Build(IEnumerable<BodyRecord> bodies)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var body in bodies)
        {
            if (body.Name is { Length: > 0 } name && body.ShownName is { Length: > 0 } shown && shown != name)
                names[name] = shown;
        }
        return names;
    }
}
