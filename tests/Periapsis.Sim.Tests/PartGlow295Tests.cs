// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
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

/// <summary>Plan 295: the throttle and heat glow rules against hand values, and a census of the stock install's glow animations.</summary>
public class PartGlow295Tests
{
    private readonly ITestOutputHelper _out;
    public PartGlow295Tests(ITestOutputHelper o) => _out = o;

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

    // ---- the rules, by hand -------------------------------------------------------------------------------------------------

    [Fact]
    public void Target_position_follows_the_thrust_fraction_only_while_the_engine_runs_and_heat_position_is_the_tint_ramp()
    {
        Assert.Equal(0.6, PartGlow.TargetPosition(GlowDriverKind.EngineThrottle, new GlowInputs(true, 0.6, 0)), 12);
        Assert.Equal(0.0, PartGlow.TargetPosition(GlowDriverKind.EngineThrottle, new GlowInputs(false, 0.6, 0)), 12);
        Assert.Equal(1.0, PartGlow.TargetPosition(GlowDriverKind.EngineThrottle, new GlowInputs(true, 3.0, 0)), 12);
        Assert.Equal(1.0, PartGlow.TargetPosition(GlowDriverKind.EngineState, new GlowInputs(true, 0.1, 0)), 12);
        Assert.Equal(0.0, PartGlow.TargetPosition(GlowDriverKind.EngineState, new GlowInputs(false, 1.0, 0)), 12);
        // A heat animation ignores the engine.
        Assert.Equal(0.5, PartGlow.TargetPosition(GlowDriverKind.Heat, new GlowInputs(true, 1.0, 0.8)), 12);

        Assert.Equal(0.0, PartGlow.HeatPosition(0.15), 12);
        Assert.Equal(0.0, PartGlow.HeatPosition(0.5), 12);
        // Plan 690 (owner design): the ramp starts at GlowDesign.HeatGlowStartRatio (0.6), not at the tint's 0.5.
        Assert.Equal(0.0, PartGlow.HeatPosition(0.6), 12);
        Assert.Equal(0.5, PartGlow.HeatPosition(0.8), 12);
        Assert.Equal(1.0, PartGlow.HeatPosition(1.0), 12);
        Assert.Equal(1.0, PartGlow.HeatPosition(2.5), 12);
    }

    [Fact]
    public void Approach_is_an_exponential_lag_at_response_speed_per_tick()
    {
        // responseSpeed 0.001 per 1/60 s tick: a time constant of 1 / (0.001 * 60) = 16.667 s.
        Assert.Equal(1.0 - SysMath.Exp(-0.06), PartGlow.Approach(0.0, 1.0, 0.001, 1.0), 12);
        Assert.Equal(1.0 - SysMath.Exp(-1.0), PartGlow.Approach(0.0, 1.0, 0.001, 1.0 / 0.06), 12);
        // Decay after cut-off from full: e^-1 after one time constant.
        Assert.Equal(SysMath.Exp(-1.0), PartGlow.Approach(1.0, 0.0, 0.001, 1.0 / 0.06), 12);
        // Stepping in small increments gives the same as one big step (the lag is exact, not Euler).
        var p = 0.0;
        for (var i = 0; i < 600; i++)
            p = PartGlow.Approach(p, 1.0, 0.001, 1.0 / 60.0);
        Assert.Equal(1.0 - SysMath.Exp(-0.6), p, 9);
        // No time, no movement.
        Assert.Equal(0.3, PartGlow.Approach(0.3, 1.0, 0.5, 0.0), 12);
    }

