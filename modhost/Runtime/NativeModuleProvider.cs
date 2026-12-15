// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.ModHost.Native.Game;
using EngineRuntime = Periapsis.ModHost.Native.Engine.EngineRuntime; // plan 2008: the load barrier's hooks
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using UnityEngine;
using DataNode = Periapsis.Data.Config.ConfigNode;
using StubNode = ConfigNode;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 1611: the native mod DLL layer as the session's external module provider (<see cref="ExternalModules.Provider"/>). It loads the plugin DLLs of the
/// named GameData folders once, keeps one stand-in world (the stand-ins' state is global, as the original's is), and for each part whose MODULE names a
/// DLL class builds a <see cref="NativePartHost"/>. The session's experiment module <c>k</c> maps to the DLL module that holds science
/// (<see cref="IScienceDataContainer"/>) with the same <c>experimentID</c>, in config order <c>[H]</c>.
/// </summary>
public sealed partial class NativeModuleProvider : IExternalModuleProvider, IExternalStagedStart
{
    /// <summary>Plan 1776: the craft node that keeps a stack node's position as the modules left it (<c>id</c>, <c>pos</c> = x,y,z), beside the MODULE and RESOURCE nodes.</summary>
    internal const string SavedAttachNodeName = "ATTACHNODE";

    /// <summary>
    /// Plan 1681: the sign that turns our surface command (control frame, <see cref="ExternalVesselState.SurfaceCommand"/>) into the stand-in vessel's
    /// <c>ctrlState</c> pitch, yaw and roll, per axis. Measured with the aerodynamics mod: a positive value of each must turn the plane the same way our
    /// surfaces do (<c>FerramAerospaceFromDllTests</c>). Settable for that measurement only.
    /// </summary>
    public static (double Pitch, double Yaw, double Roll) SurfaceSigns { get; set; } = (-1, -1, 1);

    /// <summary>The environment variable listing the GameData folders whose DLLs load (comma separated). Plan 1781: an override; by default the enabled mods (<see cref="ResolveFolders"/>).</summary>
    public const string FoldersVariable = "PERIAPSIS_MODHOST_NATIVE_MODS";

    /// <summary>
    /// Plan 1781: the GameData folders whose DLLs load, in order. <paramref name="enabledMods"/> is the mod set the player has enabled (the Mods menu, the
    /// saved set, <c>-mods</c>); <see cref="FoldersVariable"/>, when set and not empty, replaces that list (an override for a run, a comparison or a test).
    /// Folders are trimmed; an empty entry is dropped; the order is kept and a repeated folder is loaded once. A code library in the enabled set (for
    /// example <c>000_Harmony</c>) is in the list too, so the DLLs that depend on it resolve; it registers no module and no addon, so it runs nothing.
    /// </summary>
    public static IReadOnlyList<string> ResolveFolders(IEnumerable<string>? enabledMods, string? overrideList = null)
    {
        var source = overrideList is { Length: > 0 } ? overrideList.Split(',') : enabledMods ?? Array.Empty<string>();
        return source.Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>The override from <see cref="FoldersVariable"/> (null when unset or empty).</summary>
    public static string? FoldersOverride => Environment.GetEnvironmentVariable(FoldersVariable) is { Length: > 0 } v ? v : null;

    /// <summary>
    /// Plan 2008: the folders in load order (<see cref="Periapsis.Data.Content.ModLoadOrder"/>): the player's saved order (<see cref="Periapsis.Data.Content.ModSelection.SavedOrder"/>)
    /// and the default rules, with the dependencies the folders' DLLs reference. Used for a folder list the environment names.
    /// </summary>
    public static IReadOnlyList<string> OrderFolders(string? installRoot, IReadOnlyList<string> folders)
    {
        var gameData = string.IsNullOrEmpty(installRoot) ? "" : Path.Combine(installRoot, "GameData");
        var (dependsOn, names) = ModDependencies.Read(gameData, folders);
        return Periapsis.Data.Content.ModLoadOrder.Resolve(folders, Periapsis.Data.Content.ModSelection.SavedOrder, Periapsis.Data.Content.ModLoadOrderDefaults.Default, dependsOn, names);
    }

    private readonly string _gameData;
    private readonly string _pluginGameData; // plan 1642
    private readonly string[] _folders;
    private NativeModLoader? _loader;
    private NativeWorld? _world;

    /// <summary>
    /// Plan 1845: the install root the stock body data is read from at startup (the stand-in system prefab). Null: the install root given to the
    /// constructor (the game's install, always complete). A test over a copy that holds only GameData names the reference install here.
    /// </summary>
    public string? StockDataInstallRoot { get; set; }

    /// <summary>
    /// A provider over <paramref name="installRoot"/>'s GameData <paramref name="folders"/> (null: <see cref="FoldersVariable"/> or the default) and its
    /// content (parts, models, configs). Plan 1642: <paramref name="pluginRoot"/>, when given, is where the
    /// mods' DLLs are loaded from and what they see as the game's root (<c>KSPUtil.ApplicationRootPath</c>): mods write settings and logs beside
    /// themselves, so a test over the read-only corpus gives a copy of the mod folders here.
    /// </summary>
    public NativeModuleProvider(string installRoot, IEnumerable<string>? folders = null, string? pluginRoot = null)
    {
        NativeHostStartup.Begin(); // plan 2274: the tests and any other entry build a provider without the install call
        // Plan 1895: a first-chance exception's trace names the member its method's IL reads before the faulting offset (the census reads the tokens).
        Periapsis.ModHost.Native.WrappedExceptions.NearMember = NativeLoadCensus.MemberBefore;
        Periapsis.ModHost.Native.WrappedExceptions.Tokens = NativeLoadCensus.MembersUsedWithOffsets;
        // Plan 1884: a Kopernicus star's light shifter is attached under its own body before its Start (KopernicusStarLight.BeforeStart).
        Periapsis.ModHost.Native.Engine.EngineRuntime.BeforeStart = KopernicusStarLight.BeforeStart;
        _gameData = Path.Combine(installRoot, "GameData");
        // Plan 2190: the install's data folder, where a stand-in kerbal's figure is read from (EnsureKerbalFigure).
        KerbalFigureDataDirectory = Path.Combine(installRoot, "KSP_x64_Data");
        // Plan 1799: a part whose wheel is a mod's WheelCollider gets its wheel spec from this layer (the sim's wheel contact reads it).
        // Plan 2255: the hooks follow the provider in use (ExternalModules.Provider), not the last one constructed. They were this instance's methods, so
        // a provider built by a test (or dropped when a session ends) stayed the process's wheel source, and its log went on to a finished test.
        // The head sets ExternalModules.Provider right after it builds the provider, so the product sees the same provider either way.
        WheelPartData.ColliderWheelSource = definition => (ExternalModules.Provider as NativeModuleProvider)?.ColliderWheelOf(definition);
        // Plan 2240: the wheel data lap reads the candidates' models in parallel
        WheelPartData.ColliderWheelPrewarm = definitions => (ExternalModules.Provider as NativeModuleProvider)?.PrewarmColliderWheels(definitions);
        // Plan 1642: with a plugin root the mods' working folder is that root too (a mod writing a relative path writes into the copy, not the install).
        GameHooks.StockGameData = _gameData; // plan 1653: before any mod walks the database root
        // Plan 1781: no list given means the override, else no mods (the head passes the enabled set through InstallIfEnabled).
        _folders = (folders ?? ResolveFolders(null, FoldersOverride)).ToArray();
        // Plan 1912: the mods' root is the plugin root given, else the run's overlay when the install is the protected corpus (its folders copied in),
        // else the install. Nothing a mod writes reaches the corpus.
        // Plan 1999: ModsRootFor returns the last root it made (another provider's, a finished test's copy) when this call makes none, so that root is
        // taken only when it was made for this install (ModsRootOr); otherwise a provider without a plugin root read a stale copy's GameData (the
        // ModuleManager and TestMod loads after RasterPropMonitorTests found none).
        ModWriteOverlay.ModsRootFor(installRoot, pluginRoot, _folders);
        var modsRoot = ModWriteOverlay.ModsRootOr(installRoot);
        _installRoot = Path.GetFullPath(modsRoot ?? installRoot);
        _pluginGameData = modsRoot is null ? _gameData : Path.Combine(modsRoot, "GameData");
        // Plan 2011: the install is the game's root from the moment the provider exists, not only when its first world is made. A mod's static
        // initialiser or addon can run before that (the loader's first use): KSPe's Path.Origin reads the game assembly's location, which the stand-in
        // takes from GameHooks.InstallRoot. Unset, that location was the host's own folder, the walk up found no GameData (its "Show Stopper") and
        // Origin, cached for the process, failed the Hierarchy type initialiser of every KSPe scope. The same value EnsureWorld sets (a world may refine it).
        GameHooks.InstallRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(_gameData)) + Path.DirectorySeparatorChar;
        _rootLogModsRoot = modsRoot ?? "the install";
    }

    /// <summary>
    /// Plan 2011: the install and the root the mods see, logged once when the first mod is asked for, with PERIAPSIS_MOD_LOG=info (the game
    /// assembly's location is read then, not here: a copy under the run's overlay is made on first read).
    /// </summary>
    private string? _rootLogModsRoot;

    private readonly string _installRoot;
    /// <summary>
    /// Plan 1646: while the layer calls into the mods (a scene start, a scene or flight step, a GUI pass) the working folder is the install root, as it
    /// is for the original [P: the toolbar wrapper reads <c>GameData/001_ToolbarControl/PluginData/Intro.txt</c> by that relative path]; the previous
    /// folder is restored after, so the head's own relative paths are not changed. Main thread only.
    /// </summary>
    private readonly struct InstallFolderScope : IDisposable
    {
        private readonly string? _previous;

        /// <summary>
        /// Plan 1789: the scopes open now. A nested scope changes nothing (the outer one holds the install folder), so an entry that calls another entry
        /// pays no second folder change. Main thread only, as the scope itself.
        /// </summary>
        private static int _depth;

        /// <summary>
        /// Plan 2085: the last root found to exist. The existence test is a file-system query (7 % of the main thread in a modded flight, where the head
        /// enters a scope several times a frame), and a provider's root does not change; a root removed later fails the folder change, which is caught.
        /// </summary>
        private static string? _rootSeen;

        public InstallFolderScope(string root)
        {
            _previous = null;
            if (_depth++ > 0)
                return;
            try
            {
                var current = Directory.GetCurrentDirectory();
                if (!string.Equals(current, root, StringComparison.OrdinalIgnoreCase) && RootExists(root))
                {
                    Directory.SetCurrentDirectory(root);
                    _previous = current;
                }
            }
            catch (IOException)
            {
            }
        }

        private static bool RootExists(string root)
        {
            if (ReferenceEquals(root, _rootSeen) || string.Equals(root, _rootSeen, StringComparison.Ordinal))
                return true;
            if (!Directory.Exists(root))
                return false;
            _rootSeen = root;
            return true;
        }

        public void Dispose()
        {
            _depth--;
            if (_previous is null)
                return;
            try
            {
                Directory.SetCurrentDirectory(_previous);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Sets <see cref="ExternalModules.Provider"/> to a new provider over <paramref name="installRoot"/> when the layer is on (<see cref="NativeModules.Enabled"/>);
    /// otherwise leaves it alone. Returns the provider, or null. Plan 1673: <c>PERIAPSIS_MODHOST_NATIVE_AERO=1</c> also turns on
    /// <see cref="ExternalModules.ReplaceAerodynamics"/> (a hosted aerodynamics mod flies the controlled vessel; on by default, plan 1818: <c>PERIAPSIS_MODHOST_NATIVE_AERO=0</c> turns it off).
    /// </summary>
    public static NativeModuleProvider? InstallIfEnabled(string? installRoot, IEnumerable<string>? enabledMods = null)
    {
        NativeHostStartup.Begin(); // plan 2274: before any mod's type initialiser can ask for a code page
        Bodies.NativeBodySources.InstallIfEnabled(enabledMods); // plan 1730: planet packs and overlays, before the body catalogue is read
        if (!NativeModules.Enabled || string.IsNullOrEmpty(installRoot))
            return null;
        // Plan 1781: the enabled mods' DLLs; with none enabled (and no override) nothing is installed and the flight is the stock one.
        var folders = ResolveFolders(enabledMods, FoldersOverride);
        if (folders.Count == 0)
            return null;
        // Plan 2008: the head passes the loaded set in its load order; a list named by PERIAPSIS_MODHOST_NATIVE_MODS is arranged by the same resolver
        // (its own order is not the load order any more).
        if (FoldersOverride is not null)
            folders = OrderFolders(installRoot, folders);
        var provider = new NativeModuleProvider(installRoot, folders);
        ExternalModules.Provider = provider;
        // Plan 2230: the stock bodies' colour maps are decoded on workers now, while the loading screen's bootstrap runs, not on the main thread at the mod start.
        ScaledSpaceTextures.WarmStockMaps(installRoot);
        // Plan 1818: on by default while the layer runs (a hosted mod's aerodynamics replace ours wherever the mod applies part forces; a step with none
        // keeps ours, so a mod set with no aerodynamics mod flies as before). PERIAPSIS_MODHOST_NATIVE_AERO=0 turns it off.
        ExternalModules.ReplaceAerodynamics = Environment.GetEnvironmentVariable("PERIAPSIS_MODHOST_NATIVE_AERO") != "0";
        return provider;
    }

    /// <summary>The loader (null until the first part was asked for).</summary>
    public NativeModLoader? Loader => _loader;

    /// <summary>The stand-in world (null until the first part was made).</summary>
    public NativeWorld? World => _world;

    /// <summary>
    /// Plan 1615 (a test and comparison seam): stock MODULE names that run as the layer's own stand-in class of that name (<c>ModuleResourceConverter</c>),
    /// as if a DLL supplied them, so a stand-in base class can be measured against our native port on a stock part. Empty by default.
    /// </summary>
    public ISet<string> StandInStockModules { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The class that runs MODULE <paramref name="name"/>: a loaded DLL's, else a stand-in named in <see cref="StandInStockModules"/>, else null.</summary>
    private Type? ResolveModule(string name)
    {
        if (LoadedLoader().Resolve(name, force: true) is { } t)
            return t;
        return StandInStockModules.Contains(name) && typeof(PartModule).Assembly.GetType(name) is { } s && typeof(PartModule).IsAssignableFrom(s) ? s : null;
    }

    /// <summary>
    /// Plan 1781: the loader of the enabled mods, loaded on first use. A load that throws, or a DLL that did not load, is logged through <see cref="Log"/>
    /// (kind "Error") and the rest of the mods still run: a broken mod never stops the flight or the menu. The failures stay in
    /// <see cref="NativeModLoader.Failures"/> for the harness report.
    /// </summary>
    private NativeModLoader LoadedLoader()
    {
        if (_rootLogModsRoot is { } modsSeen)
        {
            _rootLogModsRoot = null;
            if (Periapsis.ModHost.Native.Engine.EngineRuntime.ModInfoLines)
                Log?.Invoke("Info", "native host roots: install " + GameHooks.InstallRoot + ", mods see " + modsSeen
                    + ", game assembly " + StandInAssemblyLocation.Location(typeof(KSPUtil).Assembly));
        }
        // Plan 2238: the load is made once, by whichever thread asks first or by the warm-up the head started (StartLoaderWarmUp); the field is set here only.
        lock (_loaderGate)
        {
            if (_loader is not null)
                return _loader;
            try
            {
                _loader = _loaderWarmUp is { } warm ? warm.GetAwaiter().GetResult() : NativeModLoader.Load(_pluginGameData, _folders);
            }
            catch (Exception e)
            {
                Log?.Invoke("Error", "the mods did not load, the rest of the game runs without them: " + e.GetType().Name + ": " + e.Message);
                // Plan 2363 C: kept for the boot report and tests. Set once; the load is not retried (the original does not retry either).
                LoaderFailure = e.GetType().Name + ": " + e.Message;
                _loader = new NativeModLoader();
            }
            // Plan 2258: the mods' methods are compiled on a worker now, so the scene start does not wait for the JIT.
            ModMethodWarmUp.Start(_loader.Assemblies);
            foreach (var failure in _loader.Failures)
                // A DLL held back on purpose ("not loaded: ...": a dependency that is not installed, a duplicate assembly name, a name the host answers) is
                // what the original's loader does too: info. Anything else is a real failure.
                Log?.Invoke(failure.Reason.StartsWith("not loaded:", StringComparison.Ordinal) ? "Info" : "Error",
                    failure.Assembly + (failure.Type.Length > 0 ? " " + failure.Type : "") + ": " + failure.Reason);
            return _loader;
        }
    }

    private readonly object _loaderGate = new();
    private System.Threading.Tasks.Task<NativeModLoader>? _loaderWarmUp;

    /// <summary>
    /// Plan 2363 C: the loader's failure, when <see cref="LoadedLoader"/> could not load the enabled mods and kept an empty loader instead (the
    /// message of the exception); null when the load succeeded or has not run. The boot log carries the same text as an Error line.
    /// </summary>
    public string? LoaderFailure { get; private set; }

    /// <summary>Plan 2363 C: a test's seam, the load the first <see cref="LoadedLoader"/> takes in place of <see cref="NativeModLoader.Load"/>.</summary>
    internal void UseLoaderLoadForTest(System.Threading.Tasks.Task<NativeModLoader> load)
    {
        lock (_loaderGate)
            _loaderWarmUp = load;
    }

    /// <summary>
    /// Plan 2238: starts the load of the enabled mods' DLLs on a worker, so that a session's first query of a mod's part module (the bootstrap's wheel data,
    /// 4.5 to 6.4 s in a modded resume) finds it made while the rest of the bootstrap (the planet pack's maps, 7 to 11 s) runs. The loader field is not set
    /// here: <see cref="LoadedLoader"/> takes the result the first time anything asks for the loader, as it does without the warm-up.
    /// </summary>
    public void StartLoaderWarmUp()
    {
        lock (_loaderGate)
        {
            if (_loader is null && _loaderWarmUp is null)
                _loaderWarmUp = System.Threading.Tasks.Task.Run(() => NativeModLoader.Load(_pluginGameData, _folders));
        }
    }

    /// <summary>
    /// Plan 1622: stock modules built beside a part's DLL modules as companions (a DLL engine controller reads and tunes the part's engine): run as
    /// stand-ins, never supplied, so our own engine keeps burning (the stand-in mirrors it and draws nothing).
    /// </summary>
    // Plan 1653: the decouplers too (a mod's staging simulation finds where the craft splits by them; they read their config fields only).
    internal static readonly HashSet<string> Companions = new(StringComparer.Ordinal)
    {
        "ModuleEngines", "ModuleEnginesFX", "MultiModeEngine", "ModuleRCS", "ModuleRCSFX", "ModuleDecouple", "ModuleAnchoredDecoupler",
        // Plan 1680: a reaction wheel's torque (its config fields), which an autopilot's attitude controller sums for its gains (a vessel without any
        // gave it zero torque and its controller a NaN).
        "ModuleReactionWheel",
        // Plan 1683: an engine's gimbal (its potential torque from the engine's thrust and its lever), which the same controller sums.
        "ModuleGimbal",
        // Plan 1686: launch clamps and parachutes, which an autopilot's autostage reads to hold the clamps until full thrust and not to fire the chutes.
        "LaunchClamp", "ModuleParachute",
        // Plan 1838: a fairing's procedural module, which a mod's material pass finds on the part (ReStock's "No fairing module found on part!": the
        // stock fairing's module was never built beside the DLL modules). Its panels are the stand-in's own (none are built) and its deploy is an event.
        "ModuleProceduralFairing",
        // A procedural fairing side reads its petal animation module (its Toggle event and deployPercent field) when it starts; without it the side's
        // start ended in a null reference and the base's reshape could not move the side. Nothing animates through the stand-in.
        "ModuleAnimateGeneric",
        // Kerbalism follow-up: an antenna's transmitter (its type, packet size, interval and cost: config fields), which the life-support mod sums for a
        // vessel's data rate. Without it a craft had no transmitter, a rate of 0 and sent nothing home.
        "ModuleDataTransmitter",
    };

    private Type? ResolveWithCompanions(string name) =>
        ResolveModule(name) ?? (Companions.Contains(name) ? typeof(PartModule).Assembly.GetType(name) : null);

    /// <summary>Called for each message the stand-in engine logs (exceptions included), or null.</summary>
    public Action<string, string>? Log { get; set; }

    /// <summary>
    /// Plan 1815: the mod log option (<c>PERIAPSIS_MOD_LOG=info</c>, or the head's <c>-mod-log info</c>). On, a mod's Info lines reach <see cref="Log"/>
    /// prefixed with the name of the assembly that logged them; warnings, errors and exceptions are unchanged. Read by the head's sink, which prints them.
    /// </summary>
    public static bool ModInfoLines
    {
        get => Periapsis.ModHost.Native.Engine.EngineRuntime.ModInfoLines;
        set => Periapsis.ModHost.Native.Engine.EngineRuntime.ModInfoLines = value;
    }

    /// <summary>
    /// Plan 1912: where this run's mod overlay goes (a head names a folder beside its saves; the first name wins). The overlay takes the writes a
    /// mod makes against the protected corpus (<c>PERIAPSIS_MOD_CORPUS</c>); see <see cref="Periapsis.ModHost.Native.Game.ModWriteOverlay"/>.
    /// </summary>
    public static void SetModOverlayRoot(string? root) => Periapsis.ModHost.Native.Game.ModWriteOverlay.RootOverride ??= root;

    /// <summary>
    /// Plan 1920: a harness run's mods write into the run's overlay, never into the install it was given. When <c>PERIAPSIS_MOD_CORPUS</c> is unset
    /// it names <paramref name="installRoot"/>; see <see cref="Periapsis.ModHost.Native.Game.ModWriteOverlay.ProtectHarnessInstall"/>.
    /// </summary>
    public static string? ProtectHarnessInstall(string? installRoot) => Periapsis.ModHost.Native.Game.ModWriteOverlay.ProtectHarnessInstall(installRoot);

    /// <summary>
    /// Plan 1781: what the mods threw, for the harness report: the total, the 40 largest groups ("count x mod | method | exception | throw site", logged or
    /// only counted) and the methods muted for a behaviour after the engine's MuteAfterFrames frames.
    /// </summary>
    public object ExceptionReport()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var runtime = Periapsis.ModHost.Native.Engine.EngineRuntime.Current;
        var counts = runtime?.ExceptionCounts;
        // Plan 1880: total = every exception counted (thrown into a message, a coroutine or a guard, and a mod's caught trace it logged), logged or
        // capped. digestLogged = the lines that reached the log and the digest (at most ExceptionLogLimit per key); suppressed = total - digestLogged.
        var total = counts?.Values.Sum() ?? 0;
        return new
        {
            total,
            digestLogged = Digest.Total,
            suppressed = total - Digest.Total,
            digestSum = Digest.Groups.Sum(g => g.Count),
            top = counts?.OrderByDescending(kv => kv.Value).Take(40).Select(kv => kv.Value + " x " + kv.Key).ToArray() ?? Array.Empty<string>(),
            muted = runtime?.MutedMethods.ToArray() ?? Array.Empty<string>(),
            // Plan 1829: the digest's groups with the mod frame, which names the 'near' member (the IL caller before the failing call).
            digest = Digest.Groups.Take(40).Select(g => $"x{g.Count} {g.Type} | {g.Site} | {g.ModFrame}").ToArray(),
            // Plan 1936: the exceptions a mod logged as text (not counted in total or digest): the count, and the groups by mod and message.
            modLoggedExceptions = new
            {
                total = ModLoggedExceptions.Total,
                groups = ModLoggedExceptions.Groups.Take(40).Select(g => $"x{g.Count} [{g.Mod}] {g.Message}").ToArray(),
            },
        };
    }

    /// <summary>Plan 1638: every exception and error line logged, grouped by type and site (the head prints the whole trace of each group's first).</summary>
    public ModLogDigest Digest { get; } = new();

    /// <summary>Plan 1638: whether the line <see cref="Log"/> is being called for is the first of its group in <see cref="Digest"/>.</summary>
    public bool LogLineIsFirstOfGroup { get; private set; }

    /// <summary>Plan 1638: error lines a mod logged itself (no exception).</summary>
    public int ErrorLines { get; private set; }

    /// <summary>Plan 1936: exceptions a mod caught and logged as text alone ("[MechJeb2] Exception in ...", "threw an exception in ..."), by mod and message.</summary>
    public ModLoggedExceptionDigest ModLoggedExceptions { get; } = new();

    private void Emit(string kind, string text, Exception? exception)
    {
        // A mod's own error message (no exception) is counted, not grouped: it names its part, so every line would be a group of its own.
        if (kind is "Error" && exception is null)
            ErrorLines++;
        // Plan 1642: a mod that catches an exception and logs it with its trace (the autopilot: "... threw an exception in ...: <exception>") is grouped
        // too, so its first line of each group carries the whole trace.
        var caughtTrace = kind is "Error" && exception is null && text.Contains("\n   at ", StringComparison.Ordinal);
        var digested = kind is "Exception" || exception is not null || caughtTrace;
        LogLineIsFirstOfGroup = digested && Digest.Add(text, exception);
        // Plan 1936: a caught exception a mod logged as text alone (no object, no trace) is counted by its own digest, so the count does not miss it.
        if (!digested)
            ModLoggedExceptions.Add(text);
        // Plan 1901 (diagnostic): a mod's exception also names the member its innermost mod frame faults on (FaultSite), when one is found.
        if (exception is not null && FaultSiteLogging && FaultSite(exception) is { } site && site != "no mod frame")
            text += "\n   fault site: " + site;
        // Plan 1965 (PERIAPSIS_MJ_DIAG=1): the MechJeb state at a caught NullReferenceException. The exception object is not always passed (a text-only
        // log line carries the trace), so the line itself is the test.
        if (Periapsis.ModHost.Native.Engine.MechJebStateProbe.On && text.Contains("NullReferenceException", StringComparison.Ordinal) && text.Contains("MechJeb", StringComparison.Ordinal))
            Log?.Invoke("Info", "[1965] census at the caught NRE: " + Periapsis.ModHost.Native.Engine.MechJebStateProbe.Describe());
        Log?.Invoke(kind, text);
    }

    /// <summary>The last start of the resumed parts made in the open batch (see <see cref="BeginPartBatch"/>); null when no batch is open.</summary>
    private List<Action>? _batchFinish;

    /// <inheritdoc />
    public void BeginPartBatch() => _batchFinish ??= new List<Action>();

    /// <summary>
    /// The held starts of a closed batch, run in the step's mirror once every vessel's parts are posed (a joint that checks the distance and angle between
    /// its two parts when it is made, a rigid strut's, reads the places a resumed flight has not given the parts yet).
    /// </summary>
    private List<Action>? _pendingStarts;

    /// <inheritdoc />
    public void EndPartBatch()
    {
        var finish = _batchFinish;
        _batchFinish = null;
        if (finish is { Count: > 0 })
            (_pendingStarts ??= new List<Action>()).AddRange(finish);
    }

    /// <summary>Runs the held starts (see <see cref="EndPartBatch"/>).</summary>
    private void RunPendingStarts()
    {
        if (_pendingStarts is not { Count: > 0 } pending)
            return;
        _pendingStarts = null;
        foreach (var a in pending)
            a();
    }

    /// <inheritdoc />
    public IExternalPart? CreatePart(ExternalPartRequest request)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        LoadedLoader();
        var names = request.Definition.SourceNode.Nodes.Where(n => n.Name == "MODULE").Select(n => n.GetValues("name") is { Count: > 0 } v ? v[0] : "").ToList();
        // Plan 1686: a mod set that flies vessels gets every part of a loaded vessel (stock modules as companions, a tank with none), not only its own.
        // Plan 2317: with TAC Life Support, a person outside is made as a flying mod's part (TAC gives the person its supplies in this part).
        var whole = LoadedLoader().FliesVessels || (request.Definition.Name == KerbalPartName && LoadedLoader().HasTacLifeSupport);
        // Plan 1959: a kerbal gets the module KIS adds to it at load, even though its config names none.
        var extraModules = KerbalExtraModules(request.Definition, ResolveWithCompanions, node => KisSettingsNode(_pluginGameData, node));
        // Plan 1962: KIS's inventory window reads the kerbal's KerbalEVA module (GuiMain takes the helmet from it, and throws without one). The stock module
        // runs as its stand-in class for a kerbal only when KIS is loaded, so no other part changes.
        if (request.Definition.Name == KerbalPartName && ResolveWithCompanions("ModuleKISInventory") is not null)
            StandInStockModules.Add("KerbalEVA");
        if (!whole && !names.Any(n => ResolveModule(n) is not null) && extraModules.Count == 0 || LeftOut(request.Definition))
            return null;
        var world = EnsureWorld(request);
        EndSceneBeforeFlightParts(world); // plan 1642
        IReadOnlyList<StubNode>? saved = null;
        // A part KIS attached to the ground (its stand-in's state said it is held there) is made again by the flight as the part of the vessel the sim made for it: it starts
        // from the state the stand-in had, or KIS would not know it is attached and offered no grab or detach on it.
        var madeState = request.SavedState is { Length: > 0 } ? null : TakeMadeState(request.VesselKey);
        if ((request.SavedState is { Length: > 0 } ? request.SavedState : madeState) is { Length: > 0 } text && ConfigParser.Parse(text).File is { } file)
            saved = file.Nodes.Where(n => n.Name == "MODULE").Select(NodeConvert.ToStub).ToList();
        else if (request.CraftModules is { Count: > 0 } craft) // plan 1616: the craft's nodes (an editor edit) when the part has no save yet
            saved = SavedForDll(request.Definition, craft.Where(n => n.Name is "MODULE" or "RESOURCE" or SavedAttachNodeName).Select(NodeConvert.ToStub)); // Plan 1775: the saved capacities
        // A KIS container's saved items (a launched craft's, or a resumed flight's) need their full prefabs before the container loads, as in the editor.
        if (request.DefinitionOf is not null)
        {
            if (request.SavedState is { Length: > 0 } itemText && ConfigParser.Parse(itemText).File is { } itemFile)
                EnsureSavedItemPrefabs(itemFile.Nodes, request.DefinitionOf);
            else
                EnsureSavedItemPrefabs(request.CraftModules, request.DefinitionOf);
        }
        var vessel = world.VesselFor(request.VesselKey, request.VesselName);
        DiagnosticPhase = "create part " + request.Definition.Name;
        // A resumed part has the flight id it was saved with: a mod's saved link names the part at its other end by it (KAS's winch cable). A saved id a live
        // part holds already (a state copied to a second part) is not given twice.
        var savedFlightId = ExternalModules.SavedFlightId(request.SavedState);
        var flightId = savedFlightId != 0 && !_parts.Any(p => p.Host.Part.flightID == savedFlightId) ? savedFlightId : request.FlightId;
        // A resumed part (it has a saved state) is started when the whole batch of parts is made (the session's BeginPartBatch/EndPartBatch): a saved link
        // names a part that may come after this one.
        Action? pendingFinish = null;
        Action<Action>? defer = _batchFinish is not null && request.SavedState is { Length: > 0 } ? a => pendingFinish = a : null;
        var host = NativePartHost.Create(world, request.Definition, n => ResolveWithCompanions(n), flightId, Clips(request.Definition),
            request.PreLaunch ? PartModule.StartState.PreLaunch : PartModule.StartState.Landed, saved, vessel, ModelRoots(request.Definition),
            extraModules, KerbalBeforeStart(request.Definition, request.Eva), defer);
        if (host.Modules.Count == 0 && !whole)
        {
            host.Remove(world);
            return null;
        }
        if (pendingFinish is { } finish)
            _batchFinish!.Add(() =>
            {
                finish();
                world.Runtime.Guard(host.RefreshSnapshot);
            });
        var part = new NativePart(this, world, host, request);
        _parts.Add(part);
        _partsVersion++;
        LinkFlightPart(host.Part, request);
        if (request.Definition.Name == KerbalPartName)
            GiveKerbalCollider(host.Part); // plan 2119 (slice 4)
        // Plan 2119 (slice 4): KIS reads the config of a part it takes into an inventory from the part's loader entry (partInfo.partConfig: its resources), and
        // the host leaves a flight part the empty entry. With KIS loaded a flight part has its own, as the original's has [H: other mods are left as they were].
        if (KisLoaded() && PartLoader.getPartInfoByName(request.Definition.Name.Replace('.', '_')) is { } entry)
            host.Part.partInfo = entry;
        _modifiedVessels.Add(vessel); // plan 1686
        return part;
    }

    /// <summary>Plan 1686: vessels whose stand-in parts came or went since the last step (announced as modified before the next tick).</summary>
    private readonly HashSet<Vessel> _modifiedVessels = new();

    /// <summary>Plan 1659: the stand-in flight parts by vessel and part id, with their requests (the tree is linked as both ends appear).</summary>
    private readonly Dictionary<(string Vessel, string Part), (Part Part, ExternalPartRequest Request)> _flightParts = new();

    /// <summary>
    /// Plan 1659: the flight part tree, as plan 1653 built it for the editor ship: parent and children through stack nodes [H: the craft's node keys are not
    /// carried here, so a surface attachment is linked as a stack one], the stage, the crossfeed toggle and a fuel line's source on the part it feeds. Only
    /// parts that have a stand-in (a DLL module or a companion) are in the tree, so a link through a part without one is missing [H].
    /// </summary>
    private void LinkFlightPart(Part part, ExternalPartRequest request)
    {
        if (request.Stage is { } stage)
            part.inverseStage = stage;
        if (request.CrossFeed is { } crossFeed)
            part.fuelCrossFeed = crossFeed;
        EnsureConfigAttachNodes(part, request.Definition); // Plan 1713: idempotent (a node the part already has is kept)
        _flightParts[(request.VesselKey, request.PartId)] = (part, request);
        RegisterLinkPart(part, request.VesselKey, request.PartId); // plan 1760: a joint of this part names it by its vessel key
        ModelObjectVisibility.Register(part, request.VesselKey, request.PartId); // plan 1763: its model objects a module turns off are reported by this part id
        foreach (var ((vesselKey, _), (other, otherRequest)) in _flightParts)
        {
            if (vesselKey != request.VesselKey || ReferenceEquals(other, part))
                continue;
            // Plan 1713: the nodes the craft names for the link (each part's own node that holds the other part) are the config ids the stand-in finds.
            if (request.ParentPartId == otherRequest.PartId && part.parent is null)
            {
                Adopt(other, part, NodeHolding(otherRequest, request.PartId), NodeHolding(request, otherRequest.PartId), request.SurfaceAttached);
                NoteLoadedLink(other, part);
            }
            else if (otherRequest.ParentPartId == request.PartId && other.parent is null)
            {
                Adopt(part, other, NodeHolding(request, otherRequest.PartId), NodeHolding(otherRequest, request.PartId), otherRequest.SurfaceAttached);
                NoteLoadedLink(part, other);
            }
        }
        // Plan 1827: the fuel lines are linked over the whole vessel, after the parents of both ends are known (a pair is looked at once, when its second part
        // arrives, so a line whose parent came later never linked its fed part; KER's flight stages then drew from the wrong tanks).
        LinkFuelLines(request.VesselKey);
    }

    /// <summary>
    /// Plan 1827: each fuel line of a vessel with a fed part looks up that part, and the fed part looks up the tank the line hangs from, as the editor's loop does
    /// (<c>LoadEditorShip</c>). Idempotent, so a call after every part keeps the vessel's lists complete.
    /// </summary>
    private void LinkFuelLines(string vesselKey)
    {
        var lines = new List<(Part Line, Part? Fed)>();
        foreach (var ((key, _), (line, lineRequest)) in _flightParts)
            if (key == vesselKey && lineRequest.FuelLineTargetPartId is { } target)
                lines.Add((line, _flightParts.TryGetValue((vesselKey, target), out var fed) ? fed.Part : null));
        LinkFuelLineLookups(lines);
    }

    /// <summary>
    /// Plan 1827 (pure, testable): the fed part's lookup gets the line's parent; a missing fed part is skipped. The line's own lookup stays empty (plan 2119 slice 5:
    /// a part carries its config's attach rules now, so the flight engineer treats the surface-mounted line as cross-feeding with its parent itself; a line that also
    /// listed the fed part pooled the whole stack, 5,804 against 6,638.8 m/s).
    /// </summary>
    public static void LinkFuelLineLookups(IEnumerable<(Part Line, Part? Fed)> lines)
    {
        foreach (var (line, fed) in lines)
        {
            if (fed is null)
                continue;
            if (line.parent is { } source && !fed.fuelLookupTargets.Contains(source))
                fed.fuelLookupTargets.Add(source);
        }
    }

    /// <summary>
    /// Plan 2118: a part of a loaded vessel is linked to its parent after both have started (the vessel's parts come one at a time here; the original builds the
    /// whole part tree first and starts the modules after). A module that reads what is on its attach node when it starts (KAS's winch looks for a hook on its
    /// node, to link to it) found none. The original's event for a part coupled to another is raised, which those modules answer by looking again
    /// [P: KAS's link modules re-check their node on onPartCouple; H: raised at load here, which the original does not do].
    /// </summary>
    private void NoteLoadedLink(Part parent, Part child)
    {
        if (_world is not { } world)
            return;
        world.Runtime.Guard(() => GameEvents.onPartCouple.Fire(new GameEvents.FromToAction<Part, Part>(child, parent)));
    }

    /// <summary>Plan 1713: the node of a flight part that holds the part <paramref name="otherPartId"/> (its craft attach link), or null.</summary>
    private static string? NodeHolding(ExternalPartRequest request, string otherPartId)
    {
        if (request.AttachLinks is null)
            return null;
        foreach (var link in request.AttachLinks)
            if (link.OtherPartId == otherPartId && !string.IsNullOrEmpty(link.NodeKey))
                return link.NodeKey;
        return null;
    }

    private static void Adopt(Part parent, Part child, string? parentNodeKey = null, string? childNodeKey = null, bool surface = false)
        => AdoptFlightChild(parent, child, surface, parentNodeKey, childNodeKey);

    /// <summary>
    /// Plan 1850 (pure, testable): links a flight child to its parent as the craft holds it. A surface child is linked on its srfAttachNode only (no stack
    /// node on either side, as the editor's part tree has it), so KER's fuel search does not walk a radial part as a stack neighbour.
    /// </summary>
    public static void AdoptFlightChild(Part parent, Part child, bool surface, string? parentNodeKey = null, string? childNodeKey = null)
    {
        child.parent = parent;
        if (!parent.children.Contains(child))
            parent.children.Add(child);
        LinkAttachment(parent, child, surface, parentNodeKey, childNodeKey);
    }

    private readonly List<NativePart> _parts = new();

    /// <summary>The flight parts that carry a KIS inventory, found again when <see cref="_parts"/> gains or loses a part (<see cref="RefreshKisPartMass"/>).</summary>
    private List<NativePart> _kisParts = new();
    private int _kisPartsVersion = -1;
    private int _partsVersion;

    /// <summary>Plan 1634: the part hosts whose modules were activated (staged) once.</summary>
    private readonly HashSet<NativePartHost> _activated = new();
    private readonly Dictionary<string, ExternalEditorPart?> _described = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool SuppliesModule(string moduleName)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        LoadedLoader();
        return ResolveModule(moduleName) is not null;
    }

    private readonly Dictionary<string, IReadOnlyList<ExternalField>> _editorFields = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1616: the editor controls of the part's DLL modules: a throwaway part in the editor state, loaded from the config and then
    /// <paramref name="craftModules"/> (as a craft part loads), its <c>guiActiveEditor</c> fields with a slider or switch editor control. Kept per part name and
    /// craft node text (the part window asks every refresh).
    /// </summary>
    public IReadOnlyList<ExternalField> EditorFields(PartDefinition definition, IReadOnlyList<DataNode>? craftModules)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var key = definition.Name + "\u0001" + string.Join("\u0002", (craftModules ?? Array.Empty<DataNode>()).Select(NodeText));
        if (_editorFields.TryGetValue(key, out var kept))
            return kept;
        IReadOnlyList<ExternalField> list = Array.Empty<ExternalField>();
        if (DescribePart(definition) is not null)
            WithEditorPart(definition, craftModules, host => list = EditorControls(host).Select(c => c.Field).ToList());
        if (_editorFields.Count > 256)
            _editorFields.Clear();
        _editorFields[key] = list;
        return list;
    }

    /// <summary>
    /// Plan 1761: a slider's range and step. KSP's scale control (<see cref="UI_ScaleEdit"/>) takes its stops from <c>intervals</c>: the range runs from the
    /// first to the last stop, and the step is the smallest <c>incrementSlide</c> (or a hundredth of the range). Any other slider: its own minimum, maximum
    /// and step. A DLL module sets these in its initializer; the stand-in's defaults (0 to 1) are what a slider without them shows.
    /// </summary>
    public static (double Min, double Max, double Step) SliderOf(UI_FloatRange range)
    {
        if (range is UI_ScaleEdit { intervals: { Length: > 1 } stops } scale)
        {
            double low = stops.Min(), high = stops.Max();
            var slide = scale.incrementSlide is { Length: > 0 } increments ? increments.Where(s => s > 0).Select(s => (double)s).DefaultIfEmpty(0).Min() : 0.0;
            return (low, high, slide > 0 ? slide : (high - low) / 100.0);
        }
        return (range.minValue, FiniteSliderMax(range.minValue, range.maxValue), range.stepIncrement);
    }

    /// <summary>
    /// Plan 2110: a slider's largest value when the control has no upper limit (Procedural Parts' unlimited sizes in a sandbox game give <c>Infinity</c>): the
    /// original types the number, we draw a slider, and a slider over an infinite range turns a drag into infinity or NaN.
    /// The slider runs 20 units past its minimum [H: a head's slider cannot be unbounded; typing a larger number is not offered].
    /// </summary>
    public static double FiniteSliderMax(double low, double high) => double.IsFinite(high) ? high : low + 20.0;

    /// <summary>Plan 1804: the stock stops of a scale control (its <c>intervals</c>, ascending), or null for any other range.</summary>
    public static IReadOnlyList<double>? StopsOf(UI_FloatRange range) =>
        range is UI_ScaleEdit { intervals: { Length: > 1 } stops } ? stops.Select(s => (double)s).OrderBy(s => s).ToArray() : null;

    /// <summary>
    /// Plan 1776: a typed number's range and step (<see cref="UI_FloatEdit"/>): its minimum and maximum, and its slide increment (or its small one, else a
    /// hundredth of the range). Procedural Parts' diameter and length are these; the head draws them as sliders, as it draws a float range.
    /// </summary>
    public static (double Min, double Max, double Step) FloatEditSliderOf(UI_FloatEdit edit)
    {
        double low = edit.minValue, high = FiniteSliderMax(edit.minValue, edit.maxValue);
        var step = edit.incrementSlide > 0 ? (double)edit.incrementSlide : edit.incrementSmall > 0 ? (double)edit.incrementSmall : (high - low) / 100.0;
        return (low, high, step);
    }

    /// <summary>Plan 1776: a value on a typed number's range: clamped, snapped to its step from the minimum (as <see cref="SnapSlider"/>).</summary>
    public static double SnapFloatEdit(UI_FloatEdit edit, double value)
    {
        // Plan 2188: an unlimited range keeps a typed number as typed (clamped to the minimum only); the slider's 20-unit stop is not a limit on it.
        if (!double.IsFinite(edit.maxValue))
            return ClampToUnboundedMinimum(edit.minValue, value);
        var (low, high, step) = FloatEditSliderOf(edit);
        value = System.Math.Clamp(value, low, System.Math.Max(low, high));
        if (step > 0)
            value = System.Math.Min(high, low + System.Math.Round((value - low) / step) * step);
        return value;
    }

    /// <summary>Plan 2188: a typed number on an unlimited range: not below the minimum, otherwise as typed (no upper limit, no step).</summary>
    public static double ClampToUnboundedMinimum(double low, double value) => double.IsNaN(value) ? low : System.Math.Max(low, value);

    /// <summary>
    /// Plan 1761: a value on a slider: clamped to its range, snapped to its step from the minimum, and for a scale control to the nearest of its intervals.
    /// Plan 1804: <paramref name="free"/> (a drag with Shift held) keeps the value as it is, clamped only.
    /// </summary>
    public static double SnapSlider(UI_FloatRange range, double value, bool free = false)
    {
        var (low, high, step) = SliderOf(range);
        value = System.Math.Clamp(value, low, System.Math.Max(low, high));
        if (free)
            return value;
        if (step > 0)
            value = System.Math.Min(high, low + System.Math.Round((value - low) / step) * step);
        if (range is UI_ScaleEdit { intervals: { Length: > 1 } stops })
            value = stops.Select(s => (double)s).OrderBy(s => System.Math.Abs(s - value)).First();
        return value;
    }

    /// <summary>
    /// Plan 1761: the part's size, mass and resource capacities as its DLL modules left the stand-in part once the craft's saved nodes are loaded (a
    /// throwaway editor part, as <see cref="EditorFields"/>). The scale ratio is the stand-in's rescale factor against the config's. Null for a part with no
    /// DLL module, or when the stand-in part cannot be built.
    /// </summary>
    public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<DataNode>? craftModules)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        // Plan 1781: a craft's build asks for every part (CraftModuleMass.Bind, the draft loader, the editor readouts), and each answer built a throwaway
        // part with every mod's modules. The answer depends only on the part and its saved nodes, so it is kept per part name and node text (as EditorFields).
        var key = definition.Name + "\u0001" + string.Join("\u0002", (craftModules ?? Array.Empty<DataNode>()).Select(NodeText));
        if (_partScales.TryGetValue(key, out var kept))
            return kept;
        ExternalPartScale? result = null;
        if (DescribePart(definition) is not null)
            WithEditorPart(definition, craftModules, host =>
            {
                UpdateModules(host); // plan 1761: the saved size is applied in the modules' Update, as in the engine's first frame
                var part = host.Part;
                var resources = new Dictionary<string, double>(StringComparer.Ordinal);
                var amounts = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var resource in part.Resources)
                {
                    resources[resource.resourceName] = resource.maxAmount;
                    amounts[resource.resourceName] = resource.amount;
                }
                // The mass is the part's dry mass plus what its mass modifiers add (the engine's own sum, a module's rescale changes that sum, not part.mass).
                var mass = part.prefabMass + part.GetModuleMass(part.prefabMass);
                // The size: the scale of the model child a mod's rescale sets (plan 1768: TweakScale scales "model", not the part root, which stays 1); the
                // part's own transform when the part has no model child.
                var ratio = (part.transform.Find("model") ?? part.transform).localScale.x;
                // Plan 1775: the attach nodes' positions as the modules left them (the draft's stacking follows these).
                var nodePositions = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
                foreach (var node in part.attachNodes)
                    nodePositions[node.id] = (node.position.x, node.position.y, node.position.z);
                var generatedMeshes = GeneratedMeshesOf(host);
                result = new ExternalPartScale(ratio, mass, resources) { ResourceAmounts = amounts, AttachNodePositions = nodePositions, GeneratedMeshes = generatedMeshes,
                    EngineMaxThrustKn = EngineMaxThrustOf(part), // plan 2055: the stock engine's thrust as the rescale left it
                    ModelObjects = generatedMeshes is null ? null : ModelObjectsOf(part) };
            });
        if (_partScales.Count > 1024)
            _partScales.Clear();
        _partScales[key] = result;
        return result;
    }

    /// <summary>
    /// Plan 1868: the meshes a part's modules generated (<see cref="ExternalPartScale.GeneratedMeshes"/>). A module that names its generated meshes
    /// (Procedural Parts' <c>sidesName</c> and <c>endsName</c>) has them: the mesh objects of those names, their vertices taken into the part's frame.
    /// Plan 1910: each carries the texture its renderer draws with (the material in use, as <see cref="RenderObjects"/> reads it) and the mesh's coordinates.
    /// </summary>
    private IReadOnlyList<ExternalPartMesh>? GeneratedMeshesOf(NativePartHost host)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (module, _) in host.Modules)
            foreach (var field in new[] { "sidesName", "endsName" })
                if (module.GetType().GetField(field, flags) is { FieldType: var type } info && type == typeof(string) && info.GetValue(module) is string name && name.Length > 0)
                    names.Add(name);
        if (names.Count == 0)
            return null;
        return PartMeshes(host.Part, filter => names.Contains(filter.gameObject.name));
    }

    /// <summary>
    /// The meshes a module rebuilt on a part of the editor's ship (a procedural fairing side shaped around its payload, which depends on the parts around
    /// it, so the per-definition <see cref="PartScale"/> cannot give it): the model objects whose mesh changed since the model was built
    /// (<see cref="ModelObjectVisibility.MeshReplaced"/>), in the part's frame. Null when none changed or the part is not in the ship.
    /// </summary>
    public IReadOnlyList<ExternalPartMesh>? EditorGeneratedMeshes(string partId)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (!_editorShipParts.TryGetValue(partId, out var part) || part == null)
            return null;
        return PartMeshes(part, filter => filter.gameObject.GetComponent<MeshRenderer>() is { } r && ModelObjectVisibility.MeshReplaced(r));
    }

    /// <summary>What the editor ship's part <paramref name="partId"/> saves now (<see cref="SavedEditorNodes"/>); null when the part is not in the ship.</summary>
    public IReadOnlyList<DataNode>? EditorShipSavedNodes(string partId)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (!_editorShipParts.TryGetValue(partId, out var part) || part == null || _shipHosts.FirstOrDefault(h => h.Part == part) is not { } host)
            return null;
        return SavedEditorNodes(host);
    }

    /// <summary>The editor ship's part <paramref name="partId"/> where its modules left it, in the craft's frame (the pose <see cref="SupplyEditorCraft"/> set, as changed since).</summary>
    public Periapsis.Sim.Math.Pose? EditorShipPartPose(string partId)
    {
        if (!_editorShipParts.TryGetValue(partId, out var part) || part == null)
            return null;
        var p = part.transform.localPosition;
        var q = part.transform.localRotation;
        return new Periapsis.Sim.Math.Pose(new Periapsis.Sim.Math.Vec3(p.x, p.y, p.z), new Periapsis.Sim.Math.Quat(q.x, q.y, q.z, q.w));
    }

    /// <summary>Plan 1868: the meshes of <paramref name="part"/>'s mesh objects that <paramref name="take"/> accepts, in the part's frame, with their texture.</summary>
    private IReadOnlyList<ExternalPartMesh>? PartMeshes(Part part, Func<MeshFilter, bool> take)
    {
        var meshes = new List<ExternalPartMesh>();
        foreach (var filter in part.gameObject.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!take(filter) || filter.sharedMesh is not { } mesh || mesh.vertices is not { Length: > 0 } vertices || mesh.triangles is not { Length: > 0 } triangles)
                continue;
            var positions = new float[vertices.Length * 3];
            for (var i = 0; i < vertices.Length; i++)
            {
                var p = part.transform.InverseTransformPoint(filter.transform.TransformPoint(vertices[i]));
                positions[i * 3] = p.x;
                positions[i * 3 + 1] = p.y;
                positions[i * 3 + 2] = p.z;
            }
            var normals = mesh.normals is { Length: > 0 } ns && ns.Length == vertices.Length ? new float[ns.Length * 3] : Array.Empty<float>();
            for (var i = 0; i < normals.Length / 3; i++)
            {
                normals[i * 3] = mesh.normals[i].x;
                normals[i * 3 + 1] = mesh.normals[i].y;
                normals[i * 3 + 2] = mesh.normals[i].z;
            }
            // Plan 1910: the texture a mod's code set on the renderer's own instance (Procedural Parts' renderer.material) is what the mesh is drawn with; the
            // shared material has none, so the editor's copy of the config model drew it white. The file and the coordinates go with the mesh.
            var material = filter.gameObject.GetComponent<Renderer>()?.PeriapsisMaterialInUse;
            var texturePath = material is null ? null : RenderTextureFile(material.mainTexture);
            float[]? uvs = null;
            if (texturePath is not null && mesh.uv is { Length: > 0 } texCoords && texCoords.Length == vertices.Length)
            {
                uvs = new float[texCoords.Length * 2];
                for (var i = 0; i < texCoords.Length; i++)
                {
                    uvs[i * 2] = texCoords[i].x;
                    uvs[i * 2 + 1] = texCoords[i].y;
                }
            }
            var uvTransform = texturePath is null || material is null
                ? null
                : new[] { material.mainTextureScale.x, material.mainTextureScale.y, material.mainTextureOffset.x, material.mainTextureOffset.y };
            meshes.Add(new ExternalPartMesh(filter.gameObject.name, positions, normals, (int[])triangles.Clone(), texturePath, uvs, uvTransform));
        }
        return meshes.Count > 0 ? meshes : null;
    }

    /// <summary>
    /// Plan 2113: where the modules left each model object of a part that generates meshes (<see cref="ExternalPartScale.ModelObjects"/>): Procedural
    /// Parts moves the SRB's bell to the bottom of the new length and switches its bell models on and off, and the model the editor draws has them where
    /// the config put them. Only objects whose name is the only one of that name in the part (several share "GameObject" or "srbAttach").
    /// </summary>
    private static IReadOnlyList<ExternalModelObject>? ModelObjectsOf(Part part)
    {
        var all = new List<Transform>();
        void Collect(Transform t)
        {
            for (var i = 0; i < t.childCount; i++)
            {
                var child = t.GetChild(i);
                all.Add(child);
                Collect(child);
            }
        }
        Collect(part.transform);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in all)
            counts[t.name] = counts.TryGetValue(t.name, out var n) ? n + 1 : 1;
        var list = new List<ExternalModelObject>();
        foreach (var t in all)
        {
            if (counts[t.name] != 1)
                continue;
            var p = part.transform.InverseTransformPoint(t.position);
            list.Add(new ExternalModelObject(t.name, p.x, p.y, p.z, t.gameObject.activeSelf));
        }
        return list.Count > 0 ? list : null;
    }

    /// <summary>
    /// Plan 2055: the stock engine's maximum thrust (kN) on the part's own <c>ModuleEngines</c> as the modules left it (a rescale changes it), or null when the
    /// part has no engine module with a thrust.
    /// </summary>
    private static double? EngineMaxThrustOf(Part part)
    {
        foreach (var module in part.Modules.Cast<PartModule>())
            if (module is ModuleEngines engine && engine.maxThrust > 0f)
                return engine.maxThrust;
        return null;
    }

    /// <summary>Plan 1781: the part scales kept per part name and saved node text (<see cref="PartScale"/>).</summary>
    private readonly Dictionary<string, ExternalPartScale?> _partScales = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1616: sets an editor control on a throwaway editor part (config, then <paramref name="craftModules"/>): a slider's value clamped to its range and
    /// snapped to its increment from the minimum, a switch on above one half [P]; then the control's <c>onFieldChanged</c> runs with the old value; then each
    /// DLL module saves (<c>OnSave</c>), and those nodes are what the craft keeps.
    /// </summary>
    public IReadOnlyList<DataNode>? EditorSetField(PartDefinition definition, IReadOnlyList<DataNode>? craftModules, string fieldId, double value, out string? error)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        error = null;
        IReadOnlyList<DataNode>? result = null;
        string? refused = "unknown field";
        if (DescribePart(definition) is not null)
            WithEditorPart(definition, craftModules, host =>
            {
                var control = EditorControls(host).FirstOrDefault(c => c.Field.Id == fieldId);
                if (control.Module is null)
                    return;
                var (module, field, f) = control;
                object? old = null;
                _world!.Runtime.Guard(() => old = field.GetValue(module));
                if (field.uiControlEditor is UI_FloatRange range)
                    value = SnapSlider(range, value, ExternalModules.FreeSlider); // plan 1804: a Shift drag is not snapped
                else if (field.uiControlEditor is UI_FloatEdit edit)
                    value = SnapFloatEdit(edit, value);
                else if (Choices(module, field) is { } choices)
                    value = System.Math.Clamp(System.Math.Round(value), 0, choices.Count - 1);
                var type = field.FieldType;
                object? typed = type == typeof(bool) ? value > 0.5
                    : type == typeof(float) ? (float)value
                    : type == typeof(double) ? value
                    : type == typeof(int) ? (int)System.Math.Round(value)
                    : type == typeof(string) && field.uiControlEditor is UI_ChooseOption option && option.options is { Length: > 0 } names ? names[(int)System.Math.Clamp(System.Math.Round(value), 0, names.Length - 1)]
                    : null;
                if (typed is null)
                {
                    refused = "field type not supported";
                    return;
                }
                _world.Runtime.Guard(() => field.SetValue(typed, module));
                _world.Runtime.Guard(() => field.uiControlEditor.onFieldChanged?.Invoke(field, old));
                // Plan 1761: a change a module applies in its own Update (TweakScale's rescale runs there) takes one frame; the throwaway part is not in the
                // engine's loop, so its modules get that one Update here, before they save.
                UpdateModules(host);
                result = SavedEditorNodes(host);
                refused = null;
            });
        error = refused;
        return result;
    }

    /// <summary>
    /// Plan 1931: the MODULE, RESOURCE and attach-node nodes a throwaway editor part saves now (its modules' OnSave, its capacities, its stack nodes'
    /// positions): what the craft keeps for the part. Shared by the editor's field sets (plan 1616) and the inventory adds (plan 1931).
    /// </summary>
    private List<DataNode> SavedEditorNodes(NativePartHost host)
    {
        var nodes = new List<DataNode>();
        foreach (var (m, _) in host.Modules)
        {
            var node = new StubNode("MODULE");
            _world!.Runtime.Guard(() => m.Save(node));
            if (node.GetValue("name") is not { Length: > 0 })
                node.AddValue("name", m.moduleName);
            nodes.Add(NodeConvert.ToData(node));
        }
        // Plan 1775: the part's capacities as its modules left them (a rescale changes them), as the stock craft's RESOURCE nodes hold them. A
        // reload takes them back (AddConfigResources), so a rescaled tank keeps its capacity across the save.
        foreach (var resource in host.Part.Resources)
        {
            var res = new StubNode("RESOURCE");
            res.AddValue("name", resource.resourceName);
            res.AddValue("amount", resource.amount.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            res.AddValue("maxAmount", resource.maxAmount.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            nodes.Add(NodeConvert.ToData(res));
        }
        // Plan 1776: the stack nodes' positions as the modules left them (a rescale moves them). The flight does not rescale a loaded part, so
        // a reload takes them back (NativeWorld.AddSavedAttachNodes) before the modules load, as the capacities are taken back.
        foreach (var node in host.Part.attachNodes.Where(n => n.id is { Length: > 0 }))
        {
            var attach = new StubNode(SavedAttachNodeName);
            attach.AddValue("id", node.id);
            attach.AddValue("pos", string.Join(",", new[] { node.position.x, node.position.y, node.position.z }
                .Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
            nodes.Add(NodeConvert.ToData(attach));
        }
        return nodes;
    }

    /// <summary>
    /// Plan 1931: KIS's own editor add. Makes the item's prefab (as the loader does, once per definition), then on a throwaway part of the container loaded from
    /// <paramref name="craftModules"/> calls the container's <c>AddItem(Part, int amount, int slot)</c> with the item's prefab: the call KIS's own default-items
    /// adder makes (<c>EditorDefaultItemsAdder.AddItems</c>). It places the item in the slot asked for, slot 0 included (the MoveItem path of plan 1918 loses
    /// slot 0). Returns the nodes the part's modules now save.
    /// </summary>
    public IReadOnlyList<DataNode>? EditorAddItem(PartDefinition container, IReadOnlyList<DataNode>? craftModules, PartDefinition item, int slot, out string? error)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        error = null;
        IReadOnlyList<DataNode>? result = null;
        string? refused = "unknown container";
        if (DescribePart(container) is null)
            return null;
        var itemAvail = PartLoader.getPartInfoByName(item.Name);
        if (itemAvail?.partPrefab is null || NativePartHost.IsLightPrefab(itemAvail.partPrefab))
            WithEditorPart(item, null, _ => { });
        WithEditorPart(container, craftModules, host =>
        {
            if (host.Modules.Select(m => m.Module).FirstOrDefault(m => m.GetType().Name == "ModuleKISInventory") is not { } inventory)
            {
                refused = "no ModuleKISInventory on " + container.Name;
                return;
            }
            if (PartLoader.getPartInfoByName(item.Name) is not { partPrefab: { } prefab })
            {
                refused = "no prefab for " + item.Name;
                return;
            }
            var add = inventory.GetType().GetMethod("AddItem", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null,
                new[] { typeof(Part), typeof(int), typeof(int) }, null);
            if (add is null)
            {
                refused = "no AddItem(Part, int, int) on the inventory";
                return;
            }
            if (!KisVolumeAllows(inventory, prefab))
            {
                refused = "the inventory has no room for " + item.Name;
                return;
            }
            try
            {
                add.Invoke(inventory, new object[] { prefab, 1, slot });
                UpdateModules(host);
                result = SavedEditorNodes(host);
                refused = null;
            }
            catch (System.Reflection.TargetInvocationException e)
            {
                var inner = e.InnerException ?? e;
                refused = "threw " + inner.GetType().Name + ": " + inner.Message + " at " + FaultSite(inner);
            }
        });
        error = refused;
        return result;
    }

    /// <summary>
    /// Plan 1931: the items of a container's inventory module (KIS's <c>items</c> dictionary: slot to <c>KIS_Item</c>) as "slot=part name", read from a
    /// throwaway part loaded from <paramref name="craftModules"/>. Reads only.
    /// </summary>
    public IReadOnlyList<string> EditorItems(PartDefinition container, IReadOnlyList<DataNode>? craftModules)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var lines = new List<string>();
        if (DescribePart(container) is null)
            return lines;
        WithEditorPart(container, craftModules, host =>
        {
            if (host.Modules.Select(m => m.Module).FirstOrDefault(m => m.GetType().Name == "ModuleKISInventory") is not { } inventory)
                return;
            if (inventory.GetType().GetField("items", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(inventory)
                is not System.Collections.IDictionary items)
                return;
            foreach (System.Collections.DictionaryEntry entry in items)
            {
                var available = entry.Value?.GetType().GetField("availablePart", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(entry.Value);
                var name = available is AvailablePart part ? part.name : "?";
                lines.Add(entry.Key + "=" + name);
            }
        });
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    /// <summary>Plan 2132: true when the part's KIS inventory window is open (the module's <c>showGui</c>).</summary>
    private static bool KisWindowOpen(Part? part) =>
        part != null && part.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.GetType().Name == "ModuleKISInventory") is { } inventory
        && inventory.GetType().GetProperty("showGui", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(inventory) is true;

    /// <summary>The module of the editor ship's part <paramref name="partId"/> and its position in the part's module list (the part's window ids a button by it); null when the part is not there.</summary>
    private (Part Part, PartModule Module, int Index)? EditorModule(string partId, Func<PartModule, bool> pick)
    {
        if (!_editorShipParts.TryGetValue(partId, out var part) || part == null)
            return null;
        var index = 0;
        foreach (PartModule module in part.Modules)
        {
            if (module != null && pick(module))
                return (part, module, index);
            index++;
        }
        return null;
    }

    /// <summary>
    /// Plan 2132: the buttons of the editor ship's part: the events its modules mark <c>guiActiveEditor</c> (KIS's <c>ToggleInventoryEvent</c>, "Inventory"), the
    /// ones the original shows on the part's context menu in the editor. The id is the module's position in the part, then the event's name.
    /// </summary>
    public IReadOnlyList<ExternalControl> EditorEvents(string partId)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var list = new List<ExternalControl>();
        if (!_editorShipParts.TryGetValue(partId, out var part) || part == null)
            return list;
        var index = 0;
        foreach (PartModule module in part.Modules)
        {
            if (module != null)
                foreach (var e in module.Events)
                    if (e.active && e.guiActiveEditor)
                        list.Add(new ExternalControl(index + ":e:" + e.name, module.GetType().Name, 0, e.name, GameHooks.Localize?.Invoke(e.guiName) ?? e.guiName, 0, false));
            index++;
        }
        return list;
    }

    /// <summary>Plan 2132: presses editor button <paramref name="id"/> (see <see cref="EditorEvents"/>) on the editor ship's part; the module's own handler runs and its window follows from its next GUI pass.</summary>
    public string? EditorInvokeEvent(string partId, string id)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var bits = id.Split(':', 3);
        if (bits.Length != 3 || bits[1] != "e" || !int.TryParse(bits[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var want))
            return "unknown control";
        if (!_editorShipParts.TryGetValue(partId, out var part) || part == null || want < 0 || want >= part.Modules.Count)
            return "unknown control";
        var module = part.Modules[want];
        if (module == null || module.Events[bits[2]] is not { } e || !e.active || !e.guiActiveEditor)
            return "unknown control";
        _world!.Runtime.Guard(e.Invoke);
        GuiPass();
        return null;
    }

    /// <summary>Plan 2132: the editor ship's part whose KIS inventory window has the id <paramref name="windowId"/> (KIS draws it with the module's instance id, plan 1962).</summary>
    public string? EditorInventoryPartOfWindow(string owner, int windowId)
    {
        if (!owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal))
            return null;
        foreach (var (id, part) in _editorShipParts)
            if (part != null && part.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.GetType().Name == "ModuleKISInventory") is { } inventory && inventory.GetInstanceID() == windowId)
                return id;
        return null;
    }

    /// <summary>
    /// Plan 2132: KIS's own editor drop on an open inventory window. The item's prefab is made as the loader does; on the live editor part of the container the module is
    /// asked what the drop's path asks (<c>GetFreeSlot</c>, <c>VolumeAvailableFor(Part)</c>), then <c>AddItem(Part, 1, -1)</c> puts it in the first free slot (the
    /// call KIS's editor default-items adder makes, plan 1931). Returns the nodes the part's modules now save; null with <paramref name="error"/> set.
    /// </summary>
    public IReadOnlyList<DataNode>? EditorPutIntoInventory(string partId, PartDefinition item, out string? error)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        error = null;
        if (EditorModule(partId, m => m.GetType().Name == "ModuleKISInventory") is not { } found)
        {
            error = "no KIS inventory on that part";
            return null;
        }
        var itemAvail = PartLoader.getPartInfoByName(item.Name);
        if (itemAvail?.partPrefab is null || NativePartHost.IsLightPrefab(itemAvail.partPrefab))
            WithEditorPart(item, null, _ => { });
        if (PartLoader.getPartInfoByName(item.Name) is not { partPrefab: { } prefab })
        {
            error = "no prefab for " + item.Name;
            return null;
        }
        var host = _shipHosts.FirstOrDefault(h => ReferenceEquals(h.Part, found.Part));
        if (host is null)
        {
            error = "the part is not on the editor ship";
            return null;
        }
        var inventory = found.Module;
        const System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        var type = inventory.GetType();
        string? refused = null;
        try
        {
            if (type.GetMethod("GetFreeSlot", own, null, System.Type.EmptyTypes, null)?.Invoke(inventory, null) is int free && free < 0)
                refused = "the inventory is full";
            else if (!KisVolumeAllows(inventory, prefab))
                refused = "the inventory has no room for " + item.Name;
            else if (type.GetMethod("AddItem", own, null, new[] { typeof(Part), typeof(int), typeof(int) }, null) is not { } add)
                refused = "no AddItem(Part, int, int) on the inventory";
            else
            {
                add.Invoke(inventory, new object[] { prefab, 1, -1 });
            }
        }
        catch (System.Reflection.TargetInvocationException e)
        {
            var inner = e.InnerException ?? e;
            refused = "threw " + inner.GetType().Name + ": " + inner.Message + " at " + FaultSite(inner);
        }
        if (refused is not null)
        {
            error = refused;
            return null;
        }
        return SavedEditorNodes(host);
    }

    private static string NodeText(DataNode n) =>
        n.Name + "{" + string.Join(";", n.Children.Select(c => c is Periapsis.Data.Config.ConfigPair p ? p.Key + "=" + p.Value : c is DataNode d ? NodeText(d) : "")) + "}";

    /// <summary>
    /// Plan 1688: the saved MODULE nodes for a DLL part with each part switch's kept subtype given by its config name. Our part-switch rule keeps a
    /// subtype as its displayed text (<see cref="B9PartSwitch.SavedText"/>, what the pack's own craft files hold) and reads either back; the mod's DLL
    /// matches the config name only (published source: <c>subtypes.FindIndex(subtype =&gt; subtype.Name == value)</c>) and logged "no subtype with name =
    /// '0.625m'" for the reactor's <c>Inline</c> subtype, whose title is that text. Text that matches no subtype is left as it is.
    /// </summary>
    private static List<StubNode>? SavedForDll(PartDefinition definition, IEnumerable<StubNode>? saved)
    {
        if (saved is null)
            return null;
        var list = saved.ToList();
        IReadOnlyList<B9SwitchModule>? switches = null;
        foreach (var node in list)
        {
            if (node.GetValue("name") != B9PartSwitch.SwitchModuleName || node.GetValue("currentSubtype") is not { Length: > 0 } kept)
                continue;
            switches ??= B9PartSwitch.ReadModules(definition.SourceNode);
            var id = node.GetValue("moduleID") ?? "";
            if (switches.FirstOrDefault(s => s.ModuleId == id) is { } module
                && !module.Subtypes.Any(s => s.Name == kept)
                && module.Subtypes.FirstOrDefault(s => B9PartSwitch.Matches(s, kept)) is { } subtype)
                node.SetValue("currentSubtype", subtype.Name);
        }
        return list;
    }

    /// <summary>
    /// Plan 1761: the engine's first frames for the DLL modules of a throwaway editor part (the engine's loop does not visit it): each module's
    /// <c>Start</c> once (a module's per-frame update is set up there; TweakScale's <c>Update</c> throws without it), then one <c>Update</c>. A change a module
    /// applies in its update (a scale control's rescale) has been applied when this returns. A method a module lacks is left out.
    /// </summary>
    private void UpdateModules(NativePartHost host)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic;
        foreach (var (module, _) in host.Modules)
            foreach (var name in new[] { "Start", "Update" })
            {
                var method = module.GetType().GetMethod(name, flags, null, System.Type.EmptyTypes, null);
                if (method is not null)
                    _world!.Runtime.Guard(() => method.Invoke(module, null));
            }
        // Plan 1868: the part's mass is its prefab mass plus what its mass modifiers change (the engine's sum, tonnes). The stand-in kept the config's mass,
        // so an editor readout that reads part.mass (Kerbal Engineer's vessel panel: 1.513 t for a tank the draft and the launch weigh 0.688 t) was wrong.
        var part = host.Part;
        _world!.Runtime.Guard(() => part.mass = part.prefabMass + part.GetModuleMass(part.prefabMass));
    }

    /// <summary>Plan 1616: builds a throwaway editor part of <paramref name="definition"/> loaded over by <paramref name="craftModules"/>, runs <paramref name="use"/>, removes it.</summary>
    private void WithEditorPart(PartDefinition definition, IReadOnlyList<DataNode>? craftModules, Action<NativePartHost> use)
    {
        if (LeftOut(definition))
            return;
        var world = EnsureWorld(null, null);
        var saved = SavedForDll(definition, craftModules?.Where(n => n.Name is "MODULE" or "RESOURCE" or SavedAttachNodeName).Select(NodeConvert.ToStub)); // Plan 1775
        // Plan 1869: the throwaway part resolves its companions as the craft's parts do (ModuleEnginesFX is one): without them an instance lost its engine
        // module, so the copy from the prefab (which had it) found 6 modules against 7.
        // Plan 1917: while the throwaway part is made and its modules start (UpdateModules, in <paramref name="use"/>), the editor's root is that part when
        // the craft has no parts (see EditorLogic.CreatingParts; FAR's Start read a null root there).
        var throwawayVessel = world.VesselFor(EditorVesselKey, "editor");
        var editorFlag = HighLogic.LoadedSceneIsEditor;
        // Plan 2005: the throwaway is an editor part, so the flight flag is off while its modules start and update (the engine's editor scene has no flight).
        // The stub's flag is on while a craft builds for a flight, and DMagic's seismic hammer Update then reads its flight-only state before the handler exists.
        var flightFlag = HighLogic.LoadedSceneIsFlight;
        NativePartHost? host = null;
        try
        {
            EditorLogic.CreatingParts = throwawayVessel.parts;
            host = NativePartHost.Create(world, definition, ResolveWithCompanions, 0, Clips(definition), PartModule.StartState.Editor, saved,
                throwawayVessel, ModelRoots(definition));
            // Plan 1776: the throwaway part is an editor part, so the scene flag is the editor's while its modules run (a mod's rescale in its first step
            // takes the editor branch only then: TweakScale's StandardPartScaler.DoFirstUpdate moves the attach nodes with the editor flag and not otherwise).
            HighLogic.LoadedSceneIsEditor = true;
            HighLogic.LoadedSceneIsFlight = false;
            use(host);
        }
        finally
        {
            EditorLogic.CreatingParts = null;
            HighLogic.LoadedSceneIsEditor = editorFlag;
            HighLogic.LoadedSceneIsFlight = flightFlag;
            host?.Remove(world);
        }
    }

    /// <summary>
    /// Plan 1634: the options of a choice control, or null. A stock option list gives its display names (or its option names). A mod's own control on an
    /// int field is taken as an index into a list the module counts: the field's name less a leading "current" and a trailing "Index" is the stem, and an
    /// int member "{stem}Count" or "{stem}sCount" on the module is the number of choices [H: a naming rule, not a contract; B9PartSwitch's
    /// currentSubtypeIndex and SubtypesCount follow it]. The choices are then named by number.
    /// </summary>
    private List<string>? Choices(PartModule module, BaseField field)
    {
        if (field.uiControlEditor is UI_ChooseOption option)
            return option.options is { Length: > 0 } o ? (option.display is { Length: > 0 } d && d.Length == o.Length ? d : o).ToList() : null;
        if (field.uiControlEditor is UI_FloatRange or UI_Toggle || field.FieldType != typeof(int))
            return null;
        var stem = field.name;
        if (stem.StartsWith("current", StringComparison.OrdinalIgnoreCase))
            stem = stem.Substring("current".Length);
        if (stem.EndsWith("Index", StringComparison.Ordinal))
            stem = stem.Substring(0, stem.Length - "Index".Length);
        if (stem.Length == 0)
            return null;
        foreach (var name in new[] { stem + "Count", stem + "sCount" })
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.IgnoreCase;
            object? count = null;
            if (module.GetType().GetProperty(name, Flags) is { PropertyType: var pt } p && pt == typeof(int))
                _world!.Runtime.Guard(() => count = p.GetValue(module));
            else if (module.GetType().GetField(name, Flags) is { FieldType: var ft } fi && ft == typeof(int))
                count = fi.GetValue(module);
            if (count is int n && n > 0)
                return Enumerable.Range(0, n).Select(i => (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        }
        return null;
    }

    /// <summary>Plan 1616: the editor's sliders and switches of a part's DLL modules (id <c>configIndex:f:field</c>, as the flight's).</summary>
    private List<(PartModule Module, BaseField Base, ExternalField Field)> EditorControls(NativePartHost host)
    {
        var list = new List<(PartModule, BaseField, ExternalField)>();
        foreach (var (m, index) in host.Modules)
        {
            // Plan 1778: a module its own isEnabled turns off shows no fields (a Procedural Parts tank's inactive shape modules, Cone, Pill, Polygon, beside the one its shape is).
            if (!m.isEnabled)
                continue;
            foreach (var f in m.Fields)
            {
                if (!f.guiActiveEditor || !f.PeriapsisDeclaredControl || (f.uiControlEditor.scene & UI_Scene.Editor) == 0 || !f.uiControlEditor.controlEnabled)
                    continue;
                // Plan 1776: a typed number (KSP's UI_FloatEdit, Procedural Parts' diameter and length) is a slider over its own range, as a float range is.
                if (f.uiControlEditor is UI_FloatEdit floatEdit)
                {
                    object? typed = null;
                    _world!.Runtime.Guard(() => typed = f.GetValue(m));
                    if (typed is IConvertible number && typed is not bool && typed is not string)
                    {
                        var v = System.Convert.ToDouble(number, System.Globalization.CultureInfo.InvariantCulture);
                        var text = typed is IFormattable x ? FieldFormat.Text(x, f.guiFormat) + (f.guiUnits ?? "") : "";
                        var (low, high, step) = FloatEditSliderOf(floatEdit);
                        // Plan 2188: an unlimited range (no finite maximum) also takes a typed number, which the slider's 20-unit stop does not limit.
                        list.Add((m, f, new ExternalField(index + ":f:" + f.name, m.moduleName, f.name, NativePart.Text(f.guiName), ExternalFieldKind.Slider, v, low, high, step, text,
                            Unbounded: !double.IsFinite(floatEdit.maxValue))));
                    }
                    continue;
                }
                // Plan 1634: a choice (a stock option list, or a mod's own control over an index) is a stepped slider over its options.
                if (f.uiControlEditor is not (UI_FloatRange or UI_Toggle))
                {
                    if (Choices(m, f) is not { Count: > 0 } choices)
                        continue;
                    object? at = null;
                    _world!.Runtime.Guard(() => at = f.GetValue(m));
                    var pick = at is int i ? i : at is string s && f.uiControlEditor is UI_ChooseOption co ? System.Array.IndexOf(co.options ?? System.Array.Empty<string>(), s) : 0;
                    list.Add((m, f, new ExternalField(index + ":f:" + f.name, m.moduleName, f.name, NativePart.Text(f.guiName), ExternalFieldKind.Choice,
                        pick, 0, choices.Count - 1, 1, pick >= 0 && pick < choices.Count ? NativePart.Text(choices[pick]) : "", null, choices.Select(NativePart.Text).ToList())));
                    continue;
                }
                object? value = null;
                _world!.Runtime.Guard(() => value = f.GetValue(m));
                var id = index + ":f:" + f.name;
                var label = NativePart.Text(f.guiName);
                if (f.uiControlEditor is UI_Toggle toggle)
                {
                    var on = value is bool b ? b : value is IConvertible c && value is not string && System.Convert.ToDouble(c, System.Globalization.CultureInfo.InvariantCulture) > 0.5;
                    var words = on ? (string.IsNullOrEmpty(toggle.enabledText) ? "On" : NativePart.Text(toggle.enabledText)) : (string.IsNullOrEmpty(toggle.disabledText) ? "Off" : NativePart.Text(toggle.disabledText));
                    list.Add((m, f, new ExternalField(id, m.moduleName, f.name, label, ExternalFieldKind.Toggle, on ? 1 : 0, 0, 1, 1, words)));
                }
                else if (f.uiControlEditor is UI_FloatRange range && value is IConvertible number && value is not bool && value is not string)
                {
                    var v = System.Convert.ToDouble(number, System.Globalization.CultureInfo.InvariantCulture);
                    var text = value is IFormattable x ? FieldFormat.Text(x, f.guiFormat) + (f.guiUnits ?? "") : "";
                    var (low, high, step) = SliderOf(range);
                    list.Add((m, f, new ExternalField(id, m.moduleName, f.name, label, ExternalFieldKind.Slider, v, low, high, step, text, StopsOf(range))));
                }
            }
        }
        return list;
    }

    /// <summary>
    /// Plan 1614: the part's DLL modules as the editor sees them: one throwaway part is built in the editor state (<c>StartState.Editor</c>), its actions read
    /// and the part removed. Kept per part name. A module that runs an experiment keeps its run/reset/review as the session's (science role) <c>[H]</c>.
    /// </summary>
    public ExternalEditorPart? DescribePart(PartDefinition definition)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_described.TryGetValue(definition.Name, out var kept))
            return kept;
        LoadedLoader();
        var names = definition.SourceNode.Nodes.Where(n => n.Name == "MODULE").Select(n => n.GetValues("name") is { Count: > 0 } v ? v[0] : "").ToList();
        var supplied = names.Where(n => ResolveModule(n) is not null).Distinct(StringComparer.Ordinal).ToList();
        ExternalEditorPart? result = null;
        if (supplied.Count > 0 && !LeftOut(definition))
        {
            var world = EnsureWorld(null, null);
            var host = NativePartHost.Create(world, definition, ResolveWithCompanions, 0, Clips(definition), PartModule.StartState.Editor, null,
                world.VesselFor(EditorVesselKey, "editor"), ModelRoots(definition));
            try
            {
                if (host.Modules.Count > 0)
                {
                    var part = new NativePart(this, world, host, new ExternalPartRequest(definition, "", 0, null, false, null, null, null,
                        Array.Empty<Periapsis.Data.Science.ScienceExperimentModule>(), EditorVesselKey, "editor"), editor: true);
                    var all = supplied.Concat(supplied.Select(Periapsis.Data.Parts.Modules.ModuleFamilies.Resolve)).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal).ToList();
                    result = new ExternalEditorPart(part.Actions(), all!, part.ReplacesPortControls) { Readouts = part.EditorReadouts() };
                }
            }
            finally
            {
                host.Remove(world);
            }
        }
        _described[definition.Name] = result;
        return result;
    }

    private readonly Dictionary<string, bool> _hasDllModule = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1614: the crafts beyond the load range as unloaded stand-in vessels (<c>loaded</c> false, no parts): each part with a DLL module gets a
    /// <c>ProtoPartSnapshot</c> whose module snapshots are the modules' saved nodes, or, for a part never loaded, its config's MODULE nodes <c>[H]</c>. A craft with
    /// no DLL module is left out. Nothing until the world exists (no addon runs before the first part).
    /// </summary>
    public void MirrorUnloaded(IReadOnlyList<ExternalUnloadedVessel> vessels)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null || _loader is null)
            return;
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var uv in vessels)
        {
            // Plan 1626: with vessel modules every part is in the snapshot (a vessel module reads the batteries too), with its resources.
            var parts = uv.Parts.Where(p => WantsWholeVessels || HasDllModule(p.Definition)).ToList();
            if (parts.Count == 0 && !WantsWholeVessels || _parts.Any(p => p.VesselKey == uv.VesselKey))
                continue;
            keep.Add(uv.VesselKey);
            // Plan 1983: a craft that left the load range keeps no loaded stand-in. Its bare parts (the whole-vessel mirror placed them only while it was
            // loaded) were never taken off, so the loaded stand-in kept its pod and stayed loaded beside the unloaded one. Emptied and dropped here.
            if (_world.TryLoadedVessel(uv.VesselKey, out var standIn))
            {
                // Plan 2312: the same object goes on as the unloaded stand-in (TAC drops a vessel it sees removed, with its crew), so its last
                // part leaving must not drop it.
                _world.BeginHoldEmpty(standIn);
                RemoveBareParts(standIn, uv.VesselKey, new HashSet<string>(StringComparer.Ordinal));
                // Plan 2318: the parts that carry a DLL module stay in the list after their bare siblings left, and the stand-in then kept its
                // loaded object while a second one was made for the same craft (two vessels listed for one key). The craft is not in the load
                // range any more, so none of its parts belongs to the stand-in: they are taken off it and their entries dropped.
                EmptyStandIn(standIn, uv.VesselKey);
                _world.EndHoldEmpty();
                _world.KeepAsUnloaded(uv.VesselKey, standIn);
            }
            var signature =string.Join("\u0001", parts.Select(p => p.PartId + "\u0002" + p.SavedState)) + "\u0003" + uv.SavedVesselState;
            var v = _world.UnloadedVessel(uv.VesselKey, uv.VesselName, signature, out var changed);
            // Plan 1965: an unknown body name (Body returns null) keeps the vessel's body; a vessel never has a null body.
            v.mainBody = _world.Body(uv.BodyName) ?? v.mainBody;
            NativeWorld.GiveMainBody(v);
            v.latitude = uv.LatitudeDeg;
            v.longitude = uv.LongitudeDeg;
            v.altitude = uv.Altitude;
            v.situation = SituationOf(uv.Situation, false);
            v.Landed = uv.Situation == VesselSituation.Landed;
            v.Splashed = uv.Situation == VesselSituation.Splashed;
            // Plan 2311 (slice B): a mod's change to the snapshots since the last write is read before they are overwritten below.
            CollectUnloadedChanges(uv.VesselKey, v.protoVessel, parts);
            CollectUnloadedCrewLosses(uv.VesselKey, v.protoVessel, uv.Parts); // plan 2324: a kill TAC made on the snapshots, read before they are written
            if (!changed)
            {
                // Plan 1626: the amounts follow the vessel's tanks each mirror (the snapshots are in the parts' order).
                var snaps = v.protoVessel.protoPartSnapshots;
                for (var i = 0; i < parts.Count && i < snaps.Count; i++)
                    foreach (var r in parts[i].Resources)
                        if (snaps[i].resources.Find(s => s.resourceName == r.Name) is { } s)
                        {
                            s.amount = r.Amount;
                            s.maxAmount = r.Max;
                            RecordUnloadedWrite(uv.VesselKey, parts[i].PartId, r.Name, r.Amount); // plan 2311 (slice B)
                        }
                MirrorUnloadedCrew(v.protoVessel, uv.VesselKey, parts, uv.Parts); // plan 2311 (slice B)
                v.crewedParts = CrewedPartCount(parts); // plan 2318
                continue;
            }
            // Plan 1625: an unloaded vessel's modules load what the vessel saved when it was last loaded.
            LoadVesselState(uv.VesselKey, uv.SavedVesselState);
            if (_pendingVesselState.Remove(uv.VesselKey, out var savedModules))
                LoadVesselModules(v, savedModules);
            v.protoVessel.protoPartSnapshots.Clear();
            uint flightId = 0;
            foreach (var p in parts)
            {
                var snapshot = new ProtoPartSnapshot { partName = p.Definition.Name, flightID = ++flightId, pVesselRef = v.protoVessel };
                // The part's loader entry with its prefab (the background-simulation mod sums partInfo.partPrefab.CrewCapacity over an unloaded vessel's parts).
                snapshot.partInfo = PartLoader.getPartInfoByName(p.Definition.Name) ?? PartLoader.getPartInfoByName(p.Definition.Name.Replace('.', '_'));
                IEnumerable<StubNode> modules;
                if (p.SavedState is { Length: > 0 } text && ConfigParser.Parse(text).File is { } file)
                    modules = file.Nodes.Where(n => n.Name == "MODULE").Select(NodeConvert.ToStub).ToList();
                else
                    modules = p.Definition.SourceNode.Nodes.Where(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } names && ResolveModule(names[0]) is not null)
                        .Select(NodeConvert.ToStub).ToList();
                foreach (var n in modules)
                    snapshot.modules.Add(new ProtoPartModuleSnapshot { moduleName = n.GetValue("name") ?? "", moduleValues = n });
                // Plan 1626: the part's resources as the vessel holds them.
                foreach (var r in p.Resources)
                {
                    snapshot.resources.Add(new ProtoPartResourceSnapshot { resourceName = r.Name, amount = r.Amount, maxAmount = r.Max });
                    RecordUnloadedWrite(uv.VesselKey, p.PartId, r.Name, r.Amount); // plan 2311 (slice B)
                }
                v.protoVessel.protoPartSnapshots.Add(snapshot);
            }
            MirrorUnloadedCrew(v.protoVessel, uv.VesselKey, parts, uv.Parts); // plan 2311 (slice B)
            v.crewedParts = CrewedPartCount(parts); // plan 2318
        }
        foreach (var gone in _world.UnloadedKeys.Where(k => !keep.Contains(k)).ToList())
            _world.DropUnloaded(gone);
        ForgetUnloadedBaselinesNotIn(keep); // plan 2311 (slice B)
    }

    /// <summary>Writes a loaded part's resources into its snapshot (amounts in place; a resource the snapshot lacks is added). No allocation when the
    /// snapshot already lists every resource.</summary>
    private static void SyncSnapshotResources(ProtoPartSnapshot snap, Part part)
    {
        foreach (var res in part.Resources)
        {
            ProtoPartResourceSnapshot? found = null;
            foreach (var s in snap.resources)
                if (s.resourceName == res.resourceName)
                {
                    found = s;
                    break;
                }
            if (found is null)
                snap.resources.Add(found = new ProtoPartResourceSnapshot { resourceName = res.resourceName });
            found.amount = res.amount;
            found.maxAmount = res.maxAmount;
        }
    }

    private bool HasDllModule(PartDefinition definition)
    {
        if (_hasDllModule.TryGetValue(definition.Name, out var has))
            return has;
        has = definition.SourceNode.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } v && ResolveModule(v[0]) is not null);
        _hasDllModule[definition.Name] = has;
        return has;
    }

    /// <summary>Plan 1614: the stand-in vessel the editor's throwaway parts are built on (never mirrored, so never stepped).</summary>
    private const string EditorVesselKey = NativeWorld.EditorVesselKey;
    private readonly Dictionary<Vessel, Dictionary<string, (double Amount, double Max)>> _totals = new();

    /// <summary>
    /// Plan 1612: a part's request for a resource (negative puts it in), answered from this step's mirror. A resource the part holds moves in the part
    /// first (and in the vessel's total); what the part cannot take or give moves in the vessel's pool (the tanks of that resource, in tank order), each
    /// clamped to what is there or the room left <c>[H]</c>. A <see cref="ResourceFlowMode.NO_FLOW"/> request stays in the part. Plan 1759: the pool takes
    /// the rest. A request used to stop at the part's own tank, so a fuel cell whose own charge was full refused its output although the craft had room.
    /// The moves are recorded for the session (<see cref="IExternalPart.TakeResourceChanges"/>): the part's own as an own change, the rest as a pool change,
    /// in that order (the session applies them in the order recorded).
    /// </summary>
    private double RequestPartResource(Part part, string name, double demand, ResourceFlowMode flowMode)
    {
        var owner = _parts.FirstOrDefault(p => p.Host.Part == part);
        if (owner is null || part.vessel is null)
            return demand;
        var totals = _totals.TryGetValue(part.vessel, out var t) ? t : null;
        var moved = 0.0;
        if (part.Resources[name] is { } own)
        {
            var inPart = Clamped(demand, own.amount, own.maxAmount);
            own.amount -= inPart;
            moved += inPart;
            if (totals is not null && totals.TryGetValue(name, out var held))
                totals[name] = (held.Item1 - inPart, held.Item2);
            if (inPart != 0)
                owner.Record(name, -inPart, true);
        }
        var rest = demand - moved;
        if (totals is not null && flowMode != ResourceFlowMode.NO_FLOW && System.Math.Abs(rest) > 1e-12)
        {
            var pool = totals.TryGetValue(name, out var sum) ? sum : (0.0, 0.0);
            var inPool = Clamped(rest, pool.Item1, pool.Item2);
            totals[name] = (pool.Item1 - inPool, pool.Item2);
            moved += inPool;
            if (inPool != 0)
                owner.Record(name, -inPool, false);
        }
        return moved;
    }

    /// <summary>What a request of <paramref name="demand"/> moves from a holder of <paramref name="amount"/> out of <paramref name="max"/> (negative puts in).</summary>
    private static double Clamped(double demand, double amount, double max) =>
        demand >= 0 ? System.Math.Min(demand, System.Math.Max(0.0, amount)) : System.Math.Max(demand, -System.Math.Max(0.0, max - amount));

    private readonly Dictionary<Vessel, (double Below, Vector3 Up)> _groundBelow = new();
    private GameObject? _terrain;

    /// <summary>The layer the original's terrain colliders are on [P]: DMagic's hammer casts with the mask of layer 15 for the surface.</summary>
    public const int TerrainLayer = 15;

    /// <summary>
    /// Plan 1615: a ray cast against the ground of the nearest loaded landed vessel: a plane through the point <see cref="ExternalVesselState.GroundBelowMetres"/>
    /// below the vessel, square to the local up there [H] (flat within the few metres a part's ray reaches; terrain slope is not seen). The parts are posed in
    /// the vessel's own frame (its object is not turned), so the up is the session's <see cref="ExternalVesselState.UpInVessel"/> as is (the pose frame). Only a mask that includes
    /// the terrain layer hits it; the collider hit is one terrain object on that layer.
    /// </summary>
    private (float Distance, Collider Collider, Vector3 Normal)? CastAtGround(Vector3 origin, Vector3 direction, float maxDistance, int layerMask)
    {
        if ((layerMask & (1 << TerrainLayer)) == 0)
            return null;
        if (_surfaceHeight is not null && _surfaceNormal is not null)
            return CastAtSurface(origin, direction, maxDistance);
        Vessel? nearest = null;
        var best = double.MaxValue;
        foreach (var (v, ground) in _groundBelow)
        {
            if (double.IsNaN(ground.Below) || v == null || !v.loaded || v.mainBody == null)
                continue;
            var d = (v.transform.position - origin).sqrMagnitude;
            if (d < best)
            {
                best = d;
                nearest = v;
            }
        }
        if (nearest is null)
            return null;
        var at = nearest.transform.position;
        var (below, poseUp) = _groundBelow[nearest];
        // Plan 2005: the vessel's transform turns with its attitude (plan 1700), so the pose-frame up is carried into the world by the vessel's rotation.
        // Used as is, the plane was square to the assembly's +Y in the world, not to the pad's up, and the turned parts met it at an angle.
        var up = nearest.transform.rotation * poseUp;
        var groundPoint = at - up * (float)below;
        var denominator = Vector3.Dot(direction, up);
        if (denominator > -1e-6f)
            return null;
        var t = Vector3.Dot(groundPoint - origin, up) / denominator;
        if (t < 0f || t > maxDistance)
            return null;
        if (_terrain == null)
        {
            _terrain = new GameObject("terrain") { layer = TerrainLayer };
            _terrain.AddComponent<Collider>();
        }
        // Plan 2140: the plane's own normal, its up (the ray comes from above: the direction's dot with up is negative), not the reversed ray.
        return (t, _terrain.GetComponent<Collider>(), up.normalized);
    }

    private Func<(double X, double Y, double Z), double?>? _surfaceHeight;
    private Func<(double X, double Y, double Z), (double X, double Y, double Z)?>? _surfaceNormal;

    /// <inheritdoc />
    public void SupplySurface(Func<(double X, double Y, double Z), double?> heightAbove, Func<(double X, double Y, double Z), (double X, double Y, double Z)?> normalAt)
    {
        _surfaceHeight = heightAbove;
        _surfaceNormal = normalAt;
    }

    /// <summary>
    /// A ray cast against the surface the flight rests things on at the place the ray reaches it (<see cref="SupplySurface"/>): the drawn ground and the pad deck,
    /// not one plane under one vessel. KIS's placement ray hit a plane under the vessel nearest the camera, so the preview sat at that plane's height wherever
    /// the pointer was, and the part the sim then rested on the real surface ended up somewhere else. The hit is found by walking along the ray to where the
    /// surface height reads zero (a few steps: the ground is nearly flat over the distance a placement reaches), the normal is the surface's there. A ray
    /// that starts below the surface, runs level or upward, or reaches it beyond <paramref name="maxDistance"/> misses.
    /// </summary>
    internal (float Distance, Collider Collider, Vector3 Normal)? CastAtSurface(Vector3 origin, Vector3 direction, float maxDistance)
    {
        var dir = direction.normalized;
        double t = 0;
        double slope = 0;
        for (var i = 0; i < 8; i++)
        {
            var p = origin + dir * (float)t;
            if (_surfaceHeight!((p.x, p.y, p.z)) is not double height)
                return null;
            if (i == 0 && height < -1e-4)
                return null;
            // Down the local up: the surface's normal is the up the ray's slope is measured against.
            var n = _surfaceNormal!((p.x, p.y, p.z)) ?? (0, 1, 0);
            slope = -(dir.x * n.X + dir.y * n.Y + dir.z * n.Z);
            if (slope < 1e-6)
                return null;
            var step = height / slope;
            t += step;
            if (t < 0 || t > maxDistance + 1.0)
                return null;
            if (System.Math.Abs(step) < 1e-3)
                break;
        }
        if (t < 0 || t > maxDistance)
            return null;
        var at = origin + dir * (float)t;
        var normal = _surfaceNormal!((at.x, at.y, at.z)) ?? (0, 1, 0);
        if (_terrain == null)
        {
            _terrain = new GameObject("terrain") { layer = TerrainLayer };
            _terrain.AddComponent<Collider>();
        }
        return ((float)t, _terrain.GetComponent<Collider>(), new Vector3((float)normal.X, (float)normal.Y, (float)normal.Z).normalized);
    }

    private (double, double) VesselResourceTotals(Part part, string name)
    {
        if (part.vessel is null)
            return (0.0, 0.0);
        if (_totals.TryGetValue(part.vessel, out var t))
            return t.TryGetValue(name, out var sum) ? sum : (0.0, 0.0);
        // Plan 1639: a vessel the host does not mirror (one a mod or a check made) holds what its parts hold.
        double amount = 0, max = 0;
        foreach (var p in part.vessel.parts)
            if (p != null)
                foreach (var r in p.Resources)
                    if (r.resourceName == name)
                    {
                        amount += r.amount;
                        max += r.maxAmount;
                    }
        return (amount, max);
    }
    private bool _flightAddonsStarted;

    /// <summary>Plan 1612: the flight-scene addons made (empty until the first step).</summary>
    public List<MonoBehaviour> FlightAddons { get; } = new();

    /// <inheritdoc />
    public bool WantsWholeVessels => _loader is { VesselModules.Count: > 0 };

    /// <summary>
    /// Plan 1642: a mod set with scenarios or flight addons wants the flight stepped even when no loaded part names its modules (the alarm clock: no
    /// craft part names it, so the flight never stepped the layer and its window and alarms never ran) [C]. Whole vessels stay plan 1625's rule:
    /// stepping every part whole for such a mod set put a second stand-in part and vessel into flights that older tests count.
    /// </summary>
    public bool WantsFlightSteps
    {
        get
        {
            var loader = LoadedLoader();
            return _flightSteps ??= loader.Scenarios.Count > 0
                || loader.Addons.Any(t => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<KSPAddon>(t, false) is { } a && NativeModLoader.StartsIn(a.startup, KSPAddon.Startup.Flight));
        }
    }

    private bool? _flightSteps;

    /// <inheritdoc />
    public void SupplyGameState(string? saveFolder, bool mapOpen)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        _saveFolder = string.IsNullOrEmpty(saveFolder) ? "default" : saveFolder;
        _mapOpen = mapOpen;
        ApplyGameState();
    }

    private string _saveFolder = "default";
    private bool _mapOpen;

    /// <summary>
    /// Plan 1688: the game's save folder as the mods see it (<c>&lt;root&gt;/saves/&lt;game&gt;/</c> beside their GameData), which in the original always
    /// exists while a game is loaded. Kerbal Actuators' servo window lists its sequence files there (<c>Directory.GetFiles</c>, published source) and
    /// threw <c>DirectoryNotFoundException</c> where that folder was missing. It is made under the mods' root (the plugin root's copy in tests, the
    /// install the mods run from in the head, where the original makes the same folder for every game) when the layer has a game folder.
    /// </summary>
    private void EnsureModSaveFolder()
    {
        if (string.IsNullOrEmpty(_saveFolder) || _saveFolder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return;
        try
        {
            Directory.CreateDirectory(Path.Combine(_installRoot, "saves", _saveFolder));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void ApplyGameState()
    {
        GameHooks.SaveFolder = _saveFolder;
        EnsureModSaveFolder();
        GameHooks.MapViewOpen = _mapOpen;
        CameraManager.PeriapsisSetMap(_mapOpen); // plan 1626: the camera mode is a field now
        ScenarioUpgradeableFacilities.PeriapsisLevels.Clear();
        foreach (var (building, level) in _facilityLevels)
            ScenarioUpgradeableFacilities.PeriapsisLevels[building] = level;
    }

    private IReadOnlyDictionary<string, int> _facilityLevels = new Dictionary<string, int>();

    /// <inheritdoc />
    public void SupplyFacilityLevels(IReadOnlyDictionary<string, int> levels)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        _facilityLevels = new Dictionary<string, int>(levels, StringComparer.Ordinal);
        ApplyGameState();
    }

    /// <summary>
    /// Plan 2360: the editor craft's crew manifest (the original's <c>ShipConstruction.ShipManifest</c>): one entry per part with its seats; the command parts'
    /// seats are filled from the roster's available crew in part order, as the original fills a new craft's pods [H: the original's choice of people].
    /// </summary>
    private static VesselCrewManifest EditorManifest(ShipConstruct ship)
    {
        var manifest = new VesselCrewManifest();
        var free = (HighLogic.CurrentGame?.CrewRoster?.Crew ?? Enumerable.Empty<ProtoCrewMember>())
            .Where(c => c != null && c.rosterStatus == ProtoCrewMember.RosterStatus.Available && c.type == ProtoCrewMember.KerbalType.Crew).ToList();
        var next = 0;
        foreach (var part in ship.parts)
        {
            if (part == null)
                continue;
            var seats = part.CrewCapacity;
            var entry = new PartCrewManifest(manifest) { PartID = part.flightID, PeriapsisSeats = seats };
            if (seats > 0 && part.FindModuleImplementing<ModuleCommand>() != null)
            {
                var crew = new ProtoCrewMember[seats];
                for (var i = 0; i < seats && next < free.Count; i++)
                    crew[i] = free[next++];
                entry.PeriapsisCrew = crew;
            }
            manifest.PartManifests.Add(entry);
        }
        return manifest;
    }

    /// <summary>Plan 1626: the stand-in vessel the editor's ship is built in (apart from the throwaway editor part's).</summary>
    private const string EditorShipVesselKey = NativeWorld.EditorShipVesselKey;

    private readonly List<NativePartHost> _shipHosts = new();

    /// <summary>
    /// Plan 2075: the editor ship's stand-ins by the craft's part id, kept across draft changes with the definition name and the signature of the saved
    /// modules they were built from. A stand-in whose part is still in the craft is reused (only its links are made again).
    /// </summary>
    private readonly Dictionary<string, (NativePartHost Host, string Definition, string Signature)> _editorHostCache = new(StringComparer.Ordinal);
    private int _editorPartIds;

    /// <summary>Plan 2075: a text that changes exactly when the saved nodes change (the modules, resources and attach nodes the craft keeps).</summary>
    private static string SavedSignature(IEnumerable<DataNode>? nodes) =>
        nodes is null ? "" : string.Join("\n", nodes.Select(SignatureOf));

    private static string SignatureOf(DataNode node) =>
        node.Name + "{" + string.Join(";", node.Children.Select(c => c is DataNode child ? SignatureOf(child) : c.ToString())) + "}";

    /// <summary>
    /// Plan 2075: takes the stand-in's links back to none before the craft links it again: the parent and children, the fuel line targets, the
    /// stack links made by <see cref="LinkAttachment"/> (its added nodes go, the configured nodes stay unlinked) and the surface link.
    /// </summary>
    private static void ResetEditorLinks(Part part)
    {
        part.parent = null;
        part.children.Clear();
        part.fuelLookupTargets.Clear();
        part.attachNodes.RemoveAll(n => n.id is not null && (n.id.StartsWith("periapsis_child_", StringComparison.Ordinal) || n.id.StartsWith("periapsis_parent_", StringComparison.Ordinal)));
        foreach (var node in part.attachNodes)
            node.attachedPart = null;
        if (part.srfAttachNode is not null)
            part.srfAttachNode.attachedPart = null;
    }

    /// <summary>
    /// A KIS item a saved container holds is loaded from its saved node (<c>ITEM</c>, <c>partName</c>); the item's icon (the inventory window's slot, made when
    /// the window opens) reads its part's icon model, which only a full prefab has. A craft opened in a new session has built none: the window's button threw a
    /// null reference in KIS's icon viewer and nothing opened. The full prefab is made here, as the drop makes it (once per definition).
    /// </summary>
    private void EnsureSavedItemPrefabs(IEnumerable<DataNode>? nodes, Func<string, PartDefinition?>? definitionOf)
    {
        if (nodes is null || definitionOf is null)
            return;
        foreach (var node in nodes)
        {
            if (node.Name == "ITEM" && node.GetValues("partName") is { Count: > 0 } names && definitionOf(names[0]) is { } item)
            {
                var avail = PartLoader.getPartInfoByName(item.Name);
                if (avail?.partPrefab is null || NativePartHost.IsLightPrefab(avail.partPrefab) || NativePartHost.NeedsIcon(avail.iconPrefab))
                    WithEditorPart(item, null, _ => { });
            }
            EnsureSavedItemPrefabs(node.Nodes, definitionOf);
        }
    }

    /// <summary>The stand-in parts of the editor's ship (for tests and the harness).</summary>
    public IReadOnlyList<NativePartHost> EditorShipParts => _shipHosts;

    /// <summary>The flight stand-in parts with DLL modules: vessel key, part id, part; for tests.</summary>
    internal IEnumerable<(string Vessel, string PartId, Part Part)> FlightParts() => _parts.Select(p => (p.VesselKey, p.PartId, p.Host.Part));

    /// <summary>
    /// Plan 1626: rebuilds <c>EditorLogic.fetch.ship</c> from the editor's craft: one stand-in part per craft part (its DLL modules and the stock stand-ins
    /// built in the editor state, loaded over by its kept MODULE nodes; its RESOURCE nodes at the editor's fill, plan 1627, else the config amount;
    /// its parent), then <c>onEditorShipModified</c> fires. A whole rebuild per change [H: the original edits the ship in place].
    /// </summary>
    public void SupplyEditorCraft(ExternalEditorCraft? craft)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        LoadedLoader();
        var world = EnsureWorld(null, null);
        if (EditorLogic.fetch == null)
            world.Runtime.Guard(() => EditorLogic.fetch = new GameObject("EditorLogic").AddComponent<EditorLogic>());
        var ship = EditorLogic.fetch!.ship;
        // Plan 2075: a part that stays in the craft with the same definition and saved modules keeps its stand-in (its modules are not created and
        // destroyed again on every draft change); only its links are made again. A part that left, or whose saved state changed, is removed.
        var wanted = craft is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : craft.Parts.Where(p => !LeftOut(p.Definition)).Select(p => p.PartId).ToHashSet(StringComparer.Ordinal);
        foreach (var key in _editorHostCache.Keys.ToList())
        {
            if (wanted.Contains(key))
                continue;
            world.Runtime.Guard(() => _editorHostCache[key].Host.Remove(world));
            _editorHostCache.Remove(key);
        }
        var reopenWindows = new List<(string PartId, string? Owner, float X, float Y)>();
        _shipHosts.Clear();
        ship.parts.Clear();
        _editorShipParts.Clear(); // plan 1763
        if (craft is not null)
        {
            ship.shipName = craft.Name;
            ship.shipFacility = craft.Hangar ? EditorFacility.SPH : EditorFacility.VAB;
            var vessel = world.VesselFor(EditorShipVesselKey, craft.Name);
            vessel.vesselName = craft.Name;
            var byId = new Dictionary<string, Part>(StringComparer.Ordinal);
            foreach (var p in craft.Parts)
            {
                if (LeftOut(p.Definition))
                    continue;
                var savedNodes = p.CraftModules?.Where(n => n.Name is "MODULE" or "RESOURCE" or SavedAttachNodeName).ToList();
                var signature = SavedSignature(savedNodes);
                NativePartHost? host = null;
                if (_editorHostCache.TryGetValue(p.PartId, out var cached) && cached.Definition == p.Definition.Name && cached.Signature == signature)
                {
                    host = cached.Host;
                    ResetEditorLinks(host.Part);
                }
                else
                {
                    if (_editorHostCache.TryGetValue(p.PartId, out var stale))
                    {
                        // Plan 2132: an inventory window the player has open stays open when the part's saved state changes (an item put in): the new part opens it again below.
                        if (KisWindowOpen(stale.Host.Part))
                        {
                            // The window's place (the module's instance id is its window id, and the new module has another): the new window is shown there.
                            var oldId = stale.Host.Part.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.GetType().Name == "ModuleKISInventory")?.GetInstanceID() ?? 0;
                            var shown = Periapsis.ModHost.Native.Gui.GuiRecorder.LastFrame.FirstOrDefault(w => w.Id == oldId && w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
                            reopenWindows.Add((p.PartId, shown?.Owner, (float)(shown?.X ?? 0), (float)(shown?.Y ?? 0)));
                        }
                        world.Runtime.Guard(() => stale.Host.Remove(world));
                        _editorHostCache.Remove(p.PartId);
                    }
                    EnsureSavedItemPrefabs(savedNodes, craft.DefinitionOf);
                    var saved = SavedForDll(p.Definition, savedNodes?.Select(NodeConvert.ToStub)); // Plan 1775
                    var flightId = (uint)++_editorPartIds;
                    world.Runtime.Guard(() => host = NativePartHost.Create(world, p.Definition, ResolveWithCompanions, flightId, Clips(p.Definition), PartModule.StartState.Editor,
                        saved, vessel, ModelRoots(p.Definition)));
                    if (host is null)
                        continue;
                    _editorHostCache[p.PartId] = (host, p.Definition.Name, signature);
                    EnsureConfigAttachNodes(host.Part, p.Definition);
                }
                if (host is null)
                    continue;
                var part = host.Part;
                // The part stands where the craft has it (in the vessel's frame, as a flight part's stand-in is posed): a procedural fairing measures its
                // payload from the parts' places, and every editor part stood at the origin.
                if (p.AssemblyPose is { } at)
                {
                    part.transform.localPosition = new Vector3((float)at.Position.X, (float)at.Position.Y, (float)at.Position.Z);
                    part.transform.localRotation = new Quaternion((float)at.Rotation.X, (float)at.Rotation.Y, (float)at.Rotation.Z, (float)at.Rotation.W);
                }
                // The editor's part has its loader entry too, as the flight's has (its cost is what KIS adds the contents' cost to).
                if (KisLoaded() && PartLoader.getPartInfoByName(p.Definition.Name.Replace('.', '_')) is { } loaderEntry)
                    part.partInfo = loaderEntry;
                foreach (var r in p.Definition.SourceNode.Nodes.Where(n => n.Name == "RESOURCE"))
                {
                    var name = r.GetValues("name") is { Count: > 0 } nv ? nv[0] : "";
                    if (name.Length == 0)
                        continue;
                    var res = part.Resources.Ensure(name, part);
                    res.maxAmount = Number(r, "maxAmount");
                    // Plan 1627: a tank the player filled in the editor carries its fill (clamped to the capacity); otherwise the config's amount.
                    res.amount = p.ResourceFills is { } fills && fills.TryGetValue(name, out var fill) ? Math.Clamp(fill, 0.0, res.maxAmount) : Number(r, "amount");
                }
                if (p.ParentIndex >= 0 && p.ParentIndex < _shipHosts.Count)
                {
                    part.parent = _shipHosts[p.ParentIndex].Part;
                    part.parent.children.Add(part);
                    LinkAttachment(part.parent, part, p.SurfaceAttached, p.ParentNodeKey, p.ChildNodeKey);
                }
                // Plan 1653: the part's stage (a mod's staging simulation fires its engines and decouplers by it).
                part.inverseStage = p.Stage;
                _shipHosts.Add(host);
                ship.parts.Add(part);
                byId[p.PartId] = part;
                _editorShipParts[p.PartId] = part; // plan 1763
            }
            // Plan 1766: every stand-in is linked now (a child's stack links are set by its own LinkAttachment above). The engine's loop does not visit an editor part,
            // so its modules get their first update here, as a throwaway editor part does (UpdateModules): a module that turns a model object off for an empty
            // attach node (KPBS's corridor) decides from the craft it was given. Once per craft change, never per frame.
            using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("mod.update-modules"))
                foreach (var host in _shipHosts)
                    UpdateModules(host);
            foreach (var (id, windowOwner, wx, wy) in reopenWindows)
                if (_editorShipParts.TryGetValue(id, out var reopened) && !KisWindowOpen(reopened))
                {
                    var module = reopened.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.GetType().Name == "ModuleKISInventory");
                    if (module != null && windowOwner is not null)
                        Periapsis.ModHost.Native.Gui.GuiRecorder.CarryPlace(windowOwner, module.GetInstanceID(), wx, wy);
                    world.Runtime.Guard(() => module?.Events["ToggleInventoryEvent"]?.Invoke());
                }
            // Plan 1653: a fuel line's target, by the editor's entry id.
            foreach (var cp in craft.Parts)
                if (cp.FuelLineTargetId is { } target && byId.TryGetValue(cp.PartId, out var line) && byId.TryGetValue(target, out var fed))
                {
                    // Plan 1659: the fed part looks up the tank the line hangs from, as the original's parts list their fuel sources [P: the flight
                    // engineer's fuel search reads a part's own lookup targets as its sources]. The line's own list stays empty (see LinkFuelLineLookups).
                    if (line.parent is { } source && !fed.fuelLookupTargets.Contains(source))
                        fed.fuelLookupTargets.Add(source);
                }
        }
        world.Runtime.Guard(() => ShipConstruction.ShipManifest = EditorManifest(ship));
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("mod.supply-fire"))
            world.Runtime.Guard(() => GameEvents.onEditorShipModified.Fire(ship));
        EditorHiddenVersion++; // plan 1763
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("mod.supply-gui"))
            GuiPass();
    }

    /// <summary>
    /// Plan 1653: links a child to its parent through attachment nodes, as the original's part tree has them [P: a staging simulation follows
    /// <c>attachNodes[].attachedPart</c> and <c>srfAttachNode</c> for fuel flow and decoupling; the node ids are ours, "top"/"bottom" by position is not
    /// known here, so a stack link is one node on each side named after the other part [H]).
    /// </summary>
    private static void LinkAttachment(Part parent, Part child, bool surface, string? parentNodeKey = null, string? childNodeKey = null)
    {
        if (surface)
        {
            child.srfAttachNode.owner = child;
            child.srfAttachNode.attachedPart = parent;
            child.attachMode = AttachModes.SRF_ATTACH;
            return;
        }
        child.attachMode = AttachModes.STACK;
        // Plan 1713: a link the craft names by its config nodes uses those nodes, so a decoupler's explosiveNodeID ("top") finds the node it fires.
        if (NamedStackNode(parent, parentNodeKey) is { attachedPart: null } parentNode && NamedStackNode(child, childNodeKey) is { attachedPart: null } childNode)
        {
            parentNode.attachedPart = child;
            childNode.attachedPart = parent;
            return;
        }
        parent.attachNodes.Add(new AttachNode { id = "periapsis_child_" + child.flightID, owner = parent, attachedPart = child, nodeType = AttachNode.NodeType.Stack });
        child.attachNodes.Add(new AttachNode { id = "periapsis_parent_" + parent.flightID, owner = child, attachedPart = parent, nodeType = AttachNode.NodeType.Stack });
    }

    /// <summary>
    /// Plan 1713: the part's configured stack nodes, named as the original names them (<c>node_stack_top</c> is <c>top</c>, the id a decoupler's
    /// <c>explosiveNodeID</c> names), unlinked until a craft link attaches them. The surface node stays the stand-in's <c>srfAttachNode</c>.
    /// </summary>
    internal static void EnsureConfigAttachNodes(Part part, PartDefinition definition)
    {
        // Plan 2119 (slice 5): the part's attach rules are the config's (KIS asks whether a part may be mounted on a surface); the stand-in's defaults are not.
        if (definition.AttachRules is { Length: >= 5 } rules)
            part.attachRules = new AttachRules { stack = rules[0], srfAttach = rules[1], allowStack = rules[2], allowSrfAttach = rules[3], allowCollision = rules[4], allowRoot = definition.AllowRoot };
        // Plan 2114: the nodes as the config has them, not as the data layer's bound B9 subtype leaves them (it hides the other subtypes' nodes): a
        // B9 switcher's initialisation finds every subtype's node on the part and enables or disables them itself.
        foreach (var n in AttachmentNode.ParseUnswitched(definition))
        {
            if (!AttachmentNode.IsStackKey(n.Key))
                continue;
            var id = n.Key.Substring("node_stack_".Length);
            if (part.FindAttachNode(id) is not null)
                continue;
            part.attachNodes.Add(new AttachNode
            {
                id = id,
                owner = part,
                position = new Vector3((float)n.PosX, (float)n.PosY, (float)n.PosZ),
                orientation = new Vector3((float)n.DirX, (float)n.DirY, (float)n.DirZ),
                // Plan 1764: the config's node is the original the engine scales from (a mod's rescale reads originalPosition; it was left zero).
                originalPosition = new Vector3((float)n.PosX, (float)n.PosY, (float)n.PosZ),
                originalOrientation = new Vector3((float)n.DirX, (float)n.DirY, (float)n.DirZ),
                size = n.SizeClass ?? 1,
                nodeType = AttachNode.NodeType.Stack,
            });
        }
        // Plan 2172: the part's NODE blocks (name, transform) are attach nodes too, under the name as written (a pod's jet1, a cluster mount's Node_1;
        // node_stack_top is top). A B9 subtype's node = jet1 finds them there. The position is the model object's when the data layer read it, else the
        // part's origin: the switcher looks nodes up by id only.
        foreach (var block in TransformPlacedNodes.BlocksOf(definition))
        {
            var key = B9PartSwitch.NodeKeyOf(block.Name);
            if (!AttachmentNode.IsStackKey(key))
                continue;
            var id = key.Substring("node_stack_".Length);
            if (part.FindAttachNode(id) is not null)
                continue;
            var at = Vector3.zero;
            var up = Vector3.up;
            if (definition.DynamicNodePoints is { } points && points.TryGetValue(block.Name, out var p))
            {
                at = new Vector3((float)p.X, (float)p.Y, (float)p.Z);
                up = new Vector3((float)p.DirX, (float)p.DirY, (float)p.DirZ);
            }
            part.attachNodes.Add(new AttachNode
            {
                id = id,
                owner = part,
                position = at,
                orientation = up,
                originalPosition = at,
                originalOrientation = up,
                size = block.Size ?? 1,
                nodeType = AttachNode.NodeType.Stack,
            });
        }
    }

    /// <summary>Plan 1713: the stack node of <paramref name="part"/> named by a config key (<c>node_stack_top</c> or <c>top</c>), or null.</summary>
    private static AttachNode? NamedStackNode(Part part, string? key)
    {
        if (string.IsNullOrEmpty(key))
            return null;
        var id = key.StartsWith("node_stack_", System.StringComparison.Ordinal) ? key.Substring("node_stack_".Length) : key;
        return part.FindAttachNode(id);
    }

    internal static double Number(DataNode node, string key) =>
        node.GetValues(key) is { Count: > 0 } v && double.TryParse(v[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0.0;

    /// <summary>The node a vessel's modules are saved under, one child node per module named by its class [P: the original's vessel save has a node of this name].</summary>
    public const string VesselModulesNode = "VESSELMODULES";

    private readonly Dictionary<string, StubNode?> _pendingVesselState = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public void LoadVesselState(string vesselKey, string? text)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        StubNode? node = null;
        if (text is { Length: > 0 } && ConfigParser.Parse(text).File is { } file && file.Nodes.FirstOrDefault(n => n.Name == VesselModulesNode) is { } found)
            node = NodeConvert.ToStub(found);
        _pendingVesselState[vesselKey] = node;
    }

    /// <summary>
    /// Plan 1625: each vessel module of a stand-in vessel loads its child of <paramref name="node"/> (by class name; a module with none gets an empty node, as a
    /// new vessel's [H]).
    /// </summary>
    private void LoadVesselModules(Vessel vessel, StubNode? node)
    {
        foreach (var m in vessel.gameObject.GetComponents<VesselModule>())
        {
            var child = node?.GetNode(m.GetType().Name) ?? new StubNode(m.GetType().Name);
            _world!.Runtime.Guard(() => m.PeriapsisLoad(child));
        }
    }

    /// <inheritdoc />
    public string? SaveVesselState(string vesselKey)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null || !_world.TryLoadedVessel(vesselKey, out var vessel))
            return null;
        var modules = vessel.gameObject.GetComponents<VesselModule>();
        if (modules.Length == 0)
            return null;
        // Plan 1867: a vessel module's OnSave runs when the game saves, not on every step (Dynamic Battery Storage's clears its buffer there). The last save
        // of the vessel stands until its parts change (the step clears the cache for a modified vessel).
        if (_vesselSaves.TryGetValue(vesselKey, out var kept))
            return kept;
        var root = new StubNode(VesselModulesNode);
        foreach (var m in modules)
        {
            var child = new StubNode(m.GetType().Name);
            _world.Runtime.Guard(() => m.PeriapsisSave(child));
            root.AddNode(child);
        }
        var file = new ConfigFile();
        file.Add(NodeConvert.ToData(root));
        var text = ConfigWriter.WriteToString(file);
        _vesselSaves[vesselKey] = text;
        return text;
    }

    /// <summary>Plan 1867: the last vessel-module save of each vessel (see <see cref="SaveVesselState"/>).</summary>
    private readonly Dictionary<string, string> _vesselSaves = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1625: the parts of a vessel with no DLL module, as plain stand-in parts (name, flight id, its own resources, posed), so vessel-level code sees
    /// the whole vessel; by vessel key and part id.
    /// </summary>
    private readonly Dictionary<(string Vessel, string Part), Part> _bareParts = new();

    private uint _barePartIds = 1_000_000; // apart from the supplied parts' flight ids [H]

    private void MirrorBareParts(Vessel vessel, ExternalVesselState v)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pose in v.Parts)
        {
            present.Add(pose.PartId);
            if (_parts.Any(p => p.VesselKey == v.VesselKey && p.PartId == pose.PartId))
                continue;
            if (!_bareParts.TryGetValue((v.VesselKey, pose.PartId), out var part) || part == null)
                part = CreateBarePart(vessel, v.VesselKey, pose);
            part.transform.localPosition = new Vector3((float)pose.X, (float)pose.Y, (float)pose.Z);
            part.transform.localRotation = new Quaternion((float)pose.Qx, (float)pose.Qy, (float)pose.Qz, (float)pose.Qw);
            foreach (var res in part.Resources)
                res.amount = res.maxAmount = 0;
            if (v.PartTemperatures.TryGetValue(pose.PartId, out var kelvin))
                SetPartTemperatures(part, v, pose.PartId, kelvin); // plan 2359 (E2): the skin node where the sim has one
        }
        foreach (var r in v.PartResources)
            if (_bareParts.TryGetValue((v.VesselKey, r.PartId), out var part) && part != null)
            {
                var res = part.Resources.Ensure(r.Name, part);
                res.amount += r.Amount;
                res.maxAmount += r.Max;
            }
        RemoveBareParts(vessel, v.VesselKey, present);
    }

    /// <summary>Plan 1763: one plain stand-in part of a vessel, named and posed as its pose says (the create step of <see cref="MirrorBareParts"/>).</summary>
    private Part CreateBarePart(Vessel vessel, string vesselKey, ExternalPartPose pose)
    {
        // Plan 1872: a pose the sim gave no part name (CraftAssemblyPart.PartName "") was a part named "", which MechJeb's lookups print as " (Part)" and miss
        // every frame. It takes a name of its own from its part id, and the sim's log line names it (EditorCheck.AutopilotAscent [part-names]).
        var name = string.IsNullOrWhiteSpace(pose.PartName) ? "unnamed-" + pose.PartId : pose.PartName;
        var go = new GameObject(name);
        var part = go.AddComponent<Part>();
        part.partInfo.name = name;
        part.partInfo.title = name;
        part.partName = name;
        part.flightID = ++_barePartIds;
        part.vessel = vessel;
        part.rb = go.AddComponent<Rigidbody>(); // plan 1642: as a flight part has one
        go.transform.SetParent(vessel.transform);
        vessel.parts.Add(part);
        vessel.PeriapsisRefreshRoot(); // plan 1642
        part.crossfeedPartSet = vessel.PeriapsisJoinCrossfeed(part); // plan 1639
        part.protoPartSnapshot = new ProtoPartSnapshot { partName = name, flightID = part.flightID, pVesselRef = vessel.protoVessel, partInfo = part.partInfo, partRef = part };
        vessel.protoVessel.protoPartSnapshots.Add(part.protoPartSnapshot);
        _bareParts[(vesselKey, pose.PartId)] = part;
        return part;
    }

    /// <summary>Plan 1763: removes the plain stand-in parts of a vessel whose part ids are not in <paramref name="present"/> (the remove step of <see cref="MirrorBareParts"/>).</summary>
    /// <summary>
    /// Plan 2318: takes every part off a stand-in that becomes the unloaded stand-in of its craft: the flight parts of the key leave the flight part
    /// tree and the stand-in's list (their objects are destroyed as the bare parts are), and the root is recomputed.
    /// </summary>
    private void EmptyStandIn(Vessel vessel, string vesselKey)
    {
        foreach (var entry in _flightParts.Where(e => e.Key.Vessel == vesselKey).ToList())
        {
            _flightParts.Remove(entry.Key);
            var part = entry.Value.Part;
            if (part == null)
                continue;
            vessel.parts.Remove(part);
            _world!.Runtime.Guard(() => UnityEngine.Object.DestroyImmediate(part.gameObject));
        }
        foreach (var part in vessel.parts.ToList())
        {
            vessel.protoVessel.protoPartSnapshots.Remove(part.protoPartSnapshot);
            _world!.Runtime.Guard(() => UnityEngine.Object.DestroyImmediate(part.gameObject));
        }
        vessel.parts.Clear();
        vessel.PeriapsisRefreshRoot(); // plan 1642
        _partsVersion++;
    }

    private void RemoveBareParts(Vessel vessel, string vesselKey, ISet<string> present)
    {
        var removed = false;
        foreach (var key in _bareParts.Keys.Where(k => k.Vessel == vesselKey && !present.Contains(k.Part)).ToList())
        {
            var part = _bareParts[key];
            _bareParts.Remove(key);
            if (part == null)
                continue;
            vessel.parts.Remove(part);
            vessel.PeriapsisRefreshRoot(); // plan 1642
            vessel.protoVessel.protoPartSnapshots.Remove(part.protoPartSnapshot);
            _world!.Runtime.Guard(() => UnityEngine.Object.DestroyImmediate(part.gameObject));
            removed = true;
        }
        // Plan 1880: the parts that stayed keep no link to a bare part that left (see PartLinkPruner).
        if (removed)
            PartLinkPruner.Prune(vessel.parts);
    }

    // Plan 1763: the stack links fed to the stand-ins' attach nodes, by vessel: the links last applied (compared by reference), and the nodes the feed set
    // (cleared when the links change; a node the craft's own tree link set is kept).
    private readonly Dictionary<string, IReadOnlyList<ExternalPartLink>> _appliedLinks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<AttachNode>> _feedNodes = new(StringComparer.Ordinal);

    /// <summary>Plan 1763: the stand-in of a part of a vessel, a flight part (its DLL module or companion) or a plain stand-in; null when there is none.</summary>
    private Part? StandInOf(string vesselKey, string partId)
    {
        if (_flightParts.TryGetValue((vesselKey, partId), out var flight))
            return flight.Part;
        return _bareParts.TryGetValue((vesselKey, partId), out var bare) && bare != null ? bare : null;
    }

    /// <summary>
    /// Plan 1763: feeds a vessel's stack links (<see cref="ExternalVesselState.PartLinks"/>, every part, a stock neighbour included) to the stand-ins' attach
    /// nodes, so a module reads <c>attachedPart</c> on its own node (KPBS's corridor: a node with a tank on it). Runs only when the link list is another object
    /// with other links; a link end with no stand-in gets a plain one (at its pose), and a plain stand-in no longer in the vessel is removed.
    /// </summary>
    private void ApplyPartLinks(Vessel vessel, ExternalVesselState v)
    {
        if (v.PartLinks is not { } links || (_appliedLinks.TryGetValue(v.VesselKey, out var applied) && ReferenceEquals(applied, links)))
            return;
        _appliedLinks[v.VesselKey] = links;
        var present = new HashSet<string>(v.Parts.Select(p => p.PartId), StringComparer.Ordinal);
        RemoveBareParts(vessel, v.VesselKey, present);
        foreach (var link in links)
            foreach (var id in new[] { link.PartId, link.OtherPartId })
                if (StandInOf(v.VesselKey, id) is null && v.Parts.FirstOrDefault(p => p.PartId == id) is { PartName: not null } pose)
                    CreateBarePart(vessel, v.VesselKey, pose);
        if (_feedNodes.Remove(v.VesselKey, out var old))
            foreach (var node in old)
                node.attachedPart = null;
        var set = new List<AttachNode>();
        foreach (var link in links)
        {
            if (StandInOf(v.VesselKey, link.PartId) is not { } own || StandInOf(v.VesselKey, link.OtherPartId) is not { } other)
                continue;
            var node = StackNodeNamed(own, link.NodeKey);
            if (node.attachedPart is null)
            {
                node.attachedPart = other;
                set.Add(node);
            }
        }
        _feedNodes[v.VesselKey] = set;
    }

    /// <summary>Plan 1763: the stack node of a part named by its config key (<c>node_stack_front</c> or <c>front</c>); added when the part has none by that id.</summary>
    private static AttachNode StackNodeNamed(Part part, string key)
    {
        var id = key.StartsWith("node_stack_", StringComparison.Ordinal) ? key.Substring("node_stack_".Length) : key;
        if (part.FindAttachNode(id) is { } existing)
            return existing;
        var node = new AttachNode { id = id, owner = part, nodeType = AttachNode.NodeType.Stack };
        part.attachNodes.Add(node);
        return node;
    }

    // Plan 1763: the stand-in parts of the editor's ship by the editor entry id (the hidden model objects of an editor part are read by it).
    private readonly Dictionary<string, Part> _editorShipParts = new(StringComparer.Ordinal);

    /// <summary>Plan 1763: bumped each time the editor's craft is taken, so an editor head re-reads its parts' hidden model objects.</summary>
    public int EditorHiddenVersion { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<string> EditorHiddenObjects(string partId) =>
        _editorShipParts.TryGetValue(partId, out var part) && part != null ? ModelObjectVisibility.HiddenNames(part) : Array.Empty<string>();

    private readonly Dictionary<string, IReadOnlyList<string>> _previewHidden = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1788: the model objects a part's DLL modules turn into depth masks, as the part-list preview and a freshly built template hide them
    /// (<see cref="ModelObjectVisibility.ConfigDepthMasks"/>, from the part's config: no stand-in is built). Kept per part name.
    /// </summary>
    public IReadOnlyList<string> PreviewHiddenObjects(PartDefinition definition)
    {
        if (_previewHidden.TryGetValue(definition.Name, out var kept))
            return kept;
        LoadedLoader();
        var names = ModelObjectVisibility.ConfigDepthMasks(definition, n => ResolveModule(n));
        if (_previewHidden.Count > 512)
            _previewHidden.Clear();
        _previewHidden[definition.Name] = names;
        return names;
    }

    /// <inheritdoc />
    public IReadOnlyList<ExternalHiddenObjects> TakeHiddenObjectChanges()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var changes = ModelObjectVisibility.TakeChanges();
        if (changes.Count == 0)
            return Array.Empty<ExternalHiddenObjects>();
        return changes.Select(c => new ExternalHiddenObjects(c.VesselKey, c.PartId, c.Names)).ToList();
    }

    /// <summary>
    /// Plan 1789: the head's text width for the canvas UI stand-in's word wrap (the font the head draws with; unset: an estimate). A head sets it once.
    /// </summary>
    public static Func<string, int, double> TextMeasure
    {
        get => Periapsis.ModHost.Native.Gui.CanvasUiRecorder.MeasureText;
        set
        {
            Periapsis.ModHost.Native.Gui.CanvasUiRecorder.MeasureText = value;
            // Plan 2023: the IMGUI windows' controls are sized by the same font, the one their text is drawn with.
            Periapsis.ModHost.Native.Gui.GuiRecorder.TextMeasure = value;
        }
    }

    /// <summary>
    /// Plan 2022: the drawing area's size (width, height) in the window coordinates. A mod window first shown at the top left is centred on it. A head sets
    /// it once; unset (no head): no window is centred.
    /// </summary>
    public static Func<(double Width, double Height)>? GuiScreenSize
    {
        get => Periapsis.ModHost.Native.Gui.GuiRecorder.ScreenSizeProvider;
        set => Periapsis.ModHost.Native.Gui.GuiRecorder.ScreenSizeProvider = value;
    }

    /// <summary>Plan 2022 (the head's harness): a step run in every GUI pass that is not a layout pass, after the mods' OnGUI, as a mod's window is drawn.</summary>
    public static void AddGuiPassStep(Action step) => Periapsis.ModHost.Native.Gui.GuiRecorder.Contributors.Add(step);

    /// <summary>Plan 2022 (the head's harness): draws a window through the stand-in's window path, see <c>GuiRecorder.DrawTestWindow</c>.</summary>
    public static (double X, double Y, double Width, double Height) DrawTestWindow(string owner, int id, double x, double y, double width, double height,
        string title, bool draggable, string label)
    {
        var r = Periapsis.ModHost.Native.Gui.GuiRecorder.DrawTestWindow(owner, id, (float)x, (float)y, (float)width, (float)height, title, draggable, label);
        return (r.X, r.Y, r.Width, r.Height);
    }

    /// <summary>
    /// Plan 1789: runs <paramref name="action"/> (mod code, a stand-in's callback) with the install folder as the working folder, as every entry of this
    /// provider does. A test or a caller outside the provider's own entries uses it for code a mod runs.
    /// </summary>
    public void RunInInstallFolder(Action action)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        action();
    }

    /// <summary>
    /// Plan 1932: the session's whole external-module step runs with the install folder held: each provider call inside it nests in this scope (no second
    /// folder change), where each call used to change the folder twice on its own.
    /// </summary>
    public void HoldWorkingFolder(Action action) => RunInInstallFolder(action);

    /// <summary>Plan 1932: PERIAPSIS_MOD_LAPS=1 turns on the laps of the provider's GUI pass (read once; the frame profiler must run too).</summary>
    private static readonly bool ModLapsOn = System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_LAPS") == "1";

    /// <inheritdoc />
    /// <summary>Plan 2312: the flight's vessels that were announced to the mods (<see cref="GameEvents.onVesselCreate"/>).</summary>
    private readonly HashSet<Vessel> _announcedVessels = new();

    /// <summary>Plan 2312: the world ticks of this flight so far (the announcement starts on the second).</summary>
    private int _flightTicks;

    /// <summary>
    /// Plan 2312: the original announces a vessel when it is made (<c>GameEvents.onVesselCreate</c>), and a mod registers the vessel and its crew then (TAC's
    /// life-support controller keeps its per-vessel and per-person records that way: with no announcement it never consumed anything). The flight's vessels
    /// are announced once each, after the world's first tick, when the mods' own <c>Start</c> has run and they are listening.
    /// </summary>
    /// <summary>
    /// Plan 2312: keeps <see cref="Vessel.crewedParts"/> (the original's count of parts with crew) for each flight vessel, from the parts' own crew
    /// lists. TAC's life support reads it: a vessel with none is treated as empty and nothing is consumed for it.
    /// </summary>
    private static void RefreshCrewedParts()
    {
        foreach (var v in FlightGlobals.Vessels)
        {
            if (v is null || v.parts is null)
                continue;
            var n = 0;
            foreach (var p in v.parts)
                if (p is not null && p.protoModuleCrew is { Count: > 0 })
                    n++;
            v.crewedParts = n;
            // Plan 2312: the game's respawn option (the session's ExternalModules.MissingCrewsRespawn) is the stand-in's difficulty.
            if (HighLogic.CurrentGame?.Parameters?.Difficulty is { } difficulty)
                difficulty.MissingCrewsRespawn = Periapsis.Sim.World.ExternalModules.MissingCrewsRespawn;
            RefreshResourcePartSet(v);
        }
    }

    /// <summary>
    /// Plan 2312: the vessel's connected-resource set (the original's Vessel.resourcePartSet): the mods' resource helpers read it. Every part of a stand-in
    /// vessel is one set here [H: the original's set follows the couplings; a decoupled piece gets its own vessel]. Plan 2320: also made for a vessel the
    /// flight has not announced yet (a person who just went out, before <see cref="AnnounceFlightVessels"/>): TAC's FillEvaSuit reads it on the event.
    /// </summary>
    private static void RefreshResourcePartSet(Vessel v)
    {
        if (v is null || v.parts is null)
            return;
        var set = new HashSet<Part>();
        foreach (var p in v.parts)
            if (p is not null)
                set.Add(p);
        if (v.resourcePartSet is null || v.resourcePartSet.GetParts().Count != set.Count)
            v.resourcePartSet = new PartSet(set);
    }

    private void AnnounceFlightVessels()
    {
        // The mods' first pass runs in the world's first tick with no vessel yet known (TAC's check drops every vessel it finds with no frozen
        // crew, so a vessel known at its first pass is deleted); the announcement waits one more tick.
        if (++_flightTicks < 2)
            return;
        var flight = FlightGlobals.Vessels;
        _announcedVessels.RemoveWhere(v => !flight.Contains(v));
        foreach (var v in flight.ToList())
            if (v is not null && _announcedVessels.Add(v))
                GameEvents.onVesselCreate.Fire(v);
    }

    public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        // Plan 2081: the mods' warp ceiling lasts one step: the mods that run below ask again if they still want the warp held.
        GameHooks.ClearWarpRateCeiling();
        EnsureDropHook(); // plan 2119 (slice 4)
        SendPackMessages(vessels); // plan 2244: a vessel that went on or off rails since the last step
        // Plan 1784: the step's sections, in the frame profile (np.*); a Mark is zero and a Lap does nothing while the profiler is off.
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        DiagnosticPhase = "step: mirror";
        SyncVesselLinks(); // plan 1760: the joints' vessel links, before the vessels move
        ExpirePartWindows(); // plan 2125
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.links", ref lap);
        if (_world is null && WantsWholeVessels && vessels.Count > 0)
            EnsureWorld(null, null); // plan 1625: vessel modules run without any supplied part
        if (_world is null || vessels.Count == 0)
            return;
        var active = vessels.FirstOrDefault(v => v.Active) ?? vessels[0];
        GameHooks.UniversalTime = active.UniversalTime;
        GameHooks.WarpRate = active.WarpRate;
        Planetarium.fetch.time = active.UniversalTime;
        // Floating origin: the active vessel sits at the world's origin.
        var activeBody = active.Bodies.FirstOrDefault(b => b.Name == active.BodyName);
        var origin = activeBody is null ? active.BodyRelativePosition
            : (activeBody.Position.X + active.BodyRelativePosition.X, activeBody.Position.Y + active.BodyRelativePosition.Y, activeBody.Position.Z + active.BodyRelativePosition.Z);
        // Plan 1700: the world is the inertial frame with Y and Z swapped (NativeWorld.ToWorld), as the original's is, and every vessel, the active one
        // included, is turned by its own attitude (its parts sit under the vessel's transform as they sit in the craft). Plan 1617 made the world the
        // active vessel's assembly frame with the active vessel unrotated, so a directions a module measures from a part was right, but the world turned
        // with the craft: an autopilot's INERTIAL reference (MechJeb's circularise) stayed fixed in the craft and its attitude error froze at 158 degrees
        // while the craft turned. The turn now lives in the vessel's transform, where it belongs.
        Vector3 ToWorld((double X, double Y, double Z) d) => NativeWorld.ToWorld(d.X, d.Y, d.Z);
        Orbit.PeriapsisInertialToWorld = (x, y, z) => new Vector3d(x, z, y);
        Orbit.PeriapsisWorldToInertial = (x, y, z) => new Vector3d(x, z, y);
        if (active.Bodies.Count > 0)
            _world.MirrorBodies(active.Bodies, origin, ToWorld);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.bodies", ref lap);
        RefreshKisPartMass();
        RefreshModuleMass(); // plan 2333: a module mass the throwaway editor part could not give (a fairing side's shell)
        var personKitNow = new HashSet<string>(StringComparer.Ordinal);
        _personKitLive = personKitNow; // filled below; read by the flight between steps
        ForgetCrewOfCraftsNotIn(vessels); // plan 2311 (slice B)
        var evaOrigins = CrewOriginsBeforeStep(); // plan 2317: where each person sat before this step (read before the craft's crew is mirrored)
        foreach (var v in vessels)
        {
            var vessel = _world.VesselForLoaded(v.VesselKey, v.VesselName); // plan 2318: a craft in range takes over its unloaded stand-in
            _world.Mirror(vessel, ToView(v), v.Active);
            MirrorLoadedCrew(v, vessel); // plan 2311 (slice B): the craft's people into its stand-in parts
            // Plan 2360: the vessel's stock link is the sim's network link (a mod's comms read vessel.connection; it was never assigned, so null).
            if (v.CommLink is { } link)
            {
                vessel.connection ??= vessel.gameObject.AddComponent<CommNet.CommNetVessel>();
                vessel.connection.PeriapsisSetLink(link.Connected, link.SignalStrength, link.FirstHopName, link.FirstHopHome);
            }
            // Plan 2119: a person's stand-in vessel is an EVA vessel and its kerbal part carries the crew record and the walking state (KIS tests both).
            vessel.isEVA = v.Eva is not null;
            if (v.Eva is { } evaState)
                foreach (var p in _parts)
                    if (p.VesselKey == v.VesselKey && p.Host.Part.name == KerbalPartName)
                    {
                        ApplyEvaState(p.Host.Part, evaState);
                        CopyEvaSupplyResources(p.Host.Part); // plan 2320: the prefab's supplies, once a mod has filled it (the space centre's tick may come after the person went out)
                        if (KisInventoryOf(p) is not null)
                            personKitNow.Add(v.VesselKey); // plan 2119 (slice 8): the person has a mod's inventory
                    }
            vessel.ctrlState.mainThrottle = (float)v.MainThrottle; // plan 1615
            vessel.ctrlState.wheelThrottle = (float)v.MainThrottle; // plan 1799: a mod's wheel motor reads the wheel throttle (the craft's throttle)
            vessel.ctrlState.wheelSteer = (float)v.WheelSteer; // plan 1810: a mod's steering part (FSpartTurner) reads the wheel steer
            SetWheelBrakes(v.VesselKey, v.WheelBrake); // plan 1801: the brake key, through the mod wheel's Brakes action
            // Plan 1681: the surfaces' command (stick, trim and assist together) as the vessel's pitch, yaw and roll, so an aerodynamics mod's control
            // surfaces (which read the vessel's ctrlState) deflect with ours. Signs: SurfaceSigns, measured (plan 1681 Outcome).
            vessel.ctrlState.pitch = (float)System.Math.Clamp(SurfaceSigns.Pitch * v.SurfaceCommand.Pitch, -1.0, 1.0);
            vessel.ctrlState.yaw = (float)System.Math.Clamp(SurfaceSigns.Yaw * v.SurfaceCommand.Yaw, -1.0, 1.0);
            vessel.ctrlState.roll = (float)System.Math.Clamp(SurfaceSigns.Roll * v.SurfaceCommand.Roll, -1.0, 1.0);
            if (v.Active)
            {
                FlightInputHandler.state.mainThrottle = (float)v.MainThrottle; // plan 1634: the player's controls are the active vessel's (Firespitter)
                // Plan 1680: the turn rate, what an autopilot reads: the vessel-relative rate (assembly frame, the body rate through the reflecting map,
                // negated; ExternalVesselState.AssemblyAngularVelocity). Plan 1700: KSP's Vessel.angularVelocity is vessel-relative, and MechJeb's attitude
                // controller takes it without a transform, with its error in vessel axes (MJAttitudeController.cs, 2.15.4.0). So it is not turned into the
                // world: turning it sent the damping positive (0.9 rad/s in 3 s, the craft fell).
                vessel.angularVelocity = new Vector3((float)v.AngularVelocity.X, (float)v.AngularVelocity.Y, (float)v.AngularVelocity.Z);
                vessel.angularVelocityD = new Vector3d(vessel.angularVelocity.x, vessel.angularVelocity.y, vessel.angularVelocity.z);
                vessel.MOI = new Vector3((float)v.MomentOfInertia.X, (float)v.MomentOfInertia.Y, (float)v.MomentOfInertia.Z);
                // Plan 1725: the angular momentum in the same vessel frame, L = MOI * w (the inertia diagonal in that frame). MechJeb's VesselState reads
                // vessel.angularMomentum (UpdateMoIAndAngularMom) for its inertia term; the stand-in field was never assigned, so MechJeb read zero.
                vessel.angularMomentum = AngularMomentum(vessel.MOI, vessel.angularVelocity);
                // Plan 1683: the centre of mass in the vessel frame (the parts' poses are in it), for a gimbal's lever (plan 1682 sets the world one below).
                if (v.CentreOfMassAssembly is { } localCom)
                    vessel.PeriapsisLocalCoM = new Vector3((float)localCom.X, (float)localCom.Y, (float)localCom.Z);
                // Plan 1683: the stage (an autopilot's autostage compares the parts' stages with it) and the staging stack's next-stage call.
                // Plan 1686: a stage that fired (ours or a mod's request) is announced as the game does (onStageActivate with the new stage); the
                // autopilot's autostage waits on the pad for that event before it stages at all.
                // A mod's request moved the stand-in's stage ahead of ours (ListenForStaging): it is kept until ours has caught up.
                // (Ten steps with nothing pending and ours still behind: the press was refused, and ours stands.)
                _stageAheadSteps = _stageAhead is null || _stagesPending > 0 ? 0 : _stageAheadSteps + 1;
                if (_stageAhead is { } ahead && (v.CurrentStage <= ahead || v.CurrentStage < 0 || _stageAheadSteps > 10))
                    _stageAhead = null;
                if (v.CurrentStage >= 0 && v.CurrentStage != vessel.currentStage && _stageAhead is null)
                {
                    var fired = v.CurrentStage < vessel.currentStage;
                    vessel.currentStage = v.CurrentStage;
                    if (fired)
                        GameEvents.onStageActivate.Fire(v.CurrentStage); // each handler guarded by the event
                }
                ListenForStaging();
                // A rigid craft: every part's body turns at the vessel's rate (an autopilot reads it from the root part's body).
                // Plan 2171: a Rigidbody's angularVelocity is a world vector (a mod turns it with the part's world positions: the aerodynamics mod gives each part
                // the air speed of its own spot, v + w x r), and the vessel-relative rate is in the vessel's axes, which the vessel's transform turns into the world.
                // Handed over unturned, the part speeds were wrong by the craft's attitude, and a spinning craft got a torque that grew with its spin.
                var worldRate = vessel.transform.TransformDirection(vessel.angularVelocity);
                foreach (var part in vessel.parts)
                    if (part.rb != null)
                        part.rb.angularVelocity = worldRate;
                // The orbital velocity and the local directions in the world's axes (an autopilot's orbit and surface references are built on them);
                // plan 1686: a landed vessel moves with the ground (the body's turn about the inertial +Z, BodyFixedFrame.SurfaceVelocity). It was left
                // zero, and the autopilot's references built on a zero velocity were NaN on the pad (its attitude controller threw every step).
                var period = vessel.mainBody != null ? vessel.mainBody.rotationPeriod : 0.0;
                var obt = v.BodyRelativeVelocity is { } bv ? ToWorld(bv)
                    : period > 0 ? ToWorld((-2.0 * System.Math.PI / period * v.BodyRelativePosition.Y, 2.0 * System.Math.PI / period * v.BodyRelativePosition.X, 0.0))
                    : Vector3.zero;
                vessel.obt_velocity = new Vector3d(obt.x, obt.y, obt.z);
                vessel.obt_speed = vessel.obt_velocity.magnitude;
                vessel.perturbation = Perturbation(vessel, v.VesselKey); // plan 2332 (E3)
                var r = v.BodyRelativePosition;
                var rm = System.Math.Sqrt(r.X * r.X + r.Y * r.Y + r.Z * r.Z);
                if (rm > 1.0)
                {
                    // The spin axis is the inertial +Z (the longitude above is read about it); east = axis x up, north = up x east, both right-handed there.
                    (double X, double Y, double Z) upI = (r.X / rm, r.Y / rm, r.Z / rm);
                    (double X, double Y, double Z) eastI = (-upI.Y, upI.X, 0.0);
                    var em = System.Math.Sqrt(eastI.X * eastI.X + eastI.Y * eastI.Y);
                    eastI = em > 1e-9 ? (eastI.X / em, eastI.Y / em, 0.0) : (1.0, 0.0, 0.0);
                    (double X, double Y, double Z) northI = (upI.Y * eastI.Z - upI.Z * eastI.Y, upI.Z * eastI.X - upI.X * eastI.Z, upI.X * eastI.Y - upI.Y * eastI.X);
                    var e = ToWorld(eastI);
                    var n = ToWorld(northI);
                    vessel.east = new Vector3d(e.x, e.y, e.z);
                    vessel.north = new Vector3d(n.x, n.y, n.z);
                }
                // Plan 1682: and the player's stick and translation (plan 1680's pilot axes, the original's signs; the assist's share is in the vessel's
                // ctrlState, not here) [P].
                var input = v.PlayerControls;
                var state = FlightInputHandler.state;
                state.pitch = (float)input.Pitch;
                state.yaw = (float)input.Yaw;
                state.roll = (float)input.Roll;
                state.X = (float)input.X;
                state.Y = (float)input.Y;
                state.Z = (float)input.Z;
            }
            vessel.staticPressurekPa = v.StaticPressureKpa; // plan 1622
            // Plan 2332 (E3): the air temperature at the vessel (the body's temperature curve at its altitude; the background temperature out of the air),
            // and the external temperature equal to it [H: no shock heating]. The engine-solver mod builds its intake air from pressure and this
            // temperature; it was 0 K, the density P / (R T) infinite, the solver's thrust NaN, and the booster flamed out on its first powered step.
            var airTemperature = vessel.mainBody != null ? vessel.mainBody.GetTemperature(vessel.altitude) : 0.0;
            if (!(airTemperature > PhysicsGlobals.SpaceTemperature))
                airTemperature = PhysicsGlobals.SpaceTemperature;
            vessel.atmosphericTemperature = airTemperature;
            vessel.externalTemperature = airTemperature;
            // Plan 1631: the air density there (kg/m³) from that pressure and the vessel's air temperature, by the stand-in body's gas law [P]; each part
            // gets the vessel's (SmokeScreen's emission reads it).
            vessel.atmDensity = vessel.mainBody != null && v.StaticPressureKpa > 0 ? vessel.mainBody.GetDensity(v.StaticPressureKpa, vessel.externalTemperature) : 0.0;
            // Plan 2359 (slice A): our thermal flow into the vessel's flight integrators, after the density above (which reads the air temperature). The step's
            // FixedUpdate runs after this write (Step ends with the world tick). The vessel's external temperature is the shock value the heating mods read.
            if (v.ThermalFlowIn is { } thermalIn)
            {
                _thermalFlowSent[v.VesselKey] = thermalIn;
                vessel.externalTemperature = thermalIn.RecoveryKelvin;
                foreach (var integrator in vessel.gameObject.GetComponents<FlightIntegrator>())
                    WriteThermalFlow(integrator, thermalIn);
            }
            else
                _thermalFlowSent.Remove(v.VesselKey);
            // Plan 1665: the airflow as our atmosphere has it (density, Mach, surface velocity in the world's axes), so the aerodynamics mod's model reads
            // the air our own aerodynamics reads. The frame velocity carries the surface velocity (the parts' bodies stay still, Krakensbane).
            if (v.Active)
            {
                if (v.AirDensity > 0)
                    vessel.atmDensity = v.AirDensity;
                vessel.mach = v.Mach;
                var sv = v.SurfaceVelocity is { } s ? ToWorld(s) : Vector3.zero;
                vessel.srf_velocity = new Vector3d(sv.x, sv.y, sv.z);
                vessel.srfSpeed = sv.magnitude;
                Krakensbane.PeriapsisFrameVelocity = vessel.srf_velocity;
                // Plan 1682: the dynamic pressure (kPa, as the original's vessel carries it) and the centre of mass (world = the assembly frame for the
                // active vessel, plan 1617): the aerodynamics mod's control surfaces size their potential torque from both.
                vessel.dynamicPressurekPa = 0.0005 * vessel.atmDensity * vessel.srfSpeed * vessel.srfSpeed;
                if (v.CentreOfMassAssembly is { } com)
                {
                    vessel.CoM = new Vector3((float)com.X, (float)com.Y, (float)com.Z);
                    vessel.CoMD = new Vector3d(com.X, com.Y, com.Z);
                }
            }
            foreach (var part in vessel.parts)
                part.atmDensity = vessel.atmDensity;
            _flightPartCounts[v.VesselKey] = v.Parts.Count; // plan 2123: how many parts the flight's vessel has (the stand-in vessel holds only the parts with modules)
            if (WantsWholeVessels)
                MirrorBareParts(vessel, v); // plan 1625
            ApplyPartLinks(vessel, v); // plan 1763: the craft's stack links to the stand-ins' attach nodes
            if (_pendingVesselState.Remove(v.VesselKey, out var savedModules))
                LoadVesselModules(vessel, savedModules); // plan 1625: before the step, as the original loads a vessel's modules with it [P]
            // Plan 1622: a DLL engine runs when our engine on its part runs (staging or the part window lit it): ignition follows ours, so the engine
            // the sim burns and the one the mod reads are the same engine, and only ours draws propellant (GameHooks.EnginesDrawResources stays off).
            foreach (var p in _parts)
                if (p.VesselKey == v.VesselKey)
                {
                    var lit = v.IgnitedParts.Contains(p.PartId);
                    // Plan 1634: staging a part activates every module on it (OnActive) [P]; a DLL engine that is not a stock engine type (Firespitter's
                    // FSengine) is started only that way. Our sim lighting the part is the staging the layer sees; each part's modules get it once.
                    // Plan 1635: and the part becomes active, as a staged part does, so its modules' OnUpdate/OnFixedUpdate run (Firespitter's FSengine
                    // reads the throttle in OnUpdate: requestedThrottle stayed 0 while the part was never active) [P].
                    if (lit && _activated.Add(p.Host))
                    {
                        p.Host.Part.force_activate();
                        foreach (var (module, _) in p.Host.Modules)
                            if (module is not ModuleEngines)
                                _world.Runtime.Guard(module.OnActive);
                    }
                    // A multi-mode part lights only its running mode's engine (the other stays off) [P: the mode switch shuts one and starts the other].
                    // Plan 2092: the first multi-mode module of the part, found by a loop (the query allocated for every part of every vessel each step).
                    MultiModeEngine? multi = null;
                    foreach (var (module, _) in p.Host.Modules)
                        if (module is MultiModeEngine found)
                        {
                            multi = found;
                            break;
                        }
                    // Plan 2112: the mode is ours (the craft's saved choice, the player's switch): the stand-in follows it, so the mode's engine is the one that lights and its
                    // effects, heat and nozzle clips play (the stand-in kept the config's first mode whatever the sim ran).
                    multi?.PeriapsisSetMode(!v.SecondaryModeParts.Contains(p.PartId));
                    // Plan 2332 (N): the host lights and shuts an engine when what the sim asks for it changes (not every step, which overruled the mod's
                    // own refusal to ignite or its flameout); between the changes the mod's own ignition result stands.
                    foreach (var (module, _) in p.Host.Modules)
                        if (module is ModuleEngines engine)
                            SyncWantedIgnition(engine, lit && (multi is null || multi.PeriapsisRunning == engine));
                    // Plan 1686: a running engine ours finds no fuel for is flamed out (an autopilot's autostage drops a stage whose engines are).
                    // Plan 2332 (N2): the host sets the flameout only for the starvation it wrote, and a mod's own flameout stands (see SyncStarvedFlameout).
                    var starved = lit && v.StarvedParts.Contains(p.PartId);
                    foreach (var (module, _) in p.Host.Modules)
                        if (module is ModuleEngines e)
                            SyncStarvedFlameout(e, starved);
                }
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.v.engines", ref lap);
            TimeWarp.PeriapsisRefresh(); // plan 1615: after the mirror set the rate
            _groundBelow[vessel] = (v.GroundBelowMetres, new Vector3((float)v.UpInVessel.X, (float)v.UpInVessel.Y, (float)v.UpInVessel.Z).normalized);
            var body = v.Bodies.FirstOrDefault(b => b.Name == v.BodyName);
            var at = body is null ? v.BodyRelativePosition : (body.Position.X + v.BodyRelativePosition.X, body.Position.Y + v.BodyRelativePosition.Y, body.Position.Z + v.BodyRelativePosition.Z);
            vessel.transform.position = ToWorld((at.Item1 - origin.Item1, at.Item2 - origin.Item2, at.Item3 - origin.Item3));
            // Plan 2120: the active vessel's frame sits at its parts' origin (its parts are posed from it as they are in the assembly), the sim's position is the
            // centre of mass. Another vessel's parts would be that much off from where they are against the active vessel's (a hook hanging from a winch was
            // 2 m from where it hung), so another vessel's frame moves by the difference of the two centres, as they are turned into the world.
            if (!v.Active && v.PartsCentreOfMassAssembly is { } ownCom && vessels.FirstOrDefault(other => other.Active) is { PartsCentreOfMassAssembly: { } activeCom } activeView)
                vessel.transform.position += ToWorld(activeView.AssemblyToInertial(activeCom)) - ToWorld(v.AssemblyToInertial(ownCom));
            // Plan 1629: the vessel's orbit from the sim's state (the orbit's elements are inertial; the solver takes the Y/Z-swapped pair), so a mod that
            // propagates it (SCANsat's scan between steps) follows the craft. Slice 12 left the stand-in orbit empty.
            var rel = v.BodyRelativePosition;
            // Plan 1725: a landed vessel has no sim velocity (BodyRelativeVelocity is null), so its orbit stayed zero on the pad and MechJeb's launch heading
            // (HeadingForLaunchInclination, read by VerticalHeadingTo before liftoff) was NaN. The ground turns with the body: its velocity relative to the
            // body's centre is the spin about the sim's +Z at 2π/period crossed with the position (SpinInWorld's convention).
            var bodyVel = v.BodyRelativeVelocity ?? (vessel.mainBody is { } spinBody ? LandedBodyVelocity(rel, spinBody.rotationPeriod) : null);
            if (bodyVel is { } vel && vessel.mainBody != null)
                vessel.orbit.UpdateFromStateVectors(new Vector3d(rel.X, rel.Z, rel.Y), new Vector3d(vel.X, vel.Z, vel.Y), vessel.mainBody, v.UniversalTime);
            // Plan 1629: the body's turn from the active vessel: its inertial direction about the spin axis less its longitude.
            if (v.Active && vessel.mainBody != null && System.Math.Abs(rel.X) + System.Math.Abs(rel.Y) > 1e-6)
                vessel.mainBody.PeriapsisSetSpin(System.Math.Atan2(rel.Y, rel.X) - v.LongitudeDeg * System.Math.PI / 180.0);
            // Plan 1700: the same turn for every vessel, the active one included (the map from the assembly frame to the world, from its two axes).
            vessel.transform.rotation = Quaternion.LookRotation(ToWorld(v.AssemblyToInertial((0, 0, 1))), ToWorld(v.AssemblyToInertial((0, 1, 0))));
            foreach (var pose in v.Parts)
                foreach (var p in _parts)
                    if (p.VesselKey == v.VesselKey && p.PartId == pose.PartId)
                        p.Host.Pose(pose);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.v.poses-state", ref lap);
            // Resources: the vessel's totals for pool requests, and each supplied part's own tanks.
            var totals = _totals.TryGetValue(vessel, out var t) ? t : _totals[vessel] = new Dictionary<string, (double, double)>(StringComparer.Ordinal);
            totals.Clear();
            foreach (var r in v.ResourceTotals)
                totals[r.Name] = (r.Amount, r.Max);
            // Plan 2320: a person on EVA keeps the supplies a mod put on the kerbal part (TAC's suit has no tank in the sim): only the resources the sim names
            // are reset here, and the sim's amounts are written below. Every other part is reset as before.
            foreach (var p in _parts)
                if (p.VesselKey == v.VesselKey)
                {
                    var onEva = v.Eva is not null && p.Host.Part.name == KerbalPartName;
                    foreach (var res in p.Host.Part.Resources)
                        if (!onEva || v.PartResources.Any(r => r.PartId == p.PartId && r.Name == res.resourceName))
                            res.amount = res.maxAmount = 0;
                }
            foreach (var r in v.PartResources)
                foreach (var p in _parts)
                    if (p.VesselKey == v.VesselKey && p.PartId == r.PartId)
                    {
                        var res = p.Host.Part.Resources.Ensure(r.Name, p.Host.Part);
                        res.amount += r.Amount;
                        res.maxAmount += r.Max;
                    }
            // Plan 2321: the sim keeps no tank for a suit's supplies, so the EVA vessel's totals are the amounts its kerbal part holds (after the writes above).
            // Without this TAC read every supply of a person outside as empty, and the suit neither drained nor killed.
            if (v.Eva is not null)
                foreach (var p in _parts)
                    if (p.VesselKey == v.VesselKey && p.Host.Part.name == KerbalPartName)
                        foreach (var res in p.Host.Part.Resources)
                            totals[res.resourceName] = (res.amount, res.maxAmount);
            // Plan 2360: the amounts just written, so a module's direct write to a tank is told from the mirror's (NativePart.TakeDirectWrites).
            foreach (var p in _parts)
                if (p.VesselKey == v.VesselKey && (v.Eva is null || p.Host.Part.name != KerbalPartName))
                    p.NoteMirroredAmounts();
            // Kerbalism follow-up: a loaded part's saved form carries its resources, as the original's snapshot does. The life-support mod met a resumed
            // vessel once as unloaded and read its habitat's air tanks from the snapshots; with none there it threw (VesselHabitatInfo.HabitatsUpdate).
            foreach (var p in _parts)
                if (p.VesselKey == v.VesselKey && p.Host.Part.protoPartSnapshot is { } snap)
                    SyncSnapshotResources(snap, p.Host.Part);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.v.resources", ref lap);
            // Plan 1614: our thermal model's temperature is what the part reads (interior and skin alike [H]: the stand-in keeps one node).
            foreach (var p in _parts)
                if (p.VesselKey == v.VesselKey && v.PartTemperatures.TryGetValue(p.PartId, out var kelvin))
                    SetPartTemperatures(p.Host.Part, v, p.PartId, kelvin); // plan 2359 (E2): the skin node where the sim has one
            // Plan 1723: the vessel's total mass, tonnes, once its parts and resources are set. Stock Vessel.totalMass is what MechJeb's VesselState
            // reads for every burn estimate (mass = vessel.totalMass, MechJeb2 VesselState.cs); the stand-in field was never assigned, so it was 0.
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.v.temps", ref lap);
            vessel.totalMass = vessel.GetTotalMass();
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.v.mass", ref lap);
        }
        FireCrewEvaEvents(vessels, evaOrigins); // plan 2317: a person going out or boarding, after the crew of both sides is mirrored
        RunPendingStarts(); // the resumed parts' last start, with every part made and posed
        StepFreeBodies(seconds); // plan 2122
        PumpTriggers(); // plan 2125: a person's reach inside a trigger (a winch connector)
        foreach (var p in _parts)
            p.Host.Part.ThermalFluxKw = 0; // heat added outside a tick (a button press) is dropped: flux is applied per physics frame [H]
        DiagnosticPhase = "step: enter flight scene";
        if (_scene is not null and not ExternalScene.Flight)
            EnterScene(ExternalScene.Flight, tick: false); // plan 1620: from the space centre or the editor, the flight's first step starts the flight scene
        else if (!_flightAddonsStarted && _scene is null)
        {
            // Plan 1612: the flight-scene addons start once the loaded vessels and their parts are in the world (the scene's load order) [P].
            // Plan 1629: a flight started with no scene before (a resumed flight, a test) enters the flight scene whole, so its scenario modules
            // (SCANsat's controller, which keeps the coverage) live too; slice 12 started only the addons here.
            EnterScene(ExternalScene.Flight, tick: false);
        }
        // Plan 1686: a vessel whose parts came or went since the last step is announced as modified (an autopilot rebuilds its engine and decoupler
        // lists on it; it kept the decouplers that left with the boosters and threw on each).
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.vessels", ref lap);
        foreach (var modified in _modifiedVessels.ToList())
            if (modified != null)
            {
                if (_loader is { FliesVessels: true })
                    modified.PeriapsisRebuildCrossfeed(); // the whole vessel's parts are stand-ins with the tree: each part's own set
                GameEvents.onVesselWasModified.Fire(modified);
            }
        // Plan 1867: a vessel whose parts changed gets its vessel modules saved again (their OnSave runs on the next state capture).
        if (_modifiedVessels.Count > 0)
            _vesselSaves.Clear();
        _modifiedVessels.Clear();
        DiagnosticPhase = "step: world tick";
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.scene-events", ref lap);
        RefreshCrewedParts(); // plan 2312
        _world.Tick(seconds);
        AnnounceFlightVessels(); // plan 2312
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.world-tick", ref lap);
        CollectAeroForces(vessels); // plan 1673
        CollectPartLoads(vessels); // plan 1794
        ProbeEngines(seconds); // plan 1856: PERIAPSIS_MODHOST_ENGINE_PROBE, off by default
        DiagnosticPhase = "step: autopilot";
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.aero", ref lap);
        RunFlyByWire(active); // plan 1680
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.autopilot", ref lap);
        DiagnosticPhase = "step: contracts";
        UpdateContracts(); // plan 1644
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.contracts", ref lap);
        _activeVesselKey = active.VesselKey;
        _cloudsDirty = true;
        _rendersDirty = true; // plan 1765
        // Plan 1619: the toolbar comes up once the flight addons have run their Start (they subscribe to its ready event there, or read Ready) [H].
        KSP.UI.Screens.ApplicationLauncher.MakeReady();
        foreach (var p in _parts)
            p.CollectHeat();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.heat", ref lap);
        DiagnosticPhase = "step: gui";
        if (_guiPassDue)
            GuiPass();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.gui", ref lap);
        DiagnosticPhase = "step: done";
    }

    private bool _guiPassDue = true;

    /// <inheritdoc />
    public void SetGuiPassDue(bool due) => _guiPassDue = due;

    /// <summary>
    /// Plan 1622: starts a DLL engine that is off, or shuts one that is on (guarded). Plan 2092: its own method, so the closure of the guarded call is
    /// allocated only when an engine is switched; written in the step's loop it was allocated for every module of every part of every vessel each step.
    /// </summary>
    private void SwitchEngine(ModuleEngines engine) => _world!.Runtime.Guard(() =>
    {
        if (!engine.EngineIgnited)
            engine.Activate();
        else
            engine.Shutdown();
    });

    /// <summary>Plan 2332 (N): what the sim asked of each engine module at the last step (cleared with its part).</summary>
    private readonly Dictionary<ModuleEngines, bool> _wantLit = new();

    /// <summary>
    /// Plan 2332 (N): lights or shuts an engine module when what the sim asks of it changes (the first sight: against its own state). Between changes the
    /// module's own ignition result stands, so a refused ignition or a flameout the mod set is not overruled at the next step.
    /// </summary>
    private void SyncWantedIgnition(ModuleEngines engine, bool wanted)
    {
        var changed = _wantLit.TryGetValue(engine, out var before) ? before != wanted : engine.EngineIgnited != wanted;
        _wantLit[engine] = wanted;
        if (changed && engine.EngineIgnited != wanted)
            SwitchEngine(engine);
    }

    /// <summary>Plan 2332 (N2): the engines whose flameout the host set for starvation (its own write, cleared when the fuel comes back; cleared with the part).</summary>
    private readonly HashSet<ModuleEngines> _hostStarved = new();

    /// <summary>
    /// Plan 1686, kept by plan 2332 (N2): a lit engine the host finds starved is flamed out, and the host clears only the flameout it set itself. A flameout the
    /// mod set stands: the solver mods flag a throttle-locked engine from its ignition tick while it burns (the overhaul's booster, slice N2), and the host no
    /// longer overwrites it each step. An engine that is not starved and not flamed out by the host is left as the mod has it.
    /// </summary>
    private void SyncStarvedFlameout(ModuleEngines engine, bool starved)
    {
        if (starved && engine.EngineIgnited)
        {
            engine.flameout = true;
            _hostStarved.Add(engine);
        }
        else if (!starved && _hostStarved.Remove(engine))
            engine.flameout = false;
    }

    private readonly Dictionary<string, ExternalAeroForces> _aeroLoads = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1673: after a tick, the forces and torques the mods put on each stepped vessel's parts (<c>Part.AddForce</c>, <c>AddForceAtPosition</c>,
    /// <c>AddTorque</c>: the aerodynamics mod's part modules apply theirs so) are taken off the parts and summed: the force, and the torque about the
    /// world origin (the active vessel's assembly origin, plan 1617) with each part's force at its position. A vessel with no force and no torque has none.
    /// Every mod's part forces count, except an engine module's own thrust: plan 2365 corrected the earlier [H] ("only the aerodynamics mod adds any").
    /// The engine solver mod applies its thrust by <c>Part.AddForceAtPosition</c> in its <c>FixedUpdate</c> (<c>modil SolverEngines.dll</c>), so the thrust
    /// reached the sim twice: as our thruster group and inside this load, which then scaled it as aerodynamics. Those forces go to
    /// <c>Part.PeriapsisEngineForce</c> (the scope <c>PeriapsisEngineForceScope.Active</c>, set by the host's send in <c>EngineRuntime</c>) and are not summed here.
    /// </summary>
    /// <summary>Plan 2062: the active vessel's per-part aero loads of the last step (kN, the host's world frame, one line a part), for the launch harness.</summary>
    public static readonly List<string> LastPartAeroLog = new();

    /// <summary>Plan 2062: the per-part log is made only when PERIAPSIS_PART_AERO_LOG=1 (a string per part per step is not free).</summary>
    public static readonly bool PartAeroLogOn = System.Environment.GetEnvironmentVariable("PERIAPSIS_PART_AERO_LOG") == "1";

    private string[]? _aeroBufferIds;
    private int _aeroBufferFlightParts = -1;
    private readonly Dictionary<Part, int> _aeroBufferIndex = new();

    /// <summary>
    /// Plan 2093: the stand-in part of each of the buffer's ids, as a map from the part to its index. Built when the session names another part list (a new id array)
    /// or the flight's parts change in number; a step in between only looks parts up.
    /// </summary>
    private Dictionary<Part, int> AeroBufferIndex(ExternalAeroPartBuffer buffer)
    {
        if (ReferenceEquals(_aeroBufferIds, buffer.PartIds) && _aeroBufferFlightParts == _flightParts.Count)
            return _aeroBufferIndex;
        _aeroBufferIds = buffer.PartIds;
        _aeroBufferFlightParts = _flightParts.Count;
        _aeroBufferIndex.Clear();
        for (var i = 0; i < buffer.PartIds.Length; i++)
            if (_flightParts.TryGetValue((buffer.VesselKey, buffer.PartIds[i]), out var entry) && entry.Part != null)
                _aeroBufferIndex[entry.Part] = i;
        return _aeroBufferIndex;
    }

    private void CollectAeroForces(IReadOnlyList<ExternalVesselState> vessels)
    {
        _aeroLoads.Clear();
        if (PartAeroLogOn)
            LastPartAeroLog.Clear();
        if (_world is null)
            return;
        foreach (var v in vessels)
        {
            var vessel = _world.VesselFor(v.VesselKey, v.VesselName);
            Vector3d force = default, torque = default;
            var any = false;
            // Plan 2066: the parts the sim overrides this step (ExternalModules.AeroPartIdsWanted), by their Part object, and their loads summed by part id;
            // the vessel's totals are the same with or without them.
            var wanted = ExternalModules.AeroPartIdsWanted;
            Dictionary<Part, string>? wantedParts = null;
            Dictionary<string, (Vector3d Force, Vector3d Torque)>? perPart = null;
            if (wanted is { Count: > 0 })
                foreach (var ((vesselKey, partId), (wantedPart, _)) in _flightParts)
                    if (vesselKey == v.VesselKey && wanted.Contains(partId))
                        (wantedParts ??= new Dictionary<Part, string>())[wantedPart] = partId;
            // Plan 2093: every part's load of the vessel the session named (ExternalModules.AeroPartBuffer), written into its arrays by part index.
            var buffer = ExternalModules.AeroPartBuffer;
            Dictionary<Part, int>? bufferIndex = null;
            if (buffer is not null && buffer.VesselKey == v.VesselKey)
            {
                bufferIndex = AeroBufferIndex(buffer);
                buffer.Clear();
                buffer.Filled = false;
            }
            // Plan 1786: the vessel's own parts (its list) rather than every Part object in the scene, which is a walk of all 4,500 objects per vessel
            // per step (the scan was most of this step's 4.6 ms). The same filter as before: a part of this vessel, active.
            foreach (var part in vessel.parts)
            {
                if (part == null || part.vessel != vessel || !part.gameObject.activeInHierarchy)
                    continue;
                var (f, t) = part.PeriapsisTakeForces();
                if (f.x * f.x + f.y * f.y + f.z * f.z + t.x * t.x + t.y * t.y + t.z * t.z < 1e-24)
                    continue;
                any = true;
                var p = part.transform.position;
                force += f;
                var momentOrigin = t + Vector3d.Cross(new Vector3d(p.x, p.y, p.z), f);
                torque += momentOrigin;
                if (bufferIndex is not null && bufferIndex.TryGetValue(part, out var slot))
                {
                    var at = slot * 3;
                    buffer!.Force[at] += f.x;
                    buffer.Force[at + 1] += f.y;
                    buffer.Force[at + 2] += f.z;
                    buffer.TorqueAboutOrigin[at] += momentOrigin.x;
                    buffer.TorqueAboutOrigin[at + 1] += momentOrigin.y;
                    buffer.TorqueAboutOrigin[at + 2] += momentOrigin.z;
                }
                if (wantedParts is not null && wantedParts.TryGetValue(part, out var wantedId))
                {
                    perPart ??= new Dictionary<string, (Vector3d Force, Vector3d Torque)>(StringComparer.Ordinal);
                    perPart[wantedId] = perPart.TryGetValue(wantedId, out var sofar)
                        ? (sofar.Force + f, sofar.Torque + momentOrigin)
                        : (f, momentOrigin);
                }
                if (PartAeroLogOn && v.Active) // plan 2062: the active vessel's per-part loads (kN, the host's world frame)
                    LastPartAeroLog.Add($"{part.name} f=({f.x:F3},{f.y:F3},{f.z:F3}) t=({t.x:F3},{t.y:F3},{t.z:F3}) p=({p.x:F2},{p.y:F2},{p.z:F2})");
            }
            // The original's forces are kilonewtons (its masses are tonnes) [C: the mod's 42.3 kN at 100 m/s read as newtons flew the plane on 0.3 kN];
            // the sim's are newtons.
            const double kN = 1000.0;
            _aeroDiagnosticVessel = (vessel, v.VesselKey, force.magnitude);
            if (any)
            {
                // Plan 1818: the stand-in world is the inertial frame with Y and Z swapped (ToWorld), not the assembly frame. The force and the torque
                // go to inertial by that swap, then to the assembly frame the sim's loads are in (the sim maps them back and negates the torque after
                // its map, as it does for every torque). The swap is a reflection, which is why the torque takes the same map.
                var fa = v.InertialToAssembly((force.x, force.z, force.y));
                var ta = v.InertialToAssembly((torque.x, torque.z, torque.y));
                force = new Vector3d(fa.X, fa.Y, fa.Z);
                torque = new Vector3d(ta.X, ta.Y, ta.Z);
            }
            // Plan 2093: the buffer's loads go through the same maps and units as the totals, in place.
            if (any && bufferIndex is not null)
            {
                var bf = buffer!.Force;
                var bt = buffer.TorqueAboutOrigin;
                for (int slot = 0, count = buffer.PartIds.Length; slot < count; slot++)
                {
                    var at = slot * 3;
                    if (bf[at] * bf[at] + bf[at + 1] * bf[at + 1] + bf[at + 2] * bf[at + 2] + bt[at] * bt[at] + bt[at + 1] * bt[at + 1] + bt[at + 2] * bt[at + 2] < 1e-24)
                        continue;
                    var bfa = v.InertialToAssembly((bf[at], bf[at + 2], bf[at + 1]));
                    var bta = v.InertialToAssembly((bt[at], bt[at + 2], bt[at + 1]));
                    bf[at] = bfa.X * kN;
                    bf[at + 1] = bfa.Y * kN;
                    bf[at + 2] = bfa.Z * kN;
                    bt[at] = bta.X * kN;
                    bt[at + 1] = bta.Y * kN;
                    bt[at + 2] = bta.Z * kN;
                }
                buffer.DynamicPressurePa = 0.5 * vessel.atmDensity * vessel.srfSpeed * vessel.srfSpeed;
                buffer.Filled = true;
            }
            // Plan 2066: the wanted parts' loads, in the same frame and units as the vessel's totals.
            Dictionary<string, ExternalPartLoad>? partLoads = null;
            if (any && perPart is not null)
            {
                partLoads = new Dictionary<string, ExternalPartLoad>(perPart.Count, StringComparer.Ordinal);
                foreach (var (partId, (pf, pt)) in perPart)
                {
                    var pfa = v.InertialToAssembly((pf.x, pf.z, pf.y));
                    var pta = v.InertialToAssembly((pt.x, pt.z, pt.y));
                    partLoads[partId] = new ExternalPartLoad((pfa.X * kN, pfa.Y * kN, pfa.Z * kN), (pta.X * kN, pta.Y * kN, pta.Z * kN));
                }
            }
            if (any)
                _aeroLoads[v.VesselKey] = new ExternalAeroForces((force.x * kN, force.y * kN, force.z * kN), (torque.x * kN, torque.y * kN, torque.z * kN),
                    0.5 * vessel.atmDensity * vessel.srfSpeed * vessel.srfSpeed)
                {
                    SurfaceAuthority = ModSurfaceAuthority(vessel, out var timeConstant),
                    SurfaceTimeConstantSeconds = timeConstant,
                    PartLoads = partLoads, // plan 2066
                };
        }
    }

    private readonly Dictionary<string, ExternalPartLoad> _partLoads = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1794: the forces the mods apply to their bodies (<c>Rigidbody.AddForce</c>, <c>AddForceAtPosition</c>, <c>AddTorque</c>: a DLL engine's thrust is
    /// so, Firespitter's <c>FSengine</c> on its thrust transform) since the last step, per vessel, in the assembly frame (N, N m about the vessel's assembly
    /// origin, as <see cref="CollectAeroForces"/> sums the parts' forces). They are a load of their own: they are not the aerodynamics, so they reach the sim
    /// whether or not the aerodynamics mod replaces ours. The stand-in body's own part is the part whose object it is on.
    /// </summary>
    private void CollectPartLoads(IReadOnlyList<ExternalVesselState> vessels)
    {
        _partLoads.Clear();
        if (_world is null)
            return;
        var pending = Rigidbody.PeriapsisTakePending();
        if (pending.Count == 0)
            return;
        var keyOf = new Dictionary<Vessel, string>();
        foreach (var v in vessels)
            if (_world.VesselFor(v.VesselKey, v.VesselName) is { } vessel)
                keyOf[vessel] = v.VesselKey;
        var sums = new Dictionary<string, (Vector3d Force, Vector3d Torque)>(StringComparer.Ordinal);
        foreach (var body in pending)
        {
            var (f, t) = body.PeriapsisTakeForces();
            RecordEngineProbeForce(body, f); // plan 1856: before the host's filters below
            if (f.x * f.x + f.y * f.y + f.z * f.z + t.x * t.x + t.y * t.y + t.z * t.z < 1e-24)
                continue;
            var part = body.GetComponent<Part>();
            if (part == null || part.vessel is not { } vessel || !keyOf.TryGetValue(vessel, out var key) || !part.gameObject.activeInHierarchy)
                continue;
            // The stand-in's world axes are the vessel's rotated: the vessel's transform maps assembly to world (its rotation is set from the assembly frame in
            // Step), so a world force and torque take its inverse rotation to the assembly frame the sim reads them in. Without it the thrust of a DLL engine
            // was read as if the craft were built along the world axes (a 19 degree nose-up pad: the thrust was 25 kN sideways to the nose).
            var origin = vessel.transform.position;
            var lever = part.transform.position - origin; // about the vessel's assembly origin, the frame CollectAeroForces sums in
            var torqueWorld = t + Vector3.Cross(lever, f);
            var forceAssembly = vessel.transform.InverseTransformDirection(f);
            var torqueAssembly = vessel.transform.InverseTransformDirection(torqueWorld);
            var force = new Vector3d(forceAssembly.x, forceAssembly.y, forceAssembly.z);
            var torque = new Vector3d(torqueAssembly.x, torqueAssembly.y, torqueAssembly.z);
            sums.TryGetValue(key, out var sum);
            sums[key] = (sum.Force + force, sum.Torque + torque);
        }
        // Kilonewtons and kilonewton metres, the original's units, to newtons and newton metres as the sim has them.
        const double kN = 1000.0;
        foreach (var (key, sum) in sums)
            _partLoads[key] = new ExternalPartLoad((sum.Force.x * kN, sum.Force.y * kN, sum.Force.z * kN), (sum.Torque.x * kN, sum.Torque.y * kN, sum.Torque.z * kN));
    }

    /// <inheritdoc />
    public ExternalPartLoad? TakePartLoad(string vesselKey) => _partLoads.TryGetValue(vesselKey, out var load) ? load : null;

    /// <summary>Plan 1799: a part whose wheel is a mod's WheelCollider (its spec from <see cref="ColliderWheelOf"/>), with the holder's values read per step.</summary>
    private sealed class WheelSpecHolder
    {
        public WheelSpec? Spec;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, WheelSpecHolder> _colliderWheels = new();

    /// <summary>
    /// Plan 1799: the wheel spec of <paramref name="definition"/> when one of its modules is a DLL's and its model has a WheelCollider (the first in
    /// depth-first order), or null. The sim's wheel contact of such a part is that collider (<see cref="WheelPartData.ColliderWheelSource"/>).
    /// </summary>
    public WheelSpec? ColliderWheelOf(PartDefinition definition)
    {
        if (_colliderWheels.TryGetValue(definition, out var held))
            return held.Spec;
        var spec = IsColliderWheelCandidate(definition) ? ColliderWheelFromModel(definition) : null;
        _colliderWheels.AddOrUpdate(definition, new WheelSpecHolder { Spec = spec });
        return spec;
    }

    /// <summary>
    /// Plan 2240: whether <paramref name="definition"/> can carry a mod's WheelCollider at all: no stock wheel module (plan 2101: a stock wheel's spec is the
    /// config's, and a mod module on a stock gear that is no wheel must not make the model's stand-in collider the wheel's drive), and one of its modules
    /// is a DLL's. Only these parts read their model. Asks the loader, so it runs on the calling thread.
    /// </summary>
    private bool IsColliderWheelCandidate(PartDefinition definition, Dictionary<string, bool>? supplied = null)
    {
        if (definition.SourceNode.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } stock && stock[0].Trim() == "ModuleWheelBase"))
            return false;
        // Plan 2240: a pass over many parts asks each module name once (the answer does not change while the loader is loaded).
        bool Supplies(string moduleName)
        {
            if (supplied is null)
                return SuppliesModule(moduleName);
            if (!supplied.TryGetValue(moduleName, out var known))
                supplied[moduleName] = known = SuppliesModule(moduleName);
            return known;
        }
        return definition.SourceNode.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } names && Supplies(names[0].Trim()));
    }

    /// <summary>
    /// Plan 2240: the spec of the first WheelCollider in the part's model, or null. Reads the model files (<see cref="ModelRoots"/>) and touches no
    /// loader state, so several parts may be read on threads of their own (<see cref="PrewarmColliderWheels"/>).
    /// </summary>
    private WheelSpec? ColliderWheelFromModel(PartDefinition definition) =>
        WheelColliderSpec.TryFind(ModelRoots(definition), out var collider, out var down, out var name)
            ? WheelColliderSpec.Build(name, collider, down)
            : null;

    /// <summary>
    /// Plan 2240: reads the wheel specs of <paramref name="definitions"/> before their first use. The session's wheel data lap called
    /// <see cref="ColliderWheelOf"/> for each part in turn, and each candidate's model was read one after another (4.7 to 5.1 s on the modded copy,
    /// 1,466 definitions). The candidate test runs here, in order; the candidates' models are then read on the thread pool, and each result is kept per
    /// definition as <see cref="ColliderWheelOf"/> would keep it. A definition already answered is left as it is.
    /// </summary>
    public void PrewarmColliderWheels(IReadOnlyList<PartDefinition> definitions)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var pending = new List<PartDefinition>();
        var supplied = new Dictionary<string, bool>(StringComparer.Ordinal);
        using (var installScope = new InstallFolderScope(_installRoot)) // one folder change for the pass (the per-call scopes nest inside it)
        {
            foreach (var definition in definitions)
            {
                if (_colliderWheels.TryGetValue(definition, out _))
                    continue;
                if (IsColliderWheelCandidate(definition, supplied))
                    pending.Add(definition);
                else
                    _colliderWheels.AddOrUpdate(definition, new WheelSpecHolder { Spec = null });
            }
        }
        var candidatesMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var specs = new WheelSpec?[pending.Count];
        Parallel.For(0, pending.Count, i => specs[i] = ColliderWheelFromModel(pending[i]));
        for (var i = 0; i < pending.Count; i++)
            _colliderWheels.AddOrUpdate(pending[i], new WheelSpecHolder { Spec = specs[i] });
        var totalMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Log?.Invoke("Info", $"wheel models: {definitions.Count} definitions, {pending.Count} candidates (candidate test {candidatesMs:F0} ms), models read in {totalMs - candidatesMs:F0} ms, {specs.Count(s => s is not null)} with a wheel collider");
    }

    private readonly Dictionary<string, bool> _wheelBrakeEngaged = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1801: the sim's brake (the Brakes group, the brake key) reaches a DLL wheel the way the original's does: through the wheel module's own Brakes
    /// action, Activate to engage and Deactivate to release (FSwheel's <c>brakesEngaged</c>; its collider's brake torque then rises toward the mod's brake
    /// torque, which <see cref="TakeWheelDrives"/> reports). Only the changes are sent.
    /// </summary>
    private void SetWheelBrakes(string vesselKey, bool engaged)
    {
        if (_wheelBrakeEngaged.TryGetValue(vesselKey, out var was) && was == engaged)
            return;
        _wheelBrakeEngaged[vesselKey] = engaged;
        using var installScope = new InstallFolderScope(_installRoot);
        using var culturePass = Periapsis.ModHost.Native.Engine.EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the wheels' events
        foreach (var ((vessel, _), (part, request)) in _flightParts)
        {
            if (vessel != vesselKey || part is null || ColliderWheelOf(request.Definition) is null)
                continue;
            // The module's own Brakes On / Brakes Off events (FSwheel's brakesOnEvent, brakesOffEvent: they set brakesEngaged). Its Brakes action does not
            // set it when invoked by the host (measured, plan 1801), so the events carry the sim's brake.
            foreach (var module in part.Modules)
                foreach (var ev in module.Events)
                    if (ev.name.IndexOf("Brake", StringComparison.OrdinalIgnoreCase) >= 0 && ev.name.IndexOf(engaged ? "On" : "Off", StringComparison.OrdinalIgnoreCase) >= 0)
                        _world?.Runtime.Guard(ev.Invoke);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ExternalWheelDrive> TakeWheelDrives(string vesselKey)
    {
        List<ExternalWheelDrive>? drives = null;
        foreach (var (key, entry) in _flightParts)
        {
            if (key.Vessel != vesselKey || entry.Part == null || ColliderWheelOf(entry.Request.Definition) is null)
                continue;
            foreach (var wheel in entry.Part.GetComponentsInChildren<WheelCollider>(true))
            {
                drives ??= new List<ExternalWheelDrive>();
                // Plan 1801: the collider's torques are kN m (plan 1484's unit); the record and the sim's wheel take N m. Read as N m the brake was 27 N.
                drives.Add(new ExternalWheelDrive(key.Part, wheel.radius, wheel.suspensionDistance, wheel.suspensionSpring.spring, wheel.suspensionSpring.damper,
                    wheel.motorTorque * 1000.0, wheel.brakeTorque * 1000.0));
                break;
            }
        }
        return drives ?? (IReadOnlyList<ExternalWheelDrive>)Array.Empty<ExternalWheelDrive>();
    }

    /// <inheritdoc />
    public void ReportWheelContacts(string vesselKey, IReadOnlyList<ExternalWheelContact> contacts)
    {
        foreach (var contact in contacts)
            if (_flightParts.TryGetValue((vesselKey, contact.PartId), out var entry) && entry.Part != null)
                foreach (var wheel in entry.Part.GetComponentsInChildren<WheelCollider>(true))
                    wheel.PeriapsisReport(contact.Grounded, (float)contact.RevolutionsPerMinute);
    }

    private (Vessel Vessel, string Key, double ForceKn)? _aeroDiagnosticVessel;

    /// <summary>
    /// Plan 1682: the time constant (s) of a mod control surface's lag when the mod does not say one: the aerodynamics mod's default <c>[H]</c>.
    /// </summary>
    public const double DefaultSurfaceTimeConstantSeconds = 0.25;

    /// <summary>
    /// Plan 1682: whether a load carries the mods' surface authority (default true). Off, the session flies by our surfaces' authority and delivers the command
    /// a tick late, as before plan 1682: settable for the before-and-after measurement only.
    /// </summary>
    public static bool ReportSurfaceAuthority { get; set; } = true;

    /// <summary>
    /// Plan 1682: the potential torque of the mods' own control modules on <paramref name="vessel"/> (<c>ITorqueProvider.GetPotentialTorque</c>, the call the
    /// original's stability assist makes; the aerodynamics mod's control surfaces answer with their lift slope, area, maximum deflection, the dynamic pressure
    /// and their arm from the vessel's centre of mass, in the reference part's axes: x pitch, y roll, z yaw, kN m [source: the mod's published
    /// <c>FARControllableSurface.GetPotentialTorque</c>]) as (pitch, yaw, roll) N m, the larger of the positive and negative sides; null when no mod module
    /// answers (the stand-ins' stock modules are our sim's, not counted). <paramref name="timeConstant"/>: the modules' lag time constant (their
    /// <c>ctrlSurfTimeConstant</c> when they have one, else <see cref="DefaultSurfaceTimeConstantSeconds"/>).
    /// </summary>
    private (double Pitch, double Yaw, double Roll)? ModSurfaceAuthority(Vessel vessel, out double timeConstant)
    {
        timeConstant = 0;
        if (!ReportSurfaceAuthority)
            return null;
        double x = 0, y = 0, z = 0;
        var any = false;
        // Plan 1968: one culture pass for the modules' guarded calls (each would change the culture twice on the launch thread, every step).
        using var culturePass = Periapsis.ModHost.Native.Engine.EngineRuntime.EnterModCulturePass();
        var stubAssembly = typeof(ITorqueProvider).Assembly;
        foreach (var part in vessel.parts)
        {
            if (part == null)
                continue;
            foreach (var module in part.Modules)
            {
                if (module is not ITorqueProvider provider || module.GetType().Assembly == stubAssembly)
                    continue;
                Vector3 pos = default, neg = default;
                if (!_world!.Runtime.Guard(() => provider.GetPotentialTorque(out pos, out neg)))
                    continue;
                any = true;
                x += System.Math.Max(System.Math.Abs(pos.x), System.Math.Abs(neg.x));
                y += System.Math.Max(System.Math.Abs(pos.y), System.Math.Abs(neg.y));
                z += System.Math.Max(System.Math.Abs(pos.z), System.Math.Abs(neg.z));
                if (timeConstant <= 0)
                    timeConstant = SurfaceTimeConstantOf(module);
            }
        }
        if (!any)
            return null;
        if (timeConstant <= 0)
            timeConstant = DefaultSurfaceTimeConstantSeconds;
        const double kN = 1000.0;
        return (x * kN, z * kN, y * kN);
    }

    /// <summary>Plan 1682: a module's <c>ctrlSurfTimeConstant</c> (field or property, instance or static, any numeric type), or 0.</summary>
    private static double SurfaceTimeConstantOf(object module)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.FlattenHierarchy;
        try
        {
            for (var t = module.GetType(); t is not null; t = t.BaseType)
            {
                object? value = t.GetField("ctrlSurfTimeConstant", all)?.GetValue(module)
                    ?? t.GetProperty("ctrlSurfTimeConstant", all)?.GetValue(module);
                if (value is not null)
                    return System.Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        catch (System.Exception)
        {
            // A getter that throws (the mod's settings not loaded) leaves the default.
        }
        return 0;
    }

    /// <summary>
    /// Plan 1673 (diagnostics, built when read): the last vessel <see cref="CollectAeroForces"/> summed: its parts, summed force, dynamic pressure, load and
    /// scene state, and the vessel modules with the aerodynamics mod's model fields that tell why it has no force (its geometry modules not ready, no
    /// model, an update queued). Found the two flight-from-editor gaps of plan 1673.
    /// </summary>
    public string AeroDiagnostic
    {
        get
        {
            if (_aeroDiagnosticVessel is not { } d || d.Vessel == null)
                return "";
            var vessel = d.Vessel;
            var modules = string.Join(",", vessel.GetComponents<VesselModule>().Select(m =>
            {
                var fields = new[] { "setup", "_vehicleAero", "_currentAeroSections", "_currentGeoModules", "geoModulesReady", "_updateQueued", "_updateRateLimiter", "_voxelCount" }
                    .Select(n => (n, f: m.GetType().GetField(n, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)))
                    .Where(x => x.f is not null)
                    .Select(x => x.n + "=" + (x.f!.GetValue(m) switch { null => "null", System.Collections.ICollection c => "#" + c.Count, var o when o.GetType().IsPrimitive => o.ToString(), _ => "set" }))
                    .ToList();
                return m.GetType().Name + (m.enabled ? "" : "(off)") + (fields.Count == 0 ? "" : "[" + string.Join(" ", fields) + "]");
            }));
            return $"{d.Key}: {vessel.parts.Count} parts, force {d.ForceKn:F2} kN, q {0.5 * vessel.atmDensity * vessel.srfSpeed * vessel.srfSpeed:F0} Pa, packed {vessel.packed}, "
                + $"loaded {vessel.loaded}, flight ready {FlightGlobals.ready}, modules {modules}";
        }
    }

    /// <inheritdoc />
    public ExternalAeroForces? TakeAeroForces(string vesselKey) => _aeroLoads.Remove(vesselKey, out var load) ? load : null;

    /// <summary>Plan 1659 (diagnostics): the part of the layer's work the main thread is in, for a watchdog that finds a stall (read from another thread).</summary>
    public volatile string DiagnosticPhase = "";

    // ---- Plan 1633: the particles mods' systems hold, read out for a head -------------------------------------------------------------------------------

    /// <summary>The most particles one cloud carries to the head (the newest are kept): a mod's system may hold 1,000 or more, which a head need not draw.</summary>
    public const int MaxParticlesPerCloud = 512;

    private readonly List<ParticleSystem> _holding = new();
    private readonly Dictionary<ParticleSystem, float[]> _cloudBuffers = new();
    private IReadOnlyList<ExternalParticleCloud> _clouds = Array.Empty<ExternalParticleCloud>();
    private bool _cloudsDirty;
    private string _activeVesselKey = "";

    /// <inheritdoc />
    public IReadOnlyList<ExternalParticleCloud> Particles()
    {
        // Plan 2085: the folder is held only for a read that has work to do. The head asks every frame and the list changes once a step; the two folder
        // changes of a frame that returned the kept list were 6 % of the main thread in a modded flight.
        if (!_cloudsDirty || _world is null)
            return _clouds;
        using var installScope = new InstallFolderScope(_installRoot);
        _cloudsDirty = false;
        ParticleSystem.PeriapsisHolding(_holding);
        if (_holding.Count == 0)
        {
            if (_clouds.Count > 0)
            {
                _clouds = Array.Empty<ExternalParticleCloud>();
                _cloudBuffers.Clear();
            }
            return _clouds;
        }
        var list = new List<ExternalParticleCloud>(_holding.Count);
        foreach (var sys in _holding)
        {
            var part = sys.GetComponentInParent<Part>();
            if (part == null)
                continue;
            NativePart? owner = null;
            foreach (var p in _parts)
                if (p.Host.Part == part)
                {
                    owner = p;
                    break;
                }
            if (owner is null)
                continue;
            var particles = sys.PeriapsisParticles;
            var count = Math.Min(particles.Count, MaxParticlesPerCloud);
            var first = particles.Count - count;
            if (!_cloudBuffers.TryGetValue(sys, out var data) || data.Length < count * ExternalParticleCloud.Stride)
                _cloudBuffers[sys] = data = new float[MaxParticlesPerCloud * ExternalParticleCloud.Stride];
            // A new array each read would be what the head compares; the buffer is per system and rewritten, so the head copies what it draws at once.
            // Both maps are affine, so each is read once per cloud as an origin and three axis images (a read walks the parent chain), not once per particle.
            var worldSpace = sys.main.simulationSpace == ParticleSystemSimulationSpace.World;
            var pt = part.transform;
            var st = sys.transform;
            var po = pt.InverseTransformPoint(Vector3.zero);
            var px = pt.InverseTransformPoint(new Vector3(1f, 0f, 0f)) - po;
            var py = pt.InverseTransformPoint(new Vector3(0f, 1f, 0f)) - po;
            var pz = pt.InverseTransformPoint(new Vector3(0f, 0f, 1f)) - po;
            var so = st.TransformPoint(Vector3.zero);
            var sx = st.TransformPoint(new Vector3(1f, 0f, 0f)) - so;
            var sy = st.TransformPoint(new Vector3(0f, 1f, 0f)) - so;
            var sz = st.TransformPoint(new Vector3(0f, 0f, 1f)) - so;
            for (var i = 0; i < count; i++)
            {
                var q = particles[first + i];
                var at = q.position;
                var world = worldSpace ? at : so + sx * at.x + sy * at.y + sz * at.z;
                var local = po + px * world.x + py * world.y + pz * world.z;
                var c = q.startColor;
                var life = q.startLifetime > 1e-6f ? Math.Clamp(q.remainingLifetime / q.startLifetime, 0f, 1f) : 1f;
                var o = i * ExternalParticleCloud.Stride;
                data[o] = local.x;
                data[o + 1] = local.y;
                data[o + 2] = local.z;
                data[o + 3] = q.startSize;
                data[o + 4] = c.r / 255f;
                data[o + 5] = c.g / 255f;
                data[o + 6] = c.b / 255f;
                data[o + 7] = c.a / 255f * life;
            }
            list.Add(new ExternalParticleCloud(owner.VesselKey, owner.VesselKey == _activeVesselKey, owner.PartId,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(sys), count, data));
        }
        foreach (var gone in _cloudBuffers.Keys.Where(k => !_holding.Contains(k)).ToList())
            _cloudBuffers.Remove(gone);
        _clouds = list;
        return _clouds;
    }

    // ---- Plan 1765: the mesh and line objects mods' code made, read out for a head ---------------------------------------------------------------------

    /// <summary>Plan 1770: whether the transform, or one between it and its part, was made by a mod's own code (<see cref="GameObject.PeriapsisModMade"/>).</summary>
    private static bool ModMadeBelow(Transform t, Transform part)
    {
        for (var c = t; c != null && !ReferenceEquals(c, part); c = c.parent)
            if (c.gameObject.PeriapsisModMade)
                return true;
        return false;
    }

    /// <summary>Plan 2124: the game's "Part Triggers" layer (21): trigger colliders that mods put on a part; no camera draws it.</summary>
    internal const int PartTriggerLayer = 21;

    private readonly List<Renderer> _renderers = new();
    private readonly Dictionary<Renderer, RenderEntry> _renderEntries = new(RendererIdentity.Instance);
    private IReadOnlyList<ExternalRenderObject> _renders = Array.Empty<ExternalRenderObject>();
    private bool _rendersDirty;

    // Plan 1944: the per-read tables of RenderObjects, kept between reads (cleared at the start of each).
    private readonly HashSet<Renderer> _renderSeen = new(RendererIdentity.Instance);
    private readonly Dictionary<Part, RenderOwner> _ownerByPart = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Transform, PoseRead> _partPoses = new(ReferenceEqualityComparer.Instance);

    // Plan 2085: the part above each renderer (null: none), valid while both hierarchy counters are what they were when it was filled (ReadRenders).
    private readonly Dictionary<Renderer, Part?> _renderParts = new(RendererIdentity.Instance);
    private int _renderPartsParentVersion = -1;
    private int _renderPartsComponentVersion = -1;

    /// <summary>
    /// Plan 1944: a transform's position, rotation and local scale, read once. The transform's own world reads walk its parent chain (and a position read
    /// reads the parent's position and rotation, each of which walks again), so one <c>TransformPoint</c> costs the depth squared. The methods here are the
    /// transform's own formulas on the values read, in the same order, so a point maps to the same bits.
    /// </summary>
    private readonly struct PoseRead
    {
        private readonly Vector3 _position;
        private readonly Quaternion _rotation;
        private readonly Quaternion _inverseRotation;
        private readonly Vector3 _localScale;

        public PoseRead(Transform t)
        {
            _position = t.position;
            _rotation = t.rotation;
            _inverseRotation = Quaternion.Inverse(_rotation);
            _localScale = t.localScale;
        }

        public Vector3 TransformPoint(Vector3 p) => _position + _rotation * Vector3.Scale(_localScale, p);

        public Vector3 InverseTransformPoint(Vector3 p)
        {
            var local = _inverseRotation * (p - _position);
            return new Vector3(Divide(local.x, _localScale.x), Divide(local.y, _localScale.y), Divide(local.z, _localScale.z));
        }

        private static float Divide(float a, float b) => Math.Abs(b) < 1e-12f ? 0f : a / b;
    }

    /// <summary>Plan 1765 (diagnostics): how many times the render objects were read out again (a step found one added, removed or changed).</summary>
    public int RenderRecomputes { get; private set; }

    /// <summary>One render object as last read: the numbers it was read from (compared element by element), the arrays it held (by reference) and the record.</summary>
    private sealed class RenderEntry
    {
        public float[] Numbers = Array.Empty<float>();
        public string OwnerPart = ""; // Plan 1944: the owner's fields, compared as they are (the joined text was built for every renderer every read)
        public string OwnerVessel = "";
        public bool OwnerActive;
        public object? First;
        public object? Second;
        public object? Third; // Plan 1773: the mesh's texture coordinates (by reference), null without a texture
        public string Surface = ""; // Plan 1773: the texture's file, as written
        public float[]? Uv; // Plan 1785: the material's texture scale and offset as recorded; compared within a relative tolerance (UvWithin)
        public ExternalRenderObject Record = null!;
        public Transform[] Chain = Array.Empty<Transform>(); // Plan 1948: the renderer's transforms up to its part, and each one's revision as read
        public int[] ChainRevisions = Array.Empty<int>();
        public bool Enabled; // Plan 1948: the renderer's enabled state as read
        public Mesh? MeshRef; // Plan 1948: the mesh the record was read from (by reference)
    }

    /// <summary>
    /// Plan 1773: the file of each texture name a render object's material names, found under the install's GameData (null when none has a file: a
    /// texture a mod made from pixels, or a name the install does not ship). One lookup per name for the life of the provider.
    /// </summary>
    private readonly Dictionary<string, string?> _renderTextureFiles = new(StringComparer.Ordinal);

    private static readonly string[] RenderTextureExtensions = { ".dds", ".png", ".jpg", ".jpeg", ".tga", ".mbm" };

    /// <summary>The file of a texture by its GameData name (the url a mod's <c>GameDatabase.GetTexture</c> takes), or null.</summary>
    private string? RenderTextureFile(UnityEngine.Texture? texture)
    {
        if (texture is null || string.IsNullOrEmpty(texture.name) || Periapsis.ModHost.Native.Game.GameHooks.InstallRoot is not { } root)
            return null;
        if (_renderTextureFiles.TryGetValue(texture.name, out var known))
            return known;
        string? found = null;
        try
        {
            var stem = Path.Combine(root, "GameData", texture.name.Replace('/', Path.DirectorySeparatorChar));
            foreach (var e in RenderTextureExtensions)
                if (found is null && File.Exists(stem + e))
                    found = stem + e;
        }
        catch (ArgumentException)
        {
            found = null; // a name with characters no path has
        }
        _renderTextureFiles[texture.name] = found;
        return found;
    }

    private sealed class RendererIdentity : IEqualityComparer<Renderer>
    {
        public static readonly RendererIdentity Instance = new();

        public bool Equals(Renderer? x, Renderer? y) => ReferenceEquals(x, y);

        public int GetHashCode(Renderer obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    /// <summary>
    /// Plan 1765: a render object's numbers are the same when each differs from the last recorded one by at most a millimetre: a mod's physics
    /// (a rope's joints, a craft settling on the ground) moves its objects by fractions of a millimetre every step, which no picture shows. The
    /// record keeps the numbers it was built from, so a drift is bounded by this tolerance.
    /// </summary>
    private const float RenderTolerance = 1e-3f;

    /// <summary>Plan 1770: the tolerance also grows with the object's size: a quarter of a millimetre per metre of its length (2.5e-4 of it), so a 50 m rope is not rebuilt for a motion a 4 m rope would be.</summary>
    private const float RenderRelativeTolerance = 2.5e-4f;

    /// <summary>
    /// Plan 1785: a texture's scale and offset are compared within a relative tolerance (1e-3 of the value, at least 1e-6). A KAS cable's texture scale
    /// is its length times a factor, so it drifts by a few 1e-5 a tick while the rope settles; an exact comparison rebuilt the cable every tick at rest
    /// (13 to 22 a second, 1773 to 1783), a change the picture cannot show.
    /// </summary>
    private const float RenderUvRelativeTolerance = 1e-3f;

    private static bool UvWithin(float[]? recorded, float[]? now)
    {
        if (recorded is null || now is null)
            return recorded is null && now is null;
        for (var i = 0; i < now.Length; i++)
            if (MathF.Abs(recorded[i] - now[i]) > MathF.Max(1e-6f, RenderUvRelativeTolerance * MathF.Abs(now[i])))
                return false;
        return true;
    }

    private static bool NumbersWithin(float[] recorded, float[] now)
    {
        if (recorded.Length != now.Length)
            return false;
        var tolerance = MathF.Max(RenderTolerance, RenderRelativeTolerance * RenderExtent(now));
        for (var i = 0; i < now.Length; i++)
            if (MathF.Abs(recorded[i] - now[i]) > tolerance)
                return false;
        return true;
    }

    /// <summary>The largest length of an object's axes, or of its line from the origin to a point (numbers laid out as <c>RenderObjects</c> writes them).</summary>
    private static float RenderExtent(float[] n)
    {
        var e = MathF.Max(Length(n[3], n[4], n[5]), MathF.Max(Length(n[6], n[7], n[8]), Length(n[9], n[10], n[11])));
        for (var i = 17; i + 2 < n.Length - 2; i += 3)
            e = MathF.Max(e, Length(n[i] - n[0], n[i + 1] - n[1], n[i + 2] - n[2]));
        return e;
    }

    private static float Length(float x, float y, float z) => MathF.Sqrt(x * x + y * y + z * z);

    /// <summary>
    /// Plan 1948: the part a render object is read under, as the read takes it (the part's host transform, its id and its vessel's key). A struct: the
    /// per-read table of the parts holds no object for each part.
    /// </summary>
    internal readonly record struct RenderOwner(Part HostPart, string PartId, string VesselKey);

    /// <summary>
    /// Plan 1948: whether a render read may keep a mesh renderer's record without reading its pose and mesh again (<see cref="RenderEntryUnchanged"/>). Off,
    /// every renderer is read in full on each read: the same list either way (the cache test compares the two).
    /// </summary>
    public bool RenderReadCache { get; set; } = true;

    /// <summary>Plan 1948 (diagnostics): the mesh renderers whose record was kept without a read since the provider was made.</summary>
    public int RenderGateHits { get; private set; }

    /// <summary>
    /// Plan 1948 (diagnostics): the renderers a read looked at, and those with a part of the vessels (since the provider was made). Plan 2092: the
    /// first still counts every held renderer; the second counts only those of the read's list (<see cref="DrawnRenderers"/>), so a part's own model
    /// renderers are no longer in it.
    /// </summary>
    public int RenderCandidates { get; private set; }

    public int RenderOwned { get; private set; }

    /// <summary>Plan 1948 (diagnostics): the renderers read in full (their pose and mesh read) since the provider was made.</summary>
    public int RenderFullReads { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<ExternalRenderObject> RenderObjects()
    {
        // Plan 2085: as Particles, the folder is held only when the list is read again.
        if (!_rendersDirty || _world is null)
            return _renders;
        _rendersDirty = false;
        var lapR = ModLapsOn ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        var read = DrawnRenderers();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.render.holding", ref lapR);
        // Plan 2092: nothing to read and nothing recorded: the read below would look at no renderer, find no record to drop and return the empty list
        // it holds. The list of renderers is made from the stand-ins' own state (no mod code, no file), so the folder is not held for it.
        if (read.Count == 0 && _renderEntries.Count == 0 && _renders.Count == 0)
        {
            RenderCandidates += _renderers.Count;
            return _renders;
        }
        using var installScope = new InstallFolderScope(_installRoot);
        // Plan 1786: the owner of a part is found in a table built once per read (the first part of the list with that host part, as the scan
        // took it), not by a scan of every part for every renderer.
        var ownerByPart = _ownerByPart;
        ownerByPart.Clear();
        foreach (var p in _parts)
            if (p.Host.Part is { } hostPart)
                ownerByPart.TryAdd(hostPart, new RenderOwner(hostPart, p.PartId, p.VesselKey));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.render.owners", ref lapR);
        RenderCandidates += _renderers.Count - read.Count; // the held renderers the kept list left out are still counted as looked at
        if (lapR != 0)
        {
            Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisCountSink?.Invoke("np.render.registered", Renderer.PeriapsisRegistered);
            Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisCountSink?.Invoke("np.render.held", _renderers.Count);
            Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisCountSink?.Invoke("np.render.read-list", read.Count);
            Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisCountSink?.Invoke("np.render.list-scans", RenderListScans - _renderListScansFlushed);
            _renderListScansFlushed = RenderListScans;
        }
        _renders = ReadRenders(read, ownerByPart, _activeVesselKey);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.render.read", ref lapR);
        return _renders;
    }

    /// <summary>
    /// Plan 2092: the counters of everything the list of <see cref="DrawnRenderers"/> is made from. The list is the one a new scan gives while all eight
    /// are what they were: no transform reparented, no object switched on or off or destroyed, no component added or removed (the renderers held, each
    /// one's active state and the part above it; a destroyed part or renderer is a removed component), no renderer made, dropped or switched (the
    /// registry), no mesh's data changed and no filter given a mesh (a model object's mesh replaced), no built mesh recorded, no object's mod-made flag set.
    /// </summary>
    private readonly record struct RenderStamp(int Parents, int Active, int Components, int Renderers, int MeshData, int FilterMeshes, int BuiltMeshes, int ModMade)
    {
        public static RenderStamp Now() => new(Transform.ParentVersion, GameObject.ActiveVersion, GameObject.ComponentVersion, Renderer.PeriapsisVersion,
            Mesh.PeriapsisAnyRevision, MeshFilter.PeriapsisMeshVersion, ModelObjectVisibility.BuiltVersion, GameObject.ModMadeVersion);
    }

    private readonly List<Renderer> _drawnRenderers = new();
    private RenderStamp _drawnStamp;
    private bool _drawnValid;

    /// <summary>Plan 2092 (diagnostics): the render reads that kept the list of <see cref="DrawnRenderers"/>, and those that scanned every renderer again.</summary>
    public int RenderListKept { get; private set; }

    public int RenderListScans { get; private set; }

    private int _renderListScansFlushed;

    /// <summary>
    /// Plan 2092: the held renderers a render read can report, in the registry's order: those under a part that are a line, a model object whose mesh a mod
    /// replaced, or an object a mod made (the first tests of <see cref="ReadRenders"/>, without the owner: the owners change with the vessels and are
    /// tested by the read). Every other held renderer is skipped by the read before it touches anything, so reading this list gives the read of all of
    /// them. The list is kept while <see cref="RenderStamp"/> is unchanged: with every mod on a read walked the 2,290 renderers of the registry and looked at
    /// 2,000 of them each step to report none (the parts' own models). With <see cref="RenderReadCache"/> off every held renderer is read, as before.
    /// </summary>
    internal List<Renderer> DrawnRenderers()
    {
        if (!RenderReadCache)
        {
            _drawnValid = false;
            Renderer.PeriapsisHolding(_renderers);
            return _renderers;
        }
        if (_drawnValid && _drawnStamp == RenderStamp.Now())
        {
            RenderListKept++;
            return _drawnRenderers;
        }
        RenderListScans++;
        Renderer.PeriapsisHolding(_renderers);
        var stamp = RenderStamp.Now(); // after the registry dropped its destroyed renderers, which moves its own counter
        _drawnRenderers.Clear();
        foreach (var r in _renderers)
            if (PartAbove(r) is { } part && (r is LineRenderer || (r is MeshRenderer && ModelObjectVisibility.MeshReplaced(r)) || ModMadeBelow(r.transform, part.transform)))
                _drawnRenderers.Add(r);
        _drawnStamp = stamp;
        _drawnValid = true;
        return _drawnRenderers;
    }

    /// <summary>
    /// Plan 2085: the part above a renderer, kept while no transform was reparented and no component added or removed anywhere. The walk up the parents
    /// with a component scan at each level was 84 % of the render read (one walk per renderer per step, 0.5 ms a step for a 70-part craft). A kept part
    /// that was destroyed since (the engine's null test) is looked up again; with <see cref="RenderReadCache"/> off every call looks up.
    /// </summary>
    private Part? PartAbove(Renderer r)
    {
        if (_renderPartsParentVersion != Transform.ParentVersion || _renderPartsComponentVersion != GameObject.ComponentVersion)
        {
            _renderParts.Clear();
            _renderPartsParentVersion = Transform.ParentVersion;
            _renderPartsComponentVersion = GameObject.ComponentVersion;
        }
        Part? part = null;
        if (!RenderReadCache || !_renderParts.TryGetValue(r, out part) || (part is not null && part == null))
            _renderParts[r] = part = r.GetComponentInParent<Part>();
        return part;
    }

    /// <summary>
    /// Plan 1948: the render objects of <paramref name="renderers"/> under the owners of <paramref name="ownerByPart"/>, for the active vessel key. A mesh
    /// renderer whose read cannot have changed since its record was made keeps the record without the pose and mesh read (<see cref="RenderEntryUnchanged"/>);
    /// any other renderer is read in full, as before, and a read that finds the record still within tolerance keeps it.
    /// </summary>
    internal IReadOnlyList<ExternalRenderObject> ReadRenders(List<Renderer> renderers, Dictionary<Part, RenderOwner> ownerByPart, string activeKey)
    {
        // Plan 1944: the sets and tables of a read are kept and cleared (a read is one per step; they were rebuilt each time).
        var seen = _renderSeen;
        seen.Clear();
        var changed = false;
        var list = new List<ExternalRenderObject>(renderers.Count);
        // Plan 1944: each part's and each renderer's pose is read once per read (a read walks the parent chain, so each world read costs the depth
        // squared); the same arithmetic as the transform's own TransformPoint and InverseTransformPoint, so the numbers are the same bits.
        var partPoses = _partPoses;
        partPoses.Clear();
        var seenExisting = 0;
        var entriesBefore = _renderEntries.Count;
        foreach (var r in renderers)
        {
            RenderCandidates++;
            var part = PartAbove(r); // plan 2085: kept between reads
            if (part is null || !ownerByPart.TryGetValue(part, out var owner))
                continue;
            RenderOwned++;
            // Plan 2124: an object on the part-trigger layer is never drawn by the game's cameras (their culling mask leaves the layer out): a mod's
            // interaction collider (KAS's connector, a 1 m primitive cube with a trigger sphere on it) has a renderer that is no picture.
            if (r.gameObject.layer == PartTriggerLayer)
                continue;
            // Plan 1770: a mesh drawn here is one a mod's code made; a part's own model renderers are drawn by the head from its model already.
            // Plan 1774: except a model object whose mesh a mod gave a mesh of its own (Procedural Parts' sides and ends): the head hides the built copy of it.
            var replaced = r is MeshRenderer && ModelObjectVisibility.MeshReplaced(r);
            if (r is not LineRenderer && !replaced && !ModMadeBelow(r.transform, part.transform))
                continue;
            var active = owner.VesselKey == activeKey;
            var known = _renderEntries.TryGetValue(r, out var entry);
            // Plan 1948: a mesh renderer whose record is still the one its chain, parts and material give: no pose or mesh read.
            if (known && r is not LineRenderer && RenderReadCache && RenderEntryUnchanged(entry!, r, part, owner, active))
            {
                RenderGateHits++;
                seen.Add(r);
                seenExisting++;
                list.Add(entry!.Record);
                continue;
            }
            RenderFullReads++;
            // The object's frame in the owner part's frame: its origin and its three axes (the axes carry the object's scale).
            if (!partPoses.TryGetValue(part.transform, out var pt))
                partPoses[part.transform] = pt = new PoseRead(part.transform);
            var ot = new PoseRead(r.transform);
            var o = pt.InverseTransformPoint(ot.TransformPoint(Vector3.zero));
            var ax = pt.InverseTransformPoint(ot.TransformPoint(Vector3.right)) - o;
            var ay = pt.InverseTransformPoint(ot.TransformPoint(Vector3.up)) - o;
            var az = pt.InverseTransformPoint(ot.TransformPoint(Vector3.forward)) - o;
            // Plan 1780: the colour and the texture are read from the material the renderer draws with (its instance once a mod made one).
            var colour = r.PeriapsisMaterialInUse is { } mat && mat.color.a > 0f ? mat.color : new Color(0.7f, 0.7f, 0.7f, 1f);
            var line = r as LineRenderer;
            object? first = null, second = null, third = null;
            float[] numbers;
            var mesh = line is null ? r.gameObject.GetComponent<MeshFilter>()?.sharedMesh : null;
            // Plan 1773: a mesh's main texture is carried by its file (the head loads it), with the material's texture scale and offset and the mesh's coordinates.
            var material = r.PeriapsisMaterialInUse;
            var texturePath = line is null && material is not null ? RenderTextureFile(material.mainTexture) : null;
            float[]? uvTransform = texturePath is null || material is null
                ? null
                : new[] { material.mainTextureScale.x, material.mainTextureScale.y, material.mainTextureOffset.x, material.mainTextureOffset.y };
            var surface = texturePath ?? ""; // Plan 1785: the file by its text; the transform is compared within a tolerance (UvWithin)
            if (line is null)
            {
                if (mesh is null || mesh.vertices.Length == 0 || mesh.triangles.Length == 0)
                    continue;
                first = mesh.vertices;
                second = mesh.triangles;
                third = texturePath is null ? null : mesh.uv;
                numbers = new float[] { o.x, o.y, o.z, ax.x, ax.y, ax.z, ay.x, ay.y, ay.z, az.x, az.y, az.z, r.enabled ? 1f : 0f, colour.r, colour.g, colour.b, colour.a };
            }
            else
            {
                var points = line.PeriapsisPoints;
                if (points.Count == 0)
                    continue;
                first = line.PeriapsisPoints;
                numbers = new float[17 + 3 * points.Count + 2];
                Array.Copy(new float[] { o.x, o.y, o.z, ax.x, ax.y, ax.z, ay.x, ay.y, ay.z, az.x, az.y, az.z, r.enabled ? 1f : 0f, colour.r, colour.g, colour.b, colour.a }, numbers, 17);
                for (var i = 0; i < points.Count; i++)
                {
                    var p = line.useWorldSpace ? pt.InverseTransformPoint(points[i]) : o + ax * points[i].x + ay * points[i].y + az * points[i].z;
                    numbers[17 + 3 * i] = p.x;
                    numbers[18 + 3 * i] = p.y;
                    numbers[19 + 3 * i] = p.z;
                }
                numbers[17 + 3 * points.Count] = line.startWidth;
                numbers[18 + 3 * points.Count] = line.endWidth;
            }
            seen.Add(r);
            var key = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(r);
            if (known)
                seenExisting++;
            if (known && entry!.OwnerPart == owner.PartId && entry.OwnerVessel == owner.VesselKey && entry.OwnerActive == active
                && ReferenceEquals(entry.First, first) && ReferenceEquals(entry.Second, second) && ReferenceEquals(entry.Third, third)
                && entry.Surface == surface && UvWithin(entry.Uv, uvTransform) && NumbersWithin(entry.Numbers, numbers))
            {
                // Plan 1948: the record stands; what the next read compares against is the chain as it is now.
                if (line is null)
                    RecordChain(entry, r, part, mesh);
                list.Add(entry.Record);
                continue;
            }
            changed = true;
            if (replaced)
                ModelObjectVisibility.MarkMeshReplaced(part); // plan 1774: the head hides the built copy of the object (a new object or mesh, read once)
            var pointsCount = line?.PeriapsisPoints.Count ?? 0;
            var vertices = line is null ? new float[mesh!.vertices.Length * 3] : new float[pointsCount * 3];
            if (line is null)
            {
                // A mesh's vertices carry the object's own frame: the origin and axes map each one into the owner part's frame.
                var mv = mesh!.vertices;
                for (var i = 0; i < mv.Length; i++)
                {
                    var q = o + ax * mv[i].x + ay * mv[i].y + az * mv[i].z;
                    vertices[3 * i] = q.x;
                    vertices[3 * i + 1] = q.y;
                    vertices[3 * i + 2] = q.z;
                }
            }
            else
                Array.Copy(numbers, 17, vertices, 0, pointsCount * 3);
            float[]? widths = null;
            if (line is not null)
            {
                widths = new float[pointsCount];
                for (var i = 0; i < pointsCount; i++)
                {
                    var t = pointsCount > 1 ? (float)i / (pointsCount - 1) : 0f;
                    widths[i] = 0.5f * (line.startWidth + (line.endWidth - line.startWidth) * t);
                }
            }
            // Plan 1773: the texture coordinates, two numbers a vertex, when the mesh has one for each of its vertices.
            float[]? uvs = null;
            if (texturePath is not null && third is UnityEngine.Vector2[] uv && uv.Length == mesh!.vertices.Length)
            {
                uvs = new float[2 * uv.Length];
                for (var i = 0; i < uv.Length; i++)
                {
                    uvs[2 * i] = uv[i].x;
                    uvs[2 * i + 1] = uv[i].y;
                }
            }
            var record = new ExternalRenderObject(owner.VesselKey, active, owner.PartId, key, line is not null, vertices,
                mesh?.triangles, widths, new[] { colour.r, colour.g, colour.b, colour.a }, texturePath, uvs, uvTransform);
            var fresh = new RenderEntry
            {
                Numbers = numbers,
                OwnerPart = owner.PartId,
                OwnerVessel = owner.VesselKey,
                OwnerActive = active,
                First = first,
                Second = second,
                Third = third,
                Surface = surface,
                Uv = uvTransform,
                Record = record,
            };
            if (line is null)
                RecordChain(fresh, r, part, mesh);
            _renderEntries[r] = fresh;
            list.Add(record);
        }
        // Plan 1944: the entries no renderer of this read holds are looked for only when some entry was not seen (the seen ones are counted above).
        if (seenExisting < entriesBefore)
            foreach (var gone in _renderEntries.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _renderEntries.Remove(gone);
                changed = true;
            }
        if (!changed && list.Count == _renders.Count)
            return _renders;
        RenderRecomputes++;
        return list;
    }

    /// <summary>
    /// Plan 1948: the transforms a mesh renderer's numbers depend on, from the renderer up to its part, each with the revision it was read at. The numbers
    /// are in the part's frame, so the part's own position and turn cancel out of them (a part that moves rigidly leaves them unchanged); the part's scale
    /// stays in (the frame divides by it), so the part counts by its scale revision alone.
    /// </summary>
    private static int RevisionOf(Transform t, Transform part) => ReferenceEquals(t, part) ? t.ScaleRevision : t.Revision;

    /// <summary>Plan 1948: stores the chain of a mesh renderer's record (its transforms and their revisions now).</summary>
    private static void RecordChain(RenderEntry e, Renderer r, Part part, Mesh? mesh)
    {
        var depth = 0;
        for (var t = r.transform; t is not null; t = t.parent)
        {
            depth++;
            if (ReferenceEquals(t, part.transform))
                break;
        }
        var chain = new Transform[depth];
        var revisions = new int[depth];
        var k = 0;
        for (var t = r.transform; k < depth && t is not null; t = t.parent)
        {
            chain[k] = t;
            revisions[k] = RevisionOf(t, part.transform);
            k++;
        }
        e.Chain = chain;
        e.ChainRevisions = revisions;
        e.Enabled = r.enabled;
        e.MeshRef = mesh;
    }

    /// <summary>Plan 1948: whether every transform of the record's chain is the same one at the same revision (the record's own chain, walked again).</summary>
    private static bool ChainUnchanged(RenderEntry e, Renderer r, Part part)
    {
        var i = 0;
        for (var t = r.transform; t is not null; t = t.parent)
        {
            if (i >= e.Chain.Length || !ReferenceEquals(e.Chain[i], t) || e.ChainRevisions[i] != RevisionOf(t, part.transform))
                return false;
            i++;
            if (ReferenceEquals(t, part.transform))
                return i == e.Chain.Length;
        }
        return false;
    }

    /// <summary>
    /// Plan 1948: whether the mesh record <paramref name="e"/> is still the one a full read of <paramref name="r"/> would keep: the same owner, the same chain
    /// (<see cref="ChainUnchanged"/>), the same enabled state, mesh arrays, texture file, texture transform and colour (compared by their bits, a change
    /// of one falls back to the full read, which applies the tolerances as before). Lines are never kept this way (their points are world positions).
    /// </summary>
    private bool RenderEntryUnchanged(RenderEntry e, Renderer r, Part part, RenderOwner owner, bool active)
    {
        if (e.Chain.Length == 0 || e.Numbers.Length != 17 || e.OwnerPart != owner.PartId || e.OwnerVessel != owner.VesselKey || e.OwnerActive != active)
            return false;
        if (r.enabled != e.Enabled || !ChainUnchanged(e, r, part))
            return false;
        var mesh = r.gameObject.GetComponent<MeshFilter>()?.sharedMesh;
        if (mesh is null || !ReferenceEquals(mesh, e.MeshRef) || !ReferenceEquals(e.First, mesh.vertices) || !ReferenceEquals(e.Second, mesh.triangles))
            return false;
        var material = r.PeriapsisMaterialInUse;
        var colour = material is { } mat && mat.color.a > 0f ? mat.color : new Color(0.7f, 0.7f, 0.7f, 1f);
        var texturePath = material is not null ? RenderTextureFile(material.mainTexture) : null;
        if (e.Surface != (texturePath ?? "") || !ReferenceEquals(e.Third, texturePath is null ? null : mesh.uv))
            return false;
        if (!SameBits(e.Numbers[13], colour.r) || !SameBits(e.Numbers[14], colour.g) || !SameBits(e.Numbers[15], colour.b) || !SameBits(e.Numbers[16], colour.a))
            return false;
        if (texturePath is null || material is null)
            return e.Uv is null;
        var uv = e.Uv;
        return uv is not null && uv.Length == 4 && SameBits(uv[0], material.mainTextureScale.x) && SameBits(uv[1], material.mainTextureScale.y)
            && SameBits(uv[2], material.mainTextureOffset.x) && SameBits(uv[3], material.mainTextureOffset.y);
    }

    /// <summary>Plan 1948: two floats are the same value bit for bit (a read that gives the same bits gives the same record).</summary>
    private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    private IReadOnlyList<ExternalToolbarButton> _toolbar = Array.Empty<ExternalToolbarButton>();
    private GameScenes? _toolbarScene; // plan 2289: the scene the list was made for

    /// <inheritdoc />
    public IReadOnlyList<ExternalToolbarButton> ToolbarButtons()
    {
        // Plan 2085: the comparison reads the buttons' recorded state only (no mod code, no relative path), so the folder is held only for a rebuild. The
        // head asks every frame; the folder changes of the unchanged frames were 6 % of the main thread in a modded flight.
        // Plan 2289: a button kept across a scene change is listed only in the scenes its flags show it in (the toolbar keeps it, as the original does).
        // Its key keeps its index in the toolbar's whole list, which is what ToolbarPress looks up.
        var buttons = KSP.UI.Screens.ApplicationLauncher.PeriapsisCurrent.Buttons;
        var scene = HighLogic.LoadedScene;
        var same = _toolbarScene == scene;
        var listed = 0;
        for (var i = 0; same && i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (!KSP.UI.Screens.ApplicationLauncher.ShownInScene(b.Scenes, scene))
                continue;
            same = listed < _toolbar.Count && _toolbar[listed].Key == ToolbarKey(i, b) && _toolbar[listed].On == ShownOn(b) && _toolbar[listed].TextureName == ButtonPicture(b);
            listed++;
        }
        same = same && listed == _toolbar.Count;
        if (!same)
        {
            using var installScope = new InstallFolderScope(_installRoot);
            _toolbar = buttons.Select((b, i) => (b, i))
                .Where(p => KSP.UI.Screens.ApplicationLauncher.ShownInScene(p.b.Scenes, scene))
                .Select(p => new ExternalToolbarButton(ToolbarKey(p.i, p.b), p.b.Owner, ButtonPicture(p.b), ShownOn(p.b), ToolbarTitle(ToolbarKey(p.i, p.b), p.b)))
                .ToList();
            _toolbarScene = scene;
        }
        return _toolbar;
    }

    private IReadOnlyList<ExternalPartFilter>? _partFilters;

    /// <summary>
    /// Plan 2158: the part-list filters the mods added at the editor's start. Each mod test (a delegate the mod gave) runs once over the loaded part list, here,
    /// and the list is kept until the next editor start; a test that throws lists no further part and its exception is logged. A picture is the icon's normal
    /// texture (the head draws one picture, and shows the selected state by its own button look).
    /// </summary>
    public IReadOnlyList<ExternalPartFilter> PartFilters()
    {
        if (_partFilters is not null)
            return _partFilters;
        if (_world is null)
            return Array.Empty<ExternalPartFilter>();
        using var installScope = new InstallFolderScope(_installRoot);
        var made = new List<ExternalPartFilter>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (parent, filter) in KSP.UI.Screens.PartCategorizer.PeriapsisCustomFilters())
        {
            var test = filter.PeriapsisFilter;
            var names = new List<string>();
            _world.Runtime.Guard(() =>
            {
                foreach (var part in PartLoader.LoadedPartsList)
                    if (part is not null && test(part))
                        names.Add(part.name);
            });
            var id = filter.button.categoryName ?? "";
            var key = id;
            for (var n = 2; !seen.Add(key); n++)
                key = id + "#" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var normal = ReadablePicture(filter.PeriapsisIcon?.Normal, filter.PeriapsisIcon?.Selected);
            var picture = (normal as UnityEngine.Texture2D is { } t ? PublishedTexture(t) : null) ?? normal?.name ?? "";
            made.Add(new ExternalPartFilter(key, KSP.Localization.Localizer.Format(parent.button.categorydisplayName ?? ""),
                KSP.Localization.Localizer.Format(filter.button.categorydisplayName ?? id), picture, names));
        }
        return _partFilters = made;
    }

    /// <summary>
    /// Plan 2165: the picture of a filter button on our dark icon bar. A mod draws its normal icon dark (Community Category Kit's own, Near Future Launch
    /// Vehicles', SCANsat's: about 36 of 255 grey) for the original's light button face and its selected icon light; on our dark button the normal one
    /// is nearly invisible. When the normal picture is dark and the selected one is clearly lighter, the selected one is drawn (our selected state is the
    /// button's own look), otherwise the normal one is kept. No mod is named: the rule reads the pixels.
    /// </summary>
    public static UnityEngine.Texture? ReadablePicture(UnityEngine.Texture? normal, UnityEngine.Texture? selected)
    {
        if (normal is not UnityEngine.Texture2D n || selected is not UnityEngine.Texture2D s || !n.PeriapsisHasPixels || !s.PeriapsisHasPixels)
            return normal;
        const double DarkBelow = 0.45, LighterBy = 0.2;
        var ln = CoverageLuminance(n);
        return ln < DarkBelow && CoverageLuminance(s) > ln + LighterBy ? selected : normal;
    }

    /// <summary>Plan 2165: the mean brightness (0 to 1) of the pixels a picture draws, each weighted by its alpha; 0 for a picture that draws nothing.</summary>
    private static double CoverageLuminance(UnityEngine.Texture2D tex)
    {
        var rgba = tex.PeriapsisRgbaTopDown();
        double sum = 0, weight = 0;
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            var a = rgba[i + 3] / 255.0;
            sum += a * (0.2126 * rgba[i] + 0.7152 * rgba[i + 1] + 0.0722 * rgba[i + 2]) / 255.0;
            weight += a;
        }
        return weight > 0 ? sum / weight : 0;
    }

    /// <summary>Plan 2067 (harness diagnostic): one line per rail button, the title chosen and the name-like strings found on its callback's target.</summary>
    public List<string> ToolbarTitleLog { get; } = new();

    private static readonly string[] GivenNameFields =
    {
        "ToolTip", "Tooltip", "toolTip", "tooltip", "ToolbarTooltip", "DisplayName", "displayName", "ModName", "modName", "MODNAME", "Title", "title", "Name", "name",
    };

    /// <summary>
    /// Plan 2067: the readable name a rail button's tooltip shows, in this order: (1) the name the mod gave through its wrapper (a string field of the callback's
    /// target that holds a display name, ToolbarControl's tooltip or the mod's name); (2) the stock launcher registration's text (not kept by the host's stock
    /// stand-in, which records no text); (3) the title of the mod's folder (<c>GameData/&lt;folder&gt;</c>, readable: <c>001_</c> dropped, camel case split).
    /// Never a type name: a wrapper's type (<c>ToolbarControl_NS.ToolbarControl</c>) is not shown.
    /// </summary>
    private string ToolbarTitle(string key, KSP.UI.Screens.ApplicationLauncherButton b)
    {
        var target = b.onTrue?.Target;
        var found = new List<string>();
        var given = target is null ? null : GivenNameOf(target, found);
        string title;
        string source;
        if (given is not null)
        {
            title = given;
            source = "given";
        }
        else if ((target?.GetType().Assembly ?? b.PeriapsisAddedBy) is { } addedBy && _loader?.FolderOf(addedBy) is { Length: > 0 } folder)
        {
            title = ReadableName(Path.GetFileName(folder));
            source = "folder";
        }
        else
        {
            title = ReadableName(b.Owner.Split('.')[0].Replace("_NS", ""));
            source = "owner-namespace";
        }
        if (ToolbarTitleLog.Count >= 64)
            ToolbarTitleLog.RemoveAt(0);
        ToolbarTitleLog.Add($"{key} | title '{title}' ({source}) | strings: {string.Join("; ", found)}");
        return title;
    }

    /// <summary>Plan 2067: the first string field of the target, in <see cref="GivenNameFields"/> order, that reads as a display name, or null.</summary>
    private static string? GivenNameOf(object target, List<string> found)
    {
        string? pick = null;
        for (var t = target.GetType(); t is not null && t != typeof(object); t = t.BaseType)
            foreach (var field in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (field.FieldType != typeof(string))
                    continue;
                string? value;
                try
                {
                    value = field.GetValue(target) as string;
                }
                catch (Exception)
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(value))
                    continue;
                found.Add($"{field.Name}={value}");
                if (pick is null && Array.IndexOf(GivenNameFields, field.Name) >= 0 && IsDisplayName(value))
                    pick = value.Trim();
            }
        return pick;
    }

    /// <summary>Plan 2067: a display name is short, plain text: no type name, no wrapper's name, no path or key.</summary>
    private static bool IsDisplayName(string value)
    {
        var v = value.Trim();
        return v.Length is > 1 and <= 60 && v.IndexOf('.') < 0 && v.IndexOf('/') < 0 && v.IndexOf('\\') < 0 && v.IndexOf('#') < 0
            && v.IndexOf("_NS", StringComparison.Ordinal) < 0 && !v.Equals("ToolbarControl", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Plan 2067: a folder or namespace name in readable form: a leading <c>NNN_</c> dropped, separators spaced, camel case split.</summary>
    private static string ReadableName(string name)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(name, @"^\d+_", "");
        s = s.Replace('_', ' ').Replace('-', ' ');
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<=[a-z0-9])(?=[A-Z])", " ");
        return System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>
    /// Plan 2053: a button is shown on while the mod's own state is on, or while the window its press opened is still open (a mod that turns its button off
    /// in its own press callback, Kerbal Changelog, leaves the window open and the button off; the rail lights it so the player sees the window is open).
    /// </summary>
    private bool ShownOn(KSP.UI.Screens.ApplicationLauncherButton b) => b.IsOn || (b.PeriapsisOpenedByPress && WindowsOf(b).Any());

    /// <summary>Plan 2053: the open (not hidden) windows the button's mod owns (<see cref="ButtonForWindow"/>).</summary>
    private IEnumerable<ExternalGuiWindow> WindowsOf(KSP.UI.Screens.ApplicationLauncherButton b) =>
        _guiWindows.Where(w => !w.Screen && ButtonForWindow(w.Owner, w.Id) == b);

    /// <summary>
    /// Plan 2053: the toolbar button a window belongs to: a canvas window by its anchor's button, else the button whose owner shares the most leading
    /// namespace segments with the window's owner (the same rule as <see cref="ToolbarKeyForWindow"/>), or null.
    /// </summary>
    private static KSP.UI.Screens.ApplicationLauncherButton? ButtonForWindow(string owner, int id)
    {
        var canvasButton = owner.StartsWith("Canvas:", StringComparison.Ordinal) ? Periapsis.ModHost.Native.Gui.CanvasUiRecorder.ButtonOwnerOf(owner, id) : null;
        if (owner.StartsWith("Canvas:", StringComparison.Ordinal) && canvasButton is null)
            return null;
        KSP.UI.Screens.ApplicationLauncherButton? best = null;
        var bestShared = 0;
        foreach (var b in KSP.UI.Screens.ApplicationLauncher.PeriapsisCurrent.Buttons)
        {
            if (string.IsNullOrEmpty(b.Owner))
                continue;
            var shared = canvasButton is not null ? (b.Owner == canvasButton ? int.MaxValue : 0) : SharedNamespaceSegments(owner, b.Owner);
            if (shared > bestShared)
            {
                bestShared = shared;
                best = b;
            }
        }
        return best;
    }

    /// <summary>Plan 2053: hides the open windows of a button's mod (the hidden set a window's close X uses).</summary>
    private void HideWindowsOf(KSP.UI.Screens.ApplicationLauncherButton b)
    {
        foreach (var w in WindowsOf(b).ToList())
            _hiddenWindows.Add((w.Owner, w.Id));
        _guiWindows = _guiWindows.Where(w => w.Screen || !_hiddenWindows.Contains((w.Owner, w.Id))).ToList();
    }

    /// <summary>Plan 2047 (harness): each toolbar button's key and the scene flags its mod gave (the AppScenes number), in the order of <see cref="ToolbarButtons"/>.</summary>
    public IReadOnlyList<string> ToolbarScenes()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        return KSP.UI.Screens.ApplicationLauncher.PeriapsisCurrent.Buttons.Select((b, i) => $"{ToolbarKey(i, b)} scenes={(int)b.Scenes}").ToList();
    }

    /// <summary>
    /// Plan 2033: the head reports where each toolbar button is drawn (top-down screen pixels, by key). A mod that places its window by its button
    /// (<c>GetAnchorUL</c>/<c>GetAnchorUR</c>) gets that point; a key the provider does not know is ignored.
    /// </summary>
    public void SetToolbarButtonRects(IReadOnlyList<(string Key, float X, float Y, float W, float H)> rects)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var buttons = KSP.UI.Screens.ApplicationLauncher.PeriapsisCurrent.Buttons;
        for (var i = 0; i < buttons.Count; i++)
            foreach (var (key, x, y, w, h) in rects)
                if (ToolbarKey(i, buttons[i]) == key)
                    buttons[i].PeriapsisScreenRect = new UnityEngine.Rect(x, y, w, h);
    }

    private static string ToolbarKey(int index, KSP.UI.Screens.ApplicationLauncherButton b) => $"toolbar/{index}/{b.Owner}";

    /// <summary>
    /// Plan 1642: a button's picture: its pixels when the mod made the texture itself (the toolbar wrapper loads its mods' icons from files: no
    /// database name), else the texture's database name.
    /// </summary>
    private static string ButtonPicture(KSP.UI.Screens.ApplicationLauncherButton b) =>
        (b.Texture as UnityEngine.Texture2D is { } t ? PublishedTexture(t) : null) ?? b.Texture?.name ?? "";

    /// <summary>
    /// Plan 2024: the game quits. Each live mod object is disabled as Unity does at quit (<c>OnDisable</c>), so a mod's settings reach their files:
    /// Kerbal Changelog saves its seen versions there. Called once by the head's root node when the process quits (BootFlow's exit, after the
    /// session's Boot has gone: a session's end is not a quit, plan 2279). A second call does nothing.
    /// </summary>
    public void QuitMods()
    {
        if (_world is null || _modsQuit)
            return;
        _modsQuit = true;
        using var installScope = new InstallFolderScope(_installRoot);
        _world.Runtime.DisableAll();
    }

    private bool _modsQuit; // plan 2279: QuitMods runs once per process

    /// <inheritdoc />
    public void ToolbarPress(string key)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var buttons = KSP.UI.Screens.ApplicationLauncher.PeriapsisCurrent.Buttons;
        var index = -1;
        for (var i = 0; i < buttons.Count && index < 0; i++)
            if (ToolbarKey(i, buttons[i]) == key)
                index = i;
        // Plan 1991: a click is a mouse down and a mouse up, each an input pass of its own (no window is the target: the press's callback runs
        // between the two, as the click's does).
        RunInputPass(UnityEngine.EventType.MouseDown);
        var pressed = index >= 0 ? buttons[index] : null;
        var ranOnTrue = false;
        var branch = "none";
        var before = pressed is null ? "" : PressState(pressed);
        if (pressed is not null)
            try
            {
                // Plan 2053: close only when a window of this button's mod is open now (read live, not from the flag alone): the button is shown on
                // though the mod's own state is off. The mod's onFalse runs (none for a mod that does not give one); the window is hidden as a close X hides it.
                if (!pressed.IsOn && pressed.PeriapsisOpenedByPress && WindowsOf(pressed).Any())
                {
                    branch = "close";
                    pressed.SetFalse(true);
                    pressed.PeriapsisOpenedByPress = false;
                    HideWindowsOf(pressed);
                }
                else
                {
                    branch = pressed.IsOn ? "press-on" : "open";
                    ranOnTrue = !pressed.IsOn;
                    if (ranOnTrue)
                        ForgetHiddenWindowsOf(pressed); // a window hidden by an earlier press is opened again, not kept hidden
                    pressed.PeriapsisOpenedByPress = false;
                    pressed.Press();
                }
            }
            catch (Exception ex)
            {
                branch += " (threw)";
                Emit("Exception", ex.ToString(), ex); // a mod's callback throwing is logged as the engine logs a script exception
            }
        RunInputPass(UnityEngine.EventType.MouseUp);
        // Plan 2053: the window the press opened is what the button shows (read after the mouse up's pass, which draws the mod's window).
        if (pressed is not null)
        {
            pressed.PeriapsisOpenedByPress = ranOnTrue && !pressed.IsOn && WindowsOf(pressed).Any();
            if (ToolbarPressLog.Count >= 64)
                ToolbarPressLog.RemoveAt(0);
            ToolbarPressLog.Add($"{key} | before {before} | branch {branch} | after {PressState(pressed)}");
        }
    }

    /// <summary>Plan 2053 (harness diagnostic): one line per toolbar press, the button's state before and after and the branch the press took.</summary>
    public List<string> ToolbarPressLog { get; } = new();

    /// <summary>Plan 2053: the state a toolbar press decides on (its own state, the flag, whether a window of its mod is open, what the rail shows).</summary>
    private string PressState(KSP.UI.Screens.ApplicationLauncherButton b) =>
        $"isOn={b.IsOn} flag={b.PeriapsisOpenedByPress} windowOpen={WindowsOf(b).Any()} shownOn={ShownOn(b)}";

    /// <summary>Plan 2053: forgets the hidden windows of a button's mod, so the window its next press opens is shown.</summary>
    private void ForgetHiddenWindowsOf(KSP.UI.Screens.ApplicationLauncherButton b) =>
        _hiddenWindows.RemoveWhere(k => ButtonForWindow(k.Owner, k.Id) == b);

    /// <inheritdoc />
    public void ToolbarHover(string key, bool over)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var buttons = KSP.UI.Screens.ApplicationLauncher.PeriapsisCurrent.Buttons;
        for (var i = 0; i < buttons.Count; i++)
            if (ToolbarKey(i, buttons[i]) == key)
            {
                _world?.Runtime.Guard(() => buttons[i].Hover(over));
                break;
            }
        GuiPass();
    }

    private readonly HashSet<Type> _once = new();
    private ExternalScene? _scene;
    private readonly List<MonoBehaviour> _sceneAddons = new();

    /// <summary>Plan 2154: the main menu's addons the staged load made (see <see cref="EndLoadMenuAddons"/>).</summary>
    private readonly List<MonoBehaviour> _loadMenuAddons = new();
    private readonly List<ScenarioModule> _liveScenarios = new();
    private readonly Dictionary<string, StubNode> _scenarioNodes = new(StringComparer.Ordinal);

    /// <summary>Plan 1620: the scene the head last entered (null: none named; the first flight step then starts the flight's addons, as before).</summary>
    public ExternalScene? Scene => _scene;

    /// <summary>Plan 1620: the addons started for the current scene.</summary>
    public IReadOnlyList<MonoBehaviour> SceneAddons => _sceneAddons;

    /// <summary>Plan 1620: the scenario modules alive in the current scene.</summary>
    public IReadOnlyList<ScenarioModule> Scenarios => _liveScenarios;

    private static KSPAddon.Startup StartupOf(ExternalScene s) => s switch
    {
        ExternalScene.SpaceCentre => KSPAddon.Startup.SpaceCentre,
        ExternalScene.Editor => KSPAddon.Startup.EditorAny,
        ExternalScene.Flight => KSPAddon.Startup.Flight,
        ExternalScene.TrackingStation => KSPAddon.Startup.TrackingStation,
        _ => KSPAddon.Startup.MainMenu,
    };

    private static GameScenes GameSceneOf(ExternalScene s) => s switch
    {
        ExternalScene.SpaceCentre => GameScenes.SPACECENTER,
        ExternalScene.Editor => GameScenes.EDITOR,
        ExternalScene.Flight => GameScenes.FLIGHT,
        ExternalScene.TrackingStation => GameScenes.TRACKSTATION,
        _ => GameScenes.MAINMENU,
    };

    /// <summary>
    /// Plan 1620: ends the scene before and starts <paramref name="scene"/>: the scene load request fires; the old scene's scenario modules save
    /// (<c>OnSave</c>) and go; its addons go unless they asked to be kept (<c>DontDestroyOnLoad</c>); the toolbar is torn down. Then the scene flags are set,
    /// the new scene's scenario modules are made and load their saved node (<c>OnLoad</c>), its addons start (a "once" addon only the first time), the level
    /// loaded event fires, one tick runs their Start, and the toolbar is made ready. The order follows the original's scene load as its modding reference
    /// describes it [P]; exact interleaving within a frame [H]. Entering the scene already current does nothing.
    /// </summary>
    public void EnterScene(ExternalScene scene) => EnterScene(scene, tick: true);

    /// <summary>
    /// Plan 1642 (diagnostics for the harness): every live module of class <paramref name="moduleClass"/> on the layer's vessels with the values of the
    /// named members of the mod's own (fields or properties, public or not), its vessel's root part and whether that part has its body, whether the
    /// vessel is the active one, and the flight and toolbar flags.
    /// </summary>
    public IEnumerable<string> ModuleStates(string moduleClass, params string[] members) => ModuleStates(moduleClass, null, null, members);

    /// <summary>Plan 1687 (diagnostics): the stand-in world's bodies in index order (name, spin period, orbital period) and its universal time.</summary>
    public IEnumerable<string> BodyStates() =>
        new[] { "UT=" + Planetarium.GetUniversalTime().ToString(System.Globalization.CultureInfo.InvariantCulture) }
            .Concat(FlightGlobals.fetch.bodies.ToList().Select(b => FormattableString.Invariant($"{b.flightGlobalsIndex} {b.bodyName} rot={b.rotationPeriod} period={b.orbit?.period}")));

    /// <summary>
    /// As <see cref="ModuleStates(string, string[])"/>; with <paramref name="listField"/> and <paramref name="itemClass"/>, the members are read from each
    /// item of class <paramref name="itemClass"/> in the module's list field <paramref name="listField"/> (a mod's own sub-modules).
    /// </summary>
    public IEnumerable<string> ModuleStates(string moduleClass, string? listField, string? itemClass, params string[] members)
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        if (listField is not null)
        {
            foreach (var v in FlightGlobals.Vessels.ToList())
                foreach (var p in v.parts.ToList())
                    foreach (var m in p.Modules)
                        if (m.GetType().Name == moduleClass && m.GetType().GetField(listField, any)?.GetValue(m) is System.Collections.IEnumerable items)
                            foreach (var item in items)
                                if (item is not null && item.GetType().Name == itemClass)
                                    yield return $"{p.partInfo?.name} on '{v.vesselName}' {itemClass}: " + string.Join(" ", members.Select(n =>
                                        n + "=" + (item.GetType().GetField(n, any)?.GetValue(item) ?? item.GetType().GetProperty(n, any)?.GetValue(item))));
            yield break;
        }
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        foreach (var v in FlightGlobals.Vessels.ToList())
            foreach (var p in v.parts.ToList())
                foreach (var m in p.Modules)
                {
                    var t = m.GetType();
                    if (t.Name != moduleClass)
                        continue;
                    var values = members.Select(n => n + "=" + (t.GetField(n, all)?.GetValue(m) ?? t.GetProperty(n, all)?.GetValue(m)));
                    yield return $"{p.partInfo?.name} on '{v.vesselName}': {string.Join(" ", values)} active={v == FlightGlobals.ActiveVessel} root={v.rootPart?.partInfo?.name} " +
                        $"rootBody={v.rootPart != null && v.rootPart.rb != null} parts={v.parts.Count} flightReady={FlightGlobals.ready} toolbarReady={KSP.UI.Screens.ApplicationLauncher.Ready}";
                }
    }

    /// <summary>
    /// Plan 1642: true when a loaded mod disabled the stock alarm clock (the stock alarm-clock disabler destroys its scenario and app in its prefixes);
    /// the head then hides and stops its own alarm clock, the stand-in's counterpart [P].
    /// </summary>
    public bool StockClockDisabled => _world is not null && AlarmClockScenario.PeriapsisDisabled;

    /// <summary>
    /// Plan 2081: the warp rate the loaded mods allow of <paramref name="rate"/> this step (the stand-in time warp's ceiling, set by a mod's
    /// <c>TimeWarp.SetRate</c>; see <see cref="GameHooks.LimitWarpRate"/>).
    /// </summary>
    public double LimitWarpRate(double rate) => GameHooks.LimitWarpRate(rate);

    /// <summary>Plan 1653: a mod's warp stop (the stand-in time warp's rate set to 1x while warping), taken once.</summary>
    public bool TakeWarpStopRequest()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (!System.Threading.Volatile.Read(ref GameHooks.WarpStopRequested))
            return false;
        System.Threading.Volatile.Write(ref GameHooks.WarpStopRequested, false);
        return true;
    }

    /// <summary>
    /// Plan 1622: the system's bodies outside a flight (the editor's and space centre's windows list them: SystemHeat's and Dynamic Battery Storage's
    /// situation panels), placed around the home body. A flight mirrors them every step itself. Plan 1624: the Godot hub and editor call it (through
    /// <see cref="IExternalModuleProvider.SupplySceneBodies"/>) before entering their scene.
    /// </summary>
    public void SupplySceneBodies(IReadOnlyList<ExternalBody> bodies)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        LoadedLoader();
        // Plan 1648: bodies told before the world exists are mirrored when it is made, before any addon starts (the original's bodies exist from the
        // loading screen on; the aerodynamics mod's menu addon builds its per-body table in Start and threw on an empty body list).
        _pendingBodies = _world is null ? bodies : null;
        var world = EnsureWorld(null, null);
        var home = bodies.FirstOrDefault(b => b.Home) ?? bodies.FirstOrDefault();
        world.MirrorBodies(bodies, home?.Position ?? (0, 0, 0));
        // Plan 2020: outside a flight the current body is the home body, as in the original (the editor's body selector of a mod's window reads it; a
        // null one threw in its drawing, and the window was muted). A flight sets its own body when it starts.
        FlightGlobals.currentMainBody ??= FlightGlobals.GetHomeBody();
    }

    private IReadOnlyList<ExternalBody>? _pendingBodies;

    /// <summary>Plan 1648: loading-screen frames until 25 in a row run no coroutine and no extra worker thread, or 1,500 frames.</summary>
    private static void RunLoadingFrames(NativeWorld world, int baselineWorkers)
    {
        for (int f = 0, quiet = 0; f < 1500 && quiet < 25; f++)
        {
            world.Tick(0.02);
            if (world.Runtime.PeriapsisRoutinesPending || BusyWorkers() > baselineWorkers)
                quiet = 0;
            else
                quiet++;
            System.Threading.Thread.Sleep(quiet > 0 ? 10 : 1);
        }
    }

    /// <summary>
    /// Plan 2008: the load in the player's mod order with a barrier per mod. For each mod in <see cref="NativeModLoader.FolderOrder"/>: its loading addons
    /// are made (under its task scheduler, with the loading scene read as before), started, and whole frames run until the mod is quiet (no tracked task of
    /// its own, no runnable coroutine of its own). Then for each mod: its <c>ModuleManagerPostLoad</c> hooks under its scheduler, and frames until it is
    /// quiet. While the barrier runs, a mod's messages and coroutine steps run under its scheduler (so its tasks are counted) and a coroutine waits while its
    /// mod has a task outstanding (<see cref="EngineRuntime.PeriapsisHoldRoutine"/>). The scheduler and the hold are cleared when the barrier ends.
    /// </summary>
    /// <summary>
    /// Plan 2008: each mod's messages and coroutine steps run under the mod's task scheduler (no barrier and no hold: the single pass of
    /// <c>PERIAPSIS_MOD_LOAD_BARRIER=0</c>). Set for the rest of the load; <see cref="StartModsOneByOne"/> sets its own with the hold and clears both.
    /// </summary>
    private static void TrackModTasks(NativeModLoader loader)
    {
        var byFolder = new Dictionary<string, ModWorkScheduler>(StringComparer.OrdinalIgnoreCase);
        var byAssembly = new Dictionary<System.Reflection.Assembly, ModWorkScheduler>();
        foreach (var a in loader.Assemblies.Concat(loader.HiddenAssemblies))
        {
            var key = loader.FolderOf(a) ?? "";
            if (!byFolder.TryGetValue(key, out var s))
                byFolder[key] = s = new ModWorkScheduler(key == "" ? "(no folder)" : key);
            byAssembly[a] = s;
        }
        EngineRuntime.PeriapsisSchedulerOf = b => byAssembly.TryGetValue(b.GetType().Assembly, out var s) ? s : null;
    }

    private IEnumerator<ExternalStartStep> StartModsOneByOne(NativeWorld world, NativeModLoader loader)
    {
        string KeyOf(System.Reflection.Assembly a) => loader.FolderOf(a) ?? "";
        var all = loader.Assemblies.Concat(loader.HiddenAssemblies).ToList();
        var keys = loader.FolderOrder.Where(f => all.Any(a => KeyOf(a) == f)).ToList();
        if (all.Any(a => KeyOf(a) == ""))
            keys.Add(""); // assemblies no folder put there (the stand-ins' neighbours): one group, no scheduler name
        var schedulers = keys.ToDictionary(k => k, k => new ModWorkScheduler(k == "" ? "(no folder)" : k), StringComparer.OrdinalIgnoreCase);
        var schedulerOfAssembly = new Dictionary<System.Reflection.Assembly, ModWorkScheduler>();
        foreach (var a in all)
            schedulerOfAssembly[a] = schedulers[KeyOf(a)];
        ModWorkScheduler? SchedulerOf(MonoBehaviour b) => schedulerOfAssembly.TryGetValue(b.GetType().Assembly, out var s) ? s : null;
        EngineRuntime.PeriapsisSchedulerOf = SchedulerOf;
        EngineRuntime.PeriapsisHoldRoutine = b => SchedulerOf(b) is { Outstanding: > 0 };
        try
        {
            // Plan 2098: a unit is one mod's phase; the step announced is the unit that runs on the next advance, and the head may draw frames between units.
            // Nothing else changes: the units run in the same order with the same scene readings as the one-call start.
            for (var unit = 0; unit < keys.Count; unit++)
            {
                var key = keys[unit];
                yield return new ExternalStartStep(ExternalStartPhase.Starting, DisplayKey(key), unit + 1, keys.Count);
                var sched = schedulers[key];
                var made = new List<MonoBehaviour>();
                SetLoadingScene(loading: true);
                EngineRuntime.RunUnder(sched, () => made.AddRange(loader.StartAddons(KSPAddon.Startup.Instantly, _once, a => KeyOf(a) == key)));
                SetLoadingScene(loading: false);
                EngineRuntime.RunUnder(sched, () => world.Runtime.StartNow(made));
                // Plan 2020: the mod's every-scene addons are made after its instant addons have started (StartsIn), still under the loading scene.
                var everyScene = new List<MonoBehaviour>();
                SetLoadingScene(loading: true);
                EngineRuntime.RunUnder(sched, () => everyScene.AddRange(loader.StartAddons(KSPAddon.Startup.EveryScene, _once, a => KeyOf(a) == key)));
                SetLoadingScene(loading: false);
                EngineRuntime.RunUnder(sched, () => world.Runtime.StartNow(everyScene));
                // Plan 2099: the wait for the mod to go quiet is its own announced step (its frames are the same; a frame may be drawn after each busy one).
                var settle = BarrierFramesSteps(world, sched, b => ReferenceEquals(SchedulerOf(b), sched), "loading addons of " + DisplayKey(key));
                for (var first = true; settle.MoveNext(); first = false)
                    yield return new ExternalStartStep(ExternalStartPhase.Settling, DisplayKey(key), unit + 1, keys.Count, Continues: !first);
            }
            if (keys.Count > 0)
                yield return new ExternalStartStep(ExternalStartPhase.Finishing, DisplayKey(keys[0]), 1, keys.Count);
            world.Runtime.Guard(() => KopernicusBodyCount.Attach(loader.Assemblies)); // Plan 1903: the mods' events may be set up by now
            for (var unit = 0; unit < keys.Count; unit++)
            {
                var key = keys[unit];
                if (unit > 0)
                    yield return new ExternalStartStep(ExternalStartPhase.Finishing, DisplayKey(key), unit + 1, keys.Count);
                var sched = schedulers[key];
                var assemblies = loader.Assemblies.Where(a => KeyOf(a) == key).ToList();
                SetLoadingScene(loading: false);
                if (assemblies.Count > 0)
                    EngineRuntime.RunUnder(sched, () => RunPostLoadHooks(world, assemblies));
                var settle = BarrierFramesSteps(world, sched, b => ReferenceEquals(SchedulerOf(b), sched), "post-load hooks of " + DisplayKey(key));
                for (var first = true; settle.MoveNext(); first = false)
                    yield return new ExternalStartStep(ExternalStartPhase.FinishSettling, DisplayKey(key), unit + 1, keys.Count, Continues: !first);
            }
        }
        finally
        {
            EngineRuntime.PeriapsisSchedulerOf = null;
            EngineRuntime.PeriapsisHoldRoutine = null;
        }
    }

    private static string DisplayKey(string key) => key == "" ? "(no folder)" : key;

    /// <summary>Plan 2008: the loading-scene readings of the static scene (what the addons' Awake reads), or the menu's when <paramref name="loading"/> is false.</summary>
    private static void SetLoadingScene(bool loading) =>
        (HighLogic.LoadedScene, HighLogic.LoadedSceneIsFlight, HighLogic.LoadedSceneIsGame, HighLogic.LoadedSceneHasPlanetarium) = loading
            ? (GameScenes.LOADING, false, false, false)
            : (GameScenes.MAINMENU, false, false, false);

    /// <summary>
    /// Plan 2008: one mod's barrier frames. A cap (the frame cap or the time bound of plan 2051) is logged as a warning, not only with
    /// <c>PERIAPSIS_MOD_LOG=info</c>: the owner's load hung without any line that said why.
    /// </summary>
    private IEnumerator<bool> BarrierFramesSteps(NativeWorld world, ModWorkScheduler sched, Func<MonoBehaviour, bool> owned, string label)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = new ModLoadBarrier.BarrierResult();
        var steps = ModLoadBarrier.RunFramesSteps(world.Runtime, () => world.Tick(0.02), sched, owned, result);
        while (steps.MoveNext())
            yield return true; // plan 2099: the mod is busy; the caller may draw a frame before the next one
        if (result.Capped)
            Emit("Warning", $"load barrier: {label} is not quiet after {result.Frames} frames ({clock.Elapsed.TotalSeconds:0.0} s); the next mod starts anyway", null);
    }

    /// <summary>Plan 1648: worker threads of the pool now running something.</summary>
    private static int BusyWorkers()
    {
        System.Threading.ThreadPool.GetMaxThreads(out var max, out _);
        System.Threading.ThreadPool.GetAvailableThreads(out var available, out _);
        return max - available;
    }

    /// <summary>Plan 1636: the career's funds and reputation, as the mods read them (<c>Funding.Instance</c>, <c>Reputation.Instance</c>; made when missing).</summary>
    public void SupplyCareer(double funds, float reputation)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        EnsureWorld(null, null);
        if (Funding.Instance == null)
            Funding.Instance = new GameObject("Funding").AddComponent<Funding>();
        if (Reputation.Instance == null)
            Reputation.Instance = new GameObject("Reputation").AddComponent<Reputation>();
        Funding.Instance.Funds = funds;
        Reputation.Instance.reputation = reputation;
    }

    /// <summary>
    /// Plan 1639: the head's career (<see cref="IExternalModuleProvider.SupplyCareer"/>): the game mode (career or sandbox [H: a science game reads as
    /// sandbox]), funds, reputation, science and the world firsts, each marked once (a mark is never taken back: our milestones are never undone).
    /// </summary>
    void IExternalModuleProvider.SupplyCareer(ExternalCareer career)
    {
        EnsureWorld(null, null);
        HighLogic.CurrentGame.Mode = career.Career ? global::Game.Modes.CAREER : global::Game.Modes.SANDBOX;
        SupplyCareer(career.Funds, (float)career.Reputation);
        ResearchAndDevelopment.Instance.PeriapsisSetScience((float)career.Science);
        ResearchAndDevelopment.PeriapsisSetResearched(career.Researched); // plan 2055: the tech nodes the mods' tech queries answer from
        var fresh = career.Reached.Where(r => _reachedSupplied.Add(r.Body + "/" + r.Node + "/" + r.Manned)).ToList();
        if (fresh.Count > 0)
        {
            var world = _world!;
            world.Runtime.Guard(() => SupplyProgress(fresh));
        }
    }

    private readonly HashSet<string> _reachedSupplied = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1639: what the mods offer now (<see cref="IExternalModuleProvider.OfferedContracts"/>): the contract system's offered contracts, then every other
    /// contract a mod made and still holds in the offered state (Contract Configurator keeps its offers in its own pre-loader list until one is accepted
    /// [C: its pre-loader's <c>contracts</c> field, plan 1636]). Distinct by object.
    /// </summary>
    public IReadOnlyList<ExternalOfferedContract> OfferedContracts()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null)
            return Array.Empty<ExternalOfferedContract>();
        var seen = new HashSet<Contracts.Contract>(ReferenceEqualityComparer.Instance);
        var list = new List<ExternalOfferedContract>();
        var made = new List<Contracts.Contract>();
        lock (Contracts.Contract.PeriapsisMade)
            foreach (var w in Contracts.Contract.PeriapsisMade)
                if (w.TryGetTarget(out var c))
                    made.Add(c);
        foreach (var c in Contracts.ContractSystem.Instance.Contracts.Concat(made))
        {
            if (c.ContractState != Contracts.Contract.State.Offered || !seen.Add(c))
                continue;
            string title = "";
            _world.Runtime.Guard(() => title = c.Title ?? "");
            var (agent, category, rewards) = ContractDetails(c);
            if (title.Length > 0)
                list.Add(new ExternalOfferedContract(category, title, (int)c.Prestige, agent.Length > 0 ? agent : null) { Id = c.ContractGuid.ToString(), Rewards = rewards });
        }
        return list;
    }

    /// <summary>The offered contract (as <see cref="OfferedContracts"/> finds them) whose guid is <paramref name="id"/>, or null.</summary>
    private Contracts.Contract? FindOffered(string id)
    {
        lock (Contracts.Contract.PeriapsisMade)
            foreach (var w in Contracts.Contract.PeriapsisMade)
                if (w.TryGetTarget(out var c) && c.ContractState == Contracts.Contract.State.Offered && c.ContractGuid.ToString() == id)
                    return c;
        return Contracts.ContractSystem.Instance.Contracts.FirstOrDefault(c => c.ContractState == Contracts.Contract.State.Offered && c.ContractGuid.ToString() == id);
    }

    /// <summary>
    /// Plan 1644: accepts an offered mod contract (<see cref="IExternalModuleProvider.AcceptContract"/>): the contract's own accept (it joins the contract
    /// system, its parameters register, the accepted event fires), then one scene frame so a pack that moves its offers on that event has done it.
    /// </summary>
    public bool AcceptContract(string id)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null || FindOffered(id) is not { } c)
            return false;
        var ok = false;
        _world.Runtime.Guard(() => ok = c.Accept());
        return ok && c.ContractState == Contracts.Contract.State.Active;
    }

    /// <summary>
    /// Plan 2071: turns down an offered mod contract (<see cref="IExternalModuleProvider.DeclineContract"/>): the contract's own decline, when the contract
    /// allows it. Its offer leaves the offered list.
    /// </summary>
    public bool DeclineContract(string id)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null || FindOffered(id) is not { } c)
            return false;
        var ok = false;
        _world.Runtime.Guard(() => ok = c.CanBeDeclined() && c.Decline());
        ok = ok && c.ContractState == Contracts.Contract.State.Declined;
        if (ok)
            _declinedContracts.Add(c); // Plan 2077: held here for the Archived list (the weak list of made contracts alone could lose it)
        return ok;
    }

    /// <summary>Plan 1644: the active mod contracts with their parameter trees (<see cref="IExternalModuleProvider.ActiveContracts"/>).</summary>
    public IReadOnlyList<ExternalActiveContract> ActiveContracts()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null)
            return Array.Empty<ExternalActiveContract>();
        var list = new List<ExternalActiveContract>();
        foreach (var c in Contracts.ContractSystem.Instance.Contracts.ToArray())
        {
            if (c.ContractState != Contracts.Contract.State.Active)
                continue;
            var title = "";
            var ps = new List<ExternalContractParameter>();
            _world.Runtime.Guard(() =>
            {
                title = c.Title ?? "";
                void Walk(IEnumerable<Contracts.ContractParameter> items, int depth)
                {
                    foreach (var p in items)
                    {
                        ps.Add(new ExternalContractParameter(p.Title ?? "", p.State.ToString(), depth));
                        Walk(p.AllParameters, depth + 1);
                    }
                }
                Walk(c.AllParameters, 0);
            });
            list.Add(DescribeContract(c, title, ps, "Active"));
        }
        return list;
    }

    /// <summary>Plan 2077: the contracts this session declined (kept so the Archived list still has them).</summary>
    private readonly List<Contracts.Contract> _declinedContracts = new();

    /// <summary>
    /// Plan 2077: the mods' finished contracts (<see cref="IExternalModuleProvider.FinishedContracts"/>): every contract the contract system, the contracts
    /// a mod made, or this session's declines hold that was accepted or declined and is now finished (completed, failed, cancelled or declined), with its state.
    /// </summary>
    public IReadOnlyList<ExternalActiveContract> FinishedContracts()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null)
            return Array.Empty<ExternalActiveContract>();
        var made = new List<Contracts.Contract>();
        lock (Contracts.Contract.PeriapsisMade)
            foreach (var w in Contracts.Contract.PeriapsisMade)
                if (w.TryGetTarget(out var m))
                    made.Add(m);
        var seen = new HashSet<Contracts.Contract>(ReferenceEqualityComparer.Instance);
        var list = new List<ExternalActiveContract>();
        foreach (var c in Contracts.ContractSystem.Instance.Contracts.Concat(made).Concat(_declinedContracts).ToArray())
        {
            if (c.ContractState is Contracts.Contract.State.Generated or Contracts.Contract.State.Offered or Contracts.Contract.State.Active
                    or Contracts.Contract.State.OfferExpired || !seen.Add(c))
                continue;
            var title = "";
            _world.Runtime.Guard(() => title = c.Title ?? "");
            if (title.Length > 0)
                list.Add(DescribeContract(c, title, ParametersOf(c), c.ContractState.ToString()));
        }
        return list;
    }

    /// <summary>Plan 2077: a contract's parameter tree, depth first (read under the game's guard).</summary>
    private List<ExternalContractParameter> ParametersOf(Contracts.Contract c)
    {
        var ps = new List<ExternalContractParameter>();
        void Walk(IEnumerable<Contracts.ContractParameter> items, int depth)
        {
            foreach (var p in items)
            {
                ps.Add(new ExternalContractParameter(p.Title ?? "", p.State.ToString(), depth));
                Walk(p.AllParameters, depth + 1);
            }
        }
        _world?.Runtime.Guard(() => Walk(c.AllParameters, 0));
        return ps;
    }

    /// <summary>Plan 2077: a mod contract as Mission Control lists it: its agent, category and rewards, each read under the game's guard.</summary>
    private ExternalActiveContract DescribeContract(Contracts.Contract c, string title, IReadOnlyList<ExternalContractParameter> ps, string state)
    {
        var (agent, category, rewards) = ContractDetails(c);
        return new ExternalActiveContract(c.ContractGuid.ToString(), category, title, (int)c.Prestige, ps) { Agent = agent, Rewards = rewards, State = state };
    }

    /// <summary>
    /// Plan 2077: a contract's agent's name, its readable category and its rewards. Each read has its own guard, so one that fails leaves the others.
    /// </summary>
    private (string Agent, string Category, ExternalContractRewards Rewards) ContractDetails(Contracts.Contract c)
    {
        var agent = "";
        var category = "";
        var rewards = ExternalContractRewards.None;
        _world?.Runtime.Guard(() => agent = c.agent?.Name ?? "");
        _world?.Runtime.Guard(() => category = CategoryOf(c, agent));
        _world?.Runtime.Guard(() => rewards = RewardsOf(c));
        return (agent, category, rewards);
    }

    /// <summary>
    /// Plan 2077: the category a mod's contract is listed under, read from the contract: its agent's name, else its contract type's title, else its
    /// contract-pack group's name ("SCAN" for a scanning pack); "" when none. Never the class name.
    /// </summary>
    private static string CategoryOf(Contracts.Contract c, string agent)
    {
        if (agent.Length > 0)
            return agent;
        var type = MemberOf(c, "contractType");
        if (MemberOf(type, "title") as string is { Length: > 0 } title)
            return title;
        var group = MemberOf(type, "contractGroup") ?? MemberOf(c, "contractGroup");
        return MemberOf(group, "name") as string ?? "";
    }

    /// <summary>Plan 2077: a field or property of a mod's object, by name, read by reflection (null when the object has neither).</summary>
    private static object? MemberOf(object? o, string name)
    {
        if (o is null)
            return null;
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        var t = o.GetType();
        return t.GetField(name, all)?.GetValue(o) ?? t.GetProperty(name, all)?.GetValue(o);
    }

    /// <summary>
    /// Plan 2077: a contract's rewards as its stand-in holds them: the contract's own figures plus every parameter's, added up depth first. A failure is a
    /// penalty, so it is shown negative. [H: the parameters' figures add to the contract's, as the stock game totals them; not yet checked in a run.]
    /// </summary>
    private static ExternalContractRewards RewardsOf(Contracts.Contract c)
    {
        double advance = c.FundsAdvance, fundsCompletion = c.FundsCompletion, fundsFailure = c.FundsFailure;
        double science = c.ScienceCompletion, repCompletion = c.ReputationCompletion, repFailure = c.ReputationFailure;
        void AddParameters(IEnumerable<Contracts.ContractParameter> items)
        {
            foreach (var p in items)
            {
                fundsCompletion += p.FundsCompletion;
                fundsFailure += p.FundsFailure;
                science += p.ScienceCompletion;
                repCompletion += p.ReputationCompletion;
                repFailure += p.ReputationFailure;
                AddParameters(p.AllParameters);
            }
        }
        AddParameters(c.AllParameters);
        return new ExternalContractRewards(advance, fundsCompletion, -Math.Abs(fundsFailure), science, repCompletion, -Math.Abs(repFailure));
    }

    /// <summary>Plan 1644: one frame of the contract system (every active contract's update), after the scene's own frame.</summary>
    private void UpdateContracts()
    {
        if (_world is { } world)
            Contracts.ContractSystem.Instance.PeriapsisUpdateActive(a => world.Runtime.Guard(a));
    }

    /// <summary>Plan 1644: the name under which the active mod contracts are saved among the scenario nodes (ours, not a mod's class).</summary>
    public const string ContractsScenarioName = "PeriapsisModContracts";

    private StubNode? _savedContracts;

    /// <summary>Plan 1644: the active mod contracts as one scenario node (null when there are none and none was loaded).</summary>
    private StubNode? SaveContracts()
    {
        var active = Contracts.ContractSystem.Instance.Contracts.Where(c => c.ContractState == Contracts.Contract.State.Active).ToList();
        if (active.Count == 0)
            return null;
        var node = new StubNode("SCENARIO");
        node.AddValue("name", ContractsScenarioName);
        foreach (var c in active)
        {
            StubNode? cn = null;
            if (_world!.Runtime.Guard(() => cn = c.PeriapsisSaveNode()) && cn is not null)
                node.AddNode(cn);
        }
        return node;
    }

    /// <summary>
    /// Plan 1644: the saved active mod contracts back in the contract system, once the mods are loaded (the first scene after a load): each by its class
    /// name in the mods' assemblies, with its parameters registered. A contract whose class is gone is dropped (logged).
    /// </summary>
    private void RestoreContracts()
    {
        if (_savedContracts is not { } node || _loader is null || _world is null)
            return;
        _savedContracts = null;
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var asm in _loader.Assemblies.Append(typeof(Contracts.Contract).Assembly))
        {
            Type?[] all;
            try
            {
                all = asm.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException e)
            {
                all = e.Types;
            }
            foreach (var t in all)
                if (t is { IsAbstract: false } && (typeof(Contracts.Contract).IsAssignableFrom(t) || typeof(Contracts.ContractParameter).IsAssignableFrom(t)))
                    types.TryAdd(t.Name, t);
        }
        foreach (var cn in node.GetNodes("CONTRACT"))
        {
            Contracts.Contract? c = null;
            _world.Runtime.Guard(() => c = Contracts.Contract.PeriapsisLoadNode(cn, n => types.TryGetValue(n, out var t) ? t : null!));
            if (c is null)
            {
                Log?.Invoke("Info", "mod contract of class " + cn.GetValue("type") + " not restored: its class is not loaded");
                continue;
            }
            if (Contracts.ContractSystem.Instance.Contracts.Any(x => x.ContractGuid == c.ContractGuid))
                continue;
            Contracts.ContractSystem.Instance.Contracts.Add(c);
            _world.Runtime.Guard(c.PeriapsisRegisterParameters);
        }
        _world.Runtime.Guard(() => GameEvents.Contract.onContractsLoaded.Fire());
    }

    /// <summary>
    /// Plan 1636: the career's world firsts the host has reached, as (body, node) with the node named as the progress tree's field of a body
    /// (<c>orbit</c>, <c>landing</c>, <c>flyBy</c>, <c>escape</c>, <c>splashdown</c>, <c>returnFromOrbit</c>, ...); each is marked complete (unmanned
    /// unless <c>Manned</c>). Contract packs gate their contracts on these (the scanning pack's first tier needs an orbit of the home body).
    /// Returns how many were marked (an unknown body or node is skipped).
    /// </summary>
    public int SupplyProgress(IEnumerable<(string Body, string Node, bool Manned)> reached)
    {
        EnsureWorld(null, null);
        var marked = 0;
        foreach (var (body, node, manned) in reached)
        {
            var tree = ProgressTracking.Instance.GetBodyTree(body);
            if (tree?.GetType().GetField(node)?.GetValue(tree) is ProgressNode n)
            {
                var was = n.IsReached;
                n.PeriapsisSet(true, true, manned);
                tree.PeriapsisSet(true, false);
                marked++;
                // Plan 1639: a node reached now is announced (Contract Configurator's pre-loader then drops its wait after failed generations, so a tier
                // unlocked mid-game is offered at once) [P: the original fires the event when a node is reached].
                if (!was && _world is { } w)
                    w.Runtime.Guard(() => GameEvents.OnProgressReached.Fire(n));
            }
        }
        return marked;
    }

    /// <summary>Plan 1629: our terrain answers the stand-in bodies' terrain systems (<c>PQS.GetSurfaceHeight</c>); bodies it covers get one.</summary>
    public void SupplyTerrain(Func<string, double, double, double?> heightAt)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        GameHooks.TerrainHeight = heightAt;
        if (_world is not null && !_deferTerrain)
            foreach (var b in FlightGlobals.fetch.bodies.ToList())
                _world.EnsureTerrain(b);
    }

    /// <summary>Plan 2098: while true, <see cref="SupplyTerrain"/> and <see cref="SupplyBiomes"/> only set their hooks; <see cref="SupplyTerrainSteps"/> makes the bodies' terrain a body at a time.</summary>
    private bool _deferTerrain;

    /// <summary>
    /// Plan 2098: the head's terrain supply (<paramref name="supply"/> calls <see cref="IExternalModuleProvider.SupplyTerrain"/> and
    /// <see cref="IExternalModuleProvider.SupplyBiomes"/>) with the per-body work moved into units: making a body's terrain system runs the mods' code for
    /// it (2.6 s for the 32 bodies of the 59-folder set, in one frame). The same work in the same order as the one-call form (every body's terrain,
    /// then every body's biome map); a later one-call supply finds the terrain made.
    /// </summary>
    IEnumerator<ExternalStartStep> IExternalStagedStart.SupplyTerrainSteps(Action supply) =>
        new InstallScopedEnumerator<ExternalStartStep>(TerrainSteps(supply), _installRoot);

    private IEnumerator<ExternalStartStep> TerrainSteps(Action supply)
    {
        _deferTerrain = true;
        try
        {
            supply();
        }
        finally
        {
            _deferTerrain = false;
        }
        if (_world is null)
            yield break;
        var bodies = FlightGlobals.fetch.bodies.ToList();
        for (var i = 0; i < bodies.Count; i++)
        {
            yield return new ExternalStartStep(ExternalStartPhase.Terrain, bodies[i].bodyName, i + 1, bodies.Count);
            _world.EnsureTerrain(bodies[i]);
        }
        if (NativeWorld.BiomeLists is null)
            yield break;
        // Plan 2099: the biome maps are one announced unit (about 3 ms a body, 0.1 s for the 32 of the 59-folder set: a frame each would cost more than the work).
        yield return new ExternalStartStep(ExternalStartPhase.Biomes, "", 1, 1);
        for (var i = 0; i < bodies.Count; i++)
            _world.EnsureBiomes(bodies[i]);
    }

    /// <summary>Plan 1685: our biome maps answer the stand-in bodies' biome maps (<c>CBAttributeMapSO</c>: attributes and lookup).</summary>
    public void SupplyBiomes(Func<string, IReadOnlyList<ExternalBiome>?> biomesOf, Func<string, double, double, int?> indexAt)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        NativeWorld.BiomeLists = biomesOf;
        GameHooks.BiomeIndex = indexAt;
        if (_world is not null && !_deferTerrain)
            foreach (var b in FlightGlobals.fetch.bodies.ToList())
                _world.EnsureBiomes(b);
    }

    private ExternalAtmosphere? _atmosphere;

    /// <summary>Plan 1624: each stand-in body's name and the sea-level pressure a mod reads from it, kPa (for the harness and tests).</summary>
    public IReadOnlyList<(string Name, double SeaLevelKpa)> BodyAir() =>
        FlightGlobals.fetch.bodies.Select(b => (b.bodyName, b.GetPressure(0))).ToList();

    /// <summary>
    /// Plan 1624: the bodies' air. A body's <c>GetPressure</c>, <c>GetTemperature</c>, <c>GetDensity</c> and <c>GetSpeedOfSound</c> read it (through
    /// <c>GameHooks.Atmosphere</c>); unset, they read vacuum.
    /// </summary>
    public void SupplyAtmosphere(ExternalAtmosphere atmosphere)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        _atmosphere = atmosphere;
        ApplyAtmosphere();
    }

    private void ApplyAtmosphere()
    {
        var a = _atmosphere;
        GameHooks.Atmosphere = a is null ? null : (name, altitude) => a(name, altitude) is { } s ? (s.PressureKpa, s.TemperatureK, s.Density, s.SpeedOfSound) : null;
    }

    /// <summary>
    /// Plan 2319: the mod roots that existed before the space centre's tick (the flight's craft, made before the first step: a KAS tow bar's connector is
    /// one of them). The original's space centre has no craft, so the space centre's end does not destroy them; the flight that follows keeps them.
    /// Set by the tick, cleared at the space centre's end.
    /// </summary>
    private HashSet<UnityEngine.GameObject> _spaceCentreKeptRoots = new();

    /// <summary>The scene change; <paramref name="tick"/> false when the caller's own tick follows (the flight's first step enters the flight scene).</summary>
    /// <summary>
    /// Plan 1628: the scene's own objects go with it. In the original every object of a scene is destroyed on a scene change unless it (or its root) was
    /// marked <c>DontDestroyOnLoad</c> [P: the engine's scene-load rule]. Here the host's stand-in objects (bodies, vessels, globals, the UI master and
    /// its canvases) live in the same object list and are the host's to keep, so the rule is applied to the roots a mod made: a root not kept whose
    /// hierarchy holds a component of a mod assembly, and whose own components are none of the game stand-in's (a vessel or body carrying a mod's
    /// vessel module stays the host's) [H: that split].
    /// </summary>
    private void DestroySceneObjects(NativeWorld world)
    {
        var mods = new HashSet<System.Reflection.Assembly>(_loader?.Assemblies ?? new List<System.Reflection.Assembly>());
        if (mods.Count == 0)
            return;
        var game = typeof(Part).Assembly;
        var roots = world.Runtime.Objects.Where(g => (bool)g && !g.PeriapsisKeptAcrossScenes && g.transform.parent == null).ToList();
        foreach (var root in roots)
        {
            if (root.GetComponents<Component>().Any(c => c.GetType().Assembly == game))
                continue;
            if (_spaceCentreKeptRoots.Contains(root))
                continue;
            if (root.GetComponentsInChildren<Component>(true).Any(c => mods.Contains(c.GetType().Assembly)))
                world.Runtime.DestroyNow(root);
        }
    }

    /// <summary>
    /// Plan 2154: the main menu's addons made by the staged load, before any scene was entered. The load never sets the scene, so the first scene
    /// entered (a pad launch goes straight to the flight) did not end the menu, and an every-scene addon of it was alive when the scene made its own:
    /// Kopernicus's shadow manager logged "ShadowMan instance already existed?" in its Awake. The original destroys the objects of the scene before
    /// that no addon keeps with <c>DontDestroyOnLoad</c> when a scene loads [P]; only these addons go here (the rest of <see cref="EndScene"/> is not
    /// run for the menu: a full scene end changed what the autopilot's skin set-up found, measured).
    /// </summary>
    private void EndLoadMenuAddons(NativeWorld world)
    {
        foreach (var a in _loadMenuAddons)
            if (a is not null && !a.PeriapsisKeptAcrossScenes && a.gameObject is { PeriapsisKeptAcrossScenes: false } go)
                world.Runtime.DestroyNow(go);
        _loadMenuAddons.Clear();
    }

    private void EnterScene(ExternalScene scene, bool tick)
    {
        if (_scene == scene)
            return;
        using var installScope = new InstallFolderScope(_installRoot);
        LoadedLoader();
        var world = EnsureWorld(null, null);
        // Plan 2317: the original's game always passes the space centre before a flight, so the space centre's addons have run (TAC's SpaceCenterManager
        // starts AddLifeSupport.run, which puts the EVA resources on the kerbal part). Plan 2319: for every mod set, as in the original.
        if (scene == ExternalScene.Flight && (_scene is null || _scene == ExternalScene.MainMenu) && !_sceneEndedEarly)
            EnterScene(ExternalScene.SpaceCentre, tick: true); // tick: the space centre's Start (TAC's SpaceCenterManager runs AddLifeSupport.run there)
        var next = GameSceneOf(scene);
        if (_sceneEndedEarly)
            _sceneEndedEarly = false; // plan 1642: the flight's first part already ended the scene before
        else if (_scene is not null || _flightAddonsStarted)
            EndScene(world, next);
        EndLoadMenuAddons(world);
        _scene = scene;
        // Plan 2360: an entry of the loader's list still without a prefab at a scene start (one the list gained after the load) gets its light prefab, so a
        // mod that walks the list or an unloaded vessel's parts in the scene's first frame finds one (the life-support mod sums their seats; it threw).
        world.Runtime.Guard(() => NativePartHost.BuildLightPrefabs(world));
        // A vessel read through its proto parts (unloaded, or while its parts are hidden for their start) needs a prefab on each part's entry (the mod sums
        // partInfo.partPrefab.CrewCapacity over them and threw): an entry without one takes the part's own full prefab.
        foreach (var v in FlightGlobals.Vessels.Concat(world.Vessels).Distinct())
            foreach (var s in v?.protoVessel?.protoPartSnapshots ?? new List<ProtoPartSnapshot>())
                if (s?.partInfo is { partPrefab: null } info)
                {
                    var name = s.partName ?? "";
                    if (world._prefabs.TryGetValue(name, out var full) || world._prefabs.TryGetValue(name.Replace('_', '.'), out full))
                        info.partPrefab = full;
                    else if ((PartLoader.getPartInfoByName(name) ?? PartLoader.getPartInfoByName(name.Replace('.', '_')))?.partPrefab is { } listed)
                        info.partPrefab = listed; // a part made without a full prefab of its own: the list entry's light prefab
                }
        StartScene(world, scene, next, tick);
        // Plan 2360: a scene's mods may change the part prefabs when they start (the life-support mod gives crewed pods their supplies), so a part's
        // answer from before is asked again.
        _partScales.Clear();
        if (scene == ExternalScene.Flight)
            foreach (var p in _parts.ToList())
                world.Runtime.Guard(p.AdoptPrefabResources);
    }

    /// <summary>
    /// Plan 1642: true when the flight's first part ended the scene before it (see <see cref="EndSceneBeforeFlightParts"/>); the flight's scene start then
    /// does not end it again.
    /// </summary>
    private bool _sceneEndedEarly;

    /// <summary>
    /// Plan 1642: a flight started from the space centre, the editor or the station builds its parts before its first step enters the flight scene. The
    /// scene before ends first, as in the original's load order [P]: the autopilot's core makes its shared name cache on wake only when none is alive,
    /// and the editor's cache, destroyed with the editor after the flight's cores had woken, left the flight with none (its menu threw on every draw).
    /// </summary>
    private void EndSceneBeforeFlightParts(NativeWorld world)
    {
        // Plan 1961: the editor's ship goes before the flight's first part, whatever scene the provider tracked. A craft built by SupplyEditorCraft without
        // a scene start leaves _scene null, so the early return below kept the editor's parts: their MechJeb core was then dispatched OnGUI in the flight
        // (MechJebStateProbe's first-dispatch line: a core on an editor part, not among the flight parts), and its stats ran on the editor's vessel.
        RemoveEditorShip(world);
        if (_scene is null or ExternalScene.Flight || _sceneEndedEarly)
            return;
        EndScene(world, GameScenes.FLIGHT);
        _sceneEndedEarly = true;
        // Plan 1673: the flight's parts are made in the flight scene [P: the original loads the scene, then the vessel], so their modules' OnStart reads
        // the flight's scene flags. They read the editor's before: the aerodynamics mod's geometry module started its editor mesh pass, which gives up on
        // a part outside the editor's ship, and its vessel waited for 40 of 40 geometry modules for good [C: -mods-aero-fly, geoModulesReady 0 of 40].
        // The flight globals become ready when the scene starts (StartScene), as before.
        HighLogic.LoadedScene = GameScenes.FLIGHT;
        HighLogic.LoadedSceneIsFlight = true;
        HighLogic.LoadedSceneIsEditor = false;
        HighLogic.LoadedSceneIsGame = true;
        HighLogic.LoadedSceneHasPlanetarium = true;
        FlightGlobals.ready = false;
    }

    /// <summary>
    /// Plan 1961: removes the editor's ship parts: each stand-in part leaves its vessel and its object is destroyed (its modules stop with it, so none is
    /// dispatched after the scene that made it has gone), and the ship is emptied. Nothing when there is no ship.
    /// </summary>
    private void RemoveEditorShip(NativeWorld world)
    {
        if (_shipHosts.Count == 0 && _editorShipParts.Count == 0)
            return;
        foreach (var old in _shipHosts)
        {
            world.Runtime.Guard(() => old.Remove(world));
            // Plan 2002 (PERIAPSIS_MJ_DIAG=1, changes nothing): whether the removed part's object and modules are destroyed.
            if (Periapsis.ModHost.Native.Engine.MechJebStateProbe.On)
                Periapsis.ModHost.Native.Engine.MechJebStateProbe.NoteRemoved(old.Part);
        }
        _shipHosts.Clear();
        _editorHostCache.Clear(); // plan 2075: the stand-ins above are gone
        _editorShipParts.Clear();
        if (EditorLogic.fetch != null)
            EditorLogic.fetch.ship.parts.Clear();
    }

    private void EndScene(NativeWorld world, GameScenes next)
    {
        {
            world.Runtime.Guard(() => GameEvents.onGameSceneLoadRequested.Fire(next));
            // Plan 1628: the toolbar is torn down while the scene's objects still live (its unreadifying event comes with the scene load request [P]), so
            // a mod that closes its window on that event (Dynamic Battery Storage) still can; slice 15 fired it after the addons were gone.
            world.Runtime.Guard(() => KSP.UI.Screens.ApplicationLauncher.EndScene(next));
            // Plan 1642: the editor's ship goes with the editor [P: the original destroys the scene's parts]. Its parts' modules lived on into the flight:
            // the autopilot's core on the editor's copy of the craft held the toolbar button it had made in the editor, so the flight's core never made one.
            if (_scene == ExternalScene.Editor)
                RemoveEditorShip(world);
            SaveLiveScenarios();
            foreach (var s in _liveScenarios)
                world.Runtime.DestroyNow(s.gameObject);
            _liveScenarios.Clear();
            ScenarioRunner.PeriapsisLoaded.Clear();
            foreach (var a in _sceneAddons.Concat(FlightAddons).ToList())
                if (a is not null && !a.PeriapsisKeptAcrossScenes && a.gameObject is { PeriapsisKeptAcrossScenes: false } go)
                    world.Runtime.DestroyNow(go);
            _sceneAddons.Clear();
            FlightAddons.Clear();
            DestroySceneObjects(world);
            if (_scene == ExternalScene.Editor)
                world.Runtime.Guard(() => DestroyEditorExtents(world)); // plan 2340: after the addons, which may restore them on their way out
            _spaceCentreKeptRoots.Clear(); // plan 2319: the space centre's tick is over
        }
    }

    /// <summary>
    /// Plan 2024: a mod behaviour whose toolbar-button field is still null when it is disabled (its addon never added a button, so the mod's OnDisable
    /// reads null and throws before it unsubscribes) gets the host's own unlisted button. The button is on no toolbar, so the mod's later removal is a no-op.
    /// Plan 2161: not in the main menu, which has no toolbar.
    /// </summary>
    internal static void GiveLauncherFallback(MonoBehaviour behaviour)
    {
        // Plan 2161: only where there is a toolbar. The main menu has none [P] (Instance is null there), so a button field stays null as in the original:
        // a mod's own null test skips its removal call (Kopernicus's ToolbarButton.OnDestroy reads Instance only when its button is set, and threw once
        // a boot when the fallback set it). Kerbal Changelog's case (plan 2024) is a scene with a toolbar, where this still gives the button.
        if (KSP.UI.Screens.ApplicationLauncher.Instance is null)
            return;
        for (var type = behaviour.GetType(); type is not null && type != typeof(MonoBehaviour); type = type.BaseType)
            foreach (var field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                if (field.FieldType == typeof(KSP.UI.Screens.ApplicationLauncherButton) && field.GetValue(behaviour) is null)
                    field.SetValue(behaviour, new KSP.UI.Screens.ApplicationLauncherButton());
    }

    /// <summary>Plan 2024: a "once" addon's game object is kept across scenes (DontDestroyOnLoad), as the original keeps it; its <c>OnDisable</c> runs at quit.</summary>
    private static void KeepOnceAddons(IEnumerable<MonoBehaviour> addons)
    {
        foreach (var behaviour in addons)
        {
            if (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<KSPAddon>(behaviour.GetType(), false) is { once: true } && behaviour.gameObject is { } onceObject)
                UnityEngine.Object.DontDestroyOnLoad(onceObject);
        }
    }

    /// <summary>
    /// Plan 2319: the space centre's tick (its addons' Start) with the flight's craft out of it, as the original's space centre has no craft. The craft
    /// made before the tick (its parts and their objects, and the vessels' loaded state) are hidden and unloaded for the tick and come back after it, so
    /// no part module or vessel module runs or hears its vessel load in the space centre (the flight then announces the load itself). The roots that
    /// exist now are kept at the space centre's end (<see cref="_spaceCentreKeptRoots"/>).
    /// </summary>
    private void TickSpaceCentreWithoutCraft(NativeWorld world)
    {
        _spaceCentreKeptRoots = new HashSet<UnityEngine.GameObject>(world.Runtime.Objects.Where(g => (bool)g && g.transform.parent == null));
        var loadedVessels = new List<Vessel>();
        var hidden = new List<UnityEngine.GameObject>();
        foreach (var v in world.Vessels)
        {
            if (v is { loaded: true })
            {
                loadedVessels.Add(v);
                v.loaded = false;
            }
            if (v?.gameObject is { activeSelf: true } vgo)
                hidden.Add(vgo);
            foreach (var p in v?.parts ?? new List<Part>())
                if (p?.gameObject is { activeSelf: true } pgo)
                    hidden.Add(pgo);
        }
        foreach (var g in hidden)
            g.SetActive(false);
        world.Tick(0.02); // their Start
        foreach (var g in hidden)
            g.SetActive(true);
        foreach (var v in loadedVessels)
            v.loaded = true;
    }

    private void StartScene(NativeWorld world, ExternalScene scene, GameScenes next, bool tick)
    {
        var loader = LoadedLoader();
        HighLogic.LoadedScene = next;
        HighLogic.LoadedSceneIsFlight = scene == ExternalScene.Flight;
        // Plan 1642: the flight globals are ready only in a flight [P: the original's flag; the autopilot's core steps its modules whenever it is set,
        // and its flight recorder threw in the editor, where the craft's body is not one of the flight's bodies].
        FlightGlobals.ready = scene == ExternalScene.Flight;
        HighLogic.LoadedSceneIsEditor = scene == ExternalScene.Editor;
        HighLogic.LoadedSceneIsGame = scene != ExternalScene.MainMenu;
        HighLogic.LoadedSceneHasPlanetarium = scene is ExternalScene.Flight or ExternalScene.TrackingStation or ExternalScene.SpaceCentre;
        // Plan 1622: the editor scene has its EditorLogic (its craft) before the scene's addons start.
        if (scene == ExternalScene.Editor && EditorLogic.fetch == null)
            world.Runtime.Guard(() => EditorLogic.fetch = new GameObject("EditorLogic").AddComponent<EditorLogic>());
        // Plan 2340: the editor's limit objects (bounds, cameras, the building) exist before the scene's addons start, as the original's scene holds them.
        if (scene == ExternalScene.Editor)
            world.Runtime.Guard(() => MakeEditorExtents(world));
        // Plan 2315: a scenario's OnLoad runs after the scene's addons have started (below), not before: TacLifeSupport's OnLoad calls the
        // TACEditorFilter instance its SpaceCentre addon creates in Awake, and read null here (a new game's empty node reached that call).
        var pendingScenarios = new List<(ScenarioModule Module, StubNode Saved)>();
        foreach (var t in loader.Scenarios)
        {
            var attr = NativeModLoader.Scenario(t);
            if (attr is null || !attr.tgtScenes.Contains(next))
                continue;
            ScenarioModule? module = null;
            world.Runtime.Guard(() => module = (ScenarioModule)new GameObject(t.Name).AddComponent(t));
            if (module is null)
                continue;
            world.Runtime.Guard(module.OnAwake);
            var saved = _scenarioNodes.TryGetValue(t.Name, out var n) ? n : new StubNode("SCENARIO");
            pendingScenarios.Add((module, saved));
        }
        // Plan 1636: a game scene has the career's funds and reputation keepers (Contract Configurator's offer limit reads the reputation; with no
        // keeper it threw). The host's values come through SupplyCareer; until then both are 0 [H: the host's mode is not passed; a sandbox has none].
        if (scene != ExternalScene.MainMenu)
            SupplyCareer(Funding.Instance?.Funds ?? 0.0, Reputation.Instance?.reputation ?? 0f);
        // Plan 1635: the planetary system spawns once, before the first game scene: its addons start (Contract Configurator loads its contract types
        // there) and the system's ready event fires (no frame of its own: a frame here ran the flight's part scripts before the flight was set up,
        // DMagic's seismic hammer threw) [P: the original's load order, as its modding reference describes it].
        if (scene != ExternalScene.MainMenu)
            RestoreContracts(); // plan 1644: the mods' contract classes are loaded now
        var startup = StartupOf(scene);
        var made = new List<MonoBehaviour>();
        // Plan 1898: the space centre's buildings are stand-in objects a mod's addon re-prices, so they exist before the addons start.
        if (scene == ExternalScene.SpaceCentre)
            world.Runtime.Guard(EnsureSpaceCentreBuildings);
        // Plan 1804: a "once" addon is made once per session, whatever scene starts it (the original's loader keeps the set for the session): a set per scene
        // made TweakScale's watch dog run again in the space centre after the editor and it found its PartDB assembly already loaded ("Houston" dialog).
        // Such an addon also outlives its scene, as the original's once addons do.
        // Plan 2024: a toolbar still ready from an earlier scene has fired its ready event already, so the addons started here would never add their
        // button (Kerbal Changelog's launcher stayed null, and its OnDisable then threw on it at the scene's end). The toolbar is torn down first.
        if (KSP.UI.Screens.ApplicationLauncher.Ready)
            world.Runtime.Guard(() => KSP.UI.Screens.ApplicationLauncher.EndScene(next));
        // plan 2276: the stock menu object Kopernicus's MainMenuFixer looks up, before the addons' Awake. The first load makes it in EnsureWorldSteps.
        if (scene == ExternalScene.MainMenu && !_sceneAddons.Any(a => a is MainMenu))
            world.Runtime.Guard(() => made.Add(SpawnMainMenuStandIn()));
        world.Runtime.Guard(() => made.AddRange(loader.StartAddons(startup, _once)));
        KeepOnceAddons(made);
        _sceneAddons.AddRange(made);
        if (scene == ExternalScene.Flight)
        {
            FlightAddons.AddRange(made);
            _flightAddonsStarted = true;
        }
        // Plan 2360: the game's saved flight state holds the flight's vessels before the scenarios load, as the original's does (a launched craft is in it
        // when the flight scene loads) [P]. The life-support mod builds its record of each vessel from that list in OnLoad; its process controllers read
        // the record in their Start and threw on a vessel it did not know.
        if (scene == ExternalScene.Flight)
            world.Runtime.Guard(SyncFlightStateVessels);
        // Plan 2315: the scenario modules' persistent fields, then OnLoad, now that the scene's addons exist (see above).
        foreach (var (module, saved) in pendingScenarios)
        {
            world.Runtime.Guard(() => module.Load(saved)); // plan 1631: its persistent fields, then OnLoad
            _liveScenarios.Add(module);
            ScenarioRunner.PeriapsisLoaded.Add(module);
        }
        // Plan 1898: the level event follows the addons' Start when the scene ticks (a mod's addon subscribes to it in Start, so an event before the tick
        // never reached the space centre's building-levels mod: its prices stayed the stock ones).
        if (!tick)
            world.Runtime.Guard(() => GameEvents.onLevelWasLoaded.Fire(next));
        // Plan 1642: the stock alarm clock starts in every game scene, the flight included (its patch points: a mod that disables it does so here).
        if (scene != ExternalScene.MainMenu)
            world.Runtime.Guard(AlarmClockScenario.PeriapsisStartScene);
        if (!tick)
            return;
        if (scene == ExternalScene.SpaceCentre)
            TickSpaceCentreWithoutCraft(world);
        else
            world.Tick(0.02); // their Start
        world.Runtime.Guard(() => GameEvents.onLevelWasLoaded.Fire(next));
        if (scene != ExternalScene.MainMenu)
            KSP.UI.Screens.ApplicationLauncher.MakeReady();
        world.Runtime.Guard(() => GameEvents.onLevelWasLoadedGUIReady.Fire(next));
        if (scene == ExternalScene.Editor)
        {
            // Plan 1622: the editor has loaded its craft and its engineer's report [H: the order; the craft is the stand-in editor's ship, a new one].
            var ship = EditorLogic.fetch?.ship ?? new ShipConstruct();
            world.Runtime.Guard(() => GameEvents.onEditorLoad.Fire(ship, KSP.UI.Screens.CraftBrowserDialog.LoadType.Normal));
            world.Runtime.Guard(() => GameEvents.onGUIEngineersReportReady.Fire());
            // Plan 2158: the editor's part list is built and its toolbar is ready: a mod adds its categories now (Community Category Kit's subcategories
            // of the function filter), which the head reads through PartFilters [P: the original fires this event as the editor's GUI is made].
            world.Runtime.Guard(KSP.UI.Screens.PartCategorizer.PeriapsisBeginEditor);
            world.Runtime.Guard(() => GameEvents.onGUIEditorToolbarReady.Fire());
            world.Runtime.Guard(KSP.UI.Screens.PartCategorizer.PeriapsisEndEditor);
            _partFilters = null;
        }
        GuiPass();
    }


    private bool _pSystemSpawned;

    /// <summary>
    /// Plan 2360: puts the proto vessel of every flight vessel into <c>HighLogic.CurrentGame.flightState</c> (once each) and drops the ones whose vessel
    /// has gone. Only vessels with a proto vessel are listed.
    /// </summary>
    private static void SyncFlightStateVessels()
    {
        if (HighLogic.CurrentGame?.flightState is not { } state)
            return;
        var live = new HashSet<ProtoVessel>();
        foreach (var v in FlightGlobals.Vessels)
            if (v?.protoVessel is { } pv)
            {
                // The saved list names each vessel by its id (the mod skips an entry with an empty one).
                if (pv.vesselID == Guid.Empty)
                    pv.vesselID = v.id;
                live.Add(pv);
            }
        state.protoVessels.RemoveAll(pv => pv is null || (pv.vesselRef is not null && !live.Contains(pv)));
        foreach (var pv in live)
            if (!state.protoVessels.Contains(pv))
                state.protoVessels.Add(pv);    }

    /// <summary>
    /// Plan 1635: the contract system's offer pass (the space centre's mission control). Every concrete contract class of a loaded mod is registered with
    /// the contract system, each is asked to generate one contract per prestige level (<paramref name="perPrestige"/> tries), and those generated are offered.
    /// Returns what was offered: the class, the title and the prestige. Our own career contracts are separate (not merged [H: a later slice]).
    /// </summary>
    public IReadOnlyList<(string Type, string Title, string Prestige)> OfferContracts(int perPrestige = 1)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        LoadedLoader();
        var world = EnsureWorld(null, null);
        foreach (var asm in LoadedLoader().Assemblies)
        {
            Type?[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException e)
            {
                types = e.Types;
            }
            foreach (var t in types)
                if (t is { IsAbstract: false, ContainsGenericParameters: false } && typeof(Contracts.Contract).IsAssignableFrom(t) && !Contracts.ContractSystem.ContractTypes.Contains(t))
                    Contracts.ContractSystem.ContractTypes.Add(t);
        }
        var offered = Contracts.ContractSystem.Instance.PeriapsisOffer(f =>
        {
            Contracts.Contract? c = null;
            world.Runtime.Guard(() => c = f());
            return c!;
        }, perPrestige);
        var list = new List<(string, string, string)>();
        foreach (var c in offered)
        {
            var title = "";
            world.Runtime.Guard(() => title = c.Title ?? "");
            list.Add((c.GetType().Name, title, c.Prestige.ToString()));
        }
        return list;
    }

    /// <summary>Plan 1635: opens the space centre's mission control screen (the mod's own screen code finds it through <c>MissionControl.Instance</c>) and
    /// lists the offered contracts in it; one frame runs.</summary>
    public KSP.UI.Screens.MissionControl OpenMissionControl()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var world = EnsureWorld(null, null);
        KSP.UI.Screens.MissionControl? mc = null;
        world.Runtime.Guard(() => mc = KSP.UI.Screens.MissionControl.PeriapsisOpen());
        world.Runtime.Guard(() => mc!.RebuildContractList());
        world.Tick(0.02);
        return mc!;
    }

    /// <inheritdoc />
    public void SceneStep(double seconds)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null || _scene is null or ExternalScene.Flight)
            return;
        GameHooks.WarpRate = 1.0;
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark(); // plan 2076: the scene step's own parts (the editor's mod work)
        _world.Tick(seconds);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.scene-tick", ref lap);
        UpdateContracts(); // plan 1644
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.scene-contracts", ref lap);
        GuiPass();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.scene-gui", ref lap);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Plan 2322: the scene's world ticks once for the game-clock step, with the game's universal time and warp rate set for it (a life-support mod reads
    /// the time since its last tick from them). Only the scene's own modules run; a loaded vessel is not stepped.
    /// </remarks>
    public void StepClock(double seconds, double universalTime, double warpRate)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null || _scene is null or ExternalScene.Flight || seconds <= 0.0)
            return;
        GameHooks.UniversalTime = universalTime;
        GameHooks.WarpRate = warpRate;
        Planetarium.fetch.time = universalTime;
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        _world.Tick(seconds);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.clock-tick", ref lap);
    }

    private void SaveLiveScenarios()
    {
        foreach (var s in _liveScenarios)
        {
            var node = new StubNode("SCENARIO");
            node.AddValue("name", s.GetType().Name);
            node.AddValue("scene", string.Join(", ", (NativeModLoader.Scenario(s.GetType())?.tgtScenes ?? Array.Empty<GameScenes>()).Select(g => ((int)g).ToString(System.Globalization.CultureInfo.InvariantCulture))));
            if (_world!.Runtime.Guard(() => s.Save(node)))
                _scenarioNodes[s.GetType().Name] = node;
        }
    }

    /// <inheritdoc />
    public string? SaveScenarios()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is not null)
        {
            SaveLiveScenarios();
            // Plan 1644: the active mod contracts (a loaded node not yet restored is kept as it was).
            if (_savedContracts is null)
            {
                if (SaveContracts() is { } contracts)
                    _scenarioNodes[ContractsScenarioName] = contracts;
                else
                    _scenarioNodes.Remove(ContractsScenarioName);
            }
        }
        if (_scenarioNodes.Count == 0)
            return null;
        var elements = _scenarioNodes.Values.Select(n => (ConfigElement)NodeConvert.ToData(n)).ToArray();
        return ConfigWriter.WriteToString(new ConfigFile(elements));
    }

    /// <inheritdoc />
    public void LoadScenarios(string? text)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        _scenarioNodes.Clear();
        if (string.IsNullOrWhiteSpace(text))
            return;
        ConfigParseResult parsed;
        try
        {
            parsed = ConfigParser.Parse(text);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return;
        }
        if (parsed.File is null)
            return;
        foreach (var n in parsed.File.Nodes)
            if (n.Name == "SCENARIO" && n.GetValues("name") is { Count: > 0 } names)
                _scenarioNodes[names[0].Trim()] = NodeConvert.ToStub(n);
        // Plan 1644: the active mod contracts come back when the next scene has the mods loaded (RestoreContracts).
        _savedContracts = _scenarioNodes.TryGetValue(ContractsScenarioName, out var saved) ? saved : null;
    }

    private IReadOnlyList<ExternalGuiWindow> _guiWindows = Array.Empty<ExternalGuiWindow>();
    private readonly GuiWindowModels _windowModels = new();

    /// <summary>
    /// Plan 1617: one frame of immediate-mode GUI: every started behaviour's OnGUI, recorded (<see cref="Periapsis.ModHost.Native.Gui.GuiRecorder"/>) and converted
    /// to the sim's model. Run after every step. Plan 1987: the frame is the engine's two OnGUI calls, a Layout call and then a Repaint call (the
    /// Repaint call's windows are the model); an input (<see cref="GuiInput"/>) runs its own event call after a Layout call.
    /// </summary>
    public void GuiPass()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        if (_world is null)
            return;
        // Plan 1987: a frame is the engine's two OnGUI calls, a Layout pass and then the Repaint pass that shows the windows.
        RunGuiPass(UnityEngine.EventType.Layout);
        RunGuiPass(UnityEngine.EventType.Repaint);
        PublishGuiPass();
    }

    /// <summary>
    /// Plan 1987: one OnGUI call of the engine: every started behaviour's OnGUI with <c>Event.current</c> of <paramref name="type"/>, recorded. A
    /// layout pass's windows are not published (see <see cref="PublishGuiPass"/>).
    /// </summary>
    private void RunGuiPass(UnityEngine.EventType type)
    {
        if (_world is null)
            return;
        _recentPassTypes.Add(type);
        if (_recentPassTypes.Count > 16)
            _recentPassTypes.RemoveAt(0);
        // Plan 1932 (PERIAPSIS_MOD_LAPS=1): the OnGUI sends of every behaviour, then the window models (the recorder's windows to the model).
        var lapG = ModLapsOn ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        Periapsis.ModHost.Native.Gui.GuiRecorder.BeginPass(type);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.gui.begin-pass", ref lapG);
        // Plan 1945: a MechJeb module's state before its OnGUI (PERIAPSIS_MJ_DIAG=1; the probe changes nothing).
        _world.Runtime.SendToAll("OnGUI", b =>
        {
            Periapsis.ModHost.Native.Engine.MechJebStateProbe.Before(b, "OnGUI");
            Periapsis.ModHost.Native.Gui.GuiRecorder.BeginBehaviour(b.GetType().FullName ?? b.GetType().Name);
        });
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.gui.onGUI-send", ref lapG);
        Periapsis.ModHost.Native.Gui.GuiRecorder.EndPass();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.gui.end-pass", ref lapG);
    }

    /// <summary>Plan 1987: the repaint pass's windows become the sim's model (after the Repaint pass, never a layout pass).</summary>
    private void PublishGuiPass()
    {
        var lapG = ModLapsOn ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        // Plan 1960: a window that drew what it drew last pass keeps its model (GuiWindowModels); the window's diagnostic key is a tuple (a string
        // concatenation per window per pass was the cost).
        _guiWindows = _windowModels.Convert(Periapsis.ModHost.Native.Gui.GuiRecorder.LastFrame);
        // Plan 2036: a window closed with no button stays hidden while the mod keeps drawing it; once a pass does not show it, it is forgotten and its next show is seen.
        if (_hiddenWindows.Count > 0)
        {
            var shown = new HashSet<(string Owner, int Id)>();
            foreach (var w in Periapsis.ModHost.Native.Gui.GuiRecorder.LastFrame)
                if (w.Id != Periapsis.ModHost.Native.Gui.GuiRecorder.ScreenWindowId)
                    shown.Add((w.Owner, w.Id));
            _hiddenWindows.RemoveWhere(k => !shown.Contains(k));
            _guiWindows = _guiWindows.Where(w => w.Screen || !_hiddenWindows.Contains((w.Owner, w.Id))).ToList();
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("np.gui.window-models", ref lapG);
        GuiPasses++;
        foreach (var w in _guiWindows)
            if (!w.Screen)
            {
                var seenKey = (w.Owner, w.Title);
                _windowSeen[seenKey] = _windowSeen.TryGetValue(seenKey, out var seen) ? (seen.First, GuiPasses) : (GuiPasses, GuiPasses);
            }
    }

    private readonly Dictionary<(string Owner, string Title), (int First, int Last)> _windowSeen = new();

    /// <summary>Plan 1684 (diagnostics): GUI passes run, and for each window title the first and last pass it was drawn in.</summary>
    public int GuiPasses { get; private set; }

    /// <summary>Plan 1684 (diagnostics): the canvas objects under the objects named <paramref name="name"/>, and the other root canvases.</summary>
    public IReadOnlyList<string> CanvasTree(string name) => _world is null ? Array.Empty<string>() : Periapsis.ModHost.Native.Gui.CanvasUiRecorder.Tree(name);

    /// <summary>Plan 2064 (diagnostic): each named asset of an asset bundle file as the host loads it (its object, children and component count).</summary>
    public IReadOnlyList<string> BundleDump(string path)
    {
        var lines = new List<string>();
        var bundle = AssetBundle.LoadFromFile(path);
        if (bundle is null)
            return new[] { "no bundle at " + path };
        foreach (var name in bundle.GetAllAssetNames())
        {
            var asset = bundle.LoadAsset(name);
            lines.Add(asset is GameObject go
                ? $"{name}: {go.name} children={go.transform.childCount} components={go.GetComponents<Component>().Length}"
                : $"{name}: {asset?.GetType().Name ?? "null"}");
        }
        // The script components the reader could not find a type for (a prefab whose MonoBehaviour class is not loaded has no script).
        var file = Periapsis.Data.Bundles.BundleFile.Read(path);
        foreach (var g in file.Objects.GroupBy(o => o.TypeName).OrderByDescending(g => g.Count()))
            lines.Add($"objects {g.Key}: {g.Count()}");
        var prefabs = new Bundles.BundlePrefabs(file);
        foreach (var m in prefabs.MissingScripts.Distinct())
            lines.Add("missing script " + m);
        return lines;
    }

    public IEnumerable<string> WindowsSeen() => _windowSeen.Select(kv => $"{kv.Key.Owner} '{kv.Key.Title}' passes {kv.Value.First}-{kv.Value.Last}");

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnityEngine.Texture2D, string> TextureKeys = new();
    private static int _nextTextureKey;

    /// <summary>
    /// Plan 1625: a texture that holds pixels (a decoded bundle texture, one a mod painted or loaded from an image) is published to
    /// <see cref="ExternalTextures"/> under a key of its own, again only when its version changed; the element then names that key. Null for a texture
    /// without pixels (the element keeps the texture's database name).
    /// </summary>
    public static string? PublishedTexture(UnityEngine.Texture2D? tex)
    {
        if (tex is null || !tex.PeriapsisHasPixels)
            return null;
        var key = TextureKeys.GetValue(tex, t => ExternalTextures.Prefix + System.Threading.Interlocked.Increment(ref _nextTextureKey) + ":" + t.name);
        if (ExternalTextures.VersionOf(key) != tex.PeriapsisVersion)
            ExternalTextures.Publish(key, tex.width, tex.height, tex.PeriapsisVersion, tex.PeriapsisRgbaTopDown());
        return key;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnityEngine.RenderTexture, string> RenderTextureKeys = new();

    /// <summary>
    /// Plan 1901: a render texture a camera drew (<see cref="UnityEngine.CameraRaster"/>: KIS's item icons) is published under a key of its own, again only
    /// when its version changed. Null for a texture no camera has drawn (the element keeps the texture's database name).
    /// </summary>
    public static string? PublishedRenderTexture(UnityEngine.RenderTexture? tex)
    {
        if (tex is null || tex.PeriapsisVersion == 0 || tex.width <= 0 || tex.height <= 0)
            return null;
        var key = RenderTextureKeys.GetValue(tex, t => ExternalTextures.Prefix + System.Threading.Interlocked.Increment(ref _nextTextureKey) + ":render");
        // Plan 2198: a picture of a part's icon model names the part, so the head can draw the editor's picture of it (CameraRaster.DrawnParts).
        if (UnityEngine.CameraRaster.DrawnParts.TryGetValue(tex, out var shownPart))
            ExternalTextures.SetPart(key, shownPart);
        if (ExternalTextures.VersionOf(key) != tex.PeriapsisVersion)
            ExternalTextures.Publish(key, tex.width, tex.height, tex.PeriapsisVersion, tex.PeriapsisRgbaTopDown());
        return key;
    }

    /// <inheritdoc />
    public IReadOnlyList<ExternalGuiWindow> GuiWindows() => _guiWindows;

    /// <summary>Plan 2036: the windows the player closed with no toolbar button behind them (hidden until the mod shows them again).</summary>
    private readonly HashSet<(string Owner, int Id)> _hiddenWindows = new();

    /// <summary>
    /// Plan 2036: the head's own panels, in the drawing area's pixels (top-down, origin top left), which a mod window first shown over is moved off
    /// (<see cref="Periapsis.ModHost.Native.Gui.GuiRecorder.FreeSpot"/>). The head sets it; it is read at each first show.
    /// </summary>
    public static Func<IReadOnlyList<(float X, float Y, float W, float H)>>? GuiReservedSource
    {
        get => Periapsis.ModHost.Native.Gui.GuiRecorder.ReservedSource;
        set => Periapsis.ModHost.Native.Gui.GuiRecorder.ReservedSource = value;
    }

    /// <summary>Plan 2043 (harness diagnostic): whether the window layer moved a window (its first-show centring or a head panel's push), not the mod.</summary>
    public static bool GuiWindowHostPlaced(string owner, int id) => Periapsis.ModHost.Native.Gui.GuiRecorder.IsHostPlaced(owner, id);

    /// <summary>Plan 2036: whether a head panel is shown but not laid out yet (a first show waits for it, <see cref="GuiReservedSource"/>).</summary>
    public static Func<bool>? GuiReservedPending
    {
        get => Periapsis.ModHost.Native.Gui.GuiRecorder.ReservedPending;
        set => Periapsis.ModHost.Native.Gui.GuiRecorder.ReservedPending = value;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Plan 2036: a window of a canvas is closed by the button its anchor belongs to (<see cref="Periapsis.ModHost.Native.Gui.CanvasUiRecorder.ButtonOwnerOf"/>);
    /// an immediate-mode window by the lit button whose type shares the most leading namespace segments with the window's type (a heuristic [H]: the
    /// mod's toolbar button and its window are in one mod's namespace). Pressing the lit button turns it off, so the mod's own callback clears its state.
    /// </remarks>
    /// <summary>Plan 2036 (harness diagnostic): the last close X's decision (window, its button, the key pressed or none).</summary>
    public string LastGuiClose { get; private set; } = "";

    /// <summary>Plan 2063 (diagnostic): the object graph under a window's draw target (<see cref="ModWindowVisibility.Describe"/>), or none.</summary>
    /// <summary>Plan 2063 (diagnostic): whether the window's own close button's queued click was taken by the last pass (the button's GUI.Button answered it).</summary>
    public bool CloseClickTaken(string owner, int id) =>
        CloseButtonOf(owner, id) is { } button && Periapsis.ModHost.Native.Gui.GuiRecorder.LastTaken.Contains(button.Key);

    /// <summary>
    /// Plan 2069: the tab of a Kerbal Engineer editor overlay: the toggle its screen layer draws (the owner's screen layer, the element with a key and a
    /// caption), or null. The head draws it as the overlay's header; a click on it is the overlay's own open/close.
    /// </summary>
    private ExternalGuiElement? OverlayTabOf(string owner) =>
        _guiWindows.Where(w => w.Screen && w.Owner == owner).SelectMany(w => w.Elements)
            .FirstOrDefault(e => e.Kind == ExternalGuiKind.Toggle && e.Key.Length > 0 && e.Text.Length > 0);

    /// <summary>Plan 2063: the window's own close button (a text-less button in its top-right strip), or null.</summary>
    private ExternalGuiElement? CloseButtonOf(string owner, int id)
    {
        var window = _guiWindows.FirstOrDefault(w => !w.Screen && w.Owner == owner && w.Id == id);
        return window?.Elements.FirstOrDefault(e => e.Kind == ExternalGuiKind.Button && e.Text.Length == 0 && e.Y < window.TitleStrip + 4
            && e.X > window.Width - 48 && e.ClipIndex < 0);
    }

    /// <summary>Plan 2069 (diagnostic): what the window's last pass was passed, moved by and answered with (<c>GuiRecorder.WindowNotes</c>).</summary>
    public string WindowNote(string owner, int id) =>
        Periapsis.ModHost.Native.Gui.GuiRecorder.WindowNotes.TryGetValue($"{owner}|{id}", out var note) ? note : "";

    public bool? WindowFlag(string owner, int id) =>
        Periapsis.ModHost.Native.Gui.GuiRecorder.TargetOf(owner, id) is { } target ? ModWindowVisibility.ShownOf(target) : null;

    public List<string> WindowTargetGraph(string owner, int id) =>
        Periapsis.ModHost.Native.Gui.GuiRecorder.TargetOf(owner, id) is { } target ? ModWindowVisibility.Describe(target) : new List<string>();

    public void GuiClose(string owner, int id)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        // Plan 2069: a Kerbal Engineer editor overlay closes by its own tab (the toggle its screen layer draws above the window; KER's clickToOpen). A click
        // on the tab turns the overlay's open flag off, and the same tab opens it again. The rail button would switch the whole Build window off instead.
        if (owner.StartsWith(Periapsis.Sim.World.ExternalGuiOwners.KerOverlayPrefix, StringComparison.Ordinal) && OverlayTabOf(owner) is { } tab
            && _guiWindows.Any(w => !w.Screen && w.Owner == owner && w.Id == id))
        {
            GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, tab.Key));
            LastGuiClose = $"{owner}|{id} tab={tab.Key}";
            return;
        }
        var key = ToolbarKeyForWindow(owner, id);
        // Plan 2036 (diagnostic, read by the harness): what the close decided for the window.
        LastGuiClose = $"{owner}|{id} button={Periapsis.ModHost.Native.Gui.CanvasUiRecorder.ButtonOwnerOf(owner, id) ?? "none"} key={key ?? "none"}";
        if (key is not null)
        {
            ToolbarPress(key);
            return;
        }
        // Plan 2063, route (a): a window that draws its own close button in its top-right strip (MechJeb's X, a button with no text) gets a real
        // click on it, queued like a player's press (down, then up on the next pass). The mod's own close code then sets what its save reads, and
        // the window stops being drawn. Nothing is hidden here: a hidden window would never take the queued press.
        var shownWindow = _guiWindows.FirstOrDefault(w => !w.Screen && w.Owner == owner && w.Id == id);
        var ownClose = CloseButtonOf(owner, id);
        if (shownWindow is not null && ownClose is not null)
        {
            // A head click on a recorded button is Click(key) (ExternalGuiLayer.Press sends it for every button, plan 2047's screen buttons too): the
            // answer is queued for the control's own GUI.Button in the next pass.
            GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, ownClose.Key));
            LastGuiClose += $" ownClose={ownClose.Key}";
            return;
        }
        // Plan 2063, route (b) (fallback when the window has no close button): the mod's shown state goes off with the close (its draw target's
        // enabled flag), so the mod saves the window closed and it does not come back at the next launch. Hiding alone left the mod's flag True.
        var turned = ModWindowVisibility.TurnOff(Periapsis.ModHost.Native.Gui.GuiRecorder.TargetOf(owner, id), owner, shownWindow?.Title ?? "",
            shownWindow is null ? null : (shownWindow.X, shownWindow.Y, shownWindow.Width, shownWindow.Height));
        LastGuiClose += $" shownOff={(turned is null ? "none" : turned.GetType().FullName)}";
        _hiddenWindows.Add((owner, id));
        _guiWindows = _guiWindows.Where(w => w.Screen || w.Owner != owner || w.Id != id).ToList();
    }

    /// <summary>Plan 2036: the key of the lit toolbar button a window belongs to, or null (no button).</summary>
    private string? ToolbarKeyForWindow(string owner, int id)
    {
        var canvasButton = owner.StartsWith("Canvas:", StringComparison.Ordinal) ? Periapsis.ModHost.Native.Gui.CanvasUiRecorder.ButtonOwnerOf(owner, id) : null;
        if (owner.StartsWith("Canvas:", StringComparison.Ordinal) && canvasButton is null)
            return null;
        string? best = null;
        var bestShared = 0;
        foreach (var b in ToolbarButtons())
        {
            if (!b.On || string.IsNullOrEmpty(b.Owner))
                continue;
            var shared = canvasButton is not null ? (b.Owner == canvasButton ? int.MaxValue : 0) : SharedNamespaceSegments(owner, b.Owner);
            if (shared > bestShared)
            {
                bestShared = shared;
                best = b.Key;
            }
        }
        return best;
    }

    /// <summary>Plan 2036: how many leading dot-separated segments two type names share (<c>Mod.Gui.Window</c> and <c>Mod.Toolbar</c>: 1).</summary>
    private static int SharedNamespaceSegments(string a, string b)
    {
        var x = a.Split('.');
        var y = b.Split('.');
        var n = 0;
        while (n < x.Length && n < y.Length && x[n] == y[n])
            n++;
        return n;
    }

    /// <summary>Renders the camera rasteriser has made so far (the harness reads the change over a stretch of frames).</summary>
    public long CameraRenderCount => UnityEngine.CameraRaster.RenderCount;

    /// <summary>Camera renders skipped because nothing the picture depends on had changed.</summary>
    public long CameraRenderSkips => UnityEngine.CameraRaster.SkipCount;

    /// <summary>What the camera rasteriser's last real render covered, and which part of the scene changed to cause the last one that differed (harness).</summary>
    public string CameraProbe => UnityEngine.CameraRaster.LastDraw + " | " + UnityEngine.CameraRaster.Probe + " | why " + UnityEngine.CameraRaster.ChangedWhy + " | changes " + UnityEngine.CameraRaster.Changes + " | throttled " + UnityEngine.CameraRaster.ThrottleCount + " | cost " + string.Join(" ## ", UnityEngine.CameraRaster.CostByCamera.OrderByDescending(p => p.Value.Total).Take(8).Select(p => $"{p.Key}: {p.Value.Calls} calls {p.Value.Total:0.0} ms (worst {p.Value.Max:0.0})"));

    /// <summary>The wall time the camera rasteriser has spent so far.</summary>
    public double CameraRenderMilliseconds => UnityEngine.CameraRaster.RenderMilliseconds;

    /// <summary>The stand-in world's object count (a leak of objects shows as growth).</summary>
    public int EngineObjectCount => Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects.Count;

    /// <summary>Plan 1901 (harness diagnostic): what the last camera render into a render texture drew (<see cref="UnityEngine.CameraRaster"/>).</summary>
    public string CameraRenderNote => string.Join(" || ", UnityEngine.CameraRaster.Recent) + " | roots near the last camera: [" + UnityEngine.CameraRaster.Near + "]";

    /// <summary>Plan 2138 (harness diagnostic): renderers the host's registry holds (every one made and not found destroyed) and the cameras alive.</summary>
    public string RegistryCounts => "renderers " + UnityEngine.Renderer.PeriapsisRegistered + " cameras " + UnityEngine.Camera.allCamerasCount + " engineObjects " + EngineObjectCount + " worldBuilds " + UnityEngine.CameraRaster.CameraRasterWorldBuilds;

    /// <summary>Plan 2138 (harness diagnostic): the destroy queue and the KAS lights left in the world, with their parent, activity and components.</summary>
    public string LeftoverDetail =>
        "queued " + Periapsis.ModHost.Native.Engine.EngineRuntime.Current.PendingDestroy + " | " + string.Join(" ; ", Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects
            .Where(o => o != null && o.name != null && o.name.StartsWith("KASLight", StringComparison.Ordinal))
            .Select(o => o.name + " parent " + (o.transform.parent?.name ?? "none") + " activeSelf " + o.activeSelf + " comps " + string.Join("/", o.GetComponents<UnityEngine.Component>().Select(c => c.GetType().Name))));

    /// <summary>Plan 2138 (harness diagnostic): the stand-in world's objects by name, with counts (what a window leaves behind shows as a name that grows).</summary>
    public string ObjectNameCounts =>
        string.Join(", ", Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects.GroupBy(o => o?.name ?? "null").OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + "=" + g.Count()));

    /// <summary>
    /// Plan 1901 (diagnostic): the innermost frame of a mod's method in an exception, with the member its faulting instruction names (read from the method's
    /// IL bytes and metadata only: the instruction at the frame's IL offset, its member token resolved). Empty when no frame of a mod's type is found.
    /// </summary>
    /// <summary>Plan 1901: the fault site is logged with a mod's exception only when <c>PERIAPSIS_FAULT_SITES=1</c> (a diagnostic run).</summary>
    internal static readonly bool FaultSiteLogging = Environment.GetEnvironmentVariable("PERIAPSIS_FAULT_SITES") == "1";

    internal static string FaultSite(Exception e)
    {
        foreach (var frame in new System.Diagnostics.StackTrace(e, false).GetFrames() ?? Array.Empty<System.Diagnostics.StackFrame>())
        {
            var method = frame.GetMethod();
            // Plan 1917: the innermost frame of any mod's assembly (was KIS only), so the mod exception groups of a run name their faulting member.
            if (method?.DeclaringType is not { } type || type.Assembly.GetName().Name is not { } asmName || ModLogDigest.IsLayerAssembly(asmName))
                continue;
            var offset = frame.GetILOffset();
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (offset < 0 || il is null || offset >= il.Length)
                return $"{type.FullName}.{method.Name} +IL {offset}";
            var op = il[offset];
            var site = $"{type.FullName}.{method.Name} +IL {offset} opcode 0x{op:X2}";
            // call 0x28, callvirt 0x6F, newobj 0x73, ldfld 0x7B, ldflda 0x7C, stfld 0x7D, ldsfld 0x7E, stsfld 0x80: a 4-byte member token follows.
            if (op is 0x28 or 0x6F or 0x73 or 0x7B or 0x7C or 0x7D or 0x7E or 0x80 && offset + 4 < il.Length)
            {
                var token = BitConverter.ToInt32(il, offset + 1);
                try
                {
                    var member = method.Module.ResolveMember(token, null, null);
                    site += $" member {member?.DeclaringType?.FullName}.{member?.Name}";
                }
                catch (Exception)
                {
                    site += $" token 0x{token:X8}";
                }
            }
            // The JIT's IL offset can be approximate in optimised code: the member tokens within 40 bytes before the offset and 12 after name the candidates.
            var near = new List<string>();
            for (var i = Math.Max(0, offset - 40); i + 3 < il.Length && i <= offset + 12; i++)
            {
                if (il[i + 3] is not (0x06 or 0x0A or 0x04 or 0x70))
                    continue;
                var token = BitConverter.ToInt32(il, i);
                try
                {
                    if (il[i + 3] == 0x70)
                    {
                        var literal = method.Module.ResolveString(token);
                        if (!near.Contains("\"" + literal + "\""))
                            near.Add("\"" + literal + "\"");
                        continue;
                    }
                    var member = method.Module.ResolveMember(token, null, null);
                    var name = (member?.DeclaringType?.Name ?? "") + "." + (member?.Name ?? "");
                    if (!near.Contains(name))
                        near.Add(name);
                }
                catch (Exception)
                {
                }
            }
            return site + " candidates [" + string.Join(", ", near) + "]";
        }
        return "no mod frame";
    }

    /// <summary>
    /// Plan 1846 (harness diagnostic): the scene's components of a type name, as objects, for a reflection read by the harness. Reads only.
    /// </summary>
    public IReadOnlyList<object> ComponentObjects(string typeName)
    {
        var list = new List<object>();
        foreach (var go in Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects)
            foreach (var comp in go.GetComponents<Component>())
                if (comp.GetType().Name == typeName)
                    list.Add(comp);
        return list;
    }

    /// <summary>
    /// Plan 1800 (harness diagnostic): every scene component of a type name, as "object: field:type=set|null" for each of its fields (a mod's
    /// controller and which of its windows exist). Reads only; nothing is changed.
    /// </summary>
    public IReadOnlyList<string> DescribeComponents(string typeName, string? followField = null)
    {
        var lines = new List<string>();
        foreach (var go in Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects)
            foreach (var comp in go.GetComponents<Component>())
            {
                if (comp.GetType().Name != typeName)
                    continue;
                lines.Add(go.name + ": " + DescribeFields(comp));
                // The value of one field, described the same way (a mod's helper object that is not a component).
                if (followField is not null && comp.GetType().GetField(followField, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(comp) is { } followed)
                    lines.Add(followField + " of " + go.name + ": " + DescribeFields(followed));
            }
        return lines;
    }

    /// <summary>
    /// Plan 1814 (harness diagnostic): every text component of the scene (any component with a string <c>text</c> property) whose text contains
    /// <paramref name="contains"/>, with its object's name and whether it is active in the hierarchy. Reads only.
    /// </summary>
    public IReadOnlyList<string> FindTexts(string contains)
    {
        var lines = new List<string>();
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        foreach (var go in Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects)
            foreach (var comp in go.GetComponents<Component>())
            {
                var prop = comp.GetType().GetProperty("text", any);
                if (prop?.PropertyType != typeof(string) || prop.GetValue(comp) is not string text || !text.Contains(contains, StringComparison.OrdinalIgnoreCase))
                    continue;
                var active = comp.GetType().GetProperty("isActiveAndEnabled", any)?.GetValue(comp) ?? "?";
                lines.Add($"{go.name} [{comp.GetType().Name}, active {active}] '{text}'");
            }
        return lines;
    }

    private static string DescribeFields(object o) =>
        string.Join(", ", o.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
            .Select(f => f.Name + ":" + f.FieldType.Name + "=" + (f.GetValue(o) is null ? "null" : "set")));

    /// <inheritdoc />
    public bool GuiPressStartsDrag => Periapsis.ModHost.Native.Gui.GuiRecorder.LastPressStartsDrag;

    /// <inheritdoc />
    public void GuiInput(ExternalGuiInput input)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        // Plan 2139 (diagnostic): the item in KIS's hand before and after each press pass (KisFlightGuiPressLog).
        var handBefore = _world is null || input.Kind != ExternalGuiInputKind.Press ? "" : KisFlightInHand();
        switch (input.Kind)
        {
            case ExternalGuiInputKind.Click:
                // Plan 1660: the pointer sits on the pressed control (its centre) from now on, as a player's would.
                foreach (var w in _guiWindows)
                    foreach (var e in w.Elements)
                        if (e.Key == input.Key)
                            UnityEngine.Input.PeriapsisPointer = new UnityEngine.Vector3((float)(w.X + e.X + e.Width / 2),
                                UnityEngine.Screen.height - (float)(w.Y + e.Y + e.Height / 2), 0f);
                Periapsis.ModHost.Native.Gui.GuiRecorder.Click(input.Key);
                break;
            case ExternalGuiInputKind.Value:
                Periapsis.ModHost.Native.Gui.GuiRecorder.SetValue(input.Key, (float)input.A);
                break;
            case ExternalGuiInputKind.Text:
                Periapsis.ModHost.Native.Gui.GuiRecorder.SetText(input.Key, input.Text, (int)input.A); // plan 1619: A is the cursor
                break;
            case ExternalGuiInputKind.Scroll:
                Periapsis.ModHost.Native.Gui.GuiRecorder.Scroll(input.Key, (float)input.A, (float)input.B);
                break;
            case ExternalGuiInputKind.Move:
                Periapsis.ModHost.Native.Gui.GuiRecorder.Move(input.Owner, input.WindowId, (float)input.A, (float)input.B);
                break;
            case ExternalGuiInputKind.Press:
                // Plan 1953: a mouse button down inside a window, the event its hit tests read (a right click opens KIS's item menu).
                Periapsis.ModHost.Native.Gui.GuiRecorder.Press(input.Owner, input.WindowId, (float)input.A, (float)input.B, input.Mouse, input.Text == "up");
                // Plan 1967: the same press is the engine's mouse button (the Input the mods' Update reads: KIS releases an item in the world on it).
                ReportMousePress(input);
                break;
        }
        // Plan 1987: the engine's order for an input: a Layout pass, the input's own event pass (it answers the queued input), then the Repaint pass
        // that shows what the mod now draws.
        if (_world is null)
            return;
        RunInputPass(InputEventType(input));
        if (input.Kind == ExternalGuiInputKind.Press)
        {
            GuiPressLog.Add($"{(input.Text == "up" ? "up" : "down")} button {input.Mouse} window {input.WindowId} before [{handBefore}] after [{KisFlightInHand()}]");
            if (GuiPressLog.Count > 16)
                GuiPressLog.RemoveAt(0);
        }
        LastInputTaken = Periapsis.ModHost.Native.Gui.GuiRecorder.LastTaken;
        LastInputDropped = Periapsis.ModHost.Native.Gui.GuiRecorder.LastDropped;
    }

    /// <summary>
    /// Plan 1987 / 1991: one input, delivered as the engine delivers it: a Layout pass, the input's event pass of <paramref name="type"/> (it answers
    /// the queued input, if any), then the Repaint pass, whose windows are published. Each pass is one OnGUI call [P].
    /// </summary>
    private void RunInputPass(UnityEngine.EventType type)
    {
        if (_world is null)
            return;
        RunGuiPass(UnityEngine.EventType.Layout);
        RunGuiPass(type);
        RunGuiPass(UnityEngine.EventType.Repaint);
        PublishGuiPass();
    }

    /// <summary>Plan 1991 (diagnostics): the event types of the last 16 OnGUI passes, oldest first (a Layout, an input's, a Repaint).</summary>
    public IReadOnlyList<UnityEngine.EventType> RecentGuiPassTypes => _recentPassTypes;

    private readonly List<UnityEngine.EventType> _recentPassTypes = new();

    /// <summary>Plan 1987: the event type an input's pass runs with (a press is its mouse down or up; a click a mouse up; a value a drag).</summary>
    private static UnityEngine.EventType InputEventType(ExternalGuiInput input) => input.Kind switch
    {
        ExternalGuiInputKind.Press => input.Text == "up" ? UnityEngine.EventType.MouseUp : UnityEngine.EventType.MouseDown,
        ExternalGuiInputKind.Click => UnityEngine.EventType.MouseUp,
        ExternalGuiInputKind.Value => UnityEngine.EventType.MouseDrag,
        ExternalGuiInputKind.Move => UnityEngine.EventType.MouseDrag,
        ExternalGuiInputKind.Scroll => UnityEngine.EventType.ScrollWheel,
        ExternalGuiInputKind.Text => UnityEngine.EventType.KeyDown,
        _ => UnityEngine.EventType.MouseUp,
    };

    /// <summary>
    /// Plan 1967: a press as the engine's mouse button (<see cref="UnityEngine.Input.PeriapsisMouse"/>). A press in a window is at the window's own pixels
    /// (the window's X and Y plus the press's A and B); a press with no window (<see cref="ExternalGuiInput.WindowId"/> -1) is at screen pixels A and B.
    /// Both are top-left origin; the Input takes the bottom-left origin Unity uses.
    /// </summary>
    private void ReportMousePress(ExternalGuiInput input)
    {
        var window = _guiWindows.FirstOrDefault(w => w.Owner == input.Owner && w.Id == input.WindowId);
        var x = window is null ? input.A : window.X + input.A;
        var y = window is null ? input.B : window.Y + input.B;
        UnityEngine.Input.PeriapsisMouse(input.Mouse, input.Text != "up", (float)x, (float)(UnityEngine.Screen.height - y));
    }

    /// <summary>Plan 1684: the keys of the last input that a control took in its pass, and the ones no control took (dropped).</summary>
    public IReadOnlyList<string> LastInputTaken { get; private set; } = Array.Empty<string>();

    public IReadOnlyList<string> LastInputDropped { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Plan 1845: the planetary system spawns during host loading, before the main menu (it was at the first game scene). The stock system prefab
    /// exists from startup: Kopernicus's Injector copies it in Awake, and its Templates constructor reads that copy on the menu's first frame.
    /// The prefab is the install's own body tree (the sim's catalogue), so it is not a placeholder. Plan 1635 and 1636 notes below still hold.
    /// </summary>
    private IEnumerator<ExternalStartStep> SpawnPSystemSteps(NativeWorld world)
    {
        // Plan 2099: three announced pieces (the stock system prefab and its cameras; the planetary-system addons' start, where the planets are made; the wait
        // for their coroutines). The statements and their order are those of the one-piece spawn.
        _pSystemSpawned = true;
        yield return new ExternalStartStep(ExternalStartPhase.PlanetarySystem, "", 1, 3);
        PSystemManager.PeriapsisReset();
        // The stock system prefab: the install's bodies (the sim's catalogue), built before anything reads it. The bodies are the world's stand-ins.
        var stockRoot = StockDataInstallRoot ?? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(_gameData))!;
        var catalogue = Periapsis.Data.Scene.BodyCatalogue.BuildFromInstall(Periapsis.Data.Content.InstallLayout.DataDirectory(stockRoot));
        var treeOrder = StockSystemPrefab.OrderForTree(catalogue.AllBodies.Select(b => (b.Name, b.Parent?.Name)).ToList());
        PSystemManager.Instance.systemPrefab = StockSystemPrefab.Build(treeOrder, name => world.Body(name));
        StockSystemPrefab.MakeStockCameras(); // plan 1845: ShadowMan's look-ups by the stock camera names
        StockSystemPrefab.MakeStockIvaSun(); // plan 1875: the IVA sun Kopernicus's star copies in the flight scene
        StockSystemPrefab.MakeStockGalaxyCube(); // plan 1926: the galaxy-cube control whose sun reference the star's SetAsActive sets
        // Plan 2332 slice D: placeholders for the built-in models a planet pack names (BUILTIN/<name>), which Kopernicus looks up among the loaded objects.
        world.Runtime.Guard(() => StockSystemPrefab.MakeBuiltinModelPlaceholders(GameDatabase.Instance.GetConfigNodes("Kopernicus")));
        // Plan 1875: the star's scaled body holds the light shifter Kopernicus's injector gives it (KopernicusStar.Start reads it).
        world.Runtime.Guard(() =>
        {
            if (PSystemManager.Instance.systemPrefab.rootBody.celestialBody is { } star)
                KopernicusStarLight.Attach(star, _loader!.Assemblies);
        });
        // Plan 1848: the map camera exists from loading in the stock game (its target list is read by Kopernicus's RuntimeUtility.Start). Made here, not
        // on the map's first open: PlanetariumCamera.fetch was null until then and RemoveUnselectableObjects threw on its targets.
        _ = MapView.MapCamera;
        KopernicusStarDiagnostics.Subscribe(); // plan 1926: only with PERIAPSIS_STAR_DIAG=1
        yield return new ExternalStartStep(ExternalStartPhase.PlanetarySystem, "", 2, 3);
        var spawned = new List<MonoBehaviour>();
        world.Runtime.Guard(() => spawned.AddRange(_loader!.StartAddons(KSPAddon.Startup.PSystemSpawn, new HashSet<Type>())));
        _sceneAddons.AddRange(spawned);
        // Plan 1636: their Start first (Contract Configurator adds its system-ready listener there; fired before it, nobody heard it and its
        // contract-type loader never ran) [C: 0 contract types before, see plan 1636].
        world.Runtime.StartNow(spawned);
        // Plan 1926: the loader has replaced the prefab tree's Sun with its own; the listed Sun takes that body's scaled body (the star component is on
        // it), before the loader's post-spawn fixes read the list. The stand-in's list is otherwise the spawn's bodies (not the loader's).
        world.Runtime.Guard(() => KopernicusStarLight.AdoptLoaderSun(PSystemManager.Instance.systemPrefab?.rootBody?.celestialBody, world.Body("Sun"), _loader!.Assemblies));
        world.Runtime.Guard(() => PSystemManager.Instance.OnPSystemReady.Fire());
        // Plan 1636: the loading screen ends in the main menu before any game scene. Contract Configurator's loader waits (end of frame, every
        // frame) until the loaded scene is the main menu, then reads its contract types; the host goes straight to the first game scene, so it
        // waited for ever. Here the scene reads as the main menu while only those addons' coroutines run, up to 2,000 frames
        // [P: the original's order loading screen -> main menu -> game scene; the wait itself: C, its IL compares the scene with the main menu].
        var loadedScene = HighLogic.LoadedScene;
        HighLogic.LoadedScene = GameScenes.MAINMENU;
        var owners = new HashSet<MonoBehaviour>(spawned);
        for (var f = 0; f < 2000 && world.Runtime.AdvanceRoutinesOf(owners, 0.02f); f++)
            yield return new ExternalStartStep(ExternalStartPhase.SystemSettling, "", 3, 3, Continues: f > 0); // plan 2099: the loop's next turn; a frame may be drawn here
        HighLogic.LoadedScene = loadedScene;
        KopernicusStarDiagnostics.Describe("spawn end");
    }

    private NativeWorld EnsureWorld(ExternalPartRequest request) => EnsureWorld(request.Experiments, request.Bodies, request.BodyShownNames);

    private NativeWorld EnsureWorld(Periapsis.Data.Science.ExperimentCatalogue? experiments, Periapsis.Sim.Science.BodyScienceTable? bodies, System.Func<string, string?>? shownNames = null)
    {
        if (_world is not null)
        {
            _world.SupplyScience(experiments, bodies);
            _world.SupplyBodyNames(shownNames);
            return _world;
        }
        // Plan 2098: the start is an enumerator so the head can advance it a few mods a frame (StartWorldSteps); every other caller runs it to the end here.
        var steps = EnsureWorldSteps(experiments, bodies, shownNames);
        while (steps.MoveNext())
        {
        }
        return _world!;
    }

    /// <summary>True from the moment the world is made (the mods are starting) until the process ends.</summary>
    bool IExternalStagedStart.WorldStarted => _world is not null;

    /// <summary>Plan 2098: the first <see cref="SupplySceneBodies"/>, with the mod start split into units the head runs a few to a frame.</summary>
    IEnumerator<ExternalStartStep> IExternalStagedStart.StartWorldSteps(IReadOnlyList<ExternalBody> bodies)
    {
        if (_world is not null)
            return ((IEnumerable<ExternalStartStep>)Array.Empty<ExternalStartStep>()).GetEnumerator();
        _pendingBodies = bodies; // plan 1648: mirrored when the world is made, before any addon starts
        return new InstallScopedEnumerator<ExternalStartStep>(StagedStart(), _installRoot);
    }

    private IEnumerator<ExternalStartStep> StagedStart()
    {
        LoadedLoader();
        var steps = EnsureWorldSteps(null, null);
        while (steps.MoveNext())
            yield return steps.Current;
    }

    /// <summary>Plan 2098: each advance of <paramref name="inner"/> runs with the install as the working folder (the scope cannot span a yield).</summary>
    private sealed class InstallScopedEnumerator<T> : IEnumerator<T>
    {
        private readonly IEnumerator<T> _inner;
        private readonly string _root;

        public InstallScopedEnumerator(IEnumerator<T> inner, string root)
        {
            _inner = inner;
            _root = root;
        }

        public T Current => _inner.Current;

        object System.Collections.IEnumerator.Current => _inner.Current!;

        public bool MoveNext()
        {
            using var scope = new InstallFolderScope(_root);
            return _inner.MoveNext();
        }

        public void Reset() => _inner.Reset();

        public void Dispose() => _inner.Dispose();
    }

    private IEnumerator<ExternalStartStep> EnsureWorldSteps(Periapsis.Data.Science.ExperimentCatalogue? experiments, Periapsis.Sim.Science.BodyScienceTable? bodies, System.Func<string, string?>? shownNames = null)
    {
        if (_world is not null)
        {
            _world.SupplyScience(experiments, bodies);
            _world.SupplyBodyNames(shownNames);
            yield break;
        }
        yield return new ExternalStartStep(ExternalStartPhase.Starting, "", 0, 0); // plan 2099: the mod host's own set-up (the world, its vessel modules, the air) runs next
        var database = Directory.Exists(_gameData) ? ConfigDatabase.ForInstall(Path.GetDirectoryName(_gameData)!) : null;
        _world = new NativeWorld(experiments, bodies, database,
            string.Equals(_pluginGameData, _gameData, StringComparison.Ordinal) ? null : Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(_pluginGameData)));
        _world.SupplyBodyNames(shownNames); // plan 2353: before any mod reads a body's display name
        Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisBeforeDisable = GiveLauncherFallback; // plan 2024
        var runtime = _world.Runtime;
        runtime.LogSink = (k, t) => Emit(k.ToString(), t, runtime.PeriapsisLastException);
        // Plan 1945/1955/1961 (PERIAPSIS_MJ_DIAG=1): the MechJeb census reads the provider's flight modules and parts (its state is logged at a caught NRE, see Emit).
        if (Periapsis.ModHost.Native.Engine.MechJebStateProbe.On)
        {
            Periapsis.ModHost.Native.Engine.MechJebStateProbe.FlightModulesSource = name => FlightModules(name); // Plan 1955: the census's flight stats
            Periapsis.ModHost.Native.Engine.MechJebStateProbe.FlightPartsSource = () => FlightPartsOfVessels(); // Plan 1961: which dispatched parts are listed
        }
        // Plan 1621: a mod's copy buffer is the head's clipboard.
        Periapsis.ModHost.Native.Gui.GuiRecorder.ClipboardGet = () => ExternalClipboard.Get?.Invoke()!; // null without a head: the stand-in keeps its own buffer
        Periapsis.ModHost.Native.Gui.GuiRecorder.ClipboardSet = text => ExternalClipboard.Set?.Invoke(text);
        // Plan 1622: mods lay their windows out against the head's screen.
        Screen.PeriapsisSize = () => ExternalScreen.Size?.Invoke() ?? (1920, 1080);
        GameHooks.Model = ModelByUrl; // plan 1631
        GameHooks.TextureFile = ReadTextureFile; // plan 1647
        GameHooks.RequestPartResource = RequestPartResource; // plan 1612
        GameHooks.VesselResourceTotals = VesselResourceTotals;
        Physics.PeriapsisGround = CastAtGround; // plan 1615
        Physics.PeriapsisColliders = PartColliders; // plan 2119 (slice 3): the parts take rays while a camera is current
        // Plan 1620; plan 1642: with a separate plugin root, that is the root the mods see (the world set the content root for its Physics.cfg).
        GameHooks.StockGameData = _gameData; // plan 1653
        // Plan 1912: InstallRoot is the content's root, the install (the corpus is read, never written); the mods' root is ModWriteOverlay.ModsRoot.
        GameHooks.InstallRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(_gameData)) + Path.DirectorySeparatorChar;
        AssemblyLoader.PeriapsisSetAssemblies(_loader!.Assemblies);
        _world.AttachVesselModules(_loader.VesselModules); // plan 1624: every stand-in vessel the flight claims gets the mods' vessel modules
        ApplyAtmosphere(); // plan 1624
        ApplyGameState(); // plan 1625: a world made after the head told the state keeps it
        GameHooks.ResolveInternalModule = name => _loader!.Assemblies.Select(a => FindInternalModule(a, name)).FirstOrDefault(t => t is not null); // plan 1625
        if (_pendingBodies is { } pending)
        {
            var home = pending.FirstOrDefault(b => b.Home) ?? pending.FirstOrDefault();
            // Plan 2098: a body is a unit. Plan 2099: what makes a stock body take 0.1 to 1.7 s (4.8 s for the 17 of them) is reading its colour map from the
            // install (the scaled-space renderer's texture, made with the body), so a body that has one is announced as that, and the others as bodies.
            var mirror = _world.MirrorBodiesSteps(pending, home?.Position ?? (0, 0, 0)); // plan 1648
            while (mirror.MoveNext())
            {
                var name = pending[mirror.Current].Name;
                var readsMap = ScaledSpaceTextures.Covers(name, GameHooks.InstallRoot) && !FlightGlobals.fetch.bodies.Any(b => b.bodyName == name);
                yield return new ExternalStartStep(readsMap ? ExternalStartPhase.BodyMap : ExternalStartPhase.Bodies, name, mirror.Current + 1, pending.Count);
            }
            _pendingBodies = null;
        }
        // Plan 1620: "instantly" addons start at load, before the main menu's [P].
        // Plan 1627: while they start, the loaded scene reads as the main menu (no toolbar, not a game), then the scene before is put back. SCANsat's
        // resource loader waits for a toolbar, which the menu does not have; when the scene read as a flight it ran before its menu addon had loaded its palettes.
        var (scene, isFlight, isGame, hasPlanetarium) = (HighLogic.LoadedScene, HighLogic.LoadedSceneIsFlight, HighLogic.LoadedSceneIsGame, HighLogic.LoadedSceneHasPlanetarium);
        (HighLogic.LoadedScene, HighLogic.LoadedSceneIsFlight, HighLogic.LoadedSceneIsGame, HighLogic.LoadedSceneHasPlanetarium) = (GameScenes.MAINMENU, false, false, false);
        // Plan 1848: an addon's Awake runs when it is made, and the stock game makes these during its loading scene (LOADING, where the loaded scene
        // is 0). The EVE addon's Awake gathers its managers only in that scene, so it reads the menu here and its Setup threw on an empty list. The
        // loading scene is put back for the addons' own Start and coroutines, which run under the menu as before.
        (HighLogic.LoadedScene, HighLogic.LoadedSceneIsFlight, HighLogic.LoadedSceneIsGame, HighLogic.LoadedSceneHasPlanetarium) = (GameScenes.LOADING, false, false, false);
        // Plan 1903: the bodies Kopernicus's injector finishes are counted (its log names only the failures). The injector is an "instantly" addon.
        _world.Runtime.Guard(() => KopernicusBodyCount.Attach(_loader.Assemblies));
        // Plan 1928: every part of the loader's list has a (light) prefab before any addon's coroutine walks the list (NativeWorld.BuildLightPrefabs).
        yield return new ExternalStartStep(ExternalStartPhase.PartPrefabs, "", 0, 0); // plan 2098: the part prefabs follow
        _world.Runtime.Guard(() => NativePartHost.BuildLightPrefabs(_world));
        var loadClock = System.Diagnostics.Stopwatch.StartNew(); // plan 2008: the load time the barrier is measured by (one line a run)
        if (ModLoadBarrier.Enabled)
        {
            // Plan 2008: the mods one after another, each one's load work finished before the next starts (the frames are the same as below, per mod).
            var modSteps = StartModsOneByOne(_world, _loader);
            while (modSteps.MoveNext())
                yield return modSteps.Current; // plan 2098: the head may draw a frame here
        }
        else
        {
        // Plan 2008: PERIAPSIS_MOD_LOAD_BARRIER=0, the single pass (the negative control of the load race). Its mods' tasks are still tracked by
        // their scheduler (so PERIAPSIS_MOD_TASK_DELAY_MS reaches them, as it does with the barrier); no barrier sequences the mods and no hold applies.
        TrackModTasks(_loader);
        var instantly = _loader.StartAddons(KSPAddon.Startup.Instantly, _once);
        (HighLogic.LoadedScene, HighLogic.LoadedSceneIsFlight, HighLogic.LoadedSceneIsGame, HighLogic.LoadedSceneHasPlanetarium) = (GameScenes.MAINMENU, false, false, false);
        // Plan 1648: the loading screen's frames. An "instantly" addon's loader runs there before the main menu: the aerodynamics mod finds its own
        // addons in a coroutine on an object it makes and finishes its tasks from an Update, and its menu addon read an empty settings table and threw
        // while that was still waiting. So the loading addons start now and whole frames run while any coroutine is pending, up to 600 (12 s of game
        // time) [P: the original's loading screen runs frames; only loading addons exist yet, so no scene script runs early].
        // A loader may also hand work to background tasks and pick the results up from an Update with no coroutine waiting in between (the
        // aerodynamics mod scans the loaded assemblies so, then reads its configs), so a frame is also busy while more worker threads run than
        // before the loading addons started. The loading screen ends after 25 quiet frames (10 ms of wall time each), or after 1,500 frames.
        // The post-load hooks come after those frames and get frames of their own: the aerodynamics mod reloads its settings from its hook, and its menu
        // addon read them half-loaded when the menu started in the same frame [C: its settings read later loaded without the exception].
        var baseline = BusyWorkers();
        _world.Runtime.StartNow(instantly);
        // Plan 2020: the every-scene addons are made after the instant ones have started (StartsIn), still under the loading scene.
        var everyScene = new List<MonoBehaviour>();
        SetLoadingScene(loading: true);
        everyScene.AddRange(_loader.StartAddons(KSPAddon.Startup.EveryScene, _once));
        SetLoadingScene(loading: false);
        _world.Runtime.StartNow(everyScene);
        _world.Runtime.Guard(() => KopernicusBodyCount.Attach(_loader.Assemblies)); // Plan 1903: again, the mod's events may be set up by now
        RunLoadingFrames(_world, baseline);
        _world.Runtime.Guard(() => KopernicusBodyCount.Attach(_loader.Assemblies));
        RunPostLoadHooks(_world, _loader.Assemblies);
        RunLoadingFrames(_world, baseline);
        EngineRuntime.PeriapsisSchedulerOf = null; // plan 2008: the control's task tracking ends with the load
        }
        // Plan 1845: the planetary system (and its stock system prefab) before the menu's addons, which read it on their first frame.
        if (!_pSystemSpawned)
        {
            var system = SpawnPSystemSteps(_world);
            while (system.MoveNext())
                yield return system.Current;
        }
        yield return new ExternalStartStep(ExternalStartPhase.MenuAddons, "", 0, 0);
        // Plan 1652: the menu's addons started here are the menu scene's. Plan 2024: their "once" set is the session's (_once), the same set a later
        // EnterScene(MainMenu) uses: with a separate menu set, returning to the menu started every once addon again (Kerbal Changelog's main menu
        // addon, KSPAddon once=true, opened its window again). A once addon outlives its scene, as in the original (DontDestroyOnLoad, as StartScene does).
        Emit("Info", $"mods loaded in {loadClock.ElapsedMilliseconds} ms (load barrier {(ModLoadBarrier.Enabled ? "on" : "off")}, {_loader.Assemblies.Count} assemblies)", null);
        var menuAddons = new List<MonoBehaviour> { SpawnMainMenuStandIn() }; // plan 2276: before the addons' Awake (Kopernicus's MainMenuFixer)
        menuAddons.AddRange(_loader.StartAddons(KSPAddon.Startup.MainMenu, _once));
        KeepOnceAddons(menuAddons);
        _sceneAddons.AddRange(menuAddons);
        _loadMenuAddons.AddRange(menuAddons); // plan 2154
        _world.Tick(0.02); // the addons' Start
        (HighLogic.LoadedScene, HighLogic.LoadedSceneIsFlight, HighLogic.LoadedSceneIsGame, HighLogic.LoadedSceneHasPlanetarium) = (scene, isFlight, isGame, hasPlanetarium);
    }

    /// <summary>
    /// Plan 1633: the patcher's published post-load contract: once the database is patched, every public static parameterless <c>ModuleManagerPostLoad</c>
    /// of a loaded mod's types is called (ModuleManager's own documentation) [P]. Our sim applies the patches, and ModuleManager's own post-patch step stays
    /// on its load screen in the layer (plan 1631), so the layer calls them here, once, after the loading addons. Measured: without it B9PartSwitch's tank
    /// definitions were never loaded, and its fuel switch's config threw ("Fatal exception while loading fields") on the first tank type.
    /// </summary>
    private static void RunPostLoadHooks(NativeWorld world, IEnumerable<System.Reflection.Assembly> assemblies)
    {
        foreach (var a in assemblies)
        {
            if (NativeModLoader.PatchOnlyAssemblies.Contains(a.GetName().Name ?? ""))
                continue; // plan 1648: their post-load hooks set up patches too
            if (NativeModLoader.ToolchainAssemblies.Contains(a.GetName().Name ?? ""))
                continue; // plan 2159: no addon of theirs runs, and KSPBurst's hook reads the addon's instance (none)
            Type?[] types;
            try
            {
                types = a.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException e)
            {
                types = e.Types;
            }
            foreach (var t in types)
            {
                var m = t?.GetMethod("ModuleManagerPostLoad", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
                if (m is not null)
                    world.Runtime.Guard(() => m.Invoke(null, null));
            }
        }
        // Plan 1639: the same contract's instance form: a live addon of a mod with a public parameterless ModuleManagerPostLoad gets the call (the
        // patcher's documentation names both forms [P]). RasterPropMonitor's loader learns the system's resources (its SYSR_ variables) and the loaded
        // assemblies only there [C: its addon's ModuleManagerPostLoad starts the coroutine that fills them; 0 of 183 resources before].
        var mods = new HashSet<System.Reflection.Assembly>(assemblies);
        foreach (var g in world.Runtime.Objects.ToList())
        {
            if (!(bool)g)
                continue;
            foreach (var c in g.GetComponents<MonoBehaviour>())
            {
                if (c is null || !mods.Contains(c.GetType().Assembly))
                    continue;
                var m = c.GetType().GetMethod("ModuleManagerPostLoad", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (m is not null)
                    world.Runtime.Guard(() =>
                    {
                        // A post-load that returns a routine is run as one (the patcher starts it on the addon [P]).
                        if (m.Invoke(c, null) is System.Collections.IEnumerator routine)
                            c.StartCoroutine(routine);
                    });
            }
        }
    }

    private static Type? FindInternalModule(System.Reflection.Assembly a, string name)
    {
        try
        {
            return a.GetTypes().FirstOrDefault(t => t.Name == name && typeof(InternalModule).IsAssignableFrom(t));
        }
        catch (System.Reflection.ReflectionTypeLoadException e)
        {
            return e.Types.FirstOrDefault(t => t is not null && t.Name == name && typeof(InternalModule).IsAssignableFrom(t));
        }
    }

    /// <summary>Our vessel view in the stand-in's terms.</summary>
    public static VesselView ToView(ExternalVesselState v) => new(v.BodyName, v.BodyHasAtmosphere, v.AtmosphereTop, SituationOf(v.Situation, v.PreLaunch), v.Altitude,
        v.LatitudeDeg, v.LongitudeDeg, v.LandedAt, v.Biome);

    /// <summary>Our vessel situation as the original's (<c>Vessel.Situations</c>, <c>[P]</c> archived reference): on the pad before launch is PRELAUNCH.</summary>
    public static Vessel.Situations SituationOf(VesselSituation s, bool preLaunch) => s switch
    {
        VesselSituation.Landed => preLaunch ? Vessel.Situations.PRELAUNCH : Vessel.Situations.LANDED,
        VesselSituation.Splashed => Vessel.Situations.SPLASHED,
        VesselSituation.Flying => Vessel.Situations.FLYING,
        VesselSituation.SubOrbital => Vessel.Situations.SUB_ORBITAL,
        VesselSituation.Orbiting => Vessel.Situations.ORBITING,
        _ => Vessel.Situations.ESCAPING,
    };

    private readonly Dictionary<string, GameObject?> _modelsByUrl = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Plan 1639: the player looks from inside <paramref name="part"/> (null: back out). The camera reads the interior view with a crew member in that part
    /// (RasterPropMonitor's screens update only while the player is in their pod [C: its update check reads the camera mode, the active internal part and
    /// the internal camera]).
    /// </summary>
    public void EnterIva(Part? part)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var world = EnsureWorld(null, null);
        world.Runtime.Guard(() =>
        {
            Kerbal? kerbal = null;
            if (part is not null)
            {
                _ivaKerbal ??= new GameObject("IvaKerbal").AddComponent<Kerbal>();
                _ivaKerbal.InPart = part;
                kerbal = _ivaKerbal;
                if (part.vessel is { } v) // a part a mod or a check added by hand joins its vessel's crossfeed set too
                {
                    foreach (var vp in v.parts)
                        if (vp != null && vp.crossfeedPartSet == null)
                            vp.crossfeedPartSet = v.PeriapsisJoinCrossfeed(vp);
                    // Plan 1644: the current body is the pod's vessel's (a flight's mirror sets it each step; a vessel the host did not mirror left it
                    // null, and RasterPropMonitor's vessel computer threw on it in its vessel-data fetch, after its attitude step, every update)
                    // [C: the member before the throw, FetchVesselData @IL 521, then FlightGlobals.currentMainBody's position].
                    if (FlightGlobals.currentMainBody == null && v.mainBody != null)
                        FlightGlobals.currentMainBody = v.mainBody;
                }
            }
            CameraManager.PeriapsisSetIva(part, kerbal);
        });
    }

    private Kerbal? _ivaKerbal;

    /// <summary>
    /// Plan 1644: the head's internal view (<see cref="IExternalModuleProvider.EnterIva"/>): the loaded part of that id (a mirrored part with modules, else a
    /// bare part of the flight's vessels), or the view left when null or unknown.
    /// </summary>
    void IExternalModuleProvider.EnterIva(string? partId)
    {
        Part? part = null;
        if (partId is not null)
            part = _parts.FirstOrDefault(p => p.PartId == partId)?.Host.Part
                ?? _bareParts.FirstOrDefault(kv => kv.Key.Item2 == partId).Value;
        // Plan 1647: the part's internal space is built in the layer when the player first sits in it (its prop modules then start and draw).
        if (part is not null && part.internalModel == null && InternalNameOf(part) is { } internalName)
            BuildInternalSpace(part, internalName);
        EnterIva(part);
    }

    /// <summary>Plan 1647: the name of the INTERNAL node the part's config names (its loaded entry, else the PART config of its name); null when none.</summary>
    private static string? InternalNameOf(Part part)
    {
        var name = part.partInfo?.name;
        var config = part.partInfo?.partConfig;
        if (config == null && !string.IsNullOrEmpty(name))
            config = GameDatabase.Instance.GetConfigs("PART").FirstOrDefault(c => (c.config.GetValue("name") ?? "").Replace('.', '_') == name.Replace('.', '_'))?.config;
        return config?.GetNode("INTERNAL")?.GetValue("name");
    }

    /// <summary>
    /// Plan 1647, for checks: every screen module of the internal space the player sits in that has a page of that name shows it, as the player's press
    /// on the page's button would (the mod's own page-button method). Returns how many screens switched.
    /// </summary>
    public int ShowScreenPage(string pageName)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var model = IvaPart?.internalModel;
        if (model == null)
            return 0;
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var switched = 0;
        foreach (var module in model.props.SelectMany(p => p.internalModules))
        {
            if (module == null || module.GetType().GetMethod("FindPageByName", any) is not { } find || module.GetType().GetMethod("PageButtonClick", any) is not { } click)
                continue;
            object? page = null;
            _world!.Runtime.Guard(() => page = find.Invoke(module, new object[] { pageName }));
            if (page is null)
                continue;
            if (_world.Runtime.Guard(() => click.Invoke(module, new[] { page })))
                switched++;
        }
        return switched;
    }

    /// <summary>
    /// Plan 1647: the screens of the internal space the player sits in: every prop module that holds a render texture the mod drew into (RasterPropMonitor's
    /// screen module: its <c>screenTexture</c>, on the model object its <c>screenTransform</c> names), with the picture bottom row first.
    /// </summary>
    public IReadOnlyList<ExternalIvaScreen> IvaScreens()
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var model = IvaPart?.internalModel;
        if (model == null)
            return Array.Empty<ExternalIvaScreen>();
        var list = new List<ExternalIvaScreen>();
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        for (var i = 0; i < model.props.Count; i++)
        {
            var prop = model.props[i];
            foreach (var module in prop.internalModules)
            {
                if (module == null)
                    continue;
                foreach (var f in module.GetType().GetFields(any))
                {
                    if (f.FieldType != typeof(RenderTexture) || f.GetValue(module) is not RenderTexture rt || rt.PeriapsisVersion == 0 || rt.width <= 0 || rt.height <= 0)
                        continue;
                    var transformName = module.GetType().GetField("screenTransform", any)?.GetValue(module) as string ?? "";
                    var px = rt.PeriapsisPixels;
                    var rgba = new byte[rt.width * rt.height * 4];
                    for (var y = 0; y < rt.height; y++)
                    {
                        var src = y * rt.width;
                        for (var x = 0; x < rt.width; x++)
                        {
                            var c = px[src + x];
                            var o = 4 * (y * rt.width + x);
                            rgba[o] = c.r;
                            rgba[o + 1] = c.g;
                            rgba[o + 2] = c.b;
                            rgba[o + 3] = 255; // the screen is opaque [H]
                        }
                    }
                    list.Add(new ExternalIvaScreen(i, prop.propName, transformName, rt.width, rt.height, rgba, rt.PeriapsisVersion));
                }
            }
        }
        return list;
    }

    /// <summary>Plan 1644: the part the internal view is in (null: none), for checks.</summary>
    public Part? IvaPart => CameraManager.Instance?.activeInternalPart;

    /// <summary>
    /// Plan 1636: the internal space (the crew cabin seen from inside) of a part, built from the database: the INTERNAL node of that name, its model,
    /// and every PROP it places (the PROP node of that name: its model, at the place, turn and scale the space gives, and its MODULE nodes as the
    /// mods' internal modules, each loaded from its node). The part's <c>internalModel</c> is set; the modules wake now and start on the next frame.
    /// Returns null when no INTERNAL node has that name. What is not done: the space's own MODULE nodes (seats, camera switches) [H: not needed by the
    /// prop modules run so far], no camera or drawing (nothing renders here). A prop's model: its MODEL node's url, else the .mu beside its config
    /// [P: the original's rule for parts].
    /// </summary>
    public InternalModel? BuildInternalSpace(Part part, string internalName)
    {
        using var installScope = new InstallFolderScope(_installRoot);
        var world = EnsureWorld(null, null);
        var config = GameDatabase.Instance.GetConfigs("INTERNAL").FirstOrDefault(c => c.config.GetValue("name") == internalName);
        if (config is null)
            return null;
        var props = new Dictionary<string, UrlDir.UrlConfig>(StringComparer.Ordinal);
        foreach (var c in GameDatabase.Instance.GetConfigs("PROP"))
            if (c.config.GetValue("name") is { } n)
                props.TryAdd(n, c);
        var space = new GameObject(internalName);
        var model = space.AddComponent<InternalModel>();
        model.internalName = internalName;
        model.internalConfig = config.config;
        model.part = part;
        if (part != null)
        {
            space.transform.SetParent(part.transform, false);
            part.internalModel = model;
        }
        foreach (var m in config.config.GetNodes("MODEL"))
            AttachModel(space.transform, m.GetValue("model"), m);
        var id = 0;
        foreach (var placed in config.config.GetNodes("PROP"))
        {
            var name = placed.GetValue("name") ?? "";
            var go = new GameObject(name);
            go.transform.SetParent(space.transform, false);
            go.transform.localPosition = ParseVector(placed.GetValue("position"), Vector3.zero);
            var q = ParseQuaternion(placed.GetValue("rotation"));
            go.transform.localRotation = q;
            go.transform.localScale = ParseVector(placed.GetValue("scale"), Vector3.one);
            var prop = go.AddComponent<InternalProp>();
            prop.propID = id++;
            prop.propName = name;
            prop.internalModel = model;
            model.props.Add(prop);
            if (!props.TryGetValue(name, out var def))
                continue;
            var modelNodes = def.config.GetNodes("MODEL");
            if (modelNodes.Length > 0)
                foreach (var m in modelNodes)
                    prop.hasModel |= AttachModel(go.transform, m.GetValue("model"), m);
            else
            {
                var folder = def.url.Contains('/') ? def.url[..def.url.LastIndexOf('/')] : def.url;
                folder = folder.Contains('/') ? folder[..folder.LastIndexOf('/')] : "";
                // The first .mu file in the config's folder (a prop names no model when its folder holds one: FlagPlate.mu) [P].
                var dir = Path.Combine(_gameData, folder.Replace('/', Path.DirectorySeparatorChar));
                var mu = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.mu").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault() : null;
                if (mu is not null)
                    prop.hasModel = AttachModel(go.transform, (folder.Length > 0 ? folder + "/" : "") + Path.GetFileNameWithoutExtension(mu), null);
            }
            foreach (var moduleNode in def.config.GetNodes("MODULE"))
                world.Runtime.Guard(() => prop.AddModule(moduleNode));
        }
        return model;
    }

    /// <summary>Plan 1636: a copy of the model at <paramref name="url"/> under <paramref name="parent"/> (active), placed by the MODEL node's position,
    /// rotation and scale when it gives them; false when no such model.</summary>
    private bool AttachModel(Transform parent, string? url, StubNode? node)
    {
        if (url is null || ModelByUrl(url) is not { } prefab)
            return false;
        var copy = UnityEngine.Object.Instantiate(prefab, parent);
        copy.name = "model";
        copy.SetActive(true);
        if (node is not null)
        {
            copy.transform.localPosition = ParseVector(node.GetValue("position"), Vector3.zero);
            copy.transform.localScale = ParseVector(node.GetValue("scale"), Vector3.one);
            if (node.GetValue("rotation") is { } r)
            {
                var e = ParseVector(r, Vector3.zero);
                copy.transform.localRotation = Quaternion.Euler(e.x, e.y, e.z);
            }
        }
        return true;
    }

    private static Vector3 ParseVector(string? text, Vector3 fallback)
    {
        var parts = (text ?? "").Split(',');
        if (parts.Length < 3)
            return fallback;
        var v = new float[3];
        for (var i = 0; i < 3; i++)
            if (!float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                return fallback;
        return new Vector3(v[0], v[1], v[2]);
    }

    private static Quaternion ParseQuaternion(string? text)
    {
        var parts = (text ?? "").Split(',');
        if (parts.Length < 4)
            return Quaternion.identity;
        var v = new float[4];
        for (var i = 0; i < 4; i++)
            if (!float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                return Quaternion.identity;
        return new Quaternion(v[0], v[1], v[2], v[3]);
    }

    /// <summary>
    /// Plan 1631: a model by its url (the .mu file under GameData without extension) as an inactive object tree (our model reader: names, poses,
    /// renderers, lights, particle emitters), built once per url and kept (a mod instantiates it [P: the database hands out one prefab]); null when no
    /// such file. SmokeScreen builds its emitters from one.
    /// </summary>
    /// <remarks>Plan 1647: <see cref="GameHooks.TextureFile"/> is <see cref="ReadTextureFile"/>.</remarks>
    private GameObject? ModelByUrl(string url) => ModelByUrlCore(url);

    /// <summary>
    /// Plan 1647: a texture file read into a readable texture: a file that starts with the PNG signature (a <c>.png</c>, or a <c>.truecolor</c> that
    /// is one, as RasterPropMonitor's fonts are [C: their first eight bytes]) through the stand-in's PNG reader; any other format: null (DDS, MBM and
    /// TGA are not read here [H: no mod in the corpus needed them on this path yet]).
    /// </summary>
    private static Texture2D? ReadTextureFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            // Plan 2035: a DXT1 or DXT5 DDS (a mod's button picture) is decoded too.
            if (DdsTextureFile.Decode(bytes) is { } dds)
            {
                var ddsTex = new Texture2D(2, 2);
                ddsTex.PeriapsisLoadRgba(dds.Width, dds.Height, dds.Rgba, TextureFormat.RGBA32);
                return ddsTex;
            }
            if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != (byte)'P' || bytes[2] != (byte)'N' || bytes[3] != (byte)'G')
                return null;
            var tex = new Texture2D(2, 2);
            return ImageConversion.LoadImage(tex, bytes) ? tex : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private GameObject? ModelByUrlCore(string url)
    {
        if (string.IsNullOrEmpty(url))
            return null;
        if (_modelsByUrl.TryGetValue(url, out var known))
            return known;
        GameObject? made = null;
        var path = Path.Combine(_gameData, url.Replace('/', Path.DirectorySeparatorChar) + ".mu");
        if (File.Exists(path))
        {
            try
            {
                if (ModelExtractCache.ExtractFile(path).RootObject is { } root)
                {
                    // Plan 1636: the model is the file's root object itself, not a holder above it (RasterPropMonitor's flight display takes the
                    // renderer of its navball model's top object; under a holder it found none) [P: the database hands out the model's root].
                    var holder = new GameObject(url);
                    NativePartHost.BuildModelObject(root, holder.transform);
                    var top = holder.transform.GetChild(0).gameObject;
                    top.transform.SetParent(null, false);
                    UnityEngine.Object.DestroyImmediate(holder);
                    top.SetActive(false);
                    made = top;
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                Log?.Invoke("Warning", "model " + url + ": " + e.Message);
            }
        }
        _modelsByUrl[url] = made;
        return made;
    }

    private readonly HashSet<string> _leftOut = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1640: the GameData folder a MODEL url of <paramref name="definition"/> starts in when that folder is absent (a part whose model lives in a mod the
    /// install lacks, e.g. one mod's parts for another mod's storage system), else null.
    /// </summary>
    public static string? AbsentModelFolder(PartDefinition definition, string gameData)
    {
        foreach (var model in definition.SourceNode.Nodes.Where(n => n.Name == "MODEL"))
            foreach (var url in model.GetValues("model"))
            {
                var first = url.Trim().Split('/')[0];
                if (first.Length > 0 && !Directory.Exists(Path.Combine(gameData, first)))
                    return first;
            }
        return null;
    }

    /// <summary>
    /// Plan 1640: whether the layer leaves <paramref name="definition"/> out: its model is in an absent mod, so its modules would look for the model's
    /// transforms and animations and find none. Logged once per part with the reason (an "Info" line, not an exception).
    /// </summary>
    private bool LeftOut(PartDefinition definition)
    {
        if (AbsentModelFolder(definition, _gameData) is not { } folder)
            return false;
        if (_leftOut.Add(definition.Name))
            Emit("Info", $"part {definition.Name} left out of the mod layer: its model is in the absent folder GameData/{folder}", null);
        return true;
    }

    /// <summary>Plan 1615: the root object of each of the part's .mu files (our model reader), for the stand-in part's model objects.</summary>
    private List<ObjectNode> ModelRoots(PartDefinition definition)
    {
        var list = new List<ObjectNode>();
        foreach (var model in definition.SourceNode.Nodes.Where(n => n.Name == "MODEL"))
            foreach (var url in model.GetValues("model"))
            {
                var path = Path.Combine(_gameData, url.Replace('/', Path.DirectorySeparatorChar) + ".mu");
                if (!File.Exists(path))
                    continue;
                try
                {
                    var extract = ModelExtractCache.ExtractFile(path);
                    if (extract.RootObject is { } root)
                    {
                        NativePartHost.RootUrls.AddOrUpdate(root, url); // plan 2124
                        NativePartHost.RootExtracts.AddOrUpdate(root, extract);
                        list.Add(root);
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException)
                {
                    Log?.Invoke("Warning", "model of " + path + ": " + e.Message);
                }
            }
        // Plan 1638: a part with no MODEL node names its model with the legacy mesh key (Firespitter's older parts: "mesh = model.mu"); the shared rule
        // the heads draw with finds it. Without it those parts had no transforms, and their modules' lookups by name came back empty (46 exceptions).
        if (list.Count == 0 && Periapsis.Data.Parts.PartModelPathResolver.Resolve(definition, _gameData) is { } resolved && File.Exists(resolved.Path))
        {
            try
            {
                if (ModelExtractCache.ExtractFile(resolved.Path).RootObject is { } root)
                {
                    NativePartHost.MeshRoots.AddOrUpdate(root, root); // plan 2123: this file's root is the part's "model" transform
                    list.Add(root);
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                Log?.Invoke("Warning", "model of " + resolved.Path + ": " + e.Message);
            }
        }
        return list;
    }

    /// <summary>The model's clips (name, seconds, and their curves), read from the part's .mu files by our model reader (plan 1983: with the curves).</summary>
    private List<ModelClip> Clips(PartDefinition definition)
    {
        var list = new List<ModelClip>();
        foreach (var model in definition.SourceNode.Nodes.Where(n => n.Name == "MODEL"))
            foreach (var url in model.GetValues("model"))
            {
                var path = Path.Combine(_gameData, url.Replace('/', Path.DirectorySeparatorChar) + ".mu");
                if (!File.Exists(path))
                    continue;
                try
                {
                    foreach (var a in ModelExtractCache.ExtractFile(path).Animations)
                        foreach (var c in a.Clips)
                            list.Add(new ModelClip(c.Name, c.Duration, a.OwnerPath, c));
                }
                catch (Exception e) when (e is IOException or InvalidDataException)
                {
                    Log?.Invoke("Warning", "clips of " + path + ": " + e.Message);
                }
            }
        // Plan 2112: a part with no MODEL node names its model with the legacy mesh key (B9's F119: "mesh = model.mu"), as ModelRoots reads it (plan 1638). Its clips were
        // left out, so B9AnimationModules' "Cannot find animation named jet_engine_f119_throttle" and the engine mode and heat clips never played.
        if (list.Count == 0 && Periapsis.Data.Parts.PartModelPathResolver.Resolve(definition, _gameData) is { } resolved && File.Exists(resolved.Path))
        {
            try
            {
                foreach (var a in ModelExtractCache.ExtractFile(resolved.Path).Animations)
                    foreach (var c in a.Clips)
                        list.Add(new ModelClip(c.Name, c.Duration, a.OwnerPath, c));
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                Log?.Invoke("Warning", "clips of " + resolved.Path + ": " + e.Message);
            }
        }
        return list;
    }

    /// <summary>
    /// Plan 1725: a landed vessel's velocity relative to its body's centre in the sim's inertial frame, from its position: the body spins about the
    /// sim's +Z at 2π/period (<see cref="NativeWorld.SpinInWorld"/>'s convention), so the ground's velocity is that spin crossed with the position. Null
    /// for a body that does not turn or a position on the spin axis.
    /// </summary>
    public static (double X, double Y, double Z)? LandedBodyVelocity((double X, double Y, double Z) position, double rotationPeriod)
    {
        if (System.Math.Abs(rotationPeriod) <= 1e-9 || (position.X == 0 && position.Y == 0))
            return null;
        var spin = 2.0 * System.Math.PI / rotationPeriod;
        return (-spin * position.Y, spin * position.X, 0.0);
    }

    /// <summary>Plan 1725: a vessel's angular momentum in its own frame, L = MOI ∘ ω (the inertia diagonal in that frame), as MechJeb's VesselState reads it.</summary>
    public static Vector3 AngularMomentum(Vector3 moi, Vector3 omega) => new(moi.x * omega.x, moi.y * omega.y, moi.z * omega.z);

    /// <summary>Plan 2332 (E3): the last step's orbital velocity of each vessel, by key, for <see cref="Perturbation"/>.</summary>
    private readonly Dictionary<string, Vector3d> _lastObtVelocity = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 2332 (E3): <c>Vessel.perturbation</c>, the acceleration less gravity in world axes: the change of <c>obt_velocity</c> over the physics step,
    /// less the gravity at the vessel (<c>FlightGlobals.getGeeForceAtPosition</c>). The first step of a vessel has no previous velocity: gravity's
    /// opposite, what a craft held still reads [P]. The fuel mod's ullage step settles the propellant along it.
    /// </summary>
    private Vector3d Perturbation(Vessel vessel, string key)
    {
        var gravity = vessel.mainBody != null ? FlightGlobals.getGeeForceAtPosition(vessel.GetWorldPos3D(), vessel.mainBody) : Vector3d.zero;
        var velocity = vessel.obt_velocity;
        var dt = (double)TimeWarp.fixedDeltaTime;
        var had = _lastObtVelocity.TryGetValue(key, out var last);
        _lastObtVelocity[key] = velocity;
        var acceleration = had && dt > 1e-6 ? (velocity - last) / dt : Vector3d.zero;
        return acceleration - gravity;
    }

    /// <summary>One part's DLL modules as the session sees them.</summary>
    private sealed class NativePart : IExternalPart
    {
        private readonly NativeModuleProvider _provider;
        private readonly NativeWorld _world;
        private readonly NativePartHost _host;
        private readonly Dictionary<int, PartModule> _byExperiment = new();

        // Plan 1706: the experiment modules whose one-way clip has started (see Deployed).
        private readonly HashSet<int> _oneWayStarted = new();

        // Plan 1709: the latch is not in the DLL's own state (IsDeployed stays False for a one-way clip), so SaveState writes it on the module's node
        // under this name and the constructor reads it back from the saved state.
        private const string OneWayStartedKey = "periapsisOneWayStarted";

        private readonly List<(PartModule Module, string Name, int Ordinal, int ConfigIndex)> _named = new();

        private readonly bool _editor;

        public NativePart(NativeModuleProvider provider, NativeWorld world, NativePartHost host, ExternalPartRequest request, bool editor = false)
        {
            _editor = editor;
            _provider = provider;
            _world = world;
            _host = host;
            VesselKey = request.VesselKey;
            PartId = request.PartId;
            // Plan 1612: each DLL module's MODULE name and its ordinal among the part's MODULEs of that name (how a craft keys its actions).
            var configNames = request.Definition.SourceNode.Nodes.Where(n => n.Name == "MODULE").Select(n => n.GetValues("name") is { Count: > 0 } v ? v[0] : "").ToList();
            foreach (var (m, index) in host.Modules)
            {
                var name = index < configNames.Count ? configNames[index] : m.GetType().Name;
                if (Companions.Contains(name) && provider.ResolveModule(name) is null)
                    continue; // plan 1622: a companion stand-in is not the part's DLL module (not supplied, no controls, not saved)
                var ordinal = configNames.Take(index).Count(n => n == name);
                _named.Add((m, name, ordinal, index));
            }
            var used = new HashSet<PartModule>();
            for (var k = 0; k < request.ExperimentModules.Count; k++)
            {
                var id = request.ExperimentModules[k].ExperimentId;
                foreach (var (m, _) in host.Modules)
                    if (m is IScienceDataContainer && !used.Contains(m) && string.Equals(FieldText(m, "experimentID"), id, StringComparison.Ordinal))
                    {
                        _byExperiment[k] = m;
                        used.Add(m);
                        break;
                    }
            }
            // Plan 1976: a DLL experiment the port does not list (DMagic's magnetometer, which the port lost with plan 1728) has no port index; it takes
            // the indices after the port's own, so the session's experiment module k reaches it and it runs.
            var next = request.ExperimentModules.Count;
            foreach (var (m, _) in host.Modules)
                if (m is IScienceDataContainer && !used.Contains(m) && FieldText(m, "experimentID") is { Length: > 0 })
                {
                    _byExperiment[next++] = m;
                    used.Add(m);
                }
            // Plan 1709: a one-way latch the saved state carries (SaveState writes it per module, in the host's module order).
            if (request.SavedState is { Length: > 0 } savedText && ConfigParser.Parse(savedText).File is { } savedFile)
            {
                var savedModules = savedFile.Nodes.Where(n => n.Name == "MODULE").ToList();
                for (var i = 0; i < savedModules.Count && i < host.Modules.Count; i++)
                    if (savedModules[i].GetValues(OneWayStartedKey) is { Count: > 0 } flag && flag[0] == "True")
                        foreach (var (k, m) in _byExperiment)
                            if (ReferenceEquals(m, host.Modules[i].Module))
                                _oneWayStarted.Add(k);
            }
        }

        public bool OwnsExperiment(int module) => _byExperiment.ContainsKey(module);

        /// <summary>Plan 1979: one more than the highest experiment index this part runs (see <see cref="IExternalPart.ExperimentCount"/>).</summary>
        public int ExperimentCount => _byExperiment.Count == 0 ? 0 : _byExperiment.Keys.Max() + 1;

        public string VesselKey { get; internal set; }

        public string PartId { get; }

        public NativePartHost Host => _host;

        /// <summary>
        /// A DLL module that plays the part's deploy clip itself (it has the stock animation family's <c>animationName</c> field, or its MODULE name is of that family)
        /// replaces the port's deploy toggle <c>[H]</c>.
        /// </summary>
        public bool ReplacesPortControls => _named.Any(n => n.Module.GetType().GetField("animationName") is not null || Periapsis.Data.Parts.Modules.ModuleFamilies.Is("ModuleAnimateGeneric", n.Name));

        public bool SuppliesModule(string moduleName) => _named.Any(n => n.Name == moduleName || Periapsis.Data.Parts.Modules.ModuleFamilies.Resolve(n.Name) == moduleName);

        private readonly List<ExternalResourceChange> _changes = new();

        /// <summary>Records a resource the modules moved (the provider's request hook).</summary>
        internal void Record(string name, double delta, bool ownPart)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            for (var i = 0; i < _changes.Count; i++)
                if (_changes[i].Name == name && _changes[i].OwnPart == ownPart)
                {
                    _changes[i] = _changes[i] with { Delta = _changes[i].Delta + delta };
                    return;
                }
            _changes.Add(new ExternalResourceChange(name, delta, ownPart));
        }

        /// <summary>Plan 2360: the amounts of the part's own tanks as the step's mirror wrote them (null before the first mirror).</summary>
        private Dictionary<string, double>? _mirrored;
        private readonly List<ExternalResource> _added = new();

        /// <summary>
        /// Plan 2360: gives the part the tanks its prefab gained after the part was made (a scene's mod adds resources to prefabs when it starts: the
        /// life-support mod gives crewed pods their supplies when its scenario first loads, which a flight the head boots straight into reaches only at
        /// its first step, after the craft's tanks were built). The new tanks are reported once through <see cref="TakeAddedResources"/>.
        /// </summary>
        internal void AdoptPrefabResources()
        {
            var part = _host.Part;
            var before = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in part.Resources)
                before.Add(r.resourceName);
            NativePartHost.AddPrefabAdditions(part, part.partInfo?.partPrefab, null);
            // The loader's list entry may hold another prefab than the instance's (the light prefab a mod walks in PartLoader.LoadedPartsList, beside the
            // full prefab the instance was made from): what a mod added there counts too.
            var listed = PartLoader.getPartInfoByName(part.partInfo?.name ?? part.partName)?.partPrefab;
            NativePartHost.AddPrefabAdditions(part, listed, null);
            foreach (var r in part.Resources)
                if (!before.Contains(r.resourceName))
                    _added.Add(new ExternalResource("", r.resourceName, r.amount, r.maxAmount));
        }

        public IReadOnlyList<ExternalResource> TakeAddedResources()
        {
            if (_added.Count == 0)
                return Array.Empty<ExternalResource>();
            var list = _added.ToList();
            _added.Clear();
            return list;
        }

        /// <summary>Plan 2360: keeps the amounts the mirror just wrote into the stand-in part's tanks (see <see cref="TakeDirectWrites"/>).</summary>
        internal void NoteMirroredAmounts()
        {
            _mirrored ??= new Dictionary<string, double>(StringComparer.Ordinal);
            _mirrored.Clear();
            foreach (var r in _host.Part.Resources)
                _mirrored[r.resourceName] = r.amount;
        }

        /// <summary>
        /// Plan 2360: what the modules wrote into the part's own tanks directly (a mod that keeps its own resource books and sets <c>PartResource.amount</c>,
        /// as the life-support mod's resource cache does, instead of asking through <c>RequestResource</c>). The difference between a tank's amount now and
        /// the mirror's, less what requests already recorded for it, is recorded as an own change. A tank the sim does not mirror is not counted.
        /// </summary>
        private void TakeDirectWrites()
        {
            if (_mirrored is null || _mirrored.Count == 0)
                return;
            foreach (var r in _host.Part.Resources)
            {
                if (!_mirrored.TryGetValue(r.resourceName, out var before))
                    continue;
                var requested = 0.0;
                foreach (var c in _changes)
                    if (c.OwnPart && c.Name == r.resourceName)
                        requested += c.Delta;
                var direct = r.amount - before - requested;
                if (System.Math.Abs(direct) > 1e-12)
                    Record(r.resourceName, direct, true);            }
            foreach (var r in _host.Part.Resources)
                if (_mirrored.ContainsKey(r.resourceName))
                    _mirrored[r.resourceName] = r.amount;
        }

        public IReadOnlyList<ExternalResourceChange> TakeResourceChanges()
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            TakeDirectWrites();
            if (_changes.Count == 0)
                return Array.Empty<ExternalResourceChange>();
            var list = _changes.ToList();
            _changes.Clear();
            return list;
        }

        public IReadOnlyList<(string Label, string Value)> Readouts(bool controlled)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            using var culturePass = Periapsis.ModHost.Native.Engine.EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the fields
            var list = new List<(string, string)>();
            foreach (var (m, _, _, _) in _named)
                foreach (var f in m.Fields)
                    if (f.guiActive && !IsControl(f))
                    {
                        object? value = null;
                        _world.Runtime.Guard(() => value = f.GetValue(m));
                        list.Add((Text(f.guiName), value is IFormattable x ? FieldFormat.Text(x, f.guiFormat) + (f.guiUnits ?? "") : value?.ToString() ?? ""));
                    }
            return list;
        }

        /// <summary>
        /// Plan 1615: the fields the modules show in the editor (<c>guiActiveEditor</c>), each as its label and value text, controls included (shown as their
        /// value: an edit in the editor does not reach the DLL yet). Read after <c>OnStart(Editor)</c>, so a module that fills a field there is seen.
        /// </summary>
        public IReadOnlyList<(string Label, string Value)> EditorReadouts()
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            using var culturePass = Periapsis.ModHost.Native.Engine.EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the fields
            var list = new List<(string, string)>();
            foreach (var (m, _, _, _) in _named)
                foreach (var f in m.Fields)
                    if (f.guiActiveEditor)
                    {
                        object? value = null;
                        _world.Runtime.Guard(() => value = f.GetValue(m));
                        var text = value is bool b
                            ? (f.uiControlEditor is UI_Toggle t && !string.IsNullOrEmpty(b ? t.enabledText : t.disabledText) ? Text(b ? t.enabledText : t.disabledText) : b ? "On" : "Off")
                            : value is IFormattable x ? FieldFormat.Text(x, f.guiFormat) + (f.guiUnits ?? "") : value?.ToString() ?? "";
                        list.Add((Text(f.guiName), text));
                    }
            return list;
        }

        /// <summary>Plan 1614: a field the part window draws as a slider or switch: it declares a slider or switch control that is shown in flight.</summary>
        private static bool IsControl(BaseField f) =>
            f.PeriapsisDeclaredControl && f.uiControlFlight is UI_FloatRange or UI_Toggle && (f.uiControlFlight.scene & UI_Scene.Flight) != 0;

        /// <summary>
        /// Plan 1614: the fields shown in flight as a slider (<c>UI_FloatRange</c>) or a switch (<c>UI_Toggle</c>). A switch's words are its own
        /// <c>enabledText</c>/<c>disabledText</c>, else "On"/"Off" <c>[H]</c>. A control with <c>controlEnabled</c> false is left out <c>[P]</c>.
        /// </summary>
        public IReadOnlyList<ExternalField> Fields(bool controlled)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            var list = new List<ExternalField>();
            if (!controlled)
                return list; // a field's control is for the vessel in hand [H]
            using var culturePass = Periapsis.ModHost.Native.Engine.EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the fields
            foreach (var (m, name, _, index) in _named)
                foreach (var f in m.Fields)
                {
                    if (!f.guiActive || !IsControl(f) || !f.uiControlFlight.controlEnabled)
                        continue;
                    object? value = null;
                    _world.Runtime.Guard(() => value = f.GetValue(m));
                    var id = index + ":f:" + f.name;
                    if (f.uiControlFlight is UI_Toggle toggle)
                    {
                        var on = value is bool b ? b : value is IConvertible c && System.Convert.ToDouble(c, System.Globalization.CultureInfo.InvariantCulture) > 0.5;
                        var words = on ? (string.IsNullOrEmpty(toggle.enabledText) ? "On" : Text(toggle.enabledText)) : (string.IsNullOrEmpty(toggle.disabledText) ? "Off" : Text(toggle.disabledText));
                        list.Add(new ExternalField(id, name, f.name, Text(f.guiName), ExternalFieldKind.Toggle, on ? 1 : 0, 0, 1, 1, words));
                    }
                    else if (f.uiControlFlight is UI_FloatRange range && value is IConvertible number && value is not bool && value is not string)
                    {
                        var v = System.Convert.ToDouble(number, System.Globalization.CultureInfo.InvariantCulture);
                        var text = value is IFormattable x ? FieldFormat.Text(x, f.guiFormat) + (f.guiUnits ?? "") : "";
                        var (low, high, step) = SliderOf(range);
                    list.Add(new ExternalField(id, name, f.name, Text(f.guiName), ExternalFieldKind.Slider, v, low, high, step, text));
                    }
                }
            return list;
        }

        /// <summary>
        /// Plan 1614: sets a field from the part window, in its own type; a slider's value is clamped to its range and snapped to its increment from the
        /// minimum <c>[P]</c>; then the control's <c>onFieldChanged</c> runs with the old value (the archived reference's callback shape).
        /// </summary>
        public string? SetField(string id, double value)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            var parts = id.Split(':', 3);
            if (parts.Length != 3 || parts[1] != "f" || !int.TryParse(parts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index))
                return "unknown field";
            var module = _named.FirstOrDefault(n => n.ConfigIndex == index).Module;
            if (module?.Fields[parts[2]] is not { } field || !IsControl(field))
                return "unknown field";
            if (field.uiControlFlight is UI_FloatRange range)
                value = SnapSlider(range, value);
            var type = field.FieldType;
            object converted;
            if (type == typeof(bool))
                converted = value > 0.5;
            else if (type == typeof(float))
                converted = (float)value;
            else if (type == typeof(double))
                converted = value;
            else if (type == typeof(int))
                converted = (int)System.Math.Round(value);
            else
                return "field type " + type.Name + " is not editable";
            _world.Runtime.Guard(() =>
            {
                var old = field.GetValue(module);
                field.SetValue(converted, module);
                field.uiControlFlight.onFieldChanged?.Invoke(field, old);
            });
            return null;
        }

        private double _heatKw;

        /// <summary>Plan 1614: adds the part's <c>AddThermalFlux</c> of one tick to what the session takes next (the provider calls it after each tick).</summary>
        internal void CollectHeat()
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            _heatKw += _host.Part.ThermalFluxKw;
            _host.Part.ThermalFluxKw = 0;
        }

        public double TakeHeatKw()
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            var kw = _heatKw;
            _heatKw = 0;
            return kw;
        }

        /// <summary>
        /// Plan 1612: a member the session already offers as the experiment's own (run, reset, review, collect) on a module that runs an experiment
        /// for it: the stock experiment's names, which DMagic's modules keep <c>[P]</c> (modsigs: the methods its classes override).
        /// </summary>
        private bool IsScienceRole(PartModule m, string name) =>
            (_byExperiment.ContainsValue(m) || _editor && m is IScienceDataContainer) && name is "DeployExperiment" or "DeployExperimentExternal" or "ResetExperiment" or "ResetExperimentExternal"
                or "ReviewDataEvent" or "CollectDataExternalEvent" or "DeployAction" or "ResetAction";

        /// <summary>A label as the player reads it: a <c>#LOC</c> key resolved through the install's dictionaries.</summary>
        internal static string Text(string label) => GameHooks.Localize?.Invoke(label) ?? label;

        public IReadOnlyList<ExternalControl> Events(bool controlled) => Events(controlled, false);

        /// <summary>
        /// Plan 2123: <c>externalToEVAOnly</c> means "shown only to a person outside" (KAS marks every unfocused event of its parts so), not "never shown":
        /// the old filter dropped them all and a KAS part's window had no button.
        /// </summary>
        public IReadOnlyList<ExternalControl> Events(bool controlled, bool byPerson)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            _provider.TouchPartWindow(_host.Part); // plan 2125: the part's window is being shown: a mod that adds buttons to it (KAS's carried connector) does so now
            var list = new List<ExternalControl>();
            foreach (var (m, name, ordinal, index) in _named)
                foreach (var e in m.Events)
                    if (e.active && (controlled ? e.guiActive : e.guiActiveUnfocused && (byPerson || !e.externalToEVAOnly)))
                        list.Add(new ExternalControl(index + ":e:" + e.name, name, ordinal, e.name, Text(e.guiName), 0, IsScienceRole(m, e.name), controlled ? 0 : e.unfocusedRange));
            // Plan 2125: the part's own buttons (a mod's code adds them to a part it does not own), after the modules'; the id's module index is -1.
            foreach (var e in _host.Part.Events)
                if (e.active && (controlled ? e.guiActive : e.guiActiveUnfocused && (byPerson || !e.externalToEVAOnly))
                    && !_named.Any(n => n.Module.Events.Any(me => ReferenceEquals(me, e)))) // a button a module also keeps is listed once, as the module's
                    list.Add(new ExternalControl(PartEventIndex + ":e:" + e.name, "Part", 0, e.name, Text(e.guiName), 0, false, controlled ? 0 : e.unfocusedRange));
            return list;
        }

        /// <summary>Plan 2125: the module index in the id of a button that belongs to the part itself (<see cref="Part.Events"/>).</summary>
        private const int PartEventIndex = -1;

        public double? ObjectGapFromPerson()
        {
            var personPart = _provider.ActivePersonPart();
            if (personPart is null || ReferenceEquals(personPart, _host.Part))
                return null;
            var from = personPart.transform.position;
            double? best = null;
            foreach (var c in _host.Part.GetComponentsInChildren<Collider>(false))
            {
                if (!c.enabled || c.isTrigger)
                    continue;
                var d = (double)(c.ClosestPointOnBounds(from) - from).magnitude;
                if (best is null || d < best)
                    best = d;
            }
            return best;
        }

        public IReadOnlyList<ExternalControl> Actions()
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            var list = new List<ExternalControl>();
            foreach (var (m, name, ordinal, index) in _named)
                foreach (var a in m.Actions)
                    if (a.active)
                        list.Add(new ExternalControl(index + ":a:" + a.name, name, ordinal, a.name, Text(a.guiName), (int)a.defaultActionGroup & 0x1FFFF, IsScienceRole(m, a.name)));
            return list;
        }

        public string? Invoke(string id, bool activate = true)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            var parts = id.Split(':', 3);
            if (parts.Length != 3 || !int.TryParse(parts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index))
                return "unknown control";
            if (index == PartEventIndex && parts[1] == "e")
            {
                // Plan 2125: a button of the part itself, added by a mod's code (the button may be gone: its window closed).
                var own = _host.Part.Events.Find(b => b.name == parts[2]);
                if (own is null)
                    return "unknown control";
                _world.Runtime.Guard(own.Invoke);
                return null;
            }
            var module = _named.FirstOrDefault(n => n.ConfigIndex == index).Module;
            if (module is null)
                return "unknown control";
            if (parts[1] == "e" && module.Events[parts[2]] is { } e)
            {
                _world.Runtime.Guard(e.Invoke);
                // Plan 2123: an event that starts a mode waiting for the player's click (KAS's linking mode holds one input lock) needs the module's OnUpdate, which
                // the engine sends only to an active part: the part is active from the press on [H: the original's flight parts run OnUpdate; ours only when active].
                if (InputLockManager.GetControlLock(LinkingLock) != ControlTypes.None)
                    _host.Part.force_activate();
            }
            else if (parts[1] == "a" && module.Actions[parts[2]] is { } a)
                _world.Runtime.Guard(() => a.Invoke(new KSPActionParam(a.actionGroup, activate ? KSPActionType.Activate : KSPActionType.Deactivate)));
            else
                return "unknown control";
            return null;
        }

        public string? Run(int module)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            if (!_byExperiment.TryGetValue(module, out var m))
                return "no such experiment";
            var messages = GameHooks.Messages.Count;
            var before = SavedText(m);
            var count = ((IScienceDataContainer)m).GetScienceCount();
            if (m.Events["DeployExperiment"] is { } e)
                _world.Runtime.Guard(e.Invoke);
            else if (m.Actions["DeployAction"] is { } a)
                _world.Runtime.Guard(() => a.Invoke(new KSPActionParam(KSPActionGroup.None, KSPActionType.Activate)));
            else
                return "the module has no run event";
            // [H] A press that changed nothing the module saves, filed nothing and posted a message was refused: the message is why.
            if (((IScienceDataContainer)m).GetScienceCount() == count && SavedText(m) == before && GameHooks.Messages.Count > messages)
                return string.Join(" ", GameHooks.Messages.Skip(messages).Select(x => x.message));
            return null;
        }

        public string? Reset(int module)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            if (!_byExperiment.TryGetValue(module, out var m))
                return "no such experiment";
            if (m.Events["ResetExperiment"] is { } e)
                _world.Runtime.Guard(e.Invoke);
            else if (m.Actions["ResetAction"] is { } a)
                _world.Runtime.Guard(() => a.Invoke(new KSPActionParam(KSPActionGroup.None, KSPActionType.Activate)));
            return null;
        }

        public IReadOnlyList<ExternalScienceResult> Held(int module)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            if (!_byExperiment.TryGetValue(module, out var m))
                return Array.Empty<ExternalScienceResult>();
            ScienceData[]? data = null;
            _world.Runtime.Guard(() => data = ((IScienceDataContainer)m).GetData());
            return data is null ? Array.Empty<ExternalScienceResult>()
                : data.Where(d => d is not null).Select(d => new ExternalScienceResult(d.subjectID, d.title, d.dataAmount, d.baseTransmitValue, d.labValue)).ToList();
        }

        public void Discard(int module, string subjectId)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            if (!_byExperiment.TryGetValue(module, out var m))
                return;
            var c = (IScienceDataContainer)m;
            ScienceData[]? data = null;
            _world.Runtime.Guard(() => data = c.GetData());
            foreach (var d in data ?? Array.Empty<ScienceData>())
                if (d is not null && d.subjectID == subjectId)
                    _world.Runtime.Guard(() => c.DumpData(d));
        }

        public bool Deployed(int module)
        {
            using var installScope = new InstallFolderScope(_provider._installRoot);
            if (!_byExperiment.TryGetValue(module, out var m))
                return false;
            // Plan 1706: a one-way clip (DMagic's laser: oneWayAnimation) plays once and never sets IsDeployed, so the part counts as open from the moment its
            // clip starts. Latched: the clip ends and the part stays open (the session would otherwise play the retract).
            if (FieldText(m, "oneWayAnimation") == "True")
            {
                if (_oneWayStarted.Contains(module))
                    return true;
                var clip = FieldText(m, "animationName");
                if (!string.IsNullOrEmpty(clip))
                    foreach (var a in _host.Part.FindModelAnimators(clip))
                        if (a[clip] is { } state && (state.enabled || state.time > 0f))
                        {
                            // Plan 1984: the latch is not a persistent field, so the save-state watch does not see it. Drop the cached text, or
                            // SaveState keeps returning the save taken before the clip started and the latch never reaches the session's state.
                            if (_oneWayStarted.Add(module))
                                _savedText = null;
                            return true;
                        }
            }
            // The clip's state when the module keeps one (IsDeployed, DMagic), else the stock experiment's Deployed [H].
            return FieldText(m, "IsDeployed") is { } open ? open == "True" : FieldText(m, "Deployed") == "True";
        }

        /// <summary>Plan 1867: the state text of the last full save, and the persistent fields it was taken with.</summary>
        private string? _savedText;

        /// <summary>
        /// Plan 1867: each module's persistent fields as the last full save saw them. The per-step state capture reads these; the full save (<c>OnSave</c>)
        /// runs only when they change. Plan 1944 compared them as config nodes (the text they write was built for every host every step, 511 KiB a frame);
        /// plan 1952 compares the same sequence without building it (<see cref="PersistentFieldWatch"/>).
        /// </summary>
        private PersistentFieldWatch? _fieldWatch;

        /// <summary>
        /// Plan 1867: the part's saved state, taken every step. The game calls each module's <c>OnSave</c> when it saves a vessel, not every frame: a stand-in
        /// that ran it every step made Dynamic Battery Storage clear its buffer every frame ("Trying to clear buffer storage", 47,000 lines a run). So a step
        /// whose persistent fields did not change returns the last full save, and <c>OnSave</c> runs only with a field change (or the first save).
        /// </summary>
        public string SaveState()
        {
            // Plan 1964 (PERIAPSIS_PART_LAPS=1): the install-folder scope and the field walk are timed apart.
            var lap = PersistentFieldWatch.TypeLaps ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
            using var installScope = new InstallFolderScope(_provider._installRoot);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fw.install-scope", ref lap);
            _fieldWatch ??= new PersistentFieldWatch(_world.Runtime.GuardWithoutCulture);
            var unchanged = _fieldWatch.Unchanged(_host.Modules);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fw.unchanged", ref lap);
            if (_savedText is not null && unchanged)
                return _savedText;
            if (PersistentFieldWatch.WatchStats)
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("sw.full-saves", 0, 1);
            var file = new ConfigFile();
            file.Add(new ConfigPair(ExternalModules.FlightIdKey, _host.Part.flightID.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            var saved = SaveHostState();
            // Plan 1709: a latched one-way clip is saved with its part, so the reloaded part is open (Deployed reads the latch).
            if (saved is not null)
                foreach (var k in _oneWayStarted)
                    if (_byExperiment.TryGetValue(k, out var latched))
                    {
                        var index = _host.Modules.FindIndex(x => ReferenceEquals(x.Module, latched));
                        if (index >= 0 && index < saved.Count)
                            saved[index].AddValue(OneWayStartedKey, "True");
                    }
            foreach (var n in saved ?? new List<StubNode>())
                file.Add(NodeConvert.ToData(n));
            // Plan 1612: the part's saved form in the stand-in vessel follows (the flight-scene addons read it).
            if (_host.Part.protoPartSnapshot is { } snapshot && saved is not null)
            {
                snapshot.modules.Clear();
                foreach (var n in saved)
                    snapshot.modules.Add(new ProtoPartModuleSnapshot { moduleName = n.GetValue("name") ?? "", moduleValues = n });
            }
            // Plan 1982: the watch learns which watched fields this save does not write (their module's text is the same as before).
            _fieldWatch.FullSaved(saved is null ? null : ModuleTexts(saved));
            _savedText = ConfigWriter.WriteToString(file);
            return _savedText;
        }

        /// <summary>Plan 1982: each module's saved text, in the host's module order (the texts the watch compares between full saves).</summary>
        private static string[] ModuleTexts(List<StubNode> saved)
        {
            var texts = new string[saved.Count];
            for (var i = 0; i < saved.Count; i++)
                texts[i] = saved[i].ToString();
            return texts;
        }

        public void Dispose()
        {
            _provider._parts.Remove(this);
            _provider._partsVersion++;
            // Plan 2332 (N): the part's engine modules leave the host's ignition record with it.
            foreach (var (module, _) in _host.Modules)
                if (module is ModuleEngines engine)
                {
                    _provider._wantLit.Remove(engine);
                    _provider._hostStarved.Remove(engine);
                }
            // Plan 2254: the part's entry of the flight part tree goes with it; a stale entry listed a replaced craft's part beside the resumed one.
            foreach (var key in _provider._flightParts.Where(e => ReferenceEquals(e.Value.Part, _host.Part)).Select(e => e.Key).ToList())
                _provider._flightParts.Remove(key);
            if (_host.Part != null && _host.Part.vessel != null)
                _provider._modifiedVessels.Add(_host.Part.vessel); // plan 1686
            _host.Remove(_world);
        }

        /// <summary>
        /// Plan 1968: the host's own save, guarded. In its own method: the closure that captures the result is allocated when its scope is entered, so
        /// in <see cref="SaveState"/> it was allocated on every step, changed or not (about 32 bytes a host call, the save state's 2.19 KiB).
        /// </summary>
        private List<StubNode>? SaveHostState()
        {
            List<StubNode>? saved = null;
            _world.Runtime.Guard(() => saved = _host.Save());
            return saved;
        }

        private string SavedText(PartModule m)
        {
            var n = new StubNode("MODULE");
            _world.Runtime.Guard(() => m.Save(n));
            return n.ToString();
        }

        private static string? FieldText(PartModule m, string name)
        {
            var f = m.GetType().GetField(name);
            return f is null ? null : StubNode.Format(f.GetValue(m));
        }
    }
}
