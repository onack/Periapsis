// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.Sim.World;
using Unity.Burst;
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1835: the Unity.Burst stand-ins the KSPBurst and KSPTextureLoader mods bind to (modsigs of their DLLs): the nested
/// <c>BurstCompiler/StaticTypeReinitAttribute</c> the collections library names (a nested reference resolves only through its enclosing type), the
/// <c>SharedStatic</c> data reference, and the static <c>IsEnabled</c> that makes the caller take its managed path.
/// </summary>
[Collection("NativeWorld")]
public sealed class BurstStandInTests
{
    [Fact]
    public void The_static_reinit_attribute_is_nested_in_the_burst_compiler_and_takes_a_type()
    {
        var attribute = typeof(BurstCompiler).GetNestedType("StaticTypeReinitAttribute");
        Assert.NotNull(attribute);
        Assert.NotNull(attribute.GetConstructor(new[] { typeof(Type) }));
    }

    [Fact]
    public void Burst_is_not_enabled_so_nothing_is_compiled_and_a_shared_static_keeps_its_value()
    {
        Assert.False(BurstCompiler.IsEnabled);
        var shared = SharedStatic<int>.GetOrCreateUnsafe(4, 4, 4);
        ref var data = ref shared.Data;
        data = 7;
        Assert.Equal(7, shared.Value);
    }
}

/// <summary>
/// Plan 2159: KSPBurst's addon compiles the mods' Burst jobs by running the native Burst toolchain, which the host does not run. Its DLL loads (mods
/// name it as a dependency) and no addon of it starts: no child process, no exception from its path setup, nothing written under the data folder.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KspBurstToolchainTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_KSPBurst" };

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("000_KSPBurst")]
    public void KspBurst_loads_but_its_addon_is_not_started_and_nothing_is_logged_or_written()
    {
        var problems = new List<string>();
        var provider = CorpusCopy.Provider(new[] { "000_KSPBurst" });
        provider.Log = (k, t) =>
        {
            // The second copy of the DLL (KSPBurst.zRetooled.dll) is reported once as not loaded (plan 1806); that is the loader, not the compile.
            if (k is "Exception" or "Error" or "Warning" && t.Contains("Burst", StringComparison.OrdinalIgnoreCase) && !t.Contains("not loaded", StringComparison.Ordinal))
                problems.Add(k + ": " + t.Split('\n')[0]);
        };
        provider.EnterScene(ExternalScene.MainMenu);
        for (var i = 0; i < 30; i++)
            provider.SceneStep(0.02);

        var assemblies = provider.Loader!.Assemblies.Select(a => a.GetName().Name).ToList();
        Assert.Contains("KSPBurst", assemblies);
        Assert.Empty(problems);
        Assert.Contains("KSPBurst", NativeModLoader.ToolchainAssemblies);
        var root = Periapsis.ModHost.Native.Game.ModWriteOverlay.ModsRoot!;
        Assert.False(Directory.Exists(Path.Combine(root, "Logs", "KSPBurst")), "the toolchain's log folder was made");
        Assert.False(Directory.Exists(Path.Combine(root, "PluginData")), "the burst package was unpacked");
        Assert.False(Directory.Exists(Path.Combine(root, "KSP_x64_Data", "Plugins")), "a generated library folder was made");
    }
}
