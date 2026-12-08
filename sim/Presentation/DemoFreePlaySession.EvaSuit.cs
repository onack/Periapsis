// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Crew;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 395: what the person outside wears and carries besides the pack: the run multiplier, the headlamp and the helmet. The limits come from the install's
/// person part (<see cref="Data.Parts.EvaSuitSpec"/>); the helmet's state is the roster's <c>hasHelmetOn</c>; the lamp's is the person's entry in
/// <see cref="WorldVessel.LightStates"/> (saved with the vessel, drawing no charge).
/// </summary>
public sealed partial class DemoFreePlaySession
{
    private Data.Parts.EvaSuitSpec? _evaSuit;
    private bool _evaSuitRead;

    /// <summary>The action id that takes the person's helmet off or puts it on (plan 395).</summary>
    public const string ActionEvaHelmet = "EvaHelmet";

    /// <summary>The helmet limits and speeds read from the install's person part; null when the catalogue has none.</summary>
    public Data.Parts.EvaSuitSpec? EvaSuit
    {
        get
        {
            if (!_evaSuitRead)
            {
                _evaSuitRead = true;
                if (_partCatalogueByName is not null)
                {
                    foreach (var name in _partCatalogueByName.Keys.Where(n => n.StartsWith(EvaPartName, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
                    {
                        if (Data.Parts.EvaSuitSpec.TryRead(_partCatalogueByName[name], out var spec))
                        {
                            _evaSuit = spec;
                            break;
                        }
                    }
                }
            }
            return _evaSuit;
        }
    }

    /// <summary>Run speed over walk speed: the install's ratio, or its stock value when it is unread.</summary>
    public double EvaRunRatio => EvaSuit?.RunRatio ?? Physics.EvaMotion.DefaultRunRatio;

    private static string? EvaPersonName(WorldVessel entry)
    {
        if (entry.Crew is { } crew)
        {
            foreach (var names in crew.Values)
            {
                if (names.Count > 0)
                    return names[0];
            }
        }
        return null;
    }

    /// <summary>The name of the controlled person; null when the controlled vessel is not one.</summary>
    public string? EvaPerson => PrimaryKind == VesselKind.Eva && PrimaryVesselIndex < World.Vessels.Count ? EvaPersonName(World.Vessels[PrimaryVesselIndex]) : null;

    /// <summary>The roster entry of the controlled person; null when the controlled vessel is not one.</summary>
    public CrewMember? EvaPersonMember => EvaPerson is { } name ? World.Roster.Find(name) : null;

    // ── The headlamp ──────────────────────────────────────────────────────────────────────────────

    /// <summary>True while the controlled person's headlamp is on.</summary>
    public bool EvaLampOn => LampOnOf(PrimaryVesselIndex);

    /// <summary>True while the headlamp of the person that is vessel <paramref name="vesselIndex"/> is on.</summary>
    public bool LampOnOf(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].Kind != VesselKind.Eva)
            return false;
        var entry = World.Vessels[vesselIndex];
        return EvaChutePartId(entry) is { } id && entry.LightStates is { } lights && lights.TryGetValue(id, out var on) && on;
    }

    /// <summary>The headlamp's colour of the person that is vessel <paramref name="vesselIndex"/> (their roster entry's, white when none), 0 to 1.</summary>
    public (double R, double G, double B) LampColourOf(int vesselIndex) =>
        vesselIndex >= 0 && vesselIndex < World.Vessels.Count && EvaPersonName(World.Vessels[vesselIndex]) is { } name && World.Roster.Find(name) is { } member
            ? member.LampColour
            : (1.0, 1.0, 1.0);

    /// <summary>The lamp of a person for drawing: its colour while on, null while off or when the vessel is not a person.</summary>
    public (double R, double G, double B)? LampOf(int vesselIndex) => LampOnOf(vesselIndex) ? LampColourOf(vesselIndex) : null;

    /// <summary>The U key and the person's menu: switches the controlled person's headlamp. Returns null, or why not.</summary>
    public string? ToggleEvaLamp()
    {
        if (PrimaryKind != VesselKind.Eva)
            return "not outside";
        var entry = World.Vessels[PrimaryVesselIndex];
        if (EvaChutePartId(entry) is not { } id)
            return "no person";
        var on = !LampOnOf(PrimaryVesselIndex);
        var dict = entry.LightStates is { } existing
            ? new Dictionary<string, bool>(existing, StringComparer.Ordinal)
            : new Dictionary<string, bool>(StringComparer.Ordinal);
        if (on)
            dict[id] = true;
        else
            dict.Remove(id);
        World.SetLightStates(PrimaryVesselIndex, dict.Count > 0 ? dict : null);
        return null;
    }

    // ── The helmet ────────────────────────────────────────────────────────────────────────────────

    /// <summary>True while the person that is vessel <paramref name="vesselIndex"/> wears their helmet (a vessel that is not a person: true).</summary>
    public bool HelmetOnOf(int vesselIndex) =>
        vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].Kind != VesselKind.Eva
        || EvaPersonName(World.Vessels[vesselIndex]) is not { } name || World.Roster.Find(name) is not { } member || member.HelmetOn;

