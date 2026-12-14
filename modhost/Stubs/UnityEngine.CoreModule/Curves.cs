// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;

// Plan 1626 (ADR-020): curves, gradients, matrices and system information as the engine vendor's public script reference describes them. The load
// census ranked them (ModuleManager, SmokeScreen and SystemHeat: AnimationCurve, Keyframe, Gradient; B9PartSwitch, RasterPropMonitor, Restock: Matrix4x4).

namespace UnityEngine
{
    /// <summary>One key of an <see cref="AnimationCurve"/>: time, value and the two tangents (slopes).</summary>
    public struct Keyframe
    {
        public float time { get; set; }

        public float value { get; set; }

        public float inTangent { get; set; }

        public float outTangent { get; set; }

        /// <summary>Plan 1818: the weight of each tangent and the mode that uses them (FAR's curve reader reads both; a missing member threw MissingMethodException).</summary>
        public float inWeight { get; set; }

        public float outWeight { get; set; }

        public WeightedMode weightedMode { get; set; }

        public Keyframe(float time, float value) : this(time, value, 0f, 0f)
        {
        }

        public Keyframe(float time, float value, float inTangent, float outTangent) : this(time, value, inTangent, outTangent, 0f, 0f)
        {
        }

        public Keyframe(float time, float value, float inTangent, float outTangent, float inWeight, float outWeight)
        {
            this.time = time;
            this.value = value;
            this.inTangent = inTangent;
            this.outTangent = outTangent;
            this.inWeight = inWeight;
            this.outWeight = outWeight;
            weightedMode = WeightedMode.None;
        }
    }

    /// <summary>Which tangents of a key are weighted (the engine's enumeration; the values are its).</summary>
    public enum WeightedMode
    {
        None = 0,
        In = 1,
        Out = 2,
        Both = 3,
    }

    /// <summary>
    /// A curve of keys evaluated by cubic Hermite interpolation between neighbouring keys (each key's out tangent and the next key's in tangent), clamped
    /// before the first and after the last key [P: the public reference's description; wrap modes other than clamp are kept, not applied [H]].
    /// </summary>
    public class AnimationCurve
    {
        private readonly List<Keyframe> _keys = new List<Keyframe>();

        public AnimationCurve()
        {
        }

        public AnimationCurve(params Keyframe[] keys)
        {
            if (keys != null)
                foreach (var k in keys)
                    AddKey(k);
        }

        public WrapMode preWrapMode { get; set; } = WrapMode.ClampForever;

        public WrapMode postWrapMode { get; set; } = WrapMode.ClampForever;

        public Keyframe[] keys
        {
            get => _keys.ToArray();
            set
            {
                _keys.Clear();
                if (value != null)
                    foreach (var k in value)
                        AddKey(k);
            }
        }

        public int length => _keys.Count;

        public Keyframe this[int index] => _keys[index];

        /// <summary>Adds a key in time order; returns its index (-1 when a key already sits at that time).</summary>
        public int AddKey(Keyframe key)
        {
            // Plan 2359 (slice G): a key later than every key already here appends. The scan below would walk to the end and skip the duplicate
            // check (no key at or after its time), so the result is the same, without the O(n) walk per key.
            if (_keys.Count == 0 || _keys[_keys.Count - 1].time < key.time)
            {
                _keys.Add(key);
                return _keys.Count - 1;
            }
            var i = 0;
            while (i < _keys.Count && _keys[i].time < key.time)
                i++;
            if (i < _keys.Count && Math.Abs(_keys[i].time - key.time) < 1e-7f)
                return -1;
            _keys.Insert(i, key);
            return i;
        }

        public int AddKey(float time, float value) => AddKey(new Keyframe(time, value));

        public void RemoveKey(int index) => _keys.RemoveAt(index);

        public int MoveKey(int index, Keyframe key)
        {
            _keys.RemoveAt(index);
            return AddKey(key);
        }

        public float Evaluate(float time)
        {
            if (_keys.Count == 0)
                return 0f;
            if (time <= _keys[0].time)
                return _keys[0].value;
            var last = _keys[_keys.Count - 1];
            if (time >= last.time)
                return last.value;
            var i = 1;
            while (_keys[i].time < time)
                i++;
            var a = _keys[i - 1];
            var b = _keys[i];
            var dt = b.time - a.time;
            if (dt <= 0f)
                return b.value;
            var t = (time - a.time) / dt;
            var t2 = t * t;
            var t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * a.value + (t3 - 2f * t2 + t) * dt * a.outTangent + (-2f * t3 + 3f * t2) * b.value + (t3 - t2) * dt * b.inTangent;
        }

        public static AnimationCurve Linear(float timeStart, float valueStart, float timeEnd, float valueEnd)
        {
            var s = Math.Abs(timeEnd - timeStart) < 1e-12f ? 0f : (valueEnd - valueStart) / (timeEnd - timeStart);
            return new AnimationCurve(new Keyframe(timeStart, valueStart, 0f, s), new Keyframe(timeEnd, valueEnd, s, 0f));
        }

        public static AnimationCurve Constant(float timeStart, float timeEnd, float value) => Linear(timeStart, value, timeEnd, value);

