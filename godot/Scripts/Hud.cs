// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Globalization;
using Godot;
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Data.Scene;
using Periapsis.GodotHead.Mods;
using Periapsis.GodotHead.Ui;
using Periapsis.Mod.AlarmClock.Head;
using Periapsis.Mod.ScanMap.Head;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// The flight HUD (plan 266): one theme (<see cref="UiTheme"/> through <see cref="UiKit.BuildTheme"/>) over the navball instrument and the
/// flight readouts. Replaces the plan 258 text label. Everything it shows comes from <see cref="FlightHudSnapshot"/>. Plan 267 adds the stage stack,
/// the time-warp bar, the tool rail and the resources panel the rail opens. Plan 268 adds the part windows, the flight messages and the heat indicator. Plan 270 adds the manoeuvre panel the rail opens and the burn readout; plan 321 keeps the centre clear (navball left of it, the top boxes split round it), adds the burn-timer arc and shrinks the warp bar.
/// </summary>
public partial class Hud : CanvasLayer
{
    private readonly string _installRoot;
    private readonly Action<StabilityHoldMode> _setHoldMode;
    private readonly Action<string> _log;
    private readonly BodyTextureCatalog? _catalog;
    private readonly Action<double> _requestWarp;
    private readonly DemoFreePlaySession _session;

    /// <summary>Plan 436: reads the player's navball position (0..1 along the bottom, null = plan 321's place) and size factor from the settings.</summary>
    public Func<(double? X, double Size)>? NavballPrefs { get; set; }

    /// <summary>Plan 1490: reads the Navball style setting (true = the generated, sharp map; false = the install's own); null keeps the view's default.</summary>
    public Func<bool>? NavballSharp { get; set; }

    private (double? X, double Size) _appliedNavballPrefs = (null, 1.0);

    /// <summary>Plan 436: lays the HUD out again when the navball settings changed (polled each refresh).</summary>
    public void ApplyNavballPrefs()
    {
        // Plan 1490: the ball's colour map (the generated one or the install's) follows the setting, polled with the rest.
        if (Navball is not null && NavballSharp?.Invoke() is { } sharp && Navball.Sharp != sharp)
            Navball.Sharp = sharp;
        if (NavballPrefs?.Invoke() is { } now && (now.X != _appliedNavballPrefs.X || Math.Abs(NavballRules.ClampSize(now.Size) - _appliedNavballPrefs.Size) > 1e-4))
            Place();
    }

    /// <summary>The navball instrument; null until the node is in the tree.</summary>
    public NavballView? Navball { get; private set; }

    /// <summary>The readouts; null until the node is in the tree.</summary>
    public FlightReadouts? Readouts { get; private set; }

    /// <summary>The stage stack; null until the node is in the tree.</summary>
    public StageStackView? Stack { get; private set; }

    /// <summary>The time-warp bar; null until the node is in the tree.</summary>
    public TimeWarpBar? WarpBar { get; private set; }

    private readonly TickHealthFilter _tickHealth = new();
    private double _tickHealthClock;

    /// <summary>The tool rail; null until the node is in the tree.</summary>
    public ToolRail? Rail { get; private set; }

    /// <summary>The resources panel; null until the node is in the tree.</summary>
    public ResourcesPanel? Resources { get; private set; }

    private CrewMood _crewMood = CrewMood.Calm;

    /// <summary>Plan 352: forces the mood the crew portraits show (harness); null follows the vessel's load.</summary>
    public CrewMood? CrewMoodOverride { get; set; }

    /// <summary>The mood the crew portraits show now.</summary>
    public CrewMood CrewMoodNow => _crewMood;

    /// <summary>The crew panel (plan 285); null until the node is in the tree.</summary>
    public CrewPanel? Crew { get; private set; }

    /// <summary>Plan 689: the panel the rail's Overlays tool opens (the map's overlay switches); its <see cref="OverlaysPanel.Source"/> is set by the host.</summary>
    public OverlaysPanel? Overlays { get; private set; }

    /// <summary>The vessels tool's panel (plan 286); null until the node is in the tree.</summary>
    public VesselsPanel? Vessels { get; private set; }

    /// <summary>The transfer tool's panel (plan 286); null until the node is in the tree.</summary>
    public TransferPanel? Transfer { get; private set; }

    /// <summary>Plan 422: the contract tracker the rail's Contracts button opens (career games only; null elsewhere).</summary>
    public ContractsWindow? ContractTracker { get; private set; }

    /// <summary>Plan 426: the survey waypoints of the accepted contracts that are near, over the ground (career games with contracts only).</summary>
    public FlightWaypointMarkers? Waypoints { get; private set; }

    /// <summary>Plan 740: the pink dot and distance on a target vessel 100 m to 1 km away.</summary>
    public FlightTargetMarker? TargetMarker { get; private set; }

    /// <summary>The message window the rail's Messages button opens (plan 364); null until the node is in the tree. (<see cref="Messages"/> is the toast line.)</summary>
    public MessagesWindow? Inbox { get; private set; }

    /// <summary>Plan 1808 pass A: the flight's mod tool windows (the alarm clock's and any other mod's), by the tool's key; made with the flight's panels.</summary>
    private ModToolWindows? _modWindows;

    /// <summary>
    /// Plan 1391: the alarm clock window the rail's Alarms button opens (flight and map). Plan 1808 pass A: the clock's own window, found through the mods' tools
    /// (the clock is a mod); null until the panels are built. Kept for the harness, which reads the clock's rows and buttons.
    /// </summary>
    public AlarmClockWindow? AlarmClock => _modWindows?.Window(AlarmClockHead.Key) as AlarmClockWindow;

    /// <summary>Plan 1404 (plan 2030: the scan map mod's tool): the big scan map the rail's Scan map tool opens (flight and map view); null while the mod is off.</summary>
    public ScanMapWindow? ScanMap => _modWindows?.Window(ScanMapHead.ScanMapKey) as ScanMapWindow;

    /// <summary>Plan 1443 (plan 2030: the scan map mod's tool): the small scan map; null while the mod is off.</summary>
    public ScanSmallMapWindow? ScanSmallMap => _modWindows?.Window(ScanMapHead.SmallMapKey) as ScanSmallMapWindow;
    /// <summary>The note shown while the force-vector overlay is on (the arrows are log-scaled); null until the node is in the tree.</summary>
    public Label? ForceNote { get; private set; }

    /// <summary>The display name of the go-outside key, for the crew panel's header (the boot node sets it from the bindings).</summary>
    public Func<string> GoOutsideKeyName { get; set; } = () => "O";

    /// <summary>The display name of the board key, for the on-screen Board prompt (the boot node sets it from the bindings).</summary>
    public Func<string> BoardKeyName { get; set; } = () => "B";

