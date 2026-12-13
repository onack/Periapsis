// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Xunit;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2013: every stand-in assembly, and every mod assembly loaded from the mod corpus, must survive <c>Assembly.GetTypes()</c> (and the member
/// signatures of its types) with no <see cref="TypeLoadException"/>. KSPe's <c>Type.Find.ByQualifiedName</c> calls <c>GetTypes()</c> on each loaded
/// assembly; one type a stand-in lacks (KSPTextureLoader names <c>Unity.IO.LowLevel.Unsafe.ReadCommand</c>) fails the type initialisers of KSPe's
/// <c>Hierarchy`1</c> and <c>Reflection.Version`1</c> and TweakScale's icons. The stand-in test runs everywhere; the corpus tests need the mod corpus.
/// </summary>
[Collection("NativeWorld")]
public sealed class StandInGetTypesTests
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;

    public StandInGetTypesTests(ITestOutputHelper output) => _out = output;

    /// <summary>The <see cref="TypeLoadException"/>s <c>GetTypes()</c> and the members of each type raise for one assembly (none when complete).</summary>
    internal static List<string> TypeLoadFailures(Assembly asm)
    {
        var failures = new List<string>();
        Type[] types;
        try
        {
            types = asm.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            foreach (var inner in e.LoaderExceptions)
                if (inner is TypeLoadException)
                    failures.Add(asm.GetName().Name + ": " + inner.Message.Split('\n')[0]);
            return failures;
        }
        catch (TypeLoadException e)
        {
            failures.Add(asm.GetName().Name + ": " + e.Message.Split('\n')[0]);
            return failures;
        }
        // The members' signatures load the types they name, so a GetTypes that passes can still hide a miss in a member.
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var t in types)
        {
            try
            {
                _ = t.GetFields(all);
                _ = t.GetMethods(all);
                _ = t.GetProperties(all);
                _ = t.GetConstructors(all);
            }
            catch (TypeLoadException e)
            {
                failures.Add(asm.GetName().Name + " " + t.FullName + ": " + e.Message.Split('\n')[0]);
            }
        }
        return failures;
    }

    [Fact]
    public void Every_stand_in_assembly_lists_its_types_without_a_type_load_exception()
    {
        var failures = new List<string>();
        var checkedNames = new List<string>();
        foreach (var asm in NativeModLoadContext.StandIns.Values.Distinct())
        {
            checkedNames.Add(asm.GetName().Name!);
            failures.AddRange(TypeLoadFailures(asm));
        }
        _out.WriteLine("stand-in assemblies checked: " + checkedNames.Count + " (" + string.Join(", ", checkedNames.Order()) + ")");
        Assert.Empty(failures);
    }

    /// <summary>The mod corpus's GameData: each folder but the stock two, and each DLL that sits in GameData itself, as the harness loads them.</summary>
    private static (string GameData, string[] Folders) CorpusFolders()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var stock = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Squad", "SquadExpansion" };
        var folders = Directory.GetDirectories(gameData).Select(Path.GetFileName).Where(n => !stock.Contains(n!)).Select(n => n!)
            .Concat(Directory.GetFiles(gameData, "*.dll").Select(Path.GetFileName).Select(n => n!)).ToArray();
        return (gameData, folders);
    }

    /// <summary>
    /// Every DLL of the mod corpus, loaded through the native loader the harness uses, lists its types (and their members) with no
    /// <see cref="TypeLoadException"/>. Other loader exceptions are written to the output, not asserted.
    /// <para>
    /// Plan 2255: only this test's own loader's assemblies are checked. The process's assemblies also hold what other tests loaded into the shared
    /// process (another copy of a mod, a stand-in a different corpus test built), so a full run failed on a type that its own loader never touched.
    /// </para>
    /// </summary>
    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    [Trait("Tier", "Install")]
    public void Every_loaded_mod_assembly_lists_its_types_without_a_type_load_exception()
    {
        var (gameData, folders) = CorpusFolders();
        var loader = NativeModLoader.Load(gameData, folders);
        var failures = new List<string>();
        var others = new List<string>();
        foreach (var asm in loader.Assemblies.Distinct())
        {
            failures.AddRange(TypeLoadFailures(asm));
            try
            {
                _ = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                others.AddRange(e.LoaderExceptions.Where(x => x is not null && x is not TypeLoadException)
                    .Select(x => asm.GetName().Name + ": " + x!.GetType().Name + ": " + x.Message.Split('\n')[0]));
            }
        }
        _out.WriteLine("mod assemblies checked: " + loader.Assemblies.Count + " from " + folders.Length + " folders");
        foreach (var other in others.Distinct())
            _out.WriteLine("non-TypeLoad loader exception (not asserted): " + other);
        Assert.Empty(failures);
    }

    /// <summary>
    /// The type KSPTextureLoader names resolves under the engine's stand-in name, with the three fields its file reader sets (plan 2013's fix).
    /// The other engine types its DLLs name that the stand-ins do not model (the census lists them) are not covered here.
    /// </summary>
    [Fact]
    public void ReadCommand_resolves_under_the_core_stand_in_with_its_three_fields()
    {
        var type = Type.GetType("Unity.IO.LowLevel.Unsafe.ReadCommand, UnityEngine.CoreModule");
        Assert.NotNull(type);
        Assert.True(type!.IsValueType);
        Assert.NotNull(type.GetField("Buffer"));
        Assert.NotNull(type.GetField("Offset"));
        Assert.NotNull(type.GetField("Size"));
    }
}
