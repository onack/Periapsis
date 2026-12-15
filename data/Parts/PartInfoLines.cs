// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Data.Parts;

/// <summary>One line of a part's info: a label and its value (an empty label makes a plain note that spans the row).</summary>
public sealed record PartInfoRow(string Label, string Value);

/// <summary>Plan 1471: a part's info as the hover card draws it: the title, where the part comes from, and the rows in order.</summary>
public sealed record PartInfoCard(string Title, string? Origin, IReadOnlyList<PartInfoRow> Rows, string? Description = null);

/// <summary>
/// Plan 554: the info lines a catalogue tile shows on hover, read from the part's config alone (the editor has no
/// flight session to ask). Values are the config's own, in the units the original shows: tonnes, kelvin, m/s, kN, s.
/// Plan 1471: the same facts as label and value rows (<see cref="Card"/>) for the hover card, labels in the interface language.
/// </summary>
public static class PartInfoLines
{
    private static string T(string key) => Txt.Get(key);

    /// <summary>Fallback for a part with no <c>skinMaxTemp</c> key is to print no skin line [H]; the key is not defaulted here.</summary>
    public static IReadOnlyList<string> For(PartDefinition part, string title, string? costText = null)
    {
        var card = Card(part, title, costText);
        var lines = new List<string> { card.Title };
        foreach (var row in card.Rows)
            lines.Add(row.Label.Length == 0 ? row.Value : row.Label + " " + row.Value);
        return lines;
    }

    /// <summary>
    /// The card of a part. <paramref name="costText"/> replaces the plain cost (the funds line of a career game, written "Cost 500 (dry 316)"); its leading
    /// "Cost" label is split off so the row reads like the others.
    /// </summary>
    public static PartInfoCard Card(PartDefinition part, string title, string? costText = null, string? description = null)
    {
        var rows = new List<PartInfoRow>();
        var node = part.SourceNode;
        if (costText is not null)
        {
            var label = T("#PERI_pi_cost");
            rows.Add(costText.StartsWith(label + " ", StringComparison.Ordinal) ? new(label, costText.Substring(label.Length + 1)) : new("", costText));
        }
        else if (part.Cost is { } cost)
            rows.Add(new(T("#PERI_pi_cost"), F(cost, 0)));
        if (part.MassTonnes is { } mass)
            rows.Add(new(T("#PERI_pi_mass"), F(mass, 3) + " t"));
        var size = Size(node);
        if (size is not null)
            rows.Add(new(T("#PERI_pi_size"), size));
        rows.Add(new(T("#PERI_pi_crash"), F(PartCrashTolerance.Read(part), 1) + " m/s"));
        if (Number(node, "maxTemp") is { } maxTemp)
            rows.Add(new(T("#PERI_pi_maxtemp"), F(maxTemp, 0) + " K"));
        if (Number(node, "skinMaxTemp") is { } skin)
            rows.Add(new(T("#PERI_pi_skin"), F(skin, 0) + " K"));
        if (Number(node, "CrewCapacity") is { } crew and > 0)
            rows.Add(new(T("#PERI_pi_crew"), F(crew, 0)));

        foreach (var resource in node.Nodes.Where(n => n.Name == "RESOURCE"))
        {
            var name = First(resource, "name");
            if (name is not null && Number(resource, "maxAmount") is { } max)
                rows.Add(new(name, Txt.Get("#PERI_pi_units", F(max, 2))));
        }

        foreach (var module in node.Nodes.Where(n => n.Name == "MODULE"))
            AddModule(rows, module, node);
        // Plan 2361 (D): a DLL engine the config does not describe as a stock engine module: its thrust and Isp lines, as the stock module's rows show them.
        if (!EngineModules(part).Any() && ExternalEngine?.Invoke(part) is { } supplied)
        {
            rows.Add(new(T("#PERI_pi_thrust"), F(supplied.MaxThrustKn, 1) + " kN"));
            rows.Add(new(T("#PERI_pi_isp"), supplied.SeaLevelIsp > 0
                ? Txt.Get("#PERI_pi_isp_both", F(supplied.VacuumIsp, 0), F(supplied.SeaLevelIsp, 0))
                : Txt.Get("#PERI_pi_isp_vac", F(supplied.VacuumIsp, 0))));
        }
        var origin = part.Origin == Periapsis.Data.Content.ModOrigin.StockLabel
            ? part.ModelOrigin is { } art ? Txt.Get("#PERI_pi_origin_restyled", art) : T("#PERI_pi_origin_stock") // plan 1588: a stock part a mod redrew says so
            : part.Origin;
        return new PartInfoCard(title, origin, rows, string.IsNullOrWhiteSpace(description) ? null : description);
    }

