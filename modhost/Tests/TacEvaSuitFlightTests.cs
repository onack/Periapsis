// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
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

    [TacCorpusFact]
    public void Going_out_moves_the_eva_default_amounts_from_the_craft_into_the_suit()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var (_, s, exceptions) = TacLifeSupportFlightTests.FlyInOrbit("eva-out");
        // A step first: the craft's crew is written into its stand-in parts, where the person sat (the origin of the going-out event).
        s.Step(0.5, 1.0);
        var name = s.World.Vessels[0].Crew!.Values.SelectMany(n => n).First();
        var before = SuitResources.ToDictionary(r => r, r => CraftSum(s, r));

        Assert.Null(s.GoEva(name));
        for (var i = 0; i < 4; i++)
            s.Step(0.5, 1.0); // the person's vessel is made, and the going-out event fires once the flight scene holds its supplies

        var suit = KerbalPart();
        Assert.NotNull(suit);
        foreach (var r in SuitResources)
        {
            var res = suit!.Resources[r];
            Assert.NotNull(res);
            var moved = before[r] - CraftSum(s, r);
            Assert.True(res!.maxAmount > 0, $"the suit holds a maximum of {r}");
            Assert.True(Math.Abs(res.amount - res.maxAmount) < 1e-9, $"the suit is full of {r}: {res.amount:G9} of {res.maxAmount:G9}");
            Assert.True(Math.Abs(moved - res.amount) < 1e-9, $"the craft lost what the suit gained of {r}: lost {moved:G9}, suit {res.amount:G9}");
        }
        Assert.Empty(exceptions);
    }
}
