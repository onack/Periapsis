// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.ModHost.Native;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>scansat-flight</c> scenario (plan 1795): the craft given by <c>-craft</c> (a pod with SCANsat's radar altimeter, written by the scenario's
/// caller) is in a 100 km orbit (<c>-site orbit -orbit-alt 100000</c>). SCANsat's own scan starts through its module (<c>startScan</c>, as the test does);
/// SCANsat's small map is opened from its tool-rail button, and a picture is taken with that window up (<c>scansat-flight-map.png</c>). The button is
/// pressed again to close SCANsat's window, and a second picture is taken with Kerbal Engineer's readouts (up from the start) and the rail
/// (<c>scansat-flight-engineer.png</c>). The scan's state is written to the log.
/// </summary>
public sealed class ScansatFlightCheck
{
    public const string Scenario = "scansat-flight";

    /// <summary>The run's length in simulated seconds (the harness frames are 1/30 s).</summary>
    public const double ScenarioSeconds = 70.0;

    public const double StartScanAt = 2.0;
    public const double OpenMapAt = 5.0;
    public const double ToolbarMapAt = 8.0;
    public const double ZoomMapAt = 10.0;
    /// <summary>Plan 1843: the zoom map's picture, after the height map has started (its dark rectangle is looked at here).</summary>
    public const double ZoomShotAt = 60.0;
    /// <summary>Plan 1811: the height-map database builds at about 3 rows a second after a scanner starts (180 rows): done near 60 s.</summary>
    public const double MapShotAt = 62.0;
    public const double CloseMapAt = 64.0;
    public const double EngineerShotAt = 68.0;
    /// <summary>
    /// Plan 2275: the big map's picture before and after its body is changed (<c>SCANmap.setBody</c>), which is the step SCANsat takes into its
    /// scaled-space texture cache (<c>CacheScaledSpaceTexture</c>). The change is at 30 s, after the big map has opened at 8 s.
    /// </summary>
    public const double BigMapBeforeAt = 26.0, BodyChangeAt = 30.0, BigMapAfterAt = 36.0;
    /// <summary>Plan 2275: the big map's "Projection" checkbox is clicked at 22 s (the projection view the plan names).</summary>
    public const double ProjectionToggleAt = 22.0;

    /// <summary>The toolbar strip's toggles in their order: main map, big map, zoom map, overlay, instruments, settings.</summary>
    private const int BigMapToggle = 1, ZoomMapToggle = 2;
    /// <summary>
    /// Plan 1846: SCANsat's zoom map is a snapshot. Its pass runs when the window opens, moves or changes (the colour and type controls call
    /// <c>RefreshMap</c>), and nothing rebuilds it as the coverage grows; so the picture at 60 s showed the coverage of the pass made at 15 to 25 s.
    /// The harness calls the same <c>RefreshMap</c> a colour change makes, once, at 40 s, and the picture is taken after that pass.
    /// </summary>
    public const double ZoomRefreshAt = 40.0;
    /// <summary>Plan 1846: the reflection probe reads SCANsat's build, scanner and map state every 5 s from 10 s to 70 s.</summary>
    public const double ProbeFirstAt = 10.0, ProbeEvery = 5.0, ProbeLastAt = 70.0;
    private const int ProbeLastIndex = (int)((ProbeLastAt - ProbeFirstAt) / ProbeEvery);
    private int _probeIndex;
    private const System.Reflection.BindingFlags AllMembers = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    private readonly NativeModuleProvider? _provider;
    private readonly Func<string, Button?> _railButton;
    private readonly string _outDir;
    private readonly Action<string> _saveShot;
    private readonly Action<string> _log;
    private readonly Action _finish;
    private bool _scanStarted, _mapOpened, _toolbarMapPressed, _zoomMapPressed, _zoomRefreshed, _mapShot, _mapClosed, _zoomShot, _engineerShot;
    private bool _bigBefore, _bodyChanged, _bigAfter, _projectionToggled;

    public ScansatFlightCheck(NativeModuleProvider? provider, Func<string, Button?> railButton, string outDir, Action<string> saveShot, Action<string> log, Action finish)
    {
        _provider = provider;
        _railButton = railButton;
        _outDir = outDir;
        _saveShot = saveShot;
        _log = log;
        _finish = finish;
        if (provider is not null)
        {
            var previous = provider.Log;
            provider.Log = (kind, text) =>
            {
                RecordCaught(kind, text);
                previous?.Invoke(kind, text);
            };
        }
    }

    public static bool IsScenario(string? scenario) => string.Equals(scenario, Scenario, StringComparison.OrdinalIgnoreCase);

