// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1615 item 1: the stock converter and core-heat stand-ins (<c>modhost/Stubs/Assembly-CSharp/Converters.cs</c>). First the stand-in
/// <c>ModuleResourceConverter</c> runs the stock fuel cell and is compared with our native port on the same craft (fuel and charge over ten seconds); then
/// Near Future Electrical's legacy fission reactor runs from NearFutureElectrical.dll on that base: its fuel use against the rate its config and power
/// setting give, its core warming, and its generator's charge.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class NearFutureReactorTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private int _exceptions;
    // Plan 2312: kept per mod set. A test that loads a different set (ModSelectionScope) must not leave its catalogue for the next one to read.
    private static BootstrapData? _data;
    private static string? _dataKey;

    public NearFutureReactorTests(ITestOutputHelper o) => _out = o;

    private static BootstrapData DataFor(string root)
    {
        var key = root + "|" + (ModSelection.Loaded?.ToText() ?? "*");
        if (_data is null || _dataKey != key)
        {
            _data = InstallData.Read(root);
            _dataKey = key;
        }
        return _data;
    }

    public void Dispose() => ExternalModules.Provider = null;

    private NativeModuleProvider Provider()
    {
        var p = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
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

    /// <summary>A pod with <paramref name="parts"/> stacked under it, flown on the pad; returns the session and each part's id.</summary>
    internal static (DemoFreePlaySession Session, string[] Ids) Fly(NativeModuleProvider? provider, params string[] parts)
    {
        var root = DMagicFromDllTests.ModRoot()!;
        ExternalModules.Provider = provider;
        var dir = Path.Combine(Path.GetTempPath(), "periapsis-1615-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "c.craft");
        var text = "ship = Converter Test\nversion = periapsis-test\ntype = VAB\n\n";
        var above = "mk1pod.v2_100";
        text += "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n" + (parts.Length > 0 ? "\tlink = " + parts[0] + "_200\n" : "") + "}\n\n";
        for (var i = 0; i < parts.Length; i++)
        {
            var me = parts[i] + "_" + (200 + i * 100);
            var below = i + 1 < parts.Length ? "\tlink = " + parts[i + 1] + "_" + (300 + i * 100) + "\n" : "";
            text += "PART\n{\n\tpart = " + me + "\n\tpos = 0," + (-0.8 * (i + 1)).ToString(System.Globalization.CultureInfo.InvariantCulture) + ",0\n\trot = 0,0,0,1\n" + below
                + "\tattN = top," + above + "_0|0|0\n}\n\n";
            above = me;
        }
        File.WriteAllText(craft, text);
        var data = DataFor(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Step(s, 0.1);
        var ids = parts.Select(p => s.World.Vessels[0].AssemblyParts!.First(a => a.PartName == p).PartInstanceId).ToArray();
        return (s, ids);
    }

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static double Sum(DemoFreePlaySession s, string resource) =>
        s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    /// <summary>Empties the vessel's charge so a converter has room to fill.</summary>
    private static void DrainCharge(DemoFreePlaySession s)
    {
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == "ElectricCharge" ? t.WithAmount(0) : t).ToArray()));
    }

    [ModCorpusFact]
    public void The_stand_in_converter_runs_the_stock_fuel_cell_like_the_native_port()
    {
        // ---- native port ----
        var (n, nIds) = Fly(null, "fuelTankSmallFlat", "FuelCell");
        DrainCharge(n);
        var before = (Lf: Sum(n, "LiquidFuel"), Ox: Sum(n, "Oxidizer"), Ec: Sum(n, "ElectricCharge"));
        Assert.Null(n.SetConverter(0, nIds[1], true));
        Step(n, 10);
        var port = (Lf: before.Lf - Sum(n, "LiquidFuel"), Ox: before.Ox - Sum(n, "Oxidizer"), Ec: Sum(n, "ElectricCharge") - before.Ec);

        // ---- stand-in base class through the layer ----
        var provider = Provider();
        provider.StandInStockModules.Add("ModuleResourceConverter");
        var (s, ids) = Fly(provider, "fuelTankSmallFlat", "FuelCell");
        Assert.Equal(1, s.ExternalPartCount);
        var window = s.GetAvailableActions(0, ids[1]);
        foreach (var a in window)
            _out.WriteLine($"  window {a.ActionId} '{a.Label}'");
        DrainCharge(s);
        var start = window.First(a => a.ActionId.EndsWith(":e:StartResourceConverter", StringComparison.Ordinal));
        var sb = (Lf: Sum(s, "LiquidFuel"), Ox: Sum(s, "Oxidizer"), Ec: Sum(s, "ElectricCharge"));
        Assert.Null(s.ExecuteAction(0, ids[1], start.ActionId));
        Step(s, 10);
        var dll = (Lf: sb.Lf - Sum(s, "LiquidFuel"), Ox: sb.Ox - Sum(s, "Oxidizer"), Ec: Sum(s, "ElectricCharge") - sb.Ec);
        foreach (var (label, value) in s.ExternalReadouts(0, ids[1]))
            _out.WriteLine($"  readout {label}: {value}");
        _out.WriteLine($"10 s: port LF {port.Lf:F5} Ox {port.Ox:F5} EC {port.Ec:F4}; stand-in LF {dll.Lf:F5} Ox {dll.Ox:F5} EC {dll.Ec:F4}");
        // Config: LF 0.0016875/s, Ox 0.0020625/s, EC 1.5/s. One tick of the press may fall either side of the window (0.02 s of 10).
        Assert.True(port.Ec > 10, "the port made charge");
        Assert.Equal(port.Lf, dll.Lf, port.Lf * 0.01);
        Assert.Equal(port.Ox, dll.Ox, port.Ox * 0.01);
        Assert.Equal(port.Ec, dll.Ec, port.Ec * 0.01);
        Assert.Equal(0, _exceptions);
    }

    [ModCorpusFact]
    public void The_legacy_fission_reactor_runs_from_its_dll_burns_fuel_at_its_rate_and_warms_its_core()
    {
        var provider = Provider();
        var (s, ids) = Fly(provider, "reactor-0625");
        var id = ids[0];
        var loader = provider.Loader!;
        _out.WriteLine($"loader: {loader.Modules.Count} part module classes; {loader.Failures.Count} type failures: " + string.Join("; ", loader.Failures.Select(f => f.Type + " (" + f.Reason + ")")));
        Assert.Contains("FissionReactor", loader.Modules.Keys);
        Assert.Contains("FissionGenerator", loader.Modules.Keys);
        Assert.Contains("ModuleCoreHeatNoCatchup", loader.Modules.Keys);
        Assert.Equal(1, s.ExternalPartCount);
        // The reactor's part is on one stand-in vessel; the editor's throwaway vessel can hold a copy of the same part, so look across them all.
        var holders = provider.World!.Vessels.SelectMany(v => v.parts)
            .Where(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "FissionReactor")).Distinct().ToList();
        _out.WriteLine($"parts carrying the reactor: {holders.Count}; vessels {string.Join(", ", provider.World.Vessels.Select(v => $"'{v.vesselName}' {v.parts.Count} parts"))}");
        Assert.Single(holders);
        var part = holders[0];
        foreach (var m in part.Modules)
            _out.WriteLine("  module " + m.GetType().FullName);
        var window = s.GetAvailableActions(0, id);
        foreach (var a in window)
            _out.WriteLine($"  window {a.ActionId} '{a.Label}'");
        var reactor = part.Modules.Cast<PartModule>().First(m => m.GetType().Name == "FissionReactor");
        var core = part.Modules.Cast<PartModule>().OfType<ModuleCoreHeat>().Single();
        float Field(string name) => Convert.ToSingle(reactor.GetType().GetField(name)!.GetValue(reactor));

        var u0 = Sum(s, "EnrichedUranium");
        var d0 = Sum(s, "DepletedFuel");
        var start = window.First(a => a.ActionId.EndsWith(":e:StartResourceConverter", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, id, start.ActionId));
        DrainCharge(s);
        var coreAtStart = core.CoreTemperature;
        const double seconds = 60;
        Step(s, seconds);
        var used = u0 - Sum(s, "EnrichedUranium");
        var made = Sum(s, "DepletedFuel") - d0;
        var power = Field("ActualPowerPercent") / 100.0;
        var expected = 0.000000239085 * power * seconds;
        foreach (var (label, value) in s.ExternalReadouts(0, id))
            _out.WriteLine($"  readout {label}: {value}");
        _out.WriteLine($"{seconds} s at {power:P0}: uranium used {used:E4} (config rate x power x time {expected:E4}), depleted made {made:E4}; core {coreAtStart:F1} -> {core.CoreTemperature:F1} K "
            + $"(part {part.temperature:F1} K); available power {Field("AvailablePower"):F3} kW; charge now {Sum(s, "ElectricCharge"):F3}");
        Assert.True(reactor.GetType().GetField("IsActivated")!.GetValue(reactor) is true);
        Assert.True(power > 0, "the reactor runs at a power setting");
        Assert.Equal(expected, used, expected * 0.02);
        Assert.Equal(used, made, used * 0.02);
        Assert.True(core.CoreTemperature > coreAtStart + 10, "the reactor's heat warms its core");
        Assert.True(Sum(s, "ElectricCharge") > 0.1, "the reactor's generator makes charge");
        Assert.Equal(0, _exceptions);
    }
}