    /// <summary>True while the controlled person wears their helmet.</summary>
    public bool EvaHelmetOn => HelmetOnOf(PrimaryVesselIndex);

    /// <summary>The air round the controlled person: pressure in atm and temperature in K (null when the body's model has none; the temperature then is not judged).</summary>
    private (double PressureAtm, double? TemperatureK)? _evaAirOverride;

    /// <summary>Plan 395 (tests): the air round the person, whatever the body's model says; null restores it.</summary>
    public void SetEvaAirOverride(double pressureAtm, double? temperatureK) => _evaAirOverride = (pressureAtm, temperatureK);

    /// <summary>Plan 395 (tests): drops <see cref="SetEvaAirOverride"/>.</summary>
    public void ClearEvaAirOverride() => _evaAirOverride = null;

    private (double PressureAtm, double? TemperatureK) EvaAir(BodyRecord body, double radius)
    {
        if (_evaAirOverride is { } forced)
            return forced;
        if (_atmospheresByBodyId is not { } atmospheres || !atmospheres.TryGetValue(body.Id, out var atm))
            return (0.0, null);
        var sample = atm.SampleAltitude(atm.Altitude(radius));
        return (sample.Pressure is double p ? p / 101325.0 : 0.0, sample.Temperature);
    }

    /// <summary>Why the controlled person's helmet cannot come off now; null when it can (or when it is already off).</summary>
    public string? WhyCannotRemoveHelmet()
    {
        if (PrimaryKind != VesselKind.Eva)
            return "not outside";
        if (EvaSuit is not { } suit)
            return "no suit data";
        if (!TryPrimaryPhys(out var phys, out var body))
            return "no primary";
        var (pressure, temperature) = EvaAir(body, phys.Position.Magnitude);
        return suit.WhyNotRemoveHelmet(pressure, temperature);
    }

    /// <summary>
    /// Takes the controlled person's helmet off when the air allows it (<see cref="Data.Parts.EvaSuitSpec.MayRemoveHelmet"/>), or puts it back on. Returns null, or why not.
    /// </summary>
    public string? ToggleEvaHelmet()
    {
        if (EvaPerson is not { } name)
            return "not outside";
        if (EvaHelmetOn)
        {
            var why = WhyCannotRemoveHelmet();
            if (why is not null)
                return why;
            World.Roster.Update(name, m => m.WithHelmet(false));
            return null;
        }
        World.Roster.Update(name, m => m.WithHelmet(true));
        return null;
    }

    /// <summary>
    /// Plan 395: one check per person step, and when the person goes outside: a helmet that is off goes back on by itself when the air is not breathable
    /// (<see cref="Data.Parts.EvaSuitSpec.MustWearHelmet"/>). Says so once through <see cref="LastCrewEvent"/>.
    /// </summary>
    private void EnforceHelmet(BodyRecord body, double radius)
    {
        if (EvaPerson is not { } name || EvaSuit is not { } suit || World.Roster.Find(name) is not { HelmetOn: false })
            return;
        var (pressure, temperature) = EvaAir(body, radius);
        if (!suit.MustWearHelmet(pressure, temperature))
            return;
        World.Roster.Update(name, m => m.WithHelmet(true));
        LastCrewEvent = (UniversalTime, $"{name} put the helmet back on");
    }
}