    /// <summary>Called once a frame before the session steps; the simulated time is the harness's.</summary>
    public void DriveBeforeStep(double simSeconds)
    {
        while (_probeIndex <= ProbeLastIndex && simSeconds >= ProbeFirstAt + ProbeEvery * _probeIndex - 1e-6)
        {
            Probe(ProbeFirstAt + ProbeEvery * _probeIndex);
            _probeIndex++;
        }
        if (!_scanStarted && simSeconds >= StartScanAt)
        {
            _scanStarted = true;
            StartScan();
        }
        if (!_mapOpened && simSeconds >= OpenMapAt)
        {
            _mapOpened = true;
            var pressed = Press("SCANsat");
            _log($"[Periapsis.Godot] scansat-flight: SCANsat's rail button pressed: {pressed}");
        }
        if (!_toolbarMapPressed && simSeconds >= ToolbarMapAt)
        {
            _toolbarMapPressed = true;
            LogController("before the toolbar map click");
            LogCaught();
            PressToolbarToggle(BigMapToggle);
        }
        if (!_zoomMapPressed && simSeconds >= ZoomMapAt)
        {
            _zoomMapPressed = true;
            PressToolbarToggle(ZoomMapToggle);
            LogWindowTitles("after the zoom map click");
        }
        if (simSeconds >= _nextProbe && simSeconds < MapShotAt)
        {
            ProbeBuild(simSeconds);
            foreach (var line in (_provider?.FindTexts("Database") ?? Array.Empty<string>()).Concat(_provider?.FindTexts("Generat") ?? Array.Empty<string>()))
                _log($"[Periapsis.Godot] scansat-flight: scene text t={simSeconds:F1} {line}");
            _nextProbe += 4.0;
        }
        if (simSeconds >= 4.0 && simSeconds < MapShotAt)
            LogBuildLabels(simSeconds);
        if (!_zoomRefreshed && simSeconds >= ZoomRefreshAt)
        {
            _zoomRefreshed = true;
            RefreshZoomMap(simSeconds);
        }
        if (!_zoomShot && simSeconds >= ZoomShotAt)
        {
            _zoomShot = true;
            _saveShot(Path.Combine(_outDir, "scansat-flight-zoom.png"));
            _log($"[Periapsis.Godot] scansat-flight: zoom picture taken at {simSeconds:F1} s; {ScanState()}");
            LogWindows();
        }
        if (!_mapShot && simSeconds >= MapShotAt)
        {
            _mapShot = true;
            Directory.CreateDirectory(_outDir);
            LogCaught();
            LogBuildLabels(simSeconds);
            LogTextures();
            _saveShot(Path.Combine(_outDir, "scansat-flight-map.png"));
            _log($"[Periapsis.Godot] scansat-flight: map picture taken at {simSeconds:F1} s; {ScanState()}");
            LogWindows();
        }
        if (!_projectionToggled && simSeconds >= ProjectionToggleAt)
        {
            _projectionToggled = true;
            ToggleBigMapProjection(simSeconds);
        }
        if (!_bigBefore && simSeconds >= BigMapBeforeAt)
        {
            _bigBefore = true;
            Directory.CreateDirectory(_outDir);
            _saveShot(Path.Combine(_outDir, "scansat-flight-bigmap-before.png"));
            _log($"[Periapsis.Godot] scansat-flight: big map picture before the body change taken at {simSeconds:F1} s");
        }
        if (!_bodyChanged && simSeconds >= BodyChangeAt)
        {
            _bodyChanged = true;
            ChangeBigMapBody(simSeconds);
        }
        if (!_bigAfter && simSeconds >= BigMapAfterAt)
        {
            _bigAfter = true;
            _saveShot(Path.Combine(_outDir, "scansat-flight-bigmap-after.png"));
            _log($"[Periapsis.Godot] scansat-flight: big map picture after the body change taken at {simSeconds:F1} s");
        }
        if (!_mapClosed && simSeconds >= CloseMapAt)
        {
            _mapClosed = true;
            Press("SCANsat");
        }
        if (!_engineerShot && simSeconds >= EngineerShotAt)
        {
            _engineerShot = true;
            _saveShot(Path.Combine(_outDir, "scansat-flight-engineer.png"));
            _log($"[Periapsis.Godot] scansat-flight: engineer picture taken at {simSeconds:F1} s");
            _finish();
        }
    }

    /// <summary>Plan 2241: the probe that also lists the stub's cameras (at the first probe and at this one).</summary>
    public const double CamerasLastAt = 60.0;

