// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

// Plan 1615 (ADR-020): the rendering names a compiled mod refers to (type and member references into UnityEngine.CoreModule, found with
// docs/analysis-tools/modsigs on DMagic.dll), so that modules whose fields hold materials and renderers load and run. Nothing is drawn:
// a material keeps the colours a mod sets so it can read them back; the Godot head draws the part from its own model, not from these.
namespace UnityEngine
{
    /// <summary>Plan 1837: the scene's render settings (Kopernicus's atmosphere fixer names the type). Only the type is modelled: no member read or written by
    /// the loaded mods is stood in here yet [H].</summary>
    public static class RenderSettings
    {
        /// <summary>Plan 1837: the scene's ambient light. Stored as set, so a mod reads back what it wrote; nothing is drawn from it here [H].</summary>
        public static Color ambientLight { get; set; }

        /// <summary>Plan 2340: the fog's start and end distances (the hangar extender scales them). Stored as set; nothing is drawn from them [H: the values].</summary>
        public static float fogStartDistance { get; set; } = 0f;

        /// <summary>Plan 2340: see <see cref="fogStartDistance"/>.</summary>
        public static float fogEndDistance { get; set; } = 300f;
    }

    /// <summary>Base of objects the engine tracks by reference (animation states). Equality is by reference [P] (script reference: TrackedReference).</summary>
    public class TrackedReference
    {
        public static bool operator ==(TrackedReference x, TrackedReference y) => ReferenceEquals(x, y);

        public static bool operator !=(TrackedReference x, TrackedReference y) => !ReferenceEquals(x, y);

        public static implicit operator bool(TrackedReference exists) => !(exists is null);

        public override bool Equals(object o) => ReferenceEquals(this, o);

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }

    /// <summary>A shader, by name only. <see cref="Find"/> returns a named stand-in for any name [H] (no shader library exists here).</summary>
    public sealed partial class Shader : Object
    {
        public static Shader Find(string name) => new Shader { name = name ?? "" };

        /// <summary>Plan 1634 (RasterPropMonitor): whether the shader can run (every stand-in can: nothing runs).</summary>
        public bool isSupported => true;

        private static readonly Dictionary<string, int> Ids = new Dictionary<string, int>();
        private static readonly List<string> Names = new List<string>();

        /// <summary>Plan 1625: a stable number per property name (first come, first numbered [H]: the engine's numbers are its own).</summary>
        public static int PropertyToID(string name)
        {
            name ??= "";
            lock (Ids)
            {
                if (!Ids.TryGetValue(name, out var id))
                {
                    id = Names.Count;
                    Ids[name] = id;
                    Names.Add(name);
                }
                return id;
            }
        }

        internal static string NameOfId(int id)
        {
            lock (Ids)
                return id >= 0 && id < Names.Count ? Names[id] : "#" + id;
        }
    }

    /// <summary>
    /// Plan 1624: texture formats a mod compiles in (values from the engine vendor's public script reference order [P]).
    /// </summary>
    public enum TextureFormat
    {
        Alpha8 = 1,
        ARGB4444 = 2,
        RGB24 = 3,
        RGBA32 = 4,
        ARGB32 = 5,
        RGB565 = 7,
        R16 = 9,
        DXT1 = 10,
        DXT5 = 12,
        RGBA4444 = 13,
        BGRA32 = 14,
    }

    /// <summary>
    /// Plan 1615: a 2D texture (a mod's toolbar icon is one). Plan 1624: one made from code (<c>new Texture2D(w, h)</c>) keeps its pixels in memory so a mod
    /// that paints a map or icon reads them back; <c>Apply</c> uploads nothing (no renderer here) and counts the call (<see cref="AppliedCount"/>).
    /// A new texture's pixels are clear (0,0,0,0) [H]. A texture loaded by name has no pixels (width and height 0).
    /// </summary>
    public partial class Texture2D : Texture
    {
        /// <summary>Plan 1634 (RasterPropMonitor): the mip level streaming should load (kept).</summary>
        public int requestedMipmapLevel { get; set; }

        private Color32[] _colours = Array.Empty<Color32>();

        // Plan 2269: a bundle texture is decoded when its pixels are first needed (see PeriapsisAdoptLazy): the decoded RGBA is kept as it is, and the
        // Color32 array is made only when a pixel is read. Until then the texture holds no pixels of either kind.
        private readonly object _adoptGate = new();
        private Func<byte[]> _adoptedSource;
        private byte[] _adoptedRgba;
        private int _adoptedWidth, _adoptedHeight;

        private Color32[] _pixels
        {
            get { Materialise(); return _colours; }
            set { lock (_adoptGate) { _adoptedSource = null; _adoptedRgba = null; _colours = value; } }
        }

        /// <summary>Runs the pending decode (once); a source that gives nothing leaves the texture without pixels, as a failed load always did.</summary>
        private void DecodeAdopted()
        {
            lock (_adoptGate)
            {
                var source = _adoptedSource;
                if (source is null)
                    return;
                _adoptedSource = null;
                _adoptedRgba = source();
            }
        }

        private void Materialise()
        {
            DecodeAdopted();
            lock (_adoptGate)
            {
                var rgba = _adoptedRgba;
                if (rgba is null)
                    return;
                _adoptedRgba = null;
                var px = new Color32[Math.Max(0, _adoptedWidth * _adoptedHeight)];
                CopyRgbaToColours(rgba, px);
                _colours = px;
            }
        }

        /// <summary>Plan 2298: the layout a block copy of RGBA bytes needs (a Color32 is four bytes, r g b a in that order). Checked once; when it fails the
        /// per-pixel rule runs instead.</summary>
        private static readonly bool Color32IsRgbaBytes = CheckColour32Layout();

