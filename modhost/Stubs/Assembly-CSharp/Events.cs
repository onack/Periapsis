// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.ModHost.Native.Engine;

// Plan 1610 (ADR-020): the game's event bus and callback delegates a compiled mod binds to. Each event is a list of handlers; Fire calls
// them in the order they were added, and a handler's exception is logged and the rest still run [H] (the reference does not say).

/// <summary>A callback with no argument.</summary>
public delegate void Callback();

/// <summary>A callback with one argument.</summary>
public delegate void Callback<T>(T arg1);

/// <summary>A callback with two arguments.</summary>
public delegate void Callback<T, U>(T arg1, U arg2);

/// <summary>
/// Plan 1851: the stock helper a mod starts as a coroutine to run something after some frames (Kopernicus runs its scene patches three frames after
/// a scene loads). Yields null once per frame, then calls the callback.
/// </summary>
public static class CallbackUtil
{
    public static System.Collections.IEnumerator DelayedCallback(int frames, Callback callback)
    {
        for (int i = 0; i < frames; i++)
            yield return null;
        callback?.Invoke();
    }
}

/// <summary>
/// Plan 2343: every event made (a weak list), so a world's end can drop the handlers of the objects it destroyed. A world ends without sending its
/// objects OnDestroy (plan 2003), where a mod removes its handlers, so a handler of an ended world's module stayed on an event that lives on: a mod's own
/// static events (KAS's <c>KASAPI.KasEvents</c>, in the mod's load context, which is never unloaded) then kept that whole world, its bodies' biome maps
/// included (about 190 MB a world; KasFromDllTests grew past 9 GB). A handler whose target is a destroyed engine object is what that OnDestroy removes.
/// </summary>
public static class PeriapsisEventHandlers
{
    private static readonly List<WeakReference<Action>> Pruners = new List<WeakReference<Action>>();
    private static readonly object Gate = new object();

    internal static void Register(Action prune)
    {
        lock (Gate)
            Pruners.Add(new WeakReference<Action>(prune));
    }

    /// <summary>True when <paramref name="handler"/> belongs to a destroyed engine object.</summary>
    internal static bool OfDestroyed(Delegate handler) => handler.Target is UnityEngine.Object o && o.PeriapsisDestroyed;

    /// <summary>Drops, from every live event, the handlers of destroyed engine objects; returns how many. Called when a new world starts.</summary>
    public static int PruneDestroyed()
    {
        var pruners = new List<Action>();
        lock (Gate)
        {
            Pruners.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Pruners)
                if (w.TryGetTarget(out var p))
                    pruners.Add(p);
        }
        var before = Removed;
        foreach (var p in pruners)
            p();
        return Removed - before;
    }

    internal static int Removed;
}

/// <summary>An event with no data.</summary>
public class EventVoid
{
    public delegate void OnEvent();

    private readonly List<OnEvent> _handlers = new List<OnEvent>();
    private readonly Action _prune;

    public EventVoid(string eventName)
    {
        this.eventName = eventName;
        _prune = () => PeriapsisEventHandlers.Removed += _handlers.RemoveAll(PeriapsisEventHandlers.OfDestroyed);
        PeriapsisEventHandlers.Register(_prune);
    }

    public string eventName { get; }

    public void Add(OnEvent evt) => _handlers.Add(evt);

    public void Remove(OnEvent evt) => _handlers.Remove(evt);

    public int HandlerCount => _handlers.Count;

    public void Fire()
    {
        if (_handlers.Count == 0)
            return;
        // Plan 1968: one culture pass for the handlers (a guard per handler would change the culture twice each).
        using var culture = EngineRuntime.EnterModCulturePass();
        foreach (var h in _handlers.ToArray())
            EngineRuntime.Current.Guard(() => h());
    }
}

/// <summary>An event with one datum.</summary>
public class EventData<T>
{
    public delegate void OnEvent(T data);

    private readonly List<OnEvent> _handlers = new List<OnEvent>();