    // ---- stock parts, hand-listed from the configs and the model clips --------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Terrier_glow_is_one_throttle_clip_on_its_bell()
    {
        if (Stock() is not { } stock) return;
        Assert.True(stock.Catalogue.TryGet("liquidEngine3_v2", out var def));
        var specs = PartGlowData.Parse(def!);
        var spec = Assert.Single(specs);
        Assert.Equal(GlowDriverKind.EngineThrottle, spec.Kind);
        Assert.Equal("TerrierGlow", spec.ClipName);
        Assert.Equal(0.001, spec.ResponseSpeed, 12);

        var model = ModelOf(def!, stock.GameData)!;
        var glow = PartGlow.Create(def!, model.Animations)!;
        var channel = Assert.Single(glow.Channels);
        Assert.Equal("Terrier/TerrierNew/Engine/gimbal/Bell", channel.OwnerPath);
        var target = Assert.Single(channel.Targets);
        Assert.Equal("", target.Path);
        Assert.Equal(2.0, channel.Clip.Duration, 6);

        // Hand values from the clip's keys (r 0 / 0.5294118 at 1.0000153 s / 1 at 1.4999924 s; g 0 / 0.12048682 / 0.80689657; b 0).
        var rest = channel.ColorAt(target, 0.0);
        Assert.Equal(0f, rest.R); Assert.Equal(0f, rest.G); Assert.Equal(0f, rest.B);
        var mid = channel.ColorAt(target, 1.0000153 / 2.0);
        Assert.Equal(0.5294118, mid.R, 4);
        Assert.Equal(0.12048682, mid.G, 4);
        var hot = channel.ColorAt(target, 1.4999924 / 2.0);
        Assert.Equal(1.0, hot.R, 4);
        Assert.Equal(0.80689657, hot.G, 4);
        Assert.Equal(0.0, hot.B, 4);
        var full = channel.ColorAt(target, 1.0);
        Assert.Equal(1.0, full.R, 4);
        Assert.Equal(1.0, full.G, 4);
        Assert.Equal(1.0, full.B, 4);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Turbofan_has_a_throttle_clip_with_no_emissive_and_an_engine_state_heat_clip()
    {
        if (Stock() is not { } stock) return;
        Assert.True(stock.Catalogue.TryGet("turboFanEngine", out var def));
        var specs = PartGlowData.Parse(def!);
        Assert.Equal(2, specs.Count);
        Assert.Equal(("TurboRamJetNozzle", GlowDriverKind.EngineThrottle, 1.0), (specs[0].ClipName, specs[0].Kind, specs[0].ResponseSpeed));
        Assert.Equal(("TRJ_Heat", GlowDriverKind.EngineState, 0.0005), (specs[1].ClipName, specs[1].Kind, specs[1].ResponseSpeed));
        // The nozzle clip moves transforms and a light only, so the part's glow is the heat clip alone.
        var glow = PartGlow.Create(def!, ModelOf(def!, stock.GameData)!.Animations)!;
        var channel = Assert.Single(glow.Channels);
        Assert.Equal("TRJ_Heat", channel.Spec.ClipName);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Nose_cone_heat_glow_is_dark_until_half_the_limit()
    {
        if (Stock() is not { } stock) return;
        Assert.True(stock.Catalogue.TryGet("airplaneTail", out var def));
        var spec = Assert.Single(PartGlowData.Parse(def!));
        Assert.Equal(GlowDriverKind.Heat, spec.Kind);
        Assert.Equal("Cone_Heat", spec.ClipName);
        var glow = PartGlow.Create(def!, ModelOf(def!, stock.GameData)!.Animations)!;
        var channel = Assert.Single(glow.Channels);
        var target = Assert.Single(channel.Targets);
        Assert.Equal("Cone", target.Path);

        glow.Step(0.02, new GlowInputs(false, 0, 0.3));
        Assert.False(glow.AnyActive);
        glow.Step(0.02, new GlowInputs(false, 0, 0.8));
        Assert.Equal(0.5, channel.Position, 12);
        // The clip is r, g from 0 at position 0 to 1 at position 1 (keys at 0 and 1 s, with slopes): half way is strictly between 0 and 1 (the slopes differ per component: about 0.65 red, 0.28 green).
        var color = channel.ColorOf(target);
        Assert.InRange(color.R, 0.5, 0.8);
        Assert.InRange(color.G, 0.2, 0.4);
        glow.Step(0.02, new GlowInputs(false, 0, 1.0));
        Assert.Equal(1.0, channel.Position, 12);
        Assert.Equal(1.0, channel.ColorOf(target).R, 4);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_part_at_rest_never_glows_and_at_full_throttle_matches_the_clip_end()
    {
        if (Stock() is not { } stock) return;
        Assert.True(stock.Catalogue.TryGet("liquidEngine3_v2", out var def));
        var glow = PartGlow.Create(def!, ModelOf(def!, stock.GameData)!.Animations)!;
        var channel = glow.Channels[0];
        var target = channel.Targets[0];

        // At rest: no glow, however long it idles.
        for (var i = 0; i < 600; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(false, 0.0, 0.2));
        Assert.False(glow.AnyActive);
        Assert.Equal(new GlowColor(0, 0, 0), channel.ColorOf(target));

        // Full throttle for 1000 ticks: the stock 0.001 warms up with the design's time constant (plan 690: 16.7 s x 0.15 = 2.5 s), and the colour is the clip's at that position.
        for (var i = 0; i < 1000; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(true, 1.0, 0.2));
        var expected = 1.0 - SysMath.Exp(-1000.0 / 60.0 / 2.5);
        Assert.Equal(expected, channel.Position, 9);
        Assert.Equal(channel.ColorAt(target, expected).R, channel.ColorOf(target).R);
        Assert.True(channel.ColorOf(target).R > 0.5f);

        // Half throttle for long enough settles at half the clip.
        for (var i = 0; i < 60 * 300; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(true, 0.5, 0.2));
        Assert.Equal(0.5, channel.Position, 6);

        // Cut-off: the engine stops, the glow decays slower than it rose (the design's cool-down time constant 16.7 s x 0.4 = 6.67 s).
        var before = channel.Position;
        for (var i = 0; i < 1000; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(false, 0.0, 0.2));
        Assert.Equal(before * SysMath.Exp(-1000.0 / 60.0 / (50.0 / 7.5)), channel.Position, 6);
    }

    // ---- census of the stock install --------------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_census_every_clip_is_dark_at_position_zero()
    {
        if (Stock() is not { } stock) return;
        int parts = 0, throttleModules = 0, stateModules = 0, heatModules = 0, withGlow = 0, channels = 0, targets = 0, noClip = 0, noEmissive = 0, nonBlack = 0, materials = 0;
        var worstRest = 0.0;
        foreach (var def in stock.Catalogue.Parts)
        {
            var specs = PartGlowData.Parse(def);
            if (specs.Count == 0) continue;
            parts++;
            foreach (var spec in specs)
            {
                if (spec.Kind == GlowDriverKind.EngineThrottle) throttleModules++;
                else if (spec.Kind == GlowDriverKind.EngineState) stateModules++;
                else heatModules++;
            }
            var model = ModelOf(def, stock.GameData);
            if (model is null) continue;
            foreach (var material in model.Materials)
            {
                foreach (var p in material.Properties)
                {
                    if (p.Name == "_EmissiveColor" && p.Floats is { Length: >= 3 } f)
                    {
                        materials++;
                        if (f[0] != 0f || f[1] != 0f || f[2] != 0f) nonBlack++;
                    }
                }
            }
            var glow = PartGlow.Create(def, model.Animations);
            var found = glow?.Channels.Count ?? 0;
            noEmissive += specs.Count(s => model.Animations.Any(a => a.FindClip(s.ClipName) is not null)) - found;
            noClip += specs.Count(s => !model.Animations.Any(a => a.FindClip(s.ClipName) is not null));
            if (glow is null) continue;
            withGlow++;
            channels += glow.Channels.Count;
            foreach (var channel in glow.Channels)
            {
                foreach (var target in channel.Targets)
                {
                    targets++;
                    var c = channel.ColorAt(target, 0.0);
                    worstRest = SysMath.Max(worstRest, SysMath.Max(c.R, SysMath.Max(c.G, c.B)));
                }
            }
        }
        _out.WriteLine($"parts with a glow module {parts}; throttle {throttleModules}, engine-state {stateModules}, heat {heatModules}; parts with an emissive channel {withGlow}, channels {channels}, targets {targets}; " +
            $"clips the model lacks {noClip}, clips with no emissive curve {noEmissive}; _EmissiveColor on those parts' models: {materials} materials, {nonBlack} non-black (ion glow, Shrimp, Mite, Pollux); worst colour at rest {worstRest:F4}");
        Assert.True(withGlow >= 30, $"expected at least 30 parts with an emissive channel, found {withGlow}");
        // Three authored colours are not black: the white of Shrimp, Mite and Pollux, whose clips drive that same colour from black at position 0. A head
        // must therefore write the driven colour at rest too, not only when it glows. (The ion engine's glow plane is an old-format index 13 material whose
        // colour is its _Color since plan 400, which is what its clip drives; it was the fourth _EmissiveColor here.)
        Assert.Equal(3, nonBlack);
        Assert.True(worstRest < 1e-6, $"a clip is not dark at position 0: {worstRest}");
    }
}
