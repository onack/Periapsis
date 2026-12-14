// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Globalization;
using System.Linq;
using Godot;
using Periapsis.GodotHead.Map;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 484's part of the <c>mission-control</c> scenario: difficulty stars and contract numbers on every row and detail of Mission Control and in the in-flight tracker, a survey with several sites, "View in tracking
/// station" with the cyan outline and the waypoint filter, a click on a waypoint filling the side panel, "Open in Mission Control" back, the launch sites of the home body, and a waypoint as the target in flight.
/// Screenshots: <c>mc-numbers-stars</c>, <c>tr-view-contract</c>, <c>tr-waypoint-panel</c>, <c>mc-from-station</c>, <c>tr-launch-sites</c>, <c>mc-flight-target</c>.
/// </summary>
public sealed partial class MissionControlCheck
{
    private int _uiOfferId;
    private int _uiOtherId;
    private int _uiAcceptedId;

    /// <summary>A survey with one site per given place (the one-site fixture of <see cref="NewSurveyContract"/> copied for the others).</summary>
    private Contract NewMultiSurvey(string home, ContractPrestige prestige, params (double Latitude, double Longitude)[] sites)
    {
        var c = NewSurveyContract(home, sites[0].Latitude, sites[0].Longitude);
        c.Prestige = prestige;
        var first = c.Parameters[0];
        for (var i = 1; i < sites.Length; i++)
        {
            c.Parameters.Add(new ContractParameter
            {
                Id = i + 1,
                Kind = ParameterKind.SurveyPoint,
                Body = home,
                Latitude = sites[i].Latitude,
                Longitude = sites[i].Longitude,
                RangeMetres = first.RangeMetres,
                Band = first.Band,
                BandThreshold = first.BandThreshold,
                ExperimentId = first.ExperimentId,
                NeedsEva = first.NeedsEva,
                SiteName = first.SiteName,
                TitleKey = first.TitleKey,
            });
        }
        return c;
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Plan 2351: the latitude and longitude (degrees) of the pad's own launch-site marker, so the tracking station aims at it on any home body. The stock
    /// pad constants only when the session holds no marker (stock install: the same place).
    /// </summary>
    private (double Latitude, double Longitude) PadAimDegrees()
    {
        if (Session.StationLaunchSites.FirstOrDefault(s => s.Site == SpawnSite.Pad) is not { } pad)
            return (DemoFreePlaySession.StockPadLatitudeDegrees, DemoFreePlaySession.StockPadLongitudeDegrees);
        var (lat, lon, _) = BodyFixedFrame.ToSpherical(pad.BodyFixedUnit); // atan2(Y, X): the frame the marker's unit is in (not the elevation map's)
        return (lat * 180.0 / Math.PI, lon * 180.0 / Math.PI);
    }

    /// <summary>Block F3: stars and numbers, the station's view of a contract, the side panel, the way back, the launch sites.</summary>
    private void BuildContractUiSteps()
    {
        Do(() =>
        {
            var home = HomeBody().Name ?? "";
            var lat = DemoFreePlaySession.StockPadLatitudeDegrees;
            var lon = DemoFreePlaySession.StockPadLongitudeDegrees;
            // Spread over some tens of kilometres, as real survey sites are (a degree of this body is about 10 km).
            _uiOfferId = Offer(NewMultiSurvey(home, ContractPrestige.Significant, (lat + 2.0, lon + 2.0), (lat - 3.0, lon + 1.0), (lat + 1.0, lon - 4.0)));
            _uiOtherId = Offer(NewMultiSurvey(home, ContractPrestige.Trivial, (lat + 6.0, lon - 2.0), (lat + 5.0, lon + 6.0)));
            _uiAcceptedId = Offer(NewMultiSurvey(home, ContractPrestige.Exceptional, (lat - 2.0, lon - 2.5), (lat - 6.0, lon + 3.0)));
            Check(Session.AcceptContract(_uiAcceptedId) is null, "the accepted survey must be accepted");
            var alive = Session.Contracts!.Book.Contracts.Where(c => c.IsAlive).ToList();
            Check(alive.All(c => c.Number > 0) && alive.Select(c => c.Number).Distinct().Count() == alive.Count, "every offered and active contract must carry its own number");
            Flight.Tracking!.SetWaypointFilter(WaypointFilter.Accepted);
            Flight.Hub!.View.OpenMissionControl(Session, true);
        });
        WaitSeconds(0.8);
        Do(() =>
        {
            var window = Window!;
            window.ShowTab(MissionControlTab.Available);
            window.Select(_uiOfferId);
        });
        WaitSeconds(0.5);
        Do(() =>
        {
            var window = Window!;
            var number = Session.Contracts!.Book.Find(_uiOfferId)!.Number;
            _report["uiRows"] = window.RowTexts.ToArray();
            Check(window.RowTexts.All(t => t.StartsWith("#", StringComparison.Ordinal) || t.Contains("Milestone", StringComparison.Ordinal)), "every row must start with the contract's number");
            Check(window.RowStarCount(_uiOfferId) == 2 && window.RowStarCount(_uiOtherId) == 1, $"the rows must draw one to three stars by difficulty (read {window.RowStarCount(_uiOfferId)} and {window.RowStarCount(_uiOtherId)})");
            Check(window.DetailStars == 2, $"the detail must draw the contract's stars (read {window.DetailStars})");
            Check(window.DetailLines.Any(l => l.StartsWith("#" + Number(number) + " ", StringComparison.Ordinal)), "the detail's title must carry the number");
            Check(window.DetailLines.Any(l => l.Contains("Site 1 of 3 (" + Number(number) + "-1)", StringComparison.Ordinal)), "a waypoint must say which site of the contract it is");
            Check(window.DetailLines.Any(l => l.Contains("of the space centre", StringComparison.Ordinal)), "a waypoint must say where it is from the space centre");
            Check(window.ViewInStationButton.Visible, "a contract with waypoints must offer View in tracking station");
            Check(window.WaypointTargetButtons.Count == 3, $"every open waypoint must have a Set as target button (read {window.WaypointTargetButtons.Count})");
            Check(Fits(window), "the window must fit on screen");
            Shot("mc-numbers-stars.png");
            // The accepted tab too.
            window.ShowTab(MissionControlTab.Active);
            window.Select(_uiAcceptedId);
        });
        WaitSeconds(0.4);
        Do(() =>
        {
            Check(Window!.DetailStars == 3 && Window.RowStarCount(_uiAcceptedId) == 3, "an exceptional contract must draw three stars");
            Window.ShowTab(MissionControlTab.Available);
            Window.Select(_uiOfferId);
        });
        WaitSeconds(0.4);

        // View in tracking station: the contract's waypoints outlined, every one drawn whatever the filter says.
        Do(() => Press(Window!.ViewInStationButton));
        WaitUntil(() => Flight.TrackingActive && Flight.StationMap is { Active: true }, 30, "the tracking station from the contract");
        WaitSeconds(0.6);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var tracking = Flight.Tracking!;
            var number = Session.Contracts!.Book.Find(_uiOfferId)!.Number;
            Check(!Window!.Visible, "Mission Control must close when the station opens");
            Check(map.HighlightedContractId == _uiOfferId && tracking.SelectedWaypoint == (_uiOfferId, 1), "the station must outline the contract and select its first site");
            var outlined = map.Markers.Outlines.Keys.Where(k => k.StartsWith("wp" + Number(_uiOfferId) + "_", StringComparison.Ordinal)).ToList();
            _report["outlinedWaypoints"] = outlined.ToArray();
            Check(outlined.Count == 3 && map.Markers.Outlines.Values.All(c => c == Ui.UiTheme.MapWaypointHighlight), $"all three waypoints of the chosen contract must carry the cyan outline (read {outlined.Count})");
            Check(map.Markers.Texts.ContainsKey(MapView.WaypointKey(_uiAcceptedId, 1)), "an accepted contract's waypoints show under the default filter");
            // Plan 644: viewing an offer opens the list on All, so the other offers' waypoints show with it (under "Accepted only" they would not).
            Check(tracking.WaypointFilter == WaypointFilter.All && map.Markers.Texts.ContainsKey(MapView.WaypointKey(_uiOtherId, 1)), "viewing an offer must switch the filter to All, which shows another offered contract's waypoints");
            Check(map.Markers.Texts.TryGetValue(MapView.WaypointKey(_uiOfferId, 2), out var label) && label == Number(number) + "-2", $"a waypoint's label is its contract number and site (read '{label}')");
            var view = tracking.View;
            Check(view.WaypointPanelVisible && view.WaypointLines[0].StartsWith("#" + Number(number), StringComparison.Ordinal) && view.WaypointLines[1].Contains("Site 1 of 3", StringComparison.Ordinal), $"the side panel must say the contract and site (read {string.Join(" | ", view.WaypointLines)})");
            Check(view.WaypointStarCount == 2, "the side panel must draw the difficulty");
            _report["waypointPanel"] = view.WaypointLines.ToArray();
            Shot("tr-view-contract.png");
            // The filter: off leaves the chosen contract's waypoints and nothing else; all adds the other offered ones.
            tracking.SetWaypointFilter(WaypointFilter.Off);
            map.Update();
            Check(map.Markers.Texts.ContainsKey(MapView.WaypointKey(_uiOfferId, 3)) && !map.Markers.Texts.ContainsKey(MapView.WaypointKey(_uiAcceptedId, 1)), "Off must leave only the chosen contract's waypoints");
            tracking.SetWaypointFilter(WaypointFilter.All);
            map.Update();
            Check(map.Markers.Texts.ContainsKey(MapView.WaypointKey(_uiOtherId, 1)) && map.Markers.Texts.ContainsKey(MapView.WaypointKey(_uiAcceptedId, 2)), "All must draw every contract's waypoints");
            tracking.SetWaypointFilter(WaypointFilter.Accepted);
            map.Update();
            // A click on another contract's waypoint: its panel, its contract outlined instead.
            Check(map.Markers.Screen.TryGetValue(MapView.WaypointKey(_uiAcceptedId, 1), out var at), "the accepted contract's first waypoint must be on screen");
            Check(map.PickWaypoint(at) is { } picked && picked.ContractId == _uiAcceptedId && picked.ParameterId == 1, "a click on a waypoint's dot must pick it");
            tracking.SelectWaypoint(_uiAcceptedId, 1);
        });
        WaitSeconds(0.4);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var tracking = Flight.Tracking!;
            var view = tracking.View;
            Check(map.HighlightedContractId == _uiAcceptedId, "choosing another contract's waypoint must move the outline to its contract");
            Check(map.Markers.Outlines.Keys.Count(k => k.StartsWith("wp" + Number(_uiAcceptedId) + "_", StringComparison.Ordinal)) == 2, "both sites of the chosen contract must be outlined");
            Check(!map.Markers.Outlines.Keys.Any(k => k.StartsWith("wp" + Number(_uiOfferId) + "_", StringComparison.Ordinal)), "the earlier contract's outline must clear");
            Check(view.WaypointPanelVisible && view.WaypointStarCount == 3 && view.WaypointOpenButton.Visible && view.WaypointTargetButton.Visible, "the panel must offer Open in Mission Control and Set as target");
            Check(view.WaypointOpenButton.Text == "Open in Mission Control" && view.WaypointTargetButton.Text == "Set as target", "the panel's buttons must say what they do");
            _report["waypointPanel2"] = view.WaypointLines.ToArray();
            Shot("tr-waypoint-panel.png");
            Press(view.ClearHighlightButton);
            Check(map.HighlightedContractId == 0, "Clear highlight must drop the outline");
            tracking.SelectWaypoint(_uiAcceptedId, 1);
            Press(view.WaypointOpenButton);
        });
        WaitSeconds(0.6);
        Do(() =>
        {
            Check(!Flight.TrackingActive, "Open in Mission Control must leave the station");
            Check(Window is { Visible: true } && Window.SelectedId == _uiAcceptedId && Window.Tab == MissionControlTab.Active, "Mission Control must show the contract in the list it is in");
            Shot("mc-from-station.png");
            Flight.Hub!.View.OpenMissionControl(Session, false);
        });

        // The launch sites, marked on the home body.
        Do(() => Flight.EnterTrackingStation());
        WaitUntil(() => Flight.TrackingActive && Flight.StationMap is { Active: true }, 30, "the tracking station for the launch sites");
        // Far out the sites are dots; zoomed in on the home body they carry their names.
        DoThenWait(() => { var (padLat, padLon) = PadAimDegrees(); AimMapAt(padLat, padLon, 2.4, 0.25); }, 12);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var dots = map.Markers.Texts.Where(kv => kv.Key.StartsWith("ls", StringComparison.Ordinal)).ToList();
            Check(dots.Count >= 2 && dots.All(kv => kv.Value.Length == 0), "far out the launch sites must be dots without names");
            Shot("tr-launch-dots.png");
        });
        DoThenWait(() => { var (padLat, padLon) = PadAimDegrees(); AimMapAt(padLat, padLon, 1.4, 0.0); }, 12);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var sites = Session.StationLaunchSites;
            _report["launchSites"] = sites.Select(s => s.Label).ToArray();
            Check(sites.Count >= 2 && sites.Any(s => s.Site == SpawnSite.Pad) && sites.Any(s => s.Site == SpawnSite.Runway), "the station must know the space centre's pad and runway");
            var shown = map.Markers.Texts.Where(kv => kv.Key.StartsWith("ls", StringComparison.Ordinal)).ToList();
            _report["launchSiteMarkers"] = shown.Select(kv => kv.Value).ToArray();
            Check(shown.Count >= 2 && shown.Any(kv => kv.Value.Contains("launch pad", StringComparison.OrdinalIgnoreCase)) && shown.Any(kv => kv.Value.Contains("runway", StringComparison.OrdinalIgnoreCase)), "the pad and the runway must be marked with their names near the home body");
            Shot("tr-launch-sites.png");
            Flight.LeaveTrackingStation();
            Check(Session.CancelContract(_uiAcceptedId) is null, "the accepted survey must be given up again (the tracker block counts one active contract)");
        });
        WaitSeconds(0.5);
    }

    /// <summary>Block F4: in flight, the accepted waypoint under the vessel as the target, set from the tracker's row.</summary>
    private void BuildWaypointTargetSteps()
    {
        Do(() =>
        {
            var tracker = Flight.FlightHud!.ContractTracker!;
            tracker.Visible = true;
            tracker.Refresh();
            var button = tracker.TargetButton(_flightWaypointId, 1);
            Check(button is not null, "the tracker must have a Set as target button on an accepted waypoint's row");
            Check(tracker.StarCounts.Count > 0 && tracker.StarCounts.All(s => s is >= 1 and <= 3), "the tracker's contract rows must draw stars");
            Check(tracker.Lines.Any(l => l.StartsWith("#", StringComparison.Ordinal)), "the tracker's titles must carry the contract number");
            Press(button);
            Check(Session.TargetKind == TargetKind.Waypoint && Session.TargetWaypoint?.ContractId == _flightWaypointId, "pressing Set as target must make the waypoint the target");
        });
        DoThenWait(() => { }, 6);
        Do(() =>
        {
            var hud = Session.BuildFlightHudSnapshot()!.Value;
            _report["waypointTarget"] = new { kind = hud.TargetKind.ToString(), name = hud.TargetName, distance = hud.TargetDistanceMetres, surface = hud.TargetWaypointSurfaceMetres, range = hud.TargetWaypointRangeMetres };
            Check(hud.TargetKind == TargetKind.Waypoint && hud.TargetDirectionBodyFrame is not null, "the navball needs a direction to the waypoint");
            Check(hud.TargetDistanceMetres is < 500.0, $"the vessel is over the waypoint (read {hud.TargetDistanceMetres})");
            var readout = HudText.TargetReadout(hud);
            _report["waypointReadout"] = readout is { } r ? new[] { r.Name, r.Detail, r.Approach ?? "" } : Array.Empty<string>();
            Check(readout is { } line && line.Name.Contains("(waypoint)", StringComparison.Ordinal) && line.Approach is { } range && range.Contains("inside", StringComparison.Ordinal), "the HUD must say the waypoint and that the vessel is inside its range");
            Check(Session.TargetKey is { } key && key.StartsWith("wp:", StringComparison.Ordinal), "the target is saved by its key");
            Shot("mc-flight-target.png");
            Session.ClearTarget();
            Check(Session.TargetKind == TargetKind.None, "Clear target must drop it");
        });
        DoThenWait(() => { }, 3);
    }
}