    /// <summary>Plan 323: the "B Board" prompt, shown while the controlled person could board something now (the sim's own rule); null until the node is in the tree.</summary>
    public Label? BoardPrompt { get; private set; }

    /// <summary>Plan 2125: the mods' on-screen messages (a hint such as KAS's "[Y]: Pickup connector"), one label above the board prompt; hidden while no mod has one up.</summary>
    public Label? ModHint { get; private set; }

    /// <summary>The display name of the take-control key, for the vessels panel (the boot node sets it from the bindings).</summary>
    public Func<string> TakeControlKeyName { get; set; } = () => "P";

    /// <summary>The part windows (plan 268); null until the node is in the tree.</summary>
    public PartWindows? Windows { get; private set; }

    /// <summary>Plan 1617: the external modules' immediate-mode windows.</summary>
    public ExternalGuiLayer? ExternalGui { get; private set; }

    /// <summary>The science dialog (plan 405); null until the node is in the tree.</summary>
    public ScienceDialog? Science { get; private set; }

    /// <summary>The career bar (plan 427); null until the node is in the tree.</summary>
    public CareerBar? Career { get; private set; }

    /// <summary>The bottom edge of the career bar at the top centre, 0 while it is hidden (plan 429: the map's network button sits under it).</summary>
    public float CareerBarBottom => Career is { Visible: true } bar ? (float)(bar.Position.Y + bar.Size.Y) : 0f;

    /// <summary>The flight messages (plan 268); null until the node is in the tree.</summary>
    public FlightMessages? Messages { get; private set; }

    /// <summary>The overheat indicator (plan 268); null until the node is in the tree.</summary>
    public HeatIndicatorView? Heat { get; private set; }

    /// <summary>Plan 1618: the structural load line (the same pill as the heat line, under it); null until the node is in the tree.</summary>
    public HeatIndicatorView? Stress { get; private set; }

    /// <summary>Plan 429: the signal indicator (bars and a line of text; hidden while the network is off); null until the node is in the tree.</summary>
    public SignalIndicator? Signal { get; private set; }

    /// <summary>The manoeuvre panel (plan 270); null until the node is in the tree.</summary>
    public ManoeuvrePanel? Manoeuvre { get; private set; }

    /// <summary>The burn model (plan 270): its bands and timer fraction drive the navball's burn arc, the only burn indicator in flight.</summary>
    public BurnBarModel BurnModel { get; } = new();

    /// <summary>The burn text (countdown, burn time, delta-v remaining) right of the navball; text only, no bar. Null until the node is in the tree.</summary>
    public BurnReadout? Burn { get; private set; }

    /// <summary>Plan 386: the suicide-burn readout (airless bodies with a predicted landing).</summary>
    public LandingReadout? Landing { get; private set; }

    /// <summary>Plan 416: the target on the HUD (name, distance, speed, closing, next closest approach); hidden with no target.</summary>
    public TargetReadout? TargetInfo { get; private set; }

    /// <summary>Plan 416: the popup of a right click on another vessel in flight (Set as target, Switch to vessel).</summary>
    public TargetMenu? TargetPopup { get; private set; }

    /// <summary>
    /// Plan 416: opens the popup for vessel <paramref name="index"/> at a screen position: set or clear it as the target, or take control of it (the Vessels tool's refusals apply).
    /// </summary>
    public void OpenVesselMenu(int index, Vector2 screen, string? partInstanceId = null)
    {
        if (TargetPopup is null || index <= DemoFreePlaySession.PrimaryVesselIndex || index >= _session.World.Vessels.Count)
            return;
        var name = string.IsNullOrEmpty(_session.World.Vessels[index].Vessel.Name) ? Txt.Get("#PERI_hud_vessel_n", index.ToString()) : _session.World.Vessels[index].Vessel.Name!;
        var refusal = _session.SwitchRefusal(index);
        var switchEntry = new TargetMenu.Entry(Txt.Get("#PERI_hud_switch_vessel"), refusal ?? Txt.Get("#PERI_hud_switch_vessel_tip"), () => _session.SwitchControlTo(index), refusal is null);
        // Plan 1350: a right click on a docking port of another vessel targets the port (its position and its docking axis); "Target vessel" still targets the whole craft.
        if (_session.IsTargetablePort(index, partInstanceId))
        {
            var portId = partInstanceId!;
            var portIsTarget = _session.TargetVesselIndex == index && _session.TargetPortPartId == portId;
            var vesselEntry = new TargetMenu.Entry(Txt.Get("#PERI_hud_target_vessel"), Txt.Get("#PERI_hud_target_vessel_tip"), () =>
            {
                if (_session.SetTarget(index) is { } failedVessel)
                    _log("[Periapsis.Godot] cannot target: " + failedVessel);
            });
            TargetPopup.OpenAt(screen, Txt.Get("#PERI_hud_docking_port", name), portIsTarget,
                () =>
                {
                    if (_session.SetTargetPort(index, portId) is { } failed)
                        _log("[Periapsis.Godot] cannot target: " + failed);
                },
                () => _session.ClearTarget(),
                new[] { vesselEntry, switchEntry });
            return;
        }
        TargetPopup.OpenAt(screen, name, _session.TargetVesselIndex == index && _session.TargetPortPartId is null,
            () =>
            {
                if (_session.SetTarget(index) is { } failed)
                    _log("[Periapsis.Godot] cannot target: " + failed);
            },
            () => _session.ClearTarget(),
            new[] { switchEntry });
    }

    /// <summary>The flight menu (plan 273): Space Centre and Settings; null until the node is in the tree.</summary>

    /// <summary>Raised when the flight menu's Space Centre button is pressed (the boot node saves and enters the hub).</summary>
    public event Action? SpaceCentreRequested;

    /// <summary>Raises <see cref="SpaceCentreRequested"/> as the pause menu's Space Centre entry does (a harness shortcut for the path the player takes through Escape).</summary>
    public void RequestSpaceCentre() => SpaceCentreRequested?.Invoke();

    /// <summary>Raises <see cref="SettingsRequested"/> as the pause menu's Settings entry does.</summary>
    public void RequestSettings() => SettingsRequested?.Invoke();

    /// <summary>Raised when the flight menu's Settings button is pressed.</summary>
    public event Action? SettingsRequested;

    /// <summary>True while the manoeuvre panel is open.</summary>
    public bool ManoeuvreOpen => Manoeuvre is { Visible: true };

    /// <summary>True while the crew panel is open.</summary>
    public bool CrewOpen => Crew is { Visible: true };

    /// <summary>True while the resources panel is open.</summary>
    public bool ResourcesOpen => Resources is { Visible: true };

