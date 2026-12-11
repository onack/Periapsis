// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;

namespace Periapsis.Data.Scene;

/// <summary>
/// Unity SerializedFile reader (docs/14 §3–§6, §7.17). Parses the header, type table, object table
/// and metadata tail from KSP_x64_Data/*.assets files. Engine-agnostic — no Unity types.
/// Corpus: 39 files, Steam build 03190, Unity 2019.4.18f1, version 21.
///
/// Two open modes:
/// <list type="bullet">
/// <item><see cref="Parse(byte[])"/> — in-memory; the whole file is in <see cref="RawBytes"/>.
/// <see cref="GetObjectData"/> returns a zero-copy span.</item>
/// <item><see cref="Open(string)"/> — file-backed; only the metadata region is read. Object data is
/// read on demand by seek via <see cref="ReadObjectBytes"/>. <see cref="GetObjectData"/> throws.</item>
/// </list>
/// </summary>
public sealed class SerializedFile : IDisposable
{
    public SerializedFileHeader Header { get; }
    public IReadOnlyList<TypeEntry> Types { get; }
    public IReadOnlyList<ObjectEntry> Objects { get; }

    /// <summary>Metadata tail (docs/14 §7.17.1). Non-null after <see cref="Parse(byte[])"/> or <see cref="Open(string)"/>.</summary>
    public MetadataTail? Tail { get; }

    /// <summary>Externals table from the metadata tail. Empty when no tail was parsed.</summary>
    public IReadOnlyList<ExternalEntry> Externals => Tail?.Externals ?? Array.Empty<ExternalEntry>();

    /// <summary>Script types from the metadata tail. Empty when no tail was parsed.</summary>
    public IReadOnlyList<ScriptTypeEntry> ScriptTypes => Tail?.ScriptTypes ?? Array.Empty<ScriptTypeEntry>();

    /// <summary>
    /// Absolute byte position where the metadata region ends. Equals <c>20 + metadataSize</c>
    /// (docs/14 §7.17.1). Zero when no tail was parsed.
    /// </summary>
    public long EndPos => Tail?.EndPos ?? 0;

    /// <summary>Whether this instance was opened file-backed via <see cref="Open(string)"/>.</summary>
    public bool IsFileBacked => _stream != null;

    /// <summary>Number of bytes read from disk for metadata (header + type table + object table + tail).</summary>
    public long MetadataBytesRead { get; }

    internal byte[] RawBytes { get; }

    private readonly FileStream? _stream;
    private readonly object _readLock = new();

    private SerializedFile(byte[] data, SerializedFileHeader header, List<TypeEntry> types,
        List<ObjectEntry> objects, MetadataTail? tail, long metadataBytesRead)
    {
        RawBytes = data;
        Header = header;
        Types = types;
        Objects = objects;
        Tail = tail;
        MetadataBytesRead = metadataBytesRead;
    }

    private SerializedFile(SerializedFileHeader header, List<TypeEntry> types,
        List<ObjectEntry> objects, MetadataTail? tail, FileStream stream, long metadataBytesRead)
    {
        RawBytes = Array.Empty<byte>();
        Header = header;
        Types = types;
        Objects = objects;
        Tail = tail;
        _stream = stream;
        MetadataBytesRead = metadataBytesRead;
    }

    public static SerializedFile Parse(byte[] data)
    {
        Guard.ThrowIfNull(data);
        if (data.Length < 16)
            throw new InvalidDataException("file too short for SerializedFile header");

        var header = SerializedFileHeader.Read(data);
        if (header.FileSize != (uint)data.Length)
            throw new InvalidDataException(
                $"fileSize mismatch: header says {header.FileSize}, actual {data.Length}");

        var le = new LittleEndianReader(data, header.TypeTableStart);

        var types = new List<TypeEntry>(header.TypeCount);
        for (int i = 0; i < header.TypeCount; i++)
        {
            var entry = new TypeEntry
            {
                ClassId = le.ReadInt32(),
                IsStrippedType = le.ReadByte() != 0,
                ScriptTypeIndex = le.ReadInt16(),
            };
            if (entry.ClassId == 114)
            {
                entry.ScriptId = le.ReadBytes(16);
            }
            entry.OldTypeHash = le.ReadBytes(16);
            types.Add(entry);
        }

        int objectCount = le.ReadInt32();
        if (objectCount < 0 || objectCount > 2_000_000)
        {
            throw new InvalidDataException(
                $"implausible objectCount {objectCount} at pos {le.Position} " +
                $"(typeCount={header.TypeCount}, typeTableStart={header.TypeTableStart}, " +
                $"version={header.Version}, fileSize={header.FileSize}, dataOffset={header.DataOffset})");
        }

        le.Align4();

        var objects = new List<ObjectEntry>(objectCount);
        for (int i = 0; i < objectCount; i++)
        {
            objects.Add(new ObjectEntry
            {
                PathId = le.ReadInt64(),
                ByteOffset = le.ReadUInt32(),
                ByteSize = le.ReadUInt32(),
                TypeId = le.ReadInt32(),
            });
        }

        // Parse the metadata tail after the object table (docs/14 §7.17.1).
        var tail = MetadataTailParser.Parse(data, le.Position, header.MetadataSize);

        return new SerializedFile(data, header, types, objects, tail, data.Length);
    }

