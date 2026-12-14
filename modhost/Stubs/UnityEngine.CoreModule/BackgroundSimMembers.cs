// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Engine members the background-simulation mod (Kerbalism.dll) binds (modsigs). It draws its sun-exposure preview through a camera into a render
// texture; nothing is rendered by the stand-ins, so those calls keep values and draw nothing [H]. Maths from the engine vendor's public script reference.
namespace UnityEngine
{
    public partial class Camera
    {
        /// <summary>The world-to-camera matrix (identity: the stand-in camera has no pose in a rendered world [H]).</summary>
        public Matrix4x4 worldToCameraMatrix { get; set; } = Matrix4x4.identity;
    }

    public static partial class GL
    {
        public static void TexCoord2(float x, float y)
        {
        }
    }

    public static partial class Graphics
    {
        /// <summary>Plan 2360: makes the texture the target of the software drawing (<see cref="RenderTexture.active"/>).</summary>
        public static void SetRenderTarget(RenderTexture rt) => RenderTexture.active = rt;
    }

    public static partial class Mathf
    {
        public static float Min(params float[] values)
        {
            if (values == null || values.Length == 0)
                return 0f;
            var m = values[0];
            for (var i = 1; i < values.Length; i++)
                if (values[i] < m)
                    m = values[i];
            return m;
        }
    }

    public partial struct Matrix4x4
    {
        /// <summary>A perspective projection (field of view in degrees), as the script reference defines it.</summary>
        public static Matrix4x4 Perspective(float fov, float aspect, float zNear, float zFar)
        {
            var f = 1f / (float)System.Math.Tan(fov * System.Math.PI / 360.0);
            return new Matrix4x4
            {
                m00 = f / aspect,
                m11 = f,
                m22 = (zFar + zNear) / (zNear - zFar),
                m23 = 2f * zFar * zNear / (zNear - zFar),
                m32 = -1f,
            };
        }
    }

    public partial class Texture2D
    {
        private static Texture2D _white;

        public static Texture2D whiteTexture => _white ??= new Texture2D(4, 4);

        /// <summary>Reads the active render texture's pixels into the texture, as the three-argument form (plan 2360);
        /// with none active the texture is left as it is [H].</summary>
        public void ReadPixels(Rect source, int destX, int destY, bool recalculateMipMaps)
        {
            if (RenderTexture.active != null)
                ReadPixels(source, destX, destY);
        }
    }
}
