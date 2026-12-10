// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// <see cref="ParachuteData"/> over the reference install (plan 050, Block 1).
/// </summary>
public class ParachuteDataTests
{
    private readonly ITestOutputHelper _out;
    public ParachuteDataTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void Empty_part_list_gives_no_entries()
    {
        var data = ParachuteData.Build(System.Array.Empty<PartDefinition>());
        Assert.Empty(data.Entries);
        Assert.Equal(0, data.TotalModuleParts);
    }

    /// <summary>
    /// The stock chutes read from one catalogue: every ModuleParachute part is parsed (plan 050), the large chute's values
    /// are pinned, the canopy thermal keys match the census table (plan 119 §1), and every chute's named canopy, cap,
    /// clip and transform exist in its model (plan 054). Merged from four tests that each read the same catalogue.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_resolves_every_stock_chute_its_thermal_keys_and_its_visual_spec()
    {
        var root = KspCorpus.InstallRootRequired;
        var partsPath = System.IO.Path.Combine(root, "GameData", "Squad", "Parts");
        if (!System.IO.Directory.Exists(partsPath)) { _out.WriteLine("no parts dir"); return; }

        var (catalogue, _) = InstallCache.PartCatalogueFrom(partsPath);
        var data = ParachuteData.Build(catalogue.Parts);

        // Denominator: every part carrying a ModuleParachute block at all, parsed or not.
        var withModule = catalogue.Parts.Count(p => p.SourceNode.Nodes.Any(n =>
            n.Name == ParachuteData.ModuleNodeName
            && n.GetValues("name") is { Count: > 0 } names
            && names[0] == ParachuteData.ModuleName));
        _out.WriteLine($"ModuleParachute: {data.Entries.Count} of {withModule} parts parsed "
            + $"({catalogue.Parts.Count} parts in catalogue)");
        foreach (var e in data.Entries)
            _out.WriteLine($"  {e.PartName}: p>={e.MinAirPressureToOpen} h<={e.DeployAltitude} "
                + $"semi={e.SemiDeploymentSpeed} full={e.DeploymentSpeed} cut<{e.AutoCutSpeed}");

        Assert.Equal(withModule, data.Entries.Count);
        var names = data.Entries.Select(e => e.PartName).ToHashSet();
        foreach (var n in new[] { "parachuteSingle", "parachuteLarge", "parachuteRadial", "radialDrogue", "parachuteDrogue" })
            Assert.Contains(n, names);

        var large = data.Entries.Single(e => e.PartName == "parachuteLarge");
        Assert.Equal(0.04, large.MinAirPressureToOpen, 9);
        Assert.Equal(1000, large.DeployAltitude, 9);
        Assert.Equal(0.5, large.SemiDeploymentSpeed, 9);
        Assert.Equal(0.12, large.DeploymentSpeed, 9);
        Assert.Equal(0.5, large.AutoCutSpeed, 9);

        // Plan 119 §1: the canopy thermal keys.
        foreach (var e in data.Entries)
            _out.WriteLine($"  {e.PartName}: max={e.CanopyMaxTempKelvin} machMult={e.MachHeatMultBase} massPerArea={e.CanopyThermalMassPerArea}");
        _out.WriteLine($"canopy keys read for {data.Entries.Count} chutes");

        var expected = new (string Part, double Max, double Mach, double Mass)[]
        {
            ("parachuteSingle", 650, 1.0, ParachuteData.DefaultCanopyThermalMassPerArea),
            ("parachuteLarge", 650, 1.0, ParachuteData.DefaultCanopyThermalMassPerArea),
            ("parachuteRadial", 650, 1.0, ParachuteData.DefaultCanopyThermalMassPerArea),
            ("radialDrogue", 1100, 0.5, 0.08),
            ("parachuteDrogue", 1600, 0.25, 0.09),
        };
        Assert.Equal(expected.Length, data.Entries.Count);
        foreach (var (part, max, mach, mass) in expected)
        {
            var e = data.Entries.Single(x => x.PartName == part);
            Assert.Equal(max, e.CanopyMaxTempKelvin, 9);
            Assert.Equal(mach, e.MachHeatMultBase, 9);
            Assert.Equal(mass, e.CanopyThermalMassPerArea, 9);
        }

        // Plan 054: every stock chute names a canopy, and each named clip and transform exists in its model.
        int visualWithModule = 0, resolved = 0;
        foreach (var part in catalogue.Parts)
        {
            if (!part.SourceNode.Nodes.Any(n => n.Name == ParachuteData.ModuleNodeName
                    && n.GetValues("name") is { Count: > 0 } moduleNames && moduleNames[0] == ParachuteData.ModuleName))
                continue;
            visualWithModule++;
            Assert.True(ParachuteData.TryParseVisual(part, out var spec), part.JoinKey);

            // The cfg whose part name matches sits beside its model.mu.
            var cfg = System.IO.Directory.GetFiles(partsPath, "*.cfg", System.IO.SearchOption.AllDirectories)
                .First(f => System.Text.RegularExpressions.Regex.IsMatch(System.IO.File.ReadAllText(f),
                    @"^\s*name\s*=\s*" + System.Text.RegularExpressions.Regex.Escape(part.Name) + @"\s*$",
                    System.Text.RegularExpressions.RegexOptions.Multiline));
            var dir = System.IO.Path.GetDirectoryName(cfg)!;
            var model = InstallCache.MuExtract(System.IO.Path.Combine(dir, "model.mu"));
            var nodeNames = new System.Collections.Generic.HashSet<string>();
            void Walk(Periapsis.Data.Model.ObjectNode n) { nodeNames.Add(n.Name); foreach (var c in n.Children) Walk(c); }
            Walk(model.RootObject!);
            var clips = model.Animations.SelectMany(a => a.Clips).Select(c => c.Name).ToHashSet();

            var ok = nodeNames.Contains(spec.CanopyName) && nodeNames.Contains(spec.CapName)
                && clips.Contains(spec.SemiDeployedAnimation) && clips.Contains(spec.FullyDeployedAnimation);
            _out.WriteLine($"  {part.JoinKey}: cap={spec.CapName} canopy={spec.CanopyName} semi={spec.SemiDeployedAnimation} "
                + $"full={spec.FullyDeployedAnimation} invert={spec.InvertCanopy} resolved={ok}");
            if (ok) resolved++;
        }
        _out.WriteLine($"visual spec resolved: {resolved} of {visualWithModule}");
        Assert.Equal(withModule, visualWithModule);
        Assert.Equal(visualWithModule, resolved);
    }
}
