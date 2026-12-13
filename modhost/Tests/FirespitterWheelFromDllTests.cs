// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1799: a Firespitter wheel (FSwheel) with no stock wheel module takes its wheel from its model's WheelCollider. The biplane gear's spec is read
/// from the modded copy: its radius and travel from the file, and its suspension down along the part's -Z (the gear hangs down the part's Z axis).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FirespitterWheelFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "Firespitter" };

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("Firespitter")]
    public void Biplane_gear_wheel_collider_gives_its_wheel_spec()
    {
        var root = ModTier.RootRequired(Needs);
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "Firespitter" }, out var pluginRoot), pluginRoot);
        ExternalModules.Provider = provider; // plan 2255: the wheel hook reads the provider in use, as the head sets it (NativeModuleProvider.cs)
        using var _mods = ModSelectionScope.Set(ModSet.ParseArgument("Firespitter"));
        var data = BootstrapData.Fresh(root, parallel: false);
        var parts = data.Parts.OrThrow().Value!;
        Assert.True(parts.TryGet("FSbiplaneGear", out var gear));

        var supplies = provider.SuppliesModule("FSwheel");
        var mu = Path.Combine(root, "GameData", "Firespitter", "Parts", "Wheel", "FS_BiplaneGear", "model.mu");
        var extract = Periapsis.Data.Model.ModelExtractCache.ExtractFile(mu);
        static bool HasCollider(Periapsis.Data.Model.ObjectNode n) => n.WheelCollider is not null || n.Children.Any(HasCollider);
        Assert.True(supplies && HasCollider(extract.RootObject!), $"supplies {supplies} collider {HasCollider(extract.RootObject!)} root {extract.RootObject?.Name} children {extract.RootObject?.Children.Count}");
        var spec = provider.ColliderWheelOf(gear!);
        Assert.NotNull(spec);
        Assert.InRange(spec!.RadiusMetres, 0.54, 0.56);
        Assert.InRange(spec.SuspensionDistanceMetres, 0.054, 0.056);
        Assert.Equal(WheelKind.Motorized, spec.Kind);
        var down = spec.SuspensionAxisLocal!.Value;
        Assert.True(down.Z < -0.99, $"down {down.X}, {down.Y}, {down.Z}");

        // The part's wheel parse takes the collider's spec, and a stock part with no mod module takes none.
        Assert.True(WheelPartData.TryParseWheel(gear!, out var parsed));
        Assert.Equal(spec.RadiusMetres, parsed.RadiusMetres);
        Assert.True(parts.TryGet("mk1pod.v2", out var pod));
        Assert.Null(provider.ColliderWheelOf(pod!));
    }
}
