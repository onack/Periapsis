// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1392: crafts of Near Future parts that declare stock modules only (the 281 "A" parts of plan 1387) built as stacks, spawned on the pad and run for a few seconds with the throttle open,
/// checked by numbers against the part configs (thrust, fuel flow from thrust and Isp, mass from part masses and resource amounts). On the modded copy (<c>ModTier.Root</c>;
/// skipped without the Near Future folders).
/// </summary>
[Trait("Tier", "Install")]
public class ModNearFutureFlightTests
{
    private const double G0 = 9.80665;
    private readonly ITestOutputHelper _out;

    public ModNearFutureFlightTests(ITestOutputHelper output) => _out = output;

    private const string LaunchVehicles = "NearFutureLaunchVehicles";
    private const string Propulsion = "NearFuturePropulsion";
    private const string Exploration = "NearFutureExploration";

    private static string Root() => ModTier.RootRequired(LaunchVehicles, Propulsion);

    private static AttachmentNode Node(PartDefinition part, string key)
    {
        foreach (var n in part.GetAttachmentNodes())
            if (n.Key == key)
                return n;
        throw new InvalidOperationException($"{part.Name} has no {key}");
    }

    /// <summary>Stacks <paramref name="names"/> top to bottom (each on the one above's bottom node) and writes the craft file.</summary>
    private static string WriteStack(PartCatalogue catalogue, string folder, string title, params string[] names)
    {
        var draft = new EditorAssemblyDraft();
        var parts = names.Select(n => catalogue.ByName.TryGetValue(n, out var p) ? p : throw new InvalidOperationException("no part " + n)).ToList();
        var parent = draft.InsertRoot(parts[0].Name, Pose.Identity, massTonnes: parts[0].MassTonnes);
        for (var i = 1; i < parts.Count; i++)
            parent = draft.Attach(parent, Node(parts[i - 1], "node_stack_bottom"), parts[i].Name, Node(parts[i], "node_stack_top"), parts[i].MassTonnes);
        var path = Path.Combine(folder, title + ".craft");
        File.WriteAllText(path, EditorAssemblyDraftCraftWriter.Write(draft, catalogue, title).ToConfigString());
        return path;
    }

    private static double ResourceKg(PartDefinition part, IReadOnlyDictionary<string, double> densities, string? only = null)
    {
        var kg = 0.0;
        foreach (var r in part.SourceNode.Nodes.Where(n => n.Name == "RESOURCE"))
        {
            var name = r.GetValues("name")[0].Trim();
            if (only != null && name != only)
                continue;
            kg += double.Parse(r.GetValues("amount")[0], System.Globalization.CultureInfo.InvariantCulture) * (densities.TryGetValue(name, out var d) ? d : 0);
        }
        return kg;
    }