        public static AnimationCurve EaseInOut(float timeStart, float valueStart, float timeEnd, float valueEnd) =>
            new AnimationCurve(new Keyframe(timeStart, valueStart), new Keyframe(timeEnd, valueEnd));
    }

    /// <summary>A colour key of a <see cref="Gradient"/>.</summary>
    public struct GradientColorKey
    {
        public Color color;
        public float time;

        public GradientColorKey(Color col, float time)
        {
            color = col;
            this.time = time;
        }
    }

    /// <summary>An alpha key of a <see cref="Gradient"/>.</summary>
    public struct GradientAlphaKey
    {
        public float alpha;
        public float time;

        public GradientAlphaKey(float alpha, float time)
        {
            this.alpha = alpha;
            this.time = time;
        }
    }

    /// <summary>How a <see cref="Gradient"/> mixes between keys.</summary>
    public enum GradientMode
    {
        Blend = 0,
        Fixed = 1,
    }

    /// <summary>A colour gradient: colour and alpha keys over 0 to 1, blended linearly (or held, in fixed mode) [P: the public reference].</summary>
    public class Gradient
    {
        private GradientColorKey[] _colors = { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) };
        private GradientAlphaKey[] _alphas = { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };

        public GradientMode mode { get; set; }

        public GradientColorKey[] colorKeys
        {
            get => (GradientColorKey[])_colors.Clone();
            set => _colors = Sorted(value, k => k.time) ?? _colors;
        }

        public GradientAlphaKey[] alphaKeys
        {
            get => (GradientAlphaKey[])_alphas.Clone();
            set => _alphas = Sorted(value, k => k.time) ?? _alphas;
        }

        public void SetKeys(GradientColorKey[] colorKeys, GradientAlphaKey[] alphaKeys)
        {
            this.colorKeys = colorKeys;
            this.alphaKeys = alphaKeys;
        }

        public Color Evaluate(float time)
        {
            var c = Pick(_colors, k => k.time, time, out var ca, out var cb, out var ct);
            var a = Pick(_alphas, k => k.time, time, out var aa, out var ab, out var at);
            var col = c ? (mode == GradientMode.Fixed ? cb.color : Color.Lerp(ca.color, cb.color, ct)) : Color.white;
            var alpha = a ? (mode == GradientMode.Fixed ? ab.alpha : aa.alpha + (ab.alpha - aa.alpha) * at) : 1f;
            return new Color(col.r, col.g, col.b, alpha);
        }

        private static T[] Sorted<T>(T[] keys, Func<T, float> time)
        {
            if (keys == null || keys.Length == 0)
                return null;
            var copy = (T[])keys.Clone();
            Array.Sort(copy, (x, y) => time(x).CompareTo(time(y)));
            return copy;
        }

