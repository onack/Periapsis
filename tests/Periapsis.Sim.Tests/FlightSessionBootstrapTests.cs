// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Scene;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for <see cref="FlightSessionBootstrap"/>. They need the reference install (Kerbal X and the stock GameData) and
/// return early without one, the same convention as the other install-backed tests. Expected values are independent of
/// the bootstrap: the part count is counted from the craft file's text, the home body id and Kerbin's radius are stock
/// constants, and the runway and pad positions are the measured constants in <see cref="DemoFreePlaySession"/>.
/// </summary>
[Trait("Tier", "Install")]
public class FlightSessionBootstrapTests
{
    /// <summary>Kerbin's equatorial radius in stock content, metres.</summary>
    private const double KerbinRadiusMetres = 600_000;

    /// <summary>The home body id in stock content.</summary>
    private const int KerbinBodyId = 5;

    private static (string Root, string Craft, int PartLines)? KerbalX()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        if (!File.Exists(craft)) return null;
        // Counted from the file text, not from the parser under test.
        var partLines = File.ReadLines(craft).Count(line => line.Trim() == "PART");
        return (root, craft, partLines);
    }

    /// <summary>
    /// One elevation catalogue for the whole class: parsing sharedassets9.assets is the expensive step, and the sampler's
    /// KSC flatten is registered once, which every test then shares. Null when the install has no elevation data.
    /// </summary>
    private static readonly Lazy<BodyElevationCatalog?> SharedElevation =
        new(() => BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    private static FlightSessionBootstrapResult Build(string root, Action<FlightSessionRequest> configure)
    {
        var request = new FlightSessionRequest { InstallRoot = root, ElevationCatalog = SharedElevation.Value };
        configure(request);
        return FlightSessionBootstrap.Create(request);
    }

    private static double DegreesOf(double radians) => radians * 180.0 / System.Math.PI;

    [InstallFact]
    public void Pad_launch_spawns_the_craft_on_the_home_body_pad()
    {
        var corpus = KerbalX();
        if (corpus is not { } c) return;

        var result = Build(c.Root, r =>
        {
            r.CraftPath = c.Craft;
            r.BodyId = KerbinBodyId;
            r.SpawnOnPad = true;
        });

        Assert.Equal(KerbinBodyId, result.BodyId);
        Assert.False(result.LaunchedFromRunway);
        Assert.True(result.Session.SpawnedOnPad);
        Assert.Equal(c.Craft, result.ResolvedCraftPath);
        Assert.Single(result.Session.World.Vessels);
        Assert.Equal(c.PartLines, result.Session.World.Vessels[0].AssemblyParts!.Count);
        Assert.NotNull(result.PartCatalogue);

        // The pad sits on Kerbin's surface: radius within a few kilometres of the equatorial radius (terrain and the
        // deck height are small against 600 km).
        var (_, _, padRadius) = BodyFixedFrame.ToSpherical(result.Session.PadBodyFixedPosition);
        Assert.InRange(padRadius, KerbinRadiusMetres - 1_000, KerbinRadiusMetres + 5_000);
    }

    [InstallFact]
    public void Runway_launch_spawns_at_the_measured_runway_threshold()
    {
        var corpus = KerbalX();
        if (corpus is not { } c) return;

        var result = Build(c.Root, r =>
        {
            r.CraftPath = c.Craft;
            r.BodyId = KerbinBodyId;
            r.RequestRunway = true;
        });

        Assert.True(result.LaunchedFromRunway);
        Assert.True(result.Session.SpawnedOnPad);
        Assert.Equal(c.PartLines, result.Session.World.Vessels[0].AssemblyParts!.Count);

        var (lat, lon, _) = BodyFixedFrame.ToSpherical(result.RunwaySpawnBodyFixed!.Value);
        Assert.InRange(DegreesOf(lat), DemoFreePlaySession.StockRunwayLatitudeDegrees - 1e-4, DemoFreePlaySession.StockRunwayLatitudeDegrees + 1e-4);
        Assert.InRange(DegreesOf(lon), DemoFreePlaySession.StockRunwayLongitudeDegrees - 1e-4, DemoFreePlaySession.StockRunwayLongitudeDegrees + 1e-4);

        // The runway is a separate place from the pad, not the pad with a different name.
        var pad = result.Session.PadBodyFixedPosition;
        Assert.True((result.RunwaySpawnBodyFixed!.Value - pad).Magnitude > 1_000,
            "runway spawn should be well away from the pad");
    }

    [InstallFact]
    public void Orbital_spawn_places_the_craft_in_a_circle_at_the_requested_altitude()
    {
        var corpus = KerbalX();
        if (corpus is not { } c) return;

        const double altitude = 100_000;
        var result = Build(c.Root, r =>
        {
            r.CraftPath = c.Craft;
            r.BodyId = KerbinBodyId;
            r.AltitudeMetres = altitude;
            r.SpawnOnPad = false;
        });

        Assert.False(result.Session.SpawnedOnPad);
        Assert.False(result.LaunchedFromRunway);
        Assert.Single(result.Session.World.Vessels);

        // Circular orbit: semi-major axis is the orbit radius, equatorial radius plus the requested altitude.
        var sma = result.Session.World.Vessels[0].Vessel.Elements.SemiMajorAxis;
        Assert.InRange(sma, KerbinRadiusMetres + altitude - 1_000, KerbinRadiusMetres + altitude + 1_000);
    }

    [InstallFact]
    public void Space_centre_entry_ignores_the_craft_and_spawns_no_vessel()
    {
        var corpus = KerbalX();
        if (corpus is not { } c) return;

        var result = Build(c.Root, r =>
        {
            r.CraftPath = c.Craft;
            r.SpaceCentre = true;
            r.BodyId = KerbinBodyId;
        });

        Assert.Null(result.ResolvedCraftPath);
        Assert.Empty(result.Session.World.Vessels);
    }

    [InstallFact]
    public void A_craft_path_that_does_not_exist_resolves_to_null()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var result = Build(root, r =>
        {
            r.CraftPath = Path.Combine("Ships", "VAB", "No Such Craft.craft");
            r.BodyId = KerbinBodyId;
            r.SpawnOnPad = true;
        });

        Assert.Null(result.ResolvedCraftPath);

        // The legacy demo body id is remapped to the home body.
        var legacy = Build(root, r =>
        {
            r.BodyId = FlightSessionBootstrap.LegacyDemoBodyId;
            r.SpawnOnPad = true;
        });
        Assert.Equal(KerbinBodyId, legacy.BodyId);
        Assert.Equal(KerbinBodyId, FlightSessionBootstrap.HomeBodyId);
    }
}
