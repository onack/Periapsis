// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Globalization;
using System.IO;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The part of <see cref="Boot"/> that is about the flight's other vessels and its end (plan 286): the flight report that opens when the controlled craft is lost and the ways out of it,
/// the force-vector overlay's toggle, and the docking tool's "orbit pair" fixture.
/// </summary>
public partial class Boot
{
    /// <summary>
    /// Plan 360: whether the controlled craft flies with the plane layout (A/D roll, Q/E yaw) under the player's setting. A plane is a craft of vessel type Plane (plan 708: the launch site gives the type, the player may change it; the parts never decide) (<see cref="DemoFreePlaySession.PrimaryIsPlane"/>), read every frame.
    /// </summary>
    public bool PlaneLayoutActive()
    {
        if (_session is null)
            return false;
        var mode = SettingsOrOpen().Graphics.PlaneControlLayout;
        return Periapsis.Data.Settings.PlaneControlLayoutRules.ShouldSwap(mode, _session.PrimaryIsPlane);
    }

    /// <summary>The flight report, or null while none is open. The session is not stepped while it is.</summary>
    public FlightReportView? OpenFlightReportWindow => _report;

    /// <summary>The other vessels drawn (the harness counts them and reads their nodes).</summary>
    public OtherVesselNodes? OtherVessels => _others;

    /// <summary>The asteroids drawn (plan 688; the harness counts them).</summary>
    public AsteroidNodes? Asteroids => _asteroids;

    /// <summary>Plan 799: the comets' coma and tails (the harness reads them).</summary>
    public CometNodes? Comets => _comets;

    /// <summary>The force-vector overlay (the harness reads its arrows).</summary>
    public ForceOverlayNodes? ForceOverlay => _forces;

    /// <summary>The point the camera orbits now, in the Godot world (zero for the controlled vessel).</summary>
    public Vector3 CameraFocusTarget => _focusTarget;

    /// <summary>The scene origin's world: the controlled vessel's root (the harness reads where a vessel is drawn against it).</summary>
    public Node3D? ControlledRoot => _vessel?.Root;

    /// <summary>The flight menu's "Revert to launch" went through (the harness reads it).</summary>
    public int RevertCount { get; private set; }

    // ---- the force-vector overlay ------------------------------------------------------------------------------------------------

    /// <summary>F10: shows or hides the force arrows and their note.</summary>
    public void ToggleForceOverlay()
    {
        if (_forces is null)
            return;
        _forces.Visible = !_forces.Visible;
        if (_hud?.ForceNote is { } note)
            note.Visible = _forces.Visible;
        GD.Print($"[Periapsis.Godot] force vector overlay {(_forces.Visible ? "ON" : "OFF")}");
    }

    // ---- the flight report -------------------------------------------------------------------------------------------------------

    /// <summary>Opens the report once for each flight end the session raises (a destroyed craft, a lost command part).</summary>
    private void PollFlightEnd()
    {
        if (_session is null || _session.FlightEndSerial == _flightEndShown)
            return;
        _flightEndShown = _session.FlightEndSerial;
        if (_session.LastFlightEnd is { } ended)
            OpenFlightReport(ended);
    }

    /// <summary>Opens the flight report for a flight end. The session stops stepping until it is closed.</summary>
    public void OpenFlightReport(FlightEndedEvent ended)
    {
        if (_modalLayer is null || _session is null)
            return;
        CloseFlightReport();
        var content = FlightReportModel.Build(ended, FromRunway());
        _report = new FlightReportView(content, RevertToLaunch, RevertToBuilding, ReportToHub, CloseFlightReport, _session.Difficulty.AllowRevertToLaunch, _session.Difficulty.AllowRevertToEditor, _session.ActiveRevertRefusal());
        _modalLayer.AddChild(_report);
        GD.Print($"[Periapsis.Godot] flight report: {content.Title}: {content.Cause}");
    }

    /// <summary>Closes the report and lets the flight go on (the Continue button, and every way out).</summary>
    public void CloseFlightReport()
    {
        if (_report is null)
            return;
        _modalLayer!.RemoveChild(_report);
        _report.QueueFree();
        _report = null;
    }

