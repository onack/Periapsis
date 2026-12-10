// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Robotics;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Robotics;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 432, robotics steps 2 and 3 without an install: the saved form of a servo, kept unknown fields, the editor's pose of the moving side and the preview, the part window's rows.</summary>
public class RoboticEditorSave432Tests
{
    private const string Pod = """
        PART
        {
            name = demoPod
            mass = 0.5
            attachRules = 1,1,1,1,0
            node_stack_top = 0, 0.5, 0, 0, 1, 0, 1
            node_stack_bottom = 0, -0.5, 0, 0, -1, 0, 1
            node_stack_left = -0.5, 0, 0, -1, 0, 0, 1
            node_stack_right = 0.5, 0, 0, 1, 0, 0, 1
        }
        PART
        {
            name = demoTank
            mass = 1.0
            attachRules = 1,1,1,1,0
            node_stack_top = 0, 1, 0, 0, 1, 0, 1
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 1
        }
        """;

    private static (PartCatalogue Catalogue, ServoCatalogue Servos) Catalogues()
    {
        var catalogue = PartCatalogue.FromText(Pod + ServoKinematics432Tests.PartsText.Replace("attachRules", "attachRulesIgnored"));
        var geometry = new Dictionary<string, RoboticJointGeometry>(StringComparer.Ordinal)
        {
            ["demoHinge"] = new RoboticJointGeometry
            {
                PartName = "demoHinge",
                Pivot = new RoboticVector(0, 0, 0),
                Axis = new RoboticVector(1, 0, 0),
                MovingBoxes = new[] { new RoboticBox(new RoboticVector(-0.3, 0, -0.3), new RoboticVector(0.3, 0.5, 0.3)) },
                BaseBoxes = new[] { new RoboticBox(new RoboticVector(-0.3, -0.5, -0.3), new RoboticVector(0.3, 0, 0.3)) },
            },
            ["demoPiston"] = new RoboticJointGeometry
            {
                PartName = "demoPiston",
                Pivot = new RoboticVector(0, 0, 0),
                Axis = new RoboticVector(0, 1, 0),
                MovingBoxes = new[] { new RoboticBox(new RoboticVector(-0.2, 0, -0.2), new RoboticVector(0.2, 0.5, 0.2)) },
                BaseBoxes = new[] { new RoboticBox(new RoboticVector(-0.3, -0.5, -0.3), new RoboticVector(0.3, 0, 0.3)) },
            },
        };
        return (catalogue, new ServoCatalogue(catalogue.ByName, geometry));
    }

    /// <summary>A pod, a hinge on its top node and a tank on the hinge's top node: the draft the editor tests pose.</summary>
    private static (EditorAssemblyDraft Draft, string Pod, string Hinge, string Tank) BuildDraft(PartCatalogue catalogue)
    {
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("demoPod", 0.5);
        AttachmentNode Node(string part, string key) => catalogue.ByName[part].GetAttachmentNodes().First(n => n.Key == key);
        var hinge = draft.Attach(pod, Node("demoPod", "node_stack_top"), "demoHinge", Node("demoHinge", "node_stack_bottom"), 0.1);
        var tank = draft.Attach(hinge, Node("demoHinge", "node_stack_top"), "demoTank", Node("demoTank", "node_stack_bottom"), 1.0);
        return (draft, pod, hinge, tank);
    }

