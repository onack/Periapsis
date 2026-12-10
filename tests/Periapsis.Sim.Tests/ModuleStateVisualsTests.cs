// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Data.Parts.Modules;
using Periapsis.Data.Tests;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1447 (rest of F5 of plan 1387): <c>ModuleRCSEmissive</c>, <c>ModuleAdvancedLookAtConstraint</c>, the colour animator's own <c>animRate</c> and a deployable engine's clip-length run time.
/// </summary>
public class ModuleStateVisualsTests
{
    private readonly ITestOutputHelper _out;

    public ModuleStateVisualsTests(ITestOutputHelper output) => _out = output;

    private const string RcsPartText = """
        PART
        {
            name = test.rcsblock
            title = Test RCS block
            category = Utility
            mass = 0.1
            MODULE
            {
                name = ModuleRCSFX
                thrusterTransformName = thrustVector
                thrusterPower = 0.15
            }
            MODULE
            {
                name = ModuleRCSEmissive
                alphaCurve
                {
                    key = 0 0.0 0 0
                    key = 0.15 1.0 0 0
                }
            }
        }
        """;

    private const string LookPartText = """
        PART
        {
            name = test.lookengine
            title = Test look engine
            category = Engine
            mass = 1
            MODULE
            {
                name = ModuleAdvancedLookAtConstraint
                CONSTRAINLOOKFX
                {
                    targetName = Upper
                    rotatorsName = Lower
                }
                CONSTRAINLOOKFX
                {
                    targetName = Lower
                    rotatorsName = Upper
                }
            }
        }
        """;

    private const string AnimatorPartText = """
        PART
        {
            name = test.animator
            title = Test animator
            category = Utility
            mass = 0.1
            MODULE
            {
                name = ModuleSystemHeatColorAnimator
                moduleID = heat
                animRate = 0.5
                redCurve
                {
                    key = 0 0 1 1
                    key = 1 1 1 1
                }
            }
        }
        """;

    private const string PluralRenderersPartText = """
        PART
        {
            name = test.plural
            title = Test plural renderers
            category = Propulsion
            mass = 0.1
            MODULE
            {
                name = FXModuleThrottleEffects
                fxModuleNames = throttleColor
                dependOnThrottle = true
            }
            MODULE
            {
                name = ModuleColorChanger
                moduleID = throttleColor
                shaderProperty = _TintColor
                includedRenderers = EngineCoreGlow, EngineCoreGlow2
                excludedRenderers = ServiceBay
                redCurve
                {
                    key = 0 0
                    key = 1 1
                }
            }
        }
        """;

    /// <summary>
    /// Plan 1472: a colour changer's renderer filter under the plural keys (<c>includedRenderers</c>, a comma-separated list; 22 files of the modded copy, the ReStock+ Pug's among them) filters like the
    /// singular one. Unread, the Pug's throttle glow on <c>EngineCoreGlow</c> coloured every surface and turned its plain shroud into an additive black plane (invisible).
    /// </summary>
    private const string TransformListPartText = """
        PART
        {
            name = test.heatlist
            title = Test transform list
            category = Utility
            mass = 0.1
            MODULE
            {
                name = ModuleSystemHeatColorAnimator
                moduleID = wasteColor
                includedTransformList = WasteLights,WasteLightsGlow
                shaderProperty = _TintColor
                redCurve
                {
                    key = 0 0
                    key = 1 1
                }
            }
        }
        """;

    /// <summary>
    /// Plan 1530: SystemHeat's colour animator names its filter <c>includedTransformList</c>. Unread, the colour filtered nothing and the Near Future nuclear fuel containers' hull became an
    /// additive black surface (drawn pure black in the catalogue).
    /// </summary>
    private const string ColourChangerPartText = """
        PART
        {
            name = test.cabin
            title = Test cabin
            category = Pods
            mass = 1
            MODULE
            {
                name = ModuleAdvancedColorChanger
                moduleID = windowEmissive
                shaderProperty = _EmissiveColor
                animRate = 0.8
                defaultActionGroup = Light
                redCurve
                {
                    key = 0 0 0 3
                    key = 1 1
                }
            }
        }
        """;

