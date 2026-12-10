// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 074 Block B: deploy animation spec parsing and curve target kind.
/// </summary>
public class DeployAnimationDataTests
{
    private readonly ITestOutputHelper _out;
    public DeployAnimationDataTests(ITestOutputHelper o) => _out = o;

    // ── Curve target kind ──────────────────────────────────────────

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Curve_target_kind_is_read_from_mu()
    {
        var root = KspCorpus.InstallRootRequired;

        var path = Path.Combine(root, "GameData", "Squad", "Parts", "Electrical",
            "1x6SolarPanels", "model.mu");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var extract = InstallCache.MuExtract(path);
        Assert.NotEmpty(extract.Animations);

        var kinds = new HashSet<AnimationCurveKind>();
        foreach (var anim in extract.Animations)
        foreach (var clip in anim.Clips)
        foreach (var curve in clip.Curves)
            kinds.Add(curve.Kind);

        // A solar panel deploy clip should have at least transform curves.
        Assert.Contains(AnimationCurveKind.Transform, kinds);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Curve_kind_partition_matches_corpus_expectation()
    {
        var root = KspCorpus.InstallRootRequired;

        var gameData = Path.Combine(root, "GameData");
        int totalTransform = 0, totalMaterial = 0, totalComponent = 0;
        foreach (var f in Directory.GetFiles(gameData, "*.mu", SearchOption.AllDirectories))
        {
            ModelExtract ex;
            try { ex = InstallCache.MuExtract(f); } catch { continue; }
            foreach (var anim in ex.Animations)
            foreach (var clip in anim.Clips)
            foreach (var curve in clip.Curves)
            {
                switch (curve.Kind)
                {
                    case AnimationCurveKind.Transform: totalTransform++; break;
                    case AnimationCurveKind.Material: totalMaterial++; break;
                    case AnimationCurveKind.Component: totalComponent++; break;
                }
            }
        }

        // docs/21 §1.1: 12,619 transform, 449 material, 30 component = 13,098 total.
        Assert.Equal(12619, totalTransform);
        Assert.Equal(449, totalMaterial);
        Assert.Equal(30, totalComponent);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Byte_consumption_unchanged_after_kind_read()
    {
        var root = KspCorpus.InstallRootRequired;

        var gameData = Path.Combine(root, "GameData");
        int filesChecked = 0;
        foreach (var f in Directory.GetFiles(gameData, "*.mu", SearchOption.AllDirectories))
        {
            var walk = MuReader.ReadFile(f);
            if (!walk.ByteExact) continue;

            ModelExtract extract;
            try { extract = InstallCache.MuExtract(f); } catch { continue; }

            Assert.Equal(walk.AnimationCount, extract.Animations.Count);
            filesChecked++;
        }
        Assert.True(filesChecked > 100, "should check many files");
        _out.WriteLine($"Checked {filesChecked} byte-exact files");
    }

    // ── Owner path ─────────────────────────────────────────────────

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Owner_path_is_recorded_for_nested_animated_objects()
    {
        var root = KspCorpus.InstallRootRequired;

        var path = Path.Combine(root, "GameData", "Squad", "Parts", "Utility",
            "commsAntennaDTS-M1", "mediumDishAntenna.mu");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var extract = InstallCache.MuExtract(path);
        Assert.NotEmpty(extract.Animations);

        var hasNestedOwner = false;
        foreach (var anim in extract.Animations)
        {
            if (!string.IsNullOrEmpty(anim.OwnerPath) && anim.OwnerPath.Contains('/'))
            {
                hasNestedOwner = true;
                _out.WriteLine($"Owner path: {anim.OwnerPath}");
            }
        }
        Assert.True(hasNestedOwner, "mediumDishAntenna should have a nested animation owner");
    }

    // ── Deploy animation spec parsing ──────────────────────────────

    private static PartDefinition MakePart(string cfg)
    {
        return PartDefinition.Parse(cfg);
    }

    [Fact]
    public void Spec_parsed_for_solar_panel_with_animationName()
    {
        var part = MakePart(@"
PART {
    name = testPanel
    MODULE {
        name = ModuleDeployableSolarPanel
        animationName = Deploy
        chargeRate = 1.0
        isTracking = True
    }
}");
        Assert.True(DeployAnimationData.TryParse(part, out var spec));
        Assert.NotNull(spec);
        Assert.Equal("Deploy", spec.Value.ClipName);
        Assert.False(spec.Value.IsWheelDeployment);
        Assert.Equal(1.0, spec.Value.DeployedPosition);
        Assert.True(spec.Value.TracksSun);
    }

    [Fact]
    public void Spec_absent_for_static_panel_plain_part_empty_clip_name_and_animate_without_name()
    {
        var staticPanel = MakePart(@"
PART {
    name = staticPanel
    MODULE {
        name = ModuleDeployableSolarPanel
        chargeRate = 0.5
    }
}");
        Assert.False(DeployAnimationData.TryParse(staticPanel, out _));

        var plainPart = MakePart(@"
PART {
    name = plainPart
    MODULE {
        name = ModuleEngines
    }
}");
        Assert.False(DeployAnimationData.TryParse(plainPart, out _));

        var emptyClip = MakePart(@"
PART {
    name = testPanel
    MODULE {
        name = ModuleDeployableSolarPanel
        animationName =
        chargeRate = 1.0
    }
}");
        Assert.False(DeployAnimationData.TryParse(emptyClip, out _));

        var animateNoName = MakePart(@"PART
{
	name = p
	MODULE
	{
		name = ModuleAnimateGeneric
	}
}");
        Assert.False(DeployAnimationData.TryParse(animateNoName, out _));
    }

    [Fact]
    public void Spec_parsed_for_wheel_deployment_at_deployedPosition_1_and_0()
    {
        var legPart = MakePart(@"
PART {
    name = testLeg
    MODULE {
        name = ModuleWheelDeployment
        animationStateName = Deploy
        animationTrfName = legPivot
        deployedPosition = 1
    }
}");
        Assert.True(DeployAnimationData.TryParse(legPart, out var leg));
        Assert.NotNull(leg);
        Assert.Equal("Deploy", leg.Value.ClipName);
        Assert.Equal("legPivot", leg.Value.AnchorTransformName);
        Assert.Equal(1.0, leg.Value.DeployedPosition);
        Assert.True(leg.Value.IsWheelDeployment);
        Assert.False(leg.Value.TracksSun);

        var wheelPart = MakePart(@"
PART {
    name = testWheel
    MODULE {
        name = ModuleWheelDeployment
        animationStateName = RoverWheel_Stow
        animationTrfName = wheelPivot
        deployedPosition = 0
    }
}");
        Assert.True(DeployAnimationData.TryParse(wheelPart, out var wheel));
        Assert.NotNull(wheel);
        Assert.Equal("RoverWheel_Stow", wheel.Value.ClipName);
        Assert.Equal(0.0, wheel.Value.DeployedPosition);
        Assert.True(wheel.Value.IsWheelDeployment);
    }

    [Fact]
    public void Spec_parsed_for_antenna_no_tracking()
    {
        var part = MakePart(@"
PART {
    name = testAntenna
    MODULE {
        name = ModuleDeployableAntenna
        animationName = Extend
        isTracking = false
    }
}");
        Assert.True(DeployAnimationData.TryParse(part, out var spec));
        Assert.NotNull(spec);
        Assert.Equal("Extend", spec.Value.ClipName);
        Assert.False(spec.Value.TracksSun);
    }

    [Fact]
    public void Spec_parsed_for_radiator_with_tracking_speed()
    {
        var part = MakePart(@"
PART {
    name = testRadiator
    MODULE {
        name = ModuleDeployableRadiator
        animationName = Deploy
        trackingSpeed = 0.1
    }
}");
        Assert.True(DeployAnimationData.TryParse(part, out var spec));
        Assert.NotNull(spec);
        Assert.True(spec.Value.TracksSun);
        Assert.Equal(0.1, spec.Value.TrackingSpeed);
    }

    [Fact]
    public void Spec_pivot_name_is_recorded_when_present_and_null_when_absent()
    {
        var withPivot = MakePart(@"
PART {
    name = testRadiator
    MODULE {
        name = ModuleDeployableRadiator
        animationName = Deploy
        pivotName = rotPivot
        trackingSpeed = 0.1
    }
}");
        Assert.True(DeployAnimationData.TryParse(withPivot, out var spec));
        Assert.Equal("rotPivot", spec!.Value.PivotName);

        var withoutPivot = MakePart(@"
PART {
    name = testPanel
    MODULE {
        name = ModuleDeployableSolarPanel
        animationName = Deploy
    }
}");
        Assert.True(DeployAnimationData.TryParse(withoutPivot, out var bare));
        Assert.Null(bare!.Value.PivotName);
    }

    [Fact]
    public void Spec_read_for_animate_generic_maps_fraction_straight_to_clip_time()
    {
        var part = MakePart(@"
PART {
    name = testBay
    MODULE {
        name = ModuleAnimateGeneric
        animationName = Open
        closedPosition = 1
    }
}");
        Assert.True(DeployAnimationData.TryParse(part, out var spec));
        Assert.Equal("Open", spec!.Value.ClipName);
        Assert.Equal(1.0, spec.Value.DeployedPosition);
        Assert.False(spec.Value.TracksSun);
        Assert.False(spec.Value.IsWheelDeployment);
        Assert.Null(spec.Value.AnchorTransformName);
    }

    [Fact]
    public void BuildByPartName_returns_correct_count()
    {
        var parts = new List<PartDefinition>
        {
            MakePart("PART\n{\n\tname = p1\n\tMODULE\n\t{\n\t\tname = ModuleDeployableSolarPanel\n\t\tanimationName = Deploy\n\t\tchargeRate = 1\n\t}\n}"),
            MakePart("PART\n{\n\tname = p2\n\tMODULE\n\t{\n\t\tname = ModuleEngines\n\t}\n}"),
            MakePart("PART\n{\n\tname = p3\n\tMODULE\n\t{\n\t\tname = ModuleDeployableAntenna\n\t\tanimationName = Extend\n\t}\n}"),
        };
        var byName = DeployAnimationData.BuildByPartName(parts);
        Assert.Equal(2, byName.Count);
        Assert.True(byName.ContainsKey("p1"));
        Assert.True(byName.ContainsKey("p3"));
        Assert.False(byName.ContainsKey("p2"));
    }
}
