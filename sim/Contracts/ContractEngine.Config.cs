// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Contracts;

/// <summary>
/// Plan 1399: the Contract Configurator layer inside the engine. A configured contract is an ordinary <see cref="Contract"/> (offered, accepted, completed, failed, paid through <see cref="CareerRewards"/> like every other)
/// whose parameters are the rows of its tree (<see cref="ParameterKind.Configured"/>) and whose state is <see cref="Contract.Config"/>; the tree is evaluated against the vessels each time the session feeds <see cref="Observe"/>.
/// Nothing here touches the stock types: a game without Contract Configurator has no config set and no offer of this kind.
/// </summary>
public sealed partial class ContractEngine
{
    /// <summary>The contract types and groups of the install's Contract Configurator packs (read on first use); null in a bare engine.</summary>
    public Lazy<ConfigContractSet?>? ConfigContracts { get; set; }

    /// <summary>The world the expression language reads (the session fills the hooks listed in plan 1396 section 4); null in a bare engine, and no configured contract is offered then.</summary>
    public Func<ConfigWorld?>? ConfigWorldProvider { get; set; }

    private ConfigContractSet? ConfigSet => ConfigContracts?.Value;

    /// <summary>Plan 1586: where the layer says why a configured contract was not offered, or was offered with a text it could not fill in (the head writes it to its log); each distinct message once.</summary>
    public Action<string>? ConfigLog { get; set; }

    /// <summary>Every distinct message sent to <see cref="ConfigLog"/> so far (tests and the debug window read it).</summary>
    public IReadOnlyCollection<string> ConfigLogged => _configLogged;

    private readonly HashSet<string> _configLogged = new(StringComparer.Ordinal);

    private void LogConfig(string message)
    {
        if (_configLogged.Add(message))
            ConfigLog?.Invoke(message);
    }

