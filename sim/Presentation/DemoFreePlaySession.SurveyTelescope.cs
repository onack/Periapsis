// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.SpaceObjects;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>What a survey telescope is doing and the planet it maps (plan 1465).</summary>
/// <param name="Status">Off, refused (and why), misaligned or mapping.</param>
/// <param name="BodyName">The planet mapped (<see cref="SurveyTelescopeStatus.Mapping"/>), or the planet nearest its orbit when misaligned; null when there is none.</param>
/// <param name="BodySemiMajorAxis">That planet's semi-major axis about the star, metres; 0 with no body.</param>
public readonly record struct SurveyTelescopeInfo(SurveyTelescopeStatus Status, string? BodyName, double BodySemiMajorAxis);

/// <summary>
/// Plan 1465 (docs/41 section 10.1): the survey telescope's own switch, its checks (power, antenna, a solar orbit) and the planet it maps. A telescope counts for the detection of unknown objects,
/// for the mapping contracts and for the spawner's groups only while it maps a planet; the switch is saved in the spawner's node by the vessel's id.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The part action that switches the telescope (the install's "Start Object Tracking" and "Stop Object Tracking").</summary>
    public const string ActionSurveyTelescopeToggle = "SurveyTelescopeToggle";

    private const string TelescopePartTitle = "Infrared Telescope";

    /// <summary>The telescope of vessel <paramref name="vesselIndex"/>, or null when the vessel carries none. <paramref name="assumeOn"/> asks what the status would be with the switch on.</summary>
    public SurveyTelescopeInfo? SurveyTelescopeOf(int vesselIndex, bool assumeOn = false)
    {
        if (_partCatalogueByName is null || vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return null;
        var entry = World.Vessels[vesselIndex];
        if (entry.Kind == VesselKind.SpaceObject || entry.Kind == VesselKind.GroundFixture || !CarriesSurveyTelescope(entry))
            return null;
        var on = assumeOn || (!string.IsNullOrEmpty(entry.Pid) && SpaceObjectScenario.IsTelescopeOn(World.ResourceScenario, entry.Pid!));
        var power = false;
        var antenna = false;
        foreach (var name in PartNamesOf(entry))
        {
            if (!_partCatalogueByName.TryGetValue(name, out var def))
                continue;
            foreach (var capability in ContractModules.CapabilitiesOf(def))
            {
                power |= capability == ContractCapabilities.Power;
                antenna |= capability == ContractCapabilities.Antenna;
            }
        }
        var body = FindBody(World, entry.Vessel.DominantBodyId);
        var solar = body.ParentId is null;
        var landed = IsVesselLanded(vesselIndex);
        var planets = new List<(string Name, double Sma)>();
        if (solar)
        {
            foreach (var b in World.Bodies)
            {
                if (b.ParentId == body.Id && b.Ephemeris is { } eph && !string.IsNullOrEmpty(b.Name))
                    planets.Add((b.Name!, eph.Elements.SemiMajorAxis));
            }
        }
        var orbit = entry.Vessel.Elements;
        var mapped = solar ? SurveyTelescopeRules.MappedBody(orbit.SemiMajorAxis, orbit.Eccentricity, planets.ConvertAll(p => p.Sma)) : -1;
        var status = SurveyTelescopeRules.Status(on, power, antenna, solar && !landed, mapped >= 0);
        if (mapped >= 0)
            return new SurveyTelescopeInfo(status, planets[mapped].Name, planets[mapped].Sma);
        // Not aligned: name the planet nearest the telescope's orbit, as "Misaligned with <body>" does.
        var nearest = -1;
        var nearestRatio = double.PositiveInfinity;
        var size = System.Math.Abs(orbit.SemiMajorAxis);
        for (var i = 0; i < planets.Count; i++)
        {
            var ratio = size > 0.0 ? System.Math.Max(size, planets[i].Sma) / System.Math.Min(size, planets[i].Sma) : double.PositiveInfinity;
            if (ratio < nearestRatio)
            {
                nearestRatio = ratio;
                nearest = i;
            }
        }
        return nearest >= 0 ? new SurveyTelescopeInfo(status, planets[nearest].Name, planets[nearest].Sma) : new SurveyTelescopeInfo(status, null, 0.0);
    }

    private static IEnumerable<string> PartNamesOf(WorldVessel entry)
    {
        if (entry.AssemblyParts is { } parts)
        {
            foreach (var part in parts)
            {
                if (part.PartName is { } name)
                    yield return name;
            }
        }
        else if (entry.PartNames is { } names)
        {
            foreach (var name in names)
                yield return name;
        }
    }

    /// <summary>Switches the telescope of a vessel on or off. Null, or why not (a vessel with none; the install's sentence for what it lacks when it cannot be started).</summary>
    public string? SetSurveyTelescope(int vesselIndex, bool on)
    {
        if (SurveyTelescopeOf(vesselIndex) is null)
            return Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_none");
        var entry = World.Vessels[vesselIndex];
        if (string.IsNullOrEmpty(entry.Pid))
            return Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_no_id");
        if (on && SurveyTelescopeRefusal(vesselIndex) is { } why)
            return why;
        _ = ResourceSeed; // makes the scenario node a game without one needs
        SpaceObjectScenario.SetTelescope(World.ResourceScenario!, entry.Pid!, on);
        WakeSpaceObjects();
        return null;
    }

    /// <summary>The refusal for starting a telescope: what its vessel lacks (the install's sentences, 6002293 to 6002295), or null. Being misaligned is not a refusal: it can be on and misaligned.</summary>
    private string? SurveyTelescopeRefusal(int vesselIndex) =>
        SurveyTelescopeOf(vesselIndex, assumeOn: true) is { } asked && SurveyTelescopeRules.ReasonKey(asked.Status) is { } key ? SurveyTelescopeText(key, TelescopePartTitle) : null;

    /// <summary>The install's text for a key with the first argument filled in; the install's English when no dictionary is loaded.</summary>
    private string SurveyTelescopeText(string key, string? first)
    {
        var text = Localization?.Resolve(Periapsis.Data.Science.ExperimentCatalogue.DefaultLanguage, key);
        if (string.IsNullOrEmpty(text) || text == key)
            text = key switch
            {
                SurveyTelescopeRules.StartKey => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_start"),
                SurveyTelescopeRules.StopKey => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_stop"),
                SurveyTelescopeRules.MappingKey => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_mapping", "<<1>>"),
                SurveyTelescopeRules.MisalignedKey => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_misaligned", "<<1>>"),
                "#autoLOC_6002289" => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_off"),
                "#autoLOC_6002290" => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_error"),
                "#autoLOC_6002293" => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_no_power", "<<1>>"),
                "#autoLOC_6002294" => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_no_antenna", "<<1>>"),
                _ => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_tel_not_solar", "<<1>>"),
            };
        return text.Replace("<<1>>", first ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>The line the telescope's part window shows: "Mapping Home", "Misaligned with Home", "Off", or "Error" with the refusal after it; null for a vessel without a telescope.</summary>
    public string? SurveyTelescopeLine(int vesselIndex)
    {
        if (SurveyTelescopeOf(vesselIndex) is not { } info)
            return null;
        var line = SurveyTelescopeText(SurveyTelescopeRules.KeyOf(info.Status), ShownBody(info.BodyName));
        return SurveyTelescopeRules.ReasonKey(info.Status) is { } reason ? line + ": " + SurveyTelescopeText(reason, TelescopePartTitle) : line;
    }

    /// <summary>Whether the part with this instance id is itself the telescope part (the window shows the telescope's line on it only).</summary>
    public bool PartCarriesSurveyTelescope(string partInstanceId, int vesselIndex)
    {
        if (_partCatalogueByName is null || vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].AssemblyParts is not { } parts)
            return false;
        foreach (var part in parts)
        {
            if (string.Equals(part.PartInstanceId, partInstanceId, StringComparison.Ordinal))
                return part.PartName is { } name && _partCatalogueByName.TryGetValue(name, out var def) && ContractModules.Has(def, SurveyTelescopeModule);
        }
        return false;
    }

    private void AddSurveyTelescopeActions(List<PartAction> actions, int vesselIndex, string partName)
    {
        if (_partCatalogueByName is null || !_partCatalogueByName.TryGetValue(partName, out var def) || !ContractModules.Has(def, SurveyTelescopeModule)
            || SurveyTelescopeOf(vesselIndex) is not { } info)
            return;
        var on = info.Status != SurveyTelescopeStatus.Off;
        var why = on ? null : SurveyTelescopeRefusal(vesselIndex);
        actions.Add(new PartAction(ActionSurveyTelescopeToggle, SurveyTelescopeText(on ? SurveyTelescopeRules.StopKey : SurveyTelescopeRules.StartKey, null), why is null, why));
    }

    private string? ExecuteSurveyTelescopeAction(int vesselIndex) =>
        SurveyTelescopeOf(vesselIndex) is { } info ? SetSurveyTelescope(vesselIndex, info.Status == SurveyTelescopeStatus.Off) : "no survey telescope";

    /// <summary>The survey telescopes that map a planet now: what raises a group's ceiling and lets unknown objects be found. A vessel on the ground maps nothing.</summary>
    internal List<SurveyTelescopeInfo> MappingSurveyTelescopes()
    {
        var list = new List<SurveyTelescopeInfo>();
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (SurveyTelescopeOf(i) is { Status: SurveyTelescopeStatus.Mapping } info)
                list.Add(info);
        }
        return list;
    }
}
