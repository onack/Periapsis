// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 425 (commnet steps 01 and 02): the antenna census over every part of the install and the ground stations, with denominators (<c>docs/38-communication-network.md</c>).
/// Install-backed tests return early without an install (<see cref="KspCorpus"/>).
/// </summary>
public class CommNetData425Tests
{
    private readonly ITestOutputHelper _out;

    public CommNetData425Tests(ITestOutputHelper output) => _out = output;

    private const string Part = """
        PART
        {
            name = demo
            MODULE
            {
                name = ModuleDataTransmitter
                antennaType = RELAY
                packetInterval = 0.35
                packetSize = 2
                packetResourceCost = 18.0
                requiredResource = ElectricCharge
                DeployFxModules = 1
                antennaPower = 5000000
                antennaCombinable = True
                antennaCombinableExponent = 0.5
                packetFloor = 0.1
                packetCeiling = 5
                optimumRange = 1000
                surprise = 7
            }
            MODULE
            {
                name = ModuleDataTransmitter
                antennaType = INTERNAL
                packetInterval = 0.6
                packetSize = 2
                packetResourceCost = 12.0
                requiredResource = ElectricCharge
                antennaPower = 5000
            }
        }
        """;

    private static PartDefinition DemoPart() => PartCatalogue.FromText(Part).Parts.Single();

    [Fact]
    public void The_reader_keeps_stated_values_and_reports_absent_ones_as_null()
    {
        var modules = ScienceStorageModules.ReadTransmitters(DemoPart());
        Assert.Equal(2, modules.Count);
        var relay = modules[0];
        Assert.Equal("RELAY", relay.AntennaType);
        Assert.Equal(5_000_000, relay.AntennaPower);
        Assert.Equal(true, relay.Combinable);
        Assert.Equal(0.5, relay.CombinableExponent);
        Assert.Equal(0.1, relay.PacketFloor);
        Assert.Equal(5, relay.PacketCeiling);
        Assert.Equal(1, relay.DeployFxModule);
        var internalAntenna = modules[1];
        Assert.Null(internalAntenna.Combinable);
        Assert.Null(internalAntenna.CombinableExponent);
        Assert.Null(internalAntenna.PacketFloor);
        Assert.Null(internalAntenna.DeployFxModule);
        // A key the reader does not consume is reported.
        Assert.Equal(new[] { "surprise" }, ScienceStorageModules.UnreadTransmitterKeys(DemoPart()));
    }

