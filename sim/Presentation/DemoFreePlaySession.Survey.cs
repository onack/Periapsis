// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>One labelled line of a scanner part's window (plan 685): the label ("Survey", "Surface scan", "Scanner") and what it reads.</summary>
public readonly record struct ScannerLine(string Label, string Text);

/// <summary>
/// Plan 685 (docs/25 §11.9): the resource scanners on top of the seeded field of plan 684. A survey scanner (<c>ModuleOrbitalSurveyor</c>) in a stable polar orbit surveys a body: the
/// scenario keeps that per body and resource, and the map then shows the abundance overlay of that body. The narrow-band scanner (<c>ModuleResourceScanner</c> with
/// <c>RequiresUnlock = true</c>) reads the value of the spot below from orbit once the body is surveyed, up to its <c>MaxAbundanceAltitude</c>; the surface scanner (<c>RequiresUnlock = false</c>)
/// reads the exact local value when landed. Which values show and from where follows the install's module keys; the thresholds of "polar" and the band are ours [H] (<see cref="OrbitalSurveyRules"/>).
/// </summary>
public sealed partial class DemoFreePlaySession
{
    private IReadOnlyDictionary<string, PartScanners>? _scannersByPartName;
    private readonly Dictionary<(string Body, string Resource), (ResourceAbundanceTable Table, int Seed, double Multiplier, AbundanceOverlayMap? Map)> _overlayCache = new();

    /// <summary>The action id of "perform an orbital survey" on a survey scanner part.</summary>
    public const string ActionSurvey = "OrbitalSurvey";

    private IReadOnlyDictionary<string, PartScanners> ScannersByPartName
    {
        get
        {
            if (_scannersByPartName is not null)
                return _scannersByPartName;
            var dict = new Dictionary<string, PartScanners>(StringComparer.Ordinal);
            if (_partCatalogueByName is not null)
                foreach (var kvp in _partCatalogueByName)
                    if (ResourceScannerData.ReadPart(kvp.Value) is { } scanners)
                        dict[kvp.Key] = scanners;
            return _scannersByPartName = dict;
        }
    }

    /// <summary>Whether a part carries an orbital survey module (the survey scanner).</summary>
    public bool IsSurveyPart(string partName) =>
        partName is not null && ScannersByPartName.TryGetValue(partName, out var s) && s.Surveyor is not null;

    /// <summary>Whether a part carries a resource scanner module (the narrow-band and the surface scanner).</summary>
    public bool IsResourceScannerPart(string partName) =>
        partName is not null && ScannersByPartName.TryGetValue(partName, out var s) && s.Scanners.Count > 0;

    /// <summary>Whether a body has been surveyed for a resource in this game.</summary>
    public bool IsSurveyed(string bodyName, string resource) => ResourceSurveyNodes.IsSurveyed(World.ResourceScenario, bodyName, resource);

    /// <summary>The names of the bodies surveyed for a resource.</summary>
    public IReadOnlyList<string> SurveyedBodies(string resource) =>
        ResourceSurveyNodes.All(World.ResourceScenario).Where(s => s.Resource == resource).Select(s => s.Body).ToList();

    /// <summary>
    /// Records a survey without any check (the check is <see cref="PerformSurvey"/>'s; tests and tools use this). The game's seed is made first if it has none, so the survey is kept
    /// in the same scenario node.
    /// </summary>
    public void MarkSurveyed(string bodyName, string resource)
    {
        _ = ResourceSeed;
        ResourceSurveyNodes.Mark(World.ResourceScenario!, bodyName, resource);
    }

    /// <summary>
    /// The abundance overlay of a resource on a body: null until the body has been surveyed, and where the resource is not on the body at all. Built once (256 by 128 texels, a few ms) and
    /// kept until the table, the seed or the difficulty multiplier changes, so the map asks every frame for nothing.
    /// </summary>
    public AbundanceOverlayMap? GetAbundanceOverlay(string bodyName, string resource)
    {
        if (ResourceAbundance is not { } table || !IsSurveyed(bodyName, resource))
            return null;
        var seed = ResourceSeed;
        var multiplier = ResourceAbundanceMultiplier;
        if (_overlayCache.TryGetValue((bodyName, resource), out var cached)
            && ReferenceEquals(cached.Table, table) && cached.Seed == seed && System.Math.Abs(cached.Multiplier - multiplier) < 1e-12)
            return cached.Map;
        var map = table.TryGetDistribution(resource, bodyName, out var distribution)
            ? AbundanceOverlayMap.Build(seed, bodyName, resource, distribution, multiplier)
            : null;
        _overlayCache[(bodyName, resource)] = (table, seed, multiplier, map);
        return map;
    }

