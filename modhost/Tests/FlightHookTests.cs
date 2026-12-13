// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;
using Periapsis.Testing;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1611 acceptance: DMagic's own DLL modules run inside a flight session through the external module hook (<see cref="ExternalModules.Provider"/>):
/// the magnetometer on the pad (run from the session, result in the part's science state, save, recovery) and the recon scope (its own situation rule) on the
/// pad and in orbit, each against the native port.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FlightHookTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private readonly ITestOutputHelper _out;

    public FlightHookTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => ExternalModules.Provider = null;

    private BootstrapData? _data;
    private int _exceptions;

    private Periapsis.Data.Parts.PartDefinition Def(string name) => _data!.Parts.Value!.ByName[name];

    private static string CraftText(string part) =>
        "ship = DM Test\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + part + "_200\n\tattN = top," + part + "_200_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = " + part + "_200\n\tpos = 0,0.84,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n";

    private (DemoFreePlaySession Session, string PartId) Fly(string part, bool onPad, NativeModuleProvider? provider)
    {
        var root = ModTier.RootRequired(Needs);
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1611-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "dm.craft");
        File.WriteAllText(craft, CraftText(part));
        var data = _data ??= InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = onPad, AltitudeMetres = 100_000 }).Session!;
        Run(s, 1);
        return (s, s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == part).PartInstanceId);
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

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

    [ModFact("DMagicOrbitalScience")]
    public void Magnetometer_from_its_dll_runs_in_a_flight_session_and_its_result_is_the_sessions()
    {
        // Plan 1976: the native port no longer carries the magnetometer (plan 1728 dropped the DMagic port), so there is no port result to compare with;
        // the reference is the mod's own config (xmitDataScalar 1.0) and the result's own shape.
        var provider = Provider();
        var (s, id) = Fly("dmmagBoom", true, provider);
        Assert.Equal(1, s.ExternalPartCount);
        Assert.True(s.IsExternalExperiment(id, 0));
        var run = s.GetAvailableActions(0, id).First(a => a.ActionId == DemoFreePlaySession.ActionScienceRunPrefix + "0");
        _out.WriteLine("part window run button: " + run.Label);
        Assert.Null(s.RunExperiment(0, id, 0));
        Assert.Null(s.ScienceStateOf(0, id).Module(0).Data); // the DLL waits for its clip first
        Run(s, 5);
        var got = s.ScienceStateOf(0, id).Module(0).Data;
        Assert.NotNull(got);
        _out.WriteLine($"DLL via session {got!.SubjectId} {got.Amount} xmit {got.TransmitScalar} '{got.Title}' {got.Situation}");
        Assert.False(string.IsNullOrEmpty(got.SubjectId));
        Assert.True(got.Amount > 0);
        Assert.Equal(1.0, got.TransmitScalar, 6);
        Assert.False(string.IsNullOrEmpty(got.BodyName));
        Assert.Contains(s.ScienceDataOf(0), d => d.Data.SubjectId == got.SubjectId);
        Assert.Contains(s.GetAvailableActions(0, id), a => a.ActionId == DemoFreePlaySession.ActionScienceReviewPrefix + "0");

        // ---- save: the DLL's MODULE node is in the vessel and comes back ----
        var saved = s.World.Vessels[0].ExternalModuleStates!;
        Assert.Contains("DMModuleScienceAnimate", saved[id]);
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var back = loaded.Vessels[0].ExternalModuleStates![id];
        Assert.Contains(got.SubjectId, back);
        var again = provider.CreatePart(new ExternalPartRequest(Def("dmmagBoom"), id + "x", 999, back, true, null,
            s.ScienceExperiments, s.ScienceBodies, Periapsis.Data.Science.ScienceExperimentModules.ReadPart(Def("dmmagBoom"))))!;
        Assert.Equal(got.SubjectId, Assert.Single(again.Held(0)).SubjectId);
        again.Dispose();

        // ---- reset: the session's state is cleared and the DLL drops its result ----
        Assert.Null(s.ResetExperiment(0, id, 0));
        Run(s, 4);
        Assert.Null(s.ScienceStateOf(0, id).Module(0).Data);
        Assert.Empty(provider.World!.Vessel.parts.SelectMany(p => p.Modules.OfType<IScienceDataContainer>()).SelectMany(c => c.GetData()));

        // ---- run again, then recover: the ledger gets the DLL's result ----
        Assert.Null(s.RunExperiment(0, id, 0));
        Run(s, 5);
        Assert.NotNull(s.ScienceStateOf(0, id).Module(0).Data);
        var recover = s.RemoveVessel(0, VesselRemoval.Recover);
        _out.WriteLine("recover: " + (recover ?? "done") + "; ledger: " + string.Join(" | ", s.StubLedger!.Events.Select(e => e.Kind + " " + e.SubjectId)));
        if (recover is null)
            Assert.Contains(s.StubLedger!.Events, e => e.Kind == Periapsis.Sim.Science.ScienceEventKind.Recovered && e.SubjectId == got.SubjectId);

        // Plan 1611 item 3: every DMagic type loads now (contracts and waypoints stubbed), and nothing the flight reached threw.
        Assert.Empty(provider.Loader!.Failures);
        Assert.Equal(0, _exceptions);
    }

    [ModFact("DMagicOrbitalScience")]
    public void Recon_scope_from_its_dll_keeps_its_own_situation_rule()
    {
        // Plan 1976: the port no longer carries the recon scope (plan 1728), so the reference is the DLL's own rule and the values plan 1613 measured.
        // On the pad: the DLL refuses (no data after its run).
        var provider = Provider();
        var (sp, spId) = Fly("dmReconSmall", true, provider);
        Assert.True(sp.IsExternalExperiment(spId, 0));
        var dllPad = sp.RunExperiment(0, spId, 0);
        Run(sp, 6);
        _out.WriteLine($"pad: DLL '{dllPad}', DLL data {sp.ScienceStateOf(0, spId).Module(0).Data?.SubjectId ?? "none"}");
        Assert.Null(sp.ScienceStateOf(0, spId).Module(0).Data);

        // In a 100 km orbit: the DLL files an in-space-low result. The part sets totalScienceLevel = 0.5, which the DLL applies to the data amount; plan 1613
        // measured both the port and the DLL at 60 (plan 1683: this line once expected the port's old 2x).
        var (so, soId) = Fly("dmReconSmall", false, provider);
        var dllOrbit = so.RunExperiment(0, soId, 0);
        Run(so, 8);
        var dd = so.ScienceStateOf(0, soId).Module(0).Data;
        _out.WriteLine($"orbit: DLL '{dllOrbit}' {dd?.SubjectId} {dd?.Amount}");
        Assert.NotNull(dd);
        Assert.False(string.IsNullOrEmpty(dd!.SubjectId));
        Assert.Equal(60.0, dd.Amount, 0.6);
    }
}