    private static List<PartDefinition> InstallParts(string root)
    {
        var parts = new List<PartDefinition>();
        foreach (var dir in new[]
        {
            Path.Combine(root, "GameData", "Squad", "Parts"),
            Path.Combine(root, "GameData", "SquadExpansion", "MakingHistory", "Parts"),
            Path.Combine(root, "GameData", "SquadExpansion", "Serenity", "Parts"),
        })
        {
            if (Directory.Exists(dir))
                parts.AddRange(InstallCache.PartCatalogueFrom(dir).Item1.Parts);
        }
        return parts;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_antenna_census_with_denominators_and_zero_unconsumed_keys()
    {
        var root = KspCorpus.InstallRootRequired;
        var parts = InstallParts(root);
        var withTransmitter = parts.Select(p => (Part: p, Modules: ScienceStorageModules.ReadTransmitters(p))).Where(t => t.Modules.Count > 0).ToList();
        var modules = withTransmitter.SelectMany(t => t.Modules).ToList();
        var unread = parts.SelectMany(p => ScienceStorageModules.UnreadTransmitterKeys(p)).ToList();
        var types = modules.GroupBy(m => m.AntennaType).ToDictionary(g => g.Key, g => g.Count());
        var powers = modules.GroupBy(m => (m.AntennaType, m.AntennaPower)).OrderBy(g => g.Key.AntennaType).ThenBy(g => g.Key.AntennaPower)
            .Select(g => $"{g.Key.AntennaType} {g.Key.AntennaPower:0} x{g.Count()}");
        _out.WriteLine($"transmitter modules: {modules.Count} on {withTransmitter.Count} of {parts.Count} parts");
        _out.WriteLine("types: " + string.Join(", ", types.Select(t => t.Key + " " + t.Value)));
        _out.WriteLine("powers: " + string.Join("; ", powers));
        _out.WriteLine($"antennaCombinable stated on {modules.Count(m => m.Combinable is not null)} (true {modules.Count(m => m.Combinable == true)}, false {modules.Count(m => m.Combinable == false)}); "
            + $"exponent stated on {modules.Count(m => m.CombinableExponent is not null)} (values {string.Join(",", modules.Where(m => m.CombinableExponent is not null).Select(m => m.CombinableExponent).Distinct())})");
        _out.WriteLine($"packetFloor/Ceiling stated on {modules.Count(m => m.PacketFloor is not null)}/{modules.Count(m => m.PacketCeiling is not null)}; optimumRange > 0 on {modules.Count(m => m.OptimumRange > 0)}; deploy index on {modules.Count(m => m.DeployFxModule is not null)}");
        _out.WriteLine($"packets: sizes {string.Join(",", modules.Select(m => m.PacketSizeMits).Distinct().OrderBy(x => x))}; intervals {string.Join(",", modules.Select(m => m.PacketIntervalSeconds).Distinct().OrderBy(x => x))}; "
            + $"costs {string.Join(",", modules.Select(m => m.PacketResourceCost).Distinct().OrderBy(x => x))}");
        _out.WriteLine($"unconsumed keys: {unread.Count}");
        _out.WriteLine("parts with several transmitter modules: " + withTransmitter.Count(t => t.Modules.Count > 1));
        var internalParts = withTransmitter.Where(t => t.Modules.Any(m => m.AntennaType == "INTERNAL")).Select(t => t.Part.Name).ToHashSet();
        var commandParts = parts.Where(p => p.SourceNode.Nodes.Any(n => n.GetValues("name") is { Count: > 0 } v && v[0].Trim() == "ModuleCommand")).ToList();
        var commandWithInternal = commandParts.Count(p => internalParts.Contains(p.Name));
        var commandWithAnyTransmitter = commandParts.Count(p => withTransmitter.Any(t => t.Part.Name == p.Name));
        _out.WriteLine($"command parts (ModuleCommand): {commandParts.Count}; with an internal antenna {commandWithInternal}; with any transmitter {commandWithAnyTransmitter}");
        _out.WriteLine("command parts without any transmitter: " + string.Join(", ", commandParts.Where(p => withTransmitter.All(t => t.Part.Name != p.Name)).Select(p => p.Name)));
        _out.WriteLine("internal antennas on non-command parts: " + string.Join(", ", withTransmitter.Where(t => t.Modules.Any(m => m.AntennaType == "INTERNAL") && commandParts.All(c => c.Name != t.Part.Name)).Select(t => t.Part.Name)));
        // The census (Squad/Parts 358 + Making History + Serenity = 489 parts; the zDeprecated folder is not a part directory and holds 7 more blocks that the game never loads):
        // 42 transmitter modules on 42 parts, none with two; 31 internal, 6 relay, 5 direct.
        Assert.Equal(489, parts.Count);
        Assert.Equal(42, modules.Count);
        Assert.Equal(42, withTransmitter.Count);
        Assert.Equal(31, types["INTERNAL"]);
        Assert.Equal(6, types["RELAY"]);
        Assert.Equal(5, types["DIRECT"]);
        Assert.Equal(3, types.Count);
        Assert.DoesNotContain(withTransmitter, t => t.Modules.Count > 1);
        Assert.All(modules.Where(m => m.AntennaType == "INTERNAL"), m => { Assert.Equal(5000, m.AntennaPower); Assert.Null(m.Combinable); Assert.Null(m.CombinableExponent); });
        Assert.Equal(new double[] { 500_000, 500_000, 2_000_000_000, 15_000_000_000, 100_000_000_000 }, modules.Where(m => m.AntennaType == "DIRECT").Select(m => m.AntennaPower).OrderBy(x => x));
        Assert.Equal(new double[] { 5_000_000, 5_000_000, 2_000_000_000, 2_000_000_000, 15_000_000_000, 100_000_000_000 }.OrderBy(x => x), modules.Where(m => m.AntennaType == "RELAY").Select(m => m.AntennaPower).OrderBy(x => x));
        Assert.Equal(11, modules.Count(m => m.Combinable is not null));
        Assert.Equal(10, modules.Count(m => m.Combinable == true));
        Assert.Equal(1, modules.Count(m => m.Combinable == false));
        Assert.Equal(new double?[] { 1.0 }, modules.Where(m => m.CombinableExponent is not null).Select(m => m.CombinableExponent));
        Assert.Equal(31, modules.Count(m => m.PacketFloor is not null && m.PacketCeiling is not null));
        Assert.Equal(6, modules.Count(m => m.DeployFxModule is not null));
        Assert.All(modules, m => Assert.Equal("ElectricCharge", m.RequiredResource));
        Assert.Equal(new double[] { 12, 18, 20, 24 }, modules.Select(m => m.PacketResourceCost).Distinct().OrderBy(x => x));
        // Every command part has an antenna of its own (29 internal, 1 relay), so no part is given a minimal one.
        Assert.Equal(30, commandParts.Count);
        Assert.Equal(29, commandWithInternal);
        Assert.Equal(30, commandWithAnyTransmitter);
        Assert.Empty(unread);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_ground_stations_are_the_space_centre_and_five_remote_dishes()
    {
        var root = KspCorpus.InstallRootRequired;
        var data = Periapsis.Data.Scene.GroundStationCatalogue.ReadInstall(Path.GetDirectoryName(KspCorpus.KspDataDirectory!)!);
        if (data == null)
        {
            _out.WriteLine("no sharedassets9.assets");
            return;
        }
        foreach (var d in data.Dishes)
            _out.WriteLine($"dish: '{d.DisplayName}' body {d.BodyId} {d.Latitude} {d.Longitude} {d.Altitude} (object {d.GameObjectPathId})");
        _out.WriteLine($"home: '{data.Home?.DisplayName}' body {data.Home?.Record.BodyId} node height {data.Home?.NodeHeightMetres}");
        // docs/17 section 2.3 and 4.3: five objects named CommNetDish, each with a stored (latitude, longitude, altitude) and a name, all on the home body.
        Assert.Equal(5, data.Dishes.Count);
        Assert.All(data.Dishes, d => Assert.False(string.IsNullOrWhiteSpace(d.DisplayName)));
        Assert.Equal(5, data.Dishes.Select(d => d.DisplayName).Distinct().Count());
        Assert.Single(data.Dishes.Select(d => d.BodyId).Distinct());
        Assert.Equal(new[] { 9.45, -59.59, 5.36, 63.095, -11.95 }, data.Dishes.Select(d => d.Latitude));
        Assert.Equal(new[] { -172.11, -25.87, 108.55, -90.08, 33.74 }, data.Dishes.Select(d => d.Longitude));
        Assert.All(data.Dishes, d => Assert.Equal(0.0, d.Altitude));
        Assert.NotNull(data.Home);
        Assert.Equal(data.Dishes[0].BodyId, data.Home!.Record.BodyId);
        Assert.Equal(20.0, data.Home.NodeHeightMetres);
    }
}
