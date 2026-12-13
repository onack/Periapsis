// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

namespace UnityEngine
{
    // The vector, transform and bounds members a procedural fairing mod's mesh builder calls (from its DLL's metadata). Values as the engine's own.

    public partial struct Vector2
    {
        public void Set(float newX, float newY)
        {
            x = newX;
            y = newY;
        }
    }

    public partial struct Vector3
    {
        public void Set(float newX, float newY, float newZ)
        {
            x = newX;
            y = newY;
            z = newZ;
        }
    }

    public partial struct Vector4
    {
        public void Set(float newX, float newY, float newZ, float newW)
        {
            x = newX;
            y = newY;
            z = newZ;
            w = newW;
        }
    }

    public partial struct Bounds
    {
        /// <summary>Grows the box by <paramref name="amount"/> along each axis (half of it on each side).</summary>
        public void Expand(float amount)
        {
            var half = amount * 0.5f;
            extents += new Vector3(half, half, half);
        }
    }

    public partial class Transform
    {
        /// <summary>The rotation in world space as Euler angles in degrees.</summary>
        public Vector3 eulerAngles
        {
            get => rotation.eulerAngles;
            set => rotation = Quaternion.Euler(value);
        }
    }

    public static class StackTraceUtility
    {
        /// <summary>The current managed stack trace as text.</summary>
        public static string ExtractStackTrace() => System.Environment.StackTrace;
    }
}
