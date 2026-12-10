// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Robotics;

namespace Periapsis.Data.Tests;

/// <summary>Plan 432, robotics step 1: the reader for the servo, rotor and controller modules and their joint geometry, proved on the whole install (each install-backed test returns early without one).</summary>
public sealed class Robotics432Tests
{
    private static PartCatalogue? Install()
    {
        var root = KspCorpus.InstallRoot;
        return root == null ? null : InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData")).Catalogue;
    }

    private static IEnumerable<PartDefinition> ServoParts(PartCatalogue catalogue) => catalogue.Parts.Where(p => p.Robotics?.Servo is not null);

    [Fact]
    public void A_hinge_text_part_reads_every_field_and_a_non_robotic_part_reads_null()
    {
        var hinge = PartDefinition.Parse("""
            PART
            {
                name = demoHinge
                mass = 0.1
                breakingForce = 200
                breakingTorque = 150
                MODULE
                {
                    name = ModuleRoboticServoHinge
                    servoTransformName = TopJoint
                    baseTransformName = BottomJoint
                    servoAttachNodes = top
                    servoSrfMeshNames = COL2
                    traverseVelocityLimits = 1, 180
                    hardMinMaxLimits = -90, 90
                    softMinMaxAngles = -80, 80
                    targetAngle = 10
                    maxMotorOutput = 200
                    driveSpringMutliplier = 100
                    driveDampingMutliplier = 20
                    efficiency = 0.75
                    baseResourceConsumptionRate = 0.02
                    referenceConsumptionVelocity = 180
                    RESOURCE { name = ElectricCharge
                        rate = 1 }
                    mainAxis = X
                    futureKey = 1
                }
            }
            """);
        var servo = hinge.Robotics!.Servo!;
        Assert.Equal(RoboticKind.Hinge, servo.Kind);
        Assert.Equal(new[] { "top" }, servo.ServoAttachNodes);
        Assert.Equal(-90.0, servo.HardMin);
        Assert.Equal(-80.0, servo.SoftMin);
        Assert.Equal(10.0, servo.Target);
        Assert.Equal(100.0, servo.SpringMultiplier);
        Assert.Equal(20.0, servo.DampingMultiplier);
        Assert.Equal("X", servo.MainAxis);
        Assert.Equal(200.0, hinge.Robotics.BreakingForce);
        Assert.Equal(150.0, hinge.Robotics.BreakingTorque);
        // A key the reader does not know is listed, not ignored.
        Assert.Equal(new[] { "ModuleRoboticServoHinge.futureKey" }, hinge.Robotics.UnknownKeys);
        // 180 deg/s at the reference speed: rate / efficiency plus the base rate.
        Assert.Equal(1.0 / 0.75 + 0.02, servo.ElectricChargeRate(180), 1e-9);
        Assert.Equal(0.02 + 0.5 / 0.75, servo.ElectricChargeRate(90), 1e-9);

        Assert.Null(PartDefinition.Parse("PART { name = plain\n mass = 1 }").Robotics);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_servo_rotor_and_the_controller_of_the_install_reads_with_no_unknown_key()
    {
        var catalogue = Install();
        if (catalogue == null)
            return;
        var servos = ServoParts(catalogue).ToList();
        var byKind = servos.GroupBy(p => p.Robotics!.Servo!.Kind).ToDictionary(g => g.Key, g => g.Count());
        // The census of the roadmap: 5 hinges, 4 pistons, 4 rotation servos, 6 rotors and 2 rotor engines (21 parts) and 1 controller.
        Assert.Equal(21, servos.Count);
        Assert.Equal(5, byKind[RoboticKind.Hinge]);
        Assert.Equal(4, byKind[RoboticKind.Piston]);
        Assert.Equal(4, byKind[RoboticKind.RotationServo]);
        Assert.Equal(8, byKind[RoboticKind.Rotor]);
        var controllers = catalogue.Parts.Where(p => p.Robotics?.Controller is not null).ToList();
        Assert.Single(controllers);
        Assert.Equal("controller1000", controllers[0].Name);
        Assert.Equal(0.1, controllers[0].Robotics!.Controller!.ElectricChargeRate, 1e-12);
        Assert.False(controllers[0].Robotics!.Controller!.MapActionsToSymmetryParts);

        var unknown = catalogue.Parts.Where(p => p.Robotics is not null).SelectMany(p => p.Robotics!.UnknownKeys.Select(k => p.Name + ": " + k)).ToList();
        Assert.True(unknown.Count == 0, "unknown keys: " + string.Join("; ", unknown));
        // Auto shift: 19 of 21 carry the rule, at 0 % and 5 % (the two rotor engines run on fuel and air, not charge, and have none).
        Assert.Equal(new[] { "RotorEngine_02", "RotorEngine_03" }, servos.Where(p => p.Robotics!.AutoShift is null).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.All(servos.Where(p => p.Robotics!.AutoShift is not null), p =>
        {
            var shift = p.Robotics!.AutoShift;
            Assert.NotNull(shift);
            Assert.Equal("ElectricCharge", shift!.AffectedResourceName);
            Assert.True(shift.UsesPercent);
            Assert.Equal(0.0, shift.ShutOffPercent, 1e-12);
            Assert.Equal(5.0, shift.StartUpPercent, 1e-12);
        });
        // Breaking limits: 21 of 21 read, all 200.
        Assert.All(servos, p =>
        {
            Assert.Equal(200.0, p.Robotics!.BreakingForce);
            Assert.Equal(200.0, p.Robotics.BreakingTorque);
        });
        AssertLimitsOrdered(catalogue);
        AssertAttachNodesResolve(catalogue);
        // Rotor engines carry the intake and the robotic-mode alternator; plain rotors do not.
        var engines = servos.Where(p => p.Robotics!.RotorEngine is not null).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "RotorEngine_02", "RotorEngine_03" }, engines);
        // Node sets: every rotor and rotor engine (8 of 8) has Double, Triple, Quad, Hex and Octo, with autostrut.
        var rotors = servos.Where(p => p.Robotics!.Servo!.Kind == RoboticKind.Rotor).ToList();
        Assert.All(rotors, p =>
        {
            var sets = p.Robotics!.NodeSets;
            Assert.NotNull(sets);
            Assert.True(sets!.Autostrut);
            Assert.Equal(new[] { 2, 3, 4, 6, 8 }, sets.Sets.Select(s => s.SetCount).ToArray());
            Assert.Equal(new[] { 1, 2, 3, 5, 7 }, sets.Sets.Select(s => s.Symmetry).ToArray());
        });
    }

