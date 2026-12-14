// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using Periapsis.Data.Content;
using Periapsis.ModHost.Native.Bundles;
using Periapsis.ModHost.Native.Game;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2200: the names that mods add to ModuleManager's mod list, by running each mod's own <c>ModuleManagerAddToModList</c> (a public static parameterless
/// method ModuleManager calls before it patches; KSP-Recall returns its <c>KSPRECALL-*</c> flags, which its patches read as <c>:NEEDS</c> gates). Only the DLLs
/// that declare the method are loaded, through <see cref="NativeModLoader.Load"/>, so no other mod's code runs here. The loader's process-wide state (the
/// current load context, the bundle prefab assemblies) is put back after the call, so a provider loaded earlier keeps its own. A method that throws is
/// recorded in <see cref="Failures"/> and its mod adds nothing (ModuleManager logs the same and goes on).
/// </summary>
public static class NativeModListNames
{
    /// <summary>The method ModuleManager calls on every mod assembly before it patches.</summary>
    public const string HookName = "ModuleManagerAddToModList";

    private static readonly byte[] HookBytes = Encoding.ASCII.GetBytes(HookName);
    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> Results = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> _failures = new();

    /// <summary>What the hooks could not give, one line each (empty when every hook ran).</summary>
    public static IReadOnlyCollection<string> Failures => _failures.ToArray();

    /// <summary>
    /// The names for the mod folders <paramref name="folders"/> of <paramref name="gameData"/>, in hook order. Computed once per folder set and install (a
    /// database rebuilt for the same mods reads the same names). Set as <see cref="Periapsis.Data.Patch.Dialect.ModListAdditions.Source"/>.
    /// </summary>
    public static IEnumerable<string> Names(string gameData, IReadOnlyList<string> folders)
    {
        var key = Path.GetFullPath(gameData) + "|" + string.Join(",", folders);
        return Results.GetOrAdd(key, _ => Run(gameData, folders));
    }

    private static IReadOnlyList<string> Run(string gameData, IReadOnlyList<string> folders)
    {
        if (!folders.Any(f => NativeModLoader.PluginDlls(gameData, f).Any(DeclaresHook)))
            return Array.Empty<string>();
        var names = new List<string>();
        var savedContext = NativeModLoadContext.Current;
        var savedBundles = BundlePrefabs.CurrentModAssemblies;
        // Plan 2201: the assembly list the stand-ins read (AssemblyLoader.loadedAssemblies) is set by the provider later, so during this run it held
        // whatever came before; KSPe's Exists.ByName reads it. It is set to this run's assemblies here and put back afterwards.
        var savedAssemblies = AssemblyLoader.loadedAssemblies.Select(a => a.assembly).ToList();
        try
        {
            // Every enabled mod's DLLs are loaded first, as the game has them when ModuleManager builds its list: a check that asks whether another
            // mod's assembly is loaded (KSPe's Exists.ByName: KSP-Recall's KSPRECALL-PROCEDURALPARTS-AN needs ProceduralParts and Scale) reads the same answer.
            var loader = NativeModLoader.Load(gameData, folders.ToArray());
            AssemblyLoader.PeriapsisSetAssemblies(loader.Assemblies.ToList());
            RunLoadingAddons(gameData, folders, loader);
            foreach (var asm in loader.Assemblies)
                foreach (var m in HooksOf(asm))
                {
                    try
                    {
                        if (m.Invoke(null, null) is System.Collections.IEnumerable added)
                            foreach (var n in added)
                                if (n is string s && s.Length > 0)
                                    names.Add(s);
                    }
                    catch (Exception e)
                    {
                        _failures.Enqueue(asm.GetName().Name + "." + HookName + " threw " + (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message);
                    }
                }
            foreach (var f in loader.Failures)
                _failures.Enqueue("load: " + f.Type + ": " + f.Reason);
        }
        finally
        {
            NativeModLoadContext.Current = savedContext;
            BundlePrefabs.CurrentModAssemblies = savedBundles;
            AssemblyLoader.PeriapsisSetAssemblies(savedAssemblies);
        }
        return names;
    }

    /// <summary>
    /// Plan 2360: in the original, ModuleManager calls the hook after the loading scene's "instantly" addons have run against the unpatched database, so
    /// a mod may fill its list there (the life-support mod's loader parses its settings and profile and adds <c>Profile*</c>/<c>Feature*</c>). The
    /// "instantly" addons of the assemblies that declare the hook are made here (Awake), sent Start, and destroyed, with the database reading the
    /// unpatched files of these folders. Other assemblies' addons do not run. An addon that throws is recorded in <see cref="Failures"/>.
    /// </summary>
    private static void RunLoadingAddons(string gameData, IReadOnlyList<string> folders, NativeModLoader loader)
    {
        var hookAssemblies = loader.Assemblies.Where(a => HooksOf(a).Any()).ToHashSet();
        if (hookAssemblies.Count == 0)
            return;
        var savedConfigs = GameHooks.DatabaseConfigs;
        var savedNode = GameHooks.DatabaseNode;
        var savedRoot = GameHooks.InstallRoot;
        var made = new List<MonoBehaviour>();
        try
        {
            ConfigDatabase? database = null;
            ConfigDatabase Db() => database ??= ConfigDatabase.Build(gameData, applyPatches: false, mods: new ModSet(folders.Concat(new[] { "Squad", "SquadExpansion" })));
            GameHooks.DatabaseConfigs = type =>
            {
                var list = new List<(string Url, ConfigNode Node)>();
                if (string.IsNullOrEmpty(type))
                    return list;
                foreach (var n in Db().TopLevel(type))
                {
                    var rel = n.File.RelativePath.Replace('\\', '/');
                    if (rel.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                        rel = rel[..^4];
                    list.Add((rel + "/" + type, NodeConvert.ToStub(n.Node)));
                }
                return list;
            };
            GameHooks.DatabaseNode = url =>
            {
                var cut = url?.LastIndexOf('/') ?? -1;
                if (cut <= 0)
                    return null!;
                var path = url![..cut] + ".cfg";
                var name = url[(cut + 1)..];
                foreach (var f in Db().ParsedFiles)
                    if (string.Equals(f.RelativePath, path, StringComparison.OrdinalIgnoreCase))
                        foreach (var n in f.File!.Nodes)
                            if (n.Name == name)
                                return NodeConvert.ToStub(n);
                return null!;
            };
            GameHooks.InstallRoot ??= Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameData))) + Path.DirectorySeparatorChar;
            GameDatabase.PeriapsisResetRoot();
            made.AddRange(loader.StartAddons(KSPAddon.Startup.Instantly, null, hookAssemblies.Contains));
            foreach (var b in made)
            {
                var start = b.GetType().GetMethod("Start", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (start is null || start.ReturnType != typeof(void))
                    continue;
                try
                {
                    start.Invoke(b, null);
                }
                catch (Exception e)
                {
                    var inner = e.InnerException ?? e;
                    _failures.Enqueue(b.GetType().FullName + ".Start threw " + inner.GetType().Name + ": " + inner.Message);
                }
            }
        }
        finally
        {
            foreach (var b in made)
                if (b != null)
                    UnityEngine.Object.DestroyImmediate(b.gameObject);
            GameHooks.DatabaseConfigs = savedConfigs;
            GameHooks.DatabaseNode = savedNode;
            GameHooks.InstallRoot = savedRoot;
            GameDatabase.PeriapsisResetRoot();
        }
    }

    /// <summary>True when the DLL's metadata names the hook (a byte search of the file; the name is ASCII in its string heap).</summary>
    private static bool DeclaresHook(string path)
    {
        try
        {
            return File.ReadAllBytes(path).AsSpan().IndexOf(HookBytes.AsSpan()) >= 0;
        }
        catch (IOException e)
        {
            _failures.Enqueue("read " + Path.GetFileName(path) + ": " + e.Message);
            return false;
        }
    }

    private static IEnumerable<MethodInfo> HooksOf(Assembly asm)
    {
        Type?[] types;
        try
        {
            types = asm.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types;
        }
        foreach (var t in types)
        {
            var m = t?.GetMethod(HookName, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (m is not null)
                yield return m;
        }
    }
}