    /// <summary>The lines as one block of text.</summary>
    public static string Text(PartDefinition part, string title, string? costText = null) => string.Join("\n", For(part, title, costText));

    private static void AddModule(List<PartInfoRow> rows, ConfigNode module, ConfigNode partNode)
    {
        switch (First(module, "name"))
        {
            case "ModuleCargoPart":
                // A storable part: the room it takes in a container (the config's volume, litres) and, when it stacks, how many fit one slot.
                if (CargoPartData.TryRead(module) is { IsStorable: true } cargo)
                {
                    rows.Add(new(T("#PERI_pi_packed"), F(cargo.PackedVolume, 2) + " L"));
                    if (cargo.StackableQuantity > 1)
                        rows.Add(new(T("#PERI_pi_stackable"), F(cargo.StackableQuantity, 0)));
                }
                break;
            case "ModuleInventoryPart":
                if (InventoryModuleData.TryRead(module) is { } box)
                {
                    rows.Add(new(T("#PERI_pi_slots"), F(box.Slots, 0)));
                    rows.Add(new(T("#PERI_pi_vol_limit"), F(box.PackedVolumeLimit, 2) + " L"));
                    if (box.MassLimit is { } massLimit)
                        rows.Add(new(T("#PERI_pi_mass_limit"), F(massLimit, 3) + " t"));
                }
                break;
            case "ModuleEngines":
            case "ModuleEnginesFX":
                if (Number(module, "maxThrust") is { } thrust)
                    rows.Add(new(T("#PERI_pi_thrust"), F(thrust, 1) + " kN"));
                var curve = module.Nodes.FirstOrDefault(n => n.Name == "atmosphereCurve");
                if (curve is not null)
                {
                    var asl = CurveAt(curve, 1);
                    var vac = CurveAt(curve, 0);
                    if (vac is not null)
                        rows.Add(new(T("#PERI_pi_isp"), asl is null ? Txt.Get("#PERI_pi_isp_vac", F(vac.Value, 0)) : Txt.Get("#PERI_pi_isp_both", F(vac.Value, 0), F(asl.Value, 0))));
                }
                rows.Add(new(T("#PERI_pi_gimbal"), GimbalText(partNode)));
                var props = module.Nodes.Where(n => n.Name == "PROPELLANT").Select(p => First(p, "name")).Where(n => n is not null).ToList();
                if (props.Count > 0)
                    rows.Add(new(T("#PERI_pi_burns"), string.Join(", ", props)));
                break;
            case "ModuleReactionWheel":
                var torque = Number(module, "PitchTorque");
                if (torque is not null)
                    rows.Add(new(T("#PERI_pi_rw"), F(torque.Value, 1) + " kN m"));
                break;
            case "ModuleDeployableSolarPanel":
                if (Number(module, "chargeRate") is { } rate)
                    rows.Add(new(T("#PERI_pi_solar"), F(rate, 2) + " EC/s"));
                break;
            case "ModuleDataTransmitter":
                // The configs carry no gain field; the original shows the rating (antennaPower), the type and the combining.
                if (First(module, "antennaType") is { } type)
                {
                    var t = type.ToUpperInvariant();
                    rows.Add(new(T("#PERI_pi_ant_type"), t == "RELAY" ? T("#PERI_pi_relay") : t == "DIRECT" ? T("#PERI_pi_direct") : t == "INTERNAL" ? T("#PERI_pi_internal") : type));
                }
                if (Number(module, "antennaPower") is { } rating)
                    rows.Add(new(T("#PERI_pi_ant_rating"), Rating(rating)));
                // Electric charge while transmitting (owner, 2026-11-08): packetResourceCost is the charge per packet, one packet every packetInterval seconds.
                if (Number(module, "packetResourceCost") is { } perPacket && Number(module, "packetInterval") is { } interval && interval > 1e-9)
                    rows.Add(new(T("#PERI_pi_ant_power"), F(perPacket / interval, 1) + " EC/s"));
                if (First(module, "antennaCombinable") is { } comb)
                {
                    var yes = comb.Equals("true", StringComparison.OrdinalIgnoreCase);
                    rows.Add(new(T("#PERI_pi_combinable"), yes ? T("#PERI_pi_yes") : T("#PERI_pi_no")));
                    if (yes && Number(module, "antennaCombinableExponent") is { } exp)
                        rows.Add(new(T("#PERI_pi_comb_exp"), F(exp, 2)));
                }
                break;
            case "ModuleLiftingSurface":
            case "ModuleControlSurface":
                // The original's part info: the relative wing area (the config's deflectionLiftCoeff), and for a control surface its portion, deflection and actuator speed.
                if (Number(module, "deflectionLiftCoeff") is { } area)
                    rows.Add(new(T("#PERI_pi_wing_area"), F(area, 2)));
                if (First(module, "name") == "ModuleControlSurface")
                {
                    if (Number(module, "ctrlSurfaceArea") is { } portion)
                        rows.Add(new(T("#PERI_pi_cs_portion"), F(portion * 100, 0) + " %"));
                    if (Number(module, "ctrlSurfaceRange") is { } range)
                        rows.Add(new(T("#PERI_pi_cs_deflection"), F(range, 0) + " °"));
                    if (Number(module, "actuatorSpeed") is { } speed)
                        rows.Add(new(T("#PERI_pi_cs_speed"), F(speed, 0) + " °/s"));
                }
                break;
            case "ModuleGenerator":
            case "ModuleAlternator":
                foreach (var output in module.Nodes.Where(n => n.Name is "OUTPUT_RESOURCE" or "RESOURCE"))
                    if (First(output, "name") is { } n && Number(output, "rate") is { } r)
                        rows.Add(new(First(module, "name") == "ModuleAlternator" ? T("#PERI_pi_alternator") : T("#PERI_pi_generates"), F(r, 2) + " " + n + "/s"));
                break;
        }
    }

