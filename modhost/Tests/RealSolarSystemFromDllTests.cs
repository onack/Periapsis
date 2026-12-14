// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 slice E2: the world stand-ins the planet set (RealSolarSystem), the joint mod (KerbalJointReinforcement) and the overhaul's per-frame
/// behaviours bind to. The census: none of this slice's members is still missing for the planet set's DLL. And a pad flight of the overhaul's booster
/// on the full realism set: the behaviours that were muted in the plan's baseline (finding 3) are not muted after 30 frames.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class RealSolarSystemFromDllTests
{
    private readonly ITestOutputHelper _out;

    public RealSolarSystemFromDllTests(ITestOutputHelper output) => _out = output;

    /// <summary>The members of slice E2, by the census's member text (the prefix of each).</summary>
    private static readonly string[] E2Members =
    {
        "Assembly-CSharp!FloatingOrigin::fetch ", "Assembly-CSharp!FloatingOrigin::threshold", "Assembly-CSharp!FloatingOrigin::SetSafeToEngage(",
        "Assembly-CSharp!FlightGlobals::getMainBody(", "Assembly-CSharp!FlightGlobals::speedMode ", "Assembly-CSharp!ModuleAblator::",
        "Assembly-CSharp!Part::skinSkinConductionMult", "Assembly-CSharp!Planetarium+CelestialFrame::", "Assembly-CSharp!VesselAutopilot::get_Enabled(",
        "Assembly-CSharp!VesselAutopilot+VesselSAS::targetOrientation", "Assembly-CSharp!UnityEngine.QuaternionD::get_swizzle(",
        "Assembly-CSharp!CelestialBody::getRFrmVelOrbit(", "Assembly-CSharp!Vector3d::IsZero(", "Assembly-CSharp!Vessel::SetPosition(Vector3d)",
        "Assembly-CSharp!VectorExtensions::Zero(", "Assembly-CSharp!VesselPrecalculate::get_isEasingGravity(",
        "UnityEngine.PhysicsModule!UnityEngine.Rigidbody::AddTorque(UnityEngine.Vector3, UnityEngine.ForceMode)", "Assembly-CSharp!Vessel::precalc", "Assembly-CSharp!Vessel::skipGroundPositioning",
        "Assembly-CSharp!CollisionEnhancer::framesToSkip", "Assembly-CSharp!PQ::subdivision", "Assembly-CSharp!PQS+VertexBuildData::buildQuad",
        "Assembly-CSharp!CommNet.CommNetParams::", "Assembly-CSharp!DestructibleBuilding::OnLoaded", "Assembly-CSharp!ProtoTargetInfo::FindTarget(",
        "Assembly-CSharp!Orbit::UpdateFromUT(", "Assembly-CSharp!Orbit::vel", "Assembly-CSharp!OrbitDriver::reverse", "Assembly-CSharp!OrbitDriver::vel",
        "Assembly-CSharp!CelestialBody::set_position", "UnityEngine.CoreModule!UnityEngine.Component::SendMessage(",
        "Assembly-CSharp!IModuleInfo::GetDrawModulePanelCallback(",
    };

    /// <summary>The behaviours of finding 3 that this slice brings back (by the muted list's method text).</summary>
    private static readonly string[] E2Behaviours =
    {
        "RSSRunwayFix", "RSSWatchDog", "KJRManager", "HSClobberer", "VesselModuleRotationRO",
        // The E2 leftovers: the aerodynamics mod's flight window (its settings load threw while the chute mod's annotation attribute was missing) and the
        // smoke mod's size-curve reader.
        "FARFlightGUI", "ReadSizeCurve",
    };

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_world_stand_ins_are_all_present_in_the_census()
    {
        var root = RssCorpus.Root()!;
        NativeModuleProvider.ProtectHarnessInstall(root); // the census loads the DLLs' type initialisers: their writes go to the overlay
        var rows = NativeLoadCensus.Run(Path.Combine(root, "GameData"), out var missing);
        var text = NativeLoadCensus.Format(rows, missing, int.MaxValue);
        if (Environment.GetEnvironmentVariable("PERIAPSIS_E2_OUT") is { Length: > 0 } file)
            File.WriteAllText(file, text);
        foreach (var r in rows.Where(r => r.Dll is "RealSolarSystem.dll" or "KerbalJointReinforcement.dll" or "RealismOverhaul.dll"))
            _out.WriteLine($"ROW {r.Dll} typesFailed {r.TypesFailed} methodsFailed {r.MethodsFailed}/{r.Methods} refsMissing {r.StandInMissing}/{r.StandInRefs}");

        var still = missing.Where(m => E2Members.Any(p => m.Member.StartsWith(p, StringComparison.Ordinal))).ToList();
        foreach (var m in still)
            _out.WriteLine("still missing: " + m.Member + " (" + string.Join(",", m.Dlls) + ")");
        Assert.Empty(still);
    }

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_planet_set_joint_and_overhaul_behaviours_are_not_muted_in_a_pad_flight()
    {
        var root = RssCorpus.Root()!;
        NativeModuleProvider.ProtectHarnessInstall(root); // the mods' own writes go to the run's overlay, never into the corpus (plan 1920)
        var folders = NativeModuleProvider.OrderFolders(root, RssCorpus.ModFolders().OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray()).ToArray();
        using var mods = ModSelectionScope.Set(new ModSet(folders));
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(root, folders) { Log = (k, t) => { if (k == "Exception") exceptions.Add(t); } };
        var previousProvider = ExternalModules.Provider;
        try
        {
            ExternalModules.Provider = provider;
            var dir = Path.Combine(CorpusCopy.RunRoot, "rss-e2-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "booster.craft");
            File.WriteAllText(craft, "ship = E2 Booster\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = solidBooster.v2\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n");
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
            for (var i = 0; i < 30; i++)
                s.Step(0.02);

            var report = provider.ExceptionReport();
            var muted = (report.GetType().GetProperty("muted")!.GetValue(report) as IEnumerable<string>)!.ToList();
            foreach (var m in muted)
                _out.WriteLine("  muted: " + m);
            foreach (var d in (report.GetType().GetProperty("digest")!.GetValue(report) as IEnumerable<string>)!)
                _out.WriteLine("  digest: " + d);
            foreach (var b in E2Behaviours)
                Assert.DoesNotContain(muted, m => m.Contains(b, StringComparison.Ordinal));
            // The aerodynamics mod's body table is filled (its home index read threw KeyNotFoundException while its addon scan failed), and the joint
            // mod's manager starts (it threw MissingFieldException on the part-joint event).
            Assert.DoesNotContain(exceptions, e => e.Contains("AtmosphericConfiguration", StringComparison.Ordinal) || e.Contains("given key '1'", StringComparison.Ordinal));
            Assert.DoesNotContain(exceptions, e => e.Contains("KJRManager", StringComparison.Ordinal));
        }
        finally
        {
            ExternalModules.Provider = previousProvider;
        }
    }
}
