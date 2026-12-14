// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Math;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Contracts;

public sealed partial class ContractEngine
{
    // ---- observations -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Feeds what the game sees of every vessel at <paramref name="ut"/>: first-time milestones are reached, then every active contract's parameters are checked. The session calls this once a second, and only
    /// while there is anything to check.
    /// </summary>
    public void Observe(double ut, IReadOnlyList<VesselObservation> vessels)
    {
        ObserveMilestones(ut, vessels);
        UpdateConfigProgress(vessels);
        var changed = false;
        foreach (var c in _book.ActiveContracts.ToList())
        {
            if (c.Config is not null)
            {
                changed |= ObserveConfig(c, ut, vessels); // plan 1399: a Contract Configurator contract's tree
                continue;
            }
            changed |= PruneExclusions(c, vessels);
            changed |= EvaluateVessels(c, ut, vessels);
        }
        if (changed)
            _save?.Invoke();
    }

    /// <summary>
    /// Plan 756: a vessel was renamed. The contracts remember which vessels existed when they were accepted (<see cref="ContractParameter.Excluded"/>) by the vessel's id (plan 777), which a rename does not change; a host
    /// that gives no id (a test) is told apart by name, and then the entry follows the new name, or the old vessel would count as a new one.
    /// </summary>
    public void VesselRenamed(string oldName, string newName)
    {
        var changed = false;
        foreach (var c in _book.ActiveContracts)
        {
            foreach (var p in c.Parameters)
            {
                for (var i = 0; i < p.Excluded.Count; i++)
                {
                    if (string.Equals(p.Excluded[i], oldName, StringComparison.Ordinal))
                    {
                        p.Excluded[i] = newName;
                        changed = true;
                    }
                    else if (p.Excluded[i].StartsWith(oldName + "|", StringComparison.Ordinal))
                    {
                        p.Excluded[i] = newName + p.Excluded[i][oldName.Length..];
                        changed = true;
                    }
                }
            }
        }
        if (changed)
            _save?.Invoke();
    }

    /// <summary>
    /// Plan 1080: an expansion's targets were absolute figures taken when the offer was made; the vessel may have grown since. At the accept the seats, the resources and the crew of a trait it asks are taken again as
    /// "this much more than the vessel holds now" (what the offer asked to add), and a capability the vessel has gained meanwhile is dropped from the asked list. A contract saved before (no added count) is left as it was.
    /// </summary>
    private static void RebaseExpansion(Contract c, ContractParameter anchor, IReadOnlyList<VesselObservation> current)
    {
        if (anchor.AddedSeats is not int added || current.FirstOrDefault(v => string.Equals(v.Key, anchor.ExpandKey, StringComparison.Ordinal)) is not { } vessel)
            return;
        anchor.Count = vessel.CrewCapacity + added;
        anchor.Capabilities.RemoveAll(vessel.Can);
        if (anchor.TitleArgs.Count > 1)
            anchor.TitleArgs[1] = Txt.Get("#PERI_l4_cp_can_seat", anchor.Count.Value.ToString(Inv));
        foreach (var row in c.Parameters.Where(r => r.Asked is not null))
        {
            var asked = row.Asked!.Value;
            if (row.Kind == ParameterKind.HasResource)
            {
                row.Amount = System.Math.Round(vessel.ResourceAmount(row.ResourceName ?? "")) + asked;
                if (row.TitleArgs.Count > 0)
                    row.TitleArgs[0] = row.Amount.Value.ToString("N0", Inv);
            }
            else if (row.Kind == ParameterKind.HasCrewTrait)
                row.Count = vessel.TraitsAboard.Count(t => string.Equals(t, row.Trait, StringComparison.OrdinalIgnoreCase)) + (int)asked;
        }
    }

    private static bool PruneExclusions(Contract c, IReadOnlyList<VesselObservation> vessels)
    {
        var changed = false;
        foreach (var p in c.Parameters)
        {
            if (p.Excluded.Count == 0)
                continue;
            var names = p.Kind == ParameterKind.TestPart
                ? vessels.SelectMany(v => v.ActivatedParts.Select(a => v.Key + "|" + a.Id)).ToHashSet(StringComparer.Ordinal)
                : vessels.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
            changed |= p.Excluded.RemoveAll(e => !names.Contains(e)) > 0;
        }
        return changed;
    }

