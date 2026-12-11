// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;

namespace Periapsis.Data.Bundles;

/// <summary>
/// Plan 1622: a mod's asset bundle (a UnityFS container, docs/08 §1) read whole: every block decompressed (LZ4, none, or plan 1625: LZMA), the serialized file inside parsed
/// with its type trees, and every object decoded through its type tree into plain values (<see cref="BundleObject.Fields"/>). Mods' bundles carry type
/// trees (both corpus bundles, Unity 2019.2.2f1, serialized-file version 20 [C: read]), so no class layout is assumed: field names and shapes come from the
/// file. The container header follows docs/08 and the analysis tool <c>shaderprobe/UnityFS.cs</c>; the serialized-file metadata layout follows docs/14 §3
/// for the header and the publicly documented type-tree "blob" layout for the rest [P: what open-source readers document; each read below is checked
/// against the file (counts, offsets landing on string starts, the metadata ending where the header says)].
/// </summary>
public sealed class BundleFile
{
    public string Path { get; private init; } = "";

    public IReadOnlyList<BundleObject> Objects { get; private init; } = Array.Empty<BundleObject>();

    /// <summary>Objects by their path id in this file.</summary>
    public IReadOnlyDictionary<long, BundleObject> ByPathId { get; private init; } = new Dictionary<long, BundleObject>();

    public string UnityVersion { get; private init; } = "";

    public uint SerializedVersion { get; private init; }

    /// <summary>Plan 2037: the node name of this file's serialized file (its <c>CAB-…</c> name, which another file's externals name).</summary>
    public string SerializedName { get; private init; } = "";

    /// <summary>Plan 2037: the files this one's references may name by file id (file id N is entry N-1).</summary>
    public IReadOnlyList<BundleExternal> Externals { get; private init; } = Array.Empty<BundleExternal>();

    /// <summary>Plan 1625: the container's resource blobs (".resS"/".resource" nodes) by file name; a texture's streamed pixels live in one.</summary>
    public IReadOnlyDictionary<string, byte[]> Resources { get; private init; } = new Dictionary<string, byte[]>();

    /// <summary>
    /// Plan 1625: the bytes a stream reference names (<c>m_StreamData</c>: path, offset, size), matched by the path's file name among <see cref="Resources"/>;
    /// null when the blob or the range is not there.
    /// </summary>
    public byte[]? StreamBytes(string path, long offset, long size)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        if (!Resources.TryGetValue(name, out var blob) || offset < 0 || size < 0 || offset + size > blob.Length)
            return null;
        return blob.AsSpan((int)offset, (int)size).ToArray();
    }

    /// <summary>Reads a bundle file; throws <see cref="InvalidDataException"/> on anything this reader does not handle.</summary>
    public static BundleFile Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var nodes = UnityFsContainer.Nodes(bytes);
        // The serialized file is the node that is not a resource (".resS"/".resource") blob [P].
        var sf = nodes.FirstOrDefault(n => !n.Path.EndsWith(".resS", StringComparison.Ordinal) && !n.Path.EndsWith(".resource", StringComparison.Ordinal));
        if (sf.Data == null)
            throw new InvalidDataException("bundle has no serialized file");
        var parsed = TypeTreeFile.Parse(sf.Data);
        var objects = parsed.Objects;
        return new BundleFile
        {
            Path = path,
            Objects = objects,
            ByPathId = objects.ToDictionary(o => o.PathId),
            UnityVersion = parsed.UnityVersion,
            SerializedVersion = parsed.Version,
            SerializedName = sf.Path,
            Externals = parsed.Externals ?? new List<BundleExternal>(),
            Resources = nodes.Where(n => n.Path != sf.Path).GroupBy(n => n.Path[(n.Path.LastIndexOf('/') + 1)..]).ToDictionary(g => g.Key, g => g.First().Data),
        };
    }
}

/// <summary>
/// Plan 2037: one external file of a serialized file: the asset path the file names (<c>archive:/CAB-…/CAB-…</c> in a bundle) and its path name (the
/// other file's serialized node name, the value to match with <see cref="BundleFile.SerializedName"/>).
/// </summary>
public sealed record BundleExternal(string AssetPath, string PathName);

