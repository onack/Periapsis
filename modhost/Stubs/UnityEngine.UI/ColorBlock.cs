// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// The tint colours of a control and the layout-controller marker interface (modsigs over the background-simulation mod's DLL: setters of
// ColorBlock's colours, ILayoutController as a type). Kept, nothing is drawn; defaults from the engine vendor's public script reference [P].
namespace UnityEngine.UI
{
    /// <summary>A control's colours per state.</summary>
    public struct ColorBlock
    {
        public Color normalColor { get; set; }
        public Color highlightedColor { get; set; }
        public Color pressedColor { get; set; }
        public Color selectedColor { get; set; }
        public Color disabledColor { get; set; }
        public float colorMultiplier { get; set; }
        public float fadeDuration { get; set; }

        public static ColorBlock defaultColorBlock => new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = Color.white,
            pressedColor = Color.white,
            selectedColor = Color.white,
            disabledColor = Color.white,
            colorMultiplier = 1f,
            fadeDuration = 0.1f,
        };
    }

    /// <summary>A component that lays out its children (marker; the recorder does the layout).</summary>
    public interface ILayoutController
    {
    }
}