    private readonly Action _prune;

    public EventData(string eventName)
    {
        this.eventName = eventName;
        _prune = () => PeriapsisEventHandlers.Removed += _handlers.RemoveAll(PeriapsisEventHandlers.OfDestroyed); // plan 2343
        PeriapsisEventHandlers.Register(_prune);
    }

    public string eventName { get; }

    public void Add(OnEvent evt) => _handlers.Add(evt);

    public void Remove(OnEvent evt) => _handlers.Remove(evt);

    public int HandlerCount => _handlers.Count;

    public void Fire(T data)
    {
        if (_handlers.Count == 0)
            return;
        using var culture = EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the handlers
        foreach (var h in _handlers.ToArray())
            EngineRuntime.Current.Guard(() => h(data));
    }
}

/// <summary>An event with two data.</summary>
public class EventData<T, U>
{
    public delegate void OnEvent(T data0, U data1);

    private readonly List<OnEvent> _handlers = new List<OnEvent>();

    private readonly Action _prune;

    public EventData(string eventName)
    {
        this.eventName = eventName;
        _prune = () => PeriapsisEventHandlers.Removed += _handlers.RemoveAll(PeriapsisEventHandlers.OfDestroyed); // plan 2343
        PeriapsisEventHandlers.Register(_prune);
    }

    public string eventName { get; }

    public void Add(OnEvent evt) => _handlers.Add(evt);

    public void Remove(OnEvent evt) => _handlers.Remove(evt);

    public void Fire(T data0, U data1)
    {
        if (_handlers.Count == 0)
            return;
        using var culture = EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the handlers
        foreach (var h in _handlers.ToArray())
            EngineRuntime.Current.Guard(() => h(data0, data1));
    }
}

/// <summary>An event with three data.</summary>
public class EventData<T, U, V>
{
    public delegate void OnEvent(T data0, U data1, V data2);

    private readonly List<OnEvent> _handlers = new List<OnEvent>();

    private readonly Action _prune;

    public EventData(string eventName)
    {
        this.eventName = eventName;
        _prune = () => PeriapsisEventHandlers.Removed += _handlers.RemoveAll(PeriapsisEventHandlers.OfDestroyed); // plan 2343
        PeriapsisEventHandlers.Register(_prune);
    }

    public string eventName { get; }

    public void Add(OnEvent evt) => _handlers.Add(evt);

    public void Remove(OnEvent evt) => _handlers.Remove(evt);

    public void Fire(T data0, U data1, V data2)
    {
        if (_handlers.Count == 0)
            return;
        using var culture = EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the handlers
        foreach (var h in _handlers.ToArray())
            EngineRuntime.Current.Guard(() => h(data0, data1, data2));
    }
}

/// <summary>An event with four data.</summary>
public class EventData<T, U, V, W>
{
    public delegate void OnEvent(T data0, U data1, V data2, W data3);

    private readonly List<OnEvent> _handlers = new List<OnEvent>();

    private readonly Action _prune;

    public EventData(string eventName)
    {
        this.eventName = eventName;
        _prune = () => PeriapsisEventHandlers.Removed += _handlers.RemoveAll(PeriapsisEventHandlers.OfDestroyed); // plan 2343
        PeriapsisEventHandlers.Register(_prune);
    }

    public string eventName { get; }

    public void Add(OnEvent evt) => _handlers.Add(evt);

    public void Remove(OnEvent evt) => _handlers.Remove(evt);

    public void Fire(T data0, U data1, V data2, W data3)
    {
        if (_handlers.Count == 0)
            return;
        using var culture = EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the handlers
        foreach (var h in _handlers.ToArray())
            EngineRuntime.Current.Guard(() => h(data0, data1, data2, data3));
    }
}

/// <summary>What happened at a staging or a part's death.</summary>
public class EventReport
{
    public Part origin;
    public string msg = "";

    /// <summary>Plan 1634 (Contract Configurator): the event's kind.</summary>
    public FlightEvents eventType;

