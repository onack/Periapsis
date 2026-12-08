// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Periapsis.Sim.Craft;
using Periapsis.Sim.SpaceObjects;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Presentation;

/// <summary>A resource row of a part window: a tank's amount and capacity.</summary>
public readonly record struct PartWindowResourceRow(string Name, double Amount, double MaxAmount, bool Editable = false)
{
    /// <summary>Filled fraction, 0 for an empty capacity.</summary>
    public double Fraction => MaxAmount > 0 ? Amount / MaxAmount : 0.0;

    /// <summary>The row's text, "LiquidFuel: 360.0 / 360.0  (100%)".</summary>
    public string Text => PartWindowModel.ResourceText(Name, Amount, MaxAmount);
}

/// <summary>
/// The deploy toggle: one button naming what a click will do ("Deploy panel", "Retract panel"), with progress while it moves.
/// <see cref="ActionId"/> is the session action a click runs; null when nothing is left to do.
/// </summary>
public readonly record struct PartWindowDeployRow(bool Extended, string Label, bool Enabled, string? DisabledReason, string? ActionId)
{
    /// <summary>The button text: the label, with the reason in brackets while disabled.</summary>
    public string Text => Enabled || string.IsNullOrEmpty(DisabledReason) ? Label : Label + " (" + DisabledReason + ")";
}

/// <summary>The thrust-limit slider (0 to 1); a change runs <see cref="DemoFreePlaySession.ActionThrustLimit"/>.</summary>
public readonly record struct PartWindowThrustRow(double Limit)
{
    /// <summary>The slider's readout, "50%".</summary>
    public string Text => PartWindowModel.PercentText(Limit);
}

/// <summary>
/// A labelled slider over a range of real values (plan 432: a servo's target, speed, soft limits, spring and damper): <see cref="Id"/> is the action a change runs with the new value in the range's own unit. A
/// <see cref="ViewOnly"/> slider (the range-of-motion preview) is handled by the head and never changes the draft.
/// </summary>
public readonly record struct PartWindowSliderRow(string Id, string Label, double Value, double Min, double Max, string Unit, bool ViewOnly = false, IReadOnlyList<double>? Stops = null, double Step = 0.0, bool Unbounded = false)
{
    /// <summary>
    /// Plan 2111: a value on the slider: clamped to the range and, when the row has a <see cref="Step"/>, snapped to it from the minimum (a float range's
    /// <c>stepIncrement</c>). A row with no step (or one with <see cref="Stops"/>, which the head snaps to its stops) keeps the value as given.
    /// </summary>
    public double Snap(double value)
    {
        value = System.Math.Clamp(value, Min, System.Math.Max(Min, Max));
        if (Step > 0.0 && Stops is null)
            value = System.Math.Min(Max, Min + System.Math.Round((value - Min) / Step) * Step);
        return value;
    }

    /// <summary>The slider's position, 0 to 1.</summary>
    public double Fraction => Max > Min ? System.Math.Clamp((Value - Min) / (Max - Min), 0.0, 1.0) : 0.0;

    /// <summary>The row's text, "Target: 45.0 deg".</summary>
    public string Text => Label + ": " + Value.ToString("0.0#", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(Unit) ? "" : " " + Unit);

    /// <summary>The value at a slider position, 0 to 1.</summary>
    public double ValueAt(double fraction) => Min + System.Math.Clamp(fraction, 0.0, 1.0) * (Max - Min);
}

/// <summary>
/// Plan 2111: a labelled option chooser (a mod field the original draws with left and right arrows and the current option's name): <see cref="Index"/> is the
/// current option in <see cref="Options"/>; a change runs <see cref="Id"/> with the new option index.
/// </summary>
public readonly record struct PartWindowChoiceRow(string Id, string Label, IReadOnlyList<string> Options, int Index)
{
    /// <summary>The current option's label (empty when the index is outside the list).</summary>
    public string Current => Index >= 0 && Index < Options.Count ? Options[Index] : "";

    /// <summary>The option index one step from the current one (<paramref name="delta"/> -1 or +1), wrapping round the ends as the original's arrows do.</summary>
    public int Stepped(int delta) => Options.Count == 0 ? 0 : ((Index + delta) % Options.Count + Options.Count) % Options.Count;
}

/// <summary>
/// A read-only line: a key (its row name) and the text. <see cref="Section"/> names the collapsible group the head draws it in (plan 477: <see cref="PartWindowModel.CrewSection"/>,
/// <see cref="PartWindowModel.ScienceSection"/>); empty is the plain status block under the part's own rows.
/// </summary>
public readonly record struct PartWindowInfoRow(string Key, string Text, string Section = "");

/// <summary>One choice of the variant selector (plan 380): the name a selection passes back, the label shown, and whether it is the part's current one.</summary>
public readonly record struct PartWindowVariantOption(string Name, string Label, bool Selected);

