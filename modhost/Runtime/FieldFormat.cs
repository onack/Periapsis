// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;

namespace Periapsis.ModHost.Native;

/// <summary>
/// A module field's value as text with its <c>guiFormat</c>. The game's part window also takes <c>S</c> formats (<c>S4</c>: the value with an SI prefix and
/// that many significant digits; Procedural Fairings' fields use them), which .NET's number formatting rejects with a <see cref="System.FormatException"/>
/// that ended the whole part description. A format neither knows is shown as the plain value.
/// </summary>
public static class FieldFormat
{
    private static readonly (double Scale, string Prefix)[] Prefixes =
    {
        (1e9, "G"), (1e6, "M"), (1e3, "k"), (1, ""), (1e-3, "m"), (1e-6, "μ"),
    };

    public static string Text(System.IFormattable value, string? format)
    {
        if (string.IsNullOrEmpty(format))
            return value.ToString(null, CultureInfo.InvariantCulture);
        if (format[0] is 'S' or 's' && (format.Length == 1 || int.TryParse(format.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out _)) && IsNumber(value))
            return Si(System.Convert.ToDouble(value, CultureInfo.InvariantCulture), format.Length == 1 ? 3 : int.Parse(format.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture));
        try
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (System.FormatException)
        {
            return value.ToString(null, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The value with the SI prefix that puts it between 1 and 1000, to <paramref name="digits"/> significant digits (zero is "0").</summary>
    public static string Si(double value, int digits)
    {
        if (!double.IsFinite(value))
            return value.ToString(CultureInfo.InvariantCulture);
        if (System.Math.Abs(value) < 1e-12)
            return "0 ";
        digits = System.Math.Clamp(digits, 1, 15);
        var magnitude = System.Math.Abs(value);
        var (scale, prefix) = Prefixes[^1];
        foreach (var p in Prefixes)
            if (magnitude >= p.Scale)
            {
                (scale, prefix) = p;
                break;
            }
        var scaled = value / scale;
        var whole = (int)System.Math.Floor(System.Math.Log10(System.Math.Abs(scaled))) + 1;
        var decimals = System.Math.Max(0, digits - whole);
        return scaled.ToString("F" + decimals, CultureInfo.InvariantCulture) + " " + prefix;
    }

    private static bool IsNumber(object value) => value is float or double or int or long or short or decimal or uint or ulong or ushort or byte or sbyte;
}