    /// <summary>Plan 310: the revert site is the shared <see cref="RevertRule"/>: the site saved with the flight, else the pad.</summary>
    private bool FromRunway() => RevertRule.FromRunway(_session?.PrimaryLaunchSite, SpawnSite.Pad);

    /// <summary>The report's "Revert to pad" or "Revert to runway": the craft of this flight is launched again at its site, as a hub launch does.</summary>
    private void RevertToLaunch() => AskRevert(null, RevertToLaunchNow);

    // ---- plan 627: naming a flag before it is planted ---------------------------------------------------------------------------------

    private RenameDialog? _flagDialog;

    /// <summary>The open flag name box (the harness fills and confirms it), or null.</summary>
    public RenameDialog? FlagDialog => _flagDialog;

    /// <summary>
    /// Asks for the flag's name and plaque text (the original's dialog: Site Name, Plaque Text, OK, Cancel). OK plants the flag; Cancel or Escape plants nothing.
    /// </summary>
    public void OpenFlagDialog(string defaultName)
    {
        if (_flagDialog is not null || _modalLayer is null || _session is null)
            return;
        var s = _session;
        _flagDialog = new RenameDialog(
            Txt.Get("#PERI_boot_plant_flag"),
            s.DialogText("#autoLOC_226963", "Site Name:"), s.DialogText("#autoLOC_226969", "Plaque Text:"),
            s.DialogText("#autoLOC_226975", "OK"), s.DialogText("#autoLOC_226976", "Cancel"), defaultName);
        _flagDialog.Confirmed += (name, plaque) =>
        {
            CloseFlagDialog();
            if (_session?.PlantFlag(name, null, plaque) is { } refusal)
                GD.Print("[Periapsis.Godot] cannot plant a flag: " + refusal);
        };
        _flagDialog.Cancelled += CloseFlagDialog;
        _modalLayer.AddChild(_flagDialog);
    }

    // ---- plan 756: rename vessel (a command part's window): the name and the type, saved with the vessel ---------------------------------

    private RenameDialog? _renameVesselDialog;

    /// <summary>The open "Rename vessel" dialog (the harness fills and confirms it), or null.</summary>
    public RenameDialog? RenameVesselDialog => _renameVesselDialog;

    /// <summary>Asks for the controlled vessel's name and type (the original's "Rename Vessel"). OK renames and retypes and saves the game; Cancel or Escape changes nothing.</summary>
    public void OpenRenameVesselDialog(int vesselIndex)
    {
        if (_renameVesselDialog is not null || _modalLayer is null || _session is null || vesselIndex < 0 || vesselIndex >= _session.World.Vessels.Count)
            return;
        var s = _session;
        var entry = s.World.Vessels[vesselIndex];
        _renameVesselDialog = new RenameDialog(
            Txt.Get("#PERI_boot_vessel_properties"), Txt.Get("#PERI_boot_vessel_name"), null,
            s.DialogText("#autoLOC_226975", "OK"), s.DialogText("#autoLOC_226976", "Cancel"), entry.Vessel.Name ?? "",
            types: VesselTypes.Choices, currentType: VesselTypes.Effective(entry.Kind, entry.Vessel.Name, entry.TypeName));
        var dialog = _renameVesselDialog;
        dialog.Confirmed += (name, _) =>
        {
            var type = dialog.SelectedType;
            CloseRenameVesselDialog();
            // A type left as it was is not written (a debris-named vessel stays debris by its name until the player chooses).
            if (string.Equals(type, VesselTypes.Effective(entry.Kind, entry.Vessel.Name, entry.TypeName), StringComparison.OrdinalIgnoreCase))
                type = null;
            if (s.RenameAndRetype(vesselIndex, name, type) is { } refusal)
                GD.Print("[Periapsis.Godot] cannot rename the vessel: " + refusal);
            else
                _quick?.Autosave("rename vessel");
        };
        dialog.Cancelled += CloseRenameVesselDialog;
        _modalLayer.AddChild(dialog);
    }

