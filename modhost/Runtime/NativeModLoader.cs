// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using System.Runtime.Loader;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 1610: whether part modules may come from mods' own DLLs. Plan 1781: on by default (owner, 2026-11-18); it runs the DLLs of the mods the
/// player has enabled (<see cref="NativeModuleProvider.ResolveFolders"/>). <c>PERIAPSIS_MODHOST_NATIVE=0</c> (or <c>false</c>) turns it off.
/// </summary>
public static class NativeModules
{
    /// <summary>The environment variable that turns the layer off (<c>0</c> or <c>false</c>); unset or any other value leaves it on.</summary>
    public const string EnvironmentVariable = "PERIAPSIS_MODHOST_NATIVE";

    /// <summary>True unless the variable is "0" or "false" (plan 1781: the default).</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable(EnvironmentVariable) is not ("0" or "false" or "False");
}

/// <summary>
/// Plan 1610: the load context of one mod's DLLs. A reference to a stand-in name (<see cref="StandIns"/>) resolves to the one stand-in
/// assembly the host itself loaded, so the mod's <c>PartModule</c> is our <c>PartModule</c>. A reference to another DLL in the mod set
/// (by simple name) loads it here. Anything else (the .NET Framework names: <c>mscorlib</c>, <c>System</c>, <c>System.Core</c>) falls through
/// to the default context, where .NET 8 unifies them to its own facades. A mod binds the stand-ins at version 0.0.0.0 with no public key
/// (modsigs on DMagic.dll); ours are unsigned and 0.0.0.0, so the name check after the load passes.
/// </summary>
public sealed class NativeModLoadContext : AssemblyLoadContext
{
    private readonly IReadOnlyDictionary<string, string> _modDlls;

    public NativeModLoadContext(string name, IReadOnlyDictionary<string, string> modDllsBySimpleName) : base(name, isCollectible: false) => _modDlls = modDllsBySimpleName;

    /// <summary>Plan 1816: the context the last load of the mod set made (the default context's resolver names its DLLs through it).</summary>
    public static NativeModLoadContext? Current { get; set; }

