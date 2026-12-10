// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class ForwardOrbitPathTests
{
    private const int ParentId = 1;
    private const int ChildId = 2;
    private const double MuParent = 1e14;
    private const double MuChild = 1e12;
    private const double SoiParent = 5e9;
    private const double SoiChild = 5e6;

    private static readonly BodyRecord Parent = new(ParentId, MuParent, SoiParent, ParentId: null);
    private static readonly BodyRecord Child = new(ChildId, MuChild, SoiChild, ParentId: ParentId);
    private static readonly BodyRecord[] Catalogue = [Parent, Child];
    private static readonly Vec3 ChildCentre = new(1e8, 0, 0);
    private static readonly Dictionary<int, Vec3> Positions = new()
    {
        [ParentId] = Vec3.Zero,
        [ChildId] = ChildCentre,
    };

    [Fact]
    public void Closed_leo_never_hits_child_loops()
    {
        var el = new OrbitalElements(
            SemiMajorAxis: 7e6,
            Eccentricity: 0,
            Inclination: 0,
            ArgumentOfPeriapsis: 0,
            LongitudeOfAscendingNode: 0,
            MeanAnomaly: 0,
            Epoch: 0,
            BodyRefId: ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);

        var path = ForwardOrbitPath.Sample(vessel, Catalogue, Positions, null, startUt: 0, maxSamples: 64);

        Assert.True(path.Loop);
        Assert.Null(path.NextBodyId);
        Assert.Empty(path.Next);
        Assert.True(path.Current.Count >= 3);
        Assert.All(path.Current, p => Assert.Equal(ParentId, p.AttractorId));
    }

    [Fact]
    public void Transfer_through_child_soi_splits_and_recolors()
    {
        // Periapsis 2e7 on −X, apoapsis 1.03e8 on +X (ω=π) — through the child SOI at +1e8.
        const double rp = 2e7;
        const double ra = 1.03e8;
        var a = 0.5 * (rp + ra);
        var e = (ra - rp) / (ra + rp);
        var el = new OrbitalElements(
            SemiMajorAxis: a,
            Eccentricity: e,
            Inclination: 0,
            ArgumentOfPeriapsis: System.Math.PI,
            LongitudeOfAscendingNode: 0,
            MeanAnomaly: 0,
            Epoch: 0,
            BodyRefId: ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);

        var path = ForwardOrbitPath.Sample(vessel, Catalogue, Positions, null, startUt: 0, maxSamples: 96);

        Assert.False(path.Loop);
        Assert.Equal(ChildId, path.NextBodyId);
        Assert.True(path.Current.Count >= 2);
        Assert.All(path.Current, p => Assert.Equal(ParentId, p.AttractorId));
        Assert.True(path.Next.Count >= 2, "expected a drawable patched segment in the child SOI");
        Assert.All(path.Next, p => Assert.Equal(ChildId, p.AttractorId));
        // Crossing is before apoapsis, so we did not walk a full period about the parent (plan 1558: the arc that is left gets all the samples).
        Assert.True(path.Current[path.Current.Count - 1].Relative.Magnitude < ra);
    }

    [Fact]
    public void Adaptive_sampling_clusters_points_near_periapsis()
    {
        // Eccentric orbit: periapsis 7e6, apoapsis 5e7.
        // Adaptive (uniform-dNu) sampling should place more points near periapsis
        // than near apoapsis, measured as minimum pairwise spatial gap.
        const double rp = 7e6;
        const double ra = 5e7;
        var a = 0.5 * (rp + ra);
        var e = (ra - rp) / (ra + rp);
        var el = new OrbitalElements(
            SemiMajorAxis: a,
            Eccentricity: e,
            Inclination: 0,
            ArgumentOfPeriapsis: 0,
            LongitudeOfAscendingNode: 0,
            MeanAnomaly: 0,
            Epoch: 0,
            BodyRefId: ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);

        const int samples = 128;
        var path = ForwardOrbitPath.Sample(vessel, Catalogue, Positions, null, startUt: 0, samples);

        Assert.True(path.Loop);
        Assert.True(path.Current.Count >= 3);

        // Compute the minimum pairwise distance for the first quarter of points
        // (near periapsis, since M=0 → nu=0 → periapsis) vs the middle quarter
        // (near apoapsis, since nu≈π).
        var pts = path.Current;
        var quarterCount = System.Math.Max(pts.Count / 4, 2);

        double minDistNearPeriapsis = double.MaxValue;
        for (var i = 1; i < quarterCount; i++)
        {
            var d = (pts[i].Relative - pts[i - 1].Relative).Magnitude;
            if (d < minDistNearPeriapsis)
                minDistNearPeriapsis = d;
        }

        // Middle of the orbit (near apoapsis for ω=0, M=0 start)
        var midStart = pts.Count / 2;
        var midEnd = System.Math.Min(midStart + quarterCount, pts.Count);
        double minDistNearApoapsis = double.MaxValue;
        for (var i = midStart + 1; i < midEnd; i++)
        {
            var d = (pts[i].Relative - pts[i - 1].Relative).Magnitude;
            if (d < minDistNearApoapsis)
                minDistNearApoapsis = d;
        }

        // Plan 1558: points go where the path turns (a chord's error is the turn over its length), so periapsis is not left to one chord and the stretched apoapsis end gets as many points
        // as its bend needs: the gaps near periapsis and apoapsis are within a factor of three of each other, and no step turns more than a few times the average.
        Assert.True(minDistNearPeriapsis < 3.0 * minDistNearApoapsis && minDistNearApoapsis < 3.0 * minDistNearPeriapsis,
            $"gaps near periapsis ({minDistNearPeriapsis:E3}) and apoapsis ({minDistNearApoapsis:E3}) should be comparable");
        Assert.True(MaxTurn(pts) < 0.12, $"worst turn {MaxTurn(pts):F3} rad");
    }

    private static double MaxTurn(IReadOnlyList<ForwardOrbitPath.Point> pts)
    {
        var worst = 0.0;
        for (var i = 2; i < pts.Count; i++)
        {
            var d0 = pts[i - 1].Relative - pts[i - 2].Relative;
            var d1 = pts[i].Relative - pts[i - 1].Relative;
            var c = Vec3.Dot(d0, d1) / (d0.Magnitude * d1.Magnitude);
            worst = System.Math.Max(worst, System.Math.Acos(System.Math.Clamp(c, -1.0, 1.0)));
        }

        return worst;
    }

    [Fact]
    public void Hyperbolic_flyby_inside_child_soi_is_finely_sampled_for_every_eccentricity_and_start()
    {
        // Plan 970: a moon flyby (periapsis 3.04e5 m about mu 1e12, sphere 5e6 m) was drawn with a few long chords because the open path was walked in even time steps.
        const double rp = 3.04e5;
        foreach (var e in new[] { 1.0005, 1.001, 1.01, 1.05, 1.3, 2.0, 4.0 })
        {
            // Start points inside the sphere: fractions of the mean anomaly at the sphere's radius.
            var coshSoi = ((SoiChild / (rp / (e - 1.0))) + 1.0) / e;
            var fSoi = System.Math.Acosh(coshSoi);
            var mSoi = e * System.Math.Sinh(fSoi) - fSoi;
            foreach (var m0 in new[] { 0.0, -0.8 * mSoi, 0.5 * mSoi })
            {
                var el = new OrbitalElements(-rp / (e - 1.0), e, 0, 0, 0, m0, 0, ChildId);
                var vessel = new RailsVessel(ChildId, el, 0);
                var path = ForwardOrbitPath.Sample(vessel, Catalogue, Positions, null, startUt: 0, maxSamples: 128);
                var turn = MaxTurn(path.Current);
                Assert.True(path.Current.Count >= 60, $"e={e} M0={m0}: only {path.Current.Count} points");
                Assert.True(turn < 0.12, $"e={e} M0={m0}: worst turn {turn:F3} rad over {path.Current.Count} points");
            }
        }
    }

    [Fact]
    public void Patch_through_child_soi_is_finely_sampled_across_a_sweep_of_apoapsis()
    {
        const double rp = 2e7;
        for (var k = -6; k <= 6; k++)
        {
            var ra = 1.0e8 + k * 4e5;
            var a = 0.5 * (rp + ra);
            var e = (ra - rp) / (ra + rp);
            var el = new OrbitalElements(a, e, 0, System.Math.PI, 0, 0, 0, ParentId);
            var path = ForwardOrbitPath.Sample(new RailsVessel(ParentId, el, 0), Catalogue, Positions, null, startUt: 0, maxSamples: 128);
            if (path.Next.Count < 3)
                continue;
            var turn = MaxTurn(path.Next);
            Assert.True(turn < 0.2, $"ra={ra:E3}: worst turn {turn:F3} rad over {path.Next.Count} points");
        }
    }

    [Fact]
    public void Grazing_and_captured_flybys_do_not_chain_a_second_exit_and_keep_patch_time_increasing()
    {
        // Fast clip of the child's SOI: apoapsis just inside the sphere so the
        // relative state at entry is hyperbolic and would leave again.
        // A second orbit with apoapsis deeper inside the sphere (captured) checks that the patch
        // covers a bounded arc with non-decreasing UT.
        foreach (var captureFactor in new[] { 0.4, 0.3 })
        {
            const double rp = 3e7;
            var ra = 1e8 + SoiChild * captureFactor;
            var a = 0.5 * (rp + ra);
            var e = (ra - rp) / (ra + rp);
            var el = new OrbitalElements(
                SemiMajorAxis: a,
                Eccentricity: e,
                Inclination: 0,
                ArgumentOfPeriapsis: System.Math.PI,
                LongitudeOfAscendingNode: 0,
                MeanAnomaly: 0,
                Epoch: 0,
                BodyRefId: ParentId);
            var vessel = new RailsVessel(ParentId, el, 0);

            var path = ForwardOrbitPath.Sample(vessel, Catalogue, Positions, null, startUt: 0, maxSamples: 256);

            Assert.False(path.Loop);
            Assert.Equal(ChildId, path.NextBodyId);
            // Either no patch (immediate re-exit) or a short patch that stays inside.
            foreach (var p in path.Next)
                Assert.Equal(ChildId, p.AttractorId);
            // Verify no wrap-around: all patch points have increasing UT.
            for (var i = 1; i < path.Next.Count; i++)
                Assert.True(path.Next[i].Ut >= path.Next[i - 1].Ut - 1e-9,
                    "Patch points should have monotonically increasing UT.");
        }
    }

    [Fact]
    public void Low_periapsis_transfer_stops_at_surface_clip()
    {
        // Periapsis below the parent's surface: orbit should clip at the surface radius.
        // Set up a surface radius on the parent body.
        const double surfaceRadius = 7e6;
        var parentWithRadius = new BodyRecord(ParentId, MuParent, SoiParent, ParentId: null)
        {
            EquatorialRadius = surfaceRadius
        };
        var catalogue = new[] { parentWithRadius, Child };

        // Periapsis 5e6 (below surface), apoapsis 5e7.
        const double rp = 5e6;
        const double ra = 5e7;
        var a = 0.5 * (rp + ra);
        var e = (ra - rp) / (ra + rp);
        var el = new OrbitalElements(
            SemiMajorAxis: a,
            Eccentricity: e,
            Inclination: 0,
            ArgumentOfPeriapsis: 0,
            LongitudeOfAscendingNode: 0,
            MeanAnomaly: System.Math.PI, // start at apoapsis, falling toward the ground
            Epoch: 0,
            BodyRefId: ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);

        var path = ForwardOrbitPath.Sample(vessel, catalogue, Positions, null, startUt: 0, maxSamples: 512,
            surfaceRadius: surfaceRadius);
        Assert.False(path.Loop); // a clipped path must not be closed back through the body

        // The path should contain points but none below the surface radius.
        Assert.NotEmpty(path.Current);
        foreach (var pt in path.Current)
        {
            var distFromCentre = pt.Relative.Magnitude;
            Assert.True(distFromCentre >= surfaceRadius,
                $"Point at {distFromCentre:E3} m is below surface radius {surfaceRadius:E3} m");
        }

        // The path should have been clipped (fewer than 512 samples due to surface stop).
        Assert.True(path.Current.Count < 256,
            "Low-periapsis transfer should produce fewer samples due to surface clipping");

        // Check that the final point is near the surface radius (proving it stopped there).
        if (path.Current.Count > 0)
        {
            var lastDist = path.Current[path.Current.Count - 1].Relative.Magnitude;
            Assert.True(lastDist < surfaceRadius * 1.05,
                $"Last point {lastDist:E3} m should be near surface radius {surfaceRadius:E3} m");
        }
    }

    [Fact]
    public void Surface_clipping_applied_to_patch_segment()
    {
        // When entering a child body with low periapsis, the patch segment should also be clipped.
        const double childSurfaceRadius = 2e5;
        var childWithRadius = new BodyRecord(ChildId, MuChild, SoiChild, ParentId: ParentId)
        {
            EquatorialRadius = childSurfaceRadius
        };
        var catalogue = new[] { Parent, childWithRadius };

        // Transfer that enters the child with periapsis well below its surface.
        const double rp = 2e7;
        const double ra = 1.05e8;  // Just past the child position
        var a = 0.5 * (rp + ra);
        var e = (ra - rp) / (ra + rp);
        var el = new OrbitalElements(
            SemiMajorAxis: a,
            Eccentricity: e,
            Inclination: 0,
            ArgumentOfPeriapsis: System.Math.PI,
            LongitudeOfAscendingNode: 0,
            MeanAnomaly: 0,
            Epoch: 0,
            BodyRefId: ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);

        var path = ForwardOrbitPath.Sample(vessel, catalogue, Positions, null, startUt: 0, maxSamples: 256);

        // Verify the patch was clipped at the child's surface.
        if (path.Next.Count > 0)
        {
            foreach (var pt in path.Next)
            {
                var distFromCentre = pt.Relative.Magnitude;
                Assert.True(distFromCentre >= childSurfaceRadius * 0.99,
                    $"Patch point at {distFromCentre:E3} m is below child surface radius {childSurfaceRadius:E3} m");
            }
        }
    }
}
