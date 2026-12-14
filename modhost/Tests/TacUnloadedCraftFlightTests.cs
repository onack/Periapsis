// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Periapsis.Data.Content;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2318: TAC Life Support on a crewed craft out of the load range. Two craft in one 100 km orbit: the crewed one (A) and an uncrewed one
/// (B) 90 degrees round it. The player flies B (A goes beyond the 2.5 km load range, to rails and then the unloaded stand-in), time passes, and
/// the player switches back to A. The mod's rates are read from its own <c>LifeSupport.cfg</c>. Install tier: needs the mod corpus
/// (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TacUnloadedCraftFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ThunderAerospace", "REPOSoftTech" };

    private static readonly string[] Mods = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };

    /// <summary>The craft of <c>TacLifeSupportFlightTests</c>: a pod on a small fuel tank and a liquid engine.</summary>
    private const string Craft = "ship = TAC Pod\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTankSmallFlat_200\n}\n"
        + "PART\n{\n\tpart = fuelTankSmallFlat_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n\tlink = liquidEngine_v2_300\n}\n"
        + "PART\n{\n\tpart = liquidEngine_v2_300\n\tpos = 0,-3.3,0\n\trot = 0,0,0,1\n\tattN = top,fuelTankSmallFlat_200_0|0|0\n}\n";

    /// <summary>The mod's switch that governs processing of unloaded vessels (its "Unloaded Vessel Processing" setting, by label).</summary>
    private const string UnloadedProcessingLabel = "Unloaded Vessel Processing";

    /// <summary>The field of that switch on the mod's settings pages (TAC's and BackgroundResources' both have it).</summary>
    private const string UnloadedProcessingField = "backgroundresources";

    /// <summary>
    /// Plan 2328: the game seconds of one step of the death test. The mod's death check is in game seconds since the supply last ran (the limit scaled by the
    /// rate index of 1,000x, 5), and a step of 30 s would need 1,200 calls to reach the oxygen limit.
    /// </summary>
    private const double DeathStepSeconds = 20_000;

    private readonly ITestOutputHelper _out;
    private NativeModuleProvider? _provider;

    public TacUnloadedCraftFlightTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        // The settings nodes are the game's own instances (process-wide): put every default back.
        _provider?.ResetSettings();
        ExternalModules.Provider = null;
    }

    private static double Setting(string key)
    {
        var path = Path.Combine(ModTier.RootRequired(Needs), "GameData", "ThunderAerospace", "TacLifeSupport", "LifeSupport.cfg");
        var m = Regex.Match(File.ReadAllText(path), @"^\s*" + key + @"\s*=\s*([0-9.E+\-]+)", RegexOptions.Multiline);
        Assert.True(m.Success, "setting " + key + " is in the mod's LifeSupport.cfg");
        return double.Parse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static double Amount(DemoFreePlaySession s, string pid, string resource) =>
        s.World.Vessels.First(v => v.Pid == pid).Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    private static int CrewOf(DemoFreePlaySession s, string pid) =>
        s.World.Vessels.First(v => v.Pid == pid).Crew is { } crew ? crew.Values.Sum(n => n.Count) : 0;

    private static int IndexOf(DemoFreePlaySession s, string pid) => s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == pid).i;

    private static string WriteCraft(string tag)
    {
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2318-" + tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craft, Craft);
        return craft;
    }

    /// <summary>The mod's provider with the flight's exceptions collected, set as the flight's modules. Its settings are set by the caller.</summary>
    private NativeModuleProvider Provide(List<string> exceptions)
    {
        var provider = CorpusCopy.Provider(Mods);
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        _provider = provider;
        ExternalModules.Provider = provider;
        return provider;
    }

    /// <summary>Sets the mod's "Unloaded Vessel Processing" switch (by its label on the mod's settings pages).</summary>
    private static void SetUnloadedProcessing(NativeModuleProvider provider, bool on)
    {
        var found = 0;
        foreach (var page in provider.SettingsPages())
            foreach (var f in page.Fields.Where(f => f.Label == UnloadedProcessingLabel || f.Id == UnloadedProcessingField))
            {
                found++;
                Assert.True(provider.SetSettingValue(page.Id, f.Id, on ? "True" : "False"));
            }
        Assert.True(found > 0, "the mod has an " + UnloadedProcessingLabel + " setting");
    }

    /// <summary>
    /// The crewed craft A (the primary, in a circular 100 km orbit, one crew member seated) and the uncrewed craft B 90 degrees round the orbit.
    /// Both get a Pid. B is the one the player flies after the switch.
    /// </summary>
    private (DemoFreePlaySession S, string A, string B) TwoInOrbit(string tag, List<string> exceptions, CrewMember? person = null)
    {
        var provider = Provide(exceptions);
        SetUnloadedProcessing(provider, on: true);
        var root = ModTier.RootRequired(Needs);
        var craft = WriteCraft(tag);
        var data = InstallData.Read(root);
        var parts = data.Parts.OrThrow().Value ?? throw new InvalidOperationException("the install has a part catalogue");
        var densities = data.Densities.OrThrow().Value ?? throw new InvalidOperationException("the install has resource densities");
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Assert.True(s.TrySpawnSingleCraftOrbital(craft, parts, densities), "craft A is put in orbit");
        // Plan 2331: a test that needs its own person gives the roster that one person alone (TAC's records are per name for the whole process).
        if (person is not null)
            s.World.SetRoster(new CrewRoster(new[] { person }));
        s.CrewPrimaryFromRoster();
        var a = s.World.Vessels[0].Pid;
        Assert.False(string.IsNullOrEmpty(a));
        Assert.Equal(1, CrewOf(s, a!));
        var bodyId = s.World.Vessels[0].Vessel.DominantBodyId;
        var b = s.TryAddOrbitalVessel(craft, parts, densities, bodyId, 100_000.0, 90.0);
        Assert.True(b > 0, "craft B is put in orbit");
        var bPid = s.World.Vessels[b].Pid;
        Assert.False(string.IsNullOrEmpty(bPid));
        return (s, a!, bPid!);
    }

    /// <summary>
    /// Steps the session <paramref name="seconds"/> of game time at <paramref name="warp"/>, in steps of <paramref name="step"/> seconds.
    /// </summary>
    private static void Pass(DemoFreePlaySession s, double seconds, double warp, double step = 1.0)
    {
        var n = (int)Math.Round(seconds / step);
        for (var i = 0; i < n; i++)
            s.Step(step, warp);
    }

    /// <summary>The mod's life support controller (its singleton, in the mod's assembly), read by reflection: the mod's types are not compiled against.</summary>
    private static object LifeSupportController() =>
        NativeModLoadContext.LiveAssembly("TacLifeSupport")!.GetType("Tac.LifeSupportController")!
            .GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;

    /// <summary>The mod's "hibernate" setting (what it does when a supply runs out: <c>Die</c> or <c>Hibernate</c>), read so the test can put it back.</summary>
    private static (object Settings, FieldInfo Field, object? Before) HibernateSetting()
    {
        var controller = LifeSupportController();
        var settings = controller.GetType().GetField("settings_sec1", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(controller)!;
        var field = settings.GetType().GetField("hibernate")!;
        return (settings, field, field.GetValue(settings));
    }

    /// <summary>Sets one of a vessel's tanks to empty (the sim's tank of that resource on the vessel at <paramref name="index"/>).</summary>
    private static void EmptyTank(DemoFreePlaySession s, int index, string resource)
    {
        var inv = s.World.Vessels[index].Inventory!;
        s.World.ReplaceInventory(index, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == resource ? t.WithAmount(0) : t).ToArray()));
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Crew_supplies_drop_at_the_mods_rates_while_the_craft_is_unloaded_and_the_sim_gets_the_reduced_amounts_back()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var (s, a, b) = TwoInOrbit("unloaded-on", exceptions);
        // Fly A for a while, then switch to B: A goes beyond the load range (to rails, then the unloaded stand-in).
        Pass(s, 5, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == b).i));
        Pass(s, 2, 1.0, 0.5);
        var food0 = Amount(s, a, "Food");
        var water0 = Amount(s, a, "Water");
        var oxygen0 = Amount(s, a, "Oxygen");
        const double seconds = 600;
        Pass(s, seconds, 1000.0);
        // Switch back to A and read its tanks in the sim.
        // Read at the switch, before any loaded step (a loaded step of 0.5 s would add one half-second of use).
        Assert.Null(s.SwitchControlTo(s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == a).i));
        var food = food0 - Amount(s, a, "Food");
        var water = water0 - Amount(s, a, "Water");
        var oxygen = oxygen0 - Amount(s, a, "Oxygen");
        var expectedFood = seconds * Setting("FoodConsumptionRate");
        var expectedWater = seconds * Setting("WaterConsumptionRate");
        var expectedOxygen = seconds * Setting("OxygenConsumptionRate");
        _out.WriteLine($"unloaded {seconds:F0} s at 1000x: food {food:G6} (expected {expectedFood:G6}), water {water:G6} ({expectedWater:G6}), oxygen {oxygen:G6} ({expectedOxygen:G6})");
        Assert.Equal(1, CrewOf(s, a));
        Assert.True(Math.Abs(food - expectedFood) <= 0.10 * expectedFood, "food within 10 %");
        Assert.True(Math.Abs(water - expectedWater) <= 0.10 * expectedWater, "water within 10 %");
        Assert.True(Math.Abs(oxygen - expectedOxygen) <= 0.10 * expectedOxygen, "oxygen within 10 %");
        Assert.Empty(exceptions);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void With_the_unloaded_processing_setting_off_an_unloaded_craft_keeps_its_supplies()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var provider = Provide(exceptions);
        SetUnloadedProcessing(provider, on: false);
        var root = ModTier.RootRequired(Needs);
        var craft = WriteCraft("unloaded-off");
        var data = InstallData.Read(root);
        var parts = data.Parts.OrThrow().Value ?? throw new InvalidOperationException("the install has a part catalogue");
        var densities = data.Densities.OrThrow().Value ?? throw new InvalidOperationException("the install has resource densities");
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Assert.True(s.TrySpawnSingleCraftOrbital(craft, parts, densities));
        s.CrewPrimaryFromRoster();
        var a = s.World.Vessels[0].Pid!;
        var bodyId = s.World.Vessels[0].Vessel.DominantBodyId;
        var b = s.TryAddOrbitalVessel(craft, parts, densities, bodyId, 100_000.0, 90.0);
        var bPid = s.World.Vessels[b].Pid!;
        Pass(s, 5, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == bPid).i));
        Pass(s, 2, 1.0, 0.5);
        var food0 = Amount(s, a, "Food");
        var water0 = Amount(s, a, "Water");
        var oxygen0 = Amount(s, a, "Oxygen");
        Pass(s, 600, 1000.0);
        Assert.Null(s.SwitchControlTo(s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == a).i));
        var food = food0 - Amount(s, a, "Food");
        var water = water0 - Amount(s, a, "Water");
        var oxygen = oxygen0 - Amount(s, a, "Oxygen");
        _out.WriteLine($"processing off, 600 s at 1000x: food {food:G6}, water {water:G6}, oxygen {oxygen:G6}");
        Assert.True(Math.Abs(food) <= 1e-6, "no food used while the craft is unloaded");
        Assert.True(Math.Abs(water) <= 1e-6, "no water used while the craft is unloaded");
        Assert.True(Math.Abs(oxygen) <= 1e-6, "no oxygen used while the craft is unloaded");
        Assert.Equal(1, CrewOf(s, a));
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2322: the player goes to the tracking station while the craft A is unloaded, passes time there at 1,000x (the session's clock step outside the
    /// flight, with the provider in the station's scene), and goes back to the flight. A's supplies dropped at the mod's rates and the sim holds the
    /// reduced amounts.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Crew_supplies_drop_at_the_mods_rates_while_the_player_is_in_the_tracking_station_and_the_sim_gets_the_reduced_amounts_back()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var (s, a, b) = TwoInOrbit("station", exceptions);
        // Fly B, so A goes beyond the load range (rails, then the unloaded stand-in), then the player goes to the tracking station.
        Pass(s, 5, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == b).i));
        Pass(s, 2, 1.0, 0.5);
        _provider!.EnterScene(ExternalScene.TrackingStation);
        var food0 = Amount(s, a, "Food");
        var water0 = Amount(s, a, "Water");
        var oxygen0 = Amount(s, a, "Oxygen");
        const double seconds = 600;
        s.ClockStepOutsideFlight = true;
        try
        {
            Pass(s, seconds, 1000.0);
        }
        finally
        {
            s.ClockStepOutsideFlight = false;
        }
        // Back to the flight (one short flight step enters the flight scene), then A's tanks are read at the switch.
        Pass(s, 1, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == a).i));
        var food = food0 - Amount(s, a, "Food");
        var water = water0 - Amount(s, a, "Water");
        var oxygen = oxygen0 - Amount(s, a, "Oxygen");
        var expectedFood = seconds * Setting("FoodConsumptionRate");
        var expectedWater = seconds * Setting("WaterConsumptionRate");
        var expectedOxygen = seconds * Setting("OxygenConsumptionRate");
        _out.WriteLine($"tracking station {seconds:F0} s at 1000x: food {food:G6} (expected {expectedFood:G6}), water {water:G6} ({expectedWater:G6}), oxygen {oxygen:G6} ({expectedOxygen:G6})");
        Assert.Equal(1, CrewOf(s, a));
        Assert.True(Math.Abs(food - expectedFood) <= 0.10 * expectedFood, "food within 10 %");
        Assert.True(Math.Abs(water - expectedWater) <= 0.10 * expectedWater, "water within 10 %");
        Assert.True(Math.Abs(oxygen - expectedOxygen) <= 0.10 * expectedOxygen, "oxygen within 10 %");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2323: the craft the player was flying (A, loaded, the primary) when the player goes to the tracking station. Its supplies use the mod's rates
    /// on the game clock while the station passes time, as an unloaded craft's do (plan 2322), and the sim holds the reduced amounts on the return.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Crew_supplies_drop_at_the_mods_rates_while_the_loaded_craft_is_left_for_the_tracking_station()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (provider, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("station-loaded");
        var a = s.World.Vessels[0].Pid!;
        Pass(s, 2, 1.0, 0.5);
        var food0 = Amount(s, a, "Food");
        var water0 = Amount(s, a, "Water");
        var oxygen0 = Amount(s, a, "Oxygen");
        provider.EnterScene(ExternalScene.TrackingStation);
        const double seconds = 600;
        s.ClockStepOutsideFlight = true;
        try
        {
            Pass(s, seconds, 1000.0);
        }
        finally
        {
            s.ClockStepOutsideFlight = false;
        }
        // Back to the flight: one short flight step enters the flight scene, then A's tanks are read.
        Pass(s, 1, 1.0, 0.5);
        var food = food0 - Amount(s, a, "Food");
        var water = water0 - Amount(s, a, "Water");
        var oxygen = oxygen0 - Amount(s, a, "Oxygen");
        var expectedFood = seconds * Setting("FoodConsumptionRate");
        var expectedWater = seconds * Setting("WaterConsumptionRate");
        var expectedOxygen = seconds * Setting("OxygenConsumptionRate");
        _out.WriteLine($"loaded craft, tracking station {seconds:F0} s at 1000x: food {food:G6} (expected {expectedFood:G6}), water {water:G6} ({expectedWater:G6}), oxygen {oxygen:G6} ({expectedOxygen:G6})");
        Assert.Equal(1, CrewOf(s, a));
        Assert.True(Math.Abs(food - expectedFood) <= 0.10 * expectedFood, "food within 10 %");
        Assert.True(Math.Abs(water - expectedWater) <= 0.10 * expectedWater, "water within 10 %");
        Assert.True(Math.Abs(oxygen - expectedOxygen) <= 0.10 * expectedOxygen, "oxygen within 10 %");
        Assert.Empty(exceptions);
    }

    /// <summary>The roster's record of a person as the sim holds it now: their role and their save type (the mod's hibernate changes one of them).</summary>
    private (CrewRole? Role, string? SaveType) PersonRecord(DemoFreePlaySession s, string name)
    {
        var member = s.World.Roster.Find(name);
        return (member?.Role, member?.SaveType);
    }

    /// <summary>The type the mods hold for a person ("Crew" or "Tourist"), from the provider's record of them.</summary>
    private string? MindTypeOf(string name) => _provider!.CrewTypeOf(name);

    /// <summary>Sets the sim tank of a resource on the vessel at <paramref name="index"/> to its maximum (the supplies return).</summary>
    private static void RefillTank(DemoFreePlaySession s, int index, string resource)
    {
        var inv = s.World.Vessels[index].Inventory!;
        s.World.ReplaceInventory(index, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == resource ? t.WithAmount(t.MaxAmount) : t).ToArray()));
    }

    /// <summary>
    /// Sets a resource of every flight part of the craft <paramref name="vesselKey"/> (the loaded stand-in parts, the ones the mod reads) to <paramref name="amount"/>
    /// of its maximum: 0 empties it, 1 fills it. The sim's own tank is not what the mod reads for a loaded craft.
    /// </summary>
    private void SetStandInResource(string vesselKey, string resource, bool full)
    {
        foreach (var (vessel, _, part) in _provider!.FlightPartsOfVessels())
            if (vessel == vesselKey && part.Resources[resource] is { } res)
                res.amount = full ? res.maxAmount : 0;
    }

    /// <summary>
    /// Plan 2331: a crewed craft A beyond the load range with no oxygen, the mod's setting at "Hibernate": the person becomes a Tourist (the roster's record) and,
    /// when the oxygen comes back, is their own type again. The person is a name only this test uses, so the mod's records for it start empty. The setting is put
    /// back in <c>finally</c>.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_crewed_craft_beyond_the_load_range_with_no_oxygen_hibernates_the_person_and_returns_them_when_oxygen_returns()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var person = new CrewMember("Hibernate Unloaded " + Guid.NewGuid().ToString("N")[..8], CrewRole.Engineer, CrewStatus.Available);
        var (s, a, b) = TwoInOrbit("hib-unloaded", exceptions, person);
        EmptyTank(s, 0, "Oxygen");
        Pass(s, 5, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(IndexOf(s, b)));
        Pass(s, 2, 1.0, 0.5);

        var (settings, hibernate, before) = HibernateSetting();
        hibernate.SetValue(settings, "Hibernate");
        try
        {
            var steps = 0;
            while (MindTypeOf(person.Name) != "Tourist" && steps < 4000)
            {
                s.Step(30.0, 1000.0);
                steps++;
            }
            _out.WriteLine($"unloaded craft, hibernate: after {steps} steps of 30 s the record is {PersonRecord(s, person.Name)}, aboard A {CrewOf(s, a)}");
            Assert.Equal("Tourist", MindTypeOf(person.Name));
            Assert.Equal("Tourist", PersonRecord(s, person.Name).SaveType); // Plan 2333: the roster shows the current type

            RefillTank(s, IndexOf(s, a), "Oxygen"); // Plan 2333: A is not the controlled vessel here (B is at index 0)
            // The mods see a refilled unloaded craft when it is loaded again (the mirror of a loaded craft reads its tanks each step).
            Assert.Null(s.SwitchControlTo(IndexOf(s, a)));
            steps = 0;
            while (MindTypeOf(person.Name) != "Crew" && steps < 4000)
            {
                s.Step(30.0, 1000.0);
                steps++;
            }
            _out.WriteLine($"unloaded craft, oxygen back: after {steps} steps of 30 s the record is {PersonRecord(s, person.Name)}");
            Assert.Equal("Crew", MindTypeOf(person.Name));
            Assert.Equal("Crew", PersonRecord(s, person.Name).SaveType); // Plan 2333: back to their own type in the roster
        }
        finally
        {
            hibernate.SetValue(settings, before);
        }
        Assert.Equal(1, CrewOf(s, a));
        Assert.Empty(exceptions);
    }

    /// <summary>The oxygen the provider's stand-in of craft <paramref name="pid"/> holds in its proto parts: what the mods read and write (0 when none).</summary>
    private double SnapshotOxygen(string pid)
    {
        var vessel = _provider!.World!.ExistingVessel(pid);
        return vessel?.protoVessel?.protoPartSnapshots.Sum(p => p.resources.Where(r => r.resourceName == "Oxygen").Sum(r => r.amount)) ?? 0.0;
    }

    /// <summary>
    /// Plan 2333: a refill of an unloaded craft's tank is in the craft's proto snapshot after the next step, which is what the mods read. The craft stays unloaded
    /// (A is out of the load range while B is flown). The mods' return of a hibernated person on the refill is a separate matter (known-bugs): it needs the craft loaded.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_refilled_unloaded_craft_has_the_refill_in_its_proto_snapshot_after_one_step()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var (s, a, b) = TwoInOrbit("unloaded-refill", exceptions);
        EmptyTank(s, 0, "Oxygen");
        Pass(s, 5, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(IndexOf(s, b)));
        Pass(s, 2, 1.0, 0.5);
        Assert.Equal(0.0, SnapshotOxygen(a), 6);

        RefillTank(s, IndexOf(s, a), "Oxygen"); // A is not the controlled vessel here (B is at index 0)
        var max = s.World.Vessels[IndexOf(s, a)].Inventory!.Tanks.Where(t => t.Definition.Name == "Oxygen").Sum(t => t.MaxAmount);
        Assert.True(max > 0, "the craft has an oxygen tank to refill");
        s.Step(30.0, 1000.0);
        _out.WriteLine($"refilled while unloaded: tank max {max:G6}, snapshot oxygen after one step {SnapshotOxygen(a):G6}");
        Assert.True(SnapshotOxygen(a) > 0.99 * max, "the refill is in the snapshot the mods read");
        Assert.Equal(1, CrewOf(s, a));
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2331: the loaded craft (A is the primary, in range) with no oxygen: the oxygen is emptied in the sim's tank and in its stand-in parts (the parts the mod
    /// reads), the setting at "Hibernate". The person becomes a Tourist and returns to their own type once the oxygen is back in both. Restored in <c>finally</c>.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_crewed_loaded_craft_with_no_oxygen_hibernates_the_person_and_returns_them_when_oxygen_returns()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var person = new CrewMember("Hibernate Loaded " + Guid.NewGuid().ToString("N")[..8], CrewRole.Engineer, CrewStatus.Available);
        var (s, a, _) = TwoInOrbit("hib-loaded", exceptions, person);
        EmptyTank(s, 0, "Oxygen");
        SetStandInResource(a, "Oxygen", full: false);
        Pass(s, 2, 1.0, 0.5);

        var (settings, hibernate, before) = HibernateSetting();
        hibernate.SetValue(settings, "Hibernate");
        try
        {
            var steps = 0;
            while (MindTypeOf(person.Name) != "Tourist" && steps < 4000)
            {
                SetStandInResource(a, "Oxygen", full: false);
                s.Step(30.0, 1000.0);
                steps++;
            }
            _out.WriteLine($"loaded craft, hibernate: after {steps} steps of 30 s the record is {PersonRecord(s, person.Name)}, aboard A {CrewOf(s, a)}");
            Assert.Equal("Tourist", MindTypeOf(person.Name));
            Assert.Equal("Tourist", PersonRecord(s, person.Name).SaveType); // Plan 2333: the roster shows the current type

            RefillTank(s, 0, "Oxygen");
            SetStandInResource(a, "Oxygen", full: true);
            steps = 0;
            while (MindTypeOf(person.Name) != "Crew" && steps < 4000)
            {
                s.Step(30.0, 1000.0);
                steps++;
            }
            _out.WriteLine($"loaded craft, oxygen back: after {steps} steps of 30 s the record is {PersonRecord(s, person.Name)}");
            Assert.Equal("Crew", MindTypeOf(person.Name));
        }
        finally
        {
            hibernate.SetValue(settings, before);
        }
        Assert.Equal(1, CrewOf(s, a));
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2324: a crewed craft A beyond the load range with its oxygen emptied, and the mod's setting for running out set to "Die" for the test (restored in
    /// <c>finally</c>). The mod kills the person once the time without oxygen passes its limit (<c>MaxTimeWithoutOxygen</c>, scaled by the warp rate index);
    /// the kill reaches the sim: the person is taken off craft A, and the craft stays.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_crewed_craft_beyond_the_load_range_that_runs_out_of_oxygen_loses_its_crew_when_the_mod_says_die()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var (s, a, b) = TwoInOrbit("unloaded-die", exceptions);
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == "Oxygen" ? t.WithAmount(0) : t).ToArray()));
        Pass(s, 5, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == b).i));
        Pass(s, 2, 1.0, 0.5);

        var settings = LifeSupportController().GetType().GetField("settings_sec1", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(LifeSupportController())!;
        var hibernate = settings.GetType().GetField("hibernate")!;
        var before = (string)hibernate.GetValue(settings)!;
        hibernate.SetValue(settings, "Die");
        try
        {
            // 30 s steps at 1,000x until the person is gone (the cap is far past the mod's limit at any warp rate index).
            var steps = 0;
            while (CrewOf(s, a) > 0 && steps < 6000)
            {
                s.Step(30.0, 1000.0);
                steps++;
            }
            _out.WriteLine($"crew of the unloaded craft at the end: {CrewOf(s, a)} after {steps} steps of 30 s");
            Assert.True(CrewOf(s, a) == 0, $"the person dies of oxygen deprivation and the sim takes them off the craft (after {steps} steps of 30 s)");
        }
        finally
        {
            hibernate.SetValue(settings, before);
        }
        Assert.True(s.World.Vessels.Any(v => v.Pid == a), "craft A stays in the sim");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2328: a death the mods make while the player sits in the tracking station reaches the sim at once, not at the next flight step (the station has
    /// no flight step). Craft A unloaded with its oxygen emptied, the setting at "Die", the station's clock steps only: the person is off craft A in the step
    /// that kills them.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_death_in_the_tracking_station_reaches_the_sim_at_once()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var exceptions = new List<string>();
        var (s, a, b) = TwoInOrbit("station-die", exceptions);
        EmptyTank(s, 0, "Oxygen");
        Pass(s, 5, 1.0, 0.5);
        Assert.Null(s.SwitchControlTo(IndexOf(s, b)));
        Pass(s, 2, 1.0, 0.5);
        _provider!.EnterScene(ExternalScene.TrackingStation);

        var (settings, hibernate, before) = HibernateSetting();
        hibernate.SetValue(settings, "Die");
        s.ClockStepOutsideFlight = true;
        try
        {
            var steps = 0;
            while (CrewOf(s, a) > 0 && steps < 400)
            {
                s.Step(DeathStepSeconds, 1000.0);
                steps++;
            }
            _out.WriteLine($"station: the crew of craft A is {CrewOf(s, a)} after {steps} clock steps of {DeathStepSeconds:F0} s, with no flight step");
            Assert.True(CrewOf(s, a) == 0, $"the death reaches the sim in the station's step that kills (after {steps} clock steps)");
        }
        finally
        {
            s.ClockStepOutsideFlight = false;
            hibernate.SetValue(settings, before);
        }
        Assert.True(s.World.Vessels.Any(v => v.Pid == a), "craft A stays in the sim");
        Assert.Empty(exceptions);
    }
}
