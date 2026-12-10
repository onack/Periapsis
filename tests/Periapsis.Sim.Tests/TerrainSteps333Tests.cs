// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 333: height steps in the shared terrain sampler near the space centre (the owner saw 2 m terraces with 45 degree risers).</summary>
[Trait("Tier", "Install")]
public class TerrainSteps333Tests
{
    private readonly ITestOutputHelper _out;
    public TerrainSteps333Tests(ITestOutputHelper o) => _out = o;

    private static readonly Lazy<BodyElevationCatalog?> Shared = new(() => BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    [InstallTheory]
    [InlineData(0.0, 0.0)]
    [InlineData(2500.0, 0.0)]
    public void Height_profile_west_and_north_of_the_pad(double startNorthMetres, double startWestMetres)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Shared.Value };
        var result = FlightSessionBootstrap.Create(request);
        var sampler = result.Session.ElevationSampler!;
        const double R = 600000.0;
        var lat0 = -0.096910 * System.Math.PI / 180.0 + startNorthMetres / R;
        var lon0 = (90.0 - DemoFreePlaySession.StockPadLongitudeDegrees) * System.Math.PI / 180.0 + startWestMetres / (R * System.Math.Cos(lat0));
        var ci = CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        double prev = double.NaN, maxStep1 = 0, maxSlopeDeg = 0;
        for (var i = 0; i <= 400; i++)
        {
            var lon = lon0 + i * 1.0 / (R * System.Math.Cos(lat0));
            sampler.TryGetElevationMetres(5, lat0, lon, out var h);
            if (!double.IsNaN(prev))
            {
                maxStep1 = System.Math.Max(maxStep1, System.Math.Abs(h - prev));
                maxSlopeDeg = System.Math.Max(maxSlopeDeg, System.Math.Atan(System.Math.Abs(h - prev)) * 180 / System.Math.PI);
            }
            prev = h;
            if (i % 10 == 0)
                sb.Append(string.Format(ci, "{0:F2} ", h));
        }
        _out.WriteLine(sb.ToString());
        _out.WriteLine($"start N {startNorthMetres} W {startWestMetres}: largest 1 m height change {maxStep1:F3} m (slope {maxSlopeDeg:F1} deg)");
    }
}
