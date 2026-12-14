// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.ModHost.Native;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2316: the <c>life-support-flight</c> scenario. A crewed pod (<see cref="WriteCraft"/>, a pod on a small tank and a liquid engine) is in a
/// 100 km orbit (<c>-site orbit -orbit-alt 100000</c>) with TAC Life Support loaded from its own DLLs (<c>-mods</c>, <c>PERIAPSIS_MODHOST_NATIVE=1</c>).
/// Its crew is seated from the roster at 2 s if the orbit spawn left the pod empty. The mod's toolbar button is pressed from the tool rail at 4 s
/// (the same rail button a click presses, found by its owner's name), the "Life Support Monitoring" window is listed at each probe, its picture is
/// taken at 12 s (<c>life-support-window.png</c>), and the button is pressed again at 16 s to close it. Every window element's text is logged, so
/// the figures the window shows (food, water, oxygen, electricity times) can be read in the log.
/// Plan 2360: the craft's supplies (Food, Water, Oxygen, charge as the sim holds them) are logged every 2 s from the crew's seating on, so any
/// life-support mod's use shows in the log. Run with <c>-site pad</c> the pod is put in orbit at 3 s (<see cref="LaunchAt"/>), as a launch has it: the
/// background-simulation mod uses no supplies for a person it first meets away from the pad.
/// </summary>
public sealed class LifeSupportFlightCheck
{
    public const string Scenario = "life-support-flight";

    /// <summary>The run's length in simulated seconds (the harness frames are 1/30 s).</summary>
    public const double ScenarioSeconds = 20.0;

    public const double CrewAt = 2.0, OpenAt = 4.0, ProbeAt = 6.0, ShotAt = 12.0, CloseAt = 16.0;

    /// <summary>
    /// The owner of the TAC toolbar button, matched by containment. The mod's button is the toolbar stand-in's (REPOSoftTech's
    /// <c>RSTUtils.AppLauncherToolBar</c>), titled "Thunder Aerospace"; the owner is the stand-in's name, not TAC's folder.
    /// </summary>
    /// Plan 2360: <c>PERIAPSIS_LS_BUTTON</c> names another owner (the background-simulation mod's button is owned by its assembly, <c>Kerbalism</c>).
    public static readonly string OwnerMatch = System.Environment.GetEnvironmentVariable("PERIAPSIS_LS_BUTTON") is { Length: > 0 } owner ? owner : "RSTUtils.AppLauncherToolBar";

    /// <summary>The window's title as the mod sets it (the match is by containment, so a wrapped title still matches); <c>PERIAPSIS_LS_WINDOW</c> names another.</summary>
    public static readonly string WindowTitle = System.Environment.GetEnvironmentVariable("PERIAPSIS_LS_WINDOW") is { Length: > 0 } title ? title : "Life Support";

    /// <summary>The craft this scenario flies: a pod on a small tank and a liquid engine (the stock parts the TAC flight test uses).</summary>
    private const string CraftText = "ship = TAC Life Support\nversion = periapsis-harness\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTankSmallFlat_200\n}\n"
        + "PART\n{\n\tpart = fuelTankSmallFlat_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n\tlink = liquidEngine_v2_300\n}\n"
        + "PART\n{\n\tpart = liquidEngine_v2_300\n\tpos = 0,-3.3,0\n\trot = 0,0,0,1\n\tattN = top,fuelTankSmallFlat_200_0|0|0\n}\n";

    private readonly NativeModuleProvider? _provider;
    private readonly DemoFreePlaySession _session;
    private readonly Func<string, Button?> _railButton;
    private readonly Func<string> _railState;
    private readonly string _outDir;
    private readonly Action<string> _saveShot;
    private readonly Action<string> _log;
    private readonly Action _finish;
    private bool _crewSeated, _opened, _probed, _shot, _closed, _launched;
    private double _nextSupplies;

    /// <summary>Plan 2360: when a run started on the pad puts the crewed pod in orbit.</summary>
    public const double LaunchAt = 3.0;

    public LifeSupportFlightCheck(NativeModuleProvider? provider, DemoFreePlaySession session, Func<string, Button?> railButton, Func<string> railState,
        string outDir, Action<string> saveShot, Action<string> log, Action finish)
    {
        _provider = provider;
        _session = session;
        _railButton = railButton;
        _railState = railState;
        _outDir = outDir;
        _saveShot = saveShot;
        _log = log;
        _finish = finish;
    }

    public static bool IsScenario(string? scenario) => string.Equals(scenario, Scenario, StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes the craft this scenario flies into <paramref name="directory"/> and returns its path.</summary>
    public static string WriteCraft(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "life-support-flight.craft");
        File.WriteAllText(path, CraftText);
        return path;
    }