    private bool EvaluateVessels(Contract c, double ut, IReadOnlyList<VesselObservation> vessels)
    {
        var changed = false;
        // The vessel-bound parameters (plan 426 adds the build, the resource and the crew trait to the satellite's orbit and part): one vessel has to meet the anchor and every companion.
        var anchor = c.Parameters.FirstOrDefault(p => p.Kind is ParameterKind.ReachOrbit or ParameterKind.BuildVessel && p.State == ParameterState.Incomplete);
        var companions = c.Parameters.Where(p => p.Kind is ParameterKind.HasPart or ParameterKind.HasResource or ParameterKind.HasCrewTrait && p.State == ParameterState.Incomplete).ToList();
        if (anchor is not null)
        {
            VesselObservation? winner = null;
            string? detail = null;
            // Plan 783: an expansion is met by the one vessel it names (which was there before, so it has no exclusion list); a new build by any new vessel.
            foreach (var v in vessels.Where(v => !anchor.Excluded.Contains(v.Key) && (anchor.ExpandKey is null || string.Equals(v.Key, anchor.ExpandKey, StringComparison.Ordinal))))
            {
                string? note;
                var anchored = anchor.Kind == ParameterKind.ReachOrbit ? OrbitMet(anchor, v, out note) : BuildMet(anchor, v, out note);
                detail = note ?? detail;
                var all = true;
                foreach (var companion in companions)
                {
                    if (CompanionMet(companion, v))
                        continue;
                    all = false;
                    if (anchored)
                        companion.Detail = companion.Kind == ParameterKind.HasPart ? Txt.Get("#PERI_l4_cp_lacks_orbit") : Txt.Get("#PERI_l4_cp_lacks", v.Name);
                }
                if (anchored && all)
                {
                    winner = v;
                    break;
                }
            }
            if (anchor.Detail != detail)
            {
                anchor.Detail = detail;
                changed = true;
            }
            if (winner is not null)
            {
                MarkComplete(c, anchor, winner.Name, ut);
                foreach (var companion in companions)
                    MarkComplete(c, companion, winner.Name, ut);
                changed = true;
            }
        }
        else
        {
            foreach (var companion in companions)
            {
                if (vessels.FirstOrDefault(v => !companion.Excluded.Contains(v.Key) && CompanionMet(companion, v)) is { } holder)
                {
                    MarkComplete(c, companion, holder.Name, ut);
                    changed = true;
                }
            }
        }
        foreach (var p in c.Parameters.Where(p => p.State == ParameterState.Incomplete && c.State == ContractState.Active).ToList())
        {
            switch (p.Kind)
            {
                case ParameterKind.ReachSituation:
                    if (vessels.FirstOrDefault(v => !p.Excluded.Contains(v.Key) && GoalMet(p, v)) is { } reached)
                    {
                        MarkComplete(c, p, reached.Name, ut);
                        changed = true;
                    }
                    break;
                case ParameterKind.TestPart:
                    changed |= EvaluateTest(c, p, ut, vessels);
                    break;
                case ParameterKind.DeliverAsteroid:
                    if (vessels.FirstOrDefault(v => !p.Excluded.Contains(v.Key) && DeliverMet(p, v)) is { } delivered)
                    {
                        MarkComplete(c, p, delivered.Name, ut);
                        changed = true;
                    }
                    break;
            }
        }
        return changed;
    }

    /// <summary>True when the vessel meets the situation goal of a reach-situation parameter.</summary>
    public static bool GoalMet(ContractParameter p, VesselObservation v) =>
        (p.People.Count == 0 || p.People.All(name => v.Crew.Contains(name))) && GoalPlaceMet(p, v);

    /// <summary>Plan 900: the place half of <see cref="GoalMet"/> (the body and the situation), without the people aboard, so the contract screens can tick the two as separate conditions.</summary>
    public static bool GoalPlaceMet(ContractParameter p, VesselObservation v)
    {
        if (p.Body is not null && !string.Equals(p.Body, v.Body, StringComparison.Ordinal))
            return false;
        return p.Goal switch
        {
            SituationGoal.Flyby => true,
            SituationGoal.Landed => v.Situation is ContractSituation.Landed or ContractSituation.PreLaunch,
            SituationGoal.Splashed => v.Situation == ContractSituation.Splashed,
            SituationGoal.Orbit => v.Situation == ContractSituation.Orbiting,
            SituationGoal.Space => v.Situation is ContractSituation.SubOrbital or ContractSituation.Orbiting or ContractSituation.Escaping,
            // Plan 761: a person hopping on the ground is not flying; only a vessel reaches the flying goal.
            SituationGoal.Flying => !v.IsPerson && v.Situation == ContractSituation.Flying,
            _ => false,
        };
    }

    /// <summary>
    /// Plan 790 (the install's ARM type): the vessel holds a captured asteroid of the parameter's size class and is at its body, in orbit of it or landed on it (<see cref="ContractParameter.Goal"/>). That the rock was
    /// not held at the accept is the exclusion list's part; "undisturbed" is the owner's rule of plan 1384 (docs/41 section 10): the observation lists only rocks that were undisturbed when grabbed.
    /// </summary>
    public static bool DeliverMet(ContractParameter p, VesselObservation v) =>
        p.RockClass is int rockClass && v.HoldsRock(rockClass) && (p.Ejection == true ? EjectedMet(p, v) : BuildPlaceMet(p, v));

