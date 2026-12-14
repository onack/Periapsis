// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>A stand-in for the light shifter type: its static prefab is a fresh component on a new object (the loader's shape: the getter returns the component).</summary>
public sealed class P1875FakeLightShifter : MonoBehaviour
{
    public static P1875FakeLightShifter Prefab => new GameObject("p1875-light-shifter").AddComponent<P1875FakeLightShifter>();
}

/// <summary>
/// Plan 1875: the star's start-up. Kopernicus's star reads a light shifter under the star's scaled body when it starts, and its sun-flare reads a
/// brightness curve every frame; the shadow manager's first call reads the star, which is made by the main menu's addons, so an "every scene" addon must
/// not start with the planetary system's spawn (the stage before that menu).
/// </summary>
[Collection("NativeWorld")]
public sealed class KopernicusStarStartupTests
{
    [Fact]
    public void Sun_flare_brightness_curve_is_present_and_evaluates()
    {
        // Plan 1875: Kopernicus's sun-flare patch evaluates the curve every frame; a null one threw on each flare.
        var flare = SunFlare.Instance;
        Assert.NotNull(flare.brightnessCurve);
        Assert.Equal(1f, flare.brightnessCurve.Evaluate(0.5f), 4);
    }

    [Fact]
    public void Map_object_of_a_body_has_a_mesh_renderer_and_a_sphere_collider()
    {
        // Plan 1875: Kopernicus's sun-flare patch asks each map object for a MeshRenderer and a SphereCollider every frame; a plain Renderer was not enough.
        var body = new GameObject("p1875-map-body").AddComponent<CelestialBody>();
        Assert.NotNull(body.MapObject.GetComponent<MeshRenderer>());
        Assert.NotNull(body.MapObject.GetComponent<SphereCollider>());
    }

    [Fact]
    public void Stock_iva_sun_is_made_once_and_is_found_by_resources()
    {
        // Plan 1875: Kopernicus's star copies the IVA sun that Resources finds in the flight scene; the host makes one (and only one) from the start.
        StockSystemPrefab.MakeStockIvaSun();
        var count = Resources.FindObjectsOfTypeAll<IVASun>().Length;
        Assert.True(count > 0);
        StockSystemPrefab.MakeStockIvaSun();
        Assert.Equal(count, Resources.FindObjectsOfTypeAll<IVASun>().Length);
    }

    [Fact]
    public void Builtin_model_names_get_one_inactive_placeholder_each()
    {
        // Plan 2332 slice D: a planet pack's BUILTIN/<name> model is looked up among the loaded objects by name; each name gets one empty, inactive object.
        var root = new ConfigNode("Kopernicus");
        var station = root.AddNode("Body").AddNode("PQS").AddNode("Mods").AddNode("City2");
        station.AddValue("model", "BUILTIN/p2332-dish");
        station.AddValue("other", "BUILTIN/p2332-dish");
        root.AddNode("Body").AddValue("mainTex", "BUILTIN/p2332-ground");
        root.AddNode("Body").AddValue("model", "Pack/own-model");
        Assert.Equal(2, StockSystemPrefab.MakeBuiltinModelPlaceholders(new[] { root }));
        var dish = Resources.FindObjectsOfTypeAll<GameObject>().Single(g => g.name == "p2332-dish");
        Assert.False(dish.activeSelf);
        Assert.Equal(0, StockSystemPrefab.MakeBuiltinModelPlaceholders(new[] { root }));
        Assert.DoesNotContain(Resources.FindObjectsOfTypeAll<GameObject>(), g => g.name == "Pack/own-model");
    }

    [Fact]
    public void Galaxy_cube_control_is_made_once_and_is_the_static_instance()
    {
        // Plan 1926: a star's SetAsActive sets GalaxyCubeControl.Instance.sunRef; the stock control exists from the loading screen on.
        StockSystemPrefab.MakeStockGalaxyCube();
        var first = GalaxyCubeControl.Instance;
        Assert.NotNull(first);
        StockSystemPrefab.MakeStockGalaxyCube();
        Assert.Same(first, GalaxyCubeControl.Instance);
    }

    [Fact]
    public void Attach_parents_the_mod_prefab_under_the_star_scaled_body_and_names_it_after_the_star()
    {
        var star = new GameObject("p1875-star").AddComponent<CelestialBody>();
        star.bodyName = "p1875Sun";

        var attached = KopernicusStarLight.Attach(star, new[] { typeof(P1875FakeLightShifter).Assembly }, typeof(P1875FakeLightShifter).FullName!);

        Assert.NotNull(attached);
        Assert.Same(star.scaledBody.transform, attached!.transform.parent);
        Assert.Equal("p1875Sun", attached.name);
        Assert.NotNull(attached.GetComponent<P1875FakeLightShifter>());
    }

    [Fact]
    public void Attach_leaves_a_body_that_already_holds_one_alone()
    {
        var star = new GameObject("p1875-star-twice").AddComponent<CelestialBody>();
        var assemblies = new[] { typeof(P1875FakeLightShifter).Assembly };
        var name = typeof(P1875FakeLightShifter).FullName!;

        Assert.NotNull(KopernicusStarLight.Attach(star, assemblies, name));
        Assert.Null(KopernicusStarLight.Attach(star, assemblies, name));
        Assert.Single(star.scaledBody.GetComponentsInChildren<P1875FakeLightShifter>(true));
    }

    [Fact]
    public void Attach_does_nothing_when_the_mod_type_is_not_loaded()
    {
        var star = new GameObject("p1875-star-absent").AddComponent<CelestialBody>();

        Assert.Null(KopernicusStarLight.Attach(star, new[] { typeof(P1875FakeLightShifter).Assembly }, "No.Such.LightShifter"));
        Assert.Empty(star.scaledBody.GetComponentsInChildren<P1875FakeLightShifter>(true));
    }

    [Fact]
    public void Every_scene_addons_start_with_each_scene_but_not_with_the_planetary_system_spawn_or_the_instant_batch()
    {
        Assert.True(NativeModLoader.StartsIn(KSPAddon.Startup.EveryScene, KSPAddon.Startup.MainMenu));
        Assert.True(NativeModLoader.StartsIn(KSPAddon.Startup.EveryScene, KSPAddon.Startup.Flight));
        Assert.False(NativeModLoader.StartsIn(KSPAddon.Startup.EveryScene, KSPAddon.Startup.Instantly)); // plan 2020: made after the instant batch has started
        Assert.True(NativeModLoader.StartsIn(KSPAddon.Startup.EveryScene, KSPAddon.Startup.EveryScene)); // the loading screen's every-scene pass
        Assert.False(NativeModLoader.StartsIn(KSPAddon.Startup.Instantly, KSPAddon.Startup.EveryScene)); // the instant addons are not in that pass
        Assert.False(NativeModLoader.StartsIn(KSPAddon.Startup.EveryScene, KSPAddon.Startup.PSystemSpawn));
        Assert.True(NativeModLoader.StartsIn(KSPAddon.Startup.PSystemSpawn, KSPAddon.Startup.PSystemSpawn));
        Assert.False(NativeModLoader.StartsIn(KSPAddon.Startup.MainMenu, KSPAddon.Startup.PSystemSpawn));
    }
}
