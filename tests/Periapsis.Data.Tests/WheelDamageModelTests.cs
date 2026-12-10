// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 1745: the intact and the broken object of a stock wheel (<c>ModuleWheelDamage</c>'s <c>undamagedTransformName</c> and
/// <c>damagedTransformName</c>). Over every wheel part of the install: each named object is in the model with a mesh, and neither
/// is inside the other (so hiding the broken one leaves the intact one drawn). Every broken object is active in its model file, so a
/// head that does not hide it draws both wheels at once.
/// </summary>
[Trait("Tier", "Install")]
public class WheelDamageModelTests
{
    private readonly ITestOutputHelper _out;

    public WheelDamageModelTests(ITestOutputHelper output) => _out = output;

    private static ObjectNode? FindNamed(ObjectNode node, string name)
    {
        if (string.Equals(node.Name, name, StringComparison.Ordinal))
            return node;
        foreach (var child in node.Children)
            if (FindNamed(child, name) is { } found)
                return found;
        return null;
    }

    private static bool Contains(ObjectNode node, ObjectNode other)
    {
        foreach (var child in node.Children)
            if (ReferenceEquals(child, other) || Contains(child, other))
                return true;
        return false;
    }

    private static bool HasMesh(ObjectNode node) => node.Meshes.Count > 0 || node.Children.Any(HasMesh);

    [InstallFact]
    public void Install_every_wheel_part_with_a_broken_object_has_separate_intact_and_broken_objects()
    {
        var gameData = Path.Combine(KspCorpus.InstallRootRequired, "GameData");
        var catalogue = InstallCache.PartCatalogueFrom(gameData).Catalogue;
        var wheels = 0;
        var pairs = new List<string>();
        var problems = new List<string>();
        foreach (var part in catalogue.Parts)
        {
            if (!WheelPartData.TryParseWheel(part, out var spec))
                continue;
            wheels++;
            if (string.IsNullOrEmpty(spec.DamagedTransformName))
                continue;
            var resolution = PartModelPathResolver.Resolve(part, gameData);
            if (resolution is null)
            {
                problems.Add($"{part.Name}: no model");
                continue;
            }
            var root = ModelExtractCache.ExtractFile(resolution.Value.Path).RootObject;
            var intact = root is null || string.IsNullOrEmpty(spec.UndamagedTransformName) ? null : FindNamed(root, spec.UndamagedTransformName);
            var broken = root is null ? null : FindNamed(root, spec.DamagedTransformName);
            if (intact is null || !HasMesh(intact))
                problems.Add($"{part.Name}: intact object '{spec.UndamagedTransformName}' missing or without a mesh");
            if (broken is null || !HasMesh(broken))
                problems.Add($"{part.Name}: broken object '{spec.DamagedTransformName}' missing or without a mesh");
            if (intact is not null && broken is not null && (Contains(intact, broken) || Contains(broken, intact)))
                problems.Add($"{part.Name}: '{spec.UndamagedTransformName}' and '{spec.DamagedTransformName}' nest, so hiding one hides the other");
            pairs.Add($"{part.Name}: intact '{spec.UndamagedTransformName}' broken '{spec.DamagedTransformName}' broken-active={broken?.IsActive}");
        }
        foreach (var line in pairs)
            _out.WriteLine(line);
        _out.WriteLine($"wheel parts {wheels}, with a broken object {pairs.Count}");
        Assert.Equal(14, wheels);
        Assert.Equal(5, pairs.Count);
        Assert.Empty(problems);

        // The TR-2L's broken wheel object is the damaged transform.
        var medium = catalogue.Parts.Single(p => string.Equals(p.Name, "wheelMed", StringComparison.Ordinal));
        Assert.True(WheelPartData.TryParseWheel(medium, out var mediumSpec));
        Assert.Equal("bustedwheel", mediumSpec.DamagedTransformName);
        Assert.Equal("wheel", mediumSpec.UndamagedTransformName);
    }
}
