// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Globalization;
using Periapsis.ModHost.Native;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2254: a KAS link through a save and a fresh launch. Two runs of <c>-harness kas-cable</c> with the same pair (the tow bar on the pad, or the winch
/// pair in orbit) and a temporary <c>-saves</c> folder:
/// <list type="bullet">
/// <item><c>PERIAPSIS_KAS_SAVE=1</c>: the pair is linked as usual; <see cref="SaveAfterLinkSeconds"/> after the link the flight is written to the sandbox
/// game's quicksave (the F5 path, <see cref="FlightSaveService.Quicksave"/>), the link state is logged, and the run ends.</item>
/// <item><c>PERIAPSIS_KAS_RESUME=1</c>: a fresh launch with <c>-resume-game sandbox</c>. Nothing is added or linked: the pair comes back from the save, the
/// port is the second vessel, and the scripted pull (and the strut's HOLDS reading, or the orbit pair's round trip) runs on the restored link. The state is
/// logged once the resume is in (<c>kas-resume</c>).</item>
/// </list>
/// Both logs carry the session's links, the host's joints and the separation, so the pair reads HOLDS, FAILS or not restored at the picture.
/// </summary>
public sealed partial class KasCableCheck
{
    /// <summary>Plan 2254: write the save after the link (<c>PERIAPSIS_KAS_SAVE=1</c>).</summary>
    public static readonly bool SaveMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_SAVE") == "1";

    /// <summary>Plan 2254: the pair is resumed from a save, not built (<c>PERIAPSIS_KAS_RESUME=1</c>).</summary>
    public static readonly bool ResumeMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_RESUME") == "1";

    /// <summary>Plan 2254: the save is written this long after the link, before the pull (the tow bar's pull is at two seconds after its link).</summary>
    public const double SaveAfterLinkSeconds = 1.0;

    /// <summary>Plan 2254: the saves root the harness writes to and resumes from (the run's <c>-saves</c>, never the player's). Set by the head.</summary>
    public GameFolder? SavesFolder { get; set; }

    private bool _saved, _resumeLogged;

    /// <summary>Plan 2254: a resumed run has its pair already: the link is marked made at the start, the port is the second vessel of the save.</summary>
    private void StartResumed(double simSeconds)
    {
        _added = true;
        _linked = true;
        _linkedAt = simSeconds;
        _portIndex = _session.World.Vessels.Count > 1 ? 1 : -1;
        if (OrbitMode)
            _yanked = _released = _secondYanked = _retracted = true;
        _log($"[Periapsis.Godot] kas-resume: start at t {simSeconds:F2} s, vessels {_session.World.Vessels.Count}, port vessel {_portIndex}");
    }

    /// <summary>Plan 2254: after the first step of a resumed run, the link as the save gave it back (links, host joints, separation).</summary>
    private void LogResumed(double simSeconds)
    {
        _resumeLogged = true;
        _log($"[Periapsis.Godot] kas-resume: restored at t {simSeconds:F2} s, {LinkState()}");
        LogLinkEnds("resume");
        // Plan 2254: the flight parts the host holds after the resume (name and flight id) and the links each KAS module reports.
        if (ExternalModules.Provider is NativeModuleProvider host)
            foreach (var (vessel, partId, part) in host.FlightPartsOfVessels())
                _log($"[Periapsis.Godot] kas-resume: part {part?.name} flight id {part?.flightID} (vessel {vessel}, part {partId}), vessel {part?.vessel?.vesselName}");
    }

    /// <summary>
    /// Plan 2257: the link's two ends as KAS holds them (each module's transform and its part's and vessel's places, up and forward) and KAS's own
    /// link checks of the source against the port, logged at the save and again after a resume so the two can be compared.
    /// </summary>
    private void LogLinkEnds(string tag)
    {
        if (ExternalModules.Provider is not NativeModuleProvider provider)
            return;
        var source = provider.FlightModules("KASLinkSourceInteractive").FirstOrDefault();
        if (source.Module is null)
        {
            _log($"[Periapsis.Godot] kas-ends {tag}: no link source module");
            return;
        }
        foreach (var port in provider.FlightModules("KASLinkTargetBase").Where(m => m.Vessel != source.Vessel))
        {
            _log($"[Periapsis.Godot] kas-ends {tag}: source {PlaceOf(source.Module)}; port {PlaceOf(port.Module)}");
            _log($"[Periapsis.Godot] kas-ends {tag}: KAS checks {KasRefusalReasons(source.Module, port.Module, logCandidates: false)}");
        }
    }

    /// <summary>Plan 2254: the flight to the sandbox game's quicksave, as F5 writes it; then the run ends (the save is the product, not the picture).</summary>
    private void SaveLinkedFlight(double simSeconds)
    {
        _saved = true;
        if (SavesFolder is null)
        {
            _log("[Periapsis.Godot] kas-save: no saves folder (pass -saves <temp dir>)");
            _finish();
            return;
        }
        _log($"[Periapsis.Godot] kas-save: before the save at t {simSeconds:F2} s, {LinkState()}");
        LogLinkEnds("save");
        var result = FlightSaveService.Quicksave(SavesFolder, null, _session, null, FlightSavePoint.FlightMode);
        _log($"[Periapsis.Godot] kas-save: {(result.Saved ? "saved" : "NOT saved: " + result.Error)} to game '{result.GameSlug}' point {GameFolder.QuicksaveName}");
        _finish();
    }
}