    /// <summary>Plan 1120 (ARM's solar ejection): the vessel is on an escape trajectory from the star (its dominant body, escaping) while it holds the rock.</summary>
    public static bool EjectedMet(ContractParameter p, VesselObservation v) =>
        string.Equals(p.Body, v.Body, StringComparison.Ordinal) && v.Situation == ContractSituation.Escaping;

    /// <summary>
    /// Plan 790 (the install's Sentinel type): a survey telescope in space found unknown objects of these size classes. Each active mapping contract counts the ones of its class (any class when it names none) and is
    /// complete at its number (the parameter's line in Mission Control says how far it is).
    /// </summary>
    public void OnAsteroidsMapped(IReadOnlyList<int> sizeClasses, double ut) =>
        OnObjectsMapped(sizeClasses.Select(s => new MappedObject(s, false, 0.0, 0.0)).ToList(), ut);

    /// <summary>
    /// Plan 1120: <see cref="OnAsteroidsMapped"/> for objects with their orbit and whether they are comets. A mapping contract counts the asteroids that fit its class, inclination or eccentricity (the install's
    /// Sentinel variants: "greater than"); a comet detection counts the comets.
    /// </summary>
    public void OnObjectsMapped(IReadOnlyList<MappedObject> objects, double ut)
    {
        var changed = false;
        foreach (var c in _book.ActiveContracts.ToList())
        {
            foreach (var p in c.Parameters.Where(p => p.Kind is ParameterKind.MapAsteroids or ParameterKind.MapComets && p.State == ParameterState.Incomplete).ToList())
            {
                var found = objects.Count(o => p.Kind == ParameterKind.MapComets
                    ? o.IsComet
                    : !o.IsComet && (p.RockClass is not int want || o.SizeClass == want)
                        && (p.MinInclination is not double inc || o.InclinationDegrees > inc)
                        && (p.MinEccentricity is not double ecc || o.Eccentricity > ecc)
                        && (o.NearBodies is null || p.Body is not { Length: > 0 } near || o.NearBodies.Contains(near, StringComparer.Ordinal)));
                if (found == 0)
                    continue;
                p.Mapped += found;
                changed = true;
                if (p.Mapped >= (p.Count ?? 0))
                    MarkComplete(c, p, null, ut);
            }
        }
        if (changed)
            _save?.Invoke();
    }

    /// <summary>Plan 636: <see cref="CompanionMet"/>, for a test.</summary>
    public static bool CompanionMetFor(ContractParameter p, VesselObservation v) => CompanionMet(p, v);

    /// <summary>True when the vessel meets a part, resource or crew-trait parameter that rides with a vessel-bound parameter.</summary>
    private static bool CompanionMet(ContractParameter p, VesselObservation v) => p.Kind switch
    {
        ParameterKind.HasPart => v.Parts.Any(r => ContractPartNames.Same(r.Name, p.PartName)),
        ParameterKind.HasResource => p.ResourceName is { } resource && v.ResourceAmount(resource) >= (p.Amount ?? 0.0),
        ParameterKind.HasCrewTrait => v.TraitsAboard.Count(t => string.Equals(t, p.Trait, StringComparison.OrdinalIgnoreCase)) >= (p.Count ?? 1),
        _ => false,
    };

    /// <summary>
    /// True when the vessel is a new vessel of the build's type at its body in its situation with the crew capacity and the capabilities asked for (plan 426). <paramref name="note"/> says which of them is missing, for the tracker.
    /// </summary>
    public static bool BuildMet(ContractParameter p, VesselObservation v, out string? note)
    {
        note = null;
        if (!BuildPlaceMet(p, v))
            return false;
        var typeOk = BuildTypeMet(p, v);
        var crewOk = BuildCrewMet(p, v);
        var missing = p.Capabilities.Where(cap => !v.Can(cap)).ToList();
        var parts = new List<string>();
        if (!typeOk)
            parts.Add(Txt.Get("#PERI_l4_cp_b_type", v.VesselType ?? "", p.VesselType ?? ""));
        if (!crewOk)
            parts.Add(Txt.Get("#PERI_l4_cp_b_seats", v.CrewCapacity.ToString(Inv), (p.Count ?? 0).ToString(Inv)));
        if (missing.Count > 0)
            parts.Add(Txt.Get("#PERI_l4_cp_b_cannot", string.Join(", ", missing)));
        note = parts.Count == 0 ? null : v.Name + ": " + string.Join("; ", parts);
        return parts.Count == 0;
    }

    /// <summary>Plan 756: a station or outpost's place line: the vessel is at the body, in orbit (a station) or on the ground (an outpost).</summary>
    public static bool BuildPlaceMet(ContractParameter p, VesselObservation v) =>
        string.Equals(p.Body, v.Body, StringComparison.Ordinal)
        && (p.Goal == SituationGoal.Landed ? SituationMeets(v.Situation, ContractSituation.Landed) : v.Situation == ContractSituation.Orbiting);