    /// <summary>
    /// Plan 2288: true while a naming dialog (the vessel's Rename box, or the flag's Site Name box) is open. As in the original, it takes the keyboard: the flight's keys, the
    /// mods' keys and the quicksave keys wait until it closes. Escape and the dialog's own buttons and text field still work (the dialog's own input runs first). The
    /// settings-window gate and the mods' <c>blocked</c> argument read this too, so one rule covers every window that holds the keyboard.
    /// </summary>
    public bool NamingDialogOpen => _renameVesselDialog is not null || _flagDialog is not null;

    private void CloseRenameVesselDialog()
    {
        if (_renameVesselDialog is null)
            return;
        _modalLayer!.RemoveChild(_renameVesselDialog);
        _renameVesselDialog.QueueFree();
        _renameVesselDialog = null;
    }

    private void CloseFlagDialog()
    {
        if (_flagDialog is null)
            return;
        _modalLayer!.RemoveChild(_flagDialog);
        _flagDialog.QueueFree();
        _flagDialog = null;
    }

    // ---- plan 519: a revert asks first --------------------------------------------------------------------------------------------

    private ConfirmDialog? _revertConfirm;

    /// <summary>The open revert question (the harness presses its buttons), or null.</summary>
    public ConfirmDialog? RevertConfirm => _revertConfirm;

    /// <summary>Asks before a revert (what is lost is named); <paramref name="act"/> runs on a yes, a no leaves everything as it was. <paramref name="building"/> is "VAB"/"SPH", null for a launch revert.</summary>
    private void AskRevert(string? building, Action act)
    {
        // Plan 2300: a locked flight has no revert to ask about (the options are greyed out; this is the same refusal for any other caller).
        if (_revertConfirm is not null || _modalLayer is null || _session?.ActiveRevertRefusal() is not null)
            return;
        _revertConfirm = new ConfirmDialog(RevertRule.ConfirmTitle(building), RevertRule.ConfirmText(building), building is null ? RevertRule.RevertToLaunchLabel : Txt.Get("#PERI_boot_revert"));
        _revertConfirm.Confirmed += () =>
        {
            CloseRevertConfirm();
            act();
        };
        _revertConfirm.Cancelled += CloseRevertConfirm;
        _modalLayer.AddChild(_revertConfirm);
    }

    private void CloseRevertConfirm()
    {
        if (_revertConfirm is null)
            return;
        _modalLayer!.RemoveChild(_revertConfirm);
        _revertConfirm.QueueFree();
        _revertConfirm = null;
    }

    private string BuildingName() => Txt.Get(_session?.Revert is { } r ? (r.Facility == RevertRecord.SphFacility ? "#PERI_building_hangar" : "#PERI_building_vab") : (FromRunway() ? "#PERI_building_hangar" : "#PERI_building_vab"));

    /// <summary>
    /// Plan 2294: a revert to the launch of a craft with a part the install does not hold is refused before the clock goes back or the flown craft is discarded; the session
    /// posts the message and the flight goes on as it was.
    /// </summary>
    private bool RevertRefusedForMissingParts(string path) =>
        _session is not null && _boot?.PartCatalogue is { } catalogue && _session.RefuseCraftWithMissingParts(_session.CraftFileMissingParts(path, catalogue));

    private void RevertToLaunchNow()
    {
        CloseFlightReport();
        if (_session?.ActiveRevertRefusal() is not null) // plan 2300: greyed out for a locked flight; a record-less flight is refused here too
            return;
        // Plan 324: a flight that carries its launch record reverts from that (the craft as launched); one that does not (a run started from the command line) from its craft file.
        if (_session?.Revert is { } record)
        {
            RevertToLaunchOf(record);
            return;
        }
        if (!RevertRule.TryResolve(_session?.CraftSource, _session?.PrimaryLaunchSite, SpawnSite.Pad, File.Exists, out var target, out var reason))
        {
            _hud?.Messages?.Show(reason!);
            return;
        }
        var path = target.CraftPath;
        if (RevertRefusedForMissingParts(path))
            return;
        var runway = target.Site.IsRunway();
        _session!.DiscardFlownCraftForRevert(); // plan 1549: the flown craft is no vessel of the new flight (it was kept when it did not rest on the launch point)
        var entry = new CraftListEntry(Path.GetFileNameWithoutExtension(path), path, CraftSource.Game, runway ? CraftFacility.Sph : CraftFacility.Vab, DateTime.UtcNow);
        LaunchFromHub(entry, target.Site);
        RevertCount++;
    }

