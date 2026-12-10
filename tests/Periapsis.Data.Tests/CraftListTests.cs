// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Craft;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 273: which craft the picker lists and in what order, with every expectation written out by hand.</summary>
public sealed class CraftListTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "PeriapsisTests", "CraftList_" + Guid.NewGuid());

    [Fact]
    public void ThumbnailPath_FollowsTheInstallsLayout_ShipsThumbsBuildingName()
    {
        var path = Path.Combine(_root, "Ships", "VAB", "Agena 1.craft");
        var expected = Path.Combine(_root, "Ships", "@thumbs", "VAB", "Agena 1.png");
        Assert.Equal(Path.GetFullPath(expected), CraftThumbnails.PathFor(path));
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, "Ships", "@thumbs", "SPH", "Dyna.wing.png")), CraftThumbnails.PathFor(Path.Combine(_root, "Ships", "SPH", "Dyna.wing.craft")));
        Assert.Null(CraftThumbnails.PathFor(""));

        var entry = new CraftListEntry("Agena 1", path, CraftSource.Game, CraftFacility.Vab, DateTime.UtcNow);
        Assert.Equal(CraftThumbnails.PathFor(path), entry.ThumbnailPath);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Put(string relative, DateTime writtenUtc)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "ship = x");
        File.SetLastWriteTimeUtc(path, writtenUtc);
        return path;
    }

    private static DateTime Day(int d) => new(2026, 10, d, 12, 0, 0, DateTimeKind.Utc);

    private CraftFolders Folders() => CraftFolders.FromRoots(Path.Combine(_root, "game"), Path.Combine(_root, "install"));

    [Fact]
    public void GameFirstNewestFirst_ThenInstallByName_VabBeforeSph()
    {
        Put("game/Ships/VAB/Old Rocket.craft", Day(1));
        Put("game/Ships/VAB/New Rocket.craft", Day(9));
        Put("game/Ships/SPH/Plane.craft", Day(5));
        Put("install/Ships/VAB/Zeta.craft", Day(2));
        Put("install/Ships/VAB/Alpha.craft", Day(3));
        Put("install/Ships/SPH/Beta Plane.craft", Day(4));

        var names = CraftList.Compose(Folders()).Select(e => e.Name).ToArray();

        Assert.Equal(new[] { "New Rocket", "Old Rocket", "Plane", "Alpha", "Zeta", "Beta Plane" }, names);
    }

    [Fact]
    public void EntriesCarrySourceFacilityAndPath()
    {
        var gamePath = Put("game/Ships/SPH/Glider.craft", Day(4));
        var installPath = Put("install/Ships/VAB/Kerbal X.craft", Day(1));

        var list = CraftList.Compose(Folders());

        var glider = Assert.Single(list, e => e.Name == "Glider");
        Assert.Equal(CraftSource.Game, glider.Source);
        Assert.Equal(CraftFacility.Sph, glider.Facility);
        Assert.Equal(gamePath, glider.Path);
        var rocket = Assert.Single(list, e => e.Name == "Kerbal X");
        Assert.Equal(CraftSource.Install, rocket.Source);
        Assert.Equal(CraftFacility.Vab, rocket.Facility);
        Assert.Equal(installPath, rocket.Path);
    }

    [Fact]
    public void SameNameInSameBuilding_ShownOnce_GameCopyWins_and_SameNameInTheOtherBuilding_IsNotADuplicate()
    {
        var game = Put("game/Ships/VAB/Kerbal X.craft", Day(8));
        Put("install/Ships/VAB/Kerbal X.craft", Day(1));
        Put("install/Ships/VAB/Other.craft", Day(1));

        var list = CraftList.Compose(Folders());

        Assert.Equal(new[] { "Kerbal X", "Other" }, list.Select(e => e.Name).ToArray());
        Assert.Equal(game, list[0].Path);
        Assert.Equal(CraftSource.Game, list[0].Source);

        // A same-named craft in the other building is a separate entry, not a duplicate.
        Put("game/Ships/VAB/Twin.craft", Day(2));
        Put("game/Ships/SPH/Twin.craft", Day(3));
        var withTwins = CraftList.Compose(Folders());
        Assert.Equal(4, withTwins.Count);
        Assert.Equal(CraftFacility.Vab, withTwins.First(e => e.Name == "Twin" && e.Facility == CraftFacility.Vab).Facility);
        Assert.Equal(CraftFacility.Sph, withTwins.First(e => e.Name == "Twin" && e.Facility == CraftFacility.Sph).Facility);
    }

    [Fact]
    public void OnlyCraftFilesCount_AndMissingFoldersAreEmpty()
    {
        Put("game/Ships/VAB/Real.craft", Day(1));
        Put("game/Ships/VAB/notes.txt", Day(2));
        Put("game/Ships/VAB/launch.craft.bak", Day(3));

        var list = CraftList.Compose(Folders());

        Assert.Equal(new[] { "Real" }, list.Select(e => e.Name).ToArray());
        Assert.Empty(CraftList.Compose(new CraftFolders(null, null, null, Path.Combine(_root, "nowhere"))));
    }

    [Fact]
    public void EqualTimestamps_AreOrderedByName()
    {
        Put("game/Ships/VAB/B.craft", Day(4));
        Put("game/Ships/VAB/a.craft", Day(4));

        var names = CraftList.Compose(Folders()).Select(e => e.Name).ToArray();

        Assert.Equal(new[] { "a", "B" }, names);
    }

    [Fact]
    public void ForFacility_KeepsListOrder()
    {
        Put("game/Ships/VAB/Rocket.craft", Day(3));
        Put("game/Ships/SPH/Plane.craft", Day(4));
        Put("install/Ships/SPH/Stock Plane.craft", Day(1));
        var list = CraftList.Compose(Folders());

        Assert.Equal(new[] { "Plane", "Stock Plane" }, CraftList.ForFacility(list, CraftFacility.Sph).Select(e => e.Name).ToArray());
        Assert.Equal(new[] { "Rocket" }, CraftList.ForFacility(list, CraftFacility.Vab).Select(e => e.Name).ToArray());
    }
}
