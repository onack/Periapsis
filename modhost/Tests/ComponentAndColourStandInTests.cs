// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2367 slice E: the members the realism set's mods read that were missing: <c>Component.GetComponents(Type)</c>, <c>PhysicsGlobals.ThermalDataDisplay</c>,
/// and the colour names B9PartSwitch's colour parser looks up (a missing name was a fatal-error dialog).
/// </summary>
[Collection("NativeWorld")]
public sealed class ComponentAndColourStandInTests
{
    [Fact]
    public void Component_get_components_by_type_returns_the_objects_components_of_that_type()
    {
        var host = new GameObject("ComponentsHost");
        host.AddComponent<Rigidbody>();
        var body = host.AddComponent<Rigidbody>();

        var found = body.GetComponents(typeof(Rigidbody));

        Assert.Equal(2, found.Length);
        Assert.All(found, c => Assert.IsType<Rigidbody>(c));
    }

    [Fact]
    public void Thermal_data_display_is_off_in_the_stand_in()
    {
        Assert.False(PhysicsGlobals.ThermalDataDisplay);
    }

    [Theory]
    [InlineData("Ocean")]
    [InlineData("OliveDrab")]
    [InlineData("MediumGrey")]
    public void Colour_names_b9_asks_for_resolve_to_static_colour_properties(string name)
    {
        var property = typeof(XKCDColors).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Single(p => p.Name == name);

        Assert.Equal(typeof(Color), property.PropertyType);
        var colour = (Color)property.GetValue(null)!;
        Assert.Equal(1f, colour.a, 3);
    }
}