/// <summary>One decoded object of a bundle.</summary>
public sealed class BundleObject
{
    public long PathId { get; init; }

    public int ClassId { get; init; }

    /// <summary>The type tree's root type name (<c>GameObject</c>, <c>MonoBehaviour</c>, ...).</summary>
    public string TypeName { get; init; } = "";

    /// <summary>
    /// The decoded fields: integers as <see cref="long"/> (or <see cref="ulong"/>), <see cref="float"/>/<see cref="double"/>, <see cref="bool"/>,
    /// <see cref="string"/>, <c>byte[]</c> for byte arrays and typeless data, <see cref="List{T}"/> of object for arrays, and a dictionary for every
    /// composite (a reference is a dictionary with <c>m_FileID</c> and <c>m_PathID</c>).
    /// </summary>
    public Dictionary<string, object?> Fields { get; init; } = new();

    public string Name => Fields.TryGetValue("m_Name", out var n) ? n as string ?? "" : "";
}

/// <summary>The UnityFS container: header, blocks info, blocks (none or LZ4 compression), nodes (docs/08 §1).</summary>
internal static class UnityFsContainer
{
    /// <summary>
    /// The nodes of a UnityFS container, each copied out of the decompressed stream as the blocks decompress (plan 2269: the stream itself is not
    /// built first, so a bundle's resources are not allocated twice).
    /// </summary>
    public static List<(string Path, byte[] Data)> Nodes(byte[] b)
    {
        var r = new BigEndian(b);
        if (r.CStr() != "UnityFS")
            throw new InvalidDataException("not a UnityFS bundle");
        var format = r.U32();
        r.CStr();
        r.CStr();
        var total = r.I64();
        if (total != b.Length)
            throw new InvalidDataException($"declared size {total} != file size {b.Length}");
        uint cInfo = r.U32(), uInfo = r.U32(), flags = r.U32();
        if (format >= 7)
            r.P = (r.P + 15) & ~15;
        var infoAtEnd = (flags & 0x80) != 0;
        var infoOff = infoAtEnd ? b.Length - (int)cInfo : r.P;
        var info = Decompress(b, infoOff, (int)cInfo, (int)uInfo, flags & 0x3F);
        var dataOff = infoAtEnd ? r.P : infoOff + (int)cInfo;
        var q = new BigEndian(info) { P = 16 };
        var nBlocks = (int)q.U32();
        var blocks = new List<(uint U, uint C, ushort F)>();
        for (var i = 0; i < nBlocks; i++)
            blocks.Add((q.U32(), q.U32(), q.U16()));
        var nNodes = (int)q.U32();
        var nodes = new List<(long Off, long Size, string Path)>();
        for (var i = 0; i < nNodes; i++)
        {
            var off = q.I64();
            var size = q.I64();
            q.U32();
            nodes.Add((off, size, q.CStr()));
        }
        var streamLength = blocks.Sum(x => (long)x.U);
        var outs = new byte[nodes.Count][];
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Off < 0 || nodes[i].Size < 0 || nodes[i].Off + nodes[i].Size > streamLength)
                throw new InvalidDataException("bundle node lies outside its data");
            outs[i] = new byte[nodes[i].Size];
        }
        long o = 0;
        var p = dataOff;
        foreach (var bl in blocks)
        {
            var chunk = Decompress(b, p, (int)bl.C, (int)bl.U, bl.F & 0x3Fu);
            var chunkEnd = o + chunk.Length;
            for (var i = 0; i < nodes.Count; i++)
            {
                var from = Math.Max(o, nodes[i].Off);
                var to = Math.Min(chunkEnd, nodes[i].Off + nodes[i].Size);
                if (from < to)
                    Buffer.BlockCopy(chunk, (int)(from - o), outs[i], (int)(from - nodes[i].Off), (int)(to - from));
            }
            o += bl.U;
            p += (int)bl.C;
        }
        var result = new List<(string Path, byte[] Data)>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++)
            result.Add((nodes[i].Path, outs[i]));
        return result;
    }

    private static byte[] Decompress(byte[] src, int off, int len, int dstLen, uint kind) => kind switch
    {
        0 => src.AsSpan(off, dstLen).ToArray(),
        1 => Lzma.Decode(src, off, len, dstLen), // plan 1625: DMagic's, SCANsat's and RasterPropMonitor's bundles
        2 or 3 => Lz4(src, off, len, dstLen),
        _ => throw new InvalidDataException($"compression {kind} not handled"),
    };

    /// <summary>An LZ4 block (the public LZ4 block format: token, literals, 2-byte offset, match length + 4).</summary>
    internal static byte[] Lz4(byte[] src, int srcOff, int srcLen, int dstLen)
    {
        var dst = new byte[dstLen];
        int i = srcOff, end = srcOff + srcLen, o = 0;
        while (i < end)
        {
            int token = src[i++];
            var lit = token >> 4;
            if (lit == 15)
            {
                int x;
                do { x = src[i++]; lit += x; } while (x == 255);
            }
            Buffer.BlockCopy(src, i, dst, o, lit);
            i += lit;
            o += lit;
            if (i >= end)
                break;
            var offset = src[i] | (src[i + 1] << 8);
            i += 2;
            var match = token & 0xF;
            if (match == 15)
            {
                int x;
                do { x = src[i++]; match += x; } while (x == 255);
            }
            match += 4;
            var from = o - offset;
            for (var k = 0; k < match; k++)
                dst[o + k] = dst[from + k];
            o += match;
        }
        if (o != dstLen)
            throw new InvalidDataException($"LZ4 produced {o} bytes, expected {dstLen}");
        return dst;
    }

    private sealed class BigEndian
    {
        private readonly byte[] _b;
        public int P;

        public BigEndian(byte[] b) => _b = b;

        public uint U32() { var v = (uint)(_b[P] << 24 | _b[P + 1] << 16 | _b[P + 2] << 8 | _b[P + 3]); P += 4; return v; }

        public ushort U16() { var v = (ushort)(_b[P] << 8 | _b[P + 1]); P += 2; return v; }

        public long I64() { long v = 0; for (var i = 0; i < 8; i++) v = (v << 8) | _b[P + i]; P += 8; return v; }

        public string CStr() { var s = P; while (_b[P] != 0) P++; var r = Encoding.UTF8.GetString(_b, s, P - s); P++; return r; }
    }
}

