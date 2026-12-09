// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2230: the stock bodies' colour maps are decoded ahead on workers (<see cref="ScaledSpaceTextures.WarmStockMaps"/>), so the mod start's
/// per-body call finds them. An install with no textures gives every body no map, warmed or not, and warming it never throws.
/// </summary>
[Collection("NativeWorld")]
public sealed class ScaledSpaceTexturesTests
{
    [Fact]
    public void Warming_an_install_with_no_textures_gives_every_body_no_map()
    {
        var root = Path.Combine(CorpusCopy.RunRoot, "periapsis-2230-none-" + Guid.NewGuid().ToString("N"));
        ScaledSpaceTextures.WarmStockMaps(root);
        Assert.Null(ScaledSpaceTextures.For("Laythe", root));
        Assert.Null(ScaledSpaceTextures.For("Kerbin", root));
    }

    [Fact]
    public void A_body_with_no_map_name_or_no_install_has_no_map_and_warming_it_is_harmless()
    {
        ScaledSpaceTextures.WarmStockMaps(Path.Combine(CorpusCopy.RunRoot, "periapsis-2230-empty"));
        Assert.Null(ScaledSpaceTextures.For("NotABody", Path.Combine(CorpusCopy.RunRoot, "periapsis-2230-empty")));
        Assert.Null(ScaledSpaceTextures.For("Laythe", null));
    }
}
