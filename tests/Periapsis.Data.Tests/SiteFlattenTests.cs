// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// The levelled building site (project-authored, see <see cref="BodyElevationSampler.SiteFlatten"/>).
/// The space centre's geometry is one rigid flat slab, so the ground under it has to be equally
/// flat or the buildings either stand on nothing or get swallowed.
/// </summary>
public class SiteFlattenTests
{
    private const int BodyId = 5;   // the home body, per BodyElevationSampler.BodyMapNames
    private const double R = 600000.0;

    /// <summary>
    /// A body whose height map is uniformly zero, so every natural sample is 0 and the flatten's
    /// own contribution is the only thing under test. A binding is required: a body with no height
    /// map declines the query outright, before any flatten could apply.
    /// </summary>
    private static BodyElevationSampler FlatWorld()
    {
        var payload = new byte[16 * 8];                       // all zero texels
        var map = new SceneMapAssetData(
            "kerbin_height_new", "kerbin_height_new", 16, 8, 1, payload);
        return BodyElevationSampler.BuildFromBindings(new[] { new HeightBinding(map, 1000.0, 0.0) });
    }

    private static BodyElevationSampler.SiteFlatten Site(
        double innerMetres = 2500, double outerMetres = 5000) =>
        new(BodyId, 0.0, 0.0, R, innerMetres, outerMetres);

    [Fact]
    public void OuterRadiusMustExceedInner_becauseTheGapIsTheBlendBand()
    {
        var sampler = FlatWorld();
        Assert.Throws<ArgumentException>(() =>
            sampler.AddSiteFlatten(new BodyElevationSampler.SiteFlatten(BodyId, 0, 0, R, 2500, 2500)));
    }

    [Fact]
    public void InsideTheSite_theGroundFollowsATangentPlaneNotTheSphere_and_the_centre_is_unchanged()
    {
        // Plan 2218 merge: the centre check (was AtTheCentre_theGroundIsUnchanged) uses the same fixture; run here.
        AtTheCentre_theGroundIsUnchanged();

        // This is the whole reason the flatten targets a plane. The site slab is flat, so at a
        // distance d from the centre it stands d^2/2R above the sphere - 2.8 m at the runway
        // threshold 1.8 km out. A constant-radius flatten would leave exactly that error, which is
        // what left a craft 6 m under the runway.
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site());

        const double distance = 1819.0;
        var angle = distance / R;

        Assert.True(sampler.TryGetElevationMetres(BodyId, angle, 0.0, out var elevation));

