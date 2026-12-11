// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Science;

/// <summary>
/// One body's science block: the multiplier of each situation and the two altitude thresholds (plan 404, <c>docs/33</c> section 3).
/// The seven multipliers are stored in the order below; which stored slot is which situation is <c>[P]</c> (position and
/// monotone shape, not a label in the data). The two thresholds follow them directly.
/// </summary>
/// <param name="BodyName">The body's name as <see cref="CelestialBodyReader"/> reports it.</param>
/// <param name="Landed">Slot 1.</param>
/// <param name="Splashed">Slot 2.</param>
/// <param name="FlyingLow">Slot 3.</param>
/// <param name="FlyingHigh">Slot 4.</param>
/// <param name="InSpaceLow">Slot 5.</param>
/// <param name="InSpaceHigh">Slot 6.</param>
/// <param name="Recovery">Slot 7 (equals slot 6 on 15 of 17 bodies).</param>
/// <param name="FlyingAltitudeThreshold">Metres above sea level: the flying low / flying high boundary (18,000 on 13 of 17 bodies; unused where there is no atmosphere).</param>
/// <param name="SpaceAltitudeThreshold">Metres above sea level: the in space low / in space high boundary.</param>
public sealed record BodyScienceValues(
    string BodyName,
    double Landed,
    double Splashed,
    double FlyingLow,
    double FlyingHigh,
    double InSpaceLow,
    double InSpaceHigh,
    double Recovery,
    double FlyingAltitudeThreshold,
    double SpaceAltitudeThreshold)
{
    /// <summary>The multiplier for one situation bit; 0 for anything else.</summary>
    public double MultiplierFor(ScienceSituationMask situation) => situation switch
    {
        ScienceSituationMask.SurfaceLanded => Landed,
        ScienceSituationMask.SurfaceSplashed => Splashed,
        ScienceSituationMask.FlyingLow => FlyingLow,
        ScienceSituationMask.FlyingHigh => FlyingHigh,
        ScienceSituationMask.InSpaceLow => InSpaceLow,
        ScienceSituationMask.InSpaceHigh => InSpaceHigh,
        _ => 0.0,
    };
}

/// <summary>
/// Reads each body's science block from its <c>CelestialBody</c> object in <c>sharedassets9.assets</c> (plan 404,
/// <c>docs/33</c> section 3). The block is not at a fixed offset (curve arrays shift it in the six larger objects), so the reader
/// matches a shape: seven <c>float32</c> in (0, 100] at a 4-byte aligned offset, then a <c>float32</c> in [1000, 1e7] (the flying
/// threshold), a <c>float32</c> in [1000, 1e10] (the space threshold) and an <c>int32</c> 0. Over the install that shape
/// matches exactly once in each of the 17 body objects; a body with no match or more than one is left out.
/// </summary>
public static class BodyScienceReader
{
    /// <summary>The file holding the body objects, relative to the install's <c>KSP_x64_Data</c> folder.</summary>
    public const string AssetsFile = "sharedassets9.assets";

    /// <summary>Reads the file under an install's <c>KSP_x64_Data</c> folder.</summary>
    public static IReadOnlyDictionary<string, BodyScienceValues> ReadFromDataDirectory(string kspDataDirectory)
    {
        Guard.ThrowIfNull(kspDataDirectory);
        var path = Path.Combine(kspDataDirectory, AssetsFile);
        return File.Exists(path)
            ? Read(SerializedFile.OpenClasses(path, SerializedFile.BodyObjectClasses))
            : new Dictionary<string, BodyScienceValues>(StringComparer.Ordinal);
    }

    /// <summary>Reads every body's block; key: the body name.</summary>
    public static IReadOnlyDictionary<string, BodyScienceValues> Read(SerializedFile sf)
    {
        Guard.ThrowIfNull(sf);
        var result = new Dictionary<string, BodyScienceValues>(StringComparer.Ordinal);
        var b = sf.RawBytes;
        foreach (var body in CelestialBodyReader.EnumerateBodyObjects(sf))
        {
            var start = body.CustomDataStart;
            var length = (int)(body.ObjectEnd - start);
            BodyScienceValues? found = null;
            var matches = 0;
            for (var o = 28; o + 40 <= length; o += 4)
            {
                if (TryMatch(b, start + o, body.Name) is { } values)
                {
                    found = values;
                    matches++;
                }
            }
            if (matches == 1)
                result[body.Name] = found!;
        }
        return result;
    }

    private static BodyScienceValues? TryMatch(byte[] b, int at, string name)
    {
        Span<double> m = stackalloc double[7];
        for (var k = 0; k < 7; k++)
        {
            var f = BitConverter.ToSingle(b, at + 4 * k);
            if (!(f > 0f && f <= 100f))
                return null;
            m[k] = Widen(f);
        }
        var t1 = BitConverter.ToSingle(b, at + 28);
        var t2 = BitConverter.ToSingle(b, at + 32);
        if (!(t1 >= 1000f && t1 <= 1e7f) || !(t2 >= 1000f && t2 <= 1e10f))
            return null;
        if (BitConverter.ToInt32(b, at + 36) != 0)
            return null;
        return new BodyScienceValues(name, m[0], m[1], m[2], m[3], m[4], m[5], m[6], Widen(t1), Widen(t2));
    }

    /// <summary>A stored <c>float32</c> as the double of its shortest decimal form (0.3f is 0.3, not 0.30000001192...): the values were authored as short decimals.</summary>
    private static double Widen(float f) => double.Parse(f.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
