// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;

namespace Periapsis.Sim.Contracts.Config.Expressions;

/// <summary>
/// Plan 1396: how values of the expression language are told apart, compared, turned to text and converted to a declared type (<c>DATA</c> <c>type = CelestialBody</c>, <c>List&lt;Vessel&gt;</c>, ...).
/// Numbers are <see cref="double"/> everywhere (the original keeps ints and floats apart [P]; a declared <c>int</c> rounds on conversion). A bare word is resolved by what it meets: an enumeration, body, part or text.
/// </summary>
public static class ExprValues
{
    /// <summary>The enumeration types the packs name in a <c>type =</c> line or compare against, and their members (the wiki lists none; these are the ones the 102 contracts use [P]).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Enums = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["Prestige"] = new[] { "Trivial", "Significant", "Exceptional" },
        ["VesselType"] = new[] { "Debris", "SpaceObject", "Unknown", "Probe", "Relay", "Rover", "Lander", "Ship", "Plane", "Station", "Base", "EVA", "Flag", "DeployedScienceController", "DeployedSciencePart", "DroppedPart", "DeployedGroundPart" },
        ["Gender"] = new[] { "Male", "Female" },
        ["KerbalType"] = new[] { "Crew", "Applicant", "Tourist", "Unowned" },
        ["ExperimentSituations"] = new[] { "SrfLanded", "SrfSplashed", "FlyingLow", "FlyingHigh", "InSpaceLow", "InSpaceHigh" },
        ["ScienceRecoveryMethod"] = new[] { "None", "Recover", "Transmit", "RecoverOrTransmit", "Ideal" },
        ["PartCategories"] = new[] { "Pods", "Propulsion", "Control", "Structural", "Aero", "Utility", "Science", "Coupling", "Payload", "Ground", "Thermal", "Electrical", "Communication", "Cargo", "Robotics" },
        ["ProgressItem"] = new[] { "REACHED", "ORBITED", "LANDED", "ESCAPED", "RETURNED_FROM" },
    };

    /// <summary>The type names a <c>DATA</c> node may declare, with the element type of a list (<c>List&lt;T&gt;</c> reads as <c>T</c>). Unknown ones are what the validator lists.</summary>
    public static readonly IReadOnlySet<string> ScalarTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "CelestialBody", "bool", "Boolean", "int", "Int32", "uint", "long", "ulong", "float", "Single", "double", "Double", "string", "String", "Vessel", "AvailablePart", "Location", "Biome", "Kerbal", "ScienceSubject",
        "ScienceExperiment", "Waypoint", "Duration", "Orbit", "VesselIdentifier", "Agent", "Resource", "Tech", "ExperienceTrait", "LaunchSite", "PQSCity", "ExperimentSituations", "ScienceRecoveryMethod",
        "Prestige", "VesselType", "Gender", "KerbalType", "PartCategories",
    };

    /// <summary>The element type of <c>List&lt;T&gt;</c>, or null when <paramref name="type"/> is not a list type.</summary>
    public static string? ListElementType(string type)
    {
        type = type.Trim();
        return type.StartsWith("List<", StringComparison.Ordinal) && type.EndsWith('>') ? type[5..^1].Trim() : null;
    }

    /// <summary>True when the declared type is one the evaluator can convert to.</summary>
    public static bool IsKnownType(string type)
    {
        var element = ListElementType(type) ?? type.Trim();
        return ScalarTypes.Contains(element);
    }

    /// <summary>[P] The original's methods answer the default of their return type on a null receiver (false, 0), so a null reads as false and as 0 in conditions and sums.</summary>
    public static double ToDouble(object? v) => v switch
    {
        null => 0.0,
        double d => d,
        int i => i,
        DurationValue t => t.Seconds,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        BareWord w when double.TryParse(w.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => throw new ExprException($"'{Describe(v)}' is not a number"),
    };

    /// <summary>Seconds in a calendar day (6-hour days; a year is 426 days), the game's calendar.</summary>
    public const double DefaultDaySeconds = 21600.0;

    /// <summary>
    /// Plan 1676: a contract pack's <c>Duration</c> value in seconds. A <see cref="DurationValue"/> is already seconds; a plain number is
    /// <b>days</b> (SCANsat's <c>deadline = Random(300, 500) * ...</c> is days, as <c>minExpiry</c>/<c>maxExpiry</c> are); text is either a
    /// number (days) or unit terms such as <c>1y 2d 3h 4m 5s</c>. [P: the pack values only make sense as days]
    /// </summary>
    public static double ToDurationSeconds(object? v, double daySeconds = DefaultDaySeconds) => v switch
    {
        null => 0.0,
        DurationValue t => t.Seconds,
        List<object?> l => ToDurationSeconds(l.FirstOrDefault(), daySeconds),
        string s => ParseDurationText(s, daySeconds),
        BareWord w => ParseDurationText(w.Text, daySeconds),
        _ => ToDouble(v) * daySeconds,
    };

    /// <summary>Text of a duration: a number (days) or terms <c>&lt;n&gt;y|d|h|m|s</c> separated by spaces or commas.</summary>
    public static double ParseDurationText(string text, double daySeconds = DefaultDaySeconds)
    {
        var s = text.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var days))
            return days * daySeconds;
        var total = 0.0;
        foreach (var term in s.Split(new[] { ' ', ',', '\t' }, System.StringSplitOptions.RemoveEmptyEntries))
        {
            var unit = char.ToLowerInvariant(term[term.Length - 1]);
            var scale = unit switch { 's' => 1.0, 'm' => 60.0, 'h' => 3600.0, 'd' => daySeconds, 'y' => 426 * daySeconds, _ => double.NaN };
            if (double.IsNaN(scale) || !double.TryParse(term.AsSpan(0, term.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                throw new ExprException($"'{text}' is not a duration");
            total += n * scale;
        }
        return total;
    }

    public static bool ToBool(object? v) => v switch
    {
        null => false,
        bool b => b,
        string s when bool.TryParse(s, out var b) => b,
        BareWord w when bool.TryParse(w.Text, out var b) => b,
        _ => throw new ExprException($"'{Describe(v)}' is not true or false"),
    };

    public static List<object?> ToList(object? v) => v switch
    {
        null => new List<object?>(),
        List<object?> l => l,
        IEnumerable<object?> e when v is not string => e.ToList(),
        _ => throw new ExprException($"'{Describe(v)}' is not a list"),
    };

    public static ContractBodyInfo? ToBody(object? v, ConfigWorld world) => v switch
    {
        null => null,
        ContractBodyInfo b => b,
        string s => world.Body(s),
        BareWord w => world.Body(w.Text),
        _ => throw new ExprException($"'{Describe(v)}' is not a body"),
    };

    /// <summary>
    /// Plan 2355 slice C: a value as prose. A body shows its shown name (<paramref name="shown"/>, null or no answer: its internal name); a list joins its items; anything else is <see cref="Text"/>.
    /// Identity reads (keys, references) use <see cref="Text"/>.
    /// </summary>
    public static string Display(object? v, Func<string, string?>? shown) => v switch
    {
        ContractBodyInfo b => shown?.Invoke(b.Name) is { Length: > 0 } name ? name : b.Name,
        // A body named by its text (a config's targetBody = Kerbin, read as a string) shows the same way.
        string s => shown?.Invoke(s) is { Length: > 0 } named ? named : s,
        BareWord w => shown?.Invoke(w.Text) is { Length: > 0 } bare ? bare : w.Text,
        List<object?> items => string.Join(", ", items.Select(i => Display(i, shown))),
        _ => Text(v),
    };

    /// <summary>A value as text: what <c>Print()</c> and an embedded <c>@x</c> show.</summary>
    public static string Text(object? v) => v switch
    {
        null => "",
        string s => s,
        double d => d.ToString("0.######", CultureInfo.InvariantCulture),
        bool b => b ? "True" : "False",
        ContractBodyInfo b => b.Name,
        VesselObservation vessel => vessel.Name,
        KerbalValue k => k.Name,
        PartValue p => p.Title,
        EnumValue e => e.Name,
        BareWord w => w.Text,
        ExperimentValue x => x.Title,
        BiomeValue b => b.DisplayName,
        LocationValue l => $"{l.Latitude.ToString("0.###", CultureInfo.InvariantCulture)}, {l.Longitude.ToString("0.###", CultureInfo.InvariantCulture)}",
        WaypointValue w => w.Name,
        ResearchSubjectOption s => s.SubjectId,
        DurationValue t => t.Seconds.ToString("0.######", CultureInfo.InvariantCulture),
        System.Collections.IEnumerable list => string.Join(", ", list.Cast<object?>().Select(Text)),
        _ => v.ToString() ?? "",
    };

    public static string Describe(object? v) => v switch
    {
        null => "null",
        List<object?> => "a list",
        _ => v.GetType().Name + " " + Text(v),
    };

    /// <summary>Equality as the packs use it: numbers by tolerance, a bare word against what is on the other side, names for bodies, parts and enumerations.</summary>
    public static bool Equal(object? a, object? b)
    {
        if (a is null || b is null)
            return a is null && b is null;
        if (a is BareWord && b is not BareWord)
            return Equal(b, a);
        if (a is double x && b is double y)
            return System.Math.Abs(x - y) < 1e-9;
        if (a is bool p && b is bool q)
            return p == q;
        var an = NameOf(a);
        var bn = NameOf(b);
        if (an is not null && bn is not null)
            return string.Equals(an, bn, a is BareWord or EnumValue || b is BareWord or EnumValue ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        return a.Equals(b);
    }

    /// <summary>The name a value compares by, or null when it is a plain object.</summary>
    private static string? NameOf(object v) => v switch
    {
        string s => s,
        BareWord w => w.Text,
        EnumValue e => e.Name,
        ContractBodyInfo b => b.Name,
        PartValue p => p.Name,
        KerbalValue k => k.Name,
        VesselObservation vessel => vessel.Key,
        ExperimentValue e => e.Id,
        BiomeValue bi => bi.Name,
        _ => null,
    };

    /// <summary>Converts <paramref name="v"/> to the declared <paramref name="type"/> (<c>CelestialBody</c>, <c>int</c>, <c>List&lt;Vessel&gt;</c>, ...). Throws when it cannot.</summary>
    public static object? Convert(string type, object? v, ConfigWorld world)
    {
        type = type.Trim();
        var element = ListElementType(type);
        if (element is not null)
        {
            if (v is string or BareWord)
                throw new ExprException($"'{Describe(v)}' is not a list of {element}");
            return ToList(v).Select(x => Convert(element, x, world)).ToList();
        }
        if (v is null)
            return null;
        switch (type)
        {
            case "bool":
            case "Boolean":
                return ToBool(v);
            case "int":
            case "Int32":
            case "uint":
            case "long":
            case "ulong":
                return System.Math.Round(ToDouble(v));
            case "float":
            case "Single":
            case "double":
            case "Double":
                return ToDouble(v);
            case "string":
            case "String":
                return Text(v);
            case "Duration":
                return v is DurationValue ? v : new DurationValue(ToDurationSeconds(v, world.DaySeconds)); // plan 1676: a plain number is days
            case "CelestialBody":
            {
                var body = ToBody(v, world);
                return body ?? throw new ExprException($"no body called '{Text(v)}'");
            }
            case "AvailablePart":
                return v is PartValue ? v : v is string or BareWord ? world.Parts.FirstOrDefault(p => string.Equals(p.Name, Text(v), StringComparison.Ordinal)) ?? throw new ExprException($"no part called '{Text(v)}'") : throw new ExprException($"'{Describe(v)}' is not a part");
            case "Vessel":
                return v is VesselObservation ? v
                    : v is string or BareWord ? world.DefinedVessel?.Invoke(Text(v)) // a name a VesselParameterGroup defined
                    : throw new ExprException($"'{Describe(v)}' is not a vessel");
            case "Kerbal":
                return v is KerbalValue ? v : throw new ExprException($"'{Describe(v)}' is not a kerbal");
            case "Location":
                return v is LocationValue ? v : throw new ExprException($"'{Describe(v)}' is not a location");
            case "Biome":
                return v is BiomeValue ? v : throw new ExprException($"'{Describe(v)}' is not a biome");
            case "ScienceSubject":
                return v is ResearchSubjectOption ? v : throw new ExprException($"'{Describe(v)}' is not a science subject");
            case "ScienceExperiment":
                return v is ExperimentValue ? v : v is string or BareWord ? world.Experiments.FirstOrDefault(e => e.Id == Text(v)) ?? throw new ExprException($"no experiment '{Text(v)}'") : throw new ExprException($"'{Describe(v)}' is not an experiment");
            case "Waypoint":
                return v is WaypointValue ? v : throw new ExprException($"'{Describe(v)}' is not a waypoint");
            case "Orbit":
                return v is OrbitValue ? v : throw new ExprException($"'{Describe(v)}' is not an orbit");
            default:
                if (Enums.ContainsKey(type))
                    return v is EnumValue e && e.Type == type ? v : new EnumValue(type, Text(v));
                // VesselIdentifier, Agent, Resource, Tech, ExperienceTrait, LaunchSite, PQSCity: kept as text until a follow-up gives them a model
                return v is BareWord w ? w.Text : v;
        }
    }
}
