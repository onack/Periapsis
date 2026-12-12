// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1634: the career, crew and contract names Contract Configurator binds (the load census: the types whose absence stopped 300 of its methods
// compiling, and the contract base members its own contract and parameter classes call). The layer runs no contract system of its own; a contract or
// parameter keeps its state as the mod sets it, and what the original would ask the game (a roster, a launch site, a progress milestone) answers from
// the stand-in world or with "none". Enum orders are [H] unless marked.

public partial class ProtoCrewMember
{
    /// <summary>Values [P]: the modder reference's order.</summary>
    public enum Gender
    {
        Male = 0,
        Female = 1,
    }

    /// <summary>Values [P]: the modder reference's order.</summary>
    public enum RosterStatus
    {
        Available = 0,
        Assigned = 1,
        Dead = 2,
        Missing = 3,
    }

    public Gender gender { get; set; } = Gender.Male;

    public RosterStatus rosterStatus { get; set; } = RosterStatus.Available;

    public void set_type(KerbalType value) => type = value;

    /// <summary>Renames the crew member; false for an empty name.</summary>
    public bool ChangeName(string newName)
    {
        if (string.IsNullOrEmpty(newName))
            return false;
        name = newName;
        return true;
    }

    public void ArchiveFlightLog()
    {
    }
}

/// <summary>The crew roster (the stand-in holds the crew the host mirrors; none by default).</summary>
public partial class KerbalRoster
{
    private readonly List<ProtoCrewMember> _crew = new List<ProtoCrewMember>();

    public int Count => _crew.Count;

    public ProtoCrewMember this[int index] => _crew[index];

    public IEnumerable<ProtoCrewMember> Crew => _crew;

    public int GetActiveCrewCount() => _crew.Count;

    /// <summary>A new crew member of a kind, added to the roster [H: named by number; the original draws a name].</summary>
    public ProtoCrewMember GetNewKerbal(ProtoCrewMember.KerbalType type = ProtoCrewMember.KerbalType.Crew)
    {
        var p = new ProtoCrewMember { name = "Crew " + (_crew.Count + 1), type = type };
        _crew.Add(p);
        return p;
    }

    public bool Remove(string name) => _crew.RemoveAll(c => c.name == name) > 0;

    public static void AddExperienceType(string type, string desc, float recoverValue, float flightValue)
    {
    }

    /// <summary>The level for an amount of experience [P: the published thresholds 2, 8, 16, 32, 64].</summary>
    public static int CalculateExperienceLevel(float xp) => xp < 2f ? 0 : xp < 8f ? 1 : xp < 16f ? 2 : xp < 32f ? 3 : xp < 64f ? 4 : 5;

    public static Type GetExperienceTraitType(string name) => typeof(Experience.ExperienceTrait);

    public static void SetExperienceTrait(ProtoCrewMember pcm, string traitName)
    {
        if (pcm != null)
            pcm.trait = traitName ?? "";
    }
}

public partial class Game
{
    public KerbalRoster CrewRoster = new KerbalRoster();
    public string flagURL = "";
    public uint launchID = 1;

    /// <summary>Adds a vessel from its node: the host owns the vessels, so none is made here [H].</summary>
    public ProtoVessel AddVessel(ConfigNode protoVesselNode) => null;
}

/// <summary>
/// A career milestone (a world first). Plan 1636: the one node type (the progress tree's node types derive from it; a second copy in the achievements
/// namespace was not the original's [P] and a call through this one on it was not type-safe). Unreached until the host marks it
/// (<see cref="PeriapsisSet"/>).
/// </summary>
public class ProgressNode
{
    public string Id { get; protected set; } = "";

    public bool IsReached { get; protected set; }

    public bool IsComplete { get; protected set; }

    public bool IsCompleteManned { get; protected set; }

    public bool IsCompleteUnmanned { get; protected set; }

    public double AchieveDate { get; protected set; }

    /// <summary>Plan 1636 (host side): marks the node reached and/or complete (complete counts as unmanned unless <paramref name="manned"/>).</summary>
    public void PeriapsisSet(bool reached, bool complete, bool manned = false)
    {
        IsReached = reached || complete;
        IsComplete = complete;
        IsCompleteManned = complete && manned;
        IsCompleteUnmanned = complete && !manned;
    }
}

/// <summary>A town or launch facility on a body's surface (the stand-in has none).</summary>
public partial class PQSCity : PQSMod
{
    public CelestialBody celestialBody => null;
}

/// <summary>A launch site.</summary>
public partial class LaunchSite
{
    public class SpawnPoint
    {
        public string name = "";
        public double latitude;
        public double longitude;
    }

    public string name = "";
    public string launchSiteName = "";
    public PQSCity pqsCity;

    public CelestialBody Body => null;

    public bool IsSetup => false;

    public SpawnPoint GetSpawnPoint(string spawnPointName) => null;
}

