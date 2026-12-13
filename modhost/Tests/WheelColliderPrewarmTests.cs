// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2240: the wheel data lap reads the candidate parts' models ahead, on the thread pool (<see cref="NativeModuleProvider.PrewarmColliderWheels"/>).
/// The wheel specs it gives must be the ones the one-part-at-a-time path gives (<see cref="NativeModuleProvider.ColliderWheelOf"/>), field for field.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class WheelColliderPrewarmTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "Firespitter" };

    public void Dispose()
    {
        ExternalModules.Provider = null;
        WheelPartData.ColliderWheelSource = null;
        WheelPartData.ColliderWheelPrewarm = null;
    }

    [ModFact("Firespitter")]
    public void Prewarmed_wheel_specs_equal_the_sequential_ones()
    {
        var root = ModTier.RootRequired(Needs);
        using var _mods = ModSelectionScope.Set(ModSet.ParseArgument("Firespitter"));
        var parts = BootstrapData.Fresh(root, parallel: false).Parts.OrThrow().Value!.Parts;

        // The one-part-at-a-time path: the provider is asked for each part in turn, as the wheel data lap did before plan 2240.
        var sequential = WheelSpecsOf(parts, prewarm: false);
        // The prewarmed path: the same list is read ahead (the lap's own call of BuildByPartName) and then parsed.
        var prewarmed = WheelSpecsOf(parts, prewarm: true);

        Assert.True(sequential.Count > 0, "no part got a wheel collider spec: the comparison would prove nothing");
        Assert.Equal(sequential.Keys.OrderBy(k => k, StringComparer.Ordinal), prewarmed.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (key, spec) in sequential)
            Assert.Equal(Projection(spec), Projection(prewarmed[key]));
    }

    /// <summary>The wheel data of <paramref name="parts"/> through a fresh provider, with or without the read-ahead.</summary>
    private static Dictionary<string, WheelSpec> WheelSpecsOf(IReadOnlyList<PartDefinition> parts, bool prewarm)
    {
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "Firespitter" }, out var pluginRoot), pluginRoot);
        if (!prewarm)
            WheelPartData.ColliderWheelPrewarm = null;
        return new Dictionary<string, WheelSpec>(WheelPartData.BuildByPartName(parts), StringComparer.Ordinal);
    }

    /// <summary>The fields of a wheel spec that the sim reads, exact (the two paths run the same arithmetic on the same numbers).</summary>
    private static object? Projection(WheelSpec? s) => s is null
        ? null
        : (s.WheelName, s.RadiusMetres, s.SuspensionDistanceMetres, s.SpringRatio, s.DamperRatio, s.MaximumLoadTonnes, s.HasMotor, s.HasBrakes, s.Kind,
            s.ModelColliderName, s.SuspensionAxisLocal, s.SpinAboutZ, s.SpinScale);
}