/// <summary>The variant selector of an editor part window (plan 380): a part with <c>ModulePartVariants</c> lists its variants; <see cref="Detail"/> is the dim line under them (mass and cost change), empty for none.</summary>
public readonly record struct PartWindowVariantRow(IReadOnlyList<PartWindowVariantOption> Options, string Detail);

/// <summary>
/// One <c>ModuleB9PartSwitch</c> of an editor part window (plan 678): the switch's label (its <c>switcherDescription</c>, else its id), the subtypes to choose between
/// (<see cref="PartWindowVariantOption.Name"/> is the subtype's <c>name</c>, <see cref="PartWindowVariantOption.Label"/> its title) and the dim line under them (mass, cost and what the tanks hold).
/// </summary>
public readonly record struct PartWindowB9Row(string ModuleId, string Label, IReadOnlyList<PartWindowVariantOption> Options, string Detail);

/// <summary>A plain action button; <see cref="Id"/> is what the session executes.</summary>
public readonly record struct PartWindowActionRow(string Id, string Label, bool Enabled, string? DisabledReason)
{
    /// <summary>The button text: the label alone (plan 539). The reason a disabled action is refused goes in the tooltip, never in the button.</summary>
    public string Text => Label;
}

/// <summary>
/// What a part action window shows (plan 268), built from the session and independent of any toolkit: the section order, which
/// rows exist, the texts of the info lines, which actions are buttons and which become the deploy toggle or the thrust slider.
/// The Unity <c>PartActionWindows</c> and the Godot <c>PartWindow</c> both render this, so the two windows cannot drift apart.
/// </summary>
/// <remarks>
/// Section order (top to bottom): deploy toggle, resources, thrust limit, info lines, crew, action buttons, note. A model holds
/// no delegates; a click runs <see cref="DemoFreePlaySession.ExecuteAction"/> with the row's id.
/// </remarks>
public sealed partial class PartWindowModel
{
    /// <summary>The most part windows open at once.</summary>
    public const int MaxWindows = 4; // Plan 567: no longer enforced by the Godot head (any number of windows); kept only for the frozen Unity head.

    /// <summary>Plan 477: the section of the info rows that describe the people aboard (key is the person's name), and of the experiment, data and lab rows. The head folds each into a collapsible group.</summary>
    public const string CrewSection = "Crew", ScienceSection = "Science";

    /// <summary>
    /// Plan 1678, narrowed by plan 1697: the section of the module NAME list only (the modules this build leaves inert, "Unsupported: A, B"). The head draws it
    /// in its own group, folded by default. Every readout a module shows (a mod's fields, a solar panel's output, a scanner's state) is an ordinary info row
    /// with no section, always visible, and its buttons and sliders are actions and sliders, never this section.
    /// </summary>
    public const string ModulesSection = "Modules";

    /// <summary>How often an open window's values are refreshed, in Hz.</summary>
    public const double RefreshHz = 5.0;

    /// <summary>Deploy and retract actions: they drive the window's single deploy toggle instead of being buttons.</summary>
    private static readonly HashSet<string> DeployActionIds = new(StringComparer.Ordinal)
    {
        DemoFreePlaySession.ActionDeployPanel, DemoFreePlaySession.ActionRetractPanel,
        DemoFreePlaySession.ActionDeployLeg, DemoFreePlaySession.ActionRetractLeg,
        DemoFreePlaySession.ActionDeployAntenna, DemoFreePlaySession.ActionRetractAntenna,
        DemoFreePlaySession.ActionDeployRadiator, DemoFreePlaySession.ActionRetractRadiator,
        DemoFreePlaySession.ActionDeployDrill, DemoFreePlaySession.ActionRetractDrill,
        DemoFreePlaySession.ActionExtendLadder, DemoFreePlaySession.ActionRetractLadder,
        DemoFreePlaySession.ActionToggleGear,
    };

    /// <summary>The window title: the part's display name.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>The deploy toggle, or null for a part that does not deploy.</summary>
    public PartWindowDeployRow? Deploy { get; set; }

    /// <summary>One row per tank the part owns.</summary>
    public List<PartWindowResourceRow> Resources { get; } = new();

    /// <summary>The thrust-limit slider, or null for a part that is not an engine.</summary>
    public PartWindowThrustRow? Thrust { get; set; }

    /// <summary>The variant selector (plan 380, editor only), or null for a part with no variants.</summary>
    public PartWindowVariantRow? Variant { get; set; }

    /// <summary>Plan 678 (editor only): one subtype switch per <c>ModuleB9PartSwitch</c> of the part that has more than one subtype, in module order. Empty for any other part.</summary>
    public List<PartWindowB9Row> B9Switches { get; } = new();

    /// <summary>Plan 432 (editor only): the sliders of a servo or rotor, in order. Empty for any other part.</summary>
    public List<PartWindowSliderRow> Sliders { get; } = new();

    /// <summary>Plan 2111: the option choosers of a mod's fields (an option list, not a number), drawn with arrows and the current option's name.</summary>
    public List<PartWindowChoiceRow> Choices { get; } = new();

