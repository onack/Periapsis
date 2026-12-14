// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 (slice D): the planet pack's runtime. With the realism set, Kopernicus showed its "not able to load the custom planetary system"
/// warning (<c>KopernicusFail</c>). Its injector reads every type of the mod DLLs (<c>Assembly.GetTypes()</c> in <c>MaterialLoader.BuildRegistry</c>
/// and <c>ConfigParser.GetModTypes</c>). Two stand-in gaps made types fail to load: the stand-in <c>IModuleInfo</c> lacked the members its implementers
/// carry (RealChute, and <c>ModuleEngines</c> for RealFuels' engine), and <c>UIPartActionThermalDisplay</c> was missing (RealismOverhaul). Any one
/// of them stops the injector before it builds the stock system prefab, so <c>Kopernicus.Templates</c>' static constructor fails and
/// <c>MainMenuFixer</c> and <c>RuntimeUtility.LateUpdate</c> throw every frame.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KopernicusRuntimeTests
{
    /// <summary>The realism DLLs whose types the injector reads and that the gaps above made fail (each must load every one of its types).</summary>
    private static readonly string[] DllsWhoseTypesTheInjectorReads =
    {
        "RealChute.dll", "RealFuels.dll", "SolverEngines.dll", "FerramAerospaceResearch.dll", "RealismOverhaul.dll",
    };

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Injector_read_dlls_load_every_type()
    {
        var gameData = Path.Combine(RssCorpus.Root()!, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out _);

        foreach (var dll in DllsWhoseTypesTheInjectorReads)
        {
            var row = Assert.Single(rows, r => r.Dll == dll);
            Assert.Null(row.Error);
            var reasons = string.Join(" | ", NativeLoadCensus.LastFailedMethods.Where(l => l.StartsWith(dll + "\t(type load)", StringComparison.Ordinal)));
            Assert.True(row.TypesFailed == 0, $"{dll}: {row.TypesFailed} of {row.TypesDefined} types did not load: {reasons}");
        }
    }
}
