// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Godot;
using Periapsis.Data.Content;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 1626 (ADR-020, experimental): the native mod DLL layer at the start menu. The layer's provider is made when the first game loads, so the menu
/// shown at start-up has none; a return to the menu from a game enters the main menu scene in the provider (its addons and scenario modules) and shows
/// its windows over the menu through an <see cref="ExternalSceneHost"/> (no toolbar: the original's menu has none [P]). Nothing happens with the layer off.
/// </summary>
public partial class BootFlow
{
    private ExternalSceneHost? _modMenuHost;

    /// <summary>The menu's mod layer (the harness reads it), or null when the layer is off or no game ran yet.</summary>
    internal ExternalSceneHost? ModMenuHost => _modMenuHost;

    /// <summary>
    /// Plan 2312 (step 2): the native provider is made when the start menu is shown, not when the first game loads, so the New Game page lists the mods'
    /// settings pages the first time (the page is built from the provider). Nothing else starts here: the menu's scenes start on a return from a game.
    /// A scripted run keeps its own install protection (the harness's mods write into their overlay, never the install).
    /// </summary>
    private void InstallMenuModProvider()
    {
        if (ExternalModules.Provider is not null || string.IsNullOrEmpty(_installRoot) || !System.IO.Directory.Exists(System.IO.Path.Combine(_installRoot, "GameData")))
            return;
        if (ReadArg("-harness") is not null)
            Periapsis.ModHost.Native.NativeModuleProvider.ProtectHarnessInstall(_installRoot);
        if (Periapsis.ModHost.Native.NativeModuleProvider.InstallIfEnabled(_installRoot, ModSelection.Loaded?.Folders) is { } provider)
            ModHostLogs.Attach(provider);
    }

    private void EnterModMainMenu()
    {
        if (ExternalModules.Provider is null)
            return;
        if (_modMenuHost is null)
        {
            var layer = new CanvasLayer { Layer = 26, Name = "MenuModLayer" };
            AddChild(layer);
            _modMenuHost = new ExternalSceneHost();
            layer.AddChild(_modMenuHost);
        }
        ExternalModules.Provider.SupplyGameState(null, false);
        _modMenuHost.Activate(ExternalScene.MainMenu);
    }
}
