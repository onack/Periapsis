// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1611 (ADR-020): contract, waypoint and planetarium stand-ins, so the DLL's contract and parameter classes load. Every name and
// signature is one DMagic.dll references (modsigs: type references, member references, and the virtual methods its own subclasses
// override, with their access). Behaviour is inert: nothing of ours offers, ticks or saves a mod contract, so these types are only
// loaded, never driven. Enum numbers are [H] (a compiled mod carries only the number; no source we may read gives the table).

/// <summary>A list kept in insertion order and looked up by key (the DLL builds two: anomaly objects by name, part lists by number).</summary>
public partial class DictionaryValueList<TKey, TValue>
{
    private readonly Dictionary<TKey, TValue> _map = new Dictionary<TKey, TValue>();
    private readonly List<TValue> _values = new List<TValue>();

    public DictionaryValueList()
    {
    }

    private readonly List<TKey> _keys = new List<TKey>();

    public int Count => _values.Count;

    public TValue this[TKey key]
    {
        get => _map[key];
        set // plan 1620: set or add (DMagic's science ledger, the load census)
        {
            if (_map.ContainsKey(key))
                _values[_keys.IndexOf(key)] = value;
            else
            {
                _keys.Add(key);
                _values.Add(value);
            }
            _map[key] = value;
        }
    }

    /// <summary>The value at <paramref name="index"/> in insertion order.</summary>
    public TValue At(int index) => _values[index];

    /// <summary>Plan 1620: the key at <paramref name="index"/> in insertion order.</summary>
    public TKey KeyAt(int index) => _keys[index];

    /// <summary>Adds a new key; false when the key is there already.</summary>
    public bool Add(TKey key, TValue value)
    {
        if (_map.ContainsKey(key))
            return false;
        _map[key] = value;
        _keys.Add(key);
        _values.Add(value);
        return true;
    }

    public bool Contains(TKey key) => _map.ContainsKey(key);

    // Plan 1620: the members the load census found missing (DMagic, SystemHeat and others; modsigs signatures).
    public bool Remove(TKey key)
    {
        if (!_map.Remove(key))
            return false;
        var i = _keys.IndexOf(key);
        _keys.RemoveAt(i);
        _values.RemoveAt(i);
        return true;
    }

    public void Clear()
    {
        _map.Clear();
        _keys.Clear();
        _values.Clear();
    }

    public bool TryGetValue(TKey key, out TValue value) => _map.TryGetValue(key, out value);

    public Dictionary<TKey, TValue>.ValueCollection Values => _map.Values;

    public Dictionary<TKey, TValue>.KeyCollection Keys => _map.Keys;

    public Dictionary<TKey, TValue>.Enumerator GetDictEnumerator() => _map.GetEnumerator();
}

/// <summary>The solar system's clock and its two named bodies.</summary>
public partial class Planetarium
{
    public static Planetarium fetch;
    public CelestialBody Home;
    public CelestialBody Sun;

    /// <summary>Plan 1612: universal time as a field of the instance (NearFutureElectrical.dll reads it; modsigs); the host keeps it equal to <see cref="GetUniversalTime"/>.</summary>
    public double time;

    /// <summary>Universal time: plan 1612, the sim's clock as the host mirrors it each step.</summary>
    public static double GetUniversalTime() => Periapsis.ModHost.Native.Game.GameHooks.UniversalTime;
}

/// <summary>Draws a contract's orbit (nothing is drawn).</summary>
public partial class ContractOrbitRenderer
{
}

namespace Contracts
{
    /// <summary>[H] numbers.</summary>
    public enum ParameterState
    {
        Incomplete = 0,
        Complete = 1,
        Failed = 2,
    }

    /// <summary>Something that holds contract parameters.</summary>
    public partial interface IContractParameterHost
    {
        void RemoveParameter(ContractParameter parameter);
    }

    /// <summary>A contract (inert).</summary>
    public partial class Contract : IContractParameterHost
    {
        /// <summary>[H] numbers.</summary>
        public enum ContractPrestige
        {
            Trivial = 0,
            Significant = 1,
            Exceptional = 2,
        }

