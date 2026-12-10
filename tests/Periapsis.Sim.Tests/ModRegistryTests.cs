// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Mods;
using Periapsis.Data.Parts;
using Periapsis.Data.Parts.Modules;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1522 (ADR-019) registry, as left by plan 1728: the hand-written mod support projects are gone, so <see cref="ModPlugins"/> finds only the bundled alarm clock (plan 1808) and no mod module name is an alias.
/// Mods run from their own DLLs through the native host (<c>modhost/</c>) when it is switched on. The core registry itself is covered by the stock-module tests.
/// </summary>
public class ModRegistryTests
{
    [Fact]
    public void Only_the_bundled_mods_are_installed()
    {
        // Plan 1808: the alarm clock (mods/AlarmClock), plan 2029's flight readouts (mods/Readouts) and plan 2030's scan map (mods/ScanMap) are the bundled mods; no hand-written mod support is left.
        Assert.Equal(new[] { "AlarmClock", "Readouts", "ScanMap" }, ModPlugins.Installed.Select(m => m.Id).ToArray());
        Assert.Equal(new[] { "Periapsis.Mod.AlarmClock", "Periapsis.Mod.Readouts", "Periapsis.Mod.ScanMap" }, ModPlugins.Assemblies.Select(a => a.GetName().Name!).ToArray());

        // These were ReStock's aliases until plan 1728: the stock families no longer recognise them.
        Assert.Equal("ModuleRestockLaunchClamp", ModuleFamilies.Resolve("ModuleRestockLaunchClamp"));
        Assert.False(LaunchClampData.IsClampModule("ModuleRestockLaunchClamp"));
        Assert.False(LinkedMeshData.IsLinkedMeshModule("ModuleRestockLinkedMesh"));
        Assert.True(LaunchClampData.IsClampModule("LaunchClamp"));
        Assert.False(LaunchClampData.IsClampModule(null));
        Assert.True(LinkedMeshData.IsLinkedMeshModule("CModuleLinkedMesh"));
        Assert.False(LinkedMeshData.IsLinkedMeshModule("LaunchClamp"));
    }

    [Theory]
    [InlineData("LaunchClamp")]
    [InlineData("CModuleLinkedMesh")]
    public void A_stock_module_name_resolves_to_itself(string name)
    {
        Assert.Equal(name, ModuleFamilies.Resolve(name));
        Assert.True(ModuleFamilies.Is(name, name));
    }
}
