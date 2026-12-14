// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.GodotHead.Map;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.GodotHead.Tracking;

/// <summary>
/// The glue of the tracking station (plan 334): it reads the session's vessel list through the shared <see cref="TrackingStationModel"/>, draws it in the <see cref="TrackingStationView"/>, keeps
/// the selection by a stable key (never an index: indices move whenever control switches or a vessel is removed), points the <see cref="MapView"/>'s focus at the selected row and the row at a
/// focus the map's own click set, and carries out Fly, Recover and Terminate (the last two behind a <see cref="ConfirmDialog"/>, through the session's <c>RemoveVessel</c>, then an autosave).
/// The list is rebuilt only when the row signature or the filter changed; the numbers of the info panel are read at <see cref="RefreshSeconds"/>.
/// </summary>
public sealed partial class TrackingStationController : Node
{
    /// <summary>How often the list's signature and the info panel are read, in seconds of wall time.</summary>
    public const double RefreshSeconds = 0.25;

    private readonly DemoFreePlaySession _session;
    private readonly MapView _map;
    private readonly CanvasLayer _modalLayer;
    private readonly Func<string, bool> _autosave;
    private readonly TrackingStationView _view = new();
    // Plan 1426: the kinds shown are the game's shared set (the flight's Vessels window and both maps read it too), not a field of the station.
    private static VesselTypeFilter TypeFilter => VesselTypeFilterStore.Filter;
    private TrackingFilter _filter => TypeFilter.AsTrackingFilter() ?? TrackingFilter.All;
    private string _signature = "";
    private string? _selectedKey;
    private int _focusedBody = -1;
    private string? _lastKey; // plan 755: the focus the station was left with, kept for the session
    private int _lastBody = -1;
    private double _sinceRefresh;
    private bool _active;
    private ConfirmDialog? _confirm;
    private VesselRemoval _confirming;
    private readonly Dictionary<string, VesselListEntry> _rowsByKey = new(StringComparer.Ordinal);
    private IReadOnlyList<VesselListEntry> _rows = Array.Empty<VesselListEntry>();
    private IReadOnlyList<VesselListEntry> _visible = Array.Empty<VesselListEntry>();
    private IReadOnlyDictionary<int, string> _keys = new Dictionary<int, string>();
    private IReadOnlyList<(int Id, string Name, int Depth)> _bodyOrder = Array.Empty<(int, string, int)>();
    private WaypointFilter _waypointFilter = WaypointFilter.Accepted;
    private (int Contract, int Parameter)? _selectedWaypoint;

    public TrackingStationController(DemoFreePlaySession session, MapView map, CanvasLayer modalLayer, Func<string, bool> autosave)
    {
        _session = session;
        _map = map;
        _modalLayer = modalLayer;
        _autosave = autosave;
    }

    /// <summary>The overlay.</summary>
    public TrackingStationView View => _view;

    /// <summary>True while the station is shown.</summary>
    public bool Active => _active;

    /// <summary>Raised when Space Centre is pressed (or Escape with no confirm open).</summary>
    public event Action? BackRequested;

    /// <summary>Raised after control moved to the vessel Fly asked for, or stayed with the controlled one: the host leaves for the flight.</summary>
    public event Action? FlyRequested;

    /// <summary>Plan 1654: what an alarm's Switch does in the station (the host takes control and leaves for that craft's flight); null: control moves only.</summary>
    public Func<int, string?>? AlarmSwitch { get; set; }

    /// <summary>Raised with the rate a click on the warp bar asks for.</summary>
    public event Action<double>? WarpRequested;

    /// <summary>Plan 484: raised with a contract's id when "Open in Mission Control" is pressed in a waypoint's panel (the host leaves the station and shows that contract).</summary>
    public event Action<int>? OpenContractRequested;

    /// <summary>Plan 484: the waypoint filter chosen.</summary>
    public WaypointFilter WaypointFilter => _waypointFilter;

    /// <summary>Plan 484: the contract and parameter of the selected waypoint, or null.</summary>
    public (int Contract, int Parameter)? SelectedWaypoint => _selectedWaypoint;

    /// <summary>The filter chosen.</summary>
    public TrackingFilter Filter => _filter;

    /// <summary>The key of the selected row, or null.</summary>
    public string? SelectedKey => _selectedKey;

    /// <summary>The index of the selected vessel in the world now, or -1.</summary>
    public int SelectedIndex => _selectedKey is not null && _rowsByKey.TryGetValue(_selectedKey, out var row) ? row.Index : -1;

    /// <summary>The rows of the last read (clamps left out, ordered), unfiltered.</summary>
    public IReadOnlyList<VesselListEntry> Rows => _rows;

    /// <summary>The rows the filter lets through, in the order drawn.</summary>
    public IReadOnlyList<VesselListEntry> VisibleRows => _visible;

    /// <summary>The key a row has now.</summary>
    public string? KeyOf(int index) => _keys.TryGetValue(index, out var key) ? key : null;

