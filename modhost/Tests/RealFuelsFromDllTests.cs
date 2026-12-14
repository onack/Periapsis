// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 slice E1: the engine and fuel stand-ins the realism set's fuel mod (RealFuels), its engine solver (SolverEngines) and the overhaul bind to.
/// The census of those DLLs: no engine, fuel-engine or event member of this slice is still missing, and the RealFuels engine module compiles whole.
/// And a pad flight of the overhaul's booster on the full realism set: its engine module loads and is not muted in its first 30 frames.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class RealFuelsFromDllTests
{
    private readonly ITestOutputHelper _out;

    public RealFuelsFromDllTests(ITestOutputHelper output) => _out = output;

    /// <summary>The realism corpus root, or null when <c>PERIAPSIS_RSS_CORPUS</c> does not name one.</summary>
    internal static string? RssRoot()
    {
        var root = Environment.GetEnvironmentVariable("PERIAPSIS_RSS_CORPUS");
        return root is not null && Directory.Exists(Path.Combine(root, "GameData", "RealSolarSystem"))
            && Directory.Exists(Path.Combine(root, "GameData", "RealismOverhaul")) ? root : null;
    }

    /// <summary>The engine, fuel and event members of plan 2332 slice E1, by the census's member text (the prefix of each).</summary>
    private static readonly string[] E1Members =
    {
        "Assembly-CSharp!ModuleEngines::", "Assembly-CSharp!XKCDColors::get_", "Assembly-CSharp!KSP.UI.Screens.ProtoStageIcon::",
        "Assembly-CSharp!KSP.UI.Screens.ProtoStageIconInfo", "Assembly-CSharp!GameEvents::onPartActionUIShown :", "Assembly-CSharp!GameEvents::onPartDestroyed :",
        "Assembly-CSharp!GameEvents::onVesselUnloaded :", "Assembly-CSharp!GameEvents::onSplashDamage :", "Assembly-CSharp!Part::thermalMass :",
        "Assembly-CSharp!Part::radiatorMax :", "Assembly-CSharp!Part::skinInternalConductionMult :", "Assembly-CSharp!Part::HasModuleImplementing(",
        "Assembly-CSharp!Part::isSymmetryCounterPart(", "Assembly-CSharp!Vessel::OnPreAutopilotUpdate :", "Assembly-CSharp!ConfigNode::SetNode(System.String, ConfigNode, System.Int32",
        "Assembly-CSharp!ConfigNode+ValueList::DistinctNames(", "Assembly-CSharp!ConfigNode+ConfigNodeList::DistinctNames(", "Assembly-CSharp!FlightLogger",
        "Assembly-CSharp!FloatCurve::FindMinMaxValue(System.Single&, System.Single&, System.Single&, System.Single&)", "Assembly-CSharp!ResearchAndDevelopment::GetTechnologyTitle(",
        "UnityEngine.CoreModule!UnityEngine.Component::SendMessage(System.String, UnityEngine.SendMessageOptions)", "Assembly-CSharp!ModuleResource::Load(",
        "Assembly-CSharp!DragCubeList::ResetCubeWeights(", "Assembly-CSharp!DragCubeSystem::RenderProceduralDragCube(", "Assembly-CSharp!VesselValues::",
        "Assembly-CSharp!ModuleAnimateHeat", "Assembly-CSharp!ModuleAnimationSetter", "Assembly-CSharp!IAnalyticTemperatureModifier", "Assembly-CSharp!IAnalyticPreview",
    };

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_engine_fuel_and_event_stand_ins_are_all_present_in_the_census()
    {
        var root = RssRoot()!;
        NativeModuleProvider.ProtectHarnessInstall(root); // the census loads the DLLs' type initialisers: their writes go to the overlay
        var gameData = Path.Combine(root, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        var text = NativeLoadCensus.Format(rows, missing, int.MaxValue);
        _out.WriteLine(text);
        if (Environment.GetEnvironmentVariable("PERIAPSIS_E1_OUT") is { Length: > 0 } file)
            File.WriteAllText(file, text);
        foreach (var r in rows.Where(r => r.Dll is "RealFuels.dll" or "SolverEngines.dll" or "RealismOverhaul.dll"))
            _out.WriteLine($"ROW {r.Dll} typesFailed {r.TypesFailed} methodsFailed {r.MethodsFailed}/{r.Methods} refsMissing {r.StandInMissing}/{r.StandInRefs}");

        // Every member this slice adds is no longer missing for the fuel and engine DLLs that reference it.
        foreach (var m in missing)
            foreach (var prefix in E1Members)
                if (m.Member.StartsWith(prefix, StringComparison.Ordinal) && m.Dlls.Any(d => d is "RealFuels.dll" or "SolverEngines.dll"))
                    Assert.Fail("still missing for the fuel and engine DLLs: " + m.Member + " (" + string.Join(",", m.Dlls) + ")");

        // The RealFuels engine modules load whole: no method of their types fails to compile (the census compiles every method of each DLL).
        var engineFailures = NativeLoadCensus.LastFailedMethods
            .Where(l => l.StartsWith("RealFuels.dll\tRealFuels.ModuleEngine", StringComparison.Ordinal)).ToList();
        foreach (var l in engineFailures)
            _out.WriteLine("engine module still uncompiled: " + l);
        Assert.Empty(engineFailures);
    }

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_overhaul_booster_engine_is_not_muted_in_its_first_30_frames_of_a_pad_flight()
    {
        var root = RssRoot()!;
        // The corpus is read-only here, as a harness run's install is: the mods' own writes (the burst mod rewrites its DLLs beside them) go to the
        // run's overlay, never into the corpus (ModWriteOverlay, plan 1920).
        NativeModuleProvider.ProtectHarnessInstall(root);
        // The head's own folder list: every mod folder of the install but the stock ones, in the load order the head resolves (plan 2008).
        var folders = NativeModuleProvider.OrderFolders(root, Directory.GetDirectories(Path.Combine(root, "GameData")).Select(d => Path.GetFileName(d)!)
            .Where(f => !f.Equals("Squad", StringComparison.OrdinalIgnoreCase) && !f.Equals("SquadExpansion", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray()).ToArray();
        using var mods = ModSelectionScope.Set(new ModSet(folders));
        var provider = new NativeModuleProvider(root, folders);
        var previousProvider = ExternalModules.Provider;
        try
        {
            ExternalModules.Provider = provider;
            var dir = Path.Combine(CorpusCopy.RunRoot, "rss-craft-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "booster.craft");
            // The overhaul's booster by its stock name (the overhaul rewrites solidBooster_v2; there is no part named solidBooster.v2).
            File.WriteAllText(craft, "ship = E1 Booster\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = solidBooster_v2\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n");
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
            for (var i = 0; i < 30; i++)
                s.Step(0.02);

            // The part is in the flight: the native host made one part for the craft's one part (the host is made on the session's first step).
            Assert.Equal(1, s.ExternalPartCount);

            // The engine module is loaded and, after its first 30 frames, not muted: the host's muted list is by method, so a RealFuels engine
            // whose update threw in each of the last frames would name ModuleEnginesRF there.
            Assert.Contains("ModuleEnginesRF", provider.Loader!.Modules.Keys);
            var report = provider.ExceptionReport();
            var muted = (report.GetType().GetProperty("muted")!.GetValue(report) as IEnumerable<string>)!.ToList();
            foreach (var m in muted.Where(m => m.Contains("RealFuels", StringComparison.Ordinal)))
                _out.WriteLine("  muted: " + m);
            Assert.DoesNotContain(muted, m => m.Contains("ModuleEnginesRF", StringComparison.Ordinal));
        }
        finally
        {
            ExternalModules.Provider = previousProvider;
        }
    }
}