    /// <summary>Called once a frame before the session steps; the simulated time is the harness's.</summary>
    public void DriveBeforeStep(double simSeconds)
    {
        if (!_crewSeated && simSeconds >= CrewAt)
        {
            _crewSeated = true;
            var seated = _session.CrewPrimaryFromRoster();
            _log($"[Periapsis.Godot] life-support-flight: crew seated from the roster: {seated}; aboard {CrewAboard()}; {Supplies()}");
        }
        // Plan 2360: started on the pad (-site pad), the crewed pod is put in a 100 km orbit at 3 s, as a launch has it (the background-simulation mod
        // takes a person it first meets away from the pad for a rescue, which uses no supplies), and crewed again from the roster.
        if (!_launched && simSeconds >= LaunchAt && _session.PrimarySituation() == VesselSituation.Landed)
        {
            _launched = true;
            var placed = _session.TechParts is { } parts && _session.TrySpawnSingleCraftOrbital(WriteCraft(_outDir), parts, _session.ResourceDensitiesKgPerUnit, 100_000);
            var seated = _session.CrewPrimaryFromRoster();
            _log($"[Periapsis.Godot] life-support-flight: put in orbit from the pad: {placed}; crew seated: {seated}; aboard {CrewAboard()}");
        }
        if (_crewSeated && simSeconds >= _nextSupplies)
        {
            _nextSupplies = simSeconds + 2.0;
            _log($"[Periapsis.Godot] life-support-flight: supplies at {simSeconds:F1} s: {Supplies()}");
        }
        if (!_opened && simSeconds >= OpenAt)
        {
            _opened = true;
            ListButtons();
            var pressed = Press();
            _log($"[Periapsis.Godot] life-support-flight: TAC's rail button pressed: {pressed}");
        }
        if (!_probed && simSeconds >= ProbeAt)
        {
            _probed = true;
            LogWindow("probe");
        }
        if (!_shot && simSeconds >= ShotAt)
        {
            _shot = true;
            LogWindow("before the picture");
            _saveShot(Path.Combine(_outDir, "life-support-window.png"));
            _log($"[Periapsis.Godot] life-support-flight: picture taken at {simSeconds:F1} s");
        }
        if (!_closed && simSeconds >= CloseAt)
        {
            _closed = true;
            var pressed = Press();
            _log($"[Periapsis.Godot] life-support-flight: TAC's rail button pressed to close: {pressed}");
        }
        if (_closed && simSeconds >= CloseAt + 1.0)
        {
            LogWindow("after the close");
            _finish();
        }
    }

    private int CrewAboard() => _session.PrimaryCrew.Values.Sum(n => n.Count());

    /// <summary>Plan 2360: the primary craft's life-support tanks (Food, Water, Oxygen, the charge) as the sim holds them, and its situation.</summary>
    private string Supplies()
    {
        var tanks = _session.PrimaryInventory?.Tanks;
        string Of(string name) => (tanks?.Where(t => t.Definition.Name == name).Sum(t => t.Amount) ?? 0.0).ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        return $"situation {_session.PrimarySituation()}, crew {CrewAboard()}, Food {Of("Food")}, Water {Of("Water")}, Oxygen {Of("Oxygen")}, ElectricCharge {Of("ElectricCharge")}";
    }

    /// <summary>Lists every rail button the head has (owner, key), so a run shows which one is TAC's.</summary>
    private void ListButtons()
    {
        var buttons = _provider?.ToolbarButtons() ?? Array.Empty<Periapsis.Sim.World.ExternalToolbarButton>();
        _log($"[Periapsis.Godot] life-support-flight: {buttons.Count} toolbar button(s); {_railState()}");
        foreach (var b in buttons)
            _log($"[Periapsis.Godot] life-support-flight:   button owner '{b.Owner}' key '{b.Key}' title '{b.Title}'");
    }

    private bool Press()
    {
        var button = _railButton(OwnerMatch);
        if (button is null)
            return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    /// <summary>Logs the Life Support window, if it is up, with every element's text and key (the figures the window shows).</summary>
    private void LogWindow(string label)
    {
        var windows = _provider?.GuiWindows() ?? Array.Empty<Periapsis.Sim.World.ExternalGuiWindow>();
        var window = windows.FirstOrDefault(w => w.Title.Contains(WindowTitle, StringComparison.OrdinalIgnoreCase));
        _log($"[Periapsis.Godot] life-support-flight: {label}: {windows.Count} GUI window(s), life support window {(window is null ? "not up" : "up")}"
            + (windows.Count > 0 ? "; titles: " + string.Join(" | ", windows.Select(w => $"'{w.Title}' ({w.Owner})")) : ""));
        if (window is null)
            return;
        _log($"[Periapsis.Godot] life-support-flight:   window '{window.Title}' owner {window.Owner} at {window.X:F0},{window.Y:F0} size {window.Width:F0}x{window.Height:F0}, {window.Elements.Count} element(s)");
        foreach (var e in window.Elements)
            _log($"[Periapsis.Godot] life-support-flight:   {e.Kind} at {e.X:F0},{e.Y:F0} size {e.Width:F0}x{e.Height:F0} text '{e.Text}' key '{e.Key}'");
    }
}
