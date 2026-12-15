// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Periapsis.ModHost.Native.Engine
{
    /// <summary>What a log line is.</summary>
    public enum LogKind
    {
        Info,
        Warning,
        Error,
        Exception,
    }

    /// <summary>
    /// Plan 2092 (not a loader literal): a behaviour whose own <c>FixedUpdate</c>, <c>Update</c> and <c>LateUpdate</c> do nothing while it is idle. The tick
    /// does not send those messages to it then (<see cref="EngineRuntime"/>'s phase loops). The gate holds only for the methods
    /// <see cref="PeriapsisFrameGateType"/> itself declares: a subclass that declares its own method of that name is sent it as any behaviour is.
    /// <see cref="PeriapsisFrameIdle"/> is read when the behaviour's turn in the loop comes, so a behaviour made active earlier in the same loop is sent
    /// the message; it must have no side effect and must be true only when the method would return without doing anything.
    /// </summary>
    public interface IPeriapsisFrameGate
    {
        Type PeriapsisFrameGateType { get; }

        bool PeriapsisFrameIdle { get; }
    }

    /// <summary>A component the runtime advances once per frame after the behaviours (an animation player).</summary>
    public interface IEngineTickable
    {
        void EngineTick(float deltaTime);
    }

    /// <summary>
    /// Plan 1610: the loop that drives the stand-in object model from our sim's tick (not a loader literal: no mod refers to it). One
    /// <see cref="Tick"/> is one physics tick and one frame: every behaviour not yet started gets <c>Start</c>, then <c>FixedUpdate</c>,
    /// then the coroutines waiting for the physics tick, then <c>Update</c>, the coroutines whose wait is over, the animation players, the
    /// scheduled invokes, and last the destructions queued this tick. Order from the script reference's "Order of execution for event
    /// functions"; one frame per physics tick is ours <c>[H]</c> (the engine runs frames and ticks at independent rates).
    /// An exception in a message is logged and the loop goes on (the engine's documented behaviour for a script exception).
    /// </summary>
    public sealed class EngineRuntime
    {
        private static EngineRuntime _current = new EngineRuntime();

        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly List<MonoBehaviour> _behaviours = new List<MonoBehaviour>();

        /// <summary>Plan 1948: the buffer the tick's loops read the behaviours from (<see cref="Tick"/>), empty while a tick is inside them.</summary>
        private MonoBehaviour[] _tickSnapshot = Array.Empty<MonoBehaviour>();
        private MonoBehaviour[] _guiSnapshot = Array.Empty<MonoBehaviour>(); // Plan 1960: the GUI pass's copy of the behaviours, kept between passes
        private readonly HashSet<MonoBehaviour> _started = new HashSet<MonoBehaviour>();

        /// <summary>Plan 2085: bumped whenever a behaviour joins or leaves <see cref="_behaviours"/>; a candidate list is valid for the version it was built at.</summary>
        private int _behavioursVersion;

        /// <summary>Plan 2085: the behaviours with a frame message, by kind (<see cref="CandidateFixedUpdate"/> and the others), in list order.</summary>
        private readonly MonoBehaviour[][] _candidates = new MonoBehaviour[4][];
        private readonly int[] _candidatesVersion = { -1, -1, -1, -1 };
        private const int CandidateFixedUpdate = 0, CandidateUpdate = 1, CandidateLateUpdate = 2, CandidateOnGUI = 3;
        private readonly List<Routine> _routines = new List<Routine>();
        private readonly List<Component> _tickables = new List<Component>();
        private readonly HashSet<Component> _tickableSet = new HashSet<Component>();
        private readonly List<(Object Target, float Due)> _destroy = new List<(Object, float)>();
        private readonly List<(MonoBehaviour Target, string Method, double Due)> _scheduled = new List<(MonoBehaviour, string, double)>();

        /// <summary>The runtime the stand-ins use. Replaced by <see cref="Reset"/>.</summary>
        public static EngineRuntime Current => _current;

        /// <summary>Plan 1815: the environment variable that turns on mods' Info lines in the head's log (its value <c>info</c>).</summary>
        public const string ModLogVariable = "PERIAPSIS_MOD_LOG";

        /// <summary>
        /// Plan 1815: whether a mod's Debug.Log lines (kind Info) reach the head's log, each prefixed with the name of the assembly that logged it. Set by
        /// <c>PERIAPSIS_MOD_LOG=info</c> or the head's <c>-mod-log info</c>; off by default, when those lines are only kept in <see cref="Log"/>.
        /// Warnings, errors and exceptions are not affected.
        /// </summary>
        public static bool ModInfoLines { get; set; } = IsInfoSetting(Environment.GetEnvironmentVariable(ModLogVariable));

        /// <summary>Plan 1815: the value <c>info</c> (any case, surrounding spaces ignored) turns the option on; anything else, or none, leaves it off.</summary>
        public static bool IsInfoSetting(string value) => string.Equals(value?.Trim(), "info", StringComparison.OrdinalIgnoreCase);

        /// <summary>Starts a fresh runtime (the old one's objects are dropped without messages) and returns it.</summary>
        public static EngineRuntime Reset()
        {
            _current?.EndWorld();
            _current = new EngineRuntime();
            return _current;
        }

        /// <summary>
        /// Plan 2003: the old world's objects are destroyed, as a scene's are when it is unloaded (no messages, as before). A stand-in's static that still
        /// holds one (the load screen's singleton, made by an earlier world's ModuleManager) then compares equal to null, so the new world makes its own
        /// and ModuleManager finds it in this world's objects; a fresh game process starts with none of them.
        /// </summary>
        private void EndWorld()
        {
            foreach (var go in _objects)
            {
                go.Destroyed = true;
                foreach (var c in go.Components)
                    c.Destroyed = true;
            }
            foreach (var b in _behaviours)
            {
                b.Destroyed = true;
                if (ReferenceEquals(b.PeriapsisStartedIn, this))
                    b.PeriapsisStartedIn = null;
            }
            foreach (var b in _started)
                if (ReferenceEquals(b.PeriapsisStartedIn, this))
                    b.PeriapsisStartedIn = null;
            GameObject.ActiveVersion++; // plan 2085: a destroyed transform ends a parent walk, so no kept activeInHierarchy holds
            GameObject.ComponentVersion++;
            Renderer.PeriapsisDropDestroyed(); // plan 2343: the registries of every renderer and camera made let go of the ended world's
            Camera.PeriapsisDropDestroyed();
            // Plan 2343: a mod's static (its own singleton, in the mod's load context, which is never unloaded) keeps a behaviour of the ended world.
            // Its start mark pointed at this runtime, and this runtime's lists held every object of that world: each test of a class that loads its
            // mod again kept a whole world (about 300 MB for KAS). The ended world's lists go, so a kept behaviour keeps only its own objects.
            _objects.Clear();
            _behaviours.Clear();
            _started.Clear();
            _behavioursVersion++;
            _tickSnapshot = Array.Empty<MonoBehaviour>();
            _guiSnapshot = Array.Empty<MonoBehaviour>();
            Array.Clear(_candidates, 0, _candidates.Length);
            Array.Clear(_candidateGates, 0, _candidateGates.Length);
            _routines.Clear();
            _tickables.Clear();
            _tickableSet.Clear();
            _destroy.Clear();
            _scheduled.Clear();
            _repeating.Clear();
            _asleep.Clear();
            _failing.Clear();
            _mutedInstances.Clear();
        }

        /// <summary>Plan 1879: the runtime keeps the process's recent first-chance exceptions, so a wrapper without an inner one can be logged with its cause.</summary>
        public EngineRuntime() => WrappedExceptions.Install();

        /// <summary>Every line logged, in order.</summary>
        public List<(LogKind Kind, string Text)> Log { get; } = new List<(LogKind, string)>();

        /// <summary>Called for every line logged, after it is stored.</summary>
        public Action<LogKind, string> LogSink { get; set; }

        /// <summary>Plan 1638: the exception of the line <see cref="LogSink"/> is being called for, or null.</summary>
        public Exception PeriapsisLastException { get; private set; }

        public float DeltaTime { get; private set; }

        public float FixedDeltaTime { get; set; } = 0.02f;

        public double Time { get; private set; }

        public int FrameCount { get; private set; }

        /// <summary>Every live object.</summary>
        public IReadOnlyList<GameObject> Objects => _objects;

        internal void Write(LogKind kind, object message)
        {
            if (message is Exception ex)
                PeriapsisExceptionListener?.Invoke(ex);
            // Plan 1781: every exception is counted per mod, method, type and throw site; after ExceptionLogLimit identical ones only the count grows.
            // Plan 1880: Debug.LogException (an Error line carrying the exception) is counted like a thrown one: the digest grouped it, the total did not.
            if ((kind == LogKind.Exception || kind == LogKind.Error) && message is Exception counted)
            {
                if (!CountAndLimit(CountKey(counted)))
                    return;
            }
            // Plan 1880: a mod that catches its own exception and logs the text with its trace (Debug.LogError of "... threw an exception in ...: <trace>")
            // bypassed the count, so ExceptionReport's total left out what the digest grouped (869 of them). It is counted and limited like a thrown one.
            else if (kind == LogKind.Error && message is string traced && IsCaughtTrace(traced))
            {
                if (!CountAndLimit(CaughtTraceKey(traced)))
                    return;
            }
            var text = message?.ToString() ?? "Null";
            // Plan 1879: a wrapper thrown without its inner exception (Kopernicus's "Failed to load Body") is logged with the exception it wraps.
            if (message is Exception thrown)
                text += WrappedExceptions.Describe(thrown);
            Log.Add((kind, text));
            PeriapsisLastException = message as Exception; // plan 1638: the sink may group by the exception's frames
            LogSink?.Invoke(kind, text);
            PeriapsisLastException = null;
        }

        internal void Register(GameObject go)
        {
            _objects.Add(go);
            GameObject.ComponentVersion++;
        }

        internal GameObject FindObject(string name)
        {
            foreach (var go in _objects)
                if (!go.Destroyed && go.name == name)
                    return go;
            return null;
        }

        /// <summary>
        /// A component joined a scene object. Plan 1622: a behaviour on an active object gets <c>Awake</c> then (when enabled) <c>OnEnable</c> at once; one on
        /// an inactive object waits until the object is activated (script reference: Awake and OnEnable run when the object becomes active).
        /// </summary>
        internal void Attached(Component c)
        {
            if (c is IEngineTickable && _tickableSet.Add(c))
                _tickables.Add(c);
            if (!(c is MonoBehaviour b))
                return;
            if (b.gameObject != null && !b.gameObject.activeInHierarchy)
            {
                _asleep.Add(b);
                return;
            }
            Wake(b);
        }

        private void Wake(MonoBehaviour b)
        {
            _asleep.Remove(b);
            _behaviours.Add(b);
            _behavioursVersion++;
            Send(b, "Awake");
            if (b.enabled && !b.Destroyed)
                Send(b, "OnEnable");
        }

        /// <summary>Plan 1622: an object was activated: behaviours under it that never woke wake now, the others get <c>OnEnable</c>.</summary>
        internal void Activated(GameObject go)
        {
            if (!go.activeInHierarchy)
                return;
            var list = new List<MonoBehaviour>();
            Collect(go.transform, list);
            foreach (var b in list)
            {
                if (b.Destroyed)
                    continue;
                if (_asleep.Contains(b))
                    Wake(b);
                else if (b.enabled && _behaviours.Contains(b))
                    Send(b, "OnEnable");
            }
        }

        private static void Collect(Transform t, List<MonoBehaviour> list)
        {
            if (!t.gameObject.activeSelf)
                return;
            foreach (var c in t.gameObject.Components)
                if (c is MonoBehaviour b)
                    list.Add(b);
            for (var i = 0; i < t.childCount; i++)
                Collect(t.GetChild(i), list);
        }

        private readonly HashSet<MonoBehaviour> _asleep = new HashSet<MonoBehaviour>();

        /// <summary>Plan 1781: identical exceptions (same mod, method, type and throw site) logged before the rest are only counted.</summary>
        public const int ExceptionLogLimit = 20;

        /// <summary>Plan 1781: a message that threw in this many consecutive frames is not called again for that behaviour.</summary>
        public const int MuteAfterFrames = 60;

        /// <summary>Plan 1781: exceptions counted per "mod | method | exception type | throw site" (logged or not).</summary>
        public Dictionary<string, int> ExceptionCounts { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Plan 1781: the keys of the methods muted so far (each reported once).</summary>
        public List<string> MutedMethods { get; } = new List<string>();

        private readonly Dictionary<(MonoBehaviour, string), (int Frame, int Frames)> _failing = new Dictionary<(MonoBehaviour, string), (int, int)>();
        // Plan 1786: muted per (behaviour type, message), not per instance. Parts of one type fail in step (the same frames), so a streak per instance
        // muted each part only after MuteAfterFrames calls of its own (TweakScale: 8 parts x 60 = 473 exceptions). The type is muted after
        // TypeMuteAfterFrames frames instead; a method failing that long in a row is not called for any part of the type this session.
        private readonly HashSet<(Type, string)> _muted = new HashSet<(Type, string)>();
        // Plan 1790: the instance is muted after TypeMuteAfterFrames frames in a row. The type is muted only when at least TypeMuteMinInstances of its
        // instances (or all of them) are muted, so one bad part no longer silences a mod module on every part of its type.
        private readonly HashSet<(MonoBehaviour, string)> _mutedInstances = new HashSet<(MonoBehaviour, string)>();

        /// <summary>Plan 1786: the frames in a row (for one instance) after which the message is muted for that behaviour (plan 1790: and its type once enough of its instances are muted).</summary>
        public const int TypeMuteAfterFrames = 10;

        /// <summary>Plan 1790: the muted instances of one type (for one message) at which the whole type is muted; all of the type's instances muted mutes it too.</summary>
        public const int TypeMuteMinInstances = 3;

        /// <summary>
        /// Plan 2092: <paramref name="slot"/> is the slot of (the target's type, <paramref name="name"/>). The two sets are asked only when they can hold the
        /// key: the type's set when some runtime muted that slot (<see cref="MessageCache.MessageSlot.MaybeMuted"/>), the instances' set when the behaviour
        /// has a muted message (<see cref="MonoBehaviour.PeriapsisMutedEntries"/>). One muted method anywhere used to cost every send of the session two
        /// set lookups with a string hashed in each (and a third for <see cref="_failing"/>): about 0.36 ms of each of the two tick loops with every mod on.
        /// </summary>
        private bool IsMuted(MonoBehaviour target, string name, MessageCache.MessageSlot slot) =>
            (slot.MaybeMuted && _muted.Contains((target.GetType(), name))) || (target.PeriapsisMutedEntries > 0 && _mutedInstances.Contains((target, name)));

        /// <summary>Plan 2092: ends a run of failures of (<paramref name="target"/>, <paramref name="name"/>); the table is asked only when the behaviour has an entry in some runtime's.</summary>
        private void EndFailures(MonoBehaviour target, string name)
        {
            if (target.PeriapsisFailingEntries > 0 && _failing.Remove((target, name)))
                target.PeriapsisFailingEntries--;
        }

        /// <summary>Plan 1781: the innermost frame of an exception's trace (its throw site), for grouping.</summary>
        private static string ThrowSite(Exception e)
        {
            var line = e.StackTrace?.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal));
            return line is null ? "?" : line.Trim();
        }

        /// <summary>
        /// Plan 1781: the count key of an exception: the mod (the assembly of the message's behaviour, "engine" outside a message), the message (or
        /// the guarded call), the exception type and its throw site.
        /// </summary>
        private static string CountKey(Exception e) =>
            (string.IsNullOrEmpty(PeriapsisPhaseMod) ? "engine" : PeriapsisPhaseMod) + " | " + (string.IsNullOrEmpty(PeriapsisPhase) ? "?" : PeriapsisPhase)
            + " | " + e.GetType().Name + " | " + ThrowSite(e);

        /// <summary>
        /// Plan 1880: counts one more of <paramref name="key"/> in <see cref="ExceptionCounts"/>; true while it is within <see cref="ExceptionLogLimit"/> (log it),
        /// false after (only counted). The notice at the limit is written once per key.
        /// </summary>
        private bool CountAndLimit(string key)
        {
            var n = ExceptionCounts.TryGetValue(key, out var c) ? c + 1 : 1;
            ExceptionCounts[key] = n;
            if (n <= ExceptionLogLimit)
                return true;
            if (n == ExceptionLogLimit + 1)
                Write(LogKind.Error, key + ": " + ExceptionLogLimit + " identical exceptions logged; the rest are counted, not logged");
            return false;
        }

        /// <summary>Plan 1880: a logged error text that carries a trace ("\n   at "), the way a mod's caught exception is logged.</summary>
        private static bool IsCaughtTrace(string text) => text.Contains("\n   at ", StringComparison.Ordinal);

        /// <summary>Plan 1880: the count key of a caught trace: "caught" and the text's first line (the mod's message and the exception's first line).</summary>
        private static string CaughtTraceKey(string text)
        {
            var nl = text.IndexOf('\n');
            return "caught | " + (nl < 0 ? text : text.Substring(0, nl)).Trim();
        }

        /// <summary>
        /// Plan 1781: a message's failure: after <see cref="MuteAfterFrames"/> frames in a row the message is muted for that behaviour, and reported once
        /// (the exception itself was logged or counted by <see cref="Write"/>).
        /// </summary>
        private void NoteFailure(Exception e, MonoBehaviour target, string name)
        {
            Write(LogKind.Exception, e);
            var key = CountKey(e);
            var frame = FrameCount;
            var failingBefore = _failing.TryGetValue((target, name), out var s);
            var state = failingBefore ? s : (Frame: -1, Frames: 0);
            if (state.Frame != frame)
                state = (frame, state.Frames + 1);
            _failing[(target, name)] = state;
            if (!failingBefore)
                target.PeriapsisFailingEntries++; // plan 2092: the behaviour says it has an entry (EndFailures)
            if (state.Frames < TypeMuteAfterFrames || !_mutedInstances.Add((target, name)))
                return;
            target.PeriapsisMutedEntries++; // plan 2092: the behaviour says it has a muted message (IsMuted)
            // Plan 1790: this instance is muted; the type too when TypeMuteMinInstances of its instances are muted, or all of them. Counted once per
            // muted instance (a rare event: the walk of the behaviours is paid per mute, not per call).
            var type = target.GetType();
            var mutedOfType = 0;
            foreach (var m in _mutedInstances)
                if (m.Item2 == name && m.Item1.GetType() == type)
                    mutedOfType++;
            var instancesOfType = 0;
            foreach (var b in _behaviours)
                if (b.GetType() == type)
                    instancesOfType++;
            if (mutedOfType >= TypeMuteMinInstances || mutedOfType >= instancesOfType)
            {
                _muted.Add((type, name));
                MessageCache.Slot(type, name).MaybeMuted = true; // plan 2092: before this the type's set is not asked for the slot (IsMuted)
                MutedMethods.Add(key);
                Write(LogKind.Error, "muted: " + type.FullName + "." + name + " threw in " + TypeMuteAfterFrames
                    + " consecutive frames on " + mutedOfType + " of " + instancesOfType + " instances of this type; the type is not called again for any part of it (" + key + "): " + e.GetType().Name + ": " + e.Message);
            }
            else
            {
                MutedMethods.Add(key + " (instance)");
                Write(LogKind.Error, "muted: " + type.FullName + "." + name + " threw in " + TypeMuteAfterFrames
                    + " consecutive frames on one instance; that instance is not called again (" + key + "): " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>
        /// Plan 1884: runs before a behaviour's <c>Start</c> is sent (the host sets it). The star's light shifter is attached to the star's own body here:
        /// the star's <c>Start</c> reads the light shifter under the body it was given, which is not the body the spawn attached it to.
        /// </summary>
        public static Action<MonoBehaviour> BeforeStart { get; set; }

        /// <summary>Sends message <paramref name="name"/> (no arguments) to <paramref name="target"/>; an exception is logged, not thrown. True when it was sent.</summary>
        public bool Send(MonoBehaviour target, string name)
        {
            // Plan 2008: during the load barrier a mod's message runs under the mod's task scheduler, so the tasks it starts are its own (tracked).
            if (PeriapsisSchedulerOf?.Invoke(target) is { } scheduler)
            {
                var sent = false;
                RunUnder(scheduler, () => sent = SendCore(target, name));
                return sent;
            }
            return SendCore(target, name);
        }

        /// <summary>Plan 2092: <see cref="Send(MonoBehaviour, string)"/> for a caller that holds the slot of (the target's type, <paramref name="name"/>) already (a tick's phase loop).</summary>
        private bool Send(MonoBehaviour target, string name, MessageCache.MessageSlot slot)
        {
            if (PeriapsisSchedulerOf?.Invoke(target) is { } scheduler)
            {
                var sent = false;
                RunUnder(scheduler, () => sent = SendCore(target, name, slot));
                return sent;
            }
            return SendCore(target, name, slot);
        }

        // Plan 1784: the method, the phase and the mod's name of (type, message) are made once; a string concatenation and an AssemblyName per call
        // were most of a frame's allocation with a thousand behaviours.
        private bool SendCore(MonoBehaviour target, string name) => SendCore(target, name, MessageCache.Slot(target.GetType(), name));

        private bool SendCore(MonoBehaviour target, string name, MessageCache.MessageSlot slot)
        {
            var m = slot.Method;
            if (m == null)
                return false;
            // Plan 1781: a method that threw in each of the last MuteAfterFrames frames is not called again for this behaviour.
            if (IsMuted(target, name, slot))
                return false;
            if (name == "Start")
                BeforeStart?.Invoke(target);
            var scopeStart = PeriapsisScopeSink is null ? 0 : ScopeMark();
            var culture = EnterModCulture();
            var outerPhase = PeriapsisPhase;
            var outerMod = PeriapsisPhaseMod;
            PeriapsisPhase = slot.Full;
            PeriapsisPhaseMod = slot.Mod;
            Watchdog.Enter(target, name);
            var threw = false;
            // Plan 1948: the delegate of the method, made once per (type, message); reflection only when the method has no delegate form.
            if (!slot.InvokerMade)
            {
                slot.Invoker = MessageCache.InvokerOf(m);
                slot.InvokerMade = true;
            }
            try
            {
                if (slot.Invoker is { } call)
                    call(target);
                else
                    m.Invoke(target, null);
            }
            catch (TargetInvocationException e)
            {
                threw = true;
                NoteFailure(e.InnerException ?? e, target, name);
            }
            catch (Exception e)
            {
                // A missing stand-in member surfaces here: the JIT throws when it first compiles the message's body.
                threw = true;
                NoteFailure(e, target, name);
            }
            finally
            {
                if (!threw)
                    EndFailures(target, name); // plan 1781: a call that returned ends a run of failures
                Watchdog.Leave();
                PeriapsisLastMessage = slot.Full;
                PeriapsisPhaseMod = outerMod;
                PeriapsisPhase = outerPhase; // plan 1659: after a nested message (an Awake inside a Start) its caller is named again
                System.Globalization.CultureInfo.CurrentCulture = culture;
                if (PeriapsisScopeSink is not null)
                {
                    AddScope(slot.ScopeKey, scopeStart);
                    // Plan 1954 (PERIAPSIS_PART_LAPS=1): the same message's time and allocation per behaviour type, nested inside the assembly's scope.
                    if (BehaviourScopesOn)
                        AddScope(slot.TypeScopeKey, scopeStart);
                }
            }
            return true;
        }

        /// <summary>Plan 1784 (diagnostics, set only while the frame profiler runs): the sink the per-mod scopes are reported to, per frame.</summary>
        public static Action<string, double> PeriapsisScopeSink;

        /// <summary>
        /// Plan 2076 (diagnostics): the sink of object and message counts (not times). A count is averaged per frame like a scope, but it is kept apart
        /// from the milliseconds: the earlier sink added the counts to the time of the frame (mod.gameobjects read 6000 ms a frame).
        /// </summary>
        public static Action<string, int> PeriapsisCountSink;

        /// <summary>Plan 1954: PERIAPSIS_PART_LAPS=1 adds a scope per behaviour type for each message (read once).</summary>
        private static readonly bool BehaviourScopesOn = Environment.GetEnvironmentVariable("PERIAPSIS_PART_LAPS") == "1";

        /// <summary>
        /// Plan 1952: the frame profiler's clock for the scopes, set with the sink by the modhost (which can see the profiler): a mark, and the time (ms) or
        /// the KiB allocated since a mark. Null means stopwatch milliseconds.
        /// </summary>
        public static Func<long> PeriapsisScopeMark;

        /// <summary>See <see cref="PeriapsisScopeMark"/>.</summary>
        public static Func<long, double> PeriapsisScopeSince;

        private static long ScopeMark() => PeriapsisScopeMark is { } mark ? mark() : System.Diagnostics.Stopwatch.GetTimestamp();

        private static double ScopeSince(long since) => PeriapsisScopeSince is { } elapsed
            ? elapsed(since)
            : (System.Diagnostics.Stopwatch.GetTimestamp() - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        private readonly Dictionary<string, double> _scopeMs = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>
        /// Plan 1944: a scope's time under its key ("mod &lt;assembly&gt; &lt;message&gt;", made once per message by <see cref="MessageCache.Slot"/>). Plan 1952: the
        /// frame profiler's own clock, so under <c>PERIAPSIS_FRAME_PROF=alloc</c> a scope is the KiB a message allocated (milliseconds otherwise).
        /// </summary>
        private void AddScope(string key, long start)
        {
            if (start == 0)
                return; // not on the profiler's thread: no mark was taken
            var value = ScopeSince(start);
            _scopeMs[key] = (_scopeMs.TryGetValue(key, out var old) ? old : 0) + value;
        }

        /// <summary>
        /// Plan 1954: a scope's start for a caller outside the engine (a part's module call, <c>World.ForModules</c>), on the profiler's clock; 0 when
        /// no sink is set. Pair it with <see cref="ScopeEnd"/>.
        /// </summary>
        public static long ScopeStart() => PeriapsisScopeSink is null ? 0 : ScopeMark();

        /// <summary>Plan 1954: ends a scope begun by <see cref="ScopeStart"/> under <paramref name="key"/> (a key built once, not per call).</summary>
        public void ScopeEnd(string key, long start)
        {
            if (PeriapsisScopeSink is not null)
                AddScope(key, start);
        }

        /// <summary>Plan 1784: reports the frame's per-mod message time and the object counts to <see cref="PeriapsisScopeSink"/>, then starts the next frame's.</summary>
        private void FlushScopes()
        {
            var sink = PeriapsisScopeSink;
            foreach (var kv in _scopeMs)
                sink(kv.Key, kv.Value);
            _scopeMs.Clear();
            var counts = PeriapsisCountSink;
            counts?.Invoke("mod.gameobjects", _objects.Count);
            counts?.Invoke("mod.behaviours", _behaviours.Count);
            counts?.Invoke("mod.routines", _routines.Count);
            counts?.Invoke("mod.destroy-queue", _destroy.Count);
            // Plan 2085: the hierarchy changes since the last flush (each one drops every kept activeInHierarchy and render part lookup).
            counts?.Invoke("mod.reparents", Transform.ParentVersion - _flushedParentVersion);
            counts?.Invoke("mod.active-changes", GameObject.ActiveVersion - _flushedActiveVersion);
            counts?.Invoke("mod.component-changes", GameObject.ComponentVersion - _flushedComponentVersion);
            _flushedParentVersion = Transform.ParentVersion;
            _flushedActiveVersion = GameObject.ActiveVersion;
            _flushedComponentVersion = GameObject.ComponentVersion;
        }

        private int _flushedParentVersion, _flushedActiveVersion, _flushedComponentVersion;

        /// <summary>
        /// Plan 1652 (a diagnostic, off unless <c>PERIAPSIS_MODHOST_WATCHDOG=&lt;seconds&gt;</c>): names the mod message a stuck frame is in. A flight
        /// with the aerodynamics mod's vessel module never finished a frame and no exception said where; a thread prints, once per call, any message
        /// that has run longer than the limit (behaviour type and message name) to the error stream.
        /// </summary>
        private static class Watchdog
        {
            private static readonly double LimitSeconds =
                double.TryParse(Environment.GetEnvironmentVariable("PERIAPSIS_MODHOST_WATCHDOG"), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 0;

            private static string _current;
            private static long _since;
            private static long _call;
            private static System.Threading.Thread _thread;

            public static void Enter(MonoBehaviour target, string name)
            {
                if (LimitSeconds <= 0)
                    return;
                _current = target.GetType().FullName + "." + name;
                _since = System.Diagnostics.Stopwatch.GetTimestamp();
                System.Threading.Interlocked.Increment(ref _call);
                if (_thread is null)
                {
                    _thread = new System.Threading.Thread(Watch) { IsBackground = true, Name = "modhost-watchdog" };
                    _thread.Start();
                }
            }

            public static void Leave()
            {
                if (LimitSeconds > 0)
                    _current = null;
            }

            private static void Watch()
            {
                long reported = -1;
                while (true)
                {
                    System.Threading.Thread.Sleep(1000);
                    var current = _current;
                    var call = System.Threading.Interlocked.Read(ref _call);
                    if (current is null || call == reported)
                        continue;
                    var seconds = (System.Diagnostics.Stopwatch.GetTimestamp() - _since) / (double)System.Diagnostics.Stopwatch.Frequency;
                    if (seconds > LimitSeconds)
                    {
                        Console.Error.WriteLine($"[modhost-watchdog] {current} has run {seconds:F0} s");
                        reported = call;
                    }
                }
            }
        }

        /// <summary>
        /// Plan 1615: mod code runs under the invariant culture and the caller's is restored after. The original's runtime parses and formats with
        /// the invariant culture [P] (a mod's <c>float.TryParse("0.4")</c> reads 0.4 there); on a machine with a comma decimal separator our own
        /// culture made DMagic's seismic base score 0.
        /// </summary>
        private static System.Globalization.CultureInfo EnterModCulture()
        {
            var previous = System.Globalization.CultureInfo.CurrentCulture;
            if (!ReferenceEquals(previous, System.Globalization.CultureInfo.InvariantCulture)) // plan 2092: inside a pass the thread already has it
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            return previous;
        }

        /// <summary>
        /// Plan 1968: the invariant culture for a pass of several calls (a host loop that guards each module, a game event's handlers, a UI pass). It is set
        /// on entry and the caller's culture restored on <see cref="ModCulturePass.Dispose"/>; when the thread is already invariant nothing is set. A struct, so
        /// no allocation. Each <see cref="Guard"/> in the pass then sets the value it already has.
        /// </summary>
        public readonly struct ModCulturePass : IDisposable
        {
            private readonly System.Globalization.CultureInfo _previous;

            internal ModCulturePass(System.Globalization.CultureInfo previous) => _previous = previous;

            public void Dispose()
            {
                if (_previous is not null)
                    System.Globalization.CultureInfo.CurrentCulture = _previous;
            }
        }

        /// <summary>See <see cref="ModCulturePass"/>.</summary>
        public static ModCulturePass EnterModCulturePass()
        {
            var previous = System.Globalization.CultureInfo.CurrentCulture;
            if (ReferenceEquals(previous, System.Globalization.CultureInfo.InvariantCulture))
                return default;
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            return new ModCulturePass(previous);
        }

        /// <summary>Runs <paramref name="action"/>, logging an exception instead of throwing it (what the engine does around a script call). True when it ran without one.</summary>
        public bool Guard(Action action)
        {
            // Plan 1968: a set of the invariant culture costs nothing on a thread already in it, and two changes cost an allocation on the launch thread (plan 1957).
            using var culture = EnterModCulturePass();
            return GuardWithoutCulture(action);
        }

        /// <summary>
        /// Plan 1964: <see cref="Guard"/> for a caller already in the mods' culture, which runs the same action each step for many modules (the save state's
        /// field walk): the same catch and log, without the culture change, which allocates in the runtime (the culture is an async-local).
        /// </summary>
        public bool GuardWithoutCulture(Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (TargetInvocationException e)
            {
                Write(LogKind.Exception, e.InnerException ?? e);
            }
            catch (Exception e)
            {
                Write(LogKind.Exception, e);
            }
            return false;
        }

        /// <summary>Plan 1634 (host only): every exception a guarded script call threw, as the exception (a test locates where a mod's call failed).</summary>
        public static Action<Exception> PeriapsisExceptionListener;

        private bool Live(MonoBehaviour b) => !b.Destroyed && b.enabled && b.gameObject != null && b.gameObject.activeInHierarchy;

        /// <summary>Plan 1944: the frame messages of a behaviour's type, found once per object (the type's table is under a lock, and each loop of a tick asked it).</summary>
        private static MessageCache.MessageFlags BehaviourFlags(MonoBehaviour b) => b.PeriapsisFlags ??= MessageCache.FlagsOf(b.GetType());

        /// <summary>
        /// Plan 2085: the behaviours of a pass's snapshot that have the frame message of <paramref name="kind"/>, in snapshot order. Built again only when a
        /// behaviour joined or left the list (<see cref="_behavioursVersion"/>); the same version means the same snapshot content, so the list is the one the
        /// pass would have filtered. The tick and the GUI pass walked every behaviour of the world each time (1,263 for the Kerbal X's modules, 358 for a
        /// small craft), so their cost grew with the part count while only a few behaviours send each message.
        /// </summary>
        private MonoBehaviour[] CandidatesOf(int kind, MonoBehaviour[] snapshot, int count)
        {
            if (_candidatesVersion[kind] == _behavioursVersion && _candidates[kind] is { } cached)
                return cached;
            var list = new List<MonoBehaviour>();
            for (var i = 0; i < count; i++)
            {
                var flags = BehaviourFlags(snapshot[i]);
                var has = kind switch
                {
                    CandidateFixedUpdate => flags.FixedUpdate,
                    CandidateUpdate => flags.Update,
                    CandidateLateUpdate => flags.LateUpdate,
                    _ => flags.OnGUI,
                };
                if (has)
                    list.Add(snapshot[i]);
            }
            var built = list.ToArray();
            // Plan 2092: the gate of each candidate whose message is the gate type's own method (a subclass with its own method of that name has none).
            var message = CandidateMessage[kind];
            var gates = new IPeriapsisFrameGate[built.Length];
            var slots = new MessageCache.MessageSlot[built.Length];
            for (var i = 0; i < built.Length; i++)
            {
                slots[i] = MessageCache.Slot(built[i].GetType(), message); // the slot a send would look up: one object per (type, message)
                if (built[i] is IPeriapsisFrameGate gate && slots[i].Method?.DeclaringType == gate.PeriapsisFrameGateType)
                    gates[i] = gate;
            }
            _candidateGates[kind] = gates;
            _candidateSlots[kind] = slots;
            _candidates[kind] = built;
            _candidatesVersion[kind] = _behavioursVersion;
            return built;
        }

        private static readonly string[] CandidateMessage = { "FixedUpdate", "Update", "LateUpdate", "OnGUI" };

        /// <summary>Plan 2092: the gates of <see cref="_candidates"/>, index for index (null where the candidate has none); made with the list.</summary>
        private readonly IPeriapsisFrameGate[][] _candidateGates = new IPeriapsisFrameGate[4][];

        /// <summary>Plan 2092: the message slot of each of <see cref="_candidates"/>, index for index; made with the list (a send looked it up by type and name).</summary>
        private readonly MessageCache.MessageSlot[][] _candidateSlots = new MessageCache.MessageSlot[4][];

        /// <summary>
        /// Plan 2092: whether this runtime sent <paramref name="b"/> its <c>Start</c> (<see cref="_started"/> holds it). The behaviour carries the runtime
        /// that started it, so the tick's loops read a field, not the set, for each behaviour in each phase (about 7,000 set lookups a tick with every mod
        /// on). The set is asked only when another runtime's mark is on the behaviour; a behaviour whose mark was cleared by another runtime's destroy is
        /// destroyed, and every reader here tests that too.
        /// </summary>
        private bool Started(MonoBehaviour b)
        {
            var by = b.PeriapsisStartedIn;
            return ReferenceEquals(by, this) || (by is not null && _started.Contains(b));
        }

        /// <summary>Plan 2092: adds <paramref name="b"/> to the started behaviours; true when it was not started (what <c>_started.Add</c> returned).</summary>
        private bool MarkStarted(MonoBehaviour b)
        {
            if (!_started.Add(b))
                return false;
            b.PeriapsisStartedIn = this;
            return true;
        }

        /// <summary>
        /// Plan 2092: one phase of a tick: <paramref name="message"/> to each started, live candidate, in list order. A candidate whose gate says idle is
        /// not sent the message: its method would return at once (a stand-in part that is not active calls no module), and the send around it (the slot
        /// lookup, the culture, the phase names, the profiler's scope) was most of the two loops with every mod on, where the part catalogue's 1,500
        /// prefab parts are live behaviours. What such a send left behind is kept: a run of failures of that message ends (plan 1781), unless it is muted.
        /// The diagnostic <see cref="PeriapsisLastMessage"/> does not name a skipped message.
        /// </summary>
        private void SendPhase(MonoBehaviour[] candidates, IPeriapsisFrameGate[] gates, MessageCache.MessageSlot[] slots, string message)
        {
            // The three arrays were made together (CandidatesOf) and taken together at the tick's start: a tick entered from inside a loop may make new ones.
            for (var i = 0; i < candidates.Length; i++)
            {
                var b = candidates[i];
                if (!Started(b))
                    continue;
                if (FrameGatesOn && gates[i] is { PeriapsisFrameIdle: true })
                {
                    if (b.PeriapsisFailingEntries > 0 && Live(b) && !IsMuted(b, message, slots[i]))
                        EndFailures(b, message);
                    PeriapsisGatedSends++;
                    continue;
                }
                if (!Live(b))
                    continue;
                // Plan 2365 (A1): an engine module's FixedUpdate applies its own thrust by Part.AddForce; that force is not the air's (Part.PeriapsisEngineForceScope).
                PeriapsisEngineForceScope.Active = message == "FixedUpdate" && PeriapsisEngineForceScope.IsEngineForceModule(b);
                try
                {
                    Send(b, message, slots[i]);
                }
                finally
                {
                    PeriapsisEngineForceScope.Active = false;
                }
            }
        }

        /// <summary>Plan 2092 (tests and comparison runs): false sends every candidate its message, as before the gates (<c>PERIAPSIS_MODHOST_FRAME_GATES=0</c>).</summary>
        public static bool FrameGatesOn { get; set; } = Environment.GetEnvironmentVariable("PERIAPSIS_MODHOST_FRAME_GATES") != "0";

        /// <summary>Plan 2092 (diagnostics): the messages not sent because the candidate's gate said idle, since the runtime was made.</summary>
        public long PeriapsisGatedSends { get; private set; }

        /// <summary>
        /// Plan 1617: sends <paramref name="message"/> to every live, started behaviour that has it, calling <paramref name="before"/> with each first (the GUI
        /// pass: OnGUI, script reference "OnGUI is called for rendering and handling GUI events").
        /// </summary>
        public void SendToAll(string message, Action<MonoBehaviour> before)
        {
            // Plan 1957: the invariant culture is set once for the pass (see Tick), not per message.
            using var culture = EnterModCulturePass();
            SendToAllUnderCulture(message, before);
        }

        private void SendToAllUnderCulture(string message, Action<MonoBehaviour> before)
        {
            // Plan 1932 (PERIAPSIS_MOD_LAPS=1): the time of the whole loop and of the before-callbacks, and the behaviours sent to (calls only).
            var traced = ModLaps;
            var tLoop = traced ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var tBefore = 0L;
            var sent = 0;
            // Plan 1960: the behaviours copied into the buffer kept for the pass (a ToArray of every behaviour was 23 KB a pass for 2,900 behaviours);
            // a pass entered from inside one of these sends takes its own buffer, as a tick does.
            var snapshotCount = _behaviours.Count;
            var snapshot = _guiSnapshot.Length >= snapshotCount ? _guiSnapshot : new MonoBehaviour[Math.Max(snapshotCount, 2 * _guiSnapshot.Length)];
            _behaviours.CopyTo(snapshot);
            _guiSnapshot = Array.Empty<MonoBehaviour>();
            var tAfterCopy = traced ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            // Plan 2085: the OnGUI pass walks the behaviours that have OnGUI (a cached list, in the same order), not every behaviour of the world.
            var isOnGui = message == "OnGUI";
            var sendTo = isOnGui ? CandidatesOf(CandidateOnGUI, snapshot, snapshotCount) : snapshot;
            var sendCount = isOnGui ? sendTo.Length : snapshotCount;
            for (var i = 0; i < sendCount; i++)
            {
                var b = sendTo[i];
                if (Started(b) && (isOnGui ? BehaviourFlags(b).OnGUI : MessageCache.Find(b.GetType(), message) != null) && Live(b))
                {
                    if (traced)
                    {
                        var t = System.Diagnostics.Stopwatch.GetTimestamp();
                        before?.Invoke(b);
                        tBefore += System.Diagnostics.Stopwatch.GetTimestamp() - t;
                        sent++;
                    }
                    else
                        before?.Invoke(b);
                    Send(b, message);
                }
            }
            _guiSnapshot = snapshot;
            if (traced)
            {
                var end = System.Diagnostics.Stopwatch.GetTimestamp();
                var f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                PeriapsisScopeSink?.Invoke("gui.send.copy", (tAfterCopy - tLoop) * f);
                PeriapsisScopeSink?.Invoke("gui.send.before", tBefore * f);
                PeriapsisScopeSink?.Invoke("gui.send.loop-total", (end - tLoop) * f);
                PeriapsisCountSink?.Invoke("gui.send.sent", sent);
                PeriapsisCountSink?.Invoke("gui.send.behaviours", _behaviours.Count);
            }
        }

        /// <summary>
        /// Plan 1629 (not a loader literal): the game's timing stages of a physics tick, run before (false) and after (true) the behaviours' FixedUpdate
        /// (set by the game stand-in's timing manager once a mod adds a callback).
        /// </summary>
        public static Action<bool> PeriapsisFixedStages;

        /// <summary>
        /// Plan 2008: the task scheduler of the mod a behaviour belongs to, set only while the load barrier runs (null otherwise). A message or a coroutine
        /// step of that behaviour then runs with <see cref="TaskScheduler.Current"/> set to it, so the tasks it starts are counted for that mod.
        /// </summary>
        public static Func<MonoBehaviour, TaskScheduler> PeriapsisSchedulerOf;

        /// <summary>
        /// Plan 2008: true holds a behaviour's coroutines this frame (set only while the load barrier runs): the owner's mod has tracked tasks outstanding,
        /// and a coroutine stepping then could read a collection the task is still writing. Update and the other messages still run.
        /// </summary>
        public static Func<MonoBehaviour, bool> PeriapsisHoldRoutine;

        /// <summary>
        /// Plan 2008: runs <paramref name="action"/> on this thread with <see cref="TaskScheduler.Current"/> equal to <paramref name="scheduler"/> (a task run
        /// inline under that scheduler), so tasks the action starts with the default options are queued to it. An exception is rethrown to the caller.
        /// </summary>
        public static void RunUnder(TaskScheduler scheduler, Action action)
        {
            var task = new Task(action);
            task.RunSynchronously(scheduler);
            task.GetAwaiter().GetResult();
        }

        /// <summary>Plan 2008: a coroutine's step, under its owner's scheduler while the load barrier runs.</summary>
        private bool StepBody(Routine r)
        {
            if (PeriapsisSchedulerOf?.Invoke(r.Owner) is not { } scheduler)
                return r.Body.MoveNext();
            var more = false;
            RunUnder(scheduler, () => more = r.Body.MoveNext());
            return more;
        }

        /// <summary>
        /// Plan 1636: sends Start to the given behaviours now (each once), without a frame. The planetary-system addons register their
        /// system-ready listener in Start, so the event must come after it; a whole tick there ran other scripts too early (plan 1635).
        /// </summary>
        public void StartNow(IEnumerable<MonoBehaviour> behaviours)
        {
            TakeMainThread();
            foreach (var b in new List<MonoBehaviour>(behaviours))
                if (b != null && Live(b) && MarkStarted(b))
                    Send(b, "Start");
        }

        /// <summary>
        /// Plan 1636: advances only the coroutines of the given owners by one frame (no Update, no other script). The loading screen's frames
        /// before the main menu: a planetary-system addon's loader runs there while the host has no scene of its own to tick.
        /// Returns whether any of their coroutines is still running.
        /// </summary>
        public bool AdvanceRoutinesOf(ICollection<MonoBehaviour> owners, float deltaTime)
        {
            TakeMainThread();
            StartIncoming();
            foreach (var r in _routines.ToArray())
            {
                if (r.Done || !owners.Contains(r.Owner) || r.Owner.Destroyed)
                    continue;
                if (r.Inner != null)
                {
                    if (!r.Inner.Done)
                        continue;
                    r.Inner = null;
                    Step(r);
                    continue;
                }
                r.WaitFixed = false;
                r.Wait -= deltaTime;
                if (r.Wait <= 1e-6f)
                    Step(r);
            }
            _routines.RemoveAll(r => r.Done || r.Owner.Destroyed);
            return _routines.Exists(r => owners.Contains(r.Owner));
        }

        /// <summary>Plan 1648: whether any live object still has a coroutine running (plan 2152: or has one waiting to be started by the main thread).</summary>
        public bool PeriapsisRoutinesPending => _routines.Exists(r => !r.Done && r.Owner != null && !r.Owner.Destroyed)
            || _incoming.Any(r => !r.Done && r.Owner != null && !r.Owner.Destroyed);

        /// <summary>
        /// Plan 2008: whether a coroutine of an owner <paramref name="owned"/> accepts is still running and runnable: a wait on a condition that is still
        /// false (<c>WaitUntil</c>/<c>WaitWhile</c>, which only a later scene can satisfy) does not count, so a mod's barrier does not wait for it.
        /// </summary>
        public bool PeriapsisRoutinesPendingOf(Func<MonoBehaviour, bool> owned) => _routines.Exists(r =>
            !r.Done && r.Owner != null && !r.Owner.Destroyed && owned(r.Owner) && !WaitingOnCondition(r))
            || _incoming.Any(r => !r.Done && r.Owner != null && !r.Owner.Destroyed && owned(r.Owner));

        private static bool WaitingOnCondition(Routine r)
        {
            try
            {
                return r.Body.Current is CustomYieldInstruction c && c.keepWaiting;
            }
            catch (Exception)
            {
                return false; // a condition that throws is not a wait a barrier should hold for
            }
        }

        /// <summary>
        /// Plan 1659 (diagnostics): the last script call, coroutine step or engine tick the loop began (a watchdog on another thread reads it to find a stall
        /// outside <see cref="Send"/>'s own watchdog).
        /// </summary>
        public static volatile string PeriapsisPhase = "";

        /// <summary>Plan 1781: the assembly (the mod) of the behaviour whose message is running, "" outside a message; keys the exception counts.</summary>
        public static volatile string PeriapsisPhaseMod = "";

        /// <summary>Plan 1659 (diagnostics): the last script message that returned.</summary>
        public static volatile string PeriapsisLastMessage = "";

        /// <summary>
        /// One physics tick and one frame of <paramref name="deltaTime"/> seconds. Plan 1957: the mod code of the tick runs under the invariant culture, set
        /// once here and restored after. Each message used to set and restore it (<see cref="Send"/>), and a change of the thread's culture allocates
        /// (<c>MessageCultureTests</c>): 211 KiB a frame in the Part messages of the 55-mod launch.
        /// </summary>
        public void Tick(float deltaTime)
        {
            // Plan 1968: the pass is entered by the caller too (NativeWorld.Tick, for the vessel steps before this); a nested pass sets nothing.
            using var culture = EnterModCulturePass();
            TakeMainThread();
            RunTick(deltaTime);
        }

        private void RunTick(float deltaTime)
        {
            DeltaTime = deltaTime;
            FixedDeltaTime = deltaTime;
            Time += deltaTime;
            FrameCount++;
            // Plan 1948: the behaviours as the four loops below read them, in a buffer kept between ticks (a new array of every behaviour each tick was
            // about 23 KB a tick). A tick entered from inside one of these loops takes its own buffer.
            var snapshotCount = _behaviours.Count;
            var snapshot = _tickSnapshot.Length >= snapshotCount ? _tickSnapshot : new MonoBehaviour[Math.Max(snapshotCount, 2 * _tickSnapshot.Length)];
            _behaviours.CopyTo(snapshot);
            _tickSnapshot = Array.Empty<MonoBehaviour>();
            // Plan 2085: the behaviours that have each phase's message, from this tick's snapshot (a Start in the first loop may add behaviours; the phases
            // of this tick still see the snapshot, as they did before the lists were cached).
            var fixedUpdates = CandidatesOf(CandidateFixedUpdate, snapshot, snapshotCount);
            var fixedGates = _candidateGates[CandidateFixedUpdate];
            var fixedSlots = _candidateSlots[CandidateFixedUpdate];
            var updates = CandidatesOf(CandidateUpdate, snapshot, snapshotCount);
            var updateGates = _candidateGates[CandidateUpdate];
            var updateSlots = _candidateSlots[CandidateUpdate];
            var lateUpdates = CandidatesOf(CandidateLateUpdate, snapshot, snapshotCount);
            var lateGates = _candidateGates[CandidateLateUpdate];
            var lateSlots = _candidateSlots[CandidateLateUpdate];
            // Plan 1927 (PERIAPSIS_MOD_LAPS=1, the frame profiler only): a lap per phase of the tick, so the time that is not a message's own (the phase loops,
            // the coroutines, the engine ticks) is named. A message's own time is already a per-mod scope (AddScope).
            var lap = ModLaps && PeriapsisScopeSink is not null ? ScopeMark() : 0;
            var gatedBefore = PeriapsisGatedSends;
            // Plan 1784: the activity test (activeInHierarchy walks the parents) only for a behaviour not yet started; the phase is a constant (it was a
            // concatenation per behaviour per frame). Plan 2092: set once, since a Start's send puts its caller's phase back when it returns.
            PeriapsisPhase = "start check";
            foreach (var b in snapshot.AsSpan(0, snapshotCount))
                if (!Started(b) && Live(b) && MarkStarted(b))
                    Send(b, "Start");
            ModLap("mod.phase.start-check", ref lap);
            PeriapsisPhase = "fixed stages";
            if (PeriapsisFixedStages is { } stages)
                Guard(() => stages(false));
            ModLap("mod.phase.fixed-stages-early", ref lap);
            SendPhase(fixedUpdates, fixedGates, fixedSlots, "FixedUpdate");
            ModLap("mod.phase.fixed-update-loop", ref lap);
            if (PeriapsisFixedStages is { } late)
                Guard(() => late(true));
            ModLap("mod.phase.fixed-stages-late", ref lap);
            PeriapsisPhase = "fixed coroutines";
            Advance(deltaTime, fixedPhase: true);
            ModLap("mod.phase.fixed-coroutines", ref lap);
            PeriapsisPhase = "update loop";
            SendPhase(updates, updateGates, updateSlots, "Update");
            ModLap("mod.phase.update-loop", ref lap);
            if (lap != 0)
            {
                // Plan 2092: how many behaviours each loop walks, and how many sends the gates saved this tick (counts, not times).
                PeriapsisCountSink?.Invoke("mod.count.snapshot", snapshotCount);
                PeriapsisCountSink?.Invoke("mod.count.fixed-updates", fixedUpdates.Length);
                PeriapsisCountSink?.Invoke("mod.count.updates", updates.Length);
                PeriapsisCountSink?.Invoke("mod.count.late-updates", lateUpdates.Length);
                PeriapsisCountSink?.Invoke("mod.count.gated-sends", (int)(PeriapsisGatedSends - gatedBefore));
            }
            PeriapsisPhase = "frame coroutines";
            Advance(deltaTime, fixedPhase: false);
            ModLap("mod.phase.frame-coroutines", ref lap);
            PeriapsisPhase = "late update loop";
            // Plan 1633: LateUpdate after every Update and the frame's coroutines (script reference, order of execution). Measured: SmokeScreen's emitter
            // manager steps its emitters only from LateUpdate (modsigs: its FixedUpdate and a private LateUpdate), and recorded 0 particles while it was not sent.
            SendPhase(lateUpdates, lateGates, lateSlots, "LateUpdate");
            ModLap("mod.phase.late-update-loop", ref lap);
            Array.Clear(snapshot, 0, snapshotCount); // Plan 1948: the buffer keeps no behaviour alive between ticks
            _tickSnapshot = snapshot;
            // Plan 1784: the components that are IEngineTickable, kept as they are attached (Attached); the scan of every object's components each frame was
            // the cost of the scene's whole object count (4,500 objects in the pad flight).
            _tickables.RemoveAll(c =>
            {
                if (!(c.Destroyed || c.Owner is null || c.Owner.Destroyed))
                    return false;
                _tickableSet.Remove(c);
                return true;
            });
            foreach (var c in _tickables.ToArray())
                if (c is IEngineTickable t && !c.Destroyed && c.Owner is { } owner && owner.activeInHierarchy && (!(c is Behaviour bh) || bh.enabled))
                {
                    PeriapsisPhase = "engine tick " + c.GetType().FullName;
                    var tickStart = lap != 0 ? ScopeMark() : 0;
                    Guard(() => t.EngineTick(deltaTime));
                    if (tickStart != 0)
                        AddScope(MessageCache.Slot(c.GetType(), "EngineTick").ScopeKey, tickStart);
                }
            ModLap("mod.phase.engine-tickables", ref lap);
            PeriapsisPhase = "scheduled";
            RunScheduled();
            ModLap("mod.phase.scheduled", ref lap);
            PeriapsisPhase = "destroy queue";
            RunDestroyQueue(deltaTime);
            ModLap("mod.phase.destroy-queue", ref lap);
            // Plan 2152: the coroutines other threads started run their first step here, on this (the main) thread, as a start from an Update would.
            PeriapsisPhase = "incoming coroutines";
            StartIncoming();
            PeriapsisPhase = "tick done";
            if (PeriapsisScopeSink is not null)
                FlushScopes();
        }

        /// <summary>Plan 1927: PERIAPSIS_MOD_LAPS=1 turns on the per-phase and per-mod laps of <see cref="Tick"/> (read once; the frame profiler must run too).</summary>
        private static readonly bool ModLaps = System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_LAPS") == "1";

        /// <summary>Plan 1927: adds the time since <paramref name="mark"/> to the scope <paramref name="key"/> and restarts it (a no-op when <paramref name="mark"/> is 0).</summary>
        private void ModLap(string key, ref long mark)
        {
            if (mark == 0)
                return;
            var value = ScopeSince(mark);
            _scopeMs[key] = (_scopeMs.TryGetValue(key, out var old) ? old : 0) + value;
            mark = ScopeMark();
        }

        // ---- coroutines -------------------------------------------------------------------------------------------------------

        private sealed class Routine
        {
            public MonoBehaviour Owner;
            public IEnumerator Body;
            public string Name;
            public float Wait;
            public bool WaitFixed;
            public Routine Inner;
            public bool Done;
            public Coroutine Handle;
        }

        /// <summary>
        /// Plan 2152: the managed thread that drives the engine (the last caller of <see cref="Tick"/>, <see cref="StartNow"/> or
        /// <see cref="AdvanceRoutinesOf"/>), -1 until one has run. It stands for the engine's single main thread: every coroutine step runs on it.
        /// </summary>
        private int _mainThreadId = -1;

        /// <summary>Plan 2152: coroutines started from a thread other than the main one; the main thread starts them (their first step too) at its next frame.</summary>
        private readonly System.Collections.Concurrent.ConcurrentQueue<Routine> _incoming = new System.Collections.Concurrent.ConcurrentQueue<Routine>();

        private void TakeMainThread() => System.Threading.Volatile.Write(ref _mainThreadId, System.Environment.CurrentManagedThreadId);

        /// <summary>
        /// Plan 2152: starts the coroutines other threads asked for. The engine has one main thread and a coroutine's steps run on it, in order, never
        /// beside the main thread's own work; a start from a pool thread used to run the first step on that pool thread (and add to the list of routines
        /// the main thread was walking), which could enumerate a collection the main thread was writing.
        /// </summary>
        private void StartIncoming()
        {
            while (_incoming.TryDequeue(out var r))
            {
                if (r.Done)
                    continue;
                _routines.Add(r);
                Step(r);
            }
        }

        internal Coroutine StartCoroutine(MonoBehaviour owner, IEnumerator body, string name)
        {
            var r = new Routine { Owner = owner, Body = body, Name = name, Handle = new Coroutine(body) };
            var main = System.Threading.Volatile.Read(ref _mainThreadId);
            if (main >= 0 && main != System.Environment.CurrentManagedThreadId)
            {
                _incoming.Enqueue(r);
                return r.Handle;
            }
            _routines.Add(r);
            // The script reference: a coroutine runs up to its first yield at once.
            Step(r);
            return r.Handle;
        }

        /// <summary>Plan 1635 (diagnostics): the coroutines not finished: their owner's type, the routine's type and what it last yielded.</summary>
        public IReadOnlyList<string> PeriapsisLiveRoutines()
        {
            var list = new List<string>();
            foreach (var r in _routines)
                if (!r.Done)
                    list.Add($"{r.Owner?.GetType().FullName} {r.Body.GetType().Name} yielded {(r.Body.Current?.GetType().Name ?? "null")}{(r.Inner != null ? " waiting on " + r.Inner.Body.GetType().Name : "")}");
            return list;
        }

        internal void StopCoroutines(MonoBehaviour owner, string name, IEnumerator body)
        {
            foreach (var r in _routines.Concat(_incoming))
                if (r.Owner == owner && (name == null && body == null || name != null && r.Name == name || body != null && ReferenceEquals(r.Body, body)))
                    r.Done = true;
        }

        private void Step(Routine r)
        {
            bool more;
            var culture = EnterModCulture();
            // Plan 1833: the phase is the caller's again after this step (it was left at this coroutine, so every later exception outside a
            // coroutine was counted and printed as one: "coroutine ... <DoRebuildMeshFlight>d__40" named a part's load, not the rebuild).
            var outerPhase = PeriapsisPhase;
            PeriapsisPhase = "coroutine " + r.Owner?.GetType().FullName + " " + r.Body.GetType().Name;
            try
            {
                more = StepBody(r);
            }
            catch (Exception e)
            {
                Write(LogKind.Exception, e);
                r.Done = true;
                return;
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = culture;
                PeriapsisPhase = outerPhase;
            }
            if (!more)
            {
                r.Done = true;
                return;
            }
            switch (r.Body.Current)
            {
                case WaitForSeconds w:
                    r.Wait = w.Seconds;
                    break;
                case WaitForFixedUpdate _:
                    r.WaitFixed = true;
                    break;
                case Coroutine c:
                    r.Inner = _routines.Find(x => ReferenceEquals(x.Handle, c));
                    break;
                case IEnumerator nested:
                    r.Inner = new Routine { Owner = r.Owner, Body = nested, Handle = new Coroutine(nested) };
                    _routines.Add(r.Inner);
                    Step(r.Inner);
                    break;
                default:
                    r.Wait = 0f; // null, a frame wait or an unknown instruction: resume next frame [H for the unknown ones]
                    break;
            }
        }

        private void Advance(float dt, bool fixedPhase)
        {
            foreach (var r in _routines.ToArray())
            {
                if (r.Done || r.Owner.Destroyed || r.Owner.gameObject == null || !r.Owner.gameObject.activeInHierarchy)
                    continue;
                if (PeriapsisHoldRoutine?.Invoke(r.Owner) == true)
                    continue; // plan 2008: the owner's mod has tracked tasks still running
                if (fixedPhase)
                {
                    if (r.WaitFixed)
                    {
                        r.WaitFixed = false;
                        Step(r);
                    }
                    continue;
                }
                if (r.WaitFixed)
                    continue;
                if (r.Inner != null)
                {
                    if (!r.Inner.Done)
                        continue;
                    r.Inner = null;
                    Step(r);
                    continue;
                }
                r.Wait -= dt;
                if (r.Wait <= 1e-6f)
                    Step(r);
            }
            _routines.RemoveAll(r => r.Done || r.Owner.Destroyed);
        }

        // ---- invoke and destroy --------------------------------------------------------------------------------------------------

        internal void Schedule(MonoBehaviour target, string method, float delay) => _scheduled.Add((target, method, Time + delay));

        /// <summary>Plan 1628: the repeating invokes (<c>InvokeRepeating</c>): target, method, next due time, period.</summary>
        private readonly List<(MonoBehaviour Target, string Method, double Due, double Rate)> _repeating = new List<(MonoBehaviour, string, double, double)>();

        internal void ScheduleRepeating(MonoBehaviour target, string method, float delay, float rate) =>
            _repeating.Add((target, method, Time + delay, Math.Max(rate, 1e-3)));

        internal void CancelScheduled(MonoBehaviour target, string method)
        {
            _scheduled.RemoveAll(s => s.Target == target && (method == null || s.Method == method));
            _repeating.RemoveAll(s => s.Target == target && (method == null || s.Method == method));
        }

        private void RunScheduled()
        {
            foreach (var s in _scheduled.ToArray())
                if (s.Due <= Time + 1e-9)
                {
                    _scheduled.Remove(s);
                    if (!s.Target.Destroyed)
                        Send(s.Target, s.Method);
                }
            // Plan 1628: a repeating invoke runs at most once a tick (several missed periods do not run in a burst [H]).
            for (var i = _repeating.Count - 1; i >= 0; i--)
            {
                var s = _repeating[i];
                if (s.Target.Destroyed)
                {
                    _repeating.RemoveAt(i);
                    continue;
                }
                if (s.Due > Time + 1e-9)
                    continue;
                _repeating[i] = (s.Target, s.Method, Math.Max(s.Due + s.Rate, Time), s.Rate);
                Send(s.Target, s.Method);
            }
        }

        /// <summary>Plan 2138 (harness diagnostic): the objects still waiting in the destroy queue, with the time left on each.</summary>
        public string PendingDestroy
        {
            get
            {
                var text = new System.Text.StringBuilder();
                foreach (var (target, due) in _destroy)
                {
                    if (text.Length > 0)
                        text.Append(", ");
                    text.Append(target is GameObject g ? g.name : target?.GetType().Name ?? "null").Append('@').Append(due.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
                return text.ToString();
            }
        }

        internal void QueueDestroy(Object target, float delay)
        {
            if (!(target is null))
                _destroy.Add((target, delay));
        }

        private void RunDestroyQueue(float dt)
        {
            var due = new List<Object>();
            for (var i = _destroy.Count - 1; i >= 0; i--)
            {
                var (target, left) = _destroy[i];
                left -= dt;
                if (left <= 1e-6f)
                {
                    due.Add(target);
                    _destroy.RemoveAt(i);
                }
                else
                    _destroy[i] = (target, left);
            }
            foreach (var o in due)
                DestroyNow(o);
        }

        /// <summary>
        /// Plan 2024: the game quits. Unity disables every enabled object at quit (<c>OnDisable</c>, not destroyed), which is where a mod saves its settings
        /// (Kerbal Changelog writes its seen versions in its main menu addon's <c>OnDisable</c>). The head calls this once, when its tree leaves.
        /// Plan 2056: Unity then destroys the same objects, so each one also gets <c>OnDestroy</c> (a mod's window keeps its state in that method: Kerbal
        /// Engineer's windows write their visibility and position in <c>OnDestroy</c>, so a window open at quit reopened on the next launch).
        /// </summary>
        public void DisableAll()
        {
            var snapshot = new List<MonoBehaviour>(_behaviours);
            // Plan 2163: Unity sends OnApplicationQuit to every object before it disables and destroys them. KSPTextureLoader sets its quitting flag there
            // and logs "TextureLoader was destroyed! This should never happen." from OnDestroy when the flag is not set (IL read with modil).
            // Plan 2279: a behaviour gets the quit messages once. A second call (the head's exit after a quit already ran) and a later DestroyNow
            // do not send them again: a second OnDestroy disposed FAR's renderer twice, and an OnApplicationQuit set FAR's MainThread's shutdown flag
            // for the rest of the process.
            foreach (var b in snapshot)
                if (!b.Destroyed && !b.PeriapsisQuitNotified && Started(b) && !_asleep.Contains(b))
                    Send(b, "OnApplicationQuit");
            foreach (var b in snapshot)
                if (!b.Destroyed && !b.PeriapsisQuitNotified && b.enabled && Started(b) && !_asleep.Contains(b))
                {
                    PeriapsisBeforeDisable?.Invoke(b);
                    Send(b, "OnDisable");
                }
            foreach (var b in snapshot)
                if (!b.Destroyed && !b.PeriapsisQuitNotified && Started(b) && !_asleep.Contains(b))
                {
                    Send(b, "OnDestroy");
                    b.PeriapsisQuitNotified = true;
                }
        }

        /// <summary>
        /// Plan 2024: runs before a behaviour's <c>OnDisable</c> is sent (the head sets it: it gives a mod's null toolbar-button field the host's own
        /// unlisted button, so the mod's OnDisable does not throw on it before it unsubscribes).
        /// </summary>
        public static Action<MonoBehaviour> PeriapsisBeforeDisable { get; set; }

        /// <summary>Destroys at once: a behaviour gets <c>OnDestroy</c> (only when it was awake, which here is always), a game object destroys its components and children.</summary>
        public void DestroyNow(Object target)
        {
            if (target is null || target.Destroyed)
                return;
            switch (target)
            {
                case GameObject go:
                    for (var i = go.transform.childCount - 1; i >= 0; i--)
                        DestroyNow(go.transform.GetChild(i).gameObject);
                    // Plan 1624: a destroyed object leaves its parent (script reference: a destroyed child is no longer among its parent's children).
                    go.transform?.SetParent(null);
                    foreach (var c in new List<Component>(go.Components))
                        DestroyNow(c);
                    go.Destroyed = true;
                    _objects.Remove(go);
                    GameObject.ComponentVersion++;
                    GameObject.ActiveVersion++; // plan 2085: the walk of a destroyed object's own activeInHierarchy changes (its transform is gone)
                    break;
                case MonoBehaviour b:
                    if (!_asleep.Remove(b) && !b.PeriapsisQuitNotified)
                    {
                        // Plan 2024: an enabled behaviour is disabled before it is destroyed (Unity's order). A mod's OnDisable unsubscribes its events
                        // and removes its toolbar button; without it the addon of an old scene stayed subscribed and added its button again.
                        if (Started(b) && b.enabled)
                        {
                            PeriapsisBeforeDisable?.Invoke(b);
                            Send(b, "OnDisable");
                        }
                        Send(b, "OnDestroy");
                    }
                    b.Destroyed = true;
                    _behaviours.Remove(b);
                    _behavioursVersion++;
                    _started.Remove(b);
                    if (ReferenceEquals(b.PeriapsisStartedIn, this))
                        b.PeriapsisStartedIn = null; // plan 2092: the mark follows the set
                    b.gameObject?.Detach(b);
                    break;
                case Component c:
                    c.Destroyed = true;
                    if (c is Transform)
                        GameObject.ActiveVersion++; // plan 2085: a parent walk below a destroyed transform stops there

                    c.gameObject?.Detach(c);
                    break;
                default:
                    target.Destroyed = true;
                    break;
            }
        }
    }

    /// <summary>Finds the method a message names: the most derived declaration with that name and no parameters, any access (script reference: messages are found by name).</summary>
    public static class MessageCache
    {
        // Plan 2085: the three tables are read without a lock (a concurrent dictionary's read takes none); the lock is taken only to make a missing entry,
        // so each entry is still made once. Every message sent to every behaviour reads Slot: its lock was 16 % of the main thread with the 55 mods on.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, string), MethodInfo> Cache = new();
        private static readonly object CacheGate = new();

        /// <summary>Plan 1941: which of the frame messages a type has, found once per type (<see cref="FlagsOf"/>).</summary>
        public sealed class MessageFlags
        {
            public bool FixedUpdate;
            public bool Update;
            public bool LateUpdate;
            public bool OnGUI;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, MessageFlags> Flags = new();
        private static readonly object FlagsGate = new();

        /// <summary>
        /// Plan 1941: the frame messages a type has, as <see cref="Find"/> says (the same method search, once per type). The tick asked the (type, name)
        /// cache with a string key for every behaviour in each of its loops, about 12,000 locked lookups a frame with 2,916 behaviours; this is one
        /// reference-keyed lookup per behaviour and loop, with no string hashed.
        /// </summary>
        public static MessageFlags FlagsOf(Type type)
        {
            if (Flags.TryGetValue(type, out var known))
                return known;
            lock (FlagsGate)
            {
                if (Flags.TryGetValue(type, out var f))
                    return f;
                f = new MessageFlags
                {
                    FixedUpdate = Find(type, "FixedUpdate") != null,
                    Update = Find(type, "Update") != null,
                    LateUpdate = Find(type, "LateUpdate") != null,
                    OnGUI = Find(type, "OnGUI") != null,
                };
                Flags[type] = f;
                return f;
            }
        }

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>Plan 1784: what a message call needs for one (type, name): the method (null when the type has none), the "type.name" phase, the assembly's name.</summary>
        public sealed class MessageSlot
        {
            public MethodInfo Method;
            public string Full;
            public string Mod;
            public string ScopeKey;

            /// <summary>Plan 1954: the per-type profiler key of this message ("behaviour &lt;type&gt; &lt;message&gt;"), made once with the slot.</summary>
            public string TypeScopeKey;

            /// <summary>Plan 1948: the method as a delegate (<see cref="MessageCache.InvokerOf"/>), made on the first send; null when it has none.</summary>
            public Action<MonoBehaviour> Invoker;
            public bool InvokerMade;

            /// <summary>
            /// Plan 2092: true once some runtime muted this (type, message) (<c>EngineRuntime.NoteFailure</c>); never cleared. While false no runtime's
            /// muted-types set holds the key, so a send does not ask it.
            /// </summary>
            public volatile bool MaybeMuted;
        }

        /// <summary>
        /// Plan 1948: a message's method as a delegate on the behaviour, so a send calls it without reflection. <c>MethodInfo.Invoke</c> allocates for every
        /// call (about 0.7 MB a frame with 2,900 behaviours and four messages each). Null when the method is static or takes arguments (the caller
        /// then uses <c>Invoke</c>, as before).
        /// </summary>
        public static Action<MonoBehaviour> InvokerOf(MethodInfo method)
        {
            if (method is null || method.IsStatic || method.GetParameters().Length != 0 || method.DeclaringType is null)
                return null;
            try
            {
                var open = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(method.DeclaringType), method);
                return (Action<MonoBehaviour>)typeof(MessageCache).GetMethod(nameof(Wrap), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(method.DeclaringType).Invoke(null, new object[] { open });
            }
            catch (Exception)
            {
                return null; // the method cannot be bound as a delegate: Invoke is used
            }
        }

        private static Action<MonoBehaviour> Wrap<T>(Action<T> call) where T : MonoBehaviour => b => call((T)b);

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, string), MessageSlot> Slots = new();
        private static readonly object SlotsGate = new();

        public static MessageSlot Slot(Type type, string name)
        {
            if (Slots.TryGetValue((type, name), out var known))
                return known;
            lock (SlotsGate)
            {
                if (Slots.TryGetValue((type, name), out var slot))
                    return slot;
                var mod = type.Assembly.GetName().Name ?? "";
                slot = new MessageSlot
                {
                    Method = Find(type, name),
                    Full = type.FullName + "." + name,
                    Mod = mod,
                    ScopeKey = "mod " + mod + " " + name, // Plan 1944: the profiler's key, made once (it was a concatenation per call while profiling)
                    TypeScopeKey = "behaviour " + type.FullName + " " + name, // Plan 1954: made once per slot, used only with PERIAPSIS_PART_LAPS=1
                };
                Slots[(type, name)] = slot;
                return slot;
            }
        }

        public static MethodInfo Find(Type type, string name)
        {
            if (Cache.TryGetValue((type, name), out var known))
                return known;
            lock (CacheGate)
            {
                if (Cache.TryGetValue((type, name), out var hit))
                    return hit;
                MethodInfo found = null;
                for (var t = type; t != null && found == null; t = t.BaseType)
                {
                    try
                    {
                        foreach (var m in t.GetMethods(Any))
                            if (m.Name == name && Arity(m) == 0)
                            {
                                found = m;
                                break;
                            }
                    }
                    catch (Exception)
                    {
                        // A type whose method list cannot load (a parameter type the stand-ins lack) has none we can send to.
                    }
                }
                Cache[(type, name)] = found;
                return found;
            }
        }

        private static int Arity(MethodInfo m)
        {
            try
            {
                return m.GetParameters().Length;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>Calls the coroutine method <paramref name="name"/> of <paramref name="target"/> with <paramref name="value"/> (or none) and returns its enumerator.</summary>
        internal static IEnumerator InvokeCoroutineMethod(MonoBehaviour target, string name, object value)
        {
            for (var t = target.GetType(); t != null; t = t.BaseType)
                foreach (var m in t.GetMethods(Any))
                {
                    if (m.Name != name || !typeof(IEnumerator).IsAssignableFrom(m.ReturnType))
                        continue;
                    var n = Arity(m);
                    if (n == 0)
                        return (IEnumerator)m.Invoke(target, null);
                    if (n == 1)
                        return (IEnumerator)m.Invoke(target, new[] { value });
                }
            EngineRuntime.Current.Write(LogKind.Error, "Coroutine '" + name + "' couldn't be started!");
            return null;
        }
    }
}