    /// <summary>
    /// Open a SerializedFile without materialising its payload region (docs/14 §7.17).
    /// Reads only the metadata region — header, type table, object table and tail — then keeps
    /// a <see cref="FileStream"/> for on-demand object reads via <see cref="ReadObjectBytes"/>.
    /// <paramref name="path"/> is the full path to the .assets file.
    /// </summary>
    public static SerializedFile Open(string path)
    {
        Guard.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path))
            throw new FileNotFoundException($"SerializedFile not found: {path}", path);

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        try
        {
            // Read enough for the header. The Unity version string is variable-length, so read
            // a generous chunk — 4 KB covers any realistic version string.
            int headerProbeSize = (int)Math.Min(4096, stream.Length);
            var probe = new byte[headerProbeSize];
            stream.Read(probe, 0, headerProbeSize);

            var header = SerializedFileHeader.Read(probe);

            // The metadata region spans from byte 0 through 20 + metadataSize (docs/14 §7.17.1).
            // This contains the header, type table, object table, and the tail.
            long metadataRegionEnd = 20L + header.MetadataSize;
            if (metadataRegionEnd > stream.Length)
                throw new InvalidDataException(
                    $"metadata region end {metadataRegionEnd} exceeds file length {stream.Length}");

            // Read the entire metadata region
            var metadataBytes = new byte[metadataRegionEnd];
            stream.Position = 0;
            int totalRead = 0;
            while (totalRead < metadataRegionEnd)
            {
                int n = stream.Read(metadataBytes, totalRead, (int)(metadataRegionEnd - totalRead));
                if (n == 0)
                    throw new InvalidDataException("unexpected end of file reading metadata region");
                totalRead += n;
            }

            // Parse type table, object table, and tail from the metadata bytes
            var le = new LittleEndianReader(metadataBytes, header.TypeTableStart);

            var types = new List<TypeEntry>(header.TypeCount);
            for (int i = 0; i < header.TypeCount; i++)
            {
                var entry = new TypeEntry
                {
                    ClassId = le.ReadInt32(),
                    IsStrippedType = le.ReadByte() != 0,
                    ScriptTypeIndex = le.ReadInt16(),
                };
                if (entry.ClassId == 114)
                    entry.ScriptId = le.ReadBytes(16);
                entry.OldTypeHash = le.ReadBytes(16);
                types.Add(entry);
            }

            int objectCount = le.ReadInt32();
            if (objectCount < 0 || objectCount > 2_000_000)
                throw new InvalidDataException($"implausible objectCount {objectCount} at pos {le.Position}");

            le.Align4();

            var objects = new List<ObjectEntry>(objectCount);
            for (int i = 0; i < objectCount; i++)
            {
                objects.Add(new ObjectEntry
                {
                    PathId = le.ReadInt64(),
                    ByteOffset = le.ReadUInt32(),
                    ByteSize = le.ReadUInt32(),
                    TypeId = le.ReadInt32(),
                });
            }

            var tail = MetadataTailParser.Parse(metadataBytes, le.Position, header.MetadataSize);

            return new SerializedFile(header, types, objects, tail, stream, metadataRegionEnd);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Plan 2282: the classes the body readers of <c>sharedassets9.assets</c> read: GameObject (1), Transform (4), Material (21),
    /// MonoBehaviour (114) and RectTransform (224). Textures and meshes, most of the file, are not among them.
    /// </summary>
    public static readonly IReadOnlySet<int> BodyObjectClasses = new HashSet<int> { 1, 4, 21, 114, 224 };

    /// <summary>
    /// Plan 2282: opens the file and keeps only the objects whose class is in <paramref name="classIds"/>. The metadata is read
    /// as <see cref="Open(string)"/> reads it; then only those objects' bytes are read from the file, into one compact in-memory
    /// buffer, and the result is an in-memory file (<see cref="RawBytes"/>, <see cref="GetObjectData"/>) that holds those objects
    /// alone. Each kept object keeps its path id, type and size, and <see cref="GetObjectOffset"/> gives its place in the buffer,
    /// so a reader written against <see cref="Parse(byte[])"/> works unchanged on the result. Objects of other classes are not
    /// in <see cref="Objects"/>: a reader that looks one up by path id finds nothing, so a caller names every class it reads.
    /// The buffer starts with <see cref="SerializedFileHeader.DataOffset"/> bytes of padding so the offsets stay non-negative.
    /// </summary>
    public static SerializedFile OpenClasses(string path, IReadOnlySet<int> classIds)
    {
        Guard.ThrowIfNullOrEmpty(path);
        Guard.ThrowIfNull(classIds);
        using var file = Open(path);
        var header = file.Header;
        var selected = new List<ObjectEntry>();
        long payload = 0;
        foreach (var obj in file.Objects)
        {
            if (obj.TypeId < 0 || obj.TypeId >= file.Types.Count || !classIds.Contains(file.Types[obj.TypeId].ClassId))
                continue;
            selected.Add(obj);
            payload += obj.ByteSize;
        }

        var dataOffset = (long)header.DataOffset;
        // Each kept object is placed at a position congruent to its place in the file modulo 16: the readers align on absolute
        // positions (Align4 after a string), so a shifted object would be read at other field boundaries.
        var placed = new List<(ObjectEntry Source, long At)>(selected.Count);
        long at = dataOffset;
        foreach (var obj in selected)
        {
            var wanted = dataOffset + obj.ByteOffset;
            at += ((wanted - at) % 16 + 16) % 16;
            placed.Add((obj, at));
            at += obj.ByteSize;
        }
        if (at > int.MaxValue)
            throw new InvalidDataException($"selected objects of {path} need {at} bytes, more than an array holds");

        var buffer = new byte[at];
        var kept = new List<ObjectEntry>(placed.Count);
        foreach (var (obj, objectAt) in placed)
        {
            file.CopyObjectInto(obj, buffer, (int)objectAt);
            kept.Add(new ObjectEntry
            {
                PathId = obj.PathId,
                ByteOffset = (uint)(objectAt - dataOffset),
                ByteSize = obj.ByteSize,
                TypeId = obj.TypeId,
            });
        }
        return new SerializedFile(buffer, header, file.Types.ToList(), kept, file.Tail, file.MetadataBytesRead);
    }

    /// <summary>Plan 2282: copies an object's bytes into <paramref name="dest"/> at <paramref name="at"/> (no intermediate array).</summary>
    internal void CopyObjectInto(ObjectEntry obj, byte[] dest, int at)
    {
        long start = GetObjectOffset(obj);
        int size = (int)obj.ByteSize;
        if (!IsFileBacked)
        {
            Array.Copy(RawBytes, (int)start, dest, at, size);
            return;
        }
        lock (_readLock)
        {
            if (start + size > _stream!.Length)
                throw new InvalidDataException(
                    $"object at offset {start} size {size} exceeds file length {_stream.Length}");
            _stream.Position = start;
            int totalRead = 0;
            while (totalRead < size)
            {
                int n = _stream.Read(dest, at + totalRead, size - totalRead);
                if (n == 0)
                    throw new InvalidDataException("unexpected end of file reading object data");
                totalRead += n;
            }
        }
    }

    /// <summary>
    /// Get the absolute byte offset in the file for an object's data.
    /// </summary>
    public long GetObjectOffset(ObjectEntry obj) => Header.DataOffset + obj.ByteOffset;

    /// <summary>
    /// Get the raw bytes of an object's data region as a zero-copy span.
    /// Only valid for in-memory files (created via <see cref="Parse(byte[])"/>).
    /// Throws <see cref="InvalidOperationException"/> for file-backed files — use <see cref="ReadObjectBytes"/> instead.
    /// </summary>
    public ReadOnlySpan<byte> GetObjectData(ObjectEntry obj)
    {
        if (IsFileBacked)
            throw new InvalidOperationException(
                "GetObjectData is not available on file-backed SerializedFile instances. " +
                "Use ReadObjectBytes instead, which works in both modes.");

        long start = GetObjectOffset(obj);
        return new ReadOnlySpan<byte>(RawBytes, (int)start, (int)obj.ByteSize);
    }

    /// <summary>
    /// Read an object's data bytes. Works in both in-memory and file-backed modes.
    /// In-memory: copies the slice from <see cref="RawBytes"/>.
    /// File-backed: seeks and reads under a lock.
    /// </summary>
    public byte[] ReadObjectBytes(ObjectEntry obj)
    {
        long start = GetObjectOffset(obj);
        int size = (int)obj.ByteSize;

        if (!IsFileBacked)
        {
            var buf = new byte[size];
            Array.Copy(RawBytes, (int)start, buf, 0, size);
            return buf;
        }

        lock (_readLock)
        {
            if (start + size > _stream!.Length)
                throw new InvalidDataException(
                    $"object at offset {start} size {size} exceeds file length {_stream.Length}");

            _stream.Position = start;
            var buf = new byte[size];
            int totalRead = 0;
            while (totalRead < size)
            {
                int n = _stream.Read(buf, totalRead, size - totalRead);
                if (n == 0)
                    throw new InvalidDataException("unexpected end of file reading object data");
                totalRead += n;
            }
            return buf;
        }
    }

    /// <summary>
    /// Find all objects of a given Unity classId (e.g. 28 = Texture2D).
    /// </summary>
    public IEnumerable<(ObjectEntry Object, int ClassId)> EnumerateByClassId(int classId)
    {
        foreach (var obj in Objects)
        {
            if (obj.TypeId >= 0 && obj.TypeId < Types.Count && Types[obj.TypeId].ClassId == classId)
                yield return (obj, classId);
        }
    }

    public void Dispose()
    {
        _stream?.Dispose();
    }
}

