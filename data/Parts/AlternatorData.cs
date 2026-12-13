// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Periapsis.Data.Config;

namespace Periapsis.Data.Parts;

/// <summary>
/// EC generation data read from <c>ModuleAlternator</c> (docs/22 §4). 25 parts, 26 instances.
/// An alternator produces EC while its parent engine burns; the rate scales with thrust fraction [H].
/// </summary>
public static class AlternatorData
{
    public const string ModuleNodeName = "MODULE";
    public const string ModuleName = "ModuleAlternator";
    public const string ResourceNodeName = "RESOURCE";
    public const string KeyResourceName = "name";
    public const string KeyRate = "rate";

    /// <summary>
    /// Build-by-part-name join. Parts with no qualifying alternator are absent.
    /// </summary>
    public static IReadOnlyDictionary<string, AlternatorEntry> BuildByPartName(
        IReadOnlyList<PartDefinition> parts)
    {
        Guard.ThrowIfNull(parts);

        var dict = new Dictionary<string, AlternatorEntry>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            if (TryReadPart(part, out var entry))
                dict[part.JoinKey] = entry;
        }
        return dict;
    }

    internal static bool TryReadPart(
        PartDefinition part,
        out AlternatorEntry entry)
    {
        entry = default;

        double ecRate = 0;
        bool found = false;

        foreach (var node in part.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, ModuleNodeName, StringComparison.Ordinal))
                continue;

            var names = node.GetValues("name");
            if (names.Count == 0
                || !string.Equals(names[0], ModuleName, StringComparison.Ordinal))
                continue;

            found = true;

            foreach (var child in node.Nodes)
            {
                if (!string.Equals(child.Name, ResourceNodeName, StringComparison.Ordinal))
                    continue;

                var resNames = child.GetValues(KeyResourceName);
                if (resNames.Count == 0
                    || !string.Equals(resNames[0], "ElectricCharge", StringComparison.Ordinal))
                    continue;

                var rateVals = child.GetValues(KeyRate);
                if (rateVals.Count > 0
                    && double.TryParse(rateVals[0],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var r))
                    ecRate += r;
            }
        }

        // A negative rate is a draw while the engine burns (the nuclear thermal pack's reactors: a generator makes charge all the time and
        // the alternator takes it back at full thrust); only a zero sum is no alternator.
        if (!found || Math.Abs(ecRate) < 1e-12)
            return false;

        entry = new AlternatorEntry(ecRate);
        return true;
    }
}

/// <summary>
/// Per-part alternator EC generation specification.
/// </summary>
public readonly record struct AlternatorEntry(
    /// <summary>EC generated per second at full thrust (EC/sec); negative when the alternator draws charge while its engine burns.</summary>
    double EcRatePerSecond);