/// <summary>A serialized file with type trees (versions 15 and 17 to 21, little-endian body): the metadata, then each object decoded by its type's tree.</summary>
internal static class TypeTreeFile
{
    internal sealed class Node
    {
        public string Type = "";
        public string Name = "";
        public int Level;
        public int ByteSize;
        public int MetaFlag;
        public bool IsArray;
        public List<Node> Children = new();
    }

    public sealed record Parsed(string UnityVersion, uint Version, List<BundleObject> Objects, List<BundleExternal>? Externals = null);

    public static Parsed Parse(byte[] d)
    {
        uint Be(int at) => (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);
        var metadataSize = Be(0);
        var fileSize = Be(4);
        var version = Be(8);
        var dataOffset = Be(12);
        if (fileSize != d.Length)
            throw new InvalidDataException($"serialized file size {fileSize} != node size {d.Length}");
        // Plan 2031: version 15 (Unity 5.4, KerbalEngineer's bundles and the stock squadcorefx.ksp) is read; 16 has no corpus sample and stays refused.
        if (version is 16 || version < 15 || version > 21)
            throw new InvalidDataException($"serialized file version {version} not handled (15 and 17 to 21 are)");
        if (d[16] != 0)
            throw new InvalidDataException("big-endian serialized file not handled");
        var r = new Le(d, 20);
        var unityVersion = r.CStr();
        r.I32();
        var typeTrees = r.U8() != 0;
        if (!typeTrees)
            throw new InvalidDataException("bundle without type trees not handled");
        var typeCount = r.I32();
        var types = new List<(int ClassId, Node Root)>();
        for (var i = 0; i < typeCount; i++)
            types.Add(ReadType(r, version, isRef: false));
        var objectCount = r.I32();
        var entries = new List<(long PathId, uint Start, uint Size, int Type, int? LegacyClass)>();
        for (var i = 0; i < objectCount; i++)
        {
            r.Align4();
            var pathId = r.I64();
            var start = r.U32();
            var size = r.U32();
            var typeField = r.I32();
            // Plan 2031, version 15 (measured in the corpus, docs/08 §1.5): the int32 is the object's TYPE's class id, not an index: a MonoBehaviour's
            // type has a negative class id (its script hash is in the type entry). After it come the object's own class id (int16, 114 for a
            // MonoBehaviour), a script index (int16, -1 for none) and a stripped byte.
            int? legacyClass = null;
            if (version < 16)
            {
                legacyClass = r.I16();
                r.I16();
                r.U8();
            }
            var typeIndex = version < 16 ? types.FindIndex(t => t.ClassId == typeField) : typeField;
            if (typeIndex < 0 || typeIndex >= types.Count)
                throw new InvalidDataException($"object {pathId} names type {typeField}, which the type table does not hold");
            entries.Add((pathId, start, size, typeIndex, legacyClass));
        }
        var scriptCount = r.I32();
        for (var i = 0; i < scriptCount; i++)
        {
            r.I32();
            r.Align4();
            r.I64();
        }
        // Plan 2037: the externals (the other files a PPtr with a file id above 0 names) are kept: a prefab's sprite may live in the icon bundle beside it.
        var externalCount = r.I32();
        var externals = new List<BundleExternal>(externalCount);
        for (var i = 0; i < externalCount; i++)
        {
            var assetPath = r.CStr();
            r.Skip(16);
            r.I32();
            externals.Add(new BundleExternal(assetPath, r.CStr()));
        }
        if (version >= 20)
        {
            var refTypes = r.I32();
            for (var i = 0; i < refTypes; i++)
                ReadType(r, version, isRef: true);
        }
        r.CStr();
        if (r.P != 20 + metadataSize)
            throw new InvalidDataException($"metadata ends at {r.P}, header says {20 + metadataSize}");

        var objects = new List<BundleObject>(entries.Count);
        foreach (var e in entries)
        {
            var (classId, root) = types[e.Type];
            var body = new Le(d, (int)(dataOffset + e.Start));
            var fields = (Dictionary<string, object?>)ReadValue(body, root)!;
            if (body.P != dataOffset + e.Start + e.Size)
                throw new InvalidDataException($"object {e.PathId} ({root.Type}) decoded {body.P - dataOffset - e.Start} of {e.Size} bytes");
            objects.Add(new BundleObject { PathId = e.PathId, ClassId = e.LegacyClass ?? classId, TypeName = root.Type, Fields = fields });
        }
        return new Parsed(unityVersion, version, objects, externals);
    }

