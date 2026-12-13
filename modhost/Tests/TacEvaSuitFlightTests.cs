// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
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
    private static readonly string[] Mods = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };

    private static readonly string[] SuitResources = { "Food", "Water", "Oxygen", "ElectricCharge" };

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>The craft's amount of a resource, summed over the craft vessels (after a person goes out the first vessel may be the suit's).</summary>
    private static double CraftSum(DemoFreePlaySession s, string resource) =>
        s.World.Vessels.Where(v => v.Kind == VesselKind.Craft).Sum(v => v.Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount));

    /// <summary>The stand-in part of the person on EVA (the kerbal part), or null while the flight has not made it.</summary>
    private static Part? KerbalPart() =>
        FlightGlobals.Vessels.Where(v => v.isEVA).SelectMany(v => v.parts).FirstOrDefault(p => p.name == "kerbalEVA");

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

    [TacCorpusFact]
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

    [TacCorpusFact]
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

    [TacCorpusFact]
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

    [TacCorpusFact]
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

    /// <summary>The mod's life support controller (its singleton, in the mod's assembly), read by reflection: the mod's types are not compiled against.</summary>
    private static object LifeSupportController()
    {
        var assembly = FlightGlobals.Vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules).First(m => m.GetType().Name == "LifeSupportModule").GetType().Assembly;
        return assembly.GetType("Tac.LifeSupportController")!.GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;
    }
}
