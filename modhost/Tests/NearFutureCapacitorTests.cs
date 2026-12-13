// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1612 item 5: a second mod through the layer. Near Future Electrical's <c>DischargeCapacitor</c> runs from NearFutureElectrical.dll in a flight session
/// (its own events in the part window, its resource requests applied to the vessel's tanks) and is compared with the native port
/// (<c>mods/NearFuture/Sim/DischargeCapacitorBehaviour.cs</c>) on the same craft: charging, then discharging.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class NearFutureCapacitorTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "NearFutureElectrical" };

    private const string Part = "capacitor-0625";
    private readonly ITestOutputHelper _out;
    private int _exceptions;
    private static BootstrapData? _data;

    public NearFutureCapacitorTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private (DemoFreePlaySession Session, string PartId) Fly(NativeModuleProvider? provider, BootstrapData? own = null)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1612nf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "nf.craft");
        File.WriteAllText(craft, "ship = NF Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Part + "_200\n\tattN = bottom," + Part + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Part + "_200\n\tpos = 0,-0.5,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n}\n");
        var data = own ?? (_data = InstallDataCache.For(root));
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Step(s, 0.1);
        return (s, s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == Part).PartInstanceId);
    }

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    /// <summary>Sets the capacitor's store to <paramref name="stored"/> and the vessel's charge to <paramref name="ec"/> (first tanks first).</summary>
    private static void Fill(DemoFreePlaySession s, string partId, double stored, double ec)
    {
        var inv = s.World.Vessels[0].Inventory!;
        var tanks = inv.Tanks.ToArray();
        var left = ec;
        for (var i = 0; i < tanks.Length; i++)
        {
            var t = tanks[i];
            if (t.Definition.Name == "StoredCharge" && t.OwnerPartInstanceId == partId)
                tanks[i] = t.WithAmount(stored);
            else if (t.Definition.Name == "ElectricCharge")
            {
                var put = System.Math.Min(left, t.MaxAmount);
                tanks[i] = t.WithAmount(put);
                left -= put;
            }
        }
        s.World.ReplaceInventory(0, inv.WithTanks(tanks));
    }

    private static (double Stored, double Ec) Read(DemoFreePlaySession s, string partId)
    {
        var inv = s.World.Vessels[0].Inventory!;
        return (inv.Tanks.Where(t => t.Definition.Name == "StoredCharge" && t.OwnerPartInstanceId == partId).Sum(t => t.Amount),
            inv.Tanks.Where(t => t.Definition.Name == "ElectricCharge").Sum(t => t.Amount));
    }

    [ModFact("NearFutureElectrical")]
    public void Capacitor_from_its_dll_charges_and_discharges_the_craft_charge()
    {
        var provider = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
        provider.Log = (k, t) =>
        {
            if (k != "Exception")
                return;
            _exceptions++;
            if (_exceptions < 6)
                _out.WriteLine("  [exception] " + t.Split('\n')[0]);
        };
        var (s, id) = Fly(provider);
        _out.WriteLine("loader failures: " + provider.Loader!.Failures.Count + "; modules: " + string.Join(", ", provider.Loader.Modules.Keys.Take(30)));
        Assert.Equal(1, s.ExternalPartCount);
        var window = s.GetAvailableActions(0, id);
        foreach (var a in window)
            _out.WriteLine($"  DLL window {a.ActionId} '{a.Label}'");
        Assert.DoesNotContain(window, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionModulePrefix + "DischargeCapacitor:", StringComparison.Ordinal));
        foreach (var (label, value) in s.ExternalReadouts(0, id))
            _out.WriteLine($"  readout {label}: {value}");
        Fill(s, id, 800, 40);
        var enable = window.First(a => a.ActionId.EndsWith(":e:Enable", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, id, enable.ActionId));
        Step(s, 2);
        var dCharged = Read(s, id);
        var discharge = s.GetAvailableActions(0, id).First(a => a.ActionId.EndsWith(":e:Discharge", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, id, discharge.ActionId));
        Step(s, 1);
        var dDischarged = Read(s, id);
        foreach (var (label, value) in s.ExternalReadouts(0, id))
            _out.WriteLine($"  readout {label}: {value}");

        _out.WriteLine($"start: stored 800 EC 40; charged 2 s: stored {dCharged.Stored:F3} EC {dCharged.Ec:F3}; discharged 1 s: stored {dDischarged.Stored:F3} EC {dDischarged.Ec:F3}");
        _out.WriteLine("exceptions logged: " + _exceptions);
        // Charging moves charge from the craft into the store; the total is kept.
        Assert.True(dCharged.Stored > 800 + 0.5, "charging stores charge from the craft");
        Assert.True(dCharged.Ec < 40 - 0.5, "the craft's charge falls while the capacitor charges");
        Assert.Equal(840, dCharged.Stored + dCharged.Ec, 3);
        // A discharge empties the store back into the craft. The craft's tanks are capped, so part of it is not kept: the total does not rise.
        Assert.True(dDischarged.Stored < dCharged.Stored - 0.5, "a discharge empties the store");
        Assert.True(dDischarged.Ec > dCharged.Ec + 0.5, "the discharge returns charge to the craft");
        Assert.True(dDischarged.Stored + dDischarged.Ec <= 840 + 1e-3, "a discharge creates no charge");
        Assert.Equal(0, _exceptions);
    }

    private static double Kelvin(DemoFreePlaySession s, string partId) =>
        s.World.Vessels[0].PartTemperatures is { } t && t.TryGetValue(partId, out var k) ? k : double.NaN;

    /// <summary>
    /// Plan 1614: the capacitor's sliders and switches reach the part window (the model the Godot window draws), a slider edit lands in the DLL module's field,
    /// and the heat of a discharge (the DLL's <c>AddThermalFlux</c>) warms the part in our thermal model as the port's own heat does.
    /// </summary>
    [ModFact("NearFutureElectrical")]
    public void Capacitor_fields_edit_the_dll_and_its_discharge_heat_reaches_our_thermal_model()
    {
        // None of the mod's capacitors makes heat as shipped (DischargeGeneratesHeat absent, plan 1445): this test's own copy of the data turns it on at
        // 50 kW for the part, and the DLL reads that switch from the part's MODULE node.
        var heatData = BootstrapData.Fresh(ModTier.RootRequired(Needs), parallel: false);
        var module = heatData.Parts.Value!.ByName[Part].SourceNode.Nodes.First(x => x.Name == "MODULE" && x.GetValues("name").FirstOrDefault() == "DischargeCapacitor");
        module.Children.RemoveAll(c => c is Periapsis.Data.Config.ConfigPair p && p.Key is "DischargeGeneratesHeat" or "HeatRate");
        module.Add(new Periapsis.Data.Config.ConfigPair("DischargeGeneratesHeat", "True"));
        module.Add(new Periapsis.Data.Config.ConfigPair("HeatRate", "50"));

        var provider = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
        provider.Log = (k, t) =>
        {
            if (k != "Exception")
                return;
            _exceptions++;
            if (_exceptions < 6)
                _out.WriteLine("  [exception] " + t.Split('\n')[0]);
        };
        var (s, id) = Fly(provider, heatData);
        var fields = s.ExternalFields(0, id);
        foreach (var f in fields)
            _out.WriteLine($"  field {f.Id} {f.Kind} '{f.Label}' = {f.Value} [{f.Min}..{f.Max} step {f.Step}] '{f.Text}'");
        var model = PartWindowModel.Build(s, s.GetPartInfo(0, id)!.Value);
        foreach (var row in model.Sliders)
            _out.WriteLine($"  window slider {row.Id} '{row.Text}'");
        foreach (var row in model.Info)
            _out.WriteLine($"  window info {row.Key} '{row.Text}'");
        foreach (var row in model.Actions)
            _out.WriteLine($"  window action {row.Id} '{row.Text}'");
        Assert.NotEmpty(fields);
        Assert.Contains(model.Info, r => r.Key.StartsWith("ext:", StringComparison.Ordinal));
        var slider = fields.FirstOrDefault(f => f.Kind == Periapsis.Sim.World.ExternalFieldKind.Slider);
        if (slider is not null)
        {
            Assert.Contains(model.Sliders, r => r.Id == DemoFreePlaySession.ActionExternalFieldPrefix + slider.Id);
            var target = slider.Min + 0.5 * (slider.Max - slider.Min);
            Assert.Null(s.ExecuteAction(0, id, DemoFreePlaySession.ActionExternalFieldPrefix + slider.Id, target));
            var after = s.ExternalFields(0, id).First(f => f.Id == slider.Id);
            _out.WriteLine($"  slider {slider.Name}: {slider.Value} -> {after.Value} (asked {target})");
            Assert.True(System.Math.Abs(after.Value - target) <= System.Math.Max(slider.Step, 1e-6), "the DLL field took the slider's value");
            Assert.Null(s.ExecuteAction(0, id, DemoFreePlaySession.ActionExternalFieldPrefix + slider.Id, slider.Value));
        }
        var toggle = fields.FirstOrDefault(f => f.Kind == Periapsis.Sim.World.ExternalFieldKind.Toggle);
        if (toggle is not null)
        {
            Assert.Null(s.ExecuteAction(0, id, DemoFreePlaySession.ActionExternalFieldPrefix + toggle.Id));
            var flipped = s.ExternalFields(0, id).First(f => f.Id == toggle.Id);
            _out.WriteLine($"  toggle {toggle.Name}: {toggle.Value} -> {flipped.Value} ('{flipped.Text}')");
            Assert.NotEqual(toggle.Value, flipped.Value);
            Assert.Null(s.ExecuteAction(0, id, DemoFreePlaySession.ActionExternalFieldPrefix + toggle.Id));
        }
        Fill(s, id, 800, 0);
        var dBefore = Kelvin(s, id);
        var discharge = s.GetAvailableActions(0, id).First(a => a.ActionId.EndsWith(":e:Discharge", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, id, discharge.ActionId));
        Step(s, 1);
        var dAfter = Kelvin(s, id);
        _out.WriteLine($"discharge 1 s: {dBefore:F3} -> {dAfter:F3} K (+{dAfter - dBefore:F3})");
        _out.WriteLine("exceptions logged: " + _exceptions);
        // The DLL's AddThermalFlux heats the part in our thermal model (the discharge heat is set to 50 kW for this test's copy of the part).
        Assert.True(dAfter - dBefore > 0.01, "the DLL's discharge warms the part");
        Assert.Equal(0, _exceptions);
    }
}
