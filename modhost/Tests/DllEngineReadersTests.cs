// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2361 (C): the readers that ask "what engine does this part have" see a DLL engine the provider supplies (the overhaul's booster, its
/// <c>ModuleEnginesRF</c> from the fuel mod's DLL) as the stager does. The definition reader (<see cref="DemoEngineModule.TryParseDefinitionEngine"/>)
/// finds every engine <see cref="PartStagingEligibility.IsEngine"/> finds in the realism craft set, and the flight engine readout lists the booster.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class DllEngineReadersTests
{
    private readonly ITestOutputHelper _out;

    public DllEngineReadersTests(ITestOutputHelper output) => _out = output;

    /// <summary>The booster's part name and instance id (the craft's PART value).</summary>
    private const string BoosterPartId = "solidBooster_v2";

    /// <summary>The booster alone on the pad: the provider holds its engine module after the first steps.</summary>
    private const string BoosterCraft = "ship = F1 Booster\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = " + BoosterPartId + "\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n";

    /// <summary>A probe core on the booster and the booster in stage 0, so the first stage press lights it (as the flight engine test's burn craft).</summary>
    private const string BurnCraft = "ship = G Booster\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = probeCoreHex.v2_100\n\tpos = 0,0.5,0\n\trot = 0,0,0,1\n\tlink = " + BoosterPartId + "\n\tattN = bottom," + BoosterPartId + "_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = " + BoosterPartId + "\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,probeCoreHex.v2_100_0|0|0\n}\n";

    /// <summary>The cache's <c>Castor-30XL</c> maxThrust (kN) the overhaul sets on the booster at load.</summary>
    private const double CacheMaxThrustKn = 533.3418;

    /// <summary>Runs <paramref name="use"/> on a pad session of <paramref name="craftText"/> with the realism set's provider set (restored after).</summary>
    private static void WithProviderOnPad(string craftText, Action<NativeModuleProvider, DemoFreePlaySession> use)
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        NativeModuleProvider.ProtectHarnessInstall(root); // the mods' own writes go to the run's overlay, never into the corpus (plan 1920)
        var folders = NativeModuleProvider.OrderFolders(root, Directory.GetDirectories(Path.Combine(root, "GameData")).Select(d => Path.GetFileName(d)!)
            .Where(f => !f.Equals("Squad", StringComparison.OrdinalIgnoreCase) && !f.Equals("SquadExpansion", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray()).ToArray();
        using var mods = ModSelectionScope.Set(new ModSet(folders));
        var provider = new NativeModuleProvider(root, folders);
        var previousProvider = ExternalModules.Provider;
        try
        {
            ExternalModules.Provider = provider;
            var dir = Path.Combine(CorpusCopy.RunRoot, "rss-dllengine-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "engine.craft");
            File.WriteAllText(craft, craftText);
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
            // The session creates the parts' modules on its first steps (the provider holds none before), as in the E1 pad flight.
            for (var i = 0; i < 5; i++)
                s.Step(0.02);
            use(provider, s);
        }
        finally
        {
            ExternalModules.Provider = previousProvider;
        }
    }

    /// <summary>
    /// Plan 2361 (C): over the realism set's VAB crafts (not the RO/RN ones, whose parts are not installed), the definition reader finds an engine in
    /// exactly the entries the stager's <see cref="PartStagingEligibility.IsEngine"/> finds. Before the change the stock reader found none of the DLL engines.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Definition_engine_reader_finds_every_engine_the_stager_finds()
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        // Read before the provider's mod scope, which leaves out Squad: the craft files need its stock engines (liquidEngineMainsail_v2, ...).
        var catalogue = InstallDataCache.For(root).Parts.Value!;
        WithProviderOnPad(BoosterCraft, (_, _) =>
        {
            // The VAB and SPH crafts without the RO/RN parts (their parts are not installed): each part of the craft file is read by its part name.
            var crafts = new[] { "VAB", "SPH" }
                .SelectMany(dir => Directory.GetFiles(Path.Combine(root, "Ships", dir), "*.craft"))
                .Where(f => !Path.GetFileName(f).StartsWith("RO ", StringComparison.Ordinal) && !Path.GetFileName(f).StartsWith("RN ", StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToArray();
            var counts = new Dictionary<string, (int Stock, int Definition, int Stager)>(StringComparer.Ordinal);
            var loaded = 0;
            foreach (var file in crafts)
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var craft = Periapsis.Data.Craft.CraftDocument.Parse(File.ReadAllText(file));
                var missing = craft.Parts.Select(p => p.GetPartName()).Where(n => !catalogue.TryGet(n, out _)).Distinct(StringComparer.Ordinal).ToArray();
                if (missing.Length > 0)
                {
                    _out.WriteLine($"  {name}: not read, parts not in the catalogue: {string.Join(", ", missing)}");
                    continue;
                }
                loaded++;
                var stock = 0;
                var definition = 0;
                var stager = 0;
                foreach (var part in craft.Parts)
                {
                    if (!catalogue.TryGet(part.GetPartName(), out var def))
                        continue;
                    var stockEngine = DemoEngineModule.TryParseStockEngine(def, false, out var stockSpec) && stockSpec is not null && stockSpec.VacuumIspSeconds > 0;
                    var definitionEngine = DemoEngineModule.TryParseDefinitionEngine(def, false, out var spec) && spec is not null && spec.VacuumIspSeconds > 0;
                    var stagerEngine = PartStagingEligibility.IsEngine(def);
                    var modules = string.Join(",", def.SourceNode.Nodes.Where(n => n.Name == "MODULE").Select(n => n.GetValues("name").FirstOrDefault() ?? "?")
                        .Select(m => m + "=>" + Periapsis.Data.Parts.Modules.ModuleFamilies.Resolve(m)));
                    Assert.True(definitionEngine == stagerEngine, $"{name}: {part.GetPartName()} definition reader {definitionEngine}, stager {stagerEngine}; modules {modules}");
                    stock += stockEngine ? 1 : 0;
                    definition += definitionEngine ? 1 : 0;
                    stager += stagerEngine ? 1 : 0;
                }
                counts[name] = (stock, definition, stager);
                _out.WriteLine($"  {name}: engines stock {stock}, definition {definition}, stager {stager}");
            }
            _out.WriteLine($"crafts loaded {loaded} of {crafts.Length}");
            Assert.True(loaded > 0, "no VAB craft loaded");
            Assert.Equal(1, counts["Jumping Flea"].Definition);
            foreach (var (craftName, expected) in new[] { ("Ariane 5", 10), ("FAR Shuttle 'Montauk'", 23) })
                if (counts.TryGetValue(craftName, out var c))
                    Assert.Equal(expected, c.Definition);
        });
    }

    /// <summary>
    /// Plan 2361 (C): the flight engine readout lists the overhaul's booster once it is lit: one row, its engine at the rated thrust (533.3 kN). The stock
    /// reader found no engine in the booster's definition (before), so the readout had no row.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Engine_readout_lists_the_rf_booster()
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        var catalogue = InstallDataCache.For(root).Parts.Value!;
        var def = catalogue.ByName[BoosterPartId];
        var stockRows = DemoEngineModule.TryParseStockEngine(def, false, out var stockSpec) && stockSpec is not null && stockSpec.VacuumIspSeconds > 0 ? 1 : 0;
        WithProviderOnPad(BurnCraft, (_, s) =>
        {
            // The stage press lights the booster (the craft's only stage), at full throttle, then ten steps of burn.
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            s.Step(0.05);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            for (var i = 0; i < 10; i++)
                s.Step(0.05);
            var rows = s.EngineReadouts();
            _out.WriteLine($"engine readout rows: {rows.Count} (stock reader over the definition: {stockRows}); " +
                string.Join(", ", rows.Select(r => $"{r.PartName} activated {r.Activated} thrust {r.ThrustNewtons:0} N")));
            Assert.Single(rows);
            Assert.Equal(BoosterPartId, rows[0].PartName);
            Assert.True(DemoEngineModule.TryParseEngine(def, BoosterPartId, false, out var spec) && spec is not null, "the flight engine of the booster");
            var kN = spec!.MaxThrustNewtons / 1000.0;
            Assert.True(System.Math.Abs(kN / CacheMaxThrustKn - 1.0) < 0.001, $"max thrust {kN} kN, expected {CacheMaxThrustKn}");
        });
    }

    /// <summary>The Jumping Flea craft of the realism set, loaded as a draft against <paramref name="catalogue"/>.</summary>
    private static EditorAssemblyDraft JumpingFleaDraft(string root, PartCatalogue catalogue) =>
        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(
            EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(File.ReadAllText(Path.Combine(root, "Ships", "VAB", "Jumping Flea.craft"))), catalogue)).Draft;

    /// <summary>
    /// Plan 2361 (E): the saved craft stages the overhaul's booster (its <c>sqor</c> is its stage, not -1 as the writer gave a DLL engine before:
    /// the writer took it for an unstaged part, and the original's loader would leave it unstaged).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Writer_stages_the_rf_engine()
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        var catalogue = InstallDataCache.For(root).Parts.Value!;
        WithProviderOnPad(BoosterCraft, (_, _) =>
        {
            var draft = JumpingFleaDraft(root, catalogue);
            var written = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Jumping Flea");
            var booster = written.Parts.First(p => p.GetPartName().StartsWith("solidBooster", StringComparison.Ordinal));
            var sqor = booster.GetFirst("sqor");
            _out.WriteLine($"booster {booster.GetPartName()} sqor {sqor} istg {booster.GetFirst("istg")}");
            Assert.True(sqor is not null && int.Parse(sqor, System.Globalization.CultureInfo.InvariantCulture) >= 0, $"sqor {sqor}");
        });
    }

    /// <summary>
    /// Plan 2361 (E): a thrust limit set on the overhaul's booster is written into the saved craft and read back by the loader. Measured first: the
    /// writer had no engine module name for a DLL engine, so nothing was written (the loader reads stock names only).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Thrust_limit_of_the_rf_engine_round_trips_through_a_saved_craft()
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        var catalogue = InstallDataCache.For(root).Parts.Value!;
        WithProviderOnPad(BoosterCraft, (_, _) =>
        {
            var draft = JumpingFleaDraft(root, catalogue);
            var entry = draft.Entries.First(e => e.PartName.StartsWith("solidBooster", StringComparison.Ordinal));
            draft.UpdateLaunchSettings(entry.EntryId, s => s.WithThrustLimit(0.5));
            var written = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Jumping Flea");
            var booster = written.Parts.First(p => p.GetPartName().StartsWith("solidBooster", StringComparison.Ordinal));
            foreach (var module in booster.ChildNodes.Where(n => n.Name == "MODULE"))
                _out.WriteLine($"written module {module.GetValues("name").FirstOrDefault()} thrustPercentage {module.GetValues("thrustPercentage").FirstOrDefault()}");
            var reloaded = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(written, catalogue)).Draft;
            var back = reloaded.Entries.First(e => e.PartName.StartsWith("solidBooster", StringComparison.Ordinal)).LaunchSettings?.ThrustLimit;
            _out.WriteLine($"thrust limit read back: {back?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "none"}");
            Assert.Equal(0.5, back ?? -1.0, 6);
        });
    }

    /// <summary>
    /// Plan 2361 (F): the staging flags of a definition follow the provider. The flags read with no provider (the booster is not an engine) are
    /// read again once the provider is set, so a DLL engine is an engine for the stager whatever was asked first.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Staging_engine_flag_follows_a_provider_set_after_the_first_read()
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        var def = InstallDataCache.For(root).Parts.Value!.ByName[BoosterPartId];
        var previous = ExternalModules.Provider;
        try
        {
            ExternalModules.Provider = null;
            var withoutProvider = PartStagingEligibility.IsEngine(def);
            WithProviderOnPad(BoosterCraft, (_, _) =>
            {
                var withProvider = PartStagingEligibility.IsEngine(def);
                _out.WriteLine($"staging engine flag: no provider {withoutProvider}, provider set {withProvider}");
                Assert.False(withoutProvider);
                Assert.True(withProvider);
            });
        }
        finally
        {
            ExternalModules.Provider = previous;
        }
    }
}
