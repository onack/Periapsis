// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;

namespace Periapsis.Sim.Presentation;

/// <summary>The three lists of Mission Control (plan 422).</summary>
public enum MissionControlTab
{
    Available,

    Active,

    Archive,
}

/// <summary>One line of a list: the title, the issuer, the type, a chip with the deadline or the outcome.</summary>
/// <param name="Number">Plan 484: the contract's short number (0 for a milestone).</param>
/// <param name="Stars">Plan 484: the difficulty as one to three stars (<see cref="ContractPrestigeRules.Stars"/>).</param>
public sealed record MissionControlRow(int Id, string Title, string Agent, string Type, ContractState State, ContractPrestige Prestige, string Chip, bool IsMilestone, string LogoUrl = "", int Number = 0, int Stars = 1)
{
    /// <summary>Plan 484: "#7 Survey near Highlands", the title with the contract's number.</summary>
    public string NumberedTitle => Number > 0 ? "#" + Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + Title : Title;
}

/// <summary>One parameter of a contract as the screens write it: a mark ("[x]", "[ ]", "[!]"), the line, and the lines under it (orbit values, limits, the live note).</summary>
/// <param name="ContractId">Plan 484: the contract it belongs to (0 when the parameter was written alone).</param>
/// <param name="ParameterId">Plan 484: its id in the contract.</param>
/// <param name="IsWaypoint">Plan 484: an open survey waypoint, which can be made the target.</param>
/// <param name="Conditions">Plan 486: the conditions the parameter is made of that the contracts panel can light up (a part test's situation, altitude, speed and air density; an orbit's apoapsis, periapsis and inclination); the same text as lines of <see cref="Lines"/> are the ones shown here instead.</param>
/// <param name="LiveMet">Plan 486: a situation goal that the vessel meets right now (the row turns green; always false when no live vessel was given).</param>
public sealed record MissionControlParameter(ParameterState State, string Mark, string Text, IReadOnlyList<string> Lines, int ContractId = 0, int ParameterId = 0, bool IsWaypoint = false, IReadOnlyList<MissionControlCondition>? Conditions = null, bool LiveMet = false)
{
    /// <summary>The conditions, never null.</summary>
    public IReadOnlyList<MissionControlCondition> ConditionRows => Conditions ?? Array.Empty<MissionControlCondition>();
}

/// <summary>Plan 486: one condition row of a parameter and whether it holds now (a completed parameter's conditions all read as met).</summary>
public sealed record MissionControlCondition(string Text, bool Met);

/// <summary>One line of the reward panel: a label and the funds, science and reputation that go with it ("-" for none).</summary>
public sealed record MissionControlRewardRow(string Label, string Funds, string Science, string Reputation);

/// <summary>Everything the detail pane shows for a contract, and what its buttons may do (<c>AcceptRefusal</c> and the notes are the words under or on them).</summary>
public sealed record MissionControlDetail(
    int Id,
    string Title,
    string Agent,
    string Type,
    string Prestige,
    ContractState State,
    string Briefing,
    string? Outcome,
    IReadOnlyList<MissionControlParameter> Parameters,
    IReadOnlyList<string> Deadlines,
    IReadOnlyList<MissionControlRewardRow> Rewards,
    bool CanAccept,
    string? AcceptRefusal,
    bool CanDecline,
    string DeclineNote,
    bool CanCancel,
    string CancelNote,
    string LogoUrl = "",
    int Number = 0,
    int Stars = 1,
    bool HasWaypoints = false)
{
    /// <summary>Plan 484: "#7 Survey near Highlands".</summary>
    public string NumberedTitle => Number > 0 ? "#" + Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + Title : Title;
}