    // Folded into Every_servo_rotor_and_the_controller_of_the_install_reads_with_no_unknown_key (plan 2218 merge).
    private static void AssertLimitsOrdered(PartCatalogue catalogue)
    {
        var checkedParts = 0;
        foreach (var part in ServoParts(catalogue))
        {
            var s = part.Robotics!.Servo!;
            Assert.True(s.TraverseMin <= s.TraverseMax, part.Name + " traverse");
            Assert.True(s.MaxMotorOutput > 0, part.Name + " motor output");
            if (s.Kind != RoboticKind.Rotor)
            {
                Assert.True(s.HardMin < s.HardMax, part.Name + " hard limits");
                Assert.True(s.SoftMin >= s.HardMin && s.SoftMax <= s.HardMax && s.SoftMin < s.SoftMax, part.Name + " soft limits inside hard");
                Assert.True(s.DefaultTarget >= s.SoftMin && s.DefaultTarget <= s.SoftMax, part.Name + " target inside soft limits");
            }
            else
            {
                Assert.Equal(460.0, s.RpmLimit);
                Assert.Equal(460.0, s.TraverseMax);
            }
            checkedParts++;
        }
        Assert.Equal(21, checkedParts);
    }

    // Folded into Every_servo_rotor_and_the_controller_of_the_install_reads_with_no_unknown_key (plan 2218 merge).
    private static void AssertAttachNodesResolve(PartCatalogue catalogue)
    {
        var names = 0;
        var unresolved = new List<string>();
        foreach (var part in ServoParts(catalogue))
        {
            var stack = part.GetAttachmentNodes().Select(n => n.Key).ToHashSet(StringComparer.Ordinal);
            var declared = part.SourceNode.Nodes.Where(n => n.Name == "NODE").Select(n => n.GetValues("name") is { Count: > 0 } v ? v[0].Trim() : "").ToHashSet(StringComparer.Ordinal);
            foreach (var name in part.Robotics!.Servo!.ServoAttachNodes)
            {
                names++;
                if (!stack.Contains("node_stack_" + name) && !declared.Contains(name))
                    unresolved.Add(part.Name + ":" + name);
            }
        }
        Assert.True(unresolved.Count == 0, $"{unresolved.Count} of {names} unresolved: " + string.Join(", ", unresolved));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Joint_geometry_reads_for_21_of_21_models_and_every_srf_mesh_name_is_found()
    {
        var root = KspCorpus.InstallRoot;
        var catalogue = Install();
        if (root == null || catalogue == null)
            return;
        var geometry = RoboticJointGeometry.BuildByPartName(catalogue.Parts.ToList(), root);
        var servos = ServoParts(catalogue).ToList();
        Assert.Equal(21, servos.Count(p => geometry.ContainsKey(p.JoinKey)));
        // 21 of 21 servo parts, 41 names in all: every one is an object of its model except COL1 on the four rotation servos (their model has COL2 under the base only).
        var missing = geometry.Values.Where(g => g.MissingNames.Count > 0).Select(g => g.PartName + ":" + string.Join("/", g.MissingNames)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "rotoServo_00:COL1", "rotoServo_02:COL1", "rotoServo_03:COL1", "rotoServo_04:COL1" }, missing);
        Assert.All(geometry.Values, g => Assert.Equal(1.0, g.Axis.Length, 1e-9));
        var sources = geometry.Values.GroupBy(g => g.AxisSource).ToDictionary(g => g.Key, g => g.Count());
        // hinge_03, hinge_03_s and hinge_04 give no mainAxis; the other 18 do.
        Assert.Equal(3, sources[RoboticAxisSource.NodeGeometry]);
        Assert.Equal(18, sources[RoboticAxisSource.Config]);
        // Every servo has a moving side with geometry, and a fixed side except the rotors and rotation servos (their base is the model's own).
        Assert.All(geometry.Values, g => Assert.NotEmpty(g.MovingBoxes));
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData("hinge_03")]
    [InlineData("hinge_03_s")]
    [InlineData("hinge_04")]
    public void The_node_derived_hinge_axis_turns_the_moving_node_into_the_straight_pose_at_zero_degrees(string partName)
    {
        var root = KspCorpus.InstallRoot;
        var catalogue = Install();
        if (root == null || catalogue == null || !catalogue.TryGet(partName, out var part) || part is null)
            return;
        var geometry = RoboticJointGeometry.BuildByPartName(new[] { part }, root)[part.JoinKey];
        var spec = part.Robotics!.Servo!;
        Assert.Equal(RoboticAxisSource.NodeGeometry, geometry.AxisSource);
        // Authored at 90 degrees (the config's target). Falsification of the axis and its sign [P]: turning the moving node by (0 - 90) degrees about the axis
        // makes its direction equal the fixed node's (the straight pose: both plates side by side, the drag cube "0" being a 3.75 m bar), and 180 makes them opposite (folded).
        var nodes = part.GetAttachmentNodes().ToDictionary(n => n.Key, StringComparer.Ordinal);
        var top = nodes["node_stack_top"];
        var bottom = nodes["node_stack_bottom"];
        var topDirection = new RoboticVector(top.DirX, top.DirY, top.DirZ);
        var bottomDirection = new RoboticVector(bottom.DirX, bottom.DirY, bottom.DirZ);
        RoboticVector Turn(RoboticVector v, double degrees)
        {
            var a = degrees * Math.PI / 180.0;
            var k = geometry.Axis;
            // Rodrigues.
            return v * Math.Cos(a) + RoboticVector.Cross(k, v) * Math.Sin(a) + k * (RoboticVector.Dot(k, v) * (1 - Math.Cos(a)));
        }
        // The file says the model is drawn at 90 degrees (modelInitialAngle), that the part launches there, and that it uses one drag cube per position.
        Assert.Equal(90.0, spec.ModelInitialAngle);
        Assert.Equal(90.0, spec.AuthoredCoordinate, 1e-9);
        Assert.Equal(90.0, spec.DefaultTarget, 1e-9);
        Assert.True(spec.UseMultipleDragCubes);
        Assert.NotNull(spec.ServoCoMOffset);
        var straight = Turn(topDirection, 0 - spec.AuthoredCoordinate);
        Assert.True((straight - bottomDirection).Length < 1e-6, $"{partName} at 0: {straight} vs {bottomDirection}");
        var folded = Turn(topDirection, 180 - spec.AuthoredCoordinate);
        Assert.True((folded + bottomDirection).Length < 1e-6, $"{partName} at 180: {folded} vs {bottomDirection}");
        // The moving node, turned to 0 about the pivot, lands on the line through the fixed node along the plate (same x as the fixed node, the plates side by side).
        var topPosition = new RoboticVector(top.PosX, top.PosY, top.PosZ);
        var moved = Turn(topPosition - geometry.Pivot, 0 - spec.AuthoredCoordinate) + geometry.Pivot;
        Assert.True(Math.Abs(moved.X - bottom.PosX) < 1e-6, $"{partName}: node x {moved.X} vs {bottom.PosX}");
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData("piston_01", 0.4)]
    [InlineData("piston_02", 0.2)]
    public void A_piston_slides_along_plus_y_by_exactly_the_cube_extent_change(string partName, double minimumStroke)
    {
        var root = KspCorpus.InstallRoot;
        var catalogue = Install();
        if (root == null || catalogue == null || !catalogue.TryGet(partName, out var part) || part is null)
            return;
        var spec = part.Robotics!.Servo!;
        var geometry = RoboticJointGeometry.BuildByPartName(new[] { part }, root)[part.JoinKey];
        Assert.Equal(0.0, geometry.Axis.X, 1e-12);
        Assert.Equal(1.0, geometry.Axis.Y, 1e-12);
        // The drag cubes' Y extent (the last three numbers of a cube line are the size) grows by the hard travel from the 0 to the 100 cube.
        var cubes = part.TryGetDragCubes();
        if (cubes is null)
            return;
        var low = cubes.First(c => c.Label == "0");
        var high = cubes.First(c => c.Label == "100");
        Assert.Equal(spec.HardMax!.Value - spec.HardMin!.Value, high.Extent.Y - low.Extent.Y, 0.01);
        Assert.True(spec.HardMax - spec.HardMin >= minimumStroke);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_nine_blade_parts_carry_displace_velocity_and_the_offset_where_the_file_has_it()
    {
        var catalogue = Install();
        if (catalogue == null)
            return;
        var blades = catalogue.Parts.Where(p => (p.ConfigDirectory ?? "").Contains("Propellers", StringComparison.OrdinalIgnoreCase)
            && LiftingSurfaceData.TryReadEntry(p, out _)).ToList();
        Assert.Equal(9, blades.Count);
        foreach (var blade in blades)
        {
            LiftingSurfaceData.TryReadEntry(blade, out var entry);
            Assert.True(entry.DisplaceVelocity, blade.Name);
            Assert.NotNull(entry.InlineCurves);
            Assert.NotNull(entry.InlineCurves!.Lift);
            Assert.NotNull(entry.InlineCurves.Drag);
        }
        Assert.True(catalogue.TryGet("smallPropeller", out var small));
        LiftingSurfaceData.TryReadEntry(small!, out var smallEntry);
        Assert.Equal(new[] { -4.8, 0.0, 0.0 }, smallEntry.VelocityOffset);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Mass_against_motor_output_is_tabulated_for_the_21_parts_without_a_simple_relation_to_assume()
    {
        var catalogue = Install();
        if (catalogue == null)
            return;
        // Roadmap observation 3 [H]: does the part's mass include the motorised mass? The table is the evidence either way; this test pins that the config alone does not say
        // (mass is not equal to a fixed multiple of the motor term on all parts), so nothing adds it until the owner reads the editor.
        var ratios = new List<double>();
        foreach (var part in ServoParts(catalogue))
        {
            var s = part.Robotics!.Servo!;
            if (s.MotorizedMassPerKN is { } perKn && s.MaxMotorOutput > 0 && part.MassTonnes is { } mass && mass > 0)
                ratios.Add(s.MaxMotorOutput * perKn / mass);
        }
        Assert.Equal(21, ratios.Count);
        Assert.True(ratios.Max() - ratios.Min() > 0.05, "the motorised term is a different share of each part's mass");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_reader_ignores_nothing_about_a_second_resource_row_and_flow_mode()
    {
        var catalogue = Install();
        if (catalogue == null || !catalogue.TryGet("RotorEngine_03", out var engine) || engine is null)
            return;
        var rows = engine.Robotics!.Servo!.Resources;
        Assert.Contains(rows, r => r.Name == "LiquidFuel" && r.FlowMode == "STAGE_STACK_FLOW_BALANCE" && Math.Abs(r.Rate - 0.012) < 1e-9);
        Assert.Contains(rows, r => r.Name == "IntakeAir" && Math.Abs(r.Rate - 0.6) < 1e-9);
        Assert.Equal(0.48, engine.Robotics.RotorEngine!.AlternatorRate, 1e-9);
        // A rotor engine's electric rate is zero: its charge comes from the alternator, and the servo module has no ElectricCharge row.
        Assert.Equal(0.0, engine.Robotics.Servo!.ElectricChargeRate(460), 1e-12);
    }
}