        /// <summary>[H] numbers and order.</summary>
        public enum State
        {
            Generated = 0,
            Offered = 1,
            OfferExpired = 2,
            Declined = 3,
            Cancelled = 4,
            Active = 5,
            Completed = 6,
            DeadlineExpired = 7,
            Failed = 8,
            Withdrawn = 9,
        }

        private readonly List<ContractParameter> _parameters = new List<ContractParameter>();

        public Agents.Agent agent;
        public ContractPrestige prestige;

        public Contract()
        {
            lock (PeriapsisMade)
            {
                PeriapsisMade.RemoveAll(w => !w.TryGetTarget(out _));
                PeriapsisMade.Add(new WeakReference<Contract>(this));
            }
        }

        /// <summary>
        /// Plan 1639: every contract made and still held by someone (weakly kept): a contract pack that keeps its offers in its own list (Contract
        /// Configurator's pre-loader) is read from here, since its offers never reach the contract system until accepted.
        /// </summary>
        public static readonly List<WeakReference<Contract>> PeriapsisMade = new List<WeakReference<Contract>>();

        public ContractPrestige Prestige => prestige;

        public State ContractState { get; protected set; } = State.Generated;

        public int MissionSeed { get; protected set; }

        public int ParameterCount => _parameters.Count;

        /// <summary>Plan 1627: the top-level parameters (SCANsat, Contract Configurator).</summary>
        public IEnumerable<ContractParameter> AllParameters => _parameters;

        public ContractParameter GetParameter(int index) => _parameters[index];

        public T GetParameter<T>(string id) where T : ContractParameter
        {
            foreach (var p in _parameters)
                if (p is T t && (id == null || p.ID == id))
                    return t;
            return null;
        }

        public ContractParameter AddParameter(ContractParameter parameter, string id = null)
        {
            parameter.ID = id;
            parameter.Attach(this, this);
            _parameters.Add(parameter);
            return parameter;
        }

        public void RemoveParameter(ContractParameter parameter) => _parameters.Remove(parameter);

        public float GetDestinationWeight(CelestialBody body) => 1f;

        public void SetDeadlineDays(float days, CelestialBody body = null)
        {
        }

        public void SetDeadlineYears(float years, CelestialBody body = null)
        {
        }

        public void SetExpiry(int minDays, int maxDays)
        {
        }

        /// <summary>Plan 2077: the rewards the contract's mod set (the value last set is kept). The native host reads them for Mission Control.</summary>
        public float FundsAdvance { get; private set; }

        public float FundsCompletion { get; private set; }

        public float FundsFailure { get; private set; }

        public float ReputationCompletion { get; private set; }

        public float ReputationFailure { get; private set; }

        public float ScienceCompletion { get; private set; }

        public void SetFunds(float advance, float completion, float failure, CelestialBody body = null)
        {
            FundsAdvance = advance;
            FundsCompletion = completion;
            FundsFailure = failure;
        }

        public void SetReputation(float completion, float failure, CelestialBody body = null)
        {
            ReputationCompletion = completion;
            ReputationFailure = failure;
        }

        public void SetScience(float completion, CelestialBody body = null)
        {
            ScienceCompletion = completion;
        }

        public void Unregister()
        {
        }

        public static List<CelestialBody> GetBodies_Reached(bool includeHome, bool includeSun) => new List<CelestialBody>();

        public static List<CelestialBody> GetBodies_NextUnreached(int depth, Func<CelestialBody, bool> where) => new List<CelestialBody>();

        // The virtuals DMagic's contracts override, with the access they override them at.
        protected virtual bool Generate() => false;

        public virtual bool MeetRequirements() => false;

        public virtual bool CanBeCancelled() => true;

        public virtual bool CanBeDeclined() => true;

        protected virtual string GetDescription() => "";

        protected virtual string GetHashString() => "";

        protected virtual string GetNotes() => "";

        protected virtual string GetSynopsys() => "";

        protected virtual string GetTitle() => "";

        protected virtual string MessageCompleted() => "";

        protected virtual void OnLoad(ConfigNode node)
        {
        }