    /// <summary>The bodies strip's order: a planet, then its moons.</summary>
    public IReadOnlyList<(int Id, string Name, int Depth)> BodyOrder => _bodyOrder;

    /// <summary>The confirm dialog while one is open.</summary>
    public ConfirmDialog? OpenConfirm => _confirm;

    public override void _Ready()
    {
        AddChild(_view);
        _view.BindAlarms(_session, index => AlarmSwitch is { } host ? host(index) : _session.SwitchControlTo(index)); // plan 1391; plan 1654: the host goes to the flight
        _view.Visible = false;
        _view.BackRequested += () => BackRequested?.Invoke();
        _view.RowPressed += key => Select(key);
        _view.FilterChosen += SetFilter;
        _view.BodyPressed += FocusBody;
        _view.FlyPressed += Fly;
        _view.TargetPressed += ToggleVesselTarget;
        _view.TrackPressed += ToggleTracking; // plan 688
        _view.BodyTargetPressed += ToggleBodyTarget;
        _view.RecoverPressed += () => AskToRemove(VesselRemoval.Recover);
        _view.TerminatePressed += () => AskToRemove(VesselRemoval.Terminate);
        _view.ClearDebrisPressed += AskToClearDebris; // plan 1582
        _view.WarpRequested += rate => WarpRequested?.Invoke(rate);
        _view.RenameSubmitted += Rename;
        _view.RenameRequested += OpenRenameDialog;
        _view.TypeChosen += Retype;
        _view.WaypointFilterChosen += SetWaypointFilter;
        _view.HighlightClearPressed += () => HighlightContract(0);
        _view.MissionPicked += OnMissionPicked; // plan 636
        _view.OpenContractPressed += OpenSelectedContract;
        _view.WaypointTargetPressed += ToggleWaypointTarget;
        _map.Selected += OnMapSelected;
        _map.WaypointPicked += SelectWaypoint;
    }

    public override void _ExitTree()
    {
        _map.Selected -= OnMapSelected;
        _map.WaypointPicked -= SelectWaypoint;
    }

    // ---- entering and leaving -----------------------------------------------------------------------------------------------------

    /// <summary>Shows the station: the list read, the first row selected (else the home body focused), the map in station mode.</summary>
    public void Enter()
    {
        _active = true;
        _view.Visible = true;
        _selectedKey = null;
        _signature = "";
        _focusedBody = -1;
        _view.SetBodies(BuildBodyOrder());
        var homeRadius = _session.World.Bodies.Where(b => b.Id == _session.PadBodyId).Select(b => b.EquatorialRadius).FirstOrDefault();
        _map.EnterStation(homeRadius ?? 600_000.0);
        // Plan 484: no waypoint chosen, nothing outlined, the filter as the player left it.
        _selectedWaypoint = null;
        _map.WaypointFilter = _waypointFilter;
        _map.HighlightContract(0);
        _view.SetWaypointFilter(_waypointFilter, false);
        _view.SetWaypointPanel(null);
        Refresh(force: true);
        // Plan 755: the station opens on the last focus of this session (a vessel still listed, or a body), else on the home body; never on the
        // first listed object (an asteroid, debris or a flag is not a default focus).
        if (_lastKey is not null && _rowsByKey.TryGetValue(_lastKey, out var last) && Select(_lastKey))
            _map.AimOutwardFromVessel(last.Index); // plan 635
        else if (_lastBody >= 0)
        {
            FocusBody(_lastBody);
            _map.AimAtSpaceCentre();
        }
        else
        {
            FocusBody(_session.PadBodyId);
            _map.AimAtSpaceCentre();
        }
        _sinceRefresh = 0;
    }

    /// <summary>Hides the station and gives the screen back.</summary>
    public void Leave()
    {
        CloseConfirm();
        _view.EndRename(false);
        _selectedWaypoint = null;
        _view.SetWaypointPanel(null);
        _lastKey = _selectedKey;
        _lastBody = _selectedKey is null ? _focusedBody : -1;
        _active = false;
        _view.Visible = false;
        _map.LeaveStation();
    }

    /// <summary>The bodies, a planet followed by its moons, the star first: the order of the strip and of the keys' cycle.</summary>
    private List<(int Id, string Name, int Depth)> BuildBodyOrder()
    {
        var bodies = _session.World.Bodies;
        var byParent = bodies.Where(b => b.ParentId is not null).GroupBy(b => b.ParentId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(b => b.Id).ToList());
        var order = new List<(int, string, int)>();
        void Add(Periapsis.Sim.Bodies.BodyRecord body, int depth)
        {
            order.Add((body.Id, body.ShownName ?? Txt.Get("#PERI_map_body_n", body.Id.ToString()), depth));
            if (byParent.TryGetValue(body.Id, out var children))
            {
                foreach (var child in children)
                    Add(child, depth + 1);
            }
        }
        foreach (var root in bodies.Where(b => b.ParentId is null).OrderBy(b => b.Id))
            Add(root, 0);
        _bodyOrder = order;
        return order;
    }