/// <summary>
/// The view model of Mission Control and the in-flight tracker (plan 422): lists with sorting and a type filter, the detail of one contract with its parameters, deadlines and reward panel, the penalty
/// previews and refusals, and the active-count line. It holds no state of its own beyond the tab and the filter; the contracts are the session's engine's. Words are the install's dictionary (through the
/// session's <see cref="ContractTexts"/>) where it has them.
/// </summary>
public sealed class MissionControlModel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly DemoFreePlaySession _session;

    public MissionControlModel(DemoFreePlaySession session) => _session = session;

    public MissionControlTab Tab { get; set; } = MissionControlTab.Available;

    /// <summary>The contract type shown (a type name such as <c>Flag</c>), or null for all.</summary>
    public string? TypeFilter { get; set; }

    private ContractTexts Texts => _session.ContractTexts;

    private ContractEngine Engine => _session.Contracts!;

    /// <summary>True in a career game with a contracts engine.</summary>
    public bool Available => _session.ContractsActive;

    /// <summary>Why the screen has nothing to show (a game without contracts, a building level that runs none), or null.</summary>
    public string? BlockedText
    {
        get
        {
            if (!_session.ContractsActive)
                return Periapsis.Data.Localization.OwnText.Get("#PERI_mc_no_contracts");
            if (_session.ActiveContractLimit is 0)
            {
                var level = _session.Facilities?.LevelOf(FacilityBuildings.MissionControl) ?? 1;
                return Periapsis.Data.Localization.OwnText.Get("#PERI_mc_level_low", level.ToString(Inv));
            }
            return null;
        }
    }

    /// <summary>"Active contracts: 2 (at most 4)".</summary>
    public string LimitLine
    {
        get
        {
            if (!_session.ContractsActive)
                return "";
            var active = Engine.ActiveCount.ToString(Inv);
            return _session.ActiveContractLimit is int max ? Periapsis.Data.Localization.OwnText.Get("#PERI_mc_limit_max", active, max.ToString(Inv)) : Periapsis.Data.Localization.OwnText.Get("#PERI_mc_limit", active);
        }
    }

    public static string TypeLabel(string type) => type switch
    {
        ContractTypes.Recovery => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_type_rescue"),
        ContractTypes.Progression => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_type_milestone"),
        ContractTypes.Explore => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_type_exploration"),
        ContractTypes.Base => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_type_outpost"),
        _ => type,
    };

    /// <summary>The tab's name in the install's words.</summary>
    public string TabLabel(MissionControlTab tab) => Texts.Render(tab switch
    {
        MissionControlTab.Available => ContractTextKeys.AvailableTab,
        MissionControlTab.Active => ContractTextKeys.ActiveTab,
        _ => ContractTextKeys.ArchivedTab,
    });

    /// <summary>Plan 484: the list a contract is in now (offered: Available, accepted: Active, finished: Archive), or null when it is gone. The tracking station's "Open in Mission Control" shows that list.</summary>
    public MissionControlTab? TabOf(int contractId)
    {
        if (!_session.ContractsActive || Engine.Book.Find(contractId) is not { } c)
            return null;
        return c.State switch
        {
            ContractState.Offered => MissionControlTab.Available,
            ContractState.Active => MissionControlTab.Active,
            _ => MissionControlTab.Archive,
        };
    }

    /// <summary>The type names that occur in the current tab, for the filter.</summary>
    public IReadOnlyList<string> TypesInTab() => Source(Tab).Select(c => c.TypeName).Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToList();

    private IEnumerable<Contract> Source(MissionControlTab tab) => !_session.ContractsActive
        ? Enumerable.Empty<Contract>()
        : tab switch
        {
            MissionControlTab.Available => Engine.Offered,
            MissionControlTab.Active => Engine.Active,
            _ => Engine.Archive,
        };

    /// <summary>The tab's rows, filtered by type and sorted (offers by when they go away, active contracts by deadline, the archive newest first).</summary>
    public IReadOnlyList<MissionControlRow> Rows()
    {
        IEnumerable<Contract> list = Source(Tab);
        if (TypeFilter is { } filter)
            list = list.Where(c => c.TypeName == filter);
        list = Tab switch
        {
            MissionControlTab.Available => list.OrderBy(c => c.ExpireUt ?? double.MaxValue).ThenBy(c => c.Id),
            MissionControlTab.Active => list.OrderBy(c => c.DeadlineUt ?? double.MaxValue).ThenBy(c => c.Id),
            _ => list.OrderByDescending(c => c.FinishedUt ?? 0.0).ThenByDescending(c => c.Id),
        };
        return list.Select(RowOf).ToList();
    }

    private MissionControlRow RowOf(Contract c) => new(c.Id, TitleOf(c), AgentTitle(c), TypeLabel(c.TypeName), c.State, c.Prestige, ChipOf(c), c.IsMilestone, LogoOf(c), c.Number, ContractPrestigeRules.Stars(c.Prestige));

    /// <summary>The issuing agency's logo as the install names it (a path under <c>GameData</c> without the extension), or empty for a milestone or an agency with none (plan 426).</summary>
    public string LogoOf(Contract c)
    {
        if (c.IsMilestone || string.IsNullOrEmpty(c.Agent))
            return "";
        var url = _session.ContractCatalogue?.FindAgent(c.Agent)?.LogoUrl ?? "";
        return string.Equals(url, "none", StringComparison.OrdinalIgnoreCase) ? "" : url;
    }

    /// <summary>The offer list marks every row it shows as seen (the weights read it).</summary>
    public void MarkListed()
    {
        if (Tab != MissionControlTab.Available || !_session.ContractsActive)
            return;
        foreach (var c in Engine.Offered)
            Engine.MarkSeen(c.Id);
    }

    public string TitleOf(Contract c) => Texts.Render(c.TitleKey, c.TitleArgs);

    private string AgentTitle(Contract c)
    {
        if (string.IsNullOrEmpty(c.Agent))
            return Periapsis.Data.Localization.OwnText.Get("#PERI_mc_agent_default");
        var agent = _session.ContractCatalogue?.FindAgent(c.Agent);
        return agent is null ? c.Agent : Texts.Render(agent.TitleKey) is { Length: > 0 } title && title != agent.TitleKey ? title : c.Agent;
    }

    private string Now(double ut) => TrackingStationModel.FormatUniversalTime(ut);

    private string ChipOf(Contract c)
    {
        var ut = _session.UniversalTime;
        switch (c.State)
        {
            case ContractState.Offered:
                return c.ExpireUt is double e ? Texts.Render(ContractTextKeys.ExpiresLabel) + " " + Span(e - ut) : "";
            case ContractState.Active:
                return c.DeadlineUt is double d ? (d - ut <= 0 ? Periapsis.Data.Localization.OwnText.Get("#PERI_mc_overdue") : Texts.Render(ContractTextKeys.DeadlineLabel) + " " + Span(d - ut)) : "";
            default:
                return StateWord(c.State);
        }
    }

    private static string Span(double seconds) => HudText.FormatSpan(System.Math.Max(0.0, seconds));

    public string StateWord(ContractState state) => state switch
    {
        ContractState.Completed => Texts.Render(ContractTextKeys.CompletedTab),
        ContractState.Failed => Texts.Render(ContractTextKeys.FailedTab),
        ContractState.Cancelled => Texts.Render(ContractTextKeys.CancelledTab),
        ContractState.Declined => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_declined"),
        ContractState.Withdrawn => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_withdrawn"),
        ContractState.DeadlineExpired => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_deadline_passed"),
        ContractState.Active => Texts.Render(ContractTextKeys.ActiveTab),
        _ => Texts.Render(ContractTextKeys.AvailableTab),
    };

    // ---- parameters ---------------------------------------------------------------------------------------------------------------------

    private static string Mark(ParameterState state) => state switch
    {
        ParameterState.Complete => "[x]",
        ParameterState.Failed => "[!]",
        _ => "[ ]",
    };

    private static string Metres(double value) => value.ToString("N0", Inv);

    /// <summary>Plan 484: <see cref="ParameterOf(ContractParameter)"/> with the contract and parameter ids and whether it is a survey waypoint still to do (the screens' "Set as target" row).</summary>
    public MissionControlParameter ParameterOf(Contract c, ContractParameter p, VesselObservation? live = null)
    {
        var shown = ParameterOf(p, live) with { ContractId = c.Id, ParameterId = p.Id, IsWaypoint = !c.IsFinished && p.Kind == ParameterKind.SurveyPoint && p.State == ParameterState.Incomplete && p.Latitude is not null };
        if (p.Kind != ParameterKind.SurveyPoint)
            return shown;
        // Plan 484: the site's place in the contract and where it is (the map shows where, a list does not).
        var sites = c.Parameters.Where(x => x.Kind == ParameterKind.SurveyPoint).ToList();
        var lines = new List<string> { Txt.Get("#PERI_mcm_site_of", (sites.IndexOf(p) + 1).ToString(Inv), sites.Count.ToString(Inv)) + (c.Number > 0 ? " (" + c.Number.ToString(Inv) + "-" + (sites.IndexOf(p) + 1).ToString(Inv) + ")" : "") };
        if (_session.SurveyPlaceText(p) is { Length: > 0 } place)
            lines.Add(place);
        lines.AddRange(shown.Lines);
        // Plan 486: the biome of the site is a requirement row of its own, lit while the vessel is in that biome (the place line above keeps the words).
        var rows = shown.ConditionRows.ToList();
        if (_session.SurveyBiomeOf(p) is { } biome)
            rows.Add(new MissionControlCondition("Biome: " + biome, p.State == ParameterState.Complete || (live?.Biome is { } here && string.Equals(here, biome, StringComparison.Ordinal))));
        return shown with { Lines = lines, Conditions = rows };
    }

    /// <summary>Plan 1488: the title of a parameter's experiment (its own, else the catalogue's), or null when none is known: the raw id is not shown.</summary>
    private string? ExperimentName(ContractParameter p) =>
        p.ExperimentTitle is { Length: > 0 } own ? own
        : p.ExperimentId is { Length: > 0 } id && _session.ScienceExperiments?.Find(id)?.Title is { Length: > 0 } title ? title
        : null;

    /// <summary>Plan 1488: true when the condition rows already say what the experiment is (EVA report and surface sample need a person outside, crew report needs crew).</summary>
    public static bool ExperimentImpliedBySituation(ContractParameter p) => p.ExperimentId switch
    {
        "evaReport" or "surfaceSample" => p.NeedsEva,
        "crewReport" => p.NeedsEva || p.NeedsCrew,
        _ => false,
    };

    /// <summary>A parameter as written: its line, then the orbit values, the limits of a test and the live note.</summary>
    public MissionControlParameter ParameterOf(ContractParameter p, VesselObservation? live = null)
    {
        var lines = new List<string>();
        var conditions = new List<MissionControlCondition>();
        var liveMet = false;
        var done = p.State == ParameterState.Complete;
        switch (p.Kind)
        {
            case ParameterKind.ReachOrbit:
            {
                // Plan 486: each limit is a condition that lights up while the vessel's orbit is inside it (the satellite's own check, one tolerance).
                var match = live is null || done || !_session.ContractsActive ? null : Engine.OrbitMatchOf(p, live);
                if (p.ApoapsisAltitude is double ap)
                {
                    lines.Add(Texts.Render(ContractTextKeys.ApoapsisLine, new[] { "", Metres(ap), "" }).Trim() + AboveSeaLevel);
                    conditions.Add(new MissionControlCondition(lines[^1], done || match is { ApoapsisOk: true }));
                }
                if (p.PeriapsisAltitude is double pe)
                {
                    lines.Add(Texts.Render(ContractTextKeys.PeriapsisLine, new[] { "", Metres(pe), "" }).Trim() + AboveSeaLevel);
                    conditions.Add(new MissionControlCondition(lines[^1], done || match is { PeriapsisOk: true }));
                }
                if (p.InclinationDegrees is double inc)
                {
                    lines.Add(Txt.Get("#PERI_mcm_incl", inc.ToString("0.#", Inv), (p.AngleTolerance ?? 0.0).ToString("0.#", Inv)));
                    conditions.Add(new MissionControlCondition(lines[^1], done || match is { InclinationOk: true }));
                }
                break;
            }
            case ParameterKind.SurveyPoint:
                if (p.SiteName is { } site)
                    lines.Add(Texts.Text(site) + " (" + (p.Latitude ?? 0.0).ToString("0.000", Inv) + ", " + (p.Longitude ?? 0.0).ToString("0.000", Inv) + ")");
            {
                // Plan 900: every condition of the survey is a row of its own, ticked live from the vessel flown (the experiment itself is the parameter's own mark: it ticks when it has been run in place).
                var asked = live is not null && !done && _session.ContractsActive ? live : null;
                var distance = asked is null ? null : ContractEngine.WaypointDistance(p, asked);
                var sameBody = asked is not null && string.Equals(p.Body, asked.Body, StringComparison.Ordinal);
                conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_at", _session.ShownBody(p.Body ?? ItsBody)), done || sameBody));
                conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_within", Metres(p.RangeMetres ?? 0.0)), done || (sameBody && distance is double d0 && d0 <= (p.RangeMetres ?? 0.0))));
                conditions.Add(new MissionControlCondition(BandWords(p), done || (asked is not null && ContractEngine.InBand(p, asked))));
                if (p.NeedsEva)
                    conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_run_eva"), done || (asked is not null && asked.IsPerson)));
                else if (p.NeedsCrew)
                    conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_crew_aboard"), done || (asked is not null && asked.Crew.Count > 0)));
                // Plan 1488: an experiment the situation implies (an EVA report on EVA, a surface sample on EVA, a crew report with crew) is not a row of its own, and a raw experiment id is never shown.
                if (!ExperimentImpliedBySituation(p) && ExperimentName(p) is { } experimentName)
                    conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_run_exp", Texts.Text(experimentName)), done));
                break;
            }
            case ParameterKind.BuildVessel:
            {
                // Plan 756: every requirement is a line of its own with its own mark, read live against the vessel the player flies: the craft's own lines (type, seats, port, power, antenna) hold on the pad,
                // and only the place line waits for the flight. A vessel that was there when the contract was accepted counts for none of them (a new vessel is asked for).
                // Plan 771: the lines read the vessel as it is, also one that was flying at the accept (those ticked nothing, so the owner's craft in orbit showed no green); completion still asks for a new vessel, and a note says so.
                var asked = live is not null && !done && _session.ContractsActive ? live : null;
                // Plan 783: an expansion names the vessel to enlarge, and that vessel was there before.
                if (p.ExpandKey is not null)
                    lines.Add(Txt.Get("#PERI_mcm_enlarge", p.ExpandName ?? Txt.Get("#PERI_mcm_the_vessel")) + (asked is not null && !string.Equals(asked.Key, p.ExpandKey, StringComparison.Ordinal) ? " " + Txt.Get("#PERI_mcm_other_vessel") : ""));
                else if (asked is not null && p.Excluded.Contains(asked.Key))
                    lines.Add(Txt.Get("#PERI_mcm_was_flying"));
                void Requirement(string text, Func<VesselObservation, bool> holds)
                {
                    lines.Add(text);
                    conditions.Add(new MissionControlCondition(text, done || (asked is not null && holds(asked))));
                }
                Requirement(Txt.Get("#PERI_mcm_vessel_type", (p.VesselType ?? Txt.Get("#PERI_mcm_vessel_word")).ToLowerInvariant()), v => ContractEngine.BuildTypeMet(p, v));
                Requirement(Txt.Get("#PERI_mcm_crew_cap", (p.Count ?? 0).ToString(Inv)), v => ContractEngine.BuildCrewMet(p, v));
                foreach (var capability in p.Capabilities)
                {
                    var wanted = capability;
                    // Plan 783: the mobile outpost's line is the install's own text; the asteroid station's is ours.
                    Requirement(capability == ContractCapabilities.Asteroid ? Txt.Get("#PERI_mcm_incl_asteroid") : Texts.Render(CapabilityKey(capability)), v => v.Can(wanted));
                }
                Requirement(Txt.Get(p.Goal == SituationGoal.Landed ? "#PERI_mcm_landed_at" : "#PERI_mcm_in_orbit_of", _session.ShownBody(p.Body ?? ItsBody)), v => ContractEngine.BuildPlaceMet(p, v));
                break;
            }
            case ParameterKind.ResearchSubject:
                // Plan 783: what to gather, where, and how much science it is worth (the contract's own subject, not the vessel's place).
                // Plan 900: the experiment and the place are the two conditions; both are met by the result that is gathered, so they tick with the parameter.
                if (ExperimentName(p) is { } subjectName)
                {
                    lines.Add(Txt.Get("#PERI_mcm_experiment", subjectName));
                    conditions.Add(new MissionControlCondition(lines[^1], done));
                }
                lines.Add(Txt.Get("#PERI_mcm_situation", (p.SiteName ?? "?") + (p.BiomeName is { Length: > 0 } biomeName ? ", " + biomeName : "")));
                conditions.Add(new MissionControlCondition(lines[^1], done));
                if (p.Amount is double need && p.MeasuresGain)
                    lines.Add(Txt.Get("#PERI_mcm_gained", System.Math.Min(done ? need : p.Gained, need).ToString("0.#", Inv), need.ToString("0.#", Inv)));
                else if (p.Amount is double worth)
                    lines.Add(Txt.Get("#PERI_mcm_worth", worth.ToString("0.#", Inv)));
                break;
            case ParameterKind.ReturnScience when p.Count is > 1:
                // Plan 789: the stars are how many different experiments; the line counts the ones seen.
                lines.Add(Txt.Get("#PERI_mcm_diff_exp", System.Math.Min(done ? p.Count!.Value : p.Results.Count, p.Count!.Value).ToString(Inv), p.Count.Value.ToString(Inv)));
                conditions.Add(new MissionControlCondition(lines[^1], done)); // plan 900
                break;
            case ParameterKind.RescuePerson:
            {
                // Plan 900: the person has to be aboard the vessel flown (live), and then to be brought home alive (the parameter's own mark).
                var rescuer = live is not null && !done && _session.ContractsActive ? live : null;
                conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_person_aboard", p.PersonName ?? Txt.Get("#PERI_mcm_the_person")), done || (rescuer is not null && p.PersonName is { } who && rescuer.Crew.Contains(who))));
                conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_home_alive"), done));
                break;
            }
            case ParameterKind.DeliverAsteroid:
            {
                // Plan 790: the rock held, then the place; each lit from the vessel flown. A rock held at the accept does not count (a new one is asked for).
                var askedFor = live is not null && !done && _session.ContractsActive ? live : null;
                var rockText = Txt.Get("#PERI_mcm_holding_rock", Periapsis.Sim.SpaceObjects.SpaceObjectRules.Letter(p.RockClass ?? 0).ToString());
                lines.Add(rockText);
                conditions.Add(new MissionControlCondition(rockText, done || (askedFor is not null && askedFor.HoldsRock(p.RockClass ?? 0))));
                // Plan 1120: a solar ejection asks for an escape trajectory from the star, not a place at a body.
                var ejection = p.Ejection == true;
                var placeText = ejection ? Txt.Get("#PERI_mcm_escape", p.Body is { } escapeBody ? _session.ShownBody(escapeBody) : Txt.Get("#PERI_mcm_the_star")) : Txt.Get(p.Goal == SituationGoal.Landed ? "#PERI_mcm_landed_at" : "#PERI_mcm_in_orbit_of", _session.ShownBody(p.Body ?? ItsBody));
                lines.Add(placeText);
                conditions.Add(new MissionControlCondition(placeText, done || (askedFor is not null && (ejection ? ContractEngine.EjectedMet(p, askedFor) : ContractEngine.BuildPlaceMet(p, askedFor)))));
                break;
            }
            case ParameterKind.MapAsteroids:
                // Plan 790: the survey's progress (the engine's note) is the line; the class asked is in the title. Plan 1120: and the orbit limit of the inclination and eccentricity variants.
                lines.Add(Txt.Get("#PERI_mcm_found", System.Math.Min(p.Mapped, p.Count ?? 0).ToString(Inv), (p.Count ?? 0).ToString(Inv)) + (p.RockClass is int mapClass ? " " + Txt.Get("#PERI_mcm_found_class", Periapsis.Sim.SpaceObjects.SpaceObjectRules.Letter(mapClass).ToString()) : "")
                    + (p.MinInclination is double minInc ? " " + Txt.Get("#PERI_mcm_found_incl", minInc.ToString("0.##", Inv)) : "")
                    + (p.MinEccentricity is double minEcc ? " " + Txt.Get("#PERI_mcm_found_ecc", minEcc.ToString("0.###", Inv)) : "") + " " + Txt.Get("#PERI_mcm_found_telescope"));
                break;
            case ParameterKind.MapComets:
                lines.Add(Txt.Get("#PERI_mcm_found_comets", System.Math.Min(p.Mapped, p.Count ?? 0).ToString(Inv), (p.Count ?? 0).ToString(Inv)));
                break;
            case ParameterKind.SampleComet:
                lines.Add(Txt.Get("#PERI_mcm_sample_comet", p.CometType ?? ""));
                break;
            case ParameterKind.RecoverPart:
                // Plan 609: where the stranded part lies (the place is fixed when the contract is accepted).
                lines.Add(p.TestSituation == ContractSituation.Landed && p.Latitude is double strandedLat && p.Longitude is double strandedLon
                    ? Txt.Get("#PERI_mcm_left_ground", strandedLat.ToString("0.000", Inv), strandedLon.ToString("0.000", Inv))
                    : Txt.Get("#PERI_mcm_left_orbit"));
                break;
            case ParameterKind.ReachSituation when p.People.Count > 0:
            case ParameterKind.ReturnPeople:
            {
                // Plan 900: the people aboard and the place (a visit) or the way home (a return) are conditions of their own.
                var flown = live is not null && !done && _session.ContractsActive ? live : null;
                lines.Add(Txt.Get("#PERI_mcm_aboard_list", string.Join(", ", p.People)));
                conditions.Add(new MissionControlCondition(lines[^1], done || (flown is not null && p.People.All(name => flown.Crew.Contains(name)))));
                if (p.Kind == ParameterKind.ReachSituation)
                {
                    var place = GoalPlaceWords(p);
                    conditions.Add(new MissionControlCondition(place, done || (flown is not null && ContractEngine.GoalPlaceMet(p, flown))));
                }
                else
                {
                    conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_home_alive"), done));
                }
                break;
            }
            case ParameterKind.TestPart:
                // Plan 486: the situation is a row of its own beside the altitude and speed limits, and each lights up while it holds.
                var liveTest = live is null || done ? (TestLive?)null : ContractEngine.LiveTest(p, live);
                if (p.TestSituation is not null)
                    conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_situation", ContractEngine.TestPlaceText(p, _session.ShownBody)), done || liveTest is { Situation: true }));
                var altitude = Range(p.Constraints, "ALTITUDE");
                if (altitude is { } a)
                {
                    lines.Add(a);
                    conditions.Add(new MissionControlCondition(a, done || liveTest is { Altitude: true }));
                }
                var speed = Range(p.Constraints, "SPEED");
                if (speed is { } s)
                {
                    lines.Add(s);
                    conditions.Add(new MissionControlCondition(s, done || liveTest is { Speed: true }));
                }
                var density = p.Constraints.FirstOrDefault(c => c.Type == "DENSITY" && c.Test == "GT");
                if (density?.Number is double dn)
                {
                    lines.Add(Txt.Get("#PERI_mcm_density", dn.ToString("0.##", Inv)));
                    conditions.Add(new MissionControlCondition(lines[^1], done || liveTest is { Density: true }));
                }
                // Plan 900: the part has to be aboard the vessel flown, and then activated (by staging, or by hand) inside the limits: the activation is the parameter's own mark and ticks with it.
                if (p.PartName is { } testedPart)
                {
                    var title = _session.ContractsActive ? Engine.World()?.PartTitle(testedPart) ?? testedPart : testedPart;
                    var held = live is not null && !done && live.Parts.Any(r => ContractPartNames.Same(r.Name, testedPart));
                    conditions.Add(new MissionControlCondition(Txt.Get("#PERI_mcm_part_aboard", title), done || held));
                    conditions.Add(new MissionControlCondition(Txt.Get(p.UseStaging ? "#PERI_mcm_activate_stage" : "#PERI_mcm_activate"), done));
                }
                break;
        }
        if (p.Kind == ParameterKind.ReachSituation && live is not null && !done && ContractEngine.GoalMet(p, live))
            liveMet = true;
        // Plan 756: a part, a resource or a crew trait asked of the vessel is a line with its own mark, ticked from what the vessel the player flies holds (never from its type or its place).
        var companion = p.Kind is ParameterKind.HasPart or ParameterKind.HasResource or ParameterKind.HasCrewTrait;
        if (companion && live is not null && !done && _session.ContractsActive && ContractEngine.CompanionMetFor(p, live))
            liveMet = true;
        // The build's own lines say what is missing, and a companion that holds has nothing missing.
        if (!string.IsNullOrEmpty(p.Detail) && p.State == ParameterState.Incomplete && p.Kind != ParameterKind.BuildVessel && !(companion && liveMet))
            lines.Add(p.Detail!);
        return new MissionControlParameter(p.State, companion && liveMet ? "[x]" : Mark(p.State),Texts.Render(p.TitleKey, p.TitleArgs), lines, Conditions: conditions, LiveMet: liveMet);
    }

    private string GoalPlaceWords(ContractParameter p)
    {
        var body = _session.ShownBody(p.Body ?? ItsBody); // plan 2353: the shown name of the body
        return p.Goal switch
        {
            SituationGoal.Landed => Txt.Get("#PERI_mcm_landed_at", body),
            SituationGoal.Splashed => Txt.Get("#PERI_mcm_splashed_at", body),
            SituationGoal.Orbit => Txt.Get("#PERI_mcm_in_orbit_of", body),
            SituationGoal.Space => Txt.Get("#PERI_mcm_in_space_above", body),
            SituationGoal.Flying => Txt.Get("#PERI_mcm_flying_in", body),
            _ => Txt.Get("#PERI_mcm_inside_soi", body),
        };
    }

    private static string ItsBody => Txt.Get("#PERI_mcm_its_body");

    private static string CapabilityKey(string capability) => capability switch
    {
        ContractCapabilities.Antenna => ContractTextKeys.CapabilityAntenna,
        ContractCapabilities.DockingPort => ContractTextKeys.CapabilityDock,
        ContractCapabilities.Motorized => ContractTextKeys.MotorizedLine,
        _ => ContractTextKeys.CapabilityPower,
    };

    private static string BandWords(ContractParameter p) => p.Band switch
    {
        WaypointBand.Ground => Txt.Get("#PERI_mcm_band_ground"),
        WaypointBand.Low => Txt.Get("#PERI_mcm_band_low", Metres(p.BandThreshold ?? 0.0)) + AboveSeaLevel,
        _ => Txt.Get("#PERI_mcm_band_above", Metres(p.BandThreshold ?? 0.0)) + AboveSeaLevel,
    };

    /// <summary>Plan 900: every contract altitude is measured from sea level (the body's datum), never as radar height; a row that states one says so.</summary>
    public static string AboveSeaLevel => " " + Txt.Get("#PERI_mcm_asl");

    private string? Range(IReadOnlyList<ParamConstraint> constraints, string family)
    {
        var relevant = constraints.Where(c => c.Type == family || c.Type == family + "ENV").Where(c => c.Number is not null).ToList();
        if (relevant.Count == 0)
            return null;
        var low = relevant.Where(c => c.Test == "GT").Select(c => c.Number!.Value).DefaultIfEmpty(double.NaN).Max();
        var high = relevant.Where(c => c.Test == "LT").Select(c => c.Number!.Value).DefaultIfEmpty(double.NaN).Min();
        var altitude = family == "ALTITUDE";
        var reference = family == "ALTITUDE" ? AboveSeaLevel : ""; // plan 900
        if (!double.IsNaN(low) && !double.IsNaN(high))
            return Texts.Render(family == "ALTITUDE" ? ContractTextKeys.AltitudeRange : ContractTextKeys.SpeedRange, new[] { Metres(low), Metres(high) }).Trim() + reference;
        return !double.IsNaN(low)
            ? Txt.Get(altitude ? "#PERI_mcm_alt_above" : "#PERI_mcm_speed_above", Metres(low)) + reference
            : Txt.Get(altitude ? "#PERI_mcm_alt_below" : "#PERI_mcm_speed_below", Metres(high)) + reference;
    }

    // ---- detail -------------------------------------------------------------------------------------------------------------------------

    /// <summary>The detail of contract <paramref name="id"/>, or null when it is gone. Opening an offer's detail marks it read.</summary>
    public MissionControlDetail? DetailOf(int id)
    {
        if (!_session.ContractsActive || Engine.Book.Find(id) is not { } c)
            return null;
        if (c.State == ContractState.Offered)
            Engine.MarkRead(id);
        var preview = Engine.PreviewOf(c);
        var rows = new List<MissionControlRewardRow>();
        if (!c.IsMilestone || c.State == ContractState.Completed)
        {
            if (c.Rewards.AdvanceFunds > 0 && !c.IsMilestone)
                rows.Add(RewardRow(Texts.Render(ContractTextKeys.RewardAdvance), preview.Advance));
            rows.Add(RewardRow(Texts.Render(ContractTextKeys.RewardCompletion), preview.Completion));
            if (!c.IsMilestone)
            {
                rows.Add(RewardRow(Texts.Render(ContractTextKeys.RewardFailure), preview.Failure));
                rows.Add(c.State == ContractState.Active
                    ? RewardRow(Texts.Render(ContractTextKeys.CancelButton), preview.Cancel)
                    : RewardRow(Texts.Render(ContractTextKeys.RewardDecline), preview.Decline));
            }
        }
        var deadlines = new List<string>();
        var ut = _session.UniversalTime;
        if (c.State == ContractState.Offered && c.ExpireUt is double e)
            deadlines.Add(Texts.Render(ContractTextKeys.ExpiresLabel) + ": " + Now(e) + " (" + Span(e - ut) + ")");
        if (c.State is ContractState.Offered && c.DeadlineSeconds is double span)
            deadlines.Add(Texts.Render(ContractTextKeys.DeadlineLabel) + ": " + Txt.Get("#PERI_mcm_after_accept", Span(span)));
        if (c.State == ContractState.Active && c.DeadlineUt is double d)
            deadlines.Add(Texts.Render(ContractTextKeys.DeadlineLabel) + ": " + Now(d) + " (" + (d - ut <= 0 ? Txt.Get("#PERI_mcm_overdue") : Span(d - ut)) + ")");
        if (c.AcceptedUt is double accepted && !c.IsMilestone)
            deadlines.Add(Txt.Get("#PERI_mcm_accepted", Now(accepted)));
        if (c.FinishedUt is double finished)
            deadlines.Add(StateWord(c.State) + ": " + Now(finished));

        var acceptRefusal = c.State == ContractState.Offered ? Engine.AcceptRefusal(c) : null;
        var outcome = c.State == ContractState.Completed ? Texts.Render(c.CompleteKey, c.CompleteArgs) : null;
        var liveVessel = c.State == ContractState.Active ? _session.ContractObservationOfPrimary() : null; // plan 900: an accepted contract's conditions tick live in Mission Control too
        return new MissionControlDetail(
            c.Id, TitleOf(c), AgentTitle(c), TypeLabel(c.TypeName), c.Prestige.ToString(), c.State,
            Texts.Render(c.SynopsisKey, c.SynopsisArgs), outcome,
            c.Parameters.Select(p => ParameterOf(c, p, liveVessel)).ToList(), deadlines, rows,
            c.State == ContractState.Offered && acceptRefusal is null, acceptRefusal,
            c.State == ContractState.Offered, PenaltyNote("Declining", preview.Decline),
            c.State == ContractState.Active, PenaltyNote("Cancelling", preview.Cancel), LogoOf(c),
            c.Number, ContractPrestigeRules.Stars(c.Prestige), HasWaypoints(c));
    }

    /// <summary>Plan 484: true when the contract is offered or accepted and has a survey waypoint still to do (the tracking station can show it).</summary>
    public static bool HasWaypoints(Contract c) =>
        c.IsAlive && (ContractArea.Of(c) is not null // plan 793: a contract with a place (a biome and situation) shows it as an overlay in the station
            || c.Parameters.Any(p => p.State == ParameterState.Incomplete
            && ((p.Kind == ParameterKind.SurveyPoint && p.Latitude is not null) || (p.Kind == ParameterKind.ReachOrbit && p.PeriapsisAltitude is not null && p.ApoapsisAltitude is not null)
                // Plan 644: an accepted rescue shows its stranded vessel (an offer has none placed yet)
                || (c.State == ContractState.Active && ((p.Kind == ParameterKind.RescuePerson && !string.IsNullOrEmpty(c.SpawnedPerson)) || (p.Kind == ParameterKind.RecoverPart && !string.IsNullOrEmpty(c.SpawnedPartVessel))))))); // plan 636: a target orbit shows in the station too

    private static MissionControlRewardRow RewardRow(string label, AppliedReward r) =>
        new(label, Funds(r.Funds), Science(r.Science), Reputation(r.Reputation));

    /// <summary>Plan 2077: a reward row from a mod contract's figures, formatted as our own contracts' rows are.</summary>
    public static MissionControlRewardRow ModRewardRow(string label, double funds, double science, double reputation) =>
        new(label, Funds(funds), Science(science), Reputation(reputation));

    private static string Funds(double v) => System.Math.Abs(v) < 1e-9 ? "-" : (v > 0 ? "+" : "-") + System.Math.Abs(v).ToString("N0", Inv);

    private static string Science(double v) => System.Math.Abs(v) < 1e-9 ? "-" : (v > 0 ? "+" : "-") + System.Math.Abs(v).ToString("0.##", Inv);

    private static string Reputation(double v) => System.Math.Abs(v) < 1e-9 ? "-" : (v > 0 ? "+" : "-") + System.Math.Abs(v).ToString("0.##", Inv);

    /// <summary>"Declining costs 4 reputation." or "Declining costs nothing."</summary>
    public static string PenaltyNote(string verb, AppliedReward penalty)
    {
        var parts = new List<string>();
        if (penalty.Funds < -1e-9)
            parts.Add(Txt.Get("#PERI_mc_x_funds", System.Math.Abs(penalty.Funds).ToString("N0", Inv)));
        if (penalty.Reputation < -1e-9)
            parts.Add(Txt.Get("#PERI_mc_x_reputation", System.Math.Abs(penalty.Reputation).ToString("0.##", Inv)));
        var cost = parts.Count == 0 ? null : parts.Count == 1 ? parts[0] : Txt.Get("#PERI_mcm_and", parts[0], parts[1]);
        return verb switch
        {
            "Declining" => cost is null ? Txt.Get("#PERI_mcm_pen_decline_none") : Txt.Get("#PERI_mcm_pen_decline", cost),
            "Cancelling" => cost is null ? Txt.Get("#PERI_mcm_pen_cancel_none") : Txt.Get("#PERI_mcm_pen_cancel", cost),
            _ => cost is null ? verb + " costs nothing." : verb + " costs " + cost + ".",
        };
    }

    // ---- what the buttons do ------------------------------------------------------------------------------------------------------------

    /// <summary>Accepts an offer; the result line is the install's acceptance text on success, else the refusal.</summary>
    public string Accept(int id) => _session.AcceptContract(id) ?? Texts.Render(ContractTextKeys.AcceptedToast);

    public string Decline(int id) => _session.DeclineContract(id) ?? Txt.Get("#PERI_mcm_declined");

    public string Cancel(int id) => _session.CancelContract(id) ?? Txt.Get("#PERI_mcm_cancelled");

    // ---- the in-flight tracker ----------------------------------------------------------------------------------------------------------

    /// <summary>One active contract in the tracker: its title, its nearest deadline and its parameters with their live marks.</summary>
    public sealed record TrackerContract(int Id, string Title, string Chip, IReadOnlyList<MissionControlParameter> Parameters, int Stars = 1);

    /// <summary>The active contracts, nearest deadline first, for the tracker window. The title carries the contract's number (plan 484).</summary>
    public IReadOnlyList<TrackerContract> Tracker(bool live = false)
    {
        if (!_session.ContractsActive)
            return Array.Empty<TrackerContract>();
        // Plan 486: with <paramref name="live"/> the conditions are read against the vessel the player flies, so the panel can light them up.
        return Tracker(live ? _session.ContractObservationOfPrimary() : null);
    }

    /// <summary>Plan 771: the tracker read against <paramref name="observation"/> (the flown vessel, or the craft being built in the editor); null reads nothing.</summary>
    public IReadOnlyList<TrackerContract> Tracker(VesselObservation? observation)
    {
        if (!_session.ContractsActive)
            return Array.Empty<TrackerContract>();
        return Engine.Active.OrderBy(c => c.DeadlineUt ?? double.MaxValue).Select(c => new TrackerContract(c.Id, NumberedTitleOf(c), ChipOf(c), c.Parameters.Select(p => ParameterOf(c, p, observation)).ToList(), ContractPrestigeRules.Stars(c.Prestige))).ToList();
    }

    /// <summary>Plan 484: the title with the contract's number in front ("#7 Survey near Highlands"); the plain title for a contract with none.</summary>
    public string NumberedTitleOf(Contract c) => c.Number > 0 ? c.NumberText + " " + TitleOf(c) : TitleOf(c);

    /// <summary>A signature of what the tracker would draw, so the window rebuilds only when it changes.</summary>
    public string TrackerSignature(bool live = false) => TrackerSignature(Tracker(live));

    /// <summary>Plan 486: the signature of a tracker already built (the panel builds it once a refresh). It includes which conditions are met, so the rows are drawn again when one turns green or back.</summary>
    public static string TrackerSignature(IReadOnlyList<TrackerContract> tracker) => string.Join("\n", tracker.Select(t => t.Id + t.Title + t.Chip + t.Stars + string.Join("|", t.Parameters.Select(p =>
        p.Mark + p.Text + (p.LiveMet ? "+" : "") + string.Join("/", p.Lines) + string.Join("/", p.ConditionRows.Select(c => (c.Met ? "+" : "-") + c.Text))))));
}
