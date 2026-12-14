// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2353: a mod reads a body's <c>displayName</c> as the session's shown name (a planet pack's display name), while <c>bodyName</c> stays the
/// internal name the mod looks bodies up by. A body made before the map arrives is renamed when it does.
/// </summary>
[Collection("NativeWorld")]
public sealed class NativeBodyNameTests
{
    private static string? Earth(string name) => name == "Kerbin" ? "Earth" : null;

    [Fact]
    public void Body_ReadsTheShownNameAsDisplayName_AndKeepsTheInternalName()
    {
        var world = new NativeWorld(null, null, null);
        world.SupplyBodyNames(Earth);
        var body = world.Body("Kerbin");
        Assert.Equal("Kerbin", body.bodyName);
        Assert.Equal("Earth", body.displayName);
    }

    [Fact]
    public void UnmappedBody_KeepsItsNameAsDisplayName()
    {
        var world = new NativeWorld(null, null, null);
        world.SupplyBodyNames(Earth);
        Assert.Equal("Mun", world.Body("Mun").displayName);
    }

    [Fact]
    public void MirroredBodies_TakeTheirShownNamesFromTheBodyList()
    {
        // The hub and the editor tell the provider the system (SupplySceneBodies); a body made from that list reads its shown name.
        var world = new NativeWorld(null, null, null);
        var home = new Periapsis.Sim.World.ExternalBody("Kerbin", null, 600_000, 3.5316e12, 21_600, true, 70_000, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0))
        {
            Home = true,
            ShownName = "Earth",
        };
        world.MirrorBodies(new[] { home }, (0, 0, 0));
        Assert.Equal("Kerbin", world.Body("Kerbin").bodyName);
        Assert.Equal("Earth", world.Body("Kerbin").displayName);
    }

    [Fact]
    public void BodyMadeBeforeTheMapArrives_IsRenamedWhenItDoes()
    {
        var world = new NativeWorld(null, null, null);
        var body = world.Body("Kerbin");
        Assert.Equal("Kerbin", body.displayName);
        world.SupplyBodyNames(Earth);
        Assert.Equal("Earth", body.displayName);
        Assert.Equal("Kerbin", body.bodyName);
        Assert.Equal("Earth", world.ShownNameOf("Kerbin"));
    }
}
