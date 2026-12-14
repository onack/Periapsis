// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 slice E3: the realism set's heating mod (<c>RealHeat.dll</c>) and the flight-integrator mod it hooks (<c>ModularFlightIntegrator.dll</c>) bind
/// whole against the stand-ins: the census finds no missing member for either, and every method each defines compiles. Load only; heating through the
/// flight-integrator mod is a later plan. Install tier: skipped without <c>PERIAPSIS_RSS_CORPUS</c>.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class RealHeatFromDllTests
{
    private readonly ITestOutputHelper _out;

    public RealHeatFromDllTests(ITestOutputHelper output) => _out = output;

    [ModTheory("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    [InlineData("RealHeat.dll")]
    [InlineData("ModularFlightIntegrator.dll")]
    [InlineData("SolverEngines.dll")]
    public void The_plugin_binds_whole_against_the_stand_ins(string dll)
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        NativeModuleProvider.ProtectHarnessInstall(root);
        var gameData = Path.Combine(root, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        var row = rows.Single(r => r.Dll == dll);
        _out.WriteLine($"{row.Dll}: types {row.TypesDefined} (failed {row.TypesFailed}), methods {row.Methods} (failed {row.MethodsFailed}), " +
                       $"stand-in refs {row.StandInRefs} (missing {row.StandInMissing}), error {row.Error ?? "none"}");
        var left = missing.Where(m => m.Dlls.Contains(dll)).Select(m => m.Member).ToArray();
        foreach (var m in left)
            _out.WriteLine("  still missing: " + m);
        var path = Directory.GetFiles(gameData, dll, SearchOption.AllDirectories).Single();
        var gaps = NativeLoadCensus.MethodGaps(path, out var methods).ToArray();
        foreach (var g in gaps)
            _out.WriteLine($"  blocked ({methods} methods): {g.Method} <- {string.Join(" | ", g.Missing.Select(r => r.Key))}");
        Assert.Null(row.Error);
        Assert.Equal(0, row.TypesFailed);
        Assert.Equal(0, row.MethodsFailed);
        Assert.Empty(gaps);
        Assert.Empty(left);
    }

    /// <summary>The Mk1 pod alone: the craft the probe flies (a stock pod, the realism set's own part).</summary>
    private const string PodCraft = "ship = Heat probe\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,15,0\n\trot = 0,0,0,1\n}\n";

    /// <summary>
    /// Plan 2359 (slice D): the heating mod's hook runs under the realism set and edits the flow. A pod at the plan's re-entry point (70 km, 7,600 m/s,
    /// -1.5 degrees, held retrograde is not needed for one step) takes one physics step; the provider's <c>ThermalFlowOverride</c> must then carry the
    /// hook's edit (RealHeat's shock temperature and coefficient factor). The numbers are printed for the plan's Outcome. Install tier, rss set.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_heating_hook_edits_the_flow()
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        NativeModuleProvider.ProtectHarnessInstall(root);
        var folders = NativeModuleProvider.OrderFolders(root, RssCorpus.ModFolders());
        using var mods = ModSelectionScope.Set(new ModSet(folders.ToArray()));
        var provider = new NativeModuleProvider(root, folders);
        var previousProvider = ExternalModules.Provider;
        try
        {
            ExternalModules.Provider = provider;
            var dir = Path.Combine(CorpusCopy.RunRoot, "2359-heat-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "pod.craft");
            File.WriteAllText(craft, PodCraft);
            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
            for (var i = 0; i < 10; i++)
                session.Step(1.0 / 60);

            // The altitude: the plan's 70 km is in the realism body's thin top (density about 1e-11 kg/m3 there, not the 8.3e-5 of the plan), so the probe
            // takes the first altitude of a descending list whose air density is in the plan's band (3e-5 to 1.2e-4 kg/m3), read from the sim's own step.
            var key = session.ExternalVesselKey(DemoFreePlaySession.PrimaryVesselIndex);
            DemoFreePlaySession.PartThermalBudget? pod = null;
            double altitude = 0;
            foreach (var km in new double[] { 60, 55, 50, 40 })
            {
                Assert.True(session.TryPrimaryPhys(out var phys, out var body));
                var radius = body.EquatorialRadius!.Value;
                var theta = body.RotationAngleAt(session.UniversalTime);
                var up = BodyFixedFrame.FromInertial(phys.Position, theta).Normalized;
                var east = Vec3.Cross(Vec3.UnitZ, up).Normalized;
                if (east.SqrMagnitude < 0.5)
                    east = Vec3.UnitY;
                var gamma = -1.5 * Math.PI / 180;
                var vdir = (east * Math.Cos(gamma) + up * Math.Sin(gamma)).Normalized;
                var position = BodyFixedFrame.ToInertial(up * (radius + km * 1000.0), theta);
                var velocity = BodyFixedFrame.ToInertial(vdir * 7600.0, theta) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
                session.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, session.UniversalTime, phys.Mass));
                session.Step(1.0 / 60);
                pod = session.ThermalBudget("").FirstOrDefault(x => x.PartName.StartsWith("mk1pod", StringComparison.Ordinal));
                _out.WriteLine($"[2359 probe] {km} km: density {pod?.Density:E3} kg/m3, Mach {pod?.Mach:F1}, speed {pod?.Speed:F0} m/s, body {body.Name}");
                altitude = km;
                if (pod is { Density: >= 3e-5 and <= 1.2e-4 })
                    break;
            }
            _out.WriteLine($"[2359 probe] using {altitude} km");
            // RealHeat's temperature curve is computed on a background thread (its RealHeat.cfg sets multithreadedTempCurve): until the points exist the
            // curve is empty and the hook reads the ambient. Plan 2359 (slice G): the stand-in curve build is no longer quadratic, so the probe steps
            // until the hook's external temperature is above the ambient by more than 1 K, up to 120 steps, and prints the step it took.
            var ambientK = pod?.AmbientKelvin ?? 0;
            ExternalThermalFlow? over = null;
            var stepTaken = -1;
            for (var i = 0; i < 120 && stepTaken < 0; i++)
            {
                if (i > 0)
                    session.Step(1.0 / 60);
                over = provider.ThermalFlowOverride(key);
                _out.WriteLine($"[2359 probe] step {i}: hook external {over?.ExternalKelvin:F2} K (ambient {ambientK:F2} K), multiplier {over?.CoefficientMultiplier:F6}");
                if (over is not null && over.ExternalKelvin > ambientK + 1)
                    stepTaken = i;
            }
            _out.WriteLine($"[2359 probe] external above ambient + 1 K at step {stepTaken} (-1: not within 120 steps)");
            pod = session.ThermalBudget("").FirstOrDefault(x => x.PartName.StartsWith("mk1pod", StringComparison.Ordinal));
            _out.WriteLine($"[2359 probe] vessel {key}: sim recovery K {pod?.RecoveryKelvin:F0}, coefficient {pod?.ConvectiveCoefficient:F0} W/m2K, Mach {pod?.Mach:F1}, "
                + $"ambient K {pod?.AmbientKelvin:F1}, density {pod?.Density:E3}, speed {pod?.Speed:F0}, exposed {pod?.ExposedArea:F2} m2");
            if (provider.World?.ExistingVessel(key) is { } stand)
                foreach (var fi in stand.gameObject.GetComponents<FlightIntegrator>())
                    _out.WriteLine($"[2359 probe] integrator {fi.GetType().Name} enabled {fi.enabled}: ran {fi.PeriapsisThermoRan}, before {fi.PeriapsisCoefficientBefore:G6}, "
                        + $"after {fi.PeriapsisCoefficientAfter:G6}, external after {fi.PeriapsisExternalAfter:F1}, atmospheric {fi.atmosphericTemperature:F1}, "
                        + $"density {fi.density:E3}, spd {fi.spd:F1}, mach {fi.mach:F2}, static {fi.staticPressurekPa:G4}, dynamic {fi.dynamicPressurekPa:G4}, "
                        + $"densityThermalLerp {fi.densityThermalLerp:G4}, backgroundRadiation {fi.backgroundRadiationTemp:F1}");
            _out.WriteLine($"[2359 probe] hook override: " + (over is null ? "none (the hook did not change the flow, or did not run)"
                : $"external {over.ExternalKelvin:F0} K, coefficient multiplier {over.CoefficientMultiplier:F4}"));
            Assert.NotNull(over);
            Assert.True(stepTaken >= 0, $"the hook's external temperature did not rise above the ambient {ambientK} K within 120 steps");
            Assert.True(double.IsFinite(over!.ExternalKelvin) && over.ExternalKelvin > ambientK + 1 && over.ExternalKelvin < 29_040,
                $"the hook's shock temperature {over.ExternalKelvin} K is not above the ambient {ambientK} K by more than 1 K, or not below the stagnation value");
            Assert.True(over.CoefficientMultiplier > 0 && over.CoefficientMultiplier <= 1.0,
                $"the coefficient multiplier {over.CoefficientMultiplier} is not in (0, 1]");
        }
        finally
        {
            ExternalModules.Provider = previousProvider;
        }
    }
}
