// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Config;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 625: the config database reads what the fixed-path readers read on the stock install, and takes a mod's nodes in on the modded copy.</summary>
[Trait("Tier", "Install")]
public sealed class ConfigDatabase625Tests
{
    private readonly ITestOutputHelper _output;

    public ConfigDatabase625Tests(ITestOutputHelper output) => _output = output;

    private static string Normalised(string path) => path.Replace('\\', '/');

    private static void Dump(ConfigNode node, StringBuilder sb, int depth)
    {
        var pad = new string(' ', depth * 2);
        sb.Append(pad).Append(node.Name).Append('\n');
        foreach (var element in node.Children)
        {
            if (element is ConfigPair pair)
                sb.Append(pad).Append("  ").Append(pair.Key).Append(" = ").Append(pair.Value).Append('\n');
            else if (element is ConfigNode child)
                Dump(child, sb, depth + 1);
        }
    }

    private static string DumpText(ConfigNode node)
    {
        var sb = new StringBuilder();
        Dump(node, sb, 0);
        return sb.ToString();
    }

    private static void CollectParts(IEnumerable<ConfigNode> nodes, List<PartDefinition> list, List<string?> directories, string? directory)
    {
        foreach (var n in nodes)
        {
            if (PartDefinition.TryParse(n, out var def) && def is not null)
            {
                list.Add(def);
                directories.Add(directory);
            }
            CollectParts(n.Nodes, list, directories, directory);
        }
    }

    /// <summary>Plan 2339: the original's config file order (a folder's files before its subfolders; names ordinal, ignoring case), as <c>ConfigDatabase.Build</c> sorts.</summary>
    private sealed class FolderFilesFirst : IComparer<string[]>
    {
        public static readonly FolderFilesFirst Instance = new();

        public int Compare(string[]? x, string[]? y)
        {
            for (var i = 0; i < x!.Length && i < y!.Length; i++)
            {
                var xFile = i == x.Length - 1;
                var yFile = i == y.Length - 1;
                if (xFile != yFile)
                    return xFile ? -1 : 1;
                var c = string.Compare(x[i], y[i], StringComparison.OrdinalIgnoreCase);
                if (c != 0)
                    return c;
            }
            return x.Length.CompareTo(y!.Length);
        }
    }

    /// <summary>The part reader as it was before the database: parse every file on its own, current trees then deprecated ones.</summary>
    private static (List<PartDefinition> Parts, List<PartDefinition> Deprecated, int Errors, List<string?> Directories) LegacyParts(string gameData)
    {
        var directories = new List<string?>();
        var parts = new List<PartDefinition>();
        var deprecated = new List<PartDefinition>();
        var errors = 0;
        bool Dep(string p) => Normalised(Path.GetRelativePath(gameData, p)).Split('/').Any(s => string.Equals(s, "zDeprecated", StringComparison.OrdinalIgnoreCase));
        // Plan 2339: in the database's file order (plan 2332 slice A: a folder's own files before its subfolders' files), not whole-path text order.
        var ordered = Directory.EnumerateFiles(gameData, "*.cfg", SearchOption.AllDirectories)
            .Select(p => (Path: p, Segments: Normalised(Path.GetRelativePath(gameData, p)).Split('/')))
            .OrderBy(p => p.Segments, FolderFilesFirst.Instance).Select(p => p.Path).ToList();
        foreach (var path in ordered.Where(p => !Dep(p)).Concat(ordered.Where(Dep)))
        {
            var result = ConfigParser.ParseFile(path);
            if (!result.Success || result.File is null)
            {
                errors++;
                continue;
            }
            var before = parts.Count;
            CollectParts(result.File.Nodes, parts, directories, Path.GetDirectoryName(Path.GetFullPath(path)));
            if (Dep(path))
                for (var i = before; i < parts.Count; i++)
                    deprecated.Add(parts[i]);
        }
        return (parts, deprecated, errors, directories);
    }

    [InstallFact]
    public void Stock_parts_equal_the_per_file_reader_down_to_the_node_text()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        var (legacy, legacyDeprecated, legacyErrors, directories) = LegacyParts(gameData);
        var legacyCatalogue = new PartCatalogue(legacy, legacyDeprecated);
        var (catalogue, errors) = PartCatalogue.FromDatabase(ConfigDatabase.ForInstall(root));

