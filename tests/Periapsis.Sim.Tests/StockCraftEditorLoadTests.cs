// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 081: every stock craft in the install loads into the editor draft. Denominator is every
/// <c>Ships/VAB</c> and <c>Ships/SPH</c> craft file; the failures are printed with their first problem.
/// </summary>
[Trait("Tier", "Install")]
public sealed class StockCraftEditorLoadTests
{
    private readonly ITestOutputHelper _output;

    public StockCraftEditorLoadTests(ITestOutputHelper output) => _output = output;

    [InstallFact]
    public void Every_stock_craft_loads_into_the_editor()
    {
        var installRoot = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(installRoot, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);

        var files = new List<string>();
        foreach (var facility in new[] { "VAB", "SPH" })
        {
            var dir = Path.Combine(installRoot, "Ships", facility);
            if (Directory.Exists(dir))
                files.AddRange(Directory.EnumerateFiles(dir, "*.craft").OrderBy(f => f, StringComparer.Ordinal));
        }
        Assert.NotEmpty(files);

        // Part names defined anywhere in GameData, deprecated trees included (every *.cfg).
        var definedAnywhere = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cfg in Directory.EnumerateFiles(gameData, "*.cfg", SearchOption.AllDirectories))
        {
            var cfgParsed = ConfigParser.ParseFile(cfg);
            if (!cfgParsed.Success || cfgParsed.File is null)
                continue;
            foreach (var def in PartCatalogue.FromConfigFile(cfgParsed.File).Parts)
                definedAnywhere.Add(def.Name.Replace('.', '_'));
        }

        var failures = new List<string>();
        var excluded = new List<string>();
        var loaded = 0;
        var warningCount = 0;
        var warningKinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var parsed = ConfigParser.ParseFile(file);
            Assert.True(parsed.Success, file);
            var doc = CraftDocument.Parse(parsed.File!);
            var label = $"{Path.GetFileName(Path.GetDirectoryName(file))}/{Path.GetFileName(file)}";
            string? problem = null;
            try
            {
                switch (EditorAssemblyDraftCraftLoader.Load(doc, catalogue))
                {
                    // Plan 2286: a craft that names parts the install defines nowhere is refused, and the problems name them: still excluded here.
                    case EditorAssemblyDraftCraftLoader.LoadResult.Failure refusedOut
                        when refusedOut.Problems.Select(p => p.Replace("Missing part: ", "")).All(n => !definedAnywhere.Contains(n)):
                        excluded.Add(label);
                        break;
                    case EditorAssemblyDraftCraftLoader.LoadResult.Success ok when ok.Draft.Entries.Count == doc.Parts.Count:
                        loaded++;
                        warningCount += ok.Warnings.Count;
                        foreach (var w in ok.Warnings)
                        {
                            var colon = w.IndexOf("': ", StringComparison.Ordinal);
                            var kind = colon >= 0 ? w.Substring(colon + 3) : w;
                            kind = System.Text.RegularExpressions.Regex.Replace(kind, "'[^']*'", "'_'");
                            warningKinds[kind] = warningKinds.GetValueOrDefault(kind) + 1;
                        }
                        break;
                    case EditorAssemblyDraftCraftLoader.LoadResult.Success ok:
                        problem = $"loaded {ok.Draft.Entries.Count} of {doc.Parts.Count} parts";
                        break;
                    case EditorAssemblyDraftCraftLoader.LoadResult.Failure f:
                        var onlyAbsentParts = f.Problems.All(p =>
                            p.StartsWith("Missing part: ", StringComparison.Ordinal)
                            && !definedAnywhere.Contains(p.Substring("Missing part: ".Length)));
                        if (onlyAbsentParts)
                            excluded.Add(label);
                        else
                            problem = $"{f.Problems.Count} problems, first: {f.Problems[0]}";
                        break;
                    default:
                        problem = "unknown result";
                        break;
                }
            }
            catch (Exception ex)
            {
                problem = "threw " + ex.GetType().Name + ": " + ex.Message;
            }
            if (problem != null)
                failures.Add($"{label}: {problem}");
        }

        foreach (var f in failures)
            _output.WriteLine(f);
        foreach (var kv in warningKinds)
            _output.WriteLine($"warning x{kv.Value}: {kv.Key}");
        _output.WriteLine(
            $"{loaded} of {files.Count} stock craft load; {excluded.Count} excluded (parts defined nowhere in GameData); "
            + $"{failures.Count} failed; {warningCount} warnings");
        Assert.Empty(failures);
    }
}
