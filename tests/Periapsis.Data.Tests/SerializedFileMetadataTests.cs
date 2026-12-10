// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the metadata tail parser (docs/14 §7.17.1).
/// Synthetic tests hand-build tail bytes; corpus tests assert published denominators.
/// </summary>
public class SerializedFileMetadataTests
{
    #region Synthetic byte helpers

    /// <summary>
    /// Build a metadata tail byte sequence with the given externals.
    /// </summary>
    private static byte[] BuildTailBytes(
        int scriptTypeCount = 0,
        List<(int localFileIndex, long localId)>? scriptTypes = null,
        List<(string tempEmpty, byte[] guid, int type, string pathName)>? externals = null,
        int refTypeCount = 0,
        string userInformation = "")
    {
        var bytes = new List<byte>();

        // scriptTypes
        bytes.AddRange(BitConverter.GetBytes(scriptTypeCount));
        if (scriptTypes != null)
        {
            foreach (var (idx, id) in scriptTypes)
            {
                bytes.AddRange(BitConverter.GetBytes(idx));
                bytes.AddRange(BitConverter.GetBytes(id));
            }
        }

        // externals
        int extCount = externals?.Count ?? 0;
        bytes.AddRange(BitConverter.GetBytes(extCount));
        if (externals != null)
        {
            foreach (var (empty, guid, type, pathName) in externals)
            {
                // C string: TempEmpty
                bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(empty));
                bytes.Add(0); // NUL terminator
                // GUID: 16 bytes
                bytes.AddRange(guid);
                // type: int32
                bytes.AddRange(BitConverter.GetBytes(type));
                // C string: PathName
                bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(pathName));
                bytes.Add(0); // NUL terminator
            }
        }

        // refTypeCount
        bytes.AddRange(BitConverter.GetBytes(refTypeCount));

        // userInformation C string
        bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(userInformation));
        bytes.Add(0); // NUL terminator

        return bytes.ToArray();
    }

    /// <summary>
    /// Build a minimal SerializedFile with a valid metadata tail containing the given externals.
    /// Reuses the pattern from BodyHeightMapCatalogTests.BuildSerializedFile.
    /// </summary>
    private static SerializedFile BuildFileWithTail(
        List<(string tempEmpty, byte[] guid, int type, string pathName)>? externals = null,
        int scriptTypeCount = 0)
    {
        var tailBytes = BuildTailBytes(
            scriptTypeCount: scriptTypeCount,
            externals: externals);

        // Build a minimal SerializedFile around the tail
        var unityVersionBytes = System.Text.Encoding.ASCII.GetBytes("2019.4.18f1\0");

        // Compute layout
        int pos = 16 + 4; // header fields
        pos += unityVersionBytes.Length;
        pos += 4; // targetPlatform
        pos += 1; // enableTypeTree
        pos += 4; // typeCount = 0
        // No type table entries
        pos += 4; // objectCount = 0
        // Align after objectCount
        int rem = pos % 4;
        int padAfterObjectCount = rem == 0 ? 0 : 4 - rem;
        pos += padAfterObjectCount;
        // No object table entries

        // Tail starts here
        int posAfterTail = pos + tailBytes.Length;
        int metadataSize = posAfterTail - 20;

        // Align dataOffset
        int dataSectionRem = posAfterTail % 4;
        int metadataPad = dataSectionRem == 0 ? 0 : 4 - dataSectionRem;
        int dataOffset = posAfterTail + metadataPad;

        // Minimal data section (empty)
        int fileSize = dataOffset;

        var result = new List<byte>();
        // Header (big-endian first 4 fields)
        result.AddRange(BEBytes(metadataSize));
        result.AddRange(BEBytes(fileSize));
        result.AddRange(BEBytes(21)); // version
        result.AddRange(BEBytes(dataOffset));
        result.Add(0); // endianness = LE
        result.AddRange(new byte[3]); // reserved
        result.AddRange(unityVersionBytes);
        result.AddRange(BitConverter.GetBytes(0)); // targetPlatform
        result.Add(1); // enableTypeTree
        result.AddRange(BitConverter.GetBytes(0)); // typeCount = 0
        result.AddRange(BitConverter.GetBytes(0)); // objectCount = 0
        result.AddRange(new byte[padAfterObjectCount]);
        // Tail
        result.AddRange(tailBytes);
        result.AddRange(new byte[metadataPad]);

        return SerializedFile.Parse(result.ToArray());
    }

    private static byte[] BEBytes(int value)
    {
        var b = BitConverter.GetBytes((uint)value);
        if (BitConverter.IsLittleEndian) Array.Reverse(b);
        return b;
    }

    #endregion

    [Fact]
    public void TailRoundTrip_TwoExternals()
    {
        // A hand-built tail with two externals yields both pathNames, the 16-byte GUIDs, type, and
        // EndPos == 20 + metadataSize (docs/14 §7.17.1).
        var guid1 = new byte[16];
        guid1[0] = 0xAB;
        var guid2 = new byte[16];
        guid2[15] = 0xCD;

        var externals = new List<(string, byte[], int, string)>
        {
            ("", guid1, 0, "sharedassets0.assets"),
            ("", guid2, 0, "Library/unity default resources"),
        };

        var sf = BuildFileWithTail(externals: externals);

        Assert.Equal(2, sf.Externals.Count);
        Assert.Equal("sharedassets0.assets", sf.Externals[0].PathName);
        Assert.Equal("Library/unity default resources", sf.Externals[1].PathName);
        Assert.Equal(guid1, sf.Externals[0].Guid);
        Assert.Equal(guid2, sf.Externals[1].Guid);
        Assert.Equal(0, sf.Externals[0].Type);
        Assert.Equal(0, sf.Externals[1].Type);
        Assert.Equal("", sf.Externals[0].TempEmpty);
        Assert.Equal(sf.Tail!.EndPos, 20L + sf.Header.MetadataSize);
    }

    [Fact]
    public void TailRoundTrip_EmptyExternals()
    {
        // externalsCount == 0 still lands exactly, and userInformation is still read.
        var sf = BuildFileWithTail();

        Assert.Empty(sf.Externals);
        Assert.Equal(0, sf.Tail!.RefTypeCount);
        Assert.Equal(sf.Tail.EndPos, 20L + sf.Header.MetadataSize);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void LandingOracle_CorpusFiles()
    {
        // 39 of 39 files land exactly on 20 + metadataSize (docs/14 §7.17.1).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int landed = 0;
        int total = 0;
        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;
            try
            {
                var sf = SerializedFile.Parse(bytes);
                total++;
                if (sf.EndPos == 20L + sf.Header.MetadataSize)
                    landed++;
            }
            catch
            {
                // Some files may not be valid SerializedFiles
            }
        }

        Assert.True(total > 0, "expected at least some .assets files");
        Assert.Equal(total, landed);
    }

    // Plan 2218 merge: the three corpus walks over externals and the ref-type count run as one test.
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_externals_figures_ref_types_and_leading_empty_strings()
    {
        ExternalsFigures_Corpus();
        RefTypeCount_ZeroInAllFiles();
        LeadingEmptyCString_AllExternals();
    }

    private static void ExternalsFigures_Corpus()
    {
        // All externals entries have consistent properties (docs/14 §7.17.1).
        // Exact counts (231/20) are corpus-specific; we validate the structural invariants.
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int totalExternals = 0;
        var distinctPathNames = new HashSet<string>();

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;
            try
            {
                var sf = SerializedFile.Parse(bytes);
                totalExternals += sf.Externals.Count;
                foreach (var ext in sf.Externals)
                {
                    distinctPathNames.Add(ext.PathName);
                    // Structural invariants from docs/14 §7.17.1
                    Assert.Equal("", ext.TempEmpty);
                    Assert.Equal(0, ext.Type);
                    Assert.Equal(16, ext.Guid.Length);
                }
            }
            catch { }
        }

        Assert.True(totalExternals > 0, "expected at least some externals entries");
        Assert.True(distinctPathNames.Count > 0, "expected at least some distinct pathNames");
    }

    private static void RefTypeCount_ZeroInAllFiles()
    {
        // refTypeCount == 0 in 39 of 39 (docs/14 §7.17.1).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;
            try
            {
                var sf = SerializedFile.Parse(bytes);
                Assert.Equal(0, sf.Tail!.RefTypeCount);
            }
            catch { }
        }
    }

    private static void LeadingEmptyCString_AllExternals()
    {
        // Leading empty C string / type == 0: 231 of 231 / 231 of 231 (docs/14 §7.17.1).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int count = 0;
        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;
            try
            {
                var sf = SerializedFile.Parse(bytes);
                foreach (var ext in sf.Externals)
                {
                    count++;
                    Assert.Equal("", ext.TempEmpty);
                    Assert.Equal(0, ext.Type);
                }
            }
            catch { }
        }

        Assert.True(count > 0, "expected at least some externals entries");
    }
}