        protected virtual void OnSave(ConfigNode node)
        {
        }
    }

    /// <summary>A contract parameter (inert).</summary>
    public partial class ContractParameter : IContractParameterHost
    {
        private readonly List<ContractParameter> _children = new List<ContractParameter>();

        public bool disableOnStateChange;

        public ContractParameter()
        {
        }

        /// <summary>Plan 1636: a public setter (Contract Configurator's parameter factory sets it; an internal one threw a method access error).</summary>
        public string ID { get; set; }

        public Contract Root { get; private set; }

        public IContractParameterHost Parent { get; private set; }

        public ParameterState State { get => state; private set => state = value; }

        /// <summary>Plan 1629: the state's field (a subclass sets it directly, 2 corpus DLLs).</summary>
        protected ParameterState state;

        public bool DisableOnStateChange
        {
            get => disableOnStateChange;
            set => disableOnStateChange = value;
        }

        public int ParameterCount => _children.Count;

        public IEnumerable<ContractParameter> AllParameters => _children;

        internal void Attach(Contract root, IContractParameterHost parent)
        {
            Root = root;
            Parent = parent;
        }

        public ContractParameter AddParameter(ContractParameter parameter, string id = null)
        {
            parameter.ID = id;
            parameter.Attach(Root, this);
            _children.Add(parameter);
            return parameter;
        }

        public void RemoveParameter(ContractParameter parameter) => _children.Remove(parameter);

        public T GetParameter<T>(string id) where T : ContractParameter
        {
            foreach (var p in _children)
                if (p is T t && (id == null || p.ID == id))
                    return t;
            return null;
        }

        public bool AllChildParametersComplete()
        {
            foreach (var p in _children)
                if (p.State != ParameterState.Complete)
                    return false;
            return true;
        }

        /// <summary>Plan 1644: the change reaches the listeners and the parent (the contract completes when every required parameter is).</summary>
        public void SetComplete() => PeriapsisSetState(ParameterState.Complete);

        public void SetIncomplete() => PeriapsisSetState(ParameterState.Incomplete);

        /// <summary>Plan 2077: the rewards this parameter's mod set (the native host adds them to the contract's own).</summary>
        public float FundsCompletion { get; private set; }

        public float FundsFailure { get; private set; }

        public float ReputationCompletion { get; private set; }

        public float ReputationFailure { get; private set; }

        public float ScienceCompletion { get; private set; }

        public void SetFunds(float completion, float failure, CelestialBody body = null)
        {
            FundsCompletion = completion;
            FundsFailure = failure;
        }

        public void SetReputation(float completion, float failure, CelestialBody body = null)
        {
            ReputationCompletion = completion;
            ReputationFailure = failure;
        }

        public void SetScience(float completion, CelestialBody body = null)
        {
            ScienceCompletion = completion;
        }

        public void Unregister()
        {
        }

        // The virtuals DMagic's parameters override.
        protected virtual string GetHashString() => "";

        protected virtual string GetNotes() => "";

        protected virtual string GetTitle() => "";

        protected virtual void OnLoad(ConfigNode node)
        {
        }

        protected virtual void OnSave(ConfigNode node)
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
    }

    /// <summary>
    /// The contract system. Plan 1639: a scenario module, as mods use it (Contract Configurator null-checks its instance through the engine object's
    /// equality; on a plain class that call read a field the object does not have, so its count of current contracts came out 0 or 6 at random, and
    /// its pre-loader offered 301 contracts in some runs) [C: the mod's IL calls <c>UnityEngine.Object::op_Equality</c> on it].
    /// </summary>
    public partial class ContractSystem : ScenarioModule
    {
        public static ContractSystem Instance { get; } = new ContractSystem();

        /// <summary>Plan 1627: true once the system has loaded (always; there are no contracts to load [H]).</summary>
        public static bool loaded = true;

        /// <summary>Plan 1861: the contract weights by contract name (Kopernicus's contract patch reads and writes the table; no contract is offered here [H]).</summary>
        public static Dictionary<string, int> ContractWeights = new Dictionary<string, int>();

