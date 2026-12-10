// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for wheel module parsing (plan 039a, extended in plan 068).
/// Includes both unit tests and corpus-backed measurement tests.
/// </summary>
public class WheelPartDataTests
{
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_every_stock_wheel_part_has_a_finite_positive_radius()
    {
        var root = KspCorpus.InstallRootRequired;
        var (cat, _) = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData"));
        var wheels = 0;
        foreach (var part in cat.Parts)
            if (WheelPartData.TryParseWheel(part, out var spec))
            {
                wheels++;
                Assert.True(double.IsFinite(spec.RadiusMetres) && spec.RadiusMetres > 0.0, part.Name + " radius " + spec.RadiusMetres);
            }
        Assert.True(wheels > 5, "wheel parts found: " + wheels);
    }

    [Fact]
    public void TryParseWheel_single_wheel_module()
    {
        var text = @"
PART
{
    name = testWheel
    mass = 0.5
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.5
        wheelTransformName = Wheel
        wheelType = MOTORIZED
        mass = 0.2
    }
    MODULE
    {
        name = ModuleWheelSuspension
        springRatio = 28
        damperRatio = 2.0
        suspensionDistance = 0.2
        maximumLoad = 10.0
        suspensionTransformName = suspensionPivot
    }
    MODULE
    {
        name = ModuleWheelMotor
        wheelSpeedMax = 20
    }
    MODULE
    {
        name = ModuleWheelBrakes
        maxBrakeTorque = 2.0
    }
    MODULE
    {
        name = ModuleWheelSteering
        steeringRange = 25
        caliperTransformName = SteeringPivot
    }
}";
        var def = PartDefinition.Parse(text);
        var found = WheelPartData.TryParseWheel(def, out var spec);