/// <summary>A technology's research record.</summary>
public class ProtoTechNode
{
    public string techID = "";
    public int scienceCost;
    public RDTech.State state = RDTech.State.Unavailable;
    public List<AvailablePart> partsPurchased = new List<AvailablePart>();
}

public partial class ResearchAndDevelopment
{
    private readonly Dictionary<string, ProtoTechNode> _techStates = new Dictionary<string, ProtoTechNode>();

    public ProtoTechNode GetTechState(string techID) => techID != null && _techStates.TryGetValue(techID, out var n) ? n : null;

    public void SetTechState(string techID, ProtoTechNode techState)
    {
        if (techID != null)
            _techStates[techID] = techState;
    }
}

public static partial class GameEvents
{
    public static EventData<ProgressNode> OnProgressReached = new EventData<ProgressNode>("OnProgressReached");

    public static EventData<ProtoCrewMember, ProtoCrewMember.RosterStatus, ProtoCrewMember.RosterStatus> onKerbalStatusChange =
        new EventData<ProtoCrewMember, ProtoCrewMember.RosterStatus, ProtoCrewMember.RosterStatus>("onKerbalStatusChange");
}

namespace Experience
{
    /// <summary>A trait's configuration: its name and title.</summary>
    public class ExperienceTraitConfig
    {
        public string Name { get; set; } = "";
        public string Title { get; set; } = "";
    }

    public partial class ExperienceTrait
    {
        public ExperienceTraitConfig Config { get; private set; } = new ExperienceTraitConfig();

        public static ExperienceTrait Create(Type type, ExperienceTraitConfig config, ProtoCrewMember crewMember) =>
            new ExperienceTrait { Config = config ?? new ExperienceTraitConfig(), TypeName = config?.Name ?? "", Title = config?.Title ?? "" };
    }

    public partial class ExperienceSystemConfig
    {
        public List<ExperienceTraitConfig> Categories { get; } = new List<ExperienceTraitConfig>();
    }
}

namespace Contracts
{
    /// <summary>Where on a body a contract applies. Values [H].</summary>
    public enum BodyLocation
    {
        Surface = 0,
        Space = 1,
    }

    public partial class Contract
    {
        public enum DeadlineType
        {
            None = 0,
            Fixed = 1,
            Floating = 2,
        }

        public enum Viewed
        {
            Unseen = 0,
            Seen = 1,
            Read = 2,
        }

        public bool AutoAccept;
        public bool IgnoresWeight;
        public double TimeDeadline;
        public double TimeExpiry;
        public double dateExpire;
        public double dateFinished;
        public double dateAccepted;
        public DeadlineType deadlineType = DeadlineType.Floating;
        public DeadlineType expiryType = DeadlineType.Floating;
        public EventData<State> OnStateChange = new EventData<State>("OnStateChange");

        private Guid _guid = Guid.NewGuid();
        private Viewed _viewed = Viewed.Unseen;

        public Guid ContractGuid => _guid;
        public Viewed ContractViewed => _viewed;
        public double DateAccepted => dateAccepted;
        public double DateExpire => dateExpire;
        public double DateFinished => dateFinished;
        public string Title => GetTitle();
        public string Description => GetDescription();

        /// <summary>The universal time.</summary>
        public static double GameTime => Planetarium.GetUniversalTime();

        public void SetViewed(Viewed v) => _viewed = v;

        /// <summary>Moves the contract to a state and tells its listeners.</summary>
        public void SetState(State s)
        {
            ContractState = s;
            OnStateChange.Fire(s);
        }

        private bool Move(State s, Action hook)
        {
            SetState(s);
            hook();
            OnFinished();
            return true;
        }

        /// <summary>
        /// Plan 1644: accepting makes the contract the contract system's (a pack that kept the offer in its own list hands it over here), registers its
        /// parameters, then the contract's own hook and the game's accepted event [P: the modding reference's lifecycle; the order of the last two H].
        /// </summary>
        public bool Accept()
        {
            if (ContractState != State.Offered && ContractState != State.Generated)
                return false;
            dateAccepted = GameTime;
            SetState(State.Active);
            PeriapsisRegisterParameters();
            OnAccepted();
            GameEvents.Contract.onAccepted.Fire(this);
            // After the event: Contract Configurator's pre-loader moves the contract into the system's list itself on it [C: measured, it was listed
            // twice when the host added it first].
            if (!ContractSystem.Instance.Contracts.Contains(this))
                ContractSystem.Instance.Contracts.Add(this);
            GameEvents.Contract.onContractsListChanged.Fire();
            return true;
        }

        public bool Decline() => Move(State.Declined, OnDeclined);

        public bool Cancel() => Move(State.Cancelled, OnCancelled);

        public bool Fail() => Move(State.Failed, OnFailed);

        public void Withdraw()
        {
            SetState(State.Withdrawn);
            OnWithdrawn();
        }

        public void GenerateFailed() => OnGenerateFailed();

        public void SetExpiry() => SetExpiry(1f, 7f);

