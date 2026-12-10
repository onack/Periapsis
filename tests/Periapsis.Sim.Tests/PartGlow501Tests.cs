// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 501: the jets' throttle clips (nozzle, flaps, exhaust light) and the engine mode a clip follows, against the install's own fields.</summary>
public class PartGlow501Tests
{
    private readonly ITestOutputHelper _out;
    public PartGlow501Tests(ITestOutputHelper o) => _out = o;

    private static (PartCatalogue Catalogue, string GameData)? Stock()
    {
        var root = KspCorpus.InstallRoot;
        if (root == null) return null;
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        return (catalogue, gameData);
    }

    private static PartGlow GlowOf(PartCatalogue catalogue, string gameData, string part, out PartDefinition def)
    {
        Assert.True(catalogue.TryGet(part, out var found));
        def = found!;
        var path = PartModelPathResolver.Resolve(def, gameData)!.Value.Path;
        return PartGlow.Create(def, InstallCache.MuExtract(path).Animations)!;
    }

    [Fact]
    public void Mode_matching_follows_the_named_engine_only()
    {
        Assert.True(PartGlow.ModeMatches(PartGlow.AnyEngineMode, false));
        Assert.True(PartGlow.ModeMatches(PartGlow.AnyEngineMode, true));
        Assert.True(PartGlow.ModeMatches(0, false));
        Assert.False(PartGlow.ModeMatches(0, true));
        Assert.True(PartGlow.ModeMatches(1, true));
        Assert.False(PartGlow.ModeMatches(1, false));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Turbojet_reads_its_engine_names_and_plays_each_nozzle_clip_in_its_own_mode()
    {
        if (Stock() is not { } stock) return;
        var glow = GlowOf(stock.Catalogue, stock.GameData, "turboJet", out var def);
        var specs = PartGlowData.Parse(def);
        Assert.Equal(new[] { "Dry", "Wet", "Wet" }, specs.Select(s => s.EngineName).ToArray());
        Assert.True(EngineModes.TryReadMultiMode(def, out var multi));
        var dry = multi!.PrimaryEngineId == "Dry" ? 0 : 1;
        var wet = 1 - dry;

        // The heat clip is the Wet engine's; the nozzle clips (transforms and a light) one per mode.
        var heat = Assert.Single(glow.Channels);
        Assert.Equal("TurboJetHeat", heat.Spec.ClipName);
        Assert.Equal(wet, heat.EngineMode);
        Assert.Equal(2, glow.Motions.Count);
        Assert.Equal(dry, glow.Motions.Single(m => m.Spec.ClipName == "TurboJetNozzleDry").EngineMode);
        Assert.Equal(wet, glow.Motions.Single(m => m.Spec.ClipName == "TurboJetNozzleWet").EngineMode);
        Assert.All(glow.Motions, m => Assert.True(m.MovesTransforms));

        // Running in the Dry mode: the Wet heat clip and the Wet nozzle clip stay at rest.
        var dryRunning = new GlowInputs(true, 1.0, 0.0, SecondaryMode: dry == 1);
        for (var i = 0; i < 600; i++)
            glow.Step(1.0 / 60.0, dryRunning);
        Assert.Equal(0.0, heat.Position, 12);
        Assert.Equal(0.0, glow.Motions.Single(m => m.Spec.ClipName == "TurboJetNozzleWet").Position, 12);
        Assert.True(glow.Motions.Single(m => m.Spec.ClipName == "TurboJetNozzleDry").Position > 0.9);

        // Running in the Wet mode: the heat clip follows the lag of its 0.0005 (a time constant of 33.3 s, warmed up by the design's scale 0.15 since plan 690: 5 s).
        var wetRunning = new GlowInputs(true, 1.0, 0.0, SecondaryMode: wet == 1);
        for (var i = 0; i < 60 * 10; i++)
            glow.Step(1.0 / 60.0, wetRunning);
        Assert.Equal(1.0 - System.Math.Exp(-10.0 / 5.0), heat.Position, 6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Ramjet_nozzle_clip_drives_flaps_and_a_light_whose_curves_the_install_gives_and_the_size_2_fan_spins_by_speed()
    {
        if (Stock() is not { } stock) return;
        var glow = GlowOf(stock.Catalogue, stock.GameData, "turboFanEngine", out _);
        var nozzle = glow.Motions.Single(m => m.Spec.ClipName == "TurboRamJetNozzle");
        Assert.True(nozzle.MovesTransforms);
        var light = Assert.Single(nozzle.Lights);
        Assert.Equal("TurboRamjet/Gimbal/Point light", light.Path);
        Assert.True(light.HasColor);

        // Key values of the clip: intensity 0 at rest, 0.9 at 1 s; colour 1, 0.7456, 0.5147 at 1 s.
        Assert.Equal(0.0, nozzle.IntensityOf(light)!.Value, 6);
        for (var i = 0; i < 600; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(true, 1.0, 0.0));
        Assert.Equal(1.0, nozzle.Position, 6);
        Assert.Equal(0.9, nozzle.IntensityOf(light)!.Value, 4);
        var colour = nozzle.ColorOf(light)!.Value;
        Assert.Equal(1.0, colour.R, 3);
        Assert.Equal(0.7456, colour.G, 3);
        Assert.Equal(0.5147, colour.B, 3);

        // Half throttle settles at half the clip, and cut-off returns it to rest.
        for (var i = 0; i < 600; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(true, 0.5, 0.0));
        Assert.Equal(0.5, nozzle.Position, 6);
        for (var i = 0; i < 600; i++)
            glow.Step(1.0 / 60.0, new GlowInputs(false, 0.0, 0.0));
        Assert.Equal(0.0, nozzle.Position, 6);

        // The size 2 fan's spin clip sets a speed and not a position, so it is not played by position (plan 690: a loop).
        Assert.True(stock.Catalogue.TryGet("turboFanSize2", out var fanDef));
        var spin = PartGlowData.Parse(fanDef!).Single(s => s.ClipName == "TF2FanSpin");
        Assert.False(spin.PlaysByPosition);
        Assert.Equal(0.05, spin.ResponseSpeed, 12);
        var fanGlow = GlowOf(stock.Catalogue, stock.GameData, "turboFanSize2", out _);
        Assert.True(fanGlow.Motions.Single(m => m.Spec.ClipName == "TF2FanSpin").Spins);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Census_of_the_jets_throttle_clips()
    {
        if (Stock() is not { } stock) return;
        int parts = 0, motions = 0, withLight = 0, named = 0;
        foreach (var def in stock.Catalogue.Parts)
        {
            if (PartGlowData.Parse(def).Count == 0) continue;
            var path = PartModelPathResolver.Resolve(def, stock.GameData)?.Path;
            if (path is null || !File.Exists(path)) continue;
            var glow = PartGlow.Create(def, InstallCache.MuExtract(path).Animations);
            if (glow is null || glow.Motions.Count == 0) continue;
            parts++;
            motions += glow.Motions.Count;
            withLight += glow.Motions.Count(m => m.Lights.Count > 0);
            named += glow.Motions.Count(m => m.Spec.EngineName is not null);
        }
        _out.WriteLine($"parts with a moving throttle clip {parts}; motion channels {motions}; with a light {withLight}; naming an engine {named}");
        Assert.True(parts >= 1);
    }
}
