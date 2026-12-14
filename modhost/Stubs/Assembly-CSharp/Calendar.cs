// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 1615 (ADR-020): the calendar a mod reads to turn seconds into days and years (Near Future Electrical's core-life readout calls
// KSPUtil.dateTimeFormatter and reads Day, Hour and Year from it, modsigs). Names are loader literals.

/// <summary>The lengths of a day, an hour and a year, in seconds.</summary>
public interface IDateTimeFormatter
{
    int Minute { get; }
    int Hour { get; }
    int Day { get; }
    int Year { get; }

    // Plan 1642 (the alarm-clock mod): the formatter's printing members (names and signatures modsigs; layout ours, labelled [H]).
    string PrintDate(double time, bool includeTime, bool includeSeconds = false);
    string PrintDateNew(double time, bool includeTime);
    string PrintDateDelta(double time, bool includeTime, bool includeSeconds, bool useAbs);
    string PrintDateDeltaCompact(double time, bool includeTime, bool includeSeconds, bool useAbs);
    string PrintTime(double time, int valuesOfInterest, bool explicitPositive);
    string PrintTimeStampCompact(double time, bool days = false, bool years = false);

    /// <summary>The background-simulation mod's compact date (modsigs); the full date here [H].</summary>
    string PrintDateCompact(double time, bool includeTime, bool includeSeconds = false) => PrintDate(time, includeTime, includeSeconds);
}

/// <summary>
/// The home-world calendar [P]: a 6-hour day and a 426-day year (the mod's own source divides by these to show core life; the published modding
/// reference names the same defaults). Our sim has no other calendar setting yet.
/// </summary>
public sealed class PeriapsisDefaultCalendar : IDateTimeFormatter
{
    public int Minute => 60;
    public int Hour => 3600;
    public int Day => 6 * 3600;
    public int Year => 426 * 6 * 3600;

    private (long Y, long D, long H, long M, long S) Split(double time)
    {
        var t = (long)System.Math.Floor(System.Math.Abs(time));
        return (t / Year, t % Year / Day, t % Day / Hour, t % Hour / Minute, t % Minute);
    }

    /// <summary>"Year 1, Day 1 - 0h, 00m" style, counted from 1 [H].</summary>
    public string PrintDate(double time, bool includeTime, bool includeSeconds = false)
    {
        var (y, d, h, m, s) = Split(time);
        var text = $"Year {y + 1}, Day {d + 1}";
        if (includeTime)
            text += $" - {h}h, {m:00}m" + (includeSeconds ? $", {s:00}s" : "");
        return text;
    }

    public string PrintDateNew(double time, bool includeTime) => PrintDate(time, includeTime, true);

    public string PrintDateDelta(double time, bool includeTime, bool includeSeconds, bool useAbs)
    {
        var (y, d, h, m, s) = Split(time);
        var parts = new System.Collections.Generic.List<string>();
        if (y > 0)
            parts.Add(y + (y == 1 ? " year" : " years"));
        if (d > 0)
            parts.Add(d + (d == 1 ? " day" : " days"));
        if (includeTime)
        {
            parts.Add(h + (h == 1 ? " hour" : " hours"));
            parts.Add(m + (m == 1 ? " minute" : " minutes"));
            if (includeSeconds)
                parts.Add(s + (s == 1 ? " second" : " seconds"));
        }
        return (time < 0 && !useAbs ? "- " : "") + string.Join(", ", parts);
    }

    public string PrintDateDeltaCompact(double time, bool includeTime, bool includeSeconds, bool useAbs)
    {
        var (y, d, h, m, s) = Split(time);
        var text = (y > 0 ? y + "y, " : "") + (y > 0 || d > 0 ? d + "d" : "");
        if (includeTime)
            text += (text.Length > 0 ? ", " : "") + $"{h}h, {m}m" + (includeSeconds ? $", {s}s" : "");
        return (time < 0 && !useAbs ? "- " : "") + text;
    }

    public string PrintTime(double time, int valuesOfInterest, bool explicitPositive)
    {
        var (y, d, h, m, s) = Split(time);
        var all = new[] { (y, "y"), (d, "d"), (h, "h"), (m, "m"), (s, "s") };
        var first = System.Array.FindIndex(all, v => v.Item1 != 0);
        if (first < 0)
            first = all.Length - 1;
        var parts = new System.Collections.Generic.List<string>();
        for (var i = first; i < all.Length && parts.Count < System.Math.Max(1, valuesOfInterest); i++)
            parts.Add(all[i].Item1 + all[i].Item2);
        return (time < 0 ? "- " : explicitPositive ? "+ " : "") + string.Join(" ", parts);
    }

