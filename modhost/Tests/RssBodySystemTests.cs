// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Mods;
using Periapsis.Data.Patch.Dialect;
using Periapsis.ModHost.Native.Bodies;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 (slice A): the realism set's planet system node after the patches run in the original's file order (<see cref="ConfigDatabase"/>, the mods'
/// own mod-list names as the head builds it). Before slice A the settings file's <c>!Body,* {}</c> ran after the per-body files and left no body.
/// </summary>
[Trait("Tier", "Install")]
public sealed class RssBodySystemTests
{
    /// <summary>The patched database of the realism corpus with the realism mod set.</summary>
    private static ConfigDatabase Patched()
    {
        var gameData = Path.Combine(RssCorpus.Root()!, "GameData");
        var savedSource = ModListAdditions.Source;
        ModListAdditions.Source = NativeModListNames.Names;
        try
        {
            return ConfigDatabase.Build(gameData, mods: new ModSet(RssCorpus.ModFolders()));
        }
        finally
        {
            ModListAdditions.Source = savedSource;
        }
    }

    /// <summary>
    /// The system node holds 33 direct <c>Body</c> children: the original's cache holds 33 at that depth (the other two <c>Body</c> nodes of the cache are
    /// asteroid spawn <c>Locations</c>, not planets). Kerbin is the home body, named Kerbin in the file and renamed to Earth for the player (<c>cbNameLater</c>).
    /// </summary>
    [RssCorpusFact]
    public void The_patched_system_node_holds_the_33_system_bodies_with_kerbin_renamed_to_earth()
    {
        var db = Patched();
        var system = db.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).FirstOrDefault();
        Assert.NotNull(system);
        var bodies = system!.Nodes.Where(n => n.Name == "Body").ToList();
        Assert.True(bodies.Count == 33, $"{bodies.Count} bodies: {string.Join(",", bodies.Select(b => b.GetValues("name").FirstOrDefault()))}");
        var kerbin = Assert.Single(bodies, b => b.GetValues("name").FirstOrDefault() == "Kerbin");
        Assert.Equal("Earth", kerbin.GetValues("cbNameLater").Single());
    }
}