    /// <summary>The caption above <see cref="Sliders"/>, or null.</summary>
    public string? SlidersTitle { get; set; }

    /// <summary>Read-only lines: temperature, engine, parachute, sun, power, converters, drill, hibernation.</summary>
    public List<PartWindowInfoRow> Info { get; } = new();

    /// <summary>The crew in the part.</summary>
    public List<string> Crew { get; } = new();

    /// <summary>The action buttons, in the session's order.</summary>
    public List<PartWindowActionRow> Actions { get; } = new();

    /// <summary>A dim footnote, or null.</summary>
    public string? Note { get; set; }

    /// <summary>Identifies the row layout; two models with equal keys differ only in values, so a view can update in place.</summary>
    public string StructureKey()
    {
        var sb = new StringBuilder();
        if (Deploy.HasValue) sb.Append("dep|");
        foreach (var (tag, row) in new[] { ("INV:", Inventory), ("CAR:", Carried) })
        {
            if (row is not { } inv)
                continue;
            // Plan 447: a change of any slot or of what can be added rebuilds the row (a cell is a drag target, so it is never rewritten under the hand).
            sb.Append(tag).Append(inv.Summary).Append(inv.Detail);
            foreach (var cell in inv.Cells) sb.Append(cell.PartName).Append('=').Append(cell.Quantity).Append(',');
            foreach (var choice in inv.Choices) sb.Append(choice.PartName).Append(choice.Enabled ? '+' : '-').Append(',');
            sb.Append('|');
        }
        foreach (var r in Resources) sb.Append("R:").Append(r.Name).Append(r.Editable ? ":e" : "").Append('|');
        if (Thrust.HasValue) sb.Append("thr|");
        foreach (var s in Sliders) sb.Append("S:").Append(s.Id).Append(s.ViewOnly ? ":v" : "").Append('|');
        foreach (var c in Choices) sb.Append("C:").Append(c.Id).Append('=').Append(c.Index).Append(':').Append(string.Join(",", c.Options)).Append('|');
        if (Variant is { } v)
        {
            sb.Append("V:");
            foreach (var o in v.Options) sb.Append(o.Name).Append(o.Selected ? "*" : "").Append(',');
            sb.Append(v.Detail).Append('|');
        }
        foreach (var b in B9Switches)
        {
            sb.Append("B9:").Append(b.ModuleId).Append(b.Label).Append(':');
            foreach (var o in b.Options) sb.Append(o.Name).Append(o.Selected ? "*" : "").Append(',');
            sb.Append(b.Detail).Append('|');
        }
        foreach (var i in Info) sb.Append("I:").Append(i.Key).Append('|');
        foreach (var c in Crew) sb.Append("C:").Append(c).Append('|');
        foreach (var a in Actions)
            sb.Append("A:").Append(a.Id).Append(':').Append(a.Label).Append(':').Append(a.Enabled).Append(':').Append(a.DisabledReason).Append('|');
        sb.Append("N:").Append(Note);
        return sb.ToString();
    }

    /// <summary>"LiquidFuel: 360.0 / 360.0  (100%)".</summary>
    public static string ResourceText(string name, double amount, double max) =>
        string.Format(CultureInfo.InvariantCulture, "{0}: {1:F1} / {2:F1}  ({3:0}%)", name, amount, max, max > 0 ? amount / max * 100.0 : 0.0);

    /// <summary>A fraction as a whole percent, "50%" (ties to even, as the Unity kit rounded).</summary>
    public static string PercentText(double fraction) =>
        ((int)System.Math.Round(fraction * 100.0, System.MidpointRounding.ToEven)).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>"Skin: 1560 K / 2000 K" (plan 582).</summary>
    public static string SkinText(double kelvin, double limitKelvin) =>
        Txt.Get("#PERI_l4_pw_skin", F0(kelvin), F0(limitKelvin));

    private static string F0(double value) => value.ToString("F0", CultureInfo.InvariantCulture);

    /// <summary>"Interior: 413 K / 1200 K" (plan 582).</summary>
    public static string InteriorText(double kelvin, double limitKelvin) =>
        Txt.Get("#PERI_l4_pw_interior", F0(kelvin), F0(limitKelvin));

    /// <summary>"Temp: 300 K / 2000 K".</summary>
    public static string TempText(double kelvin, double limitKelvin) =>
        Txt.Get("#PERI_l4_pw_temp", F0(kelvin), F0(limitKelvin));