    /// <summary>
    /// The mod assembly of this simple name that the live world runs: the one the current context loaded, else the most recently loaded copy. Every world loads its own
    /// copy of a mod DLL into a context that is never unloaded, so the first match of a name over the app domain is the oldest world's copy, whose statics (KIS's
    /// pick-up hand) are not the ones the live module reads.
    /// </summary>
    public static Assembly? LiveAssembly(string simpleName) =>
        Current?.Assemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, simpleName, StringComparison.Ordinal))
        ?? AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => string.Equals(a.GetName().Name, simpleName, StringComparison.Ordinal));

    /// <summary>
    /// Plan 1816: loads a PluginData DLL once, the way the original's loader leaves it to the mod: the mod's own load (<c>AppDomain.Load</c>, which
    /// answers from the caller's context first) then gets this copy. Plan 1973: it is loaded into this context, not the default one: a default-context
    /// copy outlives the world that loaded it and was compiled against that world's copies of the mod DLLs it names (TweakScale's PartDB then
    /// constructed scalers of the old Scale types: "Constructor on type ... not found" in the next world).
    /// </summary>
    public Assembly LoadHidden(string path) => LoadMod(path);

    /// <summary>Plan 1635: the framework shims' assembly name (the game stand-in forwards framework type names to it).</summary>
    public const string ShimsAssembly = "Periapsis.ModHost.FrameworkShims";

    static NativeModLoadContext()
    {
        // Plan 1635: the shims are copied beside this assembly but referenced by no project (their type names are the framework's), so the default
        // context does not know them: it finds them here when the game stand-in's forwarded name is first followed.
        Default.Resolving += (context, name) =>
        {
            // Plan 1789: a default-context binding to a stand-in name (KSPe's type scan from its helpers' initialisers runs in the default context) takes the
            // stand-in the mod context would give; without it that scan throws ReflectionTypeLoadException and the helper never initialises.
            // Plan 1816: the monolithic engine name gets its own forwarder, as in Load (a stand-in of another simple name is rejected by the runtime).
            if (string.Equals(name.Name, "UnityEngine", StringComparison.Ordinal))
                return typeof(Forwards.EngineForwards).Assembly;
            if (name.Name is { } standInName && StandIns.TryGetValue(standInName, out var standIn))
                return standIn;
            // Plan 1816: a PluginData DLL loaded into the default context (LoadHidden) binds the mod DLLs it names (TweakScale's version library names
            // KSPe and Scale): the default context answers with the mod set's copy, so one copy of each DLL exists.
            if (name.Name is { } modName && Current is { } current && current._modDlls.TryGetValue(modName, out var modPath))
                return current.LoadMod(modPath);
            if (!string.Equals(name.Name, ShimsAssembly, StringComparison.OrdinalIgnoreCase))
                return null;
            var path = Path.Combine(Path.GetDirectoryName(typeof(NativeModLoadContext).Assembly.Location) ?? AppContext.BaseDirectory, ShimsAssembly + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
    }

    /// <summary>The binding names the stand-ins answer to, and the assembly each resolves to.</summary>
    public static IReadOnlyDictionary<string, Assembly> StandIns { get; } = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase)
    {
        ["UnityEngine.CoreModule"] = typeof(MonoBehaviour).Assembly,
        // Plan 1640: a DLL built against the older single engine assembly names "UnityEngine" (the Steam controller bridge); its core types resolve to the
        // core stand-in. A type of another module named this way would stay a miss (none in the corpus [C: census]).
        ["UnityEngine"] = typeof(MonoBehaviour).Assembly,
        // Plan 1642: the code-annotation attributes the autopilot mod names by their own assembly; the core stand-in carries the one it uses
        // (UsedImplicitlyAttribute) [C: census, MechJeb2.dll was held back as "needs JetBrains.Annotations"].
        ["JetBrains.Annotations"] = typeof(MonoBehaviour).Assembly,
        ["UnityEngine.AnimationModule"] = typeof(Animation).Assembly,
        ["UnityEngine.PhysicsModule"] = typeof(Rigidbody).Assembly,
        ["UnityEngine.InputLegacyModule"] = typeof(Input).Assembly, // plan 1615
        ["UnityEngine.IMGUIModule"] = typeof(GUI).Assembly, // plan 1617
        ["UnityEngine.TextRenderingModule"] = typeof(FontStyle).Assembly, // plan 1617
        ["UnityEngine.UIModule"] = typeof(Canvas).Assembly, // plan 1621
        ["UnityEngine.UI"] = typeof(UnityEngine.UI.Button).Assembly, // plan 1621
        ["UnityEngine.AssetBundleModule"] = typeof(AssetBundle).Assembly, // plan 1621
        ["UnityEngine.ImageConversionModule"] = typeof(ImageConversion).Assembly, // plan 1625
        ["UnityEngine.AudioModule"] = typeof(AudioSource).Assembly, // plan 1627
        ["UnityEngine.Physics2DModule"] = typeof(Rigidbody2D).Assembly, // plan 1629
        ["UnityEngine.ParticleSystemModule"] = typeof(ParticleSystem).Assembly, // plan 1630
        ["UnityEngine.VehiclesModule"] = typeof(WheelCollider).Assembly, // plan 1634
        ["UnityEngine.UnityWebRequestWWWModule"] = typeof(WWW).Assembly, // plan 1634 (RasterPropMonitor's shader bundle)
        ["UnityEngine.UnityWebRequestModule"] = typeof(UnityEngine.Networking.UnityWebRequest).Assembly, // plan 1648 (the aerodynamics mod's textures)
        ["UnityEngine.UnityWebRequestTextureModule"] = typeof(UnityEngine.Networking.UnityWebRequestTexture).Assembly, // plan 1648
        ["Assembly-CSharp-firstpass"] = typeof(Vectrosity.VectorLine).Assembly, // plan 1634 (the line library SystemHeat draws with)
        ["Assembly-CSharp"] = typeof(PartModule).Assembly,
        ["0Harmony"] = typeof(HarmonyLib.Harmony).Assembly, // plan 1635: patches are recorded, never applied (Stubs/0Harmony)
        ["Scale_Redist"] = typeof(TweakScale.IRescalable).Assembly, // plan 1648: the rescaling interface library the aerodynamics mod implements
        ["Unity.Mathematics"] = typeof(Unity.Mathematics.math).Assembly, // plan 1648: the maths package the aerodynamics mod's voxel code uses
        ["Unity.Burst"] = typeof(Unity.Burst.BurstCompileAttribute).Assembly, // plan 1648: the job compiler's marker attribute
    };

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name ?? "";
        // Plan 1753: the monolithic engine name is answered by its own forwarder (Stubs/UnityEngine): the runtime rejects an assembly whose simple name
        // differs from the requested one (InvalidOperationException 0x80131509 on every type that names it: the TweakScale and Scale DLLs' 37 types).
        if (name == "UnityEngine")
            return typeof(Forwards.EngineForwards).Assembly;
        if (StandIns.TryGetValue(name, out var standIn))
            return standIn;
        if (_modDlls.TryGetValue(name, out var path))
            return LoadMod(path);
        return null;
    }

    /// <summary>
    /// Plan 1642: a rewritten DLL is loaded from a file of its own (the temp folder, one per content hash), not from memory: an assembly loaded from
    /// memory has an empty location, and the autopilot mod reads its version from its file (<c>FileVersionInfo.GetVersionInfo(Location)</c>: "the path
    /// is empty" in its core's load, so none of its modules loaded) [C]. The rewrite patches the metadata in place, so the version resource is kept.
    /// A mod that finds its folder from its location gets the temp folder [H: the corpus's rewritten mods take their folder from the root path].
    /// </summary>
    private static string RewrittenCopy(string path, byte[] bytes)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16];
        var dir = Path.Combine(Path.GetTempPath(), "periapsis-modhost-rewritten", hash);
        var file = Path.Combine(dir, Path.GetFileName(path));
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(dir);
            var part = file + "." + Guid.NewGuid().ToString("N") + ".part";
            File.WriteAllBytes(part, bytes);
            try
            {
                File.Move(part, file);
            }
            catch (IOException)
            {
                File.Delete(part); // another process wrote the same bytes first
            }
        }
        return file;
    }

    /// <summary>
    /// Plan 1631: loads a mod DLL, from rewritten bytes when it names a redirected framework type (<see cref="ModAssemblyRewriter"/>; the file it came
    /// from is kept in <c>GameHooks.AssemblyPaths</c>), else from its file.
    /// </summary>
    public Assembly LoadMod(string path)
    {
        lock (_loaded)
        {
            if (_loaded.TryGetValue(path, out var known))
                return known;
            var bytes = ModAssemblyRewriter.Rewrite(path, out _);
            Assembly asm;
            if (bytes is null)
                asm = LoadFromAssemblyPath(path);
            else
            {
                asm = LoadFromAssemblyPath(RewrittenCopy(path, bytes));
                Periapsis.ModHost.Native.Game.GameHooks.AssemblyPaths[asm] = path;
            }
            _loaded[path] = asm;
            return asm;
        }
    }

    private readonly Dictionary<string, Assembly> _loaded = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// A type of a mod DLL that could not be loaded, and why. Plan 2019: <paramref name="Folder"/> is the GameData folder the DLL came from ("" when the