    private static (int ClassId, Node Root) ReadType(Le r, uint version, bool isRef)
    {
        var classId = r.I32();
        // Plan 2031: version 15 has neither the stripped byte nor the script index; its script hash is present for a negative class id (a MonoBehaviour).
        if (version >= 16)
            r.U8();
        var scriptTypeIndex = version >= 17 ? r.I16() : (short)-1;
        if (version >= 16 ? isRef && scriptTypeIndex >= 0 || classId == 114 : classId < 0)
            r.Skip(16);
        r.Skip(16);
        var root = ReadBlob(r, version);
        if (version >= 21)
        {
            if (isRef)
            {
                r.CStr();
                r.CStr();
                r.CStr();
            }
            else
            {
                var deps = r.I32();
                r.Skip(4 * deps);
            }
        }
        return (classId, root);
    }

    private static Node ReadBlob(Le r, uint version)
    {
        var count = r.I32();
        var stringBytes = r.I32();
        var raw = new List<(int Level, int Flags, uint TypeOff, uint NameOff, int Size, int Meta)>();
        for (var i = 0; i < count; i++)
        {
            r.U16();
            int level = r.U8();
            int flags = r.U8();
            var typeOff = r.U32();
            var nameOff = r.U32();
            var size = r.I32();
            r.I32();
            var meta = r.I32();
            if (version >= 19)
                r.Skip(8);
            raw.Add((level, flags, typeOff, nameOff, size, meta));
        }
        var strings = r.Bytes(stringBytes);
        string Str(uint off)
        {
            if ((off & 0x80000000u) != 0)
                return CommonStrings.At((int)(off & 0x7FFFFFFF));
            if (off >= strings.Length || off > 0 && strings[off - 1] != 0)
                throw new InvalidDataException($"type-tree string offset {off} is not a string start");
            var end = Array.IndexOf(strings, (byte)0, (int)off);
            return Encoding.UTF8.GetString(strings, (int)off, end - (int)off);
        }
        var nodes = raw.Select(x => new Node
        {
            Level = x.Level, IsArray = (x.Flags & 1) != 0, Type = Str(x.TypeOff), Name = Str(x.NameOff), ByteSize = x.Size, MetaFlag = x.Meta,
        }).ToList();
        var stack = new Stack<Node>();
        foreach (var n in nodes)
        {
            while (stack.Count > 0 && stack.Peek().Level >= n.Level)
                stack.Pop();
            if (stack.Count > 0)
                stack.Peek().Children.Add(n);
            stack.Push(n);
        }
        return nodes[0];
    }

