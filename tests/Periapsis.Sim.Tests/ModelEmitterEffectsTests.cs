// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1444: which effect models a part draws as particle emitters, how an emitter's fields map, and how the power scales it.</summary>
public class ModelEmitterEffectsTests
{
    private readonly ITestOutputHelper _out;
    public ModelEmitterEffectsTests(ITestOutputHelper o) => _out = o;

    private const string EnginePart = @"PART
{
    name = testEngine
    module = Part
    EFFECTS
    {
        running
        {
            MODEL_MULTI_PARTICLE
            {
                name = plume
                modelName = TestPack/FX/plume-1
                transformName = fxPlume
                emission = 0.0 0.0
                emission = 0.1 0.5
                emission = 1.0 1.0
                speed = 0.0 0.8
                speed = 1.0 1.0
                localPosition = 0, 1, 2
                localRotation = -90, 0, 0
            }
            MODEL_MULTI_PARTICLE
            {
                modelName = Squad/FX/ks25_Exhaust
                transformName = thrustTransform
            }
            MODEL_MULTI_PARTICLE
            {
                modelName = TestPack/FX/spark-1
                oneShot = true
            }
            PREFAB_PARTICLE
            {
                prefabName = fx_smokeTrail_light
            }
        }
    }
    MODULE
    {
        name = ModuleEnginesFX
        runningEffectName = running
    }
}";

    private const string RcsPart = @"PART
{
    name = testRcs
    module = Part
    EFFECTS
    {
        puff
        {
            MODEL_MULTI_PARTICLE
            {
                modelName = TestPack/FX/rcs-1
                transformName = thrustVector
                emission = 0.0 0.0
                emission = 1.0 1.0
            }
        }
    }
    MODULE
    {
        name = ModuleRCSFX
        thrusterTransformName = thrustVector
        runningEffectName = puff
    }
}";

    [Fact]
    public void An_engines_own_model_entry_is_read_and_the_stock_prefab_and_one_shot_are_not()
    {
        var entries = ModelEmitterEffects.ForEngine(PartDefinition.Parse(EnginePart), false);
        var e = Assert.Single(entries);
        Assert.Equal("TestPack/FX/plume-1", e.ModelName);
        Assert.Equal("fxPlume", e.TransformName);
        Assert.Equal(3, e.Emission.Count);
        Assert.Equal(2, e.Speed.Count);
        Assert.Equal((0.0, 1.0, 2.0), e.LocalPosition);
        Assert.Equal((-90.0, 0.0, 0.0), e.LocalRotationDegrees);
        Assert.Equal((1.0, 1.0, 1.0), e.LocalScale);

        // An RCS block's entry is read from its running effect, and only there.
        var rcs = Assert.Single(ModelEmitterEffects.ForRcs(PartDefinition.Parse(RcsPart)));
        Assert.Equal("TestPack/FX/rcs-1", rcs.ModelName);
        Assert.Equal("thrustVector", rcs.TransformName);
        Assert.Empty(ModelEmitterEffects.ForEngine(PartDefinition.Parse(RcsPart), false));
        Assert.Empty(ModelEmitterEffects.ForRcs(PartDefinition.Parse(EnginePart)));
        Assert.Empty(ModelEmitterEffects.ForRcs(null));
    }