    /// <summary>The report's "Revert to VAB" or "Revert to SPH": the flight is kept behind the hub and the building's vessel editor opens.</summary>
    private void RevertToBuilding() => AskRevert(BuildingName(), RevertToBuildingNow);

    internal void RevertToBuildingNow() // internal: the harness's revert-to-building (plan 1716)
    {
        CloseFlightReport();
        if (_session?.ActiveRevertRefusal() is not null) // plan 2300: greyed out for a locked flight; a record-less flight is refused here too
            return;
        if (_session?.Revert is { } record)
        {
            RevertToEditorOf(record);
            return;
        }
        ReturnToHub();
        if (_hubActive)
            OpenEditor(FromRunway() ? CraftFacility.Sph : CraftFacility.Vab);
    }

    // ---- plan 324: revert from the launch record ----------------------------------------------------------------------------------

    /// <summary>Raised when the player chose the main menu (the boot flow shows the start menu and drops this flight); null in a run the boot flow does not own.</summary>
    public Action? MainMenuRequested { get; set; }

    /// <summary>The pause menu's "Revert to launch".</summary>
    private void RevertToLaunchFromPause() => AskRevert(null, () =>
    {
        ClosePauseMenu();
        if (_session?.Revert is { } record)
            RevertToLaunchOf(record);
    });

    /// <summary>The pause menu's "Revert to VAB" or "Revert to SPH".</summary>
    private void RevertToEditorFromPause() => AskRevert(BuildingName(), () =>
    {
        ClosePauseMenu();
        if (_session?.Revert is { } record)
            RevertToEditorOf(record);
    });

    /// <summary>Where the craft of a revert is written: the active game's Editor folder, else a folder of the temp path (a flight that belongs to no game).</summary>
    private string RevertFolder() =>
        ActiveGameSlug is { } slug ? GameFolderOrOpen().EditorPath(slug) : Path.Combine(Path.GetTempPath(), "periapsis-revert");

    /// <summary>
    /// The craft as launched is written to a file, the clock goes back to the launch, and the craft is launched again at the site it was launched from with the crew the player
    /// chose then. The record stays (the flight is a new one with the same beginning).
    /// </summary>
    internal void RevertToLaunchOf(RevertRecord record) // internal: the harness's revert-to-launch (plan 1716)
    {
        if (_session is null || _session.ActiveRevertRefusal() is not null) // plan 2300: a locked flight does not revert
            return;
        var path = WriteRevertCraft(record);
        if (RevertRefusedForMissingParts(path))
            return;
        var facility = record.Facility == RevertRecord.SphFacility ? CraftFacility.Sph : CraftFacility.Vab;
        var entry = new CraftListEntry(record.CraftName, path, CraftSource.Game, facility, DateTime.UtcNow);
        _session.RestoreLaunchClock(record);
        if (!LaunchFromHub(entry, RevertRule.SiteOf(record), record.CrewManifest, record))
            return;
        RevertCount++;
        GD.Print($"[Periapsis.Godot] reverted to launch: {record.CraftName} at the {record.Site.ToLowerInvariant()}, UT {_session.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)}");
    }

    private string WriteRevertCraft(RevertRecord record) => EditorCraftFiles.WriteRevertFile(record.CraftText, RevertFolder());

