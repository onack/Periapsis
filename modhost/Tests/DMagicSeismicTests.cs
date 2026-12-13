// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1615 item 2: DMagic's seismic hammer and seismic pod run from DMagic.dll on the stand-in model objects (renderer, material, light:
/// <c>modhost/Stubs/UnityEngine.CoreModule/Rendering.cs</c>) and the stand-in ground ray cast. Each part stands alone on the pad as its own craft (the
/// hammer's thumper reaches the ground only from low down; DMagic pairs a hammer only with a pod on another vessel). The hammer's result alone, and with
/// an armed pod 100 m away, is compared with our native port on the same layout.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class DMagicSeismicTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;
    private int _exceptions;

    public DMagicSeismicTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private NativeModuleProvider Provider()
    {
        var p = CorpusCopy.Provider(new[] { "DMagicOrbitalScience" });
        p.Log = (k, t) =>
        {
            if (k == "Exception")
            {
                _exceptions++;
                if (_exceptions < 8)
                    _out.WriteLine("  [exception] " + string.Join(" / ", t.Split('\n').Take(4)));
            }
            else if (t.Contains("[screen]", StringComparison.Ordinal) || t.Contains("[ground]", StringComparison.Ordinal))
                _out.WriteLine("  " + t.Split('\n')[0]);
        };
        return p;
    }

    /// <summary>One part alone as a craft on the pad; the session and the part's id.</summary>
    private static (DemoFreePlaySession Session, string Id) Fly(NativeModuleProvider? provider, string part, double settleSeconds = 2)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1615-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "c.craft");
        // A crewed pod (the port's experiments need crew aboard) stands on the pad, upright (the stand-in's up is the pose frame's +Y). The hammer hangs under
        // the pod at identity, its thumper's casing pointing along the pad's up. Plan 2005: this is the pre-1988 pose. Plan 1988 turned the part onto the
        // pod's side to reach a ray that could not reach the ground; that ray was the plan 1700 ground-frame bug (the ground plane was not turned with the
        // craft), not a fixture fault. Plan 1616: the part was the root with the pod on top of it; that craft tips over on the pad within seconds.
        File.WriteAllText(craft, "ship = Seismic Test\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = mk1pod.v2_200\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + part + "_100\n}\n\n"
            + "PART\n{\n\tpart = " + part + "_100\n\tpos = 0,0,-0.7\n\trot = 0,0,0,1\n\tsrfN = srfAttach,mk1pod.v2_200\n}\n");
        var data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        Run(s, settleSeconds);
        return (s, s.World.Vessels[0].AssemblyParts!.First(a => a.PartName == part).PartInstanceId);
    }

    /// <summary>Adds a lone pod as a second landed craft <paramref name="metres"/> east of vessel 0; its index and part id.</summary>
    private static (int Index, string Id) AddPod(DemoFreePlaySession s, double metres)
    {
        // The pod's vessel record comes from a session without the layer (one stand-in world per provider), then the provider is set back.
        var provider = ExternalModules.Provider;
        var (podSession, podId) = Fly(null, "dmSeismicPod");
        ExternalModules.Provider = provider;
        var pod = podSession.World.Vessels[0];
        var first = s.World.Vessels[0];
        var body = s.World.Bodies.First(b => b.Id == first.Vessel.DominantBodyId);
        Assert.True(s.TryVesselInertialPosition(0, out var inertial));
        s.World.BodyPositions.TryGetValue(body.Id, out var centre);
        var bodyFixed = BodyFixedFrame.FromInertial(inertial - centre, body.RotationAngleAt(s.World.UniversalTime));
        var east = Periapsis.Sim.Math.Vec3.Cross(new Periapsis.Sim.Math.Vec3(0, 0, 1), bodyFixed).Normalized;
        s.World.AddVessel(pod with { Pid = "pod-1615", LandedBodyFixed = bodyFixed + east * metres, ScienceStates = null, ExternalModuleStates = null });
        return (s.World.Vessels.Count - 1, podId);
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static string ToggleOf(DemoFreePlaySession s, int vessel, string id) =>
        s.GetAvailableActions(vessel, id).First(a => a.ActionId.EndsWith(":e:toggleEvent", StringComparison.Ordinal)).ActionId;

    /// <summary>The full value of the hammer's experiment on the pad (the port's base value times its situation multiplier), so a score is amount / this.</summary>
    private const double HammerFullValue = 20.0 * 3.0;

    /// <summary>The score DMagic's own handler gives the hammer now (its "Experiment Value" readout, a percentage), 0 to 1.</summary>
    private static double DllScore(DemoFreePlaySession s, int vessel, string id)
    {
        var text = s.ExternalReadouts(vessel, id).First(r => r.Label == "Experiment Value").Value;
        return double.Parse(new string(text.Where(char.IsDigit).ToArray()), System.Globalization.CultureInfo.InvariantCulture) / 100.0;
    }

    /// <summary>What DMagic's seismic handler holds (reflection over the mod's own members): each hammer's and pod's arming, score and pairing.</summary>
    private void DumpHandler()
    {
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DMagic.DMSeismicHandler")).FirstOrDefault(t => t is not null);
        var instance = type?.GetProperty("Instance")?.GetValue(null) ?? type?.GetField("Instance")?.GetValue(null);
        if (instance is null)
            return;
        foreach (var f in type!.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
            if (f.GetValue(instance) is System.Collections.IDictionary d)
                foreach (System.Collections.DictionaryEntry e in d)
                {
                    var v = e.Value!;
                    _out.WriteLine($"  handler.{f.Name}[{e.Key}]: " + string.Join(", ", v.GetType().GetProperties().Select(p => { try { return p.Name + "=" + p.GetValue(v); } catch { return p.Name + "=?"; } })));
                }
    }

    /// <summary>Arms the DLL's hammer (its own toggle) and lets the handler score it; then tries a thump and reports whether the ray reached the ground.</summary>
    private (double Score, Periapsis.Sim.Science.ScienceData Data) ArmAndScore(DemoFreePlaySession s, string id)
    {
        Assert.Null(s.ExecuteAction(0, id, ToggleOf(s, 0, id)));
        Run(s, 8);
        var score = DllScore(s, 0, id);
        DumpHandler();
        _out.WriteLine("  run: " + (s.RunExperiment(0, id, 0) ?? "started"));
        Run(s, 12);
        var data = s.ScienceStateOf(0, id).Module(0).Data;
        _out.WriteLine("  thump result: " + (data is null ? "none (the ray did not reach our ground)" : data.SubjectId + " " + data.Amount));
        // Plan 1616: the thump reaches our ground and files the result (it did not in plan 1615).
        Assert.NotNull(data);
        return (score, data!);
    }

    /// <summary>
    /// Plan 1976: the port's seismic hammer is gone (plan 1728), so the reference values are the ones the port gave when plan 1615 and 1616 measured it
    /// against this DLL: a score of 0.400 alone (files 24 of the 60 full value) and 0.578 with an armed pod 100 m away (files 34.65).
    /// </summary>
    private const double HammerScoreAlone = 0.400, HammerScoreWithPod = 0.578;

    [ModFact("DMagicOrbitalScience")]
    public void The_seismic_hammer_alone_loads_arms_and_scores_from_its_dll()
    {
        var provider = Provider();
        var (s, id) = Fly(provider, "dmSeismicHammer");
        Assert.Equal(1, s.ExternalPartCount);
        var (score, data) = ArmAndScore(s, id);
        _out.WriteLine($"hammer alone: DLL handler score {score:F3}, filed {data.SubjectId} {data.Amount}");
        Assert.Equal(HammerScoreAlone, score, 0.005);
        Assert.Equal(HammerScoreAlone * HammerFullValue, data.Amount, HammerScoreAlone * HammerFullValue * 0.01);
        Assert.StartsWith("dmseismicHammer@KerbinSrfLanded", data.SubjectId, StringComparison.Ordinal);
        Assert.Equal(0, _exceptions);
    }

    [ModFact("DMagicOrbitalScience")]
    public void An_armed_pod_100_m_away_pairs_with_the_hammer_from_their_dll()
    {
        const double metres = 100;
        var provider = Provider();
        // The pod is there when the flight starts (DMagic's handler finds the seismometers of loaded vessels at the start of the scene; a pod
        // reaching the scene later is one decoupled from the rover, which this test does not model).
        var (s, id) = Fly(provider, "dmSeismicHammer", settleSeconds: 0);
        var (pod, podId) = AddPod(s, metres);
        Run(s, 3);
        Assert.Equal(1, s.ExternalPartCountOf(pod));
        // The pod's toggle is not offered from another vessel (its event's unfocused range); it is armed as its own event would, by calling it.
        var sensor = FlightGlobals.Vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules.Cast<PartModule>()).Single(m => m.GetType().Name == "DMSeismicSensor");
        sensor.GetType().GetMethod("toggleEvent")!.Invoke(sensor, null);
        Run(s, 4);
        var (score, data) = ArmAndScore(s, id);
        _out.WriteLine($"hammer + armed pod at {metres} m: DLL handler score {score:F3}, filed {data.SubjectId} {data.Amount}");
        Assert.True(score > HammerScoreAlone + 0.05, "the armed pod raises the DLL hammer's score above its base");
        Assert.Equal(HammerScoreWithPod, score, 0.005);
        Assert.Equal(HammerScoreWithPod * HammerFullValue, data.Amount, HammerScoreWithPod * HammerFullValue * 0.01);
        Assert.StartsWith("dmseismicHammer@KerbinSrfLanded", data.SubjectId, StringComparison.Ordinal);
        Assert.Equal(0, _exceptions);
    }
}