    /// <summary>"Engine: 0 / 215 kN [active] [flamed out], 1.50 EC/s": thrust now and at most, then the flags and the charge draw.</summary>
    public static string EngineText(PartEngineInfo engine) =>
        Txt.Get("#PERI_l4_pw_engine", F0(engine.CurrentThrustNewtons / 1000.0), F0(engine.MaxThrustNewtons / 1000.0))
            + (engine.IsActive ? " " + Txt.Get("#PERI_l4_pw_active") : "")
            + (engine.ThinAirFlameout ? " " + Txt.Get("#PERI_l4_pw_flameout_thin") : engine.IsFlamedOut ? " " + Txt.Get("#PERI_l4_pw_flameout") : "")
            + (engine.ElectricChargePerSecondAtFullThrust > 0 ? Txt.Get("#PERI_l4_pw_engine_ec", engine.ElectricChargePerSecondAtFullThrust.ToString("0.00", CultureInfo.InvariantCulture)) : "");

    /// <summary>Plan 368: "Air thrust: 2% of rated" for an air-breathing engine at the current air.</summary>
    public static string JetText(PartEngineInfo engine) =>
        engine.ThinAirFlameout
            ? Txt.Get("#PERI_l4_pw_air_thin")
            : Txt.Get("#PERI_l4_pw_air", (engine.JetScale * 100.0).ToString("0.#", CultureInfo.InvariantCulture));

    /// <summary>Plan 368: "Intake: gathering 0.28 units/s, engines draw 0.00" (the draw is the whole vessel's).</summary>
    public static string IntakeText(double gatheredPerSecond, double vesselDemandPerSecond) =>
        Txt.Get("#PERI_l4_pw_intake", RateText(gatheredPerSecond), RateText(vesselDemandPerSecond));

    /// <summary>
    /// The sun line of a panel: "Sun: 85%, 1.20 EC/s", or why it gives nothing. Plan 1695: a part in the way of some of the panel's face names it with the share that
    /// still sees the sun ("Sun: 62% (shaded by Mk1 Fuel Tank), 0.75 EC/s"); a part in the way of all of it reads "Blocked by ...".
    /// </summary>
    public static string SunText(SolarPanelExposure e)
    {
        if (e.Retracted) return Txt.Get("#PERI_l4_pw_sun_retracted");
        if (e.OccluderBodyId.HasValue) return Txt.Get("#PERI_l4_pw_sun_eclipsed", BodyRoleNames.Of(e.OccluderBodyId.Value));
        if (e.FacingAway) return Txt.Get("#PERI_l4_pw_sun_away");
        if (e.BlockedBy is not null && e.LitShare > 0.0 && e.LitShare < 1.0)
            return Txt.Get("#PERI_l4_pw_sun_shaded", (e.LitShare * 100.0).ToString("0", CultureInfo.InvariantCulture), e.BlockedBy, RateText(e.EcPerSecond));
        if (e.BlockedBy is not null) return BlockedByText(e.BlockedBy);
        return Txt.Get("#PERI_l4_pw_sun", (e.Fraction * 100.0).ToString("0", CultureInfo.InvariantCulture), RateText(e.EcPerSecond));
    }

    /// <summary>Plan 1577: "Blocked by Mk1 Pod", the install's own text (<c>#autoLOC_234994</c>, "Blocked by &lt;&lt;1&gt;&gt;") when its dictionary is loaded.</summary>
    public static string BlockedByText(string partTitle)
    {
        var template = Periapsis.Data.Localization.LocalizationDictionary.GuiText("#autoLOC_234994") ?? "Blocked by <<1>>";
        return Periapsis.Data.Localization.LocalizationDictionary.Format(template, partTitle);
    }

    /// <summary>Plan 394: "Command: draws 0.05 EC/s (hibernating)" or "RTG: makes 0.75 EC/s".</summary>
    public static string PowerLineText(PartPowerLine l) =>
        Txt.Get(l.IsDraw ? "#PERI_l4_pw_draws" : "#PERI_l4_pw_makes", KindWord(l.Kind), RateText(l.EcPerSecond))
            + (string.IsNullOrEmpty(l.Note) ? "" : " (" + l.Note + ")");

    /// <summary>The player's-language word of a power line's kind (the English kind stays the row's key).</summary>
    public static string KindWord(string kind) => kind switch
    {
        "Command" => Txt.Get("#PERI_l4_pl_command"),
        "SAS" => Txt.Get("#PERI_l4_pl_sas"),
        "Radiator" => Txt.Get("#PERI_l4_pl_radiator"),
        "Light" => Txt.Get("#PERI_l4_pl_light"),
        "RTG" => Txt.Get("#PERI_l4_pl_rtg"),
        "Alternator" => Txt.Get("#PERI_l4_pl_alternator"),
        "Reaction wheel" => Txt.Get("#PERI_l4_pl_wheel"),
        "Drive motor" => Txt.Get("#PERI_l4_pl_drive"),
        _ => kind,
    };

    /// <summary>Plan 543: the one format of a charge rate in the part window: two decimals, the unit stays outside.</summary>
    public static string RateText(double perSecond) => perSecond.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>"Converter: on, output 100%, 1.20 EC/s" or "Converter: off".</summary>
    public static string ConverterText(ConverterStatus c) =>
        !c.On ? Txt.Get("#PERI_l4_pw_conv_off")
            : Txt.Get("#PERI_l4_pw_conv_on", (c.Fraction * 100.0).ToString("0", CultureInfo.InvariantCulture), RateText(c.EcPerSecond));