        Assert.True(found);
        Assert.NotNull(spec);
        Assert.Equal("Wheel", spec!.WheelName);
        Assert.Equal(0.5, spec.RadiusMetres);
        Assert.Equal(28.0, spec.SpringRatio);
        Assert.Equal(2.0, spec.DamperRatio);
        Assert.Equal(0.2, spec.SuspensionDistanceMetres);
        Assert.Equal(10.0, spec.MaximumLoadTonnes);
        Assert.Equal(98100.0, spec.MaximumLoadNewtons, precision: 0); // 10 * 1000 * 9.81
        Assert.Equal(2.0, spec.MaxBrakeTorque);
        Assert.Equal(25.0, spec.SteeringRangeDegreesOrZero);
        Assert.Equal(20.0, spec.WheelSpeedMax);
        Assert.True(spec.HasMotor);
        Assert.Equal(WheelKind.Motorized, spec.Kind);
        Assert.False(spec.KindIsFallback);
        Assert.True(spec.HasBrakes);
        Assert.False(spec.Deployable);
        Assert.Equal("suspensionPivot", spec.SuspensionTransformName);
        Assert.Equal("SteeringPivot", spec.SteeringTransformName);
    }

    [Fact]
    public void TryParseWheel_no_module_returns_false()
    {
        var text = @"
PART
{
    name = plainPart
    mass = 1.0
}";
        var def = PartDefinition.Parse(text);
        var found = WheelPartData.TryParseWheel(def, out var spec);

        Assert.False(found);
    }

    [Fact]
    public void TryParseWheel_large_wheel_motor_steering()
    {
        // ModuleWheelMotorSteering combines motor and steering (like the XL3 wheel)
        var text = @"
PART
{
    name = largeWheel
    mass = 1.0
    MODULE
    {
        name = ModuleWheelBase
        radius = 1.0
        wheelTransformName = BigWheel
        wheelType = MOTORIZED
    }
    MODULE
    {
        name = ModuleWheelSuspension
        springRatio = 44
        damperRatio = 1.0
        suspensionDistance = 0.25
        maximumLoad = 60.0
    }
    MODULE
    {
        name = ModuleWheelMotorSteering
        wheelSpeedMax = 14
    }
    MODULE
    {
        name = ModuleWheelBrakes
        maxBrakeTorque = 30
    }
}";
        var def = PartDefinition.Parse(text);
        var found = WheelPartData.TryParseWheel(def, out var spec);

        Assert.True(found);
        Assert.NotNull(spec);
        Assert.Equal(1.0, spec!.RadiusMetres);
        Assert.Equal(44.0, spec.SpringRatio);
        Assert.Equal(1.0, spec.DamperRatio);
        Assert.Equal(0.25, spec.SuspensionDistanceMetres);
        Assert.Equal(60.0, spec.MaximumLoadTonnes);
        Assert.Equal(30.0, spec.MaxBrakeTorque);
        Assert.Equal(0.0, spec.SteeringRangeDegreesOrZero); // Not specified with ModuleWheelMotorSteering
        Assert.Equal(14.0, spec.WheelSpeedMax);
        Assert.True(spec.HasMotor);
        Assert.Equal(WheelKind.Motorized, spec.Kind);
        Assert.True(spec.HasBrakes);
    }

    [Fact]
    public void TryParseWheel_missing_suspension_uses_defaults()
    {
        var text = @"
PART
{
    name = simpleWheel
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.3
        wheelTransformName = wheel
        wheelType = FREE
    }
    MODULE
    {
        name = ModuleWheelMotor
        wheelSpeedMax = 15
    }
}";
        var def = PartDefinition.Parse(text);
        var found = WheelPartData.TryParseWheel(def, out var spec);

        Assert.True(found);
        Assert.NotNull(spec);
        // Uses defaults when suspension module is absent
        Assert.Equal(28.0, spec!.SpringRatio);
        Assert.Equal(2.0, spec.DamperRatio);
        Assert.Equal(0.2, spec.SuspensionDistanceMetres);
        Assert.Equal(10.0, spec.MaximumLoadTonnes);
        Assert.Equal(WheelKind.Free, spec.Kind);
        Assert.False(spec.KindIsFallback);
    }

    // ── New tests for plan 068 wheel kind and flags ────────────────

    [Fact]
    public void TryParseWheel_free_and_leg_kinds_unknown_or_missing_wheeltype_falls_back_to_free()
    {
        var free = PartDefinition.Parse(@"
PART
{
    name = freeWheel
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.5
        wheelTransformName = wheel
        wheelType = FREE
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 10.0
        suspensionDistance = 0.2
    }
}");
        Assert.True(WheelPartData.TryParseWheel(free, out var freeSpec));
        Assert.Equal(WheelKind.Free, freeSpec!.Kind);
        Assert.False(freeSpec.KindIsFallback);

        var leg = PartDefinition.Parse(@"
PART
{
    name = landingLeg
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.1
        wheelTransformName = wheel
        wheelType = LEG
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 20.0
        suspensionDistance = 0.75
    }
}");
        Assert.True(WheelPartData.TryParseWheel(leg, out var legSpec));
        Assert.Equal(WheelKind.Leg, legSpec!.Kind);
        Assert.False(legSpec.KindIsFallback);

        // A missing or unknown wheelType defaults to free, and says it is a fallback.
        var missing = PartDefinition.Parse(@"
PART
{
    name = noTypeWheel
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.5
        wheelTransformName = wheel
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 10.0
        suspensionDistance = 0.2
    }
}");
        Assert.True(WheelPartData.TryParseWheel(missing, out var missingSpec));
        Assert.Equal(WheelKind.Free, missingSpec!.Kind);
        Assert.True(missingSpec.KindIsFallback);

        var unknown = PartDefinition.Parse(@"
PART
{
    name = unknownTypeWheel
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.5
        wheelTransformName = wheel
        wheelType = UNKNOWN
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 10.0
        suspensionDistance = 0.2
    }
}");
        Assert.True(WheelPartData.TryParseWheel(unknown, out var unknownSpec));
        Assert.Equal(WheelKind.Free, unknownSpec!.Kind);
        Assert.True(unknownSpec.KindIsFallback);
    }

    [Fact]
    public void TryParseWheel_brakes_and_deployment_flags_follow_their_modules()
    {
        var brakes = PartDefinition.Parse(@"
PART
{
    name = brakeWheel
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.5
        wheelTransformName = wheel
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 10.0
        suspensionDistance = 0.2
    }
    MODULE
    {
        name = ModuleWheelBrakes
        maxBrakeTorque = 5.0
    }
}");
        Assert.True(WheelPartData.TryParseWheel(brakes, out var braked));
        Assert.True(braked!.HasBrakes);

        var noBrakes = PartDefinition.Parse(@"
PART
{
    name = noBrakeWheel
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.5
        wheelTransformName = wheel
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 10.0
        suspensionDistance = 0.2
    }
}");
        Assert.True(WheelPartData.TryParseWheel(noBrakes, out var unbraked));
        Assert.False(unbraked!.HasBrakes);

        var deployable = PartDefinition.Parse(@"
PART
{
    name = deployableLeg
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.1
        wheelTransformName = wheel
        wheelType = LEG
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 20.0
        suspensionDistance = 0.75
    }
    MODULE
    {
        name = ModuleWheelDeployment
        animationTrfName = legAnimation
    }
}");
        Assert.True(WheelPartData.TryParseWheel(deployable, out var deploys));
        Assert.True(deploys!.Deployable);

        var fixedWheel = PartDefinition.Parse(@"
PART
{
    name = fixedWheel
    MODULE
    {
        name = ModuleWheelBase
        radius = 0.5
        wheelTransformName = wheel
    }
    MODULE
    {
        name = ModuleWheelSuspension
        maximumLoad = 10.0
        suspensionDistance = 0.2
    }
}");
        Assert.True(WheelPartData.TryParseWheel(fixedWheel, out var fixedSpec));
        Assert.False(fixedSpec!.Deployable);
    }

    // ── Corpus-backed measurement tests (plan 039a/068, Block 1) ────────────────

    /// <summary>
    /// Parse every wheel part in the corpus and report success count (N of N).
    /// Corpus-backed: skips when no reference install is present.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void CorpusWheelParts_AllParsableWithoutException()
    {
        var dataDirectory = KspCorpus.KspDataDirectory;
        if (dataDirectory == null)
            return; // Corpus not available, skip this test.

        var installRoot = KspCorpus.InstallRootRequired;

        var gameDataPath = Path.Combine(installRoot, "GameData");
        if (!Directory.Exists(gameDataPath))
            return;

        int successCount = 0;
        var index = PartConfigIndex.BuildFromGameData(gameDataPath, out _);

        // Try to parse every part definition; count how many have wheels.
        foreach (var entry in index.Entries.Values)
        {
            // Extract PART nodes from the config file
            foreach (var node in entry.File.Nodes)
            {
                if (!PartDefinition.TryParse(node, out var partDef) || partDef == null)
                    continue;

                if (WheelPartData.TryParseWheel(partDef, out var spec))
                {
                    successCount++;
                    // Spot-check: every parsed wheel should have positive values.
                    Assert.True(spec!.RadiusMetres > 0, $"Wheel {spec.WheelName} has invalid radius");
                    Assert.True(spec.SpringRatio > 0, $"Wheel {spec.WheelName} has invalid spring ratio");
                    Assert.True(spec.SuspensionDistanceMetres > 0, $"Wheel {spec.WheelName} has invalid suspension distance");
                }
            }
        }

        // Report the denominator as per docs/05-reverse-engineering-method.md
        // The corpus has 13 stock wheel/leg parts per plan 068.
        Assert.True(successCount >= 5, $"Expected to parse at least 5 wheel parts, got {successCount} of {index.Entries.Count} total parts");
    }

    /// <summary>
    /// Parse every wheel part in the corpus and count by kind (plan 068, Block 1).
    /// Expected result: Motorized 4, Free 6, Leg 3, fallback 0 of 13.
    /// Corpus-backed: skips when no reference install is present.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void CorpusWheelParts_CountByKind()
    {
        var dataDirectory = KspCorpus.KspDataDirectory;
        if (dataDirectory == null)
            return; // Corpus not available, skip this test.

        var installRoot = KspCorpus.InstallRootRequired;

        var gameDataPath = Path.Combine(installRoot, "GameData");
        if (!Directory.Exists(gameDataPath))
            return;

        int motorizedCount = 0;
        int freeCount = 0;
        int legCount = 0;
        int fallbackCount = 0;
        int totalCount = 0;

        var index = PartConfigIndex.BuildFromGameData(gameDataPath, out _);

        // Count wheel kinds in the stock parts folder only (plan 068 corpus definition).
        // Filter to the stock parts folder to exclude expansion packs.
        foreach (var entry in index.Entries.Values)
        {
            // Skip entries outside the stock parts folder
            if (!entry.Path.Contains(Path.Combine("Squad", "Parts"), StringComparison.OrdinalIgnoreCase))
                continue;

            // Extract PART nodes from the config file
            foreach (var node in entry.File.Nodes)
            {
                if (!PartDefinition.TryParse(node, out var partDef) || partDef == null)
                    continue;

                if (WheelPartData.TryParseWheel(partDef, out var spec))
                {
                    totalCount++;
                    switch (spec!.Kind)
                    {
                        case WheelKind.Motorized:
                            motorizedCount++;
                            break;
                        case WheelKind.Free:
                            freeCount++;
                            break;
                        case WheelKind.Leg:
                            legCount++;
                            break;
                    }

                    if (spec.KindIsFallback)
                        fallbackCount++;
                }
            }
        }

        // Report counts via test output: "Motorized 4, Free 6, Leg 3, fallback 0 of 13"
        var report = $"Motorized {motorizedCount}, Free {freeCount}, Leg {legCount}, fallback {fallbackCount} of {totalCount}";
        System.Diagnostics.Debug.WriteLine(report);

        Assert.Equal(4, motorizedCount);
        Assert.Equal(6, freeCount);
        Assert.Equal(3, legCount);
        Assert.Equal(0, fallbackCount);
        Assert.Equal(13, totalCount);
    }

    /// <summary>
    /// Plan 068: the motor torque curve and the low-slip friction are read from the corpus. The
    /// 3-field key (<c>10  0.66 0</c> after comment stripping) must parse as (10, 0.66).
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void CorpusRoverWheel_TorqueCurveAndAdherentFriction()
    {
        var root = KspCorpus.InstallRootRequired;
        var index = PartConfigIndex.BuildFromGameData(Path.Combine(root, "GameData"), out _);
        WheelSpec? found = null;
        foreach (var entry in index.Entries.Values)
            foreach (var node in entry.File.Nodes)
                if (PartDefinition.TryParse(node, out var def) && def != null && def.JoinKey == "roverWheel1"
                    && WheelPartData.TryParseWheel(def, out var spec))
                    found = spec;

        Assert.NotNull(found);
        Assert.Equal(42.0, found!.WheelSpeedMax, 9);
        Assert.Equal(0.3, found.FrictionAdherent!.Value, 9);
        Assert.NotNull(found.TorqueCurve);
        Assert.Equal(4, found.TorqueCurve!.Count);
        Assert.Equal(0.0, found.TorqueCurve[0].Time, 9);
        Assert.Equal(1.0, found.TorqueCurve[0].Value, 9);
        Assert.Equal(10.0, found.TorqueCurve[1].Time, 9);
        Assert.Equal(0.66, found.TorqueCurve[1].Value, 9);
        Assert.Equal(34.0, found.TorqueCurve[3].Time, 9);
    }

    /// <summary>
    /// Verify that BuildByPartName correctly indexes wheel data by part name.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void BuildByPartName_IndexesWheelsByPartName()
    {
        var dataDirectory = KspCorpus.KspDataDirectory;
        if (dataDirectory == null)
            return; // Corpus not available, skip this test.

        var installRoot = KspCorpus.InstallRootRequired;

        var gameDataPath = Path.Combine(installRoot, "GameData");
        if (!Directory.Exists(gameDataPath))
            return;

        var index = PartConfigIndex.BuildFromGameData(gameDataPath, out _);
        var partDefs = new List<PartDefinition>();

        // Extract all PART definitions from the index
        foreach (var entry in index.Entries.Values)
        {
            foreach (var node in entry.File.Nodes)
            {
                if (PartDefinition.TryParse(node, out var partDef) && partDef != null)
                    partDefs.Add(partDef);
            }
        }

        var wheelsByName = WheelPartData.BuildByPartName(partDefs);

        // Verify that the index is non-empty and contains expected parts.
        Assert.NotEmpty(wheelsByName);

        // All keyed parts should actually have wheels.
        foreach (var (name, spec) in wheelsByName)
        {
            Assert.NotNull(spec);
            Assert.True(spec!.RadiusMetres > 0);
            Assert.True(spec.SpringRatio > 0);
        }
    }
}
