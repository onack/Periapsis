// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Thermal;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 500: the thermal step of a large craft allocates nothing in steady state. The two new entry points (<c>PartThermalModel.StepInPlace</c>,
/// <c>VesselAeroSampler.SampleExposureInto</c>) agree to the bit with the ones they replace in the flight step; the allocation is read on the
/// 600-part benchmark craft (<c>PERIAPSIS_BENCH_CRAFT</c>, never in the repository).
/// </summary>
[Collection(SerialCollection.Name)] // the frame profiler's statics
public class ThermalStep500Tests
{
    private readonly ITestOutputHelper _out;
    public ThermalStep500Tests(ITestOutputHelper o) => _out = o;

    private static long Bits(double d) => BitConverter.DoubleToInt64Bits(d);

    [Fact]
    public void StepInPlace_equals_StepAblating_to_the_bit_over_many_steps_with_ablators_and_links()
    {
        const int n = 40;
        var spec = new AblatorSpec(-3000, 50, 2.0e6, 0.2, 500);
        var parts = new PartThermalInput[n];
        for (var i = 0; i < n; i++)
        {
            var shield = i % 7 == 3;
            parts[i] = new PartThermalInput("p" + i, 2.0e4 + 3000 * i, 1500 + 20 * i, 0.4 + 0.01 * i, 0.5 + 0.1 * (i % 5), 3.0 + 0.2 * i,
                i % 11 == 0 ? 500.0 : 0.0, shield ? 20.0 : 0.0, shield ? spec : null, shield ? 40.0 : 0.0);
        }
        var links = new List<ThermalLink>();
        for (var i = 1; i < n; i++)
            links.Add(new ThermalLink(i, (i - 1) / 2, 200 + 5 * i));
        var flow = new ThermalFlow(250, 2600, 180);

        var a = new double[n];
        for (var i = 0; i < n; i++)
            a[i] = 300 + 17 * i;
        var b = (double[])a.Clone();
        var t = new double[n];
        var abl = new double[n];
        var lost = new double[n];
        var over = new List<int>();
        foreach (var dt in new[] { 1.0 / 60, 0.02, 0.12, 0.5 })
        {
            for (var step = 0; step < 40; step++)
            {
                var r = PartThermalModel.StepAblating(parts, a, links, flow, dt);
                Array.Copy(b, t, n);
                Array.Clear(abl);
                Array.Clear(lost);
                PartThermalModel.StepInPlace(parts, links, flow, dt, t, abl, lost, over);
                for (var i = 0; i < n; i++)
                {
                    Assert.Equal(Bits(r.Temperatures[i]), Bits(t[i]));
                    Assert.Equal(Bits(r.AblatorLostKg[i]), Bits(lost[i]));
                }
                Assert.Equal(r.Overheated, over);
                a = r.Temperatures;
                b = (double[])t.Clone();
            }
        }
    }