        /// <summary>Plan 2298: arrays of this many pixels or more are copied in blocks on the thread pool (memory-bound; each element is written by one block).</summary>
        internal const int ColourParallelPixels = 262144;

        /// <summary>Plan 2298: the pixels in one copy block of <see cref="ColourParallelPixels"/> arrays.</summary>
        internal const int ColourBlockPixels = 65536;

        private static bool CheckColour32Layout()
        {
            if (Unsafe.SizeOf<Color32>() != 4)
                return false;
            var probe = new Color32(1, 2, 3, 4);
            var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref probe, 1));
            return bytes[0] == 1 && bytes[1] == 2 && bytes[2] == 3 && bytes[3] == 4;
        }

        /// <summary>
        /// Plan 2298: fills <paramref name="px"/> from RGBA bytes, four bytes a pixel, in the order they come. The rule is the per-pixel loop it
        /// replaces: a pixel is taken only when its four bytes are all there, and pixels past the bytes stay clear. Same result, bit for bit.
        /// </summary>
        internal static void CopyRgbaToColours(byte[] rgba, Color32[] px)
        {
            var n = Math.Min(px.Length, rgba.Length / 4);
            if (n <= 0)
                return;
            if (!Color32IsRgbaBytes)
            {
                for (var k = 0; k < n; k++)
                    px[k] = new Color32(rgba[4 * k], rgba[4 * k + 1], rgba[4 * k + 2], rgba[4 * k + 3]);
                return;
            }
            if (n >= ColourParallelPixels)
                Parallel.For(0, (n + ColourBlockPixels - 1) / ColourBlockPixels, block =>
                {
                    var from = block * ColourBlockPixels;
                    var to = Math.Min(n, from + ColourBlockPixels);
                    rgba.AsSpan(4 * from, 4 * (to - from)).CopyTo(MemoryMarshal.AsBytes(px.AsSpan(from, to - from)));
                });
            else
                rgba.AsSpan(0, 4 * n).CopyTo(MemoryMarshal.AsBytes(px.AsSpan(0, n)));
        }

        /// <summary>Plan 2298: copies the pixels of <paramref name="src"/> into <paramref name="dst"/> (same length): a bulk copy, in blocks on the thread pool for a large image.</summary>
        internal static void CopyColours(Color32[] src, Color32[] dst)
        {
            var n = src.Length;
            if (n >= ColourParallelPixels)
                Parallel.For(0, (n + ColourBlockPixels - 1) / ColourBlockPixels, block =>
                {
                    var from = block * ColourBlockPixels;
                    Array.Copy(src, from, dst, from, Math.Min(n, from + ColourBlockPixels) - from);
                });
            else
                Array.Copy(src, dst, n);
        }

        /// <summary>The number of pixels the texture holds (decoding a pending texture first), without making its Color32 array.</summary>
        private int StoredPixelCount
        {
            get
            {
                DecodeAdopted();
                lock (_adoptGate)
                    return _adoptedRgba is null ? _colours.Length : Math.Max(0, _adoptedWidth * _adoptedHeight);
            }
        }

        /// <summary>Plan 2050: counts every write to the pixels (a write without Apply still changes them); the visible-pixel answer is kept per count.</summary>
        private int _pixelWrites;
        private int _visibleAtWrites = -1;
        private bool _visible;

        public Texture2D()
        {
        }

        public Texture2D(int width, int height) : this(width, height, TextureFormat.RGBA32, true)
        {
        }

        /// <summary>Plan 1884: the form with a mip count and a colour-space flag (Kopernicus's map compile names it; the count is read as "has a chain", the flag is kept [H]).</summary>
        public Texture2D(int width, int height, TextureFormat textureFormat, int mipCount, bool linear) : this(width, height, textureFormat, mipCount > 1)
        {
        }

        public Texture2D(int width, int height, TextureFormat textureFormat, bool mipChain)
        {
            this.width = Math.Max(0, width);
            this.height = Math.Max(0, height);
            format = textureFormat;
            _pixels = new Color32[this.width * this.height];
        }

        public TextureFormat format { get; private set; } = TextureFormat.RGBA32;

        /// <summary>How many times <see cref="Apply()"/> ran (the host's check that a mod finished a picture).</summary>
        public int AppliedCount { get; private set; }

        public void Apply() { AppliedCount++; PeriapsisVersion++; }

        public void Apply(bool updateMipmaps) => Apply();

        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) => Apply();

        /// <summary>
        /// Plan 1771: takes another texture's size, format and pixels (a stand-in read from a file gets its pixels from a decoded picture, and keeps
        /// its identity: a mod that found it by name still holds the texture the database hands out).
        /// </summary>
        public void PeriapsisAdoptPixels(Texture2D from)
        {
            _pixels = from._pixels;
            width = from.width;
            height = from.height;
            format = from.format;
            PeriapsisSizeFromFile = null;
            _pixelWrites++;
            PeriapsisVersion++;
        }

        /// <summary>
        /// Plan 2050: true when some pixel is not fully transparent. A style's background is drawn only when it shows something: the stand-in skin's
        /// backgrounds are clear 1 x 1 textures, and a mod's painted one has colour. Kept per write, so a scan runs once after each change.
        /// </summary>
        public bool PeriapsisHasVisiblePixels
        {
            get
            {
                if (_visibleAtWrites != _pixelWrites)
                {
                    _visible = false;
                    foreach (var c in _pixels)
                        if (c.a > 0)
                        {
                            _visible = true;
                            break;
                        }
                    _visibleAtWrites = _pixelWrites;
                }
                return _visible;
            }
        }

        /// <summary>Plan 1625 (not a loader literal): counts every change a head must upload again (Apply, a resize, a host load).</summary>
        public int PeriapsisVersion { get; private set; }

        /// <summary>Plan 1625 (not a loader literal): true when the texture holds pixels (made from code, decoded from a bundle, or loaded from an image).</summary>
        public bool PeriapsisHasPixels => StoredPixelCount > 0 && StoredPixelCount == width * height;

        /// <summary>
        /// Plan 2269: the texture's pixels come from <paramref name="decode"/> (RGBA rows bottom first, or null when it cannot decode) on the first
        /// pixel read, a HasPixels query or a size-dependent read, not when it is created. The decoder runs once. Its array is kept as the texture's
        /// own RGBA; the Color32 pixels are made from it only when a pixel is read. The pixels read are those a <see cref="PeriapsisLoadRgba"/> gives.
        /// </summary>
        public void PeriapsisAdoptLazy(int w, int h, TextureFormat textureFormat, Func<byte[]> decode)
        {
            lock (_adoptGate)
            {
                width = Math.Max(0, w);
                height = Math.Max(0, h);
                format = textureFormat;
                _adoptedWidth = width;
                _adoptedHeight = height;
                _adoptedRgba = null;
                _colours = Array.Empty<Color32>();
                _adoptedSource = decode;
            }
            _pixelWrites++;
            PeriapsisVersion++;
        }

        /// <summary>Plan 1625 (not a loader literal): the pixels as RGBA bytes, top row first (the head's picture order; the engine keeps rows bottom first).</summary>
        public byte[] PeriapsisRgbaTopDown()
        {
            var o = new byte[_pixels.Length * 4];
            for (var y = 0; y < height; y++)
            {
                var src = (height - 1 - y) * width;
                for (var x = 0; x < width; x++)
                {
                    var c = _pixels[src + x];
                    var at = (y * width + x) * 4;
                    o[at] = c.r;
                    o[at + 1] = c.g;
                    o[at + 2] = c.b;
                    o[at + 3] = c.a;
                }
            }
            return o;
        }

        /// <summary>Plan 1625 (not a loader literal): replaces size and pixels from RGBA bytes, rows bottom first (a bundle texture, a decoded image).</summary>
        public void PeriapsisLoadRgba(int w, int h, byte[] rgba, TextureFormat textureFormat)
        {
            width = Math.Max(0, w);
            height = Math.Max(0, h);
            format = textureFormat;
            _pixels = new Color32[width * height];
            for (var k = 0; k < _pixels.Length && 4 * k + 3 < rgba.Length; k++)
                _pixels[k] = new Color32(rgba[4 * k], rgba[4 * k + 1], rgba[4 * k + 2], rgba[4 * k + 3]);
            _pixelWrites++;
            PeriapsisVersion++;
        }

        private bool Inside(int x, int y) => x >= 0 && y >= 0 && x < width && y < height;

        public void SetPixel(int x, int y, Color color)
        {
            if (Inside(x, y))
            {
                _pixels[y * width + x] = color;
                _pixelWrites++;
            }
        }

        public Color GetPixel(int x, int y) => Inside(x, y) ? _pixels[y * width + x] : new Color(0f, 0f, 0f, 0f);

        /// <summary>
        /// Plan 1628: the colour at normalised coordinates (u, v), bilinear between the four nearest texel centres, clamped at the edges (SCANsat reads
        /// its palettes so) [P: the wrap mode is not applied, clamp only].
        /// </summary>
        public Color GetPixelBilinear(float u, float v)
        {
            if (width <= 0 || height <= 0 || _pixels.Length != width * height)
                return new Color(0f, 0f, 0f, 0f);
            var fx = u * width - 0.5f;
            var fy = v * height - 0.5f;
            var x0 = (int)Math.Floor(fx);
            var y0 = (int)Math.Floor(fy);
            var tx = fx - x0;
            var ty = fy - y0;
            Color At(int x, int y) => _pixels[Math.Max(0, Math.Min(height - 1, y)) * width + Math.Max(0, Math.Min(width - 1, x))];
            Color Mix(Color a, Color b, float t) => new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
            return Mix(Mix(At(x0, y0), At(x0 + 1, y0), tx), Mix(At(x0, y0 + 1), At(x0 + 1, y0 + 1), tx), ty);
        }

        public void SetPixels32(Color32[] colors) => SetPixels32(0, 0, width, height, colors);

        public void SetPixels32(int x, int y, int blockWidth, int blockHeight, Color32[] colors)
        {
            if (colors == null)
                return;
            _pixelWrites++;
            for (var j = 0; j < blockHeight; j++)
                for (var i = 0; i < blockWidth; i++)
                {
                    var k = j * blockWidth + i;
                    if (k < colors.Length && Inside(x + i, y + j))
                        _pixels[(y + j) * width + x + i] = colors[k];
                }
        }

        /// <summary>A fresh copy of the pixels (a mod may change it). Plan 2298: a bulk copy, in blocks for a large image.</summary>
        public Color32[] GetPixels32()
        {
            var src = _pixels;
            var copy = new Color32[src.Length];
            CopyColours(src, copy);
            return copy;
        }

        public void SetPixels(Color[] colors)
        {
            if (colors == null)
                return;
            _pixelWrites++;
            for (var k = 0; k < colors.Length && k < _pixels.Length; k++)
                _pixels[k] = colors[k];
        }

        public Color[] GetPixels()
        {
            var c = new Color[_pixels.Length];
            for (var k = 0; k < c.Length; k++)
                c[k] = _pixels[k];
            return c;
        }

        /// <summary>Copies from the active render texture's software pixels (<see cref="SoftRaster"/>); with none active there is no screen here, so
        /// the block is cleared [H]. Plan 2360: a mod that scales its icons by drawing them into a render texture and reading them back got blank
        /// pictures while the copy cleared.</summary>
        public void ReadPixels(Rect source, int destX, int destY)
        {
            var rt = RenderTexture.active;
            CameraRaster.NoteCopy("Texture2D.ReadPixels", rt, this);
            _pixelWrites++;
            var src = rt is { width: > 0, height: > 0 } ? rt.PeriapsisPixels : null;
            int sx = (int)source.x, sy = (int)source.y;
            for (var j = 0; j < (int)source.height; j++)
                for (var i = 0; i < (int)source.width; i++)
                    if (Inside(destX + i, destY + j))
                    {
                        int x = sx + i, y = sy + j;
                        _pixels[(destY + j) * width + destX + i] = src != null && x >= 0 && y >= 0 && x < rt!.width && y < rt.height ? src[y * rt.width + x] : default;
                    }
        }

        public bool Resize(int width, int height)
        {
            this.width = Math.Max(0, width);
            this.height = Math.Max(0, height);
            _pixels = new Color32[this.width * this.height];
            _pixelWrites++;
            PeriapsisVersion++;
            return true;
        }
    }

    /// <summary>Plan 1620: a picture cut from a texture (6 corpus DLLs name it; no pixels).</summary>
    public partial class Sprite : Object
    {
        public Texture2D texture { get; private set; }

        public Rect rect { get; private set; }

        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot) => new Sprite { texture = texture, rect = rect, name = texture?.name ?? "" };
    }

    /// <summary>A texture (no pixels).</summary>
    /// <summary>Plan 1910: the anisotropic filtering mode (the values of the engine's enum [H]; the texture loader reads the default).</summary>
    public enum AnisotropicFiltering
    {
        Disable = 0,
        Enable = 1,
        ForceEnable = 2,
    }

    public partial class Texture : Object
    {
        /// <summary>Plan 1835: whether the texture may be created off the main thread (read by the texture loader; kept, nothing is uploaded here).</summary>
        public static bool allowThreadedTextureCreation { get; set; }

        /// <summary>Plan 1910: the default anisotropic filtering of new textures (<c>Texture.get_anisotropicFiltering</c>, read by the texture loader); kept, nothing is filtered here.</summary>
        public static AnisotropicFiltering anisotropicFiltering { get; set; } = AnisotropicFiltering.Disable;

        /// <summary>Plan 1910: the texture's graphics format, which KSPTextureLoader's size estimate reads (<c>Texture.get_graphicsFormat</c>, the signature its IL
        /// binds; the stand-in has no format of its own, so none [H]).</summary>
        public UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat => UnityEngine.Experimental.Rendering.GraphicsFormat.None;

        /// <summary>Plan 1910: how many times the texture's pixels were changed (<c>Texture.get_updateCount</c>, read by the texture loader); none here.</summary>
        public uint updateCount => 0u;

        private int _width;

        private int _height;

        /// <summary>
        /// Plan 1771: a stand-in made from a texture file reads its size from the file's header on first use (its pixels are not loaded). Set by the
        /// database; null for a texture made from code or from a loaded image.
        /// </summary>
        public Func<(int Width, int Height)> PeriapsisSizeFromFile { get; set; }

        public int width
        {
            get
            {
                ResolveSizeFromFile();
                return _width;
            }
            set
            {
                PeriapsisSizeFromFile = null;
                _width = value;
            }
        }

        public int height
        {
            get
            {
                ResolveSizeFromFile();
                return _height;
            }
            set
            {
                PeriapsisSizeFromFile = null;
                _height = value;
            }
        }

        private void ResolveSizeFromFile()
        {
            if (PeriapsisSizeFromFile is not { } read)
                return;
            PeriapsisSizeFromFile = null;
            (_width, _height) = read();
        }

        public FilterMode filterMode { get; set; } = FilterMode.Bilinear; // plan 1625

        public TextureWrapMode wrapMode { get; set; } // plan 1625

        public int anisoLevel { get; set; } = 1;

        /// <summary>Plan 1628: whether the pixels can be read: a texture that holds pixels here can (SCANsat checks before reading) [P].</summary>
        public virtual bool isReadable => true;

        /// <summary>Plan 1663 (KSPCommunityFixes, the texture loader): the mip level count (one: stand-in textures keep only the base level [H]).</summary>
        public int mipmapCount => 1;
    }

    /// <summary>
    /// Plan 1771: the textures the game folder holds, as stand-ins named by their url (the engine has every texture of the install loaded, and a mod
    /// finds one by its name through <c>Resources.FindObjectsOfTypeAll</c>). Set by the native provider; the database answers it. Null: none.
    /// </summary>
    public static class GameDataTextures
    {
        public static Func<IEnumerable<Texture>> All;
    }

    /// <summary>A material: its shader and the named colours and numbers a mod set (read back as set; an unset colour reads black [H], an unset <c>_Color</c> white, plan 1780).</summary>
    public partial class Material : Object
    {
        private readonly Dictionary<string, Color> _colors = new Dictionary<string, Color>();
        private readonly Dictionary<string, float> _floats = new Dictionary<string, float>();

        public Material(Shader shader)
        {
            this.shader = shader;
        }

        /// <summary>Plan 1629: the draw order (kept; nothing is drawn through the stand-in).</summary>
        public int renderQueue { get; set; } = 2000;

        public Material(Material source)
        {
            shader = source?.shader;
            if (source != null)
            {
                foreach (var kv in source._colors)
                    _colors[kv.Key] = kv.Value;
                foreach (var kv in source._floats)
                    _floats[kv.Key] = kv.Value;
                _declared.UnionWith(source._declared);
            }
        }

        private Shader _shader;

        /// <summary>
        /// Plan 1788 (not a loader literal): a change of shader tells the host which renderer holds the material (<see cref="Renderer.PeriapsisMaterialChanged"/>), so a
        /// mod that turns a model object into a depth mask is seen at once.
        /// </summary>
        public Shader shader
        {
            get => _shader;
            set
            {
                _shader = value;
                if (PeriapsisOwner != null)
                    Renderer.PeriapsisMaterialChanged?.Invoke(PeriapsisOwner);
            }
        }

        /// <summary>Plan 1788 (not a loader literal): the renderer that holds this material (its own instance, or the first renderer it was set on).</summary>
        public Renderer PeriapsisOwner { get; set; }

        public Color color
        {
            get => GetColor("_Color");
            set => SetColor("_Color", value);
        }

        public void SetColor(string name, Color value) => _colors[name ?? ""] = value;

        /// <summary>
        /// Plan 1780 (not a loader literal): an unset <c>_Color</c> reads white, the default a Unity shader declares for it [P: the KSP shaders' default; the
        /// stand-in keeps no shader data]. A model's material that never had the colour set (Procedural Parts' sides and ends) was drawn black before.
        /// </summary>
        public Color GetColor(string name) => _colors.TryGetValue(name ?? "", out var c) ? c : (name == "_Color" ? Color.white : Color.black);

        public bool HasProperty(string name) => _colors.ContainsKey(name ?? "") || _floats.ContainsKey(name ?? "") || _declared.Contains(name ?? "");

        /// <summary>Plan 1633: the same by property id (ReStock).</summary>
        public bool HasProperty(int nameID) => HasProperty(Id(nameID));

        /// <summary>Plan 1633: whether the material may be drawn instanced (kept; nothing is drawn).</summary>
        public bool enableInstancing { get; set; }

        private readonly HashSet<string> _declared = new HashSet<string>();

        /// <summary>Plan 1620 (not a loader literal): the host names a property the material's shader has, unset (it reads as the getters' defaults).</summary>
        public void PeriapsisDeclare(string name) => _declared.Add(name ?? "");

        public void SetFloat(string name, float value) => _floats[name ?? ""] = value;

        /// <summary>Plan 1762: shader keywords a mod switches on or off (kept as a set; nothing is compiled through the stand-in).</summary>
        private readonly HashSet<string> _keywords = new HashSet<string>(StringComparer.Ordinal);

        public void EnableKeyword(string keyword) => _keywords.Add(keyword ?? "");

        public void DisableKeyword(string keyword) => _keywords.Remove(keyword ?? "");

        public bool IsKeywordEnabled(string keyword) => _keywords.Contains(keyword ?? "");

        /// <summary>Plan 1628: a vector property, kept as a colour of the same four numbers (read back with <c>GetColor</c>) [H].</summary>
        public void SetVector(string name, Vector4 value) => _colors[name ?? ""] = new Color(value.x, value.y, value.z, value.w);

        /// <summary>
        /// Plan 1628: activates a pass for immediate drawing. Plan 1644: the material is kept for <see cref="Graphics.DrawMeshNow"/>, which draws into the
        /// active render texture with its main texture (<see cref="SoftRaster"/>); true.
        /// </summary>
        public bool SetPass(int pass)
        {
            SoftRaster.Material = this;
            return true;
        }

        public float GetFloat(string name) => _floats.TryGetValue(name ?? "", out var f) ? f : 0f;

        // Plan 1634 (RasterPropMonitor): the same by property id, and a vector read back (the four numbers a colour holds).
        public float GetFloat(int nameID) => GetFloat(Shader.NameOfId(nameID));

        public void SetFloat(int nameID, float value) => SetFloat(Shader.NameOfId(nameID), value);

        public void SetColor(int nameID, Color value) => SetColor(Shader.NameOfId(nameID), value);

        public Vector4 GetVector(string name)
        {
            var c = GetColor(name);
            return new Vector4(c.r, c.g, c.b, c.a);
        }

        // Plan 1625: textures, offsets and scales by property name (or id, Shader.PropertyToID), read back as set; nothing is drawn from them.
        private readonly Dictionary<string, Texture> _textures = new Dictionary<string, Texture>();
        private readonly Dictionary<string, Vector2> _offsets = new Dictionary<string, Vector2>();
        private readonly Dictionary<string, Vector2> _scales = new Dictionary<string, Vector2>();

        private static string Id(int id) => Shader.NameOfId(id);

        public void SetTexture(string name, Texture value) => _textures[name ?? ""] = value;

        public void SetTexture(int nameID, Texture value) => SetTexture(Id(nameID), value);

        public Texture GetTexture(string name) => _textures.TryGetValue(name ?? "", out var t) ? t : null;

        public Texture GetTexture(int nameID) => GetTexture(Id(nameID));

        public void SetTextureOffset(string name, Vector2 value) => _offsets[name ?? ""] = value;

        public void SetTextureOffset(int nameID, Vector2 value) => SetTextureOffset(Id(nameID), value);

        public Vector2 GetTextureOffset(string name) => _offsets.TryGetValue(name ?? "", out var v) ? v : Vector2.zero;

        public void SetTextureScale(string name, Vector2 value) => _scales[name ?? ""] = value;

        public void SetTextureScale(int nameID, Vector2 value) => SetTextureScale(Id(nameID), value);

        /// <summary>An unset scale reads (1, 1) [H].</summary>
        public Vector2 GetTextureScale(string name) => _scales.TryGetValue(name ?? "", out var v) ? v : new Vector2(1f, 1f);

        public Texture mainTexture
        {
            get => GetTexture("_MainTex");
            set => SetTexture("_MainTex", value);
        }

        /// <summary>Plan 1626: the main texture's offset and scale (3 corpus DLLs), as the <c>_MainTex</c> entries.</summary>
        public Vector2 mainTextureOffset
        {
            get => GetTextureOffset("_MainTex");
            set => SetTextureOffset("_MainTex", value);
        }

        public Vector2 mainTextureScale
        {
            get => GetTextureScale("_MainTex");
            set => SetTextureScale("_MainTex", value);
        }
    }

    /// <summary>
    /// A renderer. <see cref="material"/> gives this renderer's own instance (made from <see cref="sharedMaterial"/> on first use), as the script reference
    /// describes; a renderer with no shared material gets a fresh one [H].
    /// </summary>
    public partial class Renderer : Component
    {
        private Material _instance;

        private static readonly List<Renderer> Live = new List<Renderer>();

        /// <summary>Plan 1765 (not a loader literal): every renderer made, for the host to read the mesh and line objects a mod draws (<see cref="PeriapsisHolding"/>).</summary>
        protected Renderer()
        {
            lock (Live)
            {
                Live.Add(this);
                PeriapsisVersion++;
            }
        }

        /// <summary>
        /// Plan 2092 (not a loader literal): counts every change to what <see cref="PeriapsisHolding"/> reads from the renderers themselves: one made, one
        /// dropped from the registry, one switched on or off. With the hierarchy counters (<see cref="Transform.ParentVersion"/>,
        /// <see cref="GameObject.ActiveVersion"/>, <see cref="GameObject.ComponentVersion"/>) unchanged too, the list it fills is the list it filled before.
        /// </summary>
        public static int PeriapsisVersion;

        /// <summary>
        /// Plan 2343: drops the destroyed renderers from the registry; called when a world ends. Only <see cref="PeriapsisHolding"/> dropped them before,
        /// so with no reader the registry kept every ended world through its renderers (a scaled-space renderer's fader held the world).
        /// </summary>
        internal static void PeriapsisDropDestroyed()
        {
            lock (Live)
                if (Live.RemoveAll(r => r.Destroyed) > 0)
                    PeriapsisVersion++;
        }

        /// <summary>Plan 2092 (diagnostics): how many renderers the registry holds (every one made and not yet found destroyed).</summary>
        public static int PeriapsisRegistered
        {
            get
            {
                lock (Live)
                    return Live.Count;
            }
        }

        /// <summary>
        /// Plan 1765 (not a loader literal): the mesh and line renderers that are enabled, on an active object and not destroyed, into <paramref name="into"/>
        /// (cleared first). Destroyed renderers are dropped from the registry here.
        /// </summary>
        public static void PeriapsisHolding(List<Renderer> into)
        {
            into.Clear();
            lock (Live)
            {
                if (Live.RemoveAll(r => r.Destroyed) > 0)
                    PeriapsisVersion++;
                foreach (var r in Live)
                    // Plan 2085: the type test before the object's activity (kept by the object while no hierarchy changed, GameObject.activeInHierarchy).
                    if (r.enabled && (r is MeshRenderer || r is LineRenderer) && r.gameObject != null && r.gameObject.activeInHierarchy)
                        into.Add(r);
            }
        }

        public bool enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value)
                    return;
                _enabled = value;
                PeriapsisVersion++;
            }
        }

        private bool _enabled = true;

        /// <summary>
        /// Plan 1628: the world bounds. Plan 2119 (slice 3): for a renderer of a mesh (a mesh filter's or a skinned renderer's, unposed) the box round the mesh's own
        /// bounds carried by the object's pose, which is what KIS's attach-node icons are tested with; otherwise a zero box at the object's position [H].
        /// </summary>
        public Bounds bounds
        {
            get
            {
                if (transform == null)
                    return new Bounds(Vector3.zero, Vector3.zero);
                var mesh = this is SkinnedMeshRenderer skinned ? skinned.sharedMesh : GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || mesh.vertices.Length == 0)
                    return new Bounds(transform.position, Vector3.zero);
                var local = mesh.bounds;
                var lo = local.min;
                var hi = local.max;
                if (local.size.sqrMagnitude <= 0f)
                {
                    lo = hi = mesh.vertices[0];
                    foreach (var v in mesh.vertices)
                    {
                        lo = Vector3.Min(lo, v);
                        hi = Vector3.Max(hi, v);
                    }
                }
                var toWorld = transform.localToWorldMatrix;
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (var i = 0; i < 8; i++)
                {
                    var corner = toWorld.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? lo.x : hi.x, (i & 2) == 0 ? lo.y : hi.y, (i & 4) == 0 ? lo.z : hi.z));
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                }
                var box = new Bounds(Vector3.zero, Vector3.zero);
                box.SetMinMax(min, max);
                return box;
            }
        }

        /// <summary>Plan 1628: whether a camera sees it. No camera draws through the stand-in: false [H].</summary>
        public bool isVisible => false;

        /// <summary>Plan 1628: the draw order within its layer (kept, not used).</summary>
        public int sortingOrder { get; set; }

        /// <summary>Plan 1634 (RasterPropMonitor): shadow settings (kept; nothing is drawn) and whether it is batched (never here).</summary>
        public UnityEngine.Rendering.ShadowCastingMode shadowCastingMode { get; set; } = UnityEngine.Rendering.ShadowCastingMode.On;

        public bool receiveShadows { get; set; } = true;

        public bool isPartOfStaticBatch => false;

        private Material _shared;

        /// <summary>Plan 1788 (not a loader literal): the renderer that holds a material is the first one it was set on (an instance: the renderer it was made for).</summary>
        public static Action<Renderer> PeriapsisMaterialChanged;

        public Material sharedMaterial
        {
            get => _shared;
            set
            {
                _shared = value;
                if (value != null)
                    value.PeriapsisOwner ??= this;
                PeriapsisMaterialChanged?.Invoke(this);
            }
        }

        /// <summary>
        /// Plan 1780 (not a loader literal): the material the renderer draws with, read without making one: its own instance when one exists (a mod's
        /// <c>renderer.material</c> writes, such as Procedural Parts' textures, land on the instance), else the shared material.
        /// </summary>
        public Material PeriapsisMaterialInUse => _instance ?? sharedMaterial;

        public Material material
        {
            get
            {
                if (_instance == null)
                {
                    _instance = sharedMaterial == null ? new Material((Shader)null) { name = "material (Instance)" } : new Material(sharedMaterial) { name = sharedMaterial.name + " (Instance)" };
                    _instance.PeriapsisOwner = this; // plan 1788
                }
                return _instance;
            }
            set
            {
                _instance = value;
                if (value != null)
                    value.PeriapsisOwner ??= this;
                PeriapsisMaterialChanged?.Invoke(this);
            }
        }

        public Material[] materials
        {
            get => new[] { material };
            set
            {
                _instance = value != null && value.Length > 0 ? value[0] : null;
                if (_instance != null)
                    _instance.PeriapsisOwner ??= this;
                PeriapsisMaterialChanged?.Invoke(this);
            }
        }

        /// <summary>Plan 1633: per-renderer overrides (ReStock); kept, read back by <see cref="GetPropertyBlock"/>.</summary>
        public void SetPropertyBlock(MaterialPropertyBlock properties) => PeriapsisPropertyBlock = properties;

        public void GetPropertyBlock(MaterialPropertyBlock dest) => dest?.CopyFrom(PeriapsisPropertyBlock);

        /// <summary>Plan 1633 (not a loader literal): the block last set.</summary>
        public MaterialPropertyBlock PeriapsisPropertyBlock { get; private set; }
    }

    /// <summary>Plan 1633: per-renderer material overrides (ReStock): colours and numbers by property id, kept as set.</summary>
    public sealed partial class MaterialPropertyBlock
    {
        private readonly Dictionary<int, Color> _colors = new Dictionary<int, Color>();
        private readonly Dictionary<int, float> _floats = new Dictionary<int, float>();

        public void SetColor(int nameID, Color value) => _colors[nameID] = value;

        public void SetColor(string name, Color value) => SetColor(Shader.PropertyToID(name), value);

        public Color GetColor(int nameID) => _colors.TryGetValue(nameID, out var c) ? c : Color.black;

        public void SetFloat(int nameID, float value) => _floats[nameID] = value;

        public float GetFloat(int nameID) => _floats.TryGetValue(nameID, out var f) ? f : 0f;

        public bool isEmpty => _colors.Count == 0 && _floats.Count == 0;

        public void Clear()
        {
            _colors.Clear();
            _floats.Clear();
        }

        internal void CopyFrom(MaterialPropertyBlock other)
        {
            Clear();
            if (other == null)
                return;
            foreach (var kv in other._colors)
                _colors[kv.Key] = kv.Value;
            foreach (var kv in other._floats)
                _floats[kv.Key] = kv.Value;
        }
    }

    /// <summary>A renderer of a mesh (an object of the part model that carries a mesh).</summary>
    public sealed class MeshRenderer : Renderer
    {
    }

    /// <summary>A renderer of a skinned mesh.</summary>
    public sealed partial class SkinnedMeshRenderer : Renderer
    {
    }

    /// <summary>A line renderer: what a mod sets is kept; nothing is drawn.</summary>
    public sealed class LineRenderer : Renderer
    {
        /// <summary>Plan 1629: whether the points are in world space (kept).</summary>
        public bool useWorldSpace { get; set; } = true;

        public Color startColor { get; set; }

        public Color endColor { get; set; }

        public float startWidth { get; set; }

        public float endWidth { get; set; }

        public int positionCount
        {
            get => _points.Length;
            set
            {
                var grown = new Vector3[Math.Max(0, value)];
                Array.Copy(_points, grown, Math.Min(_points.Length, grown.Length));
                _points = grown;
            }
        }

        /// <summary>Plan 1765: the points as set (world space when <see cref="useWorldSpace"/>, else the object's own); read by the host for the head.</summary>
        private Vector3[] _points = new Vector3[2];

        /// <summary>Plan 1765 (not a loader literal): the points as set, without a copy (read only).</summary>
        public IReadOnlyList<Vector3> PeriapsisPoints => _points;

        public void SetPosition(int index, Vector3 position)
        {
            if (index >= 0 && index < _points.Length)
                _points[index] = position;
        }

        public Vector3 GetPosition(int index) => index >= 0 && index < _points.Length ? _points[index] : Vector3.zero;

        public void SetPositions(Vector3[] positions)
        {
            _points = positions != null ? (Vector3[])positions.Clone() : Array.Empty<Vector3>();
        }

        /// <summary>Plan 1634 (Firespitter): the old point-count setter (the count).</summary>
        public void SetVertexCount(int count) => positionCount = count;

        /// <summary>Plan 1634: the old width setter (both widths).</summary>
        public void SetWidth(float start, float end)
        {
            startWidth = start;
            endWidth = end;
        }
    }

    /// <summary>Plan 1861: a flare asset (the type only; the stand-in draws none).</summary>
    public class Flare : Object
    {
    }

    /// <summary>Plan 1859: a lens flare (the stock sun flare's flare; nothing is drawn here).</summary>
    public sealed class LensFlare : Behaviour
    {
        /// <summary>Plan 1861: the speed the flare fades at (Kopernicus's sun-flare patch sets it; kept, not drawn).</summary>
        public float fadeSpeed { get; set; }

        /// <summary>Plan 1861: the flare's brightness and tint (Kopernicus's sun-flare patch sets both; kept, not drawn).</summary>
        public float brightness { get; set; }

        /// <summary>Plan 1861: the flare asset the lens draws (Kopernicus's sun-flare patch reads and sets it; none is drawn here).</summary>
        public Flare flare { get; set; }

        public Color color { get; set; } = Color.white;
    }

    /// <summary>A light (the part model's own lights carry their file's intensity, colour and range; nothing lights anything here).</summary>
    public sealed partial class Light : Behaviour
    {
        public float intensity { get; set; } = 1f;

        /// <summary>Plan 1851: the shadow bias a mod sets (Kopernicus's shadow setup); kept, not applied.</summary>
        public float shadowBias { get; set; }

        /// <summary>Plan 1851: the normal bias of the shadow (Kopernicus's shadow setup sets it); kept, not applied.</summary>
        public float shadowNormalBias { get; set; }

        /// <summary>Plan 1851: the shadow map resolution a mod sets (Kopernicus's shadow setup); kept, not applied.</summary>
        public int shadowCustomResolution { get; set; }

        public float range { get; set; } = 10f;

        public Color color { get; set; } = Color.white;

        /// <summary>Plan 1633: the light's mask texture (ReStock); kept.</summary>
        public Texture cookie { get; set; }

        /// <summary>Plan 1861: the layers the light affects (Kopernicus's sun setup sets it; kept, not applied).</summary>
        public int cullingMask { get; set; }

        /// <summary>Plan 1861: how strongly the light's shadows show (Kopernicus's sun setup sets it; kept, no shadow is drawn here).</summary>
        public float shadowStrength { get; set; } = 1f;
    }

    /// <summary>A ray: an origin and a unit direction (script reference: Ray normalises the direction).</summary>
    public struct Ray
    {
        public Ray(Vector3 origin, Vector3 direction)
        {
            this.origin = origin;
            this.direction = direction.normalized;
        }

        public Vector3 origin { get; set; }

        public Vector3 direction { get; set; }

        public Vector3 GetPoint(float distance) => origin + direction * distance;
    }

    /// <summary>A layer bit mask (an implicit int both ways, script reference).</summary>
    public struct LayerMask
    {
        public int value { get; set; }

        public static implicit operator int(LayerMask mask) => mask.value;

        public static implicit operator LayerMask(int intVal) => new LayerMask { value = intVal };

        /// <summary>
        /// Plan 1625: a layer's number by name: the engine's built-in layers (0 Default, 1 TransparentFX, 2 Ignore Raycast, 4 Water, 5 UI); any other name is
        /// unknown here (-1) [H: the game's own layer names are its project settings].
        /// </summary>
        public static int NameToLayer(string layerName) => layerName switch
        {
            "Default" => 0,
            "TransparentFX" => 1,
            "Ignore Raycast" => 2,
            "Water" => 4,
            "UI" => 5,
            _ => -1,
        };

        public static string LayerToName(int layer) => layer switch
        {
            0 => "Default",
            1 => "TransparentFX",
            2 => "Ignore Raycast",
            4 => "Water",
            5 => "UI",
            _ => "",
        };
    }
}

