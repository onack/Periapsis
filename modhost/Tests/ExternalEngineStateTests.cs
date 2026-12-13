// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 slice F1 (and the F2 thrust check on the same pad): the overhaul's booster, its engine module <c>ModuleEnginesRF</c> from the fuel mod's DLL,
/// reports the numbers its own code set (<see cref="ExternalEngineState"/>), and the sim's thruster for that part burns them.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ExternalEngineStateTests
{
    private readonly ITestOutputHelper _out;

    public ExternalEngineStateTests(ITestOutputHelper output) => _out = output;

    /// <summary>The booster's instance id in the craft file written below (the craft's PART value).</summary>
    private const string BoosterPartId = "solidBooster_v2";

    /// <summary>The cache's <c>Castor-30XL</c> maxThrust (kN) the overhaul sets on the booster at load.</summary>
    private const double CacheMaxThrustKn = 533.3418;

    /// <summary>Creates a pad session of the overhaul's booster on the realism set, with the native provider set; restores the provider after <paramref name="use"/>.</summary>
    private void WithBoosterOnPad(Action<NativeModuleProvider, DemoFreePlaySession> use)
    {
        var root = RssRootOrThrow();
        NativeModuleProvider.ProtectHarnessInstall(root); // the mods' own writes go to the run's overlay, never into the corpus (plan 1920)
        var folders = NativeModuleProvider.OrderFolders(root, Directory.GetDirectories(Path.Combine(root, "GameData")).Select(d => Path.GetFileName(d)!)
            .Where(f => !f.Equals("Squad", StringComparison.OrdinalIgnoreCase) && !f.Equals("SquadExpansion", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray()).ToArray();
        using var mods = ModSelectionScope.Set(new ModSet(folders));
        var provider = new NativeModuleProvider(root, folders);
        var previousProvider = ExternalModules.Provider;
        try
        {
            ExternalModules.Provider = provider;
            var dir = Path.Combine(CorpusCopy.RunRoot, "rss-engine-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "booster.craft");
            File.WriteAllText(craft, "ship = F1 Booster\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = solidBooster_v2\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n");
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
            // The session creates the parts' modules on its first steps (the provider holds none before), as in the E1 pad flight.
            for (var i = 0; i < 5; i++)
                s.Step(0.02);
            use(provider, s);
        }
        finally
        {
            ExternalModules.Provider = previousProvider;
        }
    }

    private static string RssRootOrThrow() => RealFuelsFromDllTests.RssRoot()!;

    [RssCorpusFact]
    public void The_overhaul_booster_engine_reports_the_max_thrust_its_module_was_given()
    {
        WithBoosterOnPad((provider, _) =>
        {
            ExternalEngineState? state = null;
            for (var index = 0; index < 64 && state is null; index++)
                state = provider.EngineState(BoosterPartId, index);
            Assert.NotNull(state);
            _out.WriteLine($"engine: maxThrust {state!.MaxThrustKn} kN, minThrust {state.MinThrustKn} kN, engineId {state.EngineId}, type {state.EngineType}, " +
                $"isp keys {string.Join(" ", state.IspKeys.Select(k => $"{k.Time}:{k.Isp}"))}, propellants {string.Join(" ", state.Propellants.Select(p => $"{p.Name}={p.Ratio}"))}, " +
                $"ignited {state.Ignited}, flameOut {state.FlameOut}");
            Assert.True(System.Math.Abs(state.MaxThrustKn / CacheMaxThrustKn - 1.0) < 1e-3, $"maxThrust {state.MaxThrustKn} kN");
            Assert.False(state.FlameOut);
        });
    }

    [RssCorpusFact]
    public void The_sim_burns_the_overhaul_booster_engine_at_its_reported_thrust()
    {
        WithBoosterOnPad((_, s) =>
        {
            // The craft file names no stage for the booster (the editor's stager does not know a DLL engine yet), so its engine is lit here as the
            // stage 0 press would light it. Read before any step: the provider flames out an engine that finds no propellant (no tank until slice G),
            // and a flamed-out engine gives no thrust.
            var parts = s.World.Vessels[0].AssemblyParts!;
            var catalogue = InstallData.Read(RssRootOrThrow()).Parts.Value!.ByName;
            var thruster = ActiveEngines.BuildThruster(parts, new HashSet<string>(StringComparer.Ordinal) { BoosterPartId }, catalogue);
            Assert.NotNull(thruster);
            var thrust = thruster!.ThrustForceNewtons;
            _out.WriteLine($"sim thrust {thrust} N (cache {CacheMaxThrustKn * 1000} N)");
            Assert.True(System.Math.Abs(thrust / (CacheMaxThrustKn * 1000.0) - 1.0) < 1e-3, $"thrust {thrust} N");
        });
    }
}
