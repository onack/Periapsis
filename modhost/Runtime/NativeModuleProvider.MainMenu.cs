// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2276: the stock main menu object (<c>MainMenu</c> with its <c>MainMenuEnvLogic</c>) that Kopernicus's <c>MainMenuFixer</c> looks up with
/// <c>Object.FindObjectOfType&lt;MainMenu&gt;()</c> in its Awake and Start. Our menu is not the stock scene, so the lookup found nothing and Kopernicus logged
/// "No main menu object!" at each start (six lines in plan 2274's boot).
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>
    /// Plan 2276: makes the menu's stand-in before the menu's addons start, so an addon's Awake finds it. The environment switcher has the stock's two scene
    /// areas (<c>areas[0]</c> the Mun's, <c>areas[1]</c> the Kerbin's); the fixer's Start reads the Kerbin and MunPivot transforms of area 1 and moves them.
    /// Our menu draws no scene: the areas hold only those transforms. Returns the object's <see cref="MainMenu"/> component.
    /// </summary>
    private static MainMenu SpawnMainMenuStandIn()
    {
        var go = new GameObject("MainMenu");
        var menu = go.AddComponent<MainMenu>();
        var env = go.AddComponent<MainMenuEnvLogic>();
        menu.envLogic = env;
        env.areas = new[] { MainMenuArea(go, "MunArea"), MainMenuArea(go, "KerbinArea") };
        return menu;
    }

    private static GameObject MainMenuArea(GameObject parent, string name)
    {
        var area = new GameObject(name);
        area.transform.SetParent(parent.transform);
        // Plan 2276b: the stock Kerbin carries a Rotato; MainMenuFixer.Start reads its speed (GetComponent<Rotato>() on Kerbin was null: the NRE at IL 630).
        var kerbin = new GameObject("Kerbin");
        kerbin.transform.SetParent(area.transform);
        kerbin.AddComponent<Rotato>();
        new GameObject("MunPivot").transform.SetParent(area.transform);
        return area;
    }
}
