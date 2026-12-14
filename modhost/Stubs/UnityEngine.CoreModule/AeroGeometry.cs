// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;

// Plan 1648 (ADR-020): the vector, bounds, mesh, rendering and compute names the aerodynamics mod binds to (the census of its member references, plan
// 1620). Names and signatures are the engine vendor's public script reference's. There is no graphics device behind the compute and command-buffer names:
// a compute shader has no kernels, a dispatch does nothing and a read-back finishes at once with empty data, and the device says it has no compute
// shaders [H: a mod that asks first takes its CPU path; one that does not gets zeros].
namespace UnityEngine
{
    public partial struct Vector3
    {
        public static Vector3 Min(Vector3 a, Vector3 b) => new Vector3(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));

        public static Vector3 Max(Vector3 a, Vector3 b) => new Vector3(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));

        public static float SqrMagnitude(Vector3 v) => v.sqrMagnitude;

        /// <summary>Spherical interpolation of directions and magnitudes, t clamped to 0..1 (script reference: Vector3.Slerp).</summary>
        public static Vector3 Slerp(Vector3 a, Vector3 b, float t)
        {
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            float ma = a.magnitude, mb = b.magnitude;
            if (ma < 1e-12f || mb < 1e-12f)
                return a + (b - a) * t;
            var na = a * (1f / ma);
            var nb = b * (1f / mb);
            var dot = Math.Max(-1f, Math.Min(1f, Dot(na, nb)));
            var angle = (float)Math.Acos(dot);
            var mag = ma + (mb - ma) * t;
            if (angle < 1e-6f)
                return (na + (nb - na) * t).normalized * mag;
            var s = (float)Math.Sin(angle);
            var dir = na * ((float)Math.Sin((1f - t) * angle) / s) + nb * ((float)Math.Sin(t * angle) / s);
            return dir * mag;
        }
    }

    public partial struct Vector4
    {
        public Vector4(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            w = 0f;
        }

        public float this[int index]
        {
            get => index switch { 0 => x, 1 => y, 2 => z, 3 => w, _ => throw new IndexOutOfRangeException() };
            set
            {
                switch (index)
                {
                    case 0: x = value; break;
                    case 1: y = value; break;
                    case 2: z = value; break;
                    case 3: w = value; break;
                    default: throw new IndexOutOfRangeException();
                }
            }
        }

        public static implicit operator Vector4(Vector3 v) => new Vector4(v.x, v.y, v.z, 0f);

        public static implicit operator Vector3(Vector4 v) => new Vector3(v.x, v.y, v.z);
    }

    public partial struct Bounds : IEquatable<Bounds>
    {
        public void SetMinMax(Vector3 min, Vector3 max)
        {
            extents = (max - min) * 0.5f;
            center = min + extents;
        }

        /// <summary>Plan 1865 (KIS's hover test): a ray against the box by the slab method. The distance is to the face the ray enters (0 when the origin
        /// is inside) [H: how the engine measures a start inside the box is not in the reference].</summary>
        public bool IntersectRay(Ray ray, out float distance)
        {
            var min = center - extents;
            var max = center + extents;
            var origin = ray.origin;
            var dir = ray.direction;
            var tmin = float.NegativeInfinity;
            var tmax = float.PositiveInfinity;
            if (!Slab(origin.x, dir.x, min.x, max.x, ref tmin, ref tmax)
                || !Slab(origin.y, dir.y, min.y, max.y, ref tmin, ref tmax)
                || !Slab(origin.z, dir.z, min.z, max.z, ref tmin, ref tmax)
                || tmax < 0f)
            {
                distance = 0f;
                return false;
            }
            distance = tmin > 0f ? tmin : 0f;
            return true;
        }

        private static bool Slab(float origin, float direction, float lo, float hi, ref float tmin, ref float tmax)
        {
            if (Math.Abs(direction) < 1e-12f)
                return origin >= lo && origin <= hi;
            var t1 = (lo - origin) / direction;
            var t2 = (hi - origin) / direction;
            if (t1 > t2)
                (t1, t2) = (t2, t1);
            tmin = Math.Max(tmin, t1);
            tmax = Math.Min(tmax, t2);
            return tmin <= tmax;
        }

        public bool Equals(Bounds other) => center == other.center && extents == other.extents;

        public override bool Equals(object obj) => obj is Bounds b && Equals(b);

        public override int GetHashCode() => center.GetHashCode() ^ (extents.GetHashCode() << 2);

        public static bool operator ==(Bounds a, Bounds b) => a.Equals(b);

        public static bool operator !=(Bounds a, Bounds b) => !a.Equals(b);
    }

    public partial struct Rect
    {
        public void Set(float x, float y, float width, float height)
        {
            this.x = x;
            this.y = y;
            this.width = width;
            this.height = height;
        }
    }

    public partial struct Matrix4x4
    {
        /// <summary>The inverse by cofactors; a singular matrix gives the zero matrix (as the engine does [P]).</summary>
        public Matrix4x4 inverse
        {
            get
            {
                var m = new double[16];
                for (var i = 0; i < 16; i++)
                    m[i] = this[i];
                var inv = new double[16];
                inv[0] = m[5] * m[10] * m[15] - m[5] * m[11] * m[14] - m[9] * m[6] * m[15] + m[9] * m[7] * m[14] + m[13] * m[6] * m[11] - m[13] * m[7] * m[10];
                inv[4] = -m[4] * m[10] * m[15] + m[4] * m[11] * m[14] + m[8] * m[6] * m[15] - m[8] * m[7] * m[14] - m[12] * m[6] * m[11] + m[12] * m[7] * m[10];
                inv[8] = m[4] * m[9] * m[15] - m[4] * m[11] * m[13] - m[8] * m[5] * m[15] + m[8] * m[7] * m[13] + m[12] * m[5] * m[11] - m[12] * m[7] * m[9];
                inv[12] = -m[4] * m[9] * m[14] + m[4] * m[10] * m[13] + m[8] * m[5] * m[14] - m[8] * m[6] * m[13] - m[12] * m[5] * m[10] + m[12] * m[6] * m[9];
                inv[1] = -m[1] * m[10] * m[15] + m[1] * m[11] * m[14] + m[9] * m[2] * m[15] - m[9] * m[3] * m[14] - m[13] * m[2] * m[11] + m[13] * m[3] * m[10];
                inv[5] = m[0] * m[10] * m[15] - m[0] * m[11] * m[14] - m[8] * m[2] * m[15] + m[8] * m[3] * m[14] + m[12] * m[2] * m[11] - m[12] * m[3] * m[10];
                inv[9] = -m[0] * m[9] * m[15] + m[0] * m[11] * m[13] + m[8] * m[1] * m[15] - m[8] * m[3] * m[13] - m[12] * m[1] * m[11] + m[12] * m[3] * m[9];
                inv[13] = m[0] * m[9] * m[14] - m[0] * m[10] * m[13] - m[8] * m[1] * m[14] + m[8] * m[2] * m[13] + m[12] * m[1] * m[10] - m[12] * m[2] * m[9];
                inv[2] = m[1] * m[6] * m[15] - m[1] * m[7] * m[14] - m[5] * m[2] * m[15] + m[5] * m[3] * m[14] + m[13] * m[2] * m[7] - m[13] * m[3] * m[6];
                inv[6] = -m[0] * m[6] * m[15] + m[0] * m[7] * m[14] + m[4] * m[2] * m[15] - m[4] * m[3] * m[14] - m[12] * m[2] * m[7] + m[12] * m[3] * m[6];
                inv[10] = m[0] * m[5] * m[15] - m[0] * m[7] * m[13] - m[4] * m[1] * m[15] + m[4] * m[3] * m[13] + m[12] * m[1] * m[7] - m[12] * m[3] * m[5];
                inv[14] = -m[0] * m[5] * m[14] + m[0] * m[6] * m[13] + m[4] * m[1] * m[14] - m[4] * m[2] * m[13] - m[12] * m[1] * m[6] + m[12] * m[2] * m[5];
                inv[3] = -m[1] * m[6] * m[11] + m[1] * m[7] * m[10] + m[5] * m[2] * m[11] - m[5] * m[3] * m[10] - m[9] * m[2] * m[7] + m[9] * m[3] * m[6];
                inv[7] = m[0] * m[6] * m[11] - m[0] * m[7] * m[10] - m[4] * m[2] * m[11] + m[4] * m[3] * m[10] + m[8] * m[2] * m[7] - m[8] * m[3] * m[6];
                inv[11] = -m[0] * m[5] * m[11] + m[0] * m[7] * m[9] + m[4] * m[1] * m[11] - m[4] * m[3] * m[9] - m[8] * m[1] * m[7] + m[8] * m[3] * m[5];
                inv[15] = m[0] * m[5] * m[10] - m[0] * m[6] * m[9] - m[4] * m[1] * m[10] + m[4] * m[2] * m[9] + m[8] * m[1] * m[6] - m[8] * m[2] * m[5];
                var det = m[0] * inv[0] + m[1] * inv[4] + m[2] * inv[8] + m[3] * inv[12];
                var r = new Matrix4x4();
                if (Math.Abs(det) < 1e-30)
                    return r;
                for (var i = 0; i < 16; i++)
                    r[i] = (float)(inv[i] / det);
                return r;
            }
        }
    }

    public static partial class Mathf
    {
        /// <summary>Gradient noise in 0..1 (classic two-dimensional Perlin noise; the engine's own table is not reproduced [H]).</summary>
        public static float PerlinNoise(float x, float y)
        {
            int xi = (int)Math.Floor(x) & 255, yi = (int)Math.Floor(y) & 255;
            float xf = x - (float)Math.Floor(x), yf = y - (float)Math.Floor(y);
            float u = Fade(xf), v = Fade(yf);
            float g00 = Grad(Hash(xi, yi), xf, yf), g10 = Grad(Hash(xi + 1, yi), xf - 1, yf);
            float g01 = Grad(Hash(xi, yi + 1), xf, yf - 1), g11 = Grad(Hash(xi + 1, yi + 1), xf - 1, yf - 1);
            var n = Lerp(Lerp(g00, g10, u), Lerp(g01, g11, u), v);
            return Clamp01((n + 1f) * 0.5f);
        }

        private static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);

        private static int Hash(int x, int y)
        {
            unchecked
            {
                var h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177;
                return (int)(h ^ (h >> 16)) & 3;
            }
        }

        private static float Grad(int h, float x, float y) => h switch { 0 => x + y, 1 => -x + y, 2 => x - y, _ => -x - y };
    }

    public static partial class Debug
    {
        /// <summary>Whether the engine is a development build (no).</summary>
        public static bool isDebugBuild => false;
    }

    public static partial class SystemInfo
    {
        public static bool supportsComputeShaders => false;

        public static bool usesReversedZBuffer => false;

        /// <summary>Plan 1884: every texture format is supported (Kopernicus's biome map picks its 16-bit path only when one is not [H]: the full path is used).</summary>
        public static bool SupportsTextureFormat(TextureFormat format) => true;
    }

    public partial class Mesh
    {
        public Rendering.IndexFormat indexFormat { get; set; }

        public int subMeshCount { get; set; } = 1;

        public void SetIndices(int[] indices, MeshTopology topology, int submesh) => triangles = indices ?? Array.Empty<int>();

        public void SetIndices(int[] indices, MeshTopology topology, int submesh, bool calculateBounds, int baseVertex) => SetIndices(indices, topology, submesh);
    }

    /// <summary>How a mesh's indices are read (values from the script reference [P]).</summary>
    public enum MeshTopology
    {
        Triangles = 0,
        Quads = 2,
        Lines = 3,
        LineStrip = 4,
        Points = 5,
    }

    /// <summary>Whether a renderer writes motion vectors (kept; values [P]).</summary>
    public enum MotionVectorGenerationMode
    {
        Camera = 0,
        Object = 1,
        ForceNoMotion = 2,
    }

    public partial class Renderer
    {
        public Rendering.LightProbeUsage lightProbeUsage { get; set; }

        public Rendering.ReflectionProbeUsage reflectionProbeUsage { get; set; }

        public MotionVectorGenerationMode motionVectorGenerationMode { get; set; }
    }

    public sealed partial class SkinnedMeshRenderer
    {
        /// <summary>The skinned mesh (none is built from a model here [H]).</summary>
        public Mesh sharedMesh { get; set; }

        /// <summary>A snapshot of the skinned mesh: here the shared mesh's vertices and triangles, unposed [H: no skinning runs].</summary>
        public void BakeMesh(Mesh mesh)
        {
            if (mesh == null || sharedMesh == null)
                return;
            mesh.vertices = sharedMesh.vertices;
            mesh.triangles = sharedMesh.triangles;
            mesh.normals = sharedMesh.normals;
            mesh.bounds = sharedMesh.bounds;
        }
    }

    public partial class Material
    {
        public void SetMatrix(int nameID, Matrix4x4 value)
        {
        }
    }

    public sealed partial class MaterialPropertyBlock
    {
        public void SetTexture(int nameID, Texture value)
        {
        }
    }

    public partial class RenderTexture
    {
        public bool autoGenerateMips { get; set; } = true;

        /// <summary>Plan 1861: whether the texture has mip levels (Kopernicus's buffer manager sets it; kept, nothing is sampled here).</summary>
        public bool useMipMap { get; set; }
    }

    public partial class Camera
    {
        public void SetReplacementShader(Shader shader, string replacementTag)
        {
        }

        public void ResetReplacementShader()
        {
        }
    }

    public static partial class Graphics
    {
        public static void CopyTexture(Texture src, Texture dst)
        {
        }

        public static void ExecuteCommandBuffer(Rendering.CommandBuffer buffer)
        {
        }
    }

    public static partial class GL
    {
        public static Matrix4x4 GetGPUProjectionMatrix(Matrix4x4 proj, bool renderIntoTexture) => proj;

        public static void MultMatrix(Matrix4x4 m)
        {
        }
    }

    /// <summary>A GPU program with kernels. Nothing compiles here: no kernel is found and a dispatch does nothing.</summary>
    public sealed class ComputeShader : Object
    {
        public int FindKernel(string name) => -1;

        public void GetKernelThreadGroupSizes(int kernelIndex, out uint x, out uint y, out uint z)
        {
            x = 1;
            y = 1;
            z = 1;
        }

        public void SetBuffer(int kernelIndex, int nameID, ComputeBuffer buffer)
        {
        }
    }

    /// <summary>A GPU buffer (its element count kept; nothing is uploaded).</summary>
    public sealed class ComputeBuffer : IDisposable
    {
        public ComputeBuffer(int count, int stride)
        {
            this.count = count;
            this.stride = stride;
        }

        public int count { get; }

        public int stride { get; }

        public void SetData<T>(Unity.Collections.NativeArray<T> data, int nativeBufferStartIndex, int computeBufferStartIndex, int count) where T : struct
        {
        }

        public void Release()
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// A wait a mod defines by a condition. As in the script reference it is an enumerator whose <c>MoveNext</c> is <see cref="keepWaiting"/>, so the
    /// host's coroutine runner runs it as a nested routine that yields one frame at a time until the condition lets go.
    /// </summary>
    public abstract class CustomYieldInstruction : System.Collections.IEnumerator
    {
        public abstract bool keepWaiting { get; }

        public object Current => null;

        public bool MoveNext() => keepWaiting;

        public virtual void Reset()
        {
        }
    }

    /// <summary>A coroutine wait that ends when the condition is true.</summary>
    public sealed class WaitUntil : CustomYieldInstruction
    {
        private readonly Func<bool> _predicate;

        public WaitUntil(Func<bool> predicate) => _predicate = predicate;

        public override bool keepWaiting => _predicate == null || !_predicate();
    }

    /// <summary>A coroutine wait that ends when the condition is false.</summary>
    public sealed class WaitWhile : CustomYieldInstruction
    {
        private readonly Func<bool> _predicate;

        public WaitWhile(Func<bool> predicate) => _predicate = predicate;

        public override bool keepWaiting => _predicate != null && _predicate();
    }

    /// <summary>The colour-to-text helpers (script reference: ColorUtility).</summary>
    public static class ColorUtility
    {
        public static string ToHtmlStringRGBA(Color c)
        {
            Color32 b = c;
            return $"{b.r:X2}{b.g:X2}{b.b:X2}{b.a:X2}";
        }

        public static string ToHtmlStringRGB(Color c)
        {
            Color32 b = c;
            return $"{b.r:X2}{b.g:X2}{b.b:X2}";
        }

        /// <summary>Reads <c>#rgb</c>, <c>#rgba</c>, <c>#rrggbb</c> or <c>#rrggbbaa</c> (named colours are not read [H]).</summary>
        public static bool TryParseHtmlString(string text, out Color color)
        {
            color = Color.black;
            if (string.IsNullOrEmpty(text) || text[0] != '#')
                return false;
            var h = text.Substring(1);
            if (h.Length == 3 || h.Length == 4)
            {
                var e = new char[h.Length * 2];
                for (var i = 0; i < h.Length; i++)
                    e[2 * i] = e[2 * i + 1] = h[i];
                h = new string(e);
            }
            if ((h.Length != 6 && h.Length != 8) || !uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var v))
                return false;
            if (h.Length == 6)
                v = (v << 8) | 0xFF;
            color = new Color32((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }
    }
}

namespace UnityEngine.Assertions
{
    /// <summary>The exception a failed engine assertion throws.</summary>
    public class AssertionException : Exception
    {
        public AssertionException(string message, string userMessage) : base(message) => this.userMessage = userMessage;

        public string userMessage { get; }
    }
}

namespace UnityEngine.Rendering
{
    public enum IndexFormat
    {
        UInt16 = 0,
        UInt32 = 1,
    }

    public enum LightProbeUsage
    {
        Off = 0,
        BlendProbes = 1,
        UseProxyVolume = 2,
        CustomProvided = 4,
    }

    public enum ReflectionProbeUsage
    {
        Off = 0,
        BlendProbes = 1,
        BlendProbesAndSkybox = 2,
        Simple = 3,
    }

    public enum RenderTextureSubElement
    {
        Color = 0,
        Depth = 1,
        Stencil = 2,
        Default = 3,
    }

    /// <summary>Names a render target (the texture is kept).</summary>
    public partial struct RenderTargetIdentifier
    {
        public RenderTargetIdentifier(Texture texture) => Texture = texture;

        public Texture Texture { get; }

        public static implicit operator RenderTargetIdentifier(Texture texture) => new RenderTargetIdentifier(texture);
    }

    /// <summary>Plan 1861: the culling-pass points a command buffer attaches to (the type only; the values are not read by the stand-in [H]).</summary>
    public enum CameraEvent
    {
        BeforeSkybox = 0,
        AfterSkybox = 1,
        BeforeForwardOpaque = 2,
        AfterForwardOpaque = 3,
    }

    /// <summary>A recorded list of draw and compute commands. Nothing runs them here.</summary>
    public partial class CommandBuffer : IDisposable
    {
        public string name { get; set; } = "";

        /// <summary>Plan 1861: a global vector a shader reads (Kopernicus's shadow buffers set them; nothing is rendered here, so none is kept).</summary>
        public void SetGlobalVector(int nameID, Vector4 value)
        {
        }

        public void Clear()
        {
        }

        public void BeginSample(string name)
        {
        }

        public void EndSample(string name)
        {
        }

        public void ClearRenderTarget(bool clearDepth, bool clearColor, Color backgroundColor)
        {
        }

        public void DrawRenderer(Renderer renderer, Material material)
        {
        }

        public void DispatchCompute(ComputeShader computeShader, int kernelIndex, int threadGroupsX, int threadGroupsY, int threadGroupsZ)
        {
        }

        public void SetComputeTextureParam(ComputeShader computeShader, int kernelIndex, int nameID, RenderTargetIdentifier rt, int mipLevel, RenderTextureSubElement element)
        {
        }

        public void SetRenderTarget(RenderTargetIdentifier rt)
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>A read-back of GPU data: done at once, no error, and empty (nothing was drawn) [H].</summary>
    public struct AsyncGPUReadbackRequest
    {
        public bool done => true;

        public bool hasError => false;

        public void WaitForCompletion()
        {
        }

        public Unity.Collections.NativeArray<T> GetData<T>(int layer = 0) where T : struct => new Unity.Collections.NativeArray<T>(0, Unity.Collections.Allocator.Temp);
    }

    public static class AsyncGPUReadback
    {
        public static AsyncGPUReadbackRequest RequestIntoNativeArray<T>(ref Unity.Collections.NativeArray<T> output, ComputeBuffer src, int size, int offset,
            Action<AsyncGPUReadbackRequest> callback) where T : struct
        {
            var r = new AsyncGPUReadbackRequest();
            callback?.Invoke(r);
            return r;
        }

        public static AsyncGPUReadbackRequest RequestIntoNativeArray<T>(ref Unity.Collections.NativeArray<T> output, Texture src, int mipIndex,
            Action<AsyncGPUReadbackRequest> callback) where T : struct
        {
            var r = new AsyncGPUReadbackRequest();
            callback?.Invoke(r);
            return r;
        }
    }
}

namespace Unity.Collections
{
    /// <summary>A view of part of a native array (copies the range here [H: writes do not reach the source array]).</summary>
    public struct NativeSlice<T> where T : struct
    {
        private readonly T[] _items;

        internal NativeSlice(T[] items) => _items = items;

        public int Length => _items?.Length ?? 0;

        public T this[int index]
        {
            get => _items[index];
            set => _items[index] = value;
        }

        public static implicit operator NativeSlice<T>(NativeArray<T> array) => new NativeSlice<T>(array.IsCreated ? array.ToArray() : Array.Empty<T>());

        public Enumerator GetEnumerator() => new Enumerator(this);

        public struct Enumerator
        {
            private readonly NativeSlice<T> _slice;
            private int _i;

            internal Enumerator(NativeSlice<T> slice)
            {
                _slice = slice;
                _i = -1;
            }

            public bool MoveNext() => ++_i < _slice.Length;

            public T Current => _slice[_i];
        }
    }
}

namespace Unity.Jobs
{
    /// <summary>A job run once per index.</summary>
    public interface IJobParallelFor
    {
        void Execute(int index);
    }

    public static partial class IJobParallelForExtensions
    {
        /// <summary>
        /// Runs every index on worker threads and returns when they are all done (plan 2297; plan 1634 ran them in turn on the calling thread).
        /// The handle is complete, so Complete returns at once. <c>PERIAPSIS_JOBS_SERIAL=1</c> restores the serial run.
        /// </summary>
        public static JobHandle Schedule<T>(this T jobData, int arrayLength, int innerloopBatchCount, JobHandle dependsOn = default) where T : struct, IJobParallelFor
        {
            JobParallelRun.Run(jobData, arrayLength, innerloopBatchCount);
            return default;
        }
    }
}

namespace JetBrains.Annotations
{
    [AttributeUsage(AttributeTargets.All)]
    public sealed class NotNullAttribute : Attribute
    {
    }

    // Plan 2332: the other code-annotation attributes the engine's core module carries that the realism set's DLLs reference (no effect). The chute
    // mod's PublicAPI was missing, so its assembly's types did not load, and the aerodynamics mod's addon scan over every assembly threw before it read
    // its own settings (its body table stayed empty: KeyNotFoundException on the home index in its flight window).

    /// <summary>Marks a public API (no effect).</summary>
    [AttributeUsage(AttributeTargets.All, Inherited = false)]
    public sealed class PublicAPIAttribute : Attribute
    {
        public PublicAPIAttribute()
        {
        }

        public PublicAPIAttribute(string comment) => Comment = comment;

        public string Comment { get; }
    }

    /// <summary>Marks a value that may be null (no effect).</summary>
    [AttributeUsage(AttributeTargets.All)]
    public sealed class CanBeNullAttribute : Attribute
    {
    }

    /// <summary>Marks a format method and its format parameter (no effect).</summary>
    [AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Delegate)]
    public sealed class StringFormatMethodAttribute : Attribute
    {
        public StringFormatMethodAttribute(string formatParameterName) => FormatParameterName = formatParameterName;

        public string FormatParameterName { get; }
    }
}