        public List<Contract> Contracts { get; } = new List<Contract>();

        // Plan 1644: read from the list (accepted mod contracts live there now) [H: "current" = offered or active].
        public T[] GetCurrentContracts<T>(Func<T, bool> where = null) where T : Contract =>
            Pick<T>(c => c.ContractState == Contract.State.Offered || c.ContractState == Contract.State.Active, where);

        public T[] GetCurrentActiveContracts<T>(Func<T, bool> where = null) where T : Contract => Pick<T>(c => c.ContractState == Contract.State.Active, where);

        public T[] GetCompletedContracts<T>(Func<T, bool> where = null) where T : Contract => Pick<T>(c => c.ContractState == Contract.State.Completed, where);

        private T[] Pick<T>(Func<Contract, bool> state, Func<T, bool> where) where T : Contract
        {
            var list = new List<T>();
            foreach (var c in Contracts)
                if (c is T t && state(c) && (where == null || where(t)))
                    list.Add(t);
            return list.ToArray();
        }
    }

    namespace Agents
    {
        /// <summary>A contract agency.</summary>
        public partial class Agent
        {
            public string Name { get; set; } = "";
        }

        /// <summary>The agencies (none).</summary>
        public partial class AgentList
        {
            public static AgentList Instance { get; } = new AgentList();

            /// <summary>Plan 1635: the agency of a name: its config name (a localisation tag for many packs) or its shown name.</summary>
            public Agent GetAgent(string name)
            {
                PeriapsisEnsureLoaded();
                return _agencies.Find(a => a.Name == name || a.PeriapsisConfigName == name);
            }

            public Agent GetAgentRandom()
            {
                PeriapsisEnsureLoaded();
                return _agencies.Count == 0 ? null : _agencies[new System.Random().Next(_agencies.Count)];
            }

            private bool _loaded;

            /// <summary>Plan 1635: the AGENT nodes of the loaded configs, read once (name, title, description, logo paths, mentalities) [P: the node's
            /// fields as the corpus's agency files write them].</summary>
            public void PeriapsisEnsureLoaded()
            {
                if (_loaded || GameDatabase.Instance == null)
                    return;
                _loaded = true;
                foreach (var n in GameDatabase.Instance.GetConfigNodes("AGENT"))
                {
                    var raw = n.GetValue("name") ?? "";
                    if (raw.Length == 0 || _agencies.Exists(a => a.PeriapsisConfigName == raw))
                        continue;
                    _agencies.Add(new Agent
                    {
                        PeriapsisConfigName = raw,
                        Name = KSP.Localization.Localizer.Format(raw),
                        Title = KSP.Localization.Localizer.Format(n.GetValue("title") ?? raw),
                        Description = KSP.Localization.Localizer.Format(n.GetValue("description") ?? ""),
                        LogoURL = n.GetValue("logoURL") ?? "",
                        Mentalities = new List<string>(n.GetValues("mentality")),
                    });
                }
            }
        }
    }

    namespace Parameters
    {
        /// <summary>Enter orbit around a body.</summary>
        public class EnterOrbit : ContractParameter
        {
            public EnterOrbit(CelestialBody body)
            {
            }
        }
    }
}

namespace FinePrint
{
    /// <summary>A map waypoint.</summary>
    public partial class Waypoint
    {
        public bool blocksInput;
        public bool enableMarker;
        public bool enableTooltip;
        public bool isNavigatable;
        public bool isOnSurface;
        public bool landLocked;
        public double altitude;
        public double latitude;
        public double longitude;
        public int iconSize;
        public int index;
        public int seed;
        public string celestialName;
        public string id;
        public string name;
        public global::Contracts.Contract contractReference;
        public Vector3 orbitPosition;

        /// <summary>Plan 1627 (SCANsat, Contract Configurator, the census): the rest of the members DLLs name.</summary>
        public bool isExplored;
        public bool isClustered;
        public bool visible = true;
        public double height;
        public Guid navigationId = Guid.NewGuid();

        public int uniqueSeed => seed;

        public CelestialBody celestialBody => FlightGlobals.Bodies?.Find(b => b != null && b.bodyName == celestialName);