    private const int AlignFlag = 0x4000;

    private static object? ReadValue(Le r, Node n)
    {
        object? v;
        if (n.IsArray)
            v = ReadArray(r, n);
        else
            switch (n.Type)
            {
                case "SInt8": v = (long)(sbyte)r.U8(); break;
                case "UInt8": case "char": v = (long)r.U8(); break;
                case "bool": v = r.U8() != 0; break;
                case "SInt16": case "short": v = (long)r.I16(); break;
                case "UInt16": case "unsigned short": v = (long)r.U16(); break;
                case "SInt32": case "int": v = (long)r.I32(); break;
                case "UInt32": case "unsigned int": case "Type*": v = (long)r.U32(); break;
                case "SInt64": case "long long": case "FileSize": v = r.I64(); break;
                case "UInt64": case "unsigned long long": v = (ulong)r.I64(); break;
                case "float": v = r.F32(); break;
                case "double": v = r.F64(); break;
                case "string":
                {
                    var len = r.I32();
                    v = Encoding.UTF8.GetString(r.Bytes(len));
                    if (n.Children.Count > 0 && (n.Children[0].MetaFlag & AlignFlag) != 0)
                        r.Align4();
                    break;
                }
                case "TypelessData":
                    v = r.Segment(r.I32());
                    break;
                default:
                    if (n.Children.Count == 1 && n.Children[0].IsArray)
                    {
                        v = ReadValue(r, n.Children[0]);
                        break;
                    }
                    var map = new Dictionary<string, object?>(n.Children.Count);
                    foreach (var c in n.Children)
                        map[c.Name] = ReadValue(r, c);
                    v = map;
                    break;
            }
        if ((n.MetaFlag & AlignFlag) != 0)
            r.Align4();
        return v;
    }

    private static object ReadArray(Le r, Node n)
    {
        var count = r.I32();
        var element = n.Children[1];
        if (element.Type is "UInt8" or "char" && element.Children.Count == 0)
        {
            var bytes = r.Segment(count);
            if ((element.MetaFlag & AlignFlag) != 0)
                r.Align4();
            return bytes;
        }
        var list = new List<object?>(count);
        for (var i = 0; i < count; i++)
            list.Add(ReadValue(r, element));
        return list;
    }

    private sealed class Le
    {
        private readonly byte[] _b;
        public int P;

        public Le(byte[] b, int p)
        {
            _b = b;
            P = p;
        }

        public byte U8() => _b[P++];

        public short I16() { var v = BitConverter.ToInt16(_b, P); P += 2; return v; }

        public ushort U16() { var v = BitConverter.ToUInt16(_b, P); P += 2; return v; }

        public int I32() { var v = BitConverter.ToInt32(_b, P); P += 4; return v; }

        public uint U32() { var v = BitConverter.ToUInt32(_b, P); P += 4; return v; }

        public long I64() { var v = BitConverter.ToInt64(_b, P); P += 8; return v; }

        public float F32() { var v = BitConverter.ToSingle(_b, P); P += 4; return v; }