    /// <summary>Plan 756: a station or outpost's type line: the vessel's type is the build's (what it holds is its own lines, whatever the type).</summary>
    public static bool BuildTypeMet(ContractParameter p, VesselObservation v) => string.Equals(v.VesselType, p.VesselType, StringComparison.OrdinalIgnoreCase);

    /// <summary>Plan 756: a station or outpost's crew line: the vessel seats at least the asked number.</summary>
    public static bool BuildCrewMet(ContractParameter p, VesselObservation v) => v.CrewCapacity >= (p.Count ?? 0);

    /// <summary>The surface distance in metres from the vessel to a waypoint along the body (plan 426), or null when the vessel's body-fixed position or the waypoint's place is unknown.</summary>
    public static double? WaypointDistance(ContractParameter p, VesselObservation v)
    {
        if (v.BodyFixed is not { } position || p.Latitude is not double lat || p.Longitude is not double lon || position.Magnitude <= 0.0)
            return null;
        var target = Periapsis.Sim.Frames.BodyFixedFrame.ToCartesian(lat * System.Math.PI / 180.0, lon * System.Math.PI / 180.0, 1.0);
        var cosine = System.Math.Clamp(Vec3.Dot(position, target) / position.Magnitude, -1.0, 1.0);
        return System.Math.Acos(cosine) * position.Magnitude;
    }

    /// <summary>True when the vessel is in the waypoint's altitude band (plan 426): on the ground, in the air or below the threshold, or above the threshold.</summary>
    public static bool InBand(ContractParameter p, VesselObservation v)
    {
        var threshold = p.BandThreshold ?? double.MaxValue;
        var onGround = v.Situation is ContractSituation.Landed or ContractSituation.PreLaunch;
        switch (p.Band)
        {
            case WaypointBand.Ground:
                return onGround;
            case WaypointBand.Low:
                return !onGround && v.Situation != ContractSituation.Splashed && v.AltitudeMetres < threshold;
            default:
                return v.AltitudeMetres >= threshold;
        }
    }

    /// <summary>True when a waypoint's experiment run on <paramref name="v"/> counts: the body, the range, the band, and a person outside or crew aboard where the waypoint needs one.</summary>
    public static bool WaypointMet(ContractParameter p, VesselObservation v, out string? why)
    {
        why = null;
        if (!string.Equals(p.Body, v.Body, StringComparison.Ordinal))
            return false;
        if (p.NeedsEva && !v.IsPerson)
        {
            why = Txt.Get("#PERI_l4_cp_w_eva");
            return false;
        }
        if (p.NeedsCrew && v.Crew.Count == 0)
        {
            why = Txt.Get("#PERI_l4_cp_w_crew");
            return false;
        }
        if (!InBand(p, v))
        {
            why = Txt.Get(p.Band == WaypointBand.Ground ? "#PERI_l4_cp_w_not_ground" : p.Band == WaypointBand.Low ? "#PERI_l4_cp_w_not_low" : "#PERI_l4_cp_w_not_high");
            return false;
        }
        if (WaypointDistance(p, v) is not double distance)
        {
            why = Txt.Get("#PERI_l4_cp_w_unknown");
            return false;
        }
        if (distance > (p.RangeMetres ?? 0.0))
        {
            why = Txt.Get("#PERI_l4_cp_w_km", (distance / 1000.0).ToString("0.#", Inv));
            return false;
        }
        return true;
    }

    private bool OrbitMet(ContractParameter p, VesselObservation v, out string? note)
    {
        note = null;
        if (OrbitMatchOf(p, v) is not { } match)
            return false;
        string Ok(bool ok) => Txt.Get(ok ? "#PERI_l4_cp_ok" : "#PERI_l4_cp_off");
        note = Txt.Get("#PERI_l4_cp_orbit", v.Name, Ok(match.PeriapsisOk), Ok(match.ApoapsisOk), Ok(match.InclinationOk));
        return match.Met;
    }

    /// <summary>
    /// How near <paramref name="v"/> is to the orbit of a satellite parameter (plan 426: the map's match indicator reads the same numbers the check does), or null when the vessel is not in a bound orbit of its body.
    /// The tolerances are the contract's percent of each altitude (at least the data's minimum window) and its angle.
    /// </summary>
    public OrbitMatch? OrbitMatchOf(ContractParameter p, VesselObservation v)
    {
        if (!string.Equals(p.Body, v.Body, StringComparison.Ordinal) || v.Situation != ContractSituation.Orbiting || v.PeriapsisAltitude is not double pe || v.ApoapsisAltitude is not double ap)
            return null;
        var window = _tuning.Catalogue.Find(ContractTypes.Satellite)?.Number("MinimumDeviationWindow", 750.0) ?? 750.0;
        var percent = (p.AltitudeTolerance ?? 5.0) / 100.0;
        var peTolerance = System.Math.Max(window, (p.PeriapsisAltitude ?? 0.0) * percent);
        var apTolerance = System.Math.Max(window, (p.ApoapsisAltitude ?? 0.0) * percent);
        var peError = pe - (p.PeriapsisAltitude ?? pe);
        var apError = ap - (p.ApoapsisAltitude ?? ap);
        var incError = p.InclinationDegrees is double wantInc && v.InclinationDegrees is double inc ? inc - wantInc : 0.0;
        var incOk = p.InclinationDegrees is not double || (v.InclinationDegrees is not null && System.Math.Abs(incError) <= (p.AngleTolerance ?? 10.0));
        return new OrbitMatch(System.Math.Abs(peError) <= peTolerance, System.Math.Abs(apError) <= apTolerance, incOk, peError, apError, incError);
    }