    [Fact]
    public void Emission_ratio_follows_the_curve_and_is_zero_when_not_firing_and_the_ratio_is_quantised()
    {
        var entry = Assert.Single(ModelEmitterEffects.ForEngine(PartDefinition.Parse(EnginePart), false));
        Assert.Equal(0.0, ParticleEmitterMapping.EmissionRatio(entry, 0.0, true), 9);
        Assert.Equal(0.5, ParticleEmitterMapping.EmissionRatio(entry, 0.1, true), 9);
        // 0.55 is on the 0.5 to 1.0 segment: 0.5 + 0.5 * (0.55 - 0.1) / 0.9 = 0.75
        Assert.Equal(0.75, ParticleEmitterMapping.EmissionRatio(entry, 0.55, true), 9);
        Assert.Equal(1.0, ParticleEmitterMapping.EmissionRatio(entry, 1.0, true), 9);
        Assert.Equal(0.0, ParticleEmitterMapping.EmissionRatio(entry, 1.0, false), 9);
        // The speed curve runs 0.8 to 1.0 (quantised to sixteenths: 0.8 is 13/16).
        Assert.Equal(0.8125, ParticleEmitterMapping.SpeedScale(entry, 0.0), 9);
        Assert.Equal(0.9, ParticleEmitterMapping.SpeedScale(entry, 0.5), 1);
        Assert.Equal(1.0, ParticleEmitterMapping.SpeedScale(entry, 1.0), 9);

        // The ratio is quantised so a head writes only a visible change.
        Assert.Equal(ParticleEmitterMapping.Quantise(0.5), ParticleEmitterMapping.Quantise(0.5 + 1.0 / 64.0 - 1e-9), 12);
        Assert.NotEqual(ParticleEmitterMapping.Quantise(0.5), ParticleEmitterMapping.Quantise(0.5 + 1.0 / 16.0), 6);
    }

    private static MuParticleEmitter Emitter(float[]? local = null, float[]? random = null, float grow = 0f, float damping = 1f, bool animate = false)
    {
        var anim = new float[20];
        for (var i = 0; i < 5; i++)
        {
            anim[4 * i] = 1f;
            anim[4 * i + 1] = 0.5f;
            anim[4 * i + 2] = 0.25f;
            anim[4 * i + 3] = 1f - 0.25f * i;
        }
        return new MuParticleEmitter
        {
            Emit = true,
            Color = new[] { 0.9f, 0.8f, 0.7f, 0.6f },
            SizeMin = 1f,
            SizeMax = 3f,
            EnergyMin = 0.4f,
            EnergyMax = 0.6f,
            EmissionMin = 20,
            EmissionMax = 60,
            LocalVelocity = local ?? new float[] { 0, -20, 0 },
            RandomVelocity = random ?? new float[] { 1, 4, 1 },
            SizeGrow = grow,
            Force = new float[] { 0, -75, 0 },
            Damping = damping,
            AnimateColor = animate,
            ColorAnimation = anim,
        };
    }

    [Fact]
    public void Fields_map_to_particle_parameters()
    {
        var p = ParticleEmitterMapping.Map(Emitter(), true);
        Assert.Equal(0.5, p.LifetimeSeconds, 6);
        Assert.Equal(40.0, p.RatePerSecondAtFull, 6);
        Assert.Equal(20, p.Amount); // 40 per second for 0.5 s
        Assert.Equal((0.0, -1.0, 0.0), p.Direction);
        Assert.Equal(16.0, p.SpeedMin, 6); // 20 - the 4 of random velocity along the axis
        Assert.Equal(24.0, p.SpeedMax, 6);
        Assert.Equal(System.Math.Atan2(1.0, 20.0) * 180.0 / System.Math.PI, p.SpreadDegrees, 6); // the 1 across the axis
        Assert.Equal(-75.0, p.Force.Y, 6);
        Assert.Equal(0.0, p.DampingPerSecond, 9); // damping 1 damps nothing
        Assert.Equal(2.0, p.SizeStart, 6);
        Assert.True(p.Additive);
        Assert.Equal(2, p.Colour.Length); // no colour animation: its one colour
        Assert.Equal(0.6, p.Colour[0].A, 6);

        // Damping below one decays, and size growth is capped.
        var damped = ParticleEmitterMapping.Map(Emitter(damping: 0.001f), true);
        Assert.Equal(System.Math.Log(1000.0), damped.DampingPerSecond, 4);
        // The stored growth reaches 5e5 on a small puff; the end size is at most the start size times (1 + the cap).
        var grown = ParticleEmitterMapping.Map(Emitter(grow: 500000f), true);
        Assert.Equal(grown.SizeStart * (1.0 + ParticleEmitterMapping.MaxGrowthFactor), grown.SizeEnd, 6);
        var mild = ParticleEmitterMapping.Map(Emitter(grow: 1f), true);
        Assert.Equal(mild.SizeStart + 0.5, mild.SizeEnd, 6); // 1 per second for 0.5 s

        // Colour animation gives five keys in order.
        var keys = ParticleEmitterMapping.Map(Emitter(animate: true), false).Colour;
        Assert.Equal(5, keys.Length);
        Assert.Equal(0.0, keys[0].T, 9);
        Assert.Equal(1.0, keys[4].T, 9);
        Assert.Equal(1.0, keys[0].A, 9);
        Assert.Equal(0.0, keys[4].A, 9);
        Assert.Equal(0.5, keys[2].G, 9);
    }

