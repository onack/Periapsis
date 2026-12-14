// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;

// Plan 1621 (ADR-020): the camera names 10 corpus DLLs bind to (the load census of plan 1620; members from modsigs). Behaviour from the engine vendor's
// public script reference: a perspective (or orthographic) camera at its transform, looking along its forward axis, projecting onto the screen
// (Screen.width x Screen.height pixels, origin bottom left) and the viewport (0..1). Nothing is rendered: Render() does nothing and a target texture
// stays empty. The main camera is one object the layer makes on first ask, at the world origin [H: our heads' cameras are not mirrored yet].
namespace UnityEngine
{
    /// <summary>What a camera clears its view to. Values <c>[P]</c> (the script reference's order, Skybox first at 1).</summary>
    public enum CameraClearFlags
    {
        Skybox = 1,
        Color = 2,
        SolidColor = 2,
        Depth = 3,
        Nothing = 4,
    }

    /// <summary>Extra textures a camera makes. Flags <c>[P]</c>.</summary>
    [Flags]
    public enum DepthTextureMode
    {
        None = 0,
        Depth = 1,
        DepthNormals = 2,
        MotionVectors = 4,
    }

    /// <summary>How transparent objects are sorted. Values <c>[P]</c>.</summary>
    public enum TransparencySortMode
    {
        Default = 0,
        Perspective = 1,
        Orthographic = 2,
        CustomAxis = 3,
    }

    /// <summary>A texture a camera can draw into (nothing is drawn).</summary>
    public partial class RenderTexture : Texture
    {
        public RenderTexture(int width, int height, int depth)
        {
            this.width = width;
            this.height = height;
            _depth = depth;
        }

        // Plan 1625: what 2 to 4 corpus DLLs call; nothing is drawn into it.
        public RenderTexture(int width, int height, int depth, RenderTextureFormat format) : this(width, height, depth)
        {
        }

        public RenderTexture(int width, int height, int depth, RenderTextureFormat format, RenderTextureReadWrite readWrite) : this(width, height, depth)
        {
        }

        /// <summary>Plan 1634 (RasterPropMonitor): with a mip count (not kept).</summary>
        public RenderTexture(int width, int height, int depth, RenderTextureFormat format, int mipCount) : this(width, height, depth)
        {
        }

        /// <summary>Plan 1634: the depth buffer's bits, as made.</summary>
        public int depth => _depth;

        private int _depth;

        /// <summary>Plan 1634: marks the contents as not needed (nothing is held).</summary>
        public void DiscardContents()
        {
        }

        /// <summary>Plan 1634 (RasterPropMonitor): a temporary texture with format and colour space (not kept [H]).</summary>
        public static RenderTexture GetTemporary(int width, int height, int depthBuffer, RenderTextureFormat format, RenderTextureReadWrite readWrite) =>
            new RenderTexture(width, height, depthBuffer);

        private bool _created;

        public bool Create() => _created = true;

        public bool IsCreated() => _created;

        public void Release() => _created = false;

        public bool isPowerOfTwo { get; set; }

        /// <summary>Plan 1631 (Kerbal Actuators): the sample count (kept; nothing is drawn).</summary>
        public int antiAliasing { get; set; } = 1;

        public static RenderTexture active { get; set; }

        public static RenderTexture GetTemporary(int width, int height, int depthBuffer = 0) => new RenderTexture(width, height, depthBuffer);

        /// <summary>Plan 1628: with format, colour space and anti-aliasing (SCANsat); those are not kept [H].</summary>
        public static RenderTexture GetTemporary(int width, int height, int depthBuffer, RenderTextureFormat format, RenderTextureReadWrite readWrite, int antiAliasing) =>
            new RenderTexture(width, height, depthBuffer);

        public static void ReleaseTemporary(RenderTexture temp)
        {
        }
    }

    /// <summary>Plan 1625: render texture formats (script reference order [P]).</summary>
    public enum RenderTextureFormat
    {
        ARGB32 = 0,
        Depth = 1,
        ARGBHalf = 2,
        Shadowmap = 3,
        RGB565 = 4,
        ARGB4444 = 5,
        ARGB1555 = 6,
        Default = 7,
    }

