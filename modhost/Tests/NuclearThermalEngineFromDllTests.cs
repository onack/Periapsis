// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// The nuclear thermal engine pack (its folder <c>KerbalAtomics</c>: configs and models, no DLL) with the cryogenic tank pack (<c>CryoTanks</c>, whose
/// <c>SimpleBoiloff.dll</c> runs on the native host) and B9 Part Switch (the tanks' fuel subtypes). A pod, a 1.25 m liquid hydrogen tank
/// (<c>hydrogen-125-1</c>) and the 1.25 m solid-core engine (<c>ntr-sc-125-1</c>: 67 kN in vacuum, Isp 950 s vacuum and 190 s at 1 atm on hydrogen;
/// 160 kN and 530/145 s in its oxidiser-augmented mode; a generator of 2 charge/s and an alternator of -2) on the pad.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class NuclearThermalEngineFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KerbalAtomics", "CryoTanks", "B9PartSwitch", "DeployableEngines" };

    private readonly ITestOutputHelper _out;

    /// <summary>The catalogue is read with these mods only (plan 2360): with every corpus mod, another mod's patches (the life-support mod's planner
    /// module, its tank subtypes) changed the parts while the host ran only this pack's DLLs.</summary>
    private readonly ModSelectionScope _mods = ModSelectionScope.Set(new Periapsis.Data.Content.ModSet(Needs.Append("CommunityResourcePack")));

    public NuclearThermalEngineFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        ExternalModules.Provider = null;
        _mods.Dispose();
    }

    private const string Engine = "ntr-sc-125-1_300";

    /// <summary>The hydrogen density of the resource pack, kg per unit.</summary>
    private const double HydrogenKgPerUnit = 0.07085;

    private static bool HasPacks() => ModTier.Root(Needs) is { } root
        && Directory.Exists(Path.Combine(root, "GameData", "KerbalAtomics")) && Directory.Exists(Path.Combine(root, "GameData", "CryoTanks"));

    /// <summary>The tank in its default subtype (hydrogen and oxidiser).</summary>
    private const string Craft = "ship = NTR Test\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = hydrogen-125-1_200\n\tattN = bottom,hydrogen-125-1_200_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = hydrogen-125-1_200\n\tpos = 0,-2.4,0\n\trot = 0,0,0,1\n\tlink = ntr-sc-125-1_300\n\tattN = top01,mk1pod.v2_100_0|0|0\n\tattN = bottom01,ntr-sc-125-1_300_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = ntr-sc-125-1_300\n\tpos = 0,-5.96,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,hydrogen-125-1_200_0|0|0\n}\n\n";

    /// <summary>The same craft with the pod's charge empty and the tank switched to its hydrogen-only subtype.</summary>
    private static readonly string Lh2Craft = Craft
        .Replace("\tlink = hydrogen-125-1_200\n", "\tlink = hydrogen-125-1_200\n\tRESOURCE\n\t{\n\t\tname = ElectricCharge\n\t\tamount = 0\n\t\tmaxAmount = 50\n\t}\n")
        .Replace("\tlink = ntr-sc-125-1_300\n", "\tlink = ntr-sc-125-1_300\n\tMODULE\n\t{\n\t\tname = ModuleB9PartSwitch\n\t\tmoduleID = fuelSwitch\n\t\tcurrentSubtype = LH2\n\t}\n");

    private (DemoFreePlaySession Session, NativeModuleProvider Provider, List<string> Exceptions) Fly(string craftText, params string[] mods)
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(mods), CorpusCopy.Folders(mods, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(t.Split('\n')[0]); },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "ntr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "v.craft");
        File.WriteAllText(craft, craftText);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
        s.Step(0.02);
        return (s, provider, exceptions);
    }

    private static double Amount(DemoFreePlaySession s, string resource) =>
        s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private void Report(List<string> exceptions)
    {
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("  EXC " + e);
    }

    [ModFact("KerbalAtomics", "CryoTanks", "B9PartSwitch", "DeployableEngines")]
    public void Every_part_of_the_packs_loads_and_only_dll_or_effect_modules_are_left_to_others()
    {
        if (!HasPacks())
            return;
        var cat = InstallDataCache.For(ModTier.RootRequired(Needs)).Parts.Value!;
        var parts = cat.ByName.Values.Where(p => p.SourceNode.SourceFile is { } f && (f.StartsWith("KerbalAtomics/", StringComparison.Ordinal) || f.StartsWith("CryoTanks/", StringComparison.Ordinal))).ToList();
        // Modules a host DLL of the mod set runs (TweakScale, the aerodynamics mod, the boil-off DLL, the deployable engines), and the throttle-effects
        // driver of the heat glow (a stock class no stock part uses; inert here, the glow is not driven).
        var allowed = new HashSet<string>(StringComparer.Ordinal)
            { "TweakScale", "GeometryPartModule", "FARAeroPartModule", "FARPartModule", "ModuleCryoTank", "ModuleDeployableEngine", "FXModuleThrottleEffects" };
        foreach (var p in parts)
            _out.WriteLine($"{p.Name}: inert [{string.Join(",", cat.Modules.UnsupportedOf(p))}]");
        Assert.Equal(8, parts.Count(p => p.SourceNode.SourceFile!.StartsWith("KerbalAtomics/", StringComparison.Ordinal)));
        Assert.Equal(15, parts.Count(p => p.SourceNode.SourceFile!.StartsWith("CryoTanks/", StringComparison.Ordinal)));
        Assert.All(parts, p => Assert.All(cat.Modules.UnsupportedOf(p), m => Assert.Contains(m, allowed)));
        // The plume modules of the effects mod are gated on it (not installed), so no part carries one.
        Assert.DoesNotContain(parts, p => ModuleSupport.ModuleNamesOf(p).Contains("ModuleWaterfallFX"));
        // The pack's hydrogen engines keep their hydrogen propellant (the liquid-fuel fallback patch is for a set without the tank pack).
        var engine = cat.ByName["ntr-sc-125-1"].SourceNode.Nodes.First(n => n.Name == "MODULE" && n.GetValues("name")[0] == "ModuleEnginesFX");
        Assert.Equal("LqdHydrogen", engine.Nodes.First(n => n.Name == "PROPELLANT").GetValues("name")[0]);
    }

    [ModFact("KerbalAtomics", "CryoTanks", "B9PartSwitch", "DeployableEngines")]
    public void The_hydrogen_tank_is_cooled_by_the_reactor_charge_and_boils_off_at_its_config_rate_without_it()
    {
        if (!HasPacks())
            return;
        var (s, provider, exceptions) = Fly(Lh2Craft, "B9PartSwitch", "CryoTanks", "DeployableEngines");
        Assert.Equal(6000.0, Amount(s, "LqdHydrogen"), 6);
        Assert.Equal(0.0, Amount(s, "Oxidizer"), 9);
        var cryo = provider.World!.Vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules.Cast<PartModule>()).First(m => m.GetType().Name == "ModuleCryoTank");
        object? Field(string n) => cryo.GetType().GetField(n)?.GetValue(cryo);

        // Cooling on: 0.05 charge/s per 1000 units of the tank's 6000 (0.3/s), paid from the reactor's generator; nothing boils off.
        Run(s, 2);
        var h = Amount(s, "LqdHydrogen");
        var e = Amount(s, "ElectricCharge");
        Run(s, 2);
        var coolingCost = Convert.ToDouble(Field("currentCoolingCost"));
        var cooledCharge = (Amount(s, "ElectricCharge") - e) / 2;
        _out.WriteLine($"cooled: LH2 {Amount(s, "LqdHydrogen") - h:F6} in 2 s, charge {cooledCharge:F3}/s, cooling cost {coolingCost:F3}/s");
        Assert.Equal(h, Amount(s, "LqdHydrogen"), 9);
        Assert.Equal(0.3, coolingCost, 3);
        Assert.Equal(false, Field("BoiloffOccuring"));

        // Cooling off: 0.05 % an hour of 6000 units is 3 units an hour (0.05 a minute); the charge the cooling took comes back.
        cryo.GetType().GetField("CoolingEnabled")!.SetValue(cryo, false);
        Run(s, 2);
        h = Amount(s, "LqdHydrogen");
        e = Amount(s, "ElectricCharge");
        Run(s, 10);
        var lostPerMinute = (h - Amount(s, "LqdHydrogen")) * 6;
        var freeCharge = (Amount(s, "ElectricCharge") - e) / 10;
        _out.WriteLine($"cooling off: LH2 lost {lostPerMinute:F4} u/min (config 0.05), charge {freeCharge:F3}/s; status '{Field("BoiloffStatus")}'");
        Report(exceptions);
        Assert.Equal(true, Field("BoiloffOccuring"));
        Assert.InRange(lostPerMinute, 0.045, 0.055);
        Assert.Equal(coolingCost, freeCharge - cooledCharge, 2);
        Assert.Empty(exceptions);
    }

    [ModFact("KerbalAtomics", "CryoTanks", "B9PartSwitch", "DeployableEngines")]
    public void Without_the_boil_off_dll_the_hydrogen_does_not_boil_off()
    {
        if (!HasPacks())
            return;
        // Negative control of the boil-off: the same craft with the tank pack's DLL not loaded keeps every unit.
        var (s, provider, _) = Fly(Lh2Craft, "B9PartSwitch");
        Assert.DoesNotContain(provider.World!.Vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules.Cast<PartModule>()), m => m.GetType().Name == "ModuleCryoTank");
        var h = Amount(s, "LqdHydrogen");
        Run(s, 10);
        Assert.Equal(h, Amount(s, "LqdHydrogen"), 9);
    }

    [ModFact("KerbalAtomics", "CryoTanks", "B9PartSwitch", "DeployableEngines")]
    public void The_engine_burns_hydrogen_at_its_config_flow_and_isp_and_the_alternator_takes_back_the_reactor_charge()
    {
        if (!HasPacks())
            return;
        var (s, _, exceptions) = Fly(Lh2Craft, "B9PartSwitch", "CryoTanks", "DeployableEngines");
        Run(s, 4);
        var idleCharge = Amount(s, "ElectricCharge");
        Run(s, 1);
        idleCharge = Amount(s, "ElectricCharge") - idleCharge;
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        Run(s, 10); // the engine spools up (acceleration 0.6)
        var h = Amount(s, "LqdHydrogen");
        var e = Amount(s, "ElectricCharge");
        Run(s, 1);
        var flowKg = (h - Amount(s, "LqdHydrogen")) * HydrogenKgPerUnit;
        var burnCharge = Amount(s, "ElectricCharge") - e;
        var p = s.PrimaryAmbientPressureAtm;
        var isp = s.AppliedThrustNewtons / (flowKg * 9.80665);
        var nominalFlowKg = 67000 / (950 * 9.80665);
        var configIsp = 950 + (190 - 950) * p;
        _out.WriteLine($"burn at {p:F3} atm: thrust {s.AppliedThrustNewtons:F0} N, flow {flowKg:F3} kg/s (config {nominalFlowKg:F3}), Isp {isp:F1} s (config about {configIsp:F1}); " +
            $"charge idle {idleCharge:F3}/s, burning {burnCharge:F3}/s");
        Report(exceptions);
        Assert.Empty(exceptions);
        Assert.Equal(1.0, flowKg / nominalFlowKg, 1);
        Assert.InRange(isp / configIsp, 0.9, 1.1);
        // Idle the reactor's generator charges the craft (2/s less the cooling and the pod); at full thrust the alternator (-2) takes the 2 back.
        Assert.True(idleCharge > 1.0, "the idle reactor charges the craft");
        Assert.True(burnCharge < 0, "at full thrust the alternator takes the generator's charge back");
        Assert.InRange(burnCharge - idleCharge, -2.2, -1.8);
    }

    [ModFact("KerbalAtomics", "CryoTanks", "B9PartSwitch", "DeployableEngines")]
    public void The_oxidiser_augmented_mode_gives_its_own_thrust_and_draws_both_propellants()
    {
        if (!HasPacks())
            return;
        var (s, _, exceptions) = Fly(Craft, "B9PartSwitch", "CryoTanks", "DeployableEngines");
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        s.Step(0.02);
        Assert.Equal(67000.0, s.ThrustForceNewtons, 0);
        Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, Engine, DemoFreePlaySession.ActionToggleEngineMode));
        Assert.True(s.IsEngineSecondaryMode(DemoFreePlaySession.PrimaryVesselIndex, Engine));
        Assert.Equal(160000.0, s.ThrustForceNewtons, 0);
        Run(s, 10);
        var h = Amount(s, "LqdHydrogen");
        var o = Amount(s, "Oxidizer");
        Run(s, 1);
        var dh = h - Amount(s, "LqdHydrogen");
        var dox = o - Amount(s, "Oxidizer");
        _out.WriteLine($"augmented: thrust {s.AppliedThrustNewtons:F0} N at {s.PrimaryAmbientPressureAtm:F3} atm; LH2 {dh:F2} u/s, oxidiser {dox:F2} u/s (ratio {dh / dox:F2}, config 15)");
        Report(exceptions);
        Assert.Empty(exceptions);
        Assert.Equal(15.0, dh / dox, 0);
    }
}
