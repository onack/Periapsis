// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Godot;
using Periapsis.Data.Settings;

namespace Periapsis.GodotHead;

/// <summary>
/// Applies the settings that are the window's: the window mode, vertical sync, antialiasing and the UI scale (plan 273). A value that already holds is not set
/// again, so a run with default settings touches nothing (the harness baselines and screenshots are unchanged). The UI scale is the window's content
/// scale factor: every canvas item, the HUD and every window of the kit, is drawn that much larger, and the 3D view is not touched.
/// </summary>
public static class DisplayApplier
{
    /// <summary>
    /// Plan 473: true while the map view is shown. FSR 2.2 keeps no history for thin, transparent lines that move on the screen (the orbit ribbons turn into dashes while the map turns), so the map is drawn
    /// with FSR 1 (and the multisampling the settings ask for) at the same scale; the flight view goes back to FSR 2.2 when the map closes.
    /// </summary>
    public static bool TemporalSuspended { get; private set; }

    /// <summary>Raised when <see cref="TemporalSuspended"/> changes (the boot flow applies the display again).</summary>
    public static event System.Action? SuspendedChanged;

    /// <summary>Sets <see cref="TemporalSuspended"/>.</summary>
    public static void SetTemporalSuspended(bool suspended)
    {
        if (TemporalSuspended == suspended)
            return;
        TemporalSuspended = suspended;
        SuspendedChanged?.Invoke();
    }

    /// <summary>Applies the options to <paramref name="window"/> (the main window) and its viewport.</summary>
    public static void Apply(Window window, GodotGraphicsSettings graphics, double uiScale)
    {
        ApplyWindowMode(graphics.WindowMode);
        if (graphics.HasResolution && graphics.WindowMode == GodotGraphicsSettings.WindowModeWindowed)
            ApplyWindowSize(graphics.ResolutionWidth, graphics.ResolutionHeight);

        var vsync = graphics.VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled;
        if (DisplayServer.WindowGetVsyncMode() != vsync)
            DisplayServer.WindowSetVsyncMode(vsync);

        var msaa = graphics.Msaa switch
        {
            2 => Viewport.Msaa.Msaa2X,
            4 => Viewport.Msaa.Msaa4X,
            8 => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled,
        };
        // Plan 471: FSR 2.2 is a temporal upscaler and takes no multisampling (the renderer refuses the pair).
        if (graphics.Upscaler == GodotGraphicsSettings.UpscalerFsr2 && !TemporalSuspended)
            msaa = Viewport.Msaa.Disabled;
        if (window.Msaa3D != msaa)
            window.Msaa3D = msaa;

        // Plan 345: the 3D render scale (the picture is drawn smaller and upscaled below 1); the UI is not touched.
        var scale = (float)graphics.RenderScale;
        EffectBudget.Level = graphics.Quality is >= 0 and <= 2 ? graphics.Quality : scale < 0.7f ? 0 : scale < 0.9f ? 1 : 2; // plan 411: effect budgets follow the preset
        ApplyUpscaler(window, scale, graphics.Upscaler);

        var factor = (float)UiSettings.ClampUiScale(uiScale);
        if (!Mathf.IsEqualApprox(window.ContentScaleFactor, factor))
            window.ContentScaleFactor = factor;

        BackgroundWindow.Reapply(); // plan 485: a harness window stays at the back, whatever the window mode or size did
    }

    /// <summary>
    /// Plan 471: puts the 3D scale and the upscaler on <paramref name="window"/>. Under 1 the chosen upscaler runs (Off is a bilinear stretch); at 1 only FSR 2.2 runs (as antialiasing), the others draw the window's
    /// own pixels. FSR 2.2 also gets the texture mip bias its own guidance asks for (the lookups are made at the render resolution, so the sharp mip is taken for the output's). A value that holds is not set again.
    /// </summary>
    public static void ApplyUpscaler(Window window, float scale, int upscaler)
    {
        if (!Mathf.IsEqualApprox(window.Scaling3DScale, scale))
            window.Scaling3DScale = scale;
        if (upscaler == GodotGraphicsSettings.UpscalerFsr2 && TemporalSuspended)
            upscaler = GodotGraphicsSettings.UpscalerFsr1;
        var scaling = upscaler == GodotGraphicsSettings.UpscalerFsr2
            ? Viewport.Scaling3DModeEnum.Fsr2
            : scale >= 0.999f ? Viewport.Scaling3DModeEnum.Bilinear
            : upscaler == GodotGraphicsSettings.UpscalerOff ? Viewport.Scaling3DModeEnum.Bilinear : Viewport.Scaling3DModeEnum.Fsr;
        if (window.Scaling3DMode != scaling)
            window.Scaling3DMode = scaling;
        var bias = scaling == Viewport.Scaling3DModeEnum.Fsr2 && scale < 0.999f ? Mathf.Log(scale) / Mathf.Log(2.0f) : 0.0f;
        if (!Mathf.IsEqualApprox(window.TextureMipmapBias, bias))
            window.TextureMipmapBias = bias;
    }