        Assert.Equal(legacyErrors, errors.Count);
        // The catalogue keeps the first definition per name; map the legacy directory by reference.
        var directoryOf = new Dictionary<PartDefinition, string?>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < legacy.Count; i++)
            directoryOf[legacy[i]] = directories[i];
        Assert.Equal(legacyCatalogue.Parts.Count, catalogue.Parts.Count);
        Assert.Equal(legacyCatalogue.ListedParts.Count, catalogue.ListedParts.Count);
        for (var i = 0; i < legacyCatalogue.Parts.Count; i++)
        {
            var a = legacyCatalogue.Parts[i];
            var b = catalogue.Parts[i];
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(directoryOf[a], b.ConfigDirectory);
            Assert.Equal(legacyCatalogue.IsDeprecated(a.Name), catalogue.IsDeprecated(b.Name));
            Assert.Equal(DumpText(a.SourceNode), DumpText(b.SourceNode));
        }
        _output.WriteLine($"stock parts: {catalogue.Parts.Count} ({catalogue.ListedParts.Count} listed), node text identical for all");
    }

    [InstallFact]
    public void Stock_resources_equal_the_per_file_reader()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        var densities = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(gameData, "*.cfg", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var result = ConfigParser.ParseFile(path);
            if (!result.Success || result.File is null)
                continue;
            foreach (var def in ResourceDefinitionConfig.FromTree(result.File))
                densities.TryAdd(def.Name, def.DensityKgPerUnit);
        }
        var database = ConfigDatabase.ForInstall(root);
        var fromDatabase = ResourceDefinitionConfig.DensitiesKgPerUnit(database);
        Assert.Equal(densities.Count, fromDatabase.Count);
        foreach (var (name, density) in densities)
            Assert.True(System.Math.Abs(density - fromDatabase[name]) < 1e-12, name);
        Assert.True(ResourceDefinitionConfig.UnitCosts(database).Count == densities.Count);
        _output.WriteLine($"stock resources: {densities.Count}");
    }

    [InstallFact]
    public void Stock_definition_catalogues_equal_the_single_file_readers()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        string Text(params string[] parts) => File.ReadAllText(Path.Combine(new[] { gameData }.Concat(parts).ToArray()));
        var database = ConfigDatabase.ForInstall(root);

        // Plan 629: the single-file catalogues now also read SquadExpansion/ (owner, 2026-10-24). The base file's entries come first, unchanged;
        // what the expansion adds is listed and counted.
        var additions = new List<string>();
        void Prefix<T>(string what, IReadOnlyList<T> old, IReadOnlyList<T> now, int expectedAdded, Func<T, string> label)
        {
            Assert.True(now.Count >= old.Count, what);
            for (var i = 0; i < old.Count; i++)
                Assert.Equal(label(old[i]), label(now[i]));
            Assert.Equal(expectedAdded, now.Count - old.Count);
            additions.Add($"{what}: {old.Count} + {now.Count - old.Count} = {now.Count} [{string.Join(", ", now.Skip(old.Count).Select(label))}]");
        }
        int ExpansionNodes(string nodeName) => database.Files.Where(f => f.Parsed && f.IsExpansion).SelectMany(f => f.File!.Nodes).Count(n => n.Name.Trim() == nodeName);

        var experimentsOld = Periapsis.Data.Science.ExperimentCatalogue.FromText(Text("Squad", "Resources", "ScienceDefs.cfg"));
        var experiments = Periapsis.Data.Science.ExperimentCatalogue.FromDatabase(database);
        Assert.Equal(18, experimentsOld.All.Count);
        Prefix("experiments", experimentsOld.All, experiments.All, ExpansionNodes("EXPERIMENT_DEFINITION"), e => e.Id + "|" + e.Title);
        Assert.Equal(experimentsOld.Problems, experiments.Problems.Take(experimentsOld.Problems.Count).ToList());
        Assert.Empty(experiments.Problems);

        var treeOld = Periapsis.Data.Science.TechTreeCatalogue.FromText(Text("Squad", "Resources", "TechTree.cfg"));
        var tree = Periapsis.Data.Science.TechTreeCatalogue.FromDatabase(database);
        Assert.Equal(63, tree.All.Count);
        Assert.Equal(81, tree.EdgeCount);
        Assert.Equal(treeOld.All.Select(n => n.Id + "|" + n.Cost + "|" + string.Join(",", n.Parents.Select(p => p.ParentId))), tree.All.Select(n => n.Id + "|" + n.Cost + "|" + string.Join(",", n.Parents.Select(p => p.ParentId))));
        Assert.Equal(treeOld.Problems, tree.Problems);

        var traitsOld = Periapsis.Data.Crew.TraitCatalogue.FromText(Text("Squad", "Experience", "Traits.cfg"));
        var traits = Periapsis.Data.Crew.TraitCatalogue.FromDatabase(database);
        // The expansion names Engineer and Scientist again: the second definition adds its effects to the first, no new trait.
        Prefix("traits", traitsOld.All, traits.All, 0, t => t.Name);
        Assert.Equal(2, ExpansionNodes("EXPERIENCE_TRAIT"));
        Assert.Equal(traitsOld.Find("Engineer")!.Effects.Count + 1, traits.Find("Engineer")!.Effects.Count);
        Assert.Equal(traitsOld.Find("Scientist")!.Effects.Count + 1, traits.Find("Scientist")!.Effects.Count);
        Assert.Equal(traitsOld.Find("Pilot")!.Effects.Count, traits.Find("Pilot")!.Effects.Count);

        var contractsOld = Periapsis.Data.Contracts.ContractsCatalogue.FromText(Text("Squad", "Contracts", "Contracts.cfg"), Text("Squad", "Agencies", "Agents.cfg"), Text("Squad", "Contracts", "constructionContractParts.cfg"));
        var contracts = Periapsis.Data.Contracts.ContractsCatalogue.FromDatabase(database);
        var expansionContractTypes = database.Files.Where(f => f.Parsed && f.IsExpansion).SelectMany(f => f.File!.Nodes).Where(n => n.Name.Trim() == "Contracts").SelectMany(n => n.Nodes).Count();
        _output.WriteLine($"expansion contract-type nodes: {expansionContractTypes}");
        Assert.True(contracts.Types.Count >= contractsOld.Types.Count);
        Assert.Equal(contractsOld.Types.Select(t => t.Name), contracts.Types.Take(contractsOld.Types.Count).Select(t => t.Name));
        additions.Add($"contract types: {contractsOld.Types.Count} + {contracts.Types.Count - contractsOld.Types.Count} [{string.Join(", ", contracts.Types.Skip(contractsOld.Types.Count).Select(t => t.Name))}]");
        foreach (var (key, value) in contractsOld.Settings)
            Assert.Equal(value, contracts.Settings[key]);
        Assert.Equal(contractsOld.Agents.Select(a => a.Name + "|" + a.Mentalities.Count), contracts.Agents.Take(contractsOld.Agents.Count).Select(a => a.Name + "|" + a.Mentalities.Count));
        Assert.Equal(contractsOld.ConstructionParts, contracts.ConstructionParts);
        Assert.Equal(contractsOld.Problems, contracts.Problems);

        var strategiesOld = Periapsis.Data.Strategies.StrategyCatalogue.FromText(Text("Squad", "Strategies", "Strategies.cfg"), Text("Squad", "Strategies", "Departments.cfg"));
        var strategies = Periapsis.Data.Strategies.StrategyCatalogue.FromDatabase(database);
        Assert.Equal(strategiesOld.Strategies.Select(s => s.Name + "|" + s.Department), strategies.Strategies.Select(s => s.Name + "|" + s.Department));
        Assert.Equal(strategiesOld.Departments.Select(d => d.Name), strategies.Departments.Select(d => d.Name));
        Assert.Equal(strategiesOld.Problems, strategies.Problems);

        var dictionaryText = Text("Squad", "Localization", "dictionary.cfg");
        var dictionaryOld = LocalizationDictionary.Load(dictionaryText);
        var dictionary = LocalizationDictionary.FromDatabase(database);
        Assert.Equal(dictionaryOld.Languages.OrderBy(l => l), dictionary.Languages.OrderBy(l => l));
        var root0 = ConfigParser.Parse(dictionaryText).File!.Nodes.First(n => n.Name == "Localization");
        var expansionKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in database.Files.Where(f => f.Parsed && f.IsExpansion))
            foreach (var loc in file.File!.Nodes.Where(n => n.Name == "Localization"))
                foreach (var language in loc.Nodes)
                    foreach (var pair in language.Pairs)
                        expansionKeys.Add(language.Name + "|" + pair.Key);
        var addedKeys = 0;
        foreach (var language in dictionaryOld.Languages)
        {
            Assert.True(dictionary.KeyCount(language) >= dictionaryOld.KeyCount(language));
            addedKeys += dictionary.KeyCount(language) - dictionaryOld.KeyCount(language);
        }
        var checkedKeys = 0;
        var overridden = 0;
        foreach (var language in root0.Nodes)
            foreach (var pair in language.Pairs)
            {
                if (expansionKeys.Contains(language.Name + "|" + pair.Key))
                    overridden++;
                else
                    Assert.Equal(dictionaryOld.Lookup(language.Name, pair.Key), dictionary.Lookup(language.Name, pair.Key));
                checkedKeys++;
            }
        additions.Add($"localization: {checkedKeys} base keys ({overridden} redefined by the expansion), {addedKeys} keys added, {expansionKeys.Count} expansion keys");
        foreach (var line in additions)
            _output.WriteLine("expansion adds " + line);

        _output.WriteLine($"stock: {experiments.All.Count} experiments, {tree.All.Count} tech nodes / {tree.EdgeCount} links, {traits.All.Count} traits, {contracts.Types.Count} contract types, {contracts.Agents.Count} agents, {contracts.ConstructionParts.Count} construction parts, {strategies.Strategies.Count} strategies, {strategies.Departments.Count} departments, {checkedKeys} localization keys");

        // Plan 629 task A (merged from Expansion_experiments_are_read_and_stay_inert_without_a_carrying_module): the expansion's experiments are read;
        // a part runs one only through a ModuleScienceExperiment that names it, everything else stays unoffered.
        var expansionParts = PartCatalogue.FromDatabase(database).Catalogue.Parts.ToList();
        var byPart = Periapsis.Data.Science.ScienceExperimentModules.BuildByPartName(expansionParts);
        var modules = byPart.Values.SelectMany(m => m).ToList();
        var carriers = Periapsis.Data.Science.ScienceExperimentModules.CarriersByExperiment(byPart);
        var unresolved = modules.Where(m => experiments.Find(m.ExperimentId) is null).Select(m => m.ExperimentId).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        var expansionIds = database.Files.Where(f => f.Parsed && f.IsExpansion).SelectMany(f => f.File!.Nodes)
            .Where(n => n.Name.Trim() == "EXPERIMENT_DEFINITION").Select(n => n.GetValues("id")[0].Trim()).ToList();
        var carried = expansionIds.Count(carriers.ContainsKey);
        _output.WriteLine($"{modules.Count} ModuleScienceExperiment modules over {byPart.Count} parts; experiments {experiments.All.Count}; expansion experiments {expansionIds.Count}, {carried} with a carrying part, {expansionIds.Count - carried} unoffered; module ids with no definition: [{string.Join(", ", unresolved)}]");
        // The robot-arm scanners and the EVA suits name one id the file does not define (the rock samples have ids of their own): that module is hidden, the part still loads.
        Assert.All(unresolved, id => Assert.True(id == "ROCScience", id));
        Assert.Equal(56, experiments.All.Count);
    }

    [InstallFact]
    public void Every_node_carries_its_source_file()
    {
        var root = KspCorpus.InstallRootRequired;
        var database = ConfigDatabase.ForInstall(root);
        var untagged = 0;
        foreach (var file in database.ParsedFiles)
            foreach (var node in file.File!.Nodes)
                if (node.SourceFile != file.RelativePath)
                    untagged++;
        Assert.Equal(0, untagged);
        var part = PartCatalogue.FromDatabase(database).Catalogue.Parts[0];
        Assert.EndsWith(".cfg", part.SourceNode.SourceFile, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', part.SourceNode.SourceFile!);
    }

    [InstallFact]
    public void Modded_copy_database_holds_the_mod_nodes_and_resources()
    {
        var real = KspCorpus.RealInstallRoot;
        if (real == null || !ModFolderReport.HasModFolders(Path.Combine(real, "GameData")))
            return;
        var database = ConfigDatabase.ForInstall(real);
        var byFolder = database.Files.GroupBy(f => f.RelativePath.Split('/')[0]).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var folder in byFolder)
        {
            var nodes = folder.Where(f => f.Parsed).SelectMany(f => f.File!.Nodes).ToList();
            var parts = nodes.Count(n => n.Name == "PART");
            var patches = nodes.Count(n => ConfigDatabase.IsPatchName(n.Name));
            _output.WriteLine($"{folder.Key}: {folder.Count()} cfg, {folder.Count(f => !f.Parsed)} failed, {nodes.Count} top-level nodes, {parts} PART, {patches} patch nodes");
        }
        _output.WriteLine($"database: {database.Files.Count} cfg files, {database.FailedFiles.Count()} failed, {database.PatchNodes.Count} patch nodes stored unapplied");
        foreach (var failed in database.FailedFiles.Take(10))
            _output.WriteLine("  failed: " + failed.RelativePath + ": " + failed.Error);

        // The mod's resource definitions are in the resource catalogue, tagged with the mod's folder.
        var crp = database.ParsedFiles.Where(f => f.RelativePath.StartsWith("CommunityResourcePack/", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => f.File!.Nodes).Where(n => n.Name == "RESOURCE_DEFINITION").ToList();
        if (byFolder.Any(g => string.Equals(g.Key, "CommunityResourcePack", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.NotEmpty(crp);
            Assert.All(crp, n => Assert.StartsWith("CommunityResourcePack/", n.SourceFile!, StringComparison.OrdinalIgnoreCase));
            var densities = ResourceDefinitionConfig.DensitiesKgPerUnit(database);
            foreach (var node in crp)
                Assert.True(densities.ContainsKey(node.GetValues("name")[0].Trim()), node.GetValues("name")[0]);
            _output.WriteLine($"CommunityResourcePack: {crp.Count} resource definitions, all in the catalogue ({densities.Count} resources in all)");
        }

        // Patch nodes are stored and counted, never applied: the part catalogue is the PART nodes as written.
        Assert.All(database.PatchNodes, p => Assert.True(ConfigDatabase.IsPatchName(p.Node.Name)));
        var (catalogue, errors) = PartCatalogue.FromDatabase(database);
        var modParts = catalogue.Parts.Where(p => p.SourceNode.SourceFile is { } s && !s.StartsWith("Squad/", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("SquadExpansion/", StringComparison.OrdinalIgnoreCase)).ToList();
        _output.WriteLine($"part catalogue: {catalogue.Parts.Count} parts, {modParts.Count} from mod folders, {errors.Count} files failed to parse");
        foreach (var group in modParts.GroupBy(p => p.SourceNode.SourceFile!.Split('/')[0]))
            _output.WriteLine($"  {group.Key}: {group.Count()} PART nodes in the catalogue");
        var experiments = Periapsis.Data.Science.ExperimentCatalogue.FromDatabase(database);
        var tree = Periapsis.Data.Science.TechTreeCatalogue.FromDatabase(database);
        _output.WriteLine($"definitions: {experiments.All.Count} experiments, {tree.All.Count} tech nodes");
    }

    [InstallFact]
    public void Boot_reads_the_database_once_and_reports_it()
    {
        var root = KspCorpus.InstallRootRequired;
        var data = BootstrapData.Fresh(root, parallel: false);
        Assert.NotNull(data.Configs);
        Assert.Same(ConfigDatabase.ForInstall(root), data.Configs);
        Assert.Contains(data.Parts.Infos, i => i.StartsWith("[Periapsis] Config database: ", StringComparison.Ordinal));
        Assert.NotNull(data.Localization.Value);
        Assert.NotNull(data.DefinitionsRead.Value?.TechTree);
    }
}