    [Fact]
    public void Particles_with_no_set_direction_burst_every_way_and_the_count_is_capped()
    {
        var burst = ParticleEmitterMapping.Map(Emitter(local: new float[] { 0, 0, 0 }, random: new float[] { 2, 3, 2 }), true);
        Assert.Equal(180.0, burst.SpreadDegrees, 9);
        Assert.Equal(3.0, burst.SpeedMax, 9);
        var dense = Emitter();
        var huge = new MuParticleEmitter { Emit = true, Color = dense.Color, SizeMin = 1, SizeMax = 1, EnergyMin = 5, EnergyMax = 5, EmissionMin = 1000, EmissionMax = 1000 };
        Assert.Equal(ParticleEmitterMapping.MaxParticlesPerEmitter, ParticleEmitterMapping.Map(huge, true).Amount);
    }

    /// <summary>The install's parts after patching: a stock install has none that draws a model emitter (stock effects are prefabs), so the stock look is exactly what it was; a modded install reports its count.</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_parts_with_model_emitters_resolve_to_a_model_that_holds_one()
    {
        var root = KspCorpus.RealInstallRoot; // InstallRoot is the stock-only view of a modded install (plan 624), which is why this read 0 of 516
        Assert.NotNull(root);
        var gameData = Path.Combine(root, "GameData");
        // Patched, as the game reads it: a mod's parts exist only after its patches ran (the raw-folder catalogue read 0 of 516 on a modded install).
        var (catalogue, _) = PartCatalogue.FromDatabase(Periapsis.Data.Content.ConfigDatabase.Build(gameData));
        var withEntries = 0;
        var engines = 0;
        var rcs = 0;
        var emitterModels = 0;
        var checkedModels = new Dictionary<string, int>();
        foreach (var def in catalogue.Parts)
        {
            var entries = ModelEmitterEffects.ForEngine(def, false).Concat(ModelEmitterEffects.ForEngine(def, true)).Concat(ModelEmitterEffects.ForRcs(def)).ToList();
            if (entries.Count == 0)
                continue;
            withEntries++;
            if (ModelEmitterEffects.ForRcs(def).Count > 0)
                rcs++;
            else
                engines++;
            foreach (var entry in entries)
            {
                Assert.False(entry.ModelName.StartsWith("Squad/", System.StringComparison.OrdinalIgnoreCase), def.Name);
                if (!checkedModels.TryGetValue(entry.ModelName, out var count))
                {
                    var path = Path.Combine(gameData, entry.ModelName.Replace('/', Path.DirectorySeparatorChar) + ".mu");
                    count = File.Exists(path) ? Count(MuMeshExtractor.ExtractFile(path).RootObject) : -1;
                    checkedModels[entry.ModelName] = count;
                    if (count > 0)
                        emitterModels++;
                }
            }
        }
        _out.WriteLine($"{withEntries} of {catalogue.Parts.Count} parts name an effect model of their own ({engines} engines, {rcs} RCS blocks); {emitterModels} of {checkedModels.Count} distinct models hold a particle emitter");
        foreach (var (name, count) in checkedModels.Where(kv => kv.Value <= 0))
            _out.WriteLine($"  no emitter: {name} ({(count < 0 ? "no file" : "none in the model")})");
    }

    private static int Count(ObjectNode? node) => node is null ? 0 : (node.ParticleEmitter is null ? 0 : 1) + node.Children.Sum(Count);
}