    /// <summary>
    /// Plan 482: draws one frame of a tiny throwaway view with FSR 2.2 so the renderer builds its FSR 2.2 shaders and pipelines now, at start-up, and not on the first frame after the player picks
    /// the upscaler (measured: that frame took 135 to 140 ms, at 1152x648 and at 1920x1080). The view is freed after the frame it was drawn in. A run that already uses FSR 2.2 has built them.
    /// </summary>
    public static void WarmFsr2(Node host)
    {
        var view = new SubViewport
        {
            Size = new Vector2I(256, 144),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            Scaling3DMode = Viewport.Scaling3DModeEnum.Fsr2,
            Scaling3DScale = 0.67f,
            TransparentBg = true,
            OwnWorld3D = true,
        };
        view.AddChild(new Camera3D { Current = true });
        host.AddChild(view);
        var tree = host.GetTree();
        tree.CreateTimer(0.5).Timeout += () =>
        {
            if (GodotObject.IsInstanceValid(view))
                view.QueueFree();
        };
    }

    /// <summary>The preset a machine starts on (plan 345): the adapter the renderer found, integrated or discrete, through the shared rule.</summary>
    public static int DefaultQualityForThisMachine()
    {
        bool? integrated = RenderingServer.GetVideoAdapterType() switch
        {
            RenderingDevice.DeviceType.IntegratedGpu => true,
            RenderingDevice.DeviceType.DiscreteGpu => false,
            _ => null,
        };
        return GraphicsQualityRules.DefaultFor(integrated);
    }

    /// <summary>
    /// The sizes the picker offers (plan 313): the shared rule over the standard sizes that fit the screen the window is on, plus the screen's own size. Godot reports no list of display modes, so the
    /// screen size is the bound.
    /// </summary>
    public static IReadOnlyList<(int Width, int Height)> AvailableResolutions()
    {
        var screen = DisplayServer.WindowGetCurrentScreen();
        var size = DisplayServer.ScreenGetSize(screen);
        var candidates = new List<(int, int)> { (size.X, size.Y) };
        foreach (var standard in StandardSizes)
        {
            if (standard.Item1 <= size.X && standard.Item2 <= size.Y)
                candidates.Add(standard);
        }
        return ResolutionRules.Available(candidates);
    }

    private static readonly (int, int)[] StandardSizes =
    {
        (3840, 2160), (2560, 1440), (2560, 1080), (1920, 1200), (1920, 1080), (1680, 1050), (1600, 900), (1440, 900), (1366, 768), (1280, 800), (1280, 720), (1024, 768),
    };

    /// <summary>The window's size now.</summary>
    public static (int Width, int Height) CurrentWindowSize()
    {
        var size = DisplayServer.WindowGetSize();
        return (size.X, size.Y);
    }

    /// <summary>Sets a windowed window's size (a window in a fullscreen mode keeps the screen's size); true when it changed.</summary>
    public static bool ApplyWindowSize(int width, int height)
    {
        // A minimised window (a harness run in the background) is a windowed one that is hidden: it takes the size without being restored.
        if (DisplayServer.WindowGetMode() is not (DisplayServer.WindowMode.Windowed or DisplayServer.WindowMode.Minimized))
            return false;
        var wanted = new Vector2I(width, height);
        if (DisplayServer.WindowGetSize() == wanted)
            return false;
        DisplayServer.WindowSetSize(wanted);
        BackgroundWindow.Reapply(); // plan 485
        return true;
    }

    private static void ApplyWindowMode(int windowMode)
    {
        var wanted = windowMode switch
        {
            GodotGraphicsSettings.WindowModeFullscreen => DisplayServer.WindowMode.ExclusiveFullscreen,
            GodotGraphicsSettings.WindowModeBorderless => DisplayServer.WindowMode.Fullscreen,
            _ => DisplayServer.WindowMode.Windowed,
        };
        // Plan 485: a background window that the minimise mode keeps minimised is not "restored" to the windowed mode the settings ask for (that took the desktop's focus).
        if (BackgroundWindow.Mode == "minimize" && wanted == DisplayServer.WindowMode.Windowed)
            return;
        // Plan 2229: a window the player maximised is windowed; the map key re-applies these settings, and setting Windowed then restored it to its normal size.
        if (WindowModeRules.KeepsMaximised(DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Maximized, windowMode))
            return;
        if (DisplayServer.WindowGetMode() != wanted)
            DisplayServer.WindowSetMode(wanted);
    }
}
