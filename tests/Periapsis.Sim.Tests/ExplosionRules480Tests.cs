// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 480: the size of an explosion and how a frame's destructions are merged and capped.</summary>
public class ExplosionRules480Tests
{
    [Fact]
    public void Scale_GrowsWithMassAndWithFuel_AndIsBounded()
    {
        var small = ExplosionRules.Scale(40.0, 0.0, 0.5);
        var heavy = ExplosionRules.Scale(8_000.0, 0.0, 0.5);
        var heavyWithFuel = ExplosionRules.Scale(8_000.0, 4_000.0, 0.5);
        Assert.True(small < heavy);
        Assert.True(heavy < heavyWithFuel);
        Assert.InRange(small, ExplosionRules.MinScale, ExplosionRules.MaxScale);
        Assert.Equal(ExplosionRules.MaxScale, ExplosionRules.Scale(1e9, 1e9, 100.0), 9);
        Assert.Equal(ExplosionRules.MinScale, ExplosionRules.Scale(0.0, 0.0, 0.0), 9);
        // A size floor: a big light part is not smaller than a small one would be at its size.
        Assert.True(ExplosionRules.Scale(10.0, 0.0, 12.0) > ExplosionRules.Scale(10.0, 0.0, 1.0));
    }

    [Fact]
    public void Boom_IsDeeperAndLouderWhenBigger_AndTheClipFollowsTheScale()
    {
        Assert.True(ExplosionRules.BoomVolume(3.0) > ExplosionRules.BoomVolume(0.5));
        Assert.True(ExplosionRules.BoomPitch(3.0) < ExplosionRules.BoomPitch(0.5));
        Assert.Equal("Squad/Sounds/sound_explosion_large", ExplosionRules.BoomClip(ExplosionRules.LargeBoomScale, 0));
        Assert.Equal("Squad/Sounds/sound_explosion_debris1", ExplosionRules.BoomClip(0.5, 0));
        Assert.Equal("Squad/Sounds/sound_explosion_debris2", ExplosionRules.BoomClip(0.5, 1));
    }

    private static DestructionEvent At(double x, double mass, int body = 5, bool primary = false) =>
        new(body, new Vec3(x, 0, 600_000), mass, mass * 0.5, 2.0, primary);

    [Fact]
    public void Merge_JoinsNearbyDestructionsIntoOne_KeepingTheTotalMassAndAMassWeightedPlace()
    {
        var merged = ExplosionRules.Merge(new[] { At(0, 300), At(10, 100), At(20, 100) });
        var one = Assert.Single(merged);
        Assert.Equal(500.0, one.MassKg, 6);
        Assert.Equal(250.0, one.FuelKg, 6);
        Assert.InRange(one.BodyFixedPosition.X, 0.0, 10.0);

        // Far apart, and on another body, destructions stay separate.
        var apart = ExplosionRules.Merge(new[] { At(0, 100), At(5_000, 100), At(0, 100, body: 6) });
        Assert.Equal(3, apart.Count);
    }

    [Fact]
    public void Merge_CapsAFramesEffects_WithoutLosingMass()
    {
        var many = new List<DestructionEvent>();
        for (var i = 0; i < 40; i++)
            many.Add(At(i * 500.0, 100));
        var merged = ExplosionRules.Merge(many);
        Assert.Equal(ExplosionRules.MaxEffectsPerFrame, merged.Count);
        var total = 0.0;
        foreach (var e in merged)
            total += e.MassKg;
        Assert.Equal(4_000.0, total, 6);
    }

    [Fact]
    public void Merge_IsPrimaryOnlyWhenEveryPartOfTheGroupIs()
    {
        var both = ExplosionRules.Merge(new[] { At(0, 100, primary: true), At(5, 100, primary: true) });
        Assert.True(Assert.Single(both).Primary);
        var mixed = ExplosionRules.Merge(new[] { At(0, 100, primary: true), At(5, 100) });
        Assert.False(Assert.Single(mixed).Primary);
    }
}