    [Fact]
    public void The_look_rotation_points_z_at_the_target_and_keeps_y_near_up()
    {
        Assert.True(LookAtRules.TryLookRotation(new Vec3(0, 0, 3), new Vec3(0, 1, 0), out var x, out var y, out var z));
        Assert.Equal(1.0, z.Z, 9);
        Assert.Equal(1.0, y.Y, 9);
        Assert.Equal(1.0, Vec3.Dot(Vec3.Cross(x, y), z), 9); // a proper rotation
        Assert.True(LookAtRules.TryLookRotation(new Vec3(2, 1, -1), new Vec3(0.3, 1, 0), out x, out y, out z));
        Assert.Equal(0.0, Vec3.Dot(x, y), 9);
        Assert.Equal(0.0, Vec3.Dot(y, z), 9);
        Assert.Equal(0.0, Vec3.Dot(x, z), 9);
        Assert.Equal(1.0, x.Magnitude, 9);
        Assert.True(Vec3.Dot(z, new Vec3(2, 1, -1).Normalized) > 0.999999);
        Assert.True(Vec3.Dot(y, new Vec3(0.3, 1, 0).Normalized) > 0.6);
        // forward parallel to up still gives a rotation; a zero direction gives none
        Assert.True(LookAtRules.TryLookRotation(new Vec3(0, 2, 0), new Vec3(0, 1, 0), out _, out _, out var zUp));
        Assert.Equal(1.0, zUp.Y, 9);
        Assert.False(LookAtRules.TryLookRotation(Vec3.Zero, new Vec3(0, 1, 0), out _, out _, out _));
    }

    private const string DeployEnginePartsText = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
        }

        PART
        {
            name = test.engine
            title = Test Deployable Engine
            category = Engine
            mass = 1.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 10
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 0.9
                }
                atmosphereCurve
                {
                    key = 0 300
                }
            }
            MODULE
            {
                name = ModuleDeployableEngine
                EngineAnimationName = ShroudOpen
                WaitForAnimation = 0.55
            }
            RESOURCE
            {
                name = LiquidFuel
                amount = 4000
                maxAmount = 4000
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    [Fact]
    public void An_rcs_blocks_thrust_fraction_is_a_module_scalar_of_its_part()
    {
        // The scalar is the largest duty of the part's nozzles: the session rule, from the thruster list and the duty arrays.
        var thrusters = new[]
        {
            new Periapsis.Sim.Physics.FlightControls.RcsThruster(Vec3.Zero, 1.0, 250.0, "MonoPropellant", PartInstanceId: "a"),
            new Periapsis.Sim.Physics.FlightControls.RcsThruster(Vec3.Zero, 1.0, 250.0, "MonoPropellant", PartInstanceId: "a"),
            new Periapsis.Sim.Physics.FlightControls.RcsThruster(Vec3.Zero, 1.0, 250.0, "MonoPropellant", PartInstanceId: "b"),
        };
        var duty = RcsPuffRules.CombineDuty(new[] { 0.2, 0.7, 0.0 }, new[] { 0.0, 0.1, 0.4 }, thrusters.Length);
        var largest = new Dictionary<string, double>();
        for (var i = 0; i < thrusters.Length; i++)
            largest[thrusters[i].PartInstanceId!] = largest.TryGetValue(thrusters[i].PartInstanceId!, out var d) ? System.Math.Max(d, duty[i]) : duty[i];
        Assert.Equal(0.7, largest["a"], 9);
        Assert.Equal(0.4, largest["b"], 9);

        // The deploy run takes the clip's length when it is known, and the default 4 s otherwise.
        Assert.Equal(0.5, ModuleEngineDeploy.Step(0.0, true, 1.0, 2.0), 9);
        Assert.Equal(0.1, ModuleEngineDeploy.Step(0.0, true, 1.0, 10.0), 9);
        Assert.Equal(0.25, ModuleEngineDeploy.Step(0.0, true, 1.0), 9); // the default 4 s
        Assert.Equal(0.25, ModuleEngineDeploy.Step(0.0, true, 1.0, 0.0), 9); // a clip of no length falls back to the default
    }
}
