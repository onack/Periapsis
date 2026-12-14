// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Linq;
using Godot;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 636's part of the <c>mission-control</c> scenario: an accepted satellite contract (a retrograde orbit) is opened in the tracking station from Mission Control; the station draws its target orbit with
/// Ap/Pe, AN/DN and direction chevrons, lists it under Missions, and the list row focuses it. Screenshot: <c>mc-station-orbit.png</c>. The numbers are in the JSON under <c>orbitView</c>.
/// </summary>
public sealed partial class MissionControlCheck
{
    private int _orbitViewId;

    private void BuildOrbitViewSteps()
    {
        Do(() =>
        {
            var contract = NewOrbitContract(HomeBody().Name ?? "");
            // Plan 2355 slice E(d): from the home body (its atmosphere top and radius), as the stock 160 to 280 km.
            contract.Parameters[0].PeriapsisAltitude = HomeAltitude(0.2);
            contract.Parameters[0].ApoapsisAltitude = HomeAltitude(0.35);
            contract.Parameters[0].InclinationDegrees = 120; // retrograde
            _orbitViewId = Offer(contract);
            Check(Session.AcceptContract(_orbitViewId) is null, "the satellite contract must be accepted");
            var window = Flight.Hub!.View.OpenMissionControl(Session, true);
            window.ShowTab(MissionControlTab.Active);
        });
        WaitSeconds(0.5);
        Do(() => Window!.Select(_orbitViewId));
        WaitSeconds(0.5);
        Do(() =>
        {
            Check(Window!.ViewInStationButton.Visible, "a satellite contract must offer View in tracking station");
            Press(Window.ViewInStationButton);
        });
        WaitUntil(() => Flight.TrackingActive && Flight.StationMap is { Active: true }, 30, "the tracking station on the orbit");
        WaitSeconds(1.5);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var line = map.LastSet.Lines.FirstOrDefault(l => l.Kind == OrbitLineKind.Contract);
            var markers = map.LastSet.ContractMarkers.Where(m => m.Key.Contains((_orbitViewId * 16 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)).ToList();
            var chevrons = map.Markers.ChevronScreen;
            var missions = Flight.Tracking!.View.MissionButtons.Select(b => b.Text).ToList();
            var orbit = map.ContractTargets.Orbits.First(o => o.ContractId == _orbitViewId);
            _report["orbitView"] = new
            {
                inclinationDegrees = orbit.Elements.InclinationDegrees,
                periapsisAltitude = orbit.PeriapsisAltitude,
                apoapsisAltitude = orbit.ApoapsisAltitude,
                lineDrawn = line is not null,
                markerKinds = markers.Select(m => m.Kind.ToString()).ToList(),
                chevronsOnScreen = chevrons.Count,
                chevronAnglesDegrees = chevrons.Values.Select(c => Math.Round(c.Angle * 180.0 / Math.PI, 1)).ToList(),
                missions,
                selectedOrbit = Flight.Tracking.SelectedOrbit is { } chosen ? chosen.Contract : 0,
                highlighted = map.HighlightedContractId,
                cameraRadii = map.Camera.OrbitMetres / (HomeBody().EquatorialRadius ?? 600_000.0),
            };
            Check(line is not null, "the station must draw the target orbit");
            Check(markers.Any(m => m.Kind == ContractMarkerKind.AscendingNode) && markers.Any(m => m.Kind == ContractMarkerKind.DescendingNode), "the target orbit must carry AN and DN markers");
            Check(markers.Count(m => m.Kind == ContractMarkerKind.Direction) == OrbitLines.ContractDirectionChevrons, "the target orbit must carry its direction chevrons");
            Check(chevrons.Count >= 2, $"the direction chevrons must be on screen (read {chevrons.Count})");
            Check(Math.Abs(orbit.Elements.InclinationDegrees - 120.0) < 1e-6, "the target orbit must have the contract's inclination");
            Check(missions.Any(m => m.Contains("orbit", StringComparison.OrdinalIgnoreCase)), "the Missions list must hold the target orbit");
            Check(Flight.Tracking.SelectedOrbit is { } sel && sel.Contract == _orbitViewId, "View in tracking station must select the orbit");
            // Plan 1170: the camera focus is the orbit's body, not the active craft (a refresh must not pull it back).
            Check(map.FocusBodyId == orbit.BodyId && map.FocusVesselIndex == -1, $"View in tracking station must focus the orbit's body (body {map.FocusBodyId}, vessel {map.FocusVesselIndex}, want body {orbit.BodyId})");
            Shot("mc-station-orbit.png");
        });
        // The Missions list focuses an orbit too: pressing its row selects it again.
        Do(() =>
        {
            var row = Flight.Tracking!.View.MissionButtons.First(b => b.Name.ToString().StartsWith("MissionOrbit_", StringComparison.Ordinal));
            Press(row);
        });
        WaitSeconds(1.5);
        Do(() =>
        {
            Check(Flight.Tracking!.SelectedOrbit is { } again && again.Contract == _orbitViewId, "a Missions row must focus its orbit");
            var focusMap = Flight.StationMap!;
            var wantBody = focusMap.ContractTargets.Orbits.First(o => o.ContractId == _orbitViewId).BodyId;
            Check(focusMap.FocusBodyId == wantBody && focusMap.FocusVesselIndex == -1, $"a Missions row must focus the orbit's body (body {focusMap.FocusBodyId}, vessel {focusMap.FocusVesselIndex}, want body {wantBody})");
            Flight.LeaveTrackingStation();
            Check(Session.CancelContract(_orbitViewId) is null, "the satellite contract must be given up again");
        });
        WaitSeconds(0.5);
        BuildRescueStationSteps(); // plan 644
        BuildAreaStationSteps(); // plan 793
    }
}
