// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Text.RegularExpressions;
using Periapsis.Data.Content;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2311 integration: TAC Life Support (<c>GameData/ThunderAerospace</c>) in a pad flight of a lone <c>mk1pod.v2</c> with one seated crew member, run
/// from the mod's own DLLs. The expected figures are read from the mod's own <c>LifeSupport.cfg</c> (<c>TACLSGlobalSettings</c>), not typed in:
/// per-second use over 600 s (Food, Water, Oxygen), the power-out time under 1,000x rails warp and the death that follows it (the rule is
/// <c>MaxTimeWithoutElectricity</c> counted from the power-out), and a save and resume that keeps the mod's state and the tank amounts.
/// Install tier: skipped without a corpus that holds the mod (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TacLifeSupportFlightTests : IDisposable
{
    private static readonly string[] Mods = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };

    /// <summary>
    /// Why the in-flight consumption tests are skipped (plan 2312, known-bugs): once the flight's craft leaves the load range, TAC's
    /// checkDictionaries reports it as "does not exist anymore" and deletes its record and crew, although FlightGlobals.FindVessel still finds
    /// the same object. The cause is not yet pinned; the host now keeps the same object across the rails move (NativeWorld.KeepAsUnloaded).
    /// </summary>
    private const string Blocker = "Plan 2312: TAC deletes the craft's record and crew at the move to rails (known-bugs); the in-flight consumption check cannot run yet.";

    /// <summary>
    /// A pod on a small fuel tank and a liquid engine (the stock parts the stage tests use): the craft can lift off the pad under full throttle, so the
    /// consumption tests fly, and TAC's prelaunch rule stops it using anything on the pad.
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
        var path = Path.Combine(DMagicFromDllTests.ModRoot()!, "GameData", "ThunderAerospace", "TacLifeSupport", "LifeSupport.cfg");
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

    /// <summary>
    /// Full throttle with a stage request until the craft leaves the pad (FLYING), then the throttle is cut and the craft coasts. TAC does not
    /// consume while a vessel is PRELAUNCH, so the consumption tests lift off first.
    /// </summary>
    private static void LiftOff(DemoFreePlaySession s)
    {
        s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        for (var i = 0; i < 240 && FlightGlobals.Vessels[0].situation.ToString() != "FLYING"; i++)
        {
            s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(0.5, 1.0);
        }
        Assert.Equal("FLYING", FlightGlobals.Vessels[0].situation.ToString());
        s.SetControls(new FlightControls(0.0, s.CurrentControls.Attitude, 0, 0, 0));
    }

    /// <summary>The craft on the pad, with the mod's provider and the flight's exceptions collected.</summary>
    private (NativeModuleProvider Provider, DemoFreePlaySession Session, List<string> Exceptions) Fly()
    {
        var provider = CorpusCopy.Provider(Mods);
        var exceptions = new List<string>();
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        ExternalModules.Provider = provider;
        var root = DMagicFromDllTests.ModRoot()!;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2312-fly-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craft, Craft);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            CraftPath = craft,
            Data = InstallData.Read(root),
            SpawnOnPad = true,
        }).Session!;
        return (provider, s, exceptions);
    }

    [TacCorpusFact(Skip = Blocker)]
    public void One_crew_member_uses_food_water_and_oxygen_at_the_mods_rates_over_600_seconds()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = Fly();
        Assert.Equal(1, CrewAboard(s));
        LiftOff(s);
        var food0 = Sum(s, "Food");
        var water0 = Sum(s, "Water");
        var oxygen0 = Sum(s, "Oxygen");
        for (var i = 0; i < 1200; i++)
            s.Step(0.5, 1.0); // 600 s at the physics rate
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

    [TacCorpusFact(Skip = Blocker)]
    public void A_lone_pod_runs_out_of_charge_near_the_predicted_time_under_warp_and_the_crew_dies_after_the_mods_limit()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = Fly();
        Assert.Equal(1, CrewAboard(s));
        LiftOff(s);
        var charge0 = Sum(s, "ElectricCharge");
        // The vessel draws the per-person rate for each crew member and the base rate for the vessel (the mod's global settings).
        var rate = Setting("ElectricityConsumptionRate") + Setting("BaseElectricityConsumptionRate");
        var expectedOutage = charge0 / rate;
        var expectedDeath = expectedOutage + Setting("MaxTimeWithoutElectricity");
        _out.WriteLine($"charge {charge0:G6} at {rate:G6}/s: out of charge at {expectedOutage:F1} s, death at {expectedDeath:F1} s (MaxTimeWithoutElectricity {Setting("MaxTimeWithoutElectricity")})");

        double elapsed = 0;
        double? outage = null;
        while (s.LastCrewLoss is null && elapsed < expectedDeath * 1.5)
        {
            s.Step(2.0, 1000.0); // rails warp: 2 game seconds a step
            elapsed += 2.0;
            if (outage is null && Sum(s, "ElectricCharge") <= 1e-9)
                outage = elapsed;
        }
        Assert.NotNull(outage);
        Assert.NotNull(s.LastCrewLoss);
        var death = elapsed;
        _out.WriteLine($"out of charge at {outage:F0} s (expected {expectedOutage:F0}), crew lost at {death:F0} s (expected {expectedDeath:F0}), names {string.Join(", ", s.LastCrewLoss!.Value.Names)}");
        Within(0.10 * expectedOutage, outage!.Value, expectedOutage);
        Within(0.10 * expectedDeath, death, expectedDeath);
        Assert.Equal(0, CrewAboard(s));
        Assert.Empty(exceptions);
    }

    [TacCorpusFact(Skip = Blocker)]
    public void A_save_and_resume_keeps_the_mods_state_and_the_tank_amounts()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (p, s, exceptions) = Fly();
        LiftOff(s);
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
        var root = DMagicFromDllTests.ModRoot()!;
        var q = CorpusCopy.Provider(Mods);
        var again = new List<string>();
        q.Log = (k, t) =>
        {
            if (k == "Exception")
                again.Add(t.Split('\n')[0]);
        };
        q.LoadScenarios(scenarios);
        var data = InstallData.Read(root);
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2312-resume-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craft, Craft);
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

    [TacCorpusFact]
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