    public string sender = "";
    public string other = "";
    public int stage;
    public float param;

    public EventReport()
    {
    }

    /// <summary>Plan 1634 (Firespitter): a report as a part's failure makes it.</summary>
    public EventReport(FlightEvents type, Part eventCreator, string name = "", string otherName = "", int stageNumber = 0, string customMsg = "", float param = 0f)
    {
        eventType = type;
        origin = eventCreator;
        sender = name;
        other = otherName;
        stage = stageNumber;
        msg = customMsg;
        this.param = param;
    }
}

/// <summary>Plan 1865 (Kerbal Inventory System's container): a crew transfer between two parts, as the crew window names it.</summary>
public class CrewTransfer
{
    public class CrewTransferData
    {
        /// <summary>Whether the transfer may go ahead.</summary>
        public bool canTransfer;

        /// <summary>The part the crew would go to.</summary>
        public Part destPart;
    }
}

/// <summary>The game's events. Slice 1 fires <see cref="OnExperimentDeployed"/> only from mod code; nothing of ours fires the others yet.</summary>
public static partial class GameEvents
{
    /// <summary>Plan 1865 (KIS subscribes to it when its container window wakes): the editor's construction mode changes. Nothing fires it here [H].</summary>
    public static EventData<bool> OnEVAConstructionMode = new EventData<bool>("OnEVAConstructionMode");

    /// <summary>Plan 2365 (D): a part is bought in the career's tech tree (RealFuels' entry-cost initializer subscribes to it at its start). Nothing fires it here [H].</summary>
    public static EventData<AvailablePart> OnPartPurchased = new EventData<AvailablePart>("OnPartPurchased");

    /// <summary>Plan 2365 (D): a part upgrade is bought (RealFuels subscribes at the same start, and its tank module fires it). Nothing else fires it here [H].</summary>
    public static EventData<PartUpgradeHandler.Upgrade> OnPartUpgradePurchased = new EventData<PartUpgradeHandler.Upgrade>("OnPartUpgradePurchased");

    /// <summary>Plan 1865 (KIS's inventory module subscribes to it when it wakes): a crew transfer is selected. Nothing fires it here [H].</summary>
    public static EventData<CrewTransfer.CrewTransferData> onCrewTransferSelected = new EventData<CrewTransfer.CrewTransferData>("onCrewTransferSelected");

    /// <summary>Plan 1865 (Kerbal Inventory System's EVA pieces subscribe to it): a kerbal's helmet goes on or off. Nothing fires it here [H].</summary>
    public static EventData<KerbalEVA, bool, bool> OnHelmetChanged = new EventData<KerbalEVA, bool, bool>("OnHelmetChanged");

    public struct FromToAction<A, B>
    {
        public A from;
        public B to;

        public FromToAction(A from, B to)
        {
            this.from = from;
            this.to = to;
        }
    }

    public struct HostedFromToAction<A, B>
    {
        public A host;
        public B from;
        public B to;

        public HostedFromToAction(A host, B from, B to)
        {
            this.host = host;
            this.from = from;
            this.to = to;
        }
    }

    /// <summary>Plan 1615: the toolbar's ready/destroyed events (Near Future Electrical's addons subscribe). The layer has no toolbar, so they never fire.</summary>
    public static EventVoid onGUIApplicationLauncherReady = new EventVoid("onGUIApplicationLauncherReady");
    public static EventVoid onGUIApplicationLauncherDestroyed = new EventVoid("onGUIApplicationLauncherDestroyed");

