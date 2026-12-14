// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2332 (slice O): the surface objects a planet pack's template removes (<c>removePQSMods</c>) are not records of the body: not drawn, levelled,
/// anomalies or launch sites. Token forms and the launch list are checked here; the install's realism set is checked in the Modhost tests.
/// </summary>
public class SurfaceObjectRemovalsTests
{
    private static SurfaceObjectRecord Rec(string name, int body, bool isStatic) => new()
    {
        Name = name,
        BodyName = "B" + body,
        BodyId = body,
        IsStaticObject = isStatic,
        Placement = isStatic ? SurfaceObjectPlacement.DirectionVector : SurfaceObjectPlacement.Geodetic,
        DirectionVector = isStatic ? (1f, 0f, 0f) : null,
        IsActive = true,
    };

    /// <summary>Body 1 removes the static island and every geodetic record; body 2 removes nothing.</summary>
    private static readonly SurfaceObjectRecord[] Records =
    {
        Rec("IslandAirfield", 1, isStatic: true),
        Rec("KSC2", 1, isStatic: true),
        Rec("KSC", 1, isStatic: true),
        Rec("Cove_Launch_Site", 1, isStatic: false),
        Rec("IslandAirfield", 2, isStatic: true),
    };

    private static BodyRecord Body(int id, params string[] removed) => new(id, 1e14, 1e12, null, 600_000)
    {
        RemovedSurfaceObjects = removed.Length == 0 ? null : removed,
    };

    [Fact]
    public void Apply_keeps_what_the_template_does_not_remove_and_the_other_bodies_records()
    {
        var bodies = new[] { Body(1, "PQSCity[IslandAirfield]", "PQSCity2"), Body(2) };
        var kept = SurfaceObjectRemovals.Apply(Records, bodies);
        Assert.Equal(new[] { "KSC2", "KSC", "IslandAirfield" }, kept.Select(r => r.Name).ToArray());
        Assert.Equal(new[] { 1, 1, 2 }, kept.Select(r => r.BodyId).ToArray());
    }

    [Fact]
    public void Apply_with_no_removals_returns_the_same_list()
    {
        var bodies = new[] { Body(1), Body(2) };
        Assert.Same(Records, SurfaceObjectRemovals.Apply(Records, bodies));
    }

    [Fact]
    public void A_bare_PQSCity_removes_the_static_family_only_and_a_named_token_removes_one_record()
    {
        var island = Rec("IslandAirfield", 1, isStatic: true);
        var geodetic = Rec("Cove_Launch_Site", 1, isStatic: false);
        Assert.True(SurfaceObjectRemovals.IsRemoved(island, Body(1, "PQSCity")));
        Assert.False(SurfaceObjectRemovals.IsRemoved(geodetic, Body(1, "PQSCity")));
        Assert.True(SurfaceObjectRemovals.IsRemoved(geodetic, Body(1, "PQSCity2")));
        Assert.False(SurfaceObjectRemovals.IsRemoved(island, Body(1, "PQSCity2")));
        Assert.True(SurfaceObjectRemovals.IsRemoved(island, Body(1, "PQSCity[IslandAirfield]")));
        Assert.False(SurfaceObjectRemovals.IsRemoved(Rec("KSC", 1, isStatic: true), Body(1, "PQSCity[IslandAirfield]")));
        Assert.True(SurfaceObjectRemovals.IsRemoved(Rec("KSC", 1, isStatic: true), Body(1, "*")));
        Assert.False(SurfaceObjectRemovals.IsRemoved(island, null));
    }

    [Fact]
    public void BodyCatalogueConfig_reads_the_removed_surface_objects_key()
    {
        var cat = BodyCatalogueConfig.Parse("""
            BODY
            {
            	id = 1
            	mu = 1e14
            	radius = 6000000
            	soi = 1e12
            	parent = 0
            	removedSurfaceObjects = PQSCity[IslandAirfield],PQSCity2
            }
            BODY
            {
            	id = 2
            	mu = 1e12
            	radius = 500000
            	soi = 5e6
            	parent = 1
            }
            """);
        Assert.Equal(new[] { "PQSCity[IslandAirfield]", "PQSCity2" }, cat.Bodies[1].RemovedSurfaceObjects!.ToArray());
        Assert.Null(cat.Bodies[2].RemovedSurfaceObjects);
    }

    [Fact]
    public void Launch_sites_follow_the_filtered_records_on_the_home_body()
    {
        var filtered = SurfaceObjectRemovals.Apply(Records, new[] { Body(1, "PQSCity[IslandAirfield]", "PQSCity2"), Body(2) });
        Assert.Equal(new[] { SpawnSite.SecondaryPad }, SurfaceSites.LaunchSitesFor(false, filtered, 1).Select(s => s.Site).ToArray());
        Assert.Empty(SurfaceSites.LaunchSitesFor(true, filtered, 1));
        // No records known: every site is offered, as before.
        Assert.Equal(5, SurfaceSites.LaunchSitesFor(false, null, 1).Count());
    }

    /// <summary>The stock install's bodies remove nothing, so the stock records pass through unchanged (45 static, 10 geodetic, the same list).</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_bodies_remove_nothing_and_the_stock_records_are_all_kept()
    {
        if (KspCorpus.InstallRoot is not { } root)
            return;
        var dataDirectory = Periapsis.Data.Content.InstallLayout.DataDirectory(root);
        var bodies = BodyCatalogueConfig.Parse(Periapsis.Testing.InstallCache.StockBodiesText(dataDirectory)).Bodies.Values.ToList();
        Assert.All(bodies, b => Assert.Null(b.RemovedSurfaceObjects));
        var records = SurfaceObjectCatalogue.ReadInstall(root)!;
        Assert.Equal(45, records.Count(r => r.IsStaticObject));
        Assert.Equal(10, records.Count(r => !r.IsStaticObject));
        Assert.Same(records, SurfaceObjectRemovals.Apply(records, bodies));
    }
}
