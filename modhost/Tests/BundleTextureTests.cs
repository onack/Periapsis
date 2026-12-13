// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.ModHost.Native.Bundles;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>Plan 1625: bundle texture pixels (the decoder on synthetic blocks; every mod bundle of the corpus with its format distribution).</summary>
public sealed class BundleTextureDecodeTests
{
    [Fact]
    public void A_dxt1_block_gives_its_two_end_colours_and_the_thirds()
    {
        // c0 = pure red (565: 0xF800), c1 = pure blue (0x001F); indices row 0: 0,1,2,3, other rows 0.
        var block = new byte[] { 0x00, 0xF8, 0x1F, 0x00, 0b11_10_01_00, 0, 0, 0 };
        var rgba = BundleTextures.Pixels(block, 4, 4, 10)!;
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, rgba[0..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, rgba[4..8]);
        Assert.Equal(new byte[] { 170, 0, 85, 255 }, rgba[8..12]);
        Assert.Equal(new byte[] { 85, 0, 170, 255 }, rgba[12..16]);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, rgba[16..20]);
    }

    [Fact]
    public void A_dxt5_block_reads_its_alpha_ramp()
    {
        // alpha0 255, alpha1 0 (eight steps), first pixel index 1 (alpha 0), second index 0 (255); colour block white.
        var block = new byte[] { 255, 0, 0b00_000_001, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0 };
        var rgba = BundleTextures.Pixels(block, 4, 4, 12)!;
        Assert.Equal(new byte[] { 255, 255, 255, 0 }, rgba[0..4]);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, rgba[4..8]);
    }

    [Theory]
    [InlineData(4, 4)]     // serial path
    [InlineData(512, 512)] // exactly the parallel threshold: whole blocks
    [InlineData(600, 500)] // parallel, the last block partial
    public void An_rgb24_image_converts_to_the_same_bytes_as_the_per_pixel_rule(int w, int h)
    {
        // Plan 2291: the row-parallel conversion (format 3, large images) writes each pixel once, so its bytes are the per-pixel rule's.
        var n = w * h;
        var data = new byte[3 * n];
        for (var i = 0; i < data.Length; i++)
            data[i] = (byte)(i * 73 + (i >> 9) * 31 + 19);
        var expected = new byte[4 * n];
        for (var i = 0; i < n; i++)
        {
            expected[4 * i] = data[3 * i];
            expected[4 * i + 1] = data[3 * i + 1];
            expected[4 * i + 2] = data[3 * i + 2];
            expected[4 * i + 3] = 255;
        }
        Assert.Equal(expected, BundleTextures.Pixels(data, w, h, 3));
        Assert.Null(BundleTextures.Pixels(data[..^1], w, h, 3)); // a short block is refused, as before
    }

    [Fact]
    public void A_texture_with_pixels_is_published_top_row_first()
    {
        var t = new UnityEngine.Texture2D(2, 2);
        t.SetPixel(0, 0, new UnityEngine.Color(1f, 0f, 0f, 1f)); // bottom left
        t.Apply();
        var key = NativeModuleProvider.PublishedTexture(t)!;
        Assert.StartsWith(ExternalTextures.Prefix, key);
        Assert.True(ExternalTextures.TryGet(key, out var p));
        Assert.Equal(2, p.Width);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, p.Rgba[8..12]); // bottom row is the second row of the picture
        var v = p.Version;
        t.SetPixel(1, 1, new UnityEngine.Color(0f, 1f, 0f, 1f));
        t.Apply();
        Assert.Equal(key, NativeModuleProvider.PublishedTexture(t));
        Assert.True(ExternalTextures.TryGet(key, out p));
        Assert.NotEqual(v, p.Version);
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, p.Rgba[4..8]);
        Assert.Null(NativeModuleProvider.PublishedTexture(new UnityEngine.Texture2D { name = "by name" }));
    }
}

