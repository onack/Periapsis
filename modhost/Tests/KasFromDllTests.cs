// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Reflection;
using Periapsis.Sim.Math;
using Periapsis.Sim.World;
using Periapsis.Data.Content;
using Periapsis.Data.Model;
using Periapsis.Sim.Presentation;
using UnityEngine;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>A test that needs the Kerbal Attachment System copy (<c>PERIAPSIS_MOD_CORPUS</c>, an install root holding <c>GameData/KAS/Plugins</c>); skipped without it.</summary>
public sealed class KasCorpusFactAttribute : FactAttribute
{
    public KasCorpusFactAttribute()
    {
        if (KasFromDllTests.ModRoot() is null)
            Skip = "no KAS copy; set PERIAPSIS_MOD_CORPUS to an install root with GameData/KAS/Plugins";
    }
}

/// <summary>
/// Plan 1751: Kerbal Attachment System (KAS 1.12, winches, struts and pipes) run from its own DLLs through the native layer. The first checks are the
/// load: every KAS part module class registers and the DLL's types load, and the load census of its references.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed partial class KasFromDllTests
{
    private readonly ITestOutputHelper _out;

    public KasFromDllTests(ITestOutputHelper output) => _out = output;

    internal static string? ModRoot()
    {
        var root = Environment.GetEnvironmentVariable("PERIAPSIS_MOD_CORPUS");
        return root is not null && Directory.Exists(Path.Combine(root, "GameData", "KAS", "Plugins")) ? root : null;
    }

    /// <summary>The part module classes of KAS that its parts name; each must register from the DLL.</summary>
    internal static readonly string[] PartModules =
    {
        "KASLinkWinch", "KASLinkTargetBase", "KASLinkSourceInteractive", "KASJointRigid", "KASJointCableBase", "KASJointTowBar",
        "KASJointTwoEndsSphere", "KASRendererPipe", "KASRendererTelescopicPipe", "KASLinkResourceConnector", "KASModuleDart",
    };

    [KasCorpusFact]
    public void Kas_dlls_load_and_register_every_part_module_class()
    {
        var gameData = Path.Combine(ModRoot()!, "GameData");
        var loader = NativeModLoader.Load(gameData, "KAS");
        _out.WriteLine($"KAS: {loader.Assemblies.Count} assemblies, {loader.Modules.Count} part module classes, {loader.Addons.Count} addons, {loader.Failures.Count} types failed to load");
        foreach (var f in loader.Failures.Take(40))
            _out.WriteLine($"  failure {f.Assembly} {f.Type}: {f.Reason}");
        foreach (var name in PartModules)
            Assert.True(loader.Modules.ContainsKey(name), "not registered from the DLL: " + name);
    }

    /// <summary>One part of each KAS part file that carries a KAS module (the names as the part configs name them).</summary>
    internal static readonly string[] KasParts =
    {
        "KAS_W1", "KAS_W2", "KAS_TJ1", "KAS_TJ2", "KAS_JS1", "KAS_TB60", "KAS_RTS1", "KAS_PortPylon", "KAS_PortPylonPwr", "KAS_Harpoon", "KAS_GrapplingHook",
    };

    [KasCorpusFact]
    public void Kas_parts_tick_on_the_pad_without_logged_exceptions()
    {
        var root = ModRoot()!;
        var gameData = Path.Combine(root, "GameData");
        var loader = NativeModLoader.Load(gameData, "KAS");
        var data = BootstrapData.Fresh(root, parallel: false);
        var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
        var logged = new List<string>();
        var exceptions = new List<string>();
        world.Runtime.LogSink = (kind, text) =>
        {
            var first = text.Split('\n')[0];
            _out.WriteLine($"  [{kind}] {first}");
            if (kind == Periapsis.ModHost.Native.Engine.LogKind.Exception)
                exceptions.Add(text); // Plan 1758: the zero-exception check counts the runtime's own exception entries (with their stacks)
            if (first.Contains("Exception", StringComparison.Ordinal) || first.Contains("rror", StringComparison.OrdinalIgnoreCase))
            {
                logged.Add(first);
                // The first frames name the place (the rest of the text is the message's stack).
                _out.WriteLine("    " + string.Join(" | ", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4)));
            }
        };
        world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
        // Plan 1758: the instant addons start first, as the host starts them (KASAPILauncher sets KASAPI's services, AttachNodesUtils and the rest).
        var once = new HashSet<Type>();
        loader.StartAddons(KSPAddon.Startup.Instantly, once);
        loader.StartAddons(KSPAddon.Startup.MainMenu, once);
        world.Tick(0.02);

        _out.WriteLine("catalogue: " + data.Parts.Value!.ByName.Count + " parts, KAS-named: " + string.Join(",", data.Parts.Value!.ByName.Keys.Where(k => k.Contains("KAS", StringComparison.OrdinalIgnoreCase)).Take(20))
            + "; mods: " + (ModSelection.Loaded?.ToString() ?? "every installed"));
        var hosts = new List<(string Part, NativePartHost Host)>();
        uint id = 300;
        foreach (var name in KasParts)
        {
            if (!data.Parts.Value!.ByName.TryGetValue(name, out var definition))
            {
                _out.WriteLine("part not in the catalogue: " + name);
                continue;
            }
            hosts.Add((name, NativePartHost.Create(world, definition, n => loader.Resolve(n, force: true), id++, new List<(string, double)>(), PartModule.StartState.PreLaunch)));
        }
        for (var i = 0; i < 50; i++)
            world.Tick(0.02);
        foreach (var (part, host) in hosts)
            _out.WriteLine($"{part}: {host.Modules.Count} DLL module(s): {string.Join(", ", host.Modules.Select(x => x.Module.GetType().Name))}");
        Assert.Equal(KasParts.Length, hosts.Count);
        Assert.All(hosts, h => Assert.NotEmpty(h.Host.Modules));
        _out.WriteLine($"logged runtime exceptions while the parts were set up: {exceptions.Count}; error lines: {logged.Count}");
        // Known gap (plan 1758): the telescopic pipe's InitModuleSettings and UpdateLinkLengthAndOrientation still throw; see the craft test below.
        Assert.All(exceptions, e => Assert.Contains("KASRendererTelescopicPipe", e));
    }

    /// <summary>
    /// Plan 1871: the docking-mode button (<c>ToggleVesselsDockModeEvent</c>, a <c>[KSPEvent]</c> on the base class <c>KASLinkSourceBase</c>) is in the
    /// events of the winch and the telescopic pipe. KSPDev's <c>SetupEvent</c> logged "Cannot find event" for it when the stand-in could not read the
    /// attribute (its <c>guiActiveUncommand</c> argument was missing from the stand-in <c>KSPEvent</c>).
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_and_telescopic_pipe_expose_the_docking_mode_event()
    {
        var root = ModRoot()!;
        var gameData = Path.Combine(root, "GameData");
        var loader = NativeModLoader.Load(gameData, "KAS");
        var data = BootstrapData.Fresh(root, parallel: false);
        var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
        world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
        var once = new HashSet<Type>();
        loader.StartAddons(KSPAddon.Startup.Instantly, once);
        loader.StartAddons(KSPAddon.Startup.MainMenu, once);
        world.Tick(0.02);
        foreach (var name in new[] { "KAS_W1", "KAS_TB60" })
        {
            var definition = data.Parts.Value!.ByName[name];
            var host = NativePartHost.Create(world, definition, n => loader.Resolve(n, force: true), 400, new List<(string, double)>(), PartModule.StartState.PreLaunch);
            world.Tick(0.02);
            var events = host.Modules.SelectMany(x => x.Module.Events.Select(e => e.name)).ToList();
            _out.WriteLine($"{name}: events {string.Join(", ", events)}");
            Assert.Contains("ToggleVesselsDockModeEvent", events);
        }
    }

    /// <summary>
    /// Plan 1758 step 1: the KAS parts as a player's craft on the pad, through the provider's own model hook and the flight session (the way the
    /// game sets them up, the hook the parts test above does not set). Zero runtime exceptions while the craft is built and stepped.
    /// </summary>
    [KasCorpusFact]
    public void Kas_craft_on_the_pad_raises_no_exceptions()
    {
        var root = ModRoot()!;
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(root, new[] { "KAS" })
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                exceptions.Add(t); // the whole entry, with its stack (the filter below reads the frames)
                _out.WriteLine("  exception: " + t.Split('\n')[0].Trim() + " @ " + string.Join(" < ", t.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("at ", StringComparison.Ordinal) && !l.Contains("Hierarchy.", StringComparison.Ordinal) && !l.Contains("Invoke", StringComparison.Ordinal)).Take(4)));
            },
        };
        ExternalModules.Provider = provider;
        try
        {
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1758-kas-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "kas.craft");
            var text = new System.Text.StringBuilder("ship = KAS Test\nversion = periapsis-test\ntype = VAB\n\n");
            var x = 0;
            foreach (var name in KasParts)
            {
                text.Append("PART\n{\n\tpart = " + name + "_" + (100 + x) + "\n\tpos = " + (x * 3) + ",0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n");
                x++;
            }
            File.WriteAllText(craft, text.ToString());
            _data ??= BootstrapData.Fresh(root, parallel: false);
            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
            for (var i = 0; i < 50; i++)
                session.Step(0.02);
            var pipe = exceptions.Count(e => e.Contains("KASRendererTelescopicPipe", StringComparison.Ordinal));
            _out.WriteLine($"KAS craft stepped 50 ticks on the pad; exceptions: {exceptions.Count}, of them in KASRendererTelescopicPipe: {pipe}");
            // Plan 2126: the telescopic pipe's set-up does not throw in a flight (its model comes through the provider's hook); only the bare host of the test above, with no model, does.
            Assert.Empty(exceptions);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1762: a KAS winch on one craft linked to a KAS port on a second craft standing about 4 m away on the ground, through the KAS API
    /// (<c>ILinkSource.LinkToTarget</c>, by reflection on the stand-in's own module objects). One session link appears; the winch's reel changes the rest
    /// length; the break removes the link. The second craft is added beside the controlled one (the session's own ground spawn replaces the primary).
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_links_to_a_port_on_a_second_craft_on_the_ground()
    {
        var root = ModRoot()!;
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(root, new[] { "KAS" })
        {
            Log = (k, t) =>
            {
                if (k != "Exception")
                    return;
                exceptions.Add(t);
                _out.WriteLine("  exception: " + t.Split('\n')[0].Trim());
            },
        };
        ExternalModules.Provider = provider;
        try
        {
            _data ??= BootstrapData.Fresh(root, parallel: false);
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1762-kas-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var winchCraft = Path.Combine(dir, "winch.craft");
            var portCraft = Path.Combine(dir, "port.craft");
            File.WriteAllText(winchCraft, CraftText("KAS Winch", ("probeCoreCube_100", "0,0,0"), ("KAS_W1_101", "0,-1,0")));
            File.WriteAllText(portCraft, CraftText("KAS Port", ("probeCoreCube_200", "0,0,0"), ("KAS_JS1_201", "0,-1,0")));

            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = winchCraft, Data = _data, SpawnOnPad = true }).Session!;
            for (var i = 0; i < 3; i++)
                session.Step(0.02);

            var pad = session.PadBodyFixedPosition;
            var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
            // Raised by the controlled craft's aft clearance, as the session raises its own pad craft: an uncontrolled craft that starts in the ground is landed as debris.
            var beside = (pad + east * 4.0).Normalized * (pad.Magnitude + session.AftClearance);
            Assert.True(AddCraftOnSurface(session, _data.Parts.Value!, portCraft, beside), "the second craft was not added on the ground");
            // Landed as the session lands its own pieces (HoldPieceOnSurface): an uncontrolled craft left on rails comes down through the air and is lost.
            session.World.SetLandedBodyFixed(1, beside);
            for (var i = 0; i < 10; i++)
                session.Step(0.02);
            Assert.Equal(2, session.World.Vessels.Count);

            var parts = provider.FlightPartsOfVessels();
            var winch = FindModule(parts, "KASLinkWinch");
            var port = FindModule(parts, "KASLinkTargetBase", "MdCable"); // the cable target of KAS.JS1 (the port that takes a winch's cable)
            Assert.NotNull(winch);
            Assert.NotNull(port);
            _out.WriteLine($"winch on {winch!.Value.Vessel}, port on {port!.Value.Vessel}; vessels {string.Join(",", session.World.Vessels.Select(v => v.Pid))}");
            Assert.NotEqual(winch.Value.Vessel, port.Value.Vessel);

            var source = Iface(winch.Value.Module, "ILinkSource");
            var target = Iface(port.Value.Module, "ILinkTarget");
            var actorType = source.Assembly.GetType("KASAPIv2.LinkActorType")!;
            var api = Enum.Parse(actorType, "API");
            var linkToTarget = source.GetMethod("LinkToTarget", new[] { actorType, target })!;
            var linked = (bool)linkToTarget.Invoke(winch.Value.Module, new[] { api, port.Value.Module })!;
            _out.WriteLine($"LinkToTarget returned {linked}; winch state {winch.Value.Module.GetType().GetProperty("isLinked")?.GetValue(winch.Value.Module)}");
            Assert.True(linked, "KAS refused the link");

            for (var i = 0; i < 5; i++)
                session.Step(0.02);
            Assert.Single(session.VesselLinks);
            var rest0 = session.VesselLinks[0].Tether.RestLength;
            _out.WriteLine($"session links: {session.VesselLinks.Count}, rest {rest0.ToString("F3", CultureInfo.InvariantCulture)} m, cable {Cable(winch.Value.Module).ToString("F3", CultureInfo.InvariantCulture)} m");

            var winchControl = Iface(winch.Value.Module, "IWinchControl");
            winchControl.GetMethod("ReleaseCable")!.Invoke(winch.Value.Module, null);
            for (var i = 0; i < 60; i++)
                session.Step(0.02);
            Assert.Single(session.VesselLinks);
            var rest1 = session.VesselLinks[0].Tether.RestLength;
            _out.WriteLine($"after reel-out: rest {rest1.ToString("F3", CultureInfo.InvariantCulture)} m, cable {Cable(winch.Value.Module).ToString("F3", CultureInfo.InvariantCulture)} m");
            Assert.True(rest1 > rest0 + 1.0, $"reel-out lengthens the rest: {rest0} to {rest1}");

            winchControl.GetMethod("StretchCable")!.Invoke(winch.Value.Module, null);
            for (var i = 0; i < 60; i++)
                session.Step(0.02);
            Assert.Single(session.VesselLinks);
            var rest2 = session.VesselLinks[0].Tether.RestLength;
            _out.WriteLine($"after reel-in: rest {rest2.ToString("F3", CultureInfo.InvariantCulture)} m, cable {Cable(winch.Value.Module).ToString("F3", CultureInfo.InvariantCulture)} m");
            Assert.True(rest2 < rest1 - 1.0, $"reel-in shortens the rest: {rest1} to {rest2}");

            source.GetMethod("BreakCurrentLink")!.Invoke(winch.Value.Module, new[] { api });
            for (var i = 0; i < 3; i++)
                session.Step(0.02);
            Assert.Empty(session.VesselLinks);
            // Reported, not asserted: the stand-in lacks FlightGlobals.getGeeForceAtPosition, which KAS calls when the link breaks (plan 1762 Outcome).
            _out.WriteLine($"logged runtime exceptions: {exceptions.Count}");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>Plan 2109: a flight with the KAS module provider started, the exceptions it logged collected, and a way to draw the GUI pass.</summary>
    private sealed class KasFlight : IDisposable
    {
        public NativeModuleProvider Provider = null!;
        public DemoFreePlaySession Session = null!;
        public readonly List<string> Exceptions = new();

        public void Dispose() => ExternalModules.Provider = null;

        public void Run(int steps, double dt = 0.02, bool gui = false)
        {
            for (var i = 0; i < steps; i++)
            {
                Session.Step(dt);
                if (gui)
                    Provider.GuiPass();
            }
        }
    }

    private KasFlight StartFlight(string root, string craftText, string name)
    {
        var flight = new KasFlight();
        flight.Provider = new NativeModuleProvider(root, new[] { "KAS" })
        {
            Log = (k, t) =>
            {
                if (k != "Exception")
                {
                    if (Environment.GetEnvironmentVariable("KAS_ALL_LOG") == "1")
                        _out.WriteLine($"  [{k}] " + t.Split('\n')[0]);
                    return;
                }
                flight.Exceptions.Add(t);
                _out.WriteLine("  exception: " + string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4)));
            },
        };
        ExternalModules.Provider = flight.Provider;
        _data ??= BootstrapData.Fresh(root, parallel: false);
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2109-kas-"+ Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, name + ".craft");
        File.WriteAllText(craft, craftText);
        flight.Session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        flight.Run(10);
        return flight;
    }

    private static Periapsis.ModHost.Native.Gui.GuiWindow? WinchWindow() =>
        Periapsis.ModHost.Native.Gui.GuiRecorder.LastFrame.FirstOrDefault(w => w.Owner.Contains("ControllerWinchRemote", StringComparison.Ordinal));

    private static Periapsis.ModHost.Native.Gui.GuiElement? WinchButton(string text) =>
        WinchWindow()?.Elements.FirstOrDefault(e => e.Text == text && e.Key.Length > 0);

    /// <summary>
    /// Plan 2109 (owner, 2026-11-30: "'Open winches GUI' in KAS does nothing"): the owner's craft, a W-50 winch with a Cubic-Family Medium Strut (<c>truss-micro-02</c>, a Near Future Construction part), in flight. The
    /// part menu's "Open winches GUI" opens KAS's remote control window and draws its winch row (the title's key name used a member the host lacked, and
    /// the window's layout scope and push-button calls too, so the window threw on every frame and nothing was drawn); a press on a button of the
    /// window reaches the winch; Close closes it.
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_menu_opens_the_remote_window_and_its_buttons_reach_the_winch()
    {
        using var flight = StartFlight(ModRoot()!, CraftText("KAS Winch Strut", ("probeCoreCube_100", "0,0,0"), ("KAS_W1_101", "0,-1,0"), ("truss-micro-02_102", "0,-1.5,0")), "winch-strut");
        Assert.True(_data!.Parts.Value!.ByName.ContainsKey("truss-micro-02"), "the strut is not in the part catalogue (a Near Future Construction part)");
        Assert.False(flight.Session.LastMissingParts.Any, "the craft lost a part: " + flight.Session.LastMissingParts.Notice);
        var winch = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkWinch");
        Assert.NotNull(winch);
        var module = winch!.Value.Module;
        Assert.Contains(module.Events, e => e.name == "OpenGuiEvent" && e.guiName == "Open winches GUI" && e.active);
        Assert.Null(WinchWindow());

        module.Events["OpenGuiEvent"].Invoke();
        flight.Run(3, gui: true);

        var window = WinchWindow();
        Assert.NotNull(window);
        _out.WriteLine($"window '{window!.Title}' with {window.Elements.Count} elements: {string.Join(", ", window.Elements.Where(e => e.Text.Length > 0).Select(e => e.Kind + " '" + e.Text + "'"))}");
        Assert.StartsWith("Winch Remote Control", window.Title);
        Assert.NotNull(WinchButton("Release"));
        Assert.NotNull(WinchButton("Close"));
        Assert.DoesNotContain(window.Elements, e => e.Text.Contains("No winches", StringComparison.Ordinal));
        Assert.Equal(0.0, Cable(module), 1);

        // "Release" in the window: the cable goes out to its full length (KAS reports the maximum).
        flight.Provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, WinchButton("Release")!.Key));
        flight.Run(3, gui: true);
        flight.Run(10);
        _out.WriteLine($"cable after the window's Release: {Cable(module).ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(Cable(module) > 40.0, "the window's Release did not reach the winch");

        flight.Provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, WinchButton("Close")!.Key));
        flight.Run(3, gui: true);
        Assert.Null(WinchWindow());
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>
    /// Plan 2109 (owner, 2026-11-30: "cable controls are also not doing anything"): the part menu's cable events on the owner's craft. A flight part
    /// started with its connector state machine never started (KSP sends the part "OnPartUnpack", which the host did not), so the first
    /// "Extend cable" or "Release cable" ran the machine's initial-entry path, threw, and left the connector half-switched; every event after it was
    /// dead. Each event now runs without an exception and changes the cable as KAS says.
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_menu_cable_events_run_without_exceptions_on_the_owners_craft()
    {
        using var flight = StartFlight(ModRoot()!, CraftText("KAS Winch Strut", ("probeCoreCube_100", "0,0,0"), ("KAS_W1_101", "0,-1,0"), ("truss-micro-02_102", "0,-1.5,0")), "winch-strut");
        var module = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;

        module.Events["ReleaseCableEvent"].Invoke();
        flight.Run(30);
        _out.WriteLine($"after Release cable: {Cable(module).ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(Cable(module) > 40.0, "Release cable did not pay the cable out");

        module.Events["InstantStretchEvent"].Invoke();
        flight.Run(30);
        _out.WriteLine($"after Instant stretch: {Cable(module).ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(Cable(module) < 1.0, "Instant stretch did not take the cable in");

        module.Events["ToggleExtendCableEvent"].Invoke();
        flight.Run(150);
        _out.WriteLine($"after Extend cable, 3 s: {Cable(module).ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(Cable(module) > 1.0, "Extend cable did not run the motor");

        module.Events["ToggleRetractCableEvent"].Invoke();
        flight.Run(300);
        _out.WriteLine($"after Retract cable, 6 s: {Cable(module).ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(Cable(module) < 1.0, "Retract cable did not run the motor back");

        module.Events["InstantLockConnectorEvent"].Invoke();
        flight.Run(20);
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>
    /// Plan 2109: the winch's part-menu events on a cable linked to a port on a second craft. "Release cable" pays the cable out and "Retract cable" (the
    /// motor) reels it back in, and the rest length of the session's link follows, as the API calls of plan 1762 do.
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_menu_events_reel_a_linked_craft_out_and_in()
    {
        var root = ModRoot()!;
        using var flight = StartFlight(root, CraftText("KAS Winch", ("probeCoreCube_100", "0,0,0"), ("KAS_W1_101", "0,-1,0"), ("batteryBank_102", "0,-2,0")), "winch");
        var session = flight.Session;
        var portCraft = Path.Combine(CorpusCopy.RunRoot, "periapsis-2109-kas-port-" + Guid.NewGuid().ToString("N") + ".craft");
        File.WriteAllText(portCraft, CraftText("KAS Port", ("probeCoreCube_200", "0,0,0"), ("KAS_JS1_201", "0,-1,0")));
        var pad = session.PadBodyFixedPosition;
        var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
        var beside = (pad + east * 4.0).Normalized * (pad.Magnitude + session.AftClearance);
        Assert.True(AddCraftOnSurface(session, _data!.Parts.Value!, portCraft, beside), "the second craft was not added on the ground");
        session.World.SetLandedBodyFixed(1, beside);
        flight.Run(10);
        Assert.Equal(2, session.World.Vessels.Count);

        var parts = flight.Provider.FlightPartsOfVessels();
        var winch = FindModule(parts, "KASLinkWinch")!.Value;
        var port = FindModule(parts, "KASLinkTargetBase", "MdCable")!.Value;
        var source = Iface(winch.Module, "ILinkSource");
        var target = Iface(port.Module, "ILinkTarget");
        var actorType = source.Assembly.GetType("KASAPIv2.LinkActorType")!;
        var linkToTarget = source.GetMethod("LinkToTarget", new[] { actorType, target })!;
        Assert.True((bool)linkToTarget.Invoke(winch.Module, new[] { Enum.Parse(actorType, "API"), port.Module })!, "KAS refused the link");
        flight.Run(5);
        Assert.Single(session.VesselLinks);
        var rest0 = session.VesselLinks[0].Tether.RestLength;

        winch.Module.Events["ReleaseCableEvent"].Invoke();
        flight.Run(60);
        var rest1 = session.VesselLinks[0].Tether.RestLength;
        _out.WriteLine($"rest {rest0.ToString("F3", CultureInfo.InvariantCulture)} m, after Release cable {rest1.ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(rest1 > rest0 + 1.0, $"Release cable lengthens the rest: {rest0} to {rest1}");

        var retract = winch.Module.Events["ToggleRetractCableEvent"];
        _out.WriteLine($"Retract cable active={retract.active}");
        retract.Invoke();
        flight.Run(300);
        var rest2 = session.VesselLinks[0].Tether.RestLength;
        _out.WriteLine($"after Retract cable (6 s): {rest2.ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(rest2 < rest1 - 5.0, $"Retract cable shortens the rest: {rest1} to {rest2}");

        // The winch motor runs on electric charge (the part drains it every step; with none the motor stops, as KAS says): the craft carries a battery.
        winch.Module.Events["ToggleExtendCableEvent"].Invoke();
        flight.Run(100);
        var rest3 = session.VesselLinks[0].Tether.RestLength;
        _out.WriteLine($"after Extend cable (2 s): {rest3.ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(rest3 > rest2 + 0.5, $"Extend cable lengthens the rest: {rest2} to {rest3}");
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>A craft file for the winch with a grappling hook on its bottom node: probe core, W-50 winch, hook, all attached through their nodes.</summary>
    private static string WinchWithHookCraft() =>
        "ship = KAS Winch Hook\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = probeCoreCube_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = KAS.W1_101\n\tlink = batteryBank_102\n\tattN = bottom,KAS.W1_101_0|0|0\n\tattN = top,batteryBank_102_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.W1_101\n\tpos = 0,-0.6,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = probeCoreCube_100\n\tlink = KAS.GrapplingHook_103\n\tattN = top,probeCoreCube_100_0|0|0\n\tattN = bottom,KAS.GrapplingHook_103_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.GrapplingHook_103\n\tpos = 0,-1.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = KAS.W1_101\n\tattN = top,KAS.W1_101_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = batteryBank_102\n\tpos = 0,0.3,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = probeCoreCube_100\n\tattN = bottom,probeCoreCube_100_0|0|0\n}\n\n";

    /// <summary>
    /// Plan 2118 (owner, 2026-11-30: "Release does absolutely nothing" with a grappling hook on the winch): a W-50 winch with a grappling hook on its bottom
    /// node. KAS couples the winch's connector to the hook (the hook is a link target of the winch's cable type on the winch's attach node); Release cable
    /// lets the hook hang on the cable under the winch.
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_with_a_hook_on_its_node_releases_the_hook_on_the_cable()
    {
        using var flight = StartFlight(ModRoot()!, WinchWithHookCraft(), "winch-hook");
        var session = flight.Session;
        Assert.False(session.LastMissingParts.Any, "the craft lost a part: " + session.LastMissingParts.Notice);
        var winch = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;
        var peer = Iface(winch, "ILinkPeer");
        _out.WriteLine($"at start: vessels {session.World.Vessels.Count}, links {session.VesselLinks.Count}, cable {Cable(winch).ToString("F3", CultureInfo.InvariantCulture)} m, link state {peer.GetProperty("linkState")!.GetValue(winch)}");
        // KAS found the hook on the winch's node when the craft loaded and linked the connector to it (docked); the hook is still part of the winch's vessel.
        Assert.Equal("Linked", peer.GetProperty("linkState")!.GetValue(winch)!.ToString());
        Assert.True(session.World.Vessels.Count == 1);
        Assert.Empty(session.VesselLinks);

        // Release cable: the connector leaves the winch, the hook (what hangs on it) comes off the winch's vessel and hangs on the cable.
        winch.Events["ReleaseCableEvent"].Invoke();
        flight.Run(100);
        _out.WriteLine($"after Release cable: vessels {session.World.Vessels.Count}, links {session.VesselLinks.Count}, cable {Cable(winch).ToString("F3", CultureInfo.InvariantCulture)} m");
        for (var i = 0; i < session.World.Vessels.Count; i++)
            _out.WriteLine($"  vessel {i} pid {session.World.Vessels[i].Pid} '{session.World.Vessels[i].Vessel.Name}': {string.Join(",", session.World.Vessels[i].AssemblyParts?.Select(p => p.PartInstanceId + "=" + p.PartName) ?? Array.Empty<string>())}");
        Assert.True(Cable(winch) > 40.0, "Release cable did not pay the cable out");
        Assert.Equal(2, session.World.Vessels.Count);
        Assert.Contains(session.World.Vessels[1].AssemblyParts!, p => p.PartName == "KAS_GrapplingHook");
        Assert.DoesNotContain(session.World.Vessels[0].AssemblyParts!, p => p.PartName == "KAS_GrapplingHook");
        var link = Assert.Single(session.VesselLinks);
        _out.WriteLine($"  link rest {link.Tether.RestLength.ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(link.Tether.RestLength > 40.0, "the session's rope follows the cable length");

        // Retract cable: the motor reels the hook in, the rope's rest length follows.
        winch.Events["ToggleRetractCableEvent"].Invoke();
        flight.Run(300);
        _out.WriteLine($"after Retract cable (6 s): cable {Cable(winch).ToString("F3", CultureInfo.InvariantCulture)} m, rest {session.VesselLinks[0].Tether.RestLength.ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(session.VesselLinks[0].Tether.RestLength < link.Tether.RestLength - 5.0, "Retract cable shortens the rope");
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>
    /// Plan 2118: the same Release as the owner pressed it, the button of the winch window (through the head's input path): with the hook on the winch's
    /// node the hook leaves the winch's vessel and hangs on the cable.
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_window_release_lets_a_coupled_hook_hang_on_the_cable()
    {
        using var flight = StartFlight(ModRoot()!, WinchWithHookCraft(), "winch-hook-window");
        var session = flight.Session;
        var winch = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;
        winch.Events["OpenGuiEvent"].Invoke();
        flight.Run(3, gui: true);
        Assert.NotNull(WinchButton("Release"));
        Assert.True(session.World.Vessels.Count == 1);

        flight.Provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, WinchButton("Release")!.Key));
        flight.Run(3, gui: true);
        flight.Run(10);
        _out.WriteLine($"after the window's Release: vessels {session.World.Vessels.Count}, links {session.VesselLinks.Count}, cable {Cable(winch).ToString("F3", CultureInfo.InvariantCulture)} m");
        Assert.True(Cable(winch) > 40.0, "the window's Release did not reach the winch");
        Assert.Equal(2, session.World.Vessels.Count);
        Assert.Single(session.VesselLinks);
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>
    /// Plan 2120 (owner, 2026-11-30: the hook was gone when the cable was extended, and cable stayed drawn at 0 m): the owner's craft. After Release the hook falls
    /// free (it is not held where it was); Retract lifts it on the cable and Extend lowers it, its distance from the winch following the cable; reeled in to nothing
    /// it is on the winch again (one vessel, no cable drawn); Extend lets it go again.
    /// </summary>
    [KasCorpusFact]
    public void Kas_hook_hangs_on_the_cable_rises_and_lowers_with_it_and_docks_at_zero()
    {
        using var flight = StartFlight(ModRoot()!, HighWinchCraft, "winch-hook-extend");
        var session = flight.Session;
        var winch = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;
        var parts = flight.Provider.FlightPartsOfVessels();
        var winchPart = parts.First(p => p.PartId.Contains("KAS.W1", StringComparison.Ordinal)).Part;
        var hookPart = parts.First(p => p.PartId.Contains("Grappling", StringComparison.Ordinal)).Part;
        // What KAS sees: the distance between the two stand-in parts (what it draws its cable between).
        // Plan 2122: the cable's two ends are KAS's own end points, the winch's cable node and the hook's link node.
        var hookPeer = hookPart.Modules.First(m => m.GetType().Name == "KASLinkTargetBase");
        UnityEngine.Transform NodeOf(object module) => (UnityEngine.Transform)Iface(module, "ILinkPeer").GetProperty("nodeTransform")!.GetValue(module)!;
        double Apart() => (NodeOf(winch).position - NodeOf(hookPeer).position).magnitude;
        // The hook's place from the winch in the editor's attached pose (the craft stands still, so the world's axes are the craft's).
        var dockedRelative = hookPart.transform.position - winchPart.transform.position;
        double OffDockedPose() => ((hookPart.transform.position - winchPart.transform.position) - dockedRelative).magnitude;
        bool Locked() => (bool)Iface(winch, "IWinchControl").GetProperty("isConnectorLocked")!.GetValue(winch)!;
        void Report(string tag) => _out.WriteLine($"{tag}: vessels {session.World.Vessels.Count}, links {session.VesselLinks.Count}, cable {Cable(winch).ToString("F3", CultureInfo.InvariantCulture)}, "
            + $"hook {Apart().ToString("F3", CultureInfo.InvariantCulture)} m from the winch, held {(session.World.Vessels.Count > 1 && session.World.Vessels[1].LandedBodyFixed is not null ? 1 : 0)}, "
            + $"drawn cable {DrawnCable(flight.Provider).ToString("F3", CultureInfo.InvariantCulture)}, locked {Locked()}");
        // The cable's ends are as far apart as the cable is long, to 0.05 m.
        void AssertHangs(double cable, string what) => Assert.True(Math.Abs(Apart() - cable) <= 0.05, $"{what}: the cable's ends are {Apart():F3} m apart on a cable of {cable:F3} m");
        int Vessels() => session.World.Vessels.Count;
        void RunUntilCable(string eventName, Func<double, bool> done, int maxTicks)
        {
            winch.Events[eventName].Invoke();
            for (var t = 0; t < maxTicks && !done(Cable(winch)); t += 5)
                flight.Run(5);
            winch.Events[eventName].Invoke(); // stop
            flight.Run(90); // settle
        }

        Report("start");
        var dockedDrawn = DrawnCable(flight.Provider);
        Assert.True(Locked());
        Assert.Equal(1, Vessels());

        // Release: the cable is paid out to 50 m and the hook falls to the ground below the winch (a part lying on the ground is held).
        winch.Events["ReleaseCableEvent"].Invoke();
        flight.Run(2);
        Assert.True(OffDockedPose() < 0.05, $"just after Release the hook is {OffDockedPose():F3} m from the editor's attached pose");
        flight.Run(148);
        Report("released");
        Assert.Equal(2, Vessels());
        var ground = Apart();
        Assert.True(ground > 1.5, $"the hook did not fall: {ground:F2} m from the winch");
        Assert.NotNull(session.World.Vessels[1].LandedBodyFixed);

        // Retract to 1.5 m: the rope lifts the hook off the ground; it hangs there below the winch.
        RunUntilCable("ToggleRetractCableEvent", c => c <= 1.5, 3000);
        Report("retracted to 1.5");
        Assert.True(Cable(winch) < ground - 0.5, $"the ground is {ground:F2} m down, the cable {Cable(winch):F2}");
        AssertHangs(Cable(winch), "retracted");
        Assert.Null(session.World.Vessels[1].LandedBodyFixed);

        // Extend to 2.3 m: the hook goes down with the cable (the ground is about 4 m below the winch).
        var before = Apart();
        RunUntilCable("ToggleExtendCableEvent", c => c >= 2.3, 3000);
        Report("extended to 2.3");
        Assert.True(Apart() > before + 0.4, $"the hook did not go lower: {before:F2} then {Apart():F2}");
        AssertHangs(Cable(winch), "extended");
        Assert.Equal(2, Vessels());

        // Retract to nothing: the hook is on the winch again, one vessel, no cable drawn, KAS's connector locked.
        RunUntilCable("ToggleRetractCableEvent", c => c <= 0.0, 3000);
        flight.Run(60);
        Report("retracted to 0");
        Assert.Equal(1, Vessels());
        Assert.True(OffDockedPose() < 0.05, $"at 0 m the hook is {OffDockedPose():F3} m from the editor's attached pose");
        Assert.Empty(session.VesselLinks);
        // The mesh under the winch's id includes the docked hook's own model (plan 2124: 0.150 m tall), so "no cable" is the same extent as at the start.
        Assert.True(Math.Abs(DrawnCable(flight.Provider) - dockedDrawn) < 0.02, $"cable drawn at 0 m: {DrawnCable(flight.Provider):F3} m, docked at the start {dockedDrawn:F3} m");
        Assert.Contains(session.World.Vessels[0].AssemblyParts!, p => p.PartName == "KAS_GrapplingHook");
        Assert.True(Locked());

        // And it can be let go again: it goes down with the cable, and rests on the ground where it did the first time.
        winch.Events["ToggleExtendCableEvent"].Invoke();
        flight.Run(60);
        Report("extending again, 2 s");
        Assert.Equal(2, Vessels());
        Assert.True(Apart() < Cable(winch) + 0.4, $"the hook is {Apart():F2} m down on a cable of {Cable(winch):F2} m");
        flight.Run(480);
        Report("extended to the ground");
        Assert.True(Math.Abs(Apart() - ground) < 0.05, $"the hook rests {Apart():F2} m below the winch, the first time {ground:F2} m");
        winch.Events["ToggleExtendCableEvent"].Invoke();
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>The winch of <see cref="HighWinchCraft"/> with nothing on its node.</summary>
    private static string BareWinchCraft()
    {
        var text = HighWinchCraft.Replace("\tlink = KAS.GrapplingHook_104\n", "").Replace("\tattN = bottom,KAS.GrapplingHook_104_0|0|0\n", "");
        return text[..text.LastIndexOf("PART\n{\n\tpart = KAS.GrapplingHook_104", StringComparison.Ordinal)];
    }

    /// <summary>
    /// Plan 2122 (owner, 2026-11-30: nothing comes out of a winch with nothing on it): KAS's own connector (the head in the winch) is a body of its own on the
    /// cable (<c>physicalConnectorObj</c>, a rigidbody joined to the winch by the distance joint), not a vessel. Release lets it go and Extend lowers it: it
    /// hangs from the winch's node on the cable's length (to the ground), rises on Retract and is in the winch again at 0 m.
    /// </summary>
    [KasCorpusFact]
    public void Kas_bare_winch_lets_its_connector_hang_on_the_cable_and_lowers_it()
    {
        using var flight = StartFlight(ModRoot()!, BareWinchCraft(), "winch-bare");
        var session = flight.Session;
        var winch = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;
        var winchPart = ((PartModule)winch).part;
        Assert.False(session.LastMissingParts.Any, "the craft lost a part: " + session.LastMissingParts.Notice);
        UnityEngine.Rigidbody? Connector() => winchPart.GetComponentsInChildren<UnityEngine.Joint>().Select(j => j.connectedBody).FirstOrDefault(b => b != null);
        double Down() => Connector() is { } rb ? (winchPart.transform.position - rb.transform.position).magnitude : -1.0;
        // Plan 2124: what KAS draws its cable between: the cable renderer's two end nodes (the body's origin is the head's centre, 0.15 m from where the cable meets it).
        double CableEnds() => (winchPart.GetComponentsInChildren<UnityEngine.Transform>().First(t => t.name == "$rendererRoot-mediumCableRenderer-pipeNodeSource").position
            - winchPart.GetComponentsInChildren<UnityEngine.Transform>().First(t => t.name == "$rendererRoot-mediumCableRenderer-pipeNodeTarget").position).magnitude;
        void Run(string eventName, Func<double, bool> done)
        {
            winch.Events[eventName].Invoke();
            for (var t = 0; t < 3000 && !done(Cable(winch)); t += 5)
                flight.Run(5);
            winch.Events[eventName].Invoke(); // stop
            flight.Run(90);
        }

        Assert.Null(Connector()); // locked in the winch: no body of its own yet
        // Plan 2124: the connector's head model (the "head" object of the winch's connector model; the cable renderer's target joint finds it by
        // "*CommonConnector*/head" and puts it on the connector body) hangs on the cable's end, and is back in the winch when the connector is docked.
        // (The cable renderer takes the model object for its target end out of the model, renames it "prefabConnector" and puts it on the cable's end
        // node; the head hides the model file's object and draws it from the render objects, where the mod put it.)
        var headObject = winchPart.GetComponentsInChildren<UnityEngine.Transform>().FirstOrDefault(t => t.name == "prefabConnector");
        Assert.True(headObject != null, "the cable renderer made no head model for the cable's end (its end-joint config was not read from the part config)");
        var dockedHead = winchPart.transform.InverseTransformPoint(headObject.position);
        double HeadFromDocked() => (winchPart.transform.InverseTransformPoint(headObject.position) - dockedHead).magnitude;
        double HeadFromBody() => Connector() is { } rb ? (headObject.position - rb.transform.position).magnitude : -1.0;
        winch.Events["ReleaseCableEvent"].Invoke();
        flight.Run(150);
        _out.WriteLine($"released: cable {Cable(winch):F3}, connector {(Connector() is null ? "none" : Down().ToString("F3", CultureInfo.InvariantCulture))} m from the winch; head {HeadFromBody():F3} m from the body, {HeadFromDocked():F3} m from its docked place");
        Assert.NotNull(Connector());
        var ground = Down();
        Assert.True(ground > 1.5, $"the connector did not fall: {ground:F2} m");
        Assert.True(HeadFromBody() < 0.05, $"the head model is {HeadFromBody():F2} m from the connector body, which hangs {ground:F2} m below the winch");
        // Plan 2124 (owner: a large grey box beside the connector): KAS's interaction collider is a 1 m primitive cube on the part-trigger layer, which
        // no camera draws. What a bare connector draws is the thin cable (KAS's pipe, about 35 mm across), the cable's joint spheres and the head model,
        // each in the size of the file's mesh: the head's mesh as the model file holds it is the size to match (10 %).
        double[] Extents(IEnumerable<UnityEngine.Vector3> vs) { var l = vs.ToList(); return new[] { (double)(l.Max(v => v.x) - l.Min(v => v.x)), l.Max(v => v.y) - l.Min(v => v.y), l.Max(v => v.z) - l.Min(v => v.z) }.OrderBy(e => e).ToArray(); }
        var modelHead = Extents(headObject.GetComponent<UnityEngine.MeshFilter>().sharedMesh.vertices);
        _out.WriteLine($"connector head model in the file: {modelHead[0]:F3} x {modelHead[1]:F3} x {modelHead[2]:F3} m");
        var drawnHead = false;
        foreach (var o in flight.Provider.RenderObjects().Where(o => !o.IsLine))
        {
            var n = o.Vertices.Length / 3;
            var extents = Extents(Enumerable.Range(0, n).Select(i => new UnityEngine.Vector3(o.Vertices[3 * i], o.Vertices[3 * i + 1], o.Vertices[3 * i + 2])));
            _out.WriteLine($"drawn mod mesh: {n} vertices, extent {extents[0]:F3} x {extents[1]:F3} x {extents[2]:F3} m");
            Assert.True(extents[1] < 0.2, $"a mod mesh {extents[0]:F2} x {extents[1]:F2} x {extents[2]:F2} m is drawn beside the connector (a collider, not KAS's cable)");
            if (n == headObject.GetComponent<UnityEngine.MeshFilter>().sharedMesh.vertices.Length)
            {
                drawnHead = true;
                for (var k = 0; k < 3; k++)
                    Assert.True(Math.Abs(extents[k] - modelHead[k]) <= 0.1 * modelHead[k] + 1e-4, $"the drawn head is {extents[0]:F3} x {extents[1]:F3} x {extents[2]:F3} m, the model's {modelHead[0]:F3} x {modelHead[1]:F3} x {modelHead[2]:F3} m");
            }
        }
        Assert.True(drawnHead, "the connector's head model is not among the drawn mod meshes");

        Run("ToggleRetractCableEvent", c => c <= 1.5);
        _out.WriteLine($"retracted: cable {Cable(winch):F3}, connector {Down():F3}");
        Assert.True(Math.Abs(CableEnds() - Cable(winch)) < 0.1, $"retracted: the cable's ends are {CableEnds():F2} m apart on a cable of {Cable(winch):F2} m (connector {Down():F2} m from the winch)");

        Run("ToggleExtendCableEvent", c => c >= 2.3);
        _out.WriteLine($"extended: cable {Cable(winch):F3}, connector {Down():F3}");
        Assert.True(Math.Abs(CableEnds() - Cable(winch)) < 0.1, $"extended: the cable's ends are {CableEnds():F2} m apart on a cable of {Cable(winch):F2} m (connector {Down():F2} m from the winch)");
        Assert.True(HeadFromBody() < 0.05, $"extended: the head model is {HeadFromBody():F2} m from the connector body");
        // Reeled in to nothing the connector locks in the winch and its head is where it was.
        Run("ToggleRetractCableEvent", c => c <= 0.001);
        flight.Run(150);
        _out.WriteLine($"docked: cable {Cable(winch):F3}, connector body {(Connector() is null ? "none" : Down().ToString("F3", CultureInfo.InvariantCulture))}; head {HeadFromDocked():F3} m from its docked place");
        Assert.True(HeadFromDocked() < 0.05, $"docked: the head model is {HeadFromDocked():F2} m from its place in the winch");
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>The owner's craft of 2026-11-30 (read from their flight save): a pod, a strut on it, a second strut surface-attached to the first, the winch on that and the hook on the winch's node, the winch a couple of metres above the ground.</summary>
    private const string OwnerCraft =
        "ship = KAS Owner\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = truss-micro-01_101\n\tattN = top,truss-micro-01_101_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = truss-micro-01_101\n\tpos = 0,1.1698,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = mk1pod.v2_100\n\tlink = truss-micro-01_102\n\tattN = bottom01,mk1pod.v2_100_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = truss-micro-01_102\n\tpos = -0.0807,1.828,0.6123\n\trot = 0,0.7947,0.6070,0\n\tistg = 0\n\tlink = truss-micro-01_101\n\tlink = KAS.W1_103\n\tsrfN = srfAttach,truss-micro-01_101_0|0|0\n\tattN = top01,KAS.W1_103_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.W1_103\n\tpos = -0.0807,2.0126,1.2894\n\trot = 0,-0.99115,0.13273,0\n\tistg = 0\n\tlink = truss-micro-01_102\n\tlink = KAS.GrapplingHook_104\n\tattN = back,truss-micro-01_102_0|0|0\n\tattN = bottom,KAS.GrapplingHook_104_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.GrapplingHook_104\n\tpos = -0.0807,1.6842,1.3789\n\trot = 0,0.99115,-0.13273,0\n\tistg = 0\n\tlink = KAS.W1_103\n\tattN = top,KAS.W1_103_0|0|0\n}\n\n";

    /// <summary>Plan 2125: the owner's craft without the hook: a pod and a winch with nothing on its node (the connector is its own).</summary>
    private static string PodWinchCraft()
    {
        var text = OwnerCraft.Replace("\tlink = KAS.GrapplingHook_104\n", "").Replace("\tattN = bottom,KAS.GrapplingHook_104_0|0|0\n", "");
        return text[..text.LastIndexOf("PART\n{\n\tpart = KAS.GrapplingHook_104", StringComparison.Ordinal)];
    }

    private const string HighWinchCraft =
        "ship = KAS Winch High\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = probeCoreCube_100\n\tpos = 0,2.2,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = fuelTank_long_101\n\tlink = batteryBank_105\n\tattN = bottom,fuelTank_long_101_0|0|0\n\tattN = top,batteryBank_105_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = batteryBank_105\n\tpos = 0,2.5,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = probeCoreCube_100\n\tattN = bottom,probeCoreCube_100_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = fuelTank_long_101\n\tpos = 0,0.6,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = probeCoreCube_100\n\tlink = fuelTank_long_102\n\tlink = KAS.W1_103\n\tattN = top,probeCoreCube_100_0|0|0\n\tattN = bottom,fuelTank_long_102_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = fuelTank_long_102\n\tpos = 0,-1.3,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = fuelTank_long_101\n\tattN = top,fuelTank_long_101_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.W1_103\n\tpos = 0,1.0,-2.2\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = fuelTank_long_101\n\tlink = KAS.GrapplingHook_104\n\tsrfN = srfAttach,fuelTank_long_101_0|0|0\n\tattN = bottom,KAS.GrapplingHook_104_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.GrapplingHook_104\n\tpos = 0,0.66,-2.2\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = KAS.W1_103\n\tattN = top,KAS.W1_103_0|0|0\n}\n\n";

    /// <summary>Plan 2120: the owner's craft through the winch window's own buttons (retract, extend, the hold toggles, Stretch): the hook is its own vessel after each press.</summary>
    [KasCorpusFact]
    public void Kas_hook_window_buttons_keep_the_hook_a_vessel_of_its_own()
    {
        using var flight = StartFlight(ModRoot()!, OwnerCraft, "winch-hook-win2");
        var session = flight.Session;
        var winch = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkWinch")!.Value.Module;
        winch.Events["OpenGuiEvent"].Invoke();
        flight.Run(3, gui: true);
        _out.WriteLine("elements: " + string.Join(", ", WinchWindow()!.Elements.Select(e => e.Kind + " '" + e.Text + "' key " + e.Key)));
        flight.Provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, WinchButton("Release")!.Key));
        flight.Run(3, gui: true);
        flight.Run(30);
        _out.WriteLine($"released: vessels {session.World.Vessels.Count} cable {Cable(winch):F2}");
        _out.WriteLine("elements: " + string.Join(", ", WinchWindow()!.Elements.Select(e => e.Kind + " '" + e.Text + "' key " + e.Key)));
        foreach (var label in new[] { "<<", "<<", ">", ">>", ">>", "Stretch", ">" })
        {
            var b = WinchWindow()!.Elements.FirstOrDefault(e => e.Text == label && e.Key.Length > 0);
            if (b is null) { _out.WriteLine(label + ": no button"); continue; }
            flight.Provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, b.Key));
            flight.Run(3, gui: true);
            flight.Run(100);
            _out.WriteLine($"after {label}: vessels {session.World.Vessels.Count} cable {Cable(winch):F2} links {session.VesselLinks.Count} drawn {DrawnCable(flight.Provider):F3} parts {string.Join("/", session.World.Vessels.Select(v => v.AssemblyParts?.Count))}");
            Assert.True(session.World.Vessels.Count == 2, "the hook stays its own vessel through every button");
            Assert.Contains(session.World.Vessels[1].AssemblyParts!, p => p.PartName == "KAS_GrapplingHook");
        }
        Assert.Empty(flight.Exceptions);
    }

    /// <summary>The longest extent of any render mesh under the winch part along its axis (metres): the cable as it is drawn.</summary>
    private static double DrawnCable(NativeModuleProvider provider)
    {
        var longest = 0.0;
        foreach (var o in provider.RenderObjects())
        {
            if (o.IsLine || !o.PartId.Contains("KAS.W1", StringComparison.Ordinal)) continue;
            double lo = double.MaxValue, hi = double.MinValue;
            for (var i = 1; i < o.Vertices.Length; i += 3) { lo = Math.Min(lo, o.Vertices[i]); hi = Math.Max(hi, o.Vertices[i]); }
            longest = Math.Max(longest, hi - lo);
        }
        return longest;
    }

    /// <summary>Plan 1762: a craft file of parts placed one beside another (no attachments), as the other KAS craft tests write them.</summary>
    private static string CraftText(string ship, params (string Part, string Pos)[] parts)
    {
        var text = new System.Text.StringBuilder("ship = " + ship + "\nversion = periapsis-test\ntype = VAB\n\n");
        foreach (var (part, pos) in parts)
            text.Append("PART\n{\n\tpart = " + part + "\n\tpos = " + pos + "\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n");
        return text.ToString();
    }

    /// <summary>Plan 1762: adds a craft on the ground at a surface point of the pad body, beside the controlled craft (the session's own loader, by reflection).</summary>
    private static bool AddCraftOnSurface(DemoFreePlaySession session, Periapsis.Data.Parts.PartCatalogue catalogue, string path, Vec3 surface)
    {
        var load = typeof(DemoFreePlaySession).GetMethod("TryAddCraftFromFile", BindingFlags.NonPublic | BindingFlags.Static)!;
        var body = session.World.Bodies.First(b => b.Id == session.PadBodyId);
        object?[] args = { session.World, body, surface, true, 0.0, path, catalogue, session.ResourceDensitiesKgPerUnit, null, 0.0, null, session.Localization, null, null };
        return (bool)load.Invoke(null, args)!;
    }

    /// <summary>Plan 1762: the first module of the class <paramref name="moduleClass"/> on a flight part, with the part's vessel key.</summary>
    private static (string Vessel, PartModule Module)? FindModule(IEnumerable<(string Vessel, string PartId, Part Part)> parts, string moduleClass, string? linkType = null)
    {
        foreach (var (vessel, _, part) in parts)
            foreach (var module in part.Modules)
                if (module.GetType().Name == moduleClass && (linkType is null || (string?)Iface(module, "ILinkPeer").GetProperty("cfgLinkType")!.GetValue(module) == linkType))
                    return (vessel, module);
        return null;
    }

    /// <summary>Plan 1762: the interface of a KAS module by its name (the module's own implementation, by reflection).</summary>
    private static Type Iface(object module, string name) =>
        module.GetType().GetInterfaces().First(i => i.Name == name);

    /// <summary>Plan 1762: the winch's current cable length, by the interface property (metres).</summary>
    private static double Cable(PartModule winch) =>
        (float)Iface(winch, "IWinchControl").GetProperty("currentCableLength")!.GetValue(winch)!;

    private static BootstrapData? _data;

    /// <summary>Plan 2123 (owner, 2026-11-30): the craft the owner stands beside: a pod with a telescopic joint and a tow bar below it.</summary>
    private const string EvaCraft =
        "ship = KAS Eva\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = KAS.TJ1_101\n\tattN = bottom,KAS.TJ1_101_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.TJ1_101\n\tpos = 0,-0.9,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = mk1pod.v2_100\n\tlink = KAS.TB60_102\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom,KAS.TB60_102_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KAS.TB60_102\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = KAS.TJ1_101\n\tattN = top,KAS.TJ1_101_0|0|0\n}\n\n";

    /// <summary>Plan 2123: the person's pointer over a part, as the head sends it: the camera a few metres from the person looking at the part's centre, the pointer at the middle of the picture.</summary>
    private static void PointAt(NativeModuleProvider provider, UnityEngine.Transform target, int buttons = 0)
    {
        var kerbal = provider.FlightPartsOfVessels().First(p => p.Part.name == "kerbalEVA").Part.transform.position;
        var colliders = target.GetComponentsInChildren<Collider>(true);
        var at = colliders.Length > 0 ? colliders[0].bounds.center : target.position;
        var from = kerbal + new UnityEngine.Vector3(0f, 1.5f, 0f);
        var forward = (at - from).normalized;
        static (double, double, double) Sim(UnityEngine.Vector3 v) => (v.x, v.z, v.y);
        provider.Input(new ExternalKeyState(Array.Empty<string>(), 960, 540, buttons));
        provider.SetCamera(new ExternalCameraState(Sim(from - kerbal), Sim(forward), Sim(UnityEngine.Vector3.up), 60, 1920, 1080));
    }

    /// <summary>
    /// Plan 2123: a person on EVA beside a craft (a pod, a telescopic joint and a tow bar) and a second craft 1.9 m away with a strut port. The person is the
    /// controlled vessel; the craft are at the vessel indices the returned values name.
    /// </summary>
    private KasFlight StartEvaBesidePort(out int craft, out string joint, out string target, out int port)
    {
        var flight = StartFlight(ModRoot()!, EvaCraft, "eva-tj");
        var session = flight.Session;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2123-kas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var portCraft = Path.Combine(dir, "port.craft");
        File.WriteAllText(portCraft, CraftText("KAS Port", ("probeCoreCube_200", "0,0,0"), ("KAS_JS1_201", "0,-1,0")));
        var pad = session.PadBodyFixedPosition;
        var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
        var beside = (pad + east * 1.9).Normalized * (pad.Magnitude + session.AftClearance);
        Assert.True(AddCraftOnSurface(session, _data!.Parts.Value!, portCraft, beside), "the second craft was not added on the ground");
        session.World.SetLandedBodyFixed(1, beside);
        flight.Run(10);
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        flight.Run(20);
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
        var tjCraft = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft && session.World.Vessels[i].AssemblyParts!.Any(p => p.PartName == "KAS_TJ1"));
        craft = tjCraft;
        port = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft && i != tjCraft);
        joint = session.World.Vessels[craft].AssemblyParts!.First(p => p.PartName == "KAS_TJ1").PartInstanceId;
        target = session.World.Vessels[port].AssemblyParts!.First(p => p.PartName == "KAS_JS1").PartInstanceId;
        return flight;
    }

    /// <summary>The label of each button the part's window offers, with a mark where one is off.</summary>
    private static List<string> WindowButtons(DemoFreePlaySession session, int vessel, string part) =>
        PartWindowModel.Build(session, session.GetPartInfo(vessel, part)!.Value).Actions.Select(a => a.Label + (a.Enabled ? "" : " (off: " + a.DisabledReason + ")")).ToList();

    /// <summary>
    /// Plan 2123 (owner, 2026-11-30: a telescopic joint's window did not open on EVA): the part window of a telescopic joint, a tow bar and a pod beside a person
    /// on EVA. The joint and the bar offer KAS's buttons (Extend to max, Retract to min, the link mode, "Attach to a vessel"); each of these events is marked for a
    /// person outside only (<c>externalToEVAOnly</c>), which the old filter read as "never shown", so the window had no button at all. The pod's own window is
    /// unchanged.
    /// </summary>
    [KasCorpusFact]
    public void Kas_part_window_on_eva_offers_the_attach_buttons()
    {
        using var flight = StartEvaBesidePort(out var craft, out var joint, out _, out _);
        var session = flight.Session;
        var buttons = WindowButtons(session, craft, joint);
        _out.WriteLine("joint window: " + string.Join(" | ", buttons));
        Assert.Contains("Attach to a vessel", buttons);
        Assert.Contains("Extend to max", buttons);
        Assert.Contains("Retract to min", buttons);
        Assert.Contains(buttons, b => b.StartsWith("Link mode:", StringComparison.Ordinal));
        var bar = session.World.Vessels[craft].AssemblyParts!.First(p => p.PartName == "KAS_TB60").PartInstanceId;
        Assert.Contains("Attach to a vessel", WindowButtons(session, craft, bar));
        var pod = session.World.Vessels[craft].AssemblyParts!.First(p => p.PartName == "mk1pod_v2").PartInstanceId;
        // Plan 2167 (owner decision): Board is keys-only, so the pod's window has no Board row.
        Assert.DoesNotContain("Attach to a vessel", WindowButtons(session, craft, pod));
    }

    /// <summary>
    /// Plan 2123: the owner's winch craft with a person outside: the winch's window lists its events as for a person (the cable's, the link mode, "Open winches GUI"),
    /// the pod's window is its own. (The connector's grab on EVA is the person's own module, <c>KASLinkTargetKerbal</c>: plan 2125, <c>KasFromDllTests.ConnectorCarry.cs</c>.)
    /// </summary>
    [KasCorpusFact]
    public void Kas_winch_window_on_eva_offers_its_events()
    {
        using var flight = StartFlight(ModRoot()!, OwnerCraft, "winch-eva");
        var session = flight.Session;
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        flight.Run(20);
        var craft = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft);
        var winch = session.World.Vessels[craft].AssemblyParts!.First(p => p.PartName == "KAS_W1").PartInstanceId;
        var buttons = WindowButtons(session, craft, winch);
        _out.WriteLine("winch window on EVA: " + string.Join(" | ", buttons));
        Assert.Contains(buttons, b => b.StartsWith("Open winches GUI", StringComparison.Ordinal)); // listed; off ("too far away") when the person is beyond the event's 2 m
        Assert.Contains(buttons, b => b.Contains("Release", StringComparison.OrdinalIgnoreCase) || b.Contains("cable", StringComparison.OrdinalIgnoreCase));
        var hook = session.World.Vessels[craft].AssemblyParts!.First(p => p.PartName == "KAS_GrapplingHook").PartInstanceId;
        _out.WriteLine("hook window on EVA: " + string.Join(" | ", WindowButtons(session, craft, hook)));
    }

    /// <summary>Starts KAS's linking from the window's button on the joint, points the person's camera and pointer at the target part and clicks it.</summary>
    private void AttachByClick(KasFlight flight, int craft, string joint, string target, int port, bool docked)
    {
        var session = flight.Session;
        if (docked)
        {
            var mode = PartWindowModel.Build(session, session.GetPartInfo(craft, joint)!.Value).Actions.First(a => a.Label.StartsWith("Link mode:", StringComparison.Ordinal));
            Assert.Null(session.ExecuteAction(craft, joint, mode.Id));
            flight.Run(2);
            Assert.Contains(WindowButtons(session, craft, joint), b => b == "Link mode: DOCKED");
        }
        var start = PartWindowModel.Build(session, session.GetPartInfo(craft, joint)!.Value).Actions.First(a => a.Label == "Attach to a vessel");
        Assert.True(start.Enabled, start.DisabledReason);
        // Plan 2125: a person with KAS holds a claim for the connector's key (no pointer); the linking mode is the claim with the pointer.
        Assert.False(flight.Provider.InputClaim()?.PointerRunning ?? false);
        Assert.Null(session.ExecuteAction(craft, joint, start.Id));
        flight.Run(3);
        var claim = flight.Provider.InputClaim();
        Assert.NotNull(claim);
        Assert.True(claim!.PointerRunning);
        var targetPart = flight.Provider.FlightPartsOfVessels().First(p => p.PartId == target).Part;
        Part? hovered = null;
        for (var i = 0; i < 3; i++)
        {
            System.Threading.Thread.Sleep(60);
            PointAt(flight.Provider, targetPart.transform);
            _out.WriteLine($"  hover {(Mouse.HoveredPart == null ? "null" : Mouse.HoveredPart.name)}");
            hovered = Mouse.HoveredPart; // the head's order: its input and camera first (the hover is worked out there), then the step in which the mod reads it
            flight.Run(1);
        }
        Assert.Equal(targetPart, hovered);
        var source = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkSourceInteractive")!.Value.Module;
        var good = (bool)source.GetType().GetField("_targetCandidateIsGood", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(source)!;
        Assert.True(good, "KAS did not accept the target part");
        PointAt(flight.Provider, targetPart.transform, 1);
        flight.Run(3);
        PointAt(flight.Provider, targetPart.transform, 0);
        flight.Run(30);
        Assert.False(flight.Provider.InputClaim()?.PointerRunning ?? false);
    }

    /// <summary>
    /// Plan 2123 (owner, 2026-11-30): "Attach to a vessel" on a telescopic joint, started from the window, then a click on the other craft's strut port (the
    /// head's camera and pointer reach KAS while it waits for the click, for a person with no KIS). Undocked: two craft stay two vessels, joined by the bar
    /// (one rigid vessel link between the two parts). It fails without the fix at its first assertion (no such button).
    /// </summary>
    [KasCorpusFact]
    public void Kas_eva_attach_to_a_vessel_by_click_joins_two_craft_undocked()
    {
        using var flight = StartEvaBesidePort(out var craft, out var joint, out var target, out var port);
        var session = flight.Session;
        AttachByClick(flight, craft, joint, target, port, docked: false);
        Assert.Equal(3, session.World.Vessels.Count);
        Assert.Single(session.VesselLinks);
        Assert.Equal(Periapsis.Sim.Physics.TetherKind.Rigid, session.VesselLinks[0].Tether.Kind);
        _out.WriteLine("undocked: vessels " + session.World.Vessels.Count + ", links " + session.VesselLinks.Count);
        Assert.DoesNotContain(flight.Exceptions, e => e.Contains("MissingMethod", StringComparison.Ordinal) || e.Contains("MissingField", StringComparison.Ordinal) || e.Contains("entering state", StringComparison.Ordinal));
    }

    /// <summary>
    /// Owner bug (KIS/KAS: after a place most keys, WASD among them, did nothing): KAS's linking mode holds one input lock and the head's keys stand aside for it
    /// until the mode ends. The mode ends with Escape, which KAS reads in an active part's update; a part that was not active (a source restored in its linking state
    /// by a load) never read it and the lock stood for ever. Escape must end the mode, also when the part is not active.
    /// </summary>
    [KasCorpusFact]
    public void Kas_eva_linking_ends_with_escape_even_when_the_source_part_is_not_active()
    {
        using var flight = StartEvaBesidePort(out var craft, out var joint, out _, out _);
        var session = flight.Session;
        var start = PartWindowModel.Build(session, session.GetPartInfo(craft, joint)!.Value).Actions.First(a => a.Label == "Attach to a vessel");
        Assert.Null(session.ExecuteAction(craft, joint, start.Id));
        flight.Run(3);
        Assert.True(flight.Provider.InputClaim()?.PointerRunning ?? false);
        // The part goes quiet (what a load, or a vessel the host rebuilt, leaves): the claim asked each frame wakes it again.
        var source = FindModule(flight.Provider.FlightPartsOfVessels(), "KASLinkSourceInteractive")!.Value;
        var sourcePart = source.Module.part;
        sourcePart.State = PartStates.IDLE;
        for (var i = 0; i < 4; i++)
        {
            flight.Provider.InputClaim();
            flight.Run(1);
        }
        Assert.Equal(PartStates.ACTIVE, sourcePart.State);
        var keyName = UnityEngine.Input.KeyToNeutral(UnityEngine.KeyCode.Escape)!;
        for (var i = 0; i < 3; i++)
        {
            flight.Provider.Input(new ExternalKeyState(new[] { keyName }, 960, 540, 0));
            flight.Provider.InputClaim();
            flight.Run(1);
        }
        for (var i = 0; i < 6; i++)
        {
            flight.Provider.Input(new ExternalKeyState(Array.Empty<string>(), 960, 540, 0));
            flight.Provider.InputClaim();
            flight.Run(1);
        }
        Assert.False(flight.Provider.InputClaim()?.PointerRunning ?? false, "Escape did not end KAS's linking mode");
    }

    /// <summary>
    /// Owner bug, the last resort: a linking lock that no mod ends (the saved state resumed a mode the module does not run) must not hold the player's keys for ever.
    /// Escape released while the lock stands for a few frames drops it; the claim's pointer flag goes with it. Before the fix the claim stayed up for ever.
    /// </summary>
    [KasCorpusFact]
    public void Kas_eva_a_linking_lock_no_mod_ends_is_dropped_by_escape()
    {
        using var flight = StartEvaBesidePort(out _, out _, out _, out _);
        InputLockManager.SetControlLock(ControlTypes.ALL, NativeModuleProvider.LinkingLock);
        try
        {
            flight.Run(2);
            Assert.True(flight.Provider.InputClaim()?.PointerRunning ?? false);
            var keyName = UnityEngine.Input.KeyToNeutral(UnityEngine.KeyCode.Escape)!;
            // Without Escape the lock stands (the mode is the player's to end).
            for (var i = 0; i < 12; i++)
            {
                flight.Provider.Input(new ExternalKeyState(Array.Empty<string>(), 960, 540, 0));
                flight.Provider.InputClaim();
            }
            Assert.True(flight.Provider.InputClaim()?.PointerRunning ?? false);
            flight.Provider.Input(new ExternalKeyState(new[] { keyName }, 960, 540, 0));
            flight.Provider.InputClaim();
            for (var i = 0; i < 8; i++)
            {
                flight.Provider.Input(new ExternalKeyState(Array.Empty<string>(), 960, 540, 0));
                flight.Provider.InputClaim();
            }
            Assert.False(flight.Provider.InputClaim()?.PointerRunning ?? false, "the stale linking lock still holds the keys after Escape");
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(NativeModuleProvider.LinkingLock));
        }
        finally
        {
            InputLockManager.RemoveControlLock(NativeModuleProvider.LinkingLock);
        }
    }

    /// <summary>Plan 2123: the same click in KAS's docked mode: the two craft become one vessel (five parts: the pod, the joint, the bar and the other craft's two), and no link is left.</summary>
    [KasCorpusFact]
    public void Kas_eva_attach_to_a_vessel_by_click_merges_two_craft_docked()
    {
        using var flight = StartEvaBesidePort(out var craft, out var joint, out var target, out var port);
        var session = flight.Session;
        AttachByClick(flight, craft, joint, target, port, docked: true);
        _out.WriteLine("docked: vessels " + session.World.Vessels.Count + ": " + string.Join(", ", session.World.Vessels.Select(v => v.Kind + ":" + v.AssemblyParts?.Count)) + ", links " + session.VesselLinks.Count);
        Assert.Equal(2, session.World.Vessels.Count);
        Assert.Contains(session.World.Vessels, v => v.Kind == VesselKind.Craft && v.AssemblyParts!.Count == 5);
        Assert.Empty(session.VesselLinks);
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
    }

    [KasCorpusFact]
    public void Kas_census_of_its_references()
    {
        var gameData = Path.Combine(ModRoot()!, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        foreach (var r in rows.Where(r => r.Dll.StartsWith("KAS", StringComparison.OrdinalIgnoreCase)))
            _out.WriteLine($"census {r.Dll}: {r.TypesDefined - r.TypesFailed}/{r.TypesDefined} types, {r.Methods - r.MethodsFailed}/{r.Methods} methods, standin refs missing {r.StandInMissing}/{r.StandInRefs}, error {r.Error ?? "none"}");
        foreach (var m in missing.Take(120))
            _out.WriteLine($"missing {m.Member} ({string.Join(",", m.Dlls)})");
    }
}
