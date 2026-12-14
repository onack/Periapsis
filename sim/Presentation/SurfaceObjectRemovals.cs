// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 2332 (slice O): the placed surface objects a planet pack's template removes. A body's <c>removePQSMods</c> tokens (kept on
/// <see cref="BodyRecord.RemovedSurfaceObjects"/>) name stock objects the pack does not want on the body: they are not drawn, not levelled, not
/// anomalies and not offered as launch sites. Token forms (docs/17 §2–§4): <c>PQSCity[Name]</c> removes the static record <c>Name</c>,
/// <c>PQSCity2[Name]</c> the geodetic one, a bare <c>PQSCity</c> or <c>PQSCity2</c> every record of that family on the body, <c>*</c> all of them.
/// </summary>
public static class SurfaceObjectRemovals
{
    /// <summary>The token that removes every surface object on the body (<c>removeAllPQSMods = true</c>).</summary>
    public const string RemoveAllToken = "*";

    /// <summary>True when the body's removals take out this record.</summary>
    /// <param name="record">The surface object.</param>
    /// <param name="body">The body the record hangs under (the record's <see cref="SurfaceObjectRecord.BodyId"/>); null removes nothing.</param>
    public static bool IsRemoved(SurfaceObjectRecord record, BodyRecord? body) =>
        body?.RemovedSurfaceObjects is { Count: > 0 } tokens && Matches(record, tokens);

    /// <summary>
    /// The records that survive the bodies' removals, in their order. Returns <paramref name="records"/> itself when no body removes anything, so a stock
    /// run allocates nothing.
    /// </summary>
    public static IReadOnlyList<SurfaceObjectRecord> Apply(IReadOnlyList<SurfaceObjectRecord> records, IEnumerable<BodyRecord> bodies)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(bodies);
        var byBody = new Dictionary<int, IReadOnlyList<string>>();
        foreach (var body in bodies)
        {
            if (body.RemovedSurfaceObjects is { Count: > 0 } tokens)
                byBody[body.Id] = tokens;
        }
        if (byBody.Count == 0)
            return records;

        var kept = new List<SurfaceObjectRecord>(records.Count);
        foreach (var record in records)
        {
            if (!byBody.TryGetValue(record.BodyId, out var tokens) || !Matches(record, tokens))
                kept.Add(record);
        }
        return kept;
    }

    private static bool Matches(SurfaceObjectRecord record, IReadOnlyList<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (token == RemoveAllToken)
                return true;
            var family = record.IsStaticObject ? "PQSCity" : "PQSCity2";
            if (token == family)
                return true;
            // Exact type and name, as the token gives them: "PQSCity[Name]" is the static family's "Name", "PQSCity2[Name]" the geodetic one's.
            if (token.StartsWith(family + "[", StringComparison.Ordinal) && token.EndsWith(']')
                && token.Substring(family.Length + 1, token.Length - family.Length - 2) is var name
                && string.Equals(name, record.Name, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