    private static string Rating(double v) =>
        v >= 1e9 ? F(v / 1e9, 2) + "G" : v >= 1e6 ? F(v / 1e6, 2) + "M" : v >= 1e3 ? F(v / 1e3, 2) + "k" : F(v, 2);

    /// <summary>
    /// Plan 2074: the engine's <c>maxThrust</c> in kN, read from the first engine module that states one, exactly as the part card's Thrust line shows it (the config value,
    /// not corrected for the atmosphere). Null for a part with no such module: such a part sorts last in the editor's thrust order.
    /// </summary>
    public static double? EngineMaxThrustKn(PartDefinition part)
    {
        foreach (var module in EngineModules(part))
        {
            if (Number(module, "maxThrust") is { } thrust)
                return thrust;
        }
        return ExternalEngine?.Invoke(part) is { } supplied ? supplied.MaxThrustKn : null; // plan 2361 (D): a DLL engine's thrust
    }

    /// <summary>
    /// Plan 2361 (D): the engine a provider supplies to a part definition whose config has no stock engine module (a DLL engine such as the fuel mod's
    /// <c>ModuleEnginesRF</c>): its maximum thrust in kN, its vacuum and sea-level specific impulses in seconds. Set by the provider (<c>ExternalModules.Provider</c>),
    /// null without one, so a stock catalogue reads exactly as before. The stock config reads come first.
    /// </summary>
    public static Func<PartDefinition, (double MaxThrustKn, double VacuumIsp, double SeaLevelIsp)?>? ExternalEngine { get; set; }