    /// <summary>Plan 1625: colour space of a render texture (script reference order [P]).</summary>
    public enum RenderTextureReadWrite
    {
        Default = 0,
        Linear = 1,
        sRGB = 2,
    }

    /// <summary>Plan 1625: drawing calls (nothing is drawn here; a mod's texture copy keeps its pixels where they were [H]).</summary>
    public static partial class Graphics
    {
        /// <summary>Plan 1634 (RasterPropMonitor): draws a mesh now. Plan 1644: into the active render texture (<see cref="SoftRaster"/>; the matrix is not applied [H]).</summary>
        public static void DrawMeshNow(Mesh mesh, Matrix4x4 matrix) => SoftRaster.DrawMesh(mesh);

        /// <summary>Plan 1634 (Contract Configurator): a texture's region with borders and a tint (nothing is drawn).</summary>
        /// <summary>Plan 1647: every overload draws into the active render texture through <see cref="SoftRaster.DrawTexture"/> (none active: nothing;
        /// borders are not applied [H]).</summary>
        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Color color, Material mat)
            => SoftRaster.DrawTexture(screenRect, texture, sourceRect, color);

        public static void DrawTexture(Rect screenRect, Texture texture)
            => SoftRaster.DrawTexture(screenRect, texture, new Rect(0f, 0f, 1f, 1f), new Color(1f, 1f, 1f, 1f));

        public static void DrawTexture(Rect screenRect, Texture texture, Material mat)
            => SoftRaster.DrawTexture(screenRect, texture, new Rect(0f, 0f, 1f, 1f), new Color(1f, 1f, 1f, 1f));

