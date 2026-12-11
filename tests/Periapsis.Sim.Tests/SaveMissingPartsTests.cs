// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2299: a save point with a vessel whose part the install does not hold is an invalid game. The save check names the parts, the cache answers
/// from the file's time and the catalogue, and Continue's pick passes over an invalid game.
/// </summary>
public class SaveMissingPartsTests
{
    private static PartCatalogue Catalogue(params string[] names) =>
        new(names.Select(n => PartCatalogue.FromText("PART\n{\n\tname = " + n + "\n\tmass = 1\n}\n").Parts.Single()).ToList());

    /// <summary>A save with one vessel that holds the named parts, in a chain (the first is the root).</summary>
    private static string SaveWith(params string[] partNames)
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var parts = new List<CraftAssemblyPart>();
        for (var i = 0; i < partNames.Length; i++)
        {
            var parent = i == 0 ? null : partNames[i - 1] + "_" + i;
            parts.Add(new CraftAssemblyPart(partNames[i] + "_" + (i + 1), partNames[i], new Pose(new Vec3(0, -2.0 * i, 0), Quat.Identity), 800.0, ParentInstanceId: parent));
        }
        world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 100, 2), 100, "Alpha"),
            partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetUniversalTime(100);
        return world.ToFlightSaveText();
    }

    private static GameFolder NewFolder()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-2299-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return new GameFolder(root);
    }

    [Fact]
    public void A_save_names_the_parts_of_its_vessels_that_the_catalogue_does_not_hold()
    {
        Assert.Equal(new[] { "goneTank" }, SaveMissingParts.NamesMissing(SaveWith("podPart", "goneTank", "podPart"), Catalogue("podPart")));
    }

    [Fact]
    public void A_save_with_every_part_installed_has_no_missing_part()
    {
        Assert.Empty(SaveMissingParts.NamesMissing(SaveWith("podPart", "enginePart"), Catalogue("podPart", "enginePart")));
    }

    [Fact]
    public void A_save_text_that_cannot_be_read_is_not_reported_as_a_missing_part()
    {
        // Loading it reports its own error; the list does not mark it for a part it cannot even read.
        Assert.Empty(SaveMissingParts.NamesMissing("VESSEL {{{ not a save", Catalogue("podPart")));
        Assert.Empty(SaveMissingParts.NamesMissing("", Catalogue("podPart")));
    }

    [Fact]
    public void The_cache_answers_from_the_file_and_reads_it_again_when_the_file_or_the_catalogue_changes()
    {
        var folder = NewFolder();
        var slug = folder.CreateGame("Cached");
        folder.WriteSavePoint(slug, GameFolder.PersistentName, SaveWith("podPart", "goneTank"), new GameSave(100.0, 0, "Flight"));
        var path = Path.Combine(folder.GameDirectoryPath(slug), GameFolder.PersistentName + ".sfs");
        var cache = new SaveMissingPartsCache();
        var known = Catalogue("podPart");

        var first = cache.MissingPartsOf(path, known);
        Assert.Equal(new[] { "goneTank" }, first);
        Assert.Same(first, cache.MissingPartsOf(path, known));
        Assert.Equal(1, cache.Count);

        // The file is written again with every part installed (the same save after a mod came back): the answer follows the file.
        File.WriteAllText(path, SaveWith("podPart", "goneTank"));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        var installed = Catalogue("podPart", "goneTank");
        Assert.Empty(cache.MissingPartsOf(path, installed));

        // The same file against a catalogue that lacks the part: that catalogue is read, not the old answer.
        Assert.Equal(new[] { "goneTank" }, cache.MissingPartsOf(path, known));

        // A file that does not exist has no missing part and leaves no entry behind.
        Assert.Empty(cache.MissingPartsOf(path + ".gone", known));
    }

    [Fact]
    public void A_known_answer_is_read_without_the_text_and_an_unknown_one_is_not_guessed()
    {
        // Plan 2299. The list draws without parsing: TryKnown answers only from a check already made, and never reads the text.
        var folder = NewFolder();
        var slug = folder.CreateGame("Known");
        folder.WriteSavePoint(slug, GameFolder.PersistentName, SaveWith("goneTank"), new GameSave(100.0, 0, "Flight"));
        var path = Path.Combine(folder.GameDirectoryPath(slug), GameFolder.PersistentName + ".sfs");
        var cache = new SaveMissingPartsCache();
        var known = Catalogue("podPart");

        Assert.False(cache.TryKnown(path, known, out _));
        Assert.Equal(new[] { "goneTank" }, cache.MissingPartsOf(path, known));
        Assert.True(cache.TryKnown(path, known, out var answer));
        Assert.Equal(new[] { "goneTank" }, answer);
        Assert.False(cache.TryKnown(path, Catalogue("podPart", "goneTank"), out _));
        Assert.True(cache.TryKnown(path + ".gone", known, out var none));
        Assert.Empty(none);
    }

    [Fact]
    public void Continue_passes_over_an_invalid_game_and_takes_the_next_valid_persistent_save()
    {
        // Plan 2299. The most recently played game's persistent save holds a part that is not installed; Continue takes the older game's.
        var folder = NewFolder();
        var valid = folder.CreateGame("Valid game");
        folder.WriteSavePoint(valid, GameFolder.PersistentName, SaveWith("podPart"), new GameSave(100.0, 0, "Flight"));
        Thread.Sleep(50);
        var broken = folder.CreateGame("Broken game");
        folder.WriteSavePoint(broken, GameFolder.PersistentName, SaveWith("podPart", "goneTank"), new GameSave(200.0, 0, "Flight"));
        Thread.Sleep(50);
        folder.TouchLastPlayed(broken);
        var cache = new SaveMissingPartsCache();
        var known = Catalogue("podPart");

        Assert.Equal(broken, folder.FindResumePoint()!.Value.Game.Slug);
        var resume = folder.FindResumePoint((game, point) => cache.MissingPartsOf(point.SfsPath, known).Count == 0);
        Assert.NotNull(resume);
        Assert.Equal(valid, resume!.Value.Game.Slug);
        Assert.Equal(GameFolder.PersistentName, resume.Value.Point.Name);

        // Only invalid saves: Continue has nothing to pick.
        var onlyBroken = NewFolder();
        var slug = onlyBroken.CreateGame("Only broken");
        onlyBroken.WriteSavePoint(slug, GameFolder.PersistentName, SaveWith("goneTank"), new GameSave(100.0, 0, "Flight"));
        Assert.Null(onlyBroken.FindResumePoint((game, point) => cache.MissingPartsOf(point.SfsPath, known).Count == 0));
    }
}
