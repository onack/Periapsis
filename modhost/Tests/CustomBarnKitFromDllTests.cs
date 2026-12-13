// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1660: the building-levels mod (CustomBarnKit.dll) binds whole and its space-centre addon puts its own career-variables subclass in place of the
/// stand-in's instance, with no exception thrown through its code.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class CustomBarnKitFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ModuleManager.4.2.3.dll", "CustomBarnKit" };

    private readonly ITestOutputHelper _out;

    public CustomBarnKitFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("ModuleManager.4.2.3.dll", "CustomBarnKit")]
    public void The_space_centre_runs_the_mods_own_career_variables()
    {
        var exceptions = new List<string>();
        var provider = CorpusCopy.Provider(new[] { "ModuleManager.4.2.3.dll", "CustomBarnKit" });
        provider.Log = (k, t) =>
        {
            if (k == "Exception" && t.Contains("at CustomBarnKit.", StringComparison.Ordinal))
                exceptions.Add(string.Join(" | ", t.Split('\n').Take(6)));
        };
        ModBundleTests.SupplyBodies(provider);
        foreach (var scene in new[] { ExternalScene.MainMenu, ExternalScene.SpaceCentre })
        {
            provider.EnterScene(scene);
            for (var i = 0; i < 5; i++)
                provider.SceneStep(0.02);
        }
        var instance = GameVariables.Instance;
        _out.WriteLine("instance " + instance?.GetType().FullName);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        Assert.Contains(provider.SceneAddons, a => a.GetType().FullName == "CustomBarnKit.CustomBarnKit");
        Assert.Equal("CustomBarnKit.CustomGameVariables", instance?.GetType().FullName);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1898: the mod's addon finds the space centre's stand-in buildings and sets their level costs from its config (default.cfg: each building three
    /// levels; VAB and SPH 56000 / 225000 / 845000, pad and runway and astronauts and mission 19000 / 75000 / 282000, tracking and administration
    /// 38000 / 150000 / 563000, research 113000 / 451000 / 1690000). The career reads them back.
    /// </summary>
    [ModFact("ModuleManager.4.2.3.dll", "CustomBarnKit")]
    public void The_space_centre_buildings_take_the_mods_prices()
    {
        var provider = CorpusCopy.Provider(new[] { "ModuleManager.4.2.3.dll", "CustomBarnKit" });
        ModBundleTests.SupplyBodies(provider);
        ((IExternalModuleProvider)provider).SupplyCareer(new ExternalCareer(true, 1000, 0, 0, Array.Empty<(string, string, bool)>()));
        foreach (var scene in new[] { ExternalScene.MainMenu, ExternalScene.SpaceCentre })
        {
            provider.EnterScene(scene);
            for (var i = 0; i < 5; i++)
                provider.SceneStep(0.02);
        }
        var costs = ((IExternalFacilityLevels)provider).FacilityCosts();
        Assert.NotNull(costs);
        Assert.Equal(9, costs!.Count);
        Assert.Equal(new double[] { 56000, 225000, 845000 }, costs["VehicleAssemblyBuilding"]);
        Assert.Equal(new double[] { 56000, 225000, 845000 }, costs["SpaceplaneHangar"]);
        Assert.Equal(new double[] { 19000, 75000, 282000 }, costs["LaunchPad"]);
        Assert.Equal(new double[] { 19000, 75000, 282000 }, costs["Runway"]);
        Assert.Equal(new double[] { 19000, 75000, 282000 }, costs["AstronautComplex"]);
        Assert.Equal(new double[] { 19000, 75000, 282000 }, costs["MissionControl"]);
        // The first three are CBK's; the fourth level is the install's OPM patch (levels = 4, upgrades ... 2185000), which the mod applies.
        Assert.Equal(new double[] { 38000, 150000, 563000, 2185000 }, costs["TrackingStation"]);
        Assert.Equal(new double[] { 38000, 150000, 563000 }, costs["Administration"]);
        Assert.Equal(new double[] { 113000, 451000, 1690000 }, costs["ResearchAndDevelopment"]);
    }

    /// <summary>
    /// Plan 2160: the limits the mod's career-variables subclass answers per level (default.cfg: part count 30 / 255 / none, craft mass 18 / 140 / none, pad size
    /// 15 x 20 x 15 and 28 x 36 x 28 then none, crew 5 / 12 / none, active contracts 2 / 7 / none) come back as limit rows; a stat the mod does not override is not listed.
    /// </summary>
    [ModFact("ModuleManager.4.2.3.dll", "CustomBarnKit")]
    public void The_mods_limits_come_back_as_rows()
    {
        var provider = CorpusCopy.Provider(new[] { "ModuleManager.4.2.3.dll", "CustomBarnKit" });
        ModBundleTests.SupplyBodies(provider);
        ((IExternalModuleProvider)provider).SupplyCareer(new ExternalCareer(true, 1000, 0, 0, Array.Empty<(string, string, bool)>()));
        foreach (var scene in new[] { ExternalScene.MainMenu, ExternalScene.SpaceCentre })
        {
            provider.EnterScene(scene);
            for (var i = 0; i < 5; i++)
                provider.SceneStep(0.02);
        }
        var rows = ((IExternalFacilityLevels)provider).FacilityLimitRows();
        Assert.NotNull(rows);
        foreach (var r in rows!)
            _out.WriteLine($"{r.Building} L{r.Level} {r.Key} = {(r.Value is { } v ? v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "no limit")}");
        double?[] Of(string building, string key) =>
            rows.Where(r => r.Building == building && r.Key == key).OrderBy(r => r.Level).Select(r => r.Value).ToArray();
        Assert.Equal(new double?[] { 30, 255, null }, Of("VehicleAssemblyBuilding", "maxParts"));
        Assert.Equal(new double?[] { 30, 255, null }, Of("SpaceplaneHangar", "maxParts"));
        Assert.Equal(new double?[] { 18, 140, null }, Of("LaunchPad", "maxMassTonnes"));
        Assert.Equal(new double?[] { 20, 36, null }, Of("LaunchPad", "maxHeightMetres"));
        Assert.Equal(new double?[] { 5, 12, null }, Of("AstronautComplex", "maxCrew"));
        Assert.Equal(new double?[] { 2, 7, null }, Of("MissionControl", "maxContracts"));
        // Not overridden by the mod: left to the career's own table.
        Assert.Empty(Of("TrackingStation", "maneuverNodes"));
    }

    /// <summary>
    /// Plan 2160, through the career's rules, with the axis order of plan 2179: the mod's runway at level 1 is width 15, length 20, height 15 (its vector
    /// 15, 20, 15 read as x, y, z), the same as the stock table. An 18 m craft is allowed by the mod's rows; a 21 m one is refused.
    /// </summary>
    [ModFact("ModuleManager.4.2.3.dll", "CustomBarnKit")]
    public void The_career_allows_an_18m_runway_craft_and_refuses_a_21m_one_with_the_mods_rows()
    {
        var provider = CorpusCopy.Provider(new[] { "ModuleManager.4.2.3.dll", "CustomBarnKit" });
        ModBundleTests.SupplyBodies(provider);
        ((IExternalModuleProvider)provider).SupplyCareer(new ExternalCareer(true, 1000, 0, 0, Array.Empty<(string, string, bool)>()));
        foreach (var scene in new[] { ExternalScene.MainMenu, ExternalScene.SpaceCentre })
        {
            provider.EnterScene(scene);
            for (var i = 0; i < 5; i++)
                provider.SceneStep(0.02);
        }
        var state = new Periapsis.Sim.Career.CareerState { Funds = 1000 };
        var funds = new Periapsis.Sim.Career.FundsAccount(state, () => Periapsis.Sim.Career.DifficultyPresets.ForMode("Career"));
        var levels = new Periapsis.Sim.Career.FacilityLevels("Career", state, 1, Periapsis.Sim.Career.FacilityPrices.None, funds, null, Periapsis.Sim.Career.FacilityLimitsTable.Default);
        foreach (var building in Periapsis.Sim.Career.FacilityBuildings.All)
            levels.SetLevel(building, 1);
        var craft18 = new Periapsis.Sim.Career.CraftLimitStats(10, 5.0, (Width: 10.0, Height: 10.0, Length: 18.0));
        var craft21 = new Periapsis.Sim.Career.CraftLimitStats(10, 5.0, (Width: 10.0, Height: 10.0, Length: 21.0));
        string? Refusal(Periapsis.Sim.Career.CraftLimitStats stats) => Periapsis.Sim.Career.FacilityLimitRules.LaunchRefusal(levels, Periapsis.Sim.Career.FacilityBuildings.Sph, Periapsis.Sim.Career.FacilityBuildings.Runway, stats);

        levels.ReplaceLimitRows(((IExternalFacilityLevels)provider).FacilityLimitRows());
        var refused18 = Refusal(craft18);
        var refused21 = Refusal(craft21);
        _out.WriteLine($"18 m: {refused18 ?? "allowed"}; 21 m: {refused21 ?? "allowed"}");
        Assert.Null(refused18);
        Assert.NotNull(refused21);
        Assert.Contains("21", refused21);
        Assert.Contains("20", refused21);
    }
}
