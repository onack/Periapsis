// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1620: the broad load census (<see cref="NativeLoadCensus"/>) over every DLL of the mod corpus: types loaded, methods the JIT compiles, stand-in
/// references present, each with its denominator, and the most-referenced members the stand-ins lack. The table is written to the test output and,
/// with <c>PERIAPSIS_CENSUS_OUT</c> set, to that file.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModLoadCensusTests
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;

    public ModLoadCensusTests(ITestOutputHelper o) => _out = o;

    /// <summary>Plan 1642: the DLLs earlier slices ran and whose references are expected whole (the rest of a growing corpus is reported only).</summary>
    private static readonly HashSet<string> Triaged = new(StringComparer.Ordinal)
    {
        "B9AnimationModules.dll", "B9PartSwitch.dll", "ContractConfigurator.dll", "DeployableEngines.dll", "DMagic.dll", "DynamicBatteryStorage.dll",
        "Firespitter.dll", "RasterPropMonitor.dll", "NearFutureElectrical.dll", "NFPropUtils.dll", "NearFuturePropulsion.dll", "NearFutureSolar.dll",
        "NearFutureUtils.dll", "Restock.dll", "SCANsat.dll", "SCANsat.Unity.dll", "SmokeScreen.dll", "SystemHeat.dll", "KerbalActuators.dll",
        "ModuleManager.4.2.3.dll", "MechJeb2.dll", "MechJebLibBindings.dll", "KerbalEngineer.dll", "KerbalEngineer.Unity.dll", "KerbalAlarmClock.dll",
        "ToolbarControl.dll", "ClickThroughBlocker.dll", "StockAlarmClockDisabler.dll",
    };

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Every_corpus_dll_is_counted_with_its_denominators()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        var text = NativeLoadCensus.Format(rows, missing, 60);
        _out.WriteLine(text);
        if (Environment.GetEnvironmentVariable("PERIAPSIS_CENSUS_OUT") is { Length: > 0 } file)
            File.WriteAllText(file, NativeLoadCensus.Format(rows, missing, int.MaxValue));

        // Plan 2332 slice J: a DLL that needs a newer game (the burst mod's KSPBurst.zRetooled.dll) is left out, as the original's loader leaves it out.
        Assert.Equal(Directory.GetFiles(gameData, "*.dll", SearchOption.AllDirectories).Length, rows.Count + NativeLoadCensus.LastNotStarted.Count);
        Assert.DoesNotContain(rows, r => (r.Error ?? "").Contains("FileLoadException", StringComparison.Ordinal));
        // The mods this layer already runs load whole and compile whole (plans 1610 to 1619).
        foreach (var dll in new[] { "DMagic.dll", "NearFutureElectrical.dll", "NearFutureSolar.dll" })
        {
            var r = rows.Single(x => x.Dll == dll);
            Assert.Null(r.Error);
            Assert.Equal(0, r.TypesFailed);
        }
        // Plan 1620's added stand-ins are no longer listed missing.
        foreach (var added in new[] { "Assembly-CSharp!ScenarioModule::OnSave(ConfigNode) : System.Void", "Assembly-CSharp!HighLogic" })
            Assert.DoesNotContain(missing, m => m.Member == added);
        // Plan 1621: the engine, RCS and camera stand-ins, and every reference into the canvas UI, UI module and asset bundle assemblies.
        foreach (var added in new[] { "Assembly-CSharp!ModuleEngines", "Assembly-CSharp!ModuleEngines::maxThrust : System.Single", "Assembly-CSharp!ModuleRCS",
                     "Assembly-CSharp!MultiModeEngine", "UnityEngine.CoreModule!UnityEngine.Camera" })
            Assert.DoesNotContain(missing, m => m.Member == added);
        // Plan 1642: per DLL the layer has triaged, not per assembly: the corpus keeps growing (47 DLLs, then 52 with the aerodynamics mod and the
        // community fixes, which miss canvas members no slice has looked at yet); an untriaged DLL's misses are reported, not failed.
        var untriaged = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var asm in new[] { "UnityEngine.UI", "UnityEngine.UIModule", "UnityEngine.AssetBundleModule" })
            foreach (var m in missing.Where(m => m.Member.StartsWith(asm + "!", StringComparison.Ordinal)))
            {
                Assert.DoesNotContain(m.Dlls, d => Triaged.Contains(d));
                untriaged.UnionWith(m.Dlls);
            }
        _out.WriteLine("untriaged DLLs missing canvas, UI or bundle members: " + string.Join(", ", untriaged));
        Assert.True(rows.Sum(r => r.GameRefs) >= rows.Sum(r => r.StandInRefs));
        // Plan 1635: no override narrows a stand-in's access (that stops a type loading), and SystemHeat's converter overrides reach the mod.
        Assert.DoesNotContain(NativeLoadCensus.LastOverrideFaults, f => f.Contains("\tload:", StringComparison.Ordinal));
        Assert.DoesNotContain(NativeLoadCensus.LastOverrideFaults, f => f.StartsWith("SystemHeat.dll", StringComparison.Ordinal) && f.Contains("GetHeatThrottle", StringComparison.Ordinal));
        Assert.Equal(0, rows.Single(r => r.Dll == "ContractConfigurator.dll").GameMissing);
        // Plan 1642: the autopilot mod, the flight engineer, the alarm clock and their helpers bind whole and compile whole (when the corpus has them).
        foreach (var dll in new[] { "MechJeb2.dll", "MechJebLibBindings.dll", "KerbalEngineer.dll", "KerbalAlarmClock.dll", "ToolbarControl.dll", "ClickThroughBlocker.dll", "StockAlarmClockDisabler.dll" })
            if (rows.SingleOrDefault(r => r.Dll == dll) is { } r)
            {
                Assert.Null(r.Error);
                Assert.Equal(0, r.GameMissing);
                Assert.Equal(0, r.MethodsFailed);
            }
    }

    /// <summary>
    /// Plan 1701: the stand-in members that KSPCommunityFixes' uncompiled methods are blocked by, per method (<see cref="NativeLoadCensus.MethodGaps"/>), ranked
    /// greedily: each pick is the member that would compile the most methods alone (the methods whose only missing member it is), then the most methods it
    /// appears in. Harmony's members are left out (no Harmony patching in this plan). Rows go to <c>PERIAPSIS_GAPS_OUT</c> when set, and to the test output.
    /// </summary>
    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Kspcf_stand_in_gaps_ranked_per_method()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var dll = Directory.GetFiles(gameData, "KSPCommunityFixes.dll", SearchOption.AllDirectories).Single();
        var gaps = NativeLoadCensus.MethodGaps(dll, out var methods);
        var pending = gaps.Select(g => new HashSet<string>(g.Missing.Where(r => r.Assembly != "0Harmony").Select(r => r.Key), StringComparer.Ordinal))
            .Where(s => s.Count > 0).ToList();
        var harmonyOnly = gaps.Count(g => g.Missing.All(r => r.Assembly == "0Harmony"));
        var lines = new List<string>
        {
            $"SUMMARY\tmethods\t{methods}\tblocked\t{gaps.Count}\tblocked by stand-in members (not Harmony)\t{pending.Count}\tblocked by Harmony only\t{harmonyOnly}",
        };
        foreach (var g in gaps)
            lines.Add($"BLOCKED\t{g.Method}\t{string.Join(" | ", g.Missing.Select(r => r.Key))}");
        var refs = gaps.SelectMany(g => g.Missing).GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var unblocked = 0;
        var rank = 0;
        while (pending.Count > 0)
        {
            var sole = pending.Where(s => s.Count == 1).SelectMany(s => s).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var touch = pending.SelectMany(s => s).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var pick = touch.Keys.OrderByDescending(k => sole.GetValueOrDefault(k)).ThenByDescending(k => touch[k]).ThenBy(k => k, StringComparer.Ordinal).First();
            foreach (var s in pending)
                s.Remove(pick);
            var done = pending.Count(s => s.Count == 0);
            pending.RemoveAll(s => s.Count == 0);
            unblocked += done;
            rank++;
            lines.Add($"GAP\t{rank}\tsole={sole.GetValueOrDefault(pick)}\ttouch={touch[pick]}\tunblockedCum={unblocked}\t{refs[pick].Assembly}\t{refs[pick].Key}");
        }
        foreach (var l in lines)
            _out.WriteLine(l);
        if (Environment.GetEnvironmentVariable("PERIAPSIS_GAPS_OUT") is { Length: > 0 } file)
            File.WriteAllLines(file, lines);
        Assert.True(methods > 0);
    }

    /// <summary>
    /// Plan 1634: the two blind spots of plan 1633. A call into a core-library type made on a stand-in value (B9PartSwitch enumerates a part module's
    /// event list as a <c>List</c>) is a base-type reference, and a member's static flag is part of the reference.
    /// </summary>
    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Census_sees_base_type_uses_and_the_static_flag()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var b9 = Directory.GetFiles(gameData, "B9PartSwitch.dll", SearchOption.AllDirectories).Single();
        var refs = NativeLoadCensus.StandInReferences(b9, out _, out _, out _);
        foreach (var r in refs.Where(r => r.BaseOf is not null))
            _out.WriteLine(r.Key);
        Assert.Contains(refs, r => r.Key == "Assembly-CSharp!BaseEventList : base System.Collections.Generic.List`1");
        Assert.Contains(refs, r => r.Member == "get_RootPart" && r.Type == "EditorLogic" && r.Static == true);
    }

    /// <summary>
    /// Plan 1887: the stand-in members that Kopernicus' own methods are blocked by, per method (<see cref="NativeLoadCensus.MethodGaps"/>). One row per
    /// blocked method and missing member; the rows go to <c>PERIAPSIS_BODY_GAPS_OUT</c> when set, and to the test output. Harmony members are left out.
    /// </summary>
    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Kopernicus_body_path_gaps_per_method()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var dll = Directory.GetFiles(gameData, "Kopernicus.dll", SearchOption.AllDirectories).Single();
        var gaps = NativeLoadCensus.MethodGaps(dll, out var methods);
        var lines = new List<string> { $"SUMMARY\tmethods\t{methods}\tblocked\t{gaps.Count(g => g.Missing.Any(r => r.Assembly != "0Harmony"))}" };
        foreach (var g in gaps)
            foreach (var r in g.Missing.Where(r => r.Assembly != "0Harmony"))
                lines.Add($"BODYGAP\t{g.Method}\t{r.Key}");
        foreach (var l in lines)
            _out.WriteLine(l);
        if (Environment.GetEnvironmentVariable("PERIAPSIS_BODY_GAPS_OUT") is { Length: > 0 } file)
            File.WriteAllLines(file, lines);
        Assert.True(methods > 0);
    }
}