    // Plan 1620: the events the load census found missing in two or more corpus DLLs. The scene ones and onVesselChange fire (NativeModuleProvider.EnterScene,
    // the active vessel changing); the rest are subscribable and never fire.
    public static EventData<Vessel> onVesselChange = new EventData<Vessel>("onVesselChange");
    public static EventData<GameScenes> onGameSceneLoadRequested = new EventData<GameScenes>("onGameSceneLoadRequested");
    public static EventData<GameScenes> onLevelWasLoaded = new EventData<GameScenes>("onLevelWasLoaded");
    public static EventData<GameScenes> onLevelWasLoadedGUIReady = new EventData<GameScenes>("onLevelWasLoadedGUIReady");
    public static EventData<GameScenes> onGUIApplicationLauncherUnreadifying = new EventData<GameScenes>("onGUIApplicationLauncherUnreadifying");
    public static EventData<Vessel> onVesselDestroy = new EventData<Vessel>("onVesselDestroy");
    public static EventData<Vessel> onVesselCrewWasModified = new EventData<Vessel>("onVesselCrewWasModified");
    public static EventData<Vessel> onVesselGoOnRails = new EventData<Vessel>("onVesselGoOnRails");
    public static EventData<Part> onEditorPartDeleted = new EventData<Part>("onEditorPartDeleted");

    // Plan 1633: B9PartSwitch and ReStock (modsigs). Not fired by the host yet [H: our editor has no variant switching through the layer].
    public static EventData<ConstructionEventType, Part> onEditorPartEvent = new EventData<ConstructionEventType, Part>("onEditorPartEvent");
    public static EventData<Part, PartVariant> onEditorVariantApplied = new EventData<Part, PartVariant>("onEditorVariantApplied");
    public static EventData<Part, PartVariant> onVariantApplied = new EventData<Part, PartVariant>("onVariantApplied");
    public static EventData<Part> onPartUndock = new EventData<Part>("onPartUndock");
    public static EventData<int> onStageActivate = new EventData<int>("onStageActivate");
    public static EventData<ShipConstruct> onEditorShipModified = new EventData<ShipConstruct>("onEditorShipModified");
    // Plan 1761: TweakScale's editor listeners (GameEventEditorListener, ToolbarSupport) subscribe to these two; a missing one threw on every editor start.
    public static EventVoid onEditorNewShipDialogDismiss = new EventVoid("onEditorNewShipDialogDismiss");
    public static EventData<Part> onEditorPartPlaced = new EventData<Part>("onEditorPartPlaced");
    public static EventVoid onEditorStarted = new EventVoid("onEditorStarted");
    public static EventVoid onEditorRestart = new EventVoid("onEditorRestart");
    public static EventVoid onEditorPodDeleted = new EventVoid("onEditorPodDeleted");
    public static EventVoid onHideUI = new EventVoid("onHideUI");
    public static EventVoid onShowUI = new EventVoid("onShowUI");
    public static EventVoid OnMapEntered = new EventVoid("OnMapEntered");
    public static EventVoid OnMapExited = new EventVoid("OnMapExited");

    public static EventVoid onGamePause = new EventVoid("onGamePause");
    public static EventVoid onGameUnpause = new EventVoid("onGameUnpause");
    public static EventData<Vessel> onVesselStandardModification = new EventData<Vessel>("onVesselStandardModification");
    public static EventData<Vessel> onVesselWasModified = new EventData<Vessel>("onVesselWasModified");
    public static EventData<Vessel> onVesselCreate = new EventData<Vessel>("onVesselCreate");
    public static EventData<Part> onPartDie = new EventData<Part>("onPartDie");
    public static EventData<EventReport> onStageSeparation = new EventData<EventReport>("onStageSeparation");
    public static EventData<ScienceData> OnExperimentDeployed = new EventData<ScienceData>("OnExperimentDeployed");
    public static EventData<FromToAction<Part, Part>> onPartCouple = new EventData<FromToAction<Part, Part>>("onPartCouple");
    public static EventData<HostedFromToAction<Vessel, CelestialBody>> onVesselSOIChanged = new EventData<HostedFromToAction<Vessel, CelestialBody>>("onVesselSOIChanged");
    public static EventData<HostedFromToAction<Vessel, Vessel.Situations>> onVesselSituationChange = new EventData<HostedFromToAction<Vessel, Vessel.Situations>>("onVesselSituationChange");
    public static EventData<CelestialBody, string> OnPQSCityLoaded = new EventData<CelestialBody, string>("OnPQSCityLoaded");
    public static EventData<CelestialBody, string> OnPQSCityUnloaded = new EventData<CelestialBody, string>("OnPQSCityUnloaded");
    public static EventData<float, ScienceSubject, ProtoVessel, bool> OnScienceRecieved = new EventData<float, ScienceSubject, ProtoVessel, bool>("OnScienceRecieved");