    public string PrintTimeStampCompact(double time, bool days = false, bool years = false)
    {
        var (y, d, h, m, s) = Split(time);
        return (years ? y + "y, " : "") + (days ? d + "d, " : "") + $"{h:00}:{m:00}:{s:00}";
    }
}

/// <summary>Utility statics a mod reads.</summary>
public static partial class KSPUtil
{
    /// <summary>Plan 1865 (ROUtils reads it when it loads its resource units): the display unit system's index, 0 for the metric set [H: the stock
    /// value is the player's choice, which the host does not offer].</summary>
    public static int unitIndex;

    /// <summary>Plan 1865 (ROUtils scales a value by its prefix): the multipliers of the SI prefixes, none first, then the larger and the smaller ones [H:
    /// the stock table's order is what ROUtils indexes; this is the usual order, and a wrong one shows as a wrong unit, not an exception].</summary>
    public static double[] prefixMults = { 1.0, 1e3, 1e6, 1e9, 1e12, 1e-3, 1e-6, 1e-9 };

    /// <summary>Plan 1865: the short symbols of <see cref="prefixMults"/>, in the same order (ROUtils labels a unit with them) [H: as above].</summary>
    public static string[] shortSIprefixes = { "", "k", "M", "G", "T", "m", "µ", "n" };

    public static IDateTimeFormatter dateTimeFormatter { get; set; } = new PeriapsisDefaultCalendar();

    /// <summary>Plan 1620: the install's root folder, ending with a separator [P] (mods join "GameData/..." to it); empty without a host.</summary>
    public static string ApplicationRootPath => Periapsis.ModHost.Native.Game.ModWriteOverlay.ModsRootOr(Periapsis.ModHost.Native.Game.GameHooks.InstallRoot) ?? ""; // plan 1912: the mods' root (the overlay for the protected corpus)

    /// <summary>Plan 1633: four numbers as a rotation (ReStock), as <c>ConfigNode.ParseQuaternion</c> reads them [P].</summary>
    public static UnityEngine.Quaternion ParseQuaternion(string s) => ConfigNode.ParseQuaternion(s);

    /// <summary>Plan 1634 (Contract Configurator): a rotation as text, as <c>ConfigNode.WriteQuaternion</c> writes it [P].</summary>
    public static string WriteQuaternion(UnityEngine.Quaternion q) => ConfigNode.WriteQuaternion(q);

    /// <summary>
    /// Plan 1634 (MechJebRPM): a duration as "[T+ / T- ]d hh:mm:ss" on the home calendar, days only when there are any. The exact layout is [H]: only
    /// the method is bound; the text is for a display.
    /// </summary>
    public static string PrintTimeCompact(double seconds, bool explicitPositive)
    {
        var sign = seconds < 0 ? "-" : explicitPositive ? "+" : "";
        var s = (long)System.Math.Floor(System.Math.Abs(seconds));
        var c = dateTimeFormatter;
        var days = s / c.Day;
        s -= days * c.Day;
        var h = s / c.Hour;
        s -= h * c.Hour;
        var m = s / c.Minute;
        s -= m * c.Minute;
        return sign + (days > 0 ? days.ToString(System.Globalization.CultureInfo.InvariantCulture) + "d " : "") + $"{h:00}:{m:00}:{s:00}";
    }

    /// <summary>Plan 1634 (Contract Configurator): a number with an SI prefix and a unit, to <paramref name="sigFigs"/> significant figures [P: the
    /// usual engineering form; the original's exact spacing is [H]].</summary>
    public static string PrintSI(double amount, string unitName, int sigFigs = 3, bool longPrefix = false)
    {
        string[] shortP = { "y", "z", "a", "f", "p", "n", "μ", "m", "", "k", "M", "G", "T", "P", "E", "Z", "Y" };
        string[] longP = { "yocto", "zepto", "atto", "femto", "pico", "nano", "micro", "milli", "", "kilo", "mega", "giga", "tera", "peta", "exa", "zetta", "yotta" };
        if (amount == 0 || double.IsNaN(amount) || double.IsInfinity(amount))
            return amount.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + unitName;
        var exp = (int)System.Math.Floor(System.Math.Log10(System.Math.Abs(amount)) / 3);
        exp = System.Math.Clamp(exp, -8, 8);
        var scaled = amount / System.Math.Pow(1000, exp);
        var digits = System.Math.Max(0, sigFigs - 1 - (int)System.Math.Floor(System.Math.Log10(System.Math.Abs(scaled))));
        return scaled.ToString("F" + digits, System.Globalization.CultureInfo.InvariantCulture) + " " + (longPrefix ? longP[exp + 8] : shortP[exp + 8]) + unitName;
    }
}
