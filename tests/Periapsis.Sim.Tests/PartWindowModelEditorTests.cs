// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 276: the editor rows of the part window and the writes they make, on small parts written inline.</summary>
public class PartWindowModelEditorTests
{
    private static PartDefinition Part(string name, string body) =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n rescaleFactor = 1\n node_stack_top = 0,1,0,0,1,0,1\n node_stack_bottom = 0,-1,0,0,-1,0,1\n attachRules = 1,1,1,1,0\n{body}\n}}\n");

    private static readonly PartDefinition Pod = Part("podB", " node_attach = 0.4,0,0,1,0,0");

    private static readonly PartDefinition Engine = Part("engB", @"
 RESOURCE
 {
  name = LiquidFuel
  amount = 40
  maxAmount = 40
 }
 MODULE
 {
  name = ModuleEngines
  thrustTransformName = thrustTransform
  maxThrust = 200
 }");

    private static readonly PartDefinition Strut = Part("strutB", "");

    private static (EditorAssemblyDraft Draft, string Pod, string Engine) Craft()
    {
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("podB");
        var engine = draft.Attach(pod, Pod.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom"), "engB", Engine.GetAttachmentNodes().First(n => n.Key == "node_stack_top"));
        return (draft, pod, engine);
    }

    [Fact]
    public void An_engine_window_has_a_full_tank_slider_and_a_full_thrust_limit()
    {
        var (draft, _, engine) = Craft();
        var m = PartWindowModel.BuildEditor(draft, engine, Engine, "Engine");
        Assert.Equal("Engine", m.Title);
        Assert.Null(m.Deploy);
        var row = Assert.Single(m.Resources);
        Assert.True(row.Editable);
        Assert.Equal(40.0, row.Amount);
        Assert.Equal(1.0, m.Thrust!.Value.Limit);
        Assert.Equal("100%", m.Thrust.Value.Text);
        Assert.Null(m.Note);

        // An editable resource changes the structure key, so a view rebuilds into a slider.
        var editor = m.StructureKey();
        Assert.Contains("R:LiquidFuel:e|", editor);
        Assert.Contains("thr|", editor);
    }

    [Fact]
    public void Half_thrust_is_stored_as_a_limit_of_one_half_and_full_thrust_as_none()
    {
        var (draft, _, engine) = Craft();
        Assert.Null(PartWindowModel.ApplyEditor(draft, engine, Engine, Periapsis.Sim.Presentation.DemoFreePlaySession.ActionThrustLimit, 0.5));
        draft.TryGetEntry(engine, out var entry);
        Assert.Equal(0.5, entry.LaunchSettings!.Value.ThrustLimit);
        Assert.Equal("50%", PartWindowModel.BuildEditor(draft, engine, Engine, "Engine").Thrust!.Value.Text);
        PartWindowModel.ApplyEditor(draft, engine, Engine, Periapsis.Sim.Presentation.DemoFreePlaySession.ActionThrustLimit, 1.0);
        draft.TryGetEntry(engine, out entry);
        Assert.Null(entry.LaunchSettings!.Value.ThrustLimit);
    }

    [Fact]
    public void A_fill_is_kept_between_empty_and_the_capacity()
    {
        var (draft, _, engine) = Craft();
        PartWindowModel.ApplyEditor(draft, engine, Engine, PartWindowModel.EditorActionFillPrefix + "LiquidFuel", 10.0);
        Assert.Equal(10.0, PartWindowModel.BuildEditor(draft, engine, Engine, "E").Resources[0].Amount);
        PartWindowModel.ApplyEditor(draft, engine, Engine, PartWindowModel.EditorActionFillPrefix + "LiquidFuel", 400.0);
        Assert.Equal(40.0, PartWindowModel.BuildEditor(draft, engine, Engine, "E").Resources[0].Amount);
        Assert.NotNull(PartWindowModel.ApplyEditor(draft, engine, Engine, PartWindowModel.EditorActionFillPrefix + "Ore", 1.0));
    }

    [Fact]
    public void A_pod_with_none_of_the_settings_has_no_rows()
    {
        var (draft, pod, _) = Craft();
        var m = PartWindowModel.BuildEditor(draft, pod, Pod, "Pod");
        Assert.Null(m.Deploy);
        Assert.Empty(m.Resources);
        Assert.Null(m.Thrust);
        Assert.Empty(m.Actions);
        Assert.NotNull(PartWindowModel.ApplyEditor(draft, pod, Pod, PartWindowModel.EditorActionDeploy));
        Assert.NotNull(PartWindowModel.ApplyEditor(draft, pod, Pod, "nonsense"));
        Assert.NotNull(PartWindowModel.ApplyEditor(draft, "gone", Pod, PartWindowModel.EditorActionDeploy));
        // A part with nothing to set is not deployable.
        Assert.False(PartWindowModel.IsEditorDeployable(Strut));
        Assert.False(PartWindowModel.IsEditorDeployable(Engine));
    }

    [Fact]
    public void A_setting_applies_to_the_whole_symmetry_set_and_the_note_counts_the_others()
    {
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("podB");
        var node = Pod.GetAttachmentNodes().First(n => n.Key == "node_attach");
        var a = draft.AttachAt(pod, node, "engB", Engine.GetAttachmentNodes().First(n => n.Key == "node_stack_top"), new Periapsis.Sim.Math.Pose(new Periapsis.Sim.Math.Vec3(1, 0, 0), Periapsis.Sim.Math.Quat.Identity));
        var b = draft.AttachAt(pod, node, "engB", Engine.GetAttachmentNodes().First(n => n.Key == "node_stack_top"), new Periapsis.Sim.Math.Pose(new Periapsis.Sim.Math.Vec3(-1, 0, 0), Periapsis.Sim.Math.Quat.Identity));
        draft.FormGroup(new[] { a, b });
        PartWindowModel.ApplyEditor(draft, a, Engine, Periapsis.Sim.Presentation.DemoFreePlaySession.ActionThrustLimit, 0.5);
        draft.TryGetEntry(b, out var other);
        Assert.Equal(0.5, other.LaunchSettings!.Value.ThrustLimit);
        Assert.Equal("Applies to 1 symmetry part", PartWindowModel.BuildEditor(draft, a, Engine, "E").Note);
    }
}
