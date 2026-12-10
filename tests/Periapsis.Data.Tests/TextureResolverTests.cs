// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Texture;

namespace Periapsis.Data.Tests;

public class TextureResolverTests
{
    [Fact]
    public void Literal_path_wins_when_file_exists_and_a_missing_file_is_unresolved()
    {
        // Plan 2218 merge: the missing-file case (was Unresolved_when_missing) runs here.
        Unresolved_when_missing();

        using var tmp = new TempDir();
        var path = Path.Combine(tmp.Path, "foo.mbm");
        File.WriteAllBytes(path, [1, 2, 3]);

        var r = TextureResolver.Resolve(tmp.Path, "foo.mbm");
        Assert.Equal(TextureResolveKind.Literal, r.Kind);
        Assert.Equal(Path.GetFullPath(path), r.ResolvedPath);
    }

    [Fact]
    public void Extension_fallback_prefers_dds_and_falls_back_to_png()
    {
        // Plan 2218 merge: the png fallback with no dds (was Extension_fallback_png_when_no_dds) runs here.
        Extension_fallback_png_when_no_dds();

        using var tmp = new TempDir();
        File.WriteAllBytes(Path.Combine(tmp.Path, "bar.dds"), [1]);
        File.WriteAllBytes(Path.Combine(tmp.Path, "bar.png"), [2]);

        var r = TextureResolver.Resolve(tmp.Path, "bar.mbm");
        Assert.Equal(TextureResolveKind.ExtensionSubstituted, r.Kind);
        Assert.Equal(".dds", r.SubstitutedExtension);
        Assert.EndsWith("bar.dds", r.ResolvedPath, StringComparison.OrdinalIgnoreCase);
    }

    private static void Extension_fallback_png_when_no_dds()
    {
        using var tmp = new TempDir();
        File.WriteAllBytes(Path.Combine(tmp.Path, "tex.png"), [1]);

        var r = TextureResolver.Resolve(tmp.Path, "tex.tga");
        Assert.Equal(TextureResolveKind.ExtensionSubstituted, r.Kind);
        Assert.Equal(".png", r.SubstitutedExtension);
    }

    private static void Unresolved_when_missing()
    {
        using var tmp = new TempDir();
        var r = TextureResolver.Resolve(tmp.Path, "missing.mbm");
        Assert.Equal(TextureResolveKind.Unresolved, r.Kind);
        Assert.False(r.Success);
    }

    [Fact]
    public void Relative_subdir_in_reference()
    {
        using var tmp = new TempDir();
        var sub = Path.Combine(tmp.Path, "Assets");
        Directory.CreateDirectory(sub);
        File.WriteAllBytes(Path.Combine(sub, "dust.dds"), [1]);

        var r = TextureResolver.Resolve(tmp.Path, "Assets/dust.mbm");
        Assert.True(r.Success);
        Assert.Equal(TextureResolveKind.ExtensionSubstituted, r.Kind);
    }

    [Fact]
    public void List_candidates_reports_ambiguity()
    {
        using var tmp = new TempDir();
        File.WriteAllBytes(Path.Combine(tmp.Path, "DustParticle.dds"), [1]);
        File.WriteAllBytes(Path.Combine(tmp.Path, "DustParticle.png"), [2]);

        var c = TextureResolver.ListCandidateExtensions(tmp.Path, "DustParticle");
        Assert.Equal(2, c.Count);
        Assert.Contains(".dds", c);
        Assert.Contains(".png", c);
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            TestTemp.Root,
            "periapsis-tex-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch { /* best effort */ }
        }
    }
}
