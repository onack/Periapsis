// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 1621 (ADR-020): the canvas names 7 corpus DLLs bind to in UnityEngine.UIModule (modsigs). Behaviour from the engine vendor's public script
// reference; nothing is drawn by these types: the canvas UI stand-in (UnityEngine.UI) records an active canvas's controls into the GUI model.
namespace UnityEngine
{
    /// <summary>How a canvas is placed. Values <c>[P]</c> (the script reference's order).</summary>
    public enum RenderMode
    {
        ScreenSpaceOverlay = 0,
        ScreenSpaceCamera = 1,
        WorldSpace = 2,
    }

    /// <summary>Extra shader channels a canvas passes (flags, values from the engine vendor's script reference [P]).</summary>
    [System.Flags]
    public enum AdditionalCanvasShaderChannels
    {
        None = 0,
        TexCoord1 = 1,
        TexCoord2 = 2,
        TexCoord3 = 4,
        Normal = 8,
        Tangent = 16,
    }

    /// <summary>The root of a canvas UI: everything under it is a window of the GUI model.</summary>
    [RequireComponent(typeof(RectTransform))]
    public partial class Canvas : Behaviour
    {
        public AdditionalCanvasShaderChannels additionalShaderChannels { get; set; }

        public string sortingLayerName { get; set; } = "Default";

        /// <summary>Lays out every canvas now: the recorder lays out when it records, so nothing to do [H].</summary>
        public static void ForceUpdateCanvases()
        {
        }

        public RenderMode renderMode { get; set; }

        public Camera worldCamera { get; set; }

        public int sortingOrder { get; set; }

        public float scaleFactor { get; set; } = 1f;

        public bool overrideSorting { get; set; }

        public bool pixelPerfect { get; set; }

        /// <summary>Plan 1622 (not a loader literal): a screen canvas the host made (the game's app and dialog canvases): each child under it is its own window.</summary>
        public bool PeriapsisHostCanvas { get; set; }

        public bool isRootCanvas => transform?.parent == null || transform.parent.GetComponentInParent<Canvas>() == null;

        public Canvas rootCanvas
        {
            get
            {
                var c = this;
                for (var t = transform?.parent; t != null; t = t.parent)
                    if (t.GetComponent<Canvas>() is Canvas up)
                        c = up;
                return c;
            }
        }
    }

    /// <summary>A group's alpha and input switches.</summary>
    public class CanvasGroup : Behaviour
    {
        public float alpha { get; set; } = 1f;

        public bool interactable { get; set; } = true;

        public bool blocksRaycasts { get; set; } = true;

        public bool ignoreParentGroups { get; set; }
    }

    /// <summary>What draws a UI element (nothing here).</summary>
    public class CanvasRenderer : Component
    {
        public void SetAlpha(float alpha)
        {
        }

        public void SetColor(Color color)
        {
        }
    }

    /// <summary>Screen and rectangle helpers. Screen space is pixels from the bottom left; a rectangle is its RectTransform's rect at its world position [H: no canvas scaling].</summary>
    public static class RectTransformUtility
    {
        /// <summary>The world point under a screen point on the rectangle's plane: the canvas is screen space here, so the screen point itself [H].</summary>
        public static bool ScreenPointToWorldPointInRectangle(RectTransform rect, Vector2 screenPoint, Camera cam, out Vector3 worldPoint)
        {
            worldPoint = new Vector3(screenPoint.x, screenPoint.y, 0f);
            return rect != null;
        }

        public static bool RectangleContainsScreenPoint(RectTransform rect, Vector2 screenPoint, Camera cam)
        {
            if (rect == null)
                return false;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return screenPoint.x >= corners[0].x && screenPoint.x <= corners[2].x && screenPoint.y >= corners[0].y && screenPoint.y <= corners[2].y;
        }

        public static bool ScreenPointToLocalPointInRectangle(RectTransform rect, Vector2 screenPoint, Camera cam, out Vector2 localPoint)
        {
            if (rect == null)
            {
                localPoint = Vector2.zero;
                return false;
            }
            var p = rect.InverseTransformPoint(new Vector3(screenPoint.x, screenPoint.y, 0f));
            localPoint = new Vector2(p.x, p.y);
            return true;
        }

        public static Vector2 WorldToScreenPoint(Camera cam, Vector3 worldPoint)
        {
            if (cam == null)
                return new Vector2(worldPoint.x, worldPoint.y);
            var s = cam.WorldToScreenPoint(worldPoint);
            return new Vector2(s.x, s.y);
        }
    }
}