        var expectedRise = distance * distance / (2.0 * R);
        Assert.Equal(expectedRise, elevation, precision: 2);
        Assert.True(elevation > 2.5 && elevation < 3.0,
            $"expected ~2.76 m of tangent-plane rise at {distance} m out; got {elevation:F3} m");
    }

    private static void AtTheCentre_theGroundIsUnchanged()
    {
        // The slab is levelled where the ground already is. It must never lift the site onto a
        // plinth - doing exactly that, by 24.8 m, is what put the whole complex in the air.
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site());

        Assert.True(sampler.TryGetElevationMetres(BodyId, 0.0, 0.0, out var elevation));
        Assert.Equal(0.0, elevation, precision: 6);
    }

    [Fact]
    public void BeyondTheOuterRadius_naturalTerrainIsUntouched()
    {
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site(innerMetres: 100, outerMetres: 200));

        var farAngle = 5000.0 / R;
        Assert.True(sampler.TryGetElevationMetres(BodyId, farAngle, 0.0, out var elevation));
        Assert.Equal(0.0, elevation, precision: 6);
    }

    [Fact]
    public void AcrossTheBlendBand_theGroundChangesSmoothly()
    {
        // A step here would be a cliff at the edge of the space centre for anything driving out of
        // it, which is precisely what the rover work needs not to hit.
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site(innerMetres: 1000, outerMetres: 3000));

        double previous = 0;
        double biggestStep = 0;
        for (var d = 0.0; d <= 4000.0; d += 50.0)
        {
            Assert.True(sampler.TryGetElevationMetres(BodyId, d / R, 0.0, out var elevation));
            if (d > 0)
                biggestStep = System.Math.Max(biggestStep, System.Math.Abs(elevation - previous));
            previous = elevation;
        }

        Assert.True(biggestStep < 0.5,
            $"the blend should be gradual; biggest 50 m step was {biggestStep:F3} m");
    }

    [Fact]
    public void TheDrawnGroundSitsBelowTheContactGroundInsideTheSite()
    {
        // The whole point of the render drop. Contact is the apron plane, so a craft parked on the
        // runway rests on the strip; the terrain is merely drawn a metre lower so it cannot poke
        // through. Getting these two the other way round - raising the site instead - is what put
        // craft a metre inside the runway.
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site() with { RenderDropMetres = 1.0 });

        Assert.True(sampler.TryGetElevationMetres(BodyId, 0.0, 0.0, out var contact));
        Assert.True(sampler.TryGetRenderElevationMetres(BodyId, 0.0, 0.0, out var drawn));

        Assert.Equal(0.0, contact, precision: 6);
        Assert.Equal(-1.0, drawn, precision: 6);
    }

    [Fact]
    public void WithNoRenderDrop_theDrawnGroundIsTheContactGround()
    {
        // The drop is opt-in. Every body without a site - and the site itself before anyone asks
        // for a drop - must draw exactly what it collides with.
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site());

        for (var d = 0.0; d <= 6000.0; d += 250.0)
        {
            Assert.True(sampler.TryGetElevationMetres(BodyId, d / R, 0.0, out var contact));
            Assert.True(sampler.TryGetRenderElevationMetres(BodyId, d / R, 0.0, out var drawn));
            Assert.Equal(contact, drawn, precision: 9);
        }
    }

    [Fact]
    public void TheDrawnGroundRejoinsTheContactGroundOutsideTheSite()
    {
        // The drop fades over the same band as the flatten, so there is no lip at the site edge -
        // and beyond the outer radius the two surfaces are the same again.
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(
            Site(innerMetres: 1000, outerMetres: 3000) with { RenderDropMetres = 1.0 });

        Assert.True(sampler.TryGetRenderElevationMetres(BodyId, 4000.0 / R, 0.0, out var far));
        Assert.Equal(0.0, far, precision: 6);

        double previous = -1.0;
        double biggestStep = 0;
        for (var d = 0.0; d <= 4000.0; d += 50.0)
        {
            Assert.True(sampler.TryGetRenderElevationMetres(BodyId, d / R, 0.0, out var drawn));
            biggestStep = System.Math.Max(biggestStep, System.Math.Abs(drawn - previous));
            previous = drawn;
        }

        Assert.True(biggestStep < 0.5,
            $"the drawn surface must blend as gently as the flatten; biggest 50 m step was {biggestStep:F3} m");
    }

    [Fact]
    public void SiteInfluence_isFullInsideTheSiteAndGoneOutsideIt()
    {
        // Terrain rendering scales its z-fighting bias by this. Getting it wrong at the centre is
        // what left the LOD ring's full 5 m bias standing above the runway, with ground showing
        // through the middle of the strip and the craft buried under it.
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site(innerMetres: 1000, outerMetres: 3000));

        Assert.Equal(1.0, sampler.SiteInfluence(BodyId, 0.0, 0.0), precision: 9);
        Assert.Equal(1.0, sampler.SiteInfluence(BodyId, 900.0 / R, 0.0), precision: 9);
        Assert.Equal(0.0, sampler.SiteInfluence(BodyId, 3500.0 / R, 0.0), precision: 9);

        var mid = sampler.SiteInfluence(BodyId, 2000.0 / R, 0.0);
        Assert.True(mid > 0.0 && mid < 1.0, $"expected a partial influence mid-band; got {mid:F4}");
    }

    [Fact]
    public void SiteInfluence_isZeroOnABodyWithNoSite()
    {
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site());

        Assert.Equal(0.0, sampler.SiteInfluence(6, 0.0, 0.0), precision: 9);
        // Plan 2218 merge: the Mun is unaffected too (was AnotherBodyIsNotAffected).
        AnotherBodyIsNotAffected();
    }

    private static void AnotherBodyIsNotAffected()
    {
        var sampler = FlatWorld();
        sampler.AddSiteFlatten(Site());

        // Body 6 (the Mun) has no binding in this fixture, so it declines the sample outright
        // rather than returning a flattened value for somewhere the site does not exist.
        Assert.False(sampler.TryGetElevationMetres(6, 0.0, 0.0, out _));
    }
}
