// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1761: a part a mod resizes reports its size, mass and resource capacities back to the editor through the provider's
/// <see cref="IExternalModuleProvider.PartScale"/>; with no provider, or one that reports nothing, the config's numbers stand.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class ExternalPartScaleTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    private static PartDefinition Tank() => PartDefinition.Parse(@"
PART
{
    name = fuelTank
    mass = 0.25
    rescaleFactor = 1.25
    MODULE
    {
        name = TweakScale
        type = stack
        defaultScale = 1.25
    }
}");

    [Fact]
    public void Without_a_provider_no_part_reports_a_scale()
    {
        ExternalModules.Provider = null;
        Assert.Null(ExternalModules.PartScale(Tank(), null));

        // A provider that reports nothing leaves the config numbers.
        ExternalModules.Provider = new ScalingProvider(null);
        Assert.Null(ExternalModules.PartScale(Tank(), null));
    }

    [Fact]
    public void The_provider_scale_reaches_the_caller_with_the_part_and_its_modules()
    {
        var report = new ExternalPartScale(2.0, 2.0, new Dictionary<string, double> { ["LiquidFuel"] = 3200 });
        var provider = new ScalingProvider(report);
        ExternalModules.Provider = provider;
        var part = Tank();
        var modules = new List<Periapsis.Data.Config.ConfigNode>();
        var got = ExternalModules.PartScale(part, modules);
        Assert.Same(report, got);
        Assert.Same(part, provider.LastDefinition);
        Assert.Same(modules, provider.LastModules);

        // A scaled part reports its mass and capacities in the units the draft keeps: the mass the config's tonnes (the draft's MassTonnes), the capacity the resource's own units.
        var scaled = new ScalingProvider(new ExternalPartScale(2.0, 2.0, new Dictionary<string, double> { ["LiquidFuel"] = 3200 }))
            .PartScale(Tank(), null);
        Assert.NotNull(scaled);
        Assert.True(System.Math.Abs(scaled!.ScaleRatio - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(scaled.MassTonnes - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(scaled.ResourceMaxAmounts["LiquidFuel"] - 3200) < 1e-9);
    }

    private sealed class ScalingProvider : IExternalModuleProvider
    {
        private readonly ExternalPartScale? _report;

        public ScalingProvider(ExternalPartScale? report) => _report = report;

        public PartDefinition? LastDefinition { get; private set; }
        public IReadOnlyList<Periapsis.Data.Config.ConfigNode>? LastModules { get; private set; }

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules)
        {
            LastDefinition = definition;
            LastModules = craftModules;
            return _report;
        }
    }
}
