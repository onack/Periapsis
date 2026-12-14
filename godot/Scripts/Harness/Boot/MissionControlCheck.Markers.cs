// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Linq;
using Godot;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Frames;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 426's part of the <c>mission-control</c> scenario: what the contracts show where they want the player to be. In the hub an offered orbit contract and an offered survey are put in the list and the tracking
/// station shows their ghost orbit and waypoint; in flight an accepted survey waypoint under the vessel shows over the ground and in the map, with an accepted orbit target as a ghost orbit with its markers and
/// its body highlighted. Screenshots: <c>mc-station-targets</c>, <c>mc-flight-waypoint</c>, <c>mc-map-waypoint</c>, <c>mc-map-orbit</c>.
/// </summary>
public sealed partial class MissionControlCheck
{
    private int _orbitOfferId;
    private int _surveyOfferId;
    private int _flightWaypointId;
    private int _flightOrbitId;

    private Contract NewOrbitContract(string home) => new()
    {
        TypeName = ContractTypes.Satellite,
        Body = home,
        Prestige = ContractPrestige.Trivial,
        TitleKey = ContractTextKeys.SatelliteSpecificTitle,
        TitleArgs = new() { home },
        SynopsisKey = ContractTextKeys.SatelliteSpecificSynopsis,
        SynopsisArgs = new() { home },
        CompleteKey = ContractTextKeys.SatelliteSpecificComplete,
        CompleteArgs = new() { home },
        Parameters =
        {
            new ContractParameter
            {
                Id = 1,
                Kind = ParameterKind.ReachOrbit,
                Body = home,
                PeriapsisAltitude = HomeAltitude(0.1),
                ApoapsisAltitude = HomeAltitude(0.2),
                InclinationDegrees = 0,
                AltitudeTolerance = 5,
                AngleTolerance = 9,
                TitleKey = ContractTextKeys.SatelliteOrbitParameter,
                TitleArgs = new() { home, ContractTextKeys.DeviationReasonable },
            },
        },
        Rewards = new ContractRewards { AdvanceFunds = 1000, RewardFunds = 5000, RewardReputation = 5, FailureReputation = 2 },
    };

    private Contract NewSurveyContract(string home, double latitude, double longitude) => new()
    {
        TypeName = ContractTypes.Survey,
        Body = home,
        Prestige = ContractPrestige.Trivial,
        TitleKey = ContractTextKeys.SurveyTitleOne,
        TitleArgs = new() { "#autoLOC_7001056", home },
        SynopsisKey = ContractTextKeys.SurveySynopsisOne,
        SynopsisArgs = new() { home, "#autoLOC_7001056", "#autoLOC_7001066" },
        CompleteKey = ContractTextKeys.SurveyComplete,
        CompleteArgs = new() { " #autoLOC_7001056", "#autoLOC_7001066" },
        Parameters =
        {
            new ContractParameter
            {
                Id = 1,
                Kind = ParameterKind.SurveyPoint,
                Body = home,
                Latitude = latitude,
                Longitude = longitude,
                RangeMetres = 500,
                Band = WaypointBand.Ground,
                BandThreshold = 70_000,
                ExperimentId = "evaReport",
                NeedsEva = true,
                SiteName = "@" + ContractTextKeys.SurveySite + "|#autoLOC_7001056",
                TitleKey = "#autoLOC_500093",
            },
        },
        Rewards = new ContractRewards { AdvanceFunds = 3000, RewardFunds = 8000, RewardScience = 3, RewardReputation = 4, FailureReputation = 2 },
    };

    private int Offer(Contract c)
    {
        var book = Session.Contracts!.Book;
        c.Id = book.NextId++;
        book.AssignNumber(c); // plan 484
        c.State = ContractState.Offered;
        c.Agent = Session.ContractCatalogue!.Agents.First().Name;
        c.OfferedUt = Session.UniversalTime;
        c.ExpireUt = Session.UniversalTime + 5 * 86400.0;
        c.DeadlineSeconds = 50 * 86400.0;
        book.Contracts.Add(c);
        return c.Id;
    }

    private Periapsis.Sim.Bodies.BodyRecord HomeBody() => Session.World.Bodies.First(b => b.Id == Session.PadBodyId);

