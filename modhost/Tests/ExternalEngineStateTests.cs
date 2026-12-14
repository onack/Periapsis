// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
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
    private void WithBoosterOnPad(Action<NativeModuleProvider, DemoFreePlaySession> use, string? craftText = null)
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
            File.WriteAllText(craft, craftText ?? "ship = F1 Booster\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = solidBooster_v2\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n");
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

    /// <summary>Slice G: the booster's propellant units in the session's primary inventory (the HTPB its tank module gave the part).</summary>
    private static double Htpb(DemoFreePlaySession s) =>
        s.PrimaryInventory?.Tanks.Where(t => t.Definition.Name == "HTPB").Sum(t => t.Amount) ?? 0.0;

    /// <summary>
    /// Slice G: a probe core on the booster. A lone booster has no command part, so the session holds its throttle at zero and refuses the stage press
    /// (plan 727), as the original gives such a craft no control. The booster is in stage 0 (<c>istg</c>), so the first press lights it. Its instance id
    /// stays <see cref="BoosterPartId"/>.
    /// </summary>
    private const string BurnCraft = "ship = G Booster\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = probeCoreHex.v2_100\n\tpos = 0,0.5,0\n\trot = 0,0,0,1\n\tlink = " + BoosterPartId + "\n\tattN = bottom," + BoosterPartId + "_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = " + BoosterPartId + "\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,probeCoreHex.v2_100_0|0|0\n}\n";

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_overhaul_booster_burns_its_own_tank_at_533_kN_until_the_fuel_is_gone()
    {
        WithBoosterOnPad((provider, s) =>
        {
            var start = Htpb(s);
            _out.WriteLine($"HTPB at spawn: {start} units, inventory {s.PrimaryInventory?.TotalMassKg} kg, TWR {s.InitialTWR}");
            Assert.True(start > 1000.0, $"HTPB at spawn {start} units");
            // The stage press lights the booster (the craft's only stage), at full throttle.
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            s.Step(0.05);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            Assert.True(s.TryGetPrimaryAltitudes(out var startAltitude, out _));
            double peak = 0, firstThrust = 0, seconds = 0, firstApplied = 0, peakApplied = 0;
            var burning = 0.0;
            var highest = startAltitude;
            for (var i = 0; i < 6000 && Htpb(s) > 1e-6; i++)
            {
                s.Step(0.05);
                seconds += 0.05;
                // The thruster's rated force while the step applied thrust (the rating stays on the thruster when the tank is dry).
                var thrust = s.IsThrusting ? s.ThrustForceNewtons : 0.0;
                if (firstThrust <= 0 && thrust > 0)
                    firstThrust = thrust;
                // Slice E3: the force the step applied, at the ambient pressure (a fixed mass flow, the Isp from the atmosphere curve).
                var applied = s.AppliedThrustNewtons;
                if (firstApplied <= 0 && applied > 0)
                    firstApplied = applied;
                peakApplied = System.Math.Max(peakApplied, applied);
                peak = System.Math.Max(peak, thrust);
                if (thrust > 0)
                    burning += 0.05;
                if (s.TryGetPrimaryAltitudes(out var altitude, out _))
                    highest = System.Math.Max(highest, altitude);
                if (i < 3 || i % 500 == 0)
                {
                    ExternalEngineState? st = null;
                    for (var index = 0; index < 64 && st is null; index++)
                        st = provider.EngineState(BoosterPartId, index);
                    _out.WriteLine($"step {i}: thrust {thrust} N, HTPB {Htpb(s)}, ignited {st?.Ignited}, flameOut {st?.FlameOut}, throttle {s.CurrentControls.Throttle}, " +
                        $"applied {s.AppliedThrottle}, force {s.AppliedThrustNewtons:0} N, alt {(s.TryGetPrimaryAltitudes(out var a, out _) ? a : double.NaN):0.0}, landed {s.IsLanded}");
                }
            }
            var left = Htpb(s);
            for (var i = 0; i < 20; i++)
                s.Step(0.05);
            var after = s.IsThrusting;
            _out.WriteLine($"first thrust {firstThrust} N, peak {peak} N, burning {burning:0.0} s of {seconds:0.0} s, HTPB {start} -> {left}, " +
                $"highest altitude {startAltitude:0} -> {highest:0} m, thrusting after empty {after}, applied force first {firstApplied:0} N, peak {peakApplied:0} N");
            var report = provider.ExceptionReport();
            var muted = (report.GetType().GetProperty("muted")!.GetValue(report) as IEnumerable<string>)!.ToArray();
            foreach (var m in muted)
                _out.WriteLine("  muted: " + m);
            foreach (var key in new[] { "top", "digest" })
                foreach (var m in (report.GetType().GetProperty(key)!.GetValue(report) as IEnumerable<string>)!)
                    _out.WriteLine($"  {key}: " + m);
            // Slice E3: the fuel mod's tank, ullage and engine steps and the solver's exhaust-damage step run clean through the whole burn (none throws and is muted).
            var mutedRealFuels = muted.Where(m => m.Contains("ModuleFuelTanks.FixedUpdate", StringComparison.Ordinal)
                || m.Contains("UllageModule.FixedUpdate", StringComparison.Ordinal) || m.Contains("ModuleEnginesRF.FixedUpdate", StringComparison.Ordinal)
                || m.Contains("DeferredEngineExhaustDamage.FixedUpdate", StringComparison.Ordinal)).ToArray();
            Assert.True(mutedRealFuels.Length == 0, "muted: " + string.Join("; ", mutedRealFuels));
            Assert.True(firstThrust > 0 && System.Math.Abs(firstThrust / (CacheMaxThrustKn * 1000.0) - 1.0) < 0.1, $"first thrust {firstThrust} N");
            Assert.True(burning > 0.9 * seconds, $"burning {burning} s of {seconds} s");
            Assert.True(left < 1e-3 * start, $"HTPB left {left} of {start}");
            // Unguided, the craft climbs and then tips over (no autopilot here): the check is that it climbed, not where it is at burnout.
            Assert.True(highest > startAltitude + 1000.0, $"highest altitude {startAltitude} -> {highest} m");
            Assert.False(after, "still thrusting after the tank is empty");
            // Slice E3: at the pad (1 atm) a fixed mass flow gives the rated thrust times Isp(sea) / Isp(vacuum) = 533 x 200 / 294.4 kN; it grows as the air
            // thins on the climb (the original's engine rule: the flow is fixed, the Isp follows the pressure).
            var seaLevel = CacheMaxThrustKn * 1000.0 * 200.0 / 294.4;
            Assert.True(System.Math.Abs(firstApplied / seaLevel - 1.0) < 0.1, $"applied thrust at the pad {firstApplied} N, expected about {seaLevel} N");
            Assert.True(peakApplied > 1.1 * firstApplied, $"applied thrust did not grow with altitude: {firstApplied} -> {peakApplied} N");
        }, BurnCraft);
    }

    /// <summary>
    /// Plan 2332 (L): the booster's module reports its throttle lock (<c>throttleLocked</c>), and a stage press lights it with the throttle at zero: it burns
    /// its whole tank at the pad's thrust (the rated 533 kN times Isp(sea) / Isp(vacuum), as the burn test above), so the lock reaches the sim's spool.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_overhaul_booster_is_throttle_locked_and_burns_its_tank_with_the_throttle_at_zero()
    {
        WithBoosterOnPad((provider, s) =>
        {
            ExternalEngineState? state = null;
            for (var index = 0; index < 64 && state is null; index++)
                state = provider.EngineState(BoosterPartId, index);
            Assert.NotNull(state);
            _out.WriteLine($"throttleLocked {state!.ThrottleLocked}, allowShutdown {state.AllowShutdown}");
            Assert.True(state.ThrottleLocked, "the booster's module does not report its throttle lock");

            var start = Htpb(s);
            Assert.True(start > 1000.0, $"HTPB at spawn {start} units");
            // The stage press lights the booster with the throttle at zero; the lock holds it at full thrust.
            s.SetControls(s.CurrentControls with { Throttle = 0.0, StageRequested = true });
            s.Step(0.05);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            double firstApplied = 0, peakApplied = 0, seconds = 0;
            for (var i = 0; i < 6000 && Htpb(s) > 1e-6; i++)
            {
                s.Step(0.05);
                seconds += 0.05;
                var applied = s.AppliedThrustNewtons;
                if (firstApplied <= 0 && applied > 0)
                    firstApplied = applied;
                peakApplied = System.Math.Max(peakApplied, applied);
            }
            var left = Htpb(s);
            _out.WriteLine($"throttle 0: first applied {firstApplied:0} N, peak {peakApplied:0} N, HTPB {start} -> {left} after {seconds:0.0} s");
            Assert.True(left < 1e-3 * start, $"HTPB left {left} of {start} at throttle zero");
            var seaLevel = CacheMaxThrustKn * 1000.0 * 200.0 / 294.4;
            Assert.True(System.Math.Abs(firstApplied / seaLevel - 1.0) < 0.1, $"applied thrust at the pad {firstApplied} N, expected about {seaLevel} N");
        }, BurnCraft);
    }

    /// <summary>
    /// Plan 2332 (K): the editor reads the booster's engine from a throwaway editor part, with no flight part: the module's numbers (533.34 kN, the vacuum
    /// and sea-level Isp keys 294.4 and 200), and the stage delta-v and thrust-to-weight of a draft probe core on the booster (stage 0).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_editor_reads_the_overhaul_booster_engine_for_its_stage_delta_v()
    {
        WithBoosterOnPad((provider, _) =>
        {
            var data = InstallData.Read(RssRootOrThrow());
            var catalogue = data.Parts.OrThrow().Value!;
            var densities = data.Densities.OrThrow().Value!;
            var booster = catalogue.ByName[BoosterPartId];
            var moduleIndex = -1;
            var position = -1;
            foreach (var child in booster.SourceNode.Nodes)
            {
                if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                position++;
                if (child.GetValues("name") is { Count: > 0 } names && names[0].Trim() == "ModuleEnginesRF")
                {
                    moduleIndex = position;
                    break;
                }
            }
            Assert.True(moduleIndex >= 0, "the booster has a ModuleEnginesRF module");

            var state = provider.EditorEngineState(booster, moduleIndex);
            Assert.NotNull(state);
            var keys = state!.IspKeys.OrderBy(k => k.Time).ToList();
            _out.WriteLine($"editor engine: maxThrust {state.MaxThrustKn} kN, isp keys {string.Join(" ", keys.Select(k => $"{k.Time}:{k.Isp}"))}, ignited {state.Ignited}, flameOut {state.FlameOut}");
            Assert.True(System.Math.Abs(state.MaxThrustKn / CacheMaxThrustKn - 1.0) < 1e-3, $"maxThrust {state.MaxThrustKn} kN");
            Assert.True(System.Math.Abs(keys[0].Isp / 294.4 - 1.0) < 1e-3, $"vacuum Isp {keys[0].Isp}");
            Assert.True(System.Math.Abs(keys[^1].Isp / 200.0 - 1.0) < 1e-3, $"sea-level Isp {keys[^1].Isp}");

            // A one-stage draft: the probe core (the root) with the booster under it, both in stage 0.
            var draft = new EditorAssemblyDraft();
            var probeId = draft.InsertRoot("probeCoreHex_v2", Pose.Identity);
            var down = new Periapsis.Data.Parts.AttachmentNode("node_stack_bottom", 0, -0.3, 0, 0, -1, 0, null);
            var up = new Periapsis.Data.Parts.AttachmentNode("node_stack_top", 0, 0.3, 0, 0, 1, 0, null);
            var boosterId = draft.AttachAt(probeId, down, BoosterPartId, up, new Pose(new Vec3(0, -0.6, 0), Quat.Identity));
            draft.AddStage();
            draft.AssignStage(probeId, 0);
            draft.AssignStage(boosterId, 0);
            var rows = EditorStageAnalysis.Analyse(draft, catalogue.ByName, densities, EditorStaging.HomeBodyMu, EditorStaging.HomeBodyRadiusMetres);
            var row = rows.OrderByDescending(r => r.DeltaVMetresPerSecond).First();

            // The expected delta-v: the vacuum Isp, g0, and the wet and dry masses (config masses of the probe and booster, the HTPB from the part's resources).
            var htpbKg = EditorPartResources.Of(booster, null).Where(r => r.Name == "HTPB").Sum(r => r.Amount) * densities["HTPB"];
            var dryKg = (catalogue.ByName["probeCoreHex_v2"].MassTonnes.GetValueOrDefault() + booster.MassTonnes.GetValueOrDefault()) * 1000.0;
            var expectedDeltaV = keys[0].Isp * 9.80665 * System.Math.Log((dryKg + htpbKg) / dryKg);
            var g = EditorStaging.HomeBodyMu / (EditorStaging.HomeBodyRadiusMetres * EditorStaging.HomeBodyRadiusMetres);
            // The readout's thrust is at 1 atm: the rated thrust times Isp(sea) / Isp(vacuum) (a fixed mass flow), not the rated thrust.
            var expectedTwr = CacheMaxThrustKn * 1000.0 * (keys[^1].Isp / keys[0].Isp) / ((dryKg + htpbKg) * g);
            _out.WriteLine($"HTPB {htpbKg:0} kg, dry {dryKg:0} kg; stage delta-v {row.DeltaVMetresPerSecond:0.0} m/s (expected {expectedDeltaV:0.0}), " +
                $"TWR {row.ThrustToWeightRatio:0.000} (expected at sea level {expectedTwr:0.000})");
            Assert.True(row.DeltaVMetresPerSecond > 0, $"delta-v {row.DeltaVMetresPerSecond} m/s");
            Assert.True(System.Math.Abs(row.DeltaVMetresPerSecond / expectedDeltaV - 1.0) < 0.05, $"delta-v {row.DeltaVMetresPerSecond} m/s, expected {expectedDeltaV}");
            Assert.True(System.Math.Abs(row.ThrustToWeightRatio / expectedTwr - 1.0) < 0.01, $"TWR {row.ThrustToWeightRatio}, expected {expectedTwr}");
        });
    }

    private static string RssRootOrThrow() => RealFuelsFromDllTests.RssRoot()!;

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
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

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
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

    /// <summary>Plan 2332 (N): the id of the TinyTim booster in <see cref="TinyTimCraft"/> (the craft's part, instance id with its index).</summary>
    private const string TinyTimPartId = "TinyTim_1";

    /// <summary>
    /// Plan 2332 (N): a probe core on a TinyTim booster (the fuel mod's <c>ModuleEnginesRF</c>: <c>throttleLocked</c>, no shutdown, one ignition in its engine
    /// config), in stage 0 as <see cref="BurnCraft"/> has the overhaul booster.
    /// </summary>
    private const string TinyTimCraft = "ship = N TinyTim\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = probeCoreHex.v2_100\n\tpos = 0,0.5,0\n\trot = 0,0,0,1\n\tlink = " + TinyTimPartId + "\n\tattN = bottom," + TinyTimPartId + "_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = " + TinyTimPartId + "\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,probeCoreHex.v2_100_0|0|0\n}\n";

    /// <summary>Plan 2332 (N): the first engine state of a flight part (its supplied engine module's config index is found, not assumed).</summary>
    private static ExternalEngineState? EngineStateOf(NativeModuleProvider provider, string partId)
    {
        ExternalEngineState? state = null;
        for (var index = 0; index < 64 && state is null; index++)
            state = provider.EngineState(partId, index);
        return state;
    }

    /// <summary>Plan 2332 (N): the TinyTim booster's <c>ModuleEnginesRF</c> (the one module the provider reports as an engine), set by reflection to <paramref name="ignitions"/>.</summary>
    private static void SetIgnitions(NativeModuleProvider provider, string partId, int ignitions)
    {
        var module = provider.ModulesOf(partId).Single(m => m.GetType().Name == "ModuleEnginesRF");
        module.GetType().GetField("ignitions")!.SetValue(module, ignitions);
    }

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_fuel_mods_ignition_count_is_read_and_a_stage_press_spends_one()
    {
        WithBoosterOnPad((provider, s) =>
        {
            var id = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName == "TinyTim").PartInstanceId;
            var idle = EngineStateOf(provider, id);
            Assert.NotNull(idle);
            _out.WriteLine($"idle: IgnitionsLeft {idle!.IgnitionsLeft}, ignited {idle.Ignited}, status '{idle.Status}'");
            Assert.Equal(1, idle.IgnitionsLeft);

            // The stage press lights it at throttle 1 and the mod spends its one ignition; it burns at the pad's thrust (146.6 kN x Isp(sea) / Isp(vac) = 202 / 222).
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            s.Step(0.05);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            // The engine lights in the press's step and spools up before it gives thrust: step until it does (two seconds at most).
            var steps = 0;
            for (; steps < 40 && s.AppliedThrustNewtons <= 0; steps++)
                s.Step(0.05);
            var lit = EngineStateOf(provider, id)!;
            _out.WriteLine($"lit after {steps + 1} steps: IgnitionsLeft {lit.IgnitionsLeft}, ignited {lit.Ignited}, flameOut {lit.FlameOut}, status '{lit.Status}', " +
                $"applied {s.AppliedThrustNewtons:0} N, burning {string.Join(",", s.BurningEnginePartIds)}");
            Assert.Equal(0, lit.IgnitionsLeft);
            Assert.True(lit.Ignited, "the engine with its one ignition spent is not lit");
            Assert.Contains(id, s.BurningEnginePartIds);
            var expected = 146.6 * 1000.0 * 202.0 / 222.0;
            Assert.True(System.Math.Abs(s.AppliedThrustNewtons / expected - 1.0) < 0.1, $"applied {s.AppliedThrustNewtons} N, expected about {expected} N");
        }, TinyTimCraft);
    }

    /// <summary>
    /// Plan 2332 (N): an engine the mod refuses to light (no ignitions left) gives no thrust, leaves the activated set, and its status line is posted.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void An_engine_with_no_ignitions_left_is_not_lit_by_the_stage_press_and_leaves_the_activated_set()
    {
        WithBoosterOnPad((provider, s) =>
        {
            var id = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName == "TinyTim").PartInstanceId;
            SetIgnitions(provider, id, 0);
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            s.Step(0.05);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            for (var i = 0; i < 2; i++)
                s.Step(0.05);
            var state = EngineStateOf(provider, id)!;
            _out.WriteLine($"no ignitions: IgnitionsLeft {state.IgnitionsLeft}, ignited {state.Ignited}, flameOut {state.FlameOut}, status '{state.Status}', " +
                $"applied {s.AppliedThrustNewtons:0} N, activated {s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].ActivatedPartIds?.Contains(id)}");
            Assert.Equal(0, state.IgnitionsLeft);
            Assert.False(state.Ignited, "the mod lit an engine with no ignitions left");
            Assert.True(s.AppliedThrustNewtons < 1.0, $"thrust {s.AppliedThrustNewtons} N from an engine with no ignitions");
            Assert.False(s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].ActivatedPartIds?.Contains(id) ?? false, "the refused engine is still in the activated set");
            if (!string.IsNullOrWhiteSpace(state.Status) && state.Status != "Nominal")
                Assert.Equal(1, s.Messages.NewestFirst().Count(m => m.Body == state.Status));
        }, TinyTimCraft);
    }

    /// <summary>
    /// Plan 2332 (N2): a liquid engine (the stock LV-909 under the realism set) on a stock fuel tank, its tank and engine in stage 0, a probe core on top.
    /// Positions follow the stock attach nodes (the tank's top and bottom, the engine's top); nothing breaks off on the pad.
    /// </summary>
    private const string LiquidCraft = "ship = L Engine\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = probeCoreHex.v2_100\n\tpos = 0,1.5,0\n\trot = 0,0,0,1\n\tlink = fuelTank_1\n\tattN = bottom,fuelTank_1_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = fuelTank_1\n\tpos = 0,0.6,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = liquidEngine3.v2_2\n\tattN = top,probeCoreHex.v2_100_0|0|0\n"
        + "\tattN = bottom,liquidEngine3.v2_2_0|0|0\n\tRESOURCE\n\t{\n\t\tname = Kerosene\n\t\tamount = 400\n\t\tmaxAmount = 400\n\t}\n"
        + "\tRESOURCE\n\t{\n\t\tname = LqdOxygen\n\t\tamount = 600\n\t\tmaxAmount = 600\n\t}\n}\n\n"
        + "PART\n{\n\tpart = liquidEngine3.v2_2\n\tpos = 0,-0.4,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_1_0|0|0\n}\n";

    /// <summary>Plan 2332 (N2): sets a field of a module (or of its base classes) by reflection; the fuel mod's own private state is written by the test.</summary>
    private static void SetModuleField(object module, string name, object value)
    {
        for (var type = module.GetType(); type is not null; type = type.BaseType)
        {
            var field = type.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field is not null)
            {
                field.SetValue(module, value);
                return;
            }
        }
        throw new InvalidOperationException($"{module.GetType().FullName} has no field {name}");
    }

    /// <summary>
    /// Plan 2332 (N2): a liquid engine the fuel mod flames out for ullage (the feed line's vapour) gives no thrust from then on, and the host does not clear its
    /// flameout. Negative control: before slice N2 the host's starved write cleared the flag and <c>FlameOut</c> read false.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void A_liquid_engine_the_fuel_mod_flames_out_for_ullage_stays_out_and_gives_no_thrust()
    {
        WithBoosterOnPad((provider, s) =>
        {
            var id = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName == "liquidEngine3_v2").PartInstanceId;
            for (var i = 0; i < 5; i++)
                s.Step(0.05);
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            s.Step(0.05);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            var steps = 0;
            for (; steps < 60 && s.AppliedThrustNewtons <= 0; steps++)
                s.Step(0.05);
            _out.WriteLine($"lit after {steps + 1} steps: applied {s.AppliedThrustNewtons:0} N");
            Assert.True(s.AppliedThrustNewtons > 0, $"the liquid engine gives no thrust before the ullage failure: {s.AppliedThrustNewtons} N");
            for (var i = 0; i < 10; i++)
                s.Step(0.05);

            // The ullage failure, as the fuel mod's own code writes it: the engine's ignition is lost and it flames out with the vapour message.
            var module = provider.ModulesOf(id).Single(m => m.GetType().Name == "ModuleEnginesRF");
            SetModuleField(module, "ignited", false);
            SetModuleField(module, "reignitable", false);
            SetModuleField(module, "ullageOK", false);
            ((ModuleEngines)module).Flameout("Vapor in feed line", false, true);
            for (var i = 0; i < 10; i++)
            {
                s.Step(0.05);
                var state = EngineStateOf(provider, id)!;
                _out.WriteLine($"after ullage step {i + 1}: applied {s.AppliedThrustNewtons:0.0} N, flameOut {state.FlameOut}, status '{state.Status}', ignited {state.Ignited}");
                // Step 1 still applies the previous thrust: the provider steps after the sim's thrust for that tick (plan 2332 N2a).
                if (i >= 1)
                    Assert.True(s.AppliedThrustNewtons < 1.0, $"thrust {s.AppliedThrustNewtons} N after an ullage flameout, step {i + 1}");
                Assert.True(state.FlameOut, $"the ullage flameout is not reported, step {i + 1}");
                Assert.Equal("Vapor in feed line", state.Status);
            }
        }, LiquidCraft);
    }

    /// <summary>
    /// Plan 2332 (N2): the solver mod sets the booster's raw <c>flameout</c> at its ignition tick and leaves it set while the booster burns; the engine state
    /// reads that as no flameout, because the booster gives thrust (<c>finalThrust</c>).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_overhaul_booster_keeps_its_raw_flameout_flag_while_it_burns_and_is_not_flamed_out()
    {
        WithBoosterOnPad((provider, s) =>
        {
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            s.Step(0.05);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            var steps = 0;
            for (; steps < 40 && s.AppliedThrustNewtons <= 0; steps++)
                s.Step(0.05);
            Assert.True(s.AppliedThrustNewtons > 0, $"the booster gives no thrust: {s.AppliedThrustNewtons} N");
            var module = provider.ModulesOf(BoosterPartId).Single(m => m.GetType().Name == "ModuleEnginesRF") as ModuleEngines;
            Assert.NotNull(module);
            // The solver writes finalThrust in its own tick, a step after the sim's first thrust: sample the burn from a few steps on.
            for (var i = 0; i < 10; i++)
            {
                s.Step(0.05);
                var state = EngineStateOf(provider, BoosterPartId)!;
                _out.WriteLine($"booster burn step {i + 1}: raw flameout {module!.flameout}, finalThrust {module.finalThrust:0} N, FlameOut {state.FlameOut}, applied {s.AppliedThrustNewtons:0} N");
                Assert.True(module.flameout, "the booster's own flameout flag is not set (the rule's reason is gone)");
                Assert.False(state.FlameOut, $"the burning booster reads as flamed out, step {i + 1}");
            }
        }, BurnCraft);
    }

    /// <summary>
    /// Plan 2332 (N2): the booster burns at physics warp 2x as it does at 1x: the host's flameout rule does not see it as flamed out while it gives thrust, and
    /// the thrust stays at the pad's value through a stretch of the burn.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_overhaul_booster_burns_at_physics_warp_two_without_a_flameout()
    {
        WithBoosterOnPad((provider, s) =>
        {
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            s.Step(0.05, 2.0);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            var steps = 0;
            for (; steps < 80 && s.AppliedThrustNewtons <= 0; steps++)
                s.Step(0.05, 2.0);
            Assert.True(s.AppliedThrustNewtons > 0, $"the booster gives no thrust at warp 2: {s.AppliedThrustNewtons} N");
            var lowest = double.MaxValue;
            for (var i = 0; i < 200; i++)
            {
                s.Step(0.05, 2.0);
                lowest = System.Math.Min(lowest, s.AppliedThrustNewtons);
                Assert.False(EngineStateOf(provider, BoosterPartId)!.FlameOut, $"the booster reads as flamed out at warp 2, step {i + 1}");
            }
            _out.WriteLine($"warp 2: first applied {steps} steps in, lowest applied over 200 steps {lowest:0} N");
            Assert.True(lowest > 0.9 * (CacheMaxThrustKn * 1000.0 * 200.0 / 294.4), $"thrust fell to {lowest} N at warp 2");
        }, BurnCraft);
    }
}
