// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;
using SysMath = System.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 690 (owner design): the lag, the heat ramp, the glow the project gives a part whose model has none, and the fan's spin.</summary>
public class PartGlow690Tests
{
    private readonly ITestOutputHelper _out;
    public PartGlow690Tests(ITestOutputHelper o) => _out = o;

    private static (PartCatalogue Catalogue, string GameData)? Stock()
    {
        var root = KspCorpus.InstallRoot;
        if (root == null) return null;
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        return (catalogue, gameData);
    }

    private static ModelExtract? ModelOf(PartDefinition def, string gameData)
    {
        var path = PartModelPathResolver.Resolve(def, gameData)?.Path;
        return path is not null && File.Exists(path) ? InstallCache.MuExtract(path) : null;
    }

    [Fact]
    public void Lag_warms_up_faster_and_cools_down_slower_and_the_own_clip_is_dark_at_rest_and_brightens_to_white_yellow()
    {
        // The stock 0.001 is 16.67 s: 2.5 s up, 6.67 s down. A near-instant clip (0.5, 0.033 s) is left alone.
        Assert.Equal(1.0 / (2.5 * 60.0), GlowDesign.EffectiveSpeed(0.001, true), 12);
        Assert.Equal(1.0 / (50.0 / 7.5 * 60.0), GlowDesign.EffectiveSpeed(0.001, false), 12);
        Assert.Equal(0.5, GlowDesign.EffectiveSpeed(0.5, true), 12);
        Assert.True(GlowDesign.EffectiveSpeed(0.001, true) > GlowDesign.EffectiveSpeed(0.001, false));

        var clip = GlowDesign.OwnClip();
        Assert.Equal(3, clip.Curves.Count);
        Assert.Equal(1.0, clip.Duration, 6);
        var c = clip.Curves;
        double At(int i, double t) => Periapsis.Sim.Presentation.ClipPose.BuildCurve(c[i]).Evaluate(t);
        Assert.Equal(0.0, At(0, 0.0), 6);
        Assert.Equal(0.95, At(0, 0.55), 6);
        Assert.Equal(0.30, At(1, 0.55), 6);
        Assert.Equal(1.0, At(0, 1.0), 6);
        Assert.Equal(0.72, At(1, 1.0), 6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Census_of_the_parts_that_get_their_own_glow()
    {
        if (Stock() is not { } stock) return;
        int engines = 0, others = 0;
        foreach (var def in stock.Catalogue.Parts)
        {
            if (PartGlowData.Parse(def).Count == 0) continue;
            var model = ModelOf(def, stock.GameData);
            if (model is null) continue;
            var glow = PartGlow.Create(def, model.Animations);
            if (glow is null) continue;
            foreach (var channel in glow.Channels.Where(ch => ch.Own != PartGlow.OwnGlowRegion.None))
            {
                _out.WriteLine($"OWN {def.Name}: {channel.Spec.Kind} '{channel.Spec.ClipName}' region {channel.Own}");
                if (channel.Own == PartGlow.OwnGlowRegion.Nozzle) engines++; else others++;
            }
        }
        // The v2 Mainsail, the v2 solid booster, the Thoroughbred and the deprecated LV-909 on their bells; the three nose cones whole.
        Assert.Equal(4, engines);
        Assert.Equal(3, others);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Mainsail_glows_in_seconds_at_full_throttle_and_cools_slowly_after_cut_off()
    {
        if (Stock() is not { } stock) return;
        Assert.True(stock.Catalogue.TryGet("liquidEngineMainsail_v2", out var def));
        var glow = PartGlow.Create(def!, ModelOf(def!, stock.GameData)!.Animations)!;
        var channel = Assert.Single(glow.Channels);
        Assert.Equal(PartGlow.OwnGlowRegion.Nozzle, channel.Own);
        var target = Assert.Single(channel.Targets);
        Assert.Equal(new GlowColor(0, 0, 0), channel.ColorOf(target));

        for (var i = 0; i < 60 * 4; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(true, 1.0, 0.0));
        Assert.Equal(1.0 - SysMath.Exp(-4.0 / 2.5), channel.Position, 6);
        var warm = channel.ColorOf(target);
        Assert.True(warm.R > 0.8f && warm.G > 0.15f, $"4 s at full throttle is a visible orange glow: {warm}");

        for (var i = 0; i < 60 * 5; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(false, 0.0, 0.0));
        var after = channel.ColorOf(target);
        _out.WriteLine($"4 s: {warm}  5 s after cut-off: {after}  position {channel.Position:F3}");
        Assert.True(after.R > 0.2f && after.R < warm.R, "still a visible red after 5 s");

        // The fan spins with the throttle, idles while running at zero throttle and slows after cut-off.
        Assert.True(stock.Catalogue.TryGet("turboFanSize2", out var fanDef));
        var fanGlow = PartGlow.Create(fanDef!, ModelOf(fanDef!, stock.GameData)!.Animations)!;
        var fan = fanGlow.Motions.Single(m => m.Spins);
        Assert.Equal(0.0, fan.SpinSpeed, 12);

        for (var i = 0; i < 60 * 10; i++)
            fanGlow.Step(1.0 / 60.0, new GlowInputs(true, 0.0, 0.0));
        Assert.Equal(GlowDesign.FanSpinIdleFraction, fan.SpinSpeed, 2);

        for (var i = 0; i < 60 * 10; i++)
            fanGlow.Step(1.0 / 60.0, new GlowInputs(true, 1.0, 0.0));
        Assert.True(fan.SpinSpeed > 0.99);
        var fanBefore = fan.Position;
        fanGlow.Step(1.0 / 60.0, new GlowInputs(true, 1.0, 0.0));
        var fanStep = fan.Position - fanBefore;
        if (fanStep < 0) fanStep += 1.0;
        Assert.Equal(GlowDesign.FanSpinLoopsPerSecondAtFull / 60.0, fanStep, 3);

        for (var i = 0; i < 60 * 4; i++)
            fanGlow.Step(1.0 / 60.0, new GlowInputs(false, 0.0, 0.0));
        Assert.Equal(SysMath.Exp(-1.0), fan.SpinSpeed, 2);
        for (var i = 0; i < 60 * 60; i++)
            fanGlow.Step(1.0 / 60.0, new GlowInputs(false, 0.0, 0.0));
        Assert.Equal(0.0, fan.SpinSpeed, 12);
    }
}
