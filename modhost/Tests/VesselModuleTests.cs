// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1624: a mod's vessel modules are added to the stand-in vessels of a flight. Dynamic Battery Storage's <c>VesselDataManager</c> builds its
/// electrical data in its own <c>FixedUpdate</c> once its vessel is the active, loaded one in the flight scene (the mod's published source, MIT), so
/// <c>Ready</c> true and <c>ElectricalData</c> set prove the module was added, enabled and ticked against the flight's vessel and parts.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class VesselModuleTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical" };

    private readonly ITestOutputHelper _out;

    public VesselModuleTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void Dynamic_Battery_Storage_vessel_data_is_built_in_flight()
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "DynamicBatteryStorage", "NearFutureElectrical" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(t.Split('\n')[0]); },
        };
        var (s, _) = NearFutureReactorTests.Fly(p, "capacitor-0625");
        for (var i = 0; i < 5; i++)
            s.Step(0.02);
        var world = p.World!;
        var vessel = FlightGlobals.ActiveVessel;
        Assert.NotNull(vessel);
        var types = world.Runtime is null ? 0 : p.Loader!.VesselModules.Count;
        _out.WriteLine($"vessel module classes: {types} ({string.Join(", ", p.Loader!.VesselModules.Select(t => t.Name))})");
        var manager = NativeWorld.VesselModuleOf(vessel, "VesselDataManager");
        Assert.NotNull(manager);
        Assert.True(manager!.enabled);
        var ready = (bool)manager.GetType().GetProperty("Ready")!.GetValue(manager)!;
        var data = manager.GetType().GetProperty("ElectricalData")!.GetValue(manager);
        _out.WriteLine($"Ready {ready}, ElectricalData {(data is null ? "null" : data.GetType().Name)}, parts {vessel.Parts.Count}");
        foreach (var e in exceptions)
            _out.WriteLine("exception: " + e);
        Assert.True(ready);
        Assert.NotNull(data);
        Assert.Empty(exceptions);

        // Plan 1624 goal 3: the flight gives the bodies' air, so a mod reads our pressure and temperature at the pad.
        var body = vessel.mainBody;
        _out.WriteLine($"{body.bodyName}: {body.GetPressure(0):F3} kPa, {body.GetTemperature(0):F2} K at sea level; {body.GetPressure(80000):F5} kPa at 80 km");
        Assert.InRange(body.GetPressure(0), 95.0, 110.0);
        Assert.InRange(body.GetTemperature(0), 250.0, 320.0);
        Assert.Equal(0.0, body.GetPressure(1e6), 9);
        GC.KeepAlive(s);
    }

    /// <summary>
    /// Plan 1625: with only Dynamic Battery Storage (no part of the craft has a DLL module) the flight still steps the vessel whole: every part is in the
    /// stand-in vessel with its own resources, the vessel module builds its data from them, and its saved node goes into the vessel's save.
    /// </summary>
    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void A_vessel_without_dll_parts_is_stepped_whole_and_its_modules_saved()
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "DynamicBatteryStorage" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(t.Split('\n')[0]); },
        };
        var (s, _) = NearFutureReactorTests.Fly(p, "batteryBankMini", "batteryPack");
        for (var i = 0; i < 5; i++)
            s.Step(0.02);
        Assert.True(((IExternalModuleProvider)p).WantsWholeVessels);
        Assert.Equal(0, s.ExternalPartCount);
        var vessel = FlightGlobals.ActiveVessel;
        Assert.NotNull(vessel);
        var simParts = s.World.Vessels[0].AssemblyParts!.Count;
        var ec = vessel.Parts.Sum(x => x.Resources.Get("ElectricCharge")?.maxAmount ?? 0.0);
        var simEc = s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == "ElectricCharge").Sum(t => t.MaxAmount);
        _out.WriteLine($"stand-in parts {vessel.Parts.Count} of {simParts}: {string.Join(", ", vessel.Parts.Select(x => x.partInfo.name))}; EC max {ec} of {simEc}");
        Assert.Equal(simParts, vessel.Parts.Count);
        Assert.Equal(simEc, ec, 6);
        var manager = NativeWorld.VesselModuleOf(vessel, "VesselDataManager")!;
        Assert.True((bool)manager.GetType().GetProperty("Ready")!.GetValue(manager)!);
        foreach (var e in exceptions)
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
        // The vessel modules' save is kept with the vessel (a VESSELMODULES node, one child per module).
        var states = s.World.Vessels[0].ExternalModuleStates;
        Assert.NotNull(states);
        Assert.True(states!.TryGetValue(ExternalModules.VesselStateKey, out var saved));
        _out.WriteLine("saved: " + saved!.Replace("\n", " | "));
        Assert.Contains(NativeModuleProvider.VesselModulesNode, saved);
        Assert.Contains("VesselDataManager", saved);
        GC.KeepAlive(s);
    }

    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void The_game_state_reaches_the_mods()
    {
        var p = CorpusCopy.Provider(new[] { "DynamicBatteryStorage" });
        IExternalModuleProvider asProvider = p;
        asProvider.SupplyGameState("career-7", true);
        Assert.Equal("career-7", HighLogic.SaveFolder);
        Assert.True(MapView.MapIsEnabled);
        asProvider.SupplyGameState(null, false);
        Assert.Equal("default", HighLogic.SaveFolder);
        Assert.False(MapView.MapIsEnabled);
    }

    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void The_editor_scene_lists_the_bodies_and_their_air()
    {
        var root = ModTier.RootRequired(Needs);
        var p = CorpusCopy.Provider(new[] { "DynamicBatteryStorage" });
        var text = Periapsis.Sim.Presentation.BootstrapData.Fresh(root, parallel: false).Bodies.OrThrow().Value!.ConfigText;
        var catalogue = Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text);
        var home = catalogue.Bodies[Periapsis.Sim.Presentation.FlightSessionBootstrap.HomeBodyId].Name;
        IExternalModuleProvider asProvider = p;
        asProvider.SupplySceneBodies(ExternalSceneBodies.From(catalogue, home));
        asProvider.SupplyAtmosphere(ExternalSceneBodies.Atmosphere(catalogue));
        p.EnterScene(ExternalScene.Editor);
        var bodies = FlightGlobals.fetch.bodies;
        _out.WriteLine($"{bodies.Count} bodies of {catalogue.Bodies.Count}: {string.Join(", ", bodies.Select(b => b.bodyName))}");
        Assert.Equal(catalogue.Bodies.Count, bodies.Count);
        var homeBody = bodies.Single(b => b.bodyName == home);
        _out.WriteLine($"home {home}: {homeBody.GetPressure(0):F3} kPa, {homeBody.GetTemperature(0):F2} K");
        Assert.InRange(homeBody.GetPressure(0), 95.0, 110.0);
    }
}
