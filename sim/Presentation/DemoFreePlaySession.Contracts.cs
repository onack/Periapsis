// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Data.Contracts;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Save;
using Periapsis.Sim.Science;
using Periapsis.Sim.Units;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 421 (career steps 08 and 09): the session's side of reputation and contracts. It owns the engine of a career game, builds the one-second observations the engine checks its parameters against, forwards
/// the discrete events (flag, science, recovery, a person lost), puts a stranded person in space for a rescue, applies the crew death penalty, and keeps reputation and contract progress with the launch mark a
/// revert goes back to. Sandbox and Science mode never bind it.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    public const double ContractStepSeconds = 1.0;

    private double _contractsLastUt = double.NaN;
    private IReadOnlyList<ContractTestPart>? _contractTestParts;
    private PartCatalogueKey? _contractTestPartsFor;

    private readonly record struct PartCatalogueKey(object Catalogue);

    /// <summary>The contracts engine of a career game, or null (sandbox, science, or not yet bound).</summary>
    public ContractEngine? Contracts { get; private set; }

    /// <summary>The one function that pays out and charges (milestones, contracts, the crew loss), or null outside a career game.</summary>
    public CareerRewards? Rewards { get; private set; }

    /// <summary>The reputation of a career game, or null.</summary>
    public ReputationAccount? Reputation { get; private set; }

    /// <summary>The install's contract definitions (set by the session bootstrap; the engine is bound with them).</summary>
    public ContractsCatalogue? ContractCatalogue { get; set; }

    /// <summary>The words of contracts (the install's dictionary); keys until the host sets it.</summary>
    public ContractTexts ContractTexts { get; set; } = ContractTexts.Plain;

    /// <summary>True when this is a career game with a bound contracts engine.</summary>
    public bool ContractsActive => Contracts is not null && GameModeRules.HasContracts(_gameMode);

    /// <summary>True when this is a career game with a reputation account.</summary>
    public bool ReputationActive => Reputation is not null && GameModeRules.HasReputation(_gameMode);

    /// <summary>
    /// Binds reputation, the reward function and the contracts engine to <paramref name="state"/> (the host calls it for a game whose mode has them, after setting <see cref="Funds"/>). The engine's world, host and
    /// limit are this session's; <paramref name="seed"/> is the game's seed (the first offers follow from it); <paramref name="save"/> writes <c>career.json</c>. Does nothing without
    /// <see cref="ContractCatalogue"/> (the install's definitions could not be read).
    /// </summary>
    public void BindContracts(CareerState state, int seed, Action? save)
    {
        if (ContractCatalogue is not { } catalogue)
            return;
        var flags = GameModeRules.Flags(_gameMode);
        Reputation = flags.Reputation ? new ReputationAccount(state, () => _difficulty, save, () => World.UniversalTime) : null;
        Rewards = new CareerRewards(_funds, Reputation, points => AddSciencePoints(points), () => _difficulty);
        if (!flags.Contracts)
        {
            Contracts = null;
            return;
        }
        var engine = new ContractEngine(state, catalogue, Rewards, () => _difficulty, seed, save)
        {
            World = BuildContractWorld,
            Host = new StrandedHost(this),
            ActiveLimit = () => ActiveContractLimit,
            OfferProgressChain = true,
            ShownBodyName = ShownBody, // plan 2353: the place a parameter names is shown as the body's shown name
            // Plan 1399: the Contract Configurator packs, when the install has any (the set is read on the first offer)
            ConfigContracts = new Lazy<Periapsis.Sim.Contracts.Config.ConfigContractSet?>(() => ConfigContractSource?.Value),
            ConfigWorldProvider = BuildConfigWorld,
        };
        Contracts = engine;
        engine.Notice += OnContractNotice;
        engine.Dialog += d => _contractDialogs.Add(d);
        ScienceEventRaised += OnScienceForContracts;
        PartAvailability.ContractProvides = ContractProvidesPart;
    }

    // ---- the clock ------------------------------------------------------------------------------------------------------------------------

    private void TickContracts()
    {
        if (!ContractsActive)
            return;
        var ut = World.UniversalTime;
        if (!double.IsNaN(_contractsLastUt) && System.Math.Abs(ut - _contractsLastUt) < ContractStepSeconds)
            return;
        _contractsLastUt = ut;
        SweepTourists();
        Contracts!.HomeBody = HomeBodyName;
        Contracts.Tick(ut);
        if (World.Vessels.Count > 0)
            Contracts.Observe(ut, BuildContractObservations());
    }

    // ---- messages (plan 422) ----------------------------------------------------------------------------------------------------------------

    private MissionControlModel? _missionControl;

    /// <summary>The view model of Mission Control and the tracker (one per session; it keeps the tab and the filter).</summary>
    public MissionControlModel MissionControl => _missionControl ??= new MissionControlModel(this);

    private static string RewardText(AppliedReward? r)
    {
        if (r is null)
            return "";
        var parts = new List<string>();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (System.Math.Abs(r.Funds) > 1e-9)
            parts.Add((r.Funds > 0 ? "+" : "-") + Txt.Get("#PERI_mc_x_funds", System.Math.Abs(r.Funds).ToString("N0", inv)));
        if (System.Math.Abs(r.Science) > 1e-9)
            parts.Add("+" + Txt.Get("#PERI_mc_x_science", r.Science.ToString("0.##", inv)));
        if (System.Math.Abs(r.Reputation) > 1e-9)
            parts.Add((r.Reputation > 0 ? "+" : "-") + Txt.Get("#PERI_mc_x_reputation", System.Math.Abs(r.Reputation).ToString("0.##", inv)));
        return parts.Count == 0 ? "" : string.Join(", ", parts) + ".";
    }

    /// <summary>Turns what happens to a contract into a message in the Contract category (the toast and the badge follow the log). Offers are gathered and posted once per tick.</summary>
    private void OnContractNotice(ContractNotice n)
    {
        InvalidateContractTargets();
        var t = ContractTexts;
        var c = n.Contract;
        var title = MissionControl.TitleOf(c);
        var agent = string.IsNullOrEmpty(c.Agent) ? Txt.Get("#PERI_mc_agent_default") : c.Agent;
        var reward = RewardText(n.Reward);
        string Join(params string[] lines) => string.Join("\n", lines.Where(l => !string.IsNullOrWhiteSpace(l)));
        switch (n.Kind)
        {
            case ContractNoticeKind.Offered:
                break; // plan 1560 (owner): a new offer posts no message; Mission Control lists it
            case ContractNoticeKind.Accepted:
                PostMessage(MessageCategory.Contract, MessageSeverity.Info, t.Render(ContractTextKeys.AcceptedToast), Join(t.Render(ContractTextKeys.AcceptedLine, new[] { agent, title }), reward));
                break;
            case ContractNoticeKind.ParameterComplete:
                if (n.Parameter is { } done && !c.IsMilestone)
                    PostMessage(MessageCategory.Contract, MessageSeverity.Good, t.Render(ContractTextKeys.ParameterComplete), Join(title, MissionControl.ParameterOf(done).Text));
                break;
            case ContractNoticeKind.ParameterFailed:
                if (n.Parameter is { } lost)
                    PostMessage(MessageCategory.Contract, MessageSeverity.Warning, t.Render(ContractTextKeys.ParameterFailed), Join(title, MissionControl.ParameterOf(lost).Text, n.Detail ?? ""));
                break;
            case ContractNoticeKind.Completed:
                PostMessage(MessageCategory.Contract, MessageSeverity.Good, t.Render(ContractTextKeys.ContractComplete),
                    Join(t.Render(ContractTextKeys.CompletedLine, new[] { title }), t.Render(c.CompleteKey, c.CompleteArgs), reward));
                break;
            case ContractNoticeKind.Failed:
                PostMessage(MessageCategory.Contract, MessageSeverity.Critical, t.Render(ContractTextKeys.ContractFailed),
                    Join(t.Render(ContractTextKeys.FailedLine, new[] { title }), n.Detail ?? "", reward));
                break;
            case ContractNoticeKind.DeadlineExpired:
                PostMessage(MessageCategory.Contract, MessageSeverity.Warning, t.Render(ContractTextKeys.ContractExpired),
                    Join(t.Render(ContractTextKeys.ExpiredLine, new[] { title }), reward));
                break;
            case ContractNoticeKind.Cancelled:
                PostMessage(MessageCategory.Contract, MessageSeverity.Info, t.Render(ContractTextKeys.ContractCancelled),
                    Join(t.Render(ContractTextKeys.CancelledLine, new[] { title }), reward));
                break;
            case ContractNoticeKind.Withdrawn:
                break; // never posted (plan 599)
            case ContractNoticeKind.Milestone:
                PostMessage(MessageCategory.Contract, MessageSeverity.Good, title, Join(t.Render(c.CompleteKey, c.CompleteArgs), reward));
                break;
        }
    }

    private readonly List<Periapsis.Sim.Contracts.Config.ContractDialog> _contractDialogs = new();

    /// <summary>Plan 1417: the story dialogs configured contracts have raised since the last call (oldest first); the head shows them one after another. Not saved: a dialog is shown once.</summary>
    public IReadOnlyList<Periapsis.Sim.Contracts.Config.ContractDialog> TakeContractDialogs()
    {
        if (_contractDialogs.Count == 0)
            return System.Array.Empty<Periapsis.Sim.Contracts.Config.ContractDialog>();
        var taken = _contractDialogs.ToArray();
        _contractDialogs.Clear();
        return taken;
    }

    /// <summary>Runs the contracts clock at the current time (the hub does it when Mission Control opens, so offers exist before any flight).</summary>
    public void ContractsTickNow()
    {
        if (!ContractsActive)
            return;
        Contracts!.HomeBody = HomeBodyName;
        Contracts.Tick(World.UniversalTime);
    }

    // ---- what the engine sees ---------------------------------------------------------------------------------------------------------------

    /// <summary>What the engine sees of every vessel now (flags and released clamps are not vessels in this sense).</summary>
    public IReadOnlyList<VesselObservation> BuildContractObservations()
    {
        var list = new List<VesselObservation>();
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (ContractObservationOf(i) is { } observation)
                list.Add(observation);
        }
        return list;
    }

    /// <summary>
    /// Plan 486: "Test for #7" when an accepted contract still asks for a test of the part (the editor's catalogue tile turns green with this as its tooltip), or null. A contract without a number reads "Test for a contract";
    /// several contracts read "Test for #7, #9".
    /// </summary>
    public string? ContractTestLabelOf(string partName)
    {
        if (!ContractsActive)
            return null;
        var holders = Contracts!.Active.Where(c => c.Parameters.Any(p => p.Kind == ParameterKind.TestPart && p.State == ParameterState.Incomplete && ContractPartNames.Same(p.PartName, partName))).ToList();
        if (holders.Count == 0)
            return null;
        return Txt.Get("#PERI_ct_test_for", holders.All(c => c.Number == 0) ? Txt.Get("#PERI_ct_a_contract") : string.Join(", ", holders.Where(c => c.Number > 0).Select(c => c.NumberText)));
    }

    /// <summary>
    /// Plan 771: what the engine would see of the craft being built in the editor (seats, what its parts can do, the parts, the resources aboard, the vessel type), on the launch site, or null for an empty draft.
    /// The contracts window in the editor reads its lines against this, with the same rules as in flight; the place lines stay unticked (the craft is on the ground).
    /// </summary>
    public VesselObservation? ContractObservationOfDraft(EditorAssemblyDraft draft, string vesselType = "Ship")
    {
        if (draft.Entries.Count == 0)
            return null;
        var parts = new List<PartRef>();
        var capacity = 0;
        var caps = new HashSet<string>(StringComparer.Ordinal);
        var resources = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var e in draft.Entries)
        {
            parts.Add(new PartRef(e.EntryId, e.PartName));
            capacity += CrewCapacityOf(e.PartName);
            if (PartDefinitionByName(e.PartName) is not { } definition)
                continue;
            foreach (var capability in ContractModules.CapabilitiesOf(definition))
                caps.Add(capability);
            // Plan 2361: the tanks the editor holds, with a DLL mod's (EditorPartResources), not the config's RESOURCE nodes alone.
            foreach (var spec in EditorPartResources.Of(definition, e.KeptModules))
            {
                var held = e.LaunchSettings?.ResourceFills is { } fills && fills.TryGetValue(spec.Name, out var fill) ? System.Math.Max(0.0, System.Math.Min(spec.MaxAmount, fill)) : spec.MaxAmount;
                resources[spec.Name] = (resources.TryGetValue(spec.Name, out var before) ? before : 0.0) + held;
            }
        }
        return new VesselObservation("(craft in the editor)", HomeBodyName, ContractSituation.PreLaunch, 0.0, 0.0, 0.0, null, null, null, false, Array.Empty<string>(), parts, Array.Empty<PartRef>(),
            vesselType, capacity, Array.Empty<string>(), resources, caps.OrderBy(c => c, StringComparer.Ordinal).ToList(), null);
    }

    /// <summary>Plan 486: what the engine sees of the vessel the player flies, or null when there is none (the contracts panel lights conditions against it).</summary>
    public VesselObservation? ContractObservationOfPrimary() =>
        PrimaryVesselIndex >= 0 && PrimaryVesselIndex < World.Vessels.Count ? ContractObservationOf(PrimaryVesselIndex) : null;

    /// <summary>What the engine sees of the vessel named <paramref name="name"/> (plan 426: the vessel an experiment ran on), or null when there is none or it is not one that counts.</summary>
    private VesselObservation? ContractObservationByName(string name)
    {
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (string.Equals(World.Vessels[i].Vessel.Name, name, StringComparison.Ordinal))
                return ContractObservationOf(i);
        }
        return null;
    }

    private bool _siteHoldOver;
    private bool _siteHoldTouched;
    private double _siteHoldAltitude = double.NaN;

    /// <summary>
    /// Plan 507: a craft placed on a launch site (the runway has no deck latch) reads as landed through its spawn settle, until it has touched down and left the ground again or is clearly above where it was placed.
    /// Polled by the contracts clock, so it needs no hook in the physics.
    /// </summary>
    private bool SiteHoldApplies(int i, int bodyId, bool landed, double altitude0)
    {
        if (i != PrimaryVesselIndex || !SpawnedOnPad || IsCrashed || bodyId != PadBodyId || _siteHoldOver)
            return false;
        if (double.IsNaN(_siteHoldAltitude))
        {
            // A flight resumed in the air is not a spawn settle: the first look must be near the site's own height.
            var siteAltitude = PadBodyFixedPosition.Magnitude - (FindBody(World, PadBodyId).EquatorialRadius ?? 0.0);
            if (!landed && altitude0 - siteAltitude > 30.0)
            {
                _siteHoldOver = true;
                return false;
            }
            _siteHoldAltitude = altitude0;
        }
        if (landed)
        {
            _siteHoldTouched = true;
            return true;
        }
        if (_siteHoldTouched || altitude0 - _siteHoldAltitude > 10.0)
        {
            _siteHoldOver = true;
            return false;
        }
        return true;
    }

    private VesselObservation? ContractObservationOf(int i)
    {
        {
            var entry = World.Vessels[i];
            // Plan 706: an asteroid orbits the star and is nobody's vessel: seen here it completed the star's orbit and explore records on every launch.
            if (entry.Kind is VesselKind.Flag or VesselKind.GroundFixture or VesselKind.SpaceObject)
                return null;
            var body = FindBody(World, entry.Vessel.DominantBodyId);
            if (body.Name is not { Length: > 0 } bodyName)
                return null;
            var landed = IsVesselLanded(i);
            var state = PositionOf(i, body);
            var situation = ClassifySituation(landed, body, state, IsSplashedVessel(i));
            // Plan 507: a craft just placed on the pad settles from a few cm above the deck and reads as flying until it touches down; it is on the pad (prelaunch) until it leaves under its own power
            // (the latch is cleared on lift-off), so the first-launch milestone fires on a real launch, not on the spawn settle.
            // Plan 761: a person who stepped off is never "prelaunch" (only a vessel leaves the launch site); on the ground it reads as landed.
            var onPad = entry.Kind != VesselKind.Eva && i == PrimaryVesselIndex && SpawnedOnPad && _standingOnPadDeck && !IsCrashed && body.Id == PadBodyId;
            if (onPad || SiteHoldApplies(i, body.Id, landed, altitude0: state is { } sh ? sh.Position.Magnitude - (body.EquatorialRadius ?? 0.0) : 0.0))
                situation = VesselSituation.Landed;
            var radius = body.EquatorialRadius ?? 0.0;
            var altitude = state is { } s0 ? s0.Position.Magnitude - radius : 0.0;
            var atmosphereTop = body.AtmosphereTopAltitude ?? 0.0;
            var speed = 0.0;
            double? apoapsis = null, periapsis = null, inclination = null;
            if (state is { } s)
            {
                var nearSurface = landed || (atmosphereTop > 0.0 && altitude < atmosphereTop);
                speed = nearSurface ? (s.Velocity - BodyFixedFrame.SurfaceVelocity(s.Position, body.RotationPeriod)).Magnitude : s.Velocity.Magnitude;
                if (situation is VesselSituation.Orbiting && body.Mu > 0.0)
                {
                    var el = TwoBody.ElementsFromState(body.Mu, new StateVector(s.Position, s.Velocity), World.UniversalTime, body.Id);
                    if (el.Eccentricity < 1.0 && el.SemiMajorAxis > 0.0)
                    {
                        periapsis = el.SemiMajorAxis * (1.0 - el.Eccentricity) - radius;
                        apoapsis = el.SemiMajorAxis * (1.0 + el.Eccentricity) - radius;
                        inclination = el.InclinationDegrees;
                    }
                }
            }
            var crew = entry.Crew is { } aboard ? aboard.Values.SelectMany(n => n).Distinct(StringComparer.Ordinal).ToList() : new List<string>();
            var parts = new List<PartRef>();
            var activated = new List<PartRef>();
            if (entry.AssemblyParts is { } assembly)
            {
                foreach (var part in assembly)
                {
                    var reference = new PartRef(part.PartInstanceId, part.PartName);
                    parts.Add(reference);
                    if (entry.ActivatedPartIds is { } ids && ids.Contains(part.PartInstanceId))
                        activated.Add(reference);
                }
            }
            // Plan 426: what a station, an outpost, a request row and a survey waypoint ask about.
            var traits = crew.Select(n => Roster.Find(n) is { } member ? CrewTraits.TraitName(member.Role) : "Pilot").ToList();
            var (capacity, capabilities) = ContractBuildInfoOf(entry);
            Dictionary<string, double>? resources = null;
            if (entry.Inventory is { } inventory)
            {
                resources = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var tank in inventory.Tanks)
                    resources[tank.Definition.Name] = (resources.TryGetValue(tank.Definition.Name, out var held) ? held : 0.0) + tank.Amount;
            }
            // Plan 790: the size classes of the captured asteroids the vessel holds (an ARM contract asks for one).
            // Plan 1384: only rocks that were undisturbed when this vessel grabbed them count (a rock grabbed or released before is disturbed for good).
            var heldRocks = capabilities.Contains(ContractCapabilities.Asteroid) ? Periapsis.Sim.SpaceObjects.HeldAsteroid.UndisturbedRockClasses(entry.AssemblyParts) : null;
            Vec3? bodyFixed = state is { } fixedState ? BodyFixedFrame.FromInertial(fixedState.Position, body.RotationAngleAt(World.UniversalTime)) : null;
            return new VesselObservation(
                string.IsNullOrEmpty(entry.Vessel.Name) ? "vessel " + i : entry.Vessel.Name!,
                bodyName,
                ContractSituationOf(situation, onPad),
                altitude,
                speed,
                i == PrimaryVesselIndex ? _lastAir.Density : 0.0,
                apoapsis,
                periapsis,
                inclination,
                entry.Kind == VesselKind.Eva,
                crew,
                parts,
                activated,
                VesselTypes.Effective(entry.Kind, entry.Vessel.Name, entry.TypeName),
                capacity,
                traits,
                resources,
                capabilities,
                bodyFixed,
                Biome: state is { } biomeState && _biomes?.AtInertialPosition(body.Id, biomeState.Position, body.RotationAngleAt(World.UniversalTime)) is { } biomeHere && !string.IsNullOrEmpty(biomeHere.DisplayName) ? biomeHere.DisplayName : null,
                Pid: entry.Pid,
                HeldRockClasses: heldRocks);
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Tuple<int, IReadOnlyList<string>>> _contractBuildInfo = new();

    /// <summary>The seats of a vessel and what its parts let it do (antenna, docking port, power), kept per parts list: the list is replaced when the craft changes.</summary>
    private (int Capacity, IReadOnlyList<string> Capabilities) ContractBuildInfoOf(WorldVessel entry)
    {
        if (entry.AssemblyParts is not { } assembly)
            return (0, Array.Empty<string>());
        if (_contractBuildInfo.TryGetValue(assembly, out var cached))
            return (cached.Item1, cached.Item2);
        var capacity = 0;
        var caps = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in assembly)
        {
            capacity += CrewCapacityOf(part.PartName);
            // Plan 783: a captured asteroid is a part of the vessel it hangs under (plan 697), which is what an asteroid station asks for.
            if (Periapsis.Sim.SpaceObjects.HeldAsteroid.IsRock(part))
                caps.Add(ContractCapabilities.Asteroid);
            if (PartDefinitionByName(part.PartName) is { } definition)
            {
                foreach (var capability in ContractModules.CapabilitiesOf(definition))
                    caps.Add(capability);
            }
        }
        var list = caps.OrderBy(c => c, StringComparer.Ordinal).ToList();
        _contractBuildInfo.Add(assembly, Tuple.Create<int, IReadOnlyList<string>>(capacity, list));
        return (capacity, list);
    }

    private static ContractSituation ContractSituationOf(VesselSituation situation, bool onPad) => situation switch
    {
        VesselSituation.Landed => onPad ? ContractSituation.PreLaunch : ContractSituation.Landed,
        VesselSituation.Splashed => ContractSituation.Splashed,
        VesselSituation.Flying => ContractSituation.Flying,
        VesselSituation.SubOrbital => ContractSituation.SubOrbital,
        VesselSituation.Orbiting => ContractSituation.Orbiting,
        _ => ContractSituation.Escaping,
    };

    /// <summary>What the generator reads of the game: the bodies, the parts that can be tested, what is unlocked, who can be named for a rescue.</summary>
    private ContractWorldInfo? BuildContractWorld()
    {
        if (World.Bodies.Count == 0)
            return null;
        var bodies = new List<ContractBodyInfo>();
        // Plan 782: each body's own difficulty (reach, land, return) from the body data, for the contract pricing.
        var pricingBodies = World.Bodies
            .Where(x => x.Name is { Length: > 0 })
            .Select(x => new PricingBody(x.Name!, x.ParentId is { } pid ? World.Bodies.Where(y => y.Id == pid).Select(y => y.Name).FirstOrDefault() : null, x.Mu, x.EquatorialRadius ?? 0.0, x.AtmosphereTopAltitude ?? 0.0, x.Ephemeris?.Elements.SemiMajorAxis ?? 0.0))
            .ToList();
        var homeName = World.Bodies.Where(x => x.Id == PadBodyId).Select(x => x.Name).FirstOrDefault();
        var difficulties = homeName is null ? null : ContractPricing.ComputeAll(pricingBodies, homeName);
        foreach (var b in World.Bodies)
        {
            if (b.Name is not { Length: > 0 } name)
                continue;
            var top = b.AtmosphereTopAltitude ?? 0.0;
            var home = b.Id == PadBodyId;
            // Only the home body's air is breathable: nothing in the data says otherwise (docs/36 section 4.4).
            bodies.Add(new ContractBodyInfo(name, home, b.ParentId is null, top > 0.0, home && top > 0.0, b.EquatorialRadius ?? 0.0, top, b.SphereOfInfluenceRadius, ScienceBodies?.Find(name)?.Recovery ?? 1.0,
                home ? (StockPadLatitudeDegrees, StockPadLongitudeDegrees) : null,
                // Plan 609: a body the surface model knows nothing of (a gas giant) has no ground to land or leave a part on. [H]: the install names no flag for it.
                ElevationSampler is null || ElevationSampler.HasTerrain(b.Id),
                b.ParentId is { } parentId ? World.Bodies.Where(x => x.Id == parentId).Select(x => x.Name).FirstOrDefault() : null,
                difficulties is not null && difficulties.TryGetValue(name, out var difficulty) ? difficulty : null));
        }
        var parts = ContractTestPartsOf();
        return new ContractWorldInfo(
            bodies,
            parts,
            name => PartDefinitionByName(name) is { } d && PartAvailability.IsAvailable(d),
            name => PartDefinitionByName(name) is { } d ? PartDisplayName(d) : name,
            seed => CrewNames.Generate(unchecked(ApplicantSeed * 31 + seed), 12).First(n => Roster.Find(n) is null),
            IsLandPoint,
            (part, module) => PartDefinitionByName(part) is { } d && ContractModules.Has(d, module),
            UnlockedPartHasModule,
            ContractPartCanWork,
            StrandableParts(),
            UnlockedProbeCore,
            UnlockedCapability,
            RescueCabins(),
            SurveyScienceRemaining,
            BuildContractObservations,
            ResearchSubjectsAt,
            TerrainHeightPoint,
            ContractCometsNow,
            ContractObjectBodiesNow,
            UnlockedCrewSeat,
            () => LimitsOf(FacilityBuildings.AstronautComplex).Eva != false,
            UnlockedPartModuleType);
    }

    /// <summary>
    /// Plan 2361 (E): a part the player has unlocked carries a module of the type named (<c>partModuleType = Engine</c>: an engine of any kind, a stock
    /// engine or a DLL one the provider supplies, read as <see cref="DemoEngineModule.TryParseDefinitionEngine"/> reads it).
    /// </summary>
    private bool UnlockedPartModuleType(string type)
    {
        if (type != "Engine" || TechParts is not { } catalogue)
            return false;
        foreach (var part in catalogue.Parts)
        {
            if (!part.HiddenFromCatalogue && PartAvailability.IsUnlocked(part)
                && DemoEngineModule.TryParseDefinitionEngine(part, false, out var engine) && engine is not null && engine.VacuumIspSeconds > 0)
                return true;
        }
        return false;
    }

    /// <summary>Plan 814: the height of the ground above the datum at a point of <paramref name="bodyName"/> (latitude and longitude in degrees, body-fixed), metres; null without terrain data for it.</summary>
    private double? TerrainHeightPoint(string bodyName, double latitudeDegrees, double longitudeDegrees)
    {
        if (ElevationSampler is not { } sampler)
            return null;
        foreach (var body in World.Bodies)
        {
            if (!string.Equals(body.Name, bodyName, StringComparison.Ordinal))
                continue;
            if (body.EquatorialRadius is not double radius || radius <= 0.0 || !sampler.HasTerrain(body.Id))
                return null;
            var direction = BodyFixedFrame.ToCartesian(latitudeDegrees * System.Math.PI / 180.0, longitudeDegrees * System.Math.PI / 180.0, 1.0);
            var (elevationLatitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(direction);
            return SurfaceQuery.GroundRadius(body, sampler, elevationLatitude, elevationLongitude) - radius;
        }
        return null;
    }

    /// <summary>
    /// Plan 783 (field research): the subjects of the experiments the player has a part for, at <paramref name="bodyName"/> in the given science situations: one per biome where the experiment is biome-bound there, with the
    /// science the ledger would still bank for a first recovery (<see cref="SurveyScienceRemaining"/>'s figure). Empty without a ledger that earns science, an experiment catalogue or a part catalogue.
    /// </summary>
    private IReadOnlyList<ResearchSubjectOption> ResearchSubjectsAt(string bodyName, IReadOnlyCollection<ScienceSituation> situations)
    {
        if (RealScienceLedger is not { Enabled: true } ledger || ScienceExperiments is not { } experiments || TechParts is not { } parts || World.Bodies.FirstOrDefault(x => x.Name == bodyName) is not { Name: not null } body)
            return Array.Empty<ResearchSubjectOption>();
        var air = (body.AtmosphereTopAltitude ?? 0.0) > 0.0;
        var unlocked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts.Parts)
        {
            if (part.HiddenFromCatalogue || !PartAvailability.IsAvailable(part))
                continue;
            foreach (var module in part.SourceNode.Nodes)
            {
                if (string.Equals(module.Name, "MODULE", StringComparison.Ordinal) && module.GetValues("name") is { Count: > 0 } names && names[0].Trim() == "ModuleScienceExperiment"
                    && module.GetValues("experimentID") is { Count: > 0 } ids)
                    unlocked.Add(ids[0].Trim());
            }
        }
        var biomes = _biomes?.BiomesOf(body.Id) ?? Array.Empty<BiomeResult>();
        var list = new List<ResearchSubjectOption>();
        foreach (var def in experiments.All)
        {
            if (!unlocked.Contains(def.Id) || (def.RequiredExperimentLevel is double level && level > ScienceExperimentLevel))
                continue;
            foreach (var situation in situations)
            {
                if (ScienceSubjects.Availability(def, situation, air) != ExperimentAvailability.Available)
                    continue;
                var places = def.BiomeBoundIn(situation.ToMask()) && biomes.Count > 0 ? biomes.Select(b => (BiomeResult?)b).ToList() : new List<BiomeResult?> { null };
                foreach (var biome in places)
                {
                    var subject = ScienceSubjects.Build(def, bodyName, situation, biome?.Key);
                    var remaining = ledger.Preview(ScienceEventKind.Recovered, def.Id, bodyName, situation, subject.Id, def.BaseValue * def.DataScale, 1.0);
                    if (remaining > 0.0)
                        list.Add(new ResearchSubjectOption(def.Id, def.Title, bodyName, situation, subject.BiomeKey, biome?.DisplayName, subject.Id, remaining,
                            biome is { } b ? NearestBiomeDistanceMetres(body.Id, body.EquatorialRadius ?? 0.0, b.Key) : null));
                }
            }
        }
        return list;
    }

    private readonly Dictionary<int, Dictionary<string, double>> _biomeSiteDistances = new();

    /// <summary>
    /// Plan 801 (owner design choice, <c>[H]</c>): the great-circle distance from the body's launch site to the nearest cell of the biome <paramref name="biomeKey"/>, found on a 2 degree grid of the biome
    /// map (the nearest cell, not the centroid; the surface or water situation is not told apart). Null when the body has no known site (only the home body has one) or no biome map.
    /// </summary>
    private double? NearestBiomeDistanceMetres(int bodyId, double radius, string biomeKey)
    {
        if (_biomes is null || !_biomes.HasMap(bodyId) || bodyId != PadBodyId || radius <= 0.0)
            return null;
        if (!_biomeSiteDistances.TryGetValue(bodyId, out var byBiome))
        {
            byBiome = new Dictionary<string, double>(StringComparer.Ordinal);
            var home = new ContractBodyInfo("", true, false, false, false, radius, 0.0, 0.0, 1.0, (StockPadLatitudeDegrees, StockPadLongitudeDegrees));
            for (var lat = -89.0; lat <= 89.0; lat += 2.0)
                for (var lon = -179.0; lon <= 179.0; lon += 2.0)
                    if (_biomes.AtGeodeticDegrees(bodyId, lat, lon) is { } cell
                        && ContractGenerator.DistanceFromSite(home, lat, lon) is { } d
                        && (!byBiome.TryGetValue(cell.Key, out var best) || d < best))
                        byBiome[cell.Key] = d;
            _biomeSiteDistances[bodyId] = byBiome;
        }
        return byBiome.TryGetValue(biomeKey, out var metres) ? metres : null;
    }

    /// <summary>
    /// Plan 782 (owner, 2026-10-30): the science the ledger would still bank for <paramref name="experimentId"/> at a survey waypoint of <paramref name="band"/> at a body, latitude and longitude. A ground waypoint is
    /// landed science, one in the air low or high flying (a body without air: space low), one above the air space low (without air: space high) (<c>[H]</c>). Null when no figure applies.
    /// </summary>
    private double? SurveyScienceRemaining(string experimentId, string bodyName, WaypointBand band, double latitudeDegrees, double longitudeDegrees)
    {
        if (RealScienceLedger is not { Enabled: true } ledger || ScienceExperiments?.Find(experimentId) is not { } def)
            return null;
        var body = World.Bodies.FirstOrDefault(x => x.Name == bodyName);
        if (body.Name is null)
            return null;
        var air = (body.AtmosphereTopAltitude ?? 0.0) > 0.0;
        var situation = band switch
        {
            WaypointBand.Ground => Periapsis.Sim.Science.ScienceSituation.Landed,
            WaypointBand.Low => air ? Periapsis.Sim.Science.ScienceSituation.FlyingLow : Periapsis.Sim.Science.ScienceSituation.InSpaceLow,
            _ => air ? Periapsis.Sim.Science.ScienceSituation.InSpaceLow : Periapsis.Sim.Science.ScienceSituation.InSpaceHigh,
        };
        var biome = _biomes?.At(body.Id, latitudeDegrees * System.Math.PI / 180.0, longitudeDegrees * System.Math.PI / 180.0);
        var subjectId = Periapsis.Sim.Science.ScienceSubjects.Build(def, bodyName, situation, biome?.Key).Id;
        return ledger.Preview(Periapsis.Sim.Science.ScienceEventKind.Recovered, def.Id, bodyName, situation, subjectId, def.BaseValue * def.DataScale, 1.0);
    }

    /// <summary>Plan 636: true when a part the player has unlocked gives the capability (antenna, docking port, power).</summary>
    private bool UnlockedCapability(string capability)
    {
        if (TechParts is not { } catalogue)
            return true; // no part catalogue to judge by (a bare session): not gated
        foreach (var part in catalogue.Parts)
        {
            // Plan 1488: a part lent for an accepted test contract is not an unlocked part (IsUnlocked, not IsAvailable): it never makes a station or an outpost offerable.
            if (!part.HiddenFromCatalogue && PartAvailability.IsUnlocked(part) && ContractModules.CapabilitiesOf(part).Contains(capability))
                return true;
        }
        return false;
    }

    /// <summary>Plan 1488: true when a part the player has unlocked has a seat for a crew member (a station or an outpost is crewed; the seats of a built craft are summed over all its parts).</summary>
    private bool UnlockedCrewSeat()
    {
        if (TechParts is not { } catalogue)
            return true; // no part catalogue to judge by (a bare session): not gated
        foreach (var part in catalogue.Parts)
        {
            if (!part.HiddenFromCatalogue && PartAvailability.IsUnlocked(part) && PartCrewCapacity.Read(part) > 0)
                return true;
        }
        return false;
    }

    /// <summary>Plan 636: true when a part the player has unlocked is a probe core (a command part that needs no crew).</summary>
    private bool UnlockedProbeCore()
    {
        if (TechParts is not { } catalogue)
            return true; // no part catalogue to judge by (a bare session): not gated
        foreach (var part in catalogue.Parts)
        {
            if (!part.HiddenFromCatalogue && PartAvailability.IsAvailable(part) && ContractModules.Has(part, "ModuleCommand") && CommandModuleData.MinimumCrew(part) is { } crew && crew <= 0)
                return true;
        }
        return false;
    }

    private IReadOnlyList<ContractPartOption>? _strandableParts;
    private PartCatalogue? _strandableFor;

    /// <summary>
    /// Plan 609: the parts a recovery contract can leave stranded: a part the catalogue lists, between 50 kg and 2.5 t (a small piece a crew could take home), whatever the player has unlocked (it is found, not built).
    /// <c>[H]</c>: the install gives no list.
    /// </summary>
    private IReadOnlyList<ContractPartOption>? StrandableParts()
    {
        if (TechParts is not { } catalogue)
            return null;
        if (_strandableParts is not null && ReferenceEquals(_strandableFor, catalogue))
            return _strandableParts;
        var list = new List<ContractPartOption>();
        foreach (var part in catalogue.Parts)
        {
            if (!part.HiddenFromCatalogue && MassUnits.PartMassKg(part) is { } kg && kg >= 50.0 && kg <= 2500.0)
                list.Add(new ContractPartOption(part.Name, PartDisplayName(part)));
        }
        _strandableFor = catalogue;
        _strandableParts = list;
        return list;
    }

    /// <summary>
    /// False when a part cannot work with the parts the player has or could test: an engine whose propellant is gathered by a part (the jets' intake air) needs at least one available part that gathers it.
    /// The dependency is read from the engine's propellants and the intake modules, not from a list of names.
    /// </summary>
    private bool ContractPartCanWork(string partName)
    {
        if (PartDefinitionByName(partName) is not { } def || !DemoEngineModule.TryParseDefinitionEngine(def, false, out var spec) || spec is null) // plan 2361 (C): a DLL jet needs its intake too
            return true;
        _intakeSpecsByPartName ??= BuildIntakeSpecs();
        foreach (var propellant in spec.Propellants)
        {
            var gatherers = _intakeSpecsByPartName.Where(kv => string.Equals(kv.Value.ResourceName, propellant.Name, StringComparison.Ordinal)).ToList();
            if (gatherers.Count == 0)
                continue; // a tank resource, not gathered
            if (!gatherers.Any(kv => PartDefinitionByName(kv.Key) is { } gatherer && PartAvailability.IsAvailable(gatherer)))
                return false;
        }
        return true;
    }

    /// <summary>The "Run test" action of a part that an accepted contract tests and that is not staged (the staged ones are tested by activating them), or null when it is not offered.</summary>
    private PartAction? RunTestAction(int vesselIndex, string partName, bool isControlled)
    {
        if (!ContractsActive || Contracts!.ActiveTestFor(partName) is not { UseStaging: false } parameter)
            return null;
        var (enabled, reason) = ContractRunTestState(parameter, isControlled, isControlled ? ContractObservationOf(vesselIndex) : null, ShownBody);
        return new PartAction(ActionRunTest, Periapsis.Data.Localization.OwnText.Get("#PERI_act_run_test"), enabled, reason);
    }

    /// <summary>Whether the "Run test" action can be used now, and when not why (not controlled, or the first unmet parameter).</summary>
    public static (bool Enabled, string? Reason) ContractRunTestState(ContractParameter parameter, bool isControlled, VesselObservation? observation, Func<string, string>? shownBody = null)
    {
        if (!isControlled)
            return (false, ActionText.NotControlled);
        if (observation is null)
            return (false, Txt.Get("#PERI_ct_pos_unknown"));
        var refusal = ContractEngine.TestRefusal(parameter, observation, shownBody);
        return (refusal is null, refusal);
    }

    /// <summary>Plan 507: decoupler-type parts are about to fire on <paramref name="vesselIndex"/>: a part test of one is judged on the vessel as it is now, before the split.</summary>
    private void NoteDecouplersFiring(int vesselIndex, IEnumerable<string> partIds)
    {
        if (!ContractsActive || vesselIndex < 0 || vesselIndex >= World.Vessels.Count || ContractObservationOf(vesselIndex) is not { } observation)
            return;
        var entry = World.Vessels[vesselIndex];
        Contracts!.OnPartsActivated(observation, partIds.Select(id => new PartRef(id, PartNameOf(entry, id))), World.UniversalTime);
    }

    /// <summary>
    /// Plan 513: the staging press is about to fire stage <paramref name="firedStage"/> of <paramref name="vesselIndex"/>: every part in it that staging acts on (an engine, a parachute, a fairing, a decoupler, separator or clamp,
    /// or any other stage-action module) is a part test judged at this moment, on the vessel as it stands before the stage changes anything. Engines and the like are also seen by the polled check; the parts that leave
    /// the vessel (and fairings whose craft carries no shell) are seen only here.
    /// </summary>
    private void NoteStagedPartsFiring(int vesselIndex, int firedStage)
    {
        if (!ContractsActive || vesselIndex < 0 || vesselIndex >= World.Vessels.Count || _partCatalogueByName is null)
            return;
        var entry = World.Vessels[vesselIndex];
        if (entry.AssemblyParts is not { Count: > 0 } parts)
            return;
        List<string>? ids = null;
        foreach (var part in parts)
        {
            if (part.Stage != firedStage || !_partCatalogueByName.TryGetValue(part.PartName, out var def))
                continue;
            if (part.Fairing is not null || IsEnginePart(part, _partCatalogueByName) || PartStagingEligibility.HasStageAction(def) || PartStagingEligibility.IsDecouplerOrClamp(def) || PartStagingEligibility.IsParachute(def))
                (ids ??= new List<string>()).Add(part.PartInstanceId);
        }
        if (ids is not null)
            NoteDecouplersFiring(vesselIndex, ids);
    }

    /// <summary>Runs the contract test of a part by hand (<see cref="ActionRunTest"/>). Null when it counted, else why it did not.</summary>
    private string? RunContractTest(int vesselIndex, string partInstanceId)
    {
        if (!ContractsActive)
            return Txt.Get("#PERI_ct_no_test");
        var entry = World.Vessels[vesselIndex];
        var partName = PartNameOf(entry, partInstanceId);
        if (ContractObservationOf(vesselIndex) is not { } observation)
            return Txt.Get("#PERI_ct_pos_unknown");
        return Contracts!.RunTest(observation, new PartRef(partInstanceId, partName), World.UniversalTime);
    }

    /// <summary>True when the point (latitude and longitude in degrees, body-fixed) is dry land of <paramref name="bodyName"/>: above the datum, or on a body that has no sea (plan 426: a survey waypoint is never in the water).</summary>
    private bool IsLandPoint(string bodyName, double latitudeDegrees, double longitudeDegrees)
    {
        if (ElevationSampler is not { } sampler)
            return true;
        BodyRecord? found = null;
        foreach (var b in World.Bodies)
        {
            if (string.Equals(b.Name, bodyName, StringComparison.Ordinal))
                found = b;
        }
        if (found is not { } body || body.EquatorialRadius is not double radius || radius <= 0.0)
            return true;
        var direction = BodyFixedFrame.ToCartesian(latitudeDegrees * System.Math.PI / 180.0, longitudeDegrees * System.Math.PI / 180.0, 1.0);
        var (elevationLatitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(direction);
        return SurfaceQuery.GroundRadius(body, sampler, elevationLatitude, elevationLongitude) > radius + 2.0 || !sampler.FloorsContactAtDatum(body.Id);
    }

    /// <summary>True when a part the player has unlocked has the module (a resource request is asked for when the player could meet it).</summary>
    private bool UnlockedPartHasModule(string module)
    {
        if (TechParts is not { } catalogue)
            return false;
        foreach (var part in catalogue.Parts)
        {
            if (!part.HiddenFromCatalogue && PartAvailability.IsUnlocked(part) && ContractModules.Has(part, module))
                return true;
        }
        return false;
    }

    private IReadOnlyList<ContractTestPart> ContractTestPartsOf()
    {
        if (TechParts is not { } catalogue)
            return Array.Empty<ContractTestPart>();
        if (_contractTestParts is not null && _contractTestPartsFor is { } key && ReferenceEquals(key.Catalogue, catalogue))
            return _contractTestParts;
        var list = new List<ContractTestPart>();
        foreach (var part in catalogue.Parts)
        {
            if (part.HiddenFromCatalogue || TestSubjectData.ReadPart(part) is not { } module)
                continue;
            list.Add(new ContractTestPart(part.Name, PartDisplayName(part), module));
        }
        _contractTestPartsFor = new PartCatalogueKey(catalogue);
        _contractTestParts = list;
        return list;
    }

    /// <summary>True when an accepted, unfinished test contract asks for this part: it can be built into a craft whatever the tree says (plan 421; the original hands such parts out with the contract, <c>[H]</c>).</summary>
    private bool ContractProvidesPart(string partName) =>
        ContractsActive && Contracts!.Active.Any(c => c.Parameters.Any(p => p.Kind == ParameterKind.TestPart && p.State == ParameterState.Incomplete && ContractPartNames.Same(p.PartName, partName)));

    // ---- events ---------------------------------------------------------------------------------------------------------------------------

    private void OnScienceForContracts(ScienceEvent ev)
    {
        // Plan 426: an experiment that ran is a survey waypoint's moment (where the vessel is, now).
        if (ContractsActive && !string.IsNullOrEmpty(ev.SubjectId) && !string.IsNullOrEmpty(ev.BodyName) && ev.Kind != ScienceEventKind.LabProcessed)
        {
            var way = ev.Kind switch
            {
                ScienceEventKind.Collected => ConfigScienceWay.Collected,
                ScienceEventKind.Transmitted => ConfigScienceWay.Transmitted,
                _ => ConfigScienceWay.Recovered,
            };
            Contracts!.OnScienceResult(new ConfigScienceResult(way, ev.SubjectId, ev.ExperimentId, ev.BodyName, ev.Situation, ev.Factor), World.UniversalTime);
        }
        if (ContractsActive && ev.Kind == ScienceEventKind.Collected && !string.IsNullOrEmpty(ev.ExperimentId))
            Contracts!.OnExperiment(ev.ExperimentId, ContractObservationByName(ev.VesselName), World.UniversalTime);
        if (!ContractsActive || ev.Kind is not (ScienceEventKind.Transmitted or ScienceEventKind.Recovered or ScienceEventKind.LabRecovered))
            return;
        ScienceScope? scope = ev.Situation switch
        {
            ScienceSituation.Landed or ScienceSituation.Splashed => ScienceScope.Surface,
            ScienceSituation.InSpaceLow or ScienceSituation.InSpaceHigh => ScienceScope.Space,
            _ => null,
        };
        if (!string.IsNullOrEmpty(ev.BodyName))
            Contracts!.OnScience(ev.BodyName, scope, World.UniversalTime, ev.SubjectId, ev.ExperimentId, ev.ValueEstimate, ev.Source);
    }

    private void ContractsFlagPlanted(string body)
    {
        if (ContractsActive)
            Contracts!.OnFlagPlanted(body, World.UniversalTime);
    }

    /// <summary>People died with their vessel: reputation falls for each, and a rescue of one of them fails. A person who goes missing and returns is not this (the terminate path does not call it).</summary>
    private void ContractsCrewKilled(IReadOnlyList<string> lost)
    {
        if (ReputationActive && lost.Count > 0)
        {
            var penalty = ReputationTuning.CrewLossPenalty(ContractCatalogue) * lost.Count;
            var applied = Rewards!.Apply(new CareerReward(RewardReason.CrewLoss, string.Join(", ", lost), Reputation: -penalty));
            // Plan 427: the penalty is told on the screen, not only in the reputation log.
            if (System.Math.Abs(applied.Reputation) > 1e-9)
                PostMessage(MessageCategory.Crew, MessageSeverity.Warning, Txt.Get("#PERI_ct_rep_title", CareerFormat.Delta(CareerCurrency.Reputation, applied.Reputation)), Txt.Get("#PERI_ct_lost_with", string.Join(", ", lost)), toast: true);
        }
        if (ContractsActive)
            Contracts!.OnPersonLost(lost, World.UniversalTime);
    }

    private void ContractsVesselRecovered(string vessel, IReadOnlyList<string> crew, IReadOnlyList<string> partIds)
    {
        if (ContractsActive && (crew.Count > 0 || partIds.Count > 0))
            Contracts!.OnRecovered(crew, vessel, World.UniversalTime, partIds);
    }

    private void ContractsVesselTerminated(IReadOnlyList<string> crew, IReadOnlyList<string> partIds)
    {
        if (ContractsActive && partIds.Count > 0)
            Contracts!.OnPartsLost(partIds, World.UniversalTime);
        if (ContractsActive && crew.Count > 0)
            Contracts!.OnPersonLost(crew, World.UniversalTime);
    }

    private void ContractsLaunchMark()
    {
        Reputation?.MarkLaunch(Messages.LastId);
        Contracts?.MarkLaunch();
    }

    private void ContractsLaunchRestore()
    {
        // Plan 519: a revert cancels the flight's changes outright: the reputation log and the messages go back to the launch, nothing is posted for the revert.
        if (Reputation?.LaunchMessageId is { } messageId)
            Messages.DeleteAfter(messageId);
        _careerToasts.Clear();
        Reputation?.RestoreLaunch();
        Contracts?.RestoreLaunch();
    }

    private void ContractsLaunchClear()
    {
        Reputation?.ClearLaunchMark();
        Contracts?.ClearLaunchMark();
    }

    // ---- what the screens and the debug window call -----------------------------------------------------------------------------------

    /// <summary>Accepts an offer now; null on success, else the refusal text.</summary>
    public string? AcceptContract(int id) =>
        ContractsActive ? Contracts!.Accept(id, World.UniversalTime, World.Vessels.Count > 0 ? BuildContractObservations() : Array.Empty<VesselObservation>()) : Txt.Get("#PERI_ct_career_rule");

    public string? DeclineContract(int id) => ContractsActive ? Contracts!.Decline(id, World.UniversalTime) : Txt.Get("#PERI_ct_career_rule");

    public string? CancelContract(int id) => ContractsActive ? Contracts!.Cancel(id, World.UniversalTime) : Txt.Get("#PERI_ct_career_rule");

    /// <summary>The debug refresh: throws the unaccepted offers away and makes new ones.</summary>
    public int RefreshContractOffers()
    {
        if (!ContractsActive)
            return 0;
        Contracts!.HomeBody = HomeBodyName;
        var made = Contracts.RefreshOffers(World.UniversalTime, replace: true);
        return made;
    }

    /// <summary>The debug cheat: reputation up or down by <paramref name="amount"/>, undiminished by the difficulty. Career only.</summary>
    public void AddReputation(double amount)
    {
        if (ReputationActive)
            Reputation!.Add(amount, ReputationReason.Cheat, "Debug", scale: false);
    }

    // ---- a stranded person --------------------------------------------------------------------------------------------------------------------

    private sealed class StrandedHost : IContractHost
    {
        private readonly DemoFreePlaySession _session;

        public StrandedHost(DemoFreePlaySession session) => _session = session;

        public bool SpawnStranded(string person, string body, double altitudeMetres) => _session.SpawnStrandedPerson(person, body, altitudeMetres);

        public void RemoveStranded(string person) => _session.RemoveStrandedPerson(person);

        public string? SpawnStrandedPart(string vesselName, string partName, string body, double altitudeMetres, double? latitudeDegrees, double? longitudeDegrees) =>
            _session.SpawnStrandedPart(vesselName, partName, body, altitudeMetres, latitudeDegrees, longitudeDegrees);

        public void RemoveStrandedPart(string partId) => _session.RemoveStrandedPart(partId);

        public string? SpawnStrandedCabin(string vesselName, string partName, string person, string body, double altitudeMetres) =>
            _session.SpawnStrandedCabin(vesselName, partName, person, body, altitudeMetres);

        public string? SpawnContractVessel(ContractVesselSpec spec) => _session.SpawnContractVessel(spec);

        public void RemoveContractVessel(string vesselKey) => _session.RemoveContractVessel(vesselKey);

        public bool AddTourists(IReadOnlyList<string> names) => _session.AddTourists(names);

        public void RemoveTourists(IReadOnlyList<string> names) => _session.RemoveTourists(names);

        public bool AddPeople(IReadOnlyList<ContractPerson> people) => _session.AddPeople(people);

        public void RemovePeople(IReadOnlyList<string> names) => _session.RemovePeople(names);

        public void ChangePerson(string name, string type, string? trait) => _session.ChangePerson(name, type, trait);

        public void AwardExperience(string name, double points) => _session.AwardExperience(name, points);
    }

    /// <summary>Puts a tour's tourists in the roster, available for a seat (plan 426); a name that is already there stays as it is. False when a name belongs to someone who is not a tourist.</summary>
    public bool AddTourists(IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            if (Roster.Find(name) is { } existing && existing.Role != CrewRole.Tourist)
                return false;
        }
        foreach (var name in names)
        {
            if (Roster.Find(name) is null)
                World.Roster.Add(new CrewMember(name, CrewRole.Tourist, CrewStatus.Available, SaveType: "Tourist"));
        }
        return true;
    }

    private readonly HashSet<string> _touristsToRemove = new(StringComparer.Ordinal);

    /// <summary>
    /// Takes tourists out of the roster again when their tour has ended (plan 426): the ones in the roster as tourists and not outside or aboard something go at once; those aboard (a recovery tells the
    /// contract before it frees the seats) go as soon as they are back, which <see cref="SweepTourists"/> sees.
    /// </summary>
    public void RemoveTourists(IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            if (Roster.Find(name) is not { Role: CrewRole.Tourist } member)
                continue;
            if (member.Status is CrewStatus.Available or CrewStatus.Lost or CrewStatus.Missing)
                World.Roster.Remove(name);
            else
                _touristsToRemove.Add(name);
        }
    }

    /// <summary>Takes the tourists whose tour ended and who have since got back out of the roster.</summary>
    private void SweepTourists()
    {
        // Plan 744: stateless, so it also holds after a save and load (the pending set below is memory only): a tourist in the roster whom no active tour holds goes as soon as they are back (never any other role).
        if (Contracts is { } engine)
        {
            var held = new HashSet<string>(engine.Book.ActiveContracts.SelectMany(c => c.SpawnedPeople).Concat(engine.ConfigHeldPeople()), StringComparer.Ordinal);
            foreach (var member in Roster.Members.ToList())
            {
                if (member.Role == CrewRole.Tourist && !held.Contains(member.Name) && member.Status is CrewStatus.Available or CrewStatus.Lost or CrewStatus.Missing)
                    World.Roster.Remove(member.Name);
            }
            // plan 1405: people a finished configured contract left in the roster aboard something go as soon as they are back
            foreach (var name in _peopleToRemove.ToList())
            {
                if (Roster.Find(name) is not { } person || person.Status is CrewStatus.Available or CrewStatus.Lost or CrewStatus.Missing)
                {
                    World.Roster.Remove(name);
                    _peopleToRemove.Remove(name);
                }
            }
        }
        _touristsToRemove.Clear();
    }

    /// <summary>Puts <paramref name="person"/> outside a vessel in a circular orbit of <paramref name="bodyName"/> at <paramref name="altitudeMetres"/>, on rails, in the roster as outside. False when the body is unknown.</summary>
    public bool SpawnStrandedPerson(string person, string bodyName, double altitudeMetres)
    {
        BodyRecord? found = null;
        foreach (var b in World.Bodies)
        {
            if (string.Equals(b.Name, bodyName, StringComparison.Ordinal))
                found = b;
        }
        if (found is not { } body || body.Mu <= 0.0 || (body.EquatorialRadius ?? 0.0) <= 0.0)
            return false;
        var radius = (body.EquatorialRadius ?? 0.0) + System.Math.Max(0.0, altitudeMetres);
        var speed = System.Math.Sqrt(body.Mu / radius);
        var ut = World.UniversalTime;
        OrbitalElements elements;
        try
        {
            elements = TwoBody.ElementsFromState(body.Mu, new StateVector(new Vec3(radius, 0.0, 0.0), new Vec3(0.0, speed, 0.0)), ut, body.Id);
        }
        catch (ArgumentException)
        {
            return false;
        }
        var partId = EvaPartName + "_" + System.Math.Abs(person.GetHashCode()).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var propellant = new ResourceDefinition(EvaPropellantName, EvaMotion.PropellantKgPerUnit);
        var inventory = new ResourceInventory(EvaMotion.DryMassKg, new[]
        {
            ResourceTank.Create(propellant, EvaMotion.PropellantCapacityUnits, EvaMotion.PropellantCapacityUnits, flowMode: ResourceFlowMode.NoFlow, ownerPartInstanceId: partId),
        });
        if (Roster.Find(person) is null)
        {
            var roles = new[] { CrewRole.Pilot, CrewRole.Engineer, CrewRole.Scientist };
            World.Roster.Add(new CrewMember(person, roles[System.Math.Abs(person.GetHashCode()) % roles.Length], CrewStatus.Eva));
        }
        else
        {
            World.Roster.SetStatus(person, CrewStatus.Eva);
        }
        World.AddVessel(new WorldVessel(
            new RailsVessel(body.Id, elements, ut, person),
            Inventory: inventory,
            PartNames: new[] { EvaPartName },
            Sit: null,
            AssemblyParts: new[] { new CraftAssemblyPart(partId, EvaPartName, new Pose(Vec3.Zero, Quat.Identity), inventory.TotalMassKg) },
            Attitude: Quat.Identity,
            OnRails: true,
            Crew: new Dictionary<string, IReadOnlyList<string>> { [partId] = new[] { person } },
            Kind: VesselKind.Eva));
        return true;
    }

    /// <summary>
    /// Plan 609: strands a one-part craft of <paramref name="partName"/> called <paramref name="vesselName"/>, on rails: in a circular orbit of <paramref name="bodyName"/> at <paramref name="altitudeMetres"/> (at an angle
    /// that follows from its name, so two stranded things do not share a point), or, when <paramref name="latitudeDegrees"/> is given, resting on the ground there. Returns the part's instance id, or null when the body or the part is
    /// unknown. The craft is a probe (not debris: it can be recovered, docked with or grabbed).
    /// </summary>
    public string? SpawnStrandedPart(string vesselName, string partName, string bodyName, double altitudeMetres, double? latitudeDegrees, double? longitudeDegrees, string? person = null)
    {
        if (BodyNamed(bodyName) is not { } body || body.Mu <= 0.0 || (body.EquatorialRadius ?? 0.0) <= 0.0 || PartDefinitionByName(partName) is not { } def)
            return null;
        var massKg = MassUnits.PartMassKg(def) ?? 1.0;
        var ut = World.UniversalTime;
        // Plan 777: unique for good (an index and a clock second could repeat after a vessel is removed); the contract finds the stranded craft by this id, not by its name.
        var partId = partName + "_stranded_" + Periapsis.Sim.World.World.NewPid()[..12];
        var parts = new[] { new CraftAssemblyPart(partId, partName, new Pose(Vec3.Zero, Quat.Identity), massKg) };
        var inventory = new ResourceInventory(massKg);
        if (latitudeDegrees is double lat && longitudeDegrees is double lon)
        {
            var unit = BodyFixedFrame.ToCartesian(lat * System.Math.PI / 180.0, lon * System.Math.PI / 180.0, 1.0);
            var (elevationLatitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(unit);
            var contact = SurfaceQuery.ContactRadius(body, ElevationSampler, elevationLatitude, elevationLongitude);
            var theta = body.RotationAngleAt(ut);
            var up = BodyFixedFrame.ToInertial(unit, theta);
            var facing = Vec3.Cross(up, Vec3.UnitZ);
            facing = facing.SqrMagnitude < 1e-12 ? Vec3.UnitX : facing.Normalized;
            var attitude = FacingAttitude(up, facing);
            var clearance = System.Math.Min(MaxItemClearanceMetres, PieceClearance(parts, attitude, up * contact));
            var bodyFixed = unit * (contact + clearance);
            var position = BodyFixedFrame.ToInertial(bodyFixed, theta);
            var phys = new PhysicsState(body.Id, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), ut, massKg);
            World.AddVessel(new WorldVessel(
                RailsFromPhysics(phys, body, vesselName),
                Inventory: inventory,
                PartNames: new[] { partName },
                Sit: "LANDED",
                AssemblyParts: parts,
                Attitude: attitude,
                OnRails: true,
                Kind: VesselKind.Craft,
                TypeName: VesselTypes.Probe));
            World.SetLandedBodyFixed(World.Vessels.Count - 1, bodyFixed);
            return partId;
        }
        var radius = (body.EquatorialRadius ?? 0.0) + System.Math.Max(0.0, altitudeMetres);
        var speed = System.Math.Sqrt(body.Mu / radius);
        var hash = 0;
        foreach (var ch in vesselName)
            hash = unchecked(hash * 31 + ch);
        var angle = (System.Math.Abs(hash % 360)) * System.Math.PI / 180.0;
        OrbitalElements elements;
        try
        {
            elements = TwoBody.ElementsFromState(body.Mu,
                new StateVector(new Vec3(radius * System.Math.Cos(angle), radius * System.Math.Sin(angle), 0.0), new Vec3(-speed * System.Math.Sin(angle), speed * System.Math.Cos(angle), 0.0)), ut, body.Id);
        }
        catch (ArgumentException)
        {
            return null;
        }
        World.AddVessel(new WorldVessel(
            new RailsVessel(body.Id, elements, ut, vesselName),
            Inventory: inventory,
            PartNames: new[] { partName },
            Sit: null,
            AssemblyParts: parts,
            Attitude: Quat.Identity,
            OnRails: true,
            Crew: person is null ? null : new Dictionary<string, IReadOnlyList<string>> { [partId] = new[] { person } },
            Kind: VesselKind.Craft,
            TypeName: person is null ? VesselTypes.Probe : VesselTypes.Ship));
        return partId;
    }

    /// <summary>
    /// Plan 742: a stranded crewed part with <paramref name="person"/> seated in it, in orbit. The person joins the roster as aboard (a new name is added with a role drawn from the name, as for an outside rescue).
    /// </summary>
    public string? SpawnStrandedCabin(string vesselName, string partName, string person, string bodyName, double altitudeMetres)
    {
        var id = SpawnStrandedPart(vesselName, partName, bodyName, altitudeMetres, null, null, person);
        if (id is null)
            return null;
        if (Roster.Find(person) is null)
        {
            var roles = new[] { CrewRole.Pilot, CrewRole.Engineer, CrewRole.Scientist };
            World.Roster.Add(new CrewMember(person, roles[System.Math.Abs(person.GetHashCode()) % roles.Length], CrewStatus.Assigned));
        }
        else
        {
            World.Roster.SetStatus(person, CrewStatus.Assigned);
        }
        return id;
    }

    /// <summary>
    /// Plan 742 (owner design decision, 2026-10-29, an improvement on the original): whether a stranded person may sit in <paramref name="part"/>. A part with seats that is not a cockpit (a command pod
    /// is allowed, owner 2026-10-29), and whose model has the EVA hatch <see cref="GoEva"/> steps out of (<see cref="HatchPoint"/> reads the same table). A lone part has no neighbour to block the hatch.
    /// </summary>
    public bool IsRescueCabin(PartDefinition part) => IsRescueCabin(part, AirlocksByPartName);

    /// <summary>Plan 742: <see cref="IsRescueCabin(PartDefinition)"/> against a given hatch table (the install's, in a test).</summary>
    public static bool IsRescueCabin(PartDefinition part, IReadOnlyDictionary<string, Periapsis.Data.Parts.PartAirlock>? hatches) =>
        !part.HiddenFromCatalogue && PartCrewCapacity.Read(part) > 0
        && !part.Name.Contains("cockpit", StringComparison.OrdinalIgnoreCase)
        && hatches is not null && hatches.ContainsKey(part.JoinKey);

    private IReadOnlyList<ContractPartOption>? _rescueCabins;
    private PartCatalogue? _rescueCabinsFor;

    /// <summary>Plan 742: the parts <see cref="IsRescueCabin"/> accepts, for the contract generator.</summary>
    public IReadOnlyList<ContractPartOption> RescueCabins()
    {
        if (TechParts is not { } catalogue)
            return Array.Empty<ContractPartOption>();
        if (_rescueCabins is not null && ReferenceEquals(_rescueCabinsFor, catalogue))
            return _rescueCabins;
        var list = catalogue.Parts.Where(IsRescueCabin).Select(p => new ContractPartOption(p.Name, PartDisplayName(p))).ToList();
        _rescueCabinsFor = catalogue;
        _rescueCabins = list;
        return list;
    }

    /// <summary>Plan 609: takes a stranded craft away when its contract did not finish: only a separate craft whose single part is <paramref name="partId"/> (a part joined to another vessel stays with it). The controlled vessel is never removed.</summary>
    public void RemoveStrandedPart(string partId)
    {
        for (var i = World.Vessels.Count - 1; i >= 0; i--)
        {
            var entry = World.Vessels[i];
            if (entry.Kind != VesselKind.Craft || (i == PrimaryVesselIndex && !Frozen) || entry.AssemblyParts is not { } assembly)
                continue;
            if (assembly.Count() == 1 && string.Equals(assembly.First().PartInstanceId, partId, StringComparison.Ordinal))
            {
                // Plan 742: a stranded person seated in the part goes with it (they were generated for the contract).
                var seated = entry.Crew?.Values.SelectMany(n => n).ToList() ?? new List<string>();
                RemoveVesselCore(i);
                foreach (var who in seated)
                {
                    if (Roster.Find(who) is { Status: CrewStatus.Assigned })
                        World.Roster.Remove(who);
                }
                return;
            }
        }
    }

    /// <summary>Takes a stranded person's vessel away when its contract did not finish, if the person is still out there (a person already aboard another vessel stays). The controlled vessel is never removed.</summary>
    public void RemoveStrandedPerson(string person)
    {
        for (var i = World.Vessels.Count - 1; i >= 0; i--)
        {
            var entry = World.Vessels[i];
            // Plan 644: in the hub (the session frozen, no flight) index 0 is whatever the world holds, a stranded person included; it is not a vessel anyone controls.
            if (entry.Kind != VesselKind.Eva || (i == PrimaryVesselIndex && !Frozen) || entry.Crew is not { } crew || !crew.Values.Any(names => names.Contains(person)))
                continue;
            RemoveVesselCore(i);
            if (Roster.Find(person) is { Status: CrewStatus.Eva })
                World.Roster.Remove(person);
            return;
        }
    }
}
