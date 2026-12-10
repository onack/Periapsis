// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Physics;
using Periapsis.Sim.Curves;

namespace Periapsis.Data.Tests;

/// <summary>
/// Parses the real reference-install <c>Physics.cfg</c> (docs/09-simulation-core.md §1.4). The
/// reference install is a machine-local corpus, not checked into git — as with other install-backed
/// tests in this repo (e.g. <c>BodyHeightMapCatalogTests</c>'s comment), these assertions only run
/// when the file is actually present; the test is skipped (not failed) otherwise so CI without the
/// install still passes.
/// </summary>
public class PhysicsConfigTests
{
    // Resolved through KspCorpus, never hardcoded (CLAUDE.md): PERIAPSIS_KSP_INSTALL when set,
    // otherwise discovered by walking up from the test binary. The previous version of this file
    // hardcoded an absolute path containing one developer's user name, so this test silently skipped
    // for everyone else — and would have skipped here too the moment the install moved.
    private static string? PhysicsCfgPath
    {
        get
        {
            var root = KspCorpus.InstallRoot;
            return root == null ? null : Path.Combine(root, "Physics.cfg");
        }
    }

    [Fact]
    public void ParseFile_real_PhysicsCfg_has_all_scalars_and_curves_with_zero_failures()
    {
        var physicsCfgPath = PhysicsCfgPath;
        if (physicsCfgPath == null || !File.Exists(physicsCfgPath))
            return; // Reference install not present in this environment; nothing to validate.

        var config = PhysicsConfig.ParseFile(physicsCfgPath);

        // §1.4.1 aerodynamic force scalars — exact values transcribed from the reference file.
        Assert.Equal(8, config.DragMultiplier);
        Assert.Equal(0.1, config.DragCubeMultiplier);
        Assert.Equal(2, config.AngularDragMultiplier);
        Assert.Equal(0.036, config.LiftMultiplier);
        Assert.Equal(0.015, config.LiftDragMultiplier);
        Assert.Equal(18, config.BodyLiftMultiplier);
        Assert.Equal(0.002, config.PartRBMassMin);

        // §1.4.2 the seven DRAG_* curves — all 4-field in the reference file, non-empty.
        AssertNonEmpty(config.DragTip, 4);
        AssertNonEmpty(config.DragSurface, 7);
        AssertNonEmpty(config.DragTail, 6);
        AssertNonEmpty(config.DragMultiplierCurve, 8);
        AssertNonEmpty(config.DragCd, 8);
        AssertNonEmpty(config.DragCdPower, 4);
        AssertNonEmpty(config.DragPseudoReynolds, 10);

        // §1.4.3 the four named LIFTING_SURFACE_CURVES sets.
        Assert.Equal(4, config.LiftingSurfaceCurves.Count);
        foreach (var expectedName in new[] { "Default", "BodyLift", "CapsuleBottom", "SpeedBrake" })
        {
            Assert.True(
                config.LiftingSurfaceCurves.TryGetValue(expectedName, out var set),
                $"Missing LIFTING_SURFACE set '{expectedName}'.");
            Assert.NotEmpty(set!.Lift);
            Assert.NotEmpty(set.LiftMach);
            Assert.NotEmpty(set.Drag);
            Assert.NotEmpty(set.DragMach);
        }

        // Every keyframe in every curve/set parsed with 4 explicit fields in the reference file.
        var allCurves = new List<IReadOnlyList<Keyframe>>
        {
            config.DragTip, config.DragSurface, config.DragTail, config.DragMultiplierCurve,
            config.DragCd, config.DragCdPower, config.DragPseudoReynolds,
        };
        foreach (var set in config.LiftingSurfaceCurves.Values)
        {
            allCurves.Add(set.Lift);
            allCurves.Add(set.LiftMach);
            allCurves.Add(set.Drag);
            allCurves.Add(set.DragMach);
        }

        var totalKeyframes = allCurves.Sum(c => c.Count);
        var explicitKeyframes = allCurves.Sum(c => c.Count(k => k.TangentsExplicit));
        Assert.Equal(totalKeyframes, explicitKeyframes); // "N of M": all keyframes are 4-field here.

        // Merged from Real_PhysicsCfg_BodyLift_set_is_the_curve_body_lift_reads_plan_120 (same file, same config):
        // the BodyLift set is the curve the body-lift reads (plan 120).
        var bodyLift = config.LiftingSurfaceCurves["BodyLift"];
        // lift (in sin AoA): 0 at 0, peak 1 at 0.7071068 (45 degrees), 0 at 1 (90 degrees).
        Assert.Equal(0, bodyLift.Lift[0].Value, 9);
        Assert.Equal(1, bodyLift.Lift.Single(k => System.Math.Abs(k.Time - 0.7071068) < 1e-6).Value, 9);
        Assert.Equal(0, bodyLift.Lift[^1].Value, 9);
        Assert.Equal(1, bodyLift.Lift[^1].Time, 9);
        // liftMach: 0.167 up to Mach 0.8, 0.125 at Mach 1, 0.0625 at Mach 5.
        Assert.Equal(0.167, bodyLift.LiftMach.Single(k => System.Math.Abs(k.Time - 0.8) < 1e-9).Value, 9);
        Assert.Equal(0.125, bodyLift.LiftMach.Single(k => System.Math.Abs(k.Time - 1.0) < 1e-9).Value, 9);
        Assert.Equal(0.0625, bodyLift.LiftMach.Single(k => System.Math.Abs(k.Time - 5.0) < 1e-9).Value, 9);
        // drag and dragMach are a single zero key: no induced drag.
        Assert.All(bodyLift.Drag, k => Assert.Equal(0, k.Value, 12));
        Assert.All(bodyLift.DragMach, k => Assert.Equal(0, k.Value, 12));

        // §2.7 thermal configuration — exact values from Physics.cfg (plan 070 §B).
        Assert.Equal(21, config.MachTemperatureScalar);
        Assert.Equal(0.75, config.MachTemperatureVelocityExponent);
        Assert.Equal(100, config.ThermalMaxIntegrationWarp);
        Assert.Equal(0.003, config.AnalyticLerpRateSkin);
    }

    [Fact]
    public void Thermal_values_parse_and_default()
    {
        // Verify that the thermal keys are read when present and default correctly when absent.
        var minimalConfig = PhysicsConfig.Parse("""
            dragMultiplier = 1
            dragCubeMultiplier = 1
            angularDragMultiplier = 1
            liftMultiplier = 1
            liftDragMultiplier = 1
            bodyLiftMultiplier = 1
            partRBMassMin = 1
            DRAG_TIP { }
            DRAG_SURFACE { }
            DRAG_TAIL { }
            DRAG_MULTIPLIER { }
            DRAG_CD { }
            DRAG_CD_POWER { }
            DRAG_PSEUDOREYNOLDS { }
            LIFTING_SURFACE_CURVES
            {
                LIFTING_SURFACE
                {
                    name = Default
                    lift { }
                    liftMach { }
                    drag { }
                    dragMach { }
                }
            }
            """);

        // Defaults should be applied.
        Assert.Equal(21, minimalConfig.MachTemperatureScalar);
        Assert.Equal(0.75, minimalConfig.MachTemperatureVelocityExponent);
        Assert.Equal(100, minimalConfig.ThermalMaxIntegrationWarp);
        Assert.Equal(0.003, minimalConfig.AnalyticLerpRateSkin);
    }

    private static void AssertNonEmpty(IReadOnlyList<Keyframe> curve, int expectedCount)
    {
        Assert.Equal(expectedCount, curve.Count);
    }
}