    /// <summary>
    /// A part test counts when the part is activated while the vessel is inside the parameters (body, situation and every limit). A part that is already active when the vessel is not there, or that is activated with a limit
    /// off, is spent (<see cref="ContractParameter.Excluded"/>) until it stops being active and is activated again. The tracker's note names the first unmet condition: the place, then the activation, then the limit.
    /// </summary>
    private bool EvaluateTest(Contract c, ContractParameter p, double ut, IReadOnlyList<VesselObservation> vessels)
    {
        var changed = false;
        string detail = Txt.Get("#PERI_l4_cp_t_not_activated");
        var rank = 0;
        foreach (var v in vessels)
        {
            if (!v.Parts.Any(a => ContractPartNames.Same(a.Name, p.PartName)) && !v.ActivatedParts.Any(a => ContractPartNames.Same(a.Name, p.PartName)))
                continue;
            var placeOk = TestPlaceMet(p, v);
            var limitsOk = ConstraintsMet(p.Constraints, v, out var why);
            var fresh = v.ActivatedParts.Where(a => ContractPartNames.Same(a.Name, p.PartName) && !p.Excluded.Contains(v.Key + "|" + a.Id)).ToList();
            if (fresh.Count > 0 && placeOk && limitsOk)
            {
                MarkComplete(c, p, v.Name, ut);
                return true;
            }
            string note;
            int noteRank;
            if (fresh.Count > 0)
            {
                // Activated outside the parameters: it does not count, and it will not until it is activated again.
                foreach (var a in fresh)
                    p.Excluded.Add(v.Key + "|" + a.Id);
                changed = true;
                // Wrong place first (the owner saw "not activated" for an engine staged in flight on a splashed-down test); then the limit.
                note = placeOk ? Txt.Get("#PERI_l4_cp_t_again", why) : TestPlaceNote(p, v, ShownBodyName);
                noteRank = placeOk ? 3 : 1;
            }
            else if (!placeOk)
            {
                note = TestPlaceNote(p, v, ShownBodyName);
                noteRank = 1;
            }
            else if (v.ActivatedParts.Any(a => ContractPartNames.Same(a.Name, p.PartName)))
            {
                note = Txt.Get("#PERI_l4_cp_t_already");
                noteRank = 3;
            }
            else
            {
                note = Txt.Get("#PERI_l4_cp_t_not_activated");
                noteRank = 2;
            }
            if (noteRank > rank)
            {
                rank = noteRank;
                detail = note;
            }
        }
        if (p.Detail != detail)
        {
            p.Detail = detail;
            changed = true;
        }
        return changed;
    }

    private static bool TestPlaceMet(ContractParameter p, VesselObservation v) =>
        string.Equals(v.Body, p.Body, StringComparison.Ordinal) && SituationMeets(v.Situation, p.TestSituation);

    /// <summary>
    /// True when a vessel in <paramref name="actual"/> meets a requirement of <paramref name="asked"/>: the same situation, or, for a landed requirement,
    /// standing at the launch site (a pad or runway is on the ground). A launch-site requirement still takes only the launch site.
    /// </summary>
    public static bool SituationMeets(ContractSituation actual, ContractSituation? asked) =>
        asked is { } want && (actual == want || (want == ContractSituation.Landed && actual == ContractSituation.PreLaunch));

    private static string SituationWords(ContractSituation s) => s switch
    {
        ContractSituation.PreLaunch => Txt.Get("#PERI_l4_cp_s_prelaunch"),
        ContractSituation.Landed => Txt.Get("#PERI_l4_cp_s_landed"),
        ContractSituation.Splashed => Txt.Get("#PERI_l4_cp_s_splashed"),
        ContractSituation.Flying => Txt.Get("#PERI_l4_cp_s_flying"),
        ContractSituation.SubOrbital => Txt.Get("#PERI_l4_cp_s_suborbital"),
        ContractSituation.Orbiting => Txt.Get("#PERI_l4_cp_s_orbiting"),
        _ => Txt.Get("#PERI_l4_cp_s_escaping"),
    };

    /// <summary>Plan 2353: the shown name of a body for the player's text (a planet pack's display name); null: the internal name is shown. Text only.</summary>
    public Func<string, string>? ShownBodyName { get; set; }

