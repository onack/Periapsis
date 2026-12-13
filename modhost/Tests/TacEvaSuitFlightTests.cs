// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2320: TAC Life Support's EVA suit supplies in the native host. A person going out takes the EVA default amounts from the craft into the suit
/// (TAC's <c>FillEvaSuit</c>, on <c>GameEvents.onCrewOnEva</c>): the craft loses exactly what the suit gains. Install tier: skipped without the mod corpus.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TacEvaSuitFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ThunderAerospace", "REPOSoftTech" };

    private static readonly string[] Mods = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };

    private static readonly string[] SuitResources = { "Food", "Water", "Oxygen", "ElectricCharge" };

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>The craft's amount of a resource, summed over the craft vessels (after a person goes out the first vessel may be the suit's).</summary>
    private static double CraftSum(DemoFreePlaySession s, string resource) =>
        s.World.Vessels.Where(v => v.Kind == VesselKind.Craft).Sum(v => v.Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount));

    /// <summary>The stand-in part of the person on EVA (the kerbal part), or null while the flight has not made it.</summary>
    private static Part? KerbalPart() =>
        FlightGlobals.Vessels.Where(v => v.isEVA).SelectMany(v => v.parts).FirstOrDefault(p => p.name == "kerbalEVA");

    /// <summary>The distance between the person on EVA and the craft (the first of each), in metres; -1 when either is not there.</summary>
    private static double Separation(DemoFreePlaySession s)
    {
        var kerbal = Enumerable.Range(0, s.World.Vessels.Count).FirstOrDefault(i => s.World.Vessels[i].Kind == VesselKind.Eva, -1);
        var craft = Enumerable.Range(0, s.World.Vessels.Count).FirstOrDefault(i => s.World.Vessels[i].Kind == VesselKind.Craft, -1);
        return kerbal >= 0 && craft >= 0 && s.TryVesselInertialPosition(kerbal, out var p) && s.TryVesselInertialPosition(craft, out var q) ? (p - q).Magnitude : -1;
    }

    /// <summary>Flies a crewed craft in orbit, steps once, and sends its first person outside; returns the person's name.</summary>
    private static string GoOutside(DemoFreePlaySession s, out Dictionary<string, double> craftBefore)
    {
        // A step first: the craft's crew is written into its stand-in parts, where the person sat (the origin of the going-out event).
        s.Step(0.5, 1.0);
        var name = s.World.Vessels[0].Crew!.Values.SelectMany(n => n).First();
        craftBefore = SuitResources.ToDictionary(r => r, r => CraftSum(s, r));
        Assert.Null(s.GoEva(name));
        for (var i = 0; i < 4; i++)
            s.Step(0.5, 1.0); // the person's vessel is made, and the going-out event fires once the flight scene holds its supplies
        return name;
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Going_out_moves_the_eva_default_amounts_from_the_craft_into_the_suit()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-out");
        GoOutside(s, out var before);

        var suit = KerbalPart();
        Assert.NotNull(suit);
        foreach (var r in SuitResources)
        {
            var res = suit!.Resources[r];
            Assert.NotNull(res);
            var moved = before[r] - CraftSum(s, r);
            Assert.True(res!.maxAmount > 0, $"the suit holds a maximum of {r}");
            // The suit drains from the first step on, so it is full to within the drain of those two seconds (under 0.1 % of its maximum).
            Assert.True(Math.Abs(res.amount - res.maxAmount) < 1e-3 * res.maxAmount, $"the suit is full of {r}: {res.amount:G9} of {res.maxAmount:G9}");
            Assert.True(Math.Abs(moved - res.amount) < 1e-3 * res.maxAmount, $"the craft lost what the suit gained of {r}: lost {moved:G9}, suit {res.amount:G9}");
        }
        Assert.Empty(exceptions);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Living_outside_drains_the_suit_and_leaves_the_craft_alone()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-drain");
        GoOutside(s, out _);
        var suit = KerbalPart();
        Assert.NotNull(suit);
        var full = SuitResources.ToDictionary(r => r, r => suit!.Resources[r]!.amount);
        var craftAtOut = SuitResources.ToDictionary(r => r, r => CraftSum(s, r));

        // Ten game minutes at 1x: the suit's supplies run down while the person is out.
        for (var i = 0; i < 1200; i++)
            s.Step(0.5, 1.0);

        suit = KerbalPart();
        Assert.NotNull(suit);
        foreach (var r in SuitResources)
        {
            var now = suit!.Resources[r]!.amount;
            Assert.True(full[r] - now > 1e-6, $"the suit's {r} drains while out: {full[r]:G9} to {now:G9}");
            Assert.True(Math.Abs(CraftSum(s, r) - craftAtOut[r]) < 1e-9, $"the craft's {r} is not touched while the suit drains");
        }
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2323: a kerbal on EVA under time warp above 1x. The suit's supplies drain at the mod's rates over 600 game seconds of physics warp (5x) and of
    /// rails warp (1000x), each read on its own; the craft's sums stay put. The rates are the mod's own (<c>LifeSupport.cfg</c>).
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Living_outside_under_time_warp_drains_the_suit_at_the_mods_rates()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-warp");
        GoOutside(s, out _);
        var craftAtOut = SuitResources.ToDictionary(r => r, r => CraftSum(s, r));
        // The head's frames (StepFrame): physics warp runs the ticks of each rendered frame (1/30 s real), rails warp one step of real x warp.
        foreach (var (warp, realFrame) in new[] { (5.0, 1.0 / 30.0), (1000.0, 0.6) })
        {
            var before = SuitResources.ToDictionary(r => r, r => KerbalPart()!.Resources[r]!.amount);
            const double seconds = 600;
            var frames = (int)Math.Round(seconds / (realFrame * warp));
            for (var i = 0; i < frames; i++)
                s.StepFrame(realFrame, warp);
            var expected = new Dictionary<string, double>
            {
                ["Food"] = seconds * TacRate("FoodConsumptionRate"),
                ["Water"] = seconds * TacRate("WaterConsumptionRate"),
                ["Oxygen"] = seconds * TacRate("OxygenConsumptionRate"),
            };
            _out.WriteLine($"EVA at {warp}x, {seconds:F0} s: ElectricCharge used {before["ElectricCharge"] - KerbalPart()!.Resources["ElectricCharge"]!.amount:G6} (config EVA rate {seconds * TacRate("EvaElectricityConsumptionRate"):G6}, lamp {seconds * TacRate("EvaLampElectricityConsumptionRate"):G6})");
            foreach (var r in expected.Keys)
            {
                var used = before[r] - KerbalPart()!.Resources[r]!.amount;
                _out.WriteLine($"EVA at {warp}x, {seconds:F0} s: {r} used {used:G6} (expected {expected[r]:G6})");
                Assert.True(Math.Abs(used - expected[r]) <= 0.10 * expected[r], $"{r} at {warp}x within 10 % of the mod's rate: used {used:G9}, expected {expected[r]:G9}");
            }
        }
        foreach (var r in SuitResources)
            Assert.True(Math.Abs(CraftSum(s, r) - craftAtOut[r]) < 1e-9, $"the craft's {r} is not touched while the suit drains under warp");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2323: a kerbal on EVA through a long rails warp (21,000 game seconds at 1000x, in 1,000 s frames) keeps draining at the mod's rates: the suit's
    /// use over the whole stretch is the rate times its length. The distance from the craft is read at each frame (the test's kerbal stays in range).
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Living_outside_through_long_rails_warp_drains_the_suit_at_the_mods_rates()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-long");
        GoOutside(s, out _);
        var before = SuitResources.ToDictionary(r => r, r => KerbalPart()!.Resources[r]!.amount);
        // 21 frames of 1,000 game seconds: 21,000 s, under the suit's 21,600 s of supplies (EvaDefaultResourceAmount), so none runs dry.
        const double seconds = 21000;
        var maxDistance = 0.0;
        for (var i = 0; i < 21; i++)
        {
            s.StepFrame(1.0, 1000.0);
            maxDistance = Math.Max(maxDistance, Separation(s));
        }
        _out.WriteLine($"EVA {seconds:F0} s at 1000x: farthest from the craft {maxDistance:F0} m (load range {ExternalModules.LoadRangeMetres:F0} m)");
        foreach (var r in new[] { "Food", "Water", "Oxygen" })
        {
            var used = before[r] - KerbalPart()!.Resources[r]!.amount;
            var expected = seconds * TacRate(r switch { "Food" => "FoodConsumptionRate", "Water" => "WaterConsumptionRate", _ => "OxygenConsumptionRate" });
            _out.WriteLine($"EVA {seconds:F0} s at 1000x: {r} used {used:G6} (expected {expected:G6})");
            Assert.True(Math.Abs(used - expected) <= 0.10 * expected, $"{r} over {seconds:F0} s of rails warp within 10 % of the mod's rate: used {used:G9}, expected {expected:G9}");
        }
        Assert.Empty(exceptions);
    }

    private readonly ITestOutputHelper _out;

    public TacEvaSuitFlightTests(ITestOutputHelper output) => _out = output;

    private static double TacRate(string key)
    {
        var path = Path.Combine(ModTier.RootRequired(Needs), "GameData", "ThunderAerospace", "TacLifeSupport", "LifeSupport.cfg");
        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path), @"^\s*" + key + @"\s*=\s*([0-9.E+\-]+)", System.Text.RegularExpressions.RegexOptions.Multiline);
        Assert.True(m.Success, "setting " + key + " is in the mod's LifeSupport.cfg");
        return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Boarding_returns_what_is_left_in_the_suit_to_the_craft()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        // On the pad: a person who steps out of a craft that stands on the ground is at rest beside its hatch. In orbit the exit speed puts them out of reach.
        var (_, s, exceptions) = TacLifeSupportFlightTests.Fly();
        GoOutside(s, out _);
        for (var i = 0; i < 2; i++)
            s.Step(0.5, 1.0);
        var suit = KerbalPart();
        Assert.NotNull(suit);
        var leftInSuit = SuitResources.ToDictionary(r => r, r => suit!.Resources[r]!.amount);
        var craftBeforeBoarding = SuitResources.ToDictionary(r => r, r => CraftSum(s, r));

        var refusal = s.Board();
        Assert.True(refusal is null, $"boarding refused: {refusal}");
        for (var i = 0; i < 4; i++)
            s.Step(0.5, 1.0);

        foreach (var r in SuitResources)
        {
            var gained = CraftSum(s, r) - craftBeforeBoarding[r];
            Assert.True(leftInSuit[r] > 1e-6, $"the suit still holds some {r} before boarding: {leftInSuit[r]:G9}");
            Assert.True(Math.Abs(gained - leftInSuit[r]) < 1e-3 * leftInSuit[r] + 1e-6, $"the craft takes back what the suit held of {r}: gained {gained:G9}, suit {leftInSuit[r]:G9}");
        }
        Assert.Empty(exceptions);
    }

    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void A_person_who_runs_out_of_oxygen_outside_dies_and_the_sim_loses_them()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        // In orbit: on the pad the person breathes the air (the mod needs no oxygen there), so the oxygen only runs out in vacuum.
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-death");
        var name = GoOutside(s, out _);
        bool Aboard() => s.World.Vessels.Any(v => v.Crew?.Values.Any(list => list.Contains(name)) == true);
        Assert.True(Aboard(), "the person is outside, in the sim");

        // The suit's oxygen is emptied on the kerbal part (the sim keeps no tank for it). The mod's setting for running out is "Die" for this test (the
        // other choice is to hibernate); the mod's oxygen limit is 7200 s, after which the person dies.
        var suit = KerbalPart();
        Assert.NotNull(suit);
        suit!.Resources["Oxygen"]!.amount = 0;
        var controller = LifeSupportController();
        var setting = controller.GetType().GetField("settings_sec1", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(controller)!;
        var hibernate = setting.GetType().GetField("hibernate")!;
        var before = (string)hibernate.GetValue(setting)!;
        hibernate.SetValue(setting, "Die");
        try
        {
            var steps = 0;
            while (Aboard() && steps < 6000)
            {
                s.Step(2.0, 1.0);
                steps++;
            }
            Assert.False(Aboard(), $"the person dies outside and the sim takes them off the vessel (after {steps} steps of 2 s)");
        }
        finally
        {
            hibernate.SetValue(setting, before);
        }
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2328: a kerbal on EVA while the player is in the tracking station (the clock steps of the station) drains the suit at the mod's rates, as the
    /// flight does. The suit is the kerbal part's amounts; the craft's sums stay put. (The stand-in is still loaded there: the scene's tick runs it.)
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Living_outside_while_the_player_is_in_the_tracking_station_drains_the_suit_at_the_mods_rates()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (provider, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-station");
        GoOutside(s, out _);
        var before = SuitResources.ToDictionary(r => r, r => KerbalPart()!.Resources[r]!.amount);
        var craftAtOut = SuitResources.ToDictionary(r => r, r => CraftSum(s, r));
        provider.EnterScene(ExternalScene.TrackingStation);
        const double seconds = 600;
        s.ClockStepOutsideFlight = true;
        try
        {
            for (var i = 0; i < 20; i++)
                s.Step(30.0, 1000.0);
        }
        finally
        {
            s.ClockStepOutsideFlight = false;
        }
        s.Step(0.5, 1.0);
        foreach (var r in new[] { "Food", "Water", "Oxygen" })
        {
            var used = before[r] - KerbalPart()!.Resources[r]!.amount;
            var expected = seconds * TacRate(r switch { "Food" => "FoodConsumptionRate", "Water" => "WaterConsumptionRate", _ => "OxygenConsumptionRate" });
            _out.WriteLine($"EVA in the station, {seconds:F0} s at 1000x: {r} used {used:G6} (expected {expected:G6})");
            Assert.True(Math.Abs(used - expected) <= 0.10 * expected, $"{r} in the station within 10 % of the mod's rate: used {used:G9}, expected {expected:G9}");
        }
        foreach (var r in SuitResources)
            Assert.True(Math.Abs(CraftSum(s, r) - craftAtOut[r]) < 1e-9, $"the craft's {r} is not touched while the suit drains in the station");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2328: a kerbal pushed beyond the 2.5 km load range (by the jetpack) and then through 150 game seconds of rails warp drains the suit at the mod's
    /// rates. Before the fix the stand-in of a person beyond the load range was dropped and the suit stopped draining. The stretch stays above the ground
    /// (plan 2331: a kerbal in a 100 km orbit that the push sends down hits the ground, the crash ends the person, see the crash test).
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Living_outside_beyond_the_load_range_under_rails_warp_drains_the_suit_at_the_mods_rates()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-far");
        GoOutside(s, out _);
        var pushes = 0;
        while (Separation(s) <= ExternalModules.LoadRangeMetres && pushes < 1500)
        {
            s.SetEvaInputOverride(new Periapsis.Sim.Physics.EvaInput(Up: 1.0), 5);
            s.Step(1.0, 1.0);
            pushes++;
        }
        Assert.True(Separation(s) > ExternalModules.LoadRangeMetres, $"the person is beyond the load range after {pushes} jetpack seconds: {Separation(s):F0} m");
        var before = SuitResources.ToDictionary(r => r, r => KerbalPart()!.Resources[r]!.amount);
        const double seconds = 150;
        for (var i = 0; i < 5; i++)
            s.Step(30.0, 1000.0);
        _out.WriteLine($"EVA beyond the load range, {seconds:F0} s at 1000x: {Separation(s):F0} m from the craft");
        foreach (var r in new[] { "Food", "Water", "Oxygen" })
        {
            var used = before[r] - KerbalPart()!.Resources[r]!.amount;
            var expected = seconds * TacRate(r switch { "Food" => "FoodConsumptionRate", "Water" => "WaterConsumptionRate", _ => "OxygenConsumptionRate" });
            _out.WriteLine($"EVA beyond the load range, {seconds:F0} s at 1000x: {r} used {used:G6} (expected {expected:G6})");
            Assert.True(Math.Abs(used - expected) <= 0.10 * expected, $"{r} beyond the load range within 10 % of the mod's rate: used {used:G9}, expected {expected:G9}");
        }
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2331: a kerbal taken to 200 km from the craft under rails warp keeps draining at the mod's rates. The craft is in a 300 km orbit, so the push
    /// (about 100 m/s, the jetpack's 25 s) leaves the kerbal's perigee above the atmosphere; in a 100 km orbit the same push puts the kerbal on the ground
    /// under the craft, where it dies in the crash (see <see cref="The_kerbal_who_crashes_on_eva_loses_the_vessel_and_the_player_is_on_the_craft"/>).
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void Living_outside_at_200_km_under_rails_warp_drains_the_suit_at_the_mods_rates()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-200km", 300_000);
        GoOutside(s, out _);
        var pushes = 0;
        while (Separation(s) <= ExternalModules.LoadRangeMetres && pushes < 1500)
        {
            s.SetEvaInputOverride(new Periapsis.Sim.Physics.EvaInput(Up: 1.0), 5);
            s.Step(1.0, 1.0);
            pushes++;
        }
        var before = SuitResources.ToDictionary(r => r, r => KerbalPart()!.Resources[r]!.amount);
        var t0 = s.UniversalTime;
        var farthest = 0.0;
        for (var i = 0; i < 600 && farthest < 200_000; i++)
        {
            s.Step(100.0, 1000.0);
            farthest = Math.Max(farthest, Separation(s));
            Assert.True(Enumerable.Range(0, s.World.Vessels.Count).Any(j => s.World.Vessels[j].Kind == VesselKind.Eva && s.World.Vessels[j].Crew is not null),
                $"the kerbal is alive at {Separation(s):F0} m after {s.UniversalTime - t0:F0} game seconds");
        }
        var seconds = s.UniversalTime - t0;
        _out.WriteLine($"EVA at 200 km: farthest {farthest:F0} m after {seconds:F0} s of rails warp at 1000x (load range {ExternalModules.LoadRangeMetres:F0} m)");
        Assert.True(farthest >= 200_000, $"the kerbal reaches 200 km from the craft: {farthest:F0} m");
        foreach (var r in new[] { "Food", "Water", "Oxygen" })
        {
            var used = before[r] - KerbalPart()!.Resources[r]!.amount;
            var expected = seconds * TacRate(r switch { "Food" => "FoodConsumptionRate", "Water" => "WaterConsumptionRate", _ => "OxygenConsumptionRate" });
            _out.WriteLine($"EVA at 200 km, {seconds:F0} s at 1000x: {r} used {used:G6} (expected {expected:G6})");
            Assert.True(Math.Abs(used - expected) <= 0.10 * expected, $"{r} at 200 km within 10 % of the mod's rate: used {used:G9}, expected {expected:G9}");
        }
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2331: a kerbal on EVA who hits the ground (the craft in a 100 km orbit, the push puts the perigee under the surface) is the only person aboard:
    /// the sim loses them in the crash. The EVA vessel is then left listed with nobody aboard (known-bugs; removing it in the crash step breaks the base
    /// suite's crash flag, see the plan). The separation read 100 km: the craft's altitude over the ground beneath the kerbal.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void The_kerbal_who_crashes_on_eva_is_lost_to_the_sim()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-crash");
        GoOutside(s, out _);
        var pushes = 0;
        while (Separation(s) <= ExternalModules.LoadRangeMetres && pushes < 1500)
        {
            s.SetEvaInputOverride(new Periapsis.Sim.Physics.EvaInput(Up: 1.0), 5);
            s.Step(1.0, 1.0);
            pushes++;
        }
        var crashed = false;
        for (var i = 0; i < 300 && !crashed; i++)
        {
            s.Step(30.0, 1000.0);
            crashed = s.IsCrashed || Enumerable.Range(0, s.World.Vessels.Count).All(j => s.World.Vessels[j].Kind != VesselKind.Eva);
        }
        _out.WriteLine($"EVA crash: crashed {crashed}, vessels {string.Join(", ", s.World.Vessels.Select(v => v.Kind + "/" + (v.Crew is null ? "no crew" : "crew")))}, primary {s.PrimaryKind}");
        Assert.True(crashed, "the kerbal reaches the ground within 9,000 game seconds of rails warp");
        Assert.True(s.World.Vessels.Any(v => v.Kind == VesselKind.Craft), "the craft stays in the sim");
        // Plan 2333: the dead kerbal's EVA vessel is listed until the player leaves it, then it is gone (the crash flag is read by the step that declared it).
        if (s.IsCrashed && s.PrimaryKind == VesselKind.Eva)
        {
            var before = s.World.Vessels.Count;
            Assert.Null(s.SwitchControlTo(Enumerable.Range(0, s.World.Vessels.Count).First(j => s.World.Vessels[j].Kind == VesselKind.Craft)));
            Assert.Equal(before - 1, s.World.Vessels.Count);
            Assert.DoesNotContain(s.World.Vessels, v => v.Kind == VesselKind.Eva);
            Assert.False(s.IsCrashed);
        }
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2328: the only person on an EVA vessel dies (the mod's running-out setting "Die", the suit's oxygen emptied): the sim takes them off and removes
    /// the EVA vessel, as the original does, and the player is on the craft they left.
    /// </summary>
    [ModFact("ThunderAerospace", "REPOSoftTech")]
    public void The_only_person_on_an_eva_vessel_dies_and_the_vessel_is_removed()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-removed");
        var name = GoOutside(s, out _);
        bool Aboard() => s.World.Vessels.Any(v => v.Crew?.Values.Any(list => list.Contains(name)) == true);
        Assert.True(Aboard(), "the person is outside, in the sim");
        Assert.Equal(VesselKind.Eva, s.PrimaryKind);

        var suit = KerbalPart();
        Assert.NotNull(suit);
        suit!.Resources["Oxygen"]!.amount = 0;
        var controller = LifeSupportController();
        var setting = controller.GetType().GetField("settings_sec1", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(controller)!;
        var hibernate = setting.GetType().GetField("hibernate")!;
        var before = (string)hibernate.GetValue(setting)!;
        hibernate.SetValue(setting, "Die");
        try
        {
            var steps = 0;
            while (Aboard() && steps < 6000)
            {
                s.Step(600.0, 1000.0);
                steps++;
            }
            Assert.False(Aboard(), $"the person dies outside (after {steps} steps of 600 s)");
            // The vessel is removed at the next external step (the step that found the death has its vessels in hand).
            s.Step(0.5, 1.0);
        }
        finally
        {
            hibernate.SetValue(setting, before);
        }
        Assert.True(s.World.Vessels.All(v => v.Kind != VesselKind.Eva), "the EVA vessel with no one aboard is removed");
        Assert.Equal(VesselKind.Craft, s.PrimaryKind);
        Assert.Empty(exceptions);
    }

    /// <summary>The mod's life support controller (its singleton, in the mod's assembly), read by reflection: the mod's types are not compiled against.</summary>
    private static object LifeSupportController()
    {
        var assembly = FlightGlobals.Vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules).First(m => m.GetType().Name == "LifeSupportModule").GetType().Assembly;
        return assembly.GetType("Tac.LifeSupportController")!.GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;
    }
}