    /// <summary>Plan 1622: an action with a host and a target (modsigs: fields <c>host</c>, <c>target</c>, constructor (host, target)).</summary>
    public struct HostTargetAction<A, B>
    {
        public A host;
        public B target;

        public HostTargetAction(A host, B target)
        {
            this.host = host;
            this.target = target;
        }
    }

    // Plan 1622: the events the census ranked whose argument types are stood in for (names and shapes from modsigs). onEditorLoad and
    // onGUIEngineersReportReady fire when an editor scene starts (NativeModuleProvider.EnterScene; the craft is the editor's ship, the load type New [H]);
    // the rest are subscribable and wait for a caller.
    public static EventData<ShipConstruct, KSP.UI.Screens.CraftBrowserDialog.LoadType> onEditorLoad =
        new EventData<ShipConstruct, KSP.UI.Screens.CraftBrowserDialog.LoadType>("onEditorLoad");
    public static EventData<EditorScreen> onEditorScreenChange = new EventData<EditorScreen>("onEditorScreenChange");
    public static EventData<Part> onEditorPartPicked = new EventData<Part>("onEditorPartPicked");
    public static EventData<ShipConstruct> OnVesselRollout = new EventData<ShipConstruct>("OnVesselRollout");
    public static EventData<ShipConstruct> onAboutToSaveShip = new EventData<ShipConstruct>("onAboutToSaveShip");
    public static EventVoid onGUIEngineersReportReady = new EventVoid("onGUIEngineersReportReady");
    public static EventVoid onGUIEngineersReportDestroy = new EventVoid("onGUIEngineersReportDestroy");
    public static EventVoid onGUIMessageSystemReady = new EventVoid("onGUIMessageSystemReady");
    public static EventVoid onGUIRnDComplexSpawn = new EventVoid("onGUIRnDComplexSpawn");
    public static EventVoid onGUIRnDComplexDespawn = new EventVoid("onGUIRnDComplexDespawn");
    public static EventVoid onFlightReady = new EventVoid("onFlightReady");
    public static EventVoid onLanguageSwitched = new EventVoid("onLanguageSwitched");
    public static EventVoid OnGameSettingsApplied = new EventVoid("OnGameSettingsApplied");
    public static EventData<FromToAction<Part, Part>> onCrewBoardVessel = new EventData<FromToAction<Part, Part>>("onCrewBoardVessel");
    public static EventData<HostTargetAction<Part, Part>> onPartRemove = new EventData<HostTargetAction<Part, Part>>("onPartRemove");
    public static EventData<HostTargetAction<Part, Part>> onPartAttach = new EventData<HostTargetAction<Part, Part>>("onPartAttach");
    public static EventData<Part> onPartPack = new EventData<Part>("onPartPack");
    public static EventData<Part> onPartUnpack = new EventData<Part>("onPartUnpack");
    public static EventData<Part> onPartDeCouple = new EventData<Part>("onPartDeCouple");
    public static EventData<Part> onPartRepaired = new EventData<Part>("onPartRepaired");
    public static EventData<Part> onPartResourceListChange = new EventData<Part>("onPartResourceListChange");
    public static EventData<uint, uint> onVesselDocking = new EventData<uint, uint>("onVesselDocking");
    public static EventData<Vessel, Vessel> onVesselsUndocking = new EventData<Vessel, Vessel>("onVesselsUndocking");
    public static EventData<Vessel> onVesselLoaded = new EventData<Vessel>("onVesselLoaded");
    public static EventData<Vessel> onVesselWillDestroy = new EventData<Vessel>("onVesselWillDestroy");
    public static EventData<Vessel> OnVesselRecoveryRequested = new EventData<Vessel>("OnVesselRecoveryRequested");
    public static EventData<Vessel> onFlagPlant = new EventData<Vessel>("onFlagPlant");
    public static EventData<Vessel> onPhysicsEaseStop = new EventData<Vessel>("onPhysicsEaseStop");
    public static EventData<ProtoVessel, bool> onVesselRecovered = new EventData<ProtoVessel, bool>("onVesselRecovered");
    public static EventData<HostedFromToAction<Vessel, string>> onVesselRename = new EventData<HostedFromToAction<Vessel, string>>("onVesselRename");
    public static EventData<HostedFromToAction<ProtoCrewMember, Part>> onCrewTransferred = new EventData<HostedFromToAction<ProtoCrewMember, Part>>("onCrewTransferred");
    public static EventData<EventReport> onLaunch = new EventData<EventReport>("onLaunch");
    public static EventData<EventReport> onCollision = new EventData<EventReport>("onCollision");
    public static EventData<EventReport> onCrash = new EventData<EventReport>("onCrash");
    public static EventData<EventReport> onCrashSplashdown = new EventData<EventReport>("onCrashSplashdown");
    public static EventData<EventReport> onCrewKilled = new EventData<EventReport>("onCrewKilled");
    public static EventData<Vessel, CelestialBody> OnOrbitalSurveyCompleted = new EventData<Vessel, CelestialBody>("OnOrbitalSurveyCompleted");
    public static EventData<Game> onGameStateSaved = new EventData<Game>("onGameStateSaved");

