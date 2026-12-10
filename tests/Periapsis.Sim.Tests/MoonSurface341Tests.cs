// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 341: on the moon the ground a craft rests on is the drawn surface. Before the fix the collision radius was floored at the sea-level sphere on every body, so where the
/// moon's height map is below zero the craft stood on an invisible plateau above the drawn ground.</summary>
[Trait("Tier", "Install")]
public class MoonSurface341Tests
{
    private readonly ITestOutputHelper _out;
    public MoonSurface341Tests(ITestOutputHelper o) => _out = o;

    [InstallFact]
    public void Collision_surface_equals_the_drawn_surface_on_the_moon()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root) });
        var session = result.Session;
        var sampler = session.ElevationSampler!;
        foreach (var body in session.DebugBodies().Where(b => b.ParentId == result.BodyId))
        {
            int total = 0, below = 0, differ = 0;
            double worst = 0, deepest = 0;
            for (var lat = -85; lat <= 85; lat += 5)
                for (var lon = -180; lon < 180; lon += 5)
                {
                    var la = lat * System.Math.PI / 180.0; var lo = lon * System.Math.PI / 180.0;
                    if (!sampler.TryGetRenderElevationMetres(body.Id, la, lo, out var elevation))
                        continue;
                    total++;
                    if (elevation < 0) { below++; deepest = System.Math.Min(deepest, elevation); }
                    var contact = SurfaceQuery.ContactRadius(body, sampler, la, lo);
                    var drawn = body.EquatorialRadius!.Value + elevation;
                    var gap = contact - drawn;
                    if (System.Math.Abs(gap) > 0.001) differ++;
                    worst = System.Math.Max(worst, System.Math.Abs(gap));
                }
            _out.WriteLine($"body {body.Id}: {total} points, {below} with the drawn ground below zero (deepest {deepest:F0} m), collision differs from the drawn surface at {differ}, largest gap {worst:F1} m");
            if (total == 0)
                continue;
            Assert.Equal(0, differ);
        }
    }
}