    /// <param name="installRoot">The reference install (the navball ball comes from it).</param>
    /// <param name="setHoldMode">Sets the session's stability hold mode.</param>
    /// <param name="log">Log sink.</param>
    /// <param name="catalog">The install's texture catalogue (the stage icon atlas comes from it).</param>
    /// <param name="requestWarp">Asks for a warp rate (a click on the warp bar); the caller clamps it.</param>
    /// <param name="session">The session the part windows read and command.</param>
    public Hud(string installRoot, Action<StabilityHoldMode> setHoldMode, Action<string> log, BodyTextureCatalog? catalog, Action<double> requestWarp, DemoFreePlaySession session)
    {
        _session = session;
        _installRoot = installRoot;
        ScanMapStyles.InstallRoot ??= installRoot; // plan 1443: where the scanner mod's colour files are looked for
        _setHoldMode = setHoldMode;
        _log = log;
        _catalog = catalog;
        _requestWarp = requestWarp;
    }

    /// <summary>A click on the SAS button (plan 327): off or another mode armed becomes "hold the current attitude, on"; on in that mode turns the assist off, as the T key does.</summary>
    /// <summary>Plan 375: a click on a switch button presses its action group, the same trigger the key calls; a refusal is said on screen.</summary>
    private void ClickGroup(Periapsis.Sim.Craft.ActionGroupFlags group)
    {
        if (_session.TriggerActionGroup(group).Message is { } message)
            Messages?.Show(message);
    }

    private void ClickAssist()
    {
        // Plan 327: the SAS button also picks the hold mode: on in hold-current switches off, anything else switches on in hold-current. The switch itself is the SAS group.
        if (!_session.SasAvailable)
        {
            Messages?.Show(Txt.Get("#PERI_hud_sas_refusal", _session.SasRefusal ?? ""));
            return;
        }
        var on = _session.StabilityAssistEnabled;
        if (on && _session.StabilityHoldMode == StabilityHoldMode.Current)
        {
            ClickGroup(Periapsis.Sim.Craft.ActionGroupFlags.SAS);
            return;
        }
        _setHoldMode(StabilityHoldMode.Current);
        if (!on)
            ClickGroup(Periapsis.Sim.Craft.ActionGroupFlags.SAS);
    }

    /// <summary>Plan 668: the veil of g blackout; its alpha follows the crew's dimming (0 clear, 0.96 out).</summary>
    public ColorRect? GBlackout { get; private set; }

    private void UpdateGBlackout(double dimming)
    {
        if (GBlackout is null)
            return;
        var visible = dimming > 0.01;
        if (GBlackout.Visible != visible)
            GBlackout.Visible = visible;
        if (visible)
        {
            var alpha = (float)(dimming * 0.96);
            if (Math.Abs(GBlackout.Color.A - alpha) > 0.004f)
                GBlackout.Color = new Color(0f, 0f, 0f, alpha);
        }
    }