    /// <summary>
    /// Plan 2074: the engine's vacuum specific impulse in seconds, the <c>atmosphereCurve</c> key at pressure 0 of the first engine module that has one, as the part
    /// card's Isp line shows it as vacuum. Null for a part with no such key: such a part sorts last in the editor's Isp order.
    /// </summary>
    public static double? EngineVacuumIsp(PartDefinition part)
    {
        foreach (var module in EngineModules(part))
        {
            if (module.Nodes.FirstOrDefault(n => n.Name == "atmosphereCurve") is { } curve && CurveAt(curve, 0) is { } vac)
                return vac;
        }
        return ExternalEngine?.Invoke(part) is { } supplied ? supplied.VacuumIsp : null; // plan 2361 (D): a DLL engine's vacuum Isp
    }

    private static IEnumerable<ConfigNode> EngineModules(PartDefinition part) =>
        part.SourceNode.Nodes.Where(n => n.Name == "MODULE" && First(n, "name") is "ModuleEngines" or "ModuleEnginesFX");

    private static double? CurveAt(ConfigNode curve, double x)
    {
        foreach (var key in curve.GetValues("key"))
        {
            var parts = key.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var kx)
                && System.Math.Abs(kx - x) < 1e-9
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ky))
                return ky;
        }
        return null;
    }

    private static string? Size(ConfigNode node)
    {
        var profiles = First(node, "bulkheadProfiles");
        if (profiles is null)
            return null;
        var first = profiles.Split(',')[0].Trim();
        return first.StartsWith("size", StringComparison.OrdinalIgnoreCase) && first.Length > 4 ? first.Substring(4) : first.Equals("srf", StringComparison.OrdinalIgnoreCase) ? T("#PERI_pi_surface") : first;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ConfigNode, string> GimbalTexts = new();

    /// <summary>Plan 1514: the gimbal range of a part's engine in degrees, "0°" with no gimbal module; the X and Y ranges are both shown when they differ. Read once per part definition.</summary>
    private static string GimbalText(ConfigNode part) => GimbalTexts.GetValue(part, ReadGimbal);

    /// <summary>The gimbal range text of a part definition (plan 1514).</summary>
    public static string GimbalRangeText(PartDefinition part) => GimbalText(part.SourceNode);

    private static string ReadGimbal(ConfigNode part)
    {
        double x = 0, y = 0;
        foreach (var module in part.Nodes.Where(n => n.Name == "MODULE" && First(n, "name") == "ModuleGimbal"))
        {
            var all = Number(module, "gimbalRange");
            var px = Math.Max(Number(module, "gimbalRangeXP") ?? 0, Number(module, "gimbalRangeXN") ?? 0);
            var py = Math.Max(Number(module, "gimbalRangeYP") ?? 0, Number(module, "gimbalRangeYN") ?? 0);
            x = Math.Max(x, px > 0 ? px : all ?? 0);
            y = Math.Max(y, py > 0 ? py : all ?? 0);
        }
        return Math.Abs(x - y) < 1e-9 ? F(x, 1) + "°" : F(x, 1) + "° / " + F(y, 1) + "°";
    }

    private static string? First(ConfigNode node, string key)
    {
        var values = node.GetValues(key);
        return values.Count == 0 ? null : values[0].Trim();
    }

    private static double? Number(ConfigNode node, string key) =>
        First(node, key) is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static string F(double value, int decimals)
    {
        var text = value.ToString("N" + decimals, CultureInfo.InvariantCulture);
        return text.Contains('.') ? text.TrimEnd('0').TrimEnd('.') : text;
    }
}