        private static bool Pick<T>(T[] keys, Func<T, float> time, float t, out T a, out T b, out float f)
        {
            a = b = default;
            f = 0f;
            if (keys.Length == 0)
                return false;
            if (t <= time(keys[0]))
            {
                a = b = keys[0];
                return true;
            }
            for (var i = 1; i < keys.Length; i++)
                if (t <= time(keys[i]))
                {
                    a = keys[i - 1];
                    b = keys[i];
                    var dt = time(b) - time(a);
                    f = dt > 0f ? (t - time(a)) / dt : 1f;
                    return true;
                }
            a = b = keys[keys.Length - 1];
            return true;
        }
    }

    /// <summary>A 4x4 matrix, column-major fields <c>mRC</c> (row R, column C) as the public reference names them.</summary>
    public partial struct Matrix4x4
    {
        public float m00, m10, m20, m30;
        public float m01, m11, m21, m31;
        public float m02, m12, m22, m32;
        public float m03, m13, m23, m33;

        public float this[int row, int column]
        {
            get => this[row + column * 4];
            set => this[row + column * 4] = value;
        }

        public float this[int index]
        {
            get => index switch
            {
                0 => m00, 1 => m10, 2 => m20, 3 => m30, 4 => m01, 5 => m11, 6 => m21, 7 => m31,
                8 => m02, 9 => m12, 10 => m22, 11 => m32, 12 => m03, 13 => m13, 14 => m23, 15 => m33,
                _ => throw new IndexOutOfRangeException(),
            };
            set
            {
                switch (index)
                {
                    case 0: m00 = value; break;
                    case 1: m10 = value; break;
                    case 2: m20 = value; break;
                    case 3: m30 = value; break;
                    case 4: m01 = value; break;
                    case 5: m11 = value; break;
                    case 6: m21 = value; break;
                    case 7: m31 = value; break;
                    case 8: m02 = value; break;
                    case 9: m12 = value; break;
                    case 10: m22 = value; break;
                    case 11: m32 = value; break;
                    case 12: m03 = value; break;
                    case 13: m13 = value; break;
                    case 14: m23 = value; break;
                    case 15: m33 = value; break;
                    default: throw new IndexOutOfRangeException();
                }
            }
        }

        public static Matrix4x4 zero => default;

        public static Matrix4x4 identity => new Matrix4x4 { m00 = 1f, m11 = 1f, m22 = 1f, m33 = 1f };

        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b)
        {
            var r = default(Matrix4x4);
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                {
                    var s = 0f;
                    for (var k = 0; k < 4; k++)
                        s += a[i, k] * b[k, j];
                    r[i, j] = s;
                }
            return r;
        }

        public static Vector4 operator *(Matrix4x4 m, Vector4 v) => new Vector4(
            m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03 * v.w,
            m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13 * v.w,
            m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23 * v.w,
            m.m30 * v.x + m.m31 * v.y + m.m32 * v.z + m.m33 * v.w);

        public Vector4 GetRow(int i) => new Vector4(this[i, 0], this[i, 1], this[i, 2], this[i, 3]);

        public Vector4 GetColumn(int i) => new Vector4(this[0, i], this[1, i], this[2, i], this[3, i]);

        public void SetRow(int i, Vector4 v)
        {
            this[i, 0] = v.x;
            this[i, 1] = v.y;
            this[i, 2] = v.z;
            this[i, 3] = v.w;
        }

        public void SetColumn(int i, Vector4 v)
        {
            this[0, i] = v.x;
            this[1, i] = v.y;
            this[2, i] = v.z;
            this[3, i] = v.w;
        }

        public Vector3 MultiplyPoint3x4(Vector3 p) => new Vector3(
            m00 * p.x + m01 * p.y + m02 * p.z + m03,
            m10 * p.x + m11 * p.y + m12 * p.z + m13,
            m20 * p.x + m21 * p.y + m22 * p.z + m23);

        public Vector3 MultiplyPoint(Vector3 p)
        {
            var q = MultiplyPoint3x4(p);
            var w = m30 * p.x + m31 * p.y + m32 * p.z + m33;
            return Math.Abs(w) > 1e-12f ? new Vector3(q.x / w, q.y / w, q.z / w) : q;
        }

        public Vector3 MultiplyVector(Vector3 v) => new Vector3(
            m00 * v.x + m01 * v.y + m02 * v.z,
            m10 * v.x + m11 * v.y + m12 * v.z,
            m20 * v.x + m21 * v.y + m22 * v.z);

        public static Matrix4x4 Translate(Vector3 v)
        {
            var m = identity;
            m.m03 = v.x;
            m.m13 = v.y;
            m.m23 = v.z;
            return m;
        }

        public static Matrix4x4 Scale(Vector3 v) => new Matrix4x4 { m00 = v.x, m11 = v.y, m22 = v.z, m33 = 1f };

        public static Matrix4x4 Rotate(Quaternion q)
        {
            float x = q.x, y = q.y, z = q.z, w = q.w;
            var m = identity;
            m.m00 = 1f - 2f * (y * y + z * z);
            m.m01 = 2f * (x * y - w * z);
            m.m02 = 2f * (x * z + w * y);
            m.m10 = 2f * (x * y + w * z);
            m.m11 = 1f - 2f * (x * x + z * z);
            m.m12 = 2f * (y * z - w * x);
            m.m20 = 2f * (x * z - w * y);
            m.m21 = 2f * (y * z + w * x);
            m.m22 = 1f - 2f * (x * x + y * y);
            return m;
        }

        public static Matrix4x4 TRS(Vector3 pos, Quaternion q, Vector3 s) => Translate(pos) * Rotate(q) * Scale(s);

        /// <summary>An orthographic projection (the OpenGL convention the public reference gives).</summary>
        public static Matrix4x4 Ortho(float left, float right, float bottom, float top, float zNear, float zFar)
        {
            var m = identity;
            m.m00 = 2f / (right - left);
            m.m11 = 2f / (top - bottom);
            m.m22 = -2f / (zFar - zNear);
            m.m03 = -(right + left) / (right - left);
            m.m13 = -(top + bottom) / (top - bottom);
            m.m23 = -(zFar + zNear) / (zFar - zNear);
            return m;
        }
    }

    /// <summary>The machine's graphics facts as mods ask them (a modern desktop's answers [H]: nothing is drawn through the stand-in).</summary>
    public static partial class SystemInfo
    {
        public static string graphicsDeviceVersion => "Periapsis";

        public static string graphicsDeviceName => "Periapsis";

        public static bool supportsInstancing => true;

        // Plan 1835: the API the texture loader reads at start (modsigs: SystemInfo::get_graphicsDeviceType). Values [P]: the script reference's enum.
        // Windows answers Direct3D 11 (the loader's DX11 path), macOS Metal, anything else Vulkan.
        public static UnityEngine.Rendering.GraphicsDeviceType graphicsDeviceType =>
            System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows) ? UnityEngine.Rendering.GraphicsDeviceType.Direct3D11
            : System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX) ? UnityEngine.Rendering.GraphicsDeviceType.Metal
            : UnityEngine.Rendering.GraphicsDeviceType.Vulkan;

        public static int systemMemorySize => 8192;

        public static int graphicsMemorySize => 2048;

        public static string operatingSystem => Environment.OSVersion.ToString();

        public static bool SupportsRenderTextureFormat(RenderTextureFormat format) => true;
    }
}