    /// <summary>The altitude a survey may be made from: the largest <c>MaxAbundanceAltitude</c> of any scanner in the catalogue (500 km), else 500 km.</summary>
    private double SurveyMaxAltitude()
    {
        var best = 0.0;
        foreach (var scanners in ScannersByPartName.Values)
            foreach (var s in scanners.Scanners)
                best = System.Math.Max(best, s.MaxAbundanceAltitude);
        return best > 0.0 ? best : 500_000.0;
    }

    /// <summary>The altitude band of a survey around a body, metres above the surface.</summary>
    public (double Min, double Max) SurveyBand(BodyRecord body) => OrbitalSurveyRules.Band(body.AtmosphereTopAltitude ?? 0.0, SurveyMaxAltitude());

    /// <summary>The install's survey text (<c>#autoLOC_6001056</c>) with the band in kilometres, else ours.</summary>
    internal string SurveyBandText(double minMetres, double maxMetres)
    {
        const string Key = "#autoLOC_6001056";
        var min = (minMetres / 1000.0).ToString("0.##", CultureInfo.InvariantCulture);
        var max = (maxMetres / 1000.0).ToString("0.##", CultureInfo.InvariantCulture);
        var Language = PartNameResolver.DefaultLanguage;
        if (Localization is { } loc && loc.KeyExists(Language, Key))
        {
            var text = loc.Resolve(Language, Key);
            if (!string.IsNullOrWhiteSpace(text) && text.Contains("<<1>>", StringComparison.Ordinal))
                return text.Replace("<<1>>", min, StringComparison.Ordinal).Replace("<<2>>", max, StringComparison.Ordinal);
        }
        return Txt.Get("#PERI_svy_band", min, max);
    }

    /// <summary>
    /// A survey scanner surveys the body its vessel orbits. Returns null on success, or why not (the install's text for a wrong orbit). Every resource the table has a distribution for on that body
    /// is surveyed. <c>ScanTime</c> and <c>SciBonus</c> of the module are read and not used yet [H]: the survey completes when asked.
    /// </summary>
    public string? PerformSurvey(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return Txt.Get("#PERI_sc_invalid_vessel");
        var entry = World.Vessels[vesselIndex];
        if (!TryFindPart(entry, partInstanceId, out var part) || !IsSurveyPart(part.PartName))
            return Txt.Get("#PERI_svy_not_scanner");
        var body = FindBody(World, entry.Vessel.DominantBodyId);
        if (body.Name is not { Length: > 0 } bodyName)
            return Txt.Get("#PERI_sc_no_body");
        if (ResourceAbundance is not { } table)
            return Txt.Get("#PERI_svy_no_data");
        if (IsVesselLanded(vesselIndex))
            return Txt.Get("#PERI_svy_need_orbit");
        var resources = table.ResourceNames
            .Where(r => table.TryGetDistribution(r, bodyName, out var d) && !d.IsNone && ResourceAbundanceField.IsPresent(ResourceSeed, bodyName, r, d))
            .ToList();
        if (resources.Count == 0)
            return Txt.Get("#PERI_svy_nothing_on", ShownBody(bodyName));
        if (resources.All(r => IsSurveyed(bodyName, r)))
            return Txt.Get("#PERI_svy_already", ShownBody(bodyName));

        var (min, max) = SurveyBand(body);
        var radius = body.EquatorialRadius ?? 0.0;
        var state = PositionOf(vesselIndex, body);
        var qualifies = false;
        if (state is { } s && body.Mu > 0.0)
        {
            var el = TwoBody.ElementsFromState(body.Mu, new StateVector(s.Position, s.Velocity), World.UniversalTime, body.Id);
            qualifies = OrbitalSurveyRules.Qualifies(
                el.Eccentricity < 1.0 && el.SemiMajorAxis > 0.0, el.InclinationDegrees,
                el.SemiMajorAxis * (1.0 - el.Eccentricity) - radius, el.SemiMajorAxis * (1.0 + el.Eccentricity) - radius, min, max);
        }
        if (!qualifies)
            return SurveyBandText(min, max);

        foreach (var r in resources)
            MarkSurveyed(bodyName, r);
        PostMessage(MessageCategory.Vessel, MessageSeverity.Good, PartTitleOf(part.PartName!), Txt.Get("#PERI_svy_done", ShownBody(bodyName), string.Join(", ", resources)));
        return null;
    }