    /// <summary>
    /// Plan 2241: every camera the native stub knows (<c>UnityEngine.Camera.allCameras</c>), with its layer mask, whether layer 10 (scaled space) is in
    /// it, its target (a render texture or none) and whether it is enabled. Reads only.
    /// </summary>
    private void LogCameras(string tag)
    {
        try
        {
            var cameraType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UnityEngine.Camera")).FirstOrDefault(t => t is not null);
            if (cameraType is null)
            {
                _log($"{tag} cameras: no UnityEngine.Camera type");
                return;
            }
            var all = cameraType.GetProperty("allCameras", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)?.GetValue(null) as System.Collections.IEnumerable;
            var count = 0;
            if (all is not null)
            {
                foreach (var cam in all)
                {
                    count++;
                    var mask = Raw(cam, "cullingMask");
                    var maskText = mask is int bits ? "0x" + bits.ToString("X") + ", layer 10 " + (((bits >> 10) & 1) != 0) : Show(mask);
                    var target = Raw(cam, "targetTexture") is null ? "none" : "render texture";
                    _log($"{tag} camera '{Show(Raw(cam, "name"))}' culling {maskText}, target {target}, enabled {Show(Raw(cam, "enabled"))}");
                }
            }
            _log($"{tag} cameras: {count} in the stub's list");
        }
        catch (Exception e)
        {
            _log($"{tag} cameras: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Plan 1846: one reflection read of SCANsat's height-map build queue (SCANcontroller), its scanner and vessel registry, the scanning
    /// module on the craft, and the big and zoom maps' progress (SCANmap). Reads only; the values are written as they are.
    /// </summary>
    private void Probe(double t)
    {
        var tag = $"[Periapsis.Godot] scansat-flight: probe t={t:F0} s";
        if (Math.Abs(t - ProbeFirstAt) < 1e-6 || Math.Abs(t - CamerasLastAt) < 1e-6)
            LogCameras(tag);
        try
        {
            var world = _provider?.World;
            if (world is null)
            {
                _log($"{tag} no native world");
                return;
            }
            var vessels = world.Vessels.ToList();
            var radarParts = vessels.SelectMany(v => v.parts).Where(p => p.partInfo?.name?.StartsWith("scansat-radar", StringComparison.Ordinal) == true).ToList();
            var modules = radarParts.SelectMany(p => p.Modules.Cast<object>()).Concat(vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules.Cast<object>()))
                .Where(m => m.GetType().Name == "SCANsat").ToList();
            _log($"{tag} vessels {vessels.Count}, scansat-radar parts {radarParts.Count}, SCANsat modules {modules.Count}");
            foreach (var m in modules.Take(2))
                _log($"{tag} module: {Read(m, "scanning")}, {Read(m, "scanningNow")}, {Read(m, "sensorType")}, {Read(m, "powerIsProblem")}, {Read(m, "fov")}, {Read(m, "min_alt")}, {Read(m, "max_alt")}");

            var controllers = _provider!.ComponentObjects("SCANcontroller");
            _log($"{tag} SCANcontroller components {controllers.Count}");
            var ctrl = controllers.FirstOrDefault();
            if (ctrl is not null)
            {
                _log($"{tag} controller: {Read(ctrl, "dataStep")}, {Read(ctrl, "dataStart")}, {Read(ctrl, "currentlyBuilding")}, {Read(ctrl, "buildingData")}, {Read(ctrl, "heightMapRequests")}");
                _log($"{tag} controller: {Read(ctrl, "activeSensors")}, {Read(ctrl, "activeVessels")}, {Read(ctrl, "knownVessels")}");
                var names = ctrl.GetType().GetFields(AllMembers).Select(f => f.Name)
                    .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, "(?i)step|start|build|request|sensor|active|known|queue|pending|progress"))
                    .Distinct().ToList();
                _log($"{tag} controller fields matching build/sensor names: " + string.Join(", ", names.Select(n => Read(ctrl, n))));
                foreach (var v in vessels.Take(3))
                {
                    var id = Raw(v, "id");
                    if (id is null)
                    {
                        _log($"{tag} vessel '{Show(Raw(v, "vesselName"))}': no id");
                        continue;
                    }
                    var known = ctrl.GetType().GetMethod("isVesselKnown", AllMembers, null, new[] { id.GetType() }, null)?.Invoke(ctrl, new[] { id });
                    _log($"{tag} vessel {id} ('{Show(Raw(v, "vesselName"))}') isVesselKnown: {known ?? "no method"}");
                }
                var known2 = Raw(ctrl, "knownVessels");
                foreach (var item in Items(known2).Take(4))
                {
                    var entry = item;
                    _log($"{tag} known vessel {Show(Raw(entry, "id"))}: sensors {Count(Raw(entry, "sensors"))}, {Read(entry, "vessel")}");
                    foreach (var s in Items(Raw(entry, "sensors")).Take(3))
                        _log($"{tag} known vessel sensor: {Read(s, "sensor")}, {Read(s, "fov")}, {Read(s, "min_alt")}, {Read(s, "max_alt")}, {Read(s, "best_alt")}");
                }
            }

            var assembly = (ctrl ?? _provider!.ComponentObjects("SCAN_UI_Loader").FirstOrDefault())?.GetType().Assembly;
            if (assembly is null)
                return;
            var bigType = FindType(assembly, "SCAN_UI_BigMap");
            var zoomType = FindType(assembly, "SCAN_UI_ZoomMap");
            var bigMap = bigType is null ? null : Raw(bigType, "bigmap");
            _log($"{tag} big map: {Show(bigMap)}");
            var zoom = zoomType is null ? null : Raw(zoomType, "Instance");
            _log($"{tag} zoom map window: {Read(zoom, "_isVisible")}, {Read(zoom, "rebuilding")}, spot {Show(Raw(zoom, "spotmap"))}");
            var spot = Raw(zoom, "spotmap");
            _log($"{tag} zoom map pixels: {Read(spot, "mapstep")}, {Read(spot, "mapheight")}, {Pixels(Raw(spot, "map"))}");
            var craft = vessels.FirstOrDefault(v => v.parts.Any(p => p.partInfo?.name?.StartsWith("scansat-radar", StringComparison.Ordinal) == true));
            var body = Raw(spot, "body");
            var util = FindType(assembly, "SCANUtil");
            if (craft is not null && body is not null && util is not null)
            {
                var lat = Raw(craft, "latitude");
                var lon = Raw(craft, "longitude");
                var elevation = util.GetMethod("getElevation", AllMembers, null, new[] { body.GetType(), typeof(double), typeof(double) }, null)?.Invoke(null, new[] { body, lon, lat });
                _log($"{tag} craft at lat {Show(lat)} lon {Show(lon)}: SCANUtil.getElevation {Show(elevation)}; body {Show(Raw(body, "bodyName"))} pqsController {Show(Raw(body, "pqsController"))} radius {Show(Raw(Raw(body, "pqsController"), "radius"))}");
                // Altimetry coverage (SCANtype.Altimetry = 3): the longitude runs covered on the equator and how many cells are covered at each latitude.
                var covered = util.GetMethod("isCovered", AllMembers, null, new[] { typeof(double), typeof(double), body.GetType(), typeof(int) }, null);
                if (covered is not null)
                {
                    var runs = new System.Collections.Generic.List<string>();
                    var start = int.MinValue;
                    var prev = int.MinValue;
                    for (var lo = -180; lo <= 180; lo++)
                    {
                        var isCovered = covered.Invoke(null, new object[] { (double)lo, 0.0, body, 3 }) is true;
                        if (isCovered)
                        {
                            if (start == int.MinValue)
                                start = lo;
                            prev = lo;
                        }
                        else if (start != int.MinValue)
                        {
                            runs.Add($"{start}..{prev}");
                            start = int.MinValue;
                        }
                    }
                    if (start != int.MinValue)
                        runs.Add($"{start}..{prev}");
                    var perLat = new System.Text.StringBuilder();
                    foreach (var la in new[] { -6.0, -3.0, 0.0, 3.0, 6.0 })
                    {
                        var n = 0;
                        for (var lo = -180; lo <= 180; lo++)
                            if (covered.Invoke(null, new object[] { (double)lo, la, body, 3 }) is true)
                                n++;
                        perLat.Append($" lat {la}: {n};");
                    }
                    _log($"{tag} altimetry coverage, lon runs at lat 0: {(runs.Count == 0 ? "none" : string.Join(", ", runs))};{perLat}");
                }
            }
        }
        catch (Exception ex)
        {
            _log($"{tag} probe failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Plan 2275: changes the big map's body through <c>SCANmap.setBody</c> (the stock body list, the first of Mun, Minmus, Duna that is not the
    /// map's current body), then logs the stub's cameras. This is the scenario's path into SCANsat's scaled-space texture cache; the
    /// <c>[camera-diag]</c> lines show whether a render-texture camera draws the body. Reads and calls SCANsat's own method only.
    /// </summary>
    private void ChangeBigMapBody(double t)
    {
        var tag = $"[Periapsis.Godot] scansat-flight: big map body change at {t:F0} s";
        try
        {
            var ctrl = _provider?.ComponentObjects("SCANcontroller").FirstOrDefault();
            var assembly = ctrl?.GetType().Assembly;
            var bigType = assembly is null ? null : FindType(assembly, "SCAN_UI_BigMap");
            var bigMap = bigType is null ? null : Raw(bigType, "bigmap");
            if (bigMap is null)
            {
                _log($"{tag}: no big map");
                return;
            }
            var globalsType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("FlightGlobals")).FirstOrDefault(x => x is not null);
            var bodies = globalsType is null ? new List<object>() : Items(Raw(Raw(globalsType, "fetch"), "bodies")).ToList();
            var current = BodyName(Raw(bigMap, "currentBody") ?? Raw(bigMap, "body"));
            var target = bodies.FirstOrDefault(b => BodyName(b) is "Mun" or "Minmus" or "Duna" && BodyName(b) != current);
            var setBody = bigMap.GetType().GetMethods(AllMembers).FirstOrDefault(m => m.Name == "setBody" && m.GetParameters().Length == 1);
            _log($"{tag}: current body '{current}', {bodies.Count} bodies, target '{(target is null ? "none" : BodyName(target))}', setBody {(setBody is null ? "absent" : setBody.GetParameters()[0].ParameterType.Name)}");
            if (target is null || setBody is null || !setBody.GetParameters()[0].ParameterType.IsInstanceOfType(target))
                return;
            setBody.Invoke(bigMap, new[] { target });
            _log($"{tag}: setBody({Read(target, "bodyName")}) returned; big map body now '{Read(Raw(bigMap, "currentBody") ?? Raw(bigMap, "body"), "bodyName")}'");
            LogCameras(tag);
        }
        catch (Exception e)
        {
            _log($"{tag}: {e.GetType().Name}: {(e.InnerException ?? e).Message}");
        }
    }

    /// <summary>
    /// Plan 2275: clicks the big map's "Projection" checkbox through the GUI input the toolbar toggles use (the element whose text is
    /// "Projection", in a window of SCANsat's canvas). Logs what it found; nothing else is set.
    /// </summary>
    private void ToggleBigMapProjection(double t)
    {
        var tag = $"[Periapsis.Godot] scansat-flight: big map projection toggle at {t:F0} s";
        if (_provider is null)
            return;
        var windows = _provider.GuiWindows().ToList();
        var matches = windows.SelectMany(w => w.Elements.Select(e => (Window: w, Element: e)))
            .Where(x => x.Element.Kind.ToString() == "Toggle" && (x.Element.Text ?? "").Contains("Projection", StringComparison.OrdinalIgnoreCase))
            .ToList();
        _log($"{tag}: {matches.Count} 'Projection' toggle(s) among {windows.Count} windows [{string.Join(", ", windows.Select(w => w.Owner))}]");
        var first = matches.FirstOrDefault();
        if (first.Element is null)
            return;
        _provider.GuiInput(new Periapsis.Sim.World.ExternalGuiInput(Periapsis.Sim.World.ExternalGuiInputKind.Click, first.Element.Key));
        _log($"{tag}: clicked '{first.Element.Text}' in '{first.Window.Owner}'; taken [{string.Join(", ", _provider.LastInputTaken)}], dropped [{string.Join(", ", _provider.LastInputDropped)}]");
    }

    /// <summary>Plan 2275: a body's name as the stock field holds it (the reflection read wraps it in a description).</summary>
    private static string BodyName(object? body) => Raw(body, "bodyName")?.ToString() ?? "";

    /// <summary>Plan 1846: SCANsat's zoom map's own <c>RefreshMap</c> (the call its colour and type controls make), then the pixel count after it.</summary>
    private void RefreshZoomMap(double t)
    {
        var tag = $"[Periapsis.Godot] scansat-flight: zoom refresh at {t:F0} s";
        try
        {
            var ctrl = _provider?.ComponentObjects("SCANcontroller").FirstOrDefault();
            var zoomType = ctrl is null ? null : FindType(ctrl.GetType().Assembly, "SCAN_UI_ZoomMap");
            var zoom = zoomType is null ? null : Raw(zoomType, "Instance");
            if (zoom is null)
            {
                _log($"{tag}: no zoom map window");
                return;
            }
            var before = Pixels(Raw(Raw(zoom, "spotmap"), "map"));
            zoom.GetType().GetMethod("RefreshMap", AllMembers, null, Type.EmptyTypes, null)?.Invoke(zoom, null);
            _log($"{tag}: RefreshMap called; before {before}");
        }
        catch (Exception ex)
        {
            _log($"{tag}: refresh failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static System.Type? FindType(System.Reflection.Assembly assembly, string name)
    {
        try
        {
            return assembly.GetTypes().FirstOrDefault(t => t.Name == name);
        }
        catch (System.Reflection.ReflectionTypeLoadException)
        {
            return null;
        }
    }

    /// <summary>The value of a field or property (instance, or static when given a Type), or null when absent or unset.</summary>
    private static object? Raw(object? o, string name)
    {
        if (o is null)
            return null;
        var type = o as System.Type ?? o.GetType();
        var target = o is System.Type ? null : o;
        for (var t = type; t is not null; t = t.BaseType)
        {
            var f = t.GetField(name, AllMembers);
            if (f is not null)
                return f.GetValue(target);
            var p = t.GetProperty(name, AllMembers);
            if (p is not null && p.GetIndexParameters().Length == 0 && p.CanRead)
                return p.GetValue(target);
        }
        return null;
    }

    private static bool Has(object? o, string name)
    {
        if (o is null)
            return false;
        var type = o as System.Type ?? o.GetType();
        for (var t = type; t is not null; t = t.BaseType)
            if (t.GetField(name, AllMembers) is not null || t.GetProperty(name, AllMembers) is not null)
                return true;
        return false;
    }

    private static string Read(object? o, string name)
    {
        if (o is null)
            return name + "=(no object)";
        return Has(o, name) ? name + "=" + Show(Raw(o, name)) : name + "=absent";
    }

    /// <summary>A value as text: SCANsat's build and map objects one level deep, a collection by its count, anything else by its type name.</summary>
    private static string Show(object? v, int depth = 0)
    {
        switch (v)
        {
            case null: return "null";
            case string s: return "'" + s + "'";
            case bool or int or long or float or double or Guid or Enum: return v.ToString() ?? "null";
        }
        var name = v.GetType().Name;
        if (depth < 2 && name == "SCANdata")
            return $"SCANdata{{body {Show(Raw(v, "bodyName") ?? Raw(Raw(v, "body"), "bodyName"))}, built {Show(Raw(v, "built"))}, buildStep {Show(Raw(v, "buildStep"))}, "
                + $"mapBuilding {Show(Raw(v, "mapBuilding"))}, overlayBuilding {Show(Raw(v, "overlayBuilding"))}, controllerBuilding {Show(Raw(v, "controllerBuilding"))}, buildLastFrame {Show(Raw(v, "buildLastFrame"))}}}";
        if (depth < 2 && name == "SCANmap")
            return $"SCANmap{{mType {Show(Raw(v, "mType"), depth + 1)}, mapstep {Show(Raw(v, "mapstep"))}, mapheight {Show(Raw(v, "mapheight"))}, mapwidth {Show(Raw(v, "mapwidth"))}, "
                + $"passComplete {Show(Raw(v, "passComplete"))}, gpuRendered {Show(Raw(v, "gpuRendered"))}, data {Show(Raw(v, "data"), depth + 1)}}}";
        if (Has(v, "bodyName"))
            return "body " + Show(Raw(v, "bodyName"));
        if (Has(v, "Count") && Raw(v, "Count") is int count)
            return name + "[" + count + "]";
        return name;
    }

    /// <summary>A texture's centre pixel and how many of its pixels are black, grey (the map background) or other, read by reflection.</summary>
    private static string Pixels(object? tex)
    {
        if (tex is null)
            return "map=null";
        var get = tex.GetType().GetMethod("GetPixel", new[] { typeof(int), typeof(int) });
        if (get is null)
            return "map has no GetPixel";
        var w = Raw(tex, "width") is int width ? width : 0;
        var h = Raw(tex, "height") is int height ? height : 0;
        if (w <= 0 || h <= 0)
            return "map " + w + "x" + h;
        int black = 0, grey = 0, other = 0, clear = 0;
        string centre = "";
        var histogram = new System.Collections.Generic.Dictionary<string, int>();
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var c = get.Invoke(tex, new object[] { x, y });
                var r = Convert.ToSingle(Raw(c, "r"));
                var g = Convert.ToSingle(Raw(c, "g"));
                var b = Convert.ToSingle(Raw(c, "b"));
                var a = Convert.ToSingle(Raw(c, "a"));
                if (x == w / 2 && y == h / 2)
                    centre = $"centre rgba {r:F2},{g:F2},{b:F2},{a:F2}";
                var key = $"{r:F2},{g:F2},{b:F2},{a:F2}";
                histogram[key] = histogram.TryGetValue(key, out var n) ? n + 1 : 1;
                if (a < 0.005f)
                {
                    clear++;
                    continue;
                }
                if (a < 0.5f)
                    continue;
                if (r + g + b < 0.05f)
                    black++;
                else if (Math.Abs(r - g) < 0.01f && Math.Abs(g - b) < 0.01f)
                    grey++;
                else
                    other++;
            }
        var top = string.Join(" | ", histogram.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} x{kv.Value}"));
        return $"map {w}x{h} {centre}; clear {clear}, opaque black {black}, opaque grey {grey}, opaque coloured {other}; top colours {top}";
    }

    private static int Count(object? o)
    {
        if (o is null)
            return -1;
        if (Raw(o, "Count") is int count)
            return count;
        return Items(o).Count();
    }

    /// <summary>The items of an enumerable; a dictionary's entries by their value.</summary>
    private static System.Collections.Generic.IEnumerable<object> Items(object? o)
    {
        if (o is not System.Collections.IEnumerable e || o is string)
            yield break;
        foreach (var item in e)
        {
            if (item is null)
                continue;
            yield return item.GetType().Name.StartsWith("KeyValuePair", StringComparison.Ordinal) ? Raw(item, "Value") ?? item : item;
        }
    }

    /// <summary>Plan 1798: writes each GUI window the provider holds (frame, title, owner, and each element's kind, size, key and picture size) to the log.</summary>
    private void LogWindows()
    {
        var windows = _provider?.GuiWindows() ?? Array.Empty<Periapsis.Sim.World.ExternalGuiWindow>();
        _log($"[Periapsis.Godot] scansat-flight: {windows.Count} GUI window(s)");
        foreach (var w in windows)
        {
            _log($"[Periapsis.Godot] scansat-flight: window '{w.Title}' owner {w.Owner} at {w.X:F0},{w.Y:F0} size {w.Width:F0}x{w.Height:F0}, {w.Elements.Count} element(s)");
            foreach (var e in w.Elements.Take(12))
            {
                var picture = e.TextureName.StartsWith(Periapsis.Sim.World.ExternalTextures.Prefix, StringComparison.Ordinal)
                    && Periapsis.Sim.World.ExternalTextures.TryGet(e.TextureName, out var p) ? $" picture {p.Width}x{p.Height}" : "";
                _log($"[Periapsis.Godot] scansat-flight:   {e.Kind} at {e.X:F0},{e.Y:F0} size {e.Width:F0}x{e.Height:F0}{picture} text '{e.Text}' key '{e.Key}'");
            }
        }
    }

    /// <summary>
    /// Plan 1800: clicks the index-th toggle of SCANsat's toolbar strip (the first is the map, the same click a player makes) through the GUI input
    /// path, and logs whether the mod's control took it.
    /// </summary>
    private void PressToolbarToggle(int index)
    {
        if (_provider is null)
            return;
        var toolbar = _provider.GuiWindows().FirstOrDefault(w => w.Owner == "Canvas:SCAN_Toolbar"); // plan 2036: a canvas window is found by its root's name
        var toggle = toolbar?.Elements.Where(e => e.Kind.ToString() == "Toggle").ElementAtOrDefault(index);
        if (toggle is null)
        {
            _log($"[Periapsis.Godot] scansat-flight: toolbar toggle {index} not found");
            return;
        }
        _provider.GuiInput(new Periapsis.Sim.World.ExternalGuiInput(Periapsis.Sim.World.ExternalGuiInputKind.Click, toggle.Key));
        _log($"[Periapsis.Godot] scansat-flight: toolbar toggle {index} ('{toggle.Text}') clicked; taken [{string.Join(", ", _provider.LastInputTaken)}], dropped [{string.Join(", ", _provider.LastInputDropped)}]");
    }

    /// <summary>Plan 1811: the titles of the GUI windows the provider holds now, after a click.</summary>
    private void LogWindowTitles(string label)
    {
        var titles = _provider?.GuiWindows().Select(w => w.Title) ?? Enumerable.Empty<string>();
        _log($"[Periapsis.Godot] scansat-flight: windows {label}: [{string.Join(", ", titles)}]");
    }

    /// <summary>Plan 1811: the controller's height-map build (its row, the window's claim), read by name from the live objects every few seconds.</summary>
    private void ProbeBuild(double t)
    {
        try
        {
            const System.Reflection.BindingFlags f = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy;
            static object? Read(object? o, string name)
            {
                if (o is null)
                    return null;
                var ty = o.GetType();
                return ty.GetProperty(name, f)?.GetValue(o) ?? ty.GetField(name, f)?.GetValue(o);
            }
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SCANsat");
            var controllerType = asm?.GetType("SCANsat.SCANcontroller");
            var controller = controllerType?.GetField("instance", f)?.GetValue(null);
            var data = Read(controller, "buildingData");
            var requests = Read(controller, "heightMapRequests") as System.Collections.ICollection;
            var line = $"probe t={t:F1} currentlyBuilding={Read(controller, "currentlyBuilding")} requests={requests?.Count} buildingData={(data is null ? "null" : "set")}";
            if (data is not null)
            {
                var temp = Read(data, "tempHeightMap") as Array;
                var filled = 0;
                if (temp is not null && temp.Rank == 2)
                {
                    for (var lat = 0; lat < temp.GetLength(1); lat++)
                        for (var lon = 0; lon < temp.GetLength(0); lon++)
                            if (Convert.ToDouble(temp.GetValue(lon, lat)) != 0.0)
                            {
                                filled++;
                                break;
                            }
                }
                line += $" built={Read(data, "Built")} mapBuilding={Read(data, "mapBuilding")} controllerBuilding={Read(data, "controllerBuilding")} tempRowsFilled={(temp is null ? "none" : filled.ToString())}";
            }
            _log($"[Periapsis.Godot] scansat-flight: {line}");
        }
        catch (Exception ex)
        {
            _log($"[Periapsis.Godot] scansat-flight: probe failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private double _nextProbe = 6.0;


    /// <summary>Plan 1814: every label that says something about a build (a percentage, "Generating", "Database") as the probe sees it; a change is logged.</summary>
    private readonly System.Collections.Generic.HashSet<string> _seenLabels = new(StringComparer.Ordinal);

    private void LogBuildLabels(double t)
    {
        foreach (var w in _provider?.GuiWindows() ?? Array.Empty<Periapsis.Sim.World.ExternalGuiWindow>())
            foreach (var e in w.Elements)
            {
                if (e.Kind != Periapsis.Sim.World.ExternalGuiKind.Label && e.Kind != Periapsis.Sim.World.ExternalGuiKind.Button)
                    continue;
                if (!(e.Text.Contains('%', StringComparison.Ordinal) || e.Text.Contains("Generat", StringComparison.OrdinalIgnoreCase)
                    || e.Text.Contains("Database", StringComparison.OrdinalIgnoreCase)))
                    continue;
                var line = $"'{w.Title}' {e.Kind} at {e.X:F0},{e.Y:F0} text '{e.Text}'";
                if (_seenLabels.Add(line))
                    _log($"[Periapsis.Godot] scansat-flight: build label t={t:F1} {line}");
            }
    }

    /// <summary>Plan 1814: each texture a SCANsat window draws, with its place, tint, texture coordinates, picture size and mean brightness.</summary>
    private void LogTextures()
    {
        foreach (var w in _provider?.GuiWindows() ?? Array.Empty<Periapsis.Sim.World.ExternalGuiWindow>())
        {
            if (!w.Title.StartsWith("SCAN_", StringComparison.Ordinal))
                continue;
            foreach (var e in w.Elements.Where(e => e.Kind == Periapsis.Sim.World.ExternalGuiKind.Texture))
            {
                Periapsis.Sim.World.ExternalTextures.Picture? pic = null;
                if (e.TextureName.StartsWith(Periapsis.Sim.World.ExternalTextures.Prefix, StringComparison.Ordinal)
                    && Periapsis.Sim.World.ExternalTextures.TryGet(e.TextureName, out var p))
                    pic = p;
                var mean = pic is { } q ? MeanLuma(q) : -1;
                var size = pic is { } r ? r.Width + "x" + r.Height : "none";
                var alpha = pic is { } s ? AlphaInfo(s) : "";
                _log($"[Periapsis.Godot] scansat-flight: texture '{w.Title}' at {e.X:F0},{e.Y:F0} size {e.Width:F0}x{e.Height:F0} uv {e.Uv} tint {e.Tint} picture {size} meanLuma {mean:F3} {alpha} key '{e.Key}'");
            }
        }
    }

    /// <summary>Plan 1814: the share of fully transparent pixels, and the picture's centre pixel (RGBA), to tell an unpainted hole from a black one.</summary>
    private static string AlphaInfo(Periapsis.Sim.World.ExternalTextures.Picture p)
    {
        var rgba = p.Rgba;
        var pixels = p.Width * p.Height;
        if (pixels <= 0 || rgba.Length < pixels * 4)
            return "alpha unreadable";
        var clear = 0;
        for (var i = 0; i < pixels; i++)
            if (rgba[i * 4 + 3] == 0)
                clear++;
        var c = ((p.Height / 2) * p.Width + p.Width / 2) * 4;
        // The bounding box of the opaque near-black pixels (luma under 16 of 255): the dark patch, if there is one.
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, dark = 0;
        for (var y = 0; y < p.Height; y++)
            for (var x = 0; x < p.Width; x++)
            {
                var o = (y * p.Width + x) * 4;
                if (rgba[o + 3] == 0 || 0.299 * rgba[o] + 0.587 * rgba[o + 1] + 0.114 * rgba[o + 2] >= 16)
                    continue;
                dark++;
                x0 = Math.Min(x0, x);
                y0 = Math.Min(y0, y);
                x1 = Math.Max(x1, x);
                y1 = Math.Max(y1, y);
            }
        var box = dark == 0 ? "no dark pixels" : $"dark {dark} px box {x0},{y0}-{x1},{y1}";
        return $"clearShare {clear / (double)pixels:F3} centre rgba {rgba[c]},{rgba[c + 1]},{rgba[c + 2]},{rgba[c + 3]} {box}";
    }

    private static double MeanLuma(Periapsis.Sim.World.ExternalTextures.Picture p)
    {
        var rgba = p.Rgba;
        double sum = 0;
        var n = 0;
        for (var i = 0; i + 3 < rgba.Length; i += 4 * 7)
        {
            sum += (0.299 * rgba[i] + 0.587 * rgba[i + 1] + 0.114 * rgba[i + 2]) / 255.0;
            n++;
        }
        return n == 0 ? -1 : sum / n;
    }

    /// <summary>Plan 1811: SCANsat's own caught exceptions (its catch logs through Debug.Log, an Info line the head does not write).</summary>
    private void LogCaught()
    {
        foreach (var text in _caught.Take(40))
            _log($"[Periapsis.Godot] scansat-flight: SCANsat's log line: {text.Replace('\n', ' ').Replace('\r', ' ')}");
    }

    private readonly System.Collections.Generic.List<string> _caught = new();

    private void RecordCaught(string kind, string text)
    {
        if (text.Contains("Something Went Wrong", StringComparison.Ordinal) || text.StartsWith("[SCANsat]", StringComparison.Ordinal))
            _caught.Add(kind + ": " + text);
    }

    /// <summary>Plan 1800: the fields of SCANsat's controller component (its type, and whether each field is set), for the map's cause.</summary>
    private void LogController(string label)
    {
        try
        {
            foreach (var type in new[] { "SCANcontroller", "SCAN_UI_Loader", "SCAN_UI_BigMap" })
            {
                var lines = _provider?.DescribeComponents(type, type == "SCANcontroller" ? "appLauncher" : null) ?? Array.Empty<string>();
                if (lines.Count == 0)
                    _log($"[Periapsis.Godot] scansat-flight: no {type} in the scene {label}");
                foreach (var line in lines)
                    _log($"[Periapsis.Godot] scansat-flight: {type} {label} on {line}");
            }
        }
        catch (Exception ex)
        {
            _log($"[Periapsis.Godot] scansat-flight: controller dump failed {label}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool Press(string ownerPart)
    {
        var button = _railButton(ownerPart);
        if (button is null)
            return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    private void StartScan()
    {
        if (_provider?.World is not { } world)
        {
            _log("[Periapsis.Godot] scansat-flight: no native world; the scan is not started");
            return;
        }
        try
        {
            var part = world.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.partInfo?.name?.StartsWith("scansat-radar", StringComparison.Ordinal) == true);
            var module = part?.Modules.Cast<object>().FirstOrDefault(m => m.GetType().Name == "SCANsat");
            var start = module?.GetType().GetMethod("startScan", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (module is null || start is null)
            {
                _log("[Periapsis.Godot] scansat-flight: SCANsat's module is not on the craft");
                return;
            }
            world.Runtime.Guard(() => start.Invoke(module, null));
            _log("[Periapsis.Godot] scansat-flight: scan started through SCANsat's startScan");
        }
        catch (Exception ex)
        {
            _log("[Periapsis.Godot] scansat-flight: starting the scan failed: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private string ScanState()
    {
        try
        {
            var part = _provider?.World?.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.partInfo?.name?.StartsWith("scansat-radar", StringComparison.Ordinal) == true);
            var module = part?.Modules.Cast<object>().FirstOrDefault(m => m.GetType().Name == "SCANsat");
            var scanning = module?.GetType().GetField("scanning", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(module);
            return "scanning " + (scanning?.ToString() ?? "unknown");
        }
        catch (Exception ex)
        {
            return "state unreadable: " + ex.GetType().Name;
        }
    }
}
