// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Concurrent;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 392: stock craft stage in the original order (highest istg first, stage 0 last), in the editor and in flight.</summary>
[Trait("Tier", "Install")]
public sealed class StagingOrder392Tests
{
    private readonly ITestOutputHelper _out;
    public StagingOrder392Tests(ITestOutputHelper o) => _out = o;

    private static IEnumerable<string> StockCraft(string root)
    {
        foreach (var f in new[] { "VAB", "SPH" })
        {
            var d = Path.Combine(root, "Ships", f);
            if (Directory.Exists(d))
                foreach (var p in Directory.EnumerateFiles(d, "*.craft").OrderBy(x => x, StringComparer.Ordinal)) yield return p;
        }
    }

    /// <summary>What one craft contributes to the totals (plan 759: the crafts are independent, so they are checked in parallel and added up after).</summary>
    private sealed class CraftResult
    {
        public readonly List<string> Bad = new();
        public int Legacy, Checked, WithStages, EngineAtTop, ClampAtTop, ClampCrafts, NoEngineTop;
    }

    private static CraftResult Check(string root, PartCatalogue catalogue, string file)
    {
        var r = new CraftResult();
        var parsed = ConfigParser.ParseFile(file);
        var doc = CraftDocument.Parse(parsed.File!);
        var name = Path.GetFileName(file);

        // Editor: top row of GetStages is the highest stage and holds the same parts as istg == max.
        var load = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);
        // Plan 663: a craft that names parts this install lacks (M2X/M3X) loads without them now; still not chased here.
        var draft = load is EditorAssemblyDraftCraftLoader.LoadResult.Success whole ? whole.Draft : null;
        if (draft is null) { r.Legacy++; return r; } // old-format craft (M2X/M3X): not chased, plan 392 scope
        var rows = draft.GetStages();
        if (rows.Count == 0) return r;
        r.WithStages++;
        var max = rows[0].Index;
        if (max != draft.StageCount - 1) r.Bad.Add($"{name}: editor top row is stage {max}, count {draft.StageCount}");
        var maxIstg = -1;
        foreach (var p in doc.Parts)
            if (int.TryParse(p.GetFirst("istg"), out var s) && s > maxIstg) maxIstg = s;
        var topParts = doc.Parts.Count(p => int.TryParse(p.GetFirst("istg"), out var s) && s == maxIstg);
        if (rows[0].Members.Count != topParts) r.Bad.Add($"{name}: editor top row has {rows[0].Members.Count} parts, istg max has {topParts}");

        // Flight: the first Space fires stage max.
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            Data = SharedElevation.Data(root),
            ElevationCatalog = SharedElevation.Get(root),
            CraftPath = file,
            RequestRunway = false,
            SpawnOnPad = true,
        });
        var s0 = result.Session;
        r.Checked++;
        if (s0.CurrentStage != maxIstg) { r.Bad.Add($"{name}: flight starts at stage {s0.CurrentStage}, file max {maxIstg}"); return r; }
        var hadClamp = s0.IsClampAttached;
        if (hadClamp) r.ClampCrafts++;
        var before = s0.EngineReadouts().Count(e => e.Activated);
        s0.SetControls(s0.CurrentControls with { StageRequested = true });
        s0.Step(0.02);
        var after = s0.EngineReadouts().Count(e => e.Activated);
        if (after > before) r.EngineAtTop++; else r.NoEngineTop++;
        if (hadClamp && !s0.IsClampAttached) r.ClampAtTop++;
        var clampOnTop = doc.Parts.Any(p => (p.GetFirst("part") ?? "").StartsWith("launchClamp", StringComparison.Ordinal) && int.TryParse(p.GetFirst("istg"), out var cs) && cs == maxIstg);
        if (hadClamp && clampOnTop && s0.IsClampAttached) r.Bad.Add($"{name}: clamps at the top stage still attached after the first Space");
        if (s0.CurrentStage != maxIstg - 1 && maxIstg > 0) r.Bad.Add($"{name}: stage after Space {s0.CurrentStage}");
        return r;
    }

    [InstallFact]
    public void Stock_craft_first_Space_fires_the_top_stage_in_flight_and_editor_lists_it_first()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var files = StockCraft(root).ToList();
        // Warm the shared elevation data once, then check the crafts four at a time.
        _ = SharedElevation.Data(root);
        _ = SharedElevation.Get(root);
        var results = new ConcurrentDictionary<string, CraftResult>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, file => results[file] = Check(root, catalogue, file));
        var bad = new List<string>();
        int legacy = 0, checkedCount = 0, withStages = 0, engineAtTop = 0, clampAtTop = 0, clampCrafts = 0, noEngineTop = 0;
        foreach (var file in files)
        {
            var r = results[file];
            bad.AddRange(r.Bad);
            legacy += r.Legacy; checkedCount += r.Checked; withStages += r.WithStages; engineAtTop += r.EngineAtTop;
            clampAtTop += r.ClampAtTop; clampCrafts += r.ClampCrafts; noEngineTop += r.NoEngineTop;
        }
        _out.WriteLine($"crafts {checkedCount}, with stages {withStages}; first Space lit an engine {engineAtTop}, no new engine {noEngineTop}; clamps {clampCrafts}, released at first Space {clampAtTop}; legacy skipped {legacy}");
        foreach (var b in bad) _out.WriteLine(b);
        Assert.Empty(bad);
    }
}