    /// <summary>The body-fixed direction under a vessel (its nadir): from its position when it has one, else its landed point.</summary>
    private Vec3 NadirDirection(int vesselIndex, WorldVessel entry, BodyRecord body)
    {
        if (PositionOf(vesselIndex, body) is { } s && s.Position.Magnitude > 0.0)
        {
            var fixedPoint = BodyFixedFrame.FromInertial(s.Position, body.RotationAngleAt(World.UniversalTime));
            return fixedPoint / fixedPoint.Magnitude;
        }
        return BodyFixedDirectionOf(entry, body);
    }

    /// <summary>The lines of a scanner part's window: the survey state of a survey scanner and what each resource scanner module reads now. Empty for any other part.</summary>
    public IReadOnlyList<ScannerLine> GetScannerLines(int vesselIndex, string partInstanceId)
    {
        var lines = new List<ScannerLine>();
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return lines;
        var entry = World.Vessels[vesselIndex];
        if (!TryFindPart(entry, partInstanceId, out var part) || part.PartName is null
            || !ScannersByPartName.TryGetValue(part.PartName, out var scanners))
            return lines;
        var body = FindBody(World, entry.Vessel.DominantBodyId);
        var bodyName = body.Name ?? Txt.Get("#PERI_svy_this_body");
        var landed = IsVesselLanded(vesselIndex);
        var percent = (Func<double, string>)(f => (f * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%");

        if (scanners.Surveyor is not null)
        {
            var (min, max) = SurveyBand(body);
            var surveyed = ResourceAbundance is { } t && t.ResourceNames.Any(r => IsSurveyed(bodyName, r));
            lines.Add(new ScannerLine(Txt.Get("#PERI_svy_l_survey"), surveyed
                ? Txt.Get("#PERI_svy_surveyed", ShownBody(bodyName))
                : Txt.Get("#PERI_svy_not_surveyed", ShownBody(bodyName),(min / 1000.0).ToString("0.##", CultureInfo.InvariantCulture), (max / 1000.0).ToString("0.##", CultureInfo.InvariantCulture))));
        }
        foreach (var scanner in scanners.Scanners)
        {
            if (!scanner.ReadsFromOrbit)
            {
                lines.Add(new ScannerLine(Txt.Get("#PERI_svy_l_surface"), landed
                    ? Txt.Get("#PERI_svy_here", scanner.ResourceName, percent(AbundanceAt(entry, scanner.ResourceName)))
                    : Txt.Get("#PERI_svy_land")));
                continue;
            }
            if (!IsSurveyed(bodyName, scanner.ResourceName))
            {
                lines.Add(new ScannerLine(Txt.Get("#PERI_svy_l_scanner"), Txt.Get("#PERI_svy_needs", ShownBody(bodyName))));
                continue;
            }
            var radius = body.EquatorialRadius ?? 0.0;
            var altitude = PositionOf(vesselIndex, body) is { } p ? p.Position.Magnitude - radius : double.NaN;
            if (double.IsNaN(altitude))
                lines.Add(new ScannerLine(Txt.Get("#PERI_svy_l_scanner"), Txt.Get("#PERI_svy_no_pos")));
            else if (!landed && altitude > scanner.MaxAbundanceAltitude)
                lines.Add(new ScannerLine(Txt.Get("#PERI_svy_l_scanner"), Txt.Get("#PERI_svy_too_high", (scanner.MaxAbundanceAltitude / 1000.0).ToString("0.##", CultureInfo.InvariantCulture))));
            else
                lines.Add(new ScannerLine(Txt.Get("#PERI_svy_l_scanner"), Txt.Get("#PERI_svy_below", scanner.ResourceName, percent(AbundanceAtDirection(body, scanner.ResourceName, NadirDirection(vesselIndex, entry, body))))));
        }
        return lines;
    }

    /// <summary>The abundance (difficulty multiplier applied) of a resource at a body-fixed direction of a named body (a map, a scanner, a test); 0 where none.</summary>
    public double AbundanceAtDirection(string bodyName, string resource, Vec3 direction)
    {
        foreach (var body in World.Bodies)
            if (string.Equals(body.Name, bodyName, StringComparison.Ordinal))
                return AbundanceAtDirection(body, resource, direction);
        return 0.0;
    }

    /// <summary>The abundance (difficulty multiplier applied) of a resource at a body-fixed direction; 0 where none.</summary>
    private double AbundanceAtDirection(BodyRecord body, string resource, Vec3 direction)
    {
        if (ResourceAbundance is not { } table || body.Name is not { } name || !table.TryGetDistribution(resource, name, out var distribution) || distribution.IsNone)
            return 0.0;
        return ResourceAbundanceField.FractionAt(ResourceSeed, name, resource, distribution, direction) * ResourceAbundanceMultiplier;
    }
}