        public double F64() { var v = BitConverter.ToDouble(_b, P); P += 8; return v; }

        public void Skip(int n) => P += n;

        public byte[] Bytes(int n)
        {
            if (n < 0 || P + n > _b.Length)
                throw new InvalidDataException($"length {n} at {P} runs past the end");
            var v = _b.AsSpan(P, n).ToArray();
            P += n;
            return v;
        }

        /// <summary>
        /// Plan 2282: the next <paramref name="n"/> bytes as a view of the serialized file's own buffer (no copy). The view keeps that buffer alive, and
        /// a reader that needs a byte[] copies the view itself (<see cref="BundleTextures.StoredBytes"/>), only for the objects it decodes.
        /// </summary>
        public ArraySegment<byte> Segment(int n)
        {
            if (n < 0 || P + n > _b.Length)
                throw new InvalidDataException($"length {n} at {P} runs past the end");
            var v = new ArraySegment<byte>(_b, P, n);
            P += n;
            return v;
        }

        public void Align4() => P = (P + 3) & ~3;

        public string CStr() { var s = P; while (_b[P] != 0) P++; var r = Encoding.UTF8.GetString(_b, s, P - s); P++; return r; }
    }
}

/// <summary>
/// The engine's shared type-tree strings: a type-tree name offset with the top bit set indexes this fixed buffer (the names joined with a NUL each).
/// The list is the one open-source bundle readers document [P]; <see cref="At"/> refuses an offset that is not a string start, so a wrong list fails a
/// read instead of misnaming a field (every offset in both corpus bundles lands on a start [C: read]).
/// </summary>
internal static class CommonStrings
{
    private static readonly string[] Names =
    {
        "AABB", "AnimationClip", "AnimationCurve", "AnimationState", "Array", "Base", "BitField", "bitset", "bool", "char", "ColorRGBA", "Component",
        "data", "deque", "double", "dynamic_array", "FastPropertyName", "first", "float", "Font", "GameObject", "Generic Mono", "GradientNEW", "GUID",
        "GUIStyle", "int", "list", "long long", "map", "Matrix4x4f", "MdFour", "MonoBehaviour", "MonoScript", "m_ByteSize", "m_Curve",
        "m_EditorClassIdentifier", "m_EditorHideFlags", "m_Enabled", "m_ExtensionPtr", "m_GameObject", "m_Index", "m_IsArray", "m_IsStatic",
        "m_MetaFlag", "m_Name", "m_ObjectHideFlags", "m_PrefabInternal", "m_PrefabParentObject", "m_Script", "m_StaticEditorFlags", "m_Type",
        "m_Version", "Object", "pair", "PPtr<Component>", "PPtr<GameObject>", "PPtr<Material>", "PPtr<MonoBehaviour>", "PPtr<MonoScript>",
        "PPtr<Object>", "PPtr<Prefab>", "PPtr<Sprite>", "PPtr<TextAsset>", "PPtr<Texture>", "PPtr<Texture2D>", "PPtr<Transform>", "Prefab",
        "Quaternionf", "Rectf", "RectInt", "RectOffset", "second", "set", "short", "size", "SInt16", "SInt32", "SInt64", "SInt8", "staticvector",
        "string", "TextAsset", "TextMesh", "Texture", "Texture2D", "Transform", "TypelessData", "UInt16", "UInt32", "UInt64", "UInt8",
        "unsigned int", "unsigned long long", "unsigned short", "vector", "Vector2f", "Vector3f", "Vector4f", "m_ScriptingClassIdentifier",
        "Gradient", "Type*", "int2_storage", "int3_storage", "BoundsInt", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset",
        "FileSize", "Hash128",
    };

    private static readonly Dictionary<int, string> ByOffset = Build();

    private static Dictionary<int, string> Build()
    {
        var map = new Dictionary<int, string>();
        var off = 0;
        foreach (var n in Names)
        {
            map[off] = n;
            off += Encoding.ASCII.GetByteCount(n) + 1;
        }
        return map;
    }

    public static string At(int offset) =>
        ByOffset.TryGetValue(offset, out var s) ? s : throw new InvalidDataException($"shared type-tree string offset {offset} is not a string start");
}
