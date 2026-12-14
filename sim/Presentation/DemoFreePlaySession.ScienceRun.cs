// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Save;
using Periapsis.Sim.Science;
using Periapsis.Sim.World;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 405 (career step 05): running experiments, holding the data, taking and storing it, the dialog. What science keeps per part is a
/// <see cref="PartScienceState"/> in <see cref="WorldVessel.ScienceStates"/> (text, so splits, docks and saves treat it as any per-part map).
/// Transmission, recovery, boarding and the lab are in <c>DemoFreePlaySession.ScienceTransmit.cs</c>; the rules with a source column are in <see cref="ScienceTuning"/>.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>Prefix of the action that runs experiment module <c>k</c> of a part: <c>ScienceRun:k</c>.</summary>
    public const string ActionScienceRunPrefix = "ScienceRun:";

    /// <summary>Prefix of the action that resets experiment module <c>k</c>.</summary>
    public const string ActionScienceResetPrefix = "ScienceReset:";

    /// <summary>Prefix of the action that opens the dialog on experiment module <c>k</c>'s result.</summary>
    public const string ActionScienceReviewPrefix = "ScienceReview:";

    /// <summary>Prefix of the action by which a person outside takes experiment module <c>k</c>'s result.</summary>
    public const string ActionScienceTakePrefix = "ScienceTake:";

    /// <summary>Opens the dialog on what a part's container holds.</summary>
    public const string ActionScienceContainerReview = "ScienceContainerReview";

    /// <summary>A person outside stores everything they carry in a container.</summary>
    public const string ActionScienceContainerStore = "ScienceContainerStore";

    /// <summary>A person outside takes everything a container holds.</summary>
    public const string ActionScienceContainerCollect = "ScienceContainerCollect";

    /// <summary>Plan 568: a crewed craft's container gathers every result the craft's experiments and other containers may give.</summary>
    public const string ActionScienceCollectAll = "ScienceCollectAll";

    /// <summary>Starts or stops a lab's research.</summary>
    public const string ActionScienceLabToggle = "ScienceLabToggle";

    /// <summary>Plan 788: the lab resets every experiment aboard that can be reset ("Clean Experiments").</summary>
    public const string ActionScienceLabClean = "ScienceLabClean";

    /// <summary>Plan 1290: the lab files every unprocessed result on the vessel into itself, as each result's own Lab button would ("Collect all").</summary>
    public const string ActionScienceLabCollectAll = "ScienceLabCollectAll";

    /// <summary>Plan 788: the lab sends the science it has stored through an antenna.</summary>
    public const string ActionScienceLabTransmit = "ScienceLabTransmit";

    /// <summary>Plan 791: the lab counts the crew's flight experience now, as on recovery ("Level Up Crew"; needs a link home and a scientist aboard).</summary>
    public const string ActionScienceLabLevelUp = "ScienceLabLevelUp";

    /// <summary>Plan 773: an antenna's "Transmit all".</summary>
    public const string ActionScienceTransmitAll = "ScienceTransmitAll";

    /// <summary>Plan 793: shown in place of "Transmit all" while the queue runs; cancelling stops it, packets already sent stay sent.</summary>
    public const string ActionScienceTransmitAllCancel = "ScienceTransmitAllCancel";

    /// <summary>Metres a person outside may be from an experiment whose config states no <c>interactionRange</c> [H].</summary>
    public const double DefaultScienceReachMetres = 1.5;

    private IScienceLedger? _scienceLedger;

    /// <summary>
    /// Where science events go (plan 405) and what banks them (plan 406): the real <see cref="Periapsis.Sim.Science.ScienceLedger"/> unless a test or a head sets another. It earns points in a
    /// science or career game (<see cref="ScienceModeGate"/>) and only logs in sandbox.
    /// </summary>
    public IScienceLedger ScienceLedger
    {
        get => _scienceLedger ??= HookLedger(new ScienceLedger());
        set => _scienceLedger = HookLedger(value);
    }

    private IScienceLedger HookLedger(IScienceLedger ledger)
    {
        if (ledger is ScienceLedger real)
        {
            real.Enabled = ScienceModeGate.Enabled(_gameMode);
            real.Resolver ??= ResolveScienceSubject;
            real.Gained += OnScienceGained;
            real.Changed += () => World.ScienceArchive = real.ToNode();
            World.ScienceArchive = real.ToNode();
        }
        return ledger;
    }

    /// <summary>The real ledger, or null when another one was set.</summary>
    public ScienceLedger? RealScienceLedger => ScienceLedger as ScienceLedger;

    /// <summary>True when this game earns science points (a science or career game).</summary>
    public bool ScienceEnabled => ScienceModeGate.Enabled(_gameMode);

    /// <summary>The science points in hand (0 in sandbox).</summary>
    public double ScienceBalance => RealScienceLedger?.Balance ?? 0.0;

    private ScienceSubjectValue? ResolveScienceSubject(string experimentId, string bodyName, ScienceSituation situation)
    {
        if (ScienceExperiments?.Find(experimentId) is not { } def)
            return null;
        var multiplier = ScienceBodies?.Multiplier(bodyName, situation) ?? 1.0;
        var recovery = ScienceBodies?.Find(bodyName)?.Recovery ?? 1.0;
        return new ScienceSubjectValue(def.Title, def.BaseValue, def.ScienceCap, def.DataScale, multiplier, recovery);
    }

    private void OnScienceGained(ScienceGain gain)
    {
        var title = gain.Title.Length == 0 ? Txt.Get("#PERI_sci_lab_recovered")
            : Txt.Get(gain.Kind == ScienceEventKind.Transmitted ? "#PERI_sci_gain_transmitted" : "#PERI_sci_gain_recovered", gain.Title);
        PostMessage(MessageCategory.Science, MessageSeverity.Good, Txt.Get("#PERI_sci_gained", gain.Points.ToString("0.##", CultureInfo.InvariantCulture)),
            Txt.Get("#PERI_sci_gained_text", title, gain.Balance.ToString("0.##", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The experiment level the space centre allows (plan 405): an experiment with a <c>requiredExperimentLevel</c> above it cannot run. A hook for the facility
    /// upgrades (career step 03); 1 lets everything run.
    /// </summary>
    public double ScienceExperimentLevel { get; set; } = 1.0;

    /// <summary>The event log of the ledger (the stub's events and totals; the real ledger keeps one inside), else null. Harness and tests read it.</summary>
    public StubScienceLedger? StubLedger => ScienceLedger is ScienceLedger real ? real.Log : ScienceLedger as StubScienceLedger;

    /// <summary>Raised for every science event, after it reached the ledger.</summary>
    public event Action<ScienceEvent>? ScienceEventRaised;

    private readonly Queue<ScienceDialogRequest> _scienceDialogs = new();

    private Dictionary<string, IReadOnlyList<ScienceExperimentModule>>? _sciExperiments;
    private Dictionary<string, IReadOnlyList<ScienceContainerModule>>? _sciContainers;
    private Dictionary<string, IReadOnlyList<DataTransmitterModule>>? _sciTransmitters;
    private Dictionary<string, (ScienceLabModule Lab, ScienceConverterModule? Converter)>? _sciLabs;

    // ---- the part modules, read once from the catalogue ----------------------------------------------------------------------------

    private bool BuildScienceModules()
    {
        if (_sciExperiments is not null)
            return true;
        if (_partCatalogueByName is null)
            return false;
        var experiments = new Dictionary<string, IReadOnlyList<ScienceExperimentModule>>(StringComparer.Ordinal);
        var containers = new Dictionary<string, IReadOnlyList<ScienceContainerModule>>(StringComparer.Ordinal);
        var transmitters = new Dictionary<string, IReadOnlyList<DataTransmitterModule>>(StringComparer.Ordinal);
        var labs = new Dictionary<string, (ScienceLabModule, ScienceConverterModule?)>(StringComparer.Ordinal);
        foreach (var (name, def) in _partCatalogueByName)
        {
            if (ScienceExperimentModules.ReadPart(def) is { Count: > 0 } e)
                experiments[name] = e;
            if (ScienceStorageModules.ReadContainers(def) is { Count: > 0 } c)
                containers[name] = c;
            if (ScienceStorageModules.ReadTransmitters(def) is { Count: > 0 } t)
                transmitters[name] = t;
            if (ScienceStorageModules.ReadLab(def) is { } lab)
                labs[name] = (lab, ScienceStorageModules.ReadConverter(def));
        }
        _sciContainers = containers;
        _sciTransmitters = transmitters;
        _sciLabs = labs;
        _sciExperiments = experiments;
        return true;
    }

    private IReadOnlyList<ScienceExperimentModule> ExperimentModulesOf(string? partName) =>
        partName is not null && BuildScienceModules() && _sciExperiments!.TryGetValue(partName, out var l) ? l : Array.Empty<ScienceExperimentModule>();

    private IReadOnlyList<ScienceContainerModule> ContainerModulesOf(string? partName) =>
        partName is not null && BuildScienceModules() && _sciContainers!.TryGetValue(partName, out var l) ? l : Array.Empty<ScienceContainerModule>();

    private IReadOnlyList<DataTransmitterModule> TransmitterModulesOf(string? partName) =>
        partName is not null && BuildScienceModules() && _sciTransmitters!.TryGetValue(partName, out var l) ? l : Array.Empty<DataTransmitterModule>();

    private bool TryLabOf(string? partName, out ScienceLabModule lab, out ScienceConverterModule? converter)
    {
        if (partName is not null && BuildScienceModules() && _sciLabs!.TryGetValue(partName, out var l))
        {
            (lab, converter) = l;
            return true;
        }
        lab = null!;
        converter = null;
        return false;
    }

    /// <summary>True when a part has any science module the player can use (an experiment, a container, a lab).</summary>
    private bool HasScienceModules(string? partName) =>
        ExperimentModulesOf(partName).Count > 0 || ContainerModulesOf(partName).Count > 0 || TryLabOf(partName, out _, out _);

    // ---- per-part state --------------------------------------------------------------------------------------------------------------

    /// <summary>What science keeps in a part now (empty when nothing).</summary>
    public PartScienceState ScienceStateOf(int vesselIndex, string partId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].ScienceStates is not { } map
            || !map.TryGetValue(partId, out var text))
            return PartScienceState.Empty;
        return ScienceStateCodec.Parse(text) ?? PartScienceState.Empty;
    }

    /// <summary>Stores a part's science state (an empty one removes the entry).</summary>
    private void SetScienceState(int vesselIndex, string partId, PartScienceState state)
    {
        var current = World.Vessels[vesselIndex].ScienceStates;
        var map = current is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(current, StringComparer.Ordinal);
        if (state.IsEmpty)
            map.Remove(partId);
        else
            map[partId] = ScienceStateCodec.Format(state);
        World.SetScienceStates(vesselIndex, map.Count > 0 ? map : null);
    }

    /// <summary>Every result held on a vessel (experiment modules and containers of every part), as (part id, datum).</summary>
    public IReadOnlyList<(string PartId, ScienceData Data)> ScienceDataOf(int vesselIndex)
    {
        var list = new List<(string, ScienceData)>();
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].ScienceStates is not { } map)
            return list;
        foreach (var (partId, text) in map)
            if (ScienceStateCodec.Parse(text) is { } state)
                foreach (var d in state.AllData())
                    list.Add((partId, d));
        return list;
    }

    private string ScienceText(string? keyOrText, string fallback)
    {
        if (string.IsNullOrEmpty(keyOrText))
            return fallback;
        var resolved = Localization?.Resolve(Periapsis.Data.Science.ExperimentCatalogue.DefaultLanguage, keyOrText!) ?? keyOrText!;
        return string.IsNullOrEmpty(resolved) ? fallback : resolved;
    }

    private void RaiseScience(ScienceEventKind kind, string vesselName, string partId, ScienceData d, double value)
    {
        var factor = kind == ScienceEventKind.Transmitted ? System.Math.Min(1.0, System.Math.Max(0.0, d.TransmitScalar) + System.Math.Max(0.0, d.LabBoost)) : 1.0;
        var ev = new ScienceEvent(kind, World.UniversalTime, vesselName, partId, d.SubjectId, d.ExperimentId, d.BodyName, d.Situation, d.Amount, value, factor, d.Source);
        ScienceLedger.Record(ev);
        ScienceEventRaised?.Invoke(ev);
    }

    private string VesselNameOf(int vesselIndex) => World.Vessels[vesselIndex].Vessel.Name ?? "Vessel";

    private static int CrewAboard(WorldVessel entry) => entry.Crew is { } crew ? crew.Values.Sum(names => names.Count) : 0;

    // ---- who is acting and how far they are ------------------------------------------------------------------------------------------

    private enum ScienceActor
    {
        None,
        Inside,
        Self,
        Outside,
    }

    private ScienceActor ActorFor(int vesselIndex, string? partName)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return ScienceActor.None;
        if (vesselIndex == PrimaryVesselIndex)
        {
            if (PrimaryKind == VesselKind.Eva)
                return string.Equals(partName, EvaPartName, StringComparison.Ordinal) ? ScienceActor.Self : ScienceActor.None;
            return PrimaryKind == VesselKind.Craft ? ScienceActor.Inside : ScienceActor.None;
        }
        return PrimaryKind == VesselKind.Eva && World.Vessels[vesselIndex].Kind == VesselKind.Craft ? ScienceActor.Outside : ScienceActor.None;
    }

    /// <summary>
    /// Plan 405: the distance from the controlled person's surface to the surface of a part of another craft, metres, or null when it cannot be told
    /// (not outside, no parts, no position). The same sphere the boarding rule uses.
    /// </summary>
    public double? EvaGapToPart(int vesselIndex, string partId)
    {
        if (PrimaryKind != VesselKind.Eva || vesselIndex == PrimaryVesselIndex || vesselIndex < 0 || vesselIndex >= World.Vessels.Count
            || !TryPrimaryPhys(out var phys, out var body) || PartSphere(vesselIndex, partId, body) is not { } sphere)
            return null;
        return (sphere.Centre - phys.Position).Magnitude - sphere.Radius - EvaMotion.RadiusMetres;
    }

    /// <summary>The collision sphere of a part of vessel <paramref name="vesselIndex"/> in the inertial frame (centre and radius), or null when it cannot be told.</summary>
    private (Vec3 Centre, double Radius)? PartSphere(int vesselIndex, string partId, BodyRecord body)
    {
        var v = World.Vessels[vesselIndex];
        if (v.AssemblyParts is not { Count: > 0 } parts || PositionOf(vesselIndex, body) is not { } state)
            return null;
        var attitude = v.Attitude ?? Quat.Identity;
        var (spheres, _) = VesselCollisionShape.Derive(parts, partExtentsByPartName: _partExtentsByPartName);
        var com = CraftAssembly.ComputeCom(parts);
        foreach (var part in parts)
        {
            if (!string.Equals(part.PartInstanceId, partId, StringComparison.Ordinal))
                continue;
            var sphere = spheres.FirstOrDefault(c => c.PartInstanceId == partId);
            if (sphere.RadiusMetres <= 0)
                sphere = new CollisionSphere(part.LocalPose.Position - com, 1.0, partId);
            return (state.Position + attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(sphere.CentreBodyMetres)), sphere.RadiusMetres);
        }
        return null;
    }

    /// <summary>
    /// Harness seam (plan 452): puts the controlled person on the ground beside a part of another craft, <paramref name="gapMetres"/> from its sphere (within the reach), on the side they are already
    /// on and at their own height above the ground. Not a game action: walking up to the part is the player's path. Returns null or why not.
    /// </summary>
    public string? PlaceEvaNearPart(int vesselIndex, string partId, double gapMetres = 0.4)
    {
        if (PrimaryKind != VesselKind.Eva || vesselIndex == PrimaryVesselIndex || vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return Txt.Get("#PERI_l4_not_outside");
        if (!TryPrimaryPhys(out var phys, out var body))
            return Txt.Get("#PERI_l4_no_primary");
        if (PartSphere(vesselIndex, partId, body) is not { } sphere)
            return Txt.Get("#PERI_l4_no_part");
        var up = phys.Position.Normalized;
        var away = phys.Position - sphere.Centre;
        away -= up * Vec3.Dot(away, up);
        away = away.Magnitude < 1e-6 ? Vec3.Cross(up, Vec3.UnitX).Normalized : away.Normalized;
        // The part's centre may sit above the person's level: the horizontal distance makes the straight-line gap the asked one (or the part's own radius when it is higher than that).
        var target = sphere.Radius + EvaMotion.RadiusMetres + gapMetres;
        var height = Vec3.Dot(sphere.Centre, up) - phys.Position.Magnitude;
        var across = System.Math.Sqrt(System.Math.Max(target * target - height * height, 0.0));
        var position = (sphere.Centre - up * height) + away * across;
        position = position.Normalized * phys.Position.Magnitude;
        var moved = new PhysicsState(body.Id, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), phys.UniversalTime, phys.Mass);
        var state = _attitude;
        _flight = FlightSession.FromPhysics(moved, _flight?.Policy, World.Vessels[PrimaryVesselIndex].Vessel.Name).WithAttitude(state);
        CommitFlightToWorld();
        return null;
    }

    private string? ReachRefusal(int vesselIndex, string partId, double rangeMetres)
    {
        var gap = EvaGapToPart(vesselIndex, partId);
        return gap is null || gap.Value > rangeMetres ? ActionText.TooFar : null;
    }

    // ---- can it run ------------------------------------------------------------------------------------------------------------------

    private string? SituationRefusal(ExperimentDefinition def, ScienceExperimentModule m, int vesselIndex = -1)
    {
        if (ScienceViewFor(m) is not { } view || !TryGetPrimaryRelativeState(out _, out var body))
            return Txt.Get("#PERI_ref_no_situation");
        var situation = view.Situation;
        // Plan 1596: a module that finds its own situation (an anomaly in range, a scan through a held rock) is not held to the experiment's situation mask.
        if (ScienceModuleRules.SetsOwnSituation(m.Rule))
            return OwnSituationRefusal(m, vesselIndex < 0 ? PrimaryVesselIndex : vesselIndex);
        // Plan 1476: a plugin experiment states its own refusal text for a situation it cannot run in.
        string Say(string genericKey) => m.CustomFailMessage is { Length: > 0 } custom ? custom : Txt.Get(genericKey);
        switch (ScienceSubjects.Availability(def, situation, (body.AtmosphereTopAltitude ?? 0.0) > 0))
        {
            case ExperimentAvailability.WrongSituation: return Say("#PERI_ref_not_in_situation");
            case ExperimentAvailability.NeedsAtmosphere: return Say("#PERI_ref_needs_atmosphere");
            case ExperimentAvailability.NeedsNoAtmosphere: return Say("#PERI_ref_needs_vacuum");
        }
        if (m.SituationMask is int mask && (mask & (int)situation) == 0)
            return Say("#PERI_ref_not_in_situation");
        if (ScienceModuleRules.BodyRefusal(m.Rule, body.Name ?? "", (body.AtmosphereTopAltitude ?? 0.0) > 0) is { } bodyWhy)
            return Say(bodyWhy);
        return null;
    }

    /// <summary>Null when experiment module <paramref name="module"/> of a part can run now, else why not (plan 405).</summary>
    public string? ExperimentRunRefusal(int vesselIndex, string partId, int module)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return Txt.Get("#PERI_l4_no_vessel");
        var entry = World.Vessels[vesselIndex];
        if (!TryFindPart(entry, partId, out var part))
            return Txt.Get("#PERI_l4_no_part");
        var modules = ExperimentModulesOf(part.PartName);
        // Plan 1976: an externally supplied module has no port module behind it (a DLL's experiment, e.g. DMagic's magnetometer, which the port no longer
        // carries since plan 1728), so it is asked before the port's list is checked; its own rule decides.
        var external = ExternalExperiment(vesselIndex, partId, module) is not null;
        if (!external && (module < 0 || module >= modules.Count))
            return Txt.Get("#PERI_l4_no_experiment");
        var actor = ActorFor(vesselIndex, part.PartName);
        if (actor == ScienceActor.None)
            return ActionText.NotControlled;
        // Plan 1611: an externally supplied module decides for itself when it is pressed (its own situation rule, its own messages).
        if (external)
            return ScienceStateOf(vesselIndex, partId).Module(module).Data is not null ? ActionText.HoldsResult : null;
        var m = modules[module];
        if (ScienceExperiments?.Find(m.ExperimentId) is not { } def)
            return Txt.Get("#PERI_l4_unknown_experiment");
        var state = ScienceStateOf(vesselIndex, partId).Module(module);
        if (state.Inoperable)
            return Txt.Get("#PERI_ref_inoperable");
        // Plan 746 (owner): a crew report stacks, so a pod that holds one may run another: the earlier result moves into the part's own container first.
        if (state.Data is not null && !CrewReportCanStack(vesselIndex, partId, part.PartName, m, state.Data))
            return ActionText.HoldsResult;
        if (state.Deployed && !m.Rerunnable && state.Data is null)
            return ActionText.ResetFirst;
        if (def.RequiredExperimentLevel is double need && need > ScienceExperimentLevel)
            return Txt.Get("#PERI_ref_needs_facility");
        // Inventory step 7: the EVA science experiment runs only outside, and only with a kit in the person's inventory.
        if (m.RequiresEvaSituation && actor == ScienceActor.Inside)
            return ActionText.NeedsPersonOutside;
        if (m.RequiresInventoryPart && actor is ScienceActor.Self or ScienceActor.Outside && EvaScienceKitRefusal() is { } noKit)
            return noKit;
        switch (actor)
        {
            case ScienceActor.Inside:
                if (ScienceUsage.InternalRefusal(m, CrewAboard(entry)) is { } inside)
                    return inside;
                break;
            case ScienceActor.Outside:
                if (ScienceUsage.ExternalRefusal(m) is { } outside)
                    return outside;
                if (ReachRefusal(vesselIndex, partId, m.InteractionRange ?? DefaultScienceReachMetres) is { } far)
                    return far;
                break;
        }
        if (SituationRefusal(def, m, vesselIndex) is { } why)
            return why;
        // Plan 418: a vessel holds one result per subject, wherever it sits aboard.
        var view = ScienceViewFor(m)!.Value;
        TryGetPrimaryRelativeState(out _, out var primaryBody);
        var subjectId = SubjectFor(def, m, primaryBody.Name ?? "", view.Situation, view.BiomeKey).Id;
        return HeldSubject(vesselIndex, subjectId) is { } held ? DuplicateMessage(held) : null;
    }

    /// <summary>
    /// Plan 494 (owner design choice): the science still to gain from running experiment module <paramref name="module"/> here and now: what a full result of this subject (experiment, body, situation,
    /// biome) would bank at full value through the ledger, so what the archive already holds and the cap are counted (<see cref="ScienceLedger.Preview"/>). 0 when the vessel already holds a result of the
    /// subject (it will bank that one) or the subject is at its cap. Null when no figure applies: a game that earns no science (sandbox), another ledger, no situation, an unknown experiment, or an experiment
    /// that cannot run in this situation. Read it again when the situation or biome changes.
    /// </summary>
    public double? ExperimentScienceRemaining(int vesselIndex, string partId, int module)
    {
        if (RealScienceLedger is not { Enabled: true } ledger || vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part))
            return null;
        var modules = ExperimentModulesOf(part.PartName);
        if (module < 0 || module >= modules.Count || ScienceExperiments?.Find(modules[module].ExperimentId) is not { } def)
            return null;
        if (ScienceViewFor(modules[module]) is not { } view || !TryGetPrimaryRelativeState(out _, out var body) || SituationRefusal(def, modules[module], vesselIndex) is not null)
            return null;
        var situation = view.Situation;
        var subjectId = SubjectFor(def, modules[module], body.Name ?? "", situation, view.BiomeKey).Id;
        if (HeldSubject(vesselIndex, subjectId) is not null)
            return 0.0;
        return ledger.Preview(ScienceEventKind.Transmitted, def.Id, body.Name ?? "", situation, subjectId, def.BaseValue * def.DataScale * ScienceShareOf(vesselIndex, modules[module]), 1.0);
    }

    /// <summary>Plan 494: <see cref="ExperimentScienceRemaining"/> for the experiment <paramref name="experimentId"/> of the person outside, or null.</summary>
    public double? EvaExperimentScienceRemaining(string experimentId) =>
        EvaExperimentTarget(experimentId) is { } t ? ExperimentScienceRemaining(t.Vessel, t.PartId, t.Module) : null;

    /// <summary>
    /// Plan 494: the badge a button carries for <paramref name="remaining"/> science: <c> · 5</c> (no sign: science is never negative; one decimal when there is a fraction, <c> · 0</c> when none is left), empty for null.
    /// It is a middle dot and a plus sign so it never reads as a hotkey, which a button shows in brackets.
    /// </summary>
    public static string ScienceRemainingBadge(double? remaining) =>
        remaining is { } r ? " · " + (System.Math.Round(System.Math.Max(0.0, r), 1)).ToString("0.#", CultureInfo.InvariantCulture) : "";

    /// <summary>
    /// Runs experiment module <paramref name="module"/> of a part (plan 405): the result is held in the module, the event reaches the ledger, and the dialog is queued.
    /// Returns null, or why not.
    /// </summary>
    public string? RunExperiment(int vesselIndex, string partId, int module)
    {
        if (ExperimentRunRefusal(vesselIndex, partId, module) is { } refusal)
            return refusal;
        // Plan 1611: the external module runs it; its result reaches the part's state on the next step (TickExternalModules).
        if (ExternalExperiment(vesselIndex, partId, module) is { } external)
            return external.Run(module);
        var entry = World.Vessels[vesselIndex];
        TryFindPart(entry, partId, out var part);
        var m = ExperimentModulesOf(part.PartName)[module];
        var def = ScienceExperiments!.Find(m.ExperimentId)!;
        var view = ScienceViewFor(m)!.Value;
        var situation = view.Situation;
        TryGetPrimaryRelativeState(out _, out var body);
        var bodyName = body.Name ?? "";
        var subject = SubjectFor(def, m, bodyName, situation, view.BiomeKey);
        var data = new ScienceData(subject.Id, def.Id, def.Title, def.BaseValue * def.DataScale * ScienceShareOf(vesselIndex, m), 0.0, m.TransmitScalar ?? 1.0,
            ScienceResultText.Pick(def, subject) ?? "", bodyName, situation);
        // Plan 648: the value the result is worth now (before it is held, which would read 0), for the notification.
        var worth = ExperimentScienceRemaining(vesselIndex, partId, module);
        var state = ScienceStateOf(vesselIndex, partId);
        // Plan 746: the earlier crew report goes into the part's container, then the new one is held in the module.
        if (state.Module(module).Data is { } earlier)
        {
            AddToContainer(vesselIndex, partId, earlier);
            state = ScienceStateOf(vesselIndex, partId);
        }
        SetScienceState(vesselIndex, partId, state.WithModule(new ExperimentModuleState(module, true, false, data)));
        RaiseScience(ScienceEventKind.Collected, VesselNameOf(vesselIndex), partId, data, 0.0);
        // Plan 412: a part whose config carries a deploy animation opens it for the experiment.
        PlayExperimentAnimation(vesselIndex, partId, part.PartName, open: true);
        // Plan 648: no dialog; the result stays in the part and "Review data" (part menu) opens it. A notification says what was recorded.
        var note = worth is { } w
            ? Txt.Get("#PERI_sci_note_worth", bodyName, situation.Words(), System.Math.Round(System.Math.Max(0.0, w), 1).ToString("0.#", CultureInfo.InvariantCulture))
            : Txt.Get("#PERI_sci_note", bodyName, situation.Words());
        PostMessage(MessageCategory.Science, MessageSeverity.Good, Txt.Get("#PERI_sci_recorded", def.Title), Txt.Get("#PERI_sci_recorded_text", note), toast: true);
        return null;
    }

    // ---- reset, take, store, collect, transfer -----------------------------------------------------------------------------------------

    /// <summary>Null when experiment module <paramref name="module"/> can be reset now, else why not.</summary>
    public string? ExperimentResetRefusal(int vesselIndex, string partId, int module)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part))
            return Txt.Get("#PERI_l4_no_part");
        var modules = ExperimentModulesOf(part.PartName);
        // Plan 1981: an externally supplied module (DMagic's magnetometer, which the port's list does not carry) has no port module behind it; its own
        // Reset decides (ResetExperiment asks it), as RunExperiment's refusal does.
        if (ExternalExperiment(vesselIndex, partId, module) is not null)
            return null;
        if (module < 0 || module >= modules.Count)
            return Txt.Get("#PERI_l4_no_experiment");
        var m = modules[module];
        var state = ScienceStateOf(vesselIndex, partId).Module(module);
        if (!state.Deployed && state.Data is null)
            return Txt.Get("#PERI_ref_nothing_to_reset");
        if (!m.Resettable)
            return Txt.Get("#PERI_ref_cannot_reset");
        switch (ActorFor(vesselIndex, part.PartName))
        {
            case ScienceActor.None: return ActionText.NotControlled;
            case ScienceActor.Inside when !m.Rerunnable: return ActionText.NeedsPersonOutside;
            case ScienceActor.Outside:
                if (!m.ResettableOnEva)
                    return Txt.Get("#PERI_ref_cannot_reset_outside");
                // Plan 418 (owner): only resetting a non-rerunnable experiment needs a scientist; taking data and rerunnable experiments need none.
                // Plan 575: and at the level the install's ScienceResetSkill names (the acting person's own level, a scientist outside).
                if (!m.Rerunnable)
                {
                    if (ActingPerson() is not { } who)
                        return Txt.Get("#PERI_ref_needs_scientist");
                    if (Crew.CrewTraits.ScienceResetRefusal(CrewTraitCatalogue, who.Member.Role, who.Level) is { } levelWhy)
                        return levelWhy;
                }
                return ReachRefusal(vesselIndex, partId, m.InteractionRange ?? DefaultScienceReachMetres);
        }
        return null;
    }

    /// <summary>Resets an experiment module: its result is thrown away and it is ready again (plan 405). Returns null, or why not.</summary>
    public string? ResetExperiment(int vesselIndex, string partId, int module)
    {
        if (ExperimentResetRefusal(vesselIndex, partId, module) is { } refusal)
            return refusal;
        // Plan 1611: the external module resets itself; the held result goes from the part's state, which tells the module to drop it.
        if (ExternalExperiment(vesselIndex, partId, module) is { } external && external.Reset(module) is { } externalWhy)
            return externalWhy;
        var state = ScienceStateOf(vesselIndex, partId);
        SetScienceState(vesselIndex, partId, state.WithModule(new ExperimentModuleState(module, false, false, null)));
        // Plan 412: resetting the experiment closes what it opened.
        if (TryFindPart(World.Vessels[vesselIndex], partId, out var resetPart))
            PlayExperimentAnimation(vesselIndex, partId, resetPart.PartName, open: false);
        return null;
    }

    /// <summary>The state of a module after its result left it: a rerunnable experiment is ready again, a spent one needs a reset (or is inoperable when it cannot be reset).</summary>
    private static ExperimentModuleState AfterDataLeft(ScienceExperimentModule m, int module) =>
        m.Rerunnable ? new ExperimentModuleState(module, false, false, null)
            : new ExperimentModuleState(module, true, !m.Resettable, null);

    /// <summary>The experience level (0 to 5) of each scientist in <paramref name="partId"/> (plan 791: each adds their own level's share; a level-0 scientist counts, <c>[P]</c> wiki).</summary>
    private List<int> ScientistLevelsIn(WorldVessel entry, string partId)
    {
        var levels = new List<int>();
        if (entry.Crew is not { } crew || !crew.TryGetValue(partId, out var names))
            return levels;
        foreach (var name in names)
            if (World.Roster.Find(name) is { Role: Crew.CrewRole.Scientist } m)
                levels.Add(ExperienceOf(m).Level);
        return levels;
    }

    /// <summary>The part id of the controlled person's own part (the person's container), or null when the primary is not a person.</summary>
    private string? OwnPersonPartId(out int vesselIndex)
    {
        vesselIndex = PrimaryVesselIndex;
        if (PrimaryKind != VesselKind.Eva || World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { Count: > 0 } parts)
            return null;
        return parts[0].PartInstanceId;
    }

    /// <summary>Plan 418: the result of <paramref name="subjectId"/> anywhere on the vessel (every module and container), or null.</summary>
    private ScienceData? HeldSubject(int vesselIndex, string subjectId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].ScienceStates is not { Count: > 0 } map)
            return null;
        foreach (var text in map.Values)
            if (ScienceStateCodec.Parse(text) is { } state)
                foreach (var d in state.AllData())
                    if (string.Equals(d.SubjectId, subjectId, StringComparison.Ordinal))
                        return d;
        return null;
    }

    /// <summary>Plan 703 (owner): "Collect All" takes a crew report out of the pod's experiment as well as every <c>dataIsCollectable</c> result (the pod states no such flag).</summary>
    private static bool CollectAllTakes(Periapsis.Data.Science.ScienceExperimentModule m) =>
        m.DataIsCollectable || string.Equals(m.ExperimentId, CrewReportExperimentId, StringComparison.Ordinal);

    /// <summary>
    /// Plan 746 (owner): a crew report module that holds a result may run again when its part has a container that takes the held result (every stock part with the experiment has one).
    /// Only the crew report stacks; every other experiment keeps refusing.
    /// </summary>
    private bool CrewReportCanStack(int vesselIndex, string partId, string? partName, Periapsis.Data.Science.ScienceExperimentModule m, ScienceData held) =>
        string.Equals(m.ExperimentId, CrewReportExperimentId, StringComparison.Ordinal)
        && ContainerModulesOf(partName).Count > 0
        && ContainerCannotTake(vesselIndex, partId, held, null, true) is null;

    /// <summary>Plan 418: "You already have a crew report from flying low over the Shores aboard".</summary>
    private static string DuplicateMessage(ScienceData held)
    {
        var where = held.Situation.Words();
        if (SubjectBiomeOf(held) is { Length: > 0 } biome)
            where += "/" + biome;
        return Txt.Get("#PERI_ref_already_have", held.Title.ToLowerInvariant(), where);
    }

    /// <summary>Plan 511: "2 duplicate results discarded" (the message of a store or a boarding that threw duplicates away).</summary>
    private void PostDuplicatesDiscarded(int count)
    {
        if (count <= 0)
            return;
        PostMessage(MessageCategory.Science, MessageSeverity.Info, Txt.Get("#PERI_sci_dup_title"),
            Txt.Get("#PERI_sci_dup_text", count.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Null when the container of <paramref name="partId"/> may take <paramref name="data"/> now, else why not (repeated subjects, the lab's storage).</summary>
    private string? ContainerCannotTake(int vesselIndex, string partId, ScienceData data, IEnumerable<ScienceData>? alsoMoving = null, bool sameVessel = false)
    {
        var entry = World.Vessels[vesselIndex];
        if (!TryFindPart(entry, partId, out var part) || ContainerModulesOf(part.PartName).Count == 0)
            return Txt.Get("#PERI_act_sci_no_container");
        var held = ScienceStateOf(vesselIndex, partId).Stored;
        // Plan 418: one result per subject on a whole vessel (owner design choice); a move inside one vessel adds no second copy.
        if (!sameVessel && HeldSubject(vesselIndex, data.SubjectId) is { } dup)
            return DuplicateMessage(dup);
        if (TryLabOf(part.PartName, out var lab, out _) && lab.DataStorage > 0)
        {
            // Plan 791 [P] (wiki): the lab holds at most 750 data; a result whose data used up is a spent record that takes no room.
            var total = held.Sum(h => h.Amount * (1.0 - System.Math.Clamp(h.LabBoost, 0.0, 1.0))) + data.Amount + (alsoMoving?.Sum(d => d.Amount) ?? 0.0);
            if (total > lab.DataStorage + 1e-9)
                return ActionText.NotEnoughRoom;
        }
        return null;
    }

    private void AddToContainer(int vesselIndex, string partId, ScienceData data)
    {
        var state = ScienceStateOf(vesselIndex, partId);
        SetScienceState(vesselIndex, partId, state.WithStored(state.Stored.Append(data).ToList()));
    }

    /// <summary>A person outside takes experiment module <paramref name="module"/>'s result into their own container (plan 405). Returns null, or why not.</summary>
    public string? TakeExperimentData(int vesselIndex, string partId, int module)
    {
        if (PrimaryKind != VesselKind.Eva || OwnPersonPartId(out var selfVessel) is not { } selfPart)
            return Txt.Get("#PERI_ref_only_outside_take");
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part))
            return Txt.Get("#PERI_l4_no_part");
        var modules = ExperimentModulesOf(part.PartName);
        if (module < 0 || module >= modules.Count)
            return Txt.Get("#PERI_l4_no_experiment");
        var m = modules[module];
        var state = ScienceStateOf(vesselIndex, partId).Module(module);
        if (state.Data is not { } data)
            return ActionText.NoData;
        if (vesselIndex != selfVessel)
        {
            if (!m.DataIsCollectable)
                return Txt.Get("#PERI_ref_cannot_collect");
            if (ReachRefusal(vesselIndex, partId, m.InteractionRange ?? DefaultScienceReachMetres) is { } far)
                return far;
        }
        if (ContainerCannotTake(selfVessel, selfPart, data, null, vesselIndex == selfVessel) is { } full)
            return full;
        AddToContainer(selfVessel, selfPart, data);
        SetScienceState(vesselIndex, partId, ScienceStateOf(vesselIndex, partId).WithModule(AfterDataLeft(m, module)));
        return null;
    }

    /// <summary>Null when the controlled person can store what they carry in <paramref name="partId"/>'s container now, else why not.</summary>
    public string? ContainerStoreRefusal(int vesselIndex, string partId)
    {
        if (PrimaryKind != VesselKind.Eva || OwnPersonPartId(out var selfVessel) is not { } selfPart)
            return Txt.Get("#PERI_ref_only_outside_store");
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part))
            return Txt.Get("#PERI_l4_no_part");
        if (ContainerModulesOf(part.PartName) is not { Count: > 0 } containers)
            return Txt.Get("#PERI_act_sci_no_container");
        if (vesselIndex == selfVessel)
            return Txt.Get("#PERI_ref_own_container");
        if (ScienceStateOf(selfVessel, selfPart).Stored.Count == 0)
            return ActionText.NothingCarried;
        return ReachRefusal(vesselIndex, partId, containers[0].StorageRange > 0 ? containers[0].StorageRange : DefaultScienceReachMetres);
    }

    /// <summary>The controlled person stores everything they carry in a container (plan 405). Data the container refuses stays with them. Returns null, or why not.</summary>
    public string? StoreCarriedData(int vesselIndex, string partId)
    {
        if (ContainerStoreRefusal(vesselIndex, partId) is { } refusal)
            return refusal;
        OwnPersonPartId(out var selfVessel);
        var selfPart = OwnPersonPartId(out _)!;
        var carried = ScienceStateOf(selfVessel, selfPart);
        var kept = new List<ScienceData>();
        var moved = 0;
        var discarded = 0;
        string? firstWhy = null;
        foreach (var d in carried.Stored)
        {
            // Plan 511 (owner): a subject the vessel already holds is thrown away, not refused.
            if (HeldSubject(vesselIndex, d.SubjectId) is not null)
            {
                discarded++;
                continue;
            }
            var cannot = ContainerCannotTake(vesselIndex, partId, d);
            if (cannot is null)
            {
                AddToContainer(vesselIndex, partId, d);
                moved++;
            }
            else
            {
                kept.Add(d);
                firstWhy ??= cannot;
            }
        }
        SetScienceState(selfVessel, selfPart, ScienceStateOf(selfVessel, selfPart).WithStored(kept));
        PostDuplicatesDiscarded(discarded);
        return moved == 0 && discarded == 0 ? firstWhy ?? Txt.Get("#PERI_ref_takes_none") : null;
    }

    /// <summary>Null when the controlled person can take everything in <paramref name="partId"/>'s container now, else why not.</summary>
    public string? ContainerCollectRefusal(int vesselIndex, string partId)
    {
        if (PrimaryKind != VesselKind.Eva || OwnPersonPartId(out var selfVessel) is null)
            return Txt.Get("#PERI_ref_only_outside_take");
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part))
            return Txt.Get("#PERI_l4_no_part");
        if (ContainerModulesOf(part.PartName) is not { Count: > 0 } containers)
            return Txt.Get("#PERI_act_sci_no_container");
        if (vesselIndex == selfVessel)
            return Txt.Get("#PERI_ref_own_container");
        if (ScienceStateOf(vesselIndex, partId).Stored.Count == 0)
            return ActionText.NoData;
        return ReachRefusal(vesselIndex, partId, containers[0].StorageRange > 0 ? containers[0].StorageRange : DefaultScienceReachMetres);
    }

    /// <summary>The controlled person takes everything a container holds (plan 405). Returns null, or why not.</summary>
    public string? CollectContainerData(int vesselIndex, string partId)
    {
        if (ContainerCollectRefusal(vesselIndex, partId) is { } refusal)
            return refusal;
        var selfPart = OwnPersonPartId(out var selfVessel)!;
        var held = ScienceStateOf(vesselIndex, partId);
        var left = new List<ScienceData>();
        foreach (var d in held.Stored)
        {
            if (ContainerCannotTake(selfVessel, selfPart, d) is null)
                AddToContainer(selfVessel, selfPart, d);
            else
                left.Add(d);
        }
        SetScienceState(vesselIndex, partId, ScienceStateOf(vesselIndex, partId).WithStored(left));
        return null;
    }

    /// <summary>
    /// Plan 568: the results other parts of the controlled craft hold that the container of <paramref name="partId"/> could take now: an experiment's result
    /// that states <c>dataIsCollectable</c>, a container's results when both containers state the transfer keys. A result whose subject the unit already holds
    /// (or that an earlier one in this list repeats) is a duplicate: it is dropped, not moved.
    /// </summary>
    private List<(string PartId, int Module, int DataIndex, ScienceData Data, bool Duplicate)> CollectAllCandidates(int vesselIndex, string partId)
    {
        var list = new List<(string, int, int, ScienceData, bool)>();
        if (!TryFindPart(World.Vessels[vesselIndex], partId, out _) || World.Vessels[vesselIndex].AssemblyParts is not { } parts)
            return list;
        var seen = new HashSet<string>(ScienceStateOf(vesselIndex, partId).Stored.Select(d => d.SubjectId), StringComparer.Ordinal);
        foreach (var p in parts)
        {
            if (p.PartInstanceId == partId || !HasScienceModules(p.PartName))
                continue;
            var state = ScienceStateOf(vesselIndex, p.PartInstanceId);
            var experiments = ExperimentModulesOf(p.PartName);
            for (var k = 0; k < experiments.Count; k++)
                if (CollectAllTakes(experiments[k]) && state.Module(k).Data is { } d)
                    list.Add((p.PartInstanceId, k, 0, d, !seen.Add(d.SubjectId)));
            // Plan 598 (owner): the collect action takes what any other container holds (an EVA report stored in a pod); the in-vessel transfer keys
            // only gate the one-result transfer, not this gathering.
            if (ContainerModulesOf(p.PartName).Count > 0)
                for (var i = 0; i < state.Stored.Count; i++)
                    list.Add((p.PartInstanceId, ScienceDialogRequest.ContainerModule, i, state.Stored[i], !seen.Add(state.Stored[i].SubjectId)));
        }
        return list;
    }

    /// <summary>Null when "Collect All" can gather something into the container of <paramref name="partId"/> now, else why not (plan 568).</summary>
    public string? CollectAllRefusal(int vesselIndex, string partId)
    {
        if (vesselIndex != PrimaryVesselIndex || PrimaryKind != VesselKind.Craft)
            return ActionText.NotControlled;
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part))
            return Txt.Get("#PERI_l4_no_part");
        if (ContainerModulesOf(part.PartName) is not { Count: > 0 } containers || !containers[0].ShowStatus)
            return Txt.Get("#PERI_act_sci_no_container");
        if (CollectAllCandidates(vesselIndex, partId).Count > 0)
            return null;
        var kept = 0;
        if (World.Vessels[vesselIndex].AssemblyParts is { } all)
            foreach (var p in all)
                if (p.PartInstanceId != partId && ExperimentModulesOf(p.PartName).Count > 0)
                    for (var k = 0; k < ExperimentModulesOf(p.PartName).Count; k++)
                        if (!CollectAllTakes(ExperimentModulesOf(p.PartName)[k]) && ScienceStateOf(vesselIndex, p.PartInstanceId).Module(k).Data is not null)
                            kept++;
        return kept > 0 ? Txt.Get("#PERI_ref_nothing_elsewhere_kept", kept.ToString(CultureInfo.InvariantCulture)) : Txt.Get("#PERI_ref_nothing_elsewhere");
    }

    /// <summary>
    /// Plan 568 ("Collect All" on a storage unit): moves every result the craft's experiments and other containers may give into this unit. Duplicates are
    /// discarded with a message that counts them; what the unit cannot take stays where it is. Returns null, or why not.
    /// </summary>
    public string? CollectAllIntoContainer(int vesselIndex, string partId)
    {
        if (CollectAllRefusal(vesselIndex, partId) is { } refusal)
            return refusal;
        var moved = 0;
        var discarded = 0;
        string? firstWhy = null;
        // Highest index first, so removing from one container never shifts the indices still to be read.
        foreach (var c in CollectAllCandidates(vesselIndex, partId).OrderByDescending(x => x.DataIndex))
        {
            if (!c.Duplicate && ContainerCannotTake(vesselIndex, partId, c.Data, null, true) is { } why)
            {
                firstWhy ??= why;
                continue;
            }
            var source = ScienceStateOf(vesselIndex, c.PartId);
            if (c.Module == ScienceDialogRequest.ContainerModule)
            {
                var rest = source.Stored.ToList();
                rest.RemoveAt(c.DataIndex);
                SetScienceState(vesselIndex, c.PartId, source.WithStored(rest));
            }
            else
            {
                TryFindPart(World.Vessels[vesselIndex], c.PartId, out var sp);
                SetScienceState(vesselIndex, c.PartId, source.WithModule(AfterDataLeft(ExperimentModulesOf(sp.PartName)[c.Module], c.Module)));
            }
            if (c.Duplicate)
                discarded++;
            else
            {
                AddToContainer(vesselIndex, partId, c.Data);
                moved++;
            }
        }
        PostDuplicatesDiscarded(discarded);
        return moved == 0 && discarded == 0 ? firstWhy ?? Txt.Get("#PERI_ref_takes_none") : null;
    }

    /// <summary>Whether a container may send its data to another container of the same vessel (the install's transfer keys).</summary>
    private bool TransferAllowed(int vesselIndex, string fromPartId, string toPartId)
    {
        var entry = World.Vessels[vesselIndex];
        if (fromPartId == toPartId || !TryFindPart(entry, fromPartId, out var from) || !TryFindPart(entry, toPartId, out var to))
            return false;
        return ContainerModulesOf(from.PartName) is { Count: > 0 } a && a[0].CanTransferInVessel
            && ContainerModulesOf(to.PartName) is { Count: > 0 } b && b[0].CanBeTransferredToInVessel;
    }

    /// <summary>Moves one stored result to another container of the same vessel when both stated the transfer keys (plan 405). Returns null, or why not.</summary>
    public string? TransferStoredData(int vesselIndex, string fromPartId, int dataIndex, string toPartId)
    {
        if (vesselIndex != PrimaryVesselIndex)
            return ActionText.NotControlled;
        if (!TransferAllowed(vesselIndex, fromPartId, toPartId))
            return Txt.Get("#PERI_ref_no_transfer");
        var from = ScienceStateOf(vesselIndex, fromPartId);
        if (dataIndex < 0 || dataIndex >= from.Stored.Count)
            return ActionText.NoData;
        var d = from.Stored[dataIndex];
        if (ContainerCannotTake(vesselIndex, toPartId, d, null, true) is { } refusal)
            return refusal;
        var rest = from.Stored.ToList();
        rest.RemoveAt(dataIndex);
        SetScienceState(vesselIndex, fromPartId, from.WithStored(rest));
        AddToContainer(vesselIndex, toPartId, d);
        return null;
    }

    /// <summary>Throws away stored result <paramref name="dataIndex"/> of a part's container (plan 405). Returns null, or why not.</summary>
    public string? DiscardStoredData(int vesselIndex, string partId, int dataIndex)
    {
        if (ActorFor(vesselIndex, vesselIndex >= 0 && vesselIndex < World.Vessels.Count && TryFindPart(World.Vessels[vesselIndex], partId, out var p) ? p.PartName : null) == ScienceActor.None)
            return ActionText.NotControlled;
        var state = ScienceStateOf(vesselIndex, partId);
        if (dataIndex < 0 || dataIndex >= state.Stored.Count)
            return ActionText.NoData;
        var rest = state.Stored.ToList();
        rest.RemoveAt(dataIndex);
        SetScienceState(vesselIndex, partId, state.WithStored(rest));
        return null;
    }

    // ---- part window actions ---------------------------------------------------------------------------------------------------------

    private void AddScienceActions(List<PartAction> actions, int vesselIndex, WorldVessel entry, string partInstanceId, string partName)
    {
        // Plan 773: an antenna sends every result aboard (our own addition).
        if (TransmitterModulesOf(partName).Count > 0 && ActorFor(vesselIndex, partName) == ScienceActor.Inside)
        {
            if (IsTransmittingThrough(vesselIndex, partInstanceId))
            {
                actions.Add(new PartAction(ActionScienceTransmitAllCancel, Txt.Get("#PERI_act_cancel"), true, null)); // plan 793: stops the queue
            }
            else
            {
                var allWhy = TransmitAllRefusal(vesselIndex, partInstanceId);
                actions.Add(new PartAction(ActionScienceTransmitAll, Txt.Get("#PERI_act_sci_transmit_all"), allWhy is null, allWhy));
            }
        }
        var inv = CultureInfo.InvariantCulture;
        // Plan 1976: a DLL experiment the port does not list (DMagic's magnetometer, since plan 1728) gets the session's run button after the port's; the
        // DLL's own run event is held back as this button (ScienceRole), and ExperimentRunRefusal and RunExperiment route it to the module.
        if (HostOf(vesselIndex, partInstanceId) is { } extHost && extHost.Part.OwnsExperiment(ExperimentModulesOf(partName).Count))
        {
            var extActor = ActorFor(vesselIndex, partName);
            var runLabel = extHost.Part.Events(extActor != ScienceActor.None).FirstOrDefault(e => e.ScienceRole && e.Name == "DeployExperiment")?.Label;
            for (var k = ExperimentModulesOf(partName).Count; extHost.Part.OwnsExperiment(k); k++)
            {
                var runWhy = ExperimentRunRefusal(vesselIndex, partInstanceId, k);
                if (extActor != ScienceActor.None || runWhy is null)
                    actions.Add(new PartAction(ActionScienceRunPrefix + k.ToString(inv), runLabel ?? Txt.Get("#PERI_act_sci_run", partName), runWhy is null, runWhy));
                // Plan 1979: a result the mod holds is reviewed from the session's own dialog, as a port module's is (the mod's review event is held back).
                if (ScienceStateOf(vesselIndex, partInstanceId).Module(k).Data is not null)
                    actions.Add(new PartAction(ActionScienceReviewPrefix + k.ToString(inv), Txt.Get("#PERI_act_sci_review"), extActor != ScienceActor.None, extActor == ScienceActor.None ? ActionText.NotControlled : null));
            }
        }
        if (!HasScienceModules(partName) && !(HostOf(vesselIndex, partInstanceId) is { } owned && owned.Part.OwnsExperiment(0)))
            return;
        var actor = ActorFor(vesselIndex, partName);
        var state = ScienceStateOf(vesselIndex, partInstanceId);
        var experiments = ExperimentModulesOf(partName);
        for (var k = 0; k < experiments.Count; k++)
        {
            var m = experiments[k];
            if (ScienceExperiments?.Find(m.ExperimentId) is not { } def)
                continue;
            var ms = state.Module(k);
            var runWhy = ExperimentRunRefusal(vesselIndex, partInstanceId, k);
            // hideUIwhenUnavailable: a button that can never work here is not drawn at all.
            var hidden = m.HideUiWhenUnavailable && (SituationRefusal(def, m, vesselIndex) is not null || actor == ScienceActor.None);
            // Plan 2186: the person's own run of a kit experiment is not listed without the kit (as the crew window's row, plan 2177).
            hidden |= actor == ScienceActor.Self && m.RequiresInventoryPart && EvaScienceKitRefusal() is not null;
            if (!hidden && (actor != ScienceActor.None || runWhy is null))
                actions.Add(new PartAction(ActionScienceRunPrefix + k.ToString(inv), ScienceText(m.ExperimentActionName, Txt.Get("#PERI_act_sci_run", def.Title)) + ScienceRemainingBadge(ExperimentScienceRemaining(vesselIndex, partInstanceId, k)), runWhy is null, runWhy));
            if (ms.Data is not null)
            {
                actions.Add(new PartAction(ActionScienceReviewPrefix + k.ToString(inv), ScienceText(m.ReviewActionName, Txt.Get("#PERI_act_sci_review")), actor != ScienceActor.None, actor == ScienceActor.None ? ActionText.NotControlled : null));
                // Plan 2167 (owner): Take data is the craft's part entry for a person in reach; the person's own menu has none (its result is taken from the Review window).
                if (actor == ScienceActor.Outside && m.DataIsCollectable)
                {
                    var takeWhy = (actor == ScienceActor.Outside ? ReachRefusal(vesselIndex, partInstanceId, m.InteractionRange ?? DefaultScienceReachMetres) : null)
                        ?? (OwnPersonPartId(out var sv) is { } sp && ms.Data is { } dd ? ContainerCannotTake(sv, sp, dd, null, sv == vesselIndex) : Txt.Get("#PERI_act_sci_no_container"));
                    actions.Add(new PartAction(ActionScienceTakePrefix + k.ToString(inv), ScienceText(m.CollectActionName, Txt.Get("#PERI_act_sci_take")), takeWhy is null, takeWhy));
                }
            }
            // Plan 2167 (owner): a held result is discarded (reset) from the Review window, not by an entry of its own ("Discard Report", "Discard Sample"); an experiment
            // that is deployed with no result held still offers its reset here.
            if (ms.Deployed && ms.Data is null)
            {
                var resetWhy = ExperimentResetRefusal(vesselIndex, partInstanceId, k);
                if (resetWhy is null || actor != ScienceActor.None)
                    actions.Add(new PartAction(ActionScienceResetPrefix + k.ToString(inv), ScienceText(m.ResetActionName, Txt.Get("#PERI_act_sci_reset")), resetWhy is null, resetWhy));
            }
        }
        var containers = ContainerModulesOf(partName);
        // Plan 2186: the person's own stored-data row is not listed while nothing is stored (an empty greyed row of nothing).
        if (containers.Count > 0 && actor != ScienceActor.None && !(actor == ScienceActor.Self && state.Stored.Count == 0))
        {
            var c = containers[0];
            var count = state.Stored.Count;
            actions.Add(new PartAction(ActionScienceContainerReview,
                ScienceText(c.ReviewActionName, Txt.Get("#PERI_act_sci_review_stored")) + " (" + count.ToString(inv) + ")", count > 0 && actor != ScienceActor.Outside || count > 0 && ReachRefusal(vesselIndex, partInstanceId, c.StorageRange > 0 ? c.StorageRange : DefaultScienceReachMetres) is null,
                count == 0 ? Txt.Get("#PERI_act_sci_empty") : null));
            if (actor == ScienceActor.Outside)
            {
                var storeWhy = ContainerStoreRefusal(vesselIndex, partInstanceId);
                actions.Add(new PartAction(ActionScienceContainerStore, ScienceText(c.StoreActionName, Txt.Get("#PERI_act_sci_store")), storeWhy is null, storeWhy));
                var collectWhy = ContainerCollectRefusal(vesselIndex, partInstanceId);
                actions.Add(new PartAction(ActionScienceContainerCollect, ScienceText(c.CollectActionName, Txt.Get("#PERI_act_sci_take")), collectWhy is null, collectWhy));
            }
        }
        // Plan 569: only the experiment storage unit (the container that states showStatus) offers it; a pod does not. No crew is needed.
        if (containers.Count > 0 && containers[0].ShowStatus && actor == ScienceActor.Inside)
        {
            var gatherWhy = CollectAllRefusal(vesselIndex, partInstanceId);
            actions.Add(new PartAction(ActionScienceCollectAll, Txt.Get("#PERI_act_sci_collect_all"),gatherWhy is null, gatherWhy));
        }
        if (TryLabOf(partName, out var lab, out var converter) && converter is not null && actor == ScienceActor.Inside)
        {
            var on = ScienceStateOf(vesselIndex, partInstanceId).Lab?.Running ?? false;
            var why = on ? null : LabCannotRun(vesselIndex, partInstanceId, lab);
            actions.Add(new PartAction(ActionScienceLabToggle,
                ScienceText(on ? converter.StopActionName : converter.StartActionName, on ? Txt.Get("#PERI_act_sci_stop_research") : Txt.Get("#PERI_act_sci_start_research")), why is null, why));
            var collectWhy = LabCollectAllRefusal(vesselIndex, partInstanceId);
            actions.Add(new PartAction(ActionScienceLabCollectAll, Txt.Get("#PERI_act_sci_lab_collect_all"),collectWhy is null, collectWhy));
            var cleanWhy = LabCleanRefusal(vesselIndex, partInstanceId);
            actions.Add(new PartAction(ActionScienceLabClean, Txt.Get("#PERI_act_sci_clean"),cleanWhy is null, cleanWhy));
            var sendWhy = LabTransmitRefusal(vesselIndex, partInstanceId);
            actions.Add(new PartAction(ActionScienceLabTransmit, Txt.Get("#PERI_act_sci_lab_transmit"),sendWhy is null, sendWhy));
            var levelWhy = LevelUpCrewRefusal(vesselIndex, partInstanceId);
            actions.Add(new PartAction(ActionScienceLabLevelUp, Txt.Get("#PERI_act_sci_level_up"),levelWhy is null, levelWhy));
        }
    }

    /// <summary>Runs one of the science part actions (plan 405). Null, or why not.</summary>
    private string? ExecuteScienceAction(int vesselIndex, string partInstanceId, string actionId)
    {
        static bool Index(string id, string prefix, out int k) =>
            int.TryParse(id.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out k);
        int module;
        if (actionId.StartsWith(ActionScienceRunPrefix, StringComparison.Ordinal) && Index(actionId, ActionScienceRunPrefix, out module))
            return RunExperiment(vesselIndex, partInstanceId, module);
        if (actionId.StartsWith(ActionScienceResetPrefix, StringComparison.Ordinal) && Index(actionId, ActionScienceResetPrefix, out module))
            return ResetExperiment(vesselIndex, partInstanceId, module);
        if (actionId.StartsWith(ActionScienceTakePrefix, StringComparison.Ordinal) && Index(actionId, ActionScienceTakePrefix, out module))
            return TakeExperimentData(vesselIndex, partInstanceId, module);
        if (actionId.StartsWith(ActionScienceReviewPrefix, StringComparison.Ordinal) && Index(actionId, ActionScienceReviewPrefix, out module))
        {
            if (ScienceStateOf(vesselIndex, partInstanceId).Module(module).Data is null)
                return ActionText.NoData;
            _scienceDialogs.Enqueue(new ScienceDialogRequest(vesselIndex, VesselNameOf(vesselIndex), partInstanceId, module, ScienceDialogMode.Review));
            return null;
        }
        switch (actionId)
        {
            case ActionScienceContainerReview:
                if (ScienceStateOf(vesselIndex, partInstanceId).Stored.Count == 0)
                    return ActionText.NoData;
                _scienceDialogs.Enqueue(new ScienceDialogRequest(vesselIndex, VesselNameOf(vesselIndex), partInstanceId, ScienceDialogRequest.ContainerModule, ScienceDialogMode.Review));
                return null;
            case ActionScienceContainerStore: return StoreCarriedData(vesselIndex, partInstanceId);
            case ActionScienceContainerCollect: return CollectContainerData(vesselIndex, partInstanceId);
            case ActionScienceCollectAll: return CollectAllIntoContainer(vesselIndex, partInstanceId);
            case ActionScienceLabToggle: return ToggleLab(vesselIndex, partInstanceId);
            case ActionScienceLabCollectAll: return LabCollectAll(vesselIndex, partInstanceId);
            case ActionScienceLabClean: return AskOrCleanExperiments(vesselIndex, partInstanceId);
            case ActionScienceLabTransmit: return TransmitLabScience(vesselIndex, partInstanceId);
            case ActionScienceLabLevelUp: return LevelUpCrew(vesselIndex, partInstanceId);
            case ActionScienceTransmitAll: return TransmitAll(vesselIndex, partInstanceId);
            case ActionScienceTransmitAllCancel: return CancelTransmitAll(vesselIndex, partInstanceId);
        }
        return Txt.Get("#PERI_l4_unknown_action");
    }

    private static bool IsScienceActionId(string actionId) =>
        actionId.StartsWith("Science", StringComparison.Ordinal);

    // ---- the dialog ------------------------------------------------------------------------------------------------------------------

    /// <summary>The dialog the head should show next, or null when none is waiting (plan 405).</summary>
    public ScienceDialogRequest? PendingScienceDialog
    {
        get
        {
            // A request whose part is gone (the person boarded, the vessel was recovered) can show nothing: it is dropped.
            while (_scienceDialogs.Count > 0 && ResolveDialogVessel(_scienceDialogs.Peek()) < 0)
                _scienceDialogs.Dequeue();
            return _scienceDialogs.Count > 0 ? _scienceDialogs.Peek() : null;
        }
    }

    /// <summary>The head shows the next dialog's window; call it when that window was closed (or to discard a request).</summary>
    public void DismissScienceDialog()
    {
        if (_scienceDialogs.Count > 0)
            _scienceDialogs.Dequeue();
    }

    /// <summary>Opens the dialog on a part's holdings without a part action (the harness, a hotkey).</summary>
    public void RequestScienceDialog(ScienceDialogRequest request) => _scienceDialogs.Enqueue(request);

    private int ResolveDialogVessel(ScienceDialogRequest request)
    {
        // The vessel may have moved in the list since the request (a control switch): find it by name and part.
        if (request.VesselIndex >= 0 && request.VesselIndex < World.Vessels.Count
            && string.Equals(VesselNameOf(request.VesselIndex), request.VesselName, StringComparison.Ordinal)
            && TryFindPart(World.Vessels[request.VesselIndex], request.PartId, out _))
            return request.VesselIndex;
        for (var i = 0; i < World.Vessels.Count; i++)
            if (string.Equals(VesselNameOf(i), request.VesselName, StringComparison.Ordinal) && TryFindPart(World.Vessels[i], request.PartId, out _))
                return i;
        return -1;
    }

    /// <summary>What the dialog for <paramref name="request"/> shows now, or null when the part is gone (plan 405).</summary>
    public ScienceDialogModel? BuildScienceDialog(ScienceDialogRequest request)
    {
        var vi = ResolveDialogVessel(request);
        if (vi < 0)
            return null;
        TryFindPart(World.Vessels[vi], request.PartId, out var part);
        var partTitle = GetPartInfo(vi, request.PartId)?.DisplayName ?? part.PartName ?? "";
        var state = ScienceStateOf(vi, request.PartId);
        var entries = new List<ScienceDialogEntry>();
        if (request.Module == ScienceDialogRequest.ContainerModule)
        {
            for (var i = 0; i < state.Stored.Count; i++)
                entries.Add(DialogEntry(vi, request.PartId, part, ScienceDialogRequest.ContainerModule, i, state.Stored[i]));
        }
        else if (state.Module(request.Module).Data is { } d)
        {
            entries.Add(DialogEntry(vi, request.PartId, part, request.Module, 0, d));
        }
        var footer = "";
        if (request.Module == ScienceDialogRequest.ContainerModule)
        {
            footer = Txt.Get("#PERI_sd_footer", state.Stored.Count.ToString(CultureInfo.InvariantCulture),
                state.Stored.Sum(x => x.Amount).ToString("0.#", CultureInfo.InvariantCulture));
            if (TryLabOf(part.PartName, out var lab, out _) && lab.DataStorage > 0)
                footer = Txt.Get("#PERI_sd_footer", state.Stored.Count.ToString(CultureInfo.InvariantCulture),
                    ScienceLabRules.HeldOfCap(state.Stored.Sum(x => x.Amount), lab.DataStorage));
        }
        var title = request.Mode == ScienceDialogMode.Result && entries.Count == 1 ? entries[0].Title : Txt.Get("#PERI_sd_title");
        return new ScienceDialogModel(title, partTitle, entries, footer);
    }

    private ScienceDialogEntry DialogEntry(int vi, string partId, CraftAssemblyPart part, int module, int dataIndex, ScienceData d)
    {
        var def = ScienceExperiments?.Find(d.ExperimentId);
        var subjectLine = ShownBody(d.BodyName) + ", " + d.Situation.Words();
        if (SubjectBiomeOf(d) is { Length: > 0 } biome)
            subjectLine += ", " + biome;
        var data = d.LabBoost > 1e-9
            ? Txt.Get("#PERI_sd_data_boost", d.Amount.ToString("0.#", CultureInfo.InvariantCulture), (d.LabBoost * 100.0).ToString("0", CultureInfo.InvariantCulture))
            : Txt.Get("#PERI_sd_data", d.Amount.ToString("0.#", CultureInfo.InvariantCulture));
        var value = ScienceValueLine(d, def);
        var text = ScienceText(d.ResultKey, "");
        return new ScienceDialogEntry(module, dataIndex, d.Title, subjectLine, text, data, value, DialogButtons(vi, partId, part, module, dataIndex, d),
            TransmitEfficiencyText(System.Math.Min(1.0, System.Math.Max(0.0, d.TransmitScalar) + System.Math.Max(0.0, d.LabBoost))), TransmitWarning(d));
    }

    /// <summary>
    /// The dialog's line about what a result is worth (plan 406): the ledger's own preview of the points a recovery and a transmission would bank now (the subject's earlier progress and the
    /// cap counted), the progress so far, or the sandbox note when the game earns none. A session with another ledger set shows the plan 405 estimate.
    /// </summary>
    private string ScienceValueLine(ScienceData d, Periapsis.Data.Science.ExperimentDefinition? def)
    {
        if (def is null)
            return "";
        var inv = CultureInfo.InvariantCulture;
        if (RealScienceLedger is not { } ledger)
        {
            var rec0 = ScienceValueEstimate.Recovered(def, ScienceBodies, d.BodyName, d.Situation);
            var xmit0 = ScienceValueEstimate.Transmitted(def, ScienceBodies, d.BodyName, d.Situation, d.TransmitScalar, d.LabBoost);
            return Txt.Get("#PERI_sd_worth_about", rec0.ToString("0.#", inv), xmit0.ToString("0.#", inv));
        }
        if (!ledger.Enabled)
            return Txt.Get("#PERI_sd_sandbox");
        var factor = System.Math.Min(1.0, System.Math.Max(0.0, d.TransmitScalar) + System.Math.Max(0.0, d.LabBoost));
        var rec = ledger.Preview(ScienceEventKind.Recovered, d.ExperimentId, d.BodyName, d.Situation, d.SubjectId, d.Amount);
        var xmit = ledger.Preview(ScienceEventKind.Transmitted, d.ExperimentId, d.BodyName, d.Situation, d.SubjectId, d.Amount, factor);
        if (ResolveScienceSubject(d.ExperimentId, d.BodyName, d.Situation) is { } sv && sv.Cap > 0.0)
            return Txt.Get("#PERI_sd_worth_cap", rec.ToString("0.##", inv), xmit.ToString("0.##", inv), ledger.EarnedOf(d.SubjectId).ToString("0.##", inv), sv.Cap.ToString("0.##", inv));
        return Txt.Get("#PERI_sd_worth", rec.ToString("0.##", inv), xmit.ToString("0.##", inv));
    }

    /// <summary>Plan 770: "Transmits: 50 %" for a transmit scalar of 0.5 (the experiment's <c>xmitDataScalar</c>, with a lab's boost added, to at most 1).</summary>
    public static string TransmitEfficiencyText(double factor) =>
        Txt.Get("#PERI_sd_transmits", (System.Math.Min(1.0, System.Math.Max(0.0, factor)) * 100.0).ToString("0.#", CultureInfo.InvariantCulture));

    /// <summary>
    /// Plan 770: the warning for a transmission that will not pay in full, or empty: "Transmitting gives only 1.2 of 2.4 science" (or "gives 0 science" when the subject's transmit share is used up).
    /// Empty in a game that earns no science, with another ledger, or when the result pays what a first transmission would.
    /// </summary>
    private string TransmitWarning(ScienceData d)
    {
        if (RealScienceLedger is not { Enabled: true } ledger)
            return "";
        var inv = CultureInfo.InvariantCulture;
        var factor = System.Math.Min(1.0, System.Math.Max(0.0, d.TransmitScalar) + System.Math.Max(0.0, d.LabBoost));
        var gives = ledger.Preview(ScienceEventKind.Transmitted, d.ExperimentId, d.BodyName, d.Situation, d.SubjectId, d.Amount, factor);
        var full = ledger.PreviewFirst(d.ExperimentId, d.BodyName, d.Situation, d.Amount, factor);
        if (gives >= full - 1e-6)
            return "";
        return gives < 0.005 ? Txt.Get("#PERI_sd_gives_zero") : Txt.Get("#PERI_sd_gives_part", gives.ToString("0.##", inv), full.ToString("0.##", inv));
    }

    // The biome is the tail of the subject id after the situation token (empty when the subject carries none).
    private static string SubjectBiomeOf(ScienceData d)
    {
        var marker = "@" + d.BodyName + d.Situation.Token();
        var at = d.SubjectId.IndexOf(marker, StringComparison.Ordinal);
        return at < 0 ? "" : d.SubjectId.Substring(at + marker.Length);
    }

    private IReadOnlyList<ScienceDialogButton> DialogButtons(int vi, string partId, CraftAssemblyPart part, int module, int dataIndex, ScienceData d)
    {
        var buttons = new List<ScienceDialogButton>();
        var actor = ActorFor(vi, part.PartName);
        var inModule = module != ScienceDialogRequest.ContainerModule;
        buttons.Add(new ScienceDialogButton(ScienceDialogButton.Keep, inModule ? Txt.Get("#PERI_sd_keep") : Txt.Get("#PERI_sd_close"), true, null));
        var xmitWhy = actor == ScienceActor.None ? ActionText.NotControlled : actor == ScienceActor.Outside ? Txt.Get("#PERI_ref_go_back") : TransmitRefusal(vi, d);
        buttons.Add(new ScienceDialogButton(ScienceDialogButton.Transmit, Txt.Get("#PERI_sd_transmit"), xmitWhy is null, xmitWhy));
        if (inModule)
        {
            var resetWhy = ExperimentResetRefusal(vi, partId, module);
            buttons.Add(new ScienceDialogButton(ScienceDialogButton.Reset, Txt.Get("#PERI_act_sci_reset"), resetWhy is null, resetWhy));
            if (actor is ScienceActor.Outside or ScienceActor.Self)
            {
                var takeWhy = (ExperimentModulesOf(part.PartName) is { } ms && module < ms.Count && !ms[module].DataIsCollectable) ? Txt.Get("#PERI_ref_cannot_collect")
                    : (actor == ScienceActor.Outside ? ReachRefusal(vi, partId, DefaultScienceReachMetres) : null)
                      ?? (OwnPersonPartId(out var sv) is { } sp ? ContainerCannotTake(sv, sp, d, null, sv == vi) : Txt.Get("#PERI_act_sci_no_container"));
                buttons.Add(new ScienceDialogButton(ScienceDialogButton.Take, Txt.Get("#PERI_act_sci_take"), takeWhy is null, takeWhy));
            }
        }
        else
        {
            buttons.Add(new ScienceDialogButton(ScienceDialogButton.Discard, Txt.Get("#PERI_sd_discard"), actor != ScienceActor.None, actor == ScienceActor.None ? ActionText.NotControlled : null));
            if (World.Vessels[vi].AssemblyParts is { } parts)
            {
                foreach (var other in parts)
                {
                    if (other.PartInstanceId == partId || !TransferAllowed(vi, partId, other.PartInstanceId))
                        continue;
                    var why = ContainerCannotTake(vi, other.PartInstanceId, d, null, true);
                    buttons.Add(new ScienceDialogButton(ScienceDialogButton.TransferPrefix + other.PartInstanceId, Txt.Get("#PERI_sd_move_to", GetPartInfo(vi, other.PartInstanceId)?.DisplayName ?? other.PartName ?? ""), why is null, why));
                }
            }
        }
        if (LabTargetFor(vi, partId, d) is { } labPart)
            buttons.Add(new ScienceDialogButton(ScienceDialogButton.Lab, Txt.Get("#PERI_sd_lab"), labPart.Why is null, labPart.Why));
        return buttons;
    }

    /// <summary>
    /// Runs a click in the dialog (plan 405): <paramref name="module"/> and <paramref name="dataIndex"/> are the entry's. Returns null, or why not; the head
    /// shows the model again afterwards, and closes the window when <see cref="ScienceDialogButton.Keep"/> was pressed.
    /// </summary>
    public string? ExecuteScienceDialogAction(ScienceDialogRequest request, int module, int dataIndex, string buttonId)
    {
        var vi = ResolveDialogVessel(request);
        if (vi < 0)
            return Txt.Get("#PERI_ref_part_gone");
        var partId = request.PartId;
        TryFindPart(World.Vessels[vi], partId, out var part);
        var inModule = module != ScienceDialogRequest.ContainerModule;
        var state = ScienceStateOf(vi, partId);
        ScienceData? d = inModule ? state.Module(module).Data : dataIndex >= 0 && dataIndex < state.Stored.Count ? state.Stored[dataIndex] : null;
        if (d is null && buttonId != ScienceDialogButton.Keep)
            return ActionText.NoData;
        switch (buttonId)
        {
            case ScienceDialogButton.Keep:
                // Plan 418: a result run from inside a crewed part moves into that part's own container, freeing the experiment for the next run.
                if (inModule && d is not null && ActorFor(vi, part.PartName) == ScienceActor.Inside
                    && World.Vessels[vi].Crew is { } seated && seated.TryGetValue(partId, out var seatedNames) && seatedNames.Count > 0
                    && ContainerModulesOf(part.PartName).Count > 0
                    && ContainerCannotTake(vi, partId, d, null, true) is null
                    && ExperimentModulesOf(part.PartName) is { } mods && module < mods.Count)
                {
                    AddToContainer(vi, partId, d);
                    SetScienceState(vi, partId, ScienceStateOf(vi, partId).WithModule(AfterDataLeft(mods[module], module)));
                }
                return null;
            case ScienceDialogButton.Transmit:
                return StartTransmission(vi, partId, module, d!);
            case ScienceDialogButton.Reset:
                return ResetExperiment(vi, partId, module);
            case ScienceDialogButton.Discard:
                return DiscardStoredData(vi, partId, dataIndex);
            case ScienceDialogButton.Take:
                return TakeExperimentData(vi, partId, module);
            case ScienceDialogButton.Lab:
                return FileIntoLab(vi, partId, module, dataIndex, d!);
        }
        if (buttonId.StartsWith(ScienceDialogButton.TransferPrefix, StringComparison.Ordinal) && !inModule)
            return TransferStoredData(vi, partId, dataIndex, buttonId.Substring(ScienceDialogButton.TransferPrefix.Length));
        return Txt.Get("#PERI_l4_unknown_button");
    }

    // ---- info lines for the part window ----------------------------------------------------------------------------------------------

    /// <summary>The part window's science lines for a part (plan 405): one per experiment module, the container, a transmission under way, the lab.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> GetScienceInfoLines(int vesselIndex, string partId)
    {
        var lines = new List<KeyValuePair<string, string>>();
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part) || !HasScienceModules(part.PartName))
            return lines;
        var state = ScienceStateOf(vesselIndex, partId);
        var experiments = ExperimentModulesOf(part.PartName);
        for (var k = 0; k < experiments.Count; k++)
        {
            var ms = state.Module(k);
            var title = ScienceExperiments?.Find(experiments[k].ExperimentId)?.Title ?? experiments[k].ExperimentId;
            var status = ms.Inoperable ? Txt.Get("#PERI_ref_inoperable")
                : ms.Data is { } d ? Txt.Get("#PERI_sd_st_holds", d.Amount.ToString("0.#", CultureInfo.InvariantCulture))
                : ms.Deployed ? Txt.Get("#PERI_sd_st_used") : Txt.Get("#PERI_sd_st_ready");
            lines.Add(new KeyValuePair<string, string>("Science" + k.ToString(CultureInfo.InvariantCulture), Txt.Get("#PERI_sd_experiment_line", title, status)));
            // Plan 770: the share of the science a transmission keeps (the module's xmitDataScalar), as the original's part info shows it.
            lines.Add(new KeyValuePair<string, string>("ScienceXmit" + k.ToString(CultureInfo.InvariantCulture), TransmitEfficiencyText(experiments[k].TransmitScalar ?? 1.0)));
        }
        if (ContainerModulesOf(part.PartName).Count > 0)
            lines.Add(new KeyValuePair<string, string>("ScienceStored",
                Txt.Get("#PERI_sd_stored", state.Stored.Count.ToString(CultureInfo.InvariantCulture),
                    TryLabOf(part.PartName, out var labCap, out _) && labCap.DataStorage > 0
                        ? ScienceLabRules.HeldOfCap(state.Stored.Sum(x => x.Amount), labCap.DataStorage)
                        : state.Stored.Sum(x => x.Amount).ToString("0.#", CultureInfo.InvariantCulture))));
        if (TransmissionStatusText(vesselIndex, partId) is { } xmit)
            lines.Add(new KeyValuePair<string, string>("ScienceTransmit", xmit));
        if (LabStatusText(vesselIndex, partId) is { } lab)
            lines.Add(new KeyValuePair<string, string>("ScienceLab", lab));
        return lines;
    }
}