    /// <summary>One converter module of a part with several: "off", or "on, 100%, -0.100 Ore/s, +0.050 LiquidFuel/s".</summary>
    public static string ConversionText(ConversionStatus c)
    {
        var inv = CultureInfo.InvariantCulture;
        if (!c.On) return Txt.Get("#PERI_l4_pw_off");
        var sb = new StringBuilder(Txt.Get("#PERI_l4_pw_on_pct", (c.Fraction * 100.0).ToString("0", inv)));
        foreach (var input in c.Inputs)
            sb.Append(string.Format(inv, ", -{0:0.000} {1}/s", input.PerSecond, input.Resource));
        foreach (var output in c.Outputs)
            sb.Append(string.Format(inv, ", +{0:0.000} {1}/s", output.PerSecond, output.Resource));
        return sb.ToString();
    }

    /// <summary>Plan 394: "Core: 480 K (goal 500 K), efficiency 100%", or "Core: 1020 K, shut down (overheated)".</summary>
    public static string CoreText(CoreHeatStatus c)
    {
        var text = c.ShutDown
            ? Txt.Get("#PERI_l4_pw_core_off", c.CoreKelvin.ToString("0", CultureInfo.InvariantCulture))
            : Txt.Get("#PERI_l4_pw_core", c.CoreKelvin.ToString("0", CultureInfo.InvariantCulture), c.GoalKelvin.ToString("0", CultureInfo.InvariantCulture), (c.Efficiency * 100.0).ToString("0", CultureInfo.InvariantCulture));
        // Plan 687: the heat made and the cooling taken, in the install's kW (docs/25 section 12.4); a core with no radiator offers none.
        if (c.HeatKw > 0.0 || c.CoolingKw > 0.0 || c.MaxCoolingKw > 0.0)
            text += Txt.Get("#PERI_l4_pw_core_heat", c.HeatKw.ToString("0.0", CultureInfo.InvariantCulture), c.CoolingKw.ToString("0.0", CultureInfo.InvariantCulture), c.MaxCoolingKw.ToString("0.0", CultureInfo.InvariantCulture));
        return text;
    }

    /// <summary>Plan 687: "Radiator: cooling 1.8 of 12.5 kW" (the part's own take, and its largest), with "folded" or "no charge" when it cannot work, and its reach.</summary>
    public static string CoreRadiatorText(CoreRadiatorStatus r)
    {
        var text = Txt.Get("#PERI_l4_pw_rad", r.CoolingKw.ToString("0.0", CultureInfo.InvariantCulture), r.MaxKw.ToString("0.0", CultureInfo.InvariantCulture));
        if (!r.Working)
            text += " " + Txt.Get("#PERI_l4_pw_rad_idle");
        return text + Txt.Get(r.ParentCoolingOnly ? "#PERI_l4_pw_rad_near" : "#PERI_l4_pw_rad_all");
    }

    /// <summary>The drill line: its state, ore rate, charge draw and abundance.</summary>
    public static string DrillText(DrillStatus d)
    {
        var inv = CultureInfo.InvariantCulture;
        var state = !d.On ? Txt.Get("#PERI_l4_pw_off") : !d.Deployed ? Txt.Get("#PERI_l4_pw_on_stowed") : !d.Landed ? Txt.Get("#PERI_l4_pw_on_not_landed") : Txt.Get("#PERI_l4_pw_running");
        var text = Txt.Get("#PERI_l4_pw_drill", state, d.OrePerSecond.ToString("0.0000", inv), RateText(d.EcPerSecond), (d.Abundance * 100.0).ToString("0.0", inv));
        // Plan 684: a drill that needs more than the ground gives says so (the percent is the install's text "need at least <<1>>%").
        if (d.On && d.Landed && d.HarvestThreshold > 0.0 && d.Abundance < d.HarvestThreshold)
            text += Txt.Get("#PERI_l4_pw_drill_low", (d.HarvestThreshold * 100.0).ToString("0.##", inv));
        return text;
    }

    /// <summary>Plan 697: the asteroid drill's line: its state, ore rate and why it makes less than it could.</summary>
    public static string AsteroidDrillText(AsteroidDrillStatus d)
    {
        var state = !d.On ? Txt.Get("#PERI_l4_pw_off") : !d.Deployed ? Txt.Get("#PERI_l4_pw_on_stowed") : !d.HoldsRock ? Txt.Get("#PERI_l4_pw_on_no_rock") : d.Fraction > 0 ? Txt.Get("#PERI_l4_pw_running") : Txt.Get("#PERI_l4_pw_on_idle");
        var text = Txt.Get("#PERI_l4_pw_ad", state, d.OrePerSecond.ToString("0.0000", CultureInfo.InvariantCulture));
        return d.On && d.HoldsRock && d.Stop is { } why ? text + ", " + why : text;
    }