    public override void _Ready()
    {
        var root = new Control { Theme = UiKit.BuildTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        _hudRoot = root;

        // Plan 668: the g-blackout cue, a dark veil over the world and under every instrument (the crew's vision going).
        GBlackout = new ColorRect { Name = "GBlackout", Color = new Color(0f, 0f, 0f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        GBlackout.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(GBlackout);

        var assets = NavballAssets.Load(_installRoot, new TextureCache(_log), _log);
        Navball = new NavballView(assets);
        root.AddChild(Navball);
        ModReservedHud.Add(Navball); // plan 2078: the navball is a head panel a mod window first shown (or later placed) stays off, as the other flight panels
        Readouts = new FlightReadouts(
            mode =>
            {
                if (!_session.SasAvailable)
                {
                    Messages?.Show(Txt.Get("#PERI_hud_sas_refusal", _session.SasRefusal ?? ""));
                    return;
                }
                if (_session.HoldModeRefusal(mode) is { } levelRefusal)
                {
                    Messages?.Show(levelRefusal);
                    return;
                }
                _setHoldMode(mode);
                // Plan 327: choosing a hold mode with the assist off switches it on (nothing would be held otherwise).
                if (!_session.StabilityAssistEnabled)
                    _session.StabilityAssistEnabled = true;
            },
            ClickAssist,
            () => ClickGroup(Periapsis.Sim.Craft.ActionGroupFlags.RCS),
            // Plan 340 and 375: the brake latch, the gear and the lights are the Brakes, Gear and Light groups, pressed as their keys press them.
            () => ClickGroup(Periapsis.Sim.Craft.ActionGroupFlags.Brakes),
            () => ClickGroup(Periapsis.Sim.Craft.ActionGroupFlags.Gear),
            () => ClickGroup(Periapsis.Sim.Craft.ActionGroupFlags.Light));
        root.AddChild(Readouts);
        // Plan 2029: the flight panels the enabled mods draw (the readouts mod's orbit and thrust box), in the readouts' layer; a switched-off mod has none.
        // Plan 2274: one panel that cannot be added (a freed control, or a head that fails) is logged and skipped. An exception here would end the HUD's build
        // before the mod window layer below, which then stays null for the whole flight.
        foreach (var panel in ModFlightPanels.All)
        {
            try
            {
                root.AddChild(panel.Control);
            }
            catch (Exception ex)
            {
                _log("[Periapsis.Godot] a mod's flight panel was not added to the HUD, and is left out of this flight: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        // Plan 2082: the altitude box is now the readouts mod's; a mod window first shown keeps off it as it did off the core box (plan 2065).
        // Kerbalism follow-up: every flight panel, the right-hand column's too (the orbit and thrust box at the top right): a mod's monitor anchored at the
        // screen's right edge covered it.
        foreach (var panel in ModFlightPanels.All)
            ModReservedHud.Add(panel.Control);

        Stack = new StageStackView(new StageIconAtlas(_catalog, _log));
        root.AddChild(Stack);
        WarpBar = new TimeWarpBar(_requestWarp);
        root.AddChild(WarpBar);
        ModReservedHud.Add(WarpBar); // plan 2065: a mod window first shown over the warp bar moves off it, as over the other flight panels
        Resources = new ResourcesPanel();
        root.AddChild(Resources);
        Crew = new CrewPanel(_session, () => GoOutsideKeyName(), Periapsis.Data.Content.InstallLayout.DataDirectory(_installRoot), _log, () => _crewMood);
        root.AddChild(Crew);
        Overlays = new OverlaysPanel();
        root.AddChild(Overlays);
        Vessels = new VesselsPanel(_session, () => TakeControlKeyName());
        root.AddChild(Vessels);
        Transfer = new TransferPanel(_session);
        root.AddChild(Transfer);
        TargetMarker = new FlightTargetMarker(_session);
        root.AddChild(TargetMarker);
        root.MoveChild(TargetMarker, 0); // under every panel
        Inbox = new MessagesWindow(_session.Messages);
        root.AddChild(Inbox);
        // Plan 1808 pass A: every mod tool that appears in the flight gets its window here (the alarm clock's is one), made from the mod's contribution.
        _modWindows = new ModToolWindows(ModSurface.Flight, _session, index => _session.SwitchControlTo(index));
        foreach (var window in _modWindows.Windows)
            root.AddChild(window);
        // Plan 2044 (plan 1699): the small scan map has no rail button; the big scan map's icon button opens it, and it is closed the same way.
        if (ScanMap is not null && ScanSmallMap is not null)
            ScanMap.OpenSmallMap = () => TogglePanel(ScanSmallMap, ScanMapHead.SmallMapKey);
        if (_session.ContractsActive)
        {
            Waypoints = new FlightWaypointMarkers(_session);
            root.AddChild(Waypoints);
            root.MoveChild(Waypoints, 0); // under every panel
            ContractTracker = new ContractsWindow(_session) { Live = true };
            root.AddChild(ContractTracker);
        }
        Rail = new ToolRail(id =>
        {
            if (id == ToolRail.ContractsId)
                TogglePanel(ContractTracker, id);
            else if (id == ToolRail.OverlaysId)
                TogglePanel(Overlays, id);
            else if (id == ToolRail.VesselsId)
                TogglePanel(Vessels, id);
            else if (id == ToolRail.TransferId)
                TogglePanel(Transfer, id);
            else if (id == ToolRail.MessagesId)
                TogglePanel(Inbox, id);
            else if (_modWindows?.Window(id) is { } modWindow)
                TogglePanel(modWindow, id); // Plan 1808 pass A: a mod's tool (its key is its rail id).
            else if (id == ToolRail.CrewId)
                ToggleCrew();
            else if (id == ToolRail.ResourcesId)
                ToggleResources();
            else if (id == ToolRail.ManoeuvreId)
                ShowManoeuvre(!ManoeuvreOpen);
        }, contracts: ContractTracker is not null);
        root.AddChild(Rail);
        // Plan 2043: the tool rail is a head panel a mod window first shown or moved over is placed off. The window layer clamps a window off the rail when it
        // draws; a window placed before that clamp must already clear the rail, or the clamp moves it onto a window beside it.
        Periapsis.GodotHead.Ui.ModReservedHud.Add(Rail);
        // Plan 1808 pass A: a mod's tool goes on the rail with the label and tooltip its keys name, under its key as the rail id. Pass B: in front of the stock
        // tool its contribution names (RailBefore), or after the stock tools when it names none.
        // Plan 2044: a tool with no rail button (RailButton false) is opened by another window; it gets no button here.
        foreach (var tool in ModUi.ToolsFor(ModSurface.Flight))
            if (tool.RailButton)
                Rail.AddExtra(tool.Key, Txt.Get(tool.LabelKey), tool.Icon(), Txt.Get(tool.TooltipKey), tool.RailBefore);
        // Plan 2021: a tool window lights its rail button while it is shown, however it closed (its rail button, its title bar's X, Escape).
        FollowRail(Crew, ToolRail.CrewId);
        FollowRail(Resources, ToolRail.ResourcesId);
        FollowRail(Overlays, ToolRail.OverlaysId);
        FollowRail(Vessels, ToolRail.VesselsId);
        FollowRail(Transfer, ToolRail.TransferId);
        FollowRail(Inbox, ToolRail.MessagesId);
        FollowRail(ContractTracker, ToolRail.ContractsId);
        FollowRail(Manoeuvre, ToolRail.ManoeuvreId);
        if (Manoeuvre is not null)
            Manoeuvre.VisibilityChanged += () =>
            {
                if (!Manoeuvre.Visible)
                    Manoeuvre.CancelDrag();
            };
        foreach (var tool in _modWindows.Tools)
            FollowRail(_modWindows.Window(tool.Key), tool.Key);
        Heat = new HeatIndicatorView();
        root.AddChild(Heat);
        Stress = new HeatIndicatorView();
        root.AddChild(Stress);
        // Plan 427: the career bar (funds, science, reputation, the converting marker), the one the space centre and the editor have.
        Career = new CareerBar();
        root.AddChild(Career);
        Career.LayoutChanged += () => CallDeferred(nameof(Place));
        // Plan 429: the signal indicator under the status readout (shown only while the communication network is on).
        Signal = new SignalIndicator(Periapsis.Sim.CommNet.CommNetTexts.Load(_installRoot));
        root.AddChild(Signal);
        Messages = new FlightMessages();
        root.AddChild(Messages);
        BoardPrompt = UiKit.WorldOutlined(UiKit.Text("B  Board", UiTheme.FontHeading, UiTheme.Text));
        BoardPrompt.Name = "BoardPrompt";
        BoardPrompt.Visible = false;
        root.AddChild(BoardPrompt);
        ModHint = UiKit.WorldOutlined(UiKit.Text("", UiTheme.FontHeading, UiTheme.Text));
        ModHint.Name = "ModHint";
        ModHint.Visible = false;
        root.AddChild(ModHint);
        ForceNote = UiKit.WorldOutlined(UiKit.Text(Txt.Get("#PERI_hud_force_note"), UiTheme.FontCaption, UiTheme.TextDim));
        ForceNote.Name = "ForceNote";
        ForceNote.Visible = false;
        root.AddChild(ForceNote);
        // Plan 270: the manoeuvre panel the rail opens.
        Manoeuvre = new ManoeuvrePanel(_session);
        root.AddChild(Manoeuvre);
        // Plan 321 (restored, plan 811): the burn text right of the navball, no bar.
        Burn = new BurnReadout(BurnModel);
        root.AddChild(Burn);
        // Plan 386: the suicide-burn readout right of the navball.
        Landing = new LandingReadout();
        root.AddChild(Landing);
        Landing.VisibilityChanged += () => CallDeferred(nameof(Place));
        // Plan 416: the target readout in the same column, above the others.
        TargetInfo = new TargetReadout();
        root.AddChild(TargetInfo);
        TargetInfo.VisibilityChanged += () => CallDeferred(nameof(Place));
        TargetInfo.Resized += () => CallDeferred(nameof(Place));
        // Last, so the windows are drawn over everything else.
        Windows = new PartWindows(_session, _log);
        root.AddChild(Windows);
        // Plan 1617: the native mod layer's immediate-mode windows (empty, and passing every click through, without a provider), over the part windows.
        ExternalGui = new ExternalGuiLayer { Rail = Rail }; // plan 1619: a mod's toolbar buttons go into the tool rail
        root.AddChild(ExternalGui);
        // Plan 416: the vessel popup is over the part windows.
        TargetPopup = new TargetMenu();
        root.AddChild(TargetPopup);
        // Plan 405: the science dialog (an experiment's result, a part's stored data), over the part windows.
        Science = new ScienceDialog(_session);
        root.AddChild(Science);

        root.Resized += Place;
        // Plan 363: "Reset window positions" (or another game's layout) puts the moved panels back to the default places.
        Action onLayout = () => CallDeferred(nameof(Place));
        WindowLayoutStore.Changed += onLayout;
        TreeExiting += () => WindowLayoutStore.Changed -= onLayout;
        Stack.Resized += Place;
        WarpBar.Resized += Place;
        Rail.Resized += Place;
        Resources.Resized += Place;
        Crew.Resized += Place;
        Overlays.Resized += Place;
        Vessels.Resized += Place;
        Transfer.Resized += Place;
        Inbox.Resized += Place;
        foreach (var window in _modWindows!.Windows)
            window.Resized += Place; // Plan 1808 pass A: every mod tool's window is placed like the stock panels.
        if (ContractTracker is not null)
            ContractTracker.Resized += Place;
        Heat.Resized += Place;
        Stress.Resized += Place;
        Manoeuvre.Resized += Place;
        CallDeferred(nameof(Place));
    }

    /// <summary>
    /// The map view is shown or hidden (plan 269). The Unity head hides nothing in its map view, and neither does this one, except the part windows: they
    /// belong to the vessel the map is not showing, and a world click is not routed to the flight scene then.
    /// </summary>
    public void SetMapMode(bool map)
    {
        if (Windows is not null)
            Windows.Visible = !map;
    }

    /// <summary>Opens or closes the manoeuvre panel (the rail's Manoeuvre button, and a node placed in the map).</summary>
    public void ShowManoeuvre(bool open)
    {
        if (Manoeuvre is null || Rail is null)
            return;
        Manoeuvre.Visible = open;
        Rail.SetOpen(ToolRail.ManoeuvreId, open);
        if (!open)
            Manoeuvre.CancelDrag();
    }

    /// <summary>Opens or closes the crew panel (the rail's Crew button).</summary>
    public void ToggleCrew()
    {
        if (Crew is null || Rail is null)
            return;
        PerfLog.Event(Crew.Visible ? "Crew window closed" : "Crew window opened");
        using var crewScope = PerfLog.Begin("crew-toggle");
        Crew.Visible = !Crew.Visible;
        Rail.SetOpen(ToolRail.CrewId, Crew.Visible);
        if (Crew.Visible)
            Crew.Refresh();
        Place();
    }

    /// <summary>Opens or closes one of the plan 286 tool panels (the rail's Docking, Vessels and Transfer buttons).</summary>
    public void TogglePanel(Control? panel, string railId)
    {
        if (panel is null || Rail is null)
            return;
        panel.Visible = !panel.Visible;
        Rail.SetOpen(railId, panel.Visible);
        if (panel.Visible)
            RefreshPanel(panel, 0.0);
        Place();
    }

    private void RefreshPanel(Control panel, double deltaSeconds)
    {
        switch (panel)
        {
            case VesselsPanel vessels:
                vessels.Refresh();
                break;
            case OverlaysPanel overlays:
                overlays.Refresh();
                break;
            case TransferPanel transfer:
                transfer.Refresh(deltaSeconds);
                break;
            case MessagesWindow inbox:
                inbox.Refresh();
                break;
            case AlarmClockWindow alarms:
                alarms.Refresh();
                break;
            case ScanMapWindow scan:
                scan.Refresh(true);
                break;
            case ScanSmallMapWindow small:
                small.Refresh(true);
                break;
            case ContractsWindow contracts:
                contracts.Refresh();
                break;
        }
    }

    /// <summary>
    /// Plan 1808 pass A: opens a mod's tool window (by its key) on the flight; no change when it is open or when the flight does not show the tool. A fired alarm
    /// reaches it through the alarm clock's head (replacing the alarm-only ShowAlarmClock of plan 1391).
    /// </summary>
    public void OpenModTool(string toolKey)
    {
        if (_modWindows?.Window(toolKey) is { Visible: false } window)
            TogglePanel(window, toolKey);
    }

    /// <summary>Opens or closes the resources panel (the rail's Resources button).</summary>
    public void ToggleResources()
    {
        if (Resources is null || Rail is null)
            return;
        Resources.Visible = !Resources.Visible;
        Rail.SetOpen(ToolRail.ResourcesId, Resources.Visible);
        Place();
    }

    /// <summary>Plan 2021: a tool window's rail button shows it open while it is shown, however it was closed; the panels behind it are laid out again.</summary>
    private void FollowRail(Control? panel, string id)
    {
        if (panel is null)
            return;
        panel.VisibilityChanged += () =>
        {
            Rail?.SetOpen(id, panel.Visible);
            CallDeferred(nameof(Place));
        };
    }

    /// <summary>The movable tool panels in the order they are laid out from the right (plan 422 adds the contract tracker in a career game).</summary>
    private Control[] ToolPanels()
    {
        // Plan 1808 pass A: the mods' windows come after the stock panels, in the order the mods were found (the alarm clock's is the first of them).
        // Plan 2030: a floating window (the scan maps) places itself and is not stacked in this column.
        var panels = new System.Collections.Generic.List<Control> { Crew!, Vessels!, Transfer!, Inbox!, Overlays! };
        if (_modWindows is not null)
            panels.AddRange(_modWindows.StackedWindows);
        if (ContractTracker is not null)
            panels.Add(ContractTracker);
        return panels.ToArray();
    }

    /// <summary>Plan 363: puts a movable panel at its default place, unless the player has moved it: it then keeps the place stored for the current screen.</summary>
    private static void SetPlace(Control panel, Vector2 position)
    {
        if (panel is DraggablePanel { Moved: true } moved)
            moved.ApplyAnchor();
        else
            panel.Position = position;
    }

    private void Place()
    {
        if (Navball is null || Stack is null || WarpBar is null || Rail is null || Resources is null || Crew is null || Vessels is null || Transfer is null || Inbox is null || Heat is null || Messages is null || Manoeuvre is null)
            return;
        var size = GetViewport().GetVisibleRect().Size;
        var margin = UiTheme.Px(UiTheme.Margin);
        var gap = UiTheme.Px(UiTheme.Gap);
        // Plan 321: the navball sits a little left of the screen centre, which stays clear.
        // Plan 436: the player's position and size (settings) move and scale the whole instrument, its readouts and the boxes beside it.
        var (prefX, prefSize) = NavballPrefs?.Invoke() ?? (null, 1.0);
        var navScale = (float)NavballRules.ClampSize(prefSize);
        if (Mathf.Abs(Navball.UserScale - navScale) > 1e-4f)
            Navball.SetUserScale(navScale);
        _appliedNavballPrefs = (prefX, navScale);
        var footprint = Navball.FootprintSize;
        Navball.Position = new Vector2((float)NavballRules.Left(size.X, footprint.X, prefX, UiTheme.Px(UiTheme.NavballShiftLeft)), size.Y - footprint.Y - UiTheme.Px(UiTheme.Margin * 0.5f));
        foreach (var box in new Control?[] { Burn, TargetInfo, Landing })
            if (box is not null)
                box.Scale = new Vector2(navScale, navScale);
        // Right-hand column: the tool rail at the top right, the warp bar at the bottom right, the stage stack on the bottom left of the rail
        // and above the bar (it grows upward), the resources panel left of the stack, below the altitude readout (so it covers no card).
        // Plan 1797: the rail fits between its top margin and the warp bar's top (the bar is under it at the right); a short window scales its buttons down,
        // then wraps them into a second column, so no button goes under the screen edge or the bar.
        Rail.FitTo((float)(size.Y - margin - WarpBar.Size.Y - gap - margin));
        Rail.Position = new Vector2(size.X - margin - Rail.Size.X, margin);
        WarpBar.Position = new Vector2(size.X - margin - WarpBar.Size.X, size.Y - margin - WarpBar.Size.Y);
        // Plan 321: the stack keeps right of the clear centre; on a screen too small for the full width its cards narrow (to a floor) instead.
        var centre = UiTheme.CentreClearRegion(size);
        var availableStack = size.X - margin - Rail.Size.X - gap - (centre.End.X + gap);
        var cardWidth = Mathf.Clamp(availableStack, UiTheme.Px(UiTheme.StageCardMinWidth), UiTheme.Px(UiTheme.StageCardWidth));
        if (Mathf.Abs(cardWidth - Stack.CardWidth) >= 0.5f)
        {
            Stack.SetCardWidth((float)cardWidth);
            Stack.ResetSize();
        }
        var stackLeft = size.X - margin - Rail.Size.X - gap - Stack.Size.X;
        var stackBottom = WarpBar.Position.Y - gap;
        // Plan 321: the readouts first (the data panel right of the clear centre); a stack that would reach up into the data panel starts under it, its cards closing up to make the room.
        // Plan 2029: the data panel is the readouts mod's now; the mods place their flight panels here, in the same order.
        Readouts?.PlacePanels();
        // Plan 2082: the mods' flight panels (the altitude box on the left, the orbit box on the right) are placed after the core's status panel, which they start under.
        ModFlightPanels.PlaceAll(new FlightPanelLayout(Readouts is null ? default : new Rect2(Readouts.StatusPanel.Position, Readouts.StatusPanel.Size)));
        // Plan 429: the signal indicator under the status readout at the top left (the top right is too narrow at 1280 x 720 beside the data panel, whatever its text); the manoeuvre panel
        // moves down under it. Hidden, it takes no room.
        // Plan 691: on a narrow screen the altitude box also sits under the status panel, and the pill ("Partial Control" is the widest line) ran into it, so the box goes under the pill.
        double signalBottom = 0.0;
        if (Signal is not null)
        {
            double signalTop = UiTheme.Px(UiTheme.ToastTop);
            if (Readouts is not null)
                signalTop = Mathf.Max(signalTop, Readouts.StatusPanel.Position.Y + Readouts.StatusPanel.Size.Y + gap);
            Signal.Position = new Vector2(margin, (float)signalTop);
            if (Signal.Shown)
            {
                signalBottom = signalTop + Signal.PillSize.Y + gap;
                // Plan 2082: a left-column panel the pill would cover (the altitude box, plan 691) goes under the pill; the same rule as before the move.
                var pillRect = new Rect2(margin, (float)signalTop, Signal.PillSize.X, Signal.PillSize.Y);
                foreach (var leftBox in ModFlightPanels.LeftOfCentreControls())
                {
                    if (pillRect.Grow(gap).Intersects(new Rect2(leftBox.Position, leftBox.Size)))
                        leftBox.Position = new Vector2(leftBox.Position.X, (float)signalBottom);
                }
            }
        }
        // Plan 427: the career bar at the top centre. It sits between the altitude box and the data panel when it fits there; a wider bar (or a narrow screen) goes under whichever panel it would touch.
        if (Career is { Visible: true } career)
        {
            career.ResetSize();
            var left = (size.X - career.Size.X) * 0.5f;
            double barTop = margin;
            // Plan 2082: the left-column panels (the altitude box) are the ones the bar must clear on the left; with none shown there is nothing to clear.
            if (ModFlightPanels.LeftOfCentreRect() is { } altitude0)
            {
                var altitudeEnd = altitude0.End.X + gap;
                if (left < altitudeEnd)
                    barTop = Mathf.Max(barTop, altitude0.End.Y + gap);
            }
            // Plan 2029: the right-hand column's panels (the readouts mod's orbit box) are the ones the bar must clear; with none shown there is nothing to clear.
            if (ModFlightPanels.RightOfCentreRect() is { } data0)
            {
                var dataStart = data0.Position.X - gap;
                if (left + career.Size.X > dataStart)
                    barTop = Mathf.Max(barTop, data0.Position.Y + data0.Size.Y + gap);
            }
            career.Position = new Vector2(left, (float)barTop);
        }
        double stackTop = Mathf.Max(margin, stackBottom - Stack.NaturalHeight);
        // Plan 2029: the right-hand column's panels are the readouts mod's orbit box (none when the mod is off: the stack is not squeezed).
        if (ModFlightPanels.RightOfCentreRect() is { } data)
        {
            var dataBottom = data.Position.Y + data.Size.Y + gap;
            if (stackLeft < data.Position.X + data.Size.X + gap && stackTop < dataBottom)
            {
                var overflow = dataBottom + Stack.NaturalHeight - stackBottom;
                var squeezed = Stack.Squeeze((float)Mathf.Max(0.0, overflow));
                stackTop = Mathf.Max(dataBottom, stackBottom - squeezed);
            }
            else
            {
                Stack.Squeeze(0f);
            }
        }
        else
        {
            Stack.Squeeze(0f);
        }
        Stack.Position = new Vector2(stackLeft, stackTop);
        SetPlace(Resources, new Vector2(stackLeft - gap - Resources.Size.X, UiTheme.Px(UiTheme.ResourcesPanelTop)));
        // Plans 285 and 286: the crew, docking, vessels and transfer panels in the same place, each left of the ones that are open before it.
        var panelRight = stackLeft - gap - (Resources.Visible && !Resources.Moved ? Resources.Size.X + gap : 0f);
        foreach (var panel in ToolPanels())
        {
            SetPlace(panel, new Vector2(panelRight - panel.Size.X, UiTheme.Px(UiTheme.ResourcesPanelTop)));
            if (panel.Visible && !((DraggablePanel)panel).Moved)
                panelRight -= panel.Size.X + gap;
        }
        // Plan 321: the tool panels (resources, crew, docking...) start under the data panel, which is on their side of the screen.
        double panelTop = UiTheme.Px(UiTheme.ResourcesPanelTop);
        if (ModFlightPanels.RightOfCentreRect() is { } column)
            panelTop = Mathf.Max(panelTop, column.Position.Y + column.Size.Y + gap);
        SetPlace(Resources, new Vector2(Resources.Position.X, panelTop));
        foreach (var panel in ToolPanels())
            SetPlace(panel, new Vector2(panel.Position.X, panelTop));
        // Plan 327: the flight menu (Space Centre, Settings) is gone from the HUD; both are in the Escape pause menu. The heat line sits under the altitude box (clear of the status panel).
        // Plan 2082: the altitude box is a mod's left-column panel; with the mod off the heat line sits at the top centre, as with no altitude box.
        var altitude = ModFlightPanels.LeftOfCentreRect();
        double menuTop = altitude is { } altitudeRect ? altitudeRect.End.Y + gap : margin;
        var heatWidth = UiTheme.Px(UiTheme.HeatWidth);
        double heatLeft = altitude is { } heatRect ? heatRect.End.X - heatWidth : (size.X - heatWidth) * 0.5f;
        double heatTop = menuTop;
        if (Readouts is not null && heatLeft < Readouts.StatusPanel.Position.X + Readouts.StatusPanel.Size.X + gap)
            heatTop = Mathf.Max(heatTop, Readouts.StatusPanel.Position.Y + Readouts.StatusPanel.Size.Y + gap);
        Heat.Position = new Vector2(Mathf.Max(margin, heatLeft), heatTop);
        if (Stress is not null)
            Stress.Position = new Vector2(Heat.Position.X, heatTop + (Heat.PillSize.Y > 0 ? Heat.PillSize.Y + gap : 0f));
        // Plans 268 and 427: the messages at the top centre under the career bar (or the top edge without one): the strip between the altitude box and the data panel is as wide as a toast, and nothing
        // else lives there, so a toast of three lines (a launch charge, a strategy's price) no longer lands on the altitude box as it did at the top left. (Plan 477: the flight's corners all hold panels
        // - status, altitude, signal and manoeuvre at the left, the data panel and the rail at the right, the stage stack below - so the flight keeps the top strip; the space centre and the tracking
        // station, whose corners are free, show theirs in the bottom left.)
        double toastTop = margin;
        if (Career is { Visible: true } placedBar)
            toastTop = placedBar.Position.Y + placedBar.Size.Y + gap;
        Messages.Position = new Vector2((size.X - UiTheme.Px(UiTheme.ToastWidth)) * 0.5f, (float)toastTop);
        // Plan 323: the board prompt, centred above the navball.
        if (BoardPrompt is not null)
            BoardPrompt.Position = new Vector2(Navball.Position.X + (footprint.X - BoardPrompt.Size.X) * 0.5f, Navball.Position.Y - BoardPrompt.Size.Y - gap);
        // Plan 2125: the mods' hint, centred above the board prompt's place.
        if (ModHint is not null && BoardPrompt is not null)
            ModHint.Position = new Vector2(Navball.Position.X + (footprint.X - ModHint.Size.X) * 0.5f, BoardPrompt.Position.Y - ModHint.Size.Y - gap);
        // Plan 286: the force overlay's note, bottom left.
        if (ForceNote is not null)
            ForceNote.Position = new Vector2(margin, size.Y - margin - gap - UiTheme.Px(UiTheme.FontCaption) * 1.6f);
        // Plan 270: the manoeuvre panel at the left, right of the hold-button column; the burn bar left of the navball, on its bottom edge.
        // Plan 321: under the status panel and the flight menu (the menu now sits under the altitude box).
        double manoeuvreTop = UiTheme.Px(UiTheme.ManoeuvrePanelTop);
        if (Readouts is not null)
            manoeuvreTop = Mathf.Max(manoeuvreTop, Readouts.StatusPanel.Position.Y + Readouts.StatusPanel.Size.Y + gap);
        manoeuvreTop = Mathf.Max(manoeuvreTop, signalBottom);
        SetPlace(Manoeuvre, new Vector2(UiTheme.Px(UiTheme.MapCaptionLeft), manoeuvreTop));
        // Plan 321: the readout column sits right of the navball under the vertical-velocity readout, next to the burn-timer arc.
        // Plan 416: the target readout takes the top of the column; the suicide-burn readout (plan 386) moves down under it.
        var columnTop = new Vector2(
            Navball.Position.X + Navball.ScaledBallCentre.X + Navball.ScaledOuterRadius + UiTheme.Px(UiTheme.ReadoutOffset) * navScale,
            Navball.Position.Y + Navball.ScaledBallCentre.Y + Navball.ScaledOuterRadius * UiTheme.ReadoutHeightFraction + gap);
        if (TargetInfo is not null)
        {
            TargetInfo.Position = columnTop;
            if (TargetInfo.Visible)
                columnTop += new Vector2(0f, TargetInfo.Size.Y * navScale + gap);
        }
        if (Landing is not null)
        {
            Landing.Position = columnTop;
            if (Landing.Visible)
                columnTop += new Vector2(0f, Landing.Size.Y * navScale + gap);
        }
        if (Burn is not null)
            Burn.Position = columnTop;
    }

    /// <summary>Counts time for the parts that age on their own (the messages' hold and fade, the part windows' refresh).</summary>
    /// <param name="deltaSeconds">Frame time in seconds (the harness passes its fixed step).</param>
    public void Tick(double deltaSeconds)
    {
        _tickHealthClock += deltaSeconds;
        Messages?.Tick(deltaSeconds);
        // Plan 485: the flight shows no career bar (funds, science and reputation are the space centre's, the tracking station's and the editor's); it is never polled, so it stays hidden.
        Windows?.Tick(deltaSeconds);
        TickScienceDialog(deltaSeconds);
        TickCleanConfirm();
        ScanMap?.Tick(deltaSeconds);
        ScanSmallMap?.Tick(deltaSeconds);
        if (Transfer is { Visible: true })
            Transfer.Refresh(deltaSeconds);
        Manoeuvre?.Tick(deltaSeconds);
    }

    private double _scienceRefresh;
    private Control? _hudRoot;
    private ConfirmDialog? _cleanConfirm;

    /// <summary>Plan 1425: the open "Clean experiments?" question (the harness presses its buttons), or null.</summary>
    public ConfirmDialog? CleanConfirm => _cleanConfirm;

    /// <summary>Plan 1425: shows the lab's clean question while the session has one pending (it names every experiment that holds data); a Cancel leaves everything as it was.</summary>
    private void TickCleanConfirm()
    {
        if (_cleanConfirm is null)
        {
            if (_hudRoot is null || _session.PendingCleanConfirm is not { } request)
                return;
            _cleanConfirm = new ConfirmDialog(Txt.Get("#PERI_hud_clean_title"), request.Text, Txt.Get("#PERI_hud_clean"));
            _cleanConfirm.Confirmed += () =>
            {
                CloseCleanConfirm();
                _session.ConfirmCleanExperiments();
            };
            _cleanConfirm.Cancelled += () =>
            {
                CloseCleanConfirm();
                _session.CancelCleanExperiments();
            };
            _hudRoot.AddChild(_cleanConfirm);
        }
        else if (_session.PendingCleanConfirm is null)
            CloseCleanConfirm();
    }

    private void CloseCleanConfirm()
    {
        if (_cleanConfirm is null)
            return;
        _cleanConfirm.GetParent()?.RemoveChild(_cleanConfirm);
        _cleanConfirm.QueueFree();
        _cleanConfirm = null;
    }

    /// <summary>Plan 405: opens the dialog for the session's next waiting request, and keeps an open one current (a transmission ends, data is taken) twice a second.</summary>
    private void TickScienceDialog(double deltaSeconds)
    {
        if (Science is null)
            return;
        if (!Science.IsOpen)
        {
            if (_session.PendingScienceDialog is { } request)
                Science.Open(request);
            return;
        }
        _scienceRefresh += deltaSeconds;
        if (_scienceRefresh < 0.5 || Input.IsMouseButtonPressed(MouseButton.Left))
            return;
        _scienceRefresh = 0;
        if (!Science.Rebuild())
            Science.Dismiss();
    }

    private int _boardFrames, _hintFrames;
    private string _hintText = "";

    /// <summary>Plan 2125: shows the mods' on-screen messages (read a few times a second; the label is rewritten and placed only when the text changes).</summary>
    private void RefreshModHint()
    {
        if (ModHint is null)
            return;
        if (_hintFrames++ % 4 != 0)
            return;
        var text = string.Join("\n", _session.ExternalScreenMessages());
        if (text == _hintText)
            return;
        _hintText = text;
        ModHint.Text = text;
        ModHint.Visible = text.Length > 0;
        Place();
    }

    /// <summary>Plan 323: shows or hides the board prompt from the sim's rule (null from <c>WhyCannotBoard</c> means the key would board), a few times a second.</summary>
    private void RefreshBoardPrompt()
    {
        if (BoardPrompt is null)
            return;
        if (_session.PrimaryKind != Periapsis.Sim.World.VesselKind.Eva)
        {
            BoardPrompt.Visible = false;
            _boardFrames = 0;
            return;
        }
        if (_boardFrames++ % 6 != 0)
            return;
        var can = _session.WhyCannotBoard() is null;
        if (can)
            BoardPrompt.Text = BoardKeyName() + "  Board";
        if (can != BoardPrompt.Visible)
        {
            BoardPrompt.Visible = can;
            Place();
        }
    }

    /// <summary>Refreshes every instrument from one snapshot.</summary>
    /// <param name="snapshot">The HUD snapshot (the stage rows are in it).</param>
    /// <param name="stage">The session's current stage.</param>
    /// <param name="universalTime">UT.</param>
    /// <param name="warp">The warp rate in force.</param>
    /// <param name="resources">The resource summary, or null while the panel is closed (it is only needed to draw it).</param>
    /// <param name="refusedWarp">A warp rate the session just refused, or null.</param>
    public void Refresh(in FlightHudSnapshot snapshot, int stage, double universalTime, double warp, ResourceSummary? resources = null, double? refusedWarp = null)
    {
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        ApplyNavballPrefs();
        UpdateGBlackout(snapshot.CrewDimming);
        Navball?.Refresh(snapshot);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hudr.navball", ref lap);
        _crewMood = CrewMoodOverride ?? CrewPortraitRules.NextMood(_crewMood, _session.CrewGLoad, _session.CrewSpinRate);
        RefreshBoardPrompt();
        RefreshModHint(); // plan 2125
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hudr.crew-board", ref lap);
        Readouts?.Refresh(snapshot, stage, universalTime, warp);
        // Plan 2029: the mods' flight panels (the readouts mod's orbit box) show the same snapshot.
        ModFlightPanels.RefreshAll(snapshot);
        // Plan 1486: the date and warp marker's colour from the physics clock (held half a second before it improves; written only on a change).
        Readouts?.SetTickHealth(_tickHealth.Update(_tickHealthClock, TickHealthFilter.Raw(_session.PhysicsTicksStretched, _session.PhysicsTimeSlowed)),
            _session.PhysicsActualRate, _session.PhysicsTargetRate);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hudr.readouts", ref lap);
        Stack?.Refresh(snapshot.StageStack);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hudr.stack", ref lap);
        WarpBar?.Refresh(warp, refusedWarp);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hudr.warpbar", ref lap);
        BurnModel.Update(snapshot);
        Burn?.Refresh();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hudr.burn", ref lap);
        // Plan 321: the navball's burn-timer arc, the one burn indicator in flight.
        Navball?.SetBurnArc(BurnModel.TimerArcFraction, BurnModel.Bands);
        // Plan 386: the suicide burn, as a readout and as a tick on the same arc.
        Landing?.Refresh(snapshot);
        TargetInfo?.Refresh(snapshot);
        Navball?.SetLandingTick(HudText.SuicideBurnTickFraction(snapshot));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hudr.landing", ref lap);
        if (resources is not null && Resources is { Visible: true })
            Resources.Refresh(resources, universalTime);
        if (Crew is { Visible: true })
            Crew.Refresh();
        if (Vessels is { Visible: true })
            Vessels.Refresh();
        if (Overlays is { Visible: true })
            Overlays.Refresh();
        if (ContractTracker is { Visible: true })
            ContractTracker.Refresh();
        // Plan 364: the unread count on the rail's Messages button.
        Rail?.SetMessageBadge(_session.Messages.UnreadCount);
        RefreshSignal();
    }

    private int _signalFrames;

    /// <summary>
    /// Plan 429: the signal indicator and the controls it greys out, a few times a second. With no connection the stage stack is dimmed (an uncrewed vessel takes no staging then) and the
    /// indicator says why; with the network off nothing here shows or changes.
    /// </summary>
    private void RefreshSignal()
    {
        if (Signal is null || _signalFrames++ % 6 != 0)
            return;
        var state = _session.CommNetHud();
        if (Signal.Set(state))
            CallDeferred(nameof(Place));
        if (Stack is not null)
        {
            var dim = state.Enabled && state.Control != Periapsis.Sim.CommNet.ControlState.Full;
            var wanted = dim ? UiTheme.DimModulate : UiTheme.NoModulate;
            if (Stack.Modulate != wanted)
                Stack.Modulate = wanted;
        }
    }
}
