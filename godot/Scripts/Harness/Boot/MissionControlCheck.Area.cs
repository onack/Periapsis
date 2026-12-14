// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.GodotHead.Map;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 793's part of the <c>mission-control</c> scenario: a field-research contract for a result splashed down in the home body's deserts. "View in tracking station" is offered (and is not for the same contract without
/// a biome), opens the station on the body with the contract highlighted and its area overlay on; the overlay's cell count is the one an independent build of the same place gives, the splashed and landed cells of the
/// biome add up to the whole biome, the Overlays row switches it, and the station's camera is aimed at the water with the sun overhead. Screenshot: <c>mc-station-area.png</c>. Numbers under <c>areaView</c>.
/// </summary>
public sealed partial class MissionControlCheck
{
    private int _areaId;
    private int _areaPlainId;

    private Contract NewAreaContract(string home, string? biome)
    {
        var words = ContractGenerator.ResearchSituationWords(ScienceSituation.Splashed);
        return new Contract
        {
            TypeName = ContractTypes.FieldResearch,
            Body = home,
            Prestige = ContractPrestige.Trivial,
            TitleKey = ContractTextKeys.ScienceMilestoneTitle,
            TitleArgs = new() { home },
            SynopsisKey = ContractTextKeys.ScienceMilestoneSynopsis,
            SynopsisArgs = new() { home },
            CompleteKey = ContractTextKeys.ScienceMilestoneComplete,
            CompleteArgs = new() { home },
            Parameters =
            {
                new ContractParameter
                {
                    Id = 1, Kind = ParameterKind.ResearchSubject, Body = home, ExperimentId = "temperatureScan", ExperimentTitle = "Thermometer", SubjectId = "temperatureScan@" + home + "SplashedDeserts",
                    BiomeName = biome, SiteName = words, Amount = 5.0, TitleKey = ContractTextKeys.ScienceMilestoneParameter, TitleArgs = new() { home },
                },
            },
            Rewards = new ContractRewards { AdvanceFunds = 1000, RewardFunds = 5000, RewardReputation = 5, FailureReputation = 2 },
        };
    }

    /// <summary>The unit direction (body fixed) of the covered texel with the most covered texels within 6 of it (the thickest patch), or null for none.</summary>
    private static Vec3? MeanDirection(ContractAreaMap map)
    {
        var best = 0;
        (int X, int Y)? at = null;
        for (var y = 0; y < map.Height; y++)
        {
            for (var x = 0; x < map.Width; x++)
            {
                if (!map.Covers(x, y))
                    continue;
                var near = 0;
                for (var dy = -6; dy <= 6; dy++)
                {
                    for (var dx = -6; dx <= 6; dx++)
                    {
                        var yy = y + dy;
                        if (yy >= 0 && yy < map.Height && map.Covers((x + dx + map.Width) % map.Width, yy))
                            near++;
                    }
                }
                if (near > best)
                {
                    best = near;
                    at = (x, y);
                }
            }
        }
        return at is { } cell ? Periapsis.Sim.Resources.AbundanceOverlayMap.DirectionOfTexel(cell.X, cell.Y, map.Width, map.Height) : null;
    }

    private Image? _areaOn;