namespace UnityEngine
{
    /// <summary>Plan 1617: how a drawn texture fits its rectangle (script reference order [P]; the GUI draws textures stretched).</summary>
    public enum ScaleMode
    {
        StretchToFill = 0,
        ScaleAndCrop = 1,
        ScaleToFit = 2,
    }

    /// <summary>Plan 1617: a data object not on a game object (the GUI skin is one).</summary>
    public class ScriptableObject : Object
    {
        /// <summary>Plan 1904: the game's constraint (a ScriptableObject subtype, no new()). Kopernicus's map parsers call it with a type parameter that has
        /// no new() constraint; the stricter stub failed the JIT of Squad/Eeloo's map parser with a VerificationException.</summary>
        public static T CreateInstance<T>() where T : ScriptableObject => (T)System.Activator.CreateInstance(typeof(T), true);
    }
}

namespace UnityEngine
{
    /// <summary>Plan 1629: a frame of reference for a transform operation (values [P]: script reference order).</summary>
    public enum Space
    {
        World = 0,
        Self = 1,
    }

    /// <summary>Plan 1630: the built-in shapes (values [P]: script reference order).</summary>
    public enum PrimitiveType
    {
        Sphere = 0,
        Capsule = 1,
        Cylinder = 2,
        Cube = 3,
        Plane = 4,
        Quad = 5,
    }
}

