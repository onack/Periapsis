// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Runtime.CompilerServices;
using System.Text;
using Periapsis.ModHost.Native.Game;
using Periapsis.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2011 (GitHub KSP-Periapsis/Periapsis #16, #17): KSPe's Hierarchy static constructor (its install root, Path.AppRoot) throws on a normal
/// start on the owner's other PC, which TweakScale reports as the type initializer of KSPe.IO.Hierarchy`1 throwing. Each case runs the KSPe type
/// initializers in a fresh load context (its statics are per load) under one setup of the install root, the overlay and the stand-in assembly
/// location, and writes what throws. Needs the reference install's TweakScale folder (PERIAPSIS_MOD_CORPUS), skipped without it.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KspeHierarchyTests
{
    private readonly ITestOutputHelper _out;

    public KspeHierarchyTests(ITestOutputHelper o) => _out = o;

    /// <summary>A copy of the corpus TweakScale folder under an install-shaped tree (GameData, KSP_x64_Data/Managed) with a placeholder game assembly.</summary>
    private static string MakeInstall(string corpusTweakScale, string name, bool withGameData, bool withTweakScale)
    {
        var root = Path.Combine(CorpusCopy.RunRoot, "p2011-" + name, "Kerbal Space Program Modded");
        var managed = Path.Combine(root, "KSP_x64_Data", "Managed");
        Directory.CreateDirectory(managed);
        File.WriteAllBytes(Path.Combine(managed, "Assembly-CSharp.dll"), new byte[] { 0x4d, 0x5a, 1, 2, 3 });
        if (withGameData)
            Directory.CreateDirectory(Path.Combine(root, "GameData"));
        if (withGameData && withTweakScale)
            CopyTree(corpusTweakScale, Path.Combine(root, "GameData", "TweakScale"));
        return Path.GetFullPath(root) + Path.DirectorySeparatorChar;
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(from))
            CopyTree(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private static string Describe(Exception e)
    {
        var sb = new StringBuilder();
        for (var x = e; x is not null; x = x.InnerException)
            sb.Append(x.GetType().FullName).Append(": ").Append(x.Message.Split('\n')[0]).Append(" | ");
        return sb.ToString();
    }

    /// <summary>
    /// Loads TweakScale from gameData in a fresh load context and runs the KSPe type initializers in the order TweakScale's first touch does:
    /// the non-generic Hierarchy, then the generic one. Returns one line per initializer: ok, or the exception chain it threw.
    /// </summary>
    private static string Probe(string gameData, Action? afterLoad = null)
    {
        var loader = NativeModLoader.Load(gameData, "TweakScale");
        afterLoad?.Invoke();
        var failures = string.Join("; ", loader.Failures.Select(f => f.Assembly + " " + f.Type + " " + f.Reason.Split('\n')[0]));
        var asm = loader.Assemblies.FirstOrDefault(a => a.GetType("KSPe.IO.Hierarchy") is not null);
        if (asm is null)
            return "no KSPe.IO.Hierarchy; loaded: " + string.Join(",", loader.Assemblies.Select(a => a.GetName().Name))
                + "; failures: " + string.Join("; ", loader.Failures.Select(f => f.Reason));
        var results = new List<string>();
        try
        {
            RuntimeHelpers.RunClassConstructor(asm.GetType("KSPe.IO.Hierarchy")!.TypeHandle);
            results.Add("Hierarchy ok");
        }
        catch (Exception e)
        {
            results.Add("Hierarchy threw " + Describe(e));
        }
        try
        {
            var generic = asm.GetType("KSPe.IO.Hierarchy`1")!.MakeGenericType(typeof(string));
            RuntimeHelpers.RunClassConstructor(generic.TypeHandle);
            results.Add("Hierarchy`1 ok");
        }
        catch (Exception e)
        {
            results.Add("Hierarchy`1 threw " + Describe(e));
        }
        results.Insert(0, "loader failures: " + failures);
        return string.Join("\n", results);
    }

    /// <summary>
    /// Plan 2011: KSPe's <c>AddOnVersionChecker.LoadVersionFromFile</c> decodes a .version file with Tiny.Json.Decode into the version type, whose
    /// Versioning field has only a four-argument constructor. Returns "ok" or the exception chain of that decode.
    /// </summary>
    private static string DecodeVersion(string gameData)
    {
        var loader = NativeModLoader.Load(gameData, "TweakScale");
        var asm = loader.Assemblies.First(a => a.GetType("KSPe.Util.AddOnVersionChecker") is not null);
        var versionType = asm.GetType("KSPe.Util.AddOnVersionChecker+Version")!;
        var json = File.ReadAllText(Path.Combine(gameData, "TweakScale", "TweakScale.version"));
        var tiny = asm.GetType("Tiny.Json")!;
        var decode = tiny.GetMethods().Single(m => m.Name == "Decode" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
            .MakeGenericMethod(versionType);
        try
        {
            var value = decode.Invoke(null, new object?[] { json });
            return "decode ok: " + (value is null ? "null" : value.GetType().FullName);
        }
        catch (System.Reflection.TargetInvocationException e) when (e.InnerException is not null)
        {
            return "decode threw " + Describe(e.InnerException);
        }
    }

    /// <summary>
    /// Case 7 (the fix): the provider is made before any mod runs, with no root set before (a normal start). The install is then the root, the game
    /// assembly lies under the root the mods see, and KSPe's Hierarchy initialisers succeed.
    /// </summary>
    [ModFact("TweakScale")]
    public void Case7_provider_sets_the_install_root_before_the_first_mod_load()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case7", withGameData: true, withTweakScale: true);
        GameHooks.InstallRoot = null;
        var provider = new NativeModuleProvider(install, new[] { "TweakScale" });
        Assert.NotNull(provider);
        Assert.Equal(install, GameHooks.InstallRoot);
        var location = StandInAssemblyLocation.Location(typeof(KSPUtil).Assembly);
        var root = KSPUtil.ApplicationRootPath;
        _out.WriteLine("case7 root=" + root + " location=" + location);
        Assert.StartsWith(Path.GetFullPath(root), Path.GetFullPath(location), StringComparison.OrdinalIgnoreCase);
        var result = Probe(Path.Combine(install, "GameData"));
        _out.WriteLine(result);
        Assert.Contains("Hierarchy`1 ok", result);
    }

    /// <summary>
    /// Plan 2013: the type scan that KSPe's <c>Type.Find.ByQualifiedName</c> runs (<c>GetTypes()</c> on each loaded assembly) passes for the TweakScale
    /// load, and KSPe's generic <c>Version`1</c> initialises. The scan failed on the missing <c>Unity.IO.LowLevel.Unsafe.ReadCommand</c>.
    /// </summary>
    [ModFact("TweakScale")]
    public void Case8_type_scan_and_version_generic_initialise_after_the_stand_in_fix()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case8", withGameData: true, withTweakScale: true);
        GameHooks.InstallRoot = null;
        var provider = new NativeModuleProvider(install, new[] { "TweakScale" });
        Assert.NotNull(provider);
        var loader = NativeModLoader.Load(Path.Combine(install, "GameData"), "TweakScale");
        var scanFailures = loader.Assemblies.SelectMany(StandInGetTypesTests.TypeLoadFailures).ToList();
        _out.WriteLine("case8 type-scan failures: " + string.Join(" | ", scanFailures));
        Assert.Empty(scanFailures);
        var versionType = loader.Assemblies.SelectMany(a => a.GetTypes()).FirstOrDefault(t => t.IsGenericTypeDefinition && t.Name == "Version`1" && t.Namespace?.StartsWith("KSPe", StringComparison.Ordinal) == true);
        Assert.NotNull(versionType);
        RuntimeHelpers.RunClassConstructor(versionType!.MakeGenericType(typeof(string)).TypeHandle);
        _out.WriteLine("case8 Version`1 initialised: " + versionType.FullName);
    }

    /// <summary>Case 6: the .version decode that KSPe runs when the checker loads (the Versioning field has no parameterless constructor).</summary>
    [ModFact("TweakScale")]
    public void Case6_version_file_decode()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case6", withGameData: true, withTweakScale: true);
        GameHooks.InstallRoot = install;
        _out.WriteLine(DecodeVersion(Path.Combine(install, "GameData")));
    }

    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "TweakScale" };

    private static string CorpusTweakScale() => Path.Combine(ModTier.RootRequired(Needs), "GameData", "TweakScale");

    /// <summary>Case 1: a normal start. The install is not protected, so the mods see the install itself.</summary>
    [ModFact("TweakScale")]
    public void Case1_normal_start_install_root_with_GameData()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case1", withGameData: true, withTweakScale: true);
        GameHooks.InstallRoot = install;
        var result = Probe(Path.Combine(install, "GameData"));
        _out.WriteLine("case1 root=" + KSPUtil.ApplicationRootPath + " location=" + StandInAssemblyLocation.Location(typeof(KSPUtil).Assembly));
        _out.WriteLine(result);
    }

    /// <summary>Case 2: a protected install (a harness, or a shell naming it) with the run's overlay as the root the mods see.</summary>
    [ModFact("TweakScale")]
    public void Case2_protected_install_with_overlay_root()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case2", withGameData: true, withTweakScale: true);
        GameHooks.InstallRoot = install;
        ModWriteOverlay.ProtectHarnessInstall(install);
        ModWriteOverlay.ModsRootFor(install, null, new[] { "TweakScale" });
        var result = Probe(Path.Combine(install, "GameData"));
        _out.WriteLine("case2 root=" + KSPUtil.ApplicationRootPath + " location=" + StandInAssemblyLocation.Location(typeof(KSPUtil).Assembly));
        _out.WriteLine(result);
    }

    /// <summary>Case 3: no install root set (the stand-in game assembly has no path, and ApplicationRootPath is empty).</summary>
    [ModFact("TweakScale")]
    public void Case3_empty_install_root()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case3", withGameData: true, withTweakScale: true);
        GameHooks.InstallRoot = null;
        var result = Probe(Path.Combine(install, "GameData"));
        _out.WriteLine("case3 root=[" + KSPUtil.ApplicationRootPath + "] location=[" + StandInAssemblyLocation.Location(typeof(KSPUtil).Assembly) + "]");
        _out.WriteLine(result);
        // Pinned: with no root known the game assembly falls back to the host's folder, which has no GameData, and Origin fails (the Case 7 fix avoids this).
        Assert.Contains("Hierarchy`1 threw", result);
    }

    /// <summary>
    /// Case 5: the install root is set only after the mods' loader has run (the provider's loader runs before its world sets the root, as on
    /// a start with no world yet). The loader's own static initialisers then see no root.
    /// </summary>
    [ModFact("TweakScale")]
    public void Case5_install_root_set_after_the_loader_runs()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case5", withGameData: true, withTweakScale: true);
        GameHooks.InstallRoot = null;
        var result = Probe(Path.Combine(install, "GameData"), afterLoad: () => GameHooks.InstallRoot = install);
        _out.WriteLine("case5 root=" + KSPUtil.ApplicationRootPath + " location=" + StandInAssemblyLocation.Location(typeof(KSPUtil).Assembly));
        _out.WriteLine(result);
    }

    /// <summary>Case 4: the install root has no GameData above the game assembly, while the mods load from another tree.</summary>
    [ModFact("TweakScale")]
    public void Case4_no_GameData_above_the_stand_in_location()
    {
        using var _ = ModWriteOverlay.Restoring();
        var install = MakeInstall(CorpusTweakScale()!, "case4", withGameData: true, withTweakScale: true);
        var bare = MakeInstall(CorpusTweakScale()!, "case4-bare", withGameData: false, withTweakScale: false);
        GameHooks.InstallRoot = bare;
        var result = Probe(Path.Combine(install, "GameData"));
        _out.WriteLine("case4 root=" + KSPUtil.ApplicationRootPath + " location=" + StandInAssemblyLocation.Location(typeof(KSPUtil).Assembly));
        _out.WriteLine(result);
        // Pinned: an install root without GameData is not a game install; Origin finds no GameData above the game assembly.
        Assert.Contains("Hierarchy`1 threw", result);
    }
}