    [Fact]
    public void SampleExposureInto_equals_SampleExposure_to_the_bit()
    {
        var faces = Enumerable.Range(0, 6).Select(i => new DragCubeFace(0.5 + 0.1 * i, 0.8, 0.5)).ToArray();
        var cubes = new Dictionary<string, PartDragCubes>
        {
            ["box"] = new("Test/box", new[] { new DragCube("Default", faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1)) }),
        };
        var parts = new List<CraftAssemblyPart>();
        var reductions = new Dictionary<string, double[]>();
        for (var i = 0; i < 30; i++)
        {
            // Every fifth part has no cube.
            parts.Add(new CraftAssemblyPart("id" + i, i % 5 == 4 ? "nocube" : "box",
                new Pose(new Vec3(0.1 * i, 0.05 * i, 1 - 0.2 * i), Quat.FromAxisAngle(new Vec3(0, 1, 0), 0.1 * i)), 1.0));
            reductions["id" + i] = new double[] { 0, 0.1 * (i % 3), 0, 0, 0.05, 0 };
        }
        var occlusion = new VesselDragOcclusion(reductions, new Dictionary<string, string>());
        foreach (var v in new[] { new Vec3(0, 0, 300), new Vec3(40, -20, 250), Vec3.Zero })
        {
            var dict = VesselAeroSampler.SampleExposure(Quat.Identity, v, parts, cubes, dragOcclusion: occlusion);
            var exposed = new double[parts.Count];
            var total = new double[parts.Count];
            var has = new bool[parts.Count];
            VesselAeroSampler.SampleExposureInto(Quat.Identity, v, parts, cubes, VesselAeroSampler.DefaultDragCubeLabel, occlusion, exposed, total, has);
            for (var i = 0; i < parts.Count; i++)
            {
                Assert.Equal(dict.ContainsKey(parts[i].PartInstanceId), has[i]);
                if (!has[i])
                    continue;
                Assert.Equal(Bits(dict[parts[i].PartInstanceId].ExposedArea), Bits(exposed[i]));
                Assert.Equal(Bits(dict[parts[i].PartInstanceId].TotalArea), Bits(total[i]));
            }
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_600_part_craft_flying_makes_the_thermal_step_allocate_almost_nothing_and_keeps_one_temperature_dictionary()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        var bench = Environment.GetEnvironmentVariable("PERIAPSIS_BENCH_CRAFT");
        if (root is null || string.IsNullOrEmpty(bench) || !File.Exists(bench)) { _out.WriteLine("no install or no PERIAPSIS_BENCH_CRAFT"); return; }
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = bench, SpawnOnPad = true, AltitudeMetres = 5_000 };
        var s = FlightSessionBootstrap.Create(request).Session;
        for (var i = 0; i < 60; i++)
            s.Step(1.0 / 60);
        const int p = DemoFreePlaySession.PrimaryVesselIndex;
        var temps = s.World.Vessels[p].PartTemperatures;
        Assert.NotNull(temps);
        var list = s.World.Vessels[p].AssemblyParts;
        for (var i = 0; i < 30; i++)
            s.Step(1.0 / 60);
        // The dictionary the world holds is rewritten in place while the part list stays one lineage.
        Assert.Same(temps, s.World.Vessels[p].PartTemperatures);

        Periapsis.Sim.Diagnostics.FrameProfiler.Disable();
        Periapsis.Sim.Diagnostics.FrameProfiler.Enable(true);
        try
        {
            for (var i = 0; i < 120; i++)
                s.Step(1.0 / 60);
            var report = Periapsis.Sim.Diagnostics.FrameProfiler.ReportCumulative();
            var steps = report["sim.stepcore"][1];
            var kib = report.TryGetValue("pw.thermal", out var v) ? v[0] / steps : 0;
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "pw.thermal {0:0.000} KiB per step over {1:0} steps, {2} parts", kib, steps, list!.Count));
            _out.WriteLine("  " + string.Join(", ", report.Where(r => r.Key.StartsWith("th.", StringComparison.Ordinal)).Select(r => string.Format(CultureInfo.InvariantCulture, "{0} {1:0.000}", r.Key, r.Value[0] / steps))));
            // pw.thermal also holds the flight commit before it (about 0.6 KiB); the thermal step's own scopes are the th.* ones.
            var own = report.Where(r => r.Key.StartsWith("th.", StringComparison.Ordinal)).Sum(r => r.Value[0] / steps);
            Assert.True(report.Keys.Any(k => k.StartsWith("th.", StringComparison.Ordinal)), "the thermal scopes were not recorded");
            Assert.True(own < 0.5, $"the thermal step allocates {own} KiB per step");
            Assert.True(kib < 4.0, $"pw.thermal allocates {kib} KiB per step");
        }
        finally
        {
            Periapsis.Sim.Diagnostics.FrameProfiler.Disable();
        }
    }
}