        public void SetFadeRange(double range)
        {
        }

        public Waypoint()
        {
        }
    }

    /// <summary>The waypoint list (kept, never drawn). Plan 1627: an instance (<c>Instance()</c>, <c>Waypoints</c>), as SCANsat and RasterPropMonitor bind it.</summary>
    public partial class WaypointManager
    {
        private static readonly WaypointManager _instance = new WaypointManager();

        public static WaypointManager Instance() => _instance;

        public List<Waypoint> Waypoints { get; } = new List<Waypoint>();

        public static void AddWaypoint(Waypoint waypoint) => _instance.Waypoints.Add(waypoint);

        public static void RemoveWaypoint(Waypoint waypoint) => _instance.Waypoints.Remove(waypoint);
    }

    /// <summary>The contract tuning DMagic reads.</summary>
    public static class ContractDefs
    {
        public static bool DisplayOfferedOrbits = true;
        public static bool DisplayOfferedWaypoints = true;

        /// <summary>Plan 1627: survey trigger ranges (SCANsat). Values [H].</summary>
        public static class Survey
        {
            public static double MaximumTriggerRange = 15000;
            public static double MinimumTriggerRange = 500;
        }

        public static class Satellite
        {
            public static double SignificantDeviation = 10;
            public static float TrivialInclinationDifficulty = 0.2f;
        }
    }

    namespace Utilities
    {
        /// <summary>[H] numbers.</summary>
        public enum OrbitType
        {
            RANDOM = 0,
            POLAR = 1,
            EQUATORIAL = 2,
            STATIONARY = 3,
            SYNCHRONOUS = 4,
            KOLNIYA = 5,
            TUNDRA = 6,
        }

        /// <summary>[H] numbers.</summary>
        public enum ProgressType
        {
            REACHED = 0,
            ORBIT = 1,
            LANDING = 2,
            ESCAPE = 3,
            FLYBY = 4,
            SPLASHDOWN = 5,
            SCIENCE = 6,
        }

        /// <summary>A contract that updates its waypoints (no members are referenced).</summary>
        public interface IUpdateWaypoints
        {
        }

        /// <summary>A parameter with waypoints.</summary>
        public class WaypointParameter : global::Contracts.ContractParameter
        {
            public CelestialBody TargetBody;

            public WaypointParameter()
            {
            }

            public virtual void CleanupWaypoints()
            {
            }

            public virtual void UpdateWaypoints(bool focused)
            {
            }
        }

        public static class CelestialUtilities
        {
            /// <summary>Plan 1629: the terrain's height at a point (the body's terrain system: the host's terrain; 0 without one).</summary>
            public static double TerrainAltitude(CelestialBody body, double latitude, double longitude, bool underwater = false)
            {
                if (body == null || body.pqsController == null)
                    return 0.0;
                var h = body.pqsController.GetSurfaceHeight(body.GetRelSurfaceNVector(latitude, longitude)) - body.Radius;
                return underwater ? h : Math.Max(h, 0.0);
            }

            public static bool CanBodyBeKolniya(CelestialBody body) => false;

            public static bool CanBodyBeTundra(CelestialBody body) => false;

            public static float PlanetScienceRanking(CelestialBody body) => 1f;

            /// <summary>Plan 1627: the body's highest terrain (SCANsat scales its map). The radius times 1 % [H]: no terrain maximum is known here.</summary>
            public static double GetHighestPeak(CelestialBody body) => body == null ? 0 : body.Radius * 0.01;

            public static bool CanBodyBeSynchronous(CelestialBody body, double deviation) => false;
        }

        /// <summary>Plan 1627: names for generated sites (SCANsat, Contract Configurator). A plain "Site N" [H]: the original's name tables are not data here.</summary>
        public static partial class StringUtilities
        {
            public static string GenerateSiteName(int seed, CelestialBody body, bool isOceanic, bool isLandlocked) =>
                "Site " + ((seed & 0x7fffffff) % 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);

