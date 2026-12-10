// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the static object placement and named location readers (docs/17 §2.3, §3.1).
/// </summary>
[Trait("Tier", "Install")]
public class FacilityPlacementTests
{
    [InstallFact]
    public void StaticObjectPlacement_Found_with_direction_vectors()
    {
        // 0C1973EC instances: 45 corpus-wide (docs/17 §3.1). In sharedassets9 we find a subset.
        // Direction vectors found at offset −256 from object end (docs/17 §3.1).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);
        var placements = SceneStaticObjectPlacement.ReadAll(sf);

        Assert.True(placements.Count > 0, "expected at least some 0C1973EC instances");

        int withVector = placements.Count(p => p.DirectionVector.HasValue);
        Assert.True(withVector > 0, "expected at least some placements with direction vectors");
    }

    [InstallFact]
    public void NamedLocation_Found_with_display_names()
    {
        // 6A102EB8 instances: 8 corpus-wide, 7 on the home body (docs/17 §2.3).
        // Named locations carry display name strings (docs/17 §2.3).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);
        var locations = SceneNamedLocation.ReadAll(sf);

        Assert.True(locations.Count > 0, "expected at least some 6A102EB8 instances");

        int withNames = locations.Count(l => l.DisplayName.Length > 0);
        Assert.True(withNames > 0, "expected at least some locations with display names");
    }
}
