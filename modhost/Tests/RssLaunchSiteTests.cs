// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Linq;
using Periapsis.Data.Scene;
using Periapsis.ModHost.Native.Bodies;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 (slice H): the realism set's space centre is the launch pad. The planet pack's <c>SpaceCenter</c> (Cape Canaveral, 28.608389 N,
/// -80.604333 E on the real Earth) is the place the sim puts the pad, not the install's stock pad; the pad stands on the set's terrain.
/// </summary>
[Trait("Tier", "Install")]
[Collection("NativeWorld")]
public sealed class RssLaunchSiteTests
{
    private const double CapeLatitudeDegrees = 28.608389;
    private const double CapeLongitudeDegrees = -80.604333;

    private static BodyRecord Home() =>
        RssBodySystemTests.Catalogue().Bodies.Values.Single(b => b.Name == "Kerbin");

    /// <summary>The set's elevation sampler (its planet pack's height maps, read through the installed body sources).</summary>
    private static BodyElevationSampler Sampler(System.Collections.Generic.List<string>? log = null)
    {
        NativeBodySources.Install();
        var root = RssCorpus.Root() ?? throw new InvalidOperationException("no realism corpus (" + RssCorpus.Variable + ")");
        var catalogue = BodyElevationCatalog.Load(root, log is null ? null : log.Add, log is null ? null : log.Add);
        return catalogue?.Sampler ?? throw new InvalidOperationException("no elevation catalogue for the realism set");
    }

    /// <summary>The pad is at the set's space centre: its place is the config's to within 0.01 degree of arc, the pad's direction is the config's.</summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_pad_stands_at_the_sets_space_centre_within_a_hundredth_of_a_degree()
    {
        var home = Home();
        var (lat, lon) = DemoFreePlaySession.PadGeodetic(home);
        Assert.True(Math.Abs(lat - CapeLatitudeDegrees) < 0.01, $"pad latitude {lat}");
        Assert.True(Math.Abs(lon - CapeLongitudeDegrees) < 0.01, $"pad longitude {lon}");

        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(home, Sampler());
        var configured = BodyFixedFrame.ToCartesian(CapeLatitudeDegrees * Math.PI / 180.0, CapeLongitudeDegrees * Math.PI / 180.0, 1.0);
        var angle = Math.Acos(Math.Clamp(Vec3.Dot(pad.Normalized, configured), -1.0, 1.0));
        Assert.True(angle < 0.01 * Math.PI / 180.0, $"pad is {angle * 180.0 / Math.PI:G6} degrees from the configured place");
    }

    /// <summary>
    /// The pad stands on the set's ground: the ground under it is the set's own height map (the pad under 50 m above sea level, as the Cape is), and the
    /// pad's deck is the install's height above it (within 1 m). No site flatten is registered here: this is the natural ground (plan 2341 raises the site).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_pad_is_on_the_sets_terrain_at_the_height_above_it_the_install_gives()
    {
        var home = Home();
        var log = new System.Collections.Generic.List<string>();
        var sampler = Sampler(log);
        Assert.True(sampler.HasTerrain(home.Id), "the set's home body has no terrain");
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(home, sampler);
        var (latitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(pad.Normalized);
        var ground = SurfaceQuery.GroundRadius(home, sampler, latitude, elevationLongitude);
        var altitude = pad.Magnitude - ground;
        Assert.True(Math.Abs(altitude - DemoFreePlaySession.StockPadHeightAbovePlateauMetres) < 1.0, $"pad {altitude:F3} m above the ground");
        // The ground is the set's own height map: the Cape is a few metres above sea level. The stock home map put the pad about 1,000 m up (slice D).
        var seaLevel = pad.Magnitude - home.EquatorialRadius!.Value;
        Assert.True(seaLevel > 0.0 && seaLevel < 50.0, $"pad {seaLevel:F1} m above sea level, the Cape is a few metres; " +
            string.Join(" / ", log.Where(l => l.Contains("planet pack surfaces", StringComparison.OrdinalIgnoreCase))));
        Assert.False(sampler.UsesStoredMaps(home.Id), "the home body's ground is still the stock map");
    }

    /// <summary>
    /// Plan 2341: with the space-centre flatten the session registers (the set's <c>repositionRadiusOffset = 53</c> and decal radius 10 km), the site
    /// stands on raised ground: the pad 53 m plus the deck's 4.85 m above the datum (within 1 m), and the drawn ground under the pad is above the sea,
    /// so the craft reads landed, not splashed (the splashed test is drawn ground at least <c>DeepWaterMetres</c> under the sea plane).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_site_stands_on_raised_ground_at_the_sets_offset_and_the_pad_is_not_over_water()
    {
        var home = Home();
        Assert.Equal(53.0, home.SpaceCentreGroundMetres ?? double.NaN, 6);
        Assert.Equal(10000.0, home.SpaceCentreSiteRadiusMetres ?? double.NaN, 6);
        var radius = home.EquatorialRadius!.Value;
        var sampler = Sampler();
        sampler.AddSiteFlatten(DemoFreePlaySession.CreateSpaceCentreSiteFlatten(home.Id, radius, DemoFreePlaySession.PadGeodetic(home),
            home.SpaceCentreGroundMetres, home.SpaceCentreSiteRadiusMetres));
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(home, sampler);
        var seaLevel = pad.Magnitude - radius;
        var expected = 53.0 + DemoFreePlaySession.StockPadHeightAbovePlateauMetres;
        Assert.True(Math.Abs(seaLevel - expected) < 1.0, $"pad {seaLevel:F2} m above sea level, expected {expected:F2}");
        var (latitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(pad.Normalized);
        var drawn = SurfaceQuery.DrawnGroundRadius(home, sampler, latitude, elevationLongitude) - radius;
        Assert.True(drawn > 40.0, $"drawn ground under the pad {drawn:F2} m above the sea; the craft would read splashed");
    }

    /// <summary>
    /// The runway turns with the pad: its threshold lies from the pad as far as the install's runway lies from the stock pad (about 19 km on the stock
    /// body), to 1 %, so the site is one piece about the body's centre.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_runway_keeps_its_distance_from_the_pad_as_the_site_turns()
    {
        var home = Home();
        var sampler = Sampler();
        var radius = home.EquatorialRadius!.Value;
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(home, sampler);
        var runway = DemoFreePlaySession.ResolveRunwayBodyFixedPosition(home, sampler);
        var arc = Math.Acos(Math.Clamp(Vec3.Dot(pad.Normalized, runway.Normalized), -1.0, 1.0)) * radius;

        var stockPad = BodyFixedFrame.ToCartesian(DemoFreePlaySession.StockPadLatitudeDegrees * Math.PI / 180.0, DemoFreePlaySession.StockPadLongitudeDegrees * Math.PI / 180.0, 1.0);
        var stockRunway = BodyFixedFrame.ToCartesian(DemoFreePlaySession.StockRunwayLatitudeDegrees * Math.PI / 180.0, DemoFreePlaySession.StockRunwayLongitudeDegrees * Math.PI / 180.0, 1.0);
        var stockArc = Math.Acos(Math.Clamp(Vec3.Dot(stockPad, stockRunway), -1.0, 1.0)) * radius;
        Assert.True(Math.Abs(arc / stockArc - 1.0) < 0.01, $"runway {arc:F0} m from the pad, the stock site has {stockArc:F0} m");
    }

    /// <summary>
    /// Plan 2332 (slice O): the set's Earth template removes the island airfield, the pyramids, the UFO, the monoliths and every geodetic object (the
    /// mobile pads) with its <c>PQSCity2</c>. The filtered records on the home body keep the space centre (<c>KSC</c>) and <c>KSC2</c>, and none of the
    /// removed names. Prints the kept and removed names with their counts against the unfiltered total.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_home_body_drops_the_surface_objects_its_template_removes()
    {
        var home = Home();
        Assert.Contains("PQSCity[IslandAirfield]", home.RemovedSurfaceObjects!);
        Assert.Contains("PQSCity2", home.RemovedSurfaceObjects!);
        var root = RssCorpus.Root() ?? throw new InvalidOperationException("no realism corpus (" + RssCorpus.Variable + ")");
        var all = SurfaceObjectCatalogue.ReadInstall(root) ?? throw new InvalidOperationException("no surface objects in the realism copy");
        var kept = SurfaceObjectRemovals.Apply(all, RssBodySystemTests.Catalogue().Bodies.Values);
        var onHomeAll = all.Where(r => r.BodyId == home.Id).ToList();
        var onHomeKept = kept.Where(r => r.BodyId == home.Id).ToList();
        var removedNames = onHomeAll.Where(r => !onHomeKept.Contains(r)).Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var keptNames = onHomeKept.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Console.WriteLine($"home body {home.Id}: {onHomeAll.Count} surface objects in the install, {onHomeKept.Count} kept, {removedNames.Count} removed");
        Console.WriteLine("kept: " + string.Join(", ", keptNames));
        Console.WriteLine("removed: " + string.Join(", ", removedNames));
        Assert.Equal(onHomeAll.Count, onHomeKept.Count + removedNames.Count);
        foreach (var name in new[] { "IslandAirfield", "Pyramids", "UFO", "Monolith00", "Monolith01", "Monolith02", "Monolith03" })
            Assert.DoesNotContain(onHomeKept, r => r.Name == name);
        Assert.DoesNotContain(onHomeKept, r => !r.IsStaticObject);
        Assert.Contains(onHomeKept, r => r.Name == "KSC");
        Assert.Contains(onHomeKept, r => r.Name == "KSC2");
    }
}
