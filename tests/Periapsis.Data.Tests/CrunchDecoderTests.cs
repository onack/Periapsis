// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 280: the crunched-texture transcoder. The malformed-input tests need no install; the install-backed one (skipped without it) decodes every crunched texture
/// the launch pad prefab names, with expected values read from an independent reference decoder (an open-source texture decoder library, outside this repository)
/// and written out here by hand.
/// </summary>
public class CrunchDecoderTests
{
    [Fact]
    public void Garbage_is_not_a_stream_and_a_truncated_header_is_refused_not_thrown()
    {
        Assert.Null(CrunchDecoder.TryDecode(new byte[0]));
        Assert.Null(CrunchDecoder.TryDecode(new byte[100]));
        var wrongSignature = new byte[200];
        wrongSignature[0] = (byte)'H';
        wrongSignature[1] = (byte)'y';
        Assert.Null(CrunchDecoder.TryDecode(wrongSignature));

        var truncated = new byte[80];
        truncated[0] = (byte)'H';
        truncated[1] = (byte)'x';
        truncated[3] = 74; // header size
        Assert.Null(CrunchDecoder.TryDecode(truncated));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_install_s_ground_masks_transcode_to_their_dxt1_mip_chain()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;
        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var sf = SerializedFile.Open(path);
        var hierarchy = SceneHierarchy.Build(sf);
        var workspace = new AssetWorkspace(dataDir);
        var extractor = new FacilityModelExtractor(dataDir, path, sf, workspace);

        var goToTransform = new Dictionary<long, long>();
        foreach (var (tPathId, t) in hierarchy.TransformsByPathId)
        {
            if (t.GameObject.FileId == 0 && t.GameObject.PathId != 0)
                goToTransform[t.GameObject.PathId] = tPathId;
        }

        var masks = 0;
        foreach (var (goPathId, go) in hierarchy.GameObjectsByPathId)
        {
            if (!go.Name.StartsWith("LaunchPadLevel", StringComparison.Ordinal) || !goToTransform.ContainsKey(goPathId))
                continue;
            var result = extractor.Extract(goPathId);
            foreach (var entries in result.MaterialsByGoName.Values)
            {
                foreach (var entry in entries)
                {
                    if (!GroundSplatRules.IsSplat(entry.Material.Properties))
                        continue;
                    var maskProperty = entry.Material.Properties.First(p => p.Name == GroundSplatRules.BlendMaskProperty);
                    var (fileId, pathId) = entry.TexturePPtrs[maskProperty.TextureIndex!.Value];
                    var reference = result.TextureReferences[FacilityModelExtractor.TextureRefKey.For(fileId, pathId)];
                    var decoded = FacilityTextureDecoder.Decode(reference, dataDir, expandCrunched: true);
                    Assert.NotNull(decoded);
                    Assert.Equal(UnityTextureFormat.DXT1, decoded!.SourceFormat);
                    Assert.True(decoded.Width is 2048 or 4096, "mask size " + decoded.Width);
                    // The whole chain, down to 1 x 1: 8 bytes a 4 x 4 block, a block each for the levels under 4 pixels.
                    var expected = 0;
                    for (int w = decoded.Width, h = decoded.Height; ; w = Math.Max(1, w / 2), h = Math.Max(1, h / 2))
                    {
                        expected += Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 8;
                        if (w == 1 && h == 1) break;
                    }
                    Assert.Equal(expected, decoded.PixelData.Length);
                    Assert.Equal(decoded.Width == 4096 ? 13 : 12, decoded.MipCount);
                    // The reference decoder's first block of the launch pad's own mask ("mask"): colour 0 = 0xFFFF, colour 1 = 0xFFFE, every selector 0.
                    if (FacilityTextureDecoder.TextureName(reference) == "mask")
                        Assert.Equal(new byte[] { 0xFF, 0xFF, 0xFE, 0xFF, 0, 0, 0, 0 }, decoded.PixelData.Take(8).ToArray());
                    masks++;
                }
            }
        }
        Assert.True(masks > 0, "no ground splat mask found");
    }
}