    /// <summary>Plan 697: the held rock's line: name, class, mass, the ore it still holds.</summary>
    public static string HeldRockText(HeldRockInfo r) =>
        Txt.Get("#PERI_l4_pw_rock", r.Name, SpaceObjectRules.Letter(r.SizeClass).ToString(), r.MassTonnes.ToString("0.##", CultureInfo.InvariantCulture),
            r.OreTonnes.ToString("0.##", CultureInfo.InvariantCulture), r.ThresholdTonnes.ToString("0.##", CultureInfo.InvariantCulture));

    /// <summary>The hibernation line: "Hibernation: asleep, 0.00500 EC/s, in warp: on".</summary>
    public static string HibernationText(HibernationStatus h)
    {
        var state = h.Hibernating ? (h.Asleep ? Txt.Get("#PERI_l4_pw_asleep") : Txt.Get("#PERI_l4_pw_asleep_warp")) : Txt.Get("#PERI_l4_pw_awake");
        return Txt.Get("#PERI_l4_pw_hib", state, RateText(h.EcPerSecond)) + (h.OnWarp ? Txt.Get("#PERI_l4_pw_hib_warp") : "");
    }

    private static string DeployPhaseWord(DeployPhase phase) => phase switch
    {
        DeployPhase.Retracted => Txt.Get("#PERI_l4_pw_ph_retracted"),
        DeployPhase.Extending => Txt.Get("#PERI_l4_pw_extending"),
        DeployPhase.Extended => Txt.Get("#PERI_l4_pw_ph_extended"),
        _ => Txt.Get("#PERI_l4_pw_retracting"),
    };

    /// <summary>
    /// What a click on the deploy toggle will do (the sim's action label, e.g. "Retract panel"), with the movement in brackets while the
    /// part is moving. With no action left (a panel that cannot retract, once out) the state is shown instead.
    /// </summary>
    public static string DeployLabel(DeployState? state, string? actionLabel)
    {
        string? moving = null;
        if (state.HasValue)
        {
            var s = state.Value;
            if (s.Phase == DeployPhase.Extending || s.Phase == DeployPhase.Retracting)
                moving = Txt.Get(s.Phase == DeployPhase.Extending ? "#PERI_l4_pw_extending" : "#PERI_l4_pw_retracting") + " " + ((int)System.Math.Round(s.Progress * 100.0, System.MidpointRounding.ToEven)).ToString(CultureInfo.InvariantCulture) + "%";
        }
        if (!string.IsNullOrEmpty(actionLabel))
            return moving == null ? actionLabel : actionLabel + " (" + moving + ")";
        if (!state.HasValue) return Txt.Get("#PERI_l4_pw_unknown");
        return moving ?? DeployPhaseWord(state.Value.Phase);
    }

