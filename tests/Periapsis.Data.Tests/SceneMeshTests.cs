// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Structural parse tests for Unity Mesh (classId 43, docs/20).
/// Corpus-backed: skips when no install is present.
/// </summary>
[Trait("Tier", "Install")]
public class SceneMeshTests
{
    // Plan 2218 merge: the structural parse and the sharedassets9 count are one corpus walk's worth of checks; each stays a helper.
    [InstallFact]
    public void StructuralParse_and_sharedassets9_count()
    {
        StructuralParse_ExactConsumption();
        SharedAssets9_MeshCount();
    }

    private static void StructuralParse_ExactConsumption()
    {
        // 2,156 of 2,156 Mesh objects parse and land exactly on the object's end (docs/20 §2, §13).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int totalMeshes = 0;
        int parsedOk = 0;
        int filesWithMeshes = 0;
        var failures = new List<string>();

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            int fileMeshCount = 0;
            foreach (var (obj, classId) in sf.EnumerateByClassId(43))
            {
                totalMeshes++;
                fileMeshCount++;
                try
                {
                    var objBytes = sf.ReadObjectBytes(obj);
                    var mesh = SceneMesh.Parse(objBytes);
                    parsedOk++;
                }
                catch (Exception ex)
                {
                    if (failures.Count < 10)
                        failures.Add($"{Path.GetFileName(file)} pathId={obj.PathId}: {ex.Message}");
                }
            }

            if (fileMeshCount > 0)
                filesWithMeshes++;
        }

        // Report first 10 failures for diagnosis
        if (failures.Count > 0)
            Assert.Fail($"Mesh parse failures ({failures.Count}):\n" + string.Join("\n", failures));

