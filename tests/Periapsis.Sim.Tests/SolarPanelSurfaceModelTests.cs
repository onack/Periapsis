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
using Periapsis.Sim.Resources;
using Periapsis.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1720: a solar panel's sun-catching samples lie on the face the head draws, whatever model the part's config points at. The ReStock 1x6 (its model file's root
/// carries a translation that the drawn panel does not have) started its rays 0.5 m inside the tank. Each sample is checked against the triangles of the model as drawn
/// at the deployed end (<see cref="PartMeshBounds.ForEachTrianglePosed"/>).
/// </summary>
[Trait("Tier", "Install")]
public class SolarPanelSurfaceModelTests
{
    private readonly ITestOutputHelper _out;
    public SolarPanelSurfaceModelTests(ITestOutputHelper output) { _out = output; }

    private const string Panel = "solarPanels4";
    private const string Tank = "fuelTank";
    private const double FaceToleranceMetres = 0.02;

    /// <summary>A test that reads a modded copy: it runs when <c>PERIAPSIS_MOD_CORPUS</c> names one, and is reported skipped otherwise.</summary>
    private static readonly IReadOnlyDictionary<string, SunCatcherSurface.NodePose> NoPoses = new Dictionary<string, SunCatcherSurface.NodePose>();

    private static List<((double X, double Y, double Z) A, (double X, double Y, double Z) B, (double X, double Y, double Z) C)> DrawnTriangles(
        ModelExtract extract, IReadOnlyDictionary<string, SunCatcherSurface.NodePose>? poses)
    {
        var list = new List<((double X, double Y, double Z), (double X, double Y, double Z), (double X, double Y, double Z))>();
        PartMeshBounds.ForEachTrianglePosed(extract, null, poses ?? NoPoses, (a, b, c) => list.Add((a, b, c)));
        return list;
    }

    /// <summary>The distance from <paramref name="p"/> to the nearest point of the triangle (closest point on a triangle, Ericson 5.1.5).</summary>
    private static double DistanceToTriangle(double[] p, double[] a, double[] b, double[] c)
    {
        static double[] Sub(double[] x, double[] y) => new[] { x[0] - y[0], x[1] - y[1], x[2] - y[2] };
        static double Dot(double[] x, double[] y) => x[0] * y[0] + x[1] * y[1] + x[2] * y[2];
        static double[] Add(double[] x, double[] y, double s) => new[] { x[0] + s * y[0], x[1] + s * y[1], x[2] + s * y[2] };

        var ab = Sub(b, a);
        var ac = Sub(c, a);
        var ap = Sub(p, a);
        var d1 = Dot(ab, ap);
        var d2 = Dot(ac, ap);
        double[] q;
        if (d1 <= 0 && d2 <= 0)
            q = a;
        else
        {
            var bp = Sub(p, b);
            var d3 = Dot(ab, bp);
            var d4 = Dot(ac, bp);
            var vc = d1 * d4 - d3 * d2;
            var cp = Sub(p, c);
            var d5 = Dot(ab, cp);
            var d6 = Dot(ac, cp);
            if (d3 >= 0 && d4 <= d3)
                q = b;
            else if (vc <= 0 && d1 >= 0 && d3 <= 0)
                q = Add(a, ab, d1 / (d1 - d3));
            else if (d6 >= 0 && d5 <= d6)
                q = c;
            else if (d5 * d2 - d1 * d6 <= 0 && d2 >= 0 && d6 <= 0)
                q = Add(a, ac, d2 / (d2 - d6));
            else
            {
                var va = d3 * d6 - d5 * d4;
                if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
                    q = Add(b, Sub(c, b), (d4 - d3) / ((d4 - d3) + (d5 - d6)));
                else
                {
                    var denom = 1.0 / (va + (d5 * d2 - d1 * d6) + vc);
                    q = Add(Add(a, ab, (d5 * d2 - d1 * d6) * denom), ac, vc * denom);
                }
            }
        }
        var diff = Sub(p, q);
        return System.Math.Sqrt(Dot(diff, diff));
    }

    private static double NearestDrawnDistance(double[] p, List<((double X, double Y, double Z) A, (double X, double Y, double Z) B, (double X, double Y, double Z) C)> tris)
    {
        var best = double.MaxValue;
        foreach (var (a, b, c) in tris)
        {
            var d = DistanceToTriangle(p, new[] { a.X, a.Y, a.Z }, new[] { b.X, b.Y, b.Z }, new[] { c.X, c.Y, c.Z });
            if (d < best)
                best = d;
        }
        return best;
    }

    /// <summary>Whether the ray from <paramref name="p"/> along an oblique direction crosses the closed mesh an odd number of times (Möller-Trumbore).</summary>
    private static bool InsideMesh(double[] p, List<((double X, double Y, double Z) A, (double X, double Y, double Z) B, (double X, double Y, double Z) C)> tris)
    {
        double[] d = { 0.9312, 0.1733, 0.3187 };
        var crossings = 0;
        foreach (var (a0, b0, c0) in tris)
        {
            var a = new[] { a0.X, a0.Y, a0.Z };
            var b = new[] { b0.X, b0.Y, b0.Z };
            var c = new[] { c0.X, c0.Y, c0.Z };
            var e1 = Sub3(b, a);
            var e2 = Sub3(c, a);
            var h = Cross3(d, e2);
            var det = Dot3(e1, h);
            if (System.Math.Abs(det) < 1e-12)
                continue;
            var f = 1.0 / det;
            var s = Sub3(p, a);
            var u = f * Dot3(s, h);
            if (u < 0 || u > 1)
                continue;
            var q = Cross3(s, e1);
            var v = f * Dot3(d, q);
            if (v < 0 || u + v > 1)
                continue;
            var t = f * Dot3(e2, q);
            if (t > 1e-9)
                crossings++;
        }
        return crossings % 2 == 1;
    }

    private static double[] Sub3(double[] x, double[] y) => new[] { x[0] - y[0], x[1] - y[1], x[2] - y[2] };
    private static double Dot3(double[] x, double[] y) => x[0] * y[0] + x[1] * y[1] + x[2] * y[2];
    private static double[] Cross3(double[] x, double[] y) => new[] { x[1] * y[2] - x[2] * y[1], x[2] * y[0] - x[0] * y[2], x[0] * y[1] - x[1] * y[0] };

    private static string Describe(double[] p) => $"({p[0]:0.000},{p[1]:0.000},{p[2]:0.000})";

    /// <summary>The samples of a panel at its deployed end, the way the shade reads them (the install's own model).</summary>
    private static void AssertSamplesOnDrawnFace(PartDefinition part, string root, string label, ITestOutputHelper output)
    {
        var surface = SunCatcherSurface.Resolve(part, root, DeployedSurfacePose.Of);
        Assert.NotNull(surface);
        Assert.Equal(SolarPanelShade.SamplesPerPanel, surface!.Value.Samples.Count);
        var extract = ModelExtractCache.ExtractFile(LadderData.ModelPathOf(part, root)!);
        var poses = DeployedSurfacePose.Of(part, extract);
        var tris = DrawnTriangles(extract, poses);
        Assert.NotEmpty(tris);
        var worst = 0.0;
        foreach (var s in surface.Value.Samples)
        {
            var p = new[] { s.X, s.Y, s.Z };
            var d = NearestDrawnDistance(p, tris);
            worst = System.Math.Max(worst, d);
            Assert.True(d <= FaceToleranceMetres, $"{label}: sample {Describe(p)} is {d * 100:0.0} cm from the drawn face");
        }
        output.WriteLine($"{label}: {surface.Value.Samples.Count} samples, worst distance to the drawn face {worst * 1000:0.0} mm; first {Describe(new[] { surface.Value.Samples[0].X, surface.Value.Samples[0].Y, surface.Value.Samples[0].Z })}");
    }

    [InstallFact]
    public void Plan1720_the_stock_1x6_samples_lie_on_the_face_the_head_draws_at_its_deployed_end()
    {
        var root = KspCorpus.InstallRootRequired;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        AssertSamplesOnDrawnFace(cat.ByName[Panel], root, "stock 1x6", _out);
    }

    [ModFact("ReStock")]
    public void Plan1720_the_ReStock_1x6_samples_lie_on_its_drawn_face_and_outside_the_mounting_tank()
    {
        var root = ModTier.RootRequired("ReStock");
        var cat = PartCatalogue.FromDirectory(Path.Combine(root, "GameData")).Catalogue;
        var panel = cat.ByName[Panel];
        Assert.Equal("ReStock", panel.ModelOrigin); // the patch swapped the stock model for ReStock's

        AssertSamplesOnDrawnFace(panel, root, "ReStock 1x6", _out);

        // The mounting tank: its drawn triangles in its own frame (the axis is Y, the skin at the largest X), the panel's mount on its skin, the panel turned to stand outward.
        var tank = cat.ByName[Tank];
        var tankExtract = ModelExtractCache.ExtractFile(LadderData.ModelPathOf(tank, root)!);
        var tankTris = DrawnTriangles(tankExtract, null);
        var radius = tankTris.Max(t => System.Math.Max(t.A.X, System.Math.Max(t.B.X, t.C.X)));
        Assert.True(radius > 0.3, $"the tank's skin radius {radius}");

        var surface = SunCatcherSurface.Resolve(panel, root, DeployedSurfacePose.Of)!.Value;
        var flip = surface.Samples.Average(s => s.X) < 0; // the panel's face lies on the -X side of its mount: turn it (about Y) to stand on +X
        foreach (var s in surface.Samples)
        {
            var x = flip ? -s.X : s.X;
            var z = flip ? -s.Z : s.Z;
            var craft = new[] { radius + x, s.Y, z };
            var radial = System.Math.Sqrt(craft[0] * craft[0] + craft[2] * craft[2]);
            _out.WriteLine($"craft sample {Describe(craft)} radial {radial:0.000} (tank radius {radius:0.000})");
            Assert.False(InsideMesh(craft, tankTris), $"sample {Describe(craft)} lies inside the mounting tank");
            Assert.True(radial >= radius - 1e-3, $"sample {Describe(craft)} at radius {radial:0.000} inside the tank skin {radius:0.000}");
        }
    }
}