/// failure is not about one DLL's file, e.g. a type that did not register).
/// </summary>
public sealed record NativeTypeFailure(string Assembly, string Type, string Reason, string Folder = "");

/// <summary>
/// Plan 1610: loads the plugin DLLs of GameData folders and finds their part modules and addons. The module registry maps a part
/// config's <c>MODULE name</c> to the DLL's class (the class's own name, as the original resolves it <c>[P]</c>: a MODULE node names the class).
/// </summary>
public sealed class NativeModLoader
{
    private readonly Dictionary<string, Type> _modules = new(StringComparer.Ordinal);
    private readonly List<Type> _addons = new();

    /// <summary>The loaded mod assemblies (the ones the game lists as loaded; plan 1806: not the <c>PluginData</c> DLLs).</summary>
    public List<Assembly> Assemblies { get; } = new();

    /// <summary>Plan 2008: the mod folder each loaded assembly came from (<see cref="FolderOf"/>).</summary>
    public Dictionary<Assembly, string> FolderOfAssembly { get; } = new();

    /// <summary>Plan 2008: the mod folder an assembly of this loader came from, or null (the stand-ins and the host's own).</summary>
    public string? FolderOf(Assembly assembly) => FolderOfAssembly.TryGetValue(assembly, out var folder) ? folder : null;

    /// <summary>Plan 2008: the folders this loader was given, in the order given (the load order the barrier follows).</summary>
    public List<string> FolderOrder { get; } = new();

    /// <summary>
    /// Plan 1806: the <c>PluginData</c> DLLs (a version-specific library a mod loads by its own check). They are loaded into the same context and their part
    /// modules and addons are registered, but the game's list of loaded assemblies does not show them: a mod that finds its own library already listed says
    /// "already loaded" and refuses it (TweakScale's dialog).
    /// </summary>
    public List<Assembly> HiddenAssemblies { get; } = new();

    /// <summary>Types that did not load (a base type or a field type the stand-ins lack), with the reason.</summary>
    public List<NativeTypeFailure> Failures { get; } = new();

    /// <summary>Part module classes by name.</summary>
    public IReadOnlyDictionary<string, Type> Modules => _modules;

    /// <summary>Classes marked <c>[KSPAddon]</c>.</summary>
    public IReadOnlyList<Type> Addons => _addons;