    /// <summary>The camera of the map aimed so the point at <paramref name="latitude"/>, <paramref name="longitude"/> of the home body faces it.</summary>
    private void AimMapAt(double latitude, double longitude, double radii, double tilt)
    {
        var map = Flight.MapViewNode!;
        var body = HomeBody();
        var unit = BodyFixedFrame.ToCartesian(latitude * Math.PI / 180.0, longitude * Math.PI / 180.0, 1.0);
        var direction = GodotFrames.Direction(BodyFixedFrame.ToInertial(unit, body.RotationAngleAt(Session.UniversalTime))).Normalized();
        map.FocusBody(body.Id);
        map.Camera.OrbitMetres = (body.EquatorialRadius ?? 600_000) * radii;
        map.Camera.Yaw = Math.Atan2(direction.X, direction.Z);
        map.Camera.Pitch = Math.Clamp(Math.Asin(direction.Y) + tilt, -1.3, 1.3);
    }

    /// <summary>Block F1: in the hub, an offered orbit contract and an offered survey; the tracking station draws both.</summary>
    private void BuildStationSteps()
    {
        Do(() =>
        {
            var home = (HomeBody().Name ?? "");
            _orbitOfferId = Offer(NewOrbitContract(home));
            _surveyOfferId = Offer(NewSurveyContract(home, DemoFreePlaySession.StockPadLatitudeDegrees + 0.03, DemoFreePlaySession.StockPadLongitudeDegrees + 0.03));
            Flight.EnterTrackingStation();
        });
        WaitUntil(() => Flight.TrackingActive && Flight.StationMap is { Active: true }, 30, "the tracking station");
        DoThenWait(() => AimMapAt(DemoFreePlaySession.StockPadLatitudeDegrees + 0.03, DemoFreePlaySession.StockPadLongitudeDegrees + 0.03, 2.4, 0.15), 10);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var targets = map.ContractTargets;
            _report["stationTargets"] = new { orbits = targets.Orbits.Count, waypoints = targets.Waypoints.Count, offered = targets.Orbits.All(o => o.Offered) && targets.Waypoints.All(w => w.Offered) };
            Check(targets.Orbits.Any(o => o.ContractId == _orbitOfferId && o.Offered), "the tracking station must show an offered orbit target");
            Check(targets.Waypoints.Any(w => w.ContractId == _surveyOfferId && w.Offered), "the tracking station must show an offered survey waypoint");
            Check(map.LastSet.Lines.Any(l => l.Kind == OrbitLineKind.Contract), "the tracking station must draw the ghost orbit");
            Check(map.Markers.Texts.Keys.Any(k => k.StartsWith("cp", StringComparison.Ordinal)) && map.Markers.Texts.Keys.Any(k => k.StartsWith("ca", StringComparison.Ordinal)), "the ghost orbit must have a periapsis and an apoapsis marker");
            // Plan 484: the label is the contract's number and the site's place in it. An offered contract's waypoint is not drawn under the default filter (accepted only).
            var surveyNumber = Session.Contracts!.Book.Find(_surveyOfferId)!.Number;
            Check(surveyNumber > 0, "an offer must carry a short number");
            Check(!map.Markers.Texts.ContainsKey(Periapsis.GodotHead.Map.MapView.WaypointKey(_surveyOfferId, 1)), "the default filter (accepted only) must hide an offered contract's waypoint");
            Flight.Tracking!.SetWaypointFilter(WaypointFilter.All);
            map.Update();
            Check(map.Markers.Texts.TryGetValue(Periapsis.GodotHead.Map.MapView.WaypointKey(_surveyOfferId, 1), out var site) && site == surveyNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-1", $"the waypoint must be labelled with its contract number and site (read '{(map.Markers.Texts.TryGetValue(Periapsis.GodotHead.Map.MapView.WaypointKey(_surveyOfferId, 1), out var t) ? t : "nothing")}', expected {surveyNumber}-1)");
            Check(Session.ContractTargets(true).BodyIds.Count == 0, "an offer must not highlight a body");
            Shot("mc-station-targets.png");
            Flight.LeaveTrackingStation();
        });
        WaitSeconds(0.5);
        BuildViewInStationSteps();
        BuildOrbitViewSteps(); // plan 636
    }

    /// <summary>Plan 548: "View in tracking station" of a survey contract far from the pad: the station opens on the waypoints' body, turned to them and close enough to read them.</summary>
    private void BuildViewInStationSteps()
    {
        var sites = new[] { (-20.0, 80.0), (-12.0, 92.0), (-26.0, 70.0) };
        Do(() =>
        {
            var contract = NewSurveyContract(HomeBody().Name ?? "", sites[0].Item1, sites[0].Item2);
            for (var i = 1; i < sites.Length; i++)
            {
                var first = contract.Parameters[0];
                contract.Parameters.Add(new ContractParameter
                {
                    Id = i + 1, Kind = first.Kind, Body = first.Body, Latitude = sites[i].Item1, Longitude = sites[i].Item2, RangeMetres = first.RangeMetres, Band = first.Band,
                    BandThreshold = first.BandThreshold, ExperimentId = first.ExperimentId, NeedsEva = first.NeedsEva, SiteName = first.SiteName, TitleKey = first.TitleKey,
                });
            }
            _viewId = Offer(contract);
            Check(Session.AcceptContract(_viewId) is null, "the survey must be accepted"); // also makes the station's target list new
            var window = Flight.Hub!.View.OpenMissionControl(Session, true);
            window.ShowTab(MissionControlTab.Active);
        });
        WaitSeconds(0.5);
        Do(() => Window!.Select(_viewId));
        WaitSeconds(0.5);
        Do(() =>
        {
            _report["viewSelected"] = new { selected = Window!.SelectedId, expected = _viewId, buttonVisible = Window.ViewInStationButton.Visible, tracking = Flight.TrackingActive };
            Press(Window!.ViewInStationButton);
        });
        WaitUntil(() => Flight.TrackingActive && Flight.StationMap is { Active: true }, 30, "the tracking station from the contract");
        WaitSeconds(1.5);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var body = HomeBody();
            var sum = Vector3.Zero;
            var spin = body.RotationAngleAt(Session.UniversalTime);
            foreach (var (la, lo) in sites)
                sum += (Vector3)GodotFrames.Direction(BodyFixedFrame.ToInertial(BodyFixedFrame.ToCartesian(la * Math.PI / 180.0, lo * Math.PI / 180.0, 1.0), spin)).Normalized();
            var want = sum.Normalized();
            var view = map.GetViewport().GetVisibleRect().Size;
            var onScreen = 0;
            var screens = new List<string>();
            for (var i = 1; i <= sites.Length; i++)
            {
                if (map.Markers.Screen.TryGetValue(Periapsis.GodotHead.Map.MapView.WaypointKey(_viewId, i), out var s))
                {
                    screens.Add(s.ToString());
                    if (s.X > view.X * 0.08f && s.X < view.X * 0.92f && s.Y > view.Y * 0.08f && s.Y < view.Y * 0.92f)
                        onScreen++;
                }
            }
            _report["viewSites"] = new { onScreen, screens, view = view.ToString() };
            Check(onScreen == sites.Length, $"every waypoint of the contract must show inside the view (read {onScreen} of {sites.Length})");
            var yaw = map.Camera.Yaw;
            var pitch = map.Camera.Pitch;
            var seen = new Vector3(Math.Cos(pitch) * Math.Sin(yaw), Math.Sin(pitch), Math.Cos(pitch) * Math.Cos(yaw)).Normalized();
            var angle = Math.Acos(Math.Clamp(seen.Dot(want), -1.0, 1.0)) * 180.0 / Math.PI;
            var radii = map.Camera.OrbitMetres / (body.EquatorialRadius ?? 600_000.0);
            _report["viewInStation"] = new { stationActive = Flight.TrackingActive, focusBody = map.FocusBodyId, padBody = Session.PadBodyId, focusVessel = map.FocusVesselIndex, radii, angleToWaypointDegrees = angle, highlighted = map.HighlightedContractId, window = Window!.Visible };
            var key = Periapsis.GodotHead.Map.MapView.WaypointKey(_viewId, 1);
            _report["viewMarker"] = new { text = map.Markers.Texts.TryGetValue(key, out var label) ? label : null, screen = map.Markers.Screen.TryGetValue(key, out var at) ? at.ToString() : null, viewport = map.GetViewport().GetVisibleRect().Size.ToString(), bodyScreen = map.BodyScreen.TryGetValue(body.Id, out var b) ? b.ToString() : null };
            var root = map.SphereRoot(body.Id);
            var point = root.Position + (want * root.Basis.Scale.X);
            _report["viewDebug"] = new { targets = map.ContractTargets.Waypoints.Count, has = map.ContractTargets.Waypoints.Any(w => w.ContractId == _viewId), behind = map.Camera.IsPositionBehind(point), facing = (point - root.Position).Dot(map.Camera.GlobalPosition - point), cam = map.Camera.GlobalPosition.ToString(), centre = root.Position.ToString(), radius = root.Basis.Scale.X, filter = map.WaypointFilter.ToString(), visible = root.Visible };
            Check(Flight.TrackingActive, "View in tracking station must open the station");
            Check(map.FocusBodyId == body.Id, $"the station must focus the waypoint's body (focus {map.FocusBodyId})");
            Check(angle < 1.0, $"the camera must point at the middle of the waypoints (off by {angle:F1} degrees)");
            Check(radii < 3.0, $"the camera must be close to the body (at {radii:F2} radii)");
            Shot("mc-station-view.png");
            // Plan 551: plan 548's step left the station open and its survey active; the steps after it start in the hub with only their own contracts.
            Flight.LeaveTrackingStation();
            Check(Session.CancelContract(_viewId) is null, "the far survey must be given up again (the later steps count their own active contracts)");
        });
        WaitSeconds(0.5);
    }

    private int _viewId;
    private int _airWaypointId;

    /// <summary>Plan 2355 slice E(c): the altitude the air survey's marker is put at (metres above sea level), 20 m above its ground.</summary>
    private double _airThreshold;

    /// <summary>
    /// Plan 2355 slice E(d): a fixture altitude (metres above sea level) from the home body: its atmosphere top plus a share of its radius, so a planet pack's
    /// home body (a larger radius, a deeper atmosphere) gets an orbit that is above its air. The stock home gives the old numbers' band (about 130 to 190 km).
    /// </summary>
    private double HomeAltitude(double radiusShare)
    {
        var body = HomeBody();
        return (body.AtmosphereTopAltitude ?? 0.0) + radiusShare * (body.EquatorialRadius ?? 0.0);
    }

    /// <summary>Block F2: in flight, an accepted survey waypoint under the vessel and an accepted orbit target, over the ground and in the map.</summary>
    private void BuildFlightMarkerSteps()
    {
        Do(() =>
        {
            var home = (HomeBody().Name ?? "");
            var here = Session.BuildContractObservations()[DemoFreePlaySession.PrimaryVesselIndex];
            var (latitude, longitude, _) = BodyFixedFrame.ToSpherical(here.BodyFixed!.Value);
            _flightWaypointId = Offer(NewSurveyContract(home, latitude * 180.0 / Math.PI, longitude * 180.0 / Math.PI));
            _flightOrbitId = Offer(NewOrbitContract(home));
            Check(Session.AcceptContract(_flightWaypointId) is null, "the survey must be accepted");
            Check(Session.AcceptContract(_flightOrbitId) is null, "the orbit contract must be accepted");
            Flight.FlightHud!.Waypoints!.RefreshNow();
        });
        DoThenWait(() => { }, 5);
        Do(() =>
        {
            var waypoints = Flight.FlightHud!.Waypoints!;
            _report["flightWaypointMarkers"] = waypoints.Markers.Select(m => m.Text).ToArray();
            Check(waypoints.Markers.Count == 1, $"the waypoint under the vessel must show in the flight view (read {waypoints.Markers.Count})");
            Check(waypoints.Markers.Any(m => m.Text.Contains("Site", StringComparison.Ordinal) && m.InRange), "the flight marker must carry the name and be in range");
            Shot("mc-flight-waypoint.png");
        });
        // Plan 587: a waypoint that asks for an altitude hangs at that altitude.
        Do(() =>
        {
            var home = HomeBody().Name ?? "";
            var here = Session.BuildContractObservations()[DemoFreePlaySession.PrimaryVesselIndex];
            var (latitude, longitude, _) = BodyFixedFrame.ToSpherical(here.BodyFixed!.Value);
            var air = NewSurveyContract(home, latitude * 180.0 / Math.PI, longitude * 180.0 / Math.PI);
            air.Parameters[0].Band = WaypointBand.High;
            _airWaypointId = Offer(air);
            // Plan 2355 slice E(c): the threshold is 20 m above the ground the waypoint stands on (not sea level: the realism probe's pad is far above it).
            var onGround = Session.ContractWaypointFor(_airWaypointId, 1)!;
            _airThreshold = Math.Ceiling(Session.ContractWaypointSurfaceRadius(onGround)!.Value - HomeBody().EquatorialRadius!.Value + 20.0);
            Session.Contracts!.Book.Find(_airWaypointId)!.Parameters[0].BandThreshold = _airThreshold;
            Check(Session.AcceptContract(_airWaypointId) is null, "the altitude survey must be accepted");
            Flight.FlightHud!.Waypoints!.RefreshNow();
        });
        DoThenWait(() => { }, 3);
        Do(() =>
        {
            var target = Session.ContractWaypointFor(_airWaypointId, 1)!;
            var ground = Session.ContractWaypointSurfaceRadius(target)!.Value;
            var marker = Session.ContractWaypointMarkerRadius(target)!.Value;
            var sea = HomeBody().EquatorialRadius!.Value;
            var texts = Flight.FlightHud!.Waypoints!.Markers.Select(m => m.Text).ToArray();
            _report["airWaypoint"] = new { markerAltitudeAboveSea = marker - sea, groundAltitudeAboveSea = ground - sea, markerAboveGround = marker - ground, texts, place = Session.SurveyPlaceText(Session.Contracts!.Book.Find(_airWaypointId)!.Parameters[0]) };
            Check(Math.Abs((marker - sea) - _airThreshold) < 1e-6 && marker > ground, "the altitude waypoint must be above the ground");
            // The text rule on its own: the marker list when the marker is on screen, else the near-list text the builder gives (plan 2355 slice E(c)).
            var nearText = FlightWaypointMarkers.MarkerText(target, 0.0);
            _report["airMarkerText"] = new { listed = texts, near = nearText };
            Check(nearText.Contains("altitude", StringComparison.Ordinal), "the flight marker text must carry the altitude");
            Shot("mc-flight-waypoint-altitude.png");
            Check(Session.CancelContract(_airWaypointId) is null, "the altitude survey must be given up again");
            Flight.FlightHud!.Waypoints!.RefreshNow();
        });
        DoThenWait(() =>
        {
            Flight.FlightHud!.ContractTracker!.Visible = false; // the tracker covers the map's right side
            Flight.MapViewNode!.SetShown(true);
            var contract = Session.Contracts!.Book.Find(_flightWaypointId)!.Parameters[0];
            AimMapAt(contract.Latitude!.Value, contract.Longitude!.Value, 2.4, 0.2);
        }, 12);
        Do(() =>
        {
            var map = Flight.MapViewNode!;
            var key = Periapsis.GodotHead.Map.MapView.WaypointKey(_flightWaypointId, 1);
            _report["mapWaypointMarker"] = map.Markers.Texts.TryGetValue(key, out var text) ? text : null;
            var flightNumber = Session.Contracts!.Book.Find(_flightWaypointId)!.Number;
            Check(map.Markers.Texts.TryGetValue(key, out var shown) && shown == flightNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-1", $"the map must mark the waypoint on the globe with its contract number and site (read '{(map.Markers.Texts.TryGetValue(key, out var seen) ? seen : "nothing")}')");
            Check(map.ContractTargets.BodyIds.Contains(Session.PadBodyId) && map.Markers.Texts.ContainsKey("body" + Session.PadBodyId), "the map must name the contract's body");
            Shot("mc-map-waypoint.png");
        });
        DoThenWait(() => AimMapAt(10.0, -75.0, 5.0, 0.7), 12);
        Do(() =>
        {
            var map = Flight.MapViewNode!;
            var ghost = map.LastSet.Lines.FirstOrDefault(l => l.Kind == OrbitLineKind.Contract);
            Check(ghost is not null && ghost.Count >= 90 && ghost.Closed, "the map must draw the contract's orbit as a closed ghost line");            var labels = map.Markers.Texts.Where(kv => kv.Key.StartsWith("cp", StringComparison.Ordinal) || kv.Key.StartsWith("ca", StringComparison.Ordinal)).Select(kv => kv.Value).ToArray();
            _report["ghostLabels"] = labels;
            Check(labels.Length == 2 && labels.Any(l => l.Contains(HomeAltitude(0.1).ToString("N0", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)) && labels.Any(l => l.Contains(HomeAltitude(0.2).ToString("N0", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)), $"the ghost orbit must label its periapsis and apoapsis (read {string.Join(" | ", labels)})");
            Shot("mc-map-orbit.png");
            Flight.MapViewNode?.SetShown(false);
        });
        DoThenWait(() => { }, 3);
        BuildAreaFlightSteps(); // plan 805
        BuildWaypointTargetSteps();
    }
}
