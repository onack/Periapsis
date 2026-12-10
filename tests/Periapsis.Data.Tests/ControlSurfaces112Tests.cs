// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 112 M1: every <c>ModuleControlSurface</c> part in the reference install becomes a lifting-surface entry,
/// and its normal axis is the axis of the part's broad drag-cube face.
/// </summary>
[Trait("Tier", "Install")]
public class ControlSurfaces112Tests
{
    private readonly ITestOutputHelper _out;
    public ControlSurfaces112Tests(ITestOutputHelper o) => _out = o;

    private static readonly string[] ExpectedParts =
    {
        "AdvancedCanard", "airlinerCtrlSrf", "airlinerTailFin", "CanardController", "elevon2", "elevon3", "elevon5",
        "R8winglet", "smallCtrlSrf", "StandardCtrlSrf", "tailfin", "winglet3",
        "wingShuttleElevon1", "wingShuttleElevon2", "wingShuttleRudder",
    };

    [InstallFact]
    public void Corpus_control_surfaces_normal_axis_airbrake_and_cube_deflections()
    {
        var root = KspCorpus.InstallRootRequired;
        var partsPath = Path.Combine(root, "GameData", "Squad", "Parts");
        var cubesPath = Path.Combine(root, "PartDatabase.cfg");
        if (!Directory.Exists(partsPath) || !File.Exists(cubesPath)) { _out.WriteLine("no parts dir / PartDatabase"); return; }

        var (catalogue, _) = InstallCache.PartCatalogueFrom(partsPath);
        var cubes = DragCubeSet.ParseFile(cubesPath);
        var data = LiftingSurfaceData.Build(catalogue.Parts);

        // Denominator: parts carrying a ModuleControlSurface block at all.
        var withModule = catalogue.Parts.Count(p => p.SourceNode.Nodes.Any(n =>
            n.Name == LiftingSurfaceData.ModuleNodeName
            && n.GetValues("name") is { Count: > 0 } names
            && names[0] == LiftingSurfaceData.ControlModuleName));
        var controls = data.Entries.Where(e => e.ControlRangeDegrees != null && !e.IsAirbrake).ToList();
        _out.WriteLine($"ModuleControlSurface: {controls.Count} of {withModule} parts parsed ({catalogue.Parts.Count} parts in catalogue)");
        _out.WriteLine("part | area m2 | range deg | ctrl area | actuator | transform | axis sign | cube X/Y/Z area | broad | match");

        var mismatches = new List<string>();
        foreach (var e in controls.OrderBy(e => e.PartName, StringComparer.Ordinal))
        {
            var cube = cubes.Parts.FirstOrDefault(p => p.Url.EndsWith("/" + e.PartName, StringComparison.Ordinal))
                is { } pc ? (pc.ByLabel.TryGetValue("Default", out var d) ? d : pc.Cubes[0]) : null;
            string broad = "?", areas = "no cube";
            if (cube != null)
            {
                var x = System.Math.Max(cube.XA.Area, cube.XB.Area);
                var y = System.Math.Max(cube.YA.Area, cube.YB.Area);
                var z = System.Math.Max(cube.ZA.Area, cube.ZB.Area);
                broad = x >= y && x >= z ? "X" : y >= z ? "Y" : "Z";
                areas = $"{x:F3}/{y:F3}/{z:F3}";
            }
            var match = broad[0] == e.NormalAxis;
            _out.WriteLine($"{e.PartName} | {e.Area:F3} | {e.ControlRangeDegrees} | {e.ControlAreaFraction} | "
                + $"{e.ActuatorSpeedDegreesPerSecond} | {e.ControlTransformName ?? "-"} | {e.NormalAxis}{(e.NormalSign < 0 ? "-" : "+")} | {areas} | {broad} | {(match ? "ok" : "MISMATCH")}");
            if (!match) mismatches.Add(e.PartName);
        }

        Assert.Equal(withModule, controls.Count);
        Assert.Equal(15, controls.Count);
        Assert.Equal(ExpectedParts.OrderBy(n => n, StringComparer.Ordinal), controls.Select(e => e.PartName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(13, controls.Count(e => e.ControlTransformName != null));
        foreach (var e in controls)
        {
            Assert.InRange(e.ControlRangeDegrees!.Value, 10, 25);
            Assert.InRange(e.ControlAreaFraction!.Value, 0.2, 1.0);
            Assert.InRange(e.ActuatorSpeedDegreesPerSecond!.Value, 25, 40);
            Assert.True(e.Area > 0);
        }
        // No part carries both modules, and wings carry none of the control fields.
        Assert.All(data.Entries.Where(e => e.ControlRangeDegrees == null), e => Assert.Null(e.ControlTransformName));
        Assert.True(mismatches.Count == 0, "normal axis differs from the broad drag-cube face: " + string.Join(", ", mismatches));

        // The one airbrake (ModuleAeroSurface) carries its own module values; the 15 control surfaces are not airbrakes.
        var withAirbrakeModule = catalogue.Parts.Count(p => p.SourceNode.Nodes.Any(n =>
            n.Name == LiftingSurfaceData.ModuleNodeName
            && n.GetValues("name") is { Count: > 0 } names
            && names[0] == LiftingSurfaceData.AeroSurfaceModuleName));
        var airbrakes = data.Entries.Where(e => e.IsAirbrake).ToList();
        _out.WriteLine($"ModuleAeroSurface: {airbrakes.Count} of {withAirbrakeModule} parts parsed; "
            + $"control surfaces {data.Entries.Count(e => e.ControlRangeDegrees != null && !e.IsAirbrake)}");
        Assert.Equal(1, withAirbrakeModule);
        var brake = Assert.Single(airbrakes);
        Assert.Equal("airbrake1", brake.PartName);
        Assert.Equal(70.0, brake.ControlRangeDegrees!.Value, 6);
        Assert.Equal(1.0, brake.ControlAreaFraction!.Value, 6);
        Assert.Equal(20.0, brake.ActuatorSpeedDegreesPerSecond!.Value, 6);
        Assert.Equal("Flap", brake.ControlTransformName);
        Assert.Equal("SpeedBrake", brake.CurveSetName);
        Assert.Equal(0.38 * LiftingSurfaceData.AreaPerLiftRating, brake.Area, 6);
        Assert.True(brake.IgnorePitch);
        Assert.True(brake.IgnoreYaw);
        Assert.False(brake.IgnoreRoll);

        // Control surface cubes name neutral and both full deflections.
        var surfaces = data.Entries.Where(e => e.ControlRangeDegrees != null).ToList();
        var withAll = 0;
        var posBelowZero = new List<string>();
        var posAboveZero = new List<string>();
        _out.WriteLine("part | transform | neutral Z areas A/B | pos Z A/B centreZ | neg Z A/B centreZ | pos Y | neg Y");
        foreach (var e in surfaces.OrderBy(e => e.PartName, StringComparer.Ordinal))
        {
            var pc = cubes.Parts.FirstOrDefault(p => p.Url.EndsWith("/" + e.PartName, StringComparison.Ordinal));
            if (pc == null) { _out.WriteLine($"{e.PartName} | no cubes"); continue; }
            if (!pc.ByLabel.TryGetValue("neutral", out var n) || !pc.ByLabel.TryGetValue("fullDeflectionPos", out var pos)
                || !pc.ByLabel.TryGetValue("fullDeflectionNeg", out var neg))
            {
                _out.WriteLine($"{e.PartName} | labels: {string.Join(",", pc.ByLabel.Keys)}");
                continue;
            }
            withAll++;
            if (!e.IsAirbrake)
                (pos.Centre.Z < 0 ? posBelowZero : posAboveZero).Add(e.PartName);
            // First stored label is what the sampler flies at neutral (no Default): it must be "neutral".
            Assert.Equal("neutral", pc.Cubes[0].Label);
            _out.WriteLine($"{e.PartName} | {e.ControlTransformName} | {n.ZA.Area:F3}/{n.ZB.Area:F3} | "
                + $"{pos.ZA.Area:F3}/{pos.ZB.Area:F3} c{pos.Centre.Z:F3} | {neg.ZA.Area:F3}/{neg.ZB.Area:F3} c{neg.Centre.Z:F3} | "
                + $"{pos.YA.Area:F3}/{pos.YB.Area:F3} | {neg.YA.Area:F3}/{neg.YB.Area:F3}");
        }
        _out.WriteLine($"{withAll} of {surfaces.Count} control surfaces and airbrakes have all three cubes");
        Assert.Equal(surfaces.Count, withAll);
        // Sign evidence (plan 125): fullDeflectionPos is displaced toward assembly -Z (body +Y, trailing edge up) on 13 of the 15
        // control surfaces; the two exceptions are the tiny-offset canard and a winglet.
        _out.WriteLine($"fullDeflectionPos centre Z < 0: {posBelowZero.Count} of 15; exceptions: {string.Join(", ", posAboveZero)}");
        Assert.Equal(13, posBelowZero.Count);
        Assert.Equal(new[] { "AdvancedCanard", "R8winglet" }, posAboveZero.OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }
}