    /// <summary>
    /// The window of a part as the flight view shows it: live values from <paramref name="info"/> and the session, the part's available
    /// actions sorted into the deploy toggle, the thrust slider and the buttons. Pass a null session for the rows the snapshot alone gives.
    /// </summary>
    public static PartWindowModel Build(DemoFreePlaySession? session, PartInfoSnapshot info)
    {
        var m = new PartWindowModel { Title = info.DisplayName };
        foreach (var tank in info.Tanks)
            m.Resources.Add(new PartWindowResourceRow(tank.ResourceName, tank.Amount, tank.MaxAmount));

        if (info.TemperatureKelvin.HasValue)
        {
            var readout = session?.FindThermalReadout(info.VesselIndex, info.PartInstanceId);
            if (readout is { HasSkin: true } r)
            {
                // Plan 582: both nodes with their own limits, so the heat line's numbers always appear here.
                m.Info.Add(new PartWindowInfoRow("Skin", SkinText(r.SkinKelvin, r.SkinLimitKelvin)));
                m.Info.Add(new PartWindowInfoRow("Interior", InteriorText(r.Kelvin, r.LimitKelvin)));
            }
            else
                m.Info.Add(new PartWindowInfoRow("Temp", TempText(info.TemperatureKelvin.Value, info.TemperatureLimitKelvin ?? 0)));
        }
        if (info.Engine.HasValue)
        {
            m.Info.Add(new PartWindowInfoRow("Engine", EngineText(info.Engine.Value)));
            if (info.Engine.Value.GimbalText is { } gimbal)
                m.Info.Add(new PartWindowInfoRow("Gimbal", Periapsis.Data.Localization.OwnText.Get("#PERI_pi_gimbal") + " " + gimbal));
        }
        if (info.ParachutePhase.HasValue)
        {
            m.Info.Add(new PartWindowInfoRow("Parachute", Txt.Get("#PERI_l4_pw_chute", ParachuteSafety.PhaseWord(info.ParachutePhase.Value))));
            // Plan 693: how safe it is to open now, and the mode that decides when a staged chute opens (the button below cycles it).
            if (session?.ChuteStateOf(info.VesselIndex, info.PartInstanceId) is { } chute)
                m.Info.Add(new PartWindowInfoRow("Safe to deploy?", Txt.Get("#PERI_l4_pw_chute_safe", ParachuteSafety.SafetyText(chute.Safety), ParachuteSafety.ModeText(chute.Mode))));
        }
        m.Crew.AddRange(info.CrewNames);
        // Plan 395: who each person aboard is (trait, courage, stupidity), from the roster.
        if (session is not null)
        {
            foreach (var crewName in info.CrewNames)
            {
                if (session.Roster.Find(crewName) is { } member)
                    m.Info.Add(new PartWindowInfoRow(crewName, string.Join(", ", CrewPanelModel.TraitLines(member, session.LevelText(member))), CrewSection));
            }
        }

        if (info.Engine is { IsJet: true } jet)
            m.Info.Add(new PartWindowInfoRow("Air thrust", JetText(jet)));
        // Plan 663: a module this build does not implement stays inert; the window says so.
        if (session?.UnsupportedModulesOf(info.PartName) is { Count: > 0 } unsupportedModules)
            m.Info.Add(new PartWindowInfoRow("Unsupported", Txt.Get("#PERI_l4_pw_inert", string.Join(", ", unsupportedModules)), ModulesSection));

        if (session is null) return m;
        var vi = info.VesselIndex;
        var pid = info.PartInstanceId;

        // Plan 447 (inventory steps 4 and 5): this part's slots; beside them, when a person is outside, the person's own so items drag between the two.
        if (session.InventoryRowOf(vi, pid) is { } slots)
        {
            m.Inventory = session.CarriedRow() is { } own && own.OwnerVessel == vi && string.Equals(own.OwnerPart, pid, StringComparison.Ordinal) ? slots with { Placeable = true } : slots;            if (vi !=DemoFreePlaySession.PrimaryVesselIndex && session.CarriedRow() is { } carried)
            {
                m.Carried = carried;
                var hasCarried = carried.Cells.Any(c => c.PartName is not null);
                m.Actions.Add(new PartWindowActionRow(DemoFreePlaySession.ActionInvStoreAll, Txt.Get("#PERI_l4_pw_store_carried"), hasCarried, hasCarried ? null : Txt.Get("#PERI_l4_pw_nothing_carried")));
            }
        }

        if (vi == DemoFreePlaySession.PrimaryVesselIndex)
            foreach (var intake in session.IntakeReadouts())
                if (string.Equals(intake.PartInstanceId, pid, StringComparison.Ordinal))
                    m.Info.Add(new PartWindowInfoRow("Intake", IntakeText(intake.UnitsPerSecond, session.LastJetAirDemandUnitsPerSecond)));

        var exposure = session.GetSolarPanelExposure(vi, pid);
        if (exposure.HasValue)
            m.Info.Add(new PartWindowInfoRow("Sun", SunText(exposure.Value)));
        // Plan 245: the most a reaction wheel or drive motor can draw.
        var draw = session.GetElectricDrawMax(vi, pid);
        if (draw.HasValue)
            m.Info.Add(new PartWindowInfoRow("Power", Txt.Get("#PERI_l4_pw_up_to", KindWord(draw.Value.Kind), RateText(draw.Value.MaxEcPerSecond))));
        // Plan 394: the constant draws and generators the EC step pools (probe core, SAS, radiator, light, RTG, alternator).
        foreach (var line in session.GetPartPowerLines(vi, pid))
            m.Info.Add(new PartWindowInfoRow(line.Kind, PowerLineText(line)));
        var converter = session.GetConverterStatus(vi, pid);
        if (converter.HasValue)
            m.Info.Add(new PartWindowInfoRow("Converter", ConverterText(converter.Value)));
        // Plan 208: one line per converter module of a part with several (the ore processors); a single module (a fuel cell) keeps
        // the plan 195 line above.
        var conversions = session.GetConversionStatuses(vi, pid);
        if (conversions != null && conversions.Count > 1)
            foreach (var conversion in conversions)
                m.Info.Add(new PartWindowInfoRow(conversion.Name, ConversionText(conversion)));
        var core = session.GetCoreHeatStatus(vi, pid);
        if (core.HasValue)
            m.Info.Add(new PartWindowInfoRow("Core", CoreText(core.Value)));
        var radiatorStatus = session.GetCoreRadiatorStatus(vi, pid);
        if (radiatorStatus.HasValue)
            m.Info.Add(new PartWindowInfoRow("Core cooling", CoreRadiatorText(radiatorStatus.Value)));
        var drill = session.GetDrillStatus(vi, pid);
        if (drill.HasValue)
            m.Info.Add(new PartWindowInfoRow("Drill", DrillText(drill.Value)));
        // Plan 697: an asteroid drill's state and the rock the craft holds.
        var asteroidDrill = session.GetAsteroidDrillStatus(vi, pid);
        if (asteroidDrill.HasValue)
            m.Info.Add(new PartWindowInfoRow("Asteroid drill", AsteroidDrillText(asteroidDrill.Value)));
        foreach (var (rockPartId, rock) in session.HeldAsteroidsOf(vi))
            if (string.Equals(rockPartId, pid, StringComparison.Ordinal))
                m.Info.Add(new PartWindowInfoRow("Asteroid", HeldRockText(rock)));
        // Plan 685: a survey scanner's state and what a scanner reads here.
        foreach (var scanLine in session.GetScannerLines(vi, pid))
            m.Info.Add(new PartWindowInfoRow(scanLine.Label, scanLine.Text));
        // Plan 1465: the survey telescope's state (Off, Mapping <body>, Misaligned with <body>, Error and why).
        if (session.SurveyTelescopeLine(vi) is { } telescopeLine && session.PartCarriesSurveyTelescope(pid, vi))
            m.Info.Add(new PartWindowInfoRow("Telescope", telescopeLine));
        var hibernation = session.GetHibernationStatus(vi, pid);
        if (hibernation.HasValue)
            m.Info.Add(new PartWindowInfoRow("Hibernation", HibernationText(hibernation.Value)));

        // Plan 1397: the readouts of every registered plugin module of the part (the actions come with GetAvailableActions below).
        foreach (var (_, fields, _) in session.GetModuleStatuses(vi, pid))
            foreach (var field in fields)
                m.Info.Add(new PartWindowInfoRow(field.Label, field.Label + ": " + field.Value)); // plan 1697: a readout stays visible (not in the Modules group)
        // Plan 1614: a mod DLL's own readouts and sliders (its switches are buttons, with the actions below). Nothing without a provider.
        // Plan 1697: the readouts are ordinary rows (no Modules section), always visible; the Modules group holds the name list only.
        foreach (var (label, value) in session.ExternalReadouts(vi, pid))
            m.Info.Add(new PartWindowInfoRow("ext:" + label, label + ": " + value));
        foreach (var field in session.ExternalFields(vi, pid))
            if (field.Kind == Periapsis.Sim.World.ExternalFieldKind.Slider)
                m.Sliders.Add(new PartWindowSliderRow(DemoFreePlaySession.ActionExternalFieldPrefix + field.Id, field.Label, field.Value, field.Min, field.Max, ""));

        // Plan 432: a servo's joint, its target and what it draws.
        if (session.GetServoInfo(vi, pid) is { } servoInfo)
            m.Info.Add(new PartWindowInfoRow("Servo", DemoFreePlaySession.ServoLineText(servoInfo)));
        // plan 459: a KAL's play head, mode and what it draws.
        if (session.GetKalInfo(vi, pid) is { } kalInfo)
            m.Info.Add(new PartWindowInfoRow("KAL", DemoFreePlaySession.KalLineText(kalInfo)));
        // plan 458: a rotor's spin, the blades' pitch and thrust, what its motor draws.
        if (session.GetRotorInfo(vi, pid) is { } rotorInfo)
            m.Info.Add(new PartWindowInfoRow("Rotor", DemoFreePlaySession.RotorLineText(rotorInfo)));

        // Plan 405: experiments, stored data, a transmission under way, a lab.
        foreach (var line in session.GetScienceInfoLines(vi, pid))
            m.Info.Add(new PartWindowInfoRow(line.Key, line.Value, ScienceSection));

        // Plan 477: the groups an action is in ("Toggle cabin light: Light") are no longer a text row; the button beside them says what it does, and the editor shows the groups.

        var deployable = info.IsDeployablePanel || info.IsLandingLeg || info.IsDeployableAntenna;
        PartAction? deployAction = null;
        foreach (var action in session.GetAvailableActions(vi, pid))
        {
            if (action.ActionId == DemoFreePlaySession.ActionThrustLimit)
            {
                m.Thrust = new PartWindowThrustRow(session.GetThrustLimit(vi, pid));
                continue;
            }
            if (DeployActionIds.Contains(action.ActionId))
            {
                deployAction = action;
                deployable = true;
                continue;
            }
            m.Actions.Add(new PartWindowActionRow(action.ActionId, action.Label, action.Enabled, action.DisabledReason));
        }

        if (deployable)
        {
            DeployState? state = null;
            if (vi >= 0 && vi < session.World.Vessels.Count)
                state = session.DeployStateOf(session.World.Vessels[vi], pid);
            var extended = state.HasValue && (state.Value.Phase == DeployPhase.Extended || state.Value.Phase == DeployPhase.Extending);
            m.Deploy = new PartWindowDeployRow(
                extended,
                DeployLabel(state, deployAction?.Label),
                deployAction.HasValue && deployAction.Value.Enabled,
                deployAction?.DisabledReason,
                deployAction?.ActionId);
        }
        return m;
    }
}