namespace UnityEngine.Rendering
{
    /// <summary>Plan 1845: the graphics settings Kopernicus's ShadowMan sets (the screen-space shadow shader). Kept, not applied: the head owns the GPU [H].</summary>
    public static class GraphicsSettings
    {
        public static void SetShaderMode(BuiltinShaderType type, BuiltinShaderMode mode)
        {
        }

        public static void SetCustomShader(BuiltinShaderType type, Shader shader)
        {
        }
    }

    /// <summary>Plan 1845: the built-in shader slots Kopernicus replaces (names only; values [P]: the stock enum's order is not read).</summary>
    public enum BuiltinShaderType
    {
        ScreenSpaceShadows = 0,
    }

    /// <summary>Plan 1845: how a built-in shader slot is set (names only).</summary>
    public enum BuiltinShaderMode
    {
        UseCustom = 0,
    }

    /// <summary>Plan 1629: how a renderer casts shadows (values [P]: script reference order); kept, nothing is drawn.</summary>
    public enum ShadowCastingMode
    {
        Off = 0,
        On = 1,
        TwoSided = 2,
        ShadowsOnly = 3,
    }

    /// <summary>Plan 1835: the graphics API the machine runs (values [P]: the script reference's enum; read by the texture loader at start).</summary>
    public enum GraphicsDeviceType
    {
        Null = 4,
        Direct3D11 = 2,
        Direct3D12 = 18,
        Metal = 16,
        OpenGLCore = 17,
        OpenGLES2 = 8,
        OpenGLES3 = 11,
        Vulkan = 21,
    }
}
