// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>
/// The rules that decide what a third-party part model shows (plan 1472): which file a part with no model key uses. Synthetic folders in a
/// temp directory, so they run without an install. (Plan 1728: the depth-mask cases went with the ReStock port.)
/// </summary>
public class ModPartModelRulesTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-modrules-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private PartDefinition WritePart(string folder, string body, params string[] files)
    {
        var dir = Path.Combine(_root, "GameData", "Pack", folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "part.cfg"), "PART\n{\n    name = test_" + folder + "\n    module = Part\n" + body + "\n}\n");
        foreach (var file in files)
            File.WriteAllBytes(Path.Combine(dir, file), new byte[] { 1 });
        var (catalogue, _) = PartCatalogue.FromDirectory(Path.Combine(_root, "GameData"));
        Assert.True(catalogue.TryGet("test_" + folder, out var part));
        return part!;
    }

    [Fact]
    public void A_part_with_no_model_key_uses_the_one_model_file_beside_its_config()
    {
        // The Firespitter oblong multi-tank: no mesh, model or MODEL key, one .mu in the folder that is not called model.mu.
        var part = WritePart("OneMu", "", "FSoblongFuselage.mu");
        var resolved = PartModelPathResolver.Resolve(part, Path.Combine(_root, "GameData"));
        Assert.NotNull(resolved);
        Assert.Equal(PartModelSource.SingleMuFallback, resolved!.Value.Source);
        Assert.EndsWith("FSoblongFuselage.mu", resolved.Value.Path);
    }

    [Fact]
    public void A_part_with_no_model_key_prefers_a_file_called_model()
    {
        var part = WritePart("WithModel", "", "model.mu", "other.mu");
        var resolved = PartModelPathResolver.Resolve(part, Path.Combine(_root, "GameData"));
        Assert.NotNull(resolved);
        Assert.Equal(PartModelSource.Named, resolved!.Value.Source);
        Assert.EndsWith("model.mu", resolved.Value.Path);
    }

    [Fact]
    public void A_part_with_no_model_key_and_several_unnamed_models_or_no_model_file_has_none()
    {
        var many = WritePart("Many", "", "a.mu", "b.mu");
        Assert.Null(PartModelPathResolver.Resolve(many, Path.Combine(_root, "GameData")));
        var none = WritePart("None", "");
        Assert.Null(PartModelPathResolver.Resolve(none, Path.Combine(_root, "GameData")));
    }
}
