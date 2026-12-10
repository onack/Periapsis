// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 456: an engine part's modules are read once per part definition (the thruster-group builder asked for every activated engine on every call and each answer parsed the
/// part's config again, 7 ms of a stage press on a 600-part craft). The cached answer is the answer a fresh parse gives, and one definition's answer is not another's.
/// </summary>
public class EngineSpecCache456Tests
{
    private static string Engine(string id, double thrust) => $@"
    MODULE
    {{
        name = ModuleEnginesFX
        engineID = {id}
        maxThrust = {thrust}
        PROPELLANT
        {{
            name = LiquidFuel
            ratio = 1
        }}
        atmosphereCurve
        {{
            key = 0 340
        }}
    }}";

    private static PartDefinition Part(string name, string body) =>
        PartDefinition.Parse($"PART\n{{\n    name = {name}\n{body}\n}}");

    [Fact]
    public void The_modes_of_a_part_are_read_once_and_equal_a_fresh_read()
    {
        var def = Part("cacheA", Engine("Only", 60));
        var first = EngineModes.ListModes(def);
        var second = EngineModes.ListModes(def);
        Assert.Same(first, second);
        Assert.Single(first);
        Assert.Equal(60, first[0].MaxThrustKiloNewtons, 1e-9);
        Assert.Equal(340, first[0].VacuumIspSeconds, 1e-9);

        // A definition made from the same text is a different part: it gets its own read, with the same numbers.
        var other = EngineModes.ListModes(Part("cacheA", Engine("Only", 60)));
        Assert.NotSame(first, other);
        Assert.Equal(first[0].MaxThrustKiloNewtons, other[0].MaxThrustKiloNewtons, 1e-9);
    }

    [Fact]
    public void Two_parts_keep_their_own_engines()
    {
        var small = Part("cacheSmall", Engine("S", 20));
        var big = Part("cacheBig", Engine("B", 200));
        Assert.True(DemoEngineModule.TryParseStockEngine(small, runningSecondary: false, out var s));
        Assert.True(DemoEngineModule.TryParseStockEngine(big, runningSecondary: false, out var b));
        Assert.Equal(20, s!.MaxThrustKiloNewtons, 1e-9);
        Assert.Equal(200, b!.MaxThrustKiloNewtons, 1e-9);
        // Asked again in the other order, the answers are the same.
        Assert.True(DemoEngineModule.TryParseStockEngine(big, runningSecondary: false, out var b2));
        Assert.True(DemoEngineModule.TryParseStockEngine(small, runningSecondary: false, out var s2));
        Assert.Same(b, b2);
        Assert.Same(s, s2);

        // The demo engine of a part is found once and is the same every time.
        var demo = Part("cacheDemo", @"
    MODULE
    {
        name = demo.engine
        isp = 321
        massFlow = 2.5
    }");
        Assert.True(DemoEngineModule.TryFindOnPart(demo, out var first));
        Assert.True(DemoEngineModule.TryFindOnPart(demo, out var second));
        Assert.Equal(321, first.IspSeconds, 1e-9);
        Assert.Equal(2.5, first.MassFlowKgPerSec, 1e-9);
        Assert.Equal(first.IspSeconds, second.IspSeconds, 1e-9);
        Assert.Equal(first.MassFlowKgPerSec, second.MassFlowKgPerSec, 1e-9);
        Assert.Equal(first.Resource, second.Resource);
    }

    [Fact]
    public void A_part_without_an_engine_module_has_no_modes_and_says_so_every_time()
    {
        var tank = Part("cacheTank", "    mass = 1");
        Assert.Empty(EngineModes.ListModes(tank));
        Assert.False(DemoEngineModule.TryParseStockEngine(tank, runningSecondary: false, out var spec));
        Assert.Null(spec);
        Assert.False(DemoEngineModule.TryParseStockEngine(tank, runningSecondary: true, out _));
        Assert.False(DemoEngineModule.TryFindOnPart(tank, out _));
    }
}
