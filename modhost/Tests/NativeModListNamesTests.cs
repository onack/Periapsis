// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>Plan 2200: the names a mod adds to ModuleManager's mod list come from the mod's own <c>ModuleManagerAddToModList</c>.</summary>
public class NativeModListNamesTests
{
    [OracleFact]
    [Trait("Tier", "Install")]
    public void A_folder_without_the_hook_runs_no_code_and_adds_no_name()
    {
        var gameData = Path.Combine(OracleFactAttribute.OracleCorpus()!, "GameData");
        Assert.Empty(NativeModListNames.Names(gameData, new[] { "NoSuchModFolderForPlan2200" }));
    }

    [OracleFact]
    [Trait("Tier", "Install")]
    public void KSP_Recall_adds_its_flags_from_its_own_hook()
    {
        // The copy's KSP-Recall (999_KSP-Recall) returns the flags its code computes for this KSP version and install: the three that the
        // ModuleManager cache's MODULE nodes show (FundsKeeper, StealBackMyFunds, AttachedOnEditor) are among them.
        var gameData = Path.Combine(OracleFactAttribute.OracleCorpus()!, "GameData");
        if (!Directory.Exists(Path.Combine(gameData, "999_KSP-Recall")))
            return;
        var names = NativeModListNames.Names(gameData, new[] { "999_KSP-Recall" }).ToList();
        Assert.Contains("KSPRECALL-FUNDSKEEPER", names);
        Assert.Contains("KSPRECALL-STEALBACKFUNDS", names);
        Assert.Contains("KSPRECALL-ATTACHED-ON-EDITOR", names);
        Assert.All(names, n => Assert.StartsWith("KSPRECALL-", n));
    }
}