    // ---- per frame ----------------------------------------------------------------------------------------------------------------

    /// <summary>Counts <paramref name="deltaSeconds"/>: the date, the notice, and at <see cref="RefreshSeconds"/> the list and the info panel.</summary>
    public void Tick(double deltaSeconds)
    {
        if (!_active)
            return;
        _view.SetClock(TrackingStationModel.FormatUniversalTime(_session.UniversalTime));
        _view.Tick(deltaSeconds);
        // Plan 692: the overlay switches, shown while the map offers an overlay.
        var overlays = _view.Overlays;
        overlays.Source = _map.Overlays;
        var offered = _map.Overlays.Entries.Any(e => e.Available());
        if (overlays.Visible != offered)
        {
            overlays.Visible = offered;
            _view.CallDeferred(nameof(TrackingStationView.Place));
        }
        if (offered)
            overlays.Refresh();
        // The map's own click can have focused a body: the list then shows no selection and the strip marks the body.
        if (_map.FocusBodyId >= 0 && _map.FocusBodyId != _focusedBody)
        {
            _selectedWaypoint = null;
            _selectedKey = null;
            _view.SetSelected(null);
            _focusedBody = _map.FocusBodyId;
            _view.SetFocusedBody(_focusedBody);
            UpdateInfo();
        }
        _sinceRefresh += deltaSeconds;
        if (_sinceRefresh >= RefreshSeconds)
        {
            _sinceRefresh = 0;
            Refresh(force: false);
        }
    }