    /// <summary>Plan 1646: the click-through blocker subscribes to these (nothing of ours fires them [H]).</summary>
    public static EventData<Game> onGameStateCreated = new EventData<Game>("onGameStateCreated");

    public static EventVoid onGameNewStart = new EventVoid("onGameNewStart");

    public static EventVoid OnGameSettingsWritten = new EventVoid("OnGameSettingsWritten");
    public static EventData<FromToAction<GameScenes, GameScenes>> onGameSceneSwitchRequested = new EventData<FromToAction<GameScenes, GameScenes>>("onGameSceneSwitchRequested");
    public static EventData<ProtoCrewMember, int> OnCrewmemberHired = new EventData<ProtoCrewMember, int>("OnCrewmemberHired");

    /// <summary>Plan 1611: contract events (a nested class, as DMagic.dll references <c>GameEvents/Contract</c>). Nothing of ours fires them.</summary>
    public static class Contract
    {
        public static EventData<global::Contracts.Contract, global::Contracts.ContractParameter> onParameterChange =
            new EventData<global::Contracts.Contract, global::Contracts.ContractParameter>("onParameterChange");

        // Plan 1622: the census's other contract events (Contract Configurator, SCANsat). Nothing of ours fires them.
        public static EventVoid onContractsLoaded = new EventVoid("onContractsLoaded");
        public static EventVoid onContractsListChanged = new EventVoid("onContractsListChanged");
        public static EventData<global::Contracts.Contract> onAccepted = new EventData<global::Contracts.Contract>("onAccepted");
        public static EventData<global::Contracts.Contract> onCancelled = new EventData<global::Contracts.Contract>("onCancelled");
        public static EventData<global::Contracts.Contract> onCompleted = new EventData<global::Contracts.Contract>("onCompleted");
        public static EventData<global::Contracts.Contract> onDeclined = new EventData<global::Contracts.Contract>("onDeclined");
        public static EventData<global::Contracts.Contract> onFailed = new EventData<global::Contracts.Contract>("onFailed");
        public static EventData<global::Contracts.Contract> onFinished = new EventData<global::Contracts.Contract>("onFinished");
        public static EventData<global::Contracts.Contract> onOffered = new EventData<global::Contracts.Contract>("onOffered");
    }
}