            public static string IntegerToGreek(int number)
            {
                string[] names = { "Alpha", "Beta", "Gamma", "Delta", "Epsilon", "Zeta", "Eta", "Theta", "Iota", "Kappa", "Lambda", "Mu" };
                return number >= 0 && number < names.Length ? names[number] : number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        public static class OrbitUtilities
        {
            public static Orbit GenerateOrbit(int seed, CelestialBody body, OrbitType type, double altitudeDifficulty, double inclinationDifficulty, double eccentricity) => new Orbit();
        }

        public static class ProgressUtilities
        {
            public static List<CelestialBody> GetBodiesProgress(ProgressType type, bool complete, Func<CelestialBody, bool> where = null, List<CelestialBody> list = null) => list ?? new List<CelestialBody>();

            public static List<CelestialBody> GetNextUnreached(int count, Func<CelestialBody, bool> where = null) => new List<CelestialBody>();
        }

        public static class SystemUtilities
        {
            public static bool CoinFlip(System.Random random) => random.Next(2) == 0;

            public static int SuperSeed(global::Contracts.Contract contract) => contract?.MissionSeed ?? 0;
        }

        public static partial class VesselUtilities
        {
            public static bool VesselAtOrbit(Orbit orbit, double deviation, Vessel vessel) => false;

            public static string GetPartName(Part part) => part?.partInfo?.name ?? "";
        }
    }

    namespace Contracts.Parameters
    {
        /// <summary>A parameter for a specific orbit.</summary>
        public class SpecificOrbitParameter : global::Contracts.ContractParameter
        {
            public double deviationWindow;
            public ContractOrbitRenderer orbitRenderer;
            public CelestialBody TargetBody;

            public SpecificOrbitParameter()
            {
            }

            public SpecificOrbitParameter(Utilities.OrbitType type, double inclination, double eccentricity, double sma, double lan, double argumentOfPeriapsis,
                double meanAnomalyAtEpoch, double epoch, CelestialBody body, double deviationWindow)
            {
                this.deviationWindow = deviationWindow;
            }

            public void SetupRenderer()
            {
            }

            protected override void OnLoad(ConfigNode node)
            {
            }

            protected override void OnUpdate()
            {
            }
        }

        /// <summary>Plan 1626: a parameter for a fixed point over a body (SCANsat names the type; no such contract is offered here [H]).</summary>
        public class StationaryPointParameter : global::Contracts.ContractParameter
        {
            /// <summary>Plan 1627: its waypoint (SCANsat looks it up by reflection over the type's fields [H: which field it takes]).</summary>
            private Waypoint wp;

            public Waypoint PeriapsisWaypoint => wp;
        }

        /// <summary>Plan 1627: a survey contract's waypoint parameter (SCANsat reads its waypoint; none is offered here [H]).</summary>
        public class SurveyWaypointParameter : global::Contracts.ContractParameter
        {
            public Waypoint wp;

            // Plan 1628: SCANsat takes the third of this type's non-public instance fields (GetFields(NonPublic | Instance)[2], read from its method's IL
            // tokens [C]) as the flight band. Two private fields come first so the band is third in declaration order (the order the runtime lists them
            // in [P]); what the original's first two are is not known [H], so they hold nothing.
            private object _periapsisReserved0 = null;
            private object _periapsisReserved1 = null;

            /// <summary>Plan 1627: the survey's flight band (plan 1628: the third non-public field, where SCANsat reads it).</summary>
            private Utilities.FlightBand flightBand;

            /// <summary>Plan 1628 (not a loader literal): keeps the reserved fields referenced (no warning) and lets a test see the order.</summary>
            public bool PeriapsisReservedEmpty => _periapsisReserved0 is null && _periapsisReserved1 is null;

            public Utilities.FlightBand PeriapsisFlightBand => flightBand;
        }
    }

    namespace Contracts
    {
        /// <summary>Plan 1627: the survey, satellite and exploration contract types DLLs name (none is offered here [H]).</summary>
        public class SurveyContract : global::Contracts.Contract
        {
            public CelestialBody targetBody;
        }

        public class SatelliteContract : global::Contracts.Contract
        {
        }

        public class ExplorationContract : global::Contracts.Contract
        {
        }
    }
}
