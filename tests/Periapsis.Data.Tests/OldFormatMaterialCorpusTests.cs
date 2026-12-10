// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Texture;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 055: every old-format (v0–3) material payload in the install decodes with properties
/// matching the layout table, all texture slots are valid, bump slots' textures have mean
/// satisfy the unit-normal constraint, and the four chute canopies resolve
/// to a different texture than their casing.
/// </summary>
[Trait("Tier", "Install")]
public class OldFormatMaterialCorpusTests
{
    private readonly ITestOutputHelper _out;
    public OldFormatMaterialCorpusTests(ITestOutputHelper o) => _out = o;

    /// <summary>
    /// Expected property count per shader index, from the layout table in MuMeshExtractor.
    /// The extractor fails on a mismatch, so matching these counts confirms exact consumption.
    /// </summary>
    private static readonly int[] ExpectedPropCount =
    {
        0, 1, 3, 2, 4, 3, 5, 6, 2, 3, 1, 4, 2, 2, 0, 3,
    };

    [InstallFact]
    public void All_old_format_payloads_decode_with_expected_property_counts()
    {
        var root = KspCorpus.InstallRootRequired;

        var files = Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories);
        int totalOld = 0, oldFormatFiles = 0, totalSlots = 0, invalidSlots = 0, nonFiniteScale = 0;
        var perIndex = new Dictionary<int, int>();
        var failures = new List<string>();

        foreach (var f in files)
        {
            ModelExtract extract;
            try { extract = InstallCache.MuExtract(f); }
            catch (System.Exception ex)
            {
                failures.Add($"{Path.GetFileName(Path.GetDirectoryName(f))}: {ex.Message}");
                continue;
            }

            var fileHasOld = false;
            var texCount = extract.TextureRefs.Count;
            foreach (var mat in extract.Materials)
            {
                if (mat.ShaderIndex == null) continue;
                totalOld++;
                fileHasOld = true;
                var idx = mat.ShaderIndex.Value;

                if (!perIndex.ContainsKey(idx)) perIndex[idx] = 0;
                perIndex[idx]++;

                if (idx >= 0 && idx < ExpectedPropCount.Length)
                {
                    var expected = ExpectedPropCount[idx];
                    if (mat.Properties.Count != expected)
                        failures.Add($"{mat.Name}: index {idx} expected {expected} props, got {mat.Properties.Count}");
                }

                // Merged from All_texture_slots_are_valid: every texture slot points inside the model's texture table.
                foreach (var prop in mat.Properties)
                {
                    if (prop.Kind != MaterialPropertyKind.Texture) continue;
                    totalSlots++;
                    var texIdx = prop.TextureIndex;
                    if (texIdx == null) continue;
                    if (texIdx < 0 || texIdx >= texCount)
                    {
                        invalidSlots++;
                        failures.Add($"{Path.GetFileName(Path.GetDirectoryName(f))}/{mat.Name}: {prop.Name} idx={texIdx} but texCount={texCount}");
                        continue;
                    }
                    if (prop.Floats != null && prop.Floats.Length >= 4 && prop.Floats.Take(4).Any(v => !float.IsFinite(v)))
                        nonFiniteScale++;
                }
            }

            if (fileHasOld) oldFormatFiles++;
        }

        _out.WriteLine($"{files.Length} .mu files, {oldFormatFiles} with old-format materials");
        _out.WriteLine($"{totalOld} old-format materials total");
        foreach (var kvp in perIndex.OrderBy(k => k.Key))
            _out.WriteLine($"  index {kvp.Key}: {kvp.Value} materials, {ExpectedPropCount[kvp.Key]} props each");
        _out.WriteLine($"{failures.Count} failures");
        foreach (var x in failures.Take(20)) _out.WriteLine("  " + x);