    private ConfigWorld? ConfigWorldNow(double ut, IReadOnlyList<VesselObservation>? vessels = null)
    {
        var world = ConfigWorldProvider?.Invoke();
        if (world is null)
            return null;
        world.Warn = LogConfig;
        if (vessels is not null)
            world.Vessels = vessels;
        world.UniversalTime = ut;
        world.DaySeconds = _tuning.DaySeconds;
        world.BodyShownName = ShownBodyName; // plan 2355 slice C: prose shows a body's shown name; identity reads keep the internal name
        world.Store = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, token) in _book.Store)
            world.Store[name] = ConfigValueCodec.Decode(token, world);
        bool Reached(string body) => _book.Has(Milestone.Flyby(body)) || _book.Has(Milestone.Orbit(body)) || _book.Has(Milestone.Land(body)) || string.Equals(body, Home, StringComparison.Ordinal);
        world.BodyProgress = (body, kind) => kind switch
        {
            "REACHED" => Reached(body),
            "ORBITED" => _book.Has(Milestone.Orbit(body)),
            "LANDED" => _book.Has(Milestone.Land(body)) || _book.Progress.Contains(ConfigRequirements.Fact.LandedHome(body)),
            "ESCAPED" => _book.Progress.Contains(ConfigRequirements.Fact.Escape(body)),
            "RETURNED_FROM" => _book.Progress.Contains(ConfigRequirements.Fact.ReturnFromOrbit(body)) || _book.Progress.Contains(ConfigRequirements.Fact.ReturnFromSurface(body)),
            _ => false,
        };
        world.NextUnreached = n => world.Bodies.Where(b => !b.IsSun && !Reached(b.Name)).Take(n).Select(b => b.Name).ToList();
        world.DefinedVessel = name => _book.Defined.TryGetValue(name, out var key) ? world.Vessels.FirstOrDefault(v => v.Key == key) : null;
        world.CompletedContracts = type =>
        {
            var done = _book.Contracts.Where(c => c.State == ContractState.Completed && (c.TypeName == type || c.Config?.Groups.Contains(type) == true)).ToList();
            return (done.Count, done.Count == 0 ? null : done.Max(c => c.FinishedUt));
        };
        world.ActiveContracts = type => _book.Contracts.Count(c => c.IsAlive && (c.TypeName == type || c.Config?.Groups.Contains(type) == true));
        return world;
    }

    private void SaveStore(ConfigWorld world)
    {
        _book.Store = world.Store.ToDictionary(kv => kv.Key, kv => ConfigValueCodec.Encode(kv.Value), StringComparer.Ordinal);
    }

    // ---- offers -----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One candidate offer per contract group of the packs and prestige level (a contract of the group and level chosen at random among those that can be made now; a contract with no group is its own), so a hundred
    /// contract types do not crowd out the stock ones [H]. Empty without a config set or a world.
    /// Plan 1670: per level, not per group. The original generates a contract when the stock generator asks for one of a prestige level, so a pack's types of each level compete only with each other [P]; with one
    /// candidate per group, SCANsat's Exceptional type (the next unreached bodies) took the group's place in the rounds that wanted Exceptional offers and its Trivial type (the home system) was seldom left in the pool.
    /// </summary>
    private List<Contract> BuildConfigPool(double ut)
    {
        var pool = new List<Contract>();
        if (ConfigSet is not { Types.Count: > 0 } set || ConfigWorldNow(ut) is not { } world)
            return pool;
        var rng = new ContractRandom(_book.Seed, _book.Round, _book.NextId + 7919);
        var home = Home;
        foreach (var group in set.Types.GroupBy(t => (t.Group ?? t.Name) + "|" + (t.Root.Value("prestige") ?? ""), StringComparer.Ordinal))
        {
            var members = group.OrderBy(_ => rng.Next(1 << 20)).ToList();
            foreach (var type in members.Take(4))
            {
                if (ConfigContractMaker.TryMake(type, set, world, _book, ut, _book.Seed + _book.Round * 131 + _book.NextId, home, _tuning.DaySeconds, out var skip) is { } made)
                {
                    pool.Add(made);
                    break;
                }
                if (skip is { Length: > 0 })
                    LogConfig($"contract type {type.Name} not offered: {skip}");
            }
        }
        return pool;
    }

    /// <summary>
    /// Makes the offer of one named Contract Configurator contract type now and lists it (the debug window and the harness use it; the generator's own pick is <see cref="RefreshOffers"/>). Null, with the reason in
    /// <paramref name="skip"/>, when it cannot be made (an unknown name, a requirement not met, a type without a runtime body).
    /// </summary>
    public Contract? OfferConfigured(string typeName, double ut, out string? skip)
    {
        skip = "no such configured contract";
        if (ConfigSet is not { } set || set.Find(typeName) is not { } type || ConfigWorldNow(ut) is not { } world)
            return null;
        var made = ConfigContractMaker.TryMake(type, set, world, _book, ut, _book.Seed + _book.NextId * 17, Home, _tuning.DaySeconds, out skip);
        if (made is null)
        {
            if (skip is { Length: > 0 })
                LogConfig($"contract type {typeName} not offered: {skip}");
            return null;
        }
        Add(made);
        _save?.Invoke();
        return made;
    }

    // ---- accepting and the triggers -----------------------------------------------------------------------------------------------------

    private void OnConfigAccepted(Contract c, IReadOnlyList<VesselObservation>? current)
    {
        if (c.Config is not { } data)
            return;
        data.Existing = (current ?? World()?.FleetNow ?? System.Array.Empty<VesselObservation>()).Select(v => v.Key).Distinct(StringComparer.Ordinal).ToList();
        Fire(c, "CONTRACT_ACCEPTED", Ut(c));
        ConfigRunPeople(c, "CONTRACT_ACCEPTED", Ut(c), current); // plan 1429: behaviours with onState = CONTRACT_ACCEPTED
        ConfigShowDialogs(c, "CONTRACT_ACCEPTED", null, Ut(c), current);
    }

    /// <summary>Plan 1417: raises the story dialogs of one condition (and parameter) of a configured contract, once each (the save remembers which have been shown).</summary>
    private void ConfigShowDialogs(Contract c, string condition, string? parameter, double ut, IReadOnlyList<VesselObservation>? vessels)
    {
        var key = "dialog:" + condition + ":" + parameter;
        if (c.Config is not { } data || ConfigSet is not { } set || set.Find(data.TypeName) is not { } type || data.Fired.Contains(key))
            return;
        data.Fired.Add(key);
        if (ConfigWorldNow(ut, vessels) is not { } world)
            return;
        try
        {
            foreach (var dialog in ConfigDialogs.Collect(new ConfigRun(c, data, type, set, world, _book, ut, Home), condition, parameter))
                Dialog?.Invoke(dialog);
        }
        catch (ExprException)
        {
            // a text that cannot be worked out is not shown
        }
    }

    /// <summary>Plan 1417: a story dialog a configured contract wants shown (the game queues it for the screen).</summary>
    public event Action<ContractDialog>? Dialog;

    private double Ut(Contract c) => c.AcceptedUt ?? c.OfferedUt;

    // ---- plan 1405: people ---------------------------------------------------------------------------------------------------------------

    /// <summary>Makes the people of a configured contract's <c>SpawnPassengers</c> behaviours (at the accept); returns why not, or null (also null for any other contract).</summary>
    private string? ConfigSpawnPeople(Contract c, double ut, IReadOnlyList<VesselObservation>? current)
    {
        if (c.Config is not { } data || ConfigSet is not { } set || set.Find(data.TypeName) is not { } type || ConfigWorldNow(ut, current) is not { } world)
            return null;
        try
        {
            var run = new ConfigRun(c, data, type, set, world, _book, ut, Home);
            return ConfigKerbals.Spawn(run, Host) ?? ConfigVessels.Spawn(run, Host); // plan 1441: and its SpawnVessel craft
        }
        catch (ExprException ex)
        {
            return Periapsis.Data.Localization.OwnText.Get("#PERI_l4_ce_people_fail", ex.Message);
        }
    }

    /// <summary>The contract is over: the people it made leave the roster (see <see cref="ConfigKerbals.Finish"/>).</summary>
    private void ConfigFinishPeople(Contract c, bool success)
    {
        if (c.Config is { } data)
        {
            ConfigKerbals.Finish(data, Host, success);
            ConfigVessels.Finish(data, _book, Host); // plan 1441
        }
    }

    /// <summary>Runs the people behaviours (<c>RemoveKerbal</c>, <c>ChangeKerbalType</c>, <c>AwardExperience</c>) of one trigger once.</summary>
    private void ConfigRunPeople(Contract c, string trigger, double ut, IReadOnlyList<VesselObservation>? vessels)
    {
        if (c.Config is not { } data || ConfigSet is not { } set || set.Find(data.TypeName) is not { } type || data.Fired.Contains("people:" + trigger))
            return;
        data.Fired.Add("people:" + trigger);
        if (ConfigWorldNow(ut, vessels) is not { } world)
            return;
        try
        {
            ConfigKerbals.Run(new ConfigRun(c, data, type, set, world, _book, ut, Home), Host, trigger);
        }
        catch (ExprException)
        {
            // a value that cannot be worked out leaves the roster as it was
        }
    }

    /// <summary>The names the roster keeps while a configured contract is active (its made people and the ones it only refers to); the session's sweep of finished tourists reads it.</summary>
    public IEnumerable<string> ConfigHeldPeople() => _book.ActiveContracts.Where(c => c.Config is not null).SelectMany(c => c.Config!.HeldPeople());

    /// <summary>Runs the <c>Expression</c> behaviours' assignments of one trigger (<c>CONTRACT_OFFERED</c>, <c>CONTRACT_ACCEPTED</c>, <c>CONTRACT_COMPLETED_SUCCESS</c>, <c>CONTRACT_COMPLETED_FAILURE</c>) once.</summary>
    private void Fire(Contract c, string trigger, double ut, IReadOnlyList<VesselObservation>? vessels = null)
    {
        if (c.Config is not { } data || ConfigSet is not { } set || set.Find(data.TypeName) is not { } type || data.Fired.Contains(trigger))
            return;
        data.Fired.Add(trigger);
        var world = ConfigWorldNow(ut, vessels);
        if (world is null)
            return;
        var run = new ConfigRun(c, data, type, set, world, _book, ut, Home);
        foreach (var behaviour in type.Root.Of(ConfigNodeKind.Behaviour).Where(b => b.Type == "Expression"))
        {
            foreach (var node in behaviour.Children.Where(n => n.NodeName == trigger))
            {
                foreach (var entry in node.Entries)
                {
                    try
                    {
                        world.Store[entry.Key] = run.Eval.EvaluateLive(node, entry);
                    }
                    catch (ExprException)
                    {
                        // a value that cannot be worked out leaves the store as it was
                    }
                }
            }
        }
        SaveStore(world);
    }

    // ---- the clock -----------------------------------------------------------------------------------------------------------------------

    private bool ObserveConfig(Contract c, double ut, IReadOnlyList<VesselObservation> vessels)
    {
        if (c.Config is not { } data || ConfigSet is not { } set || set.Find(data.TypeName) is not { } type || ConfigWorldNow(ut, vessels) is not { } world)
            return false;
        var before = data.Nodes.ToDictionary(kv => kv.Key, kv => kv.Value.State, StringComparer.Ordinal);
        var rowsBefore = c.Parameters.Select(p => p.State).ToList();
        ConfigRun run;
        (ParameterState Contract, bool Changed) result;
        try
        {
            run = new ConfigRun(c, data, type, set, world, _book, ut, Home);
            result = run.Update();
        }
        catch (ExprException)
        {
            return false; // a value that cannot be read leaves the contract as it was
        }
        var changed = result.Changed;
        for (var i = 0; i < c.Parameters.Count; i++)
        {
            if (rowsBefore[i] != c.Parameters[i].State && c.Parameters[i].State == ParameterState.Complete && c.Parameters[i].TitleKey.StartsWith("=" , StringComparison.Ordinal) && !c.Parameters[i].TitleKey.StartsWith("=   ", StringComparison.Ordinal))
                Raise(ContractNoticeKind.ParameterComplete, c, c.Parameters[i]);
        }
        foreach (var (path, state) in data.Nodes)
        {
            before.TryGetValue(path, out var was);
            if (state.State == was || run.Eval.NodeAt(path) is not { Kind: ConfigNodeKind.Parameter } node)
                continue;
            if (state.State == ParameterState.Complete)
            {
                PayParameter(c, run, node, "reward", 1.0);
                ConfigShowDialogs(c, "PARAMETER_COMPLETED", node.Name, ut, vessels);
            }
            else if (state.State == ParameterState.Failed)
            {
                PayParameter(c, run, node, "failure", -1.0);
                ConfigShowDialogs(c, "PARAMETER_FAILED", node.Name, ut, vessels);
            }
        }
        if (result.Contract == ParameterState.Complete && c.State == ContractState.Active)
        {
            Complete(c, ut);
            Fire(c, "CONTRACT_COMPLETED_SUCCESS", ut, vessels);
            ConfigShowDialogs(c, "CONTRACT_SUCCESS", null, ut, vessels);
            ConfigRunPeople(c, "CONTRACT_COMPLETED_SUCCESS", ut, vessels);
            changed = true;
        }
        else if (result.Contract == ParameterState.Failed && c.State == ContractState.Active)
        {
            Fail(c, ut, ContractState.Failed, c.Parameters.FirstOrDefault(p => p.State == ParameterState.Failed));
            Fire(c, "CONTRACT_COMPLETED_FAILURE", ut, vessels);
            ConfigShowDialogs(c, "CONTRACT_FAILED", null, ut, vessels);
            ConfigRunPeople(c, "CONTRACT_COMPLETED_FAILURE", ut, vessels);
            changed = true;
        }
        return changed;
    }

    /// <summary>A parameter's own <c>rewardFunds</c>, <c>rewardScience</c>, <c>rewardReputation</c> (on completion) or <c>failureFunds</c>, <c>failureReputation</c> (on failure) [P, Parameters wiki page].</summary>
    private void PayParameter(Contract c, ConfigRun run, ConfigContractNode node, string prefix, double sign)
    {
        double Read(string key) => run.Number(node, key, 0.0);
        var funds = Read(prefix + "Funds");
        var science = prefix == "reward" ? Read("rewardScience") : 0.0;
        var reputation = Read(prefix + "Reputation");
        if (funds == 0.0 && science == 0.0 && reputation == 0.0)
            return;
        _rewards.Apply(new CareerReward(prefix == "reward" ? RewardReason.ContractReward : RewardReason.ContractFailure, c.TitleKey, sign * funds, science, sign * reputation));
    }

    // ---- events and progress -----------------------------------------------------------------------------------------------------------

    /// <summary>An event with no vessel to look at (<c>PlantFlag</c>, <c>VesselDestroyed</c>) met every unmet node of that type of the active configured contracts.</summary>
    private void ConfigMark(string nodeType, double ut)
    {
        if (ConfigSet is not { } set)
            return;
        foreach (var c in _book.ActiveContracts.Where(c => c.Config is not null).ToList())
        {
            if (c.Config is { } data && set.Find(data.TypeName) is { } type && ConfigWorldNow(ut) is { } world)
                new ConfigRun(c, data, type, set, world, _book, ut, Home).Mark(nodeType);
        }
    }

    /// <summary>Plan 1420: a science result (an experiment ran, or its data was transmitted or recovered) is counted by the <c>CollectScience</c> parameters of the active configured contracts.</summary>
    public void OnScienceResult(ConfigScienceResult result, double ut)
    {
        if (ConfigSet is not { } set || ConfigWorldNow(ut) is not { } world)
            return;
        var changed = false;
        foreach (var c in _book.ActiveContracts.Where(c => c.Config is not null).ToList())
        {
            if (c.Config is { } data && set.Find(data.TypeName) is { } type)
                changed |= new ConfigRun(c, data, type, set, world, _book, ut, Home).RecordScience(result);
        }
        if (changed)
            _save?.Invoke();
    }

    /// <summary>Two vessels docked (<paramref name="keyA"/> and <paramref name="keyB"/> are their keys): the docking and rendezvous facts, and a <c>Docking</c> parameter of every active configured contract.</summary>
    public void OnVesselsDocked(string keyA, string keyB, double ut)
    {
        foreach (var fact in new[] { ConfigRequirements.Fact.Docking, ConfigRequirements.Fact.Rendezvous })
            if (!_book.Progress.Contains(fact))
                _book.Progress.Add(fact);
        foreach (var c in _book.ActiveContracts.Where(c => c.Config is not null))
            c.Config!.Docked.Add(keyA + "|" + keyB);
        _save?.Invoke();
    }

    /// <summary>The progress facts the milestones do not keep (escape, spacewalk, surface EVA, return from orbit or surface), read from the vessels each second; only in a game that has configured contracts.</summary>
    private void UpdateConfigProgress(IReadOnlyList<VesselObservation> vessels)
    {
        if (ConfigContracts is null)
            return;
        void Add(string fact)
        {
            if (!_book.Progress.Contains(fact))
                _book.Progress.Add(fact);
        }
        foreach (var v in vessels)
        {
            var inSpace = v.Situation is ContractSituation.SubOrbital or ContractSituation.Orbiting or ContractSituation.Escaping;
            var onGround = v.Situation is ContractSituation.Landed or ContractSituation.Splashed;
            if (v.Situation == ContractSituation.Escaping)
                Add(ConfigRequirements.Fact.Escape(v.Body));
            if (v.IsPerson && inSpace)
                Add(ConfigRequirements.Fact.Spacewalk);
            if (v.IsPerson && v.Situation == ContractSituation.Landed)
                Add(ConfigRequirements.Fact.SurfaceEva(v.Body));
            if (v.IsPerson)
                continue;
            if (!_book.VesselHistory.TryGetValue(v.Key, out var history))
                _book.VesselHistory[v.Key] = history = new List<string>();
            void Remember(string what)
            {
                if (!history.Contains(what, StringComparer.Ordinal))
                    history.Add(what);
            }
            if (v.Situation == ContractSituation.Orbiting)
                Remember("orbit:" + v.Body);
            if (v.Situation == ContractSituation.Landed && !string.Equals(v.Body, Home, StringComparison.Ordinal))
                Remember("landed:" + v.Body);
            if (onGround && string.Equals(v.Body, Home, StringComparison.Ordinal))
            {
                foreach (var what in history.ToList())
                {
                    if (what.StartsWith("orbit:", StringComparison.Ordinal))
                        Add(ConfigRequirements.Fact.ReturnFromOrbit(what[6..]));
                    else if (what.StartsWith("landed:", StringComparison.Ordinal))
                        Add(ConfigRequirements.Fact.ReturnFromSurface(what[7..]));
                }
                if (history.Count > 0)
                    Add(ConfigRequirements.Fact.LandedHome(Home));
            }
        }
    }
}
