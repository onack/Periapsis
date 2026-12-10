// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the docs/14 §7.14.5 `_Height` binding reader. Unlike SceneMapAssetTests (which
/// exercises Parse directly), this needs a full SerializedFile — BodyHeightMapCatalog follows a
/// PPtr across objects, which only exists at the container level. Built by hand rather than from
/// the real corpus, since the reference install isn't available in this environment; the real
/// corpus-wide validation (11 of 11 bindings resolving, docs/14 §7.14.5) is a separate,
/// install-backed check, not something these synthetic tests substitute for.
/// </summary>
public class BodyHeightMapCatalogTests
{
    private static byte[] BuildMonoBehaviourPrefix(string name)
    {
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes(0));   // GameObject PPtr fileId
        bytes.AddRange(BitConverter.GetBytes(0L));  // GameObject PPtr pathId
        bytes.Add(1);                                // m_Enabled
        while (bytes.Count % 4 != 0) bytes.Add(0);   // align4
        bytes.AddRange(new byte[12]);                // MonoScript PPtr (unread, skipped)
        var nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
        bytes.AddRange(BitConverter.GetBytes(nameBytes.Length));
        bytes.AddRange(nameBytes);
        while (bytes.Count % 4 != 0) bytes.Add(0);
        return bytes.ToArray();
    }

    private static byte[] BuildMapAssetOwnData(string name, int width, int height, int bpp, byte[] payload)
    {
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes(1)); // formatVersion
        var nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
        bytes.AddRange(BitConverter.GetBytes(nameBytes.Length));
        bytes.AddRange(nameBytes);
        while (bytes.Count % 4 != 0) bytes.Add(0);
        bytes.AddRange(BitConverter.GetBytes(width));
        bytes.AddRange(BitConverter.GetBytes(height));
        bytes.AddRange(BitConverter.GetBytes(bpp));
        bytes.AddRange(BitConverter.GetBytes(payload.Length));
        bytes.AddRange(payload);
        bytes.AddRange(BitConverter.GetBytes(width * bpp));
        return bytes.ToArray();
    }

    /// <summary>Docs/14 §7.14.1/§7.14.5 own-data layout, relative to customDataStart. 60 bytes exact.</summary>
    private static byte[] BuildHeightOwnData(int mapFileId, long mapPathId, double a, double b, int enabled = 1)
    {
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes(0));         // sphere PPtr fileId
        bytes.AddRange(BitConverter.GetBytes(0L));        // sphere PPtr pathId
        bytes.AddRange(BitConverter.GetBytes(66));        // flags
        bytes.AddRange(BitConverter.GetBytes(enabled));   // enabled
        bytes.AddRange(BitConverter.GetBytes(100));       // order
        bytes.AddRange(BitConverter.GetBytes(0));         // +24: always 0
        bytes.AddRange(BitConverter.GetBytes(mapFileId)); // map PPtr fileId
        bytes.AddRange(BitConverter.GetBytes(mapPathId)); // map PPtr pathId
        bytes.AddRange(BitConverter.GetBytes(a));
        bytes.AddRange(BitConverter.GetBytes(b));
        bytes.AddRange(BitConverter.GetBytes(0));         // +56: always 0
        return bytes.ToArray();
    }

    private static byte[] BEBytes(int value)
    {
        var b = BitConverter.GetBytes((uint)value);
        if (BitConverter.IsLittleEndian) Array.Reverse(b);
        return b;
    }

    /// <summary>
    /// Builds a minimal but structurally valid SerializedFile (docs/14 §3–§5) around a set of
    /// classId-114 objects, so BodyHeightMapCatalog's PPtr-following logic runs against real
    /// container plumbing rather than hand-parsed bytes.
    /// </summary>
    private static SerializedFile BuildSerializedFile(
        List<(int ClassId, byte[]? ScriptId)> types,
        List<(long PathId, int TypeIndex, byte[] ObjectBytes)> objects)
    {
        var typeTableBytes = new List<byte>();
        foreach (var t in types)
        {
            typeTableBytes.AddRange(BitConverter.GetBytes(t.ClassId));
            typeTableBytes.Add(0); // isStrippedType
            typeTableBytes.AddRange(BitConverter.GetBytes((short)0)); // scriptTypeIndex
            if (t.ClassId == 114)
                typeTableBytes.AddRange(t.ScriptId ?? new byte[16]);
            typeTableBytes.AddRange(new byte[16]); // oldTypeHash
        }

        var objectTableBytes = new List<byte>();
        var dataBytes = new List<byte>();
        foreach (var o in objects)
        {
            // Real Unity SerializedFiles align each object's start to a 4-byte absolute file
            // offset. LittleEndianReader.Align4() (correctly) aligns to absolute position, not
            // to an offset relative to the object — so packing objects back-to-back with no
            // padding here would desync every alignment computation downstream from an object
            // that happens to land at a non-4-aligned absolute offset.
            while (dataBytes.Count % 4 != 0) dataBytes.Add(0);
            int byteOffset = dataBytes.Count;
            dataBytes.AddRange(o.ObjectBytes);

            objectTableBytes.AddRange(BitConverter.GetBytes(o.PathId));
            objectTableBytes.AddRange(BitConverter.GetBytes((uint)byteOffset));
            objectTableBytes.AddRange(BitConverter.GetBytes((uint)o.ObjectBytes.Length));
            objectTableBytes.AddRange(BitConverter.GetBytes(o.TypeIndex));
        }

        var unityVersionBytes = System.Text.Encoding.ASCII.GetBytes("2019.4.18f1\0");

        int pos = 16 + 4; // metadataSize/fileSize/version/dataOffset (BE) + endianness/reserved
        pos += unityVersionBytes.Length;
        pos += 4; // targetPlatform
        pos += 1; // enableTypeTree
        pos += 4; // typeCount
        pos += typeTableBytes.Count;
        pos += 4; // objectCount
        int rem = pos % 4;
        int padAfterObjectCount = rem == 0 ? 0 : 4 - rem;
        pos += padAfterObjectCount;
        pos += objectTableBytes.Count;

        // Metadata tail (docs/14 §7.17.1): empty scriptTypes, empty externals, refTypeCount=0,
        // empty userInformation C string. 4+4+4+1 = 13 bytes.
        int tailBytes = 13;
        int posAfterTail = pos + tailBytes;

        // metadataSize must satisfy: EndPos == 20 + metadataSize, where EndPos = posAfterTail.
        int metadataSize = posAfterTail - 20;

        // dataOffset itself must be 4-aligned too, for the same reason as above — otherwise an
        // aligned offset within dataBytes wouldn't be aligned in absolute file terms.
        int dataSectionRem = posAfterTail % 4;
        int metadataPad = dataSectionRem == 0 ? 0 : 4 - dataSectionRem;
        int dataOffset = posAfterTail + metadataPad;
        int fileSize = dataOffset + dataBytes.Count;

        var result = new List<byte>();
        result.AddRange(BEBytes(metadataSize));    // metadataSize — drives the tail landing oracle
        result.AddRange(BEBytes(fileSize));        // fileSize — must equal data.Length exactly
        result.AddRange(BEBytes(21));               // version
        result.AddRange(BEBytes(dataOffset));       // dataOffset
        result.Add(0);                               // endianness = little
        result.AddRange(new byte[3]);                // reserved
        result.AddRange(unityVersionBytes);
        result.AddRange(BitConverter.GetBytes(0));   // targetPlatform
        result.Add(1);                                // enableTypeTree
        result.AddRange(BitConverter.GetBytes(types.Count));
        result.AddRange(typeTableBytes);
        result.AddRange(BitConverter.GetBytes(objects.Count));
        result.AddRange(new byte[padAfterObjectCount]);
        result.AddRange(objectTableBytes);
        // Empty metadata tail: scriptTypeCount=0, externalsCount=0, refTypeCount=0, userInformation=""
        result.AddRange(BitConverter.GetBytes(0));   // scriptTypeCount
        result.AddRange(BitConverter.GetBytes(0));   // externalsCount
        result.AddRange(BitConverter.GetBytes(0));   // refTypeCount
        result.Add(0);                                // userInformation (empty C string = NUL)
        result.AddRange(new byte[metadataPad]);
        result.AddRange(dataBytes);

        return SerializedFile.Parse(result.ToArray());
    }

    [Fact]
    public void ReadAll_ResolvesBindingThroughPPtr()
    {
        const long mapPathId = 42;
        var mapObjectBytes = BuildMonoBehaviourPrefix("kerbin_height_new")
            .Concat(BuildMapAssetOwnData("kerbin_height_new", 2, 2, 1, new byte[] { 10, 20, 30, 40 }))
            .ToArray();

        var heightObjectBytes = BuildMonoBehaviourPrefix("")
            .Concat(BuildHeightOwnData(mapFileId: 0, mapPathId: mapPathId, a: 5000.0, b: -1500.0))
            .ToArray();

        var types = new List<(int, byte[]?)>
        {
            (114, BodyHeightMapCatalog.HeightComponentScriptId), // index 0
            (114, SceneMapAsset.ScriptIdA),                      // index 1
        };
        var objects = new List<(long, int, byte[])>
        {
            (1, 0, heightObjectBytes),
            (mapPathId, 1, mapObjectBytes),
        };

        var sf = BuildSerializedFile(types, objects);
        var bindings = BodyHeightMapCatalog.ReadAll(sf);

        var binding = Assert.Single(bindings);
        Assert.Equal("kerbin_height_new", binding.Map.Name);
        Assert.Equal(5000.0, binding.A);
        Assert.Equal(-1500.0, binding.B);
        Assert.Equal(new byte[] { 10, 20, 30, 40 }, binding.Map.Payload);
    }

    [Fact]
    public void ReadAll_SkipsDisabledInstance()
    {
        const long mapPathId = 42;
        var mapObjectBytes = BuildMonoBehaviourPrefix("kerbin_height_new")
            .Concat(BuildMapAssetOwnData("kerbin_height_new", 2, 2, 1, new byte[] { 10, 20, 30, 40 }))
            .ToArray();
        var heightObjectBytes = BuildMonoBehaviourPrefix("")
            .Concat(BuildHeightOwnData(mapFileId: 0, mapPathId: mapPathId, a: 5000.0, b: -1500.0, enabled: 0))
            .ToArray();

        var types = new List<(int, byte[]?)>
        {
            (114, BodyHeightMapCatalog.HeightComponentScriptId),
            (114, SceneMapAsset.ScriptIdA),
        };
        var objects = new List<(long, int, byte[])>
        {
            (1, 0, heightObjectBytes),
            (mapPathId, 1, mapObjectBytes),
        };

        var sf = BuildSerializedFile(types, objects);
        Assert.Empty(BodyHeightMapCatalog.ReadAll(sf));
    }

    [Fact]
    public void ReadAll_SkipsCrossFilePPtr_and_an_unresolved_map_PPtr()
    {
        // docs/14 §8 item 8: the externals table is undecoded, so a non-zero fileId can't resolve yet.
        var heightObjectBytes = BuildMonoBehaviourPrefix("")
            .Concat(BuildHeightOwnData(mapFileId: 1, mapPathId: 42, a: 5000.0, b: -1500.0))
            .ToArray();

        var types = new List<(int, byte[]?)> { (114, BodyHeightMapCatalog.HeightComponentScriptId) };
        var objects = new List<(long, int, byte[])> { (1, 0, heightObjectBytes) };

        var sf = BuildSerializedFile(types, objects);
        Assert.Empty(BodyHeightMapCatalog.ReadAll(sf));

        // No object carries pathId 42 at all — the binding can't resolve, and this must not throw.
        var unresolvedBytes = BuildMonoBehaviourPrefix("")
            .Concat(BuildHeightOwnData(mapFileId: 0, mapPathId: 42, a: 5000.0, b: -1500.0))
            .ToArray();
        var unresolvedObjects = new List<(long, int, byte[])> { (1, 0, unresolvedBytes) };
        var unresolvedFile = BuildSerializedFile(types, unresolvedObjects);
        Assert.Empty(BodyHeightMapCatalog.ReadAll(unresolvedFile));
    }

    [Fact]
    public void ReadAll_MultipleBindings_VallStyleStack()
    {
        // docs/14 §7.14.5: Vall carries two _Height instances at two resolutions with two A values —
        // the structural evidence that elevation sums over instances rather than being one lookup.
        const long mapPathId1 = 10;
        const long mapPathId2 = 11;

        var map1 = BuildMonoBehaviourPrefix("icemoon_mountains")
            .Concat(BuildMapAssetOwnData("icemoon_mountains", 2, 1, 1, new byte[] { 5, 6 }))
            .ToArray();
        var map2 = BuildMonoBehaviourPrefix("genericoffset")
            .Concat(BuildMapAssetOwnData("genericoffset", 1, 1, 1, new byte[] { 9 }))
            .ToArray();

        var height1 = BuildMonoBehaviourPrefix("")
            .Concat(BuildHeightOwnData(0, mapPathId1, 2000.0, 0.0))
            .ToArray();
        var height2 = BuildMonoBehaviourPrefix("")
            .Concat(BuildHeightOwnData(0, mapPathId2, 1000.0, 0.0))
            .ToArray();

        var types = new List<(int, byte[]?)>
        {
            (114, BodyHeightMapCatalog.HeightComponentScriptId), // 0
            (114, SceneMapAsset.ScriptIdA),                      // 1
        };
        var objects = new List<(long, int, byte[])>
        {
            (1, 0, height1),
            (mapPathId1, 1, map1),
            (2, 0, height2),
            (mapPathId2, 1, map2),
        };

        var sf = BuildSerializedFile(types, objects);
        var bindings = BodyHeightMapCatalog.ReadAll(sf);

        Assert.Equal(2, bindings.Count);
        Assert.Contains(bindings, b => b.Map.Name == "icemoon_mountains" && b.A == 2000.0);
        Assert.Contains(bindings, b => b.Map.Name == "genericoffset" && b.A == 1000.0);
    }
}