public sealed class SerializedFileHeader
{
    public uint MetadataSize { get; private set; }
    public uint FileSize { get; private set; }
    public uint Version { get; private set; }
    public uint DataOffset { get; private set; }
    public byte Endianness { get; private set; }
    public string UnityVersion { get; private set; } = "";
    public int TargetPlatform { get; private set; }
    public bool EnableTypeTree { get; private set; }
    public int TypeCount { get; private set; }
    public int TypeTableStart { get; private set; }

    public static SerializedFileHeader Read(byte[] data)
    {
        var h = new SerializedFileHeader();

        // First four fields are unconditionally big-endian (docs/14 §3).
        var be = new BigEndianReader(data, 0);
        h.MetadataSize = be.ReadUInt32();
        h.FileSize = be.ReadUInt32();
        h.Version = be.ReadUInt32();
        h.DataOffset = be.ReadUInt32();

        h.Endianness = data[be.Position];
        be.Position += 4; // endianness + 3 reserved bytes

        // Unity version is a null-terminated ASCII string (variable length)
        int versionStart = be.Position;
        while (be.Position < data.Length && data[be.Position] != 0)
            be.Position++;
        h.UnityVersion = System.Text.Encoding.ASCII.GetString(data, versionStart, be.Position - versionStart);
        be.Position++; // skip NUL

        // Remaining header fields are little-endian (match file endianness, which is 0=LE for all corpus files)
        h.TargetPlatform = BitConverter.ToInt32(data, be.Position);
        be.Position += 4;

        h.EnableTypeTree = data[be.Position] != 0;
        be.Position += 1; // just the bool byte — no padding before TypeCount

        h.TypeCount = BitConverter.ToInt32(data, be.Position);
        be.Position += 4;

        h.TypeTableStart = be.Position;
        return h;
    }
}

public sealed class TypeEntry
{
    public int ClassId { get; init; }
    public bool IsStrippedType { get; init; }
    public short ScriptTypeIndex { get; init; }
    public byte[]? ScriptId { get; set; }
    public byte[] OldTypeHash { get; set; } = Array.Empty<byte>();
}

public sealed class ObjectEntry
{
    public long PathId { get; init; }
    public uint ByteOffset { get; init; }
    public uint ByteSize { get; init; }
    public int TypeId { get; init; }
}
