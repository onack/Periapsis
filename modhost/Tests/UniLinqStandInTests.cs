// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2017: the game's query operators (namespace <c>UniLinq</c>, <c>Stubs/Assembly-CSharp/UniLinq.cs</c>) must carry every member the corpus's
/// compiled mods bind, with the exact signature, or the JIT throws <c>MissingMethodException</c> the first time a method reaches it. KSPBurst's
/// Burst package search (its archive extraction and plugin scan) bound <c>Reverse</c> and <c>Concat</c>, which the stand-in lacked: the owner's log
/// read "Burst package not found: Method not found: ... UniLinq.Enumerable.Reverse" and then "Burst compiler had errors". KSPCommunityFixes binds <c>All</c>.
/// </summary>
[Collection("NativeWorld")]
public sealed class UniLinqStandInTests
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private static MethodInfo PublicStatic(string name) =>
        typeof(UniLinq.Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static).Single(m => m.Name == name);

    [Fact]
    public void Reverse_is_generic_over_IEnumerable_and_returns_IEnumerable()
    {
        var m = PublicStatic("Reverse");
        Assert.True(m.IsGenericMethodDefinition);
        var t = m.GetGenericArguments()[0];
        Assert.Equal(typeof(IEnumerable<>).MakeGenericType(t), m.ReturnType);
        Assert.Equal(new[] { typeof(IEnumerable<>).MakeGenericType(t) }, m.GetParameters().Select(p => p.ParameterType));
        Assert.Equal(new[] { 3, 2, 1 }, UniLinq.Enumerable.Reverse(new[] { 1, 2, 3 }).ToArray());
    }

    [Fact]
    public void Concat_takes_two_sequences_of_one_element_type()
    {
        var m = PublicStatic("Concat");
        Assert.True(m.IsGenericMethodDefinition);
        var t = m.GetGenericArguments()[0];
        Assert.Equal(typeof(IEnumerable<>).MakeGenericType(t), m.ReturnType);
        Assert.Equal(2, m.GetParameters().Length);
        Assert.All(m.GetParameters(), p => Assert.Equal(typeof(IEnumerable<>).MakeGenericType(t), p.ParameterType));
        Assert.Equal(new[] { "a", "b", "c" }, UniLinq.Enumerable.Concat(new[] { "a", "b" }, new[] { "c" }).ToArray());
    }

    [Fact]
    public void All_takes_a_predicate_and_returns_bool()
    {
        var m = PublicStatic("All");
        Assert.True(m.IsGenericMethodDefinition);
        var t = m.GetGenericArguments()[0];
        Assert.Equal(typeof(bool), m.ReturnType);
        Assert.Equal(typeof(IEnumerable<>).MakeGenericType(t), m.GetParameters()[0].ParameterType);
        Assert.True(UniLinq.Enumerable.All(new[] { 2, 4 }, x => x % 2 == 0));
        Assert.False(UniLinq.Enumerable.All(new[] { 2, 3 }, x => x % 2 == 0));
    }

    /// <summary>
    /// Plan 2017: KSPBurst's dependency scan reads <c>KSPAssemblyDependency.name</c> as a field (<c>ldfld</c>) on every assembly attribute; the stand-in
    /// had a property, which failed with MissingFieldException once the Reverse member was present.
    /// </summary>
    [Fact]
    public void KSPAssemblyDependency_name_is_a_field_the_burst_dependency_scan_reads()
    {
        var field = typeof(KSPAssemblyDependency).GetField("name", BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(field);
        Assert.Equal(typeof(string), field.FieldType);
        var attribute = new KSPAssemblyDependency("KSPBurst", 1, 0);
        Assert.Equal("KSPBurst", field.GetValue(attribute));
        // The four-argument constructor the corpus binds (MissingMethodException "Method not found: KSPAssemblyDependency..ctor(String, Int32, Int32, Int32)").
        Assert.NotNull(typeof(KSPAssemblyDependency).GetConstructor(new[] { typeof(string), typeof(int), typeof(int), typeof(int) }));
        Assert.Equal("KSPBurst", field.GetValue(new KSPAssemblyDependency("KSPBurst", 1, 0, 3)));
    }

    /// <summary>
    /// Every <c>UniLinq</c> member a corpus DLL binds resolves on the stand-in: the load census (which reads each DLL's member references with their
    /// signatures, as <c>modsigs</c> does) lists no <c>Assembly-CSharp!UniLinq.</c> member as missing. Before plan 2017 it listed three (Reverse and
    /// Concat from KSPBurst, All from KSPCommunityFixes).
    /// </summary>
    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Every_UniLinq_member_the_corpus_binds_is_on_the_stand_in()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        _ = NativeLoadCensus.Run(gameData, out var missing);
        var unresolved = missing.Where(m => m.Member.StartsWith("Assembly-CSharp!UniLinq.", StringComparison.Ordinal))
            .Select(m => $"{m.Member} ({string.Join(", ", m.Dlls)})").ToList();
        Assert.Empty(unresolved);
    }
}
