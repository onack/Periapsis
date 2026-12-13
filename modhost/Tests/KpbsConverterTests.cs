// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1759: the Kerbal Planetary Base Systems fuel cell (<c>KKAOSS_Fuelcell_Tank</c>, a <c>ModuleKPBSConverter</c> of the plugin, a
/// <c>ModuleResourceConverter</c> stand-in) stacked under a stock tank, flown through the native host. The converter sees the craft's resources
/// (its vessel totals are the mirror's, and it draws from them); it reports "Missing resources or no room" while the craft holds more charge than the
/// recipe's fill amount of its capacity (the stock output rule), and makes charge when the craft has room.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KpbsConverterTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "PlanetaryBaseInc" };

    private readonly ITestOutputHelper _out;
    private int _exceptions;

    public KpbsConverterTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private NativeModuleProvider Provider()
    {
        var p = CorpusCopy.Provider(new[] { "PlanetaryBaseInc" });
        p.Log = (k, t) =>
        {
            if (k != "Exception")
                return;
            _exceptions++;
            if (_exceptions < 8)
                _out.WriteLine("  [exception] " + t.Split('\n')[0]);
        };
        return p;
    }

    private static double Sum(DemoFreePlaySession s, string resource) =>
        s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    /// <summary>Sets the amount of every charge tank of the craft to <paramref name="charge"/>, the fuel cell's own included.</summary>
    private static void SetCharge(DemoFreePlaySession s, Func<string, double> amountOf)
    {
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == "ElectricCharge" ? t.WithAmount(amountOf(t.OwnerPartInstanceId ?? "")) : t).ToArray()));
    }

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    /// <summary>The fuel cell's converter (its class is the plugin's <c>ModuleKPBSConverter</c>) and its part.</summary>
    private static (PartModule Converter, Part Part) FuelCell(NativeModuleProvider provider)
    {
        var part = provider.World!.Vessel.parts.Single(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleKPBSConverter"));
        return (part.Modules.Cast<PartModule>().First(m => m.GetType().Name == "ModuleKPBSConverter"), part);
    }

    private static string Status(PartModule converter) => (string)converter.GetType().GetField("status")!.GetValue(converter)!;

    [ModFact("PlanetaryBaseInc")]
    public void The_fuel_cell_sees_the_craft_and_reports_no_room_above_its_fill_amount()
    {
        var provider = Provider();
        var (s, ids) = NearFutureReactorTests.Fly(provider, "fuelTank", "KKAOSS_Fuelcell_Tank");
        var (conv, part) = FuelCell(provider);
        Assert.Equal(2, ((System.Collections.IList)conv.GetType().GetField("inputList")!.GetValue(conv)!).Count);
        Assert.Single((System.Collections.IList)conv.GetType().GetField("outputList")!.GetValue(conv)!);
        var lf = PartResourceLibrary.Instance.GetDefinition("LiquidFuel").id;
        part.GetConnectedResourceTotals(lf, out var lfAmount, out var lfMax);
        Assert.Equal(180, lfAmount, 0.001);
        Assert.Equal(180, lfMax, 0.001);

        // The craft holds the pod's 50 and the fuel cell's 242 of 250 charge: 292 of 300 is above the recipe's 95 % fill.
        SetCharge(s, id => id.StartsWith("KKAOSS", StringComparison.Ordinal) ? 242 : 50);
        var window = s.GetAvailableActions(0, ids[1]);
        var start = window.First(a => a.ActionId.EndsWith(":e:StartResourceConverter", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, ids[1], start.ActionId));
        var (lf0, ox0, ec0) = (Sum(s, "LiquidFuel"), Sum(s, "Oxidizer"), Sum(s, "ElectricCharge"));
        Step(s, 3);
        _out.WriteLine($"no room: status '{Status(conv)}', LF {Sum(s, "LiquidFuel") - lf0:F5}, Ox {Sum(s, "Oxidizer") - ox0:F5}, EC {Sum(s, "ElectricCharge") - ec0:F4}");
        Assert.Equal("Missing resources or no room", Status(conv));
        Assert.Equal(0, Sum(s, "LiquidFuel") - lf0, 1e-9);
        Assert.Equal(0, Sum(s, "Oxidizer") - ox0, 1e-9);
        // The craft's own draw (a few milli-units over 3 s) is the only change: no charge is made.
        Assert.True(Sum(s, "ElectricCharge") - ec0 < 1e-6, "the craft made no charge");
        Assert.Equal(0, _exceptions);
    }

    [ModFact("PlanetaryBaseInc")]
    public void The_fuel_cell_draws_its_fuel_and_fills_its_charge_when_the_craft_has_room()
    {
        var provider = Provider();
        var (s, ids) = NearFutureReactorTests.Fly(provider, "fuelTank", "KKAOSS_Fuelcell_Tank");
        var (conv, _) = FuelCell(provider);
        SetCharge(s, _ => 0);
        var window = s.GetAvailableActions(0, ids[1]);
        var start = window.First(a => a.ActionId.EndsWith(":e:StartResourceConverter", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, ids[1], start.ActionId));
        var (lf0, ox0, ec0) = (Sum(s, "LiquidFuel"), Sum(s, "Oxidizer"), Sum(s, "ElectricCharge"));
        const double seconds = 10;
        Step(s, seconds);
        var used = (Lf: lf0 - Sum(s, "LiquidFuel"), Ox: ox0 - Sum(s, "Oxidizer"), Ec: Sum(s, "ElectricCharge") - ec0);
        _out.WriteLine($"{seconds} s: status '{Status(conv)}', LF used {used.Lf:F5}, Ox used {used.Ox:F5}, EC made {used.Ec:F4}");
        // Config: LiquidFuel 0.02025/s, Oxidizer 0.02475/s, ElectricCharge 18/s (the tick's fraction is 1 with room).
        Assert.Equal("100% load", Status(conv));
        Assert.Equal(0.02025 * seconds, used.Lf, 0.02025 * seconds * 0.01);
        Assert.Equal(0.02475 * seconds, used.Ox, 0.02475 * seconds * 0.01);
        Assert.Equal(18 * seconds, used.Ec, 18 * seconds * 0.01);
        Assert.Equal(0, _exceptions);
    }

    [ModFact("PlanetaryBaseInc")]
    public void The_fuel_cell_puts_its_charge_in_the_craft_when_its_own_tank_is_full()
    {
        var provider = Provider();
        var (s, ids) = NearFutureReactorTests.Fly(provider, "fuelTank", "KKAOSS_Fuelcell_Tank");
        var (conv, _) = FuelCell(provider);
        // The fuel cell holds its full 250 charge; the pod's 50 is drained, so the craft has 250 of 300 (under the recipe's 95 % fill).
        SetCharge(s, id => id.StartsWith("KKAOSS", StringComparison.Ordinal) ? 250 : 0);
        var window = s.GetAvailableActions(0, ids[1]);
        var start = window.First(a => a.ActionId.EndsWith(":e:StartResourceConverter", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, ids[1], start.ActionId));
        var (lf0, ox0, ec0) = (Sum(s, "LiquidFuel"), Sum(s, "Oxidizer"), Sum(s, "ElectricCharge"));
        var cellCharge0 = s.World.Vessels[0].Inventory!.Tanks.Single(t => t.Definition.Name == "ElectricCharge" && t.OwnerPartInstanceId!.StartsWith("KKAOSS", StringComparison.Ordinal)).Amount;
        const double seconds = 1;
        Step(s, seconds);
        var made = Sum(s, "ElectricCharge") - ec0;
        var cellCharge = s.World.Vessels[0].Inventory!.Tanks.Single(t => t.Definition.Name == "ElectricCharge" && t.OwnerPartInstanceId!.StartsWith("KKAOSS", StringComparison.Ordinal)).Amount;
        _out.WriteLine($"{seconds} s: status '{Status(conv)}', LF used {lf0 - Sum(s, "LiquidFuel"):F5}, Ox used {ox0 - Sum(s, "Oxidizer"):F5}, craft EC made {made:F4}, fuel cell EC {cellCharge0:F3} -> {cellCharge:F3}");
        Assert.Equal("100% load", Status(conv));
        Assert.Equal(0.02025 * seconds, lf0 - Sum(s, "LiquidFuel"), 0.02025 * seconds * 0.01);
        Assert.Equal(0.02475 * seconds, ox0 - Sum(s, "Oxidizer"), 0.02475 * seconds * 0.01);
        Assert.Equal(18 * seconds, made, 18 * seconds * 0.01);
        Assert.Equal(cellCharge0, cellCharge, 1e-9); // the charge went to the pod's tank, the fuel cell's stayed full
        Assert.Equal(0, _exceptions);
    }
}