    /// <summary>How many pixels of the map area (clear of the side panels) differ between two pictures of it by more than 4/255 in a channel.</summary>
    private static int ChangedPixels(Image a, Image b)
    {
        var count = 0;
        for (var y = 0; y < a.GetHeight() - 80; y++)
        {
            for (var x = 400; x < a.GetWidth() - 360; x++)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                if (Math.Abs(p.R - q.R) > 4f / 255f || Math.Abs(p.G - q.G) > 4f / 255f || Math.Abs(p.B - q.B) > 4f / 255f)
                    count++;
            }
        }
        return count;
    }

    /// <summary>
    /// The places other kinds of line give a contract: a situation line with a biome (goal splashed) is the same place as a research line's; a survey contract's waypoints are discs of their trigger range, whose texel count
    /// is the disc's area over the texel's (read at the equator, within 10 percent) and always include each disc's own texel, so a disc smaller than a texel still shows.
    /// </summary>
    private void CheckOtherPlaces(Periapsis.Sim.Bodies.BodyRecord home)
    {
        var name = home.Name ?? "";
        var radius = home.EquatorialRadius ?? 600_000.0;
        var biomeLine = new Contract
        {
            TypeName = ContractTypes.Test,
            Body = name,
            Parameters = { new ContractParameter { Id = 1, Kind = ParameterKind.ReachSituation, Body = name, Goal = SituationGoal.Splashed, BiomeName = "Deserts" } },
        };
        var biomePlace = ContractArea.Of(biomeLine);
        _report["otherPlaceBiomeLine"] = biomePlace?.Describe();
        Check(biomePlace is { Biome: "Deserts", Situation: ContractAreaSituation.Splashed, Discs: null }, $"a situation line with a biome must give the same kind of place (read {biomePlace})");

        var survey = new Contract
        {
            TypeName = ContractTypes.Survey,
            Body = name,
            State = ContractState.Offered,
            Parameters =
            {
                new ContractParameter { Id = 1, Kind = ParameterKind.SurveyPoint, Body = name, Latitude = 0.0, Longitude = 0.0, RangeMetres = 20_000.0 },
                new ContractParameter { Id = 2, Kind = ParameterKind.SurveyPoint, Body = name, Latitude = 40.0, Longitude = 100.0, RangeMetres = 100.0 },
                new ContractParameter { Id = 3, Kind = ParameterKind.SurveyPoint, Body = name, Latitude = -10.0, Longitude = 50.0, RangeMetres = 5_000.0, State = ParameterState.Complete },
            },
        };
        var place = ContractArea.Of(survey);
        Check(place is { Discs.Count: 2 }, $"a survey contract's places must be the discs of its unfinished waypoints (read {place?.Describe()})");
        Check(MissionControlModel.HasWaypoints(survey), "a survey contract must offer View in tracking station");
        if (place is null)
            return;
        var map = ContractAreaMap.BuildDiscs(place, radius)!;
        var texelMetres = radius * System.Math.PI / map.Height;
        var expected = System.Math.PI * 20_000.0 * 20_000.0 / (texelMetres * texelMetres) + 1.0;
        var northCells = 0;
        for (var y = map.Height * 120 / 180; y < map.Height; y++)
        {
            for (var x = 0; x < map.Width; x++)
            {
                if (map.Covers(x, y))
                    northCells++;
            }
        }
        _report["otherPlaceDiscs"] = new { cells = map.CellCount, expected = System.Math.Round(expected, 1), describe = place.Describe(), texelKm = System.Math.Round(texelMetres / 1000.0, 2) };
        Check(map.CellCount > expected * 0.9 && map.CellCount < expected * 1.1 + 1.0, $"the 20 km disc must cover about {expected:F0} texels (read {map.CellCount} for both discs)");
        Check(northCells == 1, $"the 100 m disc at 40 degrees north must show as exactly its own texel (read {northCells} texels north of 30 degrees)");
    }

    /// <summary>Plan 805: in a flight, the map's Overlays row picks which accepted contract's area to show (first press picks, second clears); numbers under <c>flightArea*</c>.</summary>
    private void BuildAreaFlightSteps()
    {
        var id = 0;
        Do(() =>
        {
            var home = HomeBody();
            // Plan 2355 slice E(a): the stock "Deserts", or on another home body its first biome (the pack's names differ).
            var allBiomes = Session.Biomes!.BiomesOf(home.Id).ToList();
            var deserts = allBiomes.Any(b => b.Name == "Deserts") ? allBiomes.First(b => b.Name == "Deserts") : allBiomes.First();
            id = Offer(NewAreaContract(home.Name ?? "", deserts.DisplayName));
            Check(Session.AcceptContract(id) is null, "the area contract must be accepted");
            Flight.FlightHud!.ContractTracker!.Visible = false;
            Flight.MapViewNode!.SetShown(true);
        });
        WaitSeconds(1.0);
        Do(() =>
        {
            var map = Flight.MapViewNode!;
            var entry = map.Overlays.Entries.First(e => e.Id == MapView.ContractAreaOverlayId);
            var before = new { available = entry.Available(), on = entry.IsOn(), shown = map.ContractAreaShown is not null, choices = map.FlightAreaChoices.Count, detail = entry.Detail(), highlighted = map.HighlightedContractId };
            _report["flightAreaBefore"] = before;
            Check(before.available && before.choices >= 1 && !before.on && !before.shown, "the flight map must list the area row, with nothing shown before a pick");
            for (var i = 0; i <= before.choices && map.HighlightedContractId != id; i++)
                entry.Toggle(); // each press steps to the next accepted contract with a place (a survey of an earlier step may be one)
        });
        WaitUntil(() => Flight.MapViewNode!.ContractAreaShown is not null && Flight.MapViewNode.ContractAreaMesh is { Visible: true }, 90, "the flight map with the picked contract's area drawn");
        Do(() =>
        {
            var map = Flight.MapViewNode!;
            var entry = map.Overlays.Entries.First(e => e.Id == MapView.ContractAreaOverlayId);
            _report["flightAreaPicked"] = new { highlighted = map.HighlightedContractId, cells = map.ContractAreaShown!.CellCount, meshVisible = map.ContractAreaMesh?.Visible, on = entry.IsOn(), detail = entry.Detail() };
            Check(map.HighlightedContractId == id && map.ContractAreaShown.CellCount > 0 && entry.IsOn(), "the picked contract's area must be drawn in the flight map");
            for (var i = 0; i <= map.FlightAreaChoices.Count && map.HighlightedContractId != 0; i++)
                entry.Toggle(); // steps past the later contracts and back to none
        });
        WaitUntil(() => Flight.MapViewNode!.ContractAreaShown is null, 30, "the flight map's area cleared");
        Do(() =>
        {
            var map = Flight.MapViewNode!;
            _report["flightAreaCleared"] = new { highlighted = map.HighlightedContractId, shown = map.ContractAreaShown is not null };
            Check(map.HighlightedContractId == 0, "a second press must clear the flight map's area");
            map.SetShown(false);
            Check(Session.CancelContract(id) is null, "the area contract must be given up again");
        });
        WaitSeconds(0.3);
    }

    private void BuildAreaStationSteps()
    {
        Vec3? centre = null;
        Do(() =>
        {
            var home = HomeBody();
            // Plan 2355 slice E(a): the stock home's "Deserts" by name. Another home body (a planet pack's biomes carry their own names) takes the first
            // biome with more landed than splashed cells; with none, the first biome, and the water-share line is skipped (reported).
            var biomes = Session.Biomes!.BiomesOf(home.Id).ToList();
            var stockIndex = biomes.FindIndex(b => b.Name == "Deserts");
            var stock = stockIndex >= 0;
            var deserts = stock ? biomes[stockIndex] : biomes.First();
            var dryFound = stock;
            if (!stock)
            {
                foreach (var candidate in biomes)
                {
                    var probe = new ContractArea(home.Name ?? "", candidate.DisplayName, ContractAreaSituation.Splashed);
                    var wetProbe = ContractAreaMap.Build(Session.ElevationSampler!, Session.Biomes!, home.Id, probe)!;
                    var dryProbe = ContractAreaMap.Build(Session.ElevationSampler!, Session.Biomes!, home.Id, probe with { Situation = ContractAreaSituation.Landed })!;
                    if (dryProbe.CellCount > wetProbe.CellCount)
                    {
                        deserts = candidate;
                        dryFound = true;
                        break;
                    }
                }
            }
            var splashed = new ContractArea(home.Name ?? "", deserts.DisplayName, ContractAreaSituation.Splashed);
            var landed = splashed with { Situation = ContractAreaSituation.Landed };
            var whole = splashed with { Situation = ContractAreaSituation.Any };
            var wet = ContractAreaMap.Build(Session.ElevationSampler!, Session.Biomes!, home.Id, splashed)!;
            var dry = ContractAreaMap.Build(Session.ElevationSampler!, Session.Biomes!, home.Id, landed)!;
            var all = ContractAreaMap.Build(Session.ElevationSampler!, Session.Biomes!, home.Id, whole)!;
            centre = MeanDirection(wet);
            _report["areaCells"] = new { wet = wet.CellCount, dry = dry.CellCount, whole = all.CellCount, width = wet.Width, height = wet.Height };
            _report["areaBiome"] = new { name = deserts.Name, displayName = deserts.DisplayName, stock, waterShareChecked = stock || dryFound };
            if (stock)
                Check(wet.CellCount > 0, "the deserts must have splashed cells in our terrain (plan 792)");
            Check(wet.CellCount + dry.CellCount == all.CellCount, $"splashed ({wet.CellCount}) and landed ({dry.CellCount}) cells must add up to the whole biome ({all.CellCount})");
            if (stock)
                Check(wet.CellCount < dry.CellCount / 50, "the desert's water must be a small share of its ground");
            else if (dryFound)
                Check(wet.CellCount < dry.CellCount, $"the home body's dry biome '{deserts.DisplayName}' must have more ground than water");
            else
                _report["areaWaterShareSkipped"] = "the home body has no dry biome (no biome has more landed than splashed cells), so the water-share line is not checked";

            _areaId = Offer(NewAreaContract(home.Name ?? "", deserts.DisplayName));
            _areaPlainId = Offer(NewAreaContract(home.Name ?? "", null));
            Check(MissionControlModel.HasWaypoints(Session.Contracts!.Book.Find(_areaId)!), "a contract with a place must count as having one");
            Check(!MissionControlModel.HasWaypoints(Session.Contracts.Book.Find(_areaPlainId)!), "a contract without a biome must not");
            CheckOtherPlaces(home);
            Flight.Hub!.View.OpenMissionControl(Session, true);
            Window!.ShowTab(MissionControlTab.Available);
        });
        WaitSeconds(0.5);
        Do(() => Window!.Select(_areaPlainId));
        WaitSeconds(0.5);
        Do(() =>
        {
            _report["areaPlainButton"] = Window!.ViewInStationButton.Visible;
            Check(!Window.ViewInStationButton.Visible, "a contract without a place must not offer View in tracking station");
            Window.Select(_areaId);
        });
        WaitSeconds(0.5);
        Do(() =>
        {
            Check(Window!.ViewInStationButton.Visible, "a contract with a place must offer View in tracking station");
            Press(Window.ViewInStationButton);
        });
        WaitUntil(() => Flight.TrackingActive && Flight.StationMap is { Active: true } map && map.ContractAreaShown is not null, 90, "the tracking station with the contract's area drawn");
        WaitSeconds(0.5);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var shown = map.ContractAreaShown!;
            var rebuilt = ContractAreaMap.Build(Session.ElevationSampler!, Session.Biomes!, HomeBody().Id, shown.Area)!;
            var row = Flight.Tracking!.View.Overlays.ButtonFor(MapView.ContractAreaOverlayId);
            _report["areaView"] = new
            {
                cells = shown.CellCount, rebuiltCells = rebuilt.CellCount, place = shown.Area.Describe(), highlighted = map.HighlightedContractId, focusBody = map.FocusBodyId,
                on = map.ContractAreaOn, meshVisible = map.ContractAreaMesh?.Visible, row = row is not null, detail = Flight.Tracking.View.Overlays.DetailOf(MapView.ContractAreaOverlayId),
            };
            Check(map.HighlightedContractId == _areaId, "View in tracking station must highlight the contract");
            Check(map.FocusBodyId == HomeBody().Id, "the station must focus the contract's body");
            Check(shown.CellCount == rebuilt.CellCount && shown.CellCount > 0, $"the overlay's cells ({shown.CellCount}) must equal an independent build ({rebuilt.CellCount})");
            Check(map.ContractAreaOn && map.ContractAreaMesh is { Visible: true }, "the area overlay must be on and drawn");
            Check(row is not null, "the Overlays tool must list the contract area");
            Check(Flight.Tracking.View.Overlays.DetailOf(MapView.ContractAreaOverlayId)!.Contains(shown.CellCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), "the row's detail must say the cell count");
            Press(row);
        });
        WaitSeconds(0.5);
        Do(() =>
        {
            var map = Flight.StationMap!;
            _report["areaSwitchedOff"] = new { on = map.ContractAreaOn, meshVisible = map.ContractAreaMesh?.Visible };
            Check(!map.ContractAreaOn && map.ContractAreaMesh is { Visible: false }, "the Overlays row must switch the area off");
            Press(Flight.Tracking!.View.Overlays.ButtonFor(MapView.ContractAreaOverlayId));
        });
        WaitSeconds(0.5);
        // The camera on the water with the sun overhead: the light's direction is read from the map, the time of day is the one that puts the point under it.
        Do(() =>
        {
            var map = Flight.StationMap!;
            Check(map.ContractAreaOn && map.ContractAreaMesh is { Visible: true }, "the Overlays row must switch the area on again");
            var home = HomeBody();
            if (centre is not { } point)
                return;
            var light = map.GetNodeOrNull<DirectionalLight3D>("MapSun");
            var towardSun = light is null ? Vector3.Back : light.GlobalTransform.Basis.Z.Normalized();
            var bestUt = Session.UniversalTime;
            var best = -2.0;
            for (var dt = 0.0; dt < 86400.0; dt += 120.0)
            {
                var ut = Session.UniversalTime + dt;
                var dir = GodotFrames.Direction(BodyFixedFrame.ToInertial(point, home.RotationAngleAt(ut))).Normalized();
                var dot = dir.Dot(towardSun);
                if (dot > best)
                {
                    best = dot;
                    bestUt = ut;
                }
            }
            _report["areaSun"] = new { overhead = best, lightFound = light is not null };
            Session.World.SetUniversalTime(bestUt);
        });
        WaitSeconds(0.5);
        Do(() => Flight.StationMap!.AimAtWaypoints(HomeBody().Id, new[] { centre ?? Vec3.Zero }));
        WaitSeconds(0.2);
        for (var i = 0; i < 3; i++)
        {
            Do(() => Flight.StationMap!.Zoom(+1));
            WaitSeconds(0.1);
        }
        WaitSeconds(1.5);
        Do(() =>
        {
            var map = Flight.StationMap!;
            _areaOn = map.GetViewport().GetTexture().GetImage();
            Shot("mc-station-area.png");
            map.ContractAreaOn = false;
        });
        WaitSeconds(0.5);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var pixels = ChangedPixels(_areaOn!, map.GetViewport().GetTexture().GetImage());
            _report["areaShot"] = new { changedPixels = pixels, cameraRadii = map.Camera.OrbitMetres / (HomeBody().EquatorialRadius ?? 600_000.0) };
            Check(pixels > 500, $"the area must change the map picture (read {pixels} pixels differing with it on and off)");
            map.ContractAreaOn = true;
            Flight.LeaveTrackingStation();
            Check(Flight.StationMap?.HighlightedContractId != _areaId, "leaving the station must clear the highlight");
            Check(Session.Contracts!.Decline(_areaId, Session.UniversalTime) is null, "the area contract must be declined again");
            Check(Session.Contracts.Decline(_areaPlainId, Session.UniversalTime) is null, "the plain contract must be declined again");
        });
        WaitSeconds(0.5);
    }
}