    [Fact]
    public void Changing_the_target_poses_the_moving_side_in_the_draft_and_the_saved_craft_carries_the_settings()
    {
        var (catalogue, servos) = Catalogues();
        var (draft, _, hinge, tank) = BuildDraft(catalogue);
        var before = draft.TryGetEntry(tank, out var tankBefore) ? tankBefore.AssemblyPose : default;
        var part = catalogue.ByName["demoHinge"];

        Assert.Null(PartWindowModel.ApplyEditor(draft, hinge, part, PartWindowModel.EditorActionServoTarget, 90.0, servos));
        draft.TryGetEntry(tank, out var moved);
        draft.TryGetEntry(hinge, out var hingeEntry);
        // The hinge's origin is where the tank sat 1.5 m above the pod: the tank's origin was 1.5 m up the stack from the hinge; a 90 degree turn about +X sends +Y to +Z.
        var hingeOrigin = hingeEntry.AssemblyPose.Position;
        var offset = moved.AssemblyPose.Position - hingeOrigin;
        var offsetBefore = before.Position - hingeOrigin;
        Assert.Equal(offsetBefore.Y, offset.Z, 1e-9);
        Assert.Equal(0.0, offset.Y, 1e-9);
        Assert.Equal(90.0, hingeEntry.LaunchSettings!.Value.Robotics!.Target!.Value, 1e-12);

        // Written and read again: the target and the posed part come back.
        var written = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "t");
        var text = written.ToConfigString();
        Assert.Contains("name = ModuleRoboticServoHinge", text);
        Assert.Contains("targetAngle = 90", text);
        var reloaded = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(text), catalogue)).Draft;
        var settings = reloaded.Entries.First(e => e.PartName == "demoHinge").LaunchSettings!.Value.Robotics!;
        Assert.Equal(90.0, settings.Target!.Value, 1e-12);
        var reloadedTank = reloaded.Entries.First(e => e.PartName == "demoTank" && e.ParentEntryId is not null);
        Assert.True((reloadedTank.AssemblyPose.Position - reloaded.Entries.First(e => e.PartName == "demoHinge").AssemblyPose.Position - offset).Magnitude < 1e-6);

        // Back to the part's own target: the module is not written at all.
        Assert.Null(PartWindowModel.ApplyEditor(draft, hinge, part, PartWindowModel.EditorActionServoTarget, 0.0, servos));
        draft.TryGetEntry(tank, out var restored);
        Assert.True((restored.AssemblyPose.Position - before.Position).Magnitude < 1e-9);
        Assert.DoesNotContain("ModuleRoboticServoHinge", EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "t").ToConfigString());
    }

    [Fact]
    public void The_preview_poses_the_view_by_the_same_function_and_leaves_the_draft_alone()
    {
        var (catalogue, servos) = Catalogues();
        var (draft, _, hinge, tank) = BuildDraft(catalogue);
        var versionBefore = draft.Version;
        var posesBefore = draft.Entries.Select(e => e.AssemblyPose).ToList();

        var preview = EditorServoRules.PreviewPoses(draft, hinge, servos, 45.0);
        Assert.Equal(versionBefore, draft.Version);
        Assert.Equal(posesBefore, draft.Entries.Select(e => e.AssemblyPose).ToList());

        // Posing the draft for real at 45 gives the preview's poses.
        Assert.Null(PartWindowModel.ApplyEditor(draft, hinge, catalogue.ByName["demoHinge"], PartWindowModel.EditorActionServoTarget, 45.0, servos));
        for (var i = 0; i < draft.Entries.Count; i++)
        {
            Assert.True((draft.Entries[i].AssemblyPose.Position - preview[i].Position).Magnitude < 1e-9, draft.Entries[i].PartName);
            Assert.True((draft.Entries[i].AssemblyPose.Rotation.Rotate(Vec3.UnitY) - preview[i].Rotation.Rotate(Vec3.UnitY)).Magnitude < 1e-9);
        }
        _ = tank;
    }

    [Fact]
    public void The_part_window_has_the_rows_of_the_part_config_and_every_row_runs_on_the_draft()
    {
        var (catalogue, servos) = Catalogues();
        var (draft, _, hinge, _) = BuildDraft(catalogue);
        var part = catalogue.ByName["demoHinge"];
        var model = PartWindowModel.BuildEditor(draft, hinge, part, "Hinge", servos: servos);
        Assert.Equal(new[]
        {
            PartWindowModel.EditorActionServoTarget, PartWindowModel.EditorActionServoSpeed, PartWindowModel.EditorActionServoSoftMin, PartWindowModel.EditorActionServoSoftMax,
            PartWindowModel.EditorActionServoIncrement, PartWindowModel.EditorActionServoPreview,
        }, model.Sliders.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { PartWindowModel.EditorActionServoLock, PartWindowModel.EditorActionServoMotor, PartWindowModel.EditorActionServoInvert, PartWindowModel.EditorActionServoSweep },
            model.Actions.Select(a => a.Id).ToArray());
        var target = model.Sliders[0];
        Assert.Equal(-90.0, target.Min);
        Assert.Equal(90.0, target.Max);
        Assert.Equal("Target: 0.0 deg", target.Text);

        // Each settable row writes the settings; each toggle flips.
        void Run(string id, double value = 0.0) => Assert.Null(PartWindowModel.ApplyEditor(draft, hinge, part, id, value, servos));
        Run(PartWindowModel.EditorActionServoSpeed, 45.0);
        Run(PartWindowModel.EditorActionServoSoftMax, 60.0);
        Run(PartWindowModel.EditorActionServoIncrement, 10.0);
        Run(PartWindowModel.EditorActionServoLock);
        Run(PartWindowModel.EditorActionServoMotor);
        Run(PartWindowModel.EditorActionServoInvert);
        draft.TryGetEntry(hinge, out var entry);
        var s = entry.LaunchSettings!.Value.Robotics!;
        Assert.Equal(45.0, s.Speed);
        Assert.Equal(60.0, s.SoftMax);
        Assert.Equal(10.0, s.Increment);
        Assert.True(s.Locked);
        Assert.False(s.MotorOn);
        Assert.True(s.Inverted);
        // Target is clamped into the soft limits, a soft min stays below the max.
        Run(PartWindowModel.EditorActionServoTarget, 80.0);
        draft.TryGetEntry(hinge, out entry);
        Assert.Equal(60.0, entry.LaunchSettings!.Value.Robotics!.Target!.Value, 1e-12);
        Run(PartWindowModel.EditorActionServoSoftMin, 200.0);
        draft.TryGetEntry(hinge, out entry);
        Assert.True(entry.LaunchSettings!.Value.Robotics!.SoftMin <= 60.0);

        // And all of it survives a save and load.
        var text = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "t").ToConfigString();
        var reloaded = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(text), catalogue)).Draft;
        var again = reloaded.Entries.First(e => e.PartName == "demoHinge").LaunchSettings!.Value.Robotics!;
        draft.TryGetEntry(hinge, out entry);
        Assert.Equal(entry.LaunchSettings!.Value.Robotics, again with { Extra = null });
    }

    [Fact]
    public void A_symmetry_set_takes_the_settings_together_and_each_member_poses_its_own_side()
    {
        var (catalogue, servos) = Catalogues();
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("demoPod", 0.5);
        AttachmentNode Node(string part, string key) => catalogue.ByName[part].GetAttachmentNodes().First(n => n.Key == key);
        var hingeA = draft.Attach(pod, Node("demoPod", "node_stack_left"), "demoHinge", Node("demoHinge", "node_stack_bottom"), 0.1);
        var tankA = draft.Attach(hingeA, Node("demoHinge", "node_stack_top"), "demoTank", Node("demoTank", "node_stack_bottom"), 1.0);
        var hingeB = draft.Attach(pod, Node("demoPod", "node_stack_right"), "demoHinge", Node("demoHinge", "node_stack_bottom"), 0.1);
        var tankB = draft.Attach(hingeB, Node("demoHinge", "node_stack_top"), "demoTank", Node("demoTank", "node_stack_bottom"), 1.0);
        draft.FormGroup(new[] { hingeA, hingeB });
        draft.TryGetEntry(tankA, out var a0);
        draft.TryGetEntry(tankB, out var b0);
        Assert.Null(PartWindowModel.ApplyEditor(draft, hingeA, catalogue.ByName["demoHinge"], PartWindowModel.EditorActionServoTarget, 30.0, servos));
        draft.TryGetEntry(hingeB, out var b);
        Assert.Equal(30.0, b.LaunchSettings!.Value.Robotics!.Target!.Value, 1e-12);
        // Both tanks moved, each by a 30 degree turn about its own hinge: the same distance from its hinge as before, and the same distance travelled.
        draft.TryGetEntry(tankA, out var a1);
        draft.TryGetEntry(tankB, out var b1);
        draft.TryGetEntry(hingeA, out var ha);
        draft.TryGetEntry(hingeB, out var hb);
        Assert.Equal((a0.AssemblyPose.Position - ha.AssemblyPose.Position).Magnitude, (a1.AssemblyPose.Position - ha.AssemblyPose.Position).Magnitude, 1e-9);
        Assert.Equal((b0.AssemblyPose.Position - hb.AssemblyPose.Position).Magnitude, (b1.AssemblyPose.Position - hb.AssemblyPose.Position).Magnitude, 1e-9);
        var movedA = (a1.AssemblyPose.Position - a0.AssemblyPose.Position).Magnitude;
        var movedB = (b1.AssemblyPose.Position - b0.AssemblyPose.Position).Magnitude;
        Assert.True(movedA > 0.1, "the first tank swung");
        Assert.Equal(movedA, movedB, 1e-9);
        _ = tankA;
    }

    [Fact]
    public void Fields_of_a_saved_module_this_build_does_not_know_are_kept_and_written_back()
    {
        var (catalogue, servos) = Catalogues();
        const string craft = """
            ship = Kept
            version = periapsis-test
            type = VAB

            PART
            {
                part = demoPod_1
                pos = 0,-1.5,0
                rot = 0,0,0,1
                link = demoHinge_2
                attN = top,demoHinge_2
            }
            PART
            {
                part = demoHinge_2
                pos = 0,0,0
                rot = 0,0,0,1
                link = demoTank_3
                attN = bottom,demoPod_1
                attN = top,demoTank_3
                MODULE
                {
                    name = ModuleRoboticServoHinge
                    targetAngle = 20
                    servoIsLocked = True
                    someFutureField = 7
                    ACTIONS
                    {
                        MoveToTargetAction
                        {
                            actionGroup = Custom01
                        }
                    }
                    FUTURE_NODE
                    {
                        a = 1
                    }
                }
            }
            PART
            {
                part = demoTank_3
                pos = 0,1.5,0
                rot = 0,0,0,1
                attN = bottom,demoHinge_2
            }
            """;
        var load = EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(craft), catalogue);
        var draft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)load).Draft;
        var hinge = draft.Entries.First(e => e.PartName == "demoHinge");
        var s = hinge.LaunchSettings!.Value.Robotics!;
        Assert.Equal(20.0, s.Target!.Value);
        Assert.True(s.Locked);
        Assert.Contains("someFutureField = 7", s.Extra);
        Assert.Contains("FUTURE_NODE", s.Extra);
        Assert.DoesNotContain("ACTIONS", s.Extra); // the action groups are plan 375's, kept by their own record

        var text = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "t").ToConfigString();
        Assert.Contains("someFutureField = 7", text);
        Assert.Contains("FUTURE_NODE", text);
        Assert.Contains("servoIsLocked = True", text);
        Assert.Contains("actionGroup = Custom01", text);
        // Once more: the same settings.
        var again = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(text), catalogue)).Draft;
        Assert.Equal(s, again.Entries.First(e => e.PartName == "demoHinge").LaunchSettings!.Value.Robotics);
        _ = servos;
    }

    [Fact]
    public void Servo_states_round_trip_through_the_flight_save_node_with_every_field()
    {
        var states = new Dictionary<string, ServoState>(StringComparer.Ordinal)
        {
            ["hinge_2"] = new ServoState(new RoboticSettings
            {
                Target = 33.25, Speed = 12.5, SoftMin = -40, SoftMax = 80, Locked = true, MotorOn = false, Inverted = true, Spring = 90, Damping = 15, Increment = 2.5, TorqueLimit = 0.4,
                Extra = "future = 1\n",
            }, 12.125, PowerCut: true, Posed: 12.0),
            ["piston_3"] = new ServoState(new RoboticSettings(), 0.75),
        };
        var node = RoboticModuleCodec.WriteStates(states)!;
        Assert.Equal("PERIAPSIS_ROBOTICS", node.Name);
        var back = RoboticModuleCodec.ReadStates(node)!;
        Assert.Equal(2, back.Count);
        Assert.Equal(states["hinge_2"], back["hinge_2"]);
        Assert.Equal(states["piston_3"], back["piston_3"]);
        Assert.Null(RoboticModuleCodec.WriteStates(null));
        Assert.Null(RoboticModuleCodec.ReadStates(null));

        // A craft with no servo writes and reads exactly as before.
        var (catalogue, _) = Catalogues();
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("demoPod", 0.5);
        var text = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "t").ToConfigString();
        Assert.DoesNotContain("Robotic", text);
        Assert.DoesNotContain("PERIAPSIS_ROBOTICS", ConfigWriter.WriteToString(new ConfigFile(new[] { new ConfigPair("a", "b") })));
        var settings = new PartLaunchSettings();
        Assert.True(settings.IsEmpty);
        Assert.True(settings.WithRobotics(new RoboticSettings()).IsEmpty);
        Assert.False(settings.WithRobotics(new RoboticSettings { Locked = true }).IsEmpty);
        Assert.Equal(settings, settings.WithRobotics(new RoboticSettings()));
        _ = typeof(SimWorld);
    }
}
