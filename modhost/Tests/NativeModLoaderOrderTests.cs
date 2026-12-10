// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>Plan 2008: the DLL load order (a library before its dependents) and the folder order the native host starts from.</summary>
[Collection("NativeWorld")]
public sealed class NativeModLoaderOrderTests
{
    private static ModDependencyOrder.Item Dll(string key, string? assembly, params string[] references) =>
        new(key, assembly, references);

    [Fact]
    public void A_dll_listed_before_the_library_it_references_loads_after_it()
    {
        var order = ModDependencyOrder.Order(new[] { Dll("dep.dll", "Dep", "Lib"), Dll("lib.dll", "Lib") });

        Assert.Equal(new[] { "lib.dll", "dep.dll" }, order);
    }

    [Fact]
    public void Dlls_with_no_references_keep_the_order_they_were_given()
    {
        var order = ModDependencyOrder.Order(new[] { Dll("c.dll", "C"), Dll("a.dll", "A"), Dll("b.dll", "B") });

        Assert.Equal(new[] { "c.dll", "a.dll", "b.dll" }, order);
    }

    [Fact]
    public void A_library_is_moved_only_as_far_as_its_dependent_needs()
    {
        // X and Y keep their places; only the library of Z moves in front of Z.
        var order = ModDependencyOrder.Order(new[] { Dll("x.dll", "X"), Dll("z.dll", "Z", "L"), Dll("y.dll", "Y"), Dll("l.dll", "L") });

        Assert.Equal(new[] { "x.dll", "l.dll", "z.dll", "y.dll" }, order);
    }

    [Fact]
    public void A_cycle_of_references_terminates_with_every_dll_once()
    {
        var order = ModDependencyOrder.Order(new[] { Dll("a.dll", "A", "B"), Dll("b.dll", "B", "A") });

        Assert.Equal(2, order.Count);
        Assert.Equal(new[] { "a.dll", "b.dll" }, order.OrderBy(k => k).ToList());
    }

    [Fact]
    public void A_reference_to_an_assembly_not_in_the_list_is_ignored()
    {
        var order = ModDependencyOrder.Order(new[] { Dll("a.dll", "A", "Harmony"), Dll("b.dll", "B") });

        Assert.Equal(new[] { "a.dll", "b.dll" }, order);
    }

    [Fact]
    public void A_folder_list_from_the_environment_is_arranged_with_FAR_last_and_no_install_needed()
    {
        var saved = ModSelection.SavedOrder;
        try
        {
            ModSelection.SavedOrder = null;
            var order = NativeModuleProvider.OrderFolders(null, new[] { "FerramAerospaceResearch", "ModB", "ModA" });

            Assert.Equal(new[] { "ModA", "ModB", "FerramAerospaceResearch" }, order);
        }
        finally
        {
            ModSelection.SavedOrder = saved;
        }
    }

    [Fact]
    public void A_saved_order_is_the_start_of_a_folder_list_from_the_environment()
    {
        var saved = ModSelection.SavedOrder;
        try
        {
            ModSelection.SavedOrder = new[] { "ModB", "ModA" };
            var order = NativeModuleProvider.OrderFolders(null, new[] { "ModA", "ModB" });

            Assert.Equal(new[] { "ModB", "ModA" }, order);
        }
        finally
        {
            ModSelection.SavedOrder = saved;
        }
    }
}
