// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;
using Periapsis.Testing;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1612 acceptance (corpus): the stand-in world mirrors the sim (clock, warp, positions, latitude and longitude, the bodies and their orbits), the
/// flight-scene addons run, a DLL module's own events and actions reach the part window and action groups (the port's duplicates hidden), and a
/// nearby vessel that the player does not control runs its DLL modules too, saved and unloaded.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class NativeFlightWorldTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;
    private int _exceptions;

    public NativeFlightWorldTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private NativeModuleProvider Provider()
    {
        var p = CorpusCopy.Provider(new[] { "DMagicOrbitalScience" });
        p.Log = (k, t) =>
        {
            if (k != "Exception")
                return;
            _exceptions++;
            _out.WriteLine("  [exception] " + t.Split('\n')[0]);
        };
        return p;
    }

    private (DemoFreePlaySession Session, string PartId) Fly(string part, NativeModuleProvider? provider)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1612-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "dm.craft");
        File.WriteAllText(craft, "ship = DM Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + part + "_200\n\tattN = top," + part + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + part + "_200\n\tpos = 0,0.84,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n");
        var data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Run(s, 0.2);
        return (s, s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == part).PartInstanceId);
    }

    private static void Run(DemoFreePlaySession s, double seconds, double warp = 1.0)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02, warp);
    }

    [ModFact("DMagicOrbitalScience")]
    public void The_stand_in_world_mirrors_clock_warp_place_bodies_and_runs_the_flight_addons()
    {
        var provider = Provider();
        var (s, id) = Fly("dmmagBoom", provider);
        Run(s, 1.0, warp: 1.0);
        var world = provider.World!;
        var v = world.Vessel;
        _out.WriteLine($"UT sim {s.UniversalTime:F3} stand-in {Planetarium.GetUniversalTime():F3}; lat {v.latitude:F5} lon {v.longitude:F5}; alt {v.altitude:F1}");
        Assert.Equal(s.UniversalTime, Planetarium.GetUniversalTime(), 6);
        Assert.Equal(DemoFreePlaySession.StockPadLatitudeDegrees, v.latitude, 1);
        Assert.True(System.Math.Abs(v.latitude) > 1e-6 || System.Math.Abs(v.longitude) > 1e-6, "latitude and longitude are measured, not 0");
        Assert.Equal(1f, TimeWarp.CurrentRate);
        s.Step(0.02, 4.0);
        Assert.Equal(4f, TimeWarp.CurrentRate);

        // Bodies: the star is the root, the home body orbits it, positions agree with the orbit's own solution.
        var sun = Planetarium.fetch.Sun;
        Assert.NotNull(sun);
        var home = v.mainBody;
        Assert.Same(sun, home.orbit.referenceBody);
        Assert.Contains(home, sun.orbitingBodies);
        Assert.True(home.Radius > 0 && home.gravParameter > 0);
        var solved = home.orbit.getPositionAtUT(Planetarium.GetUniversalTime());
        var gap = (solved - home.position).magnitude;
        _out.WriteLine($"home body: orbit solution vs mirrored position {gap:F0} m of a {home.orbit.semiMajorAxis:F0} m orbit; period {home.orbit.period:F0} s");
        Assert.True(gap < home.orbit.semiMajorAxis * 1e-3, "the orbit solution lands on the mirrored body");
        // The active vessel is the floating origin; its altitude from the body's centre agrees with the mirrored altitude.
        Assert.True(System.Math.Abs(home.GetAltitude(v.GetWorldPos3D()) - v.altitude) < 50.0, $"altitude from positions {home.GetAltitude(v.GetWorldPos3D()):F1} vs {v.altitude:F1}");

        // Parts are posed in the vessel frame.
        // Plan 1976: the craft is the pod and the boom (the pod is a part too); the boom is the part under test.
        var part = Assert.Single(v.parts, p => p.partName == "dmmagBoom");
        var pose = s.World.Vessels[0].AssemblyParts!.First(p => p.PartInstanceId == id).LocalPose.Position;
        _out.WriteLine($"boom pose {pose.X:F3},{pose.Y:F3},{pose.Z:F3} -> stand-in {part.transform.localPosition.x:F3},{part.transform.localPosition.y:F3},{part.transform.localPosition.z:F3}");
        Assert.Equal(pose.Magnitude, part.transform.localPosition.magnitude, 3);

        // The flight-scene addon runs and reads the part's saved snapshot.
        _out.WriteLine("flight addons: " + string.Join(", ", provider.FlightAddons.Select(a => a.GetType().Name)));
        Assert.Contains(provider.FlightAddons, a => a.GetType().Name == "DMSeismicHandler");
        Assert.NotEmpty(part.protoPartSnapshot.modules);
        Assert.Equal(0, _exceptions);
    }

    [ModFact("DMagicOrbitalScience")]
    public void Dll_events_and_actions_replace_the_ports_duplicates_in_the_part_window_and_action_groups()
    {
        // Plan 1976: the port has no magnetometer since plan 1728, so without a provider the boom offers no toggle at all (the port's toggle it once
        // compared against is gone); with the DLL, its own toggle is the only one.
        var (n, nId) = Fly("dmmagBoom", null);
        var native = n.GetAvailableActions(0, nId);
        Assert.DoesNotContain(native, a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);

        var provider = Provider();
        var (s, id) = Fly("dmmagBoom", provider);
        var window = s.GetAvailableActions(0, id);
        foreach (var a in window)
            _out.WriteLine($"  window {a.ActionId} '{a.Label}' {a.Enabled}");
        Assert.DoesNotContain(window, a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);
        Assert.Contains(window, a => a.ActionId == DemoFreePlaySession.ActionScienceRunPrefix + "0");
        var toggle = Assert.Single(window, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionExternalPrefix, StringComparison.Ordinal));
        _out.WriteLine($"DLL event '{toggle.Label}'");

        // Pressing the DLL's own button deploys the boom: the module counts itself deployed (its IsDeployed field).
        string Deployed() => provider.World!.Vessel.parts[0].Modules.Select(m => m.GetType().GetField("IsDeployed")?.GetValue(m)).First(x => x is not null)!.ToString()!;
        Assert.Equal("False", Deployed());
        Assert.Null(s.ExecuteAction(0, id, toggle.ActionId));
        Run(s, 4);
        _out.WriteLine($"after the press: deployed {Deployed()}");
        Assert.Equal("True", Deployed());

        // Action groups: the port's toggle is not in the list; the DLL's toggle, assigned to Custom01, runs from the group.
        var groups = s.PartActionGroups(0, id);
        foreach (var g in groups)
            _out.WriteLine($"  catalogue {g.Action.Key} {g.Action.Kind}");
        var external = provider.World!.Vessel.parts[0].Modules.SelectMany(m => m.Actions).Select(a => a.name).ToList();
        _out.WriteLine("DLL actions: " + string.Join(", ", external));
        var toggleAction = external.First(a => a.Contains("toggle", StringComparison.OrdinalIgnoreCase) || a.Contains("Deploy", StringComparison.Ordinal) && !a.StartsWith("DeployAction", StringComparison.Ordinal));
        var moduleName = provider.World!.Vessel.parts[0].Modules.First(m => m.Actions[toggleAction] is not null).moduleName;
        var key = new ActionKey(moduleName, 0, toggleAction);
        s.World.SetActionAssignments(0, new Dictionary<string, ActionAssignments> { [id] = ActionAssignments.From(new[] { new KeyValuePair<ActionKey, ActionGroupFlags>(key, ActionGroupFlags.Custom01) }) });
        var entries = s.ActionGroupEntries(0, ActionGroupFlags.Custom01);
        Assert.Contains(entries, e => e.Action.Kind == PartActionKind.External && e.Action.Key == key);
        Assert.DoesNotContain(s.ActionGroupEntries(0, ActionGroupFlags.Custom01), e => e.Action.Kind == PartActionKind.AnimationToggle);
        var result = s.TriggerActionGroup(ActionGroupFlags.Custom01);
        Run(s, 4);
        _out.WriteLine($"group ran {result.Ran}, message '{result.Message}'; deployed {Deployed()}");
        Assert.Equal(1, result.Ran);
        Assert.Equal("False", Deployed());
        Assert.Equal(0, _exceptions);
    }

    [ModFact("DMagicOrbitalScience")]
    public void A_nearby_vessel_not_controlled_runs_its_dll_modules_is_saved_and_unloads()
    {
        var provider = Provider();
        var (s, id) = Fly("dmmagBoom", provider);
        Run(s, 1.0); // Plan 1976: settle as the magnetometer test does (its clip and the DLL's start need a second of ticks)
        Assert.Null(s.RunExperiment(0, id, 0));
        // Plan 1976: the DLL files its result after its clip (experimentWaitForAnimation); wait for the result on the sim's ticks, bounded at 20 s.
        for (var t = 0.0; t < 20.0 && s.ScienceStateOf(0, id).Module(0).Data is null; t += 0.5)
            Run(s, 0.5);
        var got = s.ScienceStateOf(0, id).Module(0).Data!;
        Assert.NotNull(got);

        // A second craft 100 m away on the ground: a copy of the first with the boom's saved state (it holds the result).
        var first = s.World.Vessels[0];
        var body = s.World.Bodies.First(b => b.Id == first.Vessel.DominantBodyId);
        Assert.True(s.TryVesselInertialPosition(0, out var inertial));
        s.World.BodyPositions.TryGetValue(body.Id, out var centre);
        var bodyFixed = BodyFixedFrame.FromInertial(inertial - centre, body.RotationAngleAt(s.World.UniversalTime));
        var east = Periapsis.Sim.Math.Vec3.Cross(new Periapsis.Sim.Math.Vec3(0, 0, 1), bodyFixed).Normalized;
        s.World.AddVessel(first with { Pid = "second-1612", LandedBodyFixed = bodyFixed + east * 100.0, ScienceStates = null });
        var other = s.World.Vessels.Count - 1;
        Run(s, 0.5);
        Assert.Equal(1, s.ExternalPartCountOf(other));
        Assert.Equal(2, FlightGlobals.Vessels.Count);
        var held = s.ScienceStateOf(other, id).Module(0).Data;
        _out.WriteLine($"second vessel: {s.ExternalPartCountOf(other)} DLL part(s), result {held?.SubjectId ?? "none"}; stand-in vessels {FlightGlobals.Vessels.Count}");
        Assert.Equal(got.SubjectId, held?.SubjectId);
        Assert.True(s.IsExternalExperiment(other, id, 0));
        var unfocused = s.GetAvailableActions(other, id);
        foreach (var a in unfocused)
            _out.WriteLine($"  not controlled: {a.ActionId} '{a.Label}' {a.Enabled}");

        // Save and load: the second vessel's DLL node comes back with its result.
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var back = loaded.Vessels.First(x => x.Pid == "second-1612").ExternalModuleStates![id];
        Assert.Contains(got.SubjectId, back);

        // Out of range (10 km): its modules unload, its saved state stays.
        s.World.SetLandedBodyFixed(other, bodyFixed + east * 10_000.0);
        Run(s, 0.2);
        Assert.Equal(0, s.ExternalPartCountOf(other));
        Assert.Single(FlightGlobals.VesselsLoaded);
        Assert.Single(FlightGlobals.VesselsUnloaded); // plan 1614: it stays in the world as an unloaded vessel
        Assert.Contains(got.SubjectId, s.World.Vessels[other].ExternalModuleStates![id]);
        Assert.Equal(0, _exceptions);
    }

    /// <summary>A second craft (copy of the controlled one) <paramref name="metres"/> east of it on the ground; returns its index.</summary>
    private static (int Index, Periapsis.Sim.Math.Vec3 Here, Periapsis.Sim.Math.Vec3 East) AddCopy(DemoFreePlaySession s, string pid, double metres)
    {
        var first = s.World.Vessels[0];
        var body = s.World.Bodies.First(b => b.Id == first.Vessel.DominantBodyId);
        Assert.True(s.TryVesselInertialPosition(0, out var inertial));
        s.World.BodyPositions.TryGetValue(body.Id, out var centre);
        var bodyFixed = BodyFixedFrame.FromInertial(inertial - centre, body.RotationAngleAt(s.World.UniversalTime));
        var east = Periapsis.Sim.Math.Vec3.Cross(new Periapsis.Sim.Math.Vec3(0, 0, 1), bodyFixed).Normalized;
        s.World.AddVessel(first with { Pid = pid, LandedBodyFixed = bodyFixed + east * metres, ScienceStates = null, ExternalModuleStates = null });
        return (s.World.Vessels.Count - 1, bodyFixed, east);
    }

    private static int IndexOfPid(DemoFreePlaySession s, string pid) => s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == pid).i;

    /// <summary>
    /// Plan 1614 item 5: switching control to a nearby craft and back keeps each craft's DLL module state (the boom deployed on the first stays deployed,
    /// the second's stays stowed), and each stand-in vessel stays the same object.
    /// </summary>
    [ModFact("DMagicOrbitalScience")]
    public void A_vessel_switch_keeps_each_stand_in_vessels_dll_state()
    {
        var provider = Provider();
        var (s, id) = Fly("dmmagBoom", provider);
        var firstPid = s.World.Vessels[0].Pid;
        _out.WriteLine($"first vessel pid '{firstPid}'");
        Assert.False(string.IsNullOrEmpty(firstPid));
        var toggle = s.GetAvailableActions(0, id).First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionExternalPrefix, StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, id, toggle.ActionId));
        Run(s, 4);
        AddCopy(s, "switch-1614", 100.0);
        Run(s, 0.5);
        string State(string pid) => s.World.Vessels[IndexOfPid(s, pid)].ExternalModuleStates is { } m && m.TryGetValue(id, out var t) ? t : "";
        bool Open(string pid) => State(pid).Contains("IsDeployed = True", StringComparison.Ordinal);
        Assert.True(Open(firstPid!));
        Assert.False(Open("switch-1614"));
        var standIns = FlightGlobals.Vessels.ToList();
        Assert.Equal(2, standIns.Count);

        Assert.Null(s.SwitchControlTo(IndexOfPid(s, "switch-1614")));
        Run(s, 1);
        _out.WriteLine($"after switch: primary '{s.World.Vessels[0].Pid}', DLL parts {s.ExternalPartCount}, stand-ins {FlightGlobals.Vessels.Count}, active '{FlightGlobals.ActiveVessel?.vesselName}'");
        Assert.Equal(2, s.ExternalPartCount);
        Assert.True(Open(firstPid!), "the first craft's boom stays deployed while the other is controlled");
        Assert.False(Open("switch-1614"));
        Assert.Equal(standIns.Count, FlightGlobals.Vessels.Count);
        Assert.All(FlightGlobals.Vessels, v => Assert.Contains(v, standIns));

        Assert.Null(s.SwitchControlTo(IndexOfPid(s, firstPid!)));
        Run(s, 1);
        Assert.True(Open(firstPid!), "and after switching back");
        Assert.False(Open("switch-1614"));
        Assert.All(FlightGlobals.Vessels, v => Assert.Contains(v, standIns));
        Assert.Equal(0, _exceptions);
    }

    /// <summary>
    /// Plan 1614 item 5: a craft beyond the load range shows as an unloaded stand-in vessel (<c>loaded</c> false) whose part snapshots hold its DLL modules
    /// (what DMagic's seismic handler reads; its own hammer and pod need renderer stand-ins not built yet), and it goes back to a loaded one when it comes into range.
    /// </summary>
    [ModFact("DMagicOrbitalScience")]
    public void A_craft_beyond_the_load_range_is_an_unloaded_vessel_with_its_dll_module_snapshots()
    {
        var provider = Provider();
        var (s, _) = Fly("dmmagBoom", provider);
        var (other, here, east) = AddCopy(s, "far-1614", 10_000.0);
        Run(s, 1.5);
        var unloaded = FlightGlobals.VesselsUnloaded;
        foreach (var v in FlightGlobals.Vessels)
            _out.WriteLine($"  stand-in '{v.vesselName}' loaded {v.loaded} lat {v.latitude:F4} lon {v.longitude:F4} snapshots {v.protoVessel.protoPartSnapshots.Count}: "
                + string.Join(", ", v.protoVessel.protoPartSnapshots.SelectMany(p => p.modules.Select(m => p.partName + "/" + m.moduleName))));
        var far = Assert.Single(unloaded);
        Assert.Contains(far.protoVessel.protoPartSnapshots, p => p.modules.Any(m => m.moduleName == "DMModuleScienceAnimate"));
        Assert.Same(FlightGlobals.ActiveVessel.mainBody, far.mainBody);
        // What the mod's flight addon holds about the vessels (its own fields, read by reflection over the mod's type).
        foreach (var addon in provider.FlightAddons)
            foreach (var f in addon.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
                if (f.GetValue(f.IsStatic ? null : addon) is System.Collections.ICollection c)
                    _out.WriteLine($"  {addon.GetType().Name}.{f.Name}: {c.Count}");

        // Into range: the unloaded stand-in goes, a loaded one with the part comes.
        s.World.SetLandedBodyFixed(other, here + east * 100.0);
        Run(s, 0.5);
        _out.WriteLine($"in range: DLL parts of the far craft {s.ExternalPartCountOf(other)}; unloaded stand-ins {FlightGlobals.VesselsUnloaded.Count}");
        Assert.Empty(FlightGlobals.VesselsUnloaded);
        Assert.Equal(1, s.ExternalPartCountOf(other));
        Assert.Equal(0, _exceptions);
    }
}