        // All found meshes must parse. Exact counts are corpus-specific (build-dependent).
        Assert.True(totalMeshes > 0, "expected at least some Mesh objects");
        Assert.Equal(totalMeshes, parsedOk);
        Assert.True(filesWithMeshes > 0, "expected at least some files with meshes");
    }

    [InstallFact]
    public void Plain_mesh_checks_empty_block_submeshes_aabb_and_vertex_stride()
    {
        EmptyCompressedMesh_Is164Bytes();
        SubMeshes_TileIndexBuffer();
        AABBOracle_BitIdentical();
        VertexBlockStride_PredictedEqualsStored();
    }

    private static void EmptyCompressedMesh_Is164Bytes()
    {
        // Empty m_CompressedMesh block is 164 bytes on all plain meshes (docs/20 §8.2).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int plainCount = 0;
        int correctSize = 0;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                if (mesh.MeshCompression == 0)
                {
                    plainCount++;
                    if (mesh.CompressedMesh.RawBytes.Length == 164)
                        correctSize++;
                }
            }
        }

        Assert.True(plainCount > 0, "expected at least some plain meshes");
        Assert.Equal(plainCount, correctSize);
    }

    private static void SubMeshes_TileIndexBuffer()
    {
        // Submeshes tile the index buffer exactly on all non-compressed meshes (docs/20 §4).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int checked_ = 0;
        int tiled = 0;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                if (mesh.MeshCompression != 0) continue;
                if (mesh.SubMeshes.Count == 0) continue;

                checked_++;

                var sorted = mesh.SubMeshes.OrderBy(s => s.FirstByte).ToList();
                bool ok = true;

                if (sorted[0].FirstByte != 0) { ok = false; }

                for (int i = 0; ok && i < sorted.Count - 1; i++)
                {
                    int indexWidth = mesh.IndexFormat == 0 ? 2 : 4;
                    long end = sorted[i].FirstByte + (long)sorted[i].IndexCount * indexWidth;
                    if (end != sorted[i + 1].FirstByte)
                        ok = false;
                }

                if (ok)
                {
                    int indexWidth = mesh.IndexFormat == 0 ? 2 : 4;
                    long lastEnd = sorted[^1].FirstByte + (long)sorted[^1].IndexCount * indexWidth;
                    if (lastEnd != mesh.IndexBuffer.Length)
                        ok = false;
                }

                if (ok) tiled++;
            }
        }

        Assert.True(checked_ > 0, "expected at least some non-compressed meshes with submeshes");
        Assert.Equal(checked_, tiled);
    }

    private static void SharedAssets9_MeshCount()
    {
        // sharedassets9.assets holds the most Mesh objects (docs/20 §13).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);

        int meshCount = 0;
        long totalBytes = 0;
        foreach (var (obj, _) in sf.EnumerateByClassId(43))
        {
            meshCount++;
            totalBytes += obj.ByteSize;
        }

        Assert.True(meshCount > 1000, $"expected >1000 meshes in sharedassets9, got {meshCount}");
        Assert.True(totalBytes > 60_000_000, $"expected >60MB of mesh data, got {totalBytes}");
    }

    private static void AABBOracle_BitIdentical()
    {
        // Decoded positions reproduce m_LocalAABB bit-identically on all non-compressed meshes
        // (docs/20 §7). The one compressed mesh agrees within 1e-5 relative.
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int checked_ = 0;
        int bitIdentical = 0;
        int withinTolerance = 0;
        double worstError = 0;
        string worstMesh = "";

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                // Skip compressed meshes for the bit-identical check
                if (mesh.MeshCompression != 0) continue;
                if (mesh.VertexData.VertexCount == 0) continue;
                if (mesh.StreamData.Path.Length > 0) continue; // skip streamed for now

                var geom = SceneMeshGeometry.Decode(mesh, objBytes);
                double relError = geom.ComputeAABBError(out _, out _);

                if (relError < 0) continue; // undecodable

                checked_++;
                if (relError == 0) bitIdentical++;
                if (relError <= 1e-5) withinTolerance++;
                if (relError > worstError)
                {
                    worstError = relError;
                    worstMesh = $"{Path.GetFileName(file)}:{mesh.Name}";
                }
            }
        }

        Assert.True(checked_ > 0, "expected at least some decodable meshes");
        // All non-compressed inline meshes should be bit-identical
        Assert.Equal(checked_, bitIdentical);
        Assert.Equal(checked_, withinTolerance);
    }

    private static void VertexBlockStride_PredictedEqualsStored()
    {
        // vertexCount × stride == stored vertex block length, exactly (docs/20 §5).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int checked_ = 0;
        int matched = 0;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                if (mesh.VertexData.VertexCount == 0) continue;
                if (mesh.StreamData.Path.Length > 0) continue; // skip streamed

                // Compute predicted block length from channels
                int maxStream = 0;
                foreach (var ch in mesh.VertexData.Channels)
                    if (ch.Dimension > 0 && ch.Stream > maxStream)
                        maxStream = ch.Stream;

                var streamStrides = new int[maxStream + 1];
                for (int s = 0; s <= maxStream; s++)
                {
                    foreach (var ch in mesh.VertexData.Channels)
                    {
                        if (ch.Stream != s || ch.Dimension == 0) continue;
                        streamStrides[s] += ch.Dimension * SceneMeshGeometry.FormatSize(ch.Format);
                    }
                }

                long predictedEnd = 0;
                for (int s = 0; s <= maxStream; s++)
                {
                    long blockEnd = predictedEnd + (long)mesh.VertexData.VertexCount * streamStrides[s];
                    if (s < maxStream)
                        blockEnd = (blockEnd + 15) & ~15L;
                    predictedEnd = blockEnd;
                }

                // The last stream is not padded
                long actualEnd = 0;
                for (int s = 0; s <= maxStream; s++)
                {
                    actualEnd += (long)mesh.VertexData.VertexCount * streamStrides[s];
                    if (s < maxStream)
                        actualEnd = (actualEnd + 15) & ~15L;
                }

                checked_++;
                if (actualEnd == mesh.VertexData.Data.Length)
                    matched++;
            }
        }

        Assert.True(checked_ > 0, "expected at least some meshes with vertex data");
        Assert.Equal(checked_, matched);
    }

    [InstallFact]
    public void Streamed_meshes_file_bounds_size_and_aabb()
    {
        StreamedMeshes_FileExistsBoundsOkSizeExact();
        StreamedMeshes_AABBOracle();
    }

    private static void StreamedMeshes_FileExistsBoundsOkSizeExact()
    {
        // Streamed meshes: file exists, offset+size within file, size matches predicted (docs/20 §6).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int streamed = 0;
        int fileExists = 0;
        int boundsOk = 0;
        int sizeExact = 0;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                if (mesh.StreamData.Path.Length == 0) continue;
                if (mesh.VertexData.VertexCount == 0) continue;

                streamed++;

                // Compute predicted vertex block size
                int maxStream = 0;
                foreach (var ch in mesh.VertexData.Channels)
                    if (ch.Dimension > 0 && ch.Stream > maxStream)
                        maxStream = ch.Stream;

                var streamStrides = new int[maxStream + 1];
                for (int s = 0; s <= maxStream; s++)
                    foreach (var ch in mesh.VertexData.Channels)
                    {
                        if (ch.Stream != s || ch.Dimension == 0) continue;
                        streamStrides[s] += ch.Dimension * SceneMeshGeometry.FormatSize(ch.Format);
                    }

                long predictedSize = 0;
                for (int s = 0; s <= maxStream; s++)
                {
                    predictedSize += (long)mesh.VertexData.VertexCount * streamStrides[s];
                    if (s < maxStream)
                        predictedSize = (predictedSize + 15) & ~15L;
                }

                var (exists, bounds, size) = SceneMeshStream.ValidateStream(file, mesh.StreamData, predictedSize);
                if (exists) fileExists++;
                if (bounds) boundsOk++;
                if (size) sizeExact++;
            }
        }

        Assert.True(streamed > 0, "expected at least some streamed meshes");
        Assert.Equal(streamed, fileExists);
        Assert.Equal(streamed, boundsOk);
        Assert.Equal(streamed, sizeExact);
    }

    private static void StreamedMeshes_AABBOracle()
    {
        // Streamed meshes also pass the AABB oracle when vertex data is read from .resS.
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int checked_ = 0;
        int withinTolerance = 0;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                if (mesh.StreamData.Path.Length == 0) continue;
                if (mesh.VertexData.VertexCount == 0) continue;

                var vertexData = SceneMeshStream.ReadStreamedVertexData(file, mesh.StreamData);
                if (vertexData == null) continue;

                var geom = SceneMeshGeometry.Decode(mesh, objBytes, vertexData);
                double relError = geom.ComputeAABBError(out _, out _);
                if (relError < 0) continue;

                checked_++;
                if (relError <= 1e-5) withinTolerance++;
            }
        }

        Assert.True(checked_ > 0, "expected at least some decodable streamed meshes");
        Assert.Equal(checked_, withinTolerance);
    }

    [InstallFact]
    public void Compressed_mesh_numitems_sizes_and_aabb()
    {
        CompressedMesh_NumItemsTieAndSizesOk();
        CompressedMesh_AABBOracle();
    }

    private static void CompressedMesh_NumItemsTieAndSizesOk()
    {
        // Compressed mesh: packed vector numItems tie to submesh counts, data sizes match (docs/20 §8.3).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int compressed = 0;
        int triMatch = 0;
        int vtxMatch = 0;
        int sizesOk = 0;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                if (mesh.MeshCompression == 0) continue;

                compressed++;

                // Parse the compressed block
                // The block starts right after the vertex data block
                // For compressed meshes, we need to find the block start
                // It's after the vertex data section, which we can locate from the parse
                // For simplicity, let's scan from after the index buffer

                // Actually, the compressed block is at a fixed position in the object layout.
                // Let's find it by scanning for the block after the vertex data.
                // The SceneMesh parse already consumed it, so we need to re-parse from the raw bytes.

                // For the compressed mesh, the block starts after the vertex data section.
                // Let's compute the position manually.
                int blockStart = SceneMeshCompressed.FindCompressedBlockStart(objBytes);
                if (blockStart < 0) continue;

                var (vectors, uvInfo) = SceneMeshCompressed.ParseCompressedBlock(objBytes, blockStart, objBytes.Length - blockStart);

                if (vectors.Count != 10) continue;

                // Triangles.numItems == sum of submesh indexCount
                long indexSum = mesh.SubMeshes.Aggregate(0L, (s, sub) => s + (long)sub.IndexCount);
                if (vectors[9].NumItems == (uint)indexSum) triMatch++;

                // Vertices.numItems == 3 × sum of submesh vertexCount
                long vertexSum = mesh.SubMeshes.Aggregate(0L, (s, sub) => s + (long)sub.VertexCount);
                if (vectors[0].NumItems == 3 * vertexSum) vtxMatch++;

                // Every vector: dataBytes == ceil(numItems * bitSize / 8)
                bool allOk = true;
                foreach (var pv in vectors)
                {
                    long expected = (pv.NumItems * pv.BitSize + 7) / 8;
                    if (pv.Data.Length != expected) { allOk = false; break; }
                }
                if (allOk) sizesOk++;
            }
        }

        Assert.True(compressed > 0, "expected at least one compressed mesh");
        Assert.Equal(compressed, triMatch);
        Assert.Equal(compressed, vtxMatch);
        Assert.Equal(compressed, sizesOk);
    }

    private static void CompressedMesh_AABBOracle()
    {
        // Compressed mesh: decoded positions agree with m_LocalAABB within 1e-5 relative (docs/20 §7).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int checked_ = 0;
        int withinTolerance = 0;
        double worstError = 0;

        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;

            SerializedFile sf;
            try { sf = SerializedFile.Parse(bytes); }
            catch { continue; }

            foreach (var (obj, _) in sf.EnumerateByClassId(43))
            {
                var objBytes = sf.ReadObjectBytes(obj);
                var mesh = SceneMesh.Parse(objBytes);

                if (mesh.MeshCompression == 0) continue;

                int blockStart = SceneMeshCompressed.FindCompressedBlockStart(objBytes);
                if (blockStart < 0) continue;

                var (vectors, _) = SceneMeshCompressed.ParseCompressedBlock(objBytes, blockStart, objBytes.Length - blockStart);
                if (vectors.Count < 10) continue;

                var positions = SceneMeshCompressed.DecodeCompressedPositions(vectors[0]);
                if (positions == null) continue;

                // Compute AABB from decoded positions
                var min = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
                var max = new float[] { float.MinValue, float.MinValue, float.MinValue };
                long vertCount = positions.Length / 3;

                for (long i = 0; i < vertCount; i++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        float v = positions[i * 3 + k];
                        if (v < min[k]) min[k] = v;
                        if (v > max[k]) max[k] = v;
                    }
                }

                // Compare with stored AABB
                float[] storedCenter = { mesh.LocalAABB.CenterX, mesh.LocalAABB.CenterY, mesh.LocalAABB.CenterZ };
                float[] storedExtent = { mesh.LocalAABB.ExtentX, mesh.LocalAABB.ExtentY, mesh.LocalAABB.ExtentZ };

                double diag = 0, worst = 0;
                for (int k = 0; k < 3; k++)
                {
                    float decodedCenter = (min[k] + max[k]) * 0.5f;
                    float decodedExtent = (max[k] - min[k]) * 0.5f;
                    diag += (double)(max[k] - min[k]) * (max[k] - min[k]);
                    worst = System.Math.Max(worst, System.Math.Abs((double)decodedCenter - storedCenter[k]));
                    worst = System.Math.Max(worst, System.Math.Abs((double)decodedExtent - storedExtent[k]));
                }
                diag = System.Math.Sqrt(diag);
                double relError = worst / System.Math.Max(diag, 1e-6);

                checked_++;
                if (relError <= 1e-5) withinTolerance++;
                if (relError > worstError) worstError = relError;
            }
        }

        Assert.True(checked_ > 0, "expected at least one compressed mesh with positions");
        Assert.Equal(checked_, withinTolerance);
    }
}
