// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Contracts;
using Periapsis.Sim.Career;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Contracts;

/// <summary>What accepting, completing, failing, cancelling and declining a contract would do to the three currencies, after the difficulty (plan 421; the reward panel of plan 422 shows it).</summary>
public sealed record ContractRewardPreview(AppliedReward Advance, AppliedReward Completion, AppliedReward Failure, AppliedReward Cancel, AppliedReward Decline);

/// <summary>
/// The contract rules (plan 421, career step 09): offer generation, accepting, declining, cancelling, checking parameters against what the game reports, deadlines, and paying and charging through
/// <see cref="CareerRewards"/>. It holds no per-frame work: the session feeds it observations once a second and discrete events as they happen. State lives in the <see cref="ContractBook"/> inside
/// <see cref="CareerState.Contracts"/>, so saving the career state saves the contracts.
/// </summary>
public sealed partial class ContractEngine
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly CareerState _state;
    private readonly ContractBook _book;
    private readonly ContractTuning _tuning;
    private readonly ContractGenerator _generator;
    private readonly CareerRewards _rewards;
    private readonly Func<GameDifficulty> _difficulty;
    private readonly Action? _save;

    /// <param name="state">The career state; the engine keeps its book in <see cref="CareerState.Contracts"/>.</param>
    /// <param name="catalogue">The install's contract definitions.</param>
    /// <param name="rewards">The one reward function.</param>
    /// <param name="difficulty">The game's difficulty.</param>
    /// <param name="seed">The game's seed (fixes the first offers); used only when the book is new.</param>
    /// <param name="save">Called after a change so the head writes <c>career.json</c>.</param>
    /// <param name="tuning">The numbers; null reads them from the catalogue.</param>
    public ContractEngine(CareerState state, ContractsCatalogue catalogue, CareerRewards rewards, Func<GameDifficulty> difficulty, int seed, Action? save = null, ContractTuning? tuning = null)
    {
        _state = state;
        _state.Contracts ??= new ContractBook { Seed = seed };
        _book = _state.Contracts;
        _book.EnsureNumbers(); // plan 484: a game saved before contracts had short numbers
        _tuning = tuning ?? new ContractTuning(catalogue);
        _generator = new ContractGenerator(_tuning);
        _rewards = rewards;
        _difficulty = difficulty;
        _save = save;
    }

    public ContractBook Book => _book;

    public ContractTuning Tuning => _tuning;

    public ContractGenerator Generator => _generator;

    public CareerRewards Rewards => _rewards;

    /// <summary>What the generator reads of the game; null (no offers are made) until the session sets it.</summary>
    /// <remarks>Plan 2355 slice B: every read of the world also sets the tuning's home radius (the distance shares scale by it), so the generator and the pricing read the home body the session has.</remarks>
    public Func<ContractWorldInfo?> World
    {
        get => () =>
        {
            var world = _world();
            if (world?.Home is { } home)
                _tuning.HomeRadiusMetres = home.Radius;
            return world;
        };
        set => _world = value;
    }

    private Func<ContractWorldInfo?> _world = () => null;

    /// <summary>Puts a stranded person in space for a rescue; null disables rescue offers' acceptance.</summary>
    public IContractHost? Host { get; set; }

    /// <summary>How many contracts may be active at once (the Mission Control level's limit); null is no limit.</summary>
    public Func<int?> ActiveLimit { get; set; } = () => null;

    /// <summary>Plan 588: offer the progress chain (<see cref="EnsureProgressOffers"/>). The game's session sets it; a bare engine (the plan 421 tests) makes generated offers only.</summary>
    public bool OfferProgressChain { get; set; }

    /// <summary>The home body's name, for milestones (the world info's home when it is set).</summary>
    public string HomeBody { get; set; } = "";

    /// <summary>Raised for everything that happens to a contract; the session turns it into messages (plan 422).</summary>
    public event Action<ContractNotice>? Notice;

    public int ActiveCount => _book.ActiveContracts.Count();

    public IReadOnlyList<Contract> Offered => _book.OfferedContracts.ToList();

    public IReadOnlyList<Contract> Active => _book.ActiveContracts.ToList();

    public IReadOnlyList<Contract> Archive => _book.Archive.ToList();

    private string Home => World()?.Home?.Name ?? HomeBody;

    private void Raise(ContractNoticeKind kind, Contract contract, ContractParameter? parameter = null, AppliedReward? reward = null, string? detail = null) =>
        Notice?.Invoke(new ContractNotice(kind, contract, parameter, reward, detail));

    // ---- weights ----------------------------------------------------------------------------------------------------------------------

    /// <summary>The weight a type has when the generator picks one (the data's default, moved by accepting, declining and withdrawn offers).</summary>
    public double WeightOf(string type) => _book.Weights.TryGetValue(type, out var w) ? w : _tuning.WeightDefault;

    private void AdjustWeight(string type, double delta)
    {
        if (string.Equals(type, ContractTypes.Progression, StringComparison.Ordinal))
            return;
        _book.Weights[type] = System.Math.Clamp(WeightOf(type) + delta, _tuning.WeightMinimum, _tuning.WeightMaximum);
    }

    // ---- previews and refusals --------------------------------------------------------------------------------------------------------

    /// <summary>The reward and penalty lines of a contract as the player will see them (the difficulty applied).</summary>
    public ContractRewardPreview PreviewOf(Contract c)
    {
        var r = c.Rewards;
        var label = c.TitleKey;
        return new ContractRewardPreview(
            _rewards.Preview(new CareerReward(RewardReason.ContractAdvance, label, Funds: r.AdvanceFunds)),
            _rewards.Preview(new CareerReward(RewardReason.ContractReward, label, r.RewardFunds, r.RewardScience, r.RewardReputation)),
            _rewards.Preview(new CareerReward(RewardReason.ContractFailure, label, -r.FailureFunds, 0.0, -r.FailureReputation)),
            _rewards.Preview(CancelReward(c)),
            _rewards.Preview(DeclineReward(c)));
    }

    /// <summary>Plan 1515: a rescue that cannot be finished while crew may not go outside is let go with no penalty (cancelled or declined).</summary>
    private bool EvaBlocked(Contract c) => c.Parameters.Any(p => p.Kind == ParameterKind.RescuePerson) && World() is { EvaUnlocked: false };

    private CareerReward CancelReward(Contract c) =>
        EvaBlocked(c) ? new(RewardReason.ContractCancel, c.TitleKey) : new(RewardReason.ContractCancel, c.TitleKey, -c.Rewards.FailureFunds * _tuning.CancelPenaltyFraction, 0.0, -c.Rewards.FailureReputation * _tuning.CancelPenaltyFraction);

    private CareerReward DeclineReward(Contract c) =>
        EvaBlocked(c) ? new(RewardReason.ContractDecline, c.TitleKey) : new(RewardReason.ContractDecline, c.TitleKey, 0.0, 0.0, -c.Rewards.DeclineReputation * _difficulty().DeclinePenaltyMultiplier);

    /// <summary>Why the offer cannot be accepted now, or null when it can.</summary>
    public string? AcceptRefusal(Contract c)
    {
        if (c.State != ContractState.Offered)
            return Txt.Get("#PERI_l4_ce_not_offered");
        if (ActiveLimit() is int max && ActiveCount >= max)
            return Txt.Get(max == 1 ? "#PERI_l4_ce_limit_one" : "#PERI_l4_ce_limit_n", max.ToString(Inv));
        if (c.Parameters.Any(p => p.Kind == ParameterKind.RescuePerson) && Host is null)
            return Txt.Get("#PERI_l4_ce_no_person");
        if (c.Parameters.Any(p => p.Kind == ParameterKind.RecoverPart) && Host is null)
            return Txt.Get("#PERI_l4_ce_no_part");
        if (c.Parameters.Any(p => p.Kind == ParameterKind.ReturnPeople) && Host is null)
            return Txt.Get("#PERI_l4_ce_no_tourists");
        return null;
    }

    /// <summary>Why the contract cannot be cancelled, or null when it can.</summary>
    public string? CancelRefusal(Contract c) => c.State == ContractState.Active ? null : Txt.Get("#PERI_l4_ce_cancel_only");

    /// <summary>Why the offer cannot be declined, or null when it can.</summary>
    public string? DeclineRefusal(Contract c) => c.State == ContractState.Offered ? null : Txt.Get("#PERI_l4_ce_decline_only");

    // ---- accept, decline, cancel ------------------------------------------------------------------------------------------------------

    /// <summary>Marks an offer as shown in the list (a seen offer that goes away lowers its type's weight a little).</summary>
    public void MarkSeen(int id)
    {
        if (_book.Find(id) is { State: ContractState.Offered, Seen: false } c)
            c.Seen = true;
    }

    /// <summary>Marks an offer as opened (a read offer that goes away lowers its type's weight more).</summary>
    public void MarkRead(int id)
    {
        if (_book.Find(id) is { State: ContractState.Offered } c)
        {
            c.Seen = true;
            c.Read = true;
        }
    }

    /// <summary>
    /// Accepts an offer: the advance is paid, the deadline starts, what already exists does not count (<paramref name="current"/> is what the game sees now), a rescue puts its person in space. Returns the
    /// refusal text, or null on success.
    /// </summary>
    public string? Accept(int id, double ut, IReadOnlyList<VesselObservation>? current = null)
    {
        if (_book.Find(id) is not { } c)
            return Txt.Get("#PERI_l4_ce_no_contract");
        if (AcceptRefusal(c) is { } refusal)
            return refusal;
        // Plan 609: the stranded part goes first, so a person who cannot be placed takes it away again.
        if (c.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.RecoverPart) is { } strand)
        {
            var info = World();
            var body = info?.Find(strand.Body ?? "");
            var title = info is null ? strand.PartName ?? "" : info.PartTitle(strand.PartName ?? "");
            var vesselName = Txt.Get("#PERI_l4_ce_stranded", title);
            var onGround = strand.TestSituation == ContractSituation.Landed;
            var strandedId = info is null || body is null
                ? null
                : Host!.SpawnStrandedPart(vesselName, strand.PartName ?? "", body.Name, _generator.RescueAltitude(body), onGround ? strand.Latitude : null, onGround ? strand.Longitude : null);
            if (strandedId is null)
                return Txt.Get("#PERI_l4_ce_part_fail");
            c.SpawnedPartId = strandedId;
            c.SpawnedPartVessel = vesselName;
        }
        if (c.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.RescuePerson) is { } rescue)
        {
            var info = World();
            var body = info?.Find(rescue.Body ?? "");
            // Plan 742: a rescue that names a part (never a cockpit, always one with a working EVA hatch) seats the person in it; one that names none (every contract saved before) puts them outside.
            if (info is not null && body is not null && !string.IsNullOrEmpty(rescue.PartName) && c.SpawnedPartId is null)
            {
                var cabinVessel = Txt.Get("#PERI_l4_ce_stranded", info.PartTitle(rescue.PartName));
                if (Host!.SpawnStrandedCabin(cabinVessel, rescue.PartName, rescue.PersonName ?? "", body.Name, _generator.RescueAltitude(body)) is { } cabinId)
                {
                    c.SpawnedPartId = cabinId;
                    c.SpawnedPartVessel = cabinVessel;
                    c.SpawnedPerson = rescue.PersonName;
                    goto rescued;
                }
            }
            if (info is null || body is null || !Host!.SpawnStranded(rescue.PersonName ?? "", body.Name, _generator.RescueAltitude(body)))
            {
                RemoveStrandedPart(c);
                return Txt.Get("#PERI_l4_ce_person_fail");
            }
            c.SpawnedPerson = rescue.PersonName;
        rescued:;
        }
        if (c.Parameters.Any(p => p.Kind == ParameterKind.ReturnPeople))
        {
            // Plan 744: every tourist has own parameters; the roster takes all of them.
            var tourists = c.Parameters.Where(p => p.Kind == ParameterKind.ReturnPeople).SelectMany(p => p.People).Distinct().ToList();
            if (!Host!.AddTourists(tourists))
                return Txt.Get("#PERI_l4_ce_tourists_fail");
            c.SpawnedPeople = new List<string>(tourists);
        }
        // plan 1405: a configured contract's people (SpawnPassengers) join the roster before the contract starts, so one that cannot be placed refuses the accept
        if (ConfigSpawnPeople(c, ut, current) is { } peopleRefusal)
            return peopleRefusal;
        c.State = ContractState.Active;
        c.AcceptedUt = ut;
        c.DeadlineUt = c.DeadlineSeconds is double span ? ut + span : null;
        AdjustWeight(c.TypeName, _tuning.WeightAcceptDelta);
        SnapshotExclusions(c, current);
        OnConfigAccepted(c, current); // plan 1399
        var reward = _rewards.Apply(new CareerReward(RewardReason.ContractAdvance, c.TitleKey, Funds: c.Rewards.AdvanceFunds));
        _save?.Invoke();
        Raise(ContractNoticeKind.Accepted, c, reward: reward);
        return null;
    }

    /// <summary>Declines an offer: it goes to the archive, its type's weight drops, and a reputation penalty is charged when the tuning and the difficulty give one.</summary>
    public string? Decline(int id, double ut)
    {
        if (_book.Find(id) is not { } c)
            return Txt.Get("#PERI_l4_ce_no_contract");
        if (DeclineRefusal(c) is { } refusal)
            return refusal;
        c.State = ContractState.Declined;
        c.FinishedUt = ut;
        AdjustWeight(c.TypeName, _tuning.WeightDeclineDelta);
        var reward = _rewards.Apply(DeclineReward(c));
        Trim();
        _save?.Invoke();
        Raise(ContractNoticeKind.Declined, c, reward: reward.Reward.IsEmpty ? null : reward);
        return null;
    }

    /// <summary>Cancels an accepted contract: the failure penalties (times the tuning's cancel share) are charged and its stranded person, if any, is taken away.</summary>
    public string? Cancel(int id, double ut)
    {
        if (_book.Find(id) is not { } c)
            return Txt.Get("#PERI_l4_ce_no_contract");
        if (CancelRefusal(c) is { } refusal)
            return refusal;
        c.State = ContractState.Cancelled;
        c.FinishedUt = ut;
        var reward = _rewards.Apply(CancelReward(c));
        RemoveStranded(c);
        Trim();
        _save?.Invoke();
        Raise(ContractNoticeKind.Cancelled, c, reward: reward.Reward.IsEmpty ? null : reward);
        return null;
    }

    private void RemoveStranded(Contract c)
    {
        if (c.SpawnedPerson is { } person)
        {
            Host?.RemoveStranded(person);
            c.SpawnedPerson = null;
        }
        RemoveStrandedPart(c);
        RemoveTourists(c);
        ConfigFinishPeople(c, false); // plan 1405
    }

    /// <summary>Plan 609: takes the stranded part's craft away when the contract did not finish (a part that was joined to another vessel stays with it).</summary>
    private void RemoveStrandedPart(Contract c)
    {
        if (c.SpawnedPartId is { } id)
            Host?.RemoveStrandedPart(id);
        c.SpawnedPartId = null;
        c.SpawnedPartVessel = null;
    }

    /// <summary>Takes the tour's tourists out of the roster (the tour ended, whichever way).</summary>
    private void RemoveTourists(Contract c)
    {
        if (c.SpawnedPeople.Count > 0)
        {
            Host?.RemoveTourists(c.SpawnedPeople);
            c.SpawnedPeople = new List<string>();
        }
    }

    private void SnapshotExclusions(Contract c, IReadOnlyList<VesselObservation>? current)
    {
        if (current is null)
            return;
        foreach (var p in c.Parameters)
        {
            p.Excluded.Clear();
            switch (p.Kind)
            {
                case ParameterKind.BuildVessel when p.ExpandKey is not null:
                    // plan 783: an expansion asks for the vessel that was there, so no vessel is excluded; plan 1080: what it asks to add counts from what the vessel holds now.
                    RebaseExpansion(c, p, current);
                    break;
                case ParameterKind.ReachOrbit:
                case ParameterKind.HasPart:
                case ParameterKind.BuildVessel:
                case ParameterKind.HasResource:
                case ParameterKind.HasCrewTrait:
                case ParameterKind.ReachSituation:
                    p.Excluded.AddRange(current.Select(v => v.Key).Distinct(StringComparer.Ordinal));
                    break;
                case ParameterKind.DeliverAsteroid:
                    // Plan 790: a rock a vessel already holds when the contract is accepted was disturbed before it (the install asks for a new, undisturbed one); plan 1384 adds that a rock disturbed before the grab never counts (HeldRockClasses).
                    p.Excluded.AddRange(current.Where(v => p.RockClass is int rockClass && v.HoldsRock(rockClass)).Select(v => v.Key).Distinct(StringComparer.Ordinal));
                    break;
                case ParameterKind.TestPart:
                    p.Excluded.AddRange(current.SelectMany(v => v.ActivatedParts.Select(a => v.Key + "|" + a.Id)).Distinct(StringComparer.Ordinal));
                    break;
            }
        }
    }

    // ---- finishing ---------------------------------------------------------------------------------------------------------------------

    private void Complete(Contract c, double ut)
    {
        if (c.State != ContractState.Active)
            return;
        c.State = ContractState.Completed;
        c.FinishedUt = ut;
        foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.TestPart))
        {
            if (p.PartName is not null && p.Body is not null && p.TestSituation is { } situation)
                _book.CompletedTests.Add(ContractGenerator.SubjectKey(p.PartName, p.Body, situation));
        }
        var r = c.Rewards;
        var reward = _rewards.Apply(new CareerReward(RewardReason.ContractReward, c.TitleKey, r.RewardFunds, r.RewardScience, r.RewardReputation));
        c.SpawnedPerson = null;
        c.SpawnedPartId = null;
        c.SpawnedPartVessel = null;
        RemoveTourists(c);
        ConfigFinishPeople(c, true); // plan 1405
        Trim();
        _save?.Invoke();
        Raise(ContractNoticeKind.Completed, c, reward: reward);
    }

    private void Fail(Contract c, double ut, ContractState finalState, ContractParameter? parameter = null, string? detail = null)
    {
        if (c.State != ContractState.Active)
            return;
        c.State = finalState;
        c.FinishedUt = ut;
        var r = c.Rewards;
        var reward = _rewards.Apply(new CareerReward(RewardReason.ContractFailure, c.TitleKey, -r.FailureFunds, 0.0, -r.FailureReputation));
        RemoveStranded(c);
        Trim();
        _save?.Invoke();
        Raise(finalState == ContractState.DeadlineExpired ? ContractNoticeKind.DeadlineExpired : ContractNoticeKind.Failed, c, parameter, reward.Reward.IsEmpty ? null : reward, detail);
    }

    private void Trim()
    {
        var finished = _book.Contracts.Where(c => c.IsFinished && !c.IsMilestone).ToList();
        var excess = finished.Count - ContractBook.ArchiveLimit;
        for (var i = 0; i < excess; i++)
            _book.Contracts.Remove(finished[i]);
        var milestones = _book.Contracts.Where(c => c.IsMilestone).ToList();
        var milestoneExcess = milestones.Count - ContractBook.ArchiveLimit;
        for (var i = 0; i < milestoneExcess; i++)
            _book.Contracts.Remove(milestones[i]);
    }

    // ---- the clock: expiry, deadlines, offers -----------------------------------------------------------------------------------------

    /// <summary>
    /// Advances the contracts to <paramref name="ut"/>: offers past their expiry are withdrawn, accepted contracts past their deadline fail, and the offer list is topped up when it is short (and the interval has
    /// passed). Cheap when nothing is due.
    /// </summary>
    public void Tick(double ut)
    {
        var changed = false;
        foreach (var c in _book.Contracts.ToList())
        {
            if (c.State == ContractState.Offered && c.ExpireUt is double expire && ut >= expire)
            {
                c.State = ContractState.Withdrawn;
                c.FinishedUt = ut;
                AdjustWeight(c.TypeName, c.Read ? _tuning.WeightWithdrawReadDelta : c.Seen ? _tuning.WeightWithdrawSeenDelta : 0.0);
                changed = true; // no notice: an unaccepted offer just disappears (owner, 2026-10-24, plan 599)
            }
            else if (c.State == ContractState.Active && c.DeadlineUt is double deadline && ut >= deadline)
            {
                Fail(c, ut, ContractState.DeadlineExpired);
                changed = true;
            }
        }
        if (changed)
            Trim();
        changed |= EnsureProgressOffers(ut);
        if (ut >= _book.NextGenerationUt && _book.OfferedContracts.Count() < _tuning.OfferTarget)
            changed |= RefreshOffers(ut, replace: false) > 0;
        if (changed)
            _save?.Invoke();
    }

    /// <summary>
    /// Tops the offer list up to the target (and to the minimum, whatever the weights say), or with <paramref name="replace"/> throws the unaccepted offers away first (the debug refresh). Returns how many offers were
    /// made. Does nothing until the session has given the engine a world.
    /// </summary>
    public int RefreshOffers(double ut, bool replace)
    {
        var world = World();
        if (world is null || world.Home is null)
            return 0;
        if (replace)
            _book.Contracts.RemoveAll(c => c.State == ContractState.Offered);
        _book.Round++;
        _book.NextGenerationUt = ut + _tuning.GenerationIntervalDays * _tuning.DaySeconds;
        var made = EnsureProgressOffers(ut) ? 1 : 0;
        var fraction = _rewards.Reputation?.Fraction ?? 0.5;
        var attempts = 0;
        var maxAttempts = System.Math.Max(8, _tuning.OfferTarget * 6);
        var configPool = BuildConfigPool(ut); // plan 1399: one candidate per contract group of the Contract Configurator packs
        while (_book.OfferedContracts.Count() < _tuning.OfferTarget && attempts++ < maxAttempts)
        {
            var rng = new ContractRandom(_book.Seed, _book.Round, _book.NextId + attempts);
            var candidates = new List<Contract>();
            foreach (var type in ContractTypes.Generated)
            {
                if (_generator.TryMake(_book, world, type, rng, ut, fraction) is { } made1)
                    candidates.Add(made1);
            }
            candidates.AddRange(configPool);
            if (candidates.Count == 0)
                break;
            // Plan 588 (owner): the pool holds a mix by stars, scaled by its size (8 offers: two of 2 stars, one of 3). While a level the progress allows is short, only offers of a short level are taken
            // (relaxed in the last third of the attempts so a pool is never left empty).
            var allowedLevels = ContractGenerator.Allowed(_book, world);
            var short1 = new List<ContractPrestige>();
            foreach (var level in new[] { ContractPrestige.Exceptional, ContractPrestige.Significant })
            {
                if (allowedLevels.Contains(level) && _book.OfferedContracts.Count(o => o.TypeName != ContractTypes.Explore && o.Prestige == level) < _tuning.QuotaOf(level))
                    short1.Add(level);
            }
            if (short1.Count > 0 && attempts <= maxAttempts * 2 / 3)
            {
                candidates = candidates.Where(c => short1.Contains(c.Prestige)).ToList();
                if (candidates.Count == 0)
                    continue;
            }
            var pick = candidates[rng.PickWeighted(candidates.Select(c => WeightOf(c.TypeName)).ToList())];
            Add(pick);
            configPool.Remove(pick);
            made++;
        }
        // The minimum rule: a game must not be left with nothing to do while anything is eligible.
        var passes = 0;
        while (_book.OfferedContracts.Count() < _tuning.MinimumOffers && passes++ < 8)
        {
            var progressed = false;
            foreach (var type in ContractTypes.Generated)
            {
                if (_book.OfferedContracts.Count() >= _tuning.MinimumOffers)
                    break;
                var rng = new ContractRandom(_book.Seed, _book.Round, _book.NextId + 1000 + passes);
                if (_generator.TryMake(_book, world, type, rng, ut, fraction) is { } c)
                {
                    Add(c);
                    made++;
                    progressed = true;
                }
            }
            if (!progressed)
                break;
        }
        if (made > 0)
            _save?.Invoke();
        return made;
    }

    private void Add(Contract c)
    {
        c.Id = _book.NextId++;
        _book.AssignNumber(c);
        _book.Contracts.Add(c);
        Fire(c, "CONTRACT_OFFERED", c.OfferedUt); // plan 1399: a configured contract's triggers
        Raise(ContractNoticeKind.Offered, c);
    }

    // ---- revert -----------------------------------------------------------------------------------------------------------------------

    /// <summary>Remembers the book as a flight begins.</summary>
    public void MarkLaunch()
    {
        _state.LaunchContracts = _book.ToJson();
        _save?.Invoke();
    }

    public bool HasLaunchMark => _state.LaunchContracts is not null;

    /// <summary>Puts the book back as it was at the launch (a revert to launch); the mark stays for a further revert.</summary>
    public void RestoreLaunch()
    {
        if (_state.LaunchContracts is { } json)
        {
            _book.CopyFrom(ContractBook.FromJson(json));
            _book.EnsureNumbers();
            _save?.Invoke();
        }
    }

    /// <summary>Forgets the mark (the flight ended for the building).</summary>
    public void ClearLaunchMark()
    {
        _state.LaunchContracts = null;
        _save?.Invoke();
    }
}
