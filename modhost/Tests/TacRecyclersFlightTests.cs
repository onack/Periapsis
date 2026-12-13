// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2317: TAC's recyclers (the water purifier and the carbon extractor, both TacGenericConverter) in a crewless craft in orbit. A recycler turns
/// its inputs into its outputs at the config rates while it has ElectricCharge, and stops when the power is out.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TacRecyclersFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ThunderAerospace", "REPOSoftTech" };

    private static readonly string[] Mods = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };

    // The rates the recyclers' config files give (GameData/ThunderAerospace/TacLifeSupportRecyclers), per second.
    private const double PurifierWaterOut = 0.000011188078704;
    private const double PurifierWasteWaterIn = 0.000014247685185;
    private const double PurifierPower = 0.007123842592593;
    private const double ExtractorOxygenOut = 0.001713537562385;
    private const double ExtractorCarbonDioxideIn = 0.001703210064733;
    private const double ExtractorPower = 0.039783051310155;

    // Relative tolerance of a measured rate against the config rate (owner: within 10 % is a match).
    private const double RateTolerance = 0.10;

    public void Dispose() => ExternalModules.Provider = null;

    private static double Sum(DemoFreePlaySession s, string resource) =>
        s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    private static void AssertRate(string what, double measuredPerSecond, double configPerSecond)
    {
        var error = Math.Abs(measuredPerSecond - configPerSecond) / configPerSecond;
        Assert.True(error <= RateTolerance, $"{what}: measured {measuredPerSecond:G6}/s, config {configPerSecond:G6}/s, off by {error:P1}");
    }

    /// <summary>Spawns a crewless craft with one recycler on a pod, in orbit, with the given tank amounts set.</summary>
    private static (DemoFreePlaySession Session, string PartId) Spawn(string recycler, IReadOnlyDictionary<string, double> amounts)
    {
        var root = ModTier.RootRequired(Needs);
        var dir = Path.Combine(CorpusCopy.RunRoot, "recycler-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "recycler.craft");
        File.WriteAllText(craft, "ship = Recycler\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + recycler + "_200\n}\n"
            + "PART\n{\n\tpart = " + recycler + "_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n}\n");
        var data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Assert.True(s.TrySpawnSingleCraftOrbital(craft, data.Parts.OrThrow().Value!, data.Densities.OrThrow().Value));
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t =>
            amounts.TryGetValue(t.Definition.Name, out var a) ? t.WithAmount(a) : t).ToArray()));
        var pid = s.World.Vessels[0].AssemblyParts!.First(a => a.PartName == recycler).PartInstanceId;
        return (s, pid);
    }

    private static void StartConverter(DemoFreePlaySession s, string pid)
    {
        var start = s.GetAvailableActions(0, pid).Where(a => a.ActionId.Contains("StartResourceConverter", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(start);
        Assert.Null(s.ExecuteAction(0, pid, start[0].ActionId));
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        var steps = (int)Math.Round(seconds / 0.5);
        for (var i = 0; i < steps; i++) s.Step(0.5, 1.0);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Water_purifier_turns_waste_water_into_water_at_the_config_rate()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        ExternalModules.Provider = CorpusCopy.Provider(Mods);
        var (s, pid) = Spawn("TacWaterPurifier", new Dictionary<string, double> { ["WasteWater"] = 100, ["Water"] = 0, ["ElectricCharge"] = 300 });
        StartConverter(s, pid);
        Run(s, 10); // settle the first ticks before the window

        const double window = 300;
        var water0 = Sum(s, "Water");
        var waste0 = Sum(s, "WasteWater");
        var power0 = Sum(s, "ElectricCharge");
        Run(s, window);

        AssertRate("purifier water out", (Sum(s, "Water") - water0) / window, PurifierWaterOut);
        AssertRate("purifier waste water in", (waste0 - Sum(s, "WasteWater")) / window, PurifierWasteWaterIn);
        AssertRate("purifier power", (power0 - Sum(s, "ElectricCharge")) / window, PurifierPower);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Carbon_extractor_turns_carbon_dioxide_into_oxygen_at_the_config_rate()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        ExternalModules.Provider = CorpusCopy.Provider(Mods);
        var (s, pid) = Spawn("TacCarbonExtractor", new Dictionary<string, double> { ["CarbonDioxide"] = 100, ["Oxygen"] = 0, ["ElectricCharge"] = 300 });
        StartConverter(s, pid);
        Run(s, 10);

        const double window = 300;
        var oxygen0 = Sum(s, "Oxygen");
        var co2_0 = Sum(s, "CarbonDioxide");
        var power0 = Sum(s, "ElectricCharge");
        Run(s, window);

        AssertRate("extractor oxygen out", (Sum(s, "Oxygen") - oxygen0) / window, ExtractorOxygenOut);
        AssertRate("extractor carbon dioxide in", (co2_0 - Sum(s, "CarbonDioxide")) / window, ExtractorCarbonDioxideIn);
        AssertRate("extractor power", (power0 - Sum(s, "ElectricCharge")) / window, ExtractorPower);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Recycler_stops_when_the_power_is_out()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        ExternalModules.Provider = CorpusCopy.Provider(Mods);
        var (s, pid) = Spawn("TacWaterPurifier", new Dictionary<string, double> { ["WasteWater"] = 100, ["Water"] = 0, ["ElectricCharge"] = 0 });
        StartConverter(s, pid);
        var water0 = Sum(s, "Water");
        var waste0 = Sum(s, "WasteWater");
        Run(s, 60);

        Assert.Equal(water0, Sum(s, "Water"), 12);
        Assert.Equal(waste0, Sum(s, "WasteWater"), 12);
    }
}
