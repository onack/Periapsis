// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Contracts.Config;

/// <summary>
/// Plan 1399: the rows Mission Control and the tracker show for a configured contract: one <see cref="ContractParameter"/> per visible node of the parameter tree, indented by depth, with the node's <c>title</c>
/// or the default the wiki gives for its type (https://github.com/jrossignol/ContractConfigurator/wiki, e.g. <c>HasCrew-Parameter</c>: "Crew: At least 2 Kerbals", <c>ReturnHome-Parameter</c>: "Return home",
/// <c>NewVessel-Parameter</c>: "Launch a new vessel") [P]. A node that is <c>hidden</c>, the children of a <c>hideChildren</c> node, and a vessel group without a title of its own show no row.
/// </summary>
public static class ConfigRows
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Build(Contract contract, ConfigContractData data, ConfigContractType type, ConfigContractEvaluator evaluator, ConfigWorld world)
    {
        contract.Parameters.Clear();
        data.Rows.Clear();
        void Visit(ConfigContractNode node, int depth)
        {
            foreach (var child in node.Of(ConfigNodeKind.Parameter))
            {
                var hidden = Flag(evaluator, child, "hidden");
                var group = child.Type == "VesselParameterGroup";
                var title = TitleOf(evaluator, child);
                var show = !hidden && !(group && !child.Has("title"));
                if (show)
                {
                    var path = evaluator.PathOf(child);
                    var optional = Flag(evaluator, child, "optional");
                    var row = new ContractParameter
                    {
                        Id = contract.Parameters.Count + 1,
                        Kind = ParameterKind.Configured,
                        State = ParameterState.Incomplete,
                        TitleKey = ConfigContractMaker.Mark(new string(' ', depth * 2) + title + (optional ? " (optional)" : "")),
                        NodePath = path,
                    };
                    if (WaypointOf(evaluator, child) is { } wp)
                    {
                        // plan 1415: the place is on the row, so the map and the tracking station draw it like a survey waypoint (ContractArea)
                        row.Body = wp.Body;
                        row.Latitude = wp.Latitude;
                        row.Longitude = wp.Longitude;
                        row.RangeMetres = Num(evaluator, child, "horizontalDistance", Num(evaluator, child, "distance", 500.0));
                    }
                    contract.Parameters.Add(row);
                    data.Rows.Add(path);
                }
                if (!Flag(evaluator, child, "hideChildren"))
                    Visit(child, show ? depth + 1 : depth);
            }
        }
        Visit(type.Root, 0);
    }

    /// <summary>The waypoint a <c>VisitWaypoint</c> node stands for (its <c>index</c> into the contract's generated waypoints), or null.</summary>
    private static WaypointValue? WaypointOf(ConfigContractEvaluator evaluator, ConfigContractNode node)
    {
        if (node.Type != "VisitWaypoint")
            return null;
        var all = evaluator.AllWaypoints();
        var index = (int)Num(evaluator, node, "index", 0.0);
        return index >= 0 && index < all.Count ? all[index] : null;
    }

    private static bool Flag(ConfigContractEvaluator evaluator, ConfigContractNode node, string key) =>
        node.Entry(key) is { } entry && ExprValues.ToBool(evaluator.Evaluate(node, entry));

    private static string Str(ConfigContractEvaluator evaluator, ConfigContractNode node, string key) =>
        node.Entry(key) is { } entry && evaluator.Evaluate(node, entry) is { } v ? ExprValues.Text(v is List<object?> l ? string.Join(", ", l.Select(ExprValues.Text)) : v) : "";

    /// <summary>Plan 2355 slice C: a row title's text, a body shown by its shown name (<see cref="ExprValues.Display"/>); identity reads keep <see cref="Str"/>.</summary>
    private static string ShownStr(ConfigContractEvaluator evaluator, ConfigContractNode node, string key) =>
        node.Entry(key) is { } entry && evaluator.Evaluate(node, entry) is { } v ? ExprValues.Display(v, evaluator.World.BodyShownName) : "";

    private static double Num(ConfigContractEvaluator evaluator, ConfigContractNode node, string key, double fallback) =>
        node.Entry(key) is { } entry && evaluator.Evaluate(node, entry) is { } v ? ExprValues.ToDouble(v) : fallback;

    private static string Metres(double v) => v.ToString("N0", Inv) + " m";

    private static string Words(string s) => s.Replace('_', ' ').ToLowerInvariant();

    public static string TitleOf(ConfigContractEvaluator evaluator, ConfigContractNode n)
    {
        if (Str(evaluator, n, "title") is { Length: > 0 } given)
            return ConfigContractMaker.ResolveText(evaluator, n, given) is var shown && shown[0] == '=' ? shown[1..] : given;
        switch (n.Type)
        {
            case "All": return "Complete all of the following";
            case "Any": return "Complete any of the following";
            case "Sequence": return "Complete the following in order";
            case "VesselParameterGroup": return "Vessel";
            case "ReturnHome": return "Return home";
            case "VisitWaypoint": return "Location: " + (WaypointOf(evaluator, n)?.Name ?? "waypoint");
            case "ReachSpecificOrbit":
            {
                var all = evaluator.AllOrbits();
                var index = (int)Num(evaluator, n, "index", 0.0);
                if (index < 0 || index >= all.Count)
                    return "Reach the orbit";
                var o = all[index];
                return $"Reach the orbit around {o.Body}: apoapsis {Metres(o.Apoapsis)}, periapsis {Metres(o.Periapsis)}, inclination {o.Inclination.ToString("0.#", Inv)} degrees";
            }
            case "NewVessel": return "Launch a new vessel";
            case "Monolith": return "Investigate the monolith"; // the pack's own title [P, plan 1441]
            case "PlantFlag": return "Plant a flag";
            case "CollectScience": return "Collect science" + (Str(evaluator, n, "subject") is { Length: > 0 } sub ? ": " + sub : Str(evaluator, n, "experiment") is { Length: > 0 } exp ? ": " + exp : "");
            case "VesselDestroyed": return "Destroy the vessel";
            case "Docking": return "Dock with " + (Str(evaluator, n, "vessel") is { Length: > 0 } d ? d : "another vessel");
            case "Rendezvous": return "Rendezvous within " + Metres(Num(evaluator, n, "distance", 2000.0)) + (Str(evaluator, n, "vessel") is { Length: > 0 } r ? " of " + r : " of another vessel");
            case "Duration": return "Wait " + HudDuration(n.Entry("duration") is { } de ? ExprValues.ToDurationSeconds(evaluator.Evaluate(n, de)) : 0.0);
            case "VesselIsType": return "Vessel type: " + Str(evaluator, n, "vesselType");
            case "HasCrewCapacity": return "Crew capacity: at least " + Num(evaluator, n, "minCapacity", 0.0).ToString("0", Inv);
            case "HasResource": return "Resource: " + Str(evaluator, n, "resource") + " at least " + Num(evaluator, n, "minQuantity", 0.0).ToString("0.##", Inv);
            case "PartValidation": return "Parts: " + (Str(evaluator, n, "part") is { Length: > 0 } p ? p : Str(evaluator, n, "partModule")) + (n.Has("minCount") ? " (at least " + Num(evaluator, n, "minCount", 1.0).ToString("0", Inv) + ")" : "");
            case "HasAntenna":
                return "Antenna: " + (Str(evaluator, n, "antennaType") is { Length: > 0 } t ? Words(t) + " " : "") + "power at least " + Num(evaluator, n, "minAntennaPower", 0.0).ToString("N0", Inv);
            case "HasPassengers":
                return n.Has("kerbal") ? "Passengers: " + Str(evaluator, n, "kerbal") + " aboard" : "Passengers loaded" + (n.Has("count") ? ": " + Num(evaluator, n, "count", 0.0).ToString("0", Inv) : "");
            case "RecoverKerbal":
                return n.Has("kerbal") ? Str(evaluator, n, "kerbal") + ": Recovered" : "Recover the passengers";
            case "SCANsatCoverage":
                // the mod's own localisation: "<scan type> of <body>: <percent>%" (#cc.scansat.param.SCANsatCoverage) [C]
                return Str(evaluator, n, "scanType") + " of " + (ShownStr(evaluator, n, "targetBody") is { Length: > 0 } scanBody ? scanBody : "the target body") + ": " + Num(evaluator, n, "coverage", 0.0).ToString("0.#", Inv) + "%";
            case "HasCrew":
            {
                var min = Num(evaluator, n, "minCrew", 0.0);
                var max = Num(evaluator, n, "maxCrew", int.MaxValue);
                if (n.Has("kerbal"))
                    return "Crew: " + Str(evaluator, n, "kerbal") + " aboard";
                if (max <= 0.0)
                    return "Crew: Unmanned";
                if (max >= int.MaxValue)
                    return "Crew: At least " + min.ToString("0", Inv) + (min == 1.0 ? " Kerbal" : " Kerbals");
                if (min <= 0.0)
                    return "Crew: At most " + max.ToString("0", Inv) + " Kerbals";
                return min == max ? "Crew: Exactly " + min.ToString("0", Inv) + " Kerbals" : "Crew: Between " + min.ToString("0", Inv) + " and " + max.ToString("0", Inv) + " Kerbals";
            }
            case "ReachState":
            {
                var parts = new List<string>();
                var bodies = ShownStr(evaluator, n, "targetBody");
                parts.Add(bodies.Length > 0 ? bodies : "the target body");
                if (Str(evaluator, n, "situation") is { Length: > 0 } situation)
                    parts.Add(Words(situation));
                if (n.Has("minAltitude"))
                    parts.Add("above " + Metres(Num(evaluator, n, "minAltitude", 0.0)));
                if (n.Has("maxAltitude"))
                    parts.Add("below " + Metres(Num(evaluator, n, "maxAltitude", 0.0)));
                if (n.Has("minSpeed"))
                    parts.Add("faster than " + Num(evaluator, n, "minSpeed", 0.0).ToString("0.#", Inv) + " m/s");
                if (n.Has("maxSpeed"))
                    parts.Add("slower than " + Num(evaluator, n, "maxSpeed", 0.0).ToString("0.#", Inv) + " m/s");
                return "Reach: " + string.Join(", ", parts);
            }
            case "Orbit":
            {
                var parts = new List<string>();
                var body = ShownStr(evaluator, n, "targetBody");
                if (body.Length > 0)
                    parts.Add(body);
                foreach (var (key, label) in new[] { ("minAltitude", "altitude above"), ("maxAltitude", "altitude below"), ("minApA", "apoapsis above"), ("maxApA", "apoapsis below"), ("minPeA", "periapsis above"), ("maxPeA", "periapsis below") })
                    if (n.Has(key))
                        parts.Add(label + " " + Metres(Num(evaluator, n, key, 0.0)));
                if (n.Has("minInclination"))
                    parts.Add("inclination above " + Num(evaluator, n, "minInclination", 0.0).ToString("0.#", Inv) + " degrees");
                if (n.Has("minEccentricity"))
                    parts.Add("eccentricity above " + Num(evaluator, n, "minEccentricity", 0.0).ToString("0.###", Inv));
                return "Orbit: " + (parts.Count == 0 ? "any" : string.Join(", ", parts));
            }
        }
        return n.Name;
    }

    private static string HudDuration(double seconds)
    {
        if (seconds >= 21600.0 * 2)
            return (seconds / 21600.0).ToString("0.#", Inv) + " days";
        if (seconds >= 3600.0)
            return (seconds / 3600.0).ToString("0.#", Inv) + " hours";
        return seconds >= 60.0 ? (seconds / 60.0).ToString("0.#", Inv) + " minutes" : seconds.ToString("0.#", Inv) + " seconds";
    }
}
