// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1487: the head builds its heat and ablator maps from <see cref="DemoFreePlaySession.ThermalReadouts"/> only when
/// <see cref="DemoFreePlaySession.ThermalReadoutsVersion"/> changed, so the version has to move whenever the readouts do and stand still when they do not.
/// </summary>
public class ThermalReadoutsVersionTests
{
    [Fact]
    public void Version_StandsStill_WhileNothingStepsTheSession_and_MovesWithEveryStepThatWritesTheReadouts_AndTheMapRebuiltOnIt_EqualsAFreshOne()
    {
        var session = AblationTests.CreateSession();
        session.Step(0.05);
        var startVersion = session.ThermalReadoutsVersion;
        var readouts = session.ThermalReadouts;

        Assert.Equal(startVersion, session.ThermalReadoutsVersion);
        Assert.Same(readouts, session.ThermalReadouts);

        Assert.True(session.SetPartTemperature("test.shield_2", 2500));

        var cachedVersion = session.ThermalReadoutsVersion;
        var cached = session.ThermalReadouts.ToDictionary(r => r.InstanceId, r => r.Ratio);
        var moved = 0;
        for (var i = 0; i < 20; i++)
        {
            session.Step(0.05);
            var version = session.ThermalReadoutsVersion;
            if (version != cachedVersion)
            {
                moved++;
                cached = session.ThermalReadouts.ToDictionary(r => r.InstanceId, r => r.Ratio);
                cachedVersion = version;
            }
            // The cache, rebuilt only on a new version, must equal a rebuild from the readouts as they are now.
            var fresh = session.ThermalReadouts.ToDictionary(r => r.InstanceId, r => r.Ratio);
            Assert.Equal(fresh.Count, cached.Count);
            foreach (var (id, ratio) in fresh)
                Assert.True(System.Math.Abs(ratio - cached[id]) < 1e-12, $"{id}: cached {cached[id]} fresh {ratio} at step {i}");
        }

        Assert.True(moved > 0, "the version never moved while the heated part cooled");
    }
}