        public void SetExpiry(float minDays, float maxDays) => TimeExpiry = (minDays + maxDays) * 0.5 * KSPUtil.dateTimeFormatter.Day;

        public void Update() => OnUpdate();

        public void Save(ConfigNode node)
        {
            node.AddValue("guid", _guid.ToString());
            node.AddValue("state", ContractState.ToString());
            OnSave(node);
        }

        /// <summary>Plan 1635: virtual (Contract Configurator overrides it; the census's dispatch check found it).</summary>
        public virtual string MissionControlTextRich() => Title;

        private static readonly System.Reflection.MethodInfo GenerateMethod =
            typeof(Contract).GetMethod(nameof(Generate), new[] { typeof(Type), typeof(ContractPrestige), typeof(int), typeof(State) });

        /// <summary>A contract of a type: made and given its prestige and seed; false generation gives null [H: the original also rolls agents and rewards].</summary>
        public static Contract Generate(Type contractType, ContractPrestige difficulty, int seed, State state)
        {
            // Plan 1636: a patch point (Contract Configurator hands out its preloaded contracts from a prefix here).
            if (Periapsis.ModHost.Native.Game.GameHooks.RunPrefixes is { } prefixes)
            {
                object result = null;
                if (!prefixes(GenerateMethod, null, new object[] { contractType, difficulty, seed, state }, ref result))
                    return result as Contract;
            }
            if (contractType == null || !typeof(Contract).IsAssignableFrom(contractType))
                return null;
            var c = (Contract)Activator.CreateInstance(contractType);
            c.prestige = difficulty;
            c.MissionSeed = seed;
            c.ContractState = state;
            return c.Generate() ? c : null;
        }

        /// <summary>Loads a contract's node into it.</summary>
        public static Contract Load(Contract contract, ConfigNode node)
        {
            if (contract == null || node == null)
                return contract;
            if (Guid.TryParse(node.GetValue("guid"), out var g))
                contract._guid = g;
            if (Enum.TryParse<State>(node.GetValue("state"), out var s))
                contract.ContractState = s;
            contract.OnLoad(node);
            return contract;
        }

        protected virtual void OnAccepted()
        {
        }

        protected virtual void OnCancelled()
        {
        }

        protected virtual void OnCompleted()
        {
        }

        protected virtual void OnDeadlineExpired()
        {
        }

        protected virtual void OnDeclined()
        {
        }

        protected virtual void OnFailed()
        {
        }

        protected virtual void OnFinished()
        {
        }

        protected virtual void OnGenerateFailed()
        {
        }

        protected virtual void OnOfferExpired()
        {
        }

        protected virtual void OnOffered()
        {
        }

        protected virtual void OnParameterStateChange(ContractParameter p)
        {
        }

        protected virtual void OnRegister()
        {
        }

        protected virtual void OnUnregister()
        {
        }

        protected virtual void OnUpdate()
        {
        }

        protected virtual void OnWithdrawn()
        {
        }
    }

    public partial class ContractParameter
    {
        public bool enabled = true;
        public bool optional;
        public EventData<ContractParameter, ParameterState> OnStateChange = new EventData<ContractParameter, ParameterState>("OnStateChange");

        public bool Enabled => enabled;

        public bool Optional
        {
            get => optional;
            set => optional = value;
        }

        public string Title => GetTitle();

        public string Notes => GetNotes();

        public ContractParameter this[int index] => _children[index];

        public ContractParameter GetParameter(int index) => _children[index];

        public void RemoveParameter(int index) => _children.RemoveAt(index);

        public void Enable() => enabled = true;

        public void Disable(bool resetState = true)
        {
            enabled = false;
            if (resetState)
                state = ParameterState.Incomplete;
        }

        public void Reset() => state = ParameterState.Incomplete;

        public void SetFailed() => PeriapsisSetState(ParameterState.Failed); // plan 1644: the parent hears it too

        public void AwardCompletion()
        {
        }

        public void PenalizeFailure()
        {
        }

        /// <summary>Protected: Contract Configurator overrides it at that access (a public one stopped its parameter types loading: measured).</summary>
        protected virtual string GetMessageComplete() => "";

        protected virtual void OnParameterStateChange(ContractParameter p)
        {
        }
    }

    public partial class ContractSystem
    {
        /// <summary>The contract types the system offers (the mods register theirs).</summary>
        public static List<Type> ContractTypes = new List<Type>();

        public static List<Type> MandatoryTypes = new List<Type>();

        public List<Contract> ContractsFinished { get; } = new List<Contract>();

        public int GetActiveContractCount() => Contracts.FindAll(c => c.ContractState == Contract.State.Active).Count;

        public static void AdjustWeight(string contractType, Contract contract)
        {
        }

        /// <summary>How many contracts of each prestige may be offered [H: two of each].</summary>
        public static void GetContractCounts(float rep, int avgContracts, out int tier1, out int tier2, out int tier3)
        {
            tier1 = tier2 = tier3 = 2;
        }
    }
}
