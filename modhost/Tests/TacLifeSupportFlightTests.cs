// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Text.RegularExpressions;
using Periapsis.Data.Content;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2311 and plan 2314 integration: TAC Life Support (<c>GameData/ThunderAerospace</c>) in a flight of a lone <c>mk1pod.v2</c> with one seated crew
/// member, run from the mod's own DLLs. The craft is put in a circular 100 km orbit (<c>TrySpawnSingleCraftOrbital</c>), where it stays in one piece
/// and is on rails under warp. The expected figures are read from the mod's own <c>LifeSupport.cfg</c> (<c>TACLSGlobalSettings</c>), not typed in:
/// per-second use over 600 s (Food, Water, Oxygen), the power-out time under 1,000x warp and the death that follows it, and a save and resume that
/// keeps the mod's state and the tank amounts.
/// Install tier: skipped without a corpus that holds the mod (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TacLifeSupportFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ThunderAerospace", "REPOSoftTech" };

    private static readonly string[] Mods = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };

    /// <summary>
    /// A pod on a small fuel tank and a liquid engine (the stock parts the stage tests use). On the pad it is PRELAUNCH, where TAC does not consume;
    /// in orbit it has crew and tanks, and TAC consumes from the first step.
    /// </summary>
    private const string Craft = "ship = TAC Pod\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTankSmallFlat_200\n}\n"
        + "PART\n{\n\tpart = fuelTankSmallFlat_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n\tlink = liquidEngine_v2_300\n}\n"
        + "PART\n{\n\tpart = liquidEngine_v2_300\n\tpos = 0,-3.3,0\n\trot = 0,0,0,1\n\tattN = top,fuelTankSmallFlat_200_0|0|0\n}\n";

    private readonly ITestOutputHelper _out;

    public TacLifeSupportFlightTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>The mod's own global settings, read from its config (<c>TACLSGlobalSettings</c>, a number per key).</summary>
    private static double Setting(string key)
    {
        var path = Path.Combine(ModTier.RootRequired(Needs), "GameData", "ThunderAerospace", "TacLifeSupport", "LifeSupport.cfg");
        var m = Regex.Match(File.ReadAllText(path), @"^\s*" + key + @"\s*=\s*([0-9.E+\-]+)", RegexOptions.Multiline);
        Assert.True(m.Success, "setting " + key + " is in the mod's LifeSupport.cfg");
        return double.Parse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>The actual value is within <paramref name="tolerance"/> of the expected one (the mod's figure, read above).</summary>
    private static void Within(double tolerance, double actual, double expected) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance, $"{actual:G9} is not within {tolerance:G6} of the expected {expected:G9}");

    private static double Sum(DemoFreePlaySession s, string resource) =>
        s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    private static int CrewAboard(DemoFreePlaySession s) =>
        s.World.Vessels[0].Crew is { } crew ? crew.Values.Sum(n => n.Count) : 0;

    /// <summary>The flight's craft file, written under the run folder.</summary>
    private static string WriteCraft(string tag)
    {
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2314-" + tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craft, Craft);
        return craft;
    }

    /// <summary>The mod's provider, with the flight's exceptions collected, set as the flight's modules.</summary>
    private static (NativeModuleProvider Provider, List<string> Exceptions) Provide()
    {
        var provider = CorpusCopy.Provider(Mods);
        var exceptions = new List<string>();
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        ExternalModules.Provider = provider;
        return (provider, exceptions);
    }

    /// <summary>
    /// The craft in a circular 100 km orbit with its crew seated from the roster. It is in physics at 1x and on rails under warp; the host keeps it loaded
    /// with its parts either way. (Plan 2314: a lift-off from the pad dropped the craft back into the pad, the impact broke it up, and TAC deleted its
    /// record: the earlier tests measured that, not the rails move.)
    /// </summary>
    internal static (NativeModuleProvider Provider, DemoFreePlaySession Session, List<string> Exceptions) FlyInOrbit(string tag, double altitudeMetres = 100_000)
    {
        var (provider, exceptions) = Provide();
        var root = ModTier.RootRequired(Needs);
        var craft = WriteCraft(tag);
        var data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Assert.True(s.TrySpawnSingleCraftOrbital(craft, data.Parts.OrThrow().Value!, data.Densities.OrThrow().Value, altitudeMetres), "the craft is put in orbit");
        s.CrewPrimaryFromRoster();
        Assert.Equal(1, CrewAboard(s));
        return (provider, s, exceptions);
    }

    /// <summary>The craft on the pad, with the mod's provider and the flight's exceptions collected.</summary>
    internal static (NativeModuleProvider Provider, DemoFreePlaySession Session, List<string> Exceptions) Fly()
    {
        var (provider, exceptions) = Provide();
        var root = ModTier.RootRequired(Needs);
        var craft = WriteCraft("pad");
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            CraftPath = craft,
            Data = InstallData.Read(root),
            SpawnOnPad = true,
        }).Session!;
        return (provider, s, exceptions);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void One_crew_member_uses_food_water_and_oxygen_at_the_mods_rates_over_600_seconds()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = FlyInOrbit("rates");
        var food0 = Sum(s, "Food");
        var water0 = Sum(s, "Water");
        var oxygen0 = Sum(s, "Oxygen");
        for (var i = 0; i < 1200; i++)
            s.Step(0.5, 1.0); // 600 s at the physics rate
        Assert.Equal(1, CrewAboard(s));
        var food = food0 - Sum(s, "Food");
        var water = water0 - Sum(s, "Water");
        var oxygen = oxygen0 - Sum(s, "Oxygen");
        var expectedFood = 600 * Setting("FoodConsumptionRate");
        var expectedWater = 600 * Setting("WaterConsumptionRate");
        var expectedOxygen = 600 * Setting("OxygenConsumptionRate");
        _out.WriteLine($"food {food:G6} (expected {expectedFood:G6}), water {water:G6} ({expectedWater:G6}), oxygen {oxygen:G6} ({expectedOxygen:G6})");
        Within(0.10 * expectedFood, food, expectedFood);
        Within(0.10 * expectedWater, water, expectedWater);
        Within(0.10 * expectedOxygen, oxygen, expectedOxygen);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// What the mod does with a craft in orbit that runs out of charge (plan 2314, read from TAC's IL; this is not a host-side expectation):
    /// <list type="bullet">
    /// <item><c>ConsumeElectricity</c> draws <c>rate x min(ut - lastElectricity, MaxDeltaTime)</c> and checks that whole need against the remaining
    /// charge (<c>HaveEnoughResource</c>). It never draws a partial amount, so the charge stops at a residual below one call's need, not at zero.
    /// At 1 s steps that need is about 0.034 and the residual is 0.0208.</item>
    /// <item>The death test runs only in the no-power branch: <c>ut - lastElectricity &gt; MaxTimeWithoutElectricity x max(ElectricityMaxDeltaTime,
    /// rateIndex)</c>, checked before the update. Every no-power call then sets <c>lastElectricity = min(lastElectricity + Random(500..2000), ut)</c>,
    /// so under steady stepping the gap the check sees is one step, and a loaded crew does not die from no power. The 36,000 s limit at 1,000x
    /// (index 5) would only be reached by a gap between calls longer than that.</item>
    /// </list>
    /// The owner's original-game check of the death timing is on owner-test-list.md (TAC Life Support).
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_lone_pod_runs_out_of_charge_to_one_calls_residual_and_a_loaded_crew_does_not_die_under_steady_stepping()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = FlyInOrbit("power");
        var charge0 = Sum(s, "ElectricCharge");
        // The vessel draws the per-person rate for each crew member and the base rate for the vessel (the mod's global settings).
        var rate = Setting("ElectricityConsumptionRate") + Setting("BaseElectricityConsumptionRate");
        var expectedOutage = charge0 / rate;
        _out.WriteLine($"charge {charge0:G6} at {rate:G6}/s: out of charge at {expectedOutage:F1} s if drawn to zero");

        // Steady 1 s steps at 1,000x: one call's need is rate x 1 s.
        double elapsed = 0;
        double? outage = null;
        while (elapsed < 12000)
        {
            s.Step(1.0, 1000.0);
            elapsed += 1.0;
            if (outage is null && Sum(s, "ElectricCharge") < rate * 1.0)
                outage = elapsed;
        }
        var residual = Sum(s, "ElectricCharge");
        _out.WriteLine($"residual {residual:G6} at {elapsed:F0} s (one call's need {rate:G6}); first below one need at {outage:F0} s");
        Assert.NotNull(outage);
        Within(0.10 * expectedOutage, outage!.Value, expectedOutage);
        Assert.True(residual > 0 && residual < rate * 1.0, "the residual is below one call's need and above zero");

        // Still no death after 3,000 more game seconds of steady stepping: the mod's no-power gap is one step.
        for (var i = 0; i < 3000; i++)
            s.Step(1.0, 1000.0);
        _out.WriteLine($"after 3000 s more: crew {CrewAboard(s)}, lost {s.LastCrewLoss is not null}, charge {Sum(s, "ElectricCharge"):G6}");
        Assert.Equal(1, CrewAboard(s));
        Assert.Null(s.LastCrewLoss);
        Assert.Empty(exceptions);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_save_and_resume_keeps_the_mods_state_and_the_tank_amounts()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (p, s, exceptions) = FlyInOrbit("save");
        for (var i = 0; i < 600; i++)
            s.Step(0.5, 1.0); // 300 s
        var food = Sum(s, "Food");
        var water = Sum(s, "Water");
        var oxygen = Sum(s, "Oxygen");
        var charge = Sum(s, "ElectricCharge");
        var states = s.World.Vessels[0].ExternalModuleStates;
        var saveText = s.World.ToFlightSaveText();
        var scenarios = p.SaveScenarios();
        Assert.NotNull(scenarios);
        Assert.Contains("TacLifeSupport", scenarios!, StringComparison.Ordinal);
        _out.WriteLine($"before: food {food:G9} water {water:G9} oxygen {oxygen:G9} charge {charge:G9}, mod states {states?.Count ?? 0}");

        // The resume: a new provider reads the scenarios, a new flight of the same craft takes the saved state and the saved tanks.
        ExternalModules.Provider = null;
        var root = ModTier.RootRequired(Needs);
        var q = CorpusCopy.Provider(Mods);
        var again = new List<string>();
        q.Log = (k, t) =>
        {
            if (k == "Exception")
                again.Add(t.Split('\n')[0]);
        };
        q.LoadScenarios(scenarios);
        // Plan 2314: the resumed session must be given this provider, or it runs no mod at all (the bootstrap reads ExternalModules.Provider, as Provide() sets it).
        ExternalModules.Provider = q;
        var data = InstallData.Read(root);
        var craft = WriteCraft("resume");
        var t = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        FlightResume.Apply(t, saveText, data.Parts.Value);
        if (states is not null)
            t.World.SetExternalModuleStates(0, states);
        Assert.Equal(food, Sum(t, "Food"), 9);
        Assert.Equal(water, Sum(t, "Water"), 9);
        Assert.Equal(oxygen, Sum(t, "Oxygen"), 9);
        Assert.Equal(charge, Sum(t, "ElectricCharge"), 9);
        Assert.Equal(1, CrewAboard(t));

        // The mod still runs after the resume: 300 s more of Food use at the mod's rate.
        for (var i = 0; i < 600; i++)
            t.Step(0.5, 1.0);
        var expectedFood = 300 * Setting("FoodConsumptionRate");
        var usedFood = food - Sum(t, "Food");
        _out.WriteLine($"after resume: food used in 300 s {usedFood:G6} (expected {expectedFood:G6})");
        Within(0.10 * expectedFood, usedFood, expectedFood);
        foreach (var e in exceptions.Concat(again))
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
        Assert.Empty(again);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_vessel_on_the_pad_uses_no_food_water_or_oxygen_because_it_is_prelaunch()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = Fly();
        Assert.Equal(1, CrewAboard(s));
        var food0 = Sum(s, "Food");
        var water0 = Sum(s, "Water");
        var oxygen0 = Sum(s, "Oxygen");
        for (var i = 0; i < 1200; i++)
            s.Step(0.5, 1.0); // 600 s on the pad
        _out.WriteLine($"on the pad, 600 s: food {food0 - Sum(s, "Food"):G6}, water {water0 - Sum(s, "Water"):G6}, oxygen {oxygen0 - Sum(s, "Oxygen"):G6}");
        Assert.Equal(food0, Sum(s, "Food"), 9);
        Assert.Equal(water0, Sum(s, "Water"), 9);
        Assert.Equal(oxygen0, Sum(s, "Oxygen"), 9);
        Assert.Empty(exceptions);
    }
}
