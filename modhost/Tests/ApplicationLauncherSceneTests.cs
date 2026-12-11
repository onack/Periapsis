// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using KSP.UI.Screens;
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2289: a toolbar button survives a scene change when its callback outlives the scene. A once addon's game object is kept with
/// DontDestroyOnLoad, which marks the object and not its behaviour; the button's callback is on the behaviour, so FAR's button was dropped at the first
/// scene change and never added again (its ready handler removes itself after the first add). No install is needed.
/// </summary>
[Collection("NativeWorld")]
public sealed class ApplicationLauncherSceneTests
{
    public ApplicationLauncherSceneTests() => ApplicationLauncher.ResetForHost();

    /// <summary>The callback's target: a behaviour the test places on a kept or a scene-bound object.</summary>
    private sealed class Owner : MonoBehaviour
    {
        public int Presses;

        public void Press() => Presses++;
    }

    private static ApplicationLauncherButton Add(Owner owner, ApplicationLauncher.AppScenes scenes) =>
        ApplicationLauncher.PeriapsisCurrent.AddModApplication(new Callback(owner.Press), null, null, null, null, null, scenes, null);

    [Fact]
    public void A_button_of_a_kept_once_addon_stays_after_a_scene_its_flags_do_not_show_it_in()
    {
        var go = new GameObject("once-addon-kept");
        var owner = go.AddComponent<Owner>();
        UnityEngine.Object.DontDestroyOnLoad(go); // KeepOnceAddons: the object is kept, the behaviour is not marked itself
        var button = Add(owner, Scenes(1)); // space centre only

        ApplicationLauncher.EndScene(GameScenes.TRACKSTATION); // the button's flags do not show it here

        Assert.Contains(button, ApplicationLauncher.PeriapsisCurrent.Buttons);
    }

    [Fact]
    public void A_button_of_a_scene_bound_object_goes_at_the_scene_change()
    {
        var owner = new GameObject("scene-bound-addon").AddComponent<Owner>();
        var button = Add(owner, Scenes(3)); // space centre and flight

        ApplicationLauncher.EndScene(GameScenes.SPACECENTER);

        Assert.DoesNotContain(button, ApplicationLauncher.PeriapsisCurrent.Buttons);
    }

    [Fact]
    public void A_kept_button_hidden_in_the_next_scene_loses_its_press_state()
    {
        var go = new GameObject("once-addon-pressed");
        var owner = go.AddComponent<Owner>();
        UnityEngine.Object.DontDestroyOnLoad(go);
        var button = Add(owner, Scenes(1));
        button.SetTrue(false);

        ApplicationLauncher.EndScene(GameScenes.TRACKSTATION);

        Assert.False(button.IsOn);
        Assert.Equal(0, owner.Presses); // the scene change runs no callback
    }

    private static ApplicationLauncher.AppScenes Scenes(int flags) => (ApplicationLauncher.AppScenes)flags;

    [Theory]
    [InlineData(1, GameScenes.SPACECENTER, true)]
    [InlineData(1, GameScenes.FLIGHT, false)]
    [InlineData(27, GameScenes.SPACECENTER, true)]  // the aerodynamics mod's flags: space centre, flight and both editors
    [InlineData(27, GameScenes.FLIGHT, true)]
    [InlineData(27, GameScenes.EDITOR, true)]
    [InlineData(27, GameScenes.TRACKSTATION, false)]
    [InlineData(27, GameScenes.MAINMENU, false)]
    public void Scene_flags_show_a_button_in_their_scenes_only(int flags, GameScenes scene, bool shown) =>
        Assert.Equal(shown, ApplicationLauncher.ShownInScene((ApplicationLauncher.AppScenes)flags, scene));
}