        /// <summary>Plan 1628: with border sizes (SCANsat).</summary>
        public static void DrawTexture(Rect screenRect, Texture texture, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Material mat)
            => SoftRaster.DrawTexture(screenRect, texture, new Rect(0f, 0f, 1f, 1f), new Color(1f, 1f, 1f, 1f));

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Color color)
            => SoftRaster.DrawTexture(screenRect, texture, sourceRect, color);

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Material mat)
            => SoftRaster.DrawTexture(screenRect, texture, sourceRect, new Color(1f, 1f, 1f, 1f));

        /// <summary>Plan 1633: instanced mesh drawing (ReStock). Nothing is drawn through the stand-in [H].</summary>
        public static void DrawMeshInstanced(Mesh mesh, int submeshIndex, Material material, Matrix4x4[] matrices, int count, MaterialPropertyBlock properties,
            UnityEngine.Rendering.ShadowCastingMode castShadows, bool receiveShadows, int layer)
        {
        }

        /// <summary>Plan 2275: the copy is not performed (nothing is drawn here); under PERIAPSIS_CAMERA_DIAG the call is counted and the first ones logged.</summary>
        public static void Blit(Texture source, RenderTexture dest) => CameraRaster.NoteCopy("Graphics.Blit", source, dest);

        public static void Blit(Texture source, RenderTexture dest, Material mat) => CameraRaster.NoteCopy("Graphics.Blit", source, dest);

        public static void Blit(Texture source, RenderTexture dest, Material mat, int pass) => CameraRaster.NoteCopy("Graphics.Blit", source, dest);
    }

    /// <summary>Plan 1625: the application (4 corpus DLLs): where it runs and quitting (refused: a mod does not end the game here [H]).</summary>
    public static class Application
    {
        public static bool isPlaying => true;

        public static bool isEditor => false;

        public static string unityVersion => "2019.4.18f1";

        public static string version => "1.12.5";

        /// <summary>
        /// Plan 2159: where the host says the data folder is (a stand-in member: the engine has none). Set by the game stand-ins (<c>GameHooks</c>);
        /// unset, <see cref="dataPath"/> is empty.
        /// </summary>
        public static Func<string> DataPathSource;

        /// <summary>
        /// The engine data folder, <c>&lt;root&gt;/KSP_x64_Data</c> with forward slashes as the player gives it (plan 2159; plan 1789 had it empty, so a
        /// path built from it was relative to the working folder and a mod that makes a URI of it threw). The root is the one the mods see
        /// (<c>KSPUtil.ApplicationRootPath</c>), the run's write overlay for a protected install, so what a mod writes under it never reaches the install.
        /// </summary>
        public static string dataPath => DataPathSource?.Invoke() ?? "";

        public static string persistentDataPath => System.IO.Path.GetTempPath();

        public static RuntimePlatform platform => System.OperatingSystem.IsWindows() ? RuntimePlatform.WindowsPlayer
            : System.OperatingSystem.IsMacOS() ? RuntimePlatform.OSXPlayer : RuntimePlatform.LinuxPlayer;

        public static int targetFrameRate { get; set; } = -1;

        public static bool runInBackground { get; set; } = true;

        public static void Quit()
        {
        }

        public static void OpenURL(string url)
        {
        }
    }

    /// <summary>Plan 1625: platforms (script reference values [P]).</summary>
    public enum RuntimePlatform
    {
        OSXEditor = 0,
        OSXPlayer = 1,
        WindowsPlayer = 2,
        WindowsEditor = 7,
        LinuxPlayer = 13,
        LinuxEditor = 16,
    }

    /// <summary>Plan 1625: marks a private field the engine serializes (4 corpus DLLs).</summary>
    /// <summary>Plan 1634 (RasterPropMonitor): serialize a field by reference (kept as a marker; the layer's prefab copy treats it as a serialized field [H]).</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeReference : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute
    {
    }

    /// <summary>Plan 1625: how a texture is sampled (script reference order).</summary>
    public enum FilterMode
    {
        Point = 0,
        Bilinear = 1,
        Trilinear = 2,
    }

    /// <summary>Plan 1625: how a texture repeats (script reference order).</summary>
    public enum TextureWrapMode
    {
        Repeat = 0,
        Clamp = 1,
        Mirror = 2,
        MirrorOnce = 3,
    }

    /// <summary>Plan 1625: a mesh a mod builds (kept as set; nothing is drawn).</summary>
    public partial class Mesh : Object
    {
        private Vector3[] _vertices = Array.Empty<Vector3>();
        private int[] _triangles = Array.Empty<int>();
        private Vector3[] _normals = Array.Empty<Vector3>();
        private Vector2[] _uv = Array.Empty<Vector2>();
        private Color32[] _colors32 = Array.Empty<Color32>();

        /// <summary>
        /// Plan 1774 (not a loader literal): counts the changes to the mesh's data (vertices, triangles, normals, uvs, colours). A mod that rebuilds a mesh it
        /// already holds (Procedural Parts writes its sides and ends in place) changes this without changing the mesh's identity.
        /// </summary>
        public int Revision
        {
            get => _revision;
            private set
            {
                _revision = value;
                PeriapsisAnyRevision++;
            }
        }

        private int _revision;

        /// <summary>
        /// Plan 2092 (not a loader literal): counts every change of any mesh's <see cref="Revision"/>. A cache of what depends on meshes' data (the render
        /// read's list of the model objects a mod gave a mesh of its own) is valid while this is unchanged.
        /// </summary>
        public static int PeriapsisAnyRevision;

        public Vector3[] vertices { get => _vertices; set { _vertices = value; Revision++; } }

        public int[] triangles { get => _triangles; set { _triangles = value; Revision++; } }

        public Vector3[] normals { get => _normals; set { _normals = value; Revision++; } }

        public Vector2[] uv { get => _uv; set { _uv = value; Revision++; } }

        public Color32[] colors32 { get => _colors32; set { _colors32 = value; Revision++; } }

        public int vertexCount => vertices.Length;

        /// <summary>Plan 1818: the stand-in keeps every mesh's data in memory, so a mesh is always readable (FAR's wing outline reads the vertices of a
        /// mesh only when it is readable; a missing member threw MissingMethodException and the wing panels were never made).</summary>
        public bool isReadable => true;

        public Bounds bounds { get; set; }

        public void SetVertices(List<Vector3> v) => vertices = v.ToArray();

        public void SetColors(List<Color32> c) => colors32 = c.ToArray();

        public void SetUVs(int channel, List<Vector2> u)
        {
            if (channel == 0)
                uv = u.ToArray();
        }

        public void SetTriangles(int[] t, int submesh) => triangles = t;

        // Plan 1633: the list forms and tangents (ReStock).
        public void SetTriangles(List<int> t, int submesh) => triangles = t.ToArray();

        public void SetNormals(List<Vector3> n) => normals = n.ToArray();

        public Vector4[] tangents { get; set; } = Array.Empty<Vector4>();

        public void SetTangents(List<Vector4> t) => tangents = t.ToArray();

        // Plan 1634 (RasterPropMonitor): the ranged list forms (a slice of the list) and the upload, which keeps nothing to free.
        public void SetVertices(List<Vector3> v, int start, int length) => vertices = v.GetRange(start, length).ToArray();

        public void SetColors(List<Color32> c, int start, int length) => colors32 = c.GetRange(start, length).ToArray();

        public void SetTangents(List<Vector4> t, int start, int length) => tangents = t.GetRange(start, length).ToArray();

        public void SetUVs(int channel, List<Vector2> u, int start, int length)
        {
            if (channel == 0)
                uv = u.GetRange(start, length).ToArray();
        }

        public void SetTriangles(List<int> t, int start, int length, int submesh, bool calculateBounds = true, int baseVertex = 0) =>
            triangles = t.GetRange(start, length).ConvertAll(i => i + baseVertex).ToArray();

        public void SetTriangles(List<ushort> t, int start, int length, int submesh, bool calculateBounds = true, int baseVertex = 0) =>
            triangles = t.GetRange(start, length).ConvertAll(i => i + baseVertex).ToArray();

        public void UploadMeshData(bool markNoLongerReadable)
        {
        }

        /// <summary>Plan 1634: joins meshes into this one, each moved by its matrix (vertices, triangles; the first mesh's other arrays are not joined [H]).</summary>
        public void CombineMeshes(CombineInstance[] combine)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            foreach (var c in combine)
            {
                if (c.mesh == null)
                    continue;
                var at = verts.Count;
                foreach (var v in c.mesh.vertices)
                    verts.Add(c.transform.MultiplyPoint3x4(v));
                foreach (var i in c.mesh.triangles)
                    tris.Add(at + i);
            }
            vertices = verts.ToArray();
            triangles = tris.ToArray();
            RecalculateBounds(); // the engine's combine sets the bounds of the joined mesh (KIS reads a part's volume from them)
        }

        public void Clear()
        {
            vertices = Array.Empty<Vector3>();
            triangles = Array.Empty<int>();
        }

        public void RecalculateNormals()
        {
        }

        public void RecalculateBounds()
        {
            var b = new Bounds(vertices.Length > 0 ? vertices[0] : Vector3.zero, Vector3.zero);
            foreach (var v in vertices)
                b.Encapsulate(v);
            bounds = b;
        }
    }

    /// <summary>Plan 1634: one mesh of a combine and where it goes.</summary>
    public struct CombineInstance
    {
        public Mesh mesh { get; set; }
        public Matrix4x4 transform { get; set; }
        public int subMeshIndex { get; set; }
    }

    /// <summary>Plan 1625: holds a mesh for a renderer.</summary>
    public class MeshFilter : Component
    {
        /// <summary>
        /// The filter's own mesh. Plan 1642: made on first read when the filter has none (script reference: <c>MeshFilter.mesh</c> instantiates);
        /// the autopilot's debug sphere clears and fills a fresh filter's mesh [C: a null reference before].
        /// </summary>
        public Mesh mesh
        {
            get
            {
                if (_mesh is null)
                {
                    _mesh = new Mesh();
                    PeriapsisMeshVersion++;
                }
                return _mesh;
            }
            set
            {
                _mesh = value;
                PeriapsisMeshVersion++;
            }
        }

        private Mesh _mesh;

        /// <summary>The shared mesh: null when none was set (no mesh is made by reading it).</summary>
        public Mesh sharedMesh
        {
            get => _mesh;
            set
            {
                _mesh = value;
                PeriapsisMeshVersion++;
            }
        }

        /// <summary>
        /// Plan 2092 (not a loader literal): counts every time any filter's mesh is set (or made by a first read of <see cref="mesh"/>). With
        /// <see cref="Mesh.PeriapsisAnyRevision"/> it says whether any object's mesh can have changed.
        /// </summary>
        public static int PeriapsisMeshVersion;
    }

    /// <summary>Plan 1625: the engine's built-in resources: none here, a load returns null [H].</summary>
    public static class Resources
    {
        public static Object Load(string path) => null;

        public static Object Load(string path, Type systemTypeInstance) => null;

        public static T Load<T>(string path) where T : Object => null;

        /// <summary>Plan 1626: every loaded object of a type, active or not (SCANsat looks up its own components) [P: the script reference].</summary>
        public static T[] FindObjectsOfTypeAll<T>() where T : Object => Array.ConvertAll(Object.FindAll(typeof(T), activeOnly: false), o => (T)o);

        /// <summary>Plan 1865 (KIS destroys its pointer with it): nothing is unloaded here, and the operation is done at once [H: the engine's unload of
        /// unreferenced assets is asynchronous; the host has no asset cache to free].</summary>
        public static AsyncOperation UnloadUnusedAssets() => new AsyncOperation();

        /// <summary>Plan 1910: KSPTextureLoader's texture handles unload the texture they hold (<c>void UnloadAsset(Object)</c>, the signature its IL binds).
        /// Nothing is held here beyond the object itself, so the unload does nothing [H: the engine frees an unloaded asset's memory].</summary>
        public static void UnloadAsset(Object asset) { }

        /// <summary>
        /// Plan 1769: the engine returns an array of the requested type (a caller casts it, <c>as Texture[]</c>); the stand-in returned <c>Object[]</c>, so
        /// the cast was null and the procedural tank's texture sets were not built.
        /// </summary>
        public static Object[] FindObjectsOfTypeAll(Type type)
        {
            var found = Object.FindAll(type, activeOnly: false);
            var typed = Array.CreateInstance(type, found.Length);
            var n = 0;
            foreach (var o in found)
                if (o != null && type.IsInstanceOfType(o))
                    typed.SetValue(o, n++);
            var exact = Array.CreateInstance(type, n);
            Array.Copy(typed, exact, n);
            return (Object[])exact;
        }
    }

    /// <summary>Plan 1621: a camera (projection maths only).</summary>
    public partial class Camera : Behaviour
    {
        private static readonly List<Camera> Live = new List<Camera>();
        private static Camera _main;
        private float _aspect = -1f;

        /// <summary>Plan 1861: the callback a camera's culling pass raises (Kopernicus's sun-flare and atmosphere patches add to it); the stand-in culls nothing, so it is never raised [H].</summary>
        public delegate void CameraCallback(Camera cam);

        /// <summary>Plan 1861: the static pre-cull callback (a field in the engine, not an event).</summary>
        public static CameraCallback onPreCull;

        /// <summary>Plan 1861: attaches a command buffer to a culling-pass point (Kopernicus's shadow patch adds one; nothing is rendered here, so it is kept by nobody).</summary>
        public void AddCommandBuffer(UnityEngine.Rendering.CameraEvent evt, UnityEngine.Rendering.CommandBuffer buffer)
        {
        }

        public Camera() => Live.Add(this);

        /// <summary>Plan 2343: drops the destroyed cameras from the list; called when a world ends (only <see cref="allCameras"/> dropped them before).</summary>
        internal static void PeriapsisDropDestroyed() => Live.RemoveAll(c => c.Destroyed);

        /// <summary>The camera tagged main: one the layer makes on first ask [H].</summary>
        public static Camera main
        {
            get
            {
                if (_main == null || _main.Destroyed)
                {
                    var go = new GameObject("Main Camera") { tag = "MainCamera" };
                    _main = go.AddComponent<Camera>();
                }
                return _main;
            }
        }

        public static Camera[] allCameras
        {
            get
            {
                Live.RemoveAll(c => c.Destroyed);
                return Live.ToArray();
            }
        }

        public static int allCamerasCount => allCameras.Length;

        public float fieldOfView { get; set; } = 60f;

        public float nearClipPlane { get; set; } = 0.3f;

        public float farClipPlane { get; set; } = 1000f;

        public bool orthographic { get; set; }

        public float orthographicSize { get; set; } = 5f;

        public float depth { get; set; }

        public int cullingMask { get; set; } = -1;

        public int eventMask { get; set; } = -1;

        public Color backgroundColor { get; set; } = new Color(0.19f, 0.3f, 0.47f, 0f);

        public CameraClearFlags clearFlags { get; set; } = CameraClearFlags.Skybox;

        public DepthTextureMode depthTextureMode { get; set; }

        public TransparencySortMode transparencySortMode { get; set; }

        public RenderTexture targetTexture { get; set; }

        public int pixelWidth => targetTexture?.width ?? Screen.width;

        public int pixelHeight => targetTexture?.height ?? Screen.height;

        public float aspect
        {
            get => _aspect > 0f ? _aspect : pixelHeight > 0 ? (float)pixelWidth / pixelHeight : 1f;
            set => _aspect = value;
        }

        public void ResetAspect() => _aspect = -1f;

        /// <summary>Plan 1901: a camera with a target texture draws its view into it (<see cref="CameraRaster"/>); otherwise nothing is drawn.</summary>
        public void Render() => CameraRaster.Render(this);

        public void CopyFrom(Camera other)
        {
            if (other == null)
                return;
            fieldOfView = other.fieldOfView;
            nearClipPlane = other.nearClipPlane;
            farClipPlane = other.farClipPlane;
            orthographic = other.orthographic;
            orthographicSize = other.orthographicSize;
            cullingMask = other.cullingMask;
            backgroundColor = other.backgroundColor;
            clearFlags = other.clearFlags;
            depth = other.depth;
            if (transform != null && other.transform != null)
            {
                transform.position = other.transform.position;
                transform.rotation = other.transform.rotation;
            }
        }

        private Vector3 Pos => transform?.position ?? Vector3.zero;

        private Quaternion Rot => transform?.rotation ?? Quaternion.identity;

        private float HalfHeightAt(float distance) =>
            orthographic ? orthographicSize : distance * (float)Math.Tan(fieldOfView * Math.PI / 360.0);

        /// <summary>World point to viewport (0..1 across, 0..1 up, z = distance along the view).</summary>
        public Vector3 WorldToViewportPoint(Vector3 position)
        {
            var local = Quaternion.Inverse(Rot) * (position - Pos);
            var h = HalfHeightAt(local.z);
            if (Math.Abs(h) < 1e-9f)
                return new Vector3(0.5f, 0.5f, local.z);
            var w = h * aspect;
            return new Vector3(0.5f + local.x / (2f * w), 0.5f + local.y / (2f * h), local.z);
        }

        public Vector3 WorldToScreenPoint(Vector3 position)
        {
            var v = WorldToViewportPoint(position);
            return new Vector3(v.x * pixelWidth, v.y * pixelHeight, v.z);
        }

        public Vector3 ViewportToWorldPoint(Vector3 position)
        {
            var h = HalfHeightAt(position.z);
            var w = h * aspect;
            var local = new Vector3((position.x - 0.5f) * 2f * w, (position.y - 0.5f) * 2f * h, position.z);
            return Pos + Rot * local;
        }

        public Vector3 ScreenToViewportPoint(Vector3 position) =>
            new Vector3(pixelWidth > 0 ? position.x / pixelWidth : 0f, pixelHeight > 0 ? position.y / pixelHeight : 0f, position.z);

        public Vector3 ScreenToWorldPoint(Vector3 position) => ViewportToWorldPoint(ScreenToViewportPoint(position));

        public Ray ScreenPointToRay(Vector3 position)
        {
            var v = ScreenToViewportPoint(position);
            if (orthographic)
                return new Ray(ViewportToWorldPoint(new Vector3(v.x, v.y, nearClipPlane)), Rot * Vector3.forward);
            var far = ViewportToWorldPoint(new Vector3(v.x, v.y, 1f));
            return new Ray(Pos, far - Pos);
        }
    }
}
