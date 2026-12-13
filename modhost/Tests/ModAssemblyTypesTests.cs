// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1803: every assembly the host loads from the mod corpus, and every stand-in, must return all its types from <c>GetTypes()</c> without a
/// <c>ReflectionTypeLoadException</c>. KSPe's <c>Type.Find</c> and <c>Type.Exists</c> call <c>GetTypes()</c> on every assembly of the domain, so one
/// assembly whose types do not load throws in TweakScale's start (plan 1803, the owner's all-mods run). The original game returns every type of every
/// loaded DLL, so a stand-in that lacks a type a mod derives from or implements is a gap, not a detail.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModAssemblyTypesTests
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;

    public ModAssemblyTypesTests(ITestOutputHelper o) => _out = o;

    /// <summary>The corpus folders the host loads with every mod on: every folder of <c>GameData</c> but the stock ones.</summary>
    private static string[] ModFolders(string gameData) =>
        Directory.GetDirectories(gameData).Select(Path.GetFileName).Where(f => f is not ("Squad" or "SquadExpansion")).Select(f => f!).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Every_loaded_assembly_returns_all_its_types()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var loader = NativeModLoader.Load(gameData, ModFolders(gameData));
        var assemblies = loader.Assemblies.Concat(NativeModLoadContext.StandIns.Values).Distinct().ToList();
        var failing = new List<string>();
        foreach (var asm in assemblies)
        {
            try
            {
                _ = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                var missing = e.LoaderExceptions.Where(x => x is not null).Select(x => x!.Message.Split('\n')[0]).Distinct().ToList();
                failing.Add($"{asm.GetName().Name}: {e.Types.Count(t => t is null)} of {e.Types.Length} types null; " + string.Join(" | ", missing));
            }
        }
        _out.WriteLine($"{assemblies.Count} assemblies checked (mods and stand-ins), {failing.Count} whose GetTypes() throws");
        foreach (var line in failing)
            _out.WriteLine("  " + line);
        Assert.Empty(failing);
    }

}