    private static string PlaceWords(ContractSituation s, string? body, Func<string, string>? shownBody = null) =>
        s == ContractSituation.PreLaunch || string.IsNullOrEmpty(body) ? SituationWords(s) : Txt.Get("#PERI_l4_cp_at_body", SituationWords(s), shownBody?.Invoke(body) ?? body);

    /// <summary>"needs: splashed down at Kerbin, now flying": the place a test asks for against where the vessel is.</summary>
    private static string TestPlaceNote(ContractParameter p, VesselObservation v, Func<string, string>? shownBody = null) =>
        Txt.Get("#PERI_l4_cp_needs", PlaceWords(p.TestSituation ?? v.Situation, p.Body, shownBody), PlaceWords(v.Situation, v.Body, shownBody));

    /// <summary>
    /// Why <paramref name="v"/> cannot run the test of <paramref name="p"/> by hand now, the first unmet condition (the place, then the limits), or null when it can (the "Run test" action of a part that is not staged).
    /// </summary>
    public static string? TestRefusal(ContractParameter p, VesselObservation v, Func<string, string>? shownBody = null)
    {
        if (!TestPlaceMet(p, v))
            return TestPlaceNote(p, v, shownBody);
        return ConstraintsMet(p.Constraints, v, out var why) ? null : why;
    }

    /// <summary>"splashed down at Kerbin" or "at the launch site": the place a part test asks for, in words (plan 486: the situation row of the contracts panel).</summary>
    public static string TestPlaceText(ContractParameter p, Func<string, string>? shownBody = null) => PlaceWords(p.TestSituation ?? ContractSituation.Flying, p.Body, shownBody);

    /// <summary>
    /// Plan 486: which of a part test's conditions hold for <paramref name="v"/> right now, for the contracts panel to light green: the situation and body, the altitude limits, the speed limits and the air density.
    /// A family the parameter has no limit for reads as met. It says nothing of the activation (that is the parameter's own mark).
    /// </summary>
    public static TestLive LiveTest(ContractParameter p, VesselObservation v)
    {
        bool Family(string name)
        {
            var own = p.Constraints.Where(c => c.Type == name || c.Type == name + "ENV").ToList();
            return ConstraintsMet(own, v, out _);
        }

        return new TestLive(TestPlaceMet(p, v), Family("ALTITUDE"), Family("SPEED"), Family("DENSITY"));
    }

    /// <summary>The accepted contract's unfinished test of <paramref name="partName"/>, or null when none asks for it.</summary>
    public ContractParameter? ActiveTestFor(string partName) =>
        _book.ActiveContracts.SelectMany(c => c.Parameters).FirstOrDefault(p => p.Kind == ParameterKind.TestPart && p.State == ParameterState.Incomplete && ContractPartNames.Same(p.PartName, partName));