        _out.WriteLine($"{totalSlots} texture slots total, {invalidSlots} invalid, {nonFiniteScale} non-finite scale/offset values");
        Assert.Empty(failures);
        Assert.Equal(0, invalidSlots);
        Assert.Equal(0, nonFiniteScale);
        Assert.True(totalOld >= 370, $"expected at least 370 old-format materials, got {totalOld}");
    }

    /// <summary>
    /// Falsification test for the <c>_BumpMap</c> role. A tangent-space normal map stores unit
    /// vectors, so per pixel it must satisfy a constraint random or diffuse images do not:
    /// either the (A, G) pair decodes inside the unit disc with a mean near (0.5, 0.5) — the
    /// alpha/green-packed convention — or the RGB triple decodes to a unit vector with z &gt; 0.
    /// Distinct bump textures are tested; distinct main textures are the control and should
    /// mostly fail. (Flat grey, the earlier criterion, is not a normal-map signature: a
    /// uniform (0.5, 0.5, 0.5) image passes it and 61 of 362 diffuse textures did.)
    /// </summary>
    [InstallFact]
    public void Bump_slot_textures_satisfy_the_unit_normal_constraint()
    {
        var root = KspCorpus.InstallRootRequired;

        var files = Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories);
        var bumpPaths = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        var mainPaths = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        int bumpSlots = 0, sameAsMain = 0;

        foreach (var f in files)
        {
            ModelExtract extract;
            try { extract = InstallCache.MuExtract(f); }
            catch { continue; }
            var modelDir = Path.GetDirectoryName(f)!; // f is a file path from the corpus walk, never a root

            foreach (var mat in extract.Materials)
            {
                if (mat.ShaderIndex == null) continue;
                string? bump = null, main = null;
                foreach (var prop in mat.Properties)
                {
                    if (prop.Kind != MaterialPropertyKind.Texture || prop.TextureIndex is not int idx) continue;
                    if (idx < 0 || idx >= extract.TextureRefs.Count) continue;
                    var resolved = TextureResolver.Resolve(modelDir, extract.TextureRefs[idx]);
                    if (!resolved.Success || resolved.ResolvedPath == null) continue;
                    if (prop.Name == "_BumpMap") bump = resolved.ResolvedPath;
                    if (prop.Name == "_MainTex") main = resolved.ResolvedPath;
                }
                if (bump != null)
                {
                    bumpSlots++;
                    bumpPaths.Add(bump);
                    if (main != null && string.Equals(bump, main, System.StringComparison.OrdinalIgnoreCase))
                        sameAsMain++;
                }
                if (main != null) mainPaths.Add(main);
            }
        }
        mainPaths.ExceptWith(bumpPaths);

        var (bumpN, bumpAg, bumpRgb, bumpFail) = Classify(bumpPaths, "BUMP");
        var (mainN, mainAg, mainRgb, _) = Classify(mainPaths, null);

        _out.WriteLine($"{bumpSlots} bump slots, {sameAsMain} share the main texture; {bumpPaths.Count} distinct bump textures");
        _out.WriteLine($"bump textures: {bumpN} decoded, {bumpAg} A/G-packed, {bumpRgb} RGB-direct, {bumpFail} neither");
        _out.WriteLine($"main textures (control): {mainN} decoded, {mainAg} A/G-packed, {mainRgb} RGB-direct");

        Assert.Equal(0, sameAsMain);
        Assert.True(bumpN > 0, "no bump textures decoded");
        Assert.Equal(0, bumpFail);
        Assert.True((mainAg + mainRgb) * 10 < mainN,
            $"control: {mainAg + mainRgb} of {mainN} main textures pass the normal constraint");
    }

    private (int decoded, int ag, int rgb, int neither) Classify(IEnumerable<string> paths, string? tag)
    {
        int decoded = 0, ag = 0, rgb = 0, neither = 0;
        // The per-pixel decode of the top mip is the cost; the textures are independent, so decode them in parallel (plan 759).
        var list = paths.ToList();
        var stats = new TexStats?[list.Count];
        System.Threading.Tasks.Parallel.For(0, list.Count, i => stats[i] = DecodeStats(list[i]));
        for (var k = 0; k < list.Count; k++)
        {
            var path = list[k];
            var s = stats[k];
            if (s == null) continue;
            decoded++;
            var st = s.Value;
            var isAg = st.FracAgInDisc >= 0.99 && IsNear(st.MeanA, 0.5, 0.15) && IsNear(st.MeanG, 0.5, 0.15);
            var isRgb = st.FracRgbUnit >= 0.95 && st.MeanB > 0.7;
            if (isAg) ag++;
            else if (isRgb) rgb++;
            else
            {
                neither++;
                if (tag != null)
                    _out.WriteLine($"  {tag}-NEITHER {Path.GetFileName(path)}: mean RGBA=({st.MeanR:F2},{st.MeanG:F2},{st.MeanB:F2},{st.MeanA:F2}) agDisc={st.FracAgInDisc:F3} rgbUnit={st.FracRgbUnit:F3}");
            }
        }
        return (decoded, ag, rgb, neither);
    }

    private static bool IsNear(double value, double target, double tolerance)
        => System.Math.Abs(value - target) <= tolerance;

    [InstallFact]
    public void Chute_canopy_material_differs_from_casing()
    {
        var root = KspCorpus.InstallRootRequired;

        var chuteModelDirs = new[]
        {
            "parachuteMk25",
            "parachuteMk16-XL",
            "parachuteMk2-R",
            "parachuteMk12-R",
        };

        var gameData = Path.Combine(root, "GameData");
        var found = 0;

        foreach (var dirName in chuteModelDirs)
        {
            var modelFile = Directory.GetFiles(gameData, "model.mu", SearchOption.AllDirectories)
                .FirstOrDefault(f => f.Contains(dirName));
            if (modelFile == null)
            {
                _out.WriteLine($"not found: {dirName}");
                continue;
            }

            var extract = InstallCache.MuExtract(modelFile);
            if (extract.Materials.Count < 2)
            {
                _out.WriteLine($"{dirName}: only {extract.Materials.Count} material(s), skip");
                continue;
            }

            var canopy = extract.Materials.FirstOrDefault(m =>
                m.Name != null && m.Name.Contains("canopy", System.StringComparison.OrdinalIgnoreCase));
            var casing = extract.Materials.FirstOrDefault(m =>
                m.Name != null && (m.Name.Contains("chute", System.StringComparison.OrdinalIgnoreCase)
                    || m.Name.Contains("casing", System.StringComparison.OrdinalIgnoreCase)));

            if (canopy == null || casing == null)
            {
                _out.WriteLine($"{dirName}: canopy={canopy?.Name} casing={casing?.Name}");
                foreach (var m in extract.Materials)
                    _out.WriteLine($"  mat: {m.Name} mainTex={m.MainTexIndex}");
                continue;
            }

            found++;
            _out.WriteLine($"{dirName}: canopy mainTex={canopy.MainTexIndex}, casing mainTex={casing.MainTexIndex}");
            Assert.NotEqual(casing.MainTexIndex, canopy.MainTexIndex);
        }

        Assert.True(found >= 4, $"expected at least 4 chute canopy/casing pairs, got {found}");
    }

    /// <summary>
    /// Tag-8 renderer material indices (docs/02 §8.8.1): every index is inside the model's
    /// material table, each renderer object has meshes, and on the four two-material chutes
    /// the canopy object's renderer names the canopy material (plan 055's reported bug:
    /// every renderer used to receive the whole material array, so one-submesh meshes drew
    /// with material 0).
    /// </summary>
    [InstallFact]
    public void Renderer_material_indices_are_in_range_and_pick_the_canopy_material()
    {
        var root = KspCorpus.InstallRootRequired;

        var files = Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories);
        int renderers = 0, indices = 0, outOfRange = 0, withoutMesh = 0, submeshMismatch = 0;
        var outOfRangeFiles = new HashSet<string>();
        foreach (var f in files)
        {
            ModelExtract extract;
            try { extract = InstallCache.MuExtract(f); }
            catch { continue; }
            if (extract.RootObject == null) continue;
            var stack = new Stack<ObjectNode>();
            stack.Push(extract.RootObject);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                foreach (var c in node.Children) stack.Push(c);
                if (node.MaterialIndices == null) continue;
                renderers++;
                if (node.Meshes.Count == 0) withoutMesh++;
                var visual = node.Meshes.Where(m => !m.IsCollision).ToList();
                var subs = visual.Sum(m => m.Submeshes.Count);
                if (visual.Count > 0 && subs != node.MaterialIndices.Count) submeshMismatch++;
                foreach (var i in node.MaterialIndices)
                {
                    indices++;
                    if (i < 0 || i >= extract.Materials.Count)
                    {
                        outOfRange++;
                        outOfRangeFiles.Add(Path.GetFileName(Path.GetDirectoryName(f)!));
                    }
                }
            }
        }
        _out.WriteLine($"{renderers} renderers, {indices} material indices, {outOfRange} out of range, " +
                       $"{withoutMesh} without a mesh, {submeshMismatch} with index count != visual submesh count");
        Assert.True(submeshMismatch <= 2, $"{submeshMismatch} index/submesh mismatches (2 known)");
        Assert.True(renderers > 0);
        // Plan 079: version-0 renderers carry their index (docs/02 §8.8.1). Plan 103: decouplerRadialHDM's material
        // table now parses (§8.9), so none is out of range.
        Assert.True(outOfRange == 0, $"{outOfRange} out-of-range indices in {string.Join(", ", outOfRangeFiles)}");

        var gameData = Path.Combine(root, "GameData");
        foreach (var dir in new[] { "parachuteMk25", "parachuteMk16-XL", "parachuteMk2-R", "parachuteMk12-R" })
        {
            var modelFile = Directory.GetFiles(gameData, "model.mu", SearchOption.AllDirectories)
                .First(p => p.Contains(dir));
            var extract = InstallCache.MuExtract(modelFile);
            var canopyMat = extract.Materials.ToList().FindIndex(m =>
                m.Name != null && m.Name.Contains("canopy", System.StringComparison.OrdinalIgnoreCase));
            var users = new List<string>();
            var stack = new Stack<ObjectNode>();
            stack.Push(extract.RootObject!);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                foreach (var c in node.Children) stack.Push(c);
                if (node.MaterialIndices != null && node.MaterialIndices.Contains(canopyMat))
                    users.Add(node.Name);
            }
            _out.WriteLine($"{dir}: canopy material {canopyMat} used by [{string.Join(", ", users)}]");
            Assert.NotEmpty(users);
        }
    }

    // ── DXT1/DXT5 software decode (top mip) for the normal-constraint test ────

    private readonly record struct TexStats(
        double MeanR, double MeanG, double MeanB, double MeanA, double FracAgInDisc, double FracRgbUnit);

    /// <summary>Decode a DDS's top mip (DXT1 or DXT5) and return per-pixel constraint stats.</summary>
    private static TexStats? DecodeStats(string path)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); } catch { return null; }
        if (bytes.Length < 128 || bytes[0] != 'D' || bytes[1] != 'D' || bytes[2] != 'S' || bytes[3] != ' ')
            return null;
        var height = System.BitConverter.ToInt32(bytes, 12);
        var width = System.BitConverter.ToInt32(bytes, 16);
        var fourCC = System.Text.Encoding.ASCII.GetString(bytes, 84, 4);
        if (width <= 0 || height <= 0) return null;
        var blockSize = fourCC == "DXT1" ? 8 : fourCC == "DXT5" ? 16 : 0;
        if (blockSize == 0) return null;

        var blocks = ((width + 3) / 4) * ((height + 3) / 4);
        if (128 + (long)blocks * blockSize > bytes.Length) return null;

        double sR = 0, sG = 0, sB = 0, sA = 0;
        long n = 0, inDisc = 0, unit = 0;
        var rgba = new byte[16 * 4];
        for (var b = 0; b < blocks; b++)
        {
            var off = 128 + b * blockSize;
            if (blockSize == 16)
            {
                DecodeDxt5Alpha(bytes, off, rgba);
                DecodeColourBlock(bytes, off + 8, rgba, fourColour: true);
            }
            else
            {
                for (var i = 0; i < 16; i++) rgba[i * 4 + 3] = 255;
                DecodeColourBlock(bytes, off, rgba, fourColour: false);
            }
            for (var i = 0; i < 16; i++)
            {
                double r = rgba[i * 4] / 255.0, g = rgba[i * 4 + 1] / 255.0,
                       bl = rgba[i * 4 + 2] / 255.0, a = rgba[i * 4 + 3] / 255.0;
                sR += r; sG += g; sB += bl; sA += a; n++;
                double x = 2 * a - 1, y = 2 * g - 1;
                if (x * x + y * y <= 1.1) inDisc++;
                double vx = 2 * r - 1, vy = 2 * g - 1, vz = 2 * bl - 1;
                var len = System.Math.Sqrt(vx * vx + vy * vy + vz * vz);
                if (System.Math.Abs(len - 1) <= 0.15 && vz > 0) unit++;
            }
        }
        if (n == 0) return null;
        return new TexStats(sR / n, sG / n, sB / n, sA / n, (double)inDisc / n, (double)unit / n);
    }

    private static void DecodeDxt5Alpha(byte[] d, int off, byte[] rgba)
    {
        int a0 = d[off], a1 = d[off + 1];
        var pal = new int[8];
        pal[0] = a0; pal[1] = a1;
        if (a0 > a1)
            for (var i = 1; i < 7; i++) pal[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        else
        {
            for (var i = 1; i < 5; i++) pal[i + 1] = ((5 - i) * a0 + i * a1) / 5;
            pal[6] = 0; pal[7] = 255;
        }
        ulong bits = 0;
        for (var i = 0; i < 6; i++) bits |= (ulong)d[off + 2 + i] << (8 * i);
        for (var i = 0; i < 16; i++)
            rgba[i * 4 + 3] = (byte)pal[(int)((bits >> (3 * i)) & 7)];
    }

    private static void DecodeColourBlock(byte[] d, int off, byte[] rgba, bool fourColour)
    {
        var c0 = (ushort)(d[off] | (d[off + 1] << 8));
        var c1 = (ushort)(d[off + 2] | (d[off + 3] << 8));
        var idx = (uint)(d[off + 4] | (d[off + 5] << 8) | (d[off + 6] << 16) | (d[off + 7] << 24));
        var pal = new int[4, 3];
        Rgb565(c0, out pal[0, 0], out pal[0, 1], out pal[0, 2]);
        Rgb565(c1, out pal[1, 0], out pal[1, 1], out pal[1, 2]);
        var four = fourColour || c0 > c1;
        for (var k = 0; k < 3; k++)
        {
            if (four)
            {
                pal[2, k] = (2 * pal[0, k] + pal[1, k]) / 3;
                pal[3, k] = (pal[0, k] + 2 * pal[1, k]) / 3;
            }
            else
            {
                pal[2, k] = (pal[0, k] + pal[1, k]) / 2;
                pal[3, k] = 0;
            }
        }
        for (var i = 0; i < 16; i++)
        {
            var p = (int)((idx >> (2 * i)) & 3);
            rgba[i * 4] = (byte)pal[p, 0];
            rgba[i * 4 + 1] = (byte)pal[p, 1];
            rgba[i * 4 + 2] = (byte)pal[p, 2];
        }
    }

    private static void Rgb565(ushort c, out int r, out int g, out int b)
    {
        int r5 = (c >> 11) & 0x1F, g6 = (c >> 5) & 0x3F, b5 = c & 0x1F;
        r = (r5 << 3) | (r5 >> 2);
        g = (g6 << 2) | (g6 >> 4);
        b = (b5 << 3) | (b5 >> 2);
    }
}
