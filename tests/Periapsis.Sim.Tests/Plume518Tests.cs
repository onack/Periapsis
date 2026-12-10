// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 518: a bell whose thrust transform sits at its own lip (the Poodle-class engine's single bell) is measured, not given the thrust-based radius.</summary>
public class Plume518Tests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public Plume518Tests(Xunit.Abstractions.ITestOutputHelper o) => _out = o;

    [Fact]
    public void A_bell_ending_at_the_thrust_transform_is_measured_at_its_lip()
    {
        // (metres below the transform, metres from the axis): a flaring bell whose lowest vertices are 2 cm above the transform, plus a wide shroud outside the reach.
        var bell = new List<(double, double)>
        {
            (-0.02, 0.50), (-0.08, 0.50), (-0.25, 0.47), (-0.35, 0.46), (-0.6, 0.38), (-1.0, 0.25), (-0.1, 1.4),
        };
        Assert.True(ExhaustRules.TryMeasureBellExit(bell, 0.335, out var offset, out var radius));
        Assert.True(System.Math.Abs(radius - 0.5) < 1e-9, "radius " + radius);
        Assert.True(System.Math.Abs(offset) < 1e-9);

        // Plan 694: the rim is the last four centimetres of the mouth, not a lug behind it (the 10 cm window read the lug): Mainsail v2's nozzle mesh.
        var offsetBell = new List<(double, double)> { (1.2, 0.84), (1.18, 0.85), (1.14, 1.1), (1.05, 1.109), (0.9, 0.7), (0.4, 0.6) };
        Assert.True(ExhaustRules.TryMeasureBellExit(offsetBell, 0.8, out var rimOffset, out var rim));
        Assert.True(System.Math.Abs(rimOffset - 1.2) < 1e-9 && System.Math.Abs(rim - 0.85) < 1e-9, $"{rimOffset} {rim}");
    }

    [Fact]
    public void Plan694_the_flame_starts_at_the_lowest_ring_when_the_bell_ends_above_the_transform()
    {
        // Plan 694: there is no flare test any more (the booster nozzles sit under a wider body, which it refused): the lowest ring of vertices wider than 40 percent of the thrust radius is the mouth,
        // and the plume starts there, 0.5 m above the transform.
        var nozzleUnderBody = new List<(double, double)> { (-0.5, 0.3), (-0.55, 0.3), (-0.7, 0.45), (-0.9, 0.8), (-1.1, 0.8) };
        Assert.True(ExhaustRules.TryMeasureBellExit(nozzleUnderBody, 0.5, out var offset, out var radius));
        Assert.True(System.Math.Abs(offset - -0.5) < 1e-9, "offset " + offset);
        Assert.True(System.Math.Abs(radius - 0.3) < 1e-9, "radius " + radius);
        // A thin rod under the transform is no bell: the mouth is still the lowest wide ring.
        var withRod = new List<(double, double)> { (0.3, 0.03), (-0.2, 0.4), (-0.22, 0.4), (-0.6, 0.3) };
        Assert.True(ExhaustRules.TryMeasureBellExit(withRod, 0.5, out var rodOffset, out var rodRadius));
        Assert.True(System.Math.Abs(rodOffset - -0.2) < 1e-9 && System.Math.Abs(rodRadius - 0.4) < 1e-9, $"{rodOffset} {rodRadius}");
        // A body that ends further than 0.7 m above the transform is not taken (the plume keeps the transform).
        Assert.False(ExhaustRules.TryMeasureBellExit(new List<(double, double)> { (-0.8, 0.4), (-1.2, 0.4) }, 0.5, out _, out _));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_engines_with_variants_are_listed()
    {
        var install = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(install, "GameData")).Item1;
        var engines = catalogue.Parts.Where(p => ExhaustRules.HasEngineModule(p) && PartVariantsData.ReadPart(p) is not null).ToList();
        foreach (var part in engines)
            _out.WriteLine(part.Name + ": " + string.Join(", ", PartVariantsData.ReadPart(part)!.Options.Select(o => o.Name + (o.GameObjects.Count > 0 ? "(objects)" : ""))));
        _out.WriteLine(engines.Count + " engines with variants (the harness `plumes` census measures each variant's bell)");
        Assert.Contains(engines, p => p.Name == "liquidEngine2-2_v2");
    }
}