    /// <summary>
    /// The flight is over: its vessels, its record and its time go, the hub takes the screen and the building the craft came from opens with the craft as it was launched.
    /// The game's save is written (no vessel, the clock at the launch), so the building's crew choice and a reload agree with it.
    /// </summary>
    private void RevertToEditorOf(RevertRecord record)
    {
        if (_session is null || _session.ActiveRevertRefusal() is not null) // plan 2300: a locked flight does not revert
            return;
        var facility = record.Facility == RevertRecord.SphFacility ? CraftFacility.Sph : CraftFacility.Vab;
        var path = WriteRevertCraft(record);
        _session.DiscardFlightForEditor(record);
        _quick?.Autosave("revert");
        if (!_hubActive)
            EnterHub();
        RevertCount++;
        var editor = OpenEditor(facility);
        if (editor is null)
        {
            _hub?.View.ShowNotice(Txt.Get("#PERI_hub_could_not_open_building"));
            return;
        }
        // Plan 393: the craft comes back under the name it was saved with and over its own file (its flag, stages and settings are in the craft text).
        editor.LoadFile(path, RevertRule.EditorShipName(record), RevertRule.EditorSavedPath(record));
        editor.RestoreLooseParts(record.LooseCraftTexts); // plan 1716: the parts left loose in the building at the launch come back beside the craft
        editor.RestoreCrew(record.CrewManifest); // plan 832: the seats the player chose (Empty included) come back with the craft
        editor.WriteAutosave(); // plan 804: the building's autosave follows the craft it now shows, under its name
        GD.Print($"[Periapsis.Godot] reverted to the {(facility == CraftFacility.Sph ? "SPH" : "VAB")}: {record.CraftName}, {editor.Draft.Entries.Count} part(s), UT {_session.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// Keeps what a revert needs with the flight a launch has just started (plan 324): the craft file as launched, its building and site, the clock and the crew choice. A launch
    /// that is itself a revert keeps the record it came from, so the beginning does not drift.
    /// </summary>
    private void RecordLaunchForRevert(CraftListEntry entry, SpawnSite site, IReadOnlyDictionary<int, IReadOnlyList<string>>? crewManifest, RevertRecord? revertOf, (string? Name, string? Path)? savedAs = null,
        IReadOnlyList<string>? looseCraft = null)
    {
        if (_session is null)
            return;
        if (revertOf is not null)
        {
            _session.RestoreLaunchCrew(revertOf);
            _session.World.SetRevert(revertOf);
            return;
        }
        string text;
        try
        {
            text = File.ReadAllText(entry.Path);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Periapsis.Godot] revert record: could not read {entry.Path}, this flight cannot be reverted: {ex.Message}");
            _session.World.SetRevert(null);
            return;
        }
        var name = savedAs?.Name is { Length: > 0 } saved ? saved : EditorCraftFiles.ShipNameOf(text) is { Length: > 0 } ship ? ship : entry.Name;
        var facility = entry.Facility == CraftFacility.Sph ? RevertRecord.SphFacility : RevertRecord.VabFacility;
        // Plan 393: a launch from the editor records the craft's own file (when it has one), not the editor's launch file.
        _session.RecordLaunch(name, savedAs?.Path is { Length: > 0 } savedPath ? savedPath : entry.Path, text, facility, site, crewManifest, looseCraft);
    }

    private void ReportToHub()
    {
        CloseFlightReport();
        ReturnToHub();
    }

    // ---- the docking fixture -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Spawns the docking pair from a craft file (the harness gives its own): two copies in a 100 km circular orbit, the second targeted, RCS on. The flight's vessels are
    /// replaced. A part the install does not hold refuses the spawn (plan 2296): the message is posted and false returned.
    /// </summary>
    public bool SpawnDockingPair(string path, double? separationMetres = null)
    {
        if (_session is null || _boot?.PartCatalogue is not { } catalogue)
            return false;
        if (!(separationMetres is double separation
                ? _session.TrySpawnOrbitalDockingPair(path, catalogue, _boot.ResourceDensities, separationMetres: separation)
                : _session.TrySpawnOrbitalDockingPair(path, catalogue, _boot.ResourceDensities)))
        {
            _hud?.Messages?.Show("Docking pair: the spawn failed for " + Path.GetFileName(path));
            return false;
        }
        LastLaunchedCraft = path;
        _siteName = "orbit";
        _vessel!.Invalidate();
        _smoke?.Clear();
        _jetTrails?.Clear();
        _machFx?.Clear();
        _plasmaFx?.Clear();
        _flowProfile?.Clear();
        _rcsPuffs?.Clear();
        _input?.Reset();
        if (_input is not null)
            _input.FocusIndex = DemoFreePlaySession.PrimaryVesselIndex;
        _session.Frozen = false;
        if (_hubActive)
            LeaveHub();
        _camera!.Distance = 30.0;
        GD.Print($"[Periapsis.Godot] docking pair spawned from {Path.GetFileName(path)}: {_session.VesselCount} vessel(s), target {_session.TargetVesselIndex}, UT {_session.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)}");
        return true;
    }
}
