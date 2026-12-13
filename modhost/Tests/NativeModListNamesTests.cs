// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>Plan 2200: the names a mod adds to ModuleManager's mod list come from the mod's own <c>ModuleManagerAddToModList</c>.</summary>
public class NativeModListNamesTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "999_KSP-Recall" };

    [ModFact("999_KSP-Recall")]
    [Trait("Tier", "Install")]
    public void A_folder_without_the_hook_runs_no_code_and_adds_no_name()
    {
        var gameData = Path.Combine(ModTier.RootRequired(Needs), "GameData");
        Assert.Empty(NativeModListNames.Names(gameData, new[] { "NoSuchModFolderForPlan2200" }));
    }

    [ModFact("999_KSP-Recall")]
    [Trait("Tier", "Install")]
    public void KSP_Recall_adds_its_flags_from_its_own_hook()
    {
        // The copy's KSP-Recall (999_KSP-Recall) returns the flags its code computes for this KSP version and install: the three that the
        // ModuleManager cache's MODULE nodes show (FundsKeeper, StealBackMyFunds, AttachedOnEditor) are among them.
        var gameData = Path.Combine(ModTier.RootRequired(Needs), "GameData");
        if (!Directory.Exists(Path.Combine(gameData, "999_KSP-Recall")))
            return;
        var names = NativeModListNames.Names(gameData, new[] { "999_KSP-Recall" }).ToList();
        Assert.Contains("KSPRECALL-FUNDSKEEPER", names);
        Assert.Contains("KSPRECALL-STEALBACKFUNDS", names);
        Assert.Contains("KSPRECALL-ATTACHED-ON-EDITOR", names);
        Assert.All(names, n => Assert.StartsWith("KSPRECALL-", n));
    }

    /// <summary>
    /// Plan 2201: KSPe's Exists.ByName reads the stand-ins' assembly list, which the provider sets later. The collection sets it to the run's own
    /// assemblies, so KSP-Recall's PROCEDURALPARTS-AN (its patches need ProceduralParts) is collected. The list is put back afterwards.
    /// </summary>
    [ModFact("999_KSP-Recall")]
    [Trait("Tier", "Install")]
    public void KSP_Recall_adds_PROCEDURALPARTS_AN_when_ProceduralParts_is_loaded()
    {
        var gameData = Path.Combine(ModTier.RootRequired(Needs), "GameData");
        if (!Directory.Exists(Path.Combine(gameData, "999_KSP-Recall")) || !Directory.Exists(Path.Combine(gameData, "ProceduralParts")))
            return;
        var before = AssemblyLoader.loadedAssemblies.Select(a => a.assembly).ToArray();
        // The copy's own folders (a three-folder set is not enough: KSPe's check reads the loaded list, which the other mods' assemblies fill in).
        var names = NativeModListNames.Names(gameData, ConfigDatabase.TopFolders(gameData).ToList()).ToList();
        Assert.Contains("KSPRECALL-PROCEDURALPARTS-AN", names);
        // The list is put back as it was; the stand-in list always holds the game's own assembly, so an empty list comes back as that one entry.
        var expected = before.Length == 0 ? new[] { typeof(AssemblyLoader).Assembly } : before;
        Assert.Equal(expected, AssemblyLoader.loadedAssemblies.Select(a => a.assembly).ToArray());
    }
}