    /// <summary>Reads the vessel list; rebuilds the drawn list when its signature or the filter changed, and refreshes the info panel.</summary>
    public void Refresh(bool force)
    {
        var list = _session.VesselList();
        _rows = TrackingStationModel.Rows(list);
        _keys = TrackingStationModel.Keys(list);
        _rowsByKey.Clear();
        foreach (var row in _rows)
            _rowsByKey[_keys[row.Index]] = row;
        _visible = _rows.Where(TypeFilter.Shows).ToList();

        var signature = TrackingStationModel.Signature(_rows) + "|" + TypeFilter.ToCfg();
        if (force || signature != _signature)
        {
            _signature = signature;
            var views = _visible.Select(row => new TrackingRowView(_keys[row.Index], TrackingStationModel.DisplayName(row), TrackingStationModel.SubtitleText(row),
                TrackingStationModel.TypeText(row), row.IsControlled)).ToList();
            _view.SetFilter(TypeFilter.AsTrackingFilter(), TrackingStationModel.Counts(_rows));
            _view.SetRows(views, _selectedKey, _rows.Count == 0 ? TrackingStationModel.EmptyText : TrackingStationModel.EmptyFilterText);
        }

        // The selection follows its key: a key that is gone (the vessel was removed or destroyed) falls back to the first row, else to the home body.
        if (_selectedKey is not null && !_rowsByKey.ContainsKey(_selectedKey))
        {
            _selectedKey = null;
            FocusBody(_session.PadBodyId); // plan 755: the home body, not the first listed object
        }
        else if (_selectedKey is not null && _rowsByKey.TryGetValue(_selectedKey, out var current) && _map.FocusVesselIndex != current.Index)
        {
            // The key now names another index (control switched, an earlier vessel was removed): the map's focus follows.
            _map.FocusVessel(current.Index);
        }
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        UpdateMissions();
        UpdateWaypointPanel();
        if (_selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row) || _session.TrackingInfoFor(row.Index) is not { } info)
        {
            _view.SetInfo(null);
            UpdateBodyTarget();
            return;
        }
        UpdateBodyTarget();
        _view.SetInfo(new TrackingInfoView(
            TrackingStationModel.DisplayName(row),
            TrackingStationModel.TypeText(row),
            TrackingStationModel.InfoRows(row, info),
            TrackingStationRules.Fly(row),
            TrackingStationRules.Recover(row, _session.PadBodyId),
            TrackingStationRules.Terminate(row),
            TrackingStationRules.Retype(row) is null ? row.TypeName ?? VesselTypes.Ship : null,
            TrackingStationRules.Target(row), row.IsTarget,
            TrackingStationRules.TrackText(row)));
    }

    /// <summary>Plan 688: Track / Stop tracking for the selected asteroid (the station's list then reads its new state at once).</summary>
    public void ToggleTracking()
    {
        if (_selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row) || row.SpaceObject is not { } rock)
            return;
        _session.SetSpaceObjectTracked(row.Index, !rock.Tracked);
        Refresh(force: true);
    }

    // ---- the target (Plan 416) -----------------------------------------------------------------------------------------------

    /// <summary>The focused body's panel: its name and Set as target; hidden while a vessel is selected.</summary>
    private void UpdateBodyTarget()
    {
        if (_selectedKey is not null || _focusedBody < 0 || _selectedWaypoint is not null)
        {
            _view.SetBodyTarget(null, false, null);
            return;
        }
        var name = Txt.Get("#PERI_map_body_n", _focusedBody.ToString());
        foreach (var body in _session.World.Bodies)
        {
            if (body.Id == _focusedBody)
                name = DemoFreePlaySession.DebugBodyName(body);
        }
        _view.SetBodyTarget(name, _session.TargetBodyId == _focusedBody, null);
    }

    /// <summary>Set as target / Clear target for the selected vessel (the controlled vessel is the one that targets, so it is refused for itself).</summary>
    public void ToggleVesselTarget()
    {
        if (_selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row) || TrackingStationRules.Target(row) is not null)
            return;
        if (row.IsTarget)
            _session.ClearTarget();
        else
            _session.SetTarget(row.Index);
        Refresh(force: true);
    }

    /// <summary>Set as target / Clear target for the focused body.</summary>
    public void ToggleBodyTarget()
    {
        if (_focusedBody < 0)
            return;
        if (_session.TargetBodyId == _focusedBody)
            _session.ClearTarget();
        else
            _session.SetTargetBody(_focusedBody);
        UpdateBodyTarget();
    }

    // ---- survey waypoints (plan 484) ------------------------------------------------------------------------------------------------

    /// <summary>The waypoint filter's choice: the map draws by it (the chosen contract's waypoints stay whatever it says).</summary>
    public void SetWaypointFilter(WaypointFilter filter)
    {
        _waypointFilter = filter;
        _map.WaypointFilter = filter;
        _view.SetWaypointFilter(filter, _map.HighlightedContractId != 0);
    }

    /// <summary>Outlines the waypoints of contract <paramref name="contractId"/> in the map (0 clears the outline).</summary>
    public void HighlightContract(int contractId)
    {
        _map.HighlightContract(contractId);
        _view.SetWaypointFilter(_waypointFilter, contractId != 0);
    }

    /// <summary>
    /// "View in tracking station" of Mission Control: outlines the contract's waypoints, selects the first of them (its panel says which contract it is) and aims the map at them. Every waypoint of the contract is
    /// drawn whatever the filter says. False when the contract has no waypoint left to show.
    /// </summary>
    public bool ViewContract(int contractId)
    {
        // Plan 636: a contract with a target orbit shows the orbit (the waypoints, when it has them too, are outlined with it).
        var orbit = _session.ContractTargets(true).Orbits.FirstOrDefault(o => o.ContractId == contractId);
        var sites = new List<ContractWaypointTarget>();
        if (_session.Contracts?.Book.Find(contractId) is { IsAlive: true } contract)
        {
            foreach (var p in contract.Parameters)
            {
                if (_session.ContractWaypointFor(contractId, p.Id) is { } waypoint)
                    sites.Add(waypoint);
            }
        }
        // Plan 644: a viewed offer is listed whatever the filter was (the list holds accepted contracts only under "Accepted only"), so the list opens on All.
        if (_session.Contracts?.Book.Find(contractId) is { State: ContractState.Offered })
            SetWaypointFilter(WaypointFilter.All);
        if (sites.Count == 0)
        {
            if (orbit is null)
            {
                // Plan 793: a contract with a place (biome and situation) shows the body with its area overlay on.
                if (_session.ContractAreaOf(contractId) is { } area && _session.World.Bodies.FirstOrDefault(b => b.Name == area.Body) is { Name: not null } areaBody)
                {
                    _selectedWaypoint = null;
                    _selectedOrbit = null;
                    _selectedKey = null; // plan 1170: see ShowOrbit
                    _view.SetSelected(null);
                    HighlightContract(contractId);
                    _map.ViewContractArea(contractId, areaBody.Id);
                    _focusedBody = _map.FocusBodyId;
                    _view.SetFocusedBody(_focusedBody);
                    UpdateInfo();
                    return true;
                }
                return ViewStranded(_session.StrandedVesselIndex(contractId));
            }
            ShowOrbit(orbit);
            return true;
        }
        HighlightContract(contractId);
        _map.AimAtWaypoints(sites[0].BodyId, sites.Select(s => s.BodyFixedUnit).ToList());
        SelectWaypoint(contractId, sites[0].ParameterId);
        return true;
    }

    // ---- missions (plan 636) --------------------------------------------------------------------------------------------------------

    private (int Contract, int Parameter)? _selectedOrbit;

    /// <summary>The contract orbit the Missions list has chosen, or null.</summary>
    public (int Contract, int Parameter)? SelectedOrbit => _selectedOrbit;

    /// <summary>Focuses the orbit's body, frames the whole orbit and outlines its contract.</summary>
    private void ShowOrbit(ContractOrbitTarget orbit)
    {
        _selectedWaypoint = null;
        _selectedOrbit = (orbit.ContractId, orbit.ParameterId);
        // Plan 1170: no vessel stays selected, or Refresh would pull the focus back to it (the active craft on open, the clicked row's vessel after a list click).
        _selectedKey = null;
        _view.SetSelected(null);
        HighlightContract(orbit.ContractId);
        _map.AimAtOrbit(orbit);
        _focusedBody = _map.FocusBodyId;
        _view.SetFocusedBody(_focusedBody);
        UpdateInfo();
    }

    /// <summary>Plan 644: selects the stranded vessel of a rescue (the station lists it under All), focuses it and turns the camera to it; its orbit is the selected vessel's. False for an index that is not a vessel.</summary>
    private bool ViewStranded(int index)
    {
        if (index < 0)
            return false;
        if (!TypeFilter.IsAll)
            SetFilter(TrackingFilter.All);
        Refresh(force: true);
        if (!_keys.TryGetValue(index, out var key) || !Select(key))
            return false;
        _map.AimOutwardFromVessel(index);
        return true;
    }

    private void OnMissionPicked(TrackingStationView.MissionRow row)
    {
        if (!_active)
            return;
        if (row.Vessel)
        {
            ViewStranded(_session.StrandedVesselIndex(row.ContractId));
            return;
        }
        if (row.Orbit)
        {
            if (_session.ContractTargets(true).Orbits.FirstOrDefault(o => o.ContractId == row.ContractId && o.ParameterId == row.ParameterId) is { } orbit)
                ShowOrbit(orbit);
            return;
        }
        _selectedOrbit = null;
        if (_session.ContractWaypointFor(row.ContractId, row.ParameterId) is { } waypoint)
        {
            _map.AimAtWaypoints(waypoint.BodyId, new[] { waypoint.BodyFixedUnit });
            SelectWaypoint(row.ContractId, row.ParameterId);
        }
    }

    private void UpdateMissions()
    {
        var targets = _session.ContractTargets(true);
        var rows = new List<TrackingStationView.MissionRow>();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var orbit in targets.Orbits)
        {
            // Plan 644: the list obeys its filter ("Accepted only" lists accepted contracts only); a viewed offer is shown by switching the filter to All.
            if (!TrackingWaypointRules.Visible(_waypointFilter, orbit.Offered, false))
                continue;
            var text = orbit.Title + ": " + orbit.ShownBody + " orbit " + (orbit.PeriapsisAltitude / 1000.0).ToString("0.#", inv) + "-" + (orbit.ApoapsisAltitude / 1000.0).ToString("0.#", inv) + " km, " + orbit.InclinationDegrees.ToString("0.#", inv) + " deg";
            rows.Add(new TrackingStationView.MissionRow(text, true, orbit.ContractId, orbit.ParameterId, _selectedOrbit is { } o && o.Contract == orbit.ContractId && o.Parameter == orbit.ParameterId));
        }
        foreach (var waypoint in targets.Waypoints)
        {
            if (!TrackingWaypointRules.Visible(_waypointFilter, waypoint.Offered, false))
                continue;
            rows.Add(new TrackingStationView.MissionRow(waypoint.NumberedTitle + " (" + waypoint.Label + ")", false, waypoint.ContractId, waypoint.ParameterId,
                _selectedWaypoint is { } w && w.Contract == waypoint.ContractId && w.Parameter == waypoint.ParameterId));
        }
        // Plan 644: an accepted rescue's stranded vessel (it is not an offer, so every filter but Off lists it).
        if (_waypointFilter != WaypointFilter.Off && _session.Contracts is { } engine)
        {
            foreach (var contract in engine.Active)
            {
                var index = _session.StrandedVesselIndex(contract.Id);
                if (index < 0)
                    continue;
                var selected = _selectedKey is not null && _keys.TryGetValue(index, out var key) && key == _selectedKey;
                rows.Add(new TrackingStationView.MissionRow(_session.MissionControl.TitleOf(contract) + ": " + (_session.World.Vessels[index].Vessel.Name ?? "stranded"), false, contract.Id, 0, selected, Vessel: true));
            }
        }
        _view.SetMissions(rows);
    }

    /// <summary>A click on a waypoint (or the first of a viewed contract): its panel is shown and its contract's waypoints are outlined with it.</summary>
    public void SelectWaypoint(int contractId, int parameterId)
    {
        if (!_active || _session.ContractWaypointFor(contractId, parameterId) is null)
            return;
        _selectedKey = null;
        _view.SetSelected(null);
        _selectedWaypoint = (contractId, parameterId);
        // The map keeps the camera where it is: the body it has the focus on stays the focus (a changed focus would drop the selection).
        _focusedBody = _map.FocusBodyId;
        _view.SetFocusedBody(_focusedBody);
        HighlightContract(contractId);
        UpdateInfo();
    }

    private void UpdateWaypointPanel()
    {
        if (_selectedWaypoint is not { } chosen)
        {
            _view.SetWaypointPanel(null);
            return;
        }
        if (_session.ContractWaypointFor(chosen.Contract, chosen.Parameter) is not { } waypoint || _session.Contracts?.Book.Find(chosen.Contract) is not { } contract)
        {
            _selectedWaypoint = null;
            _view.SetWaypointPanel(null);
            return;
        }
        var parameter = contract.Parameters.FirstOrDefault(p => p.Id == chosen.Parameter);
        var isTarget = _session.TargetWaypoint is { } target && target.ContractId == chosen.Contract && target.ParameterId == chosen.Parameter;
        _view.SetWaypointPanel(new TrackingWaypointView(
            waypoint.NumberedTitle,
            Periapsis.Sim.Contracts.ContractPrestigeRules.Stars(contract.Prestige),
            waypoint.SiteText + " (" + waypoint.Label + ")",
            waypoint.Description,
            parameter is null ? "" : _session.SurveyPlaceText(parameter),
            isTarget,
            _session.World.Vessels.Count <= DemoFreePlaySession.PrimaryVesselIndex ? Txt.Get("#PERI_tsc_no_vessel_to_target_from") : null));
    }

    /// <summary>"Open in Mission Control" of the selected waypoint's panel: the host leaves the station and shows the contract.</summary>
    public void OpenSelectedContract()
    {
        if (_selectedWaypoint is { } chosen)
            OpenContractRequested?.Invoke(chosen.Contract);
    }

    /// <summary>"Set as target" / "Clear target" of the selected waypoint.</summary>
    public void ToggleWaypointTarget()
    {
        if (_selectedWaypoint is not { } chosen)
            return;
        if (_session.TargetWaypoint is { } target && target.ContractId == chosen.Contract && target.ParameterId == chosen.Parameter)
        {
            _session.ClearTarget();
        }
        else if (_session.SetTargetWaypoint(chosen.Contract, chosen.Parameter) is { } refusal)
        {
            _view.ShowNotice(refusal);
        }
        UpdateWaypointPanel();
    }

    // ---- selection ----------------------------------------------------------------------------------------------------------------

    /// <summary>Selects the row with <paramref name="key"/>: the list marks it, the info panel shows it and the map focuses it. False when no such row.</summary>
    public bool Select(string key)
    {
        if (!_rowsByKey.TryGetValue(key, out var row))
            return false;
        _selectedWaypoint = null;
        _selectedOrbit = null;
        _selectedKey = key;
        _focusedBody = -1;
        _view.SetFocusedBody(-1);
        _view.SetSelected(key);
        if (_map.FocusVesselIndex != row.Index || _map.FocusBodyId >= 0)
            _map.FocusVessel(row.Index);
        UpdateInfo();
        return true;
    }

    private void OnMapSelected(int index)
    {
        if (!_active || !_keys.TryGetValue(index, out var key) || key == _selectedKey)
            return;
        // A click on a dot of a vessel the filter hides still selects it, by switching the filter to All.
        if (!_visible.Any(r => r.Index == index) && !TypeFilter.IsAll)
            SetFilter(TrackingFilter.All);
        Select(key);
    }

    /// <summary>The filter row's choice: the list is rebuilt under it (the selection stays).</summary>
    public void SetFilter(TrackingFilter filter)
    {
        TypeFilter.SetFromTrackingFilter(filter);
        Refresh(force: true);
    }

    /// <summary>Focuses a body (the strip's button): the selection is cleared and the camera never ends inside it.</summary>
    public void FocusBody(int bodyId)
    {
        _selectedWaypoint = null;
        _selectedKey = null;
        _view.SetSelected(null);
        _map.FocusBody(bodyId);
        _focusedBody = bodyId;
        _view.SetFocusedBody(bodyId);
        UpdateInfo();
    }

    /// <summary>Plan 385: puts the camera back on the selected vessel; with none selected (a body has the focus), on the controlled vessel's row. False when there is no such row.</summary>
    public bool RefocusVessel()
    {
        var key = _selectedKey ?? KeyOf(DemoFreePlaySession.PrimaryVesselIndex);
        return key is not null && Select(key);
    }

    /// <summary>Walks the focus one place: the bodies of the strip in order, then the visible rows, then round again.</summary>
    public void Cycle(int direction)
    {
        var slots = new List<(bool IsBody, int Id, string? Key)>();
        foreach (var body in _bodyOrder)
            slots.Add((true, body.Id, null));
        foreach (var row in _visible)
            slots.Add((false, row.Index, _keys[row.Index]));
        if (slots.Count == 0)
            return;
        var current = -1;
        for (var i = 0; i < slots.Count; i++)
        {
            if (_selectedKey is not null ? slots[i].Key == _selectedKey : slots[i].IsBody && slots[i].Id == _focusedBody)
            {
                current = i;
                break;
            }
        }
        var next = ((current < 0 ? (direction > 0 ? -1 : 0) : current) + direction + slots.Count) % slots.Count;
        var slot = slots[next];
        if (slot.IsBody)
            FocusBody(slot.Id);
        else
            Select(slot.Key!);
    }

    // ---- rename and retype (plan 344) -------------------------------------------------------------------------------------------------

    private Ui.RenameDialog? _renameDialog;

    /// <summary>The open rename dialog (plan 627; the harness fills and confirms it), or null.</summary>
    public Ui.RenameDialog? RenameDialog => _renameDialog;

    /// <summary>
    /// Plan 627: the shared rename dialog for the selected vessel (any kind). A flag's also holds its plaque text. OK renames (a blank name is refused with a notice); Cancel or
    /// Escape changes nothing.
    /// </summary>
    public void OpenRenameDialog()
    {
        if (_renameDialog is not null || _selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row))
            return;
        var isFlag = row.Kind == Periapsis.Sim.World.VesselKind.Flag;
        var plaque = isFlag && row.Index >= 0 && row.Index < _session.World.Vessels.Count ? _session.World.Vessels[row.Index].PlaqueText ?? "" : "";
        _renameDialog = new Ui.RenameDialog(Txt.Get("#PERI_ts_rename"),_session.DialogText("#autoLOC_226963", "Site Name:"), isFlag ? _session.DialogText("#autoLOC_226969", "Plaque Text:") : null,
            _session.DialogText("#autoLOC_226975", "OK"), _session.DialogText("#autoLOC_226976", "Cancel"), row.Name, plaque);
        _renameDialog.Confirmed += (name, newPlaque) =>
        {
            var index = row.Index;
            CloseRenameDialog();
            if (VesselTypes.CleanName(name) is null)
            {
                _view.ShowNotice("A vessel needs a name");
                return;
            }
            var refusal = isFlag ? _session.EditFlag(index, name, newPlaque) : _session.RenameVesselTo(index, name);
            if (refusal is not null)
                _view.ShowNotice(refusal);
            else
                SaveEdit(index, Txt.Get("#PERI_tsc_renamed_to", VesselTypes.CleanName(name) ?? ""));
        };
        _renameDialog.Cancelled += CloseRenameDialog;
        _view.AddChild(_renameDialog);
    }

    private void CloseRenameDialog()
    {
        if (_renameDialog is null)
            return;
        _view.RemoveChild(_renameDialog);
        _renameDialog.QueueFree();
        _renameDialog = null;
    }

    /// <summary>Gives the selected vessel the name <paramref name="text"/> (the view's save of an edit); an unchanged or blank name changes nothing. The selection follows the vessel to its new key.</summary>
    public void Rename(string text)
    {
        if (_selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row))
            return;
        var cleaned = VesselTypes.CleanName(text);
        if (cleaned is null)
        {
            _view.ShowNotice("A vessel needs a name");
            return;
        }
        if (cleaned == row.Name)
            return;
        if (_session.RenameVesselTo(row.Index, cleaned) is { } refusal)
        {
            _view.ShowNotice(refusal);
            return;
        }
        SaveEdit(row.Index, Txt.Get("#PERI_tsc_renamed_to", cleaned));
    }

    /// <summary>Gives the selected craft the type <paramref name="typeName"/>: the list, its filters and the map colours update at once.</summary>
    public void Retype(string typeName)
    {
        if (_selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row) || (row.TypeName ?? "") == typeName)
            return;
        if (_session.SetVesselTypeTo(row.Index, typeName) is { } refusal)
        {
            _view.ShowNotice(refusal);
            return;
        }
        SaveEdit(row.Index, row.Name + " is now a " + typeName.ToLowerInvariant());
    }

    /// <summary>After a rename or retype of the vessel at <paramref name="index"/>: the keys are read again, the selection moves to the vessel's new key, the list is rebuilt and the game autosaved.</summary>
    private void SaveEdit(int index, string what)
    {
        var keys = TrackingStationModel.Keys(_session.VesselList());
        _selectedKey = keys.TryGetValue(index, out var key) ? key : null;
        if (!_autosave("tracking station"))
            GD.Print("[Periapsis.Godot] tracking station: nothing saved (the flight belongs to no game)");
        Refresh(force: true);
        _view.ShowNotice(what);
    }

    // ---- actions ------------------------------------------------------------------------------------------------------------------

    /// <summary>Fly: control moves to the selected vessel (it stays with the controlled one), and the host leaves for the flight.</summary>
    public void Fly()
    {
        if (_selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row))
            return;
        if (TrackingStationRules.Fly(row) is { } refusal)
        {
            _view.ShowNotice(Txt.Get("#PERI_tsc_cannot_fly", refusal));
            return;
        }
        if (!row.IsControlled && _session.SwitchControlTo(row.Index) is { } failed)
        {
            _view.ShowNotice(Txt.Get("#PERI_tsc_cannot_take_control", failed));
            return;
        }
        FlyRequested?.Invoke();
    }

    /// <summary>Terminate or Recover of the selected vessel: opens the confirm. Nothing is removed before it is answered.</summary>
    public void AskToRemove(VesselRemoval how)
    {
        if (_confirm is not null || _selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row))
            return;
        var refusal = how == VesselRemoval.Recover ? TrackingStationRules.Recover(row, _session.PadBodyId) : TrackingStationRules.Terminate(row);
        if (refusal is not null)
        {
            _view.ShowNotice(refusal);
            return;
        }
        var crew = _session.TrackingInfoFor(row.Index)?.Crew.Count ?? 0;
        var title = how == VesselRemoval.Recover ? TrackingStationModel.RecoverTitle(row.Name) : TrackingStationModel.TerminateTitle(row.Name);
        var text = how == VesselRemoval.Recover ? TrackingStationModel.RecoverText(crew, _session.RecoveryPreview(row.Index)) : TrackingStationModel.TerminateText(crew, _session.CrewReturnsAtOnce, _session.CrewRespawnHours);
        _confirming = how;
        _confirm = new ConfirmDialog(title, text, Periapsis.Data.Localization.OwnText.Get(how == VesselRemoval.Recover ? "#PERI_ts_recover" : "#PERI_ts_terminate"));
        _confirm.Confirmed += ConfirmRemoval;
        _confirm.Cancelled += CloseConfirm;
        _modalLayer.AddChild(_confirm);
    }

    /// <summary>Plan 1582: Clear debris: opens the confirm naming how many vessels will go (none: a notice). Nothing is removed before it is answered.</summary>
    public void AskToClearDebris()
    {
        if (_confirm is not null)
            return;
        var count = _session.DebrisToClear().Count;
        if (count == 0)
        {
            _view.ShowNotice(TrackingStationModel.ClearDebrisText(0));
            return;
        }
        _confirm = new ConfirmDialog(TrackingStationModel.ClearDebrisTitle(), TrackingStationModel.ClearDebrisText(count), Periapsis.Data.Localization.OwnText.Get("#PERI_ts_clear_debris"));
        _confirm.Confirmed += ConfirmClearDebris;
        _confirm.Cancelled += CloseConfirm;
        _modalLayer.AddChild(_confirm);
    }

    private void ConfirmClearDebris()
    {
        CloseConfirm();
        var removed = _session.ClearDebris();
        _view.ShowNotice(TrackingStationModel.ClearDebrisDone(removed));
        _selectedKey = null;
        if (!_autosave("tracking station"))
            GD.Print("[Periapsis.Godot] tracking station: nothing saved (the flight belongs to no game)");
        Refresh(force: true);
        if (_visible.Count > 0)
            Select(_keys[_visible[0].Index]);
        else
            FocusBody(_session.PadBodyId);
    }

    private RecoverySummaryWindow? _recoverySummary;

    /// <summary>Plan 415: the recovery summary window that is open, or null.</summary>
    public RecoverySummaryWindow? OpenSummary => _recoverySummary;

    /// <summary>Plan 415: closes the recovery summary.</summary>
    public void CloseSummary()
    {
        if (_recoverySummary is null)
            return;
        _modalLayer.RemoveChild(_recoverySummary);
        _recoverySummary.QueueFree();
        _recoverySummary = null;
    }

    /// <summary>Closes the confirm without doing anything.</summary>
    public void CloseConfirm()
    {
        if (_confirm is null)
            return;
        _modalLayer.RemoveChild(_confirm);
        _confirm.QueueFree();
        _confirm = null;
    }

    private void ConfirmRemoval()
    {
        var how = _confirming;
        CloseConfirm();
        if (_selectedKey is null || !_rowsByKey.TryGetValue(_selectedKey, out var row))
            return;
        // Plan 2070: the body the camera is at now (the vessel's dominant body) is where it stays once the vessel is gone; no other vessel is picked.
        var viewBody = _map.CameraBodyId;
        if (_session.RemoveVessel(row.Index, how) is { } refusal)
        {
            _view.ShowNotice(refusal);
            return;
        }
        _view.ShowNotice(_session.LastRemoval is { } record ? TrackingStationModel.RemovalMessage(record) : Periapsis.Data.Localization.OwnText.Get("#PERI_ts_removed"));
        // Plan 415: a recovery ends in the summary window.
        if (how == VesselRemoval.Recover && _session.LastRecovery is { } summary)
        {
            _recoverySummary = new RecoverySummaryWindow(summary);
            _recoverySummary.Closed += CloseSummary;
            _modalLayer.AddChild(_recoverySummary);
        }
        _selectedKey = null;
        if (!_autosave("tracking station"))
            GD.Print("[Periapsis.Godot] tracking station: nothing saved (the flight belongs to no game)");
        Refresh(force: true);
        FocusBody(viewBody);
    }

    // ---- keys ---------------------------------------------------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!_active || @event is not InputEventKey { Pressed: true, Echo: false } key)
            return;
        switch (key.Keycode)
        {
            case Key.Escape:
                // A confirm takes Escape itself (it is answered in its own _Input); with none open Escape goes back.
                BackRequested?.Invoke();
                break;
            case Key.Bracketleft:
                Cycle(-1);
                break;
            case Key.Bracketright:
                Cycle(+1);
                break;
            case Key.Tab:
                Cycle(key.ShiftPressed ? -1 : +1);
                break;
            default:
                // Plan 385: the refocus key (End) returns to the selected vessel, or to the controlled one when a body has the focus.
                if (_map.Bindings.Matches("camera.focus_primary_craft", key))
                {
                    RefocusVessel();
                    break;
                }
                return;
        }
        GetViewport().SetInputAsHandled();
    }
}