    private static string FreshFolder()
    {
        var folder = Path.Combine(TestTemp.Root, "periapsis-1392-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    /// Engine numbers from the part's own (patched) config: the first engines module's <c>maxThrust</c> (kN, the vacuum value), the Isp at pressure 0 and at 1 atm. The mass flow at full throttle
    /// is <c>maxThrust / (IspVac g0)</c> whatever the air, and the thrust in air is <c>maxThrust IspAir / IspVac</c> (the original game's rule, <c>docs/16</c>).
    /// </summary>
    private static (double ThrustKn, double IspVac, double IspAtm) EngineNumbers(PartDefinition engine)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var module = engine.SourceNode.Nodes.First(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } v && v[0].Trim().StartsWith("ModuleEngines", StringComparison.Ordinal));
        var thrust = double.Parse(module.GetValues("maxThrust")[0], inv);
        var keys = module.Nodes.First(n => n.Name == "atmosphereCurve").GetValues("key").Select(k => k.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        double At(double pressure) => keys.Where(t => double.Parse(t[0], inv) == pressure).Select(t => double.Parse(t[1], inv)).First();
        return (thrust, At(0), At(1));
    }

    private sealed record Burn(double ThrustN, double FlowKgPerS, double MassBeforeKg, double MassAfterKg, double ClimbMetres, double EcUnitsUsed);

    /// <summary>Spawns the craft on the pad, settles one second, opens the throttle with a stage press and runs <paramref name="seconds"/>.</summary>
    private Burn Fly(string root, string craft, string[] propellants, double seconds, out DemoFreePlaySession session)
    {
        var flown = FlySession(root, craft, propellants, seconds);
        session = flown.Session;
        return flown.Burn;
    }

    private (Burn Burn, DemoFreePlaySession Session) FlySession(string root, string craft, string[] propellants, double seconds)
    {
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), CraftPath = craft, RequestRunway = false, SpawnOnPad = true,
        });
        var session = result.Session;
        const double dt = 1.0 / 60.0;
        for (var i = 0; i < 60; i++)
            session.Step(dt);
        session.TryGetPrimaryRelativeState(out var s0, out _);
        var r0 = s0.Position.Magnitude;
        double Mass() => session.PrimaryInventory!.TotalMassKg;
        double Prop() => propellants.Sum(p => session.PrimaryInventory!.PropellantMass(p));
        var m0 = Mass();
        var p0 = Prop();
        double thrustSum = 0;
        var thrustSamples = 0;
        double Ec() => session.PrimaryInventory!.Tanks.Where(t => t.Definition.Name == "ElectricCharge").Sum(t => t.Amount);
        double mAt1 = 0, pAt1 = 0, climb = 0, ecAt1 = 0;
        for (var i = 0; i < (int)(seconds * 60); i++)
        {
            session.SetControls(new FlightControls(1.0, session.CurrentControls.Attitude, 0, 0, 0, StageRequested: i == 0));
            session.Step(dt);
            if (i == 59)
            {
                ecAt1 = Ec();
                mAt1 = Mass();
                pAt1 = Prop();
            }
            if (i >= 60)
            {
                thrustSum += session.AppliedThrustNewtons;
                thrustSamples++;
            }
        }
        session.TryGetPrimaryRelativeState(out var s1, out _);
        climb = s1.Position.Magnitude - r0;
        var mEnd = Mass();
        var pEnd = Prop();
        var window = seconds - 1.0;
        var flow = (pAt1 - pEnd) / window;
        _out.WriteLine($"  propellant {p0:F1} -> {pEnd:F1} kg, mass {m0:F1} -> {mEnd:F1} kg, climb {climb:F1} m in {seconds:F0} s, mean thrust over the last {window:F0} s {thrustSum / System.Math.Max(1, thrustSamples) / 1000:F1} kN, flow {flow:G5} kg/s, electric charge used {ecAt1 - Ec():F2} units");
        return (new Burn(thrustSum / System.Math.Max(1, thrustSamples), flow, m0, mEnd, climb, ecAt1 - Ec()), session);
    }

    private static void ExpectChemical(Burn b, PartDefinition engine, double massKgExpected, double massKg, bool hop)
    {
        var (thrustKn, ispVac, ispAtm) = EngineNumbers(engine);
        var thrustExpected = thrustKn * 1000 * ispAtm / ispVac; // at 1 atm; the pad sits a little under that pressure
        Assert.InRange(b.ThrustN, thrustExpected * 0.97, thrustKn * 1000 * 1.001);
        var flowExpected = thrustKn * 1000 / (ispVac * G0);
        Assert.InRange(b.FlowKgPerS, flowExpected * 0.97, flowExpected * 1.03);
        Assert.InRange(b.MassBeforeKg, massKgExpected * 0.97, massKgExpected * 1.03);
        Assert.True(b.MassBeforeKg - b.MassAfterKg > 0, "the craft must lose mass while burning");
        if (hop)
            Assert.True(b.ClimbMetres > 5, $"the craft must lift off, climbed {b.ClimbMetres:F1} m");
    }

    private (PartCatalogue Catalogue, IReadOnlyDictionary<string, double> Densities) Load(string root)
    {
        var database = ConfigDatabase.ForInstall(root);
        return (PartCatalogue.FromDatabase(database).Catalogue, Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnit(database));
    }

    [ModTheory(LaunchVehicles, Propulsion, Exploration)]
    [InlineData("nflv-tank-rs84", "mk1pod_v2", "nflv-fueltank-5-4", "nflv-engine-rs84-1", true)]
    public void A_Near_Future_tank_and_engine_under_a_stock_pod_lifts_off_with_the_thrust_and_flow_of_its_config(string title, string pod, string tank, string engine, bool hop)
    {
        var root = Root();
        var (catalogue, densities) = Load(root);
        var folder = FreshFolder();
        var craft = WriteStack(catalogue, folder, title, pod, tank, engine);
        var e = catalogue.ByName[engine];
        var expected = new[] { pod, tank, engine }.Sum(n => (catalogue.ByName[n].MassTonnes ?? 0) * 1000 + ResourceKg(catalogue.ByName[n], densities, "LiquidFuel") + ResourceKg(catalogue.ByName[n], densities, "Oxidizer"));
        _out.WriteLine($"{title}: expected wet mass {expected:F0} kg (part masses plus LiquidFuel and Oxidizer), engine {EngineNumbers(e)}");
        var burn = Fly(root, craft, new[] { "LiquidFuel", "Oxidizer" }, 6.0, out _);
        ExpectChemical(burn, e, expected, burn.MassBeforeKg, hop);
    }

    /// <summary>
    /// The 52 against 49 of plan 1388: the harness counts a part when any module name starts with <c>ModuleB9</c>, the census when a module is named <c>ModuleB9PartSwitch</c>. The three extra
    /// parts carry another B9 module (<c>ModuleB9DisableTransform</c>) and no part switch.
    /// </summary>
    [ModFact(LaunchVehicles, Propulsion)]
    public void The_two_B9_counts_of_Launch_Vehicles_differ_by_the_parts_with_only_another_B9_module()
    {
        var root = Root();
        var (catalogue, _) = Load(root);
        var parts = catalogue.Parts.Where(p => p.SourceNode.SourceFile is { } s && s.StartsWith("NearFutureLaunchVehicles/", StringComparison.Ordinal)).ToList();
        var prefix = parts.Where(p => ModuleSupport.ModuleNamesOf(p).Any(n => n.StartsWith("ModuleB9", StringComparison.Ordinal))).ToList();
        var exact = parts.Where(p => ModuleSupport.ModuleNamesOf(p).Contains("ModuleB9PartSwitch")).ToList();
        var extra = prefix.Except(exact).Select(p => p.Name + " (" + string.Join(",", ModuleSupport.ModuleNamesOf(p).Where(n => n.StartsWith("ModuleB9", StringComparison.Ordinal))) + ")").ToList();
        _out.WriteLine($"Launch Vehicles: {parts.Count} parts; any ModuleB9* {prefix.Count}; ModuleB9PartSwitch {exact.Count}; extra: {string.Join(", ", extra)}");
        Assert.Equal(prefix.Count - exact.Count, extra.Count);
    }

    /// <summary>An ion engine of the Propulsion pack on a probe core, a battery and a xenon tank: the thrust is the config's, the xenon flow follows thrust over Isp, electric charge falls.</summary>
    [ModFact(LaunchVehicles, Propulsion, Exploration)]
    public void A_Near_Future_ion_probe_burns_xenon_and_charge_at_the_rate_of_its_config()
    {
        var root = Root();
        var (catalogue, densities) = Load(root);
        var folder = FreshFolder();
        var craft = WriteStack(catalogue, folder, "nf-ion-probe", "nfex-probe-chfr-1", "battery-125", "xenon-125-1", "ionXenon-0625-3");
        var engine = catalogue.ByName["ionXenon-0625-3"];
        var (thrustKn, ispVac, ispAtm) = EngineNumbers(engine);
        var xenonKg = ResourceKg(catalogue.ByName["xenon-125-1"], densities, "XenonGas");
        var ratio = double.Parse(engine.SourceNode.Nodes.First(n => n.Name == "MODULE" && n.GetValues("name")[0].Trim().StartsWith("ModuleEngines", StringComparison.Ordinal))
            .Nodes.First(n => n.Name == "PROPELLANT" && n.GetValues("name")[0].Trim() == "ElectricCharge").GetValues("ratio")[0], System.Globalization.CultureInfo.InvariantCulture);
        _out.WriteLine($"nf-ion-probe: engine {thrustKn} kN, Isp {ispVac} vacuum / {ispAtm} at 1 atm, xenon {xenonKg:F1} kg, {ratio:F2} charge units per xenon unit");
        var burn = Fly(root, craft, new[] { "XenonGas" }, 11.0, out _);
        // In air an ion engine is throttled by its own Isp curve (thrust = maxThrust IspAir / IspVac, about 1 % at the pad); the xenon flow stays the vacuum one.
        var airThrust = thrustKn * 1000 * ispAtm / ispVac;
        Assert.InRange(burn.ThrustN, airThrust * 0.9, airThrust * 3.0);
        var flowExpected = thrustKn * 1000 / (ispVac * G0);
        Assert.InRange(burn.FlowKgPerS, flowExpected * 0.9, flowExpected * 1.1);
        var xenonUnits = burn.FlowKgPerS * 10.0 / densities["XenonGas"];
        Assert.InRange(burn.EcUnitsUsed, xenonUnits * ratio * 0.9, xenonUnits * ratio * 1.1);
        Assert.True(burn.MassBeforeKg - burn.MassAfterKg > 0);
    }
}
