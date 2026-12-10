// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Godot;
using Periapsis.GodotHead.Ui;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2256: the start menu's loading spinner, a caption and a ring of dots that turns while the menu still reads the game's data in the background. The dots are built once
/// (a ring of <see cref="Dots"/> discs of falling brightness); a frame writes the ring's rotation and nothing else, and the frames are processed only while it is shown.
/// It takes no mouse input (every part ignores the mouse), so the menu under it works as before. Shown or hidden by <see cref="SetBusy"/>.
/// </summary>
public sealed partial class LoadingSpinner : HBoxContainer
{
    /// <summary>Dots on the ring.</summary>
    public const int Dots = 8;

    /// <summary>Turns a second (one full ring).</summary>
    public const double TurnsPerSecond = 0.9;

    private readonly Control _ring;
    private double _turn;

    public LoadingSpinner(string caption)
    {
        Name = "LoadingSpinner";
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", UiTheme.PxI(UiTheme.Gap));
        var label = UiKit.Text(caption, UiTheme.FontBody, UiTheme.TextDim);
        label.MouseFilter = MouseFilterEnum.Ignore;
        label.Name = "Caption";
        AddChild(label);

        // Plan 2268: the ring is about three and a quarter times its plan 2256 size, sized from the kit's value font; the dots are a fifth of it.
        var size = UiTheme.Px(UiTheme.FontValue * 2.5f);
        var dot = size / 5f;
        var radius = size / 2f - dot / 2f;
        _ring = new Control { Name = "Ring", MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(size, size), Size = new Vector2(size, size) };
        _ring.PivotOffset = new Vector2(size / 2f, size / 2f);
        var centre = new Vector2(size / 2f, size / 2f);
        var colour = UiTheme.Accent;
        for (var i = 0; i < Dots; i++)
        {
            // The leading dot is the brightest, the one behind it the faintest: the ring reads as a comet turning.
            var angle = Math.Tau * i / Dots;
            var at = centre + new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * radius;
            var alpha = 0.12f + 0.88f * (i + 1) / Dots;
            var style = new StyleBoxFlat
            {
                BgColor = new Color(colour.R, colour.G, colour.B, alpha),
                CornerRadiusTopLeft = (int)Math.Round(dot / 2f),
                CornerRadiusTopRight = (int)Math.Round(dot / 2f),
                CornerRadiusBottomLeft = (int)Math.Round(dot / 2f),
                CornerRadiusBottomRight = (int)Math.Round(dot / 2f),
            };
            var disc = new Panel { Name = "Dot" + i, MouseFilter = MouseFilterEnum.Ignore, Size = new Vector2(dot, dot), Position = at - new Vector2(dot, dot) / 2f };
            disc.AddThemeStyleboxOverride("panel", style);
            _ring.AddChild(disc);
        }
        AddChild(_ring);
        Visible = false;
        SetProcess(false);
    }

    /// <summary>True while the spinner is on screen.</summary>
    public bool Spinning => Visible;

    /// <summary>Shows the spinner while <paramref name="busy"/> and hides it when not. A change only: a frame asking for the state it already has does nothing.</summary>
    public void SetBusy(bool busy)
    {
        if (busy == Visible)
            return;
        Visible = busy;
        SetProcess(busy);
    }

    public override void _Process(double delta)
    {
        _turn = (_turn + delta * TurnsPerSecond) % 1.0;
        _ring.Rotation = (float)(_turn * Math.Tau);
    }
}