[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class BundleTextureCorpusTests
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;

    public BundleTextureCorpusTests(ITestOutputHelper o) => _out = o;

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Every_mod_bundle_texture_is_counted_by_format()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var files = Directory.GetFiles(gameData, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".dat" or ".ksp" or ".assetbundle" or ".bundle")
            .Where(f => !f.Replace('\\', '/').Contains("/GameData/Squad", StringComparison.OrdinalIgnoreCase)) // the game's own and its expansions
            .ToList();
        int read = 0, textures = 0, decoded = 0, empty = 0;
        var notRead = new List<string>();
        var notDecoded = new List<string>();
        var byFormat = new SortedDictionary<int, (int All, int Ok)>();
        foreach (var f in files)
        {
            BundleFile b;
            try
            {
                using (var s = File.OpenRead(f))
                {
                    var head = new byte[7];
                    if (s.Read(head, 0, 7) < 7 || System.Text.Encoding.ASCII.GetString(head) != "UnityFS")
                        continue; // not a bundle (a mod's own data file)
                }
                b = BundleFile.Read(f);
            }
            catch (InvalidDataException e)
            {
                notRead.Add(Path.GetRelativePath(gameData, f) + ": " + e.Message);
                continue;
            }
            read++;
            foreach (var o in b.Objects.Where(o => o.TypeName == "Texture2D"))
            {
                // A texture with no size and no bytes (a font's placeholder the engine fills at run time) holds no pixels to decode: counted apart.
                if (o.Fields.GetValueOrDefault("m_Width") is long w0 && w0 == 0 && (o.Fields.GetValueOrDefault("image data") as ArraySegment<byte>?)?.Count is null or 0)
                {
                    empty++;
                    continue;
                }
                textures++;
                var fmt = BundleTextures.FormatOf(o);
                var ok = BundleTextures.Decode(b, o) is not null;
                if (ok)
                    decoded++;
                else if (notDecoded.Count < 5)
                    notDecoded.Add($"{Path.GetFileName(f)}:{o.Name} {o.Fields.GetValueOrDefault("m_Width")}x{o.Fields.GetValueOrDefault("m_Height")} fmt {fmt} data {(o.Fields.GetValueOrDefault("image data") as ArraySegment<byte>?)?.Count} stream {string.Join(",", ((o.Fields.GetValueOrDefault("m_StreamData") as Dictionary<string, object?>) ?? new()).Select(kv => kv.Key + "=" + kv.Value))} res [{string.Join(",", b.Resources.Keys)}]");
                var (all, okCount) = byFormat.GetValueOrDefault(fmt);
                byFormat[fmt] = (all + 1, okCount + (ok ? 1 : 0));
            }
        }
        _out.WriteLine($"bundles read {read} of {read + notRead.Count}; textures decoded {decoded} of {textures} (and {empty} empty placeholders)");
        foreach (var (fmt, (all, ok)) in byFormat)
            _out.WriteLine($"  format {fmt}: {ok} of {all} decoded");
        foreach (var n in notRead)
            _out.WriteLine("  not read: " + n);
        foreach (var n in notDecoded)
            _out.WriteLine("  not decoded: " + n);
        Assert.True(read >= 2);
        Assert.True(textures > 0);
        // Every texture in a format the decoder lists decodes.
        foreach (var (fmt, (all, ok)) in byFormat)
            if (fmt is 1 or 3 or 4 or 5 or 7 or 10 or 12 or 14 or 28 or 29)
                Assert.True(ok == all, $"format {fmt}: {ok} of {all}");
    }

    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    public void Dynamic_battery_storage_window_images_have_pixels()
    {
        ExternalTextures.Clear();
        var (p, exceptions) = ModBundleTests.RunEditor("DynamicBatteryStorage", _out);
        Assert.Empty(exceptions);
        var window = Assert.Single(p.GuiWindows(), w => !w.Screen);
        var images = window.Elements.Where(e => e.Kind == ExternalGuiKind.Texture).ToList();
        var withPixels = images.Where(e => e.TextureName.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal)).ToList();
        _out.WriteLine($"images {images.Count}, with pixels {withPixels.Count}; published {ExternalTextures.Count}");
        foreach (var e in images.Take(20))
            _out.WriteLine($"  {e.TextureName} {e.Width:F0}x{e.Height:F0} uv {e.Uv}");
        Assert.NotEmpty(withPixels);
        Assert.True(ExternalTextures.TryGet(withPixels[0].TextureName, out var pic));
        Assert.True(pic.Rgba.Where((b, i) => i % 4 == 3).Any(a => a > 0), "some pixel is not fully transparent");
    }
}
