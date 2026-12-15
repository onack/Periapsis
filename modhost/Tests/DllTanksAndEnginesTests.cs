// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2361: the DLL tanks and engines (RealFuels' <c>ModuleFuelTanks</c> on the overhaul's booster) read by every reader that asked only the config
/// before: the cost (slice A), the facility mass limit and the contract observation (slice B). Install tier, realism set, native host.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class DllTanksAndEnginesTests
{
    private readonly ITestOutputHelper _out;

    public DllTanksAndEnginesTests(ITestOutputHelper output) => _out = output;

    private static string RssRootOrThrow() => RealFuelsFromDllTests.RssRoot()!;

    /// <summary>The booster craft of <c>ExternalEngineStateTests</c>: the pad session that brings the provider up.</summary>
    private const string PadCraft = "ship = F1 Booster\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = solidBooster_v2\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n";

    /// <summary>Runs <paramref name="use"/> with the realism set's native provider set and a pad session of the booster stepped, the provider restored after.</summary>
    private void WithRssPad(Action<string, DemoFreePlaySession> use)
    {
        var root = RssRootOrThrow();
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
            var dir = Path.Combine(CorpusCopy.RunRoot, "2361-pad-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "booster.craft");
            File.WriteAllText(craft, PadCraft);
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
            // The session creates the parts' modules on its first steps (the provider holds none before), as in the E1 pad flight.
            for (var i = 0; i < 5; i++)
                s.Step(0.02);
            use(root, s);
        }
        finally
        {
            ExternalModules.Provider = previousProvider;
        }
    }

    /// <summary>The draft of a craft of the corpus's VAB, loaded the way the editor loads a saved craft.</summary>
    private static EditorAssemblyDraft LoadVab(string root, string name, PartCatalogue catalogue) =>
        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(
            EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(File.ReadAllText(Path.Combine(root, "Ships", "VAB", name + ".craft"))), catalogue)).Draft;

    /// <summary>Every resource at one unit cost: the cost's resource value is then the units the tanks hold.</summary>
    private static IReadOnlyDictionary<string, double> UnitOfEachResource(IReadOnlyDictionary<string, double> unitCosts) =>
        unitCosts.Keys.ToDictionary(k => k, _ => 1.0, StringComparer.Ordinal);

    /// <summary>
    /// Jumping Flea's priced resources at unit cost 1 (every resource the install prices): the booster's 1,135.56 HTPB from its RealFuels tank
    /// (<c>solidBooster.sm.v2</c>, the stand-in's <c>ResourceMaxAmounts</c>) and the mk1 pod's carbon dioxide 515 (measured 2026-12-15).
    /// </summary>
    internal const double JumpingFleaUnits = 1700.56;

    /// <summary>The booster's HTPB alone (its RealFuels tank's stand-in, <c>ResourceMaxAmounts</c>): 1,135.56 units, 2,010 kg at <see cref="HtpbKgPerUnit"/>.</summary>
    internal const double JumpingFleaHtpbUnits = 1135.56;

    /// <summary>HTPB's density in the realism set (<c>CommonResources.cfg</c>, 0.00177 t/unit): the booster's tank is 2,010 kg.</summary>
    internal const double HtpbKgPerUnit = 1.77;

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Cost_counts_the_rf_tank()
    {
        WithRssPad((root, _) =>
        {
            var data = InstallDataCache.For(root);
            var catalogue = data.Parts.Value!;
            var draft = LoadVab(root, "Jumping Flea", catalogue);
            var lookup = new Func<string, PartDefinition?>(n => catalogue.TryGet(n, out var d) ? d : null);

            foreach (var e in draft.Entries)
            {
                var def = lookup(e.PartName);
                if (def is null)
                    continue;
                var held = EditorPartResources.Of(def, e.KeptModules);
                if (held.Count > 0)
                    _out.WriteLine($"  entry {e.PartName}: " + string.Join(", ", held.Select(r => $"{r.Name} {r.Amount:F2}/{r.MaxAmount:F2}")) + $" kept {e.KeptModules?.Count ?? 0}");
            }
            var units = CraftCostRules.OfDraft(draft, lookup, UnitOfEachResource(data.UnitCosts.Value!));
            _out.WriteLine($"Jumping Flea resource units at unit cost 1: {units.Resources:F2} (dry {units.Dry:F2})");
            Assert.InRange(units.Resources, JumpingFleaUnits * 0.99, JumpingFleaUnits * 1.01);

            // At the install's own price the booster's HTPB alone is worth its units times 1.8585 (the resource value includes it, the config cost (200) does not).
            var priced = CraftCostRules.OfDraft(draft, lookup, data.UnitCosts.Value!);
            var htpbPrice = data.UnitCosts.Value!["HTPB"];
            var htpbValue = JumpingFleaHtpbUnits * htpbPrice;
            _out.WriteLine($"Jumping Flea priced: resources {priced.Resources:F2} (HTPB {htpbValue:F2} at {htpbPrice}), dry {priced.Dry:F2}");
            Assert.True(priced.Resources >= htpbValue * 0.99, "the RealFuels tank's HTPB is in the resource value");
        });
    }

    /// <summary>Plan 2361 slice B: Jumping Flea's facility mass counts the RealFuels tank: 0 kg before (the config's resources only), 2,010 kg after (HTPB).</summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Facility_mass_counts_the_rf_tank()
    {
        WithRssPad((root, _) =>
        {
            var data = InstallDataCache.For(root);
            var catalogue = data.Parts.Value!;
            var draft = LoadVab(root, "Jumping Flea", catalogue);
            var lookup = new Func<string, PartDefinition?>(n => catalogue.TryGet(n, out var d) ? d : null);
            var densities = data.Densities.Value!;
            var dry = FacilityLimitRules.OfDraft(draft, lookup, new Dictionary<string, double>(StringComparer.Ordinal)).MassTonnes;
            var full = FacilityLimitRules.OfDraft(draft, lookup, densities).MassTonnes;
            var resourceKg = (full - dry) * 1000.0;
            _out.WriteLine($"Jumping Flea facility mass: dry {dry:F3} t, with resources {full:F3} t, resources {resourceKg:F1} kg");
            Assert.InRange(resourceKg, 2010.0 * 0.99, 2010.0 * 1.01);
        });
    }

    /// <summary>
    /// Plan 2363 (D): Jumping Flea's saved file is priced and weighed as its draft is. The file names <c>SolidFuel 140</c> on the booster (the stock
    /// authoring); the booster's tank is the RealFuels HTPB, so the file's resource is dropped and the saved cost is the draft's (1,700.56 units at unit cost 1).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Saved_craft_text_prices_and_weighs_the_rf_tank_as_the_draft_does()
    {
        WithRssPad((root, _) =>
        {
            var data = InstallDataCache.For(root);
            var catalogue = data.Parts.Value!;
            var text = File.ReadAllText(Path.Combine(root, "Ships", "VAB", "Jumping Flea.craft"));
            var draft = LoadVab(root, "Jumping Flea", catalogue);
            var lookup = new Func<string, PartDefinition?>(n => catalogue.TryGet(n, out var d) ? d : null);
            var modules = Periapsis.Data.Parts.ModuleSupport.For(catalogue);
            var units = UnitOfEachResource(data.UnitCosts.Value!);
            var densities = data.Densities.Value!;

            var draftUnits = CraftCostRules.OfDraft(draft, lookup, units).Resources;
            var textUnits = CraftCostRules.OfCraftText(text, lookup, units, modules).Resources;
            var draftMass = FacilityLimitRules.OfDraft(draft, lookup, densities).MassTonnes;
            var textMass = FacilityLimitRules.OfCraftText(text, lookup, densities, modules)!.Value.MassTonnes;
            _out.WriteLine($"Jumping Flea saved vs draft: units {textUnits:F2} vs {draftUnits:F2}, mass {textMass:F4} t vs {draftMass:F4} t");
            Assert.True(System.Math.Abs(textUnits - draftUnits) < 0.01, "the saved craft prices what the draft prices");
            Assert.True(System.Math.Abs(draftUnits - JumpingFleaUnits) < 0.01, "the draft's units are the measured 1,700.56");
            Assert.True(System.Math.Abs(textMass - draftMass) < 0.001, "the saved craft weighs what the draft weighs");
        });
    }

    /// <summary>Plan 2361 slice B: the contract editor's observation of Jumping Flea holds the RealFuels tank's HTPB (1,135.56 units).</summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Editor_observation_holds_the_rf_tank()
    {
        WithRssPad((root, session) =>
        {
            var catalogue = InstallDataCache.For(root).Parts.Value!;
            var draft = LoadVab(root, "Jumping Flea", catalogue);
            var observation = session.ContractObservationOfDraft(draft);
            Assert.NotNull(observation);
            var resources = observation!.Resources ?? new Dictionary<string, double>(StringComparer.Ordinal);
            var htpb = resources.TryGetValue("HTPB", out var units) ? units : 0.0;
            _out.WriteLine($"editor observation HTPB {htpb:F2}");
            Assert.InRange(htpb, JumpingFleaHtpbUnits * 0.99, JumpingFleaHtpbUnits * 1.01);
        });
    }

    /// <summary>Space Station Core's RealFuels tanks: 1,600 units before slice A (the config's), 126,807 live (plan 2361, measured 2026-12-14).</summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Cost_counts_the_rf_tanks_of_space_station_core()
    {
        WithRssPad((root, _) =>
        {
            var data = InstallDataCache.For(root);
            var catalogue = data.Parts.Value!;
            var draft = LoadVab(root, "Space Station Core", catalogue);
            var lookup = new Func<string, PartDefinition?>(n => catalogue.TryGet(n, out var d) ? d : null);
            var units = CraftCostRules.OfDraft(draft, lookup, UnitOfEachResource(data.UnitCosts.Value!));
            _out.WriteLine($"Space Station Core resource units at unit cost 1: {units.Resources:F2}");
            Assert.InRange(units.Resources, 126807 * 0.99, 126807 * 1.01);
        });
    }
}
