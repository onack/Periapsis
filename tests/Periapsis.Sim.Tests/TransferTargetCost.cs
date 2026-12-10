// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

public class TransferTargetCost(ITestOutputHelper output)
{
    [Fact]
    public void The_per_frame_reads_with_a_moon_target_and_a_planned_node_are_cache_hits()
    {
        var s = TestCraftHelper.CreateSession(bodyId: 20, altitudeAboveSurface: 200_000, bodiesConfigText: Bodies, spawnOnPad: false);
        Assert.Null(s.SetTargetBody(31));
        Assert.True(s.TryPlanHohmannTo(31, out var why, out _, out _), why);
        // The per-frame reads of the Transfer panel and the map are cache hits (plan 1190): a second read hands back the object the first one made
        // (plan 2218: the count of work, where a time bound stood).
        Assert.Equal(s.GetEligibleHohmannTargets(), s.GetEligibleHohmannTargets());
        Assert.Same(s.MapTargetApproaches, s.MapTargetApproaches);
        Assert.Same(s.TargetApproaches, s.TargetApproaches);
        output.WriteLine($"status {s.GetTransferTargetStatus()}, suggested {s.SuggestedTransferTarget()}");
    }

    private const string Bodies = """
        BODY
        {
            id = 10
            name = Star
            mu = 1e16
            radius = 700000
            soi = 1e14
            parent = 0
        }
        BODY
        {
            id = 20
            name = PlanetA
            mu = 1e12
            radius = 600000
            soi = 8e7
            parent = 10
            sma = 2e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        BODY
        {
            id = 31
            name = MoonBeta
            mu = 1e8
            radius = 150000
            soi = 4e6
            parent = 20
            sma = 1e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.5
            epoch = 0
        }
        """;
}