    /// <summary>
    /// The DLLs under <c>GameData/&lt;folder&gt;</c> (any depth), ordered by path. Plan 1806: a DLL under a <c>PluginData</c> folder is not one of the
    /// game's plugins (the original's loader does not load it; the mod loads it itself when it needs it), so it is not listed.
    /// </summary>
    public static IReadOnlyList<string> PluginDlls(string gameData, string folder)
    {
        // Plan 1629: a name ending in .dll is one file at that path (ModuleManager sits in GameData itself).
        if (folder.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            return File.Exists(Path.Combine(gameData, folder)) ? new[] { Path.Combine(gameData, folder) } : Array.Empty<string>();
        var root = Path.Combine(gameData, folder);
        if (!Directory.Exists(root))
            return Array.Empty<string>();
        return Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories)
            .Where(p => !IsInPluginData(root, p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Plan 1806: the DLLs under <c>GameData/&lt;folder&gt;</c> that lie under a <c>PluginData</c> folder (see <see cref="NativeModLoader.HiddenAssemblies"/>).</summary>
    public static IReadOnlyList<string> PluginDataDlls(string gameData, string folder)
    {
        var root = Path.Combine(gameData, folder);
        if (folder.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(root))
            return Array.Empty<string>();
        return Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories)
            .Where(p => IsInPluginData(root, p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Plan 1806: true when a file lies under a folder named <c>PluginData</c> (any case) below <paramref name="root"/>.</summary>
    public static bool IsInPluginData(string root, string file)
    {
        var folder = Path.GetDirectoryName(file) ?? root;
        return Path.GetRelativePath(root, folder).Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => string.Equals(segment, "PluginData", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Plan 1806: the DLLs of <paramref name="dlls"/> whose assembly name another DLL of the list already has, each with the DLL kept for that name. One
    /// copy per assembly name loads (two versions of one assembly cannot share a context); plan 1832 keeps the highest assembly version, then the highest
    /// file version, and a tie keeps the first in path order (the original's loader keeps one per name).
    /// </summary>
    public static IReadOnlyList<(string Path, string First)> SameNameDuplicates(IReadOnlyList<string> dlls)
    {
        // Plan 1832: of the DLLs sharing an assembly name the one kept is the highest assembly version, then the highest file version; a tie keeps the
        // one listed first (the original's order). Every other one is a duplicate, reported with the kept one.
        var identities = new List<DllIdentity>();
        foreach (var path in dlls)
        {
            if (AssemblyIdentityOf(path) is not { } identity)
                continue;
            identities.Add(new DllIdentity(path, identity.Name, identity.Version, FileVersionOf(path)));
        }
        return ChooseCopies(identities);
    }

    /// <summary>Plan 1832: one DLL's identity: its path, assembly name, assembly version and file version.</summary>
    public sealed record DllIdentity(string Path, string Name, Version Assembly, Version File);

    /// <summary>
    /// Plan 1832: for each assembly name the copy to load (the highest assembly version, then the highest file version, a tie to the one listed first), and
    /// the other copies of that name as (duplicate path, kept path) in list order. Pure: the metadata is read by the caller.
    /// </summary>
    public static IReadOnlyList<(string Path, string First)> ChooseCopies(IReadOnlyList<DllIdentity> identities)
    {
        var kept = new Dictionary<string, DllIdentity>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in identities)
        {
            if (!kept.TryGetValue(id.Name, out var best) || id.Assembly > best.Assembly || (id.Assembly == best.Assembly && id.File > best.File))
                kept[id.Name] = id;
        }
        return identities.Where(id => kept[id.Name].Path != id.Path).Select(id => (id.Path, kept[id.Name].Path)).ToList();
    }

    /// <summary>Plan 1832: a DLL's assembly name and assembly version from its metadata, or null when it is no assembly.</summary>
    private static (string Name, Version Version)? AssemblyIdentityOf(string path)
    {
        try
        {
            using var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(path));
            if (!pe.HasMetadata)
                return null;
            var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            if (!md.IsAssembly)
                return null;
            var def = md.GetAssemblyDefinition();
            return (md.GetString(def.Name), def.Version);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Plan 1832: a DLL's file version (the version resource), 0.0 when it has none or the platform does not read one.</summary>
    private static Version FileVersionOf(string path)
    {
        try
        {
            var text = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion ?? "";
            var match = System.Text.RegularExpressions.Regex.Match(text, @"^\d+(\.\d+){1,3}");
            return match.Success && Version.TryParse(match.Value, out var version) ? version : new Version(0, 0);
        }
        catch (Exception)
        {
            return new Version(0, 0);
        }
    }

    /// <summary>Loads every DLL of the folders into one context and registers what it defines. Returns the loader.</summary>
    public static NativeModLoader Load(string gameData, params string[] folders)
    {
        // Plan 1912: a load from the protected corpus (a test that names it directly) runs from the run's overlay, so the DLLs' own writes (logs,
        // PluginData, the patch cache) land there; the folders are copied in first.
        var install = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameData)));
        // Plan 2018: the install's own GameData (the corpus, not the overlay, which holds only the enabled folders): what the host presents is read from it.
        var installGameData = Periapsis.ModHost.Native.Game.GameHooks.StockGameData ?? gameData;
        if (install is not null && Periapsis.ModHost.Native.Game.ModWriteOverlay.IsProtected(install))
            gameData = Path.Combine(Periapsis.ModHost.Native.Game.ModWriteOverlay.Seed(install, folders), "GameData");
        var loader = new NativeModLoader();
        loader.FolderOrder.AddRange(folders.Distinct(StringComparer.OrdinalIgnoreCase));
        // Plan 1635: a DLL we stand in for (the patching library ships in its own folder) is not loaded: the stand-in answers its name.
        var hidden = folders.SelectMany(f => PluginDataDlls(gameData, f)).Where(p => !NativeModLoadContext.StandIns.ContainsKey(Path.GetFileNameWithoutExtension(p))).ToList();
        var hiddenPaths = new HashSet<string>(hidden, StringComparer.OrdinalIgnoreCase);
        var dlls = folders.SelectMany(f => PluginDlls(gameData, f)).Where(p => !NativeModLoadContext.StandIns.ContainsKey(Path.GetFileNameWithoutExtension(p))).Concat(hidden).ToList();
        // Plan 1832: a DLL whose ASSEMBLY name the host holds a stand-in for (999_Scale_Redist.dll is assembly Scale_Redist) is not loaded either. Every
        // reference to that name binds to the stand-in, so a copy loaded from the file would be a second assembly of one name: TweakScale's Scale.dll
        // then missed TweakScale.TweakScale.get_ScalingFactor() on the rescale (B9_Adapter_SM1 stayed at 1.25). Logged, as the original keeps one per name.
        foreach (var path in dlls.Where(p => AssemblyNameOf(p) is { } own && NativeModLoadContext.StandIns.ContainsKey(own)).ToList())
        {
            dlls.Remove(path);
            loader.Failures.Add(new NativeTypeFailure(Path.GetFileName(path), "", "not loaded: the host's stand-in answers assembly " + AssemblyNameOf(path) + " (one copy of each assembly name)", FolderOfPath(gameData, path)));
        }
        // Plan 1635: a plugin whose mod dependency is absent is held back, and so is anything depending on it (Contract Configurator's RemoteTech bridge
        // without RemoteTech threw from its addons every frame) [P: the original's loader does not start a plugin with a missing dependency].
        foreach (var (path, missingDependency) in MissingDependencies(dlls, PresentedAssemblyNames(installGameData)))
        {
            dlls.Remove(path);
            loader.Failures.Add(new NativeTypeFailure(Path.GetFileName(path), "", "not loaded: it needs " + missingDependency + ", which is not installed", FolderOfPath(gameData, path)));
        }
        // Plan 2332 slice J: a DLL that declares it needs a newer game than the host presents is not started, as the original's loader does not start
        // it (the burst mod's rewritten "*.zRetooled.dll" copies name game version 1.13.0; the copy beside it of the same assembly name is the one used).
        foreach (var (path, needs) in NeedsNewerGame(dlls))
        {
            dlls.Remove(path);
            loader.Failures.Add(new NativeTypeFailure(Path.GetFileName(path), "", "not loaded: it needs game version " + needs + " (KSPAssemblyDependency), above the " + HostGameVersion + " the host presents", FolderOfPath(gameData, path)));
        }
        // Plan 1806: a second DLL of an assembly name already listed is reported once and not loaded (it would throw FileLoadException in the shared context).
        foreach (var (path, first) in SameNameDuplicates(dlls))
        {
            dlls.Remove(path);
            loader.Failures.Add(new NativeTypeFailure(Path.GetFileName(path), "", "not loaded: an assembly named " + AssemblyNameOf(path) + " is already loaded from " + Path.GetFileName(first) + " (the highest version of the copies is kept)", FolderOfPath(gameData, path)));
        }
        var bySimple = dlls.GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        // Plan 1648: a DLL whose file name is not its assembly name (the patch loader's versioned file) is found by the assembly name too.
        foreach (var p in dlls)
            if (AssemblyNameOf(p) is { } own && !bySimple.ContainsKey(own))
                bySimple[own] = p;
        // Plan 2008: a DLL loads after every DLL whose assembly it references (stable otherwise), so a direct list in the wrong order still loads the library first.
        dlls = ModDependencyOrder.Order(dlls.Select(ModDependencies.ItemOf).ToList()).ToList();
        var folderOfPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            foreach (var p in PluginDlls(gameData, folder).Concat(PluginDataDlls(gameData, folder)))
                folderOfPath.TryAdd(p, folder);
        }
        var context = new NativeModLoadContext("modhost-native:" + string.Join(",", folders), bySimple);
        NativeModLoadContext.Current = context;
        foreach (var path in dlls)
        {
            try
            {
                // Plan 1816: a PluginData DLL is loaded once into the default context and hidden from the mods' domain view (AppDomain shim), as the
                // original's loader leaves it to its mod: the mod's own "already loaded?" check finds nothing and its load gets this copy.
                var asm = hiddenPaths.Contains(path) ? context.LoadHidden(path) : context.LoadMod(path);
                (hiddenPaths.Contains(path) ? loader.HiddenAssemblies : loader.Assemblies).Add(asm);
                if (folderOfPath.TryGetValue(path, out var owner))
                    loader.FolderOfAssembly[asm] = owner; // plan 2008: the folder an assembly came from (the barrier and the logs name it)
            }
            catch (Exception e)
            {
                loader.Failures.Add(new NativeTypeFailure(Path.GetFileName(path), "", e.GetType().Name + ": " + e.Message, FolderOfPath(gameData, path)));
            }
        }
        // Plan 1781: a DLL whose types cannot be read at all is reported and the others still register (one mod must not stop the rest).
        foreach (var asm in loader.Assemblies.Concat(loader.HiddenAssemblies))
        {
            try
            {
                loader.Register(asm);
            }
            catch (Exception e)
            {
                loader.Failures.Add(new NativeTypeFailure(asm.GetName().Name ?? "", "", "types not registered: " + e.GetType().Name + ": " + e.Message));
            }
        }
        Bundles.BundlePrefabs.CurrentModAssemblies = loader.Assemblies.ToArray(); // plan 1628
        return loader;
    }

    /// <summary>Plan 2019: the GameData folder a DLL lies in (its first path segment under <paramref name="gameData"/>), "" when it cannot be told.</summary>
    internal static string FolderOfPath(string gameData, string path)
    {
        try
        {
            var relative = Path.GetRelativePath(Path.GetFullPath(gameData), Path.GetFullPath(path));
            if (relative.StartsWith("..", StringComparison.Ordinal))
                return "";
            return relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// Plan 1635: the DLLs of <paramref name="dlls"/> that reference a mod assembly not among them (followed through: a DLL needing a held-back one is
    /// held back too), each with the first missing name. Framework and game-side names (stood in for or not) are not mod dependencies.
    /// </summary>
    public static IReadOnlyList<(string Path, string Missing)> MissingDependencies(IReadOnlyList<string> dlls, IEnumerable<string>? presentNames = null)
    {
        var refs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in dlls)
        {
            var names = new List<string>();
            try
            {
                using var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(path));
                if (pe.HasMetadata)
                {
                    var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
                    foreach (var h in md.AssemblyReferences)
                        names.Add(md.GetString(md.GetAssemblyReference(h).Name));
                }
            }
            catch (Exception)
            {
                // unreadable: the load reports it
            }
            refs[path] = names;
        }
        // Plan 1648: a DLL is present under its file name and its assembly name (the patch loader's file is "ModuleManager.4.2.3.dll", its assembly
        // "ModuleManager", which the community fixes reference).
        var present = new HashSet<string>(dlls.SelectMany(p => new[] { Path.GetFileNameWithoutExtension(p), AssemblyNameOf(p) }).Where(n => n != null)!,
            StringComparer.OrdinalIgnoreCase);
        // Plan 2018: a name the host presents itself (ModuleManager, see PresentedAssemblyNames) is present whether or not its DLL is in the list.
        present.UnionWith(presentNames ?? Array.Empty<string>());
        var held = new List<(string, string)>();
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var path in dlls)
            {
                var self = Path.GetFileNameWithoutExtension(path);
                if (!present.Contains(self))
                    continue;
                var missing = refs[path].FirstOrDefault(n => !present.Contains(n) && !FrameworkOrGame(n));
                if (missing is null)
                    continue;
                present.Remove(self);
                held.Add((path, missing));
                changed = true;
            }
        }
        return held;
    }

    /// <summary>
    /// Plan 2018: the assembly names the host presents without a DLL of the mod set. ModuleManager is one: the host runs its patch step itself
    /// (<c>AssemblyLoader.loadedAssemblies</c> lists it from the install's <c>ModuleManager*.dll</c>, <c>PresentedModuleManager</c>), so a mod that needs it
    /// (KSPCommunityFixes, and ROUtils and ProceduralParts through it) is not held back because the patcher's file is not in the list the player enabled.
    /// </summary>
    public static IReadOnlyList<string> PresentedAssemblyNames(string gameData)
    {
        var names = new List<string>();
        if (Directory.Exists(gameData)
            && Directory.GetFiles(gameData, "ModuleManager*.dll").Any(p => string.Equals(AssemblyNameOf(p), "ModuleManager", StringComparison.Ordinal)))
            names.Add("ModuleManager");
        return names;
    }

    /// <summary>Plan 2332 slice J: the game version the host presents (<c>Versioning</c>'s major, minor and revision).</summary>
    public static Version HostGameVersion => new(Versioning.version_major, Versioning.version_minor, Versioning.Revision);

    /// <summary>
    /// Plan 2332 slice J: the DLLs of <paramref name="dlls"/> whose <c>KSPAssemblyDependency("KSP", ...)</c> names a game version above
    /// <see cref="HostGameVersion"/>, with that version. The original's loader reports such a dependency as not met and does not start the DLL [C: the
    /// realism corpus's own log lists the four <c>*.zRetooled.dll</c> copies as missing dependency 'KSP' V1.13.0, and their plain copies without it].
    /// </summary>
    public static IReadOnlyList<(string Path, Version Needs)> NeedsNewerGame(IReadOnlyList<string> dlls)
    {
        var host = HostGameVersion;
        var held = new List<(string, Version)>();
        foreach (var path in dlls)
        {
            if (GameVersionNeeded(path) is { } needs && needs > host)
                held.Add((path, needs));
        }
        return held;
    }

    /// <summary>Plan 2332 slice J: the highest game version a DLL's <c>KSPAssemblyDependency("KSP", major, minor[, revision])</c> attributes name, or null.</summary>
    public static Version? GameVersionNeeded(string path)
    {
        try
        {
            using var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(path));
            if (!pe.HasMetadata)
                return null;
            var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            if (!md.IsAssembly)
                return null;
            Version? best = null;
            var names = new NativeLoadCensus.Names(md);
            foreach (var h in md.GetAssemblyDefinition().GetCustomAttributes())
            {
                var ca = md.GetCustomAttribute(h);
                if (ca.Constructor.Kind != System.Reflection.Metadata.HandleKind.MemberReference)
                    continue;
                var parent = md.GetMemberReference((System.Reflection.Metadata.MemberReferenceHandle)ca.Constructor).Parent;
                if (parent.Kind != System.Reflection.Metadata.HandleKind.TypeReference
                    || md.GetString(md.GetTypeReference((System.Reflection.Metadata.TypeReferenceHandle)parent).Name) != "KSPAssemblyDependency")
                    continue;
                var args = ca.DecodeValue(names).FixedArguments;
                if (args.Length < 3 || args[0].Value is not string name || !string.Equals(name, "KSP", StringComparison.Ordinal))
                    continue;
                var parts = args.Skip(1).Select(a => a.Value is int i ? i : 0).ToArray();
                var version = new Version(parts[0], parts[1], parts.Length > 2 ? parts[2] : 0);
                if (best is null || version > best)
                    best = version;
            }
            return best;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Plan 1648: a DLL's own assembly name from its metadata, or null when it cannot be read.</summary>
    private static string? AssemblyNameOf(string path)
    {
        try
        {
            using var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(path));
            if (!pe.HasMetadata)
                return null;
            var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            return md.IsAssembly ? md.GetString(md.GetAssemblyDefinition().Name) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool FrameworkOrGame(string name) =>
        NativeModLoadContext.StandIns.ContainsKey(name) || name is "mscorlib" or "netstandard" || name.StartsWith("System", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Assembly-CSharp", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Mono.", StringComparison.OrdinalIgnoreCase)
        || name is "KSPAssets" or "TMPro" or "Unity.TextMeshPro" or "Ionic.Zip"; // Plan 1769: Ionic.Zip ships in the game's own Managed folder

    private void Register(Assembly asm)
    {
        Type?[] types;
        try
        {
            types = asm.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types;
            foreach (var le in e.LoaderExceptions)
                if (le is not null)
                    Failures.Add(new NativeTypeFailure(asm.GetName().Name ?? "", (le as TypeLoadException)?.TypeName ?? "", le.Message));
        }
        foreach (var t in types)
        {
            if (t is null || t.IsAbstract || t.IsGenericTypeDefinition)
                continue;
            if (typeof(PartModule).IsAssignableFrom(t))
                _modules[t.Name] = t;
            else if (typeof(ScenarioModule).IsAssignableFrom(t) && Scenario(t) is not null)
                _scenarios.Add(t); // plan 1620
            else if (typeof(VesselModule).IsAssignableFrom(t))
                _vesselModules.Add(t); // plan 1624
            else if (typeof(MonoBehaviour).IsAssignableFrom(t) && HasAddon(t))
                _addons.Add(t);
        }
    }

    private readonly List<Type> _scenarios = new();
    private readonly List<Type> _vesselModules = new();

    /// <summary>Plan 1624: the mods' vessel module classes (added to every stand-in vessel by <see cref="NativeWorld.AttachVesselModules"/>).</summary>
    public IReadOnlyList<Type> VesselModules => _vesselModules;

    /// <summary>Plan 1620: scenario module classes marked <c>[KSPScenario]</c>.</summary>
    public IReadOnlyList<Type> Scenarios => _scenarios;

    private bool? _fliesVessels;

    /// <summary>
    /// Plan 1686: a loaded DLL joins a vessel's control chain (its metadata references the vessel's fly-by-wire or autopilot callbacks). Such a mod flies
    /// the whole vessel and reads every part of it (its engines, tanks, decouplers and their stages for its staging and stage statistics), so the flight
    /// gives it every part, as the original's loaded vessel has them [C: the autopilot saw only its own part, staged six times in a row and found no
    /// stage statistics]. From the DLLs' member references only, nothing run.
    /// </summary>
    public bool FliesVessels => _fliesVessels ??= Assemblies.Any(ReferencesControlChain);

    private static readonly HashSet<string> ControlChainMembers = new(StringComparer.Ordinal) { "OnFlyByWire", "OnAutopilotUpdate", "OnPreAutopilotUpdate", "OnPostAutopilotUpdate" };

    private static bool ReferencesControlChain(Assembly assembly) => ReferencesMember(assembly, ControlChainMembers, "Vessel");

    private bool? _listensToCrewEva;

    /// <summary>
    /// Plan 2317: a loaded DLL listens to the crew's EVA events (its metadata references <c>GameEvents.onCrewOnEva</c> or <c>onCrewBoardVessel</c>). Such a
    /// mod gives a person on EVA its own supplies in the person's stand-in part, so that part is made even with no kerbal module loaded (TAC Life Support
    /// without KIS). From the DLLs' member references only, nothing run.
    /// </summary>
    public bool ListensToCrewEva => _listensToCrewEva ??= Assemblies.Any(a => ReferencesMember(a, CrewEvaEvents, "GameEvents"));

    /// <summary>Plan 2317: TAC Life Support is among the loaded assemblies (the mod that fills the kerbal part's supplies at the space centre).</summary>
    public bool HasTacLifeSupport => Assemblies.Any(a => string.Equals(a.GetName().Name, "TacLifeSupport", StringComparison.Ordinal));

    private static readonly HashSet<string> CrewEvaEvents = new(StringComparer.Ordinal) { "onCrewOnEva", "onCrewBoardVessel" };

    /// <summary>True when the DLL's metadata references a member of <paramref name="names"/> on a type named <paramref name="parentType"/>.</summary>
    private static bool ReferencesMember(Assembly assembly, IReadOnlySet<string> names, string parentType)
    {
        try
        {
            if (string.IsNullOrEmpty(assembly.Location) || !File.Exists(assembly.Location))
                return false;
            using var stream = File.OpenRead(assembly.Location);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            if (!pe.HasMetadata)
                return false;
            var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            foreach (var handle in md.MemberReferences)
            {
                var member = md.GetMemberReference(handle);
                if (!names.Contains(md.GetString(member.Name)) || member.Parent.Kind != System.Reflection.Metadata.HandleKind.TypeReference)
                    continue;
                if (md.GetString(md.GetTypeReference((System.Reflection.Metadata.TypeReferenceHandle)member.Parent).Name) == parentType)
                    return true;
            }
        }
        catch (IOException) { }
        catch (BadImageFormatException) { }
        return false;
    }

    /// <summary>Plan 1620: a class's <c>[KSPScenario]</c>, or null.</summary>
    public static KSPScenario? Scenario(Type t)
    {
        try
        {
            return t.GetCustomAttribute<KSPScenario>(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Plan 1620: whether an addon marked <paramref name="startup"/> starts in <paramref name="scene"/>. The composite values are the corpus's compiled
    /// constants: -4 (SystemHeat, Dynamic Battery Storage and Kerbal Actuators windows that show in flight and the editor) is flight and editor [P]; -5
    /// (SCANsat's toolbar, SystemHeat's raycast manager) is flight, editor and space centre [H]; -3 all game scenes [H]; -6 flight and space centre [H].
    /// Plan 1875: an "every scene" addon starts with each scene, not with the planetary system's spawn: that stage is no scene, and the spawn runs before the
    /// main menu's addons create the Sun's star (Kopernicus's star patch). Kopernicus's shadow manager then read the bodies with no star and threw.
    /// Plan 2020: an every-scene addon is not part of the instant batch either. The batch makes its addons before any of them has started, so an addon
    /// that reads what another instant addon sets up in its Start (the visual enhancements mod's manager reads its shader loader's "loaded" in Awake)
    /// saw it unset and never set up its configs. The loading screen makes the every-scene addons in a second call, after the instant batch has started.
    /// </summary>
    public static bool StartsIn(KSPAddon.Startup startup, KSPAddon.Startup scene) => startup == scene
        || (startup == KSPAddon.Startup.EveryScene && scene != KSPAddon.Startup.PSystemSpawn && scene != KSPAddon.Startup.Instantly) || startup switch
    {
        KSPAddon.Startup.AllGameScenes => scene is KSPAddon.Startup.SpaceCentre or KSPAddon.Startup.EditorAny or KSPAddon.Startup.Flight or KSPAddon.Startup.TrackingStation,
        KSPAddon.Startup.FlightAndEditor => scene is KSPAddon.Startup.Flight or KSPAddon.Startup.EditorAny,
        KSPAddon.Startup.FlightEditorAndKSC => scene is KSPAddon.Startup.Flight or KSPAddon.Startup.EditorAny or KSPAddon.Startup.SpaceCentre,
        KSPAddon.Startup.FlightAndKSC => scene is KSPAddon.Startup.Flight or KSPAddon.Startup.SpaceCentre,
        _ => false,
    };

    private static bool HasAddon(Type t)
    {
        try
        {
            return t.GetCustomAttribute<KSPAddon>(false) is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The DLL's class for a MODULE name when the layer is on (<see cref="NativeModules.Enabled"/>) or <paramref name="force"/>; else null (the native port stays).</summary>
    public Type? Resolve(string moduleName, bool force = false) =>
        (force || NativeModules.Enabled) && _modules.TryGetValue(moduleName, out var t) ? t : null;

    /// <summary>
    /// Plan 1648: DLLs whose addons only change the original game's own code, so they are loaded (other mods reference their types) but their addons are
    /// not started. The community fixes: 1 of its 7 addons installs its patches through the patching library, which the layer records and never applies
    /// (plan 1635), and the others replace the original's asset loader, config-node parser and loading report, which our engine does not have
    /// [C: its addon names and the census; the per-patch list is plan 1648's]. Started, they threw 10 exceptions in the menu alone.
    /// </summary>
    public static readonly HashSet<string> PatchOnlyAssemblies = new(StringComparer.OrdinalIgnoreCase) { "KSPCommunityFixes" };

    /// <summary>
    /// Plan 1807 (owner decision, 2026-11-18): helper DLLs whose only player-facing job is the original game's UI plumbing. They are loaded and their
    /// API stays callable (other mods reference their types and call their windows and toolbar registration), but their own addons are not started:
    /// no first-run dialog (the click-through blocker's focus choice, the toolbar wrapper's intro, the stock alarm-clock disabler's first run) and no
    /// settings window opens. Names are assembly names (checked with <c>AssemblyName.GetAssemblyName</c>).
    /// </summary>
    public static readonly HashSet<string> PresentNotStartedAssemblies = new(StringComparer.OrdinalIgnoreCase) { "ClickThroughBlocker", "ToolbarControl", "StockAlarmClockDisabler" };

    /// <summary>
    /// Plan 2159: DLLs whose addon runs the native Burst toolchain, which the host does not run (Burst is off here: the jobs run as managed code).
    /// KSPBurst compiles the mods' Burst jobs by starting a child process that writes a generated library under the data folder; started here it
    /// ran that process and logged its failure in every boot. Like <see cref="PresentNotStartedAssemblies"/> the DLL is loaded (the mods that list
    /// it as a dependency find it) and no addon of it starts, so no process runs, its loading-screen step does not exist and nothing is written; its
    /// post-load hook, which reads the addon's instance, is not called either. No other mod calls a KSPBurst member (the corpus only names it in
    /// dependency attributes).
    /// </summary>
    public static readonly HashSet<string> ToolchainAssemblies = new(StringComparer.OrdinalIgnoreCase) { "KSPBurst" };

    /// <summary>
    /// Creates every addon whose start is <paramref name="startup"/> on its own object (engine Awake now, Start on the next tick).
    /// A "once" addon already created is not made again. Returns the behaviours made.
    /// </summary>
    public List<MonoBehaviour> StartAddons(KSPAddon.Startup startup, HashSet<Type>? alreadyOnce = null, Func<Assembly, bool>? include = null)
    {
        var made = new List<MonoBehaviour>();
        foreach (var t in _addons)
        {
            var assembly = t.Assembly.GetName().Name ?? "";
            if (PatchOnlyAssemblies.Contains(assembly) || PresentNotStartedAssemblies.Contains(assembly) || ToolchainAssemblies.Contains(assembly))
                continue;
            if (include is not null && !include(t.Assembly)) // plan 2008: one mod's addons (the load barrier)
                continue;
            var a = t.GetCustomAttribute<KSPAddon>(false)!;
            if (!StartsIn(a.startup, startup))
                continue;
            if (a.once && alreadyOnce is not null && !alreadyOnce.Add(t))
                continue;
            // Plan 1620: an addon whose constructor or Awake throws (a member the stand-ins lack) is logged as the engine logs a script exception and
            // skipped; the others still start.
            Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Guard(() => made.Add((MonoBehaviour)new GameObject(t.Name).AddComponent(t)));
        }
        return made;
    }
}