    /// <summary>
    /// The player ran the test of <paramref name="part"/> by hand on <paramref name="v"/> (the part's "Run test" action). Completes the accepted contract that tests the part when the vessel meets the parameters now;
    /// returns null then, or the reason it does not count (the contract stays open).
    /// </summary>
    public string? RunTest(VesselObservation v, PartRef part, double ut)
    {
        string? refusal = Txt.Get("#PERI_l4_cp_no_test");
        foreach (var c in _book.ActiveContracts.ToList())
        {
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.TestPart && p.State == ParameterState.Incomplete && ContractPartNames.Same(p.PartName, part.Name)).ToList())
            {
                var why = TestRefusal(p, v, ShownBodyName);
                if (why is null)
                {
                    MarkComplete(c, p, v.Name, ut);
                    _save?.Invoke();
                    return null;
                }
                refusal = why;
            }
        }
        return refusal;
    }

    /// <summary>
    /// Plan 507: parts that leave the vessel when they fire (decouplers, pylons) never stay in its activated set, so the once-a-second check cannot see them. The session calls this at the moment of activation with the
    /// vessel as it was just before the split; the test is judged against that vessel's situation, the one the conditions panel shows, not the debris the part becomes. Returns true when a test was completed.
    /// </summary>
    public bool OnPartsActivated(VesselObservation v, IEnumerable<PartRef> parts, double ut)
    {
        var done = false;
        foreach (var part in parts)
        {
            foreach (var c in _book.ActiveContracts.ToList())
            {
                foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.TestPart && p.State == ParameterState.Incomplete && ContractPartNames.Same(p.PartName, part.Name)).ToList())
                {
                    if (TestRefusal(p, v, ShownBodyName) is { } why)
                    {
                        p.Detail = Txt.Get("#PERI_l4_cp_t_but", why);
                        continue;
                    }
                    MarkComplete(c, p, v.Name, ut);
                    done = true;
                }
            }
        }
        if (done)
            _save?.Invoke();
        return done;
    }

    /// <summary>True when every limit holds for the vessel; otherwise <paramref name="why"/> names the first that does not (<c>docs/36</c> section 4.4: the plain and the environment variants are read alike, <c>[H]</c>).</summary>
    public static bool ConstraintsMet(IReadOnlyList<ParamConstraint> constraints, VesselObservation v, out string why)
    {
        why = "";
        foreach (var c in constraints)
        {
            if (c.Number is not double limit)
                continue;
            double value;
            string name;
            switch (c.Type)
            {
                case "ALTITUDE":
                case "ALTITUDEENV":
                    value = v.AltitudeMetres;
                    name = Txt.Get("#PERI_l4_cp_c_altitude");
                    break;
                case "SPEED":
                case "SPEEDENV":
                    value = v.SpeedMetresPerSecond;
                    name = Txt.Get("#PERI_l4_cp_c_speed");
                    break;
                case "DENSITY":
                    value = v.AirDensity;
                    name = Txt.Get("#PERI_l4_cp_c_density");
                    break;
                default:
                    continue;
            }
            var ok = c.Test == "GT" ? value > limit : c.Test == "LT" ? value < limit : true;
            if (!ok)
            {
                why = Txt.Get(c.Test == "GT" ? "#PERI_l4_cp_c_not_above" : "#PERI_l4_cp_c_not_below", name, value.ToString("0.##", Inv), limit.ToString("0.##", Inv));
                return false;
            }
        }
        return true;
    }

    private void MarkComplete(Contract c, ContractParameter p, string? by, double ut)
    {
        if (p.State != ParameterState.Incomplete)
            return;
        p.State = ParameterState.Complete;
        p.MetBy = by;
        p.Detail = null;
        Raise(ContractNoticeKind.ParameterComplete, c, p);
        if (c.State == ContractState.Active && c.Parameters.All(q => q.State == ParameterState.Complete))
            Complete(c, ut);
    }

    private void MarkFailed(Contract c, ContractParameter p, double ut, string detail)
    {
        if (p.State != ParameterState.Incomplete)
            return;
        p.State = ParameterState.Failed;
        p.Detail = detail;
        Raise(ContractNoticeKind.ParameterFailed, c, p, detail: detail);
        Fail(c, ut, ContractState.Failed, p, detail);
    }

    // ---- discrete events --------------------------------------------------------------------------------------------------------------

    /// <summary>A flag was planted at <paramref name="body"/>.</summary>
    public void OnFlagPlanted(string body, double ut)
    {
        ReachMilestone("Flag:" + body, body, ut);
        ConfigMark("PlantFlag", ut);
        foreach (var c in _book.ActiveContracts.ToList())
        {
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.PlantFlag && p.State == ParameterState.Incomplete && p.Body == body).ToList())
                MarkComplete(c, p, null, ut);
        }
        _save?.Invoke();
    }

    /// <summary>Science from <paramref name="body"/> reached the ledger (transmitted or recovered), taken in <paramref name="scope"/>.</summary>
    public void OnScience(string body, ScienceScope? scope, double ut, string? subjectId = null, string? experimentId = null, double value = 0.0, string? source = null)
    {
        ReachMilestone("Science:" + body, body, ut);
        // Plan 783: field research asks for results of a subject (experiment, body, situation and biome), whatever the scope: the subject id carries all of it.
        // Plan 1080: a line made now measures the science the results gain (the value of each, a transmission at its loss) against the line's worth; one saved before is done by any result.
        if (subjectId is { Length: > 0 })
        {
            foreach (var c in _book.ActiveContracts.ToList())
            {
                foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.ResearchSubject && p.State == ParameterState.Incomplete && string.Equals(p.SubjectId, subjectId, StringComparison.Ordinal)).ToList())
                {
                    if (p.MeasuresGain)
                    {
                        p.Gained += System.Math.Max(0.0, value);
                        if (p.Gained + 1e-9 < (p.Amount ?? 0.0))
                            continue;
                    }
                    MarkComplete(c, p, null, ut);
                }
            }
        }
        // Plan 1120: a comet sample (the experiment of an orbit type) transmitted or recovered completes a comet sample contract of that type.
        if (experimentId is { Length: > 0 })
        {
            foreach (var c in _book.ActiveContracts.ToList())
            {
                foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.SampleComet && p.State == ParameterState.Incomplete && p.CometType is { } type
                    && string.Equals(experimentId, Periapsis.Sim.SpaceObjects.CometRules.SampleExperimentId(type), StringComparison.Ordinal)
                    // Plan 1456: a contract that names its comet takes a sample of that comet; a result that names none (a save from before) still counts by orbit type.
                    && (p.CometName is not { Length: > 0 } named || source is not { Length: > 0 } || string.Equals(named, source, StringComparison.Ordinal))).ToList())
                    MarkComplete(c, p, null, ut);
            }
        }
        if (scope is null)
        {
            _save?.Invoke();
            return;
        }
        foreach (var c in _book.ActiveContracts.ToList())
        {
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.ReturnScience && p.State == ParameterState.Incomplete && p.Body == body && p.Scope == scope).ToList())
            {
                // Plan 789: a contract of R results (its Count) needs R different experiments there; one without a count (an older save) takes any result. A result that names no experiment counts as one of its own.
                if (p.Count is > 1)
                {
                    var key = experimentId is { Length: > 0 } ? experimentId : "?" + p.Results.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!p.Results.Contains(key, StringComparer.Ordinal))
                        p.Results.Add(key);
                    if (p.Results.Count < p.Count)
                        continue;
                }
                MarkComplete(c, p, null, ut);
            }
        }
        _save?.Invoke();
    }

    /// <summary>A vessel was recovered with <paramref name="crew"/> aboard: a rescue whose person is among them is complete, and so is a tour whose tourists all are.</summary>
    public void OnRecovered(IReadOnlyList<string> crew, string vessel, double ut, IReadOnlyList<string>? partIds = null)
    {
        foreach (var c in _book.ActiveContracts.ToList())
        {
            // Plan 609: a stranded part is home when the vessel recovered holds its part (it may have been docked or grabbed on the way) or is its own craft.
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.RecoverPart && p.State == ParameterState.Incomplete
                && ((c.SpawnedPartId is { } id && partIds is not null && partIds.Contains(id)) || (c.SpawnedPartId is null && c.SpawnedPartVessel is { } own && string.Equals(own, vessel, StringComparison.Ordinal)))).ToList())
                MarkComplete(c, p, vessel, ut);
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.RescuePerson && p.State == ParameterState.Incomplete && p.PersonName is { } who && crew.Contains(who)).ToList())
                MarkComplete(c, p, vessel, ut);
            // The tour comes home last: every visit has to be done first.
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.ReturnPeople && p.State == ParameterState.Incomplete && p.People.Count > 0 && p.People.All(crew.Contains)).ToList())
            {
                // Plan 744: a tourist comes home once that tourist's own visits are done, whatever the other tourists of the contract have done or whether they flew along.
                if (c.Parameters.Where(q => q != p && q.Kind != ParameterKind.ReturnPeople && (q.People.Count == 0 || q.People.Any(p.People.Contains))).All(q => q.State == ParameterState.Complete))
                    MarkComplete(c, p, vessel, ut);
            }
        }
        _save?.Invoke();
    }

    /// <summary>
    /// An experiment was run on <paramref name="vessel"/> (plan 426): a survey waypoint that asks for it and that the vessel is at, in its band, is complete. <paramref name="vessel"/> is null when the game cannot
    /// say where the vessel is, and nothing counts then.
    /// </summary>
    public void OnExperiment(string experimentId, VesselObservation? vessel, double ut)
    {
        if (vessel is null || string.IsNullOrEmpty(experimentId))
            return;
        var changed = false;
        foreach (var c in _book.ActiveContracts.ToList())
        {
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.SurveyPoint && p.State == ParameterState.Incomplete && string.Equals(p.ExperimentId, experimentId, StringComparison.Ordinal)).ToList())
            {
                if (WaypointMet(p, vessel, out var why))
                {
                    MarkComplete(c, p, vessel.Name, ut);
                    changed = true;
                }
                else if (why is not null && p.Detail != why && string.Equals(p.Body, vessel.Body, StringComparison.Ordinal))
                {
                    p.Detail = why;
                    changed = true;
                }
            }
        }
        if (changed)
            _save?.Invoke();
    }

    /// <summary>
    /// Plan 609: a vessel was thrown away or lost with <paramref name="partIds"/> aboard: a stranded part recovery whose part was among them fails. Called before the contract's own clean-up, so the part's craft is not
    /// removed a second time.
    /// </summary>
    public void OnPartsLost(IReadOnlyList<string> partIds, double ut)
    {
        ConfigMark("VesselDestroyed", ut);
        foreach (var c in _book.ActiveContracts.ToList())
        {
            if (c.SpawnedPartId is not { } id || !partIds.Contains(id))
                continue;
            c.SpawnedPartId = null;
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.RecoverPart && p.State == ParameterState.Incomplete).ToList())
                MarkFailed(c, p, ut, p.PartName is { } lostPart ? Txt.Get("#PERI_l4_cp_lost", lostPart) : Txt.Get("#PERI_l4_cp_part_lost"));
        }
        _save?.Invoke();
    }

    /// <summary>People were lost (died with their vessel, or their vessel was terminated): a rescue of one of them fails.</summary>
    public void OnPersonLost(IReadOnlyList<string> names, double ut)
    {
        foreach (var c in _book.ActiveContracts.ToList())
        {
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.RescuePerson && p.State == ParameterState.Incomplete && p.PersonName is { } who && names.Contains(who)).ToList())
                MarkFailed(c, p, ut, Txt.Get("#PERI_l4_cp_lost", p.PersonName ?? ""));
            foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.ReturnPeople && p.State == ParameterState.Incomplete && p.People.Any(names.Contains)).ToList())
                MarkFailed(c, p, ut, Txt.Get("#PERI_l4_cp_lost", p.People.First(names.Contains)));
        }
        _save?.Invoke();
    }
}
