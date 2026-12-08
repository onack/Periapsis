// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>editor-loose</c> scenario (plan 1716, GitHub issue #10): a tank attached to a craft in the VAB, picked off and dropped loose in the building, then Launch, then
/// the pause menu's Revert to VAB. The loose tank must be back in the building, at the place it was dropped. Then the same again through Revert to launch (the record
/// keeps the loose part), then Revert to VAB once more: the tank is still there. Every press is a synthetic mouse event (the pick and the drop); the launch and the reverts
/// are the buttons' own actions (the revert's confirmation is answered by the same call the pause menu makes). Arguments as for <c>editor</c>. Writes
/// <c>harness-editor-loose.json</c> and <c>editor-loose-*.png</c>. Exit 1 on a failed check.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>The loose-parts scenario (plan 1716, <c>EditorCheck.LooseParts.cs</c>).</summary>
    public const string LooseScenario = "editor-loose";

    private const string LooseTank = "fuelTank";
    private const double LooseTolerance = 1e-3;

    private bool _looseMode;
    private Vec3 _loosePosition;

    private void AddLooseScript()
    {
        OpenAndWait(CraftFacility.Vab);
        ResetHangar("Mark1Cockpit");
        Place("fuselage", "Mk1FuselageStructural",
            () => NodeWorld(0, "node_stack_bottom") - NodeLocal(Editor.PartCatalogue, "Mk1FuselageStructural", "node_stack_top"), () => Front);
        Place("tank", LooseTank,
            () => NodeWorld(1, "node_stack_bottom") - NodeLocal(Editor.PartCatalogue, LooseTank, "node_stack_top"), () => Front);
        Do(() =>
        {
            Check(Editor.Draft.Entries.Count == 3 && Editor.Draft.IsConnectedToRoot(Entry(2).EntryId), "the tank must be attached to the craft before it is picked up");
            Aim(Centre(BoundsOf(2)), Front);
        });
        Add(() => _stepSeconds > 0.3);
        Do(() => ClickAim());
        Add(() => _stepSeconds > 0.3);
        Do(() =>
        {
            Check(Editor.Placement.Placing && Editor.Placement.Hand?.Name == LooseTank, "a click on the attached tank must pick it into the hand");
            Check(Editor.Draft.Entries.Count == 2, $"the picked tank must leave the craft, {Editor.Draft.Entries.Count} entries remain");
            Aim(Entry(0).AssemblyPose.Position + Editor.Scene.Frames.Up * 3.2 + ScreenRightAssembly() * 3.2, Front);
        });
        Add(() => _stepSeconds > 0.3);
        Do(() => ClickAim());
        Add(() => _stepSeconds > 0.3);
        Do(() =>
        {
            var draft = Editor.Draft;
            var loose = draft.Entries.Where(e => !draft.IsConnectedToRoot(e.EntryId)).ToList();
            Check(loose.Count == 1 && loose[0].PartName == LooseTank, $"the dropped tank must be loose in the building, {loose.Count} loose part(s)");
            if (loose.Count != 1)
                return;
            _loosePosition = loose[0].AssemblyPose.Position;
            _report["looseBeforeLaunch"] = new { part = loose[0].PartName, position = _loosePosition.ToString() };
            Shot("editor-loose-dropped.png");
        });
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 4.0);
        Do(() =>
        {
            var record = Flight!.Session!.Revert;
            _report["loosePartsRecorded"] = record?.LooseCraftTexts?.Count ?? 0;
            Check(record?.LooseCraftTexts?.Count == 1, "the launch record must hold the loose tank");
            Flight.RevertToBuildingNow();
        });
        Add(() => Flight is { ActiveEditor.InteriorReady: true } && _stepSeconds > 1.0);
        Do(() => CheckLooseAfterRevert("revert to VAB", "editor-loose-reverted.png"));

        // Revert to launch keeps the record's loose parts, so the next revert to the building still has them.
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 4.0);
        Do(() =>
        {
            var record = Flight!.Session!.Revert;
            Check(record?.LooseCraftTexts?.Count == 1, "the second launch must record the loose tank too");
            Flight.RevertToLaunchOf(record!);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 4.0);
        Do(() =>
        {
            Check(Flight!.Session!.Revert?.LooseCraftTexts?.Count == 1, "a revert to launch must keep the loose tank in its record");
            Flight.RevertToBuildingNow();
        });
        Add(() => Flight is { ActiveEditor.InteriorReady: true } && _stepSeconds > 1.0);
        Do(() => CheckLooseAfterRevert("revert to launch, then to VAB", "editor-loose-after-launch-revert.png"));

        // Plan 2189: the loose tank is saved beside the craft under a name, and comes back when that craft is loaded.
        Do(() =>
        {
            _looseSavedPath = Editor.Save("Loose harness");
            var saved = _looseSavedPath is not null && File.Exists(_looseSavedPath);
            Check(saved && File.Exists(EditorLooseParts.SidecarPathFor(_looseSavedPath!)), "the named save must write the loose tank's sidecar beside the craft");
            Editor.PartWindows.CloseAll();
            Editor.Placement.Cancel();
            Editor.Draft.Clear();
            Editor.Scene.Rebuild(Editor.Draft);
            Check(saved && Editor.LoadFile(_looseSavedPath!), "the named craft must load back");
        });
        Do(() => CheckLooseAfterRevert("named save, then load", "editor-loose-named-load.png"));

        // Plan 2189: the building's autosave carries the loose tank too, so entering the building again brings it back.
        Do(() =>
        {
            var autosave = Editor.WriteAutosave();
            Check(autosave is not null && File.Exists(EditorLooseParts.SidecarPathFor(autosave)), "the autosave must write the loose tank's sidecar");
            Editor.Draft.Clear();
            Editor.Scene.Rebuild(Editor.Draft);
            Check(Editor.RestoreAutosave(), "entering the building must restore the autosave");
            Editor.FrameDraft(); // the picture shows the loose part too: the camera centres on every entry, loose ones included
            Editor.Scene.Camera.Distance *= 3.0; // and from far enough back that the loose tank is in the frame, not above it
        });
        Do(() => CheckLooseAfterRevert("autosave restored", "editor-loose-autosave.png"));
        Do(Finish);
    }

    private string? _looseSavedPath;

    /// <summary>The loose tank is back after a revert to the building: one loose part of the kind at the place it was dropped, and the craft stands as it was (two parts).</summary>
    private void CheckLooseAfterRevert(string label, string shot)
    {
        var draft = Editor.Draft;
        var loose = draft.Entries.Where(e => !draft.IsConnectedToRoot(e.EntryId)).ToList();
        var connected = draft.Entries.Count - loose.Count;
        var moved = loose.Count == 1 ? (loose[0].AssemblyPose.Position - _loosePosition).Magnitude : double.NaN;
        _report[label.Replace(' ', '-')] = new { loose = loose.Count, connected, moved, part = loose.Count == 1 ? loose[0].PartName : "" };
        Check(loose.Count == 1 && loose[0].PartName == LooseTank, $"{label}: the loose tank must be back in the building, {loose.Count} loose part(s)");
        Check(connected == 2, $"{label}: the craft must stand as it was launched (2 parts), it holds {connected}");
        Check(moved < LooseTolerance, $"{label}: the loose tank must be where it was dropped, {moved:F4} m away");
        Shot(shot);
    }
}
